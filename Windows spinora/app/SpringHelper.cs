using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using System.Numerics;

namespace SpinoraNative;

/// <summary>
/// WinUI 3 native Compositor-thread NaturalMotionAnimation spring presets.
/// </summary>
internal static class SpringHelper
{
    public static void AnimateOffsetX(UIElement element, float targetX, float dampingRatio = 0.72f, double periodMs = 55)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var spring = visual.Compositor.CreateSpringVector3Animation();
        spring.Target = "Offset";
        spring.FinalValue = new Vector3(targetX, visual.Offset.Y, visual.Offset.Z);
        spring.DampingRatio = dampingRatio;
        spring.Period = TimeSpan.FromMilliseconds(periodMs);
        visual.StartAnimation("Offset", spring);
    }

    public static void AnimateScale(UIElement element, float targetScale, float dampingRatio = 0.65f, double periodMs = 58, Vector3? centerPoint = null)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        if (centerPoint.HasValue)
        {
            visual.CenterPoint = centerPoint.Value;
        }
        else if (element is FrameworkElement fe)
        {
            visual.CenterPoint = new Vector3((float)(fe.ActualWidth * 0.5), (float)(fe.ActualHeight * 0.5), 0f);
        }
        var spring = visual.Compositor.CreateSpringVector3Animation();
        spring.Target = "Scale";
        spring.FinalValue = new Vector3(targetScale, targetScale, 1.0f);
        spring.DampingRatio = dampingRatio;
        spring.Period = TimeSpan.FromMilliseconds(periodMs);
        visual.StartAnimation("Scale", spring);
    }

    public static void AnimateOpacity(UIElement element, float targetOpacity, int durationMs = 260)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var anim = visual.Compositor.CreateScalarKeyFrameAnimation();
        anim.InsertKeyFrame(1.0f, targetOpacity);
        anim.Duration = TimeSpan.FromMilliseconds(durationMs);
        visual.StartAnimation("Opacity", anim);
    }
}
