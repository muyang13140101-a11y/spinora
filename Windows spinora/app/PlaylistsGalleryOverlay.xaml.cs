using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using System.Numerics;
using System.Text.Json;
using Windows.UI;

namespace SpinoraNative;

public sealed partial class PlaylistsGalleryOverlay : UserControl
{
    private List<LocalPlaylist> _playlists = new();
    private int _selectedIndex;
    private ImageSource? _currentCover;
    private AlbumColorPalette _currentPalette = ColorExtractor.DefaultPalette;
    private ItemsControl? _boxesHost;
    private StackPanel? _smtcPillsPanel;
    private double _boxScale = 1.0;

    public event Action? BackRequested;
    public event Action<string>? PreferredAppSelected;

    public PlaylistsGalleryOverlay()
    {
        InitializeComponent();
        SizeChanged += OnOverlaySizeChanged;

        if (Content is FrameworkElement root)
        {
            OverlayRoot ??= root.FindName(nameof(OverlayRoot)) as Grid ?? root as Grid;
            _boxesHost = root.FindName("BoxesHost") as ItemsControl;
            _smtcPillsPanel = root.FindName("SmtcPillsPanel") as StackPanel;
            PlaylistTracksList ??= root.FindName(nameof(PlaylistTracksList)) as ListView;
            DrawerCoverImage ??= root.FindName(nameof(DrawerCoverImage)) as Image;
            DrawerTitleText ??= root.FindName(nameof(DrawerTitleText)) as TextBlock;
            DrawerOwnerText ??= root.FindName(nameof(DrawerOwnerText)) as TextBlock;
            PlaylistCountBadge ??= root.FindName(nameof(PlaylistCountBadge)) as TextBlock;
            NewPlaylistNameBox ??= root.FindName(nameof(NewPlaylistNameBox)) as TextBox;
            PlaylistStatusText ??= root.FindName(nameof(PlaylistStatusText)) as TextBlock;

            if (root.FindName("BtnBackToStage") is Button bBack) bBack.Click += (_, _) => BackRequested?.Invoke();
            if (root.FindName("BtnCreatePlaylist") is Button bCreate) bCreate.Click += CreatePlaylist_Click;
            if (root.FindName("BtnRefreshAll") is Button bRef) bRef.Click += (_, _) => Reload();
            if (root.FindName("BtnExportBackup") is Button bExp) bExp.Click += ExportBackup_Click;
            if (root.FindName("BtnRemoveSelectedTrack") is Button bRem) bRem.Click += RemoveTrack_Click;
            if (root.FindName("BtnDrawerGlassPlay") is Button bPlay)
            {
                bPlay.Click += (_, _) =>
                {
                    _ = Task.Run(() => NativeCore.ConsumeUtf8(NativeCore.spinora_l1_smtc_query_json("toggle", (string?)null)));
                    if (PlaylistStatusText != null) PlaylistStatusText.Text = "已向当前活跃播放器发送播放/暂停指令";
                };
            }
        }

        if (PlaylistTracksList != null)
        {
            PlaylistTracksList.SelectionChanged += (_, _) =>
            {
                if (Content is FrameworkElement r && r.FindName("BtnRemoveSelectedTrack") is Button bRem)
                {
                    bRem.Visibility = PlaylistTracksList.SelectedIndex >= 0 ? Visibility.Visible : Visibility.Collapsed;
                }
            };
        }
    }

    public void UpdateVisualTheme(ImageSource? currentCover, AlbumColorPalette palette)
    {
        _currentCover = currentCover;
        _currentPalette = palette;
        if (DrawerCoverImage != null && currentCover != null)
        {
            DrawerCoverImage.Source = currentCover;
        }
        if (Visibility == Visibility.Visible)
        {
            RenderBoxes();
        }
    }

    private void OnOverlaySizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateResponsiveLayout(e.NewSize.Width, e.NewSize.Height);
    }

    public void UpdateResponsiveLayout(double w, double h)
    {
        if (w <= 0 || h <= 0 || OverlayRoot == null) return;

        double padX = Math.Clamp(w * 0.02, 12.0, 28.0);
        double padY = Math.Clamp(h * 0.02, 10.0, 20.0);
        OverlayRoot.Padding = new Thickness(padX, padY, padX, Math.Max(14.0, padY));

        bool stacked = w < 860;
        if (stacked)
        {
            if (LeftColDef != null) LeftColDef.Width = new GridLength(1, GridUnitType.Star);
            if (DividerColDef != null) DividerColDef.Width = new GridLength(0);
            if (RightColDef != null)
            {
                RightColDef.MinWidth = 0;
                RightColDef.Width = new GridLength(0);
            }
            if (StackedBottomRowDef != null) StackedBottomRowDef.Height = new GridLength(Math.Clamp(h * 0.42, 200.0, 320.0));
            if (CenterDivider != null) CenterDivider.Visibility = Visibility.Collapsed;
            if (LeftGalleryPanel != null)
            {
                Grid.SetColumn(LeftGalleryPanel, 0);
                Grid.SetRow(LeftGalleryPanel, 0);
                LeftGalleryPanel.Margin = new Thickness(0, 0, 0, 10);
            }
            if (RightDrawerPanel != null)
            {
                Grid.SetColumn(RightDrawerPanel, 0);
                Grid.SetRow(RightDrawerPanel, 1);
                RightDrawerPanel.Margin = new Thickness(0, 6, 0, 0);
            }
        }
        else
        {
            if (LeftColDef != null) LeftColDef.Width = new GridLength(2.05, GridUnitType.Star);
            if (DividerColDef != null) DividerColDef.Width = new GridLength(1);
            if (RightColDef != null)
            {
                RightColDef.MinWidth = Math.Clamp(w * 0.26, 280.0, 380.0);
                RightColDef.Width = new GridLength(1, GridUnitType.Star);
            }
            if (StackedBottomRowDef != null) StackedBottomRowDef.Height = new GridLength(0);
            if (CenterDivider != null) CenterDivider.Visibility = Visibility.Visible;
            if (LeftGalleryPanel != null)
            {
                Grid.SetColumn(LeftGalleryPanel, 0);
                Grid.SetRow(LeftGalleryPanel, 0);
                LeftGalleryPanel.Margin = new Thickness(0, 0, Math.Clamp(w * 0.015, 12.0, 22.0), 0);
            }
            if (RightDrawerPanel != null)
            {
                Grid.SetColumn(RightDrawerPanel, 2);
                Grid.SetRow(RightDrawerPanel, 0);
                RightDrawerPanel.Margin = new Thickness(Math.Clamp(w * 0.015, 12.0, 22.0), 4, 0, 0);
            }
        }

        double leftAreaW = stacked ? (w - padX * 2) : (w * 0.65);
        bool wrapBottomBar = leftAreaW < 680;
        if (BottomActionsColDef != null) BottomActionsColDef.Width = wrapBottomBar ? new GridLength(0) : GridLength.Auto;
        if (SmtcScroll != null)
        {
            Grid.SetColumn(SmtcScroll, 0);
            Grid.SetColumnSpan(SmtcScroll, wrapBottomBar ? 2 : 1);
            Grid.SetRow(SmtcScroll, 0);
        }
        if (BottomActionsStack != null)
        {
            Grid.SetColumn(BottomActionsStack, wrapBottomBar ? 0 : 1);
            Grid.SetColumnSpan(BottomActionsStack, wrapBottomBar ? 2 : 1);
            Grid.SetRow(BottomActionsStack, wrapBottomBar ? 1 : 0);
            BottomActionsStack.HorizontalAlignment = wrapBottomBar ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        }
        if (NewPlaylistNameBox != null)
        {
            NewPlaylistNameBox.Width = Math.Clamp(leftAreaW * 0.22, 108.0, 160.0);
        }

        double coverSize = Math.Clamp(Math.Min(w, h) * 0.13, 72.0, 112.0);
        if (DrawerCoverBorder != null)
        {
            DrawerCoverBorder.Width = coverSize;
            DrawerCoverBorder.Height = coverSize;
        }
        if (DrawerTitleText != null) DrawerTitleText.FontSize = Math.Clamp(w / 72.0, 15.0, 20.0);
        if (DrawerOwnerText != null) DrawerOwnerText.FontSize = Math.Clamp(w / 108.0, 11.0, 13.0);

        double newScale = Math.Clamp(w / 1280.0, 0.72, 1.15);
        if (Math.Abs(newScale - _boxScale) >= 0.05)
        {
            _boxScale = newScale;
            if (Visibility == Visibility.Visible && _playlists.Count > 0)
            {
                RenderBoxes();
            }
        }
    }

    public void Reload()
    {
        _playlists = LocalPlaylistStore.LoadAll();
        if (_selectedIndex < 0 || _selectedIndex >= _playlists.Count)
        {
            _selectedIndex = 0;
        }
        if (PlaylistCountBadge != null)
        {
            PlaylistCountBadge.Text = $"{_playlists.Count} 个立体收藏盒";
        }
        RenderBoxes();
        RenderDrawer();
        _ = LoadSmtcSourcesAsync();
    }

    private async Task LoadSmtcSourcesAsync()
    {
        if (_smtcPillsPanel == null) return;
        string json = await Task.Run(() => NativeCore.ConsumeUtf8(NativeCore.spinora_l1_smtc_list_sessions_json()));
        if (_smtcPillsPanel == null) return;
        _smtcPillsPanel.Children.Clear();
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                string appName = el.TryGetProperty("appName", out var n) ? n.GetString() ?? "未知" : "未知";
                string appKey = el.TryGetProperty("appKey", out var k) ? k.GetString() ?? "" : "";
                string title = el.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
                bool playing = el.TryGetProperty("isPlaying", out var p) && p.GetBoolean();
                string label = string.IsNullOrWhiteSpace(title)
                    ? $"{(playing ? "▶ " : "")}{appName}"
                    : $"{(playing ? "▶ " : "")}{appName} · {title}";

                var pill = new Button
                {
                    Content = label,
                    Tag = appKey,
                    Height = 30,
                    Padding = new Thickness(12, 0, 12, 0),
                    CornerRadius = new CornerRadius(15),
                    Background = new SolidColorBrush(Color.FromArgb(playing ? (byte)70 : (byte)32, 255, 255, 255)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)),
                    BorderThickness = new Thickness(1),
                    Foreground = new SolidColorBrush(Colors.White),
                    FontSize = 11.5,
                };
                pill.Click += (_, _) =>
                {
                    PreferredAppSelected?.Invoke(appKey);
                    if (PlaylistStatusText != null) PlaylistStatusText.Text = $"已切换优先监听音源：{appName}";
                };
                _smtcPillsPanel.Children.Add(pill);
            }
            if (_smtcPillsPanel.Children.Count == 0)
            {
                _smtcPillsPanel.Children.Add(new TextBlock
                {
                    Text = "暂无活跃音源（请播放 Spotify / Apple Music / 网易云 / QQ 音乐）",
                    FontSize = 11.5,
                    Foreground = new SolidColorBrush(Color.FromArgb(180, 255, 255, 255)),
                    VerticalAlignment = VerticalAlignment.Center,
                });
            }
        }
        catch { }
    }

    private void RenderBoxes()
    {
        if (_boxesHost == null) return;
        _boxesHost.Items.Clear();
        for (int i = 0; i < _playlists.Count; i++)
        {
            _boxesHost.Items.Add(Build3dPlaylistBoxCard(i, _playlists[i], i == _selectedIndex));
        }
    }

    /// <summary>
    /// 1:1 native WinUI 3 port of `.pl-box-card` -> `.pl-3d-scene` -> `.pl-3d-box`
    /// with 3D PlaneProjection, peeking rainbow CD disc, spine, acrylic diagonal glare,
    /// left crease, and right thumb notch.
    /// </summary>
    private UIElement Build3dPlaylistBoxCard(int index, LocalPlaylist pl, bool isSelected)
    {
        var primary = _currentPalette.Primary;
        var accent = _currentPalette.Accent;
        var backColor = Color.FromArgb(215, (byte)(primary.R * 0.35 + 18), (byte)(primary.G * 0.35 + 22), (byte)(primary.B * 0.35 + 32));
        var borderCol = Color.FromArgb(isSelected ? (byte)210 : (byte)95, accent.R, accent.G, accent.B);

        var rootStack = new StackPanel
        {
            Width = Math.Round(200.0 * _boxScale),
            Spacing = Math.Round(10.0 * _boxScale),
            HorizontalAlignment = HorizontalAlignment.Center,
        };

        // 3D Scene Container
        var sceneGrid = new Grid
        {
            Width = Math.Round(176.0 * _boxScale),
            Height = Math.Round(166.0 * _boxScale),
            HorizontalAlignment = HorizontalAlignment.Center,
            RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5),
            RenderTransform = new ScaleTransform { ScaleX = _boxScale, ScaleY = _boxScale },
        };

        // Soft bottom glow ellipse
        var glow = new Ellipse
        {
            Width = 130,
            Height = 18,
            VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, -4),
            Opacity = isSelected ? 0.65 : 0.25,
            Fill = new SolidColorBrush(Color.FromArgb(140, accent.R, accent.G, accent.B)),
        };
        sceneGrid.Children.Add(glow);

        // 1. Peeking CD Disc on the right (`.pl-box-disc` with concentric grooves, rainbow sheen, and center hole)
        var discTranslate = new TranslateTransform { X = isSelected ? 26 : 6 };
        var discRotate = new RotateTransform { Angle = isSelected ? 36 : 0 };
        var discTransformGroup = new TransformGroup();
        discTransformGroup.Children.Add(discRotate);
        discTransformGroup.Children.Add(discTranslate);

        var discGrid = new Grid
        {
            Width = 142,
            Height = 142,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 2, 0),
            RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5),
            RenderTransform = discTransformGroup,
        };
        var discBase = new Border
        {
            CornerRadius = new CornerRadius(71),
            BorderBrush = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Background = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(1, 1),
                GradientStops =
                {
                    new GradientStop { Color = Color.FromArgb(255, 210, 218, 232), Offset = 0.0 },
                    new GradientStop { Color = Color.FromArgb(255, 162, 178, 210), Offset = 0.45 },
                    new GradientStop { Color = Color.FromArgb(255, 218, 170, 224), Offset = 0.75 },
                    new GradientStop { Color = Color.FromArgb(255, 180, 210, 235), Offset = 1.0 },
                },
            },
        };
        if (_currentCover != null)
        {
            discBase.Background = new ImageBrush { ImageSource = _currentCover, Stretch = Stretch.UniformToFill, Opacity = 0.92 };
        }
        discGrid.Children.Add(discBase);

        // Holographic rainbow sheen ring overlay
        discGrid.Children.Add(new Ellipse
        {
            Width = 140,
            Height = 140,
            Opacity = 0.34,
            Fill = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(1, 1),
                GradientStops =
                {
                    new GradientStop { Color = Color.FromArgb(140, 255, 110, 170), Offset = 0.0 },
                    new GradientStop { Color = Color.FromArgb(140, 90, 220, 255), Offset = 0.5 },
                    new GradientStop { Color = Color.FromArgb(140, 170, 120, 255), Offset = 1.0 },
                },
            },
        });
        // Center transparent spindle hole (`.pl-disc-hole`)
        discGrid.Children.Add(new Ellipse
        {
            Width = 22,
            Height = 22,
            Fill = new SolidColorBrush(Color.FromArgb(220, 14, 16, 26)),
            Stroke = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)),
            StrokeThickness = 1.5,
        });
        sceneGrid.Children.Add(discGrid);

        // 2. 3D Tilted Sleeve Box (`.pl-3d-box` with PlaneProjection)
        var boxProjection = new PlaneProjection
        {
            RotationY = isSelected ? -10 : -20,
            RotationX = isSelected ? 4 : 8,
        };
        var boxHost = new Grid
        {
            Width = 148,
            Height = 148,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0),
            Projection = boxProjection,
        };

        // Back tinted plate
        boxHost.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(backColor),
            BorderBrush = new SolidColorBrush(borderCol),
            BorderThickness = new Thickness(isSelected ? 1.6 : 1.0),
        });

        // Left 3D Spine Strip
        boxHost.Children.Add(new Border
        {
            Width = 14,
            HorizontalAlignment = HorizontalAlignment.Left,
            CornerRadius = new CornerRadius(6, 0, 0, 6),
            Background = new SolidColorBrush(Color.FromArgb(210, primary.R, primary.G, primary.B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)),
            BorderThickness = new Thickness(0, 0, 1, 0),
        });

        // Front Sleeve Cover (`pl-box-front`)
        var frontGrid = new Grid
        {
            Margin = new Thickness(12, 0, 0, 0),
            CornerRadius = new CornerRadius(3, 10, 10, 3),
            Background = new SolidColorBrush(Color.FromArgb(255, 28, 34, 54)),
        };
        if (_currentCover != null)
        {
            frontGrid.Children.Add(new Image { Source = _currentCover, Stretch = Stretch.UniformToFill });
        }
        else
        {
            frontGrid.Children.Add(new FontIcon { Glyph = "\uE8FD", FontSize = 36, Foreground = new SolidColorBrush(Color.FromArgb(180, 255, 255, 255)) });
        }
        // Acrylic diagonal specular sheen
        frontGrid.Children.Add(new Border
        {
            Background = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(1, 1),
                GradientStops =
                {
                    new GradientStop { Color = Color.FromArgb(90, 255, 255, 255), Offset = 0.0 },
                    new GradientStop { Color = Color.FromArgb(18, 255, 255, 255), Offset = 0.36 },
                    new GradientStop { Color = Color.FromArgb(0, 255, 255, 255), Offset = 0.55 },
                },
            },
        });
        // Right-edge semicircular thumb notch (`.pl-box-thumb-notch`)
        frontGrid.Children.Add(new Border
        {
            Width = 12,
            Height = 40,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(20, 0, 0, 20),
            Background = new SolidColorBrush(Color.FromArgb(165, 10, 12, 18)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)),
            BorderThickness = new Thickness(1, 0, 0, 0),
        });
        boxHost.Children.Add(frontGrid);
        sceneGrid.Children.Add(boxHost);
        rootStack.Children.Add(sceneGrid);

        // Title & Subtitle
        rootStack.Children.Add(new TextBlock
        {
            Text = pl.Name,
            FontSize = 14,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Colors.White),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        rootStack.Children.Add(new TextBlock
        {
            Text = $"{pl.Tracks.Count} 首收藏曲目",
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromArgb(170, 255, 255, 255)),
            HorizontalAlignment = HorizontalAlignment.Center,
        });

        var hitButton = new Button
        {
            Content = rootStack,
            Padding = new Thickness(8, 10, 8, 8),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(18),
        };
        hitButton.PointerEntered += (_, _) =>
        {
            discTranslate.X = 32;
            discRotate.Angle = 42;
            boxProjection.RotationY = -8;
            boxProjection.RotationX = 4;
            glow.Opacity = 0.80;
            SpringHelper.AnimateScale(hitButton, 1.03f, 0.70f, 52, new Vector3(100f, 110f, 0f));
        };
        hitButton.PointerExited += (_, _) =>
        {
            discTranslate.X = isSelected ? 26 : 6;
            discRotate.Angle = isSelected ? 36 : 0;
            boxProjection.RotationY = isSelected ? -10 : -20;
            boxProjection.RotationX = isSelected ? 4 : 8;
            glow.Opacity = isSelected ? 0.65 : 0.25;
            SpringHelper.AnimateScale(hitButton, 1.0f, 0.70f, 52, new Vector3(100f, 110f, 0f));
        };
        hitButton.Click += (_, _) =>
        {
            _selectedIndex = index;
            RenderBoxes();
            RenderDrawer();
        };

        return hitButton;
    }

    private void RenderDrawer()
    {
        if (_selectedIndex < 0 || _selectedIndex >= _playlists.Count) return;
        var pl = _playlists[_selectedIndex];
        if (DrawerTitleText != null) DrawerTitleText.Text = pl.Name;
        if (DrawerOwnerText != null) DrawerOwnerText.Text = $"Spinora 个人收藏 · {pl.Tracks.Count} 首";
        if (PlaylistTracksList != null)
        {
            PlaylistTracksList.Items.Clear();
            foreach (var t in pl.Tracks)
            {
                PlaylistTracksList.Items.Add(new ListViewItem { Content = t, FontSize = 13 });
            }
        }
        if (Content is FrameworkElement r && r.FindName("BtnRemoveSelectedTrack") is Button bRem)
        {
            bRem.Visibility = Visibility.Collapsed;
        }
    }

    private void CreatePlaylist_Click(object sender, RoutedEventArgs e)
    {
        string name = NewPlaylistNameBox?.Text.Trim() ?? "";
        if (string.IsNullOrEmpty(name)) return;
        LocalPlaylistStore.CreatePlaylist(name);
        if (NewPlaylistNameBox != null) NewPlaylistNameBox.Text = string.Empty;
        if (PlaylistStatusText != null) PlaylistStatusText.Text = $"已创建 3D 收藏盒：《{name}》";
        Reload();
    }

    private void RemoveTrack_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedIndex < 0 || _selectedIndex >= _playlists.Count) return;
        if (PlaylistTracksList == null || PlaylistTracksList.SelectedIndex < 0) return;
        var pl = _playlists[_selectedIndex];
        int idx = PlaylistTracksList.SelectedIndex;
        if (idx >= 0 && idx < pl.Tracks.Count)
        {
            string removed = pl.Tracks[idx];
            LocalPlaylistStore.RemoveTrack(pl.Name, removed);
            if (PlaylistStatusText != null) PlaylistStatusText.Text = $"已从《{pl.Name}》移除：{removed}";
            Reload();
        }
    }

    private void ExportBackup_Click(object sender, RoutedEventArgs e)
    {
        string path = LocalPlaylistStore.ExportBackupToDocuments();
        if (PlaylistStatusText != null) PlaylistStatusText.Text = $"已导出备份至 {path}";
    }
}
