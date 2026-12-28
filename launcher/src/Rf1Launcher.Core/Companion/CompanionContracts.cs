using System.Collections.Concurrent;

namespace Rf1Launcher.Core.Companion;

/// <summary>
/// Response from GET /api/v1/status.
/// </summary>
public sealed record CompanionStatusResponse(
    string ManifestSha256,
    string ServerIpPort,
    string SessionState,
    int ActiveDrivers,
    string? ModId = null);

/// <summary>
/// Request payload for POST /api/v1/challenge.
/// </summary>
public sealed record ChallengeRequest(
    string DriverName,
    string ClientVersion);

/// <summary>
/// Response from POST /api/v1/challenge containing a single-use nonce.
/// </summary>
public sealed record ChallengeResponse(
    string Nonce,
    DateTimeOffset ExpiresUtc);

/// <summary>
/// Describes a single non-blocking RFE Weather / graphics performance setting mismatch.
/// </summary>
public sealed record RfeSettingMismatch(
    string Parameter,
    string ExpectedValue,
    string ActualValue,
    string SourceFile,
    string Severity = "Warning");

/// <summary>
/// Structured, non-destructive alert delivered to the server admin monitor and logs.
/// Always leaves kick/ban decisions strictly manual for the server admin.
/// </summary>
public sealed record AdminAlertRecord(
    string AlertId,
    DateTimeOffset TimestampUtc,
    string DriverName,
    string Category,
    string Parameter,
    string ExpectedValue,
    string ActualValue,
    string Message,
    bool AutoKicked = false);

/// <summary>
/// Request payload for POST /api/v1/join-ticket.
/// </summary>
public sealed record JoinTicketRequest(
    string Nonce,
    string DriverName,
    string ManifestSha256,
    bool PeLargeAddressAware,
    int VerifiedFileCount,
    bool LeaseActive,
    IReadOnlyList<RfeSettingMismatch>? RfeMismatches = null);

/// <summary>
/// Response from POST /api/v1/join-ticket containing the ephemeral join password.
/// </summary>
public sealed record JoinTicketResponse(
    string TicketId,
    string ConnectEndpoint,
    string JoinPassword,
    int HeartbeatIntervalSeconds,
    DateTimeOffset ExpiresUtc);

/// <summary>
/// Request payload for POST /api/v1/heartbeat.
/// </summary>
public sealed record HeartbeatRequest(
    string TicketId,
    bool LeaseActive,
    bool Wow64Clean,
    IReadOnlyList<string> UnauthorizedModules,
    IReadOnlyList<string> SuspiciousProcesses,
    IReadOnlyList<RfeSettingMismatch>? RfeMismatches = null);

/// <summary>
/// Response from POST /api/v1/heartbeat.
/// </summary>
public sealed record HeartbeatResponse(
    bool Continue,
    string? Reason = null,
    bool Allowed = true,
    string? Status = null,
    bool? HashMatch = null,
    string? Warning = null);

/// <summary>
/// Live snapshot of a currently joined driver tracked by the non-blocking Companion service.
/// </summary>
public sealed record JoinedDriverInfo(
    string TicketId,
    string DriverName,
    string IpAddress,
    bool HashMatch,
    string Status,
    string ConnectionState,
    DateTimeOffset LastSeenUtc,
    string? WarningNote = null,
    int RfeMismatchCount = 0);

/// <summary>
/// Non-blocking active driver tracker: records join/heartbeat integrity status, RFE settings alerts,
/// and warnings without auto-kicking or deleting tickets, prunes stale inactive entries, and allows manual admin dismissal.
/// </summary>
public sealed class ActiveDriverTracker
{
    private readonly TimeSpan _inactivityTimeout;
    private readonly ConcurrentDictionary<string, TrackedDriver> _drivers = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<AdminAlertRecord> _alerts = new();
    private readonly object _alertLock = new();
    private const int MaxRetainedAlerts = 250;

    public ActiveDriverTracker(TimeSpan? inactivityTimeout = null)
    {
        _inactivityTimeout = inactivityTimeout ?? TimeSpan.FromSeconds(90);
    }

    public void RegisterJoin(
        string ticketId,
        string driverName,
        string ipAddress,
        bool hashMatch,
        string status,
        string? warningNote,
        DateTimeOffset expiresUtc,
        DateTimeOffset nowUtc,
        IReadOnlyList<RfeSettingMismatch>? rfeMismatches = null)
    {
        var normalizedName = driverName.Trim();
        foreach (var existing in _drivers.Values)
        {
            if (string.Equals(existing.DriverName, normalizedName, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(existing.TicketId, ticketId, StringComparison.Ordinal))
            {
                _drivers.TryRemove(existing.TicketId, out _);
            }
        }

        var mismatchCount = rfeMismatches?.Count ?? 0;
        var effectiveStatus = status;
        var effectiveNote = warningNote;

        if (mismatchCount > 0 && rfeMismatches is not null)
        {
            var rfeSummary = FormatRfeMismatchSummary(rfeMismatches);
            effectiveNote = string.IsNullOrWhiteSpace(effectiveNote)
                ? rfeSummary
                : $"{effectiveNote}; {rfeSummary}";
            if (string.Equals(effectiveStatus, "Matched", StringComparison.OrdinalIgnoreCase))
            {
                effectiveStatus = "RFE Warning";
            }

            EnqueueRfeMismatchAlerts(normalizedName, rfeMismatches, nowUtc);
        }

        _drivers[ticketId] = new TrackedDriver(
            TicketId: ticketId,
            DriverName: normalizedName,
            IpAddress: ipAddress,
            HashMatch: hashMatch,
            Status: effectiveStatus,
            WarningNote: effectiveNote,
            ExpiresUtc: expiresUtc,
            LastSeenUtc: nowUtc,
            RfeMismatchCount: mismatchCount);
    }

    public IReadOnlyList<AdminAlertRecord> RecordRfeMismatches(
        string driverName,
        IReadOnlyList<RfeSettingMismatch> mismatches,
        DateTimeOffset? nowUtc = null)
    {
        if (string.IsNullOrWhiteSpace(driverName) || mismatches is null || mismatches.Count == 0)
        {
            return Array.Empty<AdminAlertRecord>();
        }

        var timestamp = nowUtc ?? DateTimeOffset.UtcNow;
        var normalizedName = driverName.Trim();
        var created = EnqueueRfeMismatchAlerts(normalizedName, mismatches, timestamp);

        foreach (var kv in _drivers)
        {
            if (string.Equals(kv.Value.DriverName, normalizedName, StringComparison.OrdinalIgnoreCase))
            {
                var summary = FormatRfeMismatchSummary(mismatches);
                _drivers[kv.Key] = kv.Value with
                {
                    Status = kv.Value.HashMatch ? "RFE Warning" : kv.Value.Status,
                    WarningNote = summary,
                    LastSeenUtc = timestamp,
                    RfeMismatchCount = mismatches.Count
                };
            }
        }

        return created;
    }

    public HeartbeatResponse RecordHeartbeat(HeartbeatRequest request, string ipAddress, DateTimeOffset nowUtc)
    {
        if (string.IsNullOrWhiteSpace(request.TicketId) ||
            !_drivers.TryGetValue(request.TicketId, out var existing) ||
            existing.ExpiresUtc < nowUtc)
        {
            return new HeartbeatResponse(Continue: false, Reason: "Unknown or expired ticket.", Allowed: false, Status: "Unknown");
        }

        var warnings = new List<string>();
        if (!request.LeaseActive) warnings.Add("Lease inactive");
        if (!request.Wow64Clean) warnings.Add("WOW64 runtime alert");
        if (request.UnauthorizedModules.Count > 0) warnings.Add($"Unauthorized modules: {request.UnauthorizedModules.Count}");
        if (request.SuspiciousProcesses.Count > 0) warnings.Add($"Suspicious processes: {request.SuspiciousProcesses.Count}");

        var rfeCount = request.RfeMismatches?.Count ?? 0;
        if (rfeCount > 0 && request.RfeMismatches is not null)
        {
            warnings.Add(FormatRfeMismatchSummary(request.RfeMismatches));
            EnqueueRfeMismatchAlerts(existing.DriverName, request.RfeMismatches, nowUtc);
        }

        var warningText = warnings.Count > 0 ? string.Join("; ", warnings) : existing.WarningNote;
        var hasRuntimeWarning = !request.LeaseActive
            || !request.Wow64Clean
            || request.UnauthorizedModules.Count > 0
            || request.SuspiciousProcesses.Count > 0;
        var status = hasRuntimeWarning
            ? "Warning"
            : (rfeCount > 0
                ? (existing.HashMatch ? "RFE Warning" : "Mismatch")
                : (existing.HashMatch ? "Matched" : "Mismatch"));

        _drivers[request.TicketId] = existing with
        {
            IpAddress = string.IsNullOrWhiteSpace(ipAddress) ? existing.IpAddress : ipAddress,
            Status = status,
            WarningNote = warningText,
            LastSeenUtc = nowUtc,
            RfeMismatchCount = rfeCount > 0 ? rfeCount : existing.RfeMismatchCount
        };

        return new HeartbeatResponse(
            Continue: true,
            Reason: warnings.Count > 0 ? warningText : null,
            Allowed: true,
            Status: status,
            HashMatch: existing.HashMatch,
            Warning: warnings.Count > 0 ? warningText : null);
    }

    public IReadOnlyList<JoinedDriverInfo> GetActiveDrivers(DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        foreach (var kv in _drivers)
        {
            if (kv.Value.ExpiresUtc < now || (now - kv.Value.LastSeenUtc) > _inactivityTimeout)
            {
                _drivers.TryRemove(kv.Key, out _);
            }
        }

        return _drivers.Values
            .OrderBy(d => d.DriverName, StringComparer.OrdinalIgnoreCase)
            .Select(d => new JoinedDriverInfo(
                TicketId: d.TicketId,
                DriverName: d.DriverName,
                IpAddress: d.IpAddress,
                HashMatch: d.HashMatch,
                Status: d.Status,
                ConnectionState: "Connected",
                LastSeenUtc: d.LastSeenUtc,
                WarningNote: d.WarningNote,
                RfeMismatchCount: d.RfeMismatchCount))
            .ToArray();
    }

    public IReadOnlyList<AdminAlertRecord> GetAdminAlerts()
    {
        lock (_alertLock)
        {
            return _alerts.OrderByDescending(a => a.TimestampUtc).ToArray();
        }
    }

    public void ClearAlerts()
    {
        lock (_alertLock)
        {
            while (_alerts.TryDequeue(out _)) { }
        }
    }

    public bool DismissDriver(string ticketId) =>
        !string.IsNullOrWhiteSpace(ticketId) && _drivers.TryRemove(ticketId, out _);

    public void Clear()
    {
        _drivers.Clear();
        ClearAlerts();
    }

    private IReadOnlyList<AdminAlertRecord> EnqueueRfeMismatchAlerts(
        string driverName,
        IReadOnlyList<RfeSettingMismatch> mismatches,
        DateTimeOffset timestampUtc)
    {
        var created = new List<AdminAlertRecord>(mismatches.Count);
        lock (_alertLock)
        {
            foreach (var m in mismatches)
            {
                var alert = new AdminAlertRecord(
                    AlertId: Guid.NewGuid().ToString("N")[..12],
                    TimestampUtc: timestampUtc,
                    DriverName: driverName,
                    Category: "RFE_SETTINGS",
                    Parameter: m.Parameter,
                    ExpectedValue: m.ExpectedValue,
                    ActualValue: m.ActualValue,
                    Message: $"[RFE Alert - No Auto-Kick] Driver '{driverName}': {m.Parameter} expected {m.ExpectedValue}, actual {m.ActualValue} ({m.SourceFile}). Manual admin review only.",
                    AutoKicked: false);
                _alerts.Enqueue(alert);
                created.Add(alert);
            }

            while (_alerts.Count > MaxRetainedAlerts && _alerts.TryDequeue(out _)) { }
        }

        return created;
    }

    private static string FormatRfeMismatchSummary(IReadOnlyList<RfeSettingMismatch> mismatches) =>
        "RFE settings mismatch (" +
        string.Join(", ", mismatches.Select(m => $"{m.Parameter}: {m.ActualValue} (expected {m.ExpectedValue})")) +
        ")";

    private sealed record TrackedDriver(
        string TicketId,
        string DriverName,
        string IpAddress,
        bool HashMatch,
        string Status,
        string? WarningNote,
        DateTimeOffset ExpiresUtc,
        DateTimeOffset LastSeenUtc,
        int RfeMismatchCount = 0);
}
