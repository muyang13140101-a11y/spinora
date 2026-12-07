using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using System;
using System.Numerics;
using Windows.Foundation;
using Windows.UI;

namespace SpinoraNative;

public static class PremiumVisualFxEngine
{
    public static readonly (string Label, string Sub)[] FxSpecs =
    {
        ("00 · 原生静谧", "纯粹保留画面与纸面微肌理"),
        ("01 · 银河钻石星芒", "四轴/八轴变形镜头星芒、色散边缘与呼吸星尘"),
        ("02 · 呼吸星云微光", "多层流体光团、景深光斑与悬浮次像素微粒"),
        ("03 · 柯西棱镜彩虹", "物理色散光谱拱弧、次级虹彩焦散与折射光晕"),
        ("04 · 景深浮动音符", "三层 Z 轴景深乐谱音符、贝塞尔符头与柔焦光晕"),
        ("05 · 绯色樱吹雪", "3D 翻滚透视花瓣、半透明渐变瓣面与微风漂浮"),
        ("06 · 静谧景深初雪", "近景大散景雪团、中景六角冰晶与远景微雪"),
        ("07 · 盛夏萤火虫群", "李萨如曲线游弋、生物荧光双层辉光与错峰呼吸"),
        ("08 · 午夜玻璃雨滴", "挂壁水珠高光月牙、底部折射暗影与涟漪光环"),
        ("09 · 极光幕布流光", "多层谐波垂直光幕、翡翠与极光紫流体叠加"),
        ("10 · 35mm 胶片漏光", "暗房暖红/琥珀有机漏光、边缘光晕与卤化光环"),
        ("11 · 变形宽银幕耀斑", "电影蓝紫水平拉丝耀斑、光轴六角光圈鬼影"),
        ("12 · 液态水波焦散", "交叠折射水纹光网与柔和焦散光斑流动"),
        ("13 · 浮光碎金金箔", "3D 翻转不规则香槟金箔与瞬时高光闪烁"),
        ("14 · 午后百叶光束", "斜射体积光柱、柔和百叶影与光束内丁达尔微尘"),
        ("15 · 都市霓虹散景", "六角/圆形焦外灯火与青品红光学色散边环"),
        ("16 · 幻光灵蝶飞舞", "双翅扇动透视剪影、半透明荧光翼与星尘尾迹"),
    };

    public static void RenderFx(
        CanvasDevice device,
        CanvasDrawingSession ds,
        int outW,
        int outH,
        double phase,
        int fxIndex,
        Color ink,
        Color accent)
    {
        double p = ((phase % 1.0) + 1.0) % 1.0;
        double omega = p * Math.PI * 2.0;
        bool isLightCanvas = (0.2126 * ink.R + 0.7152 * ink.G + 0.0722 * ink.B) < 128.0;

        switch (fxIndex)
        {
            case 1:  Draw01DiamondStarburst(device, ds, outW, outH, p, omega, isLightCanvas); break;
            case 2:  Draw02EtherealShimmer(device, ds, outW, outH, p, omega, accent, isLightCanvas); break;
            case 3:  Draw03PrismaticRainbow(device, ds, outW, outH, p, omega, isLightCanvas); break;
            case 4:  Draw04FloatingNotes(device, ds, outW, outH, p, omega, ink, accent); break;
            case 5:  Draw05SakuraPetals(device, ds, outW, outH, p, omega); break;
            case 6:  Draw06DepthSnowfall(device, ds, outW, outH, p, omega, isLightCanvas); break;
            case 7:  Draw07MidsummerFireflies(device, ds, outW, outH, p, omega, isLightCanvas); break;
            case 8:  Draw08MidnightRainGlass(device, ds, outW, outH, p, omega, isLightCanvas); break;
            case 9:  Draw09AuroraRibbons(device, ds, outW, outH, p, omega, isLightCanvas); break;
            case 10: Draw10AnalogLightLeaks(device, ds, outW, outH, p, omega, isLightCanvas); break;
            case 11: Draw11AnamorphicFlare(device, ds, outW, outH, p, omega, accent, isLightCanvas); break;
            case 12: Draw12LiquidCaustics(device, ds, outW, outH, p, omega, accent, isLightCanvas); break;
            case 13: Draw13FloatingGoldLeaf(device, ds, outW, outH, p, omega); break;
            case 14: Draw14WindowSunbeams(device, ds, outW, outH, p, omega, isLightCanvas); break;
            case 15: Draw15CityNeonBokeh(device, ds, outW, outH, p, omega, accent, isLightCanvas); break;
            case 16: Draw16LuminousButterflies(device, ds, outW, outH, p, omega, accent, isLightCanvas); break;
        }
    }

    private static void Draw01DiamondStarburst(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, bool isLight)
    {
        float minS = Math.Min(w, h);
        var prevBlend = ds.Blend;
        if (!isLight) ds.Blend = CanvasBlend.Add;

        for (int i = 0; i < 48; i++)
        {
            float sx = Hash(i, 1) * w;
            float sy = Hash(i, 2) * h;
            int freq = 1 + (i % 3);
            float twinkle = 0.25f + 0.75f * MathF.Pow(0.5f + 0.5f * MathF.Sin((float)(omega * freq + Hash(i, 3) * 6.283f)), 3f);
            float r = minS * (0.0014f + Hash(i, 4) * 0.0024f);
            Color c = isLight
                ? Color.FromArgb((byte)(150 * twinkle), 185, 148, 72)
                : Color.FromArgb((byte)(210 * twinkle), 255, 250, 238);
            ds.FillCircle(sx, sy, r, c);
        }

        for (int i = 0; i < 9; i++)
        {
            bool isHero = i < 3;
            float cx = (0.08f + Hash(i + 100, 1) * 0.84f) * w;
            float cy = (0.08f + Hash(i + 100, 2) * 0.84f) * h;
            int cycles = isHero ? 1 : 2;
            float t = (float)(omega * cycles + Hash(i + 100, 3) * 6.28318f);
            float pulse = 0.35f + 0.65f * MathF.Pow(0.5f + 0.5f * MathF.Sin(t), 2.2f);
            float sz = minS * (isHero ? 0.052f : 0.028f) * (0.72f + 0.42f * pulse);
            Vector2 center = new(cx, cy);

            Color coreCol = isLight ? Color.FromArgb((byte)(120 * pulse), 218, 178, 92) : Color.FromArgb((byte)(130 * pulse), 255, 248, 224);
            using (var corona = new CanvasRadialGradientBrush(device, coreCol, Color.FromArgb(0, coreCol.R, coreCol.G, coreCol.B))
            {
                Center = center, RadiusX = sz * 0.9f, RadiusY = sz * 0.9f
            })
            {
                ds.FillCircle(center, sz * 0.9f, corona);
            }

            if (!isLight && isHero)
            {
                using var cyanStar = CreateDiamondStarGeometry(device, new Vector2(cx - sz * 0.04f, cy), sz * 0.95f, 2.3f, 0.08f);
                ds.FillGeometry(cyanStar, Color.FromArgb((byte)(55 * pulse), 120, 220, 255));
                using var warmStar = CreateDiamondStarGeometry(device, new Vector2(cx + sz * 0.04f, cy), sz * 0.95f, 2.3f, 0.08f);
                ds.FillGeometry(warmStar, Color.FromArgb((byte)(55 * pulse), 255, 200, 120));
            }

            float rot = (float)(Math.Sin(omega + i) * 0.06);
            var prevXf = ds.Transform;
            ds.Transform = Matrix3x2.CreateRotation(rot, center) * prevXf;

            using (var mainStar = CreateDiamondStarGeometry(device, center, sz, isHero ? 2.4f : 1.5f, 0.09f))
            {
                ds.FillGeometry(mainStar, isLight
                    ? Color.FromArgb((byte)(190 * pulse), 235, 198, 110)
                    : Color.FromArgb((byte)(215 * pulse), 255, 252, 240));
            }

            if (isHero)
            {
                ds.Transform = Matrix3x2.CreateRotation(rot + MathF.PI * 0.25f, center) * prevXf;
                using var subStar = CreateDiamondStarGeometry(device, center, sz * 0.56f, 1.0f, 0.10f);
                ds.FillGeometry(subStar, isLight
                    ? Color.FromArgb((byte)(130 * pulse), 210, 175, 96)
                    : Color.FromArgb((byte)(155 * pulse), 230, 242, 255));
            }
            ds.Transform = prevXf;

            ds.FillCircle(center, Math.Max(1.5f, sz * 0.09f), Color.FromArgb((byte)(245 * pulse), 255, 255, 255));
        }

        ds.Blend = prevBlend;
    }

    private static void Draw02EtherealShimmer(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, Color accent, bool isLight)
    {
        float minS = Math.Min(w, h);
        var prevBlend = ds.Blend;
        if (!isLight) ds.Blend = CanvasBlend.Add;

        Color[] nebulaCols =
        {
            accent,
            Color.FromArgb(255, (byte)Math.Min(255, accent.R + 45), (byte)Math.Min(255, accent.G + 35), 255),
            Color.FromArgb(255, 255, 232, 196)
        };
        for (int i = 0; i < 3; i++)
        {
            float ang = (float)(omega + i * 2.094f);
            float ox = w * (0.25f + i * 0.25f) + MathF.Cos(ang) * minS * 0.09f;
            float oy = h * (0.30f + (i % 2) * 0.36f) + MathF.Sin(ang) * minS * 0.07f;
            float rx = minS * (0.38f + 0.06f * MathF.Sin(ang));
            float ry = rx * 0.72f;
            byte a = isLight ? (byte)28 : (byte)42;

            using var orb = new CanvasRadialGradientBrush(device,
                Color.FromArgb(a, nebulaCols[i].R, nebulaCols[i].G, nebulaCols[i].B),
                Color.FromArgb(0, nebulaCols[i].R, nebulaCols[i].G, nebulaCols[i].B))
            {
                Center = new Vector2(ox, oy), RadiusX = rx, RadiusY = ry
            };
            ds.FillEllipse(ox, oy, rx, ry, orb);
        }

        for (int i = 0; i < 36; i++)
        {
            float depth = 0.25f + Hash(i, 10) * 0.75f;
            int speed = depth > 0.65f ? 2 : 1;
            float t = (float)((Hash(i, 11) + phase * speed) % 1.0);
            float py = h * 1.08f - t * (h * 1.16f);
            float px = Hash(i, 12) * w + MathF.Sin((float)(omega + Hash(i, 13) * 6.28f)) * minS * 0.028f * depth;
            float fade = MathF.Sin(t * MathF.PI);
            float pulse = 0.6f + 0.4f * MathF.Sin((float)(omega * 2 + i));
            float r = minS * (0.0025f + depth * depth * 0.015f);

            Color tint = (i % 3 == 0) ? accent : Color.FromArgb(255, 255, 250, 240);
            byte alpha = (byte)(fade * pulse * (isLight ? 115 : 155) * (0.4f + 0.6f * depth));

            using var bokeh = new CanvasRadialGradientBrush(device, new[]
            {
                new CanvasGradientStop { Position = 0.0f, Color = Color.FromArgb(alpha, 255, 255, 255) },
                new CanvasGradientStop { Position = 0.55f, Color = Color.FromArgb((byte)(alpha * 0.65f), tint.R, tint.G, tint.B) },
                new CanvasGradientStop { Position = 0.85f, Color = Color.FromArgb((byte)(alpha * 0.35f), tint.R, tint.G, tint.B) },
                new CanvasGradientStop { Position = 1.0f, Color = Color.FromArgb(0, tint.R, tint.G, tint.B) },
            })
            {
                Center = new Vector2(px, py), RadiusX = r, RadiusY = r
            };
            ds.FillCircle(px, py, r, bokeh);
        }

        ds.Blend = prevBlend;
    }

    private static void Draw03PrismaticRainbow(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, bool isLight)
    {
        float minS = Math.Min(w, h);
        var prevBlend = ds.Blend;
        if (!isLight) ds.Blend = CanvasBlend.Add;

        float drift = MathF.Sin((float)omega) * minS * 0.045f;
        float breath = 0.72f + 0.28f * MathF.Cos((float)omega);
        float alphaScale = isLight ? 0.65f : 1.0f;

        CanvasGradientStop[] stops =
        {
            new() { Position = 0.00f, Color = Color.FromArgb(0, 255, 50, 80) },
            new() { Position = 0.16f, Color = Color.FromArgb((byte)(42 * breath * alphaScale), 255, 64, 72) },
            new() { Position = 0.30f, Color = Color.FromArgb((byte)(52 * breath * alphaScale), 255, 176, 48) },
            new() { Position = 0.46f, Color = Color.FromArgb((byte)(48 * breath * alphaScale), 82, 240, 148) },
            new() { Position = 0.64f, Color = Color.FromArgb((byte)(56 * breath * alphaScale), 56, 192, 255) },
            new() { Position = 0.82f, Color = Color.FromArgb((byte)(44 * breath * alphaScale), 156, 86, 255) },
            new() { Position = 1.00f, Color = Color.FromArgb(0, 130, 50, 230) },
        };

        using (var prismBrush = new CanvasLinearGradientBrush(device, stops)
        {
            StartPoint = new Vector2(w * 0.05f, h * 0.12f + drift),
            EndPoint = new Vector2(w * 0.95f, h * 0.78f + drift),
        })
        using (var pb = new CanvasPathBuilder(device))
        {
            float arch = minS * 0.18f;
            float band = minS * 0.24f;
            pb.BeginFigure(new Vector2(-w * 0.05f, h * 0.26f + drift));
            pb.AddCubicBezier(
                new Vector2(w * 0.30f, h * 0.08f - arch + drift),
                new Vector2(w * 0.68f, h * 0.34f - arch * 0.6f + drift),
                new Vector2(w * 1.05f, h * 0.62f + drift));
            pb.AddLine(new Vector2(w * 1.05f, h * 0.62f + band + drift));
            pb.AddCubicBezier(
                new Vector2(w * 0.68f, h * 0.34f + band - arch * 0.6f + drift),
                new Vector2(w * 0.30f, h * 0.08f + band - arch + drift),
                new Vector2(-w * 0.05f, h * 0.26f + band + drift));
            pb.EndFigure(CanvasFigureLoop.Closed);

            using var geom = CanvasGeometry.CreatePath(pb);
            ds.FillGeometry(geom, prismBrush);
        }

        Vector2 ghostC = new(w * 0.76f + drift * 0.6f, h * 0.24f - drift * 0.4f);
        float gr = minS * 0.26f;
        using (var ring = new CanvasRadialGradientBrush(device, new[]
        {
            new CanvasGradientStop { Position = 0.00f, Color = Color.FromArgb(0, 255, 255, 255) },
            new CanvasGradientStop { Position = 0.58f, Color = Color.FromArgb(0, 255, 255, 255) },
            new CanvasGradientStop { Position = 0.72f, Color = Color.FromArgb((byte)(34 * breath * alphaScale), 255, 110, 140) },
            new CanvasGradientStop { Position = 0.82f, Color = Color.FromArgb((byte)(38 * breath * alphaScale), 110, 245, 190) },
            new CanvasGradientStop { Position = 0.91f, Color = Color.FromArgb((byte)(36 * breath * alphaScale), 90, 175, 255) },
            new CanvasGradientStop { Position = 1.00f, Color = Color.FromArgb(0, 150, 90, 255) },
        })
        {
            Center = ghostC, RadiusX = gr, RadiusY = gr
        })
        {
            ds.FillCircle(ghostC, gr, ring);
        }

        for (int i = 0; i < 12; i++)
        {
            float t = i / 12f;
            float sx = w * (0.12f + t * 0.78f);
            float sy = h * (0.20f + t * 0.48f) - MathF.Sin(t * MathF.PI) * minS * 0.10f + drift;
            float tw = 0.3f + 0.7f * MathF.Pow(0.5f + 0.5f * MathF.Sin((float)(omega * 2 + i * 1.1f)), 2f);
            Color sc = stops[1 + (i % 5)].Color;
            ds.FillCircle(sx, sy, minS * 0.0045f * tw, Color.FromArgb((byte)(170 * tw * alphaScale), sc.R, sc.G, sc.B));
        }

        ds.Blend = prevBlend;
    }

    private static void Draw04FloatingNotes(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, Color ink, Color accent)
    {
        float minS = Math.Min(w, h);
        const int count = 14;

        for (int i = 0; i < count; i++)
        {
            float z = 0.28f + Hash(i, 20) * 0.72f;
            float t = (float)((Hash(i, 21) + phase) % 1.0);
            float fade = MathF.Sin(t * MathF.PI);
            if (fade < 0.02f) continue;

            float xBase = (0.07f + Hash(i, 22) * 0.86f) * w;
            float sway = MathF.Sin((float)(omega + Hash(i, 23) * 6.283f)) * minS * 0.032f * z;
            float cx = xBase + sway;
            float cy = h * 1.06f - t * (h * 1.12f);
            float sz = minS * (0.018f + z * 0.036f);
            float tilt = MathF.Sin((float)(omega + i * 0.9f)) * 0.14f;
            int noteType = i % 3;

            Color baseCol = (i % 3 == 0) ? accent : ink;
            byte bodyA = (byte)(fade * (z < 0.5f ? 105 : 195));

            var prevXf = ds.Transform;
            ds.Transform = Matrix3x2.CreateRotation(tilt, new Vector2(cx, cy)) * prevXf;

            float haloR = sz * (z < 0.5f ? 1.35f : 0.95f);
            using (var halo = new CanvasRadialGradientBrush(device,
                Color.FromArgb((byte)(bodyA * 0.42f), baseCol.R, baseCol.G, baseCol.B),
                Color.FromArgb(0, baseCol.R, baseCol.G, baseCol.B))
            {
                Center = new Vector2(cx, cy - sz * 0.35f), RadiusX = haloR, RadiusY = haloR
            })
            {
                ds.FillCircle(cx, cy - sz * 0.35f, haloR, halo);
            }

            using (var geom = CreateMusicalNoteGeometry(device, cx, cy, sz, noteType))
            {
                if (z < 0.5f)
                {
                    ds.DrawGeometry(geom, Color.FromArgb((byte)(bodyA * 0.45f), baseCol.R, baseCol.G, baseCol.B), sz * 0.16f);
                    ds.FillGeometry(geom, Color.FromArgb((byte)(bodyA * 0.72f), baseCol.R, baseCol.G, baseCol.B));
                }
                else
                {
                    ds.DrawGeometry(geom, Color.FromArgb((byte)(bodyA * 0.38f), accent.R, accent.G, accent.B), sz * 0.14f);
                    ds.FillGeometry(geom, Color.FromArgb(bodyA, baseCol.R, baseCol.G, baseCol.B));
                    ds.DrawGeometry(geom, Color.FromArgb((byte)(bodyA * 0.75f), 255, 255, 255), Math.Max(0.8f, sz * 0.03f));
                }
            }

            ds.Transform = prevXf;
        }
    }

    private static void Draw05SakuraPetals(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega)
    {
        float minS = Math.Min(w, h);
        const int count = 24;

        for (int i = 0; i < count; i++)
        {
            float z = 0.35f + Hash(i, 30) * 0.65f;
            float t = (float)((Hash(i, 31) + phase) % 1.0);
            float fade = MathF.Sin(t * MathF.PI);

            float x = (Hash(i, 32) * 1.25f - t * 0.38f) * w + MathF.Sin((float)(omega * 2 + i)) * minS * 0.025f;
            float y = -h * 0.08f + t * (h * 1.16f);
            float sz = minS * (0.011f + z * 0.018f);

            float spinAngle = (float)(omega * (1 + (i % 2)) + Hash(i, 33) * 6.283f);
            float flipScale = 0.28f + 0.72f * MathF.Abs(MathF.Cos(spinAngle * 0.5f + i));

            var prevXf = ds.Transform;
            ds.Transform =
                Matrix3x2.CreateScale(flipScale, 1.0f) *
                Matrix3x2.CreateRotation(spinAngle) *
                Matrix3x2.CreateTranslation(x, y) *
                prevXf;

            using var petal = CreateSakuraPetalGeometry(device, sz);
            byte a = (byte)(fade * (135 + z * 100));
            using var grad = new CanvasLinearGradientBrush(device,
                Color.FromArgb(a, 255, 242, 246),
                Color.FromArgb(a, 246, 168, 192))
            {
                StartPoint = new Vector2(0, -sz),
                EndPoint = new Vector2(0, sz)
            };

            ds.FillGeometry(petal, grad);
            ds.DrawGeometry(petal, Color.FromArgb((byte)(a * 0.45f), 255, 255, 255), Math.Max(0.7f, sz * 0.05f));
            ds.Transform = prevXf;
        }
    }

    private static void Draw06DepthSnowfall(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, bool isLight)
    {
        float minS = Math.Min(w, h);
        Color snowTint = isLight ? Color.FromArgb(255, 195, 212, 232) : Color.FromArgb(255, 246, 250, 255);

        for (int i = 0; i < 40; i++)
        {
            float t = (float)((Hash(i, 40) + phase) % 1.0);
            float y = -h * 0.04f + t * h * 1.08f;
            float x = Hash(i, 41) * w + MathF.Sin((float)(omega + i * 0.7f)) * minS * 0.015f;
            float r = minS * (0.0018f + Hash(i, 42) * 0.0022f);
            ds.FillCircle(x, y, r, Color.FromArgb((byte)(MathF.Sin(t * MathF.PI) * 140), snowTint.R, snowTint.G, snowTint.B));
        }

        for (int i = 0; i < 12; i++)
        {
            float t = (float)((Hash(i + 50, 40) + phase) % 1.0);
            float y = -h * 0.06f + t * h * 1.12f;
            float x = Hash(i + 50, 41) * w + MathF.Cos((float)(omega + i)) * minS * 0.028f;
            float sz = minS * (0.009f + Hash(i + 50, 42) * 0.009f);
            float fade = MathF.Sin(t * MathF.PI);

            var prevXf = ds.Transform;
            ds.Transform = Matrix3x2.CreateRotation((float)(omega * (i % 2 == 0 ? 1 : -1) + i), new Vector2(x, y)) * prevXf;
            using var crystal = CreateSnowflakeCrystalGeometry(device, new Vector2(x, y), sz);
            ds.DrawGeometry(crystal, Color.FromArgb((byte)(fade * 185), snowTint.R, snowTint.G, snowTint.B), Math.Max(0.9f, sz * 0.11f));
            ds.Transform = prevXf;
        }

        for (int i = 0; i < 8; i++)
        {
            float t = (float)((Hash(i + 80, 40) + phase * 2.0) % 1.0);
            float y = -h * 0.12f + t * h * 1.24f;
            float x = Hash(i + 80, 41) * w + MathF.Sin((float)(omega + i * 1.5f)) * minS * 0.045f;
            float r = minS * (0.022f + Hash(i + 80, 42) * 0.024f);
            byte a = (byte)(MathF.Sin(t * MathF.PI) * (isLight ? 70 : 95));

            using var bokeh = new CanvasRadialGradientBrush(device,
                Color.FromArgb(a, snowTint.R, snowTint.G, snowTint.B),
                Color.FromArgb(0, snowTint.R, snowTint.G, snowTint.B))
            {
                Center = new Vector2(x, y), RadiusX = r, RadiusY = r
            };
            ds.FillCircle(x, y, r, bokeh);
        }
    }

    private static void Draw07MidsummerFireflies(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, bool isLight)
    {
        float minS = Math.Min(w, h);
        var prevBlend = ds.Blend;
        if (!isLight) ds.Blend = CanvasBlend.Add;

        for (int i = 0; i < 22; i++)
        {
            int fx = 1 + (i % 2);
            int fy = 1 + ((i + 1) % 3);
            float p0 = Hash(i, 50) * 6.28318f;
            float cx = (0.08f + Hash(i, 51) * 0.84f) * w + MathF.Sin((float)(omega * fx + p0)) * minS * 0.065f;
            float cy = (0.14f + Hash(i, 52) * 0.78f) * h + MathF.Cos((float)(omega * fy + p0 * 1.3f)) * minS * 0.055f;

            int blinkCycles = 1 + (i % 2);
            float glow = MathF.Pow(0.5f + 0.5f * MathF.Sin((float)(omega * blinkCycles + Hash(i, 53) * 6.283f)), 2.6f);
            float r = minS * (0.016f + Hash(i, 54) * 0.026f) * (0.65f + 0.55f * glow);

            using var bloom = new CanvasRadialGradientBrush(device, new[]
            {
                new CanvasGradientStop { Position = 0.00f, Color = Color.FromArgb((byte)(230 * glow), 255, 255, 224) },
                new CanvasGradientStop { Position = 0.24f, Color = Color.FromArgb((byte)(165 * glow), 228, 255, 118) },
                new CanvasGradientStop { Position = 0.62f, Color = Color.FromArgb((byte)(55 * glow), 178, 220, 64) },
                new CanvasGradientStop { Position = 1.00f, Color = Color.FromArgb(0, 140, 180, 40) },
            })
            {
                Center = new Vector2(cx, cy), RadiusX = r, RadiusY = r
            };
            ds.FillCircle(cx, cy, r, bloom);
            ds.FillCircle(cx, cy, Math.Max(1.2f, r * 0.12f), Color.FromArgb((byte)(245 * glow), 255, 255, 245));
        }

        ds.Blend = prevBlend;
    }

    private static void Draw08MidnightRainGlass(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, bool isLight)
    {
        float minS = Math.Min(w, h);

        for (int i = 0; i < 26; i++)
        {
            bool sliding = i < 8;
            float t = sliding ? (float)((Hash(i, 60) + phase) % 1.0) : Hash(i, 60);
            float rx = (0.05f + Hash(i, 61) * 0.90f) * w;
            float ry = sliding ? (-h * 0.04f + t * h * 1.08f) : (0.06f + Hash(i, 62) * 0.88f) * h;
            float rad = minS * (sliding ? (0.0065f + Hash(i, 63) * 0.005f) : (0.003f + Hash(i, 63) * 0.007f));
            float fade = sliding ? MathF.Sin(t * MathF.PI) : 1.0f;

            if (sliding)
            {
                float trailH = rad * 10f;
                using var trail = new CanvasLinearGradientBrush(device,
                    Color.FromArgb(0, 220, 238, 255),
                    Color.FromArgb((byte)(62 * fade), 220, 238, 255))
                {
                    StartPoint = new Vector2(rx, ry - trailH),
                    EndPoint = new Vector2(rx, ry)
                };
                ds.FillRoundedRectangle(rx - rad * 0.35f, ry - trailH, rad * 0.7f, trailH, rad * 0.35f, rad * 0.35f, trail);
            }

            ds.FillEllipse(rx, ry + rad * 0.25f, rad * 1.05f, rad * 1.15f, Color.FromArgb((byte)((isLight ? 45 : 85) * fade), 8, 12, 20));

            using var dropBrush = new CanvasRadialGradientBrush(device, new[]
            {
                new CanvasGradientStop { Position = 0.0f, Color = Color.FromArgb((byte)(35 * fade), 255, 255, 255) },
                new CanvasGradientStop { Position = 0.72f, Color = Color.FromArgb((byte)(24 * fade), 185, 215, 245) },
                new CanvasGradientStop { Position = 1.0f, Color = Color.FromArgb((byte)(110 * fade), 240, 248, 255) },
            })
            {
                Center = new Vector2(rx, ry),
                OriginOffset = new Vector2(-rad * 0.25f, -rad * 0.25f),
                RadiusX = rad,
                RadiusY = rad * 1.12f
            };
            ds.FillEllipse(rx, ry, rad, rad * 1.12f, dropBrush);

            ds.FillCircle(rx - rad * 0.32f, ry - rad * 0.34f, Math.Max(0.9f, rad * 0.22f), Color.FromArgb((byte)(210 * fade), 255, 255, 255));
            ds.FillCircle(rx + rad * 0.24f, ry + rad * 0.42f, Math.Max(0.7f, rad * 0.14f), Color.FromArgb((byte)(120 * fade), 210, 235, 255));
        }

        for (int i = 0; i < 5; i++)
        {
            float t = (float)((Hash(i + 90, 60) + phase) % 1.0);
            float cx = (0.14f + Hash(i + 90, 61) * 0.72f) * w;
            float cy = (0.18f + Hash(i + 90, 62) * 0.64f) * h;
            float maxR = minS * 0.095f;
            float r = maxR * t;
            byte a = (byte)((1f - t) * (1f - t) * (isLight ? 75 : 105));
            ds.DrawCircle(cx, cy, r, Color.FromArgb(a, 225, 240, 255), Math.Max(0.8f, minS * 0.0016f));
            if (t > 0.22f)
            {
                float r2 = maxR * (t - 0.22f);
                ds.DrawCircle(cx, cy, r2, Color.FromArgb((byte)(a * 0.6f), 225, 240, 255), Math.Max(0.6f, minS * 0.0012f));
            }
        }
    }

    private static void Draw09AuroraRibbons(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, bool isLight)
    {
        float minS = Math.Min(w, h);
        var prevBlend = ds.Blend;
        if (!isLight) ds.Blend = CanvasBlend.Add;

        Color[][] palettes =
        {
            new[] { Color.FromArgb(0, 20, 235, 165), Color.FromArgb(52, 42, 245, 175), Color.FromArgb(32, 86, 170, 255), Color.FromArgb(0, 128, 70, 240) },
            new[] { Color.FromArgb(0, 80, 150, 255), Color.FromArgb(46, 118, 220, 255), Color.FromArgb(34, 178, 96, 255), Color.FromArgb(0, 120, 40, 210) },
        };

        for (int layer = 0; layer < 2; layer++)
        {
            float baseY = h * (0.24f + layer * 0.14f);
            float curtainH = h * (0.34f + layer * 0.08f);
            int cols = 28;
            float stepX = (float)w / cols;

            for (int c = 0; c < cols; c++)
            {
                float u = (float)c / cols;
                float wave = MathF.Sin((float)(u * 6.283f * (1 + layer) + omega * (layer == 0 ? 1 : -1))) * minS * 0.065f
                           + MathF.Cos((float)(u * 12.566f - omega)) * minS * 0.024f;
                float shimmer = 0.45f + 0.55f * MathF.Sin((float)(u * 18.85f + omega * 2 + layer));
                float x = c * stepX;
                float yTop = baseY + wave - curtainH * 0.45f;
                float yBot = baseY + wave + curtainH * 0.55f;

                var pal = palettes[layer];
                float aMul = (isLight ? 0.55f : 1.0f) * shimmer * MathF.Sin(u * MathF.PI);

                using var colBrush = new CanvasLinearGradientBrush(device, new[]
                {
                    new CanvasGradientStop { Position = 0.00f, Color = Color.FromArgb(0, pal[0].R, pal[0].G, pal[0].B) },
                    new CanvasGradientStop { Position = 0.35f, Color = Color.FromArgb((byte)(pal[1].A * aMul), pal[1].R, pal[1].G, pal[1].B) },
                    new CanvasGradientStop { Position = 0.72f, Color = Color.FromArgb((byte)(pal[2].A * aMul), pal[2].R, pal[2].G, pal[2].B) },
                    new CanvasGradientStop { Position = 1.00f, Color = Color.FromArgb(0, pal[3].R, pal[3].G, pal[3].B) },
                })
                {
                    StartPoint = new Vector2(x, yTop),
                    EndPoint = new Vector2(x, yBot),
                };
                ds.FillRectangle(x - stepX * 0.35f, yTop, stepX * 1.7f, yBot - yTop, colBrush);
            }
        }

        ds.Blend = prevBlend;
    }

    private static void Draw10AnalogLightLeaks(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, bool isLight)
    {
        float minS = Math.Min(w, h);
        var prevBlend = ds.Blend;
        if (!isLight) ds.Blend = CanvasBlend.Add;

        float p1 = 0.40f + 0.60f * (0.5f + 0.5f * MathF.Sin((float)omega));
        float p2 = 0.35f + 0.65f * (0.5f + 0.5f * MathF.Cos((float)omega + 1.2f));
        float scale = isLight ? 0.62f : 1.0f;

        Vector2 leftC = new(-w * 0.04f, h * (0.72f + 0.08f * MathF.Sin((float)omega)));
        using (var burn1 = new CanvasRadialGradientBrush(device, new[]
        {
            new CanvasGradientStop { Position = 0.00f, Color = Color.FromArgb((byte)(108 * p1 * scale), 255, 118, 42) },
            new CanvasGradientStop { Position = 0.45f, Color = Color.FromArgb((byte)(68 * p1 * scale), 235, 58, 34) },
            new CanvasGradientStop { Position = 1.00f, Color = Color.FromArgb(0, 180, 24, 18) },
        })
        {
            Center = leftC, RadiusX = minS * 0.58f, RadiusY = minS * 0.78f
        })
        {
            ds.FillEllipse(leftC.X, leftC.Y, minS * 0.58f, minS * 0.78f, burn1);
        }

        float xLeak = w * (0.94f + 0.03f * MathF.Cos((float)omega));
        using (var burn2 = new CanvasRadialGradientBrush(device, new[]
        {
            new CanvasGradientStop { Position = 0.00f, Color = Color.FromArgb((byte)(96 * p2 * scale), 255, 206, 110) },
            new CanvasGradientStop { Position = 0.50f, Color = Color.FromArgb((byte)(48 * p2 * scale), 245, 112, 46) },
            new CanvasGradientStop { Position = 1.00f, Color = Color.FromArgb(0, 200, 60, 20) },
        })
        {
            Center = new Vector2(xLeak, h * 0.18f), RadiusX = minS * 0.34f, RadiusY = h * 0.56f
        })
        {
            ds.FillEllipse(xLeak, h * 0.18f, minS * 0.34f, h * 0.56f, burn2);
        }

        using (var edge = new CanvasLinearGradientBrush(device,
            Color.FromArgb((byte)(34 * p1 * scale), 255, 74, 38),
            Color.FromArgb(0, 255, 74, 38))
        {
            StartPoint = new Vector2(0, 0), EndPoint = new Vector2(0, h * 0.16f)
        })
        {
            ds.FillRectangle(0, 0, w, h * 0.16f, edge);
        }

        ds.Blend = prevBlend;
    }

    private static void Draw11AnamorphicFlare(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, Color accent, bool isLight)
    {
        float minS = Math.Min(w, h);
        var prevBlend = ds.Blend;
        if (!isLight) ds.Blend = CanvasBlend.Add;

        float breath = 0.65f + 0.35f * MathF.Sin((float)omega);
        float aScale = isLight ? 0.58f : 1.0f;

        Vector2 src = new(w * (0.28f + 0.08f * MathF.Sin((float)omega)), h * (0.24f + 0.03f * MathF.Cos((float)omega)));
        Vector2 center = new(w * 0.5f, h * 0.5f);
        Vector2 axis = center - src;

        using (var streak = new CanvasRadialGradientBrush(device, new[]
        {
            new CanvasGradientStop { Position = 0.00f, Color = Color.FromArgb((byte)(165 * breath * aScale), 235, 248, 255) },
            new CanvasGradientStop { Position = 0.25f, Color = Color.FromArgb((byte)(92 * breath * aScale), 112, 188, 255) },
            new CanvasGradientStop { Position = 0.68f, Color = Color.FromArgb((byte)(32 * breath * aScale), 82, 128, 255) },
            new CanvasGradientStop { Position = 1.00f, Color = Color.FromArgb(0, 60, 100, 240) },
        })
        {
            Center = src, RadiusX = w * 0.78f, RadiusY = minS * 0.034f
        })
        {
            ds.FillEllipse(src.X, src.Y, w * 0.78f, minS * 0.034f, streak);
        }

        using (var core = new CanvasRadialGradientBrush(device,
            Color.FromArgb((byte)(135 * breath * aScale), 255, 250, 240),
            Color.FromArgb(0, 140, 200, 255))
        {
            Center = src, RadiusX = minS * 0.16f, RadiusY = minS * 0.16f
        })
        {
            ds.FillCircle(src, minS * 0.16f, core);
        }

        (float pos, float r, Color col)[] ghosts =
        {
            (0.65f, minS * 0.032f, Color.FromArgb(52, 120, 215, 255)),
            (1.18f, minS * 0.056f, Color.FromArgb(36, accent.R, accent.G, accent.B)),
            (1.55f, minS * 0.022f, Color.FromArgb(62, 180, 245, 220)),
            (1.92f, minS * 0.072f, Color.FromArgb(32, 145, 130, 255)),
            (2.25f, minS * 0.038f, Color.FromArgb(44, 255, 196, 135)),
        };

        foreach (var g in ghosts)
        {
            Vector2 gc = src + axis * g.pos;
            using var hex = CreateRegularPolygonGeometry(device, gc, g.r, 6, 0.25f);
            byte a = (byte)(g.col.A * breath * aScale);
            ds.FillGeometry(hex, Color.FromArgb(a, g.col.R, g.col.G, g.col.B));
            ds.DrawGeometry(hex, Color.FromArgb((byte)(a * 1.35f), 255, 255, 255), Math.Max(0.8f, minS * 0.0016f));
        }

        ds.Blend = prevBlend;
    }

    private static void Draw12LiquidCaustics(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, Color accent, bool isLight)
    {
        float minS = Math.Min(w, h);
        var prevBlend = ds.Blend;
        if (!isLight) ds.Blend = CanvasBlend.Add;

        Color cTint = isLight
            ? Color.FromArgb(255, 120, 175, 210)
            : Color.FromArgb(255, (byte)Math.Min(255, accent.R + 90), (byte)Math.Min(255, accent.G + 110), 255);

        for (int i = 0; i < 14; i++)
        {
            float cx = (0.06f + Hash(i, 70) * 0.88f) * w + MathF.Sin((float)(omega + i * 1.1f)) * minS * 0.045f;
            float cy = (0.08f + Hash(i, 71) * 0.84f) * h + MathF.Cos((float)(omega + i * 1.4f)) * minS * 0.038f;
            float rx = minS * (0.08f + Hash(i, 72) * 0.11f) * (0.85f + 0.22f * MathF.Sin((float)(omega * 2 + i)));
            float ry = rx * (0.36f + Hash(i, 73) * 0.28f);
            float ang = Hash(i, 74) * 3.14f + MathF.Sin((float)(omega + i)) * 0.25f;

            var prevXf = ds.Transform;
            ds.Transform = Matrix3x2.CreateRotation(ang, new Vector2(cx, cy)) * prevXf;

            byte a = (byte)(isLight ? 24 : 34);
            using var causticRing = new CanvasRadialGradientBrush(device, new[]
            {
                new CanvasGradientStop { Position = 0.00f, Color = Color.FromArgb((byte)(a * 0.35f), cTint.R, cTint.G, cTint.B) },
                new CanvasGradientStop { Position = 0.72f, Color = Color.FromArgb(a, 240, 252, 255) },
                new CanvasGradientStop { Position = 0.88f, Color = Color.FromArgb((byte)(a * 1.45f), 255, 255, 255) },
                new CanvasGradientStop { Position = 1.00f, Color = Color.FromArgb(0, cTint.R, cTint.G, cTint.B) },
            })
            {
                Center = new Vector2(cx, cy), RadiusX = rx, RadiusY = ry
            };
            ds.FillEllipse(cx, cy, rx, ry, causticRing);
            ds.Transform = prevXf;
        }

        ds.Blend = prevBlend;
    }

    private static void Draw13FloatingGoldLeaf(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega)
    {
        float minS = Math.Min(w, h);
        const int count = 26;

        for (int i = 0; i < count; i++)
        {
            float z = 0.3f + Hash(i, 80) * 0.7f;
            float t = (float)((Hash(i, 81) + phase) % 1.0);
            float fade = MathF.Sin(t * MathF.PI);

            float cx = Hash(i, 82) * w + MathF.Sin((float)(omega + i * 0.8f)) * minS * 0.03f;
            float cy = h * 1.06f - t * h * 1.12f;
            float sz = minS * (0.006f + z * 0.013f);

            float rot = (float)(omega * (1 + (i % 2)) + Hash(i, 83) * 6.283f);
            float tumble = MathF.Cos(rot * 1.5f + i);
            float scaleX = 0.18f + 0.82f * MathF.Abs(tumble);
            float glint = MathF.Pow(1f - MathF.Abs(tumble), 4f);

            var prevXf = ds.Transform;
            ds.Transform =
                Matrix3x2.CreateScale(scaleX, 1f) *
                Matrix3x2.CreateRotation(rot) *
                Matrix3x2.CreateTranslation(cx, cy) *
                prevXf;

            using var flake = CreateIrregularFoilGeometry(device, sz, i);
            byte a = (byte)(fade * (165 + z * 80));
            using var goldGrad = new CanvasLinearGradientBrush(device,
                Color.FromArgb(a, 255, 245, 205),
                Color.FromArgb(a, 198, 152, 68))
            {
                StartPoint = new Vector2(-sz, -sz),
                EndPoint = new Vector2(sz, sz)
            };
            ds.FillGeometry(flake, goldGrad);

            if (glint > 0.35f)
            {
                ds.FillGeometry(flake, Color.FromArgb((byte)(fade * glint * 220), 255, 252, 238));
            }
            ds.Transform = prevXf;
        }
    }

    private static void Draw14WindowSunbeams(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, bool isLight)
    {
        float minS = Math.Min(w, h);
        float shift = MathF.Sin((float)omega) * minS * 0.036f;

        var prevXf = ds.Transform;
        ds.Transform = Matrix3x2.CreateRotation(-0.36f, new Vector2(w * 0.5f, h * 0.5f)) * prevXf;

        int slats = 6;
        float step = h * 1.45f / slats;
        for (int i = -1; i <= slats; i++)
        {
            float y = -h * 0.22f + i * step + shift;
            using (var shadow = new CanvasLinearGradientBrush(device, new[]
            {
                new CanvasGradientStop { Position = 0.00f, Color = Color.FromArgb(0, 12, 8, 4) },
                new CanvasGradientStop { Position = 0.22f, Color = Color.FromArgb((byte)(isLight ? 32 : 52), 10, 7, 4) },
                new CanvasGradientStop { Position = 0.78f, Color = Color.FromArgb((byte)(isLight ? 32 : 52), 10, 7, 4) },
                new CanvasGradientStop { Position = 1.00f, Color = Color.FromArgb(0, 12, 8, 4) },
            })
            {
                StartPoint = new Vector2(0, y),
                EndPoint = new Vector2(0, y + step * 0.52f)
            })
            {
                ds.FillRectangle(-w * 0.35f, y, w * 1.7f, step * 0.52f, shadow);
            }

            using (var beam = new CanvasLinearGradientBrush(device, new[]
            {
                new CanvasGradientStop { Position = 0.00f, Color = Color.FromArgb(0, 255, 240, 206) },
                new CanvasGradientStop { Position = 0.50f, Color = Color.FromArgb((byte)(isLight ? 24 : 34), 255, 242, 212) },
                new CanvasGradientStop { Position = 1.00f, Color = Color.FromArgb(0, 255, 240, 206) },
            })
            {
                StartPoint = new Vector2(0, y + step * 0.50f),
                EndPoint = new Vector2(0, y + step * 0.96f)
            })
            {
                ds.FillRectangle(-w * 0.35f, y + step * 0.50f, w * 1.7f, step * 0.46f, beam);
            }
        }
        ds.Transform = prevXf;

        for (int i = 0; i < 28; i++)
        {
            float t = (float)((Hash(i, 90) + phase) % 1.0);
            float dx = (Hash(i, 91) + t * 0.08f) * w;
            float dy = Hash(i, 92) * h + MathF.Sin((float)(omega + i)) * minS * 0.015f;
            float tw = MathF.Sin(t * MathF.PI) * (0.4f + 0.6f * MathF.Sin((float)(omega * 2 + i)));
            ds.FillCircle(dx, dy, minS * (0.0015f + Hash(i, 93) * 0.0028f), Color.FromArgb((byte)(145 * tw), 255, 246, 224));
        }
    }

    private static void Draw15CityNeonBokeh(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, Color accent, bool isLight)
    {
        float minS = Math.Min(w, h);
        var prevBlend = ds.Blend;
        if (!isLight) ds.Blend = CanvasBlend.Add;

        Color[] cityCols =
        {
            Color.FromArgb(255, 255, 186, 112),
            Color.FromArgb(255, 116, 218, 255),
            Color.FromArgb(255, 255, 118, 168),
            accent
        };

        for (int i = 0; i < 16; i++)
        {
            float cx = (0.05f + Hash(i, 100) * 0.90f) * w + MathF.Sin((float)(omega + i)) * minS * 0.018f;
            float cy = (0.08f + Hash(i, 101) * 0.84f) * h + MathF.Cos((float)(omega + i * 1.3f)) * minS * 0.016f;
            float r = minS * (0.024f + Hash(i, 102) * 0.052f);
            float breath = 0.62f + 0.38f * MathF.Sin((float)(omega + Hash(i, 103) * 6.283f));
            Color col = cityCols[i % cityCols.Length];
            byte a = (byte)((isLight ? 42 : 58) * breath);

            using var disc = new CanvasRadialGradientBrush(device, new[]
            {
                new CanvasGradientStop { Position = 0.00f, Color = Color.FromArgb((byte)(a * 0.55f), col.R, col.G, col.B) },
                new CanvasGradientStop { Position = 0.78f, Color = Color.FromArgb((byte)(a * 0.72f), col.R, col.G, col.B) },
                new CanvasGradientStop { Position = 0.93f, Color = Color.FromArgb((byte)(a * 1.25f), col.R, col.G, col.B) },
                new CanvasGradientStop { Position = 1.00f, Color = Color.FromArgb(0, col.R, col.G, col.B) },
            })
            {
                Center = new Vector2(cx, cy), RadiusX = r, RadiusY = r
            };

            if (i % 3 == 0)
            {
                using var hex = CreateRegularPolygonGeometry(device, new Vector2(cx, cy), r, 6, 0.2f);
                ds.FillGeometry(hex, disc);
            }
            else
            {
                ds.FillCircle(cx, cy, r, disc);
                ds.DrawCircle(cx - 1.2f, cy, r * 0.94f, Color.FromArgb((byte)(a * 0.45f), 110, 230, 255), 1.0f);
                ds.DrawCircle(cx + 1.2f, cy, r * 0.94f, Color.FromArgb((byte)(a * 0.45f), 255, 110, 165), 1.0f);
            }
        }

        ds.Blend = prevBlend;
    }

    private static void Draw16LuminousButterflies(
        CanvasDevice device, CanvasDrawingSession ds, int w, int h, double phase, double omega, Color accent, bool isLight)
    {
        float minS = Math.Min(w, h);
        var prevBlend = ds.Blend;
        if (!isLight) ds.Blend = CanvasBlend.Add;

        for (int i = 0; i < 4; i++)
        {
            float pOff = Hash(i, 110) * 6.28318f;
            float cx = w * (0.20f + i * 0.20f) + MathF.Sin((float)(omega + pOff)) * minS * 0.14f;
            float cy = h * (0.26f + (i % 2) * 0.42f) + MathF.Sin((float)(omega * 2 + pOff)) * minS * 0.08f;

            float vx = MathF.Cos((float)(omega + pOff)) * 0.14f;
            float vy = 2f * MathF.Cos((float)(omega * 2 + pOff)) * 0.08f;
            float heading = MathF.Atan2(vy, vx) + MathF.PI * 0.5f;

            float flap = 0.26f + 0.74f * MathF.Abs(MathF.Sin((float)(omega * 6.0 + i * 1.4f)));
            float sz = minS * (0.024f + (i % 2) * 0.011f);

            for (int tr = 1; tr <= 6; tr++)
            {
                double pastW = omega - tr * 0.09;
                float tx = w * (0.20f + i * 0.20f) + MathF.Sin((float)(pastW + pOff)) * minS * 0.14f;
                float ty = h * (0.26f + (i % 2) * 0.42f) + MathF.Sin((float)(pastW * 2 + pOff)) * minS * 0.08f;
                float aF = 1f - tr / 7f;
                ds.FillCircle(tx, ty, minS * 0.0026f * aF, Color.FromArgb((byte)(150 * aF), 255, 244, 218));
            }

            using (var aura = new CanvasRadialGradientBrush(device,
                Color.FromArgb(isLight ? (byte)65 : (byte)85, accent.R, accent.G, accent.B),
                Color.FromArgb(0, accent.R, accent.G, accent.B))
            {
                Center = new Vector2(cx, cy), RadiusX = sz * 1.6f, RadiusY = sz * 1.6f
            })
            {
                ds.FillCircle(cx, cy, sz * 1.6f, aura);
            }

            var prevXf = ds.Transform;
            ds.Transform = Matrix3x2.CreateRotation(heading, new Vector2(cx, cy)) * prevXf;

            for (int side = -1; side <= 1; side += 2)
            {
                using var wing = CreateButterflyWingGeometry(device, new Vector2(cx, cy), sz, side * flap);
                using var wingBrush = new CanvasLinearGradientBrush(device,
                    Color.FromArgb(isLight ? (byte)165 : (byte)205, 255, 252, 245),
                    Color.FromArgb(isLight ? (byte)135 : (byte)175, accent.R, accent.G, accent.B))
                {
                    StartPoint = new Vector2(cx, cy),
                    EndPoint = new Vector2(cx + side * sz * flap, cy - sz * 0.5f)
                };
                ds.FillGeometry(wing, wingBrush);
                ds.DrawGeometry(wing, Color.FromArgb(180, 255, 255, 255), Math.Max(0.7f, sz * 0.03f));
            }

            ds.Transform = prevXf;
        }

        ds.Blend = prevBlend;
    }

    private static CanvasGeometry CreateDiamondStarGeometry(
        CanvasDevice device, Vector2 c, float sz, float xStretch, float innerRatio)
    {
        using var pb = new CanvasPathBuilder(device);
        float rx = sz * xStretch;
        float ry = sz;
        float k = sz * innerRatio;

        pb.BeginFigure(new Vector2(c.X, c.Y - ry));
        pb.AddCubicBezier(new Vector2(c.X, c.Y - k), new Vector2(c.X + k, c.Y), new Vector2(c.X + rx, c.Y));
        pb.AddCubicBezier(new Vector2(c.X + k, c.Y), new Vector2(c.X, c.Y + k), new Vector2(c.X, c.Y + ry));
        pb.AddCubicBezier(new Vector2(c.X, c.Y + k), new Vector2(c.X - k, c.Y), new Vector2(c.X - rx, c.Y));
        pb.AddCubicBezier(new Vector2(c.X - k, c.Y), new Vector2(c.X, c.Y - k), new Vector2(c.X, c.Y - ry));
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
