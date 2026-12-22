using System.ComponentModel;
using Rf1Launcher.Core.Monitoring;
using Rf1Launcher.Tests.TestSupport;
using Xunit;

namespace Rf1Launcher.Tests;

public sealed class RuntimeIntegrityMonitorTests
{
    private sealed class StubModuleScanner(IReadOnlyList<string> modules, IReadOnlyList<string> processes)
        : IProcessModuleScanner
    {
        public IReadOnlyList<string> GetModules(int pid) => modules;
        public IReadOnlyList<string> GetRunningProcessNames() => processes;
    }

    [Fact]
    public void ScanOnce_FlagsUnexpectedInjectedModule_WhileAllowingManifestAndSystemModules()
    {
        using var fixture = new MockGameFixture();
        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var system32Dll = Path.Combine(winDir, "System32", "kernel32.dll");
        var sysWow64Dll = Path.Combine(winDir, "SysWOW64", "ntdll.dll");
        var verifiedGameExe = Path.Combine(fixture.GameDir, "rFactor.exe");
        var verifiedPlugin = Path.Combine(fixture.GameDir, "Plugins", "RFE", "RFE.dll");
        var injectedDll = @"C:\Temp\evil_inject.dll";

        var manifestPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "rFactor.exe",
            "Plugins/RFE/RFE.dll"
        };

        var scanner = new StubModuleScanner(
            [verifiedGameExe, verifiedPlugin, system32Dll, sysWow64Dll, injectedDll],
            ["explorer", "svchost"]);

        var monitor = new RuntimeIntegrityMonitor(scanner);
        var events = new List<TamperDetectedEventArgs>();
        monitor.TamperDetected += (_, e) => events.Add(e);

        var scan = monitor.ScanOnce(pid: 1234, fixture.GameDir, manifestPaths);

        Assert.False(scan.IsClean);
        Assert.False(monitor.IsClean);
        Assert.Single(scan.UnauthorizedModules);
        Assert.Equal(injectedDll, scan.UnauthorizedModules[0]);
        Assert.Empty(scan.SuspiciousProcesses);

        var ev = Assert.Single(events);
        Assert.Equal(TamperReason.UnexpectedLoadedModule, ev.Reason);
        Assert.Equal(injectedDll, ev.Target);
    }

    [Fact]
    public void ScanOnce_AllowsOnlyManifestVerifiedAndSystemModules()
    {
        using var fixture = new MockGameFixture();
        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var scanner = new StubModuleScanner(
            [
                Path.Combine(fixture.GameDir, "rFactor.exe"),
                Path.Combine(fixture.GameDir, "Plugins", "RFE", "RFE.dll"),
                Path.Combine(winDir, "System32", "user32.dll"),
                Path.Combine(winDir, "SysWOW64", "wow64.dll")
            ],
            ["explorer"]);

        var manifestPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "rFactor.exe",
            "Plugins/RFE/RFE.dll"
        };

        var monitor = new RuntimeIntegrityMonitor(scanner);
        var scan = monitor.ScanOnce(pid: 1234, fixture.GameDir, manifestPaths);

        Assert.True(scan.IsClean);
        Assert.Empty(scan.UnauthorizedModules);
        Assert.Empty(scan.SuspiciousProcesses);
    }

    [Fact]
    public void Win32ModuleEnumerator_LiveCurrentProcess_ReturnsLoadedModulesAndProcesses()
    {
        var enumerator = new Win32ModuleEnumerator();
        var modules = enumerator.GetModules(Environment.ProcessId);
        var processes = enumerator.GetRunningProcessNames();

        Assert.NotEmpty(modules);
        Assert.Contains(modules, m => m.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || m.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
        Assert.NotEmpty(processes);
    }

    [Fact]
    public void ScanOnce_AllowsRfactorTrymediaDrmTempStub_WhileStillBlockingTempDlls()
    {
        using var fixture = new MockGameFixture();
        var tempRoot = Path.GetTempPath();
        var trymediaStub = Path.Combine(tempRoot, "~e5.0001.dir.0000", "~df394b.tmp");
        var trymediaStubUpper = Path.Combine(tempRoot, "~E5.A1B2.DIR.00FF", "~DF9A0C.TMP");

        var manifestPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "rFactor.exe"
        };

        var cleanScanner = new StubModuleScanner(
            [
                Path.Combine(fixture.GameDir, "rFactor.exe"),
                trymediaStub,
                trymediaStubUpper
            ],
            ["explorer"]);

        var cleanMonitor = new RuntimeIntegrityMonitor(cleanScanner);
        var cleanScan = cleanMonitor.ScanOnce(pid: 1234, fixture.GameDir, manifestPaths);

        Assert.True(cleanScan.IsClean);
        Assert.Empty(cleanScan.UnauthorizedModules);

        var tempCheatDll = Path.Combine(tempRoot, "cheat.dll");
        var evilInDrmDir = Path.Combine(tempRoot, "~e5.0001.dir.0000", "evil.dll");
        var spoofedDllExt = Path.Combine(tempRoot, "~e5.0001.dir.0000", "~df394b.dll");
        var randomTmp = Path.Combine(tempRoot, "random.tmp");
        var outsideTempStub = @"C:\NotTemp\~e5.0001.dir.0000\~df394b.tmp";

        var dirtyScanner = new StubModuleScanner(
            [
                Path.Combine(fixture.GameDir, "rFactor.exe"),
                trymediaStub,
                tempCheatDll,
                evilInDrmDir,
                spoofedDllExt,
                randomTmp,
                outsideTempStub
            ],
            ["explorer"]);

        var dirtyMonitor = new RuntimeIntegrityMonitor(dirtyScanner);
        var dirtyScan = dirtyMonitor.ScanOnce(pid: 1234, fixture.GameDir, manifestPaths);

        Assert.False(dirtyScan.IsClean);
        Assert.Equal(5, dirtyScan.UnauthorizedModules.Count);
        Assert.DoesNotContain(trymediaStub, dirtyScan.UnauthorizedModules);
        Assert.Contains(tempCheatDll, dirtyScan.UnauthorizedModules);
        Assert.Contains(evilInDrmDir, dirtyScan.UnauthorizedModules);
        Assert.Contains(spoofedDllExt, dirtyScan.UnauthorizedModules);
        Assert.Contains(randomTmp, dirtyScan.UnauthorizedModules);
        Assert.Contains(outsideTempStub, dirtyScan.UnauthorizedModules);
    }

    private sealed class SequenceModuleScanner(
        Queue<Func<IReadOnlyList<string>>> moduleSteps,
        IReadOnlyList<string> processes) : IProcessModuleScanner
    {
        public IReadOnlyList<string> GetModules(int pid) => moduleSteps.Dequeue()();
        public IReadOnlyList<string> GetRunningProcessNames() => processes;
    }

    [Fact]
    public void ScanOnce_IgnoresUpToTwoTransientWin32Error299_ResetsOnSuccess_TripsOnThirdConsecutiveFailure()
    {
        using var fixture = new MockGameFixture();
        var gameExe = Path.Combine(fixture.GameDir, "rFactor.exe");
        var manifestPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "rFactor.exe"
        };

        var steps = new Queue<Func<IReadOnlyList<string>>>(new Func<IReadOnlyList<string>>[]
        {
            // Two transient Win32 error 299 (ERROR_PARTIAL_COPY) failures during DRM unpack -> ignored
            () => throw new Win32Exception(299, "CreateToolhelp32Snapshot failed with Win32 error 299."),
            () => throw new Win32Exception(299, "CreateToolhelp32Snapshot failed with Win32 error 299."),
            // Success resets the consecutive failure counter
            () => [gameExe],
            // Two more transient failures (299 + 24 ERROR_BAD_LENGTH) -> still ignored because counter reset
            () => throw new Win32Exception(299, "CreateToolhelp32Snapshot failed with Win32 error 299."),
            () => throw new Win32Exception(24, "CreateToolhelp32Snapshot failed with Win32 error 24."),
            // Third consecutive transient failure -> MUST trip ModuleScanFailed
            () => throw new Win32Exception(299, "CreateToolhelp32Snapshot failed with Win32 error 299.")
        });

        var scanner = new SequenceModuleScanner(steps, ["explorer"]);
        var monitor = new RuntimeIntegrityMonitor(scanner);
        var events = new List<TamperDetectedEventArgs>();
        monitor.TamperDetected += (_, e) => events.Add(e);

        // Scans 1-2: transient errors ignored
        Assert.True(monitor.ScanOnce(pid: 4321, fixture.GameDir, manifestPaths).IsClean);
        Assert.True(monitor.ScanOnce(pid: 4321, fixture.GameDir, manifestPaths).IsClean);
        Assert.Empty(events);
        Assert.True(monitor.IsClean);

        // Scan 3: clean scan resets consecutive counter
        Assert.True(monitor.ScanOnce(pid: 4321, fixture.GameDir, manifestPaths).IsClean);
        Assert.Empty(events);

        // Scans 4-5: two transient errors after reset still ignored
        Assert.True(monitor.ScanOnce(pid: 4321, fixture.GameDir, manifestPaths).IsClean);
        Assert.True(monitor.ScanOnce(pid: 4321, fixture.GameDir, manifestPaths).IsClean);
        Assert.Empty(events);
        Assert.True(monitor.IsClean);

        // Scan 6: third consecutive transient failure trips ModuleScanFailed
        var sixth = monitor.ScanOnce(pid: 4321, fixture.GameDir, manifestPaths);
        Assert.False(sixth.IsClean);
        Assert.False(monitor.IsClean);
        var ev = Assert.Single(events);
        Assert.Equal(TamperReason.ModuleScanFailed, ev.Reason);
        Assert.Equal("PID:4321", ev.Target);
    }

    [Fact]
    public void ScanOnce_AllowsNaturalPointTrackIrClientDll_WhileBlockingUnsignedNonSystemAndRogueGameDirDlls()
    {
        using var fixture = new MockGameFixture();
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var trackIrDll = Path.Combine(pf86, "NaturalPoint", "TrackIR5", "NPClient.dll");
        var spoofedTrackIrInTemp = Path.Combine(Path.GetTempPath(), "NaturalPoint", "NPClient.dll");
        var rogueGameDll = Path.Combine(fixture.GameDir, "Plugins", "rogue_unlisted.dll");

        var manifestPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "rFactor.exe"
        };

        var cleanScanner = new StubModuleScanner(
            [Path.Combine(fixture.GameDir, "rFactor.exe"), trackIrDll],
            ["explorer"]);
        var cleanMonitor = new RuntimeIntegrityMonitor(cleanScanner);
        var cleanScan = cleanMonitor.ScanOnce(pid: 1234, fixture.GameDir, manifestPaths);
        Assert.True(cleanScan.IsClean);
        Assert.Empty(cleanScan.UnauthorizedModules);

        var dirtyScanner = new StubModuleScanner(
            [Path.Combine(fixture.GameDir, "rFactor.exe"), trackIrDll, spoofedTrackIrInTemp, rogueGameDll],
            ["explorer"]);
        var dirtyMonitor = new RuntimeIntegrityMonitor(dirtyScanner);
        var dirtyScan = dirtyMonitor.ScanOnce(pid: 1234, fixture.GameDir, manifestPaths);
        Assert.False(dirtyScan.IsClean);
        Assert.Contains(spoofedTrackIrInTemp, dirtyScan.UnauthorizedModules);
        Assert.Contains(rogueGameDll, dirtyScan.UnauthorizedModules);
        Assert.DoesNotContain(trackIrDll, dirtyScan.UnauthorizedModules);
    }
}
