using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using Path = System.IO.Path;

namespace SpinoraNative;

public sealed partial class SettingsDialog : ContentDialog
{
    private sealed record SliderDef(
        string Group,
        string Title,
        double Min,
        double Max,
        double Step,
        string Unit,
        Func<AtriumGlassMaterial, double> Get,
        Action<AtriumGlassMaterial, double> Set,
        bool HighlightsLoupe);

    private sealed class SliderCardHandle
    {
        public required SliderDef Def;
        public required Slider Slider;
        public required Run ValueRun;
        public required Run UnitRun;
    }

    private sealed record HeroRenderJob(
        AtriumGlassMaterial Material,
        double StageW,
        double StageH,
        double RasterScale,
        bool ShowLoupe,
        string BgKind,
        int BgGen,
        string Scope);

    private sealed record SwatchRenderJob(
        AtriumGlassMaterial Liquid,
        AtriumGlassMaterial Frosted,
        AtriumGlassMaterial Custom,
        bool OnlyCustom,
        string BgKind,
        int BgGen,
        string Scope);

    private const double LoupeZoom = 5.0;

    private static readonly SliderDef[] MaterialSliders =
    {
        new("clarity", "透明度", 0, 100, 1, "%",
            s => s.Transparency * 100.0, (s, v) => s.Transparency = v / 100.0, false),
        new("clarity", "模糊", 0, 100, 1, "%",
            s => s.Blur * 100.0, (s, v) => s.Blur = v / 100.0, false),
        new("edge", "折射强度", 0, 60, 1, "px",
            s => s.Refraction, (s, v) => s.Refraction = v, true),
        new("edge", "折射边缘宽度", 1, 80, 1, "px",
            s => s.Edge, (s, v) => s.Edge = v, true),
        new("edge", "色散", 0, 50, 1, "%",
            s => s.Dispersion * 100.0, (s, v) => s.Dispersion = v / 100.0, true),
        new("light", "高光", 0, 100, 1, "%",
            s => s.Highlight * 100.0, (s, v) => s.Highlight = v / 100.0, true),
        new("light", "阴影", 0, 100, 1, "%",
            s => s.Shadow * 100.0, (s, v) => s.Shadow = v / 100.0, true),
    };

    private static readonly (string Tag, string Label)[] LyricCjkFontOptions =
    {
        ("Microsoft YaHei UI", "微软雅黑 UI (中文默认)"),
        ("DengXian", "等线 DengXian (现代几何)"),
        ("SimSun", "宋体 SimSun (经典书卷)"),
        ("NSimSun", "新宋体 NSimSun (印刷工整)"),
        ("KaiTi", "楷体 KaiTi (诗意手写)"),
        ("FangSong", "仿宋 FangSong (清雅古风)"),
        ("SimHei", "黑体 SimHei (醒目厚重)"),
        ("YouYuan", "幼圆 YouYuan (温润圆体)"),
        ("LiSu", "隶书 LiSu (东方碑帖)"),
        ("STZhongsong", "华文中宋 (人文刊物)"),
        ("STFangsong", "华文仿宋 (清瘦雅致)"),
        ("STKaiti", "华文楷体 (温婉笔锋)"),
    };

    private static readonly (string Tag, string Label)[] LyricLatinFontOptions =
    {
        ("Segoe UI Variable Display", "Segoe UI Variable (英文默认)"),
        ("Georgia", "Georgia (优雅衬线)"),
        ("Bahnschrift", "Bahnschrift (工业无衬线)"),
        ("Calibri", "Calibri (柔和圆润)"),
        ("Cambria", "Cambria (古典书卷)"),
        ("Palatino Linotype", "Palatino (杂志刊物)"),
        ("Garamond", "Garamond (文艺复古)"),
        ("Trebuchet MS", "Trebuchet MS (轻盈人文)"),
        ("Verdana", "Verdana (宽距清晰)"),
        ("Times New Roman", "Times New Roman (经典报刊)"),
        ("Consolas", "Consolas (等宽代码感)"),
        ("Cascadia Mono", "Cascadia Mono (现代等宽)"),
    };

    private static readonly (string Tag, string Label)[] LyricColorOptions =
    {
        ("auto", "动态黑白 (随封面自适应)"),
        ("dynamic", "随封面流光动态取色"),
        ("ink_black", "纯净墨黑"),
        ("deep_navy", "深海藏青"),
        ("wine_red", "暗调酒红"),
        ("forest_green", "深森墨绿"),
        ("royal_purple", "暗夜深紫"),
        ("espresso", "深烘咖啡"),
    };

    private static readonly (string Tag, string Label)[] LyricScrollAnimOptions =
    {
        ("spring", "苹果灵动弹簧 (丝滑居中)"),
        ("silk", "丝绸缓动流 (Apple Music 曲线)"),
        ("wave", "涟漪错峰流 (逐行波浪递进)"),
        ("float", "云端漂浮 (柔缓呼吸)"),
        ("cascade", "瀑布落差 (弹性层叠)"),
        ("snappy", "极速直达 (零拖影)"),
    };

    private static readonly (string Tag, string Label)[] LyricActiveAnimOptions =
    {
        ("pop", "微弹放大 (丝滑回弹)"),
        ("glow", "霓虹呼吸 (柔光脉冲)"),
        ("sweep", "流光扫入 (微移渐显)"),
        ("pulse", "心律脉动 (双段律动)"),
        ("focus", "电影景深 (极速聚焦)"),
        ("calm", "静谧渐变 (纯净平滑)"),
    };

    private static readonly (string Tag, string Label)[] FeedbackTypeOptions =
    {
        ("bug", "问题 Bug 反馈"),
        ("suggestion", "功能意见建议"),
    };

    private string _lyricFontTag = "Microsoft YaHei UI";
    private string _lyricLatinFontTag = "Segoe UI Variable Display";
    private string _lyricColorTag = "auto";
    private string _lyricScrollAnimTag = "spring";
    private string _lyricActiveAnimTag = "pop";
    private string _feedbackTypeTag = "bug";

    private Grid? _settingsRootGrid;
    private Grid? _settingsDropdownOverlayHost;
    private LiquidGlassControl? _settingsDropdownMenuCard;
    private StackPanel? _settingsDropdownItemsPanel;
    private string? _openSettingsDropdownKey;
    private TextBlock? _txtDropLyricFont;
    private TextBlock? _txtDropLyricFontLatin;
    private TextBlock? _txtDropLyricColor;
    private TextBlock? _txtDropLyricScrollAnim;
    private TextBlock? _txtDropLyricActiveAnim;
    private TextBlock? _txtDropFeedbackType;

    public bool ConvertToSimplified => T2sToggle?.IsOn ?? true;
    public string SelectedLyricFont => _lyricFontTag;
    public string SelectedLyricLatinFont => _lyricLatinFontTag;
    public string SelectedLyricColor => _lyricColorTag;
    public string SelectedLyricScrollAnim => _lyricScrollAnimTag;
    public string SelectedLyricActiveAnim => _lyricActiveAnimTag;

    private bool _initializing;
    private bool _loadingMaterial;
    private readonly FrameworkElement? _rootElement;
    private readonly AtriumGlassMaterial _draftMainMaterial;
    private readonly AtriumGlassMaterial _draftCardMaterial;
    private readonly AtriumGlassMaterial _draftIslandMaterial;
    private string _editingMaterialScope = "main"; // "main" | "card" | "island"
    private AtriumGlassMaterial ActiveDraft => _editingMaterialScope switch
    {
        "card" => _draftCardMaterial,
        "island" => _draftIslandMaterial,
        _ => _draftMainMaterial,
    };

    private readonly DispatcherTimer _autoSaveTimer;
    private readonly List<SliderCardHandle> _sliderHandles = new();
    private readonly List<(uint Rgb, Ellipse Ring)> _tintSwatchRings = new();
    private TextBlock? _materialScopeHintText;

    private string _selectedBgKind = "flow";
    private int _bgGen = 1;
    private AtriumSpecimenPhoto? _cachedPhoto;
    private string _cachedPhotoKey = "";
    private AtriumBackdropPyramid? _heroBackdropCache;
    private string _heroBackdropKey = "";
    private AtriumBackdropPyramid? _loupeBackdropCache;
    private string _loupeBackdropKey = "";
    private AtriumBackdropPyramid? _swatchBackdropCache;
    private string _swatchBackdropKey = "";

    private readonly ImageBrush _heroBgBrush = new() { Stretch = Stretch.Fill };
    private readonly ImageBrush _loupeBgBrush = new() { Stretch = Stretch.Fill };
    private readonly Image _heroGlassOverlay = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    private readonly List<TextBlock> _heroInkTexts = new();
    private readonly List<FontIcon> _heroInkIcons = new();
    private readonly List<TextBlock> _loupeInkTexts = new();
    private readonly List<FontIcon> _loupeInkIcons = new();
    private bool _specimenDarkInk;

    private AtriumLatestWorker<HeroRenderJob>? _heroWorker;
    private AtriumLatestWorker<SwatchRenderJob>? _swatchWorker;
    private string _preservedCarrierMode = "cd";
    private uint _preservedHudSecs = 6;
    private string _preservedDynCoverMode = "auto_official_first";
    private bool _preservedIslandEnabled = true;

    public SettingsDialog()
    {
        _initializing = true;
        _draftMainMaterial = AtriumGlassSettings.Current.Clone();
        _draftCardMaterial = AtriumGlassSettings.PlayerCardCurrent.Clone();
        _draftIslandMaterial = AtriumGlassSettings.IslandCurrent.Clone();
        _autoSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _autoSaveTimer.Tick += (_, _) =>
        {
            _autoSaveTimer.Stop();
            SaveConfig();
        };

        InitializeComponent();
        _rootElement = Content as FrameworkElement;

        if (_rootElement is FrameworkElement root)
        {
            T2sToggle ??= root.FindName(nameof(T2sToggle)) as ToggleSwitch;
            WebDavUrlBox ??= root.FindName(nameof(WebDavUrlBox)) as TextBox;
            FeedbackContentBox ??= root.FindName(nameof(FeedbackContentBox)) as TextBox;
            FeedbackContactBox ??= root.FindName(nameof(FeedbackContactBox)) as TextBox;
            FeedbackStatusText ??= root.FindName(nameof(FeedbackStatusText)) as TextBlock;
            ActionStatusText ??= root.FindName(nameof(ActionStatusText)) as TextBlock;
            _materialScopeHintText = root.FindName("MaterialScopeHintText") as TextBlock;

            _settingsRootGrid = root.FindName("SettingsRootGrid") as Grid;
            _settingsDropdownOverlayHost = root.FindName("SettingsDropdownOverlayHost") as Grid;
            _settingsDropdownMenuCard = root.FindName("SettingsDropdownMenuCard") as LiquidGlassControl;
            _settingsDropdownItemsPanel = root.FindName("SettingsDropdownItemsPanel") as StackPanel;
            _txtDropLyricFont = root.FindName("TxtDropLyricFont") as TextBlock;
            _txtDropLyricFontLatin = root.FindName("TxtDropLyricFontLatin") as TextBlock;
            _txtDropLyricColor = root.FindName("TxtDropLyricColor") as TextBlock;
            _txtDropLyricScrollAnim = root.FindName("TxtDropLyricScrollAnim") as TextBlock;
            _txtDropLyricActiveAnim = root.FindName("TxtDropLyricActiveAnim") as TextBlock;
            _txtDropFeedbackType = root.FindName("TxtDropFeedbackType") as TextBlock;

            if (_settingsDropdownOverlayHost != null)
            {
                _settingsDropdownOverlayHost.PointerPressed += (_, e) =>
                {
                    if (_settingsDropdownMenuCard != null)
                    {
                        var pt = e.GetCurrentPoint(_settingsDropdownMenuCard).Position;
                        bool inside = pt.X >= 0 && pt.Y >= 0 && pt.X <= _settingsDropdownMenuCard.ActualWidth && pt.Y <= _settingsDropdownMenuCard.ActualHeight;
                        if (!inside)
                        {
                            CloseSettingsDropdown();
                            e.Handled = true;
                        }
                    }
                    else
                    {
                        CloseSettingsDropdown();
                        e.Handled = true;
                    }
                };
            }

            if (root.FindName("BtnCloseModal") is Button bClose) bClose.Click += (_, _) => { StopPreviewWorkers(); Hide(); };
            if (T2sToggle != null) T2sToggle.Toggled += (_, _) => { if (!_initializing) SaveConfig(); };
            if (WebDavUrlBox != null) WebDavUrlBox.TextChanged += (_, _) => { if (!_initializing) ScheduleAutoSave(); };

            void NotifyLyricStyleChanged()
            {
                SyncSettingsDropdownLabels();
                if (!_initializing)
                {
                    (Application.Current as App)?.ApplyLyricStyle(SelectedLyricFont, SelectedLyricColor, SelectedLyricScrollAnim, SelectedLyricActiveAnim, SelectedLyricLatinFont);
                    SaveConfig();
                }
            }

            if (root.FindName("BtnDropLyricFont") is Button bFont && root.FindName("DropWrapLyricFont") is FrameworkElement wFont)
                bFont.Click += (_, _) => OpenSettingsDropdown("font", wFont, LyricCjkFontOptions, _lyricFontTag, tag => { _lyricFontTag = tag; NotifyLyricStyleChanged(); });
            if (root.FindName("BtnDropLyricFontLatin") is Button bFontLat && root.FindName("DropWrapLyricFontLatin") is FrameworkElement wFontLat)
                bFontLat.Click += (_, _) => OpenSettingsDropdown("font_latin", wFontLat, LyricLatinFontOptions, _lyricLatinFontTag, tag => { _lyricLatinFontTag = tag; NotifyLyricStyleChanged(); });
            if (root.FindName("BtnDropLyricColor") is Button bCol && root.FindName("DropWrapLyricColor") is FrameworkElement wCol)
                bCol.Click += (_, _) => OpenSettingsDropdown("color", wCol, LyricColorOptions, _lyricColorTag, tag => { _lyricColorTag = tag; NotifyLyricStyleChanged(); });
            if (root.FindName("BtnDropLyricScrollAnim") is Button bScr && root.FindName("DropWrapLyricScrollAnim") is FrameworkElement wScr)
                bScr.Click += (_, _) => OpenSettingsDropdown("scroll", wScr, LyricScrollAnimOptions, _lyricScrollAnimTag, tag => { _lyricScrollAnimTag = tag; NotifyLyricStyleChanged(); });
            if (root.FindName("BtnDropLyricActiveAnim") is Button bAct && root.FindName("DropWrapLyricActiveAnim") is FrameworkElement wAct)
                bAct.Click += (_, _) => OpenSettingsDropdown("active", wAct, LyricActiveAnimOptions, _lyricActiveAnimTag, tag => { _lyricActiveAnimTag = tag; NotifyLyricStyleChanged(); });
            if (root.FindName("BtnDropFeedbackType") is Button bFbType && root.FindName("DropWrapFeedbackType") is FrameworkElement wFbType)
                bFbType.Click += (_, _) => OpenSettingsDropdown("fbtype", wFbType, FeedbackTypeOptions, _feedbackTypeTag, tag => { _feedbackTypeTag = tag; SyncSettingsDropdownLabels(); });

            if (root.FindName(nameof(BtnCheckUpdate)) is Button bUpd) bUpd.Click += CheckUpdateBtn_Click;
            if (root.FindName("BtnInstallUpdate") is Button bInstallUpd) bInstallUpd.Click += InstallUpdateBtn_Click;
            if (root.FindName("BtnCancelUpdate") is Button bCancelUpd) bCancelUpd.Click += (_, _) => _updateDownloadCts?.Cancel();
            if (root.FindName("BtnOpenReleases") is Button bOpenRel)
            {
                bOpenRel.Click += (_, _) =>
                {
                    try { Process.Start(new ProcessStartInfo { FileName = AppUpdaterService.ReleasesPageUrl, UseShellExecute = true }); }
                    catch { }
                };
            }
            if (root.FindName("UpdateCurrentVersionText") is TextBlock verTxt)
                verTxt.Text = $"AuraDisc 流光碟 · v{AppUpdaterService.CurrentVersion}";
            if (root.FindName("AutoCheckUpdatesSwitch") is ToggleSwitch autoChkSw)
            {
                autoChkSw.IsOn = AtriumGlassSettings.AutoCheckUpdates;
                autoChkSw.Toggled += (_, _) =>
                {
                    if (_initializing) return;
                    AtriumGlassSettings.AutoCheckUpdates = autoChkSw.IsOn;
                    SaveConfig();
                };
            }
            if (root.FindName("AutoDownloadUpdatesSwitch") is ToggleSwitch autoDlSw)
            {
                autoDlSw.IsOn = AtriumGlassSettings.AutoDownloadUpdates;
                autoDlSw.Toggled += (_, _) =>
                {
                    if (_initializing) return;
                    AtriumGlassSettings.AutoDownloadUpdates = autoDlSw.IsOn;
                    SaveConfig();
                };
            }
            if (root.FindName("IncludePrereleasesSwitch") is ToggleSwitch preSw)
            {
                preSw.IsOn = AtriumGlassSettings.IncludePrereleases;
                preSw.Toggled += (_, _) =>
                {
                    if (_initializing) return;
                    AtriumGlassSettings.IncludePrereleases = preSw.IsOn;
                    SaveConfig();
                };
            }
            if (AppUpdaterService.CachedLatestRelease is { HasUpdate: true } cachedRel)
            {
                ShowAvailableReleaseInUi(cachedRel);
            }
            if (root.FindName(nameof(BtnSubmitFeedback)) is Button bFb) bFb.Click += SubmitFeedbackBtn_Click;
            if (root.FindName("NavBtnLiquidGlass") is Button nGlass) nGlass.Click += (_, _) => OpenSubPage("liquid_glass");
            if (root.FindName("MotionCoverSourcePanel") is StackPanel mcPanel)
            {
                UpdateSegmentTrackVisuals(mcPanel.Children, AtriumGlassSettings.MotionCoverSource);
                foreach (var child in mcPanel.Children)
                {
                    if (child is Button mb && mb.Tag is string mTag)
                    {
                        string captured = mTag;
                        mb.Click += (_, _) =>
                        {
                            AtriumGlassSettings.MotionCoverSource = captured;
                            UpdateSegmentTrackVisuals(mcPanel.Children, captured);
                            AtriumGlassSettings.NotifyMotionCoverSettingsChanged();
                            SaveConfig();
                        };
                    }
                }
            }
            if (root.FindName("MotionCoverExpandTallSwitch") is ToggleSwitch mcTall)
            {
                mcTall.IsOn = AtriumGlassSettings.MotionCoverExpandTall;
                mcTall.Toggled += (_, _) =>
                {
                    if (_initializing) return;
                    AtriumGlassSettings.MotionCoverExpandTall = mcTall.IsOn;
                    AtriumGlassSettings.NotifyMotionCoverSettingsChanged();
                    SaveConfig();
                };
            }

            var cacheStatsText = root.FindName("CoverCacheStatsText") as TextBlock;
            var cacheDirText = root.FindName("CoverCacheDirText") as TextBlock;
            void RefreshCoverCacheStats()
            {
                string dir = AtriumGlassSettings.GetEffectiveCoverCacheDir();
                if (cacheDirText != null) cacheDirText.Text = dir;
                int count = 0;
                long bytes = 0;
                try
                {
                    if (Directory.Exists(dir))
                    {
                        foreach (var f in new DirectoryInfo(dir).GetFiles("*.jpg"))
                        {
                            count++;
                            bytes += f.Length;
                        }
                    }
                }
                catch { }
                if (cacheStatsText != null)
                {
                    double mb = bytes / (1024.0 * 1024.0);
                    cacheStatsText.Text = $"高清封面本地缓存 · {count} 首 ({mb:F1} MB)";
                }
            }
            RefreshCoverCacheStats();

            // App Icon selector (4 official icons + custom image picker)
            var appIconStatusText = root.FindName("AppIconStatusText") as TextBlock;
            var iconPresetButtons = new (string Id, string Label, Button? Btn, Image? Img)[]
            {
                ("cd",         "流光 CD", root.FindName("BtnIconPresetCd") as Button,         root.FindName("ImgIconPresetCd") as Image),
                ("cd_case",    "CD 盒子", root.FindName("BtnIconPresetCdCase") as Button,     root.FindName("ImgIconPresetCdCase") as Image),
                ("gramophone", "留声机",  root.FindName("BtnIconPresetGramophone") as Button, root.FindName("ImgIconPresetGramophone") as Image),
                ("cassette",   "磁带",    root.FindName("BtnIconPresetCassette") as Button,   root.FindName("ImgIconPresetCassette") as Image),
            };

            foreach (var item in iconPresetButtons)
            {
                if (item.Img != null)
                {
                    try
                    {
                        string p = AppIconManager.GetPresetPngPath(item.Id);
                        if (File.Exists(p))
                        {
                            item.Img.Source = new BitmapImage(new Uri(p));
                        }
                    }
                    catch { }
                }
            }

            void RefreshAppIconSelectionUi()
            {
                string activeId = AtriumGlassSettings.AppIconId;
                foreach (var item in iconPresetButtons)
                {
                    if (item.Btn == null) continue;
                    bool active = string.Equals(activeId, item.Id, StringComparison.OrdinalIgnoreCase);
                    item.Btn.Background = new SolidColorBrush(active ? Color.FromArgb(0x2E, 0x38, 0xBD, 0xF8) : Color.FromArgb(0x0E, 0xFF, 0xFF, 0xFF));
                    item.Btn.BorderBrush = new SolidColorBrush(active ? Color.FromArgb(0xCC, 0x7D, 0xD3, 0xFC) : Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
                    item.Btn.BorderThickness = new Thickness(active ? 1.6 : 1.0);
                }

                if (appIconStatusText != null)
                {
                    if (string.Equals(activeId, "custom", StringComparison.OrdinalIgnoreCase))
                    {
                        string fileName = string.IsNullOrWhiteSpace(AtriumGlassSettings.CustomAppIconPath)
                            ? "自定义图标"
                            : Path.GetFileName(AtriumGlassSettings.CustomAppIconPath);
                        appIconStatusText.Text = $"当前使用：自定义图标 ({fileName}) · 已实时同步";
                    }
                    else
                    {
                        var match = iconPresetButtons.FirstOrDefault(x => string.Equals(x.Id, activeId, StringComparison.OrdinalIgnoreCase));
                        string label = string.IsNullOrEmpty(match.Label) ? "流光 CD" : match.Label;
                        appIconStatusText.Text = $"当前使用：{label}（实时同步任务栏、托盘与窗口图标）";
                    }
                }
            }

            foreach (var item in iconPresetButtons)
            {
                if (item.Btn != null)
                {
                    string presetId = item.Id;
                    item.Btn.Click += (_, _) =>
                    {
                        AppIconManager.SelectOfficialPreset(presetId);
                        RefreshAppIconSelectionUi();
                    };
                }
            }

            if (root.FindName("BtnPickCustomAppIcon") is Button bPickIcon)
            {
                bPickIcon.Click += async (_, _) =>
                {
                    try
                    {
                        var picker = new Windows.Storage.Pickers.FileOpenPicker();
                        picker.FileTypeFilter.Add(".png");
                        picker.FileTypeFilter.Add(".ico");
                        picker.FileTypeFilter.Add(".jpg");
                        picker.FileTypeFilter.Add(".jpeg");
                        picker.FileTypeFilter.Add(".webp");
                        if (Application.Current is App appInst && appInst.MainWindowHandle != IntPtr.Zero)
                        {
                            WinRT.Interop.InitializeWithWindow.Initialize(picker, appInst.MainWindowHandle);
                        }
                        var file = await picker.PickSingleFileAsync();
                        if (file != null && !string.IsNullOrWhiteSpace(file.Path))
                        {
                            bool ok = await AppIconManager.ImportCustomIconAsync(file.Path);
                            if (ok) RefreshAppIconSelectionUi();
                        }
                    }
                    catch { }
                };
            }
            RefreshAppIconSelectionUi();

            if (root.FindName("BtnPickCoverCacheDir") is Button bPickCache)
            {
                bPickCache.Click += async (_, _) =>
                {
                    try
                    {
                        var picker = new Windows.Storage.Pickers.FolderPicker();
                        picker.FileTypeFilter.Add("*");
                        if (Application.Current is App appInst && appInst.MainWindowHandle != IntPtr.Zero)
                        {
                            WinRT.Interop.InitializeWithWindow.Initialize(picker, appInst.MainWindowHandle);
                        }
                        var folder = await picker.PickSingleFolderAsync();
                        if (folder != null && !string.IsNullOrWhiteSpace(folder.Path))
                        {
                            string oldDir = AtriumGlassSettings.GetEffectiveCoverCacheDir();
                            string newDir = folder.Path.Trim();
                            AtriumGlassSettings.CoverCacheDir = newDir;
                            SaveConfig();
                            // Silently migrate existing cached covers to new folder in background
                            if (!string.Equals(oldDir, newDir, StringComparison.OrdinalIgnoreCase) && Directory.Exists(oldDir))
                            {
                                _ = Task.Run(() =>
                                {
                                    try
                                    {
                                        Directory.CreateDirectory(newDir);
                                        foreach (var f in new DirectoryInfo(oldDir).GetFiles("*.jpg"))
                                        {
                                            string dst = Path.Combine(newDir, f.Name);
                                            if (!File.Exists(dst)) f.CopyTo(dst, false);
                                        }
                                    }
                                    catch { }
                                    DispatcherQueue?.TryEnqueue(RefreshCoverCacheStats);
                                });
                            }
                            RefreshCoverCacheStats();


            // App Icon selector (4 official icons + custom image picker)
            var appIconStatusText = root.FindName("AppIconStatusText") as TextBlock;
            var iconPresetButtons = new (string Id, string Label, Button? Btn, Image? Img)[]
            {
                ("cd",         "流光 CD", root.FindName("BtnIconPresetCd") as Button,         root.FindName("ImgIconPresetCd") as Image),
                ("cd_case",    "CD 盒子", root.FindName("BtnIconPresetCdCase") as Button,     root.FindName("ImgIconPresetCdCase") as Image),
                ("gramophone", "留声机",  root.FindName("BtnIconPresetGramophone") as Button, root.FindName("ImgIconPresetGramophone") as Image),
                ("cassette",   "磁带",    root.FindName("BtnIconPresetCassette") as Button,   root.FindName("ImgIconPresetCassette") as Image),
            };

            foreach (var item in iconPresetButtons)
            {
                if (item.Img != null)
                {
                    try
                    {
                        string p = AppIconManager.GetPresetPngPath(item.Id);
                        if (File.Exists(p))
                        {
                            item.Img.Source = new BitmapImage(new Uri(p));
                        }
                    }
                    catch { }
                }
            }

            void RefreshAppIconSelectionUi()
            {
                string activeId = AtriumGlassSettings.AppIconId;
                foreach (var item in iconPresetButtons)
                {
                    if (item.Btn == null) continue;
                    bool active = string.Equals(activeId, item.Id, StringComparison.OrdinalIgnoreCase);
                    item.Btn.Background = new SolidColorBrush(active ? Color.FromArgb(0x2E, 0x38, 0xBD, 0xF8) : Color.FromArgb(0x0E, 0xFF, 0xFF, 0xFF));
                    item.Btn.BorderBrush = new SolidColorBrush(active ? Color.FromArgb(0xCC, 0x7D, 0xD3, 0xFC) : Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
                    item.Btn.BorderThickness = new Thickness(active ? 1.6 : 1.0);
                }

                if (appIconStatusText != null)
                {
                    if (string.Equals(activeId, "custom", StringComparison.OrdinalIgnoreCase))
                    {
                        string fileName = string.IsNullOrWhiteSpace(AtriumGlassSettings.CustomAppIconPath)
                            ? "自定义图标"
                            : Path.GetFileName(AtriumGlassSettings.CustomAppIconPath);
                        appIconStatusText.Text = $"当前使用：自定义图标 ({fileName}) · 已实时同步";
                    }
                    else
                    {
                        var match = iconPresetButtons.FirstOrDefault(x => string.Equals(x.Id, activeId, StringComparison.OrdinalIgnoreCase));
                        string label = string.IsNullOrEmpty(match.Label) ? "流光 CD" : match.Label;
                        appIconStatusText.Text = $"当前使用：{label}（实时同步任务栏、托盘与窗口图标）";
                    }
                }
            }

            foreach (var item in iconPresetButtons)
            {
                if (item.Btn != null)
                {
                    string presetId = item.Id;
                    item.Btn.Click += (_, _) =>
                    {
                        AppIconManager.SelectOfficialPreset(presetId);
                        RefreshAppIconSelectionUi();
                    };
                }
            }

            if (root.FindName("BtnPickCustomAppIcon") is Button bPickIcon)
            {
                bPickIcon.Click += async (_, _) =>
                {
                    try
                    {
                        var picker = new Windows.Storage.Pickers.FileOpenPicker();
                        picker.FileTypeFilter.Add(".png");
                        picker.FileTypeFilter.Add(".ico");
                        picker.FileTypeFilter.Add(".jpg");
                        picker.FileTypeFilter.Add(".jpeg");
                        picker.FileTypeFilter.Add(".webp");
                        if (Application.Current is App appInst && appInst.MainWindowHandle != IntPtr.Zero)
                        {
                            WinRT.Interop.InitializeWithWindow.Initialize(picker, appInst.MainWindowHandle);
                        }
                        var file = await picker.PickSingleFileAsync();
                        if (file != null && !string.IsNullOrWhiteSpace(file.Path))
                        {
                            bool ok = await AppIconManager.ImportCustomIconAsync(file.Path);
                            if (ok) RefreshAppIconSelectionUi();
                        }
                    }
                    catch { }
                };
            }
            RefreshAppIconSelectionUi();
                        }
                    }
                    catch { }
                };
            }
            if (root.FindName("BtnOpenCoverCacheDir") is Button bOpenCache)
            {
                bOpenCache.Click += (_, _) =>
                {
                    try
                    {
                        string dir = AtriumGlassSettings.GetEffectiveCoverCacheDir();
                        Directory.CreateDirectory(dir);
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = "explorer.exe",
                            Arguments = $"\"{dir}\"",
                            UseShellExecute = true,
                        });
                    }
                    catch { }
                };
            }
            if (root.FindName("BtnClearCoverCache") is Button bClearCache)
            {
                bClearCache.Click += (_, _) =>
                {
                    try
                    {
                        string dir = AtriumGlassSettings.GetEffectiveCoverCacheDir();
                        if (Directory.Exists(dir))
                        {
                            foreach (var f in new DirectoryInfo(dir).GetFiles("*.jpg"))
                            {
                                try { f.Delete(); } catch { }
                            }
                        }
                    }
                    catch { }
                    RefreshCoverCacheStats();


            // App Icon selector (4 official icons + custom image picker)
            var appIconStatusText = root.FindName("AppIconStatusText") as TextBlock;
            var iconPresetButtons = new (string Id, string Label, Button? Btn, Image? Img)[]
            {
                ("cd",         "流光 CD", root.FindName("BtnIconPresetCd") as Button,         root.FindName("ImgIconPresetCd") as Image),
                ("cd_case",    "CD 盒子", root.FindName("BtnIconPresetCdCase") as Button,     root.FindName("ImgIconPresetCdCase") as Image),
                ("gramophone", "留声机",  root.FindName("BtnIconPresetGramophone") as Button, root.FindName("ImgIconPresetGramophone") as Image),
                ("cassette",   "磁带",    root.FindName("BtnIconPresetCassette") as Button,   root.FindName("ImgIconPresetCassette") as Image),
            };

            foreach (var item in iconPresetButtons)
            {
                if (item.Img != null)
                {
                    try
                    {
                        string p = AppIconManager.GetPresetPngPath(item.Id);
                        if (File.Exists(p))
                        {
                            item.Img.Source = new BitmapImage(new Uri(p));
                        }
                    }
                    catch { }
                }
            }

            void RefreshAppIconSelectionUi()
            {
                string activeId = AtriumGlassSettings.AppIconId;
                foreach (var item in iconPresetButtons)
                {
                    if (item.Btn == null) continue;
                    bool active = string.Equals(activeId, item.Id, StringComparison.OrdinalIgnoreCase);
                    item.Btn.Background = new SolidColorBrush(active ? Color.FromArgb(0x2E, 0x38, 0xBD, 0xF8) : Color.FromArgb(0x0E, 0xFF, 0xFF, 0xFF));
                    item.Btn.BorderBrush = new SolidColorBrush(active ? Color.FromArgb(0xCC, 0x7D, 0xD3, 0xFC) : Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
                    item.Btn.BorderThickness = new Thickness(active ? 1.6 : 1.0);
                }

                if (appIconStatusText != null)
                {
                    if (string.Equals(activeId, "custom", StringComparison.OrdinalIgnoreCase))
                    {
                        string fileName = string.IsNullOrWhiteSpace(AtriumGlassSettings.CustomAppIconPath)
                            ? "自定义图标"
                            : Path.GetFileName(AtriumGlassSettings.CustomAppIconPath);
                        appIconStatusText.Text = $"当前使用：自定义图标 ({fileName}) · 已实时同步";
                    }
                    else
                    {
                        var match = iconPresetButtons.FirstOrDefault(x => string.Equals(x.Id, activeId, StringComparison.OrdinalIgnoreCase));
                        string label = string.IsNullOrEmpty(match.Label) ? "流光 CD" : match.Label;
                        appIconStatusText.Text = $"当前使用：{label}（实时同步任务栏、托盘与窗口图标）";
                    }
                }
            }

            foreach (var item in iconPresetButtons)
            {
                if (item.Btn != null)
                {
                    string presetId = item.Id;
                    item.Btn.Click += (_, _) =>
                    {
                        AppIconManager.SelectOfficialPreset(presetId);
                        RefreshAppIconSelectionUi();
                    };
                }
            }

            if (root.FindName("BtnPickCustomAppIcon") is Button bPickIcon)
            {
                bPickIcon.Click += async (_, _) =>
                {
                    try
                    {
                        var picker = new Windows.Storage.Pickers.FileOpenPicker();
                        picker.FileTypeFilter.Add(".png");
                        picker.FileTypeFilter.Add(".ico");
                        picker.FileTypeFilter.Add(".jpg");
                        picker.FileTypeFilter.Add(".jpeg");
                        picker.FileTypeFilter.Add(".webp");
                        if (Application.Current is App appInst && appInst.MainWindowHandle != IntPtr.Zero)
                        {
                            WinRT.Interop.InitializeWithWindow.Initialize(picker, appInst.MainWindowHandle);
                        }
                        var file = await picker.PickSingleFileAsync();
                        if (file != null && !string.IsNullOrWhiteSpace(file.Path))
                        {
                            bool ok = await AppIconManager.ImportCustomIconAsync(file.Path);
                            if (ok) RefreshAppIconSelectionUi();
                        }
                    }
                    catch { }
                };
            }
            RefreshAppIconSelectionUi();
                };
            }
            if (root.FindName("NavBtnCardGlass") is Button nCardGlass) nCardGlass.Click += (_, _) => OpenSubPage("card_glass");
            if (root.FindName("NavBtnIslandGlass") is Button nIslGlass) nIslGlass.Click += (_, _) => OpenSubPage("island_glass");
            if (root.FindName("AtriumMaterialScopeGrid") is Grid scopeGrid)
            {
                foreach (var child in scopeGrid.Children)
                {
                    if (child is Button sb && sb.Tag is string scopeTag)
                    {
                        string captured = scopeTag;
                        sb.Click += (_, _) => OpenSubPage(captured switch
                        {
                            "card" => "card_glass",
                            "island" => "island_glass",
                            _ => "liquid_glass",
                        });
                    }
                }
            }
            if (root.FindName("NavBtnLyrics") is Button nLyr) nLyr.Click += (_, _) => OpenSubPage("lyrics");
            if (root.FindName("NavBtnIslandSync") is Button nIsl) nIsl.Click += (_, _) => OpenSubPage("island_sync");
            if (root.FindName("NavBtnFeedback") is Button nFdb) nFdb.Click += (_, _) => OpenSubPage("feedback");
            if (root.FindName("NavBtnUpdate") is Button nUpd) nUpd.Click += (_, _) => OpenSubPage("update");
            if (root.FindName("BtnBackToSettingsMenu") is Button bBack) bBack.Click += (_, _) => ShowSettingsMenu();

            if (root.FindName(nameof(BtnOpenLogs)) is Button bLog)
            {
                bLog.Click += (_, _) =>
                {
                    string logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpinoraNative", "logs");
                    Directory.CreateDirectory(logDir);
                    Process.Start(new ProcessStartInfo("explorer.exe", logDir) { UseShellExecute = true });
                };
            }

            InitializeAtriumMaterialUi(root);
        }

        LoadConfig();
        SyncAtriumControlsFromDraft();
        ShowSettingsMenu();
        _initializing = false;
        PrimaryButtonClick += (_, _) => SaveConfig();
    }

    private void ScheduleAutoSave()
    {
        if (_initializing || _loadingMaterial) return;
        _autoSaveTimer.Stop();
        _autoSaveTimer.Start();
    }

    public void StopPreviewWorkers()
    {
        _autoSaveTimer.Stop();
        SaveConfig();
        _heroWorker?.Stop();
        _swatchWorker?.Stop();
    }

    public void OpenLiquidGlassForVerify() => OpenSubPage("liquid_glass");
    public void OpenIslandGlassForVerify() => OpenSubPage("island_glass");

    public void ScrollForVerify(double verticalOffset)
    {
        if (_rootElement is not FrameworkElement root) return;
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            int subCount = VisualTreeHelper.GetChildrenCount(child);
            for (int j = 0; j < subCount; j++)
            {
                if (VisualTreeHelper.GetChild(child, j) is ScrollViewer sv)
                {
                    sv.ChangeView(null, verticalOffset, null, true);
                    return;
                }
            }
        }
    }

    private void InitializeAtriumMaterialUi(FrameworkElement root)
    {
        AtriumHeroFrame ??= root.FindName(nameof(AtriumHeroFrame)) as Border;
        AtriumHeroCanvas ??= root.FindName(nameof(AtriumHeroCanvas)) as Canvas;
        AtriumLoupe ??= root.FindName(nameof(AtriumLoupe)) as Border;
        AtriumLoupeCanvas ??= root.FindName(nameof(AtriumLoupeCanvas)) as Canvas;
        AtriumLoupeSwitch ??= root.FindName(nameof(AtriumLoupeSwitch)) as ToggleSwitch;
        AtriumBgButtonsPanel ??= root.FindName(nameof(AtriumBgButtonsPanel)) as StackPanel;
        AtriumClarityGrid ??= root.FindName(nameof(AtriumClarityGrid)) as Grid;
        AtriumEdgeRows ??= root.FindName(nameof(AtriumEdgeRows)) as StackPanel;
        AtriumLightRows ??= root.FindName(nameof(AtriumLightRows)) as StackPanel;
        AtriumTintSwatches ??= root.FindName(nameof(AtriumTintSwatches)) as StackPanel;
        AtriumTintPicker ??= root.FindName(nameof(AtriumTintPicker)) as ColorPicker;
        AtriumTintSwatchDot ??= root.FindName(nameof(AtriumTintSwatchDot)) as Ellipse;
        AtriumTintHexText ??= root.FindName(nameof(AtriumTintHexText)) as TextBlock;
        AtriumTintStrengthSlider ??= root.FindName(nameof(AtriumTintStrengthSlider)) as Slider;
        AtriumTintStrengthValueText ??= root.FindName(nameof(AtriumTintStrengthValueText)) as TextBlock;
        AtriumFollowCoverTintSwitch ??= root.FindName(nameof(AtriumFollowCoverTintSwitch)) as ToggleSwitch;
        AtriumInkButtonsGrid ??= root.FindName(nameof(AtriumInkButtonsGrid)) as Grid;
        SwatchLiquid ??= root.FindName(nameof(SwatchLiquid)) as Border;
        SwatchFrosted ??= root.FindName(nameof(SwatchFrosted)) as Border;
        SwatchCustom ??= root.FindName(nameof(SwatchCustom)) as Border;
        BtnPresetLiquid ??= root.FindName(nameof(BtnPresetLiquid)) as Button;
        BtnPresetFrosted ??= root.FindName(nameof(BtnPresetFrosted)) as Button;
        BtnPresetCustom ??= root.FindName(nameof(BtnPresetCustom)) as Button;

        if (AtriumHeroFrame != null) AtriumHeroFrame.Background = _heroBgBrush;
        if (AtriumLoupe != null) AtriumLoupe.Background = _loupeBgBrush;
        if (AtriumHeroCanvas != null) AtriumHeroCanvas.Children.Add(_heroGlassOverlay);

        _heroWorker = new AtriumLatestWorker<HeroRenderJob>(RunHeroRenderJob);
        _swatchWorker = new AtriumLatestWorker<SwatchRenderJob>(RunSwatchRenderJob);

        // Build all 7 Atrium SliderTiles
        int clarityCol = 0;
        foreach (var def in MaterialSliders)
        {
            var (card, handle) = CreateSliderTile(def);
            _sliderHandles.Add(handle);
            if (def.Group == "clarity" && AtriumClarityGrid != null)
            {
                Grid.SetColumn(card, clarityCol++);
                AtriumClarityGrid.Children.Add(card);
            }
            else if (def.Group == "edge")
            {
                AtriumEdgeRows?.Children.Add(card);
            }
            else if (def.Group == "light")
            {
                AtriumLightRows?.Children.Add(card);
            }
        }

        // Build 6 Atrium Tint Swatches
        if (AtriumTintSwatches != null)
        {
            foreach (var (name, rgb) in AtriumGlassMaterial.TintChoices)
            {
                var ring = new Ellipse
                {
                    Width = 28,
                    Height = 28,
                    Stroke = new SolidColorBrush(Color.FromArgb(235, 255, 255, 255)),
                    StrokeThickness = 2,
                    Opacity = 0,
                };
                var dot = new Ellipse
                {
                    Width = 20,
                    Height = 20,
                    Fill = new SolidColorBrush(AtriumGlassMaterial.RgbToColor(rgb)),
                    Stroke = new SolidColorBrush(Color.FromArgb(72, 255, 255, 255)),
                    StrokeThickness = 1,
                };
                var btn = new Button
                {
                    Content = new Grid { Width = 28, Height = 28, Children = { dot, ring } },
                    Width = 32,
                    Height = 32,
                    Padding = new Thickness(0),
                    CornerRadius = new CornerRadius(16),
                    Background = new SolidColorBrush(Colors.Transparent),
                    BorderThickness = new Thickness(0),
                };
                ToolTipService.SetToolTip(btn, name);
                uint captured = rgb;
                btn.Click += (_, _) =>
                {
                    if (_loadingMaterial) return;
                    ActiveDraft.Tint = captured;
                    if (ActiveDraft.FollowCoverTint)
                    {
                        ActiveDraft.FollowCoverTint = false;
                        if (AtriumFollowCoverTintSwitch != null)
                        {
                            _loadingMaterial = true;
                            AtriumFollowCoverTintSwitch.IsOn = false;
                            _loadingMaterial = false;
                        }
                    }
                    MarkPresetCustom();
                    SyncTintUi();
                    OnMaterialEdited(onlyCustomSwatch: true, saveImmediately: true);
                };
                _tintSwatchRings.Add((rgb, ring));
                AtriumTintSwatches.Children.Add(btn);
            }
        }

        if (AtriumTintPicker != null)
        {
            AtriumTintPicker.ColorChanged += (_, args) =>
            {
                if (_loadingMaterial) return;
                ActiveDraft.Tint = ((uint)args.NewColor.R << 16) | ((uint)args.NewColor.G << 8) | args.NewColor.B;
                if (ActiveDraft.FollowCoverTint)
                {
                    ActiveDraft.FollowCoverTint = false;
                    if (AtriumFollowCoverTintSwitch != null)
                    {
                        _loadingMaterial = true;
                        AtriumFollowCoverTintSwitch.IsOn = false;
                        _loadingMaterial = false;
                    }
                }
                MarkPresetCustom();
                SyncTintUi(skipPicker: true);
                OnMaterialEdited(onlyCustomSwatch: true, saveImmediately: false);
            };
        }

        if (AtriumTintStrengthSlider != null)
        {
            AtriumTintStrengthSlider.ValueChanged += (_, args) =>
            {
                if (_loadingMaterial) return;
                ActiveDraft.TintStrength = Math.Clamp(args.NewValue / 100.0, 0.0, 1.0);
                if (AtriumTintStrengthValueText != null)
                {
                    AtriumTintStrengthValueText.Text = $"{Math.Round(args.NewValue):0}%";
                }
                OnMaterialEdited(onlyCustomSwatch: true, saveImmediately: false);
            };
        }

        if (AtriumFollowCoverTintSwitch != null)
        {
            AtriumFollowCoverTintSwitch.Toggled += (_, _) =>
            {
                if (_loadingMaterial) return;
                ActiveDraft.FollowCoverTint = AtriumFollowCoverTintSwitch.IsOn;
                OnMaterialEdited(onlyCustomSwatch: true, saveImmediately: true);
            };
        }

        if (AtriumLoupeSwitch != null)
        {
            AtriumLoupeSwitch.Toggled += (_, _) =>
            {
                if (AtriumLoupe != null)
                {
                    AtriumLoupe.Visibility = AtriumLoupeSwitch.IsOn ? Visibility.Visible : Visibility.Collapsed;
                }
                RequestHeroRender();
            };
        }

        // Background Switcher Track
        if (AtriumBgButtonsPanel != null)
        {
            foreach (var child in AtriumBgButtonsPanel.Children)
            {
                if (child is Button b && b.Tag is string bgTag)
                {
                    b.Click += (_, _) =>
                    {
                        if (_selectedBgKind == bgTag) return;
                        _selectedBgKind = bgTag;
                        _bgGen++;
                        UpdateSegmentTrackVisuals(AtriumBgButtonsPanel.Children, bgTag);
                        RequestHeroRender();
                        RequestSwatchesRender(onlyCustom: false);
                    };
                }
            }
        }

        // Preset Cards
        foreach (var btn in new[] { BtnPresetLiquid, BtnPresetFrosted, BtnPresetCustom })
        {
            if (btn == null) continue;
            btn.Click += (_, _) =>
            {
                if (_loadingMaterial || btn.Tag is not string presetTag) return;
                if (presetTag == "liquid") ActiveDraft.ApplyMaterialPreset(AtriumGlassMaterial.Liquid());
                else if (presetTag == "frosted") ActiveDraft.ApplyMaterialPreset(AtriumGlassMaterial.Frosted());
                else ActiveDraft.Preset = "custom";
                SyncAtriumControlsFromDraft();
                OnMaterialEdited(onlyCustomSwatch: true, saveImmediately: true);
            };
        }

        // Ink Segmented Track
        if (AtriumInkButtonsGrid != null)
        {
            foreach (var child in AtriumInkButtonsGrid.Children)
            {
                if (child is Button b && b.Tag is string inkTag)
                {
                    b.Click += (_, _) =>
                    {
                        if (_loadingMaterial) return;
                        ActiveDraft.TextColor = inkTag;
                        UpdateSegmentTrackVisuals(AtriumInkButtonsGrid.Children, inkTag);
                        UpdateSpecimenFaceInk();
                        ApplyActiveDraftLive();
                        SaveConfig();
                    };
                }
            }
        }

        // Group Reset & Restore Defaults Buttons
        foreach (string resetBtnName in new[] { "BtnResetClarity", "BtnResetEdge", "BtnResetLight" })
        {
            if (root.FindName(resetBtnName) is Button rb)
            {
                rb.Click += OnResetGroupClicked;
            }
        }
        if (root.FindName("BtnRestoreAtriumDefaults") is Button bDef)
        {
            bDef.Click += (_, _) =>
            {
                ActiveDraft.ApplyMaterialPreset(AtriumGlassMaterial.Liquid());
                ActiveDraft.FollowCoverTint = false;
                ActiveDraft.TextColor = "auto";
                SyncAtriumControlsFromDraft();
                OnMaterialEdited(onlyCustomSwatch: true, saveImmediately: true);
            };
        }
    }

    private (LiquidGlassControl Card, SliderCardHandle Handle) CreateSliderTile(SliderDef def)
    {
        var titleBlock = new TextBlock
        {
            Text = def.Title,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Colors.White),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var valRun = new Run { Text = "0" };
        var unitRun = new Run { Text = def.Unit == "%" ? "%" : " " + def.Unit, FontSize = 11 };
        var valBlock = new TextBlock
        {
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromArgb(232, 255, 255, 255)),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        Typography.SetNumeralAlignment(valBlock, FontNumeralAlignment.Tabular);
        valBlock.Inlines.Add(valRun);
        valBlock.Inlines.Add(unitRun);

        var topRow = new Grid();
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topRow.Children.Add(titleBlock);
        Grid.SetColumn(valBlock, 1);
        topRow.Children.Add(valBlock);

        var slider = new Slider
        {
            Minimum = def.Min,
            Maximum = def.Max,
            StepFrequency = def.Step,
            IsThumbToolTipEnabled = false,
            MinHeight = 22,
        };

        var stack = new StackPanel { Spacing = 1 };
        stack.Children.Add(topRow);
        stack.Children.Add(slider);

        var card = new LiquidGlassControl
        {
            DisableAutoSafePadding = true,
            Padding = new Thickness(11, 7, 11, 5),
            GlassCornerRadius = 13,
            InsetDipOverride = 4,
            EnableAdaptiveInk = false,
        };
        card.Children.Add(stack);

        void SetEngaged(bool engaged)
        {
            if (AtriumLoupe != null && def.HighlightsLoupe)
            {
                AtriumLoupe.BorderBrush = engaged
                    ? new SolidColorBrush(Color.FromArgb(245, 255, 255, 255))
                    : new SolidColorBrush(Color.FromArgb(165, 255, 255, 255));
            }
        }

        card.PointerEntered += (_, _) => SetEngaged(true);
        card.PointerExited += (_, _) => SetEngaged(false);
        slider.GotFocus += (_, _) => SetEngaged(true);
        slider.LostFocus += (_, _) => SetEngaged(false);

        slider.ValueChanged += (_, e) =>
        {
            valRun.Text = Math.Round(e.NewValue).ToString(CultureInfo.InvariantCulture);
            if (_loadingMaterial) return;
            def.Set(ActiveDraft, e.NewValue);
            MarkPresetCustom();
            OnMaterialEdited(onlyCustomSwatch: true, saveImmediately: false);
        };

        return (card, new SliderCardHandle
        {
            Def = def,
            Slider = slider,
            ValueRun = valRun,
            UnitRun = unitRun,
        });
    }

    private void OnResetGroupClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string group }) return;
        var defLiquid = AtriumGlassMaterial.Liquid();
        foreach (var h in _sliderHandles)
        {
            if (h.Def.Group == group)
            {
                h.Def.Set(ActiveDraft, h.Def.Get(defLiquid));
            }
        }
        if (group == "clarity")
        {
            ActiveDraft.Tint = defLiquid.Tint;
            ActiveDraft.TintStrength = defLiquid.TintStrength;
            ActiveDraft.FollowCoverTint = false;
        }
        ActiveDraft.Preset = ActiveDraft.SameMaterial(AtriumGlassMaterial.Liquid()) ? "liquid"
            : ActiveDraft.SameMaterial(AtriumGlassMaterial.Frosted()) ? "frosted" : "custom";
        SyncAtriumControlsFromDraft();
        OnMaterialEdited(onlyCustomSwatch: true, saveImmediately: true);
    }

    private void MarkPresetCustom()
    {
        ActiveDraft.Preset = ActiveDraft.SameMaterial(AtriumGlassMaterial.Liquid()) ? "liquid"
            : ActiveDraft.SameMaterial(AtriumGlassMaterial.Frosted()) ? "frosted" : "custom";
        UpdatePresetCardsUi();
    }

    private void SyncAtriumControlsFromDraft()
    {
        _loadingMaterial = true;
        var d = ActiveDraft;
        foreach (var h in _sliderHandles)
        {
            double val = Math.Clamp(h.Def.Get(d), h.Def.Min, h.Def.Max);
            h.Slider.Value = val;
            h.ValueRun.Text = Math.Round(val).ToString(CultureInfo.InvariantCulture);
        }
        if (AtriumTintStrengthSlider != null)
        {
            double pct = Math.Round(Math.Clamp(d.TintStrength, 0.0, 1.0) * 100.0);
            AtriumTintStrengthSlider.Value = pct;
            if (AtriumTintStrengthValueText != null)
            {
                AtriumTintStrengthValueText.Text = $"{pct:0}%";
            }
        }
        if (AtriumFollowCoverTintSwitch != null)
        {
            AtriumFollowCoverTintSwitch.IsOn = d.FollowCoverTint;
        }
        if (AtriumInkButtonsGrid != null)
        {
            UpdateSegmentTrackVisuals(AtriumInkButtonsGrid.Children, d.TextColor);
        }
        SyncTintUi();
        UpdatePresetCardsUi();
        _loadingMaterial = false;
    }

    private void SyncTintUi(bool skipPicker = false)
    {
        Color c = AtriumGlassMaterial.RgbToColor(ActiveDraft.Tint);
        if (!skipPicker && AtriumTintPicker != null)
        {
            bool prev = _loadingMaterial;
            _loadingMaterial = true;
            AtriumTintPicker.Color = c;
            _loadingMaterial = prev;
        }
        if (AtriumTintSwatchDot != null) AtriumTintSwatchDot.Fill = new SolidColorBrush(c);
        if (AtriumTintHexText != null)
        {
            Typography.SetNumeralAlignment(AtriumTintHexText, FontNumeralAlignment.Tabular);
            AtriumTintHexText.Text = ActiveDraft.TintHexString;
        }
        foreach (var (rgb, ring) in _tintSwatchRings)
        {
            ring.Opacity = rgb == ActiveDraft.Tint ? 1.0 : 0.0;
        }
    }

    private void UpdatePresetCardsUi()
    {
        string p = ActiveDraft.Preset;
        StylePresetButton(BtnPresetLiquid, p == "liquid");
        StylePresetButton(BtnPresetFrosted, p == "frosted");
        StylePresetButton(BtnPresetCustom, p is not ("liquid" or "frosted"));
    }

    private static void StylePresetButton(Button? btn, bool active)
    {
        if (btn == null) return;
        btn.Background = new SolidColorBrush(Color.FromArgb(active ? (byte)36 : (byte)18, 255, 255, 255));
        btn.BorderBrush = active
            ? new SolidColorBrush(Color.FromArgb(216, 255, 255, 255))
            : new SolidColorBrush(Color.FromArgb(38, 255, 255, 255));
    }

    private static void UpdateSegmentTrackVisuals(UIElementCollection children, string activeTag)
    {
        foreach (var child in children)
        {
            if (child is Button b && b.Tag is string tag)
            {
                bool active = string.Equals(tag, activeTag, StringComparison.OrdinalIgnoreCase);
                b.Background = new SolidColorBrush(active ? Color.FromArgb(68, 255, 255, 255) : Colors.Transparent);
                b.Foreground = new SolidColorBrush(active ? Colors.White : Color.FromArgb(204, 255, 255, 255));
                b.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }
    }

    private void ApplyActiveDraftLive()
    {
        switch (_editingMaterialScope)
        {
            case "card":
                AtriumGlassSettings.ApplyPlayerCardLive(_draftCardMaterial);
                break;
            case "island":
                AtriumGlassSettings.ApplyIslandLive(_draftIslandMaterial);
                break;
            default:
                AtriumGlassSettings.ApplyLive(_draftMainMaterial);
                break;
        }
    }

    private void OnMaterialEdited(bool onlyCustomSwatch, bool saveImmediately = false)
    {
        ApplyActiveDraftLive();
        RequestHeroRender();
        RequestSwatchesRender(onlyCustomSwatch);
        if (saveImmediately) SaveConfig();
        else ScheduleAutoSave();
    }

    // ---- Live Atrium Hero Specimen + 5x Optical Loupe + 3 Preset Swatches ----

    private void OnAtriumHeroSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (AtriumHeroCanvas != null && e.NewSize.Width > 0 && e.NewSize.Height > 0)
        {
            AtriumHeroCanvas.Width = e.NewSize.Width;
            AtriumHeroCanvas.Height = e.NewSize.Height;
            AtriumHeroCanvas.Clip = new RectangleGeometry { Rect = new Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
        }
        LayoutSpecimenBarOverlay(e.NewSize.Width, e.NewSize.Height);
        RequestHeroRender();
        RequestSwatchesRender(onlyCustom: false);
    }

    private static (double BarX, double BarY, double BarW, double BarH, double Radius, double Scale, double LoupeX0, double LoupeY0, double LoupeW, double LoupeH)
        ComputeSpecimenGeometry(double stageW, double stageH, string scope)
    {
        double scale = Math.Clamp((stageW - 44.0) / 680.0, 0.65, 1.0);
        double barW, barH, radius, barX, barY;
        if (scope == "card")
        {
            // Direct 1:1 PlayerCard aspect ratio (~440x174) mapped inside Hero specimen
            barH = Math.Round(Math.Min(stageH - 36.0, 142.0 * scale));
            barW = Math.Round(Math.Min(stageW - 60.0, barH * (440.0 / 174.0)));
            radius = Math.Round(24.0 * scale);
            barX = Math.Round((stageW - barW) * 0.42);
            barY = Math.Round((stageH - barH) * 0.52);
        }
        else
        {
            barH = Math.Round(56.0 * scale);
            barW = Math.Round(Math.Min(stageW - 48.0, 540.0 * scale));
            radius = barH * 0.5;
            barX = Math.Round((stageW - barW) * 0.5);
            barY = Math.Round(stageH - barH - 18.0 * scale);
        }

        double loupeW = 44.0;
        double loupeH = 34.0;
        double loupeX0 = barX + barW - loupeW + 8.0;
        double loupeY0 = barY - 4.0;
        return (barX, barY, barW, barH, radius, scale, loupeX0, loupeY0, loupeW, loupeH);
    }

    private void LayoutSpecimenBarOverlay(double stageW, double stageH)
    {
        if (AtriumHeroCanvas == null || AtriumLoupeCanvas == null || stageW < 120 || stageH < 80) return;

        var g = ComputeSpecimenGeometry(stageW, stageH, _editingMaterialScope);

        // Rebuild specimen icons & clock inside HeroCanvas (1x) and LoupeCanvas (5x)
        while (AtriumHeroCanvas.Children.Count > 1) AtriumHeroCanvas.Children.RemoveAt(1);
        AtriumLoupeCanvas.Children.Clear();
        _heroInkTexts.Clear();
        _heroInkIcons.Clear();
        _loupeInkTexts.Clear();
        _loupeInkIcons.Clear();

        if (AtriumLoupe != null)
        {
            double lw = Math.Round(g.LoupeW * LoupeZoom);
            double lh = Math.Round(g.LoupeH * LoupeZoom);
            AtriumLoupe.Width = lw;
            AtriumLoupe.Height = lh;
            AtriumLoupeCanvas.Width = lw;
            AtriumLoupeCanvas.Height = lh;
            AtriumLoupeCanvas.Clip = new RectangleGeometry { Rect = new Rect(0, 0, lw, lh) };
        }

        if (_editingMaterialScope == "card")
        {
            PopulatePlayerCardFace(AtriumHeroCanvas, g, 1.0, 0.0, 0.0, _heroInkIcons, _heroInkTexts);
            PopulatePlayerCardFace(AtriumLoupeCanvas, g, LoupeZoom, g.LoupeX0, g.LoupeY0, _loupeInkIcons, _loupeInkTexts);
        }
        else
        {
            PopulateBarFace(AtriumHeroCanvas, g, 1.0, 0.0, 0.0, _heroInkIcons, _heroInkTexts);
            PopulateBarFace(AtriumLoupeCanvas, g, LoupeZoom, g.LoupeX0, g.LoupeY0, _loupeInkIcons, _loupeInkTexts);
        }
        UpdateSpecimenFaceInk();
    }

    private static void PopulatePlayerCardFace(
        Canvas canvas,
        (double BarX, double BarY, double BarW, double BarH, double Radius, double Scale, double LoupeX0, double LoupeY0, double LoupeW, double LoupeH) g,
        double zoom,
        double originX,
        double originY,
        List<FontIcon> iconSink,
        List<TextBlock> textSink)
    {
        double pad = 16.0 * g.Scale;
        double artSide = 44.0 * g.Scale;
        var artBox = new Border
        {
            Width = artSide * zoom,
            Height = artSide * zoom,
            CornerRadius = new CornerRadius(10.0 * g.Scale * zoom),
            Background = new SolidColorBrush(Color.FromArgb(64, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)),
            BorderThickness = new Thickness(1.0 * zoom),
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(artBox, (g.BarX + pad - originX) * zoom);
        Canvas.SetTop(artBox, (g.BarY + pad - originY) * zoom);
        canvas.Children.Add(artBox);

        var titleTb = new TextBlock
        {
            Text = "Spinora Liquid Glass",
            FontSize = 13.5 * g.Scale * zoom,
            FontWeight = FontWeights.Bold,
            IsHitTestVisible = false,
        };
        var artistTb = new TextBlock
        {
            Text = "播放控制卡实时材质预览",
            FontSize = 10.5 * g.Scale * zoom,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(titleTb, (g.BarX + pad + artSide + 12.0 * g.Scale - originX) * zoom);
        Canvas.SetTop(titleTb, (g.BarY + pad + 4.0 * g.Scale - originY) * zoom);
        Canvas.SetLeft(artistTb, (g.BarX + pad + artSide + 12.0 * g.Scale - originX) * zoom);
        Canvas.SetTop(artistTb, (g.BarY + pad + 24.0 * g.Scale - originY) * zoom);
        canvas.Children.Add(titleTb);
        canvas.Children.Add(artistTb);
        textSink.Add(titleTb);
        textSink.Add(artistTb);

        // Mini progress track
        var track = new Border
        {
            Width = (g.BarW - pad * 2) * zoom,
            Height = Math.Max(2.0, 3.0 * g.Scale * zoom),
            CornerRadius = new CornerRadius(2.0 * zoom),
            Background = new SolidColorBrush(Color.FromArgb(96, 255, 255, 255)),
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(track, (g.BarX + pad - originX) * zoom);
        Canvas.SetTop(track, (g.BarY + g.BarH * 0.56 - originY) * zoom);
        canvas.Children.Add(track);

        // Transport icons: Queue, Prev, Play, Next, Heart
        string[] cardGlyphs = { "\uE8FD", "\uE892", "\uE768", "\uE893", "\uEB51" };
        double[] xRatios = { 0.12, 0.34, 0.50, 0.66, 0.88 };
        double btnY = g.BarY + g.BarH * 0.78;
        for (int i = 0; i < cardGlyphs.Length; i++)
        {
            double fz = (i == 2 ? 18.0 : 14.5) * g.Scale * zoom;
            var fi = new FontIcon
            {
                Glyph = cardGlyphs[i],
                FontSize = fz,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(fi, (g.BarX + g.BarW * xRatios[i] - originX) * zoom - fz * 0.5);
            Canvas.SetTop(fi, (btnY - originY) * zoom - fz * 0.5);
            canvas.Children.Add(fi);
            iconSink.Add(fi);
        }
    }

    private static void PopulateBarFace(
        Canvas canvas,
        (double BarX, double BarY, double BarW, double BarH, double Radius, double Scale, double LoupeX0, double LoupeY0, double LoupeW, double LoupeH) g,
        double zoom,
        double originX,
        double originY,
        List<FontIcon> iconSink,
        List<TextBlock> textSink)
    {
        string[] glyphs = { "\uE958", "\uE768", "\uE8FD", "\uE7B8", "\uE72D" };
        double iconFont = 16.5 * g.Scale * zoom;
        double pitch = 42.0 * g.Scale;
        double startX = g.BarX + 24.0 * g.Scale;
        double centerY = g.BarY + g.BarH * 0.5;

        for (int i = 0; i < glyphs.Length; i++)
        {
            double cx = (startX + i * pitch + 14.0 * g.Scale - originX) * zoom;
            double cy = (centerY - originY) * zoom;
            var fi = new FontIcon
            {
                Glyph = glyphs[i],
                FontSize = iconFont,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(fi, cx - iconFont * 0.5);
            Canvas.SetTop(fi, cy - iconFont * 0.5);
            canvas.Children.Add(fi);
            iconSink.Add(fi);
        }

        // Right-hand clock + notification bell (visible right inside the 5x Loupe!)
        var now = DateTime.Now;
        var timeTb = new TextBlock
        {
            Text = now.ToString("HH:mm", CultureInfo.InvariantCulture),
            FontSize = 12.5 * g.Scale * zoom,
            FontWeight = FontWeights.SemiBold,
            IsHitTestVisible = false,
        };
        Typography.SetNumeralAlignment(timeTb, FontNumeralAlignment.Tabular);
        var dateTb = new TextBlock
        {
            Text = now.ToString("yyyy/M/d", CultureInfo.InvariantCulture),
            FontSize = 9.5 * g.Scale * zoom,
            IsHitTestVisible = false,
        };
        Typography.SetNumeralAlignment(dateTb, FontNumeralAlignment.Tabular);

        double rightBellX = g.BarX + g.BarW - 22.0 * g.Scale;
        double clockX = rightBellX - 82.0 * g.Scale;
        Canvas.SetLeft(timeTb, (clockX - originX) * zoom);
        Canvas.SetTop(timeTb, (g.BarY + g.BarH * 0.21 - originY) * zoom);
        Canvas.SetLeft(dateTb, (clockX - 4.0 * g.Scale - originX) * zoom);
        Canvas.SetTop(dateTb, (g.BarY + g.BarH * 0.53 - originY) * zoom);
        canvas.Children.Add(timeTb);
        canvas.Children.Add(dateTb);
        textSink.Add(timeTb);
        textSink.Add(dateTb);

        double bellBox = 24.0 * g.Scale * zoom;
        var bell = new FontIcon
        {
            Glyph = "\uEA8F",
            FontSize = 15.0 * g.Scale * zoom,
            Width = bellBox,
            Height = bellBox,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(bell, (rightBellX - originX) * zoom - bellBox * 0.5);
        Canvas.SetTop(bell, (centerY - originY) * zoom - bellBox * 0.5);
        canvas.Children.Add(bell);
        iconSink.Add(bell);
    }

    private void UpdateSpecimenFaceInk()
    {
        var d = ActiveDraft;
        bool dark = d.TextColor == "dark" || (d.TextColor == "auto" && _specimenDarkInk);
        var fg = new SolidColorBrush(dark ? Color.FromArgb(235, 17, 19, 23) : Color.FromArgb(245, 255, 255, 255));
        var sub = new SolidColorBrush(dark ? Color.FromArgb(172, 26, 30, 38) : Color.FromArgb(196, 244, 247, 255));

        foreach (var ic in _heroInkIcons) ic.Foreground = fg;
        foreach (var ic in _loupeInkIcons) ic.Foreground = fg;
        for (int i = 0; i < _heroInkTexts.Count; i++) _heroInkTexts[i].Foreground = (i % 2 == 1) ? sub : fg;
        for (int i = 0; i < _loupeInkTexts.Count; i++) _loupeInkTexts[i].Foreground = (i % 2 == 1) ? sub : fg;
    }

    private void RequestHeroRender()
    {
        if (_heroWorker == null || AtriumHeroFrame == null) return;
        if (PageLiquidGlassSettings?.Visibility != Visibility.Visible) return;
        double w = AtriumHeroFrame.ActualWidth;
        double h = AtriumHeroFrame.ActualHeight;
        if (w < 80 || h < 80) return;
        double rs = Math.Clamp(XamlRoot?.RasterizationScale ?? 1.0, 1.0, 2.0);
        bool showLoupe = AtriumLoupeSwitch?.IsOn ?? true;
        _heroWorker.Post(new HeroRenderJob(ActiveDraft.Clone(), w, h, rs, showLoupe, _selectedBgKind, _bgGen, _editingMaterialScope));
    }

    private void RequestSwatchesRender(bool onlyCustom)
    {
        if (_swatchWorker == null || PageLiquidGlassSettings?.Visibility != Visibility.Visible) return;
        _swatchWorker.Post(new SwatchRenderJob(
            AtriumGlassMaterial.Liquid(),
            AtriumGlassMaterial.Frosted(),
            ActiveDraft.Clone(),
            onlyCustom,
            _selectedBgKind,
            _bgGen,
            _editingMaterialScope));
    }

    private AtriumSpecimenPhoto EnsureSpecimenPhoto(string kind, int gen)
    {
        string key = $"{kind}:{gen}";
        if (_cachedPhoto != null && _cachedPhotoKey == key) return _cachedPhoto;
        var built = AtriumSpecimenPhoto.Build(kind);
        _cachedPhoto = built;
        _cachedPhotoKey = key;
        return built;
    }

    private void RunHeroRenderJob(HeroRenderJob j)
    {
        int pw = (int)Math.Round(j.StageW * j.RasterScale);
        int ph = (int)Math.Round(j.StageH * j.RasterScale);
        if (pw < 32 || ph < 32) return;

        var photo = EnsureSpecimenPhoto(j.BgKind, j.BgGen);
        string bgKey = $"{pw}x{ph}:{j.BgKind}:{j.BgGen}";
        bool newBg = false;
        if (_heroBackdropCache == null || _heroBackdropKey != bgKey)
        {
            _heroBackdropCache = AtriumBackdropPyramid.Create(pw, ph, j.StageW, j.StageH, 0, 0, j.RasterScale, photo);
            _heroBackdropKey = bgKey;
            newBg = true;
        }
        var bg = _heroBackdropCache;

        var g = ComputeSpecimenGeometry(j.StageW, j.StageH, j.Scope);
        int bx = (int)Math.Round(g.BarX * j.RasterScale);
        int by = (int)Math.Round(g.BarY * j.RasterScale);
        int bw = (int)Math.Round(g.BarW * j.RasterScale);
        int bh = (int)Math.Round(g.BarH * j.RasterScale);
        double heroMaxRim = Math.Min(bw, bh) * 0.44;
        var spec = AtriumPreviewSpec.For(j.Material, g.Radius / g.Scale, g.Scale * j.RasterScale, heroMaxRim);
        int inset = (int)spec.Inset;
        int gw = bw + 2 * inset;
        int gh = bh + 2 * inset;
        byte[] overlayPx = new byte[gw * gh * 4];
        AtriumPreviewRenderer.DrawOverlay(bg, overlayPx, bx - inset, by - inset, gw, gh, spec);
        float luma = AtriumPreviewRenderer.MeanLuma(overlayPx, gw, inset + bh / 2, inset + bh / 4, inset + Math.Max(bh / 2 + 1, bw - bh / 2), inset + bh * 3 / 4);

        byte[]? loupePx = null;
        int lw = 0, lh = 0;
        if (j.ShowLoupe)
        {
            double ppd = LoupeZoom * j.RasterScale;
            lw = (int)Math.Round(Math.Round(g.LoupeW * LoupeZoom) * j.RasterScale);
            lh = (int)Math.Round(Math.Round(g.LoupeH * LoupeZoom) * j.RasterScale);
            string lKey = $"{lw}x{lh}:{g.LoupeX0:F1},{g.LoupeY0:F1}:{j.BgKind}:{j.BgGen}";
            if (_loupeBackdropCache == null || _loupeBackdropKey != lKey)
            {
                _loupeBackdropCache = AtriumBackdropPyramid.Create(lw, lh, j.StageW, j.StageH, g.LoupeX0, g.LoupeY0, ppd, photo);
                _loupeBackdropKey = lKey;
            }
            var lbg = _loupeBackdropCache;
            loupePx = new byte[lbg.Base.Length];
            Buffer.BlockCopy(lbg.Base, 0, loupePx, 0, loupePx.Length);
            int lbw = (int)Math.Round(g.BarW * ppd);
            int lbh = (int)Math.Round(g.BarH * ppd);
            var lspec = AtriumPreviewSpec.For(j.Material, g.Radius / g.Scale, g.Scale * ppd, Math.Min(lbw, lbh) * 0.44);
            int linset = (int)lspec.Inset;
            int lbx = (int)Math.Round((g.BarX - g.LoupeX0) * ppd);
            int lby = (int)Math.Round((g.BarY - g.LoupeY0) * ppd);
            AtriumPreviewRenderer.DrawComposite(lbg, loupePx, lbx - linset, lby - linset, lbw + 2 * linset, lbh + 2 * linset, lspec);
        }

        byte[]? bgCopy = newBg ? bg.Base : null;
        double dipX = (bx - inset) / j.RasterScale;
        double dipY = (by - inset) / j.RasterScale;
        double dipW = gw / j.RasterScale;
        double dipH = gh / j.RasterScale;

        DispatcherQueue?.TryEnqueue(() =>
        {
            if (bgCopy != null)
            {
                var bgBmp = new WriteableBitmap(pw, ph);
                using (var s = bgBmp.PixelBuffer.AsStream()) s.Write(bgCopy, 0, bgCopy.Length);
                bgBmp.Invalidate();
                _heroBgBrush.ImageSource = bgBmp;
            }

            var gBmp = new WriteableBitmap(gw, gh);
            using (var s = gBmp.PixelBuffer.AsStream()) s.Write(overlayPx, 0, overlayPx.Length);
            gBmp.Invalidate();
            _heroGlassOverlay.Source = gBmp;
            _heroGlassOverlay.Width = dipW;
            _heroGlassOverlay.Height = dipH;
            Canvas.SetLeft(_heroGlassOverlay, dipX);
            Canvas.SetTop(_heroGlassOverlay, dipY);

            bool nextDark = _specimenDarkInk ? luma >= 0.42f : luma > 0.50f;
            if (nextDark != _specimenDarkInk)
            {
                _specimenDarkInk = nextDark;
                UpdateSpecimenFaceInk();
            }

            if (loupePx != null && lw > 0 && lh > 0)
            {
                var lBmp = new WriteableBitmap(lw, lh);
                using (var s = lBmp.PixelBuffer.AsStream()) s.Write(loupePx, 0, loupePx.Length);
                lBmp.Invalidate();
                _loupeBgBrush.ImageSource = lBmp;
            }
        });
    }

    private void RunSwatchRenderJob(SwatchRenderJob j)
    {
        const int W = 360, H = 108;
        const double Rs = 1.5;
        var photo = EnsureSpecimenPhoto(j.BgKind, j.BgGen);
        string key = $"{W}x{H}:{j.BgKind}:{j.BgGen}";
        if (_swatchBackdropCache == null || _swatchBackdropKey != key)
        {
            _swatchBackdropCache = AtriumBackdropPyramid.Create(W, H, 240, 72, 0, 0, Rs, photo);
            _swatchBackdropKey = key;
        }
        var bg = _swatchBackdropCache;

        byte[] RenderOne(AtriumGlassMaterial mat)
        {
            int bw = j.Scope == "card" ? (int)Math.Round(152 * Rs) : (int)Math.Round(170 * Rs);
            int bh = j.Scope == "card" ? (int)Math.Round(56 * Rs) : (int)Math.Round(36 * Rs);
            double cornerDip = j.Scope == "card" ? 16.0 : 30.0;
            // Strict physical rim clamp so high Refraction (60px) never causes striped distortion in small swatches!
            double swatchMaxRim = Math.Min(bw, bh) * 0.42;
            var spec = AtriumPreviewSpec.For(mat, cornerDip, 0.55 * Rs, swatchMaxRim);
            int inset = (int)spec.Inset;
            int bx = (W - bw) / 2, by = (H - bh) / 2;
            byte[] px = new byte[bg.Base.Length];
            Buffer.BlockCopy(bg.Base, 0, px, 0, px.Length);
            AtriumPreviewRenderer.DrawComposite(bg, px, bx - inset, by - inset, bw + 2 * inset, bh + 2 * inset, spec);
            return px;
        }

        byte[]? liqPx = j.OnlyCustom ? null : RenderOne(j.Liquid);
        byte[]? froPx = j.OnlyCustom ? null : RenderOne(j.Frosted);
        byte[] cusPx = RenderOne(j.Custom);

        DispatcherQueue?.TryEnqueue(() =>
        {
            static void ApplySwatch(Border? target, byte[]? bytes)
            {
                if (target == null || bytes == null) return;
                var bmp = new WriteableBitmap(W, H);
                using (var s = bmp.PixelBuffer.AsStream()) s.Write(bytes, 0, bytes.Length);
                bmp.Invalidate();
                target.Background = new ImageBrush { ImageSource = bmp, Stretch = Stretch.UniformToFill };
            }
            ApplySwatch(SwatchLiquid, liqPx);
            ApplySwatch(SwatchFrosted, froPx);
            ApplySwatch(SwatchCustom, cusPx);
        });
    }

    // ---- Navigation & Config Persistence ----

    private void ShowSettingsMenu()
    {
        CloseSettingsDropdown();
        if (_rootElement is not FrameworkElement root) return;
        if (root.FindName("SettingsMenuPage") is UIElement menu) menu.Visibility = Visibility.Visible;
        if (root.FindName("PageLiquidGlassSettings") is UIElement p0) p0.Visibility = Visibility.Collapsed;
        if (root.FindName("PageLyricsSettings") is UIElement p1) p1.Visibility = Visibility.Collapsed;
        if (root.FindName("PageIslandSyncSettings") is UIElement p2) p2.Visibility = Visibility.Collapsed;
        if (root.FindName("PageFeedbackSettings") is UIElement p3) p3.Visibility = Visibility.Collapsed;
        if (root.FindName("PageUpdateSettings") is UIElement p4) p4.Visibility = Visibility.Collapsed;
        if (root.FindName("BtnBackToSettingsMenu") is UIElement back) back.Visibility = Visibility.Collapsed;
        if (root.FindName("SettingsHeaderTitle") is TextBlock ht) ht.Text = "设置中心 · Spinora Native";
        if (root.FindName("SettingsHeaderSubtitle") is TextBlock hs) hs.Text = "所有修改实时生效并自动保存";
        (_rootElement as LiquidGlassControl)?.NotifyContentChanged();
    }

    private void OpenSubPage(string key)
    {
        if (_rootElement is not FrameworkElement root) return;
        bool isMaterialPage = key is "liquid_glass" or "card_glass" or "island_glass";
        if (isMaterialPage)
        {
            _editingMaterialScope = key switch
            {
                "card_glass" => "card",
                "island_glass" => "island",
                _ => "main",
            };
            _selectedBgKind = _editingMaterialScope switch
            {
                "island" => "wallpaper",
                "card" => "cover",
                _ => "flow",
            };
            _bgGen++;
            if (AtriumBgButtonsPanel != null)
            {
                UpdateSegmentTrackVisuals(AtriumBgButtonsPanel.Children, _selectedBgKind);
            }
            if (root.FindName("AtriumMaterialScopeGrid") is Grid scopeGrid)
            {
                UpdateSegmentTrackVisuals(scopeGrid.Children, _editingMaterialScope);
            }
            SyncAtriumControlsFromDraft();
        }

        if (root.FindName("SettingsMenuPage") is UIElement menu) menu.Visibility = Visibility.Collapsed;
        if (root.FindName("PageLiquidGlassSettings") is UIElement p0) p0.Visibility = isMaterialPage ? Visibility.Visible : Visibility.Collapsed;
        if (root.FindName("PageLyricsSettings") is UIElement p1) p1.Visibility = key == "lyrics" ? Visibility.Visible : Visibility.Collapsed;
        if (root.FindName("PageIslandSyncSettings") is UIElement p2) p2.Visibility = key == "island_sync" ? Visibility.Visible : Visibility.Collapsed;
        if (root.FindName("PageFeedbackSettings") is UIElement p3) p3.Visibility = key == "feedback" ? Visibility.Visible : Visibility.Collapsed;
        if (root.FindName("PageUpdateSettings") is UIElement p4) p4.Visibility = key == "update" ? Visibility.Visible : Visibility.Collapsed;
        if (root.FindName("BtnBackToSettingsMenu") is UIElement back) back.Visibility = Visibility.Visible;

        var (title, subtitle) = key switch
        {
            "liquid_glass" => ("设置中心 / 液态玻璃", "主界面与弹窗"),
            "card_glass" => ("设置中心 / 液态玻璃", "播放控制卡"),
            "island_glass" => ("设置中心 / 液态玻璃", "桌面灵动岛"),
            "lyrics" => ("设置中心 / 歌词设置", "繁简转换、歌词字体、配色方案、滚动与当前唱句动画"),
            "island_sync" => ("设置中心 / 云同步 (WebDAV)", "配置 WebDAV 云盘歌单与个性化配置同步地址"),
            "feedback" => ("设置中心 / 问题 Bug 与意见建议", "提交异常问题反馈、优化建议或查看本地日志"),
            "update" => ("设置中心 / 软件更新", "查看当前版本信息并检查软件内更新"),
            _ => ("设置中心 · Spinora Native", "所有修改实时生效并自动保存"),
        };
        if (root.FindName("SettingsHeaderTitle") is TextBlock ht) ht.Text = title;
        if (root.FindName("SettingsHeaderSubtitle") is TextBlock hs) hs.Text = subtitle;
        (_rootElement as LiquidGlassControl)?.NotifyContentChanged();

        if (isMaterialPage)
        {
            DispatcherQueue?.TryEnqueue(() =>
            {
                if (AtriumHeroFrame != null && AtriumHeroFrame.ActualWidth > 0)
                {
                    LayoutSpecimenBarOverlay(AtriumHeroFrame.ActualWidth, AtriumHeroFrame.ActualHeight);
                }
                RequestHeroRender();
                RequestSwatchesRender(onlyCustom: false);
            });
        }
    }

    public void OpenLyricsSettingsForVerify() => OpenSubPage("lyrics");

    private static string ResolveOptionLabel((string Tag, string Label)[] options, string tag)
    {
        foreach (var opt in options)
        {
            if (string.Equals(opt.Tag, tag, StringComparison.OrdinalIgnoreCase))
                return opt.Label;
        }
        return options.Length > 0 ? options[0].Label : tag;
    }

    private void SyncSettingsDropdownLabels()
    {
        if (_txtDropLyricFont != null) _txtDropLyricFont.Text = ResolveOptionLabel(LyricCjkFontOptions, _lyricFontTag);
        if (_txtDropLyricFontLatin != null) _txtDropLyricFontLatin.Text = ResolveOptionLabel(LyricLatinFontOptions, _lyricLatinFontTag);
        if (_txtDropLyricColor != null) _txtDropLyricColor.Text = ResolveOptionLabel(LyricColorOptions, _lyricColorTag);
        if (_txtDropLyricScrollAnim != null) _txtDropLyricScrollAnim.Text = ResolveOptionLabel(LyricScrollAnimOptions, _lyricScrollAnimTag);
        if (_txtDropLyricActiveAnim != null) _txtDropLyricActiveAnim.Text = ResolveOptionLabel(LyricActiveAnimOptions, _lyricActiveAnimTag);
        if (_txtDropFeedbackType != null) _txtDropFeedbackType.Text = ResolveOptionLabel(FeedbackTypeOptions, _feedbackTypeTag);
    }

    private void OpenSettingsDropdown(string key, FrameworkElement anchor, (string Tag, string Label)[] options, string activeTag, Action<string> onPick)
    {
        if (_settingsRootGrid == null || _settingsDropdownOverlayHost == null || _settingsDropdownMenuCard == null || _settingsDropdownItemsPanel == null)
            return;

        if (_openSettingsDropdownKey == key && _settingsDropdownOverlayHost.Visibility == Visibility.Visible)
        {
            CloseSettingsDropdown();
            return;
        }

        _openSettingsDropdownKey = key;
        _settingsDropdownItemsPanel.Children.Clear();

        foreach (var opt in options)
        {
            bool sel = string.Equals(opt.Tag, activeTag, StringComparison.OrdinalIgnoreCase);
            var rowBtn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(12, 8, 12, 8),
                CornerRadius = new CornerRadius(11),
                BorderThickness = new Thickness(sel ? 1 : 0),
                Background = new SolidColorBrush(sel ? Color.FromArgb(52, 255, 255, 255) : Colors.Transparent),
                BorderBrush = new SolidColorBrush(sel ? Color.FromArgb(180, 255, 255, 255) : Colors.Transparent),
                Foreground = new SolidColorBrush(sel ? Colors.White : Color.FromArgb(224, 255, 255, 255)),
                FontWeight = sel ? FontWeights.SemiBold : FontWeights.Normal,
                FontSize = 12.5,
                Content = opt.Label,
            };
            string pickedTag = opt.Tag;
            rowBtn.Click += (_, _) =>
            {
                onPick(pickedTag);
                CloseSettingsDropdown();
            };
            _settingsDropdownItemsPanel.Children.Add(rowBtn);
        }

        _settingsDropdownOverlayHost.Visibility = Visibility.Visible;
        _settingsDropdownMenuCard.UpdateLayout();

        try
        {
            var pt = anchor.TransformToVisual(_settingsRootGrid).TransformPoint(new Windows.Foundation.Point(0, 0));
            double rootW = Math.Max(400, _settingsRootGrid.ActualWidth);
            double rootH = Math.Max(300, _settingsRootGrid.ActualHeight);
            double menuW = Math.Max(220, _settingsDropdownMenuCard.DesiredSize.Width > 20 ? _settingsDropdownMenuCard.DesiredSize.Width : 240);
            double menuH = Math.Min(280, Math.Max(90, options.Length * 38 + 20));
            double left = Math.Clamp(pt.X, 4, Math.Max(4, rootW - menuW - 8));
            double top = pt.Y + anchor.ActualHeight + 6;
            if (top + menuH > rootH - 8)
            {
                top = Math.Max(8, pt.Y - menuH - 6);
            }
            _settingsDropdownMenuCard.Margin = new Thickness(left, top, 0, 0);
        }
        catch { }

        _settingsDropdownMenuCard.NotifyContentChanged();
        AtriumMotion.AnimatePopOpen(_settingsDropdownMenuCard, 0.2f, 0.0f);
    }

    private void CloseSettingsDropdown()
    {
        _openSettingsDropdownKey = null;
        if (_settingsDropdownOverlayHost != null)
        {
            _settingsDropdownOverlayHost.Visibility = Visibility.Collapsed;
        }
    }

    private void LoadConfig()
    {
        string json = NativeCore.ConsumeUtf8(NativeCore.spinora_l0_load_config_json());
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.TryGetProperty("carrier_mode", out var cm) && cm.GetString() is { } cms) _preservedCarrierMode = cms;
            if (r.TryGetProperty("auto_hide_hud_secs", out var ah) && ah.TryGetUInt32(out uint ahs)) _preservedHudSecs = ahs;
            if (r.TryGetProperty("dynamic_cover_mode", out var dm) && dm.GetString() is { } dms) _preservedDynCoverMode = dms;
            if (r.TryGetProperty("island_enabled", out var ie) && (ie.ValueKind == JsonValueKind.True || ie.ValueKind == JsonValueKind.False))
                _preservedIslandEnabled = ie.GetBoolean();
            if (r.TryGetProperty("convert_t2s", out var t2s) && T2sToggle != null && (t2s.ValueKind == JsonValueKind.True || t2s.ValueKind == JsonValueKind.False))
                T2sToggle.IsOn = t2s.GetBoolean();
            if (r.TryGetProperty("webdav_url", out var u) && WebDavUrlBox != null)
                WebDavUrlBox.Text = u.GetString() ?? "";
            if (r.TryGetProperty("lyric_font", out var lf) && !string.IsNullOrWhiteSpace(lf.GetString())) _lyricFontTag = lf.GetString()!;
            if (r.TryGetProperty("lyric_font_latin", out var lfl) && !string.IsNullOrWhiteSpace(lfl.GetString())) _lyricLatinFontTag = lfl.GetString()!;
            if (r.TryGetProperty("lyric_color", out var lc) && !string.IsNullOrWhiteSpace(lc.GetString()))
            {
                string cTag = lc.GetString()!;
                _lyricColorTag = cTag == "white" ? "auto" : cTag;
            }
            if (r.TryGetProperty("lyric_scroll_anim", out var ls) && !string.IsNullOrWhiteSpace(ls.GetString())) _lyricScrollAnimTag = ls.GetString()!;
            if (r.TryGetProperty("lyric_active_anim", out var la) && !string.IsNullOrWhiteSpace(la.GetString())) _lyricActiveAnimTag = la.GetString()!;

            if (r.TryGetProperty("auto_check_updates", out var acu) && (acu.ValueKind == JsonValueKind.True || acu.ValueKind == JsonValueKind.False))
                AtriumGlassSettings.AutoCheckUpdates = acu.GetBoolean();
            if (r.TryGetProperty("auto_download_updates", out var adu) && (adu.ValueKind == JsonValueKind.True || adu.ValueKind == JsonValueKind.False))
                AtriumGlassSettings.AutoDownloadUpdates = adu.GetBoolean();
            if (r.TryGetProperty("update_include_prereleases", out var uip) && (uip.ValueKind == JsonValueKind.True || uip.ValueKind == JsonValueKind.False))
                AtriumGlassSettings.IncludePrereleases = uip.GetBoolean();
        }
        catch { }
        if (_rootElement?.FindName("AutoCheckUpdatesSwitch") is ToggleSwitch sChk) sChk.IsOn = AtriumGlassSettings.AutoCheckUpdates;
        if (_rootElement?.FindName("AutoDownloadUpdatesSwitch") is ToggleSwitch sDl) sDl.IsOn = AtriumGlassSettings.AutoDownloadUpdates;
        if (_rootElement?.FindName("IncludePrereleasesSwitch") is ToggleSwitch sPre) sPre.IsOn = AtriumGlassSettings.IncludePrereleases;
        SyncSettingsDropdownLabels();
    }

    public void SaveConfig()
    {
        string url = WebDavUrlBox?.Text.Trim() ?? "";
        AtriumGlassSettings.ApplyLive(_draftMainMaterial);
        AtriumGlassSettings.ApplyPlayerCardLive(_draftCardMaterial);
        AtriumGlassSettings.ApplyIslandLive(_draftIslandMaterial);

        AtriumGlassSettings.PatchAndSaveConfig(obj =>
        {
            obj["carrier_mode"] = _preservedCarrierMode;
            obj["language"] = "zh-CN";
            obj["auto_hide_hud_secs"] = _preservedHudSecs;
            obj["dynamic_cover_mode"] = _preservedDynCoverMode;
            obj["motion_cover_source"] = AtriumGlassSettings.MotionCoverSource;
            obj["motion_cover_expand_tall"] = AtriumGlassSettings.MotionCoverExpandTall;
            obj["cover_cache_dir"] = AtriumGlassSettings.CoverCacheDir;
            obj["auto_check_updates"] = AtriumGlassSettings.AutoCheckUpdates;
            obj["auto_download_updates"] = AtriumGlassSettings.AutoDownloadUpdates;
            obj["update_include_prereleases"] = AtriumGlassSettings.IncludePrereleases;
            obj["island_enabled"] = _preservedIslandEnabled;
            obj["island_glass_mode"] = "dxgi_refract";
            obj["convert_t2s"] = ConvertToSimplified;
            obj["lyric_font"] = SelectedLyricFont;
            obj["lyric_font_latin"] = SelectedLyricLatinFont;
            obj["lyric_color"] = SelectedLyricColor;
            obj["lyric_scroll_anim"] = SelectedLyricScrollAnim;
            obj["lyric_active_anim"] = SelectedLyricActiveAnim;
            obj["webdav_url"] = url;

            obj["glass_preset"] = _draftMainMaterial.Preset;
            obj["glass_transparency"] = _draftMainMaterial.Transparency;
            obj["glass_blur"] = _draftMainMaterial.Blur;
            obj["glass_refraction"] = _draftMainMaterial.Refraction;
            obj["glass_edge"] = _draftMainMaterial.Edge;
            obj["glass_dispersion"] = _draftMainMaterial.Dispersion;
            obj["glass_highlight"] = _draftMainMaterial.Highlight;
            obj["glass_shadow"] = _draftMainMaterial.Shadow;
            obj["glass_tint"] = _draftMainMaterial.TintHexString;
            obj["glass_tint_strength"] = _draftMainMaterial.TintStrength;
            obj["glass_follow_cover_tint"] = _draftMainMaterial.FollowCoverTint;
            obj["glass_text_color"] = _draftMainMaterial.TextColor;

            obj["island_glass_preset"] = _draftIslandMaterial.Preset;
            obj["island_glass_transparency"] = _draftIslandMaterial.Transparency;
            obj["island_glass_blur"] = _draftIslandMaterial.Blur;
            obj["island_glass_refraction"] = _draftIslandMaterial.Refraction;
            obj["island_glass_edge"] = _draftIslandMaterial.Edge;
            obj["island_glass_dispersion"] = _draftIslandMaterial.Dispersion;
            obj["island_glass_highlight"] = _draftIslandMaterial.Highlight;
            obj["island_glass_shadow"] = _draftIslandMaterial.Shadow;
            obj["island_glass_tint"] = _draftIslandMaterial.TintHexString;
            obj["island_glass_tint_strength"] = _draftIslandMaterial.TintStrength;
            obj["island_glass_follow_cover_tint"] = _draftIslandMaterial.FollowCoverTint;
            obj["island_glass_text_color"] = _draftIslandMaterial.TextColor;

            obj["card_glass_preset"] = _draftCardMaterial.Preset;
            obj["card_glass_transparency"] = _draftCardMaterial.Transparency;
            obj["card_glass_blur"] = _draftCardMaterial.Blur;
            obj["card_glass_refraction"] = _draftCardMaterial.Refraction;
            obj["card_glass_edge"] = _draftCardMaterial.Edge;
            obj["card_glass_dispersion"] = _draftCardMaterial.Dispersion;
            obj["card_glass_highlight"] = _draftCardMaterial.Highlight;
            obj["card_glass_shadow"] = _draftCardMaterial.Shadow;
            obj["card_glass_tint"] = _draftCardMaterial.TintHexString;
            obj["card_glass_tint_strength"] = _draftCardMaterial.TintStrength;
            obj["card_glass_follow_cover_tint"] = _draftCardMaterial.FollowCoverTint;
            obj["card_glass_text_color"] = _draftCardMaterial.TextColor;
        });

        (Application.Current as App)?.ApplyIslandGlassMode("dxgi_refract");
        (Application.Current as App)?.ApplyLyricStyle(SelectedLyricFont, SelectedLyricColor, SelectedLyricScrollAnim, SelectedLyricActiveAnim, SelectedLyricLatinFont);
    }

    private UpdateReleaseInfo? _discoveredUpdate;
    private CancellationTokenSource? _updateDownloadCts;

    private void ShowAvailableReleaseInUi(UpdateReleaseInfo info)
    {
        _discoveredUpdate = info;
        bool alreadyReady = !string.IsNullOrEmpty(AppUpdaterService.ReadyToInstallFilePath) &&
                            AppUpdaterService.ReadyToInstallRelease?.LatestVersion == info.LatestVersion &&
                            File.Exists(AppUpdaterService.ReadyToInstallFilePath);

        if (ActionStatusText != null)
        {
            string sizeLabel = info.AssetSizeBytes > 0 ? $"（{AppUpdaterService.FormatBytes(info.AssetSizeBytes)}）" : "";
            ActionStatusText.Text = alreadyReady
                ? $"新版本 v{info.LatestVersion} 已下载并校验完成，点击下方按钮立即重启完成更新。"
                : $"发现新版本 v{info.LatestVersion}{(info.IsPrerelease ? " [预览版]" : "")}{sizeLabel}，支持软件内直接更新。";
        }
        if (BtnInstallUpdate != null)
        {
            BtnInstallUpdate.Content = alreadyReady ? $"重启并安装 v{info.LatestVersion}" : $"下载并更新至 v{info.LatestVersion}";
            BtnInstallUpdate.Visibility = Visibility.Visible;
            BtnInstallUpdate.IsEnabled = true;
        }
        if (UpdateReleaseNotesPanel != null && UpdateReleaseNotesHost != null && UpdateReleaseNotesTitle != null)
        {
            UpdateReleaseNotesTitle.Text = $"AuraDisc v{info.LatestVersion} 更新内容";
            RenderStyledReleaseNotes(UpdateReleaseNotesHost, info.ReleaseNotes);
            UpdateReleaseNotesPanel.Visibility = Visibility.Visible;
        }
    }

    private static string StripMarkdownInline(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        return text.Replace("**", "").Replace("`", "").Trim();
    }

    private static void RenderStyledReleaseNotes(StackPanel host, string? rawNotes)
    {
        host.Children.Clear();
        string source = string.IsNullOrWhiteSpace(rawNotes) ? "包含性能优化与体验改进。" : rawNotes;
        var lines = source.Replace("\r\n", "\n").Split('\n');

        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line)) continue;

            // Parse any Markdown heading level (#, ##, ###, ####) cleanly and skip duplicate top version banner
            if (line.StartsWith('#'))
            {
                string heading = StripMarkdownInline(line.TrimStart('#').Trim());
                if (string.IsNullOrWhiteSpace(heading)) continue;
                if (heading.Contains("更新内容", StringComparison.OrdinalIgnoreCase) &&
                    (heading.Contains("AuraDisc", StringComparison.OrdinalIgnoreCase) || heading.Contains("Spinora", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
                var hdrPanel = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 7,
                    Margin = new Thickness(0, host.Children.Count > 0 ? 6 : 0, 0, 2),
                };
                hdrPanel.Children.Add(new Border
                {
                    Width = 3,
                    Height = 13,
                    CornerRadius = new CornerRadius(1.5),
                    Background = new SolidColorBrush(Color.FromArgb(255, 167, 139, 250)),
                    VerticalAlignment = VerticalAlignment.Center,
                });
                hdrPanel.Children.Add(new TextBlock
                {
                    Text = heading,
                    FontSize = 13,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(Colors.White),
                    TextWrapping = TextWrapping.Wrap,
                });
                host.Children.Add(hdrPanel);
                continue;
            }

            // Bullet or numbered list item
            string marker = "•";
            string content = line;
            if (line.StartsWith("- ") || line.StartsWith("* "))
            {
                content = line[2..].Trim();
            }
            else
            {
                int dotIdx = line.IndexOf(". ");
                if (dotIdx > 0 && dotIdx <= 3 && int.TryParse(line[..dotIdx], out int num))
                {
                    marker = $"{num}.";
                    content = line[(dotIdx + 2)..].Trim();
                }
            }

            var rowGrid = new Grid { ColumnSpacing = 8, Margin = new Thickness(4, 1, 0, 1) };
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var bulletTb = new TextBlock
            {
                Text = marker,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromArgb(210, 126, 232, 250)),
                Margin = new Thickness(0, 1, 0, 0),
            };
            Grid.SetColumn(bulletTb, 0);
            rowGrid.Children.Add(bulletTb);

            var tb = new TextBlock
            {
                FontSize = 12.2,
                LineHeight = 20,
                TextWrapping = TextWrapping.Wrap,
            };

            // Highlight bold lead-in before colon (e.g., "**标题**：说明" or "**标题**: 说明")
            int boldStart = content.IndexOf("**", StringComparison.Ordinal);
            int boldEnd = boldStart >= 0 ? content.IndexOf("**", boldStart + 2, StringComparison.Ordinal) : -1;
            if (boldStart == 0 && boldEnd > 2)
            {
                string lead = StripMarkdownInline(content[2..boldEnd]);
                string rest = StripMarkdownInline(content[(boldEnd + 2)..]);
                tb.Inlines.Add(new Run
                {
                    Text = lead,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Colors.White),
                });
                if (!string.IsNullOrEmpty(rest))
                {
                    tb.Inlines.Add(new Run
                    {
                        Text = rest,
                        Foreground = new SolidColorBrush(Color.FromArgb(208, 255, 255, 255)),
                    });
                }
            }
            else
            {
                tb.Inlines.Add(new Run
                {
                    Text = StripMarkdownInline(content),
                    Foreground = new SolidColorBrush(Color.FromArgb(214, 255, 255, 255)),
                });
            }

            Grid.SetColumn(tb, 1);
            rowGrid.Children.Add(tb);
            host.Children.Add(rowGrid);
        }
    }

    private async void CheckUpdateBtn_Click(object sender, RoutedEventArgs e)
    {
        if (BtnCheckUpdate != null) BtnCheckUpdate.IsEnabled = false;
        if (ActionStatusText != null) ActionStatusText.Text = "正在检查最新版本...";
        try
        {
            var info = await AppUpdaterService.CheckForUpdatesAsync(AtriumGlassSettings.IncludePrereleases);
            if (info.HasUpdate)
            {
                ShowAvailableReleaseInUi(info);
            }
            else if (AppUpdaterService.CompareSemVer(info.LatestVersion, info.CurrentVersion) > 0 && string.IsNullOrWhiteSpace(info.DownloadUrl))
            {
                _discoveredUpdate = null;
                if (BtnInstallUpdate != null) BtnInstallUpdate.Visibility = Visibility.Collapsed;
                if (UpdateReleaseNotesPanel != null && UpdateReleaseNotesHost != null && UpdateReleaseNotesTitle != null)
                {
                    UpdateReleaseNotesTitle.Text = $"AuraDisc v{info.LatestVersion} 更新内容";
                    RenderStyledReleaseNotes(UpdateReleaseNotesHost, info.ReleaseNotes);
                    UpdateReleaseNotesPanel.Visibility = Visibility.Visible;
                }
                if (ActionStatusText != null)
                {
                    ActionStatusText.Text = $"发现新版本 v{info.LatestVersion}，安装包正在云端构建中，请稍候几分钟再试。";
                }
            }
            else
            {
                _discoveredUpdate = null;
                if (BtnInstallUpdate != null) BtnInstallUpdate.Visibility = Visibility.Collapsed;
                if (UpdateReleaseNotesPanel != null) UpdateReleaseNotesPanel.Visibility = Visibility.Collapsed;
                if (ActionStatusText != null)
                {
                    ActionStatusText.Text = $"当前已是最新版本 v{info.CurrentVersion}。";
                }
            }
        }
        catch (Exception ex)
        {
            if (ActionStatusText != null) ActionStatusText.Text = $"检查更新失败：{ex.Message}";
        }
        finally
        {
            if (BtnCheckUpdate != null) BtnCheckUpdate.IsEnabled = true;
        }
    }

    private async void InstallUpdateBtn_Click(object sender, RoutedEventArgs e)
    {
        var release = _discoveredUpdate ?? AppUpdaterService.CachedLatestRelease;
        if (release is null || !release.HasUpdate) return;

        // If already downloaded & verified in background, apply immediately
        if (!string.IsNullOrEmpty(AppUpdaterService.ReadyToInstallFilePath) &&
            AppUpdaterService.ReadyToInstallRelease?.LatestVersion == release.LatestVersion &&
            File.Exists(AppUpdaterService.ReadyToInstallFilePath))
        {
            try
            {
                if (ActionStatusText != null) ActionStatusText.Text = "正在启动热更新程序并重启 AuraDisc...";
                if (AppUpdaterService.ApplyDownloadedUpdate(release, AppUpdaterService.ReadyToInstallFilePath))
                {
                    Application.Current.Exit();
                }
            }
            catch (Exception ex)
            {
                if (ActionStatusText != null) ActionStatusText.Text = $"启动更新失败：{ex.Message}";
            }
            return;
        }

        _updateDownloadCts?.Cancel();
        _updateDownloadCts = new CancellationTokenSource();

        if (BtnCheckUpdate != null) BtnCheckUpdate.IsEnabled = false;
        if (BtnInstallUpdate != null) BtnInstallUpdate.IsEnabled = false;
        if (BtnCancelUpdate != null) BtnCancelUpdate.Visibility = Visibility.Visible;
        if (UpdateDownloadProgress != null)
        {
            UpdateDownloadProgress.Value = 0;
            UpdateDownloadProgress.Visibility = Visibility.Visible;
        }

        var progress = new Progress<UpdateProgressInfo>(p =>
        {
            if (UpdateDownloadProgress != null) UpdateDownloadProgress.Value = p.Percent;
            if (ActionStatusText != null) ActionStatusText.Text = p.StageText;
        });

        try
        {
            string pkgPath = await AppUpdaterService.DownloadUpdateAsync(release, progress, _updateDownloadCts.Token);
            if (ActionStatusText != null) ActionStatusText.Text = "校验通过！正在应用更新并自动重启 AuraDisc...";
            await Task.Delay(350);
            if (AppUpdaterService.ApplyDownloadedUpdate(release, pkgPath))
            {
                Application.Current.Exit();
            }
        }
        catch (OperationCanceledException)
        {
            if (ActionStatusText != null) ActionStatusText.Text = "已取消下载更新。";
        }
        catch (Exception ex)
        {
            if (ActionStatusText != null) ActionStatusText.Text = $"下载或安装更新失败：{ex.Message}";
        }
        finally
        {
            if (BtnCheckUpdate != null) BtnCheckUpdate.IsEnabled = true;
            if (BtnInstallUpdate != null) BtnInstallUpdate.IsEnabled = true;
            if (BtnCancelUpdate != null) BtnCancelUpdate.Visibility = Visibility.Collapsed;
        }
    }

    private void SubmitFeedbackBtn_Click(object sender, RoutedEventArgs e)
    {
        string content = FeedbackContentBox?.Text.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(content))
        {
            if (FeedbackStatusText != null) FeedbackStatusText.Text = "请先填写具体的问题描述或建议内容。";
            return;
        }
        try
        {
            string typeTag = _feedbackTypeTag;
            string contact = FeedbackContactBox?.Text.Trim() ?? "";
            string fbDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpinoraNative", "feedback");
            Directory.CreateDirectory(fbDir);
            string filePath = Path.Combine(fbDir, $"feedback_{DateTime.Now:yyyyMMdd_HHmmss}.json");
            string payload = JsonSerializer.Serialize(new
            {
                timestamp = DateTime.Now.ToString("O"),
                version = AppUpdaterService.CurrentVersion,
                type = typeTag,
                content,
                contact,
            }, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(filePath, payload);
            if (FeedbackContentBox != null) FeedbackContentBox.Text = "";
            if (FeedbackStatusText != null) FeedbackStatusText.Text = $"感谢你的反馈！已保存记录至本地：{filePath}";
        }
        catch (Exception ex)
        {
            if (FeedbackStatusText != null) FeedbackStatusText.Text = $"保存反馈失败：{ex.Message}";
        }
    }
}
