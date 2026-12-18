//! 应用内通知中心：保存最近的通知记录（最多 200 条，新的在前），
//! 落在 `%LOCALAPPDATA%\MiHome.NET\notifications.json`，供导航角标与「通知」页使用。

use super::log;
use super::util::{LocalTime, data_directory, unix_millis};
use serde::{Deserialize, Serialize};
use std::fs;
use std::path::PathBuf;
use std::sync::Mutex;

pub const CATEGORY_TRANSFER: &str = "transfer";
pub const CATEGORY_DEVICE: &str = "device";
pub const CATEGORY_SYSTEM: &str = "system";

const MAX_ENTRIES: usize = 200;

#[derive(Clone, Debug, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct NotificationEntry {
    #[serde(default)]
    pub id: String,
    /// Unix 毫秒时间戳。
    #[serde(default)]
    pub time: i64,
    #[serde(default = "default_category")]
    pub category: String,
    #[serde(default)]
    pub title: String,
    #[serde(default)]
    pub body: String,
    #[serde(default)]
    pub is_read: bool,
}

fn default_category() -> String {
    CATEGORY_SYSTEM.into()
}

impl NotificationEntry {
    pub fn glyph(&self) -> &'static str {
        match self.category.as_str() {
            CATEGORY_TRANSFER => "\u{E895}",
            CATEGORY_DEVICE => "\u{E975}",
            _ => "\u{E7E7}",
        }
    }

    pub fn category_text(&self) -> &'static str {
        match self.category.as_str() {
            CATEGORY_TRANSFER => "互传",
            CATEGORY_DEVICE => "设备",
            _ => "系统",
        }
    }

    /// 时间文案：当天只显示时刻，更早的带上日期。
    pub fn time_text(&self) -> String {
        let local = unix_millis_to_local(self.time);
        local.short_text(&LocalTime::now())
    }
}

/// 把 Unix 毫秒时间戳按本地时区展开（经 `FileTimeToLocalFileTime` + `FileTimeToSystemTime`）。
fn unix_millis_to_local(millis: i64) -> LocalTime {
    use windows::Win32::Foundation::FILETIME;
    use windows::Win32::Storage::FileSystem::FileTimeToLocalFileTime;
    use windows::Win32::System::Time::FileTimeToSystemTime;
    // 1601-01-01 到 1970-01-01 之间的 100ns 间隔
    const EPOCH_DIFF: i64 = 116_444_736_000_000_000;
    let ticks = millis.saturating_mul(10_000).saturating_add(EPOCH_DIFF) as u64;
    let file_time = FILETIME {
        dwLowDateTime: (ticks & 0xFFFF_FFFF) as u32,
        dwHighDateTime: (ticks >> 32) as u32,
    };
    unsafe {
        let mut local = FILETIME::default();
        if FileTimeToLocalFileTime(&file_time, &mut local).is_err() {
            return LocalTime::default();
        }
        let mut st = windows::Win32::Foundation::SYSTEMTIME::default();
        if FileTimeToSystemTime(&local, &mut st).is_err() {
            return LocalTime::default();
        }
        LocalTime {
            year: st.wYear,
            month: st.wMonth,
            day: st.wDay,
            hour: st.wHour,
            minute: st.wMinute,
            second: st.wSecond,
            millis: st.wMilliseconds,
        }
    }
}

pub struct NotificationCenter {
    entries: Mutex<Vec<NotificationEntry>>,
    path: PathBuf,
}

impl NotificationCenter {
    pub fn load() -> Self {
        let path = data_directory().join("notifications.json");
        let mut entries = Vec::new();
        if let Ok(text) = fs::read_to_string(&path) {
            if let Ok(mut loaded) = serde_json::from_str::<Vec<NotificationEntry>>(&text) {
                loaded.sort_by(|a, b| b.time.cmp(&a.time));
                loaded.truncate(MAX_ENTRIES);
                for mut entry in loaded {
                    if entry.id.is_empty() {
                        entry.id = new_id();
                    }
                    entries.push(entry);
                }
            } else {
                log::warn(format!("读取通知记录失败：{}", path.display()));
            }
        }
        Self {
            entries: Mutex::new(entries),
            path,
        }
    }

    pub fn entries(&self) -> Vec<NotificationEntry> {
        self.entries.lock().unwrap_or_else(|p| p.into_inner()).clone()
    }

    pub fn unread_count(&self) -> usize {
        self.entries
            .lock()
            .unwrap_or_else(|p| p.into_inner())
            .iter()
            .filter(|entry| !entry.is_read)
            .count()
    }

    /// 追加一条通知记录。
    pub fn add(&self, category: &str, title: &str, body: &str) {
        let title = title.trim();
        if title.is_empty() {
            return;
        }
        {
            let mut entries = self.entries.lock().unwrap_or_else(|p| p.into_inner());
            entries.insert(
                0,
                NotificationEntry {
                    id: new_id(),
                    time: unix_millis(),
                    category: category.to_string(),
                    title: title.to_string(),
                    body: body.trim().to_string(),
                    is_read: false,
                },
            );
            entries.truncate(MAX_ENTRIES);
        }
        self.save();
    }

    pub fn mark_read(&self, id: &str) {
        {
            let mut entries = self.entries.lock().unwrap_or_else(|p| p.into_inner());
            let mut changed = false;
            for entry in entries.iter_mut() {
                if entry.id == id && !entry.is_read {
                    entry.is_read = true;
                    changed = true;
                }
            }
            if !changed {
                return;
            }
        }
        self.save();
    }

    pub fn mark_all_read(&self) {
        {
            let mut entries = self.entries.lock().unwrap_or_else(|p| p.into_inner());
            let mut changed = false;
            for entry in entries.iter_mut() {
                if !entry.is_read {
                    entry.is_read = true;
                    changed = true;
                }
            }
            if !changed {
                return;
            }
        }
        self.save();
    }

    pub fn clear(&self) {
        {
            let mut entries = self.entries.lock().unwrap_or_else(|p| p.into_inner());
            if entries.is_empty() {
                return;
            }
            entries.clear();
        }
        self.save();
    }

    fn save(&self) {
        let entries = self.entries();
        let json = serde_json::to_string_pretty(&entries).unwrap_or_else(|_| "[]".into());
        if let Some(parent) = self.path.parent() {
            let _ = fs::create_dir_all(parent);
        }
        let temp = self.path.with_extension("json.tmp");
        if fs::write(&temp, json).is_ok() {
            let _ = fs::rename(&temp, &self.path);
        }
    }
}

fn new_id() -> String {
    // 12 位十六进制标识（时间戳低 32 位 + 进程内计数）
    use std::sync::atomic::{AtomicU32, Ordering};
    static COUNTER: AtomicU32 = AtomicU32::new(1);
    let now = unix_millis() as u64;
    let seq = COUNTER.fetch_add(1, Ordering::Relaxed) as u64;
    let value = ((now & 0xFFFF_FFFF) << 16) ^ (seq & 0xFFFF) ^ ((now >> 16) & 0xFFFF_0000);
    format!("{:012x}", value & 0xFFFF_FFFF_FFFF)
}
