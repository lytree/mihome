//! 互联会话：只连小米互联服务原生宿主（HyperConnect，`MiPcContinuity.exe` JSON-RPC 管道）。
//! 宿主找不到时不回退 Mock：会话保持未连接，界面显示原因。

use super::device_id;
use super::errors::{InterconnectError, errors};
use super::events::SessionEvent;
use super::log;
use super::models::*;
use super::native::{self, NativeHost};
use super::util::{self, jarray, jbool, ji32, ji64, jstr, text_of};
use serde_json::{Value, json};
use std::collections::{HashMap, HashSet};
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::sync::{Arc, Mutex};
use std::time::Duration;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum BackendKind {
    None,
    HyperConnect,
}

impl BackendKind {
    pub fn as_str(&self) -> &'static str {
        match self {
            BackendKind::None => "None",
            BackendKind::HyperConnect => "HyperConnect",
        }
    }
}

pub struct ActiveSession {
    pub kind: BackendKind,
    pub backend_name: String,
    pub host_executable: String,
    pub screen_share_installed: bool,
    pub host_location: String,
    pub native: Option<Arc<NativeHost>>,
}

#[derive(Clone, Debug)]
pub struct LinkHealth {
    pub healthy: bool,
    pub lost: bool,
    pub consecutive_failures: i32,
    pub last_error: Option<String>,
    pub status_text: String,
}

impl Default for LinkHealth {
    fn default() -> Self {
        Self {
            healthy: true,
            lost: false,
            consecutive_failures: 0,
            last_error: None,
            status_text: "链路正常".into(),
        }
    }
}

pub struct InterconnectSession {
    events: async_channel::Sender<SessionEvent>,
    active: Mutex<Option<Arc<ActiveSession>>>,
    host_methods: Mutex<Option<HashSet<String>>>,
    status_text: Mutex<String>,
    last_error: Mutex<Option<String>>,
    link_health: Mutex<LinkHealth>,
    generation: AtomicU64,
    shared_desktop_requested: AtomicBool,
}

impl InterconnectSession {
    pub fn new(events: async_channel::Sender<SessionEvent>) -> Self {
        Self {
            events,
            active: Mutex::new(None),
            host_methods: Mutex::new(None),
            status_text: Mutex::new("尚未连接互联服务".into()),
            last_error: Mutex::new(None),
            link_health: Mutex::new(LinkHealth::default()),
            generation: AtomicU64::new(0),
            shared_desktop_requested: AtomicBool::new(false),
        }
    }

    pub fn is_connected(&self) -> bool {
        self.active.lock().unwrap().is_some()
    }

    pub fn active(&self) -> Option<Arc<ActiveSession>> {
        self.active.lock().unwrap().clone()
    }

    pub fn backend_kind(&self) -> BackendKind {
        self.active.lock().unwrap().as_ref().map(|active| active.kind).unwrap_or(BackendKind::None)
    }

    pub fn status_text(&self) -> String {
        self.status_text.lock().unwrap().clone()
    }

    pub fn last_error(&self) -> Option<String> {
        self.last_error.lock().unwrap().clone()
    }

    pub fn link_health(&self) -> LinkHealth {
        self.link_health.lock().unwrap().clone()
    }

    pub fn host_methods(&self) -> Option<Vec<String>> {
        self.host_methods.lock().unwrap().as_ref().map(|set| set.iter().cloned().collect())
    }

    pub fn shared_desktop_requested(&self) -> bool {
        self.shared_desktop_requested.load(Ordering::SeqCst)
    }

    pub fn set_shared_desktop_requested(&self, requested: bool) {
        self.shared_desktop_requested.store(requested, Ordering::SeqCst);
    }

    fn set_status(&self, status: impl Into<String>, error: Option<String>) {
        *self.status_text.lock().unwrap() = status.into();
        *self.last_error.lock().unwrap() = error;
    }

    fn emit(&self, event: SessionEvent) {
        let _ = self.events.try_send(event);
    }

    /// 初始化（幂等）：已连接直接返回；失败只记录原因，不抛异常。
    pub async fn initialize(self: &Arc<Self>) {
        if self.is_connected() {
            return;
        }
        self.connect_inner().await;
    }

    /// 强制重连。
    pub async fn reconnect(self: &Arc<Self>) {
        self.shutdown_hosts().await;
        self.connect_inner().await;
    }

    async fn shutdown_hosts(&self) {
        self.generation.fetch_add(1, Ordering::SeqCst);
        let previous = self.active.lock().unwrap().take();
        if let Some(active) = previous {
            if let Some(native) = &active.native {
                native.stop().await;
            }
        }
    }

    pub async fn shutdown(&self) {
        self.shutdown_hosts().await;
    }

    async fn connect_inner(self: &Arc<Self>) {
        match self.connect_native().await {
            Ok(active) => {
                self.finish_connect(active).await;
            }
            Err(error) => {
                log::warn(format!("连接原生互联宿主失败：{}", error.message));
                let message = format!("小米互联服务：{}", error.message);
                self.set_status("未连接互联服务", Some(message));
                *self.host_methods.lock().unwrap() = None;
                let _ = self.events.try_send(SessionEvent::StateChanged);
            }
        }
    }

    async fn finish_connect(self: &Arc<Self>, active: ActiveSession) {
        let status = match active.kind {
            BackendKind::HyperConnect => format!("已连接小米互联服务（{}）", active.host_executable),
            BackendKind::None => "未连接互联服务".into(),
        };
        self.set_status(status, None);
        *self.link_health.lock().unwrap() = LinkHealth::default();
        *self.active.lock().unwrap() = Some(Arc::new(active));
        self.generation.fetch_add(1, Ordering::SeqCst);
        self.start_heartbeat();
        let _ = self.events.try_send(SessionEvent::StateChanged);
    }

    async fn connect_native(self: &Arc<Self>) -> Result<ActiveSession, InterconnectError> {
        let user = std::env::var("USERNAME").or_else(|_| std::env::var("USER")).unwrap_or_default();
        let pipe_name = native::pipe_name_for(&user);
        let mut host = NativeHost::new(pipe_name, self.events.clone());
        let location = native::locate_host().ok_or_else(|| {
            InterconnectError::new(
                errors::NATIVE_HOST_NOT_FOUND,
                "未找到 MiPcContinuity.exe（HyperConnect 原生宿主）",
            )
        })?;
        // 先定位再 start，保证 start 内部记录的位置一致
        host.start().await?;
        let host = Arc::new(host);
        let location_desc = host
            .location
            .as_ref()
            .map(|loc| format!("{}（来源：{}）", loc.path, loc.source))
            .unwrap_or_else(|| format!("{}（来源：{}）", location.path, location.source));
        let location_desc = host
            .location
            .as_ref()
            .map(|loc| format!("{}（来源：{}）", loc.path, loc.source))
            .unwrap_or(location_desc);

        if let Ok(status) = host.call("interconnect.getPlatformStatus", None, None).await {
            let parsed = PlatformStatus::from_json(Some(&status));
            if !parsed.supported_methods.is_empty() {
                *self.host_methods.lock().unwrap() = Some(parsed.supported_methods.into_iter().collect());
            }
        }

        Ok(ActiveSession {
            kind: BackendKind::HyperConnect,
            backend_name: "小米互联服务".into(),
            screen_share_installed: std::path::Path::new(&host.location.as_ref().unwrap_or(&location).path)
                .with_file_name("MiScreenShare.exe")
                .is_file(),
            host_executable: native::locate_host()
                .and_then(|loc| std::path::Path::new(&loc.path).file_name().map(|name| name.to_string_lossy().to_string()))
                .unwrap_or_else(|| "MiPcContinuity.exe".into()),
            host_location: location_desc,
            native: Some(host),
        })
    }

    fn start_heartbeat(self: &Arc<Self>) {
        let session = Arc::clone(self);
        let generation = self.generation.load(Ordering::SeqCst);
        tokio::spawn(async move {
            let mut failures = 0i32;
            loop {
                tokio::time::sleep(Duration::from_secs(15)).await;
                if session.generation.load(Ordering::SeqCst) != generation {
                    break;
                }
                let Some(active) = session.active() else {
                    break;
                };
                let ok = if let Some(native_host) = &active.native {
                    native_host
                        .call("interconnect.ping", Some(json!({ "clientTs": util::unix_millis() })), Some(5_000))
                        .await
                        .is_ok()
                } else {
                    false
                };

                if ok {
                    failures = 0;
                    let mut health = session.link_health.lock().unwrap();
                    if health.consecutive_failures != 0 || health.lost {
                        *health = LinkHealth::default();
                        drop(health);
                        let _ = session.events.try_send(SessionEvent::StateChanged);
                    }
                } else {
                    failures += 1;
                    let mut changed = false;
                    {
                        let mut health = session.link_health.lock().unwrap();
                        health.consecutive_failures = failures;
                        if failures >= 3 && !health.lost {
                            health.healthy = false;
                            health.lost = true;
                            health.last_error = Some("连续 3 次心跳失败".into());
                            health.status_text = "连接已断开（连续 3 次心跳失败）".into();
                            changed = true;
                        } else if failures < 3 {
                            health.status_text = format!("链路异常（连续 {failures} 次心跳失败）");
                            changed = true;
                        }
                    }
                    if changed {
                        let _ = session.events.try_send(SessionEvent::StateChanged);
                    }
                }
            }
        });
    }

    // ---------------------------------------------------------------- 调用辅助

    fn require_active(&self) -> Result<Arc<ActiveSession>, InterconnectError> {
        self.active().ok_or_else(|| {
            let reason = self.last_error().unwrap_or_else(|| self.status_text());
            InterconnectError::new(errors::NATIVE_HOST_NOT_READY, format!("尚未连接互联服务：{reason}"))
        })
    }

    fn is_host_implemented(&self, method: &str) -> bool {
        self.host_methods.lock().unwrap().as_ref().map(|set| set.contains(method)).unwrap_or(true)
    }

    fn mark_unimplemented(&self, method: &str) {
        if let Some(set) = self.host_methods.lock().unwrap().as_mut() {
            set.remove(method);
        }
    }

    async fn native_try(&self, host: &Arc<NativeHost>, method: &str, params: Option<Value>) -> Option<Value> {
        if !self.is_host_implemented(method) {
            return None;
        }
        match host.call(method, params, None).await {
            Ok(value) => Some(value),
            Err(error) if error.code == errors::METHOD_NOT_FOUND => {
                self.mark_unimplemented(method);
                None
            }
            Err(error) => {
                log::warn(format!("{method} 调用失败：{}", error.message));
                None
            }
        }
    }

    fn unsupported(method: &str) -> InterconnectError {
        InterconnectError::method_not_found(format!("当前后端未提供 {method}"))
    }

    // ---------------------------------------------------------------- 平台 / 账号

    pub async fn platform_status(&self) -> Result<PlatformStatus, InterconnectError> {
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let value = host.call("interconnect.getPlatformStatus", None, None).await?;
            let parsed = PlatformStatus::from_json(Some(&value));
            if !parsed.supported_methods.is_empty() {
                *self.host_methods.lock().unwrap() = Some(parsed.supported_methods.iter().cloned().collect());
            }
            Ok(parsed)
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    pub async fn account_status(&self) -> Result<AccountStatus, InterconnectError> {
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let value = host.call("interconnect.getAccountStatus", None, None).await?;
            Ok(AccountStatus::from_json(Some(&value)))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    // ---------------------------------------------------------------- 设备

    pub async fn list_devices(&self) -> Result<Vec<Device>, InterconnectError> {
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let value = host.call("interconnect.listDevices", None, None).await?;
            Ok(Device::list_from_json(Some(&value)))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    pub async fn switch_device(&self, device_id: &str) -> Result<NativeReceipt, InterconnectError> {
        let normalized = device_id::normalize(Some(device_id)).unwrap_or_default();
        if normalized.trim().is_empty() {
            return Err(InterconnectError::invalid_params("switchDevice 需要 deviceId"));
        }
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let value = host
                .call("interconnect.switchDevice", Some(json!({ "deviceId": normalized })), None)
                .await?;
            Ok(NativeReceipt::from_json(Some(&value)))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    pub async fn remove_device(&self, device_id: &str) -> Result<NativeReceipt, InterconnectError> {
        let normalized = device_id::normalize(Some(device_id)).unwrap_or_default();
        if normalized.trim().is_empty() {
            return Err(InterconnectError::invalid_params("removeDevice 需要 deviceId"));
        }
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let value = host
                .call("interconnect.removeDevice", Some(json!({ "deviceId": normalized })), None)
                .await?;
            Ok(NativeReceipt::from_json(Some(&value)))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    pub async fn add_device_qr(&self) -> Result<AddDeviceQrSession, InterconnectError> {
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let value = host.call("interconnect.requestAddDeviceQr", None, None).await?;
            Ok(AddDeviceQrSession::from_json(Some(&value)))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    pub async fn cancel_add_device_qr(&self, session_id: &str) -> Result<NativeReceipt, InterconnectError> {
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let value = host
                .call("interconnect.cancelAddDeviceQr", Some(json!({ "sessionId": session_id })), None)
                .await?;
            Ok(NativeReceipt::from_json(Some(&value)))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    pub async fn ring_device(&self, device_id: &str, ring: bool) -> Result<NativeReceipt, InterconnectError> {
        let native = device_id::for_native(Some(device_id)).unwrap_or_default();
        if native.trim().is_empty() {
            return Err(InterconnectError::invalid_params("ringDevice 需要 deviceId"));
        }
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let method = if ring { "interconnect.ringDevice" } else { "interconnect.stopRing" };
            let value = host.call(method, Some(json!({ "deviceId": native })), None).await?;
            Ok(NativeReceipt::from_json(Some(&value)))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    pub async fn device_battery(&self, device_id: &str) -> Result<DeviceBattery, InterconnectError> {
        let native = device_id::for_native(Some(device_id)).unwrap_or_default();
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let value = host
                .call("interconnect.getDeviceBatteryLevel", Some(json!({ "deviceId": native })), None)
                .await?;
            DeviceBattery::from_json(Some(&value))
                .ok_or_else(|| InterconnectError::new(errors::NATIVE_OPERATION_FAILED, "宿主没有返回设备电量"))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    // ---------------------------------------------------------------- 妙享桌面

    pub async fn shared_desktop_status(&self) -> Result<SharedDesktopStatus, InterconnectError> {
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let value = host.call("interconnect.getSharedDesktopStatus", None, None).await?;
            Ok(SharedDesktopStatus::from_json(Some(&value)))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    pub fn supports_shared_desktop(&self) -> bool {
        self.active().is_some_and(|host| host.screen_share_installed)
            && self.is_host_implemented("interconnect.openSharedDesktop")
    }

    pub async fn open_shared_desktop(&self, device_id: &str) -> Result<NativeReceipt, InterconnectError> {
        let native = device_id::for_native(Some(device_id)).unwrap_or_default();
        if native.trim().is_empty() {
            return Err(InterconnectError::invalid_params("openSharedDesktop 需要 deviceId"));
        }
        let active = self.require_active()?;
        self.set_shared_desktop_requested(true);
        let result = if let Some(host) = active.native.as_ref() {
                         let value = host
                             .call("interconnect.openSharedDesktop", Some(json!({ "deviceId": native })), None)
                             .await?;
                         Ok(NativeReceipt::from_json(Some(&value)))
                     } else {
                         return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
                     };
        if result.is_err() {
            self.set_shared_desktop_requested(false);
        }
        result
    }

    pub async fn activate_shared_desktop(&self, device_id: &str) -> Result<NativeReceipt, InterconnectError> {
        let native = device_id::for_native(Some(device_id)).unwrap_or_default();
        if native.trim().is_empty() {
            return Err(InterconnectError::invalid_params("activateSharedDesktop 需要 deviceId"));
        }
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let value = host
                .call(
                    "interconnect.activateSharedDesktop",
                    Some(json!({ "deviceId": native })),
                    None,
                )
                .await?;
            Ok(NativeReceipt::from_json(Some(&value)))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    pub async fn disconnect_shared_desktop(&self, reason: Option<&str>) -> Result<NativeReceipt, InterconnectError> {
        let active = self.require_active()?;
        let result = if let Some(host) = active.native.as_ref() {
                         let params = reason.map(|reason| json!({ "reason": reason })).unwrap_or_else(|| json!({}));
                         let value = host.call("interconnect.disconnectSharedDesktop", Some(params), None).await?;
                         Ok(NativeReceipt::from_json(Some(&value)))
                     } else {
                         return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
                     };
        self.set_shared_desktop_requested(false);
        result
    }

    pub async fn send_back_navigation(&self) -> Result<bool, InterconnectError> {
        let active = self.require_active()?;
        let Some(host) = &active.native else {
            return Ok(false);
        };
        if !self.is_host_implemented("interconnect.sendNavigationCommand") {
            return Ok(false);
        }
        let down = self
            .native_try(
                host,
                "interconnect.sendNavigationCommand",
                Some(json!({ "command": "back", "down": true })),
            )
            .await;
        if down.is_none() {
            return Ok(false);
        }
        let _ = self
            .native_try(
                host,
                "interconnect.sendNavigationCommand",
                Some(json!({ "command": "back", "down": false })),
            )
            .await;
        Ok(true)
    }

    // ---------------------------------------------------------------- 特性设置

    pub async fn feature_settings(&self) -> Result<FeatureSettings, InterconnectError> {
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let value = host.call("interconnect.getFeatureSettings", None, None).await?;
            Ok(FeatureSettings::from_json(Some(&value)))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    pub async fn set_feature_setting(&self, key: &str, value: Value) -> Result<NativeReceipt, InterconnectError> {
        if key.trim().is_empty() {
            return Err(InterconnectError::invalid_params("setFeatureSetting 需要 key"));
        }
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let reply = host
                .call(
                    "interconnect.setFeatureSetting",
                    Some(json!({ "key": key, "value": value })),
                    None,
                )
                .await?;
            Ok(NativeReceipt::from_json(Some(&reply)))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    pub async fn reset_shared_desktop_shortcuts(&self) -> Result<NativeReceipt, InterconnectError> {
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let value = host.call("interconnect.resetSharedDesktopShortcuts", None, None).await?;
            Ok(NativeReceipt::from_json(Some(&value)))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    pub async fn open_file_transfer_folder(&self) -> Result<NativeReceipt, InterconnectError> {
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let value = host.call("interconnect.openFileTransferFolder", None, None).await?;
            Ok(NativeReceipt::from_json(Some(&value)))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    pub async fn get_file_transfer_folder(&self) -> Result<String, InterconnectError> {
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let value = host.call("interconnect.getFileTransferFolder", None, None).await?;
            Ok(jstr(value.get("folder")).unwrap_or_default())
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    pub async fn set_file_transfer_folder(&self, folder: &str) -> Result<NativeReceipt, InterconnectError> {
        if folder.trim().is_empty() {
            return Err(InterconnectError::invalid_params("setFileTransferFolder 需要 folder"));
        }
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let value = host
                .call("interconnect.setFileTransferFolder", Some(json!({ "folder": folder })), None)
                .await?;
            Ok(NativeReceipt::from_json(Some(&value)))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    pub async fn get_local_device_name(&self) -> Result<String, InterconnectError> {
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let value = host.call("interconnect.getLocalDeviceName", None, None).await?;
            Ok(jstr(value.get("name")).unwrap_or_default())
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    pub async fn set_local_device_name(&self, name: &str) -> Result<NativeReceipt, InterconnectError> {
        if name.trim().is_empty() {
            return Err(InterconnectError::invalid_params("setLocalDeviceName 需要 name"));
        }
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let value = host
                .call("interconnect.setLocalDeviceName", Some(json!({ "name": name })), None)
                .await?;
            Ok(NativeReceipt::from_json(Some(&value)))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    // ---------------------------------------------------------------- 文件互传

    pub async fn file_transfer_status(&self) -> Result<FileTransferStatus, InterconnectError> {
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let value = host.call("interconnect.getFileTransferStatus", None, None).await?;
            Ok(FileTransferStatus::decode_status(Some(&value)).unwrap_or_default())
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    pub async fn send_file_transfer(&self, device_id: &str, file_paths: &[String]) -> Result<NativeReceipt, InterconnectError> {
        let normalized = device_id::normalize(Some(device_id)).unwrap_or_default();
        if normalized.trim().is_empty() {
            return Err(InterconnectError::invalid_params("sendFileTransfer 需要 deviceId"));
        }
        if file_paths.is_empty() {
            return Err(InterconnectError::invalid_params("sendFileTransfer 至少需要一个文件"));
        }
        validate_file_paths(file_paths)?;

        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            if let Ok(status) = self.file_transfer_status().await {
                if status.is_busy_for(&normalized) {
                    return Ok(NativeReceipt {
                        accepted: false,
                        operation_id: None,
                        reason: Some("FILE_TRANSFER_DEVICE_BUSY".into()),
                    });
                }
            }
            let _ = self
                .native_try(host, "interconnect.requestLocationPermission", Some(json!({})))
                .await;
            let value = host
                .call(
                    "interconnect.sendFileTransfer",
                    Some(json!({ "deviceId": normalized, "filePaths": file_paths })),
                    None,
                )
                .await?;
            Ok(NativeReceipt::from_json(Some(&value)))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    pub async fn respond_to_transfer(&self, operation_id: &str, accept: bool, device_id: Option<&str>) -> Result<NativeReceipt, InterconnectError> {
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let mut payload = json!({ "operationId": operation_id, "accept": accept });
            if let Some(device) = device_id {
                payload["deviceId"] = json!(device);
            }
            let value = host.call("interconnect.respondToTransfer", Some(payload), None).await?;
            Ok(NativeReceipt::from_json(Some(&value)))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    pub async fn cancel_file_transfer(&self, operation_id: Option<&str>) -> Result<NativeReceipt, InterconnectError> {
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let params = operation_id.map(|id| json!({ "operationId": id })).unwrap_or_else(|| json!({}));
            let value = host.call("interconnect.cancelFileTransfer", Some(params), None).await?;
            Ok(NativeReceipt::from_json(Some(&value)))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    pub async fn cancel_receive_transfer(&self, operation_id: &str, device_id: Option<&str>) -> Result<NativeReceipt, InterconnectError> {
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            if self.is_host_implemented("interconnect.cancelReceiveTransfer") {
                let mut payload = json!({ "operationId": operation_id });
                if let Some(device) = device_id {
                    payload["deviceId"] = json!(device);
                }
                match host.call("interconnect.cancelReceiveTransfer", Some(payload), None).await {
                    Ok(value) => return Ok(NativeReceipt::from_json(Some(&value))),
                    Err(error) if error.code == errors::METHOD_NOT_FOUND => {
                        self.mark_unimplemented("interconnect.cancelReceiveTransfer");
                    }
                    Err(error) => return Err(error),
                }
            }
            self.respond_to_transfer(operation_id, false, device_id).await
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    pub async fn refresh_file_transfer_discovery(&self) -> Result<Option<NativeReceipt>, InterconnectError> {
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let value = self
                .native_try(host, "interconnect.refreshFileTransferDiscovery", Some(json!({})))
                .await;
            Ok(value.map(|value| NativeReceipt::from_json(Some(&value))))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    // ---------------------------------------------------------------- 最近应用

    pub async fn recent_apps(&self, device_id: &str) -> Result<Vec<RecentApp>, InterconnectError> {
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let mut payload = json!({});
            if let Some(native_id) = device_id::for_native(Some(device_id)) {
                if !native_id.trim().is_empty() {
                    payload["deviceId"] = json!(native_id);
                }
            }
            let value = host.call("interconnect.getRecentApps", Some(payload), None).await?;
            Ok(RecentApp::list_from_json(Some(&value)))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    pub async fn open_recent_app(&self, device_id: &str, app_id: &str) -> Result<NativeReceipt, InterconnectError> {
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let native_id = device_id::for_native(Some(device_id)).unwrap_or_else(|| device_id.to_string());
            let value = host
                .call(
                    "interconnect.openRecentApp",
                    Some(json!({ "deviceId": native_id, "appId": app_id })),
                    None,
                )
                .await?;
            Ok(NativeReceipt::from_json(Some(&value)))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    pub async fn disconnect_recent_app(&self, device_id: &str, app_id: Option<&str>) -> Result<NativeReceipt, InterconnectError> {
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let native_id = device_id::for_native(Some(device_id)).unwrap_or_else(|| device_id.to_string());
            let mut payload = json!({ "deviceId": native_id });
            if let Some(app_id) = app_id.filter(|id| !id.trim().is_empty()) {
                payload["appId"] = json!(app_id);
            }
            let value = host.call("interconnect.disconnectRecentApp", Some(payload), None).await?;
            Ok(NativeReceipt::from_json(Some(&value)))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    // ---------------------------------------------------------------- 环境 / 网络

    pub async fn check_env(&self) -> Result<CheckEnvStatus, InterconnectError> {
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let value = host.call("interconnect.checkEnv", None, None).await?;
            Ok(CheckEnvStatus::from_json(Some(&value)))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }

    pub async fn network_status(&self) -> Result<NetworkStatus, InterconnectError> {
        let active = self.require_active()?;
        if let Some(host) = active.native.as_ref() {
            let value = host.call("interconnect.getNetworkStatus", None, None).await?;
            Ok(NetworkStatus::from_json(Some(&value)))
        } else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "尚未连接互联服务"));
        }
    }
}

fn validate_file_paths(paths: &[String]) -> Result<(), InterconnectError> {
    for path in paths {
        let trimmed = path.trim();
        if trimmed.is_empty() {
            return Err(InterconnectError::invalid_params("文件路径为空"));
        }
        let path_ref = std::path::Path::new(trimmed);
        let metadata = match std::fs::metadata(path_ref) {
            Ok(metadata) => metadata,
            Err(_) => {
                return Err(InterconnectError::invalid_params(format!("文件不存在或不可读：{trimmed}")));
            }
        };
        if metadata.is_dir() {
            return Err(InterconnectError::invalid_params(format!("不支持发送文件夹：{trimmed}")));
        }
        if let Some(name) = path_ref.file_name().and_then(|name| name.to_str()) {
            if name.chars().any(|c| matches!(c, '<' | '>' | ':' | '"' | '|' | '?' | '*')) {
                return Err(InterconnectError::invalid_params(format!("文件名含非法字符：{name}")));
            }
        }
    }
    Ok(())
}

/// 原生事件（互联契约 topic）→ 会话事件。
pub fn decode_native_event(topic: &str, payload: &Value) -> Option<SessionEvent> {
    match topic {
        "interconnect.deviceListChanged" => Some(SessionEvent::DevicesChanged(Device::list_from_json(Some(payload)))),
        "interconnect.fileTransferDeviceListChanged" => {
            Some(SessionEvent::FileTransferDevicesChanged(Device::list_from_json(Some(payload))))
        }
        "interconnect.transferProgress" => {
            // 进度事件来自 HC 原生
            decode_progress_event(payload).map(SessionEvent::TransferProgress).or_else(|| {
                Some(SessionEvent::Unhandled {
                    topic: topic.to_string(),
                    payload: payload.clone(),
                })
            })
        }
        "interconnect.transferArrived" => match TransferArrival::decode(Some(payload)) {
            Some(arrival) => Some(SessionEvent::TransferArrived(arrival)),
            None => Some(SessionEvent::Unhandled {
                topic: topic.to_string(),
                payload: payload.clone(),
            }),
        },
        "interconnect.sharedDesktopStatus" => {
            Some(SessionEvent::SharedDesktopStatus(SharedDesktopStatus::from_json(Some(payload))))
        }
        "interconnect.ringStatusChanged" => Some(SessionEvent::RingStatus(RingStatus::from_json(Some(payload)))),
        "interconnect.deviceBatteryChanged" => DeviceBattery::from_json(Some(payload)).map(SessionEvent::DeviceBattery),
        "interconnect.recentAppsChanged" => Some(SessionEvent::RecentAppsChanged {
            device_id: jstr(payload.get("deviceId")).unwrap_or_default(),
            apps: RecentApp::list_from_json(payload.get("apps")),
        }),
        "interconnect.addDeviceQrStatusChanged" => {
            Some(SessionEvent::AddDeviceQrStatus(AddDeviceQrStatus::from_json(Some(payload))))
        }
        "interconnect.accountChanged" => Some(SessionEvent::AccountChanged(AccountStatus::from_json(Some(payload)))),
        "interconnect.nativeError" => Some(SessionEvent::NativeError(NativeError::from_json(Some(payload)))),
        "interconnect.transferHotspotConfirmRequired" => Some(SessionEvent::HotspotConfirmRequired(decode_hotspot(payload))),
        _ => Some(SessionEvent::Unhandled {
            topic: topic.to_string(),
            payload: payload.clone(),
        }),
    }
}

fn decode_hotspot(payload: &Value) -> HotspotTransferEvent {
    HotspotTransferEvent {
        operation_id: jstr(payload.get("operationId")).unwrap_or_default(),
        device_id: jstr(payload.get("deviceId")),
        role: jstr(payload.get("role")),
        success: payload.get("success").and_then(|value| value.as_bool()),
        error: jstr(payload.get("error")),
        task_id: jstr(payload.get("taskId")),
        nounce: ji32(payload.get("nounce")),
        channel: ji32(payload.get("channel")),
    }
}

fn decode_progress_event(payload: &Value) -> Option<TransferProgress> {
    if !payload.is_object() {
        return None;
    }
    let task_id = jstr(payload.get("taskId"));
    let operation_id = jstr(payload.get("operationId")).or_else(|| task_id.clone());
    if operation_id.as_deref().map(str::trim).unwrap_or("").is_empty()
        && task_id.as_deref().map(str::trim).unwrap_or("").is_empty()
    {
        return None;
    }
    Some(TransferProgress {
        operation_id,
        native_task_id: task_id,
        device_id: jstr(payload.get("deviceId")),
        direction: normalize_token(jstr(payload.get("direction")), "send"),
        status: normalize_token(jstr(payload.get("status")), "running"),
        progress: util::jf64(payload.get("progress")),
        current_size: ji64(payload.get("currentSize")),
        total_size: ji64(payload.get("totalSize")),
        file_count: ji32(payload.get("fileCount")),
        file_name: jstr(payload.get("fileName")),
        file_type: jstr(payload.get("fileType")),
        error: jstr(payload.get("error")).or_else(|| jstr(payload.get("message"))),
        message: jstr(payload.get("message")),
    })
}

fn normalize_token(value: Option<String>, fallback: &str) -> String {
    match value.map(|text| text.trim().to_lowercase()) {
        Some(text) if !text.is_empty() => text,
        _ => fallback.to_string(),
    }
}

#[allow(dead_code)]
fn _keep_imports_used(value: &Value) {
    let _ = jarray(value.get("files"));
    let _ = jbool(Some(value));
    let _ = text_of(Some(value));
    let mut map: HashMap<String, String> = HashMap::new();
    map.clear();
}
