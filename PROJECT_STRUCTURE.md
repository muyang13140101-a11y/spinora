# 💿 Spinora · 项目目录结构与工程架构说明

欢迎使用 **Spinora（3D CD / 唱机 / 动态黑胶视觉播放器）**。本项目已完成 **Tauri v2 + Rust 原生微内核** 重构，同时兼具完整的 **Electron 系统级增强环境**。

---

## 📁 目录分类与职责

```text
D:\Spotify 3D CD\
├── 📂 release/                 # 【最终打包产物】优化后的纯原生 Windows 发布包（首选）
│   ├── 📂 installer/           # 标准 Windows 安装向导 (Spinora_Windows_x64_Setup.exe, 仅 2.44 MB)
│   └── 📂 standalone/          # 纯绿色单文件版 (Spinora.exe, 仅 9.5 MB，双击即运行)
│
├── 📂 src/                     # 【核心业务逻辑】3D 物理模型、着色器、歌词、色彩引擎
│   ├── app.js                 # 核心应用主控制器 (状态机、全屏响应、动效循环)
│   ├── cdModel.js             # Three.js 4款 3D 唱机物理模型 (CD/留声机/黑胶/磁带)
│   ├── dynamicCoverEngine.js  # Apple Music 级 2.5D 视差与无边光学羽化着色器
│   ├── lyricsService.js       # 滚动歌词、时间轴同步与字体排版引擎
│   ├── lyricsShare.js         # 16:9 沉浸实况与海报分享工坊
│   ├── colorExtractor.js      # 封面智能取色与背景深色阶自适应系统
│   ├── chineseConverter.js    # 简繁体转换字典
│   ├── spotifyService.js      # Spotify Connect 双轨时钟与 SMTC 同步引擎
│   └── 📂 shaders/            # WebGL GLSL 专用着色器源码
│
├── 📂 src-tauri/               # 【原生内核】Tauri v2 + Rust 高性能 Windows 底座
│   ├── 📂 src/lib.rs          # Rust 原生托盘、OAuth 服务端、Windows 窗口管理
│   ├── 📂 icons/              # Windows 原生高分屏图标资源 (.ico, .png)
│   ├── Cargo.toml             # Rust 依赖清单
│   └── tauri.conf.json        # 窗口无边框、阴影、尺寸约束与打包配置
│
├── 📂 assets/                  # 【静态素材】高清唱片纹理、应用图标、任务栏微图标
│   ├── icon.png               # 高清程序主图标
│   ├── icon.svg               # 矢量母稿
│   └── 📂 icons/              # 任务栏缩略图控制栏按钮素材 (prev/play/pause/next)
│
├── 📂 dist/                    # 【构建输出】前端代码 esbuild 打包编译结果 (bundle.js)
├── 📂 web-dist/                # 【隔离资产】Tauri v2 打包所需的纯净前端静态资产
├── 📂 release-builds/          # 【传统版本】Electron 架构备用免安装解压包
│
├── index.html                 # 主视窗结构与液态玻璃流体样式表
├── tauri-bridge.js            # Tauri 与 Electron 双模无感适配兼容桥
├── sync_web_dist.js           # 静态资产自动化打包与同步脚本
├── main.js                    # Electron 备用主进程
├── preload.js                 # Electron 预加载脚本
└── package.json               # Node.js 工程配置与命令入口
```

---

## 🚀 两种运行与发布模式说明

### 1. 纯正原生版（Tauri v2 + Rust，推荐 ⭐⭐⭐⭐⭐）
* **安装包**：`release\installer\Spinora_Windows_x64_Setup.exe` (仅 **2.44 MB**)
* **绿色版**：`release\standalone\Spinora.exe` (仅 **9.5 MB**)
* **特性**：
  * **0 浏览器包袱**：彻底摆脱 Chromium，无多余子进程，内存占用降至 40~70MB。
  * **极速秒开**：直接调用 Windows 系统原生硬件加速合成。
  * **原生系统托盘**：常驻右下角，右键菜单控制切歌、模式切换与置顶。

### 2. 传统兼容版（Electron 架构备用）
* **路径**：`release-builds\Spotify 3D CD Visualizer-win32-x64\`
* **特性**：内置完整 Chromium 内核，适合在未安装 WebView2 运行时的特殊精简版旧系统中使用。

---

## 🛠️ 常用开发与构建指令

在项目根目录下运行：
* `npm run build`：单独编译前端 JS 打包文件至 `dist/bundle.js`
* `node sync_web_dist.js`：编译前端并将全部素材同步到 `web-dist/`
* `npx tauri build`：编译输出最终优化的 Rust 原生安装包与单文件 `.exe`

