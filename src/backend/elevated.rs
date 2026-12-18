//! 提权命令行通道：`--elevated-service-op` / `--elevated-firewall-op` 的识别与执行。
//! 提权进程只做对应动作、把结果写回临时文件并立刻退出，不建窗口、不连互联、不碰设置。

use super::firewall;
use super::platform;
use super::services::{self, ServiceOperationResult};
use std::fs;

pub const SERVICE_OPERATION_SWITCH: &str = "--elevated-service-op";
const NAMES_OPTION: &str = "--names";
const RESULT_OPTION: &str = "--result";
const ERROR_PREFIX: &str = "error";
const SUCCESS_MARK: &str = "OK";

#[derive(Clone, Debug)]
pub struct ElevatedServiceOutcome {
    pub cancelled: bool,
    pub exit_code: i32,
    pub results: Vec<ServiceOperationResult>,
    pub error: Option<String>,
}

impl ElevatedServiceOutcome {
    pub fn failure(error: impl Into<String>) -> Self {
        Self {
            cancelled: false,
            exit_code: -1,
            results: Vec::new(),
            error: Some(error.into()),
        }
    }
}

/// 启动参数的某个开关（支持 `--opt value` 与 `--opt=value` 两种写法）。
fn option_value(arguments: &[String], option: &str) -> Option<String> {
    let prefix = format!("{option}=");
    for (index, argument) in arguments.iter().enumerate() {
        if argument.eq_ignore_ascii_case(option) {
            return arguments.get(index + 1).cloned();
        }
        if argument
            .to_ascii_lowercase()
            .starts_with(&prefix.to_ascii_lowercase())
        {
            return Some(argument[prefix.len()..].to_string());
        }
    }
    None
}

pub fn is_valid_service_name(name: &str) -> bool {
    !name.is_empty()
        && name
            .chars()
            .all(|c| c.is_ascii_alphanumeric() || matches!(c, '_' | '-' | '.'))
}

/// 申请管理员权限，对 `names` 逐个执行启动 / 停止；用户取消 UAC 时返回 cancelled。
pub fn run_elevated_service(names: &[String], start: bool) -> ElevatedServiceOutcome {
    let mut targets: Vec<String> = Vec::new();
    for name in names {
        let trimmed = name.trim();
        if is_valid_service_name(trimmed)
            && !targets.iter().any(|existing| existing.eq_ignore_ascii_case(trimmed))
        {
            targets.push(trimmed.to_string());
        }
    }
    if targets.is_empty() {
        return ElevatedServiceOutcome::failure("没有需要提权处理的服务");
    }

    let executable = platform::current_exe();
    if executable.is_empty() || !std::path::Path::new(&executable).is_file() {
        return ElevatedServiceOutcome::failure("无法定位 MiHome 可执行文件，不能申请管理员权限");
    }

    let result_path = std::env::temp_dir().join(format!(
        "mihome-service-{}.txt",
        firewall::unique_token()
    ));
    let arguments = format!(
        "{SERVICE_OPERATION_SWITCH} {} {NAMES_OPTION} \"{}\" {RESULT_OPTION} \"{}\"",
        if start { "start" } else { "stop" },
        targets.join(","),
        result_path.display()
    );
    super::log::info(format!(
        "提权启停服务：{} {}（exe={executable}）",
        if start { "启动" } else { "停止" },
        targets.join(", ")
    ));

    let outcome = match platform::shell_execute_runas(&executable, &arguments, true) {
        Ok(exit_code) => read_outcome(&result_path, &targets, exit_code.unwrap_or(0) as i32),
        Err(error) if error.contains("取消") => {
            super::log::info("提权启停被取消：用户拒绝了 UAC 授权");
            ElevatedServiceOutcome {
                cancelled: true,
                exit_code: 0,
                results: Vec::new(),
                error: None,
            }
        }
        Err(error) => ElevatedServiceOutcome::failure(format!("提权执行失败：{error}")),
    };
    let _ = fs::remove_file(&result_path);
    outcome
}

/// 提权进程入口：命中 `--elevated-service-op` 时执行启停并返回退出码；否则返回 `None`。
pub fn try_run_service_from_command_line(arguments: &[String]) -> Option<i32> {
    let index = platform::option_index(arguments, SERVICE_OPERATION_SWITCH)?;
    let action_index = index + 1;
    let start = action_index >= arguments.len()
        || !arguments[action_index].eq_ignore_ascii_case("stop");
    let names = option_value(arguments, NAMES_OPTION)
        .unwrap_or_default()
        .split(',')
        .map(str::trim)
        .filter(|name| is_valid_service_name(name))
        .map(str::to_string)
        .collect::<Vec<_>>();
    let result_path = option_value(arguments, RESULT_OPTION);

    let mut lines: Vec<String> = Vec::new();
    let exit_code = 0;
    for name in names {
        let result = services::set_service_running(&name, start);
        if result.success {
            lines.push(format!("{name}\t{SUCCESS_MARK}"));
        } else {
            lines.push(format!(
                "{name}\t{}",
                result.message.unwrap_or_else(|| "未知错误".into())
            ));
        }
    }
    if let Some(path) = result_path.filter(|p| !p.is_empty()) {
        let _ = fs::write(path, lines.join("\r\n"));
    }
    Some(exit_code)
}

/// 统一识别所有提权子命令：命中时返回退出码，调用方应直接退出进程。
pub fn try_run_from_command_line(arguments: &[String]) -> Option<i32> {
    if let Some(code) = firewall::try_run_from_command_line(arguments) {
        return Some(code);
    }
    if let Some(code) = try_run_service_from_command_line(arguments) {
        return Some(code);
    }
    None
}

fn read_outcome(result_path: &std::path::Path, targets: &[String], exit_code: i32) -> ElevatedServiceOutcome {
    let text = match fs::read_to_string(result_path) {
        Ok(text) => text,
        Err(_) => String::new(),
    };
    let mut reported: Vec<(String, Option<String>)> = Vec::new();
    let mut error: Option<String> = None;

    for line in text.lines() {
        let Some((name, detail)) = line.split_once('\t') else {
            continue;
        };
        if name.eq_ignore_ascii_case(ERROR_PREFIX) {
            error = Some(detail.to_string());
            continue;
        }
        let value = if detail == SUCCESS_MARK {
            None
        } else {
            Some(detail.to_string())
        };
        if let Some(existing) = reported
            .iter_mut()
            .find(|(key, _)| key.eq_ignore_ascii_case(name))
        {
            existing.1 = value;
        } else {
            reported.push((name.to_string(), value));
        }
    }

    if let Some(error) = error {
        return ElevatedServiceOutcome::failure(format!("提权进程执行失败：{error}"));
    }

    let results = targets
        .iter()
        .map(|name| {
            match reported
                .iter()
                .find(|(key, _)| key.eq_ignore_ascii_case(name))
            {
                Some((_, None)) => ServiceOperationResult::ok(name),
                Some((_, Some(detail))) => ServiceOperationResult::failed(name, detail.clone()),
                None => ServiceOperationResult::failed(
                    name,
                    format!("{name}：提权进程没有返回结果（退出码 {exit_code}）"),
                ),
            }
        })
        .collect();

    ElevatedServiceOutcome {
        cancelled: false,
        exit_code,
        results,
        error: None,
    }
}
