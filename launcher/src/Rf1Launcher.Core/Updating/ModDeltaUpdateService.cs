using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Rf1Launcher.Core.Crypto;

namespace Rf1Launcher.Core.Updating;

/// <summary>
/// Checks GitHub Releases for game/mod delta manifests, computes minimal file diffs against the local
/// rFactor directory, and downloads/verifies/applies ONLY missing or SHA-256-mismatched files.
/// </summary>
public sealed class ModDeltaUpdateService
{
    public static readonly string[] DefaultManifestAssetNames =
    [
        "mod-update-manifest.json",
        "update-manifest.json",
        "manifest.json"
    ];

    private static readonly JsonSerializerOptions ManifestJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly GitHubReleaseClient _releaseClient;
    private readonly Func<GitHubReleaseInfo, ModDeltaManifest?>? _dryRunManifestFactory;

    /// <summary>
    /// When true (default), per-PC/runtime files (Config.ini, *.bak, *.log, *.dxvk-cache, UserData/, etc.)
    /// present in a release manifest are safely skipped instead of failing validation or overwriting local user files.
    /// </summary>
    public bool SkipPerPcProtectedEntries { get; set; } = true;

    public ModDeltaUpdateService(
        GitHubReleaseClient releaseClient,
        Func<GitHubReleaseInfo, ModDeltaManifest?>? dryRunManifestFactory = null)
    {
        _releaseClient = releaseClient ?? throw new ArgumentNullException(nameof(releaseClient));
        _dryRunManifestFactory = dryRunManifestFactory;
    }

    public async Task<ModDeltaCheckResult> CheckForModDeltaAsync(
        string owner,
        string repo,
        string gameDir,
        string? localModVersion = null,
        CancellationToken ct = default,
        ReadOnlyMemory<byte>? trustedPublicKey = null)
    {
        if (string.IsNullOrWhiteSpace(gameDir))
        {
            return new ModDeltaCheckResult(
                UpdateCheckStatus.Error,
                localModVersion ?? "v0.0.0",
                null,
                null,
                null,
                Array.Empty<ModDeltaFileEntry>(),
                0,
                0,
                Array.Empty<string>(),
                "Game directory is not configured.");
        }

        var localVerTag = string.IsNullOrWhiteSpace(localModVersion)
            ? "v0.0.0"
            : SemanticVersionComparer.NormalizeTag(localModVersion);

        var fetch = await _releaseClient.GetLatestReleaseAsync(owner, repo, ct);
        if (fetch.Status != UpdateCheckStatus.UpdateAvailable || fetch.Release is null)
        {
            return new ModDeltaCheckResult(
                fetch.Status,
                localVerTag,
                null,
                fetch.Release,
                null,
                Array.Empty<ModDeltaFileEntry>(),
                0,
                0,
                Array.Empty<string>(),
                fetch.Message,
                IsDryRun: fetch.IsDryRun,
                CheckedAtUtc: DateTimeOffset.UtcNow);
        }

        var release = fetch.Release;
        var latestTag = SemanticVersionComparer.NormalizeTag(release.TagName);

        ModDeltaManifest? manifest;
        var signatureVerified = false;
        try
        {
            if (_releaseClient.IsDryRun)
            {
                manifest = _dryRunManifestFactory?.Invoke(release) ?? CreateDefaultDryRunManifest(release);
            }
            else
            {
                var manifestAsset = SelectManifestAsset(release);
                if (manifestAsset is null)
                {
                    return new ModDeltaCheckResult(
                        UpdateCheckStatus.Error,
                        localVerTag,
                        latestTag,
                        release,
                        null,
                        Array.Empty<ModDeltaFileEntry>(),
                        0,
                        0,
                        Array.Empty<string>(),
                        $"Release '{release.TagName}' does not contain mod-update-manifest.json, update-manifest.json, or manifest.json.");
                }

                var rawManifestBytes = await _releaseClient.DownloadBytesAsync(manifestAsset.BrowserDownloadUrl, ct: ct);

                var sigAsset = release.Assets.FirstOrDefault(a =>
                    string.Equals(a.Name, $"{manifestAsset.Name}.sig", StringComparison.OrdinalIgnoreCase));
                if (sigAsset is not null)
                {
                    var rawSig = await _releaseClient.DownloadBytesAsync(sigAsset.BrowserDownloadUrl, ct: ct);
                    var sigBytes = DecodeSignaturePayload(rawSig);
                    var pubKeyBytes = trustedPublicKey.HasValue && !trustedPublicKey.Value.IsEmpty
                        ? trustedPublicKey.Value
                        : new ReadOnlyMemory<byte>(LauncherTrustStore.GetPinnedPublicKeyBytes());

                    if (!Ed25519CryptoService.Verify(rawManifestBytes, sigBytes, pubKeyBytes.Span))
                    {
                        return new ModDeltaCheckResult(
                            UpdateCheckStatus.Error,
                            localVerTag,
                            latestTag,
                            release,
                            null,
                            Array.Empty<ModDeltaFileEntry>(),
                            0,
                            0,
                            Array.Empty<string>(),
                            $"Ed25519 signature verification failed for '{manifestAsset.Name}'.");
                    }

                    signatureVerified = true;
                }

                manifest = JsonSerializer.Deserialize<ModDeltaManifest>(rawManifestBytes, ManifestJsonOptions);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new ModDeltaCheckResult(
                UpdateCheckStatus.Error,
                localVerTag,
                latestTag,
                release,
                null,
                Array.Empty<ModDeltaFileEntry>(),
                0,
                0,
                Array.Empty<string>(),
                $"Failed to fetch or parse delta manifest: {ex.Message}");
        }

        if (manifest is null)
        {
            return new ModDeltaCheckResult(
                UpdateCheckStatus.Error,
                localVerTag,
                latestTag,
                release,
                null,
                Array.Empty<ModDeltaFileEntry>(),
                0,
                0,
                Array.Empty<string>(),
                "Delta manifest JSON deserialized to null.");
        }

        ModDeltaDiffResult diff;
        try
        {
            if (!Directory.Exists(gameDir) && _releaseClient.IsDryRun)
            {
                ModDeltaManifestHelper.ValidateManifest(
                    manifest,
                    allowProtectedPaths: false,
                    skipPerPcProtectedEntries: SkipPerPcProtectedEntries);

                var dryChanged = manifest.Files
                    .Where(f => !f.IsDeleteOperation &&
                        (!SkipPerPcProtectedEntries || !UpdatePathGuard.IsPerPcOrRuntimeExcluded(f.RelativePath)))
                    .ToList();
                var drySkipped = manifest.Files.Count - dryChanged.Count;
                diff = new ModDeltaDiffResult(
                    dryChanged,
                    Array.Empty<ModDeltaFileEntry>(),
                    drySkipped,
                    dryChanged.Sum(f => Math.Max(0, f.Size)));
            }
            else
            {
                Directory.CreateDirectory(gameDir);
                diff = await ModDeltaManifestHelper.ComputeLocalDiffAsync(
                    manifest,
                    gameDir,
                    allowProtectedPaths: false,
                    ct: ct,
                    skipPerPcProtectedEntries: SkipPerPcProtectedEntries);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new ModDeltaCheckResult(
                UpdateCheckStatus.Error,
                localVerTag,
                latestTag,
                release,
                manifest,
                Array.Empty<ModDeltaFileEntry>(),
                0,
                0,
                Array.Empty<string>(),
                $"Delta manifest validation failed: {ex.Message}");
        }

        var hasChanges = diff.ChangedFiles.Count > 0 || diff.DeletedEntries.Count > 0;

        // If every non-protected file in the release manifest already matches locally via SHA-256
        // and nothing needs to be deleted, the installation is strictly UpToDate regardless of local tag string.
        var status = hasChanges
            ? UpdateCheckStatus.UpdateAvailable
            : UpdateCheckStatus.UpToDate;

        var message = status == UpdateCheckStatus.UpdateAvailable
            ? $"Delta ready ({latestTag}): {diff.ChangedFiles.Count} file(s) to download, {diff.SkippedUnchangedCount} unchanged skipped."
            : $"Game/Mod is up to date ({latestTag}; {diff.SkippedUnchangedCount} file(s) verified).";

        return new ModDeltaCheckResult(
            status,
            localVerTag,
            latestTag,
            release,
            manifest,
            diff.ChangedFiles,
            diff.TotalDownloadBytes,
            diff.SkippedUnchangedCount,
            diff.DeletedEntries.Select(d => d.RelativePath).ToList(),
            message,
            IsDryRun: fetch.IsDryRun,
            CheckedAtUtc: DateTimeOffset.UtcNow,
            SignatureVerified: signatureVerified);
    }

    public Task<ModDeltaApplyResult> ApplyDeltaUpdateAsync(
        ModDeltaCheckResult checkResult,
        string gameDir,
        IProgress<UpdateProgress>? progress = null,
        int maxRetries = 3,
        TimeSpan? initialBackoff = null,
        CancellationToken ct = default,
        bool? skipPerPcProtectedEntries = null)
    {
        ArgumentNullException.ThrowIfNull(checkResult);

        if (checkResult.Release is null || checkResult.Manifest is null)
        {
            return Task.FromResult(new ModDeltaApplyResult(
                false,
                0,
                0,
                0,
                0,
                "Cannot apply mod delta update: no release or manifest is loaded."));
        }

        return ApplyDeltaUpdateAsync(
            checkResult.Release,
            checkResult.Manifest,
            gameDir,
            progress,
            maxRetries,
            initialBackoff,
            ct,
            skipPerPcProtectedEntries);
    }

    public async Task<ModDeltaApplyResult> ApplyDeltaUpdateAsync(
        GitHubReleaseInfo release,
        ModDeltaManifest manifest,
        string gameDir,
        IProgress<UpdateProgress>? progress = null,
        int maxRetries = 3,
        TimeSpan? initialBackoff = null,
        CancellationToken ct = default,
        bool? skipPerPcProtectedEntries = null)
    {
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);

        var effectiveSkipPerPc = skipPerPcProtectedEntries ?? SkipPerPcProtectedEntries;

        ModDeltaDiffResult diff;
        try
        {
            ModDeltaManifestHelper.ValidateManifest(
                manifest,
                allowProtectedPaths: false,
                skipPerPcProtectedEntries: effectiveSkipPerPc);
            if (!Directory.Exists(gameDir) && _releaseClient.IsDryRun)
            {
                var dryChanged = manifest.Files
                    .Where(f => !f.IsDeleteOperation &&
                        (!effectiveSkipPerPc || !UpdatePathGuard.IsPerPcOrRuntimeExcluded(f.RelativePath)))
                    .ToList();
                diff = new ModDeltaDiffResult(
                    dryChanged,
                    Array.Empty<ModDeltaFileEntry>(),
                    manifest.Files.Count - dryChanged.Count,
                    dryChanged.Sum(f => Math.Max(0, f.Size)));
            }
            else
            {
                Directory.CreateDirectory(gameDir);
                diff = await ModDeltaManifestHelper.ComputeLocalDiffAsync(
                    manifest,
                    gameDir,
                    allowProtectedPaths: false,
                    ct: ct,
                    skipPerPcProtectedEntries: effectiveSkipPerPc);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new ModDeltaApplyResult(
                false,
                0,
                0,
                0,
                0,
                $"Rejected unsafe or invalid delta manifest: {ex.Message}");
        }

        if (diff.ChangedFiles.Count == 0 && diff.DeletedEntries.Count == 0)
        {
            progress?.Report(new UpdateProgress(
                UpdateStage.Completed,
                string.Empty,
                0,
                0,
                0,
                0,
                100,
                "All files are already up to date."));
            return new ModDeltaApplyResult(
                true,
                0,
                diff.SkippedUnchangedCount,
                0,
                0,
                $"All {diff.SkippedUnchangedCount} tracked file(s) already match SHA-256; nothing downloaded.",
                Array.Empty<string>());
        }

        if (_releaseClient.IsDryRun)
        {
            progress?.Report(new UpdateProgress(
                UpdateStage.Completed,
                diff.ChangedFiles.FirstOrDefault()?.RelativePath ?? string.Empty,
                diff.TotalDownloadBytes,
                diff.TotalDownloadBytes,
                diff.ChangedFiles.Count,
                diff.ChangedFiles.Count,
                100,
                $"[Dry-Run] Simulated delta download of {diff.ChangedFiles.Count} file(s)."));
            return new ModDeltaApplyResult(
                true,
                diff.ChangedFiles.Count,
                diff.SkippedUnchangedCount,
                diff.DeletedEntries.Count,
                0,
                $"[Dry-Run] Simulated update of {diff.ChangedFiles.Count} file(s) ({diff.SkippedUnchangedCount} skipped).",
                diff.ChangedFiles.Select(f => f.RelativePath).ToList());
        }

        var stagingRoot = Path.Combine(
            Path.GetTempPath(),
            "Rf1LauncherModDelta",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stagingRoot);

        var updatedPaths = new List<string>();
        var downloadedZipsByUrl = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        long totalBytesDownloaded = 0;
        var totalExpectedBytes = Math.Max(1, diff.TotalDownloadBytes);
        var totalFiles = Math.Max(1, diff.ChangedFiles.Count);

        try
        {
            for (var i = 0; i < diff.ChangedFiles.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var entry = diff.ChangedFiles[i];

                if (effectiveSkipPerPc && UpdatePathGuard.IsPerPcOrRuntimeExcluded(entry.RelativePath))
                {
                    continue;
                }

                var targetPath = UpdatePathGuard.ValidateAndResolveSafePath(
                    gameDir,
                    entry.RelativePath,
                    allowProtectedPaths: false);

                var stagedFilePath = Path.Combine(stagingRoot, $"{i}_{Path.GetFileName(targetPath)}.stage");
                var completedBytesBeforeThisFile = totalBytesDownloaded;
                var fileIndex = i;

                var perFileProgress = progress is null
                    ? null
                    : new Progress<UpdateProgress>(p =>
                    {
                        var cumulativeBytes = completedBytesBeforeThisFile + p.BytesReceived;
                        var overallPct = totalExpectedBytes > 0
                            ? Math.Clamp(cumulativeBytes * 100.0 / totalExpectedBytes, 0, 100)
                            : Math.Clamp((fileIndex + (p.Percent / 100.0)) * 100.0 / totalFiles, 0, 100);

                        progress.Report(new UpdateProgress(
                            UpdateStage.Downloading,
                            entry.RelativePath,
                            cumulativeBytes,
                            Math.Max(totalExpectedBytes, cumulativeBytes),
                            fileIndex,
                            diff.ChangedFiles.Count,
                            overallPct,
                            $"Downloading {entry.RelativePath} ({fileIndex + 1}/{diff.ChangedFiles.Count})..."));
                    });

                var individualUrl = ResolveIndividualEntryDownloadUrl(release, entry);
                if (!string.IsNullOrWhiteSpace(individualUrl))
                {
                    await _releaseClient.DownloadFileAsync(
                        individualUrl,
                        stagedFilePath,
                        perFileProgress,
                        maxRetries: maxRetries,
                        initialBackoff: initialBackoff,
                        displayFileName: entry.RelativePath,
                        fileIndex: i,
                        totalFiles: diff.ChangedFiles.Count,
                        ct: ct);
                }
                else
                {
                    var packageAsset = ResolvePackageZipAsset(release, entry);
                    if (packageAsset is null)
                    {
                        if (entry.Optional)
                        {
                            continue;
                        }

                        var expectedName = !string.IsNullOrWhiteSpace(entry.AssetName)
                            ? entry.AssetName
                            : Path.GetFileName(entry.RelativePath);
                        return new ModDeltaApplyResult(
                            false,
                            updatedPaths.Count,
                            diff.SkippedUnchangedCount,
                            0,
                            totalBytesDownloaded,
                            $"No release asset or mod package .zip found on '{release.TagName}' for '{entry.RelativePath}' (expected '{expectedName}').",
                            updatedPaths);
                    }

                    if (!downloadedZipsByUrl.TryGetValue(packageAsset.BrowserDownloadUrl, out var cachedZipPath))
                    {
                        cachedZipPath = Path.Combine(stagingRoot, $"pkg_{downloadedZipsByUrl.Count}_{Path.GetFileName(packageAsset.Name)}");
                        await _releaseClient.DownloadFileAsync(
                            packageAsset.BrowserDownloadUrl,
                            cachedZipPath,
                            perFileProgress,
                            maxRetries: maxRetries,
                            initialBackoff: initialBackoff,
                            displayFileName: packageAsset.Name,
                            fileIndex: i,
                            totalFiles: diff.ChangedFiles.Count,
                            ct: ct);
                        downloadedZipsByUrl[packageAsset.BrowserDownloadUrl] = cachedZipPath;
                    }

                    using var archive = ZipFile.OpenRead(cachedZipPath);
                    var zipEntry = FindZipEntryForRelativePath(archive, entry.RelativePath);
                    if (zipEntry is null)
                    {
                        if (entry.Optional)
                        {
                            continue;
                        }

                        return new ModDeltaApplyResult(
                            false,
                            updatedPaths.Count,
                            diff.SkippedUnchangedCount,
                            0,
                            totalBytesDownloaded,
                            $"File '{entry.RelativePath}' was not found inside release package '{packageAsset.Name}'.",
                            updatedPaths);
                    }

                    zipEntry.ExtractToFile(stagedFilePath, overwrite: true);
                }

                progress?.Report(new UpdateProgress(
                    UpdateStage.Verifying,
                    entry.RelativePath,
                    completedBytesBeforeThisFile + new FileInfo(stagedFilePath).Length,
                    Math.Max(totalExpectedBytes, completedBytesBeforeThisFile),
                    i,
                    diff.ChangedFiles.Count,
                    Math.Clamp((i + 1) * 100.0 / totalFiles, 0, 100),
                    $"Verifying SHA-256 for {entry.RelativePath}..."));

                var actualSha = await ModDeltaManifestHelper.ComputeFileSha256Async(stagedFilePath, ct);
                if (!string.Equals(actualSha, entry.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    TryDeleteFile(stagedFilePath);
                    return new ModDeltaApplyResult(
                        false,
                        updatedPaths.Count,
                        diff.SkippedUnchangedCount,
                        0,
                        totalBytesDownloaded,
                        $"SHA-256 mismatch for downloaded file '{entry.RelativePath}' (expected {entry.Sha256}, got {actualSha}). Staged file discarded.",
                        updatedPaths);
                }

                var targetDir = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(targetDir))
                {
                    Directory.CreateDirectory(targetDir);
                }

                // Atomic swap within same filesystem via temp sibling when across volumes
                var siblingTemp = $"{targetPath}.{Guid.NewGuid():N}.tmp";
                try
                {
                    File.Copy(stagedFilePath, siblingTemp, overwrite: true);
                    File.Move(siblingTemp, targetPath, overwrite: true);
                }
                catch
                {
                    TryDeleteFile(siblingTemp);
                    throw;
                }

                totalBytesDownloaded += new FileInfo(targetPath).Length;
                updatedPaths.Add(entry.RelativePath);
                TryDeleteFile(stagedFilePath);
            }

            var deletedCount = 0;
            foreach (var del in diff.DeletedEntries)
            {
                ct.ThrowIfCancellationRequested();
                var targetPath = UpdatePathGuard.ValidateAndResolveSafePath(
                    gameDir,
                    del.RelativePath,
                    allowProtectedPaths: false);
                if (File.Exists(targetPath))
                {
                    File.Delete(targetPath);
                    deletedCount++;
                }
            }

            progress?.Report(new UpdateProgress(
                UpdateStage.Completed,
                string.Empty,
                totalBytesDownloaded,
                Math.Max(totalExpectedBytes, totalBytesDownloaded),
                diff.ChangedFiles.Count,
                diff.ChangedFiles.Count,
                100,
                $"Updated {updatedPaths.Count} file(s), skipped {diff.SkippedUnchangedCount} unchanged."));

            return new ModDeltaApplyResult(
                true,
                updatedPaths.Count,
                diff.SkippedUnchangedCount,
                deletedCount,
                totalBytesDownloaded,
                $"Updated {updatedPaths.Count} file(s), skipped {diff.SkippedUnchangedCount} unchanged, removed {deletedCount}.",
                updatedPaths);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new ModDeltaApplyResult(
                false,
                updatedPaths.Count,
                diff.SkippedUnchangedCount,
                0,
                totalBytesDownloaded,
                ex.Message,
                updatedPaths);
        }
        finally
        {
            TryDeleteDirectory(stagingRoot);
        }
    }

    public static GitHubReleaseAsset? SelectManifestAsset(GitHubReleaseInfo release)
    {
        foreach (var candidateName in DefaultManifestAssetNames)
        {
            var match = release.Assets.FirstOrDefault(a =>
                string.Equals(a.Name, candidateName, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return release.Assets.FirstOrDefault(a =>
            a.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) &&
            a.Name.Contains("manifest", StringComparison.OrdinalIgnoreCase));
    }

    public static string? ResolveEntryDownloadUrl(GitHubReleaseInfo release, ModDeltaFileEntry entry)
    {
        var individual = ResolveIndividualEntryDownloadUrl(release, entry);
        if (!string.IsNullOrWhiteSpace(individual))
        {
            return individual;
        }

        return ResolvePackageZipAsset(release, entry)?.BrowserDownloadUrl;
    }

    internal static string? ResolveIndividualEntryDownloadUrl(GitHubReleaseInfo release, ModDeltaFileEntry entry)
    {
        var entryIsZip = entry.RelativePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(entry.DownloadUrl))
        {
            var url = entry.DownloadUrl.Trim();
            if (entryIsZip || !url.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                return url;
            }
        }

        if (!string.IsNullOrWhiteSpace(entry.AssetName))
        {
            var assetName = entry.AssetName.Trim();
            var byAssetName = release.Assets.FirstOrDefault(a =>
                string.Equals(a.Name, assetName, StringComparison.OrdinalIgnoreCase));
            if (byAssetName is not null && (entryIsZip || !byAssetName.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
            {
                return byAssetName.BrowserDownloadUrl;
            }
        }

        var normalizedSlash = entry.RelativePath.Replace('\\', '/');
        var flattened = normalizedSlash.Replace('/', '_');
        var fileName = Path.GetFileName(normalizedSlash);

        var byFlattened = release.Assets.FirstOrDefault(a =>
            string.Equals(a.Name, flattened, StringComparison.OrdinalIgnoreCase));
        if (byFlattened is not null && (entryIsZip || !byFlattened.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
        {
            return byFlattened.BrowserDownloadUrl;
        }

        var byFileName = release.Assets.FirstOrDefault(a =>
            string.Equals(a.Name, fileName, StringComparison.OrdinalIgnoreCase));
        if (byFileName is not null && (entryIsZip || !byFileName.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
        {
            return byFileName.BrowserDownloadUrl;
        }

        return null;
    }

    internal static GitHubReleaseAsset? ResolvePackageZipAsset(GitHubReleaseInfo release, ModDeltaFileEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.AssetName) &&
            entry.AssetName.Trim().EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            var explicitZip = release.Assets.FirstOrDefault(a =>
                string.Equals(a.Name, entry.AssetName.Trim(), StringComparison.OrdinalIgnoreCase));
            if (explicitZip is not null)
            {
                return explicitZip;
            }
        }

        if (!string.IsNullOrWhiteSpace(entry.DownloadUrl) &&
            entry.DownloadUrl.Trim().EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            var url = entry.DownloadUrl.Trim();
            var matchingAsset = release.Assets.FirstOrDefault(a =>
                string.Equals(a.BrowserDownloadUrl, url, StringComparison.OrdinalIgnoreCase));
            if (matchingAsset is not null)
            {
                return matchingAsset;
            }

            var zipName = Path.GetFileName(new Uri(url).AbsolutePath);
            return new GitHubReleaseAsset(string.IsNullOrWhiteSpace(zipName) ? "mod-patch.zip" : zipName, 0, url);
        }

        var candidates = release.Assets
            .Where(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                && !a.Name.StartsWith("Rf1Launcher", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (candidates.Count == 0)
        {
            return null;
        }

        var modPatch = candidates.FirstOrDefault(a =>
            a.Name.Contains("ModPatch", StringComparison.OrdinalIgnoreCase)
            || a.Name.Contains("Patch", StringComparison.OrdinalIgnoreCase));
        return modPatch ?? candidates[0];
    }

    internal static ZipArchiveEntry? FindZipEntryForRelativePath(ZipArchive archive, string relativePath)
    {
        var normalizedTarget = relativePath.Replace('\\', '/').TrimStart('/');
        var suffixTarget = "/" + normalizedTarget;

        ZipArchiveEntry? suffixMatch = null;
        var shortestPrefixLength = int.MaxValue;

        foreach (var candidate in archive.Entries)
        {
            if (string.IsNullOrEmpty(candidate.Name))
            {
                continue;
            }

            var normalizedEntry = candidate.FullName.Replace('\\', '/').TrimStart('/');
            if (string.Equals(normalizedEntry, normalizedTarget, StringComparison.OrdinalIgnoreCase))
            {
                return candidate;
            }

            if (normalizedEntry.EndsWith(suffixTarget, StringComparison.OrdinalIgnoreCase) &&
                normalizedEntry.Length < shortestPrefixLength)
            {
                suffixMatch = candidate;
                shortestPrefixLength = normalizedEntry.Length;
            }
        }

        return suffixMatch;
    }

    private static ModDeltaManifest CreateDefaultDryRunManifest(GitHubReleaseInfo release) => new()
    {
        SchemaVersion = 1,
        ModId = "F1_Challenge_1999_2002_v3",
        Version = release.Version,
        PublishedAtUtc = release.PublishedAt ?? DateTimeOffset.UtcNow,
        Files =
        [
            new ModDeltaFileEntry
            {
                RelativePath = "GameData/Locations/DryRunSampleTrack/track_patch.gdb",
                Sha256 = new string('a', 64),
                Size = 2048,
                AssetName = "track_patch.gdb",
                DownloadUrl = $"https://github.com/dry-run/mod/releases/download/{release.TagName}/track_patch.gdb"
            },
            new ModDeltaFileEntry
            {
                RelativePath = "GameData/Vehicles/DryRunCar/car_textures.mas",
                Sha256 = new string('b', 64),
                Size = 4096,
                AssetName = "car_textures.mas",
                DownloadUrl = $"https://github.com/dry-run/mod/releases/download/{release.TagName}/car_textures.mas"
            }
        ]
    };

    private static byte[] DecodeSignaturePayload(byte[] raw)
    {
        if (raw.Length == Ed25519CryptoService.SignatureSize)
        {
            return raw;
        }

        try
        {
            var text = Encoding.UTF8.GetString(raw).Trim();
            return Convert.FromBase64String(text);
        }
        catch
        {
            return raw;
        }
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

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Best effort
        }
    }
}
