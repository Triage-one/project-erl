using Rf1Launcher.Core.Crypto;

namespace Rf1Launcher.CompanionApi;

/// <summary>
/// Configuration options for <c>Rf1Launcher.CompanionApi</c>, bindable from
/// appsettings.json, environment variables, or command-line arguments.
/// </summary>
public sealed class CompanionOptions
{
    public string? GameDir { get; set; }

    public string? VaultDir { get; set; }

    public string GameHost { get; set; } = "127.0.0.1";

    public int GamePort { get; set; } = 34297;

    public string? ServerProfile { get; set; }

    /// <summary>
    /// Periodic password rotation interval in minutes. Defaults to <c>0</c> (disabled) because
    /// <c>rFactor Dedicated.exe</c> only reads <c>Join Password</c> from <c>Multiplayer.ini</c> on startup.
    /// </summary>
    public int RotatePasswordMinutes { get; set; } = 0;

    public string TrustedPublicKeyBase64 { get; set; } = LauncherTrustStore.EmbeddedLeaguePublicKeyBase64;

    public int HeartbeatIntervalSeconds { get; set; } = 15;

    public int HeartbeatTimeoutSeconds { get; set; } = 60;

    public int ManifestCacheTtlSeconds { get; set; } = 30;

    public int NonceTtlSeconds { get; set; } = 60;

    public int TicketTtlMinutes { get; set; } = 180;

    public byte[] GetTrustedPublicKeyBytes()
    {
        var keyBase64 = string.IsNullOrWhiteSpace(TrustedPublicKeyBase64)
            ? LauncherTrustStore.EmbeddedLeaguePublicKeyBase64
            : TrustedPublicKeyBase64.Trim();

        var bytes = Convert.FromBase64String(keyBase64);
        if (bytes.Length != Ed25519CryptoService.PublicKeySize)
        {
            throw new InvalidOperationException(
                $"TrustedPublicKeyBase64 must decode to {Ed25519CryptoService.PublicKeySize} bytes, got {bytes.Length}.");
        }

        return bytes;
    }
}
