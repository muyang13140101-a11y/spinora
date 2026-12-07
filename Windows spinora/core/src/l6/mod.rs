pub mod exporter;
pub mod gifts;

use crate::l2::l2_lock;
use crate::l3::scene::L3Scene;
use gifts::{EchoPayload, SealGiftPayload};
use std::ffi::{CStr, CString, c_char};
use std::path::PathBuf;

fn to_c_string(s: &str) -> *mut c_char {
    CString::new(s)
        .unwrap_or_else(|_| CString::new("").unwrap())
        .into_raw()
}

unsafe fn from_c_str(ptr: *const c_char) -> Option<String> {
    if ptr.is_null() {
        return None;
    }
    unsafe { CStr::from_ptr(ptr) }
        .to_str()
        .ok()
        .map(|s| s.to_string())
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l6_gift_random_json() -> *mut c_char {
    match gifts::fetch_random_gift() {
        Ok(v) => to_c_string(&v.to_string()),
        Err(e) => to_c_string(&serde_json::json!({ "ok": false, "error": e }).to_string()),
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l6_gift_lookup_json(id_utf8: *const c_char) -> *mut c_char {
    let id = unsafe { from_c_str(id_utf8) }.unwrap_or_default();
    match gifts::lookup_gift(&id) {
        Ok(v) => to_c_string(&v.to_string()),
        Err(e) => to_c_string(&serde_json::json!({ "ok": false, "error": e }).to_string()),
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l6_gift_echo_json(
    gift_id_utf8: *const c_char,
    msg_utf8: *const c_char,
    email_utf8: *const c_char,
) -> *mut c_char {
    let payload = EchoPayload {
        gift_id: unsafe { from_c_str(gift_id_utf8) }.unwrap_or_default(),
        message: unsafe { from_c_str(msg_utf8) }.unwrap_or_default(),
        reply_email: unsafe { from_c_str(email_utf8) }.unwrap_or_default(),
    };
    match gifts::send_echo(&payload) {
        Ok(v) => to_c_string(&v.to_string()),
        Err(e) => to_c_string(&serde_json::json!({ "ok": false, "error": e }).to_string()),
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l6_gift_seal_json(json_utf8: *const c_char) -> *mut c_char {
    let raw = unsafe { from_c_str(json_utf8) }.unwrap_or_default();
    let Ok(payload) = serde_json::from_str::<SealGiftPayload>(&raw) else {
        return to_c_string(r#"{"ok":false,"error":"无效的封存参数"}"#);
    };
    match gifts::seal_gift(&payload) {
        Ok(v) => to_c_string(&v.to_string()),
        Err(e) => to_c_string(&serde_json::json!({ "ok": false, "error": e }).to_string()),
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l6_export_4k_card_png(path_utf8: *const c_char) -> i32 {
    let Some(path_str) = (unsafe { from_c_str(path_utf8) }) else { return -1 };
    let Ok(l2_guard) = l2_lock().lock() else { return -2 };
    let Some(l2) = l2_guard.as_ref() else { return -3 };
    let mut temp_scene = L3Scene::new(&l2.gpu, wgpu::TextureFormat::Bgra8UnormSrgb, 3840, 2160);
    match exporter::export_scene_png(&l2.gpu, &mut temp_scene, 3840, 2160, &PathBuf::from(path_str)) {
        Ok(()) => 0,
        Err(_) => -4,
    }
}
