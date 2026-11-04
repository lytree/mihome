# 2. 协议合并设计

> **2026-11-04 口径更新**：本文描述的「两套原生宿主」方案已不采用——电脑管家 Thrift 栈整栈移除，
> 只保留 HyperConnect。

目标：一个 .NET 协议网关同时驱动两套原生宿主，对上（UI/CLI/测试）只暴露**一套统一 API**。

```
                       ┌────────────────────────────────────────────────┐
   UI (WinUI3 XAML)    │           ContinuityGateway（统一门面）          │     mihome CLI
   ViewModels ────────►│  统一方法面 continuity.*  ·  事件总线  ·  能力路由  │◄──── continuity 命令组
                       └───────┬────────────────────────────┬───────────┘
                               │ IInterconnectBackend        │ ISmartShareBackend
                ┌──────────────▼─────────────┐   ┌───────────▼──────────────────┐
                │ HC 后端（已有，四阶段完成）    │   │ PC 后端（新增）                │
                │ JSON-RPC 2.0 帧              │   │ Thrift TBinaryProtocol + JSON │
                │ \\.\pipe\miclaw-interconnect │   │ \\.\pipe\xpm2_mi_smart_share_ │
                │   -<md5(user)>（C# 作服务端） │   │   host_thrift_v1（C# 作客户端）│
                │ 拉起 MiPcContinuity.exe      │   │ + 双回调管道（C# 作服务端）     │
                └──────────────┬─────────────┘   └───────────┬──────────────────┘
                               └──────────► 原生宿主进程 ◄────────┘
```

## 2.1 后端契约：`IBackend` 抽象

两个后端实现同一个最小契约，Gateway 不感知传输差异：

```csharp
public interface ICapabilityBackend
{
    string Name { get; }                       // "hc" | "pc"
    BackendState State { get; }                // Offline / Connecting / Online / Degraded
    Task<RpcResult> InvokeAsync(string method, JsonNode? parameters, CancellationToken ct);
    IDisposable Subscribe(string pattern, Action<NormalizedEvent> handler);  // 支持 "*" / "prefix.*"
    ValueTask DisposeAsync();
}
```

| 项 | HC 实现（复用现有代码） | PC 实现（新增） |
| --- | --- | --- |
| 传输 | `Rpc/JsonRpcFraming.cs`（4B 大端 + UTF-8 JSON，16 MiB） | `SmartShare/Thrift/TBinaryCodec.cs`（自研最小编解码，§2.5） |
| 管道 | `\\.\pipe\miclaw-interconnect-<md5(user)>`，C# 作服务端，拉起 `MiPcContinuity.exe` | `\\.\pipe\xpm2_mi_smart_share_host_thrift_v1`（固定名，无用户隔离），C# 作客户端 |
| 会话 | `system.handshake` + 保留 ID + 能力协商 | 无握手；连接即用 |
| 反向 | 同一管道双向（原生 `continuity-runtime` 上线） | 两条回调管道（§2.4） |
| 超时 | QUERY 15s / COMMAND 30s / TASK 60s / HELLO 10s / PING 5s | 全局 10s（`disableMiContRuntime` 35s）；网关侧仍按统一分级取 min |
| 心跳 | 15s `ping` + 5min 静默判死（**自行实现**，原 Electron 未做） | `smartshare.debug.ping` 500ms×N 轮（沿用 PC 的 `ConnectWithRetryAsync` 语义） |
| 重连 | 1/2/5/10/30s × 5 次（已有） | 同左 + 30s 连接失败退避期（PC 原语义） |

## 2.2 统一方法面：`continuity.*`

**设计原则**：UI/CLI 永远不直接拼 `interconnect.*` 或 `smartshare.*` 字符串；
统一方法名 `continuity.<域>.<动作>` 由 `CapabilityRegistry` 静态登记，映射到后端原生方法。

映射表设计（摘录核心域；完整表实现期以
`_re/XiaomiPCManager/07-data/pcmanager-smartshare-methods-clean.txt`（273）与
`InterconnectMethods`（50+1）为字典源生成，**以 PC 客户端调用点 191 个为语义准绳**）：

| 统一方法 | HC 原生 | PC 原生 | 路由 |
| --- | --- | --- | --- |
| `continuity.device.list` | `interconnect.listDevices` | `smartshare.deviceCenter.getDeviceList` | 聚合（§2.6） |
| `continuity.device.switch` | `interconnect.switchDevice` | `smartshare.connection.switchDeviceList` | HC 优先 |
| `continuity.device.remove` | `interconnect.removeDevice` | — | HC |
| `continuity.device.pin` / `unpin` | — | `devicepin.setDevicePinned` / `clearLocalPinnedDevices` | PC |
| `continuity.device.addQr` / `addQrCancel` | `requestAddDeviceQr` / `cancelAddDeviceQr` | `shareSearch.open` / `shareSearch.init` | HC 优先（五态事件时序完整） |
| `continuity.device.ring` / `ringStop` | `ringDevice` / `stopRing` | `deviceRing.startRingingDevice` / `stopRingingDevice` | Both |
| `continuity.device.battery` | —（模型字段） | `deviceInfo.getDeviceBatteryLevel` | PC |
| `continuity.transfer.send` | `sendFileTransfer`（hex deviceId + 实测形状） | `midrop.createSendTask` | HC 优先；PC 补「MiDrop 窗口置前」路径 |
| `continuity.transfer.respond` | `respondToTransfer`（`accept` 字段） | — | HC |
| `continuity.transfer.cancelAll` | `cancelFileTransfer` | `midrop.cancelTask` | HC 优先 |
| `continuity.desktop.open/activate/close` | `open/activate/disconnectSharedDesktop` | `desktop.open` / — / `desktop.close` | HC 优先 |
| `continuity.desktop.enhance.*` | — | `desktop.clearTaskbar/getShortcutKey/setTrackParameter/isLyraDevice` | PC |
| `continuity.desktop.extend.*` | `updateScreenExtensionSidebarPosition` | `padshare.coop.setMonitorPosition` | PC |
| `continuity.apps.recent/open/disconnect` | `getRecentApps` / `openRecentApp` / `disconnectRecentApp` | `handoff.openRelayApp` 族 15 方法 | HC 优先，PC 补 `downloadApp/openSubMirror` |
| `continuity.clipboard.*` | （能力位 + 设置开关） | `relayBox.clipboardSync.*` 21 方法 | PC |
| `continuity.network.hotspot.*` | `requestHotspot` / `disconnectHotspot` / `enableHotspotAutoConnect` | `netcollab.connect/connectWithMode/disconnect/setAutoConnectCar` | Both |
| `continuity.peripherals.earphone.*` | — | `earphone.*` 22 方法 | PC |
| `continuity.peripherals.telephone.*` | — | `telephoneCooperation.*` 12 方法 | PC |
| `continuity.screen.receive.*` | — | `miracast.*` 12 方法 | PC |
| `continuity.media.camera.*` / `nfc.*` | — | `cameraCooperation.*` / `nfcShare.*` | PC |
| `continuity.files.remote.*` / `distributed.*` | — | `distributedFile.*` / SMB（经 `SambaServer.exe`） | PC |
| `continuity.account.*` | `login/logout/syncAccount/getAccountStatus` | `miAccount.*` 4 方法 | HC 优先（SSO 窗口），MiHome.Core OAuth 备选 |
| `continuity.settings.get/set` | `getFeatureSettings` / `setFeatureSetting` | `featureSettings.*` 7 方法 | Both（键名归一化，§2.7） |
| `continuity.diagnostics.checkEnv` | `checkEnv` | `checkEnv` + `serviceChecker.repairService` | Both |
| `continuity.update.check` | `checkUpdate`（task） | `update.checkUpdateInfo` | HC 优先 |

登记规则（沿用 HC 契约的分类语义）：

- 每个统一方法标注 `Kind = Query | Command | Task`，决定统一超时（15/30/60s）；
- 未登记的后端方法（如 PC 宿主侧独有的 80+ 个）允许**直通调用**（`InvokeRawAsync(backend, method)`），
  供诊断页/高级模式使用，但 UI 默认只消费 `continuity.*`；
- HC 侧「原生未实现」的方法（`refreshFileTransferDiscovery` 等 `-32601`）在 Gateway 层标记
  `Unsupported`，UI 走降级提示而非错误弹窗（沿用现有 `TryXxxAsync` 返回 null 的模式）。

## 2.3 事件归一化

两套事件命名规律一致（PC：`smartshare.<域>.event.<名>`；HC：`interconnect.<名>`），统一为
`continuity.<域>.<名>`，由 `EventNormalizer` 在事件入口处一次性转换：

| 后端事件 | 归一化 |
| --- | --- |
| `interconnect.deviceListChanged` | `continuity.device.listChanged` |
| `interconnect.transferProgress` / `transferArrived` | `continuity.transfer.progress` / `arrived` |
| `interconnect.sharedDesktopStatus` | `continuity.desktop.statusChanged` |
| `smartshare.connection.event.devicesChanged` | `continuity.device.listChanged`（**与 HC 同名合并**） |
| `smartshare.midrop.event.<名>` | `continuity.transfer.<名>` |
| `smartshare.desktop.event.<名>` | `continuity.desktop.<名>` |
| `smartshare.earphone.event.<名>` | `continuity.peripherals.earphone.<名>` |
| `register_smart_share_service_error` | `continuity.backend.pcError`（服务级异常，保留原名进 `data.rawName`） |

规则：

1. **归一化在 ICapabilityBackend 的 Subscribe 出口做**，Gateway 与 UI 只见 `continuity.*`；
   原始事件名保留在 `NormalizedEvent.RawName`，诊断页可查。
2. 订阅语义沿用 HC 服务端：`*` / 完整名 / `prefix.*`；PC 后端把订阅翻译为注册时提交的
   31 条通配前缀表（[../xiaomipcmanager/03-smartshare-rpc.md](../xiaomipcmanager/03-smartshare-rpc.md) §3.6）。
3. **同名事件（设备列表、设置变更）在 Gateway 层按后端来源合并**，payload 以
   `UnifiedDevice` 归一化后再广播，避免 UI 收两份形状不同的列表。
4. 高频事件（`transfer.progress`、`smartshare.hwRadio.*`）在 Gateway 侧做 100ms 合帧
   （同 operationId 只保留最新），沿袭现有 `TransferProgressNormalizer` 的归一化管道。

## 2.4 PC 后端：Thrift 编解码与回调桥

### 2.4.1 最小 Thrift 实现（不引入 Apache.Thrift 依赖）

PC 侧实际用到的 Thrift IDL 极小（证据：[../xiaomipcmanager/03-smartshare-rpc.md](../xiaomipcmanager/03-smartshare-rpc.md) §3.2）：

```
service UiBusiness {
    string InvokeJson(1: string method, 2: string requestJson)          // 全部互联业务
    oneway void RegisterClientCallback(1: string clientId, 2: string endpoint, 3: string subscriptionsJson)
    oneway void UnregisterClientCallback(1: string clientId)
}
```

→ 只需实现 `TBinaryProtocol` 的 **message begin/end + string + i32** 编解码
（strict 版本头 `0x80 01`、消息类型 Call/Reply/Oneway/Exception），加上命名管道流读写。
`TBufferedTransport`（16 KB）可直接省略（管道流已缓冲），但保留 **4 MiB `MaxMessageSize` 上限**
与递归限制语义。产出 `SmartShare/Thrift/TBinaryCodec.cs`（≈300 行，零依赖），用
PC 管家真实宿主的 `smartshare.debug.ping` 做首测（探针计划见 [04-roadmap.md](04-roadmap.md) §4）。

### 2.4.2 正向调用与连接池

- `InvokeJson("Invoke", jsonRpc)`：内层 JSON-RPC 2.0 信封与 HC 完全同构 → **内层信封直接复用
  现有 `JsonRpcFraming` 的消息模型**（只换外层编码）。
- 连接池：默认 4 条（上限 16），`SemaphoreSlim` 限流，连接内串行（Thrift 有序约束），
  `IsHealthy` 失败即弃 —— 按 PC 原实现参数移植（A 级证据）。
- 成功判定按 PC 的宽松规则移植：`error` 非空 / 顶层或 `result.code != 0` / `ok == false` → 失败，
  其余（`{ok:true}`、`{code:0}`、空对象）均成功。

### 2.4.3 反向事件：双回调管道（C# 当服务端）

```
本客户端                                    MiSmartShareHost.exe
  ├─ 侦听 xpm2_mi_smart_share_callback_thrift_pcm2_<pid>_<nonce32hex>   （16 实例，OnlyLocalClients）
  ├─ 侦听 mi_pc_ui_business_callback_thrift_<pid>_<nonce32hex>          （16 实例，OnlyLocalClients + callbackToken 校验）
  └─ InvokeJson("smartshare.callback.register",
        { clientId: "MiContinuity-<pid>", protocol: "thrift",
          endpoint, subscriptions: [31 条前缀] })
       └──► 宿主反向 Thrift 调用 OnJsonEvent(eventJson) ──► EventNormalizer
```

- `nonce`：`RandomNumberGenerator.GetHexString(16)`（32 hex，同 PC 原实现）；
- `mi_pc_ui_business_callback` 侧事件负载 `{callbackToken, method, response}`，
  token 不匹配即丢弃（`Business callback dropped: token mismatch` 语义照搬）；
- 注册失败重试 3 次（秒级间隔）后放弃该后端并降级（`BackendState.Degraded`）；
- 宿主拉起：如需，经 `mi_pc_ui_service_thrift` 的 `UiService.LaunchHosts()`（3s 超时、64KB 帧上限）。

### 2.4.4 拉起链与探测

`NativeHostLocator`（已有，HC 三级回落）扩展 PC 探测：

| 后端 | 探测方式 | 依据 |
| --- | --- | --- |
| HC | `manifest.json` 的 `sha256`/`fileCount`（npm 制品 `@mi/native-interconnect-win32` 1.2.0-34） | 比 PE 版本更可靠（05 差异文档 §5.10） |
| PC | `MiSmartShareHost.exe` 存在性 + `xpm2_mi_smart_share_host_thrift_v1` 管道可连 + `xpmcli` 38 条映射可用性 | A 级调用点 |

## 2.5 结果与错误归一化

```csharp
public readonly record struct RpcResult(bool Ok, JsonNode? Result, ContinuityError Error, string Backend);
```

错误码统一表（HC 12 个字符串码为主干，合并 PC 的 `CLIENT_COMMAND_*` 与 JSON-RPC `-326xx`）：

| 统一错误码 | 来源 | 可重试 |
| --- | --- | --- |
| `NATIVE_HOST_NOT_FOUND / NOT_READY / RPC_TIMEOUT / RPC_DISCONNECTED` | HC | ✅（RetryableSet 语义保留） |
| `ACCOUNT_REQUIRED / PERMISSION_REQUIRED / DEVICE_NOT_FOUND / FEATURE_NOT_SUPPORTED / NATIVE_OPERATION_FAILED / PROTOCOL_VERSION_MISMATCH / INVALID_PARAMS / UNSUPPORTED_PLATFORM` | HC | 按 HC 原表 |
| `BACKEND_COMMAND_NOT_ALLOWED / BACKEND_REQUEST_INVALID_JSON / BACKEND_COMMAND_CANCELLED / BACKEND_COMMAND_FAILED` | PC `CLIENT_COMMAND_*` | ❌ |
| `BACKEND_CALLBACK_REGISTRATION_FAILED` | PC 回调注册 3 次重试失败 | ✅（退避后） |

规则：重试判断只看统一表；PC 侧字符串型 `error.code` 原样透传进 `data`，不作可重试依据
（沿用 HC 契约「旧版字符串 code 不参与重试」的规则）。

## 2.6 能力路由与双后端聚合

`HostOrchestrator` 启动时序：

```
启动 → 并行探测（HC locator / PC 探测）→ 拉起可用宿主 → 建立两条 Backend 会话
     → 全失败 → 会话保持未连接并显示原因（不回退 Mock；双协议 Mock 仅用于单元测试，§2.8）
```

路由决策（`CapabilityRegistry.Resolve(method, deviceId?)`）：

1. **方法级**：按 §2.2 映射表的后端列（`hc` / `pc` / `both`）；`both` 时默认 HC，
   HC 后端 `Unsupported`/离线时回落 PC。
2. **设备级**：设备来自哪个后端，写操作就走哪个后端（避免双宿主状态冲突）；
   只读查询（电量、状态）允许跨后端。
3. **聚合读**：`continuity.device.list` 合并两份列表——去重键 `uniDid`，其次
   `modelCode + marketName`；能力位取并集，`backends` 数组记录来源；选中态、历史合并
   沿用现有 `DeviceHistoryStore`（版本 2 / 20 台 / 4320h / uniDid 身份迁移）。
4. **冲突处理**：同一设备在两后端 `online` 状态不一致时以「任一在线即在线」为准，
   详情页展示两个来源的状态明细。

## 2.7 设置项归一化

HC 实测仅 5 项（`crossDeviceClipboardEnabled`、`downloadPath`、`fileTransferSaveDirectory`、
`sharedDesktopAutoHideControls`、`userExperienceProgramEnabled`）；PC 侧 `featureSettings.*` +
`appSetting.*` 键更多。统一设置模型 `ContinuitySettings` 以 HC 键为主干，
PC 独有键（如 `getRemoteFileManagement`、`getShowNotification`、
`getEarphoneQuickConnectEntryVisibility`）按域前缀挂载；写目录类设置先落日志再调原生
（沿用 HC 业务规则 6）。

## 2.8 Mock 扩展（仅单元测试）

现有 `MockInterconnectServer`（HC 协议、进程内 JSON-RPC、InMemoryTransport）扩展为
**双协议 Mock**。**这些 Mock 只用于测试，运行期不启用**（找不到原生宿主时会话保持未连接并显示原因）：

- HC Mock：保持现状（2 台设备、扫码时序、十步传输进度）；
- PC Mock：`MockSmartShareHost` —— Thrift 编码的 InMemory 传输 + `smartshare.*` 子集
  （deviceCenter/midrop/desktop 三域即可），用于验证编解码与归一化链路；
- Gateway 聚合 Mock：模拟「双宿主并存」场景（同一设备出现在两后端，验证去重与路由）。

## 2.9 CLI 面

`mihome` CLI 新增 `continuity` 命令组，吸收 PC 的 `xpmcli` 38 条映射语义
（`device-center.list`、`midrop.send`、`desktop.open`、`netcollab.hotspot.start`…），
但直接走 `ContinuityGateway`（不暴露 `xpm2_client_command_thrift_v1` 服务端）；
`--backend hc|pc|auto` 可指定路由。这与仓库现有 `mihome` CLI 风格一致。
