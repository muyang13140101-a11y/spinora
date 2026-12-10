using Windows.UI;

namespace SpinoraNative;

/// <summary>
/// 1:1 port of v3 src/colorExtractor.js:
/// Perceptual 36-hue-bin clustering with saturation/lightness/population weighting
/// (chroma^1.35 * lightScore * count^0.55) to extract vivid album primary, secondary,
/// accent, ambient fluid stops, and translucent Liquid Glass tint colors.
/// </summary>
public sealed class AlbumColorPalette
{
    public Color Primary { get; init; } = Color.FromArgb(255, 68, 98, 214);
    public Color Secondary { get; init; } = Color.FromArgb(255, 118, 56, 178);
    public Color Accent { get; init; } = Color.FromArgb(255, 167, 139, 250);
    public Color AmbientTopLeft { get; init; } = Color.FromArgb(255, 38, 68, 172);
    public Color AmbientCenter { get; init; } = Color.FromArgb(255, 92, 42, 146);
    public Color AmbientBottomRight { get; init; } = Color.FromArgb(255, 28, 32, 74);
    public Color GlassTint { get; init; } = Color.FromArgb(255, 210, 220, 255);
    public bool IsLightCover { get; init; }
    public bool IsUniformEdgeCover { get; init; }
    public Color EdgeBackgroundColor { get; init; } = Color.FromArgb(255, 255, 255, 255);
    public Color DeepestColor { get; init; } = Color.FromArgb(255, 24, 28, 42);
    public Color LightestColor { get; init; } = Color.FromArgb(255, 224, 232, 248);
    public Color AdaptiveTextPrimary => IsLightCover ? DeepestColor : Color.FromArgb(255, 255, 255, 255);
    public Color AdaptiveTextSecondary => IsLightCover
        ? Color.FromArgb(215, DeepestColor.R, DeepestColor.G, DeepestColor.B)
        : Color.FromArgb(205, 255, 255, 255);
}

public static class ColorExtractor
{
    public static AlbumColorPalette DefaultPalette { get; } = new();

    public static AlbumColorPalette ExtractFromRgba(byte[] rgba, int width, int height)
    {
        if (rgba == null || rgba.Length < 16 || width <= 0 || height <= 0)
            return DefaultPalette;

        var bins = PaletteCore.CreateHueBins(36);
        int totalPixels = rgba.Length / 4;
        int stride = Math.Max(1, totalPixels / 4096); // sample up to 4096 pixels just like 96x96 canvas

        long sumAllR = 0, sumAllG = 0, sumAllB = 0;
        double sumAllSat = 0;
        int allMidCount = 0;
        int totalValidPixels = 0;
        int sampledCount = 0;
        int lightPixelCount = 0;
        int nearWhiteCount = 0;
        double sumAllLuma = 0;
        double playerZoneLumaSum = 0;
        int playerZoneCount = 0;
        double rightZoneLumaSum = 0;
        int rightZoneCount = 0;
        var edgeHist = new int[4096];
        var edgePixels = new List<(byte r, byte g, byte b, bool isRight)>(1024);
        double deepestLuma = 10.0;
        byte deepestR = 24, deepestG = 28, deepestB = 42;
        double deepestNonBlackLuma = 10.0;
        byte deepestNonBlackR = 24, deepestNonBlackG = 28, deepestNonBlackB = 42;
        double deepestRichLuma = 10.0;
        byte deepestRichR = 24, deepestRichG = 28, deepestRichB = 42;
        double lightestRichLuma = -1.0;
        byte lightestRichR = 224, lightestRichG = 232, lightestRichB = 248;
        double lightestNonWhiteLuma = -1.0;
        byte lightestNonWhiteR = 224, lightestNonWhiteG = 232, lightestNonWhiteB = 248;

        for (int p = 0; p < totalPixels; p += stride)
        {
            sampledCount++;
            int idx = p * 4;
            byte r = rgba[idx];
            byte g = rgba[idx + 1];
            byte b = rgba[idx + 2];
            double luma = (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0;
            sumAllLuma += luma;
            if (luma >= 0.52) lightPixelCount++;
            if (luma >= 0.68) nearWhiteCount++;

            double nx = (double)(p % width) / width;
            double ny = (double)(p / width) / height;
            if (nx >= 0.04 && nx <= 0.66 && ny >= 0.60 && ny <= 0.96)
            {
                playerZoneLumaSum += luma;
                playerZoneCount++;
            }
            if (nx >= 0.52 && ny >= 0.10 && ny <= 0.90)
            {
                rightZoneLumaSum += luma;
                rightZoneCount++;
            }
            if (nx <= 0.07 || nx >= 0.93 || ny <= 0.07 || ny >= 0.93)
            {
                int qIdx = ((r >> 4) << 8) | ((g >> 4) << 4) | (b >> 4);
                edgeHist[qIdx]++;
                edgePixels.Add((r, g, b, nx >= 0.92));
            }
            if (luma < deepestLuma)
            {
                deepestLuma = luma;
                deepestR = r;
                deepestG = g;
                deepestB = b;
            }
            var (h, s, l) = PaletteCore.RgbToHsl(r, g, b);
            // Deepest non-black chromatic dark (priority 1) and non-black dark (priority 2)
            if (l >= 0.08 && l <= 0.44)
            {
                if (s >= 0.16 && luma < deepestRichLuma)
                {
                    deepestRichLuma = luma;
                    deepestRichR = r;
                    deepestRichG = g;
                    deepestRichB = b;
                }
                if (luma < deepestNonBlackLuma)
                {
                    deepestNonBlackLuma = luma;
                    deepestNonBlackR = r;
                    deepestNonBlackG = g;
                    deepestNonBlackB = b;
                }
            }
            // Lightest non-white chromatic light (priority 1) and non-white light (priority 2)
            if (l >= 0.54 && l <= 0.88)
            {
                if (s >= 0.16 && luma > lightestRichLuma)
                {
                    lightestRichLuma = luma;
                    lightestRichR = r;
                    lightestRichG = g;
                    lightestRichB = b;
                }
                if (luma > lightestNonWhiteLuma)
                {
                    lightestNonWhiteLuma = luma;
                    lightestNonWhiteR = r;
                    lightestNonWhiteG = g;
                    lightestNonWhiteB = b;
                }
            }

            if (l >= 0.06 && l <= 0.94)
            {
                sumAllR += r;
                sumAllG += g;
                sumAllB += b;
                sumAllSat += s;
                allMidCount++;
            }

            if (l < 0.12 || l > 0.92 || s < 0.15) continue;

            int binIdx = ((int)Math.Floor(h / 10.0)) % 36;
            if (binIdx < 0) binIdx += 36;
            bins[binIdx].Count++;
            bins[binIdx].TotalR += r;
            bins[binIdx].TotalG += g;
            bins[binIdx].TotalB += b;
            bins[binIdx].TotalSat += s;
            bins[binIdx].TotalLight += l;
            bins[binIdx].LastHue = h;
            totalValidPixels++;
        }

        byte avgR = allMidCount > 0 ? (byte)(sumAllR / allMidCount) : (byte)110;
        byte avgG = allMidCount > 0 ? (byte)(sumAllG / allMidCount) : (byte)116;
        byte avgB = allMidCount > 0 ? (byte)(sumAllB / allMidCount) : (byte)126;
        double overallAvgSat = allMidCount > 0 ? sumAllSat / allMidCount : 0.0;

        int bestIdx = -1;
        int secondIdx = -1;
        double bestScore = -1.0;
        double secondScore = -1.0;

        for (int i = 0; i < 36; i++)
        {
            ref var bin = ref bins[i];
            if (bin.Count < 8) continue;
            double avgSat = bin.TotalSat / bin.Count;
            double avgLight = bin.TotalLight / bin.Count;
            double chromaScore = Math.Pow(avgSat, 1.35);
            double lightScore = 1.0 - Math.Pow(Math.Abs(avgLight - 0.50), 1.5);
            double popScore = Math.Pow(bin.Count, 0.55);
            double score = chromaScore * lightScore * popScore;

            if (score > bestScore)
            {
                secondScore = bestScore;
                secondIdx = bestIdx;
                bestScore = score;
                bestIdx = i;
            }
            else if (score > secondScore && Math.Abs(i - bestIdx) >= 3)
            {
                secondScore = score;
                secondIdx = i;
            }
        }

        bool isMonochromeOrMuted = (totalValidPixels < sampledCount * 0.10) || (overallAvgSat < 0.11) || bestIdx < 0 || bins[bestIdx].Count < 12;

        byte vibrantR = avgR, vibrantG = avgG, vibrantB = avgB;
        if (!isMonochromeOrMuted)
        {
            ref var b = ref bins[bestIdx];
            byte binR = (byte)(b.TotalR / b.Count);
            byte binG = (byte)(b.TotalG / b.Count);
            byte binB = (byte)(b.TotalB / b.Count);
            vibrantR = (byte)Math.Round(binR * 0.88 + avgR * 0.12);
            vibrantG = (byte)Math.Round(binG * 0.88 + avgG * 0.12);
            vibrantB = (byte)Math.Round(binB * 0.88 + avgB * 0.12);
        }

        var (primaryH, targetSat, primaryL) = PaletteCore.RgbToHsl(vibrantR, vibrantG, vibrantB);
        double primaryS = isMonochromeOrMuted ? Math.Min(0.10, targetSat * 0.65) : Math.Clamp(targetSat * 1.10, 0.28, 0.88);
        double deepS = isMonochromeOrMuted ? Math.Min(0.08, targetSat * 0.50) : Math.Clamp(targetSat * 0.95, 0.24, 0.78);
        double compH = isMonochromeOrMuted ? primaryH : (primaryH + 6.0) % 360.0;
        double compS = isMonochromeOrMuted ? Math.Min(0.08, targetSat * 0.50) : Math.Clamp(targetSat * 0.85, 0.22, 0.72);

        double secH = (!isMonochromeOrMuted && secondIdx >= 0) ? bins[secondIdx].LastHue : compH;
        double secS = isMonochromeOrMuted ? deepS : Math.Clamp(primaryS * 0.92, 0.22, 0.80);

        double lightRatio = sampledCount > 0 ? (double)lightPixelCount / sampledCount : 0.0;
        double nearWhiteRatio = sampledCount > 0 ? (double)nearWhiteCount / sampledCount : 0.0;
        double avgLuma = sampledCount > 0 ? sumAllLuma / sampledCount : 0.0;
        double playerZoneAvgLuma = playerZoneCount > 0 ? playerZoneLumaSum / playerZoneCount : 0.0;
        double rightZoneAvgLuma = rightZoneCount > 0 ? rightZoneLumaSum / rightZoneCount : 0.0;
        bool isLightCover = lightRatio >= 0.36
                         || nearWhiteRatio >= 0.18
                         || avgLuma >= 0.50
                         || playerZoneAvgLuma >= 0.54
                         || rightZoneAvgLuma >= 0.54;

        bool isUniformEdgeCover = false;
        Color edgeBgColor = Color.FromArgb(255, 255, 255, 255);
        if (edgePixels.Count >= 24)
        {
            int bestBucket = 0;
            int bestBucketCount = 0;
            for (int bIdx = 0; bIdx < 4096; bIdx++)
            {
                if (edgeHist[bIdx] > bestBucketCount)
                {
                    bestBucketCount = edgeHist[bIdx];
                    bestBucket = bIdx;
                }
            }
            int modeR = ((bestBucket >> 8) << 4) + 8;
            int modeG = (((bestBucket >> 4) & 0xF) << 4) + 8;
            int modeB = ((bestBucket & 0xF) << 4) + 8;

            int edgeMatch = 0;
            int rightTotal = 0;
            int rightMatch = 0;
            long matchSumR = 0, matchSumG = 0, matchSumB = 0;
            const int edgeDistSqThresh = 34 * 34;

            foreach (var ep in edgePixels)
            {
                int dr = ep.r - modeR;
                int dg = ep.g - modeG;
                int db = ep.b - modeB;
                bool matches = (dr * dr + dg * dg + db * db) <= edgeDistSqThresh;
                if (matches)
                {
                    edgeMatch++;
                    matchSumR += ep.r;
                    matchSumG += ep.g;
                    matchSumB += ep.b;
                }
                if (ep.isRight)
                {
                    rightTotal++;
                    if (matches) rightMatch++;
                }
            }

            double edgeMatchRatio = (double)edgeMatch / edgePixels.Count;
            double rightEdgeMatchRatio = rightTotal > 0 ? (double)rightMatch / rightTotal : 0.0;

            if (edgeMatchRatio >= 0.82 && rightEdgeMatchRatio >= 0.86 && edgeMatch > 0)
            {
                // Compute tight-tolerance average from pixels closest to mode (avoids anti-aliased gray edge contamination)
                long tightR = 0, tightG = 0, tightB = 0;
                int tightCount = 0;
                const int tightDistSq = 12 * 12;
                foreach (var ep in edgePixels)
                {
                    int dr = ep.r - modeR;
                    int dg = ep.g - modeG;
                    int db = ep.b - modeB;
                    if (dr * dr + dg * dg + db * db <= tightDistSq)
                    {
                        tightR += ep.r;
                        tightG += ep.g;
                        tightB += ep.b;
                        tightCount++;
                    }
                }
                byte bgR = tightCount > 0 ? (byte)Math.Round((double)tightR / tightCount) : (byte)Math.Round((double)matchSumR / edgeMatch);
                byte bgG = tightCount > 0 ? (byte)Math.Round((double)tightG / tightCount) : (byte)Math.Round((double)matchSumG / edgeMatch);
                byte bgB = tightCount > 0 ? (byte)Math.Round((double)tightB / tightCount) : (byte)Math.Round((double)matchSumB / edgeMatch);

                int globalMatch = 0;
                const int globalDistSqThresh = 38 * 38;
                for (int p = 0; p < totalPixels; p += stride)
                {
                    int idx = p * 4;
                    int dr = rgba[idx] - bgR;
                    int dg = rgba[idx + 1] - bgG;
                    int db = rgba[idx + 2] - bgB;
                    if (dr * dr + dg * dg + db * db <= globalDistSqThresh) globalMatch++;
                }
                double bgDominanceRatio = sampledCount > 0 ? (double)globalMatch / sampledCount : 0.0;

                if ((edgeMatchRatio >= 0.82 && rightEdgeMatchRatio >= 0.86 && bgDominanceRatio >= 0.45)
                    || (edgeMatchRatio >= 0.92 && rightEdgeMatchRatio >= 0.94 && bgDominanceRatio >= 0.34))
                {
                    isUniformEdgeCover = true;
                    edgeBgColor = Color.FromArgb(255, bgR, bgG, bgB);
                    double edgeLuma = (0.2126 * bgR + 0.7152 * bgG + 0.0722 * bgB) / 255.0;
                    if (edgeLuma >= 0.65) isLightCover = true;
                }
            }
        }

        // Deepest color for light lyrics background:
        // Prefer non-black chromatic dark > non-black dark > pure black fallback
        Color deepestColor;
        if (deepestRichLuma <= 0.45)
        {
            var (dh, ds, dl) = PaletteCore.RgbToHsl(deepestRichR, deepestRichG, deepestRichB);
            deepestColor = PaletteCore.HslToRgb(dh, Math.Clamp(ds, 0.22, 0.82), Math.Clamp(dl, 0.14, 0.26));
        }
        else if (deepestNonBlackLuma <= 0.45)
        {
            var (dh, ds, dl) = PaletteCore.RgbToHsl(deepestNonBlackR, deepestNonBlackG, deepestNonBlackB);
            deepestColor = PaletteCore.HslToRgb(dh, Math.Clamp(ds, 0.04, 0.25), Math.Clamp(dl, 0.14, 0.24));
        }
        else if (!isMonochromeOrMuted)
        {
            deepestColor = PaletteCore.HslToRgb(primaryH, Math.Clamp(primaryS, 0.24, 0.72), 0.20);
        }
        else
        {
            var (dh, ds, dl) = PaletteCore.RgbToHsl(deepestR, deepestG, deepestB);
            deepestColor = PaletteCore.HslToRgb(dh, Math.Clamp(ds, 0.0, 0.18), Math.Clamp(dl, 0.06, 0.16));
        }

        // Lightest color for dark lyrics background:
        // Prefer non-white chromatic light > non-white light > primary pastel > soft off-white fallback
        Color lightestColor;
        if (lightestRichLuma >= 0.48)
        {
            var (lh, ls, ll) = PaletteCore.RgbToHsl(lightestRichR, lightestRichG, lightestRichB);
            lightestColor = PaletteCore.HslToRgb(lh, Math.Clamp(ls, 0.24, 0.82), Math.Clamp(ll, 0.70, 0.85));
        }
        else if (!isMonochromeOrMuted)
        {
            lightestColor = PaletteCore.HslToRgb(primaryH, Math.Clamp(primaryS, 0.26, 0.72), 0.78);
        }
        else if (lightestNonWhiteLuma >= 0.48)
        {
            var (lh, ls, ll) = PaletteCore.RgbToHsl(lightestNonWhiteR, lightestNonWhiteG, lightestNonWhiteB);
            lightestColor = PaletteCore.HslToRgb(lh, Math.Clamp(ls, 0.04, 0.22), Math.Clamp(ll, 0.74, 0.86));
        }
        else
        {
            lightestColor = Color.FromArgb(255, 236, 240, 246);
        }

        return new AlbumColorPalette
        {
            Primary = PaletteCore.HslToRgb(primaryH, primaryS, Math.Clamp(primaryL, 0.36, 0.58)),
            Secondary = PaletteCore.HslToRgb(secH, secS, 0.22),
            Accent = PaletteCore.HslToRgb(compH, compS, isMonochromeOrMuted ? 0.52 : 0.66),
            // 1:1 v3 vibrant -> comp -> deep gradient stops (no arbitrary +38 hue shift!)
            AmbientTopLeft = PaletteCore.HslToRgb(primaryH, primaryS, isMonochromeOrMuted ? 0.34 : 0.44, 194),
            AmbientCenter = PaletteCore.HslToRgb(compH, compS, isMonochromeOrMuted ? 0.26 : 0.36, 194),
            AmbientBottomRight = PaletteCore.HslToRgb(primaryH, deepS, 0.20, 194),
            GlassTint = PaletteCore.HslToRgb(
                primaryH,
                isMonochromeOrMuted ? 0.06 : Math.Clamp(targetSat * 0.46, 0.16, 0.38),
                isMonochromeOrMuted ? 0.84 : 0.80,
                255),
            IsLightCover = isLightCover,
            IsUniformEdgeCover = isUniformEdgeCover,
            EdgeBackgroundColor = edgeBgColor,
            DeepestColor = deepestColor,
            LightestColor = lightestColor,
        };
    }
}
