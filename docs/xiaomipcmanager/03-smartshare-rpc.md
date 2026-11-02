# 3. 互联 RPC 契约（小米电脑管家 6.0.0.39）

电脑管家的互联调用面有三层：

```
① Apache Thrift（TBinaryProtocol）over Windows 命名管道      ← 传输
② `InvokeJson(method, requestJson)` 两个字符串参数            ← Thrift 方法面（只有 3 个方法）
③ 内层 JSON 信封 {jsonrpc, method, params, id}                ← 业务方法面（smartshare.*）
```

即：**Thrift 只是"带类型的信封投递器"，真正的业务方法是 Thrift 参数里的那串 JSON**。
这条设计在宿主字符串里有直接证据：

> `[MiSmartShareHost] JSON-RPC request id={} thriftMethod={} rpcMethod={} params={}`
> —— 宿主自己就把 `thriftMethod`（固定 `"Invoke"`）和 `rpcMethod`（`smartshare.desktop.open` 之类）分开打印。

证据级别：契约结构 **A**（`_re/XiaomiPCManager/01-managed/` 下的 Thrift 生成代码与调用点），
方法名字面量 **A**（调用点）+ **B**（宿主二进制字符串，`_re/XiaomiPCManager/07-data/`）。

## 3.1 传输层参数

全部来自 `MiSmartShareHostRpcClient.cs` / `UiBusinessRpcClient.cs` / `CallbackBridge.cs` /
`UiBusinessCallbackServer.cs` / `ClientCommandServer.cs`（**A**）：

| 参数 | 值 |
| --- | --- |
| 端点 | `\\.\pipe\xpm2_mi_smart_share_host_thrift_v1`（**硬编码常量**，无用户名/会话隔离） |
| 传输实现 | 自定义 `AsyncNamedPipeTransport(pipeName, TConfiguration, 30000)` |
| 缓冲 | `TBufferedTransport(transport, 16384)`（16 KB） |
| 协议 | `TBinaryProtocol`（Thrift 0.24 托管版 `Thrift.dll`） |
| `TConfiguration` | `MaxMessageSize = 4194304`、`MaxFrameSize = 4194304`、`RecursionLimit = 64`（= 4 MiB / 递归 64） |
| 连接超时 | 30 000 ms（`WaitNamedPipe(..., 0)` 仅用于失败后探测管道是否存在） |
| 服务端模型 | 原生侧 `apache::thrift::TThreadedServer` + 命名管道服务（`MiSmartShareHost.exe` 字符串含 `thrift` 符号） |
| 客户端连接池 | `RpcConnectionPool`：`DefaultMaxSize = 4`（构造时 `Math.Clamp(1, 16)`），空闲连接 `ConcurrentBag` 复用，`IsHealthy` 失败即弃 |

> 与 HyperConnect 的根本差别：那边是**纯 JSON 帧**（`[uint32 BE len][UTF-8 JSON]`，16 MiB 上限，见
> [../hyperconnect/03-interconnect-rpc.md](../hyperconnect/03-interconnect-rpc.md) §3.1）。这边**多了一层 Thrift 二进制编解码**，
> 4 MiB 上限、16 KB 缓冲，且**没有 md5(用户名) 隔离**——同一台机器上任何本地进程都能连。

## 3.2 Thrift 服务表（IDL 还原）

`Mi.Pc.Thrift.*` 命名空间下共有 **4 个正向服务 + 3 个反向回调服务**（`ilspycmd` 反编译的生成代码，**A**）：

| 服务 | 管道 | 方法（Thrift 层） | 备注 |
| --- | --- | --- | --- |
| `UiBusiness` | `xpm2_mi_smart_share_host_thrift_v1`、`mi_pc_business_thrift`、`mi_pc_iot_thrift`（调用点） | `InvokeJson(method: string, requestJson: string) -> string`<br>`RegisterClientCallback(clientId, endpoint, subscriptionsJson)`<br>`UnregisterClientCallback(clientId)` | **互联的全部业务都走第一个方法** |
| `UiService` | `mi_pc_ui_service_thrift` | `LaunchHosts()` | 由 `XiaomiService.exe` 的 `HostProcessLauncher` 执行；无参数、无返回值 |
| `ClientCommand` | `xpm2_client_command_thrift_v1` | `Ping() -> string`<br>`Execute(command, requestJson, requestId) -> string`<br>`GetState(scope) -> string`<br>`RegisterCallback(clientId, endpoint, callbackToken)`<br>`UnregisterCallback(clientId)` | 本机 CLI/右键菜单入口 |
| `MiSmartShareClientCallback`（反向） | `xpm2_mi_smart_share_callback_thrift_pcm2_<pid>_<nonce>` | `OnJsonEvent(eventJson)` | 互联事件推送 |
| `UiBusinessClientCallback`（反向） | `mi_pc_ui_business_callback_thrift_<pid>_<nonce>` | `OnJsonEvent(eventJson)` | 业务事件推送（**带 token 校验**） |
| `ClientCommandCallback`（反向） | 由调用方提供 endpoint | `OnJsonEvent(eventJson)` | CLI 命令的回执推送 |

`UiService` 的 `LaunchHosts` 是**"打开互联"的唯一入口**：主程序启动时连 `mi_pc_ui_service_thrift`
（`App.xaml.cs:507` 的 `new UiServiceRpcClient()`），由服务进程拉起 `MiSmartShareHost.exe` / `XiaomiHost.exe` / `XiaomiPcHost.exe`。
`UiServiceRpcClient` 的参数更小：帧上限 **64 KB**、超时 **3 s**（**A**）。

## 3.3 正向调用：客户端 → `MiSmartShareHost.exe`

```csharp
// MiSmartShareHostRpcClient.cs（节选）
return InvokeWithRetry(() => client.InvokeJson(method, requestJson, CancellationToken.None)...);
public string Invoke(JsonRpcRequest request) => InvokeJson("Invoke", request.ToJsonString());
```

实际发出的报文（**A**：`JsonRpcRequest.ToJsonString()`）：

```jsonc
// Thrift 层
InvokeJson(method: "Invoke", requestJson: "<下面这段 JSON>")

// requestJson（业务层）
{ "jsonrpc": "2.0", "method": "smartshare.desktop.open", "params": {...}, "id": 1 }
```

响应（**A**：`ExtractJsonRpcResultText`）：

```jsonc
{ "jsonrpc": "2.0", "id": 1, "result": { "ok": true, ... } }      // 取值：result
{ "jsonrpc": "2.0", "id": 1, "error": { "code": -1, "data": ..., "message": "..." } }  // 取值：错误对象
```

`SmartShareProtocol.ParseOkResult` 的成功判定是**宽松的**（**A**）：`error` 非空 → 失败；
顶层或 `result` 里的 `code != 0` → 失败；`ok == false` → 失败；其余视为成功。也就是说
**不同方法返回 `{ok:true}` / `{code:0}` / 空对象 都能算成功**，重写时不能只认一种。

## 3.4 反向回调：两个"客户端当服务器"的管道

互联事件不是"轮询"也不是"共享会话"，而是**主程序自己开命名管道当服务端，宿主反向连上来推事件**（**A**）。

```
主程序                              宿主 MiSmartShareHost.exe
  │ AsyncNamedPipeServerTransport(Endpoint, OnlyLocalClients, 16 实例)  ← 侦听
  │
  ├─ smartshare.callback.register { clientId, protocol:"thrift",
  │                                 endpoint, subscriptions:[...] } ──────► 记住 endpoint
  │                                                                          │
  │   MiSmartShareClientCallback.OnJsonEvent(eventJson) ◄───────────────────┘ 反向 Thrift 调用
```

| 项 | `CallbackBridge`（`smartshare.*`） | `UiBusinessCallbackServer`（`mi_pc_business_thrift`） |
| --- | --- | --- |
| 管道名 | `xpm2_mi_smart_share_callback_thrift_pcm2_{pid}_{nonce}` | `mi_pc_ui_business_callback_thrift_{pid}_{nonce}` |
| `nonce` | `RandomNumberGenerator.GetHexString(16)` → **16 位十六进制**（该 API 参数是字符数，8 字节熵；2026-11-01 实现期修正，原文「32 hex」为推测） | 同左 |
| 实例数 | 16 | 16 |
| 安全 | `NamedPipeServerFlags.OnlyLocalClients` | 同左 **+** `callbackToken` 校验 |
| 注册参数 | `{clientId, protocol:"thrift", endpoint, subscriptions[]}` → `smartshare.callback.register` | `RegisterClientCallback(clientId, endpoint, subscriptionsJson)`，`subscriptionsJson = {subscriptions[], callbackToken}` |
| 校验方式 | 无（谁连上都行，但名字带随机 nonce） | `eventJson.callbackToken` 必须等于注册值，否则丢弃并打印 `Business callback dropped: token mismatch` |
| 事件负载 | `{ "method": "smartshare.xxx.event.yyy", "params": {...} }` | `{ "callbackToken": "...", "method": "...", "response": {...} }` |
| 注册重试 | 3 次，间隔 `CallbackRegistrationRetryDelay`（实现里是秒级） | 单次 |
| clientId | `XiaomiPCManager2-{pid}` | 同 |

> 注意两个桥的**上限都是 4 MiB / 递归 64 / BinaryProtocol**，和正向一致。
> `CallbackBridge` 的终结器里还调了 `Stop()`（`~CallbackBridge()`），说明作者原本担心托管侧忘记关闭。

## 3.5 方法面：273 个 `smartshare.*` / 36 个功能域

统计口径（两个都给出，避免误读）：

| 口径 | 数量 | 来源 |
| --- | ---: | --- |
| **宿主侧**（`MiSmartShareHost.exe` 内可识别的 `smartshare.*` 字符串，去重/清洗后） | **273** | `07-data/pcmanager-smartshare-methods-clean.txt` |
| 宿主侧原始命中（未清洗） | 325 | `07-data/pcmanager-smartshare-methods.txt` |
| **客户端侧**（托管代码里写死的 `smartshare.*` 字面量，去重） | **191** | `07-data/pcmanager-rpc-methods.csv`（225 行含事件名/非 smartshare 方法） |
| 客户端调用点分布 | `SmartShareService.cs` 149、`ClientCommandDispatcher.cs` 20、`WebViewService.cs` 6、`DistributedFileProtocol.cs` 5、其余 5 个文件各 ≤3 | 同上 |

→ **宿主比客户端多出 80 多个方法**：这些是宿主自己内部调用的（或被其它模块/子进程调用的），
托管侧没有对应调用点。做"能力清单"时应以宿主侧 273 为准。

按域计数（`07-data/smartshare-domains.csv`，前 16 位）：

| 域 | 方法数 | 代表方法 |
| --- | ---: | --- |
| `padshare` | 35 | `padshare.coop.setMonitorPosition`、`padshare.share.start`、`padshare.dragdrop.isUsingV20`、`padshare.mouseTrigger.confirmShare` |
| `desktop` | 27 | `desktop.open/close`、`desktop.getShortcutKey`、`desktop.clearTaskbar`、`desktop.isLyraDevice`、`desktop.setTrackParameter` |
| `relayBox` | 25 | `relayBox.clipboardSync.*`（21 个）、`relayBox.openSmartClipBoard`、`relayBox.openUrl` |
| `earphone` | 22 | `earphone.devices.connect/enableTws/reloadAllPods`、`earphone.info.setReduceNoiseMode` |
| `midrop` | 19 | `midrop.createSendTask`、`midrop.receiveTask`、`midrop.task.progress.get`、`midrop.switchDeviceDiscoveryStatus` |
| `handoff` | 15 | `handoff.downloadApp`、`handoff.openSubMirror`、`handoff.isWpsProcessing`、`handoff.tryCloseTaskbarApp` |
| `telephoneCooperation` | 12 | `answer/hangup/reject/silence/transfer/callState` |
| `miracast` | 12 | `start/stop/cancel/switchMode/inputVerifyCode/updateDriver/getWindowList` |
| `netcollab` | 9 | `connect/connectWithMode/disconnect/setAutoConnectCar/getPendingConnect` |
| `system` | 8 | `shutdown`、`getPcModel`、`display.getSettings/setResolution/setScale`、`windowVisibilityChange`、`disableMiContRuntime` |
| `featureSettings` | 7 | `getAll/getFeature/setFeature/getGlobal/setGlobal/getSetting`、`getEarphoneQuickConnectEntryVisibility` |
| `update` | 6 | `checkUpdateInfo`、`requestPackege`、`installPackege`、`setAutoDownloadEnabled` |
| `connection` | 6 | `connectDevice/disconnectDevice/cancelConnect/getDeviceList/switchDeviceInfo/switchDeviceList` |
| `shareSearch` | 5 | `open/init/getShortcutKey/updateShortcutKey/checkShortcut` |
| `distributedFile` | 5 | `server.init/enable`、`miTrust.startAccessAuthentication`、`distFile.toastResponse` |
| `nfcShare` | 5 | `receiveTouchFiles/rejectTouchFiles/activeWindow/getTouchMonitorEnabled/ignoreUsage` |
| 其余 20 域 | 51 | `devicepin`(5)、`appSetting`(5)、`miAccount`(4)、`power`(4)、`cameraCooperation`(4)、`debug`(4)、`lifecycle`(3)、`trayControl`(3)、`onetrack`(3)、`callback`(3)、`deviceRing`(3)、… |

完整清单见 `07-data/pcmanager-smartshare-methods-clean.txt`（一行一个，可直接 diff 到 HyperConnect 的
`07-data/hyperconnect-interconnect-names.txt`，后者只有 **45** 个 `interconnect.*` 名称 → 比例约 **6:1**）。

### 3.5.1 少数方法带"非规范"形态（原文如此，不要"修好"）

清洗前的原始字符串里有几处**粘连/截断**，属于宿主的真实字面量（**B**）：

```
smartshare.appSetting.setShowNotsmartshare.appManager.openApp     ← 两条方法名粘在一起
smartshare.devicepin.getPinnedDeepin.setDevicePismartshare.devicepin.getPinnedDevices  ← 三条粘连
smartshare.miracast.resolveMiDroast.getWindowLisloginWay          ← 三条粘连
smartshare.padshare.share.takeOvS                                 ← 截断
smartshare.padshare.dragdrop.cancelV10 / cancelV20                ← 版本化后缀
smartshare.padshare.share.takeOver / coop.takeOver                ← 两个 takeOver 域
```

含义：**这 273 个名字里有少量是字符串表拼接产生的噪声**，实际可用方法数略少（估计 265～270）。
做协议实现时应以**客户端调用点**（191 个，语义明确）为准，宿主侧清单用于补全未知方法。

## 3.6 事件面

订阅是**通配前缀**，注册时一次性提交 31 条（**A**，`SmartShareService.cs:3279`）：

```jsonc
["smartshare.debug.*","smartshare.debug.event.*","smartshare.appSetting.event.*",
 "smartshare.audioShare.event.*","smartshare.common.event.*","smartshare.connection.event.*",
 "smartshare.deviceCenter.event.*","smartshare.devicepin.event.*","smartshare.cameraCooperation.event.*",
 "smartshare.desktop.event.*","smartshare.deviceInfo.event.*","smartshare.deviceRing.event.*",
 "smartshare.distributedFile.event.*","smartshare.earphone.event.*","smartshare.firewall.event.*",
 "smartshare.handoff.event.*","smartshare.hwRadio.event.*","smartshare.lowPowerNotification.event.*",
 "smartshare.midrop.event.*","smartshare.miAccount.event.*","smartshare.miracast.event.*",
 "smartshare.netcollab.event.*","smartshare.nfcShare.event.*","smartshare.padshare.event.*",
 "smartshare.power.event.*","smartshare.relayBox.event.*","smartshare.serviceChecker.event.*",
 "register_smart_share_service_error","smartshare.telephoneCooperation.event.*",
 "smartshare.trayControl.event.*","smartshare.update.event.*"]
```

命名规律：**方法域 + `.event.` + 事件名**（`smartshare.connection.event.devicesChanged`），
只有 `register_smart_share_service_error` 是例外（服务级错误，无前缀族）。
客户端 `OnCallbackEvent` 按前缀分派：`.connection.event.` → `HandleConnectionEvent`、
`.deviceCenter.event.` → `HandleDeviceCenterEvent`，其余走 `switch(text)` 精确匹配
（`devicepin.event.pinnedDevicesChanged`、`clipboardSync.*`、`lowPowerNotification.*`、`miracast.*` …）。

客户端侧出现的事件名字面量（`pcmanager-rpc-methods.csv` 里带 `.event.` 的 33 个 + 几处非 `smartshare.` 前缀的
`clipboardSync.*` / `cameraCooperation.event.*` / `handoff.*ProgressWindow` / `iot.evt.*`）说明
**同一套事件也经 `mi_pc_business_thrift` 转发给 WebView 层**。

**负载字段（A 级，2026-11-01 抽取）**：`08-static/event-fields.csv` 逐事件列出字段读取点，
共 **157 个事件 / 20 个事件族**，其中 **69 个**能在事件所属代码块里找到 `Read*(parameters,"key")`
或 `TryGetProperty("key")`；其余 **88 个**是不带负载的信号事件（`closeAllMsg`、`showClipboardWindow` …）
或把 payload 原样转发给子服务（`cameraCooperation.*` → `CameraBallService`）。
字段命名的两个坑：① 同一族内大小写混用（`message`/`isPad` 而非 `Message`/`IsPad`）；
② 剪贴板独立进程用的是 **snake_case**（`device_id`/`error_type`），与主程序 camelCase 不同套。
逐项判定见 [09](09-v5-v6-v7-execution-report.md) §9.3.1。

## 3.7 第二个 RPC 面：`mi_pc_business_thrift`（非 `smartshare` 方法）

同一套 `UiBusiness` Thrift 服务，挂在 `XiaomiHost.exe` 上，主程序用 `new UiBusinessRpcClient("mi_pc_business_thrift")`
（调用点见 `App.xaml.cs:791`、`WebViewService.cs:291`、`AccountService.cs`、`ControlCenterBusinessRpcService.cs:57`、
`PerformanceModeService.cs:264`、`NoiseSuppressionRpcService.cs` 等）。这里 `InvokeJson` 的第一个参数**是真正的业务方法名**，
不是 `"Invoke"`：

| 方法名（字面量） | 调用方 | 用途 |
| --- | --- | --- |
| `privacy.set_tracking` | `SmartShareService.SetEnableTrackAsync` | 与 `smartshare.onetrack.setEnableTrack` **双写**（本地埋点 + 服务端埋点） |
| `iot.get.module.enable` / `iot.get.module.bind` / `iot.get.module.wifi.status` | `IotService.cs` / `JsMethodDefine.cs` | IoT 模块开关/绑定/Wi-Fi 状态 |
| `iot.evt.bind` / `iot.evt.connected` / `iot.evt.unbind` | `WebViewService.cs` | IoT 事件桥 |
| `system.resume` | （托管侧） | 系统唤醒通知 |
| `clipboard.switch`、`clipboardSync.*`、`cameraCooperation.event.*`、`handoff.*`、`audioShare.closeAudioMsg` | 事件推送（宿主 → 主程序） | 经反向回调 `UiBusinessClientCallback` |

> 这些方法名在 `MiSmartShareHost.exe` 的字符串里**找不到** —— 它们属于 `XiaomiHost.exe`（`UiBusinessProcessor`）。
> 两个宿主共用同一个 Thrift IDL、同一套 JSON 语义，**只是注册的方法表不同**。
>
> **2026-11-01 复核（A/B）**：用 `06-tools/scan_keywords.cs` 对 PC 全快照 555 个二进制扫管道名，
> **原生侧（ASCII 命中）**只有三处：`mi_pc_business_thrift` → `XiaomiHost.exe`（1）、
> `mi_pc_service_thrift` → `XiaomiHost.exe` + `XiaomiService.exe`（各 1）、
> `mi_pc_ui_service_thrift` → `XiaomiService.exe`（1）；托管侧另有 UTF-16 字面量
> （`XiaomiPCManager.dll` / `XiaomiClipboard.dll`，各 2 / 1 处，属客户端常量，不是服务端）。
> 三者与运行时实际存在的管道一一对应（见 [08](08-v1-v2-execution-report.md) §8.3.2 / R-9）。
> 同批扫描里 `mi_pc_iot_thrift` **零原生命中（只有上述两处托管字面量）**，故本节的 IoT 方法（`iot.*`）
> 全部走的是 `mi_pc_business_thrift`（`XiaomiHost.exe`），**不存在第四个 IoT 宿主**。
>
> **2026-11-01 运行时复核（A，`07-data/m1-smartshare-report.md` §3）**：用生产代码
> （`MiHome.Interconnect.SmartShare`）对在线 `mi_pc_business_thrift` 实测：
> `privacy.set_tracking` 返回 `{"code":-1,"message":"privacy caller denied"}`
> ——**方法确实存在且被分发**（区别于未实现方法的 `dispatch failed`），说明本节方法名成立，
> 并新增一条事实：宿主对该方法有调用方隐私/签名校验。
> 同批实测中 `system.resume` 返回 `dispatch failed`（XiaomiHost 侧未实现），本节把它列为
> 「托管侧系统唤醒通知」与实测不符，待完整版电脑管家环境复测。

## 3.8 第三个面：`xpmcli.exe` → `ClientCommand` → `smartshare.*`

外部进程（`xpmcli.exe`、右键菜单、快捷方式）通过 `xpm2_client_command_thrift_v1`
（**主程序当服务端**，`OnlyLocalClients`，8 个管道实例，4 MiB / 递归 64）调用：

```
xpmcli.exe ── Execute(command, requestJson, requestId) ──► ClientCommandServer
                                                              │
                                        ClientCommandDispatcher.HostMethodMap（38 条映射）
                                                              ▼
                                          SmartShareService.InvokeResultRawAsync(hostMethod, json)
                                                              │
                                                              ▼
                                              smartshare.*（Thrift 管道 → 宿主）
```

映射表（**A**，`ClientCommandDispatcher.cs:18`）**有 38 条**，其中 12 条是"别名"（新旧命名并存）：

| 外部命令（别名） | 映射到的宿主方法 |
| --- | --- |
| `smartshare.device-center.list` | `smartshare.deviceCenter.getDeviceList` |
| `smartshare.pinned.list` | `smartshare.devicepin.getPinnedDevices` |
| `smartshare.pinned.set` | `smartshare.devicepin.setDevicePinned` |
| `smartshare.netcollab.hotspot.start` / `.stop` | `netcollab.connectWithMode` / `netcollab.disconnect` |
| `smartshare.device-center.ring.start` / `.stop` | `deviceRing.startRingingDevice` / `stopRingingDevice` |
| `smartshare.settings.interconnect.remote-file-management.get` / `.set` | `appSetting.getRemoteFileManagement` / `setRemoteFileManagement` |
| `smartshare.settings.interconnect.notification-flow.get` / `.set` | `appSetting.getShowNotification` / `setShowNotification` |
| `smartshare.settings.interconnect.low-power-notification.get` / `.set` | 同上（低功耗通知复用同一对方法） |
| `smartshare.midrop.devices.list` / `.users.list` | `midrop.getCachedDeviceList` |
| `smartshare.midrop.send` | `midrop.createSendTask`（并顺带把 MiDrop 窗口置前） |
| `smartshare.midrop.task.cancel` / `.status.get` / `.progress.get` | `midrop.cancelTask` / `task.status.get` / `task.progress.get` |
| `smartshare.midrop.folder.open` | `midrop.downloadFileExplorer` |
| `smartshare.desktop.open` / `setTrackParameter` | 同名直通 |

响应契约（**A**）：

```jsonc
{ "ok": true,  "state": "completed", "requestId": "...", "command": "...", "result": {...} }
{ "ok": false, "state": "failed", "requestId": "...",
  "errorCode": "CLIENT_COMMAND_NOT_ALLOWED|CLIENT_REQUEST_INVALID_JSON|CLIENT_COMMAND_CANCELLED|CLIENT_COMMAND_FAILED",
  "message": "..." }
```

未命中映射表 → `CLIENT_COMMAND_NOT_ALLOWED`；`requestJson` 非 JSON → `CLIENT_REQUEST_INVALID_JSON`；
`GetState()` 一律回 `{"ok":true,"scope":...,"state":"not_implemented"}`（**这是真实实现，不是没反编译出来**）。
CLI 连接时若未连宿主，会先 `ConnectAsync(null, 15s)` 再执行。

### 3.8.1 CLI 可执行命令 = 21 条（实测，A 级）

`xpmcli.exe help` 自带**机器可读的命令目录与单命令 schema**（`命令 / 说明 / 宿主 / 方法 / 并发 / 参数 / 示例`），
2026-11-01 已逐条采集（工具与产物见 [09](09-v5-v6-v7-execution-report.md) §9.3.2）：

| 事实 | 数值 |
| --- | --- |
| 命令组 | 3（`interconnect` / `remote-control` / `meta`） |
| **可执行命令** | **21**（20 条 `smartshare.*` + `meta discover.commands`） |
| 映射到的 RPC 方法 | **19**（部分命令多对一，如 `hotspot.start` → `netcollab.connectWithMode`） |
| 参数字段（去重） | **13**，带 `必填/可选/默认` |
| 并发语义 | `readonly` 8 / `exclusive` 13 |
| 调用语法 | `xpmcli.exe <组> <分类> <命令>`，例 `xpmcli.exe smartshare midrop send` |

> 口径：§3.8 的 **38 条是"映射表行数"**（含 12 条新旧别名与内部转发），**不等于**命令行可执行命令数。
> 两者差集里的 17 条要么是别名，要么只经 `ClientCommandServer` 内部调用、不暴露给 CLI。
> `07-data/xpmcli-commands.csv` 为 21 行权威清单。

## 3.9 超时、重试与背压

| 参数 | 值 | 证据 |
| --- | --- | --- |
| 单次 RPC 超时 | **10 s**（`DefaultRpcTimeout`） | A（`SmartShareService.cs:24`） |
| 例外：`smartshare.system.disableMiContRuntime` | **35 s**（要等 runtime 真正卸载） | A（`:26`、`:3141`） |
| 连接失败退避 | **30 s**（`ConnectionFailureBackoff`），期间抛"处于退避期" | A（`:60`、`ThrowIfConnectionBackoffActive`） |
| 连接建立 | `ConnectWithRetryAsync(timeoutSeconds)`：`Ping`(`smartshare.debug.ping`) 每 500 ms 一轮，直到超时 | A（`:3162`） |
| 管道 open 超时 | 30 s（传输层） | A |
| 客户端重试 | `InvokeWithRetry(maxAttempts = 1)`（**默认不重试**），`IsRetriable = TTransportException / TException / IOException`；重试间隔 `min(100*i, 1000)` ms | A |
| 连接池 | 4 条（上限 16），`SemaphoreSlim` 限流；连接内 `_connLock` 串行使**同一连接一次只能跑一个请求** | A |
| 回调注册 | 3 次重试，失败抛 `SmartShare callback registration failed after retrying.` | A |
| 主程序启动就绪 | 回调桥 `WaitUntilReadyAsync` 超时 = `DefaultRpcTimeout`（10 s） | A |

> 关键设计差异：HyperConnect 的传输层**一条管道多路复用**（`id` 关联 pending，超时按 query/command/task 分级）；
> 电脑管家是**连接池 + 连接内串行**（Thrift 是有序请求/响应对，不能并发，所以必须开多条连接）。
> 这也是为什么它把 `MaxPoolSize` 写死 4 —— 超过 4 个并发请求就开始排队。

## 3.10 与 HyperConnect JSON-RPC 的逐项对照

| 维度 | 电脑管家 6.0.0.39 | HyperConnect 2.0.3.566 |
| --- | --- | --- |
| 传输 | Thrift `TBinaryProtocol` over 命名管道（自定义 `AsyncNamedPipeTransport`） | 自定义帧 `[uint32 BE len][UTF-8 JSON]` |
| 管道名 | `xpm2_mi_smart_share_host_thrift_v1`（固定） | `\\.\pipe\miclaw-interconnect-<md5(用户名)>`（带用户隔离/作用域） |
| 帧上限 | 4 MiB（Thrift `MaxMessageSize`） | 16 MiB（超限整块丢弃） |
| 方法面 | Thrift 3 方法（`InvokeJson` / `RegisterClientCallback` / `UnregisterClientCallback`）+ JSON 内层 | JSON-RPC 2.0 原生方法名（50 个 `interconnect.*` + 1 `system.*`） |
| 业务方法 | `smartshare.<域>.<动作>`，**273**（宿主侧） | `interconnect.<动作>`，**50** |
| 事件 | 31 条通配订阅，`smartshare.<域>.event.<名>` | 31 个 `interconnect.*` 事件 + 1 个 `system.remoteScreenAccessDisabled` |
| 反向调用 | 客户端开管道 `xpm2_mi_smart_share_callback_thrift_pcm2_<pid>_<nonce>`（16 实例，无 token） | 单一双向管道（原生侧 `clientName:"continuity-runtime"` 上线，反向调用走同一连接） |
| 会话模型 | **无握手**、无 clientName、无协议版本协商 | `system.handshake`：protocolVersion/clientName/capabilities + 保留 ID |
| 并发 | 连接池 4 条 × 连接内串行 | 单管道多路复用（`id` → pending map） |
| 超时 | 10 s（全局），35 s（`disableMiContRuntime`） | QUERY 15 s / COMMAND 30 s / TASK 60 s / HELLO 10 s / PING 5 s |
| 心跳 | **无**（只靠 30 s 退避 + 重连） | 常量定义了 15 s 心跳 + 5 min 静默判死，但 Electron 侧未实现 |
| 错误码 | JSON-RPC `error.code`（数值）+ `ok:false` + `code != 0` 三种混用 | `InterconnectErrors` 12 个字符串码 + 可重试集合 |
| 安全 | `OnlyLocalClients`（本机任意进程可连），回调无 token | `OnlyLocalClients` + `chmod 0600`（非管道端点）+ 保留 clientId |
| CLI 入口 | `xpmcli.exe` → `xpm2_client_command_thrift_v1`（38 条白名单映射） | 无对应；渲染层直接 `interconnect:*` IPC |

**结论**：两边都是"命名管道 + JSON 业务载荷 + 客户端反向服务端收事件"的**同一套路**，
差别在**外层编码**（Thrift 二进制 vs 纯 JSON）、**会话模型**（无握手 vs 有握手/能力协商）、
**方法命名**（`smartshare.*` 273 vs `interconnect.*` 50）与**并发模型**（连接池 vs 多路复用）。
迁移/重写时**唯一需要保留的语义**是：`{id, method, params}` 请求 / `{result|error}` 响应 /
`{method, params}` 事件三件套 —— 其余（Thrift 编解码、4 条连接、30 s 退避）都是电脑管家侧的实现细节。

## 3.11 缺口

| 项 | 现状 |
| --- | --- |
| ~~各方法的 `params` 结构~~ | **已精确化（A 级，见 [09](09-v5-v6-v7-execution-report.md) §9.2）**：反编译树里出现字面量的 **177/273** 方法中，**120 个**有参数键（44.0% / 273）、**56 个**带返回解析；`08-static/params-coverage.csv`（346 行调用点）。剩下 **96 个**方法名由"前缀 + 拼接"或原生常量表驱动，静态不可见 |
| ~~`mi_pc_iot_thrift` 宿主~~ | **已关闭**：全安装 555 个二进制/142 个 `MiService` 二进制穷举，该管道**只以托管字面量存在**、无原生服务端，运行期也不存在 → 判定为"客户端孤儿端点"（见 [08](08-v1-v2-execution-report.md) §8.3） |
| ~~`xpmcli.exe` 的命令集合~~ | **已实测（A 级，见 [09](09-v5-v6-v7-execution-report.md) §9.3.2）**：`xpmcli.exe help` 给出命令目录，**实际 21 条命令 / 19 个 RPC 方法 / 13 个参数名**，并带 `readonly|exclusive` 并发语义；`07-data/xpmcli-commands.csv`。§3.8 的"38 条"是**映射表行数**（含 12 条新旧别名），不等于命令行可执行命令数 |
| 宿主侧方法表实现 | `MiSmartShareHost.exe` 只有字符串，`rpc_method_registry.cpp` 的注册顺序/别名不可见（**B**） |
| ~~事件负载字段~~ | **已量化（A 级，见 [09](09-v5-v6-v7-execution-report.md) §9.3.1）**：`08-static/event-fields.csv` 收录 **157 个事件 / 20 个事件族**，其中 **69 个**取到负载字段，其余 **88 个**为无负载信号事件或把 payload 原样转发给子服务 |
| `netcollab.*` 参数键名 | `xpmcli` schema 写 `deviceId`，C# 调用点写 **`devId`**（`connect`/`disconnect`/`connectWithMode` 三条），属需裁决的契约歧义（[09](09-v5-v6-v7-execution-report.md) §9.2.3） |
| `system.*` 来源校验 | 原生对非原生 SDK 会话回 `-32603 "only available to the native SDK client"`；重写侧目前统一 `-32601`（[09](09-v5-v6-v7-execution-report.md) §9.1.3） |

> 复算：方法清单位于 `_re/XiaomiPCManager/07-data/`；`pcmanager-rpc-methods.csv` 是
> `Get-ChildItem -Recurse *.cs | Select-String 'smartshare\.'` 加人工清洗的产物，重跑时注意
> `SmartShareService.cs` 里存在**拼接字符串**（`"smartshare." + ...`）会导致漏采。
>
> 本表的逐项验证方案（判据、命令、回写位置）见 [07-verification-plan.md](07-verification-plan.md)
> §7.3 V2（IoT 宿主）、V5（功能等价性）、V6（`params` 覆盖度）、V7（`xpmcli` 语法与事件字段）。

## 3.12 WebView 前端参数交叉核对（V8，2026-11-02）

§3.5 / §3.11 的 `params` 覆盖度来自 **C# 反编译侧**（`params-coverage.csv`，346 行调用点）。
但 120 个带参方法里有相当多是 `variable/expr` 形态（参数对象由变量构造，`paramKeys` 为空）静态拿不到键名，
同时还有 207 个方法 **C# 侧根本没有字面量**（前缀拼接 / 原生常量表驱动）。
前端（WebView2 承载的 React 单 chunk `dist/static/js/main.js`）是另一份**独立证据源**：它用
`ip("smartshare.<域>.<动作>", {params})` 桥发 RPC，参数对象在源码里是字面量，可直接抽取。

工具：`06-tools/webview_param_scan.py`（标准库；括号深度感知状态机抽取顶层键；带引号精确匹配避免子串误命中；
用 `{`/`,` 前置约束排除三元表达式 `? a : b` 的 `a:` 误判）。复算：

```bash
uv run _re/XiaomiPCManager/06-tools/webview_param_scan.py
```

产出：`08-static/webview-params-coverage.csv`（273 行：是否进包 / ip() 调用次数 / 参数键）、
`08-static/webview-vs-csharp-crosscheck.csv`（逐方法两侧对照 + 判定）。

### 3.12.1 覆盖率

| 指标 | 数值 | 占 273 |
| --- | ---: | ---: |
| 进前端包（`main.js` 含方法名字面量） | **66** | **24.2%** |
| 其中带 `ip()` 带参调用（能取到顶层键） | **37** | **13.6%** |
| 仅 C# / 原生侧调用（前端不出现） | 207 | 75.8% |

> 口径：此前 `missing-methods-webview-snippets.txt`（2026-11-02 早，只扫了 121 个方法的原始 grep 产物）
> 已被本节的**全量 273 结构化扫描**取代；本节数字以全量扫描为准。

### 3.12.2 与 C# 侧对照结论（关键：0 个键名冲突）

把前端抽到的键与 `params-coverage.csv`（已按方法合并多调用点、`paramKeys` 取并集）对齐：

| 判定 | 数量 | 含义 |
| --- | ---: | --- |
| `MATCH` | 18 | 两侧参数键完全一致 |
| `KEY_MISMATCH` | **0** | **前端与 C# RPC 客户端的参数键零冲突**（无 `netcollab` 式 `devId`/`deviceId` 问题） |
| `WEBVIEW_REVEALS_KEYS` | 19 | C# 侧为 `variable/expr` 形态取不到键，前端补出实际键（见 3.12.3） |
| `CSHARP_REVEALS_KEYS` | 1 | 仅 C# 侧有键（`deviceCenter.event.devicesChanged` 是事件名，前端为订阅字符串，非 RPC 带参） |
| `BOTH_NO_KEYS` | 28 | 两侧都无可见参数键 |
| `NOT_IN_WEBVIEW` | 207 | 方法不在前端包（仅 C# / 原生调用） |

> 结论：前端能发 RPC 的那批方法，其参数键与 C# 反编译侧**完全自洽**，重写时可直接沿用 §3.5 / V6 的键名；
> 此前 §3.11 担心的 `netcollab` `devId` 歧义在 WebView 层也确认用的是 `devId`（与 C# 调用点一致），
> 唯一待裁决点仍是"以 CLI schema 的 `deviceId` 还是 C# 的 `devId` 为准"（见 §9.2.3）。

### 3.12.3 前端补出的 19 组参数键（`WEBVIEW_REVEALS_KEYS`）

这些方法的 C# 侧调用点是 `variable/expr` 形态（`params-coverage.csv` 的 `paramKeys` 为空），
前端字面量给出了真实键名，可直接并入契约：

| 方法 | 前端参数键 |
| --- | --- |
| `desktop.checkShortcut` / `relayBox.clipboardSync.checkShortcut` | `firstKey` · `secondKey` · `state` · `thirdKey` |
| `desktop.getShortcutKey` / `relayBox.clipboardSync.getShortcutKey` | `state` |
| `desktop.updateShortcutKey` / `relayBox.clipboardSync.updateShortcutKey` | `firstKey` · `secondKey` · `state` |
| `desktop.setCanSupportWlan` | `support` |
| `desktop.setTitleState` | `show` |
| `featureSettings.setFeature` | `enabled` · `feature` |
| `miracast.start` | `idhash` · `mode` · `selectWindow` |
| `miracast.switchMode` | `mode` · `selectWindow` |
| `padshare.coop.castExit` | `deviceId` |
| `padshare.coop.dropToPad` | `deviceId` · `projectStatus` |
| `padshare.coop.getAudioSource` / `getDockerStatus` | `projectStatus` |
| `padshare.coop.setAudioSource` | `projectStatus` · `usePcAudio` |
| `padshare.coop.setDockerStatus` | `dockerStatus` · `projectStatus` |
| `padshare.coop.setPadResolution` | `followPc` |
| `padshare.mouseTrigger.setSettings` | `on` |

（`08-static/webview-vs-csharp-crosscheck.csv` 第 9 列 `verdict=WEBVIEW_REVEALS_KEYS` 为完整 19 行权威清单。）
