# Spinora · Native Windows 3D Music Visualizer & Lyrics Studio

Spinora (`v4.0.0-alpha.1`) is a free, open-source, non-commercial Windows 10/11 desktop 3D music visualizer and lyrics studio built with **WinUI 3 (.NET 10 / Windows App SDK 2.2 + Win2D)** and a pure native **Rust** rendering & media core (**wgpu**, **Direct3D 11 / DXGI**, and **Windows SMTC**).

## Key Features

- **Pure Native Windows Architecture (`Windows spinora/`)**:
  - **UI Layer (`Windows spinora/app/`)**: WinUI 3 + Win2D with Liquid Glass surfaces, Dynamic Island mini-player, synced lyrics overlay, playlist gallery, Share Card Studio (song & lyrics poster generator with vector QR codes), and system tray integration.
  - **Native Core (`Windows spinora/core/`)**: Rust `cdylib` (`spinora_core`) powered by `wgpu`, `glam`, and `windows-rs` for hardware-accelerated 3D rendering and low-overhead system media integration.
- **Universal Windows Music App Sync (SMTC)**: Native Rust integration with Windows `GlobalSystemMediaTransportControls` supporting Spotify, NetEase Cloud Music, QQ Music, Kugou, Apple Music, TIDAL, and local/browser players—with thumbnail extraction and playback controls.
- **Music Gift Box & Share Studio**: Unseal/seal musical gifts, preview artwork in 3D, and export high-resolution song & lyrics share cards.

## Repository Layout

- `Windows spinora/app/` — WinUI 3 (.NET 10 / `win-x64`) desktop application
- `Windows spinora/core/` — Rust (`edition = 2024`, `wgpu` + `windows`) native core library (`spinora_core`)
- `assets/` — Application icons and visual assets
- `.github/workflows/` — CI/CD and code review workflows

## Building from Source

Prerequisites:
- Windows 10/11 (`x64`, build 22621+)
- [Rust](https://rustup.rs/) (`1.90+`)
- [.NET 10 SDK](https://dotnet.microsoft.com/) with Windows App SDK 2.2 build tools

```powershell
# 1. Build the Rust native core (spinora_core.dll)
cd "Windows spinora/core"
cargo build --release

# 2. Build or run the WinUI 3 app
cd "../app"
dotnet build -c Release -p:Platform=x64
```

---

## Code Signing Policy

Free code signing provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

### Team Roles

- **Authors**: [@muyang13140101-a11y](https://github.com/muyang13140101-a11y)
- **Reviewers**: [@muyang13140101-a11y](https://github.com/muyang13140101-a11y)
- **Approvers**: [@muyang13140101-a11y](https://github.com/muyang13140101-a11y)

All project maintainers enforce Multi-Factor Authentication (MFA) on both GitHub and SignPath.

## Privacy Policy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it. See [PRIVACY.md](./PRIVACY.md) for full details.

## License

Licensed under the [MIT License](./LICENSE) (OSI-approved, no dual commercial licensing).
