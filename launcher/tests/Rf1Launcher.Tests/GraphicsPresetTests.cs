using System.Globalization;
using Rf1Launcher.Core.Dedicated;
using Rf1Launcher.Core.Graphics;
using Rf1Launcher.Core.Profiles;
using Rf1Launcher.Tests.TestSupport;
using Xunit;

namespace Rf1Launcher.Tests;

public sealed class GraphicsPresetTests
{
    [Fact]
    public void AllPresets_EnforceMinDx8_RfeCompliance_AndExtraStats()
    {
        var allPresets = InPlaceGraphicsPresetService.GetAllPresets();
        Assert.Equal(4, allPresets.Count);

        foreach (var preset in Enum.GetValues<GraphicsQualityPreset>())
        {
            var definition = InPlaceGraphicsPresetService.GetDefinition(preset);
            Assert.True(definition.ShaderLevel >= InPlaceGraphicsPresetService.MinShaderLevel, $"Preset {preset} must have ShaderLevel >= 2 (DX8+; 0=Auto and 1=DX7 are forbidden).");
            Assert.NotEqual(0, definition.ShaderLevel);
            Assert.NotEqual(1, definition.ShaderLevel);

            var validation = InPlaceGraphicsPresetService.ValidatePreset(definition);
            Assert.True(validation.IsCompliant, $"Preset {preset} failed validation: {string.Join("; ", validation.Violations)}");
            Assert.Empty(validation.Violations);
        }

        var low = InPlaceGraphicsPresetService.GetDefinition(GraphicsQualityPreset.Low);
        Assert.Equal(2, low.ShaderLevel); // DX8
        Assert.Equal("1", low.GraphicOptions["Shadow Updates"]);
        Assert.Equal("0", low.GraphicOptions["Shadow Blur"]);
        Assert.Equal("4", low.GraphicOptions["Max Headlights"]);
        Assert.Equal("0", low.GraphicOptions["Virtual Rearview In Cockpit"]);
        Assert.Equal("1", low.GraphicOptions["Rearview Cull"]);
        Assert.Equal("300", low.GraphicOptions["Sky Update Frames"]);
        Assert.Equal("0", low.GraphicOptions["Smoke Flow"]);
        Assert.Equal("14", low.GraphicOptions["Max Visible Vehicles"]);
        Assert.Equal("1", low.GraphicOptions["Texture Filter"]);
        Assert.Equal("2", low.GraphicOptions["Special FX"]);
        Assert.Equal("1", low.GraphicOptions["Raindrop Flow"]);
        Assert.Equal("1", low.GraphicOptions["Rainspray Flow"]);
        Assert.Equal("0", low.GraphicOptions["Auto Detail Framerate"]);
        Assert.Equal("1", low.GraphicOptions["Headlights On Cars"]);
        Assert.Equal("1", low.GameOptions["Extra Stats"]);

        var medium = InPlaceGraphicsPresetService.GetDefinition(GraphicsQualityPreset.Medium);
        Assert.Equal(3, medium.ShaderLevel); // DX9
        Assert.Equal("4", medium.GraphicOptions["Shadow Updates"]);
        Assert.Equal("200", medium.GraphicOptions["Sky Update Frames"]);
        Assert.Equal("0", medium.GraphicOptions["Auto Detail Framerate"]);
        Assert.Equal("1", medium.GraphicOptions["Headlights On Cars"]);
    }

    [Fact]
    public void ApplyPreset_PreservesSoundOptionsAndWritesAsciiCrlfWithoutBom()
    {
        using var fixture = new MockGameFixture();
        var profileService = new DriverProfileService();
        var created = profileService.CreateProfile(fixture.GameDir, "AudioCheck", DriverProfilePreset.AlperenKisiDefaults);

        var configPath = Path.Combine(fixture.GameDir, "Config.ini");
        File.WriteAllText(configPath, "[COMPONENTS]\r\nShaderLevel=1\r\nObjDetail=0\r\nTexDetail=0\r\nFSAA=0\r\n");

        var service = new InPlaceGraphicsPresetService();
        service.ApplyPreset(fixture.GameDir, "AudioCheck", GraphicsQualityPreset.Low);

        var configBytes = File.ReadAllBytes(configPath);
        Assert.False(configBytes.Length >= 3 && configBytes[0] == 0xEF && configBytes[1] == 0xBB && configBytes[2] == 0xBF);
        Assert.Contains("\r\n", File.ReadAllText(configPath));

        var plrValues = new RfactorConfigManager().ReadIniValues(created.PlrFilePath);
        Assert.Equal("0.47586", plrValues["SoundFX Volume"]);
        Assert.Equal("32", plrValues["Maximum Effects"]);
        Assert.Equal("2", plrValues["Sound Detail"]);
        Assert.Equal("0.00000", plrValues["Seat Adjustment Aft"]);
        Assert.Equal("0.00000", plrValues["Seat Adjustment Up"]);
    }

    [Fact]
    public void ValidatePreset_RejectsDx7_AndMissingRfeOrExtraStats()
    {
        var validLow = InPlaceGraphicsPresetService.GetDefinition(GraphicsQualityPreset.Low);

        var dx7Preset = validLow with { ShaderLevel = 1 };
        var dx7Result = InPlaceGraphicsPresetService.ValidatePreset(dx7Preset);
        Assert.False(dx7Result.IsCompliant);
        Assert.Contains(dx7Result.Violations, v => v.Contains("DX7", StringComparison.OrdinalIgnoreCase));

        var autoPreset = validLow with { ShaderLevel = 0 };
        Assert.False(InPlaceGraphicsPresetService.ValidatePreset(autoPreset).IsCompliant);

        var badGraphicOptions = new Dictionary<string, string>(validLow.GraphicOptions, StringComparer.OrdinalIgnoreCase)
        {
            ["Special FX"] = "1",
            ["Raindrop Flow"] = "0"
        };
        var badGameOptions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Extra Stats"] = "0"
        };
        var nonCompliantPreset = validLow with
        {
            GraphicOptions = badGraphicOptions,
            GameOptions = badGameOptions
        };
        var nonCompliantResult = InPlaceGraphicsPresetService.ValidatePreset(nonCompliantPreset);
        Assert.False(nonCompliantResult.IsCompliant);
        Assert.Contains(nonCompliantResult.Violations, v => v.Contains("Special FX", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(nonCompliantResult.Violations, v => v.Contains("Raindrop Flow", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(nonCompliantResult.Violations, v => v.Contains("Extra Stats", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ApplyPreset_UpdatesInPlace_UpgradesDx7_SetsExtraStats_AndCreatesOneTimeBak()
    {
        using var fixture = new MockGameFixture();
        var profileService = new DriverProfileService();
        var created = profileService.CreateProfile(fixture.GameDir, "Alperen", DriverProfilePreset.AlperenKisiDefaults);

        var configPath = Path.Combine(fixture.GameDir, "Config.ini");
        // Seed Config.ini with DX7 (ShaderLevel=1), a duplicate ShaderLevel=0, and ReadOnly attribute
        File.WriteAllText(configPath, "[COMPONENTS]\r\nShaderLevel=1\r\nShaderLevel=0\r\nObjDetail=0\r\nTexDetail=0\r\nFSAA=0\r\n");
        File.SetAttributes(configPath, File.GetAttributes(configPath) | FileAttributes.ReadOnly);

        var userDataDir = Path.Combine(fixture.GameDir, "UserData");
        var initialDirs = Directory.GetDirectories(userDataDir);

        var service = new InPlaceGraphicsPresetService();
        var firstResult = service.ApplyPreset(fixture.GameDir, "Alperen", GraphicsQualityPreset.Low);

        Assert.Equal("Alperen", firstResult.ProfileName);
        Assert.True(firstResult.UpgradedFromDx7);
        Assert.Equal(1, firstResult.PreviousShaderLevel);
        Assert.Equal(2, firstResult.AppliedShaderLevel);
        Assert.True(firstResult.CreatedPlrBackup);
        Assert.True(firstResult.CreatedConfigIniBackup);
        Assert.True(File.Exists(firstResult.PlrBackupPath));
        Assert.True(File.Exists(firstResult.ConfigIniBackupPath));

        // Verify no new profile folder was created
        Assert.Equal(initialDirs, Directory.GetDirectories(userDataDir));

        // Verify .bak preserves original DX7 Config.ini
        var configBakContent = File.ReadAllText(firstResult.ConfigIniBackupPath);
        Assert.Contains("ShaderLevel=1", configBakContent);

        // Verify updated Config.ini has single ShaderLevel=2 (DX8) and RFE minimums
        var updatedConfigText = File.ReadAllText(configPath);
        Assert.Single(updatedConfigText.Split('\n'), l => l.TrimStart().StartsWith("ShaderLevel=", StringComparison.OrdinalIgnoreCase));
        var configManager = new RfactorConfigManager();
        var components = configManager.ReadIniValues(configPath);
        Assert.Equal("2", components["ShaderLevel"]);
        Assert.True(int.Parse(components["ObjDetail"], CultureInfo.InvariantCulture) >= 1);
        Assert.True(int.Parse(components["TexDetail"], CultureInfo.InvariantCulture) >= 1);

        // Verify updated .PLR has Extra Stats="1", RFE minimums, and Low optimizations
        var plrValues = configManager.ReadIniValues(created.PlrFilePath);
        Assert.Equal("1", plrValues["Extra Stats"]);
        Assert.Equal("1", plrValues["Shadow Updates"]);
        Assert.Equal("0", plrValues["Shadow Blur"]);
        Assert.Equal("300", plrValues["Sky Update Frames"]);
        Assert.Equal("0", plrValues["Virtual Rearview In Cockpit"]);
        Assert.Equal("14", plrValues["Max Visible Vehicles"]);

        Assert.True(int.Parse(plrValues["Special FX"], CultureInfo.InvariantCulture) >= 2);
        Assert.True(int.Parse(plrValues["Raindrop Flow"], CultureInfo.InvariantCulture) >= 1);
        Assert.True(int.Parse(plrValues["Rainspray Flow"], CultureInfo.InvariantCulture) >= 1);
        Assert.True(int.Parse(plrValues["Cloud Blend"], CultureInfo.InvariantCulture) >= 1);
        Assert.True(int.Parse(plrValues["Texture Detail"], CultureInfo.InvariantCulture) >= 1);
        Assert.True(int.Parse(plrValues["Track Detail"], CultureInfo.InvariantCulture) >= 1);
        Assert.True(int.Parse(plrValues["Opponent Detail"], CultureInfo.InvariantCulture) >= 1);

        // Second apply must NOT overwrite existing .bak files
        var plrBakOriginalBytes = File.ReadAllBytes(firstResult.PlrBackupPath);
        var secondResult = service.ApplyPreset(fixture.GameDir, "Alperen", GraphicsQualityPreset.Ultra);

        Assert.False(secondResult.CreatedPlrBackup);
        Assert.False(secondResult.CreatedConfigIniBackup);
        Assert.False(secondResult.UpgradedFromDx7);
        Assert.Equal(3, secondResult.AppliedShaderLevel);
        Assert.Equal(configBakContent, File.ReadAllText(secondResult.ConfigIniBackupPath));
        Assert.Equal(plrBakOriginalBytes, File.ReadAllBytes(secondResult.PlrBackupPath));

        // Restore from .bak restores original Config.ini
        var restore = service.RestoreBackup(fixture.GameDir, "Alperen");
        Assert.True(restore.RestoredConfigIni);
        Assert.True(restore.RestoredPlr);
        Assert.Contains("ShaderLevel=1", File.ReadAllText(configPath));
    }
}
