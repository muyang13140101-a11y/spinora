use serde::{Deserialize, Serialize};
use sha2::{Digest, Sha256};
use std::fs::File;
use std::io::{Read, Write};
use std::os::windows::process::CommandExt;
use std::process::Command;
use std::time::{Duration, SystemTime, UNIX_EPOCH};

const GITHUB_RELEASES_API: &str =
    "https://api.github.com/repos/muyang13140101-a11y/spinora/releases/latest";

const VERSION_MANIFEST_URLS: [&str; 2] = [
    "https://ghfast.top/https://raw.githubusercontent.com/muyang13140101-a11y/spinora/main/spinora-website/public/version.json",
    "https://raw.githubusercontent.com/muyang13140101-a11y/spinora/main/spinora-website/public/version.json",
];

#[derive(Debug, Deserialize, Serialize, Clone)]
#[serde(rename_all = "camelCase")]
pub struct RemoteVersionInfo {
    pub version: String,
    pub notes: Option<String>,
    pub download_url: String,
    pub sha256: Option<String>,
}

#[derive(Debug, Serialize, Clone)]
#[serde(rename_all = "camelCase")]
pub struct UpdateCheckResult {
    pub current_version: String,
    pub latest_version: String,
    pub has_update: bool,
    pub notes: String,
    pub download_url: String,
    pub sha256: String,
}

fn parse_semver(v: &str) -> (u32, u32, u32) {
    let clean = v.trim().trim_start_matches(['v', 'V']);
    let core = clean.split('-').next().unwrap_or(clean);
    let mut parts = core.split('.').map(|s| s.parse::<u32>().unwrap_or(0));
    (
        parts.next().unwrap_or(0),
        parts.next().unwrap_or(0),
        parts.next().unwrap_or(0),
    )
}

pub fn check_for_updates() -> Result<UpdateCheckResult, String> {
    let current_version = env!("CARGO_PKG_VERSION").to_string();
    let client = reqwest::blocking::Client::builder()
        .connect_timeout(Duration::from_secs(6))
        .timeout(Duration::from_secs(10))
        .user_agent(format!("AuraDisc/{current_version}"))
        .build()
        .map_err(|e| format!("初始化网络客户端失败: {e}"))?;

    // Primary: GitHub Releases latest API for muyang13140101-a11y/spinora
    if let Ok(resp) = client
        .get(GITHUB_RELEASES_API)
        .header("Accept", "application/vnd.github+json")
        .send()
        .and_then(|r| r.error_for_status())
        && let Ok(val) = resp.json::<serde_json::Value>()
        && let Some(tag) = val.get("tag_name").and_then(|v| v.as_str())
    {
        let latest = tag.trim().trim_start_matches(['v', 'V']).to_string();
        let notes = val
            .get("body")
            .and_then(|v| v.as_str())
            .unwrap_or_default()
            .to_string();
        let mut download_url = String::new();
        if let Some(assets) = val.get("assets").and_then(|v| v.as_array()) {
            for asset in assets {
                let name = asset.get("name").and_then(|v| v.as_str()).unwrap_or_default();
                let url = asset
                    .get("browser_download_url")
                    .and_then(|v| v.as_str())
                    .unwrap_or_default();
                if name.ends_with(".zip") && download_url.is_empty() {
                    download_url = url.to_string();
                } else if name.ends_with(".exe") {
                    download_url = url.to_string();
                    break;
                }
            }
        }
        let has_update = parse_semver(&latest) > parse_semver(&current_version);
        return Ok(UpdateCheckResult {
            current_version,
            latest_version: latest,
            has_update,
            notes,
            download_url,
            sha256: String::new(),
        });
    }

    let ts = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_secs())
        .unwrap_or(0);

    let mut last_err = "检查更新失败".to_string();
    let mut manifest: Option<RemoteVersionInfo> = None;

    for base_url in VERSION_MANIFEST_URLS {
        let url = format!("{base_url}?t={ts}");
        match client.get(&url).send().and_then(|r| r.error_for_status()) {
            Ok(resp) => match resp.json::<RemoteVersionInfo>() {
                Ok(m) => {
                    manifest = Some(m);
                    break;
                }
                Err(e) => last_err = format!("解析版本信息失败: {e}"),
            },
            Err(e) => last_err = format!("检查更新失败: {e}"),
        }
    }

    let m = manifest.ok_or(last_err)?;
    let has_update = parse_semver(&m.version) > parse_semver(&current_version);
    Ok(UpdateCheckResult {
        current_version,
        latest_version: m.version,
        has_update,
        notes: m.notes.unwrap_or_default(),
        download_url: m.download_url,
        sha256: m.sha256.unwrap_or_default(),
    })
}

fn build_download_candidates(download_url: &str, version: &str) -> Vec<String> {
    let mut list = Vec::new();
    let clean_v = version.trim().trim_start_matches(['v', 'V']);
    let gh_url = if !clean_v.is_empty() {
        format!("https://github.com/muyang13140101-a11y/spinora/releases/download/v{clean_v}/SpinoraNative_Win64.zip")
    } else {
        download_url.to_string()
    };
    if !download_url.is_empty() && !download_url.contains("cdn.jsdelivr.net") {
        list.push(download_url.to_string());
    }
    list.push(format!("https://ghfast.top/{gh_url}"));
    list.push(format!("https://gh-proxy.com/{gh_url}"));
    list.push(format!("https://ghproxy.net/{gh_url}"));
    if !list.contains(&gh_url) {
        list.push(gh_url);
    }
    list
}

pub fn download_and_launch_installer(
    download_url: &str,
    version: &str,
    expected_sha256: &str,
) -> Result<String, String> {
    let client = reqwest::blocking::Client::builder()
        .connect_timeout(Duration::from_secs(10))
        .timeout(Duration::from_secs(120))
        .user_agent("SpinoraNative/4.0.0")
        .build()
        .map_err(|e| format!("网络客户端初始化失败: {e}"))?;

    let target_path = std::env::temp_dir().join("Spinora_Update_Setup.exe");
    let candidates = build_download_candidates(download_url, version);
    let mut downloaded = false;
    let mut last_err = "下载更新失败".to_string();

    for url in candidates {
        match client.get(&url).send().and_then(|r| r.error_for_status()) {
            Ok(mut resp) => {
                let mut file = match File::create(&target_path) {
                    Ok(f) => f,
                    Err(e) => {
                        last_err = format!("创建临时安装文件失败: {e}");
                        continue;
                    }
                };
                let mut hasher = Sha256::new();
                let mut buf = [0u8; 65536];
                let mut ok = true;
                loop {
                    match resp.read(&mut buf) {
                        Ok(0) => break,
                        Ok(n) => {
                            if file.write_all(&buf[..n]).is_err() {
                                ok = false;
                                break;
                            }
                            hasher.update(&buf[..n]);
                        }
                        Err(e) => {
                            last_err = format!("下载流中断: {e}");
                            ok = false;
                            break;
                        }
                    }
                }
                if ok {
                    let actual_hash = format!("{:X}", hasher.finalize());
                    let exp = expected_sha256.trim().to_uppercase();
                    if !exp.is_empty() && actual_hash != exp {
                        last_err = format!("SHA256 校验不匹配 (expected={exp}, actual={actual_hash})");
                        continue;
                    }
                    downloaded = true;
                    break;
                }
            }
            Err(e) => last_err = format!("下载源不可用 ({url}): {e}"),
        }
    }

    if !downloaded {
        return Err(last_err);
    }

    Command::new(&target_path)
        .creation_flags(0x00000008) // DETACHED_PROCESS
        .spawn()
        .map_err(|e| format!("启动安装程序失败: {e}"))?;

    Ok(target_path.display().to_string())
}
