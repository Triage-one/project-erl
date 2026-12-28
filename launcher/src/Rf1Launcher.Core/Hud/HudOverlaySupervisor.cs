using System.Diagnostics;

namespace Rf1Launcher.Core.Hud;

/// <summary>
/// Discovery result for the bundled rFactor 1 in-game telemetry HUD overlay package.
/// </summary>
public sealed record HudDiscoveryResult(
    bool IsAvailable,
    string? HudDirectory,
    string? PythonwPath,
    string? EntryScriptPath,
    bool PluginsInstalled);

/// <summary>
/// Discovers, launches, configures, and cleanly shuts down the managed rFactor 1 in-game HUD overlay
/// (<c>rFChallenge99-02_v2\hud</c> with bundled <c>_python\pythonw.exe</c> and <c>Oyun Ici Paneller.pyw</c>).
/// </summary>
public sealed class HudOverlaySupervisor : IDisposable
{
    public const string AppMutexName = @"Local\RFactorOverlaysApp";
    public const string QuitEventName = @"Local\RFactorOverlaysQuit";
    public const string ShowEventName = @"Local\RFactorOverlaysShow";
    public const string EntryScriptName = "Oyun Ici Paneller.pyw";
    public static readonly string[] RequiredPluginDlls = ["rFactorSharedMemoryMap.dll", "RCCPitRecorder.dll"];

    private Process? _managedProcess;

    /// <summary>
    /// True while a managed HUD overlay process started by this supervisor is still running.
    /// </summary>
    public bool IsRunning => _managedProcess is { HasExited: false };

    /// <summary>
    /// Process ID of the currently running managed HUD overlay, if any.
    /// </summary>
    public int? ManagedProcessId => _managedProcess is { HasExited: false } ? _managedProcess.Id : null;

    /// <summary>
    /// Searches for the bundled HUD overlay installation relative to <paramref name="gameDir"/>
    /// (or at <paramref name="explicitHudDir"/> when provided) and verifies whether the required
    /// telemetry plugin DLLs are present in <c>Plugins\</c>.
    /// </summary>
    public static HudDiscoveryResult DiscoverHud(string gameDir, string? explicitHudDir = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);

        var fullGameDir = Path.GetFullPath(gameDir);
        var pluginsDir = Path.Combine(fullGameDir, "Plugins");
        var pluginsInstalled = Directory.Exists(pluginsDir)
            && RequiredPluginDlls.All(dll => File.Exists(Path.Combine(pluginsDir, dll)));

        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(explicitHudDir))
        {
            candidates.Add(Path.GetFullPath(explicitHudDir));
        }

        var parentDir = Path.GetDirectoryName(fullGameDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (!string.IsNullOrEmpty(parentDir))
        {
            candidates.Add(Path.Combine(parentDir, "hud"));
        }

        candidates.Add(Path.Combine(fullGameDir, "hud"));

        foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(candidate))
            {
                continue;
            }

            var pythonw = Path.Combine(candidate, "_python", "pythonw.exe");
            var script = Path.Combine(candidate, EntryScriptName);
            if (File.Exists(pythonw) && File.Exists(script))
            {
                return new HudDiscoveryResult(
                    IsAvailable: true,
                    HudDirectory: candidate,
                    PythonwPath: pythonw,
                    EntryScriptPath: script,
                    PluginsInstalled: pluginsInstalled);
            }
        }

        return new HudDiscoveryResult(
            IsAvailable: false,
            HudDirectory: null,
            PythonwPath: null,
            EntryScriptPath: null,
            PluginsInstalled: pluginsInstalled);
    }

    /// <summary>
    /// Returns <see langword="true"/> if any HUD overlay instance (config window or managed) currently
    /// holds the single-instance Win32 mutex <c>Local\RFactorOverlaysApp</c>.
    /// </summary>
    public static bool IsHudInstanceRunning()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            if (Mutex.TryOpenExisting(AppMutexName, out var existing))
            {
                existing.Dispose();
                return true;
            }
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
        catch
        {
            // Mutex does not exist.
        }

        return false;
    }

    /// <summary>
    /// Starts the in-game HUD overlay in silent managed mode attached to <paramref name="rfactorPid"/>.
    /// If a standalone HUD configuration window is currently holding <c>Local\RFactorOverlaysApp</c>,
    /// signals <c>Local\RFactorOverlaysQuit</c> and briefly waits for it to exit so managed mode starts cleanly.
    /// Returns <see langword="null"/> if the bundled HUD directory is not installed.
    /// </summary>
    public Process? StartManaged(string gameDir, int rfactorPid, string? explicitHudDir = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        if (rfactorPid <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rfactorPid), "rFactor PID must be positive.");
        }

        var discovery = DiscoverHud(gameDir, explicitHudDir);
        if (!discovery.IsAvailable || discovery.HudDirectory is null || discovery.PythonwPath is null || discovery.EntryScriptPath is null)
        {
            return null;
        }

        if (_managedProcess is { HasExited: false })
        {
            return _managedProcess;
        }

        _managedProcess?.Dispose();
        _managedProcess = null;

        EnsureNoConflictingInstanceBlocking(TimeSpan.FromSeconds(2));

        var fullGameDir = Path.GetFullPath(gameDir);
        var psi = CreateHudProcessStartInfo(discovery);
        psi.ArgumentList.Add(discovery.EntryScriptPath);
        psi.ArgumentList.Add("--managed");
        psi.ArgumentList.Add("--parent-pid");
        psi.ArgumentList.Add(rfactorPid.ToString());
        psi.ArgumentList.Add("--game-dir");
        psi.ArgumentList.Add(fullGameDir);

        var started = Process.Start(psi);
        if (started is null)
        {
            throw new InvalidOperationException("Failed to start bundled HUD pythonw.exe process.");
        }

        if (started.WaitForExit(350))
        {
            var exitCode = started.ExitCode;
            started.Dispose();
            throw new InvalidOperationException($"HUD overlay exited immediately after startup (exit code {exitCode}).");
        }

        _managedProcess = started;
        return _managedProcess;
    }

    /// <summary>
    /// Async version of <see cref="StartManaged"/> that performs any mutex handoff wait and immediate-exit check
    /// without blocking the caller's thread.
    /// </summary>
    public async Task<Process?> StartManagedAsync(
        string gameDir,
        int rfactorPid,
        string? explicitHudDir = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        if (rfactorPid <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rfactorPid), "rFactor PID must be positive.");
        }

        var discovery = DiscoverHud(gameDir, explicitHudDir);
        if (!discovery.IsAvailable || discovery.HudDirectory is null || discovery.PythonwPath is null || discovery.EntryScriptPath is null)
        {
            return null;
        }

        if (_managedProcess is { HasExited: false })
        {
            return _managedProcess;
        }

        _managedProcess?.Dispose();
        _managedProcess = null;

        await EnsureNoConflictingInstanceBlockingAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);

        var fullGameDir = Path.GetFullPath(gameDir);
        var psi = CreateHudProcessStartInfo(discovery);
        psi.ArgumentList.Add(discovery.EntryScriptPath);
        psi.ArgumentList.Add("--managed");
        psi.ArgumentList.Add("--parent-pid");
        psi.ArgumentList.Add(rfactorPid.ToString());
        psi.ArgumentList.Add("--game-dir");
        psi.ArgumentList.Add(fullGameDir);

        var started = Process.Start(psi);
        if (started is null)
        {
            throw new InvalidOperationException("Failed to start bundled HUD pythonw.exe process.");
        }

        try
        {
            using var checkCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            checkCts.CancelAfter(TimeSpan.FromMilliseconds(350));
            try
            {
                await started.WaitForExitAsync(checkCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // Still running after 350ms -> healthy startup.
            }

            if (started.HasExited)
            {
                var exitCode = started.ExitCode;
                started.Dispose();
                throw new InvalidOperationException($"HUD overlay exited immediately after startup (exit code {exitCode}).");
            }
        }
        catch
        {
            if (started.HasExited)
            {
                started.Dispose();
            }
            throw;
        }

        _managedProcess = started;
        return _managedProcess;
    }

    private static void EnsureNoConflictingInstanceBlocking(TimeSpan timeout)
    {
        if (!IsHudInstanceRunning())
        {
            return;
        }

        SignalQuitEvent();
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            if (!IsHudInstanceRunning())
            {
                return;
            }

            Thread.Sleep(100);
        }

        if (IsHudInstanceRunning())
        {
            throw new InvalidOperationException(
                "An existing HUD configuration window did not release its lock in time. Close the HUD window and try again.");
        }
    }

    private static async Task EnsureNoConflictingInstanceBlockingAsync(TimeSpan timeout, CancellationToken ct)
    {
        if (!IsHudInstanceRunning())
        {
            return;
        }

        SignalQuitEvent();
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            ct.ThrowIfCancellationRequested();
            if (!IsHudInstanceRunning())
            {
                return;
            }

            await Task.Delay(100, ct).ConfigureAwait(false);
        }

        if (IsHudInstanceRunning())
        {
            throw new InvalidOperationException(
                "An existing HUD configuration window did not release its lock in time. Close the HUD window and try again.");
        }
    }

    /// <summary>
    /// Launches the interactive HUD configuration window so the player can toggle or arrange panels.
    /// </summary>
    public Process? LaunchConfigurationWindow(string gameDir, string? explicitHudDir = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);

        var discovery = DiscoverHud(gameDir, explicitHudDir);
        if (!discovery.IsAvailable || discovery.HudDirectory is null || discovery.PythonwPath is null || discovery.EntryScriptPath is null)
        {
            throw new FileNotFoundException(
                "Bundled HUD overlay package (hud\\_python\\pythonw.exe and Oyun Ici Paneller.pyw) was not found.");
        }

        var fullGameDir = Path.GetFullPath(gameDir);
        var psi = CreateHudProcessStartInfo(discovery);
        psi.ArgumentList.Add(discovery.EntryScriptPath);
        psi.ArgumentList.Add("--game-dir");
        psi.ArgumentList.Add(fullGameDir);

        return Process.Start(psi);
    }

    /// <summary>
    /// Cleanly stops the managed HUD overlay by signaling Win32 event <c>Local\RFactorOverlaysQuit</c>,
    /// awaiting graceful exit, and falling back to window close / process termination if unresponsive.
    /// </summary>
    public async Task StopManagedAsync(TimeSpan? gracefulTimeout = null, CancellationToken ct = default)
    {
        var proc = _managedProcess;
        _managedProcess = null;
        if (proc is null)
        {
            return;
        }

        SignalQuitEvent();

        try
        {
            if (!proc.HasExited)
            {
                var timeout = gracefulTimeout ?? TimeSpan.FromSeconds(3);
                using var waitCts = new CancellationTokenSource(timeout);
                try
                {
                    await proc.WaitForExitAsync(waitCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Timed out waiting for graceful event exit; fall back below.
                }
            }

            if (!proc.HasExited)
            {
                try
                {
                    proc.CloseMainWindow();
                    using var closeCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                    await proc.WaitForExitAsync(closeCts.Token).ConfigureAwait(false);
                }
                catch
                {
                    // Ignore and escalate to Kill below.
                }
            }

            if (!proc.HasExited)
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Process may have exited concurrently.
                }
            }
        }
        finally
        {
            proc.Dispose();
        }
    }

    /// <summary>
    /// Signals the Win32 named event <c>Local\RFactorOverlaysQuit</c> to ask a running HUD instance to exit cleanly.
    /// </summary>
    public static bool SignalQuitEvent() => TrySignalNamedEvent(QuitEventName);

    /// <summary>
    /// Signals the Win32 named event <c>Local\RFactorOverlaysShow</c> to bring a running HUD configuration window to front.
    /// </summary>
    public static bool SignalShowEvent() => TrySignalNamedEvent(ShowEventName);

    public void Dispose()
    {
        var proc = _managedProcess;
        _managedProcess = null;
        if (proc is not null)
        {
            SignalQuitEvent();
            try
            {
                if (!proc.HasExited)
                {
                    if (!proc.WaitForExit(1500))
                    {
                        proc.Kill(entireProcessTree: true);
                    }
                }
            }
            catch
            {
                // Best-effort cleanup on dispose.
            }
            finally
            {
                proc.Dispose();
            }
        }
    }

    private static ProcessStartInfo CreateHudProcessStartInfo(HudDiscoveryResult discovery)
    {
        var psi = new ProcessStartInfo(discovery.PythonwPath!)
        {
            WorkingDirectory = discovery.HudDirectory!,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        // Isolate bundled Python 3.13 & Tcl/Tk 8.6 from host Python/Anaconda/OSGeo4W environment variables.
        var pythonDir = Path.GetDirectoryName(discovery.PythonwPath!);
        if (!string.IsNullOrEmpty(pythonDir))
        {
            psi.Environment["PYTHONHOME"] = pythonDir;
        }
        psi.Environment.Remove("PYTHONPATH");
        psi.Environment.Remove("PYTHONSTARTUP");
        psi.Environment.Remove("PYTHONUSERBASE");
        psi.Environment.Remove("TCL_LIBRARY");
        psi.Environment.Remove("TK_LIBRARY");
        return psi;
    }

    private static bool TrySignalNamedEvent(string eventName)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            if (EventWaitHandle.TryOpenExisting(eventName, out var waitHandle))
            {
                using (waitHandle)
                {
                    return waitHandle.Set();
                }
            }
        }
        catch
        {
            // Ignore when event does not exist or cannot be opened.
        }

        return false;
    }
}
