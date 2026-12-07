using Microsoft.Graphics.Canvas.Effects;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System.Numerics;
using System.Text.Json;
using Windows.UI;

namespace SpinoraNative;

public sealed partial class LyricsViewControl : UserControl
{
    public sealed class LyricLine
    {
        public long TimeMs { get; init; }
        public string Text { get; init; } = string.Empty;
    }

    private sealed class LyricSlot
    {
        public int Offset { get; init; } // -4 .. +4 (0 = fixed center active slot)
        public Button Button { get; init; } = null!;
        public TextBlock Block { get; init; } = null!;
        public Border BlurOverlay { get; init; } = null!;
        public CompositionPropertySet? BlurProps { get; set; }
        public DropShadow? HdrGlowShadow { get; set; }
        public long TargetMs { get; set; }
    }

    private readonly List<LyricLine> _lines = new();
    private readonly List<LyricSlot> _slots = new();
    private int _activeIndex = -1;
    private int _viewCenterIndex = -1;
    private long _lastPositionMs;
    private string _currentTrackKey = string.Empty;
    private bool _manualScrollPaused;
    private double _responsiveScale = 1.0;

    private string _fontFamilyName = "Microsoft YaHei UI";
    private string _colorTheme = "white";
    private string _scrollAnimMode = "spring";
    private string _activeAnimMode = "pop";
    private Color _dynamicAccentColor = Color.FromArgb(255, 196, 181, 253);
    private bool _isLightCover;
    private Color _adaptivePrimaryColor = Colors.White;
    private Color _adaptiveSecondaryColor = Color.FromArgb(235, 255, 255, 255);

    public event Action<long>? SeekRequested;
    public event Action<bool>? ManualScrollStateChanged;

    public LyricsViewControl()
    {
        InitializeComponent();
        if (Content is FrameworkElement root)
        {
            LyricsViewport ??= root.FindName(nameof(LyricsViewport)) as Grid ?? root as Grid;
            LyricsSlotsStack ??= root.FindName(nameof(LyricsSlotsStack)) as StackPanel;
            EmptyLyricsText ??= root.FindName(nameof(EmptyLyricsText)) as TextBlock;
        }

        BuildFixedNineSlots();

        if (LyricsViewport != null)
        {
            LyricsViewport.PointerWheelChanged += LyricsViewport_PointerWheelChanged;
        }
    }

    private void BuildFixedNineSlots()
    {
        if (LyricsSlotsStack == null) return;
        LyricsSlotsStack.Children.Clear();
        _slots.Clear();

        for (int offset = -4; offset <= 4; offset++)
        {
            var tb = new TextBlock
            {
                Text = "",
                FontSize = 21,
                FontFamily = new FontFamily(_fontFamilyName),
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Colors.White),
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Left,
            };

            var rowGrid = new Grid();
            rowGrid.Children.Add(tb);

            var blurOverlay = new Border
            {
                IsHitTestVisible = false,
                Background = new SolidColorBrush(Colors.Transparent),
            };
            rowGrid.Children.Add(blurOverlay);

            var btn = new Button
            {
                Content = rowGrid,
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(6, 3, 6, 3),
                MinHeight = 32,
                CornerRadius = new CornerRadius(10),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Opacity = 0,
                IsHitTestVisible = false,
            };

            var slot = new LyricSlot
            {
                Offset = offset,
                Button = btn,
                Block = tb,
                BlurOverlay = blurOverlay,
            };
            AttachBlurVisual(slot, blurOverlay);

            btn.Click += (_, _) =>
            {
                if (slot.TargetMs > 0)
                {
                    _manualScrollPaused = false;
                    ManualScrollStateChanged?.Invoke(false);
                    SeekRequested?.Invoke(slot.TargetMs);
                }
            };
            btn.PointerEntered += (_, _) =>
            {
                if (slot.Offset != 0 && !string.IsNullOrEmpty(slot.Block.Text))
                {
                    var vis = ElementCompositionPreview.GetElementVisual(btn);
                    vis.Opacity = 0.92f;
                    slot.Block.FontWeight = FontWeights.Bold;
                }
            };
            btn.PointerExited += (_, _) =>
            {
                ApplySlotVisual(slot, animateTransition: false, stepDirection: 0);
            };

            _slots.Add(slot);
            LyricsSlotsStack.Children.Add(btn);
        }
    }

    private void LyricsViewport_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (_lines.Count == 0) return;
        int delta = e.GetCurrentPoint(LyricsViewport).Properties.MouseWheelDelta;
        if (delta == 0) return;

        int step = delta > 0 ? -1 : 1;
        int baseIdx = _manualScrollPaused ? _viewCenterIndex : _activeIndex;
        if (baseIdx < 0) baseIdx = 0;
        int nextCenter = Math.Clamp(baseIdx + step, 0, _lines.Count - 1);

        if (!_manualScrollPaused)
        {
            _manualScrollPaused = true;
            ManualScrollStateChanged?.Invoke(true);
        }

        if (nextCenter != _viewCenterIndex)
        {
            RenderFixedWindow(nextCenter, stepDirection: step);
        }
        e.Handled = true;
    }

    public void SnapBackToActive()
    {
        _manualScrollPaused = false;
        ManualScrollStateChanged?.Invoke(false);
        if (_activeIndex >= 0)
        {
            RenderFixedWindow(_activeIndex, stepDirection: 0);
        }
    }

    public string GetContextSnippet(int radius = 2)
    {
        if (_lines.Count == 0) return string.Empty;
        int center = _activeIndex >= 0 && _activeIndex < _lines.Count ? _activeIndex : 0;
        int start = Math.Max(0, center - radius);
        int end = Math.Min(_lines.Count - 1, center + radius);
        var slice = new List<string>();
        for (int i = start; i <= end; i++)
        {
            if (!string.IsNullOrWhiteSpace(_lines[i].Text)) slice.Add(_lines[i].Text);
        }
        return string.Join("\n", slice);
    }

    public string GetActiveLineText()
    {
        if (_activeIndex >= 0 && _activeIndex < _lines.Count)
            return _lines[_activeIndex].Text;
        return string.Empty;
    }

    public List<string> GetCleanLyricLines()
    {
        var list = new List<string>();
        foreach (var l in _lines)
        {
            string t = l.Text?.Trim() ?? "";
            if (!string.IsNullOrWhiteSpace(t))
                list.Add(t);
        }
        return list;
    }

    public List<(string Text, bool IsActive)> GetFeaturedLyricEntries(int maxLines = 3)
    {
        var result = new List<(string Text, bool IsActive)>();
        if (_lines.Count == 0) return result;

        static bool IsCreditLine(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return true;
            string t = s.Trim();
            string[] prefixes = { "作词", "作曲", "编曲", "制作人", "混音", "母带", "录音", "监制", "出品", "OP:", "SP:", "Lyricist", "Composer", "Arranger", "Producer" };
            foreach (var p in prefixes)
            {
                if (t.StartsWith(p, StringComparison.OrdinalIgnoreCase) && (t.Contains(':') || t.Contains('：')))
                    return true;
            }
            return false;
        }

        // If actively synced on a real lyric line, build a 3-line window around _activeIndex
        if (_activeIndex >= 0 && _activeIndex < _lines.Count && !IsCreditLine(_lines[_activeIndex].Text))
        {
            int start = Math.Max(0, _activeIndex - 1);
            for (int i = start; i < _lines.Count && result.Count < maxLines; i++)
            {
                string txt = _lines[i].Text?.Trim() ?? "";
                if (!string.IsNullOrWhiteSpace(txt) && !IsCreditLine(txt))
                {
                    result.Add((txt, i == _activeIndex));
                }
            }
            if (result.Count > 0) return result;
        }

        // Otherwise pick 3 representative featured lines from the heart of the song (~1/3 in)
        var clean = new List<string>();
        foreach (var l in _lines)
        {
            string txt = l.Text?.Trim() ?? "";
            if (!string.IsNullOrWhiteSpace(txt) && !IsCreditLine(txt))
                clean.Add(txt);
        }
        if (clean.Count == 0) return result;

        int anchor = Math.Clamp(clean.Count / 3, 0, Math.Max(0, clean.Count - maxLines));
        for (int i = anchor; i < clean.Count && result.Count < maxLines; i++)
        {
            result.Add((clean[i], result.Count == 0));
        }
        return result;
    }

    public void ApplyStyleOptions(string fontFamily, string colorTheme, string scrollAnim, string activeAnim)
    {
        if (!string.IsNullOrWhiteSpace(fontFamily)) _fontFamilyName = fontFamily;
        if (!string.IsNullOrWhiteSpace(colorTheme)) _colorTheme = colorTheme;
        if (!string.IsNullOrWhiteSpace(scrollAnim)) _scrollAnimMode = scrollAnim;
        if (!string.IsNullOrWhiteSpace(activeAnim)) _activeAnimMode = activeAnim;

        var ff = new FontFamily(_fontFamilyName);
        foreach (var slot in _slots)
        {
            slot.Block.FontFamily = ff;
        }
        if (EmptyLyricsText != null)
        {
            EmptyLyricsText.FontFamily = ff;
        }
        if (_lines.Count > 0)
        {
            int center = _manualScrollPaused ? _viewCenterIndex : _activeIndex;
            RenderFixedWindow(Math.Max(0, center), stepDirection: 0);
        }
    }

    public void UpdateAdaptiveTextPalette(bool isLightCover, Color primary, Color secondary)
    {
        _isLightCover = isLightCover;
        _adaptivePrimaryColor = primary;
        _adaptiveSecondaryColor = secondary;
        if (EmptyLyricsText != null)
        {
            EmptyLyricsText.Foreground = new SolidColorBrush(secondary);
        }
        if (_lines.Count > 0)
        {
            int center = _manualScrollPaused ? _viewCenterIndex : _activeIndex;
            RenderFixedWindow(Math.Max(0, center), stepDirection: 0);
        }
    }

    public void UpdateDynamicAccentColor(Color accent)
    {
        _dynamicAccentColor = Color.FromArgb(
            255,
            (byte)Math.Min(255, accent.R + 70),
            (byte)Math.Min(255, accent.G + 70),
            (byte)Math.Min(255, accent.B + 70));
        if (_colorTheme == "dynamic" && _lines.Count > 0)
        {
            int center = _manualScrollPaused ? _viewCenterIndex : _activeIndex;
            RenderFixedWindow(Math.Max(0, center), stepDirection: 0);
        }
    }

    private Color ResolveActiveColor() => _colorTheme switch
    {
        "dynamic" => _isLightCover ? _adaptivePrimaryColor : _dynamicAccentColor,
        "gold" => Color.FromArgb(255, 253, 230, 138),
        "cyan" => Color.FromArgb(255, 186, 230, 253),
        "sakura" => Color.FromArgb(255, 245, 208, 254),
        "mint" => Color.FromArgb(255, 167, 243, 208),
        _ => _isLightCover ? _adaptivePrimaryColor : Colors.White,
    };

    private Color ResolveInactiveColor() => _colorTheme switch
    {
        "gold" => Color.FromArgb(230, 254, 243, 199),
        "cyan" => Color.FromArgb(230, 224, 242, 254),
        "sakura" => Color.FromArgb(230, 250, 232, 255),
        "mint" => Color.FromArgb(230, 209, 250, 229),
        _ => _isLightCover ? _adaptiveSecondaryColor : Color.FromArgb(235, 255, 255, 255),
    };

    public void SetResponsiveScale(double scale)
    {
        double clamped = Math.Clamp(scale, 0.75, 1.20);
        if (Math.Abs(clamped - _responsiveScale) < 0.02) return;
        _responsiveScale = clamped;
        if (_lines.Count > 0)
        {
            int center = _manualScrollPaused ? _viewCenterIndex : _activeIndex;
            RenderFixedWindow(Math.Max(0, center), stepDirection: 0);
        }
    }

    public async void LoadForTrack(string title, string artist, bool convertToSimplified = true)
    {
        string key = $"{title.Trim()}|{artist.Trim()}";
        if (string.IsNullOrWhiteSpace(title) || key == _currentTrackKey) return;
        _currentTrackKey = key;

        _lines.Clear();
        _activeIndex = -1;
        _viewCenterIndex = -1;
        _lastPositionMs = 0;
        _manualScrollPaused = false;
        ManualScrollStateChanged?.Invoke(false);
        foreach (var slot in _slots)
        {
            slot.Block.Text = string.Empty;
            slot.Button.Opacity = 0;
            slot.Button.IsHitTestVisible = false;
        }
        EmptyLyricsText.Text = "正在匹配歌词...";
        EmptyLyricsText.Visibility = Visibility.Visible;

        string json = await Task.Run(() =>
            NativeCore.ConsumeUtf8(NativeCore.spinora_l1_fetch_lyrics_json(title, artist)));

        if (key != _currentTrackKey) return;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("lines", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in arr.EnumerateArray())
                {
                    long timeMs = el.TryGetProperty("time_ms", out var tSnake) ? tSnake.GetInt64()
                                : (el.TryGetProperty("timeMs", out var tCamel) ? tCamel.GetInt64() : 0);
                    string text = el.TryGetProperty("text", out var tx) ? tx.GetString() ?? "" : "";
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        _lines.Add(new LyricLine { TimeMs = timeMs, Text = text });
                    }
                }
            }
        }
        catch
        {
            EmptyLyricsText.Text = "歌词解析失败";
            return;
        }

        if (_lines.Count == 0)
        {
            EmptyLyricsText.Text = "纯音乐 / 暂无歌词";
            return;
        }

        EmptyLyricsText.Visibility = Visibility.Collapsed;
        _activeIndex = -1;
        if (_lastPositionMs > 0)
        {
            UpdatePosition(_lastPositionMs);
        }
        else
        {
            _activeIndex = 0;
            RenderFixedWindow(0, stepDirection: 0);
        }
    }

    public void UpdatePosition(long positionMs)
    {
        _lastPositionMs = positionMs;
        if (_lines.Count == 0) return;

        int nextIdx = -1;
        for (int i = 0; i < _lines.Count; i++)
        {
            if (_lines[i].TimeMs <= positionMs + 80)
            {
                nextIdx = i;
            }
            else
            {
                break;
            }
        }
        if (nextIdx < 0) nextIdx = 0;
        if (nextIdx == _activeIndex) return;

        int dir = _activeIndex >= 0 ? Math.Sign(nextIdx - _activeIndex) : 1;
        _activeIndex = nextIdx;
        if (!_manualScrollPaused)
        {
            RenderFixedWindow(nextIdx, stepDirection: dir);
        }
    }

    private void RenderFixedWindow(int centerIdx, int stepDirection)
    {
        _viewCenterIndex = centerIdx;
        for (int s = 0; s < _slots.Count; s++)
        {
            var slot = _slots[s];
            int lineIdx = centerIdx + slot.Offset;
            if (lineIdx >= 0 && lineIdx < _lines.Count)
            {
                slot.Block.Text = _lines[lineIdx].Text;
                slot.TargetMs = _lines[lineIdx].TimeMs;
                slot.Button.IsHitTestVisible = true;
            }
            else
            {
                slot.Block.Text = string.Empty;
                slot.TargetMs = 0;
                slot.Button.IsHitTestVisible = false;
            }
            ApplySlotVisual(slot, animateTransition: true, stepDirection: stepDirection);
        }
    }

    private void AnimateSlotTextSlide(LyricSlot slot, int stepDirection)
    {
        if (stepDirection == 0 || string.IsNullOrEmpty(slot.Block.Text) || _scrollAnimMode == "snappy") return;
        try
        {
            var textVisual = ElementCompositionPreview.GetElementVisual(slot.Block);
            var comp = textVisual.Compositor;
            float startY = stepDirection > 0 ? 14f : -14f;
            if (_scrollAnimMode == "spring")
            {
                var spring = comp.CreateSpringScalarAnimation();
                spring.InitialValue = startY;
                spring.FinalValue = 0f;
                spring.DampingRatio = 0.70f;
                spring.Period = TimeSpan.FromMilliseconds(56);
                textVisual.StartAnimation("Offset.Y", spring);
            }
            else if (_scrollAnimMode == "float")
            {
                var kf = comp.CreateScalarKeyFrameAnimation();
                kf.Duration = TimeSpan.FromMilliseconds(420);
                kf.InsertKeyFrame(0.0f, startY * 1.25f);
                kf.InsertKeyFrame(1.0f, 0.0f);
                textVisual.StartAnimation("Offset.Y", kf);
            }
            else
            {
                var kf = comp.CreateScalarKeyFrameAnimation();
                kf.Duration = TimeSpan.FromMilliseconds(240);
                kf.InsertKeyFrame(0.0f, startY);
                kf.InsertKeyFrame(1.0f, 0.0f);
                textVisual.StartAnimation("Offset.Y", kf);
            }
        }
        catch { }
    }

    private static void AttachBlurVisual(LyricSlot slot, Border overlay)
    {
        overlay.Loaded += (_, _) =>
        {
            if (slot.BlurProps != null) return;
            try
            {
                var hostVisual = ElementCompositionPreview.GetElementVisual(overlay);
                var compositor = hostVisual.Compositor;
                var blurEffect = new GaussianBlurEffect
                {
                    Name = "Blur",
                    BlurAmount = 0.0f,
                    BorderMode = EffectBorderMode.Soft,
                    Source = new CompositionEffectSourceParameter("backdrop"),
                };
                var factory = compositor.CreateEffectFactory(blurEffect, new[] { "Blur.BlurAmount" });
                var brush = factory.CreateBrush();
                brush.SetSourceParameter("backdrop", compositor.CreateBackdropBrush());

                var sprite = compositor.CreateSpriteVisual();
                sprite.Brush = brush;
                sprite.RelativeSizeAdjustment = Vector2.One;
                ElementCompositionPreview.SetElementChildVisual(overlay, sprite);
                slot.BlurProps = brush.Properties;
            }
            catch { }
        };
    }

    private void ApplySlotVisual(LyricSlot slot, bool animateTransition, int stepDirection = 0)
    {
        int dist = Math.Abs(slot.Offset);
        bool hasText = !string.IsNullOrEmpty(slot.Block.Text);

        float targetScale;
        float targetOpacity;
        float targetBlur;
        double fontSize;
        Windows.UI.Text.FontWeight weight;

        if (dist == 0)
        {
            targetScale = _activeAnimMode == "pop" ? 1.03f : (_activeAnimMode == "calm" ? 1.00f : 1.02f);
            targetOpacity = hasText ? 1.0f : 0.0f;
            targetBlur = 0.0f;
            fontSize = 25.5;
            weight = FontWeights.Bold;
        }
        else if (dist == 1)
        {
            targetScale = 0.99f;
            targetOpacity = hasText ? 0.72f : 0.0f;
            targetBlur = 1.2f;
            fontSize = 23.0;
            weight = FontWeights.SemiBold;
        }
        else if (dist == 2)
        {
            targetScale = 0.96f;
            targetOpacity = hasText ? 0.46f : 0.0f;
            targetBlur = 2.4f;
            fontSize = 21.5;
            weight = FontWeights.SemiBold;
        }
        else if (dist == 3)
        {
            targetScale = 0.93f;
            targetOpacity = hasText ? 0.25f : 0.0f;
            targetBlur = 3.8f;
            fontSize = 20.0;
            weight = FontWeights.Normal;
        }
        else
        {
            targetScale = 0.90f;
            targetOpacity = hasText ? 0.11f : 0.0f;
            targetBlur = 5.2f;
            fontSize = 18.8;
            weight = FontWeights.Normal;
        }

        slot.Block.FontSize = Math.Round(fontSize * _responsiveScale, 1);
        slot.Block.FontWeight = weight;
        slot.Block.Foreground = new SolidColorBrush(dist == 0 ? ResolveActiveColor() : ResolveInactiveColor());

        // HDR Optical Luminance Halo on the active lyric line (masked to exact glyph alpha)
        if (dist == 0 && hasText)
        {
            try
            {
                if (slot.HdrGlowShadow == null)
                {
                    var blkVis = ElementCompositionPreview.GetElementVisual(slot.Block);
                    var comp = blkVis.Compositor;
                    var shadow = comp.CreateDropShadow();
                    shadow.Mask = slot.Block.GetAlphaMask();
                    shadow.Offset = Vector3.Zero;
                    var sprite = comp.CreateSpriteVisual();
                    sprite.Shadow = shadow;
                    sprite.RelativeSizeAdjustment = Vector2.One;
                    ElementCompositionPreview.SetElementChildVisual(slot.Block, sprite);
                    slot.HdrGlowShadow = shadow;
                }
                slot.HdrGlowShadow.Color = _isLightCover
                    ? Color.FromArgb(52, 0, 0, 0)
                    : Color.FromArgb(148, 255, 255, 255);
                slot.HdrGlowShadow.BlurRadius = _isLightCover ? 8f : 18f;
                slot.HdrGlowShadow.Opacity = 1.0f;
            }
            catch { }
        }
        else if (slot.HdrGlowShadow != null)
        {
            slot.HdrGlowShadow.Opacity = 0.0f;
        }

        if (slot.BlurProps != null)
        {
            slot.BlurProps.InsertScalar("Blur.BlurAmount", targetBlur);
        }

        var visual = ElementCompositionPreview.GetElementVisual(slot.Button);
        var compositor = visual.Compositor;
        visual.CenterPoint = new Vector3(0f, 18f, 0f);

        if (!animateTransition)
        {
            visual.Scale = new Vector3(targetScale, targetScale, 1.0f);
            visual.Opacity = targetOpacity;
            return;
        }

        AnimateSlotTextSlide(slot, stepDirection);

        if (dist == 0 && _activeAnimMode == "pop")
        {
            var scaleAnim = compositor.CreateSpringVector3Animation();
            scaleAnim.Target = "Scale";
            scaleAnim.DampingRatio = 0.62f;
            scaleAnim.Period = TimeSpan.FromMilliseconds(58);
            scaleAnim.FinalValue = new Vector3(targetScale, targetScale, 1.0f);
            visual.StartAnimation("Scale", scaleAnim);
        }
        else
        {
            var scaleAnim = compositor.CreateVector3KeyFrameAnimation();
            scaleAnim.Duration = TimeSpan.FromMilliseconds(_activeAnimMode == "calm" ? 180 : 260);
            scaleAnim.InsertKeyFrame(1.0f, new Vector3(targetScale, targetScale, 1.0f));
            visual.StartAnimation("Scale", scaleAnim);
        }

        var opacityAnim = compositor.CreateScalarKeyFrameAnimation();
        if (dist == 0 && _activeAnimMode == "glow" && hasText)
        {
            opacityAnim.Duration = TimeSpan.FromMilliseconds(520);
            opacityAnim.InsertKeyFrame(0.0f, 0.72f);
            opacityAnim.InsertKeyFrame(0.5f, 1.0f);
            opacityAnim.InsertKeyFrame(1.0f, 0.96f);
        }
        else if (dist == 0 && _activeAnimMode == "sweep" && hasText)
        {
            opacityAnim.Duration = TimeSpan.FromMilliseconds(360);
            opacityAnim.InsertKeyFrame(0.0f, 0.45f);
            opacityAnim.InsertKeyFrame(1.0f, 1.0f);
        }
        else
        {
            opacityAnim.Duration = TimeSpan.FromMilliseconds(220);
            opacityAnim.InsertKeyFrame(1.0f, targetOpacity);
        }
        visual.StartAnimation("Opacity", opacityAnim);
    }
}
