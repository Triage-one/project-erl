using Rf1Launcher.Core.Dedicated;
using Rf1Launcher.Tests.TestSupport;
using Xunit;

namespace Rf1Launcher.Tests;

public sealed class RfactorConfigManagerTests
{
    [Fact]
    public void NonDestructivelyUpdates_MultiplayerIni_PlayerPlr_AndDedicatedIniTracks()
    {
        using var fixture = new MockGameFixture();
        var manager = new RfactorConfigManager();

        var mpPath = Path.Combine(fixture.GameDir, "UserData", "TestDriver", "Multiplayer.ini");
        File.WriteAllText(mpPath,
            "// Keep this header comment\r\n" +
            "Net Connection Type=\"6\" // inline comment\r\n" +
            "Join Password=\"oldpass\"\r\n" +
            "Max MP Players=\"16\"\r\n");

        var plrPath = Path.Combine(fixture.GameDir, "UserData", "TestDriver", "TestDriver.plr");
        File.WriteAllText(plrPath,
            "// Player PLR comment\r\n" +
            "Practice1 Time=\"15\"\r\n" +
            "MULTI Failure Rate=\"0\"\r\n" +
            "MULTI Tire Wear Multiplier=\"2\"\r\n");

        var dedicatedPath = Path.Combine(fixture.GameDir, "UserData", "TestDriver", "DedicatedF1_Challenge.ini");
        File.WriteAllText(dedicatedPath,
            "[SETTINGS]\r\n" +
            "MaxClients=16\r\n" +
            "[TRACKS]\r\n" +
            "OldTrack\r\n" +
            "[OTHER]\r\n" +
            "KeepMe=true\r\n");

        manager.UpdateMultiplayerIni(fixture.GameDir, "TestDriver", joinPassword: "rot-password-1", maxMpPlayers: 22);
        manager.UpdatePlayerPlr(fixture.GameDir, "TestDriver", recordReplays: true, multiFailureRate: 1, multiTireWearMultiplier: 1);
        manager.UpdateDedicatedIni(fixture.GameDir, "TestDriver", "F1_Challenge", maxClients: 22, tracks: ["Melbourne", "Sepang"]);

        var mpText = File.ReadAllText(mpPath);
        Assert.Contains("// Keep this header comment", mpText);
        Assert.Contains("Net Connection Type=\"6\" // inline comment", mpText);
        Assert.Contains("Join Password=\"rot-password-1\"", mpText);
        Assert.Contains("Max MP Players=\"22\"", mpText);

        var plrText = File.ReadAllText(plrPath);
        Assert.Contains("// Player PLR comment", plrText);
        Assert.Contains("Practice1 Time=\"15\"", plrText);
        Assert.Contains("MULTI Failure Rate=\"1\"", plrText);
        Assert.Contains("MULTI Tire Wear Multiplier=\"1\"", plrText);
        Assert.Contains("Record Replays=\"1\"", plrText);

        var dedText = File.ReadAllText(dedicatedPath);
        Assert.Contains("MaxClients=22", dedText);
        Assert.Contains("Melbourne", dedText);
        Assert.Contains("Sepang", dedText);
        Assert.DoesNotContain("OldTrack", dedText);
        Assert.Contains("[OTHER]", dedText);
        Assert.Contains("KeepMe=true", dedText);
    }

    [Fact]
    public void UpdateKeyValueLines_SectionAware_DoesNotAppendIntoTracksSectionOfDedicatedIni()
    {
        using var fixture = new MockGameFixture();
        var manager = new RfactorConfigManager();

        var dedicatedPath = Path.Combine(fixture.GameDir, "UserData", "TestDriver", "DedicatedF1_Challenge.ini");
        File.WriteAllText(dedicatedPath,
            "[SETTINGS]\r\n" +
            "MaxClients=16\r\n" +
            "\r\n" +
            "[TRACKS]\r\n" +
            "Melbourne\r\n" +
            "Sepang\r\n");

        manager.UpdateKeyValueLines(
            dedicatedPath,
            new Dictionary<string, string>
            {
                ["MaxClients"] = "24",
                ["RaceLaps"] = "15"
            },
            quoteValues: false,
            targetSection: "[SETTINGS]");

        var lines = File.ReadAllLines(dedicatedPath);
        var settingsIdx = Array.FindIndex(lines, l => l.Trim() == "[SETTINGS]");
        var tracksIdx = Array.FindIndex(lines, l => l.Trim() == "[TRACKS]");
        var raceLapsIdx = Array.FindIndex(lines, l => l.Trim() == "RaceLaps=15");
        var maxClientsIdx = Array.FindIndex(lines, l => l.Trim() == "MaxClients=24");

        Assert.True(settingsIdx >= 0);
        Assert.True(tracksIdx > settingsIdx);
        Assert.InRange(maxClientsIdx, settingsIdx + 1, tracksIdx - 1);
        Assert.InRange(raceLapsIdx, settingsIdx + 1, tracksIdx - 1);

        var tracksSectionLines = lines.Skip(tracksIdx + 1).Where(l => !string.IsNullOrWhiteSpace(l)).ToArray();
        Assert.Equal(["Melbourne", "Sepang"], tracksSectionLines);
    }

    [Fact]
    public void ReadAndUpdate_HandlesDoubleSlashInsideQuotedValues_WithoutCorruptingTrailingComments()
    {
        using var fixture = new MockGameFixture();
        var manager = new RfactorConfigManager();

        var iniPath = Path.Combine(fixture.GameDir, "UserData", "TestDriver", "Multiplayer.ini");
        File.WriteAllText(iniPath,
            "[ Multiplayer Server Options ]\r\n" +
            "Server URL=\"http://league.example.com/rf1\" // league homepage\r\n" +
            "Join Password=\"p//ss\" // server join password\r\n");

        var values = manager.ReadIniValues(iniPath);
        Assert.Equal("http://league.example.com/rf1", values["Server URL"]);
        Assert.Equal("p//ss", values["Join Password"]);

        manager.UpdateKeyValueLines(
            iniPath,
            new Dictionary<string, string>
            {
                ["Server URL"] = "https://new.example.com/rf1",
                ["Join Password"] = "new//pass"
            },
            quoteValues: true,
            targetSection: "[ Multiplayer Server Options ]");

        var updatedText = File.ReadAllText(iniPath);
        Assert.Contains("Server URL=\"https://new.example.com/rf1\" // league homepage", updatedText);
        Assert.Contains("Join Password=\"new//pass\" // server join password", updatedText);

        var reRead = manager.ReadIniValues(iniPath);
        Assert.Equal("https://new.example.com/rf1", reRead["Server URL"]);
        Assert.Equal("new//pass", reRead["Join Password"]);
    }

    [Fact]
    public void UpdateMultiplayerIni_And_UpdatePlayerPlr_WriteExactRf1KeysInExpectedSections()
    {
        using var fixture = new MockGameFixture();
        var manager = new RfactorConfigManager();

        var mpPath = Path.Combine(fixture.GameDir, "UserData", "TestDriver", "Multiplayer.ini");
        File.WriteAllText(mpPath,
            "[ Multiplayer General Options ]\r\n" +
            "Port Start=\"34397\"\r\n" +
            "Query Port Start=\"34297\"\r\n" +
            "\r\n" +
            "[ Multiplayer Server Options ]\r\n" +
            "Join Password=\"old\"\r\n" +
            "Max MP Players=\"16\"\r\n");

        var plrPath = Path.Combine(fixture.GameDir, "UserData", "TestDriver", "TestDriver.plr");
        File.WriteAllText(plrPath,
            "[ DRIVER ]\r\n" +
            "Game Description=\"OldMod.rfm\"\r\n" +
            "\r\n" +
            "[ Mechanical Failures ]\r\n" +
            "MULTI Failure Rate=\"0\"\r\n" +
            "\r\n" +
            "[ Game Options ]\r\n" +
            "Record Replays=\"0\"\r\n" +
            "MULTI Tire Wear Multiplier=\"1\"\r\n");

        manager.UpdateMultiplayerIni(
            fixture.GameDir,
            "TestDriver",
            joinPassword: "LeaguePass2026",
            maxMpPlayers: 26,
            portStart: 34400,
            queryPortStart: 34300,
            practice1Time: 45,
            qualifyingTime: 20);

        manager.UpdatePlayerPlr(
            fixture.GameDir,
            "TestDriver",
            recordReplays: true,
            multiFailureRate: 1,
            multiTireWearMultiplier: 2,
            multiFuelUsageMultiplier: 3,
            gameDescription: "F1_Challenge_99_02.rfm",
            multiRaceLaps: 25);

        var mpText = File.ReadAllText(mpPath);
        Assert.Contains("Port Start=\"34400\"", mpText);
        Assert.Contains("Query Port Start=\"34300\"", mpText);
        Assert.Contains("Join Password=\"LeaguePass2026\"", mpText);
        Assert.Contains("Max MP Players=\"26\"", mpText);
        Assert.Contains("Practice 1 Time=\"45\"", mpText);
        Assert.Contains("Qualifying Time=\"20\"", mpText);

        var plrText = File.ReadAllText(plrPath);
        Assert.Contains("Game Description=\"F1_Challenge_99_02.rfm\"", plrText);
        Assert.Contains("MULTI Failure Rate=\"1\"", plrText);
        Assert.Contains("Record Replays=\"1\"", plrText);
        Assert.Contains("MULTI Tire Wear Multiplier=\"2\"", plrText);
        Assert.Contains("MULTI Fuel Consumption Multiplier=\"3\"", plrText);
        Assert.DoesNotContain("MULTI Fuel Usage Multiplier", plrText);
        Assert.Contains("MULTI Race Laps=\"25\"", plrText);

        // Verify section placement in PLR
        var plrLines = File.ReadAllLines(plrPath);
        var driverIdx = Array.FindIndex(plrLines, l => l.Trim() == "[ DRIVER ]");
        var mechIdx = Array.FindIndex(plrLines, l => l.Trim() == "[ Mechanical Failures ]");
        var gameIdx = Array.FindIndex(plrLines, l => l.Trim() == "[ Game Options ]");
        var gameDescIdx = Array.FindIndex(plrLines, l => l.Contains("Game Description=\"F1_Challenge_99_02.rfm\""));
        var fuelIdx = Array.FindIndex(plrLines, l => l.Contains("MULTI Fuel Consumption Multiplier=\"3\""));
        var lapsIdx = Array.FindIndex(plrLines, l => l.Contains("MULTI Race Laps=\"25\""));

        Assert.InRange(gameDescIdx, driverIdx + 1, mechIdx - 1);
        Assert.True(fuelIdx > gameIdx);
        Assert.True(lapsIdx > gameIdx);
    }

    [Fact]
    public void UpdateConfigIni_SetsLanguagesFileAndWindowedModeUnquotedUnderComponents()
    {
        using var fixture = new MockGameFixture();
        var manager = new RfactorConfigManager();

        var configPath = Path.Combine(fixture.GameDir, "Config.ini");
        File.WriteAllText(configPath,
            "[COMPONENTS]\r\n" +
            "LanguagesFile=English-USA.dic\r\n" +
            "WindowedMode=0\r\n" +
            "MusicDir=MUSIC\\\r\n" +
            "\r\n" +
            "[VIDEOCARD]\r\n" +
            "VideoResW=1920\r\n");

        manager.UpdateConfigIni(fixture.GameDir, languagesFile: "Turkish.dic", windowedMode: 1);

        var configLines = File.ReadAllLines(configPath);
        var componentsIdx = Array.FindIndex(configLines, l => l.Trim() == "[COMPONENTS]");
        var videoIdx = Array.FindIndex(configLines, l => l.Trim() == "[VIDEOCARD]");
        var langIdx = Array.FindIndex(configLines, l => l.Trim() == "LanguagesFile=Turkish.dic");
        var winIdx = Array.FindIndex(configLines, l => l.Trim() == "WindowedMode=1");

        Assert.True(componentsIdx >= 0);
        Assert.True(videoIdx > componentsIdx);
        Assert.InRange(langIdx, componentsIdx + 1, videoIdx - 1);
        Assert.InRange(winIdx, componentsIdx + 1, videoIdx - 1);

        var configText = File.ReadAllText(configPath);
        Assert.DoesNotContain("LanguagesFile=\"Turkish.dic\"", configText);
        Assert.DoesNotContain("WindowedMode=\"1\"", configText);
        Assert.Contains("MusicDir=MUSIC\\", configText);
        Assert.Contains("VideoResW=1920", configText);
    }
}
