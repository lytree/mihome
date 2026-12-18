//! 公共工具：数据目录、本地时间（经 Win32 `GetLocalTime`，不依赖 chrono）、
//! JSON 宽容读取（与桌面端 `JsonHelpers` 同一套语义）。

use serde_json::Value;
use std::path::{Path, PathBuf};

/// 统一数据目录：`%LOCALAPPDATA%\MiHome.NET`（与桌面端设置/通知/日志共用同一份）。
pub fn data_directory() -> PathBuf {
    if let Ok(local) = std::env::var("LOCALAPPDATA") {
        if !local.is_empty() {
            return Path::new(&local).join("MiHome.NET");
        }
    }

    std::env::current_exe()
        .ok()
        .and_then(|path| path.parent().map(|parent| parent.to_path_buf()))
        .unwrap_or_else(|| PathBuf::from("."))
        .join("MiHome.NET")
}

/// 用户目录（`USERPROFILE`）。
pub fn user_profile() -> PathBuf {
    std::env::var("USERPROFILE")
        .ok()
        .filter(|value| !value.is_empty())
        .map(PathBuf::from)
        .unwrap_or_else(|| PathBuf::from("C:\\Users\\Public"))
}

/// 默认下载目录（接收文件未指定目录时使用）。
pub fn default_download_directory() -> PathBuf {
    user_profile().join("Downloads")
}

/// 本地时间快照（来自 Win32 `GetLocalTime`）。
#[derive(Clone, Copy, Debug, Default)]
pub struct LocalTime {
    pub year: u16,
    pub month: u16,
    pub day: u16,
    pub hour: u16,
    pub minute: u16,
    pub second: u16,
    pub millis: u16,
}

impl LocalTime {
    pub fn now() -> Self {
        let st = unsafe { windows::Win32::System::SystemInformation::GetLocalTime() };
        Self {
            year: st.wYear,
            month: st.wMonth,
            day: st.wDay,
            hour: st.wHour,
            minute: st.wMinute,
            second: st.wSecond,
            millis: st.wMilliseconds,
        }
    }

    pub fn date_compact(&self) -> String {
        format!("{:04}{:02}{:02}", self.year, self.month, self.day)
    }

    pub fn timestamp(&self) -> String {
        format!(
            "{:04}-{:02}-{:02} {:02}:{:02}:{:02}.{:03}",
            self.year, self.month, self.day, self.hour, self.minute, self.second, self.millis
        )
    }

    /// 通知列表里的时间：当天显示 `HH:mm`，其余 `MM-dd HH:mm`。
    pub fn short_text(&self, now: &LocalTime) -> String {
        if self.year == now.year && self.month == now.month && self.day == now.day {
            format!("{:02}:{:02}", self.hour, self.minute)
        } else {
            format!("{:02}-{:02} {:02}:{:02}", self.month, self.day, self.hour, self.minute)
        }
    }
}

/// 当前 Unix 毫秒时间戳。
pub fn unix_millis() -> i64 {
    std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .map(|d| d.as_millis() as i64)
        .unwrap_or(0)
}

/// 宽容取字符串：字符串原样返回；数字/布尔按 JSON 文本返回（与 C# `JsonHelpers.String` 近似，
/// 但 C# 只认 string，这里对 number/bool 返回 None 以对齐 `JsonHelpers.String`）。
pub fn jstr(value: Option<&Value>) -> Option<String> {
    match value? {
        Value::String(text) => Some(text.clone()),
        _ => None,
    }
}

/// 文本字段的宽松读取：字符串取原值，数字/布尔/对象取其 JSON 文本。
pub fn text_of(value: Option<&Value>) -> Option<String> {
    match value? {
        Value::Null => None,
        Value::String(text) => Some(text.clone()),
        other => Some(other.to_string()),
    }
}

/// 布尔读取：bool、非零数字、`"1" / "true" / "TRUE"` 都算真。
pub fn jbool(value: Option<&Value>) -> bool {
    match value {
        Some(Value::Bool(flag)) => *flag,
        Some(Value::Number(number)) => number.as_i64().map(|n| n != 0).unwrap_or(false),
        Some(Value::String(text)) => matches!(text.as_str(), "1" | "true" | "TRUE"),
        _ => false,
    }
}

/// 整数读取：整数、浮点截断、数字字符串。
pub fn ji64(value: Option<&Value>) -> Option<i64> {
    match value? {
        Value::Number(number) => number
            .as_i64()
            .or_else(|| number.as_u64().map(|n| n as i64))
            .or_else(|| number.as_f64().map(|n| n as i64)),
        Value::String(text) => text.trim().parse::<i64>().ok(),
        _ => None,
    }
}

/// i32 读取。
pub fn ji32(value: Option<&Value>) -> Option<i32> {
    ji64(value).and_then(|n| i32::try_from(n).ok())
}

/// 浮点读取：浮点、整数、数字字符串。
pub fn jf64(value: Option<&Value>) -> Option<f64> {
    match value? {
        Value::Number(number) => number.as_f64(),
        Value::String(text) => text.trim().parse::<f64>().ok(),
        _ => None,
    }
}

/// 数组项。
pub fn jarray(value: Option<&Value>) -> &[Value] {
    match value {
        Some(Value::Array(items)) => items.as_slice(),
        _ => &[],
    }
}

/// 对象字段的便捷取值。
pub fn field<'a>(value: &'a Value, key: &str) -> Option<&'a Value> {
    value.as_object().and_then(|object| object.get(key))
}

/// 取字符串数组。
pub fn string_list(value: Option<&Value>) -> Vec<String> {
    jarray(value)
        .iter()
        .filter_map(|item| text_of(Some(item)))
        .filter(|text| !text.trim().is_empty())
        .collect()
}

/// 字节数格式化（与桌面端 `TransferProgress.FormatBytes` 一致）。
pub fn format_bytes(bytes: i64) -> String {
    const KB: f64 = 1024.0;
    let value = bytes.max(0) as f64;
    if value < KB {
        format!("{} B", value as i64)
    } else if value < KB * KB {
        format!("{:.1} KB", value / KB)
    } else if value < KB * KB * KB {
        format!("{:.1} MB", value / (KB * KB))
    } else {
        format!("{:.1} GB", value / (KB * KB * KB))
    }
}

/// 大小文案：`当前 / 总计`；两者都未知时为空串。
pub fn format_size(current: Option<i64>, total: Option<i64>) -> String {
    if current.is_none() && total.is_none() {
        return String::new();
    }

    match total {
        Some(total) if total > 0 => {
            format!("{} / {}", format_bytes(current.unwrap_or(0)), format_bytes(total))
        }
        _ => format_bytes(current.unwrap_or(0)),
    }
}

/// 计算进度百分比 0..=1。
pub fn compute_percent(progress: Option<f64>, current: Option<i64>, total: Option<i64>) -> f64 {
    if let Some(progress) = progress {
        if progress > 0.0 {
            return progress.clamp(0.0, 1.0);
        }
    }

    match (current, total) {
        (Some(current), Some(total)) if current > 0 && total > 0 => {
            (current as f64 / total as f64).clamp(0.0, 1.0)
        }
        _ => 0.0,
    }
}
