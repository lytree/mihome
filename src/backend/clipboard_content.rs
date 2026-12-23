//! 读取**当前**系统剪贴板内容用于界面展示（只读：不监听、不留历史、不落盘）。

use std::sync::Mutex;
use windows::Win32::Foundation::{HGLOBAL, HANDLE};
use windows::Win32::System::DataExchange::{
    CloseClipboard, GetClipboardData, GetClipboardSequenceNumber, IsClipboardFormatAvailable,
    OpenClipboard,
};
use windows::Win32::System::Memory::{GlobalLock, GlobalSize, GlobalUnlock};
use windows::Win32::UI::Shell::{DragQueryFileW, HDROP};

const CF_UNICODETEXT: u32 = 13;
const CF_HDROP: u32 = 15;
const CF_DIB: u32 = 8;
const MAX_PREVIEW_LENGTH: usize = 280;

#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct ClipboardContentPreview {
    /// text / files / image / empty / busy
    pub kind: String,
    pub text: String,
    pub meta: String,
    pub has_content: bool,
}

pub fn clear_cache() {
    if let Ok(mut cache) = CACHE.lock() {
        *cache = None;
    }
}

struct Cache {
    sequence: u32,
    lines: i32,
    preview: ClipboardContentPreview,
}

static CACHE: Mutex<Option<Cache>> = Mutex::new(None);

/// 读一次当前剪贴板；`max_lines` 为预览最多显示几行。
pub fn read(max_lines: i32) -> ClipboardContentPreview {
    let lines = max_lines.max(1);
    let sequence = unsafe { GetClipboardSequenceNumber() };
    if sequence != 0 {
        if let Ok(guard) = CACHE.lock() {
            if let Some(cache) = guard.as_ref() {
                if cache.sequence == sequence && cache.lines == lines {
                    return cache.preview.clone();
                }
            }
        }
    }

    let preview = read_core(lines);
    if sequence != 0 && preview.kind != "busy" {
        if let Ok(mut guard) = CACHE.lock() {
            *guard = Some(Cache {
                sequence,
                lines,
                preview: preview.clone(),
            });
        }
    }
    preview
}

fn read_core(max_lines: i32) -> ClipboardContentPreview {
    unsafe {
        if OpenClipboard(None).is_err() {
            // 剪贴板被别的程序占用时返回可读提示
            return ClipboardContentPreview {
                kind: "busy".into(),
                text: "剪贴板正被其他程序占用".into(),
                meta: "读取失败".into(),
                has_content: false,
            };
        }

        let result = (|| {
            if IsClipboardFormatAvailable(CF_UNICODETEXT).is_ok() {
                if let Ok(handle) = GetClipboardData(CF_UNICODETEXT) {
                    if let Some(raw) = read_wide_from_handle(handle) {
                        if !raw.trim().is_empty() {
                            let text = trim_text(&raw, max_lines);
                            return ClipboardContentPreview {
                                kind: "text".into(),
                                text,
                                meta: if raw.len() > MAX_PREVIEW_LENGTH { "文本 · 节选".into() } else { format!("文本 · {} 字", raw.chars().count()) },
                                has_content: true,
                            };
                        }
                    }
                }
            }

            if IsClipboardFormatAvailable(CF_HDROP).is_ok() {
                if let Ok(handle) = GetClipboardData(CF_HDROP) {
                    let hdrop = HDROP(handle.0);
                    let count = DragQueryFileW(hdrop, u32::MAX, None) as usize;
                    if count > 0 {
                        let mut names = Vec::new();
                        for index in 0..count.min(3) {
                            let length = DragQueryFileW(hdrop, index as u32, None) as usize;
                            let mut buffer = vec![0u16; length + 1];
                            let copied = DragQueryFileW(hdrop, index as u32, Some(&mut buffer)) as usize;
                            let full = String::from_utf16_lossy(&buffer[..copied.min(length)]);
                            let name = full
                                .rsplit(['\\', '/'])
                                .next()
                                .unwrap_or(full.as_str())
                                .to_string();
                            if !name.trim().is_empty() {
                                names.push(name);
                            }
                        }
                        let mut text = names.join("\n");
                        if count > names.len() {
                            text.push_str(&format!("\n…另有 {} 个文件", count - names.len()));
                        }
                        return ClipboardContentPreview {
                            kind: "files".into(),
                            text,
                            meta: format!("文件 · {count} 个"),
                            has_content: true,
                        };
                    }
                }
            }

            if IsClipboardFormatAvailable(CF_DIB).is_ok() {
                let (width, height) = dib_dimensions();
                let meta = match (width, height) {
                    (Some(w), Some(h)) if w > 0 && h > 0 => format!("图片 · {w}×{h}"),
                    _ => "图片".to_string(),
                };
                return ClipboardContentPreview {
                    kind: "image".into(),
                    text: "剪贴板里是一张图片".into(),
                    meta,
                    has_content: true,
                };
            }

            ClipboardContentPreview {
                kind: "empty".into(),
                text: "剪贴板为空".into(),
                meta: "空".into(),
                has_content: false,
            }
        })();

        let _ = CloseClipboard();
        result
    }
}

fn read_wide_from_handle(handle: HANDLE) -> Option<String> {
    unsafe {
        let pointer = GlobalLock(HGLOBAL(handle.0)) as *const u16;
        if pointer.is_null() {
            return None;
        }
        let mut length = 0usize;
        let limit = (GlobalSize(HGLOBAL(handle.0)) / 2).min(MAX_PREVIEW_LENGTH * 2 + 2);
        while length < limit && *pointer.add(length) != 0 {
            length += 1;
        }
        if length > 0 && (0xd800..=0xdbff).contains(&*pointer.add(length - 1)) {
            length -= 1;
        }
        let slice = std::slice::from_raw_parts(pointer, length);
        let text = String::from_utf16_lossy(slice);
        let _ = GlobalUnlock(HGLOBAL(handle.0));
        Some(text)
    }
}

/// 从 CF_DIB 的 BITMAPINFOHEADER 读宽高。
fn dib_dimensions() -> (Option<i32>, Option<i32>) {
    unsafe {
        let Ok(handle) = GetClipboardData(CF_DIB) else {
            return (None, None);
        };
        let pointer = GlobalLock(HGLOBAL(handle.0)) as *const u8;
        if pointer.is_null() {
            return (None, None);
        }
        let header = std::slice::from_raw_parts(pointer, 12);
        let width = i32::from_le_bytes([header[4], header[5], header[6], header[7]]);
        let raw_height = i32::from_le_bytes([header[8], header[9], header[10], header[11]]);
        let _ = GlobalUnlock(HGLOBAL(handle.0));
        (Some(width), Some(raw_height.abs()))
    }
}

fn trim_text(raw: &str, max_lines: i32) -> String {
    let normalized = raw.replace("\r\n", "\n").replace('\r', "\n");
    let mut builder = String::new();
    let mut lines = 0;
    let mut skip_blank = false;

    for line in normalized.split('\n') {
        let trimmed = line.trim_end();
        if trimmed.is_empty() {
            if skip_blank || builder.is_empty() {
                continue;
            }
            skip_blank = true;
            builder.push('\n');
            continue;
        }
        skip_blank = false;
        if lines >= max_lines {
            builder.push('…');
            return builder;
        }
        if !builder.is_empty() && !builder.ends_with('\n') {
            builder.push('\n');
        }
        let available = MAX_PREVIEW_LENGTH.saturating_sub(builder.len());
        if available == 0 {
            builder.push('…');
            return builder;
        }
        if trimmed.chars().count() <= available {
            builder.push_str(trimmed);
        } else {
            let piece: String = trimmed.chars().take(available).collect();
            builder.push_str(&piece);
            builder.push('…');
            return builder;
        }
        lines += 1;
        if builder.len() >= MAX_PREVIEW_LENGTH {
            return builder;
        }
    }
    builder.trim_end_matches('\n').to_string()
}
