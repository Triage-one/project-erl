using System.Text.Json;
using Rf1Launcher.Core.Results;
using Xunit;

namespace Rf1Launcher.Tests;

public sealed class RaceLogArchiveTests : IDisposable
{
    private readonly string _tempRoot;

    public RaceLogArchiveTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"rf1_racelogs_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup
        }
    }

    [Fact]
    public void ParseContent_ValidRfactor1RaceXml_ExtractsMetadataAndStandings()
    {
        const string xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <rFactorXML version="1.1">
              <RaceResults>
                <Setting>Multiplayer</Setting>
                <ServerName>rFChallenge 99-02 League</ServerName>
                <GameVersion>1.255</GameVersion>
                <DateTime>1766678400</DateTime>
                <TimeString>2025/12/25 16:00:00</TimeString>
                <TrackVenue>Melbourne Grand Prix</TrackVenue>
                <TrackCourse>Albert Park 2002</TrackCourse>
                <TrackEvent>Australian GP</TrackEvent>
                <Race>
                  <Driver>
                    <Name>Michael Schumacher</Name>
                    <CarType>Ferrari F2002</CarType>
                    <TeamName>Scuderia Ferrari</TeamName>
                    <Position>1</Position>
                    <GridPos>2</GridPos>
                    <Pitstops>2</Pitstops>
                    <Laps>58</Laps>
                    <BestLapTime>85.4320</BestLapTime>
                    <FinishTime>5124.5120</FinishTime>
                    <FinishStatus>Finished Normally</FinishStatus>
                  </Driver>
                  <Driver>
                    <Name>Kimi Raikkonen</Name>
                    <VehFile>McLaren_MP4_17.veh</VehFile>
                    <TeamName>McLaren Mercedes</TeamName>
                    <Position>2</Position>
                    <GridPos>1</GridPos>
                    <PitStops>2</PitStops>
                    <Laps>57</Laps>
                    <Lap num="1">88.1000</Lap>
                    <Lap num="2">85.9010</Lap>
                    <FinishStatus>DNF</FinishStatus>
                  </Driver>
                </Race>
              </RaceResults>
            </rFactorXML>
            """;

        var parsed = RaceLogParser.ParseContent(xml, @"C:\Game\UserData\LOG\Results\2025_12_25_16_00_00-80R1.xml");

        Assert.True(parsed.IsValid);
        Assert.Null(parsed.ParseWarning);
        Assert.Equal("Melbourne Grand Prix", parsed.TrackVenue);
        Assert.Equal("Albert Park 2002", parsed.TrackCourse);
        Assert.Equal("Australian GP", parsed.TrackEvent);
        Assert.Equal("Race", parsed.SessionType);
        Assert.Equal("rFChallenge 99-02 League", parsed.ServerName);
        Assert.Equal("1.255", parsed.GameVersion);
        Assert.Equal(2, parsed.DriverCount);
        Assert.NotNull(parsed.SessionDate);
        Assert.Equal(2025, parsed.SessionDate!.Value.Year);

        var p1 = parsed.Drivers[0];
        Assert.Equal(1, p1.Position);
        Assert.Equal("Michael Schumacher", p1.DriverName);
        Assert.Equal("Ferrari F2002", p1.CarType);
        Assert.Equal("Scuderia Ferrari", p1.TeamName);
        Assert.Equal(58, p1.Laps);
        Assert.Equal(2, p1.GridPos);
        Assert.Equal(2, p1.PitStops);
        Assert.Equal("1:25.432", p1.BestLapTime);
        Assert.Equal("1:25:24.512", p1.FinishTime);
        Assert.Equal("Finished Normally", p1.Status);

        var p2 = parsed.Drivers[1];
        Assert.Equal(2, p2.Position);
        Assert.Equal("Kimi Raikkonen", p2.DriverName);
        Assert.Equal("McLaren_MP4_17.veh", p2.CarType);
        Assert.Equal("1:25.901", p2.BestLapTime);
        Assert.Equal("DNF", p2.FinishTime);
        Assert.Equal("DNF", p2.Status);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("<rFactorXML><RaceResults><Race><Driver><Name>Truncated")]
    [InlineData("<NotRfactor><Foo /></NotRfactor>")]
    [InlineData("<rFactorXML></rFactorXML>")]
    public void ParseContent_MissingEmptyOrMalformedXml_DoesNotThrowAndReturnsInvalid(string xml)
    {
        var parsed = RaceLogParser.ParseContent(xml, "broken.xml");

        Assert.False(parsed.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(parsed.ParseWarning));
        Assert.Empty(parsed.Drivers);
    }

    [Fact]
    public void ParseContent_PartialXmlWithoutDrivers_ReturnsWarningGracefully()
    {
        const string xml = """
            <rFactorXML>
              <RaceResults>
                <TrackVenue>Spa-Francorchamps</TrackVenue>
                <Qualify>
                </Qualify>
              </RaceResults>
            </rFactorXML>
            """;

        var parsed = RaceLogParser.ParseContent(xml, "partial.xml");

        Assert.True(parsed.IsValid);
        Assert.Equal("Spa-Francorchamps", parsed.TrackVenue);
        Assert.Equal("Qualify", parsed.SessionType);
        Assert.Equal(0, parsed.DriverCount);
        Assert.NotNull(parsed.ParseWarning);
    }

    [Fact]
    public async Task ScanAndArchiveAsync_ArchivesWithDateSessionName_DeduplicatesAndPersistsIndexJson()
    {
        var sourceDir = Path.Combine(_tempRoot, "UserData", "LOG", "Results");
        var dedicatedDir = Path.Combine(_tempRoot, "DedicatedRuntime", "UserData", "LOG", "Results");
        var savedLogsDir = Path.Combine(_tempRoot, "LauncherData", "SavedLogs");
        Directory.CreateDirectory(sourceDir);
        Directory.CreateDirectory(dedicatedDir);

        const string raceXml = """
            <rFactorXML version="1.1">
              <RaceResults>
                <TimeString>2026/03/14 21:30:00</TimeString>
                <TrackVenue>Monza 2002</TrackVenue>
                <Race>
                  <Driver>
                    <Name>Juan Pablo Montoya</Name>
                    <Position>1</Position>
                    <Laps>53</Laps>
                    <BestLapTime>81.205</BestLapTime>
                    <FinishStatus>Finished Normally</FinishStatus>
                  </Driver>
                </Race>
              </RaceResults>
            </rFactorXML>
            """;

        const string qualXml = """
            <rFactorXML version="1.1">
              <RaceResults>
                <TimeString>2026/03/14 20:45:00</TimeString>
                <TrackVenue>Monza 2002</TrackVenue>
                <Qualify>
                  <Driver>
                    <Name>Ralf Schumacher</Name>
                    <Position>1</Position>
                    <Laps>12</Laps>
                    <BestLapTime>80.550</BestLapTime>
                  </Driver>
                </Qualify>
              </RaceResults>
            </rFactorXML>
            """;

        var sourceFile1 = Path.Combine(sourceDir, "2026_03_14_21_30_00-01R1.xml");
        var sourceFileDup = Path.Combine(sourceDir, "2026_03_14_21_30_00-01R1_copy.xml");
        var dedicatedFile = Path.Combine(dedicatedDir, "2026_03_14_20_45_00-01Q1.xml");

        await File.WriteAllTextAsync(sourceFile1, raceXml);
        await File.WriteAllTextAsync(sourceFileDup, raceXml); // Identical content -> should dedup
        await File.WriteAllTextAsync(dedicatedFile, qualXml);

        using var service = new RaceLogArchiveService(savedLogsDir);
        var scan1 = await service.ScanAndArchiveAsync([sourceDir, dedicatedDir]);

        Assert.Equal(3, scan1.ScannedFiles);
        Assert.Equal(2, scan1.NewlyArchived);
        Assert.Equal(1, scan1.SkippedDuplicates);
        Assert.True(File.Exists(service.IndexFilePath));

        var entries = await service.GetArchivedLogsAsync();
        Assert.Equal(2, entries.Count);
        Assert.Contains(entries, e => e.ArchivedFileName == "2026-03-14_Monza_2002_Race.xml");
        Assert.Contains(entries, e => e.ArchivedFileName == "2026-03-14_Monza_2002_Qualify.xml");
        Assert.All(entries, e => Assert.True(File.Exists(e.ArchivedPath)));

        // Second scan should skip all as duplicates
        var scan2 = await service.ScanAndArchiveAsync([sourceDir, dedicatedDir]);
        Assert.Equal(3, scan2.ScannedFiles);
        Assert.Equal(0, scan2.NewlyArchived);
        Assert.Equal(3, scan2.SkippedDuplicates);

        // Verify index.json deserializes cleanly
        var indexJson = await File.ReadAllTextAsync(service.IndexFilePath);
        var indexDoc = JsonSerializer.Deserialize<RaceLogArchiveIndex>(indexJson, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });
        Assert.NotNull(indexDoc);
        Assert.Equal(2, indexDoc!.Entries.Count);
    }

    [Fact]
    public async Task SimResultsExporter_BuildsUrlPhpSnippetAndStaticHtmlReport()
    {
        var (okDefault, defaultUrl, warnDefault) = SimResultsExporter.BuildViewerUrl("");
        Assert.True(okDefault);
        Assert.Equal("https://simresults.net/", defaultUrl);
        Assert.Null(warnDefault);

        var (okInvalid, fallbackUrl, warnInvalid) = SimResultsExporter.BuildViewerUrl("not-a-valid-url");
        Assert.False(okInvalid);
        Assert.Equal("https://simresults.net/", fallbackUrl);
        Assert.NotNull(warnInvalid);

        var (okCustom, customUrl, _) = SimResultsExporter.BuildViewerUrl("http://localhost:8080/simresults/");
        Assert.True(okCustom);
        Assert.Equal("http://localhost:8080/simresults/", customUrl);

        var php = SimResultsExporter.GeneratePhpImportSnippet(@"C:\LauncherData\SavedLogs\2026-03-14_Monza_Race.xml");
        Assert.Contains(@"\Simresults\Data_Reader::factory($xmlPath)", php);
        Assert.Contains(@"C:\\LauncherData\\SavedLogs\\2026-03-14_Monza_Race.xml", php);

        var metadata = new RaceLogMetadata(
            SourcePath: "src.xml",
            ArchivedPath: "arch.xml",
            FileName: "2026-03-14_Monza_Race.xml",
            SessionDate: new DateTimeOffset(2026, 3, 14, 21, 30, 0, TimeSpan.Zero),
            TrackVenue: "Monza <GP>",
            TrackCourse: "Monza",
            TrackEvent: "Italian GP",
            SessionType: "Race",
            ServerName: "League Server",
            GameVersion: "1.255",
            DriverCount: 1,
            IsValid: true,
            ParseWarning: null,
            Drivers:
            [
                new RaceDriverResult(1, "Driver <One>", "Ferrari F2002", "Ferrari", 53, "1:20:10.123", "1:21.205", "Finished Normally", "Finished Normally", 1, 2)
            ]);

        var htmlPath = Path.Combine(_tempRoot, "reports", "monza.html");
        await SimResultsExporter.ExportHtmlReportAsync(metadata, htmlPath);

        Assert.True(File.Exists(htmlPath));
        var html = await File.ReadAllTextAsync(htmlPath);
        Assert.Contains("Monza &lt;GP&gt;", html);
        Assert.Contains("Driver &lt;One&gt;", html);
        Assert.Contains("1:21.205", html);
    }

    [Fact]
    public void ParseContent_FullSimResultsFeatures_ParsesSettingsLapsSectorsFuelSwapsStreamAndHighlights()
    {
        const string xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <rFactorXML version="1.2">
              <RaceResults>
                <Setting>Multiplayer</Setting>
                <ServerName>SimResults Native Server</ServerName>
                <GameVersion>1.255</GameVersion>
                <RaceLaps>10</RaceLaps>
                <RaceTime>30</RaceTime>
                <FuelMult>2x</FuelMult>
                <TireMult>1x</TireMult>
                <DamageMult>50%</DamageMult>
                <Aids>TC,Clutch</Aids>
                <FlagRules>Full</FlagRules>
                <TrackVenue>Silverstone</TrackVenue>
                <TrackCourse>GP 2002</TrackCourse>
                <TrackEvent>British GP</TrackEvent>
                <Race>
                  <MostLapsCompleted>4</MostLapsCompleted>
                  <Stream>
                    <Chat et="120.5" driver="Alper">Alper: glhf!</Chat>
                    <Incident et="215.2" driver="Alper" other="AI Bot">Alper(0) reported contact (0.31) with AI Bot(1)</Incident>
                    <Penalty et="300.0" driver="AI Bot">AI Bot received Drive Through Penalty</Penalty>
                  </Stream>
                  <Driver>
                    <Name>Alper</Name>
                    <CarType>Williams FW24</CarType>
                    <CarClass>F1_2002</CarClass>
                    <CarNumber>5</CarNumber>
                    <TeamName>BMW Williams</TeamName>
                    <isPlayer>0</isPlayer>
                    <ControlAndAids>PlayerControl,Clutch</ControlAndAids>
                    <Position>1</Position>
                    <GridPos>2</GridPos>
                    <Laps>4</Laps>
                    <BestLapTime>80.000</BestLapTime>
                    <FinishTime>325.000</FinishTime>
                    <FinishStatus>Finished Normally</FinishStatus>
                    <Swap lap="3" et="240.0">CoDriver</Swap>
                    <Lap num="1" p="2" et="82.000" s1="26.000" s2="28.000" s3="28.000" fuel="100.0" twfl="0.98" twfr="0.98" twrl="0.99" twrr="0.99" fcompound="Soft" rcompound="Soft" pit="0">82.000</Lap>
                    <Lap num="2" p="1" et="162.000" s1="25.000" s2="27.500" s3="27.500" fuel="97.0" twfl="0.95" twfr="0.95" twrl="0.96" twrr="0.96" fcompound="Soft" rcompound="Soft" pit="0">80.000</Lap>
                    <Lap num="3" p="1" et="242.500" s1="25.200" s2="27.300" s3="28.000" fuel="94.0" twfl="0.92" twfr="0.92" twrl="0.93" twrr="0.93" fcompound="Soft" rcompound="Soft" pit="1">80.500</Lap>
                    <Lap num="4" p="1" et="325.000" s1="25.100" s2="27.400" s3="28.500" fuel="98.0" twfl="0.99" twfr="0.99" twrl="0.99" twrr="0.99" fcompound="Medium" rcompound="Medium" pit="0">81.000</Lap>
                  </Driver>
                  <Driver>
                    <Name>AI Bot</Name>
                    <CarType>McLaren MP4-17</CarType>
                    <CarClass>GT_2002</CarClass>
                    <TeamName>McLaren</TeamName>
                    <isPlayer>0</isPlayer>
                    <ControlAndAids>AIControl</ControlAndAids>
                    <Position>2</Position>
                    <GridPos>1</GridPos>
                    <Laps>4</Laps>
                    <BestLapTime>81.500</BestLapTime>
                    <FinishTime>330.000</FinishTime>
                    <FinishStatus>Finished Normally</FinishStatus>
                    <Lap num="1" p="1" et="81.500" s1="25.500" s2="28.000" s3="28.000" fuel="100.0" fcompound="Hard" rcompound="Hard" pit="0">81.500</Lap>
                    <Lap num="2" p="2" et="164.000" s1="26.000" s2="28.500" s3="28.000" fuel="97.5" fcompound="Hard" rcompound="Hard" pit="0">82.500</Lap>
                  </Driver>
                </Race>
              </RaceResults>
            </rFactorXML>
            """;

        var meta = RaceLogParser.ParseContent(xml, "silverstone.xml");
        Assert.True(meta.IsValid);
        Assert.False(meta.PositionsRepaired);
        Assert.NotNull(meta.SessionSettings);
        Assert.Equal(10, meta.SessionSettings!.RaceLaps);
        Assert.Equal(30, meta.SessionSettings.RaceTimeMinutes);
        Assert.Equal("2x", meta.SessionSettings.FuelMult);
        Assert.Equal("Full", meta.SessionSettings.FlagRules);
        Assert.Contains("Finished", meta.SessionFinishStatus);

        // Stream events: Chat, Incident, Penalty
        Assert.NotNull(meta.StreamEvents);
        Assert.Equal(3, meta.StreamEvents!.Count);
        Assert.Contains(meta.StreamEvents, e => e.EventType == StreamEventType.Chat && e.DriverName == "Alper");
        Assert.Contains(meta.StreamEvents, e => e.EventType == StreamEventType.Incident);
        Assert.Contains(meta.StreamEvents, e => e.EventType == StreamEventType.Penalty);

        var p1 = meta.Drivers[0];
        var p2 = meta.Drivers[1];

        // Human vs AI fallback (isPlayer=0 but ControlAndAids=PlayerControl)
        Assert.True(p1.IsHuman);
        Assert.Equal("Human", p1.ControlType);
        Assert.False(p2.IsHuman);
        Assert.Equal("AI", p2.ControlType);

        // Swaps & Pit stops & Fuel (accounting for refuel on lap 4: 100->97->94 = 6L used over 2 intervals = 3.0L/lap)
        Assert.Single(p1.Swaps!);
        Assert.Equal("CoDriver", p1.Swaps![0].DriverName);
        Assert.Equal(1, p1.PitStops);
        Assert.NotNull(p1.FuelStats);
        Assert.Equal(100.0, p1.FuelStats!.StartFuel);
        Assert.Equal(98.0, p1.FuelStats.EndFuel);
        Assert.Equal(6.0, p1.FuelStats.TotalFuelUsed!.Value, 3);
        Assert.Equal(3.0, p1.FuelStats.AverageFuelPerLap!.Value, 3);

        // Best Lap & Theoretical Best (S1=25.000, S2=27.300, S3=27.500 -> 79.800)
        Assert.Equal(80.000, p1.GetBestLap()!.LapTimeSeconds!.Value, 3);
        Assert.Equal(79.800, p1.GetBestLapBySector()!.Value, 3);
        Assert.True(p1.LapRecords![1].IsPersonalBestLap);
        Assert.True(p1.LapRecords![1].IsOverallBestLap);
        Assert.True(p1.LapRecords![2].IsOverallBestS2);

        // Gap to leader
        Assert.Equal("-", p1.GapToLeaderFormatted);
        Assert.Equal("+5.000s", p2.GapToLeaderFormatted);

        // Chart data
        var chart = SimResultsAnalyzer.BuildChartData(meta.Drivers);
        Assert.Equal(4, chart.MaxLap);
        Assert.Equal(2, chart.Series.Count);
        Assert.Equal(4, chart.Series[0].PositionPoints.Count);
        Assert.Equal(4, chart.Series[0].GapPoints.Count);

        // Class Split & CSV export
        Assert.Equal(2, meta.VehicleClasses!.Count);
        var gtOnly = SimResultsAnalyzer.FilterAndRankByClass(meta, "GT_2002");
        Assert.Single(gtOnly);
        Assert.Equal(1, gtOnly[0].Position);
        Assert.Equal("-", gtOnly[0].GapToLeaderFormatted);

        var standingsCsv = SimResultsCsvExporter.GenerateStandingsCsv(meta);
        Assert.Contains("Pos,Driver,Control,Car,Class", standingsCsv);
        Assert.Contains("Alper,Human,Williams FW24,F1_2002", standingsCsv);

        var lapsCsv = SimResultsCsvExporter.GenerateLapsCsv(meta);
        Assert.Contains("Driver,CarClass,Lap,Position,LapTime", lapsCsv);
        Assert.Contains("Alper,F1_2002,2,1,1:20.000", lapsCsv);
    }

    [Fact]
    public void ConsistencyMetric_IgnoresPitLapsAndOutliersOver21Seconds()
    {
        var laps = new List<RaceLapRecord>
        {
            new(1, 1, 80, 80.0, "1:20.000", null, null, null, "-", "-", "-", null, null, null, null, null, "", "", false),
            new(2, 1, 161, 81.0, "1:21.000", null, null, null, "-", "-", "-", null, null, null, null, null, "", "", false),
            new(3, 1, 242, 81.5, "1:21.500", null, null, null, "-", "-", "-", null, null, null, null, null, "", "", false),
            // Pit lap should be ignored
            new(4, 1, 342, 100.0, "1:40.000", null, null, null, "-", "-", "-", null, null, null, null, null, "", "", true),
            // Outlier > 21.0s slower than PB (80.0 + 25.0 = 105.0) should be ignored
            new(5, 1, 447, 105.0, "1:45.000", null, null, null, "-", "-", "-", null, null, null, null, null, "", "", false)
        };

        var consistency = SimResultsAnalyzer.ComputeConsistencySeconds(laps);
        Assert.NotNull(consistency);
        // Average of non-PB valid laps (81.0, 81.5) = 81.25; 81.25 - 80.0 = 1.25s
        Assert.Equal(1.25, consistency!.Value, 3);
    }

    [Fact]
    public void ParseContent_CorruptedPositionsAndMissingLaps_RepairsStandingsCorrectly()
    {
        const string xml = """
            <rFactorXML version="1.1">
              <RaceResults>
                <TrackVenue>Spa</TrackVenue>
                <Race>
                  <Driver>
                    <Name>Slower Driver</Name>
                    <Position>0</Position>
                    <Lap num="1">130.0</Lap>
                  </Driver>
                  <Driver>
                    <Name>Winner Driver</Name>
                    <Position>0</Position>
                    <FinishTime>250.0</FinishTime>
                    <Lap num="1">125.0</Lap>
                    <Lap num="2">125.0</Lap>
                  </Driver>
                </Race>
              </RaceResults>
            </rFactorXML>
            """;

        var meta = RaceLogParser.ParseContent(xml, "corrupted.xml");
        Assert.True(meta.IsValid);
        Assert.True(meta.PositionsRepaired);
        Assert.Equal(2, meta.Drivers.Count);

        Assert.Equal("Winner Driver", meta.Drivers[0].DriverName);
        Assert.Equal(1, meta.Drivers[0].Position);
        Assert.Equal(2, meta.Drivers[0].Laps);
        Assert.Equal("Finished Normally", meta.Drivers[0].Status);

        Assert.Equal("Slower Driver", meta.Drivers[1].DriverName);
        Assert.Equal(2, meta.Drivers[1].Position);
        Assert.Equal(1, meta.Drivers[1].Laps);
    }

    [Fact]
    public async Task ScanAndArchiveAsync_MissingSourceAndSavedLogsDirs_DoesNotCrash()
    {
        var missingSource = Path.Combine(_tempRoot, "NonExistent", "UserData", "LOG", "Results");
        var newSavedLogs = Path.Combine(_tempRoot, "BrandNewSavedLogs");

        using var service = new RaceLogArchiveService(newSavedLogs);
        var result = await service.ScanAndArchiveAsync(missingSource);

        Assert.Equal(0, result.ScannedFiles);
        Assert.Equal(0, result.NewlyArchived);
        Assert.True(Directory.Exists(newSavedLogs));
    }

    [Fact]
    public void ParseContent_RealRfactor1DtdHeaderWithEntityAndStream_ParsesSuccessfully()
    {
        const string xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <!DOCTYPE rF [
            <!ENTITY rFEnt "rFactor Entity">
            ]>
            <rFactorXML version="1.0">
            <RaceResults>
            <Setting>Race Weekend</Setting>
            <PlayerFile>Alperen KISI</PlayerFile>
            <DateTime>1798235041</DateTime>
            <TimeString>2026/12/26 00:44:01</TimeString>
            <Mod>F1_Challenge.rfm</Mod>
            <TrackVenue>F1 99-02 Bumpy</TrackVenue>
            <TrackCourse>Round 5 - Barcelona (Bumpy)</TrackCourse>
            <TrackEvent>04 Catalunya (99-02) [B]</TrackEvent>
            <GameVersion>1.255</GameVersion>
            <RaceLaps>10</RaceLaps>
            <Race>
            <DateTime>1798235058</DateTime>
            <TimeString>2026/12/26 00:44:18</TimeString>
            <Laps>10</Laps>
            <Stream>
            <Incident et="24.7">Jean Alesi(17) reported contact (0.10) with another vehicle Marc Gene(21)</Incident>
            <Score et="52.9">Jean Alesi(17) lap=0 point=1 t=41.736 et=52.867</Score>
            </Stream>
            <Driver>
            <Name>Alperen KISI</Name>
            <VehFile>2000_ARROWS18.VEH</VehFile>
            <CarType>F1 2000</CarType>
            <CarClass>F1 2000</CarClass>
            <CarNumber>18</CarNumber>
            <TeamName>Soft Compound</TeamName>
            <isPlayer>1</isPlayer>
            <GridPos>5</GridPos>
            <Position>1</Position>
            <Laps>2</Laps>
            <Pitstops>0</Pitstops>
            <BestLapTime>97.7274</BestLapTime>
            <FinishStatus>None</FinishStatus>
            <Lap num="1" p="1" et="11.1315" s1="42.7616" s2="28.1090" s3="35.1769" fuel="0.690">106.0475</Lap>
            <Lap num="2" p="1" et="117.1790" s1="35.5342" s2="27.8874" s3="34.3058" fuel="0.624">97.7274</Lap>
            </Driver>
            </Race>
            </RaceResults>
            </rFactorXML>
            """;

        var parsed = RaceLogParser.ParseContent(xml, "2026_12_26_00_56_00-29SR.xml");

        Assert.True(parsed.IsValid);
        Assert.Null(parsed.ParseWarning);
        Assert.Equal("F1 99-02 Bumpy", parsed.TrackVenue);
        Assert.Equal("Round 5 - Barcelona (Bumpy)", parsed.TrackCourse);
        Assert.Equal("Race", parsed.SessionType);
        Assert.Equal(1, parsed.DriverCount);
        Assert.NotNull(parsed.SessionDate);
        Assert.Equal(2026, parsed.SessionDate!.Value.Year);
        Assert.NotNull(parsed.StreamEvents);
        Assert.Single(parsed.StreamEvents!);
        Assert.Equal("Jean Alesi", parsed.StreamEvents![0].DriverName);
        Assert.True(parsed.Drivers[0].IsHuman);
        Assert.Equal("Classified", parsed.Drivers[0].Status);
    }

    [Fact]
    public async Task ScanAndArchiveAsync_AutoRepairsStaleInvalidIndexEntry()
    {
        var sourceDir = Path.Combine(_tempRoot, "UserData", "LOG", "Results");
        var savedLogsDir = Path.Combine(_tempRoot, "LauncherData", "SavedLogs");
        Directory.CreateDirectory(sourceDir);
        Directory.CreateDirectory(savedLogsDir);

        const string xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <!DOCTYPE rF [
            <!ENTITY rFEnt "rFactor Entity">
            ]>
            <rFactorXML version="1.0">
              <RaceResults>
                <TimeString>2026/12/26 00:44:18</TimeString>
                <TrackVenue>F1 99-02 Bumpy</TrackVenue>
                <TrackCourse>Albert Park</TrackCourse>
                <Race>
                  <Driver>
                    <Name>Mika Hakkinen</Name>
                    <Position>1</Position>
                    <Laps>5</Laps>
                    <BestLapTime>88.123</BestLapTime>
                    <FinishStatus>Finished Normally</FinishStatus>
                  </Driver>
                </Race>
              </RaceResults>
            </rFactorXML>
            """;

        var sourcePath = Path.Combine(sourceDir, "2026_12_26_00_44_18-10SR.xml");
        var archivedPath = Path.Combine(savedLogsDir, "2026-12-26_Session.xml");
        await File.WriteAllTextAsync(sourcePath, xml);
        await File.WriteAllTextAsync(archivedPath, xml);

        var bytes = await File.ReadAllBytesAsync(sourcePath);
        var sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();

        var staleIndex = new RaceLogArchiveIndex
        {
            Entries =
            [
                new RaceLogArchiveEntry(
                    Id: sha256[..12],
                    SessionDate: null,
                    TrackVenue: "",
                    TrackCourse: "",
                    TrackEvent: "",
                    SessionType: "Unknown",
                    DriverCount: 0,
                    OriginalFileName: "2026_12_26_00_44_18-10SR.xml",
                    ArchivedFileName: "2026-12-26_Session.xml",
                    ArchivedPath: archivedPath,
                    SourcePath: sourcePath,
                    Sha256: sha256,
                    ArchivedAtUtc: DateTimeOffset.UtcNow.AddDays(-1),
                    IsValid: false,
                    ParseWarning: "Malformed XML: For security reasons DTD is prohibited in this XML document.")
            ]
        };

        var indexJson = JsonSerializer.Serialize(staleIndex, new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });
        await File.WriteAllTextAsync(Path.Combine(savedLogsDir, "index.json"), indexJson);

        using var service = new RaceLogArchiveService(savedLogsDir);
        var scan = await service.ScanAndArchiveAsync(sourceDir);

        Assert.Equal(1, scan.ScannedFiles);
        Assert.Equal(1, scan.Repaired);
        Assert.Equal(0, scan.SkippedDuplicates);

        var entries = await service.GetArchivedLogsAsync();
        Assert.Single(entries);
        var repaired = entries[0];
        Assert.True(repaired.IsValid);
        Assert.Equal("F1 99-02 Bumpy", repaired.TrackVenue);
        Assert.Equal("Race", repaired.SessionType);
        Assert.Equal(1, repaired.DriverCount);
        Assert.NotNull(repaired.SessionDate);
        Assert.Null(repaired.ParseWarning);
    }

    [Fact]
    public async Task ParseFile_Windows1252EncodedDriverName_FallsBackGracefully()
    {
        var xmlPath = Path.Combine(_tempRoot, "win1252.xml");
        const string xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <!DOCTYPE rF [
            <!ENTITY rFEnt "rFactor Entity">
            ]>
            <rFactorXML version="1.0">
              <RaceResults>
                <TrackVenue>Hockenheim</TrackVenue>
                <Race>
                  <Driver>
                    <Name>Gábor Müller</Name>
                    <Position>1</Position>
                    <Laps>3</Laps>
                  </Driver>
                </Race>
              </RaceResults>
            </rFactorXML>
            """;

        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        var win1252Bytes = System.Text.Encoding.GetEncoding(1252).GetBytes(xml);
        await File.WriteAllBytesAsync(xmlPath, win1252Bytes);

        var parsed = RaceLogParser.ParseFile(xmlPath);

        Assert.True(parsed.IsValid);
        Assert.Equal(1, parsed.DriverCount);
        Assert.Equal("Gábor Müller", parsed.Drivers[0].DriverName);
    }
}
