//! 通用控件样式助手：卡片、按钮、开关、分段控制等（统一系统 UI 字体与圆角）。

use crate::ui::theme::Theme;
use gpui::prelude::*;
use gpui::{
    Div, ElementId, FontWeight, Rgba, SharedString, Stateful, div, font, px, rgb, svg, Svg,
};

// `.SystemUIFont` 由 GPUI 映射为 Windows 系统界面字体（中文环境为 Microsoft YaHei UI），不内嵌字体文件。
pub const FONT_FAMILY: &str = ".SystemUIFont";

pub fn tfont() -> gpui::Font {
    font(FONT_FAMILY)
}

pub fn white() -> Rgba {
    rgb(0xFFFFFF)
}

pub fn card(t: &Theme) -> Div {
    div()
        .flex()
        .flex_col()
        .bg(t.card_fill_solid)
        .border_1()
        .border_color(t.card_border)
        .rounded(px(16.))
        .shadow_sm()
}

pub fn card_padded(t: &Theme) -> Div {
    card(t).p(px(20.))
}

pub fn title_text(text: impl Into<SharedString>, t: &Theme, size: f32) -> Div {
    div()
        .text_size(px(size))
        .font_weight(FontWeight::MEDIUM)
        .text_color(t.text_primary)
        .child(text.into())
}

pub fn subtitle_text(text: impl Into<SharedString>, t: &Theme) -> Div {
    div()
        .text_size(px(12.))
        .text_color(t.text_secondary)
        .child(text.into())
}

/// 主按钮（强调色填充）。
pub fn primary_button(id: impl Into<ElementId>, label: impl Into<SharedString>, t: &Theme) -> Stateful<Div> {
    div()
        .id(id)
        .flex()
        .items_center()
        .justify_center()
        .h(px(34.))
        .px(px(16.))
        .rounded(px(8.))
        .bg(t.accent)
        .text_color(white())
        .text_size(px(13.))
        .font_weight(FontWeight::MEDIUM)
        .cursor_pointer()
        .hover(|s| s.bg(t.accent_hover))
        .active(|s| s.bg(t.accent_pressed))
        .child(label.into())
}

/// 次级按钮（白底描边）。
pub fn secondary_button(id: impl Into<ElementId>, label: impl Into<SharedString>, t: &Theme) -> Stateful<Div> {
    div()
        .id(id)
        .flex()
        .items_center()
        .justify_center()
        .h(px(34.))
        .px(px(14.))
        .rounded(px(8.))
        .bg(t.button_normal)
        .border_1()
        .border_color(t.card_border)
        .text_color(t.text_primary)
        .text_size(px(13.))
        .cursor_pointer()
        .hover(|s| s.bg(t.button_hover))
        .active(|s| s.bg(t.button_click))
        .child(label.into())
}

/// 危险操作按钮（红色描边 / 浅红底）。
pub fn danger_button(id: impl Into<ElementId>, label: impl Into<SharedString>, t: &Theme) -> Stateful<Div> {
    div()
        .id(id)
        .flex()
        .items_center()
        .justify_center()
        .h(px(34.))
        .px(px(14.))
        .rounded(px(8.))
        .bg(t.button_normal)
        .border_1()
        .border_color(t.card_border)
        .text_color(t.error)
        .text_size(px(13.))
        .cursor_pointer()
        .hover(|s| s.bg(t.button_hover))
        .active(|s| s.bg(t.button_click))
        .child(label.into())
}

/// 小型链接风格按钮。
pub fn text_button(id: impl Into<ElementId>, label: impl Into<SharedString>, t: &Theme) -> Stateful<Div> {
    div()
        .id(id)
        .flex()
        .items_center()
        .justify_center()
        .h(px(28.))
        .px(px(10.))
        .rounded(px(6.))
        .text_color(t.accent)
        .text_size(px(12.))
        .cursor_pointer()
        .hover(|s| s.bg(t.nav_item_hover))
        .child(label.into())
}

/// 状态小标签（圆角胶囊）。
pub fn pill(label: impl Into<SharedString>, fg: Rgba, bg: Rgba) -> Div {
    div()
        .flex()
        .items_center()
        .justify_center()
        .h(px(22.))
        .px(px(8.))
        .rounded(px(11.))
        .bg(bg)
        .text_color(fg)
        .text_size(px(11.))
        .child(label.into())
}

/// 开关样式的小圆点 + 轨道。
pub fn toggle_switch(id: impl Into<ElementId>, enabled: bool, t: &Theme) -> Stateful<Div> {
    let knob_left = if enabled { px(20.) } else { px(2.) };
    div()
        .id(id)
        .relative()
        .w(px(40.))
        .h(px(22.))
        .rounded(px(11.))
        .bg(if enabled { t.accent } else { t.progress_track })
        .cursor_pointer()
        .child(
            div()
                .absolute()
                .top(px(2.))
                .left(knob_left)
                .size(px(18.))
                .rounded(px(9.))
                .bg(rgb(0xFFFFFF))
                .shadow_sm(),
        )
}

/// 分段控制条：`options` 为（文案，是否选中）。
pub fn segmented(
    id_prefix: &'static str,
    options: Vec<(String, bool)>,
    t: &Theme,
) -> Stateful<Div> {
    let mut row = div()
        .id((id_prefix, 0usize))
        .flex()
        .flex_row()
        .items_center()
        .h(px(34.))
        .p(px(3.))
        .rounded(px(9.))
        .bg(t.segment_track);
    for (index, (label, selected)) in options.into_iter().enumerate() {
        let id = ElementId::named_usize(id_prefix, index + 1);
        row = row.child(
            div()
                .id(id)
                .flex()
                .flex_1()
                .items_center()
                .justify_center()
                .h(px(28.))
                .px(px(12.))
                .rounded(px(7.))
                .when(selected, |el| el.bg(t.segment_selected).shadow_sm())
                .text_size(px(12.))
                .text_color(if selected {
                    t.segment_selected_fg
                } else {
                    t.segment_fg
                })
                .cursor_pointer()
                .child(label),
        );
    }
    row
}

pub fn icon(path: impl Into<SharedString>, size: f32, color: Rgba) -> Svg {
    svg().path(path.into()).size(px(size)).text_color(color)
}

pub fn divider(t: &Theme) -> Div {
    div().w_full().h(px(1.)).bg(t.divider)
}

pub fn clipboard_state(enabled: bool, effective: bool) -> &'static str {
    if effective {
        "已开启"
    } else if enabled {
        "已开启，暂未生效"
    } else {
        "已关闭"
    }
}
