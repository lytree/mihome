//! Windows 平台能力：提权与提权重启、单实例互斥体、开机自启（HKCU Run）、
//! 系统深浅色、打开外部程序 / 链接 / 文件夹、等待上一份进程退出。

use super::log;
use std::ffi::OsStr;
use std::os::windows::ffi::OsStrExt;
use std::path::Path;
use std::sync::Mutex;
use std::time::Duration;

use windows::core::PCWSTR;
use windows::Win32::Foundation::{CloseHandle, ERROR_ALREADY_EXISTS, HANDLE, HWND, LPARAM};
use windows::Win32::Security::{
    GetTokenInformation, TokenElevation, TOKEN_ELEVATION, TOKEN_QUERY,
};
use windows::Win32::System::Registry::{
    RegCloseKey, RegCreateKeyExW, RegDeleteValueW, RegOpenKeyExW, RegQueryValueExW, RegSetValueExW,
    HKEY, HKEY_CURRENT_USER, KEY_READ, KEY_SET_VALUE, REG_DWORD, REG_OPTION_NON_VOLATILE, REG_SZ,
    REG_VALUE_TYPE,
};
use windows::Win32::System::Threading::{
    GetCurrentProcess, OpenProcess, WaitForSingleObject, PROCESS_QUERY_LIMITED_INFORMATION,
    PROCESS_SYNCHRONIZE,
};
use windows::Win32::UI::Shell::{
    ShellExecuteExW, ShellExecuteW, SHELLEXECUTEINFOW, SEE_MASK_NOCLOSEPROCESS,
};
use windows::Win32::UI::WindowsAndMessaging::{
    EnumWindows, FindWindowW, GetForegroundWindow, GetWindowTextLengthW, IsIconic, IsWindowVisible,
    SetForegroundWindow, ShowWindow, SW_HIDE, SW_RESTORE, SW_SHOW, SW_SHOWNORMAL,
};

fn wide(text: &str) -> Vec<u16> {
    OsStr::new(text).encode_wide().chain(std::iter::once(0)).collect()
}

fn pcwstr(list: &[u16]) -> PCWSTR {
    PCWSTR(list.as_ptr())
}

/// 当前进程是否以管理员（高完整性）权限运行。
pub fn is_elevated() -> bool {
    unsafe {
        let mut token: HANDLE = HANDLE::default();
        if windows::Win32::System::Threading::OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &mut token)
            .is_err()
        {
            return false;
        }
        let mut elevation = TOKEN_ELEVATION::default();
        let mut returned = 0u32;
        let ok = GetTokenInformation(
            token,
            TokenElevation,
            Some(&mut elevation as *mut _ as *mut core::ffi::c_void),
            std::mem::size_of::<TOKEN_ELEVATION>() as u32,
            &mut returned,
        )
        .is_ok();
        let _ = CloseHandle(token);
        ok && elevation.TokenIsElevated != 0
    }
}

/// 查找主窗口（标题「小米互联」；控制中心标题不同，避免误匹配）。
fn find_main_window() -> HWND {
    let title = wide("小米互联");
    match unsafe { FindWindowW(PCWSTR::null(), pcwstr(&title)) } {
        Ok(hwnd) => hwnd,
        Err(_) => HWND::default(),
    }
}

/// 还原当前活动窗口（GPUI 的 `zoom_window` 只做最大化，不负责还原）。
pub fn restore_active_window() {
    let hwnd = unsafe { GetForegroundWindow() };
    if !hwnd.0.is_null() {
        unsafe {
            let _ = ShowWindow(hwnd, SW_RESTORE);
        }
    }
}

/// 隐藏主窗口到托盘。
pub fn hide_main_window() {
    let hwnd = find_main_window();
    if !hwnd.0.is_null() {
        unsafe {
            let _ = ShowWindow(hwnd, SW_HIDE);
        }
    }
}

/// 从托盘恢复并激活主窗口。
pub fn show_main_window() {
    let hwnd = find_main_window();
    if hwnd.0.is_null() {
        return;
    }
    unsafe {
        if IsIconic(hwnd).as_bool() {
            let _ = ShowWindow(hwnd, SW_RESTORE);
        } else if !IsWindowVisible(hwnd).as_bool() {
            let _ = ShowWindow(hwnd, SW_SHOW);
        }
        let _ = SetForegroundWindow(hwnd);
    }
}

/// 当前可执行文件路径。
pub fn current_exe() -> String {
    std::env::current_exe()
        .map(|p| p.to_string_lossy().to_string())
        .unwrap_or_default()
}

/// 启动参数的某个开关在列表中的下标（大小写不敏感）。
pub fn option_index(arguments: &[String], option: &str) -> Option<usize> {
    arguments
        .iter()
        .position(|item| item.eq_ignore_ascii_case(option))
}

/// 取开关后面紧跟的值。
pub fn option_value<'a>(arguments: &'a [String], option: &str) -> Option<&'a str> {
    let index = option_index(arguments, option)?;
    arguments.get(index + 1).map(|s| s.as_str())
}

/// 用 `runas` 启动自身并附带参数；`wait = true` 时等待子进程结束并返回其退出码。
/// 返回 `Err("已取消管理员授权")` 表示用户拒绝了 UAC（错误码 1223）。
pub fn shell_execute_runas(program: &str, arguments: &str, wait: bool) -> Result<Option<u32>, String> {
    let verb = wide("runas");
    let file = wide(program);
    let params = wide(arguments);

    if wait {
        let mut info = SHELLEXECUTEINFOW {
            cbSize: std::mem::size_of::<SHELLEXECUTEINFOW>() as u32,
            fMask: SEE_MASK_NOCLOSEPROCESS,
            lpVerb: pcwstr(&verb),
            lpFile: pcwstr(&file),
            lpParameters: if arguments.is_empty() { PCWSTR::null() } else { pcwstr(&params) },
            nShow: SW_SHOWNORMAL.0,
            ..unsafe { std::mem::zeroed() }
        };
        if let Err(error) = unsafe { ShellExecuteExW(&mut info) } {
            let text = error.to_string();
            let code = windows::core::Error::from(error);
            if code.code().0 as u32 == 0x800704C7 {
                return Err("已取消管理员授权".into());
            }
            return Err(format!("提权启动失败：{text}"));
        }
        if info.hProcess.is_invalid() || info.hProcess.0.is_null() {
            return Ok(None);
        }
        unsafe {
            WaitForSingleObject(info.hProcess, u32::MAX);
            let mut code = 0u32;
            let _ = windows::Win32::System::Threading::GetExitCodeProcess(info.hProcess, &mut code);
            let _ = CloseHandle(info.hProcess);
            Ok(Some(code))
        }
    } else {
        let result = unsafe {
            ShellExecuteW(
                None,
                pcwstr(&verb),
                pcwstr(&file),
                if arguments.is_empty() { PCWSTR::null() } else { pcwstr(&params) },
                PCWSTR::null(),
                SW_SHOWNORMAL,
            )
        };
        let value = result.0 as isize;
        if value > 32 {
            Ok(None)
        } else {
            // 32 以下为 ShellExecute 错误码，枚举常见值
            let code = value as u32;
            if code == 5 {
                Err("已取消管理员授权".into())
            } else {
                Err(format!("ShellExecute 失败（错误 {code}）"))
            }
        }
    }
}

/// 普通方式打开外部程序（不弹 UAC）。
pub fn shell_open(program: &str, arguments: &str) -> Result<(), String> {
    let verb = wide("open");
    let file = wide(program);
    let params = wide(arguments);
    let result = unsafe {
        ShellExecuteW(
            None,
            pcwstr(&verb),
            pcwstr(&file),
            if arguments.is_empty() { PCWSTR::null() } else { pcwstr(&params) },
            PCWSTR::null(),
            SW_SHOWNORMAL,
        )
    };
    if result.0 as isize > 32 {
        Ok(())
    } else {
        Err(format!("无法打开 {program}（错误 {}）", result.0 as isize))
    }
}

/// 打开文件夹（资源管理器）。
pub fn open_folder(path: &str) {
    if let Err(error) = shell_open(&format!("{path}"), "") {
        log::warn(format!("打开目录失败（{path}）：{error}"));
    }
}

/// 用默认浏览器打开链接。
pub fn open_url(url: &str) {
    if let Err(error) = shell_open(url, "") {
        log::warn(format!("打开链接失败（{url}）：{error}"));
    }
}

/// 提权重启识别开关。
pub const RESTART_SWITCH: &str = "--elevated-restart";
/// 提权重启时携带的上一份进程 PID 选项。
pub const WAIT_PID_OPTION: &str = "--wait-pid";

pub fn is_restart_instance(arguments: &[String]) -> bool {
    option_index(arguments, RESTART_SWITCH).is_some()
}

/// 提权重启：拉起带管理员权限的自实例后调用方应立即退出当前进程。
pub fn relaunch_elevated(arguments: &[String]) -> Result<(), String> {
    let _ = arguments;
    let exe = current_exe();
    if exe.is_empty() {
        return Err("无法定位 MiHome 可执行文件".into());
    }
    let params = format!("{RESTART_SWITCH} {WAIT_PID_OPTION} {}", std::process::id());
    shell_execute_runas(&exe, &params, false)?;
    log::info(format!("已拉起管理员权限实例（等待本进程 {} 退出）", std::process::id()));
    Ok(())
}

/// 提权重启实例在启动最前面等待上一份进程退出（最多 20 秒）。
pub fn wait_for_predecessor(arguments: &[String]) {
    if !is_restart_instance(arguments) {
        return;
    }
    let Some(pid) = option_value(arguments, WAIT_PID_OPTION).and_then(|value| value.parse::<u32>().ok()) else {
        return;
    };
    if pid == 0 || pid == std::process::id() {
        return;
    }
    unsafe {
        if let Ok(handle) = OpenProcess(PROCESS_SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION, false, pid) {
            log::info(format!("提权重启：等待上一份进程 {pid} 退出"));
            let result = WaitForSingleObject(handle, 20_000);
            if result == windows::Win32::Foundation::WAIT_TIMEOUT {
                log::warn("提权重启：上一份进程在 20 秒内没有退出，继续启动");
            }
            let _ = CloseHandle(handle);
        }
    }
}

static INSTANCE_MUTEX: Mutex<Option<isize>> = Mutex::new(None);

/// 单实例互斥体：已有实例在运行时把它的主窗口叫到前台并返回 `false`。
pub fn try_acquire_single_instance() -> bool {
    let name = wide(r"Local\MiHome.Desktop.SingleInstance");
    unsafe {
        match windows::Win32::System::Threading::CreateMutexW(None, true, pcwstr(&name)) {
            Ok(handle) => {
                let last = windows::Win32::Foundation::GetLastError();
                if last == ERROR_ALREADY_EXISTS {
                    if activate_existing_instance() {
                        let _ = CloseHandle(handle);
                        return false;
                    }
                    // 残留互斥体（旧实例异常退出）：接过来继续用
                }
                if let Ok(mut guard) = INSTANCE_MUTEX.lock() {
                    *guard = Some(handle.0 as isize);
                }
                true
            }
            Err(_) => true,
        }
    }
}

fn activate_existing_instance() -> bool {
    let exe_name = Path::new(&current_exe())
        .file_stem()
        .map(|s| s.to_string_lossy().to_string())
        .unwrap_or_default();
    // 桌面端窗口标题为「小米互联」，另外兜底按进程名匹配
    let title = wide("小米互联");
    if let Ok(hwnd) = unsafe { windows::Win32::UI::WindowsAndMessaging::FindWindowW(PCWSTR::null(), pcwstr(&title)) } {
        if !hwnd.0.is_null() {
            unsafe {
                let _ = ShowWindow(hwnd, SW_RESTORE);
                let _ = SetForegroundWindow(hwnd);
            }
            return true;
        }
    }

    // 按进程名找隐藏主窗口
    let _ = exe_name;
    let mut found = false;
    let current = std::process::id();
    unsafe {
        let _ = EnumWindows(
            Some(enum_proc),
            LPARAM((&mut found as *mut bool) as isize + current as isize * 0),
        );
    }
    found
}

unsafe extern "system" fn enum_proc(hwnd: HWND, lparam: LPARAM) -> windows::core::BOOL {
    unsafe {
        let found = &mut *(lparam.0 as *mut bool);
        if *found {
            return windows::core::BOOL(0);
        }
        if IsWindowVisible(hwnd).as_bool() && GetWindowTextLengthW(hwnd) > 0 {
            // 只接管标题为「小米互联」的主窗
            let mut buffer = [0u16; 64];
            let length = windows::Win32::UI::WindowsAndMessaging::GetWindowTextW(hwnd, &mut buffer);
            if length > 0 {
                let text = String::from_utf16_lossy(&buffer[..length as usize]);
                if text == "小米互联" {
                    let _ = ShowWindow(hwnd, SW_RESTORE);
                    let _ = SetForegroundWindow(hwnd);
                    *found = true;
                    return windows::core::BOOL(0);
                }
            }
        }
        windows::core::BOOL(1)
    }
}

// ===== 开机自启动（HKCU\Software\Microsoft\Windows\CurrentVersion\Run） =====

const RUN_KEY: &str = r"Software\Microsoft\Windows\CurrentVersion\Run";
const RUN_VALUE: &str = "MiHomeDesktop";

fn open_run_key(write: bool) -> Option<HKEY> {
    let subkey = wide(RUN_KEY);
    let mut key = HKEY::default();
    let access = if write { KEY_SET_VALUE } else { KEY_READ };
    let result = unsafe {
        if write {
            RegCreateKeyExW(
                HKEY_CURRENT_USER,
                pcwstr(&subkey),
                Some(0),
                PCWSTR::null(),
                REG_OPTION_NON_VOLATILE,
                access,
                None,
                &mut key,
                None,
            )
        } else {
            RegOpenKeyExW(HKEY_CURRENT_USER, pcwstr(&subkey), None, access, &mut key)
        }
    };
    if result.0 == 0 && !key.0.is_null() {
        Some(key)
    } else {
        None
    }
}

/// 当前是否已登记开机自启动。
pub fn startup_enabled() -> bool {
    let Some(key) = open_run_key(false) else {
        return false;
    };
    let value_name = wide(RUN_VALUE);
    let mut size = 0u32;
    let result = unsafe {
        RegQueryValueExW(
            key,
            pcwstr(&value_name),
            None,
            None,
            None,
            Some(&mut size as *mut u32),
        )
    };
    unsafe {
        let _ = RegCloseKey(key);
    }
    result.0 == 0 && size > 2
}

/// 登记或取消开机自启动；返回是否写入成功。
pub fn set_startup_enabled(enabled: bool) -> bool {
    if !enabled {
        let Some(key) = open_run_key(true) else {
            return false;
        };
        let value_name = wide(RUN_VALUE);
        let _ = unsafe { RegDeleteValueW(key, pcwstr(&value_name)) };
        unsafe {
            let _ = RegCloseKey(key);
        }
        return true;
    }

    let exe = current_exe();
    if exe.is_empty() {
        return false;
    }
    let Some(key) = open_run_key(true) else {
        return false;
    };
    let value_name = wide(RUN_VALUE);
    let value = wide(&format!("\"{exe}\""));
    let bytes = unsafe {
        std::slice::from_raw_parts(value.as_ptr() as *const u8, value.len() * std::mem::size_of::<u16>())
    };
    let result = unsafe { RegSetValueExW(key, pcwstr(&value_name), None, REG_SZ, Some(bytes)) };
    unsafe {
        let _ = RegCloseKey(key);
    }
    result.0 == 0
}

// ===== 系统深浅色 / 强调色 =====

/// 系统是否使用浅色模式（读 HKCU\...\Personalize\AppsUseLightTheme）。
pub fn system_prefers_light() -> bool {
    let subkey = wide(r"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
    let value_name = wide("AppsUseLightTheme");
    let mut key = HKEY::default();
    let opened = unsafe {
        RegOpenKeyExW(HKEY_CURRENT_USER, pcwstr(&subkey), None, KEY_READ, &mut key)
    };
    if opened.0 != 0 {
        return true;
    }
    let mut data = 0u32;
    let mut size = std::mem::size_of::<u32>() as u32;
    let mut value_type = REG_VALUE_TYPE::default();
    let result = unsafe {
        RegQueryValueExW(
            key,
            pcwstr(&value_name),
            None,
            Some(&mut value_type),
            Some(&mut data as *mut u32 as *mut u8),
            Some(&mut size as *mut u32),
        )
    };
    unsafe {
        let _ = RegCloseKey(key);
    }
    if result.0 == 0 && value_type == REG_DWORD {
        data != 0
    } else {
        true
    }
}

/// 读取系统强调色（#RRGGBB）；读不到时返回 None。
pub fn system_accent_color() -> Option<String> {
    let subkey = wide(r"Software\Microsoft\Windows\DWM");
    let value_name = wide("AccentColor");
    let mut key = HKEY::default();
    let opened = unsafe {
        RegOpenKeyExW(HKEY_CURRENT_USER, pcwstr(&subkey), None, KEY_READ, &mut key)
    };
    if opened.0 != 0 {
        return None;
    }
    let mut data = 0u32;
    let mut size = 4u32;
    let result = unsafe {
        RegQueryValueExW(
            key,
            pcwstr(&value_name),
            None,
            None,
            Some(&mut data as *mut u32 as *mut u8),
            Some(&mut size as *mut u32),
        )
    };
    unsafe {
        let _ = RegCloseKey(key);
    }
    if result.0 == 0 {
        // DWM 的 AccentColor 是 ABGR（0xAABBGGRR）
        let r = data & 0xFF;
        let g = (data >> 8) & 0xFF;
        let b = (data >> 16) & 0xFF;
        Some(format!("#{r:02X}{g:02X}{b:02X}"))
    } else {
        None
    }
}

/// 等待上一份进程退出的兜底辅助（给外部调用）。
pub fn sleep_brief(duration: Duration) {
    std::thread::sleep(duration);
}
