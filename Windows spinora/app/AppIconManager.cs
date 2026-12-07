using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace SpinoraNative;

public sealed record AppIconPreset(string Id, string Title, string Subtitle, string FileStem);

/// <summary>
/// Manages the 4 official AuraDisc icons (CD, CD Case, Gramophone, Cassette) plus user-selected custom icons.
/// Handles multi-resolution ICO conversion (via WinRT WIC) and live Win32/WinUI3 window + taskbar + tray icon updates.
/// </summary>
public static class AppIconManager
{
    public static readonly AppIconPreset[] OfficialPresets =
    {
        new("cd",         "流光 CD",   "官方默认 · 金属拉丝棱镜", "icon_cd"),
        new("cd_case",    "CD 盒子",   "磨砂亚克力光盘盒",       "icon_cd_case"),
        new("gramophone", "留声机",    "复古黄铜 3D 留声机",     "icon_gramophone"),
        new("cassette",   "磁带",      "半透明双轴复古磁带",     "icon_cassette"),
    };

    private const uint ImageIcon = 1;
    private const uint LrLoadFromFile = 0x00000010;
    private const uint WmSetIcon = 0x0080;
    private static readonly IntPtr IconSmall = (IntPtr)0;
    private static readonly IntPtr IconBig = (IntPtr)1;

    private static IntPtr _lastBigHIcon = IntPtr.Zero;
    private static IntPtr _lastSmallHIcon = IntPtr.Zero;

    public static event Action? IconChanged;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadImageW(IntPtr hInst, string lpszName, uint uType, int cxDesired, int cyDesired, uint fuLoad);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public static string GetIconsFolder() =>
        Path.Combine(AppContext.BaseDirectory, "Assets", "Icons");

    public static string GetCustomIconCacheDir()
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Spinora", "Icons");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string GetPresetPngPath(string id)
    {
        var preset = OfficialPresets.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase))
                     ?? OfficialPresets[0];
        return Path.Combine(GetIconsFolder(), preset.FileStem + ".png");
    }

    public static string GetPresetIcoPath(string id)
    {
        var preset = OfficialPresets.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase))
                     ?? OfficialPresets[0];
        return Path.Combine(GetIconsFolder(), preset.FileStem + ".ico");
    }

    public static string GetActivePngPath()
    {
        if (string.Equals(AtriumGlassSettings.AppIconId, "custom", StringComparison.OrdinalIgnoreCase))
        {
            string customPng = Path.Combine(GetCustomIconCacheDir(), "custom_app_icon.png");
            if (File.Exists(customPng)) return customPng;
            if (!string.IsNullOrWhiteSpace(AtriumGlassSettings.CustomAppIconPath) && File.Exists(AtriumGlassSettings.CustomAppIconPath))
                return AtriumGlassSettings.CustomAppIconPath;
        }
        return GetPresetPngPath(AtriumGlassSettings.AppIconId);
    }

    public static string GetActiveIcoPath()
    {
        if (string.Equals(AtriumGlassSettings.AppIconId, "custom", StringComparison.OrdinalIgnoreCase))
        {
            string customIco = Path.Combine(GetCustomIconCacheDir(), "custom_app_icon.ico");
            if (File.Exists(customIco)) return customIco;
            if (!string.IsNullOrWhiteSpace(AtriumGlassSettings.CustomAppIconPath)
                && AtriumGlassSettings.CustomAppIconPath.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)
                && File.Exists(AtriumGlassSettings.CustomAppIconPath))
                return AtriumGlassSettings.CustomAppIconPath;
        }
        return GetPresetIcoPath(AtriumGlassSettings.AppIconId);
    }

    public static void SelectOfficialPreset(string presetId)
    {
        var valid = OfficialPresets.Any(p => string.Equals(p.Id, presetId, StringComparison.OrdinalIgnoreCase))
            ? presetId.ToLowerInvariant()
            : "cd";
        AtriumGlassSettings.AppIconId = valid;
        AtriumGlassSettings.PatchAndSaveConfig(obj =>
        {
            obj["app_icon_id"] = valid;
        });
        IconChanged?.Invoke();
    }

    /// <summary>
    /// Imports a user-selected .ico / .png / .jpg / .webp image, converts it into a multi-resolution .ico + preview .png,
    /// saves it to config, and triggers live UI/Window/Tray icon refresh.
    /// </summary>
    public static async Task<bool> ImportCustomIconAsync(string sourceFilePath)
    {
        if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
            return false;

        try
        {
            string cacheDir = GetCustomIconCacheDir();
            string outIco = Path.Combine(cacheDir, "custom_app_icon.ico");
            string outPng = Path.Combine(cacheDir, "custom_app_icon.png");

            if (sourceFilePath.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(sourceFilePath, outIco, overwrite: true);
                // Try decoding ICO via WIC to generate PNG preview for UI
                try
                {
                    await ConvertImageToPngAndIcoAsync(sourceFilePath, outPng, null);
                }
                catch
                {
                    // Fallback: preview uses ICO directly
                    File.Copy(sourceFilePath, outPng, overwrite: true);
                }
            }
            else
            {
                await ConvertImageToPngAndIcoAsync(sourceFilePath, outPng, outIco);
            }

            AtriumGlassSettings.AppIconId = "custom";
            AtriumGlassSettings.CustomAppIconPath = sourceFilePath;
            AtriumGlassSettings.PatchAndSaveConfig(obj =>
            {
                obj["app_icon_id"] = "custom";
                obj["app_icon_custom_path"] = sourceFilePath;
            });
            IconChanged?.Invoke();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static async Task ConvertImageToPngAndIcoAsync(string srcPath, string outPngPath, string? outIcoPath)
    {
        var file = await StorageFile.GetFileFromPathAsync(srcPath);
        using IRandomAccessStream stream = await file.OpenAsync(FileAccessMode.Read);
        var decoder = await BitmapDecoder.CreateAsync(stream);

        // 1. Save 256x256 PNG preview
        byte[] png256 = await EncodeResizedPngAsync(decoder, 256);
        await File.WriteAllBytesAsync(outPngPath, png256);

        if (outIcoPath == null) return;

        // 2. Build multi-resolution PNG-compressed Windows .ICO (16, 32, 48, 128, 256)
        int[] sizes = { 16, 32, 48, 128, 256 };
        var blobs = new List<byte[]>(sizes.Length);
        foreach (int sz in sizes)
        {
            blobs.Add(sz == 256 ? png256 : await EncodeResizedPngAsync(decoder, (uint)sz));
        }

        using var fs = new FileStream(outIcoPath, FileMode.Create, FileAccess.Write);
        using var bw = new BinaryWriter(fs);
        bw.Write((short)0);
        bw.Write((short)1);
        bw.Write((short)sizes.Length);

        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            int sz = sizes[i];
            byte[] blob = blobs[i];
            bw.Write((byte)(sz >= 256 ? 0 : sz));
            bw.Write((byte)(sz >= 256 ? 0 : sz));
            bw.Write((byte)0);
            bw.Write((byte)0);
            bw.Write((short)1);
            bw.Write((short)32);
            bw.Write(blob.Length);
            bw.Write(offset);
            offset += blob.Length;
        }
        foreach (var blob in blobs)
        {
            bw.Write(blob);
        }
    }

    private static async Task<byte[]> EncodeResizedPngAsync(BitmapDecoder decoder, uint size)
    {
        var transform = new BitmapTransform
        {
            ScaledWidth = size,
            ScaledHeight = size,
            InterpolationMode = BitmapInterpolationMode.Fant,
        };
        var pixelData = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Straight,
            transform,
            ExifOrientationMode.RespectExifOrientation,
            ColorManagementMode.DoNotColorManage);
        byte[] pixels = pixelData.DetachPixelData();

        using var mem = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, mem);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, size, size, 96, 96, pixels);
        await encoder.FlushAsync();

        mem.Seek(0);
        var bytes = new byte[mem.Size];
        using var reader = new DataReader(mem);
        await reader.LoadAsync((uint)mem.Size);
        reader.ReadBytes(bytes);
        return bytes;
    }

    public static IntPtr LoadHIconFromFile(string? icoPath, int size)
    {
        if (string.IsNullOrWhiteSpace(icoPath) || !File.Exists(icoPath))
            return IntPtr.Zero;
        return LoadImageW(IntPtr.Zero, icoPath, ImageIcon, size, size, LrLoadFromFile);
    }

    /// <summary>
    /// Applies the currently selected icon to the WinUI 3 Window (AppWindow + Win32 WM_SETICON Big & Small).
    /// </summary>
    public static void ApplyToWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        string icoPath = GetActiveIcoPath();
        if (!File.Exists(icoPath)) return;

        try
        {
            var winId = Win32Interop.GetWindowIdFromWindow(hwnd);
            var appWin = AppWindow.GetFromWindowId(winId);
            appWin?.SetIcon(icoPath);
        }
        catch { }

        try
        {
            IntPtr hBig = LoadHIconFromFile(icoPath, 48);
            IntPtr hSmall = LoadHIconFromFile(icoPath, 16);
            if (hBig != IntPtr.Zero)
            {
                SendMessageW(hwnd, WmSetIcon, IconBig, hBig);
                if (_lastBigHIcon != IntPtr.Zero) DestroyIcon(_lastBigHIcon);
                _lastBigHIcon = hBig;
            }
            if (hSmall != IntPtr.Zero)
            {
                SendMessageW(hwnd, WmSetIcon, IconSmall, hSmall);
                if (_lastSmallHIcon != IntPtr.Zero) DestroyIcon(_lastSmallHIcon);
                _lastSmallHIcon = hSmall;
            }
        }
        catch { }
    }
}
