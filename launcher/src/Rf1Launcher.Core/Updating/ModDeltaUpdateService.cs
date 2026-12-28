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
    private readonly Func<string, long?> _availableFreeSpaceProvider;

    /// <summary>
    /// When true (default), per-PC/runtime files (Config.ini, *.bak, *.log, *.dxvk-cache, UserData/, etc.)
    /// present in a release manifest are safely skipped instead of failing validation or overwriting local user files.
    /// </summary>
    public bool SkipPerPcProtectedEntries { get; set; } = true;

    public ModDeltaUpdateService(
        GitHubReleaseClient releaseClient,
        Func<GitHubReleaseInfo, ModDeltaManifest?>? dryRunManifestFactory = null,
        Func<string, long?>? availableFreeSpaceProvider = null)
    {
        _releaseClient = releaseClient ?? throw new ArgumentNullException(nameof(releaseClient));
        _dryRunManifestFactory = dryRunManifestFactory;
        _availableFreeSpaceProvider = availableFreeSpaceProvider ?? GetDriveAvailableFreeSpace;
    }

    /// <summary>
    /// Returns true when the game is not installed yet (empty path, missing directory, or missing rFactor.exe).
    /// </summary>
    public static bool IsFullGameInstallRequired(string? gameDir)
    {
        if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
        {
            return true;
        }

        return !File.Exists(Path.Combine(gameDir, "rFactor.exe"));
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
                // Side-effect-free check: ComputeLocalDiffAsync handles non-existent gameDir cleanly
                // (marks all non-excluded files missing for Zero-to-Play full install) without mutating disk.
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

        // Disk-space pre-check BEFORE creating staging artifacts or downloading any bytes
        var diskCheckError = ValidateDiskSpaceForUpdate(release, diff, gameDir, stagingRoot);
        if (!string.IsNullOrWhiteSpace(diskCheckError))
        {
            return new ModDeltaApplyResult(
                false,
                0,
                diff.SkippedUnchangedCount,
                0,
                0,
                diskCheckError,
                Array.Empty<string>(),
                NetworkBytesDownloaded: 0);
        }

        Directory.CreateDirectory(stagingRoot);

        var updatedPaths = new List<string>();
        var openedZipsByUrl = new Dictionary<string, CachedPackageZip>(StringComparer.OrdinalIgnoreCase);
        long totalBytesWritten = 0;
        long totalNetworkBytesDownloaded = 0;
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
                var completedBytesBeforeThisFile = totalBytesWritten;
                var fileIndex = i;

                var perFileProgress = progress is null
                    ? null
                    : new Progress<UpdateProgress>(p =>
                    {
                        var cumulativeBytes = completedBytesBeforeThisFile + p.BytesReceived;
                        var denom = Math.Max(totalExpectedBytes, p.TotalBytes > 0 ? completedBytesBeforeThisFile + p.TotalBytes : cumulativeBytes);
                        var overallPct = denom > 0
                            ? Math.Clamp(cumulativeBytes * 100.0 / denom, 0, 100)
                            : Math.Clamp((fileIndex + (p.Percent / 100.0)) * 100.0 / totalFiles, 0, 100);

                        progress.Report(new UpdateProgress(
                            UpdateStage.Downloading,
                            p.CurrentFile,
                            cumulativeBytes,
                            Math.Max(denom, cumulativeBytes),
                            fileIndex,
                            diff.ChangedFiles.Count,
                            overallPct,
                            $"Downloading {p.CurrentFile} ({fileIndex + 1}/{diff.ChangedFiles.Count})...",
                            BytesPerSecond: p.BytesPerSecond,
                            EstimatedRemainingSeconds: p.EstimatedRemainingSeconds));
                    });

                var individualUrl = ResolveIndividualEntryDownloadUrl(release, entry);
                if (!string.IsNullOrWhiteSpace(individualUrl))
                {
                    var transfer = await _releaseClient.DownloadFileWithResultAsync(
                        individualUrl,
                        stagedFilePath,
                        perFileProgress,
                        maxRetries: maxRetries,
                        initialBackoff: initialBackoff,
                        displayFileName: entry.RelativePath,
                        fileIndex: i,
                        totalFiles: diff.ChangedFiles.Count,
                        ct: ct);
                    totalNetworkBytesDownloaded += transfer.NetworkBytesTransferred;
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
                            totalBytesWritten,
                            $"No release asset or mod package .zip found on '{release.TagName}' for '{entry.RelativePath}' (expected '{expectedName}').",
                            updatedPaths,
                            NetworkBytesDownloaded: totalNetworkBytesDownloaded);
                    }

                    if (!openedZipsByUrl.TryGetValue(packageAsset.BrowserDownloadUrl, out var cachedZip))
                    {
                        var cachedZipPath = Path.Combine(stagingRoot, $"pkg_{openedZipsByUrl.Count}_{Path.GetFileName(packageAsset.Name)}");
                        var transfer = await _releaseClient.DownloadFileWithResultAsync(
                            packageAsset.BrowserDownloadUrl,
                            cachedZipPath,
                            perFileProgress,
                            maxRetries: maxRetries,
                            initialBackoff: initialBackoff,
                            displayFileName: packageAsset.Name,
                            fileIndex: i,
                            totalFiles: diff.ChangedFiles.Count,
                            ct: ct);
                        totalNetworkBytesDownloaded += transfer.NetworkBytesTransferred;

                        // Verify zip SHA-256 digest when published by GitHub API on the release asset
                        if (!string.IsNullOrWhiteSpace(packageAsset.Digest))
                        {
                            var expectedZipSha = packageAsset.Digest.Trim();
                            if (expectedZipSha.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                            {
                                expectedZipSha = expectedZipSha["sha256:".Length..].Trim();
                            }

                            if (UpdatePathGuard.IsValidSha256Hex(expectedZipSha))
                            {
                                var actualZipSha = await ModDeltaManifestHelper.ComputeFileSha256Async(cachedZipPath, ct);
                                if (!string.Equals(actualZipSha, expectedZipSha, StringComparison.OrdinalIgnoreCase))
                                {
                                    TryDeleteFile(cachedZipPath);
                                    return new ModDeltaApplyResult(
                                        false,
                                        updatedPaths.Count,
                                        diff.SkippedUnchangedCount,
                                        0,
                                        totalBytesWritten,
                                        $"SHA-256 mismatch for downloaded archive '{packageAsset.Name}' (expected {expectedZipSha}, got {actualZipSha}).",
                                        updatedPaths,
                                        NetworkBytesDownloaded: totalNetworkBytesDownloaded);
                                }
                            }
                        }

                        cachedZip = CachedPackageZip.Open(cachedZipPath);
                        openedZipsByUrl[packageAsset.BrowserDownloadUrl] = cachedZip;
                    }

                    var zipEntry = cachedZip.FindEntry(entry.RelativePath);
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
                            totalBytesWritten,
                            $"File '{entry.RelativePath}' was not found inside release package '{packageAsset.Name}'.",
                            updatedPaths,
                            NetworkBytesDownloaded: totalNetworkBytesDownloaded);
                    }

                    zipEntry.ExtractToFile(stagedFilePath, overwrite: true);
                }

                progress?.Report(new UpdateProgress(
                    UpdateStage.Verifying,
                    entry.RelativePath,
                    completedBytesBeforeThisFile + new FileInfo(stagedFilePath).Length,
                    Math.Max(totalExpectedBytes, completedBytesBeforeThisFile),
                    i + 1,
                    diff.ChangedFiles.Count,
                    Math.Clamp((i + 1) * 100.0 / totalFiles, 0, 100),
                    $"Verifying SHA-256 for {entry.RelativePath} ({i + 1}/{diff.ChangedFiles.Count})..."));

                var actualSha = await ModDeltaManifestHelper.ComputeFileSha256Async(stagedFilePath, ct);
                if (!string.Equals(actualSha, entry.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    TryDeleteFile(stagedFilePath);
                    return new ModDeltaApplyResult(
                        false,
                        updatedPaths.Count,
                        diff.SkippedUnchangedCount,
                        0,
                        totalBytesWritten,
                        $"SHA-256 mismatch for downloaded file '{entry.RelativePath}' (expected {entry.Sha256}, got {actualSha}). Staged file discarded.",
                        updatedPaths,
                        NetworkBytesDownloaded: totalNetworkBytesDownloaded);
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

                totalBytesWritten += new FileInfo(targetPath).Length;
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
                totalBytesWritten,
                Math.Max(totalExpectedBytes, totalBytesWritten),
                diff.ChangedFiles.Count,
                diff.ChangedFiles.Count,
                100,
                $"Updated {updatedPaths.Count} file(s), skipped {diff.SkippedUnchangedCount} unchanged."));

            return new ModDeltaApplyResult(
                true,
                updatedPaths.Count,
                diff.SkippedUnchangedCount,
                deletedCount,
                totalBytesWritten,
                $"Updated {updatedPaths.Count} file(s), skipped {diff.SkippedUnchangedCount} unchanged, removed {deletedCount}.",
                updatedPaths,
                NetworkBytesDownloaded: totalNetworkBytesDownloaded);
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
                totalBytesWritten,
                ex.Message,
                updatedPaths,
                NetworkBytesDownloaded: totalNetworkBytesDownloaded);
        }
        finally
        {
            foreach (var opened in openedZipsByUrl.Values)
            {
                opened.Dispose();
            }
            openedZipsByUrl.Clear();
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
        ModId = "F1_Challenge_1999_2002_v4",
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

    private string? ValidateDiskSpaceForUpdate(
        GitHubReleaseInfo release,
        ModDeltaDiffResult diff,
        string gameDir,
        string stagingRoot)
    {
        if (diff.ChangedFiles.Count == 0)
        {
            return null;
        }

        var targetExtractedBytes = Math.Max(0L, diff.TotalDownloadBytes);

        // Estimate staging footprint: distinct archive sizes (if known) or fallback to extracted size
        long stagingArchiveBytes = 0;
        var seenZipUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in diff.ChangedFiles)
        {
            var individualUrl = ResolveIndividualEntryDownloadUrl(release, entry);
            if (!string.IsNullOrWhiteSpace(individualUrl))
            {
                stagingArchiveBytes += Math.Max(0L, entry.Size);
                continue;
            }

            var pkg = ResolvePackageZipAsset(release, entry);
            if (pkg is not null && seenZipUrls.Add(pkg.BrowserDownloadUrl))
            {
                stagingArchiveBytes += pkg.Size > 0 ? pkg.Size : Math.Max(0L, entry.Size);
            }
        }

        // Include modest safety buffer (up to 64 MB for large installs; 10% for small updates)
        var safetyBuffer = Math.Min(64L * 1024 * 1024, Math.Max(1024L, (targetExtractedBytes + stagingArchiveBytes) / 10));

        var gameRoot = GetVolumeRootKey(gameDir);
        var stagingVolRoot = GetVolumeRootKey(stagingRoot);

        var gameFree = _availableFreeSpaceProvider(gameDir);
        var stagingFree = _availableFreeSpaceProvider(stagingRoot);

        if (string.Equals(gameRoot, stagingVolRoot, StringComparison.OrdinalIgnoreCase))
        {
            var combinedRequired = targetExtractedBytes + stagingArchiveBytes + safetyBuffer;
            if (gameFree.HasValue && gameFree.Value < combinedRequired)
            {
                return $"Insufficient disk space on '{gameRoot}': need at least {FormatSizeShort(combinedRequired)}, only {FormatSizeShort(gameFree.Value)} available.";
            }
        }
        else
        {
            var targetRequired = targetExtractedBytes + safetyBuffer;
            if (gameFree.HasValue && gameFree.Value < targetRequired)
            {
                return $"Insufficient disk space on target drive '{gameRoot}': need at least {FormatSizeShort(targetRequired)}, only {FormatSizeShort(gameFree.Value)} available.";
            }

            var stagingRequired = stagingArchiveBytes + safetyBuffer;
            if (stagingFree.HasValue && stagingFree.Value < stagingRequired)
            {
                return $"Insufficient temp disk space on '{stagingVolRoot}': need at least {FormatSizeShort(stagingRequired)}, only {FormatSizeShort(stagingFree.Value)} available.";
            }
        }

        return null;
    }

    private static string GetVolumeRootKey(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            return Path.GetPathRoot(full) ?? full;
        }
        catch
        {
            return path;
        }
    }

    private static long? GetDriveAvailableFreeSpace(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrWhiteSpace(root))
            {
                return null;
            }

            var drive = new DriveInfo(root);
            return drive.IsReady ? drive.AvailableFreeSpace : null;
        }
        catch
        {
            return null;
        }
    }

    private static string FormatSizeShort(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024 * 1024):F2} GB";
        if (bytes >= 1024L * 1024) return $"{bytes / (1024.0 * 1024):F1} MB";
        if (bytes >= 1024L) return $"{bytes / 1024.0:F1} KB";
        return $"{bytes} B";
    }

    private sealed class CachedPackageZip : IDisposable
    {
        private readonly ZipArchive _archive;
        private readonly Dictionary<string, ZipArchiveEntry> _exactIndex;

        private CachedPackageZip(ZipArchive archive, Dictionary<string, ZipArchiveEntry> exactIndex)
        {
            _archive = archive;
            _exactIndex = exactIndex;
        }

        public static CachedPackageZip Open(string zipPath)
        {
            var archive = ZipFile.OpenRead(zipPath);
            var index = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name))
                {
                    continue;
                }

                var normalized = entry.FullName.Replace('\\', '/').TrimStart('/');
                index.TryAdd(normalized, entry);

                // Also index normalized path with known wrapper prefixes stripped so full-pack zips
                // (e.g. rFChallenge99-02_v2/rFactor/... or rFactor/...) match manifest paths in O(1)
                // without ever causing rFactor/rFactor/ double-nesting.
                var stripped = StripKnownGameRootPrefix(normalized);
                if (!string.Equals(stripped, normalized, StringComparison.OrdinalIgnoreCase))
                {
                    index.TryAdd(stripped, entry);
                }
            }

            return new CachedPackageZip(archive, index);
        }

        public ZipArchiveEntry? FindEntry(string relativePath)
        {
            var normalizedTarget = relativePath.Replace('\\', '/').TrimStart('/');
            if (_exactIndex.TryGetValue(normalizedTarget, out var direct))
            {
                return direct;
            }

            return FindZipEntryForRelativePath(_archive, normalizedTarget);
        }

        private static string StripKnownGameRootPrefix(string normalizedEntry)
        {
            var idx = normalizedEntry.IndexOf("/rFactor/", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                return normalizedEntry[(idx + "/rFactor/".Length)..];
            }

            if (normalizedEntry.StartsWith("rFactor/", StringComparison.OrdinalIgnoreCase))
            {
                return normalizedEntry["rFactor/".Length..];
            }

            return normalizedEntry;
        }

        public void Dispose() => _archive.Dispose();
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
