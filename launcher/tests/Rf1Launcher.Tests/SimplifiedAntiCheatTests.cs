using System.ComponentModel;
using Rf1Launcher.Core.Companion;
using Rf1Launcher.Core.Dedicated;
using Rf1Launcher.Tests.TestSupport;
using Xunit;

namespace Rf1Launcher.Tests;

public sealed class SimplifiedAntiCheatTests
{
    [Fact]
    public async Task BlankOrNullPassword_ClearsJoinPassword_InIsolatedMultiplayerIni()
    {
        using var fixture = new MockGameFixture();
        var fullPlr = Path.Combine(fixture.GameDir, "UserData", "TestDriver", "TestDriver.plr");
        MockGameFixture.WriteText(fullPlr,
            "[ DRIVER ]\r\nGame Description=\"F1_Challenge.rfm\"\r\n\r\n[ Graphic Options ]\r\nFull Screen=\"1\"\r\n");

        var isolatedRoot = Path.Combine(fixture.RootDir, "isolated-dedicated-blank");
        using var supervisor = new DedicatedServerSupervisor(isolatedRuntimeRootOverride: isolatedRoot);

        // Seed an old forced password in isolated Multiplayer.ini first
        var runtimeDir = supervisor.PrepareIsolatedRuntime(fixture.GameDir, "TestDriver");
        var mpPath = Path.Combine(runtimeDir, "UserData", "TestDriver", "Multiplayer.ini");
        MockGameFixture.WriteText(mpPath,
            "[ Multiplayer Server Options ]\r\nJoin Password=\"stalehex99\"\r\nMax MP Players=\"16\"\r\n");

        // StartAsync writes Multiplayer.ini before Process.Start; mock exe is non-PE so Process.Start throws Win32Exception.
        try
        {
            await supervisor.StartAsync(
                new DedicatedServerOptions(fixture.GameDir, "TestDriver", "F1_Challenge", 20, 34397),
                initialJoinPassword: null);
        }
        catch (Win32Exception)
        {
            // Expected on mock non-executable file.
        }

        var values = new RfactorConfigManager().ReadIniValues(mpPath);
        Assert.True(values.TryGetValue("Join Password", out var pwd));
        Assert.Equal(string.Empty, pwd);
        Assert.Null(supervisor.ActiveJoinPassword);
    }

    [Fact]
    public async Task ManualPassword_IsPreserved_WhenExplicitlyProvided()
    {
        using var fixture = new MockGameFixture();
        var fullPlr = Path.Combine(fixture.GameDir, "UserData", "TestDriver", "TestDriver.plr");
        MockGameFixture.WriteText(fullPlr,
            "[ DRIVER ]\r\nGame Description=\"F1_Challenge.rfm\"\r\n\r\n[ Graphic Options ]\r\nFull Screen=\"1\"\r\n");

        var isolatedRoot = Path.Combine(fixture.RootDir, "isolated-dedicated-manual");
        using var supervisor = new DedicatedServerSupervisor(isolatedRuntimeRootOverride: isolatedRoot);

        try
        {
            await supervisor.StartAsync(
                new DedicatedServerOptions(fixture.GameDir, "TestDriver", "F1_Challenge", 20, 34397),
                initialJoinPassword: "  League2026  ");
        }
        catch (Win32Exception)
        {
            // Expected on mock non-executable file.
        }

        var mpPath = Path.Combine(isolatedRoot, "UserData", "TestDriver", "Multiplayer.ini");
        var values = new RfactorConfigManager().ReadIniValues(mpPath);
        Assert.True(values.TryGetValue("Join Password", out var pwd));
        Assert.Equal("League2026", pwd);

        var plrPath = Path.Combine(isolatedRoot, "UserData", "TestDriver", "TestDriver.plr");
        var plrValues = new RfactorConfigManager().ReadIniValues(plrPath);
        Assert.Equal("0", plrValues["MULTI Formation Lap"]);
        Assert.Equal("0", plrValues["QUICK Formation Lap"]);
        Assert.Equal("0", plrValues["MULTI Reconnaissance"]);
        Assert.Equal("10", plrValues["Force Formation"]);
    }

    [Fact]
    public void AdminCommandBuilder_BuildsExactCommands_AndSanitizesInput()
    {
        Assert.Equal("/kick Ayrton Senna", RfactorAdminCommandBuilder.BuildKickCommand("Ayrton\"Senna\r\n"));
        Assert.Equal("/ban BadDriver", RfactorAdminCommandBuilder.BuildBanCommand("  BadDriver\0\n "));
        Assert.Equal("/dq Test Driver", RfactorAdminCommandBuilder.BuildDqCommand("Test\tDriver".Replace('\t', ' ')));
        Assert.Equal("/nextsession", RfactorAdminCommandBuilder.BuildNextSessionCommand());
        Assert.Equal("/restartrace", RfactorAdminCommandBuilder.BuildRestartRaceCommand());
        Assert.Equal("/addai", RfactorAdminCommandBuilder.BuildAddAiCommand());
        Assert.Equal("/admin secret123", RfactorAdminCommandBuilder.BuildAdminLoginCommand("secret123\r\n"));
        Assert.Equal("Safety car deployed!", RfactorAdminCommandBuilder.BuildAnnounceMessage("Safety car\n\"deployed!\""));

        Assert.Throws<ArgumentException>(() => RfactorAdminCommandBuilder.BuildKickCommand("  \r\n\" "));
    }

    [Fact]
    public void ActiveDriverTracker_TracksHashStatus_NonBlockingWarnings_AndPrunesInactiveDrivers()
    {
        var tracker = new ActiveDriverTracker(inactivityTimeout: TimeSpan.FromSeconds(30));
        var t0 = new DateTimeOffset(2026, 12, 25, 16, 0, 0, TimeSpan.Zero);

        tracker.RegisterJoin("t1", "DriverOne", "10.0.0.1", hashMatch: true, status: "Matched", warningNote: null, t0.AddHours(1), t0);
        tracker.RegisterJoin("t2", "DriverTwo", "10.0.0.2", hashMatch: false, status: "Mismatch", warningNote: "Manifest hash mismatch", t0.AddHours(1), t0);

        // Heartbeat with integrity warning must NOT kick or delete the ticket in simplified non-blocking mode.
        var hb = tracker.RecordHeartbeat(
            new HeartbeatRequest("t1", LeaseActive: true, Wow64Clean: false, UnauthorizedModules: ["bad.dll"], SuspiciousProcesses: []),
            "10.0.0.1",
            t0.AddSeconds(10));

        Assert.True(hb.Continue);
        Assert.True(hb.Allowed);
        Assert.Equal("Warning", hb.Status);
        Assert.True(hb.HashMatch);
        Assert.Contains("WOW64", hb.Warning);

        var activeAt10s = tracker.GetActiveDrivers(t0.AddSeconds(10));
        Assert.Equal(2, activeAt10s.Count);
        Assert.Equal("DriverOne", activeAt10s[0].DriverName);
        Assert.Equal("Warning", activeAt10s[0].Status);
        Assert.Equal("DriverTwo", activeAt10s[1].DriverName);
        Assert.Equal("Mismatch", activeAt10s[1].Status);
        Assert.False(activeAt10s[1].HashMatch);

        // At t0 + 35s, DriverTwo (last seen at t0) is pruned due to >30s inactivity, while DriverOne (last seen at t0+10s) remains.
        var activeAt35s = tracker.GetActiveDrivers(t0.AddSeconds(35));
        Assert.Single(activeAt35s);
        Assert.Equal("DriverOne", activeAt35s[0].DriverName);

        // Explicit manual dismiss removes DriverOne.
        Assert.True(tracker.DismissDriver("t1"));
        Assert.Empty(tracker.GetActiveDrivers(t0.AddSeconds(35)));
    }
}
