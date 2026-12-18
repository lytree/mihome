//! 设备互联的 Windows 防火墙入向规则管理。
//!
//! 读 / 判走 `HNetCfg.FwPolicy2`（只读，普通权限即可）；改规则需要管理员，用 `runas` 把自身再拉一份
//! （`--elevated-firewall-op <action> [--result <path>]`），只改三件有明确边界的事：补放行、删指向互联程序的
//! 入向阻止规则、删本应用自己建的放行规则，做完把计数写回结果文件并立刻退出。

use super::log;
use super::native;
use super::platform;
use std::fs;
use std::path::Path;
use windows::Win32::NetworkManagement::WindowsFirewall::{
    INetFwPolicy2, INetFwRule, INetFwRules, NetFwPolicy2, NetFwRule, NET_FW_ACTION_ALLOW,
    NET_FW_RULE_DIR_IN,
};
use windows::Win32::System::Com::{CoCreateInstance, CLSCTX_ALL};
use windows::Win32::System::Ole::IEnumVARIANT;
use windows::Win32::System::Variant::{VARIANT, VariantClear};
use windows::core::{BSTR, Interface, IUnknown};

/// 本应用创建的放行规则统一用这个名字前缀，撤销时只删自己建的。
pub const RULE_NAME_PREFIX: &str = "MiHome.NET 互联放行";
/// 提权进程的识别开关（普通启动时不会出现）。
pub const OPERATION_SWITCH: &str = "--elevated-firewall-op";

const RESULT_OPTION: &str = "--result";
const ERROR_PREFIX: &str = "error";
const ACTION_BLOCK: i32 = 0;
const ACTION_ALLOW: i32 = 1;
const DIRECTION_INBOUND: i32 = 1;
const PROTOCOL_ANY: i32 = 256;
const ALL_PROFILES: i32 = 0x7FFF_FFFF;

/// 需要入向放行的互联程序：小米互联服务的原生宿主、投屏渲染与核心服务。
pub const PROGRAM_NAMES: [&str; 3] = [
    "MiPcContinuity.exe",
    "MiScreenShare.exe",
    "micont_service.exe",
];

#[derive(Clone, Debug, Default)]
pub struct FirewallInboundStatus {
    pub supported: bool,
    pub current_profiles: i32,
    pub programs: Vec<String>,
    pub allowed_programs: Vec<String>,
    pub blocked_programs: Vec<String>,
    pub owned_rule_count: usize,
    pub error: Option<String>,
}

impl FirewallInboundStatus {
    pub fn unavailable() -> Self {
        Self::default()
    }

    pub fn missing_programs(&self) -> Vec<String> {
        if !self.supported {
            return Vec::new();
        }
        self.programs
            .iter()
            .filter(|program| !contains_ignore_case(&self.allowed_programs, program))
            .cloned()
            .collect()
    }

    pub fn needs_allow(&self) -> bool {
        self.supported && !self.missing_programs().is_empty()
    }

    pub fn has_blocks(&self) -> bool {
        !self.blocked_programs.is_empty()
    }

    pub fn has_owned_rules(&self) -> bool {
        self.owned_rule_count > 0
    }

    /// 「运行环境」页用的一行状态。
    pub fn detail(&self) -> String {
        if let Some(error) = self.error.as_ref().filter(|e| !e.is_empty()) {
            return error.clone();
        }
        if !self.supported {
            return "无法读取 Windows 防火墙状态".into();
        }
        if self.programs.is_empty() {
            return "未定位到小米互联服务的互联程序，无法判断放行状态（先确认小米互联服务已安装）".into();
        }
        let mut parts = vec![
            format!("生效配置：{}", describe_profiles(self.current_profiles)),
            if self.missing_programs().is_empty() {
                format!("入向放行：{} 个互联程序全部已放行", self.programs.len())
            } else {
                format!(
                    "入向放行：{}/{} 已放行，待放行 {}",
                    self.allowed_programs.len(),
                    self.programs.len(),
                    self.missing_programs()
                        .iter()
                        .map(|p| file_name(p))
                        .collect::<Vec<_>>()
                        .join("、")
                )
            },
        ];
        if !self.blocked_programs.is_empty() {
            parts.push(format!(
                "存在入向拦截规则：{}（拦截优先于放行，入向流量会被直接丢弃）",
                self.blocked_programs
                    .iter()
                    .map(|p| file_name(p))
                    .collect::<Vec<_>>()
                    .join("、")
            ));
        }
        parts.join("；")
    }
}

#[derive(Clone, Debug)]
pub struct FirewallElevatedOutcome {
    pub cancelled: bool,
    pub exit_code: i32,
    pub allowed: usize,
    pub unblocked: usize,
    pub revoked: usize,
    pub error: Option<String>,
}

impl FirewallElevatedOutcome {
    pub fn failure(error: impl Into<String>) -> Self {
        Self {
            cancelled: false,
            exit_code: -1,
            allowed: 0,
            unblocked: 0,
            revoked: 0,
            error: Some(error.into()),
        }
    }
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum FirewallElevatedAction {
    Allow,
    Unblock,
    Revoke,
    AllowAndUnblock,
}

impl FirewallElevatedAction {
    pub fn action_name(self) -> &'static str {
        match self {
            Self::Allow => "allow",
            Self::Unblock => "unblock",
            Self::Revoke => "revoke",
            Self::AllowAndUnblock => "allow+unblock",
        }
    }

    pub fn parse(value: &str) -> Option<Self> {
        match value.to_ascii_lowercase().as_str() {
            "allow" => Some(Self::Allow),
            "unblock" => Some(Self::Unblock),
            "revoke" => Some(Self::Revoke),
            "allow+unblock" | "all" => Some(Self::AllowAndUnblock),
            _ => None,
        }
    }
}

/// 按宿主目录解析出实际存在的互联程序路径。
pub fn resolve_programs(host_path: Option<&str>) -> Vec<String> {
    let location = match host_path.filter(|p| !p.trim().is_empty()) {
        Some(path) => Some(path.to_string()),
        None => native::locate_host().map(|l| l.path),
    };
    let Some(location) = location else {
        return Vec::new();
    };
    let Some(directory) = Path::new(&location).parent() else {
        return Vec::new();
    };
    if !directory.exists() {
        return Vec::new();
    }
    PROGRAM_NAMES
        .iter()
        .map(|name| directory.join(name))
        .filter(|path| path.is_file())
        .map(|path| path.to_string_lossy().to_string())
        .collect()
}

/// 只读检测：当前生效配置下，互联程序哪些已放行、哪些被拦截（不需要管理员）。
pub fn check(host_path: Option<&str>) -> FirewallInboundStatus {
    let programs = resolve_programs(host_path);
    match check_core(&programs) {
        Ok(mut status) => {
            status.programs = if programs.is_empty() { Vec::new() } else { programs };
            status
        }
        Err(error) => {
            log::warn(format!("互联防火墙自检失败：{error}"));
            FirewallInboundStatus {
                supported: false,
                current_profiles: 0,
                programs,
                allowed_programs: Vec::new(),
                blocked_programs: Vec::new(),
                owned_rule_count: 0,
                error: Some(format!("读取防火墙规则失败：{error}")),
            }
        }
    }
}

/// 提权（UAC）执行一次防火墙操作；用户取消时返回 `cancelled`，不抛异常。
pub fn run_elevated(action: FirewallElevatedAction) -> FirewallElevatedOutcome {
    let executable = platform::current_exe();
    if executable.is_empty() || !Path::new(&executable).is_file() {
        return FirewallElevatedOutcome::failure("无法定位 MiHome 可执行文件，不能申请管理员权限");
    }

    let result_path = std::env::temp_dir().join(format!(
        "mihome-firewall-{}.txt",
        unique_token()
    ));
    let arguments = format!(
        "{OPERATION_SWITCH} {} {RESULT_OPTION} \"{}\"",
        action.action_name(),
        result_path.display()
    );
    log::info(format!(
        "互联防火墙提权：{}（exe={executable}）",
        action.action_name()
    ));

    let outcome = match platform::shell_execute_runas(&executable, &arguments, true) {
        Ok(exit_code) => read_outcome(&result_path, exit_code.unwrap_or(0) as i32),
        Err(error) if error.contains("取消") => {
            log::info("互联防火墙提权被取消：用户拒绝了 UAC 授权");
            FirewallElevatedOutcome {
                cancelled: true,
                exit_code: 0,
                allowed: 0,
                unblocked: 0,
                revoked: 0,
                error: None,
            }
        }
        Err(error) => FirewallElevatedOutcome::failure(format!("提权执行失败：{error}")),
    };
    let _ = fs::remove_file(&result_path);
    outcome
}

/// 提权进程入口：命中 `--elevated-firewall-op` 时执行动作并返回退出码；否则返回 `None`。
pub fn try_run_from_command_line(arguments: &[String]) -> Option<i32> {
    let index = platform::option_index(arguments, OPERATION_SWITCH)?;
    let action = arguments
        .get(index + 1)
        .and_then(|value| FirewallElevatedAction::parse(value));
    let result_path = platform::option_value(arguments, RESULT_OPTION).map(str::to_string);
    let mut lines: Vec<String> = Vec::new();
    let mut exit_code = 0;

    match action {
        None => {
            exit_code = 1;
            lines.push(format!("{ERROR_PREFIX}\t未知的防火墙动作"));
        }
        Some(action) => {
            if let Err(error) = execute_action(action, &mut lines) {
                exit_code = 1;
                lines.push(format!("{ERROR_PREFIX}\t{error}"));
            }
        }
    }

    if let Some(path) = result_path.filter(|p| !p.is_empty()) {
        let text = lines.join("\r\n");
        let _ = fs::write(path, text);
    }
    Some(exit_code)
}

/// 给用户复制的等价命令（管理员 PowerShell / CMD 均可执行）。
pub fn build_manual_commands(host_path: Option<&str>) -> String {
    let programs = resolve_programs(host_path);
    if programs.is_empty() {
        return "netsh advfirewall firewall add rule name=\"MiHome.NET 互联放行\" dir=in action=allow program=\"<互联程序.exe>\" enable=yes profile=any".into();
    }
    programs
        .iter()
        .map(|program| {
            format!(
                "netsh advfirewall firewall add rule name=\"{RULE_NAME_PREFIX}（{}）\" dir=in action=allow program=\"{program}\" enable=yes profile=any",
                file_stem(program)
            )
        })
        .collect::<Vec<_>>()
        .join("\r\n")
}

fn execute_action(action: FirewallElevatedAction, lines: &mut Vec<String>) -> Result<(), String> {
    let programs = resolve_programs(None);
    if programs.is_empty() {
        lines.push(format!(
            "{ERROR_PREFIX}\t未定位到小米互联服务的互联程序，无法配置防火墙"
        ));
        return Ok(());
    }

    if matches!(action, FirewallElevatedAction::Allow | FirewallElevatedAction::AllowAndUnblock) {
        add_allow_rules(&programs, lines)?;
    }
    if matches!(action, FirewallElevatedAction::Unblock | FirewallElevatedAction::AllowAndUnblock) {
        remove_block_rules(&programs, lines)?;
    }
    if matches!(action, FirewallElevatedAction::Revoke) {
        revoke_allow_rules(lines)?;
    }
    Ok(())
}

fn add_allow_rules(programs: &[String], lines: &mut Vec<String>) -> Result<(), String> {
    let missing = check(None).missing_programs();
    if missing.is_empty() {
        // 仍做一次按程序的必需放行（等价于 C# 的 Check().MissingPrograms 判定）
        let _ = programs;
        lines.push("allow\t0".into());
        return Ok(());
    }

    let policy = open_policy()?;
    let mut added = 0usize;
    for program in &missing {
        let name = format!("{RULE_NAME_PREFIX}（{}）", file_stem(program));
        let _ = remove_rule(&policy, &name);

        let rule: INetFwRule = unsafe {
            CoCreateInstance(&NetFwRule, None::<&IUnknown>, CLSCTX_ALL)
                .map_err(|error| format!("无法创建 HNetCfg.FWRule：{error}"))?
        };
        let configured = unsafe {
            (|| -> windows::core::Result<()> {
                rule.SetName(&BSTR::from(name.as_str()))?;
                rule.SetDescription(&BSTR::from("小米互联：放行小米互联服务设备互联的入向流量"))?;
                rule.SetApplicationName(&BSTR::from(program.as_str()))?;
                rule.SetProtocol(PROTOCOL_ANY)?;
                rule.SetDirection(NET_FW_RULE_DIR_IN)?;
                rule.SetAction(NET_FW_ACTION_ALLOW)?;
                rule.SetEnabled(windows::Win32::Foundation::VARIANT_BOOL(-1))?;
                rule.SetProfiles(ALL_PROFILES)?;
                rule.SetGrouping(&BSTR::from("MiHome.NET"))?;
                rule.SetEdgeTraversal(windows::Win32::Foundation::VARIANT_FALSE)?;
                Ok(())
            })()
        };
        configured.map_err(|error| error.to_string())?;
        unsafe {
            policy
                .Rules()
                .and_then(|rules| rules.Add(&rule))
                .map_err(|error| error.to_string())?;
        }
        added += 1;
        log::info(format!("互联防火墙：已放行 {program}"));
    }
    lines.push(format!("allow\t{added}"));
    Ok(())
}

fn remove_block_rules(programs: &[String], lines: &mut Vec<String>) -> Result<(), String> {
    let policy = open_policy()?;
    let mut names: Vec<String> = Vec::new();
    for_each_rule(&policy, |view| {
        if view.action == ACTION_BLOCK
            && view.direction == DIRECTION_INBOUND
            && view.enabled
            && view
                .program
                .as_ref()
                .map(|p| contains_ignore_case(programs, p))
                .unwrap_or(false)
            && !view.name.is_empty()
        {
            names.push(view.name.clone());
        }
    })?;

    let mut removed = 0usize;
    for name in names {
        if remove_rule(&policy, &name).is_ok() {
            removed += 1;
            log::info(format!("互联防火墙：已删除入向拦截规则 {name}"));
        }
    }
    lines.push(format!("unblock\t{removed}"));
    Ok(())
}

fn revoke_allow_rules(lines: &mut Vec<String>) -> Result<(), String> {
    let policy = open_policy()?;
    let mut names: Vec<String> = Vec::new();
    for_each_rule(&policy, |view| {
        if !view.name.is_empty() && view.name.starts_with(RULE_NAME_PREFIX) {
            names.push(view.name.clone());
        }
    })?;

    let mut removed = 0usize;
    for name in names {
        if remove_rule(&policy, &name).is_ok() {
            removed += 1;
            log::info(format!("互联防火墙：已撤销放行规则 {name}"));
        }
    }
    lines.push(format!("revoke\t{removed}"));
    Ok(())
}

fn check_core(programs: &[String]) -> Result<FirewallInboundStatus, String> {
    let policy = open_policy()?;
    let current_profiles = unsafe { policy.CurrentProfileTypes().map_err(|error| error.to_string())? };
    let mut allowed: Vec<String> = Vec::new();
    let mut blocked: Vec<String> = Vec::new();
    let mut owned = 0usize;

    for_each_rule(&policy, |view| {
        if !view.name.is_empty() && view.name.starts_with(RULE_NAME_PREFIX) {
            owned += 1;
        }
        let Some(program) = view.program.clone() else {
            return;
        };
        if !view.enabled
            || view.direction != DIRECTION_INBOUND
            || (view.profiles & current_profiles) == 0
            || program.is_empty()
            || !contains_ignore_case(programs, &program)
        {
            return;
        }
        let target = if view.action == ACTION_ALLOW {
            &mut allowed
        } else if view.action == ACTION_BLOCK {
            &mut blocked
        } else {
            return;
        };
        if !contains_ignore_case(target, &program) {
            target.push(program);
        }
    })?;

    Ok(FirewallInboundStatus {
        supported: true,
        current_profiles,
        programs: programs.to_vec(),
        allowed_programs: allowed,
        blocked_programs: blocked,
        owned_rule_count: owned,
        error: None,
    })
}

#[derive(Default)]
struct RuleView {
    name: String,
    program: Option<String>,
    direction: i32,
    action: i32,
    enabled: bool,
    profiles: i32,
}

fn open_policy() -> Result<INetFwPolicy2, String> {
    unsafe {
        CoCreateInstance::<_, INetFwPolicy2>(&NetFwPolicy2, None::<&IUnknown>, CLSCTX_ALL)
            .map_err(|error| format!("系统未提供 HNetCfg.FwPolicy2（防火墙服务未运行？）：{error}"))
    }
}

fn for_each_rule<F: FnMut(&RuleView)>(policy: &INetFwPolicy2, mut callback: F) -> Result<(), String> {
    let (_rules, unknown): (INetFwRules, IUnknown) = unsafe {
        let rules = policy.Rules().map_err(|error| error.to_string())?;
        let unknown = rules._NewEnum().map_err(|error| error.to_string())?;
        (rules, unknown)
    };
    let enumerator: IEnumVARIANT = unknown.cast().map_err(|error| error.to_string())?;

    loop {
        let mut items = [VARIANT::default()];
        let mut fetched = 0u32;
        let hr = unsafe { enumerator.Next(&mut items, &mut fetched) };
        if hr.is_err() || fetched == 0 {
            break;
        }
        let view = unsafe { read_variant_rule(&items[0]) };
        let _ = unsafe { VariantClear(&mut items[0]) };
        if let Some(view) = view {
            callback(&view);
        }
    }
    Ok(())
}

unsafe fn read_variant_rule(variant: &VARIANT) -> Option<RuleView> {
    let dispatch = unsafe { &*variant.Anonymous.Anonymous.Anonymous.pdispVal };
    let dispatch = dispatch.as_ref()?.clone();
    let rule: INetFwRule = dispatch.cast().ok()?;
    unsafe {
        let name = bstr_text(rule.Name().ok()?);
        let program = rule
            .ApplicationName()
            .ok()
            .map(bstr_text)
            .filter(|p| !p.trim().is_empty());
        let direction = rule.Direction().ok()?.0;
        let action = rule.Action().ok()?.0;
        let enabled = rule.Enabled().ok()?.0 != 0;
        let profiles = rule.Profiles().ok()?;
        Some(RuleView {
            name,
            program,
            direction,
            action,
            enabled,
            profiles,
        })
    }
}

fn remove_rule(policy: &INetFwPolicy2, name: &str) -> Result<(), String> {
    unsafe {
        policy
            .Rules()
            .and_then(|rules| rules.Remove(&BSTR::from(name)))
            .map_err(|error| error.to_string())
    }
}

fn read_outcome(result_path: &Path, exit_code: i32) -> FirewallElevatedOutcome {
    let text = match fs::read_to_string(result_path) {
        Ok(text) => text,
        Err(_) => String::new(),
    };
    let mut allowed = 0usize;
    let mut unblocked = 0usize;
    let mut revoked = 0usize;
    let mut error: Option<String> = None;

    for line in text.lines() {
        let Some((key, value)) = line.split_once('\t') else {
            continue;
        };
        match key {
            "allow" => {
                if let Ok(count) = value.trim().parse() {
                    allowed = count;
                }
            }
            "unblock" => {
                if let Ok(count) = value.trim().parse() {
                    unblocked = count;
                }
            }
            "revoke" => {
                if let Ok(count) = value.trim().parse() {
                    revoked = count;
                }
            }
            ERROR_PREFIX => error = Some(value.to_string()),
            _ => {}
        }
    }

    FirewallElevatedOutcome {
        cancelled: false,
        exit_code,
        allowed,
        unblocked,
        revoked,
        error: error.map(|e| format!("提权进程执行失败：{e}")),
    }
}

pub fn describe_profiles(profiles: i32) -> String {
    let mut names = Vec::new();
    if profiles & 1 != 0 {
        names.push("域");
    }
    if profiles & 2 != 0 {
        names.push("专用");
    }
    if profiles & 4 != 0 {
        names.push("公用");
    }
    if names.is_empty() {
        "未知".into()
    } else {
        names.join("、")
    }
}

fn contains_ignore_case(list: &[String], value: &str) -> bool {
    list.iter().any(|item| item.eq_ignore_ascii_case(value))
}

fn file_name(path: &str) -> String {
    Path::new(path)
        .file_name()
        .map(|n| n.to_string_lossy().to_string())
        .unwrap_or_else(|| path.to_string())
}

fn file_stem(path: &str) -> String {
    Path::new(path)
        .file_stem()
        .map(|n| n.to_string_lossy().to_string())
        .unwrap_or_else(|| path.to_string())
}

fn bstr_text(value: BSTR) -> String {
    value.to_string()
}

pub fn unique_token() -> String {
    use std::sync::atomic::{AtomicU64, Ordering};
    static COUNTER: AtomicU64 = AtomicU64::new(0);
    let now = std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .map(|d| d.as_nanos() as u64)
        .unwrap_or(0);
    let seq = COUNTER.fetch_add(1, Ordering::Relaxed);
    format!("{:016x}{:08x}", now, seq)
}
