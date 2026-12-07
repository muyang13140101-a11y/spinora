use serde::{Deserialize, Serialize};
use std::time::Duration;

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct WebDavResponse {
    pub ok: bool,
    pub status: u16,
    pub body: String,
}

pub fn webdav_request(
    method: &str,
    url: &str,
    username: &str,
    password: &str,
    body: Option<&str>,
) -> Result<WebDavResponse, String> {
    if !url.starts_with("https://") && !url.starts_with("http://") {
        return Err("仅支持 HTTP/HTTPS WebDAV 地址".to_string());
    }

    let client = reqwest::blocking::Client::builder()
        .timeout(Duration::from_secs(25))
        .build()
        .map_err(|e| format!("初始化网络客户端失败: {e}"))?;

    let req_method = reqwest::Method::from_bytes(method.trim().to_uppercase().as_bytes())
        .map_err(|_| "无效的 HTTP 方法".to_string())?;

    let mut req = client.request(req_method, url);
    if !username.trim().is_empty() || !password.is_empty() {
        req = req.basic_auth(username.trim(), Some(password));
    }
    if let Some(payload) = body {
        req = req
            .header("Content-Type", "application/json; charset=utf-8")
            .body(payload.to_string());
    }

    let resp = req.send().map_err(|e| format!("网盘请求失败: {e}"))?;
    let status = resp.status().as_u16();
    let ok = resp.status().is_success();
    let text = resp.text().unwrap_or_default();

    Ok(WebDavResponse {
        ok,
        status,
        body: text,
    })
}
