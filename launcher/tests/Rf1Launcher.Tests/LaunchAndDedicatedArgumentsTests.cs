using System.Net;
using System.Net.Sockets;
using Rf1Launcher.Core.Dedicated;
using Rf1Launcher.Core.Launching;
using Rf1Launcher.Core.Networking;
using Rf1Launcher.Tests.TestSupport;
using Xunit;

namespace Rf1Launcher.Tests;

public sealed class LaunchAndDedicatedArgumentsTests
{
    [Fact]
    public void BuildLaunchArguments_QuotesSingleWordProfileAndPassword_AndIncludesPerformanceFlags()
    {
        var args = GameProcessLauncher.BuildLaunchArguments(
            driverProfile: "Player",
            connectEndpoint: "127.0.0.1:34397",
            joinPassword: "Secret123",
            useFullProc: true,
            useHighPrio: true);

        Assert.Equal("+profile \"Player\" +connect 127.0.0.1:34397 +password \"Secret123\" +fullproc +highprio", args);
    }

    [Fact]
    public void BuildLaunchArguments_SingleWordProfileOnly_StillEmitsMandatoryLiteralQuotes()
    {
        var args = GameProcessLauncher.BuildLaunchArguments(driverProfile: "Player");
        Assert.Equal("+profile \"Player\"", args);
    }

    [Fact]
    public void BuildLaunchArguments_IndividualPerformanceFlags_EmittedConditionally()
    {
        var fullProcOnly = GameProcessLauncher.BuildLaunchArguments("Player", useFullProc: true, useHighPrio: false);
        Assert.Equal("+profile \"Player\" +fullproc", fullProcOnly);

        var highPrioOnly = GameProcessLauncher.BuildLaunchArguments("Player", useFullProc: false, useHighPrio: true);
        Assert.Equal("+profile \"Player\" +highprio", highPrioOnly);
    }

    [Theory]
    [InlineData("Bad\"Profile")]
    [InlineData("Bad\rProfile")]
    [InlineData("Bad\nProfile")]
    [InlineData("Bad\0Profile")]
    public void BuildLaunchArguments_RejectsInjectionCharactersInProfile(string badProfile)
    {
        Assert.Throws<ArgumentException>(() =>
            GameProcessLauncher.BuildLaunchArguments(driverProfile: badProfile));
    }

    [Theory]
    [InlineData("Bad\"Pass")]
    [InlineData("Bad\rPass")]
    [InlineData("Bad\nPass")]
    [InlineData("Bad\0Pass")]
    public void BuildLaunchArguments_RejectsInjectionCharactersInPassword(string badPassword)
    {
        Assert.Throws<ArgumentException>(() =>
            GameProcessLauncher.BuildLaunchArguments(
                driverProfile: "Player",
                connectEndpoint: "127.0.0.1:34397",
                joinPassword: badPassword));
    }

    [Theory]
    [InlineData("127.0.0.1:34397 +password leaked")]
    [InlineData("127.0.0.1\t34397")]
    [InlineData("127.0.0.1\n34397")]
    [InlineData("127.0.0.1\"34397")]
    public void BuildLaunchArguments_RejectsWhitespaceOrQuotesInEndpoint(string badEndpoint)
    {
        Assert.Throws<ArgumentException>(() =>
            GameProcessLauncher.BuildLaunchArguments(
                driverProfile: "Player",
                connectEndpoint: badEndpoint));
    }

    [Fact]
    public void BuildDedicatedArguments_EmitsQuotedProfileMaxPlayersOneClickFullProc_WithoutModSwitch()
    {
        var args = DedicatedServerSupervisor.BuildDedicatedArguments("Server", 30);

        Assert.Equal("+profile \"Server\" +maxplayers 30 +oneclick +fullproc", args);
        Assert.DoesNotContain("+mod", args, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ComputeAffinityMasks_ReturnsNullBelowFourCores(int cpuCount)
    {
        Assert.Null(DedicatedServerSupervisor.ComputeDedicatedAffinityMask(cpuCount));
        Assert.Null(DedicatedServerSupervisor.ComputeClientDisjointAffinityMask(cpuCount));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(32)]
    [InlineData(64)]
    public void ComputeAffinityMasks_AreNonCoreZeroAndDisjointOnFourPlusCores(int cpuCount)
    {
        var serverMask = DedicatedServerSupervisor.ComputeDedicatedAffinityMask(cpuCount);
        var clientMask = DedicatedServerSupervisor.ComputeClientDisjointAffinityMask(cpuCount);

        Assert.True(serverMask.HasValue);
        Assert.True(clientMask.HasValue);
        Assert.Equal(0L, (long)serverMask!.Value & 1L);
        Assert.Equal(0L, (long)clientMask!.Value & 1L);
        Assert.Equal(0L, (long)serverMask.Value & (long)clientMask.Value);
        Assert.NotEqual(0L, (long)serverMask.Value);
        Assert.NotEqual(0L, (long)clientMask.Value);
    }

    [Theory]
    [InlineData("Server\"Inject")]
    [InlineData("Server\r\nInject")]
    public void BuildDedicatedArguments_RejectsDisallowedProfileCharacters(string badProfile)
    {
        Assert.Throws<ArgumentException>(() =>
            DedicatedServerSupervisor.BuildDedicatedArguments(badProfile, 30));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void BuildDedicatedArguments_RejectsNonPositiveMaxPlayers(int invalidMaxPlayers)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            DedicatedServerSupervisor.BuildDedicatedArguments("Server", invalidMaxPlayers));
    }

    [Fact]
    public async Task DedicatedServerSupervisor_StartAsync_RefusesMissingOrStubProfile_AndValidatesPortAndPlayers()
    {
        using var fixture = new MockGameFixture();
        using var supervisor = new DedicatedServerSupervisor();

        // Missing profile must throw and NOT create stub files
        var missingProfileDir = Path.Combine(fixture.GameDir, "UserData", "FreshPlayer");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            supervisor.StartAsync(new DedicatedServerOptions(fixture.GameDir, "FreshPlayer", "F1_Challenge", 20, 34397)));
        Assert.False(Directory.Exists(missingProfileDir));

        // Corrupt 2-line stub .plr must also be rejected
        var stubPlr = Path.Combine(fixture.GameDir, "UserData", "StubPlayer", "StubPlayer.plr");
        MockGameFixture.WriteText(stubPlr, "[ DRIVER ]\r\nGame Description=\"F1_Challenge.rfm\"\r\n");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            supervisor.StartAsync(new DedicatedServerOptions(fixture.GameDir, "StubPlayer", "F1_Challenge", 20, 34397)));

        // Invalid port, query port, same ports, and max players must be rejected unconditionally
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            supervisor.StartAsync(new DedicatedServerOptions(fixture.GameDir, "StubPlayer", "F1_Challenge", 20, 70000)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            supervisor.StartAsync(new DedicatedServerOptions(fixture.GameDir, "StubPlayer", "F1_Challenge", 20, 34397, QueryPort: 70000)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            supervisor.StartAsync(new DedicatedServerOptions(fixture.GameDir, "StubPlayer", "F1_Challenge", 20, 34297, QueryPort: 34297)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            supervisor.StartAsync(new DedicatedServerOptions(fixture.GameDir, "StubPlayer", "F1_Challenge", 200, 34397)));
    }

    [Fact]
    public void DedicatedServerSupervisor_PrepareIsolatedRuntime_IsolatesUserDataAndExcludesTelemetryPlugins()
    {
        using var fixture = new MockGameFixture();
        // Make TestDriver.plr a full valid profile (with [ DRIVER ] + [ Graphic Options ])
        var fullPlr = Path.Combine(fixture.GameDir, "UserData", "TestDriver", "TestDriver.plr");
        MockGameFixture.WriteText(fullPlr,
            "[ DRIVER ]\r\nGame Description=\"F1_Challenge.rfm\"\r\n\r\n[ Graphic Options ]\r\nFull Screen=\"1\"\r\n");

        // Add client HUD/telemetry plugins alongside RFE server plugins
        MockGameFixture.WriteText(Path.Combine(fixture.GameDir, "Plugins", "rFactorSharedMemoryMap.dll"), "mock-shm");
        MockGameFixture.WriteText(Path.Combine(fixture.GameDir, "Plugins", "RCCPitRecorder.dll"), "mock-pit");
        MockGameFixture.WriteText(Path.Combine(fixture.GameDir, "Plugins", "rFactorTrackIRPlugin.dll"), "mock-trackir");
        MockGameFixture.WriteText(Path.Combine(fixture.GameDir, "Plugins", "RFETire.dll"), "mock-rfetire");
        MockGameFixture.WriteText(Path.Combine(fixture.GameDir, "Plugins", "RFEWeather.dll"), "mock-rfeweather");
        MockGameFixture.WriteText(Path.Combine(fixture.GameDir, "Config.ini"), "[COMPONENTS]\r\nPluginsDir=PLUGINS\\\r\n");

        var isolatedRoot = Path.Combine(fixture.RootDir, "isolated-dedicated");
        using var supervisor = new DedicatedServerSupervisor(isolatedRuntimeRootOverride: isolatedRoot);

        var runtimeDir = supervisor.PrepareIsolatedRuntime(fixture.GameDir, "TestDriver");

        Assert.Equal(Path.GetFullPath(isolatedRoot), runtimeDir);
        Assert.True(File.Exists(Path.Combine(runtimeDir, "rFactor Dedicated.exe")));
        Assert.True(File.Exists(Path.Combine(runtimeDir, "binkw32.dll")));
        Assert.True(Directory.Exists(Path.Combine(runtimeDir, "GameData")));
        Assert.True(Directory.Exists(Path.Combine(runtimeDir, "rFm")));
        Assert.True(Directory.Exists(Path.Combine(runtimeDir, "UserData", "LOG")));
        Assert.True(File.Exists(Path.Combine(runtimeDir, "UserData", "TestDriver", "TestDriver.plr")));

        // Server RFE plugins preserved, colliding telemetry/TrackIR plugins excluded
        Assert.True(File.Exists(Path.Combine(runtimeDir, "Plugins", "RFETire.dll")));
        Assert.True(File.Exists(Path.Combine(runtimeDir, "Plugins", "RFEWeather.dll")));
        Assert.True(File.Exists(Path.Combine(runtimeDir, "Plugins", "RFE", "RFE.dll")));
        Assert.False(File.Exists(Path.Combine(runtimeDir, "Plugins", "rFactorSharedMemoryMap.dll")));
        Assert.False(File.Exists(Path.Combine(runtimeDir, "Plugins", "RCCPitRecorder.dll")));
        Assert.False(File.Exists(Path.Combine(runtimeDir, "Plugins", "rFactorTrackIRPlugin.dll")));

        // Original rFactor\Plugins\ remains completely untouched
        Assert.True(File.Exists(Path.Combine(fixture.GameDir, "Plugins", "rFactorSharedMemoryMap.dll")));
        Assert.True(File.Exists(Path.Combine(fixture.GameDir, "Plugins", "RCCPitRecorder.dll")));

        // Clean up junctions before MockGameFixture disposes RootDir
        foreach (var dirName in new[] { "GameData", "ModData", "rFm", "Support", "UIData", "MovieFiles", "ReplayFridge" })
        {
            var junc = Path.Combine(runtimeDir, dirName);
            if (Directory.Exists(junc))
            {
                Directory.Delete(junc, recursive: false);
            }
        }
    }

    [Fact]
    public async Task ServerProbeService_ProbeRfactorServerAsync_FallsBackToSimulationPortPlus100()
    {
        TcpListener? simListener = null;
        var queryPort = 0;

        // Find an unused port pair (queryPort closed, queryPort + 100 listening on loopback)
        for (var candidate = 42100; candidate < 42500; candidate++)
        {
            TcpListener? probeCloseCheck = null;
            TcpListener? candidateSim = null;
            try
            {
                // Verify queryPort is free, then close it so TCP to queryPort is refused
                probeCloseCheck = new TcpListener(IPAddress.Loopback, candidate);
                probeCloseCheck.Start();
                probeCloseCheck.Stop();

                candidateSim = new TcpListener(IPAddress.Loopback, candidate + ServerProbeService.DefaultSimulationPortOffset);
                candidateSim.Start();
                simListener = candidateSim;
                queryPort = candidate;
                break;
            }
            catch (SocketException)
            {
                candidateSim?.Stop();
                probeCloseCheck?.Stop();
            }
        }

        Assert.NotNull(simListener);
        try
        {
            var probe = new ServerProbeService();
            var result = await probe.ProbeRfactorServerAsync("127.0.0.1", queryPort, timeoutMs: 1500);

            Assert.True(result.TcpReachable);
            Assert.Equal(queryPort, result.Port);
            Assert.Equal(queryPort + ServerProbeService.DefaultSimulationPortOffset, result.RespondedPort);
            Assert.NotNull(result.LatencyMs);
        }
        finally
        {
            simListener.Stop();
        }
    }

    [Fact]
    public void GameProcessLauncher_ApplyPreLaunchConfigIni_SkipsNoOpWriteAndHandlesReadOnlyConfigGracefully()
    {
        using var fixture = new MockGameFixture();
        var configPath = Path.Combine(fixture.GameDir, "Config.ini");
        MockGameFixture.WriteText(
            configPath,
            "[COMPONENTS]\r\nLanguagesFile=Turkish.dic\r\nVideoGUID=11111111-2222-3333-4444-555555555555\r\nVideoMode=271\r\nWindowedMode=0\r\n");
        MockGameFixture.WriteText(Path.Combine(fixture.GameDir, "Support", "Languages", "Turkish.dic"), "mock-tr");

        File.SetAttributes(configPath, FileAttributes.ReadOnly);
        try
        {
            var launcher = new GameProcessLauncher();
            var warnings = new List<string>();

            // 1. Config.ini already matches desired language and HUD is off -> zero writes, zero warnings
            var noOpResult = launcher.ApplyPreLaunchConfigIni(
                fixture.GameDir,
                new LaunchOptions(
                    GameDir: fixture.GameDir,
                    DriverProfile: "TestDriver",
                    TrustedPublicKey: fixture.KeyPair.PublicKey,
                    EnableTurkishGameTranslation: true,
                    EnableInGameHud: false),
                onWarning: warnings.Add);

            Assert.Null(noOpResult);
            Assert.Empty(warnings);

            // 2. HUD enabled requires WindowedMode=1 on a read-only Config.ini -> warns gracefully instead of crashing
            var readOnlyResult = launcher.ApplyPreLaunchConfigIni(
                fixture.GameDir,
                new LaunchOptions(
                    GameDir: fixture.GameDir,
                    DriverProfile: "TestDriver",
                    TrustedPublicKey: fixture.KeyPair.PublicKey,
                    EnableTurkishGameTranslation: true,
                    EnableInGameHud: true),
                onWarning: warnings.Add);

            Assert.Null(readOnlyResult);
            Assert.Single(warnings);
            Assert.Contains("Config.ini", warnings[0], StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.SetAttributes(configPath, FileAttributes.Normal);
        }

        // 3. Unconfigured Config.ini (VideoMode=0 / empty VideoGUID) surfaces rF Config.exe warning
        MockGameFixture.WriteText(configPath, "[COMPONENTS]\r\nLanguagesFile=Turkish.dic\r\nVideoGUID=\r\nVideoMode=0\r\nWindowedMode=0\r\n");
        var unconfiguredWarnings = new List<string>();
        var launcher2 = new GameProcessLauncher();
        launcher2.ApplyPreLaunchConfigIni(
            fixture.GameDir,
            new LaunchOptions(
                GameDir: fixture.GameDir,
                DriverProfile: "TestDriver",
                TrustedPublicKey: fixture.KeyPair.PublicKey,
                EnableTurkishGameTranslation: true,
                EnableInGameHud: false),
            onWarning: unconfiguredWarnings.Add);

        Assert.Single(unconfiguredWarnings);
        Assert.Contains("rF Config.exe", unconfiguredWarnings[0], StringComparison.OrdinalIgnoreCase);
    }
}
