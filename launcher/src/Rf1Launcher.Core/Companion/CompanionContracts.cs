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
/// Request payload for POST /api/v1/join-ticket.
/// </summary>
public sealed record JoinTicketRequest(
    string Nonce,
    string DriverName,
    string ManifestSha256,
    bool PeLargeAddressAware,
    int VerifiedFileCount,
    bool LeaseActive);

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
    IReadOnlyList<string> SuspiciousProcesses);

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
    string? WarningNote = null);

/// <summary>
/// Non-blocking active driver tracker: records join/heartbeat integrity status and warnings
/// without auto-kicking or deleting tickets, prunes stale inactive entries, and allows manual admin dismissal.
/// </summary>
public sealed class ActiveDriverTracker
{
    private readonly TimeSpan _inactivityTimeout;
    private readonly ConcurrentDictionary<string, TrackedDriver> _drivers = new(StringComparer.Ordinal);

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
        DateTimeOffset nowUtc)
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

        _drivers[ticketId] = new TrackedDriver(
            TicketId: ticketId,
            DriverName: normalizedName,
            IpAddress: ipAddress,
            HashMatch: hashMatch,
            Status: status,
            WarningNote: warningNote,
            ExpiresUtc: expiresUtc,
            LastSeenUtc: nowUtc);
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

        var warningText = warnings.Count > 0 ? string.Join("; ", warnings) : existing.WarningNote;
        var status = warnings.Count > 0
            ? "Warning"
            : (existing.HashMatch ? "Matched" : "Mismatch");

        _drivers[request.TicketId] = existing with
        {
            IpAddress = string.IsNullOrWhiteSpace(ipAddress) ? existing.IpAddress : ipAddress,
            Status = status,
            WarningNote = warningText,
            LastSeenUtc = nowUtc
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
                WarningNote: d.WarningNote))
            .ToArray();
    }

    public bool DismissDriver(string ticketId) =>
        !string.IsNullOrWhiteSpace(ticketId) && _drivers.TryRemove(ticketId, out _);

    public void Clear() => _drivers.Clear();

    private sealed record TrackedDriver(
        string TicketId,
        string DriverName,
        string IpAddress,
        bool HashMatch,
        string Status,
        string? WarningNote,
        DateTimeOffset ExpiresUtc,
        DateTimeOffset LastSeenUtc);
}
