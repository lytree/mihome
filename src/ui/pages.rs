//! 主窗口各页面视图：概览 / 互传 / 妙享桌面 / 剪贴板 / 运行环境 / 通知 / 日志 / 设置。

use crate::backend::models::*;
use crate::backend::util::{compute_percent, format_size};
use crate::ui::root::{Dialog, Page, Root};
use crate::ui::theme::argb;
use crate::ui::widgets::{
    card_padded, danger_button, divider, icon, pill, primary_button, secondary_button,
    subtitle_text, text_button, title_text, toggle_switch, white,
};
use gpui::prelude::*;
use gpui::*;

impl Root {
    pub fn render_page(&mut self, cx: &mut Context<Self>) -> AnyElement {
        if self.page != Page::Clipboard {
            self.show_preview = false;
        }
        if self.page != Page::Environment {
            self.advanced = false;
            self.uninstall_target = None;
        }
        match self.page {
            Page::Overview => self.page_overview(cx),
            Page::Transfers => self.page_transfers(cx),
            Page::Screen => self.page_screen(cx),
            Page::Clipboard => self.page_clipboard(cx),
            Page::Environment => self.page_environment(cx),
            Page::Notifications => self.page_notifications(cx),
            Page::Logs => self.page_logs(cx),
            Page::Settings => self.page_settings(cx),
        }
    }

    fn page_header(&self, title: &str, subtitle: &str) -> Div {
        let t = &self.theme;
        div()
            .flex()
            .flex_col()
            .gap(px(4.))
            .mb(px(16.))
            .child(title_text(title, t, 22.))
            .when(!subtitle.is_empty(), |el| el.child(subtitle_text(subtitle.to_owned(), t)))
    }

    fn settings_link(&self, page: Page, cx: &mut Context<Self>) -> Stateful<Div> {
        let label = match page {
            Page::Logs => "日志与诊断 ›",
            Page::Environment => "运行环境 ›",
            _ => "‹ 返回设置",
        };
        text_button(("settings-link", page as usize), label, &self.theme)
            .on_click(cx.listener(move |this, _, _, cx| {
                this.page = page;
                if page == Page::Logs {
                    this.load_logs();
                } else if page == Page::Environment {
                    this.refresh_environment(cx);
                }
                cx.notify();
            }))
    }

    fn connection_banner(&self, cx: &mut Context<Self>) -> Div {
        let t = &self.theme;
        let text = match self.last_error.as_deref() {
            Some(error) if !error.is_empty() => format!("{}未连接：{error}", self.backend_name),
            _ => format!("{}未连接", self.backend_name),
        };
        div()
            .flex()
            .flex_row()
            .items_center()
            .gap(px(8.))
            .min_h(px(36.))
            .py(px(8.))
            .px(px(12.))
            .rounded(px(10.))
            .bg(t.status_tip_bg)
            .border_1()
            .border_color(t.status_tip_border)
            .child(div().size(px(8.)).flex_none().rounded(px(4.)).bg(t.warning))
            .child(
                div()
                    .flex_1()
                    .min_w(px(0.))
                    .whitespace_normal()
                    .text_size(px(12.))
                    .text_color(t.text_primary)
                    .child(text),
            )
            .when(self.page != Page::Environment, |el| el.child(self.settings_link(Page::Environment, cx)))
    }

    // ================================================================== 概览

    fn page_overview(&mut self, cx: &mut Context<Self>) -> AnyElement {
        let t = self.theme.clone();
        let selected = self.selected_device().cloned();
        let has_devices = !self.devices.is_empty();

        let mut content = div()
            .flex()
            .flex_col()
            .p(px(24.))
            .gap(px(16.))
            .child(self.page_header("设备互联", ""))
            .when(!self.connected, |el| el.child(self.connection_banner(cx)));

        if !has_devices {
            let empty = card_padded(&t)
                .items_center()
                .gap(px(10.))
                .py(px(32.))
                .child(
                    div()
                        .text_size(px(14.))
                        .text_color(t.text_primary)
                        .child(if self.connected {
                            "尚未添加可互联的设备"
                        } else {
                            "等待连接互联服务…"
                        }),
                )
                .child(
                    subtitle_text("使用手机上的小米互传或妙享桌面扫码", &t),
                )
                .child(
                    primary_button(("overview-add-device", 0usize), "扫码添加设备", &t)
                        .on_click(cx.listener(|this, _, _, cx| this.add_device_qr(cx))),
                );
            content = content.child(empty);
            return content.into_any_element();
        }

        // 左：当前设备卡；右：三张快捷卡
        let mut left = card_padded(&t).w(px(360.)).flex_none().gap(px(12.));
        if let Some(device) = selected.clone() {
            let name = device.display_name();
            let is_pad = device.device_type.to_lowercase().contains("pad")
                || device.model_name.to_lowercase().contains("pad");
            let image_path = if is_pad {
                "device/device_connect_pad.png"
            } else {
                "device/device_connect_iphone.png"
            };
            let online = device.online;
            let switch_id = device.id.clone();
            let ring_id = device.id.clone();
            let remove_id = device.id.clone();
            let battery = device
                .battery_level
                .map(|lvl| format!("{}{}%", lvl, if device.charging { " · 充电中" } else { "" }))
                .unwrap_or_else(|| "电量未知".into());
            let menu_open = self.device_switcher_open;
            left = left
                .child(
                    div()
                        .flex()
                        .flex_row()
                        .items_center()
                        .justify_between()
                        .child(
                            div()
                                .id("ov-device-switch")
                                .flex()
                                .flex_row()
                                .items_center()
                                .gap(px(4.))
                                .px(px(6.))
                                .py(px(4.))
                                .ml(px(-6.))
                                .rounded(px(8.))
                                .cursor_pointer()
                                .hover(|style| style.bg(t.nav_item_hover))
                                .on_mouse_down(gpui::MouseButton::Left, cx.listener(move |this, _, _, cx| {
                                    // 点击触发器也会触发菜单的外部按下事件。
                                    this.device_switcher_open = !menu_open;
                                    cx.notify();
                                }))
                                .child(title_text(name, &t, 16.))
                                .child(
                                    div()
                                        .text_size(px(12.))
                                        .text_color(t.text_secondary)
                                        .child("▾"),
                                ),
                        )
                        .child(pill(
                            if online { "在线" } else { "离线" },
                            if online { t.success } else { t.text_secondary },
                            if online { argb(0x1A05C575) } else { t.icon_bg },
                        )),
                );
            let mut preview = div()
                .relative()
                .flex()
                .items_center()
                .justify_center()
                .h(px(180.))
                .child(img(ImageSource::from(image_path)).w(px(180.)).h(px(180.)));
            if menu_open {
                let mut menu = div()
                    .id("ov-device-menu")
                    .absolute()
                    .top(px(0.))
                    .left(px(0.))
                    .w_full()
                    .max_h(px(180.))
                    .overflow_y_scroll()
                    .occlude()
                    .on_mouse_down_out(cx.listener(|this, _, _, cx| {
                        this.device_switcher_open = false;
                        cx.notify();
                    }))
                    .flex()
                    .flex_col()
                    .gap(px(2.))
                    .p(px(6.))
                    .rounded(px(12.))
                    .bg(t.panel_bg_alt)
                    .border_1()
                    .border_color(t.card_border)
                    .shadow_md();
                for (index, device) in self.devices.clone().iter().enumerate() {
                    let device_id = device.id.clone();
                    let selected_flag = device.selected;
                    menu = menu.child(
                        div()
                            .id(("ov-device-menu-row", index))
                            .flex_none()
                            .flex()
                            .flex_row()
                            .items_center()
                            .gap(px(8.))
                            .h(px(40.))
                            .px(px(8.))
                            .rounded(px(8.))
                            .cursor_pointer()
                            .hover(|style| style.bg(t.nav_item_hover))
                            .on_click(cx.listener(move |this, _, _, cx| {
                                this.device_switcher_open = false;
                                this.switch_device(device_id.clone(), cx);
                                cx.notify();
                            }))
                            .child(icon(
                                device_icon_path(&device.device_type),
                                22.,
                                t.text_primary,
                            ))
                            .child(
                                div()
                                    .flex_1()
                                    .min_w(px(0.))
                                    .truncate()
                                    .text_size(px(13.))
                                    .text_color(t.text_primary)
                                    .child(device.display_name()),
                            )
                            .when(selected_flag, |el| {
                                el.child(pill("常用", t.accent, t.accent_soft))
                            }),
                    );
                }
                preview = preview.child(menu);
            }
            left = left
                .child(preview)
                .child(
                    div()
                        .flex()
                        .flex_row()
                        .justify_between()
                        .text_size(px(12.))
                        .text_color(t.text_secondary)
                        .child(format!("{} {}", device.model_name, device.model_code))
                        .child(battery),
                )
                .child(
                    div()
                        .text_size(px(12.))
                        .text_color(t.text_tertiary)
                        .child(device.capabilities_text()),
                )
                .child(divider(&t))
                .child(
                    div()
                        .flex()
                        .flex_row()
                        .gap(px(8.))
                        .flex_wrap()
                        .child(
                            secondary_button(("ov-switch", 0usize), "设为常用", &t)
                                .on_click(cx.listener(move |this, _, _, cx| {
                                    this.switch_device(switch_id.clone(), cx);
                                })),
                        )
                        .child(
                            secondary_button(("ov-ring", 0usize), "响铃查找", &t)
                                .on_click(cx.listener(move |this, _, _, cx| {
                                    let ringing = this
                                        .ring_status
                                        .as_ref()
                                        .map(|s| {
                                            s.device_id == ring_id
                                                && matches!(s.status.as_str(), "ringing" | "started" | "playing")
                                        })
                                        .unwrap_or(false);
                                    this.ring_device(ring_id.clone(), !ringing, cx);
                                })),
                        )
                        .child(
                            text_button(("ov-detail", 0usize), "设备详情", &t).on_click(cx.listener(
                                |this, _, _, cx| {
                                    this.device_detail = !this.device_detail;
                                    cx.notify();
                                },
                            )),
                        ),
                );

            if self.device_detail {
                left = left.child(divider(&t)).child(
                    div()
                        .flex()
                        .flex_col()
                        .gap(px(6.))
                        .text_size(px(12.))
                        .text_color(t.text_secondary)
                        .child(format!("设备 ID：{}", device.id))
                        .child(format!("型号：{}", device.model_name))
                        .child(format!("市场名：{}", device.market_name))
                        .child(format!("同账号：{}", if device.same_account { "是" } else { "否" }))
                        .child(
                            div().flex().flex_row().gap(px(8.)).mt(px(6.)).child(
                                danger_button(("ov-remove", 0usize), "移除设备", &t).on_click(
                                    cx.listener(move |this, _, _, cx| {
                                        this.remove_device(remove_id.clone(), cx);
                                    }),
                                ),
                            ),
                        ),
                );
            }
        }

        // 其它设备列表
        let other_devices: Vec<Device> = self
            .devices
            .iter()
            .filter(|d| selected.as_ref().map(|s| s.id != d.id).unwrap_or(true))
            .cloned()
            .collect();
        if !other_devices.is_empty() {
            let mut list = card_padded(&t).gap(px(4.)).child(title_text("我的设备", &t, 14.));
            for (index, device) in other_devices.iter().enumerate() {
                let id = device.id.clone();
                list = list.child(
                    div()
                        .id(("ov-device", index))
                        .flex()
                        .flex_row()
                        .items_center()
                        .justify_between()
                        .h(px(48.))
                        .px(px(8.))
                        .rounded(px(8.))
                        .cursor_pointer()
                        .hover(|style| style.bg(t.nav_item_hover))
                        .on_click(cx.listener(|this, _, _, cx| {
                            this.device_detail = {
                                let _ = &this.device_detail;
                                this.device_detail
                            };
                            cx.notify();
                        }))
                        .child(
                            div()
                                .flex()
                                .flex_col()
                                .child(
                                    div()
                                        .text_size(px(13.))
                                        .text_color(t.text_primary)
                                        .child(device.display_name()),
                                )
                                .child(
                                    div()
                                        .text_size(px(11.))
                                        .text_color(t.text_secondary)
                                        .child(format!(
                                            "{} · {}",
                                            if device.online { "在线" } else { "离线" },
                                            device.capabilities_text()
                                        )),
                                ),
                        )
                        .child(
                            text_button(("ov-pick", index), "设为常用", &t).on_click(cx.listener(
                                move |this, _, _, cx| {
                                    this.switch_device(id.clone(), cx);
                                },
                            )),
                        ),
                );
            }
            left = left.child(list);
        }

        // 右列卡片
        let right_col = div()
            .flex()
            .flex_col()
            .flex_1()
            .min_w(px(0.))
            .gap(px(16.))
            .child(self.overview_transfer_card(cx))
            .child(self.overview_screen_card(cx))
            .child(self.overview_clipboard_card(cx));

        content = content.child(
            div()
                .flex()
                .flex_row()
                .gap(px(16.))
                .items_start()
                .child(left)
                .child(right_col),
        );

        // 底部：添加设备
        content = content.child(
            div()
                .flex()
                .flex_row()
                .gap(px(8.))
                .child(
                    secondary_button(("ov-add", 0usize), "扫码添加设备", &t)
                        .on_click(cx.listener(|this, _, _, cx| this.add_device_qr(cx))),
                )
                .child(
                    secondary_button(("ov-refresh", 0usize), "刷新设备列表", &t)
                        .on_click(cx.listener(|this, _, _, cx| this.refresh_devices(cx))),
                ),
        );

        content.into_any_element()
    }

    fn overview_transfer_card(&mut self, cx: &mut Context<Self>) -> AnyElement {
        let t = self.theme.clone();
        let selected = self.selected_device().cloned();
        let can_send = selected
            .as_ref()
            .map(|d| d.online && d.capabilities.file_transfer)
            .unwrap_or(false);
        let active_transfer = self
            .transfers
            .iter()
            .find(|p| !matches!(p.status.as_str(), "completed" | "done" | "success" | "failed" | "cancelled" | "canceled"))
            .cloned();

        let mut body = div()
            .flex()
            .flex_col()
            .items_center()
            .justify_center()
            .gap(px(8.))
            .h(px(120.))
            .rounded(px(12.))
            .border_1()
            .border_dashed()
            .border_color(t.input_border)
            .bg(t.icon_bg)
            .child(icon("icons/midrop/midrop.svg", 36., t.accent))
            .child(
                div()
                    .text_size(px(13.))
                    .text_color(t.text_primary)
                        .child(if can_send { "拖入文件或点击选择文件" } else { "暂时无法发送" }),
            )
            .child(
                div()
                    .text_size(px(11.))
                    .text_color(t.text_secondary)
                    .child(match selected.as_ref() {
                        Some(device) if can_send => format!("目标：{}", device.display_name()),
                        Some(device) if !device.online => format!("{} 当前离线", device.display_name()),
                        Some(device) => format!("{} 不支持小米互传", device.display_name()),
                        None => "没有目标设备".into(),
                    }),
            );

        if let Some(progress) = active_transfer {
            let pct = compute_percent(progress.progress, progress.current_size, progress.total_size);
            let name = progress
                .file_name
                .clone()
                .unwrap_or_else(|| "传输任务".into());
            body = body.child(
                div()
                    .flex()
                    .flex_col()
                    .gap(px(4.))
                    .w_full()
                    .px(px(16.))
                    .child(
                        div()
                            .flex()
                            .flex_row()
                            .justify_between()
                            .text_size(px(11.))
                            .text_color(t.text_secondary)
                            .child(name)
                            .child(format_size(progress.current_size, progress.total_size)),
                    )
                    .child(
                        div().w_full().h(px(6.)).rounded(px(3.)).bg(t.progress_track).child(
                            div()
                                .w(relative(pct as f32))
                                .h(px(6.))
                                .rounded(px(3.))
                                .bg(t.accent),
                        ),
                    ),
            );
        }

        let drop_zone = div()
            .id("overview-drop-zone")
            .w_full()
            .when(can_send, |el| el.cursor_pointer().on_click(cx.listener(|this, _, _, cx| this.choose_files(cx))))
            .can_drop(|value, _, _| value.is::<ExternalPaths>())
            .on_drop(cx.listener(|this, paths: &ExternalPaths, _, cx| {
                let files: Vec<String> = paths
                    .paths()
                    .iter()
                    .map(|p| p.to_string_lossy().to_string())
                    .collect();
                this.send_files(files, cx);
            }))
            .child(body);

        card_padded(&t)
            .gap(px(10.))
            .child(
                div()
                    .flex()
                    .flex_row()
                    .items_center()
                    .justify_between()
                    .child(title_text("小米互传", &t, 15.))
                    .child(
                        text_button(("ov-transfers-more", 0usize), "全部任务 ›", &t).on_click(
                            cx.listener(|this, _, _, cx| {
                                this.page = Page::Transfers;
                                cx.notify();
                            }),
                        ),
                    ),
            )
            .child(drop_zone)
            .into_any_element()
    }

    fn overview_screen_card(&mut self, cx: &mut Context<Self>) -> AnyElement {
        let t = self.theme.clone();
        let active = self.shared_desktop_active();
        let target = self.screen_target().cloned();
        let target_id = target.as_ref().map(|d| d.id.clone());
        let target_name = target
            .as_ref()
            .map(|d| d.display_name())
            .unwrap_or_else(|| "没有可用设备".into());
        let status_text = self.shared_desktop_status_text();

        let mut actions = div().flex().flex_row().gap(px(8.));
        match (active, target_id.clone()) {
            (true, _) => {
                actions = actions
                    .child(
                        primary_button(("ov-screen-activate", 0usize), "激活窗口", &t)
                            .on_click(cx.listener(|this, _, _, cx| this.activate_shared_desktop(cx))),
                    )
                    .child(
                        secondary_button(("ov-screen-disconnect", 0usize), "断开", &t)
                            .on_click(cx.listener(|this, _, _, cx| this.disconnect_shared_desktop(cx))),
                    );
            }
            (false, Some(id)) => {
                actions = actions.child(
                    primary_button(("ov-screen-open", 0usize), "打开妙享桌面", &t).on_click(
                        cx.listener(move |this, _, _, cx| this.open_shared_desktop(id.clone(), cx)),
                    ),
                );
            }
            (false, None) => {}
        }
        actions = actions.child(
            secondary_button(("ov-screen-more", 0usize), "详情 ›", &t).on_click(cx.listener(
                |this, _, _, cx| {
                    this.page = Page::Screen;
                    if this.shared_desktop_active() {
                        this.recent_apps_refresh(cx);
                    }
                    cx.notify();
                },
            )),
        );

        card_padded(&t)
            .gap(px(8.))
            .child(
                div()
                    .flex()
                    .flex_row()
                    .items_center()
                    .justify_between()
                    .child(title_text("妙享桌面", &t, 15.))
                    .child(pill(
                        if active { "进行中" } else { "未打开" },
                        if active { t.success } else { t.text_secondary },
                        if active { argb(0x1A05C575) } else { t.icon_bg },
                    )),
            )
            .when(target_id != self.selected_device_id() || active, |el| {
                el.child(subtitle_text(format!("{target_name} · {status_text}"), &t))
            })
            .child(actions)
            .into_any_element()
    }

    fn overview_clipboard_card(&mut self, cx: &mut Context<Self>) -> AnyElement {
        let t = self.theme.clone();
        let snap = self.clipboard_snapshot.clone();


        card_padded(&t)
            .gap(px(8.))
            .child(
                div()
                    .flex()
                    .flex_row()
                    .items_center()
                    .justify_between()
                    .child(title_text("跨设备剪贴板", &t, 15.))
                    .child(
                        div()
                            .flex()
                            .flex_row()
                            .items_center()
                            .gap(px(8.))
                            .child(
                                div()
                                    .text_size(px(11.))
                                    .text_color(if snap.effective { t.success } else { t.text_secondary })
                                    .child(crate::ui::widgets::clipboard_state(snap.enabled, snap.effective)),
                            )
                            .child(toggle_switch("ov-clipboard-toggle", snap.enabled, &t).on_click(
                            cx.listener(|this, _, _, cx| this.toggle_clipboard(cx))),
                            ),
                    ),
            )

            .child(
                div()
                    .flex()
                    .flex_row()
                    .gap(px(8.))
                    .child(
                        text_button(("ov-clipboard-more", 0usize), "详情 ›", &t).on_click(
                            cx.listener(|this, _, _, cx| {
                                this.page = Page::Clipboard;
                                cx.notify();
                            }),
                        ),
                    ),
            )
            .into_any_element()
    }

    // ================================================================== 互传

    fn page_transfers(&mut self, cx: &mut Context<Self>) -> AnyElement {
        let t = self.theme.clone();
        let selected = self.selected_device().cloned();
        let folder = self.settings.effective_transfer_save_directory();
        let local_name = self.local_device_name.clone();


        let mut content = div()
            .flex()
            .flex_col()
            .p(px(24.))
            .gap(px(16.))
            .child(self.page_header("小米互传", ""))
            .when(!self.connected, |el| el.child(self.connection_banner(cx)));

        if self.pending_transfer.is_some() {
            content = content.child(
                card_padded(&t).gap(px(8.)).child(
                    div()
                        .flex()
                        .flex_row()
                        .items_center()
                        .justify_between()
                        .child(title_text("待确认的传输请求", &t, 15.))
                        .child(
                            div()
                                .flex()
                                .flex_row()
                                .gap(px(8.))
                                .child(
                                    primary_button(("tr-accept", 0usize), "接受", &t)
                                        .on_click(cx.listener(|this, _, _, cx| this.respond_transfer(true, cx))),
                                )
                                .child(
                                    secondary_button(("tr-reject", 0usize), "拒绝", &t)
                                        .on_click(cx.listener(|this, _, _, cx| this.respond_transfer(false, cx))),
                                )
                                .child(
                                    text_button(("tr-cancel-receive", 0usize), "取消接收", &t)
                                        .on_click(cx.listener(|this, _, _, cx| this.cancel_receive(cx))),
                                ),
                        ),
                )
                .child(subtitle_text(self.inbox_text.clone(), &t)),
            );
        }

        // 拖放发送区
        let drop_zone = div()
            .id("transfers-drop-zone")
            .cursor_pointer()
            .on_click(cx.listener(|this, _, _, cx| this.choose_files(cx)))
            .flex()
            .flex_col()
            .items_center()
            .justify_center()
            .gap(px(8.))
            .h(px(150.))
            .rounded(px(16.))
            .border_1()
            .border_dashed()
            .border_color(t.input_border)
            .bg(t.card_fill_solid)
            .can_drop(|value, _, _| value.is::<ExternalPaths>())
            .on_drop(cx.listener(|this, paths: &ExternalPaths, _, cx| {
                let files: Vec<String> = paths
                    .paths()
                    .iter()
                    .map(|p| p.to_string_lossy().to_string())
                    .collect();
                this.send_files(files, cx);
            }))
            .child(icon("icons/midrop/midrop.svg", 44., t.accent))
            .child(
                div()
                    .text_size(px(14.))
                    .text_color(t.text_primary)
                        .child("拖入文件或点击选择文件"),
            )
            .child(
                div()
                    .text_size(px(12.))
                    .text_color(t.text_secondary)
                    .child(match selected.as_ref() {
                        Some(device) => format!(
                            "当前目标：{}（{}）",
                            device.display_name(),
                            if device.online { "在线" } else { "离线" }
                        ),
                        None => "没有可用的目标设备".into(),
                    }),
            );
        content = content.child(drop_zone);

        if !self.transfer_message.is_empty() {
            content = content.child(
                div()
                    .text_size(px(12.))
                    .text_color(t.text_secondary)
                    .child(self.transfer_message.clone()),
            );
        }

        // 我的设备 & 其它设备
        let mut device_card = card_padded(&t).gap(px(8.)).child(
            div()
                .flex()
                .flex_row()
                .items_center()
                .justify_between()
                .child(title_text("附近的设备", &t, 15.))
                .child(
                    text_button(("tr-refresh-discovery", 0usize), "刷新", &t)
                        .on_click(cx.listener(|this, _, _, cx| this.refresh_discovery(cx))),
                ),
        );
        if self.devices.is_empty() {
            device_card = device_card.child(subtitle_text("暂未发现设备，确认手机与电脑在同一网络并打开小米互传", &t));
        } else {
            let mut grid = div().flex().flex_row().flex_wrap().gap(px(8.));
            for (index, device) in self.devices.iter().enumerate() {
                let id = device.id.clone();
                let online = device.online;
                let supports = device.capabilities.file_transfer;
                let selected_flag = device.selected;
                grid = grid.child(
                    div()
                        .id(("tr-device", index))
                        .flex()
                        .flex_col()
                        .gap(px(4.))
                        .w(px(190.))
                        .p(px(12.))
                        .rounded(px(12.))
                        .border_1()
                        .border_color(if selected_flag { t.accent } else { t.card_border })
                        .bg(if selected_flag { t.accent_soft } else { t.icon_bg })
                        .cursor_pointer()
                        .hover(|style| style.bg(t.card_hover))
                        .on_click(cx.listener(move |this, _, _, cx| {
                            this.switch_device(id.clone(), cx);
                        }))
                        .child(
                            div()
                                .text_size(px(13.))
                                .text_color(t.text_primary)
                                .child(device.display_name()),
                        )
                        .child(
                            div()
                                .text_size(px(11.))
                                .text_color(t.text_secondary)
                                .child(format!(
                                    "{} · {}",
                                    if online { "在线" } else { "离线" },
                                    if supports { "支持互传" } else { "不支持互传" }
                                )),
                        ),
                );
            }
            device_card = device_card.child(grid);
        }


        // 传输设置

        let mut settings_card = card_padded(&t)
            .gap(px(10.))
            .child(title_text("传输设置", &t, 15.))
            .child(
                div()
                    .flex()
                    .flex_row()
                    .items_center()
                    .justify_between()
                    .gap(px(12.))
                    .child(
                        div()
                            .flex()
                            .flex_col()
                            .gap(px(2.))
                            .child(
                                div()
                                    .text_size(px(13.))
                                    .text_color(t.text_primary)
                                    .child("接收文件保存目录"),
                            )
                            .child(
                                div()
                                    .text_size(px(11.))
                                    .text_color(t.text_secondary)
                                    .child(folder.to_string()),
                            ),
                    )
                    .child(
                        div()
                            .flex()
                            .flex_row()
                            .gap(px(8.))
                            .child(
                                secondary_button(("tr-folder-open", 0usize), "打开目录", &t)
                                    .on_click(cx.listener(|this, _, _, cx| {
                                        this.open_save_folder();
                                        cx.notify();
                                    })),
                            )
                            .child(
                                secondary_button(("tr-folder-sync", 0usize), "同步默认目录", &t)
                                    .on_click(cx.listener(|this, _, _, cx| this.set_save_folder_default(cx))),
                            ),
                    ),
            )
            .child(divider(&t))
            .child(subtitle_text(format!("本机设备名：{local_name}"), &t));
        if !self.folder_message.is_empty() {
            settings_card = settings_card.child(subtitle_text(self.folder_message.clone(), &t));
        }


        // 传输任务
        let mut tasks_card = card_padded(&t).gap(px(8.)).child(
            div()
                .flex()
                .flex_row()
                .items_center()
                .justify_between()
                .child(title_text("传输任务", &t, 15.))
                .child(
                    text_button(("tr-refresh-status", 0usize), "刷新状态", &t)
                        .on_click(cx.listener(|this, _, _, cx| this.refresh_transfer_status(cx))),
                ),
        );
        if self.inbox_status_visible() {
            tasks_card = tasks_card.child(
                div()
                    .rounded(px(10.))
                    .bg(t.status_tip_bg)
                    .border_1()
                    .border_color(t.status_tip_border)
                    .p(px(10.))
                    .text_size(px(12.))
                    .text_color(t.text_primary)
                    .child(self.inbox_status.clone()),
            );
        }
        if self.transfers.is_empty() {
            tasks_card = tasks_card.child(subtitle_text("暂无传输任务", &t));
        } else {
            let list = self.transfers.clone();
            for (index, progress) in list.iter().enumerate() {
                let pct = compute_percent(progress.progress, progress.current_size, progress.total_size);
                let op_id = progress.operation_id.clone();
                let status_text = transfer_status_text(&progress.status);
                let name = progress
                    .file_name
                    .clone()
                    .unwrap_or_else(|| "文件".to_string());
                let device_name = progress
                    .device_id
                    .as_deref()
                    .and_then(|id| {
                        self.devices
                            .iter()
                            .find(|d| d.id.eq_ignore_ascii_case(id))
                            .map(|d| d.display_name())
                    })
                    .unwrap_or_else(|| "未知设备".into());
                let direction = if progress.direction.eq_ignore_ascii_case("receive") {
                    "接收"
                } else {
                    "发送"
                };
                let active = !matches!(
                    progress.status.as_str(),
                    "completed" | "done" | "success" | "failed" | "cancelled" | "canceled"
                );
                tasks_card = tasks_card.child(
                    div()
                        .flex()
                        .flex_row()
                        .items_center()
                        .gap(px(12.))
                        .h(px(68.))
                        .px(px(8.))
                        .rounded(px(10.))
                        .hover(|style| style.bg(t.nav_item_hover))
                        .child(
                            div()
                                .flex()
                                .flex_col()
                                .flex_1()
                                .min_w(px(0.))
                                .gap(px(4.))
                                .child(
                                    div()
                                        .flex()
                                        .flex_row()
                                        .justify_between()
                                        .child(
                                            div()
                                                .text_size(px(13.))
                                                .text_color(t.text_primary)
                                                .child(format!("{direction} · {name}")),
                                        )
                                        .child(
                                            div()
                                                .text_size(px(11.))
                                                .text_color(t.text_secondary)
                                                .child(format!("{device_name} · {status_text}")),
                                        ),
                                )
                                .child(
                                    div()
                                        .flex()
                                        .flex_row()
                                        .items_center()
                                        .gap(px(8.))
                                        .child(
                                            div().flex_1().h(px(6.)).rounded(px(3.)).bg(t.progress_track).child(
                                                div()
                                                    .w(relative(pct as f32))
                                                    .h(px(6.))
                                                    .rounded(px(3.))
                                                    .bg(t.accent),
                                            ),
                                        )
                                        .child(
                                            div()
                                                .text_size(px(11.))
                                                .text_color(t.text_secondary)
                                                .child(format_size(progress.current_size, progress.total_size)),
                                        ),
                                ),
                        )
                        .child(
                            div()
                                .flex()
                                .flex_row()
                                .items_center()
                                .gap(px(4.))
                                .when(active, |el| {
                                    el.child(
                                        div()
                                            .id(("tr-cancel", index))
                                            .size(px(24.))
                                            .rounded(px(12.))
                                            .flex()
                                            .items_center()
                                            .justify_center()
                                            .cursor_pointer()
                                            .text_size(px(12.))
                                            .text_color(t.text_secondary)
                                            .hover(|style| style.bg(t.icon_bg))
                                            .on_click(cx.listener(move |this, _, _, cx| {
                                                if let Some(op) = op_id.clone() {
                                                    this.cancel_transfer(Some(op), cx);
                                                } else {
                                                    this.cancel_transfer(None, cx);
                                                }
                                            }))
                                            .child("✕"),
                                    )
                                }),
                        ),
                );
            }
        }
        content = content.child(tasks_card);

        content = content.child(
            div().flex().gap(px(12.))
                .child(secondary_button("nearby-toggle", if self.nearby_open { "收起附近设备" } else { "附近设备 ▾" }, &t)
                    .on_click(cx.listener(|this, _, _, cx| {
                        this.nearby_open = !this.nearby_open;
                        cx.notify();
                    })))
                .child(secondary_button("transfer-options", if self.transfer_options { "收起传输设置" } else { "传输设置 ▾" }, &t)
                    .on_click(cx.listener(|this, _, _, cx| {
                        this.transfer_options = !this.transfer_options;
                        cx.notify();
                    }))),
        );
        if self.nearby_open {
            content = content.child(device_card);
        }
        if self.transfer_options {
            content = content.child(settings_card);
        }
        content.into_any_element()
    }

    fn inbox_status_visible(&self) -> bool {
        !self.inbox_status.is_empty()
    }

    // ================================================================== 妙享桌面

    fn page_screen(&mut self, cx: &mut Context<Self>) -> AnyElement {
        let t = self.theme.clone();
        let target = self.screen_target().cloned();
        let active = self.shared_desktop_active();
        let status_text = self.shared_desktop_status_text();

        let mut content = div()
            .flex()
            .flex_col()
            .p(px(24.))
            .gap(px(16.))
            .child(self.page_header("妙享桌面", ""))
            .when(!self.connected, |el| el.child(self.connection_banner(cx)));

        // 设备与操作卡
        let target_id = target.as_ref().map(|d| d.id.clone());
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
        let mut operation_card = card_padded(&t)
            .gap(px(12.))
            .child(
                div()
                    .flex()
                    .flex_row()
                    .items_center()
                    .justify_between()
                    .child(title_text("投屏目标", &t, 15.))
                    .child(pill(
                        if active { "进行中" } else { "未打开" },
                        if active { t.success } else { t.text_secondary },
                        if active { argb(0x1A05C575) } else { t.icon_bg },
                    )),
            )
            .child(
                div()
                    .text_size(px(13.))
                    .text_color(t.text_primary)
                    .child(target_name),
            )
            .child(subtitle_text(status_text.clone(), &t));

        let mut buttons = div().flex().flex_row().flex_wrap().gap(px(8.));
        match (active, target_id.clone()) {
            (true, _) => {
                buttons = buttons
                    .child(
                        primary_button(("screen-activate", 0usize), "激活窗口", &t)
                            .on_click(cx.listener(|this, _, _, cx| this.activate_shared_desktop(cx))),
                    )
                    .child(
                        secondary_button(("screen-back", 0usize), "发送返回键", &t)
                            .on_click(cx.listener(|this, _, _, cx| this.send_back_navigation(cx))),
                    )
                    .child(
                        danger_button(("screen-disconnect", 0usize), "断开妙享桌面", &t)
                            .on_click(cx.listener(|this, _, _, cx| this.disconnect_shared_desktop(cx))),
                    );
            }
            (false, Some(id)) => {
                buttons = buttons.child(
                    primary_button(("screen-open", 0usize), "打开妙享桌面", &t).on_click(
                        cx.listener(move |this, _, _, cx| this.open_shared_desktop(id.clone(), cx)),
                    ),
                );
            }
            (false, None) => {}
        }
        if self.connected && (self.firewall.needs_allow() || self.firewall.has_blocks()) {
            buttons = buttons.child(self.settings_link(Page::Environment, cx));
        }
        if active && self.recent_apps.as_ref().is_none_or(|apps| apps.is_empty()) {
            buttons = buttons.child(text_button("load-recent", "获取最近应用", &t)
                .on_click(cx.listener(|this, _, _, cx| this.recent_apps_refresh(cx))));
        }
        operation_card = operation_card.child(buttons);
        if !self.screen_message.is_empty() {
            operation_card = operation_card.child(subtitle_text(self.screen_message.clone(), &t));
        }
        content = content.child(operation_card);

        content = content.child(
            secondary_button("screen-options", if self.screen_options { "收起设置与诊断" } else { "设置与诊断 ▾" }, &t)
                .on_click(cx.listener(|this, _, _, cx| {
                    this.screen_options = !this.screen_options;
                    cx.notify();
                })),
        );
        if self.screen_options {
                content = content.child(div().flex().gap(px(8.))
                .child(
                    secondary_button(("screen-check-env", 0usize), "环境检查", &t)
                        .on_click(cx.listener(|this, _, _, cx| this.check_env(cx))),
                )
                .child(
                    secondary_button(("screen-network", 0usize), "网络状态", &t)
                        .on_click(cx.listener(|this, _, _, cx| this.network_status(cx))),
                ));

            // 设置卡：控制栏位置、自动隐藏标题栏、任务栏入口、快捷键
            let bar_pos = self.settings.interconnect.mirror_control_bar_position;
            let bar_options = [("隐藏", 0), ("左侧", 1), ("右侧", 2)];
            let mut bar_row = div().flex().flex_row().items_center().gap(px(8.));
            for (label, value) in bar_options {
                let selected = bar_pos == value;
                bar_row = bar_row.child(
                    div()
                        .id(("screen-bar-pos", value as usize))
                        .flex()
                        .items_center()
                        .justify_center()
                        .h(px(30.))
                        .px(px(14.))
                        .rounded(px(15.))
                        .when(selected, |el| el.bg(t.accent).text_color(white()))
                        .when(!selected, |el| el.bg(t.segment_track).text_color(t.segment_fg))
                        .text_size(px(12.))
                        .cursor_pointer()
                        .on_click(cx.listener(move |this, _, _, cx| {
                            this.update_settings(cx, move |settings| {
                                settings.interconnect.mirror_control_bar_position = value;
                            });
                            this.toast(format!("控制栏位置：{label}"), false);
                        }))
                        .child(label),
                );
            }

            let auto_hide = self.settings.interconnect.shared_desktop_auto_hide_title_bar;
            let taskbar_entry = self
                .feature_settings
                .as_ref()
                .map(|s| s.shared_desktop_taskbar_entry_enabled)
                .unwrap_or(self.settings.interconnect.shared_desktop_taskbar_entry);
            let (back_key, home_key, recent_key) = match self.feature_settings.as_ref() {
                Some(s) => (
                    s.shared_desktop_back_shortcut.clone(),
                    s.shared_desktop_home_shortcut.clone(),
                    s.shared_desktop_recent_shortcut.clone(),
                ),
                None => (
                    self.settings.interconnect.shared_desktop_shortcut_back.clone(),
                    self.settings.interconnect.shared_desktop_shortcut_desktop.clone(),
                    self.settings.interconnect.shared_desktop_shortcut_recent_task.clone(),
                ),
            };

            let settings_card = card_padded(&t)
                .gap(px(12.))
                .child(title_text("妙享桌面设置", &t, 15.))
                .child(
                    div()
                        .flex()
                        .flex_row()
                        .items_center()
                        .justify_between()
                        .child(
                            div()
                                .text_size(px(13.))
                                .text_color(t.text_primary)
                                .child("控制栏位置"),
                        )
                        .child(bar_row),
                )
                .child(divider(&t))
                .child(
                    div()
                        .flex()
                        .flex_row()
                        .items_center()
                        .justify_between()
                        .child(
                            div()
                                .text_size(px(13.))
                                .text_color(t.text_primary)
                                .child("自动隐藏标题栏"),
                        )
                        .child(toggle_switch("screen-auto-hide", auto_hide, &t).on_click(
                            cx.listener(move |this, _, _, cx| this.set_auto_hide_title(!auto_hide, cx)),
                        )),
                )
                .child(
                    div()
                        .flex()
                        .flex_row()
                        .items_center()
                        .justify_between()
                        .child(
                            div()
                                .text_size(px(13.))
                                .text_color(t.text_primary)
                                .child("任务栏入口"),
                        )
                        .child(toggle_switch("screen-taskbar", taskbar_entry, &t).on_click(
                            cx.listener(move |this, _, _, cx| this.set_taskbar_entry(!taskbar_entry, cx)),
                        )),
                )
                .child(divider(&t))
                .child(
                    div()
                        .flex()
                        .flex_row()
                        .items_center()
                        .justify_between()
                        .child(title_text("快捷键", &t, 14.))
                        .child(
                            secondary_button(("screen-reset-shortcuts", 0usize), "恢复默认", &t)
                                .on_click(cx.listener(|this, _, _, cx| this.reset_shared_desktop_shortcuts(cx))),
                        ),
                )
                .child(
                    div()
                        .flex()
                        .flex_row()
                        .flex_wrap()
                        .gap(px(8.))
                        .child(pill(format!("返回：{back_key}"), t.text_primary, t.icon_bg))
                        .child(pill(format!("桌面：{home_key}"), t.text_primary, t.icon_bg))
                        .child(pill(format!("最近任务：{recent_key}"), t.text_primary, t.icon_bg)),
                );
            content = content.child(settings_card);
        }

        // 最近应用
        let mut apps_card = card_padded(&t).gap(px(8.)).child(
            div()
                .flex()
                .flex_row()
                .items_center()
                .justify_between()
                .child(title_text("最近应用", &t, 15.))
                .child(
                    secondary_button(("screen-refresh-apps", 0usize), "刷新", &t)
                        .on_click(cx.listener(|this, _, _, cx| this.recent_apps_refresh(cx))),
                ),
        );
        match self.recent_apps.clone() {
            Some(apps) if !apps.is_empty() => {
                let device_id = self.selected_device_id().unwrap_or_default();
                let mut grid = div().flex().flex_row().flex_wrap().gap(px(8.));
                for (index, app) in apps.iter().enumerate() {
                    let app_id = app.id.clone();
                    let device = device_id.clone();
                    grid = grid.child(
                        div()
                            .id(("screen-app", index))
                            .flex()
                            .flex_col()
                            .items_center()
                            .justify_center()
                            .w(px(92.))
                            .h(px(80.))
                            .rounded(px(12.))
                            .bg(t.icon_bg)
                            .cursor_pointer()
                            .hover(|style| style.bg(t.card_hover))
                            .gap(px(4.))
                            .on_click(cx.listener(move |this, _, _, cx| {
                                this.open_recent_app(device.clone(), app_id.clone(), cx);
                            }))
                            .child(
                                div()
                                    .text_size(px(22.))
                                    .text_color(t.accent)
                                    .child(app.name.chars().next().unwrap_or('应').to_string()),
                            )
                            .child(
                                div()
                                    .text_size(px(11.))
                                    .text_color(t.text_primary)
                                    .truncate()
                                    .child(app.name.clone()),
                            ),
                    );
                }
                apps_card = apps_card.child(grid);
                content = content.child(apps_card);
            }
            _ => {}
        }

        content.into_any_element()
    }

    // ================================================================== 剪贴板

    fn page_clipboard(&mut self, cx: &mut Context<Self>) -> AnyElement {
        let t = self.theme.clone();
        let snap = self.clipboard_snapshot.clone();
        let preview = self.clipboard_preview.clone();
        let shortcut = self.settings.interconnect.clipboard_toggle_shortcut.clone();

        let mut content = div()
            .flex()
            .flex_col()
            .p(px(24.))
            .gap(px(16.))
            .child(self.page_header("跨设备剪贴板", ""))
            .when(!self.connected, |el| el.child(self.connection_banner(cx)));

        // 主开关卡
        let enabled = snap.enabled;
        let svc_toggle = div()
            .flex()
            .flex_row()
            .items_center()
            .gap(px(10.))
            .child(
                div()
                    .text_size(px(12.))
                    .text_color(if snap.effective { t.success } else { t.text_secondary })
                    .child(crate::ui::widgets::clipboard_state(enabled, snap.effective)),
            )
            .child(toggle_switch("clipboard-toggle", enabled, &t).on_click(cx.listener(
                |this, _, _, cx| this.toggle_clipboard(cx),
            )));

        content = content.child(
            card_padded(&t)
                .gap(px(10.))
                .child(
                    div()
                        .flex()
                        .flex_row()
                        .items_center()
                        .justify_between()
                    .child(title_text("跨设备同步", &t, 15.))
                        .child(svc_toggle),
                )
                .when(enabled && !snap.effective, |el| el.child(subtitle_text(snap.status_text.clone(), &t)))
                .child(
                    div()
                        .flex()
                        .flex_row()
                        .gap(px(8.))
                        .child(
                            secondary_button(("clipboard-refresh", 0usize), "刷新状态", &t)
                                .on_click(cx.listener(|this, _, _, cx| this.refresh_clipboard(cx))),
                        ),
                ),
        );

        // 当前剪贴板内容
        content = content.child(
            card_padded(&t)
                .gap(px(8.))
                .child(
                    div()
                        .flex()
                        .flex_row()
                        .items_center()
                        .justify_between()
                        .child(title_text("当前剪贴板内容", &t, 15.))
                        .child(text_button("preview-toggle", if self.show_preview { "隐藏内容" } else { "显示内容" }, &t)
                            .on_click(cx.listener(|this, _, _, cx| {
                                this.show_preview = !this.show_preview;
                                if this.show_preview {
                                    this.refresh_clipboard_preview();
                                }
                                cx.notify();
                            }))),
                )
                .when(self.show_preview, |el| el.child(subtitle_text(preview.meta.clone(), &t)).child(
                    div()
                        .min_h(px(80.))
                        .p(px(14.))
                        .rounded(px(12.))
                        .bg(t.icon_bg)
                        .text_size(px(13.))
                        .text_color(t.text_primary)
                        .line_clamp(8)
                        .child(preview.text.clone()),
                )),
        );

        // 全局热键
        let preset = ["Ctrl+Alt+V", "Alt+V", "Ctrl+Shift+V"];
        let mut hotkey_row = div().flex().flex_row().flex_wrap().gap(px(8.));
        for (index, candidate) in preset.iter().enumerate() {
            let value = candidate.to_string();
            let selected = shortcut.eq_ignore_ascii_case(candidate);
            hotkey_row = hotkey_row.child(
                div()
                    .id(("clipboard-hotkey", index))
                    .flex()
                    .items_center()
                    .justify_center()
                    .h(px(30.))
                    .px(px(14.))
                    .rounded(px(15.))
                    .when(selected, |el| el.bg(t.accent).text_color(white()))
                    .when(!selected, |el| el.bg(t.segment_track).text_color(t.segment_fg))
                    .text_size(px(12.))
                    .cursor_pointer()
                    .on_click(cx.listener(move |this, _, _, cx| {
                        this.set_clipboard_shortcut(&value, cx);
                    }))
                    .child(candidate.to_string()),
            );
        }
        content = content.child(
            card_padded(&t)
                .gap(px(10.))
                .child(title_text("全局快捷键", &t, 15.))
                .child(subtitle_text(
                    format!(
                        "按一次切换跨设备剪贴板开关（当前：{}）· {}",
                        shortcut, self.hotkey_status
                    ),
                    &t,
                ))
                .child(hotkey_row),
        );

        content.into_any_element()
    }

    // ================================================================== 运行环境

    fn page_environment(&mut self, cx: &mut Context<Self>) -> AnyElement {
        let t = self.theme.clone();
        let elevated = crate::backend::platform::is_elevated();
        let mut content = div()
            .flex()
            .flex_col()
            .p(px(24.))
            .gap(px(16.))
            .child(self.page_header("运行环境", ""))
            .child(self.settings_link(Page::Settings, cx))
            .when(!self.connected, |el| el.child(self.connection_banner(cx)));

        if !self.env_message.is_empty() {
            content = content.child(
                div()
                    .flex()
                    .flex_row()
                    .items_center()
                    .justify_between()
                    .rounded(px(10.))
                    .bg(t.status_tip_bg)
                    .border_1()
                    .border_color(t.status_tip_border)
                    .px(px(12.))
                    .py(px(8.))
                    .child(
                        div()
                            .flex_1()
                            .min_w(px(0.))
                            .whitespace_normal()
                            .text_size(px(12.))
                            .text_color(t.text_primary)
                            .child(self.env_message.clone()),
                    ),
            );
        }

        // 账号卡（只读展示互联宿主返回的账号状态）
        let logged_in = self.account.as_ref().is_some_and(|a| a.logged_in);
        let account_name = self.account_name_text();
        content = content.child(
            card_padded(&t)
                .gap(px(8.))
                .child(
                    div()
                        .flex()
                        .flex_row()
                        .items_center()
                        .justify_between()
                        .child(title_text("小米账号", &t, 15.))
                        .child(pill(
                            if logged_in { "已登录".to_string() } else { account_name.clone() },
                            if logged_in { t.success } else { t.text_secondary },
                            t.icon_bg,
                        )),
                )
                .child(
                    div()
                        .text_size(px(13.))
                        .text_color(t.text_primary)
                        .child(account_name),
                ),
        );

        content = content.child(div().flex().gap(px(12.))
            .child(secondary_button("advanced", if self.advanced { "收起高级管理" } else { "高级管理 ▾" }, &t)
                .on_click(cx.listener(|this, _, _, cx| {
                    this.advanced = !this.advanced;
                    this.uninstall_target = None;
                    cx.notify();
                }))));
        // 宿主与核心服务
        if let Some(env) = self.environment.clone() {
            let mut host_card = card_padded(&t)
                .gap(px(8.))
                .child(
                    div()
                        .flex()
                        .flex_row()
                        .items_center()
                        .justify_between()
                        .child(title_text("互联宿主", &t, 15.))
                        .child(
                            secondary_button(("env-refresh", 0usize), "重新检测", &t)
                                .on_click(cx.listener(|this, _, _, cx| this.refresh_environment(cx))),
                        ),
                )
                .child(subtitle_text(if env.host_process_id.is_some() { "运行中" } else { "未运行" }, &t))
                .when(self.advanced, |el| el.child(
                    div()
                        .flex()
                        .flex_col()
                        .gap(px(4.))
                        .text_size(px(12.))
                        .text_color(t.text_secondary)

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
                        .child(format!(
                            "宿主路径：{}",
                            env.host_path.clone().unwrap_or_else(|| "未找到".into())
                        )),
                ));

            host_card = host_card.child(
                div()
                    .flex()
                    .flex_row()
                    .items_center()
                    .justify_between()
                    .mt(px(4.))
                    .child(title_text("核心服务", &t, 14.))
                    .child(format!(
                        "{}/{} 运行中",
                        env.running_core_service_count(),
                        env.core_services.len()
                    )),
            );
            if self.advanced {
                // 核心服务行
                let mut services = div().flex().flex_col().gap(px(4.));
                for (index, service) in env.core_services.iter().enumerate() {
                    let name = service.name.clone();
                    let running = service.running;
                    services = services.child(
                        div()
                            .flex()
                            .flex_row()
                            .items_center()
                            .justify_between()
                            .h(px(40.))
                            .px(px(10.))
                            .rounded(px(8.))
                            .bg(t.icon_bg)
                            .child(
                                div()
                                    .flex()
                                    .flex_row()
                                    .items_center()
                                    .gap(px(8.))
                                    .child(div().size(px(8.)).rounded(px(4.)).bg(if running { t.success } else { t.text_tertiary }))
                                    .child(
                                        div()
                                            .text_size(px(13.))
                                            .text_color(t.text_primary)
                                            .child(service.name.clone()),
                                    ),
                            )
                            .child(
                                div()
                                    .flex()
                                    .flex_row()
                                    .items_center()
                                    .gap(px(8.))
                                    .child(
                                        div()
                                            .text_size(px(11.))
                                            .text_color(t.text_secondary)
                                            .child(if service.installed {
                                                if running { "运行中" } else { "已停止" }
                                            } else {
                                                "未安装"
                                            }),
                                    )
                                    .when(service.installed, |el| {
                                        let service_name = name.clone();
                                        el.child(
                                            text_button(
                                                ("env-svc-toggle", index),
                                                if running { "停止" } else { "启动" },
                                                &t,
                                            )
                                            .on_click(cx.listener(move |this, _, _, cx| {
                                                this.set_service_running(vec![service_name.clone()], !running, cx);
                                            })),
                                        )
                                    }),
                            ),
                    );
                }

                host_card = host_card.child(services);

                // MiService / 主服务
                let mut extra = div().flex().flex_row().flex_wrap().gap(px(8.));
                for (label, service) in [
                    ("MiService", &env.mi_service),
                    ("MiPcContinuityService", &env.main_service),
                ] {
                    let running = service.running;
                    extra = extra.child(
                        div()
                            .flex()
                            .flex_row()
                            .items_center()
                            .gap(px(6.))
                            .px(px(10.))
                            .h(px(30.))
                            .rounded(px(15.))
                            .bg(t.icon_bg)
                            .child(div().size(px(8.)).rounded(px(4.)).bg(if running { t.success } else { t.text_tertiary }))
                            .child(
                                div()
                                    .text_size(px(12.))
                                    .text_color(t.text_primary)
                                    .child(label.to_string()),
                            )
                            .child(
                                div()
                                    .text_size(px(11.))
                                    .text_color(t.text_secondary)
                                    .child(if service.installed {
                                        if running { "运行中" } else { "已停止" }
                                    } else {
                                        "未安装"
                                    }),
                            ),
                    );
                }
                host_card = host_card.child(extra);

                // 运行管理
                let service_names: Vec<String> = env
                    .core_services
                    .iter()
                    .filter(|s| s.installed)
                    .map(|s| s.name.clone())
                    .collect();
                let names_start = service_names.clone();
                let names_stop = service_names.clone();
                host_card = host_card.child(divider(&t)).child(
                    div()
                        .flex()
                        .flex_row()
                        .flex_wrap()
                        .gap(px(8.))
                        .child(
                            primary_button(("env-start-core", 0usize), "启动全部核心服务", &t).on_click(
                                cx.listener(move |this, _, _, cx| {
                                    this.set_service_running(names_start.clone(), true, cx);
                                }),
                            ),
                        )
                        .child(
                            secondary_button(("env-stop-core", 0usize), "停止全部核心服务", &t).on_click(
                                cx.listener(move |this, _, _, cx| {
                                    this.set_service_running(names_stop.clone(), false, cx);
                                }),
                            ),
                        ),
                );
            }
            content = content.child(host_card);
        } else {
            content = content.child(card_padded(&t).child(subtitle_text("正在检测运行环境…", &t)));
        }

        // 防火墙
        let fw = self.firewall.clone();
        let mut fw_card = card_padded(&t)
            .gap(px(10.))
            .child(
                div()
                    .flex()
                    .flex_row()
                    .items_center()
                    .justify_between()
                    .child(title_text("Windows 防火墙入向规则", &t, 15.))
                    .child(pill(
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
                            t.text_secondary
                        },
                        t.icon_bg,
                    )),
            )
            .when(self.advanced || fw.needs_allow() || fw.has_blocks(), |el| el.child(subtitle_text(fw.detail(), &t)));

        if fw.supported && !self.advanced && (fw.needs_allow() || fw.has_blocks()) {
            use crate::backend::firewall::FirewallElevatedAction;
            let (label, action) = match (fw.needs_allow(), fw.has_blocks()) {
                (true, true) => ("放行并清除阻止", FirewallElevatedAction::AllowAndUnblock),
                (_, true) => ("清除阻止", FirewallElevatedAction::Unblock),
                _ => ("放行入向", FirewallElevatedAction::Allow),
            };
            fw_card = fw_card.child(primary_button("env-repair", label, &t)
                .on_click(cx.listener(move |this, _, _, cx| this.run_firewall_action(action, cx))));
        }
        if fw.supported && self.advanced {
            fw_card = fw_card.child(
                div()
                    .flex()
                    .flex_row()
                    .flex_wrap()
                    .gap(px(8.))
                    .child(
                        primary_button(("env-fw-allow", 0usize), "放行入向", &t).on_click(cx.listener(
                            |this, _, _, cx| {
                                this.run_firewall_action(
                                    crate::backend::firewall::FirewallElevatedAction::Allow,
                                    cx,
                                );
                            },
                        )),
                    )
                    .child(
                        secondary_button(("env-fw-unblock", 0usize), "清除阻止", &t).on_click(
                            cx.listener(|this, _, _, cx| {
                                this.run_firewall_action(
                                    crate::backend::firewall::FirewallElevatedAction::Unblock,
                                    cx,
                                );
                            }),
                        ),
                    )
                    .child(
                        secondary_button(("env-fw-all", 0usize), "放行 + 清除阻止", &t).on_click(
                            cx.listener(|this, _, _, cx| {
                                this.run_firewall_action(
                                    crate::backend::firewall::FirewallElevatedAction::AllowAndUnblock,
                                    cx,
                                );
                            }),
                        ),
                    )
                    .child(
                        secondary_button(("env-fw-revoke", 0usize), "撤销本应用规则", &t).on_click(
                            cx.listener(|this, _, _, cx| {
                                this.run_firewall_action(
                                    crate::backend::firewall::FirewallElevatedAction::Revoke,
                                    cx,
                                );
                            }),
                        ),
                    )
                    .child(
                        secondary_button(("env-fw-refresh", 0usize), "刷新检测", &t)
                            .on_click(cx.listener(|this, _, _, cx| this.refresh_environment(cx))),
                    ),
            );

        }
        content = content.child(fw_card);

        // 提权

        content = content.child(
            card_padded(&t)
                .gap(px(10.))
                .child(title_text("管理员权限", &t, 15.))
                .child(subtitle_text(
                    if elevated {
                    "已以管理员权限运行"
                    } else {
                    "管理服务和防火墙时按需申请授权"
                    },
                    &t,
                ))

                .child(
                    div()
                        .flex()
                        .flex_row()
                        .gap(px(8.))
                        .when(!elevated, |el| {
                            el.child(
                                secondary_button(("env-restart-elevated", 0usize), "以管理员权限重启", &t)
                                    .on_click(cx.listener(|this, _, _, cx| this.restart_elevated(cx))),
                            )
                        }),
                ),
        );

        if self.advanced {
            // 独立组件
            let env_opt = self.environment.clone();
            let mut components = card_padded(&t).gap(px(10.)).child(title_text("独立组件", &t, 15.));
            let mut any_product = false;
            if let Some(env) = env_opt {
                for (label, product) in [
                    ("小米互联服务（HyperConnect）", env.hyper_connect.clone()),
                    ("AIService", env.ai_service.clone()),
                ] {
                    if let Some(product) = product {
                        any_product = true;
                        let display = product.display_name.clone();
                        let uninstall = product.clone();
                        components = components.child(
                            div()
                                .flex()
                                .flex_row()
                                .items_center()
                                .justify_between()
                                .child(
                                    div()
                                        .flex()
                                        .flex_col()
                                        .child(
                                            div()
                                                .text_size(px(13.))
                                                .text_color(t.text_primary)
                                                .child(format!("{label} · {}", product.version)),
                                        )
                                        .child(
                                            div()
                                                .text_size(px(11.))
                                                .text_color(t.text_secondary)
                                                .child(product.install_directory.clone()),
                                        ),
                                )
                                .child(
                                    danger_button(("env-uninstall", usize::from(label == "AIService")),
                                        if self.uninstall_target.as_deref() == Some(label) {
                                            format!("确认卸载 {display}")
                                        } else {
                                            format!("卸载 {display}")
                                        }, &t)
                                        .on_click(cx.listener(move |this, _, _, cx| {
                                            if this.uninstall_target.as_deref() == Some(label) {
                                                this.uninstall_target = None;
                                                this.launch_uninstaller(uninstall.clone(), cx);
                                            } else {
                                                this.uninstall_target = Some(label.to_owned());
                                            }
                                            cx.notify();
                                        })),
                                ),
                        );
                    }
                }
            }
            if !any_product {
                components = components.child(subtitle_text("未检测到独立组件（HyperConnect / AIService）", &t));
            }
            content = content.child(components);

        }

        content.into_any_element()
    }

    // ================================================================== 通知

    fn page_notifications(&mut self, cx: &mut Context<Self>) -> AnyElement {
        let t = self.theme.clone();
        let entries = self.notification_entries.clone();
        let unread = entries.iter().filter(|e| !e.is_read).count();

        let mut content = div()
            .flex()
            .flex_col()
            .p(px(24.))
            .gap(px(12.))
            .child(
                div()
                    .flex()
                    .flex_row()
                    .items_center()
                    .justify_between()
                    .child(self.page_header("通知", &format!("共 {} 条，未读 {} 条", entries.len(), unread)))
                    .child(
                        div()
                            .flex()
                            .flex_row()
                            .gap(px(8.))
                        .when(unread > 0, |el| el.child(
                                secondary_button(("notif-read-all", 0usize), "全部已读", &t)
                                    .on_click(cx.listener(|this, _, _, cx| {
                                        this.notifications.mark_all_read();
                                        this.refresh_notifications_list();
                                        this.push_cc(cx);
                                        cx.notify();
                                    })),
                        ))
                        .when(!entries.is_empty(), |el| el.child(
                                danger_button(("notif-clear", 0usize), "清空", &t)
                                    .on_click(cx.listener(|this, _, _, cx| {
                                        this.notifications.clear();
                                        this.refresh_notifications_list();
                                        this.push_cc(cx);
                                        cx.notify();
                                    })),
                        )),
                    ),
            );

        if entries.is_empty() {
            content = content.child(
                card_padded(&t)
                    .items_center()
                    .py(px(40.))
                    .child(subtitle_text("暂无通知", &t)),
            );
        } else {
            let mut list = card_padded(&t).gap(px(4.)).p(px(8.));
            for (index, entry) in entries.iter().enumerate() {
                let id = entry.id.clone();
                let is_read = entry.is_read;
                let glyph = entry.glyph().to_string();
                let category_text = entry.category_text().to_string();
                list = list.child(
                    div()
                        .id(("notif-item", index))
                        .flex()
                        .flex_row()
                        .items_start()
                        .gap(px(12.))
                        .px(px(12.))
                        .py(px(10.))
                        .rounded(px(10.))
                        .cursor_pointer()
                        .when(!is_read, |el| el.bg(t.accent_soft))
                        .hover(|style| style.bg(t.nav_item_hover))
                        .on_click(cx.listener(move |this, _, _, cx| {
                            this.notifications.mark_read(&id);
                            this.refresh_notifications_list();
                            this.push_cc(cx);
                            cx.notify();
                        }))
                        .child(
                            div()
                                .size(px(34.))
                                .rounded(px(17.))
                                .bg(t.icon_bg)
                                .flex()
                                .items_center()
                                .justify_center()
                                .text_size(px(16.))
                                .text_color(t.accent)
                                .font_family("Segoe Fluent Icons")
                                .child(glyph),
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
                                        .flex()
                                        .flex_row()
                                        .justify_between()
                                        .child(
                                            div()
                                                .text_size(px(13.))
                                                .text_color(t.text_primary)
                                                .child(entry.title.clone()),
                                        )
                                        .child(
                                            div()
                                                .text_size(px(11.))
                                                .text_color(t.text_tertiary)
                                                .child(format!("{category_text} · {}", entry.time_text())),
                                        ),
                                )
                                .child(
                                    div()
                                        .text_size(px(12.))
                                        .text_color(t.text_secondary)
                                        .child(entry.body.clone()),
                                ),
                        )
                        .when(!is_read, |el| {
                            el.child(
                                div()
                                    .mt(px(8.))
                                    .size(px(8.))
                                    .rounded(px(4.))
                                    .bg(t.badge_bg),
                            )
                        }),
                );
            }
            content = content.child(list);
        }
        content.into_any_element()
    }

    // ================================================================== 日志

    fn page_logs(&mut self, cx: &mut Context<Self>) -> AnyElement {
        let t = self.theme.clone();
        let mut content = div()
            .flex()
            .flex_col()
            .p(px(24.))
            .gap(px(12.))
            .child(self.settings_link(Page::Settings, cx))
            .child(
                div()
                    .flex()
                    .flex_row()
                    .items_center()
                    .justify_between()
                    .child(self.page_header("日志", "最近的应用运行日志（保留 7 天）"))
                    .child(
                        div()
                            .flex()
                            .flex_row()
                            .gap(px(8.))
                            .child(
                                secondary_button(("logs-refresh", 0usize), "刷新", &t)
                                    .on_click(cx.listener(|this, _, _, cx| {
                                        this.load_logs();
                                        cx.notify();
                                    })),
                            )
                            .child(
                                secondary_button(("logs-open-folder", 0usize), "打开日志目录", &t)
                                    .on_click(cx.listener(|this, _, _, _cx| {
                                        crate::backend::platform::open_folder(
                                            &crate::backend::log::log_directory()
                                                .to_string_lossy(),
                                        );
                                        this.toast("已打开日志目录", false);
                                    })),
                            ),
                    ),
            );

        if self.logs.is_empty() {
            content = content.child(
                card_padded(&t)
                    .items_center()
                    .py(px(40.))
                    .child(subtitle_text("暂无日志文件", &t)),
            );
        } else {
            for (index, (name, text)) in self.logs.iter().enumerate() {
                content = content.child(
                    card_padded(&t)
                        .gap(px(6.))
                        .child(title_text(name.clone(), &t, 13.))
                        .child(
                            div()
                                .id(("log-scroll", index))
                                .max_h(px(260.))
                                .overflow_y_scroll()
                                .p(px(10.))
                                .rounded(px(8.))
                                .bg(t.icon_bg)
                                .text_size(px(11.))
                                .text_color(t.text_secondary)
                                .child(text.clone()),
                        )
                        .id(("logs-file", index)),
                );
            }
        }
        content.into_any_element()
    }

    // ================================================================== 设置

    fn page_settings(&mut self, cx: &mut Context<Self>) -> AnyElement {
        let t = self.theme.clone();
        let mut content = div()
            .flex()
            .flex_col()
            .p(px(24.))
            .gap(px(16.))
            .child(self.page_header("设置", ""))
            .child(div().flex().gap(px(16.))
                .child(self.settings_link(Page::Environment, cx))
                .child(self.settings_link(Page::Logs, cx)));

        // 外观
        let current_theme = self.settings.theme.clone();
        let mut theme_row = div().flex().flex_row().gap(px(8.));
        for (label, value) in [("跟随系统", "system"), ("浅色", "light"), ("深色", "dark")] {
            let selected = current_theme.eq_ignore_ascii_case(value);
            let v = value.to_string();
            theme_row = theme_row.child(
                div()
                    .id(("settings-theme", value.len()))
                    .flex()
                    .items_center()
                    .justify_center()
                    .h(px(32.))
                    .px(px(16.))
                    .rounded(px(16.))
                    .when(selected, |el| el.bg(t.accent).text_color(white()))
                    .when(!selected, |el| el.bg(t.segment_track).text_color(t.segment_fg))
                    .text_size(px(13.))
                    .cursor_pointer()
                    .on_click(cx.listener(move |this, _, _, cx| {
                        this.set_theme_mode(&v, cx);
                        cx.notify();
                    }))
                    .child(label),
            );
        }

        let accents: [(&str, Option<&str>); 6] = [
            ("默认蓝", None),
            ("青", Some("#00B7C3")),
            ("绿", Some("#05C575")),
            ("橙", Some("#FF9800")),
            ("紫", Some("#7C5CFF")),
            ("红", Some("#FA311B")),
        ];
        let current_accent = self.settings.accent_color.clone();
        let mut accent_row = div().flex().flex_row().flex_wrap().gap(px(8.));
        for (index, (label, value)) in accents.iter().enumerate() {
            let selected = match (value, current_accent.as_deref()) {
                (None, None) => true,
                (Some(v), Some(cur)) => v.eq_ignore_ascii_case(cur),
                _ => false,
            };
            let color = match value {
                Some(hex) => {
                    let stripped = hex.trim_start_matches('#');
                    u32::from_str_radix(stripped, 16).unwrap_or(0x3482FF)
                }
                None => 0x3482FF,
            };
            let owned = value.map(|v| v.to_string());
            accent_row = accent_row.child(
                div()
                    .id(("settings-accent", index))
                    .flex()
                    .flex_row()
                    .items_center()
                    .gap(px(6.))
                    .h(px(30.))
                    .px(px(10.))
                    .rounded(px(15.))
                    .border_1()
                    .border_color(if selected { t.accent } else { t.card_border })
                    .cursor_pointer()
                    .on_click(cx.listener(move |this, _, _, cx| {
                        this.set_accent_color(owned.clone(), cx);
                        cx.notify();
                    }))
                    .child(div().size(px(14.)).rounded(px(7.)).bg(rgb(color)))
                    .child(
                        div()
                            .text_size(px(12.))
                            .text_color(t.text_primary)
                            .child(*label),
                    ),
            );
        }

        content = content.child(
            card_padded(&t)
                .gap(px(12.))
                .child(title_text("外观", &t, 15.))
                .child(
                    div()
                        .flex()
                        .flex_row()
                        .items_center()
                        .justify_between()
                        .child(div().text_size(px(13.)).text_color(t.text_primary).child("主题模式"))
                        .child(theme_row),
                )
                .child(divider(&t))
                .child(
                    div()
                        .flex()
                        .flex_col()
                        .gap(px(8.))
                        .child(div().text_size(px(13.)).text_color(t.text_primary).child("强调色"))
                        .child(accent_row),
                ),
        );

        // 启动与托盘
        let auto_start = self.settings.auto_start;
        let minimize_to_tray = self.settings.minimize_to_tray;
        let minimize_on_minimize = self.settings.minimize_to_tray_on_minimize;
        let check_updates = self.settings.check_updates_on_startup;
        let run_elevated = self.settings.run_elevated;

        content = content.child(
            card_padded(&t)
                .gap(px(12.))
                .child(title_text("启动与托盘", &t, 15.))
                .child(self.setting_switch_row(
                    "开机自动启动",
                    "登录 Windows 后自动启动小米互联",
                    "settings-auto-start",
                    auto_start,
                    cx,
                    |this, enabled, cx| this.set_auto_start(enabled, cx),
                ))
                .child(self.setting_switch_row(
                    "关闭窗口时最小化到托盘",
                    "关闭主窗口时隐藏到托盘，继续接收互传与投屏",
                    "settings-minimize-tray",
                    minimize_to_tray,
                    cx,
                    |this, enabled, cx| this.set_minimize_to_tray(enabled, cx),
                ))
                .child(self.setting_switch_row(
                    "最小化时隐藏到托盘",
                    "把窗口最小化时收进系统托盘",
                    "settings-minimize-on-minimize",
                    minimize_on_minimize,
                    cx,
                    |this, enabled, cx| this.set_minimize_on_minimize(enabled, cx),
                )),
        );

        // 权限与更新
        content = content.child(
            card_padded(&t)
                .gap(px(12.))
                .child(title_text("权限与更新", &t, 15.))
                .child(self.setting_switch_row(
                    "启动时检查更新",
                    "打开应用时向 GitHub Releases 检查新版本",
                    "settings-check-updates",
                    check_updates,
                    cx,
                    |this, enabled, cx| this.set_check_updates_on_startup(enabled, cx),
                ))
                .child(self.setting_switch_row(
                    "默认以管理员权限运行",
                "下次启动时申请管理员权限",
                    "settings-run-elevated",
                    run_elevated,
                    cx,
                    |this, enabled, cx| this.set_run_elevated(enabled, cx),
                ))
                .child(
                    div()
                        .flex()
                        .flex_row()
                        .gap(px(8.))
                        .child(
                            secondary_button(("settings-open-data", 0usize), "打开数据目录", &t)
                                .on_click(cx.listener(|this, _, _, _cx| {
                                    crate::backend::platform::open_folder(
                                        &crate::backend::util::data_directory()
                                            .to_string_lossy(),
                                    );
                                    this.toast("已打开数据目录", false);
                                })),
                        ),
                ),
        );

        // 更新
        let update = self.update_result.clone();
        let mut update_card = card_padded(&t).gap(px(8.)).child(
            div()
                .flex()
                .flex_row()
                .items_center()
                .justify_between()
                .child(title_text("版本更新", &t, 15.))
                .child(
                    secondary_button(
                        ("env-check-update", 0usize),
                        if self.update_checking { "检查中…" } else { "检查更新" },
                        &t,
                    )
                    .on_click(cx.listener(|this, _, _, cx| this.check_updates(cx))),
                ),
        );
        update_card = update_card.child(subtitle_text(
            format!("当前版本：{}", crate::backend::updater::CURRENT_VERSION),
            &t,
        ));
        if let Some(update) = update {
            if let Some(error) = update.error.clone() {
                update_card = update_card.child(
                    div()
                        .text_size(px(12.))
                        .text_color(t.error)
                        .child(format!("检查失败：{error}")),
                );
            } else if update.has_update {
                let url = update.release_url.clone();
                update_card = update_card
                    .child(
                        div()
                            .text_size(px(13.))
                            .text_color(t.accent)
                            .child(format!("发现新版本：{}", update.latest_version)),
                    )
                    .when_some(update.notes.clone(), |el, notes| {
                        el.child(
                            div()
                                .text_size(px(11.))
                                .text_color(t.text_secondary)
                                .line_clamp(6)
                                .child(notes),
                        )
                    })
                    .child(
                        primary_button(("env-open-release", 0usize), "打开 Release 页面", &t).on_click(
                            cx.listener(move |this, _, _, _cx| {
                                if !crate::backend::updater::open_release_page(url.as_deref()) {
                                    this.toast("无法打开 Release 页面", true);
                                }
                            }),
                        ),
                    );
            } else if self.update_checking_done {
                update_card = update_card
                    .child(subtitle_text(format!("已是最新版本：{}", update.latest_version), &t));
            }
        }
        content = content.child(update_card);
        content.into_any_element()
    }

    fn setting_switch_row<F>(
        &self,
        title: &'static str,
        desc: &'static str,
        id: &'static str,
        enabled: bool,
        cx: &mut Context<Self>,
        toggle: F,
    ) -> Stateful<Div>
    where
        F: Fn(&mut Self, bool, &mut Context<Self>) + 'static,
    {
        let t = self.theme.clone();
        let label_id = format!("{id}-label");
        // 用一个独立的小开关元素；整行点击也可切换
        div()
            .id(label_id)
            .flex()
            .flex_row()
            .items_center()
            .justify_between()
            .gap(px(12.))
            .cursor_pointer()
            .on_click(cx.listener(move |this, _, _, cx| {
                toggle(this, !enabled, cx);
                cx.notify();
            }))
            .child(
                div()
                    .flex()
                    .flex_col()
                    .gap(px(2.))
                    .child(
                        div()
                            .text_size(px(13.))
                            .text_color(t.text_primary)
                            .child(title),
                    )
                    .child(
                        div()
                            .text_size(px(11.))
                            .text_color(t.text_secondary)
                            .child(desc),
                    ),
            )
            .child(toggle_switch(id, enabled, &t))
    }

    // ================================================================== 对话框

    pub fn render_dialog(&mut self, cx: &mut Context<Self>) -> Option<AnyElement> {
        let t = self.theme.clone();
        match self.dialog {
            Dialog::None => None,
            Dialog::IncomingTransfer => {
                let text = if self.inbox_text.is_empty() {
                    "对方请求发送文件".to_string()
                } else {
                    self.inbox_text.clone()
                };
                let pending = self.pending_transfer.as_ref();
                let card = div()
                    .flex()
                    .flex_col()
                    .gap(px(12.))
                    .w(px(360.))
                    .p(px(20.))
                    .rounded(px(16.))
                    .bg(t.card_fill_solid)
                    .border_1()
                    .border_color(t.card_border)
                    .shadow_lg()
                    .child(title_text("收到互传请求", &t, 16.))
                    .child(
                        div()
                            .text_size(px(13.))
                            .text_color(t.text_primary)
                            .child(text),
                    )
                    .when_some(pending.cloned(), |el, pending| {
                        el.child(
                            div()
                                .text_size(px(11.))
                                .text_color(t.text_secondary)
                                .child(format!("文件数：{}", pending.file_count)),
                        )
                    })
                    .child(
                        div()
                            .flex()
                            .flex_row()
                            .justify_end()
                            .gap(px(8.))
                            .child(
                                text_button(("dialog-later", 0usize), "稍后处理", &t).on_click(
                                    cx.listener(|this, _, _, cx| {
                                        this.dialog = Dialog::None;
                                        cx.notify();
                                    }),
                                ),
                            )
                            .child(
                                secondary_button(("dialog-reject", 0usize), "拒绝", &t).on_click(
                                    cx.listener(|this, _, _, cx| this.respond_transfer(false, cx)),
                                ),
                            )
                            .child(
                                primary_button(("dialog-accept", 0usize), "接受", &t).on_click(
                                    cx.listener(|this, _, _, cx| this.respond_transfer(true, cx)),
                                ),
                            ),
                    );
                Some(card.into_any_element())
            }
            Dialog::CancelTransfer => {
                let card = div()
                    .flex()
                    .flex_col()
                    .gap(px(12.))
                    .w(px(340.))
                    .p(px(20.))
                    .rounded(px(16.))
                    .bg(t.card_fill_solid)
                    .border_1()
                    .border_color(t.card_border)
                    .shadow_lg()
                    .child(title_text("取消传输", &t, 16.))
                    .child(subtitle_text("确定要取消当前传输任务吗？", &t))
                    .child(
                        div()
                            .flex()
                            .flex_row()
                            .justify_end()
                            .gap(px(8.))
                            .child(
                                secondary_button(("cancel-dialog-no", 0usize), "继续传输", &t).on_click(
                                    cx.listener(|this, _, _, cx| {
                                        this.dialog = Dialog::None;
                                        cx.notify();
                                    }),
                                ),
                            )
                            .child(
                                danger_button(("cancel-dialog-yes", 0usize), "取消传输", &t).on_click(
                                    cx.listener(|this, _, _, cx| this.cancel_transfer(None, cx)),
                                ),
                            ),
                    );
                Some(card.into_any_element())
            }
            Dialog::QrCode => {
                let scanned = self.qr_status.as_ref().is_some_and(|s| matches!(s.status.as_str(), "scanned" | "confirming"));
                let card = div()
                    .flex()
                    .flex_col()
                    .gap(px(12.))
                    .w(px(420.))
                    .p(px(20.))
                    .rounded(px(16.))
                    .bg(t.card_fill_solid)
                    .border_1()
                    .border_color(t.card_border)
                    .shadow_lg()
                    .child(title_text("扫码添加设备", &t, 16.))
                    .child(subtitle_text(
                        if scanned { "请在手机上确认添加" } else { "使用手机上的小米互传或妙享桌面扫码" },
                        &t,
                    ))
                    .child(div().flex().justify_center().child(match self.qr_image.clone() {
                        Some(image) => img(image).size(px(288.)).into_any_element(),
                        None if self.qr_session.as_ref().is_some_and(|s| s.qr_value.is_empty()) =>
                            subtitle_text("正在等待设备二维码…", &t).into_any_element(),
                        None => subtitle_text("二维码不可用，请取消后重试", &t).into_any_element(),
                    }))
                    .child(
                        div()
                            .flex()
                            .flex_row()
                            .justify_end()
                            .gap(px(8.))
                            .child(
                                secondary_button(("qr-cancel", 0usize), "取消", &t).on_click(
                                    cx.listener(|this, _, _, cx| {
                                        this.cancel_add_device_qr(cx);
                                        cx.notify();
                                    }),
                                ),
                            ),
                    );
                Some(card.into_any_element())
            }
        }
    }
}

fn device_icon_path(device_type: &str) -> &'static str {
    match device_type.to_lowercase().as_str() {
        "pad" | "tablet" => "icons/device/ApplePad.svg",
        "pc" | "computer" => "icons/device/ApplePC.svg",
        _ => "icons/device/ApplePhone.svg",
    }
}

fn transfer_status_text(status: &str) -> String {
    match status {
        "waiting" | "pending" => "等待中".into(),
        "running" | "transferring" | "in_progress" => "传输中".into(),
        "completed" | "done" | "success" => "已完成".into(),
        "failed" | "error" => "失败".into(),
        "cancelled" | "canceled" => "已取消".into(),
        "paused" => "已暂停".into(),
        other => other.to_string(),
    }
}
