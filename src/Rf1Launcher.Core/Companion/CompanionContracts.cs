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
    string? Reason = null);
