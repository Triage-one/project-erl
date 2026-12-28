using Rf1Launcher.Core.Launching;
using Xunit;

namespace Rf1Launcher.Tests;

public sealed class BorderlessWindowHelperTests
{
    private const nint WS_VISIBLE = 0x10000000;
    private const nint WS_CLIPSIBLINGS = 0x04000000;
    private const nint WS_CLIPCHILDREN = 0x02000000;
    private const nint WS_EX_APPWINDOW = 0x00040000;

    [Fact]
    public void ComputeBorderlessStyle_StripsCaptionAndFrameBits_WhilePreservingVisibilityAndClipFlags()
    {
        nint overlappedWindow =
            WS_VISIBLE
            | WS_CLIPSIBLINGS
            | WS_CLIPCHILDREN
            | BorderlessWindowHelper.WS_CAPTION
            | BorderlessWindowHelper.WS_THICKFRAME
            | BorderlessWindowHelper.WS_MINIMIZEBOX
            | BorderlessWindowHelper.WS_MAXIMIZEBOX
            | BorderlessWindowHelper.WS_SYSMENU;

        nint result = BorderlessWindowHelper.ComputeBorderlessStyle(overlappedWindow);

        Assert.Equal(WS_VISIBLE | WS_CLIPSIBLINGS | WS_CLIPCHILDREN, result);
        Assert.Equal((nint)0, result & BorderlessWindowHelper.BorderStylesToStrip);
    }

    [Fact]
    public void ComputeBorderlessExStyle_StripsFrameExtendedStyles_WhilePreservingAppWindow()
    {
        nint framedExStyle =
            WS_EX_APPWINDOW
            | BorderlessWindowHelper.WS_EX_DLGMODALFRAME
            | BorderlessWindowHelper.WS_EX_WINDOWEDGE
            | BorderlessWindowHelper.WS_EX_CLIENTEDGE
            | BorderlessWindowHelper.WS_EX_STATICEDGE;

        nint result = BorderlessWindowHelper.ComputeBorderlessExStyle(framedExStyle);

        Assert.Equal(WS_EX_APPWINDOW, result);
        Assert.Equal((nint)0, result & BorderlessWindowHelper.BorderExStylesToStrip);
    }

    [Fact]
    public void NeedsBorderlessUpdate_DetectsRemainingFrameBitsOrMismatchedMonitorBounds()
    {
        nint cleanStyle = WS_VISIBLE | WS_CLIPSIBLINGS;
        nint cleanExStyle = WS_EX_APPWINDOW;

        Assert.False(BorderlessWindowHelper.NeedsBorderlessUpdate(
            cleanStyle, cleanExStyle,
            0, 0, 1920, 1080,
            0, 0, 1920, 1080));

        // Still has caption bit
        Assert.True(BorderlessWindowHelper.NeedsBorderlessUpdate(
            cleanStyle | BorderlessWindowHelper.WS_CAPTION, cleanExStyle,
            0, 0, 1920, 1080,
            0, 0, 1920, 1080));

        // Still has extended window edge bit
        Assert.True(BorderlessWindowHelper.NeedsBorderlessUpdate(
            cleanStyle, cleanExStyle | BorderlessWindowHelper.WS_EX_WINDOWEDGE,
            0, 0, 1920, 1080,
            0, 0, 1920, 1080));

        // Window offset/clipped from full monitor bounds
        Assert.True(BorderlessWindowHelper.NeedsBorderlessUpdate(
            cleanStyle, cleanExStyle,
            8, 31, 1928, 1111,
            0, 0, 1920, 1080));
    }

    [Fact]
    public async Task WatchAndApplyBorderlessAsync_ExitsCleanlyOnCancellation()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await BorderlessWindowHelper.WatchAndApplyBorderlessAsync(Environment.ProcessId, cts.Token);
    }
}
