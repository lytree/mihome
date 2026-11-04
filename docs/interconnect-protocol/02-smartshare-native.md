# 2. PC 栈：MiSmartShare 6.0.0.39 原生能力面与协议

> **历史副本（2026-10-31 口径）**：本册不再作为现行契约 / 资产入口；现行入口见 [../xiaomipcmanager/00-assets-index.md](../xiaomipcmanager/00-assets-index.md)。


资料源：

- `E:\decompile\MiSmartShare`（符号面 + 5 个二进制的函数级反编译）
- `_re/XiaomiPCManager/6.0.0.39/MiSmartShare`（原始二进制，100 个 dll/exe）
- `_re/XiaomiPCManager/03-ida/MiSmartShareHost`（Thrift 宿主伪代码 6.2 MB + 字符串 242 KB）

本册除特别标注外为 **B 级**（导出符号 / 源文件路径 / 日志字符串）。§2.3 的 `smartshare.*`
方法名是明文常量，属 **A 级**。

## 2.1 资料构成与覆盖度

| 产物 | 内容 | 规模 |
| --- | --- | ---: |
| `inventory/exports_all.csv` | 100 个二进制的全量导出 | 14.9 MB |
| `inventory/source_paths_all.csv` | 从 PDB 残留路径还原的源文件清单 | 228 行 |
| `inventory/exports_*.txt` | 18 个重点库的导出（可读签名） | 逐库 5–3 M 行 |
| `decompiled/MiSmartShareDLL/funcs` | IDA 逐函数伪代码 | **36 616** 函数 |
| `decompiled/MiSSO/funcs` | 同上 | 2 265 |
| `decompiled/MiStreamService/funcs` | 同上 | 1 349 |
| `decompiled/QcBtWrapper/funcs`、`decompiled2/QcBt/funcs` | 同上 | 26 + 79 |
| `decompiled/managed/MiSmartShareClrWrapper` | C++/CLI 混合程序集反编译（Ilspy），13 个有效 wrapper | ≈220 KB |
| `_re/.../03-ida/MiSmartShareHost` | Thrift 宿主伪代码 + strings | 6.2 MB / 242 KB |

**覆盖度警告**：`work/bin` 下有 77 个二进制，只有 **5 个**做了函数级反编译。
其余 95 个（`micont_rtm`、`micontinuity_sdk`、`dist_*`、`lyra_*`、`idm*`）**只有导出符号**，
没有伪代码。凡涉及这些库内部行为的结论都是 C 级。

`source_paths_all.csv` 只有 228 行 —— 因为它是从字符串表里的 PDB 路径抓的，
只覆盖被采样到的编译单元，不代表真实文件数。

## 2.2 分层架构

```
┌─────────────────────────────────────────────────────────────┐
│ MiSmartShareHost.exe         Thrift 宿主进程（UI 侧的 RPC 服务端）│
│   ├─ InvokeJson / RegisterClientCallback / UnregisterClientCallback
│   └─ 转发到 MiSmartShareDLL 的 *Business / *UI                    │
├─────────────────────────────────────────────────────────────┤
│ MiSmartShareDLL.dll          业务总入口，108 个业务导出           │
│   ├─ smart_share/           84 个 .cpp + 2 个头文件（设备/共享/接力/耳机/…）│
│   ├─ midrop/                15 个 .cpp（互传：BLE + HTTP + 任务）  │
│   ├─ clipboard_sync/        9 个 .cpp（跨设备剪贴板）             │
│   ├─ NetworkCollaboration/  8 个 .cpp（网络协同 / 热点）          │
│   ├─ miracast/              7 个 .cpp（投屏）                    │
│   └─ 其他：pipe / firewall / nfc / ppt_ctrl / audio_share / DB …  │
├─────────────────────────────────────────────────────────────┤
│ MiScreenShareBusiness       屏幕共享业务（31 个消息处理器）       │
│   与 MiSmartShareDLL 同属一个进程，负责镜像/协同的消息路由         │
├─────────────────────────────────────────────────────────────┤
│ 能力组件                                                      │
│   ConcurrentSession · MiSharedAuth · MiDropTransfer · libmirror   │
│   MiDistributed{Audio,Camera,FileServer} · MiMultiDeviceConnection │
│   MiPlayCastSDK · MiTelephone · MiTwsRecords · MiScanner · dmsdk   │
├─────────────────────────────────────────────────────────────┤
│ 分布式底座                                                    │
│   Lyra（rpc_binder / Channel / Service / Netbus / MessageCenter）  │
│   IDM（idmsdk / idmruntime / idm_lyra_compat）                    │
│   dist_*（data / fs / handoff / hw_srv 四组 SDK + 服务端）         │
└─────────────────────────────────────────────────────────────┘
```

分层证据：`lyra::rpc_binder::RpcClient/RpcServer` 与 `MultiDeviceConnPipeServer` 出现在
`MiDistributedCamera` / `MiMultiDeviceConnection` 的导出里（`exports_MiDistributedCamera.txt`），
说明 RPC binder 是底座而非业务自建。

## 2.3 Thrift 宿主协议（A）

`MiSmartShareHost.exe` 是把原生能力暴露给 UI 的唯一 RPC 入口。

### 传输与端点

| 项 | 值 | 来源 |
| --- | --- | --- |
| 管道 | `\\.\pipe\xpm2_mi_smart_share_host_thrift_v1` | strings `0x14012B520` |
| 服务名 | `mi_smart_share_host_thrift_server` | strings |
| 编码 | Thrift `TBinaryProtocol`（strict message header） | 伪代码 + `TProtocolException` 字符串 |
| 服务端参数 | `buffer_bytes`、`max_connections`（启动时打日志） | `Creating Thrift pipe server, pipe={}, buffer_bytes={}, max_connections={}` |
| 上限 | `MaxMessageSize` / `Exceeded size limit` / `Exceeded depth limit` | strings |

### Thrift 服务定义（3 个方法）

```thrift
service MiSmartShareHost {
  string InvokeJson(1: string method, 2: string requestJson)
  oneway void RegisterClientCallback(1: string clientId,
                                     2: string endpoint,
                                     3: string subscriptionsJson)
  oneway void UnregisterClientCallback(1: string clientId)
}
```

- `InvokeJson` 的 `method` 是短名（日志里叫 `thriftMethod`），`requestJson` 是**内层
  JSON-RPC 2.0 信封**（日志同时打 `rpcMethod`，说明宿主会解出内层的 `method` 字段）；
- 请求过大直接拒绝，返回内层错误而非抛 Thrift 异常：

  ```json
  {"jsonrpc":"2.0","id":null,"error":{"code":-32600,"message":"request_json too large"}}
  ```

### 回调（事件下行）

`mi_smart_share_host::ClientCallbackManager` 职责（方法名来自 strings）：

| 方法 | 语义 |
| --- | --- |
| `RegisterOrUpdate` | 按 `clientId` 注册或更新端点与订阅 |
| `Unregister` | 注销 |
| `Clear` | 清空（宿主关闭时） |
| `Publish` | 事件分发入口 |
| `RemoveIfSameEndpoint` | 同端点重连时剔除旧记录 |
| `SendEvent` | 实际发送 |

关键行为约束：

- **回调端点必须是「短管道名」**，不接受完整 `\\.\pipe\...` 路径：
  `callback skipped legacy/full pipe endpoint ... Thrift callback endpoint must be a short pipe name`；
- 订阅串过长直接忽略并记日志（`subscriptions too large`）；
- **宿主不接管 UI 侧的回调注册**（`host does not own UI callback registrations`）——
  PC 的 UI 回调由 UI 进程自己注册；
- 事件受特性门控：`callback skipped by feature gate, event=, code=, feature=`；
- 死客户端自动剔除（`callback dead client removed`）、慢客户端告警（`callback send slow`）、
  空端点跳过、非法 UTF-8 替换不报错；
- 客户端需自行提供 `protocol`（`callback skipped unsupported protocol`）。

### 内层 JSON-RPC

与 HC 同构（`jsonrpc:"2.0"`、`id`、`method`、`params`、`error.code`），因此
[01](01-hyperconnect-rpc.md) §1.4 的信封规则可直接复用，只是外层换成 Thrift string。

## 2.4 `smartshare.*` 方法面（316 条字面量，A）

来源：`MiSmartShareHost` 字符串表，按二级域去重统计 **316 条 / 36 域**。

**口径说明**（与 [../xiaomipcmanager/03-smartshare-rpc.md](../xiaomipcmanager/03-smartshare-rpc.md) 的
「273 方法」不矛盾，两者统计对象不同）：

| 类别 | 条数 | 说明 |
| --- | ---: | --- |
| 命名空间前缀 | 20 | 如 `smartshare.midrop`、`smartshare.padshare`，用于通配订阅，不是可调用方法 |
| 事件 | 31 | `*.event` 及其子项，宿主推送用 |
| **方法级** | **265** | 真正可 `InvokeJson` 的条目 |

273 来自另一份清洗脚本 `_re/XiaomiPCManager/07-data/pcmanager-smartshare-methods-clean.txt`，
差异 8 条在于是否收纳 `smartshare.system.*` / `callback.*` / `debug.*` 等运维方法。
**全集见 [02a-smartshare-methods.md](02a-smartshare-methods.md)**（316 条逐条列出，脚本生成）；
本节只按域摘录主干，便于阅读。

带 `(命名空间)` 的是前缀本身，带 `event` 的是事件前缀。

### 设备与连接（16）

```
smartshare.deviceCenter.getDeviceList
smartshare.deviceCenter.event.devicesChanged
smartshare.connection.getDeviceList
smartshare.connection.connectDevice
smartshare.connection.cancelConnect
smartshare.connection.disconnectDevice
smartshare.connection.switchDeviceInfo
smartshare.connection.switchDeviceList
smartshare.connection.event
smartshare.deviceInfo.getDeviceBatteryLevel
smartshare.deviceInfo.openActiveApp
smartshare.deviceInfo.event
smartshare.devicepin.getPinnedDevices
smartshare.devicepin.setDevicePinned
smartshare.devicepin.clearLocalPinnedDevices
smartshare.devicepin.event.pinnedDevicesChanged
```

> 注意 `deviceCenter.getDeviceList` 与 `connection.getDeviceList` 是**两份不同语义的列表**：
> 前者是「设备中心」全量（含离线、含能力位），后者是「可连接/已连接」会话列表。

### 响铃（6）

```
smartshare.deviceRing.startRingingDevice      smartshare.deviceRing.stopRingingDevice
smartshare.deviceRing.clearDeviceRingingCapability
smartshare.deviceRing.deviceRingInitFinished  smartshare.deviceRing.event
```

### 设备搜索 / 扫码（6）

```
smartshare.shareSearch.open     smartshare.shareSearch.init
smartshare.shareSearch.checkShortcut  smartshare.shareSearch.getShortcutKey
smartshare.shareSearch.updateShortcutKey
```

### MiDrop 互传（21）

```
smartshare.midrop.createSendTask        smartshare.midrop.createSendTaskFromMenu
smartshare.midrop.cancelTask            smartshare.midrop.cancelAllTaskOfAllDevice
smartshare.midrop.receiveTask           smartshare.midrop.rejectTask
smartshare.midrop.task.progress.get     smartshare.midrop.task.status.get
smartshare.midrop.getCachedDeviceList   smartshare.midrop.getDeviceDiscoveryStatus
smartshare.midrop.switchDeviceDiscoveryStatus
smartshare.midrop.getDeviceName         smartshare.midrop.setDeviceName
smartshare.midrop.getDownloadFolder     smartshare.midrop.setDownloadFolder
smartshare.midrop.isDeviceSameAccount   smartshare.midrop.executeFile
smartshare.midrop.downloadFileExplorer  smartshare.midrop.openMiracastExplorer
smartshare.midrop.event
```

### 妙享桌面（28）

```
smartshare.desktop.open   smartshare.desktop.close   smartshare.desktop.init
smartshare.desktop.checkConcurrent      smartshare.desktop.isDeviceScreenShare
smartshare.desktop.clearTaskbar         smartshare.desktop.showEnterTaskbar
smartshare.desktop.closeEnterTaskbar    smartshare.desktop.getTaskbarSwitch
smartshare.desktop.setTaskbarSwitch     smartshare.desktop.getTitleState
smartshare.desktop.setTitleState        smartshare.desktop.getPeerDeviceModel
smartshare.desktop.getCloseWindowForConnecting  smartshare.desktop.setCloseWindowForConnecting
smartshare.desktop.setActivelyClose     smartshare.desktop.checkShortcut
smartshare.desktop.getShortcutKey       smartshare.desktop.updateShortcutKey
smartshare.desktop.resetShortcuts       smartshare.desktop.resetClipboardShortcuts
smartshare.desktop.isLyraDevice         smartshare.desktop.getCanSupportWlan
smartshare.desktop.setCanSupportWlan    smartshare.desktop.isSupportWlan
smartshare.desktop.setTrackParameter    smartshare.desktop.event
```

### 平板协同 / 平板共享（37）

```
# coop（平板协同）
smartshare.padshare.coop.getCurMode       smartshare.padshare.coop.takeOver
smartshare.padshare.coop.castExit         smartshare.padshare.coop.screenLocked
smartshare.padshare.coop.dropToPad        smartshare.padshare.coop.deviceChange
smartshare.padshare.coop.displayChange    smartshare.padshare.coop.getAudioSource
smartshare.padshare.coop.setAudioSource   smartshare.padshare.coop.getDockerStatus
smartshare.padshare.coop.setDockerStatus  smartshare.padshare.coop.getPadResolution
smartshare.padshare.coop.setPadResolution smartshare.padshare.coop.setMonitorPosition
# share（平板共享）
smartshare.padshare.share.start           smartshare.padshare.share.exit
smartshare.padshare.share.takeOver        smartshare.padshare.share.isRunning
smartshare.padshare.share.deviceChange    smartshare.padshare.share.getMonitorPosition
smartshare.padshare.share.setMonitorPosition
# dragdrop（V10/V20 双版本）
smartshare.padshare.dragdrop.isUsingV10   smartshare.padshare.dragdrop.isUsingV20
smartshare.padshare.dragdrop.cancelV10    smartshare.padshare.dragdrop.cancelV20
# mouseTrigger（鼠标触发平板共享）
smartshare.padshare.mouseTrigger.addDevice    smartshare.padshare.mouseTrigger.lostDevice
smartshare.padshare.mouseTrigger.confirmShare smartshare.padshare.mouseTrigger.getSettings
smartshare.padshare.mouseTrigger.setSettings  smartshare.padshare.mouseTrigger.padShareStatus
smartshare.padshare.mouseTrigger.triggerWindowStatus
# 事件
smartshare.padshare.event  smartshare.padshare.event.coop.takeOverResult
smartshare.padshare.event.share.takeOverResult
```

### 跨设备剪贴板（27）

```
smartshare.relayBox.clipboardSync.getSwitch        ...setSwitch
smartshare.relayBox.clipboardSync.startCopy        ...startPaste   ...cancelPaste
smartshare.relayBox.clipboardSync.setClipboardData
smartshare.relayBox.clipboardSync.showClipboardList ...deleteListItem
smartshare.relayBox.clipboardSync.syncProgress     ...updateTransferProgress
smartshare.relayBox.clipboardSync.channelError     ...stopReceiveFile
smartshare.relayBox.clipboardSync.getTrayIconVisible  ...setTrayIconVisible
smartshare.relayBox.clipboardSync.getShortcutKey   ...updateShortcutKey ...checkShortcut
smartshare.relayBox.clipboardSync.dataSyncNotify   ...conflictToastTip ...disableTip
smartshare.relayBox.clipboardSync.openRemoteUrl
smartshare.relayBox.openSmartClipBoard  smartshare.relayBox.openUrl
smartshare.relayBox.disableClipBoardMsg smartshare.relayBox.event
smartshare.relayBox.event.clipboardSync.switchChanged
```

### 应用接力（17）

```
smartshare.handoff.init           smartshare.handoff.openRelayApp
smartshare.handoff.openSubMirror  smartshare.handoff.openWps
smartshare.handoff.downloadApp    smartshare.handoff.cancelDownloadApp
smartshare.handoff.pauseDownloadApp  smartshare.handoff.resumeDownloadApp
smartshare.handoff.isAppMirrorExist  smartshare.handoff.isWpsProcessing
smartshare.handoff.getSwitch      smartshare.handoff.setSwitch
smartshare.handoff.taskbarMsg     smartshare.handoff.tryCloseTaskbarApp
smartshare.handoff.sendAdvancedConnectionResult
smartshare.handoff.event
```

### 耳机协作（24）

```
smartshare.earphone.devices.connect / disconnect / reconnect / retry / unpair
smartshare.earphone.devices.connectAutoFlow / enableAutoFlow / isEnableAutoFlow
smartshare.earphone.devices.isSupportAutoFlowPod
smartshare.earphone.devices.enableMiPods / disableMiPods / enableTws / getTwsSwitch
smartshare.earphone.devices.reloadAllPods / clearAllPods / disconnectRemote
smartshare.earphone.devices.getSupport / getCurAnim / isShowTip2TwsOn
smartshare.earphone.info.setCloseMode / setReduceNoiseMode / setTransMode
smartshare.earphone.event
```

### 通话协作（14）

```
smartshare.telephoneCooperation.init / uninit
smartshare.telephoneCooperation.ring / answer / reject / hangup
smartshare.telephoneCooperation.silence / transfer / release / releaseReply
smartshare.telephoneCooperation.callInfo / callState
smartshare.telephoneCooperation.event
```

### 投屏（Miracast，13）

```
smartshare.miracast.start / stop / cancel / switchMode
smartshare.miracast.event.startswitchmode / event
smartshare.miracast.getWindowList / windowVisibilityChange
smartshare.miracast.inputVerifyCode / verifyCodeTimeout
smartshare.miracast.updateDriver / resolveMiDropProcessing
```

### 网络协同（11）

```
smartshare.netcollab.connect / connectWithMode / disconnect / init
smartshare.netcollab.getPendingConnect   smartshare.netcollab.getAutoConnectCar
smartshare.netcollab.setAutoConnectCar   smartshare.netcollab.setLastNetCollabTime
smartshare.netcollab.setManualNetDisconnTime
smartshare.netcollab.event
```

### 分布式相机（6）与分布式文件（7）

```
smartshare.cameraCooperation.init / getCameraList / selectCombinedCamera
smartshare.cameraCooperation.deviceChange / event

smartshare.distributedFile.server.init / server.enable
smartshare.distributedFile.miTrust.startAccessAuthentication
smartshare.distributedFile.miTrust.cancelAuthentication
smartshare.distributedFile.distFile.toastResponse
smartshare.distributedFile.event
```

### NFC（8）、音频共享（3）、低电量提醒（3）

```
smartshare.nfcShare.activeWindow / receiveTouchFiles / rejectTouchFiles / cancelTouchFiles
smartshare.nfcShare.getTouchMonitorEnabled / ignoreUsage / event

smartshare.audioShare.init / event

smartshare.lowPowerNotification.disconnectChannel / powerSavingMode / event
```

### 设置、电源、系统、托盘（4+4+8+4）

```
smartshare.featureSettings.getAll / getGlobal / getFeature / getSetting
smartshare.featureSettings.setGlobal / setFeature
smartshare.featureSettings.getEarphoneQuickConnectEntryVisibility

smartshare.appSetting.getShowNotification / setShowNotification
smartshare.appSetting.getRemoteFileManagement / setRemoteFileManagement

smartshare.power.setPowerSaveMode / setBatteryPowerSaveMode
smartshare.power.event.powerSaveModeChanged

smartshare.system.getPcModel / shutdown / disableMiContRuntime
smartshare.system.windowVisibilityChange
smartshare.system.display.getSettings / setResolution / setScale
smartshare.system.openDisplaySettings

smartshare.trayControl.init / uninit / updateTheme / event
```

### 账号、应用、更新、诊断（5+3+7+7）

```
smartshare.miAccount.getLoginStatus / login / logout / openWebsite / event
smartshare.appManager.openApp / openAppInNewWindow

smartshare.update.checkUpdateInfo / requestPackege / installPackege
smartshare.update.getAutoDownloadEnabled / setAutoDownloadEnabled
smartshare.update.getIgnoreUpdate / event

smartshare.serviceChecker.repairService / ignoreRepairService / event
smartshare.firewall.repair       smartshare.hwRadio.getState / repair / event
smartshare.debug.ping / log / emitTestEvent / event.message
smartshare.lifecycle.init / initLog / uninit
smartshare.common.mainTabChange / windowVisibilityChange / event

# 回调与埋点
smartshare.callback.register / unregister / list
smartshare.onetrack.getTrackManager / setEnableTrack / trackEvent
```

> `smartshare.callback.register` 的 `subscriptions` 是**前缀通配数组**（`smartshare.midrop.event`
> 这类），宿主按前缀匹配分发；`smartshare.debug.ping` 是连通性探针，实现侧首测用它。

## 2.5 `MiSmartShareDLL.dll` 能力面（129 导出，B）

129 个导出中 **20 个是 C++ 构造/析构/赋值运算符**（`EarphoneDeviceInfo` / `EarphoneSupport` /
`FlowReusltDetailsInfo` / `winMiTrustService` 四类）＋ `DllEntryPoint`，业务导出 **108 个**。

### 生命周期与全局（9）

| 导出 | 说明 |
| --- | --- |
| `InitMiSmartShare` / `UnInitMiSmartShare` | 模块初始化 / 反初始化 |
| `InitMiSmartShareLog` | 日志初始化 |
| `SetMiSmartShareDeviceName` | 设置本机在互联中的显示名 |
| `SetPowerSaveMode` | 省电模式（影响发现频率） |
| `GetPcModel` / `GetCurMode` | 机型与当前模式 |
| `WindowVisibilityChange` | 窗口可见性通知（影响发现强度） |
| `DisableMiContRuntime` | 关闭 MiContRuntime（降级路径，超时 35 s） |

### Business 工厂：`Create*`（24）

```
CreateAppSettingBusiness        CreateCommonBusiness            CreateConnectionBusiness
CreateCameraCooperationBusiness CreateClipboardSyncBusiness     CreateDeviceRingBusiness
CreateDistributedFileBusiness   CreateDragDropV10Business       CreateDragDropV20Business
CreateHWRadioBusiness           CreateMiracastBusiness          CreateOneTrackBussiness
CreatePadCoopBusiness           CreatePadShareBusiness          CreateRelayMessageBusiness
CreateScreenShareDesktopBusiness CreateShareSearchMgrBusiness
CreateTelephoneCooperationBusiness  CreateTrayControlBusiness
CreateTriggerPadShareBusiness   CreateEarphoneDevicesBusiness
CreateEarphoneInfoBusiness      createServiceCheckerBusiness
```

### Business 单例：`Get*`（11）

```
GetAudioShareBusiness   GetDeviceInfoBusiness  GetDistFileBusiness
GetMiTrustBusiness      GetNetCollabBusiness   GetUpdateBusiness
GetFirewallBusiness     GetLowPowerNotificationBusiness
GetMiAccountBusiness    GetMiDropBusiness      GetNFCShareBusiness
```

### UI 注入：`Set*UI`（20）+ `Add*UI`（13）

`Set*UI` 是「单实例注入」（`SetAppSettingUI`、`SetAudioShareUI`、`SetClipboardSyncUI`、
`SetConnectionUI`、`SetDeviceInfoUI`、`SetDistFileUI`、`SetHandoffUI`、`SetMiTrustUI`、
`SetNetCollabUI`、`SetServiceCheckerUI`、`SetTrayControlUI`、`SetUpdateUI`、`SetMiDropUI`、
`SetMiAccountUI`、`SetFirewallUI`、`SetLowPowerNotificationUI`、`SetNFCShareUI`、
`SetEarphoneDevicesUI`、`SetEarphoneInfoUI`、`SetEarphonePopupUI`）。

`Add*UI` 是「多播追加」（`AddCameraCooperationUI`、`AddCommonUI`、`AddDeviceRingUI`、
`AddDistributedFileUI`、`AddDragDropUI`、`AddHWRadioUI`、`AddMiracastUI`、`AddPadCoopUI`、
`AddPadShareUI`、`AddRelayMessageUI`、`AddScreenShareDesktopUI`、`AddTelephoneCooperationUI`、
`AddTriggerPadShareUI`）。

> 这个 `Set` / `Add` 的区分很关键：`Set` 覆盖唯一 UI 回调（如托盘、设置页），
> `Add` 允许多个观察者（如屏幕共享状态可被多处监听）。实现侧对应「单订阅」与「多播」两种通道。

### 全局回调注册：`Set*Callback`（14）

```
SetDeviceAddCallback          SetDeviceLostCallback
SetStartShareModeCallback     SetShareModeOnCallback
SetShareModeExitCallback      SetShareModeExceptCallback
SetShareModeChangeStateCallback
SetCoopModeOnCallback         SetCoopModeExitCallback
SetCoopModeExceptCallback     SetCoopModeChangeStateCallback
SetCoopModeFinishedStateCallback  SetCoopCloneModeOnCallback
SetCoopExtendModeOnCallback
SetCoopAudioChangeStateCallback   SetCoopRatioChangeStateCallback
SetTriggerWindowShowCallback  SetTriggerWindowCloseCallback
```

（18 条，按功能可分三组：设备增删 2 / 共享模式 5 / 协同模式 9 / 触发窗口 2。）

### 直接操作：`Handle*` 与 `Is*`（12）

| 导出 | 说明 |
| --- | --- |
| `HandleStartShare` / `HandleShareExit` | 开始 / 退出平板共享 |
| `HandleCastExit` | 退出投屏 |
| `HandleDropToPadRequest` | 拖拽到平板 |
| `HandleScreenLocked` | 屏幕锁定事件 |
| `HandleSetAudioSource` | 切换音频源 |
| `HandleSetPadCoopMonitorPosition` / `HandleSetPadShareMonitorPosition` | 显示器位置 |
| `HandleSetPadResolution` / `HandleSetPadDockerStatus` | 平板分辨率 / Dock 状态 |
| `HandleSettingsMouseTrigger` | 鼠标触发设置 |
| `IsPadShareRunning` | 平板共享运行态 |

### 应用接力与外部窗口（3）

`HandoffInstance`、`ReleaseMiSmartShareHandoffInstance`、`OpenPhoneApp`、`OpenPhoneAppInNewWindow`。

## 2.6 业务模块（`smart_share` 84 个 `.cpp` + 2 个头文件，B）

来源 `source_paths_all.csv`（全表 227 条源文件、按前两级路径聚合为 56 个模块）。
下列归类是**按文件名语义抽样归类**，覆盖主干模块，不等于全部 84 个。

### 设备与会话管理（12）

`devices_manager`、`smart_share_device_mgr`、`smart_share_connection_mgr`、`device_info_business_mgr`、
`device_battery_level_mgr`、`connect_device_loading_state`、`connect_command`、`share_request_cmd`、
`disconnect_business_state`、`controller_manager`、`channels_manager`、`operation_task_cache`

### 平板共享 / 协同（12）

`pad_base_mgr`、`pad_share_mgr`、`pad_share_v10`、`pad_share_v20`、`pad_share_state`、
`pad_share_mouse_trigger`、`pad_share_concurrent_executor`、`pad_cooperation_mgr`、
`pad_cooperation_v10`、`pad_cooperation_v20`、`pad_cooperation_state`、`trigger_pad_share`

### 投屏 / 镜像（9）

`lyra_cast_mgr`、`lyra_cast_channel_listener`、`lyra_cast_service_listener`、`lyra_controller_manager`、
`lyra_channel_mgr`、`lyra_service_listener`、`cast_preempt_mgr`、`mirror_pin_app_sync`、`pin_app_manager`

### 应用接力（Handoff，10）

`handoff_manager`、`handoff_handler`、`handoff_sdk_handler`、`lyra_handoff_handler`、
`lyra_handoff_wrapper`、`idm_mirror_handoff_handler`、`idm_wps_handoff_handler`、
`cross_device_mirror_handoff_handler`、`cross_device_wps_handoff_handler`、`url_handoff_handler`、
`wps_handoff_handler`

### 拖拽 / 文件（8）

`dragdrop_mgr`、`dragdrop_v20`、`dragdrop_downloader`、`dragdrop_file_transfer`、
`file_sender`、`file_recv_record`、`distributed_file_business_impl`、`data_sync_manager`

### 耳机（5）

`earphone_device_helper`、`earphone_device_info_mgr`、`earphone_info_business_mgr`、`earphone_info_handler`

### 相机 / 通话 / 协作（4）

`camera_cooperation_business_impl`、`camera_show`、`telephone_cooperation_business_impl`、`yyb_controller`（应用商店，**不做**）

### NFC（3）

`nfc_data`、`nfc_data_reader_writer`、`nfc_data_wrapper`

### 网络与连接策略（6）

`network_collaboration_manager`、`nc_ap_info_sync`、`nc_lyra_manager`、`nc_lyra_channel_listener`、
`nc_lyra_service_listener`、`nc_msg_manager`

### 连接状态机（8）

`bt_server_state`、`retry_connect_bt_state`、`retry_connect_wifi_state`、`switch_softap_state`、
`connect_preempt`、`single_connection_state_mgr`、`inter_connection_context`、`app_manager_business_mgr`

### 其他

`device_ring_business_vidm` / `_vlyra`（双底座响铃）、`relay_manager`、`share_search_manager`、
`update_business`、`ui_message_thread`、`hid_callosk`、`hid_report_mgr`、`office`、`monitor_utils`、
`persistent_service_manager` / `_listener` / `_channel_listener`、`lyra_dist_wrapper`、`lyra_wrapper`

> **双底座模式**：同一能力常有 `*_lyra` / `*_idm` 两套实现（Handoff、Cast、Ring、Channel）。
> Lyra 是新一代底座，IDM 是旧底座，`idm_lyra_compat.dll` 做兼容。这解释了 `ConcurrentSession`
> 里的 `FROM_IDM` / `FROM_LYRA` 常量。

## 2.7 屏幕共享消息协议（B）

`MiScreenShareBusiness/message/` 下的 31 个编译单元 = 消息路由表。

### 基础设施（3）

| 文件 | 职责 |
| --- | --- |
| `message_router.cpp` | 按消息类型分发 |
| `message_channel.cpp` | 传输通道抽象 |
| `message_channel_selector.cpp` | 多通道选择（BT / WLAN / SoftAP） |

### 消息处理器（28）＝ 消息类型清单

| 处理器 | 对应能力 | 方向 |
| --- | --- | --- |
| `handshake_message_handler` | 会话握手 | 双向 |
| `phone_info_message_handler` | 对端设备信息 | 双向 |
| `package_info_message_handler` | 应用包信息（接力用） | 手机 → PC |
| `screen_config_change_message_handler` | 分辨率/缩放变化 | 双向 |
| `screen_permission_message_handler` | 屏幕权限 | 双向 |
| `mirror_setting_status_handler` | 镜像设置态 | 双向 |
| `function_usable_handler` | 能力位协商 | 双向 |
| `broadcast_message_handler` | 广播消息 | 双向 |
| `browser_message_handler` | 浏览器（打开链接） | 手机 → PC |
| `clipboard_message_handler` | 剪贴板同步 | 双向 |
| `drag_message_handler` | 拖拽 | 双向 |
| `sub_screen_drag_drop_handler` | 副屏拖拽 | 双向 |
| `hid_report_message_handler` | HID 报文（键鼠） | 双向 |
| `inputstate_message_handler` | 输入法状态 | 手机 → PC |
| `mousepointChange_message_handler` | 鼠标位置 | 手机 → PC |
| `value_changed_message_handler` | 通用值变更 | 双向 |
| `simple_event_handler` | 简单事件（无载荷） | 双向 |
| `notification_message_handler` | 通知镜像 | 手机 → PC |
| `notification_interaction_message_handler` | 通知交互（点击/回复） | PC → 手机 |
| `relay_notification_handler` | 通知接力 | 双向 |
| `relay_application_handler` | 应用接力 | 双向 |
| `relay_recent_handler` | 最近应用 | 双向 |
| `request_app_screen_handler` | 请求应用画面 | PC → 手机 |
| `search_app_handler` | 搜索应用 | PC → 手机 |
| `office_message_handler` | Office 文档接力 | 双向 |
| `pad_share_message_handler` | 平板共享 | 双向 |
| `pad_coop_message_handler` | 平板协同 | 双向 |
| `nfc_touch_file_handler` | NFC 碰一碰传文件 | 手机 → PC |

### 命令与报文常量（B）

`strings.tsv` 里的控制命令（屏幕共享/协同会话内）：

```
Cmd_AppVersion              Cmd_BTConnectionStatus      Cmd_WifiConnectionStatus
Cmd_ConnectStatus           Cmd_ConnectionStatus        Cmd_LyraConnectFail
Cmd_LockedState             Cmd_ManuallyCreateMainScreen
Cmd_PrepareScreeen（原文拼写） Cmd_SetAppOpenSource        Cmd_SetIP
Cmd_UpdateMainAppInfo
```

二进制文件包与检索帧：

```
MSG_FILE_PACKET                    MSG_CLICKMSG_NEW_SCREENREPLY
MSG_ALERTPHONE_NET_STATEREQUEST_WAKE_UPSCREEN_LOCKSECURITY_WINDOWSSTORAGE_CAPACITY
```

> `MSG_ALERTPHONE_...` 是一条字符串里用 `_` 拼接了 7 个消息名（IDA 把连续的符号名粘在一起），
> 拆开是：`NET_STATEREQUEST`、`WAKE_UP`、`SCREEN_LOCK`、`SECURITY`、`WINDOWS`、`STORAGE`、`CAPACITY`。
> 这类拼接说明消息 ID 是**编译期枚举常量**，没有可读的传输层标识，只能靠抓包对号。

### Protobuf 消息（B）

`midata.wps.*` —— 与 WPS 协作（跨设备文档接力）相关：

```
midata.wps.PipeOnline              midata.wps.message
midata.wps.RequestDeviceList       midata.wps.ResponseDeviceList
midata.wps.ResponseDeviceChange    midata.wps.RequestSyncAction
midata.wps.ResponseSyncAction      midata.wps.ResponseStartTransfer
midata.wps.ResponseTransferProgress midata.wps.TrackEvent
```

字段枚举：`RequestSyncAction_ActionType`、`RequestSyncAction_BusinessType`、
`TrackEvent_EventType`、`TrackEvent_DataSource`、`ShareResponse_Result`、
`SetNameInfo_Result`、`RegisterDeviceResponse_Result`、`ShareStateChange_State`、`StateChange_State`。

管道协议常量（同域）：

```
PIPE_ONLINE  DEVICE_LIST  REQUEST_SYNC_ACTION  RESPONSE_DEVICE_CHANGE
RESPONSE_DEVICE_LIST  RESPONSE_START_TRANSFER  RESPONSE_SYNC_ACTION
RESPONSE_TRANSFER_PROGRESS  TRACK_EVENT
```

`midrop.sharedata.*` —— MiDrop 键鼠/命令数据：

```
midrop.proto
midrop.sharedata.MiDropShareDataInfo   midrop.sharedata.MouseData
midrop.sharedata.KeyboardData          midrop.sharedata.CmdData
```

### MiDrop 传输层（B）

`MiDropTransfer.dll` 只有 10 个导出，全部是 HTTP 服务器/客户端：

```cpp
http::start_server(port, ServerDelegate, bool)
http::stop_server(port) / stop_server()
http::start_client(ip, a, b, c, d, ClientDelegate)
http::cancel_task(taskId, deviceId, ushort)
http::cancel_client_task(taskId, deviceId)
http::set_sn_md5(md5)
duo_screen_http::start_server / stop_server / get_client / destroy_client
```

→ **MiDrop 文件传输是 HTTP（局域网直连）+ BLE 发现**，不是自定义二进制协议。
`midrop/` 模块下的 `ble_adv_watcher` / `ble_publisher` / `ble_work_time_mgr` 印证 BLE 广播发现。

## 2.8 底座能力（B/C）

| 库 | 导出数 | 能力 | 级别 |
| --- | ---: | --- | --- |
| `micontinuity_sdk.dll` | 22 606 | 互联 SDK（编解码/发现/传输） | B（仅符号） |
| `micont_rtm.dll` | 17 953 | Rtm 实时消息（Networking / Netbus / Channel / MessageCenter / Env） | B |
| `dist_hw_srv.dll` | 4 082 | 硬件服务（发现/广播/能力上报） | C |
| `lyra_dist_fs_service.dll` | 7 971 | Lyra 文件系统服务 | C |
| `lyra_dist_data_srv.dll` | 5 380 | Lyra 数据通道 | C |
| `dist_handoff_sys_sdk.dll` | 2 056 | 应用接力系统 SDK | B |
| `dist_hw_srv_sdk.dll` | 1 873 | 硬件服务 SDK | B |
| `dist_data_sdk.dll` | 1 837 | 数据同步 SDK | B |
| `dist_fs_svr_sdk.dll` | 1 215 | 文件服务 SDK | B |
| `idmsdk.dll` / `idmruntime.dll` | 787 / 288 | IDM 旧底座 | C |
| `miexpress.dll` | 1 013 | 极速互传 | C |
| `mtp.dll` | 859 | MTP 设备访问（手机文件树） | C |
| `dmsdk.dll` | 21 | 设备发现 `DMClient`（`Init`/`GetDeviceList`/`SendMessage`/`UpdateDeviceInfo`） | **A**（签名可读） |
| `libmirror.dll` | 34 | Miracast 镜像客户端（`GetMirrorClient(Ex)`/`getMirrorServerTime`） | **A** |
| `ConcurrentSession.dll` | 39 | 并发会话与抢占（`SessionType`/`SetCanPreemptOther`/`ReportPreemptResult`） | **A** |
| `MiSharedAuth.dll` | 18 | 设备互信（`generateBindData`/`getAuthTokenA/B`/`verifyBindData`/`getDeviceSAID`） | **A** |
| `MiDistributedAudio.dll` | 5 | 分布式音频（`DistributedAudioClient`） | **A** |
| `MiDistributedCamera.dll` | 20 | 分布式相机（`DistributedCamera`/`IMultiCameraManager`） | **A** |
| `MiDistributedFileServer.dll` | 1 | 分布式文件服务单例 | **A** |
| `MiMultiDeviceConnection.dll` | 26 | 多设备连接管道服务（`MultiDeviceConnPipeServer`） | B |
| `MiPlayCastSDK.dll` | 10 | 播放投屏 | B |

**第三方依赖**（不属能力面，列出来避免误读）：ffmpeg 家族（`avcodec`/`avformat`/`avutil`/`avfilter`/`avdevice`/`swscale`/`swresample`/`postproc`/`yuv`/`fdk-aac`）、
`SDL2`、`curl`/`curlpp`/`cares`/`ssleay32`/`libeay32`、`sqlite3_x64`、`DuiLib`（UI 框架）、
`dokan2`（虚拟盘）、`log4cplus`、`zlib1`、`libsodium`、`libssh2`、`qrencode`、`exiv2`、`D3DX9_43`。

### 设备互信链（A，`MiSharedAuth`）

```
generateTempPub()            生成临时公钥
getBindHATChallenge()        绑定挑战
generateBindDataA/B()        绑定数据（A/B 双通道）
setBindPub() / getBindPub()  对端公钥
verifyBindDataA()            校验绑定数据
getAuthTokenA/B()            会话令牌
checkAuthTokenA()            校验令牌
getDeviceBindStatus()        绑定状态
getDeviceSAID()              设备安全 id
```

这是「同一账号免确认直连」的密码学基础，也是 `smartshare.distributedFile.miTrust.*` 的实现底座。

## 2.9 缺口

| 缺口 | 影响 | 补法 |
| --- | --- | --- |
| **95 个二进制只有符号，没有伪代码** | `micontinuity_sdk`（22 606 导出）的实际协议无从确认 | 需要按种子（导出名 + 交叉引用）重跑 IDA，参考 [../hyperconnect/00-re-index.md](../hyperconnect/00-re-index.md) §0.4 的脚本 |
| Thrift 的 `buffer_bytes` / `max_connections` 具体数值未取到 | 影响连接池参数 | 在 `MiSmartShareHost.exe.pseudo.c` 里搜 `Creating Thrift pipe server` 的调用点 |
| 回调管道命名规则未确认（只说"短名"） | 实现回调服务端时需试名 | 抓 PC 管家运行期 `\\.\pipe\` 列表 |
| `smartshare.*` 的**参数 schema** 未提取 | 316 条只有方法名 | 从 `03-ida/*/pseudo.c` 里的 `InvokeJson` 调用点反推；或抓包 |
| 屏幕共享消息的**消息 ID 数值**未还原 | 无法直接实现二进制帧 | 需在 `MiScreenShareBusiness` 的 `message_router` 伪代码里读 switch 表（该模块 `funcs` 为 0，未反编译） |
| `MiScreenShare` 反编译为空（0 函数） | 镜像/协同的核心编解码缺失 | 同上，需重跑 |
| `MiSmartShareHost` 的函数级伪代码在 `_re` 而非 `E:\decompile\MiSmartShare` | 资料分散 | 已在 README §资料清单 中标注 |
| `yyb_controller` / `yyb_installer`（应用商店） | **按 `AGENTS.md` 不做** | 不需要 |
| `OneTrack` 埋点族（`CreateOneTrackBussiness`、`smartshare.onetrack.*`） | **按 `AGENTS.md` 不做** | 不需要 |
