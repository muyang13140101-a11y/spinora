using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpinoraNative;

public readonly record struct CacheStats(
    string RootDir,
    int CoverCount,
    long CoverBytes,
    int MotionCount,
    long MotionBytes,
    int LyricsCount,
    long LyricsBytes)
{
    public long TotalBytes => CoverBytes + MotionBytes + LyricsBytes;
    public int TotalCount => CoverCount + MotionCount + LyricsCount;
}

public readonly record struct CachedMotionEntry(string LocalMp4Path, string Aspect);

/// <summary>
/// Unified Local Cache-First Engine for AuraDisc:
/// - Covers/       : Lossless HD static album covers (.jpg)
/// - MotionVideos/ : Lossless local MP4 dynamic covers (.mp4 + .meta.json), background-cached via bundled ffmpeg -c copy
/// - Lyrics/       : Lyrics + translations cache (.json)
/// Supports user-configurable cache root on any drive (C:/D:/E:) with verified atomic cross-drive migration.
/// </summary>
public static class MediaCacheManager
{
    private static readonly ConcurrentDictionary<string, byte> _activeMotionDownloads = new();
    private static volatile bool _isMigrating;

    public static string GetCacheRootDir()
    {
        string raw = AtriumGlassSettings.GetEffectiveCoverCacheDir();
        // Normalize legacy "...\Cache\Covers" path to its parent "...\Cache" root if it ends with "\Covers"
        string trimmed = raw.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (trimmed.EndsWith(Path.DirectorySeparatorChar + "Covers", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith(Path.AltDirectorySeparatorChar + "Covers", StringComparison.OrdinalIgnoreCase))
        {
            string? parent = Path.GetDirectoryName(trimmed);
            if (!string.IsNullOrWhiteSpace(parent)) return parent;
        }
        return trimmed;
    }

    public static string GetCoversDir() => Path.Combine(GetCacheRootDir(), "Covers");
    public static string GetMotionVideosDir() => Path.Combine(GetCacheRootDir(), "MotionVideos");
    public static string GetLyricsCacheDir() => Path.Combine(GetCacheRootDir(), "Lyrics");

    public static string BuildTrackKey(string title, string artist, string album)
    {
        string raw = $"{(title ?? "").Trim().ToLowerInvariant()}|{(artist ?? "").Trim().ToLowerInvariant()}|{(album ?? "").Trim().ToLowerInvariant()}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash)[..24].ToLowerInvariant();
    }

    public static CachedMotionEntry? TryGetCachedMotionVideo(string title, string artist, string album)
    {
        if (_isMigrating || string.IsNullOrWhiteSpace(title)) return null;
        try
        {
            string key = BuildTrackKey(title, artist, album);
            string dir = GetMotionVideosDir();
            string mp4Path = Path.Combine(dir, key + ".mp4");
            if (!File.Exists(mp4Path)) return null;

            var fi = new FileInfo(mp4Path);
            if (fi.Length < 32768) return null; // guard against corrupt/empty partial files

            string aspect = "1:1";
            string metaPath = Path.Combine(dir, key + ".meta.json");
            if (File.Exists(metaPath))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(metaPath));
                    if (doc.RootElement.TryGetProperty("aspect", out var ap) && ap.GetString() is { Length: > 0 } a)
                        aspect = a;
                }
                catch { }
            }
            return new CachedMotionEntry(mp4Path, aspect);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Silently downloads & remuxes a remote Apple Music/TIDAL HLS (.m3u8) or MP4 stream into a local
    /// faststart MP4 using bundled ffmpeg (-c copy, zero transcoding, ~1-2s) so all future plays are 0ms offline-ready.
    /// </summary>
    public static void QueueBackgroundMotionCache(string title, string artist, string album, string streamUrl, string aspect)
    {
        if (_isMigrating || string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(streamUrl)) return;
        if (streamUrl.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) return;

        string key = BuildTrackKey(title, artist, album);
        if (TryGetCachedMotionVideo(title, artist, album) != null) return;
        if (!_activeMotionDownloads.TryAdd(key, 1)) return;

        _ = Task.Run(async () =>
        {
            string dir = GetMotionVideosDir();
            string finalMp4 = Path.Combine(dir, key + ".mp4");
            string metaPath = Path.Combine(dir, key + ".meta.json");
            string tmpMp4 = Path.Combine(dir, $"{key}.{Guid.NewGuid():N}.tmp.mp4");
            try
            {
                if (_isMigrating) return;
                Directory.CreateDirectory(dir);

                string? ffmpeg = FfmpegMediaEngine.FindFfmpegPath();
                if (!string.IsNullOrEmpty(ffmpeg))
                {
                    // Lossless stream copy (-c copy) works for BOTH HLS .m3u8 and direct .mp4 with near-zero CPU!
                    string args = $"-y -hide_banner -loglevel error -reconnect 1 -reconnect_streamed 1 -reconnect_delay_max 2 -i \"{streamUrl}\" -an -c:v copy -movflags +faststart \"{tmpMp4}\"";
                    using var proc = new Process
                    {
                        StartInfo = new ProcessStartInfo
                        {
                            FileName = ffmpeg,
                            Arguments = args,
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            RedirectStandardError = true,
                        }
                    };
                    if (proc.Start())
                    {
                        var errTask = proc.StandardError.ReadToEndAsync();
                        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
                        try
                        {
                            await proc.WaitForExitAsync(cts.Token).ConfigureAwait(false);
                        }
                        catch
                        {
                            try { proc.Kill(entireProcessTree: true); } catch { }
                        }
                        _ = await errTask.ConfigureAwait(false);
                    }
                }
                else if (!streamUrl.Contains(".m3u8", StringComparison.OrdinalIgnoreCase))
                {
                    // Direct MP4 fallback if ffmpeg is absent
                    using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(30) };
                    byte[] data = await http.GetByteArrayAsync(streamUrl).ConfigureAwait(false);
                    if (data.Length >= 32768)
                        await File.WriteAllBytesAsync(tmpMp4, data).ConfigureAwait(false);
                }

                if (!_isMigrating && File.Exists(tmpMp4) && new FileInfo(tmpMp4).Length >= 32768)
                {
                    File.Move(tmpMp4, finalMp4, overwrite: true);
                    string metaJson = JsonSerializer.Serialize(new
                    {
                        title,
                        artist,
                        album,
                        aspect = string.IsNullOrWhiteSpace(aspect) ? "1:1" : aspect,
                        cached_at = DateTime.UtcNow.ToString("O"),
                    });
                    await File.WriteAllTextAsync(metaPath, metaJson).ConfigureAwait(false);
                }
            }
            catch { }
            finally
            {
                try { if (File.Exists(tmpMp4)) File.Delete(tmpMp4); } catch { }
                _activeMotionDownloads.TryRemove(key, out _);
            }
        });
    }

    public static CacheStats GetStats()
    {
        string root = GetCacheRootDir();
        (int cCnt, long cBytes) = MeasureDir(GetCoversDir());
        (int mCnt, long mBytes) = MeasureDir(GetMotionVideosDir(), "*.mp4");
        (int lCnt, long lBytes) = MeasureDir(GetLyricsCacheDir());

        // Also include legacy Rust lyrics_cache_v2 if present
        string legacyLyrics = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Spinora", "lyrics_cache_v2");
        if (Directory.Exists(legacyLyrics))
        {
            var (lc, lb) = MeasureDir(legacyLyrics);
            lCnt += lc;
            lBytes += lb;
        }
        return new CacheStats(root, cCnt, cBytes, mCnt, mBytes, lCnt, lBytes);
    }

    private static (int Count, long Bytes) MeasureDir(string dir, string pattern = "*.*")
    {
        if (!Directory.Exists(dir)) return (0, 0);
        int cnt = 0;
        long bytes = 0;
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir, pattern, SearchOption.TopDirectoryOnly))
            {
                try
                {
                    bytes += new FileInfo(f).Length;
                    cnt++;
                }
                catch { }
            }
        }
        catch { }
        return (cnt, bytes);
    }

    public static void ClearAllCaches()
    {
        foreach (string dir in new[] { GetCoversDir(), GetMotionVideosDir(), GetLyricsCacheDir() })
        {
            if (!Directory.Exists(dir)) continue;
            foreach (string f in Directory.EnumerateFiles(dir, "*.*", SearchOption.TopDirectoryOnly))
            {
                try { File.Delete(f); } catch { }
            }
        }
    }

    /// <summary>
    /// Safely migrates all cached static covers, dynamic motion MP4s, and lyrics from the current cache root
    /// to a user-chosen destination directory (e.g. D:\AuraDiscCache), verifying every copied file's size before cleanup.
    /// </summary>
    public static async Task<(bool Success, int MigratedFiles, long MigratedBytes, string Message)> MigrateCacheDirectoryAsync(
        string newRootDir,
        Action<string>? onProgress = null)
    {
        if (string.IsNullOrWhiteSpace(newRootDir))
            return (false, 0, 0, "目标目录无效");

        string targetRoot = Path.GetFullPath(newRootDir.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string oldRoot = Path.GetFullPath(GetCacheRootDir()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(targetRoot, oldRoot, StringComparison.OrdinalIgnoreCase))
            return (true, 0, 0, "新路径与当前缓存目录相同，无需迁移");

        _isMigrating = true;
        try
        {
            return await Task.Run(() =>
            {
                Directory.CreateDirectory(targetRoot);
                string[] subFolders = { "Covers", "MotionVideos", "Lyrics" };
                int copiedFiles = 0;
                long copiedBytes = 0;
                var verifiedSources = new System.Collections.Generic.List<string>();

                foreach (string sub in subFolders)
                {
                    string srcSub = Path.Combine(oldRoot, sub);
                    string dstSub = Path.Combine(targetRoot, sub);
                    Directory.CreateDirectory(dstSub);
                    if (!Directory.Exists(srcSub)) continue;

                    foreach (string srcFile in Directory.EnumerateFiles(srcSub, "*.*", SearchOption.TopDirectoryOnly))
                    {
                        if (srcFile.EndsWith(".tmp.mp4", StringComparison.OrdinalIgnoreCase)) continue;
                        string name = Path.GetFileName(srcFile);
                        string dstFile = Path.Combine(dstSub, name);
                        long srcLen = new FileInfo(srcFile).Length;

                        File.Copy(srcFile, dstFile, overwrite: true);
                        long dstLen = new FileInfo(dstFile).Length;
                        if (dstLen != srcLen)
                            throw new IOException($"文件校验不一致: {name} ({dstLen} != {srcLen})");

                        verifiedSources.Add(srcFile);
                        copiedFiles++;
                        copiedBytes += srcLen;
                        if (copiedFiles % 5 == 0)
                            onProgress?.Invoke($"正在迁移缓存 ({copiedFiles} 个文件)...");
                    }
                }

                // Point config to new Covers subfolder so both legacy CoverCacheDir readers and GetCacheRootDir() stay 100% consistent
                AtriumGlassSettings.CoverCacheDir = Path.Combine(targetRoot, "Covers");

                // Clean verified old files to free C: drive space
                foreach (string oldFile in verifiedSources)
                {
                    try { File.Delete(oldFile); } catch { }
                }

                return (true, copiedFiles, copiedBytes, $"已安全迁移 {copiedFiles} 个缓存文件 ({copiedBytes / (1024.0 * 1024.0):F1} MB) 至 {targetRoot}");
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return (false, 0, 0, $"缓存迁移失败（原目录未受损）：{ex.Message}");
        }
        finally
        {
            _isMigrating = false;
        }
    }

    /// <summary>
    /// Black-box self-test verifying Oklab PerceptualBackdropEngine (Demon Days + Studio Portrait Wall)
    /// and MediaCacheManager (Cache-First hit + verified cross-directory migration + cleanup).
    /// </summary>
    public static async Task<int> RunSelfTestAsync()
    {
        var sb = new StringBuilder();
        int failures = 0;
        string origDir = AtriumGlassSettings.CoverCacheDir;
        string tmpA = Path.Combine(Path.GetTempPath(), $"auradisc_cache_test_A_{Guid.NewGuid():N}");
        string tmpB = Path.Combine(Path.GetTempPath(), $"auradisc_cache_test_B_{Guid.NewGuid():N}");
        try
        {
            // Test 1: Synthetic Demon Days (dark navy #0C293B 4% outer border + 4 white boxes + white title text)
            int sz = 256;
            byte[] demon = new byte[sz * sz * 4];
            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    bool inWhiteBox = x >= 12 && x <= 243 && y >= 22 && y <= 232 && Math.Abs(x - 128) > 3 && Math.Abs(y - 128) > 3;
                    bool inTopText = y >= 4 && y <= 12 && x >= 96 && x <= 160;
                    byte r = (inWhiteBox || inTopText) ? (byte)255 : (byte)12;
                    byte g = (inWhiteBox || inTopText) ? (byte)255 : (byte)41;
                    byte b = (inWhiteBox || inTopText) ? (byte)255 : (byte)59;
                    int i = (y * sz + x) * 4;
                    demon[i] = b; demon[i + 1] = g; demon[i + 2] = r; demon[i + 3] = 255;
                }
            }
            var dRes = PerceptualBackdropEngine.AnalyzeBgra(demon, sz, sz);
            float dErr = PerceptualBackdropEngine.DeltaE(
                PerceptualBackdropEngine.RgbToOklab(dRes.PrimaryBg.R, dRes.PrimaryBg.G, dRes.PrimaryBg.B),
                PerceptualBackdropEngine.RgbToOklab(12, 41, 59));
            bool dOk = dRes.UseSolidBackdrop && !dRes.IsLightBackdrop && dErr < 0.03f;
            sb.AppendLine($"Test 1 (Demon Days Navy Border): {(dOk ? "PASS" : "FAIL")} | Cat={dRes.Category} Solid={dRes.UseSolidBackdrop} RGB=({dRes.PrimaryBg.R},{dRes.PrimaryBg.G},{dRes.PrimaryBg.B}) dE={dErr:F4}");
            if (!dOk) failures++;

            // Test 2: Synthetic sombr - back to friends (off-white #EAEEEC upper wall + dark shoulders/red shirt at bottom-right)
            byte[] sombr = new byte[sz * sz * 4];
            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    bool inBody = y > 135 && x > 45; // shoulders & jersey crossing bottom-right!
                    byte r = inBody ? (byte)168 : (byte)234;
                    byte g = inBody ? (byte)42  : (byte)238;
                    byte b = inBody ? (byte)48  : (byte)236;
                    int i = (y * sz + x) * 4;
                    sombr[i] = b; sombr[i + 1] = g; sombr[i + 2] = r; sombr[i + 3] = 255;
                }
            }
            var sRes = PerceptualBackdropEngine.AnalyzeBgra(sombr, sz, sz);
            float sErr = PerceptualBackdropEngine.DeltaE(
                PerceptualBackdropEngine.RgbToOklab(sRes.PrimaryBg.R, sRes.PrimaryBg.G, sRes.PrimaryBg.B),
                PerceptualBackdropEngine.RgbToOklab(234, 238, 236));
            bool sOk = sRes.Category == BackdropCategory.StudioPortraitWall && sRes.UseSolidBackdrop && sRes.IsLightBackdrop && sErr < 0.02f;
            sb.AppendLine($"Test 2 (Studio Portrait Wall): {(sOk ? "PASS" : "FAIL")} | Cat={sRes.Category} Solid={sRes.UseSolidBackdrop} Light={sRes.IsLightBackdrop} RGB=({sRes.PrimaryBg.R},{sRes.PrimaryBg.G},{sRes.PrimaryBg.B}) dE={sErr:F4}");
            if (!sOk) failures++;

            // Test 3: Cache-First Hit + Verified Cross-Directory Migration + Cleanup
            AtriumGlassSettings.CoverCacheDir = Path.Combine(tmpA, "Covers");
            Directory.CreateDirectory(GetCoversDir());
            Directory.CreateDirectory(GetMotionVideosDir());

            string key = BuildTrackKey("Feel Good Inc.", "Gorillaz", "Demon Days");
            byte[] dummyJpg = new byte[16384];
            byte[] dummyMp4 = new byte[65536];
            new Random(42).NextBytes(dummyJpg);
            new Random(99).NextBytes(dummyMp4);
            string oldJpg = Path.Combine(GetCoversDir(), key + ".jpg");
            string oldMp4 = Path.Combine(GetMotionVideosDir(), key + ".mp4");
            string oldMeta = Path.Combine(GetMotionVideosDir(), key + ".meta.json");
            await File.WriteAllBytesAsync(oldJpg, dummyJpg);
            await File.WriteAllBytesAsync(oldMp4, dummyMp4);
            await File.WriteAllTextAsync(oldMeta, "{\"aspect\":\"3:4\"}");

            var sw = Stopwatch.StartNew();
            var hit = TryGetCachedMotionVideo("Feel Good Inc.", "Gorillaz", "Demon Days");
            sw.Stop();
            bool hitOk = hit.HasValue && hit.Value.Aspect == "3:4" && File.Exists(hit.Value.LocalMp4Path);
            sb.AppendLine($"Test 3 (Cache-First Motion Hit): {(hitOk ? "PASS" : "FAIL")} | elapsed={sw.ElapsedMilliseconds}ms aspect={hit?.Aspect}");
            if (!hitOk) failures++;

            var mig = await MigrateCacheDirectoryAsync(tmpB);
            var hitAfter = TryGetCachedMotionVideo("Feel Good Inc.", "Gorillaz", "Demon Days");
            bool migOk = mig.Success && mig.MigratedFiles == 3 && !File.Exists(oldMp4) && hitAfter.HasValue &&
                         hitAfter.Value.LocalMp4Path.StartsWith(tmpB, StringComparison.OrdinalIgnoreCase);
            sb.AppendLine($"Test 4 (Cross-Dir Migration & Cleanup): {(migOk ? "PASS" : "FAIL")} | files={mig.MigratedFiles} oldCleaned={!File.Exists(oldMp4)} newHit={hitAfter.HasValue}");
            if (!migOk) failures++;
        }
        catch (Exception ex)
        {
            failures++;
            sb.AppendLine($"EXCEPTION: {ex}");
        }
        finally
        {
            AtriumGlassSettings.CoverCacheDir = origDir;
            try { if (Directory.Exists(tmpA)) Directory.Delete(tmpA, true); } catch { }
            try { if (Directory.Exists(tmpB)) Directory.Delete(tmpB, true); } catch { }
        }

        sb.AppendLine($"TOTAL FAILURES: {failures}");
        string logPath = Path.Combine(Path.GetTempPath(), "auradisc_cache_selftest.txt");
        await File.WriteAllTextAsync(logPath, sb.ToString());
        return failures == 0 ? 0 : 1;
    }
}
