# 3. 功能项矩阵：两栈能力对照

> **历史副本（2026-10-31 口径）**：本册不再作为现行契约 / 资产入口；现行入口见 [../xiaomipcmanager/00-assets-index.md](../xiaomipcmanager/00-assets-index.md)。


本册把 [01](01-hyperconnect-rpc.md) 的方法/事件表与 [02](02-smartshare-native.md) 的
`smartshare.*` / 原生导出面按**功能**对齐，用于回答三个问题：

1. 某个功能在哪一栈能实现？
2. 两栈都有的，语义差异在哪？
3. 只有一栈有的，实现上要不要兜底？

**证据列**：`A` = 明文协议常量 / 源码级；`B` = 导出符号 / 源文件路径；`C` = 推断。

## 3.1 覆盖度总览

| 功能域 | HC | PC | 结论 |
| --- | :---: | :---: | --- |
| 设备发现、目录、切换、移除 | ✅ | ✅ | 两栈等价，HC 契约更干净 |
| 扫码添加设备 | ✅ | ✅ | HC 五态事件时序完整，PC 只有 `shareSearch.open` |
| 响铃找设备 | ✅ | ✅ | 等价 |
| 设备固定 / 电量 | ❌ | ✅ | 只有 PC |
| 文件互传（MiDrop） | ✅ | ✅ | HC 是契约封装，PC 直接暴露 21 个方法 |
| 跨设备剪贴板 | ⚠️ 仅设置开关 | ✅ | **只有 PC 有完整实现** |
| 拖拽传文件 | ❌ | ✅ | 只有 PC（`dragdrop_v20` / `HandleDropToPadRequest`） |
| 妙享桌面 / 屏幕镜像 | ✅ | ✅ | 等价；PC 多 28 个细节方法 |
| 屏幕扩展（**2026-11-04 移出范围**，仅存证据） | ✅（侧栏位置） | ✅（`padshare.coop`） | 语义不同，见 §3.4 |
| 平板共享 / 平板协同 | ⚠️ 仅状态事件 | ✅ | **只有 PC 有完整实现** |
| 投屏（Miracast） | ❌ | ✅ | 只有 PC |
| 应用接力 | ✅ | ✅ | HC 4 方法，PC 17 方法（含 WPS / 下载） |
| 通知镜像 | ❌ | ✅ | 只有 PC（消息层有 handler，RPC 面在 `relay_notification`） |
| 键鼠共享 | ❌ | ✅ | 只有 PC（`hid_report` / `mousepointChange`） |
| 热点 / 网络协同 | ✅ | ✅ | 等价（PC 多车载自动连） |
| 耳机协作 | ❌ | ✅ | 只有 PC（24 方法） |
| 通话协作 | ❌ | ✅ | 只有 PC（14 方法） |
| NFC 碰一碰 | ❌ | ✅ | 只有 PC |
| 分布式相机 | ❌ | ✅ | 只有 PC |
| 分布式音频 | ❌ | ✅ | 只有 PC |
| 分布式文件 / 远程文件管理 | ❌ | ✅ | 只有 PC（+ `SambaServer.exe`） |
| 账号 | ✅ | ✅ | HC 更完整（扫码/短信/改密） |
| 设置 | ✅（5 项） | ✅（按键读写） | PC 覆盖面大得多 |
| 环境诊断 / 服务修复 | ✅（只检测） | ✅（可修复） | PC 多 `repairService` / `hwRadio.repair` |
| 更新 | ✅ | ✅ | 等价 |
| 低电量提醒 | ❌ | ✅ | 只有 PC |
| 托盘控制 | ❌ | ✅ | 只有 PC（`trayControl.*`） |
| 埋点 | ✅（5 事件） | ✅（3 方法） | **按 `AGENTS.md` 不做** |
| 应用商店 | — | ✅（`yyb_*`） | **按 `AGENTS.md` 不做** |

**一句话结论**：HC 覆盖「设备 + 互传 + 桌面 + 接力 + 热点」这条主干（约 5 个域），
PC 覆盖全部 15 个域。要「PC 管家级」功能完整度，必须走 PC 后端；HC 只能做 MVP 主干。

## 3.2 设备域

| 功能 | HC | PC | 证据 | 语义差异 |
| --- | --- | --- | :---: | --- |
| 设备列表 | `interconnect.listDevices` (query) | `smartshare.deviceCenter.getDeviceList`<br>`smartshare.connection.getDeviceList` | A | PC 有两份列表：设备中心（全量+能力位）与会话列表（可连/已连）；HC 只有一份，能力位内嵌在设备对象里 |
| 列表变化 | `interconnect.deviceListChanged`<br>`interconnect.cachedDeviceSnapshotChanged` | `smartshare.deviceCenter.event.devicesChanged`<br>`smartshare.connection.event` | A | HC 额外给「缓存快照」事件，支持冷启动立即渲染；PC 无 |
| 切换设备 | `interconnect.switchDevice` | `smartshare.connection.switchDeviceInfo`<br>`.switchDeviceList` | A | PC 分「切单台」与「切换列表」两个方法 |
| 移除设备 | `interconnect.removeDevice` | 无直接对应 | A/B | PC 只有 `devicepin.clearLocalPinnedDevices`（清收藏），移除能力在 UI 侧的连接层 |
| 设常用 | 无（本地偏好） | `smartshare.devicepin.setDevicePinned`<br>`.getPinnedDevices`<br>`.event.pinnedDevicesChanged` | A | PC 由宿主持久化并可跨窗口同步 |
| 电量 | 设备对象字段 | `smartshare.deviceInfo.getDeviceBatteryLevel` | A | 语义等价；PC 可单查 |
| 打开对端应用 | 无 | `smartshare.deviceInfo.openActiveApp`<br>`smartshare.appManager.openApp`<br>`.openAppInNewWindow` | A | PC 独有 |
| 连接/断开 | 隐含在 `switchDevice` | `smartshare.connection.connectDevice`<br>`.cancelConnect`<br>`.disconnectDevice` | A | PC 有独立连接生命周期与取消 |
| 响铃 | `interconnect.ringDevice` / `stopRing`<br>事件 `ringStatusChanged` | `smartshare.deviceRing.startRingingDevice`<br>`.stopRingingDevice`<br>`.clearDeviceRingingCapability` | A | PC 多「清除响铃能力位」；底层 `device_ring_business_vidm` / `_vlyra` 双实现 |
| 扫码添加 | `requestAddDeviceQr` / `cancelAddDeviceQr`<br>事件 `addDeviceQrStatusChanged`（五态） | `smartshare.shareSearch.open` / `.init`<br>`.checkShortcut` / `.getShortcutKey` | A | HC 有五态时序，可直接驱动 UI；PC 只有"打开搜索窗口"，时序靠 UI 自轮询 |
| 发现强度 | 无 | `smartshare.midrop.switchDeviceDiscoveryStatus`<br>`.getDeviceDiscoveryStatus`；`WindowVisibilityChange`；`SetPowerSaveMode` | A/B | PC 显式控制发现强度；HC 由宿主自行决定 |

## 3.3 文件传输域

| 功能 | HC | PC | 证据 | 语义差异 |
| --- | --- | --- | :---: | --- |
| 互传设备列表 | `interconnect.listFileTransferDevices`<br>事件 `fileTransferDeviceListChanged` | `smartshare.midrop.getCachedDeviceList`<br>`.isDeviceSameAccount` | A | HC 把「互传可用设备」与「已连接设备」分成两个列表；PC 只有缓存列表 |
| 刷新发现 | `refreshFileTransferDiscovery`（**宿主实测返回 -32601**，B 级） | `smartshare.midrop.switchDeviceDiscoveryStatus` | A | HC 侧该方法是空壳，实际靠事件推送 |
| 发起发送 | `sendFileTransfer`（`deviceId` hex） | `smartshare.midrop.createSendTask`<br>`.createSendTaskFromMenu` | A | PC 区分「程序调用」与「右键菜单调用」（后者带选中上下文） |
| 清单确认 | `sendFileListConfirmed`（方法+事件同名） | 无 | A | HC 独有：大文件清单先确认再传 |
| 接收应答 | `respondToTransfer`（`{accept}`）<br>事件 `transferArrived` | `smartshare.midrop.receiveTask`<br>`.rejectTask`；`midrop_business_mgr` 的 `HandleReceiveTask` / `HandleRejectTask` | A/B | PC 用两个方法表达接受/拒绝；HC 用一个方法 + 布尔字段 |
| 取消 | `cancelFileTransfer` / `cancelReceiveTransfer` | `smartshare.midrop.cancelTask`<br>`.cancelAllTaskOfAllDevice` | A | PC 有「全部取消」 |
| 进度 | 事件 `transferProgress`（`operationId`） | `smartshare.midrop.task.progress.get`<br>`.task.status.get` | A | HC 推、PC 拉，方向相反 |
| 热点直连确认 | `transferHotspotConfirmRequired` / `transferHotspotConnectResult` / `respondToHotspotConfirm` | `smartshare.netcollab.getPendingConnect` | A | HC 有完整协商时序；PC 走 netcollab |
| 下载目录 | 设置项 `fileTransferSaveDirectory` | `smartshare.midrop.getDownloadFolder` / `.setDownloadFolder` | A | 等价 |
| 设备改名 | 无 | `smartshare.midrop.getDeviceName` / `.setDeviceName` | A | PC 独有（互传场景的广播名） |
| 打开文件 | 无 | `smartshare.midrop.executeFile`<br>`.downloadFileExplorer`<br>`.openMiracastExplorer` | A | PC 独有 |
| 传输协议 | 不透明（JSON 契约） | **HTTP 直连**（`MiDropTransfer.dll` 的 `http::start_server/client`）+ BLE 广播发现 | B | 实现侧若要自己传，按 PC 的 HTTP 即可 |
| 传输记录 | 渲染层 `fileRecords:*`（21 条 IPC）本地 SQLite | `file_recv_record` + `DB` 模块 | B | 两栈都在本地持久化，独立实现即可 |

## 3.4 屏幕域

| 功能 | HC | PC | 证据 | 语义差异 |
| --- | --- | --- | :---: | --- |
| 妙享桌面打开 | `openSharedDesktop` / `activateSharedDesktop` | `smartshare.desktop.open` / `.init` | A | HC 区分"首次打开"与"激活已有窗口"，PC 不分 |
| 断开 | `disconnectSharedDesktop` | `smartshare.desktop.close` / `.closeEnterTaskbar` | A | PC 有「关闭并收进任务栏」 |
| 状态 | `getSharedDesktopStatus`（`{status,deviceId,windowId,error}`）<br>事件 `sharedDesktopStatus` | `smartshare.desktop.getTitleState` / `.isDeviceScreenShare` | A | HC 状态机完整（含失败归类）；PC 只有布尔与标题态 |
| 返回键 | `sendNavigationCommand` | `smartshare.desktop.checkShortcut`（快捷键） | A | HC 是显式方法；PC 走快捷键模拟 |
| 任务栏行为 | 设置项 `sharedDesktopAutoHideControls` | `smartshare.desktop.clearTaskbar` / `.showEnterTaskbar`<br>`.getTaskbarSwitch` / `.setTaskbarSwitch` | A | PC 粒度更细（可清任务栏、可切换） |
| 并发保护 | `checkConcurrent` 对应 PC | `smartshare.desktop.checkConcurrent` | A | PC 有显式并发检查，HC 在 open 内部做 |
| 对端机型 | 设备对象字段 | `smartshare.desktop.getPeerDeviceModel`<br>`.isLyraDevice` | A | PC 可判断走 Lyra 还是 IDM 通道 |
| 通道偏好 | 无 | `smartshare.desktop.getCanSupportWlan` / `.setCanSupportWlan`<br>`.isSupportWlan` | A | PC 可强制 WLAN 通道 |
| 屏幕扩展（副屏）（**2026-11-04 移出范围**，仅存证据） | `updateScreenExtensionSidebarPosition` | `smartshare.padshare.coop.setMonitorPosition`<br>`HandleSetPadCoopMonitorPosition` / `HandleSetPadShareMonitorPosition` | A/B | **不同能力**：HC 的"屏幕扩展"是副屏窗口侧栏；PC 的是平板/显示器协同的显示器位置。实现时不要互相映射 |
| 副屏加载态 | 事件 `subScreenLoadingChanged` | 无 | A | HC 独有 |
| 投屏（Miracast） | 无 | `smartshare.miracast.start/stop/cancel/switchMode`<br>`.inputVerifyCode` / `.verifyCodeTimeout` / `.updateDriver`<br>`.getWindowList` | A | 只有 PC。底层 `libmirror.dll`（`GetMirrorClient`、`getMirrorServerTime`） |
| 平板共享（本项目口径：`padshare.share.*` **现在只服务键鼠共享**） | 仅事件 `padExtensionStatusChanged` | `smartshare.padshare.share.*`（7 方法）+ `HandleStartShare`/`HandleShareExit`/`IsPadShareRunning` | A/B | 只有 PC 有完整实现 |
| 平板协同（**2026-11-03 收敛，明确不做**） | 无 | `smartshare.padshare.coop.*`（14 方法）+ `SetCoop*Callback`（9 个） | A/B | 只有 PC。分 V10/V20 两代协议（`pad_cooperation_v10/v20`） |
| 鼠标触发共享 | 无 | `smartshare.padshare.mouseTrigger.*`（7 方法） | A | 只有 PC |
| 拖拽 | 无 | `smartshare.padshare.dragdrop.*`（4）+ `dragdrop_v20` + `AddDragDropUI` | A/B | 只有 PC。V10/V20 双版本 |

## 3.5 应用接力域

| 功能 | HC | PC | 证据 | 语义差异 |
| --- | --- | --- | :---: | --- |
| 最近应用 | `getRecentApps` + `recentAppsChanged` | `smartshare.handoff.openRelayApp` 族 | A | HC 有列表查询；PC 直接按包名/窗口打开 |
| 打开接力 | `openRecentApp` | `smartshare.handoff.openRelayApp`<br>`.openSubMirror`（子镜像） | A | PC 多「子镜像」模式 |
| 断开 | `disconnectRecentApp` | `smartshare.handoff.tryCloseTaskbarApp` | A | 语义相近 |
| 可接力校验 | `checkAppIsValid` | `smartshare.handoff.isAppMirrorExist` | A | 等价 |
| 应用下载 | 无 | `smartshare.handoff.downloadApp` / `.cancelDownloadApp`<br>`.pauseDownloadApp` / `.resumeDownloadApp` | A | PC 独有（对端没装应用时 PC 帮下载） |
| WPS 文档接力 | 无（走 `office_message_handler` 消息层） | `smartshare.handoff.openWps` / `.isWpsProcessing` | A/B | 只有 PC 有 RPC 方法；`midata.wps.*` Protobuf 是这条链的报文 |
| 任务栏提示 | 无 | `smartshare.handoff.taskbarMsg` | A | PC 独有 |
| 开关 | 无（跟随 `settingsChanged`） | `smartshare.handoff.getSwitch` / `.setSwitch` | A | PC 有独立开关 |

## 3.6 外设与协作域

| 功能 | HC | PC | 证据 | 唯一实现方 |
| --- | --- | --- | :---: | --- |
| 跨设备剪贴板 | 只有设置项 `crossDeviceClipboardEnabled` | `smartshare.relayBox.clipboardSync.*`（21 方法）<br>原生 `clipboard_sync/`（9 个 .cpp） | A/B | **PC** |
| 耳机连接/降噪 | 无 | `smartshare.earphone.devices.*`（20）<br>`.info.setReduceNoiseMode` / `.setTransMode` / `.setCloseMode` | A | **PC** |
| 通话协作 | 无 | `smartshare.telephoneCooperation.*`（12） | A | **PC** |
| NFC 碰一碰 | 无 | `smartshare.nfcShare.*`（7）<br>原生 `nfc_data*` + `nfc_touch_file_handler` | A/B | **PC** |
| 分布式相机 | 无 | `smartshare.cameraCooperation.*`（5）<br>`MiDistributedCamera.dll` | A | **PC** |
| 分布式音频 | 无 | `smartshare.audioShare.init`<br>`MiDistributedAudio.dll` | A | **PC** |
| 分布式文件 / 远程文件 | 无 | `smartshare.distributedFile.*`（6）<br>`MiDistributedFileServer.dll` + `SambaServer.exe` + `dokan2` | A/B | **PC** |
| 低电量提醒 | 无 | `smartshare.lowPowerNotification.*`（3）<br>`GetLowPowerNotificationBusiness` | A/B | **PC** |
| 键鼠共享 | 无（`hid_report` 在消息层，HC 无 RPC 面） | 消息层 `hid_report_message_handler` / `mousepointChange_message_handler`；`hid_report_mgr` | B | **PC** |
| 通知镜像 | 无 | `notification_message_handler` / `notification_interaction_message_handler` / `relay_notification_handler`；`appSetting.getShowNotification` | B | **PC** |

## 3.7 网络域

| 功能 | HC | PC | 证据 | 语义差异 |
| --- | --- | --- | :---: | --- |
| 网络状态 | `getNetworkStatus` + `networkChanged` | 无独立方法（事件内嵌） | A | HC 独有查询 |
| 请求热点 | `requestHotspot` + `hotspotPhaseChanged` | `smartshare.netcollab.connect` / `.connectWithMode` | A | HC 有阶段事件；PC 有「连接模式」参数 |
| 断开热点 | `disconnectHotspot` | `smartshare.netcollab.disconnect` | A | 等价 |
| 自动连 | `enableHotspotAutoConnect` + `getHotspotAutoConnectEligibility`<br>事件 `hotspotAutoConnected` | `smartshare.netcollab.getAutoConnectCar` / `.setAutoConnectCar` | A | **语义不同**：HC 是通用自动连；PC 是「车载自动连」 |
| 待连接 | 无 | `smartshare.netcollab.getPendingConnect` | A | PC 独有（可查当前挂起的连接请求） |
| 协同时间戳 | 无 | `smartshare.netcollab.setLastNetCollabTime` / `.setManualNetDisconnTime` | A | PC 用于抑制频繁弹窗 |
| 定位权限 | `requestLocationPermission` / `getLocationAuthorizationStatus` | 无（`featureSettings` 间接） | A | HC 独有（Win 的 WLAN 扫描需定位权限） |
| 专用网络 | `getPrivateNetworkStatus` | `smartshare.firewall.repair` / `hwRadio.repair` | A | HC 只查，PC 可修 |

## 3.8 账号、设置、运维域

| 功能 | HC | PC | 证据 | 语义差异 |
| --- | --- | --- | :---: | --- |
| 登录态 | `getAccountStatus` + `accountChanged` | `smartshare.miAccount.getLoginStatus` / `.event` | A | 等价 |
| 登录/登出 | `login` / `logout` / `syncAccount` | `smartshare.miAccount.login` / `.logout` / `.openWebsite` | A | HC 的 `login` 拉起完整登录窗（渲染层还有 `account:nativeLogin:qr/sms` 16 条 IPC）；PC 只打开网页 |
| 隐私授权 | `acceptPrivacyConsent` / `withdrawPrivacyConsent` | 无 | A | HC 独有（合规要求） |
| 功能设置 | `getFeatureSettings` / `setFeatureSetting`（实测 5 项） | `smartshare.featureSettings.getAll/getGlobal/getFeature/getSetting`<br>`.setGlobal` / `.setFeature` | A | PC 支持 4 个粒度（全局/特性/单键/按域） |
| 应用设置 | 无 | `smartshare.appSetting.getShowNotification` / `.setShowNotification`<br>`.getRemoteFileManagement` / `.setRemoteFileManagement` | A | PC 独有 |
| 托盘 | 无（Electron 自管） | `smartshare.trayControl.init/uninit/updateTheme` + `CreateTrayControlBusiness` / `SetTrayControlUI` | A/B | PC 独有 |
| 电源 | 无 | `smartshare.power.setPowerSaveMode` / `.setBatteryPowerSaveMode`<br>+ `SetPowerSaveMode` | A/B | PC 独有 |
| 环境检测 | `checkEnv` | `smartshare.serviceChecker.repairService` / `.ignoreRepairService`<br>`smartshare.hwRadio.getState` | A | HC 只检测，PC 能修 |
| 更新 | `checkUpdate`（task） + `updateStatusChanged` | `smartshare.update.checkUpdateInfo` / `.requestPackege`<br>`.installPackege` / `.getAutoDownloadEnabled` | A | 等价；PC 有包下载/安装分离 |
| 反馈 | `submitFeedback`（task） | 无 | A | HC 独有 |
| 系统显示 | 无 | `smartshare.system.display.getSettings` / `.setResolution` / `.setScale`<br>`.openDisplaySettings` | A | PC 独有（协同模式需要改分辨率） |
| 关机 | 无 | `smartshare.system.shutdown` | A | PC 独有 |
| 埋点 | 5 个 `analytics.*` 事件 | `smartshare.onetrack.*`（3） | A | **不做**（`AGENTS.md` §1） |
| 应用商店 | 无 | `yyb_controller` / `yyb_installer` | B | **不做** |

## 3.9 实现建议

### 只接 HC 就能做出来的最小可用集

`设备列表 / 切换 / 响铃 / 扫码添加 / 文件互传 / 妙享桌面 / 应用接力 / 热点 / 设置 / 更新 / 账号`

—— 共 11 个域，对应 [01](01-hyperconnect-rpc.md) §1.5 的 **45 个方法**
（设备 7 + 传输 9 + 桌面 7 + 接力 4 + 热点 5 + 设置 2 + 更新 1 + 账号 9 + `checkEnv` 1）。
`MiHome.Interconnect` 现有实现已覆盖其中大部分（见 [../hyperconnect/06-winui3-rewrite.md](../hyperconnect/06-winui3-rewrite.md)）。

### 必须接 PC 才能做的

`剪贴板同步 / 平板共享 / 平板协同 / 拖拽 / 投屏 / 键鼠共享 / 通知镜像 / 耳机 / 通话 / NFC /
分布式相机 / 分布式音频 / 分布式文件 / 低电量提醒 / 托盘 / 设备固定 / 应用下载 / WPS 接力`

—— 共 18 个域，**只有 `smartshare.*` 有实现**，HC 侧连降级入口都没有。

### 两栈语义冲突、需要显式选择的

| 冲突点 | HC 语义 | PC 语义 | 建议 |
| --- | --- | --- | --- |
| 「屏幕扩展」 | 副屏窗口的侧栏位置 | 协同模式的显示器位置 | **不要互相映射**，作为两个独立能力 |
| 「自动连热点」 | 通用自动连 | 车载自动连 | 作为两个设置项，键名分开 |
| 设备列表 | 一份（含能力位） | 两份（设备中心 / 会话） | 统一模型取并集，`backends` 记录来源（[../micontinuity/02-protocol.md](../micontinuity/02-protocol.md) §2.6） |
| 传输进度 | 推（事件） | 拉（`task.progress.get`） | 网关侧统一转推送，PC 后端内置 500 ms 轮询 |
| 扫码时序 | 五态事件 | 只有「打开搜索窗」 | PC 后端在 UI 层补时序合成，或该功能固定走 HC |

### 不建议做的

| 项 | 原因 |
| --- | --- |
| `smartshare.onetrack.*` / `interconnect.analytics.*` | 埋点与「隐私优先」定位冲突（`AGENTS.md` §1） |
| `yyb_controller` / `yyb_installer` | 应用商店，与两条产品线无关 |
| `smartshare.system.shutdown` | 远程关机，超出「互联 + 设备控制」边界 |
| `smartshare.system.display.setResolution/setScale` | 系统显示设置。仅当「协同模式必需」时才作为协同的内部步骤调用，不进设置页 |
