using Rf1Launcher.Core.Dedicated;
using Rf1Launcher.Core.Profiles;
using Rf1Launcher.Tests.TestSupport;
using Xunit;

namespace Rf1Launcher.Tests;

public sealed class DriverProfileServiceTests
{
    [Fact]
    public void CreateProfile_AllSixPresets_CreatesValidPlayableProfilesWithExpectedGraphicTiers()
    {
        using var fixture = new MockGameFixture();
        var service = new DriverProfileService();
        var configManager = new RfactorConfigManager();

        var results = new Dictionary<DriverProfilePreset, IReadOnlyDictionary<string, string>>();

        foreach (var preset in Enum.GetValues<DriverProfilePreset>())
        {
            var driverName = $"Driver_{preset}";
            var result = service.CreateProfile(fixture.GameDir, driverName, preset);

            Assert.Equal(driverName, result.ProfileName);
            Assert.Equal(preset, result.Preset);
            Assert.False(result.WasImported);
            Assert.False(result.OverwroteExisting);
            Assert.NotNull(result.ConfigRecommendation);
            Assert.True(File.Exists(result.PlrFilePath));
            Assert.True(File.Exists(result.ControllerIniPath));
            Assert.True(File.Exists(result.MultiplayerIniPath));

            // Verify no UTF-8 BOM and CRLF line endings
            var plrBytes = File.ReadAllBytes(result.PlrFilePath);
            Assert.False(plrBytes.Length >= 3 && plrBytes[0] == 0xEF && plrBytes[1] == 0xBB && plrBytes[2] == 0xBF);
            var plrText = File.ReadAllText(result.PlrFilePath);
            Assert.Contains("\r\n", plrText);
            Assert.Contains("[ DRIVER ]", plrText);
            Assert.Contains("[ Graphic Options ]", plrText);
            Assert.Contains("[ Sound Options ]", plrText);
            Assert.Contains("[ Game Options ]", plrText);

            // Verify inline comment preservation on overridden graphic lines
            Assert.Contains("// Texture Filtering level:", plrText);
            Assert.Contains("// 0=Off, 1=Center and Side, 2=Center only", plrText);

            var validation = service.ValidatePlrFile(result.PlrFilePath);
            Assert.True(validation.IsValid);
            Assert.False(validation.IsStub);

            results[preset] = configManager.ReadIniValues(result.PlrFilePath);
        }

        // Verify Lowest (Max FPS)
        Assert.Equal("0", results[DriverProfilePreset.Lowest]["Track Detail"]);
        Assert.Equal("0", results[DriverProfilePreset.Lowest]["Player Detail"]);
        Assert.Equal("0", results[DriverProfilePreset.Lowest]["Opponent Detail"]);
        Assert.Equal("0", results[DriverProfilePreset.Lowest]["Texture Detail"]);
        Assert.Equal("0", results[DriverProfilePreset.Lowest]["Texture Filter"]);
        Assert.Equal("0", results[DriverProfilePreset.Lowest]["Shadows"]);
        Assert.Equal("0", results[DriverProfilePreset.Lowest]["Rearview"]);
        Assert.Equal("10", results[DriverProfilePreset.Lowest]["Max Visible Vehicles"]);
        Assert.Equal("16", results[DriverProfilePreset.Lowest]["Maximum Effects"]);
        Assert.Equal("0", results[DriverProfilePreset.Lowest]["Sound Detail"]);

        // Verify Low
        Assert.Equal("1", results[DriverProfilePreset.Low]["Track Detail"]);
        Assert.Equal("1", results[DriverProfilePreset.Low]["Texture Filter"]);
        Assert.Equal("1", results[DriverProfilePreset.Low]["Shadows"]);
        Assert.Equal("14", results[DriverProfilePreset.Low]["Max Visible Vehicles"]);
        Assert.Equal("24", results[DriverProfilePreset.Low]["Maximum Effects"]);

        // Verify Medium
        Assert.Equal("2", results[DriverProfilePreset.Medium]["Track Detail"]);
        Assert.Equal("2", results[DriverProfilePreset.Medium]["Texture Filter"]);
        Assert.Equal("2", results[DriverProfilePreset.Medium]["Shadows"]);
        Assert.Equal("18", results[DriverProfilePreset.Medium]["Max Visible Vehicles"]);
        Assert.Equal("32", results[DriverProfilePreset.Medium]["Maximum Effects"]);

        // Verify High
        Assert.Equal("3", results[DriverProfilePreset.High]["Track Detail"]);
        Assert.Equal("4", results[DriverProfilePreset.High]["Texture Filter"]);
        Assert.Equal("3", results[DriverProfilePreset.High]["Shadows"]);
        Assert.Equal("22", results[DriverProfilePreset.High]["Max Visible Vehicles"]);
        Assert.Equal("1", results[DriverProfilePreset.High]["Rearview Particles"]);

        // Verify Ultra
        Assert.Equal("3", results[DriverProfilePreset.Ultra]["Track Detail"]);
        Assert.Equal("3", results[DriverProfilePreset.Ultra]["Opponent Detail"]);
        Assert.Equal("5", results[DriverProfilePreset.Ultra]["Texture Filter"]);
        Assert.Equal("4", results[DriverProfilePreset.Ultra]["Shadows"]);
        Assert.Equal("3", results[DriverProfilePreset.Ultra]["Shadow Blur"]);
        Assert.Equal("2", results[DriverProfilePreset.Ultra]["Pitcrew Detail"]);
        Assert.Equal("24", results[DriverProfilePreset.Ultra]["Max Visible Vehicles"]);
        Assert.Equal("1", results[DriverProfilePreset.Ultra]["Rearview"]);
        Assert.Equal("0", results[DriverProfilePreset.Ultra]["Compressed Textures"]);
        Assert.Equal("64", results[DriverProfilePreset.Ultra]["Maximum Effects"]);

        // Verify AlperenKisiDefaults preserves authentic reference profile settings
        var ak = results[DriverProfilePreset.AlperenKisiDefaults];
        Assert.Equal("3", ak["Track Detail"]);
        Assert.Equal("3", ak["Player Detail"]);
        Assert.Equal("2", ak["Opponent Detail"]);
        Assert.Equal("3", ak["Texture Detail"]);
        Assert.Equal("5", ak["Texture Filter"]);
        Assert.Equal("4", ak["Shadows"]);
        Assert.Equal("1", ak["Shadow Blur"]);
        Assert.Equal("0", ak["Pitcrew Detail"]);
        Assert.Equal("4", ak["Special FX"]);
        Assert.Equal("20", ak["Max Visible Vehicles"]);
        Assert.Equal("120", ak["Auto Detail Framerate"]);
        Assert.Equal("2", ak["Rearview"]);
        Assert.Equal("34", ak["Vertical FOV Angle"]);
        Assert.Equal("7", ak["HUD"]);
        Assert.Equal("3", ak["Throttle Control"]);
        Assert.Equal("1", ak["Auto Clutch"]);
        Assert.Equal("1", ak["Auto Blip"]);
        Assert.Equal("0.47586", ak["SoundFX Volume"]);
        Assert.Equal("0.47586", ak["Engine Volume"]);
        Assert.Equal("F1_Challenge.rfm", ak["Game Description"]);
    }

    [Fact]
    public void CreateProfile_PrivacySanitization_StripsPersonalNamesPasswordsIpsAndReferenceUniqueId()
    {
        using var fixture = new MockGameFixture();
        var service = new DriverProfileService();
        var configManager = new RfactorConfigManager();

        var first = service.CreateProfile(fixture.GameDir, "Can Demir", DriverProfilePreset.AlperenKisiDefaults);
        var second = service.CreateProfile(fixture.GameDir, "Ece Yilmaz", DriverProfilePreset.AlperenKisiDefaults);

        foreach (var filePath in first.WrittenFiles)
        {
            var content = File.ReadAllText(filePath);
            Assert.DoesNotContain("Alperen", content, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("26.104.144.113", content, StringComparison.Ordinal);
            Assert.DoesNotContain("MERHABA MILLET", content, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("-13825", content, StringComparison.Ordinal);
            Assert.DoesNotContain("C:\\Users\\", content, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("D:\\Programlar\\", content, StringComparison.OrdinalIgnoreCase);
        }

        var plrValues = configManager.ReadIniValues(first.PlrFilePath);
        Assert.Equal(string.Empty, plrValues["RaceCast Email"]);
        Assert.Equal(string.Empty, plrValues["RaceCast Password"]);
        Assert.NotEqual("0", plrValues["Unique ID"]);
        Assert.NotEqual("-13825", plrValues["Unique ID"]);

        var secondPlrValues = configManager.ReadIniValues(second.PlrFilePath);
        Assert.NotEqual(plrValues["Unique ID"], secondPlrValues["Unique ID"]);

        var mpValues = configManager.ReadIniValues(first.MultiplayerIniPath);
        Assert.Equal(string.Empty, mpValues["Default IP Address"]);
        Assert.Equal("Can Demir", mpValues["Lobby Chat Nickname"]);
        Assert.Equal("Can Demir", mpValues["Default Game Name"]);
        Assert.Equal(string.Empty, mpValues["SuperAdminPassword"]);
        Assert.Equal(string.Empty, mpValues["Admin Password"]);
        Assert.Equal(string.Empty, mpValues["Join Password"]);
        Assert.Equal(string.Empty, mpValues["MOTD"]);
    }

    [Fact]
    public void CreateProfile_WorksInCleanGameDirWithoutExistingUserData_AndNormalizesGameDescription()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "Rf1ProfileClean_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var service = new DriverProfileService();
            var configManager = new RfactorConfigManager();

            var result = service.CreateProfile(
                tempDir,
                "  Mehmet Kaya  ",
                DriverProfilePreset.Medium,
                overwrite: false,
                gameDescription: "F1_Challenge_99_02");

            Assert.Equal("Mehmet Kaya", result.ProfileName);
            Assert.True(File.Exists(result.PlrFilePath));
            Assert.True(File.Exists(result.ControllerIniPath));
            Assert.True(File.Exists(result.MultiplayerIniPath));

            var plrValues = configManager.ReadIniValues(result.PlrFilePath);
            Assert.Equal("F1_Challenge_99_02.rfm", plrValues["Game Description"]);
            Assert.Equal("F1_Challenge_99_02.rfm", plrValues["Save Game Description"]);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void CreateProfile_ExistingProfile_ThrowsUnlessOverwriteTrue()
    {
        using var fixture = new MockGameFixture();
        var service = new DriverProfileService();
        var configManager = new RfactorConfigManager();

        service.CreateProfile(fixture.GameDir, "Kemal Sunal", DriverProfilePreset.Lowest);

        Assert.Throws<InvalidOperationException>(() =>
            service.CreateProfile(fixture.GameDir, "Kemal Sunal", DriverProfilePreset.Ultra, overwrite: false));

        var overwritten = service.CreateProfile(fixture.GameDir, "Kemal Sunal", DriverProfilePreset.Ultra, overwrite: true);
        Assert.True(overwritten.OverwroteExisting);

        var values = configManager.ReadIniValues(overwritten.PlrFilePath);
        Assert.Equal("4", values["Shadows"]);
        Assert.Equal("24", values["Max Visible Vehicles"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("../Evil")]
    [InlineData("..\\Evil")]
    [InlineData("foo/bar")]
    [InlineData("foo\\bar")]
    [InlineData("C:Drive")]
    [InlineData("CON")]
    [InlineData("nul")]
    [InlineData("COM1")]
    [InlineData("LPT9")]
    [InlineData("LOG")]
    [InlineData("Controller")]
    [InlineData("ScreenShots")]
    [InlineData("TrailingDot.")]
    [InlineData("Bad\"Quote")]
    [InlineData("Bad<Char")]
    [InlineData("Bad|Pipe")]
    [InlineData("NameWith..DoubleDot")]
    public void CreateProfile_InvalidOrTraversalDriverNames_AreRejected(string invalidName)
    {
        using var fixture = new MockGameFixture();
        var service = new DriverProfileService();

        Assert.False(DriverProfileService.TryValidateDriverName(invalidName, out _, out var err));
        Assert.False(string.IsNullOrWhiteSpace(err));

        Assert.Throws<ArgumentException>(() =>
            service.CreateProfile(fixture.GameDir, invalidName, DriverProfilePreset.Medium));
    }

    [Fact]
    public void CreateProfile_ExceedingMaxLength_IsRejected()
    {
        using var fixture = new MockGameFixture();
        var service = new DriverProfileService();
        var tooLong = new string('A', DriverProfileService.MaxDriverNameLength + 1);

        Assert.Throws<ArgumentException>(() =>
            service.CreateProfile(fixture.GameDir, tooLong, DriverProfilePreset.Medium));
    }

    [Fact]
    public void ImportExistingProfile_FromStandalonePlrFile_ImportsRenamesSanitizesAndGeneratesCompanions()
    {
        using var fixture = new MockGameFixture();
        var service = new DriverProfileService();
        var configManager = new RfactorConfigManager();

        var externalDir = Path.Combine(fixture.RootDir, "ExternalBackup");
        Directory.CreateDirectory(externalDir);
        var sourcePlr = Path.Combine(externalDir, "OldDriver.plr");
        File.WriteAllText(sourcePlr,
            "// External rFactor profile\r\n" +
            "[ DRIVER ]\r\n" +
            "Name=\"OldDriver\"\r\n" +
            "Nickname=\"OldNick\"\r\n" +
            "RaceCast Password=\"my-secret-pw\"\r\n" +
            "Game Description=\"F1_Challenge.rfm\"\r\n" +
            "Unique ID=\"-13825\"\r\n" +
            "\r\n" +
            "[ Graphic Options ]\r\n" +
            "Track Detail=\"2\"\r\n" +
            "Shadows=\"3\"\r\n" +
            "Max Visible Vehicles=\"19\"\r\n");

        var imported = service.ImportExistingProfile(
            fixture.GameDir,
            sourcePlr,
            targetProfileName: "Yeni Surucu");

        Assert.Equal("Yeni Surucu", imported.ProfileName);
        Assert.True(imported.WasImported);
        Assert.Null(imported.Preset);
        Assert.True(File.Exists(imported.PlrFilePath));
        Assert.True(File.Exists(imported.ControllerIniPath));
        Assert.True(File.Exists(imported.MultiplayerIniPath));
        Assert.True(imported.Warnings.Count >= 2);

        var plrValues = configManager.ReadIniValues(imported.PlrFilePath);
        Assert.Equal("Yeni Surucu", plrValues["Name"]);
        Assert.Equal("Yeni Surucu", plrValues["Nickname"]);
        Assert.Equal(string.Empty, plrValues["RaceCast Password"]);
        Assert.Equal("19", plrValues["Max Visible Vehicles"]);
        Assert.NotEqual("-13825", plrValues["Unique ID"]);

        var mpValues = configManager.ReadIniValues(imported.MultiplayerIniPath);
        Assert.Equal("Yeni Surucu", mpValues["Lobby Chat Nickname"]);
        Assert.Equal(string.Empty, mpValues["Admin Password"]);
    }

    [Fact]
    public void ImportExistingProfile_FromDirectory_CopiesSetupsCchControllerAndMultiplayerAndSkipsUnsafeFiles()
    {
        using var fixture = new MockGameFixture();
        var service = new DriverProfileService();
        var configManager = new RfactorConfigManager();

        var sourceDir = Path.Combine(fixture.RootDir, "BackupFolder", "OldPro");
        Directory.CreateDirectory(Path.Combine(sourceDir, "Settings", "2001_Barcelona"));

        // Seed a full valid PLR via CreateProfile in a temp staging game dir or write valid PLR
        File.WriteAllText(Path.Combine(sourceDir, "OldPro.plr"),
            "[ DRIVER ]\r\n" +
            "Name=\"OldPro\"\r\n" +
            "Nickname=\"OldPro\"\r\n" +
            "Game Description=\"F1_Challenge.rfm\"\r\n" +
            "\r\n" +
            "[ Graphic Options ]\r\n" +
            "Track Detail=\"3\"\r\n" +
            "Player Detail=\"3\"\r\n" +
            "Shadows=\"4\"\r\n");

        File.WriteAllText(Path.Combine(sourceDir, "Controller.ini"),
            "[CONTROLS]\r\n[ Basic Controls ]\r\nBasic Controls=\"1\"\r\n");

        File.WriteAllText(Path.Combine(sourceDir, "Multiplayer.ini"),
            "[MULTIPLAYER]\r\n" +
            "[ Multiplayer General Options ]\r\n" +
            "Port Start=\"34500\"\r\n" +
            "Lobby Chat Nickname=\"OldPro\"\r\n" +
            "\r\n" +
            "[ Multiplayer Server Options ]\r\n" +
            "Default Game Name=\"OldPro\"\r\n" +
            "Admin Password=\"topsecret\"\r\n" +
            "Join Password=\"roompass\"\r\n");

        File.WriteAllText(Path.Combine(sourceDir, "F1_Challenge.cch"), "CareerSeason=1\r\n");
        File.WriteAllText(Path.Combine(sourceDir, "FavoriteAndFixedSetups.gal"), "setup-index\r\n");
        File.WriteAllText(Path.Combine(sourceDir, "DedicatedF1_Challenge.ini"), "[SETTINGS]\r\nMaxClients=22\r\n");
        File.WriteAllText(Path.Combine(sourceDir, "Settings", "2001_Barcelona", "quali.svm"), "FrontWing=18\r\n");
        File.WriteAllText(Path.Combine(sourceDir, "malicious.exe"), "not-allowed");
        File.WriteAllText(Path.Combine(sourceDir, "Settings", "2001_Barcelona", "dropper.bat"), "@echo off");

        var imported = service.ImportExistingProfile(
            fixture.GameDir,
            sourceDir,
            targetProfileName: "ImportedPro");

        Assert.Equal("ImportedPro", imported.ProfileName);
        Assert.Empty(imported.Warnings);
        Assert.True(File.Exists(Path.Combine(imported.ProfileDirectory, "ImportedPro.plr")));
        Assert.True(File.Exists(Path.Combine(imported.ProfileDirectory, "Controller.ini")));
        Assert.True(File.Exists(Path.Combine(imported.ProfileDirectory, "Multiplayer.ini")));
        Assert.True(File.Exists(Path.Combine(imported.ProfileDirectory, "F1_Challenge.cch")));
        Assert.True(File.Exists(Path.Combine(imported.ProfileDirectory, "FavoriteAndFixedSetups.gal")));
        Assert.True(File.Exists(Path.Combine(imported.ProfileDirectory, "DedicatedF1_Challenge.ini")));
        Assert.True(File.Exists(Path.Combine(imported.ProfileDirectory, "Settings", "2001_Barcelona", "quali.svm")));

        // Unsafe files must not be copied
        Assert.False(File.Exists(Path.Combine(imported.ProfileDirectory, "malicious.exe")));
        Assert.False(File.Exists(Path.Combine(imported.ProfileDirectory, "Settings", "2001_Barcelona", "dropper.bat")));

        var controllerValues = configManager.ReadIniValues(imported.ControllerIniPath);
        Assert.Equal("1", controllerValues["Basic Controls"]);

        var mpValues = configManager.ReadIniValues(imported.MultiplayerIniPath);
        Assert.Equal("34500", mpValues["Port Start"]);
        Assert.Equal("ImportedPro", mpValues["Lobby Chat Nickname"]);
        Assert.Equal("ImportedPro", mpValues["Default Game Name"]);
        Assert.Equal(string.Empty, mpValues["Admin Password"]);
        Assert.Equal(string.Empty, mpValues["Join Password"]);
    }

    [Fact]
    public void ImportExistingProfile_RejectsCorruptEmptyStubNonPlrAndPathTraversal()
    {
        using var fixture = new MockGameFixture();
        var service = new DriverProfileService();
        var badDir = Path.Combine(fixture.RootDir, "BadInputs");
        Directory.CreateDirectory(badDir);

        // 1. Missing source
        Assert.Throws<FileNotFoundException>(() =>
            service.ImportExistingProfile(fixture.GameDir, Path.Combine(badDir, "DoesNotExist.plr")));

        // 2. Non-.plr file
        var txtPath = Path.Combine(badDir, "notes.txt");
        File.WriteAllText(txtPath, "[ DRIVER ]\r\nGame Description=\"F1_Challenge.rfm\"\r\n");
        Assert.Throws<InvalidDataException>(() =>
            service.ImportExistingProfile(fixture.GameDir, txtPath));

        // 3. Empty .plr
        var emptyPlr = Path.Combine(badDir, "Empty.plr");
        File.WriteAllBytes(emptyPlr, Array.Empty<byte>());
        Assert.Throws<InvalidDataException>(() =>
            service.ImportExistingProfile(fixture.GameDir, emptyPlr));

        // 4. Binary / NUL-byte corrupt .plr
        var corruptPlr = Path.Combine(badDir, "Corrupt.plr");
        File.WriteAllBytes(corruptPlr, [0x4D, 0x5A, 0x00, 0x01, 0x02, 0x03]);
        Assert.Throws<InvalidDataException>(() =>
            service.ImportExistingProfile(fixture.GameDir, corruptPlr));

        // 5. Headerless stub .plr (like MockGameFixture's 3-line TestDriver.plr)
        var stubNoSections = Path.Combine(fixture.GameDir, "UserData", "TestDriver", "TestDriver.plr");
        Assert.Throws<InvalidDataException>(() =>
            service.ImportExistingProfile(fixture.GameDir, stubNoSections, targetProfileName: "FromStub"));

        // 6. 2-line stub with [ DRIVER ] but too few keys
        var tinyStub = Path.Combine(badDir, "TinyStub.plr");
        File.WriteAllText(tinyStub, "[ DRIVER ]\r\nGame Description=\"F1_Challenge.rfm\"\r\n");
        Assert.Throws<InvalidDataException>(() =>
            service.ImportExistingProfile(fixture.GameDir, tinyStub));

        // 7. Directory with no .plr
        var emptyFolder = Path.Combine(badDir, "NoPlrHere");
        Directory.CreateDirectory(emptyFolder);
        Assert.Throws<InvalidDataException>(() =>
            service.ImportExistingProfile(fixture.GameDir, emptyFolder));

        // 8. Valid source but path-traversal targetProfileName
        var validSource = service.CreateProfile(fixture.GameDir, "ValidSource", DriverProfilePreset.Low).PlrFilePath;
        Assert.Throws<ArgumentException>(() =>
            service.ImportExistingProfile(fixture.GameDir, validSource, targetProfileName: "../Escaped"));
    }

    [Fact]
    public void ListProfiles_DistinguishesValidFullProfilesFromStubAndCorruptProfiles()
    {
        using var fixture = new MockGameFixture();
        var service = new DriverProfileService();

        // Full valid profile created by service
        var fullResult = service.CreateProfile(fixture.GameDir, "Arda Turan", DriverProfilePreset.High);
        Directory.CreateDirectory(Path.Combine(fullResult.ProfileDirectory, "Settings", "Monza"));
        File.WriteAllText(Path.Combine(fullResult.ProfileDirectory, "Settings", "Monza", "race.svm"), "Wing=10\r\n");

        // Corrupt binary profile
        var corruptDir = Path.Combine(fixture.GameDir, "UserData", "CorruptDriver");
        Directory.CreateDirectory(corruptDir);
        File.WriteAllBytes(Path.Combine(corruptDir, "CorruptDriver.plr"), [0x00, 0xFF, 0xFE]);

        // Reserved rFactor UserData folders that must be ignored
        Directory.CreateDirectory(Path.Combine(fixture.GameDir, "UserData", "LOG"));
        Directory.CreateDirectory(Path.Combine(fixture.GameDir, "UserData", "Controller"));

        var profiles = service.ListProfiles(fixture.GameDir);

        Assert.Equal(3, profiles.Count);

        var arda = Assert.Single(profiles, p => p.ProfileName == "Arda Turan");
        Assert.True(arda.IsValid);
        Assert.False(arda.IsStub);
        Assert.True(arda.HasControllerIni);
        Assert.True(arda.HasMultiplayerIni);
        Assert.True(arda.HasSetups);
        Assert.Equal("F1_Challenge.rfm", arda.GameDescription);
        Assert.Null(arda.ValidationIssue);

        // TestDriver from MockGameFixture is a 3-line stub
        var stub = Assert.Single(profiles, p => p.ProfileName == "TestDriver");
        Assert.False(stub.IsValid);
        Assert.True(stub.IsStub);
        Assert.NotNull(stub.ValidationIssue);

        var corrupt = Assert.Single(profiles, p => p.ProfileName == "CorruptDriver");
        Assert.False(corrupt.IsValid);
        Assert.False(corrupt.IsStub);
        Assert.NotNull(corrupt.ValidationIssue);
    }

    [Fact]
    public void RoundTrip_CompatibleWithRfactorConfigManagerDiscoverReadAndUpdate()
    {
        using var fixture = new MockGameFixture();
        var profileService = new DriverProfileService();
        var configManager = new RfactorConfigManager();

        var created = profileService.CreateProfile(fixture.GameDir, "Mika Hakkinen", DriverProfilePreset.AlperenKisiDefaults);

        var discovered = configManager.DiscoverProfiles(fixture.GameDir);
        Assert.Contains("Mika Hakkinen", discovered);

        // Apply dedicated/MP updates using RfactorConfigManager on the newly created profile
        configManager.UpdateMultiplayerIni(
            fixture.GameDir,
            "Mika Hakkinen",
            joinPassword: "LeagueEvent2026",
            maxMpPlayers: 22,
            portStart: 34401,
            queryPortStart: 34301);

        configManager.UpdatePlayerPlr(
            fixture.GameDir,
            "Mika Hakkinen",
            recordReplays: true,
            multiFailureRate: 2,
            multiTireWearMultiplier: 2,
            multiFuelUsageMultiplier: 2,
            multiRaceLaps: 18);

        var mpValues = configManager.ReadIniValues(created.MultiplayerIniPath);
        Assert.Equal("LeagueEvent2026", mpValues["Join Password"]);
        Assert.Equal("22", mpValues["Max MP Players"]);
        Assert.Equal("34401", mpValues["Port Start"]);
        Assert.Equal("34301", mpValues["Query Port Start"]);

        var plrValues = configManager.ReadIniValues(created.PlrFilePath);
        Assert.Equal("1", plrValues["Record Replays"]);
        Assert.Equal("2", plrValues["MULTI Failure Rate"]);
        Assert.Equal("2", plrValues["MULTI Tire Wear Multiplier"]);
        Assert.Equal("2", plrValues["MULTI Fuel Consumption Multiplier"]);
        Assert.Equal("18", plrValues["MULTI Race Laps"]);

        // Profile remains valid after RfactorConfigManager round-trip
        var validation = profileService.ValidatePlrFile(created.PlrFilePath);
        Assert.True(validation.IsValid);
    }

    [Fact]
    public void GetPresetDescriptions_AndApplyConfigIniRecommendation_CoversAllSixPresets()
    {
        using var fixture = new MockGameFixture();
        var service = new DriverProfileService();

        var descriptions = service.GetPresetDescriptions();
        Assert.Equal(6, descriptions.Count);

        var expectedPresets = Enum.GetValues<DriverProfilePreset>();
        foreach (var preset in expectedPresets)
        {
            var info = Assert.Single(descriptions, d => d.Preset == preset);
            Assert.False(string.IsNullOrWhiteSpace(info.DisplayName));
            Assert.False(string.IsNullOrWhiteSpace(info.DisplayNameEn));
            Assert.False(string.IsNullOrWhiteSpace(info.ShortSummary));
            Assert.False(string.IsNullOrWhiteSpace(info.ShortSummaryEn));
            Assert.False(string.IsNullOrWhiteSpace(info.DetailedDescription));
            Assert.False(string.IsNullOrWhiteSpace(info.DetailedDescriptionEn));
            Assert.NotNull(info.ConfigRecommendation);
            Assert.False(string.IsNullOrWhiteSpace(info.ConfigRecommendation.Notes));
            Assert.False(string.IsNullOrWhiteSpace(info.ConfigRecommendation.NotesEn));
        }

        // Verify Config.ini recommendation helper writes unquoted keys under [COMPONENTS]
        var configPath = Path.Combine(fixture.GameDir, "Config.ini");
        File.WriteAllText(configPath,
            "[COMPONENTS]\r\n" +
            "LanguagesFile=Turkish.dic\r\n" +
            "ObjDetail=0\r\n" +
            "TexDetail=0\r\n" +
            "ShaderLevel=1\r\n" +
            "FSAA=0\r\n" +
            "\r\n" +
            "[INSTALL]\r\n" +
            "InstallFrom=\r\n");

        service.ApplyConfigIniRecommendation(fixture.GameDir, DriverProfilePreset.AlperenKisiDefaults);

        var configText = File.ReadAllText(configPath);
        Assert.Contains("ShaderLevel=3", configText);
        Assert.Contains("ObjDetail=1", configText);
        Assert.Contains("TexDetail=1", configText);
        Assert.Contains("FSAA=34", configText);
        Assert.Contains("LanguagesFile=Turkish.dic", configText);
        Assert.DoesNotContain("ShaderLevel=\"3\"", configText);
    }
}
