//! 主界面根视图：持有全部服务与界面状态，驱动会话初始化、事件泵与周期刷新。

use crate::backend::clipboard_sync::{ClipboardSyncService, ClipboardSyncSnapshot};
use crate::backend::clipboard_content::{self, ClipboardContentPreview};
use crate::backend::environment::{self, EnvironmentSnapshot, ProductInfo};
use crate::backend::errors::InterconnectError;
use crate::backend::events::SessionEvent;
use crate::backend::firewall::{self, FirewallInboundStatus};
use crate::backend::hotkey::HotkeyService;
use crate::backend::inbox::{self, FileTransferInbox, PendingTransfer};
use crate::backend::log;
use crate::backend::models::*;
use crate::backend::notifications::{NotificationCenter, NotificationEntry, CATEGORY_TRANSFER};
use crate::backend::platform;
use crate::backend::session::{BackendKind, InterconnectSession};
use crate::backend::settings::AppSettings;
use crate::backend::tray::{TrayEvent, TrayService};
use crate::backend::updater::{self, UpdateCheckResult};
use crate::backend::util::format_bytes;
use crate::ui::control_center::{CcCommand, CcShared};
use crate::ui::theme::{argb, Theme};
use crate::ui::widgets::{self, icon, tfont};
use gpui::prelude::*;
use gpui::*;
use std::future::Future;
use std::sync::Arc;
use std::time::{Duration, Instant};

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Page {
    Overview,
    Transfers,
    Screen,
    Clipboard,
    Environment,
    Notifications,
    Logs,
    Settings,
}

impl Page {
    pub fn title(self) -> &'static str {
        match self {
            Self::Overview => "设备互联",
            Self::Transfers => "小米互传",
            Self::Screen => "妙享桌面",
            Self::Clipboard => "剪贴板",
            Self::Environment => "运行环境",
            Self::Notifications => "通知",
            Self::Logs => "日志",
            Self::Settings => "设置",
        }
    }

    pub fn icon(self, dark: bool) -> &'static str {
        match (self, dark) {
            (Self::Overview, false) => "icons/btnicon/Light/head.svg",
            (Self::Overview, true) => "icons/btnicon/Dark/head.svg",
            (Self::Transfers, false) => "icons/btnicon/Light/MiDrop.svg",
            (Self::Transfers, true) => "icons/btnicon/Dark/MiDrop.svg",
            (Self::Screen, false) => "icons/btnicon/Light/SmartShareDesktop.svg",
            (Self::Screen, true) => "icons/btnicon/Dark/SmartShareDesktop.svg",
            (Self::Clipboard, false) => "icons/btnicon/Light/Clipboard.svg",
            (Self::Clipboard, true) => "icons/btnicon/Dark/Clipboard.svg",
            (Self::Environment, false) => "icons/btnicon/Light/TaskManager.svg",
            (Self::Environment, true) => "icons/btnicon/Dark/TaskManager.svg",
            (Self::Notifications, false) => "icons/btnicon/Light/Notebook.svg",
            (Self::Notifications, true) => "icons/btnicon/Dark/Notebook.svg",
            (Self::Logs, false) => "icons/btnicon/Light/Notebook.svg",
            (Self::Logs, true) => "icons/btnicon/Dark/Notebook.svg",
            (Self::Settings, false) => "icons/btnicon/Light/Equipment-Edit.svg",
            (Self::Settings, true) => "icons/btnicon/Dark/Equipment-Edit.svg",
        }
    }
}

#[derive(Clone, Debug, PartialEq)]
pub enum Dialog {
    None,
    IncomingTransfer,
    CancelTransfer,
    QrCode,
}

pub struct Root {
    pub theme: Theme,
    pub settings: AppSettings,
    pub session: Arc<InterconnectSession>,
    pub rt: tokio::runtime::Handle,
    pub notifications: Arc<NotificationCenter>,
    pub clipboard_sync: Arc<ClipboardSyncService>,
    pub inbox: Arc<FileTransferInbox>,
    pub hotkey: HotkeyService,
    hotkey_pressed_rx: async_channel::Receiver<()>,
    pub tray: TrayService,
    tray_rx: async_channel::Receiver<TrayEvent>,
    events_rx: async_channel::Receiver<SessionEvent>,
    pub main_window: AnyWindowHandle,
    pub cc_window: Option<AnyWindowHandle>,
    pub cc_shared: Arc<CcShared>,
    cc_cmd_rx: async_channel::Receiver<CcCommand>,
    cc_cmd_tx: async_channel::Sender<CcCommand>,

    pub page: Page,
    pub connected: bool,
    pub backend_name: String,
    pub status_text: String,
    pub last_error: Option<String>,
    pub devices: Vec<Device>,
    pub device_detail: bool,
    pub transfer_options: bool,
    pub history_expanded: bool,
    pub nearby_open: bool,
    pub screen_options: bool,
    pub advanced: bool,
    cc_preview: bool,
    responding: bool,
    pub show_preview: bool,
    pub qr_image: Option<Arc<RenderImage>>,
    pending_qr_events: Option<Vec<AddDeviceQrStatus>>,
    pub uninstall_target: Option<String>,
    pub device_switcher_open: bool,
    pub account: Option<AccountStatus>,
    connection_revision: u64,
    account_revision: u64,
    account_timer: Option<Task<()>>,
    pub feature_settings: Option<FeatureSettings>,
    pub environment: Option<EnvironmentSnapshot>,
    pub firewall: FirewallInboundStatus,
    pub shared_desktop: SharedDesktopStatus,
    pub ring_status: Option<RingStatus>,
    pub transfers: Vec<TransferProgress>,
    pub pending_transfer: Option<PendingTransfer>,
    pub inbox_text: String,
    pub inbox_status: String,
    pub clipboard_preview: ClipboardContentPreview,
    pub clipboard_snapshot: ClipboardSyncSnapshot,
    pub hotkey_status: String,
    pub hotkey_registered: bool,
    pub update_result: Option<UpdateCheckResult>,
    pub update_checking: bool,
    pub logs: Vec<(String, SharedString)>,
    pub notification_list: ListState,
    pub notification_entries: Vec<NotificationEntry>,
    pub toast: Option<(String, bool)>,
    toast_until: Option<Instant>,
    toast_timer: Option<Task<()>>,
    clipboard_fallback: bool,
    pub dialog: Dialog,
    pub qr_session: Option<AddDeviceQrSession>,
    pub qr_status: Option<AddDeviceQrStatus>,
    pub recent_apps: Option<Vec<RecentApp>>,
    pub screen_message: String,
    pub env_message: String,
    pub transfer_message: String,
    pub local_device_name: String,
    pub folder_message: String,
    pub env_busy: bool,
    pub update_checking_done: bool,
}

impl Root {
    #[allow(clippy::too_many_arguments)]
    pub fn new(
        cx: &mut Context<Self>,
        main_window: AnyWindowHandle,
        settings: AppSettings,
        session: Arc<InterconnectSession>,
        rt: tokio::runtime::Handle,
        notifications: Arc<NotificationCenter>,
        clipboard_sync: Arc<ClipboardSyncService>,
        inbox: Arc<FileTransferInbox>,
        hotkey: HotkeyService,
        hotkey_pressed_rx: async_channel::Receiver<()>,
        tray: TrayService,
        tray_rx: async_channel::Receiver<TrayEvent>,
        events_rx: async_channel::Receiver<SessionEvent>,
    ) -> Self {
        let theme = Theme::from_settings(&settings);
        let snapshot = clipboard_sync.snapshot();
        let (cc_cmd_tx, cc_cmd_rx) = async_channel::unbounded::<CcCommand>();
        let cc_shared = Arc::new(CcShared::new(&theme));
        let hotkey_status = hotkey.status();
        let entries = notifications.entries();
        let connected = session.is_connected();
        let status_text = session.status_text();
        let last_error = session.last_error();
        let backend_name = backend_display(session.backend_kind()).to_string();

        let mut root = Self {
            theme,
            hotkey_status: hotkey_status.1,
            hotkey_registered: hotkey_status.0,
            settings,
            session,
            rt,
            notifications,
            clipboard_sync,
            inbox,
            hotkey,
            hotkey_pressed_rx,
            tray,
            tray_rx,
            events_rx,
            main_window,
            cc_window: None,
            cc_shared,
            cc_cmd_rx,
            cc_cmd_tx,
            page: Page::Overview,
            transfer_options: false,
            history_expanded: false,
            nearby_open: false,
            screen_options: false,
            advanced: false,
            cc_preview: false,
            responding: false,
            show_preview: false,
            qr_image: None,
            pending_qr_events: None,
            uninstall_target: None,
            connected,
            backend_name,
            status_text,
            last_error,
            devices: Vec::new(),
            device_detail: false,
            device_switcher_open: false,
            account: None,
            connection_revision: 0,
            account_revision: 0,
            account_timer: None,
            feature_settings: None,
            environment: None,
            firewall: FirewallInboundStatus::unavailable(),
            shared_desktop: SharedDesktopStatus::default(),
            ring_status: None,
            transfers: Vec::new(),
            pending_transfer: None,
            inbox_text: String::new(),
            inbox_status: String::new(),
            clipboard_preview: ClipboardContentPreview {
                kind: "empty".into(),
                text: "剪贴板为空".into(),
                meta: "空".into(),
                has_content: false,
            },
            clipboard_snapshot: snapshot,
            update_result: None,
            update_checking: false,
            logs: Vec::new(),
            notification_list: ListState::new(entries.len(), ListAlignment::Top, px(100.)),
            notification_entries: entries,
            toast: None,
            toast_until: None,
            toast_timer: None,
            clipboard_fallback: false,
            dialog: Dialog::None,
            qr_session: None,
            qr_status: None,
            recent_apps: None,
            screen_message: String::new(),
            env_message: String::new(),
            transfer_message: String::new(),
            local_device_name: String::new(),
            folder_message: String::new(),
            env_busy: false,
            update_checking_done: false,
        };
        root.start(cx);
        root
    }

    pub fn start(&mut self, cx: &mut Context<Self>) {
        // 会话事件泵
        let rx = self.events_rx.clone();
        cx.spawn(async move |this, cx| {
            while let Ok(event) = rx.recv().await {
                let alive = this.update(cx, |this, cx| {
                    this.apply_event(event, cx);
                    cx.notify();
                });
                if alive.is_err() {
                    break;
                }
            }
        })
        .detach();

        let tray = self.tray_rx.clone();
        cx.spawn(async move |this, cx| {
            while let Ok(event) = tray.recv().await {
                if this.update(cx, |this, cx| this.handle_tray(event, cx)).is_err() {
                    break;
                }
            }
        }).detach();

        let commands = self.cc_cmd_rx.clone();
        cx.spawn(async move |this, cx| {
            while let Ok(command) = commands.recv().await {
                if this.update(cx, |this, cx| {
                    this.handle_cc_command(command, cx);
                    this.push_cc(cx);
                    cx.notify();
                }).is_err() {
                    break;
                }
            }
        }).detach();

        let keys = self.hotkey_pressed_rx.clone();
        cx.spawn(async move |this, cx| {
            while keys.recv().await.is_ok() {
                while keys.try_recv().is_ok() {}
                if this.update(cx, |this, cx| this.toggle_clipboard(cx)).is_err() {
                    break;
                }
            }
        }).detach();

        // 宿主可能漏发接收请求，保留低频状态核对。
        cx.spawn(async move |this, cx| {
            loop {
                cx.background_executor().timer(Duration::from_secs(5)).await;
                let Ok(request) = this.update(cx, |this, cx| {
                    if this.clipboard_fallback || this.clipboard_preview.kind == "busy" {
                        this.clipboard_changed(cx);
                    }
                    (this.connected && this.pending_transfer.is_none())
                        .then(|| (this.rt.clone(), this.session.clone(), this.connection_revision))
                }) else { break };
                let Some((rt, session, revision)) = request else { continue };
                let Ok(Ok(status)) = rt.spawn(async move { session.file_transfer_status().await }).await else {
                    continue;
                };
                if this.update(cx, |this, cx| {
                    if !this.connected || this.connection_revision != revision || this.pending_transfer.is_some() {
                        return;
                    }
                    if let Some(item) = status.transfers.iter().find(|item| {
                        inbox::is_incoming_waiting(&item.direction, &item.status)
                    }) {
                        let _ = this.inbox.adopt(
                            item.operation_id.as_deref(), item.device_id.as_deref(),
                            item.file_name.as_deref(), item.file_count.unwrap_or(0), true,
                        );
                    }
                    this.sync_inbox(cx);
                }).is_err() {
                    break;
                }
            }
        }).detach();

        // 连接会话（tokio 运行时里跑命名管道 / RPC）
        let session = self.session.clone();
        self.rt.spawn(async move {
            session.initialize().await;
        });

        // 初始信息
        self.refresh_environment(cx);
        self.refresh_notifications();
        self.refresh_clipboard_preview();

        // 快捷键
        let shortcut = self.settings.interconnect.clipboard_toggle_shortcut.clone();
        let (registered, status) = self.hotkey.apply(Some(&shortcut));
        self.hotkey_registered = registered;
        self.hotkey_status = status;

        if self.settings.check_updates_on_startup {
            self.check_updates(cx);
        }

        self.push_cc(cx);
    }

    // ------------------------------------------------------------------ 通用异步任务桥

    pub fn run_task<F, T, H>(cx: &mut Context<Root>, rt: &tokio::runtime::Handle, fut: F, handler: H)
    where
        F: Future<Output = T> + Send + 'static,
        T: Send + 'static,
        H: FnOnce(&mut Root, T, &mut Context<Root>) + 'static,
    {
        let (tx, rx) = async_channel::bounded::<T>(1);
        rt.spawn(async move {
            let value = fut.await;
            let _ = tx.send(value).await;
        });
        cx.spawn(async move |this, cx| {
            if let Ok(value) = rx.recv().await {
                let _ = this.update(cx, |this, cx| {
                    handler(this, value, cx);
                    this.push_cc(cx);
                    cx.notify();
                });
            }
        })
        .detach();
    }

    pub fn toast(&mut self, text: impl Into<String>, error: bool) {
        self.toast = Some((text.into(), error));
        self.toast_until = Some(Instant::now() + Duration::from_millis(3400));
    }

    fn refresh_notifications(&mut self) {
        self.notification_entries = self.notifications.entries();
    }

    pub fn refresh_clipboard_preview(&mut self) {
        if self.preview_visible() {
            self.clipboard_preview = clipboard_content::read(4);
        } else {
            self.clipboard_preview = ClipboardContentPreview::default();
            clipboard_content::clear_cache();
        }
    }

    fn preview_visible(&self) -> bool {
        (self.page == Page::Clipboard && self.show_preview) || self.cc_preview
    }

    pub fn ordered_transfers(&self) -> impl Iterator<Item = &TransferProgress> {
        self.transfers.iter().filter(|p| !p.is_finished())
            .chain(self.transfers.iter().filter(|p| p.is_finished()))
    }

    fn record_transfer(&mut self, mut next: TransferProgress) {
        let existing = self.transfers.iter().position(|old| {
            if let (Some(a), Some(b)) = (&old.operation_id, &next.operation_id) {
                return !a.is_empty() && a == b;
            }
            old.native_task_id.as_ref().is_some_and(|id| !id.is_empty()
                && Some(id) == next.native_task_id.as_ref()
                && old.device_id == next.device_id && old.direction == next.direction)
        });
        if let Some(index) = existing {
            if self.transfers[index].is_finished() && !next.is_finished() {
                return;
            }
            let old = self.transfers.remove(index);
            next.operation_id = next.operation_id.or(old.operation_id);
            next.native_task_id = next.native_task_id.or(old.native_task_id);
        }
        self.transfers.insert(0, next);
        if self.transfers.len() > 50 {
            let mut finished = 0;
            self.transfers.retain(|item| {
                if !item.is_finished() { return true; }
                finished += 1;
                finished <= 50
            });
        }
    }

    // ------------------------------------------------------------------ 事件

    pub fn apply_event(&mut self, event: SessionEvent, cx: &mut Context<Self>) {
        match event {
            SessionEvent::StateChanged => {
                self.connection_revision += 1;
                self.account_revision += 1;
                self.account = None;
                self.account_timer = None;
                self.connected = self.session.is_connected();
                self.status_text = self.session.status_text();
                self.last_error = self.session.last_error();
                self.backend_name = backend_display(self.session.backend_kind()).to_string();
                if self.connected {
                    self.clipboard_sync.set_connected(true);
                    self.refresh_devices(cx);
                    self.refresh_features(cx);
                    self.refresh_shared_desktop(cx);
                    self.refresh_environment(cx);
                    let svc = self.clipboard_sync.clone();
                    Self::run_task(
                        cx,
                        &self.rt,
                        async move { svc.refresh().await },
                        |this, snapshot, _cx| {
                            this.clipboard_snapshot = snapshot;
                        },
                    );
                } else {
                    self.clipboard_sync.set_connected(false);
                    self.clipboard_snapshot = self.clipboard_sync.snapshot();
                    if let Some(error) = self.last_error.clone().filter(|e| !e.is_empty()) {
                        log::warn(format!("互联服务未连接：{error}"));
                    }
                }
                self.push_cc(cx);
            }
            SessionEvent::DevicesChanged(devices) => {
                self.apply_devices(devices, cx);
            }
            SessionEvent::FileTransferDevicesChanged(devices) => {
                self.apply_devices(devices, cx);
            }
            SessionEvent::TransferProgress(progress) => {
                self.record_transfer(progress.clone());

                if inbox::is_completed_status(&progress.status) {
                    if let Some((device_name, file_name, size, direction)) =
                        self.inbox.take_completed(&progress)
                    {
                        let file_text = file_name.unwrap_or_else(|| "文件".into());
                        let action = if direction.eq_ignore_ascii_case("receive") {
                            "接收完成"
                        } else {
                            "发送完成"
                        };
                        let body = format!("{device_name} · {file_text} · {}", format_bytes(size));
                        if self.settings.interconnect.notify_on_transfer {
                            self.notifications.add(
                                CATEGORY_TRANSFER,
                                &format!("{action}"),
                                &body,
                            );
                            self.refresh_notifications();
                        }
                        self.toast(format!("{action}：{body}"), false);
                    }
                }

                if inbox::is_incoming_waiting(&progress.direction, &progress.status) {
                    if let Some(pending) = self.inbox.adopt(
                        progress.operation_id.as_deref(),
                        progress.device_id.as_deref(),
                        progress.file_name.as_deref(),
                        progress.file_count.unwrap_or(0),
                        true,
                    ) {
                        self.on_transfer_arrived(pending, cx);
                    }
                }
                self.push_cc(cx);
            }
            SessionEvent::TransferArrived(arrival) => {
                if let Some(pending) = self.inbox.adopt(
                    Some(arrival.operation_id.as_str()),
                    arrival.device_id.as_deref(),
                    arrival.file_name.as_deref(),
                    arrival.file_count,
                    true,
                ) {
                    self.on_transfer_arrived(pending, cx);
                }
            }
            SessionEvent::SharedDesktopStatus(status) => {
                self.shared_desktop = status;
                self.push_cc(cx);
            }
            SessionEvent::RingStatus(status) => {
                let text = match status.status.as_str() {
                    "ringing" | "started" | "playing" => "设备正在响铃".to_string(),
                    "stopped" | "done" | "success" => "已停止响铃".to_string(),
                    "failed" | "error" => format!(
                        "响铃失败：{}",
                        status.error.clone().unwrap_or_else(|| "原生返回错误".into())
                    ),
                    other => format!("响铃状态：{other}"),
                };
                self.toast(text, matches!(status.status.as_str(), "failed" | "error"));
                self.ring_status = Some(status);
            }
            SessionEvent::DeviceBattery(battery) => {
                if let Some(device) = self
                    .devices
                    .iter_mut()
                    .find(|d| d.id.eq_ignore_ascii_case(&battery.device_id))
                {
                    device.battery_level = battery.level;
                    device.charging = battery.charging;
                }
            }
            SessionEvent::AccountChanged(account) => {
                if self.connected && account.has_login_state {
                    self.account_revision += 1;
                    self.apply_account(Some(account), cx);
                } else if self.connected {
                    self.refresh_account(cx);
                }
                self.push_cc(cx);
            }
            SessionEvent::RecentAppsChanged { device_id, apps } => {
                if let Some(selected) = self.selected_device() {
                    if selected.id.eq_ignore_ascii_case(&device_id) {
                        self.recent_apps = Some(apps);
                    }
                }
            }
            SessionEvent::AddDeviceQrStatus(status) => {
                // 宿主可能先推送二维码，随后才返回请求的会话 ID。
                if let Some(events) = &mut self.pending_qr_events {
                    if events.len() < 32 {
                        events.push(status);
                    }
                    return;
                }
                let Some(session) = self.qr_session.as_mut() else { return };
                if session.session_id != status.session_id {
                    return;
                }
                if !status.qr_value.is_empty() {
                    session.qr_value.clone_from(&status.qr_value);
                    session.qr_kind.clone_from(&status.qr_kind);
                    self.qr_image = Self::encode_qr(&session.qr_kind, &session.qr_value);
                }
                self.qr_status = Some(status.clone());
                if status.status == "confirmed" || status.status == "success" || status.status == "done" {
                    self.dialog = Dialog::None;
                    self.qr_session = None;
                    self.qr_image = None;
                    self.toast("已添加设备", false);
                    self.refresh_devices(cx);
                } else if status.status == "expired" || status.status == "failed" || status.status == "cancelled" {
                    let reason = status
                        .error_message
                        .clone()
                        .unwrap_or_else(|| "二维码已失效".into());
                    self.dialog = Dialog::None;
                    self.qr_session = None;
                    self.qr_image = None;
                    self.toast(format!("添加设备失败：{reason}"), true);

                }
            }
            SessionEvent::HotspotConfirmRequired(event) => {
                log::info(format!("热点直连确认事件：operation={}", event.operation_id));
            }
            SessionEvent::NativeError(error) => {
                let message = match error.message.clone() {
                    Some(message) if !message.trim().is_empty() => format!("{}：{message}", error.code),
                    _ => error.code.clone(),
                };
                self.toast(message, true);
            }
            SessionEvent::HostUpdateChecked(_) | SessionEvent::Unhandled { .. } => {}
        }
    }

    fn on_transfer_arrived(&mut self, pending: PendingTransfer, cx: &mut Context<Self>) {
        self.pending_transfer = Some(pending.clone());
        self.inbox_text = self.inbox.incoming_text();
        self.inbox_status = self.inbox.status_message();
        self.dialog = Dialog::IncomingTransfer;
        let title = "收到互传请求";
        if self.settings.interconnect.notify_on_transfer {
            self.notifications
                .add(CATEGORY_TRANSFER, title, &self.inbox_text);
            self.refresh_notifications();
        }
        self.toast(self.inbox_text.clone(), false);
        self.push_cc(cx);
    }

    fn apply_devices(&mut self, devices: Vec<Device>, cx: &mut Context<Self>) {
        self.devices = devices;
        self.inbox.on_devices(&self.devices);
        if let Some(selected) = self.devices.iter().find(|d| d.selected) {
            if self.recent_apps.is_some() {
                // 设备切换时清空旧的最近应用列表
            }
            let _ = selected;
        }
        self.push_cc(cx);
    }

    // ------------------------------------------------------------------ 数据刷新

    pub fn selected_device(&self) -> Option<&Device> {
        self.devices
            .iter()
            .find(|d| d.selected)
            .or_else(|| self.devices.first())
    }

    pub fn selected_device_id(&self) -> Option<String> {
        self.selected_device().map(|d| d.id.clone())
    }

    fn apply_account(&mut self, account: Option<AccountStatus>, cx: &mut Context<Self>) {
        let state = account.as_ref().map(|a| a.logged_in);
        if self.account.as_ref().map(|a| a.logged_in) != state {
            log::info(match state {
                Some(true) => "互联宿主账号状态：已登录",
                Some(false) => "互联宿主账号状态：未登录",
                None => "互联宿主账号状态：读取失败或缺少有效登录态",
            });
        }
        // 握手完成时账号可能尚未就绪，之后也可能收不到变更通知。
        let seconds = if state == Some(true) { 30 } else { 5 };
        self.account_timer = Some(cx.spawn(async move |this, cx| {
            cx.background_executor().timer(Duration::from_secs(seconds)).await;
            let _ = this.update(cx, |this, cx| {
                if this.connected {
                    this.refresh_account(cx);
                }
            });
        }));
        self.account = account;
    }

    fn refresh_account(&mut self, cx: &mut Context<Self>) {
        self.account_timer = None;
        self.account_revision += 1;
        let revision = self.account_revision;
        let session = self.session.clone();
        let query = self.rt.spawn(async move { session.account_status().await });
        cx.spawn(async move |this, cx| {
            let account = query.await.ok().and_then(Result::ok).filter(|a| a.has_login_state);
            let _ = this.update(cx, |this, cx| {
                // 旧查询不能覆盖后到的账号通知或新连接的状态。
                if this.account_revision != revision {
                    return;
                }
                let changed = this.account.as_ref().map(|a| (a.logged_in, &a.user_id))
                    != account.as_ref().map(|a| (a.logged_in, &a.user_id));
                this.apply_account(account, cx);
                if changed {
                    this.push_cc(cx);
                    cx.notify();
                }
            });
        }).detach();
    }

    pub fn refresh_devices(&mut self, cx: &mut Context<Self>) {
        if self.connected {
            self.refresh_account(cx);
        }
        let session = self.session.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move { session.list_devices().await.map_err(|e| e.message) },
            |this, result, _cx| match result {
                Ok(devices) => {
                    this.devices = devices;
                    this.inbox.on_devices(&this.devices);
                    this.local_device_name = String::new();
                }
                Err(error) => this.toast(format!("读取设备列表失败：{error}"), true),
            },
        );
    }

    pub fn refresh_features(&mut self, cx: &mut Context<Self>) {
        let session = self.session.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move {
                let settings = session.feature_settings().await.ok();
                let folder = session.get_file_transfer_folder().await.ok();
                let name = session.get_local_device_name().await.ok();
                (settings, folder, name)
            },
            |this, (settings, folder, name), _cx| {
                if let Some(settings) = settings {
                    this.local_device_name = settings.file_transfer_save_directory.clone();
                    this.feature_settings = Some(settings);
                }
                if let Some(folder) = folder.filter(|f| !f.trim().is_empty()) {
                    this.folder_message = format!("当前保存目录：{folder}");
                }
                if let Some(name) = name.filter(|n| !n.trim().is_empty()) {
                    this.local_device_name = name;
                }
            },
        );
    }

    pub fn refresh_shared_desktop(&mut self, cx: &mut Context<Self>) {
        let session = self.session.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move { session.shared_desktop_status().await.ok() },
            |this, status, _cx| {
                if let Some(status) = status {
                    this.shared_desktop = status;
                }
            },
        );
    }

    pub fn refresh_environment(&mut self, cx: &mut Context<Self>) {
        self.env_busy = true;
        // 服务探测与防火墙 COM 枚举都是同步阻塞调用，放到阻塞线程池里执行。
        let fut = async move {
            tokio::task::spawn_blocking(move || {
                let env = environment::probe();
                let firewall = firewall::check(None);
                (env, firewall)
            })
            .await
        };
        Self::run_task(cx, &self.rt, fut, |this, result, _cx| {
            if let Ok((env, firewall)) = result {
                this.environment = Some(env);
                this.firewall = firewall;
            }
            this.env_busy = false;
        });
    }

    pub fn check_updates(&mut self, cx: &mut Context<Self>) {
        if self.update_checking {
            return;
        }
        self.update_checking = true;
        // ureq 是同步 HTTP 客户端（最多阻塞 12 秒），不能占用异步工作线程。
        let fut = async move {
            match tokio::task::spawn_blocking(updater::check).await {
                Ok(result) => result,
                Err(error) => updater::UpdateCheckResult {
                    current_version: updater::CURRENT_VERSION.to_string(),
                    latest_version: updater::CURRENT_VERSION.to_string(),
                    has_update: false,
                    release_url: None,
                    notes: None,
                    error: Some(format!("检查更新失败：{error}")),
                },
            }
        };
        Self::run_task(cx, &self.rt, fut, |this, result, _cx| {
            this.update_checking = false;
            this.update_checking_done = true;
            this.update_result = Some(result);
        });
    }

    pub fn load_logs(&mut self) {
        self.logs = log::read_recent_logs(256 * 1024)
            .into_iter()
            .map(|(name, text)| (name, SharedString::from(text)))
            .collect();
    }

    fn handle_tray(&mut self, event: TrayEvent, cx: &mut Context<Self>) {
        match event {
            TrayEvent::LeftClick => self.toggle_control_center(cx),
            TrayEvent::OpenMain => self.show_main(cx),
            TrayEvent::OpenSettings => {
                self.page = Page::Settings;
                self.show_main(cx);
                cx.notify();
            }
            TrayEvent::ClipboardChanged => self.clipboard_changed(cx),
            TrayEvent::ClipboardListenerFailed => self.clipboard_fallback = true,
            TrayEvent::Exit => cx.quit(),
        }
    }

    fn clipboard_changed(&mut self, cx: &mut Context<Self>) {
        if !self.preview_visible() {
            return;
        }
        let preview = clipboard_content::read(4);
        if preview == self.clipboard_preview {
            return;
        }
        self.clipboard_preview = preview;
        if self.cc_preview {
            self.push_cc(cx);
        }
        if self.show_preview {
            cx.notify();
        }
    }

    fn sync_inbox(&mut self, cx: &mut Context<Self>) {
        let mut dirty = false;
        // 收件箱状态同步到界面
        if self.pending_transfer.is_none() {
            if let Some(pending) = self.inbox.pending() {
                dirty = true;
                self.pending_transfer = Some(pending);
                self.inbox_text = self.inbox.incoming_text();
                if self.dialog == Dialog::None {
                    self.dialog = Dialog::IncomingTransfer;
                }
            }
        }
        let status = self.inbox.status_message();
        if status != self.inbox_status {
            self.inbox_status = status;
            dirty = true;
        }
        if dirty {
            self.push_cc(cx);
            cx.notify();
        }
    }

    // ------------------------------------------------------------------ 窗口 / 控制中心

    pub fn show_main(&mut self, cx: &mut Context<Self>) {
        platform::show_main_window();
        let handle = self.main_window;
        let _ = handle.update(cx, |_, window, _| window.activate_window());
    }

    pub fn toggle_control_center(&mut self, cx: &mut Context<Self>) {
        let mut closed = false;
        if let Some(handle) = self.cc_window.take() {
            if handle
                .update(cx, |_, window, _| window.remove_window())
                .is_ok()
            {
                closed = true;
            }
        }
        if closed {
            self.release_cc();
            return;
        }

        self.write_cc(cx);
        let shared = self.cc_shared.clone();
        let cmd_tx = self.cc_cmd_tx.clone();
        let bounds = cx
            .primary_display()
            .map(|display| {
                let visible = display.visible_bounds();
                let width = px(328.);
                let height = px(568.);
                let margin = px(12.);
                let bottom = px(48.);
                Bounds {
                    origin: point(
                        visible.origin.x + visible.size.width - width - margin,
                        visible.origin.y + visible.size.height - height - bottom,
                    ),
                    size: gpui::size(width, height),
                }
            })
            .unwrap_or_else(|| Bounds::centered(None, gpui::size(px(328.), px(568.)), cx));

        let task = cx.open_window(
            WindowOptions {
                window_bounds: Some(WindowBounds::Windowed(bounds)),
                titlebar: Some(TitlebarOptions {
                    title: Some("小米互联控制中心".into()),
                    appears_transparent: true,
                    ..Default::default()
                }),
                window_background: WindowBackgroundAppearance::Transparent,
                is_resizable: false,
                is_minimizable: false,
                focus: true,
                show: true,
                ..Default::default()
            },
            move |_window, cx| {
                cx.new(|cx| crate::ui::control_center::ControlCenter::new(cx, shared, cmd_tx))
            },
        );
        cx.spawn(async move |this, cx| {
            if let Ok(handle) = task.await {
                let any: AnyWindowHandle = handle.into();
                let _ = this.update(cx, |this, _cx| {
                    this.cc_window = Some(any);
                    this.push_cc(_cx);
                });
            }
        })
        .detach();
    }

    fn handle_cc_command(&mut self, command: CcCommand, cx: &mut Context<Self>) {
        match command {
            CcCommand::OpenMain => {
                self.close_control_center(cx);
                self.show_main(cx);
            }
            CcCommand::OpenPage(page) => {
                self.page = page;
                if page == Page::Environment {
                    self.refresh_environment(cx);
                }
                self.close_control_center(cx);
                self.show_main(cx);
            }
            CcCommand::CloseControlCenter => self.close_control_center(cx),
            CcCommand::Preview(visible) => {
                self.cc_preview = visible && self.cc_window.is_some();
                self.refresh_clipboard_preview();
            }
            CcCommand::ToggleClipboard => self.toggle_clipboard(cx),
            CcCommand::RefreshClipboard => self.refresh_clipboard(cx),
            CcCommand::SetClipboardShortcut(value) => self.set_clipboard_shortcut(&value, cx),
            CcCommand::Quit => cx.quit(),
            CcCommand::ChooseFiles => {
                self.page = Page::Transfers;
                self.close_control_center(cx);
                self.show_main(cx);
                self.choose_files(cx);
            }
            CcCommand::SendFiles(paths) => self.send_files(paths, cx),
            CcCommand::OpenSharedDesktop => {
                if let Some(device_id) = self.screen_target_id() {
                    self.open_shared_desktop(device_id, cx);
                }
            }
            CcCommand::ActivateSharedDesktop => self.activate_shared_desktop(cx),
            CcCommand::DisconnectSharedDesktop => self.disconnect_shared_desktop(cx),
            CcCommand::SendBackNavigation => self.send_back_navigation(cx),
            CcCommand::RefreshRecentApps => self.recent_apps_refresh(cx),
            CcCommand::OpenRecentApp(device_id, app_id) => {
                self.open_recent_app(device_id, app_id, cx)
            }
            CcCommand::RingDevice => {
                if let Some(device) = self.selected_device().cloned() {
                    let active = self
                        .ring_status
                        .as_ref()
                        .map(|s| s.device_id == device.id && matches!(s.status.as_str(), "ringing" | "started" | "playing"))
                        .unwrap_or(false);
                    self.ring_device(device.id, !active, cx);
                }
            }
            CcCommand::SwitchDevice(device_id) => self.switch_device(device_id, cx),
            CcCommand::RefreshDevices => self.refresh_devices(cx),
            CcCommand::RefreshDiscovery => self.refresh_discovery(cx),
            CcCommand::RefreshTransferStatus => self.refresh_transfer_status(cx),
            CcCommand::CancelTransfer(operation_id) => self.cancel_transfer(operation_id, cx),
            CcCommand::RespondTransfer(accept) => self.respond_transfer(accept, cx),
            CcCommand::CancelReceive => self.cancel_receive(cx),
            CcCommand::ClearFinishedTransfers => {
                self.transfers.retain(|progress| !progress.is_finished());
                self.push_cc(cx);
                cx.notify();
            }
            CcCommand::OpenSaveFolder => self.open_save_folder(),
            CcCommand::CheckEnv => self.check_env(cx),
            CcCommand::NetworkStatus => self.network_status(cx),
            CcCommand::RefreshEnvironment => self.refresh_environment(cx),

            CcCommand::FirewallFix => self.run_firewall_action(
                crate::backend::firewall::FirewallElevatedAction::AllowAndUnblock,
                cx,
            ),
        }
    }

    fn close_control_center(&mut self, cx: &mut Context<Self>) {
        self.release_cc();
        if let Some(handle) = self.cc_window.take() {
            let _ = handle.update(cx, |_, window, _| window.remove_window());
        }
    }

    /// 把当前状态写入控制中心共享快照并通知其重绘。
    pub fn push_cc(&mut self, cx: &mut Context<Self>) {
        if self.cc_window.is_some() {
            self.write_cc(cx);
        }
    }

    fn release_cc(&mut self) {
        self.cc_preview = false;
        self.cc_shared = Arc::new(CcShared::new(&self.theme));
        self.refresh_clipboard_preview();
    }

    fn write_cc(&mut self, cx: &mut Context<Self>) {
        let selected = self.selected_device().cloned();
        let shared_desktop_active = self.shared_desktop_active();
        let clipping_effective = self.clipboard_snapshot.effective;
        let account_name = self.account_name_text();
        let account_logged_in = self.account.as_ref().is_some_and(|a| a.logged_in);
        let clipboard_shortcut = self.settings.interconnect.clipboard_toggle_shortcut.clone();
        let hotkey_status = self.hotkey_status.clone();
        let shared_desktop_message = self.screen_message.clone();
        let recent_apps = self.recent_apps.clone();
        let transfers = self.ordered_transfers().take(8).cloned().collect();
        let pending_transfer = self.pending_transfer.clone();
        let inbox_text = self.inbox_text.clone();
        let inbox_status = self.inbox_status.clone();
        let transfer_message = self.transfer_message.clone();
        let save_folder = self.settings.effective_transfer_save_directory();
        let local_device_name = self.local_device_name.clone();
        let environment = self.environment.clone();
        let firewall = self.firewall.clone();
        let env_message = self.env_message.clone();
        let env_busy = self.env_busy;
        let clipboard_preview = if self.cc_preview {
            self.clipboard_preview.clone()
        } else {
            ClipboardContentPreview::default()
        };
        self.cc_shared.update(|shared| {
            shared.theme = self.theme.clone();
            shared.connected = self.connected;
            shared.status_text = self.status_text.clone();
            shared.backend_name = self.backend_name.clone();
            shared.devices = self.devices.clone();
            shared.selected = selected;
            shared.clipboard_enabled = self.clipboard_snapshot.enabled;
            shared.clipboard_effective = clipping_effective;
            shared.clipboard_status = self.clipboard_snapshot.tray_status_text.clone();
            shared.clipboard_preview = clipboard_preview;
            shared.clipboard_shortcut = clipboard_shortcut;
            shared.hotkey_status = hotkey_status;
            shared.shared_desktop_active = shared_desktop_active;
            shared.screen_unavailable = self.screen_unavailable();
            shared.shared_desktop_status = self.shared_desktop.status.clone();
            shared.shared_desktop_message = shared_desktop_message;
            shared.recent_apps = recent_apps;
            shared.account_name = account_name;
            shared.account_logged_in = account_logged_in;
            shared.device_count = self.devices.len();
            shared.transfer_count = self.transfers.len();
            shared.transfers = transfers;
            shared.pending_transfer = pending_transfer;
            shared.inbox_text = inbox_text;
            shared.inbox_status = inbox_status;
            shared.transfer_message = transfer_message;
            shared.save_folder = save_folder;
            shared.local_device_name = local_device_name;
            shared.environment = environment;
            shared.firewall = firewall;
            shared.env_message = env_message;
            shared.env_busy = env_busy;
        });
        if let Some(handle) = self.cc_window {
            let _ = handle.update(cx, |_, window, _cx| {
                window.refresh();
            });
        }
    }

    // ------------------------------------------------------------------ 业务动作

    pub fn toggle_clipboard(&mut self, cx: &mut Context<Self>) {
        let svc = self.clipboard_sync.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move {
                svc.toggle().await;
                svc.snapshot()
            },
            |this, snapshot, _cx| {
                this.clipboard_snapshot = snapshot;
                this.toast(this.clipboard_snapshot.status_text.clone(), false);
                this.refresh_clipboard_preview();
                this.push_cc(_cx);
            },
        );
    }

    pub fn refresh_clipboard(&mut self, cx: &mut Context<Self>) {
        let svc = self.clipboard_sync.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move { svc.refresh().await },
            |this, snapshot, cx| {
                this.clipboard_snapshot = snapshot;
                this.refresh_clipboard_preview();
                this.push_cc(cx);
            },
        );
    }

    pub fn switch_device(&mut self, device_id: String, cx: &mut Context<Self>) {
        let session = self.session.clone();
        let id = device_id.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move {
                let result = session.switch_device(&id).await;
                (id, result)
            },
            |this, (id, result), cx| match result {
                Ok(receipt) if receipt.accepted => {
                    for device in this.devices.iter_mut() {
                        device.selected = device.id.eq_ignore_ascii_case(&id);
                    }
                    this.toast("已切换当前设备", false);
                    this.refresh_shared_desktop(cx);
                    this.push_cc(cx);
                }
                Ok(receipt) => this.toast(
                    format!("切换设备失败：{}", receipt.reason.unwrap_or_else(|| "原生未受理".into())),
                    true,
                ),
                Err(error) => this.toast(format!("切换设备失败：{}", error.message), true),
            },
        );
    }

    pub fn remove_device(&mut self, device_id: String, cx: &mut Context<Self>) {
        let session = self.session.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move {
                let result = session.remove_device(&device_id).await;
                result
            },
            |this, result, cx| match result {
                Ok(receipt) if receipt.accepted => {
                    this.toast("已移除设备", false);
                    this.device_detail = false;
                    this.refresh_devices(cx);
                }
                Ok(receipt) => this.toast(
                    format!("移除设备失败：{}", receipt.reason.unwrap_or_else(|| "原生未受理".into())),
                    true,
                ),
                Err(error) => this.toast(format!("移除设备失败：{}", error.message), true),
            },
        );
    }

    pub fn ring_device(&mut self, device_id: String, ring: bool, cx: &mut Context<Self>) {
        let session = self.session.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move {
                let result = session.ring_device(&device_id, ring).await;
                (ring, result)
            },
            |this, (ring, result), _cx| match result {
                Ok(receipt) if receipt.accepted => {
                    this.toast(if ring { "已开始响铃查找设备" } else { "已停止响铃" }, false);
                }
                Ok(receipt) => this.toast(
                    format!(
                        "{}失败：{}",
                        if ring { "响铃" } else { "停止响铃" },
                        receipt.reason.unwrap_or_else(|| "原生未受理".into())
                    ),
                    true,
                ),
                Err(error) => this.toast(format!("响铃失败：{}", error.message), true),
            },
        );
    }

    pub fn add_device_qr(&mut self, cx: &mut Context<Self>) {
        if self.pending_qr_events.is_some() || self.qr_session.is_some() {
            return;
        }
        self.pending_qr_events = Some(Vec::new());
        let session = self.session.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move { session.add_device_qr().await },
            |this, result, cx| {
                let events = this.pending_qr_events.take().unwrap_or_default();
                match result {
                    Ok(qr) => {
                        this.qr_image = Self::encode_qr(&qr.qr_kind, &qr.qr_value);
                        this.qr_session = Some(qr);
                        this.qr_status = None;
                        this.dialog = Dialog::QrCode;
                        for event in events {
                            this.apply_event(SessionEvent::AddDeviceQrStatus(event), cx);
                        }
                    }
                    Err(error) => this.toast(format!("获取二维码失败：{}", error.message), true),
                }
            },
        );
    }

    pub fn cancel_add_device_qr(&mut self, cx: &mut Context<Self>) {
        self.qr_image = None;
        if let Some(qr) = self.qr_session.take() {
            let session = self.session.clone();
            let session_id = qr.session_id.clone();
            Self::run_task(
                cx,
                &self.rt,
                async move { session.cancel_add_device_qr(&session_id).await },
                |this, result, _cx| {
                    if let Err(error) = result {
                        this.toast(format!("取消添加设备失败：{}", error.message), true);
                    }
                },
            );
        }
        self.qr_status = None;
        self.dialog = Dialog::None;
    }

    pub fn respond_transfer(&mut self, accept: bool, cx: &mut Context<Self>) {
        if self.responding || self.pending_transfer.is_none() {
            return;
        }
        self.responding = true;
        let session = self.session.clone();
        let inbox = self.inbox.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move {
                let ok = inbox.respond(&session, accept).await;
                (accept, ok, inbox.status_message(), inbox.pending())
            },
            |this, (_accept, ok, message, pending), cx| {
                this.responding = false;
                this.inbox_status = message.clone();
                if ok {
                    this.pending_transfer = None;
                    this.dialog = Dialog::None;
                    this.toast(message, false);
                    this.refresh_transfer_status(cx);
                } else {
                    this.toast(message, true);
                    if pending.is_none() {
                        this.pending_transfer = None;
                        this.dialog = Dialog::None;
                    }
                }
                this.push_cc(cx);
            },
        );
    }

    pub fn cancel_receive(&mut self, cx: &mut Context<Self>) {
        let session = self.session.clone();
        let inbox = self.inbox.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move {
                let ok = inbox.cancel_receive(&session).await;
                (ok, inbox.status_message(), inbox.pending())
            },
            |this, (ok, message, pending), cx| {
                this.inbox_status = message.clone();
                if ok {
                    this.pending_transfer = None;
                    this.toast(message, false);
                } else {
                    this.toast(message, true);
                }
                if pending.is_none() {
                    this.pending_transfer = None;
                }
                this.dialog = Dialog::None;
                this.push_cc(cx);
            },
        );
    }

    pub fn refresh_transfer_status(&mut self, cx: &mut Context<Self>) {
        let session = self.session.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move { session.file_transfer_status().await },
            |this, result, _cx| match result {
                Ok(status) => {
                    // 无编号行只来自状态快照，整批替换以保留同名并发任务。
                    this.transfers.retain(|p| p.operation_id.is_some() || p.native_task_id.is_some());
                    for item in status.transfers.into_iter().rev() {
                        let progress = TransferProgress {
                            operation_id: item.operation_id.filter(|id| !id.trim().is_empty()),
                            native_task_id: None,
                            device_id: item.device_id.clone(),
                            direction: item.direction.clone(),
                            status: item.status.clone(),
                            progress: item.progress,
                            current_size: item.current_size,
                            total_size: item.total_size,
                            file_count: item.file_count,
                            file_name: item.file_name.clone(),
                            file_type: item.file_type.clone(),
                            error: item.message.clone(),
                            message: item.message.clone(),
                        };
                        this.record_transfer(progress);
                    }
                }
                Err(error) => this.transfer_message = format!("读取传输状态失败：{}", error.message),
            },
        );
    }

    fn encode_qr(kind: &str, value: &str) -> Option<Arc<RenderImage>> {
        if value.trim().is_empty() {
            return None;
        }
        if kind.eq_ignore_ascii_case("image") || value.starts_with("data:image/") {
            use base64::Engine;
            let data = value.split_once(',').map_or(value, |(_, data)| data);
            if data.len() > 4 * 1024 * 1024 {
                return None;
            }
            let bytes = base64::engine::general_purpose::STANDARD.decode(data).ok()?;
            let mut reader = ::image::ImageReader::new(std::io::Cursor::new(bytes)).with_guessed_format().ok()?;
            let mut limits = ::image::Limits::default();
            limits.max_image_width = Some(2048);
            limits.max_image_height = Some(2048);
            reader.limits(limits);
            let mut pixels = reader.decode().ok()?.into_rgba8();
            // GPUI 的 RenderImage 使用 BGRA。
            for pixel in pixels.pixels_mut() {
                pixel.0.swap(0, 2);
            }
            return Some(Arc::new(RenderImage::new([::image::Frame::new(pixels)])));
        }
        let code = qrcode::QrCode::new(value.as_bytes()).ok()?;
        let width = code.width();
        let side = width + 8;
        let scale = 768 / side;
        let size = (side * scale) as u32;
        let pixels = ::image::RgbaImage::from_fn(size, size, |x, y| {
            let x = x as usize / scale;
            let y = y as usize / scale;
            let dark = (4..width + 4).contains(&x) && (4..width + 4).contains(&y)
                && code[(x - 4, y - 4)] == qrcode::Color::Dark;
            let c = if dark { 0 } else { 255 };
            ::image::Rgba([c, c, c, 255])
        });
        Some(Arc::new(RenderImage::new([::image::Frame::new(pixels)])))
    }

    pub fn choose_files(&mut self, cx: &mut Context<Self>) {
        let Some(target) = self.selected_device_id() else {
            self.toast("请先选择接收设备", true);
            return;
        };
        let result = cx.prompt_for_paths(PathPromptOptions {
            files: true,
            directories: false,
            multiple: true,
            prompt: Some("选择要发送的文件".into()),
        });
        cx.spawn(async move |this, cx| {
            let paths = result.await;
            let _ = this.update(cx, |this, cx| {
                match paths {
                    Ok(Ok(Some(files))) if this.selected_device_id().as_ref() == Some(&target) => {
                        this.send_files(files.into_iter().map(|p| p.to_string_lossy().into_owned()).collect(), cx);
                    }
                    Ok(Ok(Some(_))) => this.toast("目标设备已切换，请重新选择文件", true),
                    Ok(Ok(None)) => return,
                    _ => this.toast("无法打开文件选择器", true),
                }
                cx.notify();
            });
        }).detach();
    }

    pub fn send_files(&mut self, paths: Vec<String>, cx: &mut Context<Self>) {
        if paths.is_empty() {
            return;
        }
        let Some(device) = self.selected_device().cloned() else {
            self.toast("没有可接收文件的设备", true);
            return;
        };
        if !self.connected || !device.online {
            self.toast("目标设备已离线，请重新选择", true);
            return;
        }
        if !device.capabilities.file_transfer {
            self.toast("当前设备不支持小米互传", true);
            return;
        }
        let session = self.session.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move {
                let result = session.send_file_transfer(&device.id, &paths).await;
                result
            },
            |this, result, _cx| match result {
                Ok(receipt) if receipt.accepted => {
                    this.transfer_message = "已发送文件".into();
                    this.toast("已发送文件", false);
                }
                Ok(receipt) => {
                    let message = format!(
                        "发送文件失败：{}",
                        receipt.reason.unwrap_or_else(|| "原生未受理".into())
                    );
                    this.transfer_message = message.clone();
                    this.toast(message, true);
                }
                Err(error) => {
                    let message = format!("发送文件失败：{}", error.message);
                    this.transfer_message = message.clone();
                    this.toast(message, true);
                }
            },
        );
    }

    pub fn cancel_transfer(&mut self, operation_id: Option<String>, cx: &mut Context<Self>) {
        let session = self.session.clone();
        let cancel_id = operation_id.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move { session.cancel_file_transfer(cancel_id.as_deref()).await },
            move |this, result, _cx| match result {
                Ok(receipt) if receipt.accepted => {
                    this.transfers.retain(|t| {
                        Some(t.operation_id.clone()) != Some(operation_id.clone())
                            || operation_id.is_none()
                    });
                    this.dialog = Dialog::None;
                    this.toast("已取消传输", false);
                }
                Ok(receipt) => this.toast(
                    format!("取消传输失败：{}", receipt.reason.unwrap_or_else(|| "原生未受理".into())),
                    true,
                ),
                Err(error) => this.toast(format!("取消传输失败：{}", error.message), true),
            },
        );
    }

    pub fn refresh_discovery(&mut self, cx: &mut Context<Self>) {
        let session = self.session.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move {
                let result = session.refresh_file_transfer_discovery().await;
                result
            },
            |this, result, _cx| match result {
                Ok(_) => this.toast("已刷新附近设备", false),
                Err(error) => this.toast(format!("刷新设备失败：{}", error.message), true),
            },
        );
    }

    pub fn set_save_folder_default(&mut self, cx: &mut Context<Self>) {
        let session = self.session.clone();
        let folder = self.settings.effective_transfer_save_directory();
        let folder_text = folder.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move { session.set_file_transfer_folder(&folder).await },
            move |this, result, _cx| match result {
                Ok(receipt) if receipt.accepted => {
                    this.folder_message = format!("已把保存目录同步为：{folder_text}");
                    this.toast("已更新保存目录", false);
                }
                Ok(receipt) => this.toast(
                    format!("更新保存目录失败：{}", receipt.reason.unwrap_or_else(|| "原生未受理".into())),
                    true,
                ),
                Err(error) => this.toast(format!("更新保存目录失败：{}", error.message), true),
            },
        );
    }

    pub fn open_save_folder(&mut self) {
        let folder = self
            .family_save_folder()
            .unwrap_or_else(|| self.settings.effective_transfer_save_directory());
        platform::open_folder(&folder);
    }

    pub fn family_save_folder(&self) -> Option<String> {
        self.feature_settings
            .as_ref()
            .map(|s| s.file_transfer_save_directory.clone())
            .filter(|s| !s.trim().is_empty())
    }

    pub fn sync_local_device_name(&mut self, cx: &mut Context<Self>) {
        let name = self.local_device_name.trim().to_string();
        if name.is_empty() {
            self.toast("设备名不能为空", true);
            return;
        }
        let session = self.session.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move { session.set_local_device_name(&name).await },
            |this, result, _cx| match result {
                Ok(receipt) if receipt.accepted => this.toast("已更新本机设备名", false),
                Ok(receipt) => this.toast(
                    format!("更新设备名失败：{}", receipt.reason.unwrap_or_else(|| "原生未受理".into())),
                    true,
                ),
                Err(error) => this.toast(format!("更新设备名失败：{}", error.message), true),
            },
        );
    }

    pub fn recent_apps_refresh(&mut self, cx: &mut Context<Self>) {
        let Some(device_id) = self.selected_device_id() else {
            return;
        };
        let session = self.session.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move { session.recent_apps(&device_id).await },
            |this, result, _cx| match result {
                Ok(apps) => this.recent_apps = Some(apps),
                Err(error) => this.toast(format!("读取最近应用失败：{}", error.message), true),
            },
        );
    }

    pub fn open_recent_app(&mut self, device_id: String, app_id: String, cx: &mut Context<Self>) {
        let session = self.session.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move { session.open_recent_app(&device_id, &app_id).await },
            |this, result, _cx| match result {
                Ok(receipt) if receipt.accepted => {}
                Ok(receipt) => this.toast(
                    format!("打开应用失败：{}", receipt.reason.unwrap_or_else(|| "原生未受理".into())),
                    true,
                ),
                Err(error) => this.toast(format!("打开应用失败：{}", error.message), true),
            },
        );
    }

    pub fn screen_unavailable(&self) -> Option<&'static str> {
        if !self.connected {
            Some("互联服务未连接")
        } else if let Some(device) = self.selected_device() {
            if !device.capabilities.shared_desktop {
                Some("当前设备不支持妙享桌面")
            } else if !self.session.supports_shared_desktop() {
                Some("当前互联服务未提供妙享桌面组件")
            } else if !device.online {
                Some("当前设备离线")
            } else {
                None
            }
        } else {
            Some("未选择设备")
        }
    }

    pub fn screen_target_id(&self) -> Option<String> {
        self.selected_device_id().filter(|_| self.screen_unavailable().is_none())
    }

    pub fn shared_desktop_active(&self) -> bool {
        matches!(
            self.shared_desktop.status.as_str(),
            "open" | "connected" | "streaming" | "opened" | "active" | "running"
        )
    }

    pub fn shared_desktop_status_text(&self) -> String {
        match self.shared_desktop.status.as_str() {
            "open" | "connected" | "streaming" | "opened" | "active" | "running" => "妙享桌面进行中".into(),
            "closed" | "disconnected" | "stopped" | "" => "妙享桌面未打开".into(),
            other => format!("妙享桌面状态：{other}"),
        }
    }

    pub fn open_shared_desktop(&mut self, device_id: String, cx: &mut Context<Self>) {
        if let Some(reason) = self.screen_unavailable() {
            self.toast(reason, true);
            return;
        }
        if self.selected_device_id().as_deref() != Some(device_id.as_str()) {
            self.toast("当前设备已切换，请重新打开妙享桌面", true);
            return;
        }
        let session = self.session.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move {
                let result = session.open_shared_desktop(&device_id).await;
                result
            },
            |this, result, cx| match result {
                Ok(receipt) if receipt.accepted => {
                    this.session.set_shared_desktop_requested(true);
                    this.screen_message = "已请求打开妙享桌面".into();
                    this.toast("已请求打开妙享桌面", false);
                    this.refresh_shared_desktop(cx);
                    this.push_cc(cx);
                }
                Ok(receipt) => {
                    this.screen_message = format!(
                        "打开妙享桌面失败：{}",
                        receipt.reason.unwrap_or_else(|| "原生未受理".into())
                    );
                    this.toast(this.screen_message.clone(), true);
                }
                Err(error) => {
                    this.screen_message = format!("打开妙享桌面失败：{}", error.message);
                    this.toast(this.screen_message.clone(), true);
                }
            },
        );
    }

    pub fn activate_shared_desktop(&mut self, cx: &mut Context<Self>) {
        let Some(device_id) = self.screen_target_id() else {
            self.toast("没有可用的投屏设备", true);
            return;
        };
        let session = self.session.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move { session.activate_shared_desktop(&device_id).await },
            |this, result, _cx| match result {
                Ok(receipt) if receipt.accepted => {
                    this.screen_message = "已激活妙享桌面".into();
                }
                Ok(receipt) => this.toast(
                    format!("激活失败：{}", receipt.reason.unwrap_or_else(|| "原生未受理".into())),
                    true,
                ),
                Err(error) => this.toast(format!("激活失败：{}", error.message), true),
            },
        );
    }

    pub fn disconnect_shared_desktop(&mut self, cx: &mut Context<Self>) {
        let session = self.session.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move { session.disconnect_shared_desktop(None).await },
            |this, result, cx| match result {
                Ok(_) => {
                    this.session.set_shared_desktop_requested(false);
                    this.screen_message = "已断开妙享桌面".into();
                    this.toast("已断开妙享桌面", false);
                    this.refresh_shared_desktop(cx);
                    this.push_cc(cx);
                }
                Err(error) => this.toast(format!("断开失败：{}", error.message), true),
            },
        );
    }

    pub fn send_back_navigation(&mut self, cx: &mut Context<Self>) {
        let session = self.session.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move { session.send_back_navigation().await },
            |this, result, _cx| match result {
                Ok(true) => this.screen_message = "已发送返回键".into(),
                Ok(false) => this.toast("当前没有可返回的妙享桌面会话", true),
                Err(error) => this.toast(format!("发送返回键失败：{}", error.message), true),
            },
        );
    }

    pub fn reset_shared_desktop_shortcuts(&mut self, cx: &mut Context<Self>) {
        let session = self.session.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move { session.reset_shared_desktop_shortcuts().await },
            |this, result, cx| match result {
                Ok(receipt) if receipt.accepted => {
                    this.toast("已恢复默认快捷键", false);
                    this.refresh_features(cx);
                }
                Ok(receipt) => this.toast(
                    format!("恢复默认失败：{}", receipt.reason.unwrap_or_else(|| "原生未受理".into())),
                    true,
                ),
                Err(error) => this.toast(format!("恢复默认失败：{}", error.message), true),
            },
        );
    }

    pub fn reset_feature_shortcut(&mut self, key: &'static str, value: Option<&str>, cx: &mut Context<Self>) {
        let session = self.session.clone();
        let json_value = serde_json::json!(value);
        Self::run_task(
            cx,
            &self.rt,
            async move { session.set_feature_setting(key, json_value).await },
            |this, result, cx| match result {
                Ok(receipt) if receipt.accepted => {
                    this.toast("已更新设置", false);
                    this.refresh_features(cx);
                }
                Ok(receipt) => this.toast(
                    format!("更新设置失败：{}", receipt.reason.unwrap_or_else(|| "原生未受理".into())),
                    true,
                ),
                Err(error) => this.toast(format!("更新设置失败：{}", error.message), true),
            },
        );
    }

    pub fn set_taskbar_entry(&mut self, enabled: bool, cx: &mut Context<Self>) {
        let session = self.session.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move {
                session
                    .set_feature_setting("sharedDesktopTaskbarEntryEnabled", serde_json::json!(enabled))
                    .await
            },
            move |this, result, cx| match result {
                Ok(_) => {
                    this.toast(if enabled { "已开启任务栏入口" } else { "已关闭任务栏入口" }, false);
                    this.refresh_features(cx);
                }
                Err(error) => this.toast(format!("设置失败：{}", error.message), true),
            },
        );
    }

    pub fn set_auto_hide_title(&mut self, enabled: bool, cx: &mut Context<Self>) {
        let session = self.session.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move {
                session
                    .set_feature_setting("sharedDesktopAutoHideTitleBar", serde_json::json!(enabled))
                    .await
            },
            move |this, result, cx| match result {
                Ok(_) => {
                    this.settings.interconnect.shared_desktop_auto_hide_title_bar = enabled;
                    this.settings.save();
                    this.toast("已更新自动隐藏标题栏设置", false);
                    this.refresh_features(cx);
                }
                Err(error) => this.toast(format!("设置失败：{}", error.message), true),
            },
        );
    }

    // ------------------------------------------------------------------ 运行环境

    pub fn run_firewall_action(&mut self, action: firewall::FirewallElevatedAction, cx: &mut Context<Self>) {
        self.env_busy = true;
        self.env_message = format!("正在申请管理员权限执行：{}…", action.action_name());
        // 等待 UAC 与提权子进程是阻塞操作，放到阻塞线程池里避免占住异步工作线程。
        let fut = async move {
            tokio::task::spawn_blocking(move || firewall::run_elevated(action)).await
        };
        Self::run_task(cx, &self.rt, fut, move |this, result, cx| {
            this.env_busy = false;
            let outcome = match result {
                Ok(outcome) => outcome,
                Err(error) => firewall::FirewallElevatedOutcome::failure(format!("执行提权操作失败：{error}")),
            };
            if outcome.cancelled {
                this.env_message = "已取消管理员授权".into();
                this.toast("已取消管理员授权", false);
                return;
            }
            if let Some(error) = outcome.error.clone() {
                this.env_message = error.clone();
                this.toast(error, true);
            } else {
                this.env_message = format!(
                    "防火墙操作完成：放行 {}，解除阻止 {}，撤销 {}",
                    outcome.allowed, outcome.unblocked, outcome.revoked
                );
                this.toast(this.env_message.clone(), false);
            }
            this.refresh_environment(cx);
        });
    }

    pub fn set_service_running(&mut self, names: Vec<String>, start: bool, cx: &mut Context<Self>) {
        if names.is_empty() {
            return;
        }
        // 已提权直接执行，否则走提权子进程
        if platform::is_elevated() {
            let mut lines = Vec::new();
            for name in names {
                let result = crate::backend::services::set_service_running(&name, start);
                lines.push(if result.success {
                    format!("{name}：{}", if start { "已启动" } else { "已停止" })
                } else {
                    format!("{name}：{}", result.message.unwrap_or_else(|| "失败".into()))
                });
            }
            self.env_message = lines.join("；");
            self.toast(self.env_message.clone(), false);
            self.refresh_environment(cx);
            return;
        }
        self.env_busy = true;
        self.env_message = format!("正在申请管理员权限{}服务…", if start { "启动" } else { "停止" });
        let fut = async move {
            tokio::task::spawn_blocking(move || {
                crate::backend::elevated::run_elevated_service(&names, start)
            })
            .await
        };
        Self::run_task(cx, &self.rt, fut, move |this, result, _cx| {
            this.env_busy = false;
            let outcome = match result {
                Ok(outcome) => outcome,
                Err(error) => crate::backend::elevated::ElevatedServiceOutcome::failure(format!(
                    "执行提权操作失败：{error}"
                )),
            };
            if outcome.cancelled {
                this.env_message = "已取消管理员授权".into();
                this.toast(this.env_message.clone(), false);
                return;
            }
            if let Some(error) = outcome.error {
                this.env_message = error.clone();
                this.toast(error, true);
            } else {
                let failed: Vec<String> = outcome
                    .results
                    .iter()
                    .filter(|r| !r.success)
                    .map(|r| format!("{}：{}", r.name, r.message.clone().unwrap_or_else(|| "失败".into())))
                    .collect();
                if failed.is_empty() {
                    this.env_message = format!(
                        "已{} {} 个服务",
                        if start { "启动" } else { "停止" },
                        outcome.results.len()
                    );
                    this.toast(this.env_message.clone(), false);
                } else {
                    this.env_message = failed.join("；");
                    this.toast(this.env_message.clone(), true);
                }
            }
            this.refresh_environment(_cx);
        });
    }

    pub fn restart_elevated(&mut self, cx: &mut Context<Self>) {
        let arguments = std::env::args().collect::<Vec<_>>();
        match platform::relaunch_elevated(&arguments) {
            Ok(()) => cx.quit(),
            Err(error) => self.toast(error, true),
        }
    }

    pub fn launch_uninstaller(&mut self, product: ProductInfo, _cx: &mut Context<Self>) {
        match environment::launch_official_uninstaller(&product) {
            Ok(()) => self.toast(format!("已启动 {} 的官方卸载程序", product.display_name), false),
            Err(error) => self.toast(error, true),
        }
    }

    pub fn check_env(&mut self, cx: &mut Context<Self>) {
        let session = self.session.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move { session.check_env().await },
            |this, result, _cx| match result {
                Ok(status) => {
                    let text = if status.all_ready {
                        "环境检查通过：账号、Wi-Fi、蓝牙、互联均已就绪".to_string()
                    } else {
                        format!(
                            "账号={} Wi-Fi={} 蓝牙={} 互联={}",
                            yes_no(status.account_logged_in),
                            yes_no(status.wifi_enabled),
                            yes_no(status.bluetooth_enabled),
                            yes_no(status.interconnect_enabled)
                        )
                    };
                    this.screen_message = text.clone();
                    this.toast(text, !status.all_ready);
                }
                Err(error) => this.toast(format!("环境检查失败：{}", error.message), true),
            },
        );
    }

    pub fn network_status(&mut self, cx: &mut Context<Self>) {
        let session = self.session.clone();
        Self::run_task(
            cx,
            &self.rt,
            async move { session.network_status().await },
            |this, result, _cx| match result {
                Ok(status) => {
                    this.screen_message = format!(
                        "网络：{}，局域网={}，热点={}",
                        if status.network_type.is_empty() { if status.connected { "已连接" } else { "未连接" }.to_string() } else { status.network_type.clone() },
                        yes_no(status.lan_available),
                        yes_no(status.hotspot_active)
                    );
                }
                Err(error) => this.toast(format!("读取网络状态失败：{}", error.message), true),
            },
        );
    }

    // ------------------------------------------------------------------ 设置

    pub fn update_settings<F: FnOnce(&mut AppSettings)>(&mut self, cx: &mut Context<Self>, change: F) {
        change(&mut self.settings);
        self.settings.save();
        self.theme = Theme::from_settings(&self.settings);
        self.push_cc(cx);
    }

    pub fn set_theme_mode(&mut self, mode: &str, cx: &mut Context<Self>) {
        let mode = mode.to_string();
        self.update_settings(cx, move |settings| settings.theme = mode);
    }

    pub fn set_accent_color(&mut self, color: Option<String>, cx: &mut Context<Self>) {
        self.update_settings(cx, move |settings| settings.accent_color = color);
    }

    pub fn set_auto_start(&mut self, enabled: bool, cx: &mut Context<Self>) {
        platform::set_startup_enabled(enabled);
        self.update_settings(cx, move |settings| settings.auto_start = enabled);
    }

    pub fn set_minimize_to_tray(&mut self, enabled: bool, cx: &mut Context<Self>) {
        self.update_settings(cx, move |settings| settings.minimize_to_tray = enabled);
    }

    pub fn set_minimize_on_minimize(&mut self, enabled: bool, cx: &mut Context<Self>) {
        self.update_settings(cx, move |settings| settings.minimize_to_tray_on_minimize = enabled);
    }

    pub fn set_check_updates_on_startup(&mut self, enabled: bool, cx: &mut Context<Self>) {
        self.update_settings(cx, move |settings| settings.check_updates_on_startup = enabled);
    }

    pub fn set_run_elevated(&mut self, enabled: bool, cx: &mut Context<Self>) {
        self.update_settings(cx, move |settings| settings.run_elevated = enabled);
        self.toast(
            if enabled {
                "已保存：下次启动将以管理员权限运行（可在运行环境页立即重启提权）"
            } else {
                "已关闭：下次启动不再自动申请管理员权限"
            },
            false,
        );
    }

    pub fn set_clipboard_shortcut(&mut self, shortcut: &str, cx: &mut Context<Self>) {
        let shortcut = shortcut.to_string();
        self.update_settings(cx, move |settings| {
            settings.interconnect.clipboard_toggle_shortcut = shortcut;
        });
        let (registered, status) = self.hotkey.apply(Some(&self.settings.interconnect.clipboard_toggle_shortcut));
        self.hotkey_registered = registered;
        self.hotkey_status = status.clone();
        self.toast(status, !registered);
    }

    pub fn refresh_notifications_list(&mut self) {
        self.refresh_notifications();
    }

    pub fn close_dialog(&mut self) {
        match self.dialog {
            Dialog::IncomingTransfer => {
                self.dialog = Dialog::None;
            }
            Dialog::CancelTransfer => self.dialog = Dialog::None,
            Dialog::QrCode => self.dialog = Dialog::None,
            Dialog::None => {}
        }
    }

    pub fn on_close_request(&mut self, cx: &mut Context<Self>) {
        if self.settings.minimize_to_tray {
            self.show_preview = false;
            self.refresh_clipboard_preview();
            platform::hide_main_window();
        } else {
            cx.quit();
        }
    }
}

impl Render for Root {
    fn render(&mut self, _window: &mut Window, cx: &mut Context<Self>) -> impl IntoElement {
        let t = self.theme.clone();
        if self.page != Page::Clipboard && self.show_preview {
            self.show_preview = false;
            self.refresh_clipboard_preview();
        }
        let dark = t.dark;

        let titlebar = div()
            .id("titlebar")
            .flex()
            .flex_row()
            .items_center()
            .justify_between()
            .h(px(48.))
            .flex_none()
            .pl(px(16.))
            .pr(px(0.))
            .bg(t.window_bg)
            .child(
                div()
                    .id("titlebar-drag")
                    .flex()
                    .flex_row()
                    .items_center()
                    .flex_1()
                    .h_full()
                    .occlude()
                    .window_control_area(WindowControlArea::Drag)
                    .child(
                        div()
                            .flex()
                            .items_center()
                            .gap(px(8.))
                            .child(
                                div()
                                    .size(px(20.))
                                    .rounded(px(5.))
                                    .bg(t.accent)
                                    .flex()
                                    .items_center()
                                    .justify_center()
                                    .text_color(widgets::white())
                                    .text_size(px(12.))
                                    .font_weight(FontWeight::MEDIUM)
                                    .child("米"),
                            )
                            .child(
                                div()
                                    .text_size(px(14.))
                                    .font_weight(FontWeight::MEDIUM)
                                    .text_color(t.title_text)
                                    .child("小米互联"),
                            ),
                    ),
            )
            .child(
                div()
                    .flex()
                    .flex_row()
                    .items_center()
                    .child(
                        div()
                            .flex()
                            .items_center()
                            .gap(px(6.))
                            .mr(px(10.))
                            .cursor_pointer()
                            .id("account-chip")
                            .on_click(cx.listener(|this, _, _, cx| {
                                this.page = Page::Environment;
                                this.refresh_environment(cx);
                                cx.notify();
                            }))
                            .child(
                                div()
                                    .size(px(26.))
                                    .rounded(px(13.))
                                    .bg(t.accent_soft)
                                    .flex()
                                    .items_center()
                                    .justify_center()
                                    .text_size(px(12.))
                                    .text_color(t.accent)
                                    .child("米"),
                            )
                            .child(
                                div()
                                    .max_w(px(120.))
                                    .overflow_hidden()
                                    .text_size(px(12.))
                                    .text_color(t.text_secondary)
                                    .child(self.account_name_text()),
                            ),
                    )
                    .child(titlebar_button("titlebar-min", "─", &t, cx, |this, _, window, _cx| {
                        this.show_preview = false;
                        this.refresh_clipboard_preview();
                        if this.settings.minimize_to_tray_on_minimize {
                            platform::hide_main_window();
                        } else {
                            window.minimize_window();
                        }
                    }))
                    .child(titlebar_button("titlebar-max", "□", &t, cx, |this, _, window, _cx| {
                        let _ = this;
                        if window.is_maximized() {
                            platform::restore_active_window();
                        } else {
                            window.zoom_window();
                        }
                    }))
                    .child(titlebar_button("titlebar-close", "✕", &t, cx, |this, _, _window, cx| {
                        this.on_close_request(cx);
                    })),
            );

        let nav_top = [
            Page::Overview,
            Page::Transfers,
            Page::Screen,
            Page::Clipboard,

        ];
        let nav_bottom = [Page::Notifications, Page::Settings];
        let unread = self.notifications.unread_count();

        let mut rail = div()
            .flex()
            .flex_col()
            .items_center()
            .w(px(96.))
            .h_full()
            .flex_none()
            .pt(px(8.))
            .pb(px(12.))
            .gap(px(4.))
            .bg(t.nav_panel);
        for page in nav_top {
            rail = rail.child(self.nav_item(page, page.title(), 0, cx));
        }
        rail = rail.child(div().flex_1());
        for page in nav_bottom {
            let badge = if page == Page::Notifications { unread } else { 0 };
            rail = rail.child(self.nav_item(page, page.title(), badge, cx));
        }

        let page_view = self.render_page(cx);

        let content = div()
            .id("content-scroll")
            .flex()
            .flex_col()
            .flex_1()
            .min_w(px(0.))
            .h_full()
            .overflow_y_scroll()
            .child(page_view);

        let mut root = div()
            .id("app-root")
            .relative()
            .flex()
            .flex_col()
            .size_full()
            .bg(t.window_bg)
            .text_color(t.text_primary)
            .font(tfont())
            .child(titlebar)
            .child(
                div()
                    .flex()
                    .flex_row()
                    .flex_1()
                    .min_h(px(0.))
                    .child(rail)
                    .child(content),
            );

        // 底部 Toast
        if let Some(until) = self.toast_until.take() {
            self.toast_timer = Some(cx.spawn(async move |this, cx| {
                cx.background_executor().timer(until.saturating_duration_since(Instant::now())).await;
                let _ = this.update(cx, |this, cx| {
                    if this.toast_until.is_none() {
                        this.toast = None;
                        cx.notify();
                    }
                });
            }));
        }
        if let Some((text, is_error)) = self.toast.clone() {
            let bg = if is_error { t.error } else { rgb(0x1D2129) };
            root = root.child(
                div()
                    .absolute()
                    .left(px(0.))
                    .right(px(0.))
                    .bottom(px(24.))
                    .flex()
                    .justify_center()
                    .child(
                        div()
                            .max_w(px(720.))
                            .px(px(18.))
                            .py(px(10.))
                            .rounded(px(10.))
                            .bg(bg)
                            .text_color(widgets::white())
                            .text_size(px(13.))
                            .shadow_md()
                            .child(text),
                    ),
            );
        }

        // 对话框遮罩
        if let Some(dialog) = self.render_dialog(cx) {
            root = root.child(
                div()
                    .absolute()
                    .top(px(0.))
                    .left(px(0.))
                    .right(px(0.))
                    .bottom(px(0.))
                    .flex()
                    .items_center()
                    .justify_center()
                    .bg(argb(0x66000000))
                    .child(dialog),
            );
        }
        let _ = dark;
        root
    }
}

impl Root {
    pub fn account_name_text(&self) -> String {
        match self.account.as_ref() {
            Some(account) if account.logged_in => {
                let user_id = account.user_id.trim();
                if user_id.is_empty() {
                    "小米账号".to_string()
                } else {
                    format!("小米账号 {user_id}")
                }
            }
            Some(_) => "未登录".into(),
            None if !self.connected => "未连接".into(),
            None => "登录状态未知".into(),
        }
    }

    fn nav_item(&self, page: Page, label: &'static str, badge: usize, cx: &mut Context<Self>) -> Stateful<Div> {
        let t = &self.theme;
        let selected = self.page == page
            || (page == Page::Settings && matches!(self.page, Page::Environment | Page::Logs));
        let fg = if selected { t.accent } else { t.nav_rail_fg };
        let bg = if selected { t.nav_rail_active } else { t.nav_rail_hover };
        div()
            .id(("nav", page as usize))
            .relative()
            .flex()
            .flex_col()
            .items_center()
            .justify_center()
            .w(px(72.))
            .h(px(60.))
            .rounded(px(8.))
            .gap(px(4.))
            .cursor_pointer()
            .when(selected, |el| el.bg(t.nav_item_selected))
            .hover(move |style| style.bg(bg))
            .on_click(cx.listener(move |this, _, _, cx| {
                this.page = page;
                if page == Page::Notifications {
                    this.refresh_notifications();
                } else if page == Page::Screen && this.shared_desktop_active() {
                    this.recent_apps_refresh(cx);
                }
                cx.notify();
            }))
            .child(icon(page.icon(self.theme.dark), 24., fg))
            .child(
                div()
                    .text_size(px(11.))
                    .text_color(fg)
                    .child(label),
            )
            .when(badge > 0, |el| {
                el.child(
                    div()
                        .absolute()
                        .top(px(6.))
                        .right(px(12.))
                        .min_w(px(16.))
                        .h(px(16.))
                        .px(px(4.))
                        .rounded(px(8.))
                        .bg(t.badge_bg)
                        .flex()
                        .items_center()
                        .justify_center()
                        .text_size(px(10.))
                        .text_color(widgets::white())
                        .child(if badge > 99 { "99+".to_string() } else { badge.to_string() }),
                )
            })
    }
}

fn titlebar_button<V: 'static>(
    id: &'static str,
    symbol: &'static str,
    t: &Theme,
    cx: &mut Context<V>,
    handler: impl Fn(&mut V, &ClickEvent, &mut Window, &mut Context<V>) + 'static,
) -> Stateful<Div> {
    div()
        .id(id)
        .flex()
        .items_center()
        .justify_center()
        .w(px(40.))
        .h(px(32.))
        .rounded(px(6.))
        .text_size(px(13.))
        .text_color(t.title_text)
        .cursor_pointer()
        .hover(move |style| style.bg(t.caption_hover))
        .active(move |style| style.bg(t.caption_pressed))
        .on_click(cx.listener(handler))
        .child(symbol)
}

fn backend_display(kind: BackendKind) -> &'static str {
    match kind {
        BackendKind::HyperConnect => "小米互联服务",
        BackendKind::None => "互联服务",
    }
}

fn yes_no(value: bool) -> &'static str {
    if value {
        "是"
    } else {
        "否"
    }
}

pub fn error_text(error: &InterconnectError) -> String {
    error.message.clone()
}
