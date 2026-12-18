//! 会话层事件：原生宿主通知 / 请求结果统一收敛成这组事件，由后端状态机转发给界面。

use super::models::*;
use serde_json::Value;

#[derive(Clone, Debug)]
pub enum SessionEvent {
    StateChanged,
    DevicesChanged(Vec<Device>),
    FileTransferDevicesChanged(Vec<Device>),
    TransferProgress(TransferProgress),
    TransferArrived(TransferArrival),
    HotspotConfirmRequired(HotspotTransferEvent),
    SharedDesktopStatus(SharedDesktopStatus),
    RingStatus(RingStatus),
    DeviceBattery(DeviceBattery),
    RecentAppsChanged { device_id: String, apps: Vec<RecentApp> },
    AddDeviceQrStatus(AddDeviceQrStatus),
    NativeError(NativeError),
    HostUpdateChecked(Option<Value>),
    AccountChanged(AccountStatus),
    Unhandled { topic: String, payload: Value },
}
