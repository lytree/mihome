# 10 · 通讯与界面功能格式（规范对照）

> **2026-11-04 口径更新**：电脑管家 Thrift 通道与 `SmartShareGateway` 已整栈移除。本文中涉及它的
> 代码引用与页面落点均为**历史记录**，不再存在于仓库；当前只依赖 HyperConnect。

这份文档回答同一个问题的两面：

1. **通讯格式**——`MiHome.Interconnect` 里每一条外部通道的端点、帧、握手/认证、超时与重试长什么样；
2. **界面功能格式**——`MiHome.HyperConnect` 每个页面上的每个功能项，点下去实际调用了哪条通讯、载荷字段是什么、
   用什么事件回写界面。

写它是为了在两种改动前能查表：改界面（这个控件应该打哪条方法）、改协议（改了字段哪些页面会受影响）。

| 关注点 | 先看 |
| --- | --- |
| 原程序 Electron IPC 的全部通道名与命名空间 | [04-ipc-surface.md](04-ipc-surface.md) + [generated/ipc-channels.md](generated/ipc-channels.md) |
| `interconnect.*` 方法/事件/错误码的逐条语义 | [03-interconnect-rpc.md](03-interconnect-rpc.md) |
| 8 条通道的端点清单与证据位置 | [07-comm-channels.md](07-comm-channels.md) |
| 文件互传的真实字段形状与编解码 | [09-file-transfer.md](09-file-transfer.md) |
| **通道格式 × 界面功能的对照矩阵（本文）** | 本文件 |

> 约定：本文只写**已在代码或逆向里确认**的东西。字段没确认的（例如 `submitFeedback` 的载荷、
> `notify.show` 的完整 IDL）一律标「未定位」，不编造示例。

---

## 10.1 三层术语

| 层 | 本重写里的名字 | 说明 |
| --- | --- | --- |
| 界面功能 | `Views/*.xaml` + `ViewModels/*.cs` | 用户看到的控件、状态文案与交互（开关 / 按钮 / 列表 / 状态机） |
| 通讯调用 | `InterconnectClient` / `SmartShareGateway` | 一个功能对应一个或几个强类型方法，方法名与逆向契约逐字一致 |
| 载荷格式 | `Protocol/*`、`Client/*Codec`、`SmartShare/*` | 帧、信封、字段名、成功判定、错误码、ID 归一化规则 |

界面不直接拼 JSON：所有参数在契约层拼装并做本地校验，界面只处理 `OperationResult`（`Accepted` / `Reason`）
或模型对象。因此**改界面一般只动 VM，改字段只动契约层**。

---

## 10.2 调用链

```
XAML Page ──► ViewModel ──► AppServices（进程内单例）
                              ├─ InterconnectSession
                              │    ├─ InterconnectClient ──► NativeInterconnectHost（C# 作 JSON-RPC 服务端 + 拉起 MiPcContinuity.exe）
                              │    └─ MockInterconnectServer（同帧 / 同握手 / 同分发）
                              ├─ SmartShareSession
                              │    └─ SmartShareGateway ──► SmartShareBackend ──► SmartShareRpcClient ──► Thrift 管道
                              │                                                    （MiSmartShareHost.exe）
                              └─ NotificationService（WinRT 通知）
```

- `InterconnectClient.EventReceived(topic, payload)` 是**唯一**的推送入口，各 VM 在构造时订阅、在 `Detach()` 时退订。
- `SmartShareSession.EventReceived` 是电脑管家侧回调（`OnJsonEvent`）的唯一入口。
- `AppServices.Post` 负责把回调切回 UI 线程（RPC 读线程不能直接弹通知/改 `ObservableCollection`）。

---

## 10.3 通道格式总表

| # | 通道 | 端点 | 帧 / 信封 | 认证 | 超时 / 重连 | 代码落点 |
| --- | --- | --- | --- | --- | --- | --- |
| ① | Electron IPC（**原版**，重写后不存在） | 进程内 `ipcMain`/`ipcRenderer` | 通道名 + 结构化参数；事件走 `interconnect:event:<topic>` | 无 | — | 仅逆向参照：04 / generated |
| ② | 互联 JSON-RPC | `\\.\pipe\miclaw-interconnect-<md5(用户名)>` | `[u32 大端长度][UTF-8 JSON]`，上限 16 MiB | 会话握手 `system.handshake` + clientId | query 15s / command 30s / task 60s；退避 1/2/5/10/30s | `Rpc/JsonRpcServerHost`、`Rpc/JsonRpcClientLink`、`Hosting/NativeInterconnectHost` |
| ③ | 电脑管家 Thrift | `xpm2_mi_smart_share_host_thrift_v1`（回调 `xpm2_mi_smart_share_callback_thrift_pcm2_{pid}_{nonce}`） | Thrift `TBinaryProtocol`；`InvokeJson("Invoke", requestJson)` 里再套 JSON-RPC | 无（本机管道权限位） | 单次 10s（`disableMiContRuntime` 35s）；连接 30s；失败退避 30s | `SmartShare/Thrift/*`、`SmartShare/SmartShareRpcClient` |
| ④ | MiService 登录通知 | `\\.\pipe\B582BD8E-707D-4B6A-A7DF-15819DB2C13C` | 4 字节 0 头 + protobuf-lite(varint) | 无 | 失败后 5s 重连 | **原版有、重写未接入**（见 §10.6.2） |
| ⑤ | 单实例 argv 转交 | `127.0.0.1:<随机端口>` | 首行 token + 每行一个 JSON 数组 | 32 位十六进制 token（见 07 §7.5） | 客户端 3s | 原版有，重写未实现（后续阶段） |
| ⑥ | 本机 HTTP | `127.0.0.1:0` | HTTP + JSON | dev driver 带 token | — | 原版有，重写未实现 |
| ⑦ | 自定义深链 | `miclaw://` / `hyperConnect://` | URL（host 决定路由，query 带数据） | 系统协议注册 | — | 原版有，重写未实现 |
| — | 进程内 Mock（**仅单元测试**） | `InMemoryTransport` / `MockSmartShareHost` | **与 ② / ③ 完全相同**的帧与分发（运行期不启用） | — | — | `Mock/*`、`SmartShare/Mock/*` |

> ①②③ 是重写真正在用的三条通道；④⑤⑥⑦ 是原程序有、本重写未覆盖的（原因与缺口见 §10.9）。
> 电脑管家侧另有一条 `mi_pc_ui_service_thrift` 的 `LaunchHosts`，只用来把 `MiSmartShareHost.exe` 拉起来
> （超时 3s），不承载业务（`SmartShare/UiServiceLauncher.cs`）。

---

## 10.4 各通道格式细则

### 10.4.1 ① Electron IPC（原版参照，重写不再需要）

原程序里渲染层与主进程之间是 647 条通道 / 139 个命名空间，命名规则 `ns:action`，主进程统一
`ipcMain.handle(channel, handler)`，渲染层 `ipcRenderer.invoke`。

| 形态 | 例子 | 重写后的替代 |
| --- | --- | --- |
| 查询 | `interconnect:listDevices` | `InterconnectClient.ListDevicesAsync()` |
| 动作 | `interconnect:sendFileTransfer` | `SendFileTransferAsync(deviceId, paths)` |
| 事件 | `interconnect:event:interconnect.transferProgress` | `EventReceived(InterconnectEvents.TransferProgress, payload)` |
| 主进程本地实现（**没有**同名 RPC 方法） | `interconnect:isReady`、`isFeatureDisabled`、`removeCachedDevice`、`forceSetFeatureSetting`、`setPermissionModalVisible`、`showRingConfirmDialog`、`eventListenersReady`、`isXiaomiPcManagerInstalled`、`activateXiaomiPcManager`、`restartAfterXiaomiPcManagerUninstall` | `InterconnectSession.Mode` / `SettingsService` / 直接省略（单进程无此必要） |

映射规则只有一条：**去掉 `interconnect:` 前缀就是 RPC 方法名**（`interconnect:login` → `interconnect.login`），
反之事件名保持 `interconnect.*` 原样。实现这一层替代的是 `Services/InterconnectSession.cs` 与各 VM
（[06-winui3-rewrite.md](06-winui3-rewrite.md) §9 已记录"有意去掉 IPC 桥"）。

### 10.4.2 ② 互联 JSON-RPC

| 项 | 值 |
| --- | --- |
| 管道 | `\\.\pipe\miclaw-interconnect-<md5(用户名)>`；带 scope 时 `md5(用户名:scope)`（`InterconnectEndpoint.GetDefaultPipeName`） |
| 帧 | `4 字节大端长度` + UTF-8 JSON；单帧上限 **16 MiB**；EOF 返回 `null` |
| 握手 | `system.handshake`，参数 `protocolVersion / clientName / clientVersion / capabilities`；版本不一致只告警 |
| 会话 | 保留 ID `continuity-runtime` / `xiaoai-host` 已握手时，同名新连接回 `-32600 Reserved client ID in use`；其它同名踢旧连新 |
| 规模 | **51** 个方法（50 个 `interconnect.*` + `system.getRemoteScreenAccessStatus`）、**32** 个事件 |
| 超时 | `TimeoutOf(method)`：query 15s、task 60s、其余 command 30s；`hello` 10s / `ping` 5s / 心跳 15s / 事件静默 5min |
| 错误 | 12 个业务错误码 + JSON-RPC `-32600/-32601/-32603`；`RetryableSet` 决定是否可重试 |

请求 / 成功回包 / 事件的最小形状：

```jsonc
// 请求
{"jsonrpc":"2.0","id":7,"method":"interconnect.listDevices","params":{}}
// 结果（OperationResult）
{"result":{"accepted":true}}            // 或 {"result":{"accepted":false,"reason":"FILE_TRANSFER_DEVICE_BUSY"}}
// 事件（服务端 → 客户端）
{"method":"interconnect.transferProgress","params":{"operationId":"…","deviceId":"00010001","status":"running","currentSize":1024}}
```

三类方法的超时级别由 `InterconnectMethods.Kinds` 登记；**未登记的方法一律按 command（30s）**，
所以新增方法时忘了登记只会变慢、不会失败。

### 10.4.3 ③ 电脑管家 Thrift

```
Thrift 层（TBinaryProtocol + 命名管道）
  InvokeJson(method: "Invoke", requestJson: "<内层 JSON 字符串>")
      └─ 内层 JSON-RPC：{"jsonrpc":"2.0","method":"smartshare.desktop.open","params":{…},"id":N}
  ← 返回结构 result 的字段 0（string，UTF-8 JSON）
```

| 项 | 值 |
| --- | --- |
| 业务管道 | `xpm2_mi_smart_share_host_thrift_v1`（硬编码，无用户名隔离）；`mi_pc_business_thrift` 是同一 IDL，且第一个参数直接是业务方法名 |
| 回调 | 客户端起服务端，管道名 `xpm2_mi_smart_share_callback_thrift_pcm2_{pid}_{nonce}`；唯一方法 `OnJsonEvent`；注册失败重试 3 次 |
| 上限 | 单条消息 4 MiB、递归 64、缓冲 16 KiB；连接池 4（上限 16） |
| 超时 | 单次 10s；`smartshare.system.disableMiContRuntime` 35s；连接 30s；失败进入 30s 退避 |
| 成功判定 | **宽松**：`error` 非空 → 失败；顶层或 `result.code != 0` → 失败；`ok == false` → 失败；其余（`{ok:true}` / `{code:0}` / 空对象）都算成功 |

`SmartShareEnvelope.IsSuccess` 就按上面四条实现，`ExtractResult` 在没有 `result` 时把整个响应当结果
（有些方法把字段摊在顶层）——两条规则一起保证"三种成功形状 + 两种失败位置"都不会误判。

### 10.4.4 ④⑤⑥⑦

不承载本次重写的界面功能，格式细节以 [07-comm-channels.md](07-comm-channels.md) §7.4–§7.9 为准；
其中 ④ 与界面功能相关的部分单独放在本文 §10.6。

### 10.4.5 Mock 与真机同格式

- `MockInterconnectServer` 用 `InMemoryTransport` 走**真实的** 4 字节帧 + `system.handshake` + 方法分发，
  所以界面在 Mock 下测到的行为与真机一致（只有数据是假的）。
- `MockSmartShareHost` 同样走真实的 Thrift 编解码与 `InvokeJson` 信封。
- 回退判定：**已移除**——运行期不回退 Mock（`InterconnectSession.AllowMockFallback` / `SmartShareSession.AllowSmartShareMockFallback` 在 `src/` 中已不存在；找不到宿主时会话保持未连接并显示原因）。

---

## 10.5 界面功能格式矩阵

### 10.5.0 导航

| 层级 | 标签 | `Tag` | 页面 | 说明 |
| --- | --- | --- | --- | --- |
| 一级 | 首页 | `home` | `HomePage` | 本机名 + 两张功能卡片（纯跳转，无通讯） |
| 一级 | 互联 | `dashboard` | `DevicesPage` | 设备面板（列表/切换/移除/响铃/扫码）+ 两张能力卡片（屏幕扩展卡片 2026-11-04 移出） |
| 二级 | 设备互联 | `devices` | `ConnectPage` | 五个只存本地的开关 |
| 二级 | 小米互传 | `transfers` | `TransfersPage` | 文件互传 |
| 二级 | 妙享桌面 | `screen` | `ScreenPage` | 共享桌面 + 投屏画面宿主区 |
| 二级 | 屏幕镜像 | `mirror` | `MirrorPage` | 平板镜像（`padshare.coop` Clone），独立 `MirrorViewModel` |
| 二级 | ~~屏幕扩展~~（**2026-11-04 移出范围**，依赖驱动、存在电脑崩溃风险，暂不考虑） | ~~`extension`~~ | ~~`CapabilitiesPage`~~ | 原为同页三分区，现只保留键鼠共享 / 跨设备剪贴板两个分区 |
| 二级 | 键鼠共享 | `keyboard` | `CapabilitiesPage` | 同上 |
| 二级 | 跨设备剪贴板 | `clipboard` | `CapabilitiesPage` | 同上 |
| 二级 | 设置 | `settings` | `SettingsPage` | 账号 / 功能开关 / 外观 / 通知；高级 Expander：数据来源 / 宿主 / 诊断 / 更新 |

### 10.5.1 首页 `HomePage`

| 功能项 | 界面格式 | 通讯调用 | 事件回写 | 代码 |
| --- | --- | --- | --- | --- |
| 本机标题 | `"{Environment.MachineName} 的电脑"`（静态） | 无 | — | `Views/HomePage.xaml.cs` |
| 小米互传卡片 | 整卡可点 → `SelectNav("transfers")` | 无 | — | 同上 |
| 妙享桌面卡片 | 整卡可点 → `SelectNav("screen")` | 无 | — | 同上 |
| 关于 | 跳设置页 | 无 | — | 同上 |

> 首页刻意不带数据：所有需要连服务的数字都在对应页取，避免首屏在原生宿主没起来时显示错误值。

### 10.5.2 设备互联 `ConnectPage`

| 功能项 | 界面格式 | 通讯调用 | 说明 |
| --- | --- | --- | --- |
| 优先局域网互联 | 开关（`PreferLanInterconnect`） | **无**（只写 `settings.json`） | 原版这项对应主进程本地策略，没有 RPC 方法 |
| 互联节能模式 | 开关（`PowerSavingInterconnect`） | 无 | 同上 |
| 应用接续 | 开关（`AppContinuity`） | 无 | 同上 |
| 跨设备低电量通知 | 开关（`LowBatteryNotify`） | 无 | 同上 |
| 自动连接汽车网络 | 开关（`AutoConnectCar`） | 无（电脑管家侧另有 `smartshare.netcollab.*`，本页未接） | 同上 |
| 数据来源提示 | 只读文本："本机原生互联服务" / "尚未连接原生宿主（不回退 Mock）" | 读 `InterconnectSession.StatusText` | — |

### 10.5.3 设备总览 `DevicesPage`

页面由左「设备面板」(`DevicePanelControl`) + 右「能力卡片」(`CapabilityCardsControl`) 组成。

| 功能项 | 界面格式 | 通讯调用（方法 · 载荷 → 返回） | 事件回写 | 代码 |
| --- | --- | --- | --- | --- |
| 设备下拉（切换选择） | 标题行按钮 → Flyout：设备数 + 单选列表（名称 / `CapabilitiesText` / 在线态） | `interconnect.listDevices` · 无参 → `InterconnectDevice[]` | `interconnect.deviceListChanged` · `{devices:[…]}` | `DevicesViewModel.RefreshAsync` |
| 刷新 | Flyout 底部按钮 | 同上（重拉） | — | `RefreshCommand` |
| 移除 | Flyout 底部按钮，成功后同时删本地历史 | `interconnect.removeDevice` · `{deviceId}` → `OperationResult` | 重拉列表 | `RemoveAsync` + `DeviceHistoryStore.Remove("default", id)` |
| 扫码添加 | Flyout 底部按钮 → 二维码对话框；状态 `waiting/scanned/confirming/success/cancelled/expired` | `interconnect.requestAddDeviceQr` · 无参 → `AddDeviceQrSession{sessionId,expiresAt,refreshAfterMs,qr{kind,value}}` | `interconnect.addDeviceQrStatusChanged` · `{sessionId,status,device?}` | `AddDeviceAsync` / `OnEvent` |
| 取消扫码 | 对话框取消 | `interconnect.cancelAddDeviceQr` · `{sessionId}` | 同左（`cancelled`） | `CancelAddDeviceAsync` |
| 设置为常用 | 胶囊按钮（`ShellPillActionButtonStyle`） | `interconnect.switchDevice` · `{deviceId}`；成功后写 `settings.RememberedDeviceId` | 重拉列表 | `SwitchAsync` |
| 响铃查找 | 胶囊按钮（界面**没有**停止响铃入口） | `interconnect.ringDevice` · `{deviceId}` | `interconnect.ringStatusChanged`（VM 未消费） | `RingAsync(start:true)` |
| 设备互联设置 | 胶囊按钮 → `SelectNav("connect")` | 无 | — | `DevicePanelControl.OnConnectSettingsClick` |
| 能力卡片 | 两张：小米互传（提示随 `Capabilities.FileTransfer` 变化）/ 妙享桌面（屏幕扩展卡片 2026-11-04 移出范围）；整卡点击跳转 | 无（读当前设备能力位） | — | `CapabilityCardsControl` + `DevicesViewModel.FileTransferHint` |

### 10.5.4 小米互传 `TransfersPage`

| 功能项 | 界面格式 | 通讯调用 | 事件回写 | 代码 |
| --- | --- | --- | --- | --- |
| 目标设备 | 下拉，只列 `Capabilities.FileTransfer == true` 的设备 | `interconnect.listDevices` | `deviceListChanged` 触发刷新 | `TransfersViewModel.RefreshAsync` |
| 接收范围 | 下拉：仅同账号设备 / 附近所有设备（**只存本地**，不下发原生） | 无 | — | `settings.TransferReceiveScope` |
| 保存位置 | 目录选择器；写本地 + 原生设置 | `interconnect.setFeatureSetting` · `{"fileTransferSaveDirectory":"<path>"}` | `settingsChanged`（未强制刷新） | `SaveDirectory` setter |
| 刷新状态 | "刷新状态"按钮：重拉设备、状态、并顺带刷新发现 | `interconnect.getFileTransferStatus` · 无参 → `{count,transfers[]}`；再调 `refreshFileTransferDiscovery`（原生 `-32601` → `null`） | `transferProgress` / `transferArrived` | `RefreshAsync` / `TryRefreshFileTransferDiscoveryAsync` |
| 传输列表 | `ListView`：方向、文件名摘要、状态、进度条、体积与设备号、失败原因（红色） | 数据来自状态查询与事件 | `transferProgress` / `transferArrived` | `TransferItem` |
| 发送文件 | "发送文件"按钮（文件选择器）或**拖拽到页面**（原生 `DragDrop`）→ 立即发送 | `interconnect.sendFileTransfer` · `{deviceId,filePaths[]}` → `OperationResult` | `transferProgress` | `SendFilesAsync` / `OnDrop` |
| 取消当前传输 | "取消当前传输"按钮（取当前活跃条目 `operationId`） | `interconnect.cancelFileTransfer` · `{operationId?}` | `transferProgress`（`cancelled`） | `CancelAsync` |
| 接收确认 | 待确认面板：接受 / 拒绝 | `interconnect.respondToTransfer` · **`{operationId, accept, deviceId}`**（字段名是 `accept`） | `transferProgress` | `RespondAsync` |
| 取消接收 | 待确认面板"取消接收" | `interconnect.cancelReceiveTransfer` · `{operationId,deviceId}` | `transferProgress` | `CancelReceiveAsync` |
| 热点中转确认 | 无独立对话框：事件到达时合成占位进度并提示 | `interconnect.respondToHotspotConfirm`（规范 operationId ↔ 原生 id 双向映射） | `transferHotspotConfirmRequired` / `transferHotspotConnectResult` | `ApplyHotspot` |
| 到达/完成通知 | WinRT 通知（"收到新文件" / "传输完成"） | 无（本地通知） | 上面两类事件驱动 | `NotificationService` |

发送前的三条本地规则（在 `InterconnectClient.SendFileTransferAsync` 里，不依赖宿主）：

1. 空列表 → `INVALID_PARAMS`（`reason=empty_paths`）；
2. 文件名含 `" * / : < > ? \ |` → `INVALID_PARAMS`（`reason=unsupported_filename`，`data` 带 `unsupportedCharacters`）；
3. `deviceId` 规范化为 8 位小写十六进制；目标设备有阻塞性传输 → **返回** `accepted:false, reason:"FILE_TRANSFER_DEVICE_BUSY"`（不抛异常）。

### 10.5.5 妙享桌面 `ScreenPage`

| 功能项 | 界面格式 | 通讯调用 | 事件回写 | 代码 |
| --- | --- | --- | --- | --- |
| 可协同设备 | 下拉，只列能力位 `SharedDesktop` 或 `ScreenMirroring` 为真的设备 | `interconnect.listDevices` | `deviceListChanged` | `ScreenViewModel.RefreshAsync` |
| 共享桌面状态 | 页头 + 状态文案映射 `closed/opening/open/active/interrupted/failed` | `interconnect.getSharedDesktopStatus` · 无参 → `{status,reason?}`；`getSharedDesktopFocus` → `{focused}` | `interconnect.sharedDesktopStatus` | `GetSharedDesktopStatusAsync` |
| 任务栏入口 / 自动隐藏标题栏 | 两个 `ToggleSwitch`（本地偏好） | 无 | — | `settings.SharedDesktopTaskbarEntry` / `AutoHide*` |
| 快捷键（返回上级/回到桌面/最近任务） | 三个文本框，默认 `Alt+B/H/R`，"恢复默认" | 无（只存本地） | — | `settings.SharedDesktopShortcut*` |
| 刷新 / 打开 / 激活 / 断开 | 四个按钮；断开带原因 `"user"` | `openSharedDesktop{deviceId}` / `activateSharedDesktop` / `disconnectSharedDesktop{reason}` | `sharedDesktopStatus` | `OpenAsync` / `ActivateAsync` / `DisconnectAsync` |
| 投屏返回键 | "发送返回键"，按下/抬起成对发送 | `interconnect.sendNavigationCommand` · `{command:"back", down:true}` + `{…,down:false}` | — | `SendBackKeyAsync` |
| 投屏画面 | 内容岛 + 原生 `MiScreenShare.exe` 窗口嵌入；"嵌入到本窗口"可关（回退独立窗口） | **无 RPC**（HWND 互操作） | — | `Services/MirrorWindowHost.cs`、`WindowInterop.cs` |
| 侧栏位置记忆 | **API 保留、界面未展示** | `interconnect.updateScreenExtensionSidebarPosition` · `{position}` → `{persisted,position}` | — | `SaveSidebarAsync`（未绑定） |
| 最近应用接续 | **API 保留、界面未展示**（06 §7 已下线） | `getRecentApps` / `openRecentApp` / `disconnectRecentApp` | `recentAppsChanged` | `ScreenViewModel`（未绑定 UI） |

### 10.5.6 屏幕镜像 `MirrorPage`

独立于「妙享桌面」：镜像的是**电脑画面 → 平板**（电脑管家 `PadDevicePage` 的「镜像」= PadCastClone），
走电脑管家 Thrift（③）的 `padshare.coop.*`，与手机共享桌面（② 的 `desktop.*`）不是同一能力。

| 功能项 | 界面格式 | 通讯调用 | 事件回写 | 代码 |
| --- | --- | --- | --- | --- |
| 可镜像平板 | 下拉，只列 `Kind=Pad` 且带 `padMirror` 能力位的设备（宿主未给能力位时退回全部平板） | ③ `deviceCenter.getDeviceList` | `smartshare.connection.event.*` | `MirrorViewModel.RefreshAsync` |
| 镜像状态 | 页头文案：未开始 / 正在连接平板 / 正在镜像到 X / 已结束 | — | — | `SessionStatus` |
| 开始镜像 | "开始镜像"（主按钮） | ③ `padshare.coop.dropToPad` · `{deviceId, projectStatus:0}` | `coop.startDrop` / `coop.cloneModeOn` | `StartAsync` |
| 停止镜像 | "停止镜像" | ③ `padshare.coop.castExit` · `{deviceId}` | `coop.castExit` / `dropModeChanged` | `StopAsync` |
| 镜像模式复核 | 选择设备 / 刷新时查询当前模式 | ③ `padshare.coop.getCurMode` · `{deviceId}` → `{mode}` | — | `RefreshSelectedModeAsync` |
| 控制栏位置 | 隐藏 / 平板左侧 / 平板右侧（本地偏好，同时下发宿主） | ③ `padshare.coop.setDockerStatus` · `{projectStatus:0,dockerStatus}` | — | `ControlBarPosition` |
| 屏幕比例 | 与笔记本一致 / 填充平板（本地偏好 + 宿主比例策略） | ③ `padshare.coop.setPadResolution` · `{followPc}` | — | `AspectMode` |
| 音频输出 | 平板 / 电脑（本地偏好 + 宿主音频源） | ③ `padshare.coop.setAudioSource` · `{projectStatus:0,usePcAudio}` | — | `AudioOutput` |

> 电脑管家把「镜像」放在平板设备详情页；本重写把它独立成导航页，其余「妙享桌面」仍只处理手机共享桌面。

### 10.5.7 键鼠共享 / 跨设备剪贴板 `CapabilitiesPage`

~~屏幕扩展~~ 已移出实现范围（2026-11-04：依赖 UMDF/IddCx 驱动，存在电脑崩溃风险，暂不考虑），
本页现为**两分区**（键鼠共享 / 跨设备剪贴板）。**同一页里混用了两条通道**，这是最容易看错的地方：

| 分区 | 功能项 | 通道 | 通讯调用 | 事件 |
| --- | --- | --- | --- | --- |
| 公共 | 数据来源 | — | 读 `SmartShareSession.Mode` | `StateChanged` |
| 公共 | 设备下拉 | ③ Thrift | 列表 `deviceCenter.getDeviceList`（失败回落 `connection.getDeviceList`，形状同为 `{devices:[…]}`） | `smartshare.connection.event.*` |
| 公共 | 设备管理（收进「设备管理（高级）」Expander：连接 / 断开 / 设为当前 / 响铃 / 停止响铃 / 置顶） | ③ Thrift | `connection.connectDevice` / `disconnectDevice` / `switchDeviceList`（载荷键 `idhash`）、`deviceRing.startRingingDevice` / `stopRingingDevice`、`devicepin.setDevicePinned` | `smartshare.connection.event.*` |
| ~~屏幕扩展~~（已移出范围，仅存证据） | 控制栏位置 / 音频输出 | — | 只存本地（与「屏幕镜像」页分开） | — |
| ~~屏幕扩展~~（已移出范围，仅存证据） | 扩展屏开始 / 停止 | ③ Thrift | `padshare.coop.dropToPad`（`projectStatus=1 Extend`）/ `castExit`；位置 `padshare.share.setMonitorPosition` / `getMonitorPosition`（`padshare.share.*` 现只服务键鼠共享） | `smartshare.padshare.event.*` |
| 键鼠共享 | 键鼠共享总开关 | **在设置页**，不在本页 | `interconnect.setFeatureSetting` · `{"keyboardMouseShareEnabled":true/false}` | — |
| 键鼠共享 | 屏幕边缘快捷连接 / 跨屏布局 | — | 只存本地 | — |
| 键鼠共享 | 确认键鼠接管 / 开始 / 退出 | ③ Thrift | `padshare.mouseTrigger.confirmShare`、`padshare.share.start` / `exit` | `smartshare.padshare.event.*` |
| 跨设备剪贴板 | 同步开关 | ③ Thrift | `relayBox.clipboardSync.getSwitch` / `setSwitch` | — |
| 跨设备剪贴板 | 显示托盘图标 / 快捷键 | — | 只存本地 | — |
| 跨设备剪贴板 | 打开剪贴板面板 | ③ Thrift | `relayBox.openSmartClipBoard` | `relayBox.event.clipboardSync.*`（页面只收含 `clipboard` 的回调，保留最近 30 条） |

> 分区内还有尚未开放界面的协议能力（Miracast、耳机、通话、相机、NFC、热点、接续、远程文件），
> 方法都实现了、入口已收敛（[06-winui3-rewrite.md](06-winui3-rewrite.md) §7 阶段五）。
> 热点的"请求/断开"走 ②（`requestHotspot` / `disconnectHotspot`），与电脑管家的 `netcollab.*` 是两套。

### 10.5.8 设置 `SettingsPage`

| 功能项 | 界面格式 | 通讯调用 | 事件/回写 |
| --- | --- | --- | --- |
| 账号卡片 | 账号名 + 网络状态 + 四个按钮：登录 / 退出登录 / 接受隐私协议 / 刷新 | `getAccountStatus`、`getNetworkStatus`；动作分别 `interconnect.login` / `logout` / `acceptPrivacyConsent` | `accountChanged` |
| 功能开关组 | 四个 `ToggleSwitch`：文件互传 / 共享桌面 / 跨设备剪贴板 / 键鼠共享；写回后立即重读 | `getFeatureSettings`；`interconnect.setFeatureSetting` · `{key:bool}` | — |
| 保存目录 | 只读路径 + "选择文件接收目录" | `interconnect.setFeatureSetting` · `{"fileTransferSaveDirectory":"…"}` | — |
| 数据来源 | "重新连接"（**已移除 Mock 开关**：不提供演示数据与手动 Mock 开关） | 无 RPC（`InterconnectSession.ReconnectNativeAsync`） | `Session.StateChanged` |
| 原生宿主 | 路径 + 命中来源（`configured/registry:app-paths/registry:install-path/scan`）；"探测 MiPcContinuity.exe" / "重新连接" | 无 RPC（`NativeHostLocator.Locate`） | — |
| 投屏画面 | "嵌入到本窗口"开关 | 无（本地 `settings.EmbedMirrorWindow`） | — |
| 环境自检 | "检查 Wi-Fi / 蓝牙 / 账号 / 互联开关" + 结果文案 | `interconnect.checkEnv` · `{autoFix?}` → `{wifiEnabled,bluetoothEnabled,accountLoggedIn,interconnectEnabled,allReady}` | — |
| 系统通知 | 可用性文案 + "同步手机通知到电脑"开关 + "发送测试通知" | 无 RPC（`AppNotificationManager` 注册状态；开关只写 `settings.json`；`interconnect.notify.show` 到达时转成 WinRT 通知） | `NotifyOnPhoneNotification` 即时提示 |
| 检查更新 | "检查更新"按钮 + 返回体（超过 800 字符截断） | `interconnect.checkUpdate`（TASK 类，60s） | — |

> 系统通知与检查更新入口已接入；三项诊断（平台 / 私有网络 / 定位授权）在 `SettingsViewModel`
> 里已实现但**当前页面没有入口**。对应表格见 §10.7.3 与 §10.9，接入口时不需要改契约层。

---

## 10.6 MiService 调用

### 10.6.1 两个同名物，别混

| 名字 | 是什么 | 在哪 | 本文关心什么 |
| --- | --- | --- | --- |
| **MiService（SSO 通知管道）** | 小米 PC 侧账号服务（本机为 `Timi Personal Computing\MiService\4.1.1.726`），管道只用来接收登录/登出通知 | 原版 Electron 主进程 `src/main/libs/xiaomi/miservice-pipe.js` | 帧格式与 appId（§10.6.2） |
| **Mi Service（BLE GATT 服务 0xFE95）** | 米家蓝牙设备的 GATT 服务，读设备身份、写 token | `src/MiHome.Ble` | 特征值表与调用（§10.6.3） |

两者除了名字里的 "Mi Service" 没有任何关系；一个是**桌面账号**通道，一个是**蓝牙**通道。

### 10.6.2 HyperConnect → MiService 登录通知（④）

用途：小米账号在商店/账号中心登录或登出后，通知本机 MiService 同步登录态。**不是业务数据通道**，
不返回任何业务信息，只有 `result` 成败。

| 项 | 值 |
| --- | --- |
| 端点 | `\\.\pipe\B582BD8E-707D-4B6A-A7DF-15819DB2C13C`（固定 GUID） |
| 帧 | 4 字节全 0 前缀 + protobuf-lite（varint，7 bit/字节） |
| 请求 | `login_req` = 字段 3 → `{ 1: appId(44), 2: 1 }`；`logout_req` = 字段 11 → 同结构 |
| 响应 | 字段 4 → `login_rsp{appId,result}`；字段 12 → `logout_rsp{appId,result}` |
| 成功 | `result == 0` 才算成功；非 0 只记日志，不重试 |
| 连接 | 失败/关闭后 **每 5s** 重连；连接成功把重试计数清零；`status` 只在 0/1 变化时回调 |
| 证据 | `miservice-pipe.js`（A 级）；常量 `RTe = 44`、`mM = 0`、`_I = 2` |

状态机（原版行为，逐条对齐）：

```
connect() ──成功──► status=1 ──► 可发 login_req / logout_req
   │                                  │
   └─失败/close──► status=0 ──► 5s 后 connect()  （循环，直到 destroy()）
收到 login_rsp(result=0) ──► onLoginNotify(appId)
收到 logout_rsp          ──► onLogoutNotify(appId)
```

**重写侧的实现**：`src/MiHome.Interconnect/Hosting/MiServicePipeClient.cs` 按上表逐字节实现
（`MiServicePipeProtocol` 负责 4 字节 0 头 + 手写 varint 编解码，黄金向量见 `MiServicePipeTests`），
由 `MiServiceAccountBridge` 统一驱动：

- 账号有两个入口（米家扫码登录、`interconnect.login`），**都只经账号门面**上报，不各自碰管道；
- 门面把两路来源合并成「任一已登录即已登录」，只在整体状态变化时发 `login_req` / `logout_req`，
  重复状态去重；
- 管道重连后自动补发一次当前状态（幂等）；
- 桌面端接线：`App.OnLoggedIn` / `App.SignOut`（米家）、`InterconnectSettingsViewModel` 登录登出
  与 `interconnect.accountChanged` 事件（互联）、启动时按本地凭据与 `getAccountStatus` 各对齐一次；
- 可见性：启动写一行 `app.log`（已启动 / 已连接 / 未连接原因），设置页「设备互联 → 账号」卡片实时显示
  `系统账号通道：已连接 · 未连接（原因）· 当前平台不支持`。

不做的事：系统 MiService 的登录态仍只由本应用单向通知，**不反向读取**（管道没有查询接口）。

**外部广播与回声**（对应原版 `VC` 标志，§10.6.2 末尾的 `setLoginNotifyCallback`）：
`login_rsp` / `logout_rsp` 若不是本进程刚发出去的请求的回包，就是**其它小米应用**在账号中心 / 商店
登录登出后 MiService 的广播。门面用 3 秒回声窗口过滤自己的回包，其余通过
`MiServiceAccountBridge.ExternalNotificationReceived` 交给上层；上层对齐本地账号态：
`Logout` 广播清掉本机凭据（且不回发 `logout_req`，`AcceptExternalState` 会把记账同步为未登录），
`Login` 广播刷新账号信息，本机没有凭据时提示扫码补授权。

**账号资料与头像**：扫码确认的轮询响应里直接带 `nickName` / `icon`（原版 `pollQrSession` 的
`cookies.nickName` / `icon`），客户端存进凭据扩展字段，随 `auth.json` 持久化；头像按魔数
（PNG / JPEG / GIF / WebP）下载到 `<数据目录>/avatars/<userId>.<ext>`，二次启动命中缓存不再联网，
下载失败回退「渐变底 + 昵称首字」占位。标题栏登录胶囊已登录时显示圆形头像 + 昵称，
点击弹账号面板（账号设置 / 退出登录），未登录保持点击扫码。

### 10.6.3 MiHome.Ble 的 Mi Service GATT 调用

服务 UUID `0xFE95`，16 位特征值按 Bluetooth SIG 基数展开（`MiBleUuids.Expand`）。

| 短 UUID | 特征值 | 权限 | 长度 | 本库使用 |
| --- | --- | --- | --- | --- |
| `0x0001` | Token | 写/通知 | 12 字节 | `WriteTokenAsync`（长度必须 12，否则抛 `ArgumentException`） |
| `0x0002` | Product ID | 读 | 2 字节（**小端**） | `ReadProductIdAsync` |
| `0x0004` | Version | 读 | 协议 10 字节（`x.x.x_xxxx`，UTF-8；实现只校验 ≥1 字节） | `ReadVersionAsync` |
| `0x0005` | WiFi 配置 | 写/通知 | — | 未实现 |
| `0x0010` | Authentication | 写 | 4 字节 | 未实现 |
| `0x0013` | Device ID | 读/写 | 协议 20 字节字符串（实现只校验 ≥1 字节） | `ReadDeviceIdAsync` |
| `0x0014` | Beacon Key | 读 | 12 字节 | 未实现 |
| `0x0015` | Device List | 写/通知 | 20 字节 | 未实现 |
| `0x0016` | Security Auth | 写/通知 | 20 字节 | 未实现 |

调用形态：

```csharp
var mi = new MiServiceClient(connection);          // 不自动连接，连接由平台层负责
int pid    = await mi.ReadProductIdAsync();        // data[0] | data[1] << 8
string ver = await mi.ReadVersionAsync();          // UTF-8，去尾部 \0
string did = await mi.ReadDeviceIdAsync();
await mi.WriteTokenAsync(token12Bytes, ct);        // withResponse = true
```

- 平台差异全部收在 `IBleGattConnection`（读特征值 / 写特征值），协议层零平台依赖。
- `ReadAsync` 会校验最小长度，短包直接抛 `MiBleException`（而不是返回半截字符串）。
- **未实现认证**：标准认证（`0x0016` Security Auth）与增强认证（`0x0010`）涉及 ECDH 协商与挑战应答；
  未认证前多数固件会拒绝其它特征值的读写，因此本库只覆盖"身份读取 + token 写入"这一层，
  不假装能控制设备（[README](../../README.md) §6 "BLE 覆盖范围" 已列为有意取舍）。

### 10.6.4 与 ② 的边界

| 场景 | 走哪条 | 结果 |
| --- | --- | --- |
| 互联服务里的账号登录/登出 | ② `interconnect.login` / `logout` | 影响设备互联的账号态 |
| 通知操作系统 MiService | ④ 登录通知管道 | 影响其它小米应用的账号态（本重写未接） |
| 蓝牙设备绑定 / 身份识别 | Mi Service GATT | 影响 BLE 设备（与桌面账号无关） |

---

## 10.7 载荷与字段约定

### 10.7.1 结果与错误

| 形态 | 例子 | 处理 |
| --- | --- | --- |
| 动作成功 | `{"result":{"accepted":true}}` | `OperationResult.Accepted == true` |
| 业务拒绝 | `{"result":{"accepted":false,"reason":"FILE_TRANSFER_DEVICE_BUSY"}}` | **不抛异常**，界面按 `Reason` 提示 |
| 传输层 / 协议失败 | JSON-RPC `error` / 管道断开 / 超时 | 抛 `InterconnectException`，界面 `StatusMessage = ex.Message` |

`InterconnectException.Code` 取 12 个业务码或 `-32601`；`IsRetryable` 只看
`NATIVE_HOST_NOT_READY / NATIVE_RPC_TIMEOUT / NATIVE_RPC_DISCONNECTED / ACCOUNT_REQUIRED /
PERMISSION_REQUIRED / NATIVE_OPERATION_FAILED` 六个。

### 10.7.2 ID 与数值

| 字段 | 规则 |
| --- | --- |
| `deviceId` | 原生按十六进制解析（`"10001"` → `0x10001`），事件/状态回写 **8 位小写**（`"00010001"`）；`DeviceIdCodec.Normalize` 统一，等价比较用 `AreEquivalent` |
| `operationId` | 规范 id；原生 `taskId` 只作为候选与 `NativeTaskId` 保留，**不改原生 id** |
| 热点 id | 规范 operationId ↔ 原生 id 双向映射（`TransferProgressNormalizer`） |
| 体积 / 进度 | `currentSize`/`totalSize` 字节；总大小在发送前本地统计，非普通文件不填；`Progress` 0–100 |
| 设备电能 | `getDeviceBatteryLevel` 两种返回形状都要读（数字 / 对象） |

### 10.7.3 事件 → 界面落点

| 事件 | 消费方 | 行为 |
| --- | --- | --- |
| `deviceListChanged` | `DevicesViewModel`（按载荷更新）；其它页面进入/刷新时自行 `listDevices` | 更新设备列表 |
| `addDeviceQrStatusChanged` | `DevicesViewModel` | 更新扫码状态；`success` 关闭对话框并刷新 |
| `transferProgress` | `TransfersViewModel` | 归一化后更新/插入条目；`completed` 弹完成通知 |
| `transferArrived` | `TransfersViewModel` | 生成待确认项 + 到达通知 |
| `transferHotspotConfirmRequired` / `…ConnectResult` | `TransfersViewModel` | 合成占位进度 / 失败进度 |
| `sharedDesktopStatus` | `ScreenViewModel` | 更新状态文案与中断原因 |
| `recentAppsChanged` | `ScreenViewModel` | 重拉最近应用（界面未展示） |
| `notify.show` | `NotificationService` | WinRT 通知（字段宽松读取） |
| `settingsChanged` / `networkChanged` / `accountChanged` / `nativeError` | 无消费者 | 界面按需手动刷新 |

> 未消费不等于没用：这些事件在路由层照常分发，接新页面时直接订阅 `EventReceived` 即可。

### 10.7.4 本地设置 vs 原生设置

| 类型 | 例子 | 存哪 |
| --- | --- | --- |
| 原生可读写 | `fileTransferSaveDirectory`、`keyboardMouseShareEnabled`、剪贴板开关、平板协同位置 | 原生（② 或 ③） |
| 仅本地偏好 | 控制栏位置、屏幕比例、音频输出、快捷键、托盘图标、跨屏布局、接收范围、五类互联开关 | `%LOCALAPPDATA%\MiHome.HyperConnect\settings.json` |
| 只读诊断 | 原生宿主路径/来源、通知可用性、协议版本 | 进程内状态 |

本地文件键名与代码字段一一对应（`Services/SettingsService.cs` 的 `SettingsData`），
改键名等于丢用户配置，**不做重命名**。

---

## 10.8 降级与一致性

| 场景 | 行为 |
| --- | --- |
| 原生宿主不存在 / 未握手 | ② 返回 `NATIVE_HOST_NOT_FOUND` / `-32600 Handshake required`；会话保持未连接并显示原因（**不回退 Mock**） |
| 电脑管家未安装 / 管道不在 | ③ 连接失败 → 30s 退避重试；仍失败则 `SmartShareSession` 保持未连接并显示原因（**不回退 `MockSmartShareHost`**） |
| 宿主不支持某方法 | `refreshFileTransferDiscovery` 返回 `-32601` → `TryRefresh…` 返回 `null`，界面提示"不支持"而不是报错 |
| 设备忙 | 返回 `FILE_TRANSFER_DEVICE_BUSY`，界面提示"设备正忙于其他传输" |
| 业务错误 | **不降级、不重试**，错误原文进 `StatusMessage`（避免掩盖真实原因） |
| 传输层错误 | 抛 `InterconnectException`，退避重连由 `JsonRpcClientLink` / Thrift 连接池负责 |
| 通知不可用（未打包） | `NotificationService.IsAvailable=false`，只影响系统通知，不影响功能 |
| 无 MiService 管道 | 记账在本地：门面照常维护账号态，管道连上后补发一次；连不上不影响登录与设备控制 |
| 无原生服务但要看界面 | 只在单元测试里用 Mock 宿主（`MockInterconnectServer` / `MockSmartShareHost`）；运行期不提供 Mock 开关，界面保持未连接并显示原因 |

---

## 10.9 未覆盖与待验证

| 项 | 现状 |
| --- | --- |
| MiService 登录通知管道 | 已接入（§10.6.2）；协议侧只做单向通知，未验证真机 MiService 的 `result` 语义 |
| `submitFeedback` 载荷 | 逆向未确认字段，界面只保留方法、未伪造参数 |
| `interconnect.notify.show` 完整 IDL | 只按 `title/body/content/text/message` 宽松读取，缺字段时回退原始 JSON |
| `interconnect.notify.progress` / `notify.close` | 未消费（手机通知进度条 / 关闭动作） |
| `settingsChanged` / `networkChanged` / `accountChanged` | 都未做界面增量刷新；`accountChanged` 已接到账号门面（触发一次 `getAccountStatus` 后同步 MiService） |
| `openFileTransfer` | 实测回 `{accepted:false, reason:"MiDropUI not available"}`，界面未提供入口 |
| ⑤ 单实例 / ⑥ 本机 HTTP / ⑦ 深链 | 原版有，重写未实现（06 §7 阶段七） |
| Mi Service GATT 认证 | 未实现（ECDH + 挑战应答），只做身份读取与 token 写入 |
| 事件静默 5 分钟、心跳 15s | 契约里有常量、原 Electron 未实现，重写侧是否启用需实测确认 |
