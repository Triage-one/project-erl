using System.Text.Json.Serialization;

namespace Rf1Launcher.Core.Results;

/// <summary>
/// Session-level settings parsed from rFactor 1 XML <c>&lt;RaceResults&gt;</c>.
/// </summary>
public sealed record RaceSessionSettings(
    string Setting = "",
    int? RaceLaps = null,
    int? RaceTimeMinutes = null,
    string FuelMult = "",
    string TireMult = "",
    string DamageMult = "",
    string Aids = "",
    string FlagRules = "",
    string TrackLength = "",
    string MostLapsCompleted = "");

/// <summary>
/// Represents a single lap entry (<c>&lt;Lap&gt;</c>) for a driver.
/// </summary>
public sealed record RaceLapRecord(
    int LapNumber,
    int? Position,
    double? ElapsedTimeSeconds,
    double? LapTimeSeconds,
    string LapTimeFormatted,
    double? Sector1Seconds,
    double? Sector2Seconds,
    double? Sector3Seconds,
    string Sector1Formatted,
    string Sector2Formatted,
    string Sector3Formatted,
    double? FuelLevel,
    double? TireWearFL,
    double? TireWearFR,
    double? TireWearRL,
    double? TireWearRR,
    string FrontCompound,
    string RearCompound,
    bool IsPitLap,
    bool IsPersonalBestLap = false,
    bool IsOverallBestLap = false,
    bool IsPersonalBestS1 = false,
    bool IsOverallBestS1 = false,
    bool IsPersonalBestS2 = false,
    bool IsOverallBestS2 = false,
    bool IsPersonalBestS3 = false,
    bool IsOverallBestS3 = false);

/// <summary>
/// Represents a driver swap entry (<c>&lt;Swap&gt;</c>) during a session.
/// </summary>
public sealed record DriverSwapRecord(
    string DriverName,
    int? Lap,
    double? ElapsedTimeSeconds,
    string TimeFormatted);

/// <summary>
/// Represents a pit stop event derived from lap telemetry.
/// </summary>
public sealed record PitStopRecord(
    int LapNumber,
    double? ElapsedTimeSeconds,
    string TimeFormatted,
    double? FuelBefore,
    double? FuelAfter,
    string FrontCompound,
    string RearCompound);

/// <summary>
/// Event category from the rFactor 1 <c>&lt;Stream&gt;</c> log.
/// </summary>
public enum StreamEventType
{
    Incident,
    Chat,
    Penalty,
    Other
}

/// <summary>
/// Represents a parsed <c>&lt;Stream&gt;</c> entry (incident, chat, or penalty).
/// </summary>
public sealed record RaceStreamEvent(
    StreamEventType EventType,
    double? ElapsedTimeSeconds,
    string TimeFormatted,
    string DriverName,
    string SecondaryDriverName,
    string Description);

/// <summary>
/// Aggregated fuel usage statistics for a driver.
/// </summary>
public sealed record DriverFuelStats(
    double? StartFuel,
    double? EndFuel,
    double? TotalFuelUsed,
    double? AverageFuelPerLap)
{
    public string StartFuelFormatted => StartFuel.HasValue ? $"{StartFuel.Value:0.0}L" : "-";
    public string EndFuelFormatted => EndFuel.HasValue ? $"{EndFuel.Value:0.0}L" : "-";
    public string AverageFuelFormatted => AverageFuelPerLap.HasValue ? $"{AverageFuelPerLap.Value:0.00}L/lap" : "-";
}

/// <summary>
/// Represents a single driver's parsed result row from an rFactor 1 XML session log.
/// </summary>
public sealed record RaceDriverResult(
    int? Position,
    string DriverName,
    string CarType,
    string TeamName,
    int Laps,
    string FinishTime,
    string BestLapTime,
    string Status,
    string FinishStatus,
    int? GridPos,
    int PitStops,
    string CarClass = "",
    string CarNumber = "",
    bool IsHuman = false,
    string ControlType = "AI",
    string FrontCompound = "",
    string RearCompound = "",
    double? FinishTimeSeconds = null,
    double? BestLapSeconds = null,
    double? ConsistencySeconds = null,
    string ConsistencyFormatted = "-",
    double? TheoreticalBestSeconds = null,
    string TheoreticalBestFormatted = "-",
    string GapToLeaderFormatted = "-",
    DriverFuelStats? FuelStats = null,
    IReadOnlyList<RaceLapRecord>? LapRecords = null,
    IReadOnlyList<DriverSwapRecord>? Swaps = null,
    IReadOnlyList<PitStopRecord>? PitStopEvents = null)
{
    /// <summary>
    /// Returns the driver's best valid lap record, preferring non-pit laps when available.
    /// </summary>
    public RaceLapRecord? GetBestLap() => SimResultsAnalyzer.GetBestLap(LapRecords);

    /// <summary>
    /// Returns the driver's theoretical best lap time (sum of best S1 + S2 + S3).
    /// </summary>
    public double? GetBestLapBySector() => SimResultsAnalyzer.GetBestLapBySector(LapRecords);
}

/// <summary>
/// Parsed metadata and driver standings for an rFactor 1 XML race/session log.
/// </summary>
public sealed record RaceLogMetadata(
    string SourcePath,
    string ArchivedPath,
    string FileName,
    DateTimeOffset? SessionDate,
    string TrackVenue,
    string TrackCourse,
    string TrackEvent,
    string SessionType,
    string ServerName,
    string GameVersion,
    int DriverCount,
    bool IsValid,
    string? ParseWarning,
    IReadOnlyList<RaceDriverResult> Drivers,
    RaceSessionSettings? SessionSettings = null,
    string SessionFinishStatus = "",
    bool PositionsRepaired = false,
    double? OverallBestLapSeconds = null,
    string OverallBestLapFormatted = "-",
    string OverallBestLapDriver = "",
    double? OverallTheoreticalBestSeconds = null,
    string OverallTheoreticalBestFormatted = "-",
    IReadOnlyList<RaceStreamEvent>? StreamEvents = null,
    IReadOnlyList<string>? VehicleClasses = null)
{
    /// <summary>
    /// Returns the overall best valid lap record across all drivers in this session.
    /// </summary>
    public RaceLapRecord? GetBestLap()
    {
        RaceLapRecord? best = null;
        foreach (var driver in Drivers)
        {
            var candidate = driver.GetBestLap();
            if (candidate?.LapTimeSeconds is > 0.1 &&
                (best is null || candidate.LapTimeSeconds < best.LapTimeSeconds))
            {
                best = candidate;
            }
        }

        return best;
    }

    /// <summary>
    /// Returns the session's theoretical best lap time (best S1 + best S2 + best S3 across all drivers).
    /// </summary>
    public double? GetBestLapBySector() =>
        SimResultsAnalyzer.GetBestLapBySector(Drivers.SelectMany(d => d.LapRecords ?? Array.Empty<RaceLapRecord>()));
}

/// <summary>
/// Persistent index entry stored in <c>SavedLogs/index.json</c>.
/// </summary>
public sealed record RaceLogArchiveEntry(
    string Id,
    DateTimeOffset? SessionDate,
    string TrackVenue,
    string TrackCourse,
    string TrackEvent,
    string SessionType,
    int DriverCount,
    string OriginalFileName,
    string ArchivedFileName,
    string ArchivedPath,
    string SourcePath,
    string Sha256,
    DateTimeOffset ArchivedAtUtc,
    bool IsValid,
    string? ParseWarning)
{
    [JsonIgnore]
    public string DisplayTrack =>
        !string.IsNullOrWhiteSpace(TrackCourse) ? TrackCourse :
        !string.IsNullOrWhiteSpace(TrackVenue) ? TrackVenue :
        !string.IsNullOrWhiteSpace(TrackEvent) ? TrackEvent :
        !string.IsNullOrWhiteSpace(OriginalFileName) ? OriginalFileName :
        ArchivedFileName;

    [JsonIgnore]
    public string DisplayDate =>
        (SessionDate ?? ArchivedAtUtc).LocalDateTime.ToString("yyyy-MM-dd HH:mm");

    [JsonIgnore]
    public string ValidBadge =>
        IsValid && DriverCount > 0 ? "OK" : (IsValid ? "EMPTY" : "ERR");
}

/// <summary>
/// Root document for <c>SavedLogs/index.json</c>.
/// </summary>
public sealed class RaceLogArchiveIndex
{
    public int SchemaVersion { get; set; } = 1;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public List<RaceLogArchiveEntry> Entries { get; set; } = new();
}

/// <summary>
/// Summary of a scan-and-archive pass over rFactor 1 result directories.
/// </summary>
public sealed record ArchiveScanResult(
    int ScannedFiles,
    int NewlyArchived,
    int SkippedDuplicates,
    IReadOnlyList<string> Warnings,
    int Repaired = 0);
