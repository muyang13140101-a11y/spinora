using System.Runtime.InteropServices;

namespace SpinoraNative;

/// <summary>
/// Pure Win32 Shell_NotifyIconW system tray icon with native popup menu (zero Chromium/WebView2).
/// </summary>
internal sealed class TrayIconService : IDisposable
{
    private const int WmApp = 0x8000;
    private const int WmTrayCallback = WmApp + 1;
    private const int WmLButtonUp = 0x0202;
    private const int WmRButtonUp = 0x0205;
    private const int WmCommand = 0x0111;

    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;
    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;

    private const uint CmdShow = 1001;
    private const uint CmdToggle = 1002;
    private const uint CmdPrev = 1003;
    private const uint CmdNext = 1004;
    private const uint CmdExit = 1005;

    private readonly IntPtr _hwnd;
    private readonly Action _onShow;
    private readonly Action<string> _onMediaCmd;
    private readonly Action _onExit;
    private readonly WndProcDelegate _wndProcDelegate;
    private readonly IntPtr _prevWndProc;
    private IntPtr _customHIcon = IntPtr.Zero;
    private bool _added;

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointStruct
    {
        public int X;
        public int Y;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NotifyIconData lpData);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string lpNewItem);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out PointStruct lpPoint);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenu(IntPtr hMenu, uint uFlags, int x, int y, int nReserved, IntPtr hWnd, IntPtr prcRect);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
    private static extern IntPtr CallWindowProc(IntPtr lpPrevWndFunc, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    public TrayIconService(IntPtr hwnd, Action onShow, Action<string> onMediaCmd, Action onExit)
    {
        _hwnd = hwnd;
        _onShow = onShow;
        _onMediaCmd = onMediaCmd;
        _onExit = onExit;

        _wndProcDelegate = SubclassWndProc;
        _prevWndProc = SetWindowLongPtr(_hwnd, -4, Marshal.GetFunctionPointerForDelegate(_wndProcDelegate));

        IntPtr initialIcon = AppIconManager.LoadHIconFromFile(AppIconManager.GetActiveIcoPath(), 32);
        if (initialIcon != IntPtr.Zero)
        {
            _customHIcon = initialIcon;
        }
        else
        {
            initialIcon = LoadIconW(IntPtr.Zero, (IntPtr)32512); // IDI_APPLICATION fallback
        }

        var nid = new NotifyIconData
        {
            cbSize = Marshal.SizeOf<NotifyIconData>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = NifMessage | NifIcon | NifTip,
            uCallbackMessage = WmTrayCallback,
            hIcon = initialIcon,
            szTip = "AuraDisc · 3D Music Visualizer (Native)",
        };
        _added = Shell_NotifyIconW(NimAdd, ref nid);
    }

    public void UpdateIcon(string? icoPath)
    {
        if (!_added) return;
        IntPtr nextIcon = AppIconManager.LoadHIconFromFile(icoPath, 32);
        if (nextIcon == IntPtr.Zero) return;

        var nid = new NotifyIconData
        {
            cbSize = Marshal.SizeOf<NotifyIconData>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = NifIcon,
            hIcon = nextIcon,
        };
        if (Shell_NotifyIconW(NimModify, ref nid))
        {
            if (_customHIcon != IntPtr.Zero) DestroyIcon(_customHIcon);
            _customHIcon = nextIcon;
        }
        else
        {
            DestroyIcon(nextIcon);
        }
    }

    private IntPtr SubclassWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WmTrayCallback)
        {
            int mouseMsg = lParam.ToInt32() & 0xFFFF;
            if (mouseMsg == WmLButtonUp)
            {
                _onShow();
            }
            else if (mouseMsg == WmRButtonUp)
            {
                ShowContextMenu();
            }
            return IntPtr.Zero;
        }
        if (msg == WmCommand)
        {
            uint cmd = (uint)(wParam.ToInt64() & 0xFFFF);
            switch (cmd)
            {
                case CmdShow: _onShow(); break;
                case CmdToggle: _onMediaCmd("toggle"); break;
                case CmdPrev: _onMediaCmd("prev"); break;
                case CmdNext: _onMediaCmd("next"); break;
                case CmdExit: _onExit(); break;
            }
        }
        return CallWindowProc(_prevWndProc, hWnd, msg, wParam, lParam);
    }

    private void ShowContextMenu()
    {
        IntPtr menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) return;
        try
        {
            AppendMenuW(menu, 0, (UIntPtr)CmdToggle, "播放 / 暂停");
            AppendMenuW(menu, 0, (UIntPtr)CmdPrev, "上一首");
            AppendMenuW(menu, 0, (UIntPtr)CmdNext, "下一首");
            AppendMenuW(menu, 0x0800, UIntPtr.Zero, ""); // Separator
            AppendMenuW(menu, 0, (UIntPtr)CmdShow, "显示主界面");
            AppendMenuW(menu, 0, (UIntPtr)CmdExit, "退出 Spinora");

            GetCursorPos(out var pt);
            SetForegroundWindow(_hwnd);
            TrackPopupMenu(menu, 0x0100, pt.X, pt.Y, 0, _hwnd, IntPtr.Zero);
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    public void Dispose()
    {
        if (_added)
        {
            var nid = new NotifyIconData
            {
                cbSize = Marshal.SizeOf<NotifyIconData>(),
                hWnd = _hwnd,
                uID = 1,
            };
            Shell_NotifyIconW(NimDelete, ref nid);
            _added = false;
        }
        if (_customHIcon != IntPtr.Zero)
        {
            DestroyIcon(_customHIcon);
            _customHIcon = IntPtr.Zero;
        }
    }
}
