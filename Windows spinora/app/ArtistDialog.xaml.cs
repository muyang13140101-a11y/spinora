using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace SpinoraNative;

public sealed partial class ArtistDialog : ContentDialog
{
    public ArtistDialog(string artist, string album)
    {
        InitializeComponent();
        if (Content is FrameworkElement root)
        {
            ArtistHeroName ??= root.FindName(nameof(ArtistHeroName)) as TextBlock;
            ArtistHeroAlbum ??= root.FindName(nameof(ArtistHeroAlbum)) as TextBlock;
            if (root.FindName("BtnCloseModal") is Button bClose) bClose.Click += (_, _) => Hide();
        }
        if (ArtistHeroName != null) ArtistHeroName.Text = string.IsNullOrWhiteSpace(artist) ? "未知歌手" : artist;
        if (ArtistHeroAlbum != null) ArtistHeroAlbum.Text = string.IsNullOrWhiteSpace(album) ? "代表作热播中" : $"当前专辑：《{album}》";
    }
}
