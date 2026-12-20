//! 互联数据模型：负责把原生宿主的 JSON
//! 载荷解码成强类型结构，并提供界面文案（标题 / 大小 / 能力位摘要）。

use super::util::{compute_percent, format_size, jarray, jbool, jf64, ji32, ji64, jstr, string_list, text_of};
use serde_json::Value;

#[derive(Clone, Debug, Default, PartialEq)]
pub struct Capabilities {
    pub file_transfer: bool,
    pub shared_desktop: bool,
    pub screen_mirroring: bool,
    pub keyboard_mouse_share: bool,
    pub clipboard: bool,
    pub ring: bool,
    pub recent_apps: bool,
    pub hotspot: bool,
    pub network_collaboration: bool,
    pub distributed_camera: bool,
    pub pad_extension: bool,
}

impl Capabilities {
    pub fn from_json(value: Option<&Value>) -> Self {
        let obj = value.unwrap_or(&Value::Null);
        let get = |keys: &[&str]| -> bool {
            keys.iter().any(|key| jbool(obj.get(*key)))
        };
        Self {
            file_transfer: get(&["fileTransfer"]),
            shared_desktop: get(&["sharedDesktop"]),
            screen_mirroring: get(&["screenMirroring", "mirroring"]),
            keyboard_mouse_share: get(&["keyboardMouseShare"]),
            clipboard: get(&["clipboard", "crossDeviceClipboard"]),
            ring: get(&["ring"]),
            recent_apps: get(&["recentApps"]),
            hotspot: get(&["hotspot"]),
            network_collaboration: get(&["networkCollaboration"]),
            distributed_camera: get(&["distributedCamera"]),
            pad_extension: get(&["padExtension"]),
        }
    }
}

#[derive(Clone, Debug, Default)]
pub struct Device {
    pub id: String,
    pub name: String,
    pub device_type: String,
    pub model_code: String,
    pub model_name: String,
    pub market_name: String,
    pub online: bool,
    pub selected: bool,
    pub same_account: bool,
    pub battery_level: Option<i32>,
    pub charging: bool,
    pub capabilities: Capabilities,
    pub recent_apps: Vec<String>,
}

impl Device {
    pub fn display_name(&self) -> String {
        if !self.name.trim().is_empty() {
            return self.name.clone();
        }
        if !self.market_name.trim().is_empty() {
            return self.market_name.clone();
        }
        self.model_name.clone()
    }

    pub fn capabilities_text(&self) -> String {
        let mut parts: Vec<&str> = Vec::new();
        let c = &self.capabilities;
        if c.file_transfer {
            parts.push("互传");
        }
        if c.shared_desktop || c.screen_mirroring {
            parts.push("投屏");
        }
        if c.keyboard_mouse_share {
            parts.push("键鼠");
        }
        if c.clipboard {
            parts.push("剪贴板");
        }
        if c.ring {
            parts.push("响铃");
        }
        if c.recent_apps {
            parts.push("最近应用");
        }
        if c.hotspot {
            parts.push("热点");
        }
        if c.network_collaboration {
            parts.push("网络协同");
        }
        if c.distributed_camera {
            parts.push("相机");
        }
        if c.pad_extension {
            parts.push("平板扩展");
        }
        if parts.is_empty() { "—".into() } else { parts.join(" · ") }
    }

    pub fn from_json(value: &Value) -> Option<Self> {
        if !value.is_object() {
            return None;
        }
        let id = jstr(value.get("id")).or_else(|| jstr(value.get("deviceId")))?;
        if id.trim().is_empty() {
            return None;
        }
        let apps = jarray(value.get("recentApps"))
            .iter()
            .filter_map(|app| {
                jstr(app.get("appId"))
                    .or_else(|| jstr(app.get("id")))
                    .or_else(|| jstr(Some(app)))
            })
            .filter(|id| !id.trim().is_empty())
            .collect();
        let battery = ji32(value.get("batteryLevel")).filter(|level| (0..=100).contains(level));
        Some(Self {
            id,
            name: jstr(value.get("name")).unwrap_or_default(),
            device_type: jstr(value.get("type")).unwrap_or_default(),
            model_code: jstr(value.get("modelCode")).unwrap_or_default(),
            model_name: jstr(value.get("modelName")).unwrap_or_default(),
            market_name: jstr(value.get("marketName")).unwrap_or_default(),
            online: jbool(value.get("online")),
            selected: jbool(value.get("selected")),
            same_account: jbool(value.get("sameAccount")),
            battery_level: battery,
            charging: jbool(value.get("charging")) || ji32(value.get("powerStatus")).is_some_and(|n| n > 0),
            capabilities: Capabilities::from_json(value.get("capabilities")),
            recent_apps: apps,
        })
    }

    pub fn list_from_json(value: Option<&Value>) -> Vec<Self> {
        let array = value
            .and_then(|node| {
                node.get("devices")
                    .and_then(|devices| devices.as_array().map(|_| devices))
                    .or_else(|| node.as_array().map(|_| node))
            })
            .map(|node| jarray(Some(node)))
            .unwrap_or(&[]);
        array.iter().filter_map(Self::from_json).collect()
    }
}

#[derive(Clone, Debug, Default)]
pub struct PlatformStatus {
    pub platform: String,
    pub native_host_available: bool,
    pub availability: String,
    pub protocol_version: String,
    pub host_version: String,
    pub supported_methods: Vec<String>,
}

impl PlatformStatus {
    pub fn from_json(value: Option<&Value>) -> Self {
        let Some(node) = value else {
            return Self::default();
        };
        Self {
            platform: jstr(node.get("platform")).unwrap_or_default(),
            native_host_available: jbool(node.get("nativeHostAvailable")),
            availability: jstr(node.get("availability")).unwrap_or_default(),
            protocol_version: jstr(node.get("protocolVersion")).unwrap_or_default(),
            host_version: jstr(node.get("hostVersion")).unwrap_or_default(),
            supported_methods: string_list(node.get("supportedMethods")),
        }
    }
}

#[derive(Clone, Debug, Default)]
pub struct AccountStatus {
    pub has_login_state: bool,
    pub logged_in: bool,
    pub source: String,
    pub token_available: bool,
    pub user_id: String,
}

impl AccountStatus {
    pub fn from_json(value: Option<&Value>) -> Self {
        let Some(node) = value else {
            return Self::default();
        };
        let logged_in_node = node.get("loggedIn");
        let has_login_state = match logged_in_node {
            Some(Value::Bool(_)) => true,
            Some(Value::Number(number)) => number.as_i64().is_some(),
            Some(Value::String(text)) => matches!(text.as_str(), "1" | "0" | "true" | "false" | "TRUE" | "FALSE"),
            _ => false,
        };
        let user_id = text_of(node.get("userId"))
            .or_else(|| ji64(node.get("userId")).map(|n| n.to_string()))
            .unwrap_or_default();
        Self {
            has_login_state,
            logged_in: jbool(logged_in_node),
            source: jstr(node.get("source")).unwrap_or_default(),
            token_available: jbool(node.get("tokenAvailable")),
            user_id,
        }
    }
}


#[derive(Clone, Debug, Default)]
pub struct NativeReceipt {
    pub accepted: bool,
    pub operation_id: Option<String>,
    pub reason: Option<String>,
}

impl NativeReceipt {
    pub fn from_json(value: Option<&Value>) -> Self {
        let Some(Value::Object(_)) = value else {
            return Self {
                accepted: false,
                operation_id: None,
                reason: Some("EMPTY_RESPONSE".into()),
            };
        };
        let node = value.unwrap();
        Self {
            accepted: jbool(node.get("accepted")),
            operation_id: jstr(node.get("operationId")),
            reason: jstr(node.get("reason")),
        }
    }

    pub fn accepted_receipt() -> Self {
        Self {
            accepted: true,
            operation_id: None,
            reason: None,
        }
    }
}

#[derive(Clone, Debug, Default)]
pub struct FileTransferItem {
    pub operation_id: Option<String>,
    pub device_id: Option<String>,
    pub direction: String,
    pub status: String,
    pub progress: Option<f64>,
    pub current_size: Option<i64>,
    pub total_size: Option<i64>,
    pub file_count: Option<i32>,
    pub file_type: Option<String>,
    pub file_name: Option<String>,
    pub message: Option<String>,
}

impl FileTransferItem {
    pub fn is_active(&self) -> bool {
        matches!(
            self.status.trim().to_ascii_lowercase().as_str(),
            "running" | "transferring" | "waiting" | "connecting"
        )
    }

    pub fn title_text(&self) -> String {
        let name = self.file_name.clone().unwrap_or_default();
        let count = self.file_count.unwrap_or(0);
        if name.trim().is_empty() {
            if count > 1 {
                format!("{count} 个文件")
            } else {
                self.file_type.clone().unwrap_or_else(|| "文件".into())
            }
        } else if count > 1 {
            format!("{name} 等 {count} 个文件")
        } else {
            name
        }
    }

    pub fn percent(&self) -> f64 {
        compute_percent(self.progress, self.current_size, self.total_size)
    }

    pub fn size_text(&self) -> String {
        format_size(self.current_size, self.total_size)
    }
}

#[derive(Clone, Debug, Default)]
pub struct FileTransferStatus {
    pub transfers: Vec<FileTransferItem>,
    pub status: Option<String>,
    pub running: bool,
}

impl FileTransferStatus {
    pub fn decode_status(value: Option<&Value>) -> Option<Self> {
        let node = value?;
        if !node.is_object() {
            return None;
        }
        if let Some(array) = node.get("transfers").and_then(|v| v.as_array()) {
            let mut items = Vec::new();
            for entry in array {
                if !entry.is_object() {
                    continue;
                }
                items.push(FileTransferItem {
                    operation_id: jstr(entry.get("operationId")).or_else(|| jstr(entry.get("taskId"))),
                    device_id: jstr(entry.get("deviceId")),
                    direction: normalize_token(jstr(entry.get("direction")).as_deref(), "send"),
                    status: normalize_token(jstr(entry.get("status")).as_deref(), "idle"),
                    progress: jf64(entry.get("progress")),
                    current_size: ji64(entry.get("currentSize")),
                    total_size: ji64(entry.get("totalSize")),
                    file_count: ji32(entry.get("fileCount")),
                    file_type: jstr(entry.get("fileType")),
                    file_name: jstr(entry.get("fileName")),
                    message: jstr(entry.get("message")).or_else(|| jstr(entry.get("error"))),
                });
            }
            let running = items.iter().any(|item| item.is_active());
            return Some(Self {
                status: items.first().map(|item| item.status.clone()),
                transfers: items,
                running,
            });
        }

        Some(Self {
            transfers: Vec::new(),
            status: Some(normalize_token(jstr(node.get("status")).as_deref(), "idle")),
            running: jbool(node.get("running")),
        })
    }

    pub fn is_busy_for(&self, device_id: &str) -> bool {
        if self.transfers.is_empty() {
            return false;
        }
        self.transfers.iter().any(|item| {
            item.is_active()
                && match item.device_id.as_deref() {
                    Some(device) => crate::backend::device_id::are_equivalent(Some(device), Some(device_id)),
                    None => true,
                }
        })
    }
}

#[derive(Clone, Debug, Default)]
pub struct TransferProgress {
    pub operation_id: Option<String>,
    pub native_task_id: Option<String>,
    pub device_id: Option<String>,
    pub direction: String,
    pub status: String,
    pub progress: Option<f64>,
    pub current_size: Option<i64>,
    pub total_size: Option<i64>,
    pub file_count: Option<i32>,
    pub file_name: Option<String>,
    pub file_type: Option<String>,
    pub error: Option<String>,
    pub message: Option<String>,
}

impl TransferProgress {
    pub fn is_finished(&self) -> bool {
        matches!(
            self.status.trim().to_ascii_lowercase().as_str(),
            "completed" | "done" | "success" | "failed" | "cancelled" | "canceled"
        )
    }

    pub fn is_active(&self) -> bool {
        matches!(
            self.status.trim().to_ascii_lowercase().as_str(),
            "running" | "transferring" | "waiting" | "connecting"
        )
    }

    pub fn percent(&self) -> f64 {
        compute_percent(self.progress, self.current_size, self.total_size)
    }

    pub fn size_text(&self) -> String {
        format_size(self.current_size, self.total_size)
    }

    pub fn title_text(&self) -> String {
        let name = self.file_name.clone().unwrap_or_default();
        let count = self.file_count.unwrap_or(0);
        if name.trim().is_empty() {
            if count > 1 { format!("{count} 个文件") } else { String::new() }
        } else if count > 1 {
            format!("{name} 等 {count} 个文件")
        } else {
            name
        }
    }
}

#[derive(Clone, Debug, Default)]
pub struct TransferFile {
    pub file_name: Option<String>,
    pub file_path: Option<String>,
    pub file_size: Option<i64>,
    pub file_type: Option<String>,
}

#[derive(Clone, Debug, Default)]
pub struct TransferArrival {
    pub operation_id: String,
    pub device_id: Option<String>,
    pub file_name: Option<String>,
    pub files: Vec<TransferFile>,
    pub file_count: i32,
}

impl TransferArrival {
    pub fn file_names_text(&self) -> String {
        if !self.files.is_empty() {
            let names: Vec<String> = self
                .files
                .iter()
                .filter_map(|file| file.file_name.clone())
                .filter(|name| !name.trim().is_empty())
                .collect();
            if !names.is_empty() {
                return names.join("、");
            }
        }
        self.file_name
            .clone()
            .unwrap_or_else(|| if self.file_count > 1 { format!("{} 个文件", self.file_count) } else { "文件".into() })
    }

    pub fn decode(value: Option<&Value>) -> Option<Self> {
        let node = value?;
        if !node.is_object() {
            return None;
        }
        let operation_id = jstr(node.get("operationId"))
            .or_else(|| jstr(node.get("taskId")))
            .filter(|id| !id.trim().is_empty())?;
        let files: Vec<TransferFile> = match node.get("files") {
            Some(Value::Array(items)) => items
                .iter()
                .filter_map(|item| {
                    if let Some(name) = jstr(Some(item)) {
                        return Some(TransferFile {
                            file_name: Some(name),
                            ..Default::default()
                        });
                    }
                    item.is_object().then(|| TransferFile {
                        file_name: jstr(item.get("fileName")),
                        file_path: jstr(item.get("filePath")),
                        file_size: ji64(item.get("fileSize")),
                        file_type: jstr(item.get("fileType")),
                    })
                })
                .collect(),
            Some(single) if single.is_object() => vec![TransferFile {
                file_name: jstr(single.get("fileName")),
                file_path: jstr(single.get("filePath")),
                file_size: ji64(single.get("fileSize")),
                file_type: jstr(single.get("fileType")),
            }],
            _ => Vec::new(),
        };
        let mut count = ji32(node.get("fileCount")).unwrap_or(files.len() as i32);
        let file_name = jstr(node.get("fileName")).or_else(|| files.first().and_then(|file| file.file_name.clone()));
        if count <= 0 && file_name.is_some() {
            count = 1;
        }
        Some(Self {
            operation_id,
            device_id: jstr(node.get("deviceId")),
            file_name,
            files,
            file_count: count,
        })
    }
}

#[derive(Clone, Debug, Default)]
pub struct HotspotTransferEvent {
    pub operation_id: String,
    pub device_id: Option<String>,
    pub role: Option<String>,
    pub success: Option<bool>,
    pub error: Option<String>,
    pub task_id: Option<String>,
    pub nounce: Option<i32>,
    pub channel: Option<i32>,
}

#[derive(Clone, Debug, Default, PartialEq)]
pub struct SharedDesktopStatus {
    pub status: String,
    pub reason: Option<String>,
}

impl SharedDesktopStatus {
    pub fn is_connected(&self) -> bool {
        matches!(self.status.as_str(), "open" | "active")
    }

    pub fn from_json(value: Option<&Value>) -> Self {
        let Some(node) = value else {
            return Self {
                status: "closed".into(),
                reason: None,
            };
        };
        Self {
            status: jstr(node.get("status")).unwrap_or_else(|| "closed".into()),
            reason: jstr(node.get("reason")),
        }
    }
}

#[derive(Clone, Debug, Default)]
pub struct NativeError {
    pub code: String,
    pub message: Option<String>,
    pub device_id: Option<String>,
    pub operation_id: Option<String>,
    pub recoverable: bool,
}

impl NativeError {
    pub fn from_json(value: Option<&Value>) -> Self {
        let Some(node) = value else {
            return Self::default();
        };
        Self {
            code: jstr(node.get("code")).unwrap_or_default(),
            message: jstr(node.get("message")),
            device_id: jstr(node.get("deviceId")),
            operation_id: jstr(node.get("operationId")),
            recoverable: jbool(node.get("recoverable")),
        }
    }
}

#[derive(Clone, Debug)]
pub struct FeatureSettings {
    pub cross_device_clipboard_enabled: bool,
    pub file_transfer_save_directory: String,
    pub download_path: String,
    pub shared_desktop_taskbar_entry_enabled: bool,
    pub clipboard_shortcut: String,
    pub shared_desktop_back_shortcut: String,
    pub shared_desktop_home_shortcut: String,
    pub shared_desktop_recent_shortcut: String,
    pub shared_desktop_wlan_preferred: bool,
    pub shared_desktop_title_visible: bool,
}

impl Default for FeatureSettings {
    fn default() -> Self {
        Self {
            cross_device_clipboard_enabled: false,
            file_transfer_save_directory: String::new(),
            download_path: String::new(),
            shared_desktop_taskbar_entry_enabled: true,
            clipboard_shortcut: String::new(),
            shared_desktop_back_shortcut: String::new(),
            shared_desktop_home_shortcut: String::new(),
            shared_desktop_recent_shortcut: String::new(),
            shared_desktop_wlan_preferred: false,
            shared_desktop_title_visible: true,
        }
    }
}

impl FeatureSettings {
    pub fn from_json(value: Option<&Value>) -> Self {
        let Some(node) = value else {
            return Self::default();
        };
        let settings = node.get("settings").filter(|s| s.is_object()).unwrap_or(node);
        Self {
            cross_device_clipboard_enabled: jbool(settings.get("crossDeviceClipboardEnabled")),
            file_transfer_save_directory: jstr(settings.get("fileTransferSaveDirectory")).unwrap_or_default(),
            download_path: jstr(settings.get("downloadPath")).unwrap_or_default(),
            shared_desktop_taskbar_entry_enabled: jbool(settings.get("sharedDesktopTaskbarEntryEnabled")),
            clipboard_shortcut: jstr(settings.get("clipboardShortcut")).unwrap_or_default(),
            shared_desktop_back_shortcut: jstr(settings.get("sharedDesktopBackShortcut")).unwrap_or_default(),
            shared_desktop_home_shortcut: jstr(settings.get("sharedDesktopHomeShortcut")).unwrap_or_default(),
            shared_desktop_recent_shortcut: jstr(settings.get("sharedDesktopRecentShortcut")).unwrap_or_default(),
            shared_desktop_wlan_preferred: jbool(settings.get("sharedDesktopWlanPreferred")),
            shared_desktop_title_visible: settings
                .get("sharedDesktopTitleVisible")
                .map(|node| jbool(Some(node)))
                .unwrap_or(true),
        }
    }
}

#[derive(Clone, Debug, Default)]
pub struct DeviceBattery {
    pub device_id: String,
    pub level: Option<i32>,
    pub charging: bool,
}

impl DeviceBattery {
    pub fn text(&self) -> String {
        match self.level {
            None => {
                if self.charging { "充电中".into() } else { "电量未知".into() }
            }
            Some(level) => {
                if self.charging {
                    format!("电量 {level}%（充电中）")
                } else {
                    format!("电量 {level}%")
                }
            }
        }
    }

    pub fn from_json(value: Option<&Value>) -> Option<Self> {
        let node = value?;
        if !node.is_object() {
            return None;
        }
        let device_id = jstr(node.get("deviceId")).or_else(|| jstr(node.get("idhash")))?;
        if device_id.trim().is_empty() {
            return None;
        }
        let level = ji32(node.get("batteryLevel")).filter(|level| (0..=100).contains(level));
        Some(Self {
            device_id,
            level,
            charging: jbool(node.get("charging")),
        })
    }
}

#[derive(Clone, Debug, Default, PartialEq)]
pub struct RingStatus {
    pub device_id: String,
    pub status: String,
    pub error: Option<String>,
}

impl RingStatus {
    pub fn is_ringing(&self) -> bool {
        matches!(self.status.as_str(), "sendingRing" | "ringing" | "sendingStop")
    }

    pub fn from_json(value: Option<&Value>) -> Self {
        let node = value.unwrap_or(&Value::Null);
        Self {
            device_id: jstr(node.get("deviceId")).unwrap_or_default(),
            status: jstr(node.get("status")).unwrap_or_else(|| "unknown".into()),
            error: jstr(node.get("error")),
        }
    }
}

#[derive(Clone, Debug, Default)]
pub struct RecentApp {
    pub id: String,
    pub name: String,
    pub package_name: String,
    pub icon_base64: Option<String>,
}

impl RecentApp {
    pub fn display_name(&self) -> String {
        if self.name.trim().is_empty() { self.id.clone() } else { self.name.clone() }
    }

    pub fn list_from_json(value: Option<&Value>) -> Vec<Self> {
        let Some(node) = value else {
            return Vec::new();
        };
        let array = match node {
            Value::Array(items) => items.as_slice(),
            _ => jarray(node.get("apps")),
        };
        let mut list = Vec::new();
        for item in array {
            if !item.is_object() {
                if let Some(text) = jstr(Some(item)) {
                    if !text.trim().is_empty() {
                        list.push(RecentApp {
                            id: text,
                            ..Default::default()
                        });
                    }
                }
                continue;
            }
            let Some(id) = jstr(item.get("id")).or_else(|| jstr(item.get("appId"))) else {
                continue;
            };
            if id.trim().is_empty() {
                continue;
            }
            list.push(RecentApp {
                id,
                name: jstr(item.get("name")).unwrap_or_default(),
                package_name: jstr(item.get("packageName")).unwrap_or_default(),
                icon_base64: jstr(item.get("iconUrl")),
            });
        }
        list
    }
}

#[derive(Clone, Debug, Default)]
pub struct CheckEnvStatus {
    pub account_logged_in: bool,
    pub wifi_enabled: bool,
    pub bluetooth_enabled: bool,
    pub interconnect_enabled: bool,
    pub all_ready: bool,
    pub fixed_items: Vec<String>,
}

impl CheckEnvStatus {
    pub fn from_json(value: Option<&Value>) -> Self {
        let Some(node) = value else {
            return Self::default();
        };
        Self {
            account_logged_in: jbool(node.get("accountLoggedIn")),
            wifi_enabled: jbool(node.get("wifiEnabled")),
            bluetooth_enabled: jbool(node.get("bluetoothEnabled")),
            interconnect_enabled: jbool(node.get("interconnectEnabled")),
            all_ready: jbool(node.get("allReady")),
            fixed_items: string_list(node.get("fixedItems")),
        }
    }
}

#[derive(Clone, Debug, Default)]
pub struct NetworkStatus {
    pub connected: bool,
    pub network_type: String,
    pub lan_available: bool,
    pub hotspot_active: bool,
}

impl NetworkStatus {
    pub fn from_json(value: Option<&Value>) -> Self {
        let Some(node) = value else {
            return Self::default();
        };
        Self {
            connected: jbool(node.get("connected")),
            network_type: jstr(node.get("networkType")).unwrap_or_default(),
            lan_available: jbool(node.get("lanAvailable")),
            hotspot_active: jbool(node.get("hotspotActive")),
        }
    }
}

#[derive(Clone, Debug, Default)]
pub struct AddDeviceQrSession {
    pub session_id: String,
    pub expires_at: Option<i64>,
    pub qr_kind: String,
    pub qr_value: String,
}

impl AddDeviceQrSession {
    pub fn from_json(value: Option<&Value>) -> Self {
        let Some(node) = value else {
            return Self::default();
        };
        let qr = node.get("qr");
        Self {
            session_id: jstr(node.get("sessionId")).unwrap_or_default(),
            expires_at: ji64(node.get("expiresAt")),
            qr_kind: qr.and_then(|q| jstr(q.get("kind"))).unwrap_or_default(),
            qr_value: qr.and_then(|q| jstr(q.get("value"))).unwrap_or_default(),
        }
    }
}

#[derive(Clone, Debug, Default)]
pub struct AddDeviceQrStatus {
    pub session_id: String,
    pub status: String,
    pub qr_kind: String,
    pub qr_value: String,
    pub device_id: Option<String>,
    pub device_name: Option<String>,
    pub error_code: Option<String>,
    pub error_message: Option<String>,
}

impl AddDeviceQrStatus {
    pub fn from_json(value: Option<&Value>) -> Self {
        let Some(node) = value else {
            return Self::default();
        };
        let qr = node.get("qr");
        let device = node.get("device");
        let error = node.get("error");
        Self {
            session_id: jstr(node.get("sessionId")).unwrap_or_default(),
            status: jstr(node.get("status")).unwrap_or_default(),
            qr_kind: qr.and_then(|q| jstr(q.get("kind"))).unwrap_or_default(),
            qr_value: qr.and_then(|q| jstr(q.get("value"))).unwrap_or_default(),
            device_id: jstr(node.get("deviceId")).or_else(|| device.and_then(|d| jstr(d.get("id")))),
            device_name: device
                .and_then(|d| jstr(d.get("name")).or_else(|| jstr(d.get("marketName")))),
            error_code: error.and_then(|e| jstr(e.get("code"))),
            error_message: error.and_then(|e| jstr(e.get("message"))),
            ..Default::default()
        }
    }

    pub fn is_terminal(&self) -> bool {
        matches!(self.status.to_ascii_lowercase().as_str(), "success" | "cancelled" | "expired" | "failed")
    }
}

fn normalize_token(value: Option<&str>, fallback: &str) -> String {
    match value.map(str::trim) {
        Some(text) if !text.is_empty() => text.to_ascii_lowercase(),
        _ => fallback.to_string(),
    }
}
