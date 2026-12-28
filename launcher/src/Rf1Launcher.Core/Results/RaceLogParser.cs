using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Rf1Launcher.Core.Results;

/// <summary>
/// Parses rFactor 1 XML result logs (<c>&lt;rFactorXML&gt;</c>) gracefully without throwing on
/// missing, empty, or malformed XML content, and computes full SimResults.net analytics.
/// </summary>
public static class RaceLogParser
{
    private const long MaxXmlCharacters = 50L * 1024 * 1024;
    private static readonly Encoding Utf8Strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly Lazy<Encoding> Windows1252Encoding = new(() =>
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(1252);
    });

    private static readonly string[] KnownSessionElements =
    [
        "Race",
        "Qualify",
        "Warmup",
        "Practice4",
        "Practice3",
        "Practice2",
        "Practice1",
        "TestDay"
    ];

    public static RaceLogMetadata ParseFile(string xmlPath, string? archivedPath = null)
    {
        var fileName = string.IsNullOrWhiteSpace(xmlPath) ? string.Empty : Path.GetFileName(xmlPath);
        var effectiveArchived = archivedPath ?? xmlPath ?? string.Empty;

        if (string.IsNullOrWhiteSpace(xmlPath))
        {
            return CreateInvalid(string.Empty, effectiveArchived, fileName, "XML file path is empty.");
        }

        if (!File.Exists(xmlPath))
        {
            return CreateInvalid(xmlPath, effectiveArchived, fileName, $"XML file not found: {xmlPath}");
        }

        try
        {
            var fileInfo = new FileInfo(xmlPath);
            if (fileInfo.Length > MaxXmlCharacters)
            {
                return CreateInvalid(xmlPath, effectiveArchived, fileName, $"XML file exceeds 50 MB safety limit ({fileInfo.Length} bytes).");
            }

            var bytes = File.ReadAllBytes(xmlPath);
            var content = DecodeXmlBytes(bytes);
            return ParseContent(content, xmlPath, effectiveArchived);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CreateInvalid(xmlPath, effectiveArchived, fileName, $"Failed to read XML file: {ex.Message}");
        }
    }

    /// <summary>
    /// Decodes raw XML bytes using UTF-8/UTF-16 BOM detection, strict UTF-8 validation,
    /// and Windows-1252 fallback for legacy rFactor 1 driver/team names.
    /// </summary>
    internal static string DecodeXmlBytes(byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            return string.Empty;
        }

        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return DecodeUtf8OrWindows1252(bytes.AsSpan(3));
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }

        return DecodeUtf8OrWindows1252(bytes);
    }

    private static string DecodeUtf8OrWindows1252(ReadOnlySpan<byte> bytes)
    {
        try
        {
            return Utf8Strict.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Windows1252Encoding.Value.GetString(bytes);
        }
    }

    public static RaceLogMetadata ParseContent(
        string? xmlContent,
        string sourcePath = "",
        string? archivedPath = null)
    {
        var fileName = string.IsNullOrWhiteSpace(sourcePath)
            ? (string.IsNullOrWhiteSpace(archivedPath) ? string.Empty : Path.GetFileName(archivedPath))
            : Path.GetFileName(sourcePath);
        var effectiveArchived = archivedPath ?? sourcePath;

        if (string.IsNullOrWhiteSpace(xmlContent))
        {
            return CreateInvalid(sourcePath, effectiveArchived, fileName, "XML content is empty.");
        }

        XDocument doc;
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                MaxCharactersInDocument = MaxXmlCharacters,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true
            };
            using var stringReader = new StringReader(xmlContent);
            using var xmlReader = XmlReader.Create(stringReader, settings);
            doc = XDocument.Load(xmlReader, LoadOptions.None);
        }
        catch (Exception ex) when (ex is XmlException or InvalidOperationException)
        {
            return CreateInvalid(sourcePath, effectiveArchived, fileName, $"Malformed XML: {ex.Message}");
        }

        var root = doc.Root;
        if (root is null || !string.Equals(root.Name.LocalName, "rFactorXML", StringComparison.OrdinalIgnoreCase))
        {
            return CreateInvalid(sourcePath, effectiveArchived, fileName, "Missing <rFactorXML> root element.");
        }

        var raceResults = FindElementIgnoreCase(root, "RaceResults");
        if (raceResults is null)
        {
            return CreateInvalid(sourcePath, effectiveArchived, fileName, "Missing <RaceResults> element.");
        }

        var gameVersion = GetElementValue(raceResults, "GameVersion");
        if (string.IsNullOrWhiteSpace(gameVersion))
        {
            gameVersion = root.Attribute("version")?.Value?.Trim() ?? string.Empty;
        }

        var serverName = GetElementValue(raceResults, "ServerName");
        var trackVenue = GetElementValue(raceResults, "TrackVenue");
        var trackCourse = GetElementValue(raceResults, "TrackCourse");
        var trackEvent = GetElementValue(raceResults, "TrackEvent");

        var (sessionType, sessionElement) = FindPrimarySession(raceResults);
        var sessionDate = ParseSessionDate(sessionElement) ?? ParseSessionDate(raceResults);
        var sessionSettings = ParseSessionSettings(raceResults, sessionElement);
        var streamEvents = ParseStreamEvents(raceResults, sessionElement);

        var drivers = new List<RaceDriverResult>();
        string? warning = null;
        var positionsRepaired = false;

        if (sessionElement is null)
        {
            warning = "No session element (<Race>, <Qualify>, <Practice1>, <Warmup>, etc.) found.";
        }
        else
        {
            foreach (var driverEl in sessionElement.Elements().Where(e =>
                         string.Equals(e.Name.LocalName, "Driver", StringComparison.OrdinalIgnoreCase)))
            {
                drivers.Add(ParseDriver(driverEl));
            }

            if (drivers.Count == 0)
            {
                warning = $"Session <{sessionType}> contains no <Driver> entries.";
            }
            else
            {
                var (repairedDrivers, repaired) = SimResultsAnalyzer.RepairCorruptedStandingsIfNeeded(drivers, sessionType);
                positionsRepaired = repaired;
                var (highlightedDrivers, overallBest, overallBestDriver, overallTheoretical) =
                    SimResultsAnalyzer.ApplyLapAndSectorHighlights(repairedDrivers);
                var withGaps = SimResultsAnalyzer.ComputeGapsToLeader(highlightedDrivers, sessionType);
                drivers = withGaps.ToList();

                var vehicleClasses = drivers
                    .Select(d => d.CarClass)
                    .Where(c => !string.IsNullOrWhiteSpace(c))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var sessionFinishStatus = DeriveSessionFinishStatus(drivers, sessionSettings);

                return new RaceLogMetadata(
                    SourcePath: sourcePath,
                    ArchivedPath: effectiveArchived,
                    FileName: fileName,
                    SessionDate: sessionDate,
                    TrackVenue: trackVenue,
                    TrackCourse: trackCourse,
                    TrackEvent: trackEvent,
                    SessionType: sessionType,
                    ServerName: serverName,
                    GameVersion: gameVersion,
                    DriverCount: drivers.Count,
                    IsValid: true,
                    ParseWarning: warning,
                    Drivers: drivers,
                    SessionSettings: sessionSettings,
                    SessionFinishStatus: sessionFinishStatus,
                    PositionsRepaired: positionsRepaired,
                    OverallBestLapSeconds: overallBest,
                    OverallBestLapFormatted: overallBest.HasValue ? FormatSecondsValue(overallBest.Value) : "-",
                    OverallBestLapDriver: overallBestDriver,
                    OverallTheoreticalBestSeconds: overallTheoretical,
                    OverallTheoreticalBestFormatted: overallTheoretical.HasValue ? FormatSecondsValue(overallTheoretical.Value) : "-",
                    StreamEvents: streamEvents,
                    VehicleClasses: vehicleClasses);
            }
        }

        var hasAnyMetadata = !string.IsNullOrWhiteSpace(trackVenue) ||
                             !string.IsNullOrWhiteSpace(trackCourse) ||
                             !string.IsNullOrWhiteSpace(trackEvent) ||
                             sessionDate.HasValue ||
                             sessionElement is not null;

        return new RaceLogMetadata(
            SourcePath: sourcePath,
            ArchivedPath: effectiveArchived,
            FileName: fileName,
            SessionDate: sessionDate,
            TrackVenue: trackVenue,
            TrackCourse: trackCourse,
            TrackEvent: trackEvent,
            SessionType: sessionType,
            ServerName: serverName,
            GameVersion: gameVersion,
            DriverCount: drivers.Count,
            IsValid: hasAnyMetadata,
            ParseWarning: warning,
            Drivers: drivers,
            SessionSettings: sessionSettings,
            SessionFinishStatus: string.Empty,
            PositionsRepaired: positionsRepaired,
            StreamEvents: streamEvents,
            VehicleClasses: Array.Empty<string>());
    }

    private static RaceSessionSettings ParseSessionSettings(XElement raceResults, XElement? sessionElement)
    {
        var setting = GetElementValue(raceResults, "Setting");
        var raceLaps = ParseNullableInt(GetElementValue(raceResults, "RaceLaps"))
                       ?? (sessionElement is not null ? ParseNullableInt(GetElementValue(sessionElement, "Laps")) : null);
        if (raceLaps is >= 1_000_000)
        {
            raceLaps = null;
        }
        var raceTime = ParseNullableInt(GetElementValue(raceResults, "RaceTime"))
                       ?? (sessionElement is not null ? ParseNullableInt(GetElementValue(sessionElement, "Minutes")) : null);
        var fuelMult = GetElementValue(raceResults, "FuelMult");
        var tireMult = GetElementValue(raceResults, "TireMult");
        var damageMult = GetElementValue(raceResults, "DamageMult");
        var aids = GetElementValue(raceResults, "Aids");
        var flagRules = GetElementValue(raceResults, "FlagRules");
        var trackLength = GetElementValue(raceResults, "TrackLength");
        var mostLaps = sessionElement is not null ? GetElementValue(sessionElement, "MostLapsCompleted") : string.Empty;

        return new RaceSessionSettings(
            Setting: setting,
            RaceLaps: raceLaps,
            RaceTimeMinutes: raceTime,
            FuelMult: fuelMult,
            TireMult: tireMult,
            DamageMult: damageMult,
            Aids: aids,
            FlagRules: flagRules,
            TrackLength: trackLength,
            MostLapsCompleted: mostLaps);
    }

    private static string DeriveSessionFinishStatus(
        IReadOnlyList<RaceDriverResult> drivers,
        RaceSessionSettings settings)
    {
        if (drivers.Count == 0)
        {
            return "No Drivers";
        }

        var finishedCount = drivers.Count(d =>
            d.FinishStatus.Contains("Finished", StringComparison.OrdinalIgnoreCase) ||
            d.Status.Contains("Finished", StringComparison.OrdinalIgnoreCase));

        if (finishedCount > 0)
        {
            return $"Finished ({finishedCount}/{drivers.Count} classified)";
        }

        if (!string.IsNullOrWhiteSpace(settings.MostLapsCompleted))
        {
            return $"Completed ({settings.MostLapsCompleted} laps)";
        }

        return drivers[0].Laps > 0 ? $"Completed ({drivers[0].Laps} laps)" : "Unknown";
    }

    private static (string SessionType, XElement? Element) FindPrimarySession(XElement raceResults)
    {
        foreach (var name in KnownSessionElements)
        {
            var el = FindElementIgnoreCase(raceResults, name);
            if (el is not null)
            {
                return (el.Name.LocalName, el);
            }
        }

        var fallback = raceResults.Elements().FirstOrDefault(e =>
            e.Elements().Any(c => string.Equals(c.Name.LocalName, "Driver", StringComparison.OrdinalIgnoreCase)));
        if (fallback is not null)
        {
            return (fallback.Name.LocalName, fallback);
        }

        return ("Unknown", null);
    }

    private static RaceDriverResult ParseDriver(XElement driverEl)
    {
        var name = GetElementValue(driverEl, "Name");
        if (string.IsNullOrWhiteSpace(name))
        {
            name = "Unknown Driver";
        }

        var carType = GetElementValue(driverEl, "CarType");
        if (string.IsNullOrWhiteSpace(carType))
        {
            carType = GetElementValue(driverEl, "VehFile");
        }

        var carClass = GetElementValue(driverEl, "CarClass");
        var carNumber = GetElementValue(driverEl, "CarNumber");
        var teamName = GetElementValue(driverEl, "TeamName");
        var position = ParseNullableInt(GetElementValue(driverEl, "Position"));
        var gridPos = ParseNullableInt(GetElementValue(driverEl, "GridPos"));

        var lapRecords = ParseLapRecords(driverEl);
        var swaps = ParseSwaps(driverEl);

        var parsedLaps = ParseNullableInt(GetElementValue(driverEl, "Laps"));
        var laps = parsedLaps is > 0
            ? parsedLaps.Value
            : (lapRecords.Count > 0 ? Math.Max(lapRecords.Count, lapRecords.Max(l => l.LapNumber)) : 0);

        var xmlPitStops = ParseNullableInt(GetElementValue(driverEl, "Pitstops"))
                          ?? ParseNullableInt(GetElementValue(driverEl, "PitStops"))
                          ?? 0;
        var pitStopEvents = SimResultsAnalyzer.ComputePitStops(lapRecords);
        var pitStops = Math.Max(xmlPitStops, pitStopEvents.Count);

        var isHuman = DetectIsHuman(driverEl);
        var controlType = isHuman ? "Human" : "AI";

        var finishStatus = GetElementValue(driverEl, "FinishStatus");
        var isNoneFinishStatus = string.Equals(finishStatus, "None", StringComparison.OrdinalIgnoreCase);

        var bestLapSeconds = ParseNullableDouble(GetElementValue(driverEl, "BestLapTime"));
        if (bestLapSeconds is not > 0.1)
        {
            bestLapSeconds = SimResultsAnalyzer.GetBestLap(lapRecords)?.LapTimeSeconds;
        }

        var bestLapFormatted = bestLapSeconds is > 0.1
            ? FormatSecondsValue(bestLapSeconds.Value)
            : "-";

        var finishTimeSeconds = ParseNullableDouble(GetElementValue(driverEl, "FinishTime"));
        var finishTimeFormatted = finishTimeSeconds is > 0
            ? FormatSecondsValue(finishTimeSeconds.Value)
            : (string.IsNullOrWhiteSpace(finishStatus) || isNoneFinishStatus ? "-" : finishStatus);

        var status = !string.IsNullOrWhiteSpace(finishStatus) && !isNoneFinishStatus
            ? finishStatus
            : (laps > 0 ? "Classified" : "Unknown");

        var frontCompound = lapRecords.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l.FrontCompound))?.FrontCompound ?? string.Empty;
        var rearCompound = lapRecords.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l.RearCompound))?.RearCompound ?? string.Empty;

        var consistency = SimResultsAnalyzer.ComputeConsistencySeconds(lapRecords);
        var consistencyFormatted = consistency.HasValue
            ? $"{consistency.Value.ToString("0.000", CultureInfo.InvariantCulture)}s"
            : "-";

        var theoreticalBest = SimResultsAnalyzer.GetBestLapBySector(lapRecords);
        var theoreticalBestFormatted = theoreticalBest is > 0.1
            ? FormatSecondsValue(theoreticalBest.Value)
            : "-";

        var fuelStats = SimResultsAnalyzer.ComputeFuelStats(lapRecords);

        return new RaceDriverResult(
            Position: position,
            DriverName: name,
            CarType: carType,
            TeamName: teamName,
            Laps: laps,
            FinishTime: finishTimeFormatted,
            BestLapTime: bestLapFormatted,
            Status: status,
            FinishStatus: finishStatus,
            GridPos: gridPos,
            PitStops: pitStops,
            CarClass: carClass,
            CarNumber: carNumber,
            IsHuman: isHuman,
            ControlType: controlType,
            FrontCompound: frontCompound,
            RearCompound: rearCompound,
            FinishTimeSeconds: finishTimeSeconds is > 0 ? finishTimeSeconds : null,
            BestLapSeconds: bestLapSeconds is > 0.1 ? bestLapSeconds : null,
            ConsistencySeconds: consistency,
            ConsistencyFormatted: consistencyFormatted,
            TheoreticalBestSeconds: theoreticalBest is > 0.1 ? theoreticalBest : null,
            TheoreticalBestFormatted: theoreticalBestFormatted,
            GapToLeaderFormatted: "-",
            FuelStats: fuelStats,
            LapRecords: lapRecords,
            Swaps: swaps,
            PitStopEvents: pitStopEvents);
    }

    private static bool DetectIsHuman(XElement driverEl)
    {
        var isPlayerRaw = GetElementValue(driverEl, "isPlayer");
        var controlAndAids = GetElementValue(driverEl, "ControlAndAids");
        var aids = GetElementValue(driverEl, "Aids");
        var aiControlRaw = GetElementValue(driverEl, "AIControl");

        if (string.Equals(isPlayerRaw, "1", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(isPlayerRaw, "true", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // rFactor XMLs sometimes misreport <isPlayer>0</isPlayer> for human drivers;
        // check ControlAndAids / Aids / AIControl as fallback.
        if (controlAndAids.Contains("PlayerControl", StringComparison.OrdinalIgnoreCase) ||
            aids.Contains("PlayerControl", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(aiControlRaw, "0", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(aiControlRaw, "false", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(isPlayerRaw, "0", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(isPlayerRaw, "false", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(controlAndAids) &&
            !controlAndAids.Contains("AIControl", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static IReadOnlyList<RaceLapRecord> ParseLapRecords(XElement driverEl)
    {
        var laps = new List<RaceLapRecord>();
        var seq = 0;

        foreach (var lapEl in driverEl.Elements().Where(e =>
                     string.Equals(e.Name.LocalName, "Lap", StringComparison.OrdinalIgnoreCase)))
        {
            seq++;
            var lapNum = ParseNullableInt(GetAttributeValue(lapEl, "num")) ?? seq;
            var pos = ParseNullableInt(GetAttributeValue(lapEl, "p"));
            var et = ParseNullableDouble(GetAttributeValue(lapEl, "et"));
            var lapTime = ParseNullableDouble(lapEl.Value.Trim());
            var s1 = ParseNullableDouble(GetAttributeValue(lapEl, "s1"));
            var s2 = ParseNullableDouble(GetAttributeValue(lapEl, "s2"));
            var s3 = ParseNullableDouble(GetAttributeValue(lapEl, "s3"));
            var fuel = ParseNullableDouble(GetAttributeValue(lapEl, "fuel"));
            var twfl = ParseNullableDouble(GetAttributeValue(lapEl, "twfl"));
            var twfr = ParseNullableDouble(GetAttributeValue(lapEl, "twfr"));
            var twrl = ParseNullableDouble(GetAttributeValue(lapEl, "twrl"));
            var twrr = ParseNullableDouble(GetAttributeValue(lapEl, "twrr"));
            var fcompound = GetAttributeValue(lapEl, "fcompound");
            var rcompound = GetAttributeValue(lapEl, "rcompound");
            var pitRaw = GetAttributeValue(lapEl, "pit");
            var isPit = string.Equals(pitRaw, "1", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(pitRaw, "true", StringComparison.OrdinalIgnoreCase);

            laps.Add(new RaceLapRecord(
                LapNumber: lapNum,
                Position: pos,
                ElapsedTimeSeconds: et,
                LapTimeSeconds: lapTime is > 0.1 ? lapTime : null,
                LapTimeFormatted: lapTime is > 0.1 ? FormatSecondsValue(lapTime.Value) : "-",
                Sector1Seconds: s1 is > 0.05 ? s1 : null,
                Sector2Seconds: s2 is > 0.05 ? s2 : null,
                Sector3Seconds: s3 is > 0.05 ? s3 : null,
                Sector1Formatted: s1 is > 0.05 ? FormatSecondsValue(s1.Value) : "-",
                Sector2Formatted: s2 is > 0.05 ? FormatSecondsValue(s2.Value) : "-",
                Sector3Formatted: s3 is > 0.05 ? FormatSecondsValue(s3.Value) : "-",
                FuelLevel: fuel,
                TireWearFL: twfl,
                TireWearFR: twfr,
                TireWearRL: twrl,
                TireWearRR: twrr,
                FrontCompound: fcompound,
                RearCompound: rcompound,
                IsPitLap: isPit));
        }

        return laps;
    }

    private static IReadOnlyList<DriverSwapRecord> ParseSwaps(XElement driverEl)
    {
        var swaps = new List<DriverSwapRecord>();
        foreach (var swapEl in driverEl.Elements().Where(e =>
                     string.Equals(e.Name.LocalName, "Swap", StringComparison.OrdinalIgnoreCase)))
        {
            var swapName = swapEl.Value.Trim();
            if (string.IsNullOrWhiteSpace(swapName))
            {
                swapName = GetAttributeValue(swapEl, "name");
            }

            var lap = ParseNullableInt(GetAttributeValue(swapEl, "lap"));
            var et = ParseNullableDouble(GetAttributeValue(swapEl, "et"));
            swaps.Add(new DriverSwapRecord(
                DriverName: string.IsNullOrWhiteSpace(swapName) ? "Unknown" : swapName,
                Lap: lap,
                ElapsedTimeSeconds: et,
                TimeFormatted: et is > 0 ? FormatSecondsValue(et.Value) : "-"));
        }

        return swaps;
    }

    private static IReadOnlyList<RaceStreamEvent> ParseStreamEvents(XElement raceResults, XElement? sessionElement)
    {
        var streamEl = (sessionElement is not null ? FindElementIgnoreCase(sessionElement, "Stream") : null)
                       ?? FindElementIgnoreCase(raceResults, "Stream");
        if (streamEl is null)
        {
            return Array.Empty<RaceStreamEvent>();
        }

        var events = new List<RaceStreamEvent>();
        foreach (var child in streamEl.Elements())
        {
            var tag = child.Name.LocalName;
            var et = ParseNullableDouble(GetAttributeValue(child, "et"));
            var timeFormatted = et is >= 0 ? FormatSecondsValue(et.Value) : "-";
            var text = child.Value.Trim();

            if (string.Equals(tag, "Incident", StringComparison.OrdinalIgnoreCase))
            {
                var driver = GetAttributeValue(child, "driver");
                if (string.IsNullOrWhiteSpace(driver))
                {
                    driver = ExtractLeadingDriverName(text);
                }

                events.Add(new RaceStreamEvent(
                    EventType: StreamEventType.Incident,
                    ElapsedTimeSeconds: et,
                    TimeFormatted: timeFormatted,
                    DriverName: driver,
                    SecondaryDriverName: GetAttributeValue(child, "other"),
                    Description: text));
            }
            else if (string.Equals(tag, "Chat", StringComparison.OrdinalIgnoreCase))
            {
                var sender = GetAttributeValue(child, "driver");
                if (string.IsNullOrWhiteSpace(sender))
                {
                    var colonIdx = text.IndexOf(':');
                    if (colonIdx > 0 && colonIdx < 40)
                    {
                        sender = text[..colonIdx].Trim();
                    }
                }

                events.Add(new RaceStreamEvent(
                    EventType: StreamEventType.Chat,
                    ElapsedTimeSeconds: et,
                    TimeFormatted: timeFormatted,
                    DriverName: sender,
                    SecondaryDriverName: string.Empty,
                    Description: text));
            }
            else if (string.Equals(tag, "Penalty", StringComparison.OrdinalIgnoreCase) ||
                     (string.Equals(tag, "Score", StringComparison.OrdinalIgnoreCase) &&
                      text.Contains("penalt", StringComparison.OrdinalIgnoreCase)) ||
                     text.Contains("penalt", StringComparison.OrdinalIgnoreCase) ||
                     text.Contains("stop/go", StringComparison.OrdinalIgnoreCase) ||
                     text.Contains("drive through", StringComparison.OrdinalIgnoreCase))
            {
                var driver = GetAttributeValue(child, "driver");
                if (string.IsNullOrWhiteSpace(driver))
                {
                    driver = ExtractLeadingDriverName(text);
                }

                events.Add(new RaceStreamEvent(
                    EventType: StreamEventType.Penalty,
                    ElapsedTimeSeconds: et,
                    TimeFormatted: timeFormatted,
                    DriverName: driver,
                    SecondaryDriverName: string.Empty,
                    Description: text));
            }
        }

        return events
            .OrderBy(e => e.ElapsedTimeSeconds ?? double.MaxValue)
            .ToList();
    }

    private static string ExtractLeadingDriverName(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var parenIdx = text.IndexOf('(');
        if (parenIdx > 0 && parenIdx < 48)
        {
            return text[..parenIdx].Trim();
        }

        var reportedIdx = text.IndexOf(" reported ", StringComparison.OrdinalIgnoreCase);
        if (reportedIdx > 0 && reportedIdx < 48)
        {
            return text[..reportedIdx].Trim();
        }

        return string.Empty;
    }

    private static DateTimeOffset? ParseSessionDate(XElement? container)
    {
        if (container is null)
        {
            return null;
        }

        var timeString = GetElementValue(container, "TimeString");
        if (!string.IsNullOrWhiteSpace(timeString))
        {
            string[] formats =
            [
                "yyyy/MM/dd HH:mm:ss",
                "yyyy-MM-dd HH:mm:ss",
                "yyyy/MM/dd HH:mm",
                "yyyy-MM-ddTHH:mm:ss",
                "MM/dd/yyyy HH:mm:ss"
            ];

            if (DateTimeOffset.TryParseExact(
                    timeString,
                    formats,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeLocal,
                    out var exactParsed))
            {
                return exactParsed;
            }

            if (DateTimeOffset.TryParse(timeString, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed))
            {
                return parsed;
            }
        }

        var unixText = GetElementValue(container, "DateTime");
        if (long.TryParse(unixText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unixSeconds) &&
            unixSeconds > 0)
        {
            try
            {
                return DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
        }

        return null;
    }

    private static XElement? FindElementIgnoreCase(XElement parent, string localName) =>
        parent.Elements().FirstOrDefault(e =>
            string.Equals(e.Name.LocalName, localName, StringComparison.OrdinalIgnoreCase));

    private static string GetElementValue(XElement parent, string localName) =>
        FindElementIgnoreCase(parent, localName)?.Value?.Trim() ?? string.Empty;

    private static string GetAttributeValue(XElement element, string attrName) =>
        element.Attributes()
            .FirstOrDefault(a => string.Equals(a.Name.LocalName, attrName, StringComparison.OrdinalIgnoreCase))
            ?.Value?.Trim() ?? string.Empty;

    private static int? ParseNullableInt(string raw) =>
        int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

    private static double? ParseNullableDouble(string raw) =>
        double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) &&
        !double.IsNaN(value) &&
        !double.IsInfinity(value)
            ? value
            : null;

    internal static string FormatSecondsValue(double totalSeconds)
    {
        var ts = TimeSpan.FromSeconds(totalSeconds);
        if (ts.TotalHours >= 1)
        {
            return $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}.{ts.Milliseconds:D3}";
        }

        if (ts.Minutes > 0)
        {
            return $"{ts.Minutes}:{ts.Seconds:D2}.{ts.Milliseconds:D3}";
        }

        return $"{ts.Seconds}.{ts.Milliseconds:D3}";
    }

    private static RaceLogMetadata CreateInvalid(
        string sourcePath,
        string archivedPath,
        string fileName,
        string warning) =>
        new(
            SourcePath: sourcePath,
            ArchivedPath: archivedPath,
            FileName: fileName,
            SessionDate: null,
            TrackVenue: string.Empty,
            TrackCourse: string.Empty,
            TrackEvent: string.Empty,
            SessionType: "Unknown",
            ServerName: string.Empty,
            GameVersion: string.Empty,
            DriverCount: 0,
            IsValid: false,
            ParseWarning: warning,
            Drivers: Array.Empty<RaceDriverResult>(),
            StreamEvents: Array.Empty<RaceStreamEvent>(),
            VehicleClasses: Array.Empty<string>());
}
