using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Rf1Launcher.Core.Auditing;
using Rf1Launcher.Core.Companion;
using Rf1Launcher.Core.Dedicated;
using Rf1Launcher.Core.Graphics;
using Rf1Launcher.Core.Hud;
using Rf1Launcher.Core.Integrity;
using Rf1Launcher.Core.Monitoring;
using Rf1Launcher.Core.Networking;

namespace Rf1Launcher.Core.Launching;

/// <summary>
/// Configuration for launching rFactor.exe with integrity verification, file locking,
/// optional Companion anti-bypass ticketing, WOW64 monitoring, Turkish localization,
/// managed HUD overlay, and post-session replay auditing.
/// </summary>
public sealed record LaunchOptions(
    string GameDir,
    string DriverProfile,
    ReadOnlyMemory<byte> TrustedPublicKey,
    string? VaultDir = null,
    string? ConnectEndpoint = null,
    string? CompanionUrl = null,
    string? AuditDir = null,
    RuntimeIntegrityPolicy? RuntimePolicy = null,
    string? DirectJoinPassword = null,
    bool UseFullProc = false,
    bool UseHighPrio = false,
    bool EnableTurkishGameTranslation = false,
    bool EnableInGameHud = false,
    string? HudDirectory = null,
    nint? ProcessorAffinity = null,
    bool ForceNormalPriority = false,
    TimeSpan? RuntimeScanInterval = null);

/// <summary>
/// Final outcome of a managed rFactor.exe launch session.
/// </summary>
public sealed record LaunchResult(
    bool Launched,
    int? ProcessId,
    int? ExitCode,
    IntegrityGateResult GateResult,
    RuntimeScanResult? FinalRuntimeScan,
    SessionAuditRecord? AuditRecord,
    string? AuditFilePath,
    string? Error);

/// <summary>
/// Orchestrates the full secure launch lifecycle for rFactor.exe and rF Config.exe.
/// </summary>
public sealed class GameProcessLauncher
{
    public const string TurkishLanguageFile = "Turkish.dic";
    public const string EnglishLanguageFile = "English-USA.dic";

    private readonly IntegrityGateService _integrityGate;
    private readonly SessionAuditor _auditor;
    private readonly RfactorConfigManager _configManager;

    public GameProcessLauncher(
        IntegrityGateService? integrityGate = null,
        SessionAuditor? auditor = null,
        RfactorConfigManager? configManager = null)
    {
        _integrityGate = integrityGate ?? new IntegrityGateService();
        _auditor = auditor ?? new SessionAuditor();
        _configManager = configManager ?? new RfactorConfigManager();
    }

    /// <summary>
    /// Validates a token that will be emitted inside mandatory literal double-quotes
    /// (<c>+profile "..."</c> or <c>+password "..."</c>).
    /// </summary>
    public static void ValidateQuotedToken(string value, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, paramName);
        if (value.Contains('"') || value.Contains('\r') || value.Contains('\n') || value.Contains('\0'))
        {
            throw new ArgumentException(
                $"Parameter '{paramName}' cannot contain quotes, newlines, or null characters.",
                paramName);
        }
    }

    /// <summary>
    /// Validates a <c>+connect</c> endpoint so it cannot inject additional CLI switches.
    /// </summary>
    public static void ValidateConnectEndpoint(string endpoint, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(endpoint, paramName);
        foreach (var ch in endpoint)
        {
            if (char.IsWhiteSpace(ch) || ch == '"' || ch == '\0')
            {
                throw new ArgumentException(
                    $"Parameter '{paramName}' cannot contain whitespace, quotes, or null characters.",
                    paramName);
            }
        }
    }

    /// <summary>
    /// Builds the explicit <see cref="ProcessStartInfo.Arguments"/> string for <c>rFactor.exe</c>
    /// with mandatory literal quotes around <c>+profile</c> and <c>+password</c>.
    /// </summary>
    public static string BuildLaunchArguments(
        string driverProfile,
        string? connectEndpoint = null,
        string? joinPassword = null,
        bool useFullProc = false,
        bool useHighPrio = false)
    {
        ValidateQuotedToken(driverProfile, nameof(driverProfile));

        var sb = new StringBuilder();
        sb.Append("+profile \"").Append(driverProfile).Append('"');

        if (!string.IsNullOrWhiteSpace(connectEndpoint))
        {
            var trimmedEndpoint = connectEndpoint.Trim();
            ValidateConnectEndpoint(trimmedEndpoint, nameof(connectEndpoint));
            sb.Append(" +connect ").Append(trimmedEndpoint);
        }

        if (!string.IsNullOrWhiteSpace(joinPassword))
        {
            ValidateQuotedToken(joinPassword, nameof(joinPassword));
            sb.Append(" +password \"").Append(joinPassword).Append('"');
        }

        if (useFullProc)
        {
            sb.Append(" +fullproc");
        }

        if (useHighPrio)
        {
            sb.Append(" +highprio");
        }

        return sb.ToString();
    }

    /// <summary>
    /// Launches rF Config.exe in <paramref name="gameDir"/>.
    /// </summary>
    public Process? LaunchRfConfig(string gameDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        var fullGameDir = Path.GetFullPath(gameDir);
        var configExe = Path.Combine(fullGameDir, "rF Config.exe");
        if (!File.Exists(configExe))
        {
            throw new FileNotFoundException($"rF Config.exe not found at '{configExe}'.", configExe);
        }

        var psi = new ProcessStartInfo(configExe)
        {
            WorkingDirectory = fullGameDir,
            UseShellExecute = false
        };
        return Process.Start(psi);
    }

    /// <summary>
    /// Executes the pre-launch Integrity Gate, acquires <see cref="Locking.IntegritySessionLease"/>,
    /// optionally obtains a Companion join ticket, applies Config.ini language/windowed settings,
    /// runs rFactor.exe with WOW64 monitoring, optional managed HUD overlay, and heartbeats,
    /// cleans up HUD/monitor/locks on exit, and writes a .Vcr audit log.
    /// </summary>
    public async Task<LaunchResult> LaunchAndWaitAsync(
        LaunchOptions options,
        CompanionClient? companionClient = null,
        CancellationToken ct = default,
        Action? onSessionLocked = null,
        HudOverlaySupervisor? hudSupervisor = null,
        Action<string>? onWarning = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.GameDir);
        ValidateQuotedToken(options.DriverProfile, nameof(options.DriverProfile));

        var fullGameDir = Path.GetFullPath(options.GameDir);
        var sessionId = Guid.NewGuid().ToString("N");
        var startedUtc = DateTimeOffset.UtcNow;

        var gateResult = await _integrityGate.VerifyAndAcquireSessionLeaseAsync(
            fullGameDir,
            options.TrustedPublicKey,
            options.VaultDir,
            acquireLocks: true,
            ct).ConfigureAwait(false);

        if (!gateResult.Passed || gateResult.Lease is null)
        {
            return new LaunchResult(
                Launched: false,
                ProcessId: null,
                ExitCode: null,
                GateResult: gateResult,
                FinalRuntimeScan: null,
                AuditRecord: null,
                AuditFilePath: null,
                Error: "Pre-launch integrity gate failed.");
        }

        using var lease = gateResult.Lease;
        var mode = !string.IsNullOrWhiteSpace(options.CompanionUrl) ? "Companion" : "DirectIp";
        var connectEndpoint = options.ConnectEndpoint;
        string? joinPassword = options.DirectJoinPassword;
        string? ticketId = null;
        var heartbeatInterval = TimeSpan.FromSeconds(15);

        int? previousWindowedModeToRestore = null;
        HudOverlaySupervisor? activeHudSupervisor = null;
        var ownsHudSupervisor = hudSupervisor is null;
        bool hudStarted = false;

        // Self-heal rfeweather.ini (UDP 1975 + RFEWeatherMinimumFXSettings=0 / Shadow=0) and inspect RFE compliance
        // non-destructively: mismatches are logged and forwarded to the server admin without ever blocking or kicking.
        try { RfactorConfigManager.EnsureRfeWeatherConfig(fullGameDir); } catch { }

        RfeComplianceReport? rfeCompliance = null;
        try
        {
            rfeCompliance = new RfeSettingsComplianceService().Inspect(fullGameDir, options.DriverProfile);
            if (!rfeCompliance.IsCompliant)
            {
                if (!string.IsNullOrWhiteSpace(options.AuditDir))
                {
                    RfeSettingsComplianceService.RecordReportToLogs(rfeCompliance, options.AuditDir);
                }

                foreach (var alert in rfeCompliance.Alerts)
                {
                    onWarning?.Invoke(alert.Message);
                }
            }
        }
        catch
        {
            // Compliance telemetry must never block game launch.
        }

        var rfeMismatches = rfeCompliance is { IsCompliant: false } ? rfeCompliance.Mismatches : null;

        try
        {
            if (!string.IsNullOrWhiteSpace(options.CompanionUrl))
            {
                if (companionClient is null)
                {
                    throw new InvalidOperationException("CompanionClient is required when CompanionUrl is specified.");
                }

                var challenge = await companionClient.RequestChallengeAsync(
                    options.CompanionUrl,
                    new ChallengeRequest(options.DriverProfile, "1.0.0"),
                    ct).ConfigureAwait(false);

                var ticket = await companionClient.RequestJoinTicketAsync(
                    options.CompanionUrl,
                    new JoinTicketRequest(
                        challenge.Nonce,
                        options.DriverProfile,
                        gateResult.ManifestSha256 ?? string.Empty,
                        gateResult.PeLargeAddressAware,
                        gateResult.VerifiedFileCount,
                        lease.IsActive,
                        rfeMismatches),
                    ct).ConfigureAwait(false);

                ticketId = ticket.TicketId;
                connectEndpoint = ticket.ConnectEndpoint;
                joinPassword = ticket.JoinPassword;
                if (ticket.HeartbeatIntervalSeconds > 0)
                {
                    heartbeatInterval = TimeSpan.FromSeconds(ticket.HeartbeatIntervalSeconds);
                }
            }

            // Build & validate CLI arguments before mutating Config.ini or starting rFactor.exe
            var effectiveHighPrio = options.UseHighPrio && !options.ForceNormalPriority;
            var launchArgs = BuildLaunchArguments(
                options.DriverProfile,
                connectEndpoint,
                joinPassword,
                options.UseFullProc,
                effectiveHighPrio);

            // Apply Config.ini language and HUD WindowedMode=1 settings if Config.ini exists and differs
            previousWindowedModeToRestore = ApplyPreLaunchConfigIni(fullGameDir, options, onWarning);

            var preSnapshot = _auditor.SnapshotReplays(fullGameDir);
            var exePath = Path.Combine(fullGameDir, "rFactor.exe");

            var psi = new ProcessStartInfo(exePath)
            {
                WorkingDirectory = fullGameDir,
                UseShellExecute = false,
                Arguments = launchArgs
            };

            // Prevent third-party Vulkan implicit layers (OBS, Steam, Discord, RTSS, NVIDIA App)
            // from injecting into DXVK's d3d9.dll and tripping RuntimeIntegrityMonitor while keeping GPU ICDs intact.
            psi.Environment["VK_LOADER_LAYERS_DISABLE"] = "~implicit~";

            using var process = Process.Start(psi)
                ?? throw new InvalidOperationException("Failed to start rFactor.exe.");

            if (OperatingSystem.IsWindows())
            {
                if (options.ForceNormalPriority)
                {
                    try { process.PriorityClass = ProcessPriorityClass.Normal; } catch { }
                }

                if (options.ProcessorAffinity.HasValue)
                {
                    try { process.ProcessorAffinity = options.ProcessorAffinity.Value; } catch { }
                }
            }

            onSessionLocked?.Invoke();

            if (options.EnableInGameHud)
            {
                try
                {
                    activeHudSupervisor = hudSupervisor ?? new HudOverlaySupervisor();
                    hudStarted = await activeHudSupervisor
                        .StartManagedAsync(fullGameDir, process.Id, options.HudDirectory, ct)
                        .ConfigureAwait(false) is not null;
                }
                catch (Exception hudEx)
                {
                    // Do not abort a running rFactor.exe session if HUD startup fails, but surface the warning.
                    onWarning?.Invoke($"HUD overlay could not be started: {hudEx.Message}");
                }
            }

            var manifestPaths = new HashSet<string>(
                gateResult.ManifestRelativePaths ?? lease.LockedRelativePaths,
                StringComparer.OrdinalIgnoreCase);
            var monitor = new RuntimeIntegrityMonitor();
            using var monitorCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

            var runtimeScanInterval = options.RuntimeScanInterval ?? TimeSpan.FromSeconds(120);
            var monitorTask = Task.Run(() => RunMonitorAndHeartbeatLoopAsync(
                process.Id,
                fullGameDir,
                manifestPaths,
                monitor,
                options.RuntimePolicy,
                lease,
                options.CompanionUrl,
                companionClient,
                ticketId,
                heartbeatInterval,
                runtimeScanInterval,
                rfeMismatches,
                monitorCts.Token), CancellationToken.None);

            // When HUD is active and the user's original Config.ini was fullscreen (WindowedMode=0),
            // keep the forced WindowedMode=1 window borderless edge-to-edge fullscreen.
            Task? borderlessTask = options.EnableInGameHud && previousWindowedModeToRestore == 0
                ? Task.Run(() => BorderlessWindowHelper.WatchAndApplyBorderlessAsync(process.Id, monitorCts.Token), CancellationToken.None)
                : null;

            try
            {
                await process.WaitForExitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }
                }
                catch
                {
                    // Process may have exited concurrently.
                }
                throw;
            }
            finally
            {
                monitorCts.Cancel();
                try
                {
                    await monitorTask.ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // Never allow a monitor exception to skip HUD shutdown, Config.ini restore, or replay audit.
                }

                if (borderlessTask is not null)
                {
                    try
                    {
                        await borderlessTask.ConfigureAwait(false);
                    }
                    catch (Exception)
                    {
                        // Best-effort borderless watcher shutdown.
                    }
                }

                if (activeHudSupervisor is not null)
                {
                    if (hudStarted)
                    {
                        await activeHudSupervisor.StopManagedAsync().ConfigureAwait(false);
                    }

                    if (ownsHudSupervisor)
                    {
                        activeHudSupervisor.Dispose();
                    }

                    activeHudSupervisor = null;
                }

                if (previousWindowedModeToRestore.HasValue)
                {
                    RestoreWindowedModeAndClearMarker(fullGameDir, previousWindowedModeToRestore.Value, _configManager);
                }
            }

            var finalScan = new RuntimeScanResult(
                monitor.IsClean,
                monitor.UnauthorizedModules,
                monitor.SuspiciousProcesses);

            var endedUtc = DateTimeOffset.UtcNow;
            var violations = new List<string>();
            violations.AddRange(monitor.UnauthorizedModules.Select(m => $"UnauthorizedModule: {m}"));
            violations.AddRange(monitor.SuspiciousProcesses.Select(p => $"SuspiciousProcess: {p}"));
            violations.AddRange(monitor.ExternalViolations);

            SessionAuditRecord? auditRecord = null;
            string? auditPath = null;
            if (!string.IsNullOrWhiteSpace(options.AuditDir))
            {
                (auditPath, auditRecord) = await _auditor.FinalizeAndWriteAuditAsync(
                    fullGameDir,
                    options.AuditDir,
                    sessionId,
                    options.DriverProfile,
                    startedUtc,
                    endedUtc,
                    mode,
                    gateResult.ManifestSha256,
                    gateResult.Passed,
                    monitor.IsClean,
                    violations,
                    preSnapshot,
                    launchArgs,
                    ct).ConfigureAwait(false);
            }

            return new LaunchResult(
                Launched: true,
                ProcessId: process.Id,
                ExitCode: process.ExitCode,
                GateResult: gateResult,
                FinalRuntimeScan: finalScan,
                AuditRecord: auditRecord,
                AuditFilePath: auditPath,
                Error: null);
        }
        catch (Exception ex)
        {
            if (activeHudSupervisor is not null)
            {
                if (hudStarted)
                {
                    try { await activeHudSupervisor.StopManagedAsync().ConfigureAwait(false); } catch { }
                }

                if (ownsHudSupervisor)
                {
                    activeHudSupervisor.Dispose();
                }

                activeHudSupervisor = null;
            }

            if (previousWindowedModeToRestore.HasValue)
            {
                RestoreWindowedModeAndClearMarker(fullGameDir, previousWindowedModeToRestore.Value, _configManager);
            }

            return new LaunchResult(
                Launched: false,
                ProcessId: null,
                ExitCode: null,
                GateResult: gateResult,
                FinalRuntimeScan: null,
                AuditRecord: null,
                AuditFilePath: null,
                Error: ex.Message);
        }
    }

    public static string GetWindowedMarkerPath(string fullGameDir, string? stateDir = null)
    {
        var normalized = Path.GetFullPath(fullGameDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToLowerInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..8].ToLowerInvariant();
        var effectiveStateDir = string.IsNullOrWhiteSpace(stateDir)
            ? ResolveDefaultStateDirectory()
            : Path.GetFullPath(stateDir);
        return Path.Combine(effectiveStateDir, $"windowed-restore-{hash}.json");
    }

    private static string ResolveDefaultStateDirectory()
    {
        var portableStateDir = Path.Combine(AppContext.BaseDirectory, "LauncherData", "state");
        if (IsDirectoryWritable(portableStateDir))
        {
            return portableStateDir;
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Rf1Launcher",
            "state");
    }

    private static bool IsDirectoryWritable(string directoryPath)
    {
        try
        {
            Directory.CreateDirectory(directoryPath);
            var probePath = Path.Combine(directoryPath, $".write-test-{Guid.NewGuid():N}");
            File.WriteAllBytes(probePath, []);
            File.Delete(probePath);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private sealed record WindowedRestoreMarker(string GameDir, int OriginalWindowedMode);

    private static void SaveWindowedMarker(string fullGameDir, int originalWindowedMode)
    {
        try
        {
            var path = GetWindowedMarkerPath(fullGameDir);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var json = JsonSerializer.Serialize(new WindowedRestoreMarker(fullGameDir, originalWindowedMode));
            File.WriteAllText(path, json, new UTF8Encoding(false));
        }
        catch
        {
            // Non-fatal: in-memory restoration still runs on normal exit.
        }
    }

    private static int? ReadWindowedMarker(string fullGameDir)
    {
        try
        {
            var path = GetWindowedMarkerPath(fullGameDir);
            if (!File.Exists(path))
            {
                return null;
            }

            var marker = JsonSerializer.Deserialize<WindowedRestoreMarker>(File.ReadAllText(path));
            return marker?.OriginalWindowedMode;
        }
        catch
        {
            return null;
        }
    }

    private static void DeleteWindowedMarker(string fullGameDir)
    {
        try
        {
            var path = GetWindowedMarkerPath(fullGameDir);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    private static void RestoreWindowedModeAndClearMarker(string fullGameDir, int originalWindowedMode, RfactorConfigManager configManager)
    {
        try
        {
            configManager.UpdateConfigIni(fullGameDir, windowedMode: originalWindowedMode);
            DeleteWindowedMarker(fullGameDir);
        }
        catch
        {
            // Keep marker if restore failed so the next startup retries.
        }
    }

    /// <summary>
    /// Restores <c>Config.ini</c> <c>WindowedMode</c> if a previous launcher session exited or crashed
    /// while <c>rFactor.exe</c> was running with HUD forced windowed mode.
    /// </summary>
    public static void RestorePendingWindowedModeIfAny(string gameDir, RfactorConfigManager configManager)
    {
        if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
        {
            return;
        }

        var fullGameDir = Path.GetFullPath(gameDir);
        var pending = ReadWindowedMarker(fullGameDir);
        if (!pending.HasValue)
        {
            return;
        }

        try
        {
            var running = Process.GetProcessesByName("rFactor");
            var anyRunning = running.Length > 0;
            foreach (var p in running)
            {
                p.Dispose();
            }

            if (anyRunning)
            {
                return;
            }
        }
        catch
        {
            return;
        }

        RestoreWindowedModeAndClearMarker(fullGameDir, pending.Value, configManager);
    }

    internal int? ApplyPreLaunchConfigIni(string fullGameDir, LaunchOptions options, Action<string>? onWarning = null)
    {
        var configPath = Path.Combine(fullGameDir, "Config.ini");
        if (!File.Exists(configPath))
        {
            return null;
        }

        var currentValues = _configManager.ReadIniValues(configPath);
        currentValues.TryGetValue("VideoGUID", out var existingVideoGuid);
        var existingVideoMode = 0;
        var hasVideoMode = currentValues.TryGetValue("VideoMode", out var existingVideoModeStr)
            && int.TryParse(existingVideoModeStr, out existingVideoMode);
        if (string.IsNullOrWhiteSpace(existingVideoGuid) || (hasVideoMode && existingVideoMode == 0))
        {
            onWarning?.Invoke(
                "rF Config.exe has not been configured yet (VideoMode=0 / empty VideoGUID). Run rF Config.exe from Settings first so DXVK renders at your native resolution.");
        }

        currentValues.TryGetValue("LanguagesFile", out var existingLang);
        string? desiredLanguage = null;

        if (options.EnableTurkishGameTranslation)
        {
            var turkishDicPath = Path.Combine(fullGameDir, "Support", "Languages", TurkishLanguageFile);
            if (File.Exists(turkishDicPath)
                && !string.Equals(existingLang, TurkishLanguageFile, StringComparison.OrdinalIgnoreCase))
            {
                desiredLanguage = TurkishLanguageFile;
            }
        }
        else if (string.Equals(existingLang, TurkishLanguageFile, StringComparison.OrdinalIgnoreCase))
        {
            desiredLanguage = EnglishLanguageFile;
        }

        int? desiredWindowedMode = null;
        int? previousWindowedMode = null;
        var parsedWindowed = 0;
        var hasExistingWindowed = currentValues.TryGetValue("WindowedMode", out var existingWindowed)
            && int.TryParse(existingWindowed, out parsedWindowed);
        var pendingMarker = ReadWindowedMarker(fullGameDir);

        if (options.EnableInGameHud)
        {
            if (hasExistingWindowed)
            {
                if (parsedWindowed != 1)
                {
                    previousWindowedMode = parsedWindowed;
                    desiredWindowedMode = 1;
                }
                else if (pendingMarker.HasValue && pendingMarker.Value != 1)
                {
                    // Previous launcher closed/crashed while WindowedMode=1 was forced: preserve borderless & restore on exit.
                    previousWindowedMode = pendingMarker.Value;
                }
            }
            else
            {
                previousWindowedMode = pendingMarker ?? 0;
                desiredWindowedMode = 1;
            }
        }
        else if (pendingMarker.HasValue)
        {
            // Restore original WindowedMode if a prior HUD session left Config.ini stuck at 1.
            if (!hasExistingWindowed || parsedWindowed != pendingMarker.Value)
            {
                desiredWindowedMode = pendingMarker.Value;
            }
            else
            {
                DeleteWindowedMarker(fullGameDir);
            }
        }

        if (desiredLanguage is not null || desiredWindowedMode.HasValue)
        {
            try
            {
                _configManager.UpdateConfigIni(fullGameDir, languagesFile: desiredLanguage, windowedMode: desiredWindowedMode);

                if (options.EnableInGameHud && previousWindowedMode.HasValue)
                {
                    SaveWindowedMarker(fullGameDir, previousWindowedMode.Value);
                }
                else if (!options.EnableInGameHud && pendingMarker.HasValue)
                {
                    DeleteWindowedMarker(fullGameDir);
                }
            }
            catch (UnauthorizedAccessException)
            {
                // Avoid hard-failing game launch when installed under Program Files or Config.ini is read-only.
                if (desiredWindowedMode.HasValue && options.EnableInGameHud)
                {
                    previousWindowedMode = null;
                }

                onWarning?.Invoke(
                    "Config.ini could not be updated (access denied / read-only). Move the game folder outside 'Program Files' or clear the Read-Only attribute on Config.ini.");
            }
        }
        else if (options.EnableInGameHud && previousWindowedMode.HasValue)
        {
            SaveWindowedMarker(fullGameDir, previousWindowedMode.Value);
        }

        return previousWindowedMode;
    }

    private static async Task RunMonitorAndHeartbeatLoopAsync(
        int pid,
        string gameDir,
        IReadOnlySet<string> manifestPaths,
        RuntimeIntegrityMonitor monitor,
        RuntimeIntegrityPolicy? policy,
        Locking.IntegritySessionLease lease,
        string? companionUrl,
        CompanionClient? companionClient,
        string? ticketId,
        TimeSpan interval,
        TimeSpan scanInterval,
        IReadOnlyList<RfeSettingMismatch>? rfeMismatches,
        CancellationToken ct)
    {
        var effectiveScanInterval = scanInterval > TimeSpan.Zero ? scanInterval : TimeSpan.FromSeconds(120);
        var sentInitialRfeMismatches = false;
        RuntimeScanResult? lastScan = null;
        var lastScanUtc = DateTimeOffset.MinValue;

        while (!ct.IsCancellationRequested)
        {
            var nowUtc = DateTimeOffset.UtcNow;
            var shouldScan = lastScan is null || (nowUtc - lastScanUtc) >= effectiveScanInterval;
            if (shouldScan)
            {
                try
                {
                    lastScan = monitor.ScanOnce(pid, gameDir, manifestPaths, policy);
                    lastScanUtc = nowUtc;
                }
                catch (Exception)
                {
                    try
                    {
                        await Task.Delay(interval, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    continue;
                }
            }

            var scan = lastScan!;
            if (!string.IsNullOrWhiteSpace(companionUrl) && companionClient is not null && !string.IsNullOrWhiteSpace(ticketId))
            {
                try
                {
                    var hbRfePayload = !sentInitialRfeMismatches ? rfeMismatches : null;
                    var hb = await companionClient.SendHeartbeatAsync(
                        companionUrl,
                        new HeartbeatRequest(
                            ticketId,
                            lease.IsActive,
                            scan.IsClean,
                            scan.UnauthorizedModules,
                            scan.SuspiciousProcesses,
                            hbRfePayload),
                        ct).ConfigureAwait(false);
                    sentInitialRfeMismatches = true;

                    if (!hb.Continue)
                    {
                        var reason = string.IsNullOrWhiteSpace(hb.Reason)
                            ? "Companion server revoked session ticket."
                            : hb.Reason;
                        monitor.RecordExternalViolation(
                            TamperReason.CompanionRevoked,
                            ticketId,
                            reason,
                            pid,
                            policy);
                        break;
                    }
                }
                catch when (!ct.IsCancellationRequested)
                {
                    // Transient network failures do not crash the local monitor loop.
                }
            }

            await Task.Delay(interval, ct).ConfigureAwait(false);
        }
    }
}
