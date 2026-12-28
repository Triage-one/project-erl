using System.Security.Cryptography;
using Rf1Launcher.Core.Locking;
using Rf1Launcher.Core.Manifest;
using Rf1Launcher.Core.Pe;
using Rf1Launcher.Core.Vault;

namespace Rf1Launcher.Core.Integrity;

/// <summary>
/// High-level integrity verification state displayed to the user.
/// </summary>
public enum VerificationBadgeState
{
    Unknown,
    Verified,
    Locked,
    Mismatch
}

/// <summary>
/// Specific integrity violation categories reported by <see cref="IntegrityGateService"/>.
/// </summary>
public enum ViolationKind
{
    MissingManifest,
    InvalidSignature,
    VaultMismatch,
    UnauthorizedRootDll,
    UnauthorizedPluginFile,
    MissingTrackedFile,
    FileLockFailed,
    HashMismatch,
    PeValidationFailed
}

/// <summary>
/// Describes a single integrity gate failure.
/// </summary>
public sealed record IntegrityViolation(
    ViolationKind Kind,
    string RelativePath,
    string Message);

/// <summary>
/// Outcome of running the pre-launch integrity gate.
/// </summary>
public sealed record IntegrityGateResult(
    VerificationBadgeState BadgeState,
    bool Passed,
    string? ManifestSha256,
    bool PeLargeAddressAware,
    int VerifiedFileCount,
    IReadOnlyList<IntegrityViolation> Violations,
    IntegritySessionLease? Lease,
    IReadOnlyList<string>? ManifestRelativePaths = null);

/// <summary>
/// Fail-closed pre-launch integrity gate performing Ed25519 manifest verification, vault comparison,
/// root DLL &amp; plugin allowlist checks, and zero-TOCTOU single-pass FileStream locking + SHA-256 verification.
/// </summary>
public sealed class IntegrityGateService
{
    /// <summary>
    /// Verifies the game directory against the signed manifest and optional vault, and acquires
    /// <see cref="IntegritySessionLease"/> handles in a single pass.
    /// If any violation occurs, all acquired handles are disposed immediately.
    /// </summary>
    public async Task<IntegrityGateResult> VerifyAndAcquireSessionLeaseAsync(
        string gameDir,
        ReadOnlyMemory<byte> trustedPublicKey,
        string? vaultDir = null,
        bool acquireLocks = true,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);

        var fullGameDir = Path.GetFullPath(gameDir);
        var manifestPath = Path.Combine(fullGameDir, "manifest.json");
        var signaturePath = Path.Combine(fullGameDir, "manifest.sig");
        var violations = new List<IntegrityViolation>();

        if (!File.Exists(manifestPath) || !File.Exists(signaturePath))
        {
            violations.Add(new IntegrityViolation(
                ViolationKind.MissingManifest,
                "manifest.json",
                "Signed manifest.json or manifest.sig is missing."));
            return MismatchResult(null, false, 0, violations);
        }

        // 1. Verify signature over raw manifest.json bytes BEFORE parsing JSON
        var verification = await ManifestVerifier.VerifyFilesAsync(manifestPath, signaturePath, trustedPublicKey, ct).ConfigureAwait(false);
        if (!verification.IsValid || verification.Manifest is null)
        {
            violations.Add(new IntegrityViolation(
                ViolationKind.InvalidSignature,
                "manifest.sig",
                verification.FailureReason ?? "Manifest signature verification failed."));
            return MismatchResult(verification.ManifestSha256, false, 0, violations);
        }

        var manifest = verification.Manifest;
        var manifestEntries = manifest.Entries.ToDictionary(e => e.RelativePath, StringComparer.OrdinalIgnoreCase);
        var manifestRelativePaths = manifest.Entries.Select(e => e.RelativePath).ToArray();

        // Explicitly require rFactor.exe to be tracked in the signed manifest
        if (!manifestEntries.ContainsKey("rFactor.exe"))
        {
            violations.Add(new IntegrityViolation(
                ViolationKind.MissingTrackedFile,
                "rFactor.exe",
                "Required core binary 'rFactor.exe' is missing from the signed manifest."));
        }

        // 2. Optional vault baseline metadata validation (hash comparison is performed zero-TOCTOU in step 5)
        byte[]? expectedVaultExeHash = null;
        if (!string.IsNullOrWhiteSpace(vaultDir))
        {
            var vaultService = new ProtectedVaultService();
            var vaultInspection = await vaultService.InspectVaultAsync(vaultDir, ct).ConfigureAwait(false);
            if (!vaultInspection.IsValid || vaultInspection.Metadata is null)
            {
                violations.Add(new IntegrityViolation(
                    ViolationKind.VaultMismatch,
                    "rFactor.exe",
                    string.Join("; ", vaultInspection.Issues)));
            }
            else
            {
                var exeRecord = vaultInspection.Metadata.Binaries.FirstOrDefault(b =>
                    b is not null && string.Equals(b.FileName, "rFactor.exe", StringComparison.OrdinalIgnoreCase));
                if (exeRecord is null)
                {
                    violations.Add(new IntegrityViolation(
                        ViolationKind.VaultMismatch,
                        "rFactor.exe",
                        "Binary 'rFactor.exe' is not tracked in vault metadata."));
                }
                else
                {
                    try
                    {
                        expectedVaultExeHash = Convert.FromHexString(exeRecord.Sha256);
                    }
                    catch (FormatException)
                    {
                        violations.Add(new IntegrityViolation(
                            ViolationKind.VaultMismatch,
                            "rFactor.exe",
                            "Vault record for 'rFactor.exe' contains an invalid SHA-256 hex digest."));
                    }
                }
            }
        }

        // 3. Root directory extra DLL/plugin & symlink check
        CheckRootDirectory(fullGameDir, manifestEntries, violations);

        // 4. Plugins/** and ReplayFridge/Plugins/** recursive extra file & junction/symlink check
        CheckPluginDirectory(fullGameDir, Path.Combine(fullGameDir, "Plugins"), manifest, manifestEntries, violations);
        CheckPluginDirectory(fullGameDir, Path.Combine(fullGameDir, "ReplayFridge", "Plugins"), manifest, manifestEntries, violations);

        // 5. Zero-TOCTOU single-pass lock + hash + PE inspection + vault hash comparison for every manifest entry
        var acquiredLocks = new List<(string RelativePath, FileStream Stream)>();
        var verifiedCount = 0;
        var isLaa = false;

        try
        {
            foreach (var entry in manifest.Entries)
            {
                ct.ThrowIfCancellationRequested();

                string fullPath;
                try
                {
                    fullPath = Path.GetFullPath(Path.Combine(fullGameDir, entry.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
                    ManifestBuilder.NormalizeAndValidateRelativePath(fullGameDir, fullPath);
                    ManifestBuilder.EnsureNoEscapingSymlink(fullGameDir, fullPath);
                }
                catch (Exception ex)
                {
                    violations.Add(new IntegrityViolation(ViolationKind.MissingTrackedFile, entry.RelativePath, ex.Message));
                    continue;
                }

                if (!File.Exists(fullPath))
                {
                    violations.Add(new IntegrityViolation(
                        ViolationKind.MissingTrackedFile,
                        entry.RelativePath,
                        $"Tracked file '{entry.RelativePath}' is missing."));
                    continue;
                }

                FileStream? stream = null;
                var retained = false;
                try
                {
                    stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);

                    if (stream.Length != entry.SizeBytes)
                    {
                        violations.Add(new IntegrityViolation(
                            ViolationKind.HashMismatch,
                            entry.RelativePath,
                            $"Size mismatch for '{entry.RelativePath}': expected {entry.SizeBytes}, actual {stream.Length}."));
                        continue;
                    }

                    var actualHash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
                    byte[] expectedHash;
                    try
                    {
                        expectedHash = Convert.FromHexString(entry.Sha256);
                    }
                    catch (FormatException)
                    {
                        violations.Add(new IntegrityViolation(
                            ViolationKind.HashMismatch,
                            entry.RelativePath,
                            $"Manifest entry '{entry.RelativePath}' contains an invalid SHA-256 hex digest."));
                        continue;
                    }

                    if (actualHash.Length != expectedHash.Length
                        || !CryptographicOperations.FixedTimeEquals(actualHash, expectedHash))
                    {
                        violations.Add(new IntegrityViolation(
                            ViolationKind.HashMismatch,
                            entry.RelativePath,
                            $"SHA-256 mismatch for '{entry.RelativePath}'."));
                        continue;
                    }

                    // Zero-TOCTOU PE inspection and vault hash comparison on the already-locked rFactor.exe stream
                    if (string.Equals(entry.RelativePath, "rFactor.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        if (expectedVaultExeHash is not null
                            && (actualHash.Length != expectedVaultExeHash.Length
                                || !CryptographicOperations.FixedTimeEquals(actualHash, expectedVaultExeHash)))
                        {
                            violations.Add(new IntegrityViolation(
                                ViolationKind.VaultMismatch,
                                "rFactor.exe",
                                "'rFactor.exe' does not match protected vault baseline."));
                        }

                        var peInfo = await PeHeaderInspector.InspectStreamAsync(stream, actualHash, ct).ConfigureAwait(false);
                        isLaa = peInfo.IsLargeAddressAware;
                        if (!peInfo.IsValidPe || (manifest.Policy.RequireX86 && !peInfo.Is32BitX86))
                        {
                            violations.Add(new IntegrityViolation(
                                ViolationKind.PeValidationFailed,
                                "rFactor.exe",
                                "rFactor.exe failed PE x86 validation."));
                        }
                        else if (!manifest.Policy.AllowLargeAddressAware && peInfo.IsLargeAddressAware)
                        {
                            violations.Add(new IntegrityViolation(
                                ViolationKind.PeValidationFailed,
                                "rFactor.exe",
                                "rFactor.exe has LargeAddressAware set, which is disallowed by manifest policy."));
                        }
                    }

                    verifiedCount++;

                    if (acquireLocks && entry.LockDuringSession)
                    {
                        acquiredLocks.Add((entry.RelativePath, stream));
                        retained = true;
                    }
                }
                catch (IOException ex)
                {
                    violations.Add(new IntegrityViolation(
                        ViolationKind.FileLockFailed,
                        entry.RelativePath,
                        $"Failed to lock '{entry.RelativePath}': {ex.Message}"));
                }
                catch (UnauthorizedAccessException ex)
                {
                    violations.Add(new IntegrityViolation(
                        ViolationKind.FileLockFailed,
                        entry.RelativePath,
                        $"Access denied locking '{entry.RelativePath}': {ex.Message}"));
                }
                finally
                {
                    if (!retained)
                    {
                        stream?.Dispose();
                    }
                }
            }

            if (violations.Count > 0)
            {
                DisposeAcquiredLocks(acquiredLocks);
                return MismatchResult(verification.ManifestSha256, isLaa, verifiedCount, violations, manifestRelativePaths);
            }

            IntegritySessionLease? lease = acquireLocks ? new IntegritySessionLease(acquiredLocks) : null;
            var state = acquireLocks ? VerificationBadgeState.Locked : VerificationBadgeState.Verified;

            return new IntegrityGateResult(
                BadgeState: state,
                Passed: true,
                ManifestSha256: verification.ManifestSha256,
                PeLargeAddressAware: isLaa,
                VerifiedFileCount: verifiedCount,
                Violations: violations,
                Lease: lease,
                ManifestRelativePaths: manifestRelativePaths);
        }
        catch
        {
            DisposeAcquiredLocks(acquiredLocks);
            throw;
        }
    }

    private static void CheckRootDirectory(
        string fullGameDir,
        Dictionary<string, ManifestFileEntry> manifestEntries,
        List<IntegrityViolation> violations)
    {
        foreach (var file in Directory.EnumerateFiles(fullGameDir, "*", SearchOption.TopDirectoryOnly))
        {
            var ext = Path.GetExtension(file);
            if (!Array.Exists(ManifestBuilder.RootBinaryExtensions, e => string.Equals(e, ext, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var relPath = Path.GetFileName(file);
            try
            {
                ManifestBuilder.EnsureNoEscapingSymlink(fullGameDir, file);
            }
            catch (Exception ex)
            {
                violations.Add(new IntegrityViolation(
                    ViolationKind.UnauthorizedRootDll,
                    relPath,
                    ex.Message));
                continue;
            }

            if (!manifestEntries.ContainsKey(relPath))
            {
                violations.Add(new IntegrityViolation(
                    ViolationKind.UnauthorizedRootDll,
                    relPath,
                    $"Unauthorized root binary '{relPath}' is not in the signed manifest."));
            }
        }
    }

    private static void CheckPluginDirectory(
        string fullGameDir,
        string pluginDir,
        LeagueManifest manifest,
        Dictionary<string, ManifestFileEntry> manifestEntries,
        List<IntegrityViolation> violations)
    {
        if (!Directory.Exists(pluginDir))
        {
            return;
        }

        try
        {
            ManifestBuilder.EnsureDirectoryNoEscapingSymlink(fullGameDir, pluginDir);
        }
        catch (Exception ex)
        {
            var relDir = Path.GetRelativePath(fullGameDir, pluginDir).Replace('\\', '/');
            violations.Add(new IntegrityViolation(
                ViolationKind.UnauthorizedPluginFile,
                relDir,
                ex.Message));
            return;
        }

        foreach (var subDir in Directory.EnumerateDirectories(pluginDir, "*", SearchOption.AllDirectories))
        {
            try
            {
                ManifestBuilder.EnsureDirectoryNoEscapingSymlink(fullGameDir, subDir);
            }
            catch (Exception ex)
            {
                var relDir = Path.GetRelativePath(fullGameDir, subDir).Replace('\\', '/');
                violations.Add(new IntegrityViolation(
                    ViolationKind.UnauthorizedPluginFile,
                    relDir,
                    ex.Message));
            }
        }

        var logPrefixes = manifest.Policy.IgnoredPluginLogPrefixes ?? ManifestBuilder.DefaultIgnoredPluginLogPrefixes;
        var allowedLogExts = manifest.Policy.AllowedPluginLogExtensions ?? ManifestBuilder.DefaultAllowedPluginLogExtensions;
        var ignoredRuntimeFiles = manifest.Policy.IgnoredPluginRuntimeFiles ?? ManifestBuilder.DefaultIgnoredPluginRuntimeFiles;

        foreach (var file in Directory.EnumerateFiles(pluginDir, "*", SearchOption.AllDirectories))
        {
            var relPath = ManifestBuilder.NormalizeAndValidateRelativePath(fullGameDir, file);
            try
            {
                ManifestBuilder.EnsureNoEscapingSymlink(fullGameDir, file);
            }
            catch (Exception ex)
            {
                violations.Add(new IntegrityViolation(
                    ViolationKind.UnauthorizedPluginFile,
                    relPath,
                    ex.Message));
                continue;
            }

            if (manifestEntries.ContainsKey(relPath))
            {
                continue;
            }

            if (ManifestBuilder.IsIgnoredPluginLog(relPath, logPrefixes, allowedLogExts) ||
                ManifestBuilder.IsIgnoredPluginRuntimeFile(relPath, ignoredRuntimeFiles))
            {
                continue;
            }

            violations.Add(new IntegrityViolation(
                ViolationKind.UnauthorizedPluginFile,
                relPath,
                $"Unauthorized plugin file '{relPath}' is not permitted."));
        }
    }

    private static IntegrityGateResult MismatchResult(
        string? manifestSha256,
        bool isLaa,
        int verifiedCount,
        IReadOnlyList<IntegrityViolation> violations,
        IReadOnlyList<string>? manifestRelativePaths = null) => new(
        BadgeState: VerificationBadgeState.Mismatch,
        Passed: false,
        ManifestSha256: manifestSha256,
        PeLargeAddressAware: isLaa,
        VerifiedFileCount: verifiedCount,
        Violations: violations,
        Lease: null,
        ManifestRelativePaths: manifestRelativePaths);

    private static void DisposeAcquiredLocks(List<(string RelativePath, FileStream Stream)> acquiredLocks)
    {
        foreach (var (_, stream) in acquiredLocks)
        {
            try
            {
                stream.Dispose();
            }
            catch
            {
                // Ignore disposal errors during rollback.
            }
        }
        acquiredLocks.Clear();
    }
}
