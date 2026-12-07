using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI;

namespace SpinoraNative;

/// <summary>
/// Exact analytical G3 continuous-curvature corner contour from atrium-desktop:
/// F(x, y) = f(x / L) + f(y / L) - 1 = 0, where f(t) = t^4 / (a + (1 - a)t^2).
/// Guarantees y'(0) = y''(0) = y'''(0) = 0 (strict G3 continuity) at straight-edge joins,
/// including capsules/pills, while preserving the exact 45-degree circular inset.
/// </summary>
public readonly record struct AtriumCornerProfile(float Reach, float A)
{
    public static AtriumCornerProfile For(float width, float height, float radius)
    {
        float half = Math.Max(0f, Math.Min(width, height) * 0.5f);
        radius = Math.Clamp(radius, 0f, half);
        float reach = Math.Min(radius * 1.6f, half);
        if (reach <= 0f) return new(0f, 0.02f);
        if (width == height && Math.Abs(radius - half) < 1e-4f) return new(reach, 0f);
        float v = 1f - 0.2928932188134525f * radius / reach;
        float v2 = v * v;
        return new(reach, Math.Max(0.02f, (2f * v2 * v2 - v2) / Math.Max(1f - v2, 1e-6f)));
    }

    /// <summary>
    /// Atrium concentric nested corner rule: r_inner = max(r_outer - margin, 6).
    /// </summary>
    public static double ConcentricInnerRadius(double outerRadius, double margin) =>
        Math.Max(outerRadius - margin, 6.0);

    public float Edge(float qx, float qy)
    {
        if (Reach <= 0f || Math.Min(qx, qy) <= 0f) return Math.Max(qx, qy) - Reach;
        float x = qx / Reach, y = qy / Reach, xx = x * x, yy = y * y;
        float dx = A + (1f - A) * xx, dy = A + (1f - A) * yy;
        float fx = 2f * x * xx * (2f * A + (1f - A) * xx) / (dx * dx);
        float fy = 2f * y * yy * (2f * A + (1f - A) * yy) / (dy * dy);
        return (xx * xx / dx + yy * yy / dy - 1f) * Reach / Math.Max(MathF.Sqrt(fx * fx + fy * fy), 1e-12f);
    }

    public float Coverage(float x, float y, float width, float height) => Math.Clamp(
        0.5f - Edge(
            MathF.Abs(x - width * 0.5f) - width * 0.5f + Reach,
            MathF.Abs(y - height * 0.5f) - height * 0.5f + Reach),
        0f,
        1f);

    public Vector2 Point(double theta)
    {
        if (theta <= 0.0) return new(0f, -1f);
        if (theta >= Math.PI * 0.5) return new(1f, 0f);
        double x = Math.Sin(theta), y = -Math.Cos(theta), n = 1.0;
        for (int i = 0; i < 8; ++i)
        {
            double vx = x / n, vy = y / n, xx = vx * vx, yy = vy * vy;
            double dx = A + (1.0 - A) * xx, dy = A + (1.0 - A) * yy;
            double fx = 2.0 * vx * xx * (2.0 * A + (1.0 - A) * xx) / (dx * dx);
            double fy = 2.0 * vy * yy * (2.0 * A + (1.0 - A) * yy) / (dy * dy);
            n *= 1.0 + (xx * xx / dx + yy * yy / dy - 1.0) / Math.Max(vx * fx + vy * fy, 1e-12);
        }
        return new((float)(x / n), (float)(y / n));
    }

    /// <summary>
    /// Creates a subpixel-tessellated WinUI CompositionGeometricClip matching the exact F(x,y)=0 G3 contour.
    /// Useful for clipping Image/Border children (such as album artwork thumbnails) to true G3 squircles.
    /// </summary>
    public static CompositionGeometricClip CreateGeometricClip(Compositor compositor, float width, float height, float radius)
    {
        var p = For(width, height, radius);
        using var builder = new CanvasPathBuilder(null);
        int steps = Math.Max(16, (int)Math.Ceiling(Math.PI * Math.Sqrt(Math.Max(p.Reach, 1f) / 0.01) * 0.5));
        for (int corner = 0; corner < 4; ++corner)
        {
            for (int i = 0; i <= steps; ++i)
            {
                var q = p.Point(i * Math.PI / (2 * steps));
                Vector2 point = corner switch
                {
                    0 => new(width - p.Reach + p.Reach * q.X, p.Reach + p.Reach * q.Y),
                    1 => new(width - p.Reach - p.Reach * q.Y, height - p.Reach + p.Reach * q.X),
                    2 => new(p.Reach - p.Reach * q.X, height - p.Reach - p.Reach * q.Y),
                    _ => new(p.Reach + p.Reach * q.Y, p.Reach - p.Reach * q.X),
                };
                if (corner == 0 && i == 0) builder.BeginFigure(point);
                else builder.AddLine(point);
            }
        }
        builder.EndFigure(CanvasFigureLoop.Closed);
        using var geometry = CanvasGeometry.CreatePath(builder);
        var path = compositor.CreatePathGeometry(new CompositionPath(geometry));
        return compositor.CreateGeometricClip(path);
    }
}

/// <summary>
/// Attached helper applying Atrium's analytical G3 continuous-curvature contour
/// to inner XAML Borders/Images (such as album thumbnails and active indicator pills).
/// </summary>
public sealed class AtriumContinuousCorners : DependencyObject
{
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.RegisterAttached(
        "Radius",
        typeof(double),
        typeof(AtriumContinuousCorners),
        new PropertyMetadata(0.0, OnRadiusChanged));

    public static double GetRadius(DependencyObject obj) => (double)obj.GetValue(RadiusProperty);
    public static void SetRadius(DependencyObject obj, double value) => obj.SetValue(RadiusProperty, value);

    private static readonly ConditionalWeakTable<FrameworkElement, ClipHolder> Holders = new();

    private sealed class ClipHolder
    {
        public (double W, double H, double R) Last;
        public CompositionGeometricClip? Clip;
    }

    private static void OnRadiusChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        double r = (double)e.NewValue;
        if (r <= 0.0)
        {
            ElementCompositionPreview.GetElementVisual(fe).Clip = null;
            return;
        }
        if (!Holders.TryGetValue(fe, out _))
        {
            Holders.Add(fe, new ClipHolder());
            fe.SizeChanged += (_, _) => Apply(fe);
            fe.Loaded += (_, _) => Apply(fe);
        }
        Apply(fe);
    }

    private static void Apply(FrameworkElement fe)
    {
        double w = fe.ActualWidth, h = fe.ActualHeight, r = GetRadius(fe);
        if (w <= 1.0 || h <= 1.0 || r <= 0.0) return;
        if (!Holders.TryGetValue(fe, out var holder)) return;
        var key = (w, h, r);
        var visual = ElementCompositionPreview.GetElementVisual(fe);
        if (holder.Clip != null && holder.Last == key)
        {
            visual.Clip = holder.Clip;
            return;
        }
        holder.Last = key;
        holder.Clip = AtriumCornerProfile.CreateGeometricClip(visual.Compositor, (float)w, (float)h, (float)r);
        visual.Clip = holder.Clip;
    }
}
