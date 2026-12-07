using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SpinoraNative;

public sealed record UpdateReleaseInfo(
    string CurrentVersion,
    string LatestVersion,
    string TagName,
    bool HasUpdate,
    bool IsPrerelease,
    string ReleaseNotes,
    string HtmlUrl,
    string AssetName,
    string DownloadUrl,
    long AssetSizeBytes,
    string ExpectedSha256,
    bool IsPortableZip,
    string PublishedAt);

public sealed record UpdateProgressInfo(
    double Percent,
    long DownloadedBytes,
    long TotalBytes,
    double SpeedBytesPerSec,
    string StageText);

/// <summary>
/// AuraDisc (流光碟) Native Auto-Update & In-App Update Service.
/// Queries GitHub Releases (muyang13140101-a11y/spinora), supports stable/prerelease channels,
/// SHA-256 verification, China-friendly mirror fallbacks, live download progress, and
/// seamless portable ZIP hot-swap or NSIS installer handoff.
/// </summary>
public static class AppUpdaterService
{
    public const string RepoOwner = "muyang13140101-a11y";
    public const string RepoName = "spinora";
    public const string ReleasesPageUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases";
    private const string ReleasesApiUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases?per_page=10";

    private static readonly HttpClient Http = CreateHttpClient();

    public static UpdateReleaseInfo? CachedLatestRelease { get; private set; }
    public static string? ReadyToInstallFilePath { get; private set; }
    public static UpdateReleaseInfo? ReadyToInstallRelease { get; private set; }
    public static bool IsDownloading { get; private set; }

    public static event Action<UpdateReleaseInfo>? UpdateAvailable;
    public static event Action<UpdateReleaseInfo, string>? BackgroundDownloadReady;

    public static string CurrentVersion
    {
        get
        {
            var asm = Assembly.GetExecutingAssembly();
            var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info))
            {
                int plus = info.IndexOf('+');
                return (plus >= 0 ? info[..plus] : info).TrimStart('v', 'V');
            }
            var v = asm.GetName().Version;
            return v != null ? $"{v.Major}.{v.Minor}.{v.Build}" : "4.0.1";
        }
    }

    public static bool IsInstalledMode =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, "uninst.exe")) ||
        File.Exists(Path.Combine(AppContext.BaseDirectory, "Uninstall.exe"));

    private static HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"AuraDisc-Updater/{CurrentVersion}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static async Task<UpdateReleaseInfo> CheckForUpdatesAsync(bool? includePrereleases = null, CancellationToken ct = default)
    {
        bool allowPre = includePrereleases ?? AtriumGlassSettings.IncludePrereleases;
        string current = CurrentVersion;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(18));

        using var req = new HttpRequestMessage(HttpMethod.Get, ReleasesApiUrl);
        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cts.Token);

        JsonElement? bestRelease = null;
        string bestVersion = current;

        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var rel in doc.RootElement.EnumerateArray())
            {
                if (rel.TryGetProperty("draft", out var d) && d.GetBoolean()) continue;
                bool isPre = rel.TryGetProperty("prerelease", out var p) && p.GetBoolean();
                if (isPre && !allowPre) continue;

                string tag = rel.TryGetProperty("tag_name", out var tn) ? tn.GetString() ?? "" : "";
                string ver = NormalizeVersion(tag);
                if (string.IsNullOrWhiteSpace(ver)) continue;

                if (bestRelease is null || CompareSemVer(ver, bestVersion) > 0)
                {
                    bestRelease = rel.Clone();
                    bestVersion = ver;
                }
            }
        }

        if (bestRelease is null)
        {
            return new UpdateReleaseInfo(
                current, current, $"v{current}", false, false,
                "", ReleasesPageUrl, "", "", 0, "", !IsInstalledMode, "");
        }

        var chosen = bestRelease.Value;
        string chosenTag = chosen.TryGetProperty("tag_name", out var ctn) ? ctn.GetString() ?? $"v{bestVersion}" : $"v{bestVersion}";
        bool chosenPre = chosen.TryGetProperty("prerelease", out var cp) && cp.GetBoolean();
        string body = chosen.TryGetProperty("body", out var cb) ? cb.GetString() ?? "" : "";
        string htmlUrl = chosen.TryGetProperty("html_url", out var hu) ? hu.GetString() ?? ReleasesPageUrl : ReleasesPageUrl;
        string publishedAt = chosen.TryGetProperty("published_at", out var pa) ? pa.GetString() ?? "" : "";

        string setupName = "", setupUrl = "";
        long setupSize = 0;
        string zipName = "", zipUrl = "";
        long zipSize = 0;
        string shaSumsUrl = "";

        if (chosen.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                string name = asset.TryGetProperty("name", out var an) ? an.GetString() ?? "" : "";
                string dlUrl = asset.TryGetProperty("browser_download_url", out var adu) ? adu.GetString() ?? "" : "";
                long size = asset.TryGetProperty("size", out var asz) && asz.TryGetInt64(out var s) ? s : 0;

                if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                {
                    shaSumsUrl = dlUrl;
                }
                else if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                         (name.Contains("Setup", StringComparison.OrdinalIgnoreCase) || name.Contains("Installer", StringComparison.OrdinalIgnoreCase)))
                {
                    setupName = name;
                    setupUrl = dlUrl;
                    setupSize = size;
                }
                else if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                         (name.Contains("Win64", StringComparison.OrdinalIgnoreCase) || name.Contains("win-x64", StringComparison.OrdinalIgnoreCase)))
                {
                    zipName = name;
                    zipUrl = dlUrl;
                    zipSize = size;
                }
            }
        }

        bool preferSetup = IsInstalledMode && !string.IsNullOrWhiteSpace(setupUrl);
        string selectedName = preferSetup ? setupName : (!string.IsNullOrWhiteSpace(zipUrl) ? zipName : setupName);
        string selectedUrl = preferSetup ? setupUrl : (!string.IsNullOrWhiteSpace(zipUrl) ? zipUrl : setupUrl);
        long selectedSize = preferSetup ? setupSize : (!string.IsNullOrWhiteSpace(zipUrl) ? zipSize : setupSize);
        bool isZip = selectedName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

        bool hasUpdate = CompareSemVer(bestVersion, current) > 0 && !string.IsNullOrWhiteSpace(selectedUrl);
        string expectedSha = "";
        if (hasUpdate && !string.IsNullOrWhiteSpace(shaSumsUrl) && !string.IsNullOrWhiteSpace(selectedName))
        {
            expectedSha = await FetchExpectedSha256Async(shaSumsUrl, selectedName, cts.Token);
        }

        var info = new UpdateReleaseInfo(
            current,
            bestVersion,
            chosenTag,
            hasUpdate,
            chosenPre,
            body.Trim(),
            htmlUrl,
            selectedName,
            selectedUrl,
            selectedSize,
            expectedSha,
            isZip,
            publishedAt);

        if (hasUpdate)
        {
            CachedLatestRelease = info;
            UpdateAvailable?.Invoke(info);
        }

        return info;
    }

    private static async Task<string> FetchExpectedSha256Async(string shaSumsUrl, string assetName, CancellationToken ct)
    {
        foreach (string url in BuildDownloadCandidates(shaSumsUrl))
        {
            try
            {
                using var reqCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                reqCts.CancelAfter(TimeSpan.FromSeconds(10));
                string text = await Http.GetStringAsync(url, reqCts.Token);
                foreach (var rawLine in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string line = rawLine.Trim().TrimStart('\uFEFF');
                    if (line.Contains(assetName, StringComparison.OrdinalIgnoreCase))
                    {
                        var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 1 && parts[0].Length == 64)
                        {
                            return parts[0].ToUpperInvariant();
                        }
                    }
                }
                break;
            }
            catch { }
        }
        return "";
    }

    public static async Task<string> DownloadUpdateAsync(
        UpdateReleaseInfo release,
        IProgress<UpdateProgressInfo>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(release.DownloadUrl))
            throw new InvalidOperationException("当前发布版本缺少可下载的安装包资源。");

        string updateDir = Path.Combine(Path.GetTempPath(), "AuraDisc_Update");
        Directory.CreateDirectory(updateDir);

        string safeName = string.IsNullOrWhiteSpace(release.AssetName)
            ? (release.IsPortableZip ? $"AuraDisc_{release.LatestVersion}.zip" : $"AuraDisc_{release.LatestVersion}_Setup.exe")
            : release.AssetName;
        string targetPath = Path.Combine(updateDir, safeName);

        // Reuse already downloaded & verified package if present
        if (File.Exists(targetPath) && !string.IsNullOrWhiteSpace(release.ExpectedSha256))
        {
            string existingHash = await ComputeFileSha256Async(targetPath, ct);
            if (existingHash.Equals(release.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                ReadyToInstallFilePath = targetPath;
                ReadyToInstallRelease = release;
                progress?.Report(new UpdateProgressInfo(100, release.AssetSizeBytes, release.AssetSizeBytes, 0, "安装包已就绪，校验通过"));
                return targetPath;
            }
        }

        IsDownloading = true;
        try
        {
            var candidates = BuildDownloadCandidates(release.DownloadUrl);
            Exception? lastError = null;

            for (int idx = 0; idx < candidates.Count; idx++)
            {
                string url = candidates[idx];
                string sourceLabel = idx == 0 ? "GitHub 官方源" : $"高速镜像源 #{idx}";
                try
                {
                    progress?.Report(new UpdateProgressInfo(0, 0, release.AssetSizeBytes, 0, $"正在连接 {sourceLabel}..."));

                    using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                    resp.EnsureSuccessStatusCode();

                    long totalBytes = resp.Content.Headers.ContentLength ?? release.AssetSizeBytes;
                    string tempPart = targetPath + ".part";
                    if (File.Exists(tempPart)) File.Delete(tempPart);

                    await using var remoteStream = await resp.Content.ReadAsStreamAsync(ct);
                    await using var fileStream = new FileStream(tempPart, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
                    using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

                    byte[] buffer = new byte[65536];
                    long downloaded = 0;
                    var sw = Stopwatch.StartNew();
                    long lastReportMs = 0;

                    while (true)
                    {
                        int read = await remoteStream.ReadAsync(buffer, ct);
                        if (read <= 0) break;

                        await fileStream.WriteAsync(buffer.AsMemory(0, read), ct);
                        sha.AppendData(buffer, 0, read);
                        downloaded += read;

                        long elapsedMs = sw.ElapsedMilliseconds;
                        if (elapsedMs - lastReportMs >= 120 || downloaded == totalBytes)
                        {
                            lastReportMs = elapsedMs;
                            double speed = elapsedMs > 0 ? downloaded / (elapsedMs / 1000.0) : 0;
                            double pct = totalBytes > 0 ? Math.Clamp(downloaded * 100.0 / totalBytes, 0, 99.5) : 0;
                            string stage = $"正在从 {sourceLabel} 下载 ({FormatBytes(downloaded)} / {(totalBytes > 0 ? FormatBytes(totalBytes) : "未知")} · {FormatBytes((long)speed)}/s)";
                            progress?.Report(new UpdateProgressInfo(pct, downloaded, totalBytes, speed, stage));
                        }
                    }

                    await fileStream.FlushAsync(ct);
                    fileStream.Close();

                    progress?.Report(new UpdateProgressInfo(99.8, downloaded, totalBytes, 0, "正在校验 SHA-256 完整性..."));
                    string actualSha = Convert.ToHexString(sha.GetHashAndReset());
                    if (!string.IsNullOrWhiteSpace(release.ExpectedSha256) &&
                        !actualSha.Equals(release.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Delete(tempPart);
                        throw new InvalidDataException($"SHA-256 校验失败 (期望 {release.ExpectedSha256[..8]}..., 实际 {actualSha[..8]}...)");
                    }

                    File.Move(tempPart, targetPath, overwrite: true);
                    ReadyToInstallFilePath = targetPath;
                    ReadyToInstallRelease = release;
                    progress?.Report(new UpdateProgressInfo(100, downloaded, totalBytes, 0, "下载并校验完成，准备安装更新"));
                    BackgroundDownloadReady?.Invoke(release, targetPath);
                    return targetPath;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }

            throw new IOException($"所有下载源均失败：{lastError?.Message}", lastError);
        }
        finally
        {
            IsDownloading = false;
        }
    }

    /// <summary>
    /// Applies a downloaded update package (portable ZIP hot-swap or NSIS setup exe).
    /// Returns true if the external updater process launched cleanly (caller should exit app immediately).
    /// </summary>
    public static bool ApplyDownloadedUpdate(UpdateReleaseInfo release, string packagePath)
    {
        if (!File.Exists(packagePath))
            throw new FileNotFoundException("未找到已下载的更新包。", packagePath);

        if (!release.IsPortableZip || packagePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = packagePath,
                UseShellExecute = true
            });
            return true;
        }

        // Portable ZIP hot-swap: extract to temp staging folder, then spawn detached PowerShell helper
        string updateRoot = Path.Combine(Path.GetTempPath(), "AuraDisc_Update");
        string stageDir = Path.Combine(updateRoot, $"stage_{release.LatestVersion}_{Environment.ProcessId}");
        if (Directory.Exists(stageDir)) Directory.Delete(stageDir, true);
        Directory.CreateDirectory(stageDir);

        ZipFile.ExtractToDirectory(packagePath, stageDir, overwriteFiles: true);

        // Handle case where ZIP wraps files inside a single top-level folder
        string sourceDir = stageDir;
        if (!File.Exists(Path.Combine(sourceDir, "SpinoraNative.exe")))
        {
            var subDirs = Directory.GetDirectories(stageDir);
            if (subDirs.Length == 1 && File.Exists(Path.Combine(subDirs[0], "SpinoraNative.exe")))
            {
                sourceDir = subDirs[0];
            }
        }

        string appDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string exePath = Process.GetCurrentProcess().MainModule?.FileName
            ?? Path.Combine(appDir, "SpinoraNative.exe");
        int pid = Environment.ProcessId;

        string scriptPath = Path.Combine(updateRoot, "apply_update.ps1");
        string psScript = $@"
$ErrorActionPreference = 'SilentlyContinue'
$targetPid = {pid}
$sourceDir = '{EscapePsSingleQuoted(sourceDir)}'
$appDir = '{EscapePsSingleQuoted(appDir)}'
$exePath = '{EscapePsSingleQuoted(exePath)}'
$stageRoot = '{EscapePsSingleQuoted(stageDir)}'

for ($i = 0; $i -lt 40; $i++) {{
    if (-not (Get-Process -Id $targetPid -ErrorAction SilentlyContinue)) {{ break }}
    Start-Sleep -Milliseconds 500
}}

Start-Sleep -Milliseconds 300
$copied = $false
for ($attempt = 0; $attempt -lt 6; $attempt++) {{
    try {{
        Copy-Item -Path (Join-Path $sourceDir '*') -Destination $appDir -Recurse -Force -ErrorAction Stop
        $copied = $true
        break
    }} catch {{
        Start-Sleep -Milliseconds 600
    }}
}}

if (Test-Path $exePath) {{
    Start-Process -FilePath $exePath -WorkingDirectory $appDir
}}

Start-Sleep -Seconds 2
Remove-Item -Path $stageRoot -Recurse -Force -ErrorAction SilentlyContinue
";
        File.WriteAllText(scriptPath, psScript, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        });
        return true;
    }

    private static List<string> BuildDownloadCandidates(string originalUrl)
    {
        var list = new List<string>();
        if (!string.IsNullOrWhiteSpace(originalUrl))
        {
            list.Add(originalUrl);
            if (originalUrl.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
            {
                list.Add("https://ghfast.top/" + originalUrl);
                list.Add("https://gh-proxy.com/" + originalUrl);
            }
        }
        return list;
    }

    private static async Task<string> ComputeFileSha256Async(string path, CancellationToken ct)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        byte[] hash = await SHA256.HashDataAsync(fs, ct);
        return Convert.ToHexString(hash);
    }

    private static string EscapePsSingleQuoted(string value) => value.Replace("'", "''");

    private static string NormalizeVersion(string raw) => raw.Trim().TrimStart('v', 'V');

    public static int CompareSemVer(string a, string b)
    {
        var (aCore, aPre) = SplitSemVer(a);
        var (bCore, bPre) = SplitSemVer(b);

        for (int i = 0; i < 3; i++)
        {
            int cmp = aCore[i].CompareTo(bCore[i]);
            if (cmp != 0) return cmp;
        }

        // Stable release (no prerelease tag) > prerelease tag on same core version
        bool aHasPre = !string.IsNullOrEmpty(aPre);
        bool bHasPre = !string.IsNullOrEmpty(bPre);
        if (!aHasPre && !bHasPre) return 0;
        if (!aHasPre) return 1;
        if (!bHasPre) return -1;

        var aParts = aPre.Split('.');
        var bParts = bPre.Split('.');
        int len = Math.Max(aParts.Length, bParts.Length);
        for (int i = 0; i < len; i++)
        {
            if (i >= aParts.Length) return -1;
            if (i >= bParts.Length) return 1;
            bool aNum = int.TryParse(aParts[i], out int ai);
            bool bNum = int.TryParse(bParts[i], out int bi);
            int cmp = (aNum && bNum)
                ? ai.CompareTo(bi)
                : string.Compare(aParts[i], bParts[i], StringComparison.OrdinalIgnoreCase);
            if (cmp != 0) return cmp;
        }
        return 0;
    }

    private static (int[] Core, string Pre) SplitSemVer(string v)
    {
        string clean = NormalizeVersion(v);
        int dash = clean.IndexOf('-');
        string corePart = dash >= 0 ? clean[..dash] : clean;
        string prePart = dash >= 0 ? clean[(dash + 1)..] : "";
        var nums = corePart.Split('.');
        int[] core = new int[3];
        for (int i = 0; i < 3 && i < nums.Length; i++)
        {
            int.TryParse(nums[i], out core[i]);
        }
        return (core, prePart);
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        return $"{bytes / (1024.0 * 1024.0):F1} MB";
    }
}
