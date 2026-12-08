using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Runtime.Intrinsics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI;

namespace SpinoraNative;

/// <summary>
/// 1:1 port of `atrium-desktop/settings/Atrium.Settings/BarSettings.cs` Material parameters +
/// `GlassPreview.cs` + `Photo.cs` specimen renderer (`Hero` + `5x Loupe` + `Preset Swatches`),
/// wired live to all `LiquidGlassControl` surfaces across Spinora.
/// </summary>
public sealed class AtriumGlassMaterial
{
    public string Preset { get; set; } = "liquid";       // "liquid" | "frosted" | "custom"
    public double Transparency { get; set; } = 0.95;     // 0..1 (UI: 0..100 %)
    public double Blur { get; set; } = 0.50;             // 0..1 (UI: 0..100 %)
    public double Refraction { get; set; } = 30.0;       // 0..60 px
    public double Edge { get; set; } = 24.0;             // 1..80 px
    public double Dispersion { get; set; } = 0.30;       // 0..0.50 (UI: 0..50 %)
    public double Highlight { get; set; } = 0.80;        // 0..1 (UI: 0..100 %)
    public double Shadow { get; set; } = 0.30;           // 0..1 (UI: 0..100 %)
    public uint Tint { get; set; } = 0xFFFFFF;           // 0xRRGGBB
    public double TintStrength { get; set; } = 0.22;     // 0..1 (UI: 0..100 %, default light airy crystal)
    public bool FollowCoverTint { get; set; }            // Optional Spinora dynamic cover tint
    public string TextColor { get; set; } = "auto";      // "auto" | "light" | "dark"

    public static readonly (string Name, uint Rgb)[] TintChoices =
    {
        ("白色", 0xFFFFFF),
        ("暖白", 0xFFE6C8),
        ("冷蓝", 0xD3E6FF),
        ("玫瑰", 0xFFD0DC),
        ("薄荷", 0xCCF4E0),
        ("石墨", 0x2E3138),
    };

    public static AtriumGlassMaterial Liquid() => new();

    public static AtriumGlassMaterial Frosted() => new()
    {
        Preset = "frosted",
        Transparency = 0.80,
        Blur = 1.00,
        Refraction = 6.0,
        Edge = 10.0,
        Dispersion = 0.04,
        Highlight = 0.45,
        Shadow = 0.30,
        Tint = 0xF5F5FA,
        FollowCoverTint = false,
        TextColor = "auto",
    };

    public AtriumGlassMaterial Clone() => (AtriumGlassMaterial)MemberwiseClone();

    public void ApplyMaterialPreset(AtriumGlassMaterial src)
    {
        Preset = src.Preset;
        Transparency = src.Transparency;
        Blur = src.Blur;
        Refraction = src.Refraction;
        Edge = src.Edge;
        Dispersion = src.Dispersion;
        Highlight = src.Highlight;
        Shadow = src.Shadow;
        Tint = src.Tint;
    }

    public bool SameMaterial(AtriumGlassMaterial o) =>
        Math.Abs(Transparency - o.Transparency) < 1e-4 &&
        Math.Abs(Blur - o.Blur) < 1e-4 &&
        Math.Abs(Refraction - o.Refraction) < 1e-4 &&
        Math.Abs(Edge - o.Edge) < 1e-4 &&
        Math.Abs(Dispersion - o.Dispersion) < 1e-4 &&
        Math.Abs(Highlight - o.Highlight) < 1e-4 &&
        Math.Abs(Shadow - o.Shadow) < 1e-4 &&
        Tint == o.Tint;

    public string TintHexString => "#" + (Tint & 0xFFFFFFu).ToString("X6", CultureInfo.InvariantCulture);

    public static Color RgbToColor(uint rgb) =>
        Color.FromArgb(255, (byte)((rgb >> 16) & 0xFF), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF));

    public static uint ParseHexRgb(string? hex, uint fallback = 0xFFFFFF)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        ReadOnlySpan<char> s = hex.AsSpan().Trim();
        if (s.Length > 0 && s[0] == '#') s = s[1..];
        if (s.Length == 6 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint val))
            return val & 0xFFFFFFu;
        return fallback;
    }
}

public sealed record SliderThumbPreset(string Id, string Label, string PathData);

public static class AtriumGlassSettings
{
    public static AtriumGlassMaterial Current { get; private set; } = AtriumGlassMaterial.Liquid();
    public static uint Version { get; private set; } = 1;
    public static AtriumGlassMaterial PlayerCardCurrent { get; private set; } = AtriumGlassMaterial.Liquid();
    public static uint PlayerCardVersion { get; private set; } = 1;
    public static AtriumGlassMaterial IslandCurrent { get; private set; } = AtriumGlassMaterial.Liquid();
    public static uint IslandVersion { get; private set; } = 1;
    public static byte[]? LatestCoverBytes { get; private set; }
    public static Color LatestCoverTint { get; private set; } = Color.FromArgb(255, 142, 176, 255);

    public static string SliderThumbStyle { get; set; } = "note_single";
    public static string SliderThumbCustomPath { get; set; } = "";
    public static string MotionCoverSource { get; set; } = "auto"; // "auto" | "apple_only" | "tidal_only" | "static_only"
    public static bool MotionCoverExpandTall { get; set; }         // false = Scheme A 1:1 golden crop, true = full 3:4 tall expand
    public static string CoverCacheDir { get; set; } = "";         // empty = default %LOCALAPPDATA%\SpinoraNative\Cache\Covers
    public static string AppIconId { get; set; } = "cd";            // "cd" | "cd_case" | "gramophone" | "cassette" | "custom"
    public static string CustomAppIconPath { get; set; } = "";
    public static bool AutoCheckUpdates { get; set; } = true;
    public static bool AutoDownloadUpdates { get; set; } = false;
    public static bool IncludePrereleases { get; set; } = false;
    public static event Action? MotionCoverSettingsChanged;
    public static void NotifyMotionCoverSettingsChanged() => MotionCoverSettingsChanged?.Invoke();

    public static string GetEffectiveCoverCacheDir()
    {
        if (!string.IsNullOrWhiteSpace(CoverCacheDir))
        {
            return CoverCacheDir.Trim();
        }
        string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return System.IO.Path.Combine(localApp, "SpinoraNative", "Cache", "Covers");
    }

    public static readonly SliderThumbPreset[] SliderThumbPresets =
    {
        new("note_single", "单音符", "M 12 3 V 13.55 C 11.41 13.21 10.73 13 10 13 C 7.79 13 6 14.79 6 17 C 6 19.21 7.79 21 10 21 C 12.21 21 14 19.21 14 17 V 7 H 18 V 3 H 12 Z"),
        new("note_double", "双音符", "M 21 3 V 15.5 C 21 17.43 19.43 19 17.5 19 C 15.57 19 14 17.43 14 15.5 C 14 13.57 15.57 12 17.5 12 C 18.04 12 18.55 12.12 19 12.34 V 7.5 L 10 9.5 V 17.5 C 10 19.43 8.43 21 6.5 21 C 4.57 21 3 19.43 3 17.5 C 3 15.57 4.57 14 6.5 14 C 7.04 14 7.55 14.12 8 14.34 V 6 L 21 3 Z"),
        new("treble_clef", "高音谱", "M 13.5 2 C 11.6 2 10.5 3.8 10.5 6.2 C 10.5 7.4 10.9 8.7 11.4 9.8 C 9.2 11.4 7.5 13.4 7.5 15.8 C 7.5 18.3 9.5 20 12 20 C 12.7 20 13.4 19.8 14 19.5 L 14.5 22 L 16.3 21.6 L 15.6 18.4 C 16.9 17.3 17.6 15.7 17.6 14.1 C 17.6 11.7 15.8 10 13.5 10 C 13 10 12.5 10.1 12.1 10.3 L 11.7 8.4 C 13.4 7.1 15 5.6 15 3.8 C 15 2.7 14.4 2 13.5 2 Z M 13.2 4 C 13.5 4 13.7 4.3 13.7 4.7 C 13.7 5.6 12.8 6.6 11.6 7.5 C 11.4 6.8 11.3 6.2 11.3 5.7 C 11.3 4.6 12.2 4 13.2 4 Z M 12.4 12.1 C 12.8 11.9 13.2 11.8 13.6 11.8 C 14.9 11.8 15.8 12.8 15.8 14.1 C 15.8 15.2 15.3 16.1 14.5 16.8 L 13.3 12.1 Z M 11.8 12.4 L 13.1 17.5 C 12.7 17.7 12.3 17.9 11.8 17.9 C 10.4 17.9 9.4 16.9 9.4 15.5 C 9.4 14.2 10.4 13.2 11.8 12.4 Z"),
        new("sparkle", "星芒", "M 12 2 L 14.7 9.3 L 22 12 L 14.7 14.7 L 12 22 L 9.3 14.7 L 2 12 L 9.3 9.3 Z"),
        new("heart", "心动", "M 12 21.35 L 10.55 20.03 C 5.4 15.36 2 12.28 2 8.5 C 2 5.42 4.42 3 7.5 3 C 9.24 3 10.91 3.81 12 5.09 C 13.09 3.81 14.76 3 16.5 3 C 19.58 3 22 5.42 22 8.5 C 22 12.28 18.6 15.36 13.45 20.04 L 12 21.35 Z"),
        new("vinyl_disc", "唱片", "M 12 2 C 6.48 2 2 6.48 2 12 C 2 17.52 6.48 22 12 22 C 17.52 22 22 17.52 22 12 C 22 6.48 17.52 2 12 2 Z M 12 15 C 10.34 15 9 13.66 9 12 C 9 10.34 10.34 9 12 9 C 13.66 9 15 10.34 15 12 C 15 13.66 13.66 15 12 15 Z M 12 11 C 11.45 11 11 11.45 11 12 C 11 12.55 11.45 13 12 13 C 12.55 13 13 12.55 13 12 C 13 11.45 12.55 11 12 11 Z"),
        new("headphone", "耳机", "M 12 3 C 7.03 3 3 7.03 3 12 V 19 C 3 20.1 3.9 21 5 21 H 8 V 13 H 5 V 12 C 5 8.13 8.13 5 12 5 C 15.87 5 19 8.13 19 12 V 13 H 16 V 21 H 19 C 20.1 21 21 20.1 21 19 V 12 C 21 7.03 16.97 3 12 3 Z"),
        new("diamond", "菱钻", "M 12 2 L 21 12 L 12 22 L 3 12 Z"),
        new("moon", "弯月", "M 12.5 3 C 7.8 3 4 6.8 4 11.5 C 4 16.2 7.8 20 12.5 20 C 15.8 20 18.7 18.1 20.1 15.3 C 19.3 15.5 18.4 15.7 17.5 15.7 C 13.2 15.7 9.8 12.3 9.8 8 C 9.8 6.1 10.5 4.3 11.6 3 C 11.9 3 12.2 3 12.5 3 Z"),
        new("wave_drop", "水滴", "M 12 2 C 12 2 5 10.2 5 15 C 5 18.87 8.13 22 12 22 C 15.87 22 19 18.87 19 15 C 19 10.2 12 2 12 2 Z"),
    };

    public static event Action? Changed;
    public static event Action? PlayerCardChanged;
    public static event Action? IslandChanged;

    public static void SetLatestCoverBytes(byte[]? bytes)
    {
        LatestCoverBytes = bytes;
    }

    public static void SetLatestCoverTint(Color tint)
    {
        if (LatestCoverTint == tint) return;
        LatestCoverTint = tint;
        Version++;
        PlayerCardVersion++;
        IslandVersion++;
        Changed?.Invoke();
        PlayerCardChanged?.Invoke();
        IslandChanged?.Invoke();
    }

    private static AtriumGlassMaterial ParseMaterialWithPrefix(JsonElement r, string prefix)
    {
        var m = AtriumGlassMaterial.Liquid();
        if (r.TryGetProperty(prefix + "preset", out var p) && p.GetString() is { } ps)
            m.Preset = ps is "liquid" or "frosted" ? ps : "custom";
        if (r.TryGetProperty(prefix + "transparency", out var tr) && tr.TryGetDouble(out double trv))
            m.Transparency = Math.Clamp(trv, 0.0, 1.0);
        if (r.TryGetProperty(prefix + "blur", out var bl) && bl.TryGetDouble(out double blv))
            m.Blur = Math.Clamp(blv, 0.0, 1.0);
        if (r.TryGetProperty(prefix + "refraction", out var rf) && rf.TryGetDouble(out double rfv))
            m.Refraction = Math.Clamp(rfv, 0.0, 60.0);
        if (r.TryGetProperty(prefix + "edge", out var ed) && ed.TryGetDouble(out double edv))
            m.Edge = Math.Clamp(edv, 1.0, 80.0);
        if (r.TryGetProperty(prefix + "dispersion", out var dp) && dp.TryGetDouble(out double dpv))
            m.Dispersion = Math.Clamp(dpv, 0.0, 0.50);
        if (r.TryGetProperty(prefix + "highlight", out var hl) && hl.TryGetDouble(out double hlv))
            m.Highlight = Math.Clamp(hlv, 0.0, 1.0);
        if (r.TryGetProperty(prefix + "shadow", out var sh) && sh.TryGetDouble(out double shv))
            m.Shadow = Math.Clamp(shv, 0.0, 1.0);
        if (r.TryGetProperty(prefix + "tint", out var tn))
            m.Tint = AtriumGlassMaterial.ParseHexRgb(tn.GetString(), 0xFFFFFF);
        if (r.TryGetProperty(prefix + "tint_strength", out var tsVal) && tsVal.TryGetDouble(out double tsv))
            m.TintStrength = Math.Clamp(tsv, 0.0, 1.0);
        if (r.TryGetProperty(prefix + "follow_cover_tint", out var fc) && (fc.ValueKind == JsonValueKind.True || fc.ValueKind == JsonValueKind.False))
            m.FollowCoverTint = fc.GetBoolean();
        if (r.TryGetProperty(prefix + "text_color", out var tc) && tc.GetString() is { } tcs)
            m.TextColor = tcs is "light" or "dark" ? tcs : "auto";
        return m;
    }

    public static void LoadFromConfigJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            var mainMat = ParseMaterialWithPrefix(r, "glass_");
            var cardMat = r.TryGetProperty("card_glass_preset", out _)
                ? ParseMaterialWithPrefix(r, "card_glass_")
                : mainMat.Clone();
            var islandMat = ParseMaterialWithPrefix(r, "island_glass_");

            if (r.TryGetProperty("slider_thumb_style", out var ts) && ts.GetString() is { } tss && !string.IsNullOrWhiteSpace(tss))
                SliderThumbStyle = tss;
            if (r.TryGetProperty("slider_thumb_custom_path", out var tp) && tp.GetString() is { } tps)
                SliderThumbCustomPath = tps;
            if (r.TryGetProperty("motion_cover_source", out var mcs) && mcs.GetString() is { } mcss && !string.IsNullOrWhiteSpace(mcss))
                MotionCoverSource = mcss;
            if (r.TryGetProperty("motion_cover_expand_tall", out var mce) && (mce.ValueKind == JsonValueKind.True || mce.ValueKind == JsonValueKind.False))
                MotionCoverExpandTall = mce.GetBoolean();
            if (r.TryGetProperty("cover_cache_dir", out var ccd) && ccd.GetString() is { } ccds)
                CoverCacheDir = ccds.Trim();
            if (r.TryGetProperty("app_icon_id", out var aid) && aid.GetString() is { } aids && !string.IsNullOrWhiteSpace(aids))
                AppIconId = aids.Trim();
            if (r.TryGetProperty("app_icon_custom_path", out var aicp) && aicp.GetString() is { } aicps)
                CustomAppIconPath = aicps.Trim();
            if (r.TryGetProperty("auto_check_updates", out var acu) && (acu.ValueKind == JsonValueKind.True || acu.ValueKind == JsonValueKind.False))
                AutoCheckUpdates = acu.GetBoolean();
            if (r.TryGetProperty("auto_download_updates", out var adu) && (adu.ValueKind == JsonValueKind.True || adu.ValueKind == JsonValueKind.False))
                AutoDownloadUpdates = adu.GetBoolean();
            if (r.TryGetProperty("update_include_prereleases", out var uip) && (uip.ValueKind == JsonValueKind.True || uip.ValueKind == JsonValueKind.False))
                IncludePrereleases = uip.GetBoolean();

            ApplyLive(mainMat);
            ApplyPlayerCardLive(cardMat);
            ApplyIslandLive(islandMat);
        }
        catch { }
    }

    public static void ApplyLive(AtriumGlassMaterial next)
    {
        Current = next.Clone();
        Version++;
        Changed?.Invoke();
    }

    public static void ApplyPlayerCardLive(AtriumGlassMaterial next)
    {
        PlayerCardCurrent = next.Clone();
        PlayerCardVersion++;
        PlayerCardChanged?.Invoke();
    }

    public static void ApplyIslandLive(AtriumGlassMaterial next)
    {
        IslandCurrent = next.Clone();
        IslandVersion++;
        IslandChanged?.Invoke();
    }

    public static void PatchAndSaveConfig(Action<JsonObject> patcher)
    {
        try
        {
            string existing = NativeCore.ConsumeUtf8(NativeCore.spinora_l0_load_config_json());
            JsonObject obj = JsonNode.Parse(string.IsNullOrWhiteSpace(existing) ? "{}" : existing)?.AsObject()
                             ?? new JsonObject();
            patcher(obj);
            NativeCore.spinora_l0_save_config_json(obj.ToJsonString());
        }
        catch { }
    }
}

/// <summary>
/// Specimen photo generator & desktop wallpaper/album cover loader for the Atrium Material Settings preview stage.
/// </summary>
internal sealed class AtriumSpecimenPhoto
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SystemParametersInfoW(uint action, uint param, [Out] char[] value, uint winIni);

    private readonly int _w;
    private readonly int _h;
    private readonly byte[] _bgra;

    private AtriumSpecimenPhoto(int w, int h, byte[] bgra)
    {
        _w = w;
        _h = h;
        _bgra = bgra;
    }

    public static AtriumSpecimenPhoto Build(string kind)
    {
        if (kind == "wallpaper")
        {
            if (TryLoadWallpaper() is { } wp) return wp;
        }
        else if (kind == "cover")
        {
            if (TryLoadCover(AtriumGlassSettings.LatestCoverBytes) is { } cv) return cv;
        }
        return GenerateProcedural(kind);
    }

    private static AtriumSpecimenPhoto? TryLoadWallpaper()
    {
        try
        {
            string? path = null;
            char[] buf = new char[520];
            if (SystemParametersInfoW(0x0073, (uint)buf.Length, buf, 0))
            {
                int end = Array.IndexOf(buf, '\0');
                string cand = new(buf, 0, end < 0 ? buf.Length : end);
                if (cand.Length > 0 && File.Exists(cand)) path = cand;
            }
            if (path == null)
            {
                string transcoded = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Microsoft", "Windows", "Themes", "TranscodedWallpaper");
                if (File.Exists(transcoded)) path = transcoded;
            }
            if (path == null) return null;

            var file = StorageFile.GetFileFromPathAsync(path).AsTask().GetAwaiter().GetResult();
            using var stream = file.OpenReadAsync().AsTask().GetAwaiter().GetResult();
            return DecodeStream(stream);
        }
        catch
        {
            return null;
        }
    }

    private static AtriumSpecimenPhoto? TryLoadCover(byte[]? bytes)
    {
        if (bytes == null || bytes.Length < 64) return null;
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            stream.WriteAsync(bytes.AsBuffer()).AsTask().GetAwaiter().GetResult();
            stream.Seek(0);
            return DecodeStream(stream);
        }
        catch
        {
            return null;
        }
    }

    private static AtriumSpecimenPhoto? DecodeStream(IRandomAccessStream stream)
    {
        var decoder = BitmapDecoder.CreateAsync(stream).AsTask().GetAwaiter().GetResult();
        double k = Math.Min(1.0, 1280.0 / Math.Max(decoder.OrientedPixelWidth, decoder.OrientedPixelHeight));
        uint sw = (uint)Math.Max(1, Math.Round(decoder.PixelWidth * k));
        uint sh = (uint)Math.Max(1, Math.Round(decoder.PixelHeight * k));
        var t = new BitmapTransform
        {
            ScaledWidth = sw,
            ScaledHeight = sh,
            InterpolationMode = BitmapInterpolationMode.Fant,
        };
        bool turned = decoder.OrientedPixelWidth != decoder.PixelWidth;
        var data = decoder.GetPixelDataAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Ignore,
            t,
            ExifOrientationMode.RespectExifOrientation,
            ColorManagementMode.DoNotColorManage).AsTask().GetAwaiter().GetResult();
        byte[] raw = data.DetachPixelData();
        for (int i = 3; i < raw.Length; i += 4) raw[i] = 255;
        return turned ? new AtriumSpecimenPhoto((int)sh, (int)sw, raw) : new AtriumSpecimenPhoto((int)sw, (int)sh, raw);
    }

    private static AtriumSpecimenPhoto GenerateProcedural(string kind)
    {
        const int W = 960, H = 540;
        byte[] px = new byte[W * H * 4];
        Parallel.For(0, H, y =>
        {
            float v = (y + 0.5f) / H;
            for (int x = 0; x < W; x++)
            {
                float u = (x + 0.5f) / W;
                Vector3 c = kind switch
                {
                    "paper" => EvalPaper(u, v),
                    "geometry" => EvalGeometry(u, v),
                    "layers" => EvalLayers(u, v),
                    _ => EvalFlow(u, v),
                };
                int i = (y * W + x) * 4;
                px[i + 0] = To8(c.Z);
                px[i + 1] = To8(c.Y);
                px[i + 2] = To8(c.X);
                px[i + 3] = 255;
            }
        });
        return new AtriumSpecimenPhoto(W, H, px);
    }

    private static Vector3 EvalFlow(float u, float v)
    {
        // High-contrast iridescent silk ribbons sweeping diagonally across the glass bar & top-right 5x Loupe corner!
        var bg = Vector3.Lerp(new Vector3(0.06f, 0.12f, 0.30f), new Vector3(0.16f, 0.07f, 0.28f), (u + v) * 0.5f);
        float dRibbon1 = (u * 0.92f + v * 0.64f) - 1.12f + 0.045f * MathF.Sin(u * 9.0f);
        float rib1 = MathF.Exp(-260f * dRibbon1 * dRibbon1);
        float dRibbon2 = (u * 0.88f + v * 0.68f) - 1.23f + 0.040f * MathF.Cos(u * 8.0f);
        float rib2 = MathF.Exp(-290f * dRibbon2 * dRibbon2);
        float waveBand = MathF.Exp(-18f * (v - 0.66f - 0.14f * MathF.Sin(u * 6.0f - 0.8f)) * (v - 0.66f - 0.14f * MathF.Sin(u * 6.0f - 0.8f)));
        bg = Vector3.Lerp(bg, new Vector3(0.18f, 0.68f, 0.98f), waveBand * 0.72f);
        bg = Vector3.Lerp(bg, new Vector3(0.99f, 0.45f, 0.74f), rib1 * 0.94f);
        bg = Vector3.Lerp(bg, new Vector3(1.00f, 0.86f, 0.36f), rib2 * 0.95f);
        return Vector3.Clamp(bg, Vector3.Zero, Vector3.One);
    }

    private static Vector3 EvalPaper(float u, float v)
    {
        // Bright warm editorial paper sheets (demonstrates auto Dark Ink #111317 + subtle bevel!)
        var baseCol = Vector3.Lerp(new Vector3(0.95f, 0.93f, 0.89f), new Vector3(0.86f, 0.83f, 0.78f), v);
        float diag1 = u * 0.85f + v * 0.52f;
        if (diag1 > 0.68f) baseCol = Vector3.Lerp(baseCol, new Vector3(0.74f, 0.79f, 0.86f), Math.Clamp((diag1 - 0.68f) * 28f, 0f, 1f));
        float diag2 = (1f - u) * 0.70f + v * 0.72f;
        if (diag2 > 0.82f) baseCol = Vector3.Lerp(baseCol, new Vector3(0.92f, 0.74f, 0.64f), Math.Clamp((diag2 - 0.82f) * 28f, 0f, 1f));
        // Subtle architectural grid lines to showcase edge refraction clearly on light paper
        float gx = MathF.Abs(((u * 18f) % 1f) - 0.5f), gy = MathF.Abs(((v * 10f) % 1f) - 0.5f);
        if (gx < 0.018f || gy < 0.018f) baseCol *= 0.86f;
        return Vector3.Clamp(baseCol, Vector3.Zero, Vector3.One);
    }

    private static Vector3 EvalGeometry(float u, float v)
    {
        // Crisp Bauhaus high-contrast diagonal stripes & circles right under the 5x Loupe rim!
        var c = new Vector3(0.11f, 0.13f, 0.18f);
        float stripe = ((u * 14f + v * 7f) % 1f + 1f) % 1f;
        if (stripe < 0.24f) c = new Vector3(0.96f, 0.97f, 0.99f);
        else if (stripe < 0.44f) c = new Vector3(0.22f, 0.58f, 0.98f);
        float d1 = MathF.Sqrt((u - 0.76f) * (u - 0.76f) * 3.1f + (v - 0.68f) * (v - 0.68f));
        if (d1 < 0.22f) c = Vector3.Lerp(new Vector3(0.99f, 0.42f, 0.32f), c, Math.Clamp((d1 - 0.212f) * 120f, 0f, 1f));
        float d2 = MathF.Sqrt((u - 0.32f) * (u - 0.32f) * 3.1f + (v - 0.72f) * (v - 0.72f));
        if (d2 < 0.19f) c = Vector3.Lerp(new Vector3(0.98f, 0.78f, 0.22f), c, Math.Clamp((d2 - 0.182f) * 120f, 0f, 1f));
        return Vector3.Clamp(c, Vector3.Zero, Vector3.One);
    }

    private static Vector3 EvalLayers(float u, float v)
    {
        var c = Vector3.Lerp(new Vector3(0.09f, 0.18f, 0.26f), new Vector3(0.06f, 0.10f, 0.18f), v);
        float waveA = 0.46f + 0.10f * MathF.Sin(u * 4.5f);
        if (v > waveA) c = Vector3.Lerp(c, new Vector3(0.16f, 0.52f, 0.68f), Math.Clamp((v - waveA) * 36f, 0f, 0.92f));
        float waveB = 0.63f + 0.09f * MathF.Cos(u * 5.6f - 0.8f);
        if (v > waveB) c = Vector3.Lerp(c, new Vector3(0.92f, 0.56f, 0.34f), Math.Clamp((v - waveB) * 36f, 0f, 0.90f));
        float waveC = 0.78f + 0.07f * MathF.Sin(u * 7.2f + 1.4f);
        if (v > waveC) c = Vector3.Lerp(c, new Vector3(0.32f, 0.22f, 0.58f), Math.Clamp((v - waveC) * 36f, 0f, 0.92f));
        return Vector3.Clamp(c, Vector3.Zero, Vector3.One);
    }

    public void Paint(byte[] dst, int pw, int ph, float artW, float artH, float x0, float y0, float ppd)
    {
        float s = MathF.Max(artW / _w, artH / _h);
        float ox = (artW - _w * s) * 0.5f;
        float oy = (artH - _h * s) * 0.62f;
        Parallel.For(0, ph, j =>
        {
            float v = (y0 + (j + 0.5f) / ppd - oy) / s;
            for (int i = 0; i < pw; i++)
            {
                float u = (x0 + (i + 0.5f) / ppd - ox) / s;
                var c = SampleBilinear(u, v);
                int o = (j * pw + i) * 4;
                dst[o + 0] = To8(c.Z);
                dst[o + 1] = To8(c.Y);
                dst[o + 2] = To8(c.X);
                dst[o + 3] = 255;
            }
        });
    }

    private Vector3 SampleBilinear(float u, float v)
    {
        u -= 0.5f; v -= 0.5f;
        float fu = MathF.Floor(u), fv = MathF.Floor(v), tu = u - fu, tv = v - fv;
        int x0 = Math.Clamp((int)fu, 0, _w - 1), y0 = Math.Clamp((int)fv, 0, _h - 1);
        int x1 = Math.Min(x0 + 1, _w - 1), y1 = Math.Min(y0 + 1, _h - 1);
        Vector3 a = Px(x0, y0), b = Px(x1, y0), c = Px(x0, y1), d = Px(x1, y1);
        a += (b - a) * tu;
        c += (d - c) * tu;
        return a + (c - a) * tv;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Vector3 Px(int x, int y)
    {
        int i = (y * _w + x) * 4;
        return new Vector3(_bgra[i + 2], _bgra[i + 1], _bgra[i]) * (1f / 255f);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte To8(float v) => (byte)(Math.Clamp(v, 0f, 1f) * 255f + 0.5f);
}

/// <summary>
/// Exact port of `Atrium.Settings/GlassPreview.cs` (`Backdrop` mip pyramid + `GlassRenderer`)
/// for rendering the live Material Hero specimen, true `5x` optical Loupe, and 3 Preset Swatches.
/// </summary>
internal sealed class AtriumBackdropPyramid
{
    public readonly int Width, Height;
    public readonly byte[][] Mips;
    public readonly int[] MipW, MipH;
    public byte[] Base => Mips[0];

    private AtriumBackdropPyramid(int w, int h, byte[][] mips, int[] mw, int[] mh)
    {
        Width = w; Height = h; Mips = mips; MipW = mw; MipH = mh;
    }

    public static AtriumBackdropPyramid Create(int pw, int ph, double artW, double artH, double x0, double y0, double ppd, AtriumSpecimenPhoto photo)
    {
        byte[] l0 = new byte[pw * ph * 4];
        photo.Paint(l0, pw, ph, (float)artW, (float)artH, (float)x0, (float)y0, (float)ppd);

        var mips = new List<byte[]> { l0 };
        var mw = new List<int> { pw };
        var mh = new List<int> { ph };
        while (mw[^1] > 1 || mh[^1] > 1)
        {
            byte[] src = mips[^1];
            int sw = mw[^1], sh = mh[^1];
            int w = Math.Max(1, (sw + 1) / 2), h = Math.Max(1, (sh + 1) / 2);
            byte[] dst = new byte[w * h * 4];
            void Row(int y)
            {
                int y0r = Math.Min(2 * y, sh - 1), y1r = Math.Min(2 * y + 1, sh - 1);
                for (int x = 0; x < w; x++)
                {
                    int x0r = Math.Min(2 * x, sw - 1), x1r = Math.Min(2 * x + 1, sw - 1);
                    int a = (y0r * sw + x0r) * 4, b = (y0r * sw + x1r) * 4, c = (y1r * sw + x0r) * 4, d = (y1r * sw + x1r) * 4;
                    int o = (y * w + x) * 4;
                    dst[o + 0] = (byte)((src[a + 0] + src[b + 0] + src[c + 0] + src[d + 0] + 2) / 4);
                    dst[o + 1] = (byte)((src[a + 1] + src[b + 1] + src[c + 1] + src[d + 1] + 2) / 4);
                    dst[o + 2] = (byte)((src[a + 2] + src[b + 2] + src[c + 2] + src[d + 2] + 2) / 4);
                    dst[o + 3] = 255;
                }
            }
            if (w * h > 4096) Parallel.For(0, h, Row);
            else for (int y = 0; y < h; y++) Row(y);
            mips.Add(dst); mw.Add(w); mh.Add(h);
        }
        return new AtriumBackdropPyramid(pw, ph, mips.ToArray(), mw.ToArray(), mh.ToArray());
    }
}

internal readonly record struct AtriumPreviewSpec(
    float Radius, float Edge, float Refract, float Dispersion, float BlurLod, float BlurMix,
    float TintMix, Vector3 Tint, float Highlight, float Shadow, float Inset)
{
    public const double InsetDip = 14.0;

    public static AtriumPreviewSpec For(AtriumGlassMaterial s, double cornerRadiusDip, double scale, double maxRimPx = 9999.0)
    {
        float tr, tg, tb;
        if (s.FollowCoverTint)
        {
            var c = AtriumGlassSettings.LatestCoverTint;
            tr = c.R / 255f;
            tg = c.G / 255f;
            tb = c.B / 255f;
        }
        else
        {
            tr = ((s.Tint >> 16) & 0xFF) / 255f;
            tg = ((s.Tint >> 8) & 0xFF) / 255f;
            tb = (s.Tint & 0xFF) / 255f;
        }
        float strength = (float)Math.Clamp(s.TintStrength, 0.0, 1.0);
        tr = 1f + (tr - 1f) * strength;
        tg = 1f + (tg - 1f) * strength;
        tb = 1f + (tb - 1f) * strength;
        float clampedEdge = (float)Math.Clamp(Math.Min(s.Edge * scale, maxRimPx), 2.0, 80.0 * Math.Max(scale, 1.0));
        float clampedRefract = (float)Math.Min(s.Refraction * scale, maxRimPx);
        return new AtriumPreviewSpec(
            Radius: (float)(cornerRadiusDip * scale),
            Edge: clampedEdge,
            Refract: clampedRefract,
            Dispersion: (float)s.Dispersion,
            BlurLod: Math.Max(0f, (float)(1.0 + 4.5 * s.Blur + Math.Log2(Math.Max(scale, 0.125)))),
            BlurMix: (float)Math.Min(1.0, s.Blur * 4.0),
            TintMix: (float)(1.0 - s.Transparency),
            Tint: new Vector3(tr, tg, tb),
            Highlight: (float)s.Highlight,
            Shadow: (float)s.Shadow,
            Inset: (float)Math.Round(InsetDip * scale));
    }
}

internal static class AtriumPreviewRenderer
{
    private static readonly Vector2 Light = new(-0.6f, -0.8f);

    public static void DrawComposite(AtriumBackdropPyramid bg, byte[] dst, int winX, int winY, int winW, int winH, AtriumPreviewSpec p)
    {
        int y0 = Math.Max(0, -winY), y1 = Math.Min(winH, bg.Height - winY);
        if (y1 <= y0 || winW <= 0) return;
        Parallel.For(y0, y1, ly => Row(bg, dst, bg.Width, winX, winY, false, winX, winY, winW, winH, p, ly));
    }

    public static void DrawOverlay(AtriumBackdropPyramid bg, byte[] dst, int winX, int winY, int winW, int winH, AtriumPreviewSpec p)
    {
        int y0 = Math.Max(0, -winY), y1 = Math.Min(winH, bg.Height - winY);
        if (y1 <= y0 || winW <= 0) return;
        Parallel.For(y0, y1, ly => Row(bg, dst, winW, 0, 0, true, winX, winY, winW, winH, p, ly));
    }

    public static float MeanLuma(byte[] bgra, int stride, int x0, int y0, int x1, int y1)
    {
        double sum = 0; int n = 0;
        for (int y = Math.Max(0, y0); y < y1; y += 2)
        {
            for (int x = Math.Max(0, x0); x < x1; x += 3)
            {
                int i = (y * stride + x) * 4;
                if (i + 3 >= bgra.Length) break;
                sum += 0.0722 * bgra[i] + 0.7152 * bgra[i + 1] + 0.2126 * bgra[i + 2];
                n++;
            }
        }
        return n == 0 ? 0.5f : (float)(sum / n / 255.0);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Row(AtriumBackdropPyramid bg, byte[] dst, int stride, int dstX, int dstY, bool overlay,
                            int winX, int winY, int winW, int winH, AtriumPreviewSpec p, int ly)
    {
        float w = winW, h = winH, inset = p.Inset;
        float bx = w * 0.5f - inset, by = h * 0.5f - inset;
        float r = MathF.Min(p.Radius, MathF.Min(bx, by));
        var corner = AtriumCornerProfile.For(bx * 2, by * 2, r);
        float py = ly + 0.5f, cy = py - h * 0.5f;
        float shadowK = 1f / MathF.Max(inset * 0.35f, 1f);
        float edge = MathF.Max(p.Edge, 1f);
        float blurStep = MathF.Pow(2f, p.BlurLod) * 0.75f;
        float sheenT = Sat(1f - (py - inset) / MathF.Max(2f * by, 1f));
        float sheen = p.Highlight * 0.045f * sheenT * sheenT;
        int xs = Math.Max(0, -winX), xe = Math.Min(winW, bg.Width - winX);
        int rowBase = (dstY + ly) * stride + dstX;
        bool needSharp = p.BlurMix < 1f, needSoft = p.BlurMix > 0f;

        for (int lx = xs; lx < xe; lx++)
        {
            float px = lx + 0.5f, cx = px - w * 0.5f;
            float d = Sd(cx, cy, bx, by, r, corner);
            float ds = Sd(cx, cy - inset * 0.25f, bx, by, r, corner);
            float shadowA = d >= 0 ? p.Shadow * MathF.Exp(-MathF.Max(ds, 0) * shadowK) : 0;
            int di = (rowBase + lx) * 4;

            if (d > 1.5f)
            {
                if (shadowA > 0.002f)
                {
                    if (overlay) { dst[di + 3] = To8(shadowA); continue; }
                    float k = 1f - shadowA;
                    dst[di + 0] = (byte)(dst[di + 0] * k + 0.5f);
                    dst[di + 1] = (byte)(dst[di + 1] * k + 0.5f);
                    dst[di + 2] = (byte)(dst[di + 2] * k + 0.5f);
                }
                continue;
            }

            const float Eps = 1f;
            float gx = Sd(cx + Eps, cy, bx, by, r, corner) - Sd(cx - Eps, cy, bx, by, r, corner);
            float gy = Sd(cx, cy + Eps, bx, by, r, corner) - Sd(cx, cy - Eps, bx, by, r, corner);
            float gl = MathF.Sqrt(gx * gx + gy * gy);
            float nx = 0, ny = 0;
            if (gl > 1e-5f) { nx = gx / gl; ny = gy / gl; }

            float aa = MathF.Max(MathF.Abs(nx) + MathF.Abs(ny), 1e-3f);
            float edgeDistance = corner.Edge(MathF.Abs(cx) - bx + corner.Reach, MathF.Abs(cy) - by + corner.Reach);
            float cov = d < -2f ? 1f : Sat(0.5f - edgeDistance / aa);
            if (cov <= 0f)
            {
                if (shadowA > 0.002f)
                {
                    if (overlay) { dst[di + 3] = To8(shadowA); continue; }
                    float k = 1f - shadowA;
                    dst[di + 0] = (byte)(dst[di + 0] * k + 0.5f);
                    dst[di + 1] = (byte)(dst[di + 1] * k + 0.5f);
                    dst[di + 2] = (byte)(dst[di + 2] * k + 0.5f);
                }
                continue;
            }

            float depth = MathF.Max(-d, 0f);
            float t = Sat(1f - depth / edge);
            float profile = 1f - MathF.Sqrt(Sat(1f - t * t));
            float ox = -nx * p.Refract * profile, oy = -ny * p.Refract * profile;

            float ix = px + winX, iy = py + winY;
            Vector3 sharp = default, soft = default;
            if (needSharp)
            {
                if (ox == 0f && oy == 0f) sharp = Tex(bg, ix, iy, 0f);
                else sharp = new Vector3(
                    Tex(bg, ix + ox * (1f + p.Dispersion), iy + oy * (1f + p.Dispersion), 0f).X,
                    Tex(bg, ix + ox, iy + oy, 0f).Y,
                    Tex(bg, ix + ox * (1f - p.Dispersion), iy + oy * (1f - p.Dispersion), 0f).Z);
            }
            if (needSoft)
            {
                float bx0 = ix + ox, by0 = iy + oy;
                soft = Tex(bg, bx0, by0, p.BlurLod) * 0.4f
                     + (Tex(bg, bx0 + blurStep, by0, p.BlurLod)
                      + Tex(bg, bx0 - blurStep, by0, p.BlurLod)
                      + Tex(bg, bx0, by0 + blurStep, p.BlurLod)
                      + Tex(bg, bx0, by0 - blurStep, p.BlurLod)) * 0.15f;
            }
            Vector3 col = !needSoft ? sharp : !needSharp ? soft : sharp + (soft - sharp) * p.BlurMix;

            float luma = 0.2126f * col.X + 0.7152f * col.Y + 0.0722f * col.Z;
            col = (new Vector3(luma) + (col - new Vector3(luma)) * (1f + 0.22f * p.Highlight)) * (1f + 0.04f * p.Highlight);

            Vector3 envBase = Vector3.Max(col, new Vector3(0.06f));
            float envMax = MathF.Max(envBase.X, MathF.Max(envBase.Y, envBase.Z));
            Vector3 envNorm = envBase / MathF.Max(envMax, 1e-4f);
            Vector3 dynamicEnvRim = Vector3.One + ((envNorm + (Vector3.One - envNorm) * 0.42f) - Vector3.One) * 0.58f;

            float tintMax = MathF.Max(p.Tint.X, MathF.Max(p.Tint.Y, p.Tint.Z));
            float tintMin = MathF.Min(p.Tint.X, MathF.Min(p.Tint.Y, p.Tint.Z));
            float tintNonWhite = Sat(MathF.Max((tintMax - tintMin) * 1.35f, (1f - tintMax) * 0.90f));
            float absGain = 0.45f + 0.65f * p.TintMix;
            var absorption = new Vector3(
                MathF.Exp(-(1f - p.Tint.X) * absGain),
                MathF.Exp(-(1f - p.Tint.Y) * absGain),
                MathF.Exp(-(1f - p.Tint.Z) * absGain));
            Vector3 transmitted = col * absorption;
            float washMix = Sat(p.TintMix + tintNonWhite * 0.10f * (1f - p.TintMix));
            col = transmitted + (p.Tint - transmitted) * washMix;

            float ndl = nx * Light.X + ny * Light.Y;
            float lit = Sat(ndl);
            float litWide = MathF.Pow(lit, 1.85f);
            float litCore = MathF.Pow(lit, 5.5f);
            float backShade = MathF.Pow(Sat(-ndl), 1.55f);
            float rimLine = Smoothstep(0f, 0.95f, depth) * (1f - Smoothstep(0.95f, 2.85f, depth));
            float glow = Sat(1f - depth / (edge * 1.5f));
            Vector3 rimTint = dynamicEnvRim + (p.Tint - dynamicEnvRim) * (0.45f * tintNonWhite);

            // Strictly directional light-facing specular rim; back side sinks softly into shadow
            col += rimTint * (
                p.Highlight * rimLine * (0.92f * litWide + 0.68f * litCore)
                + p.Highlight * glow * glow * litWide * 0.22f
                + sheen);
            col *= 1f - backShade * rimLine * (0.28f + 0.14f * p.Shadow);
            col *= 1f - backShade * glow * (0.10f + 0.08f * p.Shadow);

            float band = Smoothstep(0f, edge * 0.5f, depth) * (1f - Smoothstep(edge * 0.5f, edge * 1.3f, depth));
            col *= 1f - 0.045f * band * backShade;
            col = Vector3.Clamp(col, Vector3.Zero, Vector3.One);

            float a = cov + (1f - cov) * shadowA;
            if (overlay)
            {
                dst[di + 0] = To8(col.Z * cov);
                dst[di + 1] = To8(col.Y * cov);
                dst[di + 2] = To8(col.X * cov);
                dst[di + 3] = To8(a);
            }
            else
            {
                float inv = 1f - a;
                dst[di + 0] = To8(col.Z * cov + dst[di + 0] / 255f * inv);
                dst[di + 1] = To8(col.Y * cov + dst[di + 1] / 255f * inv);
                dst[di + 2] = To8(col.X * cov + dst[di + 2] / 255f * inv);
                dst[di + 3] = 255;
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Sd(float x, float y, float bx, float by, float r, AtriumCornerProfile corner)
    {
        r = corner.Reach;
        float qx = MathF.Abs(x) - bx + r, qy = MathF.Abs(y) - by + r;
        if (MathF.Min(qx, qy) <= 0f) return MathF.Max(qx, qy) - r;
        if (r <= 0f) return MathF.Sqrt(qx * qx + qy * qy);
        float n = MathF.Sqrt(qx * qx + qy * qy), vx = 0f, vy = 0f, fx = 0f, fy = 0f;
        for (int i = 0; i < 2; i++)
        {
            vx = qx / n; vy = qy / n;
            float a = corner.A;
            float xx = vx * vx, yy = vy * vy, dx = a + (1f - a) * xx, dy = a + (1f - a) * yy;
            fx = 2f * vx * xx * (2f * a + (1f - a) * xx) / (dx * dx);
            fy = 2f * vy * yy * (2f * a + (1f - a) * yy) / (dy * dy);
            n *= 1f + (xx * xx / dx + yy * yy / dy - 1f) / MathF.Max(vx * fx + vy * fy, 1e-12f);
        }
        return (n - r) * (vx * fx + vy * fy) / MathF.Max(MathF.Sqrt(fx * fx + fy * fy), 1e-12f);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Sat(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Smoothstep(float a, float b, float x)
    {
        float t = Sat((x - a) / MathF.Max(b - a, 1e-6f));
        return t * t * (3f - 2f * t);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte To8(float v) => (byte)(Sat(v) * 255f + 0.5f);

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static Vector3 Tex(AtriumBackdropPyramid bg, float x, float y, float lod)
    {
        int maxL = bg.Mips.Length - 1;
        if (lod <= 0f) return Bilerp(bg, 0, x, y);
        if (lod >= maxL) return Bilerp(bg, maxL, x, y);
        int l0 = (int)lod;
        float f = lod - l0;
        var a = Bilerp(bg, l0, x, y);
        return f < 1e-3f ? a : a + (Bilerp(bg, l0 + 1, x, y) - a) * f;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector3 Bilerp(AtriumBackdropPyramid bg, int level, float x, float y)
    {
        byte[] m = bg.Mips[level];
        int w = bg.MipW[level], h = bg.MipH[level];
        float s = 1f / (1 << level);
        x = x * s - 0.5f; y = y * s - 0.5f;
        float fx = MathF.Floor(x), fy = MathF.Floor(y);
        float tx = x - fx, ty = y - fy;
        int x0 = Math.Clamp((int)fx, 0, w - 1), y0 = Math.Clamp((int)fy, 0, h - 1);
        int x1 = Math.Clamp((int)fx + 1, 0, w - 1), y1 = Math.Clamp((int)fy + 1, 0, h - 1);
        var a = Pixel(m, (y0 * w + x0) * 4);
        var b = Pixel(m, (y0 * w + x1) * 4);
        var c = Pixel(m, (y1 * w + x0) * 4);
        var d = Pixel(m, (y1 * w + x1) * 4);
        a += (b - a) * tx;
        c += (d - c) * tx;
        var col = (a + (c - a) * ty) * (1f / 255f);
        return new Vector3(col.Z, col.Y, col.X);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector4 Pixel(byte[] pixels, int offset)
    {
        uint bgra = Unsafe.ReadUnaligned<uint>(ref pixels[offset]);
        return Vector128.ConvertToSingle(Vector128.WidenLower(Vector128.WidenLower(Vector128.CreateScalarUnsafe(bgra).AsByte()))).AsVector4();
    }
}

internal sealed class AtriumLatestWorker<T> where T : class
{
    private readonly Action<T> _run;
    private readonly object _lock = new();
    private T? _next;
    private bool _busy;
    private bool _stopped;

    public AtriumLatestWorker(Action<T> run) => _run = run;

    public void Post(T job)
    {
        lock (_lock)
        {
            if (_stopped) return;
            _next = job;
            if (_busy) return;
            _busy = true;
        }
        Task.Run(Loop);
    }

    public void Stop()
    {
        lock (_lock)
        {
            _stopped = true;
            _next = null;
        }
    }

    private void Loop()
    {
        while (true)
        {
            T job;
            lock (_lock)
            {
                if (_next == null) { _busy = false; return; }
                job = _next;
                _next = null;
            }
            try { _run(job); } catch { }
        }
    }
}
