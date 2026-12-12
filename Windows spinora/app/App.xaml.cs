using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using System.Text.Json;
using WinRT.Interop;

namespace SpinoraNative;

public partial class App : Application
{
    private MainWindow? _mainWindow;
    public IntPtr MainWindowHandle => _mainWindow != null ? WindowNative.GetWindowHandle(_mainWindow) : IntPtr.Zero;
    private DynamicIslandWindow? _islandWindow;
    private bool _islandVisible;
    private TrayIconService? _tray;
    private AlbumColorPalette _latestPalette = ColorExtractor.DefaultPalette;
    private string _islandGlassMode = "dxgi_refract";

    public App()
    {
        try { Environment.CurrentDirectory = AppContext.BaseDirectory; } catch { }
        AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
        {
            try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "spinora_native_crash.txt"), ex.ExceptionObject?.ToString() ?? "unknown"); } catch { }
        };
        UnhandledException += (_, ex) =>
        {
            try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "spinora_native_crash.txt"), $"{ex.Message}\n{ex.Exception}"); } catch { }
        };
        InitializeComponent();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        if (Environment.GetCommandLineArgs().Any(a => string.Equals(a, "--self-test-share", StringComparison.OrdinalIgnoreCase)))
        {
            int rc = await ShareSelfTestRunner.RunAsync();
            Environment.Exit(rc);
            return;
        }
        if (Environment.GetCommandLineArgs().Any(a => string.Equals(a, "--self-test-cache", StringComparison.OrdinalIgnoreCase)))
        {
            int rc = await MediaCacheManager.RunSelfTestAsync();
            Environment.Exit(rc);
            return;
        }

        int initRc = NativeCore.spinora_l0_init(null);
        if (initRc == 1)
        {
            Environment.Exit(0);
            return;
        }

        // 1. Pre-warm D3D11 LiquidGlass (DXBC shader cache) & wgpu DX12 3D stage IN PARALLEL
        //    BEFORE MainWindow XAML even begins parsing — cuts cold-start latency dramatically!
        var glassInitTask = Task.Run(() => NativeCore.spinora_glass_init());
        var stageInitTask = Task.Run(() =>
        {
            NativeCore.spinora_l2_init_dx12();
            return NativeCore.spinora_l3_init_scene(MainWindow.InitialStageTexWidth, MainWindow.InitialStageTexHeight);
        });

        LoadIslandGlassModeFromConfig();

        // 2. Construct & Activate MainWindow directly (eliminates slow dual-Window SplashWindow overhead!)
        _mainWindow = new MainWindow();
        var hwnd = WindowNative.GetWindowHandle(_mainWindow);
        AppIconManager.ApplyToWindow(hwnd);
        _mainWindow.CenterDefaultStartupBounds();
        _mainWindow.Activate();

        // 3. Await the already-running parallel GPU tasks & reveal UI immediately (zero 650ms artificial sleep!)
        await _mainWindow.InitializeAsync(glassInitTask, stageInitTask);
        await _mainWindow.FadeOutBootSplashAsync(0.0);

        // 4. Defer non-critical background services until after the first interactive frame
        _ = Task.Run(() => NativeCore.spinora_l1_start_oauth_listener(8888));

        string[] cliArgs = Environment.GetCommandLineArgs();
        for (int i = 0; i < cliArgs.Length - 1; i++)
        {
            if (string.Equals(cliArgs[i], "--self-verify-screenshots", StringComparison.OrdinalIgnoreCase))
            {
                await _mainWindow.RunSelfVerifyScreenshotsAsync(cliArgs[i + 1]);
                Environment.Exit(0);
                return;
            }
            if (string.Equals(cliArgs[i], "--self-verify-island", StringComparison.OrdinalIgnoreCase))
            {
                await RunSelfVerifyIslandStressAsync(cliArgs[i + 1]);
                Environment.Exit(0);
                return;
            }
        }

        _tray = new TrayIconService(
            hwnd,
            onShow: () => _mainWindow.DispatcherQueue.TryEnqueue(() => _mainWindow.Activate()),
            onMediaCmd: cmd => NativeCore.ConsumeUtf8(NativeCore.spinora_l1_smtc_query_json(cmd, null)),
            onExit: () =>
            {
                _tray?.Dispose();
                Environment.Exit(0);
            });
        AppIconManager.IconChanged += () =>
        {
            _mainWindow?.DispatcherQueue.TryEnqueue(() =>
            {
                if (_mainWindow != null)
                {
                    var h = WindowNative.GetWindowHandle(_mainWindow);
                    AppIconManager.ApplyToWindow(h);
                }
                _tray?.UpdateIcon(AppIconManager.GetActiveIcoPath());
            });
        };
    }

    public void ToggleIsland(string title, string artist, bool isPlaying = false, long posMs = 0, long durMs = 0, ImageSource? thumb = null, string activeLyric = "")
    {
        if (_islandWindow == null)
        {
            _islandWindow = new DynamicIslandWindow();
            _islandWindow.SetGlassMode(_islandGlassMode);
            _islandWindow.ShowMainRequested += () => _mainWindow?.DispatcherQueue.TryEnqueue(() => _mainWindow.Activate());
            _islandWindow.HideRequested += () => _islandVisible = false;
        }

        if (_islandVisible)
        {
            _islandWindow.HideIsland();
            _islandVisible = false;
            return;
        }

        _islandWindow.SetGlassMode(_islandGlassMode);
        _islandWindow.UpdatePalette(_latestPalette);
        _islandWindow.UpdateTrack(title, artist, isPlaying, posMs, durMs, thumb, activeLyric);
        _islandWindow.ShowIsland();
        _islandVisible = true;
    }

    public void UpdateIslandIfOpen(string title, string artist, bool isPlaying, long posMs, long durMs, ImageSource? thumb = null, string activeLyric = "")
    {
        if (_islandWindow != null && _islandVisible)
        {
            _islandWindow.UpdatePalette(_latestPalette);
            _islandWindow.UpdateTrack(title, artist, isPlaying, posMs, durMs, thumb, activeLyric);
        }
    }

    public void UpdateIslandPalette(AlbumColorPalette pal)
    {
        _latestPalette = pal;
        _islandWindow?.UpdatePalette(pal);
    }

    public void ApplyIslandGlassMode(string mode)
    {
        _islandGlassMode = string.Equals(mode, "acrylic", StringComparison.OrdinalIgnoreCase) ? "acrylic" : "dxgi_refract";
        _islandWindow?.SetGlassMode(_islandGlassMode);
    }

    public void ApplyLyricStyle(string fontFamily, string colorTheme, string scrollAnim, string activeAnim, string latinFontFamily = "Segoe UI Variable Display")
    {
        _mainWindow?.ApplyLyricStyle(fontFamily, colorTheme, scrollAnim, activeAnim, latinFontFamily);
    }

    private async Task RunSelfVerifyIslandStressAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var log = new List<string>();

        static void ForceFullGc()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        // Phase 1: Rapidly toggle Top-Bar Dynamic Island button 7 times (Open -> Hide -> Open -> Hide -> Open -> Hide -> Open)
        // with forced full GC after every toggle to verify zero Compositor / SystemBackdrop / hidden-SIS race!
        for (int i = 1; i <= 7; i++)
        {
            ToggleIsland("Harder, Better, Faster, Stronger", "Daft Punk", isPlaying: true, posMs: 64_000, durMs: 224_000, thumb: null, activeLyric: "Work it harder, make it better");
            ForceFullGc();
            await Task.Delay(i % 2 == 0 ? 140 : 260);
            log.Add($"toggle_{i}: visible={_islandVisible}");
        }

        if (_islandWindow == null || !_islandVisible)
        {
            throw new InvalidOperationException("DynamicIslandWindow failed to remain open after odd toggle count");
        }

        await Task.Delay(350);
        await _islandWindow.CaptureIslandPngAsync(Path.Combine(outDir, "island_1_compact.png"));

        // Phase 2: Click capsule 6 times (including rapid mid-spring double-clicks + full expand/collapse cycles + GC!)
        // 2a. Expand fully and capture
        _islandWindow.SimulateCapsuleClickForVerify();
        ForceFullGc();
        await Task.Delay(680);
        log.Add($"click_expand_1: pos={_islandWindow.CurrentSpringPos:F3}");
        await _islandWindow.CaptureIslandPngAsync(Path.Combine(outDir, "island_2_expanded.png"));

        // 2b. Collapse fully (the exact 2nd click scenario!) + forced GC!
        _islandWindow.SimulateCapsuleClickForVerify();
        ForceFullGc();
        await Task.Delay(680);
        log.Add($"click_collapse_2: pos={_islandWindow.CurrentSpringPos:F3}");

        // 2c. Rapid mid-animation double/quadruple clicks (120ms apart while spring is in motion!)
        for (int c = 3; c <= 6; c++)
        {
            _islandWindow.SimulateCapsuleClickForVerify();
            ForceFullGc();
            await Task.Delay(130);
            log.Add($"rapid_click_{c}: pos={_islandWindow.CurrentSpringPos:F3}");
        }
        await Task.Delay(650);

        // Phase 3: Live mode switch dxgi_refract -> acrylic -> dxgi_refract while open + click twice more
        ApplyIslandGlassMode("acrylic");
        ForceFullGc();
        await Task.Delay(260);
        ApplyIslandGlassMode("dxgi_refract");
        ForceFullGc();
        await Task.Delay(260);

        _islandWindow.SimulateCapsuleClickForVerify();
        await Task.Delay(550);
        _islandWindow.SimulateCapsuleClickForVerify();
        await Task.Delay(550);

        // Hide cleanly and re-open one final time
        ToggleIsland("Harder, Better, Faster, Stronger", "Daft Punk", true, 72_000, 224_000);
        ForceFullGc();
        await Task.Delay(180);
        ToggleIsland("Harder, Better, Faster, Stronger", "Daft Punk", true, 72_000, 224_000);
        await Task.Delay(280);
        await _islandWindow.CaptureIslandPngAsync(Path.Combine(outDir, "island_3_final.png"));

        log.Add("STATUS=PASS");
        await File.WriteAllLinesAsync(Path.Combine(outDir, "island_stress_result.txt"), log);
    }

    private void LoadIslandGlassModeFromConfig()
    {
        try
        {
            string json = NativeCore.ConsumeUtf8(NativeCore.spinora_l0_load_config_json());
            AtriumGlassSettings.LoadFromConfigJson(json);
            _islandGlassMode = "dxgi_refract";
        }
        catch { }
    }
}
