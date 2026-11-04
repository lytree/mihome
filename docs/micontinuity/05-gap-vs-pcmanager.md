# 5. 与小米电脑管家 6.0.0.39 的实现缺口核对（2026-11-01）

> **2026-11-04 口径更新**：电脑管家 Thrift 栈已整栈移除，本文的缺口核对只作**历史证据**保留；
> 文中 `SmartShareGateway` / 方法面覆盖等实现描述不再对应仓库代码。

本文回答一个具体问题：**当前程序（本仓库 HEAD `480cabe` + 未提交的 `MiHome.Interconnect`/`MiHome.HyperConnect`
新增代码）相对 `C:\Program Files\MI\XiaomiPCManager\6.0.0.39` 还缺什么**。

与 [04-roadmap.md](04-roadmap.md) 的区别：04 是"打算怎么做"，本文是**实测口径的差距清单**（哪些方法/能力在
仓库里根本没有出现、哪些只到"登记常量"、哪些属于明确不做）。

> **2026-11-03 口径收敛 + 2026-11-04 追加**：互联侧只保留 **6 项**（小米互传、妙享桌面、设备互联、屏幕镜像、键鼠共享、跨设备剪切板）。
> 屏幕扩展**整项移出范围**：加载 / 依赖 UMDF / IddCx 虚拟显示驱动存在引发电脑崩溃的风险，本项目不承担，暂不考虑；
> 技术事实是 HC 只有 `openNativePanel{panel:"padExtension"}` 未实现桩，真实落地要电脑管家装驱动。
> 注意：`padshare.share.*` 现在**只服务键鼠共享**，不是扩展屏残留。
> 本文按实测口径发现的 `padshare`（平板协同部分）、`handoff`（应用接续）、`earphone`、`telephoneCooperation`、
> `nfcShare`、`cameraCooperation`、`lowPowerNotification`、SMB 远程文件管理等缺口，已随该决定归入**明确不做**；
> 下文的数字与逐域清单仍作为逆向证据保留。清单见 [01-features.md](01-features.md) §1.1 **D**。

---

## 5.0 核对口径

| 项 | 值 |
| --- | --- |
| 被核对目录 | `C:\Program Files\MI\XiaomiPCManager\6.0.0.39`，**实测 4410 文件 / 1348.4 MB** |
| 关键二进制 | `XiaomiPCManager.dll`(27.3 MB)、`MiSmartShare/MiSmartShareHost.exe`(1.68 MB)、`xpmcli.exe`、`MiScreenShare.exe`、`SambaServer.exe` 均**在位** |
| 对照对象 | 仓库 `src/` 全部源码（排除 `bin/obj`），HEAD `480cabe` |
| 方法字典 | `_re/XiaomiPCManager/07-data/pcmanager-smartshare-methods-clean.txt`（宿主侧 **273** 条） |
| 判定规则 | 仓库 `src` 里出现**同名 `smartshare.*` 字面量** ⇒ 记为「已实现」（含门面/UI/Mock 任一处） |
| 清洗规则 | 273 − 8（事件名）− 2（粘连串：`appSetting.setShowNotsmartshare.appManager.openApp`、`devicepin.getPinnedDeepin.setDevicePis…`）− 2（域占位串：`smartshare.power`、`smartshare.relay`）= **261** 条可调用方法 |

> ⚠️ **口径警示**：`已实现 = 有字面量` 只说明"仓库知道这个方法名"，**不等于参数/返回/行为已对齐**。
> 静态度量显示 273 个方法里只有 **120 个**在原生客户端带参数构造、**56 个**有返回解析（[09](../xiaomipcmanager/09-v5-v6-v7-execution-report.md) §9.2）；
> 本仓库 100 个已登记方法里，参数形状实测过的更少：`SmartShareGateway` 只对 **68 个**方法常量写了强类型门面，
> 其余是"只登记名字、按字符串调用"（`InvokeRawAsync`）。

> 📌 **与既有文档不一致处**：[06](../xiaomipcmanager/06-summary-report.md) §6.6 与 [07](../xiaomipcmanager/07-verification-plan.md) §7.0.1
> 记载"安装目录已被清理（4410 → 93 文件）"。本次实测该目录**又是完整安装**（4410 文件），
> 即"精简安装导致 P-2 回调与 `smartshare.debug.ping` 直测无法执行"的环境限制**已解除**，可择机补测。

---

## 5.1 结论速览

> 📌 **时间口径**：§5.1–§5.9 是 **2026-11-01 补全前**的实测快照（140/261）。
> 2026-11-02 已按 §5.6 补全互联相关的 108 条，最新覆盖为 **248 / 261（95.0%）**，
> 剩余 13 条见 [§5.10](#510-2026-11-02-方法面补全结果)。

| 层 | 状态 | 数字 |
| --- | --- | --- |
| L1 传输与编解码（Thrift/TBinary/管道/连接池/双回调/拉起宿主） | ✅ **完整** | `ThriftTransport`/`TBinaryCodec`/`SmartShareRpcClient`/`SmartShareCallbackServer`/`UiServiceLauncher` |
| L2 业务方法面（补全前） | ◐ **53.6%** | **140 / 261**，缺 **121**（补全后 248 / 261，见 §5.10） |
| L3 事件订阅面 | ✅ 订阅对齐 / ✅ 字段强类型化 | 31 条通配订阅逐字对齐；13 个族的负载字段已按 `event-fields.csv` 解析（见 §5.3.1） |
| L4 产品级功能（非互联，系统工具等） | ❌ **0** | 清理/加速/驱动/壁纸/ICC/字幕/商店/OSD/SMB/独立剪贴板进程 |
| L5 UI 面 | ◐ | 仓库 8 页 vs 电脑管家主程序 39 XAML + 剪贴板 9 XAML + WebView 18 路由 |
| L6 超集（电脑管家没有的） | ✅ | 米家云/IoT/局域网 miIO/中枢网关/BLE/MCP（`MiHome.Core` 等） |

一句话：**互联协议已经打通；2026-11-02 补全后业务方法面已覆盖 95%，产品级系统工具一项未做（且设计上属"明确不做"）；UI 页数约为原产品的一半。**

---

## 5.2 方法面逐域缺口（261 条口径，2026-11-01 补全前快照）

`PC` = 宿主侧可调用方法数（已剔除事件/粘连/域占位）；`已实现` = 仓库有同名 `smartshare.*` 字面量。
**补全后的数字见 [§5.10](#510-2026-11-02-方法面补全结果)。**

| 域 | PC | 已实现 | 缺 | 缺口性质 | 具体缺失方法 |
| --- | ---: | ---: | ---: | --- | --- |
| `padshare` | 33 | 12 | **21** | 用户可见（键鼠共享复用 `share.*`；扩展屏细节自 2026-11-04 移出，仅作证据） | `coop.{deviceChange,displayChange,get/setAudioSource,get/setDockerStatus,get/setPadResolution,screenLocked,takeOver}`、`dragdrop.{isUsingV10,isUsingV20,cancelV10,cancelV20}`、`mouseTrigger.{addDevice,lostDevice,padShareStatus,triggerWindowStatus}`、`share.{deviceChange,takeOver,takeOvS}` |
| `desktop` | 27 | 9 | **18** | 用户可见（协同增强/开关）+ 内部 | `checkConcurrent`、`checkShortcut`、`updateShortcutKey`、`resetShortcuts`、`resetClipboardShortcuts`、`get/setTitleState`、`get/setCanSupportWlan`、`isSupportWlan`、`getPeerDeviceModel`、`get/setCloseWindowForConnecting`、`setActivelyClose`、`setCanSupportsettingPageStatus`、`show/closeEnterTaskbar`、`init` |
| `relayBox` | 24 | 24 | 0 | —（P0-3 已完成，§5.2.3） | — |
| `earphone` | 22 | 12 | **10** | 用户可见（TWS/自动流转） | `devices.{enableTws,getTwsSwitch,isShowTip2TwsOn,enable/disableMiPods,connectAutoFlow,disconnectRemote,reconnect,getCurAnim,clearAllPods}` |
| `midrop` | 19 | 19 | 0 | —（P0-2 已完成，§5.2.2） | — |
| `handoff` | 15 | 4 | **11** | 用户可见（接续闭环） | `init`、`isAppMirrorExist`、`isWpsProcessing`、`openWps`、`openRelayApp`、`downloadApp` 族（`pause/resume/cancelDownloadApp`）、`sendAdvancedConnectionResult`、`taskbarMsg`、`tryCloseTaskbarApp` |
| `telephoneCooperation` | 12 | 9 | **3** | 用户可见 | `transfer`、`ring`、`release` |
| `miracast` | 11 | 9 | **2** | 粘连串（上游字面量损坏） | `resolveMiDropProcessing`、`resolveMiDroast.getWindowLisloginWay` |
| `netcollab` | 9 | 5 | **4** | 用户可见 + 内部 | `getPendingConnect`、`init`、`setLastNetCollabTime`、`setManualNetDisconnTime` |
| `system` | 8 | 5 | **3** | 系统工具 / 内部（按 AGENTS 归"不做"） | `getPcModel`、`shutdown`、`windowVisibilityChange` |
| `featureSettings` | 7 | 3 | **4** | 用户可见（设置项） | `getGlobal`、`setGlobal`、`getSetting`、`getEarphoneQuickConnectEntryVisibility` |
| `update` | 6 | 1 | **5** | 用户可见（升级闭环） | `requestPackege`、`installPackege`、`get/setAutoDownloadEnabled`、`getIgnoreUpdate` |
| `connection` | 6 | 6 | 0 | — | — |
| `distributedFile` | 5 | 0 | **5** | 用户可见（Lyra 虚拟盘） | `server.init`、`server.enable`、`miTrust.startAccessAuthentication`、`miTrust.cancelAuthentication`、`distFile.toastResponse` |
| `appSetting` | 4 | 4 | 0 | — | — |
| `nfcShare` | 5 | 2 | **3** | 用户可见 | `activeWindow`、`getTouchMonitorEnabled`、`ignoreUsage` |
| `shareSearch` | 5 | 2 | **3** | 用户可见（快捷键） | `getShortcutKey`、`updateShortcutKey`、`checkShortcut` |
| `cameraCooperation` | 4 | 2 | **2** | 内部 + 用户可见 | `init`、`deviceChange` |
| `miAccount` | 4 | 0 | **4** | 用户可见（PC 账号面） | `login`、`logout`、`getLoginStatus`、`openWebsite` |
| `devicepin` | 3 | 3 | 0 | — | — |
| `deviceRing` | 3 | 1 | **2** | 内部/能力位 | `clearDeviceRingingCapability`、`deviceRingInitFinished` |
| `callback` | 3 | 2 | **1** | 内部 | `list` |
| `debug` | 3 | 1 | **2** | 调试 | `log`、`emitTestEvent` |
| `lifecycle` | 3 | 0 | **3** | 内部（宿主生命周期） | `init`、`initLog`、`uninit` |
| `trayControl` | 3 | 0 | **3** | 内部（托盘主题） | `init`、`uninit`、`updateTheme` |
| `onetrack` | 3 | 0 | **3** | 埋点（隐私优先，可不做） | `getTrackManager`、`setEnableTrack`、`trackEvent` |
| `power` | 2 | 2 | 0 | —（P0-4 已完成，§5.2.4） | — |
| `lowPowerNotification` | 2 | 0 | **2** | 用户可见 | `disconnectChannel`、`powerSavingMode` |
| `common` | 2 | 0 | **2** | 内部（页面状态） | `mainTabChange`、`windowVisibilityChange` |
| `serviceChecker` | 2 | 1 | **1** | 用户可见 | `ignoreRepairService` |
| `deviceInfo` | 2 | 1 | **1** | 用户可见 | `openActiveApp` |
| `appManager` | 1 | 0 | **1** | 用户可见 | `openAppInNewWindow` |
| `audioShare` | 1 | 0 | **1** | 用户可见（音频分享） | `init` |
| `hwRadio` | 1 | 0 | **1** | 内部（无线状态） | `getState` |
| **合计** | **261** | **140** | **121** | | |

### 5.2.1 缺口分四类（用于排期）

| 类 | 含域（方法数） | 说明 |
| --- | --- | --- |
| **A. 用户可见流程未闭环**（应做） | `padshare`(21)、`desktop`(17，不含 `init`)、`handoff`(10)、`earphone`(10)、`system`(3)、`update`(5)、`distributedFile`(5)、`miAccount`(4)、`featureSettings`(4)、`netcollab`(3)、`telephone`(3)、`nfcShare`(3)、`shareSearch`(3)、`lowPowerNotification`(2)、`cameraCooperation`(1)、`serviceChecker`(1)、`deviceInfo`(1)、`appManager`(1) = **97** | 这些是"界面点下去没有对应能力"的直接原因；其中 `update`(5) 属客户端自更新、`system`(3) 属系统工具/内部状态，按 AGENTS 归"不做"（§5.2.4）；`padshare` 的平板协同部分、`handoff`、`earphone`、`telephone`、`nfcShare`、`lowPowerNotification`、`cameraCooperation` 按 **2026-11-03 收敛**归"明确不做"；`padshare` 的扩展屏部分按 **2026-11-04** 移出（`padshare.share.*` 只服务键鼠共享） |
| **B. 内部/生命周期**（按需） | `lifecycle`(3)、`trayControl`(3)、`common`(2)、`debug`(2)、`deviceRing`(2)、`callback`(1)、`hwRadio`(1)，以及 `desktop.init`、`handoff.init`、`netcollab.init`、`cameraCooperation.init`、`audioShare.init`(1) = **19** | 由电脑管家自己的 WPF 壳调用，第三方客户端通常不需要；`trayControl.updateTheme` 仅影响原生托盘外观 |
| **C. 字面量损坏/上游拼写** | `miracast.resolveMiDropProcessing`、`miracast.resolveMiDroast.getWindowLisloginWay` = **2** | 宿主字符串粘连（[03](../xiaomipcmanager/03-smartshare-rpc.md) §3.5.1 已标注"原文如此"），不建议实现 |
| **D. 埋点（隐私优先，建议不做）** | `onetrack` = **3** | 与 `MiHome` 的"默认关闭遥测"定位冲突 |

> 四类合计 97 + 19 + 2 + 3 = **121**，与 §5.2 的「缺 121」一致。

### 5.2.2 P0-2 落地（2026-11-01，互传 13 条清零）

| 项 | 内容 |
| --- | --- |
| 实现 | `src/MiHome.Interconnect/SmartShare/SmartShareTransfer.cs`（`MiDropTaskState`/`MiDropTaskType`/`MiDropTaskInfo`/`MiDropTaskStatus`/`MiDropTaskProgress`/`MiDropDevice`/`MiDropProtocol`）、`SmartShareGateway` 新增「文件互传」段（19 个方法） |
| 参数形状 | 逐条对齐反编译 `SmartShareService.cs:1050–1199`（A 级）：<code>receiveTask{taskId,deviceId,fileCount,nounce,channel}</code>、<code>rejectTask{taskId,deviceId}</code>、<code>createSendTask{deviceId,selectedParentDir,type,files[]}</code>、<code>cancelTask{deviceId,taskId,allTask}</code>、<code>setDeviceName{deviceName}</code>、<code>setDownloadFolder{downloadFolder}</code>；`downloadFileExplorer`/`openMiracastExplorer`/`executeFile`/`cancelAllTaskOfAllDevice`/`getDeviceName`/`getDownloadFolder` 无参数 |
| 结果解析 | `task.status.get` / `task.progress.get` **不带参数**、返回整张 `statuses[]` / `progresses[]`（反编译 `GetMiDropTaskStatusSnapshotsAsync`），过滤改在客户端做（与 `xpmcli` 一致）；状态码 `-1…12` 映射 `MiDropTaskState`，任务类型 `0/1` 映射 `Send/Receive` |
| 证据级别 | 任务/设备/状态/进度字段 A 级；`getDeviceDiscoveryStatus` 只有宿主方法名（B 级，参数形状未实测，注释已标） |
| 验证 | `tests/MiHome.Tests/SmartShareTransferTests.cs` 34 例；`--filter FullyQualifiedName~SmartShare` 共 **127 项全绿** |

### 5.2.3 P0-3 落地（2026-11-01，剪贴板 21 条清零）

| 项 | 内容 |
| --- | --- |
| 实现 | `src/MiHome.Interconnect/SmartShare/SmartShareClipboard.cs`（`ClipboardItem`/`ClipboardThumbnail`/`ClipboardProtocol` + 来源/缩略图枚举）、`SmartShareGateway` 新增「剪贴板粘贴链」段（21 个方法）、`ClipboardSyncEvent` 扩展 `Items`/`EventId`/`TotalSize`/`CurrentSize`/`ErrorCode` |
| 参数形状 | A 级，逐条对齐 `XiaomiClipboard.SmartShareRpcClient`（`:89–179`）：`startCopy`/`startPaste`/`deleteListItem`/`openRemoteUrl` 用 <code>{seq_id, seqId, device_id, deviceId}</code> 双键名；<code>setClipboardData{eventId,deviceId,deviceName,fileName,source,cutoff,p2p}</code>；<code>dataSyncNotify{actionResult,errorType,seq_id/seqId,device_id/deviceId}</code>；<code>showClipboardList{open}</code>；<code>channelError{errorCode}</code>；<code>conflictToastTip{eventId,deviceId}</code>；`cancelPaste`/`stopReceiveFile`/`disableTip`/`disableClipBoardMsg` 无参数 |
| 事件字段 | `thumbnailDataList.list[]` 解析为 `ClipboardItem`（设备类型 0–3、缩略图类型 1–4、方向 0/1）；`transferProgress` 同时认 `totalSize/currentSize`（剪贴板进程命名）与 `totalLength/transferredLength`（主程序命名）；`requestResult.errorType` 数字/字符串两种形态都保留 |
| B 级方法 | `getShortcutKey`/`updateShortcutKey`/`checkShortcut`/`getTrayIconVisible`/`setTrayIconVisible`/`syncProgress`/`updateTransferProgress` + `openUrl`：无客户端调用点，参数按同类事件字段与命名推断（代码注释已标注），宿主未实现时静默降级 |
| 页面接线 | `CapabilitiesPage` 剪贴板分区新增「剪贴板条目」列表：选中远端条目后可「粘贴选中」（`startPaste`）/「删除选中」（`deleteListItem`）/「在远端打开链接」（`openRemoteUrl`），另有「显示原生列表」（`showClipboardList`）与「取消粘贴」（`cancelPaste`）；托盘图标与快捷键开关改为同时下发宿主 |
| 验证 | `tests/MiHome.Tests/SmartShareClipboardTests.cs` 23 例；`--filter FullyQualifiedName~SmartShare` 共 **150 项全绿**；`MiHome.HyperConnect` 编译 0 警告 0 错误 |

### 5.2.4 P0-4 落地（2026-11-01，显示 + 省电 6 条；update/shutdown 归"不做"）

**已实现（6 条，原属屏幕扩展页；2026-11-04 屏幕扩展移出范围，界面入口待代码会话移除，接口/测试保留为证据）**

| 方法 | 证据 | 参数/返回 |
| --- | --- | --- |
| `system.display.getSettings` | B 级：宿主字符串表里与 `resolutions`/`scalePercent`/`scaleOptions`/`monitorId`/`current`/`width`/`height` 同簇（`system_rpc_handler.cpp`） | 无参数；返回解析为 `DisplaySettings`（`DisplayProtocol.ParseSettings`） |
| `system.display.setResolution` | B 级：同簇字段 + 宿主错误串 `width is not integer` | `{width, height[, frequency]}` |
| `system.display.setScale` | B 级：同簇 `scalePercent` | `{scalePercent}` |
| `system.openDisplaySettings` | **A 级**：`SmartShareService.cs:4090` `"{}"` | 无参数 |
| `power.setBatteryPowerSaveMode` | **A 级**：`WebViewService.cs:2196` | `{powerSaveMode}` |
| `power.setPowerSaveMode` | B 级：同族方法名，参数按 `powerSaveMode` 推断 | `{powerSaveMode}` |

- 接口：`SmartShareDisplay.cs`（`DisplayResolution`/`DisplaySettings`/`DisplayProtocol`）+ `SmartShareGateway` 6 个方法。
- 界面：`CapabilitiesPage`「屏幕扩展」新增「显示规格」卡（当前分辨率/缩放 + 分辨率/缩放下拉 + 应用按钮）；「更改」按钮改为先走宿主 `openDisplaySettings`，失败回退 `ms-settings:display`。**2026-11-04 屏幕扩展移出范围后，该卡片随页签一并下架（驱动层崩溃风险，暂不考虑）**。
- 测试：`tests/MiHome.Tests/SmartShareDisplayTests.cs` 10 例（设置解析、非法尺寸、参数形状、省电字段）。

**明确不做（按 AGENTS §1）**

| 方法 | 原因 |
| --- | --- |
| `update.requestPackege` / `installPackege` / `getAutoDownloadEnabled` / `setAutoDownloadEnabled` / `getIgnoreUpdate` | 电脑管家**自身安装包**的自更新，不是设备互联能力 |
| `system.shutdown` | 本机关机，属系统工具 |
| `system.getPcModel` | 本机机型，属系统信息（与设备互联无关） |
| `system.windowVisibilityChange` | 页面可见性内部状态 |

> 这 9 条已追加到 [01-features.md](01-features.md) §1.1D「明确不做」；若后续需要改造为「本客户端自更新」，应另行立项而不是复用管家的安装包通道。

---

## 5.3 事件面缺口

| 项 | PC | 仓库 | 缺口 |
| --- | --- | --- | --- |
| 通配订阅 | 31 条（含 `register_smart_share_service_error`） | **31 条逐字对齐**（`SmartShareContract.SmartShareEvents`） | 无 |
| 事件名 | 157 个（`08-static/event-fields.csv`） | 已建模 13 个族的字段；其余族回落 `SmartShareRawEvent`（仍带原始 `Payload`） | 无字段的 88 个事件无需建模 |
| 负载字段 | 69 个事件有字段（43.9%） | **✅ 已强类型化**（`SmartShareEvent` 子类，字段名/别名逐条来自字段表） | 已关闭（P0-1） |

### 5.3.1 P0-1 落地（2026-11-01）

| 项 | 内容 |
| --- | --- |
| 实现 | `src/MiHome.Interconnect/SmartShare/SmartShareEvent.cs`（族枚举 + 基类 + 13 个强类型记录 + 原始回落）、`SmartShareEventParser.cs`（方法名拆分、字段读取、事件名常量） |
| 覆盖族 | `relayBox`、`midrop`、`handoff`、`connection`/`deviceCenter`（共用 `DeviceListEvent`）、`deviceInfo`、`deviceRing`、`earphone`、`padshare`、`miracast`、`netcollab`、`nfcShare`、`desktop`、`power`，共 **14 个族**；其余族 → `SmartShareRawEvent` |
| 字段兼容 | 驼峰 + snake_case 双命名（`XiaomiClipboard.exe` 用 snake_case）；顶层缺失时再看 `data` 信封；数字/数字字符串/布尔（`true`、`false`、`0`/`1`）都接受 |
| 联通 | `SmartShareBackend` 新增 `TypedEventReceived`（与 `EventReceived` 同时触发）；`SmartShareSession` 透传给 UI；`CapabilitiesViewModel` 剪贴板页改为读强类型字段，并把宿主侧 `clipboardSync.switchChanged` 回写到界面开关 |
| 验证 | `tests/MiHome.Tests/SmartShareEventTests.cs` 28 例；`--filter FullyQualifiedName~SmartShare` 共 **93 项全绿** |


---

## 5.4 非互联产品级能力（仓库 0 实现）

这些在电脑管家安装目录里是**一等公民**，本仓库完全没有（设计上 [01-features.md](01-features.md) §1.1D 已列"明确不做"，
此处给出可核算的文件证据，便于决定是否改口）：

| 能力 | 电脑管家证据（安装目录） | 仓库状态 |
| --- | --- | --- |
| 垃圾清理 | `Plugins/CleanerEngine.dll` 1.32 MB、`PluginJunkCleaner.dll`、`modules/svrc/rubbish_cleanup/`(185 文件)、`clean_bin.7z` | ❌ 无 |
| 开机加速 | `Plugins/bootacc.dll`+`bootacc.rule`(957 KB)、`PluginSystemBoost.dll` | ❌ 无 |
| 应用修复/恢复 | `Plugins/PluginAppRepair.dll`+`.json`(10.8 KB 规则)、`PluginAppRecovery.dll` | ❌ 无 |
| 资源管理器检查 | `Plugins/PluginCheckExplorer.dll` | ❌ 无 |
| 手势/触控板 | `Plugins/PluginGesture.dll`、前端 `hapticScreen_*`/`touchpadEdge_*` 资源 | ❌ 无 |
| 网络安全（netfilter） | `Plugins/netfilter2/`、`PluginNetProtect.dll` | ❌ 无 |
| 驱动管理 | `modules/svrc/DriverManagementPopup.dll`、`MiSmartShare/Drivers/` 48 文件（**13 `.sys` + 14 `.inf`**） | ❌ 无（且**不分发**驱动）；**依赖驱动的能力存在电脑崩溃风险，暂不考虑**（屏幕扩展 2026-11-04 移出即此判断） |
| 壁纸/屏保 | `modules/svrc/`（`MiScreenSaver.scr`、`gallery/` 39 文件、`ssres/` 238 文件） | ❌ 无 |
| ICC 色彩 | `modules/svrc/icc/` 29 文件、`InstallIcc.exe`、`Color_Verification.dll` | ❌ 无 |
| 字幕转录 | `modules/svrc/subtitle/` **460 文件**（WinUI 3 独立应用 + 自带 .NET 6 运行时） | ❌ 无 |
| 应用商店 | `XaAppStore.exe`、`AppStoreHPlugs.dll`(155 KB)、`AppStoreCPlugs.dll` | ❌ 无 |
| OSD 屏显 | `OSDLauncher.exe`、`OSDUtility.exe`(1.5 MB) | ❌ 无 |
| SMB 远程文件 | `MiSmartShare/SambaServer.exe`(15.46 MB)、`SMBLibrary*.dll`、`dokan2.dll` | ❌ 无（`distributedFile.*` 5 条 RPC 也未接） |
| 独立剪贴板窗口 | `XiaomiClipboard.exe` + `.dll`(23.1 MB，**9 XAML**) | ❌ 无（仅调用原生 `openSmartClipBoard`） |
| 托盘/开机自启/单实例 | `Tray/`、`RunHostOnLogon.cmd`、`Registry_Import.cmd`、`TrayPopupWindow` | ❌ 无（[04](04-roadmap.md) M5 仍未做） |
| 更新安装 | `update.*` 6 方法 + `MiService2_Setup.exe`(271 MB) | ◐ 只有 `checkUpdateInfo` |
| CLI | `xpmcli.exe`（实测 21 条命令 / 19 个 RPC，见 `07-data/xpmcli-commands.csv`） | ❌ 无（`ClientCommandPipeName` 只有常量，**没有服务端实现**） |
| WebView 运营页 | `dist/`（React 1.71.0，327 个 JS 白名单方法 / 18 路由 / 7 顶层） | ❌ 无（本项目只用 WinUI 3 原生控件，不引 WebView；本地 Web 控制台也已移除） |

---

## 5.5 UI 面缺口

| 维度 | 电脑管家 | `MiHome.HyperConnect` |
| --- | --- | --- |
| 壳 | `XiaomiPCManager.exe` → .NET 8 WPF + WebView2 | WinUI 3 unpackaged |
| 页面 | 主程序 **39 XAML**（控制中心 18、设备子页 8、互传 2、投屏/弹窗 7、通知 6、托盘 1…）+ 剪贴板 9 XAML | **8 个页面**：Home / Devices / Transfers / Screen / Mirror / Connect / Capabilities / Settings |
| 设备类型 | Phone / Pad / TV / Car / Earphone 五类卡片 | 只按 `SmartShareDevice` 统一列表；无 TV/Car/Earphone 专题页 |
| 通知 | 6 个通知控件（音频/耳机/通话/提示） | 只有一个通用 `NotificationService` |
| 设计文档目标 | — | [01-features.md](01-features.md) §1.3 规划 **11 页**（缺 应用接续、剪贴板、网络协同、外设协作、跨端媒体、远程文件、诊断 7 页；其中应用接续、外设协作、跨端媒体、远程文件随 **2026-11-03 收敛**取消） |

---

## 5.6 建议的补齐顺序（最小可验证切片）

| 优先级 | 项 | 理由 | 验收 |
| --- | --- | --- | --- |
| **P0-1** | 事件字段强类型化（§5.3 的 69 条字段表） ✅ **已完成 2026-11-01**（§5.3.1） | 所有页面的状态显示都卡在这里；不需要真机就能写单测 | 事件解析 28 例 + 既有 Mock 端到端 |
| **P0-2** | `midrop.receiveTask/rejectTask` + 下载目录/设备名（13 条） ✅ **已完成 2026-11-01**（§5.2.2） | 互传"只能发不能收"是功能断点，`xpmcli` 也有同类语义可对照 | 参数形状 34 例 + Mock 端到端 |
| **P0-3** | `relayBox.clipboardSync` 粘贴链（`startPaste/cancelPaste/setClipboardData/showClipboardList`） ✅ **已完成 2026-11-01**（§5.2.3） | 剪贴板页现在只有开关 | 参数形状 23 例 + 页面接线 |
| **P0-4** | `system.display.*` / `power.setPowerSaveMode` / `update` 下载安装 | ✅ **已完成 2026-11-01**（§5.2.4）：显示 4 + 省电 2 条已接；`update` 5 条与本机关机等按 AGENTS 归"不做" | 解析/参数 10 例 + 页面接线 |
| **P1** | `handoff` WPS/下载、`padshare.coop` 明细、`earphone` TWS、`nfcShare` 监听、`distributedFile`（需 Lyra 驱动，**依赖驱动，存在崩溃风险，暂不考虑**）**（2026-11-03 收敛：handoff/平板协同/earphone/nfcShare 明确不做；2026-11-04：屏幕扩展移出，`padshare.share.*` 只服务键鼠共享）** | PC 独有增量价值，但依赖驱动/子进程 | `checkEnv` 前置判定 |
| **P2** | UI 补 7 页（应用接续/剪贴板/网络协同/外设协作/跨端媒体/远程文件/诊断）**（2026-11-03 收敛：仅剪贴板、网络协同、诊断保留；其余 4 页取消）** | 现有能力分散在 `CapabilitiesPage` 一个页面里 | 页面骨架 + 单测（Mock 宿主） |
| **P3（建议不做）** | 系统工具（清理/加速/驱动/壁纸/ICC/字幕/商店/OSD）、`onetrack` 埋点、`xpmcli` 服务端 | 与"互联客户端"定位无关；埋点违背隐私优先 | 在 [01-features.md](01-features.md) §1.1D 保持"明确不做" |

---

## 5.7 复算命令

```powershell
# 1) 方法面缺口（本表 261 / 100 / 161 的来源）
$pc = Get-Content _re/XiaomiPCManager/07-data/pcmanager-smartshare-methods-clean.txt | Where-Object {
    $_ -notmatch 'event\.' -and
    ($_ | Select-String 'smartshare\.' -AllMatches).Matches.Count -le 1 -and
    (($_ -replace '^smartshare\.','') -split '\.').Count -ge 2 }
$repo = Get-ChildItem src -Recurse -Include *.cs -File |
    Where-Object { $_.DirectoryName -notmatch '\\bin|\\obj' } |
    Select-String -Pattern 'smartshare\.(?!\*)[a-zA-Z0-9_.]+' -AllMatches |
    ForEach-Object { $_.Matches.Value } | Sort-Object -Unique
"PC=$($pc.Count) implemented=$(($pc | Where-Object { $repo -contains $_ }).Count)"
$pc | Where-Object { $repo -notcontains $_ }   # 161 条缺口

# 2) 安装目录规模（应为 4410 / 1348.4 MB）
$f = Get-ChildItem "C:\Program Files\MI\XiaomiPCManager\6.0.0.39" -Recurse -File
"$($f.Count) files, $([math]::Round(($f | Measure-Object Length -Sum).Sum/1MB,1)) MB"

# 3) 非互联模块是否存在（§5.4 的证据）
Get-ChildItem "C:\Program Files\MI\XiaomiPCManager\6.0.0.39\Plugins","C:\Program Files\MI\XiaomiPCManager\6.0.0.39\modules\svrc" -Recurse -File |
    Group-Object Extension | Sort-Object Count -Descending
```

---

## 5.8 与既有文档的衔接

- 能力矩阵与"明确不做"清单：[01-features.md](01-features.md) §1.1 / §1.4
- 双后端与统一 `continuity.*` 方法面设计：[02-protocol.md](02-protocol.md)
- 里程碑（M0–M5）与风险：[04-roadmap.md](04-roadmap.md) §4.1 / §4.4
- 参数与事件字段的逆向底表：[09](../xiaomipcmanager/09-v5-v6-v7-execution-report.md) §9.2（`params` 覆盖）、§9.7（事件字段）
- `xpmcli` 命令与参数 schema：[09](../xiaomipcmanager/09-v5-v6-v7-execution-report.md) §9.3.2

---

## 5.9 二次复核（2026-11-01，与 Fluent 2 界面改造同批）

为回答"当前程序相对 6.0.0.39 到底还缺什么"，把 §5.7 的三条复算命令重新跑了一遍，并补查运行目录：

| 复核项 | 命令 / 口径 | 结果 | 与既有结论 |
| --- | --- | --- | --- |
| 安装目录规模 | `Get-ChildItem <6.0.0.39> -Recurse -File` | **4410 文件 / 1348.4 MB** | 与 §5.0 一致（完整安装，未被清理） |
| 关键二进制 | `MiSmartShare\MiSmartShareHost.exe`、`XiaomiPCManager.dll`、`XiaomiClipboard.exe`、`xpmcli.exe` | 均在位 | 与 §5.0 一致 |
| 方法字典 | `_re/XiaomiPCManager/07-data/pcmanager-smartshare-methods-clean.txt` | **261** 条可调用方法 | 与 §5.2 一致 |
| 仓库已实现 | `src/` 里出现同名 `smartshare.*` 字面量 | **140** | 与 §5.2 一致，**无回退** |
| 缺口 | 261 − 140 | **121** | 与 §5.2 一致，**无新增遗漏** |

结论：**协议/方法面的缺口没有任何变化**；本次改动只做界面层（Fluent 2），**没有扩方法面**，
因此 §5.2 的逐域缺口表、§5.2.1 的 A/B/C/D 四类划分、§5.2.4 的"明确不做"9 条**继续有效**。

缺口按性质复述（明细见 §5.2）：

| 类别 | 数量 | 代表域 |
| --- | ---: | --- |
| A. 用户可见流程未闭环（应做） | 97 | `padshare`(21)、`desktop`(17)、`handoff`(10)、`earphone`(10)、`distributedFile`(5)、`update`(5→不做) 等 |
| B. 内部 / 生命周期（按需） | 19 | `lifecycle`(3)、`trayControl`(3)、`common`(2) 及各 `*.init` |
| C. 字面量损坏（上游拼写） | 2 | `miracast.resolveMiDropProcessing`、`resolveMiDroast.getWindowLisloginWay` |
| D. 埋点（隐私优先，不做） | 3 | `onetrack.*` |

按 AGENTS §1 归入"明确不做"的项包括：`update.*`(5)、`system.shutdown`、`system.getPcModel`、
`system.windowVisibilityChange`（原因见 §5.2.4），以及 `onetrack.*`(3)（埋点，见 §5.2.1 D 类）——
这些**不计入需要补齐的缺口语义**。

### 5.9.1 UI 面复核（本次已处理）

| 维度 | 电脑管家 6.0.0.39 | 改造前 | 本次改造后 |
| --- | --- | --- | --- |
| 壳 | .NET 8 WPF + WebView2 | WinUI 3，深色单主题（`RequestedTheme="Dark"`） | WinUI 3，**Fluent 2**：Mica + `NavigationView` + Light/Dark/HighContrast 三套令牌 |
| 导航 | 一级图标栏 + 二级列表（自绘） | 同左（手写胶囊按钮 + 代码切样式） | `NavigationView`（9 项 + 设置页脚 + 状态页脚） |
| 页面数 | 39 XAML（主程序）+ 9 XAML（剪贴板）+ 18 WebView 路由 | 8 页（Home/Devices/Transfers/Screen/Mirror/Connect/Capabilities/Settings） | 仍 **8 页**（Capabilities 现为两分区：键鼠共享 / 跨设备剪贴板，屏幕扩展分区 2026-11-04 移出），页面数量缺口不变（见 §5.5 / §5.6 P2） |
| 设备类型 | Phone / Pad / TV / Car / Earphone 五类卡片 | 统一 `SmartShareDevice` 列表 | 不变（与 §5.5 一致） |
| 设计规范 | 自绘深色皮肤 | 硬编码 `#xxFFFFFF` + 9.5–13px 字号 | Fluent 2 令牌 + 12/14/20/24 四档字号 + 4/8 两档圆角，详见 [11-fluent2-ui.md](../hyperconnect/11-fluent2-ui.md) |

### 5.9.2 复核命令（本次实测）

```powershell
# 方法面：应为 PC=261 implemented=140 missing=121
$pc = Get-Content _re/XiaomiPCManager/07-data/pcmanager-smartshare-methods-clean.txt | Where-Object {
    $_ -notmatch 'event\.' -and
    ($_ | Select-String 'smartshare\.' -AllMatches).Matches.Count -le 1 -and
    (($_ -replace '^smartshare\.','') -split '\.').Count -ge 2 }
$repo = Get-ChildItem src -Recurse -Include *.cs -File |
    Where-Object { $_.DirectoryName -notmatch '\\bin|\\obj' } |
    Select-String -Pattern 'smartshare\.(?!\*)[a-zA-Z0-9_.]+' -AllMatches |
    ForEach-Object { $_.Matches.Value } | Sort-Object -Unique
"PC=$($pc.Count) implemented=$(($pc | Where-Object { $repo -contains $_ }).Count) " +
  "missing=$(($pc | Where-Object { $repo -notcontains $_ }).Count)"

# 安装目录：应为 4410 文件 / 1348.4 MB
$f = Get-ChildItem 'C:\Program Files\MI\XiaomiPCManager\6.0.0.39' -Recurse -File
"$($f.Count) files, $([math]::Round(($f | Measure-Object Length -Sum).Sum/1MB,1)) MB"
```

---

## 5.10 2026-11-02 方法面补全结果

按 AGENTS §1「只做互联」的口径，把 §5.2 中属于互联的 **108 条**缺口全部补进契约层
（`MiHome.Interconnect.SmartShare`）；`update` / `system` / `onetrack` 与两条上游粘连串
**按约定不实现**（见 §5.2.4 与 §5.2.1 C/D 类）。

| 指标 | 补全前（2026-11-01） | 补全后（2026-11-02） |
| --- | ---: | ---: |
| 可调用方法（261 口径） | 261 | 261 |
| 仓库已登记 | 140 | **248（95.0%）** |
| 剩余未登记 | 121 | **13** |

剩余 13 条（复核命令见 §5.7/§5.9.2）：

| 方法 | 类别 | 不实现的理由 |
| --- | --- | --- |
| `update.requestPackege` / `installPackege` / `getAutoDownloadEnabled` / `setAutoDownloadEnabled` / `getIgnoreUpdate` | 客户端自更新 | 属电脑管家自身安装包通道，不是设备互联（AGENTS §1） |
| `system.getPcModel` / `shutdown` / `windowVisibilityChange` | 系统工具 / 页面内部状态 | 同上（§5.2.4 已记录） |
| `onetrack.getTrackManager` / `setEnableTrack` / `trackEvent` | 埋点 | 与「默认关闭遥测」定位冲突（AGENTS §1） |
| `miracast.resolveMiDropProcessing` / `resolveMiDroast.getWindowLisloginWay` | 上游字面量损坏 | 宿主字符串表里两条拼写粘连，按 §5.2.1 C 类不建议实现 |

### 5.10.1 补全落点

| 文件 | 覆盖域 | 方法数 |
| --- | --- | ---: |
| `SmartShareGateway.Desktop.cs` | `desktop`（协同增强 / 快捷键 / WLAN 能力位 / 任务栏入口） | 18 |
| `SmartShareGateway.PadShare.cs` | `padshare`（coop 音画/控制栏/比例、拖拽协议、鼠标触发、接管；**扩展屏部分 2026-11-04 移出，仅留证据**） | 21 |
| `SmartShareGateway.Handoff.cs` | `handoff`（WPS/下载/任务栏/镜像检测）+ `nfcShare` | 14 |
| `SmartShareGateway.Earphone.cs` | `earphone`（TWS/小米耳机/动画/能力）+ `telephoneCooperation`（ring/transfer/release） | 13 |
| `SmartShareGateway.DistributedFile.cs` | `distributedFile`（Lyra 虚拟盘） | 5 |
| `SmartShareGateway.Platform.cs` | 账号 / 特性开关 / 低电量 / 网络协同 / 无线 / 生命周期 / 托盘 / 调试 / 相机 / 响铃 / 扫码快捷 | 37 |
| `SmartShareContract.cs` | 108 个 `smartshare.*` 常量登记 | — |
| `SmartShareModels.cs` | `PadDockPosition`、`HwRadioType`、`EarphoneDeviceSupport` | — |
| `Mock/MockSmartShareHost.cs` | 新增 getter/状态机（标题栏、扩展屏音频/控制栏/比例（**已移出范围，Mock 保留作证据**）、耳机 TWS、特性开关、账号、无线） | — |

### 5.10.2 证据分级（重要）

| 级别 | 覆盖 | 来源 |
| --- | --- | --- |
| **A 级** | `desktop.checkShortcut/updateShortcutKey/reset*/get/setTitleState/get/setCanSupportWlan`、`padshare.coop.get/setAudioSource·get/setDockerStatus·get/setPadResolution`、`dragdrop.isUsing*`、`mouseTrigger.padShareStatus/triggerWindowStatus`、`common.*`、`lifecycle.init/uninit`、`hwRadio.getState`、`lowPowerNotification.*`、`featureSettings.getGlobal`、`earphone.devices.getTwsSwitch`、`telephoneCooperation.transfer/release`、`appManager.openAppInNewWindow` | 电脑管家 WebView 打包脚本（`dist/static/js/main.js`）与反编译客户端（`SmartShareService.cs` / 协议类） |
| **B 级** | 其余（`desktop.init/checkConcurrent/...`、`handoff.*`、`padshare.coop.deviceChange/...`、`distributedFile.*`、`miAccount.*`、`netcollab.*`、`shareSearch.*`、`trayControl.*` 等） | `MiSmartShareHost.exe` 字符串表（方法名 + 相邻参数键）；参数按命名与同族方法推断，代码注释已标 B 级 |

> ⚠️ B 级方法只保证「方法名与参数键」对齐，**不代表宿主侧行为已实测**；宿主未实现时会返回错误，
> 与既有 `SmartShareGateway` 的降级约定一致（失败即抛 `InterconnectException`，由 UI 层展示状态）。

### 5.10.3 验证

| 项 | 命令 / 方式 | 结果 |
| --- | --- | --- |
| 编译 | `dotnet build src/MiHome.Interconnect` | 0 警告 0 错误 |
| 参数形状 / Mock 状态机 | `dotnet test --filter FullyQualifiedName~SmartShareMissingMethodsTests` | **9 / 9 通过** |
| 回归 | `dotnet test --filter FullyQualifiedName~SmartShare` | **169 / 169 通过** |
| 覆盖复核 | §5.7 的脚本 | **PC=261 implemented=248 missing=13**（缺的 13 条与上表逐条一致） |

### 5.10.4 UI 面

2026-11-02 方法面补全时只补协议与门面，没有新增页面 / 入口（AGENTS：不做空页面或占位入口）。
随后的界面轮（对照电脑管家 6.0.0.39）补齐了以下入口，均落在既有页面内，不新增空页面：

| 界面入口 | 页面 | 使用的契约 |
| --- | --- | --- |
| 平板镜像（开始 / 停止） | `屏幕镜像` — `MirrorViewModel` | `padshare.coop.dropToPad(Clone)` / `castExit` / `getCurMode` |
| 镜像控制栏 / 比例 / 音频 | 同上 | `padshare.coop.setDockerStatus` / `setPadResolution` / `setAudioSource` |
| 屏幕扩展开始 / 停止（**2026-11-04 移出范围**，仅留证据） | ~~`屏幕扩展` — `CapabilitiesPage`~~ | `padshare.coop.dropToPad(Extend)` / `castExit` |
| 停止响铃 | `互联概览` 设备面板 / `CapabilitiesPage` 设备管理 | `deviceRing.stopRingingDevice` |
| 扫码添加卡片 | `互联概览` 顶部 | `shareSearch` / `requestAddDeviceQr` 状态事件（HyperConnect 侧） |
| 设备电量 / 在线态 | `屏幕镜像` / `CapabilitiesPage` | `deviceInfo.getDeviceBatteryLevel` + 设备快照 |
| 主题 / 高级诊断 | `设置` | `SettingsService.ThemeMode`、`getPlatformStatus` 等（原 VM 已有，现补入口） |

其余 `padshare.dragdrop`、`handoff`、`earphone.devices` 等协议方法仍只在契约层可用；
按 AGENTS 的「只做互联」与保留 **6 项**能力（2026-11-04 收敛，屏幕扩展移出），不为其新增界面入口。
`padshare.share.*` 现在只服务键鼠共享。
