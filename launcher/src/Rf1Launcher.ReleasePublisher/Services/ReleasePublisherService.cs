using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Rf1Launcher.Core.Crypto;
using Rf1Launcher.Core.Updating;

namespace Rf1Launcher.ReleasePublisher.Services;

public sealed record ReleasePublishInput
{
    public string Repository { get; init; } = ReleasePublisherService.DefaultRepository;
    public string TagName { get; init; } = "v4.1.2";
    public string ReleaseTitle { get; init; } = string.Empty;
    public string ReleaseNotes { get; init; } = string.Empty;
    public string ModId { get; init; } = ReleasePublisherService.DefaultModId;
    public string? LauncherInputPath { get; init; }
    public string? ModPatchFolderPath { get; init; }
    public IReadOnlyList<string> ExtraAssetPaths { get; init; } = Array.Empty<string>();
    public string StagingDirectory { get; init; } = string.Empty;
    public bool IsDraft { get; init; } = true;
    public bool IsPreRelease { get; init; }
    public bool ForcePackageModAsZip { get; init; }
    public string? PreviousManifestPath { get; init; }
    public bool EmitDeletedEntries { get; init; }
    public bool IsBaseGameRelease { get; init; }
    public long MaxArchiveSplitBytes { get; init; } = ReleasePublisherService.DefaultMaxArchiveSplitBytes;
}

public sealed record ReleaseAssetHashEntry(
    string AssetName,
    string RelativePath,
    string Sha256,
    long SizeBytes,
    string Kind);

public sealed record ReleaseHashesDocument(
    int SchemaVersion,
    string Repository,
    string TagName,
    DateTimeOffset GeneratedAtUtc,
    string? ManifestAssetName,
    string? ManifestSha256,
    IReadOnlyList<ReleaseAssetHashEntry> Assets);

public sealed record GenerateManifestResult(
    bool Success,
    string StagingDirectory,
    string ManifestPath,
    string ReleaseHashesPath,
    string ChecksumsPath,
    ModDeltaManifest? Manifest,
    IReadOnlyList<ReleaseAssetHashEntry> Assets,
    string Message,
    int SkippedPerPcCount = 0,
    IReadOnlyList<string>? SkippedPerPcFiles = null,
    int CarriedForwardUnchangedCount = 0,
    int DeltaChangedCount = 0);

public sealed record SignedArtifactInfo(
    string ArtifactName,
    string SignatureFileName,
    string SignatureBase64,
    bool Verified);

public sealed record SignManifestResult(
    bool Success,
    string KeyId,
    string PublicKeyBase64,
    IReadOnlyList<SignedArtifactInfo> SignedArtifacts,
    string Message);

public sealed record PublishProgress(
    string Stage,
    string CurrentItem,
    long BytesSent,
    long TotalBytes,
    int ItemsCompleted,
    int TotalItems,
    double Percent,
    string Message);

public sealed record PublishReleaseResult(
    bool Success,
    long ReleaseId,
    string ReleaseUrl,
    bool IsDraft,
    bool IsPreRelease,
    IReadOnlyList<string> UploadedAssets,
    string Message);

public sealed class ReleasePublisherService : IDisposable
{
    public const string DefaultRepository = "Triage-one/project-erl";
    public const string DefaultModId = "F1_Challenge_1999_2002_v4";
    public const string ModManifestFileName = "mod-update-manifest.json";
    public const string ModManifestSigFileName = "mod-update-manifest.json.sig";
    public const string LegacyManifestFileName = "manifest.json";
    public const string LegacyManifestSigFileName = "manifest.json.sig";
    public const string ReleaseHashesFileName = "release_hashes.json";
    public const string ChecksumsFileName = "checksums.txt";
    public const int AutoZipModFileThreshold = 10;
    public const long MaxGitHubAssetBytes = 2L * 1024 * 1024 * 1024;
    /// <summary>
    /// Default target max size per split archive part (~1.72 GiB), keeping comfortable headroom under GitHub's 2 GiB cap.
    /// </summary>
    public const long DefaultMaxArchiveSplitBytes = 1_850_000_000L;
    public const string UserAgentValue = "Rf1Launcher-ReleasePublisher/1.0";
    public const string GitHubAcceptValue = "application/vnd.github+json";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly HashSet<string> BlockedGitFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git",
        ".gitignore",
        ".gitattributes",
        ".gitmodules"
    };

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly long _maxAssetBytes;

    public ReleasePublisherService(
        HttpClient? httpClient = null,
        long maxAssetBytes = MaxGitHubAssetBytes)
    {
        if (maxAssetBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAssetBytes));
        }

        _maxAssetBytes = maxAssetBytes;
        if (httpClient is not null)
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            _httpClient = new HttpClient
            {
                Timeout = TimeSpan.FromMinutes(30)
            };
            _ownsHttpClient = true;
        }
    }

    public ReleasePublisherService(
        HttpMessageHandler handler,
        long maxAssetBytes = MaxGitHubAssetBytes)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (maxAssetBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAssetBytes));
        }

        _maxAssetBytes = maxAssetBytes;
        _httpClient = new HttpClient(handler, disposeHandler: false)
        {
            Timeout = TimeSpan.FromMinutes(30)
        };
        _ownsHttpClient = true;
    }

    public static (string Owner, string Repo) ParseRepository(string repository)
    {
        if (string.IsNullOrWhiteSpace(repository))
        {
            throw new ArgumentException("Target repository is required (expected 'owner/repo').", nameof(repository));
        }

        var parts = repository.Trim().Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || string.IsNullOrWhiteSpace(parts[0]) || string.IsNullOrWhiteSpace(parts[1]))
        {
            throw new ArgumentException($"Invalid GitHub repository '{repository}'. Expected 'owner/repo'.", nameof(repository));
        }

        return (parts[0], parts[1]);
    }

    public static string GetDefaultStagingDirectory(string tagName)
    {
        var safeTag = SanitizeSegment(string.IsNullOrWhiteSpace(tagName) ? "v4.1.2" : tagName);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Rf1Launcher", "ReleaseStaging", safeTag);
    }

    /// <summary>
    /// Validates a single path (directory or file) and optional relative segments against safety guardrails:
    /// blocks private keys (*.key, *.pem, *.priv*, *private*.json, admin-keys), .git folders/metadata,
    /// and files exceeding GitHub's 2 GB per-asset limit.
    /// </summary>
    public void ValidateEntrySafety(string fullPath, string? relativePath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fullPath);

        var candidate = relativePath ?? fullPath;
        var unified = candidate.Replace('\\', '/');
        var segments = unified.Split('/', StringSplitOptions.RemoveEmptyEntries);

        foreach (var segment in segments)
        {
            if (string.Equals(segment, ".git", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Blocked by safety guardrail: '.git' folder or metadata detected at '{candidate}'.");
            }

            if (string.Equals(segment, "admin-keys", StringComparison.OrdinalIgnoreCase) ||
                segment.StartsWith("admin-keys.", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Blocked by safety guardrail: 'admin-keys' path detected at '{candidate}'.");
            }
        }

        var fileName = Path.GetFileName(fullPath);
        if (string.IsNullOrEmpty(fileName))
        {
            return;
        }

        if (BlockedGitFileNames.Contains(fileName))
        {
            throw new InvalidOperationException(
                $"Blocked by safety guardrail: Git metadata file '{candidate}' is not allowed in release assets.");
        }

        if (IsForbiddenSecretFileName(fileName))
        {
            throw new InvalidOperationException(
                $"Blocked by safety guardrail: private key / secret file '{candidate}' is strictly forbidden.");
        }

        if (File.Exists(fullPath))
        {
            var info = new FileInfo(fullPath);
            if (info.Length > _maxAssetBytes)
            {
                throw new InvalidOperationException(
                    $"Blocked by safety guardrail: asset '{candidate}' ({FormatBytes(info.Length)}) exceeds GitHub's {FormatBytes(_maxAssetBytes)} per-asset limit.");
            }

            if (fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && info.Length <= 256 * 1024)
            {
                var content = File.ReadAllText(fullPath, Encoding.UTF8);
                if (content.Contains("\"privateKeyBase64\"", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        $"Blocked by safety guardrail: '{candidate}' appears to contain an Ed25519 privateKeyBase64 field.");
                }
            }
        }
    }

    public static bool IsForbiddenSecretFileName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        var ext = Path.GetExtension(fileName);
        if (string.Equals(ext, ".key", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(ext, ".pem", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(ext, ".pat", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (fileName.Contains(".priv", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) &&
            fileName.Contains("private", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(fileName, "admin-keys", StringComparison.OrdinalIgnoreCase) ||
            fileName.StartsWith("admin-keys.", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(fileName, ".env", StringComparison.OrdinalIgnoreCase) ||
            fileName.StartsWith(".env.", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static readonly HashSet<string> ExcludedPerPcFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Config.ini",
        "Config.ini.bak",
        "F1CSpray.log"
    };

    private static readonly HashSet<string> ExcludedRuntimeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".bak",
        ".log",
        ".dxvk-cache",
        ".tmp",
        ".vcr"
    };

    private static readonly string[] ExcludedDirectoryPrefixes =
    [
        "UserData/",
        "SavedLogs/",
        "LauncherData/",
        "ReplayFridge/Replays/",
        "Plugins/RFE/Log/"
    ];

    private static readonly string[] ExcludedRuntimeExactPaths =
    [
        "Plugins/RFE/Config/rfeweather.ini",
        "Plugins/RFE/Scripts/Weather/realtime.ini"
    ];

    /// <summary>
    /// Returns true if the relative path is a per-PC configuration, log, cache, backup, replay,
    /// or runtime file that must NEVER be bundled into mod-update-manifest.json or ModPatch zips.
    /// </summary>
    public static bool IsPerPcOrRuntimeExcluded(string? rawRelativePath)
    {
        if (string.IsNullOrWhiteSpace(rawRelativePath))
        {
            return false;
        }

        var normalized = rawRelativePath.Trim().Replace('\\', '/').TrimStart('.');
        if (normalized.StartsWith('/'))
        {
            normalized = normalized.TrimStart('/');
        }

        var fileName = Path.GetFileName(normalized);
        if (ExcludedPerPcFileNames.Contains(fileName))
        {
            return true;
        }

        var ext = Path.GetExtension(fileName);
        if (!string.IsNullOrEmpty(ext) && ExcludedRuntimeExtensions.Contains(ext))
        {
            return true;
        }

        foreach (var prefix in ExcludedDirectoryPrefixes)
        {
            if (normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                normalized.Contains("/" + prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        foreach (var exact in ExcludedRuntimeExactPaths)
        {
            if (string.Equals(normalized, exact, StringComparison.OrdinalIgnoreCase) ||
                normalized.EndsWith("/" + exact, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Validates an entire directory tree recursively against safety guardrails.
    /// </summary>
    public void ValidateDirectoryTreeSafety(string rootDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDir);
        var fullRoot = Path.GetFullPath(rootDir);
        if (!Directory.Exists(fullRoot))
        {
            throw new DirectoryNotFoundException($"Directory not found: '{fullRoot}'.");
        }

        ValidateEntrySafety(fullRoot, Path.GetFileName(fullRoot));

        foreach (var dir in Directory.EnumerateDirectories(fullRoot, "*", SearchOption.AllDirectories))
        {
            var relDir = Path.GetRelativePath(fullRoot, dir).Replace('\\', '/');
            ValidateEntrySafety(dir, relDir);
        }

        foreach (var file in Directory.EnumerateFiles(fullRoot, "*", SearchOption.AllDirectories))
        {
            var relFile = Path.GetRelativePath(fullRoot, file).Replace('\\', '/');
            ValidateEntrySafety(file, relFile);
        }
    }

    /// <summary>
    /// Step 1: Scans selected Launcher build output and/or Game/Mod patch folder (or .zip assets),
    /// enforces all safety guardrails, stages assets, and generates mod-update-manifest.json,
    /// release_hashes.json, checksums.txt, and per-asset .sha256 files.
    /// </summary>
    public async Task<GenerateManifestResult> GenerateManifestAndHashesAsync(
        ReleasePublishInput input,
        IProgress<PublishProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var (owner, repo) = ParseRepository(input.Repository);
        var tag = SemanticVersionComparer.NormalizeTag(input.TagName);
        var version = SemanticVersion.TryParse(tag, out var parsedVer) && parsedVer is not null
            ? parsedVer.NormalizedString
            : tag.TrimStart('v', 'V');

        var hasLauncher = !string.IsNullOrWhiteSpace(input.LauncherInputPath);
        var hasModFolder = !string.IsNullOrWhiteSpace(input.ModPatchFolderPath);
        var extraAssets = (input.ExtraAssetPaths ?? Array.Empty<string>())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => Path.GetFullPath(p.Trim()))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (!hasLauncher && !hasModFolder && extraAssets.Count == 0)
        {
            throw new InvalidOperationException(
                "Select at least one Launcher build output, Game/Mod patch folder, or .zip asset before generating the manifest.");
        }

        var stagingDir = string.IsNullOrWhiteSpace(input.StagingDirectory)
            ? GetDefaultStagingDirectory(tag)
            : Path.GetFullPath(input.StagingDirectory);

        // Pre-validate every selected input BEFORE mutating staging
        if (hasLauncher)
        {
            var launcherPath = Path.GetFullPath(input.LauncherInputPath!.Trim());
            if (Directory.Exists(launcherPath))
            {
                ValidateDirectoryTreeSafety(launcherPath);
            }
            else if (File.Exists(launcherPath))
            {
                ValidateEntrySafety(launcherPath, Path.GetFileName(launcherPath));
            }
            else
            {
                throw new FileNotFoundException($"Launcher input path not found: '{launcherPath}'.");
            }
        }

        if (hasModFolder)
        {
            var modDir = Path.GetFullPath(input.ModPatchFolderPath!.Trim());
            ValidateDirectoryTreeSafety(modDir);
        }

        foreach (var extra in extraAssets)
        {
            if (!File.Exists(extra))
            {
                throw new FileNotFoundException($"Selected asset not found: '{extra}'.");
            }

            ValidateEntrySafety(extra, Path.GetFileName(extra));
        }

        PrepareCleanStagingDirectory(stagingDir);

        var stagedAssets = new List<ReleaseAssetHashEntry>();
        var usedAssetNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var deltaEntries = new List<ModDeltaFileEntry>();
        var skippedPerPcFiles = new List<string>();
        var carriedForwardUnchangedCount = 0;
        var deltaChangedCount = 0;

        // Optional previous baseline manifest for true delta-only ModPatch generation
        Dictionary<string, ModDeltaFileEntry>? previousByPath = null;
        if (!string.IsNullOrWhiteSpace(input.PreviousManifestPath))
        {
            var prevPath = Path.GetFullPath(input.PreviousManifestPath.Trim());
            if (!File.Exists(prevPath))
            {
                throw new FileNotFoundException($"Previous baseline manifest not found: '{prevPath}'.", prevPath);
            }

            var prevJson = await File.ReadAllTextAsync(prevPath, Encoding.UTF8, ct);
            var prevManifest = JsonSerializer.Deserialize<ModDeltaManifest>(prevJson, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            }) ?? throw new InvalidDataException($"Failed to parse previous baseline manifest '{prevPath}'.");

            ModDeltaManifestHelper.ValidateManifest(prevManifest, allowProtectedPaths: false, skipPerPcProtectedEntries: true);

            previousByPath = new Dictionary<string, ModDeltaFileEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var prevEntry in prevManifest.Files)
            {
                if (prevEntry.IsDeleteOperation)
                {
                    continue;
                }

                if (UpdatePathGuard.TryValidateRelativePath(prevEntry.RelativePath, out var normPrev, out _, allowProtectedPaths: true) &&
                    !IsPerPcOrRuntimeExcluded(normPrev))
                {
                    previousByPath[normPrev] = prevEntry;
                }
            }
        }

        // 1A. Launcher build output (zip folder or copy pre-built .zip/.exe)
        if (hasLauncher)
        {
            var launcherPath = Path.GetFullPath(input.LauncherInputPath!.Trim());
            if (Directory.Exists(launcherPath))
            {
                var launcherAssetName = AllocateUniqueAssetName($"Rf1Launcher-{tag}-win-x64.zip", usedAssetNames);
                var stagedZipPath = Path.Combine(stagingDir, launcherAssetName);

                progress?.Report(new PublishProgress(
                    "Packaging",
                    launcherAssetName,
                    0,
                    0,
                    0,
                    1,
                    10,
                    $"Packaging launcher build output into {launcherAssetName}..."));

                CreateDeterministicZipFromDirectory(launcherPath, stagedZipPath);
                ValidateEntrySafety(stagedZipPath, launcherAssetName);

                var zipInfo = new FileInfo(stagedZipPath);
                var zipSha = await ModDeltaManifestHelper.ComputeFileSha256Async(stagedZipPath, ct);
                await WriteSha256CompanionAsync(stagedZipPath, launcherAssetName, zipSha, ct);

                stagedAssets.Add(new ReleaseAssetHashEntry(
                    launcherAssetName,
                    launcherAssetName,
                    zipSha,
                    zipInfo.Length,
                    "LauncherPackage"));
            }
            else
            {
                var assetName = AllocateUniqueAssetName(Path.GetFileName(launcherPath), usedAssetNames);
                var stagedPath = Path.Combine(stagingDir, assetName);
                File.Copy(launcherPath, stagedPath, overwrite: true);
                ValidateEntrySafety(stagedPath, assetName);

                var info = new FileInfo(stagedPath);
                var sha = await ModDeltaManifestHelper.ComputeFileSha256Async(stagedPath, ct);
                await WriteSha256CompanionAsync(stagedPath, assetName, sha, ct);

                stagedAssets.Add(new ReleaseAssetHashEntry(
                    assetName,
                    assetName,
                    sha,
                    info.Length,
                    "LauncherAsset"));
            }
        }

        // 1B. Game / Mod patch folder -> exclude per-PC/runtime files, diff against optional previous baseline manifest,
        //     and package ONLY changed/new files into ModPatch-<tag>.zip (or multi-part BaseGame/ModPatch zips if > split cap).
        if (hasModFolder)
        {
            var modDir = Path.GetFullPath(input.ModPatchFolderPath!.Trim());
            var modFiles = Directory.EnumerateFiles(modDir, "*", SearchOption.AllDirectories)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var includedModFiles = new List<(string SourcePath, string RelativePath)>();
            var currentRelativePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var sourceFile in modFiles)
            {
                ct.ThrowIfCancellationRequested();
                var rawRel = Path.GetRelativePath(modDir, sourceFile).Replace('\\', '/');

                if (IsPerPcOrRuntimeExcluded(rawRel))
                {
                    skippedPerPcFiles.Add(rawRel);
                    continue;
                }

                // Skip any pre-existing mod-update-manifest.json or .sig inside source so we emit fresh canonical ones
                if (string.Equals(rawRel, ModManifestFileName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(rawRel, ModManifestSigFileName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!UpdatePathGuard.TryValidateRelativePath(rawRel, out var normalizedRel, out var pathError, allowProtectedPaths: false))
                {
                    throw new InvalidDataException(
                        $"Mod patch file '{rawRel}' failed UpdatePathGuard validation: {pathError}");
                }

                currentRelativePaths.Add(normalizedRel);
                includedModFiles.Add((sourceFile, normalizedRel));
            }

            if (skippedPerPcFiles.Count > 0)
            {
                progress?.Report(new PublishProgress(
                    "Filtering",
                    string.Empty,
                    0,
                    0,
                    0,
                    includedModFiles.Count,
                    5,
                    $"Excluded {skippedPerPcFiles.Count} per-PC/runtime file(s) (Config.ini, logs, caches, UserData, etc.)."));
            }

            // Hash every candidate mod file up front and separate unchanged baseline files from changed/new delta files
            var changedFilesToPackage = new List<(string SourcePath, string RelativePath, string Sha256, long Size)>();
            for (var i = 0; i < includedModFiles.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var (sourceFile, normalizedRel) = includedModFiles[i];
                var sha = await ModDeltaManifestHelper.ComputeFileSha256Async(sourceFile, ct);
                var fileInfo = new FileInfo(sourceFile);

                if (previousByPath is not null
                    && !input.IsBaseGameRelease
                    && previousByPath.TryGetValue(normalizedRel, out var prevEntry)
                    && string.Equals(prevEntry.Sha256.Trim(), sha, StringComparison.OrdinalIgnoreCase)
                    && prevEntry.Size == fileInfo.Length
                    && !string.IsNullOrWhiteSpace(prevEntry.AssetName)
                    && !string.IsNullOrWhiteSpace(prevEntry.DownloadUrl))
                {
                    // Unchanged file: carry forward previous baseline archive URL verbatim — NEVER re-bundle!
                    deltaEntries.Add(prevEntry with
                    {
                        RelativePath = normalizedRel,
                        Sha256 = sha,
                        Size = fileInfo.Length,
                        Deleted = false,
                        Remove = false
                    });
                    carriedForwardUnchangedCount++;
                }
                else
                {
                    changedFilesToPackage.Add((sourceFile, normalizedRel, sha, fileInfo.Length));
                    deltaChangedCount++;
                }

                if (includedModFiles.Count > 0)
                {
                    var pct = Math.Clamp(10 + ((i + 1) * 45.0 / includedModFiles.Count), 10, 55);
                    progress?.Report(new PublishProgress(
                        "Hashing",
                        normalizedRel,
                        fileInfo.Length,
                        fileInfo.Length,
                        i + 1,
                        includedModFiles.Count,
                        pct,
                        $"Hashed {normalizedRel} ({i + 1}/{includedModFiles.Count})"));
                }
            }

            // Emit deleted entries for files removed since the previous baseline manifest (when opted in)
            if (previousByPath is not null && input.EmitDeletedEntries && !input.IsBaseGameRelease)
            {
                foreach (var (prevRel, prevEntry) in previousByPath.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
                {
                    if (!currentRelativePaths.Contains(prevRel))
                    {
                        deltaEntries.Add(new ModDeltaFileEntry
                        {
                            RelativePath = prevRel,
                            Sha256 = prevEntry.Sha256,
                            Size = 0,
                            AssetName = null,
                            DownloadUrl = null,
                            Optional = false,
                            Deleted = true,
                            Remove = true
                        });
                    }
                }
            }

            var effectiveSplitBytes = input.MaxArchiveSplitBytes > 0
                ? Math.Min(input.MaxArchiveSplitBytes, _maxAssetBytes)
                : Math.Min(DefaultMaxArchiveSplitBytes, _maxAssetBytes);

            var totalChangedBytes = changedFilesToPackage.Sum(f => f.Size);
            var archivePrefix = input.IsBaseGameRelease ? "BaseGame" : "ModPatch";
            var packageAsModZip = input.IsBaseGameRelease
                || input.ForcePackageModAsZip
                || previousByPath is not null
                || changedFilesToPackage.Count > AutoZipModFileThreshold
                || totalChangedBytes > effectiveSplitBytes;

            if (packageAsModZip && changedFilesToPackage.Count > 0)
            {
                var parts = PartitionFilesForMultiPartArchives(changedFilesToPackage, effectiveSplitBytes);
                var isMultiPart = parts.Count > 1;

                for (var partIdx = 0; partIdx < parts.Count; partIdx++)
                {
                    ct.ThrowIfCancellationRequested();
                    var partEntries = parts[partIdx];
                    var rawZipName = isMultiPart
                        ? $"{archivePrefix}-{tag}-part{partIdx + 1}.zip"
                        : $"{archivePrefix}-{tag}.zip";
                    var modZipName = AllocateUniqueAssetName(rawZipName, usedAssetNames);
                    var modZipPath = Path.Combine(stagingDir, modZipName);
                    var modZipDownloadUrl = $"https://github.com/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repo)}/releases/download/{Uri.EscapeDataString(tag)}/{Uri.EscapeDataString(modZipName)}";

                    var pct = Math.Clamp(55 + ((partIdx + 1) * 35.0 / parts.Count), 55, 90);
                    progress?.Report(new PublishProgress(
                        "Packaging",
                        modZipName,
                        0,
                        0,
                        partIdx + 1,
                        parts.Count,
                        pct,
                        $"Packaging {partEntries.Count} file(s) into {modZipName} ({partIdx + 1}/{parts.Count})..."));

                    CreateDeterministicZipFromEntries(
                        partEntries.Select(e => (e.SourcePath, e.RelativePath)),
                        modZipPath);
                    ValidateEntrySafety(modZipPath, modZipName);

                    var zipInfo = new FileInfo(modZipPath);
                    var zipSha = await ModDeltaManifestHelper.ComputeFileSha256Async(modZipPath, ct);
                    await WriteSha256CompanionAsync(modZipPath, modZipName, zipSha, ct);

                    stagedAssets.Add(new ReleaseAssetHashEntry(
                        modZipName,
                        modZipName,
                        zipSha,
                        zipInfo.Length,
                        input.IsBaseGameRelease ? "BaseGamePackage" : "ModPatchPackage"));

                    foreach (var item in partEntries)
                    {
                        deltaEntries.Add(new ModDeltaFileEntry
                        {
                            RelativePath = item.RelativePath,
                            Sha256 = item.Sha256,
                            Size = item.Size,
                            AssetName = modZipName,
                            DownloadUrl = modZipDownloadUrl,
                            Optional = false,
                            Deleted = false,
                            Remove = false
                        });
                    }
                }
            }
            else
            {
                for (var i = 0; i < changedFilesToPackage.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var item = changedFilesToPackage[i];

                    var flattenedAssetName = AllocateUniqueAssetName(item.RelativePath.Replace('/', '_'), usedAssetNames);
                    var stagedFilePath = Path.Combine(stagingDir, flattenedAssetName);
                    File.Copy(item.SourcePath, stagedFilePath, overwrite: true);
                    ValidateEntrySafety(stagedFilePath, flattenedAssetName);

                    await WriteSha256CompanionAsync(stagedFilePath, flattenedAssetName, item.Sha256, ct);

                    var downloadUrl = $"https://github.com/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repo)}/releases/download/{Uri.EscapeDataString(tag)}/{Uri.EscapeDataString(flattenedAssetName)}";

                    deltaEntries.Add(new ModDeltaFileEntry
                    {
                        RelativePath = item.RelativePath,
                        Sha256 = item.Sha256,
                        Size = item.Size,
                        AssetName = flattenedAssetName,
                        DownloadUrl = downloadUrl,
                        Optional = false,
                        Deleted = false,
                        Remove = false
                    });

                    stagedAssets.Add(new ReleaseAssetHashEntry(
                        flattenedAssetName,
                        item.RelativePath,
                        item.Sha256,
                        item.Size,
                        "ModDeltaFile"));
                }
            }

            // Keep deterministic manifest entry order by RelativePath
            deltaEntries.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.RelativePath, b.RelativePath));
        }

        // 1C. Extra standalone assets (e.g. .zip mod archives)
        foreach (var extraPath in extraAssets)
        {
            ct.ThrowIfCancellationRequested();
            var assetName = AllocateUniqueAssetName(Path.GetFileName(extraPath), usedAssetNames);
            var stagedPath = Path.Combine(stagingDir, assetName);
            File.Copy(extraPath, stagedPath, overwrite: true);
            ValidateEntrySafety(stagedPath, assetName);

            var info = new FileInfo(stagedPath);
            var sha = await ModDeltaManifestHelper.ComputeFileSha256Async(stagedPath, ct);
            await WriteSha256CompanionAsync(stagedPath, assetName, sha, ct);

            stagedAssets.Add(new ReleaseAssetHashEntry(
                assetName,
                assetName,
                sha,
                info.Length,
                "ReleaseAsset"));
        }

        // 1D. Emit mod-update-manifest.json matching Rf1Launcher.Core.Updating.ModDeltaManifest
        var manifest = new ModDeltaManifest
        {
            SchemaVersion = 1,
            ModId = string.IsNullOrWhiteSpace(input.ModId) ? DefaultModId : input.ModId.Trim(),
            Version = version,
            PublishedAtUtc = DateTimeOffset.UtcNow,
            Files = deltaEntries
        };

        ModDeltaManifestHelper.ValidateManifest(manifest, allowProtectedPaths: false);

        var manifestPath = Path.Combine(stagingDir, ModManifestFileName);
        var manifestJson = JsonSerializer.Serialize(manifest, JsonOptions);
        await File.WriteAllTextAsync(manifestPath, manifestJson, Utf8NoBom, ct);

        var manifestSha = await ModDeltaManifestHelper.ComputeFileSha256Async(manifestPath, ct);
        await WriteSha256CompanionAsync(manifestPath, ModManifestFileName, manifestSha, ct);

        // 1E. Emit release_hashes.json & checksums.txt
        var releaseHashesPath = Path.Combine(stagingDir, ReleaseHashesFileName);
        var hashesDoc = new ReleaseHashesDocument(
            SchemaVersion: 1,
            Repository: $"{owner}/{repo}",
            TagName: tag,
            GeneratedAtUtc: DateTimeOffset.UtcNow,
            ManifestAssetName: ModManifestFileName,
            ManifestSha256: manifestSha,
            Assets: stagedAssets);

        var hashesJson = JsonSerializer.Serialize(hashesDoc, JsonOptions);
        await File.WriteAllTextAsync(releaseHashesPath, hashesJson, Utf8NoBom, ct);

        var checksumsPath = Path.Combine(stagingDir, ChecksumsFileName);
        var checksumLines = new List<string>(stagedAssets.Count + 1);
        foreach (var asset in stagedAssets)
        {
            checksumLines.Add($"{asset.Sha256}  {asset.AssetName}");
        }
        checksumLines.Add($"{manifestSha}  {ModManifestFileName}");
        await File.WriteAllLinesAsync(checksumsPath, checksumLines, Utf8NoBom, ct);

        progress?.Report(new PublishProgress(
            "Completed",
            ModManifestFileName,
            0,
            0,
            stagedAssets.Count,
            stagedAssets.Count,
            100,
            $"Generated {ModManifestFileName} ({deltaEntries.Count} delta entries) and {stagedAssets.Count} SHA-256 asset checksum(s)."));

        var skippedSummary = skippedPerPcFiles.Count > 0
            ? $" Excluded {skippedPerPcFiles.Count} per-PC/runtime file(s)."
            : string.Empty;

        var deltaSummary = carriedForwardUnchangedCount > 0
            ? $" ({deltaChangedCount} changed/new packaged, {carriedForwardUnchangedCount} unchanged carried forward from baseline)."
            : ".";

        return new GenerateManifestResult(
            Success: true,
            StagingDirectory: stagingDir,
            ManifestPath: manifestPath,
            ReleaseHashesPath: releaseHashesPath,
            ChecksumsPath: checksumsPath,
            Manifest: manifest,
            Assets: stagedAssets,
            Message: $"Generated {ModManifestFileName} ({deltaEntries.Count} delta file(s)) and {stagedAssets.Count} asset checksum(s) in '{stagingDir}'{deltaSummary}{skippedSummary}",
            SkippedPerPcCount: skippedPerPcFiles.Count,
            SkippedPerPcFiles: skippedPerPcFiles,
            CarriedForwardUnchangedCount: carriedForwardUnchangedCount,
            DeltaChangedCount: deltaChangedCount);
    }

    /// <summary>
    /// Step 2: Loads the user's local Ed25519 private key JSON (AdminKeyFile) from disk ONLY in memory,
    /// signs the exact frozen UTF-8 bytes of mod-update-manifest.json (and manifest.json / release_hashes.json /
    /// launcher package if present), runs an instant VerifyBase64 self-test, and zeroes the private key buffer.
    /// </summary>
    public async Task<SignManifestResult> SignManifestAndArtifactsAsync(
        string stagingDirectory,
        string privateKeyJsonPath,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stagingDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(privateKeyJsonPath);

        var fullStagingDir = Path.GetFullPath(stagingDirectory);
        if (!Directory.Exists(fullStagingDir))
        {
            throw new DirectoryNotFoundException($"Staging directory not found: '{fullStagingDir}'.");
        }

        var fullKeyPath = Path.GetFullPath(privateKeyJsonPath);
        if (!File.Exists(fullKeyPath))
        {
            throw new FileNotFoundException($"Ed25519 key file not found: '{fullKeyPath}'.");
        }

        // Refuse if key file somehow lives inside the staging directory itself
        var stagingPrefix = fullStagingDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        if (fullKeyPath.StartsWith(stagingPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Blocked by safety guardrail: Ed25519 private key file must NOT be stored inside the staging directory.");
        }

        var keyFile = await AdminKeyFile.LoadAsync(fullKeyPath, ct);
        byte[]? privateSeed = null;
        try
        {
            privateSeed = Convert.FromBase64String(keyFile.PrivateKeyBase64.Trim());
            var publicKey = Convert.FromBase64String(keyFile.PublicKeyBase64.Trim());

            if (privateSeed.Length != Ed25519CryptoService.PrivateSeedSize)
            {
                throw new InvalidDataException(
                    $"Private key seed must be {Ed25519CryptoService.PrivateSeedSize} bytes (got {privateSeed.Length}).");
            }

            if (publicKey.Length != Ed25519CryptoService.PublicKeySize)
            {
                throw new InvalidDataException(
                    $"Public key must be {Ed25519CryptoService.PublicKeySize} bytes (got {publicKey.Length}).");
            }

            var derivedPublic = Ed25519CryptoService.DerivePublicKey(privateSeed);
            if (!CryptographicOperations.FixedTimeEquals(publicKey, derivedPublic))
            {
                throw new InvalidDataException(
                    "AdminKeyFile PublicKeyBase64 does not match the public key derived from PrivateKeyBase64.");
            }

            var manifestPath = Path.Combine(fullStagingDir, ModManifestFileName);
            if (!File.Exists(manifestPath))
            {
                throw new FileNotFoundException(
                    $"'{ModManifestFileName}' was not found in staging directory '{fullStagingDir}'. Run Step 1 first.",
                    manifestPath);
            }

            var signedArtifacts = new List<SignedArtifactInfo>();

            // Sign mod-update-manifest.json (frozen UTF-8 bytes)
            signedArtifacts.Add(await SignAndVerifyArtifactAsync(manifestPath, privateSeed, publicKey, ct));

            // Sign legacy manifest.json if present
            var legacyManifestPath = Path.Combine(fullStagingDir, LegacyManifestFileName);
            if (File.Exists(legacyManifestPath))
            {
                signedArtifacts.Add(await SignAndVerifyArtifactAsync(legacyManifestPath, privateSeed, publicKey, ct));
            }

            // Sign release_hashes.json if present
            var hashesPath = Path.Combine(fullStagingDir, ReleaseHashesFileName);
            if (File.Exists(hashesPath))
            {
                signedArtifacts.Add(await SignAndVerifyArtifactAsync(hashesPath, privateSeed, publicKey, ct));
            }

            // Sign launcher .zip/.exe packages and ModPatch-/BaseGame-/HudBundle- packages so updater can verify <asset>.sig
            foreach (var file in Directory.EnumerateFiles(fullStagingDir, "*", SearchOption.TopDirectoryOnly)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(file);
                if ((name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                     name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) &&
                    (name.Contains("launcher", StringComparison.OrdinalIgnoreCase) ||
                     name.StartsWith("ModPatch-", StringComparison.OrdinalIgnoreCase) ||
                     name.StartsWith("BaseGame-", StringComparison.OrdinalIgnoreCase) ||
                     name.StartsWith("HudBundle-", StringComparison.OrdinalIgnoreCase)))
                {
                    signedArtifacts.Add(await SignAndVerifyArtifactAsync(file, privateSeed, publicKey, ct));
                }
            }

            var keyId = Ed25519CryptoService.ComputeKeyId(publicKey);
            return new SignManifestResult(
                Success: true,
                KeyId: keyId,
                PublicKeyBase64: Convert.ToBase64String(publicKey),
                SignedArtifacts: signedArtifacts,
                Message: $"Signed and verified {signedArtifacts.Count} artifact(s) with Ed25519 KeyId '{keyId}'.");
        }
        finally
        {
            if (privateSeed is not null)
            {
                CryptographicOperations.ZeroMemory(privateSeed);
            }
        }
    }

    private static async Task<SignedArtifactInfo> SignAndVerifyArtifactAsync(
        string artifactPath,
        byte[] privateSeed32,
        byte[] publicKey32,
        CancellationToken ct)
    {
        var rawBytes = await File.ReadAllBytesAsync(artifactPath, ct);
        var signatureBase64 = Ed25519CryptoService.SignToBase64(rawBytes, privateSeed32);
        var sigPath = artifactPath + ".sig";

        await File.WriteAllTextAsync(sigPath, signatureBase64, Utf8NoBom, ct);

        // Instant self-test verification using the matching public key
        var writtenSig = await File.ReadAllTextAsync(sigPath, ct);
        var verified = Ed25519CryptoService.VerifyBase64(rawBytes, writtenSig, publicKey32);
        if (!verified)
        {
            TryDeleteFile(sigPath);
            throw new CryptographicException(
                $"Ed25519 self-test verification failed immediately after signing '{Path.GetFileName(artifactPath)}'.");
        }

        return new SignedArtifactInfo(
            ArtifactName: Path.GetFileName(artifactPath),
            SignatureFileName: Path.GetFileName(sigPath),
            SignatureBase64: writtenSig,
            Verified: true);
    }

    /// <summary>
    /// Step 3: Re-validates all staged assets against safety guardrails, creates a GitHub Release
    /// (draft/prerelease supported), and streams every asset to uploads.github.com with progress reporting.
    /// </summary>
    public async Task<PublishReleaseResult> PublishToGitHubAsync(
        ReleasePublishInput input,
        string githubPat,
        IProgress<PublishProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (string.IsNullOrWhiteSpace(githubPat))
        {
            throw new InvalidOperationException("GitHub Personal Access Token (PAT) is required to publish a release.");
        }

        var (owner, repo) = ParseRepository(input.Repository);
        var tag = SemanticVersionComparer.NormalizeTag(input.TagName);
        var stagingDir = string.IsNullOrWhiteSpace(input.StagingDirectory)
            ? GetDefaultStagingDirectory(tag)
            : Path.GetFullPath(input.StagingDirectory);

        if (!Directory.Exists(stagingDir))
        {
            throw new DirectoryNotFoundException($"Staging directory not found: '{stagingDir}'. Run Step 1 first.");
        }

        // Re-validate staging directory before touching network
        ValidateDirectoryTreeSafety(stagingDir);

        var assetsToUpload = Directory.EnumerateFiles(stagingDir, "*", SearchOption.TopDirectoryOnly)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (assetsToUpload.Count == 0)
        {
            throw new InvalidOperationException($"No staged release assets found in '{stagingDir}'.");
        }

        var manifestPath = Path.Combine(stagingDir, ModManifestFileName);
        var manifestSigPath = Path.Combine(stagingDir, ModManifestSigFileName);
        if (File.Exists(manifestPath) && !File.Exists(manifestSigPath))
        {
            throw new InvalidOperationException(
                $"'{ModManifestFileName}' exists without '{ModManifestSigFileName}'. Run Step 2 (Sign Manifest) before publishing.");
        }

        var token = githubPat.Trim();
        var releaseTitle = string.IsNullOrWhiteSpace(input.ReleaseTitle) ? tag : input.ReleaseTitle.Trim();

        progress?.Report(new PublishProgress(
            "CreatingRelease",
            tag,
            0,
            0,
            0,
            assetsToUpload.Count,
            2,
            $"Creating GitHub release '{tag}' ({(input.IsDraft ? "Draft" : "Published")}) on {owner}/{repo}..."));

        var createUrl = $"https://api.github.com/repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repo)}/releases";
        var createPayload = new GitHubCreateReleaseRequest(
            TagName: tag,
            Name: releaseTitle,
            Body: input.ReleaseNotes ?? string.Empty,
            Draft: input.IsDraft,
            Prerelease: input.IsPreRelease);

        long releaseId;
        string htmlUrl;

        using (var createReq = CreateGitHubApiRequest(HttpMethod.Post, createUrl, token))
        {
            createReq.Content = new StringContent(
                JsonSerializer.Serialize(createPayload, JsonOptions),
                Utf8NoBom,
                "application/json");

            using var createResp = await _httpClient.SendAsync(createReq, HttpCompletionOption.ResponseContentRead, ct);
            var bodyText = await createResp.Content.ReadAsStringAsync(ct);

            if (!createResp.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"GitHub Create Release failed with HTTP {(int)createResp.StatusCode} ({createResp.ReasonPhrase}): {TruncateForError(bodyText)}",
                    null,
                    createResp.StatusCode);
            }

            var created = JsonSerializer.Deserialize<GitHubCreateReleaseResponse>(bodyText)
                ?? throw new InvalidDataException("GitHub Create Release returned an empty or invalid JSON response.");

            if (created.Id <= 0)
            {
                throw new InvalidDataException("GitHub Create Release response did not include a valid release id.");
            }

            releaseId = created.Id;
            htmlUrl = string.IsNullOrWhiteSpace(created.HtmlUrl)
                ? $"https://github.com/{owner}/{repo}/releases/tag/{tag}"
                : created.HtmlUrl;
        }

        var totalBytesAllAssets = Math.Max(1L, assetsToUpload.Sum(f => new FileInfo(f).Length));
        long uploadedBytesCumulative = 0;
        var uploadedNames = new List<string>(assetsToUpload.Count);

        for (var i = 0; i < assetsToUpload.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var filePath = assetsToUpload[i];
            var assetName = Path.GetFileName(filePath);
            ValidateEntrySafety(filePath, assetName);

            var fileSize = new FileInfo(filePath).Length;
            var uploadUrl = $"https://uploads.github.com/repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repo)}/releases/{releaseId}/assets?name={Uri.EscapeDataString(assetName)}";
            var baseBytes = uploadedBytesCumulative;
            var idx = i;

            using var uploadReq = CreateGitHubApiRequest(HttpMethod.Post, uploadUrl, token);
            await using var stream = new FileStream(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 64 * 1024,
                useAsync: true);

            uploadReq.Content = new ProgressableStreamContent(
                stream,
                fileSize,
                GetContentType(assetName),
                bytesSent =>
                {
                    var totalSent = baseBytes + bytesSent;
                    var pct = Math.Clamp(totalSent * 100.0 / totalBytesAllAssets, 0, 99.9);
                    progress?.Report(new PublishProgress(
                        "Uploading",
                        assetName,
                        totalSent,
                        totalBytesAllAssets,
                        idx,
                        assetsToUpload.Count,
                        pct,
                        $"Uploading {assetName} ({idx + 1}/{assetsToUpload.Count})..."));
                },
                ct);

            using var uploadResp = await _httpClient.SendAsync(uploadReq, HttpCompletionOption.ResponseContentRead, ct);
            var uploadBody = await uploadResp.Content.ReadAsStringAsync(ct);

            if (!uploadResp.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"Failed uploading asset '{assetName}' (HTTP {(int)uploadResp.StatusCode} {uploadResp.ReasonPhrase}): {TruncateForError(uploadBody)}",
                    null,
                    uploadResp.StatusCode);
            }

            uploadedBytesCumulative += fileSize;
            uploadedNames.Add(assetName);
        }

        progress?.Report(new PublishProgress(
            "Completed",
            tag,
            uploadedBytesCumulative,
            totalBytesAllAssets,
            uploadedNames.Count,
            assetsToUpload.Count,
            100,
            $"Uploaded {uploadedNames.Count} asset(s) to {htmlUrl}."));

        return new PublishReleaseResult(
            Success: true,
            ReleaseId: releaseId,
            ReleaseUrl: htmlUrl,
            IsDraft: input.IsDraft,
            IsPreRelease: input.IsPreRelease,
            UploadedAssets: uploadedNames,
            Message: $"Published {(input.IsDraft ? "Draft " : string.Empty)}release '{tag}' with {uploadedNames.Count} asset(s): {htmlUrl}");
    }

    private static HttpRequestMessage CreateGitHubApiRequest(HttpMethod method, string url, string pat)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pat);
        req.Headers.UserAgent.ParseAdd(UserAgentValue);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(GitHubAcceptValue));
        req.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        return req;
    }

    private static async Task WriteSha256CompanionAsync(
        string assetPath,
        string assetName,
        string sha256Hex,
        CancellationToken ct)
    {
        var shaPath = assetPath + ".sha256";
        await File.WriteAllTextAsync(shaPath, $"{sha256Hex}  {assetName}\n", Utf8NoBom, ct);
    }

    private static void PrepareCleanStagingDirectory(string stagingDir)
    {
        if (Directory.Exists(stagingDir))
        {
            foreach (var file in Directory.EnumerateFiles(stagingDir, "*", SearchOption.TopDirectoryOnly))
            {
                File.Delete(file);
            }

            foreach (var dir in Directory.EnumerateDirectories(stagingDir, "*", SearchOption.TopDirectoryOnly))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        else
        {
            Directory.CreateDirectory(stagingDir);
        }
    }

    private static void CreateDeterministicZipFromDirectory(string sourceDir, string destinationZipPath)
    {
        if (File.Exists(destinationZipPath))
        {
            File.Delete(destinationZipPath);
        }

        using var archive = ZipFile.Open(destinationZipPath, ZipArchiveMode.Create);
        var files = Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase);

        foreach (var file in files)
        {
            var rel = Path.GetRelativePath(sourceDir, file).Replace('\\', '/');
            archive.CreateEntryFromFile(file, rel, CompressionLevel.Optimal);
        }
    }

    private static List<List<(string SourcePath, string RelativePath, string Sha256, long Size)>> PartitionFilesForMultiPartArchives(
        IReadOnlyList<(string SourcePath, string RelativePath, string Sha256, long Size)> files,
        long maxPartBytes)
    {
        var result = new List<List<(string SourcePath, string RelativePath, string Sha256, long Size)>>();
        if (files.Count == 0)
        {
            return result;
        }

        var currentPart = new List<(string SourcePath, string RelativePath, string Sha256, long Size)>();
        long currentBytes = 0;

        foreach (var item in files.OrderBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase))
        {
            var estimatedItemBytes = Math.Max(1L, item.Size);
            if (currentPart.Count > 0 && currentBytes + estimatedItemBytes > maxPartBytes)
            {
                result.Add(currentPart);
                currentPart = new List<(string SourcePath, string RelativePath, string Sha256, long Size)>();
                currentBytes = 0;
            }

            currentPart.Add(item);
            currentBytes += estimatedItemBytes;
        }

        if (currentPart.Count > 0)
        {
            result.Add(currentPart);
        }

        return result;
    }

    private static void CreateDeterministicZipFromEntries(
        IEnumerable<(string SourcePath, string RelativePath)> entries,
        string destinationZipPath)
    {
        if (File.Exists(destinationZipPath))
        {
            File.Delete(destinationZipPath);
        }

        using var archive = ZipFile.Open(destinationZipPath, ZipArchiveMode.Create);
        foreach (var (sourcePath, relativePath) in entries.OrderBy(e => e.RelativePath, StringComparer.OrdinalIgnoreCase))
        {
            archive.CreateEntryFromFile(sourcePath, relativePath, CompressionLevel.Optimal);
        }
    }

    private static string AllocateUniqueAssetName(string preferredName, HashSet<string> usedNames)
    {
        var safeName = preferredName.Trim();
        if (usedNames.Add(safeName))
        {
            return safeName;
        }

        var stem = Path.GetFileNameWithoutExtension(safeName);
        var ext = Path.GetExtension(safeName);
        var counter = 2;
        while (true)
        {
            var candidate = $"{stem}_{counter}{ext}";
            if (usedNames.Add(candidate))
            {
                return candidate;
            }
            counter++;
        }
    }

    private static string GetContentType(string assetName)
    {
        if (assetName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            return "application/json";
        }

        if (assetName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ||
            assetName.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase) ||
            assetName.EndsWith(".sig", StringComparison.OrdinalIgnoreCase))
        {
            return "text/plain";
        }

        if (assetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            return "application/zip";
        }

        return "application/octet-stream";
    }

    private static string SanitizeSegment(string input)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(input.Length);
        foreach (var ch in input.Trim())
        {
            sb.Append(invalid.Contains(ch) ? '_' : ch);
        }

        var result = sb.ToString().Trim('.');
        return string.IsNullOrWhiteSpace(result) ? "release" : result;
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024)
        {
            return $"{bytes / (1024.0 * 1024 * 1024):F2} GiB";
        }

        if (bytes >= 1024L * 1024)
        {
            return $"{bytes / (1024.0 * 1024):F2} MiB";
        }

        if (bytes >= 1024L)
        {
            return $"{bytes / 1024.0:F1} KiB";
        }

        return $"{bytes} B";
    }

    private static string TruncateForError(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "(empty response)";
        }

        return text.Length <= 400 ? text : text[..400] + "...";
    }

    private static void TryDeleteFile(string path)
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
            // Best effort
        }
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    private sealed class ProgressableStreamContent : HttpContent
    {
        private const int BufferSize = 64 * 1024;
        private readonly Stream _source;
        private readonly long _length;
        private readonly Action<long> _onBytesSent;
        private readonly CancellationToken _ct;

        public ProgressableStreamContent(
            Stream source,
            long length,
            string contentType,
            Action<long> onBytesSent,
            CancellationToken ct)
        {
            _source = source;
            _length = length;
            _onBytesSent = onBytesSent;
            _ct = ct;
            Headers.ContentType = new MediaTypeHeaderValue(contentType);
            Headers.ContentLength = length;
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            var buffer = new byte[BufferSize];
            long sent = 0;
            int read;

            if (_source.CanSeek && _source.Position != 0)
            {
                _source.Position = 0;
            }

            while ((read = await _source.ReadAsync(buffer.AsMemory(0, buffer.Length), _ct)) > 0)
            {
                await stream.WriteAsync(buffer.AsMemory(0, read), _ct);
                sent += read;
                _onBytesSent(sent);
            }

            if (_length == 0)
            {
                _onBytesSent(0);
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = _length;
            return true;
        }
    }

    private sealed record GitHubCreateReleaseRequest(
        [property: JsonPropertyName("tag_name")] string TagName,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("body")] string Body,
        [property: JsonPropertyName("draft")] bool Draft,
        [property: JsonPropertyName("prerelease")] bool Prerelease);

    private sealed class GitHubCreateReleaseResponse
    {
        [JsonPropertyName("id")]
        public long Id { get; set; }

        [JsonPropertyName("html_url")]
        public string? HtmlUrl { get; set; }

        [JsonPropertyName("upload_url")]
        public string? UploadUrl { get; set; }
    }
}

/// <summary>
/// Optional Windows Credential Manager storage for the user's GitHub PAT.
/// Never writes secrets into repository or application files.
/// </summary>
public static class GitHubCredentialStore
{
    public const string DefaultTargetName = "Rf1Launcher.ReleasePublisher/GitHubPAT";

    private const uint CredTypeGeneric = 1;
    private const uint CredPersistLocalMachine = 2;

    public static bool SavePat(string pat, string targetName = DefaultTargetName)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows Credential Manager is only available on Windows.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(pat);
        var secretBytes = Encoding.Unicode.GetBytes(pat.Trim());
        var blobPtr = Marshal.AllocHGlobal(secretBytes.Length);
        try
        {
            Marshal.Copy(secretBytes, 0, blobPtr, secretBytes.Length);
            var credential = new NativeCredential
            {
                Flags = 0,
                Type = CredTypeGeneric,
                TargetName = targetName,
                Comment = "RF1 Launcher Release Publisher GitHub PAT",
                LastWritten = default,
                CredentialBlobSize = (uint)secretBytes.Length,
                CredentialBlob = blobPtr,
                Persist = CredPersistLocalMachine,
                AttributeCount = 0,
                Attributes = nint.Zero,
                TargetAlias = null,
                UserName = "github-pat"
            };

            return CredWriteW(ref credential, 0);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secretBytes);
            Marshal.FreeHGlobal(blobPtr);
        }
    }

    public static string? LoadPat(string targetName = DefaultTargetName)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        if (!CredReadW(targetName, CredTypeGeneric, 0, out var credPtr))
        {
            return null;
        }

        try
        {
            var cred = Marshal.PtrToStructure<NativeCredential>(credPtr);
            if (cred.CredentialBlob == nint.Zero || cred.CredentialBlobSize == 0)
            {
                return null;
            }

            var bytes = new byte[cred.CredentialBlobSize];
            Marshal.Copy(cred.CredentialBlob, bytes, 0, bytes.Length);
            try
            {
                return Encoding.Unicode.GetString(bytes);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
        finally
        {
            CredFree(credPtr);
        }
    }

    public static bool ClearPat(string targetName = DefaultTargetName)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        return CredDeleteW(targetName, CredTypeGeneric, 0);
    }

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWriteW([In] ref NativeCredential userCredential, [In] uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredReadW(string target, uint type, uint reservedFlag, out nint credentialPtr);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDeleteW(string target, uint type, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredFree", SetLastError = true)]
    private static extern void CredFree([In] nint buffer);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeCredential
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public nint CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public nint Attributes;
        public string? TargetAlias;
        public string? UserName;
    }
}
