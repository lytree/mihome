# 10 · 通讯与界面功能格式（规范对照）

> **2026-11-04 口径更新**：旧 Thrift 通道与门面已整栈移除。本文中涉及它的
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
| 通讯调用 | `InterconnectClient` | 一个功能对应一个或几个强类型方法，方法名与逆向契约逐字一致 |
| 载荷格式 | `Protocol/*`、`Client/*Codec` | 帧、信封、字段名、成功判定、错误码、ID 归一化规则 |

界面不直接拼 JSON：所有参数在契约层拼装并做本地校验，界面只处理 `OperationResult`（`Accepted` / `Reason`）
或模型对象。因此**改界面一般只动 VM，改字段只动契约层**。

---

## 10.2 调用链

```
XAML Page ──► ViewModel ──► AppServices（进程内单例）
                              ├─ InterconnectSession
                              │    ├─ InterconnectClient ──► NativeInterconnectHost（C# 作 JSON-RPC 服务端 + 拉起 MiPcContinuity.exe）
                              │    └─ MockInterconnectServer（同帧 / 同握手 / 同分发）
                              └─ NotificationService（WinRT 通知）
```

- `InterconnectClient.EventReceived(topic, payload)` 是**唯一**的推送入口，各 VM 在构造时订阅、在 `Detach()` 时退订。
- `AppServices.Post` 负责把回调切回 UI 线程（RPC 读线程不能直接弹通知/改 `ObservableCollection`）。

---

## 10.3 通道格式总表

| # | 通道 | 端点 | 帧 / 信封 | 认证 | 超时 / 重连 | 代码落点 |
| --- | --- | --- | --- | --- | --- | --- |
| ① | Electron IPC（**原版**，重写后不存在） | 进程内 `ipcMain`/`ipcRenderer` | 通道名 + 结构化参数；事件走 `interconnect:event:<topic>` | 无 | — | 仅逆向参照：04 / generated |
| ② | 互联 JSON-RPC | `\\.\pipe\miclaw-interconnect-<md5(用户名)>` | `[u32 大端长度][UTF-8 JSON]`，上限 16 MiB | 会话握手 `system.handshake` + clientId | query 15s / command 30s / task 60s；退避 1/2/5/10/30s | `Rpc/JsonRpcServerHost`、`Rpc/JsonRpcClientLink`、`Hosting/NativeInterconnectHost` |
| ④ | MiService 登录通知 | `\\.\pipe\B582BD8E-707D-4B6A-A7DF-15819DB2C13C` | 4 字节 0 头 + protobuf-lite(varint) | 无 | 失败后 5s 重连 | **原版有、重写未接入**（见 §10.6.2） |
| ⑤ | 单实例 argv 转交 | `127.0.0.1:<随机端口>` | 首行 token + 每行一个 JSON 数组 | 32 位十六进制 token（见 07 §7.5） | 客户端 3s | 原版有，重写未实现（后续阶段） |
| ⑥ | 本机 HTTP | `127.0.0.1:0` | HTTP + JSON | dev driver 带 token | — | 原版有，重写未实现 |
| ⑦ | 自定义深链 | `miclaw://` / `hyperConnect://` | URL（host 决定路由，query 带数据） | 系统协议注册 | — | 原版有，重写未实现 |
| — | 进程内 Mock（**仅单元测试**） | `InMemoryTransport` / `MockInterconnectServer` | **与 ② 完全相同**的帧与分发（运行期不启用） | — | — | `Mock/*` |

> ①② 是重写真正在用的两条通道；④⑤⑥⑦ 是原程序有、本重写未覆盖的（原因与缺口见 §10.9）。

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

### 10.4.4 ④⑤⑥⑦

不承载本次重写的界面功能，格式细节以 [07-comm-channels.md](07-comm-channels.md) §7.4–§7.9 为准；
其中 ④ 与界面功能相关的部分单独放在本文 §10.6。

### 10.4.5 Mock 与真机同格式

- `MockInterconnectServer` 用 `InMemoryTransport` 走**真实的** 4 字节帧 + `system.handshake` + 方法分发，
  所以界面在 Mock 下测到的行为与真机一致（只有数据是假的）。
- 回退判定：**已移除**——运行期不回退 Mock（`InterconnectSession.AllowMockFallback` 在 `src/` 中已不存在；找不到宿主时会话保持未连接并显示原因）。

---

## 10.5 界面功能格式矩阵

### 10.5.0 导航

| 层级 | 标签 | `Tag` | 页面 | 说明 |
| --- | --- | --- | --- | --- |
| 一级 | 设备 | `devices` | `DevicesPage` | 米家设备（与互联无关） |
| 一级 | 场景 | `scenes` | `ScenesPage` | 米家场景 |
| 一级 | 自动化 | `automation` | `AutomationPage` | 米家自动化 |
| 二级 | 概览 | `ihome` | `InterconnectDevicesPage` | **2026-11-04 合并**：设备面板 + 能力卡片（原「互联设备」页并入概览，导航不再单列） |
| 二级 | 设备互联 | `iconnect` | `ConnectPage` | 已接入能力清单 + HC 会话状态（五个本地开关已删除） |
| 二级 | 文件互传 | `itransfers` | `TransfersPage` | 文件互传全量页（列表 / 接收确认 / 取消） |
| 二级 | 妙享桌面 | `iscreen` | `ScreenPage` | 共享桌面 + 投屏画面宿主区 + 最近应用 |
| 二级 | 跨设备剪贴板 | `ikeyboard` | `CapabilitiesPage` | 剪贴板开关与状态回读 |
| — | 设置 | `settings` | `SettingsPage` | 账号 / 外观 / 通知；「设备互联」区块：宿主、账号通道、隐私协议、一键体检、检查更新 |
| — | 诊断 | `diagnostics` | `DiagnosticsPage` | **2026-11-12 新增**：互联运行时（`micont_service`）状态监测 + 软件日志 / 原生运行时日志查看，见 §10.5.8 |

### 10.5.1 概览（原「互联设备」）`InterconnectDevicesPage`

> **2026-11-04 合并**：原首页（本机名 + 小米互传 / 妙享桌面两张纯跳转卡片）已删除，
> 「互联设备」页并入概览并去掉独立导航项；页面结构见 §10.5.3。
> `Tag` 仍是 `ihome`；旧标签 `idevices` 保留映射到同一页，避免残留配置落到米家设备页。

### 10.5.2 设备互联 `ConnectPage`

| 功能项 | 界面格式 | 通讯调用 | 说明 |
| --- | --- | --- | --- |
| 已接入能力清单 | 只读列表：设备互联 / 小米互传 / 妙享桌面 / 跨设备剪贴板 | 无 | **2026-11-04 移除 5 个假开关**（优先局域网 / 节能 / 应用接续 / 低电量 / 汽车网络）：HC 侧没有对应 `setFeatureSetting` 键，拨了不影响任何行为 |
| 数据来源提示 | 只读文本："本机原生互联服务" / "尚未连接原生宿主（不回退 Mock）" | 读 `InterconnectSession.StatusText` | — |

### 10.5.3 概览 › 设备面板与能力卡片 `InterconnectDevicesPage`

页面由左「设备面板」(`DevicePanelControl`) + 右「能力卡片」(`CapabilityCardsControl`) 组成。

| 功能项 | 界面格式 | 通讯调用（方法 · 载荷 → 返回） | 事件回写 | 代码 |
| --- | --- | --- | --- | --- |
| 设备列表（切换选择） | **页内常驻列表**（2026-11-17 由「页头下拉 Flyout」改成电脑管家外壳的列表形态）：每台一张小卡 = 品类字形 + 名称 + 在线圆点 + `CapabilitiesText`，选中行整行强调色调；台数多时列表内部滚动（`MaxHeight=252`） | `interconnect.listDevices` · 无参 → `InterconnectDevice[]` | `interconnect.deviceListChanged` · `{devices:[…]}` | `DevicesViewModel.RefreshAsync` / `ApplyDevices` |
| 刷新 | 列表标题行右侧图标按钮（`ShellGhostButtonStyle`，字形 `E72C`） | 同上（重拉） | — | `RefreshCommand` |
| 移除 | 列表底部按钮，宿主实现了 `removeDevice` 才出现，成功后同时删本地历史 | `interconnect.removeDevice` · `{deviceId}` → `OperationResult` | 重拉列表 | `RemoveAsync` + `DeviceHistoryStore.Remove("default", id)` |
| 扫码添加 | 列表底部按钮（宿主实现了 `requestAddDeviceQr` 才出现）+ 页内内联卡片（`IsQrActive` 可见）；状态 `waiting/scanned/confirming/success/cancelled/expired/failed` | `interconnect.requestAddDeviceQr` · 无参 → **实测只回 `{sessionId,expiresAt,refreshAfterMs}`，`qr` 为空**；二维码改由事件下发，不能要求响应里带 qr | `interconnect.addDeviceQrStatusChanged` · `{sessionId,status,expiresAt?,qr?{kind,value},deviceId?,device?{id,name},error?{code,message}}`；按 `sessionId` 过滤；事件可能先于响应到达（VM 先缓存） | `DevicesViewModel.AddDeviceAsync` / `ApplyQrStatus` |
| 取消扫码 | 对话框取消 | `interconnect.cancelAddDeviceQr` · `{sessionId}` | 同左（`cancelled`） | `CancelAddDeviceAsync` |
| 设置为常用 | **行内按钮**：hover 到某一行才浮出（`Tag="RowPin"` + `PointerEntered/Exited` 控制 Opacity / 命中测试），已是常用（设备 `Selected`）的那行不显示 | `interconnect.switchDevice` · `{deviceId}`；成功后写 `settings.RememberedDeviceId` | 重拉列表 | `DevicesViewModel.PinDeviceAsync` |
| 响铃查找 | **无入口**：宿主未实现 `ringDevice` / `stopRing`（2026-11-04 实测 `-32601`），界面不提供按钮 | 无 | `interconnect.ringStatusChanged`（未建模） | — |
| 设备互联设置 | 胶囊按钮 → `SelectNav("connect")` | 无 | — | `DevicePanelControl.OnConnectSettingsClick` |
| 能力卡片 › 小米互传 | **卡片本身就是发送入口**：拖文件到卡片（`AllowDrop` + 高亮）或点「选择文件」→ 发到当前选中设备；卡片内含进度条与状态行；「查看全部传输记录 ›」才跳互传页 | `interconnect.sendFileTransfer` · `{deviceId,filePaths[]}`（校验走 `TransferDropPolicy`，与互传页同一条规则） | `interconnect.transferProgress`（按 `deviceId` 过滤到当前设备；`Percent` 0-1 → 进度条 0-100） | `CapabilityCardsControl` + `DevicesViewModel.SendFilesAsync` |
| 能力卡片 › 妙享桌面 | 整卡点击跳「妙享桌面」页 | 无（读当前设备能力位） | — | `CapabilityCardsControl` |

> **设备列表只做增量对齐（2026-11-17）**：`DevicesViewModel.ApplyDevices` 不再 `Clear()` + 逐条 `Add`。
> 宿主每 5 秒兜底轮询、回调侧也会推 `deviceListChanged`，整批重建会让打开着的下拉列表闪成空白，
> 选中项也会被 `SelectedItem` 回写成 `null`。现在按 id（`DeviceIdCodec.Normalize`）比对：
> 同 id 同内容**完全不动集合**（一次 `CollectionChanged` 都不发），只有新增 / 消失 / 内容变化才 `Insert` / `RemoveAt` / 单条 replace；
> 选中设备换实例时走 `BindSelectedDevice(..., switchDevice: false)`，只换引用、不重跑「切设备」副作用
> （清传输进度、重置响铃、重写子 VM 状态行）——那些副作用也是「点下拉就闪」的一部分。
> `RefreshFeatures` 同理，`DeviceFeature` 是 record，清单等价时跳过重建。
>
> **算法与外壳一致（2026-11-17 反编译确认）**：`XiaomiPCManager.dll`（6.0.0.39）的
> `ControlCenter.ViewModels.DeviceCenterListViewModel.SynchronizeDeviceCollection` 就是这么写的——
> 逐位比对、`Move`、`Insert`、尾部裁剪，全程不 `Clear`；外壳那边条目是稳定的 `DeviceModel`
> （引用相等即内容相等），我们的是不可变快照，所以「相等」换成 `IsSameDevice` 的逐字段比较。
> 另外确认：**外壳 39 个 BAML 里没有任何 `ComboBox`**，设备切换是 `DeviceCenterListPage` 的
> `ItemsControl` + 单条 `DeviceCenterListItemControl`（连接态写在条目上，不是选中态）；
> 互联那页本身在 WebView2 里（`dist/static/js/main.js`），也是列表形态。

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
| 共享桌面状态 | 页头 + 状态文案映射 `closed/opening/open/active/interrupted/failed`；**reason 码翻成中文**（`command-accepted` / `mirror-connecting` / `mirror-connected` / `main-window-closed` / `mirror-closed` / `command-closed`），原始码只进日志 | `interconnect.getSharedDesktopStatus` · 无参 → `{status,reason?}`；`getSharedDesktopFocus` → `{focused}` | `interconnect.sharedDesktopStatus` · `{deviceId,status,reason,operationId}` | `GetSharedDesktopStatusAsync` / `DescribeSharedDesktopStatus` |
| 打开后的超时提示 | 打开请求 15 秒还停在 `opening`（手机未解锁 / 未在弹窗点允许）时，状态行提示「请解锁亮屏后重试」并写日志；手机一旦响应即取消监控 | 无（本地计时器） | — | `ScreenViewModel.StartOpenWatchdog` |
| 任务栏入口 / 自动隐藏标题栏 | 两个 `ToggleSwitch`（本地偏好） | 无 | — | `settings.SharedDesktopTaskbarEntry` / `AutoHide*` |
| 快捷键（返回上级/回到桌面/最近任务） | 三个文本框，默认 `Alt+B/H/R`，"恢复默认" | 无（只存本地） | — | `settings.SharedDesktopShortcut*` |
| 刷新 / 打开 / 激活 / 断开 | 四个按钮；断开带原因 `"user"` | `openSharedDesktop{deviceId}` / `activateSharedDesktop` / `disconnectSharedDesktop{reason}` | `sharedDesktopStatus` | `OpenAsync` / `ActivateAsync` / `DisconnectAsync` |
| 投屏返回键（**宿主未实现**，2026-11-04 实测 `-32601`） | "发送返回键"；宿主自报不含该方法时置灰并提示 | 设计载荷 `{command:"back", down:true}` + `{…,down:false}`；当前宿主不发 | — | `SendBackKeyAsync` |
| 投屏画面 | 内容岛 + 原生 `MiScreenShare.exe` 窗口嵌入；"嵌入到本窗口"可关（回退独立窗口） | **无 RPC**（HWND 互操作） | — | `Services/MirrorWindowHost.cs`、`WindowInterop.cs` |
| 侧栏位置记忆 | **API 保留、界面未展示** | `interconnect.updateScreenExtensionSidebarPosition` · `{position}` → `{persisted,position}` | — | `SaveSidebarAsync`（未绑定） |
| 最近应用 | 卡片列表：40px 图标（裸 base64 解码，失败回退首字母）+ 名称 + 包名 + "打开" / "断开"；顶部"刷新" | `interconnect.getRecentApps` · **必须带 `{deviceId}`**（空参数实测回 `{apps:[]}`）→ `{apps:[{id,name,packageName,iconUrl}]}`；打开前 `checkAppIsValid{deviceId,appId}` → `{valid}`，失效则回退 `openSharedDesktop{deviceId}`；`openRecentApp{deviceId,appId}` / `disconnectRecentApp{deviceId,appId}` | `recentAppsChanged` · `{deviceId,apps[]}`（按 `deviceId` 匹配当前设备才刷新） | `ScreenViewModel.LoadRecentAppsAsync` / `RecentAppItem` |

### 10.5.6 跨设备剪贴板 `CapabilitiesPage`

本页只有**跨设备剪贴板**一个分区，全部走 ② 互联 JSON-RPC（`interconnect.*`）：

| 功能项 | 界面格式 | 通讯调用 | 事件 |
| --- | --- | --- | --- |
| 数据来源 | — | 读 `InterconnectSession.StatusText` | `StateChanged` |
| 设备下拉 | 列支持 `clipboard` 能力位且在线/可用的设备 | 由设备列表推导，不额外查询 | `deviceListChanged` |
| 同步开关 | 开关（写后**必须回读**，以原生值为准） | `interconnect.setFeatureSetting` · `{"key":"crossDeviceClipboardEnabled","value":true/false}` → `interconnect.getFeatureSettings` 回读 | — |
| 显示托盘图标 / 快捷键 | 只存本地 | — | — |
| 开关被拦下的原因 | 页内提示：断连 / 无目标设备 / 设备不可用 / 离线 / 能力位不支持 | 由 `ClipboardSyncPolicy` 判定，不下发 | — |

> 剪贴板内容的真正收发由原生宿主（`MiSmartShareDLL.dll` 的 `ClipboardSyncServiceMgr` + `dist_clipboard.dll`）完成，
> 本层只负责开关与状态回读；`setFeatureSetting` 直接传 `{"crossDeviceClipboardEnabled":true}` 会报参数错误，
> 必须用 `{key,value}` 形式。

### 10.5.7 设置 `SettingsPage`

| 功能项 | 界面格式 | 通讯调用 | 事件/回写 |
| --- | --- | --- | --- |
| 账号卡片 | 账号名 + 网络状态 + 四个按钮：登录 / 退出登录 / 接受隐私协议 / 刷新 | `getAccountStatus`、`getNetworkStatus`；动作分别 `interconnect.login` / `logout` / `acceptPrivacyConsent` | `accountChanged` |
| 功能开关组 | 四个 `ToggleSwitch`：文件互传 / 共享桌面 / 跨设备剪贴板 / 键鼠共享；写回后立即重读 | `getFeatureSettings`；`interconnect.setFeatureSetting` · `{key:bool}` | — |
| 保存目录 | 只读路径 + "选择文件接收目录" | `interconnect.setFeatureSetting` · `{"fileTransferSaveDirectory":"…"}` | — |
| 数据来源 | "重新连接"（**已移除 Mock 开关**：不提供演示数据与手动 Mock 开关） | 无 RPC（`InterconnectSession.ReconnectNativeAsync`） | `Session.StateChanged` |
| 原生宿主 | 路径 + 命中来源（`configured/registry:app-paths/registry:install-path/scan`）；"探测 MiPcContinuity.exe" / "重新连接" | 无 RPC（`NativeHostLocator.Locate`） | — |
| 投屏画面 | "嵌入到本窗口"开关 | 无（本地 `settings.EmbedMirrorWindow`） | — |
| 一键体检（环境 + 网络） | "一键体检"按钮 + 四行环境结论（账号 / Wi-Fi / 蓝牙 / 互联开关）+ 一行网络（类型 / 局域网 / 热点） | `interconnect.checkEnv` · 无参 → `{accountLoggedIn,wifiEnabled,bluetoothEnabled,interconnectEnabled,allReady,fixedItems[]}`；`interconnect.getNetworkStatus` · 无参 → `{connected,networkType,lanAvailable,hotspotActive}` | — |
| 互联隐私协议 | "同意" / "撤回"两个按钮 + 状态行；撤回先弹 `ContentDialog` 确认 | `interconnect.acceptPrivacyConsent` / `withdrawPrivacyConsent` · `{reason:"user",source:"settings",requestedAt}` → 只在明确拒绝时 `{accepted:false,reason}`；同意状态同时写本机 `PrivacyConsentAccepted` | — |
| 系统通知 | 可用性文案 + "发送测试通知" | 无 RPC（`AppNotificationManager` 注册状态） | — |
| 检查更新 | "检查更新"按钮 + 返回体（超过 800 字符截断） | **不走 HC**：`UpdateService`（GitHub Releases）；`interconnect.checkUpdate` 宿主未实现（`-32601`） | — |

> 系统通知与检查更新入口已接入；诊断里只有平台状态可用——私网 / 定位授权两个方法在当前宿主上是 `-32601`，
> 界面按"宿主未实现"展示，不再当成错误。对应表格见 §10.7.3 与 §10.9。

### 10.5.8 诊断 `DiagnosticsPage`

> **2026-11-12 新增**。起因：设备页只能说「没有设备」，说不出「运行时服务停了 / 宿主没握手 / 账号没登」。
> 2026-11-10 本机 `XiaoMi Continuity Service` 无声退出后，两台设备全部「消失」，排查要翻三个目录。

| 区块 | 界面格式 | 数据来源 |
| --- | --- | --- |
| 运行时状态 | 状态胶囊（运行中 / 已停止 / 其它）+ 明细行：服务状态、服务名、启动类型、PID、可执行文件、原生宿主、互联链路 | SCM 只读查询（`InterconnectRuntime.Check`，`advapi32!QueryServiceStatusEx`）+ 注册表 `HKLM\SYSTEM\CurrentControlSet\Services\micont_service` 的 `ImagePath` / `Start` + `InterconnectSession.StatusText` / `LinkHealth` |
| 宿主详情 | 宿主版本 / 账号 / 原生发现台数 | `getPlatformStatus`、`getAccountStatus`、`listDevices`——**只在手动刷新时调**，轮询不碰 RPC |
| 启动运行时 | 强调色按钮，只在「服务存在但已停止」时出现 | `sc start micont_service`（UAC 提权，复用防火墙放行的提权路径） |
| 日志 | 来源下拉 + 跟随最新 + 打开目录 + 复制 + 清空显示 + 等宽只读文本（尾部 400 行） | 软件日志 `%LOCALAPPDATA%\MiHome.NET\logs\desktop-*.log`；宿主 stdout（从软件日志筛 `[native-host stdout]`）；运行时服务 `%ProgramData%\MI\Lyra\Log\micont_service_micont_*.log`；宿主日志 `<宿主目录>\micont\logs\MiPcContinuity_micont_*.log` |

> 轮询 3 秒一轮、只查 SCM 与日志尾巴；页面卸载即停。日志按块读末尾 512 KB
> （`LogTail`），运行时日志单文件 5 MB 且滚动很快，全量读会卡 UI。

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
| 原生可读写 | `fileTransferSaveDirectory`、`crossDeviceClipboardEnabled`、`keyboardMouseShareEnabled` | 原生（②） |
| 仅本地偏好 | 控制栏位置、屏幕比例、音频输出、快捷键、托盘图标、接收范围、五类互联开关 | `%LOCALAPPDATA%\MiHome.HyperConnect\settings.json` |
| 只读诊断 | 原生宿主路径/来源、通知可用性、协议版本 | 进程内状态 |

本地文件键名与代码字段一一对应（`Services/SettingsService.cs` 的 `SettingsData`），
改键名等于丢用户配置，**不做重命名**。

---

## 10.8 降级与一致性

| 场景 | 行为 |
| --- | --- |
| 原生宿主不存在 / 未握手 | ② 返回 `NATIVE_HOST_NOT_FOUND` / `-32600 Handshake required`；会话保持未连接并显示原因（**不回退 Mock**） |
| 宿主不支持某方法 | `refreshFileTransferDiscovery` 返回 `-32601` → `TryRefresh…` 返回 `null`，界面提示"不支持"而不是报错 |
| 设备忙 | 返回 `FILE_TRANSFER_DEVICE_BUSY`，界面提示"设备正忙于其他传输" |
| 业务错误 | **不降级、不重试**，错误原文进 `StatusMessage`（避免掩盖真实原因） |
| 传输层错误 | 抛 `InterconnectException`，退避重连由 `JsonRpcClientLink` / Thrift 连接池负责 |
| 通知不可用（未打包） | `NotificationService.IsAvailable=false`，只影响系统通知，不影响功能 |
| 无 MiService 管道 | 记账在本地：门面照常维护账号态，管道连上后补发一次；连不上不影响登录与设备控制 |
| 无原生服务但要看界面 | 只在单元测试里用 Mock 宿主（`MockInterconnectServer`）；运行期不提供 Mock 开关，界面保持未连接并显示原因 |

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
