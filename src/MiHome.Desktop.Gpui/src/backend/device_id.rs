//! 设备 ID 编码规则：按十六进制解析；发往原生时保持原生返回的原始大小写
//! （`smart_share::DevicesManager` 按字符串精确查表，改大小写会让妙享桌面回落失败分支）。

const NATIVE_HEX_LENGTH: usize = 8;

fn parse_hex(text: &str) -> Option<u64> {
    if text.is_empty() || text.len() > NATIVE_HEX_LENGTH || !text.chars().all(|c| c.is_ascii_hexdigit()) {
        return None;
    }
    u64::from_str_radix(text, 16).ok()
}

/// 规范化：去空白与 `0x` 前缀，1–8 位十六进制固定为 8 位小写；其它形式原样返回。
pub fn normalize(device_id: Option<&str>) -> Option<String> {
    let raw = device_id?;
    let mut text = raw.trim();
    if text.len() >= 2 && text[..2].eq_ignore_ascii_case("0x") {
        text = &text[2..];
    }
    match parse_hex(text) {
        Some(value) => Some(format!("{value:08x}")),
        None => Some(text.to_string()),
    }
}

/// 发往原生时使用的 device_id：8 位十六进制保持原大小写；短形式按调用方大小写风格补齐。
pub fn for_native(device_id: Option<&str>) -> Option<String> {
    let raw = device_id?;
    let mut text = raw.trim();
    if text.len() >= 2 && text[..2].eq_ignore_ascii_case("0x") {
        text = &text[2..];
    }
    let value = match parse_hex(text) {
        Some(value) => value,
        None => return Some(text.to_string()),
    };
    if text.len() == NATIVE_HEX_LENGTH {
        return Some(text.to_string());
    }
    if text.chars().any(|c| c.is_ascii_uppercase()) {
        Some(format!("{value:08X}"))
    } else {
        Some(format!("{value:08x}"))
    }
}

/// `"10001"` 与 `"00010001"` 视为同一台设备。
pub fn are_equivalent(left: Option<&str>, right: Option<&str>) -> bool {
    match (normalize(left), normalize(right)) {
        (Some(a), Some(b)) => a.eq_ignore_ascii_case(&b),
        _ => false,
    }
}
