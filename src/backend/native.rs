//! 小米互联服务（HyperConnect）原生宿主接入：本端作 JSON-RPC 服务端，在
//! `\\.\pipe\miclaw-interconnect-generic-<md5(用户名)>` 上等 `MiPcContinuity.exe` 连上来；
//! 完成 `system.handshake` 后即可反向调用 `interconnect.*` 并接收事件通知。
//! 4 字节大端长度 + UTF-8 JSON 帧（单帧上限 16 MiB）。

use super::errors::{InterconnectError, errors};
use super::log;
use super::util::{jbool, jstr};
use serde_json::{Value, json};
use std::collections::HashMap;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::{Arc, Mutex};
use std::time::Duration;
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::net::windows::named_pipe::ServerOptions;
use tokio::sync::{mpsc, oneshot};

pub const MAX_FRAME_BYTES: usize = 16 * 1024 * 1024;
const SERVER_NAME: &str = "miclaw-desktop";
const PROTOCOL_VERSION: &str = "1.0.0";
const SERVER_VERSION: &str = "0.3.0";
const DEFAULT_CLIENT_ID: &str = "continuity-runtime";
const HANDSHAKE_TIMEOUT: Duration = Duration::from_secs(20);

#[derive(Clone, Debug)]
pub struct NativeHostLocation {
    pub path: String,
    pub source: &'static str,
}

/// 按 HC 规则拼管道名：`\\.\pipe\miclaw-interconnect-generic-<md5(用户名小写十六进制)>`。
pub fn pipe_name_for(user_name: &str) -> String {
    let digest = md5::compute(user_name.as_bytes());
    let hex: String = digest.0.iter().map(|byte| format!("{byte:02x}")).collect();
    format!(r"\\.\pipe\miclaw-interconnect-generic-{hex}")
}

/// 定位原生宿主 `MiPcContinuity.exe`：标准安装目录 `C:\Program Files\MI\HyperConnect\<版本>\resources\native-interconnect\win32\`，
/// 取版本号最大的一个。
pub fn locate_host() -> Option<NativeHostLocation> {
    let roots = standard_roots();
    for (root, source) in roots {
        if !root.exists() {
            continue;
        }
        if let Some(found) = find_in_directory(&root) {
            return Some(NativeHostLocation {
                path: found.to_string_lossy().to_string(),
                source,
            });
        }
        let product = root.join("HyperConnect");
        if let Some(found) = locate_version_directories(&product, source) {
            return Some(found);
        }
        if let Some(found) = locate_version_directories(&root, source) {
            return Some(found);
        }
    }
    None
}

fn standard_roots() -> Vec<(PathBuf, &'static str)> {
    let mut roots = Vec::new();
    let program_files = std::env::var("ProgramFiles").unwrap_or_else(|_| r"C:\Program Files".into());
    roots.push((Path::new(&program_files).join("MI"), "标准目录"));
    roots.push((Path::new(&program_files).join("MI").join("HyperConnect"), "标准目录"));
    roots
}

fn locate_version_directories(root: &Path, source: &'static str) -> Option<NativeHostLocation> {
    if !root.is_dir() {
        return None;
    }
    let mut candidates: Vec<((u64, u64, u64, u64), PathBuf)> = Vec::new();
    for entry in std::fs::read_dir(root).ok()?.flatten() {
        let path = entry.path();
        if !path.is_dir() {
            continue;
        }
        let Some(name) = path.file_name().and_then(|name| name.to_str()) else {
            continue;
        };
        let Some(version) = parse_version(name) else {
            continue;
        };
        if let Some(found) = find_in_directory(&path) {
            candidates.push((version, found));
        }
    }
    candidates.sort_by(|a, b| b.0.cmp(&a.0));
    candidates.into_iter().next().map(|(_, exe)| NativeHostLocation {
        path: exe.to_string_lossy().to_string(),
        source,
    })
}

fn parse_version(text: &str) -> Option<(u64, u64, u64, u64)> {
    let parts: Vec<u64> = text.split('.').map(|part| part.parse::<u64>().ok()).collect::<Option<Vec<_>>>()?;
    if parts.is_empty() {
        return None;
    }
    let mut out = [0u64; 4];
    for (index, value) in parts.into_iter().take(4).enumerate() {
        out[index] = value;
    }
    Some((out[0], out[1], out[2], out[3]))
}

fn find_in_directory(directory: &Path) -> Option<PathBuf> {
    let candidates = [
        directory.join("resources").join("native-interconnect").join("win32").join("MiPcContinuity.exe"),
        directory.join("native-interconnect").join("win32").join("MiPcContinuity.exe"),
        directory.join("resources").join("native-interconnect").join("MiPcContinuity.exe"),
        directory.join("MiPcContinuity.exe"),
    ];
    candidates.into_iter().find(|path| path.is_file())
}

#[derive(Clone, Debug, Default)]
pub struct SessionInfo {
    pub client_id: String,
    pub client_version: Option<String>,
    pub protocol_version: Option<String>,
}

#[derive(Default)]
struct HostState {
    handshaken: Option<SessionInfo>,
    last_error: Option<String>,
}

type PendingMap = Arc<Mutex<HashMap<String, oneshot::Sender<Result<Value, InterconnectError>>>>>;

/// 原生宿主 JSON-RPC 服务端。
pub struct NativeHost {
    pub pipe_name: String,
    pub location: Option<NativeHostLocation>,
    pending: PendingMap,
    writer: Arc<tokio::sync::Mutex<Option<mpsc::UnboundedSender<Vec<u8>>>>>,
    state: Arc<Mutex<HostState>>,
    shutdown: Mutex<Option<oneshot::Sender<()>>>,
    accept_task: Mutex<Option<tokio::task::JoinHandle<()>>>,
    child: Mutex<Option<std::process::Child>>,
    events: async_channel::Sender<super::events::SessionEvent>,
    id_counter: AtomicU64,
    launch_timeout: Duration,
}

impl NativeHost {
    pub fn new(pipe_name: String, events: async_channel::Sender<super::events::SessionEvent>) -> Self {
        Self {
            pipe_name,
            location: None,
            pending: Arc::new(Mutex::new(HashMap::new())),
            writer: Arc::new(tokio::sync::Mutex::new(None)),
            state: Arc::new(Mutex::new(HostState::default())),
            shutdown: Mutex::new(None),
            accept_task: Mutex::new(None),
            child: Mutex::new(None),
            events,
            id_counter: AtomicU64::new(0),
            launch_timeout: HANDSHAKE_TIMEOUT,
        }
    }

    pub fn session_info(&self) -> Option<SessionInfo> {
        self.state.lock().unwrap().handshaken.clone()
    }

    pub fn is_handshaken(&self) -> bool {
        self.state.lock().unwrap().handshaken.is_some()
    }

    /// 启动管道服务端并拉起原生宿主，等待握手完成（最多 20 秒）。
    pub async fn start(&mut self) -> Result<SessionInfo, InterconnectError> {
        let location = locate_host().ok_or_else(|| {
            InterconnectError::new(
                errors::NATIVE_HOST_NOT_FOUND,
                "未找到 HyperConnect 原生宿主；请安装小米互联服务",
            )
        })?;
        self.location = Some(location.clone());
        log::info(format!("定位原生宿主：{}（{}）", location.path, location.source));

        self.start_accept_loop().await?;
        self.launch_host(&location.path)?;

        let deadline = tokio::time::Instant::now() + self.launch_timeout;
        let mut relaunched = false;
        let mut grace_deadline: Option<tokio::time::Instant> = None;
        loop {
            if let Some(info) = self.session_info() {
                log::info(format!(
                    "原生宿主已握手：{} ({})",
                    info.client_id,
                    info.client_version.clone().unwrap_or_default()
                ));
                self.state.lock().unwrap().last_error = None;
                return Ok(info);
            }

            let exited = {
                let mut guard = self.child.lock().unwrap();
                match guard.as_mut() {
                    Some(child) => match child.try_wait() {
                        Ok(Some(status)) => Some(status.code().unwrap_or(-1)),
                        _ => None,
                    },
                    None => None,
                }
            };

            if let Some(code) = exited {
                // exit code 0 通常是检测到已有 MiPcContinuity 主进程（secondary launch ignored）：
                // 先给旧宿主一点时间重新连回当前管道；超时仍无握手则结束旧宿主并重新拉起。
                if code == 0 && !relaunched {
                    let now = tokio::time::Instant::now();
                    match grace_deadline {
                        None => {
                            log::warn("检测到已有 MiPcContinuity 主进程，等待其重新连接当前管道…");
                            grace_deadline = Some(now + Duration::from_secs(2));
                        }
                        Some(until) if now >= until => {
                            log::warn("已有 MiPcContinuity 主进程未重新连接，结束旧宿主进程后重新拉起");
                            if let Ok(mut guard) = self.child.lock() {
                                let _ = guard.take();
                            }
                            terminate_existing_hosts();
                            tokio::time::sleep(Duration::from_millis(200)).await;
                            self.launch_host(&location.path)?;
                            relaunched = true;
                            grace_deadline = None;
                            continue;
                        }
                        _ => {}
                    }
                } else {
                    let message = format!(
                        "原生宿主启动后立即退出（exit code {code}），没有留在运行状态；通常是缺少同目录依赖、被杀软拦截，或旧宿主进程未能结束，请重试。"
                    );
                    self.state.lock().unwrap().last_error = Some(message.clone());
                    return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, message));
                }
            }

            if tokio::time::Instant::now() >= deadline {
                let message = "原生互联宿主在 20s 内没有完成握手（宿主已启动但没有连回本机管道；旧宿主可能仍被其他程序占用，请关闭占用程序后重试）".to_string();
                self.state.lock().unwrap().last_error = Some(message.clone());
                self.kill_host();
                return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, message));
            }
            tokio::time::sleep(Duration::from_millis(50)).await;
        }
    }

    async fn start_accept_loop(&self) -> Result<(), InterconnectError> {
        let mut shutdown_guard = self.shutdown.lock().unwrap();
        if self.accept_task.lock().unwrap().is_some() {
            return Ok(());
        }
        let (shutdown_tx, mut shutdown_rx) = oneshot::channel::<()>();
        *shutdown_guard = Some(shutdown_tx);

        let pipe_name = self.pipe_name.clone();
        let pending = self.pending.clone();
        let writer = self.writer.clone();
        let state = self.state.clone();
        let events = self.events.clone();

        let task = tokio::spawn(async move {
            let mut first = true;
            loop {
                let server = match ServerOptions::new().first_pipe_instance(first).create(&pipe_name) {
                    Ok(server) => {
                        first = false;
                        server
                    }
                    Err(error) => {
                        log::error("创建原生宿主管道失败", error.to_string());
                        break;
                    }
                };
                let connected = tokio::select! {
                    result = server.connect() => result,
                    _ = &mut shutdown_rx => break,
                };
                if connected.is_err() {
                    continue;
                }

                // 新连接接管写入通道；旧连接关闭由读循环收尾。
                let (read_half, mut write_half) = tokio::io::split(server);
                let (write_tx, mut write_rx) = mpsc::unbounded_channel::<Vec<u8>>();
                *writer.lock().await = Some(write_tx.clone());
                tokio::spawn(async move {
                    while let Some(frame) = write_rx.recv().await {
                        if write_half.write_all(&frame).await.is_err() {
                            break;
                        }
                        let _ = write_half.flush().await;
                    }
                });

                let session_pending = pending.clone();
                let session_state = state.clone();
                let session_events = events.clone();
                let session_writer = writer.clone();
                tokio::spawn(async move {
                    handle_session(read_half, write_tx, session_pending, session_state, session_events).await;
                    // 会话断开：只清理由它持有的写入通道（若未被新连接替换）。
                    let mut guard = session_writer.lock().await;
                    if let Some(existing) = guard.as_ref() {
                        if existing.is_closed() {
                            *guard = None;
                        }
                    }
                });
            }
        });

        *self.accept_task.lock().unwrap() = Some(task);
        Ok(())
    }

    fn launch_host(&self, executable: &str) -> Result<(), InterconnectError> {
        let socket_path = self.pipe_name.clone();
        let working_dir = Path::new(executable).parent().map(|p| p.to_path_buf());
        let mut command = std::process::Command::new(executable);
        command
            .arg("--socket")
            .arg(&socket_path)
            .env("MICLAW_INTERCONNECT_sock", &socket_path)
            .env("MICLAW_INTERCONNECT_SOCK", &socket_path)
            .env("MICLAW_INTERCONNECT_NATIVE_HOST", "1")
            .stdin(std::process::Stdio::null())
            .stdout(std::process::Stdio::null())
            .stderr(std::process::Stdio::null());
        if let Some(dir) = working_dir {
            command.current_dir(dir);
        }
        let child = command.spawn().map_err(|error| {
            InterconnectError::new(
                errors::NATIVE_HOST_NOT_READY,
                format!("无法启动原生互联宿主进程：{error}"),
            )
        })?;
        attach_child_to_job(&child);
        log::info(format!("已拉起原生宿主 pid={:?} socket={socket_path}", child.id()));
        *self.child.lock().unwrap() = Some(child);
        Ok(())
    }

    fn kill_host(&self) {
        if let Ok(mut guard) = self.child.lock() {
            if let Some(mut child) = guard.take() {
                let _ = child.kill();
                let _ = child.wait();
            }
        }
    }

    /// 反向调用 `interconnect.*`。
    pub async fn call(&self, method: &str, params: Option<Value>, timeout_ms: Option<u64>) -> Result<Value, InterconnectError> {
        if !self.is_handshaken() {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "原生互联宿主尚未连接"));
        }
        let writer = {
            let guard = self.writer.lock().await;
            guard.clone()
        };
        let Some(writer) = writer else {
            return Err(InterconnectError::new(errors::NATIVE_HOST_NOT_READY, "原生互联宿主尚未连接"));
        };

        let sequence = self.id_counter.fetch_add(1, Ordering::SeqCst) + 1;
        let id = format!("{:x}-{sequence}", std::process::id());
        let request = json!({
            "jsonrpc": "2.0",
            "id": id,
            "method": method,
            "params": params.unwrap_or_else(|| json!({})),
        });
        let frame = encode_frame(&request);

        let (response_tx, response_rx) = oneshot::channel();
        self.pending.lock().unwrap().insert(id.clone(), response_tx);

        if writer.send(frame).is_err() {
            self.pending.lock().unwrap().remove(&id);
            return Err(InterconnectError::new(
                errors::NATIVE_RPC_DISCONNECTED,
                format!("写入原生宿主失败：{method}"),
            ));
        }

        let timeout = Duration::from_millis(timeout_ms.unwrap_or_else(|| timeout_for_method(method)));
        let result = tokio::time::timeout(timeout, response_rx).await;
        let outcome = match result {
            Ok(Ok(outcome)) => outcome,
            Ok(Err(_)) => Err(InterconnectError::new(
                errors::NATIVE_RPC_DISCONNECTED,
                format!("原生宿主连接已断开：{method}"),
            )),
            Err(_) => Err(InterconnectError::new(
                errors::NATIVE_RPC_TIMEOUT,
                format!("调用 {method} 超时（{}ms）", timeout.as_millis()),
            )),
        };
        self.pending.lock().unwrap().remove(&id);
        outcome
    }

    /// 停止服务端并结束自己拉起的宿主。
    pub async fn stop(&self) {
        if let Some(tx) = self.shutdown.lock().unwrap().take() {
            let _ = tx.send(());
        }
        if let Some(task) = self.accept_task.lock().unwrap().take() {
            task.abort();
        }
        self.pending.lock().unwrap().clear();
        *self.writer.lock().await = None;
        self.kill_host();
    }
}

fn timeout_for_method(method: &str) -> u64 {
    matches!(
        method,
        "interconnect.ping"
            | "interconnect.hello"
            | "interconnect.getPlatformStatus"
            | "interconnect.getAccountStatus"
            | "interconnect.listDevices"
            | "interconnect.getFileTransferStatus"
            | "interconnect.getSharedDesktopStatus"
            | "interconnect.getSharedDesktopFocus"
            | "interconnect.checkEnv"
            | "interconnect.getLocationAuthorizationStatus"
            | "interconnect.getPrivateNetworkStatus"
            | "interconnect.getRecentApps"
            | "interconnect.checkAppIsValid"
            | "interconnect.getFeatureSettings"
            | "interconnect.getNetworkStatus"
            | "interconnect.getHotspotAutoConnectEligibility"
            | "interconnect.getDeviceBatteryLevel"
    )
    .then_some(15_000)
    .unwrap_or_else(|| {
        if matches!(method, "interconnect.checkUpdate" | "interconnect.submitFeedback") {
            60_000
        } else {
            30_000
        }
    })
}

fn encode_frame(value: &Value) -> Vec<u8> {
    let payload = serde_json::to_vec(value).unwrap_or_else(|_| b"{}".to_vec());
    let mut frame = Vec::with_capacity(4 + payload.len());
    frame.extend_from_slice(&(payload.len() as i32).to_be_bytes());
    frame.extend_from_slice(&payload);
    frame
}

async fn read_frame<R: AsyncReadExt + Unpin>(reader: &mut R) -> Option<Vec<u8>> {
    let mut header = [0u8; 4];
    match reader.read_exact(&mut header).await {
        Ok(_) => {}
        Err(_) => return None,
    }
    let length = i32::from_be_bytes(header);
    if length < 0 || length as usize > MAX_FRAME_BYTES {
        log::warn(format!("RPC 帧长度非法：{length}"));
        return None;
    }
    if length == 0 {
        return Some(Vec::new());
    }
    let mut payload = vec![0u8; length as usize];
    reader.read_exact(&mut payload).await.ok()?;
    Some(payload)
}

async fn handle_session<R>(
    mut reader: R,
    write_tx: mpsc::UnboundedSender<Vec<u8>>,
    pending: PendingMap,
    state: Arc<Mutex<HostState>>,
    events: async_channel::Sender<super::events::SessionEvent>,
) where
    R: AsyncReadExt + Unpin,
{
    loop {
        let Some(frame) = read_frame(&mut reader).await else {
            break;
        };
        if frame.is_empty() {
            continue;
        }
        let Ok(node) = serde_json::from_slice::<Value>(&frame) else {
            continue;
        };
        let Some(message) = decode_message(&node) else {
            continue;
        };
        match message {
            RpcMessage::Request { id, method, params } => {
                let reply = handle_request(&id, &method, params, &state).await;
                let _ = write_tx.send(encode_frame(&reply));
            }
            RpcMessage::Response { id, result, error } => {
                if let Some(sender) = pending.lock().unwrap().remove(&id) {
                    let outcome = match error {
                        Some(error) => Err(map_remote_error(error)),
                        None => Ok(result.unwrap_or(Value::Null)),
                    };
                    let _ = sender.send(outcome);
                }
            }
            RpcMessage::Event { topic, params } => {
                if let Some(event) = super::session::decode_native_event(&topic, &params) {
                    let _ = events.send(event).await;
                }
            }
        }
    }

    // 连接断开：所有未完成请求立即失败
    let mut guard = pending.lock().unwrap();
    for (_, sender) in guard.drain() {
        let _ = sender.send(Err(InterconnectError::new(
            errors::NATIVE_RPC_DISCONNECTED,
            "原生宿主连接已断开",
        )));
    }
    drop(guard);
    let mut host_state = state.lock().unwrap();
    host_state.handshaken = None;
}

#[derive(Debug)]
enum RpcMessage {
    Request { id: String, method: String, params: Value },
    Response { id: String, result: Option<Value>, error: Option<Value> },
    Event { topic: String, params: Value },
}

fn read_id(node: Option<&Value>) -> Option<String> {
    match node? {
        Value::String(text) => Some(text.clone()),
        Value::Number(number) => Some(number.to_string()),
        _ => None,
    }
}

/// 兼容现代信封 `{jsonrpc,id,method,params}` 与旧版 `{kind,payload}`。
fn decode_message(node: &Value) -> Option<RpcMessage> {
    if let Some(kind) = jstr(node.get("kind")) {
        let payload = node.get("payload")?;
        return match kind.as_str() {
            "request" => {
                let id = read_id(node.get("id")).or_else(|| read_id(payload.get("id")))?;
                let method = jstr(payload.get("method"))?;
                Some(RpcMessage::Request {
                    id,
                    method,
                    params: payload.get("params").cloned().unwrap_or_else(|| json!({})),
                })
            }
            "response" => {
                let id = read_id(node.get("id")).or_else(|| read_id(payload.get("id")))?;
                let failed = payload.get("ok").map(|ok| !jbool(Some(ok))).unwrap_or(false);
                if !failed {
                    return Some(RpcMessage::Response {
                        id,
                        result: Some(payload.get("result").cloned().unwrap_or(Value::Null)),
                        error: None,
                    });
                }
                Some(RpcMessage::Response {
                    id,
                    result: None,
                    error: Some(json!({
                        "code": jstr(payload.get("code")).unwrap_or_else(|| "-32000".into()),
                        "message": jstr(payload.get("error")).unwrap_or_else(|| "Native operation failed".into()),
                        "data": payload.get("data").cloned().unwrap_or(Value::Null),
                    })),
                })
            }
            "event" => {
                let topic = jstr(payload.get("event"))?;
                Some(RpcMessage::Event {
                    topic,
                    params: payload.get("data").cloned().unwrap_or_else(|| json!({})),
                })
            }
            _ => None,
        };
    }

    let id = read_id(node.get("id"));
    if let Some(method) = jstr(node.get("method")) {
        let params = node.get("params").cloned().unwrap_or_else(|| json!({}));
        return Some(match id {
            Some(id) => RpcMessage::Request { id, method, params },
            None => RpcMessage::Event { topic: method, params },
        });
    }
    if let Some(id) = id {
        if node.get("error").is_some() {
            return Some(RpcMessage::Response { id, result: None, error: node.get("error").cloned() });
        }
        if node.get("result").is_some() {
            return Some(RpcMessage::Response {
                id,
                result: node.get("result").cloned(),
                error: None,
            });
        }
    }
    None
}

async fn handle_request(id: &str, method: &str, params: Value, state: &Arc<Mutex<HostState>>) -> Value {
    match method {
        "system.handshake" => {
            let name = jstr(params.get("clientName")).or_else(|| jstr(params.get("name"))).unwrap_or_default();
            let name = name.trim().to_string();
            if name.is_empty() || name.eq_ignore_ascii_case(SERVER_NAME) {
                return encode_error(id, -32602, "system.handshake 需要合法的 clientName", Some(json!({ "name": "INVALID_PARAMS" })));
            }
            let client_version = jstr(params.get("clientVersion")).or_else(|| jstr(params.get("version")));
            let protocol_version = jstr(params.get("protocolVersion")).unwrap_or_else(|| PROTOCOL_VERSION.into());
            {
                let mut guard = state.lock().unwrap();
                guard.handshaken = Some(SessionInfo {
                    client_id: name.clone(),
                    client_version: client_version.clone(),
                    protocol_version: Some(protocol_version.clone()),
                });
            }
            log::info(format!(
                "会话已握手：{name} {} 协议 {protocol_version}",
                client_version.clone().unwrap_or_default()
            ));
            encode_result(
                id,
                json!({
                    "protocolVersion": PROTOCOL_VERSION,
                    "serverName": SERVER_NAME,
                    "serverVersion": SERVER_VERSION,
                    "clientName": name,
                    "clientVersion": client_version.unwrap_or_default(),
                    "capabilities": ["binary-channel", "interconnect-hosted-tools"],
                    "reused": false,
                }),
            )
        }
        "interconnect.hello" => encode_result(
            id,
            json!({
                "protocolVersion": PROTOCOL_VERSION,
                "hostVersion": SERVER_VERSION,
                "platform": "win32",
                "capabilities": ["events", "tasks", "heartbeat"],
                "helloId": params.get("helloId").cloned().unwrap_or(Value::Null),
            }),
        ),
        "interconnect.ping" => encode_result(
            id,
            json!({
                "ts": super::util::unix_millis(),
                "clientTs": params.get("clientTs").cloned().unwrap_or(Value::Null),
            }),
        ),
        "interconnect.login" | "interconnect.logout" | "interconnect.notifyAction" => {
            encode_result(id, json!({ "accepted": true }))
        }
        other => {
            log::warn(format!("原生宿主调用了未处理的 RPC 方法：{other}"));
            encode_error(id, -32601, &format!("Method not found: {other}"), None)
        }
    }
}

fn encode_result(id: &str, result: Value) -> Value {
    json!({ "jsonrpc": "2.0", "id": id, "result": result })
}

fn encode_error(id: &str, code: i32, message: &str, data: Option<Value>) -> Value {
    let mut error = json!({ "code": code, "message": message });
    if let Some(data) = data {
        error["data"] = data;
    }
    json!({ "jsonrpc": "2.0", "id": id, "error": error })
}

fn map_remote_error(error: Value) -> InterconnectError {
    let code_text = match error.get("code") {
        Some(Value::String(text)) => text.clone(),
        Some(Value::Number(number)) => number.to_string(),
        _ => "-32000".into(),
    };
    let message = jstr(error.get("message")).unwrap_or_else(|| "Native operation failed".into());
    if let Ok(numeric) = code_text.parse::<i32>() {
        return match numeric {
            -32601 => InterconnectError::new(errors::METHOD_NOT_FOUND, message),
            -32602 => InterconnectError::new(errors::INVALID_PARAMS, message),
            -32603 => InterconnectError::new(errors::NATIVE_OPERATION_FAILED, message),
            _ => {
                if let Some(name) = error.get("data").and_then(|data| jstr(data.get("name"))) {
                    InterconnectError::new(&name, message)
                } else {
                    InterconnectError::new(errors::NATIVE_OPERATION_FAILED, message)
                }
            }
        };
    }
    InterconnectError::new(
        if code_text.trim().is_empty() { errors::NATIVE_OPERATION_FAILED } else { &code_text },
        message,
    )
}

/// 把原生宿主进程挂到当前进程的 Job 对象上，应用退出（含异常退出）时由系统自动结束宿主，
/// 避免残留 MiPcContinuity 主进程导致下次启动被 `secondary launch ignored` 拦下。
fn attach_child_to_job(child: &std::process::Child) {
    use std::os::windows::io::AsRawHandle;
    use windows::Win32::Foundation::HANDLE;
    use windows::Win32::System::JobObjects::AssignProcessToJobObject;

    let Some(job) = ensure_host_job() else {
        return;
    };
    let child_handle = HANDLE(child.as_raw_handle());
    if let Err(error) = unsafe { AssignProcessToJobObject(job, child_handle) } {
        log::warn(format!("把原生宿主加入退出自动回收 Job 失败：{error}"));
    }
}

fn ensure_host_job() -> Option<windows::Win32::Foundation::HANDLE> {
    use std::ffi::c_void;
    use windows::Win32::Foundation::{CloseHandle, HANDLE};
    use windows::Win32::System::JobObjects::{
        CreateJobObjectW, JobObjectExtendedLimitInformation, SetInformationJobObject,
        JOBOBJECT_EXTENDED_LIMIT_INFORMATION, JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE,
    };

    static HOST_JOB: std::sync::OnceLock<usize> = std::sync::OnceLock::new();
    let raw = *HOST_JOB.get_or_init(|| unsafe {
        let Ok(job) = CreateJobObjectW(None, None) else {
            return 0;
        };
        let mut info = JOBOBJECT_EXTENDED_LIMIT_INFORMATION::default();
        info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
        let ok = SetInformationJobObject(
            job,
            JobObjectExtendedLimitInformation,
            &info as *const _ as *const c_void,
            std::mem::size_of::<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>() as u32,
        )
        .is_ok();
        if !ok {
            let _ = CloseHandle(job);
            return 0;
        }
        job.0 as usize
    });
    if raw == 0 {
        None
    } else {
        Some(HANDLE(raw as *mut c_void))
    }
}

/// 结束所有残留的 MiPcContinuity 宿主进程，随后由调用方重新拉起主进程。
fn terminate_existing_hosts() {
    match std::process::Command::new("taskkill")
        .args(["/F", "/IM", "MiPcContinuity.exe"])
        .output()
    {
        Ok(output) if output.status.success() => {
            log::info("已结束残留的 MiPcContinuity.exe 宿主进程");
        }
        Ok(_) => log::warn("结束残留 MiPcContinuity.exe 失败或不存在"),
        Err(error) => log::warn(format!("结束残留 MiPcContinuity.exe 失败：{error}")),
    }
}
