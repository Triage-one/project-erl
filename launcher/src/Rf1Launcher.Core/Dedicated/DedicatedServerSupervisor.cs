using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using Rf1Launcher.Core.Launching;
using Rf1Launcher.Core.Networking;

namespace Rf1Launcher.Core.Dedicated;

/// <summary>
/// Options for launching and supervising rFactor Dedicated.exe.
/// </summary>
public sealed record DedicatedServerOptions(
    string GameDir,
    string Profile,
    string ModName = "F1_Challenge",
    int MaxPlayers = 30,
    int GamePort = 34397,
    int? QueryPort = null);

/// <summary>
/// Snapshot of the supervised dedicated server process and port reachability.
/// </summary>
public sealed record DedicatedServerStatus(
    bool IsRunning,
    int? ProcessId,
    TimeSpan? Uptime,
    bool PortReachable,
    string? CurrentJoinPasswordRedacted);

/// <summary>
/// Starts, monitors, syncs join passwords for, and stops rFactor Dedicated.exe inside an
/// isolated runtime directory so same-PC Dedicated + Client sessions never collide on
/// <c>$rFactorShared$</c>, <c>RCCPitRecorder</c>, <c>RFEWeather</c>/<c>RFETire</c> files,
/// or <c>UserData\&lt;Profile&gt;</c> while keeping <c>rFactor\</c> and <c>manifest.json</c> untouched.
/// </summary>
public sealed class DedicatedServerSupervisor : IDisposable
{
    private static readonly HashSet<string> ExcludedDedicatedPlugins = new(StringComparer.OrdinalIgnoreCase)
    {
        "rFactorSharedMemoryMap.dll",
        "RCCPitRecorder.dll",
        "rFactorTrackIRPlugin.dll"
    };

    private static readonly string[] AssetDirectoriesToJunction =
    [
        "GameData",
        "ModData",
        "rFm",
        "Support",
        "UIData",
        "MovieFiles",
        "ReplayFridge"
    ];

    private static readonly string[] DedicatedRootFiles =
    [
        "rFactor Dedicated.exe",
        "rFactor.exe",
        "binkw32.dll",
        "mss32.dll",
        "libmysql.dll",
        "dsetup.dll",
        "DrmStubKey",
        "DRMStub-AM.txt",
        "Config.ini"
    ];

    private readonly RfactorConfigManager _configManager;
    private readonly ServerProbeService _probeService;
    private readonly string? _isolatedRuntimeRootOverride;
    private Process? _process;
    private DedicatedServerOptions? _options;
    private string? _activeRuntimeDir;
    private DateTimeOffset? _startedUtc;
    private bool _hasJoinPassword;
    private string? _activeJoinPassword;
    private nint? _activeServerAffinityMask;

    /// <summary>
    /// Whether the supervised local dedicated server process is currently running.
    /// </summary>
    public bool IsRunning => _process is { HasExited: false };

    /// <summary>
    /// CPU affinity bitmask assigned to the running local dedicated server, if any.
    /// </summary>
    public nint? ActiveServerAffinityMask => IsRunning ? _activeServerAffinityMask : null;

    /// <summary>
    /// Active plaintext join password for the currently running local server instance, if set.
    /// </summary>
    public string? ActiveJoinPassword => _process is { HasExited: false } ? _activeJoinPassword : null;

    /// <summary>
    /// TCP simulation port configured on the currently running server instance, if any.
    /// </summary>
    public int? RunningGamePort => _process is { HasExited: false } ? _options?.GamePort : null;

    /// <summary>
    /// Isolated runtime directory currently used by the supervised dedicated server, if initialized.
    /// </summary>
    public string? ActiveRuntimeDirectory => _activeRuntimeDir;

    public DedicatedServerSupervisor(
        RfactorConfigManager? configManager = null,
        ServerProbeService? probeService = null,
        string? isolatedRuntimeRootOverride = null)
    {
        _configManager = configManager ?? new RfactorConfigManager();
        _probeService = probeService ?? new ServerProbeService();
        _isolatedRuntimeRootOverride = isolatedRuntimeRootOverride;
    }

    /// <summary>
    /// Builds the explicit CLI argument string for <c>rFactor Dedicated.exe</c> with mandatory literal quotes
    /// around <c>+profile</c> (rFactor 1 parses <c>+profile "</c> literally and has no <c>+mod</c> switch)
    /// and <c>+fullproc</c> so rFactor 1 does not self-pin to Logical Core 0.
    /// </summary>
    public static string BuildDedicatedArguments(string profile, int maxPlayers)
    {
        GameProcessLauncher.ValidateQuotedToken(profile, nameof(profile));
        if (maxPlayers <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPlayers), "MaxPlayers must be positive.");
        }

        return $"+profile \"{profile}\" +maxplayers {maxPlayers} +oneclick +fullproc";
    }

    /// <summary>
    /// Computes a dedicated non-Core-0 logical-core affinity mask (upper 2 logical cores) for
    /// <c>rFactor Dedicated.exe</c> on systems with at least 4 logical processors.
    /// </summary>
    public static nint? ComputeDedicatedAffinityMask(int processorCount)
    {
        if (processorCount < 4)
        {
            return null;
        }

        var usableBits = Math.Min(processorCount, 63);
        var mask = (1L << (usableBits - 1)) | (1L << (usableBits - 2));
        return (nint)mask;
    }

    /// <summary>
    /// Computes a disjoint non-Core-0 logical-core affinity mask for the local host's <c>rFactor.exe</c>
    /// client so it never shares Logical Core 0 or the Dedicated Server's cores.
    /// </summary>
    public static nint? ComputeClientDisjointAffinityMask(int processorCount)
    {
        var serverMask = ComputeDedicatedAffinityMask(processorCount);
        if (!serverMask.HasValue)
        {
            return null;
        }

        var usableBits = Math.Min(processorCount, 63);
        var allMask = usableBits == 63 ? long.MaxValue : ((1L << usableBits) - 1L);
        var clientMask = allMask & ~1L & ~(long)serverMask.Value;
        return clientMask != 0 ? (nint)clientMask : null;
    }

    /// <summary>
    /// Computes the deterministic isolated runtime directory path for <paramref name="gameDir"/>.
    /// </summary>
    public string GetIsolatedRuntimeDirectory(string gameDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        if (!string.IsNullOrWhiteSpace(_isolatedRuntimeRootOverride))
        {
            return Path.GetFullPath(_isolatedRuntimeRootOverride);
        }

        var normalized = Path.GetFullPath(gameDir)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .ToLowerInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..8].ToLowerInvariant();
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Rf1Launcher",
            "dedicated-runtime",
            hash);
    }

    /// <summary>
    /// Materializes or refreshes an isolated runtime directory for <c>rFactor Dedicated.exe</c>
    /// containing NTFS junctions to read-only game asset folders, copied core server binaries,
    /// writable <c>UserData\</c> and <c>Plugins\RFE\</c>, and a filtered <c>Plugins\</c> folder
    /// that omits <c>rFactorSharedMemoryMap.dll</c> and <c>RCCPitRecorder.dll</c>.
    /// Leaves <paramref name="gameDir"/> completely untouched.
    /// </summary>
    public string PrepareIsolatedRuntime(string gameDir, string profile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        GameProcessLauncher.ValidateQuotedToken(profile, nameof(profile));

        var fullGameDir = Path.GetFullPath(gameDir);
        var sourceExe = Path.Combine(fullGameDir, "rFactor Dedicated.exe");
        if (!File.Exists(sourceExe))
        {
            throw new FileNotFoundException($"rFactor Dedicated.exe not found at '{sourceExe}'.", sourceExe);
        }

        if (!_configManager.HasValidProfile(fullGameDir, profile))
        {
            throw new InvalidOperationException(
                $"Driver profile '{profile}' does not exist or is incomplete under 'UserData\\{profile}\\{profile}.plr'. Create a driver profile first before starting the dedicated server.");
        }

        var runtimeDir = GetIsolatedRuntimeDirectory(fullGameDir);
        Directory.CreateDirectory(runtimeDir);

        // 1. Copy server executable, required root DLLs, and Config.ini (only if missing or changed).
        foreach (var fileName in DedicatedRootFiles)
        {
            var src = Path.Combine(fullGameDir, fileName);
            if (File.Exists(src))
            {
                CopyFileIfChanged(src, Path.Combine(runtimeDir, fileName));
            }
        }

        // 2. Junction large read-only game asset directories (no admin privileges required on NTFS).
        foreach (var dirName in AssetDirectoriesToJunction)
        {
            var srcDir = Path.Combine(fullGameDir, dirName);
            if (Directory.Exists(srcDir))
            {
                EnsureDirectoryJunction(Path.Combine(runtimeDir, dirName), srcDir);
            }
        }

        // 3. Mirror Plugins\ into isolated runtime, omitting telemetry/TrackIR DLLs that collide with Client HUD.
        MirrorDedicatedPlugins(fullGameDir, runtimeDir);

        // 4. Create isolated UserData\LOG\, copy Controller\, and seed UserData\<profile>\ without overwriting
        //    already-configured server profile files in the isolated runtime.
        var runtimeUserData = Path.Combine(runtimeDir, "UserData");
        Directory.CreateDirectory(Path.Combine(runtimeUserData, "LOG"));

        var srcControllerDir = Path.Combine(fullGameDir, "UserData", "Controller");
        if (Directory.Exists(srcControllerDir))
        {
            CopyDirectoryRecursive(srcControllerDir, Path.Combine(runtimeUserData, "Controller"), overwriteExisting: false);
        }

        var srcProfileDir = Path.Combine(fullGameDir, "UserData", profile);
        var dstProfileDir = Path.Combine(runtimeUserData, profile);
        Directory.CreateDirectory(dstProfileDir);
        if (Directory.Exists(srcProfileDir))
        {
            CopyDirectoryRecursive(srcProfileDir, dstProfileDir, overwriteExisting: false);
        }

        _activeRuntimeDir = runtimeDir;
        return runtimeDir;
    }

    /// <summary>
    /// Configures the isolated server runtime's <c>Multiplayer.ini</c> (preserving existing Join Password
    /// when <paramref name="initialJoinPassword"/> is <see langword="null"/>, or setting/clearing it when non-null)
    /// and <c>&lt;Profile&gt;.plr</c> (<c>Game Description="&lt;Mod&gt;.rfm"</c>), then starts
    /// <c>rFactor Dedicated.exe</c> inside the isolated runtime directory.
    /// </summary>
    public Task<bool> StartAsync(
        DedicatedServerOptions options,
        string? initialJoinPassword = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ct.ThrowIfCancellationRequested();

        if (_process is { HasExited: false })
        {
            return Task.FromResult(true);
        }

        // Dispose any previously exited process handle before starting a new instance.
        if (_process is not null)
        {
            _process.Dispose();
            _process = null;
        }

        GameProcessLauncher.ValidateQuotedToken(options.Profile, nameof(options.Profile));
        if (options.GamePort is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(options), $"GamePort must be between 1 and 65535 (got {options.GamePort}).");
        }

        if (options.QueryPort.HasValue && options.QueryPort.Value is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(options), $"QueryPort must be between 1 and 65535 (got {options.QueryPort.Value}).");
        }

        if (options.QueryPort.HasValue && options.QueryPort.Value == options.GamePort)
        {
            throw new ArgumentException($"GamePort and QueryPort cannot be the same port ({options.GamePort}).", nameof(options));
        }

        if (options.MaxPlayers is < 1 or > 104)
        {
            throw new ArgumentOutOfRangeException(nameof(options), $"MaxPlayers must be between 1 and 104 (got {options.MaxPlayers}).");
        }

        if (string.IsNullOrWhiteSpace(options.ModName))
        {
            throw new ArgumentException("ModName must not be empty.", nameof(options));
        }

        var effectiveJoinPassword = string.IsNullOrWhiteSpace(initialJoinPassword)
            ? string.Empty
            : initialJoinPassword.Trim();

        if (!string.IsNullOrEmpty(effectiveJoinPassword))
        {
            GameProcessLauncher.ValidateQuotedToken(effectiveJoinPassword, nameof(initialJoinPassword));
        }

        var fullGameDir = Path.GetFullPath(options.GameDir);
        var runtimeDir = PrepareIsolatedRuntime(fullGameDir, options.Profile);
        var exePath = Path.Combine(runtimeDir, "rFactor Dedicated.exe");

        // Update isolated Multiplayer.ini: clear Join Password when blank/null (no forced auto-password),
        // store the trimmed manual password when explicitly provided, and apply Radmin/WAN-safe bandwidth caps
        // + disable dead ISI matchmaker polling while preserving Dedicated Target Rate (250 Hz).
        _configManager.UpdateMultiplayerIni(
            runtimeDir,
            options.Profile,
            joinPassword: effectiveJoinPassword,
            maxMpPlayers: options.MaxPlayers,
            portStart: options.GamePort,
            queryPortStart: options.QueryPort,
            netConnectionType: 6,
            upstreamRatedKbps: 8000,
            downstreamRatedKbps: 16000,
            maxDataPerClient: 256,
            lessenRestrictions: 0,
            disableLegacyMatchmakerPolling: true);

        _hasJoinPassword = effectiveJoinPassword.Length > 0;
        _activeJoinPassword = _hasJoinPassword ? effectiveJoinPassword : null;

        // Select the active mod via Game Description="<Mod>.rfm" in isolated <Profile>.plr
        var modRfm = options.ModName.EndsWith(".rfm", StringComparison.OrdinalIgnoreCase)
            ? options.ModName
            : $"{options.ModName}.rfm";
        _configManager.UpdatePlayerPlr(runtimeDir, options.Profile, gameDescription: modRfm);

        // Ensure isolated server rfeweather.ini and RFETire.ini have all kick/DQ gates disabled (=0)
        // while preserving BroadcastPort=1975.
        RfactorConfigManager.EnsureRfeWeatherConfig(runtimeDir);
        RfactorConfigManager.EnsureRfeTireConfig(runtimeDir);

        // Enforce standing-start defaults in isolated dedicated runtime
        var isolatedPlrPath = Path.Combine(runtimeDir, "UserData", options.Profile, $"{options.Profile}.plr");
        _configManager.UpdateKeyValueLines(
            isolatedPlrPath,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["MULTI Formation Lap"] = "0",
                ["QUICK Formation Lap"] = "0",
                ["MULTI Reconnaissance"] = "0",
                ["Force Formation"] = "10"
            },
            quoteValues: true,
            targetSection: "[ Race Conditions ]");

        var psi = new ProcessStartInfo(exePath)
        {
            WorkingDirectory = runtimeDir,
            UseShellExecute = false,
            Arguments = BuildDedicatedArguments(options.Profile, options.MaxPlayers)
        };

        _process = Process.Start(psi);
        if (_process is null)
        {
            return Task.FromResult(false);
        }

        _activeServerAffinityMask = null;
        if (OperatingSystem.IsWindows())
        {
            try
            {
                _process.PriorityClass = ProcessPriorityClass.AboveNormal;
            }
            catch
            {
                // Best-effort priority boost.
            }

            var affinityMask = ComputeDedicatedAffinityMask(Environment.ProcessorCount);
            if (affinityMask.HasValue)
            {
                try
                {
                    _process.ProcessorAffinity = affinityMask.Value;
                    _activeServerAffinityMask = affinityMask.Value;
                }
                catch
                {
                    // Best-effort affinity isolation.
                }
            }
        }

        _options = options;
        _startedUtc = DateTimeOffset.UtcNow;
        return Task.FromResult(true);
    }

    /// <summary>
    /// Writes a new join password to the server's isolated <c>UserData/&lt;Profile&gt;/Multiplayer.ini</c>.
    /// Note: <c>rFactor Dedicated.exe</c> only reads <c>Join Password</c> on startup; restart the server
    /// via <see cref="RestartWithNewPasswordAsync"/> for the new password to take effect on live clients.
    /// </summary>
    public void SyncJoinPassword(string newJoinPassword)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newJoinPassword);
        GameProcessLauncher.ValidateQuotedToken(newJoinPassword, nameof(newJoinPassword));
        if (_options is null)
        {
            throw new InvalidOperationException("Dedicated server options are not initialized.");
        }

        var targetDir = _activeRuntimeDir ?? _options.GameDir;
        _configManager.UpdateMultiplayerIni(targetDir, _options.Profile, joinPassword: newJoinPassword);
        _hasJoinPassword = true;
        _activeJoinPassword = newJoinPassword;
    }

    /// <summary>
    /// Stops the running dedicated server (if active) and restarts it with <paramref name="newJoinPassword"/>
    /// so <c>rFactor Dedicated.exe</c> loads the updated password from its isolated <c>Multiplayer.ini</c>.
    /// </summary>
    public async Task<bool> RestartWithNewPasswordAsync(string? newJoinPassword, CancellationToken ct = default)
    {
        if (_options is null)
        {
            throw new InvalidOperationException("Dedicated server options are not initialized.");
        }

        var savedOptions = _options;
        await StopAsync(ct).ConfigureAwait(false);
        return await StartAsync(savedOptions, newJoinPassword, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Returns current process status, uptime, and local port reachability.
    /// </summary>
    public async Task<DedicatedServerStatus> GetStatusAsync(CancellationToken ct = default)
    {
        var isRunning = _process is { HasExited: false };
        var pid = isRunning ? _process!.Id : (int?)null;
        var uptime = isRunning && _startedUtc.HasValue ? DateTimeOffset.UtcNow - _startedUtc.Value : (TimeSpan?)null;

        var portReachable = false;
        if (isRunning && _options is not null)
        {
            // rFactor Dedicated.exe listens on UDP (QueryPort 34297 & Simulation GamePort 34397)
            // and TCP HTTP (QueryPort + 150 = 34447). Check active local UDP listeners first.
            try
            {
                var udpListeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners();
                portReachable = udpListeners.Any(ep => ep.Port == _options.GamePort || ep.Port == _options.QueryPort);
            }
            catch
            {
                portReachable = false;
            }

            if (!portReachable)
            {
                var probe = await _probeService.ProbeAsync("127.0.0.1", _options.GamePort, timeoutMs: 500, ct).ConfigureAwait(false);
                portReachable = probe.TcpReachable;
            }
        }

        return new DedicatedServerStatus(
            IsRunning: isRunning,
            ProcessId: pid,
            Uptime: uptime,
            PortReachable: portReachable,
            CurrentJoinPasswordRedacted: _hasJoinPassword ? "<redacted>" : null);
    }

    /// <summary>
    /// Stops the supervised dedicated server process if running and waits for it to exit
    /// so ports and INI handles are released before any immediate restart.
    /// </summary>
    public async Task StopAsync(CancellationToken ct = default)
    {
        var proc = _process;
        _process = null;
        _startedUtc = null;
        _hasJoinPassword = false;
        _activeJoinPassword = null;
        _activeServerAffinityMask = null;

        if (proc is null)
        {
            return;
        }

        try
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
                using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                waitCts.CancelAfter(TimeSpan.FromSeconds(5));
                await proc.WaitForExitAsync(waitCts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Caller canceled or 5s grace wait expired.
        }
        catch (InvalidOperationException)
        {
            // Process already exited.
        }
        finally
        {
            proc.Dispose();
        }
    }

    public void Dispose()
    {
        var proc = _process;
        _process = null;
        _startedUtc = null;
        _hasJoinPassword = false;
        _activeJoinPassword = null;
        _activeServerAffinityMask = null;

        if (proc is null)
        {
            return;
        }

        try
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Best-effort cleanup on shutdown.
        }
        finally
        {
            proc.Dispose();
        }
    }

    private static void MirrorDedicatedPlugins(string fullGameDir, string runtimeDir)
    {
        var srcPluginsDir = Path.Combine(fullGameDir, "Plugins");
        var dstPluginsDir = Path.Combine(runtimeDir, "Plugins");
        Directory.CreateDirectory(dstPluginsDir);

        // Always strip excluded telemetry/TrackIR DLLs from the isolated server Plugins directory.
        foreach (var excluded in ExcludedDedicatedPlugins)
        {
            var stale = Path.Combine(dstPluginsDir, excluded);
            if (File.Exists(stale))
            {
                try { File.Delete(stale); } catch { }
            }
        }

        if (!Directory.Exists(srcPluginsDir))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(srcPluginsDir, "*", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(file);
            if (ExcludedDedicatedPlugins.Contains(name))
            {
                continue;
            }

            CopyFileIfChanged(file, Path.Combine(dstPluginsDir, name));
        }

        foreach (var subDir in Directory.EnumerateDirectories(srcPluginsDir, "*", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(subDir);
            var dstSubDir = Path.Combine(dstPluginsDir, name);
            if (string.Equals(name, "RFE", StringComparison.OrdinalIgnoreCase))
            {
                CopyRfeDirectoryIsolated(subDir, dstSubDir);
            }
            else
            {
                CopyDirectoryRecursive(subDir, dstSubDir, overwriteExisting: true);
            }
        }
    }

    private static void CopyRfeDirectoryIsolated(string srcRfeDir, string dstRfeDir)
    {
        Directory.CreateDirectory(dstRfeDir);
        Directory.CreateDirectory(Path.Combine(dstRfeDir, "Log"));

        foreach (var dir in Directory.EnumerateDirectories(srcRfeDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(srcRfeDir, dir);
            Directory.CreateDirectory(Path.Combine(dstRfeDir, rel));
        }

        foreach (var file in Directory.EnumerateFiles(srcRfeDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(srcRfeDir, file).Replace('\\', '/');
            if (rel.StartsWith("Log/", StringComparison.OrdinalIgnoreCase))
            {
                // Keep server logs clean and isolated from client logs.
                continue;
            }

            var dstPath = Path.Combine(dstRfeDir, rel.Replace('/', Path.DirectorySeparatorChar));
            if (string.Equals(rel, "Config/rfeweather.ini", StringComparison.OrdinalIgnoreCase) && File.Exists(dstPath))
            {
                // Preserve server's own isolated rfeweather.ini once seeded.
                continue;
            }

            CopyFileIfChanged(file, dstPath);
        }
    }

    private static void CopyDirectoryRecursive(string srcDir, string dstDir, bool overwriteExisting)
    {
        Directory.CreateDirectory(dstDir);
        foreach (var subDir in Directory.EnumerateDirectories(srcDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(srcDir, subDir);
            Directory.CreateDirectory(Path.Combine(dstDir, rel));
        }

        foreach (var file in Directory.EnumerateFiles(srcDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(srcDir, file);
            var dstPath = Path.Combine(dstDir, rel);
            if (!overwriteExisting && File.Exists(dstPath))
            {
                continue;
            }

            CopyFileIfChanged(file, dstPath);
        }
    }

    private static void CopyFileIfChanged(string srcPath, string dstPath)
    {
        var dstDir = Path.GetDirectoryName(dstPath);
        if (!string.IsNullOrEmpty(dstDir))
        {
            Directory.CreateDirectory(dstDir);
        }

        if (File.Exists(dstPath))
        {
            var srcInfo = new FileInfo(srcPath);
            var dstInfo = new FileInfo(dstPath);
            if (srcInfo.Length == dstInfo.Length && srcInfo.LastWriteTimeUtc == dstInfo.LastWriteTimeUtc)
            {
                return;
            }
        }

        File.Copy(srcPath, dstPath, overwrite: true);
    }

    private static void EnsureDirectoryJunction(string linkPath, string targetPath)
    {
        var fullLink = Path.GetFullPath(linkPath);
        var fullTarget = Path.GetFullPath(targetPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (Directory.Exists(fullLink))
        {
            var info = new DirectoryInfo(fullLink);
            var resolved = info.ResolveLinkTarget(returnFinalTarget: true)?.FullName
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(resolved, fullTarget, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (info.LinkTarget is not null || (info.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                // Delete junction itself without touching target contents.
                Directory.Delete(fullLink, recursive: false);
            }
            else
            {
                Directory.Delete(fullLink, recursive: true);
            }
        }

        if (OperatingSystem.IsWindows())
        {
            using var proc = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{fullLink}\" \"{fullTarget}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            proc?.WaitForExit(5000);
            if (proc is null || proc.ExitCode != 0 || !Directory.Exists(fullLink))
            {
                throw new IOException($"Failed to create NTFS directory junction '{fullLink}' -> '{fullTarget}'.");
            }
        }
        else
        {
            Directory.CreateSymbolicLink(fullLink, fullTarget);
        }
    }
}

/// <summary>
/// Builds sanitized standard rFactor 1 admin chat commands strictly for manual admin actions.
/// </summary>
public static class RfactorAdminCommandBuilder
{
    public static string BuildKickCommand(string driverName) =>
        $"/kick {SanitizeToken(driverName, nameof(driverName))}";

    public static string BuildBanCommand(string driverName) =>
        $"/ban {SanitizeToken(driverName, nameof(driverName))}";

    public static string BuildDqCommand(string driverName) =>
        $"/dq {SanitizeToken(driverName, nameof(driverName))}";

    public static string BuildNextSessionCommand() => "/nextsession";

    public static string BuildRestartRaceCommand() => "/restartrace";

    public static string BuildAddAiCommand() => "/addai";

    public static string BuildAdminLoginCommand(string password) =>
        $"/admin {SanitizeToken(password, nameof(password))}";

    public static string BuildAnnounceMessage(string message) =>
        SanitizeToken(message, nameof(message));

    /// <summary>
    /// Formats a clear, non-destructive admin notification message for an RFE graphics/performance
    /// setting mismatch without issuing any automatic kick or ban command.
    /// </summary>
    public static string BuildRfeMismatchAlertMessage(
        string driverName,
        string parameter,
        string expectedValue,
        string actualValue)
    {
        var safeDriver = SanitizeToken(driverName, nameof(driverName));
        var safeParam = SanitizeToken(parameter, nameof(parameter));
        var safeExpected = SanitizeToken(expectedValue, nameof(expectedValue));
        var safeActual = SanitizeToken(actualValue, nameof(actualValue));
        return $"[ADMIN ALERT - NO AUTO-KICK] Driver '{safeDriver}' RFE setting mismatch: {safeParam} (expected {safeExpected}, actual {safeActual}).";
    }

    private static string SanitizeToken(string? input, string paramName)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            throw new ArgumentException("Value cannot be empty.", paramName);
        }

        var cleaned = input
            .Replace("\r", " ")
            .Replace("\n", " ")
            .Replace("\t", " ")
            .Replace("\0", string.Empty)
            .Replace("\"", " ")
            .Trim();

        while (cleaned.Contains("  ", StringComparison.Ordinal))
        {
            cleaned = cleaned.Replace("  ", " ", StringComparison.Ordinal);
        }

        if (string.IsNullOrWhiteSpace(cleaned))
        {
            throw new ArgumentException("Value contains no valid characters after sanitization.", paramName);
        }

        return cleaned;
    }
}
