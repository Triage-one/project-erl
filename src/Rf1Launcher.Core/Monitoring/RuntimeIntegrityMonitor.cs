using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Rf1Launcher.Core.Monitoring;

/// <summary>
/// Reason a runtime tamper event was raised.
/// </summary>
public enum TamperReason
{
    UnexpectedLoadedModule,
    SuspiciousExternalTool,
    ModuleScanFailed,
    CompanionRevoked
}

/// <summary>
/// Event arguments for <see cref="RuntimeIntegrityMonitor.TamperDetected"/>.
/// </summary>
public sealed class TamperDetectedEventArgs(TamperReason reason, string target, string message) : EventArgs
{
    public TamperReason Reason { get; } = reason;
    public string Target { get; } = target;
    public string Message { get; } = message;
}

/// <summary>
/// Policy options controlling runtime WOW64 module and process scanning.
/// </summary>
public sealed record RuntimeIntegrityPolicy(
    bool TerminateOnViolation = false,
    bool EnableSuspiciousProcessScan = true,
    IReadOnlyList<string>? SuspiciousProcessNames = null,
    IReadOnlyList<string>? ProcessAllowlist = null);

/// <summary>
/// Result of a single runtime module and process scan.
/// </summary>
public sealed record RuntimeScanResult(
    bool IsClean,
    IReadOnlyList<string> UnauthorizedModules,
    IReadOnlyList<string> SuspiciousProcesses);

/// <summary>
/// Periodically inspects loaded 32-bit WOW64 modules inside rFactor.exe and checks for unauthorized DLLs
/// or known memory-editing/debugging tools.
/// </summary>
public sealed class RuntimeIntegrityMonitor
{
    private static readonly Regex TrymediaDrmTempStubRegex = new(
        @"^~e5\.[0-9a-f]{4}\.dir\.[0-9a-f]{4}\\~df[0-9a-f]{4}\.tmp$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly string[] DefaultSuspiciousProcesses =
    [
        "cheatengine",
        "cheatengine-x86_64",
        "cheatengine-i386",
        "x64dbg",
        "x32dbg",
        "processhacker",
        "artmoney",
        "ollydbg"
    ];

    private const int Win32ErrorBadLength = 24;
    private const int Win32ErrorPartialCopy = 299;
    private const int TransientScanFailureThreshold = 3;

    private readonly IProcessModuleScanner _scanner;
    private readonly object _syncLock = new();
    private readonly List<string> _unauthorizedModules = new();
    private readonly List<string> _suspiciousProcesses = new();
    private readonly List<string> _externalViolations = new();
    private readonly HashSet<string> _reportedViolations = new(StringComparer.OrdinalIgnoreCase);
    private int _consecutiveTransientScanFailures;

    public RuntimeIntegrityMonitor(IProcessModuleScanner? scanner = null)
    {
        _scanner = scanner ?? new Win32ModuleEnumerator();
    }

    public event EventHandler<TamperDetectedEventArgs>? TamperDetected;

    public IReadOnlyList<string> UnauthorizedModules
    {
        get { lock (_syncLock) { return _unauthorizedModules.ToArray(); } }
    }

    public IReadOnlyList<string> SuspiciousProcesses
    {
        get { lock (_syncLock) { return _suspiciousProcesses.ToArray(); } }
    }

    public IReadOnlyList<string> ExternalViolations
    {
        get { lock (_syncLock) { return _externalViolations.ToArray(); } }
    }

    public bool IsClean
    {
        get
        {
            lock (_syncLock)
            {
                return _unauthorizedModules.Count == 0
                    && _suspiciousProcesses.Count == 0
                    && _externalViolations.Count == 0;
            }
        }
    }

    /// <summary>
    /// Records an external session violation (such as Companion heartbeat revocation) in a thread-safe manner
    /// and optionally terminates the target process per <paramref name="policy"/>.
    /// </summary>
    public void RecordExternalViolation(
        TamperReason reason,
        string target,
        string message,
        int pid = 0,
        RuntimeIntegrityPolicy? policy = null)
    {
        TamperDetectedEventArgs? raised = null;
        lock (_syncLock)
        {
            if (_reportedViolations.Add($"EXT:{reason}:{target}:{message}"))
            {
                _externalViolations.Add($"{reason}: {message}");
                raised = new TamperDetectedEventArgs(reason, target, message);
            }
        }

        if (raised is not null)
        {
            TamperDetected?.Invoke(this, raised);
        }

        if (policy?.TerminateOnViolation == true && pid > 0)
        {
            TryTerminateProcess(pid);
        }
    }

    /// <summary>
    /// Performs a single runtime scan of the target process modules and host process list.
    /// </summary>
    public RuntimeScanResult ScanOnce(
        int pid,
        string gameDir,
        IReadOnlySet<string> manifestRelativePaths,
        RuntimeIntegrityPolicy? policy = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDir);
        ArgumentNullException.ThrowIfNull(manifestRelativePaths);

        policy ??= new RuntimeIntegrityPolicy();
        var fullGameDir = Path.GetFullPath(gameDir);
        var gameRootWithSep = fullGameDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var trustedSystemPrefixes = GetTrustedSystemPrefixes();
        var pendingEvents = new List<TamperDetectedEventArgs>();

        IReadOnlyList<string>? modules = null;
        try
        {
            modules = _scanner.GetModules(pid);
            lock (_syncLock)
            {
                _consecutiveTransientScanFailures = 0;
            }
        }
        catch (Exception ex)
        {
            var isTransient = ex is Win32Exception win32Ex
                && (win32Ex.NativeErrorCode == Win32ErrorPartialCopy || win32Ex.NativeErrorCode == Win32ErrorBadLength);
            var msg = $"Failed to enumerate loaded modules for PID {pid}: {ex.Message}";
            lock (_syncLock)
            {
                if (isTransient)
                {
                    _consecutiveTransientScanFailures++;
                    if (_consecutiveTransientScanFailures < TransientScanFailureThreshold)
                    {
                        msg = string.Empty;
                    }
                }
                else
                {
                    _consecutiveTransientScanFailures = 0;
                }

                if (!string.IsNullOrEmpty(msg) && _reportedViolations.Add($"SCANERR:{pid}:{ex.Message}"))
                {
                    _externalViolations.Add($"ModuleScanFailed: {msg}");
                    pendingEvents.Add(new TamperDetectedEventArgs(TamperReason.ModuleScanFailed, $"PID:{pid}", msg));
                }
            }
        }

        if (modules is not null)
        {
            foreach (var modulePath in modules)
            {
                if (IsModulePathAllowed(modulePath, fullGameDir, gameRootWithSep, manifestRelativePaths, trustedSystemPrefixes))
                {
                    continue;
                }

                lock (_syncLock)
                {
                    if (_reportedViolations.Add($"MOD:{modulePath}"))
                    {
                        _unauthorizedModules.Add(modulePath);
                        pendingEvents.Add(new TamperDetectedEventArgs(
                            TamperReason.UnexpectedLoadedModule,
                            modulePath,
                            $"Unexpected loaded module in rFactor.exe: '{modulePath}'."));
                    }
                }
            }
        }

        if (policy.EnableSuspiciousProcessScan)
        {
            var suspiciousTargets = policy.SuspiciousProcessNames ?? DefaultSuspiciousProcesses;
            var allowlist = new HashSet<string>(policy.ProcessAllowlist ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);

            foreach (var procName in _scanner.GetRunningProcessNames())
            {
                if (allowlist.Contains(procName))
                {
                    continue;
                }

                if (suspiciousTargets.Any(s => procName.Contains(s, StringComparison.OrdinalIgnoreCase)))
                {
                    lock (_syncLock)
                    {
                        if (_reportedViolations.Add($"PROC:{procName}"))
                        {
                            _suspiciousProcesses.Add(procName);
                            pendingEvents.Add(new TamperDetectedEventArgs(
                                TamperReason.SuspiciousExternalTool,
                                procName,
                                $"Suspicious external process detected: '{procName}'."));
                        }
                    }
                }
            }
        }

        foreach (var ev in pendingEvents)
        {
            TamperDetected?.Invoke(this, ev);
        }

        bool isClean;
        string[] unauthorizedSnapshot;
        string[] suspiciousSnapshot;
        lock (_syncLock)
        {
            isClean = _unauthorizedModules.Count == 0
                && _suspiciousProcesses.Count == 0
                && _externalViolations.Count == 0;
            unauthorizedSnapshot = _unauthorizedModules.ToArray();
            suspiciousSnapshot = _suspiciousProcesses.ToArray();
        }

        if (!isClean && policy.TerminateOnViolation && pid > 0)
        {
            TryTerminateProcess(pid);
        }

        return new RuntimeScanResult(isClean, unauthorizedSnapshot, suspiciousSnapshot);
    }

    /// <summary>
    /// Runs <see cref="ScanOnce"/> periodically until cancelled or the target process exits.
    /// </summary>
    public async Task StartMonitoringAsync(
        int pid,
        string gameDir,
        IReadOnlySet<string> manifestRelativePaths,
        TimeSpan interval,
        RuntimeIntegrityPolicy? policy = null,
        CancellationToken ct = default)
    {
        while (!ct.IsCancellationRequested)
        {
            ScanOnce(pid, gameDir, manifestRelativePaths, policy);
            try
            {
                await Task.Delay(interval, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private static readonly ConcurrentDictionary<string, (DateTime LastWriteUtc, bool IsSigned)> AuthenticodeCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Guid WintrustActionGenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
    private const uint WtdUiNone = 2;
    private const uint WtdRevokeNone = 0;
    private const uint WtdChoiceFile = 1;
    private const uint WtdStateActionVerify = 1;
    private const uint WtdStateActionClose = 2;
    private const uint WtdRevocationCheckNone = 0x00000010;
    private const uint WtdCacheOnlyUrlRetrieval = 0x00001000;

    internal static bool IsModulePathAllowed(
        string modulePath,
        string fullGameDir,
        string gameRootWithSep,
        IReadOnlySet<string> manifestRelativePaths,
        IReadOnlyList<string> trustedSystemPrefixes)
    {
        if (string.IsNullOrWhiteSpace(modulePath))
        {
            return false;
        }

        string normalized;
        try
        {
            normalized = Path.GetFullPath(modulePath);
        }
        catch
        {
            return false;
        }

        // Strictest rule: anything inside the game directory MUST be in the signed manifest.
        if (normalized.StartsWith(gameRootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            var rel = Path.GetRelativePath(fullGameDir, normalized).Replace('\\', '/');
            return manifestRelativePaths.Contains(rel);
        }

        if (trustedSystemPrefixes.Any(prefix =>
            normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (IsKnownRfactorDrmTempStub(normalized))
        {
            return true;
        }

        if (IsKnownTrackIrModule(normalized))
        {
            return true;
        }

        // Allow Authenticode-signed vendor/GPU/runtime modules installed under trusted program/data roots
        // (e.g., Vulkan GPU ICDs, NVIDIA/AMD/Intel runtime DLLs, NaturalPoint drivers) while still
        // blocking unsigned DLLs and any non-system DLL dropped in temp/user/game directories.
        if (IsUnderTrustedVendorRoot(normalized) && HasValidAuthenticodeSignature(normalized))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Allows NaturalPoint TrackIR client DLLs (<c>NPClient.dll</c> / <c>NPClient64.dll</c>) loaded by
    /// the bundled <c>Plugins\rFactorTrackIRPlugin.dll</c> from a NaturalPoint installation folder
    /// under Program Files.
    /// </summary>
    internal static bool IsKnownTrackIrModule(string normalizedPath)
    {
        if (string.IsNullOrWhiteSpace(normalizedPath))
        {
            return false;
        }

        var fileName = Path.GetFileName(normalizedPath);
        if (!string.Equals(fileName, "NPClient.dll", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(fileName, "NPClient64.dll", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return IsUnderProgramFiles(normalizedPath)
            && normalizedPath.Contains(@"\NaturalPoint\", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUnderProgramFiles(string normalizedPath)
    {
        foreach (var root in GetProgramFilesPrefixes())
        {
            if (normalizedPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsUnderTrustedVendorRoot(string normalizedPath)
    {
        foreach (var root in GetTrustedVendorPrefixes())
        {
            if (normalizedPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static IReadOnlyList<string> GetProgramFilesPrefixes()
    {
        var roots = new List<string>(2);
        AddFolderPrefix(roots, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        AddFolderPrefix(roots, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        return roots;
    }

    private static IReadOnlyList<string> GetTrustedVendorPrefixes()
    {
        var roots = new List<string>(3);
        AddFolderPrefix(roots, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        AddFolderPrefix(roots, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        AddFolderPrefix(roots, Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
        return roots;
    }

    private static void AddFolderPrefix(List<string> list, string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        try
        {
            var full = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            if (!list.Contains(full, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(full);
            }
        }
        catch
        {
            // Ignore malformed environment paths.
        }
    }

    internal static bool HasValidAuthenticodeSignature(string filePath)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return false;
        }

        DateTime lastWriteUtc;
        try
        {
            lastWriteUtc = File.GetLastWriteTimeUtc(filePath);
        }
        catch
        {
            return false;
        }

        if (AuthenticodeCache.TryGetValue(filePath, out var cached) && cached.LastWriteUtc == lastWriteUtc)
        {
            return cached.IsSigned;
        }

        var isSigned = VerifyAuthenticodeWinTrust(filePath);
        AuthenticodeCache[filePath] = (lastWriteUtc, isSigned);
        return isSigned;
    }

    private static bool VerifyAuthenticodeWinTrust(string filePath)
    {
        var fileInfoPtr = IntPtr.Zero;
        var filePathPtr = IntPtr.Zero;
        try
        {
            filePathPtr = Marshal.StringToCoTaskMemUni(filePath);
            var fileInfo = new WINTRUST_FILE_INFO
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
                pcwszFilePath = filePathPtr,
                hFile = IntPtr.Zero,
                pgKnownSubject = IntPtr.Zero
            };

            fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, fDeleteOld: false);

            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = WtdUiNone,
                fdwRevocationChecks = WtdRevokeNone,
                dwUnionChoice = WtdChoiceFile,
                pFile = fileInfoPtr,
                dwStateAction = WtdStateActionVerify,
                dwProvFlags = WtdRevocationCheckNone | WtdCacheOnlyUrlRetrieval
            };

            var action = WintrustActionGenericVerifyV2;
            var status = WinVerifyTrust(IntPtr.Zero, ref action, ref data);

            data.dwStateAction = WtdStateActionClose;
            _ = WinVerifyTrust(IntPtr.Zero, ref action, ref data);

            return status == 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (fileInfoPtr != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(fileInfoPtr);
            }

            if (filePathPtr != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(filePathPtr);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        public IntPtr pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(
        IntPtr hwnd,
        ref Guid pgActionID,
        ref WINTRUST_DATA pWVTData);

    /// <summary>
    /// Allows only rFactor 1's built-in Trymedia/SafeDisc DRM temp stub
    /// (<c>%TEMP%\~e5.&lt;hex4&gt;.dir.&lt;hex4&gt;\~df&lt;hex4&gt;.tmp</c>, strictly <c>.tmp</c>).
    /// Any <c>.dll</c> or arbitrary file in <c>%TEMP%</c> remains blocked.
    /// </summary>
    internal static bool IsKnownRfactorDrmTempStub(string normalizedPath, string? tempRootOverride = null)
    {
        if (string.IsNullOrWhiteSpace(normalizedPath))
        {
            return false;
        }

        var tempDir = tempRootOverride ?? Path.GetTempPath();
        if (string.IsNullOrWhiteSpace(tempDir))
        {
            return false;
        }

        string tempRootWithSep;
        try
        {
            tempRootWithSep = Path.GetFullPath(tempDir)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
        }
        catch
        {
            return false;
        }

        if (!normalizedPath.StartsWith(tempRootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var relative = normalizedPath.Substring(tempRootWithSep.Length);
        return TrymediaDrmTempStubRegex.IsMatch(relative);
    }

    private static IReadOnlyList<string> GetTrustedSystemPrefixes()
    {
        var sysRoot = Environment.GetEnvironmentVariable("SystemRoot");
        if (string.IsNullOrWhiteSpace(sysRoot))
        {
            sysRoot = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        }

        if (string.IsNullOrWhiteSpace(sysRoot))
        {
            return Array.Empty<string>();
        }

        var fullRoot = Path.GetFullPath(sysRoot).TrimEnd(Path.DirectorySeparatorChar);
        return
        [
            fullRoot + Path.DirectorySeparatorChar + "System32" + Path.DirectorySeparatorChar,
            fullRoot + Path.DirectorySeparatorChar + "SysWOW64" + Path.DirectorySeparatorChar,
            fullRoot + Path.DirectorySeparatorChar + "WinSxS" + Path.DirectorySeparatorChar,
            fullRoot + Path.DirectorySeparatorChar + "AppPatch" + Path.DirectorySeparatorChar,
            fullRoot + Path.DirectorySeparatorChar + "System32" + Path.DirectorySeparatorChar + "DriverStore" + Path.DirectorySeparatorChar
        ];
    }

    private static void TryTerminateProcess(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            proc.Kill(entireProcessTree: true);
        }
        catch
        {
            // Process may have already exited.
        }
    }
}
