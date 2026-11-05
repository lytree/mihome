# 3. 互联服务 JSON-RPC 契约


> **路径提示（2026-11-04）**：文中 `_re/HyperConnect/...` 已重建到 `_re/HyperConnect/2.0.3.566/`（**8,650 文件 / 1,056.32 MB**，含 2026-11-04 从安装目录补入的 `MiSmartShareDLL.dll` 与其 `04-decompiled/MiSmartShareDLL.c`；见 [README](README.md) 与 [00-re-index.md](00-re-index.md) §0.4.1）；`02-js` 本批次未重建，涉及它的引用已标「待验证」。

重写的**唯一权威契约**来自 `packages/interconnect-contract/src/*.ts`（还原后为
`_re/HyperConnect/02-js/src-main/packages/interconnect-contract/src/*.js`（**本批次未重建**，旧批次留存，待验证）；esbuild 产物是 `.js`，
每个文件首行注释保留原 `.ts` 模块路径），
加上 `packages/base/src/internal/ipc/{FrameCodec,JsonRpcServer,JsonRpcBridge}.ts` 的传输层
（同样还原为 `.js`）。

> 证据级别：[`00-re-index.md`](00-re-index.md) §0.7 的 **A｜源码级**。
> 例外：`endpoint.js` 在还原树里是空壳，`defaultEndpoint` 被内联进
> `_re/HyperConnect/2.0.3.566/01-asar/dist-electron/main.js`（约 offset 58 121），本节按内联代码核对。

## 3.1 传输

| 项 | 值 |
| --- | --- |
| 端点（Windows） | `"\\.\pipe\" + prefix + "-" + md5hex(user)`，`prefix` 默认 `miclaw-interconnect`；`user` 取 `os.userInfo().username`，为空时用 `"default"`；带作用域时为 `md5hex(user + ":" + scope)` |
| 端点（macOS/Linux） | 有 `XDG_RUNTIME_DIR` → `join(dir, prefix + ("-" + scope) + ".sock")`；否则 `/tmp/` + `prefix + ("-" + scope) + "-" + uid + ".sock"`（**scope 在 uid 之前**） |
| 帧格式 | `[uint32 大端长度][UTF-8 JSON]`；解码器累积缓冲，按长度切片 |
| 单帧上限 | 16 MiB（`16 * 1024 * 1024`）；超限打印 `oversized frame (N bytes), discarding buffer` 并**清空整个缓冲**（不去同步到下一帧） |
| 非法 JSON | `invalid JSON frame, skipping`，丢弃该帧继续 |
| 服务端权限 | 监听成功后 `chmod 384`（0600），且**只对非管道端点**生效（管道路径以 `\\.\pipe\` / `\\?\pipe\` 开头时跳过） |
| 服务名/版本 | 互联服务端显式传 `serverName:"miclaw-desktop"`、`serverVersion:hostVersion ?? "0.1.0"`、`protocolVersion:"1.0.0"`、`timeoutMs:COMMAND_MS(30000)`、`defaultClientId:"continuity-runtime"`、`reservedClientIds:["continuity-runtime","xiaoai-host"]`；`JsonRpcServer` 的字段默认值是 `miclaw-node-server` / `0.1.0` / `""`，只有显式传参才变成上表的值 |
| 握手能力声明 | 服务端固定回 `["binary-channel","interconnect-hosted-tools"]`；主进程客户端声明 `["binary-channel"]` |

### 3.1.1 运行时方向性（2026-11-01 实测，A 级）

**先说谁监听**：`\\.\pipe\miclaw-interconnect-<md5(user)>` 的**服务端是 Electron 主进程**，
**原生宿主是客户端**。此前"原生宿主自己监听、主进程连过去"的读法要按实测修正：

| 证据 | 原文 |
| --- | --- |
| 主进程启动服务端 | `[InterconnectServer] JsonRpcServer starting: protocolVersion=1.0.0 serverName=miclaw-desktop serverVersion=0.1.0` → `listening on \\.\pipe\miclaw-interconnect-86f75b0a…` |
| 主进程拉起原生宿主并给 `--socket` | `[NativeHostLauncher] spawning native host { args: ['--socket','\\\\.\\pipe\\miclaw-interconnect-86f75b0a…'], env: MICLAW_INTERCONNECT_sock=…, MICLAW_INTERCONNECT_NATIVE_HOST='1' }` → `native host process created { pid: … }`（本机 `pid` 为 `MiPcContinuity.exe`） |
| 主进程"反向调用"原生 | `InterconnectService.openNativePanel()` → `this.call(…)` → `this.server.call(…)`；契约里 `openNativePanel` 标为 **`command`**，而 `hello`/`ping` 是 `query` |

因此 `interconnect.*` 有两层语义，重写时不能混成一个"服务端 API 表"：

- **入站**（原生宿主 → 主进程，主进程实现）：`hello`、`ping`、`login`、`logout` 等少数几个（见 §3.4 末段）；
- **出站**（主进程 → 原生宿主，原生适配器实现）：其余绝大多数 `interconnect.*`，由主进程
  `this.server.call(method, params)` 发出，等待原生回包（`command` 30 s、`query` 15 s）。

**外部第三方客户端不能当遥控入口**（实测，4 次会话采样）：

| 调用 | 结果 |
| --- | --- |
| `interconnect.hello` / `interconnect.ping` | 正常：`{protocolVersion:"1.0.0", hostVersion:"0.1.0", platform:"win32", capabilities:["events","tasks","heartbeat"]}` / `{ts:…}` |
| `interconnect.getPlatformStatus`、`getAccountStatus`、`listDevices`、`getFeatureSettings`、`getSharedDesktopStatus` | **`-32601 Method not found`**（服务端分发表里没有这些出站方法） |
| `system.getRemoteScreenAccessStatus` | **`-32603 "Remote screen access status is only available to the native SDK client"`**（按会话来源校验，非原生 SDK 会话一律拒绝） |

> 推论：主进程**只把"原生宿主会回调的那几个方法"注册进服务端分发表**，其余方法只能由主进程自己作为
> 客户端发出；`system.*` 还额外做了来源白名单。→ `MiHome.Interconnect` 要兼容，必须把
> "入站方法面"与"出站方法面"**分开建模**，而不是把契约里的全部方法都当成可被外部调用的 API。

## 3.2 报文信封

```jsonc
// 请求
{ "jsonrpc": "2.0", "id": "uuid", "method": "interconnect.listDevices", "params": { } }
// 成功响应
{ "jsonrpc": "2.0", "id": "uuid", "result": { } }
// 失败响应
{ "jsonrpc": "2.0", "id": "uuid", "error": { "code": -32603, "message": "..." } }
// 事件（无 id）
{ "jsonrpc": "2.0", "method": "interconnect.transferProgress", "params": { } }
```

解码器兼容旧版 `{kind:"request|response|event", payload:{...}}` 形式（原生 SDK 早期输出），
重写时不产生、但需要能读。字段映射是**精确的**，不是"大致兼容"：

| 旧版报文 | 归一化结果 | 缺省/兜底 |
| --- | --- | --- |
| `{kind:"request", id, payload:{method, params}}`（要求 `id`、`payload.method` 都是字符串） | `{type:"request", id, method, params}` | `params` 缺省 `{}` |
| `{kind:"response", id, payload:{ok:false, code?, error?, result?}}` | `{type:"response", id, error:{code, message}}` | `code` 缺省 `-32000`；`message` 缺省 `"Native operation failed"` |
| `{kind:"response", id, payload:{result}}` | `{type:"response", id, result}` | — |
| `{kind:"event", payload:{event, data}}` | `{type:"event", topic:event, payload:data}` | `data` 缺省 `{}` |
| `{id, method, params}`（无 `kind`） | 同 request | — |
| `{id, result}` 或 `{id, error}`（无 `kind`） | 同 response | `error.code` 缺省 `-32000`、`error.message` 缺省 `"Native operation failed"` |
| `{method}`（有 `method`、无 `id`） | 同 event（`topic = method`） | `payload` 缺省 `{}` |
| 其它 | `{type:"unknown"}`，服务端不响应 | — |

注意旧版错误 `code` 允许字符串（直接透传），而标准 `-326xx` 是数字；重写时统一成数字或保留原值都可，
但**不要**把字符串 code 当成可重试判断依据（重试只看 `InterconnectErrors.RetryableSet`）。

## 3.3 握手

客户端 → 服务端：

```json
{ "jsonrpc":"2.0", "id":"...", "method":"system.handshake",
  "params": { "protocolVersion":"1.0.0", "clientName":"continuity-runtime",
              "clientVersion":"x.y.z", "capabilities":["binary-channel"] } }
```

服务端 → 客户端：

```json
{ "jsonrpc":"2.0", "id":"...", "result":
  { "protocolVersion":"1.0.0", "serverName":"miclaw-desktop",
    "serverVersion":"0.1.0", "capabilities":["binary-channel","interconnect-hosted-tools"] } }
```

规则：
- 握手前任何请求回 `-32600 Handshake required`；握手超时 = `timeoutMs`（默认 30 s），超时直接断开该会话。
- 协议版本不一致**只告警**，不拒绝。
- 同名会话重连：旧会话被踢；若旧会话已握手且是**保留 ID**，直接 `-32600 Reserved client ID in use` 并断开。
- `params.clientName` 就是**会话 ID**（缺省 `"unknown"`）；服务端只有在 `clientName === defaultClientId`
  （`continuity-runtime`）时才认为"原生宿主已上线"（`startAndWaitForHandshake` 在此刻 resolve）。
- 服务端响应固定 `capabilities:["binary-channel","interconnect-hosted-tools"]`；
  原生宿主的 clientVersion 由启动参数决定，主进程自连（`JsonRpcBridge`）用的是
  `clientName:"miclaw-desktop-main"`、`clientVersion = config.serverVersion`（即它自己声明的服务版本）。

## 3.4 方法表（`InterconnectMethods`）

`query` = 只读查询，`command` = 变更操作，`task` = 异步长任务。

计数口径：**50 个 `interconnect.*` 常量**（16 query + 32 command + 2 task）+ **1 个 `system.*` 方法** = 51。
方法名字面量都带 `interconnect.` / `system.` 前缀（下表省略前缀只为可读；`Kinds` 字典里是完整名）。

| 分类 | 方法 |
| --- | --- |
| query | `hello`、`ping`、`getPlatformStatus`、`getAccountStatus`、`listDevices`、`getFileTransferStatus`、`getSharedDesktopStatus`、`getSharedDesktopFocus`、`checkEnv`、`getLocationAuthorizationStatus`、`getPrivateNetworkStatus`、`getRecentApps`、`checkAppIsValid`、`getFeatureSettings`、`getNetworkStatus`、`getHotspotAutoConnectEligibility` |
| command | `syncAccount`、`login`、`logout`、`acceptPrivacyConsent`、`withdrawPrivacyConsent`、`switchDevice`、`removeDevice`、`requestAddDeviceQr`、`cancelAddDeviceQr`、`refreshFileTransferDiscovery`、`openFileTransfer`、`sendFileTransfer`、`sendFileListConfirmed`、`cancelFileTransfer`、`respondToTransfer`、`respondToHotspotConfirm`、`cancelReceiveTransfer`、`openSharedDesktop`、`activateSharedDesktop`、`disconnectSharedDesktop`、`sendNavigationCommand`、`requestLocationPermission`、`openRecentApp`、`disconnectRecentApp`、`setFeatureSetting`、`updateScreenExtensionSidebarPosition`、`requestHotspot`、`disconnectHotspot`、`enableHotspotAutoConnect`、`openNativePanel`、`ringDevice`、`stopRing` |
| task | `checkUpdate`、`submitFeedback` |

系统方法 `system.getRemoteScreenAccessStatus`（只有这一个 `system.*` 方法常量）。

> 契约 51 个 ≠ 原生实现 51 个。**2026-11-04 实机基线**（HC 2.0.3.566，`MiPcContinuity.exe` 1.2.0.34，
> `getPlatformStatus.hostVersion = 1.0.0.100`、`protocolVersion = 1.0.0`，握手 `clientId = continuity-runtime`
> / `clientVersion = 0.1.0`）自报 **31 个**方法：
>
> `ping`、`getPlatformStatus`、`getNetworkStatus`、`getFeatureSettings`、`setFeatureSetting`、
> `acceptPrivacyConsent`、`withdrawPrivacyConsent`、`openNativePanel`、`checkEnv`、`getAccountStatus`、
> `syncAccount`、`listDevices`、`switchDevice`、`removeDevice`、`openSharedDesktop`、`activateSharedDesktop`、
> `disconnectSharedDesktop`、`getSharedDesktopStatus`、`getSharedDesktopFocus`、`getRecentApps`、`openRecentApp`、
> `disconnectRecentApp`、`checkAppIsValid`、`openFileTransfer`、`sendFileTransfer`、`cancelFileTransfer`、
> `getFileTransferStatus`、`respondToTransfer`、`cancelReceiveTransfer`、`requestAddDeviceQr`、`cancelAddDeviceQr`
>
> 以下 **16 个**在实机上一律回 `-32601 Method not found`：`login`、`logout`、
> `getLocationAuthorizationStatus`、`getPrivateNetworkStatus`、`getHotspotAutoConnectEligibility`、
> `refreshFileTransferDiscovery`、`sendFileListConfirmed`、`respondToHotspotConfirm`、`sendNavigationCommand`、
> `requestLocationPermission`、`requestHotspot`、`disconnectHotspot`、`enableHotspotAutoConnect`、
> `checkUpdate`、`submitFeedback`、`system.getRemoteScreenAccessStatus`。
>
> **代码以宿主自报为准**：`InterconnectMethods.HostSupportedBaseline` / `HostUnimplementedBaseline` 固化这份基线；
> `InterconnectClient` 握手后从 `getPlatformStatus.supportedMethods` 取权威集合（`IsHostImplemented`），
> 不在集合里的方法走宽容路径返回 `null`/`false`，不再靠 `-32601` 试探；遇到新的 `-32601` 会自动记进基线。

**实测返回形状（2026-11-04，逐条真机调用）**：

| 方法 | 返回 |
| --- | --- |
| `getPlatformStatus` | `{platform:"win32", nativeHostAvailable:true, availability:"available", protocolVersion:"1.0.0", hostVersion:"1.0.0.100", supportedMethods:[31 项]}` |
| `getAccountStatus` | `{loggedIn, source:"native-host", tokenAvailable, userId?}` |
| `getFeatureSettings` | **包一层 `settings`**：`{settings:{crossDeviceClipboardEnabled, downloadPath, fileTransferSaveDirectory, sharedDesktopAutoHideControls, userExperienceProgramEnabled}}`（实测只有这 5 项，没有 `keyboardMouseShareEnabled`） |
| `setFeatureSetting` | `{key,value}` 形式才认；直接传 `{"crossDeviceClipboardEnabled":true}` 回 `Missing or invalid required field: key` |
| `listDevices` | `{devices:[…]}`（空列表也是这个形状） |
| `getFileTransferStatus` | `{count,transfers:[…]}`（平铺，不包层） |
| `getRecentApps` | `{apps:[…]}` |
| `checkEnv` | `{accountLoggedIn, allReady, bluetoothEnabled, interconnectEnabled, wifiEnabled, fixedItems:[]}` |
| `openFileTransfer` | `{accepted:false, reason:"MiDropUI not available"}` |
| `checkAppIsValid` | `{valid:false}` |
| `syncAccount` | `{accepted:true, operationId:"sync-account-<n>"}` |
| `openNativePanel` | `{accepted:false, operationId:"open-native-panel-<n>", reason}`；`padExtension` 实测回 `padExtension is not implemented yet` |
| `openNativePanel`（panel 取值，2026-11-05 探测） | 原生只认 `padExtension`（且回"未实现"），其余一律 `Unknown panel type: X`。实测 37 个候选名（`addDevice`/`settings`/`display`/`about`/`fileTransfer`/`clipboard`/…）**0 个 accepted**；官方 JS 里也只出现 `panel:"padExtension"` 与 `panel:"addDevice"` 两种（后者同样被拒）。**结论：本版本 openNativePanel 是空壳，不提供界面入口** |
| 事件 | 握手后会收到 `continuity.event.transport_restored`（不在契约里，归入未建模事件，仅记录不处理） |

**服务端必须实现（原生会回调主进程）**：`interconnect.hello`（回
`{protocolVersion:"1.0.0", hostVersion, platform, capabilities:["events","tasks","heartbeat"]}`，
同时主进程内部发 `helloFromClient` 事件）、`interconnect.ping`（回 `{ts, clientTs}`，
`clientTs` 原样回传）、`interconnect.login` / `interconnect.logout`
（回 `{accepted:true, message}` 并分别发 `loginRequested` / `logoutRequested` 触发 UI 弹窗）。

**契约里没有、但原生确实会调的方法**：`interconnect.notifyAction`
（`{id, source, action, buttonId, metadata?}`，通知按钮回传）。
它在 `MiSmartShareDLL.dll` 字符串里，主进程侧由 `notifyActionPort.notifyAction(...)` 转发；
TS 的 `InterconnectMethods` 没有登记，重写时按"未登记即 command（30 s 超时）"处理即可。

### 3.4.1 `openNativePanel`：契约里有，原生侧是"未实现"桩

> **屏幕扩展已移出实现范围（2026-11-04），以下为逆向证据。**
> 产品判断先行：屏幕扩展要加载 / 依赖 UMDF / IddCx 虚拟显示驱动，存在引发电脑崩溃（蓝屏）的风险，
> 本项目不承担这类风险，暂不考虑；技术事实是 HC 只有 `openNativePanel{panel:"padExtension"}` 未实现桩。
> 本节字符串与能力位证据保留。

`openNativePanel` 登记为 `command`，渲染层用 `Bn.openNativePanel({panel:"padExtension", deviceId})`
发起"平板扩展"。实测（2026-11-01，A 级字符串原文 + 运行期能力位）它在本版本**不落地**：

| 证据 | 内容 |
| --- | --- |
| 原生字符串 | `resources\native-interconnect\win32\MiSmartShareDLL.dll`（**1.2.0.34**，5,739,608 B）里 `openNativePanel` 7 处、`padExtension` 3 处，但只有"未实现"分支：`[InterconnectAdapter] <<< openNativePanel padExtension not implemented yet`、`openNativePanel unknown panel type: …`；另有 `cloudService has been removed` |
| 设备能力位 | `listFileTransferDevices` 返回的在线平板 `online:true` 但 `capabilities.padExtension === false`；渲染层 `index.js:55037` 据此把"开启屏幕扩展"按钮 `disabled`（`:55218`），强行进入时 `:34768–34770` 回退 `openSystemSettings("display")` |

→ 重写侧处置：`openNativePanel` 要**按 panel 类型分支**；`padExtension` 在 HC 2.0.3.566 上应返回
"未实现/不支持"并回退系统显示设置。扩展屏的真实实现（UMDF 2.25 + IddCx0102 驱动、`SwDeviceCreate`、
`SetDisplayConfig`、安装期 `pnputil`/`devcon`）需要额外的虚拟显示驱动；
**2026-11-04 起屏幕扩展整项移出实现范围**（驱动依赖有电脑崩溃风险，暂不考虑），上述处置只作实现参考，
本项目不实现该能力。

## 3.5 事件表（`InterconnectEvents`）

```
interconnect.deviceListChanged              { devices: Device[] }
interconnect.fileTransferDeviceListChanged  { devices: Device[] }
interconnect.cachedDeviceSnapshotChanged
interconnect.accountChanged
interconnect.transferProgress               TransferProgress
interconnect.transferArrived
interconnect.transferHotspotConfirmRequired
interconnect.transferHotspotConnectResult
interconnect.sendFileListConfirmed
interconnect.sharedDesktopStatus            { status, reason? }
interconnect.recentAppsChanged
interconnect.subScreenLoadingChanged
interconnect.networkChanged
interconnect.settingsChanged
interconnect.permissionRequired
interconnect.updateStatusChanged
interconnect.nativeError
interconnect.ringStatusChanged
interconnect.hotspotPhaseChanged
interconnect.hotspotAutoConnected
interconnect.padExtensionStatusChanged
interconnect.addDeviceQrStatusChanged      { sessionId, status, device?, scannedAt?, expiresAt? }
interconnect.connectionChanged             (仅主进程内部，表示原生宿主上下线)
interconnect.notify.show / progress / close (主进程 -> 渲染层的通知事件)
interconnect.analytics.*                    (mirrorConnectSuccess/Fail, transferConnectResult/Result, deviceAction)
system.remoteScreenAccessDisabled           (系统事件，与 system.getRemoteScreenAccessStatus 配套)
deviceImagesChanged                         { generation } - 主进程内部事件（头像刷新），不在契约里
```

计数口径：**31 个 `interconnect.*` 事件** + **1 个 `system.remoteScreenAccessDisabled`** = 32。

订阅语义（`JsonRpcServer.dispatchEvent`）：回调 key 支持 `*`（全部）、完整名、以及
`prefix.*`（要求事件名以 `prefix.` 开头且非空尾巴）。原生侧按事件名逐一订阅，
所以重写时"订阅一个不存在的通配名"不会静默失败——只是永远收不到。

`continuity.*` 事件（`continuity.event.*`、`continuity.settings.changed`）属于 A2A 通道，
**不走这份契约**，见 [07-comm-channels.md](07-comm-channels.md) §7.6。

## 3.6 超时与心跳（`protocol.ts`）

| 常量 | 值 |
| --- | --- |
| `QUERY_MS` | 15 000 |
| `COMMAND_MS` | 30 000 |
| `TASK_START_MS` | 60 000 |
| `HELLO_MS` | 10 000 |
| `PING_MS` | 5 000 |
| `HEARTBEAT_INTERVAL_MS` | 15 000 |
| 事件静默上限 | 5 min（`Dpr = 5 * 60000`） |

> 这两个常量在还原出的主进程模块里**只定义、未被引用**（`JsonRpcServer` / `JsonRpcBridge` /
> `InterconnectService` 都没有心跳定时器或静默检测）。也就是说：协议意图是"15 s 心跳 + 5 min 静默判死"，
> 但 Electron 侧实际没做。重写若实现心跳，必须自己加，不能指望兼容原生行为。

客户端重连（`JsonRpcBridge`）：默认 `autoReconnect=false`、`reconnectMaxRetries=5`、
`reconnectDelaysMs` 由调用方传（原生宿主拉起用的是 `[1s,2s,5s,10s,30s]`）、
`reconnectMaxDurationMs` 超出后回归 `idle`；每次重连都重新握手；`onReconnecting(attempt, delayMs)`、
`onReconnected`、`onClose` 三个回调。
`call` 的默认超时是 `defaultCallTimeoutMs`；握手超时是 `handshakeTimeoutMs`（独立配置）。
服务端侧 `call`（反向调用原生）用 `timeoutMs`（互联场景＝`COMMAND_MS`），超时后
`RPC call <method> timed out` 并清掉 pending。

## 3.7 错误码（`InterconnectErrors`）

```
NATIVE_HOST_NOT_FOUND        NATIVE_HOST_NOT_READY      NATIVE_RPC_TIMEOUT
NATIVE_RPC_DISCONNECTED      UNSUPPORTED_PLATFORM       ACCOUNT_REQUIRED
PERMISSION_REQUIRED          DEVICE_NOT_FOUND           FEATURE_NOT_SUPPORTED
NATIVE_OPERATION_FAILED      PROTOCOL_VERSION_MISMATCH  INVALID_PARAMS
```

可重试集合：`NATIVE_HOST_NOT_READY`、`NATIVE_RPC_TIMEOUT`、`NATIVE_RPC_DISCONNECTED`、
`ACCOUNT_REQUIRED`、`PERMISSION_REQUIRED`、`NATIVE_OPERATION_FAILED`。
RPC 层的业务错误用它包裹：`InterconnectRpcError`（`code` + `data` + `name`）。

## 3.8 数据模型

设备（`listDevices` 元素）：

```jsonc
{
  "id": "mock-xiaomi-15", "name": "Xiaomi 15", "type": "phone|pad",
  "online": true, "selected": true, "sameAccount": true, "history": true,
  "modelCode": "dada", "modelName": "Xiaomi 15", "marketName": "Xiaomi 15",
  "isGenericName": false, "isGenericMarketName": false,
  "capabilities": {
    "fileTransfer": true, "sharedDesktop": true, "screenMirroring": true,
    "networkCollaboration": true, "keyboardMouseShare": true, "hotspot": true,
    "clipboard": true, "recentApps": true, "distributedCamera": true, "padExtension": false
  },
  "lastSeenAt": 0, "uniDid": "...", "buildRegion": "CN", "osVersion": "OS2.0",
  "connectionType": "wifi|usb", "recentApps": [ { "id", "name", "packageName" } ],
  "interconnectEligible": true, "avatarUrl": "..."
}
```

传输进度（`interconnect.transferProgress`）：

```jsonc
{ "operationId": "...", "nativeTaskId": "...", "deviceId": "...",
  "direction": "send|receive", "status": "running|completed|failed|cancelled|rejected|waiting",
  "currentSize": 1024, "totalSize": 2048, "progress": 0.5, "error": "DISK_FULL|...",
  // 原生 FileAdapter 1.2.0.34 实测额外字段（见 09 文档）：
  "fileCount": 1, "fileName": "a.bin", "fileType": "file|txt|jpg|...", "thumbnailData": "" }
```

> 上面的 `direction/status/error` 是**归一化后**的模型（`InterconnectService.ts` 会补齐）。
> 原生事件原样字段与 `getFileTransferStatus` 里叫 `message` 的失败原因，见
> [09-file-transfer.md](09-file-transfer.md) §4。

其它关键返回（标注「实测」的条目以原生 `MiPcContinuity.exe` 1.2.0.34 探针为准，
其余为依据 JS 契约的推断）：

| 方法 | 返回 |
| --- | --- |
| `getPlatformStatus` | `{ platform, nativeHostAvailable, availability:"ok|degraded", protocolVersion, hostVersion, supportedMethods[] }`（实测 `availability:"available"`、`hostVersion:"1.0.0.100"`） |
| `getAccountStatus` | `{ loggedIn, userId, displayName, tokenAvailable, source }`（实测仅 `{loggedIn,source:"native-host",tokenAvailable}`） |
| `getFileTransferStatus` | **实测** `{ count, transfers[] }`，元素 `{operationId,deviceId,status,progress,currentSize,totalSize,fileCount,fileType,thumbnailData,message}`；契约里的 `{running,status,progress}` 只作兼容读取。忙时发送返回 `{accepted:false, reason:"FILE_TRANSFER_DEVICE_BUSY"}`（JS 层判定） |
| `sendFileTransfer` | `{accepted, operationId?, reason?}`；**实测** 请求只带 `{deviceId(hex), filePaths}`，原生自行读盘；失败原因有 `Invalid deviceId format: invalid stoul argument`、`No valid file paths provided`、`Device not found or unavailable` |
| `respondToTransfer` | **实测** 只认 `{operationId, accept, deviceId?}`；传 `accepted` → `Missing required params: operationId or accept`；未知 id → `operationId not found: <id>` |
| `cancelReceiveTransfer` | **实测** 需要已存在的 `operationId`，否则 `operationId not found: <id>` |
| `cancelFileTransfer` | **实测** 空参数即可：`{accepted:true, reason:"All transfers cancelled"}` |
| `openFileTransfer` | **实测** `{accepted:false, reason:"MiDropUI not available"}`（HyperConnect 未带该 UI） |
| `refreshFileTransferDiscovery` | **实测未实现**（`-32601`，且不在 `supportedMethods`） |
| `sendFileListConfirmed` | **实测未实现**（`-32601`） |
| `getSharedDesktopStatus` | `{ status: "closed|opening|open|active|interrupted|failed", reason? }`，reason 取值 `user|quit|native_disconnected|device_offline|network_lost` |
| `getFeatureSettings` | 契约里 13 项，但**实测只有 5 项**：`{ settings: { crossDeviceClipboardEnabled, downloadPath, fileTransferSaveDirectory, sharedDesktopAutoHideControls, userExperienceProgramEnabled } }` |
| `checkEnv` | `{ wifiEnabled, bluetoothEnabled, accountLoggedIn, interconnectEnabled, allReady, fixedItems[] }` |
| `getPrivateNetworkStatus` | `{ type:"a|b", isPrivateNetworkAorB }` |
| `getLocationAuthorizationStatus` | `{ authorization:"granted|denied|undetermined", canRequest }` |
| `requestAddDeviceQr` | `{ sessionId, expiresAt, refreshAfterMs, qr: { kind:"text|image", value } }` |

## 3.9 业务规则（必须保留，来自 `InterconnectService.ts`）

1. `sendFileTransfer` 前置校验：`filePaths` 非空；文件名不得含 `" * / : < > ? \ |`，否则
   `INVALID_PARAMS`（`reason:"unsupported_filename"`）；传输状态非 `idle` 时返回
   `{accepted:false, reason:"FILE_TRANSFER_DEVICE_BUSY"}`；失败前先尝试 `requestLocationPermission`
   （异常忽略）。原生侧额外有两条实测约束：**`deviceId` 必须是十六进制**
   （`"10001"` → `0x10001`、事件回写 `"00010001"`，非 hex 直接 `Invalid deviceId format`），
   而且**原生先校验 deviceId 再校验文件**；文件名非法字符与"文件是否存在"原生都不管，
   只在 JS / C# 层拦。
2. 发送准备有"代次（generation）"：并发发送时后一次覆盖前一次记录的 `lastSendOperationId/TotalSize`，
   避免迟到事件串到新任务。
3. `transferProgress` 归一化（`normalizeTransferProgressPayload`）：`operationId ← operationId|taskId`；
   `send` 方向缺 `deviceId` 时先查 `transferDeviceMap`，再退 `lastSendDeviceId`；
   `send` + 同一设备 + 缺 `totalSize` 时回填上次准备得到的总大小（`currentSize` 非法则置 0）；
   任务 ID 与 `lastSendOperationId` 不一致时，把原生 taskId 映射成规范 operationId 并同时登记双向映射；
   输出对象里**删掉 `taskId`**，原值放进 `nativeTaskId`；字段全部未变时原样返回（不做无意义重建）。
   发送前总大小统计要求**每条路径都是普通文件**（`Bpr`），任一条不满足或总和非正 → 不回填。
4. 热点事件（`transferHotspotConfirmRequired` / `transferHotspotConnectResult`）用的是 **`role`**
   （`send` / `receive`，不是 `direction`），做 operationId 双向映射
   （`nativeHotspotOpIdByCanonicalOpId` ↔ `canonicalOpIdByNativeHotspotOpId`）；
   `role:"send"` 且 `success:false` 时**额外合成一条** `transferProgress`
   （`status:"failed"`、`progress:0`、带 `error`），否则 UI 会一直停在"传输中"；
   渲染层收到 `transferHotspotConfirmRequired` 且 `role:"send"` + `operationId` + `deviceId` 时，
   还要先 **upsert 一条 `running`/`progress:0`** 的进度占位（否则确认前没有列表项）。
5. **`respondToTransfer` 的布尔字段叫 `accept`**（不是 `accepted`），`operationId` 必填；
   `cancelReceiveTransfer` 同样要求已存在的 `operationId`；`cancelFileTransfer` 可以空参数
   取消全部（实测 `{accepted:true, reason:"All transfers cancelled"}`）。
6. 目录设置 `fileTransferSaveDirectory` / `downloadPath` 必须落日志（warn/info）后再调用原生，
   回包记录 `accepted/reason`。
7. 设备列表附带头像缓存（`deviceImageResolver`）：先回缓存，再异步刷新；刷新回调里
   `generation !== deviceListGeneration` **或** `avatarUrl` 全部未变化时直接 return，
   否则发 `deviceImagesChanged`（payload 只有 `{generation}`），把"用哪一代数据"交回渲染层。
8. 设备历史（`deviceHistory`）：文件版本 `2`，每账号最多 20 台，保留 4320 小时；
   合并"实时设备 + 历史设备"，按 `id/uniDid` 做身份迁移；选择态跟随选中设备。

## 3.10 原生侧实现证据与已知缺口

契约（方法名、事件名、超时、错误码）在 JS 里是 **A 级**；"原生宿主由谁实现"是 **B 级**：

| 证据 | 出处（`_re/HyperConnect/2.0.3.566/04-decompiled/`） | 说明 |
| --- | --- | --- |
| `\\.\pipe\miclaw-interconnect-` | `04-decompiled/MiSmartShareDLL.c`（2026-11-04 补入并全量反编译，26 226 函数；二进制 SHA-256 `2CB0E0…9F6F79`） | 管道前缀（后半段 md5 运行时拼接） |
| `jsonrpc` / `system.handshake` / `continuity-runtime` / `handshake timed out` / `handshake complete in %lldms` | 同上 | 原生侧确实是 JSON-RPC 客户端（握手日志与主进程 `JsonRpcBridge` 的行为一一对应） |
| `mi_ipc::MiIpcClient::performHandshake`、`[ipc_client] Connected & handshaked (attempt #` | 同上 | 原生侧的客户端实现类名与重连日志 |
| 源码路径 `src\MiSmartShareDLL\continuity_rpc_host\rpc_host.cpp`、`…\EventBus.cpp` | 同上 | RPC 宿主与事件总线，模块名就叫 `continuity_rpc_host` |
| `[ContinuityRpcHost] All adapters installed` | 同上 | 启动时一次性装载全部 Adapter |
| Adapter 名单（每个都有独立源码路径 + `[XxxAdapter]` 日志）：`QrCode`、`Account`、`Device`、`File`、`Continuity`、`Interconnect`、`InterconnectNotifyBridge`、`SharedDesktop`、`SharedDesktopTaskScheduler`、`Settings` | 同上 | 方法域 ↔ Adapter 的对应关系：扫码配对 / 账号 / 设备列表 / 文件互传 / continuity A2A / 互联杂项 / 通知按钮 / 屏幕协同 / 协同任务调度 / 设置项 |
| `interconnect.*` 共 **76 条唯一 ASCII 字符串**，归并为 **45 个不同方法/事件名**（2026-11-04 从哈希一致的复制二进制逐串提取复核；其中 `interconnect.analytics.*` 4 条、`interconnect.notify.*` 4 条为子键） | `04-decompiled/MiSmartShareDLL.c` + `03-bin/MiSmartShareDLL.dll` | 方法/事件名逐步对照契约；`interconnect.notifyAction`、`interconnect.ping` 在其中 |

**缺口（写实现前需知道）**：

- `interconnect.hello` / `login` / `logout` / `requestHotspot` / `disconnectHotspot` /
  `ringDevice` / `stopRing` / `checkUpdate` / `submitFeedback` / `transferHotspotConfirmRequired`
  等名称**没有**出现在该 DLL（ASCII 与 UTF-16 双查均为 0 命中），其余 14 个已抽取二进制也全部 0 命中。
  可能是"前缀 + 运行时拼接"，或在未抽取的二进制/资源里。
- `micont_rtm.dll`（15.8 MB）与 `micontinuity_sdk.dll`（6.35 MB）里没有任何 `interconnect.*` 字符串，
  说明契约层与服务端不在这些"运行时/编解码"库里。
- 因此：**不要**以"没在 DLL 里看到字符串"为由判定某方法不存在；以 JS 契约（A 级）为准。

**实测补充（阶段四）**：上表之外，`MiPcContinuity.exe` 1.2.0.34 的 `FileAdapter` 行为已用探针实测，
包括 `sendFileTransfer` 的真实参数/失败原因、`getFileTransferStatus` 的真实返回形状、
`respondToTransfer` 的 `accept` 字段、`refreshFileTransferDiscovery` / `sendFileListConfirmed`
未实现、`openFileTransfer` 返回 `MiDropUI not available`。证据原文与逐项结论见
[09-file-transfer.md](09-file-transfer.md)。
另外：**判断 `-32601` 前先确认方法名带了 `interconnect.` 前缀**——无前缀调用会得到同样的
`method not found`，容易被误判成"原生未实现"。

## 3.11 特性开关与跨设备剪贴板的边界（2026-11-04 实测）

- `setFeatureSetting` 的参数是 **`{key, value}`**，不是部分对象：
  直接传 `{"crossDeviceClipboardEnabled":true}` 会回 `Missing or invalid required field: key`；
  传 `{"key":"crossDeviceClipboardEnabled","value":true}` 回 `{accepted:true}`。
- `getFeatureSettings` 回读含 5 项（见 §3.8），其中 `crossDeviceClipboardEnabled` 可做写后确认。
  实测往返：`True → set false（accepted=true）→ 回读 False → set true → 回读 True`。
- 边界：HC RPC 面只有开关（`setFeatureSetting{crossDeviceClipboardEnabled}` + 设备能力位 `clipboard`），
  **没有剪贴板内容 / 历史条目的读写接口**。内容同步与推送都在原生
  （`MiSmartShareDLL.dll` 的 `ClipboardSyncServiceMgr` / `dist_clipboard.dll`）。因此 C# 侧只做
  「控制 + 观测」：不监听剪贴板、不转发内容、不维护本地历史；跨 HC 的「条目粘贴链」
  **原生未暴露，本层不做**（原生推送的剪贴板条目只作展示与原生操作入口）。

