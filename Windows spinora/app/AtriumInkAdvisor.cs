using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace SpinoraNative;

/// <summary>
/// Implements atrium-desktop's Typography & Adaptive Legibility system (`DESIGN.md §1.2, §1.3, §5.2`):
/// 1. Honors `AtriumGlassSettings.Current.TextColor` (`"auto"` / `"light"` / `"dark"`).
///    On `"auto"`, queries the GPU `20 DIP` spatial `InkGrid` (`0.50` -> Dark `#111317` @ 92%,
///    `0.42` -> Light `#FFFFFF` @ 96%) per UI element bounding rect (`DarkAt(rect)`).
/// 2. Smooth 450ms cubic `EaseOut` crossfade (`InkFade`) between Light Ink and Dark Ink.
/// 3. Tight, zero-offset glyph-masked Inverse Soft Halo (`BlurRadius = 4.0`, `Offset = 0,0,0`)
///    aligned via `TransformToVisual(_haloCanvas)` so there is NEVER any double-padding ghost text!
/// 4. Small-font automatic +1 weight promotion (`<= 12.5 DIP`: Regular -> Medium, Medium -> SemiBold).
/// </summary>
internal sealed class AtriumInkAdvisor
{
    private sealed class TrackedElement
    {
        public required DependencyObject Element;
        public float Blend;          // 0.0 = Light Ink, 1.0 = Dark Ink
        public float StartBlend;
        public float TargetBlend;
        public double TransitionStartMs = -1e9;
        public bool Initialized;
        public bool IsSecondary;
        public SolidColorBrush? Brush;
        public SpriteVisual? HaloVisual;
        public DropShadow? HaloShadow;
        public bool WeightPromoted;
    }

    private static readonly Color LightPrimary = Color.FromArgb(245, 255, 255, 255);   // #FFFFFF @ 96%
    private static readonly Color LightSecondary = Color.FromArgb(194, 244, 247, 255); // #F4F7FF @ 76%
    private static readonly Color DarkPrimary = Color.FromArgb(235, 17, 19, 23);       // #111317 @ 92%
    private static readonly Color DarkSecondary = Color.FromArgb(176, 26, 30, 38);     // #1A1E26 @ 69%

    private const double InkFadeDurationMs = 450.0;

    private readonly LiquidGlassControl _owner;
    private readonly Canvas _haloCanvas;
    private ContainerVisual? _haloRoot;
    private readonly List<TrackedElement> _tracked = new();
    private bool _treeDirty = true;
    private double _lastScanMs = -1e9;

    public AtriumInkAdvisor(LiquidGlassControl owner, Canvas haloCanvas)
    {
        _owner = owner;
        _haloCanvas = haloCanvas;
    }

    public void InvalidateTree() => _treeDirty = true;

    public void DisposeHalos()
    {
        _haloRoot?.Children.RemoveAll();
        _tracked.Clear();
    }

    public void Step(uint surfaceId, float insetPx, float dpiScale, double nowMs)
    {
        if (surfaceId == 0 || !_owner.EnableAdaptiveInk || _owner.ActualWidth <= 2 || _owner.ActualHeight <= 2)
            return;

        EnsureHaloRoot();

        if (_treeDirty || (nowMs - _lastScanMs > 1000.0))
        {
            RebuildTrackedElements();
            _treeDirty = false;
            _lastScanMs = nowMs;
        }

        if (_tracked.Count == 0) return;

        string inkMode = _owner.Preset switch
        {
            AtriumGlassPreset.DesktopIsland => AtriumGlassSettings.IslandCurrent.TextColor,
            AtriumGlassPreset.PlayerCard => AtriumGlassSettings.PlayerCardCurrent.TextColor,
            _ => AtriumGlassSettings.Current.TextColor,
        };

        foreach (var item in _tracked)
        {
            if (item.Element is not FrameworkElement fe || fe.Visibility != Visibility.Visible || fe.ActualWidth <= 0 || fe.ActualHeight <= 0)
            {
                if (item.HaloVisual != null) item.HaloVisual.Opacity = 0f;
                continue;
            }

            Rect boundsOwnerDip;
            Point haloOriginDip;
            try
            {
                var ptOwner = fe.TransformToVisual(_owner).TransformPoint(new Point(0, 0));
                boundsOwnerDip = new Rect(ptOwner.X, ptOwner.Y, fe.ActualWidth, fe.ActualHeight);
                haloOriginDip = fe.TransformToVisual(_haloCanvas).TransformPoint(new Point(0, 0));
            }
            catch
            {
                continue;
            }

            if (item.HaloVisual != null)
            {
                bool clippedByScroll = IsClippedByScrollViewer(fe, _owner);
                item.HaloVisual.Offset = new Vector3((float)haloOriginDip.X, (float)haloOriginDip.Y, 0f);
                item.HaloVisual.Size = new Vector2((float)boundsOwnerDip.Width, (float)boundsOwnerDip.Height);
                item.HaloVisual.Opacity = (!clippedByScroll && fe.Opacity > 0.05) ? 1f : 0f;
            }

            float desired;
            if (inkMode == "light")
            {
                desired = 0f;
            }
            else if (inkMode == "dark")
            {
                desired = 1f;
            }
            else
            {
                float x0 = (float)(boundsOwnerDip.Left * dpiScale) + insetPx;
                float y0 = (float)(boundsOwnerDip.Top * dpiScale) + insetPx;
                float x1 = (float)(boundsOwnerDip.Right * dpiScale) + insetPx;
                float y1 = (float)(boundsOwnerDip.Bottom * dpiScale) + insetPx;

                float glassLuma = 0.25f;
                int darkFlag;
                unsafe
                {
                    darkFlag = NativeCore.spinora_glass_query_ink(surfaceId, x0, y0, x1, y1, &glassLuma);
                }
                desired = darkFlag != 0 ? 1f : 0f;
            }

            if (!item.Initialized)
            {
                item.Initialized = true;
                item.Blend = item.StartBlend = item.TargetBlend = desired;
                ApplyElementInk(item, item.Blend);
                continue;
            }

            if (MathF.Abs(desired - item.TargetBlend) > 0.01f)
            {
                item.StartBlend = item.Blend;
                item.TargetBlend = desired;
                item.TransitionStartMs = nowMs;
            }

            if (MathF.Abs(item.Blend - item.TargetBlend) > 0.002f)
            {
                float t = (float)Math.Clamp((nowMs - item.TransitionStartMs) / InkFadeDurationMs, 0.0, 1.0);
                float eased = AtriumMotion.EaseOut(t);
                item.Blend = item.StartBlend + (item.TargetBlend - item.StartBlend) * eased;
                if (t >= 1f) item.Blend = item.TargetBlend;
                ApplyElementInk(item, item.Blend);
            }
            else if (item.Brush != null && !HasActiveInkBrush(item))
            {
                ApplyElementInk(item, item.Blend);
            }
        }
    }

    private void EnsureHaloRoot()
    {
        if (_haloRoot != null) return;
        try
        {
            var comp = ElementCompositionPreview.GetElementVisual(_haloCanvas).Compositor;
            _haloRoot = comp.CreateContainerVisual();
            ElementCompositionPreview.SetElementChildVisual(_haloCanvas, _haloRoot);
        }
        catch { }
    }

    private void RebuildTrackedElements()
    {
        var prevMap = new Dictionary<DependencyObject, TrackedElement>(_tracked.Count);
        foreach (var t in _tracked) prevMap[t.Element] = t;
        _tracked.Clear();
        _haloRoot?.Children.RemoveAll();

        int count = VisualTreeHelper.GetChildrenCount(_owner);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(_owner, i);
            if (ReferenceEquals(child, _haloCanvas) || Canvas.GetZIndex(child as UIElement ?? _haloCanvas) <= -999) continue;
            CollectRecursive(child, prevMap);
        }
    }

    private static bool IsClippedByScrollViewer(FrameworkElement fe, FrameworkElement stopAt)
    {
        DependencyObject? cur = VisualTreeHelper.GetParent(fe);
        while (cur != null && !ReferenceEquals(cur, stopAt))
        {
            if (cur is ScrollViewer sv && sv.ActualWidth > 0 && sv.ActualHeight > 0)
            {
                try
                {
                    var pt = fe.TransformToVisual(sv).TransformPoint(new Point(0, 0));
                    if (pt.Y + fe.ActualHeight < -2.0 || pt.Y > sv.ActualHeight + 2.0 ||
                        pt.X + fe.ActualWidth < -2.0 || pt.X > sv.ActualWidth + 2.0)
                    {
                        return true;
                    }
                }
                catch { return true; }
            }
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

    private void CollectRecursive(DependencyObject node, Dictionary<DependencyObject, TrackedElement> prevMap)
    {
        if (!ReferenceEquals(node, _owner) && node is LiquidGlassControl)
            return;
        if (node is LyricsViewControl)
            return;
        if (node is FrameworkElement feSkip &&
            (feSkip.Name == "LivePreviewHost" ||
             feSkip.Name == "CardPreviewBorder" ||
             feSkip.Name == "AtriumHeroFrame"))
            return;

        if (node is TextBlock tb)
        {
            if (!IsIntentionalColoredText(tb.Foreground))
            {
                if (!prevMap.TryGetValue(tb, out var tr))
                {
                    bool isSec = tb.Foreground is SolidColorBrush scb && scb.Color.A < 232 && scb.Color.A > 0;
                    tr = new TrackedElement { Element = tb, IsSecondary = isSec };
                }
                PromoteSmallFontWeight(tb, tr);
                EnsureTextHalo(tb, tr);
                if (tr.HaloVisual != null && _haloRoot != null)
                {
                    _haloRoot.Children.InsertAtTop(tr.HaloVisual);
                }
                _tracked.Add(tr);
            }
        }
        else if (node is FontIcon fi)
        {
            if (!IsIntentionalColoredText(fi.Foreground))
            {
                if (!prevMap.TryGetValue(fi, out var tr))
                {
                    tr = new TrackedElement { Element = fi, IsSecondary = false };
                }
                _tracked.Add(tr);
            }
        }
        else if (node is SymbolIcon si)
        {
            if (!IsIntentionalColoredText(si.Foreground))
            {
                if (!prevMap.TryGetValue(si, out var tr))
                {
                    tr = new TrackedElement { Element = si, IsSecondary = false };
                }
                _tracked.Add(tr);
            }
        }
        else if (node is PathIcon pi)
        {
            if (!IsIntentionalColoredText(pi.Foreground))
            {
                if (!prevMap.TryGetValue(pi, out var tr))
                {
                    tr = new TrackedElement { Element = pi, IsSecondary = false };
                }
                _tracked.Add(tr);
            }
        }
        else if (node is Microsoft.UI.Xaml.Shapes.Path shapePath)
        {
            if (shapePath.Fill != null && !IsIntentionalColoredText(shapePath.Fill))
            {
                if (!prevMap.TryGetValue(shapePath, out var tr))
                {
                    tr = new TrackedElement { Element = shapePath, IsSecondary = false };
                }
                _tracked.Add(tr);
            }
        }
        else if (node is TextBox tbInput)
        {
            if (!IsIntentionalColoredText(tbInput.Foreground))
            {
                if (!prevMap.TryGetValue(tbInput, out var tr))
                {
                    tr = new TrackedElement { Element = tbInput, IsSecondary = false };
                }
                _tracked.Add(tr);
            }
        }
        else if (node is ToggleSwitch ts)
        {
            if (!prevMap.TryGetValue(ts, out var tr))
            {
                tr = new TrackedElement { Element = ts, IsSecondary = false };
            }
            _tracked.Add(tr);
        }
        else if (node is Button btn && btn.Content is string s && s.Length > 0)
        {
            if (!IsIntentionalColoredText(btn.Foreground))
            {
                if (!prevMap.TryGetValue(btn, out var tr))
                {
                    bool isSec = btn.Foreground is SolidColorBrush scb && scb.Color.A < 232 && scb.Color.A > 0;
                    tr = new TrackedElement { Element = btn, IsSecondary = isSec };
                }
                _tracked.Add(tr);
            }
        }

        int children = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < children; i++)
        {
            CollectRecursive(VisualTreeHelper.GetChild(node, i), prevMap);
        }
    }

    private static void PromoteSmallFontWeight(TextBlock tb, TrackedElement tr)
    {
        if (tr.WeightPromoted) return;
        tr.WeightPromoted = true;
        if (tb.FontSize <= 12.5)
        {
            ushort w = tb.FontWeight.Weight;
            if (w <= 400) tb.FontWeight = FontWeights.Medium;
            else if (w <= 500) tb.FontWeight = FontWeights.SemiBold;
        }
    }

    private void EnsureTextHalo(TextBlock tb, TrackedElement tr)
    {
        if (tr.HaloVisual != null && tr.HaloShadow != null)
            return;
        if (_haloRoot == null)
            return;
        try
        {
            var comp = _haloRoot.Compositor;
            var shadow = comp.CreateDropShadow();
            shadow.BlurRadius = 3.8f;
            shadow.Offset = Vector3.Zero;
            shadow.Mask = tb.GetAlphaMask();
            shadow.Color = Color.FromArgb(52, 0, 0, 0);

            var sprite = comp.CreateSpriteVisual();
            sprite.Size = new Vector2((float)Math.Max(1, tb.ActualWidth), (float)Math.Max(1, tb.ActualHeight));
            sprite.Shadow = shadow;
            tr.HaloVisual = sprite;
            tr.HaloShadow = shadow;
        }
        catch { }
    }

    private static void ApplyElementInk(TrackedElement tr, float darkBlend)
    {
        darkBlend = Math.Clamp(darkBlend, 0f, 1f);
        Color light = tr.IsSecondary ? LightSecondary : LightPrimary;
        Color dark = tr.IsSecondary ? DarkSecondary : DarkPrimary;
        Color fg = LerpColor(light, dark, darkBlend);

        if (tr.Brush == null) tr.Brush = new SolidColorBrush(fg);
        else tr.Brush.Color = fg;

        switch (tr.Element)
        {
            case TextBlock tb:
                tb.Foreground = tr.Brush;
                if (tr.HaloShadow != null)
                {
                    tr.HaloShadow.Color = LerpColor(Color.FromArgb(52, 0, 0, 0), Color.FromArgb(62, 255, 255, 255), darkBlend);
                }
                break;
            case FontIcon fi:
                fi.Foreground = tr.Brush;
                break;
            case SymbolIcon si:
                si.Foreground = tr.Brush;
                break;
            case PathIcon pi:
                pi.Foreground = tr.Brush;
                break;
            case Microsoft.UI.Xaml.Shapes.Path sp:
                sp.Fill = tr.Brush;
                break;
            case TextBox tbInput:
                tbInput.Foreground = tr.Brush;
                tbInput.PlaceholderForeground = new SolidColorBrush(LerpColor(LightSecondary, DarkSecondary, darkBlend));
                break;
            case ToggleSwitch ts:
                ts.Foreground = tr.Brush;
                break;
            case Button btn:
                btn.Foreground = tr.Brush;
                break;
        }
    }

    private static bool HasActiveInkBrush(TrackedElement tr) => tr.Element switch
    {
        TextBlock tb => ReferenceEquals(tb.Foreground, tr.Brush),
        FontIcon fi => ReferenceEquals(fi.Foreground, tr.Brush),
        SymbolIcon si => ReferenceEquals(si.Foreground, tr.Brush),
        PathIcon pi => ReferenceEquals(pi.Foreground, tr.Brush),
        Microsoft.UI.Xaml.Shapes.Path sp => ReferenceEquals(sp.Fill, tr.Brush),
        TextBox tbInput => ReferenceEquals(tbInput.Foreground, tr.Brush),
        ToggleSwitch ts => ReferenceEquals(ts.Foreground, tr.Brush),
        Button btn => ReferenceEquals(btn.Foreground, tr.Brush),
        _ => true,
    };

    private static bool IsIntentionalColoredText(Brush? b)
    {
        if (b is not SolidColorBrush scb) return false;
        Color c = scb.Color;
        int maxC = Math.Max(c.R, Math.Max(c.G, c.B));
        int minC = Math.Min(c.R, Math.Min(c.G, c.B));
        return (maxC - minC) > 45;
    }

    private static bool IsInsideOpaqueAccentButton(DependencyObject node, Style? primaryPillStyle)
    {
        var cur = node;
        while (cur != null && cur is not LiquidGlassControl)
        {
            if (cur is Button btn)
            {
                if (primaryPillStyle != null && ReferenceEquals(btn.Style, primaryPillStyle))
                    return true;
                if (btn.Name == "BtnDrawerGlassPlay")
                    return true;
            }
            if (cur is RadioButton rb && rb.IsChecked == true && rb.Tag is string)
            {
                // Keep checked segmented pills crisp
            }
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Color LerpColor(Color a, Color b, float t) => Color.FromArgb(
        (byte)Math.Clamp(MathF.Round(a.A + (b.A - a.A) * t), 0f, 255f),
        (byte)Math.Clamp(MathF.Round(a.R + (b.R - a.R) * t), 0f, 255f),
        (byte)Math.Clamp(MathF.Round(a.G + (b.G - a.G) * t), 0f, 255f),
        (byte)Math.Clamp(MathF.Round(a.B + (b.B - a.B) * t), 0f, 255f));
}
