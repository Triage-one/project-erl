using System.ComponentModel;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Rf1Launcher.Core.Companion;
using Rf1Launcher.Core.Dedicated;
using Rf1Launcher.Core.Graphics;
using Rf1Launcher.Core.Profiles;
using Rf1Launcher.Tests.TestSupport;
using Xunit;

namespace Rf1Launcher.Tests;

public sealed class RfeNonKickAndOnlineReadinessTests
{
    private static WebApplicationFactory<Program> CreateCompanionFactory(MockGameFixture fixture)
    {
        var pubKeyBase64 = Convert.ToBase64String(fixture.KeyPair.PublicKey);

        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["GameDir"] = fixture.GameDir,
                    ["VaultDir"] = fixture.VaultDir,
                    ["GameHost"] = "127.0.0.1",
                    ["GamePort"] = "34297",
                    ["ServerProfile"] = "TestDriver",
                    ["RotatePasswordMinutes"] = "15",
                    ["TrustedPublicKeyBase64"] = pubKeyBase64
                });
            });
        });
    }

    [Fact]
    public void RecommendedGraphicsPresets_NeverProduceRfeMismatchesOrAutoKick()
    {
        using var fixture = new MockGameFixture();
        var profileService = new DriverProfileService();
        profileService.CreateProfile(fixture.GameDir, "CleanDriver", DriverProfilePreset.Medium);

        // Seed compliant rfeweather.ini via self-heal
        Directory.CreateDirectory(Path.Combine(fixture.GameDir, "Plugins", "RFE", "Config"));
        RfactorConfigManager.EnsureRfeWeatherConfig(fixture.GameDir);

        var presetService = new InPlaceGraphicsPresetService();
        var complianceService = new RfeSettingsComplianceService();

        foreach (var preset in Enum.GetValues<GraphicsQualityPreset>())
        {
            presetService.ApplyPreset(fixture.GameDir, "CleanDriver", preset);
            var report = complianceService.Inspect(fixture.GameDir, "CleanDriver");

            Assert.True(report.IsCompliant, $"Preset {preset} produced unexpected RFE mismatches: {string.Join("; ", report.Mismatches.Select(m => $"{m.Parameter}={m.ActualValue}"))}");
            Assert.Empty(report.Mismatches);
            Assert.Empty(report.Alerts);
            Assert.False(report.ShouldAutoKick);
        }
    }

    [Fact]
    public void HarmlessPerformanceTweaks_NeverTriggerRfeMismatchOrKick()
    {
        using var fixture = new MockGameFixture();
        var profileService = new DriverProfileService();
        var created = profileService.CreateProfile(fixture.GameDir, "FpsTuner", DriverProfilePreset.Medium);

        var presetService = new InPlaceGraphicsPresetService();
        presetService.ApplyPreset(fixture.GameDir, "FpsTuner", GraphicsQualityPreset.Low);

        // Apply harmless performance tweaks (Shadows=0, Rearview=0, Smoke Flow=0, Max Visible Vehicles=10)
        new RfactorConfigManager().UpdateKeyValueLines(
            created.PlrFilePath,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Shadows"] = "0",
                ["Shadow Blur"] = "0",
                ["Rearview"] = "0",
                ["Smoke Flow"] = "0",
                ["Spark Flow"] = "0",
                ["Pitcrew Detail"] = "0",
                ["Max Visible Vehicles"] = "10"
            },
            quoteValues: true,
            targetSection: "[ Graphic Options ]");

        var report = new RfeSettingsComplianceService().Inspect(fixture.GameDir, "FpsTuner");
        Assert.True(report.IsCompliant);
        Assert.Empty(report.Mismatches);
        Assert.False(report.ShouldAutoKick);
    }

    [Fact]
    public void GenuineRfeMismatch_LogsStructuredAlert_AndNotifiesAdminWithoutAutoKicking()
    {
        using var fixture = new MockGameFixture();
        var profileService = new DriverProfileService();
        var created = profileService.CreateProfile(fixture.GameDir, "LowFxDriver", DriverProfilePreset.Low);

        // Seed Config.ini with forbidden DX7 (ShaderLevel=1) and PLR with Special FX=1, Raindrop Flow=0, Auto Detail Framerate=60
        File.WriteAllText(
            Path.Combine(fixture.GameDir, "Config.ini"),
            "[COMPONENTS]\r\nShaderLevel=1\r\nObjDetail=0\r\nTexDetail=1\r\nFSAA=0\r\n");

        new RfactorConfigManager().UpdateKeyValueLines(
            created.PlrFilePath,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Special FX"] = "1",
                ["Raindrop Flow"] = "0",
                ["Auto Detail Framerate"] = "60"
            },
            quoteValues: true,
            targetSection: "[ Graphic Options ]");

        var complianceService = new RfeSettingsComplianceService();
        var report = complianceService.Inspect(fixture.GameDir, "LowFxDriver");

        Assert.False(report.IsCompliant);
        Assert.False(report.ShouldAutoKick);
        Assert.Contains(report.Mismatches, m => m.Parameter == "ShaderLevel" && m.ActualValue.Contains("1"));
        Assert.Contains(report.Mismatches, m => m.Parameter == "ObjDetail" && m.ActualValue == "0");
        Assert.Contains(report.Mismatches, m => m.Parameter == "Special FX" && m.ActualValue == "1");
        Assert.Contains(report.Mismatches, m => m.Parameter == "Raindrop Flow" && m.ActualValue == "0");
        Assert.Contains(report.Mismatches, m => m.Parameter == "Auto Detail Framerate" && m.ActualValue == "60");
        Assert.All(report.Alerts, a =>
        {
            Assert.Equal("LowFxDriver", a.DriverName);
            Assert.False(a.AutoKicked);
            Assert.Contains("NO AUTO-KICK", a.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("/kick", a.Message, StringComparison.OrdinalIgnoreCase);
        });

        // Verify structured local log + persistent AdminAlertStore
        var logDir = Path.Combine(fixture.RootDir, "admin-logs");
        RfeSettingsComplianceService.RecordReportToLogs(report, logDir);

        var logFiles = Directory.GetFiles(logDir, "companion_*.log");
        Assert.Single(logFiles);
        var logContent = File.ReadAllText(logFiles[0]);
        Assert.Contains("RFE_SETTING_MISMATCH", logContent);
        Assert.Contains("Driver: LowFxDriver", logContent);
        Assert.Contains("Parameter: Special FX", logContent);
        Assert.Contains("Expected: >= 2", logContent);
        Assert.Contains("Actual: 1", logContent);
        Assert.Contains("AutoKicked: false", logContent);

        var store = new AdminAlertStore(logDir);
        var loadedAlerts = store.LoadRecent();
        Assert.Equal(report.Alerts.Count, loadedAlerts.Count);
        Assert.All(loadedAlerts, a => Assert.False(a.AutoKicked));

        // Verify ActiveDriverTracker records the mismatch and NEVER kicks (Continue=true, Allowed=true)
        var tracker = new ActiveDriverTracker();
        var t0 = DateTimeOffset.UtcNow;
        tracker.RegisterJoin("ticket-rfe", "LowFxDriver", "10.0.0.5", hashMatch: true, status: "Matched", warningNote: null, t0.AddHours(1), t0, report.Mismatches);

        var hb = tracker.RecordHeartbeat(
            new HeartbeatRequest("ticket-rfe", LeaseActive: true, Wow64Clean: true, [], [], report.Mismatches),
            "10.0.0.5",
            t0.AddSeconds(15));

        Assert.True(hb.Continue);
        Assert.True(hb.Allowed);
        Assert.Equal("RFE Warning", hb.Status);
        Assert.NotEmpty(tracker.GetAdminAlerts());
        Assert.All(tracker.GetAdminAlerts(), a => Assert.False(a.AutoKicked));
    }

    [Fact]
    public async Task CompanionApi_AllowsDriverWithRfeMismatch_AndPublishesAdminAlertWithoutRevokingTicket()
    {
        using var fixture = new MockGameFixture();
        await fixture.InitializeVaultAsync();
        var build = await fixture.BuildAndSignManifestAsync();

        using var factory = CreateCompanionFactory(fixture);
        using var client = factory.CreateClient();

        var challengeResp = await client.PostAsJsonAsync("/api/v1/challenge", new ChallengeRequest("RfeDriver", "4.0.3"));
        challengeResp.EnsureSuccessStatusCode();
        var challenge = (await challengeResp.Content.ReadFromJsonAsync<ChallengeResponse>())!;

        var mismatches = new[]
        {
            new RfeSettingMismatch("Special FX", ">= 2", "1", "RfeDriver.plr"),
            new RfeSettingMismatch("Raindrop Flow", ">= 1", "0", "RfeDriver.plr")
        };

        // Join ticket MUST succeed (200 OK) even with RFE setting mismatches
        var ticketResp = await client.PostAsJsonAsync(
            "/api/v1/join-ticket",
            new JoinTicketRequest(
                Nonce: challenge.Nonce,
                DriverName: "RfeDriver",
                ManifestSha256: build.ManifestSha256,
                PeLargeAddressAware: false,
                VerifiedFileCount: build.Manifest.Entries.Count,
                LeaseActive: true,
                RfeMismatches: mismatches));
        Assert.Equal(HttpStatusCode.OK, ticketResp.StatusCode);
        var ticket = (await ticketResp.Content.ReadFromJsonAsync<JoinTicketResponse>())!;

        // Heartbeat with RFE mismatches MUST return Continue=true & Allowed=true (NO kick/revocation)
        var hbResp = await client.PostAsJsonAsync(
            "/api/v1/heartbeat",
            new HeartbeatRequest(
                TicketId: ticket.TicketId,
                LeaseActive: true,
                Wow64Clean: true,
                UnauthorizedModules: Array.Empty<string>(),
                SuspiciousProcesses: Array.Empty<string>(),
                RfeMismatches: mismatches));
        Assert.Equal(HttpStatusCode.OK, hbResp.StatusCode);
        var hb = (await hbResp.Content.ReadFromJsonAsync<HeartbeatResponse>())!;
        Assert.True(hb.Continue);
        Assert.True(hb.Allowed);
        Assert.Equal("RFE Warning", hb.Status);

        // Admin alerts endpoint MUST expose the structured non-kicking alerts
        var alertsResp = await client.GetAsync("/api/v1/admin/alerts");
        Assert.Equal(HttpStatusCode.OK, alertsResp.StatusCode);
        var alerts = await alertsResp.Content.ReadFromJsonAsync<List<AdminAlertRecord>>();
        Assert.NotNull(alerts);
        Assert.Contains(alerts!, a => a.DriverName == "RfeDriver" && a.Parameter == "Special FX" && a.ActualValue == "1" && !a.AutoKicked);
        Assert.Contains(alerts!, a => a.DriverName == "RfeDriver" && a.Parameter == "Raindrop Flow" && a.ActualValue == "0" && !a.AutoKicked);
    }

    [Fact]
    public async Task EnsureRfeWeatherConfig_AndDedicatedSupervisor_HealAutoKickFlagsToZeroAndPreserveBroadcast1975()
    {
        using var fixture = new MockGameFixture();
        var fullPlr = Path.Combine(fixture.GameDir, "UserData", "HostDriver", "HostDriver.plr");
        MockGameFixture.WriteText(fullPlr,
            "[ DRIVER ]\r\nGame Description=\"F1_Challenge.rfm\"\r\n\r\n[ Graphic Options ]\r\nFull Screen=\"1\"\r\n");

        // Seed legacy rfeweather.ini with RFEWeatherMinimumFXSettings=2, Shadow=2, BroadcastPort=0
        var rfeIni = Path.Combine(fixture.GameDir, "Plugins", "RFE", "Config", "rfeweather.ini");
        MockGameFixture.WriteText(rfeIni,
            "[GENERAL]\r\nEnablePlugin = true\r\nRFEWeatherMinimumVersion = default\r\nRFEWeatherMinimumShadowSettings = 2\r\nRFEWeatherMinimumFXSettings = 2\r\nBroadcastAddress = 127.0.0.1\r\nBroadcastPort = 0\r\n");

        Assert.True(RfactorConfigManager.EnsureRfeWeatherConfig(fixture.GameDir));
        var healed = new RfactorConfigManager().ReadIniValues(rfeIni);
        Assert.Equal("0", healed["RFEWeatherMinimumVersion"]);
        Assert.Equal("0", healed["RFEWeatherMinimumFXSettings"]);
        Assert.Equal("0", healed["RFEWeatherMinimumShadowSettings"]);
        Assert.Equal("1975", healed["BroadcastPort"]);
        Assert.Equal("127.0.0.1", healed["BroadcastAddress"]);

        // Second call is idempotent (no-op)
        Assert.False(RfactorConfigManager.EnsureRfeWeatherConfig(fixture.GameDir));

        // Seed RFETire.ini with legacy version gate 0.100f and verify EnsureRfeTireConfig heals to 0
        var rfeTireIni = Path.Combine(fixture.GameDir, "Plugins", "RFE", "Config", "RFETire.ini");
        MockGameFixture.WriteText(rfeTireIni,
            "[GENERAL]\r\nEnablePlugin = true\r\nEnableLogFiles = true\r\nBroadcastPort = 1975\r\nRFETireMinimumVersion = 0.100f\r\n");

        // Now verify DedicatedServerSupervisor copies rFactor.exe (prevents "Performance" kicks),
        // heals stale isolated rfeweather.ini & RFETire.ini, and tunes Multiplayer.ini bandwidth caps
        var isolatedRoot = Path.Combine(fixture.RootDir, "isolated-rfe-heal");
        using var supervisor = new DedicatedServerSupervisor(isolatedRuntimeRootOverride: isolatedRoot);
        var runtimeDir = supervisor.PrepareIsolatedRuntime(fixture.GameDir, "HostDriver");
        Assert.True(File.Exists(Path.Combine(runtimeDir, "rFactor.exe")));

        var isolatedRfeIni = Path.Combine(runtimeDir, "Plugins", "RFE", "Config", "rfeweather.ini");
        MockGameFixture.WriteText(isolatedRfeIni,
            "[GENERAL]\r\nEnablePlugin = true\r\nRFEWeatherMinimumVersion = default\r\nRFEWeatherMinimumShadowSettings = 1\r\nRFEWeatherMinimumFXSettings = 2\r\nBroadcastPort = 0\r\n");
        var isolatedTireIni = Path.Combine(runtimeDir, "Plugins", "RFE", "Config", "RFETire.ini");
        MockGameFixture.WriteText(isolatedTireIni,
            "[GENERAL]\r\nEnablePlugin = true\r\nEnableLogFiles = true\r\nBroadcastPort = 1975\r\nRFETireMinimumVersion = 0.100f\r\n");

        try
        {
            await supervisor.StartAsync(
                new DedicatedServerOptions(fixture.GameDir, "HostDriver", "F1_Challenge", 22, GamePort: 34397, QueryPort: 34297),
                initialJoinPassword: null);
        }
        catch (Win32Exception)
        {
            // Expected on mock non-PE executable.
        }

        var isolatedHealed = new RfactorConfigManager().ReadIniValues(isolatedRfeIni);
        Assert.Equal("0", isolatedHealed["RFEWeatherMinimumVersion"]);
        Assert.Equal("0", isolatedHealed["RFEWeatherMinimumFXSettings"]);
        Assert.Equal("0", isolatedHealed["RFEWeatherMinimumShadowSettings"]);
        Assert.Equal("1975", isolatedHealed["BroadcastPort"]);

        var isolatedTireHealed = new RfactorConfigManager().ReadIniValues(isolatedTireIni);
        Assert.Equal("0", isolatedTireHealed["RFETireMinimumVersion"]);
        Assert.Equal("true", isolatedTireHealed["EnableLogFiles"]);
        Assert.Equal("1975", isolatedTireHealed["BroadcastPort"]);

        var isolatedMpIni = Path.Combine(runtimeDir, "UserData", "HostDriver", "Multiplayer.ini");
        var mpValues = new RfactorConfigManager().ReadIniValues(isolatedMpIni);
        Assert.Equal("6", mpValues["Net Connection Type"]);
        Assert.Equal("256", mpValues["Max Data Per Client"]);
        Assert.Equal("0", mpValues["Live Updates"]);
        Assert.Equal("0", mpValues["RaceCast Auto Login"]);
    }

    [Fact]
    public void DisplayGraphicsSettingsService_HardBlocksDx7ShaderLevelOnWrite()
    {
        using var fixture = new MockGameFixture();
        var configPath = Path.Combine(fixture.GameDir, "Config.ini");
        MockGameFixture.WriteText(configPath, "[COMPONENTS]\r\nShaderLevel=3\r\nWindowedMode=0\r\nVSync=0\r\nWidescreenUI=1\r\nFSAA=0\r\nVideoRefresh=0\r\n");

        var svc = new DisplayGraphicsSettingsService();

        // Attempting to write ShaderLevel=0 (Auto) or ShaderLevel=1 (DX7) must be clamped to MinShaderLevel (2 / DX8)
        svc.WriteDisplaySettings(fixture.GameDir, new DisplayConfigSettings(true, configPath, false, false, true, ShaderLevel: 0, Fsaa: 0, VideoRefresh: 0, VideoMode: null));
        Assert.Equal(2, svc.ReadDisplaySettings(fixture.GameDir).ShaderLevel);

        svc.WriteDisplaySettings(fixture.GameDir, new DisplayConfigSettings(true, configPath, false, false, true, ShaderLevel: 1, Fsaa: 0, VideoRefresh: 0, VideoMode: null));
        Assert.Equal(2, svc.ReadDisplaySettings(fixture.GameDir).ShaderLevel);

        // DX9 (3) stays 3
        svc.WriteDisplaySettings(fixture.GameDir, new DisplayConfigSettings(true, configPath, false, false, true, ShaderLevel: 3, Fsaa: 0, VideoRefresh: 0, VideoMode: null));
        Assert.Equal(3, svc.ReadDisplaySettings(fixture.GameDir).ShaderLevel);
    }

    [Fact]
    public async Task CompanionApi_AutoGeneratedJoinPassword_UsesRfactorSafeLengthLimit()
    {
        using var fixture = new MockGameFixture();
        await fixture.InitializeVaultAsync();
        var build = await fixture.BuildAndSignManifestAsync();

        using var factory = CreateCompanionFactory(fixture);
        using var client = factory.CreateClient();

        var challengeResp = await client.PostAsJsonAsync("/api/v1/challenge", new ChallengeRequest("PwdDriver", "4.0.3"));
        challengeResp.EnsureSuccessStatusCode();
        var challenge = (await challengeResp.Content.ReadFromJsonAsync<ChallengeResponse>())!;

        var ticketResp = await client.PostAsJsonAsync(
            "/api/v1/join-ticket",
            new JoinTicketRequest(
                Nonce: challenge.Nonce,
                DriverName: "PwdDriver",
                ManifestSha256: build.ManifestSha256,
                PeLargeAddressAware: false,
                VerifiedFileCount: build.Manifest.Entries.Count,
                LeaseActive: true));
        Assert.Equal(HttpStatusCode.OK, ticketResp.StatusCode);
        var ticket = (await ticketResp.Content.ReadFromJsonAsync<JoinTicketResponse>())!;

        Assert.False(string.IsNullOrWhiteSpace(ticket.JoinPassword));
        Assert.InRange(ticket.JoinPassword.Length, 8, 10);
    }
}
