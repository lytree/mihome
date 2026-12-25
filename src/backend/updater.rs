//! GitHub Releases 版本检测：只读 `releases/latest` 的 JSON；不抛异常，失败以 `error` 字段返回。

use super::log;
use serde::Serialize;
use std::sync::Arc;
use std::time::Duration;

const LATEST_RELEASE_URL: &str = "https://api.github.com/repos/lytree/mihome/releases/latest";

/// 当前程序版本。
pub const CURRENT_VERSION: &str = env!("CARGO_PKG_VERSION");

#[derive(Clone, Debug, Default, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct UpdateCheckResult {
    pub current_version: String,
    pub latest_version: String,
    pub has_update: bool,
    pub release_url: Option<String>,
    pub notes: Option<String>,
    pub error: Option<String>,
}

/// 把 `v1.2.3-rc.1` 这样的 tag 收敛成可比较的版本段。
pub fn normalize_version(tag: &str) -> String {
    let text = tag.trim();
    let text = text.strip_prefix('v').or_else(|| text.strip_prefix('V')).unwrap_or(text);
    let mut end = 0;
    let bytes = text.as_bytes();
    let mut dots = 0;
    while end < bytes.len() {
        let ch = bytes[end];
        if ch.is_ascii_digit() {
            end += 1;
            continue;
        }
        if ch == b'.' && dots < 2 && end + 1 < bytes.len() && bytes[end + 1].is_ascii_digit() {
            dots += 1;
            end += 1;
            continue;
        }
        break;
    }
    if end == 0 || !bytes[0].is_ascii_digit() {
        return String::new();
    }
    text[..end].to_string()
}

fn parse_version(value: &str) -> (u32, u32, u32) {
    let mut parts = value.split('.');
    let major = parts.next().and_then(|s| s.parse().ok()).unwrap_or(0);
    let minor = parts.next().and_then(|s| s.parse().ok()).unwrap_or(0);
    let patch = parts.next().and_then(|s| s.parse().ok()).unwrap_or(0);
    (major, minor, patch)
}

/// 远端版本是否高于当前版本。
pub fn is_newer(latest: &str, current: &str) -> bool {
    parse_version(latest) > parse_version(current)
}

/// 检查是否有新版本（同步阻塞，最多 12 秒；调用方放到后台线程）。
pub fn check() -> UpdateCheckResult {
    let current = CURRENT_VERSION.to_string();
    match fetch_latest(&current) {
        Ok(result) => result,
        Err(error) => failed(current, error),
    }
}

fn failed(current: String, error: String) -> UpdateCheckResult {
    UpdateCheckResult {
        latest_version: current.clone(),
        current_version: current,
        error: Some(error),
        ..Default::default()
    }
}

fn fetch_latest(current: &str) -> Result<UpdateCheckResult, String> {
    // ureq 2 的 native-tls 特性不会自动生效，必须显式把连接器交给 Agent，否则 HTTPS 请求会报
    // “Unknown Scheme: cannot make HTTPS request because no TLS backend is configured”。
    let tls = ureq::native_tls::TlsConnector::new()
        .map_err(|error| format!("初始化 TLS 失败：{error}"))?;
    let agent = ureq::AgentBuilder::new()
        .timeout(Duration::from_secs(12))
        .user_agent(&format!("MiHome.Desktop/{current}"))
        .tls_connector(Arc::new(tls))
        .build();

    let response = agent
        .get(LATEST_RELEASE_URL)
        .set("Accept", "application/vnd.github+json")
        .call();

    let response = match response {
        Ok(response) => response,
        Err(ureq::Error::Status(code, _)) => return Err(format!("GitHub 返回 HTTP {code}")),
        Err(error) => {
            let text = error.to_string();
            if text.contains("timed out") || text.contains("timeout") {
                return Err("检查超时".into());
            }
            return Err(text);
        }
    };

    let text = response.into_string().map_err(|error| error.to_string())?;
    let root: serde_json::Value =
        serde_json::from_str(&text).map_err(|error| format!("解析响应失败：{error}"))?;

    if root.get("draft").and_then(|value| value.as_bool()).unwrap_or(false) {
        return Err("最新 Release 仍是草稿".into());
    }

    let tag = root.get("tag_name").and_then(|v| v.as_str()).unwrap_or_default();
    let latest = normalize_version(tag);
    if latest.is_empty() {
        return Err("Release 里没有可识别的版本号".into());
    }

    let release_url = root.get("html_url").and_then(|v| v.as_str()).map(str::to_string);
    let notes = root.get("body").and_then(|v| v.as_str()).map(trim_notes);
    let has_update = is_newer(&latest, current);
    log::info(format!("更新检查：当前 {current}，最新 {latest}，有更新={has_update}"));

    Ok(UpdateCheckResult {
        current_version: current.to_string(),
        latest_version: latest,
        has_update,
        release_url,
        notes,
        error: None,
    })
}

fn trim_notes(notes: &str) -> String {
    let text = notes.trim();
    if text.chars().count() <= 400 {
        text.to_string()
    } else {
        let mut result: String = text.chars().take(400).collect();
        result.push('…');
        result
    }
}

/// 打开 Release 页面。
pub fn open_release_page(url: Option<&str>) -> bool {
    let Some(url) = url.filter(|value| !value.trim().is_empty()) else {
        return false;
    };
    super::platform::shell_open(url, "").is_ok()
}
