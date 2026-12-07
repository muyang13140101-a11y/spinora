<div align="center">

<img src="./assets/icon.png" width="112" height="112" alt="Spinora Logo" />

# Spinora

**Native Windows 3D Music Visualizer, Liquid Glass Stage & Lyrics Studio**

*Built from the ground up with **WinUI 3 (.NET 10)** and a pure native **Rust (`wgpu` + Direct3D 11)** engine.*

<p>
  <a href="https://github.com/muyang13140101-a11y/spinora/actions/workflows/release.yml">
    <img src="https://github.com/muyang13140101-a11y/spinora/actions/workflows/release.yml/badge.svg" alt="Build Status" />
  </a>
  <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D4?logo=windows11&logoColor=white" alt="Windows 10/11 x64" />
  <img src="https://img.shields.io/badge/UI-WinUI%203%20%2B%20Win2D-.NET%2010-512BD4?logo=dotnet&logoColor=white" alt="WinUI 3 .NET 10" />
  <img src="https://img.shields.io/badge/Core-Rust%20%2B%20wgpu-DEA584?logo=rust&logoColor=white" alt="Rust wgpu" />
  <a href="./LICENSE">
    <img src="https://img.shields.io/badge/License-MIT-22C55E" alt="MIT License" />
  </a>
</p>

<p>
  <a href="#-highlights">Highlights</a> •
  <a href="#-architecture">Architecture</a> •
  <a href="#-building-from-source">Build</a> •
  <a href="#-acknowledgements">Acknowledgements</a> •
  <a href="#-code-signing--privacy">Signing & Privacy</a>
</p>

</div>

---

## ✨ Highlights

Spinora (`v4.0.0-alpha.1`) is a free, open-source, non-commercial desktop music companion for Windows. Moving away from heavy web wrappers, v4 runs on a **pure native WinUI 3 + Rust (`wgpu`)** pipeline for crisp 60+ FPS physical rendering and low memory footprint.

<table>
  <tr>
    <td width="50%" valign="top">
      <h3>💿 Physical 3D Media Formats</h3>
      Real-time PBR & holographic diffraction rendering powered by <code>wgpu</code> + WGSL shaders:
      <ul>
        <li><b>Acrylic CD Jewel Case</b> (interactive ceremony & hands-on physics)</li>
        <li><b>Hi-Fi Vinyl Turntable</b> & <b>Brass Gramophone</b></li>
        <li><b>Dual-Reel Cassette Deck</b> & <b>Dynamic Motion Covers</b></li>
      </ul>
    </td>
    <td width="50%" valign="top">
      <h3>🫧 Liquid Glass & Dynamic Island</h3>
      Native Windows 11 glass aesthetics with real-time backdrop refraction:
      <ul>
        <li><b>Liquid Glass Surfaces</b> with adaptive ink contrast & spring motion</li>
        <li><b>Dynamic Island</b> floating mini-player & tray controls</li>
        <li><b>Synced Lyrics Overlay</b> with traditional/simplified conversion</li>
      </ul>
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <h3>🎵 Universal Media Sync (SMTC)</h3>
      Zero-plugin native Windows <code>SMTC</code> integration in Rust:
      <ul>
        <li>Works with <b>Spotify</b>, <b>NetEase Cloud Music</b>, <b>QQ Music</b>, <b>Kugou</b>, <b>Apple Music</b>, <b>TIDAL</b> & browsers</li>
        <li>Automatic HD cover resolution, dynamic palette extraction & playback control</li>
        <li>Built-in <b>WebDAV</b> & playlist gallery support</li>
      </ul>
    </td>
    <td width="50%" valign="top">
      <h3>🎨 Share Card Studio & Gift Box</h3>
      Turn any track into a collectible visual artifact:
      <ul>
        <li><b>Share Card Studio</b> for high-resolution song & lyrics posters</li>
        <li>Embedded <b>Vector QR Code</b> generation</li>
        <li><b>Music Gift Box</b> to seal and unseal blind-box musical gifts</li>
      </ul>
    </td>
  </tr>
</table>

---

## 🏗 Architecture

Spinora separates native Windows presentation from GPU rendering and OS integration through a clean FFI boundary (`spinora_core.dll`):

```mermaid
flowchart LR
  subgraph UI["WinUI 3 App (.NET 10 · win-x64)"]
    A[MainWindow & Dynamic Island]
    B[LiquidGlassControl & Atrium Motion]
    C[Lyrics & Share Card Studio]
    D[NativeCore FFI Bridge]
    A --- D
    B --- D
    C --- D
  end

  subgraph Core["Rust Native Core (spinora_core.dll)"]
    L0[L0 · Event Bus / Config / FFI]
    L1[L1 · Windows SMTC / Lyrics / WebDAV / OAuth]
    L2[L2 · wgpu + Direct3D 11 / Atrium Glass HLSL]
    L3[L3 · 3D Carriers WGSL / Springs / Palette]
    L6[L6 · Poster Exporter & Gift Box]
    L0 --- L1
    L0 --- L2
    L2 --- L3
    L0 --- L6
  end

  D <-->|C ABI FFI| L0
```

### Repository Structure

| Path | Description |
| :--- | :--- |
| `Windows spinora/app/` | WinUI 3 (.NET 10 / Windows App SDK 2.2 + Win2D) desktop UI layer |
| `Windows spinora/core/` | Rust (`edition = 2024`, `wgpu`, `windows-rs`) rendering & media engine (`spinora_core`) |
| `assets/` | Application icons and static visual assets |
| `.github/workflows/` | Automated Rust + WinUI 3 CI/CD release & code review pipelines |

---

## 🛠 Building from Source

### Prerequisites

- **OS**: Windows 10 / 11 (`x64`, Build `22621+`)
- **Rust**: `1.90+` ([rustup.rs](https://rustup.rs/))
- **.NET SDK**: `.NET 10 SDK` ([dotnet.microsoft.com](https://dotnet.microsoft.com/)) with Windows App SDK 2.2 build tools

### Quick Build

```powershell
# 1. Build the Rust native core (outputs spinora_core.dll)
cd "Windows spinora/core"
cargo build --release

# 2. Build the WinUI 3 desktop application
cd "../app"
dotnet build -c Release -p:Platform=x64
```

<details>
<summary><b>Publish a self-contained portable package</b></summary>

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

- **Liquid Glass Architecture & Shaders** — Spinora's Windows 11 Liquid Glass implementation (real-time backdrop refraction HLSL shaders, corner profiles, adaptive ink contrast advisor, and spring motion architecture) is inspired by and references **[wynter-yaxley/atrium-desktop](https://github.com/wynter-yaxley/atrium-desktop)** (MIT License). Huge thanks to the author for open-sourcing the native Windows glass desktop architecture and feasibility research!
- **Core Ecosystem** — Powered by [wgpu](https://wgpu.rs/), [windows-rs](https://github.com/microsoft/windows-rs), [WinUI 3 / Windows App SDK](https://github.com/microsoft/WindowsAppSDK), and [Win2D](https://github.com/microsoft/Win2D).

---

## 🔐 Code Signing & Privacy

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
