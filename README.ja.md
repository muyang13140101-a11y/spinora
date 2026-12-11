<div align="center">

<p>
  🌐 <a href="./README.md">English</a> &nbsp;|&nbsp;
  <a href="./README.zh-CN.md">简体中文</a> &nbsp;|&nbsp;
  <b>日本語</b> &nbsp;|&nbsp;
  <a href="./README.es.md">Español</a>
</p>

<img src="./assets/hero-banner.svg" width="100%" alt="AuraDisc (流光碟) - Windows ネイティブ 3D 音楽ビジュアライザー &amp; Liquid Glass ステージ" />

<br />

<p>
  <a href="https://github.com/muyang13140101-a11y/AuraDisc/releases">
    <img src="https://img.shields.io/github/v/release/muyang13140101-a11y/AuraDisc?include_prereleases&style=for-the-badge&logo=github&color=6366F1" alt="最新リリース" />
  </a>
  <a href="https://github.com/muyang13140101-a11y/AuraDisc/actions/workflows/release.yml">
    <img src="https://img.shields.io/github/actions/workflow/status/muyang13140101-a11y/AuraDisc/release.yml?style=for-the-badge&logo=githubactions&label=Build" alt="ビルド状態" />
  </a>
  <img src="https://img.shields.io/badge/Windows%2010%2F11-x64-0078D4?style=for-the-badge&logo=windows11&logoColor=white" alt="Windows 10/11 x64" />
  <a href="./LICENSE">
    <img src="https://img.shields.io/badge/License-MIT-22C55E?style=for-the-badge" alt="MIT ライセンス" />
  </a>
</p>

<p>
  <a href="https://github.com/muyang13140101-a11y/AuraDisc/releases/latest"><b>⬇️ 最新版をダウンロード</b></a> •
  <a href="#-ライブプレビューギャラリー">プレビュー</a> •
  <a href="#-主な機能">主な機能</a> •
  <a href="#-アーキテクチャ">アーキテクチャ</a> •
  <a href="#-ソースからのビルド">ビルド方法</a> •
  <a href="#-謝辞">謝辞</a>
</p>

<br />

<img src="./assets/screenshots/preview-cd.png" alt="AuraDisc Windows 11 実機プレビュー" width="100%" />

<sub><i>Windows 11 実機キャプチャ — 3D アクリル CD ケース、Atrium Liquid Glass HUD、Windows SMTC 同期、同期歌詞表示。</i></sub>

</div>

---

## 🎧 主要音楽プレーヤーとシームレスに連携

ネイティブ Rust の **Windows SMTC（`GlobalSystemMediaTransportControls`）** により、ブラウザ拡張機能や専用プラグイン不要で幅広いプレーヤーと連携します：

<p align="center">
  <img src="https://img.shields.io/badge/Spotify-1DB954?style=flat-square&logo=spotify&logoColor=white" alt="Spotify" />
  <img src="https://img.shields.io/badge/Apple%20Music-FA243C?style=flat-square&logo=applemusic&logoColor=white" alt="Apple Music" />
  <img src="https://img.shields.io/badge/NetEase%20Cloud%20Music-C20C0C?style=flat-square&logo=neteasecloudmusic&logoColor=white" alt="NetEase Cloud Music" />
  <img src="https://img.shields.io/badge/QQ%20Music-31C27C?style=flat-square&logo=qq&logoColor=white" alt="QQ Music" />
  <img src="https://img.shields.io/badge/TIDAL-000000?style=flat-square&logo=tidal&logoColor=white" alt="TIDAL" />
  <img src="https://img.shields.io/badge/Kugou%20%2F%20Local%20%2F%20Web%20Players-4F46E5?style=flat-square" alt="ローカル・Web プレーヤー" />
</p>

---

## 🖼️ ライブプレビューギャラリー

<table>
  <tr>
    <td width="50%" align="center">
      <img src="./assets/screenshots/preview-gramophone.png" alt="3D 真鍮蓄音機モード" width="100%" />
      <br />
      <b>📯 真鍮蓄音機（Brass Gramophone）</b><br />
      <sub>クラシックなホーン造形、木製台座、金属 PBR シェーディングと同期歌詞。</sub>
    </td>
    <td width="50%" align="center">
      <img src="./assets/screenshots/preview-vinyl.png" alt="3D アナログレコードプレーヤー" width="100%" />
      <br />
      <b>⚫ アナログレコード（Hi-Fi Vinyl Turntable）</b><br />
      <sub>半透明ダストカバー、トーンアーム機構、ストロボプラッター表示。</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="./assets/screenshots/preview-cassette.png" alt="3D カセットデッキモード" width="100%" />
      <br />
      <b>📼 デュアルリール・カセット（Dual-Reel Cassette Deck）</b><br />
      <sub>半透明シェル、連動回転するデュアルリールと中央ジャケット表示。</sub>
    </td>
    <td width="50%" align="center">
      <img src="./assets/screenshots/preview-dynamic-cover.png" alt="ダイナミックカバーモード" width="100%" />
      <br />
      <b>🎞️ ダイナミックカバー（Dynamic Motion Cover）</b><br />
      <sub>Win2D 統合キャンバスによるシームレスな全画面グラデーションと歌詞表示。</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="./assets/screenshots/preview-share-poster.png" alt="シェアカードスタジオ" width="100%" />
      <br />
      <b>🎨 シェアカードスタジオ（Share Card Studio）</b><br />
      <sub>1400×1400 ロスレスカバー保存、各配信サービスリンク生成、ポスター出力。</sub>
    </td>
    <td width="50%" align="center">
      <img src="./assets/screenshots/preview-immersion.png" alt="没入ステージモード" width="100%" />
      <br />
      <b>✨ オートハイド没入ステージ（Immersive Stage）</b><br />
      <sub>操作バーが自然にフェードアウトし、3D ディスクと歌詞だけに集中できます。</sub>
    </td>
  </tr>
</table>

---

## ✨ 主な機能

- **5 つの 3D 物理メディア**：**Rust `wgpu` + WGSL PBR シェーダー** により、アクリル CD ケース・蓄音機・レコードプレーヤー・カセットデッキ・ダイナミックカバーを GPU で滑らかに描画。
- **Liquid Glass &amp; Dynamic Island**：カスタム HLSL シェーダー（`atrium_glass.hlsl`）によるリアルタイム背景屈折、自動コントラスト調整、フローティングミニプレーヤー。
- **Share Card Studio &amp; Music Gift Box**：ベクター QR コード付きの高解像度歌詞ポスター書き出しや、再生中の楽曲を贈るギフトボックス機能を搭載。

---

## 🏗️ アーキテクチャ

<div align="center">
  <img src="./assets/architecture-animated.svg" width="100%" alt="AuraDisc WinUI 3 to Rust Native Core FFI Architecture" />
</div>

---

## 📦 ダウンロード・ソースからのビルド

最新ビルドは **[GitHub Releases](https://github.com/muyang13140101-a11y/AuraDisc/releases)** から入手できます。

```powershell
# 1. Rust ネイティブコアのビルド
cd "Windows spinora/core"
cargo build --release

# 2. WinUI 3 デスクトップアプリのビルド
cd "../app"
dotnet build -c Release -p:Platform=x64
```

---

## 🙏 謝辞

- **Liquid Glass アーキテクチャ &amp; シェーダー** — Windows 11 向けリアルタイム背景屈折 HLSL シェーダー、角丸プロファイル、スプリングアニメーション設計は **[wynter-yaxley/atrium-desktop](https://github.com/wynter-yaxley/atrium-desktop)**（MIT ライセンス）を参考にしています。
- **エコシステム** — [wgpu](https://wgpu.rs/), [windows-rs](https://github.com/microsoft/windows-rs), [WinUI 3 / Windows App SDK](https://github.com/microsoft/WindowsAppSDK), [Win2D](https://github.com/microsoft/Win2D)。

---

## 🔐 コード署名・プライバシー・ライセンス

- **Code Signing**：Free code signing provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).
- **Privacy Policy**：[PRIVACY.md](./PRIVACY.md) をご覧ください。
- **License**：[MIT License](./LICENSE)

---

<div align="center">

<p align="center"><a href="https://github.com/muyang13140101-a11y" title="@muyang13140101-a11y"><img src="./assets/ocean-left-muyang.svg" width="50%" alt="@muyang13140101-a11y - Creator of AuraDisc" /></a><a href="https://github.com/wynter-yaxley" title="@wynter-yaxley"><img src="./assets/ocean-right-wynter.svg" width="50%" alt="@wynter-yaxley - Atrium Desktop" /></a></p>

</div>
