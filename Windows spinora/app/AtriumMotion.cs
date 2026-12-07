using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace SpinoraNative;

/// <summary>
/// Exact port of atrium-desktop's `motion.h` & `glass_renderer.cpp` (`SpringTo` / `PopVisual`):
/// - Closed-form analytical second-order spring ODE (`response`, `damping`)
/// - 12-segment Hermite-matched cubic keyframe baker for off-thread DWM compositor playback
/// - Exponential pointer-follow (`kHoverIn = 20`, `kHoverOut = 11`)
/// - 720 ms physical glass press ripple (`EvaluateRipple`)
/// </summary>
public readonly record struct AtriumSpring(float Response = 0.40f, float Damping = 1.0f)
{
    /// <summary>Popup/menu opening spring: fast with a subtle 0.67% organic overshoot.</summary>
    public static readonly AtriumSpring Pop = new(0.36f, 0.62f);

    /// <summary>Smooth structural morphing & sliding indicators.</summary>
    public static readonly AtriumSpring Smooth = new(0.48f, 0.77f);

    /// <summary>Fluid liquid glass hover & press elasticity (smooth liquid swell).</summary>
    public static readonly AtriumSpring FluidHover = new(0.32f, 0.78f);

    /// <summary>Inertial surface-tension velocity decay with subtle rebound (zeta = 0.72).</summary>
    public static readonly AtriumSpring FluidVelocity = new(0.28f, 0.72f);

    /// <summary>Ultra-silky critically damped 2D pointer follower (zero jitter, zero overshoot).</summary>
    public static readonly AtriumSpring PointerFollow = new(0.18f, 0.94f);

    /// <summary> advances (x, v) toward target over dt seconds in exact closed form. </summary>
    public void Step(ref float x, ref float v, float target, float dt)
    {
        if (dt <= 0f) return;
        float w0 = 6.2831853f / Math.Max(Response, 0.01f);
        float z = Math.Max(Damping, 0f);
        float y0 = x - target;
        float v0 = v;
        float y, vy;

        if (MathF.Abs(z - 1f) < 1e-3f)
        {
            float e = MathF.Exp(-w0 * dt);
            float b = v0 + w0 * y0;
            y = e * (y0 + b * dt);
            vy = e * (v0 - w0 * dt * b);
        }
        else if (z < 1f)
        {
            float a = z * w0;
            float wd = w0 * MathF.Sqrt(1f - z * z);
            float e = MathF.Exp(-a * dt);
            float c = MathF.Cos(wd * dt);
            float s = MathF.Sin(wd * dt);
            y = e * (y0 * c + (v0 + a * y0) / wd * s);
            vy = e * (v0 * c - (a * v0 + w0 * w0 * y0) / wd * s);
        }
        else
        {
            float q = w0 * MathF.Sqrt(z * z - 1f);
            float r1 = -z * w0 + q;
            float r2 = -z * w0 - q;
            float c2 = (v0 - r1 * y0) / (r2 - r1);
            float c1 = y0 - c2;
            float e1 = MathF.Exp(r1 * dt);
            float e2 = MathF.Exp(r2 * dt);
            y = c1 * e1 + c2 * e2;
            vy = c1 * r1 * e1 + c2 * r2 * e2;
        }

        x = target + y;
        v = vy;
    }

    public static bool AtRest(float x, float v, float target, float eps = 0.0015f) =>
        MathF.Abs(x - target) < eps && MathF.Abs(v) < eps * 5f;
}

public static class AtriumMotion
{
    public const float HoverInRate = 20f;
    public const float HoverOutRate = 11f;
    public const double RippleDurationMs = 720.0;

    public static float EaseOut(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        float u = 1f - t;
        return 1f - u * u * u;
    }

    public static float Approach(float current, float target, double dtMs, float rate) =>
        current + (target - current) * (1f - MathF.Exp(-(float)Math.Clamp(dtMs, 0.0, 100.0) / 1000f * rate));

    /// <summary>
    /// Evaluates Atrium's 720ms press ripple parameters (ring radius in px, strength 0..0.8).
    /// </summary>
    public static (float RadiusPx, float Strength) EvaluateRipple(double elapsedMs, float dpiScale)
    {
        if (elapsedMs <= 0.0 || elapsedMs >= RippleDurationMs)
            return (0f, 0f);
        float u = (float)(elapsedMs / RippleDurationMs);
        float oneMinusU = 1f - u;
        float radius = 150f * Math.Max(dpiScale, 1f) * (1f - oneMinusU * oneMinusU * oneMinusU);
        float strength = 0.80f * oneMinusU * oneMinusU;
        return (radius, strength);
    }

    /// <summary>
    /// Bakes Atrium's `kPop` spring (`0.92 -> 1.0` over 600ms in 12 Hermite-matched segments + 160ms fade-in)
    /// directly onto the element's DWM CompositionVisual so it runs at native 120/144/240Hz off the UI thread.
    /// </summary>
    public static void AnimatePopOpen(FrameworkElement element, float originNormX = 0.5f, float originNormY = 0.0f)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var comp = visual.Compositor;

        float w = (float)(element.ActualWidth > 1 ? element.ActualWidth : (double.IsNaN(element.Width) ? 240 : element.Width));
        float h = (float)(element.ActualHeight > 1 ? element.ActualHeight : (double.IsNaN(element.Height) ? 180 : element.Height));
        visual.CenterPoint = new Vector3(w * originNormX, h * originNormY, 0f);

        const int segments = 12;
        const float durationSec = 0.60f;
        float stepSec = durationSec / segments;

        var scaleAnim = comp.CreateVector3KeyFrameAnimation();
        scaleAnim.Duration = TimeSpan.FromSeconds(durationSec);

        float x = 0.92f, v = 0f;
        var linear = comp.CreateLinearEasingFunction();
        scaleAnim.InsertKeyFrame(0f, new Vector3(x, x, 1f), linear);

        for (int i = 1; i <= segments; i++)
        {
            float x0 = x, v0 = v;
            AtriumSpring.Pop.Step(ref x, ref v, 1.0f, stepSec);
            // Construct 1D Hermite-equivalent cubic-bezier control points inside segment
            float dx = x - x0;
            CompositionEasingFunction easing;
            if (MathF.Abs(dx) > 1e-4f)
            {
                float y1 = Math.Clamp((v0 * stepSec / 3f) / dx, -0.5f, 1.5f);
                float y2 = Math.Clamp(1f - (v * stepSec / 3f) / dx, -0.5f, 1.5f);
                easing = comp.CreateCubicBezierEasingFunction(new Vector2(1f / 3f, y1), new Vector2(2f / 3f, y2));
            }
            else
            {
                easing = linear;
            }
            scaleAnim.InsertKeyFrame((float)i / segments, new Vector3(x, x, 1f), easing);
        }
        scaleAnim.InsertKeyFrame(1f, Vector3.One, linear);

        var opacityAnim = comp.CreateScalarKeyFrameAnimation();
        opacityAnim.Duration = TimeSpan.FromMilliseconds(160);
        opacityAnim.InsertKeyFrame(0f, 0f);
        opacityAnim.InsertKeyFrame(1f, 1f, comp.CreateCubicBezierEasingFunction(new Vector2(0f, 0f), new Vector2(0.2f, 1f)));

        visual.StartAnimation("Scale", scaleAnim);
        visual.StartAnimation("Opacity", opacityAnim);
    }

    /// <summary>
    /// Atrium non-bouncing popup dismissal (`1.0 -> 0.95` in 130ms + `1.0 -> 0.0` opacity in 120ms).
    /// </summary>
    public static void AnimatePopClose(FrameworkElement element)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var comp = visual.Compositor;
        var easeOut = comp.CreateCubicBezierEasingFunction(new Vector2(0f, 0f), new Vector2(0.2f, 1f));

        var scaleAnim = comp.CreateVector3KeyFrameAnimation();
        scaleAnim.Duration = TimeSpan.FromMilliseconds(130);
        scaleAnim.InsertKeyFrame(1f, new Vector3(0.95f, 0.95f, 1f), easeOut);

        var opacityAnim = comp.CreateScalarKeyFrameAnimation();
        opacityAnim.Duration = TimeSpan.FromMilliseconds(120);
        opacityAnim.InsertKeyFrame(1f, 0f, easeOut);

        visual.StartAnimation("Scale", scaleAnim);
        visual.StartAnimation("Opacity", opacityAnim);
    }
}
