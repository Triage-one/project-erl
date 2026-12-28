using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Rf1Launcher.Core.Monitoring;

/// <summary>
/// Abstraction for enumerating loaded modules of a target process and running process names.
/// </summary>
public interface IProcessModuleScanner
{
    IReadOnlyList<string> GetModules(int pid);
    IReadOnlyList<string> GetRunningProcessNames();
}

/// <summary>
/// WOW64-aware Win32 Toolhelp32 module enumerator using TH32CS_SNAPMODULE | TH32CS_SNAPMODULE32
/// so an x64 launcher can inspect 32-bit modules loaded inside rFactor.exe.
/// </summary>
public sealed partial class Win32ModuleEnumerator : IProcessModuleScanner
{
    private const uint Th32csSnapModule = 0x00000008;
    private const uint Th32csSnapModule32 = 0x00000010;
    private const int ErrorNoMoreFiles = 18;
    private const int ErrorBadLength = 24;
    private const int ErrorPartialCopy = 299;
    private const int MaxSnapshotAttempts = 12;
    private const int RetryDelayMs = 80;
    private static readonly IntPtr InvalidHandleValue = new(-1);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MODULEENTRY32W
    {
        public uint dwSize;
        public uint th32ModuleID;
        public uint th32ProcessID;
        public uint GlblcntUsage;
        public uint ProccntUsage;
        public IntPtr modBaseAddr;
        public uint modBaseSize;
        public IntPtr hModule;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szModule;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExePath;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Module32FirstW(IntPtr hSnapshot, ref MODULEENTRY32W lpme);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Module32NextW(IntPtr hSnapshot, ref MODULEENTRY32W lpme);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    /// <summary>
    /// Enumerates all 32-bit and 64-bit module file paths loaded into the specified process.
    /// Retries transient WOW64 initialization errors with a 20ms backoff, and surfaces Win32 errors
    /// when the target process is still alive (preventing silent fail-open).
    /// </summary>
    public IReadOnlyList<string> GetModules(int pid)
    {
        if (!OperatingSystem.IsWindows() || pid <= 0)
        {
            return Array.Empty<string>();
        }

        var modules = new List<string>();
        var lastError = 0;

        for (var attempt = 0; attempt < MaxSnapshotAttempts; attempt++)
        {
            var snapshot = CreateToolhelp32Snapshot(Th32csSnapModule | Th32csSnapModule32, (uint)pid);
            if (snapshot == InvalidHandleValue || snapshot == IntPtr.Zero)
            {
                lastError = Marshal.GetLastWin32Error();
                if (lastError != ErrorBadLength && lastError != ErrorPartialCopy)
                {
                    if (!IsProcessAlive(pid))
                    {
                        return modules;
                    }

                    throw new Win32Exception(
                        lastError,
                        $"CreateToolhelp32Snapshot failed for running PID {pid} with Win32 error {lastError}.");
                }

                if (attempt + 1 < MaxSnapshotAttempts)
                {
                    Thread.Sleep(RetryDelayMs);
                }

                continue;
            }

            try
            {
                var entry = new MODULEENTRY32W
                {
                    dwSize = (uint)Marshal.SizeOf<MODULEENTRY32W>()
                };

                if (Module32FirstW(snapshot, ref entry))
                {
                    do
                    {
                        if (!string.IsNullOrWhiteSpace(entry.szExePath))
                        {
                            modules.Add(entry.szExePath);
                        }
                    }
                    while (Module32NextW(snapshot, ref entry));

                    return modules;
                }

                lastError = Marshal.GetLastWin32Error();
                if (lastError == ErrorNoMoreFiles && attempt + 1 < MaxSnapshotAttempts)
                {
                    // 32-bit WOW64 process loader (PEB->Ldr) may not be populated yet right after launch.
                    Thread.Sleep(RetryDelayMs);
                    continue;
                }

                if (IsProcessAlive(pid))
                {
                    throw new Win32Exception(
                        lastError,
                        $"Module32FirstW failed for running PID {pid} with Win32 error {lastError}.");
                }

                return modules;
            }
            finally
            {
                CloseHandle(snapshot);
            }
        }

        if (IsProcessAlive(pid) && lastError != 0)
        {
            throw new Win32Exception(
                lastError,
                $"Module enumeration failed for running PID {pid} after {MaxSnapshotAttempts} attempts (Win32 error {lastError}).");
        }

        return modules;
    }

    private static bool IsProcessAlive(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            return !proc.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (Win32Exception)
        {
            // Access denied probing HasExited implies the PID still exists.
            return true;
        }
    }

    /// <summary>
    /// Returns the names of currently running processes on the host.
    /// </summary>
    public IReadOnlyList<string> GetRunningProcessNames()
    {
        var names = new List<string>();
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                names.Add(proc.ProcessName);
            }
            catch
            {
                // Ignore processes that exit or deny access during enumeration.
            }
            finally
            {
                proc.Dispose();
            }
        }
        return names;
    }
}
