using System.Text.Json.Serialization;

namespace Rf1Launcher.Core.Manifest;

/// <summary>
/// Categorizes files tracked in a signed league integrity manifest.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ManifestFileCategory
{
    CoreBinary,
    RootDll,
    Plugin,
    ModConfig,
    Physics,
    Vehicle,
    Track
}

/// <summary>
/// Policy rules embedded in the signed league manifest.
/// </summary>
public sealed record ManifestPolicy(
    bool RequireX86 = true,
    bool AllowLargeAddressAware = false,
    IReadOnlyList<string>? RootDllAllowlist = null,
    IReadOnlyList<string>? IgnoredPluginLogPrefixes = null,
    IReadOnlyList<string>? AllowedPluginLogExtensions = null,
    IReadOnlyList<string>? IgnoredPluginRuntimeFiles = null);

/// <summary>
/// Single file entry in a signed league manifest.
/// </summary>
public sealed record ManifestFileEntry(
    string RelativePath,
    string Sha256,
    long SizeBytes,
    ManifestFileCategory Category,
    bool LockDuringSession = true);

/// <summary>
/// Canonical league integrity manifest serialized to manifest.json and signed into manifest.sig.
/// </summary>
public sealed record LeagueManifest(
    int SchemaVersion,
    string ModId,
    DateTimeOffset GeneratedUtc,
    string SignerKeyId,
    ManifestPolicy Policy,
    IReadOnlyList<ManifestFileEntry> Entries);

/// <summary>
/// Options controlling manifest generation and signing.
/// </summary>
public sealed record ManifestBuildOptions(
    string GameDir,
    string ModId = "F1_Challenge_1999_2002_v2",
    string? OutputManifestPath = null,
    string? OutputSignaturePath = null,
    bool AllowLargeAddressAware = false,
    bool IncludeVehicleMas = true);

/// <summary>
/// Output of <see cref="ManifestBuilder.BuildAndSignAsync"/>.
/// </summary>
public sealed record ManifestBuildResult(
    LeagueManifest Manifest,
    string ManifestPath,
    string SignaturePath,
    string ManifestSha256,
    string SignatureBase64);

/// <summary>
/// Result of verifying manifest.json and manifest.sig against a trusted Ed25519 public key.
/// </summary>
public sealed record ManifestVerificationResult(
    bool IsValid,
    string? FailureReason,
    LeagueManifest? Manifest,
    string? ManifestSha256);
