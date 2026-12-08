using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using System;
using System.Numerics;
using Windows.Foundation;
using Windows.UI;

namespace SpinoraNative;

public sealed class OpticalFxParams
{
    public int Density { get; set; } = 1;       // 0 = 稀疏, 1 = 适中, 2 = 繁密
    public float Speed { get; set; } = 1.0f;    // 0.5 / 1.0 / 1.6
    public float Size { get; set; } = 1.0f;     // 0.75 / 1.0 / 1.35
    public float Opacity { get; set; } = 0.85f; // 0.45 / 0.85 / 1.0
    public int Placement { get; set; } = 0;     // 0 = 全画幅, 1 = 偏歌词/文字区, 2 = 四周边缘
    public int Direction { get; set; } = 0;     // 0 = 自然飘落, 1 = 斜向微风, 2 = 上浮升腾
    public int ColorScheme { get; set; } = 0;   // 0 = 经典, 1 = 粉紫, 2 = 冰蓝, 3 = 暖金, 4 = 霓虹
    public int Variant { get; set; } = 0;       // 物种/形态变体 (如花瓣/雪人/纸飞机/水母/漏光方案)
    public bool AvoidCover { get; set; } = true;// 不允许在封面区域内叠加特效

    public OpticalFxParams Clone() => new()
    {
        Density = Density,
        Speed = Speed,
        Size = Size,
        Opacity = Opacity,
        Placement = Placement,
        Direction = Direction,
        ColorScheme = ColorScheme,
        Variant = Variant,
        AvoidCover = AvoidCover,
    };
}

public static class PremiumVisualFxEngine
{
    // 严格 5 字命名，无序号、直观好懂，共 18 种（含圣诞专属限时特效）
    public static readonly (string Label, string Sub)[] FxSpecs =
    {
        ("原生静谧画", "无额外光效叠加，纯粹保留专辑画面与纸面肌理"),
        ("星芒流星雨", "Bling 闪烁星芒、发光流星划过与星尘，自动避让歌词"),
        ("呼吸星云光", "大小与饱和度各异的多层流体光团与呼吸微粒"),
        ("微光彩虹环", "淡淡的折射微弱彩虹与发光彩虹光圈"),
        ("浮动乐谱音", "防重合排布的多样景深乐谱音符与符头"),
        ("落樱纷飞舞", "逼真 3D 翻滚花瓣，可选樱花瓣/玫瑰/山茶花/整朵"),
        ("冬日初雪夜", "大散景雪团、六角冰晶与可爱雪人等冬季元素"),
        ("盛夏萤火虫", "李萨如曲线游弋荧光、尾迹与多色呼吸辉光"),
        ("玻璃雨滴落", "真实物理挂壁水珠、下滑水痕、折射暗影与涟漪"),
        ("极光幕布舞", "真实垂直谐波极光流体，优先萦绕歌词氛围区"),
        ("胶片暖漏光", "动态游走的 35mm 暖红/青橙/紫粉多方案漏光光晕"),
        ("宽银幕耀斑", "高逼真电影水平拉丝耀斑与多重六角光圈鬼影"),
        ("水波流动影", "逼真流动的多层折射水波焦散光网与光斑"),
        ("碎金箔飘落", "3D 翻转碎金/玫瑰金/银箔与瞬时星点闪烁"),
        ("午后百叶光", "真实斜射体积光柱、柔和百叶影与丁达尔微尘"),
        ("都市霓虹灯", "纯正城市夜色六角/圆形彩色散景灯火与色散边环"),
        ("幻光灵蝶舞", "发光线条轮廓的 3D 翻滚蝴蝶/纸飞机/水母/千纸鹤"),
        ("圣诞冬夜礼", "【圣诞限定】发光圣诞树、金铃、拐杖糖与冬夜星尘"),
    };

    public static void RenderFx(
        CanvasDevice device,
        CanvasDrawingSession ds,
        int outW,
        int outH,
        double phase,
        int fxIndex,
        Color ink,
        Color accent,
        OpticalFxParams? fxParams = null,
        Rect? coverAvoidRect = null,
        Rect? lyricAvoidRect = null)
    {
        if (fxIndex <= 0) return;
        var opt = fxParams ?? new OpticalFxParams();
        double speedMult = Math.Clamp(opt.Speed, 0.35f, 2.2f);
        double p = ((phase * speedMult % 1.0) + 1.0) % 1.0;
        double omega = p * Math.PI * 2.0;
        bool isLightCanvas = (0.2126 * ink.R + 0.7152 * ink.G + 0.0722 * ink.B) < 128.0;

        // If user enabled "AvoidCover" and this layout has a discrete cover box, exclude it via geometry clip
        CanvasActiveLayer? avoidLayer = null;
        if (opt.AvoidCover && coverAvoidRect is { Width: > 8, Height: > 8 } cRect)
        {
            using var fullG = CanvasGeometry.CreateRectangle(device, new Rect(0, 0, outW, outH));
            using var coverG = CanvasGeometry.CreateRoundedRectangle(device, cRect, 12f, 12f);
            using var clipped = fullG.CombineWith(coverG, Matrix3x2.Identity, CanvasGeometryCombine.Exclude);
            avoidLayer = ds.CreateLayer(1.0f, clipped);
        }

        try
        {
            switch (fxIndex)
            {
                case 1:  Draw01StarburstMeteors(device, ds, outW, outH, p, omega, isLightCanvas, opt, lyricAvoidRect); break;
                case 2:  Draw02EtherealNebula(device, ds, outW, outH, p, omega, accent, isLightCanvas, opt); break;
                case 3:  Draw03FaintRainbowHalo(device, ds, outW, outH, p, omega, isLightCanvas, opt); break;
                case 4:  Draw04FloatingNotes(device, ds, outW, outH, p, omega, ink, accent, opt); break;
                case 5:  Draw05SakuraPetals(device, ds, outW, outH, p, omega, opt); break;
                case 6:  Draw06WinterSnowNight(device, ds, outW, outH, p, omega, isLightCanvas, opt); break;
                case 7:  Draw07MidsummerFireflies(device, ds, outW, outH, p, omega, isLightCanvas, opt); break;
                case 8:  Draw08RaindropGlass(device, ds, outW, outH, p, omega, isLightCanvas, opt); break;
                case 9:  Draw09AuroraCurtain(device, ds, outW, outH, p, omega, isLightCanvas, opt, lyricAvoidRect); break;
                case 10: Draw10AnimatedFilmLeaks(device, ds, outW, outH, p, omega, isLightCanvas, opt); break;
                case 11: Draw11AnamorphicFlare(device, ds, outW, outH, p, omega, accent, isLightCanvas, opt); break;
                case 12: Draw12LiquidCaustics(device, ds, outW, outH, p, omega, accent, isLightCanvas, opt); break;
                case 13: Draw13FoilShimmer(device, ds, outW, outH, p, omega, opt); break;
                case 14: Draw14AfternoonBlinds(device, ds, outW, outH, p, omega, isLightCanvas, opt); break;
                case 15: Draw15CityNeonBokeh(device, ds, outW, outH, p, omega, accent, isLightCanvas, opt); break;
                case 16: Draw16GlowingLineFlyers(device, ds, outW, outH, p, omega, accent, isLightCanvas, opt); break;
                case 17: Draw17ChristmasLimited(device, ds, outW, outH, p, omega, isLightCanvas, opt); break;
            }
        }
        finally
        {
            avoidLayer?.Dispose();
        }
    }

    private static (float X, float Y) MapPlacement(int placement, float nx, float ny, int w, int h, Rect? lyricRect = null)
    {
        if (placement == 1 && lyricRect is { Width: > 40, Height: > 40 } lr)
        {
            return ((float)(lr.X + nx * lr.Width), (float)(lr.Y + ny * lr.Height));
        }
        if (placement == 2)
        {
            // Bias toward outer perimeter margins
            float px = nx < 0.5f ? nx * 0.34f : 0.66f + (nx - 0.5f) * 0.68f;
            float py = ny < 0.5f ? ny * 0.34f : 0.66f + (ny - 0.5f) * 0.68f;
            return (px * w, py * h);
        }
        return (nx * w, ny * h);
    }

    private static Color ResolveSchemeColor(int scheme, Color fallback, int slot)
    {
        return scheme switch
        {
            1 => slot % 2 == 0 ? Color.FromArgb(255, 255, 175, 224) : Color.FromArgb(255, 206, 165, 255),
            2 => slot % 2 == 0 ? Color.FromArgb(255, 130, 226, 255) : Color.FromArgb(255, 175, 245, 255),
            3 => slot % 2 == 0 ? Color.FromArgb(255, 255, 224, 148) : Color.FromArgb(255, 255, 194, 120),
            4 => slot % 2 == 0 ? Color.FromArgb(255, 80, 255, 225) : Color.FromArgb(255, 255, 92, 198),
            _ => fallback,
        };
    }

    // 01 · 星芒流星雨 (Bling-bling 发光星芒 + 流星划过，避开歌词核心区)
    private static void Draw01StarburstMeteors(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, bool isLight, OpticalFxParams opt, Rect? lyricRect)
    {
        float minS = Math.Min(w, h);
        float op = opt.Opacity;
        int starCount = opt.Density == 0 ? 28 : (opt.Density == 2 ? 72 : 48);
        int heroCount = opt.Density == 0 ? 5 : (opt.Density == 2 ? 13 : 9);
        var prevBlend = ds.Blend;
        if (!isLight) ds.Blend = CanvasBlend.Add;

        // Twinkling stardust
        for (int i = 0; i < starCount; i++)
        {
            var (sx, sy) = MapPlacement(opt.Placement, Hash(i, 1), Hash(i, 2), w, h, lyricRect);
            float twinkle = 0.2f + 0.8f * MathF.Pow(0.5f + 0.5f * MathF.Sin((float)(omega * (1 + i % 3) + Hash(i, 3) * 6.283f)), 3f);
            float r = minS * (0.0014f + Hash(i, 4) * 0.0024f) * opt.Size;
            Color baseC = ResolveSchemeColor(opt.ColorScheme, isLight ? Color.FromArgb(255, 210, 165, 72) : Color.FromArgb(255, 255, 250, 236), i);
            ds.FillCircle(sx, sy, r, Color.FromArgb((byte)(215 * twinkle * op), baseC.R, baseC.G, baseC.B));
        }

        // Shooting meteors across space
        int meteorCount = opt.Density == 0 ? 2 : (opt.Density == 2 ? 5 : 3);
        for (int m = 0; m < meteorCount; m++)
        {
            float mt = (float)((phase + Hash(m, 91)) % 1.0);
            if (mt > 0.65f) continue;
            float prog = mt / 0.65f;
            float fade = MathF.Sin(prog * MathF.PI);
            float startX = (0.15f + Hash(m, 92) * 0.75f) * w;
            float startY = (0.05f + Hash(m, 93) * 0.35f) * h;
            float dx = -w * 0.38f * prog;
            float dy = h * 0.28f * prog;
            Vector2 head = new(startX + dx, startY + dy);
            Vector2 tail = head + new Vector2(minS * 0.14f, -minS * 0.10f);
            Color mc = ResolveSchemeColor(opt.ColorScheme, Color.FromArgb(255, 255, 250, 235), m);
            using var trail = new CanvasLinearGradientBrush(device, Color.FromArgb((byte)(230 * fade * op), 255, 255, 255), Color.FromArgb(0, mc.R, mc.G, mc.B))
            {
                StartPoint = head,
                EndPoint = tail,
            };
            ds.DrawLine(head, tail, trail, Math.Max(1.6f, minS * 0.0036f * opt.Size));
            ds.FillCircle(head, Math.Max(2f, minS * 0.0055f * opt.Size), Color.FromArgb((byte)(255 * fade * op), 255, 255, 255));
        }

        // Bling-bling diamond starbursts (avoiding lyric text center)
        for (int i = 0; i < heroCount; i++)
        {
            float nx = 0.07f + Hash(i + 100, 1) * 0.86f;
            float ny = 0.07f + Hash(i + 100, 2) * 0.86f;
            var (cx, cy) = MapPlacement(opt.Placement, nx, ny, w, h, null);
            if (lyricRect is { Width: > 20 } lr && lr.Contains(new Point(cx, cy)))
            {
                cy = ny < 0.5f ? Math.Max(minS * 0.05f, (float)lr.Y - minS * 0.04f) : Math.Min(h - minS * 0.05f, (float)lr.Bottom + minS * 0.04f);
            }
            bool isHero = i < 3;
            float t = (float)(omega * (isHero ? 1 : 2) + Hash(i + 100, 3) * 6.283f);
            float pulse = 0.35f + 0.65f * MathF.Pow(0.5f + 0.5f * MathF.Sin(t), 2.1f);
            float sz = minS * (isHero ? 0.056f : 0.030f) * (0.72f + 0.42f * pulse) * opt.Size;
            Vector2 center = new(cx, cy);
            Color starCol = ResolveSchemeColor(opt.ColorScheme, isLight ? Color.FromArgb(255, 225, 185, 92) : Color.FromArgb(255, 255, 250, 236), i);

            using (var corona = new CanvasRadialGradientBrush(device, Color.FromArgb((byte)(145 * pulse * op), starCol.R, starCol.G, starCol.B), Color.FromArgb(0, starCol.R, starCol.G, starCol.B))
            {
                Center = center, RadiusX = sz, RadiusY = sz
            })
            {
                ds.FillCircle(center, sz, corona);
            }

            float rot = (float)(Math.Sin(omega + i) * 0.10);
            var prevXf = ds.Transform;
            ds.Transform = Matrix3x2.CreateRotation(rot, center) * prevXf;
            using (var mainStar = CreateDiamondStarGeometry(device, center, sz, isHero ? 2.5f : 1.6f, 0.085f))
                ds.FillGeometry(mainStar, Color.FromArgb((byte)(225 * pulse * op), starCol.R, starCol.G, starCol.B));
            if (isHero)
            {
                ds.Transform = Matrix3x2.CreateRotation(rot + MathF.PI * 0.25f, center) * prevXf;
                using var subStar = CreateDiamondStarGeometry(device, center, sz * 0.58f, 1.0f, 0.10f);
                ds.FillGeometry(subStar, Color.FromArgb((byte)(165 * pulse * op), 240, 248, 255));
            }
            ds.Transform = prevXf;
            ds.FillCircle(center, Math.Max(1.6f, sz * 0.10f), Color.FromArgb((byte)(250 * pulse * op), 255, 255, 255));
        }

        ds.Blend = prevBlend;
    }

    // 02 · 呼吸星云光 (大小不一、饱和度各异的流体光团与呼吸微粒)
    private static void Draw02EtherealNebula(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, Color accent, bool isLight, OpticalFxParams opt)
    {
        float minS = Math.Min(w, h);
        float op = opt.Opacity;
        var prevBlend = ds.Blend;
        if (!isLight) ds.Blend = CanvasBlend.Add;

        int orbCount = opt.Density == 0 ? 4 : (opt.Density == 2 ? 9 : 6);
        for (int i = 0; i < orbCount; i++)
        {
            float satMix = 0.25f + 0.75f * Hash(i, 12); // Varied saturation!
            Color baseCol = ResolveSchemeColor(opt.ColorScheme, accent, i);
            byte r = (byte)Math.Clamp((int)(baseCol.R * satMix + 235 * (1f - satMix)), 0, 255);
            byte g = (byte)Math.Clamp((int)(baseCol.G * satMix + 235 * (1f - satMix)), 0, 255);
            byte b = (byte)Math.Clamp((int)(baseCol.B * satMix + 245 * (1f - satMix)), 0, 255);

            float ang = (float)(omega + i * 1.37f);
            float ox = (0.14f + Hash(i, 13) * 0.72f) * w + MathF.Cos(ang) * minS * 0.08f;
            float oy = (0.14f + Hash(i, 14) * 0.72f) * h + MathF.Sin(ang * 1.1f) * minS * 0.07f;
            float breath = 0.75f + 0.35f * MathF.Sin((float)(omega * (1 + i % 2) + i));
            float rad = minS * (0.12f + Hash(i, 15) * 0.28f) * opt.Size * breath; // Varied sizes!

            using var orb = new CanvasRadialGradientBrush(device, new[]
            {
                new CanvasGradientStop(0.0f, Color.FromArgb((byte)((isLight ? 44 : 68) * op), r, g, b)),
                new CanvasGradientStop(0.55f, Color.FromArgb((byte)((isLight ? 16 : 26) * op), r, g, b)),
                new CanvasGradientStop(1.0f, Color.FromArgb(0, r, g, b)),
            })
            {
                Center = new Vector2(ox, oy), RadiusX = rad, RadiusY = rad
            };
            ds.FillCircle(ox, oy, rad, orb);
        }

        int moteCount = opt.Density == 0 ? 18 : (opt.Density == 2 ? 46 : 30);
        for (int i = 0; i < moteCount; i++)
        {
            float px = (Hash(i, 16) * w + MathF.Sin((float)(omega + i)) * minS * 0.04f + w) % w;
            float py = (Hash(i, 17) * h + MathF.Cos((float)(omega + i * 0.7)) * minS * 0.04f + h) % h;
            float rad = minS * (0.002f + Hash(i, 18) * 0.007f) * opt.Size;
            float alpha = (0.25f + 0.75f * MathF.Pow(0.5f + 0.5f * MathF.Sin((float)(omega * 2 + i)), 2f)) * op;
            Color mc = ResolveSchemeColor(opt.ColorScheme, Color.FromArgb(255, 255, 248, 240), i);
            ds.FillCircle(px, py, rad, Color.FromArgb((byte)(155 * alpha), mc.R, mc.G, mc.B));
        }

        ds.Blend = prevBlend;
    }

    // 03 · 微光彩虹环 (淡淡的折射彩虹 + 微弱发光彩虹光圈，可调大小/粗细/位置/透明度/光圈色)
    private static void Draw03FaintRainbowHalo(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, bool isLight, OpticalFxParams opt)
    {
        float minS = Math.Min(w, h);
        float op = opt.Opacity * 0.58f; // Kept faint and ethereal!
        var prevBlend = ds.Blend;
        if (!isLight) ds.Blend = CanvasBlend.Add;

        var (hx, hy) = MapPlacement(opt.Placement, 0.5f + 0.14f * MathF.Cos((float)omega), 0.42f + 0.10f * MathF.Sin((float)omega), w, h);
        float haloR = minS * 0.28f * opt.Size;
        float thick = Math.Max(4f, minS * 0.036f * opt.Size);
        float glowPulse = 0.75f + 0.25f * MathF.Sin((float)omega * 2f);

        Color[] spectrum =
        {
            Color.FromArgb(255, 255, 130, 150),
            Color.FromArgb(255, 255, 210, 130),
            Color.FromArgb(255, 165, 245, 185),
            Color.FromArgb(255, 135, 215, 255),
            Color.FromArgb(255, 195, 155, 255),
        };

        // Faint soft-glowing circular rainbow halo ring
        for (int b = 0; b < spectrum.Length; b++)
        {
            Color sc = opt.ColorScheme > 0 ? ResolveSchemeColor(opt.ColorScheme, spectrum[b], b) : spectrum[b];
            float r = haloR + (b - 2) * thick * 0.38f;
            ds.DrawCircle(hx, hy, r, Color.FromArgb((byte)(56 * op * glowPulse), sc.R, sc.G, sc.B), thick * 0.55f);
        }

        // Subtle diagonal refracted prism band
        float bandW = minS * 0.14f * opt.Size;
        Vector2 p0 = new(hx - minS * 0.45f, hy + minS * 0.22f);
        Vector2 p1 = new(hx + minS * 0.45f, hy - minS * 0.22f);
        for (int b = 0; b < spectrum.Length; b++)
        {
            Color sc = opt.ColorScheme > 0 ? ResolveSchemeColor(opt.ColorScheme, spectrum[b], b) : spectrum[b];
            float off = (b - 2) * bandW * 0.22f;
            ds.DrawLine(p0.X, p0.Y + off, p1.X, p1.Y + off, Color.FromArgb((byte)(34 * op * glowPulse), sc.R, sc.G, sc.B), bandW * 0.35f);
        }

        ds.Blend = prevBlend;
    }

    // 04 · 浮动乐谱音 (防重合网格分布的多样乐谱音符)
    private static void Draw04FloatingNotes(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, Color ink, Color accent, OpticalFxParams opt)
    {
        float minS = Math.Min(w, h);
        float op = opt.Opacity;
        int cols = opt.Density == 0 ? 3 : (opt.Density == 2 ? 5 : 4);
        int rows = opt.Density == 0 ? 3 : (opt.Density == 2 ? 4 : 3);
        int idx = 0;

        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                // Stratified jittered grid prevents overlaps!
                float cellX = (c + 0.22f + Hash(idx, 20) * 0.56f) / cols;
                float cellY = (r + 0.22f + Hash(idx, 21) * 0.56f) / rows;
                var (bx, by) = MapPlacement(opt.Placement, cellX, cellY, w, h);

                float drift = (float)Math.Sin(omega + idx * 0.85) * minS * 0.028f;
                float rise = opt.Direction == 2 ? (float)(-phase * minS * 0.08) : (opt.Direction == 1 ? (float)(phase * minS * 0.06) : 0f);
                float x = bx + (opt.Direction == 1 ? rise : drift);
                float y = by + (opt.Direction == 2 ? rise : MathF.Cos((float)(omega + idx)) * minS * 0.022f);
                float sz = minS * (0.022f + Hash(idx, 22) * 0.018f) * opt.Size;
                float rot = (float)(Math.Sin(omega + idx) * 0.14);

                Color noteCol = ResolveSchemeColor(opt.ColorScheme, idx % 3 == 0 ? accent : ink, idx);
                byte a = (byte)((115 + 75 * (0.5f + 0.5f * MathF.Sin((float)(omega + idx)))) * op);

                var prevXf = ds.Transform;
                ds.Transform = Matrix3x2.CreateRotation(rot, new Vector2(x, y)) * prevXf;
                using var note = CreateMusicalNoteGeometry(device, x, y, sz, idx % 3);
                ds.FillGeometry(note, Color.FromArgb(a, noteCol.R, noteCol.G, noteCol.B));
                ds.Transform = prevXf;
                idx++;
            }
        }
    }

    // 05 · 落樱纷飞舞 (逼真 3D 翻滚花瓣 / 花朵变体)
    private static void Draw05SakuraPetals(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, OpticalFxParams opt)
    {
        float minS = Math.Min(w, h);
        float op = opt.Opacity;
        int count = opt.Density == 0 ? 14 : (opt.Density == 2 ? 36 : 24);
        float dirX = opt.Direction == 1 ? -0.45f : (opt.Direction == 2 ? 0.12f : -0.25f);

        for (int i = 0; i < count; i++)
        {
            float z = Hash(i, 30);
            float t = (float)((Hash(i, 31) + phase * (0.75 + z * 0.5)) % 1.0);
            float fade = MathF.Sin(t * MathF.PI);
            float ny = opt.Direction == 2 ? (1.06f - t * 1.12f) : (-0.06f + t * 1.12f);
            float nx = (Hash(i, 32) + t * dirX + 2.0f) % 1.0f;
            var (x, y) = MapPlacement(opt.Placement, nx, ny, w, h);
            x += MathF.Sin((float)(omega * 2 + i)) * minS * 0.025f;

            float sz = minS * (0.012f + z * 0.018f) * opt.Size;
            float spin = (float)(omega * (1 + i % 2) + Hash(i, 33) * 6.283f);
            float flip = 0.25f + 0.75f * MathF.Abs(MathF.Cos(spin * 0.5f + i));

            var prevXf = ds.Transform;
            ds.Transform = Matrix3x2.CreateScale(flip, 1.0f) * Matrix3x2.CreateRotation(spin) * Matrix3x2.CreateTranslation(x, y) * prevXf;

            byte a = (byte)(fade * (150 + z * 95) * op);
            (Color cTop, Color cBot) = opt.Variant switch
            {
                1 => (Color.FromArgb(a, 245, 72, 104), Color.FromArgb(a, 165, 22, 54)),   // 玫瑰花瓣
                2 => (Color.FromArgb(a, 255, 253, 248), Color.FromArgb(a, 232, 222, 210)), // 白山茶花
                _ => (Color.FromArgb(a, 255, 242, 247), Color.FromArgb(a, 246, 164, 194)), // 樱花
            };

            if (opt.Variant == 3) // Full 5-petal blossom
            {
                for (int k = 0; k < 5; k++)
                {
                    ds.Transform = Matrix3x2.CreateRotation(spin + k * MathF.PI * 0.4f) * Matrix3x2.CreateTranslation(x, y) * prevXf;
                    using var p5 = CreateSakuraPetalGeometry(device, sz * 0.72f);
                    ds.FillGeometry(p5, cBot);
                }
                ds.FillCircle(0, 0, sz * 0.16f, Color.FromArgb(a, 255, 220, 140));
            }
            else
            {
                using var petal = CreateSakuraPetalGeometry(device, sz);
                using var grad = new CanvasLinearGradientBrush(device, cTop, cBot) { StartPoint = new Vector2(0, -sz), EndPoint = new Vector2(0, sz) };
                ds.FillGeometry(petal, grad);
                ds.DrawGeometry(petal, Color.FromArgb((byte)(a * 0.42f), 255, 255, 255), Math.Max(0.7f, sz * 0.05f));
            }
            ds.Transform = prevXf;
        }
    }

    // 06 · 冬日初雪夜 (雪团、六角冰晶 + 可选雪人等冬季元素)
    private static void Draw06WinterSnowNight(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, bool isLight, OpticalFxParams opt)
    {
        float minS = Math.Min(w, h);
        float op = opt.Opacity;
        Color snow = isLight ? Color.FromArgb(255, 185, 206, 232) : Color.FromArgb(255, 246, 250, 255);
        int flakeCnt = opt.Density == 0 ? 22 : (opt.Density == 2 ? 56 : 38);

        for (int i = 0; i < flakeCnt; i++)
        {
            float t = (float)((Hash(i, 40) + phase) % 1.0);
            float y = -h * 0.04f + t * h * 1.08f;
            float x = Hash(i, 41) * w + MathF.Sin((float)(omega + i * 0.7f)) * minS * 0.018f;
            float r = minS * (0.002f + Hash(i, 42) * 0.0025f) * opt.Size;
            ds.FillCircle(x, y, r, Color.FromArgb((byte)(MathF.Sin(t * MathF.PI) * 165 * op), snow.R, snow.G, snow.B));
        }

        int cryCnt = opt.Density == 0 ? 6 : (opt.Density == 2 ? 16 : 11);
        for (int i = 0; i < cryCnt; i++)
        {
            float t = (float)((Hash(i + 50, 40) + phase) % 1.0);
            float y = -h * 0.06f + t * h * 1.12f;
            float x = Hash(i + 50, 41) * w + MathF.Cos((float)(omega + i)) * minS * 0.025f;
            float sz = minS * (0.010f + Hash(i + 50, 42) * 0.010f) * opt.Size;
            float fade = MathF.Sin(t * MathF.PI);
            var prevXf = ds.Transform;
            ds.Transform = Matrix3x2.CreateRotation((float)(omega * (i % 2 == 0 ? 1 : -1) + i), new Vector2(x, y)) * prevXf;
            using var crystal = CreateSnowflakeCrystalGeometry(device, new Vector2(x, y), sz);
            ds.DrawGeometry(crystal, Color.FromArgb((byte)(fade * 195 * op), snow.R, snow.G, snow.B), Math.Max(1.0f, sz * 0.11f));
            ds.Transform = prevXf;
        }

        // Optional charming winter snowmen (Variant == 1)
        if (opt.Variant == 1)
        {
            for (int s = 0; s < 2; s++)
            {
                float sx = s == 0 ? w * 0.14f : w * 0.86f;
                float sy = h * 0.86f + MathF.Sin((float)(omega + s)) * minS * 0.005f;
                float rBot = minS * 0.024f * opt.Size;
                float rTop = rBot * 0.68f;
                byte sa = (byte)(185 * op);
                ds.FillCircle(sx, sy, rBot, Color.FromArgb(sa, snow.R, snow.G, snow.B));
                ds.FillCircle(sx, sy - rBot - rTop * 0.72f, rTop, Color.FromArgb(sa, snow.R, snow.G, snow.B));
                ds.FillRectangle(sx - rTop * 0.85f, sy - rBot * 0.9f, rTop * 1.7f, rTop * 0.28f, Color.FromArgb(sa, 220, 68, 68));
            }
        }
    }

    // 07 · 盛夏萤火虫
    private static void Draw07MidsummerFireflies(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, bool isLight, OpticalFxParams opt)
    {
        float minS = Math.Min(w, h);
        float op = opt.Opacity;
        var prevBlend = ds.Blend;
        if (!isLight) ds.Blend = CanvasBlend.Add;

        int count = opt.Density == 0 ? 12 : (opt.Density == 2 ? 32 : 22);
        for (int i = 0; i < count; i++)
        {
            float p0 = Hash(i, 50) * 6.28318f;
            float cx = (0.08f + Hash(i, 51) * 0.84f) * w + MathF.Sin((float)(omega * (1 + i % 2) + p0)) * minS * 0.068f;
            float cy = (0.12f + Hash(i, 52) * 0.78f) * h + MathF.Cos((float)(omega * (1 + (i + 1) % 3) + p0 * 1.3f)) * minS * 0.058f;
            float glow = MathF.Pow(0.5f + 0.5f * MathF.Sin((float)(omega * (1 + i % 2) + Hash(i, 53) * 6.283f)), 2.5f);
            float r = minS * (0.016f + Hash(i, 54) * 0.024f) * (0.65f + 0.55f * glow) * opt.Size;

            Color fc = ResolveSchemeColor(opt.ColorScheme, Color.FromArgb(255, 198, 255, 110), i);
            using var bloom = new CanvasRadialGradientBrush(device, new[]
            {
                new CanvasGradientStop(0.0f, Color.FromArgb((byte)(245 * glow * op), 255, 255, 235)),
                new CanvasGradientStop(0.26f, Color.FromArgb((byte)(170 * glow * op), fc.R, fc.G, fc.B)),
                new CanvasGradientStop(1.0f, Color.FromArgb(0, fc.R, fc.G, fc.B)),
            })
            {
                Center = new Vector2(cx, cy), RadiusX = r, RadiusY = r
            };
            ds.FillCircle(cx, cy, r, bloom);
        }

        ds.Blend = prevBlend;
    }

    // 08 · 玻璃雨滴落 (物理挂壁水珠 + 向下滑落水痕 + 底部折射暗影 + 涟漪)
    private static void Draw08RaindropGlass(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, bool isLight, OpticalFxParams opt)
    {
        float minS = Math.Min(w, h);
        float op = opt.Opacity;
        int dropCount = opt.Density == 0 ? 12 : (opt.Density == 2 ? 32 : 20);

        for (int i = 0; i < dropCount; i++)
        {
            float slideT = (float)((Hash(i, 60) + phase * (i % 3 == 0 ? 1.0 : 0.25)) % 1.0);
            float rx = (0.06f + Hash(i, 61) * 0.88f) * w + MathF.Sin((float)(slideT * 9f + i)) * minS * 0.004f;
            float ry = (0.06f + slideT * 0.88f) * h;
            float r = minS * (0.006f + Hash(i, 62) * 0.011f) * opt.Size;

            // Physical water trail above sliding droplet
            if (i % 3 == 0)
            {
                float trailLen = r * 7.5f;
                using var streak = new CanvasLinearGradientBrush(device, Color.FromArgb((byte)(70 * op), 235, 245, 255), Color.FromArgb(0, 235, 245, 255))
                {
                    StartPoint = new Vector2(rx, ry),
                    EndPoint = new Vector2(rx, ry - trailLen),
                };
                ds.DrawLine(rx, ry, rx, ry - trailLen, streak, Math.Max(1.2f, r * 0.45f));
            }

            // Bottom refraction shadow + translucent lens body + top crescent specular highlight
            ds.FillCircle(rx, ry + r * 0.28f, r * 1.08f, Color.FromArgb((byte)(85 * op), 8, 12, 22));
            ds.FillCircle(rx, ry, r, Color.FromArgb((byte)(52 * op), 225, 240, 255));
            ds.DrawCircle(rx, ry, r, Color.FromArgb((byte)(120 * op), 255, 255, 255), Math.Max(0.8f, r * 0.14f));
            ds.FillCircle(rx - r * 0.30f, ry - r * 0.30f, Math.Max(1.2f, r * 0.26f), Color.FromArgb((byte)(230 * op), 255, 255, 255));
        }

        // Glass ripple rings
        for (int i = 0; i < 4; i++)
        {
            float rt = (float)((phase + Hash(i, 65)) % 1.0);
            float rr = minS * (0.02f + rt * 0.09f) * opt.Size;
            float cx = (0.18f + Hash(i, 66) * 0.64f) * w;
            float cy = (0.20f + Hash(i, 67) * 0.60f) * h;
            ds.DrawCircle(cx, cy, rr, Color.FromArgb((byte)((1f - rt) * 85 * op), 220, 242, 255), Math.Max(1.0f, minS * 0.002f));
        }
    }

    // 09 · 极光幕布舞 (真实垂直谐波极光流体，优先萦绕歌词区)
    private static void Draw09AuroraCurtain(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, bool isLight, OpticalFxParams opt, Rect? lyricRect)
    {
        float minS = Math.Min(w, h);
        float op = opt.Opacity;
        var prevBlend = ds.Blend;
        if (!isLight) ds.Blend = CanvasBlend.Add;

        Rect zone = (opt.Placement == 1 && lyricRect is { Width: > 60 } lr) ? lr : new Rect(0, 0, w, h * 0.72);
        int ribbons = opt.Density == 0 ? 12 : (opt.Density == 2 ? 28 : 20);
        for (int i = 0; i < ribbons; i++)
        {
            float u = i / (float)Math.Max(1, ribbons - 1);
            float x = (float)(zone.X + u * zone.Width + Math.Sin(omega + u * 5.0) * minS * 0.03f);
            float yTop = (float)(zone.Y + Math.Sin(omega * 2.0 + u * 6.0) * minS * 0.04f);
            float yBot = (float)(zone.Y + zone.Height * (0.65f + 0.25f * Math.Cos(omega + u * 4.0)));
            float colW = Math.Max(6f, (float)zone.Width / ribbons * 1.45f) * opt.Size;

            Color c1 = ResolveSchemeColor(opt.ColorScheme, Color.FromArgb(255, 65, 245, 175), i);
            Color c2 = ResolveSchemeColor(opt.ColorScheme, Color.FromArgb(255, 168, 95, 255), i + 1);
            using var grad = new CanvasLinearGradientBrush(device, new[]
            {
                new CanvasGradientStop(0.0f, Color.FromArgb(0, c1.R, c1.G, c1.B)),
                new CanvasGradientStop(0.35f, Color.FromArgb((byte)(58 * op), c1.R, c1.G, c1.B)),
                new CanvasGradientStop(0.75f, Color.FromArgb((byte)(38 * op), c2.R, c2.G, c2.B)),
                new CanvasGradientStop(1.0f, Color.FromArgb(0, c2.R, c2.G, c2.B)),
            })
            {
                StartPoint = new Vector2(x, yTop), EndPoint = new Vector2(x, yBot)
            };
            ds.FillRectangle(x - colW * 0.5f, yTop, colW, Math.Max(8f, yBot - yTop), grad);
        }

        ds.Blend = prevBlend;
    }

    // 10 · 胶片暖漏光 (动态游走 35mm 多方案漏光)
    private static void Draw10AnimatedFilmLeaks(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, bool isLight, OpticalFxParams opt)
    {
        float minS = Math.Min(w, h);
        float op = opt.Opacity;
        var prevBlend = ds.Blend;
        if (!isLight) ds.Blend = CanvasBlend.Add;

        (Color cA, Color cB) = opt.Variant switch
        {
            1 => (Color.FromArgb(255, 255, 140, 62), Color.FromArgb(255, 58, 212, 224)), // 青橙电影
            2 => (Color.FromArgb(255, 232, 92, 198), Color.FromArgb(255, 128, 86, 255)), // 复古紫粉
            _ => (Color.FromArgb(255, 255, 92, 42), Color.FromArgb(255, 255, 178, 68)),  // 暖红琥珀
        };

        float lx = w * (0.12f + 0.18f * MathF.Sin((float)omega));
        float ly = h * (0.20f + 0.25f * MathF.Cos((float)omega));
        float rad1 = minS * 0.52f * opt.Size;
        float breath = 0.72f + 0.28f * MathF.Sin((float)omega * 2f);

        using (var g1 = new CanvasRadialGradientBrush(device, Color.FromArgb((byte)(125 * breath * op), cA.R, cA.G, cA.B), Color.FromArgb(0, cA.R, cA.G, cA.B))
        {
            Center = new Vector2(lx, ly), RadiusX = rad1, RadiusY = rad1 * 1.25f
        })
        {
            ds.FillRectangle(0, 0, w, h, g1);
        }

        float rx = w * (0.88f - 0.16f * MathF.Cos((float)omega));
        float ry = h * (0.78f - 0.20f * MathF.Sin((float)omega));
        using (var g2 = new CanvasRadialGradientBrush(device, Color.FromArgb((byte)(105 * breath * op), cB.R, cB.G, cB.B), Color.FromArgb(0, cB.R, cB.G, cB.B))
        {
            Center = new Vector2(rx, ry), RadiusX = rad1 * 0.9f, RadiusY = rad1
        })
        {
            ds.FillRectangle(0, 0, w, h, g2);
        }

        ds.Blend = prevBlend;
    }

    // 11 · 宽银幕耀斑 (电影水平拉丝 + 多重六角/八角光圈鬼影)
    private static void Draw11AnamorphicFlare(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, Color accent, bool isLight, OpticalFxParams opt)
    {
        float minS = Math.Min(w, h);
        float op = opt.Opacity;
        var prevBlend = ds.Blend;
        if (!isLight) ds.Blend = CanvasBlend.Add;

        Vector2 src = new(w * (0.22f + 0.14f * MathF.Sin((float)omega)), h * (0.24f + 0.06f * MathF.Cos((float)omega)));
        Color flareCol = ResolveSchemeColor(opt.ColorScheme, Color.FromArgb(255, 118, 192, 255), 0);

        float streakW = w * 0.88f * opt.Size;
        float streakH = Math.Max(4f, minS * 0.016f * opt.Size);
        using (var streak = new CanvasLinearGradientBrush(device, new[]
        {
            new CanvasGradientStop(0.0f, Color.FromArgb(0, flareCol.R, flareCol.G, flareCol.B)),
            new CanvasGradientStop(0.5f, Color.FromArgb((byte)(165 * op), 240, 250, 255)),
            new CanvasGradientStop(1.0f, Color.FromArgb(0, flareCol.R, flareCol.G, flareCol.B)),
        })
        {
            StartPoint = new Vector2(src.X - streakW * 0.5f, src.Y),
            EndPoint = new Vector2(src.X + streakW * 0.5f, src.Y),
        })
        {
            ds.FillRectangle(src.X - streakW * 0.5f, src.Y - streakH * 0.5f, streakW, streakH, streak);
        }

        // Hexagonal / octagonal aperture ghosts along optical axis
        Vector2 center = new(w * 0.5f, h * 0.5f);
        Vector2 axis = center - src;
        float[] tStops = { 0.35f, 0.72f, 1.18f, 1.55f, 1.88f };
        for (int i = 0; i < tStops.Length; i++)
        {
            Vector2 gp = src + axis * tStops[i];
            float gr = minS * (0.018f + (i % 3) * 0.014f) * opt.Size;
            Color gc = ResolveSchemeColor(opt.ColorScheme, i % 2 == 0 ? flareCol : accent, i);
            using var poly = CreateRegularPolygonGeometry(device, gp, gr, i % 2 == 0 ? 6 : 8, (float)omega * 0.2f);
            ds.FillGeometry(poly, Color.FromArgb((byte)(42 * op), gc.R, gc.G, gc.B));
            ds.DrawGeometry(poly, Color.FromArgb((byte)(85 * op), gc.R, gc.G, gc.B), Math.Max(1f, gr * 0.08f));
        }

        ds.Blend = prevBlend;
    }

    // 12 · 水波流动影 (逼真流动焦散水波光网)
    private static void Draw12LiquidCaustics(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, Color accent, bool isLight, OpticalFxParams opt)
    {
        float minS = Math.Min(w, h);
        float op = opt.Opacity;
        var prevBlend = ds.Blend;
        if (!isLight) ds.Blend = CanvasBlend.Add;

        int waveCount = opt.Density == 0 ? 6 : (opt.Density == 2 ? 12 : 9);
        for (int i = 0; i < waveCount; i++)
        {
            float baseY = h * ((i + 0.5f) / waveCount);
            using var pb = new CanvasPathBuilder(device);
            int steps = 16;
            for (int s = 0; s <= steps; s++)
            {
                float u = s / (float)steps;
                float x = u * w;
                float y = baseY + MathF.Sin((float)(omega * 2.0 + u * 8.0 + i * 1.1)) * minS * 0.032f
                                + MathF.Cos((float)(omega - u * 5.0 + i * 0.7)) * minS * 0.018f;
                if (s == 0) pb.BeginFigure(x, y);
                else pb.AddLine(x, y);
            }
            pb.EndFigure(CanvasFigureLoop.Open);
            using var geom = CanvasGeometry.CreatePath(pb);
            Color wc = ResolveSchemeColor(opt.ColorScheme, Color.FromArgb(255, 168, 236, 255), i);
            ds.DrawGeometry(geom, Color.FromArgb((byte)(44 * op), wc.R, wc.G, wc.B), Math.Max(2f, minS * 0.012f * opt.Size));
            ds.DrawGeometry(geom, Color.FromArgb((byte)(75 * op), 245, 252, 255), Math.Max(1f, minS * 0.0025f * opt.Size));
        }

        ds.Blend = prevBlend;
    }

    // 13 · 碎金箔飘落 (3D 翻转金箔/玫瑰金/银箔 + 闪耀星点)
    private static void Draw13FoilShimmer(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, OpticalFxParams opt)
    {
        float minS = Math.Min(w, h);
        float op = opt.Opacity;
        int count = opt.Density == 0 ? 18 : (opt.Density == 2 ? 44 : 30);

        for (int i = 0; i < count; i++)
        {
            float t = (float)((Hash(i, 70) + phase * (0.7 + Hash(i, 71) * 0.6)) % 1.0);
            float fade = MathF.Sin(t * MathF.PI);
            float x = (Hash(i, 72) + MathF.Sin((float)(omega + i)) * 0.03f) * w;
            float y = -h * 0.05f + t * h * 1.1f;
            float sz = minS * (0.007f + Hash(i, 73) * 0.012f) * opt.Size;
            float spin = (float)(omega * (1 + i % 2) + i);
            float flip = 0.22f + 0.78f * MathF.Abs(MathF.Cos(spin));
            float glint = MathF.Pow(MathF.Abs(MathF.Cos(spin)), 6f);

            Color fc = opt.Variant switch
            {
                1 => Color.FromArgb((byte)(fade * 225 * op), 246, 178, 176), // 玫瑰金
                2 => Color.FromArgb((byte)(fade * 225 * op), 228, 236, 248), // 银箔
                _ => Color.FromArgb((byte)(fade * 235 * op), 238, 198, 112), // 香槟金
            };

            var prevXf = ds.Transform;
            ds.Transform = Matrix3x2.CreateScale(flip, 1.0f) * Matrix3x2.CreateRotation(spin) * Matrix3x2.CreateTranslation(x, y) * prevXf;
            using var foil = CreateIrregularFoilGeometry(device, sz, i);
            ds.FillGeometry(foil, fc);
            ds.Transform = prevXf;

            if (glint > 0.65f)
            {
                using var star = CreateDiamondStarGeometry(device, new Vector2(x, y), sz * 1.8f, 1.2f, 0.1f);
                ds.FillGeometry(star, Color.FromArgb((byte)(fade * 210 * glint * op), 255, 252, 240));
            }
        }
    }

    // 14 · 午后百叶光 (真实斜射体积光柱 + 柔和百叶条 + 丁达尔微尘)
    private static void Draw14AfternoonBlinds(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, bool isLight, OpticalFxParams opt)
    {
        float minS = Math.Min(w, h);
        float op = opt.Opacity;
        var prevBlend = ds.Blend;
        if (!isLight) ds.Blend = CanvasBlend.Add;

        Color sun = ResolveSchemeColor(opt.ColorScheme, isLight ? Color.FromArgb(255, 255, 224, 158) : Color.FromArgb(255, 255, 232, 184), 0);
        int slats = 6;
        float sway = MathF.Sin((float)omega) * minS * 0.02f;

        for (int i = 0; i < slats; i++)
        {
            float baseX = w * (-0.10f + i * 0.20f) + sway;
            float beamW = w * 0.11f * opt.Size;
            using var pb = new CanvasPathBuilder(device);
            pb.BeginFigure(baseX, -h * 0.05f);
            pb.AddLine(baseX + beamW, -h * 0.05f);
            pb.AddLine(baseX + beamW + w * 0.36f, h * 1.05f);
            pb.AddLine(baseX + w * 0.36f, h * 1.05f);
            pb.EndFigure(CanvasFigureLoop.Closed);
            using var beam = CanvasGeometry.CreatePath(pb);
            using var grad = new CanvasLinearGradientBrush(device, Color.FromArgb((byte)(58 * op), sun.R, sun.G, sun.B), Color.FromArgb(0, sun.R, sun.G, sun.B))
            {
                StartPoint = new Vector2(baseX, 0),
                EndPoint = new Vector2(baseX + w * 0.34f, h),
            };
            ds.FillGeometry(beam, grad);
        }

        // Tyndall dust motes inside sunbeams
        for (int d = 0; d < 28; d++)
        {
            float dx = (Hash(d, 80) * w + MathF.Sin((float)(omega + d)) * minS * 0.025f + w) % w;
            float dy = (Hash(d, 81) * h + MathF.Cos((float)(omega + d)) * minS * 0.025f + h) % h;
            float dr = minS * (0.0015f + Hash(d, 82) * 0.0022f) * opt.Size;
            ds.FillCircle(dx, dy, dr, Color.FromArgb((byte)(155 * op), 255, 248, 225));
        }

        ds.Blend = prevBlend;
    }

    // 15 · 都市霓虹灯 (纯粹城市夜色六角/圆形彩色散景灯火，无电影光轴冲突)
    private static void Draw15CityNeonBokeh(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, Color accent, bool isLight, OpticalFxParams opt)
    {
        float minS = Math.Min(w, h);
        float op = opt.Opacity;
        var prevBlend = ds.Blend;
        if (!isLight) ds.Blend = CanvasBlend.Add;

        Color[] palette =
        {
            Color.FromArgb(255, 0, 232, 255),
            Color.FromArgb(255, 255, 68, 178),
            Color.FromArgb(255, 138, 92, 255),
            Color.FromArgb(255, 255, 198, 72),
            accent,
        };

        int count = opt.Density == 0 ? 12 : (opt.Density == 2 ? 28 : 18);
        for (int i = 0; i < count; i++)
        {
            float x = (0.06f + Hash(i, 85) * 0.88f) * w + MathF.Sin((float)(omega + i)) * minS * 0.018f;
            float y = (0.08f + Hash(i, 86) * 0.84f) * h + MathF.Cos((float)(omega + i * 0.8)) * minS * 0.018f;
            float r = minS * (0.022f + Hash(i, 87) * 0.044f) * opt.Size;
            float pulse = 0.65f + 0.35f * MathF.Sin((float)(omega * 2 + i));
            Color nc = opt.ColorScheme > 0 ? ResolveSchemeColor(opt.ColorScheme, palette[i % palette.Length], i) : palette[i % palette.Length];

            if (i % 3 == 0)
            {
                using var hex = CreateRegularPolygonGeometry(device, new Vector2(x, y), r, 6, (float)omega * 0.1f + i);
                ds.FillGeometry(hex, Color.FromArgb((byte)(34 * pulse * op), nc.R, nc.G, nc.B));
                ds.DrawGeometry(hex, Color.FromArgb((byte)(86 * pulse * op), nc.R, nc.G, nc.B), Math.Max(1.2f, r * 0.08f));
            }
            else
            {
                ds.FillCircle(x, y, r, Color.FromArgb((byte)(30 * pulse * op), nc.R, nc.G, nc.B));
                ds.DrawCircle(x, y, r, Color.FromArgb((byte)(82 * pulse * op), nc.R, nc.G, nc.B), Math.Max(1.2f, r * 0.08f));
            }
        }

        ds.Blend = prevBlend;
    }

    // 16 · 幻光灵蝶舞 (发光线条轮廓设计：蝴蝶 / 纸飞机 / 水母 / 千纸鹤 3D 翻滚)
    private static void Draw16GlowingLineFlyers(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, Color accent, bool isLight, OpticalFxParams opt)
    {
        float minS = Math.Min(w, h);
        float op = opt.Opacity;
        var prevBlend = ds.Blend;
        if (!isLight) ds.Blend = CanvasBlend.Add;

        int count = opt.Density == 0 ? 3 : (opt.Density == 2 ? 8 : 5);
        for (int i = 0; i < count; i++)
        {
            float t = (float)((Hash(i, 95) + phase) % 1.0);
            float cx = (0.14f + 0.72f * ((t + i * 0.21f) % 1f)) * w;
            float cy = (0.16f + Hash(i, 96) * 0.68f) * h + MathF.Sin((float)(omega * 2 + i * 1.4f)) * minS * 0.045f;
            float sz = minS * (0.026f + (i % 2) * 0.012f) * opt.Size;
            float flap = 0.35f + 0.65f * MathF.Abs(MathF.Sin((float)(omega * 4.0 + i * 1.7f)));
            Color lc = ResolveSchemeColor(opt.ColorScheme, i % 2 == 0 ? Color.FromArgb(255, 140, 232, 255) : accent, i);

            // Soft glow halo around glowing line silhouette
            using (var glow = new CanvasRadialGradientBrush(device, Color.FromArgb((byte)(85 * op), lc.R, lc.G, lc.B), Color.FromArgb(0, lc.R, lc.G, lc.B))
            {
                Center = new Vector2(cx, cy), RadiusX = sz * 1.6f, RadiusY = sz * 1.6f
            })
            {
                ds.FillCircle(cx, cy, sz * 1.6f, glow);
            }

            // Stardust tail
            for (int k = 1; k <= 5; k++)
            {
                float tx = cx - k * sz * 0.65f;
                float ty = cy + MathF.Sin((float)(omega * 2 + i + k * 0.5f)) * sz * 0.3f;
                ds.FillCircle(tx, ty, Math.Max(1f, sz * 0.08f * (1f - k * 0.14f)), Color.FromArgb((byte)(170 * (1f - k * 0.16f) * op), 255, 255, 255));
            }

            float strokeW = Math.Max(1.4f, sz * 0.075f);
            Color lineCol = Color.FromArgb((byte)(235 * op), lc.R, lc.G, lc.B);
            var prevXf = ds.Transform;
            ds.Transform = Matrix3x2.CreateRotation((float)(Math.Sin(omega + i) * 0.22), new Vector2(cx, cy)) * prevXf;

            if (opt.Variant == 1) // 发光纸飞机
            {
                using var pb = new CanvasPathBuilder(device);
                pb.BeginFigure(cx + sz * 1.1f, cy);
                pb.AddLine(cx - sz * 0.9f, cy - sz * 0.65f * flap);
                pb.AddLine(cx - sz * 0.45f, cy);
                pb.AddLine(cx - sz * 0.9f, cy + sz * 0.65f * flap);
                pb.EndFigure(CanvasFigureLoop.Closed);
                using var plane = CanvasGeometry.CreatePath(pb);
                ds.DrawGeometry(plane, lineCol, strokeW);
                ds.DrawLine(cx + sz * 1.1f, cy, cx - sz * 0.45f, cy, lineCol, strokeW * 0.8f);
            }
            else if (opt.Variant == 2) // 发光水母
            {
                using var pb = new CanvasPathBuilder(device);
                pb.BeginFigure(cx - sz * 0.85f, cy);
                pb.AddArc(new Vector2(cx, cy), sz * 0.85f, sz * 0.72f * flap, MathF.PI, MathF.PI);
                pb.EndFigure(CanvasFigureLoop.Closed);
                using var bell = CanvasGeometry.CreatePath(pb);
                ds.DrawGeometry(bell, lineCol, strokeW);
                for (int tIdx = -2; tIdx <= 2; tIdx++)
                {
                    float tx = cx + tIdx * sz * 0.28f;
                    ds.DrawLine(tx, cy, tx + MathF.Sin((float)(omega * 3 + tIdx)) * sz * 0.22f, cy + sz * 1.15f, lineCol, strokeW * 0.65f);
                }
            }
            else if (opt.Variant == 3) // 发光千纸鹤
            {
                using var pb = new CanvasPathBuilder(device);
                pb.BeginFigure(cx + sz * 0.95f, cy - sz * 0.35f);
                pb.AddLine(cx, cy);
                pb.AddLine(cx - sz * 0.85f, cy - sz * 0.25f);
                pb.AddLine(cx, cy + sz * 0.45f);
                pb.EndFigure(CanvasFigureLoop.Closed);
                using var body = CanvasGeometry.CreatePath(pb);
                ds.DrawGeometry(body, lineCol, strokeW);
                ds.DrawLine(cx, cy, cx - sz * 0.2f, cy - sz * 1.0f * flap, lineCol, strokeW);
                ds.DrawLine(cx - sz * 0.2f, cy - sz * 1.0f * flap, cx + sz * 0.35f, cy, lineCol, strokeW);
            }
            else // 0: 发光蝴蝶轮廓
            {
                using var rw = CreateButterflyWingGeometry(device, new Vector2(cx, cy), sz, flap);
                using var lw = CreateButterflyWingGeometry(device, new Vector2(cx, cy), sz, -flap);
                ds.DrawGeometry(rw, lineCol, strokeW);
                ds.DrawGeometry(lw, lineCol, strokeW);
                ds.DrawLine(cx, cy - sz * 0.4f, cx, cy + sz * 0.45f, Color.FromArgb((byte)(245 * op), 255, 255, 255), strokeW);
            }
            ds.Transform = prevXf;
        }

        ds.Blend = prevBlend;
    }

    // 17 · 圣诞冬夜礼 (圣诞专属限时特效：发光圣诞树 + 金铃 + 拐杖糖 + 圣诞星尘)
    private static void Draw17ChristmasLimited(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, bool isLight, OpticalFxParams opt)
    {
        float minS = Math.Min(w, h);
        float op = opt.Opacity;
        var prevBlend = ds.Blend;
        if (!isLight) ds.Blend = CanvasBlend.Add;

        Color xmasGold = Color.FromArgb(255, 255, 218, 120);
        Color xmasRed = Color.FromArgb(255, 255, 92, 108);
        Color xmasGreen = Color.FromArgb(255, 112, 245, 168);

        // Glowing miniature Christmas tree silhouette in corner
        if (opt.Variant is 0 or 2)
        {
            float tx = w * 0.86f;
            float ty = h * 0.84f;
            float tSz = minS * 0.095f * opt.Size;
            float sw = Math.Max(1.6f, tSz * 0.045f);
            using var pb = new CanvasPathBuilder(device);
            pb.BeginFigure(tx, ty - tSz * 1.15f);
            pb.AddLine(tx + tSz * 0.42f, ty - tSz * 0.55f);
            pb.AddLine(tx + tSz * 0.20f, ty - tSz * 0.55f);
            pb.AddLine(tx + tSz * 0.62f, ty);
            pb.AddLine(tx - tSz * 0.62f, ty);
            pb.AddLine(tx - tSz * 0.20f, ty - tSz * 0.55f);
            pb.AddLine(tx - tSz * 0.42f, ty - tSz * 0.55f);
            pb.EndFigure(CanvasFigureLoop.Closed);
            using var tree = CanvasGeometry.CreatePath(pb);
            ds.DrawGeometry(tree, Color.FromArgb((byte)(190 * op), xmasGreen.R, xmasGreen.G, xmasGreen.B), sw);
            using var topStar = CreateDiamondStarGeometry(device, new Vector2(tx, ty - tSz * 1.24f), tSz * 0.26f, 1.2f, 0.1f);
            ds.FillGeometry(topStar, Color.FromArgb((byte)(240 * op), xmasGold.R, xmasGold.G, xmasGold.B));
        }

        // Floating festive gold bells / candy canes & red-green-gold stardust
        int count = opt.Density == 0 ? 16 : (opt.Density == 2 ? 42 : 28);
        for (int i = 0; i < count; i++)
        {
            float t = (float)((Hash(i, 105) + phase * 0.8) % 1.0);
            float fade = MathF.Sin(t * MathF.PI);
            float x = (Hash(i, 106) + MathF.Sin((float)(omega + i)) * 0.025f) * w;
            float y = -h * 0.04f + t * h * 1.08f;
            float sz = minS * (0.004f + Hash(i, 107) * 0.008f) * opt.Size;
            Color fc = (i % 3) switch { 0 => xmasGold, 1 => xmasRed, _ => xmasGreen };

            if (opt.Variant is 1 or 2 && i % 6 == 0)
            {
                // Candy cane / golden ornament ring
                ds.DrawCircle(x, y, sz * 1.6f, Color.FromArgb((byte)(fade * 210 * op), fc.R, fc.G, fc.B), Math.Max(1.3f, sz * 0.25f));
            }
            else
            {
                ds.FillCircle(x, y, sz, Color.FromArgb((byte)(fade * 205 * op), fc.R, fc.G, fc.B));
            }
        }

        ds.Blend = prevBlend;
    }

    private static CanvasGeometry CreateDiamondStarGeometry(
        CanvasDevice device, Vector2 c, float size, float aspect, float waist)
    {
        using var pb = new CanvasPathBuilder(device);
        float rx = size * aspect;
        float ry = size;
        float w = size * waist;
        pb.BeginFigure(new Vector2(c.X, c.Y - ry));
        pb.AddLine(new Vector2(c.X + w, c.Y - w));
        pb.AddLine(new Vector2(c.X + rx, c.Y));
        pb.AddLine(new Vector2(c.X + w, c.Y + w));
        pb.AddLine(new Vector2(c.X, c.Y + ry));
        pb.AddLine(new Vector2(c.X - w, c.Y + w));
        pb.AddLine(new Vector2(c.X - rx, c.Y));
        pb.AddLine(new Vector2(c.X - w, c.Y - w));
        pb.EndFigure(CanvasFigureLoop.Closed);
        return CanvasGeometry.CreatePath(pb);
    }

    private static CanvasGeometry CreateMusicalNoteGeometry(
        CanvasDevice device, float cx, float cy, float sz, int type)
    {
        using var pb = new CanvasPathBuilder(device);
        float headR = sz * 0.28f;
        float stemH = sz * 1.05f;
        float stemW = Math.Max(1.4f, sz * 0.075f);

        void AddNoteHead(Vector2 center)
        {
            const float ang = -0.36f;
            pb.BeginFigure(center + Rot(new Vector2(-headR * 1.22f, 0), ang));
            pb.AddCubicBezier(
                center + Rot(new Vector2(-headR * 1.22f, -headR * 0.78f), ang),
                center + Rot(new Vector2(headR * 1.22f, -headR * 0.78f), ang),
                center + Rot(new Vector2(headR * 1.22f, 0), ang));
            pb.AddCubicBezier(
                center + Rot(new Vector2(headR * 1.22f, headR * 0.78f), ang),
                center + Rot(new Vector2(-headR * 1.22f, headR * 0.78f), ang),
                center + Rot(new Vector2(-headR * 1.22f, 0), ang));
            pb.EndFigure(CanvasFigureLoop.Closed);
        }

        if (type == 2)
        {
            float dx = sz * 0.78f, dy = -sz * 0.16f;
            AddNoteHead(new Vector2(cx, cy));
            AddNoteHead(new Vector2(cx + dx, cy + dy));

            float s1x = cx + headR * 0.92f;
            float s2x = cx + dx + headR * 0.92f;
            pb.BeginFigure(new Vector2(s1x, cy));
            pb.AddLine(new Vector2(s1x, cy - stemH));
            pb.AddLine(new Vector2(s1x + stemW, cy - stemH));
            pb.AddLine(new Vector2(s1x + stemW, cy));
            pb.EndFigure(CanvasFigureLoop.Closed);

            pb.BeginFigure(new Vector2(s2x, cy + dy));
            pb.AddLine(new Vector2(s2x, cy + dy - stemH));
            pb.AddLine(new Vector2(s2x + stemW, cy + dy - stemH));
            pb.AddLine(new Vector2(s2x + stemW, cy + dy));
            pb.EndFigure(CanvasFigureLoop.Closed);

            float beamH = stemW * 2.2f;
            pb.BeginFigure(new Vector2(s1x, cy - stemH));
            pb.AddLine(new Vector2(s2x + stemW, cy + dy - stemH));
            pb.AddLine(new Vector2(s2x + stemW, cy + dy - stemH + beamH));
            pb.AddLine(new Vector2(s1x, cy - stemH + beamH));
            pb.EndFigure(CanvasFigureLoop.Closed);
        }
        else
        {
            AddNoteHead(new Vector2(cx, cy));
            float sx = cx + headR * 0.92f;
            pb.BeginFigure(new Vector2(sx, cy));
            pb.AddLine(new Vector2(sx, cy - stemH));
            pb.AddLine(new Vector2(sx + stemW, cy - stemH));
            pb.AddLine(new Vector2(sx + stemW, cy));
            pb.EndFigure(CanvasFigureLoop.Closed);

            if (type == 1)
            {
                pb.BeginFigure(new Vector2(sx + stemW, cy - stemH));
                pb.AddCubicBezier(
                    new Vector2(sx + stemW + sz * 0.56f, cy - stemH + sz * 0.24f),
                    new Vector2(sx + stemW + sz * 0.26f, cy - stemH + sz * 0.62f),
                    new Vector2(sx + stemW + sz * 0.54f, cy - stemH + sz * 0.82f));
                pb.AddCubicBezier(
                    new Vector2(sx + stemW + sz * 0.14f, cy - stemH + sz * 0.58f),
                    new Vector2(sx + stemW + sz * 0.34f, cy - stemH + sz * 0.22f),
                    new Vector2(sx + stemW, cy - stemH + sz * 0.16f));
                pb.EndFigure(CanvasFigureLoop.Closed);
            }
        }
        return CanvasGeometry.CreatePath(pb);
    }

    private static CanvasGeometry CreateSakuraPetalGeometry(CanvasDevice device, float sz)
    {
        using var pb = new CanvasPathBuilder(device);
        pb.BeginFigure(new Vector2(0, sz));
        pb.AddCubicBezier(new Vector2(-sz * 0.72f, sz * 0.35f), new Vector2(-sz * 0.65f, -sz * 0.65f), new Vector2(-sz * 0.18f, -sz));
        pb.AddLine(new Vector2(0, -sz * 0.76f));
        pb.AddLine(new Vector2(sz * 0.18f, -sz));
        pb.AddCubicBezier(new Vector2(sz * 0.65f, -sz * 0.65f), new Vector2(sz * 0.72f, sz * 0.35f), new Vector2(0, sz));
        pb.EndFigure(CanvasFigureLoop.Closed);
        return CanvasGeometry.CreatePath(pb);
    }

    private static CanvasGeometry CreateSnowflakeCrystalGeometry(CanvasDevice device, Vector2 c, float r)
    {
        using var pb = new CanvasPathBuilder(device);
        for (int k = 0; k < 6; k++)
        {
            float a = k * MathF.PI / 3f;
            Vector2 dir = new(MathF.Cos(a), MathF.Sin(a));
            Vector2 tip = c + dir * r;
            pb.BeginFigure(c);
            pb.AddLine(tip);
            pb.EndFigure(CanvasFigureLoop.Open);

            Vector2 branchBase = c + dir * (r * 0.58f);
            float bLen = r * 0.34f;
            for (int s = -1; s <= 1; s += 2)
            {
                float ba = a + s * 0.78f;
                pb.BeginFigure(branchBase);
                pb.AddLine(branchBase + new Vector2(MathF.Cos(ba), MathF.Sin(ba)) * bLen);
                pb.EndFigure(CanvasFigureLoop.Open);
            }
        }
        return CanvasGeometry.CreatePath(pb);
    }

    private static CanvasGeometry CreateRegularPolygonGeometry(CanvasDevice device, Vector2 c, float r, int sides, float rot)
    {
        using var pb = new CanvasPathBuilder(device);
        for (int i = 0; i < sides; i++)
        {
            float a = rot + i * MathF.PI * 2f / sides;
            Vector2 pt = new(c.X + MathF.Cos(a) * r, c.Y + MathF.Sin(a) * r);
            if (i == 0) pb.BeginFigure(pt);
            else pb.AddLine(pt);
        }
        pb.EndFigure(CanvasFigureLoop.Closed);
        return CanvasGeometry.CreatePath(pb);
    }

    private static CanvasGeometry CreateIrregularFoilGeometry(CanvasDevice device, float sz, int seed)
    {
        using var pb = new CanvasPathBuilder(device);
        int verts = 5 + (seed % 3);
        for (int i = 0; i < verts; i++)
        {
            float a = i * MathF.PI * 2f / verts + Hash(seed, i + 1) * 0.45f;
            float rad = sz * (0.55f + Hash(seed, i + 10) * 0.65f);
            Vector2 pt = new(MathF.Cos(a) * rad, MathF.Sin(a) * rad);
            if (i == 0) pb.BeginFigure(pt);
            else pb.AddLine(pt);
        }
        pb.EndFigure(CanvasFigureLoop.Closed);
        return CanvasGeometry.CreatePath(pb);
    }

    private static CanvasGeometry CreateButterflyWingGeometry(CanvasDevice device, Vector2 c, float sz, float xScale)
    {
        using var pb = new CanvasPathBuilder(device);
        pb.BeginFigure(c);
        pb.AddCubicBezier(
            new Vector2(c.X + sz * 0.55f * xScale, c.Y - sz * 1.15f),
            new Vector2(c.X + sz * 1.42f * xScale, c.Y - sz * 0.75f),
            new Vector2(c.X + sz * 0.95f * xScale, c.Y + sz * 0.08f));
        pb.AddLine(c);

        pb.AddCubicBezier(
            new Vector2(c.X + sz * 1.05f * xScale, c.Y + sz * 0.25f),
            new Vector2(c.X + sz * 0.72f * xScale, c.Y + sz * 1.05f),
            new Vector2(c.X + sz * 0.14f * xScale, c.Y + sz * 0.72f));
        pb.AddLine(c);
        pb.EndFigure(CanvasFigureLoop.Closed);
        return CanvasGeometry.CreatePath(pb);
    }

    private static Vector2 Rot(Vector2 v, float rad)
    {
        float c = MathF.Cos(rad), s = MathF.Sin(rad);
        return new Vector2(v.X * c - v.Y * s, v.X * s + v.Y * c);
    }

    private static float Hash(int seed, int salt)
    {
        uint h = (uint)(seed * 374761393 + salt * 668265263);
        h = (h ^ (h >> 13)) * 1274126177u;
        return ((h ^ (h >> 16)) & 0x00FFFFFF) / 16777216f;
    }
}
