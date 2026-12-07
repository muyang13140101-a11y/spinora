use serde::{Deserialize, Serialize};
use std::collections::{HashMap, HashSet};
use std::path::PathBuf;
use std::sync::{Mutex, OnceLock};
use std::time::{Duration, SystemTime, UNIX_EPOCH};

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct MotionCoverResult {
    pub found: bool,
    pub source: String,          // "apple_music" | "tidal" | "none"
    pub stream_url: String,      // Direct H.264 .mp4 (unwrapped from Apple fMP4 or TIDAL) or HLS .m3u8
    pub poster_url: String,      // 100x100..640x640 static cover for visual reference
    pub aspect: String,          // "1:1" | "3:4"
    pub width: u32,
    pub height: u32,
    pub is_hls: bool,
    #[serde(default)]
    pub match_confidence: f32,   // 0.0..1.0 (>= 0.80 means verified title + primary artist match)
    #[serde(default)]
    pub diag_note: String,
}

impl MotionCoverResult {
    fn not_found(note: &str) -> Self {
        Self {
            found: false,
            source: "none".to_string(),
            stream_url: String::new(),
            poster_url: String::new(),
            aspect: "1:1".to_string(),
            width: 0,
            height: 0,
            is_hls: false,
            match_confidence: 0.0,
            diag_note: note.to_string(),
        }
    }
}

#[derive(Debug, Clone, Serialize, Deserialize)]
struct CachedMotionEntry {
    saved_unix_secs: u64,
    result: MotionCoverResult,
}

#[derive(Debug, Clone)]
struct CachedToken {
    token: String,
    expires_unix_secs: u64,
}

static MOTION_CACHE: OnceLock<Mutex<HashMap<String, CachedMotionEntry>>> = OnceLock::new();
static CACHE_LOADED: OnceLock<bool> = OnceLock::new();
static APPLE_WEB_JWT: OnceLock<Mutex<Option<CachedToken>>> = OnceLock::new();
static TIDAL_OAUTH_TOKEN: OnceLock<Mutex<Option<CachedToken>>> = OnceLock::new();

fn now_unix_secs() -> u64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_secs())
        .unwrap_or(0)
}

fn cache_dir_path() -> Option<PathBuf> {
    let base = dirs_next::config_dir()?;
    Some(base.join("SpinoraNative").join("cache"))
}

fn cache_file_path() -> Option<PathBuf> {
    Some(cache_dir_path()?.join("motion_cover_cache_v3.json"))
}

fn motion_cache() -> &'static Mutex<HashMap<String, CachedMotionEntry>> {
    let m = MOTION_CACHE.get_or_init(|| Mutex::new(HashMap::new()));
    CACHE_LOADED.get_or_init(|| {
        if let Some(dir) = cache_dir_path() {
            // Clean up legacy poisoned v2 cache automatically on first init
            let _ = std::fs::remove_file(dir.join("motion_cover_cache_v2.json"));
        }
        if let Some(path) = cache_file_path() {
            if let Ok(text) = std::fs::read_to_string(path) {
                if let Ok(map) = serde_json::from_str::<HashMap<String, CachedMotionEntry>>(&text) {
                    if let Ok(mut guard) = m.lock() {
                        *guard = map;
                    }
                }
            }
        }
        true
    });
    m
}

fn persist_cache(map: &HashMap<String, CachedMotionEntry>) {
    let Some(path) = cache_file_path() else { return };
    if let Some(parent) = path.parent() {
        let _ = std::fs::create_dir_all(parent);
    }
    if let Ok(json) = serde_json::to_string(map) {
        let _ = std::fs::write(path, json);
    }
}

fn normalize_key(s: &str) -> String {
    let simp = crate::l1::t2s::to_simplified_chinese(s).to_lowercase();
    simp.chars()
        .filter(|c| c.is_alphanumeric() || ('\u{4E00}'..='\u{9FFF}').contains(c))
        .collect()
}

fn has_cjk(s: &str) -> bool {
    s.chars().any(|c| {
        ('\u{4E00}'..='\u{9FFF}').contains(&c)
            || ('\u{3040}'..='\u{30FF}').contains(&c)
            || ('\u{AC00}'..='\u{D7AF}').contains(&c)
    })
}

/// Strip parenthetical / dash edition suffixes such as "(Remastered 2016)", "[Deluxe Edition]", "- Single Version".
fn strip_edition_suffixes(raw: &str) -> String {
    let mut s = raw.trim().to_string();
    for (open, close) in [('(', ')'), ('[', ']'), ('（', '）'), ('【', '】')] {
        while let Some(i) = s.find(open) {
            if let Some(j_rel) = s[i..].find(close) {
                let end = i + j_rel + close.len_utf8();
                s.replace_range(i..end, " ");
            } else {
                break;
            }
        }
    }
    if let Some(idx) = s.find(" - ") {
        let tail = s[idx + 3..].to_lowercase();
        if tail.contains("remaster")
            || tail.contains("deluxe")
            || tail.contains("single")
            || tail.contains("version")
            || tail.contains("live")
            || tail.contains("mono")
            || tail.contains("stereo")
            || tail.contains("edit")
            || tail.contains("from ")
            || tail.contains("soundtrack")
            || tail.contains("bonus")
            || tail.contains("ep")
        {
            s.truncate(idx);
        }
    }
    s.split_whitespace().collect::<Vec<_>>().join(" ")
}

/// Split multi-artist credits ("Tom Petty, The Heartbreakers", "A & B", "A feat. B") into normalized artist tokens.
fn extract_artist_parts(artist: &str) -> Vec<String> {
    let lower = crate::l1::t2s::to_simplified_chinese(artist).to_lowercase();
    let replaced = lower
        .replace(" feat. ", "|")
        .replace(" feat ", "|")
        .replace(" ft. ", "|")
        .replace(" ft ", "|")
        .replace(" featuring ", "|")
        .replace(" with ", "|")
        .replace(" and ", "|")
        .replace(" & ", "|")
        .replace(" × ", "|")
        .replace(" x ", "|")
        .replace(',', "|")
        .replace('/', "|")
        .replace('、', "|")
        .replace(';', "|");

    let mut parts: Vec<String> = replaced
        .split('|')
        .map(normalize_key)
        .filter(|p| p.len() >= 2)
        .collect();
    let full = normalize_key(artist);
    if !full.is_empty() && !parts.contains(&full) {
        parts.insert(0, full);
    }
    parts
}

fn tokenize_words(s: &str) -> Vec<String> {
    let cleaned = strip_edition_suffixes(s);
    let simp = crate::l1::t2s::to_simplified_chinese(&cleaned).to_lowercase();
    simp.split(|c: char| !c.is_alphanumeric() && !('\u{4E00}'..='\u{9FFF}').contains(&c))
        .filter(|w| !w.is_empty())
        .map(|w| w.to_string())
        .collect()
}

fn title_similarity(target: &str, cand: &str) -> f32 {
    let t_clean = normalize_key(&strip_edition_suffixes(target));
    let c_clean = normalize_key(&strip_edition_suffixes(cand));
    if t_clean.is_empty() || c_clean.is_empty() {
        return 0.0;
    }
    if t_clean == c_clean {
        return 1.0;
    }
    if c_clean.contains(&t_clean) || t_clean.contains(&c_clean) {
        let ratio = (t_clean.len().min(c_clean.len()) as f32) / (t_clean.len().max(c_clean.len()) as f32);
        return (0.78 + 0.20 * ratio).min(0.96);
    }
    let tw: HashSet<String> = tokenize_words(target).into_iter().collect();
    let cw: HashSet<String> = tokenize_words(cand).into_iter().collect();
    if tw.is_empty() || cw.is_empty() {
        return 0.0;
    }
    let inter = tw.intersection(&cw).count() as f32;
    let union = tw.len().max(cw.len()) as f32;
    inter / union
}

fn artist_similarity(target: &str, cand: &str) -> f32 {
    if target.trim().is_empty() {
        return 0.85;
    }
    let t_parts = extract_artist_parts(target);
    let c_parts = extract_artist_parts(cand);
    if t_parts.is_empty() || c_parts.is_empty() {
        return 0.0;
    }
    for tp in &t_parts {
        for cp in &c_parts {
            if tp == cp {
                return 1.0;
            }
            if tp.len() >= 3 && cp.len() >= 3 && (tp.contains(cp) || cp.contains(tp)) {
                return 0.90;
            }
        }
    }
    0.0
}

fn is_compilation_name(album_name: &str) -> bool {
    let l = album_name.to_lowercase();
    l.contains("greatest hits")
        || l.contains("best of")
        || l.contains("anthology")
        || l.contains("collection")
        || l.contains("essential")
        || l.contains("now that")
        || l.contains("hits of the")
        || l.contains("精选")
        || l.contains("合辑")
        || l.contains("合集")
}

/// Detect generic Apple Music editorial DJ Mixes / playlist-compilations ("Today's Hits: June 2024 (DJ Mix)")
/// that must NEVER hijack an individual artist's album cover unless the user is actually playing that DJ Mix.
fn is_unrelated_dj_mix_or_playlist_album(cand_album: &str, cand_artist: &str, user_album: &str) -> bool {
    let al = cand_album.to_lowercase();
    let ar = cand_artist.to_lowercase();
    let ua = user_album.to_lowercase();
    if !ua.is_empty() && (ua.contains("dj mix") || ua.contains("today's hits")) {
        return false;
    }
    if al.contains("dj mix")
        || al.contains("today's hits")
        || al.contains("now that's what i call")
        || al.contains("karaoke")
        || al.contains("tribute to")
        || al.contains("made famous by")
        || al.contains("lullaby renditions")
        || ar == "various artists"
        || ar.starts_with("apple music")
    {
        return true;
    }
    false
}

fn resolve_relative_url(base_url: &str, rel: &str) -> String {
    let trimmed = rel.trim();
    if trimmed.starts_with("http://") || trimmed.starts_with("https://") {
        return trimmed.to_string();
    }
    if let Ok(base) = url::Url::parse(base_url) {
        if let Ok(joined) = base.join(trimmed) {
            return joined.to_string();
        }
    }
    trimmed.to_string()
}

/// Parse an Apple Music HLS master `.m3u8`, pick the best H.264 (`avc1`) variant (`720p..1080p`),
/// AND if the variant playlist uses HLS v7 single-file byte-range fMP4 (`#EXT-X-MAP:URI="...mp4"`),
/// unwrap it directly into the contiguous `.mp4` URL (`is_hls = false`)!
/// Direct `.mp4` avoids Windows `AdaptiveMediaSource` HLS v7 `#EXT-X-MAP` incompatibilities and loops seamlessly.
fn resolve_apple_hls_to_playable_stream(
    client: &reqwest::blocking::Client,
    master_url: &str,
) -> (String, u32, u32, bool) {
    let Ok(resp) = client.get(master_url).send() else {
        return (master_url.to_string(), 0, 0, true);
    };
    if !resp.status().is_success() {
        return (master_url.to_string(), 0, 0, true);
    }
    let Ok(body) = resp.text() else {
        return (master_url.to_string(), 0, 0, true);
    };
    if !body.contains("#EXT-X-STREAM-INF") {
        if let Some(mp4_url) = try_extract_contiguous_fmp4_uri(master_url, &body) {
            return (mp4_url, 0, 0, false);
        }
        return (master_url.to_string(), 0, 0, true);
    }

    let mut best_url: Option<String> = None;
    let mut best_score: i64 = i64::MIN;
    let mut best_w: u32 = 0;
    let mut best_h: u32 = 0;

    let lines: Vec<&str> = body.lines().collect();
    for i in 0..lines.len() {
        let line = lines[i].trim();
        if !line.starts_with("#EXT-X-STREAM-INF:") {
            continue;
        }
        let next_uri = lines.get(i + 1).map(|l| l.trim()).unwrap_or("");
        if next_uri.is_empty() || next_uri.starts_with('#') {
            continue;
        }

        let lower = line.to_lowercase();
        let is_avc = lower.contains("avc1");
        let is_hevc = lower.contains("hvc1") || lower.contains("hev1");

        let (mut w, mut h) = (0u32, 0u32);
        if let Some(res_idx) = line.find("RESOLUTION=") {
            let after = &line[res_idx + "RESOLUTION=".len()..];
            let token = after.split(',').next().unwrap_or("").trim();
            if let Some((ws, hs)) = token.split_once('x') {
                w = ws.trim().parse().unwrap_or(0);
                h = hs.trim().parse().unwrap_or(0);
            }
        }
        let max_dim = w.max(h) as i64;
        let mut score: i64 = 0;
        if is_avc {
            score += 100_000;
        } else if !is_hevc {
            score += 40_000;
        }
        if (700..=1150).contains(&max_dim) {
            score += 20_000 + max_dim;
        } else if max_dim > 1150 {
            score += 15_000 - (max_dim - 1150);
        } else {
            score += max_dim * 10;
        }

        if score > best_score {
            best_score = score;
            best_url = Some(resolve_relative_url(master_url, next_uri));
            best_w = w;
            best_h = h;
        }
    }

    let Some(variant_url) = best_url else {
        return (master_url.to_string(), 0, 0, true);
    };

    // Inspect child variant playlist to see if it points to a single contiguous byte-range `.mp4`
    if let Ok(v_resp) = client.get(&variant_url).send() {
        if v_resp.status().is_success() {
            if let Ok(v_body) = v_resp.text() {
                if let Some(mp4_url) = try_extract_contiguous_fmp4_uri(&variant_url, &v_body) {
                    return (mp4_url, best_w, best_h, false);
                }
            }
        }
    }

    (variant_url, best_w, best_h, true)
}

/// If a child HLS playlist declares `#EXT-X-MAP:URI="<file>.mp4",BYTERANGE="...@0"` and all media segments
/// reference that exact same `<file>.mp4` via `#EXT-X-BYTERANGE`, return the direct resolved `<file>.mp4` URL.
fn try_extract_contiguous_fmp4_uri(playlist_url: &str, playlist_text: &str) -> Option<String> {
    if !playlist_text.contains("#EXT-X-BYTERANGE") {
        return None;
    }
    let mut map_uri: Option<String> = None;
    let mut segment_uris: HashSet<String> = HashSet::new();

    for raw_line in playlist_text.lines() {
        let line = raw_line.trim();
        if line.is_empty() {
            continue;
        }
        if let Some(rest) = line.strip_prefix("#EXT-X-MAP:") {
            if let Some(u_idx) = rest.find("URI=\"") {
                let after = &rest[u_idx + 5..];
                if let Some(end_q) = after.find('"') {
                    let u = after[..end_q].trim();
                    if u.to_lowercase().contains(".mp4") {
                        map_uri = Some(u.to_string());
                    }
                }
            }
        } else if !line.starts_with('#') {
            segment_uris.insert(line.to_string());
        }
    }

    let init_u = map_uri?;
    if segment_uris.len() == 1 && segment_uris.contains(&init_u) {
        Some(resolve_relative_url(playlist_url, &init_u))
    } else {
        None
    }
}

/// Extract anonymous Apple Music web developer JWT (`eyJ...`) from `music.apple.com` web client bundle.
fn get_apple_web_jwt(client: &reqwest::blocking::Client, force_refresh: bool) -> Option<String> {
    let lock = APPLE_WEB_JWT.get_or_init(|| Mutex::new(None));
    let now = now_unix_secs();
    if !force_refresh {
        if let Ok(guard) = lock.lock() {
            if let Some(cached) = guard.as_ref() {
                if now < cached.expires_unix_secs {
                    return Some(cached.token.clone());
                }
            }
        }
    }

    let entry_pages = [
        "https://music.apple.com/us/new",
        "https://music.apple.com/us/top-charts",
        "https://music.apple.com/",
    ];

    let mut bundle_path: Option<String> = None;
    for page in entry_pages {
        let Ok(resp) = client
            .get(page)
            .header("Accept", "text/html,application/xhtml+xml")
            .send()
        else {
            continue;
        };
        if !resp.status().is_success() {
            continue;
        }
        let Ok(html) = resp.text() else { continue };
        if let Some(idx) = html.find("/assets/index") {
            let tail = &html[idx..];
            if let Some(js_end) = tail.find(".js") {
                let candidate = &tail[..js_end + 3];
                if !candidate.contains('"') && !candidate.contains('\'') && candidate.len() < 120 {
                    bundle_path = Some(candidate.to_string());
                    break;
                }
            }
        }
    }

    let js_rel = bundle_path?;
    let js_url = format!("https://music.apple.com{js_rel}");
    let resp = client.get(&js_url).send().ok()?;
    if !resp.status().is_success() {
        return None;
    }
    let js = resp.text().ok()?;

    // Scan for ES256 developer JWT `eyJhbGciOiJFUzI1Ni...` or standard 3-segment `eyJ...` JWT
    let mut search_from = 0usize;
    while let Some(rel) = js[search_from..].find("eyJ") {
        let start = search_from + rel;
        let max_end = (start + 420).min(js.len());
        let slice = &js[start..max_end];
        let token_len = slice
            .bytes()
            .take_while(|b| b.is_ascii_alphanumeric() || *b == b'_' || *b == b'-' || *b == b'.')
            .count();
        let cand = &slice[..token_len];
        let parts: Vec<&str> = cand.split('.').collect();
        if parts.len() == 3 && parts[0].len() >= 12 && parts[1].len() >= 30 && parts[2].len() >= 30 {
            if let Ok(mut guard) = lock.lock() {
                *guard = Some(CachedToken {
                    token: cand.to_string(),
                    expires_unix_secs: now + 6 * 3600,
                });
            }
            return Some(cand.to_string());
        }
        search_from = start + 3;
    }

    None
}

/// Extract `(aspect, m3u8_url)` from an Apple Music API `editorialVideo` JSON object.
fn extract_from_amp_editorial_video_obj(ev: &serde_json::Value) -> Option<(String, String)> {
    let priorities = [
        ("/motionDetailSquare/video", "1:1"),
        ("/motionSquareVideo1x1/video", "1:1"),
        ("/motionPreviewSquare/video", "1:1"),
        ("/motionDetailTall/video", "3:4"),
        ("/motionTallVideo3x4/video", "3:4"),
        ("/motionPreviewTall/video", "3:4"),
    ];
    for (ptr, aspect) in priorities {
        if let Some(v) = ev.pointer(ptr).and_then(|x| x.as_str()) {
            let trimmed = v.trim();
            if trimmed.starts_with("https://") && trimmed.contains(".m3u8") {
                return Some((aspect.to_string(), trimmed.to_string()));
            }
        }
    }
    None
}

fn format_amp_artwork_poster(artwork_obj: Option<&serde_json::Value>) -> String {
    let Some(url_tpl) = artwork_obj
        .and_then(|a| a.get("url"))
        .and_then(|u| u.as_str())
    else {
        return String::new();
    };
    url_tpl
        .replace("{w}", "300")
        .replace("{h}", "300")
        .replace("{f}", "jpg")
}

#[derive(Clone, Debug)]
struct RankedAlbumId {
    album_id: String,
    storefront: &'static str,
    poster_url: String,
    confidence: f32,
    priority: i32,
    inline_video: Option<(String, String)>,
}

/// Primary Apple Music Resolver via official `amp-api.music.apple.com` (`platform=web&extend=editorialVideo`).
fn try_apple_amp_api(
    client: &reqwest::blocking::Client,
    title: &str,
    artist: &str,
    album: &str,
) -> (Option<MotionCoverResult>, bool) {
    let Some(mut jwt) = get_apple_web_jwt(client, false) else {
        return (None, false);
    };

    let clean_title = strip_edition_suffixes(title);
    let clean_album = strip_edition_suffixes(album);
    let primary_artist = artist
        .split([',', '&', '/', '、'])
        .next()
        .unwrap_or(artist)
        .trim();

    // Always search US first (per user rule & global catalog richness); add CN/HK/JP when CJK or as secondary
    let storefronts: &[&'static str] = if has_cjk(title) || has_cjk(artist) || has_cjk(album) {
        &["us", "cn", "hk", "jp"]
    } else {
        &["us", "cn"]
    };

    let mut any_http_ok = false;
    let mut ranked: Vec<RankedAlbumId> = Vec::new();
    let mut seen_album_ids: HashSet<String> = HashSet::new();

    for (sf_idx, &sf) in storefronts.iter().enumerate() {
        let mut terms = vec![format!("{clean_title} {primary_artist}")];
        if !clean_album.is_empty() && normalize_key(&clean_album) != normalize_key(&clean_title) {
            terms.push(format!("{clean_album} {primary_artist}"));
        }

        for term in terms {
            let enc_term: String = url::form_urlencoded::byte_serialize(term.trim().as_bytes()).collect();
            let search_url = format!(
                "https://amp-api.music.apple.com/v1/catalog/{sf}/search?term={enc_term}&types=songs,albums&limit=10&platform=web&extend=editorialVideo&include[songs]=albums"
            );

            let mut resp_opt = client
                .get(&search_url)
                .header("Authorization", format!("Bearer {jwt}"))
                .header("Origin", "https://music.apple.com")
                .header("Referer", "https://music.apple.com/")
                .send()
                .ok();

            if let Some(r) = resp_opt.as_ref() {
                if r.status().as_u16() == 401 || r.status().as_u16() == 403 {
                    if let Some(fresh) = get_apple_web_jwt(client, true) {
                        jwt = fresh;
                        resp_opt = client
                            .get(&search_url)
                            .header("Authorization", format!("Bearer {jwt}"))
                            .header("Origin", "https://music.apple.com")
                            .header("Referer", "https://music.apple.com/")
                            .send()
                            .ok();
                    }
                }
            }

            let Some(resp) = resp_opt else { continue };
            if !resp.status().is_success() {
                continue;
            }
            any_http_ok = true;

            let Ok(val) = resp.json::<serde_json::Value>() else { continue };

            // 1. Evaluate `results.songs.data` (Most accurate for tracks whose album title != song title!)
            if let Some(songs) = val.pointer("/results/songs/data").and_then(|v| v.as_array()) {
                for song in songs {
                    let s_name = song.pointer("/attributes/name").and_then(|v| v.as_str()).unwrap_or("");
                    let s_artist = song.pointer("/attributes/artistName").and_then(|v| v.as_str()).unwrap_or("");
                    let s_album = song.pointer("/attributes/albumName").and_then(|v| v.as_str()).unwrap_or("");

                    if is_unrelated_dj_mix_or_playlist_album(s_album, s_artist, &clean_album) {
                        continue;
                    }

                    let t_sim = title_similarity(title, s_name);
                    let a_sim = artist_similarity(artist, s_artist);
                    if t_sim < 0.68 || a_sim < 0.70 {
                        continue;
                    }

                    let poster = format_amp_artwork_poster(song.pointer("/attributes/artwork"));
                    let mut prio = (t_sim * 110.0) as i32 + (a_sim * 55.0) as i32;
                    if sf == "us" {
                        prio += 35;
                    }
                    if !clean_album.is_empty() {
                        let alb_sim = title_similarity(&clean_album, s_album);
                        if alb_sim >= 0.80 {
                            prio += 75;
                        } else if alb_sim < 0.35 {
                            prio -= 20;
                        }
                    }
                    if is_compilation_name(s_album) {
                        prio -= 55;
                    }

                    let conf = (t_sim * 0.6 + a_sim * 0.4).min(1.0);

                    if let Some(rel_albums) = song.pointer("/relationships/albums/data").and_then(|v| v.as_array()) {
                        for ra in rel_albums {
                            let aid = ra.get("id").and_then(|v| v.as_str()).unwrap_or("").trim();
                            if aid.is_empty() {
                                continue;
                            }
                            let inline_ev = ra
                                .pointer("/attributes/editorialVideo")
                                .and_then(extract_from_amp_editorial_video_obj);
                            let key = format!("{sf}:{aid}");
                            if seen_album_ids.insert(key) {
                                ranked.push(RankedAlbumId {
                                    album_id: aid.to_string(),
                                    storefront: sf,
                                    poster_url: poster.clone(),
                                    confidence: conf,
                                    priority: prio,
                                    inline_video: inline_ev,
                                });
                            }
                        }
                    }
                }
            }

            // 2. Evaluate `results.albums.data` (Strictly require album name match OR single-title match!)
            if let Some(albums) = val.pointer("/results/albums/data").and_then(|v| v.as_array()) {
                for alb in albums {
                    let aid = alb.get("id").and_then(|v| v.as_str()).unwrap_or("").trim();
                    let a_name = alb.pointer("/attributes/name").and_then(|v| v.as_str()).unwrap_or("");
                    let a_artist = alb.pointer("/attributes/artistName").and_then(|v| v.as_str()).unwrap_or("");
                    if aid.is_empty() || is_unrelated_dj_mix_or_playlist_album(a_name, a_artist, &clean_album) {
                        continue;
                    }

                    let a_sim = artist_similarity(artist, a_artist);
                    if a_sim < 0.70 {
                        continue;
                    }

                    // Prevent an unrelated album by the same artist from hijacking a track on another album!
                    let name_sim = if !clean_album.is_empty() {
                        title_similarity(&clean_album, a_name)
                    } else {
                        title_similarity(title, a_name)
                    };
                    if name_sim < 0.72 {
                        continue;
                    }

                    let poster = format_amp_artwork_poster(alb.pointer("/attributes/artwork"));
                    let inline_ev = alb
                        .pointer("/attributes/editorialVideo")
                        .and_then(extract_from_amp_editorial_video_obj);

                    let mut prio = (name_sim * 105.0) as i32 + (a_sim * 55.0) as i32;
                    if sf == "us" {
                        prio += 35;
                    }
                    if !clean_album.is_empty() && name_sim >= 0.85 {
                        prio += 65;
                    }
                    if is_compilation_name(a_name) {
                        prio -= 55;
                    }

                    let conf = (name_sim * 0.55 + a_sim * 0.45).min(1.0);
                    let key = format!("{sf}:{aid}");
                    if seen_album_ids.insert(key) {
                        ranked.push(RankedAlbumId {
                            album_id: aid.to_string(),
                            storefront: sf,
                            poster_url: poster,
                            confidence: conf,
                            priority: prio,
                            inline_video: inline_ev,
                        });
                    }
                }
            }
        }

        // Hydrate candidate album IDs for this storefront in a SINGLE batch request (`/albums?ids=...`)
        ranked.sort_by(|a, b| b.priority.cmp(&a.priority));

        // Fast-path: check if highest-priority candidate ALREADY carries inline `editorialVideo`
        if let Some(top_inline) = ranked.iter().find(|r| r.storefront == sf && r.inline_video.is_some()) {
            if let Some((aspect, m3u8_url)) = top_inline.inline_video.as_ref() {
                let (stream_url, w, h, is_hls) = resolve_apple_hls_to_playable_stream(client, m3u8_url);
                let final_aspect = infer_final_aspect(aspect, w, h);
                return (
                    Some(MotionCoverResult {
                        found: true,
                        source: "apple_music".to_string(),
                        stream_url,
                        poster_url: top_inline.poster_url.clone(),
                        aspect: final_aspect,
                        width: w,
                        height: h,
                        is_hls,
                        match_confidence: top_inline.confidence,
                        diag_note: format!("amp_inline:{sf}:{}", top_inline.album_id),
                    }),
                    true,
                );
            }
        }

        let batch_cands: Vec<RankedAlbumId> = ranked
            .iter()
            .filter(|r| r.storefront == sf && r.inline_video.is_none())
            .take(10)
            .cloned()
            .collect();

        if !batch_cands.is_empty() {
            // Try current storefront batch first, and if non-US, also cross-probe US storefront for the same IDs!
            let probe_sfs: Vec<&str> = if sf == "us" { vec!["us"] } else { vec!["us", sf] };
            let ids_csv = batch_cands
                .iter()
                .map(|c| c.album_id.as_str())
                .collect::<Vec<_>>()
                .join(",");

            for psf in probe_sfs {
                let batch_url = format!(
                    "https://amp-api.music.apple.com/v1/catalog/{psf}/albums?ids={ids_csv}&platform=web&extend=editorialVideo"
                );
                let Ok(b_resp) = client
                    .get(&batch_url)
                    .header("Authorization", format!("Bearer {jwt}"))
                    .header("Origin", "https://music.apple.com")
                    .header("Referer", "https://music.apple.com/")
                    .send()
                else {
                    continue;
                };
                if !b_resp.status().is_success() {
                    continue;
                }
                any_http_ok = true;
                let Ok(b_val) = b_resp.json::<serde_json::Value>() else { continue };
                let Some(arr) = b_val.get("data").and_then(|v| v.as_array()) else { continue };

                let mut ev_by_id: HashMap<String, (String, String)> = HashMap::new();
                for alb_obj in arr {
                    let id_s = alb_obj.get("id").and_then(|v| v.as_str()).unwrap_or("");
                    if let Some(ev) = alb_obj
                        .pointer("/attributes/editorialVideo")
                        .and_then(extract_from_amp_editorial_video_obj)
                    {
                        ev_by_id.insert(id_s.to_string(), ev);
                    }
                }

                // Pick in strict priority order of `batch_cands`
                for cand in &batch_cands {
                    if let Some((aspect, m3u8_url)) = ev_by_id.get(&cand.album_id) {
                        let (stream_url, w, h, is_hls) = resolve_apple_hls_to_playable_stream(client, m3u8_url);
                        let final_aspect = infer_final_aspect(aspect, w, h);
                        return (
                            Some(MotionCoverResult {
                                found: true,
                                source: "apple_music".to_string(),
                                stream_url,
                                poster_url: cand.poster_url.clone(),
                                aspect: final_aspect,
                                width: w,
                                height: h,
                                is_hls,
                                match_confidence: cand.confidence,
                                diag_note: format!("amp_batch:{psf}:{}", cand.album_id),
                            }),
                            true,
                        );
                    }
                }
            }
        }

        // If US already returned strong song matches and none of their official albums have editorialVideo,
        // skip redundant CJK storefronts for pure English queries to keep miss latency < 800ms!
        if sf_idx == 0 && !has_cjk(title) && !has_cjk(artist) && !ranked.is_empty() {
            break;
        }
    }

    (None, any_http_ok)
}

fn infer_final_aspect(hint: &str, w: u32, h: u32) -> String {
    if w > 0 && h > 0 {
        if (h as f32) / (w as f32) > 1.15 {
            "3:4".to_string()
        } else {
            "1:1".to_string()
        }
    } else {
        hint.to_string()
    }
}

/// Canonicalize an iTunes `collectionViewUrl` by stripping `?i=...&uo=4` while PRESERVING the album slug!
/// (Slugless `/us/album/{id}` returns an empty shell without SSR `<amp-ambient-video>`!)
fn canonicalize_apple_album_url(raw_url: &str) -> (String, Option<String>) {
    let base = raw_url.split('?').next().unwrap_or(raw_url).trim().to_string();
    // Also produce a US-storefront mirror WITH the slug preserved if `base` is another country (`/cn/album/slug/123`)
    if let Some(rest) = base.strip_prefix("https://music.apple.com/") {
        if let Some(slash_idx) = rest.find('/') {
            let country = &rest[..slash_idx];
            let path_after_country = &rest[slash_idx..]; // e.g. `/album/slug/12345`
            if country != "us" && path_after_country.starts_with("/album/") {
                let us_mirror = format!("https://music.apple.com/us{path_after_country}");
                return (base, Some(us_mirror));
            }
        }
    }
    (base, None)
}

/// Extract Apple Music `.m3u8` editorialVideo URLs from a public `music.apple.com` album SSR webpage (Fallback).
fn extract_apple_editorial_videos(html: &str) -> Vec<(String, String)> {
    let normalized = html
        .replace("\\/", "/")
        .replace("\\u002F", "/")
        .replace("\\u002f", "/");
    let mut found: Vec<(String, String)> = Vec::new();
    let mut seen: HashSet<String> = HashSet::new();

    let key_specs = [
        ("motionDetailSquare", "1:1"),
        ("motionSquareVideo1x1", "1:1"),
        ("motionPreviewSquare", "1:1"),
        ("motionDetailTall", "3:4"),
        ("motionTallVideo3x4", "3:4"),
        ("motionPreviewTall", "3:4"),
        ("editorialVideo", "1:1"),
        ("amp-ambient-video", "1:1"),
    ];
    for (key, aspect) in key_specs {
        let mut search_from = 0usize;
        while let Some(rel_pos) = normalized[search_from..].find(key) {
            let abs_pos = search_from + rel_pos;
            let window_end = (abs_pos + 1800).min(normalized.len());
            let slice = &normalized[abs_pos..window_end];
            if let Some(http_idx) = slice.find("https://") {
                let tail = &slice[http_idx..];
                if let Some(m3u8_rel) = tail.find(".m3u8") {
                    let clean_url = tail[..m3u8_rel + 5].to_string();
                    if clean_url.starts_with("https://")
                        && !clean_url.contains("MZPlayLocal")
                        && !clean_url.contains('"')
                        && !clean_url.contains('\\')
                        && !clean_url.contains(' ')
                        && seen.insert(clean_url.clone())
                    {
                        let lower = clean_url.to_lowercase();
                        let inferred = if aspect == "3:4" || lower.contains("3x4") || lower.contains("tall") {
                            "3:4"
                        } else {
                            "1:1"
                        };
                        found.push((inferred.to_string(), clean_url));
                    }
                }
            }
            search_from = abs_pos + key.len();
        }
    }

    found
}

/// Fallback Apple Music SSR HTML scraper (used only if `amp-api` token extraction is unavailable).
fn try_apple_ssr_fallback(
    client: &reqwest::blocking::Client,
    title: &str,
    artist: &str,
    album: &str,
) -> (Option<MotionCoverResult>, bool) {
    let clean_title = strip_edition_suffixes(title);
    let primary_artist = artist
        .split([',', '&', '/', '、'])
        .next()
        .unwrap_or(artist)
        .trim();
    let enc_q: String = url::form_urlencoded::byte_serialize(
        format!("{clean_title} {primary_artist}").trim().as_bytes(),
    )
    .collect();

    let api_url = format!("https://itunes.apple.com/search?term={enc_q}&country=us&entity=song&limit=6");
    let Ok(resp) = client.get(&api_url).send() else {
        return (None, false);
    };
    if !resp.status().is_success() {
        return (None, false);
    }
    let Ok(val) = resp.json::<serde_json::Value>() else {
        return (None, true);
    };
    let Some(results) = val.get("results").and_then(|v| v.as_array()) else {
        return (None, true);
    };

    let mut urls_to_probe: Vec<(String, String, f32, u64)> = Vec::new();
    let mut seen_cols: HashSet<u64> = HashSet::new();

    for item in results {
        let cand_artist = item.get("artistName").and_then(|v| v.as_str()).unwrap_or("");
        let cand_track = item.get("trackName").and_then(|v| v.as_str()).unwrap_or("");
        let cand_album = item.get("collectionName").and_then(|v| v.as_str()).unwrap_or("");
        if is_unrelated_dj_mix_or_playlist_album(cand_album, cand_artist, album) {
            continue;
        }
        let a_sim = artist_similarity(artist, cand_artist);
        let t_sim = title_similarity(title, cand_track);
        if a_sim < 0.70 || t_sim < 0.68 {
            continue;
        }
        let col_id = item.get("collectionId").and_then(|v| v.as_u64()).unwrap_or(0);
        let view_url = item.get("collectionViewUrl").and_then(|v| v.as_str()).unwrap_or("");
        let poster_url = item.get("artworkUrl100").and_then(|v| v.as_str()).unwrap_or("");
        if col_id == 0 || view_url.is_empty() || !seen_cols.insert(col_id) {
            continue;
        }
        let (clean_page_url, us_mirror) = canonicalize_apple_album_url(view_url);
        let conf = (t_sim * 0.6 + a_sim * 0.4).min(1.0);
        if let Some(us_u) = us_mirror {
            urls_to_probe.push((us_u, poster_url.to_string(), conf, col_id));
        }
        urls_to_probe.push((clean_page_url, poster_url.to_string(), conf, col_id));
        if urls_to_probe.len() >= 4 {
            break;
        }
    }

    for (page_url, poster_url, conf, col_id) in urls_to_probe {
        let Ok(r) = client
            .get(&page_url)
            .header("Accept", "text/html,application/xhtml+xml")
            .header("Accept-Language", "en-US,en;q=0.9")
            .send()
        else {
            continue;
        };
        if !r.status().is_success() {
            continue;
        }
        let Ok(html) = r.text() else { continue };
        let vids = extract_apple_editorial_videos(&html);
        if let Some(chosen) = vids.iter().find(|(a, _)| a == "1:1").or_else(|| vids.first()) {
            let (stream_url, w, h, is_hls) = resolve_apple_hls_to_playable_stream(client, &chosen.1);
            return (
                Some(MotionCoverResult {
                    found: true,
                    source: "apple_music".to_string(),
                    stream_url,
                    poster_url,
                    aspect: infer_final_aspect(&chosen.0, w, h),
                    width: w,
                    height: h,
                    is_hls,
                    match_confidence: conf,
                    diag_note: format!("apple_ssr:{col_id}"),
                }),
                true,
            );
        }
    }

    (None, true)
}

fn try_apple_music(
    client: &reqwest::blocking::Client,
    title: &str,
    artist: &str,
    album: &str,
) -> (Option<MotionCoverResult>, bool) {
    let (amp_res, amp_ok) = try_apple_amp_api(client, title, artist, album);
    if amp_res.is_some() || amp_ok {
        return (amp_res, amp_ok);
    }
    try_apple_ssr_fallback(client, title, artist, album)
}

fn format_tidal_uuid_path(uuid: &str) -> Option<String> {
    let parts: Vec<&str> = uuid.trim().split('-').collect();
    if parts.len() != 5 {
        return None;
    }
    Some(parts.join("/"))
}

fn base64_encode_ascii(input: &[u8]) -> String {
    const TABLE: &[u8; 64] = b"ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    let mut out = String::with_capacity((input.len() + 2) / 3 * 4);
    for chunk in input.chunks(3) {
        let b0 = chunk[0] as u32;
        let b1 = if chunk.len() > 1 { chunk[1] as u32 } else { 0 };
        let b2 = if chunk.len() > 2 { chunk[2] as u32 } else { 0 };
        let triple = (b0 << 16) | (b1 << 8) | b2;
        out.push(TABLE[((triple >> 18) & 0x3F) as usize] as char);
        out.push(TABLE[((triple >> 12) & 0x3F) as usize] as char);
        if chunk.len() > 1 {
            out.push(TABLE[((triple >> 6) & 0x3F) as usize] as char);
        } else {
            out.push('=');
        }
        if chunk.len() > 2 {
            out.push(TABLE[(triple & 0x3F) as usize] as char);
        } else {
            out.push('=');
        }
    }
    out
}

/// Obtain a live TIDAL OAuth2 Bearer access token via `auth.tidal.com/v1/oauth2/token` (`client_credentials`).
fn get_tidal_oauth_token(client: &reqwest::blocking::Client, force_refresh: bool) -> Option<String> {
    let lock = TIDAL_OAUTH_TOKEN.get_or_init(|| Mutex::new(None));
    let now = now_unix_secs();
    if !force_refresh {
        if let Ok(guard) = lock.lock() {
            if let Some(cached) = guard.as_ref() {
                if now < cached.expires_unix_secs {
                    return Some(cached.token.clone());
                }
            }
        }
    }

    const CLIENT_PAIRS: &[(&str, &str)] = &[
        ("fX2JxdmntZWK0ixT", "1Nn9AfDAjxrgJFJbKNWLeAyKGVGmINuXPPLHVXAvxAg="),
    ];

    for (cid, secret) in CLIENT_PAIRS {
        let basic = base64_encode_ascii(format!("{cid}:{secret}").as_bytes());
        let Ok(resp) = client
            .post("https://auth.tidal.com/v1/oauth2/token")
            .header("Authorization", format!("Basic {basic}"))
            .header("Content-Type", "application/x-www-form-urlencoded")
            .body("grant_type=client_credentials")
            .send()
        else {
            continue;
        };
        if !resp.status().is_success() {
            continue;
        }
        let Ok(val) = resp.json::<serde_json::Value>() else { continue };
        let Some(token) = val.get("access_token").and_then(|v| v.as_str()) else { continue };
        let expires_in = val.get("expires_in").and_then(|v| v.as_u64()).unwrap_or(3600);
        if let Ok(mut guard) = lock.lock() {
            *guard = Some(CachedToken {
                token: token.to_string(),
                expires_unix_secs: now + expires_in.saturating_sub(120),
            });
        }
        return Some(token.to_string());
    }

    None
}

fn try_tidal(
    client: &reqwest::blocking::Client,
    title: &str,
    artist: &str,
    album: &str,
) -> (Option<MotionCoverResult>, bool) {
    let Some(mut bearer) = get_tidal_oauth_token(client, false) else {
        return (None, false);
    };

    let clean_title = strip_edition_suffixes(title);
    let clean_album = strip_edition_suffixes(album);
    let primary_artist = artist
        .split([',', '&', '/', '、'])
        .next()
        .unwrap_or(artist)
        .trim();

    let mut any_http_ok = false;

    let track_q: String = url::form_urlencoded::byte_serialize(
        format!("{clean_title} {primary_artist}").trim().as_bytes(),
    )
    .collect();
    let album_q: String = url::form_urlencoded::byte_serialize(
        if !clean_album.is_empty() {
            format!("{clean_album} {primary_artist}")
        } else {
            format!("{clean_title} {primary_artist}")
        }
        .trim()
        .as_bytes(),
    )
    .collect();

    let endpoints = [
        (format!("https://api.tidal.com/v1/search/tracks?query={track_q}&limit=10&countryCode=US"), true),
        (format!("https://api.tidal.com/v1/search/albums?query={album_q}&limit=8&countryCode=US"), false),
    ];

    for (url, is_track_endpoint) in endpoints {
        let mut resp_opt = client
            .get(&url)
            .header("Authorization", format!("Bearer {bearer}"))
            .send()
            .ok();

        if let Some(r) = resp_opt.as_ref() {
            if r.status().as_u16() == 401 {
                if let Some(fresh) = get_tidal_oauth_token(client, true) {
                    bearer = fresh;
                    resp_opt = client
                        .get(&url)
                        .header("Authorization", format!("Bearer {bearer}"))
                        .send()
                        .ok();
                }
            }
        }

        let Some(resp) = resp_opt else { continue };
        if !resp.status().is_success() {
            continue;
        }
        any_http_ok = true;
        let Ok(val) = resp.json::<serde_json::Value>() else { continue };
        let Some(items) = val.get("items").and_then(|v| v.as_array()) else { continue };

        for item in items {
            let (video_uuid, cover_uuid, cand_artist, cand_title, cand_album) = if is_track_endpoint {
                (
                    item.pointer("/album/videoCover").and_then(|v| v.as_str()).unwrap_or("").trim(),
                    item.pointer("/album/cover").and_then(|v| v.as_str()).unwrap_or(""),
                    item.pointer("/artist/name").and_then(|v| v.as_str()).unwrap_or(""),
                    item.get("title").and_then(|v| v.as_str()).unwrap_or(""),
                    item.pointer("/album/title").and_then(|v| v.as_str()).unwrap_or(""),
                )
            } else {
                (
                    item.get("videoCover").and_then(|v| v.as_str()).unwrap_or("").trim(),
                    item.get("cover").and_then(|v| v.as_str()).unwrap_or(""),
                    item.pointer("/artist/name").and_then(|v| v.as_str()).unwrap_or(""),
                    item.get("title").and_then(|v| v.as_str()).unwrap_or(""),
                    item.get("title").and_then(|v| v.as_str()).unwrap_or(""),
                )
            };

            if video_uuid.is_empty() || is_unrelated_dj_mix_or_playlist_album(cand_album, cand_artist, &clean_album) {
                continue;
            }

            let a_sim = artist_similarity(artist, cand_artist);
            let t_sim = if is_track_endpoint {
                title_similarity(title, cand_title)
            } else if !clean_album.is_empty() {
                title_similarity(&clean_album, cand_title)
            } else {
                title_similarity(title, cand_title)
            };
            if a_sim < 0.70 || t_sim < 0.68 {
                continue;
            }

            let Some(video_path) = format_tidal_uuid_path(video_uuid) else { continue };
            let poster_url = format_tidal_uuid_path(cover_uuid)
                .map(|cp| format!("https://resources.tidal.com/images/{cp}/320x320.jpg"))
                .unwrap_or_default();

            for (dim, fname) in [(1280u32, "1280x1280.mp4"), (750u32, "750x750.mp4")] {
                let mp4_url = format!("https://resources.tidal.com/videos/{video_path}/{fname}");
                if let Ok(head) = client.head(&mp4_url).send() {
                    if head.status().is_success() {
                        return (
                            Some(MotionCoverResult {
                                found: true,
                                source: "tidal".to_string(),
                                stream_url: mp4_url,
                                poster_url,
                                aspect: "1:1".to_string(),
                                width: dim,
                                height: dim,
                                is_hls: false,
                                match_confidence: (t_sim * 0.6 + a_sim * 0.4).min(1.0),
                                diag_note: "tidal_oauth_ok".to_string(),
                            }),
                            true,
                        );
                    }
                }
            }
        }
    }

    (None, any_http_ok)
}

/// Resolve an official animated video cover stream (`Apple Music` official `amp-api` + direct H.264 `.mp4` unwrap / `TIDAL` OAuth2 `.mp4`)
/// with US-first multi-region catalog lookup, DJ-Mix anti-hijack guard, and smart caching.
/// Prefix `source_pref` with `"force:"` (e.g. `"force:auto"`) to bypass cache and re-fetch immediately.
pub fn resolve_motion_cover(
    raw_title: &str,
    raw_artist: &str,
    raw_album: &str,
    source_pref: &str,
) -> MotionCoverResult {
    let raw_pref = source_pref.trim().to_lowercase();
    let (force_refresh, pref) = if let Some(rest) = raw_pref.strip_prefix("force:") {
        (true, rest.trim().to_string())
    } else {
        (false, raw_pref)
    };
    if pref == "static_only" {
        return MotionCoverResult::not_found("static_only");
    }

    let (title, artist) = crate::l1::lyrics::clean_track_metadata(raw_title, raw_artist);
    let album = raw_album.trim().to_string();
    if title.is_empty() {
        return MotionCoverResult::not_found("empty_title");
    }

    let cache_key = format!(
        "{}|{}|{}|{}",
        pref,
        normalize_key(&strip_edition_suffixes(&title)),
        normalize_key(&artist),
        normalize_key(&strip_edition_suffixes(&album))
    );
    let now = now_unix_secs();

    if !force_refresh {
        if let Ok(guard) = motion_cache().lock() {
            if let Some(entry) = guard.get(&cache_key) {
                // Hit TTL: 7 days; Confirmed-miss TTL: 30 minutes
                let ttl = if entry.result.found { 7 * 86_400 } else { 1800 };
                if now.saturating_sub(entry.saved_unix_secs) < ttl {
                    return entry.result.clone();
                }
            }
        }
    }

    let Ok(client) = reqwest::blocking::Client::builder()
        .timeout(Duration::from_millis(6500))
        .user_agent("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36")
        .build()
    else {
        return MotionCoverResult::not_found("http_client_err");
    };

    let (found_opt, network_ok) = match pref.as_str() {
        "apple_only" => try_apple_music(&client, &title, &artist, &album),
        "tidal_only" => try_tidal(&client, &title, &artist, &album),
        _ => {
            let (apple_res, apple_ok) = try_apple_music(&client, &title, &artist, &album);
            if apple_res.is_some() {
                (apple_res, true)
            } else {
                let (tidal_res, tidal_ok) = try_tidal(&client, &title, &artist, &album);
                (tidal_res, apple_ok || tidal_ok)
            }
        }
    };

    let resolved = found_opt.unwrap_or_else(|| {
        MotionCoverResult::not_found(if network_ok {
            "confirmed_no_motion"
        } else {
            "network_timeout_uncached"
        })
    });

    // Only persist negative result if HTTP actually succeeded! Never cache transient timeouts!
    if resolved.found || network_ok {
        if let Ok(mut guard) = motion_cache().lock() {
            if guard.len() > 500 {
                guard.clear();
            }
            guard.insert(
                cache_key,
                CachedMotionEntry {
                    saved_unix_secs: now,
                    result: resolved.clone(),
                },
            );
            persist_cache(&guard);
        }
    }

    resolved
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn extract_apple_video_urls_from_editorial_json() {
        let sample = r#"{"editorialVideo":{"motionDetailSquare":{"video":"https:\/\/mvod.itunes.apple.com\/itunes-assets\/HLSVideo126\/v4\/aa\/bb\/cc\/master.m3u8"},"motionDetailTall":{"video":"https:\/\/mvod.itunes.apple.com\/itunes-assets\/HLSVideo126\/v4\/dd\/ee\/ff\/tall.m3u8"}}}"#;
        let vids = extract_apple_editorial_videos(sample);
        assert_eq!(vids.len(), 2);
        assert_eq!(vids[0].0, "1:1");
        assert!(vids[0].1.ends_with("master.m3u8"));
        assert_eq!(vids[1].0, "3:4");
    }

    #[test]
    fn unwraps_contiguous_fmp4_playlist_to_direct_mp4() {
        let playlist = "#EXTM3U\n#EXT-X-VERSION:7\n#EXT-X-MAP:URI=\"P604131173_Anull_video_gr265_sdr_1080x1080-.mp4\",BYTERANGE=\"898@0\"\n#EXTINF:2.84000,\n#EXT-X-BYTERANGE:833586@898\nP604131173_Anull_video_gr265_sdr_1080x1080-.mp4\n#EXT-X-ENDLIST\n";
        let base = "https://mvod.itunes.apple.com/itunes-assets/HLSMusic126/v4/e0/ff/02/sub.m3u8";
        let mp4 = try_extract_contiguous_fmp4_uri(base, playlist);
        assert_eq!(
            mp4.as_deref(),
            Some("https://mvod.itunes.apple.com/itunes-assets/HLSMusic126/v4/e0/ff/02/P604131173_Anull_video_gr265_sdr_1080x1080-.mp4")
        );
    }

    #[test]
    fn canonicalizes_apple_url_preserving_slug() {
        let (clean, mirror) = canonicalize_apple_album_url(
            "https://music.apple.com/cn/album/the-life-of-a-showgirl/1842897453?i=1842897460&uo=4",
        );
        assert_eq!(clean, "https://music.apple.com/cn/album/the-life-of-a-showgirl/1842897453");
        assert_eq!(
            mirror.as_deref(),
            Some("https://music.apple.com/us/album/the-life-of-a-showgirl/1842897453")
        );
    }

    #[test]
    fn multi_artist_and_edition_matching_works() {
        assert!(artist_similarity("Tom Petty, The Heartbreakers", "Tom Petty") >= 0.9);
        assert!(title_similarity("Love Is A Long Road (Remastered 2016)", "Love Is a Long Road") >= 0.95);
        assert!(is_unrelated_dj_mix_or_playlist_album("Today's Hits: June 2024 (DJ Mix)", "Apple Music Pop", ""));
    }

    #[test]
    fn format_tidal_uuid_splits_cleanly() {
        assert_eq!(
            format_tidal_uuid_path("12345678-aaaa-bbbb-cccc-1234567890ab").as_deref(),
            Some("12345678/aaaa/bbbb/cccc/1234567890ab")
        );
        assert_eq!(format_tidal_uuid_path("invalid"), None);
    }

    #[test]
    #[ignore]
    fn live_verify_motion_covers() {
        let cases = [
            ("Elizabeth Taylor", "Taylor Swift", "The Life of a Showgirl", "force:auto"),
            ("Honey", "Troye Sivan", "Something To Give Each Other", "force:auto"),
            ("Paparazzi", "Lady Gaga", "The Fame", "force:auto"),
            ("Love Is A Long Road", "Tom Petty", "", "force:auto"),
            ("Blinding Lights", "The Weeknd", "After Hours", "force:tidal_only"),
            ("CUFF IT", "Beyoncé", "RENAISSANCE", "force:tidal_only"),
            ("Dance to This", "Troye Sivan", "Bloom", "force:auto"),
        ];
        for (t, ar, al, pref) in cases {
            let r = resolve_motion_cover(t, ar, al, pref);
            println!(
                "LIVE [{pref}] {t} - {ar} ({al}) => found={} src={} hls={} dim={}x{} note={} url={}",
                r.found, r.source, r.is_hls, r.width, r.height, r.diag_note, r.stream_url
            );
        }
        let ts = resolve_motion_cover("Elizabeth Taylor", "Taylor Swift", "The Life of a Showgirl", "force:auto");
        assert!(ts.found, "Taylor Swift motion cover must resolve");
        assert!(!ts.is_hls && ts.stream_url.ends_with(".mp4"), "Should unwrap Apple fMP4 directly to .mp4");
        let wk = resolve_motion_cover("Blinding Lights", "The Weeknd", "After Hours", "force:tidal_only");
        assert!(wk.found && wk.source == "tidal", "TIDAL OAuth2 motion cover must resolve");
    }
}
