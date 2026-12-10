using Microsoft.Graphics.Canvas;
using Microsoft.UI;
using System.Diagnostics;
using System.Text;
using Windows.Foundation;
using Windows.Graphics.DirectX;
using Windows.Storage;
using Windows.UI;

namespace SpinoraNative;

internal static class ShareSelfTestRunner
{
    public static async Task<int> RunAsync()
    {
        var sb = new StringBuilder();
        int failures = 0;
        var swTotal = Stopwatch.StartNew();

        try
        {
            var device = CanvasDevice.GetSharedDevice();

            // Create a synthetic 512x512 colorful album cover
            const int covSz = 512;
            byte[] rgba = new byte[covSz * covSz * 4];
            byte[] bgra = new byte[covSz * covSz * 4];
            for (int y = 0; y < covSz; y++)
            {
                for (int x = 0; x < covSz; x++)
                {
                    int i = (y * covSz + x) * 4;
                    byte r = (byte)(40 + (x * 190) / covSz);
                    byte g = (byte)(30 + (y * 160) / covSz);
                    byte b = (byte)(120 + ((x ^ y) & 127));
                    rgba[i] = r; rgba[i + 1] = g; rgba[i + 2] = b; rgba[i + 3] = 255;
                    bgra[i] = b; bgra[i + 1] = g; bgra[i + 2] = r; bgra[i + 3] = 255;
                }
            }
            var pal = ColorExtractor.ExtractFromRgba(rgba, covSz, covSz);
            var swatches = ShareCardStudioEngine.ExtractCuratedSwatches(rgba, pal);
            using var coverBmp = CanvasBitmap.CreateFromBytes(device, bgra, covSz, covSz, DirectXPixelFormat.B8G8R8A8UIntNormalized, 96f);

            // 1. Test all 24 Lyric Themes across 3 ratios
            (int W, int H, string Name)[] ratios = { (640, 360, "16:9"), (540, 720, "3:4"), (360, 640, "9:16") };
            for (int theme = 0; theme < 24; theme++)
            {
                foreach (var (w, h, rName) in ratios)
                {
                    try
                    {
                        using var rt = new CanvasRenderTarget(device, w, h, 96f);
                        var opt = new LyricCardRenderOptions
                        {
                            Title = "Test Track",
                            Artist = "AuraDisc Artist",
                            Album = "Test Album",
                            LyricLines = new List<string> { "第一句测试歌词", "Second line lyric test", "第三句高潮旋律" },
                            ThemeIndex = theme,
                            FxIndex = 0,
                            SurfaceFinish = ShareSurfaceFinish.CottonRag300g,
                            Palette = pal,
                            CuratedSwatches = swatches,
                            QrUrl = "https://open.spotify.com/search/test",
                        };
                        using (var ds = rt.CreateDrawingSession())
                        {
                            ShareCardStudioEngine.RenderLyricCard(device, ds, w, h, 1.5, 10.0, coverBmp, null, opt, isPreview: false);
                        }
                        byte[] px = rt.GetPixelBytes(0, 0, Math.Min(64, w), Math.Min(64, h));
                        if (!HasNonUniformPixels(px))
                        {
                            failures++;
                            sb.AppendLine($"FAIL Theme {theme} ({rName}): uniform/blank output");
                        }
                    }
                    catch (Exception ex)
                    {
                        failures++;
                        if (failures <= 3) sb.AppendLine($"FAIL Theme {theme} ({rName}): 0x{ex.HResult:X8} {ex.Message}\n{ex.StackTrace}");
                        else sb.AppendLine($"FAIL Theme {theme} ({rName}): 0x{ex.HResult:X8}");
                    }
                }
            }
            sb.AppendLine($"Themes checked: 24 x 3 ratios (failures so far: {failures})");

            // 2. Test all 18 Optical FX (including HLSL shaders 8, 9, 10, 12)
            for (int fx = 0; fx < ShareCardStudioEngine.OpticalFxSpecs.Length; fx++)
            {
                try
                {
                    using var rt = new CanvasRenderTarget(device, 540, 720, 96f);
                    using (var ds = rt.CreateDrawingSession())
                    {
                        ds.Clear(Color.FromArgb(0, 0, 0, 0));
                        PremiumVisualFxEngine.RenderFx(
                            device, ds, 540, 720, 0.35, fx,
                            Colors.White, swatches[1],
                            new OpticalFxParams { AvoidCover = true, Density = 1, Opacity = 0.85f, Size = 1.0f },
                            new Rect(40, 40, 460, 260),
                            new Rect(40, 340, 460, 320));
                    }
                    if (fx > 0)
                    {
                        byte[] px = rt.GetPixelBytes();
                        int nonZeroAlpha = 0;
                        for (int i = 3; i < px.Length; i += 4)
                        {
                            if (px[i] > 2) nonZeroAlpha++;
                        }
                        if (nonZeroAlpha < 20)
                        {
                            failures++;
                            sb.AppendLine($"FAIL FX {fx} ({ShareCardStudioEngine.OpticalFxSpecs[fx].Label}): drew only {nonZeroAlpha} visible pixels");
                        }
                    }
                }
                catch (Exception ex)
                {
                    failures++;
                    sb.AppendLine($"FAIL FX {fx}: {ex.GetType().Name}: {ex.Message}");
                }
            }
            sb.AppendLine($"Optical FX checked: {ShareCardStudioEngine.OpticalFxSpecs.Length} (failures so far: {failures})");

            // 3. Test all 12 Physical Materials
            var materialHashes = new HashSet<long>();
            for (int m = 0; m < ShareCardStudioEngine.SurfaceSpecs.Length; m++)
            {
                try
                {
                    using var rt = new CanvasRenderTarget(device, 360, 480, 96f);
                    var opt = new LyricCardRenderOptions
                    {
                        Title = "Material Test",
                        Artist = "AuraDisc",
                        LyricLines = new List<string> { "材质测试" },
                        ThemeIndex = 3,
                        FxIndex = 0,
                        SurfaceFinish = (ShareSurfaceFinish)m,
                        Palette = pal,
                        CuratedSwatches = swatches,
                    };
                    using (var ds = rt.CreateDrawingSession())
                    {
                        ShareCardStudioEngine.RenderLyricCard(device, ds, 360, 480, 0.5, 10.0, coverBmp, null, opt, isPreview: false);
                    }
                    byte[] px = rt.GetPixelBytes(0, 0, 128, 128);
                    long h = 17;
                    for (int i = 0; i < px.Length; i += 16) h = h * 31 + px[i];
                    materialHashes.Add(h);
                }
                catch (Exception ex)
                {
                    failures++;
                    if (m <= 2) sb.AppendLine($"FAIL Material {m}: 0x{ex.HResult:X8} {ex.Message}\n{ex.StackTrace}");
                    else sb.AppendLine($"FAIL Material {m}: 0x{ex.HResult:X8}");
                }
            }
            sb.AppendLine($"Materials checked: {ShareCardStudioEngine.SurfaceSpecs.Length}, distinct hashes: {materialHashes.Count} (failures so far: {failures})");

            // 4. Test all 6 Song Card Styles + Gift Capsule
            for (int s = 0; s < 6; s++)
            {
                try
                {
                    using var rt = new CanvasRenderTarget(device, 540, 720, 96f);
                    var opt = new SongCardRenderOptions
                    {
                        Title = "Song Style Test",
                        Artist = "AuraDisc",
                        Album = "Test",
                        StyleIndex = s,
                        FxIndex = 9,
                        SurfaceFinish = (ShareSurfaceFinish)(s % 12),
                        Palette = pal,
                        CuratedSwatches = swatches,
                    };
                    using (var ds = rt.CreateDrawingSession())
                    {
                        ShareCardStudioEngine.RenderSongCard(device, ds, 540, 720, 0.5, 10.0, coverBmp, null, opt, isPreview: false);
                    }
                }
                catch (Exception ex)
                {
                    failures++;
                    sb.AppendLine($"FAIL SongStyle {s}: {ex.GetType().Name}: {ex.Message}");
                }
            }
            sb.AppendLine($"Song styles checked: 6 (failures so far: {failures})");

            // 5. Real 2s 60fps MP4 Export Test (GPU zero-copy)
            string mp4Path = Path.Combine(Path.GetTempPath(), "auradisc_selftest.mp4");
            try
            {
                if (File.Exists(mp4Path)) File.Delete(mp4Path);
                var opt = new LyricCardRenderOptions
                {
                    Title = "MP4 Export Test",
                    Artist = "AuraDisc",
                    LyricLines = new List<string> { "实况导出黑盒测试" },
                    ThemeIndex = 1,
                    FxIndex = 9,
                    SurfaceFinish = ShareSurfaceFinish.FrostedAcrylic,
                    Palette = pal,
                    CuratedSwatches = swatches,
                };
                await ShareCardStudioEngine.ExportPhaseLockedMp4Async(
                    540, 720, 6, "selftest", coverBmp, null,
                    (dev, ds, t, dur, frameImg) =>
                    {
                        ShareCardStudioEngine.RenderLyricCard(dev, ds, 540, 720, t, dur, coverBmp, frameImg, opt, isPreview: false);
                    },
                    explicitOutPath: mp4Path);

                var fi = new FileInfo(mp4Path);
                if (!fi.Exists || fi.Length < 10_000)
                {
                    failures++;
                    sb.AppendLine($"FAIL MP4 Export: file missing or too small ({fi.Length} bytes)");
                }
                else
                {
                    var sf = await StorageFile.GetFileFromPathAsync(mp4Path);
                    var vidProps = await sf.Properties.GetVideoPropertiesAsync();
                    sb.AppendLine($"MP4 Export OK: {fi.Length} bytes, {vidProps.Width}x{vidProps.Height}, duration={vidProps.Duration.TotalSeconds:F2}s");
                    if (vidProps.Duration.TotalSeconds < 1.5)
                    {
                        failures++;
                        sb.AppendLine($"FAIL MP4 Duration too short: {vidProps.Duration.TotalSeconds:F2}s");
                    }
                }

                // 6. Real Universal Live Photo Export Test (Android Motion Photo JPG + Apple MOV)
                string lpJpgTarget = Path.Combine(Path.GetTempPath(), "auradisc_lp_selftest.jpg");
                string lpMovExpected = Path.Combine(Path.GetTempPath(), "auradisc_lp_selftest.mov");
                if (File.Exists(lpJpgTarget)) File.Delete(lpJpgTarget);
                if (File.Exists(lpMovExpected)) File.Delete(lpMovExpected);

                var (lpJpg, lpMov) = await ShareCardStudioEngine.ExportLivePhotoPairAsync(
                    540, 720, 540, 720, 0.5, 6, "lp_selftest", lpJpgTarget, coverBmp, null,
                    (dev, ds, t, dur, frameImg) =>
                    {
                        ShareCardStudioEngine.RenderLyricCard(dev, ds, 540, 720, t, dur, coverBmp, frameImg, opt, isPreview: false);
                    },
                    (dev, ds, t, dur, frameImg) =>
                    {
                        ShareCardStudioEngine.RenderLyricCard(dev, ds, 540, 720, t, dur, coverBmp, frameImg, opt, isPreview: false);
                    });

                var jpgFi = new FileInfo(lpJpg);
                var movFi = new FileInfo(lpMov);
                if (!jpgFi.Exists || jpgFi.Length < 20_000 || !movFi.Exists || movFi.Length < 10_000)
                {
                    failures++;
                    sb.AppendLine($"FAIL LivePhoto Export: jpg={jpgFi.Exists}/{jpgFi.Length}, mov={movFi.Exists}/{movFi.Length}");
                }
                else
                {
                    string jpgText = Encoding.ASCII.GetString(File.ReadAllBytes(lpJpg), 0, (int)Math.Min(4096, jpgFi.Length));
                    bool hasAndroidXmp = jpgText.Contains("MotionPhoto");
                    sb.AppendLine($"LivePhoto Export OK: JPG={jpgFi.Length} bytes (AndroidXMP={hasAndroidXmp}), MOV={movFi.Length} bytes");
                    if (!hasAndroidXmp)
                    {
                        failures++;
                        sb.AppendLine("FAIL LivePhoto JPG missing Android MotionPhoto XMP");
                    }
                }
                try { if (File.Exists(lpJpgTarget)) File.Delete(lpJpgTarget); } catch { }
                try { if (File.Exists(lpMovExpected)) File.Delete(lpMovExpected); } catch { }
            }
            catch (Exception ex)
            {
                failures++;
                sb.AppendLine($"FAIL MP4 Export: {ex.GetType().Name}: {ex.Message}");
            }
        }
        catch (Exception ex)
        {
            failures++;
            sb.AppendLine($"FATAL SelfTest: {ex.GetType().Name}: {ex.Message}");
        }

        sb.AppendLine($"TOTAL FAILURES: {failures} (elapsed {swTotal.ElapsedMilliseconds} ms)");
        string reportPath = Path.Combine(Path.GetTempPath(), "auradisc_share_selftest.txt");
        File.WriteAllText(reportPath, sb.ToString(), Encoding.UTF8);
        return failures == 0 ? 0 : 1;
    }

    private static bool HasNonUniformPixels(byte[] px)
    {
        if (px.Length < 8) return false;
        byte r0 = px[0], g0 = px[1], b0 = px[2];
        for (int i = 4; i < px.Length; i += 4)
        {
            if (Math.Abs(px[i] - r0) > 6 || Math.Abs(px[i + 1] - g0) > 6 || Math.Abs(px[i + 2] - b0) > 6)
                return true;
        }
        return false;
    }
}
