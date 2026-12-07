use base64::Engine as _;
use serde::{Deserialize, Serialize};
use std::collections::HashMap;
use std::sync::{Mutex, OnceLock};
use std::time::Duration;

#[derive(Debug, Clone, Serialize, Deserialize, PartialEq)]
pub struct LyricLine {
    pub time_ms: i64,
    pub text: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct LyricsFetchResult {
    pub found: bool,
    pub lrc: String,
    pub plain: String,
    pub source: String,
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

/// Returns (is_acceptable, match_bonus):
/// Rejects candidates whose title does not match the target song (prevents showing lyrics of a different song!).
fn evaluate_metadata_match(
    query_title: &str,
    query_artist: &str,
    cand_title: &str,
    cand_artist: &str,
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
            // Neither title is exact nor artist matches -> reject to avoid wrong-song lyrics!
            return (false, 0);
        }
    }

    (true, bonus)
}

fn result_quality_score(res: &LyricsFetchResult, match_bonus: i32) -> i32 {
    let sub = substantive_line_count(&res.lines).min(45) as i32;
    let has_synced = !res.lrc.trim().is_empty() && res.lrc.contains('[');
    match_bonus + sub * 4 + if has_synced { 140 } else { 0 }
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

fn try_netease(
    client: &reqwest::blocking::Client,
    enc_q: &str,
    title_hint: &str,
    artist_hint: &str,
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
        let (ok_match, match_bonus) = evaluate_metadata_match(title_hint, artist_hint, cand_title, &cand_artist);
        if !ok_match {
            continue;
        }

        let lyr_url = format!("https://music.163.com/api/song/lyric?id={id}&lv=1&kv=1&tv=-1");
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
        let sub_cnt = substantive_line_count(&lines);
        let cand = LyricsFetchResult {
            found: true,
            lrc: if synced { lrc.to_string() } else { String::new() },
            plain: lrc.to_string(),
            source: "netease".to_string(),
            lines,
        };
        let score = result_quality_score(&cand, match_bonus);
        best = pick_better_scored(best, Some((score, cand)));
        if synced && sub_cnt >= 14 && match_bonus >= 800 {
            return best;
        }
    }
    best
}

fn try_kugou(
    client: &reqwest::blocking::Client,
    enc_q: &str,
    title_hint: &str,
    artist_hint: &str,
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
        let (ok_match, match_bonus) = evaluate_metadata_match(title_hint, artist_hint, cand_title, cand_artist);
        if !ok_match {
            continue;
        }

        let cand_url = format!("http://krcs.kugou.com/search?ver=1&man=yes&client=mobi&keyword=&duration=&hash={hash}");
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
            lines,
        };
        let score = result_quality_score(&cand, match_bonus);
        best = pick_better_scored(best, Some((score, cand)));
        if sub_cnt >= 14 && match_bonus >= 800 {
            return best;
        }
    }
    best
}

fn try_lrclib(
    client: &reqwest::blocking::Client,
    enc_title: &str,
    enc_artist: &str,
    enc_q: &str,
    title_hint: &str,
    artist_hint: &str,
) -> Option<(i32, LyricsFetchResult)> {
    // Only query with BOTH title + artist (never bare track_name without artist!)
    let mut lrc_urls = Vec::new();
    if !artist_hint.is_empty() && !artist_hint.contains("未知") {
        lrc_urls.push(format!("https://lrclib.net/api/get?track_name={enc_title}&artist_name={enc_artist}"));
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
            let (ok_match, match_bonus) = evaluate_metadata_match(title_hint, artist_hint, item_title, item_artist);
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
                lines,
            };
            let score = result_quality_score(&cand, match_bonus);
            best = pick_better_scored(best, Some((score, cand)));
            if has_synced && sub_cnt >= 14 && match_bonus >= 800 {
                return best;
            }
        }
    }
    best
}

/// Native multi-source zero-latency lyrics fetcher with in-memory caching, strict title+artist
/// verification (preventing wrong-song mismatches), completeness scoring, and CJK fallback.
pub fn fetch_lyrics_native(raw_title: &str, raw_artist: &str) -> Result<LyricsFetchResult, String> {
    let (title, artist) = clean_track_metadata(raw_title, raw_artist);
    if title.is_empty() {
        return Ok(LyricsFetchResult {
            found: false,
            lrc: String::new(),
            plain: String::new(),
            source: "none".to_string(),
            lines: Vec::new(),
        });
    }

    let cache_key = format!("{}|{}", title.to_lowercase(), artist.to_lowercase());
    if let Ok(guard) = lyrics_cache().lock() {
        if let Some(cached) = guard.get(&cache_key) {
            return Ok(cached.clone());
        }
    }

    let client = reqwest::blocking::Client::builder()
        .timeout(Duration::from_millis(3200))
        .user_agent("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Spinora/4.0")
        .build()
        .map_err(|e| e.to_string())?;

    let q_full = if artist.is_empty() || artist.contains("未知") {
        title.clone()
    } else {
        format!("{title} {artist}")
    };
    let enc_title: String = url::form_urlencoded::byte_serialize(title.as_bytes()).collect();
    let enc_artist: String = url::form_urlencoded::byte_serialize(artist.as_bytes()).collect();
    let enc_q: String = url::form_urlencoded::byte_serialize(q_full.as_bytes()).collect();

    let has_cjk = q_full.chars().any(|c| ('\u{4E00}'..='\u{9FFF}').contains(&c) || ('\u{3040}'..='\u{30FF}').contains(&c));

    let is_complete = |r: &Option<(i32, LyricsFetchResult)>| -> bool {
        r.as_ref().is_some_and(|(sc, x)| *sc >= 900 && !x.lrc.is_empty() && substantive_line_count(&x.lines) >= 10)
    };

    let mut best: Option<(i32, LyricsFetchResult)> = None;
    if has_cjk {
        best = pick_better_scored(best, try_netease(&client, &enc_q, &title, &artist));
        if !is_complete(&best) {
            best = pick_better_scored(best, try_kugou(&client, &enc_q, &title, &artist));
        }
        if !is_complete(&best) {
            best = pick_better_scored(best, try_lrclib(&client, &enc_title, &enc_artist, &enc_q, &title, &artist));
        }
        // Traditional -> Simplified Chinese fallback query if original CJK title/artist yielded incomplete lyrics
        if !is_complete(&best) {
            let simp_title = crate::l1::t2s::to_simplified_chinese(&title);
            let simp_artist = crate::l1::t2s::to_simplified_chinese(&artist);
            if simp_title != title || simp_artist != artist {
                let sq = if simp_artist.is_empty() { simp_title.clone() } else { format!("{simp_title} {simp_artist}") };
                let enc_sq: String = url::form_urlencoded::byte_serialize(sq.as_bytes()).collect();
                best = pick_better_scored(best, try_netease(&client, &enc_sq, &simp_title, &simp_artist));
                if !is_complete(&best) {
                    best = pick_better_scored(best, try_kugou(&client, &enc_sq, &simp_title, &simp_artist));
                }
            }
        }
    } else {
        best = pick_better_scored(best, try_lrclib(&client, &enc_title, &enc_artist, &enc_q, &title, &artist));
        if !is_complete(&best) {
            best = pick_better_scored(best, try_netease(&client, &enc_q, &title, &artist));
        }
        if !is_complete(&best) {
            best = pick_better_scored(best, try_kugou(&client, &enc_q, &title, &artist));
        }
    }

    if let Some((_, found_res)) = best {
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
                        let r = LyricsFetchResult {
                            found: true,
                            lrc: String::new(),
                            plain: plain.to_string(),
                            source: "lyricsovh".to_string(),
                            lines,
                        };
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
        lines: Vec::new(),
    })
}
