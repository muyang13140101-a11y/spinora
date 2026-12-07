use super::bus::BusCommand;
use super::config::AppConfig;
use super::{get_runtime, init_runtime};
use std::ffi::{CStr, CString, c_char};

fn to_c_string(s: &str) -> *mut c_char {
    CString::new(s)
        .unwrap_or_else(|_| CString::new("").unwrap())
        .into_raw()
}

unsafe fn from_c_str(ptr: *const c_char) -> Option<String> {
    if ptr.is_null() {
        return None;
    }
    unsafe { CStr::from_ptr(ptr) }.to_str().ok().map(|s| s.to_string())
}

/// Returns:
/// 0 = OK
/// 1 = Already running (single-instance mutex conflict)
/// -1 = I/O or internal error
#[unsafe(no_mangle)]
pub extern "C" fn spinora_l0_init(app_dir_utf8: *const c_char) -> i32 {
    let dir = unsafe { from_c_str(app_dir_utf8) }.map(std::path::PathBuf::from);
    match init_runtime(dir) {
        Ok(_) => 0,
        Err(super::InitError::AlreadyRunning) => 1,
        Err(_) => -1,
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l0_get_version() -> *mut c_char {
    to_c_string(env!("CARGO_PKG_VERSION"))
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l0_log(level: *const c_char, source: *const c_char, message: *const c_char) {
    let Some(rt) = get_runtime() else { return };
    let lvl = unsafe { from_c_str(level) }.unwrap_or_else(|| "INFO".to_string());
    let src = unsafe { from_c_str(source) }.unwrap_or_else(|| "UI".to_string());
    let msg = unsafe { from_c_str(message) }.unwrap_or_default();
    rt.logger.write(&lvl, &src, &msg);
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l0_load_config_json() -> *mut c_char {
    let Some(rt) = get_runtime() else {
        return to_c_string("{}");
    };
    let cfg = rt.config.load().unwrap_or_default();
    let json = serde_json::to_string(&cfg).unwrap_or_else(|_| "{}".to_string());
    to_c_string(&json)
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l0_save_config_json(json_utf8: *const c_char) -> i32 {
    let Some(rt) = get_runtime() else { return -1 };
    let Some(raw) = (unsafe { from_c_str(json_utf8) }) else {
        return -2;
    };
    let Ok(cfg) = serde_json::from_str::<AppConfig>(&raw) else {
        return -3;
    };
    if rt.config.save(&cfg).is_ok() { 0 } else { -4 }
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l0_dispatch_ping(tag_utf8: *const c_char) -> i32 {
    let Some(rt) = get_runtime() else { return -1 };
    let tag = unsafe { from_c_str(tag_utf8) }.unwrap_or_else(|| "ping".to_string());
    if rt.bus.dispatch(BusCommand::Ping(tag)) { 0 } else { -2 }
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l0_free_string(ptr: *mut c_char) {
    if !ptr.is_null() {
        unsafe {
            let _ = CString::from_raw(ptr);
        }
    }
}
