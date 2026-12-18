//! 文件接收收件箱：到达事件、waiting 快照补齐与 accept / reject 都收敛到这里，
//! 页面只负责展示与转发命令。

use super::models::{Device, TransferProgress};
use super::session::InterconnectSession;
use std::collections::{HashMap, HashSet};
use std::sync::{Arc, Mutex};

#[derive(Clone, Debug, PartialEq)]
pub struct PendingTransfer {
    pub operation_id: String,
    pub device_id: Option<String>,
    pub file_count: i32,
    pub file_name: Option<String>,
}

impl PendingTransfer {
    pub fn incoming_text(&self, device_names: &HashMap<String, String>) -> String {
        let device_name = device_names
            .get(self.device_id.as_deref().unwrap_or(""))
            .cloned()
            .filter(|name| !name.trim().is_empty())
            .unwrap_or_else(|| match self.device_id.as_deref() {
                Some(id) if !id.trim().is_empty() => id.to_string(),
                _ => "设备".to_string(),
            });
        match self.file_name.as_deref().filter(|name| !name.trim().is_empty()) {
            Some(file_name) => format!("{device_name} 请求发送 {} 个文件：{file_name}", self.file_count),
            None => format!("{device_name} 请求发送 {} 个文件", self.file_count),
        }
    }
}

#[derive(Default)]
struct Inner {
    pending: Option<PendingTransfer>,
    incoming_text: String,
    status_message: String,
    handled: HashSet<String>,
    completed_notified: HashSet<String>,
    device_names: HashMap<String, String>,
}

pub struct FileTransferInbox {
    inner: Mutex<Inner>,
}

impl FileTransferInbox {
    pub fn new() -> Self {
        Self {
            inner: Mutex::new(Inner::default()),
        }
    }

    pub fn pending(&self) -> Option<PendingTransfer> {
        self.inner.lock().unwrap_or_else(|p| p.into_inner()).pending.clone()
    }

    pub fn incoming_text(&self) -> String {
        self.inner.lock().unwrap_or_else(|p| p.into_inner()).incoming_text.clone()
    }

    pub fn status_message(&self) -> String {
        self.inner.lock().unwrap_or_else(|p| p.into_inner()).status_message.clone()
    }

    pub fn set_status_message(&self, message: impl Into<String>) {
        self.inner.lock().unwrap_or_else(|p| p.into_inner()).status_message = message.into();
    }

    /// 记录设备名（用于待确认请求的说明文案）。
    pub fn on_devices(&self, devices: &[Device]) {
        let mut inner = self.inner.lock().unwrap_or_else(|p| p.into_inner());
        for device in devices {
            inner
                .device_names
                .insert(device.id.clone(), device.display_name());
        }
    }

    /// 从到达事件或状态快照登记待确认请求；同一 operationId 不重复提示。
    /// 返回 `Some(PendingTransfer)` 表示这是新请求且应通知界面。
    pub fn adopt(
        &self,
        operation_id: Option<&str>,
        device_id: Option<&str>,
        file_name: Option<&str>,
        file_count: i32,
        notify: bool,
    ) -> Option<PendingTransfer> {
        let operation_id = operation_id?.trim();
        if operation_id.is_empty() {
            return None;
        }
        let mut inner = self.inner.lock().unwrap_or_else(|p| p.into_inner());
        if inner.handled.contains(operation_id) {
            return None;
        }
        if let Some(current) = inner.pending.as_ref() {
            if current.operation_id == operation_id {
                return None;
            }
        }

        let pending = PendingTransfer {
            operation_id: operation_id.to_string(),
            device_id: device_id.map(str::to_string),
            file_count: file_count.max(1),
            file_name: file_name
                .map(str::trim)
                .filter(|name| !name.is_empty())
                .map(str::to_string),
        };
        let incoming_text = pending.incoming_text(&inner.device_names);
        super::log::info(format!(
            "收到互传请求：{}（operation={operation_id}）",
            incoming_text
        ));
        inner.pending = Some(pending.clone());
        inner.incoming_text = incoming_text;
        inner.status_message = "有新的传输请求待确认".into();
        if notify {
            Some(pending)
        } else {
            None
        }
    }

    /// 接受 / 拒绝当前请求；返回原生是否受理。
    pub async fn respond(&self, session: &Arc<InterconnectSession>, accept: bool) -> bool {
        let Some(pending) = self.pending() else {
            self.set_status_message(
                session
                    .last_error()
                    .unwrap_or_else(|| "没有待确认的传输请求".into()),
            );
            return false;
        };
        if !session.is_connected() {
            self.set_status_message(session.last_error().unwrap_or_else(|| "尚未连接互联服务".into()));
            return false;
        }

        match session
            .respond_to_transfer(&pending.operation_id, accept, pending.device_id.as_deref())
            .await
        {
            Ok(receipt) if receipt.accepted => {
                self.set_status_message(if accept { "已接受传输" } else { "已拒绝传输" });
                super::log::info(format!(
                    "传输应答：{}（operation={}）",
                    if accept { "接受" } else { "拒绝" },
                    pending.operation_id
                ));
                let mut inner = self.inner.lock().unwrap_or_else(|p| p.into_inner());
                inner.handled.insert(pending.operation_id.clone());
                inner.pending = None;
                true
            }
            Ok(receipt) => {
                let reason = receipt.reason.unwrap_or_else(|| "原生未受理".into());
                self.set_status_message(format!(
                    "{}失败：{reason}",
                    if accept { "接受" } else { "拒绝" }
                ));
                false
            }
            Err(error) => {
                self.set_status_message(format!(
                    "{}失败：{}",
                    if accept { "接受" } else { "拒绝" },
                    error.message
                ));
                false
            }
        }
    }

    /// 取消一个已到达但尚未开始的接收任务。
    pub async fn cancel_receive(&self, session: &Arc<InterconnectSession>) -> bool {
        let Some(pending) = self.pending() else {
            return false;
        };
        if !session.is_connected() {
            return false;
        }
        match session
            .cancel_receive_transfer(&pending.operation_id, pending.device_id.as_deref())
            .await
        {
            Ok(receipt) if receipt.accepted => {
                self.set_status_message("已取消接收");
                let mut inner = self.inner.lock().unwrap_or_else(|p| p.into_inner());
                inner.handled.insert(pending.operation_id.clone());
                inner.pending = None;
                true
            }
            Ok(receipt) => {
                self.set_status_message(format!(
                    "取消接收失败：{}",
                    receipt.reason.unwrap_or_else(|| "原生未受理".into())
                ));
                false
            }
            Err(error) => {
                self.set_status_message(format!("取消接收失败：{}", error.message));
                false
            }
        }
    }

    /// 传输完成通知解析：按 operationId 去重。返回（设备名，文件名，大小，方向）。
    pub fn take_completed(&self, progress: &TransferProgress) -> Option<(String, Option<String>, i64, String)> {
        let operation_id = progress.operation_id.as_deref()?.trim();
        if operation_id.is_empty() {
            return None;
        }
        {
            let mut inner = self.inner.lock().unwrap_or_else(|p| p.into_inner());
            if !inner.completed_notified.insert(operation_id.to_string()) {
                return None;
            }
        }
        let inner = self.inner.lock().unwrap_or_else(|p| p.into_inner());
        let mut device_name = progress
            .device_id
            .as_deref()
            .and_then(|id| inner.device_names.get(id))
            .cloned()
            .unwrap_or_default();
        if device_name.trim().is_empty() {
            if let Some(device_id) = progress.device_id.as_deref() {
                if let Some((_, name)) = inner
                    .device_names
                    .iter()
                    .find(|(key, _)| super::device_id::are_equivalent(Some(key.as_str()), Some(device_id)))
                {
                    device_name = name.clone();
                }
            }
        }
        if device_name.trim().is_empty() {
            device_name = match progress.device_id.as_deref() {
                Some(id) if !id.trim().is_empty() => id.to_string(),
                _ => "对方设备".to_string(),
            };
        }
        let size = progress.total_size.or(progress.current_size).unwrap_or(0);
        Some((
            device_name,
            progress.file_name.clone(),
            size,
            progress.direction.clone(),
        ))
    }

    /// 已处理 / 已通知集合清理（退出登录或重建收件箱时不需要，仅保留接口）。
    pub fn clear_pending(&self) {
        let mut inner = self.inner.lock().unwrap_or_else(|p| p.into_inner());
        inner.pending = None;
    }
}

/// 「对方发来、等本端确认」的传输：方向必须是 receive，状态必须是 waiting / pending。
pub fn is_incoming_waiting(direction: &str, status: &str) -> bool {
    direction.trim().eq_ignore_ascii_case("receive")
        && matches!(status.trim().to_ascii_lowercase().as_str(), "waiting" | "pending")
}

/// 完成状态判定。
pub fn is_completed_status(status: &str) -> bool {
    matches!(
        status.trim().to_ascii_lowercase().as_str(),
        "completed" | "done" | "success"
    )
}
