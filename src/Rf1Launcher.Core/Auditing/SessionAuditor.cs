using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Rf1Launcher.Core.Auditing;

/// <summary>
/// SHA-256 digest record for a replay (.Vcr) file created or modified during a game session.
/// </summary>
public sealed record ReplayAuditEntry(
    string RelativePath,
    long SizeBytes,
    string Sha256);

/// <summary>
/// Post-session stewarding audit record written to AuditLogs/session_&lt;timestamp&gt;_&lt;id&gt;.json.
/// </summary>
public sealed record SessionAuditRecord(
    string SessionId,
    string DriverProfile,
    DateTimeOffset StartedUtc,
    DateTimeOffset EndedUtc,
    string Mode,
    string? ManifestSha256,
    bool IntegrityGatePassed,
    bool Wow64MonitorClean,
    IReadOnlyList<string> Violations,
    IReadOnlyList<ReplayAuditEntry> Replays,
    string? CommandLineRedacted = null);

/// <summary>
/// Captures pre-session replay state, redacts join passwords from logs, and writes post-session
/// SHA-256 replay audit records without locking or modifying UserData/&lt;Player&gt;/.
/// </summary>
public sealed partial class SessionAuditor
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    [GeneratedRegex(@"(\+password\s+)(?:""(?:\\.|[^""\\])*""|\S+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PasswordArgRegex();

    /// <summary>
    /// Redacts +password arguments from a command line or log string.
    /// </summary>
    public static string RedactArguments(string? commandLine)
    {
        if (string.IsNullOrEmpty(commandLine))
        {
            return string.Empty;
        }

        return PasswordArgRegex().Replace(commandLine, "$1\"<redacted>\"");
    }

    /// <summary>
    /// Snapshots existing ReplayFridge/Replays/*.Vcr files (size and last write time UTC) before launch.
    /// </summary>
    public IReadOnlyDictionary<string, (long Length, DateTime LastWriteUtc)> SnapshotReplays(string gameDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);

        var fullGameDir = Path.GetFullPath(gameDir);
        var replaysDir = Path.Combine(fullGameDir, "ReplayFridge", "Replays");
        var snapshot = new Dictionary<string, (long Length, DateTime LastWriteUtc)>(StringComparer.OrdinalIgnoreCase);

        if (!Directory.Exists(replaysDir))
        {
            return snapshot;
        }

        foreach (var file in Directory.EnumerateFiles(replaysDir, "*.Vcr", SearchOption.AllDirectories))
        {
            var info = new FileInfo(file);
            var rel = Path.GetRelativePath(fullGameDir, info.FullName).Replace('\\', '/');
            snapshot[rel] = (info.Length, info.LastWriteTimeUtc);
        }

        return snapshot;
    }

    /// <summary>
    /// Computes SHA-256 digests for all .Vcr replays created or modified since <paramref name="preSessionSnapshot"/>
    /// and writes the structured JSON audit log to <paramref name="auditDir"/>.
    /// </summary>
    public async Task<(string AuditFilePath, SessionAuditRecord Record)> FinalizeAndWriteAuditAsync(
        string gameDir,
        string auditDir,
        string sessionId,
        string driverProfile,
        DateTimeOffset startedUtc,
        DateTimeOffset endedUtc,
        string mode,
        string? manifestSha256,
        bool integrityGatePassed,
        bool wow64MonitorClean,
        IReadOnlyList<string> violations,
        IReadOnlyDictionary<string, (long Length, DateTime LastWriteUtc)> preSessionSnapshot,
        string? rawCommandLine = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(auditDir);

        var fullGameDir = Path.GetFullPath(gameDir);
        var replaysDir = Path.Combine(fullGameDir, "ReplayFridge", "Replays");
        var replayEntries = new List<ReplayAuditEntry>();

        if (Directory.Exists(replaysDir))
        {
            foreach (var file in Directory.EnumerateFiles(replaysDir, "*.Vcr", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                var info = new FileInfo(file);
                var rel = Path.GetRelativePath(fullGameDir, info.FullName).Replace('\\', '/');

                var isNewOrModified = !preSessionSnapshot.TryGetValue(rel, out var prev)
                    || prev.Length != info.Length
                    || prev.LastWriteUtc != info.LastWriteTimeUtc;

                if (!isNewOrModified)
                {
                    continue;
                }

                await using var stream = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var hash = await SHA256.HashDataAsync(stream, ct);
                replayEntries.Add(new ReplayAuditEntry(
                    rel,
                    info.Length,
                    Convert.ToHexString(hash).ToLowerInvariant()));
            }
        }

        var record = new SessionAuditRecord(
            SessionId: sessionId,
            DriverProfile: driverProfile,
            StartedUtc: startedUtc,
            EndedUtc: endedUtc,
            Mode: mode,
            ManifestSha256: manifestSha256,
            IntegrityGatePassed: integrityGatePassed,
            Wow64MonitorClean: wow64MonitorClean,
            Violations: violations,
            Replays: replayEntries,
            CommandLineRedacted: string.IsNullOrEmpty(rawCommandLine) ? null : RedactArguments(rawCommandLine));

        var fullAuditDir = Path.GetFullPath(auditDir);
        Directory.CreateDirectory(fullAuditDir);

        var safeTimestamp = startedUtc.UtcDateTime.ToString("yyyyMMdd_HHmmss");
        var sanitizedId = SanitizeFileNameSegment(sessionId);
        var shortId = sanitizedId.Length > 8 ? sanitizedId[..8] : sanitizedId;
        var auditFilePath = Path.Combine(fullAuditDir, $"session_{safeTimestamp}_{shortId}.json");

        var json = JsonSerializer.Serialize(record, JsonOptions);
        await File.WriteAllTextAsync(auditFilePath, json, new UTF8Encoding(false), ct);

        return (auditFilePath, record);
    }

    private static string SanitizeFileNameSegment(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "session";
        }

        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (char.IsLetterOrDigit(ch) || ch is '-' or '_')
            {
                sb.Append(ch);
            }
        }

        return sb.Length > 0 ? sb.ToString() : "session";
    }
}
