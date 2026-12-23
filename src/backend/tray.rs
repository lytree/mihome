//! 系统托盘图标：`Shell_NotifyIcon` + 独立消息窗口线程。
//! 左键单击切换控制中心浮层；右键弹出菜单（打开主界面 / 控制中心 / 设置 / 退出）。

use std::path::PathBuf;
use std::sync::OnceLock;
use std::sync::atomic::{AtomicIsize, Ordering};
use windows::Win32::Foundation::{HINSTANCE, HWND, LPARAM, LRESULT, POINT, WPARAM};
use windows::Win32::System::DataExchange::{AddClipboardFormatListener, RemoveClipboardFormatListener};
use windows::Win32::System::LibraryLoader::GetModuleHandleW;
use windows::Win32::UI::Shell::{
    NIF_ICON, NIF_MESSAGE, NIF_TIP, NIM_ADD, NIM_DELETE, NOTIFYICONDATAW, Shell_NotifyIconW,
};
use windows::Win32::UI::WindowsAndMessaging::{
    AppendMenuW, CreatePopupMenu, CreateWindowExW, DefWindowProcW, DestroyMenu, DestroyWindow,
    DispatchMessageW, GetCursorPos, GetMessageW, GetSystemMetrics, HICON, IMAGE_ICON,
    LR_LOADFROMFILE, LoadImageW, MF_STRING, MSG, PostMessageW, PostQuitMessage, RegisterClassExW,
    SM_CXSMICON, SM_CYSMICON, SetForegroundWindow, TrackPopupMenu, TPM_RETURNCMD, TPM_RIGHTBUTTON,
    TranslateMessage, WINDOW_EX_STYLE, WINDOW_STYLE, WNDCLASSEXW, WNDCLASS_STYLES, WM_CLOSE,
    WM_CLIPBOARDUPDATE, WM_DESTROY, WM_LBUTTONDBLCLK, WM_LBUTTONUP, WM_NULL, WM_RBUTTONUP,
};
use windows::core::{GUID, PCWSTR};

const WM_APP_TRAY: u32 = 0x8000 + 10;
const TRAY_ICON_ID: u32 = 1;
const CLASS_NAME: &str = "MiHomeGpuiTrayWindow";
const TIP_TEXT: &str = "小米互联";

const MENU_OPEN_MAIN: usize = 1;
const MENU_OPEN_CONTROL_CENTER: usize = 2;
const MENU_OPEN_SETTINGS: usize = 3;
const MENU_EXIT: usize = 4;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum TrayEvent {
    /// 左键单击：切换控制中心浮层。
    LeftClick,
    OpenMain,
    OpenSettings,
    ClipboardChanged,
    ClipboardListenerFailed,
    Exit,
}

struct Shared {
    tx: async_channel::Sender<TrayEvent>,
    hwnd: AtomicIsize,
}

static SHARED: OnceLock<Shared> = OnceLock::new();

pub struct TrayService {
    _private: (),
}

impl TrayService {
    /// 启动托盘线程，返回服务句柄与事件接收端。
    pub fn start(icon_path: PathBuf) -> (Self, async_channel::Receiver<TrayEvent>) {
        let (tx, rx) = async_channel::unbounded::<TrayEvent>();
        SHARED.get_or_init(|| Shared {
            tx: tx.clone(),
            hwnd: AtomicIsize::new(0),
        });

        std::thread::Builder::new()
            .name("mihome-tray".into())
            .spawn(move || run_tray_thread(icon_path))
            .ok();

        (Self { _private: () }, rx)
    }

    /// 让托盘线程退出并移除图标。
    pub fn shutdown(&self) {
        if let Some(shared) = SHARED.get() {
            let hwnd = shared.hwnd.load(Ordering::Relaxed);
            if hwnd != 0 {
                let _ = unsafe { PostMessageW(Some(HWND(hwnd as *mut core::ffi::c_void)), WM_CLOSE, WPARAM(0), LPARAM(0)) };
            }
        }
    }
}

fn run_tray_thread(icon_path: PathBuf) {
    let class_name = wide(CLASS_NAME);
    let window_title = wide("MiHomeTray");
    let instance = unsafe { GetModuleHandleW(None) }
        .map(|module| HINSTANCE(module.0))
        .unwrap_or_default();

    unsafe {
        let class = WNDCLASSEXW {
            cbSize: std::mem::size_of::<WNDCLASSEXW>() as u32,
            style: WNDCLASS_STYLES(0),
            lpfnWndProc: Some(tray_wndproc),
            hInstance: instance,
            lpszClassName: PCWSTR(class_name.as_ptr()),
            ..Default::default()
        };
        RegisterClassExW(&class);

        let hwnd = match CreateWindowExW(
            WINDOW_EX_STYLE(0),
            PCWSTR(class_name.as_ptr()),
            PCWSTR(window_title.as_ptr()),
            WINDOW_STYLE(0),
            0,
            0,
            0,
            0,
            None,
            None,
            Some(instance),
            None,
        ) {
            Ok(hwnd) => hwnd,
            Err(error) => {
                send_event(TrayEvent::ClipboardListenerFailed);
                super::log::warn(format!("创建托盘窗口失败：{error}"));
                return;
            }
        };
        if let Some(shared) = SHARED.get() {
            shared.hwnd.store(hwnd.0 as isize, Ordering::Relaxed);
        }

        let listening = AddClipboardFormatListener(hwnd).is_ok();
        if !listening {
            send_event(TrayEvent::ClipboardListenerFailed);
        }
        let icon = load_icon(&icon_path);
        let mut data = NOTIFYICONDATAW {
            cbSize: std::mem::size_of::<NOTIFYICONDATAW>() as u32,
            hWnd: hwnd,
            uID: TRAY_ICON_ID,
            uFlags: NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage: WM_APP_TRAY,
            hIcon: icon,
            guidItem: GUID::from_u128(0x3f9d0c1a_6b2e_4a76_9a35_2c1d8e5b47f0),
            ..Default::default()
        };
        fill_wide(&mut data.szTip, TIP_TEXT);
        let added = Shell_NotifyIconW(NIM_ADD, &data).as_bool();
        if !added {
            super::log::warn("托盘图标添加失败（Shell_NotifyIconW NIM_ADD 返回 false）");
        }

        let mut message = MSG::default();
        loop {
            let result = GetMessageW(&mut message, None, 0, 0);
            if result.0 == 0 || result.0 == -1 {
                break;
            }
            let _ = TranslateMessage(&message);
            DispatchMessageW(&message);
        }

        if listening {
            let _ = RemoveClipboardFormatListener(hwnd);
        }
        let _ = Shell_NotifyIconW(NIM_DELETE, &data);
        let _ = DestroyWindow(hwnd);
    }
}

unsafe extern "system" fn tray_wndproc(
    hwnd: HWND,
    message: u32,
    wparam: WPARAM,
    lparam: LPARAM,
) -> LRESULT {
    if message == WM_CLIPBOARDUPDATE {
        send_event(TrayEvent::ClipboardChanged);
        return LRESULT(0);
    }
    if message == WM_APP_TRAY {
        let mouse_message = (lparam.0 as u32) & 0xFFFF;
        match mouse_message {
            WM_LBUTTONUP | WM_LBUTTONDBLCLK => {
                send_event(TrayEvent::LeftClick);
            }
            WM_RBUTTONUP => {
                unsafe { show_menu(hwnd) };
            }
            _ => {}
        }
        return LRESULT(0);
    }

    if message == WM_CLOSE || message == WM_DESTROY {
        unsafe { PostQuitMessage(0) };
        return LRESULT(0);
    }

    unsafe { DefWindowProcW(hwnd, message, wparam, lparam) }
}

fn send_event(event: TrayEvent) {
    if let Some(shared) = SHARED.get() {
        let _ = shared.tx.try_send(event);
    }
}

unsafe fn show_menu(hwnd: HWND) {
    let Ok(menu) = (unsafe { CreatePopupMenu() }) else {
        return;
    };
    let items = [
        (MENU_OPEN_MAIN, "打开小米互联"),
        (MENU_OPEN_CONTROL_CENTER, "控制中心"),
        (MENU_OPEN_SETTINGS, "设置"),
        (MENU_EXIT, "退出"),
    ];
    for (id, text) in items {
        let label = wide(text);
        let _ = unsafe { AppendMenuW(menu, MF_STRING, id, PCWSTR(label.as_ptr())) };
    }
    let mut point = POINT::default();
    let _ = unsafe { GetCursorPos(&mut point) };
    let _ = unsafe { SetForegroundWindow(hwnd) };
    let command = unsafe {
        TrackPopupMenu(
            menu,
            TPM_RETURNCMD | TPM_RIGHTBUTTON,
            point.x,
            point.y,
            Some(0),
            hwnd,
            None,
        )
    };
    let _ = unsafe { PostMessageW(Some(hwnd), WM_NULL, WPARAM(0), LPARAM(0)) };
    let _ = unsafe { DestroyMenu(menu) };
    let id = command.0 as usize;
    match id {
        MENU_OPEN_MAIN => send_event(TrayEvent::OpenMain),
        MENU_OPEN_SETTINGS => send_event(TrayEvent::OpenSettings),
        MENU_EXIT => send_event(TrayEvent::Exit),
        _ => {}
    }
}

fn load_icon(icon_path: &PathBuf) -> HICON {
    let cx = unsafe { GetSystemMetrics(SM_CXSMICON) }.max(16);
    let cy = unsafe { GetSystemMetrics(SM_CYSMICON) }.max(16);
    if icon_path.is_file() {
        let path = wide(&icon_path.to_string_lossy());
        if let Ok(handle) = unsafe {
            LoadImageW(
                None,
                PCWSTR(path.as_ptr()),
                IMAGE_ICON,
                cx,
                cy,
                LR_LOADFROMFILE,
            )
        } {
            return HICON(handle.0);
        }
    }
    // 回退：系统默认应用图标
    HICON(unsafe {
        windows::Win32::UI::WindowsAndMessaging::LoadIconW(
            None,
            windows::Win32::UI::WindowsAndMessaging::IDI_APPLICATION,
        )
        .map(|icon| icon.0)
        .unwrap_or(std::ptr::null_mut())
    })
}

fn fill_wide(buffer: &mut [u16], text: &str) {
    for slot in buffer.iter_mut() {
        *slot = 0;
    }
    for (slot, unit) in buffer.iter_mut().zip(text.encode_utf16()) {
        *slot = unit;
    }
}

fn wide(text: &str) -> Vec<u16> {
    text.encode_utf16().chain(std::iter::once(0)).collect()
}
