//! 主题令牌：浅色 / 深色两套调色板（与 WPF 版 `Themes/Colors.Light.xaml` / `Colors.Dark.xaml` 对齐），
//! 强调色可由设置覆盖（默认 `#3482FF`）。

use gpui::{Rgba, rgb, rgba};

/// `0xAARRGGBB` → gpui `Rgba`（gpui::rgba 是 `0xRRGGBBAA`）。
pub fn argb(value: u32) -> Rgba {
    rgba(((value & 0x00FF_FFFF) << 8) | (value >> 24))
}

pub fn hex(value: u32) -> Rgba {
    rgb(value)
}

#[derive(Clone, Debug)]
pub struct Theme {
    pub dark: bool,
    pub accent: Rgba,
    pub accent_hover: Rgba,
    pub accent_pressed: Rgba,
    pub accent_soft: Rgba,
    pub window_bg: Rgba,
    pub panel_bg: Rgba,
    pub panel_bg_alt: Rgba,
    pub text_primary: Rgba,
    pub text_secondary: Rgba,
    pub text_tertiary: Rgba,
    pub success: Rgba,
    pub warning: Rgba,
    pub error: Rgba,
    pub danger: Rgba,
    pub link: Rgba,
    pub card_fill: Rgba,
    pub card_fill_solid: Rgba,
    pub card_border: Rgba,
    pub card_hover: Rgba,
    pub divider: Rgba,
    pub icon_bg: Rgba,
    pub avatar_fill: Rgba,
    pub nav_panel: Rgba,
    pub nav_item_hover: Rgba,
    pub nav_item_selected: Rgba,
    pub nav_item_fg: Rgba,
    pub nav_item_selected_fg: Rgba,
    pub nav_group_fg: Rgba,
    pub input_bg: Rgba,
    pub input_border: Rgba,
    pub button_normal: Rgba,
    pub button_hover: Rgba,
    pub button_click: Rgba,
    pub segment_track: Rgba,
    pub segment_selected: Rgba,
    pub segment_fg: Rgba,
    pub segment_selected_fg: Rgba,
    pub progress_track: Rgba,
    pub title_text: Rgba,
    pub caption_hover: Rgba,
    pub caption_pressed: Rgba,
    pub nav_rail_fg: Rgba,
    pub nav_rail_hover: Rgba,
    pub nav_rail_active: Rgba,
    pub nav_rail_active_fg: Rgba,
    pub status_tip_bg: Rgba,
    pub status_tip_border: Rgba,
    pub cc_primary: Rgba,
    pub cc_secondary: Rgba,
    pub cc_function_label: Rgba,
    pub cc_func_bg: Rgba,
    pub cc_hover: Rgba,
    pub cc_pressed: Rgba,
    pub cc_border: Rgba,
    pub cc_desc: Rgba,
    pub cc_device_icon_fill: Rgba,
    pub cc_status: Rgba,
    pub cc_circle_dark_fill: Rgba,
    pub badge_bg: Rgba,
}

impl Theme {
    pub fn from_settings(settings: &crate::backend::settings::AppSettings) -> Self {
        let dark = match settings.theme.as_str() {
            "dark" => true,
            "light" => false,
            _ => !crate::backend::platform::system_prefers_light(),
        };
        let accent = settings
            .accent_color
            .as_deref()
            .and_then(parse_hex_color)
            .unwrap_or(0x3482FF);
        Self::new(dark, accent)
    }

    pub fn new(dark: bool, accent: u32) -> Self {
        let accent_color = argb(0xFF00_0000 | accent);
        let accent_hover = argb(0xFF00_0000 | mix(accent, 0xFFFFFF, 0.14));
        let accent_pressed = argb(0xFF00_0000 | mix(accent, 0x000000, 0.10));
        let accent_soft = if dark {
            argb(0x33000000 | accent)
        } else {
            argb(0x1A000000 | accent)
        };

        if dark {
            Self {
                dark,
                accent: accent_color,
                accent_hover,
                accent_pressed,
                accent_soft,
                window_bg: hex(0x202124),
                panel_bg: hex(0x2C313B),
                panel_bg_alt: hex(0x252A32),
                text_primary: hex(0xE8E8E8),
                text_secondary: hex(0xA0A0A0),
                text_tertiary: hex(0x7A7F87),
                success: hex(0x05C575),
                warning: hex(0xFFB020),
                error: hex(0xFF6A55),
                danger: hex(0xFE3333),
                link: hex(0x5AA2FF),
                card_fill: argb(0x1AFFFFFF),
                card_fill_solid: hex(0x262A30),
                card_border: argb(0x14FFFFFF),
                card_hover: argb(0x14FFFFFF),
                divider: argb(0x14FFFFFF),
                icon_bg: argb(0x14FFFFFF),
                avatar_fill: argb(0x14FFFFFF),
                nav_panel: argb(0x1AFFFFFF),
                nav_item_hover: argb(0x14FFFFFF),
                nav_item_selected: argb(0x333482FF),
                nav_item_fg: hex(0xC3C8D0),
                nav_item_selected_fg: hex(0xF2FFFFFF),
                nav_group_fg: hex(0x8A8F97),
                input_bg: hex(0x3D3D3D),
                input_border: hex(0x555555),
                button_normal: hex(0x2D2D2D),
                button_hover: hex(0x3D3D3D),
                button_click: hex(0x252525),
                segment_track: argb(0x1AFFFFFF),
                segment_selected: argb(0x14FFFFFF),
                segment_fg: argb(0xF2FFFFFF),
                segment_selected_fg: hex(0x6FA8FF),
                progress_track: argb(0x1FFFFFFF),
                title_text: argb(0xE6FFFFFF),
                caption_hover: argb(0x1AFFFFFF),
                caption_pressed: argb(0x26FFFFFF),
                nav_rail_fg: argb(0xB3FFFFFF),
                nav_rail_hover: argb(0x44FFFFFF),
                nav_rail_active: argb(0x33FFFFFF),
                nav_rail_active_fg: hex(0x478FFF),
                status_tip_bg: argb(0x1F3482FF),
                status_tip_border: argb(0x663482FF),
                cc_primary: argb(0xF2FFFFFF),
                cc_secondary: argb(0xCCFFFFFF),
                cc_function_label: argb(0x80FFFFFF),
                cc_func_bg: hex(0x2D2D2D),
                cc_hover: hex(0x3D3D3D),
                cc_pressed: hex(0x252525),
                cc_border: argb(0x26FFFFFF),
                cc_desc: argb(0xCCCCCC80),
                cc_device_icon_fill: argb(0x0AFFFFFF),
                cc_status: hex(0x6FA8FF),
                cc_circle_dark_fill: argb(0x18FFFFFF),
                badge_bg: hex(0xFE3333),
            }
        } else {
            Self {
                dark,
                accent: accent_color,
                accent_hover,
                accent_pressed,
                accent_soft,
                window_bg: hex(0xF3F3F3),
                panel_bg: hex(0xF3F3F3),
                panel_bg_alt: hex(0xFFFFFF),
                text_primary: hex(0x1D2129),
                text_secondary: hex(0x888C94),
                text_tertiary: hex(0xA6ABB3),
                success: hex(0x05C575),
                warning: hex(0xFF9800),
                error: hex(0xFA311B),
                danger: hex(0xFE3333),
                link: hex(0x0D84FF),
                card_fill: argb(0xB2FFFFFF),
                card_fill_solid: hex(0xFFFFFF),
                card_border: argb(0x14000000),
                card_hover: argb(0x0A000000),
                divider: argb(0x14000000),
                icon_bg: argb(0x0D000000),
                avatar_fill: argb(0x0A000000),
                nav_panel: argb(0x66FFFFFF),
                nav_item_hover: argb(0x0F000000),
                nav_item_selected: argb(0x1A3482FF),
                nav_item_fg: hex(0x4A4F57),
                nav_item_selected_fg: hex(0x3482FF),
                nav_group_fg: hex(0x8A8F97),
                input_bg: hex(0xFFFFFF),
                input_border: hex(0xC9CDD4),
                button_normal: hex(0xF7FBFE),
                button_hover: hex(0xF0F0F0),
                button_click: hex(0xE8E8E8),
                segment_track: argb(0x0D000000),
                segment_selected: hex(0xFFFFFF),
                segment_fg: argb(0xCC000000),
                segment_selected_fg: hex(0x3482FF),
                progress_track: argb(0x1F000000),
                title_text: argb(0xCC000000),
                caption_hover: argb(0x0A000000),
                caption_pressed: argb(0x14000000),
                nav_rail_fg: argb(0x99000000),
                nav_rail_hover: argb(0x0F000000),
                nav_rail_active: argb(0x66FFFFFF),
                nav_rail_active_fg: hex(0x3482FF),
                status_tip_bg: hex(0xE6EFFF),
                status_tip_border: hex(0x99C0FF),
                cc_primary: argb(0xCC000000),
                cc_secondary: argb(0x99000000),
                cc_function_label: argb(0xB3000000),
                cc_func_bg: hex(0xFFFFFF),
                cc_hover: hex(0xF5F5F5),
                cc_pressed: hex(0xEBEBEB),
                cc_border: argb(0x19000000),
                cc_desc: argb(0x99333333),
                cc_device_icon_fill: argb(0x0F000000),
                cc_status: hex(0x3482FF),
                cc_circle_dark_fill: argb(0xB3FFFFFF),
                badge_bg: hex(0xFE3333),
            }
        }
    }

    pub fn panel_bg_of(&self, solid: bool) -> Rgba {
        if solid {
            self.panel_bg_alt
        } else {
            self.panel_bg
        }
    }
}

fn parse_hex_color(text: &str) -> Option<u32> {
    let text = text.trim().trim_start_matches('#');
    if text.len() == 6 {
        u32::from_str_radix(text, 16).ok()
    } else if text.len() == 8 {
        // RRGGBBAA 格式的强调色
        u32::from_str_radix(&text[..6], 16).ok()
    } else {
        None
    }
}

fn mix(color: u32, other: u32, ratio: f32) -> u32 {
    let channel = |shift: u32| -> u32 {
        let a = ((color >> shift) & 0xFF) as f32;
        let b = ((other >> shift) & 0xFF) as f32;
        (a + (b - a) * ratio).clamp(0.0, 255.0).round() as u32
    };
    (channel(16) << 16) | (channel(8) << 8) | channel(0)
}
