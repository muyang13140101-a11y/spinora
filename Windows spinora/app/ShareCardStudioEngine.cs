using ComputeSharp.D2D1.WinUI;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using Windows.Foundation;
using Windows.Storage.Pickers;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Playback;
using Windows.Media.Streaming.Adaptive;
using Windows.Media.Transcoding;
using Windows.Storage.Streams;
using Windows.UI;

namespace SpinoraNative;

public enum ShareCoverSourceMode
{
    MotionStreamPreferred = 0,
    StaticLosslessOnly = 1,
    PureTypographic = 2,
}

public enum ShareSurfaceFinish
{
    PureOptical = 0,
    CottonRag300g = 1,
    SilverHalide35mm = 2,
    LinenBookcloth = 3,
    BrushedMetal = 4,
    WashiFiber = 5,
    KraftPaper = 6,
    FrostedAcrylic = 7,
    VelvetMatte = 8,
    NewsprintHalftone = 9,
    LaserHologram = 10,
    VintageParchment = 11,
}

public sealed class ThemeParams
{
    public int ColorExtractMode { get; set; } = 0; // 0=封面主色, 1=提亮柔光, 2=深沉暗调, 3=暖调复古, 4=极简黑白
    public int BgTone { get; set; } = 1;           // 0=浅色纸感, 1=均衡适中, 2=深色氛围
    public int DecorRichness { get; set; } = 1;    // 0=极简纯净, 1=均衡标准, 2=丰富装帧
    public int MotionFeel { get; set; } = 0;       // 0=标准流畅, 1=轻微呼吸, 2=静态锁定
    public int CornerStyle { get; set; } = 1;      // 0=锐利直角, 1=柔和圆角, 2=苹果大圆角

    public ThemeParams Clone() => new()
    {
        ColorExtractMode = ColorExtractMode,
        BgTone = BgTone,
        DecorRichness = DecorRichness,
        MotionFeel = MotionFeel,
        CornerStyle = CornerStyle,
    };
}

public sealed class LyricCardRenderOptions
{
    public string Title { get; set; } = "AuraDisc";
    public string Artist { get; set; } = "Unknown Artist";
    public string Album { get; set; } = "";
    public List<string> LyricLines { get; set; } = new();
    public int ThemeIndex { get; set; }
    public ThemeParams ThemeParams { get; set; } = new();
    public int FxIndex { get; set; }
    public OpticalFxParams FxParams { get; set; } = new();
    public int AlignIndex { get; set; }
    public int SizeIndex { get; set; } = 1;
    public string FontFamily { get; set; } = "Microsoft YaHei UI";
    public Color? CustomTextColor { get; set; }
    public ShareCoverSourceMode CoverMode { get; set; } = ShareCoverSourceMode.MotionStreamPreferred;
    public ShareSurfaceFinish SurfaceFinish { get; set; } = ShareSurfaceFinish.CottonRag300g;
    public bool HierarchicalFocus { get; set; } = true;
    public bool ShowTimecode { get; set; } = true;
    public bool ShowPaletteStrip { get; set; }
    public string? QrUrl { get; set; }
    public string TimecodeLabel { get; set; } = "01:28.4 — 01:46.0";
    public double ProgressFraction { get; set; } = 0.38;
    public AlbumColorPalette Palette { get; set; } = ColorExtractor.DefaultPalette;
    public Color[] CuratedSwatches { get; set; } = Array.Empty<Color>();
}

public sealed class SongCardRenderOptions
{
    public string Title { get; set; } = "AuraDisc";
    public string Artist { get; set; } = "Unknown Artist";
    public string Album { get; set; } = "";
    public string ListenerNote { get; set; } = "";
    public int StyleIndex { get; set; }
    public int FxIndex { get; set; } = 1;
    public OpticalFxParams FxParams { get; set; } = new();
    public ShareCoverSourceMode CoverMode { get; set; } = ShareCoverSourceMode.MotionStreamPreferred;
    public ShareSurfaceFinish SurfaceFinish { get; set; } = ShareSurfaceFinish.CottonRag300g;
    public string? QrUrl { get; set; }
    public string QrPlatformLabel { get; set; } = "SCAN TO LISTEN";
    public double PositionSec { get; set; } = 84;
    public double DurationSec { get; set; } = 226;
    public bool IsGiftCapsule { get; set; }
    public string GiftId { get; set; } = "";
    public string GiftSender { get; set; } = "";
    public AlbumColorPalette Palette { get; set; } = ColorExtractor.DefaultPalette;
    public Color[] CuratedSwatches { get; set; } = Array.Empty<Color>();
}

/// <summary>
/// Manages live hardware-decoded Apple Music (.m3u8) / TIDAL (.mp4) video stream frames inside share studios,
/// plus a 24fps ring buffer for phase-locked 60fps MP4 offline export with seamless cosine loop crossfade.
/// </summary>
public sealed class MotionCoverStreamSession : IDisposable
{
    private readonly DispatcherQueue _dispatcher;
    private readonly CancellationTokenSource _cts = new();
    private MediaPlayer? _player;
    private MediaSource? _mediaSource;
    private AdaptiveMediaSource? _adaptiveSource;
    private CanvasRenderTarget? _liveRt;
    private CanvasRenderTarget? _bufScaleRt;
    private int _frameBusy;
    private int _hasUnreadFrame;
    private bool _disposed;
    private volatile bool _exportPaused;

    private readonly object _ringLock = new();
    private readonly List<byte[]> _ringFrames = new(192);
    private int _ringW;
    private int _ringH;
    private long _lastRingCaptureTick;

    public bool HasLiveFrame { get; private set; }
    public string ActiveSourceLabel { get; private set; } = "";
    public event Action? FrameUpdated;

    public MotionCoverStreamSession(
        DispatcherQueue dispatcher,
        string title,
        string artist,
        string album,
        string? knownStreamUrl = null,
        bool knownIsHls = false)
    {
        _dispatcher = dispatcher;
        _ = StartAsync(title, artist, album, knownStreamUrl, knownIsHls, _cts.Token);
    }

    private async Task StartAsync(string title, string artist, string album, string? streamUrl, bool isHls, CancellationToken ct)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(streamUrl) && !string.IsNullOrWhiteSpace(title))
            {
                string pref = AtriumGlassSettings.MotionCoverSource;
                if (pref == "static_only") pref = "auto";
                string json = await Task.Run(() =>
                    NativeCore.ConsumeUtf8(NativeCore.spinora_l1_resolve_motion_cover_json(title, artist, album, pref)), ct);
                if (ct.IsCancellationRequested || _disposed) return;
                if (!string.IsNullOrWhiteSpace(json))
                {
                    using var doc = JsonDocument.Parse(json);
                    var root = doc.RootElement;
                    if (root.TryGetProperty("found", out var fp) && fp.GetBoolean())
                    {
                        streamUrl = root.TryGetProperty("stream_url", out var su) ? su.GetString() : null;
                        isHls = root.TryGetProperty("is_hls", out var hl) && hl.GetBoolean();
                        string src = root.TryGetProperty("source", out var sp) ? sp.GetString() ?? "Apple Music" : "Apple Music";
                        ActiveSourceLabel = src.Contains("tidal", StringComparison.OrdinalIgnoreCase) ? "TIDAL Motion" : "Apple Music Motion";
                    }
                }
            }
            else if (!string.IsNullOrWhiteSpace(streamUrl))
            {
                ActiveSourceLabel = streamUrl.Contains(".m3u8", StringComparison.OrdinalIgnoreCase) ? "Apple Music Motion" : "TIDAL Motion";
            }

            if (string.IsNullOrWhiteSpace(streamUrl) || ct.IsCancellationRequested || _disposed) return;

            MediaSource? mediaSource;
            AdaptiveMediaSource? adaptiveSrc = null;
            var uri = new Uri(streamUrl);
            if (isHls || streamUrl.Contains(".m3u8", StringComparison.OrdinalIgnoreCase))
            {
                var ams = await AdaptiveMediaSource.CreateFromUriAsync(uri);
                if (ct.IsCancellationRequested || _disposed) return;
                if (ams.Status == AdaptiveMediaSourceCreationStatus.Success && ams.MediaSource != null)
                {
                    adaptiveSrc = ams.MediaSource;
                    mediaSource = MediaSource.CreateFromAdaptiveMediaSource(adaptiveSrc);
                }
                else
                {
                    mediaSource = MediaSource.CreateFromUri(uri);
                }
            }
            else
            {
                mediaSource = MediaSource.CreateFromUri(uri);
            }

            if (ct.IsCancellationRequested || _disposed)
            {
                mediaSource.Dispose();
                return;
            }

            _dispatcher.TryEnqueue(() =>
            {
                if (_disposed) { mediaSource.Dispose(); return; }
                _adaptiveSource = adaptiveSrc;
                _mediaSource = mediaSource;
                var mp = new MediaPlayer
                {
                    IsMuted = true,
                    Volume = 0.0,
                    IsLoopingEnabled = true,
                    AutoPlay = true,
                    IsVideoFrameServerEnabled = true,
                };
                mp.CommandManager.IsEnabled = false;
                mp.MediaEnded += (s, _) =>
                {
                    _dispatcher.TryEnqueue(() =>
                    {
                        if (_disposed || _player != s) return;
                        try { s.PlaybackSession.Position = TimeSpan.Zero; s.Play(); } catch { }
                    });
                };
                mp.VideoFrameAvailable += OnVideoFrameAvailable;
                mp.Source = mediaSource;
                mp.Play();
                _player = mp;
            });
        }
        catch { }
    }

    private void OnVideoFrameAvailable(MediaPlayer sender, object args)
    {
        if (_disposed) return;
        Interlocked.Exchange(ref _hasUnreadFrame, 1);
        ScheduleDrain(sender);
    }

    private void ScheduleDrain(MediaPlayer sender)
    {
        if (_disposed || Interlocked.Exchange(ref _frameBusy, 1) != 0) return;
        if (!_dispatcher.TryEnqueue(() =>
        {
            try
            {
                while (!_disposed && _player == sender && Interlocked.Exchange(ref _hasUnreadFrame, 0) != 0)
                {
                    DrainOneFrame(sender);
                }
            }
            catch { }
            finally
            {
                Interlocked.Exchange(ref _frameBusy, 0);
                if (!_disposed && Volatile.Read(ref _hasUnreadFrame) != 0)
                {
                    ScheduleDrain(sender);
                }
            }
        }))
        {
            Interlocked.Exchange(ref _frameBusy, 0);
        }
    }

    public void SetExportPaused(bool paused)
    {
        _exportPaused = paused;
    }

    private void DrainOneFrame(MediaPlayer sender)
    {
                if (_exportPaused) return;
                uint nw = sender.PlaybackSession.NaturalVideoWidth;
                uint nh = sender.PlaybackSession.NaturalVideoHeight;
                if (nw < 16 || nh < 16) return;

                var device = CanvasDevice.GetSharedDevice();
                if (_liveRt == null || _liveRt.SizeInPixels.Width != nw || _liveRt.SizeInPixels.Height != nh)
                {
                    _liveRt?.Dispose();
                    _liveRt = new CanvasRenderTarget(device, nw, nh, 96f);
                }
                sender.CopyFrameToVideoSurface(_liveRt);

                // Buffer up to 150 frames (~6.25s at 24fps, max 1080px) for full-HD 60fps MP4/Live Photo export with seamless loop blend
                long now = Stopwatch.GetTimestamp();
                double elapsedMs = (now - _lastRingCaptureTick) * 1000.0 / Stopwatch.Frequency;
                bool needCapture;
                lock (_ringLock) { needCapture = _ringFrames.Count < 150 && elapsedMs >= 40.0; }

                if (needCapture)
                {
                    int maxSide = 1080;
                    int bw = nw >= nh ? Math.Min((int)nw, maxSide) : Math.Max(16, (int)Math.Round(maxSide * (double)nw / nh));
                    int bh = nh > nw ? Math.Min((int)nh, maxSide) : Math.Max(16, (int)Math.Round(maxSide * (double)nh / nw));
                    bw = (bw + 1) & ~1;
                    bh = (bh + 1) & ~1;

                    if (_bufScaleRt == null || _bufScaleRt.SizeInPixels.Width != (uint)bw || _bufScaleRt.SizeInPixels.Height != (uint)bh)
                    {
                        _bufScaleRt?.Dispose();
                        _bufScaleRt = new CanvasRenderTarget(device, bw, bh, 96f);
                    }
                    using (var ds = _bufScaleRt.CreateDrawingSession())
                    {
                        ds.Clear(Colors.Black);
                        ds.DrawImage(_liveRt, new Rect(0, 0, bw, bh), new Rect(0, 0, nw, nh), 1.0f, CanvasImageInterpolation.Linear);
                    }
                    byte[] px = _bufScaleRt.GetPixelBytes();

                    // Skip pure-black initial stream decode frame
                    int mid = ((bh / 2) * bw + (bw / 2)) * 4;
                    int q1 = ((bh / 4) * bw + (bw / 4)) * 4;
                    bool nonBlack = (mid + 2 < px.Length && px[mid] + px[mid + 1] + px[mid + 2] > 14)
                                 || (q1 + 2 < px.Length && px[q1] + px[q1 + 1] + px[q1 + 2] > 14);
                    if (nonBlack || HasLiveFrame)
                    {
                        _lastRingCaptureTick = now;
                        lock (_ringLock)
                        {
                            if (_ringW != bw || _ringH != bh)
                            {
                                _ringFrames.Clear();
                                _ringW = bw;
                                _ringH = bh;
                            }
                            if (_ringFrames.Count < 150)
                            {
                                _ringFrames.Add(px);
                            }
                        }
                        HasLiveFrame = true;
                        FrameUpdated?.Invoke();
                    }
                }
                else if (HasLiveFrame)
                {
                    FrameUpdated?.Invoke();
                }
    }

    public ICanvasImage? GetLiveCanvasImage() => HasLiveFrame ? _liveRt : null;

    public (int Count, int W, int H) GetBufferedClipInfo()
    {
        lock (_ringLock) return (_ringFrames.Count, _ringW, _ringH);
    }

    /// <summary>
    /// Reconstructs a smooth, seamlessly looping CanvasBitmap frame at timestamp `tSec` inside a `loopDurSec` MP4 export.
    /// </summary>
    public CanvasBitmap? CreateExportLoopFrameBitmap(CanvasDevice device, double tSec, double loopDurSec)
    {
        lock (_ringLock)
        {
            int n = _ringFrames.Count;
            if (n == 0 || _ringW <= 0 || _ringH <= 0) return null;
            if (n == 1)
            {
                return CanvasBitmap.CreateFromBytes(device, _ringFrames[0], _ringW, _ringH, Windows.Graphics.DirectX.DirectXPixelFormat.B8G8R8A8UIntNormalized);
            }

            double phase = ((tSec % loopDurSec) + loopDurSec) % loopDurSec / Math.Max(0.1, loopDurSec);
            // Traverse buffered frames smoothly with a cosine crossfade zone over the final 15% of the loop so Frame 0 == Frame End!
            int usable = Math.Max(2, (int)(n * 0.85));
            int crossSpan = n - usable;
            double exactIdx = phase * usable;
            int idxA = Math.Clamp((int)Math.Floor(exactIdx), 0, usable - 1);
            int idxB = (idxA + 1) % n;
            double frac = exactIdx - Math.Floor(exactIdx);

            byte[] fA = _ringFrames[idxA];
            byte[] fB = _ringFrames[idxB];
            byte[] blended = new byte[fA.Length];
            int wB = (int)Math.Round(frac * 256.0);
            int wA = 256 - wB;

            for (int i = 0; i < blended.Length; i++)
            {
                blended[i] = (byte)((fA[i] * wA + fB[i] * wB) >> 8);
            }

            // Seamlessly crossfade tail back into start tail so loop wrap has zero jump cut!
            if (crossSpan >= 2 && phase > 0.82)
            {
                double tailT = (phase - 0.82) / 0.18;
                double wWrap = 0.5 * (1.0 - Math.Cos(Math.PI * tailT));
                int wrapW = (int)Math.Round(wWrap * 256.0);
                int baseW = 256 - wrapW;
                byte[] fHead = _ringFrames[0];
                for (int i = 0; i < blended.Length; i++)
                {
                    blended[i] = (byte)((blended[i] * baseW + fHead[i] * wrapW) >> 8);
                }
            }

            return CanvasBitmap.CreateFromBytes(device, blended, _ringW, _ringH, Windows.Graphics.DirectX.DirectXPixelFormat.B8G8R8A8UIntNormalized);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        _cts.Dispose();
        try
        {
            if (_player != null)
            {
                _player.VideoFrameAvailable -= OnVideoFrameAvailable;
                _player.Pause();
                _player.Source = null;
                _player.Dispose();
                _player = null;
            }
        }
        catch { }
        _liveRt?.Dispose();
        _bufScaleRt?.Dispose();
        try { _mediaSource?.Dispose(); } catch { }
        _mediaSource = null;
        _adaptiveSource = null;
        lock (_ringLock)
        {
            _ringFrames.Clear();
            _ringFrames.TrimExcess();
        }
        GC.Collect(2, GCCollectionMode.Optimized);
    }
}

/// <summary>
/// Spinora Haute-Couture Editorial & Physical Record-Packaging Share Render Engine.
/// Powers both the 12-Theme Lyric Share Studio and the 6-Style + Gift-Capsule Single Share Studio.
/// </summary>
public static class ShareCardStudioEngine
{
    public static readonly (string Label, string Series, string Sub)[] LyricThemes =
    {
        ("实况流光幕", "流媒体光学", "Apple Music 动态视窗与流光柔焦衬底"),
        ("液态玻璃牌", "流媒体光学", "全幅原画与自适应行数的液态玻璃铭牌"),
        ("双联画廊框", "流媒体光学", "非对称左图右文画廊留白与进度尺"),
        ("苏黎世网格", "瑞士平面刊物", "1968 国际主义十字网格与档案微字"),
        ("独立刊物页", "瑞士平面刊物", "偏置构图、竖排时间码与序号诗行"),
        ("潘通色卡单", "瑞士平面刊物", "打样裁切标与五格专辑实采色卡条"),
        ("日版唱片碟", "实体唱片装帧", "厚纸封套 + OBI 侧标带 + 旋转融色流光 CD"),
        ("千禧珠宝盒", "实体唱片装帧", "透明亚克力 CD 竖脊折光与内页歌词本"),
        ("暗房接触片", "实体唱片装帧", "哈苏 120 胶片齿孔框与棉纸显影窗"),
        ("唱片行小票", "实体唱片装帧", "锯齿收据、网点封面与曲目明细条码"),
        ("孔版印刷画", "实体唱片装帧", "双专色大豆油墨网点与微错位丝网印"),
        ("烫金亚麻盒", "实体唱片装帧", "织物亚麻礼盒与双道香槟金压凹细框"),
        ("牛皮纸信封", "实体纸品手作", "邮政航空印戳、蜡封圆章与手写信笺框"),
        ("复古拍立得", "实体纸品手作", "宽白边相纸框、手写角标与微斜胶带"),
        ("老式磁带壳", "复古音像载体", "双卷轴卡带窗口、A/B 面标贴与刻度窗"),
        ("老电影胶卷", "复古音像载体", "35mm 连续齿孔银幕画幅与暖色片基"),
        ("博物馆展签", "画廊与典藏", "美术馆极简白墙、作品铭牌与策展批注"),
        ("手账贴纸本", "实体纸品手作", "点阵手账页、和纸胶带与虚线剪贴框"),
        ("霓虹灯牌夜", "都市光影", "暗夜街景双色霓虹外发光描边灯箱"),
        ("典藏明信片", "实体纸品手作", "圆角邮票框、分栏虚线与纪念邮戳"),
        ("文艺书签卡", "画廊与典藏", "修长书签构图、顶部系绳孔与衬线诗行"),
        ("黑胶试听台", "实体唱片装帧", "深胡桃木纹台面、试听机唱臂与旋转 CD"),
        ("数字终端屏", "复古音像载体", "CRT 扫描线荧光绿终端与等宽时间码"),
        ("水彩晕染笺", "画廊与典藏", "柔和封面水彩扩散底纹与宣纸留白框"),
    };

    public static readonly (string Label, string Sub)[] OpticalFxSpecs = PremiumVisualFxEngine.FxSpecs;

    public static readonly (string Label, string Sub)[] SurfaceSpecs =
    {
        ("丝滑光学镜面", "抗反射镀膜高光与无损数码光泽"),
        ("纯棉水彩艺术纸", "300g 冷压长绒棉纤维与柔边纸云"),
        ("暗房银盐颗粒", "35mm 卤化银有机团簇与暗角压边"),
        ("黑胶亚麻织纹", "6px 经纬交织书衣布纹与压痕"),
        ("拉丝钛金属板", "横向微米级拉丝金属质感与冷调高光"),
        ("和纸宣纸纤维", "长纤维桑皮丝缕与温润东方宣纸感"),
        ("牛皮纸档案袋", "暖赭再生牛皮纸斑点与复古邮袋质感"),
        ("磨砂亚克力板", "高透微磨砂颗粒与边缘光学亮边"),
        ("天鹅绒深哑光", "丝绒吸光暗调与中心柔和微光晕"),
        ("复古报纸网点", "经典油墨印刷网点矩阵与微黄报刊感"),
        ("镭射炫彩箔膜", "斜向彩虹干涉全息反光箔膜"),
        ("羊皮纸手稿卷", "古典暖褐斑驳羊皮纸与焦糖做旧边框"),
    };

    public static readonly (string Label, string Sub)[] SongCardStyles =
    {
        ("日版黑胶 OBI 名片", "动态封套 + 撞色侧标带 + 半露旋转黑胶"),
        ("Apple 实况推歌卡", "满幅动态封面 + 悬浮液态玻璃迷你播放条"),
        ("瑞士潘通色卡海报", "五格实采色卡 HEX 条 + 专辑档案参数表"),
        ("千禧透明 CD 珠宝盒", "透明折光竖脊 + 镭射贴标 + 内页批注"),
        ("唱片行收听小票", "锯齿热敏收据 + 网点封面 + 扫码直达试听"),
        ("美术馆纯棉留白框", "300g 棉纸大留白 + 深投影封面 + 私人推荐语"),
    };

    private static CanvasDevice? _grainDevice;
    private static readonly CanvasBitmap?[] _surfaceTiles = new CanvasBitmap?[12];
    private static readonly CanvasBitmap?[] _surfaceNrmTiles = new CanvasBitmap?[12];
    private static readonly string[] _materialTextureSlugs =
    {
        "mat_00_pure_optical",
        "mat_01_cotton_rag",
        "mat_02_silver_halide",
        "mat_03_linen_bookcloth",
        "mat_04_brushed_metal",
        "mat_05_washi_fiber",
        "mat_06_kraft_paper",
        "mat_07_frosted_acrylic",
        "mat_08_velvet_matte",
        "mat_09_newsprint_halftone",
        "mat_10_laser_hologram",
        "mat_11_vintage_parchment",
    };

    public static Color[] ExtractCuratedSwatches(byte[]? rgbaOrEncoded, AlbumColorPalette fallbackPal)
    {
        Color[] fallback =
        {
            fallbackPal.AmbientTopLeft,
            fallbackPal.Accent,
            fallbackPal.AmbientBottomRight,
            Color.FromArgb(255, 226, 220, 208),
            Color.FromArgb(255, 28, 32, 42),
        };
        if (rgbaOrEncoded == null || rgbaOrEncoded.Length < 128) return fallback;

        try
        {
            using var mem = new InMemoryRandomAccessStream();
            mem.WriteAsync(rgbaOrEncoded.AsBuffer()).AsTask().GetAwaiter().GetResult();
            mem.Seek(0);
            var dec = Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(mem).AsTask().GetAwaiter().GetResult();
            var sb = dec.GetSoftwareBitmapAsync().AsTask().GetAwaiter().GetResult();
            using var conv = Windows.Graphics.Imaging.SoftwareBitmap.Convert(
                sb,
                Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
                Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied);
            sb.Dispose();
            byte[] px = new byte[conv.PixelWidth * conv.PixelHeight * 4];
            conv.CopyToBuffer(px.AsBuffer());

            int w = conv.PixelWidth, h = conv.PixelHeight;
            var buckets = new Dictionary<int, (long r, long g, long b, int count)>();
            int stepY = Math.Max(1, h / 40), stepX = Math.Max(1, w / 40);
            for (int y = 0; y < h; y += stepY)
            {
                for (int x = 0; x < w; x += stepX)
                {
                    int idx = (y * w + x) * 4;
                    byte b = px[idx], g = px[idx + 1], r = px[idx + 2], a = px[idx + 3];
                    if (a < 180) continue;
                    int key = ((r >> 5) << 6) | ((g >> 5) << 3) | (b >> 5);
                    if (buckets.TryGetValue(key, out var cur))
                        buckets[key] = (cur.r + r, cur.g + g, cur.b + b, cur.count + 1);
                    else
                        buckets[key] = (r, g, b, 1);
                }
            }

            var ranked = buckets.Values
                .OrderByDescending(v => v.count)
                .Select(v => Color.FromArgb(255, (byte)(v.r / v.count), (byte)(v.g / v.count), (byte)(v.b / v.count)))
                .ToList();

            var chosen = new List<Color>(5);
            foreach (var c in ranked)
            {
                if (chosen.All(existing => ColorDist(existing, c) >= 48))
                {
                    chosen.Add(c);
                    if (chosen.Count == 5) break;
                }
            }
            for (int i = 0; chosen.Count < 5 && i < fallback.Length; i++) chosen.Add(fallback[i]);
            return chosen.OrderBy(Luma).ToArray();
        }
        catch
        {
            return fallback;
        }
    }

    private static double ColorDist(Color a, Color b)
    {
        int dr = a.R - b.R, dg = a.G - b.G, db = a.B - b.B;
        return Math.Sqrt(dr * dr + dg * dg + db * db);
    }

    private static double Luma(Color c) => 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static void EnsureGrainTiles(CanvasDevice device)
    {
        if (_grainDevice == device && _surfaceTiles[1] != null)
            return;

        for (int t = 0; t < _surfaceTiles.Length; t++)
        {
            _surfaceTiles[t]?.Dispose();
            _surfaceTiles[t] = null;
            _surfaceNrmTiles[t]?.Dispose();
            _surfaceNrmTiles[t] = null;
        }
        _grainDevice = device;

        // Load real 1024x1024 studio-scanned & Gemini seamless PBR texture packs (Albedo + Normal/Roughness/Height)
        string matDir = Path.Combine(AppContext.BaseDirectory, "Assets", "Textures", "Materials");
        int loadedPacks = 0;
        if (Directory.Exists(matDir))
        {
            try
            {
                Task.Run(async () =>
                {
                    var tasks = new Task[12];
                    for (int idx = 0; idx < 12; idx++)
                    {
                        int slot = idx;
                        string slug = _materialTextureSlugs[slot];
                        string albPath = Path.Combine(matDir, $"{slug}_albedo.png");
                        string nrmPath = Path.Combine(matDir, $"{slug}_nrm.png");
                        tasks[slot] = Task.Run(async () =>
                        {
                            if (File.Exists(albPath))
                                _surfaceTiles[slot] = await CanvasBitmap.LoadAsync(device, albPath);
                            if (File.Exists(nrmPath))
                                _surfaceNrmTiles[slot] = await CanvasBitmap.LoadAsync(device, nrmPath);
                        });
                    }
                    await Task.WhenAll(tasks);
                }).GetAwaiter().GetResult();

                for (int idx = 0; idx < 12; idx++)
                {
                    if (_surfaceTiles[idx] != null && _surfaceNrmTiles[idx] != null)
                        loadedPacks++;
                }
            }
            catch { }
        }

        if (loadedPacks == 12)
            return;

        const int sz = 512;
        var rng = new Random(196805);
        byte[] cotton = new byte[sz * sz * 4];
        byte[] halide = new byte[sz * sz * 4];
        byte[] linen = new byte[sz * sz * 4];
        byte[] metal = new byte[sz * sz * 4];
        byte[] washi = new byte[sz * sz * 4];
        byte[] kraft = new byte[sz * sz * 4];
        byte[] frost = new byte[sz * sz * 4];
        byte[] news = new byte[sz * sz * 4];
        byte[] parch = new byte[sz * sz * 4];

        double[] cloud = new double[sz * sz];
        double[] rowStreak = new double[sz];
        for (int y = 0; y < sz; y++)
        {
            rowStreak[y] = (rng.NextDouble() - 0.5) * 2.0;
            for (int x = 0; x < sz; x++)
            {
                double nx = x * (2.0 * Math.PI / sz);
                double ny = y * (2.0 * Math.PI / sz);
                cloud[y * sz + x] =
                    Math.Sin(nx * 6.0 + Math.Cos(ny * 4.0) * 1.4) * 0.45 +
                    Math.Cos(ny * 11.0 + Math.Sin(nx * 7.0) * 1.1) * 0.35 +
                    Math.Sin((nx + ny) * 19.0) * 0.20;
            }
        }

        static void Put(byte[] b, int idx, byte bl, byte gr, byte rd, byte al)
        {
            b[idx] = bl; b[idx + 1] = gr; b[idx + 2] = rd; b[idx + 3] = al;
        }

        for (int y = 0; y < sz; y++)
        {
            for (int x = 0; x < sz; x++)
            {
                int i = (y * sz + x) * 4;
                double cWave = cloud[y * sz + x];

                // 1. CottonRag300g (distinct cold-press watercolor paper dimples)
                int fiber = (int)(cWave * 28.0 + rng.Next(-16, 17));
                if (fiber >= 0) Put(cotton, i, 246, 250, 255, (byte)Math.Clamp(fiber, 0, 44));
                else Put(cotton, i, 24, 28, 36, (byte)Math.Clamp(-fiber, 0, 40));

                // 2. SilverHalide35mm (crisp organic monochrome film grain clumps)
                int clump = (int)(cWave * 16.0) + rng.Next(-26, 27) + rng.Next(-22, 23);
                if (clump >= 0) Put(halide, i, 248, 250, 252, (byte)Math.Clamp(clump, 0, 58));
                else Put(halide, i, 18, 16, 14, (byte)Math.Clamp(-clump, 0, 54));

                // 3. LinenBookcloth (coarse 8px interlaced warp/weft bookcloth weave)
                int wx = x % 8, wy = y % 8;
                bool warpOver = ((x / 8 + y / 8) & 1) == 0;
                double wp = Math.Sin(wx * Math.PI / 7.0), wf = Math.Sin(wy * Math.PI / 7.0);
                int lDelta = (int)((warpOver ? (wp * 38.0 - (1.0 - wf) * 16.0) : (wf * 34.0 - (1.0 - wp) * 18.0)) + cWave * 8.0 + rng.Next(-5, 6));
                if (lDelta >= 0) Put(linen, i, 242, 246, 252, (byte)Math.Clamp(lDelta, 0, 56));
                else Put(linen, i, 12, 14, 18, (byte)Math.Clamp(-lDelta, 0, 52));

                // 4. BrushedMetal (sharp horizontal anodized aluminum brushed streaks)
                int mDelta = (int)(rowStreak[y] * 32.0 + Math.Sin(x * 0.03 + y * 1.15) * 14.0 + rng.Next(-6, 7));
                if (mDelta >= 0) Put(metal, i, 248, 245, 242, (byte)Math.Clamp(mDelta, 0, 56));
                else Put(metal, i, 16, 18, 24, (byte)Math.Clamp(-mDelta, 0, 48));

                // 5. WashiFiber (distinct long curving mulberry silk fibers)
                double strandA = Math.Sin((x * 0.11 + y * 0.23) + Math.Sin(y * 0.05) * 3.8);
                double strandB = Math.Sin((x * 0.21 - y * 0.09) + Math.Cos(x * 0.04) * 3.2);
                int wDelta = (strandA > 0.86 || strandB > 0.89) ? 58 : (int)(cWave * 16.0 + rng.Next(-8, 9));
                if (wDelta >= 0) Put(washi, i, 244, 251, 255, (byte)Math.Clamp(wDelta, 0, 62));
                else Put(washi, i, 38, 44, 52, (byte)Math.Clamp(-wDelta, 0, 34));

                // 6. KraftPaper (rich recycled ochre paper pulp + dark & light speckles)
                int kRoll = rng.Next(0, 140);
                if (kRoll == 0) Put(kraft, i, 20, 32, 48, 86);
                else if (kRoll == 1) Put(kraft, i, 215, 226, 236, 62);
                else Put(kraft, i, 108, 146, 186, (byte)Math.Clamp(34 + (int)(cWave * 18.0) + rng.Next(0, 16), 16, 58));

                // 7. FrostedAcrylic (crisp cool sparkling frosted micro-crystals)
                int fDelta = rng.Next(-34, 35);
                if (fDelta >= 0) Put(frost, i, 255, 252, 248, (byte)Math.Clamp(fDelta, 0, 46));
                else Put(frost, i, 200, 216, 232, (byte)Math.Clamp(-fDelta, 0, 34));

                // 9. NewsprintHalftone (45-degree rotated vintage newspaper halftone screen)
                int rx = (x + y) % 8 - 4;
                int ry = ((x - y) % 8 + 8) % 8 - 4;
                bool dot = (rx * rx + ry * ry) <= 4;
                Put(news, i, 20, 24, 28, (byte)(dot ? 52 : 10));

                // 11. VintageParchment (warm antique amber mottling + crease veins)
                double vein = Math.Abs(Math.Sin((x * 0.035 + y * 0.055) + cWave * 2.2));
                int pA = (int)Math.Clamp(34 + cWave * 26.0 + (vein < 0.08 ? 34 : 0) + rng.Next(-10, 11), 12, 74);
                Put(parch, i, 96, 148, 204, (byte)pA);
            }
        }

        byte[][] all = { cotton, halide, linen, metal, washi, kraft, frost, news, parch };
        int[] slots = { 1, 2, 3, 4, 5, 6, 7, 9, 11 };
        var fmt = Windows.Graphics.DirectX.DirectXPixelFormat.B8G8R8A8UIntNormalized;
        for (int k = 0; k < all.Length; k++)
        {
            PremultiplyInPlace(all[k]);
            _surfaceTiles[slots[k]] = CanvasBitmap.CreateFromBytes(device, all[k], sz, sz, fmt, 96f, CanvasAlphaMode.Premultiplied);
        }
    }

    private static void PremultiplyInPlace(byte[] buf)
    {
        for (int i = 0; i < buf.Length; i += 4)
        {
            int a = buf[i + 3];
            buf[i] = (byte)((buf[i] * a + 127) / 255);
            buf[i + 1] = (byte)((buf[i + 1] * a + 127) / 255);
            buf[i + 2] = (byte)((buf[i + 2] * a + 127) / 255);
        }
    }

    // =========================================================================
    // LYRIC SHARE STUDIO RENDERER (12 Themes × 8 Restraint Optical FX)
    // =========================================================================
    public static void RenderLyricCard(
        CanvasDevice device,
        CanvasDrawingSession ds,
        int outW,
        int outH,
        double tSec,
        double loopDurationSec,
        CanvasBitmap? staticCover,
        ICanvasImage? liveMotionCover,
        LyricCardRenderOptions opt,
        bool isPreview)
    {
        EnsureGrainTiles(device);
        float minSide = Math.Min(outW, outH);
        double loopDur = Math.Max(2.0, loopDurationSec);
        double phase = ((tSec % loopDur) + loopDur) % loopDur / loopDur; // [0, 1) exact phase-locked!
        double omega = phase * Math.PI * 2.0;

        ICanvasImage? activeArt = opt.CoverMode switch
        {
            ShareCoverSourceMode.PureTypographic => null,
            ShareCoverSourceMode.StaticLosslessOnly => staticCover,
            _ => liveMotionCover ?? staticCover,
        };
        Rect? artBounds = opt.CoverMode == ShareCoverSourceMode.PureTypographic
            ? null
            : GetCanvasImageBounds(activeArt, staticCover);
        bool usingLiveVideo = opt.CoverMode == ShareCoverSourceMode.MotionStreamPreferred && liveMotionCover != null;

        Color[] swatches = opt.CuratedSwatches is { Length: >= 5 } ? opt.CuratedSwatches : new[]
        {
            opt.Palette.AmbientTopLeft, opt.Palette.Accent, opt.Palette.AmbientBottomRight,
            Color.FromArgb(255, 232, 226, 215), Color.FromArgb(255, 24, 26, 32)
        };

        CanvasActiveLayer? clipLayer = null;
        CanvasGeometry? roundGeom = null;
        float previewRadius = minSide * 0.036f;
        if (isPreview)
        {
            ds.Clear(Colors.Transparent);
            roundGeom = CanvasGeometry.CreateRoundedRectangle(device, new Rect(0, 0, outW, outH), previewRadius, previewRadius);
            clipLayer = ds.CreateLayer(1.0f, roundGeom);
        }

        try
        {
            // Gate-weave micro shift when FX 3 (35mm Analog Film Gate) is active
            Matrix3x2 savedXf = ds.Transform;
            if (opt.FxIndex == 3)
            {
                int step24 = (int)Math.Floor(phase * loopDur * 24.0);
                float gx = (float)(Math.Sin(step24 * 12.9898) * minSide * 0.0007);
                float gy = (float)(Math.Cos(step24 * 78.233) * minSide * 0.0007);
                ds.Transform = Matrix3x2.CreateTranslation(gx, gy) * savedXf;
            }

            bool isLightPaperTheme = opt.ThemeIndex is 3 or 5 or 9 or 10;
            Color inkPrimary = opt.CustomTextColor ?? (isLightPaperTheme
                ? Color.FromArgb(255, 22, 23, 26)
                : Color.FromArgb(255, 248, 247, 244));
            Color inkMuted = Color.FromArgb(isLightPaperTheme ? (byte)138 : (byte)146, inkPrimary.R, inkPrimary.G, inkPrimary.B);
            Color ruleCol = Color.FromArgb(isLightPaperTheme ? (byte)54 : (byte)58, inkPrimary.R, inkPrimary.G, inkPrimary.B);

            Rect lyricBox = new Rect(outW * 0.085, outH * 0.22, outW * 0.83, outH * 0.62);
            bool tall = outH >= outW * 1.12f;
            bool wide = outW >= outH * 1.25f;

            int themeIdx = Math.Clamp(opt.ThemeIndex, 0, 23);
            switch (themeIdx)
            {
                case 0: // 实况流光幕 (Live Canvas)
                    lyricBox = DrawTheme01LiveCanvas(device, ds, outW, outH, omega, activeArt, artBounds, usingLiveVideo, opt, inkPrimary, inkMuted, tall, wide);
                    break;
                case 1: // 液态玻璃牌 (Atrium Optic)
                    lyricBox = DrawTheme02AtriumOptic(device, ds, outW, outH, omega, activeArt, artBounds, usingLiveVideo, opt, ref inkPrimary, ref inkMuted, tall, wide);
                    break;
                case 2: // 双联画廊框 (Split Diptych)
                    lyricBox = DrawTheme03SplitDiptych(device, ds, outW, outH, omega, activeArt, artBounds, usingLiveVideo, opt, inkPrimary, inkMuted, ruleCol, swatches, tall, wide);
                    break;
                case 3: // 苏黎世网格 (Swiss 1968)
                    lyricBox = DrawTheme04Swiss1968(device, ds, outW, outH, omega, activeArt, artBounds, usingLiveVideo, opt, inkPrimary, inkMuted, ruleCol, swatches, tall, wide);
                    break;
                case 4: // 独立刊物页 (Editorial Monograph)
                    lyricBox = DrawTheme05EditorialMonograph(device, ds, outW, outH, omega, activeArt, artBounds, usingLiveVideo, opt, inkPrimary, inkMuted, ruleCol, tall, wide);
                    break;
                case 5: // 潘通色卡单 (Palette Archive)
                    lyricBox = DrawTheme06PaletteArchive(device, ds, outW, outH, omega, activeArt, artBounds, usingLiveVideo, opt, inkPrimary, inkMuted, ruleCol, swatches, tall, wide);
                    break;
                case 6: // 日版唱片碟 (Tokyo OBI + Melted CD)
                    lyricBox = DrawTheme07TokyoObi(device, ds, outW, outH, phase, omega, activeArt, artBounds, staticCover, usingLiveVideo, opt, ref inkPrimary, ref inkMuted, swatches, tall, wide);
                    break;
                case 7: // 千禧珠宝盒 (Y2K Jewel Case)
                    lyricBox = DrawTheme08JewelCase(device, ds, outW, outH, omega, activeArt, artBounds, usingLiveVideo, opt, ref inkPrimary, ref inkMuted, swatches, tall, wide);
                    break;
                case 8: // 暗房接触片 (Darkroom 120)
                    lyricBox = DrawTheme09Darkroom120(device, ds, outW, outH, omega, activeArt, artBounds, usingLiveVideo, opt, ref inkPrimary, ref inkMuted, tall, wide);
                    break;
                case 9: // 唱片行小票 (Record Receipt)
                    lyricBox = DrawTheme10RecordReceipt(device, ds, outW, outH, omega, activeArt, artBounds, opt, ref inkPrimary, ref inkMuted, tall, wide);
                    break;
                case 10: // 孔版印刷画 (Risograph Print)
                    lyricBox = DrawTheme11Risograph(device, ds, outW, outH, omega, activeArt, artBounds, opt, ref inkPrimary, ref inkMuted, swatches, tall, wide);
                    break;
                case 11: // 烫金亚麻盒 (Linen & Foil)
                    lyricBox = DrawTheme12LinenFoil(device, ds, outW, outH, omega, activeArt, artBounds, usingLiveVideo, opt, ref inkPrimary, ref inkMuted, tall, wide);
                    break;
                default: // 12..23 扩展高定主题
                    lyricBox = ExtendedThemesEngine.DrawExtendedTheme(themeIdx, device, ds, outW, outH, phase, omega, activeArt, artBounds, usingLiveVideo, opt, ref inkPrimary, ref inkMuted, swatches, tall, wide);
                    break;
            }

            // Render hierarchical Swiss / Editorial Lyrics inside `lyricBox`
            DrawCuratedLyricsBlock(device, ds, lyricBox, outW, outH, phase, opt, inkPrimary, inkMuted);

            // Optional floating Pantone Swatch Strip (if user toggled it ON on themes that don't already embed it)
            if (opt.ShowPaletteStrip && opt.ThemeIndex != 5)
            {
                float swW = minSide * 0.22f;
                float swH = minSide * 0.022f;
                float sx = outW - minSide * 0.065f - swW;
                float sy = minSide * 0.052f;
                DrawMiniSwatchBar(ds, new Rect(sx, sy, swW, swH), swatches, inkMuted);
            }

            // Optional Editorial QR Stamp
            if (!string.IsNullOrWhiteSpace(opt.QrUrl) && opt.ThemeIndex != 9)
            {
                float qrSz = Math.Clamp(minSide * 0.095f, 44f, 240f);
                float qx = outW - minSide * 0.062f - qrSz;
                float qy = outH - minSide * 0.062f - qrSz;
                Color plate = isLightPaperTheme ? Color.FromArgb(215, 248, 245, 238) : Color.FromArgb(145, 12, 14, 20);
                QrCodeVectorGenerator.DrawEditorialQr(device, ds, opt.QrUrl!, new Rect(qx, qy, qrSz, qrSz), inkPrimary, plate, roundDots: true);
            }

            // Premium 18-Preset Win2D Visual FX Layer (with Cover Avoidance & Sub-page Parameters)
            Rect? coverAvoid = ResolveCoverAvoidRect(outW, outH, isSongCard: false, opt.ThemeIndex);
            PremiumVisualFxEngine.RenderFx(device, ds, outW, outH, phase, opt.FxIndex, inkPrimary, swatches[1], opt.FxParams, coverAvoid, lyricBox);

            // Tactile Surface Grain / Cotton Rag / Linen Finish
            ApplySurfaceFinish(device, ds, outW, outH, phase, opt.SurfaceFinish, opt.FxIndex == 10);

            ds.Transform = savedXf;

            if (isPreview && roundGeom != null)
            {
                ds.DrawRoundedRectangle(0.75f, 0.75f, outW - 1.5f, outH - 1.5f, previewRadius, previewRadius, Color.FromArgb(68, 255, 255, 255), 1.5f);
            }
        }
        finally
        {
            clipLayer?.Dispose();
            roundGeom?.Dispose();
        }
    }

    // =========================================================================
    // SINGLE SONG SHARE & GIFT CAPSULE RENDERER (6 Styles + Sealed Gift Mode)
    // =========================================================================
    public static void RenderSongCard(
        CanvasDevice device,
        CanvasDrawingSession ds,
        int outW,
        int outH,
        double tSec,
        double loopDurationSec,
        CanvasBitmap? staticCover,
        ICanvasImage? liveMotionCover,
        SongCardRenderOptions opt,
        bool isPreview)
    {
        EnsureGrainTiles(device);
        float minSide = Math.Min(outW, outH);
        double loopDur = Math.Max(2.0, loopDurationSec);
        double phase = ((tSec % loopDur) + loopDur) % loopDur / loopDur;
        double omega = phase * Math.PI * 2.0;

        ICanvasImage? activeArt = opt.CoverMode == ShareCoverSourceMode.StaticLosslessOnly
            ? staticCover
            : (liveMotionCover ?? staticCover);
        Rect? artBounds = GetCanvasImageBounds(activeArt, staticCover);
        bool usingLiveVideo = opt.CoverMode == ShareCoverSourceMode.MotionStreamPreferred && liveMotionCover != null;

        Color[] swatches = opt.CuratedSwatches is { Length: >= 5 } ? opt.CuratedSwatches : new[]
        {
            opt.Palette.AmbientTopLeft, opt.Palette.Accent, opt.Palette.AmbientBottomRight,
            Color.FromArgb(255, 232, 226, 215), Color.FromArgb(255, 24, 26, 32)
        };

        CanvasActiveLayer? clipLayer = null;
        CanvasGeometry? roundGeom = null;
        float previewRadius = minSide * 0.036f;
        if (isPreview)
        {
            ds.Clear(Colors.Transparent);
            roundGeom = CanvasGeometry.CreateRoundedRectangle(device, new Rect(0, 0, outW, outH), previewRadius, previewRadius);
            clipLayer = ds.CreateLayer(1.0f, roundGeom);
        }

        try
        {
            if (opt.IsGiftCapsule)
            {
                DrawGiftCapsuleInvitationCard(device, ds, outW, outH, phase, omega, activeArt, artBounds, usingLiveVideo, opt, swatches);
            }
            else
            {
                switch (Math.Clamp(opt.StyleIndex, 0, 5))
                {
                    case 0:
                        DrawSongStyle0ObiVinyl(device, ds, outW, outH, phase, omega, activeArt, artBounds, staticCover, usingLiveVideo, opt, swatches);
                        break;
                    case 1:
                        DrawSongStyle1LiveApplePlayer(device, ds, outW, outH, omega, activeArt, artBounds, usingLiveVideo, opt, swatches);
                        break;
                    case 2:
                        DrawSongStyle2SwissPantone(device, ds, outW, outH, omega, activeArt, artBounds, usingLiveVideo, opt, swatches);
                        break;
                    case 3:
                        DrawSongStyle3JewelCase(device, ds, outW, outH, omega, activeArt, artBounds, usingLiveVideo, opt, swatches);
                        break;
                    case 4:
                        DrawSongStyle4TowerReceipt(device, ds, outW, outH, omega, activeArt, artBounds, opt);
                        break;
                    default:
                        DrawSongStyle5GalleryMat(device, ds, outW, outH, omega, activeArt, artBounds, usingLiveVideo, opt, swatches);
                        break;
                }
            }

            Color fxInk = (opt.IsGiftCapsule || opt.StyleIndex is 0 or 1 or 3)
                ? Color.FromArgb(255, 245, 242, 235)
                : Color.FromArgb(255, 24, 24, 28);
            Rect? coverAvoid = opt.IsGiftCapsule ? null : ResolveCoverAvoidRect(outW, outH, isSongCard: true, opt.StyleIndex);
            PremiumVisualFxEngine.RenderFx(device, ds, outW, outH, phase, opt.FxIndex, fxInk, swatches[1], opt.FxParams, coverAvoid, null);
            ApplySurfaceFinish(device, ds, outW, outH, phase, opt.SurfaceFinish, opt.FxIndex == 10);

            if (isPreview && roundGeom != null)
            {
                ds.DrawRoundedRectangle(0.75f, 0.75f, outW - 1.5f, outH - 1.5f, previewRadius, previewRadius, Color.FromArgb(68, 255, 255, 255), 1.5f);
            }
        }
        finally
        {
            clipLayer?.Dispose();
            roundGeom?.Dispose();
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OPENFILENAMEW
    {
        public int lStructSize;
        public IntPtr hwndOwner;
        public IntPtr hInstance;
        public string? lpstrFilter;
        public IntPtr lpstrCustomFilter;
        public int nMaxCustFilter;
        public int nFilterIndex;
        public IntPtr lpstrFile;
        public int nMaxFile;
        public IntPtr lpstrFileTitle;
        public int nMaxFileTitle;
        public string? lpstrInitialDir;
        public string? lpstrTitle;
        public int Flags;
        public short nFileOffset;
        public short nFileExtension;
        public string? lpstrDefExt;
        public IntPtr lCustData;
        public IntPtr lpfnHook;
        public string? lpTemplateName;
        public IntPtr pvReserved;
        public int dwReserved;
        public int FlagsEx;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetSaveFileNameW(ref OPENFILENAMEW lpofn);

    private static readonly object _win2dExportLock = new();

    /// <summary>
    /// Opens a native Windows Save File dialog for exporting PNG images or MP4 videos.
    /// Uses modern WinUI 3 FileSavePicker first, with automatic Win32 GetSaveFileNameW fallback
    /// for elevated processes. Returns null if the user cancels.
    /// </summary>
    public static async Task<string?> PickSaveFilePathAsync(
        string suggestedFileName,
        string fileTypeLabel,
        string extensionWithDot,
        PickerLocationId startLocation)
    {
        IntPtr mainHwnd = (Microsoft.UI.Xaml.Application.Current as App)?.MainWindowHandle ?? IntPtr.Zero;
        IntPtr fgHwnd = GetForegroundWindow();
        IntPtr hwnd = fgHwnd != IntPtr.Zero ? fgHwnd : mainHwnd;
        string cleanExt = extensionWithDot.StartsWith('.') ? extensionWithDot : "." + extensionWithDot;
        string extNoDot = cleanExt.TrimStart('.');

        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = startLocation,
                SuggestedFileName = Path.GetFileNameWithoutExtension(suggestedFileName),
            };
            picker.FileTypeChoices.Add(fileTypeLabel, new List<string> { cleanExt });
            if (hwnd != IntPtr.Zero)
            {
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
            }
            var file = await picker.PickSaveFileAsync();
            return file?.Path;
        }
        catch
        {
            // Fallback for elevated/administrator sessions where WinRT FileSavePicker is blocked by UAC
            string? p = ShowWin32SaveDialog(hwnd, suggestedFileName, fileTypeLabel, extNoDot, startLocation);
            if (!string.IsNullOrWhiteSpace(p) && !p.EndsWith(cleanExt, StringComparison.OrdinalIgnoreCase))
            {
                p += cleanExt;
            }
            return p;
        }
    }

    private static string? ShowWin32SaveDialog(
        IntPtr hwnd,
        string suggestedFileName,
        string fileTypeLabel,
        string extNoDot,
        PickerLocationId startLocation)
    {
        const int maxChars = 1024;
        IntPtr buf = Marshal.AllocHGlobal(maxChars * 2);
        try
        {
            string initName = suggestedFileName.EndsWith("." + extNoDot, StringComparison.OrdinalIgnoreCase)
                ? suggestedFileName
                : $"{suggestedFileName}.{extNoDot}";
            byte[] zeros = new byte[maxChars * 2];
            Marshal.Copy(zeros, 0, buf, zeros.Length);
            char[] nameChars = initName.ToCharArray();
            Marshal.Copy(nameChars, 0, buf, Math.Min(nameChars.Length, maxChars - 1));

            string initialDir = startLocation == PickerLocationId.VideosLibrary
                ? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)
                : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);

            var ofn = new OPENFILENAMEW
            {
                lStructSize = Marshal.SizeOf<OPENFILENAMEW>(),
                hwndOwner = hwnd,
                lpstrFilter = $"{fileTypeLabel} (*.{extNoDot})\0*.{extNoDot}\0所有文件 (*.*)\0*.*\0\0",
                nFilterIndex = 1,
                lpstrFile = buf,
                nMaxFile = maxChars,
                lpstrInitialDir = initialDir,
                lpstrTitle = "选择导出保存位置",
                lpstrDefExt = extNoDot,
                Flags = 0x00000002 | 0x00000800 | 0x00000008, // OFN_OVERWRITEPROMPT | OFN_PATHMUSTEXIST | OFN_NOCHANGEDIR
            };
            return GetSaveFileNameW(ref ofn) ? Marshal.PtrToStringUni(buf) : null;
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    // =========================================================================
    // SHARED 1080P 60FPS PHASE-LOCKED MP4 EXPORT PIPELINE (6s / 10s / 15s)
    // =========================================================================
    public static async Task<string> ExportPhaseLockedMp4Async(
        int outW,
        int outH,
        int durationSec,
        string filePrefix,
        CanvasBitmap? staticCover,
        MotionCoverStreamSession? motionSession,
        Action<CanvasDevice, CanvasDrawingSession, double, double, ICanvasImage?> renderFrameCallback,
        Action<string>? onProgressStatus = null,
        string? explicitOutPath = null,
        bool skipMotionWaitAndPause = false)
    {
        outW = (outW + 1) & ~1;
        outH = (outH + 1) & ~1;
        int dur = durationSec is 6 or 10 or 15 ? durationSec : 10;
        const int fps = 60;
        int totalFrames = dur * fps;

        string outPath;
        if (!string.IsNullOrWhiteSpace(explicitOutPath))
        {
            outPath = explicitOutPath;
            string? dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        }
        else
        {
            string videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            Directory.CreateDirectory(videos);
            outPath = Path.Combine(videos, $"{filePrefix}_{dur}s_60fps_{DateTime.Now:yyyyMMdd_HHmmss}.mp4");
        }

        // Wait up to 4.5s for at least 72 buffered motion frames (~3s full dynamic loop) before encoding
        if (!skipMotionWaitAndPause && motionSession != null)
        {
            for (int wait = 0; wait < 45; wait++)
            {
                var info = motionSession.GetBufferedClipInfo();
                if (info.Count >= 72) break;
                onProgressStatus?.Invoke($"正在缓冲 1080P 完整动态视频流 ({info.Count}/72)...");
                await Task.Delay(100);
            }
        }

        if (!skipMotionWaitAndPause) motionSession?.SetExportPaused(true);
        try
        {
            var device = CanvasDevice.GetSharedDevice();
            using var target = new CanvasRenderTarget(device, outW, outH, 96f);

            // Primary industrial-grade path: Bundled FFmpeg (NVENC -> QSV -> AMF -> libx264 CRF 16, BT.709 yuv420p +faststart)
            if (FfmpegMediaEngine.IsAvailable)
            {
                await FfmpegMediaEngine.EncodeRawBgraToMp4Async(
                    outW,
                    outH,
                    fps,
                    totalFrames,
                    outPath,
                    frameIdx =>
                    {
                        double t = (double)frameIdx / fps;
                        byte[] bgra;
                        lock (_win2dExportLock)
                        {
                            using var motionBmp = motionSession?.CreateExportLoopFrameBitmap(device, t, dur);
                            using (var ds = target.CreateDrawingSession())
                            {
                                ds.Clear(Colors.Black);
                                renderFrameCallback(device, ds, t, dur, (ICanvasImage?)motionBmp ?? staticCover);
                            }
                            bgra = target.GetPixelBytes();
                        }
                        // Force opaque alpha = 255 in-place; Win2D GetPixelBytes is already top-down BGRA for FFmpeg rawvideo
                        for (int a = 3; a < bgra.Length; a += 4)
                            bgra[a] = 255;
                        return bgra;
                    },
                    (_, statusText) => onProgressStatus?.Invoke(statusText)).ConfigureAwait(false);
                return outPath;
            }

            // Fallback path if ffmpeg.exe is missing: WinRT MediaTranscoder

            int frameIdx = 0;
            int stride = outW * 4;
            byte[] flippedBgra = new byte[stride * outH];
            Exception? sampleError = null;
            var videoProps = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)outW, (uint)outH);
            videoProps.FrameRate.Numerator = fps;
            videoProps.FrameRate.Denominator = 1;

            MediaStreamSource CreateMss()
            {
                frameIdx = 0;
                sampleError = null;
                var m = new MediaStreamSource(new VideoStreamDescriptor(videoProps))
                {
                    Duration = TimeSpan.FromSeconds(dur),
                    CanSeek = false,
                    IsLive = false,
                    BufferTime = TimeSpan.Zero,
                };
                m.Starting += (_, startArgs) =>
                {
                    startArgs.Request.SetActualStartPosition(TimeSpan.Zero);
                };
                m.SampleRequested += (_, args) =>
                {
                    try
                    {
                        if (sampleError != null || frameIdx >= totalFrames)
                        {
                            args.Request.Sample = null;
                            return;
                        }
                        long curTicks = (long)Math.Round(frameIdx * (double)TimeSpan.TicksPerSecond / fps);
                        long nextTicks = (long)Math.Round((frameIdx + 1) * (double)TimeSpan.TicksPerSecond / fps);
                        double t = (double)frameIdx / fps;

                        byte[] bgra;
                        lock (_win2dExportLock)
                        {
                            using var motionBmp = motionSession?.CreateExportLoopFrameBitmap(device, t, dur);
                            using (var ds = target.CreateDrawingSession())
                            {
                                ds.Clear(Colors.Black);
                                renderFrameCallback(device, ds, t, dur, (ICanvasImage?)motionBmp ?? staticCover);
                            }
                            // Guaranteed GPU flush + exact opaque BGRA readback (prevents cross-GPU black/corrupt DX11 surfaces)
                            bgra = target.GetPixelBytes();
                        }

                        // Flip rows vertically for MediaStreamSource BGRA8 DIB scanline order and force opaque alpha = 255
                        for (int y = 0; y < outH; y++)
                        {
                            int srcRow = y * stride;
                            int dstRow = (outH - 1 - y) * stride;
                            System.Buffer.BlockCopy(bgra, srcRow, flippedBgra, dstRow, stride);
                            for (int a = dstRow + 3; a < dstRow + stride; a += 4)
                            {
                                flippedBgra[a] = 255;
                            }
                        }

                        var sample = MediaStreamSample.CreateFromBuffer(flippedBgra.AsBuffer(), TimeSpan.FromTicks(curTicks));
                        sample.Duration = TimeSpan.FromTicks(Math.Max(1, nextTicks - curTicks));
                        sample.KeyFrame = true;
                        args.Request.Sample = sample;
                        frameIdx++;

                        if (frameIdx % 90 == 0)
                        {
                            GC.Collect(2, GCCollectionMode.Optimized);
                        }

                        if (frameIdx % 30 == 0 || frameIdx == totalFrames)
                        {
                            int pct = (int)Math.Round(frameIdx * 100.0 / totalFrames);
                            onProgressStatus?.Invoke($"正在编码 {dur}s · 60fps ({pct}%)...");
                        }
                    }
                    catch (Exception ex)
                    {
                        sampleError = ex;
                        args.Request.Sample = null;
                    }
                };
                return m;
            }

            var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
            profile.Video.Width = (uint)outW;
            profile.Video.Height = (uint)outH;
            profile.Video.FrameRate.Numerator = fps;
            profile.Video.FrameRate.Denominator = 1;
            profile.Video.Bitrate = 28_000_000;
            profile.Audio = null;

            using (var outStream = File.Open(outPath, FileMode.Create, FileAccess.ReadWrite).AsRandomAccessStream())
            {
                var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = true };
                var prep = await transcoder.PrepareMediaStreamSourceTranscodeAsync(CreateMss(), outStream, profile);
                if (!prep.CanTranscode)
                {
                    outStream.Seek(0);
                    transcoder = new MediaTranscoder { HardwareAccelerationEnabled = false };
                    prep = await transcoder.PrepareMediaStreamSourceTranscodeAsync(CreateMss(), outStream, profile);
                    if (!prep.CanTranscode)
                    {
                        throw new InvalidOperationException($"视频编码器不可用 ({prep.FailureReason})");
                    }
                }
                await prep.TranscodeAsync();
                await outStream.FlushAsync();
            }
            if (sampleError != null)
            {
                throw new InvalidOperationException($"视频帧渲染失败：{sampleError.Message}", sampleError);
            }
            var fiOut = new FileInfo(outPath);
            if (!fiOut.Exists || fiOut.Length < 8192)
            {
                throw new InvalidOperationException("视频编码输出为空文件，请重试");
            }
            return outPath;
        }
        finally
        {
            if (!skipMotionWaitAndPause) motionSession?.SetExportPaused(false);
        }
    }

    /// <summary>
    /// Exports a genuine paired Apple Live Photo (.JPG + .MOV with matching ContentIdentifier UUID).
    /// </summary>
    public static async Task<(string JpgPath, string MovPath)> ExportLivePhotoPairAsync(
        int jpgW,
        int jpgH,
        int movW,
        int movH,
        double keyFrameSec,
        int movDurationSec,
        string filePrefix,
        string targetJpgPath,
        CanvasBitmap? staticCover,
        MotionCoverStreamSession? motionSession,
        Action<CanvasDevice, CanvasDrawingSession, double, double, ICanvasImage?> renderStillCallback,
        Action<CanvasDevice, CanvasDrawingSession, double, double, ICanvasImage?> renderVideoCallback,
        Action<string>? onProgressStatus = null)
    {
        string dir = Path.GetDirectoryName(targetJpgPath) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        Directory.CreateDirectory(dir);
        string baseName = Path.GetFileNameWithoutExtension(targetJpgPath);
        string jpgPath = Path.Combine(dir, baseName + ".jpg");
        string movPath = Path.Combine(dir, baseName + ".mov");
        string tempMp4 = Path.Combine(Path.GetTempPath(), $"auradisc_lp_{Guid.NewGuid():N}.mp4");

        string contentUuid = Guid.NewGuid().ToString("D").ToUpperInvariant();
        // Pre-buffer dynamic cover frames BEFORE pausing motionSession so ExportPhaseLockedMp4Async has a complete loop
        if (motionSession != null)
        {
            for (int wait = 0; wait < 45; wait++)
            {
                var info = motionSession.GetBufferedClipInfo();
                if (info.Count >= 72) break;
                onProgressStatus?.Invoke($"正在缓冲 1080P 动态封面流 ({info.Count}/72)...");
                await Task.Delay(100);
            }
        }

        motionSession?.SetExportPaused(true);
        try
        {
            onProgressStatus?.Invoke("正在生成实况照片静帧 (JPG)...");
            var device = CanvasDevice.GetSharedDevice();
            using var jpgTarget = new CanvasRenderTarget(device, jpgW, jpgH, 96f);
            lock (_win2dExportLock)
            {
                using var stillMotionBmp = motionSession?.CreateExportLoopFrameBitmap(device, keyFrameSec, Math.Max(3, movDurationSec));
                using var ds = jpgTarget.CreateDrawingSession();
                ds.Clear(Colors.Black);
                renderStillCallback(device, ds, keyFrameSec, Math.Max(3, movDurationSec), (ICanvasImage?)stillMotionBmp ?? staticCover);
            }
            using var jpgMs = new InMemoryRandomAccessStream();
            await jpgTarget.SaveAsync(jpgMs, CanvasBitmapFileFormat.Jpeg, 0.96f);
            jpgMs.Seek(0);
            byte[] rawJpg = new byte[jpgMs.Size];
            await jpgMs.ReadAsync(rawJpg.AsBuffer(), (uint)jpgMs.Size, InputStreamOptions.None);

            await ExportPhaseLockedMp4Async(
                movW, movH, movDurationSec, filePrefix,
                staticCover, motionSession, renderVideoCallback,
                onProgressStatus, explicitOutPath: tempMp4, skipMotionWaitAndPause: true);

            onProgressStatus?.Invoke("正在封装安卓/苹果通用实况照片 (.jpg + .mov)...");
            byte[] mp4Bytes = await File.ReadAllBytesAsync(tempMp4);
            await Task.Run(() => LivePhotoPackager.WriteLivePhotoJpegWithUuid(rawJpg, jpgPath, contentUuid, mp4Bytes));

            if (FfmpegMediaEngine.IsAvailable)
            {
                await FfmpegMediaEngine.RemuxMp4ToAppleLivePhotoMovAsync(tempMp4, movPath, contentUuid);
            }
            else
            {
                await Task.Run(() => LivePhotoPackager.ConvertMp4ToLivePhotoMov(tempMp4, movPath, contentUuid));
            }

            var fiJpg = new FileInfo(jpgPath);
            var fiMov = new FileInfo(movPath);
            if (!fiJpg.Exists || fiJpg.Length < 8192 || !fiMov.Exists || fiMov.Length < 8192)
            {
                throw new InvalidOperationException("实况照片输出校验失败（JPG 或 MOV 文件异常），请重试");
            }
            return (jpgPath, movPath);
        }
        finally
        {
            motionSession?.SetExportPaused(false);
            try { if (File.Exists(tempMp4)) File.Delete(tempMp4); } catch { }
        }
    }

    // =========================================================================
    // 12 LYRIC THEMES — ARCHITECTURAL IMPLEMENTATIONS
    // =========================================================================

    private static Rect DrawTheme01LiveCanvas(
        CanvasDevice device, CanvasDrawingSession ds, int outW, int outH, double omega,
        ICanvasImage? art, Rect? artRect, bool isLive, LyricCardRenderOptions opt,
        Color ink, Color muted, bool tall, bool wide)
    {
        float minS = Math.Min(outW, outH);
        Color deepBase = DarkenColor(opt.Palette.AmbientBottomRight, 0.24f);
        ds.Clear(deepBase);

        if (art != null && artRect is { } src)
        {
            // Full-bleed atmospheric cover base from real album tones (never synthetic cyan/purple!)
            using (var softBg = new GaussianBlurEffect { Source = art, BlurAmount = minS * 0.055f, BorderMode = EffectBorderMode.Hard })
            {
                DrawUniformToFill(ds, softBg, src, new Rect(-outW * 0.04, -outH * 0.04, outW * 1.08, outH * 1.08), 0.42f);
            }

            if (wide)
            {
                // Left 54% crisp motion stream feathered seamlessly into right lyric stage
                float vidW = outW * 0.54f;
                DrawUniformToFill(ds, art, src, new Rect(0, 0, vidW, outH), 1.0f, isLive ? 0f : (float)(0.018 * Math.Sin(omega)));
                using var feather = new CanvasLinearGradientBrush(device, Color.FromArgb(0, deepBase.R, deepBase.G, deepBase.B), deepBase)
                {
                    StartPoint = new Vector2(vidW * 0.62f, 0),
                    EndPoint = new Vector2(vidW, 0),
                };
                ds.FillRectangle(vidW * 0.60f, 0, vidW * 0.42f, outH, feather);
                ds.FillRectangle(vidW - 1, 0, outW - vidW + 2, outH, Color.FromArgb(198, deepBase.R, deepBase.G, deepBase.B));

                float rx = vidW + minS * 0.04f;
                DrawMinimalTrackMasthead(device, ds, new Rect(rx, minS * 0.068f, outW - rx - minS * 0.068f, minS * 0.09f), staticThumb: null, opt, ink, muted, isLive);
                return new Rect(rx, minS * 0.19f, outW - rx - minS * 0.075f, outH - minS * 0.28f);
            }
            else
            {
                // Top 56% crisp motion stream with smooth editorial gradient melt into deep bottom lyric canvas
                float vidH = tall ? outH * 0.52f : outH * 0.56f;
                DrawUniformToFill(ds, art, src, new Rect(0, 0, outW, vidH), 1.0f, isLive ? 0f : (float)(0.02 * Math.Sin(omega)));
                using var vGrad = new CanvasLinearGradientBrush(device, Color.FromArgb(0, deepBase.R, deepBase.G, deepBase.B), deepBase)
                {
                    StartPoint = new Vector2(0, vidH * 0.45f),
                    EndPoint = new Vector2(0, vidH),
                };
                ds.FillRectangle(0, vidH * 0.44f, outW, vidH * 0.58f, vGrad);
                ds.FillRectangle(0, vidH - 1, outW, outH - vidH + 2, Color.FromArgb(228, deepBase.R, deepBase.G, deepBase.B));

                float pad = minS * 0.075f;
                DrawMinimalTrackMasthead(device, ds, new Rect(pad, minS * 0.055f, outW - pad * 2, minS * 0.08f), null, opt, Colors.White, Color.FromArgb(185, 255, 255, 255), isLive);
                return new Rect(pad, vidH * 0.86f, outW - pad * 2, outH - vidH * 0.86f - minS * 0.085f);
            }
        }

        float p0 = minS * 0.08f;
        DrawMinimalTrackMasthead(device, ds, new Rect(p0, p0, outW - p0 * 2, minS * 0.08f), null, opt, ink, muted, false);
        return new Rect(p0, p0 + minS * 0.12f, outW - p0 * 2, outH - p0 * 2 - minS * 0.14f);
    }

    private static Rect DrawTheme02AtriumOptic(
        CanvasDevice device, CanvasDrawingSession ds, int outW, int outH, double omega,
        ICanvasImage? art, Rect? artRect, bool isLive, LyricCardRenderOptions opt,
        ref Color ink, ref Color muted, bool tall, bool wide)
    {
        float minS = Math.Min(outW, outH);
        Color baseCol = DarkenColor(opt.Palette.AmbientTopLeft, 0.28f);
        ds.Clear(baseCol);

        // 100% sharp full-frame live motion stream behind refractive glass plaque!
        if (art != null && artRect is { } src)
        {
            DrawUniformToFill(ds, art, src, new Rect(0, 0, outW, outH), 1.0f, isLive ? 0f : (float)(0.022 * Math.Cos(omega)));
            ds.FillRectangle(0, 0, outW, outH, Color.FromArgb(46, 6, 8, 14));
        }

        int lineCnt = Math.Max(1, opt.LyricLines.Count);
        double tallH = Math.Clamp(0.24 + lineCnt * 0.056, 0.30, 0.62);
        double sqH = Math.Clamp(0.28 + lineCnt * 0.062, 0.34, 0.66);
        double wideH = Math.Clamp(0.42 + lineCnt * 0.068, 0.48, 0.84);
        Rect glassRect = wide
            ? new Rect(outW * 0.44, (outH - outH * wideH) * 0.5, outW * 0.50, outH * wideH)
            : (tall ? new Rect(outW * 0.065, outH - outH * tallH - outH * 0.065, outW * 0.87, outH * tallH)
                    : new Rect(outW * 0.075, outH - outH * sqH - outH * 0.075, outW * 0.85, outH * sqH));

        DrawRefractiveGlassPlaque(device, ds, glassRect, art, artRect, outW, outH, minS * 0.038f);

        if (opt.CustomTextColor == null)
        {
            ink = Color.FromArgb(255, 250, 251, 255);
            muted = Color.FromArgb(172, 238, 242, 252);
        }

        float gp = minS * 0.048f;
        DrawMinimalTrackMasthead(device, ds, new Rect(glassRect.X + gp, glassRect.Y + gp * 0.85, glassRect.Width - gp * 2, minS * 0.075f), null, opt, ink, muted, isLive);
        return new Rect(glassRect.X + gp, glassRect.Y + gp * 0.85 + minS * 0.09f, glassRect.Width - gp * 2, glassRect.Height - gp * 1.8 - minS * 0.09f);
    }

    private static Rect DrawTheme03SplitDiptych(
        CanvasDevice device, CanvasDrawingSession ds, int outW, int outH, double omega,
        ICanvasImage? art, Rect? artRect, bool isLive, LyricCardRenderOptions opt,
        Color ink, Color muted, Color rule, Color[] swatches, bool tall, bool wide)
    {
        float minS = Math.Min(outW, outH);
        Color matteBg = DarkenColor(swatches[0], 0.22f);
        ds.Clear(matteBg);

        float pad = minS * 0.068f;
        if (wide || (!tall && outW >= outH))
        {
            float sq = Math.Min(outH - pad * 2f, outW * 0.44f);
            Rect frame = new Rect(pad, (outH - sq) * 0.5f, sq, sq);
            DrawFramedArtwork(device, ds, art, artRect, frame, minS * 0.012f, omega, isLive, shadowAlpha: 95);

            float divX = (float)frame.Right + pad * 0.72f;
            ds.DrawLine(divX, pad, divX, outH - pad, rule, Math.Max(1f, minS * 0.0014f));

            float rx = divX + pad * 0.72f;
            float rw = outW - rx - pad;
            DrawMinimalTrackMasthead(device, ds, new Rect(rx, pad, rw, minS * 0.08f), null, opt, ink, muted, isLive);
            DrawProgressScrubber(ds, new Rect(rx, outH - pad - minS * 0.032f, rw * 0.76f, minS * 0.03f), opt.ProgressFraction, opt.TimecodeLabel, ink, muted);
            return new Rect(rx, pad + minS * 0.105f, rw, outH - pad * 2 - minS * 0.165f);
        }
        else
        {
            float sq = Math.Min(outW - pad * 2f, outH * 0.44f);
            Rect frame = new Rect((outW - sq) * 0.5f, pad, sq, sq);
            DrawFramedArtwork(device, ds, art, artRect, frame, minS * 0.014f, omega, isLive, shadowAlpha: 95);

            float ty = (float)frame.Bottom + pad * 0.62f;
            ds.DrawLine(pad, ty, outW - pad, ty, rule, Math.Max(1f, minS * 0.0014f));
            DrawMinimalTrackMasthead(device, ds, new Rect(pad, ty + pad * 0.35f, outW - pad * 2, minS * 0.075f), null, opt, ink, muted, isLive);
            DrawProgressScrubber(ds, new Rect(pad, outH - pad - minS * 0.03f, (outW - pad * 2) * 0.72f, minS * 0.028f), opt.ProgressFraction, opt.TimecodeLabel, ink, muted);
            return new Rect(pad, ty + pad * 0.35f + minS * 0.09f, outW - pad * 2, outH - (ty + pad * 0.35f + minS * 0.09f) - pad - minS * 0.055f);
        }
    }

    private static Rect DrawTheme04Swiss1968(
        CanvasDevice device, CanvasDrawingSession ds, int outW, int outH, double omega,
        ICanvasImage? art, Rect? artRect, bool isLive, LyricCardRenderOptions opt,
        Color ink, Color muted, Color rule, Color[] swatches, bool tall, bool wide)
    {
        float minS = Math.Min(outW, outH);
        // Authentic Zurich International Typographic Style warm archival paper
        ds.Clear(Color.FromArgb(255, 243, 240, 232));

        float m = minS * 0.056f;
        float hair = Math.Max(1f, minS * 0.0015f);
        float topBarY = m + minS * 0.058f;
        float botBarY = outH - m - minS * 0.052f;

        // Modular Swiss grid rules + registration crosshairs (+)
        ds.DrawLine(m, topBarY, outW - m, topBarY, rule, hair);
        ds.DrawLine(m, botBarY, outW - m, botBarY, rule, hair);
        float col1X = m + (outW - m * 2) * (wide ? 0.42f : 0.24f);
        ds.DrawLine(col1X, m, col1X, botBarY, rule, hair);
        DrawSwissCrosshair(ds, col1X, topBarY, minS * 0.012f, ink);
        DrawSwissCrosshair(ds, col1X, botBarY, minS * 0.012f, ink);

        // Running Swiss header & colophon
        DrawMonoText(ds, "INTERNATIONALE MUSIKGRAPHIK · ZÜRICH / AURADISC", new Rect(m, m, col1X - m, minS * 0.045f), muted, minS * 0.016f);
        DrawMonoText(ds, $"{opt.Title.ToUpperInvariant()} — {opt.Artist.ToUpperInvariant()}", new Rect(col1X + m * 0.35f, m, outW - m - col1X - m * 0.35f, minS * 0.045f), ink, minS * 0.018f, bold: true);

        if (opt.ShowTimecode)
        {
            DrawMonoText(ds, $"TIMECODE [{opt.TimecodeLabel}]   CAT. SPN-{DateTime.Now:yyMM}", new Rect(m, botBarY + minS * 0.012f, outW - m * 2, minS * 0.036f), muted, minS * 0.0165f);
        }
        DrawVectorBarcode(ds, new Rect(outW - m - minS * 0.16f, botBarY + minS * 0.010f, minS * 0.15f, minS * 0.034f), ink);

        // Accent color square anchor from album swatch
        ds.FillRectangle(m, topBarY + m * 0.4f, minS * 0.032f, minS * 0.032f, swatches[1]);
        DrawVerticalSideLabel(ds, $"STEREO · 33⅓ · {ToHex(swatches[1])}", m + minS * 0.016f, botBarY - m * 0.4f, muted, minS * 0.016f);

        if (wide)
        {
            float artSz = Math.Min(col1X - m * 1.8f, botBarY - topBarY - m * 1.2f);
            if (art != null && artRect != null && artSz > 40)
            {
                DrawFramedArtwork(device, ds, art, artRect, new Rect(m + minS * 0.05f, topBarY + m * 0.55f, artSz, artSz), 0f, omega, isLive, shadowAlpha: 0);
            }
            return new Rect(col1X + m * 0.55f, topBarY + m * 0.55f, outW - col1X - m * 1.55f, botBarY - topBarY - m * 1.1f);
        }
        else
        {
            float availW = outW - col1X - m * 1.4f;
            float artH = tall ? (botBarY - topBarY) * 0.40f : (botBarY - topBarY) * 0.38f;
            float artW = Math.Min(availW, artH * 1.15f);
            Rect aBox = new Rect(col1X + m * 0.45f, topBarY + m * 0.45f, artW, artH);
            if (art != null && artRect != null)
            {
                DrawFramedArtwork(device, ds, art, artRect, aBox, 0f, omega, isLive, shadowAlpha: 0);
            }
            float lyTop = (float)aBox.Bottom + m * 0.55f;
            ds.DrawLine(col1X, lyTop - m * 0.25f, outW - m, lyTop - m * 0.25f, rule, hair);
            return new Rect(col1X + m * 0.45f, lyTop, outW - col1X - m * 1.45f, botBarY - lyTop - m * 0.35f);
        }
    }

    private static Rect DrawTheme05EditorialMonograph(
        CanvasDevice device, CanvasDrawingSession ds, int outW, int outH, double omega,
        ICanvasImage? art, Rect? artRect, bool isLive, LyricCardRenderOptions opt,
        Color ink, Color muted, Color rule, bool tall, bool wide)
    {
        float minS = Math.Min(outW, outH);
        Color paper = Color.FromArgb(255, 24, 23, 22); // Deep warm gallery charcoal
        ds.Clear(paper);

        float pad = minS * 0.072f;
        if (wide)
        {
            // Offset editorial right-bleed art + left literary serif margin
            float artW = outW * 0.42f;
            Rect aRect = new Rect(outW - artW - pad, pad, artW, outH - pad * 2f);
            DrawFramedArtwork(device, ds, art, artRect, aRect, 2f, omega, isLive, shadowAlpha: 80);
            DrawVerticalSideLabel(ds, $"MONOGRAPH NO.05 · {opt.Artist.ToUpperInvariant()} · {opt.TimecodeLabel}", (float)aRect.Right + pad * 0.38f, (float)aRect.Bottom, muted, minS * 0.016f);

            float lw = (float)aRect.Left - pad * 1.8f;
            DrawEditorialSerifHeader(ds, new Rect(pad, pad, lw, minS * 0.11f), opt, ink, muted);
            ds.DrawLine(pad, pad + minS * 0.115f, pad + minS * 0.12f, pad + minS * 0.115f, opt.Palette.Accent, Math.Max(1.5f, minS * 0.0025f));
            return new Rect(pad, pad + minS * 0.145f, lw, outH - pad * 2 - minS * 0.16f);
        }
        else
        {
            // Asymmetric left-aligned 76% width visual window + right breathing margin with vertical running note
            float artW = (outW - pad * 2f) * 0.78f;
            float artH = tall ? outH * 0.40f : outH * 0.42f;
            Rect aRect = new Rect(pad, pad, artW, artH);
            DrawFramedArtwork(device, ds, art, artRect, aRect, 2f, omega, isLive, shadowAlpha: 75);

            float marginX = (float)aRect.Right + pad * 0.45f;
            DrawVerticalSideLabel(ds, $"{opt.Artist.ToUpperInvariant()}  /  {opt.TimecodeLabel}", marginX, (float)aRect.Bottom, muted, minS * 0.0175f);

            float metaY = (float)aRect.Bottom + pad * 0.42f;
            DrawEditorialSerifHeader(ds, new Rect(pad, metaY, outW - pad * 2f, minS * 0.088f), opt, ink, muted);
            float ruleY = metaY + minS * 0.095f;
            ds.DrawLine(pad, ruleY, outW - pad, ruleY, rule, Math.Max(1f, minS * 0.0014f));
            return new Rect(pad, ruleY + pad * 0.32f, outW - pad * 2f, outH - (ruleY + pad * 0.32f) - pad * 0.95f);
        }
    }

    private static Rect DrawTheme06PaletteArchive(
        CanvasDevice device, CanvasDrawingSession ds, int outW, int outH, double omega,
        ICanvasImage? art, Rect? artRect, bool isLive, LyricCardRenderOptions opt,
        Color ink, Color muted, Color rule, Color[] swatches, bool tall, bool wide)
    {
        float minS = Math.Min(outW, outH);
        ds.Clear(Color.FromArgb(255, 246, 244, 239)); // Warm studio proof paper

        float m = minS * 0.052f;
        DrawCropMarks(ds, new Rect(m, m, outW - m * 2, outH - m * 2), minS * 0.022f, muted, Math.Max(1f, minS * 0.0016f));

        float inner = m + minS * 0.032f;
        DrawMonoText(ds, $"COLORIMETRIC ARCHIVE PROOF  //  {(isLive ? "LIVE STREAM" : "3000PX MASTER")}", new Rect(inner, inner, outW - inner * 2, minS * 0.032f), muted, minS * 0.0155f);

        if (wide)
        {
            float leftW = (outW - inner * 2) * 0.43f;
            float artH = (outH - inner * 2) * 0.72f;
            Rect aBox = new Rect(inner, inner + minS * 0.042f, leftW, artH);
            DrawFramedArtwork(device, ds, art, artRect, aBox, 0f, omega, isLive, shadowAlpha: 30);
            DrawPantoneProofStrip(ds, new Rect(inner, aBox.Bottom + minS * 0.018f, leftW, minS * 0.09f), swatches, ink, muted);

            float rx = (float)aBox.Right + minS * 0.055f;
            float rw = outW - rx - inner;
            DrawMinimalTrackMasthead(device, ds, new Rect(rx, aBox.Y, rw, minS * 0.08f), null, opt, ink, muted, isLive);
            ds.DrawLine(rx, (float)aBox.Y + minS * 0.088f, rx + rw, (float)aBox.Y + minS * 0.088f, rule, 1f);
            return new Rect(rx, aBox.Y + minS * 0.11f, rw, outH - inner - (aBox.Y + minS * 0.11f) - minS * 0.04f);
        }
        else
        {
            float availW = outW - inner * 2;
            float artH = tall ? outH * 0.36f : outH * 0.38f;
            Rect aBox = new Rect(inner, inner + minS * 0.040f, availW, artH);
            DrawFramedArtwork(device, ds, art, artRect, aBox, 0f, omega, isLive, shadowAlpha: 30);

            Rect swBox = new Rect(inner, aBox.Bottom + minS * 0.016f, availW, minS * 0.072f);
            DrawPantoneProofStrip(ds, swBox, swatches, ink, muted);

            float headY = (float)swBox.Bottom + minS * 0.022f;
            DrawMinimalTrackMasthead(device, ds, new Rect(inner, headY, availW, minS * 0.072f), null, opt, ink, muted, isLive);
            float lyY = headY + minS * 0.084f;
            ds.DrawLine(inner, lyY - minS * 0.008f, outW - inner, lyY - minS * 0.008f, rule, 1f);
            return new Rect(inner, lyY, availW, outH - inner - lyY - minS * 0.03f);
        }
    }

    private static Rect DrawTheme07TokyoObi(
        CanvasDevice device, CanvasDrawingSession ds, int outW, int outH, double phase, double omega,
        ICanvasImage? art, Rect? artRect, CanvasBitmap? staticCover, bool isLive, LyricCardRenderOptions opt,
        ref Color ink, ref Color muted, Color[] swatches, bool tall, bool wide)
    {
        float minS = Math.Min(outW, outH);
        Color darkTable = DarkenColor(swatches[0], 0.18f);
        ds.Clear(darkTable);
        using (var spot = new CanvasRadialGradientBrush(device, Color.FromArgb(62, swatches[1].R, swatches[1].G, swatches[1].B), Color.FromArgb(0, darkTable.R, darkTable.G, darkTable.B))
        {
            Center = new Vector2(outW * (wide ? 0.28f : 0.42f), outH * (wide ? 0.50f : 0.28f)),
            RadiusX = minS * 0.68f,
            RadiusY = minS * 0.68f,
        })
        {
            ds.FillRectangle(0, 0, outW, outH, spot);
        }
        if (opt.CustomTextColor == null)
        {
            ink = Color.FromArgb(255, 245, 242, 235);
            muted = Color.FromArgb(165, 224, 218, 206);
        }

        float pad = minS * 0.068f;
        int revs = Math.Max(1, (int)Math.Round(1.0));
        float vinylAngle = (float)(phase * Math.PI * 2.0 * revs);

        if (wide)
        {
            float sleeveSz = Math.Min(outH - pad * 2f, outW * 0.38f);
            float sx = pad;
            float sy = (outH - sleeveSz) * 0.5f;
            float discR = sleeveSz * 0.47f;
            ExtendedThemesEngine.DrawMeltedCoverCdDisc(device, ds, new Vector2(sx + sleeveSz * 0.86f, sy + sleeveSz * 0.5f), discR, vinylAngle, art ?? staticCover, artRect, swatches[1]);
            DrawRecordSleeveWithTokyoObi(device, ds, new Rect(sx, sy, sleeveSz, sleeveSz), art, artRect, omega, isLive, opt.Title, opt.Artist, swatches[1]);

            float rx = sx + sleeveSz + discR * 0.86f + pad * 0.55f;
            float rw = Math.Max(120f, outW - rx - pad);
            DrawMinimalTrackMasthead(device, ds, new Rect(rx, sy, rw, minS * 0.085f), null, opt, ink, muted, isLive);
            return new Rect(rx, sy + minS * 0.11f, rw, sleeveSz - minS * 0.14f);
        }
        else
        {
            float maxSleeve = tall ? Math.Min(outW * 0.64f, outH * 0.36f) : Math.Min(outW * 0.58f, outH * 0.42f);
            float sx = pad;
            float sy = pad * 1.05f;
            float discR = maxSleeve * 0.47f;
            ExtendedThemesEngine.DrawMeltedCoverCdDisc(device, ds, new Vector2(sx + maxSleeve * 0.88f, sy + maxSleeve * 0.5f), discR, vinylAngle, art ?? staticCover, artRect, swatches[1]);
            DrawRecordSleeveWithTokyoObi(device, ds, new Rect(sx, sy, maxSleeve, maxSleeve), art, artRect, omega, isLive, opt.Title, opt.Artist, swatches[1]);

            float lyTop = sy + maxSleeve + pad * 0.58f;
            DrawMinimalTrackMasthead(device, ds, new Rect(pad, lyTop, outW - pad * 2f, minS * 0.075f), null, opt, ink, muted, isLive);
            float bodyTop = lyTop + minS * 0.09f;
            return new Rect(pad, bodyTop, outW - pad * 2f, outH - bodyTop - pad * 0.95f);
        }
    }

    private static Rect DrawTheme08JewelCase(
        CanvasDevice device, CanvasDrawingSession ds, int outW, int outH, double omega,
        ICanvasImage? art, Rect? artRect, bool isLive, LyricCardRenderOptions opt,
        ref Color ink, ref Color muted, Color[] swatches, bool tall, bool wide)
    {
        float minS = Math.Min(outW, outH);
        Color studioBg = Color.FromArgb(255, 22, 24, 30);
        ds.Clear(studioBg);
        using (var rim = new CanvasRadialGradientBrush(device, Color.FromArgb(46, swatches[1].R, swatches[1].G, swatches[1].B), Color.FromArgb(0, 22, 24, 30))
        {
            Center = new Vector2(outW * (wide ? 0.26f : 0.50f), outH * (wide ? 0.50f : 0.28f)),
            RadiusX = minS * 0.66f,
            RadiusY = minS * 0.66f,
        })
        {
            ds.FillRectangle(0, 0, outW, outH, rim);
        }
        if (opt.CustomTextColor == null)
        {
            ink = Color.FromArgb(255, 246, 248, 252);
            muted = Color.FromArgb(165, 205, 212, 226);
        }

        float pad = minS * 0.068f;
        if (wide)
        {
            float caseH = Math.Min(outH - pad * 2f, outW * 0.42f);
            float caseW = caseH * 1.13f; // Authentic 142mm x 125mm CD jewel case ratio!
            Rect caseRect = new Rect(pad, (outH - caseH) * 0.5f, caseW, caseH);
            DrawCdJewelCaseAssembly(device, ds, caseRect, art, artRect, omega, isLive, opt.Title, opt.Artist, swatches[1]);

            float rx = (float)caseRect.Right + pad * 0.72f;
            float rw = outW - rx - pad;
            DrawMinimalTrackMasthead(device, ds, new Rect(rx, caseRect.Y, rw, minS * 0.08f), null, opt, ink, muted, isLive);
            return new Rect(rx, caseRect.Y + minS * 0.105f, rw, caseH - minS * 0.13f);
        }
        else
        {
            float caseW = Math.Min(outW - pad * 2f, (tall ? outH * 0.38f : outH * 0.44f) * 1.13f);
            float caseH = caseW / 1.13f;
            Rect caseRect = new Rect((outW - caseW) * 0.5f, pad, caseW, caseH);
            DrawCdJewelCaseAssembly(device, ds, caseRect, art, artRect, omega, isLive, opt.Title, opt.Artist, swatches[1]);

            float lyTop = (float)caseRect.Bottom + pad * 0.55f;
            DrawMinimalTrackMasthead(device, ds, new Rect(pad, lyTop, outW - pad * 2f, minS * 0.075f), null, opt, ink, muted, isLive);
            float bodyY = lyTop + minS * 0.088f;
            return new Rect(pad, bodyY, outW - pad * 2f, outH - bodyY - pad * 0.9f);
        }
    }

    private static Rect DrawTheme09Darkroom120(
        CanvasDevice device, CanvasDrawingSession ds, int outW, int outH, double omega,
        ICanvasImage? art, Rect? artRect, bool isLive, LyricCardRenderOptions opt,
        ref Color ink, ref Color muted, bool tall, bool wide)
    {
        float minS = Math.Min(outW, outH);
        // Authentic warm cotton baryta darkroom contact sheet paper
        ds.Clear(Color.FromArgb(255, 248, 244, 236));
        if (opt.CustomTextColor == null)
        {
            ink = Color.FromArgb(255, 30, 27, 24);
            muted = Color.FromArgb(152, 86, 78, 68);
        }

        float pad = minS * 0.068f;
        if (wide)
        {
            float rebateSz = Math.Min(outH - pad * 2f, outW * 0.46f);
            Rect rebRect = new Rect(pad, (outH - rebateSz) * 0.5f, rebateSz, rebateSz);
            DrawHasselblad120Rebate(device, ds, rebRect, art, artRect, omega, isLive);

            float rx = (float)rebRect.Right + pad * 0.72f;
            float rw = outW - rx - pad;
            DrawEditorialSerifHeader(ds, new Rect(rx, rebRect.Y, rw, minS * 0.09f), opt, ink, muted);
            return new Rect(rx, rebRect.Y + minS * 0.115f, rw, rebateSz - minS * 0.15f);
        }
        else
        {
            float rebW = outW - pad * 2f;
            float rebH = tall ? Math.Min(rebW, outH * 0.45f) : Math.Min(rebW * 0.85f, outH * 0.46f);
            Rect rebRect = new Rect((outW - rebW) * 0.5f, pad * 0.9f, rebW, rebH);
            DrawHasselblad120Rebate(device, ds, rebRect, art, artRect, omega, isLive);

            float sigY = (float)rebRect.Bottom + pad * 0.42f;
            DrawEditorialSerifHeader(ds, new Rect(pad, sigY, outW - pad * 2f, minS * 0.082f), opt, ink, muted);
            float lyY = sigY + minS * 0.095f;
            return new Rect(pad, lyY, outW - pad * 2f, outH - lyY - pad * 0.95f);
        }
    }

    private static Rect DrawTheme10RecordReceipt(
        CanvasDevice device, CanvasDrawingSession ds, int outW, int outH, double omega,
        ICanvasImage? art, Rect? artRect, LyricCardRenderOptions opt,
        ref Color ink, ref Color muted, bool tall, bool wide)
    {
        float minS = Math.Min(outW, outH);
        ds.Clear(Color.FromArgb(255, 29, 30, 33)); // Dark desk backdrop under receipt paper

        float paperW = wide ? outW * 0.86f : outW * 0.88f;
        float paperH = outH * 0.90f;
        float px = (outW - paperW) * 0.5f;
        float py = (outH - paperH) * 0.5f;
        Color paperCol = Color.FromArgb(255, 247, 243, 232);
        Color receiptInk = opt.CustomTextColor ?? Color.FromArgb(255, 32, 31, 30);
        ink = receiptInk;
        muted = Color.FromArgb(158, receiptInk.R, receiptInk.G, receiptInk.B);

        DrawSerratedReceiptPaper(device, ds, new Rect(px, py, paperW, paperH), paperCol);

        float ip = minS * 0.055f;
        float cx = px + ip;
        float cw = paperW - ip * 2f;
        float curY = py + minS * 0.042f;

        DrawMonoText(ds, "AURADISC RECORD MART · TOKYO / SHIBUYA", new Rect(cx, curY, cw, minS * 0.032f), receiptInk, minS * 0.020f, bold: true, center: true);
        curY += minS * 0.036f;
        DrawMonoText(ds, $"DATE: {DateTime.Now:yyyy-MM-dd HH:mm}   REG #04   {opt.TimecodeLabel}", new Rect(cx, curY, cw, minS * 0.026f), muted, minS * 0.0155f, center: true);
        curY += minS * 0.034f;
        DrawDashedLine(ds, cx, curY, cx + cw, curY, muted, Math.Max(1f, minS * 0.0016f));
        curY += minS * 0.020f;

        if (wide)
        {
            float artSz = Math.Min(cw * 0.34f, paperH * 0.62f);
            DrawHalftoneReceiptArt(device, ds, art, artRect, new Rect(cx, curY, artSz, artSz), receiptInk, paperCol);
            float rx = cx + artSz + ip * 0.7f;
            float rw = cx + cw - rx;
            DrawMonoText(ds, $"ITEM: {opt.Title}\nARTIST: {opt.Artist}", new Rect(rx, curY, rw, minS * 0.068f), receiptInk, minS * 0.019f, bold: true);
            DrawVectorBarcode(ds, new Rect(cx, py + paperH - minS * 0.085f, artSz, minS * 0.042f), receiptInk);
            return new Rect(rx, curY + minS * 0.078f, rw, paperH - (curY - py) - minS * 0.14f);
        }
        else
        {
            float artH = tall ? paperH * 0.25f : paperH * 0.27f;
            DrawHalftoneReceiptArt(device, ds, art, artRect, new Rect(cx, curY, cw, artH), receiptInk, paperCol);
            curY += artH + minS * 0.018f;
            DrawMonoText(ds, $"TRACK: {opt.Title} — {opt.Artist}", new Rect(cx, curY, cw, minS * 0.032f), receiptInk, minS * 0.0185f, bold: true);
            curY += minS * 0.038f;
            DrawDashedLine(ds, cx, curY, cx + cw, curY, muted, Math.Max(1f, minS * 0.0015f));
            curY += minS * 0.018f;

            float footH = minS * 0.095f;
            float footY = py + paperH - footH;
            DrawDashedLine(ds, cx, footY, cx + cw, footY, muted, Math.Max(1f, minS * 0.0015f));
            if (!string.IsNullOrWhiteSpace(opt.QrUrl))
            {
                float qSz = footH * 0.74f;
                QrCodeVectorGenerator.DrawEditorialQr(device, ds, opt.QrUrl!, new Rect(cx + cw - qSz, footY + footH * 0.10f, qSz, qSz), receiptInk, null, roundDots: false);
                DrawVectorBarcode(ds, new Rect(cx, footY + footH * 0.16f, cw - qSz - ip * 0.5f, footH * 0.42f), receiptInk);
            }
            else
            {
                DrawVectorBarcode(ds, new Rect(cx + cw * 0.15f, footY + footH * 0.14f, cw * 0.70f, footH * 0.44f), receiptInk);
            }
            DrawMonoText(ds, "THANK YOU FOR LISTENING · KEEP THIS TICKET", new Rect(cx, footY + footH * 0.62f, cw * 0.78f, footH * 0.30f), muted, minS * 0.014f);

            return new Rect(cx, curY, cw, Math.Max(60f, footY - curY - minS * 0.016f));
        }
    }

    private static Rect DrawTheme11Risograph(
        CanvasDevice device, CanvasDrawingSession ds, int outW, int outH, double omega,
        ICanvasImage? art, Rect? artRect, LyricCardRenderOptions opt,
        ref Color ink, ref Color muted, Color[] swatches, bool tall, bool wide)
    {
        float minS = Math.Min(outW, outH);
        Color risoPaper = Color.FromArgb(255, 245, 239, 226); // Uncoated soy-ink zine stock
        ds.Clear(risoPaper);

        // Two bold Risograph spot inks derived from album palette (e.g. Cobalt Blue + Fluorescent Coral)
        Color inkA = BoostRisographInk(swatches[0], dark: true);
        Color inkB = BoostRisographInk(swatches[1], dark: false);
        if (opt.CustomTextColor == null)
        {
            ink = inkA;
            muted = Color.FromArgb(185, inkB.R, inkB.G, inkB.B);
        }

        float m = minS * 0.062f;
        float misReg = Math.Max(2f, minS * 0.0042f); // Deliberate 2px screenprint misregistration!
        ds.DrawRectangle(m + misReg, m + misReg, outW - m * 2, outH - m * 2, Color.FromArgb(145, inkB.R, inkB.G, inkB.B), Math.Max(1.5f, minS * 0.0025f));
        ds.DrawRectangle(m, m, outW - m * 2, outH - m * 2, inkA, Math.Max(1.5f, minS * 0.0025f));

        float inner = m + minS * 0.036f;
        DrawMonoText(ds, $"RISOGRAPH EDITION 2-COLOR  ·  {ToHex(inkA)} + {ToHex(inkB)}", new Rect(inner, inner, outW - inner * 2, minS * 0.032f), muted, minS * 0.0155f, bold: true);

        if (wide)
        {
            float aw = (outW - inner * 2) * 0.42f;
            Rect aBox = new Rect(inner, inner + minS * 0.044f, aw, outH - inner * 2 - minS * 0.055f);
            DrawRisographDuotoneArt(device, ds, art, artRect, aBox, inkA, inkB, risoPaper, misReg);

            float rx = (float)aBox.Right + minS * 0.052f;
            float rw = outW - rx - inner;
            DrawMinimalTrackMasthead(device, ds, new Rect(rx, aBox.Y, rw, minS * 0.08f), null, opt, ink, muted, false);
            return new Rect(rx, aBox.Y + minS * 0.10f, rw, aBox.Height - minS * 0.12f);
        }
        else
        {
            float aw = outW - inner * 2;
            float ah = tall ? outH * 0.37f : outH * 0.40f;
            Rect aBox = new Rect(inner, inner + minS * 0.042f, aw, ah);
            DrawRisographDuotoneArt(device, ds, art, artRect, aBox, inkA, inkB, risoPaper, misReg);

            float hy = (float)aBox.Bottom + minS * 0.028f;
            DrawMinimalTrackMasthead(device, ds, new Rect(inner, hy, aw, minS * 0.075f), null, opt, ink, muted, false);
            float ly = hy + minS * 0.088f;
            return new Rect(inner, ly, aw, outH - inner - ly - minS * 0.03f);
        }
    }

    private static Rect DrawTheme12LinenFoil(
        CanvasDevice device, CanvasDrawingSession ds, int outW, int outH, double omega,
        ICanvasImage? art, Rect? artRect, bool isLive, LyricCardRenderOptions opt,
        ref Color ink, ref Color muted, bool tall, bool wide)
    {
        float minS = Math.Min(outW, outH);
        Color linenBg = DarkenColor(opt.Palette.AmbientTopLeft, 0.16f);
        ds.Clear(linenBg);

        Color champagne = Color.FromArgb(232, 218, 192, 142);
        Color champagneDim = Color.FromArgb(115, 218, 192, 142);
        if (opt.CustomTextColor == null)
        {
            ink = Color.FromArgb(255, 244, 238, 224);
            muted = champagne;
        }

        float m = minS * 0.048f;
        float gap = minS * 0.010f;
        ds.DrawRectangle(m, m, outW - m * 2, outH - m * 2, champagne, Math.Max(1.2f, minS * 0.0020f));
        ds.DrawRectangle(m + gap, m + gap, outW - (m + gap) * 2, outH - (m + gap) * 2, champagneDim, Math.Max(1.0f, minS * 0.0012f));

        float inner = m + minS * 0.045f;
        DrawMonoText(ds, "COLLECTOR'S LINEN BOXSET  ·  GOLD FOIL STAMPED", new Rect(inner, inner * 0.86f, outW - inner * 2, minS * 0.032f), champagne, minS * 0.015f, center: true);

        if (wide)
        {
            float sq = Math.Min(outH - inner * 2.4f, outW * 0.39f);
            Rect aBox = new Rect(inner, (outH - sq) * 0.5f + minS * 0.01f, sq, sq);
            DrawFramedArtwork(device, ds, art, artRect, aBox, 2f, omega, isLive, shadowAlpha: 110);
            ds.DrawRectangle(new Rect(aBox.X - 3, aBox.Y - 3, aBox.Width + 6, aBox.Height + 6), champagne, Math.Max(1.2f, minS * 0.002f));

            float rx = (float)aBox.Right + minS * 0.055f;
            float rw = outW - rx - inner;
            DrawEditorialSerifHeader(ds, new Rect(rx, aBox.Y, rw, minS * 0.09f), opt, ink, champagne);
            return new Rect(rx, aBox.Y + minS * 0.11f, rw, sq - minS * 0.13f);
        }
        else
        {
            float sq = Math.Min(outW - inner * 2.4f, tall ? outH * 0.36f : outH * 0.40f);
            Rect aBox = new Rect((outW - sq) * 0.5f, inner + minS * 0.028f, sq, sq);
            DrawFramedArtwork(device, ds, art, artRect, aBox, 2f, omega, isLive, shadowAlpha: 110);
            ds.DrawRectangle(new Rect(aBox.X - 3, aBox.Y - 3, aBox.Width + 6, aBox.Height + 6), champagne, Math.Max(1.2f, minS * 0.002f));

            float hy = (float)aBox.Bottom + minS * 0.032f;
            DrawEditorialSerifHeader(ds, new Rect(inner, hy, outW - inner * 2, minS * 0.082f), opt, ink, champagne);
            float ly = hy + minS * 0.095f;
            return new Rect(inner, ly, outW - inner * 2, outH - inner - ly - minS * 0.025f);
        }
    }

    // =========================================================================
    // 6 SINGLE SONG SHARE STYLES + SEALED GIFT CAPSULE INVITATION
    // =========================================================================

    private static void DrawSongStyle0ObiVinyl(
        CanvasDevice device, CanvasDrawingSession ds, int outW, int outH, double phase, double omega,
        ICanvasImage? art, Rect? artRect, CanvasBitmap? staticCover, bool isLive, SongCardRenderOptions opt, Color[] swatches)
    {
        float minS = Math.Min(outW, outH);
        Color baseDark = DarkenColor(swatches[0], 0.18f);
        ds.Clear(baseDark);
        using (var spot = new CanvasRadialGradientBrush(device, Color.FromArgb(58, swatches[1].R, swatches[1].G, swatches[1].B), Color.FromArgb(0, baseDark.R, baseDark.G, baseDark.B))
        {
            Center = new Vector2(outW * 0.45f, outH * 0.30f),
            RadiusX = minS * 0.65f,
            RadiusY = minS * 0.65f,
        })
        {
            ds.FillRectangle(0, 0, outW, outH, spot);
        }
        Color ink = Color.FromArgb(255, 246, 243, 236);
        Color muted = Color.FromArgb(168, 220, 214, 202);
        float pad = minS * 0.072f;
        float vinylAngle = (float)(phase * Math.PI * 2.0);

        float sleeveSz = Math.Min(outW * 0.64f, outH * 0.48f);
        float sx = pad;
        float sy = pad * 1.25f;
        float discR = sleeveSz * 0.47f;
        ExtendedThemesEngine.DrawMeltedCoverCdDisc(device, ds, new Vector2(sx + sleeveSz * 0.88f, sy + sleeveSz * 0.5f), discR, vinylAngle, art ?? staticCover, artRect, swatches[1]);
        DrawRecordSleeveWithTokyoObi(device, ds, new Rect(sx, sy, sleeveSz, sleeveSz), art, artRect, omega, isLive, opt.Title, opt.Artist, swatches[1]);

        DrawMonoText(ds, $"FIRST PRESSING ARCHIVE  ·  {(isLive ? "LIVE MOTION SLEEVE" : "LOSSLESS EDITION")}", new Rect(pad, pad * 0.52f, outW - pad * 2, minS * 0.032f), muted, minS * 0.016f);

        float infoY = sy + sleeveSz + pad * 0.72f;
        DrawSongMetadataAndNoteBlock(device, ds, new Rect(pad, infoY, outW - pad * 2, outH - infoY - pad), opt, ink, muted, swatches[1], isDarkCard: true);
    }

    private static void DrawSongStyle1LiveApplePlayer(
        CanvasDevice device, CanvasDrawingSession ds, int outW, int outH, double omega,
        ICanvasImage? art, Rect? artRect, bool isLive, SongCardRenderOptions opt, Color[] swatches)
    {
        float minS = Math.Min(outW, outH);
        Color baseBg = DarkenColor(opt.Palette.AmbientBottomRight, 0.22f);
        ds.Clear(baseBg);

        if (art != null && artRect is { } src)
        {
            DrawUniformToFill(ds, art, src, new Rect(0, 0, outW, outH), 1.0f, isLive ? 0f : (float)(0.022 * Math.Sin(omega)));
            using var botVignette = new CanvasLinearGradientBrush(device, Color.FromArgb(10, 0, 0, 0), Color.FromArgb(185, 8, 10, 16))
            {
                StartPoint = new Vector2(0, outH * 0.45f),
                EndPoint = new Vector2(0, outH),
            };
            ds.FillRectangle(0, 0, outW, outH, botVignette);
        }

        // Floating refractive Liquid Glass Mini-Player Card at bottom!
        float pad = minS * 0.065f;
        float cardH = Math.Clamp(outH * 0.30f, minS * 0.28f, outH * 0.38f);
        Rect playerRect = new Rect(pad, outH - pad - cardH, outW - pad * 2f, cardH);
        DrawRefractiveGlassPlaque(device, ds, playerRect, art, artRect, outW, outH, minS * 0.042f);

        Color ink = Color.FromArgb(255, 250, 251, 255);
        Color muted = Color.FromArgb(178, 232, 236, 246);
        float ip = minS * 0.042f;
        float qrReserve = !string.IsNullOrWhiteSpace(opt.QrUrl) ? minS * 0.135f : 0f;
        float textW = (float)playerRect.Width - ip * 2f - qrReserve;

        using (var tFmt = new CanvasTextFormat { FontFamily = "Microsoft YaHei UI", FontSize = minS * 0.044f, FontWeight = FontWeights.Bold, WordWrapping = CanvasWordWrapping.NoWrap, TrimmingGranularity = CanvasTextTrimmingGranularity.Character, TrimmingSign = CanvasTrimmingSign.Ellipsis })
        using (var aFmt = new CanvasTextFormat { FontFamily = "Microsoft YaHei UI", FontSize = minS * 0.026f, WordWrapping = CanvasWordWrapping.NoWrap, TrimmingGranularity = CanvasTextTrimmingGranularity.Character, TrimmingSign = CanvasTrimmingSign.Ellipsis })
        {
            ds.DrawText(opt.Title, new Rect(playerRect.X + ip, playerRect.Y + ip * 0.85, textW, minS * 0.06f), ink, tFmt);
            string sub = string.IsNullOrWhiteSpace(opt.Album) ? opt.Artist : $"{opt.Artist} — {opt.Album}";
            ds.DrawText(sub, new Rect(playerRect.X + ip, playerRect.Y + ip * 0.85 + minS * 0.058f, textW, minS * 0.04f), muted, aFmt);
        }

        double frac = opt.DurationSec > 1 ? Math.Clamp(opt.PositionSec / opt.DurationSec, 0.08, 0.92) : 0.38;
        string timeStr = $"{FormatTime(opt.PositionSec)} / {FormatTime(opt.DurationSec)}   ·   {(isLive ? "APPLE MOTION" : "LOSSLESS")}";
        DrawProgressScrubber(ds, new Rect(playerRect.X + ip, playerRect.Y + playerRect.Height * 0.54, textW, minS * 0.032f), frac, timeStr, ink, muted);

        if (!string.IsNullOrWhiteSpace(opt.ListenerNote))
        {
            using var nFmt = new CanvasTextFormat { FontFamily = "Microsoft YaHei UI", FontSize = minS * 0.024f, WordWrapping = CanvasWordWrapping.Wrap, TrimmingGranularity = CanvasTextTrimmingGranularity.Character, TrimmingSign = CanvasTrimmingSign.Ellipsis };
            ds.DrawText($"“{opt.ListenerNote.Trim()}”", new Rect(playerRect.X + ip, playerRect.Y + playerRect.Height * 0.72, textW, playerRect.Height * 0.22), ink, nFmt);
        }

        if (!string.IsNullOrWhiteSpace(opt.QrUrl))
        {
            float qSz = minS * 0.115f;
            QrCodeVectorGenerator.DrawEditorialQr(device, ds, opt.QrUrl!,
                new Rect(playerRect.Right - ip - qSz, playerRect.Y + (playerRect.Height - qSz) * 0.5, qSz, qSz),
                ink, Color.FromArgb(95, 10, 14, 24), roundDots: true);
        }
    }

    private static void DrawSongStyle2SwissPantone(
        CanvasDevice device, CanvasDrawingSession ds, int outW, int outH, double omega,
        ICanvasImage? art, Rect? artRect, bool isLive, SongCardRenderOptions opt, Color[] swatches)
    {
        float minS = Math.Min(outW, outH);
        ds.Clear(Color.FromArgb(255, 244, 241, 234));
        Color ink = Color.FromArgb(255, 22, 23, 26);
        Color muted = Color.FromArgb(148, 42, 44, 48);
        Color rule = Color.FromArgb(55, 22, 23, 26);

        float pad = minS * 0.068f;
        DrawCropMarks(ds, new Rect(pad * 0.65f, pad * 0.65f, outW - pad * 1.3f, outH - pad * 1.3f), minS * 0.02f, muted, 1.2f);
        DrawMonoText(ds, "SWISS DISCOGRAPHY SPECIFICATION  ·  AURADISC STUDIO", new Rect(pad, pad, outW - pad * 2, minS * 0.03f), muted, minS * 0.0155f);

        float artSz = Math.Min(outW - pad * 2f, outH * 0.46f);
        Rect aBox = new Rect(pad, pad + minS * 0.042f, outW - pad * 2f, artSz);
        DrawFramedArtwork(device, ds, art, artRect, aBox, 0f, omega, isLive, shadowAlpha: 25);

        Rect swBox = new Rect(pad, aBox.Bottom + minS * 0.018f, outW - pad * 2f, minS * 0.072f);
        DrawPantoneProofStrip(ds, swBox, swatches, ink, muted);

        float infoY = (float)swBox.Bottom + minS * 0.026f;
        ds.DrawLine(pad, infoY, outW - pad, infoY, rule, 1f);
        DrawSongMetadataAndNoteBlock(device, ds, new Rect(pad, infoY + minS * 0.02f, outW - pad * 2, outH - infoY - pad - minS * 0.02f), opt, ink, muted, swatches[1], isDarkCard: false);
    }

    private static void DrawSongStyle3JewelCase(
        CanvasDevice device, CanvasDrawingSession ds, int outW, int outH, double omega,
        ICanvasImage? art, Rect? artRect, bool isLive, SongCardRenderOptions opt, Color[] swatches)
    {
        float minS = Math.Min(outW, outH);
        ds.Clear(Color.FromArgb(255, 20, 22, 28));
        using (var rim = new CanvasRadialGradientBrush(device, Color.FromArgb(48, swatches[1].R, swatches[1].G, swatches[1].B), Color.FromArgb(0, 20, 22, 28))
        {
            Center = new Vector2(outW * 0.50f, outH * 0.32f),
            RadiusX = minS * 0.64f,
            RadiusY = minS * 0.64f,
        })
        {
            ds.FillRectangle(0, 0, outW, outH, rim);
        }
        Color ink = Color.FromArgb(255, 246, 248, 252);
        Color muted = Color.FromArgb(165, 200, 208, 222);

        float pad = minS * 0.072f;
        float caseW = Math.Min(outW - pad * 2f, outH * 0.48f * 1.13f);
        float caseH = caseW / 1.13f;
        Rect cBox = new Rect((outW - caseW) * 0.5f, pad * 1.2f, caseW, caseH);
        DrawCdJewelCaseAssembly(device, ds, cBox, art, artRect, omega, isLive, opt.Title, opt.Artist, swatches[1]);

        float infoY = (float)cBox.Bottom + pad * 0.72f;
        DrawSongMetadataAndNoteBlock(device, ds, new Rect(pad, infoY, outW - pad * 2, outH - infoY - pad), opt, ink, muted, swatches[1], isDarkCard: true);
    }

    private static void DrawSongStyle4TowerReceipt(
        CanvasDevice device, CanvasDrawingSession ds, int outW, int outH, double omega,
        ICanvasImage? art, Rect? artRect, SongCardRenderOptions opt)
    {
        float minS = Math.Min(outW, outH);
        ds.Clear(Color.FromArgb(255, 28, 29, 32));
        float pw = outW * 0.86f, ph = outH * 0.90f;
        float px = (outW - pw) * 0.5f, py = (outH - ph) * 0.5f;
        Color paper = Color.FromArgb(255, 247, 243, 232);
        Color ink = Color.FromArgb(255, 30, 29, 28);
        Color muted = Color.FromArgb(155, 58, 55, 50);

        DrawSerratedReceiptPaper(device, ds, new Rect(px, py, pw, ph), paper);
        float ip = minS * 0.058f;
        float cx = px + ip, cw = pw - ip * 2f, y = py + minS * 0.048f;

        DrawMonoText(ds, "AURADISC LISTENING VOUCHER", new Rect(cx, y, cw, minS * 0.034f), ink, minS * 0.022f, bold: true, center: true);
        y += minS * 0.042f;
        DrawDashedLine(ds, cx, y, cx + cw, y, muted, 1.2f);
        y += minS * 0.025f;

        float artH = ph * 0.38f;
        DrawHalftoneReceiptArt(device, ds, art, artRect, new Rect(cx, y, cw, artH), ink, paper);
        y += artH + minS * 0.028f;

        DrawSongMetadataAndNoteBlock(device, ds, new Rect(cx, y, cw, py + ph - y - minS * 0.05f), opt, ink, muted, ink, isDarkCard: false, monoReceipt: true);
    }

    private static void DrawSongStyle5GalleryMat(
        CanvasDevice device, CanvasDrawingSession ds, int outW, int outH, double omega,
        ICanvasImage? art, Rect? artRect, bool isLive, SongCardRenderOptions opt, Color[] swatches)
    {
        float minS = Math.Min(outW, outH);
        ds.Clear(Color.FromArgb(255, 247, 245, 239)); // 300g museum mat board
        Color ink = Color.FromArgb(255, 26, 25, 24);
        Color muted = Color.FromArgb(145, 76, 72, 66);

        float pad = minS * 0.095f;
        float sq = Math.Min(outW - pad * 2.2f, outH * 0.46f);
        Rect aBox = new Rect((outW - sq) * 0.5f, pad * 1.15f, sq, sq);

        // Proportioned beveled gallery mat window + archival hairline + deep natural shadow
        float bev = Math.Max(4f, minS * 0.008f);
        ds.FillRectangle(new Rect(aBox.X - bev, aBox.Y - bev, aBox.Width + bev * 2, aBox.Height + bev * 2), Color.FromArgb(255, 232, 227, 217));
        ds.DrawRectangle(new Rect(aBox.X - bev, aBox.Y - bev, aBox.Width + bev * 2, aBox.Height + bev * 2), Color.FromArgb(70, 80, 74, 66), Math.Max(1f, minS * 0.0014f));
        DrawFramedArtwork(device, ds, art, artRect, aBox, 0f, omega, isLive, shadowAlpha: 72);

        float infoY = (float)aBox.Bottom + pad * 0.72f;
        DrawSongMetadataAndNoteBlock(device, ds, new Rect(pad, infoY, outW - pad * 2, outH - infoY - pad * 0.85f), opt, ink, muted, swatches[1], isDarkCard: false);
    }

    private static void DrawGiftCapsuleInvitationCard(
        CanvasDevice device, CanvasDrawingSession ds, int outW, int outH, double phase, double omega,
        ICanvasImage? art, Rect? artRect, bool isLive, SongCardRenderOptions opt, Color[] swatches)
    {
        float minS = Math.Min(outW, outH);
        Color velvet = DarkenColor(swatches[0], 0.15f);
        ds.Clear(velvet);

        Color gold = Color.FromArgb(240, 224, 198, 148);
        Color goldSoft = Color.FromArgb(120, 224, 198, 148);
        Color cream = Color.FromArgb(255, 248, 243, 232);

        float m = minS * 0.048f;
        ds.DrawRectangle(m, m, outW - m * 2, outH - m * 2, gold, Math.Max(1.4f, minS * 0.0022f));
        ds.DrawRectangle(m + minS * 0.011f, m + minS * 0.011f, outW - (m + minS * 0.011f) * 2, outH - (m + minS * 0.011f) * 2, goldSoft, 1f);

        float inner = m + minS * 0.048f;
        string giftCode = string.IsNullOrWhiteSpace(opt.GiftId) ? "UNSEALED DRAFT" : $"GIFT CAPSULE #{opt.GiftId}";
        DrawMonoText(ds, $"AURADISC MUSICAL GIFT INVITATION  ·  {giftCode}", new Rect(inner, inner * 0.88f, outW - inner * 2, minS * 0.032f), gold, minS * 0.016f, bold: true, center: true);

        float sq = Math.Min(outW - inner * 2.4f, outH * 0.42f);
        Rect aBox = new Rect((outW - sq) * 0.5f, inner + minS * 0.042f, sq, sq);
        DrawFramedArtwork(device, ds, art, artRect, aBox, 2f, omega, isLive, shadowAlpha: 120);
        ds.DrawRectangle(new Rect(aBox.X - 4, aBox.Y - 4, aBox.Width + 8, aBox.Height + 8), gold, Math.Max(1.2f, minS * 0.002f));

        // Wax Seal Emblem overlapping bottom-right of cover frame!
        float sealR = minS * 0.046f;
        Vector2 sealC = new Vector2((float)aBox.Right - sealR * 0.35f, (float)aBox.Bottom - sealR * 0.25f);
        ds.FillCircle(sealC, sealR * 1.08f, Color.FromArgb(90, 0, 0, 0));
        ds.FillCircle(sealC, sealR, Color.FromArgb(255, 146, 34, 38));
        ds.DrawCircle(sealC, sealR * 0.78f, gold, Math.Max(1.2f, minS * 0.002f));
        DrawMonoText(ds, "SEAL", new Rect(sealC.X - sealR, sealC.Y - sealR * 0.28f, sealR * 2, sealR * 0.56f), gold, sealR * 0.42f, bold: true, center: true);

        float ty = (float)aBox.Bottom + minS * 0.045f;
        DrawSongMetadataAndNoteBlock(device, ds, new Rect(inner, ty, outW - inner * 2, outH - inner - ty), opt, cream, gold, gold, isDarkCard: true);
    }

    // =========================================================================
    // CURATED PHYSICAL PACKAGING & TYPOGRAPHIC PRIMITIVES
    // =========================================================================

    private static void DrawCuratedLyricsBlock(
        CanvasDevice device, CanvasDrawingSession ds, Rect box, int outW, int outH,
        double phase, LyricCardRenderOptions opt, Color ink, Color muted)
    {
        if (box.Width < 40 || box.Height < 30) return;
        float minS = Math.Min(outW, outH);

        var rawLines = opt.LyricLines.Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Trim()).ToList();
        if (rawLines.Count == 0) rawLines.Add("在音乐流动的缝隙里，与此刻重逢");

        float baseScale = opt.SizeIndex switch
        {
            0 => 0.035f,
            2 => 0.052f,
            3 => 0.062f,
            _ => 0.043f,
        };
        float fontPx = minS * baseScale;
        float minFontPx = Math.Max(11f, minS * 0.022f);

        var hAlign = opt.AlignIndex switch
        {
            1 => CanvasHorizontalAlignment.Center,
            2 => CanvasHorizontalAlignment.Right,
            3 => CanvasHorizontalAlignment.Justified,
            _ => CanvasHorizontalAlignment.Left,
        };

        bool indexedLines = opt.ThemeIndex == 4; // Editorial Monograph adds 01 / 02 micro-indices
        int focusIdx = opt.FxIndex == 6
            ? Math.Clamp((int)Math.Floor(phase * rawLines.Count), 0, rawLines.Count - 1)
            : (rawLines.Count >= 3 ? 1 : 0);

        // Auto-fit multi-line stack cleanly inside `box` with zero clipping
        List<(CanvasTextLayout Layout, int LineIdx, float Height)>? built = null;
        for (int attempt = 0; attempt < 9; attempt++)
        {
            var trial = new List<(CanvasTextLayout Layout, int LineIdx, float Height)>(rawLines.Count);
            float totalH = 0f;
            float gap = fontPx * 0.36f;

            for (int i = 0; i < rawLines.Count; i++)
            {
                bool isHero = !opt.HierarchicalFocus || rawLines.Count == 1 || i == focusIdx;
                bool isTranslationSub = i > 0 && HasCjk(rawLines[i]) != HasCjk(rawLines[0]) && rawLines.Count <= 4;
                float lineSize = isTranslationSub ? fontPx * 0.68f : (isHero ? fontPx : fontPx * 0.86f);

                using var fmt = new CanvasTextFormat
                {
                    FontFamily = opt.FontFamily,
                    FontSize = lineSize,
                    FontWeight = isHero && !isTranslationSub ? FontWeights.Bold : FontWeights.Normal,
                    WordWrapping = CanvasWordWrapping.Wrap,
                    HorizontalAlignment = hAlign,
                    LineSpacingMode = CanvasLineSpacingMode.Uniform,
                    LineSpacing = lineSize * 1.28f,
                    LineSpacingBaseline = lineSize * 1.02f,
                };
                float availW = indexedLines ? Math.Max(40f, (float)box.Width - minS * 0.048f) : (float)box.Width;
                var tl = new CanvasTextLayout(device, rawLines[i], fmt, availW, (float)box.Height);
                float lh = (float)tl.LayoutBounds.Height;
                trial.Add((tl, i, lh));
                totalH += lh + (i < rawLines.Count - 1 ? gap : 0f);
            }

            if (totalH <= box.Height * 0.96f || fontPx <= minFontPx)
            {
                built = trial;
                break;
            }
            foreach (var item in trial) item.Layout.Dispose();
            fontPx = Math.Max(minFontPx, fontPx * 0.88f);
        }

        if (built == null) return;
        try
        {
            float gap = fontPx * 0.36f;
            float contentH = built.Sum(b => b.Height) + Math.Max(0, built.Count - 1) * gap;
            float curY = (float)box.Y + Math.Max(0f, ((float)box.Height - contentH) * 0.45f);

            foreach (var (tl, idx, lh) in built)
            {
                float drawX = indexedLines ? (float)box.X + minS * 0.048f : (float)box.X;
                Color lineCol;
                if (opt.FxIndex == 6 && rawLines.Count > 1)
                {
                    // Kinetic Lyric Focus: smooth cosine distance falloff around active sung line!
                    double linePos = phase * rawLines.Count;
                    double dist = Math.Abs(linePos - (idx + 0.5));
                    dist = Math.Min(dist, rawLines.Count - dist);
                    double focus = Math.Clamp(1.0 - dist * 0.72, 0.32, 1.0);
                    byte a = (byte)Math.Round(ink.A * focus);
                    lineCol = Color.FromArgb(a, ink.R, ink.G, ink.B);
                }
                else
                {
                    bool isHero = !opt.HierarchicalFocus || rawLines.Count == 1 || idx == focusIdx;
                    lineCol = isHero ? ink : Color.FromArgb((byte)Math.Clamp((int)(ink.A * 0.62), 95, 210), ink.R, ink.G, ink.B);
                }

                if (indexedLines)
                {
                    DrawMonoText(ds, $"{idx + 1:00}", new Rect(box.X, curY + lh * 0.14f, minS * 0.042f, minS * 0.03f), muted, Math.Max(9f, minS * 0.016f));
                }

                ds.DrawTextLayout(tl, drawX, curY, lineCol);
                curY += lh + gap;
            }
        }
        finally
        {
            foreach (var item in built) item.Layout.Dispose();
        }
    }

    private static void DrawSongMetadataAndNoteBlock(
        CanvasDevice device, CanvasDrawingSession ds, Rect box, SongCardRenderOptions opt,
        Color ink, Color muted, Color accent, bool isDarkCard, bool monoReceipt = false)
    {
        float minS = (float)Math.Min(box.Width * 1.15, box.Height * 2.4);
        float qrSz = !string.IsNullOrWhiteSpace(opt.QrUrl) ? Math.Clamp((float)Math.Min(box.Width * 0.24, box.Height * 0.68), 52f, 260f) : 0f;
        float textW = qrSz > 0 ? Math.Max(80f, (float)box.Width - qrSz - minS * 0.05f) : (float)box.Width;

        string mainFont = monoReceipt ? "Consolas" : "Microsoft YaHei UI";
        using (var tFmt = new CanvasTextFormat
        {
            FontFamily = mainFont,
            FontSize = Math.Clamp(minS * 0.088f, 14f, 96f),
            FontWeight = FontWeights.Bold,
            WordWrapping = CanvasWordWrapping.Wrap,
            TrimmingGranularity = CanvasTextTrimmingGranularity.Character,
            TrimmingSign = CanvasTrimmingSign.Ellipsis,
        })
        using (var aFmt = new CanvasTextFormat
        {
            FontFamily = mainFont,
            FontSize = Math.Clamp(minS * 0.044f, 10.5f, 48f),
            WordWrapping = CanvasWordWrapping.Wrap,
            TrimmingGranularity = CanvasTextTrimmingGranularity.Character,
            TrimmingSign = CanvasTrimmingSign.Ellipsis,
        })
        {
            float titleH = Math.Min((float)box.Height * 0.34f, minS * 0.20f);
            ds.DrawText(opt.Title, new Rect(box.X, box.Y, textW, titleH), ink, tFmt);

            float subY = (float)box.Y + titleH * 0.84f;
            string sub = string.IsNullOrWhiteSpace(opt.Album) ? opt.Artist : $"{opt.Artist} · 《{opt.Album}》";
            ds.DrawText(sub, new Rect(box.X, subY, textW, minS * 0.11f), muted, aFmt);

            float noteY = subY + minS * 0.105f;
            string note = opt.ListenerNote?.Trim() ?? "";
            if (!string.IsNullOrWhiteSpace(note))
            {
                float barW = Math.Max(2f, minS * 0.008f);
                float availNoteH = Math.Max(28f, (float)(box.Bottom - noteY - minS * 0.06f));
                ds.FillRectangle((float)box.X, noteY + 4f, barW, Math.Min(availNoteH * 0.78f, minS * 0.16f), accent);
                using var nFmt = new CanvasTextFormat
                {
                    FontFamily = opt.IsGiftCapsule ? "KaiTi" : mainFont,
                    FontSize = Math.Clamp(minS * 0.044f, 10.5f, 46f),
                    WordWrapping = CanvasWordWrapping.Wrap,
                    TrimmingGranularity = CanvasTextTrimmingGranularity.Character,
                    TrimmingSign = CanvasTrimmingSign.Ellipsis,
                };
                string signed = opt.IsGiftCapsule && !string.IsNullOrWhiteSpace(opt.GiftSender)
                    ? $"{note}\n— {opt.GiftSender}"
                    : note;
                ds.DrawText(signed, new Rect(box.X + barW + minS * 0.028f, noteY, textW - barW - minS * 0.028f, availNoteH), ink, nFmt);
            }
            else
            {
                DrawMonoText(ds, $"HI-RES STEREO  ·  {FormatTime(opt.DurationSec)}",
                    new Rect(box.X, noteY + minS * 0.012f, textW, minS * 0.05f), muted, Math.Clamp(minS * 0.030f, 8.5f, 32f));
            }
        }

        if (qrSz > 0 && !string.IsNullOrWhiteSpace(opt.QrUrl))
        {
            float qx = (float)box.Right - qrSz;
            float qy = (float)box.Bottom - qrSz - minS * 0.036f;
            Color? plate = monoReceipt ? null : (isDarkCard ? Color.FromArgb(135, 10, 12, 18) : Color.FromArgb(215, 252, 250, 244));
            QrCodeVectorGenerator.DrawEditorialQr(device, ds, opt.QrUrl!, new Rect(qx, qy, qrSz, qrSz), ink, plate, roundDots: !monoReceipt);
            DrawMonoText(ds, opt.QrPlatformLabel, new Rect(qx - 10, qy + qrSz + 3, qrSz + 20, minS * 0.036f), muted, Math.Clamp(minS * 0.025f, 7.5f, 26f), center: true);
        }
    }

    private static void DrawAnisotropicVinylDisc(
        CanvasDevice device, CanvasDrawingSession ds, Vector2 center, float radius, float angleRad,
        CanvasBitmap? labelCover, Color fallbackAccent)
    {
        // Soft natural contact shadow
        ds.FillCircle(center.X + radius * 0.03f, center.Y + radius * 0.05f, radius * 1.02f, Color.FromArgb(110, 0, 0, 0));

        // Deep polyvinyl chloride disc body
        ds.FillCircle(center, radius, Color.FromArgb(255, 14, 14, 17));

        // Realistic dual-cone anisotropic specular butterfly sheen across grooves!
        using (var discClip = CanvasGeometry.CreateCircle(device, center, radius * 0.985f))
        using (ds.CreateLayer(1.0f, discClip))
        {
            for (int cone = 0; cone < 2; cone++)
            {
                float baseAng = -0.62f + cone * MathF.PI;
                using var pb = new CanvasPathBuilder(device);
                pb.BeginFigure(center);
                pb.AddLine(center + new Vector2(MathF.Cos(baseAng - 0.28f), MathF.Sin(baseAng - 0.28f)) * radius * 1.15f);
                pb.AddLine(center + new Vector2(MathF.Cos(baseAng + 0.28f), MathF.Sin(baseAng + 0.28f)) * radius * 1.15f);
                pb.EndFigure(CanvasFigureLoop.Closed);
                using var wedge = CanvasGeometry.CreatePath(pb);
                ds.FillGeometry(wedge, Color.FromArgb(28, 255, 252, 245));
            }
        }

        // Fine concentric micro-grooves + track band gaps + dead-wax runout
        float thin = Math.Max(0.8f, radius * 0.0045f);
        float[] grooveRings = { 0.96f, 0.91f, 0.86f, 0.79f, 0.74f, 0.67f, 0.61f, 0.54f, 0.46f };
        foreach (float f in grooveRings)
        {
            ds.DrawCircle(center, radius * f, Color.FromArgb(f == 0.79f || f == 0.61f ? (byte)42 : (byte)22, 255, 255, 255), thin);
        }

        // Rotating center paper label (35% radius)
        float lblR = radius * 0.35f;
        ds.FillCircle(center, lblR, fallbackAccent);
        if (labelCover != null)
        {
            using var lblGeom = CanvasGeometry.CreateCircle(device, center, lblR * 0.96f);
            using (ds.CreateLayer(1.0f, lblGeom))
            {
                var prev = ds.Transform;
                ds.Transform = Matrix3x2.CreateRotation(angleRad, center) * prev;
                ds.DrawImage(labelCover, new Rect(center.X - lblR, center.Y - lblR, lblR * 2, lblR * 2),
                    new Rect(0, 0, labelCover.SizeInPixels.Width, labelCover.SizeInPixels.Height));
                ds.Transform = prev;
            }
        }
        ds.DrawCircle(center, lblR, Color.FromArgb(145, 232, 212, 168), thin * 1.6f);

        // Center spindle hole
        ds.FillCircle(center, radius * 0.048f, Color.FromArgb(255, 18, 18, 22));
        ds.DrawCircle(center, radius * 0.048f, Color.FromArgb(140, 255, 255, 255), thin);
    }

    private static void DrawRecordSleeveWithTokyoObi(
        CanvasDevice device, CanvasDrawingSession ds, Rect sleeveRect,
        ICanvasImage? art, Rect? artRect, double omega, bool isLive,
        string title, string artist, Color accent)
    {
        // Cardboard sleeve drop shadow + crisp artwork
        DrawFramedArtwork(device, ds, art, artRect, sleeveRect, 2f, omega, isLive, shadowAlpha: 125);

        // Subtle physical ring-wear impression on sleeve cardboard
        float cx = (float)(sleeveRect.X + sleeveRect.Width * 0.5), cy = (float)(sleeveRect.Y + sleeveRect.Height * 0.5);
        ds.DrawCircle(cx, cy, (float)sleeveRect.Width * 0.46f, Color.FromArgb(18, 255, 255, 255), Math.Max(1.5f, (float)sleeveRect.Width * 0.008f));

        // Authentic Japanese OBI Paper Spine Wrap (帯) covering left 19% of the jacket
        float obiW = (float)sleeveRect.Width * 0.195f;
        float ox = (float)sleeveRect.X + (float)sleeveRect.Width * 0.045f;
        Rect obiRect = new Rect(ox, sleeveRect.Y - 1, obiW, sleeveRect.Height + 2);

        ds.FillRectangle(new Rect(obiRect.X + 3, obiRect.Y + 2, obiRect.Width, obiRect.Height), Color.FromArgb(88, 0, 0, 0));
        ds.FillRectangle(obiRect, Color.FromArgb(252, 245, 241, 232));

        // Top contrasting OBI cap block
        Color capCol = Luma(accent) > 165 ? Color.FromArgb(255, 182, 38, 42) : accent;
        float capH = (float)obiRect.Height * 0.18f;
        ds.FillRectangle(new Rect(obiRect.X, obiRect.Y, obiRect.Width, capH), capCol);
        DrawMonoText(ds, "STEREO\n33⅓ RPM", new Rect(obiRect.X + 2, obiRect.Y + capH * 0.16f, obiRect.Width - 4, capH * 0.72f),
            Colors.White, Math.Max(7f, obiW * 0.15f), bold: true, center: true);

        // Vertical Japanese/CJK-style spine typography inside OBI
        float vTop = (float)obiRect.Y + capH + obiW * 0.18f;
        float vBot = (float)obiRect.Bottom - obiW * 1.15f;
        using (var vFmt = new CanvasTextFormat
        {
            FontFamily = "Microsoft YaHei UI",
            FontSize = Math.Max(8.5f, obiW * 0.24f),
            FontWeight = FontWeights.Bold,
            WordWrapping = CanvasWordWrapping.Wrap,
            HorizontalAlignment = CanvasHorizontalAlignment.Center,
            TrimmingGranularity = CanvasTextTrimmingGranularity.Character,
            TrimmingSign = CanvasTrimmingSign.Ellipsis,
        })
        {
            ds.DrawText(title, new Rect(obiRect.X + obiW * 0.14f, vTop, obiW * 0.72f, Math.Max(20f, vBot - vTop)), Color.FromArgb(255, 22, 22, 24), vFmt);
        }

        // Bottom OBI price / catalog box + mini barcode
        float botBoxY = (float)obiRect.Bottom - obiW * 1.02f;
        ds.DrawLine((float)obiRect.X + 4, botBoxY, (float)obiRect.Right - 4, botBoxY, Color.FromArgb(90, 20, 20, 20), 1f);
        DrawMonoText(ds, "限定盤\n¥3,300", new Rect(obiRect.X + 2, botBoxY + 3, obiRect.Width - 4, obiW * 0.45f), Color.FromArgb(220, 24, 24, 24), Math.Max(6.5f, obiW * 0.14f), center: true);
        DrawVectorBarcode(ds, new Rect(obiRect.X + obiW * 0.12f, obiRect.Bottom - obiW * 0.44f, obiW * 0.76f, obiW * 0.32f), Color.FromArgb(235, 20, 20, 20));
    }

    private static void DrawCdJewelCaseAssembly(
        CanvasDevice device, CanvasDrawingSession ds, Rect caseRect,
        ICanvasImage? art, Rect? artRect, double omega, bool isLive,
        string title, string artist, Color accent)
    {
        // Drop shadow
        ds.FillRoundedRectangle(new Rect(caseRect.X + 5, caseRect.Y + 8, caseRect.Width, caseRect.Height), 4f, 4f, Color.FromArgb(115, 0, 0, 0));

        // Clear polycarbonate outer shell
        ds.FillRoundedRectangle(caseRect, 3f, 3f, Color.FromArgb(42, 235, 244, 255));

        float spineW = (float)caseRect.Width * 0.088f;
        Rect spineRect = new Rect(caseRect.X, caseRect.Y, spineW, caseRect.Height);
        Rect bookletRect = new Rect(caseRect.X + spineW + 2, caseRect.Y + 3, caseRect.Width - spineW - 5, caseRect.Height - 6);

        // Ribbed clear plastic spine ridges
        ds.FillRectangle(spineRect, Color.FromArgb(76, 18, 22, 30));
        int ribs = 18;
        for (int i = 1; i < ribs; i++)
        {
            float ry = (float)spineRect.Y + (float)spineRect.Height * i / ribs;
            ds.DrawLine((float)spineRect.X + 2, ry, (float)spineRect.Right - 2, ry, Color.FromArgb(46, 255, 255, 255), 1f);
        }
        DrawVerticalSideLabel(ds, $"{title} · {artist}", (float)(spineRect.X + spineW * 0.5), (float)spineRect.Bottom - 10f, Color.FromArgb(200, 240, 244, 255), Math.Max(7.5f, spineW * 0.34f));

        // Booklet cover (live motion video or lossless static!)
        DrawFramedArtwork(device, ds, art, artRect, bookletRect, 1f, omega, isLive, shadowAlpha: 0);

        // Acrylic specular diagonal reflection + hinge tabs + holographic silver seal
        using (var acrylicGlare = new CanvasLinearGradientBrush(device, Color.FromArgb(44, 255, 255, 255), Color.FromArgb(0, 255, 255, 255))
        {
            StartPoint = new Vector2((float)bookletRect.X, (float)bookletRect.Y),
            EndPoint = new Vector2((float)(bookletRect.X + bookletRect.Width * 0.55), (float)(bookletRect.Y + bookletRect.Height * 0.55)),
        })
        {
            ds.FillRectangle(bookletRect, acrylicGlare);
        }

        // Top & bottom clear hinge notches
        float tabW = (float)bookletRect.Width * 0.14f, tabH = Math.Max(3f, (float)caseRect.Height * 0.018f);
        ds.DrawRectangle(new Rect(bookletRect.Right - tabW * 1.4f, caseRect.Y + 1, tabW, tabH), Color.FromArgb(130, 255, 255, 255), 1f);
        ds.DrawRectangle(new Rect(bookletRect.Right - tabW * 1.4f, caseRect.Bottom - tabH - 1, tabW, tabH), Color.FromArgb(130, 255, 255, 255), 1f);

        // Outer crystal rim
        ds.DrawRoundedRectangle(caseRect, 3f, 3f, Color.FromArgb(150, 240, 246, 255), 1.5f);
        ds.DrawLine((float)spineRect.Right, (float)caseRect.Y, (float)spineRect.Right, (float)caseRect.Bottom, Color.FromArgb(140, 255, 255, 255), 1.2f);
    }

    private static void DrawHasselblad120Rebate(
        CanvasDevice device, CanvasDrawingSession ds, Rect rebateRect,
        ICanvasImage? art, Rect? artRect, double omega, bool isLive)
    {
        ds.FillRectangle(new Rect(rebateRect.X + 3, rebateRect.Y + 5, rebateRect.Width, rebateRect.Height), Color.FromArgb(55, 0, 0, 0));
        ds.FillRectangle(rebateRect, Color.FromArgb(255, 15, 15, 16));

        float border = (float)Math.Min(rebateRect.Width, rebateRect.Height) * 0.068f;
        Rect filmWin = new Rect(rebateRect.X + border, rebateRect.Y + border * 1.08f, rebateRect.Width - border * 2f, rebateRect.Height - border * 2.16f);
        DrawFramedArtwork(device, ds, art, artRect, filmWin, 0f, omega, isLive, shadowAlpha: 0);

        // Authentic Kodak Portra amber film edge markings
        Color amber = Color.FromArgb(215, 232, 168, 76);
        DrawMonoText(ds, "KODAK PORTRA 400NC", new Rect(filmWin.X, rebateRect.Y + border * 0.22f, filmWin.Width * 0.6f, border * 0.7f), amber, Math.Max(7.5f, border * 0.36f), bold: true);
        DrawMonoText(ds, "▷ 14A", new Rect(filmWin.Right - filmWin.Width * 0.3f, rebateRect.Y + border * 0.22f, filmWin.Width * 0.3f, border * 0.7f), amber, Math.Max(7.5f, border * 0.36f), bold: true);
        DrawMonoText(ds, "AURADISC SILVER GELATIN CONTACT", new Rect(filmWin.X, filmWin.Bottom + border * 0.20f, filmWin.Width, border * 0.7f), amber, Math.Max(7f, border * 0.33f));

        // Hasselblad V-system side notch triangles!
        float ny = (float)(filmWin.Y + filmWin.Height * 0.32);
        float nw = border * 0.24f;
        using var pb = new CanvasPathBuilder(device);
        pb.BeginFigure(new Vector2((float)filmWin.X, ny));
        pb.AddLine(new Vector2((float)filmWin.X + nw, ny + nw * 0.7f));
        pb.AddLine(new Vector2((float)filmWin.X, ny + nw * 1.4f));
        pb.EndFigure(CanvasFigureLoop.Closed);
        using var notch = CanvasGeometry.CreatePath(pb);
        ds.FillGeometry(notch, Color.FromArgb(255, 15, 15, 16));
    }

    private static void DrawRefractiveGlassPlaque(
        CanvasDevice device, CanvasDrawingSession ds, Rect glassRect,
        ICanvasImage? backdropArt, Rect? artBounds, int canvasW, int canvasH, float radius)
    {
        // Soft ambient shadow behind glass plaque
        ds.FillRoundedRectangle(new Rect(glassRect.X, glassRect.Y + 6, glassRect.Width, glassRect.Height), radius, radius, Color.FromArgb(85, 0, 0, 0));

        using var clip = CanvasGeometry.CreateRoundedRectangle(device, glassRect, radius, radius);
        using (ds.CreateLayer(1.0f, clip))
        {
            if (backdropArt != null && artBounds is { } src)
            {
                // Genuine optical magnification (1.06x) + Gaussian blur inside glass bounds!
                using var blur = new GaussianBlurEffect { Source = backdropArt, BlurAmount = Math.Max(14f, radius * 0.65f), BorderMode = EffectBorderMode.Hard };
                DrawUniformToFill(ds, blur, src, new Rect(-canvasW * 0.03, -canvasH * 0.03, canvasW * 1.06, canvasH * 1.06), 1.0f);
            }
            ds.FillRectangle(glassRect, Color.FromArgb(84, 14, 18, 28));
            using var fresnel = new CanvasLinearGradientBrush(device, new[]
            {
                new CanvasGradientStop(0.0f, Color.FromArgb(62, 255, 255, 255)),
                new CanvasGradientStop(0.32f, Color.FromArgb(22, 255, 255, 255)),
                new CanvasGradientStop(0.72f, Color.FromArgb(6, 210, 230, 255)),
                new CanvasGradientStop(1.0f, Color.FromArgb(28, 255, 255, 255)),
            })
            {
                StartPoint = new Vector2((float)glassRect.X, (float)glassRect.Y),
                EndPoint = new Vector2((float)glassRect.Right, (float)glassRect.Bottom),
            };
            ds.FillRectangle(glassRect, fresnel);
        }

        // Resolution-aware dual specular Fresnel rim (top-left bright, inner subtle chromatic edge)
        float rimW = Math.Max(1.4f, radius * 0.045f);
        ds.DrawRoundedRectangle(glassRect, radius, radius, Color.FromArgb(148, 255, 255, 255), rimW);
        ds.DrawRoundedRectangle(
            new Rect(glassRect.X + rimW, glassRect.Y + rimW, glassRect.Width - rimW * 2, glassRect.Height - rimW * 2),
            Math.Max(2f, radius - rimW),
            Math.Max(2f, radius - rimW),
            Color.FromArgb(52, 186, 230, 253),
            Math.Max(1f, rimW * 0.7f));
    }

    private static void DrawSerratedReceiptPaper(CanvasDevice device, CanvasDrawingSession ds, Rect r, Color paperCol)
    {
        float toothW = Math.Max(8f, (float)r.Width / 34f);
        float toothH = toothW * 0.48f;
        int count = Math.Max(8, (int)Math.Round(r.Width / toothW));
        float actualW = (float)r.Width / count;

        using var pb = new CanvasPathBuilder(device);
        pb.BeginFigure(new Vector2((float)r.X, (float)r.Y + toothH));
        for (int i = 0; i < count; i++)
        {
            float xMid = (float)r.X + (i + 0.5f) * actualW;
            float xEnd = (float)r.X + (i + 1.0f) * actualW;
            pb.AddLine(new Vector2(xMid, (float)r.Y));
            pb.AddLine(new Vector2(xEnd, (float)r.Y + toothH));
        }
        pb.AddLine(new Vector2((float)r.Right, (float)r.Bottom - toothH));
        for (int i = count - 1; i >= 0; i--)
        {
            float xMid = (float)r.X + (i + 0.5f) * actualW;
            float xStart = (float)r.X + i * actualW;
            pb.AddLine(new Vector2(xMid, (float)r.Bottom));
            pb.AddLine(new Vector2(xStart, (float)r.Bottom - toothH));
        }
        pb.EndFigure(CanvasFigureLoop.Closed);

        using var geom = CanvasGeometry.CreatePath(pb);
        using (var shXf = new Transform2DEffect { Source = new ColorSourceEffect { Color = Color.FromArgb(95, 0, 0, 0) } })
        {
            var prev = ds.Transform;
            ds.Transform = Matrix3x2.CreateTranslation(4f, 7f) * prev;
            ds.FillGeometry(geom, Color.FromArgb(95, 0, 0, 0));
            ds.Transform = prev;
        }
        ds.FillGeometry(geom, paperCol);
    }

    private static void DrawHalftoneReceiptArt(CanvasDevice device, CanvasDrawingSession ds, ICanvasImage? art, Rect? artRect, Rect dst, Color ink, Color paper)
    {
        if (art == null || artRect is not { } src)
        {
            ds.DrawRectangle(dst, ink, 1f);
            return;
        }

        // Convert artwork into high-contrast monochrome thermal print + crisp halftone screen lines
        var gray = new SaturationEffect { Source = art, Saturation = 0f };
        var contrast = new ContrastEffect { Source = gray, Contrast = 0.28f };
        using (gray)
        using (contrast)
        using (var clip = CanvasGeometry.CreateRectangle(device, dst))
        using (ds.CreateLayer(0.88f, clip))
        {
            DrawUniformToFill(ds, contrast, src, dst, 1.0f);
            ds.FillRectangle(dst, Color.FromArgb(44, paper.R, paper.G, paper.B));
            float step = Math.Max(3f, (float)Math.Min(dst.Width, dst.Height) / 68f);
            for (float y = (float)dst.Y; y < dst.Bottom; y += step)
            {
                ds.DrawLine((float)dst.X, y, (float)dst.Right, y, Color.FromArgb(38, paper.R, paper.G, paper.B), step * 0.34f);
            }
        }
        ds.DrawRectangle(dst, Color.FromArgb(120, ink.R, ink.G, ink.B), 1f);
    }

    private static void DrawRisographDuotoneArt(
        CanvasDevice device, CanvasDrawingSession ds, ICanvasImage? art, Rect? artRect, Rect dst,
        Color inkA, Color inkB, Color paper, float misRegPx)
    {
        // Offset second spot-ink plate behind main plate (classic Riso registration charm)
        ds.FillRectangle(new Rect(dst.X + misRegPx * 1.5, dst.Y + misRegPx * 1.5, dst.Width, dst.Height), Color.FromArgb(95, inkB.R, inkB.G, inkB.B));
        if (art != null && artRect is { } src)
        {
            using var mono = new SaturationEffect { Source = art, Saturation = 0.18f };
            using var ct = new ContrastEffect { Source = mono, Contrast = 0.24f };
            using var clip = CanvasGeometry.CreateRectangle(device, dst);
            using (ds.CreateLayer(1.0f, clip))
            {
                DrawUniformToFill(ds, ct, src, dst, 0.92f);
                ds.FillRectangle(dst, Color.FromArgb(52, inkA.R, inkA.G, inkA.B));
                ds.FillRectangle(new Rect(dst.X + misRegPx, dst.Y - misRegPx, dst.Width, dst.Height), Color.FromArgb(38, inkB.R, inkB.G, inkB.B));
            }
        }
        ds.DrawRectangle(dst, inkA, 1.5f);
    }

    // =========================================================================
    // RESTRAINT-FIRST OPTICAL FX & TACTILE FINISHES
    // =========================================================================

    private static void ApplyRestraintOpticalFx(
        CanvasDevice device, CanvasDrawingSession ds, int outW, int outH,
        double phase, double omega, int fxIdx, Color ink, Color accent)
    {
        float minS = Math.Min(outW, outH);
        switch (fxIdx)
        {
            case 1: // 午后百叶窗影 (Dappled Window Blinds)
            {
                float shift = (float)(Math.Sin(omega) * minS * 0.032);
                int slats = 7;
                var prev = ds.Transform;
                ds.Transform = Matrix3x2.CreateRotation(-0.32f, new Vector2(outW * 0.5f, outH * 0.5f)) * prev;
                float bandStep = outH * 1.4f / slats;
                for (int i = -1; i <= slats; i++)
                {
                    float y = -outH * 0.2f + i * bandStep + shift;
                    using var slatBrush = new CanvasLinearGradientBrush(device, Color.FromArgb(0, 0, 0, 0), Color.FromArgb(36, 8, 6, 4))
                    {
                        StartPoint = new Vector2(0, y),
                        EndPoint = new Vector2(0, y + bandStep * 0.48f),
                    };
                    ds.FillRectangle(-outW * 0.3f, y, outW * 1.6f, bandStep * 0.48f, slatBrush);
                    ds.FillRectangle(-outW * 0.3f, y + bandStep * 0.52f, outW * 1.6f, bandStep * 0.22f, Color.FromArgb(14, 255, 244, 224));
                }
                ds.Transform = prev;
                break;
            }
            case 2: // 变形宽银幕柔光 (Anamorphic Breath)
            {
                float breath = (float)(0.55 + 0.45 * Math.Sin(omega));
                float cy = outH * 0.26f + (float)(Math.Cos(omega) * outH * 0.02f);
                Color flareCol = Color.FromArgb((byte)(46 * breath), 186, 224, 255);
                using var flare = new CanvasRadialGradientBrush(device, flareCol, Color.FromArgb(0, 186, 224, 255))
                {
                    Center = new Vector2(outW * 0.52f, cy),
                    RadiusX = outW * 0.65f,
                    RadiusY = minS * 0.042f,
                };
                ds.FillEllipse(outW * 0.52f, cy, outW * 0.65f, minS * 0.042f, flare);
                break;
            }
            case 3: // 35mm 胶片片门呼吸 + 暖色边角暗房微漏光
            {
                float leak = (float)(0.45 + 0.55 * (0.5 + 0.5 * Math.Sin(omega)));
                Color warmLeak = Color.FromArgb((byte)(38 * leak), 234, 118, 45);
                using var lb = new CanvasRadialGradientBrush(device, warmLeak, Color.FromArgb(0, 234, 118, 45))
                {
                    Center = new Vector2(0, outH * 0.88f),
                    RadiusX = minS * 0.45f,
                    RadiusY = minS * 0.55f,
                };
                ds.FillEllipse(0, outH * 0.88f, minS * 0.45f, minS * 0.55f, lb);
                break;
            }
            case 4: // 烫金铭牌扫光 (Foil Specular Sweep)
            {
                float sweepPos = (float)(0.12 + 0.76 * (0.5 + 0.5 * Math.Sin(omega)));
                using var foil = new CanvasLinearGradientBrush(device, Color.FromArgb(0, 255, 243, 206), Color.FromArgb(34, 255, 243, 206))
                {
                    StartPoint = new Vector2(outW * (sweepPos - 0.16f), 0),
                    EndPoint = new Vector2(outW * sweepPos, outH * 0.35f),
                };
                ds.FillRectangle(0, 0, outW, outH, foil);
                break;
            }
            case 5: // 液态焦散微纹 (Optical Caustics)
            {
                for (int k = 0; k < 3; k++)
                {
                    using var pb = new CanvasPathBuilder(device);
                    float y0 = outH * (0.28f + k * 0.24f);
                    float amp = minS * 0.032f;
                    pb.BeginFigure(new Vector2(0, y0));
                    pb.AddCubicBezier(
                        new Vector2(outW * 0.33f, y0 + amp * (float)Math.Sin(omega + k * 1.4)),
                        new Vector2(outW * 0.66f, y0 - amp * (float)Math.Cos(omega + k * 1.9)),
                        new Vector2(outW, y0 + amp * (float)Math.Sin(omega + k)));
                    pb.EndFigure(CanvasFigureLoop.Open);
                    using var g = CanvasGeometry.CreatePath(pb);
                    ds.DrawGeometry(g, Color.FromArgb(24, 255, 255, 255), Math.Max(1.2f, minS * 0.0025f));
                }
                break;
            }
            case 7: // 精密光学声轨 (1px Minimal Optical Oscilloscope)
            {
                float yBase = outH - minS * 0.036f;
                float x0 = minS * 0.075f, x1 = outW - minS * 0.20f;
                if (x1 > x0 + 40)
                {
                    using var pb = new CanvasPathBuilder(device);
                    int segs = 96;
                    for (int s = 0; s <= segs; s++)
                    {
                        float t = (float)s / segs;
                        float env = MathF.Sin(t * MathF.PI);
                        float wave = (float)(Math.Sin(t * 28.0 + omega * 2.0) * 0.6 + Math.Cos(t * 13.0 - omega) * 0.4);
                        float x = x0 + (x1 - x0) * t;
                        float y = yBase + wave * env * minS * 0.014f;
                        if (s == 0) pb.BeginFigure(new Vector2(x, y));
                        else pb.AddLine(new Vector2(x, y));
                    }
                    pb.EndFigure(CanvasFigureLoop.Open);
                    using var trace = CanvasGeometry.CreatePath(pb);
                    ds.DrawGeometry(trace, Color.FromArgb(135, ink.R, ink.G, ink.B), Math.Max(1f, minS * 0.0016f));
                }
                break;
            }
        }
    }

    private static void ApplySurfaceFinish(CanvasDevice device, CanvasDrawingSession ds, int outW, int outH, double phase, ShareSurfaceFinish finish, bool animateHalide)
    {
        float minSide = Math.Min(outW, outH);
        float texScale = Math.Clamp(minSide / 1080f, 0.72f, 2.4f);

        // Special optical / metallic / foil / velvet signature overlays
        if (finish == ShareSurfaceFinish.PureOptical || finish == ShareSurfaceFinish.FrostedAcrylic || finish == ShareSurfaceFinish.BrushedMetal)
        {
            byte topA = finish switch
            {
                ShareSurfaceFinish.FrostedAcrylic => (byte)46,
                ShareSurfaceFinish.BrushedMetal => (byte)38,
                _ => (byte)28,
            };
            using var sheen = new CanvasLinearGradientBrush(device, new[]
            {
                new CanvasGradientStop(0.0f, Color.FromArgb(topA, 255, 255, 255)),
                new CanvasGradientStop(0.28f, Color.FromArgb(12, 255, 255, 255)),
                new CanvasGradientStop(0.55f, Color.FromArgb(0, 255, 255, 255)),
                new CanvasGradientStop(0.76f, Color.FromArgb(finish == ShareSurfaceFinish.BrushedMetal ? (byte)30 : (byte)10, 220, 236, 255)),
                new CanvasGradientStop(1.0f, Color.FromArgb(18, 215, 235, 255)),
            })
            {
                StartPoint = new Vector2(0, 0),
                EndPoint = new Vector2(outW * 0.92f, outH * 0.92f),
            };
            ds.FillRectangle(0, 0, outW, outH, sheen);
            if (finish == ShareSurfaceFinish.PureOptical && !animateHalide) return;
        }
        else if (finish == ShareSurfaceFinish.LaserHologram)
        {
            float shift = (float)(Math.Sin(phase * Math.PI * 2.0) * outW * 0.22);
            using var holo = new CanvasLinearGradientBrush(device, new[]
            {
                new CanvasGradientStop(0.00f, Color.FromArgb(8, 255, 110, 220)),
                new CanvasGradientStop(0.22f, Color.FromArgb(46, 95, 235, 255)),
                new CanvasGradientStop(0.45f, Color.FromArgb(48, 255, 232, 118)),
                new CanvasGradientStop(0.70f, Color.FromArgb(46, 205, 115, 255)),
                new CanvasGradientStop(0.88f, Color.FromArgb(36, 95, 245, 210)),
                new CanvasGradientStop(1.00f, Color.FromArgb(8, 120, 240, 255)),
            })
            {
                StartPoint = new Vector2(-outW * 0.25f + shift, 0),
                EndPoint = new Vector2(outW * 1.15f + shift, outH),
            };
            ds.FillRectangle(0, 0, outW, outH, holo);
        }
        else if (finish == ShareSurfaceFinish.VelvetMatte)
        {
            using var velvet = new CanvasRadialGradientBrush(device, new[]
            {
                new CanvasGradientStop(0.0f, Color.FromArgb(0, 0, 0, 0)),
                new CanvasGradientStop(0.55f, Color.FromArgb(38, 6, 6, 10)),
                new CanvasGradientStop(1.0f, Color.FromArgb(108, 4, 4, 8)),
            })
            {
                Center = new Vector2(outW * 0.5f, outH * 0.45f),
                RadiusX = outW * 0.68f,
                RadiusY = outH * 0.68f,
            };
            ds.FillRectangle(0, 0, outW, outH, velvet);
        }

        int slotIdx = (int)finish;
        CanvasBitmap? tile = (slotIdx >= 0 && slotIdx < _surfaceTiles.Length) ? _surfaceTiles[slotIdx] : null;
        CanvasBitmap? nrmTile = (slotIdx >= 0 && slotIdx < _surfaceNrmTiles.Length) ? _surfaceNrmTiles[slotIdx] : null;
        if (tile == null && finish == ShareSurfaceFinish.LaserHologram) tile = _surfaceTiles[4];
        if (tile == null && finish == ShareSurfaceFinish.VelvetMatte) tile = _surfaceTiles[1];
        if (tile == null && animateHalide) tile = _surfaceTiles[2];
        if (tile == null) return;

        float ox = 0f, oy = 0f;
        if (animateHalide || finish == ShareSurfaceFinish.SilverHalide35mm)
        {
            int frame24 = (int)(phase * 144.0);
            ox = (frame24 * 67) % 1024;
            oy = (frame24 * 113) % 1024;
        }

        // Scale 1024x1024 real PBR textures cleanly to preserve authentic micro-fiber / grain pitch
        float pbrTileScale = tile.SizeInPixels.Width >= 900 ? texScale * 0.56f : texScale;

        // Cook-Torrance GGX Microfacet PBR parameters per material:
        // (reliefStrength, metallic, roughnessScale, specularGain, overallOpacity, materialMode)
        // materialMode: 0=Neutral, 1=Warm Archival Paper, 2=Cool Metallic/Frost, 3=Laser Hologram Iridescence
        (float reliefStr, float metallic, float roughScale, float specGain, float pbrOp, int matMode) = finish switch
        {
            ShareSurfaceFinish.PureOptical      => (0.45f, 0.05f, 0.70f, 0.14f, 0.18f, 2),
            ShareSurfaceFinish.CottonRag300g    => (1.65f, 0.00f, 1.05f, 0.12f, 0.52f, 0),
            ShareSurfaceFinish.SilverHalide35mm => (1.10f, 0.04f, 0.90f, 0.16f, 0.48f, 0),
            ShareSurfaceFinish.LinenBookcloth   => (1.85f, 0.02f, 1.00f, 0.18f, 0.54f, 0),
            ShareSurfaceFinish.BrushedMetal     => (1.95f, 0.90f, 0.68f, 0.55f, 0.52f, 2),
            ShareSurfaceFinish.WashiFiber       => (1.45f, 0.00f, 1.02f, 0.14f, 0.50f, 1),
            ShareSurfaceFinish.KraftPaper       => (1.75f, 0.00f, 1.05f, 0.12f, 0.54f, 1),
            ShareSurfaceFinish.FrostedAcrylic   => (1.30f, 0.18f, 0.78f, 0.34f, 0.44f, 2),
            ShareSurfaceFinish.VelvetMatte      => (1.25f, 0.00f, 1.15f, 0.06f, 0.42f, 0),
            ShareSurfaceFinish.NewsprintHalftone=> (1.35f, 0.00f, 1.05f, 0.10f, 0.50f, 1),
            ShareSurfaceFinish.LaserHologram    => (2.10f, 0.92f, 0.52f, 0.68f, 0.50f, 3),
            ShareSurfaceFinish.VintageParchment => (1.70f, 0.00f, 1.02f, 0.14f, 0.52f, 1),
            _                                   => (1.00f, 0.00f, 1.00f, 0.12f, 0.32f, 0),
        };

        try
        {
            var xformMatrix = Matrix3x2.CreateScale(pbrTileScale) * Matrix3x2.CreateTranslation(ox, oy);
            using var wrappedAlb = new BorderEffect
            {
                Source = tile,
                ExtendX = CanvasEdgeBehavior.Wrap,
                ExtendY = CanvasEdgeBehavior.Wrap,
            };
            using var xformAlb = new Transform2DEffect
            {
                Source = wrappedAlb,
                TransformMatrix = xformMatrix,
                InterpolationMode = CanvasImageInterpolation.Linear,
            };
            using var boundedAlb = new CropEffect
            {
                Source = xformAlb,
                SourceRectangle = new Rect(0, 0, outW, outH),
            };

            using var wrappedNrm = new BorderEffect
            {
                Source = nrmTile ?? tile,
                ExtendX = CanvasEdgeBehavior.Wrap,
                ExtendY = CanvasEdgeBehavior.Wrap,
            };
            using var xformNrm = new Transform2DEffect
            {
                Source = wrappedNrm,
                TransformMatrix = xformMatrix,
                InterpolationMode = CanvasImageInterpolation.Linear,
            };
            using var boundedNrm = new CropEffect
            {
                Source = xformNrm,
                SourceRectangle = new Rect(0, 0, outW, outH),
            };

            using var pbrFx = new PixelShaderEffect<PbrMaterialReliefShader>
            {
                ConstantBuffer = new PbrMaterialReliefShader(reliefStr, metallic, roughScale, specGain, pbrOp, matMode, (float)phase),
            };
            pbrFx.Sources[0] = boundedAlb;
            pbrFx.Sources[1] = boundedNrm;
            ds.DrawImage(pbrFx);
        }
        catch
        {
            using var brush = new CanvasImageBrush(device, tile)
            {
                ExtendX = CanvasEdgeBehavior.Wrap,
                ExtendY = CanvasEdgeBehavior.Wrap,
                Interpolation = CanvasImageInterpolation.Linear,
                Transform = Matrix3x2.CreateScale(pbrTileScale) * Matrix3x2.CreateTranslation(ox, oy),
                Opacity = finish == ShareSurfaceFinish.PureOptical ? 0.22f : 0.45f,
            };
            ds.FillRectangle(0, 0, outW, outH, brush);
        }

        if (finish is ShareSurfaceFinish.CottonRag300g or ShareSurfaceFinish.SilverHalide35mm or ShareSurfaceFinish.LinenBookcloth or ShareSurfaceFinish.KraftPaper or ShareSurfaceFinish.VintageParchment)
        {
            byte edgeAlpha = finish switch
            {
                ShareSurfaceFinish.VintageParchment => (byte)48,
                ShareSurfaceFinish.SilverHalide35mm => (byte)42,
                ShareSurfaceFinish.KraftPaper => (byte)36,
                ShareSurfaceFinish.LinenBookcloth => (byte)34,
                _ => (byte)20,
            };
            using var vig = new CanvasRadialGradientBrush(device, new[]
            {
                new CanvasGradientStop(0.58f, Color.FromArgb(0, 0, 0, 0)),
                new CanvasGradientStop(1.0f, Color.FromArgb(edgeAlpha, 16, 12, 8)),
            })
            {
                Center = new Vector2(outW * 0.5f, outH * 0.5f),
                RadiusX = outW * 0.72f,
                RadiusY = outH * 0.72f,
            };
            ds.FillRectangle(0, 0, outW, outH, vig);
        }
    }

    // =========================================================================
    // MICRO-TYPOGRAPHY & VECTOR GRAPHIC HELPERS
    // =========================================================================

    internal static void DrawFramedArtwork(
        CanvasDevice device, CanvasDrawingSession ds, ICanvasImage? art, Rect? artRect,
        Rect dst, float radius, double omega, bool isLive, byte shadowAlpha)
    {
        if (shadowAlpha > 0)
        {
            float off = Math.Max(3f, (float)Math.Min(dst.Width, dst.Height) * 0.022f);
            ds.FillRoundedRectangle(new Rect(dst.X, dst.Y + off, dst.Width, dst.Height), radius, radius, Color.FromArgb(shadowAlpha, 0, 0, 0));
        }
        if (art != null && artRect is { } src)
        {
            float kenBurns = isLive ? 0f : (float)(0.018 * (0.5 - 0.5 * Math.Cos(omega)));
            if (radius > 0.5f)
            {
                using var g = CanvasGeometry.CreateRoundedRectangle(device, dst, radius, radius);
                using (ds.CreateLayer(1.0f, g))
                {
                    DrawUniformToFill(ds, art, src, dst, 1.0f, kenBurns);
                }
            }
            else
            {
                using var g = CanvasGeometry.CreateRectangle(device, dst);
                using (ds.CreateLayer(1.0f, g))
                {
                    DrawUniformToFill(ds, art, src, dst, 1.0f, kenBurns);
                }
            }
        }
        else
        {
            ds.FillRoundedRectangle(dst, radius, radius, Color.FromArgb(40, 128, 128, 128));
        }
        ds.DrawRoundedRectangle(dst, radius, radius, Color.FromArgb(46, 255, 255, 255), 1f);
    }

    internal static void DrawUniformToFill(CanvasDrawingSession ds, ICanvasImage img, Rect src, Rect dst, float opacity, float zoomBoost = 0f)
    {
        if (src.Width <= 1 || src.Height <= 1 || dst.Width <= 1 || dst.Height <= 1) return;
        double scale = Math.Max(dst.Width / src.Width, dst.Height / src.Height) * (1.0 + zoomBoost);
        double dw = src.Width * scale;
        double dh = src.Height * scale;
        double dx = dst.X + (dst.Width - dw) * 0.5;
        double dy = dst.Y + (dst.Height - dh) * 0.5;
        ds.DrawImage(img, new Rect(dx, dy, dw, dh), src, opacity, CanvasImageInterpolation.HighQualityCubic);
    }

    internal static void DrawMinimalTrackMasthead(
        CanvasDevice device, CanvasDrawingSession ds, Rect box, CanvasBitmap? staticThumb,
        LyricCardRenderOptions opt, Color ink, Color muted, bool isLive)
    {
        float h = (float)box.Height;
        using var tFmt = new CanvasTextFormat
        {
            FontFamily = opt.FontFamily,
            FontSize = Math.Max(11f, h * 0.40f),
            FontWeight = FontWeights.SemiBold,
            WordWrapping = CanvasWordWrapping.NoWrap,
            TrimmingGranularity = CanvasTextTrimmingGranularity.Character,
            TrimmingSign = CanvasTrimmingSign.Ellipsis,
        };
        string head = string.IsNullOrWhiteSpace(opt.Album) ? $"{opt.Title} — {opt.Artist}" : $"{opt.Title} — {opt.Artist} · {opt.Album}";
        ds.DrawText(head, new Rect(box.X, box.Y, box.Width, h * 0.54f), ink, tFmt);

        string sub = opt.ShowTimecode
            ? $"{(isLive ? "● LIVE MOTION  ·  " : "")}TIMECODE [{opt.TimecodeLabel}]"
            : $"{(isLive ? "● LIVE MOTION  ·  " : "")}AURADISC EDITORIAL";
        DrawMonoText(ds, sub, new Rect(box.X, box.Y + h * 0.56f, box.Width, h * 0.42f), muted, Math.Max(8.5f, h * 0.24f));
    }

    private static void DrawEditorialSerifHeader(CanvasDrawingSession ds, Rect box, LyricCardRenderOptions opt, Color ink, Color muted)
    {
        float h = (float)box.Height;
        using var tFmt = new CanvasTextFormat
        {
            FontFamily = "Georgia",
            FontSize = Math.Max(12f, h * 0.44f),
            FontWeight = FontWeights.Bold,
            WordWrapping = CanvasWordWrapping.NoWrap,
            TrimmingGranularity = CanvasTextTrimmingGranularity.Character,
            TrimmingSign = CanvasTrimmingSign.Ellipsis,
        };
        ds.DrawText($"{opt.Title}  /  {opt.Artist}", new Rect(box.X, box.Y, box.Width, h * 0.56f), ink, tFmt);
        string meta = opt.ShowTimecode ? $"EXCERPT {opt.TimecodeLabel}  ·  ARCHIVAL EDITION" : "AURADISC ARCHIVAL EDITION";
        DrawMonoText(ds, meta, new Rect(box.X, box.Y + h * 0.58f, box.Width, h * 0.40f), muted, Math.Max(8.5f, h * 0.23f));
    }

    private static void DrawPantoneProofStrip(CanvasDrawingSession ds, Rect box, Color[] swatches, Color ink, Color muted)
    {
        int n = Math.Min(5, swatches.Length);
        float gap = (float)box.Width * 0.018f;
        float cellW = ((float)box.Width - gap * (n - 1)) / n;
        float chipH = (float)box.Height * 0.58f;

        for (int i = 0; i < n; i++)
        {
            float x = (float)box.X + i * (cellW + gap);
            ds.FillRectangle(x, (float)box.Y, cellW, chipH, swatches[i]);
            ds.DrawRectangle(x, (float)box.Y, cellW, chipH, Color.FromArgb(40, ink.R, ink.G, ink.B), 1f);
            DrawMonoText(ds, ToHex(swatches[i]), new Rect(x, box.Y + chipH + 2, cellW, box.Height - chipH), muted, Math.Max(7.5f, (float)box.Height * 0.22f));
        }
    }

    private static void DrawMiniSwatchBar(CanvasDrawingSession ds, Rect box, Color[] swatches, Color borderCol)
    {
        int n = Math.Min(5, swatches.Length);
        float cw = (float)box.Width / n;
        for (int i = 0; i < n; i++)
        {
            ds.FillRectangle((float)box.X + i * cw, (float)box.Y, cw - 2f, (float)box.Height, swatches[i]);
        }
    }

    private static void DrawProgressScrubber(CanvasDrawingSession ds, Rect box, double frac, string label, Color ink, Color muted)
    {
        float y = (float)(box.Y + box.Height * 0.24);
        float w = (float)box.Width;
        ds.DrawLine((float)box.X, y, (float)box.X + w, y, Color.FromArgb(68, ink.R, ink.G, ink.B), 1.5f);
        float px = (float)(box.X + w * Math.Clamp(frac, 0.05, 0.95));
        ds.DrawLine((float)box.X, y, px, y, ink, 2.0f);
        ds.FillCircle(px, y, Math.Max(3f, (float)box.Height * 0.14f), ink);
        DrawMonoText(ds, label, new Rect(box.X, y + 4, w, box.Height * 0.68), muted, Math.Max(8f, (float)box.Height * 0.42f));
    }

    private static void DrawVectorBarcode(CanvasDrawingSession ds, Rect box, Color col)
    {
        int[] widths = { 2, 1, 1, 3, 1, 2, 1, 1, 2, 3, 1, 1, 2, 1, 3, 1, 2, 1, 1, 2, 2, 1, 3, 1, 1, 2 };
        float totalUnits = widths.Sum() + widths.Length;
        float unit = (float)box.Width / totalUnits;
        float x = (float)box.X;
        foreach (int w in widths)
        {
            float bw = w * unit;
            ds.FillRectangle(x, (float)box.Y, Math.Max(0.8f, bw), (float)box.Height, col);
            x += bw + unit;
        }
    }

    private static void DrawSwissCrosshair(CanvasDrawingSession ds, float cx, float cy, float arm, Color col)
    {
        ds.DrawLine(cx - arm, cy, cx + arm, cy, col, 1.2f);
        ds.DrawLine(cx, cy - arm, cx, cy + arm, col, 1.2f);
    }

    private static void DrawCropMarks(CanvasDrawingSession ds, Rect r, float len, Color col, float stroke)
    {
        float l = (float)r.Left, t = (float)r.Top, rt = (float)r.Right, b = (float)r.Bottom;
        ds.DrawLine(l, t, l + len, t, col, stroke); ds.DrawLine(l, t, l, t + len, col, stroke);
        ds.DrawLine(rt - len, t, rt, t, col, stroke); ds.DrawLine(rt, t, rt, t + len, col, stroke);
        ds.DrawLine(l, b - len, l, b, col, stroke); ds.DrawLine(l, b, l + len, b, col, stroke);
        ds.DrawLine(rt - len, b, rt, b, col, stroke); ds.DrawLine(rt, b - len, rt, b, col, stroke);
    }

    private static void DrawDashedLine(CanvasDrawingSession ds, float x0, float y0, float x1, float y1, Color col, float stroke)
    {
        using var style = new CanvasStrokeStyle { DashStyle = CanvasDashStyle.Dash };
        ds.DrawLine(x0, y0, x1, y1, col, stroke, style);
    }

    private static void DrawVerticalSideLabel(CanvasDrawingSession ds, string text, float x, float bottomY, Color col, float fontSize)
    {
        var prev = ds.Transform;
        ds.Transform = Matrix3x2.CreateRotation(-MathF.PI * 0.5f, new Vector2(x, bottomY)) * prev;
        DrawMonoText(ds, text, new Rect(x, bottomY - fontSize * 0.6f, 900f, fontSize * 1.5f), col, fontSize);
        ds.Transform = prev;
    }

    internal static void DrawMonoText(CanvasDrawingSession ds, string text, Rect box, Color col, float fontSize, bool bold = false, bool center = false)
    {
        using var fmt = new CanvasTextFormat
        {
            FontFamily = "Consolas",
            FontSize = Math.Max(7f, fontSize),
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            HorizontalAlignment = center ? CanvasHorizontalAlignment.Center : CanvasHorizontalAlignment.Left,
            VerticalAlignment = CanvasVerticalAlignment.Center,
            WordWrapping = CanvasWordWrapping.NoWrap,
            TrimmingGranularity = CanvasTextTrimmingGranularity.Character,
            TrimmingSign = CanvasTrimmingSign.Ellipsis,
        };
        ds.DrawText(text, box, col, fmt);
    }

    private static Rect? ResolveCoverAvoidRect(int outW, int outH, bool isSongCard, int idx)
    {
        float minS = Math.Min(outW, outH);
        bool wide = outW > outH * 1.18;
        bool tall = outH > outW * 1.18;
        float pad = minS * 0.068f;
        if (!isSongCard)
        {
            return idx switch
            {
                0 when wide => new Rect(0, 0, outW * 0.50, outH),
                2 when wide => new Rect(pad, (outH - Math.Min(outH - pad * 2f, outW * 0.44f)) * 0.5f, Math.Min(outH - pad * 2f, outW * 0.44f), Math.Min(outH - pad * 2f, outW * 0.44f)),
                2 => new Rect((outW - Math.Min(outW - pad * 2f, outH * 0.44f)) * 0.5f, pad, Math.Min(outW - pad * 2f, outH * 0.44f), Math.Min(outW - pad * 2f, outH * 0.44f)),
                (>= 3 and <= 10) or (>= 12 and <= 23) when wide => new Rect(pad, pad, outW * 0.42, outH - pad * 2),
                (>= 3 and <= 10) or (>= 12 and <= 23) => new Rect(pad, pad, outW - pad * 2, tall ? outH * 0.42 : outH * 0.46),
                _ => null,
            };
        }
        return idx switch
        {
            1 => null,
            _ => new Rect(pad, pad, outW - pad * 2, outH * 0.50),
        };
    }

    public static bool HasFxSubPage(int fxIndex) => fxIndex > 0 && fxIndex < OpticalFxSpecs.Length;

    public static void PopulateFxSubPagePanel(
        Microsoft.UI.Xaml.Controls.StackPanel panel,
        int fxIndex,
        OpticalFxParams fxParams,
        Action onChanged)
    {
        panel.Children.Clear();
        if (fxIndex <= 0 || fxIndex >= OpticalFxSpecs.Length) return;

        string fxName = OpticalFxSpecs[fxIndex].Label;
        panel.Children.Add(new Microsoft.UI.Xaml.Controls.TextBlock
        {
            Text = $"{fxName} · 专属参数",
            FontSize = 12.5,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White),
            Margin = new Microsoft.UI.Xaml.Thickness(2, 0, 2, 4),
        });

        void AddRow(string label, string[] choices, Func<int> getter, Action<int> setter)
        {
            var row = new Microsoft.UI.Xaml.Controls.Grid { Margin = new Microsoft.UI.Xaml.Thickness(0, 1, 0, 1) };
            row.ColumnDefinitions.Add(new Microsoft.UI.Xaml.Controls.ColumnDefinition { Width = new Microsoft.UI.Xaml.GridLength(1, Microsoft.UI.Xaml.GridUnitType.Star) });
            row.ColumnDefinitions.Add(new Microsoft.UI.Xaml.Controls.ColumnDefinition { Width = Microsoft.UI.Xaml.GridLength.Auto });
            row.Children.Add(new Microsoft.UI.Xaml.Controls.TextBlock
            {
                Text = label,
                FontSize = 11.5,
                Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Color.FromArgb(228, 255, 255, 255)),
                VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center,
            });
            var btn = new Microsoft.UI.Xaml.Controls.Button
            {
                Content = choices[Math.Clamp(getter(), 0, choices.Length - 1)],
                FontSize = 11,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Padding = new Microsoft.UI.Xaml.Thickness(10, 4, 10, 4),
                CornerRadius = new Microsoft.UI.Xaml.CornerRadius(12),
                BorderThickness = new Microsoft.UI.Xaml.Thickness(0),
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
                Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White),
            };
            btn.Click += (_, _) =>
            {
                int next = (getter() + 1) % choices.Length;
                setter(next);
                btn.Content = choices[next];
                onChanged();
            };
            var glassPill = new LiquidGlassControl
            {
                DisableAutoSafePadding = true,
                Padding = new Microsoft.UI.Xaml.Thickness(0),
                GlassCornerRadius = 12,
                BlurAmount = 2.0,
                RefThickness = 14,
                TintOpacity = 0.16,
                InsetDipOverride = 3,
            };
            glassPill.Children.Add(btn);
            Microsoft.UI.Xaml.Controls.Grid.SetColumn(glassPill, 1);
            row.Children.Add(glassPill);
            panel.Children.Add(row);
        }

        void AddDensity(string title = "数量 / 密度") =>
            AddRow(title, new[] { "稀疏", "适中", "繁密" }, () => fxParams.Density, v => fxParams.Density = v);

        void AddSpeed(string title = "流动速度") =>
            AddRow(title, new[] { "舒缓 0.5x", "标准 1.0x", "灵动 1.6x" },
                () => fxParams.Speed < 0.8f ? 0 : (fxParams.Speed > 1.2f ? 2 : 1),
                v => fxParams.Speed = v == 0 ? 0.5f : (v == 2 ? 1.6f : 1.0f));

        void AddSize(string title = "尺寸大小", string[]? labels = null) =>
            AddRow(title, labels ?? new[] { "精致小巧", "均衡标准", "大气醒目" },
                () => fxParams.Size < 0.9f ? 0 : (fxParams.Size > 1.15f ? 2 : 1),
                v => fxParams.Size = v == 0 ? 0.75f : (v == 2 ? 1.35f : 1.0f));

        void AddOpacity(string title = "透明度 / 呼吸") =>
            AddRow(title, new[] { "轻柔淡雅", "通透适中", "饱满高光" },
                () => fxParams.Opacity < 0.65f ? 0 : (fxParams.Opacity > 0.92f ? 2 : 1),
                v => fxParams.Opacity = v == 0 ? 0.45f : (v == 2 ? 1.0f : 0.85f));

        void AddPlacement(string title = "出现位置") =>
            AddRow(title, new[] { "全画幅", "偏歌词 / 文字区", "四周边缘" }, () => fxParams.Placement, v => fxParams.Placement = v);

        void AddDirection(string title = "移动方向") =>
            AddRow(title, new[] { "自然飘落", "斜向微风", "上浮升腾" }, () => fxParams.Direction, v => fxParams.Direction = v);

        void AddColor(string title = "色彩方案", string defaultLabel = "经典原色") =>
            AddRow(title, new[] { defaultLabel, "梦幻粉紫", "冰蓝极光", "香槟暖金", "霓虹赛博" }, () => fxParams.ColorScheme, v => fxParams.ColorScheme = v);

        switch (fxIndex)
        {
            case 1: // 星芒流星雨
                AddColor("星星颜色", "经典星白");
                AddDensity("星芒密度");
                AddSpeed("流星与流速");
                AddPlacement();
                AddSize("星芒大小");
                break;
            case 2: // 呼吸星云光
                AddDensity("光团数量");
                AddOpacity("呼吸程度");
                AddSpeed("移动程度");
                AddColor("星云色调", "随专辑色");
                break;
            case 3: // 微光彩虹环
                AddSize("光圈大小与粗细", new[] { "纤细小圈", "适中光圈", "宽幅光环" });
                AddSpeed("移动速度");
                AddPlacement();
                AddColor("光圈颜色", "七彩原色");
                AddOpacity("彩虹透明度");
                break;
            case 4: // 浮动乐谱音
                AddDensity("音符密度");
                AddPlacement();
                AddSpeed("移动速度");
                AddDirection();
                AddSize("音符大小");
                AddColor("音符颜色", "随文字色");
                break;
            case 5: // 落樱纷飞舞
                AddRow("花瓣 / 花朵种类", new[] { "樱花花瓣", "玫瑰花瓣", "白山茶花", "樱花整朵" }, () => fxParams.Variant % 4, v => fxParams.Variant = v);
                AddDensity("花瓣数量");
                AddSpeed("飘落速度");
                AddPlacement();
                AddDirection();
                AddSize("花瓣大小");
                break;
            case 6: // 冬日初雪夜
                AddRow("冬季元素种类", new[] { "冰晶初雪", "雪人 + 冰晶", "暴雪散景" }, () => fxParams.Variant % 3, v => fxParams.Variant = v);
                AddDensity("雪花密度");
                AddSpeed("飘落速度");
                AddSize("元素大小");
                break;
            case 7: // 盛夏萤火虫
                AddColor("萤火虫颜色", "盛夏萤绿");
                AddDensity("萤火密度");
                AddSpeed("游弋速度");
                AddSize("光晕大小");
                AddOpacity("呼吸亮度");
                break;
            case 8: // 玻璃雨滴落
                AddDensity("水珠密度");
                AddSpeed("下滑速度");
                AddSize("水珠大小");
                AddOpacity("水珠通透度");
                break;
            case 9: // 极光幕布舞
                AddPlacement("极光区域");
                AddSpeed("飘动速度");
                AddColor("极光配色", "翡翠极光紫");
                AddOpacity("极光亮度");
                break;
            case 10: // 胶片暖漏光
                AddRow("漏光方案", new[] { "暖红琥珀", "青橙电影", "复古紫粉" }, () => fxParams.Variant % 3, v => fxParams.Variant = v);
                AddSpeed("扫光速度");
                AddOpacity("漏光强度");
                break;
            case 11: // 宽银幕耀斑
                AddColor("耀斑色调", "电影冰蓝");
                AddSize("光斑大小");
                AddSpeed("呼吸速度");
                AddOpacity("耀斑强度");
                break;
            case 12: // 水波流动影
                AddDensity("水波密度");
                AddSpeed("流动速度");
                AddSize("波纹粗细");
                AddColor("水波配色", "清澈水蓝");
                break;
            case 13: // 碎金箔飘落
                AddRow("金箔种类", new[] { "香槟金箔", "玫瑰金 + 碎钻", "银箔星尘" }, () => fxParams.Variant % 3, v => fxParams.Variant = v);
                AddDensity("金箔密度");
                AddSpeed("飘落速度");
                AddSize("金箔大小");
                break;
            case 14: // 午后百叶光
                AddSize("光束粗细", new[] { "纤细光柱", "均衡光柱", "宽幅光束" });
                AddSpeed("摇曳速度");
                AddOpacity("微尘光效");
                AddColor("光线色调", "午后暖阳");
                break;
            case 15: // 都市霓虹灯
                AddColor("霓虹配色", "都市五彩");
                AddDensity("灯火密度");
                AddSpeed("闪烁速度");
                AddSize("散景大小");
                break;
            case 16: // 幻光灵蝶舞
                AddRow("发光物体形态", new[] { "发光蝴蝶", "发光纸飞机", "发光水母", "发光千纸鹤" }, () => fxParams.Variant % 4, v => fxParams.Variant = v);
                AddColor("发光线条色", "冰蓝星光");
                AddDensity("数量密度");
                AddSpeed("飞行速度");
                AddSize("物体大小");
                break;
            case 17: // 圣诞冬夜礼
                AddRow("圣诞元素", new[] { "圣诞树 + 星尘", "金铃 + 拐杖糖", "圣诞派对" }, () => fxParams.Variant % 3, v => fxParams.Variant = v);
                AddDensity("元素密度");
                AddSpeed("飘落速度");
                AddSize("元素大小");
                break;
        }
    }

    private static Rect? GetCanvasImageBounds(ICanvasImage? active, CanvasBitmap? fallback)
    {
        if (active is CanvasBitmap cb) return new Rect(0, 0, cb.SizeInPixels.Width, cb.SizeInPixels.Height);
        if (active is CanvasRenderTarget crt) return new Rect(0, 0, crt.SizeInPixels.Width, crt.SizeInPixels.Height);
        if (fallback != null) return new Rect(0, 0, fallback.SizeInPixels.Width, fallback.SizeInPixels.Height);
        return null;
    }

    private static Color DarkenColor(Color c, float factor)
    {
        return Color.FromArgb(255,
            (byte)Math.Clamp((int)(c.R * factor), 8, 52),
            (byte)Math.Clamp((int)(c.G * factor), 8, 52),
            (byte)Math.Clamp((int)(c.B * factor), 10, 58));
    }

    private static Color BoostRisographInk(Color c, bool dark)
    {
        if (dark)
        {
            return Color.FromArgb(255,
                (byte)Math.Clamp((int)(c.R * 0.55), 18, 86),
                (byte)Math.Clamp((int)(c.G * 0.55), 24, 96),
                (byte)Math.Clamp((int)(c.B * 0.85 + 24), 48, 168));
        }
        return Color.FromArgb(255,
            (byte)Math.Clamp(c.R + 48, 185, 242),
            (byte)Math.Clamp((int)(c.G * 0.68), 54, 132),
            (byte)Math.Clamp((int)(c.B * 0.65), 58, 138));
    }

    private static bool HasCjk(string s) => s.Any(ch => ch >= 0x4E00 && ch <= 0x9FFF);

    private static string FormatTime(double sec)
    {
        if (sec <= 0 || double.IsNaN(sec)) return "00:00";
        int total = (int)Math.Round(sec);
        return $"{total / 60:00}:{total % 60:00}";
    }
}
