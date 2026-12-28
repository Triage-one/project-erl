using Microsoft.Extensions.Options;
using Rf1Launcher.Core.Integrity;
using Rf1Launcher.Core.Manifest;

namespace Rf1Launcher.CompanionApi.Services;

/// <summary>
/// Snapshot of the server's verified manifest state.
/// </summary>
public sealed record ServerManifestState(
    bool IsVerified,
    string ManifestSha256,
    string? ModId,
    int VerifiedFileCount,
    string? FailureReason,
    bool AllowLargeAddressAware = false);

/// <summary>
/// Verifies and caches the server's own <c>manifest.json</c> + <c>manifest.sig</c>
/// against the configured trusted Ed25519 public key and game directory.
/// </summary>
public sealed class ServerManifestService
{
    private sealed record CachedSnapshot(
        ServerManifestState State,
        string ManifestPath,
        string? VaultDir,
        string TrustedPublicKeyBase64,
        DateTime ManifestWriteUtc,
        DateTime SigWriteUtc,
        DateTimeOffset VerifiedUtc);

    private readonly IOptionsMonitor<CompanionOptions> _options;
    private readonly ILogger<ServerManifestService> _logger;
    private readonly IntegrityGateService _integrityGate = new();
    private readonly SemaphoreSlim _gate = new(1, 1);

    private volatile CachedSnapshot? _snapshot;

    public ServerManifestService(
        IOptionsMonitor<CompanionOptions> options,
        ILogger<ServerManifestService> logger)
    {
        _options = options;
        _logger = logger;
    }

    /// <summary>
    /// Returns the current server manifest verification state, verifying lazily or refreshing
    /// if configuration, <c>manifest.json</c>/<c>manifest.sig</c> timestamps, or cache TTL changed.
    /// </summary>
    public async Task<ServerManifestState> GetStateAsync(CancellationToken ct = default)
    {
        var opts = _options.CurrentValue;
        if (string.IsNullOrWhiteSpace(opts.GameDir))
        {
            return new ServerManifestState(false, string.Empty, null, 0, "GameDir is not configured.");
        }

        var fullGameDir = Path.GetFullPath(opts.GameDir);
        var normalizedVaultDir = string.IsNullOrWhiteSpace(opts.VaultDir) ? null : Path.GetFullPath(opts.VaultDir);
        var normalizedPubKey = opts.TrustedPublicKeyBase64?.Trim() ?? string.Empty;
        var manifestPath = Path.Combine(fullGameDir, "manifest.json");
        var sigPath = Path.Combine(fullGameDir, "manifest.sig");
        var manifestWriteUtc = File.Exists(manifestPath) ? File.GetLastWriteTimeUtc(manifestPath) : DateTime.MinValue;
        var sigWriteUtc = File.Exists(sigPath) ? File.GetLastWriteTimeUtc(sigPath) : DateTime.MinValue;
        var ttl = TimeSpan.FromSeconds(Math.Max(1, opts.ManifestCacheTtlSeconds));
        var now = DateTimeOffset.UtcNow;

        var current = _snapshot;
        if (IsSnapshotValid(current, manifestPath, normalizedVaultDir, normalizedPubKey, manifestWriteUtc, sigWriteUtc, now, ttl))
        {
            return current!.State;
        }

        await _gate.WaitAsync(ct);
        try
        {
            manifestWriteUtc = File.Exists(manifestPath) ? File.GetLastWriteTimeUtc(manifestPath) : DateTime.MinValue;
            sigWriteUtc = File.Exists(sigPath) ? File.GetLastWriteTimeUtc(sigPath) : DateTime.MinValue;
            now = DateTimeOffset.UtcNow;

            current = _snapshot;
            if (IsSnapshotValid(current, manifestPath, normalizedVaultDir, normalizedPubKey, manifestWriteUtc, sigWriteUtc, now, ttl))
            {
                return current!.State;
            }

            var state = await VerifyInternalAsync(fullGameDir, manifestPath, sigPath, opts, ct);
            _snapshot = new CachedSnapshot(
                state,
                manifestPath,
                normalizedVaultDir,
                normalizedPubKey,
                manifestWriteUtc,
                sigWriteUtc,
                DateTimeOffset.UtcNow);
            return state;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static bool IsSnapshotValid(
        CachedSnapshot? snap,
        string manifestPath,
        string? normalizedVaultDir,
        string normalizedPubKey,
        DateTime manifestWriteUtc,
        DateTime sigWriteUtc,
        DateTimeOffset now,
        TimeSpan ttl) =>
        snap is not null
        && string.Equals(snap.ManifestPath, manifestPath, StringComparison.OrdinalIgnoreCase)
        && string.Equals(snap.VaultDir, normalizedVaultDir, StringComparison.OrdinalIgnoreCase)
        && string.Equals(snap.TrustedPublicKeyBase64, normalizedPubKey, StringComparison.Ordinal)
        && snap.ManifestWriteUtc == manifestWriteUtc
        && snap.SigWriteUtc == sigWriteUtc
        && (now - snap.VerifiedUtc) < ttl;

    private async Task<ServerManifestState> VerifyInternalAsync(
        string fullGameDir,
        string manifestPath,
        string sigPath,
        CompanionOptions opts,
        CancellationToken ct)
    {
        try
        {
            var trustedKey = opts.GetTrustedPublicKeyBytes();
            var manifestResult = await ManifestVerifier.VerifyFilesAsync(manifestPath, sigPath, trustedKey, ct);
            if (!manifestResult.IsValid || manifestResult.Manifest is null || string.IsNullOrWhiteSpace(manifestResult.ManifestSha256))
            {
                var reason = manifestResult.FailureReason ?? "Server manifest signature verification failed.";
                _logger.LogWarning("Server manifest verification failed: {Reason}", reason);
                return new ServerManifestState(false, string.Empty, null, 0, reason);
            }

            var gateResult = await _integrityGate.VerifyAndAcquireSessionLeaseAsync(
                fullGameDir,
                trustedKey,
                string.IsNullOrWhiteSpace(opts.VaultDir) ? null : opts.VaultDir,
                acquireLocks: false,
                ct);

            if (!gateResult.Passed)
            {
                var firstViolation = gateResult.Violations.FirstOrDefault();
                var reason = firstViolation is not null
                    ? $"{firstViolation.Kind}: {firstViolation.Message}"
                    : "Server integrity gate failed.";
                _logger.LogWarning("Server integrity gate failed: {Reason}", reason);
                return new ServerManifestState(
                    false,
                    string.Empty,
                    manifestResult.Manifest.ModId,
                    0,
                    reason,
                    manifestResult.Manifest.Policy.AllowLargeAddressAware);
            }

            _logger.LogInformation(
                "Server manifest verified for mod '{ModId}' ({FileCount} files, SHA-256: {Sha256}).",
                manifestResult.Manifest.ModId,
                gateResult.VerifiedFileCount,
                manifestResult.ManifestSha256);

            return new ServerManifestState(
                true,
                manifestResult.ManifestSha256,
                manifestResult.Manifest.ModId,
                gateResult.VerifiedFileCount,
                null,
                manifestResult.Manifest.Policy.AllowLargeAddressAware);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Unexpected error verifying server manifest in '{GameDir}'.", fullGameDir);
            return new ServerManifestState(false, string.Empty, null, 0, ex.Message);
        }
    }
}
