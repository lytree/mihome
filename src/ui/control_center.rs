//! 托盘控制中心浮层（328×568）：账号头 + 设备面板卡 + 状态提示条 + 四项功能宫格 + 运行环境入口。
//! 点击功能项在浮层内切到子页（左上角出现返回按钮），动作全部通过 `CcCommand` 频道回传给主窗口执行。

use crate::backend::clipboard_content::ClipboardContentPreview;
use crate::backend::environment::EnvironmentSnapshot;
use crate::backend::firewall::FirewallInboundStatus;
use crate::backend::inbox::PendingTransfer;
use crate::backend::models::{Device, RecentApp, TransferProgress};
use crate::backend::util::{compute_percent, format_size};
use crate::ui::root::Page;
use crate::ui::theme::Theme;
use crate::ui::widgets::{icon, tfont, toggle_switch, white};
use gpui::prelude::*;
use gpui::*;
use std::sync::{Arc, Mutex};

/// 控制中心发回主窗口的命令。
#[derive(Debug, Clone)]
pub enum CcCommand {
    OpenMain,
    OpenPage(Page),
    CloseControlCenter,
    ToggleClipboard,
    RefreshClipboard,
    SetClipboardShortcut(String),
    Quit,
    SendFiles(Vec<String>),
    OpenSharedDesktop,
    ActivateSharedDesktop,
    DisconnectSharedDesktop,
    SendBackNavigation,
    RefreshRecentApps,
    OpenRecentApp(String, String),
    RingDevice,
    SwitchDevice(String),
    RefreshDevices,
    RefreshDiscovery,
    RefreshTransferStatus,
    CancelTransfer(Option<String>),
    RespondTransfer(bool),
    CancelReceive,
    OpenSaveFolder,
    CheckEnv,
    NetworkStatus,
    RefreshEnvironment,
    ToggleService(Vec<String>, bool),
    FirewallFix,
}

/// 控制中心内部的页面（与主窗口页面不同，这些子页都渲染在浮层里）。
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
enum CcPage {
    Home,
    Transfers,
    Screen,
    Devices,
    Clipboard,
    Environment,
}

impl CcPage {
    fn title(self) -> &'static str {
        match self {
            Self::Home => "控制中心",
            Self::Transfers => "小米互传",
            Self::Screen => "妙享桌面",
            Self::Devices => "设备互联",
            Self::Clipboard => "跨设备剪贴板",
            Self::Environment => "运行环境",
        }
    }
}

/// 控制中心展示所需的快照数据（由主窗口 `push_cc` 写入）。
#[derive(Clone, Debug)]
pub struct CcSharedData {
    pub theme: Theme,
    pub connected: bool,
    pub status_text: String,
    pub backend_name: String,
    pub devices: Vec<Device>,
    pub selected: Option<Device>,
    pub clipboard_enabled: bool,
    pub clipboard_effective: bool,
    pub clipboard_status: String,
    pub clipboard_preview: ClipboardContentPreview,
    pub clipboard_shortcut: String,
    pub hotkey_status: String,
    pub shared_desktop_active: bool,
    pub shared_desktop_status: String,
    pub shared_desktop_message: String,
    pub recent_apps: Option<Vec<RecentApp>>,
    pub account_name: String,
    pub account_logged_in: bool,
    pub device_count: usize,
    pub transfers: Vec<TransferProgress>,
    pub pending_transfer: Option<PendingTransfer>,
    pub inbox_text: String,
    pub inbox_status: String,
    pub transfer_message: String,
    pub save_folder: String,
    pub local_device_name: String,
    pub environment: Option<EnvironmentSnapshot>,
    pub firewall: FirewallInboundStatus,
    pub env_message: String,
    pub env_busy: bool,
}

impl CcSharedData {
    fn new(theme: &Theme) -> Self {
        Self {
            theme: theme.clone(),
            connected: false,
            status_text: String::new(),
            backend_name: String::new(),
            devices: Vec::new(),
            selected: None,
            clipboard_enabled: false,
            clipboard_effective: false,
            clipboard_status: String::new(),
            clipboard_preview: ClipboardContentPreview::default(),
            clipboard_shortcut: String::new(),
            hotkey_status: String::new(),
            shared_desktop_active: false,
            shared_desktop_status: String::new(),
            shared_desktop_message: String::new(),
            recent_apps: None,
            account_name: "未登录".into(),
            account_logged_in: false,
            device_count: 0,
            transfers: Vec::new(),
            pending_transfer: None,
            inbox_text: String::new(),
            inbox_status: String::new(),
            transfer_message: String::new(),
            save_folder: String::new(),
            local_device_name: String::new(),
            environment: None,
            firewall: FirewallInboundStatus::default(),
            env_message: String::new(),
            env_busy: false,
        }
    }
}

/// 主窗口与控制中心共享的可变快照（内部加锁）。
pub struct CcShared {
    inner: Mutex<CcSharedData>,
}

impl CcShared {
    pub fn new(theme: &Theme) -> Self {
        Self {
            inner: Mutex::new(CcSharedData::new(theme)),
        }
    }

    pub fn update(&self, f: impl FnOnce(&mut CcSharedData)) {
        match self.inner.lock() {
            Ok(mut guard) => f(&mut guard),
            Err(poisoned) => f(&mut poisoned.into_inner()),
        }
    }

    pub fn snapshot(&self) -> CcSharedData {
        match self.inner.lock() {
            Ok(guard) => guard.clone(),
            Err(poisoned) => poisoned.into_inner().clone(),
        }
    }
}

pub struct ControlCenter {
    shared: Arc<CcShared>,
    cmd_tx: async_channel::Sender<CcCommand>,
    page: CcPage,
}

impl ControlCenter {
    pub fn new(
        _cx: &mut Context<Self>,
        shared: Arc<CcShared>,
        cmd_tx: async_channel::Sender<CcCommand>,
    ) -> Self {
        Self {
            shared,
            cmd_tx,
            page: CcPage::Home,
        }
    }

    fn send(&self, command: CcCommand) {
        let _ = self.cmd_tx.try_send(command);
    }

    fn go(&mut self, page: CcPage, cx: &mut Context<Self>) {
        self.page = page;
        cx.notify();
    }
}

impl Render for ControlCenter {
    fn render(&mut self, _window: &mut Window, cx: &mut Context<Self>) -> impl IntoElement {
        let s = self.shared.snapshot();
        let t = s.theme.clone();
        let mode = if t.dark { "Dark" } else { "Light" };
        let is_home = self.page == CcPage::Home;

        // ---------------------------------------------------------------- 顶栏
        let mut left = div().flex().flex_row().items_center().gap(px(4.));
        if !is_home {
            left = left.child(
                div()
                    .id("cc-back")
                    .flex()
                    .items_center()
                    .justify_center()
                    .size(px(32.))
                    .rounded(px(6.))
                    .cursor_pointer()
                    .hover({
                        let hover = t.cc_hover;
                        move |style| style.bg(hover)
                    })
                    .on_click(cx.listener(|this, _, _, cx| this.go(CcPage::Home, cx)))
                    .child(icon(
                        format!("icons/btnicon/{mode}/general-arrow-left.svg"),
                        20.,
                        t.cc_secondary,
                    )),
            );
        }
        left = left.child(
            div()
                .ml(if is_home { px(0.) } else { px(2.) })
                .text_size(px(14.))
                .font_weight(FontWeight::MEDIUM)
                .text_color(t.cc_primary)
                .child(self.page.title()),
        );

        let open_main_hover = t.cc_hover;
        let title_bar = div()
            .flex()
            .flex_row()
            .items_center()
            .justify_between()
            .h(px(48.))
            .pl(px(if is_home { 20. } else { 8. }))
            .pr(px(14.))
            .flex_none()
            .on_mouse_down(MouseButton::Left, |_, window, _| {
                window.start_window_move();
            })
            .child(left)
            .child(
                div()
                    .id("cc-open-main")
                    .flex()
                    .items_center()
                    .justify_center()
                    .h(px(28.))
                    .px(px(10.))
                    .rounded(px(6.))
                    .text_size(px(12.))
                    .text_color(t.cc_secondary)
                    .cursor_pointer()
                    .hover(move |style| style.bg(open_main_hover))
                    .on_click(cx.listener(|this, _, _, _| {
                        this.send(CcCommand::OpenMain);
                    }))
                    .child("主界面"),
            );

        // ---------------------------------------------------------------- 页面内容
        let content = match self.page {
            CcPage::Home => self.render_home(&s, cx),
            CcPage::Transfers => self.render_transfers(&s, cx),
            CcPage::Screen => self.render_screen(&s, cx),
            CcPage::Devices => self.render_devices(&s, cx),
            CcPage::Clipboard => self.render_clipboard(&s, cx),
            CcPage::Environment => self.render_environment(&s, cx),
        };

        let body = div()
            .id("cc-body")
            .flex()
            .flex_col()
            .flex_1()
            .min_h(px(0.))
            .overflow_y_scroll()
            .px(px(24.))
            .child(content);

        let close_tx = self.cmd_tx.clone();
        div()
            .id("cc-root")
            .relative()
            .flex()
            .flex_col()
            .size_full()
            .rounded(px(12.))
            .bg(t.panel_bg)
            .border_1()
            .border_color(t.cc_border)
            .shadow_lg()
            .overflow_hidden()
            .text_color(t.cc_primary)
            .font(tfont())
            .on_mouse_down_out(move |_, _, _| {
                let _ = close_tx.try_send(CcCommand::CloseControlCenter);
            })
            .child(title_bar)
            .child(body)
    }
}

impl ControlCenter {
    // ================================================================== 控制中心首页

    fn render_home(&mut self, s: &CcSharedData, cx: &mut Context<Self>) -> Div {
        let t = &s.theme;
        let mode = if t.dark { "Dark" } else { "Light" };

        // ---------------------------------------------------------------- 账号头
        let subtitle = if s.connected {
            if s.status_text.trim().is_empty() {
                format!("{}已连接", s.backend_name)
            } else {
                format!("{}已连接 · {}", s.backend_name, s.status_text)
            }
        } else if s.backend_name.trim().is_empty() {
            "登录后可以连接手机 / 平板".into()
        } else {
            format!("{}未连接", s.backend_name)
        };
        let edit_hover = t.cc_hover;
        let account_row = div()
            .flex()
            .flex_row()
            .items_center()
            .child(
                div()
                    .flex()
                    .items_center()
                    .justify_center()
                    .size(px(42.))
                    .rounded(px(21.))
                    .bg(t.avatar_fill)
                    .flex_none()
                    .text_size(px(14.))
                    .font_weight(FontWeight::MEDIUM)
                    .text_color(t.cc_secondary)
                    .child("米"),
            )
            .child(
                div()
                    .flex()
                    .flex_col()
                    .flex_1()
                    .min_w(px(0.))
                    .ml(px(12.))
                    .mr(px(4.))
                    .child(
                        div()
                            .truncate()
                            .text_size(px(16.))
                            .font_weight(FontWeight::MEDIUM)
                            .text_color(t.cc_primary)
                            .child(s.account_name.clone()),
                    )
                    .child(
                        div()
                            .truncate()
                            .mt(px(2.))
                            .text_size(px(12.))
                            .text_color(t.cc_secondary)
                            .child(subtitle),
                    ),
            )
            .child(
                div()
                    .id("cc-account-edit")
                    .flex()
                    .items_center()
                    .justify_center()
                    .size(px(40.))
                    .flex_none()
                    .rounded(px(8.))
                    .cursor_pointer()
                    .hover(move |style| style.bg(edit_hover))
                    .on_click(cx.listener(|this, _, _, cx| this.go(CcPage::Environment, cx)))
                    .child(icon(
                        format!("icons/btnicon/{mode}/Equipment-Edit.svg"),
                        20.,
                        t.cc_secondary,
                    )),
            );

        // ---------------------------------------------------------------- 设备面板卡
        let device_panel = if s.devices.is_empty() {
            let hover = t.cc_hover;
            div()
                .id("cc-device-empty")
                .flex()
                .flex_row()
                .items_center()
                .justify_center()
                .h(px(70.))
                .mt(px(16.))
                .flex_none()
                .rounded(px(16.))
                .bg(t.card_fill_solid)
                .border_1()
                .border_color(t.card_border)
                .cursor_pointer()
                .hover(move |style| style.bg(hover))
                .on_click(cx.listener(|this, _, _, cx| this.go(CcPage::Devices, cx)))
                .child(icon(
                    format!("icons/btnicon/{mode}/head.svg"),
                    32.,
                    t.cc_primary,
                ))
                .child(
                    div()
                        .ml(px(8.))
                        .text_size(px(14.))
                        .font_weight(FontWeight::MEDIUM)
                        .text_color(t.cc_primary)
                        .child("未发现设备"),
                )
        } else {
            let mut stack = div()
                .id("cc-device-list")
                .flex()
                .flex_row()
                .items_center()
                .gap(px(12.));
            for (index, device) in s.devices.iter().take(4).enumerate() {
                let id = device.id.clone();
                let tile_hover = t.cc_hover;
                let selected = device.selected;
                stack = stack.child(
                    div()
                        .id(("cc-device", index))
                        .flex()
                        .items_center()
                        .justify_center()
                        .size(px(46.))
                        .flex_none()
                        .rounded(px(23.))
                        .bg(t.cc_device_icon_fill)
                        .when(selected, |el| el.border_1().border_color(t.accent))
                        .cursor_pointer()
                        .hover(move |style| style.bg(tile_hover))
                        .on_click(cx.listener(move |this, _, _, _| {
                            this.send(CcCommand::SwitchDevice(id.clone()));
                        }))
                        .child(icon(device_icon_path(&device.device_type), 32., t.cc_primary)),
                );
            }
            let more_hover = t.cc_hover;
            stack = stack.child(
                div()
                    .id("cc-device-more")
                    .flex()
                    .items_center()
                    .justify_center()
                    .size(px(46.))
                    .flex_none()
                    .rounded(px(23.))
                    .bg(t.cc_device_icon_fill)
                    .cursor_pointer()
                    .hover(move |style| style.bg(more_hover))
                    .on_click(cx.listener(|this, _, _, cx| this.go(CcPage::Devices, cx)))
                    .child(icon(
                        format!("icons/btnicon/{mode}/general-more.svg"),
                        16.,
                        t.cc_primary,
                    )),
            );
            div()
                .id("cc-device-panel")
                .flex()
                .items_center()
                .justify_center()
                .h(px(70.))
                .mt(px(16.))
                .flex_none()
                .rounded(px(16.))
                .bg(t.card_fill_solid)
                .border_1()
                .border_color(t.card_border)
                .child(stack)
        };

        // ---------------------------------------------------------------- 状态提示条
        let tip_text = if !s.connected {
            let detail = s.status_text.trim();
            if detail.is_empty() {
                Some("互联服务未连接，请在运行环境里检查宿主与核心服务".to_string())
            } else {
                Some(detail.to_string())
            }
        } else if s.clipboard_enabled
            && !s.clipboard_effective
            && !s.clipboard_status.trim().is_empty()
        {
            Some(s.clipboard_status.clone())
        } else {
            None
        };
        let status_tip = tip_text.map(|message| {
            div()
                .flex()
                .items_center()
                .min_h(px(36.))
                .mt(px(8.))
                .px(px(16.))
                .py(px(6.))
                .flex_none()
                .rounded(px(12.))
                .bg(t.status_tip_bg)
                .border_1()
                .border_color(t.status_tip_border)
                .whitespace_normal()
                .text_size(px(11.))
                .text_color(t.cc_primary)
                .child(message)
        });

        // ---------------------------------------------------------------- 功能宫格
        let clipboard_desc = if s.clipboard_effective {
            "已开启"
        } else if s.clipboard_enabled {
            "待生效"
        } else {
            "已关闭"
        };
        let device_desc = if s.device_count == 0 {
            "未发现设备".to_string()
        } else {
            format!("{} 台设备", s.device_count)
        };
        let screen_desc = if s.shared_desktop_active {
            "进行中"
        } else {
            "未打开"
        };
        let transfer_desc = if s.connected { "拖拽发送" } else { "未连接" };

        let transfer_tile = self.func_tile(
            "cc-func-transfers",
            format!("icons/btnicon/{mode}/midrop_normal.svg"),
            "小米互传",
            transfer_desc,
            CcPage::Transfers,
            cx,
        );
        let screen_tile = self.func_tile(
            "cc-func-screen",
            format!("icons/btnicon/{mode}/SmartShareDesktop_Normal.svg"),
            "妙享桌面",
            screen_desc,
            CcPage::Screen,
            cx,
        );
        let device_tile = self.func_tile(
            "cc-func-devices",
            format!("icons/btnicon/{mode}/head.svg"),
            "设备互联",
            device_desc,
            CcPage::Devices,
            cx,
        );
        let clipboard_tile = self.func_tile(
            "cc-func-clipboard",
            format!("icons/btnicon/{mode}/Clipboard_Normal.svg"),
            "跨设备剪贴板",
            clipboard_desc,
            CcPage::Clipboard,
            cx,
        );
        let func_grid = div()
            .flex()
            .flex_row()
            .justify_between()
            .mt(px(16.))
            .flex_none()
            .child(transfer_tile)
            .child(screen_tile)
            .child(device_tile)
            .child(clipboard_tile);

        // ---------------------------------------------------------------- 运行环境入口
        let env_hover = t.cc_hover;
        let env_entry = div()
            .id("cc-environment")
            .flex()
            .flex_row()
            .items_center()
            .justify_center()
            .h(px(34.))
            .mt(px(12.))
            .flex_none()
            .rounded(px(8.))
            .cursor_pointer()
            .hover(move |style| style.bg(env_hover))
            .on_click(cx.listener(|this, _, _, cx| this.go(CcPage::Environment, cx)))
            .child(icon(
                format!("icons/btnicon/{mode}/TaskManager.svg"),
                16.,
                t.cc_primary,
            ))
            .child(
                div()
                    .ml(px(8.))
                    .text_size(px(12.))
                    .text_color(t.cc_primary)
                    .child("运行环境"),
            )
            .child(
                div()
                    .ml(px(6.))
                    .text_size(px(13.))
                    .text_color(t.cc_secondary)
                    .child("›"),
            );

        // ---------------------------------------------------------------- 底部快捷按钮
        let mut footer = div()
            .flex()
            .flex_row()
            .items_center()
            .justify_center()
            .gap(px(4.))
            .mt(px(4.))
            .flex_none();
        if s.selected.is_some() {
            footer = footer.child(self.footer_button(
                "cc-ring-device",
                "响铃查找",
                CcCommand::RingDevice,
                cx,
            ));
        }
        footer = footer.child(self.footer_button("cc-quit", "退出", CcCommand::Quit, cx));

        let mut column = div()
            .flex()
            .flex_col()
            .w(px(280.))
            .pt(px(4.))
            .pb(px(16.))
            .child(account_row)
            .child(device_panel);
        if let Some(tip) = status_tip {
            column = column.child(tip);
        }
        column = column
            .child(func_grid)
            .child(env_entry)
            .child(footer);
        column
    }

    fn func_tile(
        &self,
        id: &'static str,
        icon_path: String,
        label: &'static str,
        desc: impl Into<SharedString>,
        target: CcPage,
        cx: &mut Context<Self>,
    ) -> Stateful<Div> {
        let t = self.shared.snapshot().theme;
        let hover_bg = t.cc_hover;
        let circle_fill = t.cc_circle_dark_fill;
        let circle_border = t.cc_border;
        let fg = t.cc_primary;
        let label_fg = t.cc_function_label;
        let desc_fg = t.cc_desc;
        div()
            .id(id)
            .flex()
            .flex_col()
            .items_center()
            .w(px(70.))
            .h(px(88.))
            .pt(px(6.))
            .flex_none()
            .rounded(px(8.))
            .cursor_pointer()
            .hover(move |style| style.bg(hover_bg))
            .on_click(cx.listener(move |this, _, _, cx| this.go(target, cx)))
            .child(
                div()
                    .flex()
                    .items_center()
                    .justify_center()
                    .size(px(52.))
                    .flex_none()
                    .rounded(px(26.))
                    .bg(circle_fill)
                    .border_1()
                    .border_color(circle_border)
                    .child(icon(icon_path, 26., fg)),
            )
            .child(
                div()
                    .mt(px(4.))
                    .truncate()
                    .text_size(px(11.))
                    .text_color(label_fg)
                    .child(label),
            )
            .child(
                div()
                    .truncate()
                    .text_size(px(10.))
                    .text_color(desc_fg)
                    .child(desc.into()),
            )
    }

    fn footer_button(
        &self,
        id: &'static str,
        label: &'static str,
        command: CcCommand,
        cx: &mut Context<Self>,
    ) -> Stateful<Div> {
        let t = self.shared.snapshot().theme;
        let fg = t.cc_secondary;
        let hover_bg = t.cc_hover;
        div()
            .id(id)
            .flex()
            .items_center()
            .justify_center()
            .h(px(26.))
            .px(px(8.))
            .rounded(px(6.))
            .flex_none()
            .text_size(px(11.))
            .text_color(fg)
            .cursor_pointer()
            .hover(move |style| style.bg(hover_bg))
            .on_click(cx.listener(move |this, _, _, _| {
                this.send(command.clone());
            }))
            .child(label)
    }

    // ================================================================== 设备互联子页

    fn render_devices(&mut self, s: &CcSharedData, cx: &mut Context<Self>) -> Div {
        let t = &s.theme;
        let mut col = div()
            .flex()
            .flex_col()
            .w(px(280.))
            .gap(px(8.))
            .pt(px(4.))
            .pb(px(16.))
            .child(
                div()
                    .flex()
                    .flex_row()
                    .items_center()
                    .justify_between()
                    .child(
                        div()
                            .text_size(px(12.))
                            .text_color(t.cc_secondary)
                            .child(if s.device_count == 0 {
                                "暂无设备".to_string()
                            } else {
                                format!("{} 台设备", s.device_count)
                            }),
                    )
                    .child(self.small_link("cc-devices-refresh", "刷新", t, cx, |this| {
                        this.send(CcCommand::RefreshDevices);
                    })),
            );

        if !s.connected {
            col = col.child(self.status_tip_box(
                if s.status_text.trim().is_empty() {
                    format!("{}未连接，请在运行环境里检查宿主与核心服务", s.backend_name)
                } else {
                    format!("{}未连接：{}", s.backend_name, s.status_text)
                },
                t,
            ));
        }

        if s.devices.is_empty() {
            return col
                .child(
                    div()
                        .flex()
                        .flex_col()
                        .items_center()
                        .gap(px(8.))
                        .py(px(40.))
                        .child(icon(
                            format!("icons/device/ApplePhone.svg"),
                            56.,
                            t.cc_secondary,
                        ))
                        .child(
                            div()
                                .text_size(px(14.))
                                .font_weight(FontWeight::MEDIUM)
                                .text_color(t.cc_primary)
                                .child("未发现设备"),
                        )
                        .child(
                            div()
                                .whitespace_normal()
                                .text_size(px(11.))
                                .text_color(t.cc_secondary)
                                .child("在小屏设备上打开小米互联服务后，设备会自动出现在这里。"),
                        ),
                );
        }

        let pinned: Vec<Device> = s.devices.iter().filter(|d| d.selected).cloned().collect();
        let others: Vec<Device> = s.devices.iter().filter(|d| !d.selected).cloned().collect();
        if !pinned.is_empty() {
            col = col.child(self.device_section_title("常用设备", t));
            for (index, device) in pinned.iter().enumerate() {
                col = col.child(self.device_row(index, device, true, t, cx));
            }
        }
        if !others.is_empty() {
            col = col.child(self.device_section_title("我的设备", t));
            for (index, device) in others.iter().enumerate() {
                col = col.child(self.device_row(100 + index, device, false, t, cx));
            }
        }
        col
    }

    fn device_section_title(&self, title: &'static str, t: &Theme) -> Div {
        div()
            .mt(px(4.))
            .ml(px(4.))
            .text_size(px(11.))
            .text_color(t.cc_secondary)
            .child(title)
    }

    fn device_row(
        &self,
        index: usize,
        device: &Device,
        selected: bool,
        t: &Theme,
        cx: &mut Context<Self>,
    ) -> Stateful<Div> {
        let id = device.id.clone();
        let online = device.online;
        let battery = device
            .battery_level
            .map(|level| format!(" · {level}%"))
            .unwrap_or_default();
        let hover = t.cc_hover;
        let row = div()
            .id(("cc-dev-row", index))
            .flex()
            .flex_row()
            .items_center()
            .h(px(62.))
            .px(px(10.))
            .gap(px(10.))
            .flex_none()
            .rounded(px(14.))
            .bg(t.card_fill_solid)
            .border_1()
            .border_color(if selected { t.accent } else { t.card_border })
            .cursor_pointer()
            .hover(move |style| style.bg(hover))
            .on_click(cx.listener(move |this, _, _, _| {
                this.send(CcCommand::SwitchDevice(id.clone()));
            }))
            .child(
                div()
                    .flex()
                    .items_center()
                    .justify_center()
                    .size(px(36.))
                    .flex_none()
                    .rounded(px(18.))
                    .bg(t.cc_device_icon_fill)
                    .child(icon(device_icon_path(&device.device_type), 28., t.cc_primary)),
            )
            .child(
                div()
                    .flex()
                    .flex_col()
                    .flex_1()
                    .min_w(px(0.))
                    .gap(px(2.))
                    .child(
                        div()
                            .truncate()
                            .text_size(px(13.))
                            .font_weight(FontWeight::MEDIUM)
                            .text_color(t.cc_primary)
                            .child(device.display_name()),
                    )
                    .child(
                        div()
                            .text_size(px(11.))
                            .text_color(if online { t.success } else { t.cc_secondary })
                            .child(format!(
                                "{}{}",
                                if online { "在线" } else { "离线" },
                                battery
                            )),
                    ),
            );
        if selected {
            row.child(
                div()
                    .flex_none()
                    .text_size(px(11.))
                    .text_color(t.accent)
                    .child("常用"),
            )
        } else {
            row.child(
                div()
                    .flex_none()
                    .text_size(px(11.))
                    .text_color(t.cc_secondary)
                    .child("切换"),
            )
        }
    }

    // ================================================================== 小米互传子页

    fn render_transfers(&mut self, s: &CcSharedData, cx: &mut Context<Self>) -> Div {
        let t = &s.theme;
        let mut col = div()
            .flex()
            .flex_col()
            .w(px(280.))
            .gap(px(8.))
            .pt(px(4.))
            .pb(px(16.));

        // 拖放发送区
        let target_text = match s.selected.as_ref() {
            Some(device) if device.online && device.capabilities.file_transfer => {
                format!("当前目标：{}", device.display_name())
            }
            Some(device) if !device.online => format!("{} 当前离线", device.display_name()),
            Some(device) => format!("{} 不支持小米互传", device.display_name()),
            None => "没有目标设备".into(),
        };
        let drop_bg = t.cc_hover;
        col = col.child(
            div()
                .id("cc-transfers-drop")
                .flex()
                .flex_col()
                .items_center()
                .justify_center()
                .gap(px(4.))
                .h(px(96.))
                .flex_none()
                .rounded(px(14.))
                .border_1()
                .border_dashed()
                .border_color(t.cc_border)
                .bg(t.cc_device_icon_fill)
                .cursor_pointer()
                .hover(move |style| style.bg(drop_bg))
                .can_drop(|value, _, _| value.is::<ExternalPaths>())
                .on_drop(cx.listener(|this, paths: &ExternalPaths, _, _| {
                    let files: Vec<String> = paths
                        .paths()
                        .iter()
                        .map(|p| p.to_string_lossy().to_string())
                        .collect();
                    this.send(CcCommand::SendFiles(files));
                }))
                .child(icon("icons/midrop/midrop.svg", 28., t.accent))
                .child(
                    div()
                        .text_size(px(12.))
                        .text_color(t.cc_primary)
                        .child("拖拽文件到此处发送"),
                )
                .child(
                    div()
                        .truncate()
                        .px(px(8.))
                        .text_size(px(10.))
                        .text_color(t.cc_secondary)
                        .child(target_text),
                ),
        );

        // 操作按钮
        col = col.child(
            div()
                .flex()
                .flex_row()
                .flex_wrap()
                .gap(px(6.))
                .child(self.small_link("cc-tr-refresh-discovery", "刷新附近设备", t, cx, |this| {
                    this.send(CcCommand::RefreshDiscovery);
                }))
                .child(self.small_link("cc-tr-refresh-status", "刷新状态", t, cx, |this| {
                    this.send(CcCommand::RefreshTransferStatus);
                }))
                .child(self.small_link("cc-tr-open-folder", "打开保存目录", t, cx, |this| {
                    this.send(CcCommand::OpenSaveFolder);
                })),
        );

        if !s.transfer_message.trim().is_empty() {
            col = col.child(self.status_tip_box(s.transfer_message.clone(), t));
        }

        // 附近设备
        col = col.child(self.device_section_title("附近的设备", t));
        if s.devices.is_empty() {
            col = col.child(
                div()
                    .text_size(px(11.))
                    .text_color(t.cc_secondary)
                    .child("暂未发现设备"),
            );
        } else {
            let mut tiles = div().flex().flex_row().flex_wrap().gap(px(6.));
            for (index, device) in s.devices.iter().enumerate() {
                let id = device.id.clone();
                let online = device.online;
                let supports = device.capabilities.file_transfer;
                let selected = device.selected;
                let hover = t.cc_hover;
                tiles = tiles.child(
                    div()
                        .id(("cc-tr-device", index))
                        .flex()
                        .flex_col()
                        .items_center()
                        .w(px(86.))
                        .py(px(6.))
                        .rounded(px(10.))
                        .border_1()
                        .border_color(if selected { t.accent } else { t.card_border })
                        .bg(if selected { t.accent_soft } else { t.card_fill_solid })
                        .cursor_pointer()
                        .hover(move |style| style.bg(hover))
                        .on_click(cx.listener(move |this, _, _, _| {
                            this.send(CcCommand::SwitchDevice(id.clone()));
                        }))
                        .child(icon(device_icon_path(&device.device_type), 30., t.cc_primary))
                        .child(
                            div()
                                .mt(px(2.))
                                .truncate()
                                .max_w(px(74.))
                                .text_size(px(11.))
                                .text_color(t.cc_primary)
                                .child(device.display_name()),
                        )
                        .child(
                            div()
                                .text_size(px(10.))
                                .text_color(t.cc_secondary)
                                .child(if !online {
                                    "离线".to_string()
                                } else if supports {
                                    "可互传".to_string()
                                } else {
                                    "不支持互传".to_string()
                                }),
                        ),
                );
            }
            col = col.child(tiles);
        }

        // 待确认接收请求
        if let Some(pending) = s.pending_transfer.as_ref() {
            let mut card = div()
                .flex()
                .flex_col()
                .gap(px(6.))
                .p(px(10.))
                .rounded(px(12.))
                .bg(t.card_fill_solid)
                .border_1()
                .border_color(t.status_tip_border)
                .child(
                    div()
                        .text_size(px(12.))
                        .font_weight(FontWeight::MEDIUM)
                        .text_color(t.cc_primary)
                        .child("待确认的传输请求"),
                )
                .child(
                    div()
                        .whitespace_normal()
                        .text_size(px(11.))
                        .text_color(t.cc_secondary)
                        .child(if s.inbox_text.trim().is_empty() {
                            format!("operation={}", pending.operation_id)
                        } else {
                            s.inbox_text.clone()
                        }),
                );
            let accept_hover = t.accent_hover;
            card = card.child(
                div()
                    .flex()
                    .flex_row()
                    .gap(px(6.))
                    .child(
                        div()
                            .id("cc-tr-accept")
                            .flex()
                            .items_center()
                            .justify_center()
                            .h(px(28.))
                            .px(px(12.))
                            .rounded(px(7.))
                            .bg(t.accent)
                            .text_color(white())
                            .text_size(px(12.))
                            .cursor_pointer()
                            .hover(move |style| style.bg(accept_hover))
                            .on_click(cx.listener(|this, _, _, _| {
                                this.send(CcCommand::RespondTransfer(true));
                            }))
                            .child("接受"),
                    )
                    .child(self.small_button("cc-tr-reject", "拒绝", t, cx, |this| {
                        this.send(CcCommand::RespondTransfer(false));
                    }))
                    .child(self.small_link("cc-tr-cancel-receive", "取消接收", t, cx, |this| {
                        this.send(CcCommand::CancelReceive);
                    })),
            );
            col = col.child(card);
        } else if !s.inbox_status.trim().is_empty() {
            col = col.child(self.status_tip_box(s.inbox_status.clone(), t));
        }

        // 传输任务
        col = col.child(self.device_section_title("传输任务", t));
        if s.transfers.is_empty() {
            col = col.child(
                div()
                    .text_size(px(11.))
                    .text_color(t.cc_secondary)
                    .child("暂无传输任务"),
            );
        } else {
            for (index, progress) in s.transfers.iter().take(8).enumerate() {
                col = col.child(self.transfer_card(index, progress, s, t, cx));
            }
        }

        if !s.save_folder.trim().is_empty() {
            col = col.child(
                div()
                    .whitespace_normal()
                    .text_size(px(10.))
                    .text_color(t.cc_secondary)
                    .child(format!("保存目录：{}", s.save_folder)),
            );
        }
        col
    }

    fn transfer_card(
        &self,
        index: usize,
        progress: &TransferProgress,
        s: &CcSharedData,
        t: &Theme,
        cx: &mut Context<Self>,
    ) -> Div {
        let pct = compute_percent(progress.progress, progress.current_size, progress.total_size);
        let active = !matches!(
            progress.status.as_str(),
            "completed" | "done" | "success" | "failed" | "cancelled" | "canceled"
        );
        let name = progress
            .file_name
            .clone()
            .unwrap_or_else(|| "文件".to_string());
        let direction = if progress.direction.eq_ignore_ascii_case("receive") {
            "接收"
        } else {
            "发送"
        };
        let device_name = progress
            .device_id
            .as_deref()
            .and_then(|id| {
                s.devices
                    .iter()
                    .find(|d| d.id.eq_ignore_ascii_case(id))
                    .map(|d| d.display_name())
            })
            .unwrap_or_else(|| "未知设备".into());
        let status = transfer_status_label(&progress.status);
        let size = format_size(progress.current_size, progress.total_size);
        let op_id = progress.operation_id.clone();
        let cancel_hover = t.cc_hover;

        let mut card = div()
            .flex()
            .flex_col()
            .gap(px(4.))
            .p(px(8.))
            .flex_none()
            .rounded(px(10.))
            .bg(t.card_fill_solid)
            .border_1()
            .border_color(t.card_border)
            .child(
                div()
                    .flex()
                    .flex_row()
                    .items_center()
                    .justify_between()
                    .gap(px(6.))
                    .child(
                        div()
                            .flex_1()
                            .min_w(px(0.))
                            .truncate()
                            .text_size(px(12.))
                            .text_color(t.cc_primary)
                            .child(format!("{direction} · {name}")),
                    )
                    .when(active, |el| {
                        el.child(
                            div()
                                .id(("cc-tr-cancel", index))
                                .size(px(20.))
                                .rounded(px(10.))
                                .flex()
                                .items_center()
                                .justify_center()
                                .flex_none()
                                .cursor_pointer()
                                .text_size(px(10.))
                                .text_color(t.cc_secondary)
                                .hover(move |style| style.bg(cancel_hover))
                                .on_click(cx.listener(move |this, _, _, _| {
                                    this.send(CcCommand::CancelTransfer(op_id.clone()));
                                }))
                                .child("✕"),
                        )
                    }),
            )
            .child(
                div()
                    .truncate()
                    .text_size(px(10.))
                    .text_color(t.cc_secondary)
                    .child(format!("{device_name} · {status} {size}")),
            );
        if active {
            card = card.child(
                div()
                    .w_full()
                    .h(px(5.))
                    .rounded(px(2.5))
                    .bg(t.progress_track)
                    .child(
                        div()
                            .w(relative(pct as f32))
                            .h(px(5.))
                            .rounded(px(2.5))
                            .bg(t.accent),
                    ),
            );
        }
        card
    }

    // ================================================================== 妙享桌面子页

    fn render_screen(&mut self, s: &CcSharedData, cx: &mut Context<Self>) -> Div {
        let t = &s.theme;
        let active = s.shared_desktop_active;
        let target = s
            .devices
            .iter()
            .find(|d| {
                d.selected && (d.capabilities.shared_desktop || d.capabilities.screen_mirroring)
            })
            .or_else(|| {
                s.devices
                    .iter()
                    .find(|d| d.capabilities.shared_desktop || d.capabilities.screen_mirroring)
            })
            .cloned();
        let status_text = shared_desktop_status_text(&s.shared_desktop_status);

        let mut col = div()
            .flex()
            .flex_col()
            .w(px(280.))
            .gap(px(8.))
            .pt(px(4.))
            .pb(px(16.));

        // 投屏目标卡
        let target_name = target
            .as_ref()
            .map(|d| {
                format!(
                    "{}（{}）",
                    d.display_name(),
                    if d.online { "在线" } else { "离线" }
                )
            })
            .unwrap_or_else(|| "没有支持妙享桌面的设备".into());
        let mut op = div()
            .flex()
            .flex_col()
            .gap(px(8.))
            .p(px(12.))
            .rounded(px(14.))
            .bg(t.card_fill_solid)
            .border_1()
            .border_color(t.card_border)
            .child(
                div()
                    .flex()
                    .flex_row()
                    .items_center()
                    .justify_between()
                    .child(
                        div()
                            .text_size(px(13.))
                            .font_weight(FontWeight::MEDIUM)
                            .text_color(t.cc_primary)
                            .child("投屏目标"),
                    )
                    .child(self.pill(
                        if active { "进行中" } else { "未打开" },
                        if active { t.success } else { t.cc_secondary },
                        if active { t.status_tip_bg } else { t.cc_device_icon_fill },
                        t,
                    )),
            )
            .child(
                div()
                    .truncate()
                    .text_size(px(12.))
                    .text_color(t.cc_primary)
                    .child(target_name),
            )
            .child(
                div()
                    .text_size(px(11.))
                    .text_color(t.cc_secondary)
                    .child(status_text),
            );

        let mut buttons = div().flex().flex_row().flex_wrap().gap(px(6.));
        if active {
            buttons = buttons
                .child(self.primary_small("cc-screen-activate", "激活窗口", t, cx, |this| {
                    this.send(CcCommand::ActivateSharedDesktop);
                }))
                .child(self.small_button("cc-screen-back", "发送返回键", t, cx, |this| {
                    this.send(CcCommand::SendBackNavigation);
                }))
                .child(self.small_button("cc-screen-disconnect", "断开", t, cx, |this| {
                    this.send(CcCommand::DisconnectSharedDesktop);
                }));
        } else if target.is_some() {
            buttons = buttons.child(self.primary_small("cc-screen-open", "打开妙享桌面", t, cx, |this| {
                this.send(CcCommand::OpenSharedDesktop);
            }));
        }
        buttons = buttons
            .child(self.small_button("cc-screen-check-env", "环境检查", t, cx, |this| {
                this.send(CcCommand::CheckEnv);
            }))
            .child(self.small_button("cc-screen-network", "网络状态", t, cx, |this| {
                this.send(CcCommand::NetworkStatus);
            }));
        op = op.child(buttons);
        if !s.shared_desktop_message.trim().is_empty() {
            op = op.child(
                div()
                    .whitespace_normal()
                    .text_size(px(11.))
                    .text_color(t.cc_secondary)
                    .child(s.shared_desktop_message.clone()),
            );
        }
        col = col.child(op);

        // 防火墙
        let fw = &s.firewall;
        let fw_tone = if fw.needs_allow() || fw.has_blocks() {
            "需要处理"
        } else if fw.supported {
            "正常"
        } else {
            "未知"
        };
        let mut fw_card = div()
            .flex()
            .flex_col()
            .gap(px(6.))
            .p(px(12.))
            .rounded(px(14.))
            .bg(t.card_fill_solid)
            .border_1()
            .border_color(t.card_border)
            .child(
                div()
                    .flex()
                    .flex_row()
                    .items_center()
                    .justify_between()
                    .child(
                        div()
                            .text_size(px(12.))
                            .font_weight(FontWeight::MEDIUM)
                            .text_color(t.cc_primary)
                            .child("入向防火墙"),
                    )
                    .child(self.pill(
                        fw_tone,
                        if fw.needs_allow() || fw.has_blocks() {
                            t.warning
                        } else if fw.supported {
                            t.success
                        } else {
                            t.cc_secondary
                        },
                        t.cc_device_icon_fill,
                        t,
                    )),
            )
            .child(
                div()
                    .whitespace_normal()
                    .text_size(px(11.))
                    .text_color(t.cc_secondary)
                    .child(fw.detail()),
            );
        if fw.supported {
            fw_card = fw_card.child(
                div()
                    .flex()
                    .flex_row()
                    .flex_wrap()
                    .gap(px(6.))
                    .child(self.primary_small("cc-fw-fix", "一键修复", t, cx, |this| {
                        this.send(CcCommand::FirewallFix);
                    }))
                    .child(self.small_button("cc-fw-refresh", "刷新检测", t, cx, |this| {
                        this.send(CcCommand::RefreshEnvironment);
                    })),
            );
        }
        col = col.child(fw_card);

        // 最近应用
        let mut apps = div()
            .flex()
            .flex_col()
            .gap(px(6.))
            .p(px(12.))
            .rounded(px(14.))
            .bg(t.card_fill_solid)
            .border_1()
            .border_color(t.card_border)
            .child(
                div()
                    .flex()
                    .flex_row()
                    .items_center()
                    .justify_between()
                    .child(
                        div()
                            .text_size(px(12.))
                            .font_weight(FontWeight::MEDIUM)
                            .text_color(t.cc_primary)
                            .child("最近应用"),
                    )
                    .child(self.small_link("cc-apps-refresh", "刷新", t, cx, |this| {
                        this.send(CcCommand::RefreshRecentApps);
                    })),
            );
        match s.recent_apps.as_ref() {
            Some(list) if !list.is_empty() => {
                let device_id = s
                    .selected
                    .as_ref()
                    .map(|d| d.id.clone())
                    .unwrap_or_default();
                for (index, app) in list.iter().take(6).enumerate() {
                    let app_id = app.id.clone();
                    let device = device_id.clone();
                    let hover = t.cc_hover;
                    apps = apps.child(
                        div()
                            .id(("cc-recent-app", index))
                            .flex()
                            .flex_row()
                            .items_center()
                            .gap(px(8.))
                            .h(px(30.))
                            .px(px(6.))
                            .rounded(px(8.))
                            .cursor_pointer()
                            .hover(move |style| style.bg(hover))
                            .on_click(cx.listener(move |this, _, _, _| {
                                this.send(CcCommand::OpenRecentApp(
                                    device.clone(),
                                    app_id.clone(),
                                ));
                            }))
                            .child(
                                div()
                                    .flex()
                                    .items_center()
                                    .justify_center()
                                    .size(px(22.))
                                    .rounded(px(6.))
                                    .bg(t.accent_soft)
                                    .text_size(px(11.))
                                    .text_color(t.accent)
                                    .child(app.display_name().chars().next().unwrap_or('应').to_string()),
                            )
                            .child(
                                div()
                                    .flex_1()
                                    .min_w(px(0.))
                                    .truncate()
                                    .text_size(px(11.))
                                    .text_color(t.cc_primary)
                                    .child(app.display_name()),
                            ),
                    );
                }
            }
            _ => {
                apps = apps.child(
                    div()
                        .text_size(px(11.))
                        .text_color(t.cc_secondary)
                        .child("连接设备后，这里会显示最近使用的应用"),
                );
            }
        }
        col = col.child(apps);
        col
    }

    // ================================================================== 跨设备剪贴板子页

    fn render_clipboard(&mut self, s: &CcSharedData, cx: &mut Context<Self>) -> Div {
        let t = &s.theme;
        let enabled = s.clipboard_enabled;
        let status_line = if s.clipboard_effective {
            "正在生效"
        } else if enabled {
            "已开启 · 暂未生效"
        } else {
            "已关闭"
        };

        let mut col = div()
            .flex()
            .flex_col()
            .w(px(280.))
            .gap(px(8.))
            .pt(px(4.))
            .pb(px(16.));

        col = col.child(
            div()
                .flex()
                .flex_col()
                .gap(px(8.))
                .p(px(12.))
                .rounded(px(14.))
                .bg(t.card_fill_solid)
                .border_1()
                .border_color(t.card_border)
                .child(
                    div()
                        .flex()
                        .flex_row()
                        .items_center()
                        .justify_between()
                        .child(
                            div()
                                .text_size(px(13.))
                                .font_weight(FontWeight::MEDIUM)
                                .text_color(t.cc_primary)
                                .child("跨设备剪贴板"),
                        )
                        .child(
                            toggle_switch("cc-clipboard-toggle", enabled, t).on_click(
                                cx.listener(|this, _, _, _| {
                                    this.send(CcCommand::ToggleClipboard);
                                }),
                            ),
                        ),
                )
                .child(
                    div()
                        .text_size(px(11.))
                        .text_color(if s.clipboard_effective {
                            t.success
                        } else {
                            t.cc_secondary
                        })
                        .child(status_line),
                )
                .child(
                    div()
                        .whitespace_normal()
                        .text_size(px(11.))
                        .text_color(t.cc_secondary)
                        .child(if s.clipboard_status.trim().is_empty() {
                            "同步由小米互联服务原生组件负责".to_string()
                        } else {
                            s.clipboard_status.clone()
                        }),
                )
                .child(
                    div()
                        .flex()
                        .flex_row()
                        .gap(px(6.))
                        .child(self.small_button("cc-clipboard-refresh", "刷新状态", t, cx, |this| {
                            this.send(CcCommand::RefreshClipboard);
                        })),
                ),
        );

        // 当前剪贴板内容
        let preview = &s.clipboard_preview;
        col = col.child(
            div()
                .flex()
                .flex_col()
                .gap(px(6.))
                .p(px(12.))
                .rounded(px(14.))
                .bg(t.card_fill_solid)
                .border_1()
                .border_color(t.card_border)
                .child(
                    div()
                        .flex()
                        .flex_row()
                        .items_center()
                        .justify_between()
                        .child(
                            div()
                                .text_size(px(12.))
                                .font_weight(FontWeight::MEDIUM)
                                .text_color(t.cc_primary)
                                .child("当前剪贴板内容"),
                        )
                        .child(self.pill(
                            preview.meta.clone(),
                            t.cc_secondary,
                            t.cc_device_icon_fill,
                            t,
                        )),
                )
                .child(
                    div()
                        .min_h(px(64.))
                        .p(px(10.))
                        .rounded(px(10.))
                        .bg(t.cc_device_icon_fill)
                        .whitespace_normal()
                        .text_size(px(12.))
                        .text_color(t.cc_primary)
                        .line_clamp(8)
                        .child(preview.text.clone()),
                ),
        );

        // 快捷键
        let shortcut = s.clipboard_shortcut.clone();
        let mut hotkeys = div()
            .flex()
            .flex_col()
            .gap(px(6.))
            .p(px(12.))
            .rounded(px(14.))
            .bg(t.card_fill_solid)
            .border_1()
            .border_color(t.card_border)
            .child(
                div()
                    .text_size(px(12.))
                    .font_weight(FontWeight::MEDIUM)
                    .text_color(t.cc_primary)
                    .child("全局快捷键"),
            )
            .child(
                div()
                    .whitespace_normal()
                    .text_size(px(11.))
                    .text_color(t.cc_secondary)
                    .child(format!(
                        "按一次切换开关（当前：{}）· {}",
                        shortcut, s.hotkey_status
                    )),
            );
        let mut row = div().flex().flex_row().flex_wrap().gap(px(6.));
        for (index, candidate) in ["Ctrl+Alt+V", "Alt+V", "Ctrl+Shift+V"].iter().enumerate() {
            let value = candidate.to_string();
            let selected = shortcut.eq_ignore_ascii_case(candidate);
            let hover = t.cc_hover;
            row = row.child(
                div()
                    .id(("cc-clipboard-hotkey", index))
                    .flex()
                    .items_center()
                    .justify_center()
                    .h(px(26.))
                    .px(px(10.))
                    .rounded(px(13.))
                    .when(selected, |el| el.bg(t.accent).text_color(white()))
                    .when(!selected, |el| el.bg(t.cc_device_icon_fill).text_color(t.cc_primary))
                    .text_size(px(10.))
                    .cursor_pointer()
                    .hover(move |style| style.bg(hover))
                    .on_click(cx.listener(move |this, _, _, _| {
                        this.send(CcCommand::SetClipboardShortcut(value.clone()));
                    }))
                    .child(candidate.to_string()),
            );
        }
        hotkeys = hotkeys.child(row);
        col = col.child(hotkeys);
        col
    }

    // ================================================================== 运行环境子页

    fn render_environment(&mut self, s: &CcSharedData, cx: &mut Context<Self>) -> Div {
        let t = &s.theme;
        let mut col = div()
            .flex()
            .flex_col()
            .w(px(280.))
            .gap(px(8.))
            .pt(px(4.))
            .pb(px(16.));

        if !s.connected {
            col = col.child(self.status_tip_box(
                if s.status_text.trim().is_empty() {
                    format!("{}未连接，请检查宿主与核心服务", s.backend_name)
                } else {
                    s.status_text.clone()
                },
                t,
            ));
        }
        if !s.env_message.trim().is_empty() {
            col = col.child(self.status_tip_box(s.env_message.clone(), t));
        }

        // 账号
        col = col.child(
            div()
                .flex()
                .flex_row()
                .items_center()
                .justify_between()
                .p(px(12.))
                .rounded(px(14.))
                .bg(t.card_fill_solid)
                .border_1()
                .border_color(t.card_border)
                .child(
                    div()
                        .flex()
                        .flex_col()
                        .gap(px(2.))
                        .child(
                            div()
                                .text_size(px(12.))
                                .font_weight(FontWeight::MEDIUM)
                                .text_color(t.cc_primary)
                                .child("小米账号"),
                        )
                        .child(
                            div()
                                .text_size(px(11.))
                                .text_color(t.cc_secondary)
                                .child(s.account_name.clone()),
                        ),
                )
                .child(self.pill(
                    if s.account_logged_in { "已登录" } else { "未登录" },
                    if s.account_logged_in { t.success } else { t.cc_secondary },
                    t.cc_device_icon_fill,
                    t,
                )),
        );

        // 宿主与核心服务
        if let Some(env) = s.environment.as_ref() {
            let mut host = div()
                .flex()
                .flex_col()
                .gap(px(6.))
                .p(px(12.))
                .rounded(px(14.))
                .bg(t.card_fill_solid)
                .border_1()
                .border_color(t.card_border)
                .child(
                    div()
                        .flex()
                        .flex_row()
                        .items_center()
                        .justify_between()
                        .child(
                            div()
                                .text_size(px(12.))
                                .font_weight(FontWeight::MEDIUM)
                                .text_color(t.cc_primary)
                                .child("互联宿主"),
                        )
                        .child(self.small_link("cc-env-refresh", "重新检测", t, cx, |this| {
                            this.send(CcCommand::RefreshEnvironment);
                        })),
                )
                .child(
                    div()
                        .flex()
                        .flex_col()
                        .gap(px(2.))
                        .text_size(px(10.))
                        .text_color(t.cc_secondary)
                        .child(format!("后端：{}", env.product_name()))
                        .child(format!(
                            "宿主版本：{}",
                            env.host_version.clone().unwrap_or_else(|| "未知".into())
                        ))
                        .child(format!(
                            "宿主进程：{}",
                            match env.host_process_id {
                                Some(pid) => format!("运行中（PID {pid}）"),
                                None => "未运行".into(),
                            }
                        ))
                        .child(
                            div()
                                .whitespace_normal()
                                .child(format!(
                                    "宿主路径：{}",
                                    env.host_path.clone().unwrap_or_else(|| "未找到".into())
                                )),
                        ),
                )
                .child(div().h(px(1.)).w_full().bg(t.cc_border))
                .child(
                    div()
                        .flex()
                        .flex_row()
                        .items_center()
                        .justify_between()
                        .child(
                            div()
                                .text_size(px(11.))
                                .text_color(t.cc_primary)
                                .child("核心服务"),
                        )
                        .child(
                            div()
                                .text_size(px(10.))
                                .text_color(t.cc_secondary)
                                .child(format!(
                                    "{}/{} 运行中",
                                    env.running_core_service_count(),
                                    env.core_services.len()
                                )),
                        ),
                );

            for (index, service) in env.core_services.iter().enumerate() {
                let name = service.name.clone();
                let running = service.running;
                let installed = service.installed;
                let hover = t.cc_hover;
                let mut row = div()
                    .id(("cc-env-service", index))
                    .flex()
                    .flex_row()
                    .items_center()
                    .justify_between()
                    .h(px(34.))
                    .px(px(8.))
                    .rounded(px(8.))
                    .bg(t.cc_device_icon_fill)
                    .child(
                        div()
                            .flex()
                            .flex_row()
                            .items_center()
                            .gap(px(6.))
                            .child(
                                div()
                                    .size(px(6.))
                                    .rounded(px(3.))
                                    .bg(if running { t.success } else { t.cc_secondary }),
                            )
                            .child(
                                div()
                                    .max_w(px(130.))
                                    .truncate()
                                    .text_size(px(11.))
                                    .text_color(t.cc_primary)
                                    .child(service.name.clone()),
                            ),
                    );
                if installed {
                    let action_label = if running { "停止" } else { "启动" };
                    row = row.child(
                        div()
                            .id(("cc-env-service-btn", index))
                            .flex()
                            .items_center()
                            .justify_center()
                            .h(px(22.))
                            .px(px(8.))
                            .rounded(px(6.))
                            .text_size(px(10.))
                            .text_color(t.cc_primary)
                            .cursor_pointer()
                            .hover(move |style| style.bg(hover))
                            .on_click(cx.listener(move |this, _, _, _| {
                                this.send(CcCommand::ToggleService(vec![name.clone()], !running));
                            }))
                            .child(action_label),
                    );
                } else {
                    row = row.child(
                        div()
                            .text_size(px(10.))
                            .text_color(t.cc_secondary)
                            .child("未安装"),
                    );
                }
                host = host.child(row);
            }

            let installed_names: Vec<String> = env
                .core_services
                .iter()
                .filter(|service| service.installed)
                .map(|service| service.name.clone())
                .collect();
            if !installed_names.is_empty() {
                let start_names = installed_names.clone();
                let stop_names = installed_names;
                host = host.child(
                    div()
                        .flex()
                        .flex_row()
                        .flex_wrap()
                        .gap(px(6.))
                        .child(self.primary_small("cc-env-start-core", "启动全部核心服务", t, cx, move |this| {
                            this.send(CcCommand::ToggleService(start_names.clone(), true));
                        }))
                        .child(self.small_button("cc-env-stop-core", "停止全部核心服务", t, cx, move |this| {
                            this.send(CcCommand::ToggleService(stop_names.clone(), false));
                        })),
                );
            }

            // MiService / 主服务
            host = host.child(
                div()
                    .flex()
                    .flex_row()
                    .flex_wrap()
                    .gap(px(6.))
                    .child(self.service_chip("MiService", env.mi_service.installed, env.mi_service.running, t))
                    .child(self.service_chip(
                        "MiPcContinuityService",
                        env.main_service.installed,
                        env.main_service.running,
                        t,
                    )),
            );
            col = col.child(host);
        } else {
            col = col.child(self.status_tip_box("正在检测运行环境…".into(), t));
        }

        // 防火墙
        let fw = &s.firewall;
        let mut fw_card = div()
            .flex()
            .flex_col()
            .gap(px(6.))
            .p(px(12.))
            .rounded(px(14.))
            .bg(t.card_fill_solid)
            .border_1()
            .border_color(t.card_border)
            .child(
                div()
                    .flex()
                    .flex_row()
                    .items_center()
                    .justify_between()
                    .child(
                        div()
                            .text_size(px(12.))
                            .font_weight(FontWeight::MEDIUM)
                            .text_color(t.cc_primary)
                            .child("Windows 防火墙入向规则"),
                    )
                    .child(self.pill(
                        if fw.needs_allow() || fw.has_blocks() {
                            "需要处理"
                        } else if fw.supported {
                            "已放行"
                        } else {
                            "未知"
                        },
                        if fw.needs_allow() || fw.has_blocks() {
                            t.warning
                        } else if fw.supported {
                            t.success
                        } else {
                            t.cc_secondary
                        },
                        t.cc_device_icon_fill,
                        t,
                    )),
            )
            .child(
                div()
                    .whitespace_normal()
                    .text_size(px(11.))
                    .text_color(t.cc_secondary)
                    .child(fw.detail()),
            );
        if fw.supported {
            fw_card = fw_card.child(
                div()
                    .flex()
                    .flex_row()
                    .flex_wrap()
                    .gap(px(6.))
                    .child(self.primary_small("cc-env-fw-fix", "放行 + 清除阻止", t, cx, |this| {
                        this.send(CcCommand::FirewallFix);
                    }))
                    .child(self.small_button("cc-env-fw-refresh", "刷新检测", t, cx, |this| {
                        this.send(CcCommand::RefreshEnvironment);
                    })),
            );
        }
        col = col.child(fw_card);
        col
    }

    // ================================================================== 小部件

    fn status_tip_box(&self, message: String, t: &Theme) -> Div {
        div()
            .min_h(px(32.))
            .px(px(12.))
            .py(px(6.))
            .rounded(px(10.))
            .bg(t.status_tip_bg)
            .border_1()
            .border_color(t.status_tip_border)
            .whitespace_normal()
            .text_size(px(11.))
            .text_color(t.cc_primary)
            .child(message)
    }

    fn pill(&self, label: impl Into<SharedString>, fg: Rgba, bg: Rgba, _t: &Theme) -> Div {
        div()
            .flex()
            .flex_none()
            .items_center()
            .justify_center()
            .h(px(20.))
            .px(px(7.))
            .rounded(px(10.))
            .bg(bg)
            .text_color(fg)
            .text_size(px(10.))
            .child(label.into())
    }

    fn service_chip(&self, label: &'static str, installed: bool, running: bool, t: &Theme) -> Div {
        div()
            .flex()
            .flex_row()
            .items_center()
            .gap(px(5.))
            .h(px(26.))
            .px(px(8.))
            .rounded(px(13.))
            .bg(t.cc_device_icon_fill)
            .child(
                div()
                    .size(px(6.))
                    .rounded(px(3.))
                    .bg(if running { t.success } else { t.cc_secondary }),
            )
            .child(
                div()
                    .text_size(px(10.))
                    .text_color(t.cc_primary)
                    .child(label),
            )
            .child(
                div()
                    .text_size(px(10.))
                    .text_color(t.cc_secondary)
                    .child(if !installed {
                        "未安装"
                    } else if running {
                        "运行中"
                    } else {
                        "已停止"
                    }),
            )
    }

    fn small_link(
        &self,
        id: &'static str,
        label: &'static str,
        t: &Theme,
        cx: &mut Context<Self>,
        handler: impl Fn(&mut Self) + 'static,
    ) -> Stateful<Div> {
        let hover = t.cc_hover;
        div()
            .id(id)
            .flex()
            .items_center()
            .justify_center()
            .h(px(24.))
            .px(px(8.))
            .rounded(px(6.))
            .text_size(px(11.))
            .text_color(t.accent)
            .cursor_pointer()
            .hover(move |style| style.bg(hover))
            .on_click(cx.listener(move |this, _, _, _| handler(this)))
            .child(label)
    }

    fn small_button(
        &self,
        id: &'static str,
        label: &'static str,
        t: &Theme,
        cx: &mut Context<Self>,
        handler: impl Fn(&mut Self) + 'static,
    ) -> Stateful<Div> {
        let hover = t.cc_hover;
        div()
            .id(id)
            .flex()
            .items_center()
            .justify_center()
            .h(px(28.))
            .px(px(10.))
            .rounded(px(7.))
            .bg(t.cc_device_icon_fill)
            .border_1()
            .border_color(t.cc_border)
            .text_size(px(11.))
            .text_color(t.cc_primary)
            .cursor_pointer()
            .hover(move |style| style.bg(hover))
            .on_click(cx.listener(move |this, _, _, _| handler(this)))
            .child(label)
    }

    fn primary_small(
        &self,
        id: &'static str,
        label: &'static str,
        t: &Theme,
        cx: &mut Context<Self>,
        handler: impl Fn(&mut Self) + 'static,
    ) -> Stateful<Div> {
        let hover = t.accent_hover;
        div()
            .id(id)
            .flex()
            .items_center()
            .justify_center()
            .h(px(28.))
            .px(px(10.))
            .rounded(px(7.))
            .bg(t.accent)
            .text_size(px(11.))
            .text_color(white())
            .cursor_pointer()
            .hover(move |style| style.bg(hover))
            .on_click(cx.listener(move |this, _, _, _| handler(this)))
            .child(label)
    }
}

fn transfer_status_label(status: &str) -> String {
    match status.trim().to_ascii_lowercase().as_str() {
        "waiting" | "pending" => "等待中".into(),
        "connecting" => "连接中".into(),
        "running" | "transferring" => "传输中".into(),
        "completed" | "done" | "success" => "已完成".into(),
        "failed" | "error" => "失败".into(),
        "cancelled" | "canceled" => "已取消".into(),
        "paused" => "已暂停".into(),
        other if other.is_empty() => "未知状态".into(),
        other => other.to_string(),
    }
}

fn shared_desktop_status_text(status: &str) -> String {
    match status.trim().to_ascii_lowercase().as_str() {
        "connected" | "streaming" | "opened" | "active" | "running" => "妙享桌面进行中".into(),
        "closed" | "disconnected" | "stopped" | "" => "妙享桌面未打开".into(),
        other => format!("妙享桌面状态：{other}"),
    }
}

fn device_icon_path(device_type: &str) -> &'static str {
    match device_type.to_lowercase().as_str() {
        "pad" | "tablet" => "icons/device/ApplePad.svg",
        "pc" | "computer" => "icons/device/ApplePC.svg",
        _ => "icons/device/ApplePhone.svg",
    }
}
