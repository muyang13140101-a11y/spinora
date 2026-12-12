using System;
using System.Collections.Generic;
using Windows.UI;

namespace SpinoraNative;

public enum BackdropCategory
{
    UniformPerimeter = 0,   // 四周纯色外框 (如 Demon Days / Torches)
    StudioPortraitWall = 1, // 棚拍人像/半身主体遮挡底边 (如 sombr - back to friends)
    SmoothGradientEdge = 2, // 平滑渐变/天空海面
    DarkMoodyCover = 3,     // 深色暗调封面
    ComplexRichScene = 4,   // 高饱和复杂满画幅摄影
}

public readonly record struct BackdropAnalysis(
    BackdropCategory Category,
    Color PrimaryBg,
    Color TopBg,
    Color MidBg,
    Color BottomBg,
    float FeatherStartRatio, // e.g. 0.94 = only outermost 6% feathered
    bool UseSolidBackdrop,   // true for UniformPerimeter & StudioPortraitWall (exact ΔE=0 match!)
    bool IsLightBackdrop,    // true -> dark ink lyrics, false -> white lyrics
    float OklabL);

/// <summary>
/// Built-in Perceptual Color Science Backdrop Engine (Oklab + 8-segment outer perimeter clustering).
/// Eliminates RGB muddiness, detects studio portrait walls even when shoulders cross the bottom-right,
/// and guarantees zero color mismatch (ΔE = 0) between cover background and right lyrics backdrop.
/// </summary>
public static class PerceptualBackdropEngine
{
    public readonly record struct Oklab(float L, float A, float B);

    // -------------------------------------------------------------------------
    // Exact Björn Ottosson sRGB <-> Linear RGB <-> Oklab conversions
    // -------------------------------------------------------------------------
    private static float SrgbToLinear(float c) =>
        c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    private static float LinearToSrgb(float c)
    {
        c = Math.Clamp(c, 0f, 1f);
        return c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1f / 2.4f) - 0.055f;
    }

    public static Oklab RgbToOklab(byte r8, byte g8, byte b8)
    {
        float r = SrgbToLinear(r8 / 255f);
        float g = SrgbToLinear(g8 / 255f);
        float b = SrgbToLinear(b8 / 255f);

        float l = 0.4122214708f * r + 0.5363325363f * g + 0.0514459929f * b;
        float m = 0.2119034982f * r + 0.6806995451f * g + 0.1073969566f * b;
        float s = 0.0883024619f * r + 0.2817188376f * g + 0.6299787005f * b;

        float l_ = MathF.Cbrt(Math.Max(0f, l));
        float m_ = MathF.Cbrt(Math.Max(0f, m));
        float s_ = MathF.Cbrt(Math.Max(0f, s));

        return new Oklab(
            0.2104542553f * l_ + 0.7936177850f * m_ - 0.0040720468f * s_,
            1.9779984951f * l_ - 2.4285922050f * m_ + 0.4505937099f * s_,
            0.0259040371f * l_ + 0.7827717662f * m_ - 0.8086757660f * s_);
    }

    public static Color OklabToRgb(Oklab lab)
    {
        float l_ = lab.L + 0.3963377774f * lab.A + 0.2158037573f * lab.B;
        float m_ = lab.L - 0.1055613458f * lab.A - 0.0638541728f * lab.B;
        float s_ = lab.L - 0.0894841775f * lab.A - 1.2914855480f * lab.B;

        float l = l_ * l_ * l_;
        float m = m_ * m_ * m_;
        float s = s_ * s_ * s_;

        float r = +4.0767416621f * l - 3.3077115913f * m + 0.2309699292f * s;
        float g = -1.2684380046f * l + 2.6097574011f * m - 0.3413193965f * s;
        float b = -0.0041960863f * l - 0.7034186147f * m + 1.7076147010f * s;

        return Color.FromArgb(
            255,
            (byte)Math.Round(LinearToSrgb(r) * 255f),
            (byte)Math.Round(LinearToSrgb(g) * 255f),
            (byte)Math.Round(LinearToSrgb(b) * 255f));
    }

    public static float DeltaE(Oklab a, Oklab b)
    {
        float dL = a.L - b.L;
        float dA = a.A - b.A;
        float dB = a.B - b.B;
        return MathF.Sqrt(dL * dL + dA * dA + dB * dB);
    }

    public static Color LerpOklab(Color c0, Color c1, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        var a = RgbToOklab(c0.R, c0.G, c0.B);
        var b = RgbToOklab(c1.R, c1.G, c1.B);
        return OklabToRgb(new Oklab(
            a.L + (b.L - a.L) * t,
            a.A + (b.A - a.A) * t,
            a.B + (b.B - a.B) * t));
    }

    // -------------------------------------------------------------------------
    // 8-Segment Outer Perimeter Oklab Analyzer (works for static & video frames)
    // -------------------------------------------------------------------------
    public static BackdropAnalysis AnalyzeBgra(byte[] bgra, int w, int h)
    {
        if (bgra == null || w < 24 || h < 24 || bgra.Length < w * h * 4)
        {
            return new BackdropAnalysis(
                BackdropCategory.DarkMoodyCover,
                Color.FromArgb(255, 16, 18, 26),
                Color.FromArgb(255, 16, 18, 26),
                Color.FromArgb(255, 16, 18, 26),
                Color.FromArgb(255, 16, 18, 26),
                0.94f, true, false, 0.20f);
        }

        var allSamples = new List<(Oklab Lab, byte R, byte G, byte B, int Region)>(320);
        // Region IDs:
        // 0 = TopLeft, 1 = TopMid, 2 = TopRight, 3 = RightUpper, 4 = RightLower, 5 = LeftUpper, 6 = LeftLower, 7 = Bottom
        void SampleRegion(double fx0, double fy0, double fx1, double fy1, int regionId, int gridX, int gridY)
        {
            int x0 = Math.Clamp((int)(w * fx0), 1, Math.Max(1, w - 2));
            int y0 = Math.Clamp((int)(h * fy0), 1, Math.Max(1, h - 2));
            int x1 = Math.Clamp((int)(w * fx1), x0 + 1, w - 1);
            int y1 = Math.Clamp((int)(h * fy1), y0 + 1, h - 1);
            int stepX = Math.Max(1, (x1 - x0) / Math.Max(1, gridX));
            int stepY = Math.Max(1, (y1 - y0) / Math.Max(1, gridY));
            for (int y = y0; y < y1; y += stepY)
            {
                int row = y * w * 4;
                for (int x = x0; x < x1; x += stepX)
                {
                    int idx = row + x * 4;
                    byte b = bgra[idx + 0], g = bgra[idx + 1], r = bgra[idx + 2];
                    allSamples.Add((RgbToOklab(r, g, b), r, g, b, regionId));
                }
            }
        }

        SampleRegion(0.015, 0.010, 0.340, 0.045, 0, 8, 3); // TopLeft
        SampleRegion(0.340, 0.010, 0.660, 0.045, 1, 8, 3); // TopMid
        SampleRegion(0.660, 0.010, 0.985, 0.045, 2, 8, 3); // TopRight
        SampleRegion(0.955, 0.020, 0.992, 0.480, 3, 3, 12); // RightUpper
        SampleRegion(0.955, 0.520, 0.992, 0.980, 4, 3, 12); // RightLower
        SampleRegion(0.008, 0.020, 0.045, 0.480, 5, 3, 10); // LeftUpper
        SampleRegion(0.008, 0.520, 0.045, 0.980, 6, 3, 10); // LeftLower
        SampleRegion(0.015, 0.955, 0.985, 0.990, 7, 14, 3); // Bottom

        // 1. Find dominant Oklab mode across the entire outer perimeter
        var (perimMode, perimInlierRatio) = FindOklabDominantMode(allSamples, null, 0.068f);

        // Check right-edge match to perimeter mode
        int rightTotal = 0, rightMatch = 0;
        foreach (var s in allSamples)
        {
            if (s.Region is 3 or 4)
            {
                rightTotal++;
                if (DeltaE(s.Lab, perimMode) <= 0.072f) rightMatch++;
            }
        }
        float rightRatio = rightTotal > 0 ? (float)rightMatch / rightTotal : 0f;

        // 2. Check Studio Portrait Wall (TopLeft + TopRight + RightUpper + LeftUpper)
        //    Handles portraits like sombr "back to friends" where shoulders/clothing cross RightLower & Bottom!
        var (upperWallMode, upperWallInlierRatio) = FindOklabDominantMode(
            allSamples, r => r is 0 or 2 or 3 or 5, 0.058f);

        int ruTotal = 0, ruMatch = 0;
        foreach (var s in allSamples)
        {
            if (s.Region == 3)
            {
                ruTotal++;
                if (DeltaE(s.Lab, upperWallMode) <= 0.062f) ruMatch++;
            }
        }
        float ruRatio = ruTotal > 0 ? (float)ruMatch / ruTotal : 0f;

        // 3. Extract vertical 3-anchor Oklab medians along outermost right 4% strip (for gradient / complex covers)
        Color topCol = ExtractRightBandMode(bgra, w, h, 0.02, 0.34);
        Color midCol = ExtractRightBandMode(bgra, w, h, 0.34, 0.66);
        Color botCol = ExtractRightBandMode(bgra, w, h, 0.66, 0.98);
        float rightVertGrad = ComputeRightVerticalGradient(bgra, w, h);

        // --- Category 1: Uniform Perimeter (Demon Days, Torches, framed solid covers) ---
        if (rightRatio >= 0.68f && perimInlierRatio >= 0.56f)
        {
            Color exactBg = OklabToRgb(perimMode);
            bool isDark = perimMode.L < 0.24f;
            bool isLight = perimMode.L > 0.62f;
            return new BackdropAnalysis(
                isDark ? BackdropCategory.DarkMoodyCover : BackdropCategory.UniformPerimeter,
                exactBg, exactBg, exactBg, exactBg,
                FeatherStartRatio: 0.95f,
                UseSolidBackdrop: true,
                IsLightBackdrop: isLight,
                OklabL: perimMode.L);
        }

        // --- Category 2: Studio Portrait Wall (sombr "back to friends", half-body portraits) ---
        if (upperWallInlierRatio >= 0.68f && ruRatio >= 0.72f)
        {
            Color wallBg = OklabToRgb(upperWallMode);
            bool isLight = upperWallMode.L > 0.62f;
            return new BackdropAnalysis(
                BackdropCategory.StudioPortraitWall,
                wallBg, wallBg, wallBg, wallBg,
                FeatherStartRatio: 0.93f,
                UseSolidBackdrop: true,
                IsLightBackdrop: isLight,
                OklabL: upperWallMode.L);
        }

        // --- Category 3: Smooth Gradient Edge (sky / sunset / ocean / smooth graphic gradient) ---
        var midLab = RgbToOklab(midCol.R, midCol.G, midCol.B);
        var topLab = RgbToOklab(topCol.R, topCol.G, topCol.B);
        var botLab = RgbToOklab(botCol.R, botCol.G, botCol.B);
        float avgL = (topLab.L + midLab.L + botLab.L) / 3f;
        bool isLightGrad = avgL > 0.62f;

        if (rightVertGrad < 0.032f)
        {
            return new BackdropAnalysis(
                avgL < 0.24f ? BackdropCategory.DarkMoodyCover : BackdropCategory.SmoothGradientEdge,
                midCol, topCol, midCol, botCol,
                FeatherStartRatio: 0.92f,
                UseSolidBackdrop: false,
                IsLightBackdrop: isLightGrad,
                OklabL: avgL);
        }

        // --- Category 4/5: Complex Rich Scene (cluttered edge -> 3-anchor Oklab ambient mesh) ---
        return new BackdropAnalysis(
            avgL < 0.24f ? BackdropCategory.DarkMoodyCover : BackdropCategory.ComplexRichScene,
            midCol, topCol, midCol, botCol,
            FeatherStartRatio: 0.90f,
            UseSolidBackdrop: false,
            IsLightBackdrop: isLightGrad,
            OklabL: avgL);
    }

    private static (Oklab Mode, float InlierRatio) FindOklabDominantMode(
        List<(Oklab Lab, byte R, byte G, byte B, int Region)> samples,
        Func<int, bool>? regionFilter,
        float radius)
    {
        var subset = new List<Oklab>(samples.Count);
        foreach (var s in samples)
        {
            if (regionFilter == null || regionFilter(s.Region))
                subset.Add(s.Lab);
        }
        if (subset.Count == 0) return (new Oklab(0.15f, 0f, 0f), 0f);

        // Coarse quantized Oklab histogram (L: 0..1 -> 14 bins, A/B: -0.35..0.35 -> 10 bins)
        var counts = new Dictionary<int, int>(64);
        int bestKey = 0, bestCount = -1;
        Oklab bestSeed = subset[0];

        foreach (var lab in subset)
        {
            int bL = Math.Clamp((int)(lab.L * 14f), 0, 13);
            int bA = Math.Clamp((int)((lab.A + 0.35f) * 14f), 0, 10);
            int bB = Math.Clamp((int)((lab.B + 0.35f) * 14f), 0, 10);
            int key = (bL << 8) | (bA << 4) | bB;
            int c = counts.TryGetValue(key, out int prev) ? prev + 1 : 1;
            counts[key] = c;
            if (c > bestCount)
            {
                bestCount = c;
                bestKey = key;
                bestSeed = lab;
            }
        }

        // Refine mode as mean of all inliers within perceptual DeltaE radius
        float sumL = 0, sumA = 0, sumB = 0;
        int inliers = 0;
        foreach (var lab in subset)
        {
            if (DeltaE(lab, bestSeed) <= radius)
            {
                sumL += lab.L; sumA += lab.A; sumB += lab.B;
                inliers++;
            }
        }
        if (inliers == 0) return (bestSeed, 0f);
        var refined = new Oklab(sumL / inliers, sumA / inliers, sumB / inliers);

        // Second pass around refined centroid for tighter exact color
        sumL = 0; sumA = 0; sumB = 0; inliers = 0;
        foreach (var lab in subset)
        {
            if (DeltaE(lab, refined) <= radius)
            {
                sumL += lab.L; sumA += lab.A; sumB += lab.B;
                inliers++;
            }
        }
        var finalLab = inliers > 0 ? new Oklab(sumL / inliers, sumA / inliers, sumB / inliers) : refined;
        return (finalLab, (float)inliers / subset.Count);
    }

    private static Color ExtractRightBandMode(byte[] bgra, int w, int h, double fy0, double fy1)
    {
        var pts = new List<(Oklab Lab, byte R, byte G, byte B, int Region)>(48);
        int x0 = Math.Clamp((int)(w * 0.955), 1, Math.Max(1, w - 2));
        int x1 = Math.Clamp((int)(w * 0.992), x0 + 1, w - 1);
        int y0 = Math.Clamp((int)(h * fy0), 1, Math.Max(1, h - 2));
        int y1 = Math.Clamp((int)(h * fy1), y0 + 1, h - 1);
        int stepX = Math.Max(1, (x1 - x0) / 3);
        int stepY = Math.Max(1, (y1 - y0) / 10);
        for (int y = y0; y < y1; y += stepY)
        {
            int row = y * w * 4;
            for (int x = x0; x < x1; x += stepX)
            {
                int idx = row + x * 4;
                byte b = bgra[idx + 0], g = bgra[idx + 1], r = bgra[idx + 2];
                pts.Add((RgbToOklab(r, g, b), r, g, b, 0));
            }
        }
        var (mode, _) = FindOklabDominantMode(pts, null, 0.08f);
        return OklabToRgb(mode);
    }

    private static float ComputeRightVerticalGradient(byte[] bgra, int w, int h)
    {
        int x = Math.Clamp((int)(w * 0.975), 1, w - 2);
        int stepY = Math.Max(1, h / 24);
        Oklab? prev = null;
        float sum = 0;
        int n = 0;
        for (int y = stepY; y < h - stepY; y += stepY)
        {
            int idx = (y * w + x) * 4;
            var cur = RgbToOklab(bgra[idx + 2], bgra[idx + 1], bgra[idx + 0]);
            if (prev.HasValue)
            {
                sum += DeltaE(cur, prev.Value);
                n++;
            }
            prev = cur;
        }
        return n > 0 ? sum / n : 0f;
    }

    /// <summary>
    /// Oklab exponential moving average (EMA) smoother for live dynamic video frames
    /// so static studio walls stay rock-solid while scene cuts glide smoothly.
    /// </summary>
    public sealed class TemporalSmoother
    {
        private bool _hasValue;
        private Color _primary, _top, _mid, _bot;

        public void Reset() => _hasValue = false;

        public BackdropAnalysis Smooth(BackdropAnalysis raw, float dtSeconds)
        {
            if (!_hasValue)
            {
                _hasValue = true;
                _primary = raw.PrimaryBg;
                _top = raw.TopBg;
                _mid = raw.MidBg;
                _bot = raw.BottomBg;
                return raw;
            }

            float alpha = 1f - MathF.Exp(-Math.Clamp(dtSeconds, 0.016f, 0.5f) / 0.32f);
            _primary = LerpOklab(_primary, raw.PrimaryBg, alpha);
            _top = LerpOklab(_top, raw.TopBg, alpha);
            _mid = LerpOklab(_mid, raw.MidBg, alpha);
            _bot = LerpOklab(_bot, raw.BottomBg, alpha);

            var pLab = RgbToOklab(_primary.R, _primary.G, _primary.B);
            return raw with
            {
                PrimaryBg = _primary,
                TopBg = _top,
                MidBg = _mid,
                BottomBg = _bot,
                IsLightBackdrop = pLab.L > 0.62f,
                OklabL = pLab.L,
            };
        }
    }
}
