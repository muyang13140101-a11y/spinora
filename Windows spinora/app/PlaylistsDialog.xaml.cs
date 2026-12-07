using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json;

namespace SpinoraNative;

public sealed partial class PlaylistsDialog : ContentDialog
{
    private List<LocalPlaylist> _playlists = new();
    private int _selectedPlaylistIdx = -1;

    public event Action<string>? PreferredAppSelected;

    public PlaylistsDialog()
    {
        InitializeComponent();
        if (Content is FrameworkElement root)
        {
            SmtcSourcesList ??= root.FindName(nameof(SmtcSourcesList)) as ListView;
            PlaylistsList ??= root.FindName(nameof(PlaylistsList)) as ListView;
            PlaylistTracksList ??= root.FindName(nameof(PlaylistTracksList)) as ListView;
            SelectedPlaylistHeader ??= root.FindName(nameof(SelectedPlaylistHeader)) as TextBlock;
            NewPlaylistNameBox ??= root.FindName(nameof(NewPlaylistNameBox)) as TextBox;
            PlaylistStatusText ??= root.FindName(nameof(PlaylistStatusText)) as TextBlock;
            if (root.FindName("BtnCloseModal") is Button bClose) bClose.Click += (_, _) => Hide();
            if (root.FindName(nameof(BtnCreatePlaylist)) is Button bCreate) bCreate.Click += CreatePlaylist_Click;
            if (root.FindName(nameof(BtnExportBackup)) is Button bExp) bExp.Click += ExportBackup_Click;
            if (root.FindName(nameof(BtnRefreshPlaylists)) is Button bRef) bRef.Click += (_, _) => LoadData();
            if (root.FindName(nameof(BtnRemoveSelectedTrack)) is Button bRem) bRem.Click += RemoveTrack_Click;
        }
        if (SmtcSourcesList != null)
        {
            SmtcSourcesList.SelectionChanged += (_, _) =>
            {
                if (SmtcSourcesList.SelectedItem is ListViewItem item && item.Tag is string appKey)
                {
                    PreferredAppSelected?.Invoke(appKey);
                    if (PlaylistStatusText != null) PlaylistStatusText.Text = $"已切换优先音源：{item.Content}";
                }
            };
        }
        if (PlaylistsList != null)
        {
            PlaylistsList.SelectionChanged += (_, _) =>
            {
                _selectedPlaylistIdx = PlaylistsList.SelectedIndex;
                RenderSelectedPlaylistTracks();
            };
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
        LoadData();
    }

    private void LoadData()
    {
        if (SmtcSourcesList != null)
        {
            SmtcSourcesList.Items.Clear();
            string json = NativeCore.ConsumeUtf8(NativeCore.spinora_l1_smtc_list_sessions_json());
            try
            {
                using var doc = JsonDocument.Parse(json);
                foreach (var el in doc.RootElement.EnumerateArray())
                {
                    string appName = el.TryGetProperty("appName", out var n) ? n.GetString() ?? "未知" : "未知";
                    string appKey = el.TryGetProperty("appKey", out var k) ? k.GetString() ?? "" : "";
                    string title = el.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
                    bool playing = el.TryGetProperty("isPlaying", out var p) && p.GetBoolean();
                    SmtcSourcesList.Items.Add(new ListViewItem
                    {
                        Content = $"{(playing ? "▶ " : "")}{appName} — {title}",
                        Tag = appKey,
                    });
                }
            }
            catch { }
        }

        _playlists = LocalPlaylistStore.LoadAll();
        if (PlaylistsList != null)
        {
            PlaylistsList.Items.Clear();
            foreach (var pl in _playlists)
            {
                PlaylistsList.Items.Add(new ListViewItem
                {
                    Content = $"{pl.Name} ({pl.Tracks.Count})",
                });
            }
            if (_playlists.Count > 0)
            {
                PlaylistsList.SelectedIndex = Math.Clamp(_selectedPlaylistIdx, 0, _playlists.Count - 1);
            }
        }
    }

    private void RenderSelectedPlaylistTracks()
    {
        if (PlaylistTracksList == null) return;
        PlaylistTracksList.Items.Clear();
        if (Content is FrameworkElement r && r.FindName("BtnRemoveSelectedTrack") is Button bRem)
        {
            bRem.Visibility = Visibility.Collapsed;
        }
        if (_selectedPlaylistIdx < 0 || _selectedPlaylistIdx >= _playlists.Count)
        {
            if (SelectedPlaylistHeader != null) SelectedPlaylistHeader.Text = "选择左侧歌单查看曲目";
            return;
        }
        var pl = _playlists[_selectedPlaylistIdx];
        if (SelectedPlaylistHeader != null) SelectedPlaylistHeader.Text = $"{pl.Name} · {pl.Tracks.Count} 首";
        foreach (var track in pl.Tracks)
        {
            PlaylistTracksList.Items.Add(new ListViewItem { Content = track });
        }
    }

    private void CreatePlaylist_Click(object sender, RoutedEventArgs e)
    {
        string name = NewPlaylistNameBox?.Text.Trim() ?? "";
        if (string.IsNullOrEmpty(name)) return;
        LocalPlaylistStore.CreatePlaylist(name);
        if (NewPlaylistNameBox != null) NewPlaylistNameBox.Text = string.Empty;
        if (PlaylistStatusText != null) PlaylistStatusText.Text = $"已创建歌单：{name}";
        LoadData();
    }

    private void RemoveTrack_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedPlaylistIdx < 0 || _selectedPlaylistIdx >= _playlists.Count) return;
        if (PlaylistTracksList == null || PlaylistTracksList.SelectedIndex < 0) return;
        var pl = _playlists[_selectedPlaylistIdx];
        int trackIdx = PlaylistTracksList.SelectedIndex;
        if (trackIdx >= 0 && trackIdx < pl.Tracks.Count)
        {
            string removed = pl.Tracks[trackIdx];
            LocalPlaylistStore.RemoveTrack(pl.Name, removed);
            if (PlaylistStatusText != null) PlaylistStatusText.Text = $"已从《{pl.Name}》移除：{removed}";
            LoadData();
        }
    }

    private void ExportBackup_Click(object sender, RoutedEventArgs e)
    {
        string path = LocalPlaylistStore.ExportBackupToDocuments();
        if (PlaylistStatusText != null) PlaylistStatusText.Text = $"已导出备份至 {path}";
    }
}

internal sealed class LocalPlaylist
{
    public string Name { get; set; } = "我喜欢的音乐";
    public List<string> Tracks { get; set; } = new();
}

internal static class LocalPlaylistStore
{
    private static string StorePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpinoraNative", "playlists.json");

    public static List<LocalPlaylist> LoadAll()
    {
        try
        {
            if (File.Exists(StorePath))
            {
                var list = JsonSerializer.Deserialize<List<LocalPlaylist>>(File.ReadAllText(StorePath));
                if (list != null && list.Count > 0) return list;
            }
        }
        catch { }
        return new List<LocalPlaylist> { new LocalPlaylist { Name = "我喜欢的音乐" } };
    }

    private static void SaveAll(List<LocalPlaylist> list)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
        File.WriteAllText(StorePath, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }));
    }

    public static void CreatePlaylist(string playlistName)
    {
        var list = LoadAll();
        if (!list.Any(p => p.Name == playlistName))
        {
            list.Add(new LocalPlaylist { Name = playlistName });
            SaveAll(list);
        }
    }

    public static void AddTrack(string playlistName, string trackSummary)
    {
        var list = LoadAll();
        var target = list.FirstOrDefault(p => p.Name == playlistName);
        if (target == null)
        {
            target = new LocalPlaylist { Name = playlistName };
            list.Add(target);
        }
        if (!target.Tracks.Contains(trackSummary))
        {
            target.Tracks.Add(trackSummary);
        }
        SaveAll(list);
    }

    public static void RemoveTrack(string playlistName, string trackSummary)
    {
        var list = LoadAll();
        var target = list.FirstOrDefault(p => p.Name == playlistName);
        if (target != null && target.Tracks.Remove(trackSummary))
        {
            SaveAll(list);
        }
    }

    public static string ExportBackupToDocuments()
    {
        var list = LoadAll();
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string outPath = Path.Combine(docs, $"Spinora_Playlists_{DateTime.Now:yyyyMMdd_HHmmss}.json");
        File.WriteAllText(outPath, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }));
        return outPath;
    }
}
