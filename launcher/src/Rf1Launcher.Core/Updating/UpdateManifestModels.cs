using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace Rf1Launcher.Core.Updating;

/// <summary>
/// Delta update manifest schema for Game/Mod packages hosted on GitHub Releases.
/// </summary>
public sealed record ModDeltaManifest
{
    public int SchemaVersion { get; init; } = 1;
    public string ModId { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public DateTimeOffset PublishedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public IReadOnlyList<ModDeltaFileEntry> Files { get; init; } = Array.Empty<ModDeltaFileEntry>();
}

/// <summary>
/// Single file entry inside a <see cref="ModDeltaManifest"/>.
/// </summary>
public sealed record ModDeltaFileEntry
{
    public string RelativePath { get; init; } = string.Empty;
    public string Sha256 { get; init; } = string.Empty;
    public long Size { get; init; }
    public string? AssetName { get; init; }
    public string? DownloadUrl { get; init; }
    public bool Optional { get; init; }
    public bool Deleted { get; init; }
    public bool Remove { get; init; }

    [JsonIgnore]
    public bool IsDeleteOperation => Deleted || Remove;
}

/// <summary>
/// Computed difference between a <see cref="ModDeltaManifest"/> and a local game directory.
/// </summary>
public sealed record ModDeltaDiffResult(
    IReadOnlyList<ModDeltaFileEntry> ChangedFiles,
    IReadOnlyList<ModDeltaFileEntry> DeletedEntries,
    int SkippedUnchangedCount,
    long TotalDownloadBytes);

/// <summary>
/// Strict path traversal and protected-directory guard for updater file operations.
/// </summary>
public static class UpdatePathGuard
{
    private static readonly string[] DefaultProtectedRoots =
    [
        "UserData",
        "SavedLogs",
        "LauncherData",
        "ReplayFridge/Replays",
        "Plugins/RFE/Log"
    ];

    private static readonly string[] PerPcExactRelativePaths =
    [
        "Config.ini",
        "Config.ini.bak",
        "F1CSpray.log",
        "Plugins/RFE/Config/rfeweather.ini",
        "Plugins/RFE/Scripts/Weather/realtime.ini"
    ];

    private static readonly string[] PerPcExcludedExtensions =
    [
        ".bak",
        ".log",
        ".dxvk-cache",
        ".tmp",
        ".vcr"
    ];

    private static readonly HashSet<string> WindowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    /// <summary>
    /// Validates and normalizes a manifest relative path to forward-slash form.
    /// Rejects absolute paths, drive letters, UNC roots, '..' traversal, reserved roots, and optional protected directories.
    /// </summary>
    public static bool TryValidateRelativePath(
        string? rawPath,
        out string normalizedPath,
        out string? errorReason,
        bool allowProtectedPaths = false)
    {
        normalizedPath = string.Empty;
        errorReason = null;

        if (string.IsNullOrWhiteSpace(rawPath))
        {
            errorReason = "Relative path is empty.";
            return false;
        }

        if (rawPath.IndexOf('\0') >= 0)
        {
            errorReason = "Relative path contains a null character.";
            return false;
        }

        var trimmed = rawPath.Trim();
        if (trimmed.StartsWith('/') || trimmed.StartsWith('\\') || Path.IsPathRooted(trimmed))
        {
            errorReason = $"Absolute or rooted paths are forbidden: '{rawPath}'.";
            return false;
        }

        // Reject Windows drive letters like C:foo or C:/foo regardless of OS
        if (trimmed.Length >= 2 && trimmed[1] == ':' && char.IsLetter(trimmed[0]))
        {
            errorReason = $"Drive-letter paths are forbidden: '{rawPath}'.";
            return false;
        }

        var unified = trimmed.Replace('\\', '/');
        if (unified.StartsWith('/') || unified.EndsWith('/'))
        {
            errorReason = $"Relative path cannot start or end with a separator: '{rawPath}'.";
            return false;
        }

        var segments = unified.Split('/');
        foreach (var segment in segments)
        {
            if (segment.Length == 0 || segment == "." || segment == "..")
            {
                errorReason = $"Path traversal or empty segment detected: '{rawPath}'.";
                return false;
            }

            if (segment.Contains(':'))
            {
                errorReason = $"Colon or alternate data stream syntax is forbidden: '{rawPath}'.";
                return false;
            }

            var baseName = segment.Split('.')[0];
            if (WindowsReservedNames.Contains(baseName))
            {
                errorReason = $"Reserved device name '{segment}' is forbidden in path '{rawPath}'.";
                return false;
            }
        }

        normalizedPath = string.Join('/', segments);

        if (!allowProtectedPaths && IsProtectedPath(normalizedPath))
        {
            errorReason = $"Path '{normalizedPath}' targets a protected user/launcher directory.";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Returns true if the normalized relative path falls inside UserData/, SavedLogs/, or LauncherData/.
    /// </summary>
    public static bool IsProtectedPath(string normalizedPath)
    {
        if (string.IsNullOrWhiteSpace(normalizedPath))
        {
            return false;
        }

        var firstSegment = normalizedPath.Split('/', '\\')[0];
        return string.Equals(firstSegment, "UserData", StringComparison.OrdinalIgnoreCase)
            || string.Equals(firstSegment, "SavedLogs", StringComparison.OrdinalIgnoreCase)
            || string.Equals(firstSegment, "LauncherData", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns true if the normalized relative path is a per-PC config, profile, log, cache, replay, or backup file
    /// that must never be flagged as outdated, overwritten, or deleted by mod delta updates.
    /// </summary>
    public static bool IsPerPcOrRuntimeExcluded(string normalizedPath)
    {
        if (string.IsNullOrWhiteSpace(normalizedPath))
        {
            return false;
        }

        var normalized = normalizedPath.Replace('\\', '/').TrimStart('/');

        foreach (var root in DefaultProtectedRoots)
        {
            if (normalized.Equals(root, StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        foreach (var exact in PerPcExactRelativePaths)
        {
            if (string.Equals(normalized, exact, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        foreach (var ext in PerPcExcludedExtensions)
        {
            if (normalized.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Validates <paramref name="relativePath"/> and resolves the safe full path inside <paramref name="rootDir"/>.
    /// Throws <see cref="InvalidDataException"/> if validation fails or the resolved path escapes <paramref name="rootDir"/>.
    /// </summary>
    public static string ValidateAndResolveSafePath(
        string rootDir,
        string? relativePath,
        bool allowProtectedPaths = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDir);

        if (!TryValidateRelativePath(relativePath, out var normalized, out var errorReason, allowProtectedPaths))
        {
            throw new InvalidDataException(errorReason ?? $"Invalid relative path '{relativePath}'.");
        }

        var fullRoot = Path.GetFullPath(rootDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var rootWithSep = fullRoot + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(Path.Combine(fullRoot, normalized.Replace('/', Path.DirectorySeparatorChar)));

        if (!candidate.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Path '{relativePath}' resolves outside target root '{fullRoot}'.");
        }

        return candidate;
    }

    public static bool IsValidSha256Hex(string? sha256)
    {
        if (string.IsNullOrWhiteSpace(sha256))
        {
            return false;
        }

        var trimmed = sha256.Trim();
        if (trimmed.Length != 64)
        {
            return false;
        }

        foreach (var ch in trimmed)
        {
            var isHex = (ch is >= '0' and <= '9')
                || (ch is >= 'a' and <= 'f')
                || (ch is >= 'A' and <= 'F');
            if (!isHex)
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// Validates delta manifests and computes minimal local file diffs against a target game directory.
/// </summary>
public static class ModDeltaManifestHelper
{
    /// <summary>
    /// Validates every entry in <paramref name="manifest"/> (schema, unique paths, traversal, protected paths, SHA-256).
    /// When <paramref name="skipPerPcProtectedEntries"/> is true, valid per-PC/runtime entries (Config.ini, logs, caches, UserData/, etc.)
    /// are allowed to exist in the manifest and skipped during diffing, while path traversal and unsafe paths are still strictly rejected.
    /// </summary>
    public static void ValidateManifest(
        ModDeltaManifest manifest,
        bool allowProtectedPaths = false,
        bool skipPerPcProtectedEntries = false)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        if (manifest.SchemaVersion != 1)
        {
            throw new InvalidDataException($"Unsupported delta manifest schema version: {manifest.SchemaVersion}.");
        }

        if (manifest.Files is null)
        {
            throw new InvalidDataException("Delta manifest 'files' list is missing.");
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in manifest.Files)
        {
            if (entry is null)
            {
                throw new InvalidDataException("Delta manifest contains a null file entry.");
            }

            // Always validate path traversal/syntax first; only allow protected paths through if skipPerPcProtectedEntries is enabled
            if (!UpdatePathGuard.TryValidateRelativePath(
                    entry.RelativePath,
                    out var normalized,
                    out var errorReason,
                    allowProtectedPaths: allowProtectedPaths || skipPerPcProtectedEntries))
            {
                throw new InvalidDataException(errorReason ?? $"Invalid relative path '{entry.RelativePath}'.");
            }

            if (skipPerPcProtectedEntries && UpdatePathGuard.IsPerPcOrRuntimeExcluded(normalized))
            {
                continue;
            }

            if (!seen.Add(normalized))
            {
                throw new InvalidDataException($"Delta manifest contains duplicate relative path '{normalized}'.");
            }

            if (!entry.IsDeleteOperation)
            {
                if (entry.Size < 0)
                {
                    throw new InvalidDataException($"Delta entry '{normalized}' has negative size ({entry.Size}).");
                }

                if (!UpdatePathGuard.IsValidSha256Hex(entry.Sha256))
                {
                    throw new InvalidDataException($"Delta entry '{normalized}' has invalid SHA-256 digest '{entry.Sha256}'.");
                }
            }
        }
    }

    /// <summary>
    /// Computes the minimal delta diff against <paramref name="gameDir"/>.
    /// Returns ONLY missing or SHA-256 mismatched files — unchanged files (even multi-GB) and per-PC/protected files are skipped completely.
    /// </summary>
    public static async Task<ModDeltaDiffResult> ComputeLocalDiffAsync(
        ModDeltaManifest manifest,
        string gameDir,
        bool allowProtectedPaths = false,
        CancellationToken ct = default,
        bool skipPerPcProtectedEntries = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        ValidateManifest(manifest, allowProtectedPaths, skipPerPcProtectedEntries);

        var changed = new List<ModDeltaFileEntry>();
        var deleted = new List<ModDeltaFileEntry>();
        var skipped = 0;
        long totalDownloadBytes = 0;

        var gameDirExists = Directory.Exists(gameDir);

        foreach (var entry in manifest.Files)
        {
            ct.ThrowIfCancellationRequested();

            if (skipPerPcProtectedEntries &&
                UpdatePathGuard.TryValidateRelativePath(entry.RelativePath, out var normalizedRel, out _, allowProtectedPaths: true) &&
                UpdatePathGuard.IsPerPcOrRuntimeExcluded(normalizedRel))
            {
                skipped++;
                continue;
            }

            var localPath = UpdatePathGuard.ValidateAndResolveSafePath(gameDir, entry.RelativePath, allowProtectedPaths);

            if (entry.IsDeleteOperation)
            {
                if (gameDirExists && File.Exists(localPath))
                {
                    deleted.Add(entry);
                }
                else
                {
                    skipped++;
                }
                continue;
            }

            if (!gameDirExists || !File.Exists(localPath))
            {
                changed.Add(entry);
                totalDownloadBytes += Math.Max(0, entry.Size);
                continue;
            }

            var fileInfo = new FileInfo(localPath);
            if (entry.Size > 0 && fileInfo.Length != entry.Size)
            {
                changed.Add(entry);
                totalDownloadBytes += entry.Size;
                continue;
            }

            var localSha = await ComputeFileSha256Async(localPath, ct);
            if (!string.Equals(localSha, entry.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                changed.Add(entry);
                totalDownloadBytes += Math.Max(0, entry.Size);
                continue;
            }

            skipped++;
        }

        return new ModDeltaDiffResult(changed, deleted, skipped, totalDownloadBytes);
    }

    public static async Task<string> ComputeFileSha256Async(string filePath, CancellationToken ct = default)
    {
        await using var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite,
            bufferSize: 1024 * 128,
            useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, ct);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
