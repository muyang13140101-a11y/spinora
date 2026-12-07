use serde::{Deserialize, Serialize};
use std::collections::{HashMap, HashSet};
use std::sync::{Mutex, OnceLock};
use std::time::{Duration, SystemTime, UNIX_EPOCH};

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct MvCandidate {
    pub source: String,       // "netease" | "bilibili" | "youtube" | "apple_preview"
    pub source_label: String, // "网易云 · 1080P" | "Bilibili · 高清" | "YouTube · Official"
    pub title: String,
    pub artist: String,
    pub stream_url: String,   // Direct MP4/M4V URL when available (supports native MediaPlayer + LiquidGlass!)
    pub embed_url: String,    // Clean theater embed URL (YouTube / Bilibili fallback)
    pub stream_type: String,  // "mp4" | "youtube_embed" | "web_embed"
    pub poster_url: String,
    pub video_id: String,
    pub duration_sec: u32,
    pub quality_label: String,
    pub score: i32,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct MvResolveResult {
    pub found: bool,
    pub candidates: Vec<MvCandidate>,
    pub diag_note: String,
}

struct CachedMvEntry {
    saved_unix_secs: u64,
    result: MvResolveResult,
}

static MV_CACHE: OnceLock<Mutex<HashMap<String, CachedMvEntry>>> = OnceLock::new();

fn now_unix_secs() -> u64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_secs())
        .unwrap_or(0)
}

fn norm(s: &str) -> String {
    crate::l1::t2s::to_simplified_chinese(s)
        .to_lowercase()
        .chars()
        .filter(|c| c.is_alphanumeric() || ('\u{4E00}'..='\u{9FFF}').contains(c))
        .collect()
}

fn strip_html_tags(s: &str) -> String {
    let mut out = String::with_capacity(s.len());
    let mut inside = false;
    for ch in s.chars() {
        match ch {
            '<' => inside = true,
            '>' => inside = false,
            _ if !inside => out.push(ch),
            _ => {}
        }
    }
    out.replace("&amp;", "&")
        .replace("&quot;", "\"")
        .replace("&#39;", "'")
        .replace("&lt;", "<")
        .replace("&gt;", ">")
}

fn score_mv_title(target_title: &str, target_artist: &str, cand_title: &str, cand_owner: &str, base_bonus: i32) -> i32 {
    let tt = norm(target_title);
    let ta = norm(target_artist.split([',', '&', '/', '、']).next().unwrap_or(target_artist));
    let ct = norm(cand_title);
    let co = norm(cand_owner);
    let low = cand_title.to_lowercase();
    let owner_low = cand_owner.to_lowercase();

    let mut score = base_bonus;

    // Title relevance
    if !tt.is_empty() {
        if ct == tt {
            score += 120;
        } else if ct.contains(&tt) {
            score += 95;
        } else if tt.len() >= 4 && tt.contains(&ct) && !ct.is_empty() {
            score += 55;
        } else {
            return -1000; // Irrelevant video
        }
    }

    // Artist relevance
    if !ta.is_empty() {
        if co.contains(&ta) || ct.contains(&ta) || ta.contains(&co) && co.len() >= 3 {
            score += 70;
        } else {
            score -= 35;
        }
    }

    // Official MV positive signals
    if low.contains("official music video") || low.contains("official mv") || low.contains("官方mv") || low.contains("官方版") {
        score += 55;
    } else if low.contains("official video") || low.contains("mv") {
        score += 32;
    }
    if owner_low.contains("vevo") || owner_low.contains("official") || owner_low.contains("音乐") {
        score += 28;
    }
    if low.contains("4k") || low.contains("2160p") || low.contains("1080p") || low.contains("hd") || low.contains("remaster") {
        score += 14;
    }

    // Strongly penalize covers, reactions, karaoke, tutorials, fan-edits
    for bad in [
        "cover", "翻唱", "reaction", "反应", "karaoke", "伴奏", "消音", "教学", "tutorial",
        "piano", "钢琴", "guitar lesson", "吉他教学", "drum cover", "翻跳", "dance practice",
        "slowed", "reverb", "nightcore", "8d audio", "sped up", "shorts", "解说", "测评",
    ] {
        if low.contains(bad) {
            score -= 130;
        }
    }
    if low.contains("lyric") || low.contains("歌词版") {
        score -= 22;
    }
    if low.contains("live") || low.contains("现场") {
        score -= 12;
    }

    score
}

fn parse_duration_mmss(text: &str) -> u32 {
    let parts: Vec<u32> = text.trim().split(':').filter_map(|p| p.trim().parse::<u32>().ok()).collect();
    match parts.as_slice() {
        [m, s] => m * 60 + s,
        [h, m, s] => h * 3600 + m * 60 + s,
        _ => 0,
    }
}

/// Tier 1: NetEase Cloud Music Official MV (Direct 1080P/720P HTTPS MP4, zero DRM, no VPN needed!)
fn search_netease_mv(client: &reqwest::blocking::Client, title: &str, artist: &str) -> Vec<MvCandidate> {
    let primary_artist = artist.split([',', '&', '/', '、']).next().unwrap_or(artist).trim();
    let q = format!("{title} {primary_artist}");
    let enc_q: String = url::form_urlencoded::byte_serialize(q.trim().as_bytes()).collect();
    let search_url = format!("https://music.163.com/api/search/get/web?s={enc_q}&type=1004&limit=6");

    let Ok(resp) = client
        .get(&search_url)
        .header("Referer", "https://music.163.com/")
        .send()
    else {
        return Vec::new();
    };
    if !resp.status().is_success() {
        return Vec::new();
    }
    let Ok(val) = resp.json::<serde_json::Value>() else {
        return Vec::new();
    };
    let Some(mvs) = val.pointer("/result/mvs").and_then(|v| v.as_array()) else {
        return Vec::new();
    };

    let mut out = Vec::new();
    for mv in mvs.iter().take(4) {
        let mv_id = mv.get("id").and_then(|v| v.as_u64()).unwrap_or(0);
        if mv_id == 0 {
            continue;
        }
        let mv_name = mv.get("name").and_then(|v| v.as_str()).unwrap_or("");
        let mv_artist = mv.get("artistName").and_then(|v| v.as_str()).unwrap_or("");
        let dur_sec = (mv.get("duration").and_then(|v| v.as_u64()).unwrap_or(0) / 1000) as u32;
        let poster = mv.get("cover").and_then(|v| v.as_str()).unwrap_or("").to_string();

        let score = score_mv_title(title, artist, mv_name, mv_artist, 60);
        if score < 70 {
            continue;
        }

        // Fetch direct MP4 stream URL
        let detail_url = format!("https://music.163.com/api/mv/detail?id={mv_id}&type=mp4");
        let Ok(d_resp) = client
            .get(&detail_url)
            .header("Referer", "https://music.163.com/")
            .send()
        else {
            continue;
        };
        let Ok(d_val) = d_resp.json::<serde_json::Value>() else { continue };
        let Some(brs) = d_val.pointer("/data/brs").and_then(|v| v.as_object()) else { continue };

        let mut best_url = String::new();
        let mut best_q = "720P";
        for (k, lbl) in [("1080", "1080P"), ("720", "720P"), ("480", "480P"), ("240", "240P")] {
            if let Some(u) = brs.get(k).and_then(|v| v.as_str()) {
                if !u.is_empty() {
                    best_url = u.replace("http://", "https://");
                    best_q = lbl;
                    break;
                }
            }
        }
        if best_url.is_empty() {
            continue;
        }

        out.push(MvCandidate {
            source: "netease".to_string(),
            source_label: format!("网易云官方 · {best_q}"),
            title: mv_name.to_string(),
            artist: mv_artist.to_string(),
            stream_url: best_url,
            embed_url: String::new(),
            stream_type: "mp4".to_string(),
            poster_url: poster,
            video_id: mv_id.to_string(),
            duration_sec: dur_sec,
            quality_label: best_q.to_string(),
            score: score + if best_q == "1080P" { 35 } else { 15 },
        });
    }
    out
}

/// Tier 2: Bilibili 1080P/720P MV (Direct HTML5 progressive MP4 + clean player embed fallback, no VPN needed!)
fn search_bilibili_mv(client: &reqwest::blocking::Client, title: &str, artist: &str) -> Vec<MvCandidate> {
    let primary_artist = artist.split([',', '&', '/', '、']).next().unwrap_or(artist).trim();
    let q = format!("{title} {primary_artist} Official MV");
    let enc_q: String = url::form_urlencoded::byte_serialize(q.trim().as_bytes()).collect();
    let url = format!("https://api.bilibili.com/x/web-interface/search/type?search_type=video&keyword={enc_q}&page=1&page_size=8");

    let Ok(resp) = client
        .get(&url)
        .header("Referer", "https://www.bilibili.com/")
        .header("Cookie", "buvid3=SPINORA-NATIVE-MV-0001infoc")
        .send()
    else {
        return Vec::new();
    };
    if !resp.status().is_success() {
        return Vec::new();
    }
    let Ok(val) = resp.json::<serde_json::Value>() else {
        return Vec::new();
    };
    let Some(items) = val.pointer("/data/result").and_then(|v| v.as_array()) else {
        return Vec::new();
    };

    let mut ranked: Vec<(i32, String, String, String, String, u32)> = Vec::new();
    for item in items {
        let bvid = item.get("bvid").and_then(|v| v.as_str()).unwrap_or("").trim();
        if bvid.is_empty() {
            continue;
        }
        let raw_t = item.get("title").and_then(|v| v.as_str()).unwrap_or("");
        let clean_t = strip_html_tags(raw_t);
        let author = item.get("author").and_then(|v| v.as_str()).unwrap_or("");
        let dur_str = item.get("duration").and_then(|v| v.as_str()).unwrap_or("0:00");
        let dur_sec = parse_duration_mmss(dur_str);
        if dur_sec > 0 && (dur_sec < 60 || dur_sec > 660) {
            continue; // Filter out 15s clips & 2-hour compilations
        }
        let mut pic = item.get("pic").and_then(|v| v.as_str()).unwrap_or("").to_string();
        if pic.starts_with("//") {
            pic = format!("https:{pic}");
        }

        let sc = score_mv_title(title, artist, &clean_t, author, 25);
        if sc >= 55 {
            ranked.push((sc, bvid.to_string(), clean_t, author.to_string(), pic, dur_sec));
        }
    }
    ranked.sort_by(|a, b| b.0.cmp(&a.0));

    let mut out = Vec::new();
    for (sc, bvid, clean_t, author, pic, dur_sec) in ranked.into_iter().take(2) {
        let mut mp4_url = String::new();
        // Resolve CID + HTML5 high-quality progressive MP4 stream
        let view_url = format!("https://api.bilibili.com/x/web-interface/view?bvid={bvid}");
        if let Ok(v_resp) = client
            .get(&view_url)
            .header("Referer", "https://www.bilibili.com/")
            .send()
        {
            if let Ok(v_val) = v_resp.json::<serde_json::Value>() {
                let cid = v_val.pointer("/data/cid").and_then(|v| v.as_u64()).unwrap_or(0);
                if cid > 0 {
                    let play_url = format!(
                        "https://api.bilibili.com/x/player/playurl?bvid={bvid}&cid={cid}&qn=80&fnval=1&platform=html5&high_quality=1"
                    );
                    if let Ok(p_resp) = client
                        .get(&play_url)
                        .header("Referer", "https://www.bilibili.com/")
                        .send()
                    {
                        if let Ok(p_val) = p_resp.json::<serde_json::Value>() {
                            if let Some(u) = p_val.pointer("/data/durl/0/url").and_then(|v| v.as_str()) {
                                if u.starts_with("http") {
                                    mp4_url = u.to_string();
                                }
                            }
                        }
                    }
                }
            }
        }

        let embed_url = format!("https://player.bilibili.com/player.html?bvid={bvid}&high_quality=1&danmaku=0&autoplay=1");
        let is_mp4 = !mp4_url.is_empty();
        out.push(MvCandidate {
            source: "bilibili".to_string(),
            source_label: if is_mp4 { "Bilibili · 高清直链".to_string() } else { "Bilibili · 剧场播放".to_string() },
            title: clean_t,
            artist: author,
            stream_url: mp4_url,
            embed_url,
            stream_type: if is_mp4 { "mp4".to_string() } else { "web_embed".to_string() },
            poster_url: pic,
            video_id: bvid,
            duration_sec: dur_sec,
            quality_label: "1080P".to_string(),
            score: sc + if is_mp4 { 20 } else { 0 },
        });
    }
    out
}

/// Tier 3: YouTube Official Music Video / VEVO (Global 99% official HD/4K MV library when proxy is available)
fn search_youtube_mv(client: &reqwest::blocking::Client, title: &str, artist: &str) -> Vec<MvCandidate> {
    let primary_artist = artist.split([',', '&', '/', '、']).next().unwrap_or(artist).trim();
    let q = format!("{title} {primary_artist} official music video");
    let enc_q: String = url::form_urlencoded::byte_serialize(q.trim().as_bytes()).collect();
    let url = format!("https://www.youtube.com/results?search_query={enc_q}");

    let Ok(resp) = client
        .get(&url)
        .header("Accept-Language", "en-US,en;q=0.9")
        .send()
    else {
        return Vec::new();
    };
    if !resp.status().is_success() {
        return Vec::new();
    }
    let Ok(html) = resp.text() else {
        return Vec::new();
    };

    // Extract ytInitialData JSON payload from YouTube search HTML
    let marker = "var ytInitialData = ";
    let Some(start_idx) = html.find(marker) else {
        return Vec::new();
    };
    let tail = &html[start_idx + marker.len()..];
    let Some(end_idx) = tail.find(";</script>") else {
        return Vec::new();
    };
    let Ok(val) = serde_json::from_str::<serde_json::Value>(&tail[..end_idx]) else {
        return Vec::new();
    };

    let mut out = Vec::new();
    let mut seen_ids = HashSet::new();

    if let Some(sections) = val
        .pointer("/contents/twoColumnSearchResultsRenderer/primaryContents/sectionListRenderer/contents")
        .and_then(|v| v.as_array())
    {
        for sec in sections {
            let Some(items) = sec.pointer("/itemSectionRenderer/contents").and_then(|v| v.as_array()) else {
                continue;
            };
            for item in items {
                let Some(vr) = item.get("videoRenderer") else { continue };
                let vid = vr.get("videoId").and_then(|v| v.as_str()).unwrap_or("");
                if vid.len() != 11 || !seen_ids.insert(vid.to_string()) {
                    continue;
                }
                let v_title = vr
                    .pointer("/title/runs/0/text")
                    .and_then(|v| v.as_str())
                    .unwrap_or("");
                let owner = vr
                    .pointer("/ownerText/runs/0/text")
                    .and_then(|v| v.as_str())
                    .unwrap_or("");
                let len_txt = vr
                    .pointer("/lengthText/simpleText")
                    .and_then(|v| v.as_str())
                    .unwrap_or("");
                let dur_sec = parse_duration_mmss(len_txt);
                if dur_sec > 0 && (dur_sec < 65 || dur_sec > 660) {
                    continue;
                }

                let sc = score_mv_title(title, artist, v_title, owner, 50);
                if sc < 65 {
                    continue;
                }

                out.push(MvCandidate {
                    source: "youtube".to_string(),
                    source_label: "YouTube · Official HD".to_string(),
                    title: v_title.to_string(),
                    artist: owner.to_string(),
                    stream_url: format!("https://www.youtube.com/watch?v={vid}"),
                    embed_url: format!(
                        "https://www.youtube-nocookie.com/embed/{vid}?autoplay=1&rel=0&modestbranding=1&enablejsapi=1&playsinline=1"
                    ),
                    stream_type: "youtube_embed".to_string(),
                    poster_url: format!("https://i.ytimg.com/vi/{vid}/hqdefault.jpg"),
                    video_id: vid.to_string(),
                    duration_sec: dur_sec,
                    quality_label: "1080P/4K".to_string(),
                    score: sc,
                });
                if out.len() >= 3 {
                    break;
                }
            }
        }
    }

    out.sort_by(|a, b| b.score.cmp(&a.score));
    out
}

/// Tier 4: Apple iTunes Music Video official preview fallback (always valid official M4V)
fn search_itunes_mv(client: &reqwest::blocking::Client, title: &str, artist: &str) -> Vec<MvCandidate> {
    let primary_artist = artist.split([',', '&', '/', '、']).next().unwrap_or(artist).trim();
    let q = format!("{title} {primary_artist}");
    let enc_q: String = url::form_urlencoded::byte_serialize(q.trim().as_bytes()).collect();
    let url = format!("https://itunes.apple.com/search?term={enc_q}&country=us&entity=musicVideo&limit=4");

    let Ok(resp) = client.get(&url).send() else {
        return Vec::new();
    };
    if !resp.status().is_success() {
        return Vec::new();
    }
    let Ok(val) = resp.json::<serde_json::Value>() else {
        return Vec::new();
    };
    let Some(items) = val.get("results").and_then(|v| v.as_array()) else {
        return Vec::new();
    };

    let mut out = Vec::new();
    for item in items {
        let preview = item.get("previewUrl").and_then(|v| v.as_str()).unwrap_or("");
        if preview.is_empty() {
            continue;
        }
        let t = item.get("trackName").and_then(|v| v.as_str()).unwrap_or("");
        let a = item.get("artistName").and_then(|v| v.as_str()).unwrap_or("");
        let sc = score_mv_title(title, artist, t, a, -15); // Lower priority than full-length MVs!
        if sc < 40 {
            continue;
        }
        let poster = item.get("artworkUrl100").and_then(|v| v.as_str()).unwrap_or("").replace("100x100bb", "600x600bb");
        out.push(MvCandidate {
            source: "apple_preview".to_string(),
            source_label: "Apple Music · 官方预览".to_string(),
            title: t.to_string(),
            artist: a.to_string(),
            stream_url: preview.to_string(),
            embed_url: String::new(),
            stream_type: "mp4".to_string(),
            poster_url: poster,
            video_id: item.get("trackId").and_then(|v| v.as_u64()).unwrap_or(0).to_string(),
            duration_sec: 30,
            quality_label: "HD Preview".to_string(),
            score: sc,
        });
        break;
    }
    out
}

pub fn resolve_mv(raw_title: &str, raw_artist: &str, force_refresh: bool) -> MvResolveResult {
    let (title, artist) = crate::l1::lyrics::clean_track_metadata(raw_title, raw_artist);
    if title.is_empty() {
        return MvResolveResult {
            found: false,
            candidates: Vec::new(),
            diag_note: "empty_title".to_string(),
        };
    }

    let key = format!("{}|{}", norm(&title), norm(&artist));
    let now = now_unix_secs();
    let cache = MV_CACHE.get_or_init(|| Mutex::new(HashMap::new()));
    if !force_refresh {
        if let Ok(guard) = cache.lock() {
            if let Some(entry) = guard.get(&key) {
                let ttl = if entry.result.found { 3600 } else { 600 };
                if now.saturating_sub(entry.saved_unix_secs) < ttl {
                    return entry.result.clone();
                }
            }
        }
    }

    let Ok(client) = reqwest::blocking::Client::builder()
        .timeout(Duration::from_millis(5500))
        .user_agent("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36")
        .build()
    else {
        return MvResolveResult {
            found: false,
            candidates: Vec::new(),
            diag_note: "client_err".to_string(),
        };
    };

    // Fan out all 4 MV sources in parallel (NetEase + Bilibili + YouTube + iTunes preview)!
    let mut all_candidates: Vec<MvCandidate> = std::thread::scope(|s| {
        let h_ne = s.spawn(|| search_netease_mv(&client, &title, &artist));
        let h_bi = s.spawn(|| search_bilibili_mv(&client, &title, &artist));
        let h_yt = s.spawn(|| search_youtube_mv(&client, &title, &artist));
        let h_it = s.spawn(|| search_itunes_mv(&client, &title, &artist));

        let mut merged = Vec::new();
        if let Ok(v) = h_ne.join() { merged.extend(v); }
        if let Ok(v) = h_bi.join() { merged.extend(v); }
        if let Ok(v) = h_yt.join() { merged.extend(v); }
        if let Ok(v) = h_it.join() { merged.extend(v); }
        merged
    });

    all_candidates.sort_by(|a, b| b.score.cmp(&a.score));
    all_candidates.truncate(6);

    let res = MvResolveResult {
        found: !all_candidates.is_empty(),
        diag_note: if all_candidates.is_empty() {
            "no_mv_found".to_string()
        } else {
            format!("hits={}", all_candidates.len())
        },
        candidates: all_candidates,
    };

    if res.found {
        if let Ok(mut guard) = cache.lock() {
            if guard.len() > 200 {
                guard.clear();
            }
            guard.insert(key, CachedMvEntry { saved_unix_secs: now, result: res.clone() });
        }
    }

    res
}
