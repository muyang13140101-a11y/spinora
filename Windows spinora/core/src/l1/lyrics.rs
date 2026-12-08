use base64::Engine as _;
use serde::{Deserialize, Serialize};
use sha2::{Digest, Sha256};
use std::collections::HashMap;
use std::fs;
use std::path::PathBuf;
use std::sync::{Mutex, OnceLock};
use std::time::Duration;

use super::pronounce;

#[derive(Debug, Clone, Serialize, Deserialize, PartialEq)]
pub struct LyricLine {
    pub time_ms: i64,
    pub text: String,
    #[serde(default)]
    pub translation: String,
    #[serde(default)]
    pub pronunciation: String,
    #[serde(default)]
    pub pron_lang: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct LyricsFetchResult {
    pub found: bool,
    pub lrc: String,
    pub plain: String,
    pub source: String,
    #[serde(default)]
    pub is_machine_translated: bool,
    pub lines: Vec<LyricLine>,
}

static LYRICS_CACHE: OnceLock<Mutex<HashMap<String, LyricsFetchResult>>> = OnceLock::new();

fn lyrics_cache() -> &'static Mutex<HashMap<String, LyricsFetchResult>> {
    LYRICS_CACHE.get_or_init(|| Mutex::new(HashMap::new()))
}

/// Clean noisy track/artist suffixes (1:1 port of v3 lyricsService.js cleanTrackMetadata).
pub fn clean_track_metadata(raw_title: &str, raw_artist: &str) -> (String, String) {
    let mut title = raw_title
        .trim_end_matches(" - 网易云音乐")
        .trim_end_matches(" - QQ音乐")
        .trim_end_matches(" - 酷狗音乐")
        .trim_end_matches(" - 酷我音乐")
        .trim_end_matches(" - Spotify")
        .trim()
        .to_string();
    let mut artist = raw_artist.trim().to_string();

    // If artist is empty and title has " - ", split them
    if artist.is_empty() && title.contains(" - ") {
        let mut sp = title.splitn(2, " - ");
        let p1 = sp.next().unwrap_or("").trim().to_string();
        let p2 = sp.next().unwrap_or("").trim().to_string();
        if !p1.is_empty() && !p2.is_empty() {
            title = p1;
            artist = p2;
        }
    }

    // Repeatedly strip noisy parenthetical suffixes like (feat. ...) (2023 Remaster) [Official Video]
    let noisy_parens = [
        "feat", "ft.", "with ", "remaster", "live", "deluxe", "version", "edition",
        "mono", "stereo", "bonus", "ost", "soundtrack", "radio edit", "acoustic",
        "remix", "official", "explicit", "clean", "from ", "伴奏", "现场", "版",
    ];
    loop {
        let mut changed = false;
        for (open, close) in [('(', ')'), ('[', ']'), ('（', '）'), ('【', '】')] {
            if let Some(start) = title.find(open) {
                if let Some(end_rel) = title[start..].find(close) {
                    let end = start + end_rel + close.len_utf8();
                    let inside = title[start..end].to_lowercase();
                    if noisy_parens.iter().any(|k| inside.contains(k)) {
                        title = format!("{}{}", title[..start].trim_end(), title[end..].trim_start())
                            .trim()
                            .to_string();
                        changed = true;
                        break;
                    }
                }
            }
        }
        if !changed {
            break;
        }
    }

    // Strip inline " feat. ..." / " ft. ..." outside parentheses
    let lower_t = title.to_lowercase();
    for marker in [" feat. ", " feat ", " ft. ", " ft "] {
        if let Some(idx) = lower_t.find(marker) {
            if idx > 1 {
                title = title[..idx].trim().to_string();
                break;
            }
        }
    }

    // Strip trailing " - Remastered..." or " - Radio Edit" / " - From ..."
    if let Some(dash_idx) = title.find(" - ") {
        let tail = title[dash_idx + 3..].to_lowercase();
        let noisy_tail = [
            "remaster", "mix", "live", "mono", "stereo", "version", "edition",
            "single", "radio edit", "acoustic", "instrumental", "from ", "deluxe",
        ];
        if noisy_tail.iter().any(|k| tail.contains(k)) {
            title = title[..dash_idx].trim().to_string();
        }
    }

    // Keep primary artist name
    for sep in ['/', ',', '、', '&', '·'] {
        if let Some((first, _)) = artist.split_once(sep) {
            let trimmed = first.trim();
            if !trimmed.is_empty() {
                artist = trimmed.to_string();
                break;
            }
        }
    }

    (title, artist)
}

fn strip_enhanced_word_tags(text: &str) -> String {
    if !text.contains('<') {
        return text.to_string();
    }
    let mut out = String::with_capacity(text.len());
    let mut rest = text;
    while let Some(open) = rest.find('<') {
        out.push_str(&rest[..open]);
        let after = &rest[open + 1..];
        if let Some(close) = after.find('>') {
            let inner = &after[..close];
            if parse_lrc_tag_ms(inner).is_some() {
                rest = &after[close + 1..];
                continue;
            }
        }
        out.push('<');
        rest = after;
    }
    out.push_str(rest);
    out
}

/// Parse standard & enhanced LRC timestamps (`[mm:ss.xx]`, `[mm:ss.xxx]`, `[mm:ss:xx]`, `[mm:ss]`)
/// and `[offset:+/-ms]` into sorted lines, stripping UTF-8 BOM and inline word-sync `<mm:ss.xx>` tags.
pub fn parse_lrc(lrc_raw: &str) -> Vec<LyricLine> {
    let mut lines = Vec::new();
    let mut offset_ms: i64 = 0;
    let stripped_raw = lrc_raw.trim_start_matches('\u{FEFF}');
    for raw_line in stripped_raw.lines() {
        let mut rest = raw_line.trim().trim_start_matches('\u{FEFF}');
        let lower = rest.to_lowercase();
        if lower.starts_with("[offset:") && lower.ends_with(']') {
            if let Ok(v) = lower["[offset:".len()..lower.len() - 1].trim().parse::<i64>() {
                offset_ms = v;
            }
            continue;
        }
        let mut timestamps = Vec::new();

        while rest.starts_with('[') {
            let Some(close_idx) = rest.find(']') else { break };
            let tag = &rest[1..close_idx];
            if let Some(ms) = parse_lrc_tag_ms(tag) {
                timestamps.push((ms - offset_ms).max(0));
                rest = rest[close_idx + 1..].trim_start();
            } else {
                break;
            }
        }

        let cleaned_owned = strip_enhanced_word_tags(rest);
        let clean_text = cleaned_owned.trim();
        if timestamps.is_empty() || clean_text.is_empty() {
            continue;
        }
        for ts in timestamps {
            lines.push(LyricLine {
                time_ms: ts,
                text: clean_text.to_string(),
                translation: String::new(),
                pronunciation: String::new(),
                pron_lang: String::new(),
            });
        }
    }

    lines.sort_by_key(|l| l.time_ms);
    lines
}

fn plain_to_synthetic_lines(plain_raw: &str) -> Vec<LyricLine> {
    plain_raw
        .trim_start_matches('\u{FEFF}')
        .lines()
        .map(|l| l.trim())
        .filter(|l| !l.is_empty() && !l.starts_with('['))
        .enumerate()
        .map(|(idx, txt)| LyricLine {
            time_ms: (idx as i64) * 4000,
            text: txt.to_string(),
            translation: String::new(),
            pronunciation: String::new(),
            pron_lang: String::new(),
        })
        .collect()
}

fn parse_lrc_tag_ms(tag: &str) -> Option<i64> {
    let (min_str, sec_part) = tag.split_once(':')?;
    let mins: i64 = min_str.trim().parse().ok()?;
    let (sec_str, frac_ms) = if let Some((s, frac)) = sec_part.split_once('.').or_else(|| sec_part.split_once(':')) {
        let frac_trimmed = frac.trim();
        let ms = match frac_trimmed.len() {
            0 => 0,
            1 => frac_trimmed.parse::<i64>().ok()? * 100,
            2 => frac_trimmed.parse::<i64>().ok()? * 10,
            _ => frac_trimmed[..3].parse::<i64>().ok()?,
        };
        (s.trim(), ms)
    } else {
        (sec_part.trim(), 0)
    };
    let secs: i64 = sec_str.parse().ok()?;
    Some(mins * 60_000 + secs * 1_000 + frac_ms)
}

fn is_credit_only_line(s: &str) -> bool {
    let t = s.trim();
    if t.is_empty() {
        return true;
    }
    const PREFIXES: &[&str] = &[
        "作词", "作曲", "编曲", "制作人", "混音", "母带", "录音", "监制", "出品",
        "吉他", "贝斯", "和声", "OP:", "SP:", "Lyricist", "Composer", "Arranger", "Producer",
    ];
    PREFIXES.iter().any(|p| {
        t.len() >= p.len()
            && t.to_lowercase().starts_with(&p.to_lowercase())
            && (t.contains(':') || t.contains('：'))
    })
}

fn substantive_line_count(lines: &[LyricLine]) -> usize {
    lines.iter().filter(|l| !is_credit_only_line(&l.text)).count()
}

fn normalize_match_key(s: &str) -> String {
    let simp = crate::l1::t2s::to_simplified_chinese(s).to_lowercase();
    simp.chars()
        .filter(|c| c.is_alphanumeric() || ('\u{4E00}'..='\u{9FFF}').contains(c) || ('\u{3040}'..='\u{30FF}').contains(c) || ('\u{AC00}'..='\u{D7AF}').contains(c))
        .collect()
}

fn has_version_variant_tag(raw_title: &str) -> Option<&'static str> {
    let lower = raw_title.to_lowercase();
    for tag in ["live", "remix", "acoustic", "instrumental", "karaoke", "cover", "sped up", "slowed", "伴奏", "现场", "翻唱"] {
        if lower.contains(tag) {
            return Some(tag);
        }
    }
    None
}

/// Returns (is_acceptable, match_bonus):
/// Rejects candidates whose title does not match or whose duration deviates too far from the target song.
fn evaluate_metadata_match(
    query_title_raw: &str,
    query_title: &str,
    query_artist: &str,
    query_album: &str,
    query_dur_ms: i64,
    cand_title: &str,
    cand_artist: &str,
    cand_album: &str,
    cand_dur_ms: i64,
) -> (bool, i32) {
    let qt = normalize_match_key(query_title);
    let (clean_ct, _) = clean_track_metadata(cand_title, cand_artist);
    let ct = normalize_match_key(&clean_ct);
    let ct_raw = normalize_match_key(cand_title);
    if qt.is_empty() || (ct.is_empty() && ct_raw.is_empty()) {
        return (false, 0);
    }

    let title_exact = ct == qt || ct_raw == qt;
    let title_close = !title_exact && (
        (qt.len() >= 3 && (ct.starts_with(&qt) || qt.starts_with(&ct)))
        || (ct.len() >= 4 && qt.len() >= 4 && (ct.contains(&qt) || qt.contains(&ct)))
    );
    if !title_exact && !title_close {
        return (false, 0);
    }

    let qa = normalize_match_key(query_artist);
    let ca = normalize_match_key(cand_artist);
    let mut bonus = if title_exact { 500 } else { 260 };

    if !qa.is_empty() && !qa.contains("未知") {
        if !ca.is_empty() && (ca == qa || ca.contains(&qa) || qa.contains(&ca)) {
            bonus += 350;
        } else if !title_exact {
            return (false, 0);
        }
    }

    // Penalize unwanted live/remix/cover variants when query does not ask for them
    if let Some(cand_tag) = has_version_variant_tag(cand_title) {
        if has_version_variant_tag(query_title_raw) != Some(cand_tag) {
            bonus -= 420;
        }
    }

    // Duration matching (critical for songs with Radio Edit / Single / EP / Album versions)
    if query_dur_ms > 10_000 && cand_dur_ms > 10_000 {
        let diff_s = (cand_dur_ms - query_dur_ms).abs() / 1000;
        if diff_s > 35 {
            return (false, 0);
        }
        bonus += match diff_s {
            0..=3 => 280,
            4..=6 => 150,
            7..=12 => 0,
            13..=20 => -220,
            _ => -420,
        };
    }

    // Album match bonus
    let q_alb = normalize_match_key(query_album);
    let c_alb = normalize_match_key(cand_album);
    if !q_alb.is_empty() && !c_alb.is_empty() && (c_alb == q_alb || c_alb.contains(&q_alb) || q_alb.contains(&c_alb)) {
        bonus += 180;
    }

    (true, bonus)
}

fn result_quality_score(res: &LyricsFetchResult, match_bonus: i32) -> i32 {
    let sub = substantive_line_count(&res.lines).min(45) as i32;
    let has_synced = !res.lrc.trim().is_empty() && res.lrc.contains('[');
    let has_trans = res.lines.iter().any(|l| !l.translation.trim().is_empty());
    match_bonus + sub * 4 + if has_synced { 140 } else { 0 } + if has_trans { 35 } else { 0 }
}

fn pick_better_scored(
    current: Option<(i32, LyricsFetchResult)>,
    candidate: Option<(i32, LyricsFetchResult)>,
) -> Option<(i32, LyricsFetchResult)> {
    match (current, candidate) {
        (None, c) => c,
        (a, None) => a,
        (Some(a), Some(b)) => if b.0 > a.0 { Some(b) } else { Some(a) },
    }
}

fn align_secondary_track(lines: &mut [LyricLine], sec_raw: &str, is_translation: bool) {
    if sec_raw.trim().is_empty() || lines.is_empty() {
        return;
    }
    let sec_lines = parse_lrc(sec_raw);
    if sec_lines.is_empty() {
        return;
    }
    for line in lines.iter_mut() {
        if is_credit_only_line(&line.text) {
            continue;
        }
        let mut best_idx = None;
        let mut best_diff = 480i64;
        for (idx, s) in sec_lines.iter().enumerate() {
            let diff = (s.time_ms - line.time_ms).abs();
            if diff < best_diff {
                best_diff = diff;
                best_idx = Some(idx);
            }
        }
        if let Some(idx) = best_idx {
            let val = sec_lines[idx].text.trim();
            if !val.is_empty() && val != "//" {
                if is_translation {
                    if line.translation.is_empty() {
                        line.translation = val.to_string();
                    }
                } else if line.pronunciation.is_empty() {
                    line.pronunciation = val.to_string();
                }
            }
        }
    }
}

fn try_netease(
    client: &reqwest::blocking::Client,
    enc_q: &str,
    raw_title: &str,
    title_hint: &str,
    artist_hint: &str,
    album_hint: &str,
    duration_ms: i64,
) -> Option<(i32, LyricsFetchResult)> {
    let ne_search = format!("https://music.163.com/api/cloudsearch/pc?s={enc_q}&type=1&limit=8");
    let resp = client.get(&ne_search).header("Referer", "https://music.163.com/").send().ok()?;
    let val = resp.json::<serde_json::Value>().ok()?;
    let songs = val.pointer("/result/songs")?.as_array()?;
    let mut best: Option<(i32, LyricsFetchResult)> = None;

    for song in songs.iter().take(6) {
        let Some(id) = song.get("id").and_then(|i| i.as_u64()) else { continue };
        let cand_title = song.get("name").and_then(|v| v.as_str()).unwrap_or("");
        let cand_artist = song
            .get("ar")
            .and_then(|v| v.as_array())
            .map(|arr| {
                arr.iter()
                    .filter_map(|a| a.get("name").and_then(|n| n.as_str()))
                    .collect::<Vec<_>>()
                    .join(" ")
            })
            .unwrap_or_default();
        let cand_album = song.pointer("/al/name").and_then(|v| v.as_str()).unwrap_or("");
        let cand_dur_ms = song.get("dt").and_then(|v| v.as_i64()).unwrap_or(0);
        let (ok_match, match_bonus) = evaluate_metadata_match(
            raw_title, title_hint, artist_hint, album_hint, duration_ms,
            cand_title, &cand_artist, cand_album, cand_dur_ms,
        );
        if !ok_match {
            continue;
        }

        let lyr_url = format!("https://music.163.com/api/song/lyric?id={id}&lv=1&kv=1&rv=1&tv=-1");
        let Ok(lresp) = client.get(&lyr_url).header("Referer", "https://music.163.com/").send() else { continue };
        let Ok(lval) = lresp.json::<serde_json::Value>() else { continue };
        let lrc = lval.pointer("/lrc/lyric").and_then(|s| s.as_str()).unwrap_or("");
        if lrc.trim().is_empty() {
            continue;
        }
        let mut lines = parse_lrc(lrc);
        let synced = !lines.is_empty();
        if !synced {
            lines = plain_to_synthetic_lines(lrc);
        }
        if lines.is_empty() {
            continue;
        }
        let tlyric = lval.pointer("/tlyric/lyric").and_then(|s| s.as_str()).unwrap_or("");
        let romalrc = lval.pointer("/romalrc/lyric").and_then(|s| s.as_str()).unwrap_or("");
        align_secondary_track(&mut lines, tlyric, true);
        align_secondary_track(&mut lines, romalrc, false);

        let sub_cnt = substantive_line_count(&lines);
        let cand = LyricsFetchResult {
            found: true,
            lrc: if synced { lrc.to_string() } else { String::new() },
            plain: lrc.to_string(),
            source: "netease".to_string(),
            is_machine_translated: false,
            lines,
        };
        let score = result_quality_score(&cand, match_bonus);
        best = pick_better_scored(best, Some((score, cand)));
        if synced && sub_cnt >= 14 && match_bonus >= 1050 {
            return best;
        }
    }
    best
}

fn try_kugou(
    client: &reqwest::blocking::Client,
    enc_q: &str,
    raw_title: &str,
    title_hint: &str,
    artist_hint: &str,
    album_hint: &str,
    duration_ms: i64,
) -> Option<(i32, LyricsFetchResult)> {
    let kg_search = format!("http://mobilecdn.kugou.com/api/v3/search/song?format=json&keyword={enc_q}&page=1&pagesize=6");
    let resp = client.get(&kg_search).send().ok()?;
    let val = resp.json::<serde_json::Value>().ok()?;
    let infos = val.pointer("/data/info")?.as_array()?;
    let mut best: Option<(i32, LyricsFetchResult)> = None;

    for info in infos.iter().take(5) {
        let Some(hash) = info.get("hash").and_then(|v| v.as_str()) else { continue };
        let cand_title = info.get("songname").and_then(|v| v.as_str()).unwrap_or("");
        let cand_artist = info.get("singername").and_then(|v| v.as_str()).unwrap_or("");
        let cand_album = info.get("album_name").and_then(|v| v.as_str()).unwrap_or("");
        let cand_dur_ms = info.get("duration").and_then(|v| v.as_i64()).unwrap_or(0) * 1000;
        let (ok_match, match_bonus) = evaluate_metadata_match(
            raw_title, title_hint, artist_hint, album_hint, duration_ms,
            cand_title, cand_artist, cand_album, cand_dur_ms,
        );
        if !ok_match {
            continue;
        }

        let dur_param = if duration_ms > 10_000 { duration_ms.to_string() } else { String::new() };
        let cand_url = format!("http://krcs.kugou.com/search?ver=1&man=yes&client=mobi&keyword=&duration={dur_param}&hash={hash}");
        let Ok(cresp) = client.get(&cand_url).send() else { continue };
        let Ok(cval) = cresp.json::<serde_json::Value>() else { continue };
        let Some(cand_obj) = cval.pointer("/candidates").and_then(|v| v.as_array()).and_then(|a| a.first()) else { continue };
        let cid = cand_obj.get("id").and_then(|v| v.as_str()).unwrap_or("");
        let key = cand_obj.get("accesskey").and_then(|v| v.as_str()).unwrap_or("");
        if cid.is_empty() || key.is_empty() {
            continue;
        }
        let dl_url = format!("http://krcs.kugou.com/download?ver=1&client=mobi&fmt=lrc&charset=utf8&id={cid}&accesskey={key}");
        let Ok(dresp) = client.get(&dl_url).send() else { continue };
        let Ok(dval) = dresp.json::<serde_json::Value>() else { continue };
        let Some(b64) = dval.get("content").and_then(|v| v.as_str()) else { continue };
        let Ok(bytes) = base64::engine::general_purpose::STANDARD.decode(b64.trim()) else { continue };
        let lrc = String::from_utf8_lossy(&bytes).to_string();
        let lines = parse_lrc(&lrc);
        if lines.is_empty() {
            continue;
        }
        let sub_cnt = substantive_line_count(&lines);
        let cand = LyricsFetchResult {
            found: true,
            lrc: lrc.clone(),
            plain: lrc,
            source: "kugou".to_string(),
            is_machine_translated: false,
            lines,
        };
        let score = result_quality_score(&cand, match_bonus);
        best = pick_better_scored(best, Some((score, cand)));
        if sub_cnt >= 14 && match_bonus >= 1050 {
            return best;
        }
    }
    best
}

fn try_lrclib(
    client: &reqwest::blocking::Client,
    enc_title: &str,
    enc_artist: &str,
    enc_album: &str,
    enc_q: &str,
    raw_title: &str,
    title_hint: &str,
    artist_hint: &str,
    album_hint: &str,
    duration_ms: i64,
) -> Option<(i32, LyricsFetchResult)> {
    let mut lrc_urls = Vec::new();
    if !artist_hint.is_empty() && !artist_hint.contains("未知") {
        let mut get_url = format!("https://lrclib.net/api/get?track_name={enc_title}&artist_name={enc_artist}");
        if !enc_album.is_empty() {
            get_url.push_str(&format!("&album_name={enc_album}"));
        }
        if duration_ms > 10_000 {
            get_url.push_str(&format!("&duration={}", duration_ms / 1000));
        }
        lrc_urls.push(get_url);
    }
    lrc_urls.push(format!("https://lrclib.net/api/search?q={enc_q}"));
    let mut best: Option<(i32, LyricsFetchResult)> = None;

    for u in lrc_urls {
        let Ok(resp) = client.get(&u).send() else { continue };
        if !resp.status().is_success() {
            continue;
        }
        let Ok(val) = resp.json::<serde_json::Value>() else { continue };
        let items: Vec<&serde_json::Value> = if let Some(arr) = val.as_array() {
            arr.iter().take(8).collect()
        } else {
            vec![&val]
        };

        for item in items {
            let item_title = item.get("trackName").and_then(|s| s.as_str()).unwrap_or("");
            let item_artist = item.get("artistName").and_then(|s| s.as_str()).unwrap_or("");
            let item_album = item.get("albumName").and_then(|s| s.as_str()).unwrap_or("");
            let item_dur_ms = item.get("duration").and_then(|v| v.as_f64()).map(|s| (s * 1000.0) as i64).unwrap_or(0);
            let (ok_match, match_bonus) = evaluate_metadata_match(
                raw_title, title_hint, artist_hint, album_hint, duration_ms,
                item_title, item_artist, item_album, item_dur_ms,
            );
            if !ok_match {
                continue;
            }

            let synced = item.get("syncedLyrics").and_then(|s| s.as_str()).unwrap_or("");
            let plain = item.get("plainLyrics").and_then(|s| s.as_str()).unwrap_or("");
            if synced.is_empty() && plain.is_empty() {
                continue;
            }
            let mut lines = parse_lrc(synced);
            let has_synced = !lines.is_empty();
            if !has_synced && !plain.is_empty() {
                lines = plain_to_synthetic_lines(plain);
            }
            if lines.is_empty() {
                continue;
            }
            let sub_cnt = substantive_line_count(&lines);
            let cand = LyricsFetchResult {
                found: true,
                lrc: if has_synced { synced.to_string() } else { String::new() },
                plain: plain.to_string(),
                source: "lrclib".to_string(),
                is_machine_translated: false,
                lines,
            };
            let score = result_quality_score(&cand, match_bonus);
            best = pick_better_scored(best, Some((score, cand)));
            if has_synced && sub_cnt >= 14 && match_bonus >= 1050 {
                return best;
            }
        }
    }
    best
}

fn lyrics_disk_cache_path(cache_key: &str) -> Option<PathBuf> {
    let base = dirs_next::data_local_dir()?;
    let mut hasher = Sha256::new();
    hasher.update(cache_key.as_bytes());
    let hex = format!("{:x}", hasher.finalize());
    Some(base.join("Spinora").join("lyrics_cache_v2").join(format!("{hex}.json")))
}

fn load_disk_cached_lyrics(cache_key: &str) -> Option<LyricsFetchResult> {
    let path = lyrics_disk_cache_path(cache_key)?;
    let raw = fs::read_to_string(path).ok()?;
    serde_json::from_str::<LyricsFetchResult>(&raw).ok()
}

fn save_disk_cached_lyrics(cache_key: &str, res: &LyricsFetchResult) {
    if !res.found || res.lines.is_empty() {
        return;
    }
    if let Some(path) = lyrics_disk_cache_path(cache_key) {
        if let Some(parent) = path.parent() {
            let _ = fs::create_dir_all(parent);
        }
        if let Ok(json) = serde_json::to_string(res) {
            let _ = fs::write(path, json);
        }
    }
}

fn cross_enrich_from_netease(primary: &mut LyricsFetchResult, netease: &LyricsFetchResult) {
    let need_trans = primary.lines.iter().filter(|l| !l.translation.is_empty()).count() < 2;
    let need_pron = primary.lines.iter().filter(|l| !l.pronunciation.is_empty()).count() < 2;
    if !need_trans && !need_pron {
        return;
    }
    for line in primary.lines.iter_mut() {
        if is_credit_only_line(&line.text) {
            continue;
        }
        let mut best_idx = None;
        let mut best_diff = 550i64;
        for (idx, nl) in netease.lines.iter().enumerate() {
            let diff = (nl.time_ms - line.time_ms).abs();
            if diff < best_diff {
                best_diff = diff;
                best_idx = Some(idx);
            }
        }
        if let Some(idx) = best_idx {
            let nl = &netease.lines[idx];
            if need_trans && line.translation.is_empty() && !nl.translation.is_empty() {
                line.translation = nl.translation.clone();
            }
            if need_pron && line.pronunciation.is_empty() && !nl.pronunciation.is_empty() {
                line.pronunciation = nl.pronunciation.clone();
            }
        }
    }
}

fn translate_chunk_google(client: &reqwest::blocking::Client, texts: &[String]) -> Option<Vec<String>> {
    if texts.is_empty() {
        return Some(Vec::new());
    }
    let joined = texts.join("\n");
    let enc: String = url::form_urlencoded::byte_serialize(joined.as_bytes()).collect();
    let url = format!("https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl=zh-CN&dt=t&q={enc}");
    let resp = client.get(&url).send().ok()?;
    if !resp.status().is_success() {
        return None;
    }
    let val = resp.json::<serde_json::Value>().ok()?;
    let outer = val.as_array()?.first()?.as_array()?;
    let mut full = String::new();
    for seg in outer {
        if let Some(piece) = seg.as_array().and_then(|a| a.first()).and_then(|v| v.as_str()) {
            full.push_str(piece);
        }
    }
    let split: Vec<String> = full.lines().map(|s| s.trim().to_string()).collect();
    if split.len() == texts.len() {
        Some(split)
    } else {
        None
    }
}

fn fill_machine_translations(client: &reqwest::blocking::Client, res: &mut LyricsFetchResult) {
    let sub_indices: Vec<usize> = res
        .lines
        .iter()
        .enumerate()
        .filter(|(_, l)| !is_credit_only_line(&l.text) && l.translation.trim().is_empty())
        .map(|(i, _)| i)
        .collect();
    let total_sub = substantive_line_count(&res.lines);
    if total_sub == 0 || sub_indices.len() * 2 <= total_sub {
        return;
    }

    let cjk_lines = res
        .lines
        .iter()
        .filter(|l| {
            let has_han = l.text.chars().any(|c| ('\u{4E00}'..='\u{9FFF}').contains(&c));
            let has_kana = l.text.chars().any(|c| ('\u{3040}'..='\u{30FF}').contains(&c));
            has_han && !has_kana
        })
        .count();
    if cjk_lines * 3 >= total_sub * 2 {
        return;
    }

    let mut translated_any = false;
    for chunk in sub_indices.chunks(22) {
        let batch: Vec<String> = chunk.iter().map(|&idx| res.lines[idx].text.clone()).collect();
        if let Some(out) = translate_chunk_google(client, &batch) {
            for (&idx, tr) in chunk.iter().zip(out.into_iter()) {
                if !tr.is_empty() && tr != res.lines[idx].text {
                    res.lines[idx].translation = tr;
                    translated_any = true;
                }
            }
        }
    }
    if translated_any {
        res.is_machine_translated = true;
    }
}

fn enrich_pronunciations(res: &mut LyricsFetchResult) {
    let all_texts: Vec<String> = res.lines.iter().map(|l| l.text.clone()).collect();
    let song_is_cantonese = pronounce::detect_cantonese_song(&all_texts);

    for line in res.lines.iter_mut() {
        if is_credit_only_line(&line.text) {
            continue;
        }
        let lang = pronounce::detect_line_lang(&line.text, song_is_cantonese);
        line.pron_lang = lang.to_string();
        if line.pronunciation.trim().is_empty() {
            line.pronunciation = pronounce::generate_pronunciation(&line.text, lang);
        }
    }
}

pub fn fetch_lyrics_native(raw_title: &str, raw_artist: &str) -> Result<LyricsFetchResult, String> {
    fetch_lyrics_native_v2(raw_title, raw_artist, "", 0, true)
}

/// Multi-source lyrics fetcher with duration & album verification, NetEase tlyric/romalrc extraction,
/// optional online machine translation fallback (with disk cache), and multi-language pronunciation enrichment.
pub fn fetch_lyrics_native_v2(
    raw_title: &str,
    raw_artist: &str,
    raw_album: &str,
    duration_ms: i64,
    allow_machine_translate: bool,
) -> Result<LyricsFetchResult, String> {
    let (title, artist) = clean_track_metadata(raw_title, raw_artist);
    let album = raw_album.trim().to_string();
    if title.is_empty() {
        return Ok(LyricsFetchResult {
            found: false,
            lrc: String::new(),
            plain: String::new(),
            source: "none".to_string(),
            is_machine_translated: false,
            lines: Vec::new(),
        });
    }

    let dur_bucket = if duration_ms > 10_000 { duration_ms / 2000 } else { 0 };
    let cache_key = format!(
        "{}|{}|{}|{}|{}",
        title.to_lowercase(),
        artist.to_lowercase(),
        album.to_lowercase(),
        dur_bucket,
        if allow_machine_translate { 1 } else { 0 }
    );
    if let Ok(guard) = lyrics_cache().lock() {
        if let Some(cached) = guard.get(&cache_key) {
            return Ok(cached.clone());
        }
    }
    if let Some(disk_cached) = load_disk_cached_lyrics(&cache_key) {
        if let Ok(mut guard) = lyrics_cache().lock() {
            guard.insert(cache_key, disk_cached.clone());
        }
        return Ok(disk_cached);
    }

    let client = reqwest::blocking::Client::builder()
        .timeout(Duration::from_millis(3600))
        .user_agent("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Spinora/4.2")
        .build()
        .map_err(|e| e.to_string())?;

    let q_full = if artist.is_empty() || artist.contains("未知") {
        title.clone()
    } else {
        format!("{title} {artist}")
    };
    let enc_title: String = url::form_urlencoded::byte_serialize(title.as_bytes()).collect();
    let enc_artist: String = url::form_urlencoded::byte_serialize(artist.as_bytes()).collect();
    let enc_album: String = url::form_urlencoded::byte_serialize(album.as_bytes()).collect();
    let enc_q: String = url::form_urlencoded::byte_serialize(q_full.as_bytes()).collect();

    let has_cjk = q_full.chars().any(|c| ('\u{4E00}'..='\u{9FFF}').contains(&c) || ('\u{3040}'..='\u{30FF}').contains(&c));

    let is_complete = |r: &Option<(i32, LyricsFetchResult)>| -> bool {
        r.as_ref().is_some_and(|(sc, x)| *sc >= 1150 && !x.lrc.is_empty() && substantive_line_count(&x.lines) >= 10)
    };

    let mut best: Option<(i32, LyricsFetchResult)> = None;
    let mut netease_cand: Option<(i32, LyricsFetchResult)>;

    if has_cjk {
        netease_cand = try_netease(&client, &enc_q, raw_title, &title, &artist, &album, duration_ms);
        best = pick_better_scored(best, netease_cand.clone());
        if !is_complete(&best) {
            best = pick_better_scored(best, try_kugou(&client, &enc_q, raw_title, &title, &artist, &album, duration_ms));
        }
        if !is_complete(&best) {
            best = pick_better_scored(best, try_lrclib(&client, &enc_title, &enc_artist, &enc_album, &enc_q, raw_title, &title, &artist, &album, duration_ms));
        }
        if !is_complete(&best) {
            let simp_title = crate::l1::t2s::to_simplified_chinese(&title);
            let simp_artist = crate::l1::t2s::to_simplified_chinese(&artist);
            if simp_title != title || simp_artist != artist {
                let sq = if simp_artist.is_empty() { simp_title.clone() } else { format!("{simp_title} {simp_artist}") };
                let enc_sq: String = url::form_urlencoded::byte_serialize(sq.as_bytes()).collect();
                let ne_simp = try_netease(&client, &enc_sq, raw_title, &simp_title, &simp_artist, &album, duration_ms);
                if netease_cand.is_none() {
                    netease_cand = ne_simp.clone();
                }
                best = pick_better_scored(best, ne_simp);
                if !is_complete(&best) {
                    best = pick_better_scored(best, try_kugou(&client, &enc_sq, raw_title, &simp_title, &simp_artist, &album, duration_ms));
                }
            }
        }
    } else {
        best = pick_better_scored(best, try_lrclib(&client, &enc_title, &enc_artist, &enc_album, &enc_q, raw_title, &title, &artist, &album, duration_ms));
        netease_cand = try_netease(&client, &enc_q, raw_title, &title, &artist, &album, duration_ms);
        best = pick_better_scored(best, netease_cand.clone());
        if !is_complete(&best) {
            best = pick_better_scored(best, try_kugou(&client, &enc_q, raw_title, &title, &artist, &album, duration_ms));
        }
    }

    if let Some((_, mut found_res)) = best {
        if let Some((_, ne_res)) = netease_cand.as_ref() {
            if found_res.source != "netease" {
                cross_enrich_from_netease(&mut found_res, ne_res);
            }
        }
        if allow_machine_translate {
            fill_machine_translations(&client, &mut found_res);
        }
        enrich_pronunciations(&mut found_res);
        save_disk_cached_lyrics(&cache_key, &found_res);
        if let Ok(mut guard) = lyrics_cache().lock() {
            guard.insert(cache_key, found_res.clone());
        }
        return Ok(found_res);
    }

    // 4. Lyrics.ovh fallback
    if !artist.is_empty() && !title.is_empty() {
        let ovh_url = format!("https://api.lyrics.ovh/v1/{enc_artist}/{enc_title}");
        if let Ok(resp) = client.get(&ovh_url).send() {
            if resp.status().is_success() {
                if let Ok(val) = resp.json::<serde_json::Value>() {
                    let plain = val.get("lyrics").and_then(|s| s.as_str()).unwrap_or("");
                    let lines = plain_to_synthetic_lines(plain);
                    if !lines.is_empty() {
                        let mut r = LyricsFetchResult {
                            found: true,
                            lrc: String::new(),
                            plain: plain.to_string(),
                            source: "lyricsovh".to_string(),
                            is_machine_translated: false,
                            lines,
                        };
                        if allow_machine_translate {
                            fill_machine_translations(&client, &mut r);
                        }
                        enrich_pronunciations(&mut r);
                        save_disk_cached_lyrics(&cache_key, &r);
                        if let Ok(mut guard) = lyrics_cache().lock() {
                            guard.insert(cache_key, r.clone());
                        }
                        return Ok(r);
                    }
                }
            }
        }
    }

    Ok(LyricsFetchResult {
        found: false,
        lrc: String::new(),
        plain: String::new(),
        source: "none".to_string(),
        is_machine_translated: false,
        lines: Vec::new(),
    })
}
