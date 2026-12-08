pub mod lyrics;
pub mod motion_cover;
pub mod mv_resolver;
pub mod oauth;
pub mod pronounce;
pub mod smtc;
pub mod t2s;
pub mod updater;
pub mod webdav;

use crate::l0::get_runtime;
use std::ffi::{CStr, CString, c_char};
use std::sync::{Arc, OnceLock};

static OAUTH_SERVER: OnceLock<Arc<oauth::OAuthServer>> = OnceLock::new();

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
pub extern "C" fn spinora_l1_start_oauth_listener(port: u16) -> i32 {
    let Some(rt) = get_runtime() else { return -1 };
    let target_port = if port == 0 { 8888 } else { port };
    OAUTH_SERVER.get_or_init(|| oauth::OAuthServer::start(target_port, rt.logger.clone()));
    0
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l1_poll_oauth_json() -> *mut c_char {
    let res = OAUTH_SERVER
        .get()
        .map(|s| s.take_result())
        .unwrap_or_default();
    to_c_string(&serde_json::to_string(&res).unwrap_or_else(|_| "{}".to_string()))
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l1_smtc_query_json(
    cmd_utf8: *const c_char,
    preferred_app_utf8: *const c_char,
) -> *mut c_char {
    let cmd = unsafe { from_c_str(cmd_utf8) }.filter(|s| !s.is_empty());
    let pref = unsafe { from_c_str(preferred_app_utf8) }.filter(|s| !s.is_empty());
    let val = smtc::query_or_control(cmd.as_deref(), pref.as_deref());
    to_c_string(&val.to_string())
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l1_smtc_list_sessions_json() -> *mut c_char {
    to_c_string(&smtc::list_sessions().to_string())
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l1_fetch_lyrics_json(
    title_utf8: *const c_char,
    artist_utf8: *const c_char,
) -> *mut c_char {
    let title = unsafe { from_c_str(title_utf8) }.unwrap_or_default();
    let artist = unsafe { from_c_str(artist_utf8) }.unwrap_or_default();
    match lyrics::fetch_lyrics_native(&title, &artist) {
        Ok(res) => to_c_string(&serde_json::to_string(&res).unwrap_or_else(|_| "{}".to_string())),
        Err(err) => to_c_string(&serde_json::json!({ "found": false, "error": err }).to_string()),
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l1_fetch_lyrics_v2_json(
    title_utf8: *const c_char,
    artist_utf8: *const c_char,
    album_utf8: *const c_char,
    duration_ms: i64,
    allow_machine_translate: bool,
) -> *mut c_char {
    let title = unsafe { from_c_str(title_utf8) }.unwrap_or_default();
    let artist = unsafe { from_c_str(artist_utf8) }.unwrap_or_default();
    let album = unsafe { from_c_str(album_utf8) }.unwrap_or_default();
    match lyrics::fetch_lyrics_native_v2(&title, &artist, &album, duration_ms, allow_machine_translate) {
        Ok(res) => to_c_string(&serde_json::to_string(&res).unwrap_or_else(|_| "{}".to_string())),
        Err(err) => to_c_string(&serde_json::json!({ "found": false, "error": err }).to_string()),
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l1_resolve_motion_cover_json(
    title_utf8: *const c_char,
    artist_utf8: *const c_char,
    album_utf8: *const c_char,
    source_pref_utf8: *const c_char,
) -> *mut c_char {
    let title = unsafe { from_c_str(title_utf8) }.unwrap_or_default();
    let artist = unsafe { from_c_str(artist_utf8) }.unwrap_or_default();
    let album = unsafe { from_c_str(album_utf8) }.unwrap_or_default();
    let pref = unsafe { from_c_str(source_pref_utf8) }.unwrap_or_else(|| "auto".to_string());
    let res = motion_cover::resolve_motion_cover(&title, &artist, &album, &pref);
    to_c_string(&serde_json::to_string(&res).unwrap_or_else(|_| r#"{"found":false}"#.to_string()))
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l1_resolve_mv_json(
    title_utf8: *const c_char,
    artist_utf8: *const c_char,
    force_refresh: bool,
) -> *mut c_char {
    let title = unsafe { from_c_str(title_utf8) }.unwrap_or_default();
    let artist = unsafe { from_c_str(artist_utf8) }.unwrap_or_default();
    let res = mv_resolver::resolve_mv(&title, &artist, force_refresh);
    to_c_string(&serde_json::to_string(&res).unwrap_or_else(|_| r#"{"found":false,"candidates":[]}"#.to_string()))
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l1_to_simplified_chinese(text_utf8: *const c_char) -> *mut c_char {
    let text = unsafe { from_c_str(text_utf8) }.unwrap_or_default();
    to_c_string(&t2s::to_simplified_chinese(&text))
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l1_webdav_request_json(
    method_utf8: *const c_char,
    url_utf8: *const c_char,
    user_utf8: *const c_char,
    pass_utf8: *const c_char,
    body_utf8: *const c_char,
) -> *mut c_char {
    let method = unsafe { from_c_str(method_utf8) }.unwrap_or_else(|| "GET".to_string());
    let url = unsafe { from_c_str(url_utf8) }.unwrap_or_default();
    let user = unsafe { from_c_str(user_utf8) }.unwrap_or_default();
    let pass = unsafe { from_c_str(pass_utf8) }.unwrap_or_default();
    let body = unsafe { from_c_str(body_utf8) };

    match webdav::webdav_request(&method, &url, &user, &pass, body.as_deref()) {
        Ok(res) => to_c_string(&serde_json::to_string(&res).unwrap_or_else(|_| "{}".to_string())),
        Err(err) => to_c_string(&serde_json::json!({ "ok": false, "status": 0, "body": err }).to_string()),
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l1_check_update_json() -> *mut c_char {
    match updater::check_for_updates() {
        Ok(res) => to_c_string(&serde_json::to_string(&res).unwrap_or_else(|_| "{}".to_string())),
        Err(err) => to_c_string(&serde_json::json!({ "hasUpdate": false, "error": err }).to_string()),
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn spinora_l1_install_update_json(
    url_utf8: *const c_char,
    version_utf8: *const c_char,
    sha256_utf8: *const c_char,
) -> *mut c_char {
    let url = unsafe { from_c_str(url_utf8) }.unwrap_or_default();
    let ver = unsafe { from_c_str(version_utf8) }.unwrap_or_default();
    let sha = unsafe { from_c_str(sha256_utf8) }.unwrap_or_default();
    match updater::download_and_launch_installer(&url, &ver, &sha) {
        Ok(path) => to_c_string(&serde_json::json!({ "ok": true, "path": path }).to_string()),
        Err(err) => to_c_string(&serde_json::json!({ "ok": false, "error": err }).to_string()),
    }
}
