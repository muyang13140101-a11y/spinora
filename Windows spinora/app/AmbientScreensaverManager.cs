using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;

namespace SpinoraNative;

/// <summary>
/// Manages Pure Ambient Fullscreen / Windows Screensaver (.scr) integration:
/// - Named Pipe IPC (`\\.\pipe\SpinoraAmbientLock`) for instant zero-audio-cut handoff from `SpinoraSaver.scr`
/// - System idle detection (`GetLastInputInfo`)
/// - Display keep-awake (`SetThreadExecutionState`) and Topmost Fullscreen toggling
/// </summary>
internal static class AmbientScreensaverManager
{
    public const string PipeName = "SpinoraAmbientLock";

    private const uint ES_CONTINUOUS = 0x80000000;
    private const uint ES_DISPLAY_REQUIRED = 0x00000002;

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    [DllImport("kernel32.dll")]
    private static extern uint GetTickCount();

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint esFlags);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    public static double GetSystemIdleSeconds()
    {
        var lii = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref lii)) return 0.0;
        uint elapsedMs = unchecked(GetTickCount() - lii.dwTime);
        return elapsedMs / 1000.0;
    }

    public static void SetDisplayKeepAwake(bool keepAwake)
    {
        SetThreadExecutionState(keepAwake ? (ES_CONTINUOUS | ES_DISPLAY_REQUIRED) : ES_CONTINUOUS);
    }

    public static void SetWindowTopMost(IntPtr hwnd, bool topMost)
    {
        if (hwnd == IntPtr.Zero) return;
        SetWindowPos(hwnd, topMost ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    public static void StartPipeServer(CancellationToken ct, Action<bool> onAmbientCommand)
    {
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(
                        PipeName,
                        PipeDirection.In,
                        1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                    using var reader = new StreamReader(server, Encoding.UTF8, leaveOpen: false);
                    string? line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        string cmd = line.Trim().ToUpperInvariant();
                        if (cmd == "ENTER_AMBIENT") onAmbientCommand(true);
                        else if (cmd == "EXIT_AMBIENT") onAmbientCommand(false);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    await Task.Delay(300, ct).ConfigureAwait(false);
                }
            }
        }, ct);
    }
}
