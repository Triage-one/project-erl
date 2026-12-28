using System.Security.Cryptography;
using System.Text.Json;
using Rf1Launcher.Core.Crypto;

namespace Rf1Launcher.Core.Manifest;

/// <summary>
/// Verifies detached Ed25519 manifest signatures over the exact raw UTF-8 bytes of manifest.json
/// before parsing JSON.
/// </summary>
public static class ManifestVerifier
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    /// <summary>
    /// Verifies <paramref name="signaturePath"/> against the raw bytes of <paramref name="manifestPath"/>
    /// using <paramref name="trustedPublicKey"/>, and only then deserializes the manifest.
    /// </summary>
    public static async Task<ManifestVerificationResult> VerifyFilesAsync(
        string manifestPath,
        string signaturePath,
        ReadOnlyMemory<byte> trustedPublicKey,
        CancellationToken ct = default)
    {
        if (!File.Exists(manifestPath))
        {
            return new ManifestVerificationResult(false, $"Manifest file not found: '{manifestPath}'.", null, null);
        }

        if (!File.Exists(signaturePath))
        {
            return new ManifestVerificationResult(false, $"Signature file not found: '{signaturePath}'.", null, null);
        }

        var rawManifestBytes = await File.ReadAllBytesAsync(manifestPath, ct);
        var signatureBase64 = await File.ReadAllTextAsync(signaturePath, ct);

        // Verify signature over exact raw UTF-8 bytes BEFORE parsing JSON
        if (!Ed25519CryptoService.VerifyBase64(rawManifestBytes, signatureBase64, trustedPublicKey.Span))
        {
            return new ManifestVerificationResult(false, "Ed25519 signature verification failed.", null, null);
        }

        var manifestSha256 = Convert.ToHexString(SHA256.HashData(rawManifestBytes)).ToLowerInvariant();

        LeagueManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<LeagueManifest>(rawManifestBytes, JsonOptions);
        }
        catch (Exception ex)
        {
            return new ManifestVerificationResult(false, $"Manifest JSON deserialization failed: {ex.Message}", null, manifestSha256);
        }

        if (manifest is null || manifest.SchemaVersion != 1 || manifest.Policy is null || manifest.Entries is null)
        {
            return new ManifestVerificationResult(false, "Manifest schema is invalid or unsupported.", null, manifestSha256);
        }

        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in manifest.Entries)
        {
            if (entry is null)
            {
                return new ManifestVerificationResult(false, "Manifest contains a null entry.", null, manifestSha256);
            }

            if (!IsValidCanonicalRelativePath(entry.RelativePath))
            {
                return new ManifestVerificationResult(false, $"Manifest contains invalid relative path '{entry.RelativePath}'.", null, manifestSha256);
            }

            if (!seenPaths.Add(entry.RelativePath))
            {
                return new ManifestVerificationResult(false, $"Manifest contains duplicate relative path '{entry.RelativePath}'.", null, manifestSha256);
            }

            if (entry.SizeBytes < 0)
            {
                return new ManifestVerificationResult(false, $"Manifest entry '{entry.RelativePath}' has negative SizeBytes ({entry.SizeBytes}).", null, manifestSha256);
            }

            if (!IsValidSha256Hex(entry.Sha256))
            {
                return new ManifestVerificationResult(false, $"Manifest entry '{entry.RelativePath}' has invalid SHA-256 hex digest.", null, manifestSha256);
            }
        }

        return new ManifestVerificationResult(true, null, manifest, manifestSha256);
    }

    private static bool IsValidCanonicalRelativePath(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)
            || relativePath.Contains('\\')
            || relativePath.StartsWith('/')
            || relativePath.EndsWith('/')
            || relativePath.Contains('\0')
            || Path.IsPathRooted(relativePath))
        {
            return false;
        }

        var segments = relativePath.Split('/');
        foreach (var segment in segments)
        {
            if (segment.Length == 0 || segment == "." || segment == ".." || segment.Contains(':'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsValidSha256Hex(string? sha256)
    {
        if (string.IsNullOrEmpty(sha256) || sha256.Length != 64)
        {
            return false;
        }

        foreach (var ch in sha256)
        {
            if (!Uri.IsHexDigit(ch))
            {
                return false;
            }
        }

        return true;
    }
}
