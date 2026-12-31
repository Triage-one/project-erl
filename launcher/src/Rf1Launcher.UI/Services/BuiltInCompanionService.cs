using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Rf1Launcher.Core.Companion;
using Rf1Launcher.Core.Crypto;
using Rf1Launcher.Core.Graphics;

namespace Rf1Launcher.UI.Services;

/// <summary>
/// Built-in Kestrel HTTP server on http://0.0.0.0:5099 providing Companion Anti-Bypass
/// when hosting a dedicated server directly from the launcher.
/// </summary>
public sealed class BuiltInCompanionService : IAsyncDisposable, IDisposable
{
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private readonly CompanionEventLogger _logger;
    private readonly AdminAlertStore _alertStore;
    private readonly ActiveDriverTracker _driverTracker = new(TimeSpan.FromMinutes(10));
    private readonly ConcurrentDictionary<string, ChallengeEntry> _challenges = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, TicketEntry> _tickets = new(StringComparer.Ordinal);

    private WebApplication? _app;
    private string _gameHost = "127.0.0.1";
    private int _gamePort = 34397;
    private int _queryPort = 34297;
    private string _modId = "F1_Challenge";
    private string _joinPassword = string.Empty;
    private string _manifestSha256 = string.Empty;
    private bool _manifestVerified;

    public BuiltInCompanionService()
    {
        _logger = new CompanionEventLogger(LauncherSettingsStore.CompanionLogsDirectory);
        _alertStore = new AdminAlertStore(LauncherSettingsStore.CompanionLogsDirectory);
    }

    public bool IsRunning => _app is not null;

    public IReadOnlyList<AdminAlertRecord> GetAdminAlerts() => _driverTracker.GetAdminAlerts();

    public IReadOnlyList<JoinedDriverInfo> GetTrackedDrivers() => _driverTracker.GetActiveDrivers();

    public IReadOnlyList<string> GetActiveDrivers()
    {
        PruneExpired();
        return _tickets.Values
            .Select(t => t.DriverName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public void UpdateJoinPassword(string joinPassword)
    {
        _joinPassword = joinPassword ?? string.Empty;
    }

    public async Task StartAsync(
        string gameDir,
        string modId,
        int gamePort,
        string joinPassword,
        int? queryPort = null,
        CancellationToken ct = default)
    {
        await _lifecycleLock.WaitAsync(ct);
        try
        {
            if (_app is not null)
            {
                await StopInternalAsync();
            }

            _modId = string.IsNullOrWhiteSpace(modId) ? "F1_Challenge" : modId.Trim();
            _gamePort = gamePort;
            _queryPort = queryPort.HasValue
                ? Math.Clamp(queryPort.Value, 1, 65535)
                : Math.Clamp(gamePort - 100, 1025, 65535);
            _joinPassword = joinPassword ?? string.Empty;
            (_manifestVerified, _manifestSha256) = LoadManifestState(gameDir);

            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://0.0.0.0:5099");

            var app = builder.Build();

            app.MapGet("/", () => "Rf1Launcher.BuiltInCompanion");

            app.MapGet("/api/v1/status", () =>
            {
                PruneExpired();
                return Results.Ok(new CompanionStatusResponse(
                    ManifestSha256: _manifestSha256,
                    ServerIpPort: $"{_gameHost}:{_gamePort}",
                    SessionState: _manifestVerified ? "Ready" : "Unverified",
                    ActiveDrivers: _tickets.Count,
                    ModId: _modId));
            });

            app.MapPost("/api/v1/challenge", (HttpContext httpContext, ChallengeRequest request) =>
            {
                if (string.IsNullOrWhiteSpace(request.DriverName))
                {
                    return Results.BadRequest(new { error = "DriverName is required." });
                }

                var ip = httpContext.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "unknown";
                var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
                var expiresUtc = DateTimeOffset.UtcNow.AddMinutes(2);
                _challenges[nonce] = new ChallengeEntry(request.DriverName.Trim(), expiresUtc);

                _logger.Log("CHALLENGE", ("Driver", request.DriverName.Trim()), ("IP", ip), ("Client", request.ClientVersion));
                return Results.Ok(new ChallengeResponse(nonce, expiresUtc));
            });

            app.MapPost("/api/v1/join-ticket", (HttpContext httpContext, JoinTicketRequest request) =>
            {
                var ip = httpContext.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "unknown";
                if (string.IsNullOrWhiteSpace(request.Nonce) ||
                    string.IsNullOrWhiteSpace(request.DriverName) ||
                    string.IsNullOrWhiteSpace(request.ManifestSha256))
                {
                    return Results.BadRequest(new { error = "Nonce, DriverName, and ManifestSha256 are required." });
                }

                if (!_challenges.TryRemove(request.Nonce, out var challenge) ||
                    challenge.ExpiresUtc < DateTimeOffset.UtcNow ||
                    !string.Equals(challenge.DriverName, request.DriverName.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    _logger.Log("JOIN_DENIED", ("Driver", request.DriverName.Trim()), ("IP", ip), ("Reason", "InvalidNonce"));
                    return Results.Json(new { error = "Invalid or expired challenge nonce." }, statusCode: StatusCodes.Status401Unauthorized);
                }

                if (_manifestVerified &&
                    !string.Equals(request.ManifestSha256.Trim(), _manifestSha256, StringComparison.OrdinalIgnoreCase))
                {
                    _logger.Log("JOIN_DENIED", ("Driver", request.DriverName.Trim()), ("IP", ip), ("Reason", "ManifestMismatch"));
                    return Results.Json(
                        new { error = "Manifest SHA-256 does not match the server's verified manifest." },
                        statusCode: StatusCodes.Status403Forbidden);
                }

                if (!request.LeaseActive || request.VerifiedFileCount <= 0)
                {
                    _logger.Log("JOIN_DENIED", ("Driver", request.DriverName.Trim()), ("IP", ip), ("Reason", "LeaseInactive"));
                    return Results.Json(
                        new { error = "Client integrity lease must be active with verified files." },
                        statusCode: StatusCodes.Status403Forbidden);
                }

                var ticketId = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
                var expiresUtc = DateTimeOffset.UtcNow.AddHours(6);
                var nowUtc = DateTimeOffset.UtcNow;
                var driverName = request.DriverName.Trim();
                _tickets[ticketId] = new TicketEntry(driverName, expiresUtc);

                var hashMatched = !_manifestVerified ||
                    string.Equals(request.ManifestSha256.Trim(), _manifestSha256, StringComparison.OrdinalIgnoreCase);
                _driverTracker.RegisterJoin(
                    ticketId,
                    driverName,
                    ip,
                    hashMatch: hashMatched,
                    status: hashMatched ? "Matched" : "Mismatch",
                    warningNote: null,
                    expiresUtc: expiresUtc,
                    nowUtc: nowUtc,
                    rfeMismatches: request.RfeMismatches);

                if (request.RfeMismatches is { Count: > 0 })
                {
                    var alerts = request.RfeMismatches.Select(m => new AdminAlertRecord(
                        AlertId: Guid.NewGuid().ToString("N")[..12],
                        TimestampUtc: nowUtc,
                        DriverName: driverName,
                        Category: "RFE_SETTINGS",
                        Parameter: m.Parameter,
                        ExpectedValue: m.ExpectedValue,
                        ActualValue: m.ActualValue,
                        Message: $"[ADMIN ALERT - NO AUTO-KICK] Driver '{driverName}' RFE setting mismatch: {m.Parameter} (expected {m.ExpectedValue}, actual {m.ActualValue}).",
                        AutoKicked: false)).ToArray();
                    _alertStore.AppendAlerts(alerts);

                    foreach (var m in request.RfeMismatches)
                    {
                        _logger.Log(
                            "RFE_MISMATCH_ALERT",
                            ("Driver", driverName),
                            ("IP", ip),
                            ("Parameter", m.Parameter),
                            ("Expected", m.ExpectedValue),
                            ("Actual", m.ActualValue),
                            ("AutoKicked", "false"));
                    }
                }

                // Use the exact host the client connected to + configured rFactor 1 UDP Query Port.
                var connectHost = string.IsNullOrWhiteSpace(httpContext.Request.Host.Host)
                    ? _gameHost
                    : httpContext.Request.Host.Host;
                var connectEndpoint = $"{connectHost}:{_queryPort}";

                _logger.Log("JOIN_OK", ("Driver", driverName), ("IP", ip), ("Files", request.VerifiedFileCount), ("LAA", request.PeLargeAddressAware), ("RfeAlerts", request.RfeMismatches?.Count ?? 0), ("Endpoint", connectEndpoint));
                return Results.Ok(new JoinTicketResponse(
                    TicketId: ticketId,
                    ConnectEndpoint: connectEndpoint,
                    JoinPassword: _joinPassword,
                    HeartbeatIntervalSeconds: 15,
                    ExpiresUtc: expiresUtc));
            });

            app.MapPost("/api/v1/heartbeat", (HttpContext httpContext, HeartbeatRequest request) =>
            {
                var ip = httpContext.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "unknown";
                var nowUtc = DateTimeOffset.UtcNow;
                if (string.IsNullOrWhiteSpace(request.TicketId) ||
                    !_tickets.TryGetValue(request.TicketId, out var ticket) ||
                    ticket.ExpiresUtc < nowUtc)
                {
                    return Results.Ok(new HeartbeatResponse(false, "Unknown or expired ticket."));
                }

                if (request.RfeMismatches is { Count: > 0 })
                {
                    var alerts = request.RfeMismatches.Select(m => new AdminAlertRecord(
                        AlertId: Guid.NewGuid().ToString("N")[..12],
                        TimestampUtc: nowUtc,
                        DriverName: ticket.DriverName,
                        Category: "RFE_SETTINGS",
                        Parameter: m.Parameter,
                        ExpectedValue: m.ExpectedValue,
                        ActualValue: m.ActualValue,
                        Message: $"[ADMIN ALERT - NO AUTO-KICK] Driver '{ticket.DriverName}' RFE setting mismatch: {m.Parameter} (expected {m.ExpectedValue}, actual {m.ActualValue}).",
                        AutoKicked: false)).ToArray();
                    _alertStore.AppendAlerts(alerts);

                    foreach (var m in request.RfeMismatches)
                    {
                        _logger.Log(
                            "RFE_MISMATCH_ALERT",
                            ("Driver", ticket.DriverName),
                            ("IP", ip),
                            ("Parameter", m.Parameter),
                            ("Expected", m.ExpectedValue),
                            ("Actual", m.ActualValue),
                            ("AutoKicked", "false"));
                    }
                }

                // Non-blocking tracking: record warnings/alerts for server admin review without auto-kicking the player.
                var response = _driverTracker.RecordHeartbeat(request, ip, nowUtc);
                if (!request.LeaseActive || !request.Wow64Clean || request.UnauthorizedModules.Count > 0 || request.SuspiciousProcesses.Count > 0)
                {
                    _logger.Log("VIOLATION_ALERT", ("Driver", ticket.DriverName), ("IP", ip), ("Lease", request.LeaseActive), ("Wow64Clean", request.Wow64Clean), ("AutoKicked", "false"));
                }

                return Results.Ok(response);
            });

            app.MapGet("/api/v1/admin/alerts", () =>
            {
                return Results.Ok(_driverTracker.GetAdminAlerts());
            });

            app.MapGet("/api/v1/admin/drivers", () =>
            {
                return Results.Ok(_driverTracker.GetActiveDrivers());
            });

            await app.StartAsync(ct);
            _app = app;
            _logger.Log("companion_started", ("gamePort", _gamePort), ("modId", _modId), ("manifestVerified", _manifestVerified));
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task StopAsync(CancellationToken ct = default)
    {
        await _lifecycleLock.WaitAsync(ct);
        try
        {
            await StopInternalAsync();
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    private async Task StopInternalAsync()
    {
        if (_app is null)
        {
            return;
        }

        try
        {
            await _app.StopAsync(CancellationToken.None);
            await _app.DisposeAsync();
        }
        catch
        {
            // Ignore shutdown errors
        }
        finally
        {
            _app = null;
            _challenges.Clear();
            _tickets.Clear();
            _driverTracker.Clear();
            _logger.Log("companion_stopped", ("reason", "server_stopped"));
        }
    }

    private void PruneExpired()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var kv in _challenges)
        {
            if (kv.Value.ExpiresUtc < now)
            {
                _challenges.TryRemove(kv.Key, out _);
            }
        }
        foreach (var kv in _tickets)
        {
            if (kv.Value.ExpiresUtc < now)
            {
                _tickets.TryRemove(kv.Key, out _);
            }
        }
    }

    private static (bool Verified, string Sha256) LoadManifestState(string gameDir)
    {
        try
        {
            var manifestPath = Path.Combine(gameDir, "manifest.json");
            var sigPath = Path.Combine(gameDir, "manifest.sig");
            if (!File.Exists(manifestPath))
            {
                return (false, string.Empty);
            }

            var manifestBytes = File.ReadAllBytes(manifestPath);
            var sha256 = Convert.ToHexString(SHA256.HashData(manifestBytes)).ToLowerInvariant();

            if (!File.Exists(sigPath))
            {
                return (false, sha256);
            }

            var sigBase64 = File.ReadAllText(sigPath).Trim();
            var pubKey = LauncherTrustStore.GetPinnedPublicKeyBytes();
            var verified = Ed25519CryptoService.VerifyBase64(manifestBytes, sigBase64, pubKey);
            return (verified, sha256);
        }
        catch
        {
            return (false, string.Empty);
        }
    }

    public void Dispose()
    {
        StopAsync().GetAwaiter().GetResult();
        _lifecycleLock.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _lifecycleLock.Dispose();
    }

    private sealed record ChallengeEntry(string DriverName, DateTimeOffset ExpiresUtc);
    private sealed record TicketEntry(string DriverName, DateTimeOffset ExpiresUtc);
}
