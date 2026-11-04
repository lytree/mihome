# 06 · WinUI3 重写方案

> **2026-11-04 口径更新**：电脑管家 `MiSmartShareHost` / Thrift 门面 / 随包宿主已整栈移除。
> 本文中出现的 `SmartShareGateway`、`SmartShareSession`、`MockSmartShareHost`、`--bundle-smartshare`
> 等代码引用均为**历史记录**，不再存在于仓库；当前只依赖 HyperConnect。

把 `C:\Program Files\MI\HyperConnect\2.0.3.566` 里「设备互联」这一层用 C# / WinUI3 重写，
落地在 `MiHome.sln` 的同仓新项目里。本文件记录**重写边界、模块映射、语义移植点、已实现范围与后续阶段**。

> **现状（2026-11-02）**：设备互联的 WinUI 3 界面已与设备控制合并为**单一应用** `MiHome.Desktop`
> （`src/MiHome.Desktop` 项目已删除）。本文件保留重写边界与模块映射，代码落点以
> `src/MiHome.Desktop` 的互联分区为准；合并设计见 [`../desktop-merge/README.md`](../desktop-merge/README.md)。

## 1. 重写边界

原程序是 Electron 单体（`resources/app.asar` 94 MB，1665 个还原出的 TS 模块），其中只有一部分是"互联"：

| 范围 | 原程序位置 | 本次处理 |
| --- | --- | --- |
| 互联 RPC 契约 | `packages/interconnect-contract/src/{protocol,methods,events,errors}.ts` | **全部重写**（`MiHome.Interconnect/Protocol`） |
| 互联业务服务 | `packages/interconnect/src/InterconnectService.ts`（30 个模块） | **全部重写**（`Client` + `Hosting`） |
| JSON-RPC 传输 | `packages/base/src/internal/ipc/{FrameCodec,JsonRpcServer,JsonRpcBridge,endpoint}.ts` | **全部重写**（`Rpc` + `Transport`） |
| 设备历史 | `packages/interconnect/src/deviceHistory.ts` | **全部重写**（`Hosting/DeviceHistoryStore`） |
| 原生宿主拉起 | `packages/interconnect/src/nativeHostLauncher.ts` | **重写调度部分**（`Hosting/NativeHostLauncher`，只负责拉起/重启，不解析原生协议） |
| Mock 服务 | `packages/interconnect/src/testing/MockInterconnectService.ts` | **按行为重写**（`Mock/MockInterconnectServer`，仅单元测试用） |
| 渲染层 UI | `src-renderer`（React + 647 条 IPC 通道） | **按页面语义重写为 WinUI3**（`MiHome.Desktop/Views`，合并后位于桌面端互联分区） |
| miclaw Agent 平台 | `packages/engine*`（≈900 模块） | **不做**（端侧 AI Agent、技能、MCP 与互联无关） |
| 原生编解码 | `micont_rtm.dll` / `micontinuity_sdk.dll` / `libmirror.dll` | **不重写**（阶段二按需接入，见 §7） |

一句话：**协议与业务语义全部用 C# 重写，二进制编解码保持原样，UI 换成 WinUI3**。

> **无 WebView 边界**：上游两条产品线都是 Web 技术栈（HyperConnect = Electron/Chromium，
> 电脑管家 = WPF + WebView2 React SPA）。本重写的界面**只用 WinUI3 原生控件**，不引用
> `Microsoft.Web.WebView2`、不内嵌浏览器、不走 JS 桥；电脑管家侧只在协议层接入
> （Thrift 命名管道），不搬运它的 WebView 页面。

## 2. 项目结构

```
src/MiHome.Interconnect/          net10.0，零第三方依赖（只依赖 BCL），跨平台可构建
├─ Protocol/InterconnectContract.cs   协议常量、方法表、事件表、错误码、管道端点（md5）
├─ Protocol/DeviceIdCodec.cs          deviceId 十六进制规范化（原生按 hex 解析、事件回写 8 位小写）
├─ Rpc/JsonRpcFraming.cs             4 字节大端长度 + UTF-8 JSON 帧；旧版 {kind,payload} 信封
├─ Rpc/JsonRpcServerHost.cs          JSON-RPC 服务端：握手、会话表、分发、广播、反向调用、防劫持
├─ Rpc/JsonRpcClientLink.cs          JSON-RPC 客户端：握手、调用、事件、退避重连
├─ Rpc/IInterconnectChannel.cs       通道抽象：客户端连服务端 / 本进程作服务端（原生宿主）两条路径共用 InterconnectClient
├─ Transport/RpcTransports.cs        命名管道 server/client + 进程内 InMemoryTransport
├─ Client/InterconnectModels.cs      全部返回体模型（设备/账号/进度/传输状态/设置…）
├─ Client/InterconnectClient.cs      类型化门面：参数拼装 + 本地校验 + 结果解析
├─ Client/FileTransferCodec.cs       文件互传编解码：状态/进度/到达/热点事件 + 请求体（全部按原生实测形状）
├─ Hosting/TransferProgressNormalizer.cs  进度归一化 / 热点 operationId 双向映射
├─ Hosting/DeviceHistoryStore.cs     设备历史（版本 2 / 20 台 / 4320 小时 / uniDid 迁移 / 原子写）
├─ Hosting/NativeHostLauncher.cs     原生宿主进程拉起与崩溃重启（1/2/5/10/30s，最多 5 次）
├─ Hosting/NativeHostLocator.cs      宿主定位：配置 → App Paths → 电脑管家 InstallPath → 标准目录扫描
├─ Hosting/NativeInterconnectHost.cs C# 作 JSON-RPC 服务端拉起 MiPcContinuity.exe：反向调用 + 事件转发
├─ Hosting/MirrorWindowSelector.cs   投屏窗口选择策略（标题优先 / 面积兜底 / 过滤隐藏窗口）
├─ Mock/MockInterconnectServer.cs    进程内 Mock 宿主（2 台设备、扫码时序、可模拟传输进度；**仅单元测试**）
├─ SmartShare/SmartShareContract.cs   电脑管家 Thrift 契约：3 个 Thrift 方法、管道名、273 方法名（A 级）
├─ SmartShare/SmartShareModels.cs     设备/能力位/耳机降噪/投屏窗口/相机模型 + 两种结果信封解析
├─ SmartShare/SmartShareGateway.cs    类型化门面：设备连接、平板协同、Miracast、耳机、通话、NFC、相机、剪贴板、接续、远程文件
├─ SmartShare/SmartShareRpcClient.cs  外层 InvokeJson + 内层 JSON-RPC 信封 + 连接池/退避
├─ SmartShare/SmartShareBackend.cs    探活 → 回调注册（3 次重试）→ 事件桥
├─ SmartShare/Thrift/                 TBinaryProtocol 编解码 + 命名管道传输 + 连接池
└─ InterconnectException.cs          带错误码的异常（IsRetryable 由错误码表推导）

src/MiHome.Desktop/               net10.0-windows10.0.19041.0，WinUI3 非打包（unpackaged）—— 与设备控制共用同一个应用
├─ App.xaml(.cs)                    应用入口、窗口句柄、互联组合根（AppServices）初始化
├─ Views/ShellPage.xaml(.cs)        NavigationView：设备控制（设备 / 场景）+ 设备互联（概览 / 设备互联 / 互联设备 / 互传 / 妙享桌面 / 屏幕镜像 / 更多协同）+ 设置
├─ Mvvm/                            ObservableObject、RelayCommand、AsyncRelayCommand、布尔可见性转换器
├─ Services/SettingsService.cs      互联设置门面 → AppSettings.Interconnect（统一落盘 %LOCALAPPDATA%\MiHome.NET\settings.json）
├─ Services/InterconnectSession.cs  原生宿主接入 + 历史 + 进度归一化（找不到宿主时保持未连接，不回退 Mock）
├─ Services/WindowInterop.cs        Win32 互操作：枚举投屏窗口、找内容岛子窗口、SetParent/SetWindowPos 嵌入与还原
├─ Services/MirrorWindowHost.cs     投屏窗口宿主：1s 轮询 → 嵌入 → 按 XAML 区域物理像素定位 → 卸载还原
├─ Services/SmartShareSession.cs    电脑管家后端：UiService 拉起宿主 → Thrift 后端 → 事件回调（找不到宿主时保持未连接）
├─ Services/NotificationService.cs  Windows App SDK 通知（到达 / 完成 / 设备上下线）
├─ Services/AppServices.cs          互联域组合根（Settings / Session / SmartShare / Notifications / Dispatcher）
├─ ViewModels/                      互联 7 个 VM（InterconnectHome / Devices / Transfers / Screen / Mirror / Capabilities / InterconnectSettings）
└─ Views/                           互联 6 页 + 设置页内嵌 InterconnectSettingsControl（XAML 只有布局，逻辑全在 VM；妙享桌面页另有投屏宿主区）
```

两边的关系：`MiHome.Desktop`（互联分区）只额外引用 `MiHome.Interconnect`（契约层不依赖 UI，可单独打包成 nuget）。
`MiHome.Interconnect` **在 `MiHome.sln` 里**（net10.0，Linux CI 也能构建与跑测试）；
`MiHome.Desktop` **不进 sln**：`net10.0-windows` + WinAppSDK 构建资产只存在于 Windows，
进 sln 会让 Ubuntu 那条流水线直接红。CI 里单独有一个 `desktop` 作业构建它。

## 3. 模块映射表

| 原 TypeScript | C# 对应 | 说明 |
| --- | --- | --- |
| `interconnect-contract/src/protocol.ts` | `Protocol/InterconnectContract.cs`（`InterconnectProtocol`） | 协议版本 `1.0.0`、管道前缀、服务名、默认 clientId、16 MiB 上限、7 个超时 |
| `.../methods.ts` | `InterconnectMethods` | **51** 个方法常量 = 50 个 `interconnect.*` + 1 个 `system.getRemoteScreenAccessStatus`；query/command/task 登记改为 `Kinds` 字典，未登记一律 command（30s） |
| `.../events.ts` | `InterconnectEvents` | **32** 个事件名 = 31 个 `interconnect.*` + 1 个 `system.remoteScreenAccessDisabled`；`deviceImagesChanged` 是主进程内部事件，不在契约里 |
| `.../errors.ts` | `InterconnectErrors` | 12 个错误码 + `RetryableSet` / `IsRetryable` |
| `base/src/.../endpoint.ts` | `InterconnectEndpoint` | `\\.\pipe\miclaw-interconnect-md5(用户名)`，带 scope 时 md5(`用户名:scope`) |
| `base/src/.../FrameCodec.ts` | `Rpc/JsonRpcFraming.cs` | 4 字节大端长度；超 16 MiB 抛 `InvalidDataException`；EOF 返回 null |
| `base/src/.../JsonRpcServer.ts` | `Rpc/JsonRpcServerHost.cs` | 握手、会话、分发、事件通配（`*` / `prefix.*`）、反向调用、`-32600/-32601/-32603` |
| `base/src/.../JsonRpcBridge.ts` | `Rpc/JsonRpcClientLink.cs` | 握手超时、调用超时、读循环、退避重连（1/2/5/10/30s，最多 5 次，总窗口 5 分钟） |
| `InterconnectService.ts` | `Client/InterconnectClient.cs` + `Client/FileTransferCodec.cs` + `Hosting/TransferProgressNormalizer.cs` + `Hosting/DeviceHistoryStore.cs` | 每个方法一个强类型函数；本地校验、忙判断、互传编解码、进度归一化、历史读写拆成四个类 |
| `deviceHistory.ts` | `Hosting/DeviceHistoryStore.cs` | 单文件、版本 2、每账号 20 台、4320 小时、按 uniDid 迁移身份、临时文件 + 改名原子写 |
| `nativeHostLauncher.ts` | `Hosting/NativeHostLauncher.cs` | spawn/退出重启/停止监控；`MICLAW_INTERCONNECT_SOCK`、`MICLAW_INTERCONNECT_NATIVE_HOST` |
| `testing/MockInterconnectService.ts` | `Mock/MockInterconnectServer.cs` | 2 台固定设备、扫码 waiting→scanned→confirming→success、`SimulateTransferAsync` 十步进度 |
| Electron IPC（647 条） | `InterconnectSession` + 各 VM | 渲染层不再走 IPC：VM 直接调 `InterconnectClient`，事件走 `EventReceived` |
| React 页面 | `Views/*.xaml` + `ViewModels/*.cs` | 设备 / 互传 / 屏幕协同 / 设置四页 |

## 4. 关键语义移植点

这些是重写时真正容易漏的地方（都在代码注释里标了逆向出处）：

| 语义 | 逆向事实 | C# 落点 |
| --- | --- | --- |
| 帧格式 | 4 字节**大端**长度 + UTF-8 JSON，客户端与服务端同一套 | `JsonRpcFraming.WriteAsync/ReadAsync` |
| 握手 | `system.handshake`，参数 `protocolVersion/clientName/clientVersion/capabilities`；版本不一致只告警不拒绝 | `JsonRpcServerHost.HandleRequestAsync` / `JsonRpcClientLink.HandshakeAsync` |
| 会话劫持 | 保留 ID `continuity-runtime` / `xiaoai-host` 已握手时，同名新连接回 `-32600 Reserved client ID in use` 并断开；其它 ID 踢旧连新 | `JsonRpcServerOptions.ReservedClientIds` |
| 超时 | QUERY 15s / COMMAND 30s / TASK 60s / HELLO 10s / PING 5s / 心跳 15s / 事件静默 5min（后两项在原 Electron 里**只定义未实现**，重写侧自行补齐） | `Timeouts` + `TimeoutOf(method)`（按调用方法逐个取，不是全局一个值） |
| 忙碌判断 | 传输状态非 `idle` 且不在可接受集合（`waiting/cancelled/completed/failed/rejected`）→ 返回 `FILE_TRANSFER_DEVICE_BUSY`，**不抛异常** | `FileTransferStatus.IsAcceptableStatus` / `IsBusyFor`（真实 `transfers[]` 按设备过滤，旧形状回落顶层 `Status`） |
| 文件名校验 | 先拦空列表，再按 `/["*/:<>?\\|]/` 拦非法字符（错误码 `INVALID_PARAMS`，`data` 带 `unsupportedCharacters`） | `InterconnectClient.SendFileTransferAsync` |
| 设备号编码 | 原生按十六进制解析 `deviceId`（`"10001"` → `0x10001`），事件/状态回写 8 位小写（`"00010001"`）；非 hex 直接 `Invalid deviceId format` | `DeviceIdCodec.Normalize` / `AreEquivalent`；发送前统一规范化 |
| 传输状态形状 | 契约写 `{running,status,progress}`，原生实测 `{count,transfers[]}`（条目含 `fileCount/fileName/fileType/thumbnailData/message`，且已完成条目不自动清空） | `FileTransferCodec.DecodeStatus` 两种都读；`FileTransferStatus.Count/Transfers` |
| 接收确认字段 | 原生只认 `accept`；传 `accepted` 回 `Missing required params: operationId or accept` | `FileTransferCodec.BuildRespondPayload` + `RespondToTransferAsync(operationId, accept, deviceId)` |
| 未实现方法 | `refreshFileTransferDiscovery` / `sendFileListConfirmed` 在原生返回 `-32601` | `TryRefreshFileTransferDiscoveryAsync` 返回 null 表示"宿主不支持"，UI 只提示 |
| 发送代次 | 每次发送 `generation+1`；体积统计/回执只在上一个异步步骤仍是同一代次时才记账 | `TransferProgressNormalizer.BeginSend/RecordSendPreparation/RecordSendAccepted` |
| 进度归一化 | 原生上报可能只有 `currentSize`、`taskId` 与回执 `operationId` 不一致、缺 `deviceId`；都要补齐且**不修改原生 id** | `DecodeProgress`（`taskId` 作候选、`message→error`）+ `Normalize`：填 `TotalSize`（发送前统计，非普通文件则不填）、把原生 taskId 映射到 `operationId` 并保留在 `NativeTaskId` |
| 热点确认 | 规范 operationId ↔ 原生 id **双向映射**，回执发原生 id，返回 UI 规范 id | `NormalizeHotspot` / `ToNativeHotspotId` / `RespondToHotspotConfirmAsync` |
| 设备历史 | 版本 2、每账号 20 台、4320 小时、`uniDid` 身份迁移、只保留一个选中项、读失败即清空、临时文件原子写 | `DeviceHistoryStore` |
| 原生宿主重启 | 进程退出后按 `1/2/5/10/30s` 退避重启，最多 5 次；`StopMonitoring` 只停止监控不杀子进程 | `NativeHostLauncher.SpawnOnce/HandleChildFailure/StopMonitoring` |
| Mock 扫码 | waiting 立即 → 900ms scanned → 700ms confirming → 900ms success，成功后插到设备列表首位并广播 `deviceListChanged` | `MockInterconnectServer.RunQrSequenceAsync` |

## 5. UI 范围（已实现）

| 页面 | 能力 |
| --- | --- |
| **互联（设备）**（`DevicesPage`） | 左侧设备面板：下拉切换、刷新、移除、扫码添加、设为常用、响铃查找、设备互联设置跳转 + 右侧两张能力卡片（小米互传 / 妙享桌面；屏幕扩展卡片 2026-11-04 移出范围） |
| **设备互联**（`ConnectPage`） | 优先局域网互联、互联节能模式、应用接续、跨设备低电量通知、自动连接汽车网络（本地持久化） |
| **小米互传**（`TransfersPage`） | 接收范围（仅同账号 / 附近所有设备）、文件保存位置（本地 + 原生 `fileTransferSaveDirectory`）、目标设备下拉、传输状态与进度、收件确认、取消、多选发送与拖拽发送 |
| **妙享桌面**（`ScreenPage`） | 任务栏展示入口、自动隐藏标题栏和虚拟导航键、三个快捷键（默认 Alt+B / Alt+H / Alt+R，可恢复默认）+ 共享桌面打开 / 激活 / 断开与投屏画面宿主区 |
| **屏幕镜像**（`MirrorPage`） | 独立 `MirrorViewModel`：按平板能力位筛选设备，走电脑管家 `padshare.coop.dropToPad(Clone)` 开始镜像、`castExit` 停止；控制栏位置（隐藏 / 左 / 右）、屏幕比例（与笔记本一致 / 填充平板）、音频输出（平板 / 电脑）同步给宿主；会话状态由 `padshare` 事件回写 |
| ~~**屏幕扩展**（`CapabilitiesPage` §extension）~~（**2026-11-04 移出范围**：依赖 UMDF/IddCx 驱动，存在电脑崩溃风险，暂不考虑；以下为历史设计，证据保留） | 控制栏位置、屏幕排列（跳转 `ms-settings:display`）、音频输出 + 平板协同的屏幕位置 / 开始扩展 / 停止扩展（固定 `projectStatus=Extend`） |
| **键鼠共享**（`CapabilitiesPage` §keyboard） | 屏幕边缘快捷连接、跨屏布局（左 / 右 / 上 / 下）+ `padshare.mouseTrigger.confirmShare` 确认接管、开始 / 退出协同 |
| **跨设备剪贴板**（`CapabilitiesPage` §clipboard） | 跨设备剪贴板开关（电脑管家 `relayBox.clipboardSync.setSwitch`）、显示托盘图标、打开剪贴板快捷键、打开面板与 `relayBox.event.clipboardSync.*` 事件回显 |
| **设置** | 账号（登录 / 退出 / 隐私授权）、四个功能开关（文件互传 / 共享桌面 / 剪贴板 / 键鼠共享）、接收目录、外观（跟随系统 / 浅色 / 深色）、系统通知（手机通知同步 / 测试通知）；数据来源（不提供 Mock 开关，找不到宿主时保持未连接并显示原因）、原生宿主探测、投屏嵌入、环境自检、平台 / 私有网络 / 定位授权诊断、检查更新统一收进「高级设置」`Expander` |

> 每个页面里**每个控件实际调用哪条通讯、载荷字段与事件回写**，见
> [10-comm-and-ui-spec.md](10-comm-and-ui-spec.md) §10.5（逐页矩阵）。
>
> 以上布局按电脑管家 6.0.0.39 的实际页面复刻（小米互传 / 设备互联 / 妙享桌面 / 屏幕镜像 / ~~屏幕扩展~~ / 键鼠共享 / 跨设备剪贴板；屏幕扩展 2026-11-04 移出范围）。
> 电脑管家协议里能读写的项（`fileTransferSaveDirectory`、`padshare.*`、`relayBox.clipboardSync.*`）直接接后端；
> 只存在于 WPF 本地的偏好（控制栏位置、屏幕比例、音频输出、快捷键、托盘图标、跨屏布局）持久化在
> `%LOCALAPPDATA%\MiHome.HyperConnect\settings.json`。

底部状态栏显示 `InterconnectSession.StatusText`（"已连接小米互联服务" / "尚未连接 HyperConnect 原生宿主" / "连接已断开"；不再有 Mock 数据来源）。

> **功能范围收敛（2026-11-04 更新）**：二级导航只保留 设备互联 / 小米互传 / 妙享桌面 / 屏幕镜像 / 键鼠共享 / 跨设备剪贴板（+ 设置）；
> 屏幕扩展整项移出（驱动层崩溃风险，暂不考虑）。
> 远程控制、屏幕与显示、工具、反馈、网络协同（热点）、投屏接收（Miracast）、耳机、通话协作、分布式相机、
> NFC、应用接续、远程文件管理、通知同步等入口已从 UI 移除（协议层实现仍保留在 `MiHome.Interconnect`）。
> 「键鼠共享 / 跨设备剪贴板」共用 `CapabilitiesPage`，由 `Frame.Navigate(..., section)` 参数切换分区；
> 原「屏幕扩展」分区随本次移出下架。

## 6. 运行与配置

```powershell
# 直接运行（非打包 WinUI3；互联分区在左侧导航，无需米家账号也能用）
dotnet run --project src/MiHome.Desktop

# 发布绿色包
dotnet publish src/MiHome.Desktop -c Release -o out/desktop
```

启动顺序：`MainWindow.Activated`（首次）→ `AppServices.InitializeAsync()` → 按设置启动原生宿主
（`NativeInterconnectHost` 起服务端 + 拉起 `MiPcContinuity.exe`，见
[08-native-host-and-mirror.md](08-native-host-and-mirror.md)）；
拿不到宿主（未安装 / 端口被占）时会话保持未连接并显示原因，**运行期不回退 Mock**；进程内 Mock 宿主只用于单元测试。

互联设置在统一设置文件的 `Interconnect` 节（`%LOCALAPPDATA%\MiHome.NET\settings.json`）：

| 键 | 含义 |
| --- | --- |
| ~~`useMockService`~~ | 已移除（不提供手动 Mock 开关；Mock 仅供单元测试） |
| ~~`allowMockFallback`~~ | 已移除（运行期不回退 Mock） |
| `notifyOnTransfer` / `notifyOnDeviceChange` | 是否弹系统通知 |
| `nativeHostPath` | 可选：原生宿主 exe / 安装目录（留空按注册表与标准目录自动探测） |
| `embedMirrorWindow` | 投屏画面是否嵌入本窗口（默认 true；false 则用 `MiScreenShare.exe` 独立窗口） |
| `rememberedDeviceId` | 上次选中的设备 |
| ~~`useSmartShareMock`~~ | 已移除（Mock 仅供单元测试） |
| ~~`allowSmartShareMockFallback`~~ | 已移除（运行期不回退 Mock） |

设备历史默认 `%LOCALAPPDATA%\MiHome.HyperConnect\devices.json`（版本 2 的历史文件）。

构建要点（都写进 csproj 了）：

- `WindowsPackageType=None` + `WindowsAppSDKSelfContained=true`：非打包 + 自带运行时，免 MSIX 与免装 WinAppSDK
- 必须显式 `Platform=x64` / `RuntimeIdentifier=win-x64` / `PlatformTarget=x64`，否则
  `WindowsAppSDKSelfContained requires a supported Windows architecture`
- `MainWindow` 是 `Window`，**没有 `Width`/`Height` 属性**（写了会让 XAML 编译器静默失败，只回 `MSB3073`）

## 7. 后续阶段

| 阶段 | 内容 | 切入方式 |
| --- | --- | --- |
| 一（已完成） | 契约 + 业务语义 + Mock + WinUI3 四页 + 系统通知 + 设备历史 | 本仓库代码 |
| 二（已完成） | 接真实小米互联服务 | `Hosting/NativeInterconnectHost.cs`：C# 作 JSON-RPC **服务端** + `NativeHostLocator` 三级回落拉起 `MiPcContinuity.exe`，反向调用 `continuity-runtime` 并转发事件；UI 无需改动 |
| 三（已完成） | 屏幕镜像 / 投屏画面 | `libmirror.dll` 只有 C++ 修饰名导出，改为 **HWND 宿主嵌入**：`MirrorWindowSelector` + `WindowInterop` + `MirrorWindowHost` 把 `MiScreenShare.exe` 窗口嵌进屏幕协同页；可关闭嵌入回退原生独立窗口（见 08 文档） |
| 四（已完成） | 文件传输真实编解码 | 探针实测 `FileAdapter` 1.2.0.34 → `DeviceIdCodec` + `FileTransferCodec`：真实 `{count,transfers}` 状态、事件新字段、`accept` 字段、热点事件合成、deviceId hex 规范化；Mock 同步对齐（见 [09-file-transfer.md](09-file-transfer.md)） |
| 五（已完成） | 电脑管家能力（收敛后） | 接入电脑管家 `MiSmartShareHost.exe` 的 Thrift 短路：UI 只保留 **键鼠共享 / 跨设备剪贴板** 两个分区（屏幕扩展 2026-11-04 移出，分区下架）；`SmartShareGateway` 仍保留 Miracast / 耳机 / 通话 / NFC / 相机 / 热点 / 接续 / 远程文件的协议实现，但不提供界面入口（参数形状逐条取自反编译 `SmartShareService.cs`） |
| 六（已下线） | 最近应用接续 | 不在保留范围：屏幕协同页已移除「最近应用」卡片，`ScreenViewModel` 的 `getRecentApps/openRecentApp/disconnectRecentApp` 保留不展示 |
| 七 | 托盘常驻 / 开机自启 / 单实例 | WinUI3 没有现成托盘控件，需要 `Shell_NotifyIcon` + 消息窗口；单实例用命名互斥量 |
| 八 | 打包与自动更新 | MSIX（`WindowsPackageType=MSIX`）或 Squirrel；`AppNotificationManager` 在打包态才能用完整通知能力 |

## 8. 验证

```powershell
# 契约层、互传编解码、接入层与电脑管家门面（进程内传输，不需要原生服务）
$env:DOTNET_ROLL_FORWARD='LatestMajor'
dotnet test tests/MiHome.Tests -c Release --filter "FullyQualifiedName~FileTransfer|FullyQualifiedName~Interconnect|FullyQualifiedName~NativeHost|FullyQualifiedName~SmartShare"

# 两个新项目的构建（0 警告 0 错误）
dotnet build MiHome.sln -c Release
dotnet build src/MiHome.Desktop/MiHome.Desktop.csproj -c Release -p:Platform=x64
```

覆盖点：帧编解码（大端长度/16 MiB 上限/截断/EOF）、现代与旧版信封解码、方法超时映射、
管道名 md5、进度归一化（代次过期、原生 taskId 重映射、热点双向映射）、
**文件互传编解码**（deviceId 规范化与等价判定、真实 `{count,transfers}` 与旧形状、
`taskId→operationId` 回退、`message→error`、`files` 三种形状、热点事件两条合成规则、
`accept` 请求体），设备历史
（合并/选中/20 台裁剪/4320 小时过期/uniDid 迁移/版本守卫）、Mock 宿主端到端
（握手、设备列表、切换广播、扫码事件序列、真实传输状态与未知设备失败）、
客户端本地规则（空列表/非法文件名/设备忙/`-32601` 容忍）、
原生宿主定位（配置/App Paths/电脑管家 InstallPath/目录扫描/多版本）、
真实链路反向调用与事件双向转发（`NativeInterconnectHost` + `InMemoryTransport` 模拟原生客户端）、
投屏窗口选择（标题优先/面积兜底/过滤隐藏窗口）、
**电脑管家门面**（设备列表形状与两种 `devices` 信封、能力位四种形状、剪贴板 `enabled`、
接续 `on`、平板协同 `projectStatus`、Miracast `selectWindow` 与窗口列表、耳机三方法降噪映射与
`localId` 校验、通话 `deviceId` 载荷、NFC 无参、相机 facing 推导与选择载荷、电量两种返回形状）、
**客户端连接状态机**（握手超时必须回滚 `IsConnected`，否则下一次 ConnectAsync 会误判已连接而跳过）、
**投屏导航命令**（`sendNavigationCommand` 的 `command`/`down` 载荷）。

## 9. 与逆向实现的差异（有意为之）

| 项 | 原实现 | 本重写 | 原因 |
| --- | --- | --- | --- |
| 渲染层通信 | Electron IPC 647 条通道 | VM 直接调 `InterconnectClient`（进程内） | 单进程 WinUI3 没有 IPC 必要，少一层可丢事件的桥 |
| 超时 | 每个调用点传超时常量 | 按方法查表（`TimeoutOf`） | 同一份表既能给客户端也能给服务端用 |
| 日志 | 结构化日志 + 遥测 | 报错写进 `LastError` / 界面提示 | 不引入日志依赖，保持零第三方依赖 |
| 设备图片 | 远程 `avatarUrl` + 缓存刷新代次 | 只保留字段，界面先不加载 | 避免为了头像引入网络与缓存层 |
| Mock | JS 版 MockInterconnectService | 进程内 JSON-RPC（`InMemoryTransport`） | 走的是**真实的协议路径**，测试覆盖的是同一套帧/握手/分发代码 |
| 文件互传 | JS 只做进度归一化与热点合成；形状以契约文档为准 | `DeviceIdCodec` + `FileTransferCodec` 按**原生实测形状**编解码（状态 `count/transfers`、`accept`、`fileType`），并保留旧形状兼容 | 契约文档与实际原生不一致（见 09 文档），只有实测形状能接真实宿主；旧形状保留是为了 Mock 与历史版本 |
| 投屏画面 | 主进程经 `libmirror.dll` 帧回调 → 渲染层绘制 | 嵌入原生 `MiScreenShare.exe` 窗口（HWND） | `libmirror.dll` 只有 C++ 修饰名导出（`IMirrorClient/IMirrorDecoder/IMirrorDisplay`），托管侧要重写整套 DirectX 互操作；窗口嵌入零编解码成本、画面与官方一致，代价是 airspace 限制 |
| 项目归属 | — | 契约层进 sln、UI 不进 sln | UI 只能在 Windows 构建，Ubuntu CI 构建 sln |
