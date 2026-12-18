//! 跨设备剪贴板开关的全局快捷键：Win32 `RegisterHotKey` + 独立消息窗口线程。
//! 快捷键字符串沿用设置里的写法（如 `Alt+V` / `Ctrl+Shift+V`），至少一个修饰键。

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Mutex, OnceLock, mpsc};
use std::time::Duration;
use windows::Win32::Foundation::{HINSTANCE, HWND, LPARAM, LRESULT, WPARAM};
use windows::Win32::System::LibraryLoader::GetModuleHandleW;
use windows::Win32::UI::Input::KeyboardAndMouse::{
    HOT_KEY_MODIFIERS, MOD_ALT, MOD_CONTROL, MOD_NOREPEAT, MOD_SHIFT, MOD_WIN, RegisterHotKey,
    UnregisterHotKey,
};
use windows::Win32::UI::WindowsAndMessaging::{
    CreateWindowExW, DefWindowProcW, DispatchMessageW, GetMessageW, HWND_MESSAGE, MSG,
    PostMessageW, PostQuitMessage, RegisterClassExW, TranslateMessage, WINDOW_EX_STYLE,
    WINDOW_STYLE, WNDCLASSEXW, WNDCLASS_STYLES, WM_HOTKEY,
};

const HOTKEY_ID: i32 = 0x4D48;
const WM_APP_APPLY: u32 = 0x8000 + 1;
const CLASS_NAME: &str = "MiHomeGpuiClipboardHotkeyWindow";

type ApplyReply = mpsc::Sender<Result<String, String>>;

struct PendingApply {
    shortcut: Option<String>,
    reply: Option<ApplyReply>,
}

struct Shared {
    hwnd: Mutex<isize>,
    pending: Mutex<PendingApply>,
    registered: AtomicBool,
    status: Mutex<String>,
}

static SHARED: OnceLock<Shared> = OnceLock::new();

fn shared() -> Option<&'static Shared> {
    SHARED.get()
}

pub struct HotkeyService {
    _private: (),
}

impl HotkeyService {
    /// 启动热键消息线程，返回服务句柄与「按下」事件通道。
    pub fn start() -> (Self, async_channel::Receiver<()>) {
        let (pressed_tx, pressed_rx) = async_channel::unbounded::<()>();
        let (ready_tx, ready_rx) = mpsc::channel::<Result<isize, String>>();

        SHARED.get_or_init(|| Shared {
            hwnd: Mutex::new(0),
            pending: Mutex::new(PendingApply {
                shortcut: None,
                reply: None,
            }),
            registered: AtomicBool::new(false),
            status: Mutex::new("未注册全局快捷键".into()),
        });

        std::thread::Builder::new()
            .name("mihome-hotkey".into())
            .spawn(move || run_message_thread(pressed_tx, ready_tx))
            .ok();

        match ready_rx.recv_timeout(Duration::from_secs(2)) {
            Ok(Ok(hwnd)) => {
                if let Some(shared) = shared() {
                    *shared.hwnd.lock().unwrap_or_else(|p| p.into_inner()) = hwnd;
                }
            }
            _ => {}
        }

        (Self { _private: () }, pressed_rx)
    }

    /// 注册（或重新注册）快捷键；失败不抛异常，返回（是否注册成功，说明）。
    pub fn apply(&self, shortcut: Option<&str>) -> (bool, String) {
        let Some(shared) = shared() else {
            return (false, "快捷键不可用：无法创建热键消息窗口".into());
        };
        let hwnd = *shared.hwnd.lock().unwrap_or_else(|p| p.into_inner());
        if hwnd == 0 {
            return (false, "快捷键不可用：无法创建热键消息窗口".into());
        }

        let (reply_tx, reply_rx) = mpsc::channel::<Result<String, String>>();
        {
            let mut pending = shared.pending.lock().unwrap_or_else(|p| p.into_inner());
            pending.shortcut = shortcut
                .map(str::trim)
                .filter(|s| !s.is_empty())
                .map(str::to_string);
            pending.reply = Some(reply_tx);
        }
        let posted = unsafe {
            PostMessageW(
                Some(HWND(hwnd as *mut core::ffi::c_void)),
                WM_APP_APPLY,
                WPARAM(0),
                LPARAM(0),
            )
        };
        if posted.is_err() {
            return (false, "快捷键不可用：无法投递消息".into());
        }

        match reply_rx.recv_timeout(Duration::from_secs(2)) {
            Ok(Ok(status)) => (true, status),
            Ok(Err(status)) => (false, status),
            Err(_) => (false, "快捷键注册超时".into()),
        }
    }

    pub fn status(&self) -> (bool, String) {
        match shared() {
            Some(shared) => (
                shared.registered.load(Ordering::Relaxed),
                shared.status.lock().unwrap_or_else(|p| p.into_inner()).clone(),
            ),
            None => (false, "未注册全局快捷键".into()),
        }
    }
}

fn run_message_thread(
    pressed_tx: async_channel::Sender<()>,
    ready_tx: mpsc::Sender<Result<isize, String>>,
) {
    let class_name = wide(CLASS_NAME);
    let window_title = wide("MiHomeClipboardHotkey");
    let instance = unsafe { GetModuleHandleW(None) }
        .map(|module| HINSTANCE(module.0))
        .unwrap_or_default();

    unsafe {
        let class = WNDCLASSEXW {
            cbSize: std::mem::size_of::<WNDCLASSEXW>() as u32,
            style: WNDCLASS_STYLES(0),
            lpfnWndProc: Some(hotkey_wndproc),
            hInstance: instance,
            lpszClassName: windows::core::PCWSTR(class_name.as_ptr()),
            ..Default::default()
        };
        if RegisterClassExW(&class) == 0 {
            let _ = ready_tx.send(Err("无法注册热键窗口类".into()));
            return;
        }

        let hwnd = match CreateWindowExW(
            WINDOW_EX_STYLE(0),
            windows::core::PCWSTR(class_name.as_ptr()),
            windows::core::PCWSTR(window_title.as_ptr()),
            WINDOW_STYLE(0),
            0,
            0,
            0,
            0,
            Some(HWND(HWND_MESSAGE.0)),
            None,
            Some(instance),
            None,
        ) {
            Ok(hwnd) => hwnd,
            Err(error) => {
                let _ = ready_tx.send(Err(format!("无法创建热键消息窗口：{error}")));
                return;
            }
        };
        let _ = ready_tx.send(Ok(hwnd.0 as isize));

        let mut message = MSG::default();
        loop {
            let result = GetMessageW(&mut message, None, 0, 0);
            if result.0 == 0 || result.0 == -1 {
                break;
            }
            if message.message == WM_HOTKEY && message.wParam.0 as i32 == HOTKEY_ID {
                let _ = pressed_tx.try_send(());
                continue;
            }
            let _ = TranslateMessage(&message);
            DispatchMessageW(&message);
        }
    }
}

unsafe extern "system" fn hotkey_wndproc(
    hwnd: HWND,
    message: u32,
    wparam: WPARAM,
    lparam: LPARAM,
) -> LRESULT {
    if message == WM_APP_APPLY {
        if let Some(shared) = shared() {
            let (shortcut, reply) = {
                let mut pending = shared.pending.lock().unwrap_or_else(|p| p.into_inner());
                (pending.shortcut.take(), pending.reply.take())
            };
            let outcome = apply_on_thread(hwnd, shared, shortcut.as_deref());
            if let Some(reply) = reply {
                let _ = reply.send(outcome.map(|status| status));
            }
        }
        return LRESULT(0);
    }
    unsafe { DefWindowProcW(hwnd, message, wparam, lparam) }
}

fn apply_on_thread(hwnd: HWND, shared: &Shared, shortcut: Option<&str>) -> Result<String, String> {
    if shared.registered.swap(false, Ordering::Relaxed) {
        let _ = unsafe { UnregisterHotKey(Some(hwnd), HOTKEY_ID) };
    }

    let Some(shortcut) = shortcut.filter(|s| !s.trim().is_empty()) else {
        let status = "未设置剪贴板快捷键".to_string();
        *shared.status.lock().unwrap_or_else(|p| p.into_inner()) = status.clone();
        return Err(status);
    };

    let (modifiers, virtual_key) = match parse_shortcut(shortcut) {
        Ok(parsed) => parsed,
        Err(error) => {
            let status = format!("快捷键 {shortcut} 未注册：{error}");
            *shared.status.lock().unwrap_or_else(|p| p.into_inner()) = status.clone();
            return Err(status);
        }
    };

    match unsafe { RegisterHotKey(Some(hwnd), HOTKEY_ID, modifiers, virtual_key) } {
        Ok(()) => {
            shared.registered.store(true, Ordering::Relaxed);
            let status = format!("全局快捷键 {shortcut} 已注册");
            *shared.status.lock().unwrap_or_else(|p| p.into_inner()) = status.clone();
            Ok(status)
        }
        Err(error) => {
            let code = error.code().0 as u32 & 0xFFFF;
            let status = format!("快捷键 {shortcut} 未注册：可能已被其他程序占用（错误码 {code}）");
            *shared.status.lock().unwrap_or_else(|p| p.into_inner()) = status.clone();
            super::log::warn(format!("注册剪贴板全局快捷键失败：{shortcut}，错误码 {code}"));
            Err(status)
        }
    }
}

/// 解析 `Ctrl+Alt+V` 这类写法；至少一个修饰键，主键只支持 A-Z / 0-9 / F1-F24。
pub fn parse_shortcut(shortcut: &str) -> Result<(HOT_KEY_MODIFIERS, u32), String> {
    let parts: Vec<&str> = shortcut
        .split('+')
        .map(str::trim)
        .filter(|part| !part.is_empty())
        .collect();
    if parts.len() < 2 {
        return Err("至少需要一个修饰键（Ctrl / Alt / Shift / Win）加一个主键".into());
    }

    let mut modifiers: u32 = 0;
    for part in &parts[..parts.len() - 1] {
        match part.to_ascii_uppercase().as_str() {
            "CTRL" | "CONTROL" => modifiers |= MOD_CONTROL.0,
            "ALT" => modifiers |= MOD_ALT.0,
            "SHIFT" => modifiers |= MOD_SHIFT.0,
            "WIN" | "WINDOWS" => modifiers |= MOD_WIN.0,
            other => return Err(format!("未知修饰键 {other}")),
        }
    }

    let key = parts[parts.len() - 1].to_ascii_uppercase();
    let bytes = key.as_bytes();
    let virtual_key = if bytes.len() == 1 && bytes[0].is_ascii_uppercase() {
        bytes[0] as u32
    } else if bytes.len() == 1 && bytes[0].is_ascii_digit() {
        bytes[0] as u32
    } else if key.starts_with('F')
        && (2..=3).contains(&key.len())
        && key[1..].parse::<u32>().map(|n| (1..=24).contains(&n)).unwrap_or(false)
    {
        0x70 + key[1..].parse::<u32>().unwrap_or(1) - 1
    } else {
        return Err("主键只支持 A-Z、0-9、F1-F24".into());
    };

    Ok((HOT_KEY_MODIFIERS(modifiers | MOD_NOREPEAT.0), virtual_key))
}

fn wide(text: &str) -> Vec<u16> {
    text.encode_utf16().chain(std::iter::once(0)).collect()
}

#[allow(dead_code)]
fn _force_imports() {
    let _ = PostQuitMessage;
}
