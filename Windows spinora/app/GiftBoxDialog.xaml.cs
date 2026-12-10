using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System.Text.Json;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;

namespace SpinoraNative;

public sealed partial class GiftBoxDialog : ContentDialog
{
    private sealed class GiftEntry
    {
        public string Id { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Artist { get; set; } = string.Empty;
        public string Note { get; set; } = string.Empty;
        public int Resonance { get; set; }
    }

    private string _currentGiftId = string.Empty;
    private int _resonanceCount;
    private bool _resonated;
    private string _lastSealedShareText = string.Empty;
    private Button? _btnResonance;
    private Button? _btnCopySealed;
    private Button? _tabUnboxBtn;
    private Button? _tabDeckBtn;
    private Button? _tabSealBtn;
    private StackPanel? _pageUnboxPanel;
    private StackPanel? _pageDeckPanel;
    private StackPanel? _pageSealPanel;
    private readonly List<GiftEntry> _deck = new();

    public GiftBoxDialog(string currentTitle = "", string currentArtist = "")
    {
        InitializeComponent();
        if (Content is FrameworkElement root)
        {
            LookupIdBox ??= root.FindName(nameof(LookupIdBox)) as TextBox;
            GiftSongTitle ??= root.FindName(nameof(GiftSongTitle)) as TextBlock;
            GiftSongArtist ??= root.FindName(nameof(GiftSongArtist)) as TextBlock;
            GiftNoteText ??= root.FindName(nameof(GiftNoteText)) as TextBlock;
            EchoMessageBox ??= root.FindName(nameof(EchoMessageBox)) as TextBox;
            EchoEmailBox ??= root.FindName(nameof(EchoEmailBox)) as TextBox;
            GiftStatusText ??= root.FindName(nameof(GiftStatusText)) as TextBlock;
            GiftDeckList ??= root.FindName(nameof(GiftDeckList)) as ListView;
            SealTitleBox ??= root.FindName(nameof(SealTitleBox)) as TextBox;
            SealArtistBox ??= root.FindName(nameof(SealArtistBox)) as TextBox;
            SealNoteBox ??= root.FindName(nameof(SealNoteBox)) as TextBox;
            SealSenderBox ??= root.FindName(nameof(SealSenderBox)) as TextBox;
            SealEmailBox ??= root.FindName(nameof(SealEmailBox)) as TextBox;
            SealStatusText ??= root.FindName(nameof(SealStatusText)) as TextBlock;
            _btnResonance = root.FindName(nameof(BtnGiftResonance)) as Button;
            _btnCopySealed = root.FindName(nameof(BtnCopySealedLink)) as Button;

            _tabUnboxBtn = root.FindName("TabUnboxBtn") as Button;
            _tabDeckBtn = root.FindName("TabDeckBtn") as Button;
            _tabSealBtn = root.FindName("TabSealBtn") as Button;
            _pageUnboxPanel = root.FindName("PageUnboxPanel") as StackPanel;
            _pageDeckPanel = root.FindName("PageDeckPanel") as StackPanel;
            _pageSealPanel = root.FindName("PageSealPanel") as StackPanel;

            if (_tabUnboxBtn != null) _tabUnboxBtn.Click += (_, _) => SwitchTab(0);
            if (_tabDeckBtn != null) _tabDeckBtn.Click += (_, _) => SwitchTab(1);
            if (_tabSealBtn != null) _tabSealBtn.Click += (_, _) => SwitchTab(2);

            if (root.FindName("BtnCloseModal") is Button bClose) bClose.Click += (_, _) => Hide();
#if PUBLIC_RELEASE
            if (root.FindName("GiftPublicShieldHitLayer") is Grid shieldHit &&
                root.FindName("GiftComingSoonPopupOverlay") is Grid popupOverlay)
            {
                shieldHit.Visibility = Visibility.Visible;
                shieldHit.PointerPressed += (_, ev) =>
                {
                    popupOverlay.Visibility = Visibility.Visible;
                    ev.Handled = true;
                };
                popupOverlay.PointerPressed += (_, ev) =>
                {
                    if (ReferenceEquals(ev.OriginalSource, popupOverlay))
                    {
                        popupOverlay.Visibility = Visibility.Collapsed;
                        ev.Handled = true;
                    }
                };
                if (root.FindName("BtnDismissGiftComingSoon") is Button bDismiss)
                {
                    bDismiss.Click += (_, _) => popupOverlay.Visibility = Visibility.Collapsed;
                }
            }
#endif
            if (root.FindName(nameof(BtnLookupGift)) is Button bLookup) bLookup.Click += LookupBtn_Click;
            if (root.FindName(nameof(BtnRandomGift)) is Button bRand) bRand.Click += RandomBtn_Click;
            if (root.FindName(nameof(BtnSendEcho)) is Button bEcho) bEcho.Click += SendEchoBtn_Click;
            if (root.FindName(nameof(BtnSealGift)) is Button bSeal) bSeal.Click += SealBtn_Click;
            if (_btnCopySealed != null)
            {
                _btnCopySealed.Click += (_, _) =>
                {
                    if (string.IsNullOrEmpty(_lastSealedShareText)) return;
                    var pkg = new DataPackage();
                    pkg.SetText(_lastSealedShareText);
                    Clipboard.SetContent(pkg);
                    if (SealStatusText != null) SealStatusText.Text = "已复制礼物编号口令";
                };
            }
            if (_btnResonance != null)
            {
                _btnResonance.Click += (_, _) =>
                {
                    if (string.IsNullOrEmpty(_currentGiftId)) return;
                    _resonated = !_resonated;
                    _resonanceCount += _resonated ? 1 : -1;
                    _btnResonance.Content = _resonated ? $"已共鸣 ({_resonanceCount})" : $"共鸣 ({_resonanceCount})";
                };
            }
            if (GiftDeckList != null)
            {
                GiftDeckList.SelectionChanged += (_, _) =>
                {
                    int idx = GiftDeckList.SelectedIndex;
                    if (idx < 0 || idx >= _deck.Count) return;
                    ShowGiftEntry(_deck[idx]);
                    SwitchTab(0);
                };
            }
        }
        if (SealTitleBox != null && !string.IsNullOrWhiteSpace(currentTitle)) SealTitleBox.Text = currentTitle;
        if (SealArtistBox != null && !string.IsNullOrWhiteSpace(currentArtist)) SealArtistBox.Text = currentArtist;
    }

    private void SwitchTab(int tabIdx)
    {
        if (_pageUnboxPanel != null) _pageUnboxPanel.Visibility = tabIdx == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_pageDeckPanel != null) _pageDeckPanel.Visibility = tabIdx == 1 ? Visibility.Visible : Visibility.Collapsed;
        if (_pageSealPanel != null) _pageSealPanel.Visibility = tabIdx == 2 ? Visibility.Visible : Visibility.Collapsed;

        var activeBg = new SolidColorBrush(Color.FromArgb(68, 255, 255, 255));
        var idleBg = new SolidColorBrush(Colors.Transparent);
        if (_tabUnboxBtn != null) _tabUnboxBtn.Background = tabIdx == 0 ? activeBg : idleBg;
        if (_tabDeckBtn != null) _tabDeckBtn.Background = tabIdx == 1 ? activeBg : idleBg;
        if (_tabSealBtn != null) _tabSealBtn.Background = tabIdx == 2 ? activeBg : idleBg;
    }

    private void ShowGiftEntry(GiftEntry entry)
    {
        _currentGiftId = entry.Id;
        _resonanceCount = entry.Resonance;
        _resonated = false;
        if (GiftSongTitle != null) GiftSongTitle.Text = entry.Title;
        if (GiftSongArtist != null) GiftSongArtist.Text = entry.Artist;
        if (GiftNoteText != null) GiftNoteText.Text = string.IsNullOrWhiteSpace(entry.Note) ? "“借一首歌，把此刻的心情寄给你。”" : $"“{entry.Note}”";
        if (_btnResonance != null) _btnResonance.Content = $"共鸣 ({_resonanceCount})";
        if (GiftStatusText != null) GiftStatusText.Text = string.IsNullOrEmpty(entry.Id) ? "" : $"正在查看礼物 #{entry.Id}";
    }

    private async void RandomBtn_Click(object sender, RoutedEventArgs e)
    {
        if (GiftStatusText != null) GiftStatusText.Text = "正在拆开丝带与礼物纸...";
        string json = await Task.Run(() => NativeCore.ConsumeUtf8(NativeCore.spinora_l6_gift_random_json()));
        ApplyGiftJson(json);
    }

    private async void LookupBtn_Click(object sender, RoutedEventArgs e)
    {
        string id = LookupIdBox?.Text.Trim() ?? "";
        if (string.IsNullOrEmpty(id))
        {
            if (GiftStatusText != null) GiftStatusText.Text = "请输入礼物编号";
            return;
        }
        if (GiftStatusText != null) GiftStatusText.Text = "正在查询礼盒...";
        string json = await Task.Run(() => NativeCore.ConsumeUtf8(NativeCore.spinora_l6_gift_lookup_json(id)));
        ApplyGiftJson(json);
    }

    private async void SendEchoBtn_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_currentGiftId))
        {
            if (GiftStatusText != null) GiftStatusText.Text = "请先拆开一个礼物";
            return;
        }
        string msg = EchoMessageBox?.Text.Trim() ?? "";
        string email = EchoEmailBox?.Text.Trim() ?? "";
        if (string.IsNullOrEmpty(msg))
        {
            if (GiftStatusText != null) GiftStatusText.Text = "请输入回响内容";
            return;
        }
        if (GiftStatusText != null) GiftStatusText.Text = "正在发送回响...";
        string res = await Task.Run(() =>
            NativeCore.ConsumeUtf8(NativeCore.spinora_l6_gift_echo_json(_currentGiftId, msg, email)));
        if (GiftStatusText != null) GiftStatusText.Text = res.Contains("\"error\"") ? "发送失败，请稍后重试" : "回响已送达！";
        if (EchoMessageBox != null) EchoMessageBox.Text = string.Empty;
    }

    private async void SealBtn_Click(object sender, RoutedEventArgs e)
    {
        string title = SealTitleBox?.Text.Trim() ?? "";
        string artist = SealArtistBox?.Text.Trim() ?? "";
        string note = SealNoteBox?.Text.Trim() ?? "";
        string payload = JsonSerializer.Serialize(new
        {
            title,
            artist,
            note,
            sender_name = SealSenderBox?.Text.Trim() ?? "神秘访客",
            sender_email = SealEmailBox?.Text.Trim() ?? "",
        });
        if (SealStatusText != null) SealStatusText.Text = "正在封存心意...";
        string res = await Task.Run(() => NativeCore.ConsumeUtf8(NativeCore.spinora_l6_gift_seal_json(payload)));
        if (res.Contains("\"error\""))
        {
            if (SealStatusText != null) SealStatusText.Text = "封存失败，请检查歌曲与寄语输入";
            return;
        }

        string sealedId = "";
        try
        {
            using var doc = JsonDocument.Parse(res);
            if (doc.RootElement.TryGetProperty("id", out var idP)) sealedId = idP.ToString();
            else if (doc.RootElement.TryGetProperty("gift", out var g) && g.TryGetProperty("id", out var gid)) sealedId = gid.ToString();
        }
        catch { }

        _lastSealedShareText = string.IsNullOrEmpty(sealedId)
            ? $"我在 AuraDisc 封存了一首《{title}》送给你"
            : $"我在 AuraDisc 封存了一首《{title}》送给你，礼物编号：#{sealedId}";
        if (_btnCopySealed != null) _btnCopySealed.Visibility = Visibility.Visible;
        if (SealStatusText != null) SealStatusText.Text = string.IsNullOrEmpty(sealedId) ? "封存成功！" : $"封存成功！编号 #{sealedId}";

        if (!string.IsNullOrEmpty(sealedId))
        {
            var entry = new GiftEntry { Id = sealedId, Title = title, Artist = artist, Note = note, Resonance = 0 };
            _deck.Add(entry);
            GiftDeckList?.Items.Add($"[已封存] #{sealedId} · {title} - {artist}");
        }
    }

    private void ApplyGiftJson(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("error", out var err))
            {
                if (GiftStatusText != null) GiftStatusText.Text = err.GetString() ?? "加载失败";
                return;
            }
            var gift = root.TryGetProperty("gift", out var g) ? g : root;
            string id = gift.TryGetProperty("id", out var idP) ? idP.ToString() : "";
            string title = gift.TryGetProperty("title", out var tP) ? tP.GetString() ?? "未知歌曲" : "未知歌曲";
            string artist = gift.TryGetProperty("artist", out var aP) ? aP.GetString() ?? "" : "";
            string note = gift.TryGetProperty("note", out var nP) ? nP.GetString() ?? "" : "";
            int rc = gift.TryGetProperty("resonance", out var rP) && rP.TryGetInt32(out int parsedRc) ? parsedRc : 0;

            var entry = new GiftEntry { Id = id, Title = title, Artist = artist, Note = note, Resonance = rc };
            ShowGiftEntry(entry);
            if (GiftStatusText != null) GiftStatusText.Text = string.IsNullOrEmpty(id) ? "" : $"已拆封礼物 #{id}";

            if (!_deck.Any(d => d.Id == id && !string.IsNullOrEmpty(id)))
            {
                _deck.Add(entry);
                GiftDeckList?.Items.Add($"#{id} · {title} - {artist}");
            }
        }
        catch
        {
            if (GiftStatusText != null) GiftStatusText.Text = "解析礼物数据失败";
        }
    }
}
