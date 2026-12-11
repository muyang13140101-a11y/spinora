<div align="center">

<p>
  🌐 <a href="./README.md">English</a> &nbsp;|&nbsp;
  <b>简体中文</b> &nbsp;|&nbsp;
  <a href="./README.ja.md">日本語</a> &nbsp;|&nbsp;
  <a href="./README.es.md">Español</a>
</p>

<img src="./assets/hero-banner.svg" width="100%" alt="AuraDisc (流光碟) - Windows 原生 3D 音乐可视化与液态玻璃歌词舞台" />

<br />

<p>
  <a href="https://github.com/muyang13140101-a11y/AuraDisc/releases">
    <img src="https://img.shields.io/github/v/release/muyang13140101-a11y/AuraDisc?include_prereleases&style=for-the-badge&logo=github&color=6366F1" alt="最新版本" />
  </a>
  <a href="https://github.com/muyang13140101-a11y/AuraDisc/actions/workflows/release.yml">
    <img src="https://img.shields.io/github/actions/workflow/status/muyang13140101-a11y/AuraDisc/release.yml?style=for-the-badge&logo=githubactions&label=Build" alt="构建状态" />
  </a>
  <img src="https://img.shields.io/badge/Windows%2010%2F11-x64-0078D4?style=for-the-badge&logo=windows11&logoColor=white" alt="Windows 10/11 x64" />
  <a href="./LICENSE">
    <img src="https://img.shields.io/badge/License-MIT-22C55E?style=for-the-badge" alt="MIT 开源协议" />
  </a>
</p>

<p>
  <a href="https://github.com/muyang13140101-a11y/AuraDisc/releases/latest"><b>⬇️ 下载最新版</b></a> •
  <a href="#-实机预览画廊">实机预览</a> •
  <a href="#-核心特性">核心特性</a> •
  <a href="#-技术架构">技术架构</a> •
  <a href="#-从源码构建">从源码构建</a> •
  <a href="#-开源致谢">开源致谢</a>
</p>

<br />

<img src="./assets/screenshots/preview-cd.png" alt="流光碟 AuraDisc Windows 11 实机预览" width="100%" />

<sub><i>Windows 11 实机直截 —— 3D 亚克力 CD 盒、Atrium 液态玻璃交互栏、Windows SMTC 实时同步与光学弥散歌词。</i></sub>

</div>

---

## 🎧 全平台播放器无缝同步

基于原生 Rust **Windows SMTC（`GlobalSystemMediaTransportControls`）** 构建，完全独立于特定播放器，无需安装任何浏览器扩展或第三方插件：

<p align="center">
  <img src="https://img.shields.io/badge/Spotify-1DB954?style=flat-square&logo=spotify&logoColor=white" alt="Spotify" />
  <img src="https://img.shields.io/badge/Apple%20Music-FA243C?style=flat-square&logo=applemusic&logoColor=white" alt="Apple Music" />
  <img src="https://img.shields.io/badge/网易云音乐-C20C0C?style=flat-square&logo=neteasecloudmusic&logoColor=white" alt="网易云音乐" />
  <img src="https://img.shields.io/badge/QQ%20音乐-31C27C?style=flat-square&logo=qq&logoColor=white" alt="QQ 音乐" />
  <img src="https://img.shields.io/badge/TIDAL-000000?style=flat-square&logo=tidal&logoColor=white" alt="TIDAL" />
  <img src="https://img.shields.io/badge/酷狗%20%2F%20本地%20%2F%20网页播放器-4F46E5?style=flat-square" alt="酷狗与本地网页播放器" />
</p>

---

## 🖼️ 实机预览画廊

<table>
  <tr>
    <td width="50%" align="center">
      <img src="./assets/screenshots/preview-gramophone.png" alt="3D 复古黄铜留声机" width="100%" />
      <br />
      <b>📯 复古黄铜留声机（Brass Gramophone）</b><br />
      <sub>古典号角建模、温润木质底座、金属 PBR 光照与实时滚动歌词。</sub>
    </td>
    <td width="50%" align="center">
      <img src="./assets/screenshots/preview-vinyl.png" alt="3D 黑胶唱机" width="100%" />
      <br />
      <b>⚫ 黑胶唱机（Hi-Fi Vinyl Turntable）</b><br />
      <sub>半透明防尘罩、唱臂物理贴合、频闪转盘与光晕虚化歌词。</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="./assets/screenshots/preview-cassette.png" alt="3D 双轴磁带机" width="100%" />
      <br />
      <b>📼 透明双轴磁带机（Dual-Reel Cassette Deck）</b><br />
      <sub>透明复古磁带外壳、双卷轴同步转动与中心专辑视窗。</sub>
    </td>
    <td width="50%" align="center">
      <img src="./assets/screenshots/preview-dynamic-cover.png" alt="动态封面模式" width="100%" />
      <br />
      <b>🎞️ 动态封面（Dynamic Motion Cover）</b><br />
      <sub>单层 Win2D 整屏统一画布，实时动态镜像渐变与无界歌词。</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="./assets/screenshots/preview-share-poster.png" alt="单曲分享中心与海报工作室" width="100%" />
      <br />
      <b>🎨 单曲分享中心（Share Card Studio）</b><br />
      <sub>1400×1400 无损原图导出、全平台直达链接、文案模板与分享海报生成。</sub>
    </td>
    <td width="50%" align="center">
      <img src="./assets/screenshots/preview-immersion.png" alt="纯净沉浸舞台" width="100%" />
      <br />
      <b>✨ 纯净沉浸舞台（Auto-Hide Immersive Stage）</b><br />
      <sub>控制栏静默隐去，只留 3D 物理光盘与全屏歌词的纯粹声学时刻。</sub>
    </td>
  </tr>
</table>

---

## ✨ 核心特性

### 💿 五大 3D 物理交互介质
所有载体均由 **Rust `wgpu` + WGSL PBR 着色器** 在 GPU 原生实时渲染：

| 模式 | 亮点特性 |
| :--- | :--- |
| **💿 亚克力 CD 盒** | 实时全息彩虹衍射着色器、可交互开合仪式与物理惯性旋转 |
| **📯 黄铜留声机** | 经典号角几何建模、金属 PBR 高光与暖色声学舞台光影 |
| **⚫ 黑胶唱机** | 唱片微沟槽高光、物理唱臂联动与细腻黑胶转动惯量 |
| **📼 双轴磁带机** | 双卷轴同步运转、半透明磨砂外壳细节与复古磁带质感 |
| **🎞️ 动态封面** | 全屏动态专辑流光画布与平滑自适应色彩提取 |

### 🫧 Windows 11 原生美学与生态扩展
<table>
  <tr>
    <td width="50%" valign="top">
      <h4>🫧 液态玻璃、灵动岛与自定义应用图标</h4>
      <ul>
        <li>基于自定义 HLSL 着色器（<code>atrium_glass.hlsl</code>）的实时背景折射</li>
        <li>悬浮<b>灵动岛</b>迷你播放器与轻量级系统托盘控制</li>
        <li>内置 <b>4 款官方高清图标</b>（流光 CD / CD 盒子 / 留声机 / 磁带）并支持在设置中<b>自定义本地图标</b>（实时同步任务栏、窗口与托盘）</li>
      </ul>
    </td>
    <td width="50%" valign="top">
      <h4>🎨 分享海报工作室与音乐礼物盒</h4>
      <ul>
        <li>一键导出带矢量二维码的高清<b>歌曲 / 歌词分享海报</b></li>
        <li><b>音乐礼物盒</b>：封存正在听的曲目或拆开音乐盲盒</li>
        <li>内置<b>同步歌词</b>（支持繁简转换）、我的歌单画廊与 <b>WebDAV</b> 同步</li>
      </ul>
    </td>
  </tr>
</table>

---

## 🏗️ 技术架构

**流光碟（AuraDisc）** 通过简洁的 C ABI FFI 边界，将 Windows 原生 UI 层与 Rust GPU 渲染及系统媒体内核彻底解耦：

<div align="center">
  <img src="./assets/architecture-animated.svg" width="100%" alt="流光碟 AuraDisc WinUI 3 与 Rust 内核架构图" />
</div>

| 目录 | 说明 |
| :--- | :--- |
| `Windows spinora/app/` | WinUI 3（`.NET 10` / Windows App SDK 2.2 + Win2D）桌面交互层 |
| `Windows spinora/core/` | Rust（`edition = 2024`, `wgpu`, `windows-rs`）渲染与系统媒体内核 |
| `assets/` | 品牌 SVG 图标（`icon.svg`）、动态 Hero、实机截图与动画资源 |
| `.github/workflows/` | 自动化 Rust + WinUI 3 CI/CD 发布、CodeQL 安全扫描与代码审查 |

---

## 📦 下载与安装

前往 **[GitHub Releases](https://github.com/muyang13140101-a11y/AuraDisc/releases)** 下载最新 Windows x64 版本：

- **`Spinora_Windows_x64_Setup.exe`** — 向导式安装程序（自动创建开始菜单与桌面快捷方式）
- **`SpinoraNative_Win64.zip`** — 绿色免安装自包含压缩包（解压即运行）

---

## 🛠️ 从源码构建

### 环境要求
- **系统**：Windows 10 / 11（`x64`, Build `22621+`）
- **Rust**：`1.90+`（[rustup.rs](https://rustup.rs/)）
- **.NET SDK**：`.NET 10 SDK`（[dotnet.microsoft.com](https://dotnet.microsoft.com/)）及 Windows App SDK 2.2 构建工具

```powershell
# 1. 编译 Rust 原生内核（生成 spinora_core.dll）
cd "Windows spinora/core"
cargo build --release

# 2. 编译 WinUI 3 桌面应用
cd "../app"
dotnet build -c Release -p:Platform=x64
```

<details>
<summary><b>打包独立便携版（Self-Contained）</b></summary>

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

## 🙏 开源致谢

- **液态玻璃架构与着色器**：本项目在 Windows 11 液态玻璃实现上（实时背景折射 HLSL 着色器、圆角轮廓、自适应对比度及弹簧动效架构）参考并受启发于 **[wynter-yaxley/atrium-desktop](https://github.com/wynter-yaxley/atrium-desktop)**（MIT 协议）。衷心感谢原作者开源 Windows 原生玻璃桌面架构与技术探索！
- **核心生态**：感谢 [wgpu](https://wgpu.rs/)、[windows-rs](https://github.com/microsoft/windows-rs)、[WinUI 3 / Windows App SDK](https://github.com/microsoft/WindowsAppSDK) 与 [Win2D](https://github.com/microsoft/Win2D)。

---

## 🔐 代码签名与隐私政策

### 代码签名声明

本项目免费代码签名服务由 [SignPath.io](https://signpath.io/) 提供，数字证书由 [SignPath Foundation](https://signpath.org/) 颁发。

| 角色 | 维护者 |
| :--- | :--- |
| **Authors** | [@muyang13140101-a11y](https://github.com/muyang13140101-a11y) |
| **Reviewers** | [@muyang13140101-a11y](https://github.com/muyang13140101-a11y) |
| **Approvers** | [@muyang13140101-a11y](https://github.com/muyang13140101-a11y) |

所有项目维护者均已在 GitHub 与 SignPath 开启双重身份验证（MFA）。

### 隐私政策

除非用户或安装/操作人员明确主动请求，本程序不会向任何其他网络系统传输任何信息。完整说明请参阅 [PRIVACY.md](./PRIVACY.md)。

---

## 📄 开源协议

基于 [MIT License](./LICENSE) 开源（OSI 认证，无双重商业授权）。

---

<div align="center">

<p align="center"><a href="https://github.com/muyang13140101-a11y" title="访问 @muyang13140101-a11y 的 GitHub"><img src="./assets/ocean-left-muyang.svg" width="50%" alt="@muyang13140101-a11y - 流光碟 AuraDisc 作者" /></a><a href="https://github.com/wynter-yaxley" title="访问 @wynter-yaxley 的 GitHub (Atrium Desktop)"><img src="./assets/ocean-right-wynter.svg" width="50%" alt="@wynter-yaxley - Atrium Desktop 液态玻璃参考" /></a></p>

</div>
