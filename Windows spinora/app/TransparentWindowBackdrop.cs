using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using System.Runtime.InteropServices;
using Windows.UI;

namespace SpinoraNative;

/// <summary>
/// Custom per-pixel transparent SystemBackdrop for WinUI 3 windows.
/// Replaces the default solid black (#000000) DirectComposition target brush with a
/// 100% transparent CompositionColorBrush and enables DWM blur-behind transparency
/// so an Apple-style squircle/capsule control can float on the desktop with ANY
/// corner radius (20px pill -> 34px card) and zero black or rectangular corners.
/// </summary>
public sealed class TransparentWindowBackdrop : SystemBackdrop
{
    // CRITICAL: Keep the WinRT Windows.UI.Composition.Compositor permanently rooted per UI thread!
    // If left as a local variable, .NET GC finalizes/closes the Compositor on a subsequent click/allocation,
    // which tears down `_clearBrush` while the secondary Window's target is actively bound -> native crash!
    [ThreadStatic]
    private static Windows.UI.Composition.Compositor? s_threadCompositor;

    private Windows.UI.Composition.CompositionColorBrush? _clearBrush;

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS
    {
        public int cxLeftWidth;
        public int cxRightWidth;
        public int cyTopHeight;
        public int cyBottomHeight;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWM_BLURBEHIND
    {
        public uint dwFlags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fEnable;
        public IntPtr hRgnBlur;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fTransitionOnMaximized;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref MARGINS pMarInset);

    [DllImport("dwmapi.dll")]
    private static extern int DwmEnableBlurBehindWindow(IntPtr hWnd, ref DWM_BLURBEHIND pBlurBehind);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRectRgn(int x1, int y1, int x2, int y2);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    public static void EnableDwmTransparency(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        var margins = new MARGINS { cxLeftWidth = -1, cxRightWidth = -1, cyTopHeight = -1, cyBottomHeight = -1 };
        _ = DwmExtendFrameIntoClientArea(hwnd, ref margins);

        IntPtr emptyRgn = CreateRectRgn(-2, -2, -1, -1);
        var bb = new DWM_BLURBEHIND
        {
            dwFlags = 0x00000001 | 0x00000002, // DWM_BB_ENABLE | DWM_BB_BLURREGION
            fEnable = true,
            hRgnBlur = emptyRgn,
            fTransitionOnMaximized = false,
        };
        _ = DwmEnableBlurBehindWindow(hwnd, ref bb);
        if (emptyRgn != IntPtr.Zero)
        {
            _ = DeleteObject(emptyRgn);
        }
    }

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);
        var compositor = s_threadCompositor ??= new Windows.UI.Composition.Compositor();
        _clearBrush ??= compositor.CreateColorBrush(Color.FromArgb(0, 0, 0, 0));
        connectedTarget.SystemBackdrop = _clearBrush;
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        try { disconnectedTarget.SystemBackdrop = null; } catch { }
        base.OnTargetDisconnected(disconnectedTarget);
        var brush = _clearBrush;
        _clearBrush = null;
        try { brush?.Dispose(); } catch { }
    }
}
