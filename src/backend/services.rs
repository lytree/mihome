//! Windows 服务（SCM）只读探测与启停。

use windows::core::PCWSTR;
use windows::Win32::Foundation::{ERROR_ACCESS_DENIED, ERROR_SERVICE_NOT_ACTIVE};
use windows::Win32::System::Services::{
    CloseServiceHandle, ControlService, OpenSCManagerW, OpenServiceW, QueryServiceStatusEx,
    StartServiceW, SC_MANAGER_CONNECT, SC_STATUS_PROCESS_INFO, SERVICE_CONTROL_STOP, SERVICE_QUERY_STATUS,
    SERVICE_RUNNING, SERVICE_START, SERVICE_STATUS, SERVICE_STATUS_PROCESS, SERVICE_STOP,
};

fn wide(text: &str) -> Vec<u16> {
    use std::os::windows::ffi::OsStrExt;
    std::ffi::OsStr::new(text).encode_wide().chain(std::iter::once(0)).collect()
}

#[derive(Clone, Debug)]
pub struct ServiceState {
    pub name: String,
    pub installed: bool,
    pub running: bool,
}

#[derive(Clone, Debug)]
pub struct ServiceOperationResult {
    pub name: String,
    pub success: bool,
    pub access_denied: bool,
    pub message: Option<String>,
}

impl ServiceOperationResult {
    pub fn ok(name: &str) -> Self {
        Self { name: name.to_string(), success: true, access_denied: false, message: None }
    }

    pub fn denied(name: &str, action: &str) -> Self {
        Self {
            name: name.to_string(),
            success: false,
            access_denied: true,
            message: Some(format!("{name}：需要管理员权限才能{action}")),
        }
    }

    pub fn failed(name: &str, message: impl Into<String>) -> Self {
        Self { name: name.to_string(), success: false, access_denied: false, message: Some(message.into()) }
    }
}

/// 查询单个服务：是否存在、是否正在运行。
pub fn probe_service(name: &str) -> ServiceState {
    let mut state = ServiceState { name: name.to_string(), installed: false, running: false };
    let wide_name = wide(name);
    unsafe {
        let Ok(manager) = OpenSCManagerW(PCWSTR::null(), PCWSTR::null(), SC_MANAGER_CONNECT) else {
            return state;
        };
        let service = OpenServiceW(manager, PCWSTR(wide_name.as_ptr()), SERVICE_QUERY_STATUS);
        match service {
            Ok(handle) => {
                state.installed = true;
                let mut buffer = SERVICE_STATUS_PROCESS::default();
                let mut needed = 0u32;
                let slice = std::slice::from_raw_parts_mut(
                    &mut buffer as *mut SERVICE_STATUS_PROCESS as *mut u8,
                    std::mem::size_of::<SERVICE_STATUS_PROCESS>(),
                );
                if QueryServiceStatusEx(
                    handle,
                    SC_STATUS_PROCESS_INFO,
                    Some(std::slice::from_raw_parts_mut(slice.as_mut_ptr(), slice.len())),
                    &mut needed,
                )
                .is_ok()
                {
                    state.running = buffer.dwCurrentState == SERVICE_RUNNING;
                }
                let _ = CloseServiceHandle(handle);
            }
            Err(_) => state.installed = false,
        }
        let _ = CloseServiceHandle(manager);
    }
    state
}

/// 启动或停止一个服务（只改运行状态，不动注册信息）。
pub fn set_service_running(name: &str, start: bool) -> ServiceOperationResult {
    let action = if start { "启动" } else { "停止" };
    let wide_name = wide(name);
    unsafe {
        let Ok(manager) = OpenSCManagerW(PCWSTR::null(), PCWSTR::null(), SC_MANAGER_CONNECT) else {
            return ServiceOperationResult::failed(
                name,
                format!("无法打开服务管理器（错误 {}）", windows::Win32::Foundation::GetLastError().0),
            );
        };
        let access = if start { SERVICE_START } else { SERVICE_STOP | SERVICE_QUERY_STATUS };
        let service = match OpenServiceW(manager, PCWSTR(wide_name.as_ptr()), access) {
            Ok(handle) => handle,
            Err(error) => {
                let _ = CloseServiceHandle(manager);
                let code = error.code().0 as u32 & 0xFFFF;
                return if code == ERROR_ACCESS_DENIED.0 {
                    ServiceOperationResult::denied(name, action)
                } else {
                    ServiceOperationResult::failed(name, format!("{name}：无法打开服务（错误 {code}）"))
                };
            }
        };

        let result = if start {
            let mut status = SERVICE_STATUS_PROCESS::default();
            let mut needed = 0u32;
            let already_running = QueryServiceStatusEx(
                service,
                SC_STATUS_PROCESS_INFO,
                Some(std::slice::from_raw_parts_mut(
                    &mut status as *mut SERVICE_STATUS_PROCESS as *mut u8,
                    std::mem::size_of::<SERVICE_STATUS_PROCESS>(),
                )),
                &mut needed,
            )
            .map(|_| status.dwCurrentState == SERVICE_RUNNING)
            .unwrap_or(false);
            if already_running {
                ServiceOperationResult::ok(name)
            } else {
                match StartServiceW(service, None) {
                    Ok(()) => ServiceOperationResult::ok(name),
                    Err(error) => {
                        let code = error.code().0 as u32 & 0xFFFF;
                        if code == ERROR_ACCESS_DENIED.0 {
                            ServiceOperationResult::denied(name, action)
                        } else if code == ERROR_SERVICE_NOT_ACTIVE.0 || code == 1056 {
                            ServiceOperationResult::ok(name)
                        } else {
                            ServiceOperationResult::failed(name, format!("{name}：启动失败（错误 {code}）"))
                        }
                    }
                }
            }
        } else {
            let mut status = SERVICE_STATUS_PROCESS::default();
            let mut needed = 0u32;
            let running = QueryServiceStatusEx(
                service,
                SC_STATUS_PROCESS_INFO,
                Some(std::slice::from_raw_parts_mut(
                    &mut status as *mut SERVICE_STATUS_PROCESS as *mut u8,
                    std::mem::size_of::<SERVICE_STATUS_PROCESS>(),
                )),
                &mut needed,
            )
            .map(|_| status.dwCurrentState == SERVICE_RUNNING)
            .unwrap_or(false);
            if !running {
                ServiceOperationResult::ok(name)
            } else {
                let mut plain = SERVICE_STATUS::default();
                match ControlService(service, SERVICE_CONTROL_STOP, &mut plain) {
                    Ok(()) => ServiceOperationResult::ok(name),
                    Err(error) => {
                        let code = error.code().0 as u32 & 0xFFFF;
                        if code == ERROR_ACCESS_DENIED.0 {
                            ServiceOperationResult::denied(name, action)
                        } else if code == ERROR_SERVICE_NOT_ACTIVE.0 {
                            ServiceOperationResult::ok(name)
                        } else {
                            ServiceOperationResult::failed(name, format!("{name}：停止失败（错误 {code}）"))
                        }
                    }
                }
            }
        };

        let _ = CloseServiceHandle(service);
        let _ = CloseServiceHandle(manager);
        result
    }
}
