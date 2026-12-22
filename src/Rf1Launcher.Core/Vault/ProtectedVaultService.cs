using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Rf1Launcher.Core.Pe;

namespace Rf1Launcher.Core.Vault;

/// <summary>
/// Metadata for a single baseline executable stored in the protected vault.
/// </summary>
public sealed record VaultBinaryRecord(
    string FileName,
    string Sha256,
    long FileSize,
    PeInspectionResult PeInfo);

/// <summary>
/// Metadata persisted in vault-metadata.json describing the baseline game executables.
/// </summary>
public sealed record VaultMetadata(
    DateTimeOffset CreatedUtc,
    string SourceGameDir,
    IReadOnlyList<VaultBinaryRecord> Binaries);

/// <summary>
/// Result of inspecting the protected vault directory and its baseline executables.
/// </summary>
public sealed record VaultInspectionResult(
    bool Exists,
    bool IsValid,
    VaultMetadata? Metadata,
    IReadOnlyList<string> Issues);

/// <summary>
/// Result of comparing an active game executable against its vault baseline.
/// </summary>
public sealed record VaultMatchResult(
    bool IsMatch,
    string? Reason,
    string? ExpectedSha256,
    string? ActualSha256);

/// <summary>
/// Manages baseline reference copies of rFactor.exe and rFactor Dedicated.exe in a protected vault directory.
/// </summary>
public sealed class ProtectedVaultService
{
    public const string BaselineSubdirectory = "baseline";
    public const string MetadataFileName = "vault-metadata.json";

    private static readonly string[] BaselineExecutables = ["rFactor.exe", "rFactor Dedicated.exe"];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    /// <summary>
    /// Copies baseline executables from <paramref name="gameDir"/> into <paramref name="vaultDir"/>/baseline
    /// and writes vault-metadata.json.
    /// </summary>
    public async Task<VaultMetadata> InitializeBaselineAsync(
        string gameDir,
        string vaultDir,
        bool overwrite = false,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(vaultDir);

        var fullGameDir = Path.GetFullPath(gameDir);
        var fullVaultDir = Path.GetFullPath(vaultDir);
        var baselineDir = Path.Combine(fullVaultDir, BaselineSubdirectory);
        var metadataPath = Path.Combine(fullVaultDir, MetadataFileName);

        if (File.Exists(metadataPath) && !overwrite)
        {
            throw new InvalidOperationException($"Vault already initialized at '{fullVaultDir}'. Pass overwrite=true to replace.");
        }

        var validatedBinaries = new List<(string ExeName, byte[] Bytes, PeInspectionResult PeInfo)>();
        foreach (var exeName in BaselineExecutables)
        {
            var srcPath = ResolveContainedFilePath(fullGameDir, exeName);
            if (!File.Exists(srcPath))
            {
                if (string.Equals(exeName, "rFactor.exe", StringComparison.OrdinalIgnoreCase))
                {
                    throw new FileNotFoundException($"Required baseline executable '{exeName}' not found in '{fullGameDir}'.", srcPath);
                }
                continue;
            }

            // Read & validate PE x86 BEFORE copying anything into the vault
            byte[] fileBytes;
            PeInspectionResult peInfo;
            await using (var srcStream = new FileStream(srcPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                peInfo = await PeHeaderInspector.InspectStreamAsync(srcStream, precomputedSha256: null, ct);
                if (!peInfo.IsValidPe || !peInfo.Is32BitX86)
                {
                    throw new InvalidDataException($"Baseline executable '{exeName}' failed PE x86 validation.");
                }

                srcStream.Position = 0;
                fileBytes = new byte[srcStream.Length];
                await srcStream.ReadExactlyAsync(fileBytes, ct);
            }

            validatedBinaries.Add((exeName, fileBytes, peInfo));
        }

        Directory.CreateDirectory(baselineDir);

        var records = new List<VaultBinaryRecord>();
        foreach (var (exeName, fileBytes, peInfo) in validatedBinaries)
        {
            var dstPath = ResolveContainedFilePath(baselineDir, exeName);
            await File.WriteAllBytesAsync(dstPath, fileBytes, ct);
            records.Add(new VaultBinaryRecord(exeName, peInfo.Sha256, peInfo.FileSize, peInfo));
        }

        var metadata = new VaultMetadata(DateTimeOffset.UtcNow, fullGameDir, records);
        var json = JsonSerializer.Serialize(metadata, JsonOptions);
        await File.WriteAllTextAsync(metadataPath, json, new UTF8Encoding(false), ct);

        return metadata;
    }

    /// <summary>
    /// Inspects the vault directory, validating metadata and verifying each baseline file's SHA-256.
    /// </summary>
    public async Task<VaultInspectionResult> InspectVaultAsync(string vaultDir, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vaultDir);

        var fullVaultDir = Path.GetFullPath(vaultDir);
        var baselineDir = Path.Combine(fullVaultDir, BaselineSubdirectory);
        var metadataPath = Path.Combine(fullVaultDir, MetadataFileName);

        if (!Directory.Exists(fullVaultDir) || !File.Exists(metadataPath))
        {
            return new VaultInspectionResult(false, false, null, ["Vault metadata file is missing."]);
        }

        VaultMetadata? metadata;
        try
        {
            var json = await File.ReadAllTextAsync(metadataPath, ct).ConfigureAwait(false);
            metadata = JsonSerializer.Deserialize<VaultMetadata>(json, JsonOptions);
        }
        catch (Exception ex)
        {
            return new VaultInspectionResult(true, false, null, [$"Failed to read vault metadata: {ex.Message}"]);
        }

        if (metadata is null || metadata.Binaries is null || metadata.Binaries.Count == 0)
        {
            return new VaultInspectionResult(true, false, metadata, ["Vault metadata contains no baseline binaries."]);
        }

        var issues = new List<string>();
        foreach (var entry in metadata.Binaries)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.FileName))
            {
                issues.Add("Vault metadata contains an entry with a missing FileName.");
                continue;
            }

            if (!TryResolveContainedFilePath(baselineDir, entry.FileName, out var baselinePath, out var pathError))
            {
                issues.Add($"Invalid vault binary file name '{entry.FileName}': {pathError}");
                continue;
            }

            if (!IsValidSha256Hex(entry.Sha256))
            {
                issues.Add($"Vault binary '{entry.FileName}' has an invalid SHA-256 hex digest.");
                continue;
            }

            if (!File.Exists(baselinePath))
            {
                issues.Add($"Missing baseline binary '{entry.FileName}' in vault.");
                continue;
            }

            try
            {
                var actual = await PeHeaderInspector.InspectFileAsync(baselinePath, ct).ConfigureAwait(false);
                if (!string.Equals(actual.Sha256, entry.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    issues.Add($"Vault binary '{entry.FileName}' SHA-256 mismatch (expected {entry.Sha256}, actual {actual.Sha256}).");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                issues.Add($"Failed to inspect vault binary '{entry.FileName}': {ex.Message}");
            }
        }

        return new VaultInspectionResult(true, issues.Count == 0, metadata, issues);
    }

    /// <summary>
    /// Verifies that the specified executable in <paramref name="gameDir"/> matches the vault baseline.
    /// </summary>
    public async Task<VaultMatchResult> VerifyGameBinaryAgainstVaultAsync(
        string gameDir,
        string vaultDir,
        string fileName = "rFactor.exe",
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(vaultDir);
        ValidateSafeFileName(fileName, nameof(fileName));

        var inspection = await InspectVaultAsync(vaultDir, ct);
        if (!inspection.IsValid || inspection.Metadata is null)
        {
            return new VaultMatchResult(false, string.Join("; ", inspection.Issues), null, null);
        }

        var record = inspection.Metadata.Binaries.FirstOrDefault(b =>
            b is not null && string.Equals(b.FileName, fileName, StringComparison.OrdinalIgnoreCase));
        if (record is null)
        {
            return new VaultMatchResult(false, $"Binary '{fileName}' is not tracked in vault metadata.", null, null);
        }

        if (!TryResolveContainedFilePath(Path.GetFullPath(gameDir), fileName, out var targetPath, out var pathError))
        {
            return new VaultMatchResult(false, $"Invalid binary file name '{fileName}': {pathError}", record.Sha256, null);
        }

        if (!File.Exists(targetPath))
        {
            return new VaultMatchResult(false, $"Game binary '{fileName}' not found at '{targetPath}'.", record.Sha256, null);
        }

        try
        {
            var expectedBytes = Convert.FromHexString(record.Sha256);
            await using var stream = new FileStream(targetPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var hashBytes = await SHA256.HashDataAsync(stream, ct);
            var actualSha = Convert.ToHexString(hashBytes).ToLowerInvariant();

            var isMatch = expectedBytes.Length == hashBytes.Length
                && CryptographicOperations.FixedTimeEquals(hashBytes, expectedBytes);

            return isMatch
                ? new VaultMatchResult(true, null, record.Sha256, actualSha)
                : new VaultMatchResult(false, $"'{fileName}' does not match vault baseline.", record.Sha256, actualSha);
        }
        catch (FormatException)
        {
            return new VaultMatchResult(false, $"Vault record for '{fileName}' contains an invalid SHA-256 hex digest.", record.Sha256, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new VaultMatchResult(false, $"Failed to read '{fileName}': {ex.Message}", record.Sha256, null);
        }
    }

    /// <summary>
    /// Restores the specified executable from <paramref name="vaultDir"/>/baseline back to <paramref name="gameDir"/>.
    /// </summary>
    public async Task RestoreBinaryFromVaultAsync(
        string vaultDir,
        string gameDir,
        string fileName = "rFactor.exe",
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vaultDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        ValidateSafeFileName(fileName, nameof(fileName));

        var inspection = await InspectVaultAsync(vaultDir, ct).ConfigureAwait(false);
        if (!inspection.IsValid)
        {
            throw new InvalidOperationException($"Cannot restore from invalid vault: {string.Join("; ", inspection.Issues)}");
        }

        var baselineDir = Path.Combine(Path.GetFullPath(vaultDir), BaselineSubdirectory);
        var srcPath = ResolveContainedFilePath(baselineDir, fileName);
        if (!File.Exists(srcPath))
        {
            throw new FileNotFoundException($"Baseline binary '{fileName}' not found in vault.", srcPath);
        }

        var processName = Path.GetFileNameWithoutExtension(fileName);
        if (!string.IsNullOrWhiteSpace(processName))
        {
            try
            {
                var running = Process.GetProcessesByName(processName);
                var anyRunning = running.Length > 0;
                foreach (var proc in running)
                {
                    proc.Dispose();
                }

                if (anyRunning)
                {
                    throw new InvalidOperationException(
                        $"Cannot restore '{fileName}' while '{processName}' is running. Close the game first and try again.");
                }
            }
            catch (InvalidOperationException)
            {
                throw;
            }
            catch
            {
                // Best-effort process check.
            }
        }

        var dstPath = ResolveContainedFilePath(Path.GetFullPath(gameDir), fileName);
        try
        {
            await Task.Run(() => File.Copy(srcPath, dstPath, overwrite: true), ct).ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            throw new IOException(
                $"Cannot overwrite '{fileName}' because it is currently locked by rFactor or an active integrity session. Close the game and try again. ({ex.Message})",
                ex);
        }
    }

    internal static bool IsValidSha256Hex(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length != 64)
        {
            return false;
        }

        foreach (var ch in value)
        {
            if (!Uri.IsHexDigit(ch))
            {
                return false;
            }
        }

        return true;
    }

    internal static void ValidateSafeFileName(string fileName, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName, paramName);
        if (fileName.Contains('/')
            || fileName.Contains('\\')
            || fileName.Contains("..", StringComparison.Ordinal)
            || fileName.Contains(':')
            || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || !string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal))
        {
            throw new ArgumentException($"Invalid file name '{fileName}': path separators and traversal tokens are not allowed.", paramName);
        }
    }

    private static string ResolveContainedFilePath(string baseDir, string fileName)
    {
        if (!TryResolveContainedFilePath(baseDir, fileName, out var fullPath, out var error))
        {
            throw new ArgumentException(error, nameof(fileName));
        }

        return fullPath;
    }

    private static bool TryResolveContainedFilePath(string baseDir, string fileName, out string fullPath, out string error)
    {
        fullPath = string.Empty;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(fileName)
            || fileName.Contains('/')
            || fileName.Contains('\\')
            || fileName.Contains("..", StringComparison.Ordinal)
            || fileName.Contains(':')
            || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || !string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal))
        {
            error = "File name contains disallowed path characters or traversal tokens.";
            return false;
        }

        var fullBase = Path.GetFullPath(baseDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var rootWithSep = fullBase + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(Path.Combine(fullBase, fileName));
        if (!candidate.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            error = $"Resolved path escapes directory '{fullBase}'.";
            return false;
        }

        fullPath = candidate;
        return true;
    }
}
