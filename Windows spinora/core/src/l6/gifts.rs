use serde::{Deserialize, Serialize};
use std::time::Duration;

const GIFTS_API_BASE: &str = "https://spinora.pages.dev/api/gifts";

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct EchoPayload {
    pub gift_id: String,
    pub message: String,
    pub reply_email: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct SealGiftPayload {
    pub title: String,
    pub artist: String,
    pub note: String,
    pub sender_name: String,
    pub sender_email: String,
}

fn http_client() -> Result<reqwest::blocking::Client, String> {
    reqwest::blocking::Client::builder()
        .timeout(Duration::from_secs(12))
        .user_agent("SpinoraNative/4.0.0")
        .build()
        .map_err(|e| e.to_string())
}

pub fn fetch_random_gift() -> Result<serde_json::Value, String> {
    let client = http_client()?;
    let resp = client
        .get(format!("{GIFTS_API_BASE}?mode=random"))
        .send()
        .map_err(|e| format!("请求礼物盒失败: {e}"))?;
    resp.json::<serde_json::Value>()
        .map_err(|e| format!("解析礼物盒响应失败: {e}"))
}

pub fn lookup_gift(id: &str) -> Result<serde_json::Value, String> {
    let clean = id.trim().trim_start_matches('#');
    if clean.is_empty() {
        return Err("请输入礼物编号".to_string());
    }
    let client = http_client()?;
    let enc: String = url::form_urlencoded::byte_serialize(clean.as_bytes()).collect();
    let resp = client
        .get(format!("{GIFTS_API_BASE}?id={enc}"))
        .send()
        .map_err(|e| format!("查询礼物盒失败: {e}"))?;
    resp.json::<serde_json::Value>()
        .map_err(|e| format!("解析礼物盒响应失败: {e}"))
}

pub fn send_echo(payload: &EchoPayload) -> Result<serde_json::Value, String> {
    if payload.message.trim().is_empty() {
        return Err("回响内容不能为空".to_string());
    }
    let client = http_client()?;
    let body = serde_json::json!({
        "action": "echo",
        "id": payload.gift_id.trim(),
        "message": payload.message.trim(),
        "replyEmail": payload.reply_email.trim(),
    });
    let resp = client
        .post(GIFTS_API_BASE)
        .json(&body)
        .send()
        .map_err(|e| format!("发送回响失败: {e}"))?;
    let status = resp.status();
    let val = resp
        .json::<serde_json::Value>()
        .unwrap_or_else(|_| serde_json::json!({ "ok": status.is_success() }));
    Ok(val)
}

pub fn seal_gift(payload: &SealGiftPayload) -> Result<serde_json::Value, String> {
    if payload.title.trim().is_empty() {
        return Err("歌曲名不能为空".to_string());
    }
    let client = http_client()?;
    let body = serde_json::json!({
        "action": "create",
        "title": payload.title.trim(),
        "artist": payload.artist.trim(),
        "note": payload.note.trim(),
        "senderName": payload.sender_name.trim(),
        "senderEmail": payload.sender_email.trim(),
    });
    let resp = client
        .post(GIFTS_API_BASE)
        .json(&body)
        .send()
        .map_err(|e| format!("封存礼物失败: {e}"))?;
    resp.json::<serde_json::Value>()
        .map_err(|e| format!("解析封存响应失败: {e}"))
}
