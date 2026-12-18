//! 托盘控制中心浮层（328×568）：账号头 + 设备面板卡 + 状态提示条 + 四项功能宫格 + 运行环境入口。
//! 浮层只读 [`CcShared`] 里的快照，动作全部通过 `CcCommand` 频道回传给主窗口执行。

use crate::backend::models::Device;
use crate::ui::root::Page;
use crate::ui::theme::Theme;
use crate::ui::widgets::{icon, tfont, white};
use gpui::prelude::*;
use gpui::*;
use std::sync::{Arc, Mutex};

/// 控制中心发回主窗口的命令。
#[derive(Debug, Clone)]
#[allow(dead_code)]
pub enum CcCommand {
    OpenMain,
    OpenPage(Page),
    CloseControlCenter,
    ToggleClipboard,
    Quit,
    SendFiles,
    OpenSharedDesktop,
    DisconnectSharedDesktop,
    RingDevice,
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
    pub shared_desktop_active: bool,
    pub shared_desktop_status: String,
    pub account_name: String,
    pub device_count: usize,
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
            shared_desktop_active: false,
            shared_desktop_status: String::new(),
            account_name: "未登录".into(),
            device_count: 0,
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
}

impl ControlCenter {
    pub fn new(
        _cx: &mut Context<Self>,
        shared: Arc<CcShared>,
        cmd_tx: async_channel::Sender<CcCommand>,
    ) -> Self {
        Self { shared, cmd_tx }
    }
}

impl Render for ControlCenter {
    fn render(&mut self, _window: &mut Window, _cx: &mut Context<Self>) -> impl IntoElement {
        let s = self.shared.snapshot();
        let t = &s.theme;
        let dark = t.dark;
        let mode = if dark { "Dark" } else { "Light" };
        let tx = self.cmd_tx.clone();

        // ---------------------------------------------------------------- 顶栏
        let open_main_tx = tx.clone();
        let main_hover = t.cc_hover;
        let title_bar = div()
            .flex()
            .flex_row()
            .items_center()
            .justify_between()
            .h(px(48.))
            .pl(px(20.))
            .pr(px(14.))
            .flex_none()
            .on_mouse_down(MouseButton::Left, |_, window, _| {
                window.start_window_move();
            })
            .child(
                div()
                    .flex()
                    .items_center()
                    .text_size(px(14.))
                    .font_weight(FontWeight::MEDIUM)
                    .text_color(t.cc_primary)
                    .child("控制中心"),
            )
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
                    .hover(move |style| style.bg(main_hover))
                    .on_click(move |_, _, _| {
                        let _ = open_main_tx.try_send(CcCommand::OpenMain);
                    })
                    .child("主界面"),
            );

        // ---------------------------------------------------------------- 账号头
        let edit_tx = tx.clone();
        let edit_hover = t.cc_hover;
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
                    .on_click(move |_, _, _| {
                        let _ = edit_tx.try_send(CcCommand::OpenPage(Page::Environment));
                    })
                    .child(icon(
                        format!("icons/btnicon/{mode}/Equipment-Edit.svg"),
                        20.,
                        t.cc_secondary,
                    )),
            );

        // ---------------------------------------------------------------- 设备面板卡
        let more_tx = tx.clone();
        let device_panel = if s.devices.is_empty() {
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
                .hover(move |style| style.bg(t.cc_hover))
                .on_click(move |_, _, _| {
                    let _ = more_tx.try_send(CcCommand::OpenPage(Page::Overview));
                })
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
                let tile_tx = tx.clone();
                let tile_hover = t.cc_hover;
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
                        .cursor_pointer()
                        .hover(move |style| style.bg(tile_hover))
                        .on_click(move |_, _, _| {
                            let _ = tile_tx.try_send(CcCommand::OpenPage(Page::Overview));
                        })
                        .child(icon(device_icon_path(&device.device_type), 32., t.cc_primary)),
                );
            }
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
                    .hover(move |style| style.bg(t.cc_hover))
                    .on_click(move |_, _, _| {
                        let _ = more_tx.try_send(CcCommand::OpenPage(Page::Overview));
                    })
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
        } else if s.clipboard_enabled && !s.clipboard_effective && !s.clipboard_status.trim().is_empty() {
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

        let transfer_tile = func_tile(
            "cc-func-transfers",
            format!("icons/btnicon/{mode}/midrop_normal.svg"),
            "小米互传",
            transfer_desc,
            CcCommand::SendFiles,
            &tx,
            t,
        );
        let screen_tile = func_tile(
            "cc-func-screen",
            format!("icons/btnicon/{mode}/SmartShareDesktop_Normal.svg"),
            "妙享桌面",
            screen_desc,
            if s.shared_desktop_active {
                CcCommand::OpenPage(Page::Screen)
            } else {
                CcCommand::OpenSharedDesktop
            },
            &tx,
            t,
        );
        let device_tile = func_tile(
            "cc-func-devices",
            format!("icons/btnicon/{mode}/head.svg"),
            "设备互联",
            device_desc,
            CcCommand::OpenPage(Page::Overview),
            &tx,
            t,
        );
        let clipboard_tile = func_tile(
            "cc-func-clipboard",
            format!("icons/btnicon/{mode}/Clipboard_Normal.svg"),
            "跨设备剪贴板",
            clipboard_desc,
            CcCommand::ToggleClipboard,
            &tx,
            t,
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
        let env_tx = tx.clone();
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
            .hover(move |style| style.bg(t.cc_hover))
            .on_click(move |_, _, _| {
                let _ = env_tx.try_send(CcCommand::OpenPage(Page::Environment));
            })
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
            let ring_tx = tx.clone();
            footer = footer.child(footer_button(
                "cc-ring-device",
                "响铃查找",
                CcCommand::RingDevice,
                &ring_tx,
                t,
            ));
        }
        let quit_tx = tx.clone();
        footer = footer.child(footer_button(
            "cc-quit",
            "退出",
            CcCommand::Quit,
            &quit_tx,
            t,
        ));

        // ---------------------------------------------------------------- 内容区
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

        let body = div()
            .id("cc-body")
            .flex()
            .flex_col()
            .flex_1()
            .min_h(px(0.))
            .overflow_y_scroll()
            .px(px(24.))
            .child(column);

        let close_tx = tx.clone();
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

#[allow(clippy::too_many_arguments)]
fn func_tile(
    id: &'static str,
    icon_path: String,
    label: &'static str,
    desc: impl Into<SharedString>,
    command: CcCommand,
    tx: &async_channel::Sender<CcCommand>,
    t: &Theme,
) -> Stateful<Div> {
    let tx = tx.clone();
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
        .on_click(move |_, _, _| {
            let _ = tx.try_send(command.clone());
        })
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
    id: &'static str,
    label: &'static str,
    command: CcCommand,
    tx: &async_channel::Sender<CcCommand>,
    t: &Theme,
) -> Stateful<Div> {
    let tx = tx.clone();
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
        .on_click(move |_, _, _| {
            let _ = tx.try_send(command.clone());
        })
        .child(label)
}

fn device_icon_path(device_type: &str) -> &'static str {
    match device_type.to_lowercase().as_str() {
        "pad" | "tablet" => "icons/device/ApplePad.svg",
        "pc" | "computer" => "icons/device/ApplePC.svg",
        _ => "icons/device/ApplePhone.svg",
    }
}

/// 保留给未来控制中心里的白色文字 / 主题预览使用。
#[allow(dead_code)]
fn _unused_white() -> gpui::Rgba {
    white()
}
