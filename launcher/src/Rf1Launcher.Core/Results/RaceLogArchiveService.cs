using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Rf1Launcher.Core.Results;

/// <summary>
/// Watches and archives rFactor 1 XML result logs into a persistent <c>SavedLogs</c> folder
/// with SHA-256 deduplication and an <c>index.json</c> metadata catalog.
/// </summary>
public sealed class RaceLogArchiveService : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly SemaphoreSlim _archiveLock = new(1, 1);
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly object _watcherSync = new();
    private CancellationTokenSource? _debounceCts;
    private IReadOnlyList<string> _watchedDirectories = Array.Empty<string>();
    private bool _paused;
    private bool _disposed;

    public string SavedLogsDirectory { get; }
    public string IndexFilePath => Path.Combine(SavedLogsDirectory, "index.json");
    public bool IsWatching { get; private set; }

    public event EventHandler<ArchiveScanResult>? LogsUpdated;

    public RaceLogArchiveService(string savedLogsDirectory)
    {
        if (string.IsNullOrWhiteSpace(savedLogsDirectory))
        {
            throw new ArgumentException("Saved logs directory cannot be empty.", nameof(savedLogsDirectory));
        }

        SavedLogsDirectory = Path.GetFullPath(savedLogsDirectory);
    }

    public Task<ArchiveScanResult> ScanAndArchiveAsync(string sourceDirectory, CancellationToken ct = default) =>
        ScanAndArchiveAsync([sourceDirectory], ct);

    public async Task<ArchiveScanResult> ScanAndArchiveAsync(
        IEnumerable<string> sourceDirectories,
        CancellationToken ct = default)
    {
        var dirs = sourceDirectories
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        await _archiveLock.WaitAsync(ct);
        try
        {
            Directory.CreateDirectory(SavedLogsDirectory);
            var index = await LoadIndexCoreAsync(ct);
            var existingByHash = index.Entries
                .GroupBy(e => e.Sha256, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var scanned = 0;
            var newlyArchived = 0;
            var skippedDuplicates = 0;
            var repaired = 0;
            var warnings = new List<string>();
            var indexModified = false;

            foreach (var dir in dirs)
            {
                if (!Directory.Exists(dir))
                {
                    continue;
                }

                string[] xmlFiles;
                try
                {
                    xmlFiles = Directory.GetFiles(dir, "*.xml", SearchOption.TopDirectoryOnly);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    warnings.Add($"Could not enumerate '{dir}': {ex.Message}");
                    continue;
                }

                foreach (var sourcePath in xmlFiles.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    ct.ThrowIfCancellationRequested();
                    scanned++;

                    byte[]? bytes;
                    try
                    {
                        bytes = await ReadFileWithRetryAsync(sourcePath, ct);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        warnings.Add($"Skipped locked/unreadable file '{Path.GetFileName(sourcePath)}': {ex.Message}");
                        continue;
                    }

                    var sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                    if (existingByHash.TryGetValue(sha256, out var existingEntry) &&
                        File.Exists(existingEntry.ArchivedPath))
                    {
                        if (!NeedsRepair(existingEntry))
                        {
                            skippedDuplicates++;
                            continue;
                        }

                        var repairContent = RaceLogParser.DecodeXmlBytes(bytes);
                        var repairedParsed = RaceLogParser.ParseContent(repairContent, sourcePath, existingEntry.ArchivedPath);
                        var repairedEntry = BuildArchiveEntry(
                            sha256,
                            repairedParsed,
                            sourcePath,
                            existingEntry.ArchivedFileName,
                            existingEntry.ArchivedPath,
                            existingEntry.ArchivedAtUtc);

                        index.Entries.RemoveAll(e => string.Equals(e.Sha256, sha256, StringComparison.OrdinalIgnoreCase));
                        index.Entries.Add(repairedEntry);
                        existingByHash[sha256] = repairedEntry;
                        repaired++;
                        indexModified = true;
                        continue;
                    }

                    var content = RaceLogParser.DecodeXmlBytes(bytes);
                    var parsed = RaceLogParser.ParseContent(content, sourcePath);

                    var archivedFileName = BuildUniqueArchivedFileName(parsed, sourcePath);
                    var archivedPath = Path.Combine(SavedLogsDirectory, archivedFileName);

                    await WriteBytesAtomicAsync(archivedPath, bytes, ct);

                    var entry = BuildArchiveEntry(
                        sha256,
                        parsed,
                        sourcePath,
                        archivedFileName,
                        archivedPath,
                        DateTimeOffset.UtcNow);

                    // Replace stale entry if hash existed with missing file on disk
                    index.Entries.RemoveAll(e => string.Equals(e.Sha256, sha256, StringComparison.OrdinalIgnoreCase));
                    index.Entries.Add(entry);
                    existingByHash[sha256] = entry;
                    newlyArchived++;
                    indexModified = true;
                }
            }

            if (indexModified)
            {
                index.UpdatedAtUtc = DateTimeOffset.UtcNow;
                index.Entries = index.Entries
                    .OrderByDescending(e => e.SessionDate ?? e.ArchivedAtUtc)
                    .ThenByDescending(e => e.ArchivedAtUtc)
                    .ToList();
                await SaveIndexCoreAsync(index, ct);
            }

            return new ArchiveScanResult(scanned, newlyArchived, skippedDuplicates, warnings, repaired);
        }
        finally
        {
            _archiveLock.Release();
        }
    }

    /// <summary>
    /// Re-parses any broken or incomplete entries in <c>index.json</c> (e.g. legacy DTD-rejected
    /// entries with <c>IsValid == false</c>, empty track, 0 drivers, or missing session date)
    /// and indexes any orphaned <c>.xml</c> files already present in <see cref="SavedLogsDirectory"/>.
    /// </summary>
    public async Task<int> RepairAndReindexExistingAsync(CancellationToken ct = default)
    {
        await _archiveLock.WaitAsync(ct);
        try
        {
            Directory.CreateDirectory(SavedLogsDirectory);
            var index = await LoadIndexCoreAsync(ct);
            var updatedCount = 0;
            var indexModified = false;

            for (var i = 0; i < index.Entries.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var entry = index.Entries[i];
                if (!NeedsRepair(entry) || !File.Exists(entry.ArchivedPath))
                {
                    continue;
                }

                try
                {
                    var bytes = await ReadFileWithRetryAsync(entry.ArchivedPath, ct);
                    var content = RaceLogParser.DecodeXmlBytes(bytes);
                    var parsed = RaceLogParser.ParseContent(content, entry.SourcePath, entry.ArchivedPath);

                    var updated = BuildArchiveEntry(
                        entry.Sha256,
                        parsed,
                        string.IsNullOrWhiteSpace(entry.SourcePath) ? entry.ArchivedPath : entry.SourcePath,
                        entry.ArchivedFileName,
                        entry.ArchivedPath,
                        entry.ArchivedAtUtc,
                        entry.OriginalFileName);

                    if (updated != entry)
                    {
                        index.Entries[i] = updated;
                        updatedCount++;
                        indexModified = true;
                    }
                }
                catch
                {
                    // Skip unreadable archived file; keep existing entry.
                }
            }

            // Also index any orphaned .xml files in SavedLogsDirectory not yet tracked in index.json
            var knownPaths = index.Entries
                .Select(e => e.ArchivedPath)
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var knownHashes = index.Entries
                .Select(e => e.Sha256)
                .Where(h => !string.IsNullOrWhiteSpace(h))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var xmlPath in Directory.GetFiles(SavedLogsDirectory, "*.xml", SearchOption.TopDirectoryOnly))
            {
                ct.ThrowIfCancellationRequested();
                if (knownPaths.Contains(xmlPath))
                {
                    continue;
                }

                try
                {
                    var bytes = await ReadFileWithRetryAsync(xmlPath, ct);
                    var sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                    if (knownHashes.Contains(sha256))
                    {
                        continue;
                    }

                    var content = RaceLogParser.DecodeXmlBytes(bytes);
                    var parsed = RaceLogParser.ParseContent(content, xmlPath, xmlPath);
                    var fileName = Path.GetFileName(xmlPath);
                    var entry = BuildArchiveEntry(
                        sha256,
                        parsed,
                        xmlPath,
                        fileName,
                        xmlPath,
                        File.GetCreationTimeUtc(xmlPath));

                    index.Entries.Add(entry);
                    knownPaths.Add(xmlPath);
                    knownHashes.Add(sha256);
                    updatedCount++;
                    indexModified = true;
                }
                catch
                {
                    // Ignore unreadable orphaned XML
                }
            }

            if (indexModified)
            {
                index.UpdatedAtUtc = DateTimeOffset.UtcNow;
                index.Entries = index.Entries
                    .OrderByDescending(e => e.SessionDate ?? e.ArchivedAtUtc)
                    .ThenByDescending(e => e.ArchivedAtUtc)
                    .ToList();
                await SaveIndexCoreAsync(index, ct);
            }

            return updatedCount;
        }
        finally
        {
            _archiveLock.Release();
        }
    }

    /// <summary>
    /// Imports a single external <c>.xml</c> file into <see cref="SavedLogsDirectory"/> (deduplicated by SHA-256).
    /// </summary>
    public async Task<RaceLogArchiveEntry?> ImportFileAsync(string xmlFilePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(xmlFilePath) || !File.Exists(xmlFilePath))
        {
            return null;
        }

        var fullSource = Path.GetFullPath(xmlFilePath);
        await _archiveLock.WaitAsync(ct);
        try
        {
            Directory.CreateDirectory(SavedLogsDirectory);
            var index = await LoadIndexCoreAsync(ct);
            var bytes = await ReadFileWithRetryAsync(fullSource, ct);
            var sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

            var existing = index.Entries.FirstOrDefault(e =>
                string.Equals(e.Sha256, sha256, StringComparison.OrdinalIgnoreCase));
            if (existing is not null && File.Exists(existing.ArchivedPath) && !NeedsRepair(existing))
            {
                return existing;
            }

            var content = RaceLogParser.DecodeXmlBytes(bytes);
            var parsed = RaceLogParser.ParseContent(content, fullSource);

            var archivedFileName = existing is not null && File.Exists(existing.ArchivedPath)
                ? existing.ArchivedFileName
                : BuildUniqueArchivedFileName(parsed, fullSource);
            var archivedPath = existing is not null && File.Exists(existing.ArchivedPath)
                ? existing.ArchivedPath
                : Path.Combine(SavedLogsDirectory, archivedFileName);

            if (!File.Exists(archivedPath))
            {
                await WriteBytesAtomicAsync(archivedPath, bytes, ct);
            }

            var entry = BuildArchiveEntry(
                sha256,
                parsed,
                fullSource,
                archivedFileName,
                archivedPath,
                existing?.ArchivedAtUtc ?? DateTimeOffset.UtcNow);

            index.Entries.RemoveAll(e => string.Equals(e.Sha256, sha256, StringComparison.OrdinalIgnoreCase));
            index.Entries.Add(entry);
            index.UpdatedAtUtc = DateTimeOffset.UtcNow;
            index.Entries = index.Entries
                .OrderByDescending(e => e.SessionDate ?? e.ArchivedAtUtc)
                .ThenByDescending(e => e.ArchivedAtUtc)
                .ToList();
            await SaveIndexCoreAsync(index, ct);

            return entry;
        }
        finally
        {
            _archiveLock.Release();
        }
    }

    internal static bool NeedsRepair(RaceLogArchiveEntry entry) =>
        !entry.IsValid
        || string.IsNullOrWhiteSpace(entry.TrackVenue)
        || entry.DriverCount == 0
        || entry.SessionDate is null;

    private static RaceLogArchiveEntry BuildArchiveEntry(
        string sha256,
        RaceLogMetadata parsed,
        string sourcePath,
        string archivedFileName,
        string archivedPath,
        DateTimeOffset archivedAtUtc,
        string? originalFileNameOverride = null) =>
        new(
            Id: sha256[..12],
            SessionDate: parsed.SessionDate,
            TrackVenue: parsed.TrackVenue,
            TrackCourse: parsed.TrackCourse,
            TrackEvent: parsed.TrackEvent,
            SessionType: parsed.SessionType,
            DriverCount: parsed.DriverCount,
            OriginalFileName: string.IsNullOrWhiteSpace(originalFileNameOverride)
                ? Path.GetFileName(sourcePath)
                : originalFileNameOverride,
            ArchivedFileName: archivedFileName,
            ArchivedPath: archivedPath,
            SourcePath: sourcePath,
            Sha256: sha256,
            ArchivedAtUtc: archivedAtUtc,
            IsValid: parsed.IsValid,
            ParseWarning: parsed.ParseWarning);

    public async Task<IReadOnlyList<RaceLogArchiveEntry>> GetArchivedLogsAsync(CancellationToken ct = default)
    {
        await _archiveLock.WaitAsync(ct);
        try
        {
            var index = await LoadIndexCoreAsync(ct);
            return index.Entries
                .OrderByDescending(e => e.SessionDate ?? e.ArchivedAtUtc)
                .ThenByDescending(e => e.ArchivedAtUtc)
                .ToList();
        }
        finally
        {
            _archiveLock.Release();
        }
    }

    public void StartWatching(IEnumerable<string> sourceDirectories)
    {
        if (_disposed)
        {
            return;
        }

        StopWatching();

        var dirs = sourceDirectories
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        lock (_watcherSync)
        {
            _watchedDirectories = dirs;
            foreach (var dir in dirs)
            {
                if (!Directory.Exists(dir))
                {
                    continue;
                }

                try
                {
                    var watcher = new FileSystemWatcher(dir, "*.xml")
                    {
                        IncludeSubdirectories = false,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                        EnableRaisingEvents = !_paused
                    };
                    watcher.Created += OnWatcherEvent;
                    watcher.Changed += OnWatcherEvent;
                    watcher.Renamed += OnWatcherEvent;
                    _watchers.Add(watcher);
                }
                catch
                {
                    // Ignore inaccessible directories; manual scan still works.
                }
            }

            IsWatching = _watchers.Count > 0;
        }
    }

    public void StopWatching()
    {
        lock (_watcherSync)
        {
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = null;

            foreach (var watcher in _watchers)
            {
                watcher.EnableRaisingEvents = false;
                watcher.Created -= OnWatcherEvent;
                watcher.Changed -= OnWatcherEvent;
                watcher.Renamed -= OnWatcherEvent;
                watcher.Dispose();
            }

            _watchers.Clear();
            IsWatching = false;
        }
    }

    public void SetPaused(bool paused)
    {
        lock (_watcherSync)
        {
            if (_disposed || _paused == paused)
            {
                return;
            }

            _paused = paused;
            if (paused)
            {
                _debounceCts?.Cancel();
                _debounceCts?.Dispose();
                _debounceCts = null;
            }

            foreach (var watcher in _watchers)
            {
                try
                {
                    watcher.EnableRaisingEvents = !paused;
                }
                catch
                {
                    // Non-fatal
                }
            }
        }
    }

    private void OnWatcherEvent(object sender, FileSystemEventArgs e)
    {
        CancellationTokenSource cts;
        lock (_watcherSync)
        {
            if (_disposed || _paused)
            {
                return;
            }

            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = new CancellationTokenSource();
            cts = _debounceCts;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(500, cts.Token);
                var result = await ScanAndArchiveAsync(_watchedDirectories, cts.Token);
                if (result.NewlyArchived > 0 || result.Repaired > 0)
                {
                    LogsUpdated?.Invoke(this, result);
                }
            }
            catch (OperationCanceledException)
            {
                // Debounced
            }
            catch
            {
                // Never crash background watcher
            }
        });
    }

    private async Task<RaceLogArchiveIndex> LoadIndexCoreAsync(CancellationToken ct)
    {
        if (!File.Exists(IndexFilePath))
        {
            return new RaceLogArchiveIndex();
        }

        try
        {
            var json = await File.ReadAllTextAsync(IndexFilePath, ct);
            return JsonSerializer.Deserialize<RaceLogArchiveIndex>(json, JsonOptions) ?? new RaceLogArchiveIndex();
        }
        catch
        {
            return new RaceLogArchiveIndex();
        }
    }

    private async Task SaveIndexCoreAsync(RaceLogArchiveIndex index, CancellationToken ct)
    {
        Directory.CreateDirectory(SavedLogsDirectory);
        var json = JsonSerializer.Serialize(index, JsonOptions);
        var tempPath = $"{IndexFilePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(tempPath, json, new UTF8Encoding(false), ct);
            File.Move(tempPath, IndexFilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { }
            }
        }
    }

    private static async Task<byte[]> ReadFileWithRetryAsync(string path, CancellationToken ct)
    {
        const int maxAttempts = 5;
        for (var attempt = 1; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await using var stream = new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite);
                using var ms = new MemoryStream();
                await stream.CopyToAsync(ms, ct);
                return ms.ToArray();
            }
            catch (IOException) when (attempt < maxAttempts)
            {
                await Task.Delay(150 * attempt, ct);
            }
        }
    }

    private static async Task WriteBytesAtomicAsync(string destinationPath, byte[] bytes, CancellationToken ct)
    {
        var tempPath = $"{destinationPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllBytesAsync(tempPath, bytes, ct);
            File.Move(tempPath, destinationPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { }
            }
        }
    }

    private string BuildUniqueArchivedFileName(RaceLogMetadata parsed, string sourcePath)
    {
        var datePrefix = (parsed.SessionDate ?? DateTimeOffset.UtcNow).ToString("yyyy-MM-dd");
        var sessionPart = BuildSessionLabel(parsed, sourcePath);
        var baseName = $"{datePrefix}_{sessionPart}";

        var candidate = $"{baseName}.xml";
        var counter = 2;
        while (File.Exists(Path.Combine(SavedLogsDirectory, candidate)))
        {
            candidate = $"{baseName}_{counter}.xml";
            counter++;
        }

        return candidate;
    }

    private static string BuildSessionLabel(RaceLogMetadata parsed, string sourcePath)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(parsed.TrackVenue))
        {
            parts.Add(parsed.TrackVenue);
        }
        else if (!string.IsNullOrWhiteSpace(parsed.TrackCourse))
        {
            parts.Add(parsed.TrackCourse);
        }

        if (!string.IsNullOrWhiteSpace(parsed.SessionType) &&
            !string.Equals(parsed.SessionType, "Unknown", StringComparison.OrdinalIgnoreCase))
        {
            parts.Add(parsed.SessionType);
        }

        var raw = parts.Count > 0
            ? string.Join("_", parts)
            : Path.GetFileNameWithoutExtension(sourcePath);

        return SanitizeFileNameSegment(raw);
    }

    private static string SanitizeFileNameSegment(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "Session";
        }

        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(raw.Length);
        var lastUnderscore = false;

        foreach (var ch in raw.Trim())
        {
            if (invalid.Contains(ch) || char.IsWhiteSpace(ch))
            {
                if (!lastUnderscore)
                {
                    sb.Append('_');
                    lastUnderscore = true;
                }
            }
            else
            {
                sb.Append(ch);
                lastUnderscore = false;
            }
        }

        var result = sb.ToString().Trim('_');
        if (result.Length > 64)
        {
            result = result[..64].TrimEnd('_');
        }

        return string.IsNullOrWhiteSpace(result) ? "Session" : result;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopWatching();
        _archiveLock.Dispose();
    }
}
