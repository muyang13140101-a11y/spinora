#[path = "t2s_table.rs"]
mod t2s_table;

/// Convert Traditional Chinese characters in `text` to Simplified Chinese using
/// binary search over the sorted static OpenCC table (preserving English, Japanese,
/// Korean, and punctuation untouched).
pub fn to_simplified_chinese(text: &str) -> String {
    if text.is_empty() {
        return String::new();
    }
    let has_cjk = text.chars().any(|c| ('\u{3400}'..='\u{9FBF}').contains(&c));
    if !has_cjk {
        return text.to_string();
    }

    let mut out = String::with_capacity(text.len());
    for ch in text.chars() {
        match t2s_table::T2S_TABLE.binary_search_by_key(&ch, |&(k, _)| k) {
            Ok(idx) => out.push(t2s_table::T2S_TABLE[idx].1),
            Err(_) => out.push(ch),
        }
    }
    out
}
