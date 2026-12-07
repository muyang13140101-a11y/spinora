using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI;
using WinRT.Interop;

namespace SpinoraNative;

/// <summary>
/// Atrium-powered Desktop Dynamic Island:
/// - Self-excluded live GPU Desktop Duplication (`WCA_EXCLUDED_FROM_DDA = 24` -> screenshots & OBS still capture it!)
/// - Fixed constant `464x184 DIP` window & `SurfaceImageSource` texture in Liquid Glass mode (`zero` 60fps surface
///   reallocation churn, `zero` `SWP_FRAMECHANGED` layout re-entrancy!)
/// - Sub-pixel analytical `AtriumSpring` morphing (`308x40` R20 pill <-> `420x146` R32 squircle) via `GlassParams.Shape`
///   with WinUI `InputNonClientPointerSource` passthrough strips so outer areas remain 100% click-through!
/// - Permanently rooted `TransparentWindowBackdrop` instance (never re-assigned unless switching Acrylic <-> Liquid Glass)
/// </summary>
public sealed partial class DynamicIslandWindow : Window
{
    private readonly AppWindow _appWindow;
    private readonly Microsoft.UI.WindowId _windowId;
    private readonly IntPtr _hwnd;
    private readonly DispatcherTimer _animTimer;
    private readonly TransparentWindowBackdrop _transparentBackdrop = new();
    private DesktopAcrylicBackdrop? _acrylicBackdrop;
    private string _appliedBackdropMode = "";
    private bool _isIslandShown;

    private bool _isPlaying;
    private double _eqPhase;
    private double _spinAngle;
    private long _lastTick;
    private string _lastCompactText = "";
    private double _marqueeOffsetX;
    private double _marqueePauseSecs;
    private double _marqueeEndHoldSecs;
    private Grid? _compactLyricClipHost;
    private TranslateTransform? _compactMarqueeTransform;

    private const double INSET_DIP = 14.0;
    private const double TOP_PAD_DIP = 2.0;
    private const double COMPACT_W = 308.0;
    private const double COMPACT_H = 40.0;
    private const double COMPACT_R = 20.0;
    private const double EXP_W = 420.0;
    private const double EXP_H = 146.0;
    private const double EXP_R = 32.0;

    // Fixed inner & outer DIP canvas in dxgi_refract mode (accommodates Pop spring 1.04 overshoot + 14 DIP shadow room)
    private const double CANVAS_W = 436.0;
    private const double CANVAS_H = 156.0;
    private const double FIXED_WIN_DIP_W = CANVAS_W + INSET_DIP * 2.0; // 464 DIP
    private const double FIXED_WIN_DIP_H = CANVAS_H + INSET_DIP * 2.0; // 184 DIP

    private float _springPos;     // 0.0 = Compact, 1.0 = Expanded
    private float _springVel;
    private float _springTarget;
    private int _centerPhysicalX;
    private int _capsuleTopPhysicalY;
    private (int X, int Y, int W, int H) _appliedWinBounds = (int.MinValue, int.MinValue, 0, 0);

    private bool _isPointerDown;
    private bool _isDraggingWindow;
    private uint _activePointerId;
    private POINT _downCursorScreenPt;
    private POINT _prevDragCursorPt;
    private int _downWindowX;
    private int _downWindowY;

    private Border?[] _eqBars = Array.Empty<Border?>();
    private Border?[] _compactEqBars = Array.Empty<Border?>();
    private Border? _islandBackdropGrid;
    private Grid? _capsuleContentBox;
    private string _glassMode = "dxgi_refract";
    private Grid? _compactRow;
    private Grid? _expandedView;
    private TextBlock? _compactTrackText;
    private TextBlock? _islandLyricText;
    private RotateTransform? _miniCoverRotate;
    private ImageBrush? _compactMiniBrush;
    private GradientStop? _islandStop1;
    private GradientStop? _islandStop2;
    private GradientStop? _islandStop3;
    private GradientStop? _islandOrbStop1;
    private GradientStop? _islandOrbStop2;

    private Grid? _contextMenuOverlay;
    private LiquidGlassControl? _contextMenuCard;
    private TextBlock? _ctxTxtToggleExpand;
    private FontIcon? _ctxIconToggleExpand;
    private bool _contextMenuOpen;

    public event Action? ShowMainRequested;
    public event Action? HideRequested;

    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const uint WS_POPUP = 0x80000000;
    private const uint WS_CAPTION = 0x00C00000;
    private const uint WS_THICKFRAME = 0x00040000;
    private const uint WS_SYSMENU = 0x00080000;
    private const uint WS_MINIMIZEBOX = 0x00020000;
    private const uint WS_MAXIMIZEBOX = 0x010000;
    private const uint WS_EX_TOPMOST = 0x00000008;
    private const uint WS_EX_TOOLWINDOW = 0x00000080;

    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const uint DWMWCP_DONOTROUND = 1;
    private const uint DWMWA_COLOR_NONE = 0xFFFFFFFE;

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool bRedraw);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int cx, int cy);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref uint attrValue, int attrSize);

    public DynamicIslandWindow()
    {
        InitializeComponent();
        Title = "Spinora Island";

        _hwnd = WindowNative.GetWindowHandle(this);
        _windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(_hwnd);
        _appWindow = AppWindow.GetFromWindowId(_windowId);

        if (_appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = false;
            presenter.IsMinimizable = false;
            presenter.IsMaximizable = false;
            presenter.SetBorderAndTitleBar(false, false);
        }

        ConfigureFramelessTopmostDesktopStyle();

        double scale = Math.Max(1.0, GetDpiForWindow(_hwnd) / 96.0);
        var area = DisplayArea.GetFromWindowId(_windowId, DisplayAreaFallback.Primary).WorkArea;
        _centerPhysicalX = area.X + area.Width / 2;
        _capsuleTopPhysicalY = area.Y + (int)Math.Round(18.0 * scale);

        if (Content is FrameworkElement root)
        {
            IslandRoot ??= root.FindName(nameof(IslandRoot)) as Grid ?? root as Grid;
            IslandCapsule ??= root.FindName(nameof(IslandCapsule)) as LiquidGlassControl;
            IslandTitle ??= root.FindName(nameof(IslandTitle)) as TextBlock;
            IslandArtist ??= root.FindName(nameof(IslandArtist)) as TextBlock;
            IslandThumb ??= root.FindName(nameof(IslandThumb)) as Image;
            IslandProgress ??= root.FindName(nameof(IslandProgress)) as ProgressBar;
            _islandBackdropGrid = root.FindName("IslandBackdropGrid") as Border;
            _capsuleContentBox = root.FindName("CapsuleContentBox") as Grid;
            _compactRow = root.FindName("CompactRow") as Grid;
            _expandedView = root.FindName("ExpandedView") as Grid;
            _compactTrackText = root.FindName("CompactTrackText") as TextBlock;
            _islandLyricText = root.FindName("IslandLyricText") as TextBlock;
            _miniCoverRotate = root.FindName("MiniCoverRotate") as RotateTransform;
            _compactMiniBrush = root.FindName("CompactMiniBrush") as ImageBrush;
            _islandStop1 = root.FindName("IslandStop1") as GradientStop;
            _islandStop2 = root.FindName("IslandStop2") as GradientStop;
            _islandStop3 = root.FindName("IslandStop3") as GradientStop;
            _islandOrbStop1 = root.FindName("IslandOrbStop1") as GradientStop;
            _islandOrbStop2 = root.FindName("IslandOrbStop2") as GradientStop;

            _eqBars = new[]
            {
                root.FindName("EqBar1") as Border,
                root.FindName("EqBar2") as Border,
                root.FindName("EqBar3") as Border,
                root.FindName("EqBar4") as Border,
                root.FindName("EqBar5") as Border,
                root.FindName("EqBar6") as Border,
                root.FindName("EqBar7") as Border,
                root.FindName("EqBar8") as Border,
                root.FindName("EqBar9") as Border,
                root.FindName("EqBar10") as Border,
            };
            _compactEqBars = new[]
            {
                root.FindName("CompactEq1") as Border,
                root.FindName("CompactEq2") as Border,
                root.FindName("CompactEq3") as Border,
                root.FindName("CompactEq4") as Border,
                root.FindName("CompactEq5") as Border,
                root.FindName("CompactEq6") as Border,
            };
            ApplyLiquidGlassWaveBrushes();

            _contextMenuOverlay = root.FindName("IslandContextMenuOverlay") as Grid;
            _contextMenuCard = root.FindName("IslandContextMenuCard") as LiquidGlassControl;
            _ctxTxtToggleExpand = root.FindName("CtxTxtToggleExpand") as TextBlock;
            _ctxIconToggleExpand = root.FindName("CtxIconToggleExpand") as FontIcon;
            if (_contextMenuOverlay != null)
            {
                _contextMenuOverlay.PointerPressed += (_, ev) =>
                {
                    if (_contextMenuCard != null && ev.OriginalSource is DependencyObject src && IsInsideElement(src, _contextMenuCard))
                        return;
                    CloseContextMenu();
                    ev.Handled = true;
                };
            }
            _compactLyricClipHost = root.FindName("CompactLyricClipHost") as Grid;
            _compactMarqueeTransform = root.FindName("CompactMarqueeTransform") as TranslateTransform;
            if (_compactLyricClipHost != null)
            {
                _compactLyricClipHost.SizeChanged += (_, sz) =>
                {
                    if (sz.NewSize.Width > 0 && sz.NewSize.Height > 0)
                    {
                        _compactLyricClipHost.Clip = new RectangleGeometry
                        {
                            Rect = new Windows.Foundation.Rect(0, 0, sz.NewSize.Width, sz.NewSize.Height),
                        };
                    }
                };
            }

            if (IslandCapsule != null)
            {
                IslandCapsule.InsetDipOverride = INSET_DIP;
                IslandCapsule.BackdropKindOverride = 2;
                IslandCapsule.EnableHoverWave = true;
                IslandCapsule.IsHostVisible = false;
            }

            if (IslandRoot != null)
            {
                IslandRoot.PointerPressed += IslandRoot_PointerPressed;
                IslandRoot.PointerMoved += IslandRoot_PointerMoved;
                IslandRoot.PointerReleased += IslandRoot_PointerReleased;
                IslandRoot.PointerCanceled += IslandRoot_PointerReleased;
            }

            if (root.FindName("CtxBtnShowMain") is Button bMain)
                bMain.Click += (_, _) => { CloseContextMenu(); ShowMainRequested?.Invoke(); };
            if (root.FindName("CtxBtnToggleExpand") is Button bToggle)
                bToggle.Click += (_, _) => { CloseContextMenu(); SetExpandedTarget(_springTarget < 0.5f); };
            if (root.FindName("CtxBtnCloseIsland") is Button bClose)
                bClose.Click += (_, _) =>
                {
                    CloseContextMenu();
                    HideIsland();
                    HideRequested?.Invoke();
                };
            if (root.FindName(nameof(BtnIslandPrev)) is Button bPrev) bPrev.Click += (_, _) => _ = Task.Run(() => NativeCore.ConsumeUtf8(NativeCore.spinora_l1_smtc_query_json("prev", (string?)null)));
            if (root.FindName(nameof(BtnIslandPlay)) is Button bPlay) bPlay.Click += (_, _) =>
            {
                bool nextPlaying = !_isPlaying;
                _isPlaying = nextPlaying;
                bPlay.Content = nextPlaying ? "\uE769" : "\uE768";
                string cmd = nextPlaying ? "play" : "pause";
                _ = Task.Run(() => NativeCore.ConsumeUtf8(NativeCore.spinora_l1_smtc_query_json(cmd, (string?)null)));
            };
            if (root.FindName(nameof(BtnIslandNext)) is Button bNext) bNext.Click += (_, _) => _ = Task.Run(() => NativeCore.ConsumeUtf8(NativeCore.spinora_l1_smtc_query_json("next", (string?)null)));
        }

        NativeCore.spinora_glass_init();
        _lastTick = Stopwatch.GetTimestamp();
        _animTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _animTimer.Tick += OnAnimTick;

        SetGlassMode(_glassMode);
        ApplyMorphFrame(0f, forceWindowPlacement: true, updatePassthrough: true);
    }

    public float CurrentSpringPos => _springPos;
    public bool IsExpandedTarget => _springTarget > 0.5f;

    private void SetExpandedTarget(bool expand)
    {
        _springTarget = expand ? 1f : 0f;
        // When expanding, immediately open passthrough region to the expanded bounds so clicks during Pop animation feel instant!
        if (expand && _glassMode == "dxgi_refract")
        {
            UpdateDesktopPassthroughRegions(EXP_W, EXP_H);
        }
    }

    public void SimulateCapsuleClickForVerify()
    {
        SetExpandedTarget(_springTarget < 0.5f);
    }

    private void ConfigureFramelessTopmostDesktopStyle()
    {
        long style = GetWindowLongPtr(_hwnd, GWL_STYLE).ToInt64();
        style &= ~(long)(WS_CAPTION | WS_THICKFRAME | WS_SYSMENU | WS_MINIMIZEBOX | WS_MAXIMIZEBOX);
        style |= (long)WS_POPUP;
        SetWindowLongPtr(_hwnd, GWL_STYLE, new IntPtr(style));

        long exStyle = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
        exStyle |= (long)(WS_EX_TOPMOST | WS_EX_TOOLWINDOW);
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(exStyle));

        uint borderNone = DWMWA_COLOR_NONE;
        _ = DwmSetWindowAttribute(_hwnd, DWMWA_BORDER_COLOR, ref borderNone, sizeof(uint));

        uint noRound = DWMWCP_DONOTROUND;
        _ = DwmSetWindowAttribute(_hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref noRound, sizeof(uint));

        TransparentWindowBackdrop.EnableDwmTransparency(_hwnd);
    }

    private void IslandRoot_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (IslandRoot == null) return;
        if (e.OriginalSource is DependencyObject src && IsInsideButton(src)) return;

        var ptRoot = e.GetCurrentPoint(IslandRoot);
        if (ptRoot.Properties.IsRightButtonPressed)
        {
            OpenContextMenuAt(ptRoot.Position);
            e.Handled = true;
            return;
        }
        if (_contextMenuOpen)
        {
            CloseContextMenu();
            e.Handled = true;
            return;
        }
        if (!ptRoot.Properties.IsLeftButtonPressed) return;

        // Ignore clicks outside the active morphed capsule area in fixed-canvas mode
        if (_glassMode == "dxgi_refract" && _capsuleContentBox != null)
        {
            var ptBox = e.GetCurrentPoint(_capsuleContentBox).Position;
            if (ptBox.X < -4 || ptBox.Y < -4 || ptBox.X > _capsuleContentBox.Width + 4 || ptBox.Y > _capsuleContentBox.Height + 4)
            {
                return;
            }
        }

        GetCursorPos(out _downCursorScreenPt);
        _prevDragCursorPt = _downCursorScreenPt;
        var pos = _appWindow.Position;
        _downWindowX = pos.X;
        _downWindowY = pos.Y;
        _isPointerDown = true;
        _isDraggingWindow = false;
        _activePointerId = e.Pointer.PointerId;
        IslandRoot.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void IslandRoot_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isPointerDown || e.Pointer.PointerId != _activePointerId) return;

        GetCursorPos(out var curPt);
        int dx = curPt.X - _downCursorScreenPt.X;
        int dy = curPt.Y - _downCursorScreenPt.Y;

        if (!_isDraggingWindow && (Math.Abs(dx) > 4 || Math.Abs(dy) > 4))
        {
            _isDraggingWindow = true;
        }

        if (_isDraggingWindow)
        {
            double scale = Math.Max(1.0, GetDpiForWindow(_hwnd) / 96.0);
            int stepDx = curPt.X - _prevDragCursorPt.X;
            int stepDy = curPt.Y - _prevDragCursorPt.Y;
            _prevDragCursorPt = curPt;

            int newX = _downWindowX + dx;
            int newY = _downWindowY + dy;
            SetWindowPos(_hwnd, HWND_TOPMOST, newX, newY, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
            _appliedWinBounds = (newX, newY, _appliedWinBounds.W, _appliedWinBounds.H);
            _centerPhysicalX = newX + _appliedWinBounds.W / 2;
            _capsuleTopPhysicalY = _glassMode == "acrylic"
                ? newY
                : newY + (int)Math.Round((INSET_DIP + TOP_PAD_DIP) * scale);
            if (IslandCapsule != null)
            {
                IslandCapsule.DesktopScreenOriginOverride = (newX, newY);
                IslandCapsule.InjectDragVelocity(stepDx, stepDy, (float)scale);
            }
        }
    }

    private void IslandRoot_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isPointerDown || e.Pointer.PointerId != _activePointerId) return;
        _isPointerDown = false;
        IslandRoot?.ReleasePointerCapture(e.Pointer);

        if (!_isDraggingWindow)
        {
            SetExpandedTarget(_springTarget < 0.5f);
        }
        _isDraggingWindow = false;
        e.Handled = true;
    }

    private void OnAnimTick(object? sender, object e)
    {
        if (!_isIslandShown) return;

        long now = Stopwatch.GetTimestamp();
        float dt = Math.Clamp((float)(now - _lastTick) / Stopwatch.Frequency, 0.001f, 0.05f);
        _lastTick = now;

        // 1. Analytical closed-form Atrium spring morphing
        if (!AtriumSpring.AtRest(_springPos, _springVel, _springTarget))
        {
            var spring = _springTarget > 0.5f ? AtriumSpring.Pop : AtriumSpring.Smooth;
            spring.Step(ref _springPos, ref _springVel, _springTarget, dt);
            bool settled = AtriumSpring.AtRest(_springPos, _springVel, _springTarget);
            if (settled)
            {
                _springPos = _springTarget;
                _springVel = 0f;
            }
            ApplyMorphFrame(_springPos, forceWindowPlacement: false, updatePassthrough: settled);
        }

        // 2. Keep live desktop origin synced when visible
        if (_appWindow.IsVisible && IslandCapsule != null && _glassMode == "dxgi_refract")
        {
            var pos = _appWindow.Position;
            IslandCapsule.DesktopScreenOriginOverride = (pos.X, pos.Y);
        }

        // 3. Compact synced-lyric leftward marquee flow (smoothly glides overflowing lines while staying 100% synced!)
        if (_springPos < 0.35f && _compactLyricClipHost != null && _compactTrackText != null && _compactMarqueeTransform != null)
        {
            double viewW = _compactLyricClipHost.ActualWidth;
            double textW = _compactTrackText.ActualWidth;
            double overflow = textW - viewW;
            if (viewW > 20.0 && overflow > 4.0)
            {
                double maxScroll = overflow + 10.0;
                if (_marqueePauseSecs > 0.0)
                {
                    _marqueePauseSecs = Math.Max(0.0, _marqueePauseSecs - dt);
                }
                else if (_marqueeOffsetX < maxScroll)
                {
                    _marqueeOffsetX = Math.Min(maxScroll, _marqueeOffsetX + 46.0 * dt);
                    _compactMarqueeTransform.X = -_marqueeOffsetX;
                }
                else
                {
                    _marqueeEndHoldSecs += dt;
                    if (_marqueeEndHoldSecs >= 1.2)
                    {
                        _marqueeOffsetX = 0.0;
                        _marqueePauseSecs = 0.55;
                        _marqueeEndHoldSecs = 0.0;
                        _compactMarqueeTransform.X = 0.0;
                    }
                }
            }
            else if (_compactMarqueeTransform.X != 0.0)
            {
                _marqueeOffsetX = 0.0;
                _compactMarqueeTransform.X = 0.0;
            }
        }

        // 4. Spinning mini-cover & extended Liquid Glass equalizer wave
        if (_isPlaying)
        {
            _spinAngle = (_spinAngle + 42.0 * dt) % 360.0;
            if (_miniCoverRotate != null) _miniCoverRotate.Angle = _spinAngle;

            _eqPhase += 7.8 * dt;
            for (int i = 0; i < _eqBars.Length; i++)
            {
                if (_eqBars[i] is not { } b1) continue;
                double env = Math.Sin((i + 0.7) / (_eqBars.Length + 0.4) * Math.PI); // Smooth acoustic envelope
                double h1 = 0.5 + 0.5 * Math.Sin(_eqPhase + i * 0.78);
                double h2 = 0.5 + 0.5 * Math.Sin(_eqPhase * 1.65 - i * 1.15);
                double amp = (0.62 * h1 + 0.38 * h2) * (0.48 + 0.52 * env);
                b1.Height = 4.5 + amp * 17.0;
                b1.Opacity = 0.62 + 0.38 * amp;
            }
            for (int i = 0; i < _compactEqBars.Length; i++)
            {
                if (_compactEqBars[i] is not { } b2) continue;
                double env = Math.Sin((i + 0.6) / (_compactEqBars.Length + 0.2) * Math.PI);
                double wave = (0.5 + 0.5 * Math.Sin(_eqPhase + i * 1.05)) * (0.55 + 0.45 * env);
                b2.Height = 3.5 + wave * 11.5;
                b2.Opacity = 0.65 + 0.35 * wave;
            }
        }
        else
        {
            for (int i = 0; i < _eqBars.Length; i++)
            {
                if (_eqBars[i] is { } b1) { b1.Height = 4.5; b1.Opacity = 0.48; }
            }
            for (int i = 0; i < _compactEqBars.Length; i++)
            {
                if (_compactEqBars[i] is { } b2) { b2.Height = 3.5; b2.Opacity = 0.48; }
            }
        }
    }

    private void ApplyLiquidGlassWaveBrushes()
    {
        Color[] crystalTints =
        {
            Color.FromArgb(148, 186, 230, 255),
            Color.FromArgb(156, 212, 198, 255),
            Color.FromArgb(164, 245, 208, 254),
            Color.FromArgb(158, 165, 243, 252),
            Color.FromArgb(166, 224, 231, 255),
            Color.FromArgb(156, 196, 241, 255),
            Color.FromArgb(164, 233, 213, 255),
            Color.FromArgb(154, 186, 230, 255),
            Color.FromArgb(160, 251, 207, 232),
            Color.FromArgb(148, 165, 243, 252),
        };

        LinearGradientBrush MakeGlassBarBrush(Color tint)
        {
            var lg = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(0, 1),
            };
            lg.GradientStops.Add(new GradientStop { Color = Color.FromArgb(238, 255, 255, 255), Offset = 0.0 });
            lg.GradientStops.Add(new GradientStop { Color = tint, Offset = 0.48 });
            lg.GradientStops.Add(new GradientStop { Color = Color.FromArgb(120, 255, 255, 255), Offset = 1.0 });
            return lg;
        }

        for (int i = 0; i < _eqBars.Length; i++)
        {
            if (_eqBars[i] is { } b) b.Background = MakeGlassBarBrush(crystalTints[i % crystalTints.Length]);
        }
        for (int i = 0; i < _compactEqBars.Length; i++)
        {
            if (_compactEqBars[i] is { } b) b.Background = MakeGlassBarBrush(crystalTints[i % crystalTints.Length]);
        }
    }

    private void OpenContextMenuAt(Windows.Foundation.Point ptRoot)
    {
        if (_contextMenuOverlay == null || _contextMenuCard == null) return;
        bool expanded = _springTarget > 0.5f;
        if (_ctxTxtToggleExpand != null) _ctxTxtToggleExpand.Text = expanded ? "折叠灵动岛" : "展开灵动岛";
        if (_ctxIconToggleExpand != null) _ctxIconToggleExpand.Glyph = expanded ? "\uE70E" : "\uE70D";

        double menuW = 168.0;
        double menuH = 112.0;
        double availW = Math.Max(menuW, (IslandRoot?.ActualWidth ?? FIXED_WIN_DIP_W) - INSET_DIP * 2.0);
        double availH = Math.Max(menuH, (IslandRoot?.ActualHeight ?? FIXED_WIN_DIP_H) - INSET_DIP * 2.0);

        double left = Math.Clamp(ptRoot.X - INSET_DIP, 6.0, Math.Max(6.0, availW - menuW - 6.0));
        double top = expanded
            ? Math.Clamp(ptRoot.Y - INSET_DIP, 6.0, Math.Max(6.0, availH - menuH - 6.0))
            : Math.Min(COMPACT_H + 6.0, Math.Max(6.0, availH - menuH - 4.0));

        _contextMenuCard.Margin = new Thickness(left, top, 0, 0);
        _contextMenuOverlay.Visibility = Visibility.Visible;
        _contextMenuOpen = true;
        if (_glassMode == "dxgi_refract")
        {
            UpdateDesktopPassthroughRegions(CANVAS_W, CANVAS_H);
        }
    }

    private void CloseContextMenu()
    {
        if (!_contextMenuOpen) return;
        _contextMenuOpen = false;
        if (_contextMenuOverlay != null) _contextMenuOverlay.Visibility = Visibility.Collapsed;
        if (_glassMode == "dxgi_refract")
        {
            double curW = _springTarget > 0.5f ? EXP_W : COMPACT_W;
            double curH = _springTarget > 0.5f ? EXP_H : COMPACT_H;
            UpdateDesktopPassthroughRegions(curW, curH);
        }
    }

    private static bool IsInsideElement(DependencyObject src, DependencyObject target)
    {
        DependencyObject? cur = src;
        while (cur != null)
        {
            if (ReferenceEquals(cur, target)) return true;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

    public void SetGlassMode(string mode)
    {
        string targetMode = string.Equals(mode, "acrylic", StringComparison.OrdinalIgnoreCase) ? "acrylic" : "dxgi_refract";
        bool modeChanged = !string.Equals(_appliedBackdropMode, targetMode, StringComparison.Ordinal);
        _glassMode = targetMode;

        if (_glassMode == "acrylic")
        {
            _ = NativeCore.spinora_glass_set_capture_exclusion(_hwnd, 0);
            ClearDesktopPassthroughRegions();
            if (_islandBackdropGrid != null)
            {
                _islandBackdropGrid.Visibility = Visibility.Visible;
                _islandBackdropGrid.Opacity = 0.28;
            }
            if (IslandRoot != null) IslandRoot.Padding = new Thickness(0);
            if (_capsuleContentBox != null) _capsuleContentBox.Margin = new Thickness(0);
            if (IslandCapsule != null)
            {
                IslandCapsule.Visibility = Visibility.Visible;
                IslandCapsule.BackdropKindOverride = 0;
                IslandCapsule.InsetDipOverride = 0.0;
                IslandCapsule.TintOpacity = 0.08;
                IslandCapsule.SetCustomPixelShape(null);
            }
            if (modeChanged)
            {
                try
                {
                    _acrylicBackdrop ??= new DesktopAcrylicBackdrop();
                    SystemBackdrop = _acrylicBackdrop;
                    _appliedBackdropMode = _glassMode;
                }
                catch { }
            }
        }
        else
        {
            // Atrium WCA_EXCLUDED_FROM_DDA = 24: invisible to Desktop Duplication, STILL VISIBLE to screenshots & OBS!
            _ = NativeCore.spinora_glass_set_capture_exclusion(_hwnd, 1);
            _ = SetWindowRgn(_hwnd, IntPtr.Zero, true);
            if (_islandBackdropGrid != null) _islandBackdropGrid.Visibility = Visibility.Collapsed;
            if (IslandRoot != null) IslandRoot.Padding = new Thickness(INSET_DIP);
            if (IslandCapsule != null)
            {
                IslandCapsule.Visibility = Visibility.Visible;
                IslandCapsule.BackdropKindOverride = 2;
                IslandCapsule.InsetDipOverride = INSET_DIP;
                IslandCapsule.TintOpacity = 0.08;
            }
            if (modeChanged)
            {
                try
                {
                    SystemBackdrop = _transparentBackdrop;
                    TransparentWindowBackdrop.EnableDwmTransparency(_hwnd);
                    _appliedBackdropMode = _glassMode;
                }
                catch { }
            }
        }

        ApplyMorphFrame(_springPos, forceWindowPlacement: modeChanged, updatePassthrough: true);
    }

    private void ApplyMorphFrame(float p, bool forceWindowPlacement = false, bool updatePassthrough = false)
    {
        double clamped = Math.Clamp(p, 0.0, 1.035); // subtle Pop overshoot within fixed 436x156 canvas!
        double blend = Math.Clamp(p, 0.0, 1.0);
        double curDipW = COMPACT_W + (EXP_W - COMPACT_W) * clamped;
        double curDipH = COMPACT_H + (EXP_H - COMPACT_H) * clamped;
        double curDipR = COMPACT_R + (EXP_R - COMPACT_R) * blend;

        double scale = Math.Max(1.0, GetDpiForWindow(_hwnd) / 96.0);

        if (_glassMode == "acrylic")
        {
            int physW = (int)Math.Round(curDipW * scale);
            int physH = (int)Math.Round(curDipH * scale);
            int physX = _centerPhysicalX - physW / 2;
            int physY = _capsuleTopPhysicalY;

            if (forceWindowPlacement || _appliedWinBounds != (physX, physY, physW, physH))
            {
                SetWindowPos(_hwnd, HWND_TOPMOST, physX, physY, physW, physH, SWP_NOACTIVATE);
                _appliedWinBounds = (physX, physY, physW, physH);
            }

            int physR = (int)Math.Round(curDipR * scale);
            IntPtr rgn = CreateRoundRectRgn(0, 0, physW + 1, physH + 1, physR * 2, physR * 2);
            if (rgn != IntPtr.Zero) _ = SetWindowRgn(_hwnd, rgn, true);

            if (_capsuleContentBox != null)
            {
                _capsuleContentBox.Width = curDipW;
                _capsuleContentBox.Height = curDipH;
                _capsuleContentBox.Margin = new Thickness(0);
            }
            if (_islandBackdropGrid != null)
            {
                _islandBackdropGrid.CornerRadius = new CornerRadius(Math.Max(1.0, curDipR));
                AtriumContinuousCorners.SetRadius(_islandBackdropGrid, Math.Max(1.0, curDipR));
            }
            IslandCapsule?.UpdateCustomShapeAndRadius(null, curDipR, 22.0 + 8.0 * blend);
        }
        else
        {
            // FIXED constant window & SurfaceImageSource size (464x184 DIP): ZERO per-frame resize / atlas reallocation!
            int winPhysW = (int)Math.Round(FIXED_WIN_DIP_W * scale);
            int winPhysH = (int)Math.Round(FIXED_WIN_DIP_H * scale);
            int winPhysX = _centerPhysicalX - winPhysW / 2;
            int winPhysY = _capsuleTopPhysicalY - (int)Math.Round((INSET_DIP + TOP_PAD_DIP) * scale);

            if (forceWindowPlacement || _appliedWinBounds != (winPhysX, winPhysY, winPhysW, winPhysH))
            {
                SetWindowPos(_hwnd, HWND_TOPMOST, winPhysX, winPhysY, winPhysW, winPhysH, SWP_NOACTIVATE);
                _appliedWinBounds = (winPhysX, winPhysY, winPhysW, winPhysH);
            }

            double capLeftDip = (CANVAS_W - curDipW) * 0.5;
            double capTopDip = TOP_PAD_DIP;
            if (_capsuleContentBox != null)
            {
                _capsuleContentBox.Width = curDipW;
                _capsuleContentBox.Height = curDipH;
                _capsuleContentBox.Margin = new Thickness(0, capTopDip, 0, 0);
            }

            if (IslandCapsule != null)
            {
                IslandCapsule.DesktopScreenOriginOverride = (winPhysX, winPhysY);
                float shapeL = (float)((INSET_DIP + capLeftDip) * scale);
                float shapeT = (float)((INSET_DIP + capTopDip) * scale);
                float shapeR = (float)((INSET_DIP + capLeftDip + curDipW) * scale);
                float shapeB = (float)((INSET_DIP + capTopDip + curDipH) * scale);
                IslandCapsule.UpdateCustomShapeAndRadius((shapeL, shapeT, shapeR, shapeB), curDipR, 22.0 + 8.0 * blend);
            }

            if (updatePassthrough)
            {
                double targetW = _springTarget > 0.5f ? EXP_W : COMPACT_W;
                double targetH = _springTarget > 0.5f ? EXP_H : COMPACT_H;
                UpdateDesktopPassthroughRegions(targetW, targetH);
            }
        }

        if (_compactRow != null)
        {
            double compactOpacity = Math.Clamp(1.0 - blend / 0.35, 0.0, 1.0);
            _compactRow.Opacity = compactOpacity;
            _compactRow.Visibility = compactOpacity > 0.02 ? Visibility.Visible : Visibility.Collapsed;
        }
        if (_expandedView != null)
        {
            double expOpacity = Math.Clamp((blend - 0.18) / 0.72, 0.0, 1.0);
            _expandedView.Opacity = expOpacity;
            _expandedView.Visibility = expOpacity > 0.02 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void UpdateDesktopPassthroughRegions(double activeDipW, double activeDipH)
    {
        try
        {
            var nonClient = InputNonClientPointerSource.GetForWindowId(_windowId);
            if (nonClient == null) return;

            double scale = Math.Max(1.0, GetDpiForWindow(_hwnd) / 96.0);
            int winW = Math.Max(1, (int)Math.Round(FIXED_WIN_DIP_W * scale));
            int winH = Math.Max(1, (int)Math.Round(FIXED_WIN_DIP_H * scale));
            double capLeftDip = (CANVAS_W - activeDipW) * 0.5;
            int hitL = Math.Clamp((int)Math.Floor((INSET_DIP + capLeftDip) * scale), 0, winW);
            int hitT = Math.Clamp((int)Math.Floor((INSET_DIP + TOP_PAD_DIP) * scale), 0, winH);
            int hitR = Math.Clamp((int)Math.Ceiling((INSET_DIP + capLeftDip + activeDipW) * scale), hitL, winW);
            int hitB = Math.Clamp((int)Math.Ceiling((INSET_DIP + TOP_PAD_DIP + activeDipH) * scale), hitT, winH);

            var rects = new List<RectInt32>(4);
            if (hitT > 0) rects.Add(new RectInt32(0, 0, winW, hitT));
            if (hitB < winH) rects.Add(new RectInt32(0, hitB, winW, winH - hitB));
            if (hitL > 0 && hitB > hitT) rects.Add(new RectInt32(0, hitT, hitL, hitB - hitT));
            if (hitR < winW && hitB > hitT) rects.Add(new RectInt32(hitR, hitT, winW - hitR, hitB - hitT));

            nonClient.SetRegionRects(NonClientRegionKind.Passthrough, rects.ToArray());
        }
        catch { }
    }

    private void ClearDesktopPassthroughRegions()
    {
        try
        {
            InputNonClientPointerSource.GetForWindowId(_windowId)?.ClearRegionRects(NonClientRegionKind.Passthrough);
        }
        catch { }
    }

    private static bool IsInsideButton(DependencyObject obj)
    {
        var cur = obj;
        while (cur != null)
        {
            if (cur is Button) return true;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

    public void ShowIsland()
    {
        _isIslandShown = true;
        SetGlassMode(_glassMode);
        ApplyMorphFrame(_springPos, forceWindowPlacement: true, updatePassthrough: true);

        if (IslandCapsule != null)
        {
            IslandCapsule.IsHostVisible = true;
        }

        // Show without stealing focus from MainWindow so rapid toggling never triggers activation races
        _appWindow.Show(false);
        TransparentWindowBackdrop.EnableDwmTransparency(_hwnd);

        _lastTick = Stopwatch.GetTimestamp();
        if (!_animTimer.IsEnabled)
        {
            _animTimer.Start();
        }

        if (IslandCapsule != null)
        {
            IslandCapsule.NotifyContentChanged();
            AtriumMotion.AnimatePopOpen(IslandCapsule, 0.5f, 0.0f);
        }
    }

    public void HideIsland()
    {
        _isIslandShown = false;
        _isPointerDown = false;
        _isDraggingWindow = false;
        if (_animTimer.IsEnabled)
        {
            _animTimer.Stop();
        }
        if (IslandCapsule != null)
        {
            IslandCapsule.IsHostVisible = false;
        }
        _appWindow.Hide();
    }

    public async Task CaptureIslandPngAsync(string filePath)
    {
        if (IslandRoot == null) return;
        var rtb = new RenderTargetBitmap();
        await rtb.RenderAsync(IslandRoot);
        IBuffer pixels = await rtb.GetPixelsAsync();
        byte[] bytes = pixels.ToArray();
        using var fs = File.Create(filePath);
        using var ras = fs.AsRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, ras);
        encoder.SetPixelData(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied,
            (uint)rtb.PixelWidth,
            (uint)rtb.PixelHeight,
            96.0,
            96.0,
            bytes);
        await encoder.FlushAsync();
    }

    public void UpdatePalette(AlbumColorPalette pal)
    {
        if (pal.IsLightCover)
        {
            Color lightStop = pal.IsUniformEdgeCover ? pal.EdgeBackgroundColor : pal.GlassTint;
            Color c1 = Color.FromArgb(225, lightStop.R, lightStop.G, lightStop.B);
            Color c2 = Color.FromArgb(215, pal.GlassTint.R, pal.GlassTint.G, pal.GlassTint.B);
            if (_islandStop1 != null) _islandStop1.Color = c1;
            if (_islandStop2 != null) _islandStop2.Color = c2;
            if (_islandStop3 != null) _islandStop3.Color = c1;
            if (_islandOrbStop1 != null) _islandOrbStop1.Color = Color.FromArgb(45, pal.Primary.R, pal.Primary.G, pal.Primary.B);
            if (_islandOrbStop2 != null) _islandOrbStop2.Color = Color.FromArgb(45, pal.Accent.R, pal.Accent.G, pal.Accent.B);
        }
        else
        {
            if (_islandStop1 != null) _islandStop1.Color = pal.AmbientTopLeft;
            if (_islandStop2 != null) _islandStop2.Color = pal.AmbientCenter;
            if (_islandStop3 != null) _islandStop3.Color = pal.AmbientBottomRight;
            if (_islandOrbStop1 != null) _islandOrbStop1.Color = Color.FromArgb(153, pal.Primary.R, pal.Primary.G, pal.Primary.B);
            if (_islandOrbStop2 != null) _islandOrbStop2.Color = Color.FromArgb(153, pal.Accent.R, pal.Accent.G, pal.Accent.B);
        }
        IslandCapsule?.UpdateTint(pal.GlassTint);
    }

    public void UpdateTrack(
        string title,
        string artist,
        bool isPlaying = false,
        long posMs = 0,
        long durMs = 0,
        ImageSource? thumb = null,
        string activeLyric = "")
    {
        _isPlaying = isPlaying;
        string safeTitle = string.IsNullOrWhiteSpace(title) ? "Spinora Native" : title;
        string safeArtist = string.IsNullOrWhiteSpace(artist) ? "准备就绪" : artist;

        if (IslandTitle != null) IslandTitle.Text = safeTitle;
        if (IslandArtist != null) IslandArtist.Text = safeArtist;

        // Compact pill prioritizes live synced lyric line; falls back to "Title · Artist" when no lyric
        string compactDisplay = !string.IsNullOrWhiteSpace(activeLyric)
            ? activeLyric.Trim()
            : $"{safeTitle} · {safeArtist}";
        if (_compactTrackText != null && !string.Equals(compactDisplay, _lastCompactText, StringComparison.Ordinal))
        {
            _lastCompactText = compactDisplay;
            _compactTrackText.Text = compactDisplay;
            _marqueeOffsetX = 0.0;
            _marqueePauseSecs = 0.45;
            _marqueeEndHoldSecs = 0.0;
            if (_compactMarqueeTransform != null) _compactMarqueeTransform.X = 0.0;
        }
        if (_islandLyricText != null)
        {
            _islandLyricText.Text = !string.IsNullOrWhiteSpace(activeLyric) ? activeLyric.Trim() : $"{safeTitle} · {safeArtist}";
        }

        if (thumb != null)
        {
            if (IslandThumb != null) IslandThumb.Source = thumb;
            if (_compactMiniBrush != null) _compactMiniBrush.ImageSource = thumb;
        }
        if (IslandProgress != null && durMs > 0)
        {
            IslandProgress.Maximum = durMs;
            IslandProgress.Value = Math.Clamp(posMs, 0, durMs);
        }
        if (Content is FrameworkElement root && root.FindName(nameof(BtnIslandPlay)) is Button bPlay)
        {
            bPlay.Content = isPlaying ? "\uE769" : "\uE768";
        }
    }
}
