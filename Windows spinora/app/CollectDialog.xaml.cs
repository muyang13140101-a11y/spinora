using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace SpinoraNative;

public sealed partial class CollectDialog : ContentDialog
{
    public CollectDialog(string title, string artist)
    {
        InitializeComponent();
        string summary = string.IsNullOrWhiteSpace(artist) ? title : $"{title} - {artist}";
        if (Content is FrameworkElement root)
        {
            CollectTrackInfo ??= root.FindName(nameof(CollectTrackInfo)) as TextBlock;
            PlaylistNameBox ??= root.FindName(nameof(PlaylistNameBox)) as TextBox;
            if (root.FindName("BtnCloseModal") is Button bClose) bClose.Click += (_, _) => Hide();
            if (root.FindName("BtnConfirmCollect") is Button bConfirm)
            {
                bConfirm.Click += (_, _) =>
                {
                    string pl = PlaylistNameBox?.Text.Trim() ?? "我喜欢的音乐";
                    if (!string.IsNullOrEmpty(pl))
                    {
                        LocalPlaylistStore.AddTrack(pl, summary);
                    }
                    Hide();
                };
            }
        }
        if (CollectTrackInfo != null) CollectTrackInfo.Text = summary;
    }
}
