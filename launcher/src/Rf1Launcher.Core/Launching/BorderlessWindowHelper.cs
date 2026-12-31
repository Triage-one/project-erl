using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Rf1Launcher.Core.Launching;

/// <summary>
/// Converts a windowed <c>rFactor.exe</c> rendering window into true edge-to-edge
/// borderless fullscreen (zero title bar/frame) so Win32 HUD overlays remain visible
/// on top while preserving full-monitor presentation even across D3D9 device resets.
/// </summary>
public static class BorderlessWindowHelper
{
    public const int GWL_STYLE = -16;
    public const int GWL_EXSTYLE = -20;

    public const nint WS_CAPTION = 0x00C00000;
    public const nint WS_THICKFRAME = 0x00040000;
    public const nint WS_MINIMIZEBOX = 0x00020000;
    public const nint WS_MAXIMIZEBOX = 0x00010000;
    public const nint WS_SYSMENU = 0x00080000;

    public const nint WS_EX_DLGMODALFRAME = 0x00000001;
    public const nint WS_EX_WINDOWEDGE = 0x00000100;
    public const nint WS_EX_CLIENTEDGE = 0x00000200;
    public const nint WS_EX_STATICEDGE = 0x00020000;

    public const nint BorderStylesToStrip =
        WS_CAPTION | WS_THICKFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX | WS_SYSMENU;

    public const nint BorderExStylesToStrip =
        WS_EX_DLGMODALFRAME | WS_EX_WINDOWEDGE | WS_EX_CLIENTEDGE | WS_EX_STATICEDGE;

    private const uint GW_OWNER = 4;
    private const uint MONITOR_DEFAULTTONEAREST = 2;

    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;
    private const uint SWP_SHOWWINDOW = 0x0040;

    private const int MinRenderWindowWidth = 320;
    private const int MinRenderWindowHeight = 200;

    /// <summary>
    /// Strips window caption, sizing frame, minimize/maximize boxes, and system menu bits.
    /// </summary>
    public static nint ComputeBorderlessStyle(nint currentStyle) =>
        currentStyle & ~BorderStylesToStrip;

    /// <summary>
    /// Strips dialog/window/client/static edge extended frame bits.
    /// </summary>
    public static nint ComputeBorderlessExStyle(nint currentExStyle) =>
        currentExStyle & ~BorderExStylesToStrip;

    /// <summary>
    /// Determines whether the window still has any frame/border styles or does not cover
    /// its monitor bounds edge-to-edge.
    /// </summary>
    public static bool NeedsBorderlessUpdate(
        nint currentStyle,
        nint currentExStyle,
        int windowLeft,
        int windowTop,
        int windowRight,
        int windowBottom,
        int monitorLeft,
        int monitorTop,
        int monitorRight,
        int monitorBottom)
    {
        if ((currentStyle & BorderStylesToStrip) != 0 ||
            (currentExStyle & BorderExStylesToStrip) != 0)
        {
            return true;
        }

        return windowLeft != monitorLeft
            || windowTop != monitorTop
            || windowRight != monitorRight
            || windowBottom != monitorBottom;
    }

    /// <summary>
    /// Finds the primary visible top-level rendering window for <paramref name="processId"/>
    /// and applies borderless edge-to-edge fullscreen if needed.
    /// </summary>
    public static bool TryApplyBorderless(int processId)
    {
        if (!OperatingSystem.IsWindows() || processId <= 0)
        {
            return false;
        }

        var hwnd = FindPrimaryRenderWindow(processId);
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (monitor == IntPtr.Zero)
        {
            return false;
        }

        var monitorInfo = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(monitor, ref monitorInfo))
        {
            return false;
        }

        if (!GetWindowRect(hwnd, out var rect))
        {
            return false;
        }

        var currentStyle = GetWindowLongPtrCompat(hwnd, GWL_STYLE);
        var currentExStyle = GetWindowLongPtrCompat(hwnd, GWL_EXSTYLE);
        var mon = monitorInfo.rcMonitor;

        if (!NeedsBorderlessUpdate(
            currentStyle,
            currentExStyle,
            rect.Left,
            rect.Top,
            rect.Right,
            rect.Bottom,
            mon.Left,
            mon.Top,
            mon.Right,
            mon.Bottom))
        {
            return true;
        }

        var borderlessStyle = ComputeBorderlessStyle(currentStyle);
        var borderlessExStyle = ComputeBorderlessExStyle(currentExStyle);

        if (borderlessStyle != currentStyle)
        {
            SetWindowLongPtrCompat(hwnd, GWL_STYLE, borderlessStyle);
        }

        if (borderlessExStyle != currentExStyle)
        {
            SetWindowLongPtrCompat(hwnd, GWL_EXSTYLE, borderlessExStyle);
        }

        return SetWindowPos(
            hwnd,
            IntPtr.Zero,
            mon.Left,
            mon.Top,
            mon.Right - mon.Left,
            mon.Bottom - mon.Top,
            SWP_FRAMECHANGED | SWP_SHOWWINDOW | SWP_NOACTIVATE | SWP_NOZORDER);
    }

    /// <summary>
    /// Runs a lightweight startup watcher that applies borderless edge-to-edge fullscreen
    /// to <paramref name="processId"/>'s render window and stops polling once applied and
    /// confirmed stable (avoiding continuous EnumWindows/GetWindowRect syscalls mid-race).
    /// </summary>
    public static async Task WatchAndApplyBorderlessAsync(int processId, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows() || processId <= 0)
        {
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        var consecutiveApplied = 0;
        while (!ct.IsCancellationRequested)
        {
            var applied = false;
            try
            {
                applied = TryApplyBorderless(processId);
            }
            catch
            {
                // Best-effort window styling must never crash the launcher lifecycle.
            }

            if (applied)
            {
                consecutiveApplied++;
                // Allow a brief post-apply settle window for initial D3D9 startup, then stop polling.
                if (consecutiveApplied >= 3 && stopwatch.Elapsed >= TimeSpan.FromSeconds(10))
                {
                    break;
                }
            }
            else
            {
                consecutiveApplied = 0;
            }

            var delay = stopwatch.Elapsed < TimeSpan.FromSeconds(15)
                ? TimeSpan.FromMilliseconds(500)
                : TimeSpan.FromSeconds(2);

            await Task.Delay(delay, ct).ConfigureAwait(false);
        }
    }

    private static IntPtr FindPrimaryRenderWindow(int processId)
    {
        IntPtr bestHwnd = IntPtr.Zero;
        long bestArea = -1;

        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var windowPid);
            if (windowPid != (uint)processId)
            {
                return true;
            }

            if (!IsWindowVisible(hwnd) || GetWindow(hwnd, GW_OWNER) != IntPtr.Zero)
            {
                return true;
            }

            if (!GetWindowRect(hwnd, out var rect))
            {
                return true;
            }

            var width = rect.Right - rect.Left;
            var height = rect.Bottom - rect.Top;
            if (width < MinRenderWindowWidth || height < MinRenderWindowHeight)
            {
                return true;
            }

            var area = (long)width * height;
            if (area > bestArea)
            {
                bestArea = area;
                bestHwnd = hwnd;
            }

            return true;
        }, IntPtr.Zero);

        return bestHwnd;
    }

    private static nint GetWindowLongPtrCompat(IntPtr hwnd, int index) =>
        IntPtr.Size == 8
            ? GetWindowLongPtrW(hwnd, index)
            : GetWindowLongW(hwnd, index);

    private static nint SetWindowLongPtrCompat(IntPtr hwnd, int index, nint newValue) =>
        IntPtr.Size == 8
            ? SetWindowLongPtrW(hwnd, index, newValue)
            : SetWindowLongW(hwnd, index, (int)newValue);

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLongW(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern nint GetWindowLongPtrW(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLongW(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern nint SetWindowLongPtrW(IntPtr hWnd, int nIndex, nint dwNewLong);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);
}
