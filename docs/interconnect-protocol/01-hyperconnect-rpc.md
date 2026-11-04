# 1. HC 栈：小米互联服务 2.0.3.566 的协议面

> **历史副本（2026-10-31 口径）**：本册不再作为现行契约 / 资产入口；现行入口见 [../xiaomipcmanager/00-assets-index.md](../xiaomipcmanager/00-assets-index.md)。


资料源：`E:\decompile\HyperConnect-2.0.3.566\asar`（`app.asar` 解包）。
除标注外，本册结论均为 **A 级**（明文协议常量或可读的还原模块）。

## 1.1 产品定位

| 项 | 值 | 来源 |
| --- | --- | --- |
| `name` | 小米互联服务 | `package.json` |
| `version` | `2.0.3-566.production` / `nativeBuildVersion=2.0.3.566` | 同上 |
| 作者字段 | `miclaw` | 同上 |
| Electron 主入口 | `dist-electron/quickLock.js` | 同上 |
| 平台 | Windows `2.0.3` / macOS `4.0.3` | `miclawProductVersions` |
| 渲染层 | React SPA（`dist/index.html` + 43 个 chunk，30 MB） | `dist/assets` |
| 主进程 bundle | `dist-electron/main.js`，7 145 506 B，esbuild 产物（变量名压缩、模块路径注释保留） | 实测 |
| 产品风味 | `productFlavor: generic`（另有 `xiaomi-notebook` 分支） | 同上 |

`main.js` 保留每个模块的源码路径注释（`_({"packages/.../x.ts"(){...}})`），因此
**契约层的原始文件路径可直接读出**，这是本文档能给出精确方法表的原因。

## 1.2 进程与端点拓扑

```
Electron 主进程（main.js）
 ├─ 作为【服务端】侦听 \\.\pipe\miclaw-interconnect-<md5>
 │     └── 客户端 = MiPcContinuity.exe（native-interconnect 宿主，即 MiSmartShare 栈）
 ├─ 作为【客户端】连接 \\.\pipe\B582BD8E-707D-4B6A-A7DF-15819DB2C13C
 │     └── 服务端 = MiService（小米账号登录态广播）
 └─ 渲染层 via Electron IPC（140 条 interconnect:* 通道，见 §1.9）
```

### 端点构造（A）

`packages/base/src/internal/ipc/endpoint.ts` 的实现在 bundle 内联（`main.js` offset ≈ 58 081）：

```js
function buildEndpoint(name = "miclaw-interconnect", ssid) {
  if (process.platform === "win32") {
    const user = os.userInfo().username || "default";
    const raw  = ssid ? `${user}:${ssid}` : user;
    const hash = md5(raw, "utf8").digest("hex");
    return `\\\\.\\pipe\\${name}-${hash}`;          // 后缀 32 位 hex
  }
  const rtd = process.env.XDG_RUNTIME_DIR;
  const suf = ssid ? `-${ssid}` : "";
  if (rtd) return path.join(rtd, name + suf + ".sock");
  return `/tmp/${name}${suf}-${os.userInfo().uid}.sock`;
}
```

- **Win32**：`\\.\pipe\miclaw-interconnect-<md5(用户名[":"+多开标识])>`，与既有文档
  [../hyperconnect/03-interconnect-rpc.md](../hyperconnect/03-interconnect-rpc.md) 一致。
- **Unix**：`$XDG_RUNTIME_DIR/miclaw-interconnect[-ssid].sock`，否则 `/tmp/...-<uid>.sock`。
- 端点常量（`packages/interconnect-contract/src/protocol.ts`）：
  `PROTOCOL_VERSION = "1.0.0"`、`ENDPOINT_NAME = "miclaw-interconnect"`、`SERVER_NAME = "continuity-runtime"`。
- 判定函数 `isPipePath()` 认 `\\.\pipe\` 与 `\\?\pipe\` 两种前缀；非管道端点（Unix socket）
  连接前会 `unlink` 残留文件并 `chmod 384`（`0600`）。

### 原生宿主拉起链（A）

`packages/interconnect/src/nativeHostLauncher.ts` + `windows/registryLauncher.ts`：

| 优先级 | 探测方式 | 说明 |
| ---: | --- | --- |
| 1 | 环境变量 `MICLAW_INTERCONNECT_WIN32_HOST`（macOS 用 `..._DARWIN_HOST`） | 显式指定；仅 `NODE_ENV=development` 或 `BUILD_ENV=dev` 时可用 `MICLAW_INTERCONNECT_AUTO_LAUNCH=0` 关闭自动拉起 |
| 2 | `<resourcesPath>/native-interconnect/win32/MiPcContinuity.exe` | 随包宿主（多 `resourcesPathFallbacks` 依次探） |
| 3 | 注册表 `HKLM\Software\Microsoft\Windows\CurrentVersion\App Paths\MiPcContinuity.exe` | 回退到已安装电脑管家 |

拉起命令行与注入环境：

```
MiPcContinuity.exe --socket <endpoint>
env: MICLAW_INTERCONNECT_SOCK=<endpoint>
     MICLAW_INTERCONNECT_NATIVE_HOST=1
```

- 宿主 `cwd` 设为二进制所在目录；
- 注册表回退时构造的伪 manifest：`{name:"MiPcContinuity", version:<从路径正则取>, protocolVersion:"1.0.0", entry:<path>, signature:{signed:true}}`；
- 随包清单在 `<resources>/native-interconnect/<platform>/manifest.json`（`fileCount` + `sha256`），
  用于完整性探测；
- 应用退出时对宿主执行 `taskkill /IM <exe> /F /T`（`windows/terminateNativeHost.ts`）。

其余相关注册表键（同文件）：`HKLM\SOFTWARE\Timi Personal Computing\Update\Clients\XiaomiPCManager`（`InstallPath`）、
`HKCU\Software\MI\XiaomiPCManager`（`MiclawSupport`）、可执行名 `XiaomiPCManager.exe`。

## 1.3 L1 传输：帧编码（A）

`packages/base/src/internal/ipc/FrameCodec.ts`：

```
┌──────────────┬────────────────────────────────────┐
│ uint32 BE len │  UTF-8 JSON（len 字节）             │
└──────────────┴────────────────────────────────────┘
```

- `MAX_FRAME = 16 * 1024 * 1024`（16 MiB）；
- 解码端缓冲累积，`len > MAX_FRAME` 时打 `oversized frame (n bytes), discarding buffer` 日志并**丢弃整个缓冲**（不断连接）；
- `len` 不足 4 或不足 `4+len` 时继续等待；
- JSON 解析失败只跳过该帧（`invalid JSON frame, skipping`），不致命。

## 1.4 L2 协议：JSON-RPC 2.0 语义（A）

### 信封构造

```js
request  = { jsonrpc:"2.0", id, method, params: params ?? {} }
response = { jsonrpc:"2.0", id, result: result ?? {} }
error    = { jsonrpc:"2.0", id, error:{ code: Number|string, message } }
event    = { jsonrpc:"2.0", method: <topic>, params: payload }   // 无 id
```

错误码缺省 `-32000`（源码写作 `-32e3`）。`error.code` 允许字符串（旧版字符串码不参与重试，见 §1.7）。

### 归一化（容忍两种形状）

宿主可能返回简化形状，客户端有 `parseMessage` 兼容层：

| 输入形状 | 归一化为 |
| --- | --- |
| `{kind:"request", payload:{id, method, params}}` | request |
| `{kind:"response", payload:{id, ok:false, code, error}}` | error（`ok:false` 即失败） |
| `{kind:"event", payload:{event, data}}` | event（`topic=event`, `payload=data`） |
| 裸 `{id, method, params}` | request |
| 裸 `{id, result}` / `{id, error}` | response |
| 裸 `{method, params}`（无 id） | event |

响应体若以 `@json:` 开头则直接取后缀解析；若含 SSE 形状（`event:` / `data:` / `:` 前缀或换行分隔）
则按 SSE 分帧后再逐条 `JSON.parse`。

### 握手（A）

客户端（`miclaw-desktop-main`）连上后立即发：

```json
{"jsonrpc":"2.0","id":"<uuid>","method":"system.handshake",
 "params":{"protocolVersion":"1.0.0","clientName":"miclaw-desktop-main",
           "clientVersion":"<serverVersion>","capabilities":["binary-channel"]}}
```

服务端行为（`InterconnectServer.handleMessage`，`main.js` offset ≈ 65 869）：

1. 读出 `protocolVersion` / `clientName` / `clientVersion`，版本不一致只 `warn` 不拒绝；
2. **会话键是 `clientName`，不是连接 id** —— 同名重连会踢掉旧会话（`kicking existing session ... (reconnect)`）；
3. `reservedClientIds` 里的名字若已被握手的会话占用，新连接收到
   `{"code":-32600,"message":"Reserved client ID in use"}` 后**被销毁**（防会话劫持）；
4. 握手成功回复 `{protocolVersion, ...}`，服务端超时 `timeoutMs` 默认 **30 000 ms**；
5. 客户端握手超时时间独立配置（`handshakeTimeoutMs`），超时抛 `Handshake timed out`。

`capabilities:["binary-channel"]` 表示支持二进制通道（大文件/画面走独立通道，本册不展开）。

### 超时与心跳（A）

`protocol.ts` 的常量表：

| 常量 | 值 | 语义 |
| --- | ---: | --- |
| `QUERY_MS` | 15 000 | 只读查询 |
| `COMMAND_MS` | 30 000 | 写操作 / 命令 |
| `TASK_START_MS` | 60 000 | 长任务启动 |
| `HELLO_MS` | 10 000 | `interconnect.hello` |
| `PING_MS` | 5 000 | `interconnect.ping` |
| `HEARTBEAT_INTERVAL_MS` | 15 000 | 心跳间隔 |
| `IDLE_DEAD_MS` | 300 000（`5*6e4`） | 5 分钟无消息判定连接已死 |

重连：指数退避，由 `reconnectMaxRetries` / `reconnectMaxDurationMs` 控制；
服务停止时把所有在途请求以 `Bridge stopped` 拒绝，连接断开时以 `Connection closed` 拒绝。

## 1.5 方法表（50 个，A）

来源：`packages/interconnect-contract/src/methods.ts` 的常量表 `xe`，
`Kind` 来自同目录 `METHOD_KINDS`（`query` / `command` / `task`），决定 §1.4 的超时档。

### 会话与账户（9）

| 方法 | Kind | 说明 |
| --- | --- | --- |
| `interconnect.hello` | query | 版本 / 能力协商（10 s） |
| `interconnect.ping` | query | 心跳（5 s） |
| `interconnect.getPlatformStatus` | query | 宿主与平台状态（host 版本、system 状态） |
| `interconnect.getAccountStatus` | query | 登录态 |
| `interconnect.syncAccount` | command | 与 MiService 同步账号 |
| `interconnect.login` | command | 拉起登录 |
| `interconnect.logout` | command | 登出 |
| `interconnect.acceptPrivacyConsent` | command | 隐私授权 |
| `interconnect.withdrawPrivacyConsent` | command | 撤回授权 |

### 设备目录（7）

| 方法 | Kind | 说明 |
| --- | --- | --- |
| `interconnect.listDevices` | query | 设备列表 |
| `interconnect.switchDevice` | command | 切换当前设备 |
| `interconnect.removeDevice` | command | 移除设备 |
| `interconnect.requestAddDeviceQr` | command | 发起扫码添加（五态事件时序见 §1.6） |
| `interconnect.cancelAddDeviceQr` | command | 取消扫码 |
| `interconnect.ringDevice` | command | 响铃找设备 |
| `interconnect.stopRing` | command | 停止响铃 |

### 文件传输（9）

| 方法 | Kind | 说明 |
| --- | --- | --- |
| `interconnect.refreshFileTransferDiscovery` | command | 刷新发现。据 [../micontinuity/02-protocol.md](../micontinuity/02-protocol.md) 实测，原生宿主对该方法返回 `-32601`（B 级），实际靠事件推送 |
| `interconnect.openFileTransfer` | command | 打开互传面板 |
| `interconnect.sendFileTransfer` | command | 发起发送（`deviceId` 为 hex 串） |
| `interconnect.sendFileListConfirmed` | command | 文件清单确认后继续 |
| `interconnect.cancelFileTransfer` | command | 取消发送 |
| `interconnect.getFileTransferStatus` | query | 传输状态 |
| `interconnect.respondToTransfer` | command | 接收方应答（`accept` 字段） |
| `interconnect.respondToHotspotConfirm` | command | 热点直连确认 |
| `interconnect.cancelReceiveTransfer` | command | 取消接收 |

### 共享桌面 / 屏幕扩展（7）

| 方法 | Kind | 说明 |
| --- | --- | --- |
| `interconnect.openSharedDesktop` | command | 打开妙享桌面 |
| `interconnect.activateSharedDesktop` | command | 激活已有窗口 |
| `interconnect.disconnectSharedDesktop` | command | 断开 |
| `interconnect.getSharedDesktopStatus` | query | 状态（含 `deviceId`/`windowId`/`status`） |
| `interconnect.getSharedDesktopFocus` | query | 焦点态 |
| `interconnect.sendNavigationCommand` | command | 返回键 / 导航指令 |
| `interconnect.updateScreenExtensionSidebarPosition` | command | 屏幕扩展侧栏位置（**能力已于 2026-11-04 移出实现范围**：依赖驱动、存在电脑崩溃风险；方法名仅作协议记录） |

### 应用接力（4）

| 方法 | Kind | 说明 |
| --- | --- | --- |
| `interconnect.getRecentApps` | query | 最近应用 |
| `interconnect.checkAppIsValid` | query | 校验可接力性 |
| `interconnect.openRecentApp` | command | 打开接力应用 |
| `interconnect.disconnectRecentApp` | command | 断开接力 |

### 网络与热点（5）

| 方法 | Kind | 说明 |
| --- | --- | --- |
| `interconnect.getNetworkStatus` | query | 网络状态 |
| `interconnect.requestHotspot` | command | 请求热点直连 |
| `interconnect.disconnectHotspot` | command | 断开热点 |
| `interconnect.enableHotspotAutoConnect` | command | 自动连热点开关 |
| `interconnect.getHotspotAutoConnectEligibility` | query | 是否具备自动连资格 |

### 设置与环境（7）

| 方法 | Kind | 说明 |
| --- | --- | --- |
| `interconnect.getFeatureSettings` | query | 读功能设置 |
| `interconnect.setFeatureSetting` | command | 写单个功能设置 |
| `interconnect.checkEnv` | query | 环境检测 |
| `interconnect.requestLocationPermission` | command | 请求定位权限（Win 侧用于 WLAN 扫描） |
| `interconnect.getLocationAuthorizationStatus` | query | 定位授权状态 |
| `interconnect.getPrivateNetworkStatus` | query | 专用网络（防火墙）状态 |
| `interconnect.openNativePanel` | command | 打开原生面板（电脑管家侧 UI） |

### 长任务（2）

| 方法 | Kind | 说明 |
| --- | --- | --- |
| `interconnect.checkUpdate` | task | 检查更新（60 s 档） |
| `interconnect.submitFeedback` | task | 提交反馈（60 s 档） |

### 契约表外的方法（B）

以下方法在 bundle 里有字面量与 IPC 通道，但**不在 `xe` 契约表**里，属运行时/内部方法：

| 名称 | 证据 |
| --- | --- |
| `interconnect.listFileTransferDevices` | `interconnect:listFileTransferDevices` IPC + 字面量；`listInterconnectDevices()` 在 file-artifacts 桥里调用 |
| `interconnect.click` | 字面量命中，用途未定位（疑似埋点/UI 事件） |
| `interconnect.notifyAction` | 通知动作回调（与 `interconnect.notify.*` 事件配套） |

另有 3 个非 `interconnect` 前缀的契约方法：

| 方法 | 位置 | 说明 |
| --- | --- | --- |
| `system.getRemoteScreenAccessStatus` | `methods.ts` 的 `cMe` 表 | 远端屏幕访问授权状态 |
| `system.registerCameraExtension` | 字面量 | 注册虚拟摄像头扩展 |
| `continuity.setMitalkId` | `continuity.ts` 的 `dMe` 表 | 写入 MiTalk 设备 id（A2A 侧） |

## 1.6 事件表（31 个，A）

来源：`packages/interconnect-contract/src/events.ts` 的 `_t` 表。事件以无 `id` 的
JSON-RPC notification 下发（`{jsonrpc, method:<topic>, params}`）。

### 设备与连接（4）

| 事件 | 载荷要点 |
| --- | --- |
| `interconnect.deviceListChanged` | 设备列表全量快照 |
| `interconnect.fileTransferDeviceListChanged` | 互传可用设备列表（与上者分开） |
| `interconnect.cachedDeviceSnapshotChanged` | 本地缓存快照变化（冷启动即渲染） |
| `interconnect.connectionChanged` | 宿主连接态 |

### 账户与设置（2）

| 事件 | 载荷要点 |
| --- | --- |
| `interconnect.accountChanged` | 登录态、账号信息 |
| `interconnect.settingsChanged` | 设置项变更 |

### 传输（4）

| 事件 | 载荷要点 |
| --- | --- |
| `interconnect.transferProgress` | `operationId`、进度、速率、文件名 |
| `interconnect.transferArrived` | 有设备请求接收 |
| `interconnect.transferHotspotConfirmRequired` | 需用户确认热点直连 |
| `interconnect.transferHotspotConnectResult` | 热点连接结果 |

### 共享桌面与扩展（3）

| 事件 | 载荷要点 |
| --- | --- |
| `interconnect.sharedDesktopStatus` | `{status, deviceId, windowId, error?}`，`status` 取值见下 |
| `interconnect.subScreenLoadingChanged` | 副屏加载态 |
| `interconnect.padExtensionStatusChanged` | 平板扩展态 |

`sharedDesktopStatus.status` 的合法值集合（`mMe` 正则 + 归一化函数 `gMe`/`lpr`）：
`idle` / `connecting` / `connected` / `disconnected` / `failed` / `rejected` 等；
非法载荷统一归一为 `{status:"failed", error:"invalid shared desktop status payload ..."}`。
失败原因进一步归类（`cpr`）：`rpc_rejected`、`privacy_withdrawn`、`native_unavailable`、
`invalid_payload`、`rpc_timeout`、`unknown`。

### 应用接力（1）

| 事件 |
| --- |
| `interconnect.recentAppsChanged` |

### 网络与权限（4）

| 事件 | 载荷要点 |
| --- | --- |
| `interconnect.networkChanged` | 网络类型 / 连通性 |
| `interconnect.hotspotPhaseChanged` | 热点协商阶段 |
| `interconnect.hotspotAutoConnected` | 自动连热点成功 |
| `interconnect.permissionRequired` | 需授权（定位 / 蓝牙 / 防火墙） |

### 诊断与态标（3）

| 事件 | 载荷要点 |
| --- | --- |
| `interconnect.nativeError` | 原生侧错误透传 |
| `interconnect.updateStatusChanged` | 更新进度 |
| `interconnect.ringStatusChanged` | 响铃态 |

### 扫码（1）

| 事件 | 载荷要点 |
| --- | --- |
| `interconnect.addDeviceQrStatusChanged` | 扫码五态：生成 → 等待 → 已扫 → 确认 → 完成/失败 |

### 通知（3）

| 事件 | 载荷要点 |
| --- | --- |
| `interconnect.notify.show` | 系统通知（互传完成、验证码等） |
| `interconnect.notify.progress` | 通知内进度条 |
| `interconnect.notify.close` | 关闭通知 |

### 埋点（5）

| 事件 |
| --- |
| `interconnect.analytics.mirrorConnectSuccess` |
| `interconnect.analytics.mirrorConnectFail` |
| `interconnect.analytics.transferConnectResult` |
| `interconnect.analytics.transferResult` |
| `interconnect.analytics.deviceAction` |

> 按 `AGENTS.md` §1，埋点（`onetrack` / `trackEvent`）属「不实现」项；此处只记录协议形状，
> 实现侧收到这些事件直接丢弃即可。

### 非 `interconnect` 前缀事件（3）

| 事件 | 说明 |
| --- | --- |
| `system.remoteScreenAccessDisabled` | 远端屏幕访问被系统禁用 |
| `continuity.event.service_presence` | 服务在线态（A2A / MiTalk 侧） |
| `interconnect.sendFileListConfirmed` | 既在方法表也在事件表（双向语义：请求确认 / 通知已确认） |

## 1.7 错误码（12 个，A）

`packages/interconnect-contract/src/errors.ts` 的 `on` 表与 `pMe` 可重试集合：

| 错误码 | 可重试 | 语义 |
| --- | :---: | --- |
| `NATIVE_HOST_NOT_FOUND` | ❌ | 宿主二进制 / 管道不存在（`ENOENT`、`ECONNREFUSED`） |
| `NATIVE_HOST_NOT_READY` | ✅ | 宿主在线但未就绪（`ACCOUNT_NOT_READY:native-unavailable`） |
| `NATIVE_RPC_TIMEOUT` | ✅ | 调用超时（消息含 `timed out`） |
| `NATIVE_RPC_DISCONNECTED` | ✅ | 连接断开（`Connection closed` / `Bridge stopped` / `handshake not complete`） |
| `UNSUPPORTED_PLATFORM` | ❌ | 平台不支持 |
| `ACCOUNT_REQUIRED` | ✅ | 未登录（`ACCOUNT_NOT_READY:*`） |
| `PERMISSION_REQUIRED` | ✅ | 缺权限 |
| `DEVICE_NOT_FOUND` | ❌ | 设备不存在 |
| `FEATURE_NOT_SUPPORTED` | ❌ | 功能不支持 |
| `NATIVE_OPERATION_FAILED` | ✅ | 兜底 |
| `PROTOCOL_VERSION_MISMATCH` | ❌ | 协议版本不匹配 |
| `INVALID_PARAMS` | ❌ | 参数非法 |

异常文本 → 错误码的映射规则（`spr`）：

```
[CODE] ...                  → 取中括号内的 CODE（必须在 on 表里）
ACCOUNT_NOT_READY:native-unavailable → NATIVE_HOST_NOT_READY
ACCOUNT_NOT_READY:<其他>     → ACCOUNT_REQUIRED
含 "timed out"               → NATIVE_RPC_TIMEOUT
含 "Connection closed" /
   "Bridge stopped" /
   "Server stopped" /
   "disconnected" /
   "handshake not complete"  → NATIVE_RPC_DISCONNECTED
含 "ENOENT" / "ECONNREFUSED" → NATIVE_HOST_NOT_FOUND
其余                          → NATIVE_OPERATION_FAILED
```

错误对象形状：`{ code, message, recoverable:boolean, data?, details? }`，
`data` 为对象时同时挂到 `details`。

## 1.8 旁路：MiService 登录态通道（A）

`src/main/libs/xiaomi/miservice-pipe.ts`，**与主协议无关的独立管道**，但互联的登录态由它广播。

| 项 | 值 |
| --- | --- |
| 管道 | `\\.\pipe\B582BD8E-707D-4B6A-A7DF-15819DB2C13C`（**固定 GUID，不带用户隔离**） |
| 编码 | **Protobuf**（不是 JSON） |
| 帧头 | 4 字节全零前缀 + protobuf body（`Buffer.from([0,0,0,0])`） |
| 消息类型 | `3` = login_req，`11` = logout_req |
| 请求体 | `field 1 (varint) = 44`（appId 常量 `RTe`）、`field 2 (varint) = 1` |
| 响应 | `field 4` = login_rsp（内嵌 `{field1: appId, field2: result}`）、`field 12` = logout_rsp |
| 重连 | 5 000 ms 固定间隔，`reconnectAttempts < 3` 才打日志 |
| 状态回调 | `0` 断开 / `1` 已连接 |

- `result === 0` 才回调 `onLoginNotify`；登出回调带 `appId`；
- 日志：`[MiServicePipe] Received login_rsp` / `Sent login_req to MiService`。

**实现提示**：这条通道只用于把「小米账号已登录」告知 MiService，鉴权本身仍走
`MiHome.Core` 的 OAuth 链；不实现也不影响互联主流程（HC 侧 `login`/`logout` 方法可替代）。

## 1.9 渲染层 IPC 面（A）

`ipcMain.handle/on` 与 `ipcRenderer.invoke/send` 的第一参数统计：**489 条通道**，
其中与互联直接相关的 **140 条**（`interconnect:*` 约 60 条 + 窗口/文件记录/账号/传输窗口）。

`interconnect:*` 通道（渲染层 → 主进程）：

```
interconnect:isReady                        interconnect:getNativeRuntimeStatus
interconnect:isFeatureDisabled              interconnect:isXiaomiPcManagerInstalled
interconnect:getCachedDeviceSnapshot        interconnect:getPlatformStatus
interconnect:getAccountStatus               interconnect:listDevices
interconnect:listFileTransferDevices        interconnect:refreshFileTransferDiscovery
interconnect:getRecentApps                  interconnect:getFeatureSettings
interconnect:getNetworkStatus               interconnect:login
interconnect:logout                         interconnect:switchDevice
interconnect:removeDevice                   interconnect:removeCachedDevice
interconnect:requestAddDeviceQr             interconnect:cancelAddDeviceQr
interconnect:requestLocationPermission      interconnect:getPrivateNetworkStatus
interconnect:getLocationAuthorizationStatus interconnect:openFileTransfer
interconnect:sendFileTransfer               interconnect:sendFileListConfirmed
interconnect:cancelFileTransfer             interconnect:getFileTransferStatus
interconnect:respondToTransfer              interconnect:respondToHotspotConfirm
interconnect:cancelReceiveTransfer          interconnect:cancelTransfer
interconnect:openSharedDesktop              interconnect:activateSharedDesktop
interconnect:disconnectSharedDesktop        interconnect:getSharedDesktopFocus
interconnect:checkAppIsValid                interconnect:openRecentApp
interconnect:disconnectRecentApp            interconnect:setFeatureSetting
interconnect:forceSetFeatureSetting         interconnect:updateScreenExtensionSidebarPosition
interconnect:resetScreenExtensionSidebarPosition  interconnect:sendNavigationCommand
interconnect:requestHotspot                 interconnect:disconnectHotspot
interconnect:enableHotspotAutoConnect       interconnect:getHotspotAutoConnectEligibility
interconnect:openNativePanel                interconnect:ringDevice
interconnect:stopRing                       interconnect:checkUpdate
interconnect:submitFeedback                 interconnect:setPermissionModalVisible
interconnect:eventListenersReady            interconnect:emitFileTransferMock
```

注意两条渲染层独有通道：

| 通道 | 作用 |
| --- | --- |
| `interconnect:removeCachedDevice` | 只删本地缓存快照，不通知原生 |
| `interconnect:forceSetFeatureSetting` | 跳过校验直写设置（用于迁移/修复） |
| `interconnect:emitFileTransferMock` | **生产包里也保留的**传输事件注入口，用于 UI 自测 |

其余互联相关 IPC 分组：

| 组 | 通道数 | 代表 |
| --- | ---: | --- |
| 窗口控制 | 16 | `window-minimize`、`window:setAlwaysOnTop`、`window:resize:start/update/end`、`window:setAlwaysShowTransferNotifications` |
| 文件记录 | 21 | `fileRecords:list/get/sendToDevice/saveToLocal/downloadCloudFile/cleanupExpired/...` |
| 账号登录 | 16 | `account:nativeLogin:qr:create/poll/cancel`、`account:nativeLogin:sms:send/login`、`accountLoginWindow:*` |
| 文件下载 | 9 | `file:requestDownload`、`file:batchSave`、`file:cancelDownload`、`file:batchProgress` |
| 传输窗口 | 6 | `fileTransferSend:open/close/ready/payload`、`fileInfoWindow:*` |
| 其他 | 12 | `network:status-change`、`fileTransfer:notify`、`fileTransferIconPopover:*` |

## 1.10 深链、端点与域名（A）

### 自定义 scheme

| scheme | 路由 |
| --- | --- |
| `miclaw://` | 主入口；`miclaw:///`、`miclaw://transfer`、`miclaw://focus-window`、`miclaw://notification-action`、`miclaw://super-xiaoai`、`miclaw://open-fusion-desktop` |
| `hyperConnect://` | 应用 id 常量 `com.xiaomi.hyperConnect`（旧 scheme，注册表/协议里仍留） |
| `micloud://` | `micloud://gallery/media/`、`micloud://note/attach/`（云侧，不属互联） |
| `app://` `rag://` `search://` `note://` `tool://` `tools://` | 内部页面路由 |

启动参数（命令行开关，`--miclaw-*`）：

```
--miclaw-launch  --miclaw-route  --miclaw-window  --miclaw-url
--miclaw-file-transfer  --miclaw-target-device-id  --miclaw-target-device-name
--miclaw-message-id  --miclaw-session-id  --miclaw-product-flavor
```

### 互联相关服务端点

| 域名 | 用途（推断） | 级别 |
| --- | --- | --- |
| `https://g.interconnectapi.micloud.xiaomi.net` | 互联网关（设备发现 / 中继） | C |
| `https://api.device.xiaomi.net` | 设备云 API | C |
| `https://api.miclaw.xiaomi.net` | miclaw 后端（`/miclaw/pc/agent-api`） | A（URL 常量） |
| `https://api.micloud.xiaomi.net`、`https://fileapi.micloud.xiaomi.net` | 云文件 | C |
| `https://sts.xiaomi.com` | STS 临时凭证 | B |
| `https://account.xiaomi.com`、`https://passport.xiaomi.com`、`https://api.account.xiaomi.com` | 账号 | A |
| `https://hyper-connect.cnbj2m.mi-fds.com` | HC 资源 CDN（更新包 / 图片） | B |
| `https://cdn.miclaw.xiaomi.com` | miclaw CDN | B |
| `https://relocationapi.micloud.xiaomi.net`、`https://cnbj1-micollector-gateway.api.xiaomi.net` | 定位 / 采集 | C |
| `https://privacy.mi.com`、`https://feedback.miui.com` | 隐私政策 / 反馈 | B |

### 应用标识

```
com.xiaomi.account.pc.miclaw     // 账号客户端 id（A）
com.xiaomi.hyperConnect          // 应用 id（A）
miclaw                           // scheme / 产品名（A）
```

## 1.11 已知缺口

| 缺口 | 影响 | 补法 |
| --- | --- | --- |
| 50 个方法的**参数 schema 未系统提取**（只确认了个别字段：`sendFileTransfer` 的 `deviceId` hex、`respondToTransfer` 的 `accept`） | 实现时要逐个试 | 在 `main.js` 里按方法名找调用点，读实参对象字面量；或运行期抓包 |
| 事件载荷字段同样未系统化 | 同上 | 同上 |
| `capabilities:["binary-channel"]` 的二进制通道协议完全未解 | 大文件/画面可能走它 | 需抓包；当前 `sendFileTransfer` 走 JSON 也能跑通 |
| MiService 的 appId `44` 语义、`result` 取值域未确认 | 低（旁路通道） | 抓登录态切换时的实际报文 |
| `interconnect.click` / `notifyAction` 用途未定位 | 低 | 全文搜调用点 |
| 渲染层 489 条 IPC 中非互联部分（micloud / agent / skills / 会议）未收录 | 无（不在产品线内） | 不需要 |
| 原生宿主 `MiPcContinuity.exe` 未反编译 | 宿主内部实现黑盒 | 见 [02-smartshare-native.md](02-smartshare-native.md)，同源能力在 `MiSmartShareDLL.dll` 上有导出面 |
