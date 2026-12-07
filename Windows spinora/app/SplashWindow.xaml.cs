using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using WinRT.Interop;

namespace SpinoraNative;

public sealed partial class SplashWindow : Window
{
    private readonly DispatcherTimer _spinTimer;
    private double _angle;
    public RectInt32 TargetBounds { get; }
    public double CurrentAngle => _angle;

    public SplashWindow()
    {
        InitializeComponent();
        Title = "Spinora";

        var hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);

        if (appWindow.Presenter is OverlappedPresenter p)
        {
            p.IsAlwaysOnTop = true;
            p.IsResizable = false;
            p.IsMinimizable = false;
            p.IsMaximizable = false;
            p.SetBorderAndTitleBar(true, false);
        }

        var area = DisplayArea.GetFromWindowId(windowId, DisplayAreaFallback.Primary).WorkArea;
        int w = Math.Min((int)(area.Width * 0.86), Math.Max(1180, (int)(area.Width * 0.80)));
        int h = Math.Min((int)(area.Height * 0.86), Math.Max(720, (int)(area.Height * 0.78)));
        TargetBounds = new RectInt32(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
        appWindow.MoveAndResize(TargetBounds);

        _spinTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _spinTimer.Tick += (_, _) =>
        {
            _angle = (_angle + 3.8) % 360.0;
            if (SplashCdRotate != null) SplashCdRotate.Angle = _angle;
        };
        _spinTimer.Start();

        Closed += (_, _) => _spinTimer.Stop();
    }
}
