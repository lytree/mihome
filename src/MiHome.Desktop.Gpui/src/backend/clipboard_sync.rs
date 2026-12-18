//! 跨设备剪贴板开关（互联侧只做「控制 + 观测」）。
//!
//! 链路固定为：能力位校验 → `setFeatureSetting{key,value}` → `getFeatureSettings` 回读 → 状态落盘。
//! 是否「生效」只认原生回读值 + 当前目标设备的能力位 / 在线状态。

use super::models::{Device, FeatureSettings};
use super::session::InterconnectSession;
use super::settings::AppSettings;
use serde::{Deserialize, Serialize};
use serde_json::json;
use std::sync::{Arc, Mutex};

pub const SETTING_KEY: &str = "crossDeviceClipboardEnabled";

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct ClipboardSyncState {
    #[serde(default)]
    pub enabled: bool,
    #[serde(default)]
    pub device_id: Option<String>,
    #[serde(default)]
    pub device_name: Option<String>,
}

impl ClipboardSyncState {
    pub fn from_settings(settings: &AppSettings) -> Self {
        settings
            .interconnect
            .clipboard_sync_state_json
            .as_deref()
            .and_then(|text| serde_json::from_str::<ClipboardSyncState>(text).ok())
            .unwrap_or_default()
    }

    pub fn to_json(&self) -> String {
        serde_json::to_string(self).unwrap_or_else(|_| "{}".into())
    }

    pub fn persist(&self) {
        let mut settings = AppSettings::load();
        let json = self.to_json();
        if settings.interconnect.clipboard_sync_state_json.as_deref() != Some(json.as_str()) {
            settings.interconnect.clipboard_sync_state_json = Some(json);
            settings.save();
        }
    }
}

#[derive(Clone, Debug, Default)]
pub struct ClipboardSyncSnapshot {
    /// 是否真正生效（连接 + 原生回读开启 + 目标在线且支持 clipboard）。
    pub effective: bool,
    /// 原生回读确认的开关值。
    pub enabled: bool,
    pub target_name: Option<String>,
    pub status_text: String,
    pub tray_status_text: String,
    pub busy: bool,
}

struct Inner {
    confirmed: ClipboardSyncState,
    target: Option<Device>,
    status_text: String,
    busy: bool,
    connected: bool,
}

pub struct ClipboardSyncService {
    session: Arc<InterconnectSession>,
    inner: Mutex<Inner>,
}

impl ClipboardSyncService {
    pub fn new(session: Arc<InterconnectSession>, settings: &AppSettings) -> Self {
        let confirmed = ClipboardSyncState::from_settings(settings);
        let status_text = if confirmed.enabled {
            format!(
                "上次为开启（{}），当前未确认",
                describe_device(confirmed.device_name.as_deref())
            )
        } else {
            "跨设备剪贴板尚未确认状态".to_string()
        };
        Self {
            session,
            inner: Mutex::new(Inner {
                confirmed,
                target: None,
                status_text,
                busy: false,
                connected: false,
            }),
        }
    }

    pub fn snapshot(&self) -> ClipboardSyncSnapshot {
        let inner = self.inner.lock().unwrap_or_else(|p| p.into_inner());
        let effective = inner.connected
            && inner.confirmed.enabled
            && inner
                .target
                .as_ref()
                .map(|d| d.online && d.capabilities.clipboard)
                .unwrap_or(false);
        let target_name = inner
            .target
            .as_ref()
            .map(|d| d.display_name())
            .or_else(|| inner.confirmed.device_name.clone());
        let tray_status_text = if !inner.connected {
            "跨设备剪贴板：未连接".to_string()
        } else if effective {
            format!(
                "跨设备剪贴板：已开启（{}）",
                describe_device(target_name.as_deref())
            )
        } else if inner.confirmed.enabled {
            "跨设备剪贴板：已开启（未生效）".to_string()
        } else {
            "跨设备剪贴板：已关闭".to_string()
        };
        ClipboardSyncSnapshot {
            effective,
            enabled: inner.confirmed.enabled,
            target_name,
            status_text: inner.status_text.clone(),
            tray_status_text,
            busy: inner.busy,
        }
    }

    /// 会话连接状态变化时更新「已连接」标记。
    pub fn set_connected(&self, connected: bool) -> String {
        let mut inner = self.inner.lock().unwrap_or_else(|p| p.into_inner());
        inner.connected = connected;
        if !connected {
            inner.target = None;
            inner.status_text = if inner.confirmed.enabled {
                format!(
                    "与原生宿主断开，上次为开启（{}）",
                    describe_device(inner.confirmed.device_name.as_deref())
                )
            } else {
                "与原生宿主断开，跨设备剪贴板状态未知".to_string()
            };
        }
        inner.status_text.clone()
    }

    /// 读回原生当前值并重新判定是否生效；不写设置。
    pub async fn refresh(&self) -> ClipboardSyncSnapshot {
        if !self.session.is_connected() {
            let mut inner = self.inner.lock().unwrap_or_else(|p| p.into_inner());
            inner.connected = false;
            inner.target = None;
            inner.status_text = if inner.confirmed.enabled {
                format!(
                    "上次为开启（{}），原生宿主未连接，当前状态未知",
                    describe_device(inner.confirmed.device_name.as_deref())
                )
            } else {
                "原生宿主未连接，跨设备剪贴板状态未知".to_string()
            };
            drop(inner);
            return self.snapshot();
        }

        let updated = match self.session.list_devices().await {
            Ok(devices) => {
                let target = pick_target(&devices);
                match self.session.feature_settings().await {
                    Ok(settings) => Some((target, settings)),
                    Err(error) => {
                        let mut inner = self.inner.lock().unwrap_or_else(|p| p.into_inner());
                        inner.connected = true;
                        inner.status_text = format!("读取剪贴板状态失败：{}", describe_failure(&error));
                        None
                    }
                }
            }
            Err(error) => {
                let mut inner = self.inner.lock().unwrap_or_else(|p| p.into_inner());
                inner.connected = true;
                inner.status_text = format!("读取剪贴板状态失败：{}", describe_failure(&error));
                None
            }
        };

        if let Some((target, settings)) = updated {
            let confirmed = ClipboardSyncState {
                enabled: settings.cross_device_clipboard_enabled,
                device_id: target.as_ref().map(|d| d.id.clone()),
                device_name: target.as_ref().map(|d| d.display_name()),
            };
            confirmed.persist();
            let mut inner = self.inner.lock().unwrap_or_else(|p| p.into_inner());
            inner.connected = true;
            inner.target = target;
            inner.confirmed = confirmed;
            inner.status_text = describe_effective(&inner);
        }
        self.snapshot()
    }

    /// 开启 / 关闭：能力位校验 → 写入 → 回读 → 落盘。返回是否与请求一致。
    pub async fn set_enabled(&self, enabled: bool) -> bool {
        {
            let mut inner = self.inner.lock().unwrap_or_else(|p| p.into_inner());
            if inner.busy {
                inner.status_text = "上一次剪贴板开关还未完成，请稍后重试".into();
                return false;
            }
        }

        if !self.session.is_connected() {
            let mut inner = self.inner.lock().unwrap_or_else(|p| p.into_inner());
            inner.status_text = "互联服务未连接，无法写入剪贴板开关".into();
            return false;
        }

        {
            self.inner.lock().unwrap_or_else(|p| p.into_inner()).busy = true;
        }

        let result = self.set_enabled_inner(enabled).await;
        {
            let mut inner = self.inner.lock().unwrap_or_else(|p| p.into_inner());
            inner.busy = false;
        }
        result
    }

    async fn set_enabled_inner(&self, enabled: bool) -> bool {
        let devices = match self.session.list_devices().await {
            Ok(devices) => devices,
            Err(error) => {
                let mut inner = self.inner.lock().unwrap_or_else(|p| p.into_inner());
                inner.status_text = format!("读取互联设备失败：{}", describe_failure(&error));
                return false;
            }
        };
        let target = pick_target(&devices);

        // 关闭只要求连接：设备离线 / 不支持能力位时仍允许把原生总开关关掉。
        if enabled {
            if let Some(message) = evaluate_enable(&target) {
                let mut inner = self.inner.lock().unwrap_or_else(|p| p.into_inner());
                inner.target = target;
                inner.status_text = message;
                return false;
            }
        }

        let receipt = match self.session.set_feature_setting(SETTING_KEY, json!(enabled)).await {
            Ok(receipt) => receipt,
            Err(error) => {
                let mut inner = self.inner.lock().unwrap_or_else(|p| p.into_inner());
                inner.status_text = describe_failure(&error);
                return false;
            }
        };

        if !receipt.accepted {
            let mut inner = self.inner.lock().unwrap_or_else(|p| p.into_inner());
            inner.status_text = match receipt.reason.as_deref().filter(|r| !r.is_empty()) {
                Some(reason) => format!("原生拒绝剪贴板开关：{reason}"),
                None => "原生拒绝剪贴板开关（回执 accepted=false，未说明原因）".into(),
            };
            return false;
        }

        let read_back: FeatureSettings = match self.session.feature_settings().await {
            Ok(settings) => settings,
            Err(error) => {
                let mut inner = self.inner.lock().unwrap_or_else(|p| p.into_inner());
                inner.status_text = format!("写入已受理，但读回失败：{}", describe_failure(&error));
                return false;
            }
        };

        let confirmed = ClipboardSyncState {
            enabled: read_back.cross_device_clipboard_enabled,
            device_id: target.as_ref().map(|d| d.id.clone()),
            device_name: target.as_ref().map(|d| d.display_name()),
        };
        confirmed.persist();

        let matched = read_back.cross_device_clipboard_enabled == enabled;
        let mut inner = self.inner.lock().unwrap_or_else(|p| p.into_inner());
        inner.target = target;
        inner.confirmed = confirmed;
        inner.status_text = if matched {
            describe_effective(&inner)
        } else if read_back.cross_device_clipboard_enabled {
            "关闭未生效：原生回读仍为开启".to_string()
        } else {
            "开启未生效：原生回读为关闭，状态不置为开启".to_string()
        };
        super::log::info(format!(
            "跨设备剪贴板：请求={enabled}，回读={}，设备={}",
            read_back.cross_device_clipboard_enabled,
            inner
                .target
                .as_ref()
                .map(|d| d.display_name())
                .unwrap_or_else(|| "无".into())
        ));
        matched
    }

    /// 全局热键用：按原生总开关取反（设备离线时仍能关掉）。
    pub async fn toggle(&self) -> bool {
        let enabled = {
            self.inner
                .lock()
                .unwrap_or_else(|p| p.into_inner())
                .confirmed
                .enabled
        };
        self.set_enabled(!enabled).await
    }
}

fn pick_target(devices: &[Device]) -> Option<Device> {
    devices
        .iter()
        .find(|d| d.selected && d.capabilities.clipboard)
        .or_else(|| devices.iter().find(|d| d.selected))
        .or_else(|| devices.iter().find(|d| d.online && d.capabilities.clipboard))
        .or_else(|| devices.iter().find(|d| d.online))
        .or_else(|| devices.first())
        .cloned()
}

fn evaluate_enable(target: &Option<Device>) -> Option<String> {
    let Some(device) = target else {
        return Some("没有互联赛道的目标设备，跨设备剪贴板不能生效".into());
    };
    let name = describe_device(Some(&device.display_name()));
    if !device.online {
        return Some(format!("{name}当前离线，跨设备剪贴板不能生效"));
    }
    if !device.capabilities.clipboard {
        return Some(format!("{name}不支持跨设备剪贴板（能力位 clipboard 缺失）"));
    }
    None
}

fn describe_effective(inner: &Inner) -> String {
    if !inner.confirmed.enabled {
        return "已关闭跨设备剪贴板".into();
    }
    let Some(target) = inner.target.as_ref() else {
        return "原生回读为开启，但没有互联赛道的目标设备，暂不生效".into();
    };
    let name = describe_device(Some(&target.display_name()));
    if !target.capabilities.clipboard {
        return format!("原生回读为开启，但{name}不支持跨设备剪贴板，暂不生效");
    }
    if target.online {
        format!("已开启：对{name}生效")
    } else {
        format!("原生回读为开启，但{name}当前离线，暂不生效")
    }
}

fn describe_device(name: Option<&str>) -> String {
    match name.filter(|n| !n.trim().is_empty()) {
        Some(name) => format!("「{name}」"),
        None => "目标设备".to_string(),
    }
}

pub fn describe_failure(error: &super::errors::InterconnectError) -> String {
    match error.code.as_str() {
        "-32601" => "原生宿主未实现 setFeatureSetting（-32601）".into(),
        "NATIVE_RPC_TIMEOUT" => "写入超时：原生宿主未在限定时间内应答".into(),
        "NATIVE_RPC_DISCONNECTED" => "与原生宿主的连接已断开".into(),
        _ => format!("原生宿主调用失败（{}）：{}", error.code, error.message),
    }
}
