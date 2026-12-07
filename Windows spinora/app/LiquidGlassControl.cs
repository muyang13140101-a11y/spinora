using System.Diagnostics;
using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.UI;
using WinRT;

namespace SpinoraNative;

public enum AtriumGlassPreset
{
    Auto = 0,
    Liquid = 1,
    Frosted = 2,
    PopoverMenu = 3,
    ModalShell = 4,
    DesktopIsland = 5,
    PlayerCard = 6,
}

/// <summary>
/// Spinora's pure native Atrium Liquid Glass surface (`atrium-desktop` 1:1 architecture).
/// - Layer 0 (`_glassImage` backed by `SurfaceImageSource(..., isOpaque: false)` + `ISurfaceImageSourceNative`,
///   ZIndex -1000, cancelling `Grid.Padding` + `-InsetDip` margin):
///   Zero `SwapChainPanel` airspace black box! Composites premultiplied alpha natively in XAML's visual tree
///   with full G3 contour, circular lens rim refraction, RGB chromatic dispersion, 64px-aligned mip 5-tap blur,
///   pre-tint Vibrancy, dual-side Fresnel rim, press `Ripple`, and soft outer shadow.
/// - Layer 0.5 (`_haloCanvas` at ZIndex -999, cancelling `Grid.Padding`):
///   Subtle glyph-masked Inverse Soft Halo strictly behind XAML glyphs.
/// - Layer 1 (`Children` at ZIndex >= 0):
///   Crisp DirectWrite / XAML UI elements driven by `AtriumInkAdvisor` (`20 DIP` spatial `InkGrid` with
///   `0.50 / 0.42` dual-threshold hysteresis + `450ms` crossfade) and live `AtriumGlassSettings` updates!
/// </summary>
public sealed class LiquidGlassControl : Grid
{
    private static readonly HashSet<LiquidGlassControl> ActiveInstances = new();
    private static bool _pumpAttached;

    private readonly Border _glassBorder;
    private readonly ImageBrush _glassBrush;
    private readonly Canvas _haloCanvas;
    private readonly AtriumInkAdvisor _inkAdvisor;

    private SurfaceImageSource? _sis;
    private uint _surfaceId;
    private uint _bufW;
    private uint _bufH;
    private double _lastInsetDip = -1.0;
    private uint _lastSettingsVersion;
    private bool _isLoaded;
    private double _rippleStartMs = -1e9;
    private Point _rippleDipPt;
    private float _hoverWaveVal;
    private float _hoverWaveVel;
    private float _hoverPointerX;
    private float _hoverPointerY;
    private float _smoothPtrX;
    private float _smoothPtrY;
    private float _smoothPtrVx;
    private float _smoothPtrVy;
    private bool _hasSmoothPtr;
    private float _velX;
    private float _velY;
    private float _velVx;
    private float _velVy;
    private float _flowPhase;
    private bool _pointerInside;
    private bool _isPointerPressed;
    private double _lastFrameMs;

    private (float L, float T, float R, float B)? _customShapePx;
    private (Vector4 Rect, Vector4 Radii)[]? _meltingParts;
    private float _meltWidthPx;
    private float _partMix;

    public AtriumGlassPreset Preset { get; set; } = AtriumGlassPreset.Auto;
    public double GlassCornerRadius { get; set; } = 22.0;
    public double BlurAmount { get; set; } = 1.95;
    public double RefThickness { get; set; } = 24.0;
    public double RefFactor { get; set; } = 2.10;
    public double RefDispersion { get; set; } = 3.8;
    public double GlareFactor { get; set; } = 68.0;
    public double GlareAngle { get; set; } = -135.0;
    public double RefFresnelRange { get; set; } = 54.0;
    public double RefFresnelFactor { get; set; } = 22.0;
    public double ShapeRadius { get; set; } = 1.0;
    public double ShapeRoundness { get; set; } = 4.0;
    public double TintOpacity { get; set; } = 0.06;
    public Color TintColor { get; set; } = Colors.White;
    public bool EnableSpringHover { get; set; }
    public bool DisableAutoSafePadding { get; set; } = true;

    public bool EnableAdaptiveInk { get; set; } = true;
    public bool EnablePressRipple { get; set; } = true;
    public bool EnableHoverWave { get; set; } = true;
    public bool IsHostVisible { get; set; } = true;
    public double? InsetDipOverride { get; set; }
    public int? BackdropKindOverride { get; set; }
    public (int ScreenX, int ScreenY)? DesktopScreenOriginOverride { get; set; }

    public LiquidGlassControl()
    {
        Background = new SolidColorBrush(Colors.Transparent);

        _glassBrush = new ImageBrush
        {
            Stretch = Stretch.Fill,
        };
        // CRITICAL: Use Border + ImageBrush instead of <Image> so SurfaceImageSource pixel dimensions
        // NEVER contribute intrinsic DesiredSize during XAML Measure inside StackPanel / ScrollViewer!
        _glassBorder = new Border
        {
            Background = _glassBrush,
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        Canvas.SetZIndex(_glassBorder, -1000);
        SetRowSpan(_glassBorder, 99);
        SetColumnSpan(_glassBorder, 99);
        Children.Add(_glassBorder);

        _haloCanvas = new Canvas
        {
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        Canvas.SetZIndex(_haloCanvas, -999);
        SetRowSpan(_haloCanvas, 99);
        SetColumnSpan(_haloCanvas, 99);
        Children.Add(_haloCanvas);

        _inkAdvisor = new AtriumInkAdvisor(this, _haloCanvas);

        RegisterPropertyChangedCallback(PaddingProperty, (_, _) =>
        {
            SyncInternalChromeMargins(_lastInsetDip >= 0 ? _lastInsetDip : 8.0);
            _inkAdvisor.InvalidateTree();
            if (_isLoaded) EnsureSurfaceAndRender(NowMs());
        });

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        SizeChanged += OnSizeChanged;

        AddHandler(PointerPressedEvent, new PointerEventHandler(OnAnyPointerPressed), true);
        AddHandler(PointerReleasedEvent, new PointerEventHandler(OnAnyPointerReleased), true);
        AddHandler(PointerCanceledEvent, new PointerEventHandler(OnAnyPointerReleased), true);
        PointerEntered += OnGlassPointerEntered;
        PointerMoved += OnGlassPointerMoved;
        PointerExited += OnGlassPointerExited;
    }

    private static double NowMs() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

    private static void EnsureGlobalPump()
    {
        if (_pumpAttached) return;
        _pumpAttached = true;
        CompositionTarget.Rendering += (_, _) =>
        {
            if (ActiveInstances.Count == 0) return;
            double now = NowMs();
            foreach (var inst in ActiveInstances.ToArray())
            {
                try
                {
                    inst.StepFrame(now);
                }
                catch
                {
                    // Guard global render loop against transient secondary-window teardown states
                }
            }
        };
    }

    private void SyncInternalChromeMargins(double insetDip)
    {
        _lastInsetDip = insetDip;
        var pad = Padding;
        // CRITICAL: Grid insets every child by Padding! Cancel Padding on _glassBorder and _haloCanvas
        // so _glassBorder spans [-insetDip .. ActualWidth+insetDip] and _haloCanvas spans [0 .. ActualWidth]!
        var imgMargin = new Thickness(
            -pad.Left - insetDip,
            -pad.Top - insetDip,
            -pad.Right - insetDip,
            -pad.Bottom - insetDip);
        if (_glassBorder.Margin != imgMargin)
        {
            _glassBorder.Margin = imgMargin;
        }

        var haloMargin = new Thickness(-pad.Left, -pad.Top, -pad.Right, -pad.Bottom);
        if (_haloCanvas.Margin != haloMargin)
        {
            _haloCanvas.Margin = haloMargin;
        }
        if (ActualWidth > 0 && ActualHeight > 0)
        {
            _haloCanvas.Clip = new RectangleGeometry
            {
                Rect = new Rect(0, 0, ActualWidth, ActualHeight),
            };
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = true;
        CornerRadius = new CornerRadius(0);
        EnsureGlobalPump();
        ActiveInstances.Add(this);
        _inkAdvisor.InvalidateTree();
        EnsureSurfaceAndRender(NowMs());
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = false;
        ActiveInstances.Remove(this);
        _inkAdvisor.DisposeHalos();
        if (_surfaceId != 0)
        {
            NativeCore.spinora_glass_destroy_surface(_surfaceId);
            _surfaceId = 0;
            _bufW = _bufH = 0;
        }
        _glassBrush.ImageSource = null;
        _sis = null;
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        _inkAdvisor.InvalidateTree();
        if (_isLoaded)
        {
            EnsureSurfaceAndRender(NowMs());
        }
    }

    private void OnAnyPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(this);
        if (!pt.Properties.IsLeftButtonPressed) return;
        _isPointerPressed = true;
        if (EnableHoverWave)
        {
            _hoverWaveVel -= 2.2f;
        }
        if (EnableSpringHover)
        {
            SpringHelper.AnimateScale(this, 0.986f, 0.68f, 45, new Vector3((float)(ActualWidth * 0.5), (float)(ActualHeight * 0.5), 0f));
        }
        if (!EnablePressRipple) return;
        _rippleDipPt = pt.Position;
        _rippleStartMs = NowMs();
    }

    private void OnAnyPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isPointerPressed) return;
        _isPointerPressed = false;
        if (EnableHoverWave)
        {
            _hoverWaveVel += 2.8f;
        }
        if (EnableSpringHover)
        {
            SpringHelper.AnimateScale(this, 1.0f, 0.68f, 52, new Vector3((float)(ActualWidth * 0.5), (float)(ActualHeight * 0.5), 0f));
        }
    }

    private void OnGlassPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _pointerInside = true;
        var pt = e.GetCurrentPoint(this).Position;
        _hoverPointerX = (float)pt.X;
        _hoverPointerY = (float)pt.Y;
        _smoothPtrX = _hoverPointerX;
        _smoothPtrY = _hoverPointerY;
        _smoothPtrVx = 0f;
        _smoothPtrVy = 0f;
        _hasSmoothPtr = true;
    }

    private void OnGlassPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_pointerInside)
        {
            var pt = e.GetCurrentPoint(this).Position;
            _hoverPointerX = (float)pt.X;
            _hoverPointerY = (float)pt.Y;
            if (!_hasSmoothPtr)
            {
                _smoothPtrX = _hoverPointerX;
                _smoothPtrY = _hoverPointerY;
                _smoothPtrVx = 0f;
                _smoothPtrVy = 0f;
                _hasSmoothPtr = true;
            }
        }
    }

    private void OnGlassPointerExited(object sender, PointerRoutedEventArgs e)
    {
        _pointerInside = false;
        _isPointerPressed = false;
        if (EnableSpringHover)
        {
            SpringHelper.AnimateScale(this, 1.0f, 0.75f, 52, new Vector3((float)(ActualWidth * 0.5), (float)(ActualHeight * 0.5), 0f));
        }
    }

    public void InjectDragVelocity(float deltaPxX, float deltaPxY, float scale = 1f)
    {
        if (!EnableHoverWave) return;
        float inv = 1f / (16f * MathF.Max(scale, 1f));
        _velX = Math.Clamp(_velX * 0.6f + deltaPxX * inv, -1f, 1f);
        _velY = Math.Clamp(_velY * 0.6f + deltaPxY * inv, -1f, 1f);
        _hoverWaveVel = Math.Clamp(_hoverWaveVel + (MathF.Abs(deltaPxX) + MathF.Abs(deltaPxY)) * 0.015f, -6f, 6f);
    }

    private AtriumGlassPreset ResolveEffectivePreset(out bool isNestedInsideModal, out int modalNestDepth)
    {
        isNestedInsideModal = false;
        modalNestDepth = 0;
        var cur = VisualTreeHelper.GetParent(this);
        while (cur != null)
        {
            if (cur is LiquidGlassControl parentGlass)
            {
                modalNestDepth++;
                if (parentGlass.ActualWidth >= 560 || parentGlass.Width >= 560 || parentGlass.Name == "LyricsStudioModalShell")
                {
                    isNestedInsideModal = true;
                }
            }
            if (cur is FrameworkElement fe && fe.Name == "ModalOverlayHost")
            {
                break;
            }
            cur = VisualTreeHelper.GetParent(cur);
        }

        if (Preset != AtriumGlassPreset.Auto)
            return Preset;

        if (Name == "IslandCapsule")
            return AtriumGlassPreset.DesktopIsland;

        if (Name == "DropdownMenuCard" || Name == "MoreFeaturesMenuCard" || Name == "MusicSourceMenuCard")
            return AtriumGlassPreset.PopoverMenu;

        double w = ActualWidth > 0 ? ActualWidth : (double.IsNaN(Width) ? 0 : Width);
        if (!isNestedInsideModal && (w >= 580 || Name == "LyricsStudioModalShell"))
            return AtriumGlassPreset.ModalShell;

        if (isNestedInsideModal && w >= 360)
            return AtriumGlassPreset.Frosted;

        return AtriumGlassPreset.Liquid;
    }

    private double ComputeInsetDip(AtriumGlassPreset resolvedPreset, bool nestedInModal, int nestDepth)
    {
        if (InsetDipOverride.HasValue)
            return Math.Max(0.0, InsetDipOverride.Value);

        if (nestedInModal || nestDepth > 0)
            return nestDepth >= 2 ? 5.0 : 6.0;

        return resolvedPreset switch
        {
            AtriumGlassPreset.DesktopIsland => 14.0,
            AtriumGlassPreset.PopoverMenu => 14.0,
            AtriumGlassPreset.ModalShell => 14.0,
            _ => ActualHeight < 52 && ActualHeight > 0 ? 8.0 : 14.0,
        };
    }

    private void StepFrame(double nowMs)
    {
        if (!_isLoaded || !IsHostVisible || Visibility != Visibility.Visible || Opacity <= 0.005 || ActualWidth <= 2 || ActualHeight <= 2)
            return;

        double dtMs = _lastFrameMs > 0 ? Math.Clamp(nowMs - _lastFrameMs, 0.0, 33.3) : 16.0;
        _lastFrameMs = nowMs;
        float dtSec = (float)(dtMs / 1000.0);

        if (EnableHoverWave)
        {
            if (_hasSmoothPtr)
            {
                AtriumSpring.PointerFollow.Step(ref _smoothPtrX, ref _smoothPtrVx, _hoverPointerX, dtSec);
                AtriumSpring.PointerFollow.Step(ref _smoothPtrY, ref _smoothPtrVy, _hoverPointerY, dtSec);
            }

            float target = _isPointerPressed ? 0.65f : (_pointerInside ? 1f : 0f);
            AtriumSpring.FluidHover.Step(ref _hoverWaveVal, ref _hoverWaveVel, target, dtSec);
            if (_pointerInside && _hasSmoothPtr)
            {
                float normVx = Math.Clamp(_smoothPtrVx / 900f, -1f, 1f);
                float normVy = Math.Clamp(_smoothPtrVy / 900f, -1f, 1f);
                float blend = MathF.Min(1f, 14f * dtSec);
                _velX += (normVx - _velX) * blend;
                _velY += (normVy - _velY) * blend;
                _velVx = 0f;
                _velVy = 0f;
            }
            else
            {
                AtriumSpring.FluidVelocity.Step(ref _velX, ref _velVx, 0f, dtSec);
                AtriumSpring.FluidVelocity.Step(ref _velY, ref _velVy, 0f, dtSec);
            }

            bool atRest = !_pointerInside && !_isPointerPressed
                && AtriumSpring.AtRest(_hoverWaveVal, _hoverWaveVel, 0f, 0.002f)
                && AtriumSpring.AtRest(_velX, _velVx, 0f, 0.002f)
                && AtriumSpring.AtRest(_velY, _velVy, 0f, 0.002f)
                && (!_hasSmoothPtr || (MathF.Abs(_smoothPtrVx) < 0.5f && MathF.Abs(_smoothPtrVy) < 0.5f));

            if (atRest)
            {
                _hoverWaveVal = 0f;
                _hoverWaveVel = 0f;
                _velX = 0f;
                _velY = 0f;
                _velVx = 0f;
                _velVy = 0f;
                _smoothPtrVx = 0f;
                _smoothPtrVy = 0f;
                _hasSmoothPtr = false;
                _flowPhase = 0f;
            }
            else
            {
                float velMag = MathF.Sqrt(_velX * _velX + _velY * _velY);
                if (_pointerInside && ActualWidth > 4 && ActualHeight > 4)
                {
                    float targetAngle = MathF.Atan2(_smoothPtrY - (float)(ActualHeight * 0.5), _smoothPtrX - (float)(ActualWidth * 0.5));
                    float diff = targetAngle - _flowPhase;
                    while (diff > MathF.PI) diff -= MathF.PI * 2f;
                    while (diff < -MathF.PI) diff += MathF.PI * 2f;
                    _flowPhase += diff * MathF.Min(1f, 8f * dtSec);
                }
                _flowPhase = (_flowPhase + (2.0f + 3.2f * velMag) * dtSec) % (MathF.PI * 2f);
                if (_flowPhase < 0f) _flowPhase += MathF.PI * 2f;
            }
        }

        EnsureSurfaceAndRender(nowMs);
    }

    private void AllocateOrResizeSurface(uint physW, uint physH)
    {
        var newSis = new SurfaceImageSource((int)physW, (int)physH, false);
        IntPtr sisPtr = ((IWinRTObject)newSis).NativeObject.ThisPtr;
        if (_surfaceId == 0)
        {
            _surfaceId = NativeCore.spinora_glass_create_surface(sisPtr, physW, physH, true);
            if (_surfaceId != 0)
            {
                _sis = newSis;
                _glassBrush.ImageSource = newSis;
                _bufW = physW;
                _bufH = physH;
            }
        }
        else
        {
            if (NativeCore.spinora_glass_resize_surface(_surfaceId, sisPtr, physW, physH) == 0)
            {
                _sis = newSis;
                _glassBrush.ImageSource = newSis;
                _bufW = physW;
                _bufH = physH;
            }
        }
    }

    private void EnsureSurfaceAndRender(double nowMs)
    {
        if (!IsHostVisible) return;
        double dipW = ActualWidth;
        double dipH = ActualHeight;
        if (dipW <= 2.0 || dipH <= 2.0) return;

        var resolvedPreset = ResolveEffectivePreset(out bool nestedInModal, out int nestDepth);
        double insetDip = ComputeInsetDip(resolvedPreset, nestedInModal, nestDepth);
        SyncInternalChromeMargins(insetDip);

        float scaleX = (float)Math.Max(1.0, XamlRoot?.RasterizationScale ?? 1.0);
        float scaleY = scaleX;

        uint physW = (uint)Math.Clamp(Math.Round((dipW + 2.0 * insetDip) * scaleX), 4, 4096);
        uint physH = (uint)Math.Clamp(Math.Round((dipH + 2.0 * insetDip) * scaleY), 4, 4096);

        if (_surfaceId == 0 || _sis == null || _bufW != physW || _bufH != physH)
        {
            AllocateOrResizeSurface(physW, physH);
        }

        if (_surfaceId == 0) return;

        int backdropKind = BackdropKindOverride ?? (resolvedPreset switch
        {
            AtriumGlassPreset.DesktopIsland => 2,
            AtriumGlassPreset.ModalShell => 1,
            AtriumGlassPreset.PopoverMenu => nestedInModal || Name == "DropdownMenuCard" ? 1 : 0,
            _ => nestedInModal ? 1 : 0,
        });

        int srcX = 0, srcY = 0;
        if (backdropKind == 2 && DesktopScreenOriginOverride is { } screenOrig)
        {
            srcX = screenOrig.ScreenX;
            srcY = screenOrig.ScreenY;
        }
        else
        {
            try
            {
                var rootElem = XamlRoot?.Content;
                if (rootElem != null)
                {
                    // Transform from `this` (0,0) minus `insetDip` so it is immune to uncommitted Margin layout!
                    Point ctlOrigin = TransformToVisual(rootElem).TransformPoint(new Point(-insetDip, -insetDip));
                    srcX = (int)Math.Round(ctlOrigin.X * scaleX);
                    srcY = (int)Math.Round(ctlOrigin.Y * scaleY);
                }
            }
            catch { }
        }

        double shapeDipW = dipW;
        double shapeDipH = dipH;
        if (_customShapePx is { } customRect && customRect.R > customRect.L && customRect.B > customRect.T)
        {
            shapeDipW = Math.Max(4.0, (customRect.R - customRect.L) / scaleX);
            shapeDipH = Math.Max(4.0, (customRect.B - customRect.T) / scaleY);
        }

        float insetPx = (float)(insetDip * scaleX);
        var (blur, refractDip, edgeDip, dispersion, highlight, shadow, tintMix, tintRgb) =
            BuildMaterialParameters(resolvedPreset, nestedInModal, nestDepth, shapeDipW, shapeDipH);

        var (rippleRadPx, rippleStrength) = EnablePressRipple
            ? AtriumMotion.EvaluateRipple(nowMs - _rippleStartMs, scaleX)
            : (0f, 0f);

        double effRadiusDip = Math.Min(GlassCornerRadius, Math.Min(shapeDipW, shapeDipH) * 0.5);
        bool allowWave = EnableHoverWave && resolvedPreset != AtriumGlassPreset.ModalShell;
        float velMag = MathF.Sqrt(_velX * _velX + _velY * _velY);
        float localRadiusDip = (float)Math.Clamp(Math.Min(shapeDipW, shapeDipH) * 0.75 + 46.0, 64.0, 136.0);

        var req = new NativeGlassRenderRequest
        {
            BackdropKind = backdropKind,
            SrcX = srcX,
            SrcY = srcY,
            CompScaleX = scaleX,
            CompScaleY = scaleY,
            RadiusPx = (float)(effRadiusDip * scaleX),
            EdgePx = (float)(edgeDip * scaleX),
            RefractPx = (float)(refractDip * scaleX),
            Dispersion = dispersion,
            Blur = blur,
            TintMix = tintMix,
            TintR = tintRgb.X,
            TintG = tintRgb.Y,
            TintB = tintRgb.Z,
            Highlight = highlight,
            Shadow = shadow,
            InsetPx = insetPx,
            Fade = 0f,
            RotateRad = 0f,
            RippleX = (float)(_rippleDipPt.X * scaleX) + insetPx,
            RippleY = (float)(_rippleDipPt.Y * scaleY) + insetPx,
            RippleR = rippleRadPx,
            RippleA = rippleStrength,
            WaveX = (_smoothPtrX * scaleX) + insetPx,
            WaveW = localRadiusDip * scaleX,
            WaveH = allowWave ? MathF.Max(0f, 4.4f * scaleX * _hoverWaveVal) : 0f,
            WaveY = (_smoothPtrY * scaleY) + insetPx,
            FlowPhase = allowWave && (_hoverWaveVal > 0.002f || velMag > 0.002f) ? _flowPhase : 0f,
            VelX = allowWave ? Math.Clamp(_velX, -1f, 1f) : 0f,
            VelY = allowWave ? Math.Clamp(_velY, -1f, 1f) : 0f,
        };

        if (_customShapePx is { } cs)
        {
            req.ShapeL = cs.L;
            req.ShapeT = cs.T;
            req.ShapeR = cs.R;
            req.ShapeB = cs.B;
        }

        if (_meltingParts is { Length: > 0 } parts)
        {
            int n = Math.Min(parts.Length, 4);
            req.PartCount = n;
            req.MeltPx = _meltWidthPx;
            req.PartMix = _partMix;
            unsafe
            {
                for (int i = 0; i < n; i++)
                {
                    req.PartRects[i * 4 + 0] = parts[i].Rect.X;
                    req.PartRects[i * 4 + 1] = parts[i].Rect.Y;
                    req.PartRects[i * 4 + 2] = parts[i].Rect.Z;
                    req.PartRects[i * 4 + 3] = parts[i].Rect.W;
                    req.PartRadii[i * 4 + 0] = parts[i].Radii.X;
                    req.PartRadii[i * 4 + 1] = parts[i].Radii.Y;
                    req.PartRadii[i * 4 + 2] = parts[i].Radii.Z;
                    req.PartRadii[i * 4 + 3] = parts[i].Radii.W;
                }
            }
        }

        int renderRc;
        unsafe
        {
            renderRc = NativeCore.spinora_glass_render_surface(_surfaceId, &req);
        }

        // Handle E_SURFACE_CONTENTS_LOST (-10) by allocating a fresh SurfaceImageSource immediately
        if (renderRc == -10)
        {
            AllocateOrResizeSurface(physW, physH);
            unsafe
            {
                _ = NativeCore.spinora_glass_render_surface(_surfaceId, &req);
            }
        }

        _lastSettingsVersion = resolvedPreset switch
        {
            AtriumGlassPreset.DesktopIsland => AtriumGlassSettings.IslandVersion,
            AtriumGlassPreset.PlayerCard => AtriumGlassSettings.PlayerCardVersion,
            _ => AtriumGlassSettings.Version,
        };
        _inkAdvisor.Step(_surfaceId, insetPx, scaleX, nowMs);
    }

    private static (double EdgeScale, double RefractScale) ComputeAdaptiveOpticalScale(double dipW, double dipH, AtriumGlassPreset preset)
    {
        // Geometry-adaptive scaling:
        // - Compact pills/buttons (minDim ~32-48px) get tighter rim & refraction so glyphs stay crisp.
        // - Medium/large cards (PlayerCard ~174px) get full lush optical lens edges.
        // - Huge modals (>=360px) stay balanced without over-distorting edges.
        double minDim = Math.Max(16.0, Math.Min(dipW, dipH));
        double t = Math.Clamp((minDim - 34.0) / 140.0, 0.0, 1.0);
        double smoothT = t * t * (3.0 - 2.0 * t);

        if (preset == AtriumGlassPreset.PlayerCard)
        {
            return (EdgeScale: 1.04 + 0.10 * smoothT, RefractScale: 1.02 + 0.08 * smoothT);
        }
        if (preset == AtriumGlassPreset.DesktopIsland)
        {
            return (EdgeScale: 0.72 + 0.34 * smoothT, RefractScale: 0.76 + 0.28 * smoothT);
        }

        double edgeScale = 0.62 + 0.48 * smoothT;
        double refractScale = 0.68 + 0.38 * smoothT;
        if (minDim > 340.0)
        {
            double largeT = Math.Clamp((minDim - 340.0) / 360.0, 0.0, 1.0);
            edgeScale += 0.10 * largeT;
            refractScale += 0.04 * largeT;
        }
        return (edgeScale, refractScale);
    }

    private (float Blur, double RefractDip, double EdgeDip, float Dispersion, float Highlight, float Shadow, float TintMix, Vector3 TintRgb)
        BuildMaterialParameters(AtriumGlassPreset resolvedPreset, bool nestedInModal, int nestDepth, double dipW, double dipH)
    {
        var g = resolvedPreset switch
        {
            AtriumGlassPreset.DesktopIsland => AtriumGlassSettings.IslandCurrent,
            AtriumGlassPreset.PlayerCard => AtriumGlassSettings.PlayerCardCurrent,
            _ => AtriumGlassSettings.Current,
        };
        float userTintMix = (float)Math.Clamp(1.0 - g.Transparency, 0.0, 1.0);

        Vector3 userTint = new(
            ((g.Tint >> 16) & 0xFF) / 255f,
            ((g.Tint >> 8) & 0xFF) / 255f,
            (g.Tint & 0xFF) / 255f);

        Vector3 rawTint = userTint;
        if (g.FollowCoverTint)
        {
            bool wasLegacyDarkSlab = TintColor.R < 35 && TintColor.G < 40 && TintColor.B < 60 && TintOpacity > 0.35;
            bool hasLocalTint = !wasLegacyDarkSlab && (TintColor.R < 252 || TintColor.G < 252 || TintColor.B < 252);
            Color cover = hasLocalTint ? TintColor : AtriumGlassSettings.LatestCoverTint;
            rawTint = new Vector3(cover.R / 255f, cover.G / 255f, cover.B / 255f);
        }
        // User-controlled TintStrength (0..1, default 0.22): smoothly dials between 100% colorless clear glass and stained glass
        float tintStrength = (float)Math.Clamp(g.TintStrength, 0.0, 1.0);
        Vector3 tint = Vector3.Lerp(Vector3.One, rawTint, tintStrength);

        double maxRim = Math.Max(2.0, Math.Min(dipW, dipH) * 0.46);
        var (adaptEdgeScale, adaptRefractScale) = ComputeAdaptiveOpticalScale(dipW, dipH, resolvedPreset);
        double adaptedEdge = Math.Clamp(Math.Min(g.Edge * adaptEdgeScale, maxRim), 2.0, 80.0);
        double adaptedRefract = Math.Min(g.Refraction * adaptRefractScale, maxRim);

        // Nested cards inside an already-glass modal shell: gentle frosted crystal elevation without chaotic double-refraction
        if (nestedInModal && resolvedPreset != AtriumGlassPreset.PopoverMenu)
        {
            float nestedScale = nestDepth >= 2 ? 0.25f : 0.40f;
            float nestedHighlight = resolvedPreset == AtriumGlassPreset.Liquid
                ? (float)Math.Clamp(g.Highlight * 0.88, 0.35, 1.0)
                : (float)Math.Clamp(g.Highlight * 0.68, 0.0, 1.0);
            return (
                Blur: (float)Math.Clamp(Math.Max(g.Blur, 0.86), 0.0, 1.0),
                RefractDip: Math.Min(adaptedRefract * nestedScale, maxRim),
                EdgeDip: Math.Clamp(Math.Min(adaptedEdge * 0.62, maxRim), 2.0, 16.0),
                Dispersion: (float)(g.Dispersion * 0.45),
                Highlight: nestedHighlight,
                Shadow: (float)Math.Clamp(g.Shadow * 0.35, 0.0, 1.0),
                TintMix: Math.Clamp(userTintMix + 0.05f, 0.06f, 0.90f),
                TintRgb: tint);
        }

        return resolvedPreset switch
        {
            AtriumGlassPreset.ModalShell => (
                Blur: (float)Math.Clamp(g.Preset == "liquid" ? Math.Max(g.Blur, 0.68) : g.Blur, 0.0, 1.0),
                RefractDip: adaptedRefract,
                EdgeDip: adaptedEdge,
                Dispersion: (float)g.Dispersion,
                Highlight: (float)g.Highlight,
                Shadow: (float)Math.Clamp(g.Shadow * 1.10, 0.0, 1.0),
                TintMix: Math.Clamp(userTintMix + 0.04f, 0.04f, 0.96f),
                TintRgb: tint),

            AtriumGlassPreset.PopoverMenu => (
                Blur: (float)Math.Clamp(Math.Max(g.Blur, 1.12), 1.05, 1.20),
                RefractDip: Math.Min(adaptedRefract * 0.45, maxRim * 0.65),
                EdgeDip: Math.Clamp(Math.Min(adaptedEdge * 0.68, maxRim), 4.0, 18.0),
                Dispersion: (float)(g.Dispersion * 0.35),
                Highlight: (float)Math.Clamp(g.Highlight * 1.05, 0.35, 1.2),
                Shadow: (float)Math.Clamp(Math.Max(g.Shadow, 0.36) * 1.25, 0.35, 1.0),
                TintMix: Math.Clamp(userTintMix + 0.24f, 0.26f, 0.90f),
                TintRgb: tint),

            // Liquid / PlayerCard / DesktopIsland / Frosted: geometry-adaptive optical parameters!
            _ => (
                Blur: (float)g.Blur,
                RefractDip: adaptedRefract,
                EdgeDip: adaptedEdge,
                Dispersion: (float)g.Dispersion,
                Highlight: (float)g.Highlight,
                Shadow: (float)g.Shadow,
                TintMix: userTintMix,
                TintRgb: tint),
        };
    }

    public void UpdateShape(double cornerRadius, double shapeRadius = 1.0, double shapeRoundness = 4.0, double? refThickness = null)
    {
        GlassCornerRadius = cornerRadius;
        ShapeRadius = shapeRadius;
        ShapeRoundness = shapeRoundness;
        if (refThickness.HasValue) RefThickness = refThickness.Value;
        if (_isLoaded) EnsureSurfaceAndRender(NowMs());
    }

    public void SetCustomPixelShape((float Left, float Top, float Right, float Bottom)? shapePx)
    {
        _customShapePx = shapePx;
        if (_isLoaded && IsHostVisible) EnsureSurfaceAndRender(NowMs());
    }

    public void UpdateCustomShapeAndRadius((float Left, float Top, float Right, float Bottom)? shapePx, double cornerRadius, double? refThickness = null)
    {
        _customShapePx = shapePx;
        GlassCornerRadius = cornerRadius;
        if (refThickness.HasValue) RefThickness = refThickness.Value;
        if (_isLoaded && IsHostVisible) EnsureSurfaceAndRender(NowMs());
    }

    public void SetMeltingParts((Vector4 Rect, Vector4 Radii)[]? parts, float meltWidthPx = 18f, float partMix = 0f)
    {
        _meltingParts = parts;
        _meltWidthPx = meltWidthPx;
        _partMix = partMix;
        if (_isLoaded) EnsureSurfaceAndRender(NowMs());
    }

    public void UpdateTint(Color color)
    {
        TintColor = color;
        if (_isLoaded) EnsureSurfaceAndRender(NowMs());
    }

    public void NotifyContentChanged() => _inkAdvisor.InvalidateTree();
}
