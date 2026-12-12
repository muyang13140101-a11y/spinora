using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SpinoraNative;

/// <summary>
/// Industrial-grade FFmpeg hardware-accelerated video & Apple/Android Live Photo encoding engine.
/// Features:
/// - Bundled static ffmpeg.exe discovery (zero external user dependencies)
/// - Real runtime hardware encoder probe (NVENC -> Intel QSV -> AMD AMF -> libx264 CRF 16 fallback)
/// - Deadlock-free piped raw BGRA -> BT.709 yuv420p H.264 High Profile encoding with +faststart
/// - Automatic software retry if any GPU driver rejects an output resolution
/// - Atomic temp-file write & non-empty validation (never leaves empty/corrupt files)
/// - Lossless stream-copy QuickTime .mov remux with com.apple.quicktime.content.identifier
/// </summary>
public static class FfmpegMediaEngine
{
    public readonly record struct EncoderProfile(string CodecName, string DisplayLabel, string EncoderArgs, bool IsHardware);

    private static readonly SemaphoreSlim _probeLock = new(1, 1);
    private static EncoderProfile? _cachedEncoder;
    private static string? _cachedFfmpegPath;

    public static readonly EncoderProfile SoftwareX264Profile = new(
        "libx264",
        "x264 超清编码",
        "-c:v libx264 -preset fast -crf 16 -profile:v high -level 4.2 -tune film",
        false);

    private static readonly EncoderProfile[] HardwareCandidates =
    {
        new("h264_nvenc", "NVENC 硬件编码", "-c:v h264_nvenc -preset p5 -rc vbr -cq 16 -b:v 0 -maxrate 36M -bufsize 72M -profile:v high -level 4.2", true),
        new("h264_qsv",   "Intel QSV 硬件编码", "-c:v h264_qsv -preset medium -global_quality 17 -profile:v high", true),
        new("h264_amf",   "AMD AMF 硬件编码", "-c:v h264_amf -quality quality -rc cqp -qp_i 17 -qp_p 17 -profile:v high", true),
    };

    public static string? FindFfmpegPath()
    {
        if (!string.IsNullOrEmpty(_cachedFfmpegPath) && File.Exists(_cachedFfmpegPath))
            return _cachedFfmpegPath;

        string baseDir = AppContext.BaseDirectory;
        string[] candidates =
        {
            Path.Combine(baseDir, "Assets", "Tools", "ffmpeg.exe"),
            Path.Combine(baseDir, "ffmpeg.exe"),
        };
        foreach (string c in candidates)
        {
            if (File.Exists(c))
            {
                _cachedFfmpegPath = c;
                return c;
            }
        }

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    string p = Path.Combine(dir.Trim(), "ffmpeg.exe");
                    if (File.Exists(p))
                    {
                        _cachedFfmpegPath = p;
                        return p;
                    }
                }
                catch { }
            }
        }
        return null;
    }

    public static bool IsAvailable => !string.IsNullOrEmpty(FindFfmpegPath());

    public static async Task<EncoderProfile> GetBestEncoderAsync(CancellationToken ct = default)
    {
        if (_cachedEncoder.HasValue)
            return _cachedEncoder.Value;

        await _probeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_cachedEncoder.HasValue)
                return _cachedEncoder.Value;

            string? ffmpeg = FindFfmpegPath();
            if (string.IsNullOrEmpty(ffmpeg))
            {
                _cachedEncoder = SoftwareX264Profile;
                return SoftwareX264Profile;
            }

            foreach (var cand in HardwareCandidates)
            {
                if (await ProbeEncoderAsync(ffmpeg, cand.CodecName, ct).ConfigureAwait(false))
                {
                    _cachedEncoder = cand;
                    return cand;
                }
            }

            _cachedEncoder = SoftwareX264Profile;
            return SoftwareX264Profile;
        }
        finally
        {
            _probeLock.Release();
        }
    }

    private static async Task<bool> ProbeEncoderAsync(string ffmpegPath, string codecName, CancellationToken ct)
    {
        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = ffmpegPath,
                    Arguments = $"-hide_banner -loglevel error -f lavfi -i color=c=black:s=128x128:r=30:d=0.05 -frames:v 2 -pix_fmt yuv420p -c:v {codecName} -f null -",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                }
            };
            if (!proc.Start()) return false;
            var stderrTask = proc.StandardError.ReadToEndAsync(ct);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(4));
            try
            {
                await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return false;
            }
            _ = await stderrTask.ConfigureAwait(false);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Streams top-down opaque BGRA frames directly into FFmpeg and produces a BT.709 H.264 High Profile MP4.
    /// Automatically retries with libx264 if a hardware encoder fails.
    /// </summary>
    public static async Task<EncoderProfile> EncodeRawBgraToMp4Async(
        int width,
        int height,
        int fps,
        int totalFrames,
        string outPath,
        Func<int, byte[]> produceTopDownOpaqueBgraFrame,
        Action<int, string>? onProgress = null,
        CancellationToken ct = default)
    {
        string ffmpeg = FindFfmpegPath()
            ?? throw new FileNotFoundException("未找到内置 FFmpeg 编码核心 (Assets\\Tools\\ffmpeg.exe)");

        width = (width + 1) & ~1;
        height = (height + 1) & ~1;
        string? dir = Path.GetDirectoryName(outPath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);

        var preferred = await GetBestEncoderAsync(ct).ConfigureAwait(false);
        try
        {
            await RunEncodeAttemptAsync(ffmpeg, preferred, width, height, fps, totalFrames, outPath, produceTopDownOpaqueBgraFrame, onProgress, ct).ConfigureAwait(false);
            return preferred;
        }
        catch when (preferred.IsHardware && !ct.IsCancellationRequested)
        {
            // Seamless automatic fallback to rock-solid libx264 CRF 16 if GPU encoder rejected this job
            onProgress?.Invoke(0, "切换至超清软件编码引擎 (x264)...");
            await RunEncodeAttemptAsync(ffmpeg, SoftwareX264Profile, width, height, fps, totalFrames, outPath, produceTopDownOpaqueBgraFrame, onProgress, ct).ConfigureAwait(false);
            return SoftwareX264Profile;
        }
    }

    private static async Task RunEncodeAttemptAsync(
        string ffmpegPath,
        EncoderProfile profile,
        int width,
        int height,
        int fps,
        int totalFrames,
        string outPath,
        Func<int, byte[]> produceTopDownOpaqueBgraFrame,
        Action<int, string>? onProgress,
        CancellationToken ct)
    {
        string tmpPath = outPath + $".{Guid.NewGuid():N}.tmp.mp4";
        int expectedBytes = width * height * 4;
        string args =
            $"-y -hide_banner -loglevel error " +
            $"-f rawvideo -pixel_format bgra -video_size {width}x{height} -framerate {fps} -i pipe:0 " +
            $"-vf \"scale=out_color_matrix=bt709:out_range=tv,format=yuv420p\" " +
            $"{profile.EncoderArgs} " +
            $"-colorspace bt709 -color_primaries bt709 -color_trc bt709 -color_range tv " +
            $"-movflags +faststart " +
            $"\"{tmpPath}\"";

        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = ffmpegPath,
                    Arguments = args,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = false,
                }
            };
            if (!proc.Start())
                throw new InvalidOperationException("无法启动 FFmpeg 视频编码进程");

            // Always drain stderr concurrently so FFmpeg never deadlocks on pipe buffer saturation
            var stderrTask = proc.StandardError.ReadToEndAsync(ct);

            try
            {
                var stdin = proc.StandardInput.BaseStream;
                for (int frameIdx = 0; frameIdx < totalFrames; frameIdx++)
                {
                    ct.ThrowIfCancellationRequested();
                    byte[] bgra = produceTopDownOpaqueBgraFrame(frameIdx);
                    if (bgra.Length < expectedBytes)
                        throw new InvalidOperationException($"帧缓冲尺寸不匹配 ({bgra.Length} < {expectedBytes})");

                    await stdin.WriteAsync(bgra.AsMemory(0, expectedBytes), ct).ConfigureAwait(false);

                    if ((frameIdx + 1) % 24 == 0 || frameIdx + 1 == totalFrames)
                    {
                        int pct = (int)Math.Round((frameIdx + 1) * 100.0 / totalFrames);
                        onProgress?.Invoke(pct, $"正在导出 ({profile.DisplayLabel}) · {pct}%...");
                    }
                    if ((frameIdx + 1) % 120 == 0)
                    {
                        GC.Collect(2, GCCollectionMode.Optimized);
                    }
                }
                await stdin.FlushAsync(ct).ConfigureAwait(false);
                stdin.Close();
            }
            catch
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                throw;
            }

            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            string stderr = await stderrTask.ConfigureAwait(false);

            if (proc.ExitCode != 0)
            {
                throw new InvalidOperationException($"FFmpeg ({profile.CodecName}) 编码失败 (Exit={proc.ExitCode}): {stderr.Trim()}");
            }

            var fi = new FileInfo(tmpPath);
            if (!fi.Exists || fi.Length < 8192)
            {
                throw new InvalidOperationException($"FFmpeg 输出文件异常偏小或为空 ({(fi.Exists ? fi.Length : 0)} bytes)");
            }

            File.Move(tmpPath, outPath, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
        }
    }

    /// <summary>
    /// Losslessly remuxes a standard H.264 MP4 into an Apple Live Photo compliant QuickTime .mov
    /// carrying com.apple.quicktime.content.identifier and still-image-time tags.
    /// </summary>
    public static async Task RemuxMp4ToAppleLivePhotoMovAsync(
        string inputMp4Path,
        string outMovPath,
        string contentUuid,
        CancellationToken ct = default)
    {
        string ffmpeg = FindFfmpegPath()
            ?? throw new FileNotFoundException("未找到内置 FFmpeg 封装核心");

        string? dir = Path.GetDirectoryName(outMovPath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);

        string tmpMov = outMovPath + $".{Guid.NewGuid():N}.tmp.mov";
        string args =
            $"-y -hide_banner -loglevel error " +
            $"-i \"{inputMp4Path}\" " +
            $"-map 0:v:0 -c:v copy " +
            $"-f mov -movflags +faststart+use_metadata_tags " +
            $"-metadata \"com.apple.quicktime.content.identifier={contentUuid}\" " +
            $"-metadata \"com.apple.quicktime.still-image-time=0\" " +
            $"\"{tmpMov}\"";

        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = ffmpeg,
                    Arguments = args,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = false,
                }
            };
            if (!proc.Start())
                throw new InvalidOperationException("无法启动 FFmpeg MOV 实况封装进程");

            var stderrTask = proc.StandardError.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            string stderr = await stderrTask.ConfigureAwait(false);

            if (proc.ExitCode != 0)
                throw new InvalidOperationException($"FFmpeg Live Photo MOV 封装失败 (Exit={proc.ExitCode}): {stderr.Trim()}");

            var fi = new FileInfo(tmpMov);
            if (!fi.Exists || fi.Length < 8192)
                throw new InvalidOperationException("实况 MOV 输出为空文件");

            File.Move(tmpMov, outMovPath, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tmpMov)) File.Delete(tmpMov); } catch { }
        }
    }
}
