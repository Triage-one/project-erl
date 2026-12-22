namespace Rf1Launcher.Core.Crypto;

/// <summary>
/// Holds the compile-time pinned league Ed25519 public key used by the launcher to verify manifest signatures.
/// No private key is ever stored in this class or anywhere in the repository.
/// </summary>
public static class LauncherTrustStore
{
    /// <summary>
    /// Base64-encoded 32-byte Ed25519 public key pinned into the launcher binary.
    /// </summary>
    public const string EmbeddedLeaguePublicKeyBase64 = "+rOXGZxhLrTWqX7PNMy0f75lO9gg2uzZTqQnyCHY1YE=";

    /// <summary>
    /// Returns the decoded 32-byte pinned Ed25519 public key.
    /// </summary>
    public static byte[] GetPinnedPublicKeyBytes()
    {
        var bytes = Convert.FromBase64String(EmbeddedLeaguePublicKeyBase64);
        if (bytes.Length != Ed25519CryptoService.PublicKeySize)
        {
            throw new InvalidOperationException(
                $"Embedded league public key must decode to {Ed25519CryptoService.PublicKeySize} bytes, got {bytes.Length}.");
        }

        return bytes;
    }

    /// <summary>
    /// Returns the deterministic KeyId (first 8 bytes of SHA-256, lowercase hex) for the pinned public key.
    /// </summary>
    public static string GetPinnedKeyId() => Ed25519CryptoService.ComputeKeyId(GetPinnedPublicKeyBytes());
}
