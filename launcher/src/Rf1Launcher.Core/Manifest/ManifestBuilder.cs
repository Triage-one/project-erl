using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Rf1Launcher.Core.Crypto;

namespace Rf1Launcher.Core.Manifest;

/// <summary>
/// Scans a curated rFactor 1 installation, builds a deterministic <see cref="LeagueManifest"/>,
/// writes UTF-8 manifest.json, and signs its exact raw bytes with Ed25519 into manifest.sig.
/// </summary>
public sealed class ManifestBuilder
{
    public static readonly string[] RootBinaryExtensions = [".dll", ".asi", ".flt", ".m3d", ".ocx", ".ax"];
    public static readonly string[] DefaultIgnoredPluginLogPrefixes = ["Plugins/RFE/Log/"];
    public static readonly string[] DefaultAllowedPluginLogExtensions = [".txt", ".log"];
    // RFEWeather.dll rewrites rfeweather.ini at runtime via WritePrivateProfileString when
    // rFactor Dedicated.exe or host sessions run (multi/pract/gprix/champ weather keys),
    // and polls/deletes Plugins/RFE/Scripts/Weather/realtime.ini for external live-weather tools.
    public static readonly string[] DefaultIgnoredPluginRuntimeFiles =
    [
        "Plugins/RFE/Config/rfeweather.ini",
        "Plugins/RFE/Scripts/Weather/realtime.ini"
    ];

    private static readonly HashSet<string> PhysicsExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".hdv", ".tbc", ".pm", ".ini"
    };

    private static readonly HashSet<string> VehicleExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".veh", ".gen", ".cam"
    };

    private static readonly HashSet<string> TrackExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".tdf", ".gdb", ".scn", ".aiw"
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    /// <summary>
    /// Scans <see cref="ManifestBuildOptions.GameDir"/>, writes manifest.json, signs its raw UTF-8 bytes,
    /// and writes manifest.sig.
    /// </summary>
    public async Task<ManifestBuildResult> BuildAndSignAsync(
        ManifestBuildOptions options,
        byte[] privateSeed32,
        byte[] publicKey32,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.GameDir);

        var fullGameDir = Path.GetFullPath(options.GameDir);
        if (!Directory.Exists(fullGameDir))
        {
            throw new DirectoryNotFoundException($"Game directory not found: '{fullGameDir}'.");
        }

        var entriesByPath = new Dictionary<string, ManifestFileEntry>(StringComparer.OrdinalIgnoreCase);
        var rootDllAllowlist = new List<string>();

        // 1. Core binaries
        await TryAddFileAsync(fullGameDir, Path.Combine(fullGameDir, "rFactor.exe"), ManifestFileCategory.CoreBinary, entriesByPath, ct).ConfigureAwait(false);
        await TryAddFileAsync(fullGameDir, Path.Combine(fullGameDir, "rFactor Dedicated.exe"), ManifestFileCategory.CoreBinary, entriesByPath, ct).ConfigureAwait(false);

        // 2. Root DLLs / audio/video plugins
        foreach (var file in Directory.EnumerateFiles(fullGameDir, "*", SearchOption.TopDirectoryOnly))
        {
            ct.ThrowIfCancellationRequested();
            var ext = Path.GetExtension(file);
            if (Array.Exists(RootBinaryExtensions, e => string.Equals(e, ext, StringComparison.OrdinalIgnoreCase)))
            {
                await TryAddFileAsync(fullGameDir, file, ManifestFileCategory.RootDll, entriesByPath, ct).ConfigureAwait(false);
                rootDllAllowlist.Add(Path.GetFileName(file));
            }
        }
        rootDllAllowlist.Sort(StringComparer.OrdinalIgnoreCase);

        // 3. Plugins/** and ReplayFridge/Plugins/**
        await ScanPluginDirectoryAsync(fullGameDir, Path.Combine(fullGameDir, "Plugins"), entriesByPath, ct).ConfigureAwait(false);
        await ScanPluginDirectoryAsync(fullGameDir, Path.Combine(fullGameDir, "ReplayFridge", "Plugins"), entriesByPath, ct).ConfigureAwait(false);

        // 4. rFm/*.rfm
        var rfmDir = Path.Combine(fullGameDir, "rFm");
        if (Directory.Exists(rfmDir))
        {
            EnsureDirectoryNoEscapingSymlink(fullGameDir, rfmDir);
            foreach (var file in Directory.EnumerateFiles(rfmDir, "*.rfm", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                await TryAddFileAsync(fullGameDir, file, ManifestFileCategory.ModConfig, entriesByPath, ct).ConfigureAwait(false);
            }
        }

        // 5. Competitive files across GameData/** and ModData/**
        await ScanCompetitiveDirectoryAsync(fullGameDir, Path.Combine(fullGameDir, "GameData"), options.IncludeVehicleMas, entriesByPath, ct).ConfigureAwait(false);
        await ScanCompetitiveDirectoryAsync(fullGameDir, Path.Combine(fullGameDir, "ModData"), options.IncludeVehicleMas, entriesByPath, ct).ConfigureAwait(false);

        var sortedEntries = entriesByPath.Values
            .OrderBy(e => e.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var policy = new ManifestPolicy(
            RequireX86: true,
            AllowLargeAddressAware: options.AllowLargeAddressAware,
            RootDllAllowlist: rootDllAllowlist,
            IgnoredPluginLogPrefixes: DefaultIgnoredPluginLogPrefixes,
            AllowedPluginLogExtensions: DefaultAllowedPluginLogExtensions,
            IgnoredPluginRuntimeFiles: DefaultIgnoredPluginRuntimeFiles);

        var keyId = Ed25519CryptoService.ComputeKeyId(publicKey32);
        var manifest = new LeagueManifest(
            SchemaVersion: 1,
            ModId: options.ModId,
            GeneratedUtc: DateTimeOffset.UtcNow,
            SignerKeyId: keyId,
            Policy: policy,
            Entries: sortedEntries);

        var manifestPath = Path.GetFullPath(options.OutputManifestPath ?? Path.Combine(fullGameDir, "manifest.json"));
        var signaturePath = Path.GetFullPath(options.OutputSignaturePath ?? Path.Combine(fullGameDir, "manifest.sig"));

        EnsureParentDirectory(manifestPath);
        EnsureParentDirectory(signaturePath);

        var json = JsonSerializer.Serialize(manifest, JsonOptions);
        var rawManifestBytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(json);
        var signatureBase64 = Ed25519CryptoService.SignToBase64(rawManifestBytes, privateSeed32);
        var sigBytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(signatureBase64);

        var manifestTemp = $"{manifestPath}.{Guid.NewGuid():N}.tmp";
        var sigTemp = $"{signaturePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllBytesAsync(manifestTemp, rawManifestBytes, ct).ConfigureAwait(false);
            await File.WriteAllBytesAsync(sigTemp, sigBytes, ct).ConfigureAwait(false);

            File.Move(manifestTemp, manifestPath, overwrite: true);
            File.Move(sigTemp, signaturePath, overwrite: true);
        }
        catch
        {
            TryDeleteQuietly(manifestTemp);
            TryDeleteQuietly(sigTemp);
            throw;
        }

        var manifestSha256 = Convert.ToHexString(SHA256.HashData(rawManifestBytes)).ToLowerInvariant();
        return new ManifestBuildResult(manifest, manifestPath, signaturePath, manifestSha256, signatureBase64);
    }

    private static async Task ScanPluginDirectoryAsync(
        string fullGameDir,
        string pluginDir,
        Dictionary<string, ManifestFileEntry> entriesByPath,
        CancellationToken ct)
    {
        if (!Directory.Exists(pluginDir))
        {
            return;
        }

        EnsureDirectoryNoEscapingSymlink(fullGameDir, pluginDir);
        foreach (var subDir in Directory.EnumerateDirectories(pluginDir, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            EnsureDirectoryNoEscapingSymlink(fullGameDir, subDir);
        }

        foreach (var file in Directory.EnumerateFiles(pluginDir, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            var relPath = NormalizeAndValidateRelativePath(fullGameDir, file);
            if (IsIgnoredPluginLog(relPath, DefaultIgnoredPluginLogPrefixes, DefaultAllowedPluginLogExtensions) ||
                IsIgnoredPluginRuntimeFile(relPath, DefaultIgnoredPluginRuntimeFiles))
            {
                continue;
            }

            await AddValidatedFileAsync(fullGameDir, file, relPath, ManifestFileCategory.Plugin, entriesByPath, ct).ConfigureAwait(false);
        }
    }

    private static async Task ScanCompetitiveDirectoryAsync(
        string fullGameDir,
        string rootDir,
        bool includeVehicleMas,
        Dictionary<string, ManifestFileEntry> entriesByPath,
        CancellationToken ct)
    {
        if (!Directory.Exists(rootDir))
        {
            return;
        }

        EnsureDirectoryNoEscapingSymlink(fullGameDir, rootDir);

        foreach (var file in Directory.EnumerateFiles(rootDir, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            var ext = Path.GetExtension(file);
            var relPath = NormalizeAndValidateRelativePath(fullGameDir, file);

            ManifestFileCategory? category = null;
            if (PhysicsExtensions.Contains(ext))
            {
                category = ManifestFileCategory.Physics;
            }
            else if (VehicleExtensions.Contains(ext))
            {
                category = ManifestFileCategory.Vehicle;
            }
            else if (TrackExtensions.Contains(ext))
            {
                category = ManifestFileCategory.Track;
            }
            else if (includeVehicleMas && string.Equals(ext, ".mas", StringComparison.OrdinalIgnoreCase) && IsVehicleSharedOrScriptsMas(relPath))
            {
                category = ManifestFileCategory.Vehicle;
            }

            if (category.HasValue)
            {
                await AddValidatedFileAsync(fullGameDir, file, relPath, category.Value, entriesByPath, ct).ConfigureAwait(false);
            }
        }
    }

    internal static bool IsVehicleSharedOrScriptsMas(string normalizedRelPath)
    {
        return normalizedRelPath.Contains("/Vehicles/", StringComparison.OrdinalIgnoreCase)
            || normalizedRelPath.Contains("/Shared/", StringComparison.OrdinalIgnoreCase)
            || normalizedRelPath.Contains("/Scripts/", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsIgnoredPluginLog(
        string normalizedRelPath,
        IReadOnlyList<string>? logPrefixes,
        IReadOnlyList<string>? allowedExtensions)
    {
        if (logPrefixes is null || allowedExtensions is null)
        {
            return false;
        }

        var inLogPrefix = logPrefixes.Any(prefix =>
            normalizedRelPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        if (!inLogPrefix)
        {
            return false;
        }

        var ext = Path.GetExtension(normalizedRelPath);
        return allowedExtensions.Any(e => string.Equals(e, ext, StringComparison.OrdinalIgnoreCase));
    }

    internal static bool IsIgnoredPluginRuntimeFile(
        string normalizedRelPath,
        IReadOnlyList<string>? ignoredRuntimeFiles)
    {
        if (ignoredRuntimeFiles is null)
        {
            return false;
        }

        return ignoredRuntimeFiles.Any(path =>
            string.Equals(normalizedRelPath, path, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task TryAddFileAsync(
        string fullGameDir,
        string fullFilePath,
        ManifestFileCategory category,
        Dictionary<string, ManifestFileEntry> entriesByPath,
        CancellationToken ct)
    {
        if (!File.Exists(fullFilePath))
        {
            return;
        }

        var relPath = NormalizeAndValidateRelativePath(fullGameDir, fullFilePath);
        await AddValidatedFileAsync(fullGameDir, fullFilePath, relPath, category, entriesByPath, ct).ConfigureAwait(false);
    }

    private static async Task AddValidatedFileAsync(
        string fullGameDir,
        string fullFilePath,
        string relPath,
        ManifestFileCategory category,
        Dictionary<string, ManifestFileEntry> entriesByPath,
        CancellationToken ct)
    {
        EnsureNoEscapingSymlink(fullGameDir, fullFilePath);

        await using var stream = new FileStream(fullFilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        var sha256 = Convert.ToHexString(hash).ToLowerInvariant();
        entriesByPath[relPath] = new ManifestFileEntry(relPath, sha256, stream.Length, category, LockDuringSession: true);
    }

    internal static string NormalizeAndValidateRelativePath(string fullGameDir, string fullFilePath)
    {
        var resolvedPath = Path.GetFullPath(fullFilePath);
        var rootWithSep = fullGameDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!resolvedPath.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Path '{fullFilePath}' escapes game directory '{fullGameDir}'.");
        }

        var rel = Path.GetRelativePath(fullGameDir, resolvedPath).Replace('\\', '/');
        if (rel.StartsWith("../", StringComparison.Ordinal) || rel.Contains("/../", StringComparison.Ordinal) || rel == "..")
        {
            throw new InvalidOperationException($"Relative path '{rel}' contains invalid parent traversal.");
        }

        return rel;
    }

    internal const uint IoReparseTagMountPoint = 0xA0000003;
    internal const uint IoReparseTagSymlink = 0xA000000C;
    internal const uint IoReparseTagWof = 0x80000017;
    internal const uint IoReparseTagDedup = 0x80000013;

    private const uint FileAttributeReparsePoint = 0x0400;

    /// <summary>
    /// Returns <see langword="true"/> only for reparse tags that redirect filesystem paths
    /// (symbolic links and NTFS junctions / mount points). Benign Windows reparse tags such as
    /// OneDrive Files On-Demand cloud placeholders, CompactOS (<c>IO_REPARSE_TAG_WOF</c>), and
    /// NTFS deduplication return <see langword="false"/>.
    /// </summary>
    internal static bool IsLinkReparseTag(uint reparseTag) =>
        reparseTag is IoReparseTagSymlink or IoReparseTagMountPoint;

    internal static bool TryGetReparseTag(string fullPath, out uint reparseTag)
    {
        reparseTag = 0;
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(fullPath))
        {
            return false;
        }

        var queryPath = fullPath;
        if (queryPath.Length > 3)
        {
            queryPath = queryPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        if (queryPath.Length >= 240 && !queryPath.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            queryPath = @"\\?\" + queryPath;
        }

        var handle = FindFirstFileW(queryPath, out var findData);
        if (handle == new IntPtr(-1))
        {
            return false;
        }

        try
        {
            if ((findData.dwFileAttributes & FileAttributeReparsePoint) != 0)
            {
                reparseTag = findData.dwReserved0;
                return true;
            }

            return false;
        }
        finally
        {
            FindClose(handle);
        }
    }

    private static bool IsLinkReparsePoint(FileSystemInfo info, string normalizedPath)
    {
        if (info.LinkTarget is not null)
        {
            return true;
        }

        if ((info.Attributes & FileAttributes.ReparsePoint) == 0)
        {
            return false;
        }

        if (OperatingSystem.IsWindows() && TryGetReparseTag(normalizedPath, out var reparseTag))
        {
            return IsLinkReparseTag(reparseTag);
        }

        // Fail closed only if the OS reports a link target or reparse tag could not be inspected.
        return info.ResolveLinkTarget(returnFinalTarget: true) is not null;
    }

    internal static void EnsureNoEscapingSymlink(string fullGameDir, string fullFilePath)
    {
        var normalizedRoot = Path.GetFullPath(fullGameDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var rootWithSep = normalizedRoot + Path.DirectorySeparatorChar;
        var normalizedFile = Path.GetFullPath(fullFilePath);

        if (File.Exists(normalizedFile))
        {
            var fileInfo = new FileInfo(normalizedFile);
            if (IsLinkReparsePoint(fileInfo, normalizedFile))
            {
                var target = fileInfo.ResolveLinkTarget(returnFinalTarget: true);
                if (target is null)
                {
                    throw new InvalidOperationException($"Unresolvable symlink at '{fullFilePath}'.");
                }

                var resolvedTarget = Path.GetFullPath(target.FullName);
                if (!resolvedTarget.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException($"Symlink '{fullFilePath}' points outside game directory.");
                }
            }
        }

        var parentDir = Path.GetDirectoryName(normalizedFile);
        if (!string.IsNullOrEmpty(parentDir))
        {
            EnsureDirectoryNoEscapingSymlink(normalizedRoot, parentDir);
        }
    }

    internal static void EnsureDirectoryNoEscapingSymlink(string fullGameDir, string fullDirPath)
    {
        var normalizedRoot = Path.GetFullPath(fullGameDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var rootWithSep = normalizedRoot + Path.DirectorySeparatorChar;
        var current = Path.GetFullPath(fullDirPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        // Walk every ancestor directory strictly inside normalizedRoot up to (not including) normalizedRoot
        while (!string.IsNullOrEmpty(current)
            && !string.Equals(current, normalizedRoot, StringComparison.OrdinalIgnoreCase)
            && current.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            if (Directory.Exists(current))
            {
                var dirInfo = new DirectoryInfo(current);
                if (IsLinkReparsePoint(dirInfo, current))
                {
                    var target = dirInfo.ResolveLinkTarget(returnFinalTarget: true);
                    if (target is null)
                    {
                        throw new InvalidOperationException($"Unresolvable directory symlink or junction at '{current}'.");
                    }

                    var resolvedTarget = Path.GetFullPath(target.FullName).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (!string.Equals(resolvedTarget, normalizedRoot, StringComparison.OrdinalIgnoreCase)
                        && !resolvedTarget.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException($"Directory symlink or junction '{current}' points outside game directory.");
                    }
                }
            }

            current = Path.GetDirectoryName(current)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WIN32_FIND_DATAW
    {
        public uint dwFileAttributes;
        public uint ftCreationTimeLow;
        public uint ftCreationTimeHigh;
        public uint ftLastAccessTimeLow;
        public uint ftLastAccessTimeHigh;
        public uint ftLastWriteTimeLow;
        public uint ftLastWriteTimeHigh;
        public uint nFileSizeHigh;
        public uint nFileSizeLow;
        public uint dwReserved0;
        public uint dwReserved1;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string cFileName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
        public string cAlternateFileName;
    }

    [DllImport("kernel32.dll", EntryPoint = "FindFirstFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindFirstFileW(string lpFileName, out WIN32_FIND_DATAW lpFindFileData);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindClose(IntPtr hFindFile);

    private static void EnsureParentDirectory(string filePath)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
    }

    private static void TryDeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort temp cleanup.
        }
    }
}
