//! 应用设置：读写 `%LOCALAPPDATA%\MiHome.NET\settings.json`（与桌面端同一格式：顶层外观/托盘/更新/窗口，
//! 嵌套 `interconnect` 节）。每次修改立即原子落盘。

use super::util::data_directory;
use serde::{Deserialize, Serialize};
use std::fs;
use std::path::PathBuf;

#[derive(Clone, Debug, Serialize, Deserialize)]
#[serde(default, rename_all = "camelCase")]
pub struct InterconnectSettings {
    pub notify_on_transfer: bool,
    pub notify_on_device_change: bool,
    pub remembered_device_id: Option<String>,
    pub transfer_receive_scope: String,
    pub transfer_save_directory: Option<String>,
    pub shared_desktop_taskbar_entry: bool,
    pub shared_desktop_auto_hide_title_bar: bool,
    pub shared_desktop_shortcut_back: String,
    pub shared_desktop_shortcut_desktop: String,
    pub shared_desktop_shortcut_recent_task: String,
    pub mirror_control_bar_position: i32,
    pub mirror_aspect_mode: i32,
    pub mirror_audio_output: i32,
    pub clipboard_sync_state_json: Option<String>,
    pub clipboard_toggle_shortcut: String,
}

impl Default for InterconnectSettings {
    fn default() -> Self {
        Self {
            notify_on_transfer: true,
            notify_on_device_change: true,
            remembered_device_id: None,
            transfer_receive_scope: "sameAccount".into(),
            transfer_save_directory: None,
            shared_desktop_taskbar_entry: true,
            shared_desktop_auto_hide_title_bar: true,
            shared_desktop_shortcut_back: "Alt+B".into(),
            shared_desktop_shortcut_desktop: "Alt+H".into(),
            shared_desktop_shortcut_recent_task: "Alt+R".into(),
            mirror_control_bar_position: 1,
            mirror_aspect_mode: 0,
            mirror_audio_output: 0,
            clipboard_sync_state_json: None,
            clipboard_toggle_shortcut: "Ctrl+Alt+V".into(),
        }
    }
}

#[derive(Clone, Debug, Serialize, Deserialize)]
#[serde(default, rename_all = "camelCase")]
pub struct AppSettings {
    pub theme: String,
    pub auto_start: bool,
    pub accent_color: Option<String>,
    pub check_updates_on_startup: bool,
    pub minimize_to_tray: bool,
    pub minimize_to_tray_on_minimize: bool,
    pub run_elevated: bool,
    pub start_minimized_to_tray: bool,
    pub tray_hint_shown: bool,
    pub window_width: f64,
    pub window_height: f64,
    pub interconnect: InterconnectSettings,
}

impl Default for AppSettings {
    fn default() -> Self {
        Self {
            theme: "system".into(),
            auto_start: false,
            accent_color: None,
            check_updates_on_startup: true,
            minimize_to_tray: true,
            minimize_to_tray_on_minimize: true,
            run_elevated: false,
            start_minimized_to_tray: false,
            tray_hint_shown: false,
            window_width: 1160.0,
            window_height: 756.0,
            interconnect: InterconnectSettings::default(),
        }
    }
}

impl AppSettings {
    pub fn settings_path() -> PathBuf {
        data_directory().join("settings.json")
    }

    pub fn load() -> Self {
        let path = Self::settings_path();
        match fs::read_to_string(&path) {
            Ok(text) => serde_json::from_str::<AppSettings>(&text).unwrap_or_else(|error| {
                log::warn(format!("读取设置失败（{}），使用默认值：{error}", path.display()));
                AppSettings::default()
            }),
            Err(_) => AppSettings::default(),
        }
    }

    pub fn save(&self) {
        let path = Self::settings_path();
        if let Some(parent) = path.parent() {
            let _ = fs::create_dir_all(parent);
        }
        let json = serde_json::to_string_pretty(self).unwrap_or_else(|_| "{}".into());
        let temp = path.with_extension("json.tmp");
        if fs::write(&temp, json).is_ok() {
            let _ = fs::rename(&temp, &path);
        }
    }

    /// 有效接收目录：未指定时回落到 Downloads。
    pub fn effective_transfer_save_directory(&self) -> String {
        match self.interconnect.transfer_save_directory.as_deref() {
            Some(dir) if !dir.trim().is_empty() => dir.trim().to_string(),
            _ => super::util::default_download_directory().to_string_lossy().to_string(),
        }
    }
}

use super::log;
