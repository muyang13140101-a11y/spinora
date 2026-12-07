use base64::{Engine as _, engine::general_purpose::STANDARD as BASE64};
use serde_json::{Value, json};
use std::sync::{Mutex, OnceLock, mpsc};
use std::time::{Duration, Instant};
use windows::Media::Control::{
    GlobalSystemMediaTransportControlsSession,
    GlobalSystemMediaTransportControlsSessionManager,
    GlobalSystemMediaTransportControlsSessionPlaybackStatus,
};
use windows::Storage::Streams::{Buffer, DataReader, InputStreamOptions};

static THUMB_CACHE: OnceLock<Mutex<Option<(String, String)>>> = OnceLock::new();
static LAST_SENT_THUMB_KEY: OnceLock<Mutex<String>> = OnceLock::new();
static PREV_TRACK_THUMB_SIG: OnceLock<Mutex<Option<(String, u64)>>> = OnceLock::new();
static FALLBACK_CLOCK: OnceLock<Mutex<(String, Instant, i64, bool)>> = OnceLock::new();
static LAST_CONTROL_CMD: OnceLock<Mutex<Option<(String, Instant)>>> = OnceLock::new();

enum SmtcWorkerReq {
    QueryOrControl {
        cmd: Option<String>,
        preferred_app: Option<String>,
        reply: mpsc::SyncSender<Value>,
    },
    ListSessions {
        reply: mpsc::SyncSender<Value>,
    },
}

static SMTC_WORKER_TX: OnceLock<mpsc::Sender<SmtcWorkerReq>> = OnceLock::new();

fn smtc_worker_tx() -> &'static mpsc::Sender<SmtcWorkerReq> {
    SMTC_WORKER_TX.get_or_init(|| {
        let (tx, rx) = mpsc::channel::<SmtcWorkerReq>();
        std::thread::Builder::new()
            .name("spinora-smtc-mta".to_string())
            .spawn(move || {
                let mut cached_mgr: Option<GlobalSystemMediaTransportControlsSessionManager> = None;
                let mut last_mgr_refresh = Instant::now();
                while let Ok(req) = rx.recv() {
                    // Reuse the WinRT SessionManager on this persistent MTA thread;
                    // refresh only if missing or every 30s to avoid per-poll COM churn.
                    if cached_mgr.is_none() || last_mgr_refresh.elapsed() > Duration::from_secs(30) {
                        if let Some(m) = request_manager_mta() {
                            cached_mgr = Some(m);
                            last_mgr_refresh = Instant::now();
                        }
                    }
                    match req {
                        SmtcWorkerReq::QueryOrControl { cmd, preferred_app, reply } => {
                            let val = query_or_control_inner(
                                cached_mgr.as_ref(),
                                cmd.as_deref(),
                                preferred_app.as_deref(),
                            );
                            let _ = reply.send(val);
                        }
                        SmtcWorkerReq::ListSessions { reply } => {
                            let val = list_sessions_inner(cached_mgr.as_ref());
                            let _ = reply.send(val);
                        }
                    }
                }
            })
            .expect("spawn spinora-smtc-mta");
        tx
    })
}

fn should_throttle_control(action: &str) -> bool {
    // Do not throttle seek commands; deduplicate rapid duplicate play/pause/toggle/skip bursts (<180ms)
    if action.starts_with("seek:") {
        return false;
    }
    let m = LAST_CONTROL_CMD.get_or_init(|| Mutex::new(None));
    if let Ok(mut guard) = m.lock() {
        let now = Instant::now();
        if let Some((ref prev_act, prev_t)) = *guard {
            if prev_act == action && now.duration_since(prev_t) < Duration::from_millis(180) {
                return true;
            }
        }
        *guard = Some((action.to_string(), now));
    }
    false
}

fn thumb_cache() -> &'static Mutex<Option<(String, String)>> {
    THUMB_CACHE.get_or_init(|| Mutex::new(None))
}

fn last_sent_thumb_key() -> &'static Mutex<String> {
    LAST_SENT_THUMB_KEY.get_or_init(|| Mutex::new(String::new()))
}

fn fallback_clock() -> &'static Mutex<(String, Instant, i64, bool)> {
    FALLBACK_CLOCK.get_or_init(|| Mutex::new((String::new(), Instant::now(), 0, true)))
}

/// Explicit blacklist for chat, short-video, live-stream, meeting, video-player, and game apps
/// (e.g. WeChat Channels `微信视频号` / `WeChatAppEx.exe`, Douyin, Bilibili video, QQLive, PotPlayer, VLC)
/// so non-music media NEVER hijacks Spinora.
fn is_blocked_non_music_app(lower_id: &str) -> bool {
    const BLOCKED_KEYWORDS: &[&str] = &[
        "wechat",
        "weixin",
        "wxwork",
        "douyin",
        "tiktok",
        "kuaishou",
        "bilibili",
        "acfun",
        "huya",
        "douyu",
        "twitch",
        "dingtalk",
        "feishu",
        "lark",
        "wemeet",
        "tencentmeeting",
        "voov",
        "zoom",
        "teams",
        "slack",
        "discord",
        "telegram",
        "whatsapp",
        "skype",
        "qqlive",
        "tencentvideo",
        "iqiyi",
        "qiyi",
        "youku",
        "mgtv",
        "potplayer",
        "vlc",
        "mpv",
        "mpc-hc",
        "mpc-be",
        "kmplayer",
        "xunlei",
        "thunder",
        "baofeng",
        "zunevideo",
        "jianying",
        "capcut",
        "wallpaper32",
        "wallpaper64",
        "wallpaper_engine",
        "steam",
        "epicgames",
        "gamebar",
        "obs64",
        "snipaste",
    ];
    if BLOCKED_KEYWORDS.iter().any(|kw| lower_id.contains(kw)) {
        return true;
    }
    // Block Tencent QQ IM (`QQ.exe` / `Tencent.QQ` / `NTQQ`) while keeping `QQMusic` allowed!
    if !lower_id.contains("qqmusic")
        && (lower_id == "qq"
            || lower_id == "qq.exe"
            || lower_id.ends_with("\\qq.exe")
            || lower_id.ends_with("/qq.exe")
            || lower_id.contains("tencent.qq")
            || lower_id.contains("ntqq"))
    {
        return true;
    }
    false
}

fn is_non_music_metadata(title: &str, artist: &str) -> bool {
    let combined = format!("{} {}", title.to_lowercase(), artist.to_lowercase());
    const VIDEO_NOISE: &[&str] = &[
        "视频号",
        "微信",
        "wechat",
        "抖音",
        "快手",
        "哔哩哔哩",
        "bilibili",
        "小红书",
        "微博视频",
        ".mp4",
        ".mkv",
        ".avi",
        ".mov",
        ".flv",
        ".wmv",
        "语音消息",
    ];
    VIDEO_NOISE.iter().any(|kw| combined.contains(kw))
}

/// Strict Music-Only Classifier:
/// Maps Windows SourceAppUserModelId or EXE name to `(appKey, displayName, basePriority)`.
/// Non-music / unknown apps return `basePriority = -10_000` so ONLY genuine music apps can connect!
pub fn classify_app(app_id: &str) -> (&'static str, String, i32) {
    let lower = app_id.to_lowercase();
    if is_spinora_session(&lower) || is_blocked_non_music_app(&lower) {
        return ("blocked", String::new(), -10_000);
    }

    if lower.contains("spotify") {
        ("spotify", "Spotify".to_string(), 100)
    } else if lower.contains("cloudmusic")
        || lower.contains("netease")
        || lower.contains("orpheus")
        || lower.contains("hyplayer")
    {
        ("netease", "网易云音乐".to_string(), 98)
    } else if lower.contains("qqmusic") {
        ("qqmusic", "QQ 音乐".to_string(), 98)
    } else if lower.contains("kugou") {
        ("kugou", "酷狗音乐".to_string(), 96)
    } else if lower.contains("kuwo") || lower.contains("kwmusic") {
        ("kuwo", "酷我音乐".to_string(), 94)
    } else if lower.contains("applemusic")
        || lower.contains("appleinc.applemusic")
        || lower.contains("apple music")
        || lower.contains("amusic")
        || lower.contains("itunes")
        || lower.contains("cider")
    {
        ("applemusic", "Apple Music".to_string(), 96)
    } else if lower.contains("qishui") || lower.contains("soda") {
        ("qishui", "汽水音乐".to_string(), 94)
    } else if lower.contains("tidal") {
        ("tidal", "TIDAL".to_string(), 94)
    } else if lower.contains("qobuz") {
        ("qobuz", "Qobuz".to_string(), 94)
    } else if lower.contains("deezer") {
        ("deezer", "Deezer".to_string(), 92)
    } else if lower.contains("youtubemusic")
        || lower.contains("youtube music")
        || lower.contains("ytmdesktop")
        || lower.contains("pear-desktop")
    {
        ("youtubemusic", "YouTube Music".to_string(), 92)
    } else if lower.contains("yesplaymusic") {
        ("yesplaymusic", "YesPlayMusic".to_string(), 92)
    } else if lower.contains("lx-music")
        || lower.contains("lxmusic")
        || lower.contains("musicfree")
        || lower.contains("listen1")
        || lower.contains("algermusic")
        || lower.contains("splayer")
    {
        ("lxmusic", "洛雪音乐".to_string(), 92)
    } else if lower.contains("migu") {
        ("migu", "咪咕音乐".to_string(), 90)
    } else if lower.contains("bodian") {
        ("bodian", "波点音乐".to_string(), 90)
    } else if lower.contains("roon") {
        ("roon", "Roon".to_string(), 92)
    } else if lower.contains("audirvana") {
        ("audirvana", "Audirvana".to_string(), 92)
    } else if lower.contains("foobar2000") {
        ("foobar2000", "foobar2000".to_string(), 88)
    } else if lower.contains("aimp") {
        ("aimp", "AIMP".to_string(), 88)
    } else if lower.contains("musicbee") {
        ("musicbee", "MusicBee".to_string(), 88)
    } else if lower.contains("dopamine")
        || lower.contains("harmonoid")
        || lower.contains("mediamonkey")
        || lower.contains("winamp")
        || lower.contains("zunemusic")
    {
        ("localmusic", "本地音乐".to_string(), 84)
    } else if lower.contains("chrome")
        || lower.contains("msedge")
        || lower.contains("firefox")
        || lower.contains("brave")
        || lower.contains("opera")
        || lower.contains("arc")
    {
        ("browser", "网页音乐".to_string(), 65)
    } else {
        // Strict Music-Only Policy: reject unrecognized non-music apps (e.g. WeChatAppEx, mini-programs, video tools)
        ("blocked", String::new(), -10_000)
    }
}

fn find_verified_web_music_window() -> Option<WinPlayerCandidate> {
    let mut list: Vec<WinPlayerCandidate> = Vec::new();
    unsafe {
        EnumWindows(enum_windows_proc, (&mut list as *mut Vec<WinPlayerCandidate>) as isize);
    }
    list.into_iter().find(|c| {
        c.exe_name == "chrome.exe"
            || c.exe_name == "msedge.exe"
            || c.exe_name == "firefox.exe"
            || c.exe_name == "brave.exe"
    })
}

fn is_spinora_session(app_id: &str) -> bool {
    app_id.to_lowercase().contains("spinora")
}

fn request_manager_mta() -> Option<GlobalSystemMediaTransportControlsSessionManager> {
    GlobalSystemMediaTransportControlsSessionManager::RequestAsync()
        .ok()?
        .get()
        .ok()
}

fn score_session(
    session: &GlobalSystemMediaTransportControlsSession,
    preferred_app: Option<&str>,
) -> i32 {
    let app_id = session
        .SourceAppUserModelId()
        .map(|s| s.to_string_lossy())
        .unwrap_or_default();
    if is_spinora_session(&app_id) {
        return -10_000;
    }

    let (mut app_key, _, base_prio) = classify_app(&app_id);
    if base_prio < 0 {
        return -10_000;
    }

    // Only inspect MediaProperties during scoring for browser sessions (to reject non-music video tabs).
    // Native music players (Spotify, NetEase, QQMusic, Apple Music, etc.) skip redundant IPC here
    // and fetch MediaProperties exactly once after winning selection — cutting cross-process COM calls in half!
    if app_key == "browser" {
        if let Ok(props) = session.TryGetMediaPropertiesAsync().and_then(|op| op.get()) {
            let t = props.Title().map(|s| s.to_string_lossy()).unwrap_or_default();
            let a = props.Artist().map(|s| s.to_string_lossy()).unwrap_or_default();
            if t.trim().is_empty() || is_non_music_metadata(&t, &a) {
                return -10_000;
            }
            if let Some(web_music) = find_verified_web_music_window() {
                app_key = web_music.app_key;
            } else {
                // Browser is playing a non-music video webpage -> reject!
                return -10_000;
            }
        } else {
            return -10_000;
        }
    }

    let mut score = base_prio;

    if let Some(pref) = preferred_app {
        let pref_lower = pref.trim().to_lowercase();
        if !pref_lower.is_empty() && pref_lower != "auto" {
            if app_key == pref_lower || app_id.to_lowercase().contains(&pref_lower) {
                score += 5000;
            } else {
                // User explicitly locked Spinora onto a specific music player -> ignore other apps!
                return -10_000;
            }
        }
    }

    if let Ok(info) = session.GetPlaybackInfo() {
        if let Ok(status) = info.PlaybackStatus() {
            if status == GlobalSystemMediaTransportControlsSessionPlaybackStatus::Playing {
                score += 1000;
            } else if status == GlobalSystemMediaTransportControlsSessionPlaybackStatus::Paused {
                score += 200;
            }
        }
    }

    score
}

fn select_session(
    mgr: &GlobalSystemMediaTransportControlsSessionManager,
    preferred_app: Option<&str>,
) -> Option<GlobalSystemMediaTransportControlsSession> {
    let sessions = mgr.GetSessions().ok()?;
    let count = sessions.Size().ok()?;
    let mut best: Option<(i32, GlobalSystemMediaTransportControlsSession)> = None;

    for i in 0..count {
        if let Ok(item) = sessions.GetAt(i) {
            let s = score_session(&item, preferred_app);
            if s < 0 {
                continue;
            }
            if best.as_ref().map_or(true, |(best_s, _)| s > *best_s) {
                best = Some((s, item));
            }
        }
    }

    best.map(|(_, s)| s)
}

/// Online HD cover fallback (NetEase Cloudsearch + iTunes Search API) when a desktop player
/// or browser session does not supply an SMTC thumbnail stream (1:1 with v3 spotifyService.js).
fn fetch_online_cover_data_url(title: &str, artist: &str, cache_key: &str) -> String {
    let clean_t = title.trim();
    if clean_t.is_empty() {
        return String::new();
    }
    let q = if artist.trim().is_empty() || artist.contains("未知") {
        clean_t.to_string()
    } else {
        format!("{} {}", clean_t, artist.trim())
    };
    let enc_q: String = url::form_urlencoded::byte_serialize(q.as_bytes()).collect();

    let client = match reqwest::blocking::Client::builder()
        .timeout(Duration::from_millis(1200))
        .user_agent("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Spinora/4.0")
        .build()
    {
        Ok(c) => c,
        Err(_) => return String::new(),
    };

    let mut image_url = String::new();

    // 1. NetEase Cloud Music cover search (fast inside China & global)
    let ne_url = format!("https://music.163.com/api/cloudsearch/pc?s={enc_q}&type=1&limit=3");
    if let Ok(resp) = client.get(&ne_url).header("Referer", "https://music.163.com/").send() {
        if let Ok(val) = resp.json::<Value>() {
            if let Some(pic) = val
                .pointer("/result/songs/0/al/picUrl")
                .and_then(|v| v.as_str())
                .filter(|s| !s.is_empty())
            {
                image_url = format!("{pic}?param=600y600");
            }
        }
    }

    // 2. iTunes Search API fallback
    if image_url.is_empty() {
        let itunes_url = format!("https://itunes.apple.com/search?term={enc_q}&entity=song&limit=3");
        if let Ok(resp) = client.get(&itunes_url).send() {
            if let Ok(val) = resp.json::<Value>() {
                if let Some(art) = val
                    .pointer("/results/0/artworkUrl100")
                    .and_then(|v| v.as_str())
                    .filter(|s| !s.is_empty())
                {
                    image_url = art.replace("100x100bb", "600x600bb");
                }
            }
        }
    }

    if image_url.is_empty() {
        return String::new();
    }

    if let Ok(img_resp) = client.get(&image_url).send() {
        if let Ok(bytes) = img_resp.bytes() {
            if !bytes.is_empty() && bytes.len() <= 5 * 1024 * 1024 {
                let mime = if bytes.starts_with(&[0x89, b'P', b'N', b'G']) {
                    "image/png"
                } else {
                    "image/jpeg"
                };
                let data_url = format!("data:{};base64,{}", mime, BASE64.encode(&bytes));
                if let Ok(mut guard) = thumb_cache().lock() {
                    *guard = Some((cache_key.to_string(), data_url.clone()));
                }
                if let Ok(mut sent) = last_sent_thumb_key().lock() {
                    *sent = cache_key.to_string();
                }
                return data_url;
            }
        }
    }

    String::new()
}

fn get_cached_thumb_or_mark(cache_key: &str) -> Option<String> {
    if let Ok(guard) = thumb_cache().lock() {
        if let Some((k, v)) = guard.as_ref() {
            if k == cache_key && !v.is_empty() {
                // Always return the cached data URL so C# can extract colors whenever the track changes or island opens
                return Some(v.clone());
            }
        }
    }
    None
}

fn quick_bytes_sig(bytes: &[u8]) -> u64 {
    let mut h: u64 = (bytes.len() as u64).wrapping_mul(0x9E37_79B9_7F4A_7C15);
    let step = (bytes.len() / 64).max(1);
    let mut i = 0usize;
    while i < bytes.len() {
        h = h.rotate_left(7) ^ (bytes[i] as u64);
        h = h.wrapping_mul(0x1000_0000_01B3);
        i += step;
    }
    h
}

fn read_thumbnail_data_url(
    session_props: &windows::Media::Control::GlobalSystemMediaTransportControlsSessionMediaProperties,
    cache_key: &str,
    title: &str,
    artist: &str,
) -> String {
    if let Some(cached) = get_cached_thumb_or_mark(cache_key) {
        return cached;
    }

    let try_smtc_stream = || -> Option<(String, u64)> {
        let thumb_ref = session_props.Thumbnail().ok()?;
        let stream = thumb_ref.OpenReadAsync().and_then(|op| op.get()).ok()?;
        let size = match stream.Size() {
            Ok(sz) if sz > 0 && sz <= 5 * 1024 * 1024 => sz as u32,
            _ => return None,
        };
        let buf = Buffer::Create(size).ok()?;
        stream
            .ReadAsync(&buf, size, InputStreamOptions::ReadAhead)
            .and_then(|op| op.get())
            .ok()?;
        let reader = DataReader::FromBuffer(&buf).ok()?;
        let len = reader.UnconsumedBufferLength().unwrap_or(0) as usize;
        if len == 0 {
            return None;
        }
        let mut bytes = vec![0u8; len];
        reader.ReadBytes(&mut bytes).ok()?;
        let sig = quick_bytes_sig(&bytes);
        let mime = if bytes.starts_with(&[0x89, b'P', b'N', b'G']) {
            "image/png"
        } else if bytes.starts_with(b"RIFF") {
            "image/webp"
        } else {
            "image/jpeg"
        };
        Some((format!("data:{};base64,{}", mime, BASE64.encode(&bytes)), sig))
    };

    if let Some((data_url, sig)) = try_smtc_stream() {
        // Guard against Spotify's brief ~200-400ms track-switch lag where new Title/Artist arrives
        // with the PREVIOUS track's Thumbnail bytes: do NOT permanently cache stale bytes under the new key!
        let prev_sig_lock = PREV_TRACK_THUMB_SIG.get_or_init(|| Mutex::new(None));
        let is_stale_prev_thumb = prev_sig_lock
            .lock()
            .ok()
            .and_then(|g| g.clone())
            .is_some_and(|(prev_key, prev_sig)| prev_key != cache_key && prev_sig == sig);

        if !is_stale_prev_thumb {
            if let Ok(mut guard) = thumb_cache().lock() {
                *guard = Some((cache_key.to_string(), data_url.clone()));
            }
            if let Ok(mut sent) = last_sent_thumb_key().lock() {
                *sent = cache_key.to_string();
            }
            if let Ok(mut ps) = prev_sig_lock.lock() {
                *ps = Some((cache_key.to_string(), sig));
            }
        }
        return data_url;
    }

    // Fallback to online HD cover lookup when player doesn't push SMTC thumbnail
    fetch_online_cover_data_url(title, artist, cache_key)
}

fn now_windows_filetime_100ns() -> i64 {
    const UNIX_TO_WIN_EPOCHS_SECS: u64 = 11_644_473_600;
    let dur = std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .unwrap_or_default();
    ((dur.as_secs() + UNIX_TO_WIN_EPOCHS_SECS) as i64) * 10_000_000
        + (dur.subsec_nanos() as i64 / 100)
}

fn compute_timeline_for_app(
    app_key: &str,
    tl: &windows::Media::Control::GlobalSystemMediaTransportControlsSessionTimelineProperties,
    is_playing: bool,
) -> (i64, i64, i64, i64) {
    let start_ms = tl.StartTime().map(|d| d.Duration / 10_000).unwrap_or(0);
    let raw_pos_ms = tl.Position().map(|d| d.Duration / 10_000).unwrap_or(0);
    let end_ms = tl.EndTime().map(|d| d.Duration / 10_000).unwrap_or(0);
    let duration_ms = (end_ms - start_ms).max(0);
    let base_pos_ms = (raw_pos_ms - start_ms).max(0);

    let last_updated_ticks = tl.LastUpdatedTime().map(|dt| dt.UniversalTime).unwrap_or(0);
    let elapsed_since_update_ms = if last_updated_ticks > 0 {
        (now_windows_filetime_100ns() - last_updated_ticks) / 10_000
    } else {
        0
    };

    let live_pos_ms = match app_key {
        "spotify" | "applemusic" | "tidal" => {
            if is_playing
                && last_updated_ticks > 0
                && elapsed_since_update_ms > 0
                && elapsed_since_update_ms <= duration_ms.max(900_000)
            {
                base_pos_ms + elapsed_since_update_ms
            } else {
                base_pos_ms
            }
        }
        "netease" | "qqmusic" | "kugou" | "kuwo" => {
            if is_playing
                && last_updated_ticks > 0
                && elapsed_since_update_ms > 0
                && elapsed_since_update_ms <= 120_000
            {
                base_pos_ms + elapsed_since_update_ms
            } else {
                base_pos_ms
            }
        }
        _ => {
            if is_playing
                && last_updated_ticks > 0
                && elapsed_since_update_ms > 0
                && elapsed_since_update_ms <= duration_ms.max(600_000)
            {
                base_pos_ms + elapsed_since_update_ms
            } else {
                base_pos_ms
            }
        }
    };

    let clamped_pos = if duration_ms > 0 {
        live_pos_ms.clamp(0, duration_ms)
    } else {
        live_pos_ms.max(0)
    };
    (clamped_pos, duration_ms, elapsed_since_update_ms.max(0), last_updated_ticks)
}

// ============================================================================
// Win32 Window Title Fallback (for NetEase / QQMusic / Kugou / Spotify / Browser
// when the player has not registered a Win10/11 SMTC session)
// ============================================================================
#[link(name = "user32")]
unsafe extern "system" {
    fn EnumWindows(lpEnumFunc: unsafe extern "system" fn(isize, isize) -> i32, lParam: isize) -> i32;
    fn GetWindowTextW(hWnd: isize, lpString: *mut u16, nMaxCount: i32) -> i32;
    fn GetClassNameW(hWnd: isize, lpClassName: *mut u16, nMaxCount: i32) -> i32;
    fn GetWindowThreadProcessId(hWnd: isize, lpdwProcessId: *mut u32) -> u32;
    fn IsWindowVisible(hWnd: isize) -> i32;
    fn keybd_event(bVk: u8, bScan: u8, dwFlags: u32, dwExtraInfo: usize);
}

#[link(name = "kernel32")]
unsafe extern "system" {
    fn OpenProcess(dwDesiredAccess: u32, bInheritHandle: i32, dwProcessId: u32) -> isize;
    fn QueryFullProcessImageNameW(hProcess: isize, dwFlags: u32, lpExeName: *mut u16, lpdwSize: *mut u32) -> i32;
    fn CloseHandle(hObject: isize) -> i32;
}

const PROCESS_QUERY_LIMITED_INFORMATION: u32 = 0x1000;
const VK_MEDIA_NEXT_TRACK: u8 = 0xB0;
const VK_MEDIA_PREV_TRACK: u8 = 0xB1;
const VK_MEDIA_PLAY_PAUSE: u8 = 0xB3;
const KEYEVENTF_KEYUP: u32 = 0x0002;

fn send_media_key_fallback(action: &str) {
    let vk = match action {
        "toggle" | "play" | "pause" => VK_MEDIA_PLAY_PAUSE,
        "next" => VK_MEDIA_NEXT_TRACK,
        "prev" => VK_MEDIA_PREV_TRACK,
        _ => return,
    };
    unsafe {
        keybd_event(vk, 0, 0, 0);
        keybd_event(vk, 0, KEYEVENTF_KEYUP, 0);
    }
}

#[derive(Clone, Debug)]
struct WinPlayerCandidate {
    prio: i32,
    exe_name: String,
    app_key: &'static str,
    app_name: String,
    title: String,
    artist: String,
}

unsafe extern "system" fn enum_windows_proc(hwnd: isize, lparam: isize) -> i32 {
    unsafe {
        if IsWindowVisible(hwnd) == 0 {
            return 1;
        }
        let mut title_buf = [0u16; 512];
        let t_len = GetWindowTextW(hwnd, title_buf.as_mut_ptr(), 512);
        if t_len <= 1 {
            return 1;
        }
        let raw_title = String::from_utf16_lossy(&title_buf[..t_len as usize]).trim().to_string();
        if raw_title.is_empty() {
            return 1;
        }

        let mut class_buf = [0u16; 256];
        let c_len = GetClassNameW(hwnd, class_buf.as_mut_ptr(), 256);
        let class_name = if c_len > 0 {
            String::from_utf16_lossy(&class_buf[..c_len as usize])
        } else {
            String::new()
        };

        let mut pid = 0u32;
        GetWindowThreadProcessId(hwnd, &mut pid);
        if pid == 0 {
            return 1;
        }

        let mut exe_name = String::new();
        let h_proc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, 0, pid);
        if h_proc != 0 {
            let mut path_buf = [0u16; 512];
            let mut sz = 512u32;
            if QueryFullProcessImageNameW(h_proc, 0, path_buf.as_mut_ptr(), &mut sz) != 0 && sz > 0 {
                let full = String::from_utf16_lossy(&path_buf[..sz as usize]);
                exe_name = full.rsplit(['\\', '/']).next().unwrap_or(&full).to_lowercase();
            }
            let _ = CloseHandle(h_proc);
        }

        if let Some(cand) = parse_player_window(&exe_name, &class_name, &raw_title) {
            let vec_ptr = lparam as *mut Vec<WinPlayerCandidate>;
            (*vec_ptr).push(cand);
        }
        1
    }
}

fn parse_player_window(exe_name: &str, class_name: &str, raw_title: &str) -> Option<WinPlayerCandidate> {
    let exe_l = exe_name.to_lowercase();
    let cls_l = class_name.to_lowercase();

    if exe_l.contains("spinora") {
        return None;
    }

    // 1. Native desktop music apps
    let is_spotify = exe_l == "spotify.exe";
    let is_netease = exe_l == "cloudmusic.exe" || cls_l.contains("orpheusbrowserhost");
    let is_qqmusic = exe_l == "qqmusic.exe" || cls_l.contains("qqmusic_daemon_wnd");
    let is_kugou = exe_l == "kugou.exe" || cls_l.contains("kugou_ui");
    let is_kuwo = exe_l == "kwmusic.exe";
    let is_apple = exe_l.contains("applemusic") || exe_l == "itunes.exe";
    let is_foobar = exe_l.contains("foobar2000");
    let is_lx = exe_l.contains("lx-music") || exe_l.contains("lxmusic");
    let is_yesplay = exe_l.contains("yesplaymusic");
    let is_qishui = exe_l.contains("soda") || exe_l.contains("qishui");

    if is_spotify || is_netease || is_qqmusic || is_kugou || is_kuwo || is_apple || is_foobar || is_lx || is_yesplay || is_qishui {
        // Ignore idle player window titles that don't contain a track separator
        let idle_names = [
            "spotify", "spotify premium", "spotify free", "网易云音乐", "qq音乐", "qqmusic",
            "酷狗音乐", "酷我音乐", "apple music", "itunes", "汽水音乐", "洛雪音乐", "桌面歌词",
        ];
        let raw_lower = raw_title.trim().to_lowercase();
        if idle_names.iter().any(|&id| raw_lower == id) {
            return None;
        }
        if !raw_title.contains(" - ") && !raw_title.contains(" — ") && !raw_title.contains(" · ") {
            return None;
        }

        let cleaned = raw_title
            .trim_end_matches(" - 网易云音乐")
            .trim_end_matches(" - QQ音乐")
            .trim_end_matches(" - 酷狗音乐")
            .trim_end_matches(" - 酷我音乐")
            .trim_end_matches(" - Spotify")
            .trim_start_matches("酷狗音乐 - ")
            .trim();

        let (song, artist) = split_title_artist(cleaned, is_kugou);
        if song.is_empty() {
            return None;
        }
        let (app_key, app_name, prio) = classify_app(if !exe_l.is_empty() { &exe_l } else { &cls_l });
        return Some(WinPlayerCandidate {
            prio,
            exe_name: exe_l,
            app_key,
            app_name,
            title: song,
            artist,
        });
    }

    // 2. Browser web players (Chrome / Edge / Firefox / Brave playing Spotify Web, NetEase Web, QQ Music Web, YouTube Music, Apple Music Web)
    let is_browser = exe_l == "chrome.exe" || exe_l == "msedge.exe" || exe_l == "firefox.exe" || exe_l == "brave.exe";
    if is_browser {
        let browser_strip = [
            " - Google Chrome",
            " - Microsoft​ Edge",
            " - Microsoft Edge",
            " — Mozilla Firefox",
            " - Brave",
        ];
        let mut page_title = raw_title.to_string();
        for suffix in browser_strip {
            if let Some(stripped) = page_title.strip_suffix(suffix) {
                page_title = stripped.trim().to_string();
            }
        }

        let web_player_markers = [
            (" - 网易云音乐", "netease", "网易云音乐 (网页)", 75),
            (" - QQ音乐", "qqmusic", "QQ 音乐 (网页)", 75),
            (" - 酷狗音乐", "kugou", "酷狗音乐 (网页)", 74),
            (" - 酷我音乐", "kuwo", "酷我音乐 (网页)", 74),
            (" - 汽水音乐", "qishui", "汽水音乐 (网页)", 74),
            (" - Spotify", "spotify", "Spotify (网页)", 78),
            (" • Spotify", "spotify", "Spotify (网页)", 78),
            (" - YouTube Music", "youtubemusic", "YouTube Music", 76),
            (" - Apple Music", "applemusic", "Apple Music (网页)", 76),
            (" - SoundCloud", "soundcloud", "SoundCloud", 72),
            (" - TIDAL", "tidal", "TIDAL (网页)", 74),
        ];
        for (marker, app_key, app_name, prio) in web_player_markers {
            if let Some(core) = page_title.strip_suffix(marker) {
                let (song, artist) = split_title_artist(core.trim(), false);
                if !song.is_empty() {
                    return Some(WinPlayerCandidate {
                        prio,
                        exe_name: exe_l,
                        app_key,
                        app_name: app_name.to_string(),
                        title: song,
                        artist,
                    });
                }
            }
        }
    }

    None
}

fn split_title_artist(text: &str, artist_first: bool) -> (String, String) {
    let sep = if text.contains(" - ") {
        " - "
    } else if text.contains(" • ") {
        " • "
    } else if text.contains(" — ") {
        " — "
    } else {
        return (text.trim().to_string(), String::new());
    };

    let mut parts = text.splitn(2, sep);
    let p1 = parts.next().unwrap_or("").trim().to_string();
    let p2 = parts.next().unwrap_or("").trim().to_string();
    if p2.is_empty() {
        (p1, String::new())
    } else if artist_first {
        (p2, p1)
    } else {
        (p1, p2)
    }
}

fn detect_window_fallback_track(preferred_app: Option<&str>) -> Option<WinPlayerCandidate> {
    let mut list: Vec<WinPlayerCandidate> = Vec::new();
    unsafe {
        EnumWindows(enum_windows_proc, (&mut list as *mut Vec<WinPlayerCandidate>) as isize);
    }
    if list.is_empty() {
        return None;
    }
    if let Some(pref) = preferred_app {
        let pref_l = pref.trim().to_lowercase();
        if !pref_l.is_empty() && pref_l != "auto" {
            list.retain(|item| item.app_key == pref_l || item.exe_name.contains(&pref_l));
        }
    }
    list.sort_by(|a, b| b.prio.cmp(&a.prio));
    list.into_iter().next()
}

fn query_or_control_inner(
    mgr_opt: Option<&GlobalSystemMediaTransportControlsSessionManager>,
    cmd: Option<&str>,
    preferred_app: Option<&str>,
) -> Value {
    // 1. Primary path: Windows SMTC (runs serialized on the persistent MTA worker thread)
    if let Some(mgr) = mgr_opt {
        if let Some(session) = select_session(mgr, preferred_app) {
            if let Some(action) = cmd {
                if !should_throttle_control(action) {
                    let cur_playing = session
                        .GetPlaybackInfo()
                        .and_then(|info| info.PlaybackStatus())
                        .map(|st| st == GlobalSystemMediaTransportControlsSessionPlaybackStatus::Playing)
                        .unwrap_or(false);
                    // Send a single clean SMTC command; NEVER fire global keybd_event(VK_MEDIA_*)
                    // when a live SMTC session exists (Spotify often returns false even after acting,
                    // and a fallback media key causes double-toggle audio stutter & app interference!).
                    match action {
                        "toggle" => {
                            let _ = session.TryTogglePlayPauseAsync().and_then(|op| op.get());
                        }
                        "play" => {
                            let ok = session.TryPlayAsync().and_then(|op| op.get()).unwrap_or(false);
                            if !ok && !cur_playing {
                                let _ = session.TryTogglePlayPauseAsync().and_then(|op| op.get());
                            }
                        }
                        "pause" => {
                            let ok = session.TryPauseAsync().and_then(|op| op.get()).unwrap_or(false);
                            if !ok && cur_playing {
                                let _ = session.TryTogglePlayPauseAsync().and_then(|op| op.get());
                            }
                        }
                        "next" => {
                            let _ = session.TrySkipNextAsync().and_then(|op| op.get());
                        }
                        "prev" => {
                            let _ = session.TrySkipPreviousAsync().and_then(|op| op.get());
                        }
                        other if other.starts_with("seek:") => {
                            if let Ok(ms) = other.trim_start_matches("seek:").parse::<i64>() {
                                let ticks = ms.max(0) * 10_000;
                                let _ = session.TryChangePlaybackPositionAsync(ticks).and_then(|op| op.get());
                            }
                        }
                        _ => {}
                    }
                }
            }

            let app_id = session
                .SourceAppUserModelId()
                .map(|s| s.to_string_lossy())
                .unwrap_or_default();
            let (mut app_key, mut app_name, _) = classify_app(&app_id);
            if app_key == "browser" {
                if let Some(web_cand) = find_verified_web_music_window() {
                    app_key = web_cand.app_key;
                    app_name = web_cand.app_name;
                }
            }

            let (status_str, is_playing) = match session.GetPlaybackInfo() {
                Ok(info) => match info.PlaybackStatus() {
                    Ok(GlobalSystemMediaTransportControlsSessionPlaybackStatus::Playing) => {
                        ("Playing".to_string(), true)
                    }
                    Ok(GlobalSystemMediaTransportControlsSessionPlaybackStatus::Paused) => {
                        ("Paused".to_string(), false)
                    }
                    Ok(GlobalSystemMediaTransportControlsSessionPlaybackStatus::Stopped) => {
                        ("Stopped".to_string(), false)
                    }
                    _ => ("Unknown".to_string(), false),
                },
                Err(_) => ("Unknown".to_string(), false),
            };

            let (title, artist, album, thumbnail_url) = match session
                .TryGetMediaPropertiesAsync()
                .and_then(|op| op.get())
            {
                Ok(props) => {
                    let t = props.Title().map(|s| s.to_string_lossy()).unwrap_or_default();
                    let a = props.Artist().map(|s| s.to_string_lossy()).unwrap_or_default();
                    let al = props
                        .AlbumTitle()
                        .map(|s| s.to_string_lossy())
                        .unwrap_or_default();
                    let cache_key = format!("{app_id}|{t}|{a}|{al}");
                    let thumb = if !t.is_empty() {
                        read_thumbnail_data_url(&props, &cache_key, &t, &a)
                    } else {
                        String::new()
                    };
                    (t, a, al, thumb)
                }
                Err(_) => (String::new(), String::new(), String::new(), String::new()),
            };

            if !title.trim().is_empty() && !is_non_music_metadata(&title, &artist) {
                let (position_ms, duration_ms, timeline_age_ms, timeline_updated_ticks) =
                    match session.GetTimelineProperties() {
                        Ok(tl) => compute_timeline_for_app(app_key, &tl, is_playing),
                        Err(_) => (0, 0, 0, 0),
                    };

                return json!({
                    "found": true,
                    "app": app_id,
                    "appKey": app_key,
                    "appName": app_name,
                    "status": status_str,
                    "isPlaying": is_playing,
                    "title": title,
                    "artist": artist,
                    "album": album,
                    "thumbnailUrl": thumbnail_url,
                    "positionMs": position_ms,
                    "durationMs": if duration_ms > 0 { duration_ms } else { 220_000 },
                    "timelineAgeMs": timeline_age_ms,
                    "timelineUpdatedTicks": timeline_updated_ticks,
                });
            }
        }
    }

    // 2. Fallback path: Win32 Window Title Detection for players without SMTC sessions
    if let Some(cand) = detect_window_fallback_track(preferred_app) {
        let track_key = format!("win32|{}|{}|{}", cand.app_key, cand.title, cand.artist);
        let mut is_playing = true;
        let mut pos_ms = 0i64;

        if let Ok(mut clk) = fallback_clock().lock() {
            if clk.0 != track_key {
                *clk = (track_key.clone(), Instant::now(), 0, true);
            } else {
                if let Some(action) = cmd {
                    match action {
                        "toggle" => {
                            let cur = if clk.3 {
                                clk.2 + clk.1.elapsed().as_millis() as i64
                            } else {
                                clk.2
                            };
                            clk.2 = cur;
                            clk.1 = Instant::now();
                            clk.3 = !clk.3;
                            send_media_key_fallback("toggle");
                        }
                        "play" => {
                            clk.1 = Instant::now();
                            clk.3 = true;
                            send_media_key_fallback("play");
                        }
                        "pause" => {
                            clk.2 += clk.1.elapsed().as_millis() as i64;
                            clk.1 = Instant::now();
                            clk.3 = false;
                            send_media_key_fallback("pause");
                        }
                        "next" | "prev" => {
                            send_media_key_fallback(action);
                        }
                        other if other.starts_with("seek:") => {
                            if let Ok(ms) = other.trim_start_matches("seek:").parse::<i64>() {
                                clk.2 = ms.max(0);
                                clk.1 = Instant::now();
                            }
                        }
                        _ => {}
                    }
                }
                is_playing = clk.3;
                pos_ms = if clk.3 {
                    (clk.2 + clk.1.elapsed().as_millis() as i64) % 240_000
                } else {
                    clk.2
                };
            }
        }

        let thumb = if let Some(cached) = get_cached_thumb_or_mark(&track_key) {
            cached
        } else {
            fetch_online_cover_data_url(&cand.title, &cand.artist, &track_key)
        };

        return json!({
            "found": true,
            "app": cand.exe_name,
            "appKey": cand.app_key,
            "appName": cand.app_name,
            "status": if is_playing { "Playing" } else { "Paused" },
            "isPlaying": is_playing,
            "title": cand.title,
            "artist": cand.artist,
            "album": "",
            "thumbnailUrl": thumb,
            "positionMs": pos_ms,
            "durationMs": 225_000,
            "timelineAgeMs": 0,
        });
    }

    json!({ "found": false })
}

/// Runs SMTC + Win32 player detection serialized on a persistent MTA worker thread so calling
/// from WinUI 3's STA main thread never spawns per-poll OS threads, never hits E_ILLEGAL_METHOD_CALL,
/// and never collides concurrent poll + control IPC calls against Spotify.
pub fn query_or_control(cmd: Option<&str>, preferred_app: Option<&str>) -> Value {
    let (reply_tx, reply_rx) = mpsc::sync_channel(1);
    let req = SmtcWorkerReq::QueryOrControl {
        cmd: cmd.map(|s| s.to_string()),
        preferred_app: preferred_app.map(|s| s.to_string()),
        reply: reply_tx,
    };
    if smtc_worker_tx().send(req).is_err() {
        return json!({ "found": false });
    }
    reply_rx
        .recv_timeout(Duration::from_millis(2500))
        .unwrap_or_else(|_| json!({ "found": false }))
}

pub fn list_sessions() -> Value {
    let (reply_tx, reply_rx) = mpsc::sync_channel(1);
    if smtc_worker_tx()
        .send(SmtcWorkerReq::ListSessions { reply: reply_tx })
        .is_err()
    {
        return json!([]);
    }
    reply_rx
        .recv_timeout(Duration::from_millis(2500))
        .unwrap_or_else(|_| json!([]))
}

fn list_sessions_inner(mgr_opt: Option<&GlobalSystemMediaTransportControlsSessionManager>) -> Value {
    let mut list = Vec::new();
    let mut seen_keys = Vec::new();

    if let Some(mgr) = mgr_opt {
        if let Ok(sessions) = mgr.GetSessions() {
            let count = sessions.Size().unwrap_or(0);
            for i in 0..count {
                if let Ok(item) = sessions.GetAt(i) {
                    let app_id = item
                        .SourceAppUserModelId()
                        .map(|s| s.to_string_lossy())
                        .unwrap_or_default();
                    if is_spinora_session(&app_id) {
                        continue;
                    }
                    let (mut app_key, mut app_name, prio) = classify_app(&app_id);
                    if prio < 0 {
                        continue;
                    }
                    if app_key == "browser" {
                        if let Some(web_cand) = find_verified_web_music_window() {
                            app_key = web_cand.app_key;
                            app_name = web_cand.app_name;
                        } else {
                            continue;
                        }
                    }
                    let is_playing = item
                        .GetPlaybackInfo()
                        .and_then(|info| info.PlaybackStatus())
                        .map(|st| st == GlobalSystemMediaTransportControlsSessionPlaybackStatus::Playing)
                        .unwrap_or(false);
                    let (title, artist) = item
                        .TryGetMediaPropertiesAsync()
                        .and_then(|op| op.get())
                        .map(|p| {
                            (
                                p.Title().map(|s| s.to_string_lossy()).unwrap_or_default(),
                                p.Artist().map(|s| s.to_string_lossy()).unwrap_or_default(),
                            )
                        })
                        .unwrap_or_default();
                    if is_non_music_metadata(&title, &artist) {
                        continue;
                    }

                    seen_keys.push(app_key.to_string());
                    list.push(json!({
                        "appId": app_id,
                        "appKey": app_key,
                        "appName": app_name,
                        "isPlaying": is_playing,
                        "title": title,
                        "artist": artist,
                    }));
                }
            }
        }
    }

    // Also include any Win32 window-detected player not already in SMTC
    let mut win_cands: Vec<WinPlayerCandidate> = Vec::new();
    unsafe {
        EnumWindows(enum_windows_proc, (&mut win_cands as *mut Vec<WinPlayerCandidate>) as isize);
    }
    for cand in win_cands {
        if !seen_keys.iter().any(|k| k == cand.app_key) {
            seen_keys.push(cand.app_key.to_string());
            list.push(json!({
                "appId": cand.exe_name,
                "appKey": cand.app_key,
                "appName": cand.app_name,
                "isPlaying": true,
                "title": cand.title,
                "artist": cand.artist,
            }));
        }
    }

    Value::Array(list)
}
