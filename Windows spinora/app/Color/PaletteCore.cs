using Windows.UI;

namespace SpinoraNative;

/// <summary>
/// 1:1 port of v3 src/color/paletteCore.js:
/// Universal color math (RGB <-> HSL), 36-bin perceptual hue histogram structures,
/// and luminance/contrast helpers shared across ambient backdrop, Liquid Glass tinting,
/// 3D carrier materials, and Dynamic Island.
/// </summary>
public static class PaletteCore
{
    public struct HueBin
    {
        public int Count;
        public double TotalR;
        public double TotalG;
        public double TotalB;
        public double TotalSat;
        public double TotalLight;
        public double LastHue;
    }

    public static (double H, double S, double L) RgbToHsl(byte rByte, byte gByte, byte bByte)
    {
        double r = rByte / 255.0;
        double g = gByte / 255.0;
        double b = bByte / 255.0;

        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double h = 0.0;
        double s = 0.0;
        double l = (max + min) * 0.5;

        if (Math.Abs(max - min) > 1e-6)
        {
            double d = max - min;
            s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
            if (Math.Abs(max - r) < 1e-6)
                h = (g - b) / d + (g < b ? 6.0 : 0.0);
            else if (Math.Abs(max - g) < 1e-6)
                h = (b - r) / d + 2.0;
            else
                h = (r - g) / d + 4.0;
            h /= 6.0;
        }
        return (h * 360.0, s, l);
    }

    public static Color HslToRgb(double hDeg, double s, double l, byte alpha = 255)
    {
        double h = ((hDeg % 360.0) + 360.0) % 360.0 / 360.0;
        s = Math.Clamp(s, 0.0, 1.0);
        l = Math.Clamp(l, 0.0, 1.0);

        double r, g, b;
        if (s <= 1e-6)
        {
            r = g = b = l;
        }
        else
        {
            double q = l < 0.5 ? l * (1.0 + s) : l + s - l * s;
            double p = 2.0 * l - q;
            r = HueToRgb(p, q, h + 1.0 / 3.0);
            g = HueToRgb(p, q, h);
            b = HueToRgb(p, q, h - 1.0 / 3.0);
        }

        return Color.FromArgb(
            alpha,
            (byte)Math.Clamp(Math.Round(r * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round(g * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round(b * 255.0), 0, 255));
    }

    private static double HueToRgb(double p, double q, double t)
    {
        if (t < 0.0) t += 1.0;
        if (t > 1.0) t -= 1.0;
        if (t < 1.0 / 6.0) return p + (q - p) * 6.0 * t;
        if (t < 0.5) return q;
        if (t < 2.0 / 3.0) return p + (q - p) * (2.0 / 3.0 - t) * 6.0;
        return p;
    }

    public static HueBin[] CreateHueBins(int binCount = 36) => new HueBin[binCount];
}
