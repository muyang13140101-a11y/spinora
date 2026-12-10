#![windows_subsystem = "windows"]

use std::io::Write;
use std::path::PathBuf;
use std::process::Command;
use std::sync::atomic::{AtomicBool, AtomicI32, Ordering};
use std::time::Instant;

use windows::core::w;
use windows::Win32::Foundation::{BOOL, HWND, LPARAM, LRESULT, RECT, WPARAM};
use windows::Win32::Graphics::Gdi::{
    BeginPaint, CreateSolidBrush, DeleteObject, EndPaint, FillRect, PAINTSTRUCT,
};
use windows::Win32::System::LibraryLoader::GetModuleHandleW;
use windows::Win32::UI::WindowsAndMessaging::{
    CreateWindowExW, DefWindowProcW, DispatchMessageW, GetClientRect, GetMessageW,
    GetSystemMetrics, MessageBoxW, PostQuitMessage, RegisterClassW, ShowCursor, ShowWindow,
    TranslateMessage, CS_HREDRAW, CS_VREDRAW, MB_ICONINFORMATION, MB_OK, MSG, SM_CXVIRTUALSCREEN,
    SM_CYVIRTUALSCREEN, SM_XVIRTUALSCREEN, SM_YVIRTUALSCREEN, SW_SHOW, WM_DESTROY, WM_KEYDOWN,
    WM_LBUTTONDOWN, WM_MOUSEMOVE, WM_PAINT, WM_RBUTTONDOWN, WM_SYSKEYDOWN, WNDCLASSW, WS_CHILD,
    WS_EX_TOOLWINDOW, WS_EX_TOPMOST, WS_POPUP, WS_VISIBLE,
};

static START_TICK: once_cell_shim::StartOnce = once_cell_shim::StartOnce::new();
static INIT_MOUSE_X: AtomicI32 = AtomicI32::new(i32::MIN);
static INIT_MOUSE_Y: AtomicI32 = AtomicI32::new(i32::MIN);
static IS_PREVIEW: AtomicBool = AtomicBool::new(false);

mod once_cell_shim {
    use std::sync::OnceLock;
    use std::time::Instant;

    pub struct StartOnce(OnceLock<Instant>);
    impl StartOnce {
        pub const fn new() -> Self {
            Self(OnceLock::new())
        }
        pub fn init(&self) {
            let _ = self.0.set(Instant::now());
        }
        pub fn elapsed_ms(&self) -> u128 {
            self.0.get().map(|t| t.elapsed().as_millis()).unwrap_or(0)
        }
    }
}

fn send_pipe_command(cmd: &str) -> bool {
    if let Ok(mut f) = std::fs::OpenOptions::new()
        .write(true)
        .open(r"\\.\pipe\SpinoraAmbientLock")
    {
        let _ = writeln!(f, "{cmd}");
        let _ = f.flush();
        return true;
    }
    false
}

fn find_spinora_exe() -> Option<PathBuf> {
    if let Ok(exe) = std::env::current_exe() {
        if let Some(dir) = exe.parent() {
            let candidate = dir.join("SpinoraNative.exe");
            if candidate.exists() {
                return Some(candidate);
            }
        }
    }
    None
}

unsafe extern "system" fn wnd_proc(hwnd: HWND, msg: u32, wparam: WPARAM, lparam: LPARAM) -> LRESULT {
    match msg {
        WM_PAINT => {
            let mut ps = PAINTSTRUCT::default();
            let hdc = unsafe { BeginPaint(hwnd, &mut ps) };
            let mut rc = RECT::default();
            let _ = unsafe { GetClientRect(hwnd, &mut rc) };
            let brush = unsafe { CreateSolidBrush(windows::Win32::Foundation::COLORREF(0x00120D0A)) };
            unsafe {
                FillRect(hdc, &rc, brush);
                let _ = DeleteObject(brush);
                let _ = EndPaint(hwnd, &ps);
            }
            LRESULT(0)
        }
        WM_MOUSEMOVE => {
            if !IS_PREVIEW.load(Ordering::Relaxed) && START_TICK.elapsed_ms() >= 500 {
                let x = (lparam.0 & 0xFFFF) as i16 as i32;
                let y = ((lparam.0 >> 16) & 0xFFFF) as i16 as i32;
                let ix = INIT_MOUSE_X.load(Ordering::Relaxed);
                if ix == i32::MIN {
                    INIT_MOUSE_X.store(x, Ordering::Relaxed);
                    INIT_MOUSE_Y.store(y, Ordering::Relaxed);
                } else {
                    let iy = INIT_MOUSE_Y.load(Ordering::Relaxed);
                    let dx = x - ix;
                    let dy = y - iy;
                    if dx * dx + dy * dy >= 144 {
                        unsafe { PostQuitMessage(0) };
                    }
                }
            }
            LRESULT(0)
        }
        WM_LBUTTONDOWN | WM_RBUTTONDOWN | WM_KEYDOWN | WM_SYSKEYDOWN => {
            if !IS_PREVIEW.load(Ordering::Relaxed) && START_TICK.elapsed_ms() >= 300 {
                unsafe { PostQuitMessage(0) };
            }
            LRESULT(0)
        }
        WM_DESTROY => {
            unsafe { PostQuitMessage(0) };
            LRESULT(0)
        }
        _ => unsafe { DefWindowProcW(hwnd, msg, wparam, lparam) },
    }
}

fn run_fullscreen_saver() {
    START_TICK.init();
    let connected = send_pipe_command("ENTER_AMBIENT");
    if !connected {
        if let Some(exe) = find_spinora_exe() {
            let _ = Command::new(exe).arg("--ambient").spawn();
        }
    }

    unsafe {
        let hinst = GetModuleHandleW(None).unwrap_or_default();
        let cls_name = w!("SpinoraSaverWnd");
        let wc = WNDCLASSW {
            style: CS_HREDRAW | CS_VREDRAW,
            lpfnWndProc: Some(wnd_proc),
            hInstance: hinst.into(),
            lpszClassName: cls_name,
            ..Default::default()
        };
        RegisterClassW(&wc);

        let vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
        let vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        let vw = GetSystemMetrics(SM_CXVIRTUALSCREEN);
        let vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);

        // If SpinoraNative is running and handling fullscreen, keep this window transparent/overlay-free
        // or cover secondary displays cleanly; here we run a lightweight input-guard window so Windows
        // tracks screensaver lifecycle and exits cleanly back to LogonUI / desktop.
        let hwnd = CreateWindowExW(
            if connected { WS_EX_TOOLWINDOW } else { WS_EX_TOPMOST | WS_EX_TOOLWINDOW },
            cls_name,
            w!("Spinora Ambient Screensaver"),
            WS_POPUP | WS_VISIBLE,
            if connected { -32000 } else { vx },
            if connected { -32000 } else { vy },
            if connected { 1 } else { vw },
            if connected { 1 } else { vh },
            None,
            None,
            hinst,
            None,
        )
        .unwrap_or_default();

        let _ = ShowWindow(hwnd, SW_SHOW);
        ShowCursor(BOOL(0));

        let mut msg = MSG::default();
        while GetMessageW(&mut msg, None, 0, 0).as_bool() {
            let _ = TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }

        ShowCursor(BOOL(1));
    }

    let _ = send_pipe_command("EXIT_AMBIENT");
}

fn run_preview(parent_raw: isize) {
    IS_PREVIEW.store(true, Ordering::Relaxed);
    START_TICK.init();
    unsafe {
        let parent = HWND(parent_raw as *mut _);
        let mut rc = RECT::default();
        let _ = GetClientRect(parent, &mut rc);
        let hinst = GetModuleHandleW(None).unwrap_or_default();
        let cls_name = w!("SpinoraSaverPreviewWnd");
        let wc = WNDCLASSW {
            style: CS_HREDRAW | CS_VREDRAW,
            lpfnWndProc: Some(wnd_proc),
            hInstance: hinst.into(),
            lpszClassName: cls_name,
            ..Default::default()
        };
        RegisterClassW(&wc);

        let hwnd = CreateWindowExW(
            Default::default(),
            cls_name,
            w!("Spinora Preview"),
            WS_CHILD | WS_VISIBLE,
            0,
            0,
            rc.right - rc.left,
            rc.bottom - rc.top,
            parent,
            None,
            hinst,
            None,
        )
        .unwrap_or_default();

        let _ = ShowWindow(hwnd, SW_SHOW);
        let mut msg = MSG::default();
        while GetMessageW(&mut msg, None, 0, 0).as_bool() {
            let _ = TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
    }
}

fn main() {
    let args: Vec<String> = std::env::args().skip(1).collect();
    let joined = args.join(" ");
    let lower = joined.to_ascii_lowercase();

    if lower.starts_with("/p") || lower.starts_with("-p") {
        let hwnd_val = args
            .iter()
            .filter_map(|a| a.trim_start_matches(|c: char| !c.is_ascii_digit()).parse::<isize>().ok())
            .next()
            .unwrap_or(0);
        if hwnd_val != 0 {
            run_preview(hwnd_val);
        }
        return;
    }

    if lower.starts_with("/c") || lower.starts_with("-c") {
        unsafe {
            let _ = MessageBoxW(
                None,
                w!("AuraDisc 流光碟动态封面屏保已就绪。\n当 AuraDisc 正在运行时，屏保将自动以 120fps 全屏纯净模式展示当前动态封面与歌词。\n建议在系统屏保设置中勾选「在恢复时显示登录屏幕」。"),
                w!("AuraDisc 流光碟 · 屏幕保护程序"),
                MB_OK | MB_ICONINFORMATION,
            );
        }
        return;
    }

    // Default or /s
    run_fullscreen_saver();
}
