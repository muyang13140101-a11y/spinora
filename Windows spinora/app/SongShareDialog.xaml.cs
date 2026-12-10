using Microsoft.Graphics.Canvas;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI;

namespace SpinoraNative;

public sealed partial class SongShareDialog : ContentDialog
{
    private static readonly System.Net.Http.HttpClient SharedHttp = new(new System.Net.Http.SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        AutomaticDecompression = System.Net.DecompressionMethods.All,
    })
    {
        Timeout = TimeSpan.FromSeconds(6),
    };

    private static readonly (string Tag, int ExportW, int ExportH, int VideoW, int VideoH, int PrevW, int PrevH)[] SongRatios =
    {
        ("3x4", 2400, 3200, 1080, 1440, 540, 720),
        ("1x1", 3000, 3000, 1440, 1440, 640, 640),
        ("9x16", 2160, 3840, 1080, 1920, 432, 768),
    };

    private readonly string _title;
    private readonly string _artist;
    private readonly string _album;
    private readonly AlbumColorPalette _palette;
    private readonly double _positionSec;
    private readonly double _durationSec;
    private readonly string _kugouUrl;
    private readonly string _qqUrl;
    private readonly string _neteaseUrl;
    private readonly string _spotifyUrl;
    private readonly string _appleUrl;
    private readonly string _ytmUrl;
    private readonly string _biliUrl;
    private readonly DispatcherTimer _liveTimer;

    private byte[]? _coverBytes;
    private uint _coverW;
    private uint _coverH;
    private Color[] _curatedSwatches;
    private CanvasBitmap? _cachedCoverBmp;
    private MotionCoverStreamSession? _motionSession;
    private WriteableBitmap? _previewBitmap;
    private int _previewBmpW;
    private int _previewBmpH;
    private bool _isRenderingPreview;
    private bool _isExporting;
    private double _animTimeSec;

    private bool _isGiftCapsuleMode;
    private int _cardStyleIdx = 0; // 0 = 日版黑胶 OBI 名片
    private int _ratioIdx = 0;     // 0 = 3:4, 1 = 1:1, 2 = 9:16
    private int _fxIdx = 1;
    private readonly OpticalFxParams _fxParams = new();
    private int _surfaceOverrideIdx = -1; // -1 = 自动跟随版式, 0..11 = 12种物理材质
    private int _qrPlatformIdx = 1; // 1 = Spotify, 2 = Apple, 3 = 网易云, 4 = QQ, 0 = 隐藏
    private bool _preferMotionStream = true;
    private int _mp4DurSec = 10;   // Selectable 6 / 10 / 15s!
    private string _sealedGiftId = "";
    private string _sealedShareCipher = "";

    private Button? _btnTabSongCard;
    private Button? _btnTabGiftCapsule;
    private StackPanel? _modeSongCardPanel;
    private StackPanel? _modeGiftCapsulePanel;
    private Grid? _cardStyleGrid;
    private Button? _btnRatio3x4;
    private Button? _btnRatio1x1;
    private Button? _btnRatio9x16;
    private Button? _btnDur6s;
    private Button? _btnDur10s;
    private Button? _btnDur15s;
    private Button? _btnCycleCoverSrc;
    private Button? _btnCycleFx;
    private Button? _btnCycleSurface;
    private Button? _btnToggleAvoidCover;
    private Button? _btnCycleQr;
    private Grid? _songRootGrid;
    private Grid? _songFxOverlayHost;
    private LiquidGlassControl? _songFxMenuCard;
    private StackPanel? _songFxMenuItemsPanel;
    private LiquidGlassControl? _songFxSubPageCard;
    private StackPanel? _songFxSubPagePanel;

    public SongShareDialog(
        string title,
        string artist,
        string album,
        byte[]? artworkBytes = null,
        AlbumColorPalette? palette = null,
        string? motionStreamUrl = null,
        bool motionIsHls = false,
        double positionSec = 84.0,
        double durationSec = 226.0)
    {
        _title = string.IsNullOrWhiteSpace(title) ? "AuraDisc" : title;
        _artist = string.IsNullOrWhiteSpace(artist) ? "未知歌手" : artist;
        _album = album ?? "";
        _coverBytes = artworkBytes;
        _palette = palette ?? ColorExtractor.DefaultPalette;
        _curatedSwatches = ShareCardStudioEngine.ExtractCuratedSwatches(artworkBytes, _palette);
        _positionSec = positionSec > 0 ? positionSec : 84.0;
        _durationSec = durationSec > 5 ? durationSec : 226.0;

        string q = Uri.EscapeDataString($"{_title} {_artist}".Trim());
        _kugouUrl = $"https://www.kugou.com/yy/html/search.html#searchType=song&searchKeyWord={q}";
        _qqUrl = $"https://y.qq.com/n/ryqq/search?w={q}";
        _neteaseUrl = $"https://music.163.com/#/search/m/?s={q}";
        _spotifyUrl = $"https://open.spotify.com/search/{q}";
        _appleUrl = $"https://music.apple.com/search?term={q}";
        _ytmUrl = $"https://music.youtube.com/search?q={q}";
        _biliUrl = $"https://search.bilibili.com/all?keyword={q}";

        InitializeComponent();

        if (Content is FrameworkElement root)
        {
            BindControls(root);
        }

        if (ShareTitleText != null) ShareTitleText.Text = _title;
        if (ShareArtistText != null) ShareArtistText.Text = string.IsNullOrEmpty(_album) ? _artist : $"{_artist} · 《{_album}》";

        Loaded += (_, _) =>
        {
            if (Content is LiquidGlassControl shell && XamlRoot != null)
            {
                var sz = XamlRoot.Size;
                if (sz.Width > 400 && sz.Height > 300)
                {
                    shell.Width = Math.Clamp(sz.Width * 0.88, 1040, 1420);
                    shell.Height = Math.Clamp(sz.Height * 0.86, 640, 880);
                }
            }
        };

        RefreshUiStates();
        UpdateShareText();
        _ = InitAssetsAndMotionStreamAsync(motionStreamUrl, motionIsHls);

        _liveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _liveTimer.Tick += (_, _) =>
        {
            _animTimeSec += 0.033;
            RenderLivePreviewNow();
        };
        _liveTimer.Start();

        Unloaded += (_, _) =>
        {
            _liveTimer.Stop();
            _motionSession?.Dispose();
            _motionSession = null;
            _cachedCoverBmp?.Dispose();
            _cachedCoverBmp = null;
        };
    }

    private void BindControls(FrameworkElement root)
    {
        if (root.FindName("BtnCloseModal") is Button bClose) bClose.Click += (_, _) => Hide();

        _btnTabSongCard = root.FindName("BtnTabSongCard") as Button;
        _btnTabGiftCapsule = root.FindName("BtnTabGiftCapsule") as Button;
        _modeSongCardPanel = root.FindName("ModeSongCardPanel") as StackPanel;
        _modeGiftCapsulePanel = root.FindName("ModeGiftCapsulePanel") as StackPanel;
        _cardStyleGrid = root.FindName("CardStyleGrid") as Grid;

        _btnRatio3x4 = root.FindName("BtnRatio3x4") as Button;
        _btnRatio1x1 = root.FindName("BtnRatio1x1") as Button;
        _btnRatio9x16 = root.FindName("BtnRatio9x16") as Button;
        _btnDur6s = root.FindName("BtnSongDur6s") as Button;
        _btnDur10s = root.FindName("BtnSongDur10s") as Button;
        _btnDur15s = root.FindName("BtnSongDur15s") as Button;
        _btnCycleCoverSrc = root.FindName("BtnSongCycleCoverSrc") as Button;
        _btnCycleFx = root.FindName("BtnSongCycleFx") as Button;
        _btnCycleSurface = root.FindName("BtnSongCycleSurface") as Button;
        _btnToggleAvoidCover = root.FindName("BtnSongToggleAvoidCover") as Button;
        _btnCycleQr = root.FindName("BtnSongCycleQr") as Button;
        _songRootGrid = root.FindName("SongShareRoot") as Grid;
        _songFxOverlayHost = root.FindName("SongFxOverlayHost") as Grid;
        _songFxMenuCard = root.FindName("SongFxMenuCard") as LiquidGlassControl;
        _songFxMenuItemsPanel = root.FindName("SongFxMenuItemsPanel") as StackPanel;
        _songFxSubPageCard = root.FindName("SongFxSubPageCard") as LiquidGlassControl;
        _songFxSubPagePanel = root.FindName("SongFxSubPagePanel") as StackPanel;

        if (_songFxOverlayHost != null)
        {
            _songFxOverlayHost.PointerPressed += (_, e) =>
            {
                bool insideMain = false;
                if (_songFxMenuCard != null)
                {
                    var pt = e.GetCurrentPoint(_songFxMenuCard).Position;
                    insideMain = pt.X >= 0 && pt.Y >= 0 && pt.X <= _songFxMenuCard.ActualWidth && pt.Y <= _songFxMenuCard.ActualHeight;
                }
                bool insideSub = false;
                if (_songFxSubPageCard is { Visibility: Visibility.Visible })
                {
                    var pt2 = e.GetCurrentPoint(_songFxSubPageCard).Position;
                    insideSub = pt2.X >= 0 && pt2.Y >= 0 && pt2.X <= _songFxSubPageCard.ActualWidth && pt2.Y <= _songFxSubPageCard.ActualHeight;
                }
                if (!insideMain && !insideSub)
                {
                    CloseSongFxMenu();
                    e.Handled = true;
                }
            };
        }

        if (_btnTabSongCard != null) _btnTabSongCard.Click += (_, _) => SwitchStudioMode(false);
        if (_btnTabGiftCapsule != null)
        {
#if PUBLIC_RELEASE
            _btnTabGiftCapsule.Click += (_, _) =>
            {
                if (CoverStatusText != null)
                    CoverStatusText.Text = "敬请期待";
                else if (GiftSealStatusText != null)
                    GiftSealStatusText.Text = "敬请期待";
            };
#else
            _btnTabGiftCapsule.Click += (_, _) => SwitchStudioMode(true);
#endif
        }

        if (_btnRatio3x4 != null) _btnRatio3x4.Click += (_, _) => { _ratioIdx = 0; RefreshUiStates(); };
        if (_btnRatio1x1 != null) _btnRatio1x1.Click += (_, _) => { _ratioIdx = 1; RefreshUiStates(); };
        if (_btnRatio9x16 != null) _btnRatio9x16.Click += (_, _) => { _ratioIdx = 2; RefreshUiStates(); };

        if (_btnDur6s != null) _btnDur6s.Click += (_, _) => { _mp4DurSec = 6; RefreshUiStates(); };
        if (_btnDur10s != null) _btnDur10s.Click += (_, _) => { _mp4DurSec = 10; RefreshUiStates(); };
        if (_btnDur15s != null) _btnDur15s.Click += (_, _) => { _mp4DurSec = 15; RefreshUiStates(); };

        if (_cardStyleGrid != null)
        {
            foreach (var child in _cardStyleGrid.Children)
            {
                Button? sb = child as Button ?? (child as LiquidGlassControl)?.Children.OfType<Button>().FirstOrDefault();
                if (sb != null && int.TryParse(sb.Tag?.ToString(), out int sIdx))
                {
                    sb.Click += (_, _) =>
                    {
                        _cardStyleIdx = sIdx;
                        RefreshUiStates();
                    };
                }
            }
        }

        if (_btnCycleCoverSrc != null)
        {
            _btnCycleCoverSrc.Click += (_, _) =>
            {
                _preferMotionStream = !_preferMotionStream;
                RefreshUiStates();
            };
        }
        if (_btnCycleFx != null)
        {
            _btnCycleFx.Click += (_, _) => OpenSongFxCascadedMenu();
        }
        if (_btnToggleAvoidCover != null)
        {
            _btnToggleAvoidCover.Click += (_, _) =>
            {
                _fxParams.AvoidCover = !_fxParams.AvoidCover;
                RefreshUiStates();
            };
        }
        if (_btnCycleSurface != null)
        {
            _btnCycleSurface.Click += (_, _) =>
            {
                _surfaceOverrideIdx = _surfaceOverrideIdx >= 11 ? -1 : _surfaceOverrideIdx + 1;
                RefreshUiStates();
            };
        }
        if (_btnToggleAvoidCover != null)
        {
            SetPillActive(_btnToggleAvoidCover, _fxParams.AvoidCover);
        }
        if (_btnCycleQr != null)
        {
            _btnCycleQr.Click += (_, _) =>
            {
                _qrPlatformIdx = (_qrPlatformIdx + 1) % 5;
                RefreshUiStates();
            };
        }

        if (root.FindName(nameof(BtnSaveLosslessCover)) is Button bSaveRaw)
            bSaveRaw.Click += async (_, _) => await SaveLosslessCoverAsync();
        if (root.FindName(nameof(BtnCopyLosslessCover)) is Button bCopyRaw)
            bCopyRaw.Click += async (_, _) => await CopyLosslessCoverAsync();
        if (root.FindName("BtnCopyCardPng") is Button bCopyCard)
            bCopyCard.Click += async (_, _) => await CopyCardPngToClipboardAsync();
        if (root.FindName("BtnExportSongPoster") is Button bExpPng)
            bExpPng.Click += async (_, _) => await ExportSongPosterPngAsync();
        if (root.FindName("BtnExportSongMp4") is Button bExpMp4)
            bExpMp4.Click += async (_, _) => await ExportSongLiveMp4Async();
        if (root.FindName("BtnExportSongLivePhoto") is Button bExpLp)
            bExpLp.Click += async (_, _) => await ExportSongLivePhotoAsync();

        if (GiftNoteBox != null) GiftNoteBox.TextChanged += (_, _) => RenderLivePreviewNow();
        if (GiftSenderBox != null) GiftSenderBox.TextChanged += (_, _) => RenderLivePreviewNow();

        if (root.FindName("BtnSealGiftNow") is Button bSeal)
        {
            bSeal.Click += async (_, _) => await SealMusicalGiftCapsuleAsync();
        }
        if (root.FindName("BtnCopyGiftCipher") is Button bCopyCipher)
        {
            bCopyCipher.Click += (_, _) =>
            {
                if (string.IsNullOrEmpty(_sealedShareCipher)) return;
                var pkg = new DataPackage();
                pkg.SetText(_sealedShareCipher);
                Clipboard.SetContent(pkg);
                if (GiftSealStatusText != null) GiftSealStatusText.Text = "已复制礼盒口令与邀请文案！";
            };
        }
    }

    private void SwitchStudioMode(bool giftMode)
    {
        _isGiftCapsuleMode = giftMode;
        if (_modeSongCardPanel != null) _modeSongCardPanel.Visibility = giftMode ? Visibility.Collapsed : Visibility.Visible;
        if (_modeGiftCapsulePanel != null) _modeGiftCapsulePanel.Visibility = giftMode ? Visibility.Visible : Visibility.Collapsed;
        RefreshUiStates();
    }

    private static void WireLaunch(FrameworkElement root, string name, string url)
    {
        if (root.FindName(name) is Button b)
        {
            b.Click += async (_, _) => await Launcher.LaunchUriAsync(new Uri(url));
        }
    }

    private void RefreshUiStates()
    {
        SetPillActive(_btnTabSongCard, !_isGiftCapsuleMode);
        SetPillActive(_btnTabGiftCapsule, _isGiftCapsuleMode);

        SetPillActive(_btnRatio3x4, _ratioIdx == 0);
        SetPillActive(_btnRatio1x1, _ratioIdx == 1);
        SetPillActive(_btnRatio9x16, _ratioIdx == 2);

        SetPillActive(_btnDur6s, _mp4DurSec == 6);
        SetPillActive(_btnDur10s, _mp4DurSec == 10);
        SetPillActive(_btnDur15s, _mp4DurSec == 15);
        if (TxtExportSongMp4 != null) TxtExportSongMp4.Text = "导出 MP4";

        if (_cardStyleGrid != null)
        {
            foreach (var child in _cardStyleGrid.Children)
            {
                Button? b = child as Button ?? (child as LiquidGlassControl)?.Children.OfType<Button>().FirstOrDefault();
                if (b != null && int.TryParse(b.Tag?.ToString(), out int idx))
                {
                    bool act = idx == _cardStyleIdx;
                    b.Background = new SolidColorBrush(act ? Color.FromArgb(62, 255, 255, 255) : Colors.Transparent);
                    b.Foreground = new SolidColorBrush(act ? Colors.White : Color.FromArgb(208, 255, 255, 255));
                    b.FontWeight = act ? FontWeights.SemiBold : FontWeights.Normal;
                }
            }
        }

        if (_btnCycleCoverSrc != null)
        {
            _btnCycleCoverSrc.Content = _preferMotionStream ? "动态封面" : "静态原画";
            _btnCycleCoverSrc.Background = new SolidColorBrush(_preferMotionStream ? Color.FromArgb(48, 255, 255, 255) : Colors.Transparent);
        }
        if (_btnCycleFx != null)
        {
            string fxName = ShareCardStudioEngine.OpticalFxSpecs[Math.Clamp(_fxIdx, 0, ShareCardStudioEngine.OpticalFxSpecs.Length - 1)].Label;
            _btnCycleFx.Content = $"{fxName} ▾";
        }
        if (_btnCycleSurface != null)
        {
            _btnCycleSurface.Content = (_surfaceOverrideIdx >= 0 && _surfaceOverrideIdx < ShareCardStudioEngine.SurfaceSpecs.Length)
                ? ShareCardStudioEngine.SurfaceSpecs[_surfaceOverrideIdx].Label
                : "材质: 自动";
            _btnCycleSurface.Background = new SolidColorBrush(_surfaceOverrideIdx >= 0 ? Color.FromArgb(48, 255, 255, 255) : Colors.Transparent);
        }
        if (_btnToggleAvoidCover != null)
        {
            SetPillActive(_btnToggleAvoidCover, _fxParams.AvoidCover);
        }
        if (_btnCycleQr != null)
        {
            _btnCycleQr.Content = _qrPlatformIdx switch
            {
                1 => "Spotify",
                2 => "Apple",
                3 => "网易云",
                4 => "QQ音乐",
                _ => "扫码关闭",
            };
            _btnCycleQr.Background = new SolidColorBrush(_qrPlatformIdx > 0 ? Color.FromArgb(48, 255, 255, 255) : Colors.Transparent);
        }

        var rSpec = SongRatios[Math.Clamp(_ratioIdx, 0, SongRatios.Length - 1)];
        if (SongPreviewHost != null)
        {
            SongPreviewHost.Width = rSpec.PrevW;
            SongPreviewHost.Height = rSpec.PrevH;
        }

        UpdateAssetBadge();
        RenderLivePreviewNow();
    }

    private void OpenSongFxCascadedMenu()
    {
        if (_btnCycleFx == null || _songFxOverlayHost == null || _songFxMenuCard == null || _songFxMenuItemsPanel == null)
            return;
        if (_songFxOverlayHost.Visibility == Visibility.Visible)
        {
            CloseSongFxMenu();
            return;
        }

        _songFxMenuItemsPanel.Children.Clear();
        for (int i = 0; i < ShareCardStudioEngine.OpticalFxSpecs.Length; i++)
        {
            int idx = i;
            var spec = ShareCardStudioEngine.OpticalFxSpecs[i];
            bool sel = idx == _fxIdx;
            var stack = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(new TextBlock
            {
                Text = spec.Label,
                FontSize = 12,
                FontWeight = sel ? FontWeights.Bold : FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Colors.White),
                TextAlignment = TextAlignment.Center,
            });
            stack.Children.Add(new TextBlock
            {
                Text = spec.Sub,
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.FromArgb(195, 255, 255, 255)),
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            var btn = new Button
            {
                Content = stack,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Padding = new Thickness(12, 6, 12, 6),
                CornerRadius = new CornerRadius(14),
                BorderThickness = new Thickness(0),
                Background = new SolidColorBrush(sel ? Color.FromArgb(72, 255, 255, 255) : Colors.Transparent),
            };
            btn.Click += (_, _) =>
            {
                _fxIdx = idx;
                RefreshUiStates();
                for (int k = 0; k < _songFxMenuItemsPanel.Children.Count; k++)
                {
                    if (_songFxMenuItemsPanel.Children[k] is Button b)
                        b.Background = new SolidColorBrush(k == idx ? Color.FromArgb(72, 255, 255, 255) : Colors.Transparent);
                }
                RefreshSongFxSubPageCascade();
            };
            _songFxMenuItemsPanel.Children.Add(btn);
        }

        UIElement coordRoot = (UIElement?)_songRootGrid ?? _songFxOverlayHost;
        double hostW = Math.Max(320.0, _songRootGrid?.ActualWidth ?? 960.0);
        double hostH = Math.Max(300.0, _songRootGrid?.ActualHeight ?? 540.0);
        var pt = _btnCycleFx.TransformToVisual(coordRoot).TransformPoint(new Windows.Foundation.Point(0, 0));
        double menuW = 264.0;
        double estH = 310.0;
        double left = Math.Clamp(pt.X, 6.0, Math.Max(6.0, hostW - menuW - 6.0));
        double top = (hostH - (pt.Y + _btnCycleFx.ActualHeight + 6.0) >= estH)
            ? (pt.Y + _btnCycleFx.ActualHeight + 6.0)
            : Math.Max(6.0, pt.Y - estH - 6.0);

        _songFxMenuCard.Width = menuW;
        _songFxMenuCard.Margin = new Thickness(left, top, 0, 0);
        _songFxOverlayHost.Visibility = Visibility.Visible;
        _songFxMenuCard.NotifyContentChanged();
        AtriumMotion.AnimatePopOpen(_songFxMenuCard, 0.5f, 0.0f);
        RefreshSongFxSubPageCascade();
    }

    private void RefreshSongFxSubPageCascade()
    {
        if (_songFxSubPageCard == null || _songFxSubPagePanel == null || _songFxMenuCard == null) return;
        if (!ShareCardStudioEngine.HasFxSubPage(_fxIdx))
        {
            _songFxSubPageCard.Visibility = Visibility.Collapsed;
            return;
        }
        ShareCardStudioEngine.PopulateFxSubPagePanel(_songFxSubPagePanel, _fxIdx, _fxParams, RefreshUiStates);
        double hostW = Math.Max(320.0, _songRootGrid?.ActualWidth ?? 960.0);
        double hostH = Math.Max(300.0, _songRootGrid?.ActualHeight ?? 540.0);
        var m = _songFxMenuCard.Margin;
        double subW = 272.0;
        double rightX = m.Left + _songFxMenuCard.Width + 10.0;
        double subLeft = (rightX + subW <= hostW - 6.0) ? rightX : Math.Max(6.0, m.Left - subW - 10.0);
        double subTop = Math.Clamp(m.Top, 6.0, Math.Max(6.0, hostH - 320.0));
        _songFxSubPageCard.Margin = new Thickness(subLeft, subTop, 0, 0);
        _songFxSubPageCard.Visibility = Visibility.Visible;
        _songFxSubPageCard.NotifyContentChanged();
        AtriumMotion.AnimatePopOpen(_songFxSubPageCard, 0.0f, 0.2f);
    }

    private void CloseSongFxMenu()
    {
        if (_songFxSubPageCard != null) _songFxSubPageCard.Visibility = Visibility.Collapsed;
        if (_songFxOverlayHost != null) _songFxOverlayHost.Visibility = Visibility.Collapsed;
    }

    private static void SetPillActive(Button? b, bool active)
    {
        if (b == null) return;
        b.Background = new SolidColorBrush(active ? Color.FromArgb(72, 255, 255, 255) : Colors.Transparent);
        b.Foreground = new SolidColorBrush(active ? Colors.White : Color.FromArgb(200, 255, 255, 255));
        b.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
    }

    private void UpdateAssetBadge()
    {
        // Top-left resolution badge removed per UI cleanup.
    }

    private (string? Url, string Label) ResolveQrTarget()
    {
        if (_qrPlatformIdx <= 0) return (null, "");
        return _qrPlatformIdx switch
        {
            1 => (_spotifyUrl, "SPOTIFY"),
            2 => (_appleUrl, "APPLE MUSIC"),
            3 => (_neteaseUrl, "NETEASE MUSIC"),
            _ => (_qqUrl, "QQ MUSIC"),
        };
    }

    private SongCardRenderOptions BuildSongRenderOptions()
    {
        var (qrUrl, qrLabel) = ResolveQrTarget();
        string note = _isGiftCapsuleMode
            ? (string.IsNullOrWhiteSpace(GiftNoteBox?.Text) ? "借这首歌的旋律，把此刻的心情寄给你。" : GiftNoteBox!.Text.Trim())
            : "";

        ShareSurfaceFinish finish = _surfaceOverrideIdx >= 0
            ? (ShareSurfaceFinish)Math.Clamp(_surfaceOverrideIdx, 0, ShareCardStudioEngine.SurfaceSpecs.Length - 1)
            : (_isGiftCapsuleMode
                ? ShareSurfaceFinish.LinenBookcloth
                : (_cardStyleIdx switch
                {
                    0 => ShareSurfaceFinish.LinenBookcloth,
                    1 => ShareSurfaceFinish.PureOptical,
                    _ => ShareSurfaceFinish.CottonRag300g,
                }));

        return new SongCardRenderOptions
        {
            Title = _title,
            Artist = _artist,
            Album = _album,
            ListenerNote = note,
            StyleIndex = _cardStyleIdx,
            FxIndex = _isGiftCapsuleMode ? 4 : _fxIdx,
            FxParams = _fxParams.Clone(),
            CoverMode = _preferMotionStream ? ShareCoverSourceMode.MotionStreamPreferred : ShareCoverSourceMode.StaticLosslessOnly,
            SurfaceFinish = finish,
            QrUrl = qrUrl,
            QrPlatformLabel = _isGiftCapsuleMode && !string.IsNullOrEmpty(_sealedGiftId) ? $"GIFT #{_sealedGiftId}" : qrLabel,
            PositionSec = _positionSec,
            DurationSec = _durationSec,
            IsGiftCapsule = _isGiftCapsuleMode,
            GiftId = _sealedGiftId,
            GiftSender = GiftSenderBox?.Text?.Trim() ?? "",
            Palette = _palette,
            CuratedSwatches = _curatedSwatches,
        };
    }

    private void RenderLivePreviewNow()
    {
        if (_isRenderingPreview || _isExporting || ShareCoverPreviewImage == null) return;
        _isRenderingPreview = true;
        try
        {
            var rSpec = SongRatios[Math.Clamp(_ratioIdx, 0, SongRatios.Length - 1)];
            int pw = rSpec.PrevW, ph = rSpec.PrevH;
            if (_previewBitmap == null || _previewBmpW != pw || _previewBmpH != ph)
            {
                _previewBitmap = new WriteableBitmap(pw, ph);
                _previewBmpW = pw;
                _previewBmpH = ph;
                ShareCoverPreviewImage.Source = _previewBitmap;
            }

            var device = CanvasDevice.GetSharedDevice();
            var opt = BuildSongRenderOptions();
            using var target = new CanvasRenderTarget(device, pw, ph, 96f);
            using (var ds = target.CreateDrawingSession())
            {
                ShareCardStudioEngine.RenderSongCard(
                    device, ds, pw, ph, _animTimeSec, _mp4DurSec,
                    _cachedCoverBmp, _motionSession?.GetLiveCanvasImage(),
                    opt, isPreview: true);
            }

            byte[] bgra = target.GetPixelBytes();
            using var stream = _previewBitmap.PixelBuffer.AsStream();
            stream.Seek(0, SeekOrigin.Begin);
            stream.Write(bgra, 0, bgra.Length);
            _previewBitmap.Invalidate();
        }
        catch { }
        finally
        {
            _isRenderingPreview = false;
        }
    }

    private async Task InitAssetsAndMotionStreamAsync(string? motionUrl, bool motionIsHls)
    {
        if (_coverBytes != null && _coverBytes.Length > 64)
        {
            await ApplyCoverBytesAsync(_coverBytes);
        }

        if (DispatcherQueue != null)
        {
            _motionSession = new MotionCoverStreamSession(DispatcherQueue, _title, _artist, _album, motionUrl, motionIsHls);
            _motionSession.FrameUpdated += UpdateAssetBadge;
        }

        // Automatically upgrade to 3000x3000 master if current cover is < 2000px
        if (_coverW < 2000)
        {
            await FetchLosslessCoverAsync(manual: false);
        }
    }

    private async Task ApplyCoverBytesAsync(byte[] bytes)
    {
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(stream);
            _coverW = decoder.PixelWidth;
            _coverH = decoder.PixelHeight;
            _coverBytes = bytes;
            _curatedSwatches = ShareCardStudioEngine.ExtractCuratedSwatches(bytes, _palette);

            stream.Seek(0);
            var device = CanvasDevice.GetSharedDevice();
            var newBmp = await CanvasBitmap.LoadAsync(device, stream);
            _cachedCoverBmp?.Dispose();
            _cachedCoverBmp = newBmp;

            UpdateAssetBadge();
            RenderLivePreviewNow();
        }
        catch { }
    }

    private async Task FetchLosslessCoverAsync(bool manual)
    {
        if (manual && CoverStatusText != null) CoverStatusText.Text = "正在匹配 3000×3000 印刷级无损原图...";
        try
        {
            string query = Uri.EscapeDataString($"{_title} {_artist}".Trim());
            string json = await SharedHttp.GetStringAsync($"https://itunes.apple.com/search?term={query}&entity=song&limit=1");
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0)
            {
                if (manual && CoverStatusText != null) CoverStatusText.Text = "当前封面已是最佳匹配版本";
                return;
            }

            string artUrl = results[0].TryGetProperty("artworkUrl100", out var au) ? au.GetString() ?? "" : "";
            if (string.IsNullOrEmpty(artUrl)) return;

            string[] candidates =
            {
                artUrl.Replace("100x100bb", "3000x3000bb"),
                artUrl.Replace("100x100bb", "1400x1400bb"),
            };

            foreach (string url in candidates)
            {
                try
                {
                    byte[] bytes = await SharedHttp.GetByteArrayAsync(url);
                    if (bytes.Length > 8192)
                    {
                        await ApplyCoverBytesAsync(bytes);
                        if (manual && CoverStatusText != null) CoverStatusText.Text = $"已升级为 {_coverW}×{_coverH} 超清原图";
                        return;
                    }
                }
                catch { }
            }
        }
        catch
        {
            if (manual && CoverStatusText != null) CoverStatusText.Text = "网络繁忙，继续使用当前高清封面";
        }
    }

    private void UpdateShareText()
    {
        // Social copy box removed per UI cleanup.
    }

    private async Task SealMusicalGiftCapsuleAsync()
    {
        string note = string.IsNullOrWhiteSpace(GiftNoteBox?.Text)
            ? "借这首歌的旋律，把此刻的心情寄给你。"
            : GiftNoteBox!.Text.Trim();
        string senderName = string.IsNullOrWhiteSpace(GiftSenderBox?.Text) ? "AuraDisc 听友" : GiftSenderBox!.Text.Trim();
        string email = GiftEmailBox?.Text?.Trim() ?? "";

        string payload = JsonSerializer.Serialize(new
        {
            title = _title,
            artist = _artist,
            note,
            sender_name = senderName,
            sender_email = email,
        });

        if (GiftSealStatusText != null) GiftSealStatusText.Text = "正在加盖朱砂火漆并生成云端礼盒编号...";
        string res = await Task.Run(() => NativeCore.ConsumeUtf8(NativeCore.spinora_l6_gift_seal_json(payload)));

        string giftId = "";
        try
        {
            using var doc = JsonDocument.Parse(res);
            if (doc.RootElement.TryGetProperty("id", out var idP)) giftId = idP.ToString();
            else if (doc.RootElement.TryGetProperty("gift", out var g) && g.TryGetProperty("id", out var gid)) giftId = gid.ToString();
        }
        catch { }

        if (string.IsNullOrWhiteSpace(giftId))
        {
            giftId = $"SPN-{Math.Abs(HashCode.Combine(_title, _artist, DateTime.Now.Ticks)) % 90000 + 10000}";
        }

        _sealedGiftId = giftId;
        _sealedShareCipher = $"我在 AuraDisc 为你封存了一首《{_title}》（{_artist}）\n寄语：「{note}」\n礼盒编号：#{giftId}（打开 AuraDisc 顶栏「礼物盒」输入编号即可拆封）";

        if (TxtSealedGiftBadge != null) TxtSealedGiftBadge.Text = $"已加盖火漆封存 · 礼盒编号 #{giftId}";
        if (BtnCopyGiftCipher != null) BtnCopyGiftCipher.Visibility = Visibility.Visible;
        if (GiftSealStatusText != null) GiftSealStatusText.Text = "左侧邀请函已印上专属礼盒编号，可直接导出 4K PNG 或 MP4！";
        RenderLivePreviewNow();
    }

    private async Task CopyCardPngToClipboardAsync()
    {
        if (CoverStatusText != null) CoverStatusText.Text = "正在渲染超清名片并复制到剪贴板...";
        try
        {
            var rSpec = SongRatios[_ratioIdx];
            var device = CanvasDevice.GetSharedDevice();
            var opt = BuildSongRenderOptions();
            using var target = new CanvasRenderTarget(device, rSpec.VideoW, rSpec.VideoH, 96f);
            using (var ds = target.CreateDrawingSession())
            {
                ShareCardStudioEngine.RenderSongCard(
                    device, ds, rSpec.VideoW, rSpec.VideoH, _animTimeSec, _mp4DurSec,
                    _cachedCoverBmp, _motionSession?.GetLiveCanvasImage(), opt, isPreview: false);
            }
            var ras = new InMemoryRandomAccessStream();
            await target.SaveAsync(ras, CanvasBitmapFileFormat.Png);
            ras.Seek(0);
            var pkg = new DataPackage();
            pkg.SetBitmap(RandomAccessStreamReference.CreateFromStream(ras));
            Clipboard.SetContent(pkg);
            if (CoverStatusText != null) CoverStatusText.Text = $"已复制高清名片 ({rSpec.VideoW}×{rSpec.VideoH}) 到剪贴板";
        }
        catch (Exception ex)
        {
            if (CoverStatusText != null) CoverStatusText.Text = $"复制失败：{ex.Message}";
        }
    }

    private async Task ExportSongPosterPngAsync()
    {
        if (_isExporting) return;
        _isExporting = true;
        try
        {
            var rSpec = SongRatios[_ratioIdx];
            string safeTitle = SanitizeFileName(_title);
            string tag = _isGiftCapsuleMode ? "GiftInvite4K" : $"SongCard4K_{rSpec.Tag}";
            string suggested = $"AuraDisc_{tag}_{safeTitle}_{DateTime.Now:yyyyMMdd_HHmmss}.png";

            string? outPath = await ShareCardStudioEngine.PickSaveFilePathAsync(
                suggested, "PNG 无损图片", ".png", Windows.Storage.Pickers.PickerLocationId.PicturesLibrary);
            if (string.IsNullOrWhiteSpace(outPath))
            {
                if (CoverStatusText != null) CoverStatusText.Text = "已取消导出。";
                return;
            }

            if (CoverStatusText != null) CoverStatusText.Text = "正在渲染 4K 印刷级单曲名片 (PNG)...";
            _motionSession?.SetExportPaused(true);
            var device = CanvasDevice.GetSharedDevice();
            var opt = BuildSongRenderOptions();
            using var target = new CanvasRenderTarget(device, rSpec.ExportW, rSpec.ExportH, 96f);
            using (var ds = target.CreateDrawingSession())
            {
                using var stillBmp = _motionSession?.CreateExportLoopFrameBitmap(device, _animTimeSec, _mp4DurSec);
                ShareCardStudioEngine.RenderSongCard(
                    device, ds, rSpec.ExportW, rSpec.ExportH, _animTimeSec, _mp4DurSec,
                    _cachedCoverBmp, (ICanvasImage?)stillBmp, opt, isPreview: false);
            }
            using var fs = File.Open(outPath, FileMode.Create, FileAccess.ReadWrite);
            await target.SaveAsync(fs.AsRandomAccessStream(), CanvasBitmapFileFormat.Png);
            if (CoverStatusText != null) CoverStatusText.Text = $"已导出 4K 名片：{outPath}";
        }
        catch (Exception ex)
        {
            if (CoverStatusText != null) CoverStatusText.Text = $"导出失败：{ex.Message}";
        }
        finally
        {
            _motionSession?.SetExportPaused(false);
            _isExporting = false;
        }
    }

    private async Task ExportSongLiveMp4Async()
    {
        if (_isExporting) return;
        _isExporting = true;
        try
        {
            var rSpec = SongRatios[_ratioIdx];
            int outW = rSpec.VideoW, outH = rSpec.VideoH;
            int dur = _mp4DurSec;
            var opt = BuildSongRenderOptions();
            string safeTitle = SanitizeFileName(_title);
            string prefix = _isGiftCapsuleMode ? $"AuraDisc_GiftLive_{safeTitle}" : $"AuraDisc_SongLive_{safeTitle}";
            string suggested = $"{prefix}_{dur}s_60fps_{DateTime.Now:yyyyMMdd_HHmmss}.mp4";

            string? chosenPath = await ShareCardStudioEngine.PickSaveFilePathAsync(
                suggested, "MP4 高清视频", ".mp4", Windows.Storage.Pickers.PickerLocationId.VideosLibrary);
            if (string.IsNullOrWhiteSpace(chosenPath))
            {
                if (CoverStatusText != null) CoverStatusText.Text = "已取消导出。";
                return;
            }

            MotionCoverStreamSession? activeMotion = _preferMotionStream ? _motionSession : null;
            string outPath = await ShareCardStudioEngine.ExportPhaseLockedMp4Async(
                outW, outH, dur, prefix,
                _cachedCoverBmp, activeMotion,
                (dev, ds, t, loopDur, frameImg) =>
                {
                    ICanvasImage? liveImg = _preferMotionStream ? frameImg : null;
                    ShareCardStudioEngine.RenderSongCard(dev, ds, outW, outH, t, loopDur, _cachedCoverBmp, liveImg, opt, isPreview: false);
                },
                msg => DispatcherQueue?.TryEnqueue(() =>
                {
                    if (CoverStatusText != null) CoverStatusText.Text = msg;
                }),
                explicitOutPath: chosenPath);

            if (CoverStatusText != null) CoverStatusText.Text = $"已导出 {dur}s · 60fps 实况推歌 MP4：{outPath}";
        }
        catch (Exception ex)
        {
            if (CoverStatusText != null) CoverStatusText.Text = $"MP4 导出失败：{ex.Message}";
        }
        finally
        {
            _motionSession?.SetExportPaused(false);
            _isExporting = false;
        }
    }

    private async Task ExportSongLivePhotoAsync()
    {
        if (_isExporting) return;
        _isExporting = true;
        try
        {
            var rSpec = SongRatios[_ratioIdx];
            int outW = rSpec.VideoW, outH = rSpec.VideoH;
            int dur = _mp4DurSec;
            var opt = BuildSongRenderOptions();
            string safeTitle = SanitizeFileName(_title);
            string suggested = $"AuraDisc_SongLivePhoto_{safeTitle}_{DateTime.Now:yyyyMMdd_HHmmss}.jpg";

            string? chosenJpgPath = await ShareCardStudioEngine.PickSaveFilePathAsync(
                suggested, "实况照片 (JPG + MOV)", ".jpg", Windows.Storage.Pickers.PickerLocationId.PicturesLibrary);
            if (string.IsNullOrWhiteSpace(chosenJpgPath))
            {
                if (CoverStatusText != null) CoverStatusText.Text = "已取消导出。";
                return;
            }

            MotionCoverStreamSession? activeMotion = _preferMotionStream ? _motionSession : null;
            var (jpgPath, movPath) = await ShareCardStudioEngine.ExportLivePhotoPairAsync(
                outW, outH, outW, outH, _animTimeSec, dur, $"AuraDisc_SongLP_{safeTitle}", chosenJpgPath,
                _cachedCoverBmp, activeMotion,
                (dev, ds, t, loopDur, frameImg) =>
                {
                    ICanvasImage? liveImg = _preferMotionStream ? frameImg : null;
                    ShareCardStudioEngine.RenderSongCard(dev, ds, outW, outH, t, loopDur, _cachedCoverBmp, liveImg, opt, isPreview: false);
                },
                (dev, ds, t, loopDur, frameImg) =>
                {
                    ICanvasImage? liveImg = _preferMotionStream ? frameImg : null;
                    ShareCardStudioEngine.RenderSongCard(dev, ds, outW, outH, t, loopDur, _cachedCoverBmp, liveImg, opt, isPreview: false);
                },
                msg => DispatcherQueue?.TryEnqueue(() =>
                {
                    if (CoverStatusText != null) CoverStatusText.Text = msg;
                }));

            if (CoverStatusText != null) CoverStatusText.Text = $"已导出实况照片：{jpgPath} + {Path.GetFileName(movPath)}";
        }
        catch (Exception ex)
        {
            if (CoverStatusText != null) CoverStatusText.Text = $"实况照片导出失败：{ex.Message}";
        }
        finally
        {
            _motionSession?.SetExportPaused(false);
            _isExporting = false;
        }
    }

    private async Task SaveLosslessCoverAsync()
    {
        if (_coverBytes == null || _coverBytes.Length < 64) return;
        try
        {
            string suggested = $"AuraDisc_Cover_{SanitizeFileName(_title)}_{_coverW}x{_coverH}.png";
            string? outPath = await ShareCardStudioEngine.PickSaveFilePathAsync(
                suggested, "PNG 无损封面", ".png", Windows.Storage.Pickers.PickerLocationId.PicturesLibrary);
            if (string.IsNullOrWhiteSpace(outPath))
            {
                if (CoverStatusText != null) CoverStatusText.Text = "已取消保存。";
                return;
            }

            byte[]? pngBytes = await EncodeLosslessPngAsync(_coverBytes);
            if (pngBytes == null) return;
            await File.WriteAllBytesAsync(outPath, pngBytes);
            if (CoverStatusText != null) CoverStatusText.Text = $"已保存原始无损封面 ({_coverW}×{_coverH})：{outPath}";
        }
        catch (Exception ex)
        {
            if (CoverStatusText != null) CoverStatusText.Text = $"保存失败：{ex.Message}";
        }
    }

    private async Task CopyLosslessCoverAsync()
    {
        if (_coverBytes == null || _coverBytes.Length < 64) return;
        try
        {
            byte[]? pngBytes = await EncodeLosslessPngAsync(_coverBytes);
            if (pngBytes == null) return;
            var ras = new InMemoryRandomAccessStream();
            await ras.WriteAsync(pngBytes.AsBuffer());
            ras.Seek(0);
            var pkg = new DataPackage();
            pkg.SetBitmap(RandomAccessStreamReference.CreateFromStream(ras));
            Clipboard.SetContent(pkg);
            if (CoverStatusText != null) CoverStatusText.Text = $"已复制 {_coverW}×{_coverH} 原始封面";
        }
        catch { }
    }

    private static async Task<byte[]?> EncodeLosslessPngAsync(byte[] srcBytes)
    {
        using var inStream = new InMemoryRandomAccessStream();
        await inStream.WriteAsync(srcBytes.AsBuffer());
        inStream.Seek(0);
        var dec = await BitmapDecoder.CreateAsync(inStream);
        var sb = await dec.GetSoftwareBitmapAsync();
        using var conv = SoftwareBitmap.Convert(sb, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        sb.Dispose();
        using var outStream = new InMemoryRandomAccessStream();
        var enc = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, outStream);
        enc.SetSoftwareBitmap(conv);
        await enc.FlushAsync();
        outStream.Seek(0);
        byte[] buf = new byte[outStream.Size];
        await outStream.ReadAsync(buf.AsBuffer(), (uint)buf.Length, InputStreamOptions.None);
        return buf;
    }

    private static string SanitizeFileName(string raw)
    {
        string s = string.Concat((raw ?? "AuraDisc").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
        return string.IsNullOrWhiteSpace(s) ? "AuraDisc" : (s.Length > 28 ? s[..28] : s);
    }
}
