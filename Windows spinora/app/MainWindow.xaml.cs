using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Ellipse = Microsoft.UI.Xaml.Shapes.Ellipse;
using Path = Microsoft.UI.Xaml.Shapes.Path;
using IoPath = System.IO.Path;
using Windows.Storage.Pickers;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI;
using WinRT.Interop;

namespace SpinoraNative;

public sealed partial class MainWindow : Window
{
    private const uint StageTexWidth = 1024;
    private const uint StageTexHeight = 1024;

    private bool _dx12Initialized;
    private bool _isDragging;
    private bool _isPollingSmtc;
    private uint _currentCarrierMode;
    private Point _lastPtr;
    private long _lastTick;
    private float _stageAccumDt;
    private long _lastHudActivityTick;
    private bool _hudHidden;
    private long _lastTopRightActivityTick;
    private double _topRightHideDelaySecs = 4.0;
    private bool _topRightHidden;
    private bool _pointerInTopRightZone;
    private bool _isAmbientLockMode;
    private bool _wasFullScreenBeforeAmbient;
    private long _ambientEnteredTick;
    private Point? _ambientInitPtr;
    private readonly CancellationTokenSource _ambientPipeCts = new();
    private long _durationMs = 224_000;
    private long _positionMs;
    private long _syncBasePosMs;
    private long _syncBaseTick;
    private long _lastTimelineUpdatedTicks;
    private long _trackChangedTick;
    private long _controlGraceUntilTick;
    private bool _optimisticPlaying;
    private bool _isSendingControl;
    private bool _isPlaying;
    private bool _isPinned;
    private bool _convertToSimplified = true;
    private string _preferredApp = "";
    private string _currentAppName = "待机";
    private string _currentTrackTitle = "Harder, Better, Faster, Stronger";
    private string _currentTrackArtist = "Daft Punk";
    private string _currentTrackAlbum = "Discovery";
    private string _lastAppliedThumbHash = "";
    private string _lastSentIslandLyric = "";
    private AppWindow? _appWindow;
    private DispatcherTimer? _smtcTimer;
    private WriteableBitmap? _stageBitmap;
    private readonly byte[] _stageBgraBuffer = new byte[StageTexWidth * StageTexHeight * 4];

    // 1:1 Topbar & Stage Elements
    private GradientStop? _ambientStop1;
    private GradientStop? _ambientStop2;
    private GradientStop? _ambientStop3;
    private GradientStop? _dynBridgeStop0;
    private GradientStop? _dynBridgeStop1;
    private GradientStop? _dynBridgeStop2;
    private GradientStop? _bokehOrbStop1;
    private GradientStop? _bokehOrbStop2;
    private Image? _ambientCoverBackdrop;
    private Grid? _dynamicCoverHeroGrid;
    private Grid? _dynamicCoverSquareHost;
    private Image? _dynamicCoverUnifiedImage;
    private Image? _dynamicCoverUnifiedFadeImage;
    private Image? _dynamicCoverHeroImage;
    private Grid? _dynamicCoverVideoHost;
    private Image? _dynamicCoverVideoImage;
    private Image? _dynamicCoverVideoSeamOverlay;
    private Grid? _mvTheaterLayer;
    private Grid? _mvVideoViewportHost;
    private Image? _mvVideoFrameImage;
    private WebView2? _mvWebView;
    private Border? _mvStatusOverlay;
    private TextBlock? _mvStatusText;
    private Button? _btnMvSwitchSource;
    private Button? _btnMvAudioMode;
    private TextBlock? _txtMvOffset;
    private Button? _btnMvLayoutToggle;
    private Grid? _coverContextMenuOverlay;
    private LiquidGlassControl? _coverContextMenuCard;
    private TextBlock? _txtCoverCtxHeader;

    private sealed class MvCandidateItem
    {
        public string Source { get; init; } = "";
        public string SourceLabel { get; init; } = "";
        public string Title { get; init; } = "";
        public string Artist { get; init; } = "";
        public string StreamUrl { get; init; } = "";
        public string EmbedUrl { get; init; } = "";
        public string StreamType { get; init; } = "";
        public uint DurationSec { get; init; }
    }

    private Windows.Media.Playback.MediaPlayer? _mvNativePlayer;
    private Windows.Media.Core.MediaSource? _mvMediaSource;
    private CanvasRenderTarget? _mvFrameRt;
    private CanvasRenderTarget? _mvGlassRt;
    private CanvasImageSource? _mvImageSource;
    private int _mvFramePending;
    private int _mvHasUnreadFrame;
    private long _lastMvGlassUploadTick;
    private CancellationTokenSource? _mvCts;
    private string _mvLoadedTrackKey = "";
    private List<MvCandidateItem> _mvCandidates = new();
    private int _mvActiveIndex;
    private bool _mvOriginalAudioMode;
    private bool _mvSplitLyricsMode;
    private double _mvOffsetSec;
    private bool _mvWebViewInitialized;
    private Windows.Media.Playback.MediaPlayer? _motionVideoPlayer;
    private Windows.Media.Core.MediaSource? _motionVideoSource;
    private Windows.Media.Streaming.Adaptive.AdaptiveMediaSource? _motionAdaptiveSource;
    private DispatcherTimer? _motionVideoWatchdogTimer;
    private CanvasRenderTarget? _motionVideoFrameRt;
    private CanvasRenderTarget? _motionVideoGlassRt;
    private CanvasImageSource? _motionVideoImageSource;
    private int _motionVideoFramePending;
    private int _motionVideoHasUnreadFrame;
    private long _lastMotionVideoFrameTick;
    private bool _motionVideoRevealed;
    private int _motionVideoBlackSkipCount;
    private long _motionVideoRevealStartTick;
    private long _lastMotionVideoGlassUploadTick;
    private CancellationTokenSource? _motionVideoCts;
    private string _motionVideoTrackKey = "";
    private string _motionVideoAspect = "1:1";
    private string _motionVideoStreamUrl = "";
    private bool _motionVideoIsHls;
    private bool _motionVideoActive;
    private byte[]? _latestSmtcFp16;
    private Image? _rightMirrorGlowImage;
    private double _lastUnifiedAspect;
    private bool _isRefreshingUnifiedCover;
    private readonly PerceptualBackdropEngine.TemporalSmoother _videoBackdropSmoother = new();
    private Border? _dynamicCoverBridgeOverlay;
    private UIElement? _windowControlsPanel;
    private PlaylistsGalleryOverlay? _playlistsGallery;
    private bool _dialogOpen;
    private Grid? _leftStageGrid;
    private Image? _dx12StageImage;
    private UIElement? _carrierFullPill;
    private UIElement? _carrierCompactPill;
    private TextBlock? _carrierCompactLabel;
    private Button? _btnRefreshSync;
    private Button? _btnToggleIsland;
    private Button? _btnPinWindow;
    private StackPanel? _menuRightUtilitiesSection;
    private Ellipse? _statusDot;
    private TextBlock? _statusBadgeText;
    private TextBlock? _brandText;
    private Image? _brandIconImage;
    private UIElement? _featureButtonsPill;
    private UIElement? _moreFeaturesPill;
    private UIElement? _lyricsShareFloatBtn;
    private readonly List<(string Id, Button Btn)> _thumbPresetButtons = new();
    private TextBlock? _customThumbPathLabel;
    private Button? _btnArtistLink;
    private TextBlock? _trackAlbumText;
    private Grid? _rightStageGrid;
    private FrameworkElement? _activeModalBody;
    private AlbumColorPalette _currentPalette = ColorExtractor.DefaultPalette;
    private Grid? _bootSplashOverlay;
    private RotateTransform? _bootCdRotate;
    private double _bootCdAngle;

    // In-App Liquid Glass Dynamic Island (100% inside RootGrid visual tree -> zero Win32 white border / black corners / backdrop misalignment)
    private LiquidGlassControl? _inAppIslandCapsule;
    private TranslateTransform? _inAppIslandTranslate;
    private Grid? _islandCompactRow;
    private Grid? _islandExpandedView;
    private TextBlock? _islandCompactTrackText;
    private TextBlock? _islandExpandedTitle;
    private TextBlock? _islandExpandedArtist;
    private TextBlock? _islandExpandedLyricText;
    private Image? _islandExpandedThumb;
    private ProgressBar? _islandExpandedProgress;
    private RotateTransform? _islandMiniCoverRotate;
    private ImageBrush? _islandCompactMiniBrush;
    private Button? _btnInAppIslandPlay;
    private Border?[] _islandEqBars = Array.Empty<Border?>();
    private Border?[] _islandCompactEqBars = Array.Empty<Border?>();

    private double _islandSpringPos;   // 0.0 = Compact (308x40), 1.0 = Expanded (420x146)
    private double _islandSpringVel;
    private double _islandSpringTarget;
    private double _islandSpinAngle;
    private double _islandEqPhase;
    private bool _islandPointerDown;
    private bool _islandDragging;
    private uint _islandPointerId;
    private Point _islandDownPt;
    private double _islandStartOffsetX;
    private double _islandStartOffsetY;

    private bool _winDragPointerDown;
    private bool _winDragging;
    private uint _winDragPointerId;
    private WIN_POINT _winDownCursorPt;
    private Windows.Graphics.PointInt32 _winDownPos;

    [StructLayout(LayoutKind.Sequential)]
    private struct WIN_POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out WIN_POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private const int SW_MINIMIZE = 6;

    public MainWindow()
    {
        InitializeComponent();
        Title = "Spinora Native";

        var hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
        _appWindow = AppWindow.GetFromWindowId(windowId);

        SystemBackdrop = new MicaBackdrop { Kind = MicaKind.BaseAlt };
        if (_appWindow?.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(true, false);
        }

        BindNamedElements();
        if (RootGrid != null)
        {
            RootGrid.PointerPressed += (_, e) =>
            {
                var ptObj = e.GetCurrentPoint(RootGrid);
                if (!ptObj.Properties.IsLeftButtonPressed || _appWindow == null) return;
                var pt = ptObj.Position;
                if (pt.Y >= 6 && pt.Y <= 52 && !(e.OriginalSource is DependencyObject src && IsInsideInteractiveControl(src)))
                {
                    GetCursorPos(out _winDownCursorPt);
                    _winDownPos = _appWindow.Position;
                    _winDragPointerDown = true;
                    _winDragging = false;
                    _winDragPointerId = e.Pointer.PointerId;
                    RootGrid.CapturePointer(e.Pointer);
                }
            };
            RootGrid.PointerMoved += (_, e) =>
            {
                if (!_winDragPointerDown || e.Pointer.PointerId != _winDragPointerId || _appWindow == null) return;
                if (!e.GetCurrentPoint(RootGrid).Properties.IsLeftButtonPressed)
                {
                    _winDragPointerDown = false;
                    _winDragging = false;
                    RootGrid.ReleasePointerCapture(e.Pointer);
                    return;
                }
                GetCursorPos(out var curPt);
                int dx = curPt.X - _winDownCursorPt.X;
                int dy = curPt.Y - _winDownCursorPt.Y;
                if (!_winDragging && (Math.Abs(dx) > 4 || Math.Abs(dy) > 4))
                {
                    _winDragging = true;
                }
                if (_winDragging)
                {
                    _appWindow.Move(new Windows.Graphics.PointInt32(_winDownPos.X + dx, _winDownPos.Y + dy));
                }
            };
            void EndWinDrag(object _, PointerRoutedEventArgs e)
            {
                if (!_winDragPointerDown || e.Pointer.PointerId != _winDragPointerId) return;
                _winDragPointerDown = false;
                _winDragging = false;
                RootGrid.ReleasePointerCapture(e.Pointer);
            }
            RootGrid.PointerReleased += EndWinDrag;
            RootGrid.PointerCanceled += EndWinDrag;
        }

        _lastTick = Stopwatch.GetTimestamp();
        _lastHudActivityTick = _lastTick;
        CompositionTarget.Rendering += OnCompositionRendering;
        LoadSavedLyricStyle();
        AmbientScreensaverManager.StartPipeServer(_ambientPipeCts.Token, enter =>
        {
            DispatcherQueue?.TryEnqueue(() =>
            {
                if (enter) EnterAmbientLockMode();
                else ExitAmbientLockMode();
            });
        });
        if (Environment.GetCommandLineArgs().Any(a => string.Equals(a, "--ambient", StringComparison.OrdinalIgnoreCase)))
        {
            DispatcherQueue?.TryEnqueue(EnterAmbientLockMode);
        }

        if (LyricsView != null)
        {
            LyricsView.SeekRequested += ms =>
            {
                string? pref = string.IsNullOrEmpty(_preferredApp) ? null : _preferredApp;
                _ = Task.Run(() => NativeCore.ConsumeUtf8(NativeCore.spinora_l1_smtc_query_json($"seek:{ms}", pref)));
                _positionMs = ms;
                _syncBasePosMs = ms;
                _syncBaseTick = Stopwatch.GetTimestamp();
                UpdateProgressUi();
            };
            LyricsView.ManualScrollStateChanged += paused =>
            {
                if (Content is FrameworkElement r && r.FindName("ResumeLyricsFloatBtn") is UIElement resumeBtn)
                {
                    resumeBtn.Visibility = paused ? Visibility.Visible : Visibility.Collapsed;
                }
            };
        }

        // 550ms lightweight SMTC polling (60fps local clock handles smooth progress/lyrics interpolation
        // without flooding Spotify's cross-process SMTC IPC channel)
        _smtcTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
        _smtcTimer.Tick += (_, _) => OnSmtcTick();
        _smtcTimer.Start();
        _ = PollSmtcAsync();
    }

    public const uint InitialStageTexWidth = StageTexWidth;
    public const uint InitialStageTexHeight = StageTexHeight;

    public void AlignBoundsWithSplash(Windows.Graphics.RectInt32 bounds)
    {
        _appWindow?.MoveAndResize(bounds);
    }

    public void CenterDefaultStartupBounds()
    {
        if (_appWindow == null) return;
        try
        {
            var area = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            int w = Math.Min((int)(area.Width * 0.86), Math.Max(1180, (int)(area.Width * 0.80)));
            int h = Math.Min((int)(area.Height * 0.86), Math.Max(720, (int)(area.Height * 0.78)));
            _appWindow.MoveAndResize(new Windows.Graphics.RectInt32(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h));
        }
        catch { }
    }

    public async Task FadeOutBootSplashAsync(double initialAngle)
    {
        _bootCdAngle = initialAngle;
        if (_bootCdRotate != null) _bootCdRotate.Angle = _bootCdAngle;
        if (_bootSplashOverlay != null)
        {
            SpringHelper.AnimateOpacity(_bootSplashOverlay, 0.0f, 160);
            await Task.Delay(170);
            _bootSplashOverlay.Visibility = Visibility.Collapsed;
        }
        _lastHudActivityTick = Stopwatch.GetTimestamp();
        if (_hudHidden) SetHudVisible(true);
        _lastTopRightActivityTick = _lastHudActivityTick;
        _topRightHideDelaySecs = 4.0;
        if (_topRightHidden) SetTopRightVisible(true);
    }

    public async Task InitializeAsync(Task? prewarmGlassTask = null, Task<int>? prewarmStageTask = null)
    {
        var gTask = prewarmGlassTask ?? Task.Run(() => NativeCore.spinora_glass_init());
        var sTask = prewarmStageTask ?? Task.Run(() =>
        {
            NativeCore.spinora_l2_init_dx12();
            return NativeCore.spinora_l3_init_scene(StageTexWidth, StageTexHeight);
        });

        await gTask;
        int sceneRc = await sTask;
        InitDx12OffscreenStageAfterCore(sceneRc);
        _ = CheckForUpdatesSilentlyAsync();
        _ = PollSmtcAsync();
    }

    private void InitDx12OffscreenStageAfterCore(int sceneRc)
    {
        try
        {
            if (sceneRc == 0)
            {
                _stageBitmap = new WriteableBitmap((int)StageTexWidth, (int)StageTexHeight);
                if (_dx12StageImage != null)
                {
                    _dx12StageImage.Source = _stageBitmap;
                }
                NativeCore.spinora_l2_set_power_state(false, false, 2);
                _dx12Initialized = true;
                if (RootGrid != null && RootGrid.ActualWidth > 0 && RootGrid.ActualHeight > 0)
                {
                    UpdateResponsiveLayout(RootGrid.ActualWidth, RootGrid.ActualHeight);
                }
                RenderStageFrame(0.016f);
            }
        }
        catch (Exception ex)
        {
            NativeCore.spinora_l0_log("ERROR", "UI::MainWindow", $"InitDx12OffscreenStageAfterCore failed: {ex}");
        }
    }

    private void BindNamedElements()
    {
        if (Content is not FrameworkElement root) return;
        RootGrid ??= root.FindName(nameof(RootGrid)) as Grid ?? root as Grid;
        LyricsView ??= root.FindName(nameof(LyricsView)) as LyricsViewControl;
        TitleBarGrid ??= root.FindName(nameof(TitleBarGrid)) as Grid;
        CarrierButtonsPanel ??= root.FindName(nameof(CarrierButtonsPanel)) as StackPanel;
        PlayerCard ??= root.FindName(nameof(PlayerCard)) as LiquidGlassControl;
        TrackThumbImage ??= root.FindName(nameof(TrackThumbImage)) as Image;
        TrackTitleText ??= root.FindName(nameof(TrackTitleText)) as TextBlock;
        ProgressSlider ??= root.FindName(nameof(ProgressSlider)) as Slider;
        ElapsedText ??= root.FindName(nameof(ElapsedText)) as TextBlock;
        DurationText ??= root.FindName(nameof(DurationText)) as TextBlock;
        PlayPauseBtn ??= root.FindName(nameof(PlayPauseBtn)) as Button;

        _ambientStop1 = root.FindName("AmbientStop1") as GradientStop;
        _ambientStop2 = root.FindName("AmbientStop2") as GradientStop;
        _ambientStop3 = root.FindName("AmbientStop3") as GradientStop;
        _dynBridgeStop0 = root.FindName("DynBridgeStop0") as GradientStop;
        _dynBridgeStop1 = root.FindName("DynBridgeStop1") as GradientStop;
        _dynBridgeStop2 = root.FindName("DynBridgeStop2") as GradientStop;
        _bokehOrbStop1 = root.FindName("BokehOrbStop1") as GradientStop;
        _bokehOrbStop2 = root.FindName("BokehOrbStop2") as GradientStop;
        _ambientCoverBackdrop = root.FindName("AmbientCoverBackdrop") as Image;
        _dynamicCoverHeroGrid = root.FindName("DynamicCoverHeroGrid") as Grid;
        _dynamicCoverSquareHost = root.FindName("DynamicCoverSquareHost") as Grid;
        _dynamicCoverUnifiedImage = root.FindName("DynamicCoverUnifiedImage") as Image;
        _dynamicCoverUnifiedFadeImage = root.FindName("DynamicCoverUnifiedFadeImage") as Image;
        _dynamicCoverHeroImage = root.FindName("DynamicCoverHeroImage") as Image;
        _dynamicCoverVideoHost = root.FindName("DynamicCoverVideoHost") as Grid;
        _dynamicCoverVideoImage = root.FindName("DynamicCoverVideoImage") as Image;
        _dynamicCoverVideoSeamOverlay = root.FindName("DynamicCoverVideoSeamOverlay") as Image;
        _mvTheaterLayer = root.FindName("MvTheaterLayer") as Grid;
        _mvVideoViewportHost = root.FindName("MvVideoViewportHost") as Grid;
        _mvVideoFrameImage = root.FindName("MvVideoFrameImage") as Image;
        // MvWebView uses x:Load="False" — never eagerly instantiate WebView2 on startup!
        _mvStatusOverlay = root.FindName("MvStatusOverlay") as Border;
        _mvStatusText = root.FindName("MvStatusText") as TextBlock;
        _btnMvSwitchSource = root.FindName("BtnMvSwitchSource") as Button;
        _btnMvAudioMode = root.FindName("BtnMvAudioMode") as Button;
        _txtMvOffset = root.FindName("TxtMvOffset") as TextBlock;
        _btnMvLayoutToggle = root.FindName("BtnMvLayoutToggle") as Button;
        _coverContextMenuOverlay = root.FindName("CoverContextMenuOverlay") as Grid;
        _coverContextMenuCard = root.FindName("CoverContextMenuCard") as LiquidGlassControl;
        _txtCoverCtxHeader = root.FindName("TxtCoverCtxHeader") as TextBlock;
        InitializeMvAndCoverContextUi(root);
        AtriumGlassSettings.MotionCoverSettingsChanged += OnMotionCoverSettingsChanged;
        _rightMirrorGlowImage = root.FindName("RightMirrorGlowImage") as Image;
        _dynamicCoverBridgeOverlay = root.FindName("DynamicCoverBridgeOverlay") as Border;
        _windowControlsPanel = root.FindName("WindowControlsPanel") as UIElement;
        if (_windowControlsPanel != null)
        {
            _windowControlsPanel.Opacity = 1.0;
            _windowControlsPanel.IsHitTestVisible = true;
            _topRightHidden = false;
            _lastTopRightActivityTick = Stopwatch.GetTimestamp();
            _topRightHideDelaySecs = 4.0;
        }
        _playlistsGallery = root.FindName("PlaylistsGallery") as PlaylistsGalleryOverlay;
        if (_playlistsGallery != null)
        {
            _playlistsGallery.BackRequested += () => SetPlaylistsGalleryOpen(false);
            _playlistsGallery.PreferredAppSelected += appKey =>
            {
                _preferredApp = appKey;
                _ = PollSmtcAsync();
            };
        }
        _leftStageGrid = root.FindName("LeftStageGrid") as Grid;
        _dx12StageImage = root.FindName("Dx12StageImage") as Image;
        _carrierFullPill = root.FindName("CarrierFullPill") as UIElement;
        _carrierCompactPill = root.FindName("CarrierCompactPill") as UIElement;
        _carrierCompactLabel = root.FindName("CarrierCompactLabel") as TextBlock;
        _btnRefreshSync = root.FindName("BtnRefreshSync") as Button;
        _btnToggleIsland = root.FindName("BtnToggleIsland") as Button;
        _btnPinWindow = root.FindName("BtnPinWindow") as Button;
        _menuRightUtilitiesSection = root.FindName("MenuRightUtilitiesSection") as StackPanel;
        _statusDot = root.FindName("StatusDot") as Ellipse;
        _statusBadgeText = root.FindName("StatusBadgeText") as TextBlock;
        _brandText = root.FindName("BrandText") as TextBlock;
        _brandIconImage = root.FindName("BrandIconImage") as Image;
        RefreshBrandIconImage();
        AppIconManager.IconChanged += () => DispatcherQueue.TryEnqueue(RefreshBrandIconImage);
        _featureButtonsPill = root.FindName("FeatureButtonsPill") as UIElement;
        _moreFeaturesPill = root.FindName("MoreFeaturesPill") as UIElement;
        _lyricsShareFloatBtn = root.FindName("LyricsShareFloatBtn") as UIElement;
        _btnArtistLink = root.FindName("BtnArtistLink") as Button;
        _trackAlbumText = root.FindName("TrackAlbumText") as TextBlock;
        _rightStageGrid = root.FindName("RightStageGrid") as Grid;
        _bootSplashOverlay = root.FindName("BootSplashOverlay") as Grid;
        _bootCdRotate = root.FindName("BootCdRotate") as RotateTransform;

        // Bind In-App Liquid Glass Dynamic Island elements
        _inAppIslandCapsule = root.FindName("InAppIslandCapsule") as LiquidGlassControl;
        _inAppIslandTranslate = root.FindName("InAppIslandTranslate") as TranslateTransform;
        _islandCompactRow = root.FindName("IslandCompactRow") as Grid;
        _islandExpandedView = root.FindName("IslandExpandedView") as Grid;
        _islandCompactTrackText = root.FindName("IslandCompactTrackText") as TextBlock;
        _islandExpandedTitle = root.FindName("IslandExpandedTitle") as TextBlock;
        _islandExpandedArtist = root.FindName("IslandExpandedArtist") as TextBlock;
        _islandExpandedLyricText = root.FindName("IslandExpandedLyricText") as TextBlock;
        _islandExpandedThumb = root.FindName("IslandExpandedThumb") as Image;
        _islandExpandedProgress = root.FindName("IslandExpandedProgress") as ProgressBar;
        _islandMiniCoverRotate = root.FindName("IslandMiniCoverRotate") as RotateTransform;
        _islandCompactMiniBrush = root.FindName("IslandCompactMiniBrush") as ImageBrush;
        _btnInAppIslandPlay = root.FindName("BtnInAppIslandPlay") as Button;
        _islandEqBars = new[]
        {
            root.FindName("IslandEqBar1") as Border,
            root.FindName("IslandEqBar2") as Border,
            root.FindName("IslandEqBar3") as Border,
            root.FindName("IslandEqBar4") as Border,
        };
        _islandCompactEqBars = new[]
        {
            root.FindName("IslandCompactEq1") as Border,
            root.FindName("IslandCompactEq2") as Border,
            root.FindName("IslandCompactEq3") as Border,
            root.FindName("IslandCompactEq4") as Border,
        };

        if (_inAppIslandCapsule != null)
        {
            _inAppIslandCapsule.PointerPressed += InAppIsland_PointerPressed;
            _inAppIslandCapsule.PointerMoved += InAppIsland_PointerMoved;
            _inAppIslandCapsule.PointerReleased += InAppIsland_PointerReleased;
            _inAppIslandCapsule.PointerCanceled += InAppIsland_PointerReleased;
        }
        WireClick(root, "BtnInAppIslandCollapse", (_, _) => _islandSpringTarget = 0.0);
        WireClick(root, "BtnInAppIslandClose", (_, _) =>
        {
            if (_inAppIslandCapsule != null) _inAppIslandCapsule.Visibility = Visibility.Collapsed;
        });
        WireClick(root, "BtnInAppIslandPrev", PrevBtn_Click);
        WireClick(root, "BtnInAppIslandPlay", PlayPauseBtn_Click);
        WireClick(root, "BtnInAppIslandNext", NextBtn_Click);

        if (root.FindName("MoreFeaturesMenuOverlay") is Grid menuOverlay && root.FindName("MoreFeaturesMenuCard") is LiquidGlassControl menuCard)
        {
            menuOverlay.PointerPressed += (_, e) =>
            {
                if (ReferenceEquals(e.OriginalSource, menuOverlay))
                {
                    menuOverlay.Visibility = Visibility.Collapsed;
                }
            };
            WireClick(root, "BtnMoreFeatures", (_, _) =>
            {
                if (menuOverlay.Visibility == Visibility.Visible)
                {
                    menuOverlay.Visibility = Visibility.Collapsed;
                    return;
                }
                if (_moreFeaturesPill is FrameworkElement pill && RootGrid != null)
                {
                    var pt = pill.TransformToVisual(RootGrid).TransformPoint(new Point(0, 0));
                    double left = Math.Clamp(pt.X + pill.ActualWidth - menuCard.Width, 12, Math.Max(12, RootGrid.ActualWidth - menuCard.Width - 12));
                    menuCard.Margin = new Thickness(left, pt.Y + pill.ActualHeight + 8, 0, 0);
                }
                menuOverlay.Visibility = Visibility.Visible;
                menuCard.NotifyContentChanged();
                AtriumMotion.AnimatePopOpen(menuCard, 0.8f, 0.0f);
            });
            WireClick(root, "BtnMenuGiftBox", (s, e) => { menuOverlay.Visibility = Visibility.Collapsed; GiftBoxBtn_Click(s, e); });
            WireClick(root, "BtnMenuSongShare", (s, e) => { menuOverlay.Visibility = Visibility.Collapsed; SongShareBtn_Click(s, e); });
            WireClick(root, "BtnMenuPlaylists", (s, e) => { menuOverlay.Visibility = Visibility.Collapsed; PlaylistsBtn_Click(s, e); });
            WireClick(root, "BtnMenuRefreshSync", (_, _) => { menuOverlay.Visibility = Visibility.Collapsed; _ = PollSmtcAsync(); });
            WireClick(root, "BtnMenuToggleIsland", (s, e) => { menuOverlay.Visibility = Visibility.Collapsed; IslandBtn_Click(s, e); });
            WireClick(root, "BtnMenuPinWindow", (s, e) => { menuOverlay.Visibility = Visibility.Collapsed; PinBtn_Click(_btnPinWindow ?? s, e); });
            WireClick(root, "BtnMenuSettings", (s, e) => { menuOverlay.Visibility = Visibility.Collapsed; SettingsBtn_Click(s, e); });
        }

        if (root.FindName("CarrierMenuOverlay") is Grid carrierOverlay && root.FindName("CarrierMenuCard") is LiquidGlassControl carrierCard)
        {
            carrierOverlay.PointerPressed += (_, e) =>
            {
                if (ReferenceEquals(e.OriginalSource, carrierOverlay))
                {
                    carrierOverlay.Visibility = Visibility.Collapsed;
                }
            };
            WireClick(root, "BtnCarrierCompact", (_, _) =>
            {
                if (carrierOverlay.Visibility == Visibility.Visible)
                {
                    carrierOverlay.Visibility = Visibility.Collapsed;
                    return;
                }
                if (_carrierCompactPill is FrameworkElement pill && RootGrid != null)
                {
                    var pt = pill.TransformToVisual(RootGrid).TransformPoint(new Point(0, 0));
                    double left = Math.Clamp(pt.X, 12, Math.Max(12, RootGrid.ActualWidth - carrierCard.Width - 12));
                    carrierCard.Margin = new Thickness(left, pt.Y + pill.ActualHeight + 8, 0, 0);
                }
                carrierOverlay.Visibility = Visibility.Visible;
                carrierCard.NotifyContentChanged();
                AtriumMotion.AnimatePopOpen(carrierCard, 0.5f, 0.0f);
            });
            foreach (string name in new[] { "BtnMenuCarrier0", "BtnMenuCarrier1", "BtnMenuCarrier2", "BtnMenuCarrier3", "BtnMenuCarrier4" })
            {
                WireClick(root, name, (s, _) =>
                {
                    carrierOverlay.Visibility = Visibility.Collapsed;
                    if (s is Button b && uint.TryParse(b.Tag?.ToString(), out uint mode))
                    {
                        SwitchCarrierMode(mode);
                    }
                });
            }
        }

        InitializeSliderThumbPickerUi(root);

        if (PlayerCard != null)
        {
            PlayerCard.RightTapped += PlayerCard_RightTapped;
        }

        if (root.FindName("MusicSourceMenuOverlay") is Grid srcOverlay)
        {
            srcOverlay.PointerPressed += (_, e) =>
            {
                if (ReferenceEquals(e.OriginalSource, srcOverlay))
                {
                    srcOverlay.Visibility = Visibility.Collapsed;
                }
            };
        }

        if (RootGrid != null)
        {
            RootGrid.PointerMoved += RootGrid_PointerActivity;
            RootGrid.PointerPressed += RootGrid_PointerActivity;
            RootGrid.RightTapped += RootGrid_CoverRightTapped;
            RootGrid.KeyDown += RootGrid_KeyDown;
            RootGrid.SizeChanged += (_, e) => UpdateResponsiveLayout(e.NewSize.Width, e.NewSize.Height);
        }
        if (_leftStageGrid != null)
        {
            _leftStageGrid.PointerPressed += Stage_PointerPressed;
            _leftStageGrid.PointerMoved += Stage_PointerMoved;
            _leftStageGrid.PointerReleased += Stage_PointerReleased;
            _leftStageGrid.PointerWheelChanged += Stage_PointerWheelChanged;
            _leftStageGrid.DoubleTapped += Stage_DoubleTapped;
        }

        if (ProgressSlider != null)
        {
            ProgressSlider.PointerCaptureLost += ProgressSlider_PointerCaptureLost;
            ProgressSlider.Loaded += (_, _) => _ = ApplySliderThumbVisualAsync();
        }
        if (PlayPauseBtn != null) PlayPauseBtn.Click += PlayPauseBtn_Click;
        if (CarrierButtonsPanel != null)
        {
            foreach (var child in CarrierButtonsPanel.Children)
            {
                if (child is Button cb) cb.Click += CarrierBtn_Click;
            }
        }

        WireClick(root, "BtnOpenGiftBox", GiftBoxBtn_Click);
        WireClick(root, "BtnOpenSongShare", SongShareBtn_Click);
        WireClick(root, "BtnOpenPlaylists", PlaylistsBtn_Click);
        WireClick(root, "BtnPlayerPlaylists", PlaylistsBtn_Click);
        WireClick(root, "BtnOpenSettings", SettingsBtn_Click);
        WireClick(root, "BtnStatusBadge", StatusBadgeBtn_Click);
        WireClick(root, "BtnRefreshSync", (_, _) => _ = PollSmtcAsync());
        WireClick(root, "BtnToggleIsland", IslandBtn_Click);
        WireClick(root, "BtnPinWindow", PinBtn_Click);
        WireClick(root, "BtnWinMin", MinBtn_Click);
        WireClick(root, "BtnWinMax", MaxBtn_Click);
        WireClick(root, "BtnWinClose", (_, _) => Application.Current.Exit());
        WireClick(root, "BtnPrevTrack", PrevBtn_Click);
        WireClick(root, "BtnNextTrack", NextBtn_Click);
        WireClick(root, "BtnPlayerCollect", CollectBtn_Click);
        WireClick(root, "BtnArtistLink", ArtistBtn_Click);
        WireClick(root, "BtnOpenLyricsShare", LyricsShareBtn_Click);
        WireClick(root, "BtnResumeLyrics", (_, _) => LyricsView?.SnapBackToActive());
        if (root.FindName("BtnUpdatePill") is Button bUpd)
        {
            bUpd.Click += async (_, _) =>
            {
                var rel = _pendingUpdateRelease ?? AppUpdaterService.CachedLatestRelease;
                if (rel is null || !rel.HasUpdate) return;

                // If background download already finished, apply & restart immediately
                if (!string.IsNullOrEmpty(AppUpdaterService.ReadyToInstallFilePath) &&
                    AppUpdaterService.ReadyToInstallRelease?.LatestVersion == rel.LatestVersion &&
                    File.Exists(AppUpdaterService.ReadyToInstallFilePath))
                {
                    bUpd.Content = "正在重启升级...";
                    bUpd.IsEnabled = false;
                    try
                    {
                        if (AppUpdaterService.ApplyDownloadedUpdate(rel, AppUpdaterService.ReadyToInstallFilePath))
                        {
                            Application.Current.Exit();
                            return;
                        }
                    }
                    catch
                    {
                        bUpd.Content = "升级失败，点击重试";
                        bUpd.IsEnabled = true;
                        return;
                    }
                }

                bUpd.Content = "正在连接更新源...";
                bUpd.IsEnabled = false;
                try
                {
                    var progress = new Progress<UpdateProgressInfo>(p =>
                    {
                        bUpd.Content = p.Percent > 0 && p.Percent < 99.5
                            ? $"下载更新 {p.Percent:F0}%"
                            : (p.Percent >= 99.5 ? "校验并准备重启..." : "正在连接更新源...");
                    });
                    string pkgPath = await AppUpdaterService.DownloadUpdateAsync(rel, progress);
                    bUpd.Content = "正在重启升级...";
                    await Task.Delay(300);
                    if (AppUpdaterService.ApplyDownloadedUpdate(rel, pkgPath))
                    {
                        Application.Current.Exit();
                    }
                }
                catch
                {
                    bUpd.Content = $"升级失败，点击重试 v{rel.LatestVersion}";
                    bUpd.IsEnabled = true;
                }
            };
        }
        if (RootGrid != null)
        {
            RootGrid.PointerMoved += RootGrid_FullscreenTaskbarEdgePointerMoved;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
        public IntPtr lParam;
    }

    private const uint ABM_GETSTATE = 0x00000004;
    private const uint ABS_AUTOHIDE = 0x00000001;
    private const uint SWP_TB_NOSIZE = 0x0001;
    private const uint SWP_TB_NOMOVE = 0x0002;
    private const uint SWP_TB_NOACTIVATE = 0x0010;
    private const int SW_SHOWNOACTIVATE = 4;

    [DllImport("shell32.dll")]
    private static extern IntPtr SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private long _lastTaskbarRevealTick;

    private static bool IsWindowsTaskbarAutoHideEnabled()
    {
        var abd = new APPBARDATA { cbSize = (uint)Marshal.SizeOf<APPBARDATA>() };
        IntPtr state = SHAppBarMessage(ABM_GETSTATE, ref abd);
        return (state.ToInt64() & ABS_AUTOHIDE) != 0;
    }

    private static void RevealWindowsTaskbarInFullscreen()
    {
        try
        {
            IntPtr hTray = FindWindowW("Shell_TrayWnd", null);
            if (hTray != IntPtr.Zero)
            {
                ShowWindow(hTray, SW_SHOWNOACTIVATE);
                SetWindowPos(hTray, new IntPtr(-1), 0, 0, 0, 0, SWP_TB_NOMOVE | SWP_TB_NOSIZE | SWP_TB_NOACTIVATE);
                SetForegroundWindow(hTray);
            }
            IntPtr hSecTray = FindWindowW("Shell_SecondaryTrayWnd", null);
            if (hSecTray != IntPtr.Zero)
            {
                ShowWindow(hSecTray, SW_SHOWNOACTIVATE);
                SetWindowPos(hSecTray, new IntPtr(-1), 0, 0, 0, 0, SWP_TB_NOMOVE | SWP_TB_NOSIZE | SWP_TB_NOACTIVATE);
            }
        }
        catch { }
    }

    private void RootGrid_FullscreenTaskbarEdgePointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_appWindow?.Presenter.Kind != AppWindowPresenterKind.FullScreen || RootGrid == null) return;
        double h = RootGrid.ActualHeight;
        if (h <= 10) return;

        var pt = e.GetCurrentPoint(RootGrid).Position;
        if (pt.Y >= h - 3.0)
        {
            long now = Stopwatch.GetTimestamp();
            if ((now - _lastTaskbarRevealTick) * 1000.0 / Stopwatch.Frequency >= 650.0)
            {
                _lastTaskbarRevealTick = now;
                if (IsWindowsTaskbarAutoHideEnabled())
                {
                    RevealWindowsTaskbarInFullscreen();
                }
            }
        }
    }

    private UpdateReleaseInfo? _pendingUpdateRelease;
    private DispatcherTimer? _autoUpdateCheckTimer;

    private async Task CheckForUpdatesSilentlyAsync()
    {
        // Set up periodic 30-minute background check timer once
        if (_autoUpdateCheckTimer == null)
        {
            _autoUpdateCheckTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(30) };
            _autoUpdateCheckTimer.Tick += async (_, _) =>
            {
                if (AtriumGlassSettings.AutoCheckUpdates)
                {
                    await RunSilentUpdateCheckCoreAsync();
                }
            };
            _autoUpdateCheckTimer.Start();
        }

        await Task.Delay(3000);
        if (!AtriumGlassSettings.AutoCheckUpdates) return;
        await RunSilentUpdateCheckCoreAsync();
    }

    private async Task RunSilentUpdateCheckCoreAsync()
    {
        try
        {
            var info = await AppUpdaterService.CheckForUpdatesAsync(AtriumGlassSettings.IncludePrereleases);
            if (!info.HasUpdate) return;

            _pendingUpdateRelease = info;
            if (Content is FrameworkElement uiRoot && uiRoot.FindName("BtnUpdatePill") is Button bUpd)
            {
                bUpd.Content = $"升级 v{info.LatestVersion}";
                bUpd.Visibility = Visibility.Visible;
            }

            if (AtriumGlassSettings.AutoDownloadUpdates && !AppUpdaterService.IsDownloading)
            {
                try
                {
                    await AppUpdaterService.DownloadUpdateAsync(info);
                    if (Content is FrameworkElement uiRoot2 && uiRoot2.FindName("BtnUpdatePill") is Button bUpd2)
                    {
                        bUpd2.Content = $"重启升级 v{info.LatestVersion}";
                        bUpd2.Visibility = Visibility.Visible;
                    }
                }
                catch { }
            }
        }
        catch (Exception ex)
        {
            NativeCore.spinora_l0_log("WARN", "UI::Updater", $"Silent update check failed: {ex.Message}");
        }
    }

    private static void WireClick(FrameworkElement root, string name, RoutedEventHandler handler)
    {
        if (root.FindName(name) is Button b) b.Click += handler;
    }

    private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_isAmbientLockMode)
        {
            if (e.Key == VirtualKey.Escape)
            {
                ExitAmbientLockMode();
                e.Handled = true;
            }
            return;
        }

        switch (e.Key)
        {
            case VirtualKey.Space:
                PlayPauseBtn_Click(sender, e);
                break;
            case VirtualKey.Left:
                PrevBtn_Click(sender, e);
                break;
            case VirtualKey.Right:
                NextBtn_Click(sender, e);
                break;
            case VirtualKey.R:
                NativeCore.spinora_l3_reset_view();
                NativeCore.spinora_l2_set_power_state(_isPlaying, false, 1);
                break;
            case VirtualKey.L:
                if ((Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control) & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0)
                {
                    EnterAmbientLockMode();
                    e.Handled = true;
                }
                break;
            case VirtualKey.F11:
                MaxBtn_Click(sender, e);
                break;
            case VirtualKey.Escape:
                if (_appWindow?.Presenter.Kind == AppWindowPresenterKind.FullScreen)
                    _appWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
                break;
        }
    }

    private void OnCompositionRendering(object? sender, object e)
    {
        long now = Stopwatch.GetTimestamp();
        float dt = (float)(now - _lastTick) / Stopwatch.Frequency;
        _lastTick = now;

        if (_bootSplashOverlay?.Visibility == Visibility.Visible && _bootCdRotate != null)
        {
            _bootCdAngle = (_bootCdAngle + 230.0 * Math.Clamp(dt, 0.001f, 0.05f)) % 360.0;
            _bootCdRotate.Angle = _bootCdAngle;
        }

        double idleSecs = (double)(now - _lastHudActivityTick) / Stopwatch.Frequency;
        if (!_hudHidden && idleSecs >= 2.4)
        {
            SetHudVisible(false);
        }

        double topRightIdleSecs = (double)(now - _lastTopRightActivityTick) / Stopwatch.Frequency;
        if (!_topRightHidden && !_pointerInTopRightZone && topRightIdleSecs >= _topRightHideDelaySecs)
        {
            _topRightHideDelaySecs = 1.0;
            SetTopRightVisible(false);
        }

        // High-precision 60/120 FPS local clock interpolation for zero-latency lyrics & progress bar
        if (_isPlaying && _syncBaseTick > 0)
        {
            long elapsedMs = (long)((now - _syncBaseTick) * 1000.0 / Stopwatch.Frequency);
            long livePos = _syncBasePosMs + Math.Max(0, elapsedMs);
            _positionMs = _durationMs > 0 ? Math.Clamp(livePos, 0, _durationMs) : livePos;
            LyricsView?.UpdatePosition(_positionMs);
            string liveLyric = LyricsView?.GetActiveLineText() ?? "";
            if (!string.Equals(liveLyric, _lastSentIslandLyric, StringComparison.Ordinal))
            {
                _lastSentIslandLyric = liveLyric;
                if (Application.Current is App appInst)
                {
                    appInst.UpdateIslandIfOpen(_currentTrackTitle, _currentTrackArtist, _isPlaying, _positionMs, _durationMs, TrackThumbImage?.Source, liveLyric);
                }
            }
        }

        StepInAppIslandAnimation(Math.Clamp(dt, 0.001f, 0.033f));

        if (_dx12Initialized && _currentCarrierMode < 4)
        {
            // Pace steady-state 3D readback to ~30fps (full 60fps while dragging) to cut GPU/PCIe DPC latency in half
            float clampedDt = Math.Clamp(dt, 0.0f, 0.05f);
            _stageAccumDt += clampedDt;
            if (_isDragging || _stageAccumDt >= 0.032f)
            {
                float stepDt = _stageAccumDt;
                _stageAccumDt = 0f;
                RenderStageFrame(Math.Clamp(stepDt, 0.0f, 0.066f));
            }
        }
    }

    private unsafe void RenderStageFrame(float dt)
    {
        if (_stageBitmap == null) return;
        int rc;
        fixed (byte* ptr = _stageBgraBuffer)
        {
            rc = NativeCore.spinora_l3_render_stage_bgra(StageTexWidth, StageTexHeight, dt, ptr);
        }
        if (rc == 1)
        {
            using var stream = _stageBitmap.PixelBuffer.AsStream();
            stream.Seek(0, SeekOrigin.Begin);
            stream.Write(_stageBgraBuffer, 0, _stageBgraBuffer.Length);
            _stageBitmap.Invalidate();
        }
    }

    private void UpdateResponsiveLayout(double w, double h)
    {
        if (w <= 0 || h <= 0) return;

        if (RootGrid != null)
        {
            RootGrid.Clip = new RectangleGeometry { Rect = new Rect(0, 0, w, h) };
            if (RootGrid.FindName("AmbientBackdropGrid") is FrameworkElement ambGrid)
            {
                ambGrid.Clip = new RectangleGeometry { Rect = new Rect(0, 0, w, h) };
            }
            if (RootGrid.FindName("AmbientBokehOrbsLayer") is UIElement ambOrbs)
            {
                ambOrbs.Clip = new RectangleGeometry { Rect = new Rect(0, 0, w, h) };
            }
        }

        // 0. Master Layout Standard: 1:1 DynamicCoverSquareHost on the left
        double squareSide = Math.Clamp(h, 240.0, Math.Max(260.0, w * 0.58));

        // 1. Stepped Top-Bar Responsive Collapsing strictly by window DIP width `w` (never premature collapse when non-fullscreen!)
        // - w >= 940 DIP: Full expanded top bar (5 carriers + status + 4 features + 6 right controls)
        // - Tier 1 (w < 940 DIP): Collapse middle FeatureButtonsPill -> `⋯` MoreFeaturesPill
        // - Tier 2 (w < 780 DIP): Collapse right Refresh / DynamicIsland / Pin buttons into `⋯` menu (keep Min / Max / Close visible)
        // - Tier 3 (w < 660 DIP): Collapse 5-carrier switcher -> compact dropdown pill (e.g. `磁带 ▾`)
        bool collapseMiddle = w < 940.0;
        bool collapseRightUtils = w < 780.0;
        bool collapseCarriers = w < 660.0;

        if (_brandText != null)
        {
            _brandText.Visibility = w >= 740.0 ? Visibility.Visible : Visibility.Collapsed;
        }
        if (_featureButtonsPill != null)
        {
            _featureButtonsPill.Visibility = collapseMiddle ? Visibility.Collapsed : Visibility.Visible;
        }
        if (_moreFeaturesPill != null)
        {
            _moreFeaturesPill.Visibility = (collapseMiddle || collapseRightUtils) ? Visibility.Visible : Visibility.Collapsed;
        }
        if (_menuRightUtilitiesSection != null)
        {
            _menuRightUtilitiesSection.Visibility = collapseRightUtils ? Visibility.Visible : Visibility.Collapsed;
        }
        if (_btnRefreshSync != null) _btnRefreshSync.Visibility = collapseRightUtils ? Visibility.Collapsed : Visibility.Visible;
        if (_btnToggleIsland != null) _btnToggleIsland.Visibility = collapseRightUtils ? Visibility.Collapsed : Visibility.Visible;
        if (_btnPinWindow != null) _btnPinWindow.Visibility = collapseRightUtils ? Visibility.Collapsed : Visibility.Visible;

        if (_carrierFullPill != null)
        {
            _carrierFullPill.Visibility = collapseCarriers ? Visibility.Collapsed : Visibility.Visible;
        }
        if (_carrierCompactPill != null)
        {
            _carrierCompactPill.Visibility = collapseCarriers ? Visibility.Visible : Visibility.Collapsed;
        }

        // 2. PlayerCard: invariant across carrier mode switches, auto-height so no row is ever clipped or stretched
        double cardScale = Math.Clamp(squareSide / 720.0, 0.84, 1.16);
        double cardW = Math.Clamp(squareSide * 0.62, 320.0, 560.0);
        double cardH = 166.0 * cardScale;
        double cardBottomMargin = Math.Clamp(squareSide * 0.036, 14.0, 38.0);
        double cardLeftMargin = Math.Max(8.0, (squareSide - cardW) / 2.0);
        if (PlayerCard != null)
        {
            PlayerCard.Width = cardW;
            PlayerCard.Height = double.NaN;
            PlayerCard.Margin = new Thickness(cardLeftMargin, 0, 0, cardBottomMargin);
            if (PlayerCard.FindName("PlayerCardInnerGrid") is Grid pcGrid)
            {
                double padX = Math.Round(22.0 * cardScale);
                double padY = Math.Round(14.0 * cardScale);
                pcGrid.Padding = new Thickness(padX, padY, padX, padY);
                pcGrid.RowSpacing = Math.Round(6.0 * cardScale);
            }
            if (PlayerCard.FindName("PlayerTransportStack") is StackPanel tStack)
            {
                tStack.Spacing = Math.Round(24.0 * cardScale);
            }
        }

        // 3. DynamicCoverSquareHost & Right-Mirrored 100%-Blurred Luminous Glow Backdrop
        if (_dynamicCoverSquareHost != null)
        {
            _dynamicCoverSquareHost.Width = squareSide;
            _dynamicCoverSquareHost.Height = squareSide;
        }
        UpdateMotionVideoViewportLayout(w, h, squareSide);
        if (_rightMirrorGlowImage != null)
        {
            double mirrorOverlap = squareSide * 0.28;
            double mirrorStartX = Math.Max(0.0, squareSide - mirrorOverlap);
            _rightMirrorGlowImage.Width = Math.Max(200.0, w - mirrorStartX);
            _rightMirrorGlowImage.Height = squareSide;
            _rightMirrorGlowImage.Margin = new Thickness(mirrorStartX, 0, 0, 0);
        }
        if (_dynamicCoverBridgeOverlay != null)
        {
            double bridgeW = Math.Clamp(squareSide * 0.36, 140.0, 320.0);
            _dynamicCoverBridgeOverlay.Width = bridgeW;
            _dynamicCoverBridgeOverlay.Margin = new Thickness(Math.Max(0.0, squareSide - bridgeW * 0.55), 0, 0, 0);
        }

        // 4. RightStageGrid: full window height (VerticalAlignment=Stretch) so LyricsView center-lock Row 1 sits at EXACT WindowHeight / 2!
        double rightMargin = 14.0;
        double rightGapFromSquare = Math.Clamp(w * 0.022, 22.0, 38.0);
        double rightW = Math.Max(260.0, w - squareSide - rightGapFromSquare - rightMargin);
        if (_rightStageGrid != null)
        {
            _rightStageGrid.Width = rightW;
            _rightStageGrid.Height = h;
            _rightStageGrid.Margin = new Thickness(0, 0, rightMargin, 0);
        }
        LyricsView?.SetResponsiveScale(Math.Clamp(w / 1240.0, 0.80, 1.15));

        // 5. LeftStageGrid / Dx12StageImage: matches DynamicCoverSquareHost 1:1 size, top-aligned with top bar buttons, small left & bottom gaps
        bool isGalleryOpen = _playlistsGallery?.Visibility == Visibility.Visible;
        bool isModalOpen = _dialogOpen;
        double topEdge = 8.0;
        double leftGap = Math.Clamp(squareSide * 0.018, 10.0, 20.0);
        double bottomGap = Math.Clamp(squareSide * 0.020, 10.0, 22.0);
        double stageSide = Math.Max(220.0, squareSide - topEdge - bottomGap);
        bool hideStageForSmallWindow = w < 720 || h < 480 || stageSide < 280;
        if (_leftStageGrid != null)
        {
            _leftStageGrid.Width = stageSide;
            _leftStageGrid.Height = stageSide;
            _leftStageGrid.Margin = new Thickness(leftGap, topEdge, 0, 0);
            _leftStageGrid.Visibility = (isGalleryOpen || isModalOpen || _currentCarrierMode >= 4 || hideStageForSmallWindow)
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        double clearTopY = 54.0;
        double clearBottomY = h - cardBottomMargin - cardH;
        double clearH = Math.Max(140.0, clearBottomY - clearTopY);
        double normT = Math.Clamp((stageSide - 320.0) / (1050.0 - 320.0), 0.0, 1.0);
        double targetDefaultScale = 0.18 + 0.44 * Math.Pow(normT, 1.35);
        double maxFitScale = (clearH * 0.68 / Math.Max(1.0, stageSide)) * (4.27 / 3.192);
        float stageScale = (float)Math.Clamp(Math.Min(targetDefaultScale, maxFitScale), 0.16, 0.72);

        double stageMidX = leftGap + stageSide * 0.5;
        double cardMidX = cardLeftMargin + cardW * 0.5;
        double stageMidY = topEdge + stageSide * 0.5;
        double clearMidY = clearTopY + clearH * 0.5;
        float worldOffsetY = (float)(((stageMidY - clearMidY) / Math.Max(1.0, stageSide)) * 4.27);
        float worldOffsetX = 0.34f * stageScale;
        float cardWorldX = (float)(((cardMidX - stageMidX) / Math.Max(1.0, stageSide)) * 4.27);
        float cardWorldW = (float)((cardW / Math.Max(1.0, stageSide)) * 4.27);
        float clearWorldH = (float)((clearH / Math.Max(1.0, stageSide)) * 4.27);
        NativeCore.spinora_l3_set_stage_viewport(worldOffsetX, worldOffsetY, stageScale);
        NativeCore.spinora_l3_set_card_layout(cardWorldX, worldOffsetY, cardWorldW, clearWorldH);

        SyncAtriumSceneState();
        UpdateActiveModalSize(w, h);

        if (_currentCarrierMode == 4 && _lastArtworkBytes != null && !_isRefreshingUnifiedCover)
        {
            double curAspect = Math.Clamp(w / Math.Max(1.0, h), 1.0, 2.8);
            if (Math.Abs(curAspect - _lastUnifiedAspect) > 0.08)
            {
                _ = RefreshUnifiedDynamicCoverAsync();
            }
        }
    }

    private async Task RefreshUnifiedDynamicCoverAsync()
    {
        if (_isRefreshingUnifiedCover || _lastArtworkBytes == null || _lastArtworkBytes.Length < 64) return;
        _isRefreshingUnifiedCover = true;
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(_lastArtworkBytes.AsBuffer());
            stream.Seek(0);
            var fallback = TrackThumbImage?.Source as BitmapImage ?? new BitmapImage();
            await ApplyDynamicCoverAndMirrorGlowAsync(stream, fallback, _currentPalette.IsUniformEdgeCover);
        }
        catch { }
        finally
        {
            _isRefreshingUnifiedCover = false;
        }
    }

    private static uint PackColorRgba(Color c) =>
        ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;

    private int _ambientSnapGeneration;
    private bool _ambientSnapInFlight;
    private bool _hasCapturedInitialAmbientSnap;

    private void ScheduleAmbientBackdropSnapshot(int delayMs = 45)
    {
        int gen = ++_ambientSnapGeneration;
        int actualDelay = !_hasCapturedInitialAmbientSnap ? 0 : delayMs;
        _ = CaptureAmbientBackdropAfterDelayAsync(gen, actualDelay);
    }

    private async Task CaptureAmbientBackdropAfterDelayAsync(int gen, int delayMs)
    {
        if (delayMs > 0)
        {
            await Task.Delay(delayMs);
            if (gen != _ambientSnapGeneration) return;
        }
        if (_ambientSnapInFlight || Content is not FrameworkElement root) return;
        if (root.FindName("AmbientBackdropGrid") is not FrameworkElement ambientGrid) return;
        if (ambientGrid.ActualWidth <= 8 || ambientGrid.ActualHeight <= 8) return;

        // CRITICAL: Clip child AmbientBokehOrbsLayer directly! RenderTargetBitmap.RenderAsync(ambientGrid)
        // ignores ambientGrid.Clip on the root element itself, so negative-margin child Ellipses (-70 top, -110 bottom)
        // MUST be clipped on AmbientBokehOrbsLayer so top/bottom strips are never transparent (0,0,0,0)!
        var winRect = new Rect(0, 0, ambientGrid.ActualWidth, ambientGrid.ActualHeight);
        ambientGrid.Clip = new RectangleGeometry { Rect = winRect };
        if (root.FindName("AmbientBokehOrbsLayer") is UIElement orbsChild)
        {
            orbsChild.Clip = new RectangleGeometry { Rect = winRect };
        }

        _ambientSnapInFlight = true;
        try
        {
            int targetW = Math.Clamp((int)Math.Round(ambientGrid.ActualWidth * 0.65), 320, 1280);
            int targetH = Math.Clamp((int)Math.Round(ambientGrid.ActualHeight * 0.65), 180, 800);
            var rtb = new RenderTargetBitmap();
            await rtb.RenderAsync(ambientGrid, targetW, targetH);
            if (rtb.PixelWidth <= 0 || rtb.PixelHeight <= 0) return;

            IBuffer pixelBuf = await rtb.GetPixelsAsync();
            byte[] bgra = pixelBuf.ToArray();
            if (bgra.Length >= rtb.PixelWidth * rtb.PixelHeight * 4)
            {
                unsafe
                {
                    fixed (byte* ptr = bgra)
                    {
                        NativeCore.spinora_glass_upload_ambient_backdrop_bgra(
                            ptr,
                            (uint)rtb.PixelWidth,
                            (uint)rtb.PixelHeight);
                    }
                }
                _hasCapturedInitialAmbientSnap = true;
            }
        }
        catch { }
        finally
        {
            _ambientSnapInFlight = false;
            if (gen != _ambientSnapGeneration)
            {
                _ = CaptureAmbientBackdropAfterDelayAsync(_ambientSnapGeneration, 60);
            }
        }
    }

    private void SyncAtriumSceneState()
    {
        if (RootGrid == null || RootGrid.ActualWidth <= 4 || RootGrid.ActualHeight <= 4) return;
        double scale = Math.Max(1.0, RootGrid.XamlRoot?.RasterizationScale ?? 1.0);
        uint winW = (uint)Math.Clamp(Math.Round(RootGrid.ActualWidth * scale), 64, 4096);
        uint winH = (uint)Math.Clamp(Math.Round(RootGrid.ActualHeight * scale), 64, 4096);

        bool stageVis = _leftStageGrid != null && _leftStageGrid.Visibility == Visibility.Visible && _currentCarrierMode < 4;
        float sx = 0f, sy = 0f, sw = 0f, sh = 0f;
        if (_leftStageGrid != null)
        {
            sx = (float)(_leftStageGrid.Margin.Left * scale);
            sy = (float)(_leftStageGrid.Margin.Top * scale);
            sw = (float)((_leftStageGrid.Width > 0 ? _leftStageGrid.Width : _leftStageGrid.ActualWidth) * scale);
            sh = (float)((_leftStageGrid.Height > 0 ? _leftStageGrid.Height : _leftStageGrid.ActualHeight) * scale);
        }

        Color s1 = _ambientStop1?.Color ?? Color.FromArgb(255, 0x24, 0x48, 0xB8);
        Color s2 = _ambientStop2?.Color ?? Color.FromArgb(255, 0x5A, 0x2A, 0x96);
        Color s3 = _ambientStop3?.Color ?? Color.FromArgb(255, 0x28, 0x1C, 0x54);
        Color o1 = _bokehOrbStop1?.Color ?? Color.FromArgb(136, 0x38, 0xBD, 0xF8);
        Color o2 = _bokehOrbStop2?.Color ?? Color.FromArgb(136, 0xA8, 0x55, 0xF7);

        NativeCore.spinora_glass_update_scene_state(
            winW,
            winH,
            _currentCarrierMode,
            stageVis,
            sx,
            sy,
            sw,
            sh,
            PackColorRgba(s1),
            PackColorRgba(s2),
            PackColorRgba(s3),
            PackColorRgba(o1),
            PackColorRgba(o2));

        ScheduleAmbientBackdropSnapshot();
    }

    private void UpdateActiveModalSize(double w, double h)
    {
        if (_activeModalBody == null || w <= 0 || h <= 0) return;
        double maxW = Math.Max(480.0, w - 48.0);
        double modalW = Math.Clamp(w * 0.80, Math.Min(640.0, maxW), Math.Min(1280.0, maxW));
        double modalH = Math.Clamp(h * 0.78, 420.0, Math.Max(440.0, h - 88.0));
        _activeModalBody.Width = modalW;
        _activeModalBody.MinHeight = Math.Min(modalH, 520.0);
        _activeModalBody.MaxHeight = Math.Max(440.0, h - 80.0);

        if (_activeModalBody is LiquidGlassControl glass)
        {
            double padX = Math.Clamp(modalW * 0.032, 24.0, 42.0);
            double padY = Math.Clamp(modalH * 0.032, 20.0, 34.0);
            glass.Padding = new Thickness(padX, padY, padX, padY);
            if (glass.Children.Count > 2 && glass.Children[2] is FrameworkElement inner)
            {
                inner.RenderTransformOrigin = new Point(0.5, 0.5);
                inner.RenderTransform = null;
            }
        }
    }

    private void RootGrid_PointerActivity(object sender, PointerRoutedEventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        if (_isAmbientLockMode)
        {
            if (RootGrid == null) return;
            double elapsedMs = (now - _ambientEnteredTick) * 1000.0 / Stopwatch.Frequency;
            if (elapsedMs < 500.0) return;
            var ptAmbient = e.GetCurrentPoint(RootGrid).Position;
            if (_ambientInitPtr is null)
            {
                _ambientInitPtr = ptAmbient;
                return;
            }
            double dx = ptAmbient.X - _ambientInitPtr.Value.X;
            double dy = ptAmbient.Y - _ambientInitPtr.Value.Y;
            if (dx * dx + dy * dy >= 144.0)
            {
                ExitAmbientLockMode();
            }
            return;
        }

        _lastHudActivityTick = now;
        if (_hudHidden) SetHudVisible(true);

        if (RootGrid != null)
        {
            var pt = e.GetCurrentPoint(RootGrid).Position;
            double rootW = RootGrid.ActualWidth;
            bool inTopRight = rootW > 0 && pt.X >= rootW - 310.0 && pt.Y <= 72.0;
            _pointerInTopRightZone = inTopRight;
            if (inTopRight)
            {
                _topRightHideDelaySecs = 1.0;
                _lastTopRightActivityTick = now;
                if (_topRightHidden) SetTopRightVisible(true);
            }
        }
    }

    public void EnterAmbientLockMode()
    {
        if (_isAmbientLockMode) return;
        _wasFullScreenBeforeAmbient = _appWindow?.Presenter.Kind == AppWindowPresenterKind.FullScreen;
        _isAmbientLockMode = true;
        _ambientEnteredTick = Stopwatch.GetTimestamp();
        _ambientInitPtr = null;

        _appWindow?.SetPresenter(AppWindowPresenterKind.FullScreen);
        AmbientScreensaverManager.SetWindowTopMost(WindowNative.GetWindowHandle(this), true);
        AmbientScreensaverManager.SetDisplayKeepAwake(true);
        SetHudVisible(false);
        SetTopRightVisible(false);
    }

    public void ExitAmbientLockMode()
    {
        if (!_isAmbientLockMode) return;
        _isAmbientLockMode = false;
        AmbientScreensaverManager.SetDisplayKeepAwake(false);
        AmbientScreensaverManager.SetWindowTopMost(WindowNative.GetWindowHandle(this), false);

        if (!_wasFullScreenBeforeAmbient && _appWindow?.Presenter.Kind == AppWindowPresenterKind.FullScreen)
        {
            _appWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
            if (_appWindow.Presenter is OverlappedPresenter op)
            {
                op.SetBorderAndTitleBar(true, false);
            }
        }
        _lastHudActivityTick = Stopwatch.GetTimestamp();
        SetHudVisible(true);
    }

    private void SetHudVisible(bool visible)
    {
        _hudHidden = !visible;
        float targetOpacity = visible ? 1.0f : 0.0f;
        // Hide TitleBarGrid, PlayerCard, AND top-right LyricsShareFloatBtn together after 2.4s idle
        foreach (UIElement? el in new UIElement?[] { TitleBarGrid, PlayerCard, _lyricsShareFloatBtn })
        {
            if (el == null) continue;
            SpringHelper.AnimateOpacity(el, targetOpacity, 280);
            el.IsHitTestVisible = visible;
        }
    }

    private void SetTopRightVisible(bool visible)
    {
        _topRightHidden = !visible;
        if (_windowControlsPanel == null) return;
        SpringHelper.AnimateOpacity(_windowControlsPanel, visible ? 1.0f : 0.0f, 220);
        _windowControlsPanel.IsHitTestVisible = visible;
    }

    private void OnSmtcTick()
    {
        _ = PollSmtcAsync();
        UpdateProgressUi();
        if (Application.Current is App appInstance)
        {
            appInstance.UpdateIslandIfOpen(_currentTrackTitle, _currentTrackArtist, _isPlaying, _positionMs, _durationMs, TrackThumbImage?.Source, LyricsView?.GetActiveLineText() ?? "");
        }
    }

    private async Task PollSmtcAsync()
    {
        if (_isPollingSmtc) return;
        _isPollingSmtc = true;
        try
        {
            string? pref = string.IsNullOrEmpty(_preferredApp) ? null : _preferredApp;
            string json = await Task.Run(() =>
                NativeCore.ConsumeUtf8(NativeCore.spinora_l1_smtc_query_json((string?)null, pref)));
            if (string.IsNullOrWhiteSpace(json)) return;

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("found", out var foundProp) || !foundProp.GetBoolean())
            {
                if (_statusDot != null) _statusDot.Fill = new SolidColorBrush(Color.FromArgb(255, 251, 191, 36));
                if (_statusBadgeText != null)
                {
                    _statusBadgeText.Text = string.IsNullOrEmpty(_preferredApp)
                        ? "待机 · 请播放音乐"
                        : $"等待 {GetFriendlyMusicAppName(_preferredApp)} · 点击切换";
                }
                return;
            }

            string appName = root.TryGetProperty("appName", out var an) ? an.GetString() ?? "系统媒体" : "系统媒体";
            string appKey = root.TryGetProperty("appKey", out var ak) ? ak.GetString() ?? "" : "";
            string title = root.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
            string artist = root.TryGetProperty("artist", out var a) ? a.GetString() ?? "" : "";
            string album = root.TryGetProperty("album", out var al) ? al.GetString() ?? "" : "";
            bool rawIsPlaying = root.TryGetProperty("isPlaying", out var p) && p.GetBoolean();
            long posMs = root.TryGetProperty("positionMs", out var posP) ? posP.GetInt64() : 0;
            long durMs = root.TryGetProperty("durationMs", out var durP) ? durP.GetInt64() : 0;
            long timelineAgeMs = root.TryGetProperty("timelineAgeMs", out var ageP) ? ageP.GetInt64() : 0;
            long timelineUpdatedTicks = root.TryGetProperty("timelineUpdatedTicks", out var utP) ? utP.GetInt64() : 0;
            string thumb = root.TryGetProperty("thumbnailUrl", out var th) ? th.GetString() ?? "" : "";

            long nowTick = Stopwatch.GetTimestamp();
            bool inControlGrace = nowTick < _controlGraceUntilTick;
            // During the 650ms post-click grace window, honor optimistic play/pause state until Spotify confirms
            bool isPlaying = inControlGrace
                ? (rawIsPlaying == _optimisticPlaying ? rawIsPlaying : _optimisticPlaying)
                : rawIsPlaying;
            if (inControlGrace && rawIsPlaying == _optimisticPlaying)
            {
                _controlGraceUntilTick = 0; // Spotify confirmed early — end grace immediately
            }

            bool trackChanged = !string.IsNullOrEmpty(title) &&
                (!string.Equals(title, _currentTrackTitle, StringComparison.OrdinalIgnoreCase) ||
                 !string.Equals(artist, _currentTrackArtist, StringComparison.OrdinalIgnoreCase));
            bool playStateChanged = isPlaying != _isPlaying;

            long prevDurMs = _durationMs;
            _currentAppName = appName;
            _isPlaying = isPlaying;
            if (durMs > 0) _durationMs = durMs;

            bool timelineRefreshed = timelineUpdatedTicks != 0 && timelineUpdatedTicks != _lastTimelineUpdatedTicks;
            if (trackChanged)
            {
                _trackChangedTick = nowTick;
                // IMMEDIATELY cancel & clear previous song's dynamic video cover so it NEVER lingers on the next track!
                _motionVideoCts?.Cancel();
                _motionVideoTrackKey = "";
                HideMotionVideoOverlay();
                // Spotify Crossfade / Automix guard: when Spotify switches track metadata early during a crossfade,
                // TimelineProperties often still carries the previous track's tail position for 0.5-2.5s.
                bool staleCrossfadeTail = posMs > 12_000 &&
                    (!timelineRefreshed
                     || timelineAgeMs > 1_800
                     || (prevDurMs > 30_000 && posMs >= prevDurMs - 16_000)
                     || (appKey == "spotify" && posMs > 20_000 && timelineAgeMs > 900));
                long startPos = staleCrossfadeTail ? 0 : posMs;
                _positionMs = startPos;
                _syncBasePosMs = startPos;
                _syncBaseTick = nowTick;
                if (timelineRefreshed) _lastTimelineUpdatedTicks = timelineUpdatedTicks;
            }
            else
            {
                double sinceTrackChangeMs = _trackChangedTick > 0
                    ? (nowTick - _trackChangedTick) * 1000.0 / Stopwatch.Frequency
                    : 99_999.0;
                bool ignoreStaleCrossfadeSample = sinceTrackChangeMs < 2_800.0
                    && !timelineRefreshed
                    && posMs > 12_000
                    && _positionMs < 5_000;

                if (!ignoreStaleCrossfadeSample)
                {
                    if (timelineRefreshed) _lastTimelineUpdatedTicks = timelineUpdatedTicks;
                    long drift = posMs - _positionMs;
                    long absDrift = Math.Abs(drift);
                    if (playStateChanged || absDrift > 650 || _syncBaseTick == 0 || (!isPlaying && absDrift > 120))
                    {
                        _positionMs = posMs;
                        _syncBasePosMs = posMs;
                        _syncBaseTick = nowTick;
                    }
                    else if (isPlaying && absDrift > 160 && timelineRefreshed)
                    {
                        // Gentle 35% drift nudge on fresh timeline updates — eliminates micro-jumps
                        long nudged = _positionMs + (long)(drift * 0.35);
                        _positionMs = Math.Clamp(nudged, 0, Math.Max(_durationMs, 1));
                        _syncBasePosMs = _positionMs;
                        _syncBaseTick = nowTick;
                    }
                }
            }

            if (_statusDot != null)
            {
                _statusDot.Fill = new SolidColorBrush(isPlaying
                    ? Color.FromArgb(255, 29, 185, 84)
                    : Color.FromArgb(255, 56, 189, 248));
            }
            if (_statusBadgeText != null)
            {
                _statusBadgeText.Text = isPlaying ? $"{appName} · 正在播放" : $"{appName} · 已连接";
            }

            if (!string.IsNullOrEmpty(title))
            {
                _currentTrackTitle = title;
                _currentTrackArtist = artist;
                _currentTrackAlbum = album;
                if (TrackTitleText != null) TrackTitleText.Text = title;
                if (_btnArtistLink != null) _btnArtistLink.Content = string.IsNullOrEmpty(artist) ? "未知歌手" : artist;
                if (_trackAlbumText != null) _trackAlbumText.Text = string.IsNullOrEmpty(album) ? "" : $"· 《{album}》";
                LyricsView?.LoadForTrack(title, artist, _convertToSimplified, album, _durationMs);
                if (trackChanged)
                {
                    NativeCore.spinora_l3_trigger_disc_swap_ceremony($"{title}-{artist}");
                    string activeLyric = LyricsView?.GetActiveLineText() ?? "";
                    NativeCore.spinora_l3_update_cd_back_inlay(title, artist, album, activeLyric, "HIGH FIDELITY 3D EDITION");
                }
            }
            if (PlayPauseBtn != null) PlayPauseBtn.Content = isPlaying ? "\uE769" : "\uE768";

            UpdateProgressUi();
            LyricsView?.UpdatePosition(_positionMs);
            if (Application.Current is App appInstance)
            {
                appInstance.UpdateIslandIfOpen(_currentTrackTitle, _currentTrackArtist, _isPlaying, _positionMs, _durationMs, TrackThumbImage?.Source, LyricsView?.GetActiveLineText() ?? "");
            }

            NativeCore.spinora_l3_set_playing(isPlaying);
            NativeCore.spinora_l2_set_power_state(isPlaying, false, 0);
            if (playStateChanged)
            {
                SyncMotionVideoPlaybackRate();
                SyncMvPlaybackWithMusic();
            }
            else if (_currentCarrierMode == 5 && !_mvOriginalAudioMode)
            {
                SyncMvPositionDrift();
            }

            if (!string.IsNullOrEmpty(thumb) && thumb.StartsWith("data:image"))
            {
                int mid = thumb.Length / 2;
                string sample = thumb.Length > 64
                    ? $"{thumb.Substring(thumb.Length - 24)}|{thumb.Substring(mid, 16)}"
                    : thumb;
                string thumbSignature = $"{_currentTrackTitle}|{_currentTrackArtist}|{thumb.Length}|{sample}";
                if (trackChanged || thumbSignature != _lastAppliedThumbHash)
                {
                    _lastAppliedThumbHash = thumbSignature;
                    _ = ApplyArtworkDataUrlAsync(thumb);
                }
            }
            else if (trackChanged && !string.IsNullOrWhiteSpace(_currentTrackTitle))
            {
                byte[]? cachedHd = TryGetCachedHdCoverBytes(_currentTrackTitle, _currentTrackArtist, _currentTrackAlbum);
                if (cachedHd != null)
                {
                    string dataUrl = "data:image/jpeg;base64," + Convert.ToBase64String(cachedHd);
                    _ = ApplyArtworkDataUrlAsync(dataUrl, isHdUpgrade: true);
                }
                else
                {
                    string hdKey = $"{_currentTrackTitle}|{_currentTrackArtist}";
                    if (hdKey != _hdArtworkTrackKey)
                    {
                        _hdArtworkTrackKey = hdKey;
                        _ = TryUpgradeHdArtworkAsync(_currentTrackTitle, _currentTrackArtist, _currentTrackAlbum, null, hdKey);
                    }
                }
            }
        }
        catch { }
        finally
        {
            _isPollingSmtc = false;
        }
    }

    private string _hdArtworkTrackKey = "";
    private byte[]? _lastArtworkBytes;
    private string _lastCassetteBackSig = "";
    private bool _isRenderingCassetteBack;
    private CancellationTokenSource? _hdUpgradeCts;

    // Shared HTTP/2 pooled HttpClient: avoids repeated DNS + TCP + TLS handshakes on every track change!
    private static readonly System.Net.Http.HttpClient SharedCoverHttp = CreateSharedCoverHttpClient();
    private static readonly object HdCacheLock = new();
    private static readonly Dictionary<string, byte[]> HdCoverMemCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly LinkedList<string> HdCoverMemLru = new();

    private static System.Net.Http.HttpClient CreateSharedCoverHttpClient()
    {
        var handler = new System.Net.Http.SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(3),
            MaxConnectionsPerServer = 8,
            EnableMultipleHttp2Connections = true,
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(3),
        };
        var client = new System.Net.Http.HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(4.5),
            DefaultRequestVersion = System.Net.HttpVersion.Version20,
            DefaultVersionPolicy = System.Net.Http.HttpVersionPolicy.RequestVersionOrLower,
        };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36");
        return client;
    }

    private static string BuildCoverCacheKey(string title, string artist, string album)
    {
        string raw = $"{title.Trim().ToLowerInvariant()}|{artist.Trim().ToLowerInvariant()}|{album.Trim().ToLowerInvariant()}";
        byte[] hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash)[..24].ToLowerInvariant();
    }

    private static byte[]? TryGetCachedHdCoverBytes(string title, string artist, string album)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        string key = BuildCoverCacheKey(title, artist, album);
        lock (HdCacheLock)
        {
            if (HdCoverMemCache.TryGetValue(key, out var memBytes))
            {
                return memBytes;
            }
        }
        try
        {
            string dir = AtriumGlassSettings.GetEffectiveCoverCacheDir();
            string path = IoPath.Combine(dir, key + ".jpg");
            if (File.Exists(path))
            {
                byte[] diskBytes = File.ReadAllBytes(path);
                if (diskBytes.Length >= 8192)
                {
                    try { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); } catch { }
                    PutHdCoverMemCache(key, diskBytes);
                    return diskBytes;
                }
            }
        }
        catch { }
        return null;
    }

    private static void PutHdCoverMemCache(string key, byte[] bytes)
    {
        lock (HdCacheLock)
        {
            if (!HdCoverMemCache.ContainsKey(key))
            {
                HdCoverMemLru.AddLast(key);
                while (HdCoverMemLru.Count > 24 && HdCoverMemLru.First != null)
                {
                    string oldest = HdCoverMemLru.First.Value;
                    HdCoverMemLru.RemoveFirst();
                    HdCoverMemCache.Remove(oldest);
                }
            }
            HdCoverMemCache[key] = bytes;
        }
    }

    private static void SaveHdCoverToCache(string title, string artist, string album, byte[] bytes)
    {
        if (string.IsNullOrWhiteSpace(title) || bytes.Length < 8192) return;
        string key = BuildCoverCacheKey(title, artist, album);
        PutHdCoverMemCache(key, bytes);
        _ = Task.Run(() =>
        {
            try
            {
                string dir = AtriumGlassSettings.GetEffectiveCoverCacheDir();
                Directory.CreateDirectory(dir);
                string path = IoPath.Combine(dir, key + ".jpg");
                File.WriteAllBytes(path, bytes);

                // Background LRU disk pruning (keep <= 500 MB)
                var files = new DirectoryInfo(dir).GetFiles("*.jpg");
                long total = 0;
                foreach (var f in files) total += f.Length;
                if (total > 500L * 1024 * 1024)
                {
                    Array.Sort(files, (a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));
                    foreach (var f in files)
                    {
                        if (total <= 420L * 1024 * 1024) break;
                        long len = f.Length;
                        try { f.Delete(); total -= len; } catch { }
                    }
                }
            }
            catch { }
        });
    }

    private async Task ApplyArtworkDataUrlAsync(string dataUrl, bool isHdUpgrade = false)
    {
        int commaIdx = dataUrl.IndexOf(',');
        if (commaIdx < 0) return;
        byte[] imgBytes;
        try { imgBytes = Convert.FromBase64String(dataUrl[(commaIdx + 1)..]); }
        catch { return; }

        // Tier-1/2 Instant Cache Hit: if we already cached the 1400x1400 HD cover for this track,
        // render HD directly on Frame 1 with ZERO blurry phase and ZERO network latency!
        bool hitLocalHdCache = false;
        if (!isHdUpgrade && !string.IsNullOrWhiteSpace(_currentTrackTitle))
        {
            byte[]? cachedHd = TryGetCachedHdCoverBytes(_currentTrackTitle, _currentTrackArtist, _currentTrackAlbum);
            if (cachedHd != null)
            {
                imgBytes = cachedHd;
                hitLocalHdCache = true;
            }
        }

        _lastArtworkBytes = imgBytes;
        AtriumGlassSettings.SetLatestCoverBytes(imgBytes);

        try
        {
            bool shouldUpgradeHd = false;
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(imgBytes.AsBuffer());
            stream.Seek(0);

            var bmp = new BitmapImage();
            await bmp.SetSourceAsync(stream);
            if (TrackThumbImage != null) TrackThumbImage.Source = bmp;
            if (_ambientCoverBackdrop != null) _ambientCoverBackdrop.Source = bmp;

            stream.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(stream);
            using var decodedBmp = await decoder.GetSoftwareBitmapAsync();
            using var softwareBmp = SoftwareBitmap.Convert(decodedBmp, BitmapPixelFormat.Rgba8, BitmapAlphaMode.Premultiplied);
            byte[] rgba = new byte[softwareBmp.PixelWidth * softwareBmp.PixelHeight * 4];
            softwareBmp.CopyToBuffer(rgba.AsBuffer());

            // On silent HD upgrade, preserve existing extracted palette so UI colors/lyrics NEVER flash or shift!
            var extracted = isHdUpgrade
                ? _currentPalette
                : ColorExtractor.ExtractFromRgba(rgba, (int)softwareBmp.PixelWidth, (int)softwareBmp.PixelHeight);

            // Build seamless right-feathered HD 1:1 cover (uses silent 220ms double-buffer micro-crossfade on HD upgrade!)
            stream.Seek(0);
            var (decodedSrcSide, exactWin2dEdgeBg) = await ApplyDynamicCoverAndMirrorGlowAsync(stream, bmp, extracted.IsUniformEdgeCover, silentCrossfade: isHdUpgrade);
            shouldUpgradeHd = !hitLocalHdCache && decodedSrcSide > 0 && decodedSrcSide < 800;

            if (!isHdUpgrade)
            {
                Color uniformBg = exactWin2dEdgeBg ?? extracted.EdgeBackgroundColor;
                var cTop = extracted.IsUniformEdgeCover
                    ? uniformBg
                    : Color.FromArgb(255, extracted.AmbientTopLeft.R, extracted.AmbientTopLeft.G, extracted.AmbientTopLeft.B);
                var cMid = extracted.IsUniformEdgeCover
                    ? uniformBg
                    : Color.FromArgb(255, extracted.AmbientCenter.R, extracted.AmbientCenter.G, extracted.AmbientCenter.B);
                var cBot = extracted.IsUniformEdgeCover
                    ? uniformBg
                    : Color.FromArgb(255, extracted.AmbientBottomRight.R, extracted.AmbientBottomRight.G, extracted.AmbientBottomRight.B);

                if (_ambientStop1 != null) _ambientStop1.Color = cTop;
                if (_ambientStop2 != null) _ambientStop2.Color = cMid;
                if (_ambientStop3 != null) _ambientStop3.Color = cBot;

                if (_dynBridgeStop0 != null) _dynBridgeStop0.Color = Color.FromArgb(0, cMid.R, cMid.G, cMid.B);
                if (_dynBridgeStop1 != null) _dynBridgeStop1.Color = Color.FromArgb(140, cMid.R, cMid.G, cMid.B);
                if (_dynBridgeStop2 != null) _dynBridgeStop2.Color = Color.FromArgb(0, cBot.R, cBot.G, cBot.B);

                byte orbAlpha = extracted.IsUniformEdgeCover ? (byte)0 : (byte)148;
                if (_bokehOrbStop1 != null) _bokehOrbStop1.Color = Color.FromArgb(orbAlpha, extracted.Primary.R, extracted.Primary.G, extracted.Primary.B);
                if (_bokehOrbStop2 != null) _bokehOrbStop2.Color = Color.FromArgb(orbAlpha, extracted.Accent.R, extracted.Accent.G, extracted.Accent.B);
                AtriumGlassSettings.SetLatestCoverTint(extracted.GlassTint);
                PlayerCard?.UpdateTint(extracted.GlassTint);
                _currentPalette = extracted;
                SyncAtriumSceneState();
                ApplyAdaptiveForegroundTheme(extracted);
                _playlistsGallery?.UpdateVisualTheme(bmp, extracted);
                if (Application.Current is App appInst)
                {
                    appInst.UpdateIslandPalette(extracted);
                }
            }
            // Crisp 1024x1024 Win2D cubic + sharpen upscale for low-res SMTC covers (< 900px),
            // running BGRA->RGBA swizzle off UI thread to avoid GPU/audio DPC spikes!
            byte[] l3UploadRgba = rgba;
            uint l3UploadW = (uint)softwareBmp.PixelWidth;
            uint l3UploadH = (uint)softwareBmp.PixelHeight;
            if (softwareBmp.PixelWidth < 900 || softwareBmp.PixelHeight < 900)
            {
                try
                {
                    const int hdSide = 1024;
                    var w2d = CanvasDevice.GetSharedDevice();
                    stream.Seek(0);
                    using var rawCanvasBmp = await CanvasBitmap.LoadAsync(w2d, stream);
                    float rw = rawCanvasBmp.SizeInPixels.Width;
                    float rh = rawCanvasBmp.SizeInPixels.Height;
                    float rSide = Math.Min(rw, rh);
                    if (rSide > 0)
                    {
                        using var cubicTarget = new CanvasRenderTarget(w2d, hdSide, hdSide, 96f);
                        using (var cds = cubicTarget.CreateDrawingSession())
                        {
                            cds.Clear(Colors.Black);
                            cds.DrawImage(rawCanvasBmp, new Rect(0, 0, hdSide, hdSide), new Rect((rw - rSide) * 0.5f, (rh - rSide) * 0.5f, rSide, rSide), 1.0f, CanvasImageInterpolation.HighQualityCubic);
                        }
                        using var hdrClarity = new HighlightsAndShadowsEffect
                        {
                            Source = cubicTarget,
                            Highlights = 0.10f,
                            Shadows = 0.06f,
                            Clarity = 0.22f,
                            MaskBlurAmount = 1.4f,
                        };
                        using var sharp = new SharpenEffect { Source = hdrClarity, Amount = 0.56f, Threshold = 0.06f };
                        using var sat = new SaturationEffect { Source = sharp, Saturation = 1.06f };
                        using var hdTarget = new CanvasRenderTarget(w2d, hdSide, hdSide, 96f);
                        using (var hds = hdTarget.CreateDrawingSession())
                        {
                            hds.Clear(Colors.Black);
                            hds.DrawImage(sat);
                        }
                        byte[] hdBgra = hdTarget.GetPixelBytes();
                        byte[] hdRgba = await Task.Run(() =>
                        {
                            byte[] buf = new byte[hdBgra.Length];
                            for (int i = 0; i < hdBgra.Length; i += 4)
                            {
                                buf[i + 0] = hdBgra[i + 2];
                                buf[i + 1] = hdBgra[i + 1];
                                buf[i + 2] = hdBgra[i + 0];
                                buf[i + 3] = 255;
                            }
                            return buf;
                        });
                        l3UploadRgba = hdRgba;
                        l3UploadW = hdSide;
                        l3UploadH = hdSide;
                    }
                }
                catch { }
            }
            unsafe
            {
                fixed (byte* ptr = l3UploadRgba)
                {
                    NativeCore.ConsumeUtf8(NativeCore.spinora_l3_set_artwork_rgba(ptr, l3UploadW, l3UploadH));
                }
            }
            NativeCore.spinora_l2_set_power_state(_isPlaying, false, 2);
            if (_dx12Initialized)
            {
                RenderStageFrame(0.016f);
            }
            // Visually-verified 1400x1400 HD upgrade + Apple Music/TIDAL Motion Video Cover trigger
            if (!isHdUpgrade && !string.IsNullOrWhiteSpace(_currentTrackTitle))
            {
                byte[] smtcFp = ComputeRgbFingerprint16x16(rgba, (int)softwareBmp.PixelWidth, (int)softwareBmp.PixelHeight);
                _latestSmtcFp16 = smtcFp;
                string hdKey = $"{_currentTrackTitle}|{_currentTrackArtist}";
                if (shouldUpgradeHd && hdKey != _hdArtworkTrackKey)
                {
                    _hdArtworkTrackKey = hdKey;
                    await TryUpgradeHdArtworkAsync(_currentTrackTitle, _currentTrackArtist, _currentTrackAlbum, smtcFp, hdKey);
                }
                if (_currentCarrierMode == 4)
                {
                    _ = TryLoadMotionVideoCoverAsync(_currentTrackTitle, _currentTrackArtist, _currentTrackAlbum, smtcFp);
                }
                else if (_currentCarrierMode == 5)
                {
                    _ = TryLoadMvForCurrentTrackAsync(forceRefresh: false);
                }
            }
        }
        catch (Exception ex)
        {
            NativeCore.spinora_l0_log("WARN", "UI::ColorExtractor", $"ApplyArtworkDataUrlAsync failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Renders a crisp 1280x640 (exact 2:1) Cassette Back Card using Spinora's Unified Dynamic Cover Mode:
    /// Left 640x640 = 1:1 HD Album Cover seamlessly feather-bridged into Right 640x640 Dynamic Cover Backdrop
    /// + iteratively measured Adaptive Featured Lyrics (strictly <= 2 lines per sentence so 1 line never wraps into 5!).
    /// </summary>
    private async Task RefreshCassetteBackCardAsync()
    {
        if (_isRenderingCassetteBack || _lastArtworkBytes == null || _lastArtworkBytes.Length < 64) return;
        _isRenderingCassetteBack = true;
        try
        {
            const int cardW = 1280;
            const int cardH = 640;
            const int sq = 640;

            var device = CanvasDevice.GetSharedDevice();
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(_lastArtworkBytes.AsBuffer());
            stream.Seek(0);
            using var srcBmp = await CanvasBitmap.LoadAsync(device, stream);
            float srcW = srcBmp.SizeInPixels.Width;
            float srcH = srcBmp.SizeInPixels.Height;
            if (srcW <= 0 || srcH <= 0) return;

            float side = Math.Min(srcW, srcH);
            var srcRect = new Rect((srcW - side) * 0.5f, (srcH - side) * 0.5f, side, side);
            var sqRect = new Rect(0, 0, sq, sq);

            // 1. Render 640x640 Left 1:1 Cover
            byte[] leftBgra;
            using (var leftTarget = new CanvasRenderTarget(device, sq, sq, 96f))
            {
                using (var ds = leftTarget.CreateDrawingSession())
                {
                    ds.Clear(Colors.Black);
                    ds.DrawImage(srcBmp, sqRect, srcRect, 1.0f, CanvasImageInterpolation.HighQualityCubic);
                }
                leftBgra = leftTarget.GetPixelBytes();
            }

            // 2. Build Unified 1280x640 Dynamic Cover Mode Backdrop (Oklab 6-Category Perceptual Engine)
            byte[] cardBgra = new byte[cardW * cardH * 4];
            var cardAnalysis = PerceptualBackdropEngine.AnalyzeBgra(leftBgra, sq, sq);
            if (cardAnalysis.UseSolidBackdrop)
            {
                Color bg = cardAnalysis.PrimaryBg;
                for (int i = 0; i < cardBgra.Length; i += 4)
                {
                    cardBgra[i + 0] = bg.B;
                    cardBgra[i + 1] = bg.G;
                    cardBgra[i + 2] = bg.R;
                    cardBgra[i + 3] = 255;
                }
                int taperStart = (int)(sq * cardAnalysis.FeatherStartRatio);
                int taperSpan = Math.Max(1, sq - taperStart);
                for (int y = 0; y < sq; y++)
                {
                    int sRow = y * sq * 4;
                    int dRow = y * cardW * 4;
                    for (int x = 0; x < sq; x++)
                    {
                        int sIdx = sRow + x * 4;
                        int dIdx = dRow + x * 4;
                        if (x < taperStart)
                        {
                            cardBgra[dIdx + 0] = leftBgra[sIdx + 0];
                            cardBgra[dIdx + 1] = leftBgra[sIdx + 1];
                            cardBgra[dIdx + 2] = leftBgra[sIdx + 2];
                            cardBgra[dIdx + 3] = 255;
                        }
                        else
                        {
                            double t = (double)(x - taperStart) / taperSpan;
                            double wSrc = 0.5 * (1.0 + Math.Cos(Math.PI * t));
                            double wBg = 1.0 - wSrc;
                            cardBgra[dIdx + 0] = (byte)Math.Round(leftBgra[sIdx + 0] * wSrc + bg.B * wBg);
                            cardBgra[dIdx + 1] = (byte)Math.Round(leftBgra[sIdx + 1] * wSrc + bg.G * wBg);
                            cardBgra[dIdx + 2] = (byte)Math.Round(leftBgra[sIdx + 2] * wSrc + bg.R * wBg);
                            cardBgra[dIdx + 3] = 255;
                        }
                    }
                }
            }
            else
            {
                using var edgeCol = new CanvasRenderTarget(device, 1, sq, 96f);
                using var mirrorSrc = new CanvasRenderTarget(device, sq, sq, 96f);
                using var glowTarget = new CanvasRenderTarget(device, sq, sq, 96f);
                using var bgTarget = new CanvasRenderTarget(device, cardW, cardH, 96f);
                // Compress strictly the outermost 1.4% edge into a 1px vertical column so inner boxes can NEVER be stretched horizontally!
                var edgeStripRect = new Rect(srcRect.X + side * 0.985, srcRect.Y, Math.Max(2.0, side * 0.014), side);
                using (var ds = edgeCol.CreateDrawingSession())
                {
                    ds.Clear(cardAnalysis.PrimaryBg);
                    ds.DrawImage(srcBmp, new Rect(0, 0, 1, sq), edgeStripRect, 1.0f, CanvasImageInterpolation.Linear);
                }
                using (var ds = mirrorSrc.CreateDrawingSession())
                {
                    ds.Clear(cardAnalysis.PrimaryBg);
                    ds.DrawImage(edgeCol, sqRect, new Rect(0, 0, 1, sq), 1.0f, CanvasImageInterpolation.Linear);
                }
                using var blur = new GaussianBlurEffect { Source = mirrorSrc, BlurAmount = 32f, BorderMode = EffectBorderMode.Hard };
                using (var ds = glowTarget.CreateDrawingSession())
                {
                    ds.Clear(cardAnalysis.PrimaryBg);
                    ds.DrawImage(blur);
                }
                int mirrorStartX = (int)(sq * cardAnalysis.FeatherStartRatio);
                using (var ds = bgTarget.CreateDrawingSession())
                {
                    ds.Clear(cardAnalysis.PrimaryBg);
                    ds.DrawImage(glowTarget, new Rect(mirrorStartX, 0, cardW - mirrorStartX, cardH), sqRect, 1.0f, CanvasImageInterpolation.HighQualityCubic);
                }
                cardBgra = bgTarget.GetPixelBytes();

                int featherSpan = Math.Max(1, sq - mirrorStartX);
                for (int y = 0; y < sq; y++)
                {
                    int sRow = y * sq * 4;
                    int dRow = y * cardW * 4;
                    for (int x = 0; x < sq; x++)
                    {
                        int sIdx = sRow + x * 4;
                        int dIdx = dRow + x * 4;
                        if (x < mirrorStartX)
                        {
                            cardBgra[dIdx + 0] = leftBgra[sIdx + 0];
                            cardBgra[dIdx + 1] = leftBgra[sIdx + 1];
                            cardBgra[dIdx + 2] = leftBgra[sIdx + 2];
                            cardBgra[dIdx + 3] = 255;
                        }
                        else
                        {
                            double t = (double)(x - mirrorStartX) / featherSpan;
                            double wSrc = 0.5 * (1.0 + Math.Cos(Math.PI * t));
                            double wDst = 1.0 - wSrc;
                            cardBgra[dIdx + 0] = (byte)Math.Round(leftBgra[sIdx + 0] * wSrc + cardBgra[dIdx + 0] * wDst);
                            cardBgra[dIdx + 1] = (byte)Math.Round(leftBgra[sIdx + 1] * wSrc + cardBgra[dIdx + 1] * wDst);
                            cardBgra[dIdx + 2] = (byte)Math.Round(leftBgra[sIdx + 2] * wSrc + cardBgra[dIdx + 2] * wDst);
                            cardBgra[dIdx + 3] = 255;
                        }
                    }
                }
            }

            // 3. Measure right-panel luminance for high-contrast adaptive text palette
            double lumSum = 0.0;
            int lumSamples = 0;
            for (int y = 96; y < cardH - 96; y += 16)
            {
                for (int x = sq + 48; x < cardW - 48; x += 16)
                {
                    int idx = (y * cardW + x) * 4;
                    double r = cardBgra[idx + 2] / 255.0;
                    double g = cardBgra[idx + 1] / 255.0;
                    double b = cardBgra[idx + 0] / 255.0;
                    lumSum += 0.2126 * r + 0.7152 * g + 0.0722 * b;
                    lumSamples++;
                }
            }
            bool lightRight = lumSamples > 0 && (lumSum / lumSamples) > 0.56;
            Color activeCol = lightRight ? Color.FromArgb(248, 18, 22, 32) : Color.FromArgb(252, 255, 255, 255);
            Color dimCol = lightRight ? Color.FromArgb(158, 30, 36, 48) : Color.FromArgb(165, 232, 240, 252);
            Color metaCol = lightRight ? Color.FromArgb(132, 42, 50, 64) : Color.FromArgb(142, 206, 218, 236);

            // 4. Gather Featured Lyrics & Solve Adaptive Font Size (`<= 2` lines per sentence, NEVER 5 lines!)
            var entries = LyricsView?.GetFeaturedLyricEntries(3) ?? new List<(string Text, bool IsActive)>();
            if (entries.Count == 0)
            {
                string tTitle = string.IsNullOrWhiteSpace(_currentTrackTitle) ? "Spinora Hi-Fi" : _currentTrackTitle;
                string tArt = string.IsNullOrWhiteSpace(_currentTrackArtist) ? "精选音乐时刻" : _currentTrackArtist;
                entries.Add((tTitle, true));
                entries.Add((tArt, false));
            }

            const float textX = sq + 44f;
            const float availW = cardW - textX - 44f; // 552 px wide right panel!
            const float availH = 420f;
            float chosenFont = 16f;

            for (float candidate = 36f; candidate >= 15f; candidate -= 1.5f)
            {
                bool fitsAll = true;
                float totalH = 0f;
                foreach (var (txt, isAct) in entries)
                {
                    float fs = isAct ? candidate : Math.Max(14f, candidate * 0.86f);
                    using var fmt = new Microsoft.Graphics.Canvas.Text.CanvasTextFormat
                    {
                        FontFamily = "Microsoft YaHei UI",
                        FontSize = fs,
                        FontWeight = isAct ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.SemiBold,
                        WordWrapping = Microsoft.Graphics.Canvas.Text.CanvasWordWrapping.Wrap
                    };
                    using var layout = new Microsoft.Graphics.Canvas.Text.CanvasTextLayout(device, txt, fmt, availW, 1000f);
                    int maxAllowedLines = txt.Length <= 15 ? 1 : 2;
                    if (layout.LineCount > maxAllowedLines)
                    {
                        fitsAll = false;
                        break;
                    }
                    totalH += (float)layout.LayoutBounds.Height + candidate * 0.55f;
                }
                if (fitsAll && totalH <= availH)
                {
                    chosenFont = candidate;
                    break;
                }
            }

            // 5. Composite Unified Backdrop + Adaptive Featured Lyrics + Subtle Track Caption onto Final Target
            using var finalTarget = new CanvasRenderTarget(device, cardW, cardH, 96f);
            using (var bgBmp = CanvasBitmap.CreateFromBytes(device, cardBgra, cardW, cardH, Windows.Graphics.DirectX.DirectXPixelFormat.B8G8R8A8UIntNormalized))
            using (var ds = finalTarget.CreateDrawingSession())
            {
                ds.DrawImage(bgBmp);
                if (!lightRight)
                {
                    // Subtle readability vignette on very bright hotspots while preserving Dynamic Cover aesthetic
                    ds.FillRectangle(new Rect(sq, 0, cardW - sq, cardH), Color.FromArgb(24, 6, 10, 18));
                }

                // Measure final layouts for exact vertical centering
                var measured = new List<(Microsoft.Graphics.Canvas.Text.CanvasTextLayout Layout, bool IsActive, float Height)>();
                float blockH = 0f;
                float gap = chosenFont * 0.52f;
                try
                {
                    foreach (var (txt, isAct) in entries)
                    {
                        float fs = isAct ? chosenFont : Math.Max(14f, chosenFont * 0.86f);
                        using var fmt = new Microsoft.Graphics.Canvas.Text.CanvasTextFormat
                        {
                            FontFamily = "Microsoft YaHei UI",
                            FontSize = fs,
                            FontWeight = isAct ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.SemiBold,
                            WordWrapping = Microsoft.Graphics.Canvas.Text.CanvasWordWrapping.Wrap
                        };
                        var layout = new Microsoft.Graphics.Canvas.Text.CanvasTextLayout(device, txt, fmt, availW, 1000f);
                        float lh = (float)layout.LayoutBounds.Height;
                        measured.Add((layout, isAct, lh));
                        blockH += lh;
                    }
                    if (measured.Count > 1) blockH += gap * (measured.Count - 1);

                    float curY = (cardH - blockH) * 0.48f;
                    foreach (var (layout, isAct, lh) in measured)
                    {
                        ds.DrawTextLayout(layout, textX, curY, isAct ? activeCol : dimCol);
                        curY += lh + gap;
                    }
                }
                finally
                {
                    foreach (var item in measured) item.Layout.Dispose();
                }

                // Clean single-line song/artist footer signature
                if (!string.IsNullOrWhiteSpace(_currentTrackTitle))
                {
                    string metaLine = string.IsNullOrWhiteSpace(_currentTrackArtist)
                        ? _currentTrackTitle
                        : $"{_currentTrackTitle} · {_currentTrackArtist}";
                    using var metaFmt = new Microsoft.Graphics.Canvas.Text.CanvasTextFormat
                    {
                        FontFamily = "Microsoft YaHei UI",
                        FontSize = 16f,
                        FontWeight = Microsoft.UI.Text.FontWeights.Medium,
                        WordWrapping = Microsoft.Graphics.Canvas.Text.CanvasWordWrapping.NoWrap,
                        TrimmingGranularity = Microsoft.Graphics.Canvas.Text.CanvasTextTrimmingGranularity.Character,
                        TrimmingSign = Microsoft.Graphics.Canvas.Text.CanvasTrimmingSign.Ellipsis
                    };
                    using var metaLayout = new Microsoft.Graphics.Canvas.Text.CanvasTextLayout(device, metaLine, metaFmt, availW, 30f);
                    ds.DrawTextLayout(metaLayout, textX, cardH - 54f, metaCol);
                }
            }

            byte[] outBgra = finalTarget.GetPixelBytes();
            byte[] outRgba = new byte[outBgra.Length];
            for (int i = 0; i < outBgra.Length; i += 4)
            {
                outRgba[i + 0] = outBgra[i + 2];
                outRgba[i + 1] = outBgra[i + 1];
                outRgba[i + 2] = outBgra[i + 0];
                outRgba[i + 3] = 255;
            }
            unsafe
            {
                fixed (byte* pRgba = outRgba)
                {
                    NativeCore.spinora_l3_set_cassette_back_rgba(pRgba, (uint)cardW, (uint)cardH);
                }
            }
        }
        catch { }
        finally
        {
            _isRenderingCassetteBack = false;
        }
    }

    private static byte[] ComputeRgbFingerprint16x16(byte[] rgba, int width, int height)
    {
        const int N = 16;
        byte[] fp = new byte[N * N * 3];
        if (width <= 0 || height <= 0 || rgba.Length < width * height * 4) return fp;

        int side = Math.Min(width, height);
        int ox = (width - side) / 2;
        int oy = (height - side) / 2;
        for (int gy = 0; gy < N; gy++)
        {
            int y0 = oy + (gy * side) / N;
            int y1 = Math.Max(y0 + 1, oy + ((gy + 1) * side) / N);
            for (int gx = 0; gx < N; gx++)
            {
                int x0 = ox + (gx * side) / N;
                int x1 = Math.Max(x0 + 1, ox + ((gx + 1) * side) / N);
                long sr = 0, sg = 0, sb = 0, cnt = 0;
                for (int y = y0; y < y1; y++)
                {
                    int rowBase = y * width * 4;
                    for (int x = x0; x < x1; x++)
                    {
                        int idx = rowBase + x * 4;
                        sr += rgba[idx + 0];
                        sg += rgba[idx + 1];
                        sb += rgba[idx + 2];
                        cnt++;
                    }
                }
                if (cnt > 0)
                {
                    int o = (gy * N + gx) * 3;
                    fp[o + 0] = (byte)(sr / cnt);
                    fp[o + 1] = (byte)(sg / cnt);
                    fp[o + 2] = (byte)(sb / cnt);
                }
            }
        }
        return fp;
    }

    private static async Task<(byte[] Rgba, int Width, int Height)?> DecodeImageBytesToRgbaAsync(byte[] imgBytes)
    {
        try
        {
            using var ras = new InMemoryRandomAccessStream();
            await ras.WriteAsync(imgBytes.AsBuffer());
            ras.Seek(0);
            var dec = await BitmapDecoder.CreateAsync(ras);
            // CRITICAL: Always decode in native WIC format first, then convert to Rgba8!
            // Direct GetSoftwareBitmapAsync(Rgba8, Premultiplied) throws WINCODEC_ERR_UNSUPPORTEDPIXELFORMAT on JPEGs!
            using var nativeBmp = await dec.GetSoftwareBitmapAsync();
            using var rgbaBmp = SoftwareBitmap.Convert(nativeBmp, BitmapPixelFormat.Rgba8, BitmapAlphaMode.Premultiplied);
            byte[] rgba = new byte[rgbaBmp.PixelWidth * rgbaBmp.PixelHeight * 4];
            rgbaBmp.CopyToBuffer(rgba.AsBuffer());
            return (rgba, rgbaBmp.PixelWidth, rgbaBmp.PixelHeight);
        }
        catch
        {
            return null;
        }
    }

    private static (double Mae, double Corr) ComputeFingerprintSimilarity(byte[] fpA, byte[] fpB)
    {
        int len = Math.Min(fpA.Length, fpB.Length);
        if (len == 0) return (255.0, 0.0);
        double sumAbs = 0.0, sumA = 0.0, sumB = 0.0;
        for (int i = 0; i < len; i++)
        {
            double a = fpA[i], b = fpB[i];
            sumAbs += Math.Abs(a - b);
            sumA += a;
            sumB += b;
        }
        double mae = sumAbs / len;
        double meanA = sumA / len;
        double meanB = sumB / len;
        double num = 0.0, denA = 0.0, denB = 0.0;
        for (int i = 0; i < len; i++)
        {
            double da = fpA[i] - meanA;
            double db = fpB[i] - meanB;
            num += da * db;
            denA += da * da;
            denB += db * db;
        }
        double corr = (denA > 1e-6 && denB > 1e-6) ? num / Math.Sqrt(denA * denB) : (mae < 18.0 ? 1.0 : 0.0);
        return (mae, corr);
    }

    private static bool IsSameCoverVisual(double mae, double corr) =>
        mae <= 26.0 || (mae <= 42.0 && corr >= 0.84);

    private static string CleanCoverQueryTitle(string raw)
    {
        string s = raw.Trim();
        foreach (var (open, close) in new[] { ('(', ')'), ('[', ']'), ('（', '）'), ('【', '】') })
        {
            while (true)
            {
                int i = s.IndexOf(open);
                if (i < 0) break;
                int j = s.IndexOf(close, i);
                if (j < 0) break;
                string inner = s.Substring(i, j - i + 1).ToLowerInvariant();
                if (inner.Contains("feat") || inner.Contains("ft.") || inner.Contains("remaster") ||
                    inner.Contains("live") || inner.Contains("version") || inner.Contains("edition") ||
                    inner.Contains("deluxe") || inner.Contains("mix") || inner.Contains("radio") ||
                    inner.Contains("official") || inner.Contains("ost") || inner.Contains("explicit"))
                {
                    s = (s[..i].TrimEnd() + " " + s[(j + 1)..].TrimStart()).Trim();
                }
                else break;
            }
        }
        int dash = s.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 1)
        {
            string tail = s[(dash + 3)..].ToLowerInvariant();
            if (tail.Contains("remaster") || tail.Contains("live") || tail.Contains("mix") || tail.Contains("version") || tail.Contains("edit"))
                s = s[..dash].Trim();
        }
        return string.IsNullOrWhiteSpace(s) ? raw.Trim() : s;
    }

    private static string CleanCoverQueryArtist(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Contains("未知")) return "";
        foreach (char sep in new[] { '/', ',', '、', '&', '·' })
        {
            int idx = raw.IndexOf(sep);
            if (idx > 0) return raw[..idx].Trim();
        }
        return raw.Trim();
    }

    private async Task TryUpgradeHdArtworkAsync(string title, string artist, string album, byte[]? smtcFp, string expectedKey)
    {
        _hdUpgradeCts?.Cancel();
        var cts = new CancellationTokenSource();
        _hdUpgradeCts = cts;
        var ct = cts.Token;

        try
        {
            string cleanTitle = CleanCoverQueryTitle(title);
            string cleanArtist = CleanCoverQueryArtist(artist);
            string qMain = Uri.EscapeDataString($"{cleanTitle} {cleanArtist}".Trim());
            string qAlbum = !string.IsNullOrWhiteSpace(album)
                ? Uri.EscapeDataString($"{cleanTitle} {cleanArtist} {album}".Trim())
                : "";

            // 1. Fire iTunes CN/US/JP/TW, NetEase, QQ Music, and Deezer IN PARALLEL
            async Task<List<(string SmallUrl, string HdUrl)>> SearchItunesAsync(string query, string country)
            {
                var list = new List<(string, string)>();
                if (string.IsNullOrEmpty(query)) return list;
                try
                {
                    using var resp = await SharedCoverHttp.GetAsync(
                        $"https://itunes.apple.com/search?term={query}&country={country}&entity=song&limit=4", ct);
                    if (!resp.IsSuccessStatusCode) return list;
                    string json = await resp.Content.ReadAsStringAsync(ct);
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("results", out var results))
                    {
                        foreach (var item in results.EnumerateArray())
                        {
                            string artUrl = item.TryGetProperty("artworkUrl100", out var au) ? au.GetString() ?? "" : "";
                            if (!string.IsNullOrEmpty(artUrl))
                                list.Add((artUrl, artUrl.Replace("100x100bb", "1400x1400bb")));
                        }
                    }
                }
                catch { }
                return list;
            }

            async Task<List<(string SmallUrl, string HdUrl)>> SearchNetEaseAsync(string query)
            {
                var list = new List<(string, string)>();
                try
                {
                    using var req = new System.Net.Http.HttpRequestMessage(
                        System.Net.Http.HttpMethod.Get,
                        $"https://music.163.com/api/cloudsearch/pc?s={query}&type=1&limit=4");
                    req.Headers.TryAddWithoutValidation("Referer", "https://music.163.com/");
                    using var resp = await SharedCoverHttp.SendAsync(req, ct);
                    if (!resp.IsSuccessStatusCode) return list;
                    string neJson = await resp.Content.ReadAsStringAsync(ct);
                    using var doc = JsonDocument.Parse(neJson);
                    if (doc.RootElement.TryGetProperty("result", out var rEl) && rEl.TryGetProperty("songs", out var songsEl))
                    {
                        foreach (var s in songsEl.EnumerateArray())
                        {
                            if (s.TryGetProperty("al", out var alEl) && alEl.TryGetProperty("picUrl", out var picEl))
                            {
                                string pic = picEl.GetString() ?? "";
                                if (!string.IsNullOrEmpty(pic))
                                    list.Add(($"{pic}?param=160y160", $"{pic}?param=1400y1400"));
                            }
                        }
                    }
                }
                catch { }
                return list;
            }

            async Task<List<(string SmallUrl, string HdUrl)>> SearchQqMusicAsync(string query)
            {
                var list = new List<(string, string)>();
                try
                {
                    using var req = new System.Net.Http.HttpRequestMessage(
                        System.Net.Http.HttpMethod.Get,
                        $"https://c.y.qq.com/soso/fcgi-bin/client_search_cp?p=1&n=4&w={query}&format=json");
                    req.Headers.TryAddWithoutValidation("Referer", "https://y.qq.com/");
                    using var resp = await SharedCoverHttp.SendAsync(req, ct);
                    if (!resp.IsSuccessStatusCode) return list;
                    string qqJson = await resp.Content.ReadAsStringAsync(ct);
                    using var doc = JsonDocument.Parse(qqJson);
                    if (doc.RootElement.TryGetProperty("data", out var dEl)
                        && dEl.TryGetProperty("song", out var sEl)
                        && sEl.TryGetProperty("list", out var arr))
                    {
                        foreach (var item in arr.EnumerateArray())
                        {
                            string mid = item.TryGetProperty("albummid", out var mEl) ? mEl.GetString() ?? "" : "";
                            if (!string.IsNullOrWhiteSpace(mid))
                            {
                                list.Add((
                                    $"https://y.qq.com/music/photo_new/T002R150x150M000{mid}.jpg",
                                    $"https://y.qq.com/music/photo_new/T002R800x800M000{mid}.jpg"));
                            }
                        }
                    }
                }
                catch { }
                return list;
            }

            async Task<List<(string SmallUrl, string HdUrl)>> SearchDeezerAsync(string query)
            {
                var list = new List<(string, string)>();
                try
                {
                    using var resp = await SharedCoverHttp.GetAsync($"https://api.deezer.com/search?q={query}&limit=3", ct);
                    if (!resp.IsSuccessStatusCode) return list;
                    string dzJson = await resp.Content.ReadAsStringAsync(ct);
                    using var doc = JsonDocument.Parse(dzJson);
                    if (doc.RootElement.TryGetProperty("data", out var arr))
                    {
                        foreach (var item in arr.EnumerateArray())
                        {
                            if (item.TryGetProperty("album", out var al))
                            {
                                string small = al.TryGetProperty("cover_medium", out var cm) ? cm.GetString() ?? "" : "";
                                string xl = al.TryGetProperty("cover_xl", out var cx) ? cx.GetString() ?? "" : "";
                                if (!string.IsNullOrEmpty(xl))
                                    list.Add((string.IsNullOrEmpty(small) ? xl : small, xl));
                            }
                        }
                    }
                }
                catch { }
                return list;
            }

            var searchTasks = new List<Task<List<(string SmallUrl, string HdUrl)>>>
            {
                SearchItunesAsync(qMain, "CN"),
                SearchItunesAsync(qMain, "US"),
                SearchItunesAsync(qMain, "JP"),
                SearchItunesAsync(qMain, "TW"),
                SearchNetEaseAsync(qMain),
                SearchQqMusicAsync(qMain),
                SearchDeezerAsync(qMain),
            };
            if (!string.IsNullOrEmpty(qAlbum))
            {
                searchTasks.Add(SearchItunesAsync(qAlbum, "US"));
            }

            var searchResults = await Task.WhenAll(searchTasks);
            if (ct.IsCancellationRequested || $"{_currentTrackTitle}|{_currentTrackArtist}" != expectedKey) return;

            // Round-robin merge across all sources up to 14 candidates so no single source starves others
            var candidates = new List<(string SmallUrl, string HdUrl)>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int round = 0; round < 4 && candidates.Count < 14; round++)
            {
                foreach (var batch in searchResults)
                {
                    if (round < batch.Count && seen.Add(batch[round].HdUrl))
                    {
                        candidates.Add(batch[round]);
                        if (candidates.Count >= 14) break;
                    }
                }
            }
            if (candidates.Count == 0) return;

            string bestHdUrl = "";
            double bestMae = double.MaxValue;
            double bestCorr = 0.0;

            if (smtcFp != null && smtcFp.Length > 0)
            {
                // 2. Verify candidate small thumbnails IN PARALLEL against SMTC fingerprint
                using var verifyCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var verifyTasks = candidates.Select(async cand =>
                {
                    try
                    {
                        byte[] smallBytes = await SharedCoverHttp.GetByteArrayAsync(cand.SmallUrl, verifyCts.Token);
                        if (smallBytes.Length < 512) return (cand.HdUrl, 255.0, 0.0);
                        var decoded = await DecodeImageBytesToRgbaAsync(smallBytes);
                        if (decoded is not { } img) return (cand.HdUrl, 255.0, 0.0);
                        byte[] candFp = ComputeRgbFingerprint16x16(img.Rgba, img.Width, img.Height);
                        var (mae, corr) = ComputeFingerprintSimilarity(smtcFp, candFp);
                        if (mae <= 14.0 && corr >= 0.94)
                        {
                            verifyCts.Cancel();
                        }
                        return (cand.HdUrl, mae, corr);
                    }
                    catch
                    {
                        return (cand.HdUrl, 255.0, 0.0);
                    }
                }).ToArray();

                var verified = await Task.WhenAll(verifyTasks);
                if (ct.IsCancellationRequested || $"{_currentTrackTitle}|{_currentTrackArtist}" != expectedKey) return;

                foreach (var (hdUrl, mae, corr) in verified)
                {
                    if (IsSameCoverVisual(mae, corr) && (mae < bestMae || (Math.Abs(mae - bestMae) < 3.0 && corr > bestCorr)))
                    {
                        bestMae = mae;
                        bestCorr = corr;
                        bestHdUrl = hdUrl;
                    }
                }
            }

            // Fallback: if SMTC had no cover OR Single-vs-Album cover differed visually, take first valid HD candidate
            if (string.IsNullOrEmpty(bestHdUrl))
            {
                bestHdUrl = candidates[0].HdUrl;
            }

            byte[] hdBytes = await SharedCoverHttp.GetByteArrayAsync(bestHdUrl, ct);
            if (hdBytes.Length < 8192) return;
            if (ct.IsCancellationRequested || $"{_currentTrackTitle}|{_currentTrackArtist}" != expectedKey) return;

            SaveHdCoverToCache(title, artist, album, hdBytes);
            NativeCore.spinora_l0_log("INFO", "UI::HdCover", $"Upgraded & cached HD cover ({hdBytes.Length / 1024}KB, MAE={bestMae:F1}, r={bestCorr:F2}) for {title}");

            string dataUrl = "data:image/jpeg;base64," + Convert.ToBase64String(hdBytes);
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!ct.IsCancellationRequested && $"{_currentTrackTitle}|{_currentTrackArtist}" == expectedKey)
                {
                    _ = ApplyArtworkDataUrlAsync(dataUrl, isHdUpgrade: smtcFp != null);
                }
            });
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    // ============================================================================
    // Apple Music (HLS .m3u8) & TIDAL (.mp4) Zero-Copy Hardware Video Cover Engine
    // ============================================================================

    private Windows.Media.Playback.MediaPlayer EnsureMotionVideoPlayer()
    {
        if (_motionVideoPlayer != null) return _motionVideoPlayer;
        var mp = new Windows.Media.Playback.MediaPlayer
        {
            IsMuted = true,
            Volume = 0.0,
            IsLoopingEnabled = true,
            AutoPlay = true,
            RealTimePlayback = false,
            // FrameServer mode:
            // 1. Eliminates MediaPlayerElement's opaque black SwapChain airspace (ZERO black flash on load/switch!)
            // 2. Streams real hardware-decoded frames directly into Win2D CanvasImageSource AND Rust LiquidGlass GPU backdrop!
            IsVideoFrameServerEnabled = true,
        };
        // CRITICAL: Disable SMTC CommandManager so Spinora's background video NEVER hijacks Windows SMTC or Spotify!
        mp.CommandManager.IsEnabled = false;
        mp.MediaOpened += (_, _) =>
        {
            DispatcherQueue.TryEnqueue(SyncMotionVideoPlaybackRate);
        };
        // CRITICAL: Windows HLS AdaptiveMediaSource + IsLoopingEnabled can fire MediaEnded & stall on loop boundary!
        mp.MediaEnded += (sender, _) =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_currentCarrierMode != 4 || sender != _motionVideoPlayer) return;
                try
                {
                    sender.PlaybackSession.Position = TimeSpan.Zero;
                    sender.Play();
                }
                catch { }
            });
        };
        mp.VideoFrameAvailable += OnMotionVideoFrameAvailable;
        mp.MediaFailed += (_, _) =>
        {
            DispatcherQueue.TryEnqueue(HideMotionVideoOverlay);
        };
        _motionVideoPlayer = mp;

        if (_motionVideoWatchdogTimer == null)
        {
            _motionVideoWatchdogTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            _motionVideoWatchdogTimer.Tick += (_, _) => CheckMotionVideoWatchdog();
            _motionVideoWatchdogTimer.Start();
        }
        return mp;
    }

    private void CheckMotionVideoWatchdog()
    {
        if (_currentCarrierMode != 4 || !_motionVideoActive || _motionVideoPlayer == null) return;
        long lastTick = Volatile.Read(ref _lastMotionVideoFrameTick);
        if (lastTick == 0) return;
        double stalledSec = (Stopwatch.GetTimestamp() - lastTick) / (double)Stopwatch.Frequency;
        if (stalledSec < 2.0) return;

        try
        {
            var session = _motionVideoPlayer.PlaybackSession;
            // Drain any pending frame in FrameServer first (edge-triggered wake-up!)
            Interlocked.Exchange(ref _motionVideoHasUnreadFrame, 1);
            ScheduleMotionVideoDrain(_motionVideoPlayer);

            if (session.PlaybackState == Windows.Media.Playback.MediaPlaybackState.Paused
                || session.PlaybackState == Windows.Media.Playback.MediaPlaybackState.None)
            {
                if (session.NaturalDuration > TimeSpan.Zero && session.Position >= session.NaturalDuration - TimeSpan.FromMilliseconds(200))
                {
                    session.Position = TimeSpan.Zero;
                }
                _motionVideoPlayer.Play();
            }
            else if (stalledSec >= 3.5 && session.NaturalDuration > TimeSpan.Zero)
            {
                session.Position = TimeSpan.Zero;
                _motionVideoPlayer.Play();
            }
        }
        catch { }
    }

    private void OnMotionVideoFrameAvailable(Windows.Media.Playback.MediaPlayer sender, object args)
    {
        // CRITICAL: WinRT FrameServer VideoFrameAvailable is EDGE-TRIGGERED!
        // Dropping a notification without draining via CopyFrameToVideoSurface permanently stalls Media Foundation!
        Interlocked.Exchange(ref _motionVideoHasUnreadFrame, 1);
        ScheduleMotionVideoDrain(sender);
    }

    private void ScheduleMotionVideoDrain(Windows.Media.Playback.MediaPlayer sender)
    {
        if (Interlocked.Exchange(ref _motionVideoFramePending, 1) != 0) return;
        if (!DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                while (Interlocked.Exchange(ref _motionVideoHasUnreadFrame, 0) != 0)
                {
                    RenderNextMotionVideoFrame(sender);
                }
            }
            catch { }
            finally
            {
                Interlocked.Exchange(ref _motionVideoFramePending, 0);
                // Re-check race: if a new frame arrived right before releasing pending, schedule one more drain!
                if (Volatile.Read(ref _motionVideoHasUnreadFrame) != 0)
                {
                    ScheduleMotionVideoDrain(sender);
                }
            }
        }))
        {
            Interlocked.Exchange(ref _motionVideoFramePending, 0);
        }
    }

    private bool _motionVideoAllowedToRender;

    private void RenderNextMotionVideoFrame(Windows.Media.Playback.MediaPlayer mp)
    {
        if (!_motionVideoAllowedToRender || _currentCarrierMode != 4 || mp != _motionVideoPlayer || _dynamicCoverVideoHost == null || _dynamicCoverVideoImage == null)
        {
            return;
        }

        uint natW = mp.PlaybackSession.NaturalVideoWidth;
        uint natH = mp.PlaybackSession.NaturalVideoHeight;
        if (natW < 16 || natH < 16) return;

        var device = CanvasDevice.GetSharedDevice();
        if (_motionVideoFrameRt == null || _motionVideoFrameRt.SizeInPixels.Width != natW || _motionVideoFrameRt.SizeInPixels.Height != natH)
        {
            _motionVideoFrameRt?.Dispose();
            _motionVideoFrameRt = new CanvasRenderTarget(device, natW, natH, 96f);
            _motionVideoImageSource = new CanvasImageSource(device, natW, natH, 96f);
            if (_motionVideoRevealed)
            {
                _dynamicCoverVideoImage.Source = _motionVideoImageSource;
            }
        }

        mp.CopyFrameToVideoSurface(_motionVideoFrameRt);
        Volatile.Write(ref _lastMotionVideoFrameTick, Stopwatch.GetTimestamp());

        // Keep 480px HighQualityCubic refraction for crisp Liquid Glass edges while throttling uploads to ~30fps
        int glassMax = 480;
        int gw, gh;
        if (natW >= natH)
        {
            gw = Math.Min((int)natW, glassMax);
            gh = Math.Max(16, (int)Math.Round(gw * (double)natH / natW));
        }
        else
        {
            gh = Math.Min((int)natH, glassMax);
            gw = Math.Max(16, (int)Math.Round(gh * (double)natW / natH));
        }
        gw = (gw + 1) & ~1;
        gh = (gh + 1) & ~1;

        if (_motionVideoGlassRt == null || _motionVideoGlassRt.SizeInPixels.Width != (uint)gw || _motionVideoGlassRt.SizeInPixels.Height != (uint)gh)
        {
            _motionVideoGlassRt?.Dispose();
            _motionVideoGlassRt = new CanvasRenderTarget(device, gw, gh, 96f);
        }

        if (_motionVideoEnhancedRt == null || _motionVideoEnhancedRt.SizeInPixels.Width != natW || _motionVideoEnhancedRt.SizeInPixels.Height != natH)
        {
            _motionVideoEnhancedRt?.Dispose();
            _motionVideoEnhancedRt = new CanvasRenderTarget(device, natW, natH, 96f);
        }

        // Single-Pipeline Post-Processing: render enhanced frame ONCE so Display, Oklab Backdrop, and Liquid Glass
        // all read the EXACT same colors & brightness (zero HighlightsAndShadows color mismatch!).
        using (var dsEnh = _motionVideoEnhancedRt.CreateDrawingSession())
        {
            dsEnh.Clear(Colors.Black);
            using var hdrClarity = new HighlightsAndShadowsEffect
            {
                Source = _motionVideoFrameRt,
                Highlights = 0.14f,
                Shadows = 0.08f,
                Clarity = 0.24f,
                MaskBlurAmount = 1.6f,
            };
            using var sharpFx = new SharpenEffect
            {
                Source = hdrClarity,
                Amount = 0.72f,
                Threshold = 0.08f,
            };
            using var satFx = new SaturationEffect
            {
                Source = sharpFx,
                Saturation = 1.08f,
            };
            dsEnh.DrawImage(satFx);
        }

        long nowTick = Stopwatch.GetTimestamp();
        bool needRevealCheck = !_motionVideoRevealed;
        double sinceUploadMs = (nowTick - _lastMotionVideoGlassUploadTick) * 1000.0 / Stopwatch.Frequency;
        bool shouldUploadGlass = needRevealCheck || sinceUploadMs >= 33.0;

        byte[]? glassBgra = null;
        if (shouldUploadGlass)
        {
            using (var dsGlass = _motionVideoGlassRt.CreateDrawingSession())
            {
                dsGlass.Clear(Colors.Black);
                dsGlass.DrawImage(_motionVideoEnhancedRt, new Rect(0, 0, gw, gh), new Rect(0, 0, natW, natH), 1.0f, CanvasImageInterpolation.HighQualityCubic);
            }
            glassBgra = _motionVideoGlassRt.GetPixelBytes();

            // Skip all-black lead-in frames before revealing so there is ZERO black flash!
            if (needRevealCheck && _motionVideoBlackSkipCount < 25)
            {
                int maxLuma = 0;
                int[] sx = { gw / 4, gw / 2, (gw * 3) / 4, gw / 4, (gw * 3) / 4 };
                int[] sy = { gh / 4, gh / 2, gh / 4, (gh * 3) / 4, (gh * 3) / 4 };
                for (int k = 0; k < 5; k++)
                {
                    int idx = (sy[k] * gw + sx[k]) * 4;
                    if (idx + 2 < glassBgra.Length)
                    {
                        int sum = glassBgra[idx] + glassBgra[idx + 1] + glassBgra[idx + 2];
                        if (sum > maxLuma) maxLuma = sum;
                    }
                }
                if (maxLuma < 14)
                {
                    _motionVideoBlackSkipCount++;
                    return;
                }
            }
        }

        if (_motionVideoImageSource != null)
        {
            using var ds = _motionVideoImageSource.CreateDrawingSession(Colors.Transparent);
            ds.DrawImage(_motionVideoEnhancedRt);
        }

        if (!_motionVideoRevealed)
        {
            _motionVideoRevealed = true;
            _motionVideoActive = true;
            _motionVideoRevealStartTick = nowTick;
            _dynamicCoverVideoImage.Source = _motionVideoImageSource;
            SyncMotionVideoPlaybackRate();
            if (RootGrid != null)
            {
                double sq = Math.Max(220.0, RootGrid.ActualHeight);
                UpdateMotionVideoViewportLayout(RootGrid.ActualWidth, RootGrid.ActualHeight, sq);
            }
            _dynamicCoverVideoHost.Opacity = 0;
            _dynamicCoverVideoHost.Visibility = Visibility.Visible;
            if (_dynamicCoverVideoSeamOverlay != null) _dynamicCoverVideoSeamOverlay.Visibility = Visibility.Visible;
            FadeElementOpacity(_dynamicCoverVideoHost, 1.0f, 380, fromZero: true);
            UpdateLiveMotionVideoSeamAndPalette(device, natW, natH, glassBgra, gw, gh, force: true);
        }
        else if (glassBgra != null)
        {
            UpdateLiveMotionVideoSeamAndPalette(device, natW, natH, glassBgra, gw, gh, force: false);
        }

        if (glassBgra != null)
        {
            _lastMotionVideoGlassUploadTick = nowTick;
            double winW = RootGrid != null && RootGrid.ActualWidth > 10 ? RootGrid.ActualWidth : 1280.0;
            double vidW = _dynamicCoverVideoHost.Width > 10 ? _dynamicCoverVideoHost.Width : Math.Min(RootGrid?.ActualHeight ?? 720.0, winW * 0.62);
            float widthFrac = (float)Math.Clamp(vidW / winW, 0.08, 1.0);
            float aspect = (float)natW / Math.Max(1.0f, natH);
            double revealElapsedMs = (nowTick - _motionVideoRevealStartTick) * 1000.0 / Stopwatch.Frequency;
            float glassAlpha = (float)Math.Clamp(revealElapsedMs / 380.0, 0.12, 1.0);
            unsafe
            {
                fixed (byte* pGlass = glassBgra)
                {
                    NativeCore.spinora_glass_upload_motion_video_bgra(pGlass, (uint)gw, (uint)gh, widthFrac, aspect, glassAlpha);
                }
            }
        }
    }

    private CanvasRenderTarget? _motionVideoEnhancedRt;
    private CanvasImageSource? _motionVideoSeamSource;
    private CanvasRenderTarget? _motionVideoEdgeColRt;
    private CanvasRenderTarget? _motionVideoRightStripRt;
    private long _lastMotionSeamUpdateTick;
    private bool? _lastMotionVideoIsLightRight;

    /// <summary>
    /// Synthesizes a live, zero-delta color-matched right-side lyrics backdrop directly from the post-processed
    /// enhanced video frame (_motionVideoEnhancedRt), using either exact Oklab solid fill or 1px vertical edge
    /// column extension (never stretching inner boxes horizontally!).
    /// </summary>
    private void UpdateLiveMotionVideoSeamAndPalette(
        CanvasDevice device, uint natW, uint natH, byte[]? glassBgra, int gw, int gh, bool force)
    {
        var sampleRt = _motionVideoEnhancedRt ?? _motionVideoFrameRt;
        if (_dynamicCoverVideoSeamOverlay == null || sampleRt == null) return;
        long now = Stopwatch.GetTimestamp();
        if (!force && (now - _lastMotionSeamUpdateTick) * 1000.0 / Stopwatch.Frequency < 100.0) return;
        _lastMotionSeamUpdateTick = now;

        const int seamW = 640;
        const int seamH = 360;
        if (_motionVideoSeamSource == null)
            _motionVideoSeamSource = new CanvasImageSource(device, seamW, seamH, 96f);
        if (_motionVideoEdgeColRt == null)
            _motionVideoEdgeColRt = new CanvasRenderTarget(device, 1, seamH, 96f);
        if (_motionVideoRightStripRt == null)
            _motionVideoRightStripRt = new CanvasRenderTarget(device, seamW, seamH, 96f);

        double winW = RootGrid != null && RootGrid.ActualWidth > 10 ? RootGrid.ActualWidth : 1280.0;
        double vidW = _dynamicCoverVideoHost != null
            ? (_dynamicCoverVideoHost.ActualWidth > 10 ? _dynamicCoverVideoHost.ActualWidth : _dynamicCoverVideoHost.Width)
            : Math.Min(RootGrid?.ActualHeight ?? 720.0, winW * 0.62);
        if (double.IsNaN(vidW) || vidW <= 10) vidW = Math.Min(RootGrid?.ActualHeight ?? 720.0, winW * 0.62);
        float splitFrac = (float)Math.Clamp(vidW / winW, 0.25, 0.75);

        // 1. Oklab 6-Category Perceptual Backdrop Analysis + Zero-Lag First Frame Sync
        if (force) _videoBackdropSmoother.Reset();
        var rawAnalysis = (glassBgra != null && gw >= 16 && gh >= 16)
            ? PerceptualBackdropEngine.AnalyzeBgra(glassBgra, gw, gh)
            : new BackdropAnalysis(BackdropCategory.DarkMoodyCover, Colors.Black, Colors.Black, Colors.Black, Colors.Black, 0.92f, false, false, 0.1f);
        var analysis = force ? rawAnalysis : _videoBackdropSmoother.Smooth(rawAnalysis, 0.12f);

        if (!analysis.UseSolidBackdrop)
        {
            // Compress strictly the outermost 1.3% edge into a 1px vertical column so inner portrait boxes
            // can NEVER be stretched horizontally into a white vertical band!
            float stripX = natW * 0.985f;
            float stripW = Math.Max(2f, natW - stripX);
            using (var cds = _motionVideoEdgeColRt.CreateDrawingSession())
            {
                cds.Clear(analysis.PrimaryBg);
                cds.DrawImage(sampleRt, new Rect(0, 0, 1, seamH), new Rect(stripX, 0, stripW, natH), 1.0f, CanvasImageInterpolation.Linear);
            }
            using (var rds = _motionVideoRightStripRt.CreateDrawingSession())
            {
                rds.Clear(analysis.PrimaryBg);
                rds.DrawImage(_motionVideoEdgeColRt, new Rect(0, 0, seamW, seamH), new Rect(0, 0, 1, seamH), 1.0f, CanvasImageInterpolation.Linear);
            }
        }

        // 2. Ultra-compact raised-cosine feather (5%~10% edge only) + ZERO black scrim on light/mid covers (ΔE = 0!)
        using (var ds = _motionVideoSeamSource.CreateDrawingSession(Colors.Transparent))
        {
            float featherEnd = Math.Clamp(splitFrac - 0.002f, 0.20f, 0.80f);
            float featherStart = Math.Clamp(splitFrac * analysis.FeatherStartRatio, 0.12f, featherEnd - 0.020f);
            float span = Math.Max(0.001f, featherEnd - featherStart);

            using var maskBrush = new Microsoft.Graphics.Canvas.Brushes.CanvasLinearGradientBrush(device, new[]
            {
                new Microsoft.Graphics.Canvas.Brushes.CanvasGradientStop { Position = 0.0f, Color = Color.FromArgb(0, 255, 255, 255) },
                new Microsoft.Graphics.Canvas.Brushes.CanvasGradientStop { Position = featherStart, Color = Color.FromArgb(0, 255, 255, 255) },
                new Microsoft.Graphics.Canvas.Brushes.CanvasGradientStop { Position = featherStart + span * 0.17f, Color = Color.FromArgb(16, 255, 255, 255) },
                new Microsoft.Graphics.Canvas.Brushes.CanvasGradientStop { Position = featherStart + span * 0.33f, Color = Color.FromArgb(64, 255, 255, 255) },
                new Microsoft.Graphics.Canvas.Brushes.CanvasGradientStop { Position = featherStart + span * 0.50f, Color = Color.FromArgb(128, 255, 255, 255) },
                new Microsoft.Graphics.Canvas.Brushes.CanvasGradientStop { Position = featherStart + span * 0.67f, Color = Color.FromArgb(192, 255, 255, 255) },
                new Microsoft.Graphics.Canvas.Brushes.CanvasGradientStop { Position = featherStart + span * 0.83f, Color = Color.FromArgb(239, 255, 255, 255) },
                new Microsoft.Graphics.Canvas.Brushes.CanvasGradientStop { Position = featherEnd, Color = Color.FromArgb(255, 255, 255, 255) },
                new Microsoft.Graphics.Canvas.Brushes.CanvasGradientStop { Position = 1.0f, Color = Color.FromArgb(255, 255, 255, 255) },
            })
            {
                StartPoint = new Vector2(0, 0),
                EndPoint = new Vector2(seamW, 0),
            };

            using (ds.CreateLayer(maskBrush))
            {
                if (analysis.UseSolidBackdrop)
                {
                    // Exact ΔE = 0 solid background match (UniformPerimeter & StudioPortraitWall — ZERO darkening scrim!)
                    ds.FillRectangle(0, 0, seamW, seamH, analysis.PrimaryBg);
                }
                else
                {
                    using var blurFx = new GaussianBlurEffect
                    {
                        Source = _motionVideoRightStripRt,
                        BlurAmount = 36f,
                        BorderMode = EffectBorderMode.Hard,
                        Optimization = EffectOptimization.Speed,
                    };
                    ds.DrawImage(blurFx);

                    // For cluttered complex scenes, gently blend 3-anchor Oklab vertical gradient across the far right
                    if (analysis.Category == BackdropCategory.ComplexRichScene)
                    {
                        using var meshGrad = new Microsoft.Graphics.Canvas.Brushes.CanvasLinearGradientBrush(device, new[]
                        {
                            new Microsoft.Graphics.Canvas.Brushes.CanvasGradientStop { Position = 0.0f, Color = Color.FromArgb(115, analysis.TopBg.R, analysis.TopBg.G, analysis.TopBg.B) },
                            new Microsoft.Graphics.Canvas.Brushes.CanvasGradientStop { Position = 0.5f, Color = Color.FromArgb(125, analysis.MidBg.R, analysis.MidBg.G, analysis.MidBg.B) },
                            new Microsoft.Graphics.Canvas.Brushes.CanvasGradientStop { Position = 1.0f, Color = Color.FromArgb(115, analysis.BottomBg.R, analysis.BottomBg.G, analysis.BottomBg.B) },
                        })
                        {
                            StartPoint = new Vector2(0, 0),
                            EndPoint = new Vector2(0, seamH),
                        };
                        ds.FillRectangle(0, 0, seamW, seamH, meshGrad);
                    }
                }
            }
        }

        if (!ReferenceEquals(_dynamicCoverVideoSeamOverlay.Source, _motionVideoSeamSource))
        {
            _dynamicCoverVideoSeamOverlay.Source = _motionVideoSeamSource;
        }

        // 3. Dynamically match Lyrics text contrast directly to Oklab perceptual lightness
        bool isLightRight = analysis.IsLightBackdrop;
        if (_lastMotionVideoIsLightRight != isLightRight)
        {
            _lastMotionVideoIsLightRight = isLightRight;
            Color prim = isLightRight ? Color.FromArgb(255, 16, 20, 32) : Colors.White;
            Color sec = isLightRight ? Color.FromArgb(220, 28, 34, 48) : Color.FromArgb(232, 255, 255, 255);
            LyricsView?.UpdateAdaptiveTextPalette(isLightRight, prim, sec);
        }
    }

    private static void FadeElementOpacity(UIElement el, float targetOpacity, int durationMs, bool fromZero = false)
    {
        try
        {
            var vis = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(el);
            float startOp = fromZero ? 0.0f : vis.Opacity;
            // Set XAML Opacity BEFORE starting Composition animation so XAML does not overwrite Visual.Opacity and cancel the fade!
            el.Opacity = targetOpacity;
            vis.Opacity = startOp;
            var anim = vis.Compositor.CreateScalarKeyFrameAnimation();
            anim.Duration = TimeSpan.FromMilliseconds(durationMs);
            anim.InsertKeyFrame(0.0f, startOp);
            anim.InsertKeyFrame(1.0f, targetOpacity);
            vis.StartAnimation("Opacity", anim);
        }
        catch
        {
            el.Opacity = targetOpacity;
        }
    }

    private void SyncMotionVideoPlaybackRate()
    {
        if (_motionVideoPlayer == null || !_motionVideoActive) return;
        try
        {
            _motionVideoPlayer.PlaybackSession.PlaybackRate = 1.0;
        }
        catch { }
    }

    private void PauseMotionVideoForPowerSave()
    {
        if (_motionVideoPlayer == null) return;
        try
        {
            _motionVideoPlayer.Pause();
        }
        catch { }
    }

    private void HideMotionVideoOverlay()
    {
        _motionVideoAllowedToRender = false;
        _motionVideoActive = false;
        _motionVideoRevealed = false;
        _motionVideoBlackSkipCount = 0;
        _motionVideoStreamUrl = "";
        _motionVideoIsHls = false;
        _lastMotionVideoIsLightRight = null;
        if (_dynamicCoverVideoHost != null)
        {
            _dynamicCoverVideoHost.Opacity = 0;
            _dynamicCoverVideoHost.Visibility = Visibility.Collapsed;
        }
        if (_dynamicCoverVideoImage != null)
        {
            _dynamicCoverVideoImage.Source = null;
        }
        if (_dynamicCoverVideoSeamOverlay != null)
        {
            _dynamicCoverVideoSeamOverlay.Visibility = Visibility.Collapsed;
            _dynamicCoverVideoSeamOverlay.Source = null;
        }
        if (_motionVideoPlayer != null)
        {
            try
            {
                _motionVideoPlayer.Pause();
                _motionVideoPlayer.Source = null;
            }
            catch { }
        }
        unsafe
        {
            NativeCore.spinora_glass_upload_motion_video_bgra(null, 0, 0, 0f, 1f, 0f);
        }
    }

    private void UpdateMotionVideoViewportLayout(double winW, double winH, double squareSide)
    {
        if (_dynamicCoverVideoHost == null || _dynamicCoverVideoImage == null || winW <= 0 || winH <= 0) return;

        bool expandTall = AtriumGlassSettings.MotionCoverExpandTall && _motionVideoAspect == "3:4";
        if (expandTall)
        {
            double tallW = Math.Round(Math.Clamp(winH * 0.78, 220.0, winW * 0.56));
            _dynamicCoverVideoHost.Width = tallW;
            _dynamicCoverVideoImage.Stretch = Stretch.UniformToFill;
        }
        else
        {
            _dynamicCoverVideoHost.Width = Math.Min(squareSide, winW * 0.62);
            _dynamicCoverVideoImage.Stretch = Stretch.UniformToFill;
        }
    }

    private void OnMotionCoverSettingsChanged()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (AtriumGlassSettings.MotionCoverSource == "static_only")
            {
                _motionVideoCts?.Cancel();
                _motionVideoTrackKey = "";
                HideMotionVideoOverlay();
                return;
            }
            if (RootGrid != null)
            {
                UpdateMotionVideoViewportLayout(RootGrid.ActualWidth, RootGrid.ActualHeight, Math.Max(220.0, RootGrid.ActualHeight));
                _ = RefreshUnifiedDynamicCoverAsync();
            }
            if (_currentCarrierMode == 4 && !string.IsNullOrWhiteSpace(_currentTrackTitle))
            {
                _motionVideoTrackKey = ""; // Force re-resolve with new source preference
                _ = TryLoadMotionVideoCoverAsync(_currentTrackTitle, _currentTrackArtist, _currentTrackAlbum, _latestSmtcFp16);
            }
        });
    }

    private async Task TryLoadMotionVideoCoverAsync(string title, string artist, string album, byte[]? smtcFp, bool forceRefresh = false)
    {
        string sourcePref = AtriumGlassSettings.MotionCoverSource;
        if (sourcePref == "static_only" || _currentCarrierMode != 4 || string.IsNullOrWhiteSpace(title))
        {
            HideMotionVideoOverlay();
            return;
        }

        string trackKey = $"{sourcePref}|{title}|{artist}|{album}";
        if (!forceRefresh && trackKey == _motionVideoTrackKey && _motionVideoActive)
        {
            SyncMotionVideoPlaybackRate();
            return;
        }

        _motionVideoCts?.Cancel();
        var cts = new CancellationTokenSource();
        _motionVideoCts = cts;
        var ct = cts.Token;

        // Immediately hide previous song's video while static cover stays visible (zero black flash!)
        HideMotionVideoOverlay();

        try
        {
            // 0. True Local Cache-First Instant Playback (<5ms, zero network search, offline-ready!)
            if (!forceRefresh)
            {
                var cachedMotion = MediaCacheManager.TryGetCachedMotionVideo(title, artist, album);
                if (cachedMotion is { } cm)
                {
                    if (ct.IsCancellationRequested || _currentCarrierMode != 4) return;
                    var localSource = Windows.Media.Core.MediaSource.CreateFromUri(new Uri(cm.LocalMp4Path));
                    _motionVideoTrackKey = trackKey;
                    _motionVideoAspect = cm.Aspect;
                    _motionVideoStreamUrl = cm.LocalMp4Path;
                    _motionVideoIsHls = false;
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (ct.IsCancellationRequested || _currentCarrierMode != 4) return;
                        _motionVideoRevealed = false;
                        _motionVideoBlackSkipCount = 0;
                        _motionVideoAllowedToRender = true;
                        Volatile.Write(ref _lastMotionVideoFrameTick, Stopwatch.GetTimestamp());
                        var mp = EnsureMotionVideoPlayer();
                        var oldSrc = _motionVideoSource;
                        _motionAdaptiveSource = null;
                        _motionVideoSource = localSource;
                        mp.Source = localSource;
                        mp.Play();
                        try { oldSrc?.Dispose(); } catch { }
                    });
                    return;
                }
            }

            string queryPref = forceRefresh ? $"force:{sourcePref}" : sourcePref;
            string json = await Task.Run(() =>
                NativeCore.ConsumeUtf8(NativeCore.spinora_l1_resolve_motion_cover_json(title, artist, album, queryPref)), ct);
            if (ct.IsCancellationRequested || string.IsNullOrWhiteSpace(json)) return;

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("found", out var fProp) || !fProp.GetBoolean()) return;

            string streamUrl = root.TryGetProperty("stream_url", out var su) ? su.GetString() ?? "" : "";
            string posterUrl = root.TryGetProperty("poster_url", out var pu) ? pu.GetString() ?? "" : "";
            string aspect = root.TryGetProperty("aspect", out var ap) ? ap.GetString() ?? "1:1" : "1:1";
            bool isHls = root.TryGetProperty("is_hls", out var hl) && hl.GetBoolean();
            double matchConfidence = root.TryGetProperty("match_confidence", out var mc) ? mc.GetDouble() : 0.85;
            if (string.IsNullOrWhiteSpace(streamUrl)) return;

            // Silently cache remote HLS/MP4 stream locally via bundled ffmpeg (-c copy) for instant future offline plays
            MediaCacheManager.QueueBackgroundMotionCache(title, artist, album, streamUrl, aspect);

            // Smart Visual Fingerprint Gate:
            // Only enforce strict poster-similarity rejection on low-confidence fuzzy matches (< 0.80).
            // When Apple Music / TIDAL matched the exact song + primary artist (>= 0.80), NEVER reject official updated animated covers!
            if (matchConfidence < 0.80 && smtcFp != null && !string.IsNullOrWhiteSpace(posterUrl))
            {
                try
                {
                    byte[] pBytes = await SharedCoverHttp.GetByteArrayAsync(posterUrl, ct);
                    if (ct.IsCancellationRequested) return;
                    if (pBytes.Length >= 512)
                    {
                        var decoded = await DecodeImageBytesToRgbaAsync(pBytes);
                        if (decoded is { } pImg)
                        {
                            byte[] posterFp = ComputeRgbFingerprint16x16(pImg.Rgba, pImg.Width, pImg.Height);
                            var (mae, corr) = ComputeFingerprintSimilarity(smtcFp, posterFp);
                            if (!IsSameCoverVisual(mae, corr))
                            {
                                NativeCore.spinora_l0_log("INFO", "UI::MotionCover", $"Skipped low-confidence mismatched motion cover (conf={matchConfidence:F2}, MAE={mae:F1}, r={corr:F2}) for {title}");
                                return;
                            }
                        }
                    }
                }
                catch { }
            }

            if (ct.IsCancellationRequested || _currentCarrierMode != 4) return;

            Windows.Media.Core.MediaSource? mediaSource = null;
            Windows.Media.Streaming.Adaptive.AdaptiveMediaSource? adaptiveSrc = null;
            var uri = new Uri(streamUrl);
            if (isHls || streamUrl.Contains(".m3u8", StringComparison.OrdinalIgnoreCase))
            {
                var amsRes = await Windows.Media.Streaming.Adaptive.AdaptiveMediaSource.CreateFromUriAsync(uri);
                if (ct.IsCancellationRequested) return;
                if (amsRes.Status == Windows.Media.Streaming.Adaptive.AdaptiveMediaSourceCreationStatus.Success && amsRes.MediaSource != null)
                {
                    adaptiveSrc = amsRes.MediaSource;
                    mediaSource = Windows.Media.Core.MediaSource.CreateFromAdaptiveMediaSource(adaptiveSrc);
                }
                else
                {
                    mediaSource = Windows.Media.Core.MediaSource.CreateFromUri(uri);
                }
            }
            else
            {
                mediaSource = Windows.Media.Core.MediaSource.CreateFromUri(uri);
            }

            if (ct.IsCancellationRequested || mediaSource == null || _currentCarrierMode != 4) return;

            _motionVideoTrackKey = trackKey;
            _motionVideoAspect = aspect;
            _motionVideoStreamUrl = streamUrl;
            _motionVideoIsHls = isHls || streamUrl.Contains(".m3u8", StringComparison.OrdinalIgnoreCase);
            DispatcherQueue.TryEnqueue(() =>
            {
                if (ct.IsCancellationRequested || _currentCarrierMode != 4) return;
                _motionVideoRevealed = false;
                _motionVideoBlackSkipCount = 0;
                _motionVideoAllowedToRender = true;
                Volatile.Write(ref _lastMotionVideoFrameTick, Stopwatch.GetTimestamp());
                var mp = EnsureMotionVideoPlayer();
                var oldSrc = _motionVideoSource;
                _motionAdaptiveSource = adaptiveSrc;
                _motionVideoSource = mediaSource;
                mp.Source = mediaSource;
                mp.Play();
                try { oldSrc?.Dispose(); } catch { }
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            NativeCore.spinora_l0_log("WARN", "UI::MotionCover", $"Motion video load fallback to static: {ex.Message}");
        }
    }

    /// <summary>
    /// Robust outer-perimeter dominant-color detector (works on any W x H static cover or live dynamic video frame).
    /// Immune to album title text along top/bottom borders (e.g. Gorillaz Demon Days) because it clusters by RGB mode
    /// and verifies right-edge + perimeter inlier ratio rather than naive variance.
    /// </summary>
    private static bool TryDetectUniformOuterBorder(byte[] bgra, int w, int h, out Color uniformBg)
    {
        uniformBg = Colors.Black;
        if (bgra == null || w < 24 || h < 24 || bgra.Length < w * h * 4) return false;

        var hist = new int[4096];
        var samples = new List<(byte R, byte G, byte B, bool IsRight)>(256);

        void SampleStrip(double fx0, double fy0, double fx1, double fy1, bool isRight)
        {
            int x0 = Math.Clamp((int)(w * fx0), 1, Math.Max(1, w - 2));
            int y0 = Math.Clamp((int)(h * fy0), 1, Math.Max(1, h - 2));
            int x1 = Math.Clamp((int)(w * fx1), x0 + 1, w - 1);
            int y1 = Math.Clamp((int)(h * fy1), y0 + 1, h - 1);
            int stepX = Math.Max(1, (x1 - x0) / 10);
            int stepY = Math.Max(1, (y1 - y0) / 10);
            for (int y = y0; y < y1; y += stepY)
            {
                int row = y * w * 4;
                for (int x = x0; x < x1; x += stepX)
                {
                    int idx = row + x * 4;
                    byte b = bgra[idx + 0], g = bgra[idx + 1], r = bgra[idx + 2];
                    int bucket = ((r >> 4) << 8) | ((g >> 4) << 4) | (b >> 4);
                    hist[bucket]++;
                    samples.Add((r, g, b, isRight));
                }
            }
        }

        SampleStrip(0.962, 0.015, 0.992, 0.985, true);  // Outermost 3% Right
        SampleStrip(0.008, 0.015, 0.038, 0.985, false); // Outermost 3% Left
        SampleStrip(0.015, 0.008, 0.985, 0.038, false); // Outermost 3% Top
        SampleStrip(0.015, 0.962, 0.985, 0.992, false); // Outermost 3% Bottom

        if (samples.Count < 16) return false;

        int bestBucket = 0, bestCount = -1;
        for (int b = 0; b < 4096; b++)
        {
            if (hist[b] > bestCount) { bestCount = hist[b]; bestBucket = b; }
        }
        int seedR = ((bestBucket >> 8) & 15) * 16 + 8;
        int seedG = ((bestBucket >> 4) & 15) * 16 + 8;
        int seedB = (bestBucket & 15) * 16 + 8;

        long sr = 0, sg = 0, sb = 0;
        int inliers = 0, rightTotal = 0, rightInliers = 0;
        foreach (var s in samples)
        {
            int dist = Math.Abs(s.R - seedR) + Math.Abs(s.G - seedG) + Math.Abs(s.B - seedB);
            if (s.IsRight) rightTotal++;
            if (dist <= 44)
            {
                sr += s.R; sg += s.G; sb += s.B;
                inliers++;
                if (s.IsRight) rightInliers++;
            }
        }

        if (inliers == 0 || rightTotal == 0) return false;
        double rightRatio = (double)rightInliers / rightTotal;
        double perimRatio = (double)inliers / samples.Count;

        if (rightRatio >= 0.72 && perimRatio >= 0.60)
        {
            uniformBg = Color.FromArgb(255, (byte)(sr / inliers), (byte)(sg / inliers), (byte)(sb / inliers));
            return true;
        }
        return false;
    }

    private static bool HasUniformOuterPerimeter(byte[] bgra, int size)
        => TryDetectUniformOuterBorder(bgra, size, size, out _);

    private static Color SampleBandMeanColor(byte[] bgra, int size, double fx0, double fy0, double fx1, double fy1)
    {
        int x0 = Math.Clamp((int)(size * fx0), 0, size - 1);
        int y0 = Math.Clamp((int)(size * fy0), 0, size - 1);
        int x1 = Math.Clamp((int)(size * fx1), x0 + 1, size);
        int y1 = Math.Clamp((int)(size * fy1), y0 + 1, size);
        int stepX = Math.Max(1, (x1 - x0) / 10);
        int stepY = Math.Max(1, (y1 - y0) / 10);
        long sr = 0, sg = 0, sb = 0, n = 0;
        for (int y = y0; y < y1; y += stepY)
        {
            int row = y * size * 4;
            for (int x = x0; x < x1; x += stepX)
            {
                int idx = row + x * 4;
                sb += bgra[idx + 0]; sg += bgra[idx + 1]; sr += bgra[idx + 2];
                n++;
            }
        }
        if (n == 0) return Colors.Black;
        return Color.FromArgb(255, (byte)(sr / n), (byte)(sg / n), (byte)(sb / n));
    }

    private static Rect SelectCleanestEdgeStripRect(byte[] bgra, int size, double srcX, double srcY, double side)
    {
        // Sample strictly the outermost 6% perimeter strips so inner framed artwork or bright foreground
        // subjects never leak into the extended lyrics backdrop.
        double vRight = ComputeEdgeBandVariance(bgra, size, 0.94, 0.02, 0.99, 0.98) * 0.80;
        double vTop   = ComputeEdgeBandVariance(bgra, size, 0.02, 0.01, 0.98, 0.06);
        double vLeft  = ComputeEdgeBandVariance(bgra, size, 0.01, 0.02, 0.06, 0.98);
        double vBot   = ComputeEdgeBandVariance(bgra, size, 0.02, 0.94, 0.98, 0.99);

        double stripMin = Math.Max(6.0, side * 0.06);
        double best = vRight;
        int bestIdx = 0;
        if (vTop < best)  { best = vTop;  bestIdx = 1; }
        if (vLeft < best) { best = vLeft; bestIdx = 2; }
        if (vBot < best)  { bestIdx = 3; }

        return bestIdx switch
        {
            1 => new Rect(srcX, srcY + side * 0.01, side, stripMin),   // Top 6%
            2 => new Rect(srcX + side * 0.01, srcY, stripMin, side),   // Left 6%
            3 => new Rect(srcX, srcY + side * 0.93, side, stripMin),   // Bottom 6%
            _ => new Rect(srcX + side * 0.93, srcY, stripMin, side),   // Right 6%
        };
    }

    private static double ComputeEdgeBandVariance(byte[] bgra, int size, double fx0, double fy0, double fx1, double fy1)
    {
        if (bgra == null || size < 16 || bgra.Length < size * size * 4) return double.MaxValue;
        int x0 = Math.Clamp((int)(size * fx0), 0, size - 1);
        int y0 = Math.Clamp((int)(size * fy0), 0, size - 1);
        int x1 = Math.Clamp((int)(size * fx1), x0 + 1, size);
        int y1 = Math.Clamp((int)(size * fy1), y0 + 1, size);

        int stepX = Math.Max(1, (x1 - x0) / 14);
        int stepY = Math.Max(1, (y1 - y0) / 14);

        double sumR = 0, sumG = 0, sumB = 0;
        double sumR2 = 0, sumG2 = 0, sumB2 = 0;
        int n = 0;

        for (int y = y0; y < y1; y += stepY)
        {
            int row = y * size * 4;
            for (int x = x0; x < x1; x += stepX)
            {
                int idx = row + x * 4;
                double b = bgra[idx + 0];
                double g = bgra[idx + 1];
                double r = bgra[idx + 2];
                sumR += r; sumG += g; sumB += b;
                sumR2 += r * r; sumG2 += g * g; sumB2 += b * b;
                n++;
            }
        }
        if (n <= 1) return double.MaxValue;
        double varR = (sumR2 / n) - (sumR / n) * (sumR / n);
        double varG = (sumG2 / n) - (sumG / n) * (sumG / n);
        double varB = (sumB2 / n) - (sumB / n) * (sumB / n);
        return Math.Max(0.0, varR + varG + varB);
    }

    private static Color ExtractExactCornerModeFromBgra(byte[] bgra, int size)
    {
        var hist = new int[32 * 32 * 32];
        var samples = new List<(byte r, byte g, byte b)>(2048);
        int cornerBand = Math.Max(4, (int)(size * 0.10));
        int step = Math.Max(1, cornerBand / 16);

        void SampleRect(int x0, int y0, int x1, int y1)
        {
            for (int y = y0; y < y1; y += step)
            {
                int row = y * size * 4;
                for (int x = x0; x < x1; x += step)
                {
                    int idx = row + x * 4;
                    byte b = bgra[idx + 0];
                    byte g = bgra[idx + 1];
                    byte r = bgra[idx + 2];
                    int q = ((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3);
                    hist[q]++;
                    samples.Add((r, g, b));
                }
            }
        }

        SampleRect(0, 0, cornerBand, cornerBand);
        SampleRect(size - cornerBand, 0, size, cornerBand);
        SampleRect(0, size - cornerBand, cornerBand, size);
        SampleRect(size - cornerBand, size - cornerBand, size, size);

        int bestBucket = 0;
        int bestCount = -1;
        for (int i = 0; i < hist.Length; i++)
        {
            if (hist[i] > bestCount)
            {
                bestCount = hist[i];
                bestBucket = i;
            }
        }

        int modeR = ((bestBucket >> 10) << 3) + 4;
        int modeG = (((bestBucket >> 5) & 0x1F) << 3) + 4;
        int modeB = ((bestBucket & 0x1F) << 3) + 4;

        long sumR = 0, sumG = 0, sumB = 0;
        int count = 0;
        const int tightDistSq = 6 * 6;
        foreach (var s in samples)
        {
            int dr = s.r - modeR;
            int dg = s.g - modeG;
            int db = s.b - modeB;
            if (dr * dr + dg * dg + db * db <= tightDistSq)
            {
                sumR += s.r;
                sumG += s.g;
                sumB += s.b;
                count++;
            }
        }

        if (count == 0)
            return Color.FromArgb(255, (byte)modeR, (byte)modeG, (byte)modeB);

        return Color.FromArgb(
            255,
            (byte)Math.Round((double)sumR / count),
            (byte)Math.Round((double)sumG / count),
            (byte)Math.Round((double)sumB / count));
    }

    private async Task<(int srcSide, Color? exactEdgeBg)> ApplyDynamicCoverAndMirrorGlowAsync(
        IRandomAccessStream stream,
        BitmapImage fallbackBmp,
        bool isUniformEdgeCover,
        bool silentCrossfade = false)
    {
        try
        {
            var device = CanvasDevice.GetSharedDevice();
            using var srcBmp = await CanvasBitmap.LoadAsync(device, stream);
            float srcW = srcBmp.SizeInPixels.Width;
            float srcH = srcBmp.SizeInPixels.Height;
            if (srcW <= 0 || srcH <= 0)
            {
                if (_dynamicCoverUnifiedImage != null) _dynamicCoverUnifiedImage.Source = fallbackBmp;
                return (0, null);
            }

            double winW = RootGrid != null && RootGrid.ActualWidth > 0 ? RootGrid.ActualWidth : 1280.0;
            double winH = RootGrid != null && RootGrid.ActualHeight > 0 ? RootGrid.ActualHeight : 720.0;
            double squareSide = Math.Clamp(winH, 240.0, Math.Max(260.0, winW * 0.58));
            double aspect = Math.Clamp(winW / Math.Max(1.0, winH), 1.0, 2.8);
            _lastUnifiedAspect = aspect;

            float side = Math.Min(srcW, srcH);
            int canvasH = Math.Clamp((int)Math.Ceiling(Math.Max(side, 1080f)), 1080, 1440);
            int canvasW = Math.Clamp((int)Math.Round(canvasH * aspect), canvasH, 3200);
            int squarePx = Math.Clamp((int)Math.Round(canvasH * (squareSide / Math.Max(1.0, winH))), 240, canvasW);
            int yOff = Math.Max(0, (canvasH - squarePx) / 2);

            float sx = (srcW - side) * 0.5f;
            float sy = (srcH - side) * 0.5f;
            var srcRect = new Rect(sx, sy, side, side);
            var leftDstRect = new Rect(0, 0, squarePx, squarePx);

            // 1. Render HD 1:1 left cover into squarePx x squarePx
            byte[] leftBytes;
            using (var leftTarget = new CanvasRenderTarget(device, squarePx, squarePx, 96f))
            {
                if (side < 900f)
                {
                    using var upscaledTarget = new CanvasRenderTarget(device, squarePx, squarePx, 96f);
                    using (var uds = upscaledTarget.CreateDrawingSession())
                    {
                        uds.Clear(Colors.Transparent);
                        uds.DrawImage(srcBmp, leftDstRect, srcRect, 1.0f, CanvasImageInterpolation.HighQualityCubic);
                    }
                    using var sharpen = new SharpenEffect
                    {
                        Source = upscaledTarget,
                        Amount = 0.22f
                    };
                    using (var ds = leftTarget.CreateDrawingSession())
                    {
                        ds.Clear(Colors.Transparent);
                        ds.DrawImage(sharpen);
                    }
                }
                else
                {
                    using (var ds = leftTarget.CreateDrawingSession())
                    {
                        ds.Clear(Colors.Transparent);
                        ds.DrawImage(srcBmp, leftDstRect, srcRect, 1.0f, CanvasImageInterpolation.HighQualityCubic);
                    }
                }
                leftBytes = leftTarget.GetPixelBytes();
            }

            byte[] unifiedBytes = new byte[canvasW * canvasH * 4];
            byte[] videoSeamOverlayBytes = new byte[canvasW * canvasH * 4];
            Color? exactEdgeBg = null;

            bool expandTallNow = AtriumGlassSettings.MotionCoverExpandTall && _motionVideoAspect == "3:4";
            int videoRightEdgePx = expandTallNow
                ? Math.Clamp((int)Math.Round(canvasH * 0.78), 120, (int)(canvasW * 0.56))
                : Math.Min(squarePx, (int)(canvasW * 0.62));

            var staticAnalysis = PerceptualBackdropEngine.AnalyzeBgra(leftBytes, squarePx, squarePx);
            bool detectedUniform = staticAnalysis.UseSolidBackdrop;
            Color detectedUnifiedBg = staticAnalysis.PrimaryBg;
            if (!detectedUniform && isUniformEdgeCover)
            {
                detectedUniform = true;
                detectedUnifiedBg = ExtractExactCornerModeFromBgra(leftBytes, squarePx);
            }

            // Ultra-tight transition feather driven by Oklab category (5%~10% edge only — never obscures artwork!)
            int videoFeatherStartPx = (int)Math.Round(videoRightEdgePx * staticAnalysis.FeatherStartRatio);
            int videoFeatherSpanPx = Math.Max(1, videoRightEdgePx - videoFeatherStartPx);

            if (detectedUniform)
            {
                Color bg = detectedUnifiedBg;
                exactEdgeBg = bg;
                for (int i = 0; i < unifiedBytes.Length; i += 4)
                {
                    unifiedBytes[i + 0] = bg.B;
                    unifiedBytes[i + 1] = bg.G;
                    unifiedBytes[i + 2] = bg.R;
                    unifiedBytes[i + 3] = 255;
                }

                // Build premultiplied raised-cosine video seam overlay (0% alpha on left video -> 100% exact uniform bg on right)
                for (int y = 0; y < canvasH; y++)
                {
                    int rowBase = y * canvasW * 4;
                    for (int x = videoFeatherStartPx; x < canvasW; x++)
                    {
                        int dIdx = rowBase + x * 4;
                        double alpha = x >= videoRightEdgePx
                            ? 1.0
                            : 0.5 * (1.0 - Math.Cos(Math.PI * (x - videoFeatherStartPx) / videoFeatherSpanPx));
                        videoSeamOverlayBytes[dIdx + 0] = (byte)Math.Round(bg.B * alpha);
                        videoSeamOverlayBytes[dIdx + 1] = (byte)Math.Round(bg.G * alpha);
                        videoSeamOverlayBytes[dIdx + 2] = (byte)Math.Round(bg.R * alpha);
                        videoSeamOverlayBytes[dIdx + 3] = (byte)Math.Round(255.0 * alpha);
                    }
                }

                int taperStart = (int)(squarePx * staticAnalysis.FeatherStartRatio);
                int taperSpan = Math.Max(1, squarePx - taperStart);
                for (int y = 0; y < squarePx && (y + yOff) < canvasH; y++)
                {
                    int srcRow = y * squarePx * 4;
                    int dstRow = (y + yOff) * canvasW * 4;
                    for (int x = 0; x < squarePx; x++)
                    {
                        int sIdx = srcRow + x * 4;
                        int dIdx = dstRow + x * 4;
                        if (x < taperStart)
                        {
                            unifiedBytes[dIdx + 0] = leftBytes[sIdx + 0];
                            unifiedBytes[dIdx + 1] = leftBytes[sIdx + 1];
                            unifiedBytes[dIdx + 2] = leftBytes[sIdx + 2];
                            unifiedBytes[dIdx + 3] = 255;
                        }
                        else
                        {
                            double t = (double)(x - taperStart) / taperSpan;
                            double wSrc = 0.5 * (1.0 + Math.Cos(Math.PI * t));
                            double wBg = 1.0 - wSrc;
                            unifiedBytes[dIdx + 0] = (byte)Math.Round(leftBytes[sIdx + 0] * wSrc + bg.B * wBg);
                            unifiedBytes[dIdx + 1] = (byte)Math.Round(leftBytes[sIdx + 1] * wSrc + bg.G * wBg);
                            unifiedBytes[dIdx + 2] = (byte)Math.Round(leftBytes[sIdx + 2] * wSrc + bg.R * wBg);
                            unifiedBytes[dIdx + 3] = 255;
                        }
                    }
                }
            }
            else
            {
                // 2. Full-bleed edge extension: compress strictly the outermost 1.4% edge into a 1px vertical column
                //    so inner boxes can NEVER be magnified horizontally into a white vertical band!
                const int glowSize = 640;
                var glowDstRect = new Rect(0, 0, glowSize, glowSize);
                var edgeStripRect = new Rect(sx + side * 0.985, sy, Math.Max(2.0, side * 0.014), side);
                using var edgeCol = new CanvasRenderTarget(device, 1, glowSize, 96f);
                using var mirrorSrc = new CanvasRenderTarget(device, glowSize, glowSize, 96f);
                using var glowTarget = new CanvasRenderTarget(device, glowSize, glowSize, 96f);
                using var unifiedTarget = new CanvasRenderTarget(device, canvasW, canvasH, 96f);

                using (var ds = edgeCol.CreateDrawingSession())
                {
                    ds.Clear(staticAnalysis.PrimaryBg);
                    ds.DrawImage(srcBmp, new Rect(0, 0, 1, glowSize), edgeStripRect, 1.0f, CanvasImageInterpolation.Linear);
                }
                using (var ds = mirrorSrc.CreateDrawingSession())
                {
                    ds.Clear(staticAnalysis.PrimaryBg);
                    ds.DrawImage(edgeCol, glowDstRect, new Rect(0, 0, 1, glowSize), 1.0f, CanvasImageInterpolation.Linear);
                }

                using var blur = new GaussianBlurEffect
                {
                    Source = mirrorSrc,
                    BlurAmount = 32f,
                    BorderMode = EffectBorderMode.Hard
                };
                using var sat = new SaturationEffect
                {
                    Source = blur,
                    Saturation = 0.94f
                };
                using var softLuminous = new ColorMatrixEffect
                {
                    Source = sat,
                    ColorMatrix = new Matrix5x4
                    {
                        M11 = 1.03f, M12 = 0f, M13 = 0f, M14 = 0f,
                        M21 = 0f, M22 = 1.03f, M23 = 0f, M24 = 0f,
                        M31 = 0f, M32 = 0f, M33 = 1.03f, M34 = 0f,
                        M41 = 0f, M42 = 0f, M43 = 0f, M44 = 1.0f,
                        M51 = 0.02f, M52 = 0.02f, M53 = 0.02f, M54 = 0f
                    }
                };
                using (var ds = glowTarget.CreateDrawingSession())
                {
                    ds.Clear(Colors.Transparent);
                    ds.DrawImage(softLuminous);
                }

                int mirrorStartX = Math.Min((int)(squarePx * 0.88), videoFeatherStartPx);
                int mirrorDrawW = Math.Max(squarePx, canvasW - mirrorStartX);
                using (var ds = unifiedTarget.CreateDrawingSession())
                {
                    ds.Clear(Colors.Black);
                    ds.DrawImage(glowTarget, new Rect(mirrorStartX, yOff, mirrorDrawW, squarePx), glowDstRect, 1.0f, CanvasImageInterpolation.HighQualityCubic);
                }
                unifiedBytes = unifiedTarget.GetPixelBytes();

                // Build pixel-exact premultiplied raised-cosine video seam overlay BEFORE overwriting left half with static cover!
                for (int y = 0; y < canvasH; y++)
                {
                    int rowBase = y * canvasW * 4;
                    for (int x = videoFeatherStartPx; x < canvasW; x++)
                    {
                        int dIdx = rowBase + x * 4;
                        double alpha = x >= videoRightEdgePx
                            ? 1.0
                            : 0.5 * (1.0 - Math.Cos(Math.PI * (x - videoFeatherStartPx) / videoFeatherSpanPx));
                        videoSeamOverlayBytes[dIdx + 0] = (byte)Math.Round(unifiedBytes[dIdx + 0] * alpha);
                        videoSeamOverlayBytes[dIdx + 1] = (byte)Math.Round(unifiedBytes[dIdx + 1] * alpha);
                        videoSeamOverlayBytes[dIdx + 2] = (byte)Math.Round(unifiedBytes[dIdx + 2] * alpha);
                        videoSeamOverlayBytes[dIdx + 3] = (byte)Math.Round(255.0 * alpha);
                    }
                }

                int featherStart = (int)(squarePx * 0.90);
                int featherSpan = Math.Max(1, squarePx - featherStart);
                for (int y = 0; y < squarePx && (y + yOff) < canvasH; y++)
                {
                    int srcRow = y * squarePx * 4;
                    int dstRow = (y + yOff) * canvasW * 4;
                    for (int x = 0; x < squarePx; x++)
                    {
                        int sIdx = srcRow + x * 4;
                        int dIdx = dstRow + x * 4;
                        if (x < featherStart)
                        {
                            unifiedBytes[dIdx + 0] = leftBytes[sIdx + 0];
                            unifiedBytes[dIdx + 1] = leftBytes[sIdx + 1];
                            unifiedBytes[dIdx + 2] = leftBytes[sIdx + 2];
                            unifiedBytes[dIdx + 3] = 255;
                        }
                        else
                        {
                            double t = (double)(x - featherStart) / featherSpan;
                            double wSrc = 0.5 * (1.0 + Math.Cos(Math.PI * t));
                            double wDst = 1.0 - wSrc;
                            unifiedBytes[dIdx + 0] = (byte)Math.Round(leftBytes[sIdx + 0] * wSrc + unifiedBytes[dIdx + 0] * wDst);
                            unifiedBytes[dIdx + 1] = (byte)Math.Round(leftBytes[sIdx + 1] * wSrc + unifiedBytes[dIdx + 1] * wDst);
                            unifiedBytes[dIdx + 2] = (byte)Math.Round(leftBytes[sIdx + 2] * wSrc + unifiedBytes[dIdx + 2] * wDst);
                            unifiedBytes[dIdx + 3] = 255;
                        }
                    }
                }
            }

            if (_dynamicCoverUnifiedImage != null)
            {
                using var sbUnified = SoftwareBitmap.CreateCopyFromBuffer(unifiedBytes.AsBuffer(), BitmapPixelFormat.Bgra8, canvasW, canvasH, BitmapAlphaMode.Premultiplied);
                var srcUnified = new SoftwareBitmapSource();
                await srcUnified.SetBitmapAsync(sbUnified);
                if (silentCrossfade && _dynamicCoverUnifiedFadeImage != null && _dynamicCoverUnifiedImage.Source != null)
                {
                    // Invisible double-buffer micro-crossfade (220ms): smoothly sharpens 300px->1400px with zero flash!
                    _dynamicCoverUnifiedFadeImage.Opacity = 0;
                    _dynamicCoverUnifiedFadeImage.Source = srcUnified;
                    _dynamicCoverUnifiedFadeImage.Visibility = Visibility.Visible;
                    FadeElementOpacity(_dynamicCoverUnifiedFadeImage, 1.0f, 220, fromZero: true);
                    await Task.Delay(230);
                    _dynamicCoverUnifiedImage.Source = srcUnified;
                    _dynamicCoverUnifiedFadeImage.Visibility = Visibility.Collapsed;
                    _dynamicCoverUnifiedFadeImage.Opacity = 0;
                    _dynamicCoverUnifiedFadeImage.Source = null;
                }
                else
                {
                    _dynamicCoverUnifiedImage.Source = srcUnified;
                }
            }
            if (_dynamicCoverVideoSeamOverlay != null)
            {
                using var sbOverlay = SoftwareBitmap.CreateCopyFromBuffer(videoSeamOverlayBytes.AsBuffer(), BitmapPixelFormat.Bgra8, canvasW, canvasH, BitmapAlphaMode.Premultiplied);
                var srcOverlay = new SoftwareBitmapSource();
                await srcOverlay.SetBitmapAsync(sbOverlay);
                _dynamicCoverVideoSeamOverlay.Source = srcOverlay;
            }
            unsafe
            {
                fixed (byte* pUni = unifiedBytes)
                {
                    NativeCore.spinora_glass_upload_unified_cover_bgra(pUni, (uint)canvasW, (uint)canvasH);
                }
            }
            return ((int)Math.Round(side), exactEdgeBg);
        }
        catch (Exception ex)
        {
            NativeCore.spinora_l0_log("WARN", "UI::DynamicCover", $"Win2D unified cover fallback: {ex.Message}");
            if (_dynamicCoverUnifiedImage != null) _dynamicCoverUnifiedImage.Source = fallbackBmp;
            return (0, null);
        }
    }

    private void UpdateProgressUi()
    {
        if (ProgressSlider != null && _durationMs > 0)
        {
            ProgressSlider.Maximum = _durationMs;
            ProgressSlider.Value = Math.Clamp(_positionMs, 0, _durationMs);
        }
        if (ElapsedText != null) ElapsedText.Text = FormatMs(_positionMs);
        if (DurationText != null) DurationText.Text = FormatMs(_durationMs);
    }

    private static string FormatMs(long ms)
    {
        long totalSec = Math.Max(0, ms / 1000);
        return $"{totalSec / 60:D2}:{totalSec % 60:D2}";
    }

    private void ProgressSlider_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (ProgressSlider == null) return;
        long targetMs = (long)ProgressSlider.Value;
        string? pref = string.IsNullOrEmpty(_preferredApp) ? null : _preferredApp;
        _ = Task.Run(() => NativeCore.ConsumeUtf8(NativeCore.spinora_l1_smtc_query_json($"seek:{targetMs}", pref)));
        _positionMs = targetMs;
        _syncBasePosMs = targetMs;
        _syncBaseTick = Stopwatch.GetTimestamp();
    }

    private void CarrierBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && uint.TryParse(btn.Tag?.ToString(), out uint mode))
        {
            SwitchCarrierMode(mode);
        }
    }

    private async Task ShowMvComingSoonAndJumpToDynamicCoverAsync()
    {
        var label = new TextBlock
        {
            Text = "敬请期待",
            FontSize = 32,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            Foreground = new SolidColorBrush(Colors.White),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            CharacterSpacing = 80,
        };

        var glass = new LiquidGlassControl
        {
            Width = 340,
            Height = 148,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Preset = AtriumGlassPreset.ModalShell,
            GlassCornerRadius = 26,
            BlurAmount = 2.4,
            RefThickness = 26,
            TintOpacity = 0.14,
            Padding = new Thickness(24),
        };
        glass.Children.Add(label);

        var dlg = new ContentDialog { Content = glass };
        var showTask = ShowDialogSafeAsync(dlg);
        await Task.Delay(4000);
        _closeActiveVerifyModal?.Invoke();
        await showTask;
        SwitchCarrierMode(4);
    }

    private void SwitchCarrierMode(uint mode)
    {
#if PUBLIC_RELEASE
        if (mode == 5)
        {
            _ = ShowMvComingSoonAndJumpToDynamicCoverAsync();
            return;
        }
#endif
        if (_playlistsGallery?.Visibility == Visibility.Visible)
        {
            SetPlaylistsGalleryOpen(false);
        }
        _currentCarrierMode = mode;
        NativeCore.spinora_l3_set_carrier(mode);
        NativeCore.spinora_l2_set_power_state(_isPlaying, false, 2);

        if (_carrierCompactLabel != null)
        {
            _carrierCompactLabel.Text = mode switch
            {
                0 => "CD",
                1 => "黑胶",
                2 => "留声机",
                3 => "磁带",
                4 => "动态封面",
                5 => "MV",
                _ => "CD",
            };
        }

        bool isDynCover = mode == 4;
        bool isMvMode = mode == 5;
        if (_leftStageGrid != null) _leftStageGrid.Visibility = (isDynCover || isMvMode) ? Visibility.Collapsed : Visibility.Visible;
        if (_dynamicCoverHeroGrid != null) _dynamicCoverHeroGrid.Visibility = isDynCover ? Visibility.Visible : Visibility.Collapsed;
        if (_mvTheaterLayer != null) _mvTheaterLayer.Visibility = isMvMode ? Visibility.Visible : Visibility.Collapsed;
        if (_rightStageGrid != null)
        {
            _rightStageGrid.Visibility = (isMvMode && !_mvSplitLyricsMode) ? Visibility.Collapsed : Visibility.Visible;
        }
        if (Content is FrameworkElement rootEl && rootEl.FindName("AmbientBokehOrbsLayer") is UIElement orbsLayer)
        {
            orbsLayer.Visibility = (isDynCover || isMvMode) ? Visibility.Collapsed : Visibility.Visible;
        }
        if (_ambientCoverBackdrop != null) _ambientCoverBackdrop.Visibility = (isDynCover || isMvMode) ? Visibility.Collapsed : Visibility.Visible;
        if (RootGrid != null) UpdateResponsiveLayout(RootGrid.ActualWidth, RootGrid.ActualHeight);

        if (isDynCover)
        {
            StopMvTheaterPlayback(resumeExternalIfNeeded: true);
            if (_motionVideoActive && _motionVideoPlayer != null)
            {
                SyncMotionVideoPlaybackRate();
                _motionVideoPlayer.Play();
            }
            else if (!string.IsNullOrWhiteSpace(_currentTrackTitle))
            {
                _ = TryLoadMotionVideoCoverAsync(_currentTrackTitle, _currentTrackArtist, _currentTrackAlbum, _latestSmtcFp16);
            }
        }
        else if (isMvMode)
        {
            PauseMotionVideoForPowerSave();
            ApplyMvLayoutMode();
            _ = TryLoadMvForCurrentTrackAsync(forceRefresh: false);
        }
        else
        {
            PauseMotionVideoForPowerSave();
            StopMvTheaterPlayback(resumeExternalIfNeeded: true);
        }
        if (!isDynCover && !isMvMode && _dx12Initialized)
        {
            RenderStageFrame(0.016f);
        }

        RefreshCarrierButtonStyles();
    }

    private void RefreshCarrierButtonStyles()
    {
        if (CarrierButtonsPanel == null) return;
        var activeBrush = new SolidColorBrush(Color.FromArgb(255, 11, 15, 24));      // Crisp bold-black (#0B0F18)
        var inactiveBrush = new SolidColorBrush(Color.FromArgb(236, 255, 255, 255)); // Clean crisp white (#ECFFFFFF)

        foreach (var child in CarrierButtonsPanel.Children)
        {
            if (child is Button b)
            {
                bool active = uint.TryParse(b.Tag?.ToString(), out uint bMode) && bMode == _currentCarrierMode;
                b.FontFamily = new FontFamily("Segoe UI Variable Display, Microsoft YaHei UI");
                b.Foreground = active ? activeBrush : inactiveBrush;
                b.FontWeight = active ? Microsoft.UI.Text.FontWeights.Black : Microsoft.UI.Text.FontWeights.Medium;
                b.FontSize = active ? 13.5 : 12.5;
                b.Opacity = active ? 1.0 : 0.88;
                b.CharacterSpacing = active ? 25 : 10;
            }
        }
    }

    private void IslandBtn_Click(object sender, RoutedEventArgs e)
    {
        if (Application.Current is App app)
        {
            app.ToggleIsland(_currentTrackTitle, _currentTrackArtist, _isPlaying, _positionMs, _durationMs, TrackThumbImage?.Source, LyricsView?.GetActiveLineText() ?? "");
        }
    }

    private void SyncInAppIslandData()
    {
        if (_inAppIslandCapsule == null) return;
        string safeTitle = string.IsNullOrWhiteSpace(_currentTrackTitle) ? "Spinora Native" : _currentTrackTitle;
        string safeArtist = string.IsNullOrWhiteSpace(_currentTrackArtist) ? "准备就绪" : _currentTrackArtist;
        string activeLyric = LyricsView?.GetActiveLineText() ?? "";

        if (_islandCompactTrackText != null) _islandCompactTrackText.Text = $"{safeTitle} · {safeArtist}";
        if (_islandExpandedTitle != null) _islandExpandedTitle.Text = safeTitle;
        if (_islandExpandedArtist != null) _islandExpandedArtist.Text = safeArtist;
        if (_islandExpandedLyricText != null)
        {
            _islandExpandedLyricText.Text = string.IsNullOrWhiteSpace(activeLyric) ? "♪ 沉浸音乐时刻" : activeLyric;
        }
        if (TrackThumbImage?.Source != null)
        {
            if (_islandExpandedThumb != null) _islandExpandedThumb.Source = TrackThumbImage.Source;
            if (_islandCompactMiniBrush != null) _islandCompactMiniBrush.ImageSource = TrackThumbImage.Source;
        }
        if (_islandExpandedProgress != null && _durationMs > 0)
        {
            _islandExpandedProgress.Maximum = _durationMs;
            _islandExpandedProgress.Value = Math.Clamp(_positionMs, 0, _durationMs);
        }
        if (_btnInAppIslandPlay != null)
        {
            _btnInAppIslandPlay.Content = _isPlaying ? "\uE769" : "\uE768";
        }
    }

    private void StepInAppIslandAnimation(float dt)
    {
        if (_inAppIslandCapsule == null || _inAppIslandCapsule.Visibility != Visibility.Visible) return;

        // 1. Closed-form Atrium spring morphing (Compact 308x40 <-> Expanded 420x146, triggered ONLY by click)
        float posF = (float)_islandSpringPos;
        float velF = (float)_islandSpringVel;
        float tgtF = (float)_islandSpringTarget;
        if (!AtriumSpring.AtRest(posF, velF, tgtF))
        {
            var spr = tgtF > 0.5f ? AtriumSpring.Pop : AtriumSpring.Smooth;
            spr.Step(ref posF, ref velF, tgtF, dt);
            if (AtriumSpring.AtRest(posF, velF, tgtF))
            {
                posF = tgtF;
                velF = 0f;
            }
            _islandSpringPos = posF;
            _islandSpringVel = velF;
            ApplyInAppIslandMorph(_islandSpringPos);
        }

        // 2. Mini cover rotation & 4-bar equalizer animation
        if (_isPlaying)
        {
            _islandSpinAngle = (_islandSpinAngle + 42.0 * dt) % 360.0;
            if (_islandMiniCoverRotate != null) _islandMiniCoverRotate.Angle = _islandSpinAngle;

            _islandEqPhase += 8.5 * dt;
            for (int i = 0; i < 4; i++)
            {
                double wave = 0.5 + 0.5 * Math.Sin(_islandEqPhase + i * 1.35);
                if (i < _islandEqBars.Length && _islandEqBars[i] is { } b1) b1.Height = 4 + wave * 12;
                if (i < _islandCompactEqBars.Length && _islandCompactEqBars[i] is { } b2) b2.Height = 3.5 + wave * 9.5;
            }
        }
        else
        {
            for (int i = 0; i < 4; i++)
            {
                if (i < _islandEqBars.Length && _islandEqBars[i] is { } b1) b1.Height = 4;
                if (i < _islandCompactEqBars.Length && _islandCompactEqBars[i] is { } b2) b2.Height = 3.5;
            }
        }
    }

    private void ApplyInAppIslandMorph(double p)
    {
        if (_inAppIslandCapsule == null) return;
        double clamped = Math.Clamp(p, 0.0, 1.035);
        double blend = Math.Clamp(p, 0.0, 1.0);
        double curW = 308.0 + (420.0 - 308.0) * clamped;
        double curH = 40.0 + (146.0 - 40.0) * clamped;
        double curR = 20.0 + (28.0 - 20.0) * blend;

        // Quantize container resize only on settle or keep fixed 428x152 host + sub-pixel custom shape
        const double hostW = 428.0;
        const double hostH = 152.0;
        if (Math.Abs(_inAppIslandCapsule.Width - hostW) > 0.5) _inAppIslandCapsule.Width = hostW;
        if (Math.Abs(_inAppIslandCapsule.Height - hostH) > 0.5) _inAppIslandCapsule.Height = hostH;

        float scale = (float)Math.Max(1.0, Content?.XamlRoot?.RasterizationScale ?? 1.0);
        double insetDip = 14.0;
        _inAppIslandCapsule.InsetDipOverride = insetDip;
        double leftDip = (hostW - curW) * 0.5;
        float sL = (float)((insetDip + leftDip) * scale);
        float sT = (float)(insetDip * scale);
        float sR = (float)((insetDip + leftDip + curW) * scale);
        float sB = (float)((insetDip + curH) * scale);
        _inAppIslandCapsule.UpdateCustomShapeAndRadius((sL, sT, sR, sB), curR, 22.0 + 8.0 * blend);

        if (_islandCompactRow != null)
        {
            _islandCompactRow.Width = curW;
            _islandCompactRow.VerticalAlignment = VerticalAlignment.Top;
            double compactOpacity = Math.Clamp(1.0 - blend / 0.35, 0.0, 1.0);
            _islandCompactRow.Opacity = compactOpacity;
            _islandCompactRow.Visibility = compactOpacity > 0.02 ? Visibility.Visible : Visibility.Collapsed;
        }
        if (_islandExpandedView != null)
        {
            _islandExpandedView.Width = curW;
            _islandExpandedView.Height = curH;
            _islandExpandedView.VerticalAlignment = VerticalAlignment.Top;
            double expOpacity = Math.Clamp((blend - 0.18) / 0.72, 0.0, 1.0);
            _islandExpandedView.Opacity = expOpacity;
            _islandExpandedView.Visibility = expOpacity > 0.02 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void InAppIsland_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_inAppIslandCapsule == null || RootGrid == null) return;
        if (e.OriginalSource is DependencyObject src && IsInsideInteractiveControl(src)) return;

        var pt = e.GetCurrentPoint(RootGrid);
        if (!pt.Properties.IsLeftButtonPressed) return;

        _islandPointerDown = true;
        _islandDragging = false;
        _islandPointerId = e.Pointer.PointerId;
        _islandDownPt = pt.Position;
        _islandStartOffsetX = _inAppIslandTranslate?.X ?? 0.0;
        _islandStartOffsetY = _inAppIslandTranslate?.Y ?? 0.0;
        _inAppIslandCapsule.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void InAppIsland_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_islandPointerDown || e.Pointer.PointerId != _islandPointerId || RootGrid == null) return;
        var curPt = e.GetCurrentPoint(RootGrid).Position;
        double dx = curPt.X - _islandDownPt.X;
        double dy = curPt.Y - _islandDownPt.Y;

        if (!_islandDragging && (Math.Abs(dx) > 4.0 || Math.Abs(dy) > 4.0))
        {
            _islandDragging = true;
        }

        if (_islandDragging && _inAppIslandTranslate != null)
        {
            _inAppIslandTranslate.X = _islandStartOffsetX + dx;
            _inAppIslandTranslate.Y = _islandStartOffsetY + dy;
        }
        e.Handled = true;
    }

    private void InAppIsland_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_islandPointerDown || e.Pointer.PointerId != _islandPointerId) return;
        _islandPointerDown = false;
        _inAppIslandCapsule?.ReleasePointerCapture(e.Pointer);

        // Only toggle expanded/collapsed state on a clean click (never on hover or after drag)
        if (!_islandDragging)
        {
            _islandSpringTarget = _islandSpringTarget < 0.5 ? 1.0 : 0.0;
        }
        _islandDragging = false;
        e.Handled = true;
    }

    private void PinBtn_Click(object sender, RoutedEventArgs e)
    {
        _isPinned = !_isPinned;
        if (_appWindow?.Presenter is OverlappedPresenter p) p.IsAlwaysOnTop = _isPinned;
        if (sender is Button b) b.Background = new SolidColorBrush(_isPinned ? Color.FromArgb(68, 255, 255, 255) : Color.FromArgb(34, 255, 255, 255));
    }

    private void MinBtn_Click(object sender, RoutedEventArgs e)
    {
        var hwnd = WindowNative.GetWindowHandle(this);
        ShowWindow(hwnd, SW_MINIMIZE);
    }

    private void MaxBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_appWindow == null) return;
        if (_appWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen)
        {
            _appWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
            if (_appWindow.Presenter is OverlappedPresenter op)
            {
                op.SetBorderAndTitleBar(true, false);
            }
        }
        else
        {
            _appWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        }
    }

    private async Task ShowDialogSafeAsync(ContentDialog dlg)
    {
        if (RootGrid == null || _dialogOpen) return;
        var modalHost = RootGrid.FindName("ModalOverlayHost") as Grid;
        if (modalHost == null || dlg.Content is not UIElement modalBody)
        {
            return;
        }

        _dialogOpen = true;
        var tcs = new TaskCompletionSource<bool>();
        void CloseModal()
        {
            if (!tcs.Task.IsCompleted) tcs.TrySetResult(true);
        }
        _closeActiveVerifyModal = CloseModal;

        RoutedEventHandler? closeBtnHandler = (_, _) => CloseModal();
        PointerEventHandler? backdropHandler = (s, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, modalHost)) CloseModal();
        };
        KeyEventHandler? escHandler = (s, e) =>
        {
            if (e.Key == VirtualKey.Escape)
            {
                CloseModal();
                e.Handled = true;
            }
        };

        Button? btnClose = (modalBody as FrameworkElement)?.FindName("BtnCloseModal") as Button;
        Button? btnConfirm = (modalBody as FrameworkElement)?.FindName("BtnConfirmCollect") as Button;
        if (btnClose != null) btnClose.Click += closeBtnHandler;
        if (btnConfirm != null) btnConfirm.Click += closeBtnHandler;
        modalHost.PointerPressed += backdropHandler;
        RootGrid.KeyDown += escHandler;

        try
        {
            dlg.Content = null;
            if (modalBody is FrameworkElement fe)
            {
                _activeModalBody = fe;
                fe.HorizontalAlignment = HorizontalAlignment.Center;
                fe.VerticalAlignment = VerticalAlignment.Center;
                bool isDarkStudio = string.Equals(fe.Name, "LyricsStudioModalShell", StringComparison.Ordinal);
                fe.RequestedTheme = (isDarkStudio || !_currentPalette.IsLightCover) ? ElementTheme.Dark : ElementTheme.Light;
                UpdateActiveModalSize(RootGrid.ActualWidth, RootGrid.ActualHeight);
            }
            modalHost.Children.Clear();
            modalHost.Children.Add(modalBody);
            modalHost.Visibility = Visibility.Visible;
            if (modalBody is FrameworkElement popTarget)
            {
                AtriumMotion.AnimatePopOpen(popTarget, 0.5f, 0.5f);
            }
            else
            {
                SpringHelper.AnimateOpacity(modalHost, 1.0f, 180);
            }

            if (modalBody is FrameworkElement fePost && !string.Equals(fePost.Name, "LyricsStudioModalShell", StringComparison.Ordinal))
            {
                var pBrush = new SolidColorBrush(_currentPalette.AdaptiveTextPrimary);
                var sBrush = new SolidColorBrush(_currentPalette.AdaptiveTextSecondary);
                ApplyAdaptiveForegroundTree(fePost, pBrush, sBrush);
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (_activeModalBody == fePost)
                    {
                        ApplyAdaptiveForegroundTree(fePost, pBrush, sBrush);
                    }
                });
            }

            if (_leftStageGrid != null) _leftStageGrid.Visibility = Visibility.Collapsed;
            if (_rightStageGrid != null) _rightStageGrid.Visibility = Visibility.Collapsed;
            if (PlayerCard != null) PlayerCard.Visibility = Visibility.Collapsed;
            SyncAtriumSceneState();

            await tcs.Task;
        }
        catch (Exception ex)
        {
            NativeCore.spinora_l0_log("WARN", "UI::Dialog", $"Modal show skipped: {ex.Message}");
        }
        finally
        {
            if (btnClose != null) btnClose.Click -= closeBtnHandler;
            if (btnConfirm != null) btnConfirm.Click -= closeBtnHandler;
            modalHost.PointerPressed -= backdropHandler;
            RootGrid.KeyDown -= escHandler;
            modalHost.Children.Clear();
            modalHost.Visibility = Visibility.Collapsed;
            _activeModalBody = null;
            _closeActiveVerifyModal = null;
            dlg.Content = modalBody;
            _dialogOpen = false;

            unsafe { NativeCore.spinora_glass_upload_overlay_snapshot_bgra(null, 0f, 0f, 0, 0); }
            if (_playlistsGallery?.Visibility != Visibility.Visible)
            {
                if (_rightStageGrid != null) _rightStageGrid.Visibility = Visibility.Visible;
                if (PlayerCard != null) PlayerCard.Visibility = Visibility.Visible;
                if (RootGrid != null) UpdateResponsiveLayout(RootGrid.ActualWidth, RootGrid.ActualHeight);
            }
            SyncAtriumSceneState();
        }
    }

    private async void GiftBoxBtn_Click(object sender, RoutedEventArgs e)
    {
        await ShowDialogSafeAsync(new GiftBoxDialog(_currentTrackTitle, _currentTrackArtist));
    }

    private async void SongShareBtn_Click(object sender, RoutedEventArgs e)
    {
        await ShowDialogSafeAsync(new SongShareDialog(
            _currentTrackTitle,
            _currentTrackArtist,
            _currentTrackAlbum,
            _lastArtworkBytes,
            _currentPalette,
            _motionVideoStreamUrl,
            _motionVideoIsHls,
            _positionMs / 1000.0,
            _durationMs / 1000.0));
    }

    private void PlaylistsBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_playlistsGallery == null) return;
        bool willShow = _playlistsGallery.Visibility != Visibility.Visible;
        SetPlaylistsGalleryOpen(willShow);
    }

    private void SetPlaylistsGalleryOpen(bool open)
    {
        if (_playlistsGallery == null) return;
        if (open)
        {
            _playlistsGallery.Reload();
            _playlistsGallery.RequestedTheme = _currentPalette.IsLightCover ? ElementTheme.Light : ElementTheme.Dark;
            _playlistsGallery.Visibility = Visibility.Visible;
            SpringHelper.AnimateOpacity(_playlistsGallery, 1.0f, 220);
            var pBrush = new SolidColorBrush(_currentPalette.AdaptiveTextPrimary);
            var sBrush = new SolidColorBrush(_currentPalette.AdaptiveTextSecondary);
            ApplyAdaptiveForegroundTree(_playlistsGallery, pBrush, sBrush);
            DispatcherQueue.TryEnqueue(() => ApplyAdaptiveForegroundTree(_playlistsGallery, pBrush, sBrush));

            if (_leftStageGrid != null) _leftStageGrid.Visibility = Visibility.Collapsed;
            if (_rightStageGrid != null) _rightStageGrid.Visibility = Visibility.Collapsed;
            if (PlayerCard != null) PlayerCard.Visibility = Visibility.Collapsed;
            if (_dynamicCoverHeroGrid != null) _dynamicCoverHeroGrid.Visibility = Visibility.Collapsed;
            if (_ambientCoverBackdrop != null) _ambientCoverBackdrop.Visibility = Visibility.Collapsed;
        }
        else
        {
            _playlistsGallery.Visibility = Visibility.Collapsed;

            bool isDynCover = _currentCarrierMode == 4;
            if (_rightStageGrid != null) _rightStageGrid.Visibility = Visibility.Visible;
            if (PlayerCard != null) PlayerCard.Visibility = Visibility.Visible;
            if (_dynamicCoverHeroGrid != null) _dynamicCoverHeroGrid.Visibility = isDynCover ? Visibility.Visible : Visibility.Collapsed;
            if (Content is FrameworkElement rootEl && rootEl.FindName("AmbientBokehOrbsLayer") is UIElement orbsLayer)
            {
                orbsLayer.Visibility = isDynCover ? Visibility.Collapsed : Visibility.Visible;
            }
            if (_ambientCoverBackdrop != null) _ambientCoverBackdrop.Visibility = isDynCover ? Visibility.Collapsed : Visibility.Visible;
            if (RootGrid != null) UpdateResponsiveLayout(RootGrid.ActualWidth, RootGrid.ActualHeight);
        }
    }

    private async void CollectBtn_Click(object sender, RoutedEventArgs e)
    {
        await ShowDialogSafeAsync(new CollectDialog(_currentTrackTitle, _currentTrackArtist));
    }

    private async void ArtistBtn_Click(object sender, RoutedEventArgs e)
    {
        await ShowDialogSafeAsync(new ArtistDialog(_currentTrackArtist, _currentTrackAlbum));
    }

    private async void LyricsShareBtn_Click(object sender, RoutedEventArgs e)
    {
        string snippet = LyricsView?.GetContextSnippet(2) ?? "";
        var allLines = LyricsView?.GetCleanLyricLines();
        await ShowDialogSafeAsync(new LyricsShareDialog(
            _currentTrackTitle,
            _currentTrackArtist,
            snippet,
            _lastArtworkBytes,
            _currentPalette,
            allLines,
            _currentTrackAlbum,
            _motionVideoStreamUrl,
            _motionVideoIsHls,
            _positionMs / 1000.0,
            _durationMs / 1000.0));
    }

    public void ApplyLyricStyle(string fontFamily, string colorTheme, string scrollAnim, string activeAnim, string latinFontFamily = "Segoe UI Variable Display")
    {
        LyricsView?.ApplyStyleOptions(fontFamily, colorTheme, scrollAnim, activeAnim, latinFontFamily);
    }

    private void ApplyAdaptiveForegroundTheme(AlbumColorPalette pal)
    {
        LyricsView?.UpdateDynamicAccentColor(pal.Accent);
        LyricsView?.UpdateDynamicColorPair(pal.DeepestColor, pal.LightestColor);
        LyricsView?.UpdateAdaptiveTextPalette(pal.IsLightCover, pal.AdaptiveTextPrimary, pal.AdaptiveTextSecondary);

        var primaryBrush = new SolidColorBrush(pal.AdaptiveTextPrimary);
        var secondaryBrush = new SolidColorBrush(pal.AdaptiveTextSecondary);

        if (Application.Current.Resources["SpinoraTextPrimaryBrush"] is SolidColorBrush resPrim)
            resPrim.Color = pal.AdaptiveTextPrimary;
        if (Application.Current.Resources["SpinoraTextSecondaryBrush"] is SolidColorBrush resSec)
            resSec.Color = pal.AdaptiveTextSecondary;

        ElementTheme targetTheme = pal.IsLightCover ? ElementTheme.Light : ElementTheme.Dark;
        if (TitleBarGrid != null)
        {
            TitleBarGrid.RequestedTheme = targetTheme;
            ApplyAdaptiveForegroundTree(TitleBarGrid, primaryBrush, secondaryBrush);
            // Keep top-bar mode switcher's bold-black active distinction intact after theme refresh!
            RefreshCarrierButtonStyles();
        }
        if (_windowControlsPanel is FrameworkElement wcp)
        {
            wcp.RequestedTheme = targetTheme;
            ApplyAdaptiveForegroundTree(wcp, primaryBrush, secondaryBrush);
        }
        if (PlayerCard != null)
        {
            PlayerCard.RequestedTheme = targetTheme;
            ApplyAdaptiveForegroundTree(PlayerCard, primaryBrush, secondaryBrush);
        }
        if (_rightStageGrid != null) ApplyAdaptiveForegroundTree(_rightStageGrid, primaryBrush, secondaryBrush);
        if (_inAppIslandCapsule != null)
        {
            _inAppIslandCapsule.RequestedTheme = targetTheme;
            ApplyAdaptiveForegroundTree(_inAppIslandCapsule, primaryBrush, secondaryBrush);
        }
        if (_playlistsGallery != null)
        {
            _playlistsGallery.RequestedTheme = targetTheme;
            ApplyAdaptiveForegroundTree(_playlistsGallery, primaryBrush, secondaryBrush);
        }
        if (Content is FrameworkElement root && root.FindName("MoreFeaturesMenuCard") is FrameworkElement menuCard)
        {
            menuCard.RequestedTheme = targetTheme;
            ApplyAdaptiveForegroundTree(menuCard, primaryBrush, secondaryBrush);
        }
        if (_activeModalBody != null && !string.Equals(_activeModalBody.Name, "LyricsStudioModalShell", StringComparison.Ordinal))
        {
            _activeModalBody.RequestedTheme = targetTheme;
            ApplyAdaptiveForegroundTree(_activeModalBody, primaryBrush, secondaryBrush);
        }
        if (ProgressSlider != null)
        {
            Color trackFill = pal.IsLightCover
                ? Color.FromArgb(64, pal.DeepestColor.R, pal.DeepestColor.G, pal.DeepestColor.B)
                : Color.FromArgb(56, 255, 255, 255);
            Color valueFill = pal.IsLightCover ? pal.DeepestColor : Color.FromArgb(242, 255, 255, 255);
            ProgressSlider.Background = new SolidColorBrush(trackFill);
            ProgressSlider.Foreground = new SolidColorBrush(valueFill);
            _ = ApplySliderThumbVisualAsync();
        }
    }

    private static T? FindDescendantByName<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match && match.Name == name) return match;
            var deep = FindDescendantByName<T>(child, name);
            if (deep != null) return deep;
        }
        return null;
    }

    private static Path? CreateSvgPathElement(string pathData, Brush fill)
    {
        try
        {
            string escaped = pathData.Replace("\"", "&quot;");
            string xaml = $"<Path xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" Width=\"24\" Height=\"24\" Stretch=\"Uniform\" Data=\"{escaped}\"/>";
            if (XamlReader.Load(xaml) is Path p)
            {
                p.Fill = fill;
                return p;
            }
        }
        catch { }
        return null;
    }

    private void InitializeSliderThumbPickerUi(FrameworkElement root)
    {
        _customThumbPathLabel = root.FindName("CustomThumbPathLabel") as TextBlock;
        if (root.FindName("SliderThumbMenuOverlay") is Grid overlay)
        {
            overlay.PointerPressed += (_, e) =>
            {
                if (ReferenceEquals(e.OriginalSource, overlay))
                {
                    overlay.Visibility = Visibility.Collapsed;
                }
            };
        }

        if (root.FindName("SliderThumbPresetsGrid") is Grid grid)
        {
            grid.ColumnDefinitions.Clear();
            grid.RowDefinitions.Clear();
            for (int c = 0; c < 5; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int r = 0; r < 2; r++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _thumbPresetButtons.Clear();
            var whiteBrush = new SolidColorBrush(Colors.White);
            for (int i = 0; i < AtriumGlassSettings.SliderThumbPresets.Length; i++)
            {
                var preset = AtriumGlassSettings.SliderThumbPresets[i];
                var iconHost = new Viewbox { Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Center };
                iconHost.Child = CreateSvgPathElement(preset.PathData, whiteBrush);

                var labelTb = new TextBlock
                {
                    Text = preset.Label,
                    FontSize = 10.5,
                    Foreground = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextAlignment = TextAlignment.Center,
                };
                var contentStack = new StackPanel
                {
                    Spacing = 4,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = { iconHost, labelTb },
                };
                var btn = new Button
                {
                    Tag = preset.Id,
                    Content = contentStack,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(4, 8, 4, 7),
                    CornerRadius = new CornerRadius(12),
                    Background = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)),
                    BorderThickness = new Thickness(1),
                };
                string capturedId = preset.Id;
                btn.Click += (_, _) =>
                {
                    AtriumGlassSettings.SliderThumbStyle = capturedId;
                    SaveSliderThumbConfig();
                    _ = ApplySliderThumbVisualAsync();
                    UpdateSliderThumbPickerSelection();
                    if (root.FindName("SliderThumbMenuOverlay") is Grid ov) ov.Visibility = Visibility.Collapsed;
                };
                Grid.SetColumn(btn, i % 5);
                Grid.SetRow(btn, i / 5);
                grid.Children.Add(btn);
                _thumbPresetButtons.Add((capturedId, btn));
            }
        }

        WireClick(root, "BtnImportCustomThumb", async (_, _) =>
        {
            await PickCustomSliderThumbAsync();
            if (root.FindName("SliderThumbMenuOverlay") is Grid ov) ov.Visibility = Visibility.Collapsed;
        });

        WireClick(root, "BtnResetDefaultThumb", (_, _) =>
        {
            AtriumGlassSettings.SliderThumbStyle = "note_single";
            AtriumGlassSettings.SliderThumbCustomPath = "";
            SaveSliderThumbConfig();
            _ = ApplySliderThumbVisualAsync();
            UpdateSliderThumbPickerSelection();
            if (root.FindName("SliderThumbMenuOverlay") is Grid ov) ov.Visibility = Visibility.Collapsed;
        });

        UpdateSliderThumbPickerSelection();
    }

    private void UpdateSliderThumbPickerSelection()
    {
        string active = AtriumGlassSettings.SliderThumbStyle;
        foreach (var (id, btn) in _thumbPresetButtons)
        {
            bool isSel = string.Equals(id, active, StringComparison.OrdinalIgnoreCase);
            btn.Background = new SolidColorBrush(isSel
                ? Color.FromArgb(58, 255, 255, 255)
                : Color.FromArgb(20, 255, 255, 255));
            btn.BorderBrush = new SolidColorBrush(isSel
                ? Color.FromArgb(215, 255, 255, 255)
                : Color.FromArgb(36, 255, 255, 255));
        }
        if (_customThumbPathLabel != null)
        {
            bool hasCustom = string.Equals(active, "custom", StringComparison.OrdinalIgnoreCase)
                             && !string.IsNullOrWhiteSpace(AtriumGlassSettings.SliderThumbCustomPath);
            _customThumbPathLabel.Visibility = hasCustom ? Visibility.Visible : Visibility.Collapsed;
            _customThumbPathLabel.Text = hasCustom ? $"当前自定义：{IoPath.GetFileName(AtriumGlassSettings.SliderThumbCustomPath)}" : "";
        }
    }

    private static bool IsBlankAreaOfPlayerCard(DependencyObject? source, UIElement stopAt)
    {
        var cur = source;
        while (cur != null && !ReferenceEquals(cur, stopAt))
        {
            if (cur is Button || cur is Slider || cur is Thumb ||
                cur is TextBlock || cur is Image || cur is RichTextBlock ||
                cur is TextBox || cur is ToggleSwitch || cur is ComboBox)
            {
                return false;
            }
            if (cur is FrameworkElement fe && fe.Name == "TrackThumbBorder")
            {
                return false;
            }
            cur = VisualTreeHelper.GetParent(cur);
        }
        return true;
    }

    private void PlayerCard_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (PlayerCard == null || RootGrid == null) return;
        if (!IsBlankAreaOfPlayerCard(e.OriginalSource as DependencyObject, PlayerCard)) return;

        if (RootGrid.FindName("SliderThumbMenuOverlay") is not Grid overlay ||
            RootGrid.FindName("SliderThumbMenuCard") is not LiquidGlassControl card)
        {
            return;
        }

        UpdateSliderThumbPickerSelection();
        var pt = e.GetPosition(RootGrid);
        double cardH = card.ActualHeight > 20 ? card.ActualHeight : 300.0;
        double left = Math.Clamp(pt.X - 40.0, 12.0, Math.Max(12.0, RootGrid.ActualWidth - card.Width - 12.0));
        double top = Math.Clamp(pt.Y - cardH - 12.0, 62.0, Math.Max(62.0, RootGrid.ActualHeight - cardH - 22.0));
        card.Margin = new Thickness(left, top, 0, 0);
        overlay.Visibility = Visibility.Visible;
        overlay.UpdateLayout();
        if (card.ActualHeight > 20)
        {
            double clampedTop = Math.Clamp(pt.Y - card.ActualHeight - 12.0, 62.0, Math.Max(62.0, RootGrid.ActualHeight - card.ActualHeight - 22.0));
            card.Margin = new Thickness(left, clampedTop, 0, 0);
        }
        card.NotifyContentChanged();
        AtriumMotion.AnimatePopOpen(card, 0.5f, 0.9f);
        e.Handled = true;
    }

    private async Task PickCustomSliderThumbAsync()
    {
        try
        {
            var picker = new FileOpenPicker
            {
                ViewMode = PickerViewMode.Thumbnail,
                SuggestedStartLocation = PickerLocationId.PicturesLibrary,
            };
            // Put SVG first as recommended format, plus all raster/icon formats
            foreach (string ext in new[]
            {
                ".svg", ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif", ".ico", ".tif", ".tiff", ".heic", ".avif", ".jxr"
            })
            {
                picker.FileTypeFilter.Add(ext);
            }
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));

            var file = await picker.PickSingleFileAsync();
            if (file == null) return;

            string extLower = IoPath.GetExtension(file.Path).ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(extLower)) extLower = ".png";
            string appDir = IoPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpinoraNative");
            Directory.CreateDirectory(appDir);
            string destPath = IoPath.Combine(appDir, "custom_thumb" + extLower);
            await Task.Run(() => File.Copy(file.Path, destPath, overwrite: true));

            AtriumGlassSettings.SliderThumbStyle = "custom";
            AtriumGlassSettings.SliderThumbCustomPath = destPath;
            SaveSliderThumbConfig();
            await ApplySliderThumbVisualAsync();
            UpdateSliderThumbPickerSelection();
        }
        catch (Exception ex)
        {
            NativeCore.spinora_l0_log("WARN", "UI::SliderThumb", $"PickCustomSliderThumbAsync failed: {ex.Message}");
        }
    }

    private static void SaveSliderThumbConfig()
    {
        AtriumGlassSettings.PatchAndSaveConfig(obj =>
        {
            obj["slider_thumb_style"] = AtriumGlassSettings.SliderThumbStyle;
            obj["slider_thumb_custom_path"] = AtriumGlassSettings.SliderThumbCustomPath;
        });
    }

    private async Task ApplySliderThumbVisualAsync()
    {
        if (ProgressSlider == null) return;
        ProgressSlider.ApplyTemplate();
        var vectorBox = FindDescendantByName<Viewbox>(ProgressSlider, "ThumbVectorBox");
        var customImg = FindDescendantByName<Image>(ProgressSlider, "ThumbCustomImage");
        if (vectorBox == null || customImg == null) return;

        string style = AtriumGlassSettings.SliderThumbStyle;
        string customPath = AtriumGlassSettings.SliderThumbCustomPath;
        if (string.Equals(style, "custom", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(customPath) && File.Exists(customPath))
        {
            try
            {
                if (customPath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                {
                    var svg = new SvgImageSource
                    {
                        RasterizePixelWidth = 64,
                        RasterizePixelHeight = 64,
                    };
                    using var fs = File.OpenRead(customPath);
                    using var ras = fs.AsRandomAccessStream();
                    await svg.SetSourceAsync(ras);
                    customImg.Source = svg;
                }
                else
                {
                    var bmp = new BitmapImage { DecodePixelWidth = 64 };
                    using var fs = File.OpenRead(customPath);
                    using var ras = fs.AsRandomAccessStream();
                    await bmp.SetSourceAsync(ras);
                    customImg.Source = bmp;
                }
                customImg.Visibility = Visibility.Visible;
                vectorBox.Visibility = Visibility.Collapsed;
                return;
            }
            catch { }
        }

        var chosen = Array.Find(AtriumGlassSettings.SliderThumbPresets, p => string.Equals(p.Id, style, StringComparison.OrdinalIgnoreCase))
                     ?? AtriumGlassSettings.SliderThumbPresets[0];
        Color fillCol = _currentPalette.IsLightCover ? _currentPalette.DeepestColor : Color.FromArgb(245, 255, 255, 255);
        if (CreateSvgPathElement(chosen.PathData, new SolidColorBrush(fillCol)) is Path nextPath)
        {
            vectorBox.Child = nextPath;
        }
        customImg.Visibility = Visibility.Collapsed;
        vectorBox.Visibility = Visibility.Visible;
    }

    private static void ApplyAdaptiveForegroundTree(DependencyObject root, SolidColorBrush primary, SolidColorBrush secondary)
    {
        if (root is LyricsViewControl || root is LiquidGlassControl) return;
        if (root is FrameworkElement feRoot && (feRoot.Name == "CardPreviewBorder" || feRoot.Name == "CardPolaroidStrip")) return;

        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is LyricsViewControl || child is LiquidGlassControl) continue;
            if (child is FrameworkElement feChild && (feChild.Name == "CardPreviewBorder" || feChild.Name == "CardPolaroidStrip")) continue;

            if (child is Button btn)
            {
                if (!string.Equals(btn.Name, "BtnDrawerGlassPlay", StringComparison.Ordinal))
                {
                    btn.Foreground = primary;
                }
            }
            else if (child is TextBlock tb)
            {
                tb.Foreground = (tb.Foreground is SolidColorBrush scb && scb.Color.A < 235) ? secondary : primary;
            }
            else if (child is FontIcon fi)
            {
                fi.Foreground = primary;
            }
            else if (child is Control ctrl && (child is ToggleSwitch || child is ComboBox || child is TextBox))
            {
                ctrl.Foreground = primary;
                if (ctrl is TextBox tbInput)
                {
                    tbInput.PlaceholderForeground = secondary;
                    tbInput.Resources["TextControlForeground"] = primary;
                    tbInput.Resources["TextControlForegroundPointerOver"] = primary;
                    tbInput.Resources["TextControlForegroundFocused"] = primary;
                    tbInput.Resources["TextControlPlaceholderForeground"] = secondary;
                    tbInput.Resources["TextControlHeaderForeground"] = primary;
                }
                else if (ctrl is ComboBox cb)
                {
                    cb.Resources["ComboBoxForeground"] = primary;
                    cb.Resources["ComboBoxHeaderForeground"] = primary;
                    cb.Resources["ComboBoxDropDownGlyphForeground"] = secondary;
                }
                else if (ctrl is ToggleSwitch ts)
                {
                    ts.Resources["ToggleSwitchHeaderForeground"] = primary;
                    ts.Resources["ToggleSwitchContentForeground"] = primary;
                }
            }

            ApplyAdaptiveForegroundTree(child, primary, secondary);
        }
    }

    private void LoadSavedLyricStyle()
    {
        try
        {
            string json = NativeCore.ConsumeUtf8(NativeCore.spinora_l0_load_config_json());
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string lf = root.TryGetProperty("lyric_font", out var p1) ? p1.GetString() ?? "Microsoft YaHei UI" : "Microsoft YaHei UI";
            string lfl = root.TryGetProperty("lyric_font_latin", out var p1b) ? p1b.GetString() ?? "Segoe UI Variable Display" : "Segoe UI Variable Display";
            string lc = root.TryGetProperty("lyric_color", out var p2) ? p2.GetString() ?? "auto" : "auto";
            string ls = root.TryGetProperty("lyric_scroll_anim", out var p3) ? p3.GetString() ?? "spring" : "spring";
            string la = root.TryGetProperty("lyric_active_anim", out var p4) ? p4.GetString() ?? "pop" : "pop";
            LyricsView?.ApplyStyleOptions(lf, lc, ls, la, lfl);
            bool showTrans = !root.TryGetProperty("lyric_show_translation", out var p5) || p5.GetBoolean();
            bool showPron = !root.TryGetProperty("lyric_show_pronunciation", out var p6) || p6.GetBoolean();
            bool pronEn = root.TryGetProperty("lyric_pron_english", out var p7) && p7.GetBoolean();
            bool pronZh = root.TryGetProperty("lyric_pron_mandarin", out var p8) && p8.GetBoolean();
            bool pronYue = root.TryGetProperty("lyric_pron_cantonese", out var p9) && p9.GetBoolean();
            bool autoMt = !root.TryGetProperty("lyric_auto_machine_translate", out var p10) || p10.GetBoolean();
            LyricsView?.ApplyDisplayOptions(showTrans, showPron, pronEn, pronZh, pronYue, autoMt);
        }
        catch { }
    }

    private static string GetFriendlyMusicAppName(string key) => key.ToLowerInvariant() switch
    {
        "spotify" => "Spotify",
        "netease" => "网易云音乐",
        "qqmusic" => "QQ 音乐",
        "applemusic" => "Apple Music",
        "kugou" => "酷狗音乐",
        "kuwo" => "酷我音乐",
        "qishui" => "汽水音乐",
        "lxmusic" => "洛雪音乐",
        "youtubemusic" => "YouTube Music",
        "tidal" => "TIDAL",
        "foobar2000" => "foobar2000",
        _ => key,
    };

    private async void StatusBadgeBtn_Click(object sender, RoutedEventArgs e)
    {
        if (Content is not FrameworkElement root || RootGrid == null) return;
        if (root.FindName("MusicSourceMenuOverlay") is not Grid overlay
            || root.FindName("MusicSourceMenuCard") is not LiquidGlassControl card
            || root.FindName("MusicSourceMenuItemsPanel") is not StackPanel panel) return;

        if (overlay.Visibility == Visibility.Visible)
        {
            overlay.Visibility = Visibility.Collapsed;
            return;
        }

        panel.Children.Clear();
        var options = new List<(string Key, string Label, string? Sub)>
        {
            ("", "自动连接音乐软件", "已自动屏蔽微信视频号与短视频"),
        };

        string sessionsJson = await Task.Run(() => NativeCore.ConsumeUtf8(NativeCore.spinora_l1_smtc_list_sessions_json()));
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var doc = JsonDocument.Parse(sessionsJson);
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                string key = el.TryGetProperty("appKey", out var kp) ? kp.GetString() ?? "" : "";
                string name = el.TryGetProperty("appName", out var np) ? np.GetString() ?? "" : "";
                string title = el.TryGetProperty("title", out var tp) ? tp.GetString() ?? "" : "";
                bool playing = el.TryGetProperty("isPlaying", out var pp) && pp.GetBoolean();
                if (string.IsNullOrEmpty(key) || !seenKeys.Add(key)) continue;
                options.Add((key, $"{(playing ? "▶ " : "")}{name}", string.IsNullOrWhiteSpace(title) ? "当前已运行音乐源" : title));
            }
        }
        catch { }

        (string Key, string Name)[] presets =
        {
            ("spotify", "仅连接 Spotify"),
            ("netease", "仅连接 网易云音乐"),
            ("qqmusic", "仅连接 QQ 音乐"),
            ("applemusic", "仅连接 Apple Music"),
            ("kugou", "仅连接 酷狗音乐"),
            ("kuwo", "仅连接 酷我音乐"),
            ("qishui", "仅连接 汽水音乐"),
        };
        foreach (var (k, n) in presets)
        {
            if (seenKeys.Add(k))
            {
                options.Add((k, n, null));
            }
        }

        foreach (var (key, label, sub) in options)
        {
            bool active = string.Equals(_preferredApp ?? "", key, StringComparison.OrdinalIgnoreCase);
            var stack = new StackPanel
            {
                Spacing = 1,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            stack.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 12.5,
                FontWeight = active ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = new SolidColorBrush(_currentPalette.AdaptiveTextPrimary),
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            if (!string.IsNullOrWhiteSpace(sub))
            {
                stack.Children.Add(new TextBlock
                {
                    Text = sub,
                    FontSize = 10.5,
                    Foreground = new SolidColorBrush(_currentPalette.AdaptiveTextSecondary),
                    TextAlignment = TextAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
            }

            string capturedKey = key;
            var btn = new Button
            {
                Content = stack,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(10, 7, 10, 7),
                CornerRadius = new CornerRadius(13),
                BorderThickness = new Thickness(0),
                Background = new SolidColorBrush(active
                    ? Color.FromArgb(68, 255, 255, 255)
                    : Colors.Transparent),
            };
            btn.Click += (_, _) =>
            {
                _preferredApp = capturedKey;
                overlay.Visibility = Visibility.Collapsed;
                _ = PollSmtcAsync();
            };
            panel.Children.Add(btn);
        }

        if (root.FindName("StatusBadgePill") is FrameworkElement badge)
        {
            var pt = badge.TransformToVisual(RootGrid).TransformPoint(new Point(0, 0));
            double left = Math.Clamp(pt.X + (badge.ActualWidth - card.Width) * 0.5, 12, Math.Max(12, RootGrid.ActualWidth - card.Width - 12));
            card.Margin = new Thickness(left, pt.Y + badge.ActualHeight + 8, 0, 0);
        }
        overlay.Visibility = Visibility.Visible;
        card.NotifyContentChanged();
        AtriumMotion.AnimatePopOpen(card, 0.5f, 0.0f);
    }

    public async Task RunSelfVerifyScreenshotsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        _lastHudActivityTick = Stopwatch.GetTimestamp();
        if (_hudHidden) SetHudVisible(true);
        _lastTopRightActivityTick = _lastHudActivityTick;
        _topRightHideDelaySecs = 4.0;
        if (_topRightHidden) SetTopRightVisible(true);
        await ApplySliderThumbVisualAsync();
        SyncAtriumSceneState();
        await Task.Delay(750);
        await SaveRootGridPngAsync(IoPath.Combine(outDir, "verify_1_main_1280.png"));

        // Verify Cassette (3) vs Vinyl (1) vs Gramophone (2) anchor point & default size alignment
        foreach (var (mIdx, mName) in new[] { (3u, "cassette"), (1u, "vinyl"), (2u, "gramophone") })
        {
            SwitchCarrierMode(mIdx);
            await Task.Delay(750);
            await SaveRootGridPngAsync(IoPath.Combine(outDir, $"verify_carrier_{mName}.png"));
        }
        SwitchCarrierMode(0u);
        await Task.Delay(400);

        // Black-box test: Pure White Tint vs Manual Swatch (Rose #FFD0DC) vs Follow-Cover Dynamic Tint (Amber #F5A848)
        {
            var savedMat = AtriumGlassSettings.Current.Clone();
            var savedCardMat = AtriumGlassSettings.PlayerCardCurrent.Clone();
            var savedCoverTint = AtriumGlassSettings.LatestCoverTint;
            var savedCardTint = PlayerCard?.TintColor ?? Colors.White;

            _lastHudActivityTick = Stopwatch.GetTimestamp();
            if (_hudHidden) SetHudVisible(true);
            var mWhite = savedMat.Clone();
            mWhite.Tint = 0xFFFFFF;
            mWhite.FollowCoverTint = false;
            AtriumGlassSettings.ApplyLive(mWhite);
            AtriumGlassSettings.ApplyPlayerCardLive(mWhite);
            await Task.Delay(450);
            await SaveRootGridPngAsync(IoPath.Combine(outDir, "verify_tint_white.png"));

            _lastHudActivityTick = Stopwatch.GetTimestamp();
            if (_hudHidden) SetHudVisible(true);
            // Independent PlayerCard test: tint ONLY PlayerCard (cool blue 60%) while TopBar stays pure white!
            var mCardOnly = savedCardMat.Clone();
            mCardOnly.Tint = 0x6BB5FF;
            mCardOnly.TintStrength = 0.60;
            mCardOnly.FollowCoverTint = false;
            AtriumGlassSettings.ApplyLive(mWhite);
            AtriumGlassSettings.ApplyPlayerCardLive(mCardOnly);
            await Task.Delay(450);
            await SaveRootGridPngAsync(IoPath.Combine(outDir, "verify_card_independent.png"));

            _lastHudActivityTick = Stopwatch.GetTimestamp();
            if (_hudHidden) SetHudVisible(true);
            var amberCover = Color.FromArgb(255, 245, 168, 72);
            AtriumGlassSettings.SetLatestCoverTint(amberCover);
            PlayerCard?.UpdateTint(amberCover);
            var mCover = savedMat.Clone();
            mCover.Tint = 0xFFFFFF;
            mCover.FollowCoverTint = true;
            AtriumGlassSettings.ApplyLive(mCover);
            AtriumGlassSettings.ApplyPlayerCardLive(mCover);
            await Task.Delay(450);
            await SaveRootGridPngAsync(IoPath.Combine(outDir, "verify_tint_cover_follow.png"));

            AtriumGlassSettings.SetLatestCoverTint(savedCoverTint);
            PlayerCard?.UpdateTint(savedCardTint);
            AtriumGlassSettings.ApplyLive(savedMat);
            AtriumGlassSettings.ApplyPlayerCardLive(savedCardMat);
            await Task.Delay(250);
        }

        // Verify Slider Thumb right-click picker overlay positioned cleanly without bottom clipping
        if (RootGrid?.FindName("SliderThumbMenuOverlay") is Grid stOverlay && RootGrid.FindName("SliderThumbMenuCard") is LiquidGlassControl stCard)
        {
            UpdateSliderThumbPickerSelection();
            stCard.Margin = new Thickness(60, 240, 0, 0);
            stOverlay.Visibility = Visibility.Visible;
            stOverlay.UpdateLayout();
            double safeTop = Math.Clamp(RootGrid.ActualHeight - (stCard.ActualHeight > 20 ? stCard.ActualHeight : 300.0) - 24.0, 62.0, Math.Max(62.0, RootGrid.ActualHeight - 310.0));
            stCard.Margin = new Thickness(60, safeTop, 0, 0);
            stCard.NotifyContentChanged();
            await Task.Delay(450);
            await SaveRootGridPngAsync(IoPath.Combine(outDir, "verify_2_thumb_picker.png"));
            stOverlay.Visibility = Visibility.Collapsed;
        }

        // Verify stepped narrow responsive top-bar tiers (880 -> Tier 1, 720 -> Tier 2, 600 -> Tier 3)
        if (_appWindow != null && RootGrid != null)
        {
            var origSize = _appWindow.Size;
            double scale = Math.Max(1.0, RootGrid.XamlRoot?.RasterizationScale ?? 1.0);
            foreach (int dipW in new[] { 880, 720, 600 })
            {
                _appWindow.Resize(new Windows.Graphics.SizeInt32((int)Math.Round(dipW * scale), origSize.Height));
                await Task.Delay(400);
                await SaveRootGridPngAsync(IoPath.Combine(outDir, $"verify_top_w{dipW}.png"));
            }
            _appWindow.Resize(origSize);
            await Task.Delay(400);
        }

        var settingsDlg = new SettingsDialog();
        var tSet = ShowDialogSafeAsync(settingsDlg);
        await Task.Delay(650);
        await SaveRootGridPngAsync(IoPath.Combine(outDir, "verify_3_settings_menu.png"));

        settingsDlg.OpenLiquidGlassForVerify();
        await Task.Delay(900);
        await SaveRootGridPngAsync(IoPath.Combine(outDir, "verify_4_liquid_glass.png"));

        settingsDlg.OpenIslandGlassForVerify();
        await Task.Delay(900);
        await SaveRootGridPngAsync(IoPath.Combine(outDir, "verify_5_island_glass.png"));

        settingsDlg.OpenLyricsSettingsForVerify();
        await Task.Delay(650);
        await SaveRootGridPngAsync(IoPath.Combine(outDir, "verify_9_settings_lyrics.png"));

        settingsDlg.SaveConfig();
        settingsDlg.StopPreviewWorkers();
        _closeActiveVerifyModal?.Invoke();
        await tSet;
        await Task.Delay(350);

        var shareDlg = new SongShareDialog(_currentTrackTitle, _currentTrackArtist, _currentTrackAlbum, _lastArtworkBytes);
        var tShare = ShowDialogSafeAsync(shareDlg);
        await Task.Delay(650);
        await SaveRootGridPngAsync(IoPath.Combine(outDir, "verify_6_song_share.png"));
        _closeActiveVerifyModal?.Invoke();
        await tShare;
        await Task.Delay(350);

        var sampleLines = new List<string>
        {
            "Work it, make it, do it, makes us",
            "Harder, better, faster, stronger",
            "More than, hour, hour, never",
            "Ever, after, work is, over",
            "Work it harder, make it better",
            "Do it faster, makes us stronger",
            "More than ever, hour after hour",
            "Work is never over",
            "Our work is never over",
            "Harder, better, faster, stronger (Live)",
        };
        var lyricsDlg = new LyricsShareDialog(_currentTrackTitle, _currentTrackArtist, "Harder, better, faster, stronger\nWork it harder, make it better", _lastArtworkBytes, _currentPalette, sampleLines);
        var tLyrics = ShowDialogSafeAsync(lyricsDlg);
        await Task.Delay(750);
        lyricsDlg.ApplyPresetForVerify(0); // Showcase upgraded 流体极光 + 星尘微雨
        await Task.Delay(350);
        await SaveRootGridPngAsync(IoPath.Combine(outDir, "verify_7_lyrics_studio.png"));
        lyricsDlg.OpenAlignDropdownForVerify();
        await Task.Delay(450);
        await SaveRootGridPngAsync(IoPath.Combine(outDir, "verify_7b_lyrics_dropdown.png"));
        _closeActiveVerifyModal?.Invoke();
        await tLyrics;
        await Task.Delay(350);

        var giftDlg = new GiftBoxDialog(_currentTrackTitle, _currentTrackArtist);
        var tGift = ShowDialogSafeAsync(giftDlg);
        await Task.Delay(650);
        await SaveRootGridPngAsync(IoPath.Combine(outDir, "verify_8_gift_box.png"));
        _closeActiveVerifyModal?.Invoke();
        await tGift;
    }

    private Action? _closeActiveVerifyModal;

    private async Task SaveRootGridPngAsync(string filePath)
    {
        if (RootGrid == null) return;
        var rtb = new RenderTargetBitmap();
        await rtb.RenderAsync(RootGrid);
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

    private async void SettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SettingsDialog();
        await ShowDialogSafeAsync(dlg);
        dlg.SaveConfig();
        dlg.StopPreviewWorkers();
        _convertToSimplified = dlg.ConvertToSimplified;
    }

    private async void PlayPauseBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isSendingControl) return;
        _isSendingControl = true;
        try
        {
            bool nextPlaying = !_isPlaying;
            _optimisticPlaying = nextPlaying;
            _isPlaying = nextPlaying;
            long nowTick = Stopwatch.GetTimestamp();
            _syncBasePosMs = _positionMs;
            _syncBaseTick = nowTick;
            _controlGraceUntilTick = nowTick + (long)(Stopwatch.Frequency * 0.65);

            // Instant tactile feedback on button, 3D disc, and Dynamic Island
            if (PlayPauseBtn != null)
            {
                PlayPauseBtn.Content = nextPlaying ? "\uE769" : "\uE768";
                SpringHelper.AnimateScale(PlayPauseBtn, 1.0f, 0.58f, 44, new System.Numerics.Vector3((float)(PlayPauseBtn.ActualWidth * 0.5), (float)(PlayPauseBtn.ActualHeight * 0.5), 0f));
            }
            NativeCore.spinora_l3_set_playing(nextPlaying);
            NativeCore.spinora_l2_set_power_state(nextPlaying, false, 0);

            string cmd = nextPlaying ? "play" : "pause";
            string? pref = string.IsNullOrEmpty(_preferredApp) ? null : _preferredApp;
            await Task.Run(() => NativeCore.ConsumeUtf8(NativeCore.spinora_l1_smtc_query_json(cmd, pref)));
            await Task.Delay(380);
            await PollSmtcAsync();
        }
        finally
        {
            _isSendingControl = false;
        }
    }

    private async void PrevBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isSendingControl) return;
        _isSendingControl = true;
        try
        {
            if (sender is FrameworkElement fe)
            {
                SpringHelper.AnimateScale(fe, 1.0f, 0.60f, 42, new System.Numerics.Vector3((float)(fe.ActualWidth * 0.5), (float)(fe.ActualHeight * 0.5), 0f));
            }
            // Immediately clear previous song's dynamic video cover before skipping
            _motionVideoCts?.Cancel();
            _motionVideoTrackKey = "";
            HideMotionVideoOverlay();
            string? pref = string.IsNullOrEmpty(_preferredApp) ? null : _preferredApp;
            await Task.Run(() => NativeCore.ConsumeUtf8(NativeCore.spinora_l1_smtc_query_json("prev", pref)));
            await Task.Delay(320);
            await PollSmtcAsync();
        }
        finally
        {
            _isSendingControl = false;
        }
    }

    private async void NextBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isSendingControl) return;
        _isSendingControl = true;
        try
        {
            if (sender is FrameworkElement fe)
            {
                SpringHelper.AnimateScale(fe, 1.0f, 0.60f, 42, new System.Numerics.Vector3((float)(fe.ActualWidth * 0.5), (float)(fe.ActualHeight * 0.5), 0f));
            }
            // Immediately clear previous song's dynamic video cover before skipping
            _motionVideoCts?.Cancel();
            _motionVideoTrackKey = "";
            HideMotionVideoOverlay();
            string? pref = string.IsNullOrEmpty(_preferredApp) ? null : _preferredApp;
            await Task.Run(() => NativeCore.ConsumeUtf8(NativeCore.spinora_l1_smtc_query_json("next", pref)));
            await Task.Delay(320);
            await PollSmtcAsync();
        }
        finally
        {
            _isSendingControl = false;
        }
    }

    private void Stage_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_leftStageGrid == null) return;
        _isDragging = true;
        var curPt = e.GetCurrentPoint(_leftStageGrid);
        _lastPtr = curPt.Position;
        _leftStageGrid.CapturePointer(e.Pointer);

        float normX = (float)Math.Clamp(_lastPtr.X / Math.Max(1.0, _leftStageGrid.ActualWidth), 0.0, 1.0);
        float normY = (float)Math.Clamp(_lastPtr.Y / Math.Max(1.0, _leftStageGrid.ActualHeight), 0.0, 1.0);
        int btnFlags = (curPt.Properties.IsLeftButtonPressed ? 1 : 0)
            | (curPt.Properties.IsRightButtonPressed ? 2 : 0)
            | (e.KeyModifiers.HasFlag(VirtualKeyModifiers.Shift) ? 4 : 0);

        NativeCore.spinora_l3_pointer_event(0, e.Pointer.PointerId, normX, normY, 0.0f, 0.0f, btnFlags);
        NativeCore.spinora_l2_set_power_state(_isPlaying, false, 2);
        RenderStageFrame(0.016f);
    }

    private void Stage_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging || _leftStageGrid == null) return;
        var curPt = e.GetCurrentPoint(_leftStageGrid);
        var pt = curPt.Position;
        float dx = (float)(pt.X - _lastPtr.X);
        float dy = (float)(pt.Y - _lastPtr.Y);
        _lastPtr = pt;

        float normX = (float)Math.Clamp(pt.X / Math.Max(1.0, _leftStageGrid.ActualWidth), 0.0, 1.0);
        float normY = (float)Math.Clamp(pt.Y / Math.Max(1.0, _leftStageGrid.ActualHeight), 0.0, 1.0);
        int btnFlags = (curPt.Properties.IsLeftButtonPressed ? 1 : 0)
            | (curPt.Properties.IsRightButtonPressed ? 2 : 0)
            | (e.KeyModifiers.HasFlag(VirtualKeyModifiers.Shift) ? 4 : 0);

        NativeCore.spinora_l3_pointer_event(1, e.Pointer.PointerId, normX, normY, dx, dy, btnFlags);
        NativeCore.spinora_l2_set_power_state(_isPlaying, false, 2);
        RenderStageFrame(0.016f);
    }

    private void Stage_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_leftStageGrid == null) return;
        _isDragging = false;
        var pt = e.GetCurrentPoint(_leftStageGrid).Position;
        float normX = (float)Math.Clamp(pt.X / Math.Max(1.0, _leftStageGrid.ActualWidth), 0.0, 1.0);
        float normY = (float)Math.Clamp(pt.Y / Math.Max(1.0, _leftStageGrid.ActualHeight), 0.0, 1.0);

        int stageAction = NativeCore.spinora_l3_pointer_event(2, e.Pointer.PointerId, normX, normY, 0.0f, 0.0f, 0);
        _leftStageGrid.ReleasePointerCapture(e.Pointer);
        NativeCore.spinora_l2_set_power_state(_isPlaying, false, 2);
        RenderStageFrame(0.016f);

        if (stageAction == 10) PlayPauseBtn_Click(sender, new RoutedEventArgs());
        else if (stageAction == 11) PrevBtn_Click(sender, new RoutedEventArgs());
        else if (stageAction == 12) NextBtn_Click(sender, new RoutedEventArgs());
    }

    private void Stage_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (_leftStageGrid == null) return;
        int delta = e.GetCurrentPoint(_leftStageGrid).Properties.MouseWheelDelta;
        NativeCore.spinora_l3_pointer_wheel(delta);
        NativeCore.spinora_l2_set_power_state(_isPlaying, false, 2);
        RenderStageFrame(0.016f);
    }

    private void Stage_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (_leftStageGrid == null) return;
        var pt = e.GetPosition(_leftStageGrid);
        float normX = (float)Math.Clamp(pt.X / Math.Max(1.0, _leftStageGrid.ActualWidth), 0.0, 1.0);
        float normY = (float)Math.Clamp(pt.Y / Math.Max(1.0, _leftStageGrid.ActualHeight), 0.0, 1.0);

        NativeCore.spinora_l3_pointer_event(3, 0, normX, normY, 0.0f, 0.0f, 1);
        NativeCore.spinora_l2_set_power_state(_isPlaying, false, 2);
        RenderStageFrame(0.016f);
    }

    private static bool IsInsideInteractiveControl(DependencyObject obj)
    {
        var cur = obj;
        while (cur != null)
        {
            if (cur is Button || cur is Slider || cur is TextBox || cur is ComboBox) return true;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

    // ============================================================================
    // COVER RIGHT-CLICK LIQUID GLASS CONTEXT MENU (Force Reload Motion / HD Cover)
    // ============================================================================

    private void InitializeMvAndCoverContextUi(FrameworkElement root)
    {
        if (_coverContextMenuOverlay != null)
        {
            _coverContextMenuOverlay.PointerPressed += (_, e) =>
            {
                if (ReferenceEquals(e.OriginalSource, _coverContextMenuOverlay))
                {
                    _coverContextMenuOverlay.Visibility = Visibility.Collapsed;
                }
            };
        }

        WireClick(root, "BtnCtxReloadMotionCover", (_, _) =>
        {
            if (_coverContextMenuOverlay != null) _coverContextMenuOverlay.Visibility = Visibility.Collapsed;
            if (_currentCarrierMode != 4) SwitchCarrierMode(4);
            _motionVideoTrackKey = "";
            if (!string.IsNullOrWhiteSpace(_currentTrackTitle))
            {
                _ = TryLoadMotionVideoCoverAsync(_currentTrackTitle, _currentTrackArtist, _currentTrackAlbum, _latestSmtcFp16, forceRefresh: true);
            }
        });
        WireClick(root, "BtnCtxReloadHdStatic", (_, _) =>
        {
            if (_coverContextMenuOverlay != null) _coverContextMenuOverlay.Visibility = Visibility.Collapsed;
            ForceReloadHdStaticCover();
        });
        WireClick(root, "BtnCtxOpenMv", (_, _) =>
        {
            if (_coverContextMenuOverlay != null) _coverContextMenuOverlay.Visibility = Visibility.Collapsed;
            SwitchCarrierMode(5);
        });
        WireClick(root, "BtnCtxOpenLyricsShare", (s, e) =>
        {
            if (_coverContextMenuOverlay != null) _coverContextMenuOverlay.Visibility = Visibility.Collapsed;
            LyricsShareBtn_Click(s, e);
        });
        WireClick(root, "BtnCtxOpenSongShare", (s, e) =>
        {
            if (_coverContextMenuOverlay != null) _coverContextMenuOverlay.Visibility = Visibility.Collapsed;
            SongShareBtn_Click(s, e);
        });

        // MV Theater Top-Right Liquid Glass Controls
        WireClick(root, "BtnMvSwitchSource", (_, _) =>
        {
            if (_mvCandidates.Count <= 1) return;
            _mvActiveIndex = (_mvActiveIndex + 1) % _mvCandidates.Count;
            _ = PlayMvCandidateAsync(_mvCandidates[_mvActiveIndex]);
        });
        WireClick(root, "BtnMvAudioMode", (_, _) =>
        {
            _mvOriginalAudioMode = !_mvOriginalAudioMode;
            ApplyMvAudioMode();
        });
        WireClick(root, "BtnMvOffsetMinus", (_, _) =>
        {
            _mvOffsetSec = Math.Clamp(_mvOffsetSec - 1.0, -30.0, 30.0);
            UpdateMvControlLabels();
            SyncMvPositionDrift(forceSeek: true);
        });
        WireClick(root, "BtnMvOffsetPlus", (_, _) =>
        {
            _mvOffsetSec = Math.Clamp(_mvOffsetSec + 1.0, -30.0, 30.0);
            UpdateMvControlLabels();
            SyncMvPositionDrift(forceSeek: true);
        });
        WireClick(root, "BtnMvLayoutToggle", (_, _) =>
        {
            _mvSplitLyricsMode = !_mvSplitLyricsMode;
            ApplyMvLayoutMode();
        });
        WireClick(root, "BtnMvRefresh", (_, _) =>
        {
            _mvLoadedTrackKey = "";
            _ = TryLoadMvForCurrentTrackAsync(forceRefresh: true);
        });
    }

    private void RootGrid_CoverRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (e.Handled || RootGrid == null || _coverContextMenuOverlay == null || _coverContextMenuCard == null) return;
        if (_dialogOpen || _playlistsGallery?.Visibility == Visibility.Visible) return;
        if (e.OriginalSource is DependencyObject dep && IsInsideInteractiveControl(dep)) return;

        var pt = e.GetPosition(RootGrid);
        // Ignore top title bar strip (y < 58)
        if (pt.Y < 58) return;

        if (_txtCoverCtxHeader != null)
        {
            _txtCoverCtxHeader.Text = string.IsNullOrWhiteSpace(_currentTrackTitle)
                ? "封面与视觉源"
                : $"{_currentTrackTitle} · 视觉源";
        }

        double menuW = _coverContextMenuCard.Width > 10 ? _coverContextMenuCard.Width : 216;
        double menuH = 210;
        double left = Math.Clamp(pt.X, 12, Math.Max(12, RootGrid.ActualWidth - menuW - 12));
        double top = Math.Clamp(pt.Y, 60, Math.Max(60, RootGrid.ActualHeight - menuH - 12));

        _coverContextMenuCard.Margin = new Thickness(left, top, 0, 0);
        _coverContextMenuOverlay.Visibility = Visibility.Visible;
        _coverContextMenuCard.NotifyContentChanged();
        AtriumMotion.AnimatePopOpen(_coverContextMenuCard, 0.2f, 0.0f);
        e.Handled = true;
    }

    private void ForceReloadHdStaticCover()
    {
        if (string.IsNullOrWhiteSpace(_currentTrackTitle)) return;
        try
        {
            string key = BuildCoverCacheKey(_currentTrackTitle, _currentTrackArtist, _currentTrackAlbum);
            lock (HdCoverMemCache)
            {
                HdCoverMemCache.Remove(key);
                HdCoverMemLru.Remove(key);
            }
            string diskFile = IoPath.Combine(AtriumGlassSettings.GetEffectiveCoverCacheDir(), $"{key}.jpg");
            if (File.Exists(diskFile)) File.Delete(diskFile);
        }
        catch { }

        _hdArtworkTrackKey = "";
        if (_latestSmtcFp16 != null)
        {
            string hdKey = $"{_currentTrackTitle}|{_currentTrackArtist}";
            _hdArtworkTrackKey = hdKey;
            _ = TryUpgradeHdArtworkAsync(_currentTrackTitle, _currentTrackArtist, _currentTrackAlbum, _latestSmtcFp16, hdKey);
        }
    }

    // ============================================================================
    // MV THEATER ENGINE (Mode == 5: NetEase / Bilibili 1080P MP4 + YouTube HD)
    // ============================================================================

    private void UpdateMvControlLabels()
    {
        if (_btnMvAudioMode != null)
        {
            _btnMvAudioMode.Content = _mvOriginalAudioMode ? "MV 原声独享" : "静音同步原声";
            _btnMvAudioMode.Background = new SolidColorBrush(_mvOriginalAudioMode
                ? Color.FromArgb(88, 168, 85, 247)
                : Color.FromArgb(34, 255, 255, 255));
        }
        if (_txtMvOffset != null)
        {
            _txtMvOffset.Text = _mvOffsetSec >= 0 ? $"+{_mvOffsetSec:0}s" : $"{_mvOffsetSec:0}s";
        }
        if (_btnMvLayoutToggle != null)
        {
            _btnMvLayoutToggle.Content = _mvSplitLyricsMode ? "切换宽幕剧场" : "歌词分栏";
        }
        if (_btnMvSwitchSource != null)
        {
            if (_mvCandidates.Count > 0 && _mvActiveIndex >= 0 && _mvActiveIndex < _mvCandidates.Count)
            {
                var c = _mvCandidates[_mvActiveIndex];
                string countHint = _mvCandidates.Count > 1 ? $" ({_mvActiveIndex + 1}/{_mvCandidates.Count})" : "";
                _btnMvSwitchSource.Content = $"{c.SourceLabel}{countHint}";
            }
            else
            {
                _btnMvSwitchSource.Content = "片源: 暂无官方 MV";
            }
        }
    }

    private void ApplyMvLayoutMode()
    {
        if (_currentCarrierMode != 5) return;
        if (_rightStageGrid != null)
        {
            _rightStageGrid.Visibility = _mvSplitLyricsMode ? Visibility.Visible : Visibility.Collapsed;
        }
        if (_mvVideoViewportHost != null && RootGrid != null)
        {
            if (_mvSplitLyricsMode)
            {
                double rightReserve = Math.Min(490.0, RootGrid.ActualWidth * 0.38);
                _mvVideoViewportHost.Margin = new Thickness(24, 64, rightReserve + 24, 200);
            }
            else
            {
                _mvVideoViewportHost.Margin = new Thickness(0, 0, 0, 0);
            }
        }
        UpdateMvControlLabels();
    }

    private void ApplyMvAudioMode()
    {
        UpdateMvControlLabels();
        if (_mvOriginalAudioMode)
        {
            // Pause external Spotify/NetEase music via SMTC so MV audio plays cleanly without clashing!
            if (_isPlaying)
            {
                _ = Task.Run(() => NativeCore.ConsumeUtf8(NativeCore.spinora_l1_smtc_query_json("pause", _preferredApp)));
            }
            if (_mvNativePlayer != null)
            {
                _mvNativePlayer.IsMuted = false;
                _mvNativePlayer.Volume = 0.85;
                _mvNativePlayer.Play();
            }
            else if (_mvWebView?.Visibility == Visibility.Visible && _mvCandidates.Count > _mvActiveIndex)
            {
                _ = PlayMvCandidateAsync(_mvCandidates[_mvActiveIndex]);
            }
        }
        else
        {
            if (_mvNativePlayer != null)
            {
                _mvNativePlayer.IsMuted = true;
                _mvNativePlayer.Volume = 0.0;
            }
            else if (_mvWebView?.Visibility == Visibility.Visible && _mvCandidates.Count > _mvActiveIndex)
            {
                _ = PlayMvCandidateAsync(_mvCandidates[_mvActiveIndex]);
            }
            SyncMvPlaybackWithMusic();
        }
    }

    private void SyncMvPlaybackWithMusic()
    {
        if (_currentCarrierMode != 5 || _mvOriginalAudioMode || _mvNativePlayer == null) return;
        try
        {
            if (_isPlaying)
            {
                SyncMvPositionDrift(forceSeek: false);
                _mvNativePlayer.Play();
            }
            else
            {
                _mvNativePlayer.Pause();
            }
        }
        catch { }
    }

    private void SyncMvPositionDrift(bool forceSeek = false)
    {
        if (_currentCarrierMode != 5 || _mvOriginalAudioMode || _mvNativePlayer == null) return;
        try
        {
            var sess = _mvNativePlayer.PlaybackSession;
            if (sess.NaturalDuration <= TimeSpan.FromSeconds(5)) return;
            double targetSec = Math.Clamp((_positionMs / 1000.0) + _mvOffsetSec, 0.0, Math.Max(0.5, sess.NaturalDuration.TotalSeconds - 0.5));
            double drift = Math.Abs(sess.Position.TotalSeconds - targetSec);
            if (forceSeek || drift > 2.2)
            {
                sess.Position = TimeSpan.FromSeconds(targetSec);
            }
        }
        catch { }
    }

    private void StopMvTheaterPlayback(bool resumeExternalIfNeeded)
    {
        _mvCts?.Cancel();
        try
        {
            if (_mvNativePlayer != null)
            {
                _mvNativePlayer.Pause();
                _mvNativePlayer.Source = null;
            }
            _mvMediaSource?.Dispose();
            _mvMediaSource = null;
        }
        catch { }
        try
        {
            if (_mvWebView != null)
            {
                _mvWebView.Visibility = Visibility.Collapsed;
                if (_mvWebViewInitialized && _mvWebView.CoreWebView2 != null)
                {
                    _mvWebView.CoreWebView2.Navigate("about:blank");
                }
            }
        }
        catch { }
        if (_mvVideoFrameImage != null) _mvVideoFrameImage.Source = null;
        unsafe { NativeCore.spinora_glass_upload_motion_video_bgra(null, 0, 0, 0f, 1f, 0f); }

        if (resumeExternalIfNeeded && _mvOriginalAudioMode)
        {
            _mvOriginalAudioMode = false;
            if (!_isPlaying)
            {
                _ = Task.Run(() => NativeCore.ConsumeUtf8(NativeCore.spinora_l1_smtc_query_json("play", _preferredApp)));
            }
        }
    }

    private async Task TryLoadMvForCurrentTrackAsync(bool forceRefresh)
    {
        if (_currentCarrierMode != 5) return;
        if (string.IsNullOrWhiteSpace(_currentTrackTitle))
        {
            if (_mvStatusOverlay != null) _mvStatusOverlay.Visibility = Visibility.Visible;
            if (_mvStatusText != null) _mvStatusText.Text = "播放任意歌曲后，Spinora 将自动为您匹配官方高清 MV";
            UpdateMvControlLabels();
            return;
        }

        string trackKey = $"{_currentTrackTitle}|{_currentTrackArtist}";
        if (!forceRefresh && trackKey == _mvLoadedTrackKey && _mvCandidates.Count > 0)
        {
            UpdateMvControlLabels();
            return;
        }

        _mvCts?.Cancel();
        var cts = new CancellationTokenSource();
        _mvCts = cts;
        var ct = cts.Token;

        _mvCandidates.Clear();
        _mvActiveIndex = 0;
        _mvOffsetSec = 0.0;
        if (_mvStatusOverlay != null) _mvStatusOverlay.Visibility = Visibility.Visible;
        if (_mvStatusText != null) _mvStatusText.Text = $"正在多源检索《{_currentTrackTitle}》官方高清 MV (网易云 · Bilibili · YouTube)...";
        UpdateMvControlLabels();

        try
        {
            string title = _currentTrackTitle;
            string artist = _currentTrackArtist;
            string json = await Task.Run(() =>
                NativeCore.ConsumeUtf8(NativeCore.spinora_l1_resolve_mv_json(title, artist, forceRefresh)), ct);
            if (ct.IsCancellationRequested || _currentCarrierMode != 5) return;

            var parsed = new List<MvCandidateItem>();
            if (!string.IsNullOrWhiteSpace(json))
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("candidates", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in arr.EnumerateArray())
                    {
                        parsed.Add(new MvCandidateItem
                        {
                            Source = el.TryGetProperty("source", out var s) ? s.GetString() ?? "" : "",
                            SourceLabel = el.TryGetProperty("source_label", out var sl) ? sl.GetString() ?? "" : "",
                            Title = el.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "",
                            Artist = el.TryGetProperty("artist", out var a) ? a.GetString() ?? "" : "",
                            StreamUrl = el.TryGetProperty("stream_url", out var su) ? su.GetString() ?? "" : "",
                            EmbedUrl = el.TryGetProperty("embed_url", out var eu) ? eu.GetString() ?? "" : "",
                            StreamType = el.TryGetProperty("stream_type", out var st) ? st.GetString() ?? "mp4" : "mp4",
                            DurationSec = el.TryGetProperty("duration_sec", out var ds) ? ds.GetUInt32() : 0,
                        });
                    }
                }
            }

            if (ct.IsCancellationRequested || _currentCarrierMode != 5) return;
            _mvLoadedTrackKey = trackKey;
            _mvCandidates = parsed;
            _mvActiveIndex = 0;

            if (_mvCandidates.Count == 0)
            {
                if (_mvStatusOverlay != null) _mvStatusOverlay.Visibility = Visibility.Visible;
                if (_mvStatusText != null) _mvStatusText.Text = $"暂未检索到《{title}》的官方 MV（可点击右上角刷新重试，或切回动态封面）";
                UpdateMvControlLabels();
                return;
            }

            UpdateMvControlLabels();
            await PlayMvCandidateAsync(_mvCandidates[0]);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (_mvStatusOverlay != null) _mvStatusOverlay.Visibility = Visibility.Visible;
            if (_mvStatusText != null) _mvStatusText.Text = $"MV 检索异常：{ex.Message}";
        }
    }

    private Windows.Media.Playback.MediaPlayer EnsureMvNativePlayer()
    {
        if (_mvNativePlayer != null) return _mvNativePlayer;
        var mp = new Windows.Media.Playback.MediaPlayer
        {
            IsMuted = !_mvOriginalAudioMode,
            Volume = _mvOriginalAudioMode ? 0.85 : 0.0,
            IsLoopingEnabled = true,
            AutoPlay = true,
            IsVideoFrameServerEnabled = true,
        };
        mp.CommandManager.IsEnabled = false;
        mp.MediaOpened += (_, _) =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_currentCarrierMode != 5) return;
                if (_mvStatusOverlay != null) _mvStatusOverlay.Visibility = Visibility.Collapsed;
                SyncMvPositionDrift(forceSeek: true);
                if (!_mvOriginalAudioMode && !_isPlaying) mp.Pause();
            });
        };
        mp.MediaFailed += (_, _) =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_currentCarrierMode != 5) return;
                // Auto-fallback to next MV candidate if current direct stream fails!
                if (_mvActiveIndex + 1 < _mvCandidates.Count)
                {
                    _mvActiveIndex++;
                    _ = PlayMvCandidateAsync(_mvCandidates[_mvActiveIndex]);
                }
                else if (_mvStatusOverlay != null && _mvStatusText != null)
                {
                    _mvStatusOverlay.Visibility = Visibility.Visible;
                    _mvStatusText.Text = "当前片源无法解码，请点击右上角切换其他 MV 源";
                }
            });
        };
        mp.VideoFrameAvailable += OnMvVideoFrameAvailable;
        _mvNativePlayer = mp;
        return mp;
    }

    private void OnMvVideoFrameAvailable(Windows.Media.Playback.MediaPlayer sender, object args)
    {
        Interlocked.Exchange(ref _mvHasUnreadFrame, 1);
        ScheduleMvFrameDrain(sender);
    }

    private void ScheduleMvFrameDrain(Windows.Media.Playback.MediaPlayer sender)
    {
        if (Interlocked.Exchange(ref _mvFramePending, 1) != 0) return;
        if (!DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                while (Interlocked.Exchange(ref _mvHasUnreadFrame, 0) != 0)
                {
                    RenderNextMvFrame(sender);
                }
            }
            catch { }
            finally
            {
                Interlocked.Exchange(ref _mvFramePending, 0);
                if (Volatile.Read(ref _mvHasUnreadFrame) != 0)
                {
                    ScheduleMvFrameDrain(sender);
                }
            }
        }))
        {
            Interlocked.Exchange(ref _mvFramePending, 0);
        }
    }

    private void RenderNextMvFrame(Windows.Media.Playback.MediaPlayer mp)
    {
        if (_currentCarrierMode != 5 || mp != _mvNativePlayer || _mvVideoFrameImage == null) return;
        uint natW = mp.PlaybackSession.NaturalVideoWidth;
        uint natH = mp.PlaybackSession.NaturalVideoHeight;
        if (natW < 16 || natH < 16) return;

        var device = CanvasDevice.GetSharedDevice();
        if (_mvFrameRt == null || _mvFrameRt.SizeInPixels.Width != natW || _mvFrameRt.SizeInPixels.Height != natH)
        {
            _mvFrameRt?.Dispose();
            _mvFrameRt = new CanvasRenderTarget(device, natW, natH, 96f);
            _mvImageSource = new CanvasImageSource(device, natW, natH, 96f);
            _mvVideoFrameImage.Source = _mvImageSource;
        }

        mp.CopyFrameToVideoSurface(_mvFrameRt);
        if (_mvImageSource != null)
        {
            using var ds = _mvImageSource.CreateDrawingSession(Colors.Transparent);
            ds.DrawImage(_mvFrameRt);
        }
        if (_mvStatusOverlay?.Visibility == Visibility.Visible)
        {
            _mvStatusOverlay.Visibility = Visibility.Collapsed;
        }

        // Feed live MV frame at ~30fps to Rust Liquid Glass shader so top bar & PlayerCard refract the MV in real time!
        long nowTick = Stopwatch.GetTimestamp();
        if ((nowTick - _lastMvGlassUploadTick) * 1000.0 / Stopwatch.Frequency >= 30.0)
        {
            _lastMvGlassUploadTick = nowTick;
            int gw = 480;
            int gh = Math.Max(16, ((int)Math.Round(gw * (double)natH / natW) + 1) & ~1);
            if (_mvGlassRt == null || _mvGlassRt.SizeInPixels.Width != (uint)gw || _mvGlassRt.SizeInPixels.Height != (uint)gh)
            {
                _mvGlassRt?.Dispose();
                _mvGlassRt = new CanvasRenderTarget(device, gw, gh, 96f);
            }
            using (var dsG = _mvGlassRt.CreateDrawingSession())
            {
                dsG.Clear(Colors.Black);
                dsG.DrawImage(_mvFrameRt, new Rect(0, 0, gw, gh), new Rect(0, 0, natW, natH), 1.0f, CanvasImageInterpolation.Linear);
            }
            byte[] px = _mvGlassRt.GetPixelBytes();
            float aspect = (float)natW / Math.Max(1f, natH);
            unsafe
            {
                fixed (byte* p = px)
                {
                    NativeCore.spinora_glass_upload_motion_video_bgra(p, (uint)gw, (uint)gh, 1.0f, aspect, 1.0f);
                }
            }
        }
    }

    private async Task PlayMvCandidateAsync(MvCandidateItem cand)
    {
        if (_currentCarrierMode != 5) return;
        UpdateMvControlLabels();

        if (cand.StreamType == "mp4" && !string.IsNullOrWhiteSpace(cand.StreamUrl))
        {
            if (_mvWebView != null)
            {
                _mvWebView.Visibility = Visibility.Collapsed;
                if (_mvWebViewInitialized && _mvWebView.CoreWebView2 != null)
                {
                    _mvWebView.CoreWebView2.Navigate("about:blank");
                }
            }
            if (_mvVideoFrameImage != null) _mvVideoFrameImage.Visibility = Visibility.Visible;
            if (_mvStatusOverlay != null) _mvStatusOverlay.Visibility = Visibility.Visible;
            if (_mvStatusText != null) _mvStatusText.Text = $"正在缓冲高清 MV：{cand.SourceLabel}...";

            var mp = EnsureMvNativePlayer();
            mp.IsMuted = !_mvOriginalAudioMode;
            mp.Volume = _mvOriginalAudioMode ? 0.85 : 0.0;

            var oldSrc = _mvMediaSource;
            var newSrc = Windows.Media.Core.MediaSource.CreateFromUri(new Uri(cand.StreamUrl));
            _mvMediaSource = newSrc;
            mp.Source = newSrc;
            mp.Play();
            try { oldSrc?.Dispose(); } catch { }
        }
        else if (!string.IsNullOrWhiteSpace(cand.EmbedUrl))
        {
            _mvWebView ??= RootGrid?.FindName("MvWebView") as WebView2;
            if (_mvWebView == null) return;
            if (_mvNativePlayer != null) _mvNativePlayer.Pause();
            if (_mvVideoFrameImage != null) _mvVideoFrameImage.Visibility = Visibility.Collapsed;
            if (_mvStatusOverlay != null) _mvStatusOverlay.Visibility = Visibility.Visible;
            if (_mvStatusText != null) _mvStatusText.Text = $"正在载入官方剧场：{cand.SourceLabel}...";

            try
            {
                if (!_mvWebViewInitialized)
                {
                    await _mvWebView.EnsureCoreWebView2Async();
                    _mvWebViewInitialized = true;
                }
                string navUrl = cand.EmbedUrl;
                if (cand.StreamType == "youtube_embed")
                {
                    int startSec = (int)Math.Max(0, (_positionMs / 1000.0) + _mvOffsetSec);
                    navUrl += $"&mute={(_mvOriginalAudioMode ? 0 : 1)}&start={startSec}";
                }
                _mvWebView.Visibility = Visibility.Visible;
                _mvWebView.CoreWebView2.Navigate(navUrl);
                if (_mvStatusOverlay != null) _mvStatusOverlay.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                if (_mvStatusOverlay != null) _mvStatusOverlay.Visibility = Visibility.Visible;
                if (_mvStatusText != null) _mvStatusText.Text = $"WebView2 剧场加载失败：{ex.Message}";
            }
        }
    }

    private void RefreshBrandIconImage()
    {
        if (_brandIconImage == null) return;
        try
        {
            string pngPath = AppIconManager.GetActivePngPath();
            if (File.Exists(pngPath))
            {
                var bmp = new BitmapImage();
                bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                bmp.UriSource = new Uri(pngPath);
                _brandIconImage.Source = bmp;
            }
        }
        catch { }
    }
}
