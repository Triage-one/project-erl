using System.Globalization;
using System.Text.Json.Serialization;

namespace Rf1Launcher.Core.Updating;

/// <summary>
/// Outcome of checking GitHub Releases for a launcher or mod update.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum UpdateCheckStatus
{
    UpToDate,
    UpdateAvailable,
    Offline,
    RateLimited,
    Error
}

/// <summary>
/// Granular stage reported during update checks, downloads, verification, and installation.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum UpdateStage
{
    Idle,
    Checking,
    Downloading,
    Verifying,
    Applying,
    Completed,
    Failed,
    Cancelled
}

/// <summary>
/// Represents an asset attached to a GitHub Release.
/// </summary>
public sealed record GitHubReleaseAsset(
    string Name,
    long Size,
    string BrowserDownloadUrl,
    string? Digest = null);

/// <summary>
/// Parsed metadata for a GitHub Release returned by /releases/latest.
/// </summary>
public sealed record GitHubReleaseInfo(
    string TagName,
    string Version,
    string Name,
    string Body,
    string HtmlUrl,
    DateTimeOffset? PublishedAt,
    IReadOnlyList<GitHubReleaseAsset> Assets,
    int? RateLimitRemaining = null,
    DateTimeOffset? RateLimitResetUtc = null);

/// <summary>
/// Result of checking whether a newer launcher release is available.
/// </summary>
public sealed record LauncherUpdateCheckResult(
    UpdateCheckStatus Status,
    string LocalVersion,
    string? LatestVersion,
    GitHubReleaseInfo? Release,
    string Message,
    bool IsDryRun = false,
    DateTimeOffset? CheckedAtUtc = null);

/// <summary>
/// Result of checking whether a newer mod release / delta manifest is available.
/// </summary>
public sealed record ModDeltaCheckResult(
    UpdateCheckStatus Status,
    string LocalVersion,
    string? LatestVersion,
    GitHubReleaseInfo? Release,
    ModDeltaManifest? Manifest,
    IReadOnlyList<ModDeltaFileEntry> ChangedFiles,
    long TotalDownloadBytes,
    int SkippedUnchangedCount,
    IReadOnlyList<string> DeletedPaths,
    string Message,
    bool IsDryRun = false,
    DateTimeOffset? CheckedAtUtc = null,
    bool SignatureVerified = false);

/// <summary>
/// Progress snapshot emitted while downloading or applying an update.
/// </summary>
public sealed record UpdateProgress(
    UpdateStage Stage,
    string CurrentFile,
    long BytesReceived,
    long TotalBytes,
    int FilesCompleted,
    int TotalFiles,
    double Percent,
    string Message,
    double BytesPerSecond = 0,
    double? EstimatedRemainingSeconds = null);

/// <summary>
/// Describes a staged launcher update and the generated external helper script plan.
/// </summary>
public sealed record UpdateApplyPlan(
    string TargetVersion,
    string DownloadUrl,
    string AssetName,
    string TempDir,
    string DownloadedFilePath,
    string HelperScriptPath,
    string AppDir,
    string TargetExecutablePath,
    int CurrentProcessId,
    string BackupDir,
    string? ExpectedSha256 = null,
    string? ExpectedEd25519SignatureBase64 = null,
    bool IsZipArchive = false);

/// <summary>
/// Result of downloading, verifying, and staging a launcher update.
/// </summary>
public sealed record LauncherUpdateStageResult(
    bool Success,
    UpdateApplyPlan? Plan,
    string? ActualSha256,
    bool SignatureVerified,
    string Message);

/// <summary>
/// Result of applying a game/mod delta update.
/// </summary>
public sealed record ModDeltaApplyResult(
    bool Success,
    int FilesUpdated,
    int FilesSkipped,
    int FilesDeleted,
    long BytesDownloaded,
    string Message,
    IReadOnlyList<string>? UpdatedRelativePaths = null,
    long NetworkBytesDownloaded = 0);

/// <summary>
/// Parsed Semantic Version (major.minor.patch[-prerelease][+build]) supporting optional leading 'v'.
/// </summary>
public sealed class SemanticVersion : IComparable<SemanticVersion>, IEquatable<SemanticVersion>
{
    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }
    public int Revision { get; }
    public IReadOnlyList<string> PreReleaseIdentifiers { get; }
    public string? BuildMetadata { get; }
    public string NormalizedString { get; }

    public bool IsPreRelease => PreReleaseIdentifiers.Count > 0;

    private SemanticVersion(
        int major,
        int minor,
        int patch,
        int revision,
        IReadOnlyList<string> preReleaseIdentifiers,
        string? buildMetadata)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        Revision = revision;
        PreReleaseIdentifiers = preReleaseIdentifiers;
        BuildMetadata = buildMetadata;

        var core = revision > 0 ? $"{Major}.{Minor}.{Patch}.{Revision}" : $"{Major}.{Minor}.{Patch}";
        NormalizedString = preReleaseIdentifiers.Count > 0
            ? $"{core}-{string.Join('.', preReleaseIdentifiers)}"
            : core;
    }

    /// <summary>
    /// Safely parses a version string such as "v3.0.0", "3.0.1", "3.1.0-beta.1", or "3.1.0-rc.1+build.42".
    /// </summary>
    public static bool TryParse(string? input, out SemanticVersion? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var raw = input.Trim();
        if (raw.StartsWith('v') || raw.StartsWith('V'))
        {
            raw = raw[1..].TrimStart();
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string? buildMetadata = null;
        var plusIdx = raw.IndexOf('+');
        if (plusIdx >= 0)
        {
            buildMetadata = raw[(plusIdx + 1)..];
            if (string.IsNullOrWhiteSpace(buildMetadata))
            {
                return false;
            }
            raw = raw[..plusIdx];
        }

        var preReleaseIdentifiers = Array.Empty<string>();
        var dashIdx = raw.IndexOf('-');
        if (dashIdx >= 0)
        {
            var prePart = raw[(dashIdx + 1)..];
            if (string.IsNullOrWhiteSpace(prePart))
            {
                return false;
            }

            var splitPre = prePart.Split('.');
            foreach (var id in splitPre)
            {
                if (string.IsNullOrEmpty(id) || !IsValidPreReleaseIdentifier(id))
                {
                    return false;
                }
            }

            preReleaseIdentifiers = splitPre;
            raw = raw[..dashIdx];
        }

        var coreParts = raw.Split('.');
        if (coreParts.Length is < 2 or > 4)
        {
            return false;
        }

        if (!TryParseNonNegativeInt(coreParts[0], out var major) ||
            !TryParseNonNegativeInt(coreParts[1], out var minor))
        {
            return false;
        }

        var patch = 0;
        if (coreParts.Length >= 3 && !TryParseNonNegativeInt(coreParts[2], out patch))
        {
            return false;
        }

        var revision = 0;
        if (coreParts.Length == 4 && !TryParseNonNegativeInt(coreParts[3], out revision))
        {
            return false;
        }

        version = new SemanticVersion(major, minor, patch, revision, preReleaseIdentifiers, buildMetadata);
        return true;
    }

    private static bool TryParseNonNegativeInt(string part, out int value)
    {
        value = 0;
        if (string.IsNullOrEmpty(part))
        {
            return false;
        }

        foreach (var ch in part)
        {
            if (ch is < '0' or > '9')
            {
                return false;
            }
        }

        return int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static bool IsValidPreReleaseIdentifier(string id)
    {
        foreach (var ch in id)
        {
            var valid = (ch is >= '0' and <= '9')
                || (ch is >= 'a' and <= 'z')
                || (ch is >= 'A' and <= 'Z')
                || ch == '-';
            if (!valid)
            {
                return false;
            }
        }

        return true;
    }

    public int CompareTo(SemanticVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        var cmp = Major.CompareTo(other.Major);
        if (cmp != 0) return cmp;

        cmp = Minor.CompareTo(other.Minor);
        if (cmp != 0) return cmp;

        cmp = Patch.CompareTo(other.Patch);
        if (cmp != 0) return cmp;

        cmp = Revision.CompareTo(other.Revision);
        if (cmp != 0) return cmp;

        // Stable release > pre-release
        if (!IsPreRelease && !other.IsPreRelease) return 0;
        if (!IsPreRelease) return 1;
        if (!other.IsPreRelease) return -1;

        var count = Math.Min(PreReleaseIdentifiers.Count, other.PreReleaseIdentifiers.Count);
        for (var i = 0; i < count; i++)
        {
            var a = PreReleaseIdentifiers[i];
            var b = other.PreReleaseIdentifiers[i];

            var aIsNum = int.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out var aNum);
            var bIsNum = int.TryParse(b, NumberStyles.None, CultureInfo.InvariantCulture, out var bNum);

            if (aIsNum && bIsNum)
            {
                cmp = aNum.CompareTo(bNum);
                if (cmp != 0) return cmp;
            }
            else if (aIsNum)
            {
                // Numeric identifiers always have lower precedence than non-numeric identifiers
                return -1;
            }
            else if (bIsNum)
            {
                return 1;
            }
            else
            {
                cmp = string.CompareOrdinal(a, b);
                if (cmp != 0) return cmp;
            }
        }

        return PreReleaseIdentifiers.Count.CompareTo(other.PreReleaseIdentifiers.Count);
    }

    public bool Equals(SemanticVersion? other) => other is not null && CompareTo(other) == 0;

    public override bool Equals(object? obj) => obj is SemanticVersion other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Major);
        hash.Add(Minor);
        hash.Add(Patch);
        hash.Add(Revision);
        foreach (var id in PreReleaseIdentifiers)
        {
            hash.Add(id, StringComparer.Ordinal);
        }
        return hash.ToHashCode();
    }

    public override string ToString() => NormalizedString;
}

/// <summary>
/// Safe semantic version comparator for strings and <see cref="SemanticVersion"/> instances.
/// </summary>
public sealed class SemanticVersionComparer : IComparer<string>, IComparer<SemanticVersion>
{
    public static SemanticVersionComparer Instance { get; } = new();

    public int Compare(SemanticVersion? x, SemanticVersion? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;
        return x.CompareTo(y);
    }

    public int Compare(string? x, string? y)
    {
        var xOk = SemanticVersion.TryParse(x, out var vx);
        var yOk = SemanticVersion.TryParse(y, out var vy);

        if (xOk && yOk)
        {
            return vx!.CompareTo(vy);
        }

        if (xOk != yOk)
        {
            return xOk ? 1 : -1;
        }

        return string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsNewerVersion(string? candidateVersion, string? currentVersion)
    {
        if (!SemanticVersion.TryParse(candidateVersion, out var candidate))
        {
            return false;
        }

        if (!SemanticVersion.TryParse(currentVersion, out var current))
        {
            return false;
        }

        return candidate!.CompareTo(current!) > 0;
    }

    public static string NormalizeTag(string? rawVersion)
    {
        if (SemanticVersion.TryParse(rawVersion, out var parsed) && parsed is not null)
        {
            return $"v{parsed.NormalizedString}";
        }

        return string.IsNullOrWhiteSpace(rawVersion)
            ? "v0.0.0"
            : (rawVersion.Trim().StartsWith('v') || rawVersion.Trim().StartsWith('V')
                ? rawVersion.Trim()
                : $"v{rawVersion.Trim()}");
    }
}
