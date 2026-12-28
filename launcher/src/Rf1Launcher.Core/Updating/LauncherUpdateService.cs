using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Rf1Launcher.Core.Crypto;

namespace Rf1Launcher.Core.Updating;

/// <summary>
/// Checks GitHub Releases for launcher updates, downloads packages to a dedicated %TEMP% staging directory,
/// verifies SHA-256 and optional Ed25519 signatures, and generates an external helper script to swap
/// locked binaries safely after the running process exits.
/// </summary>
public sealed partial class LauncherUpdateService
{
    private readonly GitHubReleaseClient _releaseClient;
    private readonly string _tempRootDirectory;

    public LauncherUpdateService(
        GitHubReleaseClient releaseClient,
        string? tempRootDirectory = null)
    {
        _releaseClient = releaseClient ?? throw new ArgumentNullException(nameof(releaseClient));
        _tempRootDirectory = string.IsNullOrWhiteSpace(tempRootDirectory)
            ? Path.Combine(Path.GetTempPath(), "Rf1LauncherUpdate")
            : Path.GetFullPath(tempRootDirectory);
    }

    public async Task<LauncherUpdateCheckResult> CheckForUpdateAsync(
        string owner,
        string repo,
        string localVersion,
        CancellationToken ct = default)
    {
        var normalizedLocal = SemanticVersionComparer.NormalizeTag(localVersion);
        var fetch = await _releaseClient.GetLatestReleaseAsync(owner, repo, ct);

        if (fetch.Status != UpdateCheckStatus.UpdateAvailable || fetch.Release is null)
        {
            return new LauncherUpdateCheckResult(
                Status: fetch.Status,
                LocalVersion: normalizedLocal,
                LatestVersion: null,
                Release: fetch.Release,
                Message: fetch.Message,
                IsDryRun: fetch.IsDryRun,
                CheckedAtUtc: DateTimeOffset.UtcNow);
        }

        var release = fetch.Release;
        var latestTag = SemanticVersionComparer.NormalizeTag(release.TagName);
        var isNewer = SemanticVersionComparer.IsNewerVersion(release.TagName, normalizedLocal);

        return new LauncherUpdateCheckResult(
            Status: isNewer ? UpdateCheckStatus.UpdateAvailable : UpdateCheckStatus.UpToDate,
            LocalVersion: normalizedLocal,
            LatestVersion: latestTag,
            Release: release,
            Message: isNewer
                ? $"Launcher update available: {latestTag} (current {normalizedLocal})."
                : $"Launcher is up to date ({normalizedLocal}).",
            IsDryRun: fetch.IsDryRun,
            CheckedAtUtc: DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Downloads the launcher update asset (.zip or .exe) into %TEMP%/Rf1LauncherUpdate/&lt;version&gt;/,
    /// verifies SHA-256 and optional Ed25519 signature, and prepares the external helper .bat script.
    /// Deletes corrupt temp files immediately if verification fails.
    /// </summary>
    public async Task<LauncherUpdateStageResult> DownloadAndStageUpdateAsync(
        GitHubReleaseInfo release,
        string appDir,
        string targetExecutablePath,
        IProgress<UpdateProgress>? progress = null,
        string? expectedSha256 = null,
        string? expectedSignatureBase64 = null,
        ReadOnlyMemory<byte>? trustedPublicKey = null,
        int? processIdOverride = null,
        int maxRetries = 3,
        TimeSpan? initialBackoff = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(release);
        ArgumentException.ThrowIfNullOrWhiteSpace(appDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetExecutablePath);

        var asset = SelectLauncherAsset(release);
        if (asset is null)
        {
            return new LauncherUpdateStageResult(
                false,
                null,
                null,
                false,
                $"Release '{release.TagName}' does not contain a .zip or .exe launcher asset.");
        }

        var versionFolder = SanitizePathSegment(
            string.IsNullOrWhiteSpace(release.Version) ? release.TagName : release.Version);
        var versionTempDir = Path.Combine(_tempRootDirectory, versionFolder);
        Directory.CreateDirectory(versionTempDir);

        var safeAssetName = Path.GetFileName(asset.Name);
        var downloadedPath = Path.Combine(versionTempDir, safeAssetName);
        var isZip = safeAssetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

        if (_releaseClient.IsDryRun)
        {
            progress?.Report(new UpdateProgress(
                UpdateStage.Completed,
                safeAssetName,
                asset.Size,
                asset.Size,
                1,
                1,
                100,
                $"[Dry-Run] Simulated staging of {safeAssetName}."));

            var dryPlan = new UpdateApplyPlan(
                TargetVersion: SemanticVersionComparer.NormalizeTag(release.TagName),
                DownloadUrl: asset.BrowserDownloadUrl,
                AssetName: safeAssetName,
                TempDir: versionTempDir,
                DownloadedFilePath: downloadedPath,
                HelperScriptPath: Path.Combine(versionTempDir, "apply-launcher-update.bat"),
                AppDir: Path.GetFullPath(appDir),
                TargetExecutablePath: Path.GetFullPath(targetExecutablePath),
                CurrentProcessId: processIdOverride ?? Environment.ProcessId,
                BackupDir: Path.Combine(versionTempDir, "backup"),
                ExpectedSha256: expectedSha256,
                ExpectedEd25519SignatureBase64: expectedSignatureBase64,
                IsZipArchive: isZip);

            PrepareHelperScript(dryPlan);
            return new LauncherUpdateStageResult(
                true,
                dryPlan,
                expectedSha256,
                false,
                $"[Dry-Run] Staged launcher update {dryPlan.TargetVersion} without modifying live binaries.");
        }

        try
        {
            await _releaseClient.DownloadFileAsync(
                asset.BrowserDownloadUrl,
                downloadedPath,
                progress,
                maxRetries: maxRetries,
                initialBackoff: initialBackoff,
                displayFileName: safeAssetName,
                fileIndex: 0,
                totalFiles: 1,
                ct: ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            TryDeleteFile(downloadedPath);
            throw;
        }
        catch (Exception ex)
        {
            TryDeleteFile(downloadedPath);
            return new LauncherUpdateStageResult(false, null, null, false, ex.Message);
        }

        progress?.Report(new UpdateProgress(
            UpdateStage.Verifying,
            safeAssetName,
            asset.Size,
            asset.Size,
            1,
            1,
            100,
            $"Verifying integrity of {safeAssetName}..."));

        var actualSha256 = await ModDeltaManifestHelper.ComputeFileSha256Async(downloadedPath, ct);

        // 1. Resolve and verify SHA-256 if provided or published in release metadata/assets
        var resolvedExpectedSha = await ResolveExpectedSha256Async(release, asset, expectedSha256, ct);
        if (!string.IsNullOrWhiteSpace(resolvedExpectedSha))
        {
            if (!UpdatePathGuard.IsValidSha256Hex(resolvedExpectedSha))
            {
                TryDeleteFile(downloadedPath);
                return new LauncherUpdateStageResult(
                    false,
                    null,
                    actualSha256,
                    false,
                    $"Published SHA-256 checksum '{resolvedExpectedSha}' is malformed. Corrupt download removed.");
            }

            if (!string.Equals(actualSha256, resolvedExpectedSha.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                TryDeleteFile(downloadedPath);
                return new LauncherUpdateStageResult(
                    false,
                    null,
                    actualSha256,
                    false,
                    $"SHA-256 verification failed for '{safeAssetName}' (expected {resolvedExpectedSha}, got {actualSha256}). Corrupt download deleted.");
            }
        }

        // 2. Optional Ed25519 verification if a .sig asset or explicit signature is present
        var signatureVerified = false;
        var sigPayload = await ResolveSignatureBytesAsync(release, asset, expectedSignatureBase64, ct);
        if (sigPayload is not null)
        {
            var pubKeyBytes = trustedPublicKey.HasValue && !trustedPublicKey.Value.IsEmpty
                ? trustedPublicKey.Value
                : new ReadOnlyMemory<byte>(LauncherTrustStore.GetPinnedPublicKeyBytes());

            var fileBytes = await File.ReadAllBytesAsync(downloadedPath, ct);
            var validSig = Ed25519CryptoService.Verify(fileBytes, sigPayload, pubKeyBytes.Span);
            if (!validSig)
            {
                TryDeleteFile(downloadedPath);
                return new LauncherUpdateStageResult(
                    false,
                    null,
                    actualSha256,
                    false,
                    $"Ed25519 signature verification failed for '{safeAssetName}'. Corrupt or untrusted download deleted.");
            }

            signatureVerified = true;
        }

        var plan = new UpdateApplyPlan(
            TargetVersion: SemanticVersionComparer.NormalizeTag(release.TagName),
            DownloadUrl: asset.BrowserDownloadUrl,
            AssetName: safeAssetName,
            TempDir: versionTempDir,
            DownloadedFilePath: downloadedPath,
            HelperScriptPath: Path.Combine(versionTempDir, "apply-launcher-update.bat"),
            AppDir: Path.GetFullPath(appDir),
            TargetExecutablePath: Path.GetFullPath(targetExecutablePath),
            CurrentProcessId: processIdOverride ?? Environment.ProcessId,
            BackupDir: Path.Combine(versionTempDir, "backup"),
            ExpectedSha256: resolvedExpectedSha ?? actualSha256,
            ExpectedEd25519SignatureBase64: sigPayload is not null ? Convert.ToBase64String(sigPayload) : null,
            IsZipArchive: isZip);

        PrepareHelperScript(plan);

        progress?.Report(new UpdateProgress(
            UpdateStage.Applying,
            safeAssetName,
            asset.Size,
            asset.Size,
            1,
            1,
            100,
            $"Update {plan.TargetVersion} verified and staged."));

        return new LauncherUpdateStageResult(
            true,
            plan,
            actualSha256,
            signatureVerified,
            $"Verified and staged {safeAssetName} ({actualSha256[..12]}...).");
    }

    /// <summary>
    /// Pure/testable helper script generator. Writes a Windows .bat helper script to <see cref="UpdateApplyPlan.HelperScriptPath"/>
    /// that waits for the running PID to exit, backs up the current executable, extracts/swaps binaries while
    /// strictly preserving LauncherData/ and UserData/, relaunches the updated launcher, and cleans temp files.
    /// </summary>
    public string PrepareHelperScript(UpdateApplyPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentException.ThrowIfNullOrWhiteSpace(plan.HelperScriptPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(plan.TempDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(plan.AppDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(plan.TargetExecutablePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(plan.DownloadedFilePath);

        Directory.CreateDirectory(plan.TempDir);

        var cleanTempDir = TrimTrailingSeparators(plan.TempDir);
        var cleanAppDir = TrimTrailingSeparators(plan.AppDir);
        var cleanBackupDir = TrimTrailingSeparators(plan.BackupDir);
        var stageExtractDir = TrimTrailingSeparators(Path.Combine(cleanTempDir, "extracted"));
        var exeName = Path.GetFileName(plan.TargetExecutablePath);
        var backupExePath = Path.Combine(cleanBackupDir, exeName + ".bak");

        var sb = new StringBuilder();
        sb.AppendLine("@echo off");
        sb.AppendLine("setlocal EnableExtensions");
        sb.AppendLine($"set \"TARGET_PID={plan.CurrentProcessId}\"");
        sb.AppendLine($"set \"TEMP_UPDATE_DIR={EscapeBatValue(cleanTempDir)}\"");
        sb.AppendLine($"set \"DOWNLOADED_FILE={EscapeBatValue(plan.DownloadedFilePath)}\"");
        sb.AppendLine($"set \"STAGE_DIR={EscapeBatValue(stageExtractDir)}\"");
        sb.AppendLine($"set \"APP_DIR={EscapeBatValue(cleanAppDir)}\"");
        sb.AppendLine($"set \"TARGET_EXE={EscapeBatValue(plan.TargetExecutablePath)}\"");
        sb.AppendLine($"set \"BACKUP_DIR={EscapeBatValue(cleanBackupDir)}\"");
        sb.AppendLine($"set \"BACKUP_EXE={EscapeBatValue(backupExePath)}\"");
        sb.AppendLine();
        sb.AppendLine("REM Wait for running launcher PID to exit before swapping binaries");
        sb.AppendLine("set /a WAIT_COUNT=0");
        sb.AppendLine(":wait_pid");
        sb.AppendLine("tasklist /FI \"PID eq %TARGET_PID%\" /NH 2>nul | find /I \"%TARGET_PID%\" >nul");
        sb.AppendLine("if %ERRORLEVEL%==0 (");
        sb.AppendLine("    set /a WAIT_COUNT+=1");
        sb.AppendLine("    if %WAIT_COUNT% GEQ 60 goto apply_update");
        sb.AppendLine("    ping -n 2 127.0.0.1 >nul");
        sb.AppendLine("    goto wait_pid");
        sb.AppendLine(")");
        sb.AppendLine("ping -n 2 127.0.0.1 >nul");
        sb.AppendLine();
        sb.AppendLine(":apply_update");
        sb.AppendLine("REM Never delete or overwrite LauncherData\\ or UserData\\");
        sb.AppendLine("if not exist \"%BACKUP_DIR%\" mkdir \"%BACKUP_DIR%\"");
        sb.AppendLine("if exist \"%TARGET_EXE%\" copy /Y \"%TARGET_EXE%\" \"%BACKUP_EXE%\" >nul");
        sb.AppendLine();

        if (plan.IsZipArchive)
        {
            sb.AppendLine("if exist \"%STAGE_DIR%\" rmdir /S /Q \"%STAGE_DIR%\"");
            sb.AppendLine("mkdir \"%STAGE_DIR%\"");
            sb.AppendLine("powershell -NoProfile -ExecutionPolicy Bypass -Command \"Expand-Archive -LiteralPath '%DOWNLOADED_FILE%' -DestinationPath '%STAGE_DIR%' -Force\"");
            sb.AppendLine("if errorlevel 1 exit /b 1");
            sb.AppendLine("robocopy \"%STAGE_DIR%\" \"%APP_DIR%\" /E /IS /IT /XD LauncherData UserData SavedLogs /R:5 /W:1 >nul");
            sb.AppendLine("if %ERRORLEVEL% GEQ 8 exit /b %ERRORLEVEL%");
            sb.AppendLine("if exist \"%STAGE_DIR%\\Rf1Launcher.exe\" if /I not \"%TARGET_EXE%\"==\"%APP_DIR%\\Rf1Launcher.exe\" copy /Y \"%STAGE_DIR%\\Rf1Launcher.exe\" \"%TARGET_EXE%\" >nul");
        }
        else
        {
            sb.AppendLine("copy /Y \"%DOWNLOADED_FILE%\" \"%TARGET_EXE%\" >nul");
            sb.AppendLine("if errorlevel 1 exit /b %ERRORLEVEL%");
        }

        sb.AppendLine();
        sb.AppendLine("REM Relaunch updated launcher");
        sb.AppendLine("if exist \"%TARGET_EXE%\" start \"\" \"%TARGET_EXE%\"");
        sb.AppendLine();
        sb.AppendLine("REM Clean up temp staging artifacts (LauncherData and UserData untouched)");
        sb.AppendLine("if exist \"%STAGE_DIR%\" rmdir /S /Q \"%STAGE_DIR%\"");
        sb.AppendLine("if exist \"%DOWNLOADED_FILE%\" del /F /Q \"%DOWNLOADED_FILE%\"");
        sb.AppendLine("endlocal");

        File.WriteAllText(plan.HelperScriptPath, sb.ToString(), Encoding.ASCII);
        return plan.HelperScriptPath;
    }

    /// <summary>
    /// Starts the generated helper script detached and triggers the caller's exit callback
    /// so the running executable unlocks and is replaced cleanly.
    /// </summary>
    public Process LaunchHelperAndSignalExit(UpdateApplyPlan plan, Action? signalExit = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!File.Exists(plan.HelperScriptPath))
        {
            throw new FileNotFoundException("Helper update script was not prepared.", plan.HelperScriptPath);
        }

        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c \"{plan.HelperScriptPath}\"",
            WorkingDirectory = plan.TempDir,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start external launcher update helper.");

        signalExit?.Invoke();
        return process;
    }

    public static GitHubReleaseAsset? SelectLauncherAsset(GitHubReleaseInfo release)
    {
        if (release.Assets.Count == 0)
        {
            return null;
        }

        var zipPreferred = release.Assets.FirstOrDefault(a =>
            a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
            a.Name.Contains("launcher", StringComparison.OrdinalIgnoreCase));
        if (zipPreferred is not null)
        {
            return zipPreferred;
        }

        var anyZip = release.Assets.FirstOrDefault(a =>
            a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
        if (anyZip is not null)
        {
            return anyZip;
        }

        return release.Assets.FirstOrDefault(a =>
            a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
    }

    private async Task<string?> ResolveExpectedSha256Async(
        GitHubReleaseInfo release,
        GitHubReleaseAsset asset,
        string? explicitSha256,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(explicitSha256))
        {
            return explicitSha256.Trim();
        }

        if (!string.IsNullOrWhiteSpace(asset.Digest))
        {
            var digest = asset.Digest.Trim();
            if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                return digest["sha256:".Length..].Trim();
            }

            if (UpdatePathGuard.IsValidSha256Hex(digest))
            {
                return digest;
            }
        }

        var companionAsset = release.Assets.FirstOrDefault(a =>
            string.Equals(a.Name, $"{asset.Name}.sha256", StringComparison.OrdinalIgnoreCase));
        if (companionAsset is not null)
        {
            var content = await _releaseClient.DownloadStringAsync(companionAsset.BrowserDownloadUrl, ct: ct);
            return ParseSha256FromChecksumText(content, asset.Name);
        }

        var checksumsAsset = release.Assets.FirstOrDefault(a =>
            string.Equals(a.Name, "checksums.txt", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a.Name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase));
        if (checksumsAsset is not null)
        {
            var content = await _releaseClient.DownloadStringAsync(checksumsAsset.BrowserDownloadUrl, ct: ct);
            return ParseSha256FromChecksumText(content, asset.Name);
        }

        return null;
    }

    private async Task<byte[]?> ResolveSignatureBytesAsync(
        GitHubReleaseInfo release,
        GitHubReleaseAsset asset,
        string? explicitSignatureBase64,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(explicitSignatureBase64))
        {
            return DecodeSignaturePayload(Encoding.UTF8.GetBytes(explicitSignatureBase64.Trim()));
        }

        var sigAsset = release.Assets.FirstOrDefault(a =>
            string.Equals(a.Name, $"{asset.Name}.sig", StringComparison.OrdinalIgnoreCase));
        if (sigAsset is null)
        {
            return null;
        }

        var raw = await _releaseClient.DownloadBytesAsync(sigAsset.BrowserDownloadUrl, ct: ct);
        return DecodeSignaturePayload(raw);
    }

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

    internal static string? ParseSha256FromChecksumText(string content, string assetName)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return null;
        }

        var lines = content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string? singleHexFallback = null;

        foreach (var line in lines)
        {
            var match = Sha256LineRegex().Match(line);
            if (!match.Success)
            {
                continue;
            }

            var hex = match.Groups["hex"].Value;
            var filePart = match.Groups["file"].Value.Trim();

            if (string.IsNullOrEmpty(filePart))
            {
                singleHexFallback ??= hex;
                continue;
            }

            if (string.Equals(Path.GetFileName(filePart), assetName, StringComparison.OrdinalIgnoreCase))
            {
                return hex;
            }
        }

        return lines.Length == 1 ? singleHexFallback : null;
    }

    private static string SanitizePathSegment(string input)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(input.Length);
        foreach (var ch in input.Trim())
        {
            sb.Append(invalid.Contains(ch) ? '_' : ch);
        }
        var sanitized = sb.ToString().Trim('.');
        return string.IsNullOrWhiteSpace(sanitized) ? "latest" : sanitized;
    }

    private static string TrimTrailingSeparators(string path)
    {
        var trimmed = path.Trim();
        if (trimmed.Length <= 3 && trimmed.Length >= 2 && trimmed[1] == ':')
        {
            return trimmed;
        }

        return trimmed.TrimEnd('\\', '/');
    }

    private static string EscapeBatValue(string value) => value.Replace("%", "%%");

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

    [GeneratedRegex(@"^(?<hex>[0-9a-fA-F]{64})(?:\s+\*?(?<file>.+))?$")]
    private static partial Regex Sha256LineRegex();
}
