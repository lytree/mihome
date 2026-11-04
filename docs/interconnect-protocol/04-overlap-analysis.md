# 4. 功能项对比：重叠与特有

> **历史副本（2026-10-31 口径）**：本册不再作为现行契约 / 资产入口；现行入口见 [../xiaomipcmanager/00-assets-index.md](../xiaomipcmanager/00-assets-index.md)。


本册把两栈的方法/事件归一到**功能项**，逐项判定归属，回答「哪些功能是两边都有的、哪些只有一边有」。

与 [03-feature-matrix.md](03-feature-matrix.md) 的区别：`03` 是**按域的能力对照**（回答"这个域谁更强"），
本册是**按功能项的归属判定**（回答"这个功能属于谁、能不能互相替代"），可统计、可核对。

## 4.1 口径与校验

### 参与比对的两侧证据

| 侧 | 可比对的条目 | 数量 | 说明 |
| --- | --- | ---: | --- |
| **HC** | `interconnect.*` 契约方法 | 53 | 50 个 `xe` 表方法 + 3 个表外方法（`listFileTransferDevices` / `click` / `notifyAction`） |
| | 事件 | 31 | `events.ts` 的 `_t` 表 |
| | 非 `interconnect` 前缀契约 | 6 | `system.*` 4 条 + `continuity.*` 2 条 |
| **PC** | `smartshare.*` 方法级条目 | 265 | 316 条字面量剔除 20 个命名空间前缀与 31 个事件前缀 |
| | 事件 | 31 | `*.event` 及其子项 |

### 归一化规则

1. **一个功能项 = 一个用户或调用方可独立感知的能力单元**，允许一对多（`interconnect.sendFileTransfer` ↔ `ss.midrop.createSendTask` + `createSendTaskFromMenu`）。
2. 同一方法服务多个功能项的（如 `getFeatureSettings` 既管下载目录又管剪贴板开关），在两个功能项里各出现一次，不做去重。
3. 判定只看**能力语义**，不看实现方式。PC 的"键鼠共享"没有 RPC 方法、只在消息层，仍算 PC 有该功能。
4. 关系四分类：

| 标记 | 含义 | 实现含义 |
| --- | --- | --- |
| `same` | 完全等价 | 可互换，任选一侧 |
| `partial` | 两边都有，但粒度/方向/语义有差 | 需要一个适配层，不能直接对拷 |
| `hc` | 仅 HC 有 | 只能走 HC 后端 |
| `pc` | 仅 PC 有 | 只能走 PC 后端（或不做） |

### 覆盖校验

映射表用脚本构建并双向校验（`build_overlap.py`）：

```
HC 条目未归位：0
PC 方法未归位：0
PC 事件未归位：0
```

98 个功能项把两侧证据**全部消费**，没有"漏掉的协议条目"，也没有"凭空捏造的功能"。

## 4.2 总账

| 类别 | 功能项 | 占比 | 说明 |
| --- | ---: | ---: | --- |
| 重叠 · 完全等价 | 14 | 14% | 语义一致，可直接互换 |
| 重叠 · 语义有差异 | 21 | 21% | 都有，但要适配 |
| **重叠小计** | **35** | **36%** | |
| HC 特有 | 17 | 17% | 只能走 HC |
| PC 特有 | 43 | 44% | 只能走 PC |
| 不做 | 3 | 3% | 两侧都有或 PC 有，但按 `AGENTS.md` 不做 |
| **合计** | **98** | **100%** | |

### 两个更硬的口径：方法级重叠率

功能项计数会把"一个功能挂 5 个方法"压成 1，掩盖真实差距。按方法算：

| 侧 | 方法总数 | 在 PC 侧有对等实现 | 重叠率 |
| --- | ---: | ---: | ---: |
| HC | 53 | 39 | **74%** |
| PC | 265 | 76 | **29%** |

**这就是两栈关系的一句话总结：HC 是 PC 能力的精简子集（74% 的方法有 PC 对等），
PC 只有 29% 的方法能在 HC 找到对等——因为它把 15 个域的能力全都透出来了。**

HC 真正独有的方法只有 14 个：

- `interconnect.acceptPrivacyConsent`
- `interconnect.click`
- `interconnect.getLocationAuthorizationStatus`
- `interconnect.getNetworkStatus`
- `interconnect.getSharedDesktopFocus`
- `interconnect.notifyAction`
- `interconnect.openFileTransfer`
- `interconnect.openNativePanel`
- `interconnect.removeDevice`
- `interconnect.requestLocationPermission`
- `interconnect.sendFileListConfirmed`
- `interconnect.submitFeedback`
- `interconnect.updateScreenExtensionSidebarPosition`
- `interconnect.withdrawPrivacyConsent`

> 其中 `click` / `notifyAction` 是内部/通知回调，`getNetworkStatus` 与定位权限两族在 PC 侧
> 有等价能力但没有 RPC 面（靠全局网络监听），所以"HC 独有"要打折扣看。

## 4.3 按域分布

| 域 | 完全等价 | 语义有差异 | HC 特有 | PC 特有 | 不做 | 合计 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 设备与连接 | 3 | 4 | 2 | 5 | 0 | 14 |
| 文件互传 | 4 | 5 | 2 | 1 | 0 | 12 |
| 屏幕与桌面 | 2 | 2 | 3 | 12 | 0 | 19 |
| 应用接力 | 3 | 2 | 0 | 4 | 0 | 9 |
| 剪贴板与输入 | 0 | 1 | 1 | 3 | 0 | 5 |
| 外设与媒体 | 0 | 0 | 0 | 8 | 0 | 8 |
| 网络 | 1 | 2 | 2 | 1 | 0 | 6 |
| 账号与设置 | 1 | 2 | 2 | 3 | 0 | 8 |
| 运维与诊断 | 0 | 3 | 5 | 6 | 0 | 14 |
| 不做 | 0 | 0 | 0 | 0 | 3 | 3 |
| **合计** | **14** | **21** | **17** | **43** | **3** | **98** |

读法：

- **外设与媒体**（8 项）100% PC 特有，HC 在编译期整块裁掉，连降级入口都没有；
- **屏幕与桌面**（19 项）PC 特有 12 项，是两栈差距最大的域；
- **文件互传**（12 项）重叠 9 项、HC 特有 2 项，是**两栈能力最接近**的域；
- **运维与诊断**（13 项）语义差异集中（3 项 partial），因为两栈对"诊断"的定义不同（HC 只检测，PC 能修）。

## 4.4 重叠功能（35 项）

### 4.4.1 完全等价（14）

| 功能项 | HC 侧 | PC 侧 | 差异说明 |
| --- | --- | --- | --- |
| **设备列表（全量）** | `ic.deviceListChanged`、`ic.listDevices` | `ss.deviceCenter.event.devicesChanged`、`ss.deviceCenter.getDeviceList` | PC 的 deviceCenter 是设备中心全量（含离线与能力位）；HC 单份列表，能力位内嵌 |
| **切换当前设备** | `ic.switchDevice` | `ss.connection.switchDeviceInfo`、`ss.connection.switchDeviceList` | PC 分「切单台」与「切列表」两个方法 |
| **响铃找设备** | `ic.ringDevice`、`ic.ringStatusChanged`、`ic.stopRing` | `ss.deviceRing.clearDeviceRingingCapability`、`ss.deviceRing.deviceRingInitFinished`、`ss.deviceRing.event`、`ss.deviceRing.startRingingDevice`、`ss.deviceRing.stopRingingDevice` | PC 多 clearDeviceRingingCapability（清响铃能力位）；底层有 vidm/vlyra 双实现 |
| **发起发送** | `ic.sendFileTransfer` | `ss.midrop.createSendTask`、`ss.midrop.createSendTaskFromMenu` | PC 区分程序调用与右键菜单调用（后者带选中上下文） |
| **接收 / 拒绝传输** | `ic.respondToTransfer`、`ic.transferArrived` | `ss.midrop.receiveTask`、`ss.midrop.rejectTask` | PC 用两方法表达接受/拒绝；HC 用一个方法 + accept 布尔 |
| **取消传输** | `ic.cancelFileTransfer`、`ic.cancelReceiveTransfer` | `ss.midrop.cancelAllTaskOfAllDevice`、`ss.midrop.cancelTask` | PC 多「全部设备全部任务取消」 |
| **下载目录** | `ic.getFeatureSettings` | `ss.midrop.getDownloadFolder`、`ss.midrop.setDownloadFolder` | HC 走设置项 fileTransferSaveDirectory，无专用方法 |
| **妙享桌面打开 / 激活** | `ic.activateSharedDesktop`、`ic.openSharedDesktop` | `ss.desktop.init`、`ss.desktop.open` | HC 区分首次打开与激活已有窗口，PC 不分 |
| **妙享桌面断开** | `ic.disconnectSharedDesktop` | `ss.desktop.close`、`ss.desktop.closeEnterTaskbar` | PC 多「关闭并收进任务栏」 |
| **最近应用** | `ic.getRecentApps`、`ic.recentAppsChanged` | `ss.handoff.openRelayApp` | HC 有列表查询；PC 直接按目标打开 |
| **打开接力应用** | `ic.openRecentApp` | `ss.handoff.openRelayApp`、`ss.handoff.openSubMirror` | PC 多「子镜像」模式 |
| **可接力校验** | `ic.checkAppIsValid` | `ss.handoff.isAppMirrorExist` | 语义一致：判断目标应用能否接力 |
| **热点连接 / 断开** | `ic.disconnectHotspot`、`ic.hotspotPhaseChanged`、`ic.requestHotspot` | `ss.netcollab.connect`、`ss.netcollab.connectWithMode`、`ss.netcollab.disconnect` | HC 有阶段事件；PC 有「连接模式」参数（connectWithMode） |
| **登录状态** | `ic.accountChanged`、`ic.getAccountStatus` | `ss.miAccount.event`、`ss.miAccount.getLoginStatus` | PC 无登录态变化事件推送 |

### 4.4.2 语义有差异（21）

| 功能项 | HC 侧 | PC 侧 | 差异说明 |
| --- | --- | --- | --- |
| **设备电量** | `ic.listDevices` | `ss.deviceInfo.getDeviceBatteryLevel` | HC 只有设备对象里的字段，无独立查询；PC 可单查 |
| **连接 / 断开 / 取消连接** | `ic.switchDevice` | `ss.connection.cancelConnect`、`ss.connection.connectDevice`、`ss.connection.disconnectDevice` | PC 有独立连接生命周期与取消；HC 把连接折叠进 switchDevice |
| **扫码 / 搜索添加设备** | `ic.addDeviceQrStatusChanged`、`ic.cancelAddDeviceQr`、`ic.requestAddDeviceQr` | `ss.shareSearch.checkShortcut`、`ss.shareSearch.getShortcutKey`、`ss.shareSearch.init`、`ss.shareSearch.open`、`ss.shareSearch.updateShortcutKey` | HC 有五态事件时序可直接驱动 UI；PC 只有「打开搜索窗」+ 快捷键，时序靠 UI 自轮询 |
| **平台 / 宿主状态** | `ic.getPlatformStatus`、`ic.hello`、`ic.ping` | `ss.debug.ping`、`ss.system.getPcModel` | HC 有正式的状态查询与心跳方法；PC 只有调试探针 + 机型 |
| **互传可用设备列表** | `ic.fileTransferDeviceListChanged`、`ic.listFileTransferDevices` | `ss.midrop.getCachedDeviceList`、`ss.midrop.isDeviceSameAccount` | HC 把「互传设备」与「已连接设备」拆成两套列表；PC 只有缓存列表 + 同账号判断 |
| **刷新互传发现** | `ic.refreshFileTransferDiscovery` | `ss.midrop.switchDeviceDiscoveryStatus` | HC 该方法实测返回 -32601（空壳），实际靠事件推送 |
| **传输进度与状态** | `ic.getFileTransferStatus`、`ic.transferProgress` | `ss.midrop.task.progress.get`、`ss.midrop.task.status.get` | HC 推（事件）；PC 拉（轮询）。网关侧需把 PC 的拉转成推 |
| **热点直连协商** | `ic.respondToHotspotConfirm`、`ic.transferHotspotConfirmRequired`、`ic.transferHotspotConnectResult` | `ss.netcollab.getPendingConnect` | HC 有完整协商时序（请求→确认→结果）；PC 只能查挂起连接 |
| **传输记录** | — | — | 两侧都在各自本地持久化（HC 渲染层 fileRecords:* 21 条 IPC + SQLite；PC 有 file_recv_record + DB 模块），无 RPC 面 |
| **妙享桌面状态** | `ic.getSharedDesktopStatus`、`ic.sharedDesktopStatus` | `ss.desktop.getTitleState`、`ss.desktop.isDeviceScreenShare`、`ss.desktop.setTitleState` | HC 是完整状态机（含 failed/rejected 归类）；PC 只有布尔与标题态 |
| **返回键 / 导航指令** | `ic.sendNavigationCommand` | `ss.desktop.checkShortcut` | HC 是显式方法；PC 走快捷键模拟 |
| **断开接力** | `ic.disconnectRecentApp` | `ss.handoff.tryCloseTaskbarApp` | 语义相近，PC 偏任务栏收口 |
| **WPS 文档接力** | — | `ss.handoff.isWpsProcessing`、`ss.handoff.openWps` | PC 有 RPC 方法；HC 只在消息层有 office_message_handler，无 RPC 面 |
| **剪贴板开关（设置项）** | `ic.getFeatureSettings`、`ic.setFeatureSetting` | `ss.relayBox.clipboardSync.getSwitch`、`ss.relayBox.clipboardSync.setSwitch` | HC 只有 crossDeviceClipboardEnabled 一个键；PC 有开关+托盘图标+快捷键三组设置 |
| **自动连热点** | `ic.enableHotspotAutoConnect`、`ic.getHotspotAutoConnectEligibility`、`ic.hotspotAutoConnected` | `ss.netcollab.getAutoConnectCar`、`ss.netcollab.setAutoConnectCar` | **语义不同**：HC 是通用自动连；PC 是「车载自动连」。应作为两个设置项 |
| **专用网络 / 防火墙状态** | `ic.getPrivateNetworkStatus` | `ss.firewall.repair`、`ss.hwRadio.getState`、`ss.hwRadio.repair` | HC 只查；PC 可修（firewall.repair / hwRadio.repair） |
| **登录 / 登出** | `ic.login`、`ic.logout`、`ic.syncAccount` | `ss.miAccount.login`、`ss.miAccount.logout`、`ss.miAccount.openWebsite` | HC 拉起完整登录窗（渲染层另有 16 条 account:nativeLogin:* IPC，含扫码/短信）；PC 只开网页 |
| **功能设置读写** | `ic.getFeatureSettings`、`ic.setFeatureSetting`、`ic.settingsChanged` | `ss.featureSettings.getAll`、`ss.featureSettings.getEarphoneQuickConnectEntryVisibility`、`ss.featureSettings.getFeature`、`ss.featureSettings.getGlobal`、`ss.featureSettings.getSetting` 等 7 条 | HC 实测 5 项；PC 支持 4 个粒度（getAll/getGlobal/getFeature/getSetting） |
| **环境检测 / 服务修复** | `ic.checkEnv`、`ic.nativeError` | `ss.firewall.repair`、`ss.serviceChecker.event`、`ss.serviceChecker.ignoreRepairService`、`ss.serviceChecker.repairService` | HC 只检测（含 nativeError 事件透传）；PC 能修 |
| **更新检查** | `ic.checkUpdate`、`ic.updateStatusChanged` | `ss.update.checkUpdateInfo`、`ss.update.event`、`ss.update.getAutoDownloadEnabled`、`ss.update.getIgnoreUpdate`、`ss.update.installPackege` 等 7 条 | HC 单方法 + 进度事件；PC 把检查/请求/安装拆成三方法 |
| **连接 / 服务在线态** | `continuity.event.service_presence`、`ic.connectionChanged` | `ss.callback.list` | HC 有连接态与服务存在性两条事件；PC 只能查已注册回调列表 |

### 4.4.3 重叠部分的实现结论

1. **可互换的只有 14 项**，集中在"设备目录 / 互传主干 / 桌面开关 / 接力打开 / 热点连接 / 登录态"。
   这 14 项可以按后端可用性自由路由，不需要适配层。

2. **21 项必须走适配**，且分三类：

| 差异类型 | 项数 | 代表 | 适配做法 |
| --- | ---: | --- | --- |
| 粒度差异（PC 拆得更细） | 9 | 连接生命周期、扫码时序、桌面状态、剪贴板设置、专用网络、登录/登出、功能设置、环境修复、更新 | 网关侧提供粗粒度门面，细粒度方法直通 |
| 方向差异（推 vs 拉） | 1 | 传输进度 | PC 后端内置轮询，转成事件推送 |
| 语义不同（名字像但不是一回事） | 3 | 自动连热点（通用 vs 车载）、断开接力（RPC vs 任务栏）、返回键（方法 vs 快捷键模拟） | **作为两个独立能力**，键名分开，不做互相映射 |
| 能力缺失（一侧只有壳/只到某一层） | 7 | 电量、平台状态、互传设备列表、刷新发现、WPS 接力、在线态 | HC 优先；HC 缺的由 PC 补，反之标 `Unsupported` |
| 仅本地持久化 | 1 | 传输记录 | 各自实现，不进协议层 |

3. **三个必须钉死的语义问题**（写错会导致功能错乱）：

   - 「**屏幕扩展**」HC = 副屏窗口侧栏位置（`updateScreenExtensionSidebarPosition`，属 HC 特有）；
     PC = 协同模式的显示器位置（`setMonitorPosition`，属平板协同）。**同名不同物**，不能互映。
   - 「**自动连热点**」HC = 通用自动连（有资格判定 + 成功事件）；
     PC = 车载自动连（`getAutoConnectCar`）。**应作为两个设置项**。
   - 「**连接设备**」HC 折叠进 `switchDevice`（切走即断开）；PC 有独立的
     `connectDevice` / `cancelConnect` / `disconnectDevice`。HC 后端做不出"只断开不切换"，
     网关层必须把该能力标注为降级，不能假装支持。

## 4.5 HC 特有（17 项）

| 功能项 | 证据 | 说明 |
| --- | --- | --- |
| **移除设备** | `ic.removeDevice` | PC 无对等 RPC；只有 devicepin 的清收藏，移除动作在 UI 连接层 |
| **设备缓存快照** | `ic.cachedDeviceSnapshotChanged` | HC 独有：冷启动立即渲染，PC 无对等事件 |
| **文件清单二次确认** | `ic.sendFileListConfirmed` | HC 独有：大文件清单先确认再传（方法与事件同名，双向语义） |
| **打开互传面板** | `ic.openFileTransfer` | HC 独有：拉起自身 UI 面板 |
| **桌面窗口焦点** | `ic.getSharedDesktopFocus` | HC 独有 |
| **屏幕扩展（副屏侧栏）**（**2026-11-04 移出范围**，仅存证据） | `ic.subScreenLoadingChanged`、`ic.updateScreenExtensionSidebarPosition` | HC 独有。注意与 PC 的 setMonitorPosition 不是同一能力，不要互相映射 |
| **平板扩展状态**（**2026-11-04 移出范围**，仅存证据） | `ic.padExtensionStatusChanged` | HC 只有状态事件，无控制方法；控制能力在 PC 的 `padshare.share.*`，现只服务键鼠共享 |
| **本机系统通知** | `ic.notify.close`、`ic.notify.progress`、`ic.notify.show` | HC 独有：把通知当作协议事件下发，由宿主/渲染层渲染 |
| **网络状态** | `ic.getNetworkStatus`、`ic.networkChanged` | HC 独有查询与事件；PC 无对等方法 |
| **定位权限** | `ic.getLocationAuthorizationStatus`、`ic.requestLocationPermission` | HC 独有（Win 的 WLAN 扫描需定位权限） |
| **隐私授权** | `ic.acceptPrivacyConsent`、`ic.withdrawPrivacyConsent` | HC 独有（合规） |
| **权限缺失提示** | `ic.permissionRequired` | HC 独有事件 |
| **反馈提交** | `ic.submitFeedback` | HC 独有 |
| **打开原生面板** | `ic.openNativePanel` | HC 独有：把 computer-manager 的面板拉起来 |
| **摄像头扩展注册** | `system.registerCameraExtension` | HC 独有（虚拟摄像头） |
| **远端屏幕访问授权** | `system.getRemoteScreenAccessStatus`、`system.remoteScreenAccessDisabled` | HC 独有 |
| **MiTalk 设备 id** | `continuity.setMitalkId` | HC 独有（A2A 侧） |

**判定**：这 17 项里，只有 **5 项**是**真正的产品能力**（移除设备、设备缓存快照、文件清单二次确认、打开互传面板、通知事件化）；
屏幕扩展 2 项已于 2026-11-04 移出范围（驱动层崩溃风险，暂不考虑，仅留证据）；
其余 10 项是**合规/平台适配**（隐私授权、定位权限、权限提示、远端屏幕授权、摄像头扩展）
或**宿主自身便利**（反馈、打开原生面板、网络状态、桌面焦点、平板扩展状态、MiTalk id）。

实现上：真正的产品能力必须实现；合规项按对等法规要求实现；宿主便利项可以不做，用本地能力替代
（如网络状态直接用 `NetworkInformation`，不必问宿主）。

## 4.6 PC 特有（43 项）

| 功能项 | 证据 | 说明 |
| --- | --- | --- |
| **会话设备列表 / 已连接列表** | `ss.connection.cancelConnect`、`ss.connection.connectDevice`、`ss.connection.disconnectDevice`、`ss.connection.event`、`ss.connection.getDeviceList` 等 7 条 | PC 把「设备中心」与「可连接会话」分成两份列表，HC 只有一份 |
| **设备固定 / 常用** | `ss.devicepin.clearLocalPinnedDevices`、`ss.devicepin.event.pinnedDevicesChanged`、`ss.devicepin.getPinnedDevices`、`ss.devicepin.setDevicePinned` | HC 无此概念，常用设备由渲染层本地偏好承载 |
| **打开对端应用 / 对端窗口** | `ss.appManager.openApp`、`ss.appManager.openAppInNewWindow`、`ss.deviceInfo.openActiveApp` | PC 独有 |
| **发现强度 / 后台发现控制** | `ss.midrop.getDeviceDiscoveryStatus`、`ss.midrop.switchDeviceDiscoveryStatus` | PC 显式控制；HC 由宿主自行决定，另受窗口可见性影响（原生导出 WindowVisibilityChange） |
| **本机设备名** | `ss.midrop.getDeviceName`、`ss.midrop.setDeviceName` | PC 可读写互传广播名；原生另有 SetMiSmartShareDeviceName |
| **传输后打开 / 定位文件** | `ss.midrop.downloadFileExplorer`、`ss.midrop.executeFile`、`ss.midrop.openMiracastExplorer` | PC 独有 |
| **任务栏行为** | `ss.desktop.clearTaskbar`、`ss.desktop.getTaskbarSwitch`、`ss.desktop.setTaskbarSwitch`、`ss.desktop.showEnterTaskbar` | PC 独有，粒度更细 |
| **并发会话检查** | `ss.desktop.checkConcurrent` | PC 有显式方法；HC 在 openSharedDesktop 内部处理 |
| **对端机型 / 底座判定** | `ss.desktop.getPeerDeviceModel`、`ss.desktop.isLyraDevice` | PC 独有：判断走 Lyra 还是 IDM 通道 |
| **桌面通道 WLAN 偏好** | `ss.desktop.getCanSupportWlan`、`ss.desktop.isSupportWlan`、`ss.desktop.setCanSupportWlan` | PC 独有 |
| **连接时窗口行为** | `ss.desktop.getCloseWindowForConnecting`、`ss.desktop.setActivelyClose`、`ss.desktop.setCloseWindowForConnecting` | PC 独有 |
| **桌面快捷键** | `ss.desktop.checkShortcut`、`ss.desktop.getShortcutKey`、`ss.desktop.resetClipboardShortcuts`、`ss.desktop.resetShortcuts`、`ss.desktop.updateShortcutKey` | PC 独有（含清空剪贴板快捷键） |
| **投屏接收（Miracast）** | `ss.miracast.cancel`、`ss.miracast.event`、`ss.miracast.event.startswitchmode`、`ss.miracast.getWindowList`、`ss.miracast.inputVerifyCode` 等 12 条 | PC 独有。底层 libmirror.dll（GetMirrorClient / getMirrorServerTime） |
| **平板共享** | `ss.padshare.event.share.takeOverResult`、`ss.padshare.share`、`ss.padshare.share.deviceChange`、`ss.padshare.share.exit`、`ss.padshare.share.getMonitorPosition` 等 9 条 | PC 独有 |
| **平板协同** | `ss.padshare.coop.castExit`、`ss.padshare.coop.deviceChange`、`ss.padshare.coop.displayChange`、`ss.padshare.coop.dropToPad`、`ss.padshare.coop.getAudioSource` 等 15 条 | PC 独有。V10/V20 两代协议（pad_cooperation_v10/v20） |
| **鼠标触发平板共享** | `ss.padshare.mouseTrigger`、`ss.padshare.mouseTrigger.addDevice`、`ss.padshare.mouseTrigger.confirmShare`、`ss.padshare.mouseTrigger.getSettings`、`ss.padshare.mouseTrigger.lostDevice` 等 8 条 | PC 独有 |
| **拖拽传文件（V10/V20）** | `ss.padshare.dragdrop.cancelV10`、`ss.padshare.dragdrop.cancelV20`、`ss.padshare.dragdrop.isUsingV10`、`ss.padshare.dragdrop.isUsingV20` | PC 独有。原生 dragdrop_v20 + HandleDropToPadRequest |
| **系统显示设置** | `ss.system.display.getSettings`、`ss.system.display.setResolution`、`ss.system.display.setScale`、`ss.system.openDisplaySettings` | PC 独有（协同模式改分辨率/缩放） |
| **对端应用下载** | `ss.handoff.cancelDownloadApp`、`ss.handoff.downloadApp`、`ss.handoff.pauseDownloadApp`、`ss.handoff.resumeDownloadApp` | PC 独有 |
| **接力任务栏提示** | `ss.handoff.taskbarMsg` | PC 独有 |
| **接力开关** | `ss.handoff.getSwitch`、`ss.handoff.setSwitch` | PC 独有独立开关；HC 跟随 settingsChanged |
| **接力初始化 / 高级连接结果** | `ss.handoff.init`、`ss.handoff.sendAdvancedConnectionResult` | PC 独有 |
| **跨设备剪贴板同步** | `ss.relayBox.clipboardSync.cancelPaste`、`ss.relayBox.clipboardSync.channelError`、`ss.relayBox.clipboardSync.checkShortcut`、`ss.relayBox.clipboardSync.conflictToastTip`、`ss.relayBox.clipboardSync.dataSyncNotify` 等 24 条 | PC 独有完整实现（21 方法 + clipboard_sync/ 9 个 .cpp）；HC 只有开关设置项 |
| **键鼠共享** | — | PC 独有，但**无 RPC 方法**——只在消息层（hid_report / mousepointChange handler） |
| **通知镜像** | `ss.appSetting.getShowNotification`、`ss.appSetting.setShowNotification` | PC 独有。消息层有 notification_message_handler / notification_interaction_message_handler |
| **耳机连接管理** | `ss.earphone.devices.clearAllPods`、`ss.earphone.devices.connect`、`ss.earphone.devices.connectAutoFlow`、`ss.earphone.devices.disableMiPods`、`ss.earphone.devices.disconnect` 等 19 条 | PC 独有 |
| **耳机模式（降噪/通透/关闭）** | `ss.earphone.info.setCloseMode`、`ss.earphone.info.setReduceNoiseMode`、`ss.earphone.info.setTransMode` | PC 独有 |
| **通话协作** | `ss.telephoneCooperation.answer`、`ss.telephoneCooperation.callInfo`、`ss.telephoneCooperation.callState`、`ss.telephoneCooperation.event`、`ss.telephoneCooperation.hangup` 等 13 条 | PC 独有 |
| **NFC 碰一碰传文件** | `ss.nfcShare.activeWindow`、`ss.nfcShare.cancelTouchFiles`、`ss.nfcShare.event`、`ss.nfcShare.getTouchMonitorEnabled`、`ss.nfcShare.ignoreUsage` 等 7 条 | PC 独有 |
| **分布式相机** | `ss.cameraCooperation.deviceChange`、`ss.cameraCooperation.event`、`ss.cameraCooperation.getCameraList`、`ss.cameraCooperation.init`、`ss.cameraCooperation.selectCombinedCamera` | PC 独有。MiDistributedCamera.dll + IMultiCameraManager |
| **分布式音频** | `ss.audioShare.init` | PC 独有。MiDistributedAudio.dll |
| **分布式文件 / 远程文件管理** | `ss.distributedFile.distFile.toastResponse`、`ss.distributedFile.event`、`ss.distributedFile.miTrust.cancelAuthentication`、`ss.distributedFile.miTrust.startAccessAuthentication`、`ss.distributedFile.server.enable` 等 6 条 | PC 独有。MiDistributedFileServer + SambaServer.exe + dokan2 |
| **低电量提醒** | `ss.lowPowerNotification.disconnectChannel`、`ss.lowPowerNotification.event`、`ss.lowPowerNotification.powerSavingMode` | PC 独有 |
| **协同时间戳 / 初始化** | `ss.netcollab.init`、`ss.netcollab.setLastNetCollabTime`、`ss.netcollab.setManualNetDisconnTime` | PC 独有（抑制频繁弹窗） |
| **应用设置（远程文件管理）** | `ss.appSetting.getRemoteFileManagement`、`ss.appSetting.setRemoteFileManagement` | PC 独有；通知开关另见「通知镜像」 |
| **托盘控制** | `ss.trayControl.event`、`ss.trayControl.init`、`ss.trayControl.uninit`、`ss.trayControl.updateTheme` | PC 独有 RPC；HC 的托盘由 Electron 自管，不走协议 |
| **省电模式** | `ss.power.event.powerSaveModeChanged`、`ss.power.setBatteryPowerSaveMode`、`ss.power.setPowerSaveMode` | PC 独有（原生另有 SetPowerSaveMode） |
| **模块生命周期** | `ss.lifecycle.init`、`ss.lifecycle.initLog`、`ss.lifecycle.uninit` | HC 用握手代替；PC 有显式 init/initLog/uninit |
| **回调注册** | `ss.callback.list`、`ss.callback.register`、`ss.callback.unregister` | PC 版是 Thrift 层的显式注册；HC 的订阅由连接隐式携带 |
| **系统级操作（关机/机型/降级）** | `ss.system.disableMiContRuntime`、`ss.system.getPcModel`、`ss.system.shutdown`、`ss.system.windowVisibilityChange` | PC 独有。shutdown 建议不做（超出产品边界） |
| **窗口/主标签可见性** | `ss.common.event`、`ss.common.mainTabChange`、`ss.common.windowVisibilityChange` | PC 独有 |
| **事件通配订阅前缀** | `ss.audioShare.event`、`ss.desktop.event`、`ss.deviceInfo.event`、`ss.earphone.event`、`ss.handoff.event` 等 11 条 | PC 的订阅模型：注册时提交前缀通配串，宿主按前缀分发。HC 用 `*` / `prefix.*` 运行时匹配 |
| **调试接口** | `ss.debug.emitTestEvent`、`ss.debug.event.message`、`ss.debug.log`、`ss.debug.ping` | 调试/自测用，生产不接 |

**结构**：这 43 项可再分两层——

| 层 | 项数 | 内容 | 实现含义 |
| --- | ---: | --- | --- |
| **用户可感知的功能** | 16 | 跨设备剪贴板、键鼠共享、通知镜像、耳机连接、耳机模式、通话协作、NFC、分布式相机、分布式音频、分布式文件、低电量提醒、平板共享、平板协同、拖拽、投屏、鼠标触发 | 要"PC 管家级"完整度就必须实现，HC 无法替代 |
| **工程性支撑** | 27 | 会话列表、设备固定、对端应用、发现强度、设备名、传输后打开、任务栏、并发检查、底座判定、WLAN 偏好、窗口行为、快捷键、显示设置、应用下载、接力提示/开关/初始化、协同时间戳、应用设置、托盘、省电、生命周期、回调注册、系统级操作、窗口可见性、事件前缀、调试 | 其中约 10 项是网关必须接的（会话列表、回调注册、生命周期、事件前缀、托盘、省电等），其余按需 |

> 「事件通配订阅前缀」与「回调注册」严格说**不是功能，是机制**：PC 注册回调时提交
> `smartshare.midrop.event` 这类前缀串，宿主按前缀分发；HC 用 `*` / `prefix.*` 运行时匹配。
> 两者要归一化成同一套订阅语义，否则事件会丢。统计功能覆盖面时这两项应从 43 里扣除。

## 4.7 明确不做（3 项）

#### 两侧都有，但按产品边界不做（1）

| 功能项 | HC 侧 | PC 侧 | 差异说明 |
| --- | --- | --- | --- |
| **埋点** | `ic.analytics.deviceAction`、`ic.analytics.mirrorConnectFail`、`ic.analytics.mirrorConnectSuccess`、`ic.analytics.transferConnectResult`、`ic.analytics.transferResult` | `ss.onetrack.getTrackManager`、`ss.onetrack.setEnableTrack`、`ss.onetrack.trackEvent` | 两侧都有，按 AGENTS.md §1 不做 |

#### 仅 PC 有，且不做（2）

| 功能项 | 证据 | 说明 |
| --- | --- | --- |
| **应用商店** | — | PC 独有（yyb_controller/yyb_installer），与两条产品线无关，不做 |
| **埋点参数** | `ss.desktop.setTrackParameter` | 埋点相关，不做 |

依据：[../../AGENTS.md](../../AGENTS.md) §1「不属于两条产品线一律不实现」。
这些条目在文档里留档，实现侧收到对应方法/事件时直接返回 `FEATURE_NOT_SUPPORTED` 或静默丢弃。

## 4.8 结论

### 三句话

1. **重叠只有 35 项（36%），其中真正可互换的只有 14 项。**
   所谓"两套协议语义同构"只在**信封层**成立（`{id, method, params}` 三件套 + JSON-RPC 2.0，
   见 [../micontinuity/README.md](../micontinuity/README.md)），功能面并不同构——
   同名同域的 21 项里，粒度、方向、语义各有偏差。
2. **PC 是全集（43 项独占），HC 是精简子集 + 一层更干净的契约。**
   HC 砍掉的是外设/媒体/平板/剪贴板五大块，换来的是 50 个方法的整齐契约和完整的状态事件。
3. **功能覆盖的瓶颈在 PC 侧**：HC 后端最多覆盖主干；要完整度就必须接 PC 的 Thrift 栈，
   而 PC 侧的参数 schema 尚未还原（见 [02](02-smartshare-native.md) §2.9），这是当前最大风险。

### 落地建议（按目标选路径）

可做项 = 98 − 3 个不做项 = **95** 项。
其中 HC 侧自身有证据的是 **51** 项（重叠 35 + HC 特有 17 − 埋点 1）。

| 目标 | 路径 | 可覆盖 | 代价 |
| --- | --- | ---: | --- |
| 快速可用（MVP） | 只接 HC | **51 / 95** | 无 Thrift 负担；剪贴板、平板、投屏、键鼠、耳机、通话、NFC、相机全无 |
| 主流完整 | 双后端，HC 优先 | **约 87 / 95** | 需 Thrift 编解码 + 事件归一化；PC 侧 27 项工程支撑里约 10 项必须做 |
| 管家级完整 | 双后端，按域严格路由 | **95 / 95** | 还需补 PC 参数 schema 与屏幕共享二进制协议（当前缺口） |

「主流完整」跳过的 8 项是：调试、系统级操作（关机/降级）、窗口可见性、事件前缀与回调注册
（内部机制，不进 UI 面）、底座判定、WLAN 通道偏好、窗口连接行为、协同时间戳。

### 待补证据

| 缺口 | 影响的功能项 | 补法 |
| --- | --- | --- |
| `smartshare.*` 参数 schema 未还原 | PC 特有 43 项中的全部 | 从伪代码里读 `InvokeJson` 调用点，或运行期抓包 |
| 屏幕共享二进制消息 ID 未还原 | 键鼠共享、通知镜像、拖拽 | `MiScreenShareBusiness` 未反编译（0 函数），需重跑 IDA |
| HC 事件载荷字段未系统化 | 重叠 21 项里的状态类 | 抓包或读渲染层消费代码 |
