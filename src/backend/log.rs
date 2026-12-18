//! 运行日志：`%LOCALAPPDATA%\MiHome.NET\logs\mihome-yyyyMMdd.log`（按天追加、共享写、保留 7 天）。
//! 与桌面端的 Serilog 文件同目录，切换界面栈后用户仍能在同一处找到日志。

use super::util::{LocalTime, data_directory};
use std::fs::{self, OpenOptions};
use std::io::Write;
use std::path::PathBuf;
use std::sync::Mutex;

static GATE: Mutex<()> = Mutex::new(());

pub fn log_directory() -> PathBuf {
    data_directory().join("logs")
}

fn log_file_path(now: &LocalTime) -> PathBuf {
    log_directory().join(format!("mihome-{}.log", now.date_compact()))
}

fn append(level: &str, message: &str) {
    let _guard = GATE.lock().unwrap_or_else(|poisoned| poisoned.into_inner());
    let now = LocalTime::now();
    let dir = log_directory();
    if fs::create_dir_all(&dir).is_err() {
        return;
    }

    prune_old_logs(&dir);

    if let Ok(mut file) = OpenOptions::new()
        .create(true)
        .append(true)
        .open(log_file_path(&now))
    {
        let _ = writeln!(file, "{} [{level}] [desktop] {message}", now.timestamp());
    }
}

fn prune_old_logs(dir: &std::path::Path) {
    let Ok(entries) = fs::read_dir(dir) else {
        return;
    };

    let mut logs: Vec<(std::time::SystemTime, PathBuf)> = entries
        .filter_map(|entry| entry.ok())
        .filter(|entry| {
            let name = entry.file_name().to_string_lossy().to_string();
            name.starts_with("mihome-") && name.ends_with(".log")
        })
        .filter_map(|entry| {
            let modified = entry.metadata().ok()?.modified().ok()?;
            Some((modified, entry.path()))
        })
        .collect();

    logs.sort_by(|a, b| b.0.cmp(&a.0));
    for (_, path) in logs.into_iter().skip(7) {
        let _ = fs::remove_file(path);
    }
}

/// 写一行信息日志。
pub fn info(message: impl AsRef<str>) {
    append("INF", message.as_ref());
}

/// 写一行警告日志。
#[allow(dead_code)]
pub fn warn(message: impl AsRef<str>) {
    append("WRN", message.as_ref());
}

/// 写一行错误日志。
pub fn error(context: &str, detail: impl AsRef<str>) {
    append("ERR", &format!("{context}：{}", detail.as_ref()));
}

/// 读最近的日志文件（按修改时间倒序，最多 4 个），返回（文件名，内容）列表。
pub fn read_recent_logs(limit_bytes: usize) -> Vec<(String, String)> {
    let dir = log_directory();
    let Ok(entries) = fs::read_dir(&dir) else {
        return Vec::new();
    };

    let mut logs: Vec<(std::time::SystemTime, PathBuf)> = entries
        .filter_map(|entry| entry.ok())
        .filter_map(|entry| {
            let name = entry.file_name().to_string_lossy().to_string();
            if !name.ends_with(".log") {
                return None;
            }
            Some((entry.metadata().ok()?.modified().ok()?, entry.path()))
        })
        .collect();
    logs.sort_by(|a, b| b.0.cmp(&a.0));

    logs.into_iter()
        .take(4)
        .map(|(_, path)| {
            let name = path.file_name().map(|n| n.to_string_lossy().to_string()).unwrap_or_default();
            let content = fs::read(&path).unwrap_or_default();
            let start = content.len().saturating_sub(limit_bytes);
            let text = String::from_utf8_lossy(&content[start..]).to_string();
            (name, text)
        })
        .collect()
}
