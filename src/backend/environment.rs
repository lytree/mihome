//! 互联运行环境探测（只读）：后端类型、宿主版本与进程、核心服务、独立组件（HyperConnect / AIService）。

use super::native;
use super::platform;
use super::services::{self, ServiceState};
use super::session::BackendKind;
use std::path::Path;

/// HyperConnect 后端下真正存在的常驻服务。
pub const HYPER_CONNECT_CORE_SERVICE_NAMES: [&str; 1] = ["micont_service"];

#[derive(Clone, Debug)]
pub struct ProductInfo {
    pub display_name: String,
    pub version: String,
    pub install_directory: String,
    pub uninstaller_path: String,
}

#[derive(Clone, Debug)]
pub struct EnvironmentSnapshot {
    pub backend: BackendKind,
    pub host_version: Option<String>,
    pub host_path: Option<String>,
    pub host_process_id: Option<u32>,
    pub core_services: Vec<ServiceState>,
    pub mi_service: ServiceState,
    pub main_service: ServiceState,
    pub hyper_connect: Option<ProductInfo>,
    pub ai_service: Option<ProductInfo>,
}

impl EnvironmentSnapshot {
    pub fn product_name(&self) -> &'static str {
        match self.backend {
            BackendKind::HyperConnect => "小米互联服务",
            BackendKind::None => "互联服务",
        }
    }

    pub fn host_executable_name(&self) -> Option<String> {
        self.host_path
            .as_ref()
            .and_then(|path| Path::new(path).file_name().map(|n| n.to_string_lossy().to_string()))
    }

    pub fn host_process_name(&self) -> String {
        self.host_executable_name()
            .and_then(|name| Path::new(&name).file_stem().map(|s| s.to_string_lossy().to_string()))
            .filter(|name| !name.is_empty())
            .unwrap_or_else(|| "MiPcContinuity".into())
    }

    pub fn running_core_service_count(&self) -> usize {
        self.core_services.iter().filter(|s| s.running).count()
    }

    pub fn all_core_services_running(&self) -> bool {
        self.core_services.iter().all(|s| s.installed && s.running)
    }
}

/// 探测当前互联运行环境。
pub fn probe() -> EnvironmentSnapshot {
    let (backend, host_path) = if let Some(location) = native::locate_host() {
        (BackendKind::HyperConnect, Some(location.path))
    } else {
        (BackendKind::None, None)
    };

    let host_version = host_path.as_deref().and_then(version_from_path);
    let process_name = backend_host_process_name(host_path.as_deref());
    let host_process_id = host_path.as_ref().and_then(|_| find_process_id(&process_name));

    let core_services = HYPER_CONNECT_CORE_SERVICE_NAMES
        .iter()
        .map(|name| services::probe_service(name))
        .collect();
    let main_service_name = "MiPcContinuityService";

    EnvironmentSnapshot {
        backend,
        host_version,
        host_path,
        host_process_id,
        core_services,
        mi_service: services::probe_service("MiService"),
        main_service: services::probe_service(main_service_name),
        hyper_connect: find_product(r"C:\Program Files\MI\HyperConnect", "小米互联服务"),
        ai_service: find_product(r"C:\Program Files\MI\AIService", "AIService"),
    }
}

fn backend_host_process_name(host_path: Option<&str>) -> String {
    host_path
        .and_then(|path| Path::new(path).file_stem().map(|s| s.to_string_lossy().to_string()))
        .filter(|name| !name.is_empty())
        .unwrap_or_else(|| "MiPcContinuity".into())
}

fn version_from_path(path: &str) -> Option<String> {
    let mut current = Path::new(path).parent();
    while let Some(dir) = current {
        let name = dir.file_name()?.to_string_lossy().to_string();
        if is_version_text(&name) {
            return Some(name);
        }
        current = dir.parent();
    }
    None
}

pub fn is_version_text(text: &str) -> bool {
    let mut parts = text.split('.');
    let Some(first) = parts.next() else {
        return false;
    };
    if first.is_empty() || !first.chars().all(|c| c.is_ascii_digit()) {
        return false;
    }
    let count = 1 + parts.clone().count();
    count <= 4 && parts.all(|part| !part.is_empty() && part.chars().all(|c| c.is_ascii_digit()))
}

/// 在已安装的组件目录里找带官方 `Uninstall.exe` 的最高版本。
pub fn find_product(root: &str, display_name: &str) -> Option<ProductInfo> {
    let root_path = Path::new(root);
    if !root_path.is_dir() {
        return None;
    }
    let mut candidates: Vec<(Vec<u32>, String, String)> = Vec::new();
    for entry in std::fs::read_dir(root_path).ok()?.flatten() {
        let dir = entry.path();
        if !dir.is_dir() {
            continue;
        }
        let Some(version) = dir.file_name().and_then(|n| n.to_str()).filter(|name| is_version_text(name)) else {
            continue;
        };
        let uninstaller = dir.join("Uninstall.exe");
        if uninstaller.is_file() {
            candidates.push((
                version.split('.').filter_map(|p| p.parse::<u32>().ok()).collect(),
                version.to_string(),
                dir.to_string_lossy().to_string(),
            ));
        }
    }
    candidates.sort_by(|a, b| b.0.cmp(&a.0));
    candidates.into_iter().next().map(|(_, version, dir)| ProductInfo {
        display_name: display_name.to_string(),
        version,
        uninstaller_path: format!("{dir}\\Uninstall.exe"),
        install_directory: dir,
    })
}

/// 唤起组件自带的官方卸载程序（会触发 UAC）。
pub fn launch_official_uninstaller(product: &ProductInfo) -> Result<(), String> {
    if !Path::new(&product.uninstaller_path).is_file() {
        return Err(format!("未找到官方卸载程序：{}", product.uninstaller_path));
    }
    platform::shell_execute_runas(&product.uninstaller_path, "", false).map(|_| ())
}

/// 按进程可执行文件名查找第一个匹配的 PID。
pub fn find_process_id(process_name_without_ext: &str) -> Option<u32> {
    use windows::Win32::Foundation::CloseHandle;
    use windows::Win32::System::Diagnostics::ToolHelp::{
        CreateToolhelp32Snapshot, Process32FirstW, Process32NextW, PROCESSENTRY32W, TH32CS_SNAPPROCESS,
    };

    let lower = process_name_without_ext.to_ascii_lowercase();
    let target = format!("{lower}.exe");
    unsafe {
        let snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0).ok()?;
        let mut entry = PROCESSENTRY32W {
            dwSize: std::mem::size_of::<PROCESSENTRY32W>() as u32,
            ..Default::default()
        };
        if Process32FirstW(snapshot, &mut entry).is_ok() {
            loop {
                let end = entry.szExeFile.iter().position(|&c| c == 0).unwrap_or(entry.szExeFile.len());
                let name = String::from_utf16_lossy(&entry.szExeFile[..end]).to_ascii_lowercase();
                if name == target || name == lower {
                    let _ = CloseHandle(snapshot);
                    return Some(entry.th32ProcessID);
                }
                if Process32NextW(snapshot, &mut entry).is_err() {
                    break;
                }
            }
        }
        let _ = CloseHandle(snapshot);
    }
    None
}

/// 当前进程是否在运行（按可执行文件名）。
pub fn process_running(process_name_without_ext: &str) -> bool {
    find_process_id(process_name_without_ext).is_some()
}
