use crate::l0::logger::RotatingLogger;
use serde::Serialize;
use std::sync::{Arc, Mutex};
use std::thread;
use tiny_http::{Header, Response, Server};
use url::Url;

#[derive(Debug, Clone, Serialize, Default)]
pub struct OAuthCallbackResult {
    pub received: bool,
    pub code: Option<String>,
    pub error: Option<String>,
}

pub struct OAuthServer {
    latest: Arc<Mutex<OAuthCallbackResult>>,
}

impl OAuthServer {
    /// Start the local Spotify OAuth callback HTTP listener on `127.0.0.1:port` (default 8888).
    /// Fails gracefully if port is already bound without panicking.
    pub fn start(port: u16, logger: Arc<RotatingLogger>) -> Arc<Self> {
        let latest = Arc::new(Mutex::new(OAuthCallbackResult::default()));
        let latest_clone = latest.clone();
        let addr = format!("127.0.0.1:{port}");

        let _ = thread::Builder::new()
            .name("spinora-l1-oauth".to_string())
            .spawn(move || {
                let server = match Server::http(&addr) {
                    Ok(s) => {
                        logger.info("L1::OAuth", &format!("Spotify OAuth callback listener bound on {addr}"));
                        s
                    }
                    Err(e) => {
                        logger.warn("L1::OAuth", &format!("Failed to bind {addr}: {e}"));
                        return;
                    }
                };

                for request in server.incoming_requests() {
                    let url_str = format!("http://{addr}{}", request.url());
                    if let Ok(parsed) = Url::parse(&url_str) {
                        if parsed.path() == "/callback" {
                            let code = parsed
                                .query_pairs()
                                .find(|(k, _)| k == "code")
                                .map(|(_, v)| v.to_string());
                            let error = parsed
                                .query_pairs()
                                .find(|(k, _)| k == "error")
                                .map(|(_, v)| v.to_string());

                            if let Ok(mut guard) = latest_clone.lock() {
                                *guard = OAuthCallbackResult {
                                    received: true,
                                    code: code.clone(),
                                    error: error.clone(),
                                };
                            }

                            let html = r#"<!DOCTYPE html><html><head><meta charset="utf-8"><title>Spotify 授权成功</title><style>body{background:#0d0f15;color:#fff;font-family:sans-serif;display:flex;align-items:center;justify-content:center;height:100vh;margin:0;}.card{background:rgba(255,255,255,0.08);border:1px solid rgba(255,255,255,0.15);padding:40px;border-radius:24px;text-align:center;}h1{color:#1DB954;}</style></head><body><div class="card"><h1>🎉 Spotify 授权成功！</h1><p>已成功接收授权令牌，您现在可以关闭此标签页返回 Spinora。</p></div><script>setTimeout(()=>window.close(),2500);</script></body></html>"#;
                            let header = Header::from_bytes(&b"Content-Type"[..], &b"text/html; charset=utf-8"[..]).unwrap();
                            let _ = request.respond(Response::from_string(html).with_header(header));
                            continue;
                        }
                    }
                    let _ = request.respond(Response::from_string("Not Found").with_status_code(404));
                }
            });

        Arc::new(Self { latest })
    }

    pub fn take_result(&self) -> OAuthCallbackResult {
        if let Ok(mut guard) = self.latest.lock() {
            let res = guard.clone();
            if res.received {
                *guard = OAuthCallbackResult::default();
            }
            return res;
        }
        OAuthCallbackResult::default()
    }
}
