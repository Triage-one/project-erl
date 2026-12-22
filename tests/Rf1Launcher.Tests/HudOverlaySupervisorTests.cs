using Rf1Launcher.Core.Hud;
using Rf1Launcher.Tests.TestSupport;
using Xunit;

namespace Rf1Launcher.Tests;

public sealed class HudOverlaySupervisorTests
{
    [Fact]
    public void DiscoverHud_FindsSiblingHudDirectory_AndDetectsPluginPresence()
    {
        using var fixture = new MockGameFixture();

        // Create sibling hud\ next to rFactor\ (matching rFChallenge99-02_v2\hud\)
        var siblingHudDir = Path.Combine(fixture.RootDir, "hud");
        var pythonwPath = Path.Combine(siblingHudDir, "_python", "pythonw.exe");
        var entryScriptPath = Path.Combine(siblingHudDir, HudOverlaySupervisor.EntryScriptName);
        MockGameFixture.WriteText(pythonwPath, "mock-pythonw");
        MockGameFixture.WriteText(entryScriptPath, "# mock hud script");

        // Initially telemetry plugin DLLs are not installed
        var beforePlugins = HudOverlaySupervisor.DiscoverHud(fixture.GameDir);
        Assert.True(beforePlugins.IsAvailable);
        Assert.Equal(Path.GetFullPath(siblingHudDir), beforePlugins.HudDirectory);
        Assert.Equal(Path.GetFullPath(pythonwPath), beforePlugins.PythonwPath);
        Assert.Equal(Path.GetFullPath(entryScriptPath), beforePlugins.EntryScriptPath);
        Assert.False(beforePlugins.PluginsInstalled);

        // Installing only one of the two required plugin DLLs is still incomplete
        MockGameFixture.WriteText(
            Path.Combine(fixture.GameDir, "Plugins", "rFactorSharedMemoryMap.dll"),
            "mock-shared-memory-plugin");
        var partialPlugins = HudOverlaySupervisor.DiscoverHud(fixture.GameDir);
        Assert.True(partialPlugins.IsAvailable);
        Assert.False(partialPlugins.PluginsInstalled);

        // Installing both required plugin DLLs reports PluginsInstalled = true
        MockGameFixture.WriteText(
            Path.Combine(fixture.GameDir, "Plugins", "RCCPitRecorder.dll"),
            "mock-pit-recorder-plugin");
        var afterPlugins = HudOverlaySupervisor.DiscoverHud(fixture.GameDir);
        Assert.True(afterPlugins.IsAvailable);
        Assert.True(afterPlugins.PluginsInstalled);
    }

    [Fact]
    public void DiscoverHud_SupportsExplicitHudDirOverride_AndReportsUnavailableWhenEntryMissing()
    {
        using var fixture = new MockGameFixture();

        // Install both required plugins
        MockGameFixture.WriteText(Path.Combine(fixture.GameDir, "Plugins", "rFactorSharedMemoryMap.dll"), "mock-shm");
        MockGameFixture.WriteText(Path.Combine(fixture.GameDir, "Plugins", "RCCPitRecorder.dll"), "mock-pit");

        // Missing HUD directory -> IsAvailable = false, PluginsInstalled = true
        var missing = HudOverlaySupervisor.DiscoverHud(fixture.GameDir);
        Assert.False(missing.IsAvailable);
        Assert.Null(missing.HudDirectory);
        Assert.True(missing.PluginsInstalled);

        // Explicit custom HUD directory missing entry script -> still unavailable
        var customHudDir = Path.Combine(fixture.RootDir, "custom-hud");
        MockGameFixture.WriteText(Path.Combine(customHudDir, "_python", "pythonw.exe"), "mock-pythonw");
        var incomplete = HudOverlaySupervisor.DiscoverHud(fixture.GameDir, customHudDir);
        Assert.False(incomplete.IsAvailable);

        // Adding Oyun Ici Paneller.pyw completes discovery
        var scriptPath = Path.Combine(customHudDir, HudOverlaySupervisor.EntryScriptName);
        MockGameFixture.WriteText(scriptPath, "# custom hud");
        var discovered = HudOverlaySupervisor.DiscoverHud(fixture.GameDir, customHudDir);
        Assert.True(discovered.IsAvailable);
        Assert.Equal(Path.GetFullPath(customHudDir), discovered.HudDirectory);
        Assert.Equal(Path.GetFullPath(scriptPath), discovered.EntryScriptPath);
        Assert.True(discovered.PluginsInstalled);
    }

    [Fact]
    public async Task DisposeAndStopManaged_WithoutOwnedProcess_DoesNotSignalGlobalQuitEvent()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var quitEvent = new EventWaitHandle(
            initialState: false,
            EventResetMode.ManualReset,
            HudOverlaySupervisor.QuitEventName,
            out var createdNew);

        if (!createdNew)
        {
            // A live HUD instance is running on this machine; avoid interfering with it.
            return;
        }

        using (var supervisor = new HudOverlaySupervisor())
        {
            await supervisor.StopManagedAsync();
        }

        Assert.False(quitEvent.WaitOne(0));
    }

    [Fact]
    public void IsHudInstanceRunning_ReflectsAppMutexState()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        if (HudOverlaySupervisor.IsHudInstanceRunning())
        {
            // A live HUD instance is already running on this machine.
            return;
        }

        using (var mutex = new Mutex(initiallyOwned: true, HudOverlaySupervisor.AppMutexName, out var createdNew))
        {
            if (createdNew)
            {
                Assert.True(HudOverlaySupervisor.IsHudInstanceRunning());
                mutex.ReleaseMutex();
            }
        }

        Assert.False(HudOverlaySupervisor.IsHudInstanceRunning());
    }
}
