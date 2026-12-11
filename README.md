<div align="center">

<p>
  🌐 <b>English</b> &nbsp;|&nbsp;
  <a href="./README.zh-CN.md">简体中文</a> &nbsp;|&nbsp;
  <a href="./README.ja.md">日本語</a> &nbsp;|&nbsp;
  <a href="./README.es.md">Español</a>
</p>

<img src="./assets/hero-banner.svg" width="100%" alt="AuraDisc (流光碟) - Native Windows 3D Music Visualizer & Liquid Glass Stage" />

<br />

<p>
  <a href="https://github.com/muyang13140101-a11y/AuraDisc/releases">
    <img src="https://img.shields.io/github/v/release/muyang13140101-a11y/AuraDisc?include_prereleases&style=for-the-badge&logo=github&color=6366F1" alt="Latest Release" />
  </a>
  <a href="https://github.com/muyang13140101-a11y/AuraDisc/actions/workflows/release.yml">
    <img src="https://img.shields.io/github/actions/workflow/status/muyang13140101-a11y/AuraDisc/release.yml?style=for-the-badge&logo=githubactions&label=Build" alt="Build Status" />
  </a>
  <img src="https://img.shields.io/badge/Windows%2010%2F11-x64-0078D4?style=for-the-badge&logo=windows11&logoColor=white" alt="Windows 10/11 x64" />
  <a href="./LICENSE">
    <img src="https://img.shields.io/badge/License-MIT-22C55E?style=for-the-badge" alt="MIT License" />
  </a>
</p>

<p>
  <a href="https://github.com/muyang13140101-a11y/AuraDisc/releases/latest"><b>⬇️ Download Latest</b></a> •
  <a href="#-live-preview-gallery">Live Preview</a> •
  <a href="#-features">Features</a> •
  <a href="#-architecture">Architecture</a> •
  <a href="#-building-from-source">Build</a> •
  <a href="#-acknowledgements">Acknowledgements</a>
</p>

<br />

<img src="./assets/screenshots/preview-cd.png" alt="AuraDisc Native Windows 3D CD & Liquid Glass Preview" width="100%" />

<sub><i>Real-time capture on Windows 11 — 3D Acrylic CD Jewel Case, Atrium Liquid Glass HUD, live Windows SMTC sync, and optical-blur synced lyrics.</i></sub>

</div>

---

## 🎧 Works Seamlessly With Your Music Player

Powered by native Rust **Windows SMTC (`GlobalSystemMediaTransportControls`)** — works independently with any modern desktop or web music player, no browser extensions or player plugins required:

<p align="center">
  <img src="https://img.shields.io/badge/Spotify-1DB954?style=flat-square&logo=spotify&logoColor=white" alt="Spotify" />
  <img src="https://img.shields.io/badge/Apple%20Music-FA243C?style=flat-square&logo=applemusic&logoColor=white" alt="Apple Music" />
  <img src="https://img.shields.io/badge/NetEase%20Cloud%20Music-C20C0C?style=flat-square&logo=neteasecloudmusic&logoColor=white" alt="NetEase Cloud Music" />
  <img src="https://img.shields.io/badge/QQ%20Music-31C27C?style=flat-square&logo=qq&logoColor=white" alt="QQ Music" />
  <img src="https://img.shields.io/badge/TIDAL-000000?style=flat-square&logo=tidal&logoColor=white" alt="TIDAL" />
  <img src="https://img.shields.io/badge/Kugou%20%2F%20Local%20%2F%20Web%20Players-4F46E5?style=flat-square" alt="Local and Web Players" />
</p>

---

## 🖼️ Live Preview Gallery

<table>
  <tr>
    <td width="50%" align="center">
      <img src="./assets/screenshots/preview-gramophone.png" alt="3D Brass Gramophone Mode" width="100%" />
      <br />
      <b>📯 Brass Gramophone</b><br />
      <sub>Vintage horn geometry, warm wooden plinth, metallic PBR shading &amp; synced lyrics.</sub>
    </td>
    <td width="50%" align="center">
      <img src="./assets/screenshots/preview-vinyl.png" alt="3D Hi-Fi Vinyl Turntable Mode" width="100%" />
      <br />
      <b>⚫ Hi-Fi Vinyl Turntable</b><br />
      <sub>Translucent acrylic dust cover, tonearm physics, strobe platter &amp; optical-blur lyrics.</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="./assets/screenshots/preview-cassette.png" alt="3D Dual-Reel Cassette Deck Mode" width="100%" />
      <br />
      <b>📼 Dual-Reel Cassette Deck</b><br />
      <sub>Translucent retro cassette shell with synchronized dual reels &amp; live album artwork window.</sub>
    </td>
    <td width="50%" align="center">
      <img src="./assets/screenshots/preview-dynamic-cover.png" alt="Dynamic Motion Cover Mode" width="100%" />
      <br />
      <b>🎞️ Dynamic Motion Cover</b><br />
      <sub>Seamless full-bleed unified Win2D canvas with real-time mirrored gradient &amp; synced lyrics.</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="./assets/screenshots/preview-share-poster.png" alt="Share Card Studio & Lossless Cover Export" width="100%" />
      <br />
      <b>🎨 Share Card Studio</b><br />
      <sub>Lossless 1400×1400 cover export, multi-platform track links, copy templates &amp; share poster studio.</sub>
    </td>
    <td width="50%" align="center">
      <img src="./assets/screenshots/preview-immersion.png" alt="Auto-Hide Immersive Stage" width="100%" />
      <br />
      <b>✨ Auto-Hide Immersive Stage</b><br />
      <sub>Controls gently fade out for a distraction-free 3D disc + full-bleed lyrics showcase.</sub>
    </td>
  </tr>
</table>

---

## ✨ Features

### 💿 Five Interactive 3D Media Formats
Every carrier is rendered natively on your GPU via **Rust `wgpu` + WGSL PBR shaders**:

| Mode | Highlights |
| :--- | :--- |
| **💿 Acrylic CD Jewel Case** | Real-time holographic diffraction shader, interactive case ceremony, and tactile spinning physics |
| **📯 Brass Gramophone** | Vintage horn geometry with metallic PBR shading and warm acoustic lighting |
| **⚫ Hi-Fi Vinyl Turntable** | Micro-groove specular highlights, tonearm geometry, and smooth rotational inertia |
| **📼 Dual-Reel Cassette Deck** | Synchronized dual reels, transparent shell detailing, and retro tape aesthetics |
| **🎞️ Dynamic Motion Cover** | Full-bleed animated album canvas with smooth dynamic palette extraction |

### 🫧 Native Windows 11 Aesthetics & Ecosystem
<table>
  <tr>
    <td width="50%" valign="top">
      <h4>🫧 Liquid Glass, Dynamic Island &amp; Custom App Icons</h4>
      <ul>
        <li>Real-time backdrop refraction via custom HLSL glass shaders (<code>atrium_glass.hlsl</code>)</li>
        <li>Floating <b>Dynamic Island</b> mini-player &amp; lightweight system tray controls</li>
        <li><b>4 Official App Icons</b> (CD, CD Case, Gramophone, Cassette) + <b>Custom Icon Picker</b> in Settings (live taskbar, window &amp; tray sync)</li>
      </ul>
    </td>
    <td width="50%" valign="top">
      <h4>🎨 Share Card Studio &amp; Music Gift Box</h4>
      <ul>
        <li>Export high-resolution <b>Song &amp; Lyrics Posters</b> with embedded vector QR codes</li>
        <li><b>Music Gift Box</b> to seal your currently playing track or unseal musical blind boxes</li>
        <li>Built-in <b>Synced Lyrics</b> (with Traditional ↔ Simplified Chinese conversion), Playlist Gallery &amp; <b>WebDAV</b> sync</li>
      </ul>
    </td>
  </tr>
</table>

---

## 🏗️ Architecture

**AuraDisc (流光碟)** splits native Windows presentation from GPU rendering and OS integration through a clean C ABI FFI boundary (`spinora_core.dll`):

<div align="center">
  <img src="./assets/architecture-animated.svg" width="100%" alt="AuraDisc WinUI 3 to Rust Native Core FFI Architecture" />
</div>

| Path | Description |
| :--- | :--- |
| `Windows spinora/app/` | WinUI 3 (`.NET 10` / Windows App SDK 2.2 + Win2D) desktop UI layer |
| `Windows spinora/core/` | Rust (`edition = 2024`, `wgpu`, `windows-rs`) rendering &amp; media engine |
| `assets/` | Brand SVG icon (`icon.svg`), Hero Banner, live preview screenshots &amp; animations |
| `.github/workflows/` | Automated Rust + WinUI 3 CI/CD release, CodeQL security scanning &amp; code review |

---

## 📦 Download & Installation

Grab the latest Windows x64 build from **[GitHub Releases](https://github.com/muyang13140101-a11y/AuraDisc/releases)**:

- **`Spinora_Windows_x64_Setup.exe`** — Guided Windows installer (adds Start Menu &amp; Desktop shortcuts)
- **`SpinoraNative_Win64.zip`** — Portable self-contained archive (unzip and run `SpinoraNative.exe`)

---

## 🛠️ Building from Source

### Prerequisites
- **OS**: Windows 10 / 11 (`x64`, Build `22621+`)
- **Rust**: `1.90+` ([rustup.rs](https://rustup.rs/))
- **.NET SDK**: `.NET 10 SDK` ([dotnet.microsoft.com](https://dotnet.microsoft.com/)) with Windows App SDK 2.2 build tools

```powershell
# 1. Build the Rust native core (outputs spinora_core.dll)
cd "Windows spinora/core"
cargo build --release

# 2. Build the WinUI 3 desktop application
cd "../app"
dotnet build -c Release -p:Platform=x64
```

<details>
<summary><b>Publish a self-contained portable build</b></summary>

```powershell
cd "Windows spinora/app"
dotnet publish SpinoraNative.csproj `
  -c Release `
  -r win-x64 `
  -p:Platform=x64 `
  --self-contained true `
  -o "../dist/SpinoraNative-win-x64"
```

</details>

---

## 🙏 Acknowledgements

- **Liquid Glass Architecture &amp; Shaders** — AuraDisc's Windows 11 Liquid Glass implementation (real-time backdrop refraction HLSL shaders, corner profiles, adaptive ink contrast advisor, and spring motion architecture) is inspired by and references **[wynter-yaxley/atrium-desktop](https://github.com/wynter-yaxley/atrium-desktop)** (MIT License). Huge thanks to the author for open-sourcing the native Windows glass desktop architecture and feasibility research!
- **Core Ecosystem** — Built with [wgpu](https://wgpu.rs/), [windows-rs](https://github.com/microsoft/windows-rs), [WinUI 3 / Windows App SDK](https://github.com/microsoft/WindowsAppSDK), and [Win2D](https://github.com/microsoft/Win2D).

---

## 🔐 Code Signing &amp; Privacy

### Code Signing Policy

Free code signing provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

| Role | Maintainer |
| :--- | :--- |
| **Authors** | [@muyang13140101-a11y](https://github.com/muyang13140101-a11y) |
| **Reviewers** | [@muyang13140101-a11y](https://github.com/muyang13140101-a11y) |
| **Approvers** | [@muyang13140101-a11y](https://github.com/muyang13140101-a11y) |

All project maintainers enforce Multi-Factor Authentication (MFA) on both GitHub and SignPath.

### Privacy Policy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it. See [PRIVACY.md](./PRIVACY.md) for full details.

---

## 📄 License

Licensed under the [MIT License](./LICENSE) (OSI-approved, no dual commercial licensing).

---

<div align="center">

<p align="center"><a href="https://github.com/muyang13140101-a11y" title="Visit @muyang13140101-a11y on GitHub"><img src="./assets/ocean-left-muyang.svg" width="50%" alt="@muyang13140101-a11y - Creator of AuraDisc" /></a><a href="https://github.com/wynter-yaxley" title="Visit @wynter-yaxley on GitHub (Atrium Desktop)"><img src="./assets/ocean-right-wynter.svg" width="50%" alt="@wynter-yaxley - Atrium Desktop Liquid Glass Reference" /></a></p>

</div>
