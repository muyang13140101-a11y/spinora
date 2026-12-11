<div align="center">

<p>
  🌐 <a href="./README.md">English</a> &nbsp;|&nbsp;
  <a href="./README.zh-CN.md">简体中文</a> &nbsp;|&nbsp;
  <a href="./README.ja.md">日本語</a> &nbsp;|&nbsp;
  <b>Español</b>
</p>

<img src="./assets/hero-banner.svg" width="100%" alt="AuraDisc (流光碟) - Visualizador de Música 3D Nativo para Windows &amp; Liquid Glass" />

<br />

<p>
  <a href="https://github.com/muyang13140101-a11y/AuraDisc/releases">
    <img src="https://img.shields.io/github/v/release/muyang13140101-a11y/AuraDisc?include_prereleases&style=for-the-badge&logo=github&color=6366F1" alt="Última versión" />
  </a>
  <a href="https://github.com/muyang13140101-a11y/AuraDisc/actions/workflows/release.yml">
    <img src="https://img.shields.io/github/actions/workflow/status/muyang13140101-a11y/AuraDisc/release.yml?style=for-the-badge&logo=githubactions&label=Build" alt="Estado de compilación" />
  </a>
  <img src="https://img.shields.io/badge/Windows%2010%2F11-x64-0078D4?style=for-the-badge&logo=windows11&logoColor=white" alt="Windows 10/11 x64" />
  <a href="./LICENSE">
    <img src="https://img.shields.io/badge/License-MIT-22C55E?style=for-the-badge" alt="Licencia MIT" />
  </a>
</p>

<p>
  <a href="https://github.com/muyang13140101-a11y/AuraDisc/releases/latest"><b>⬇️ Descargar</b></a> •
  <a href="#-galería-en-vivo">Vista previa</a> •
  <a href="#-características">Características</a> •
  <a href="#-arquitectura">Arquitectura</a> •
  <a href="#-compilar-desde-el-código-fuente">Compilación</a> •
  <a href="#-agradecimientos">Agradecimientos</a>
</p>

<br />

<img src="./assets/screenshots/preview-cd.png" alt="AuraDisc Vista previa en Windows 11" width="100%" />

<sub><i>Captura real en Windows 11 — Estuche de CD acrílico 3D, interfaz Atrium Liquid Glass, sincronización SMTC y letras sincronizadas.</i></sub>

</div>

---

## 🎧 Compatible con tu reproductor favorito

Impulsado por **Windows SMTC (`GlobalSystemMediaTransportControls`)** en Rust nativo, sin extensiones ni plugins externos:

<p align="center">
  <img src="https://img.shields.io/badge/Spotify-1DB954?style=flat-square&logo=spotify&logoColor=white" alt="Spotify" />
  <img src="https://img.shields.io/badge/Apple%20Music-FA243C?style=flat-square&logo=applemusic&logoColor=white" alt="Apple Music" />
  <img src="https://img.shields.io/badge/NetEase%20Cloud%20Music-C20C0C?style=flat-square&logo=neteasecloudmusic&logoColor=white" alt="NetEase Cloud Music" />
  <img src="https://img.shields.io/badge/QQ%20Music-31C27C?style=flat-square&logo=qq&logoColor=white" alt="QQ Music" />
  <img src="https://img.shields.io/badge/TIDAL-000000?style=flat-square&logo=tidal&logoColor=white" alt="TIDAL" />
  <img src="https://img.shields.io/badge/Kugou%20%2F%20Local%20%2F%20Web-4F46E5?style=flat-square" alt="Reproductores locales y web" />
</p>

---

## 🖼️ Galería en vivo

<table>
  <tr>
    <td width="50%" align="center">
      <img src="./assets/screenshots/preview-gramophone.png" alt="Gramófono 3D" width="100%" />
      <br />
      <b>📯 Gramófono de Latón</b><br />
      <sub>Bocina clásica, base de madera cálida, sombreado PBR metálico y letras sincronizadas.</sub>
    </td>
    <td width="50%" align="center">
      <img src="./assets/screenshots/preview-vinyl.png" alt="Tocadiscos de Vinilo 3D" width="100%" />
      <br />
      <b>⚫ Tocadiscos Hi-Fi</b><br />
      <sub>Cubierta acrílica translúcida, brazo fonocaptor físico y plato estroboscópico.</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="./assets/screenshots/preview-cassette.png" alt="Casete 3D" width="100%" />
      <br />
      <b>📼 Reproductor de Casete</b><br />
      <sub>Carcasa translúcida retro con carretes dobles sincronizados y portada integrada.</sub>
    </td>
    <td width="50%" align="center">
      <img src="./assets/screenshots/preview-dynamic-cover.png" alt="Portada Dinámica" width="100%" />
      <br />
      <b>🎞️ Portada Dinámica</b><br />
      <sub>Lienzo Win2D unificado a pantalla completa con degradado en tiempo real.</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="./assets/screenshots/preview-share-poster.png" alt="Estudio de Tarjetas" width="100%" />
      <br />
      <b>🎨 Estudio de Tarjetas para Compartir</b><br />
      <sub>Exportación de portadas 1400×1400 sin pérdida, enlaces multiplataforma y pósteres.</sub>
    </td>
    <td width="50%" align="center">
      <img src="./assets/screenshots/preview-immersion.png" alt="Modo Inmersivo" width="100%" />
      <br />
      <b>✨ Escenario Inmersivo</b><br />
      <sub>Los controles se ocultan suavemente para disfrutar solo del disco 3D y las letras.</sub>
    </td>
  </tr>
</table>

---

## ✨ Características

- **5 Formatos Físicos 3D**: Renderizados en GPU con **Rust `wgpu` + shaders WGSL PBR** (CD acrílico, gramófono, vinilo, casete y portada dinámica).
- **Liquid Glass e Isla Dinámica**: Refracción de fondo en tiempo real mediante shaders HLSL (`atrium_glass.hlsl`), contraste adaptativo y mini-reproductor flotante.
- **Estudio de Pósteres y Caja de Regalo Musical**: Exporta pósteres con códigos QR vectoriales y comparte canciones.

---

## 🏗️ Arquitectura

<div align="center">
  <img src="./assets/architecture-animated.svg" width="100%" alt="Arquitectura de AuraDisc WinUI 3 y Rust Core" />
</div>

---

## 📦 Descarga y compilación

Descarga la última versión en **[GitHub Releases](https://github.com/muyang13140101-a11y/AuraDisc/releases)**.

```powershell
# 1. Compilar el núcleo nativo en Rust
cd "Windows spinora/core"
cargo build --release

# 2. Compilar la aplicación WinUI 3
cd "../app"
dotnet build -c Release -p:Platform=x64
```

---

## 🙏 Agradecimientos

- **Arquitectura Liquid Glass y Shaders** — La implementación de Liquid Glass en Windows 11 está inspirada y toma como referencia **[wynter-yaxley/atrium-desktop](https://github.com/wynter-yaxley/atrium-desktop)** (Licencia MIT).
- **Ecosistema** — [wgpu](https://wgpu.rs/), [windows-rs](https://github.com/microsoft/windows-rs), [WinUI 3 / Windows App SDK](https://github.com/microsoft/WindowsAppSDK) y [Win2D](https://github.com/microsoft/Win2D).

---

## 🔐 Firma de código, privacidad y licencia

- **Code Signing**: Free code signing provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).
- **Privacidad**: Consulta [PRIVACY.md](./PRIVACY.md).
- **Licencia**: [MIT License](./LICENSE).

---

<div align="center">

<p align="center"><a href="https://github.com/muyang13140101-a11y" title="@muyang13140101-a11y"><img src="./assets/ocean-left-muyang.svg" width="50%" alt="@muyang13140101-a11y - Creator of AuraDisc" /></a><a href="https://github.com/wynter-yaxley" title="@wynter-yaxley"><img src="./assets/ocean-right-wynter.svg" width="50%" alt="@wynter-yaxley - Atrium Desktop" /></a></p>

</div>
