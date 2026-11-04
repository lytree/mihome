# 5. 功能项实现清单（98 项主表）

> **历史副本（2026-10-31 口径）**：本册不再作为现行契约 / 资产入口；现行入口见 [../xiaomipcmanager/00-assets-index.md](../xiaomipcmanager/00-assets-index.md)。


[04](04-overlap-analysis.md) 的逐项判定结果转成一张可勾选的主表。每项标注**归属**与
**建议优先级**，用于排期与进度核对。

- 归属判定与证据见 [04-overlap-analysis.md](04-overlap-analysis.md)
- 可勾选版本：[05-feature-checklist.csv](05-feature-checklist.csv)（Excel / WPS 直接打开，
  末列「实现状态」留空待填）
- CSV 带 BOM，Excel 打开中文不乱码

## 5.1 优先级定义

| 级别 | 含义 | 判定规则 |
| --- | --- | --- |
| **P0** | 主干，缺了产品不成立 | 两侧**完全等价**的全部能力（14 项）+ 语义有差异但属主干的（18 项） |
| **P1** | 用户可感知的独占能力 | HC 特有的 6 项真产品能力 + PC 特有的 16 项用户可感知功能 |
| **P2** | 长尾与工程支撑 | HC 特有的合规/便利 11 项 + PC 特有的工程支撑 27 项 + 3 项长尾差异 |
| **P3** | 不做 | 按 `AGENTS.md` §1 排除的 3 项 |

> 优先级是**建议**，基于「功能对产品的必要性 + 依赖顺序」，不是官方排期。

## 5.2 分布总览

| 归属 | 项数 | P0 | P1 | P2 | P3 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 重叠·等价 | 14 | 14 | 0 | 0 | 0 |
| 重叠·有差异 | 21 | 18 | 0 | 3 | 0 |
| HC 特有 | 17 | 0 | 6 | 11 | 0 |
| PC 特有 | 43 | 0 | 16 | 27 | 0 |
| 不做 | 3 | 0 | 0 | 0 | 3 |
| **合计** | **98** | **32** | **22** | **41** | **3** |

### 按域 × 优先级

| 域 | P0 | P1 | P2 | P3 | 小计 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 设备与连接 | 7 | 2 | 5 | 0 | 14 |
| 文件互传 | 8 | 2 | 2 | 0 | 12 |
| 屏幕与桌面 | 4 | 6 | 9 | 0 | 19 |
| 应用接力 | 4 | 0 | 5 | 0 | 9 |
| 剪贴板与输入 | 1 | 4 | 0 | 0 | 5 |
| 外设与媒体 | 0 | 8 | 0 | 0 | 8 |
| 网络 | 3 | 0 | 3 | 0 | 6 |
| 账号与设置 | 3 | 0 | 5 | 0 | 8 |
| 运维与诊断 | 2 | 0 | 12 | 0 | 14 |
| 不做 | 0 | 0 | 0 | 3 | 3 |
| **合计** | **32** | **22** | **41** | **3** | **98** |

## 5.3 主表

### 设备与连接（14 项）

| 编号 | 功能项 | 归属 | 优先级 | HC 证据 | PC 证据 |
| --- | --- | --- | ---: | --- | --- |
| `F01` | **扫码 / 搜索添加设备** | 重叠·有差异 | **P0** | `ic.addDeviceQrStatusChanged`<br>`ic.cancelAddDeviceQr`<br>`ic.requestAddDeviceQr` | `ss.shareSearch.checkShortcut`<br>`ss.shareSearch.getShortcutKey`<br>`ss.shareSearch.init`<br>…共 5 条 |
| `F02` | **响铃找设备** | 重叠·等价 | **P0** | `ic.ringDevice`<br>`ic.ringStatusChanged`<br>`ic.stopRing` | `ss.deviceRing.clearDeviceRingingCapability`<br>`ss.deviceRing.deviceRingInitFinished`<br>`ss.deviceRing.event`<br>…共 5 条 |
| `F03` | **设备列表（全量）** | 重叠·等价 | **P0** | `ic.deviceListChanged`<br>`ic.listDevices` | `ss.deviceCenter.event.devicesChanged`<br>`ss.deviceCenter.getDeviceList` |
| `F04` | **连接 / 断开 / 取消连接** | 重叠·有差异 | **P0** | `ic.switchDevice` | `ss.connection.cancelConnect`<br>`ss.connection.connectDevice`<br>`ss.connection.disconnectDevice` |
| `F05` | **平台 / 宿主状态** | 重叠·有差异 | **P0** | `ic.getPlatformStatus`<br>`ic.hello`<br>`ic.ping` | `ss.debug.ping`<br>`ss.system.getPcModel` |
| `F06` | **切换当前设备** | 重叠·等价 | **P0** | `ic.switchDevice` | `ss.connection.switchDeviceInfo`<br>`ss.connection.switchDeviceList` |
| `F07` | **设备电量** | 重叠·有差异 | **P0** | `ic.listDevices` | `ss.deviceInfo.getDeviceBatteryLevel` |
| `F08` | **设备缓存快照** | HC 特有 | **P1** | `ic.cachedDeviceSnapshotChanged` | — |
| `F09` | **移除设备** | HC 特有 | **P1** | `ic.removeDevice` | — |
| `F10` | **设备固定 / 常用** | PC 特有 | **P2** | — | `ss.devicepin.clearLocalPinnedDevices`<br>`ss.devicepin.event.pinnedDevicesChanged`<br>`ss.devicepin.getPinnedDevices`<br>…共 4 条 |
| `F11` | **会话设备列表 / 已连接列表** | PC 特有 | **P2** | — | `ss.connection.cancelConnect`<br>`ss.connection.connectDevice`<br>`ss.connection.disconnectDevice`<br>…共 7 条 |
| `F12` | **打开对端应用 / 对端窗口** | PC 特有 | **P2** | — | `ss.appManager.openApp`<br>`ss.appManager.openAppInNewWindow`<br>`ss.deviceInfo.openActiveApp` |
| `F13` | **发现强度 / 后台发现控制** | PC 特有 | **P2** | — | `ss.midrop.getDeviceDiscoveryStatus`<br>`ss.midrop.switchDeviceDiscoveryStatus` |
| `F14` | **本机设备名** | PC 特有 | **P2** | — | `ss.midrop.getDeviceName`<br>`ss.midrop.setDeviceName` |

### 文件互传（12 项）

| 编号 | 功能项 | 归属 | 优先级 | HC 证据 | PC 证据 |
| --- | --- | --- | ---: | --- | --- |
| `F15` | **热点直连协商** | 重叠·有差异 | **P0** | `ic.respondToHotspotConfirm`<br>`ic.transferHotspotConfirmRequired`<br>`ic.transferHotspotConnectResult` | `ss.netcollab.getPendingConnect` |
| `F16` | **互传可用设备列表** | 重叠·有差异 | **P0** | `ic.fileTransferDeviceListChanged`<br>`ic.listFileTransferDevices` | `ss.midrop.getCachedDeviceList`<br>`ss.midrop.isDeviceSameAccount` |
| `F17` | **取消传输** | 重叠·等价 | **P0** | `ic.cancelFileTransfer`<br>`ic.cancelReceiveTransfer` | `ss.midrop.cancelAllTaskOfAllDevice`<br>`ss.midrop.cancelTask` |
| `F18` | **传输进度与状态** | 重叠·有差异 | **P0** | `ic.getFileTransferStatus`<br>`ic.transferProgress` | `ss.midrop.task.progress.get`<br>`ss.midrop.task.status.get` |
| `F19` | **接收 / 拒绝传输** | 重叠·等价 | **P0** | `ic.respondToTransfer`<br>`ic.transferArrived` | `ss.midrop.receiveTask`<br>`ss.midrop.rejectTask` |
| `F20` | **发起发送** | 重叠·等价 | **P0** | `ic.sendFileTransfer` | `ss.midrop.createSendTask`<br>`ss.midrop.createSendTaskFromMenu` |
| `F21` | **下载目录** | 重叠·等价 | **P0** | `ic.getFeatureSettings` | `ss.midrop.getDownloadFolder`<br>`ss.midrop.setDownloadFolder` |
| `F22` | **刷新互传发现** | 重叠·有差异 | **P0** | `ic.refreshFileTransferDiscovery` | `ss.midrop.switchDeviceDiscoveryStatus` |
| `F23` | **文件清单二次确认** | HC 特有 | **P1** | `ic.sendFileListConfirmed` | — |
| `F24` | **打开互传面板** | HC 特有 | **P1** | `ic.openFileTransfer` | — |
| `F25` | **传输后打开 / 定位文件** | PC 特有 | **P2** | — | `ss.midrop.downloadFileExplorer`<br>`ss.midrop.executeFile`<br>`ss.midrop.openMiracastExplorer` |
| `F26` | **传输记录** | 重叠·有差异 | **P2** | — | — |

### 屏幕与桌面（19 项）

| 编号 | 功能项 | 归属 | 优先级 | HC 证据 | PC 证据 |
| --- | --- | --- | ---: | --- | --- |
| `F27` | **妙享桌面状态** | 重叠·有差异 | **P0** | `ic.getSharedDesktopStatus`<br>`ic.sharedDesktopStatus` | `ss.desktop.getTitleState`<br>`ss.desktop.isDeviceScreenShare`<br>`ss.desktop.setTitleState` |
| `F28` | **妙享桌面打开 / 激活** | 重叠·等价 | **P0** | `ic.activateSharedDesktop`<br>`ic.openSharedDesktop` | `ss.desktop.init`<br>`ss.desktop.open` |
| `F29` | **妙享桌面断开** | 重叠·等价 | **P0** | `ic.disconnectSharedDesktop` | `ss.desktop.close`<br>`ss.desktop.closeEnterTaskbar` |
| `F30` | **返回键 / 导航指令** | 重叠·有差异 | **P0** | `ic.sendNavigationCommand` | `ss.desktop.checkShortcut` |
| `F31` | **鼠标触发平板共享** | PC 特有 | **P1** | — | `ss.padshare.mouseTrigger`<br>`ss.padshare.mouseTrigger.addDevice`<br>`ss.padshare.mouseTrigger.confirmShare`<br>…共 8 条 |
| `F32` | **拖拽传文件（V10/V20）** | PC 特有 | **P1** | — | `ss.padshare.dragdrop.cancelV10`<br>`ss.padshare.dragdrop.cancelV20`<br>`ss.padshare.dragdrop.isUsingV10`<br>…共 4 条 |
| `F33` | **平板共享** | PC 特有 | **P1** | — | `ss.padshare.event.share.takeOverResult`<br>`ss.padshare.share`<br>`ss.padshare.share.deviceChange`<br>…共 9 条 |
| `F34` | **平板协同** | PC 特有 | **P1** | — | `ss.padshare.coop.castExit`<br>`ss.padshare.coop.deviceChange`<br>`ss.padshare.coop.displayChange`<br>…共 15 条 |
| `F35` | **投屏接收（Miracast）** | PC 特有 | **P1** | — | `ss.miracast.cancel`<br>`ss.miracast.event`<br>`ss.miracast.event.startswitchmode`<br>…共 12 条 |
| `F36` | **屏幕扩展（副屏侧栏）**（**2026-11-04 移出范围**：依赖 UMDF/IddCx 驱动，存在电脑崩溃风险，暂不考虑；仅存证据） | HC 特有 | ~~P1~~ | `ic.subScreenLoadingChanged`<br>`ic.updateScreenExtensionSidebarPosition` | — |
| `F37` | **连接时窗口行为** | PC 特有 | **P2** | — | `ss.desktop.getCloseWindowForConnecting`<br>`ss.desktop.setActivelyClose`<br>`ss.desktop.setCloseWindowForConnecting` |
| `F38` | **系统显示设置** | PC 特有 | **P2** | — | `ss.system.display.getSettings`<br>`ss.system.display.setResolution`<br>`ss.system.display.setScale`<br>…共 4 条 |
| `F39` | **桌面快捷键** | PC 特有 | **P2** | — | `ss.desktop.checkShortcut`<br>`ss.desktop.getShortcutKey`<br>`ss.desktop.resetClipboardShortcuts`<br>…共 5 条 |
| `F40` | **任务栏行为** | PC 特有 | **P2** | — | `ss.desktop.clearTaskbar`<br>`ss.desktop.getTaskbarSwitch`<br>`ss.desktop.setTaskbarSwitch`<br>…共 4 条 |
| `F41` | **桌面通道 WLAN 偏好** | PC 特有 | **P2** | — | `ss.desktop.getCanSupportWlan`<br>`ss.desktop.isSupportWlan`<br>`ss.desktop.setCanSupportWlan` |
| `F42` | **对端机型 / 底座判定** | PC 特有 | **P2** | — | `ss.desktop.getPeerDeviceModel`<br>`ss.desktop.isLyraDevice` |
| `F43` | **平板扩展状态**（**2026-11-04 移出范围**，仅存证据） | HC 特有 | ~~P2~~ | `ic.padExtensionStatusChanged` | — |
| `F44` | **并发会话检查** | PC 特有 | **P2** | — | `ss.desktop.checkConcurrent` |
| `F45` | **桌面窗口焦点** | HC 特有 | **P2** | `ic.getSharedDesktopFocus` | — |

### 应用接力（9 项）

| 编号 | 功能项 | 归属 | 优先级 | HC 证据 | PC 证据 |
| --- | --- | --- | ---: | --- | --- |
| `F46` | **打开接力应用** | 重叠·等价 | **P0** | `ic.openRecentApp` | `ss.handoff.openRelayApp`<br>`ss.handoff.openSubMirror` |
| `F47` | **最近应用** | 重叠·等价 | **P0** | `ic.getRecentApps`<br>`ic.recentAppsChanged` | `ss.handoff.openRelayApp` |
| `F48` | **断开接力** | 重叠·有差异 | **P0** | `ic.disconnectRecentApp` | `ss.handoff.tryCloseTaskbarApp` |
| `F49` | **可接力校验** | 重叠·等价 | **P0** | `ic.checkAppIsValid` | `ss.handoff.isAppMirrorExist` |
| `F50` | **对端应用下载** | PC 特有 | **P2** | — | `ss.handoff.cancelDownloadApp`<br>`ss.handoff.downloadApp`<br>`ss.handoff.pauseDownloadApp`<br>…共 4 条 |
| `F51` | **接力初始化 / 高级连接结果** | PC 特有 | **P2** | — | `ss.handoff.init`<br>`ss.handoff.sendAdvancedConnectionResult` |
| `F52` | **WPS 文档接力** | 重叠·有差异 | **P2** | — | `ss.handoff.isWpsProcessing`<br>`ss.handoff.openWps` |
| `F53` | **接力开关** | PC 特有 | **P2** | — | `ss.handoff.getSwitch`<br>`ss.handoff.setSwitch` |
| `F54` | **接力任务栏提示** | PC 特有 | **P2** | — | `ss.handoff.taskbarMsg` |

### 剪贴板与输入（5 项）

| 编号 | 功能项 | 归属 | 优先级 | HC 证据 | PC 证据 |
| --- | --- | --- | ---: | --- | --- |
| `F55` | **剪贴板开关（设置项）** | 重叠·有差异 | **P0** | `ic.getFeatureSettings`<br>`ic.setFeatureSetting` | `ss.relayBox.clipboardSync.getSwitch`<br>`ss.relayBox.clipboardSync.setSwitch` |
| `F56` | **跨设备剪贴板同步** | PC 特有 | **P1** | — | `ss.relayBox.clipboardSync.cancelPaste`<br>`ss.relayBox.clipboardSync.channelError`<br>`ss.relayBox.clipboardSync.checkShortcut`<br>…共 24 条 |
| `F57` | **通知镜像** | PC 特有 | **P1** | — | `ss.appSetting.getShowNotification`<br>`ss.appSetting.setShowNotification` |
| `F58` | **本机系统通知** | HC 特有 | **P1** | `ic.notify.close`<br>`ic.notify.progress`<br>`ic.notify.show` | — |
| `F59` | **键鼠共享** | PC 特有 | **P1** | — | — |

### 外设与媒体（8 项）

| 编号 | 功能项 | 归属 | 优先级 | HC 证据 | PC 证据 |
| --- | --- | --- | ---: | --- | --- |
| `F60` | **分布式文件 / 远程文件管理** | PC 特有 | **P1** | — | `ss.distributedFile.distFile.toastResponse`<br>`ss.distributedFile.event`<br>`ss.distributedFile.miTrust.cancelAuthentication`<br>…共 6 条 |
| `F61` | **低电量提醒** | PC 特有 | **P1** | — | `ss.lowPowerNotification.disconnectChannel`<br>`ss.lowPowerNotification.event`<br>`ss.lowPowerNotification.powerSavingMode` |
| `F62` | **通话协作** | PC 特有 | **P1** | — | `ss.telephoneCooperation.answer`<br>`ss.telephoneCooperation.callInfo`<br>`ss.telephoneCooperation.callState`<br>…共 13 条 |
| `F63` | **耳机连接管理** | PC 特有 | **P1** | — | `ss.earphone.devices.clearAllPods`<br>`ss.earphone.devices.connect`<br>`ss.earphone.devices.connectAutoFlow`<br>…共 19 条 |
| `F64` | **分布式相机** | PC 特有 | **P1** | — | `ss.cameraCooperation.deviceChange`<br>`ss.cameraCooperation.event`<br>`ss.cameraCooperation.getCameraList`<br>…共 5 条 |
| `F65` | **耳机模式（降噪/通透/关闭）** | PC 特有 | **P1** | — | `ss.earphone.info.setCloseMode`<br>`ss.earphone.info.setReduceNoiseMode`<br>`ss.earphone.info.setTransMode` |
| `F66` | **NFC 碰一碰传文件** | PC 特有 | **P1** | — | `ss.nfcShare.activeWindow`<br>`ss.nfcShare.cancelTouchFiles`<br>`ss.nfcShare.event`<br>…共 7 条 |
| `F67` | **分布式音频** | PC 特有 | **P1** | — | `ss.audioShare.init` |

### 网络（6 项）

| 编号 | 功能项 | 归属 | 优先级 | HC 证据 | PC 证据 |
| --- | --- | --- | ---: | --- | --- |
| `F68` | **自动连热点** | 重叠·有差异 | **P0** | `ic.enableHotspotAutoConnect`<br>`ic.getHotspotAutoConnectEligibility`<br>`ic.hotspotAutoConnected` | `ss.netcollab.getAutoConnectCar`<br>`ss.netcollab.setAutoConnectCar` |
| `F69` | **热点连接 / 断开** | 重叠·等价 | **P0** | `ic.disconnectHotspot`<br>`ic.hotspotPhaseChanged`<br>`ic.requestHotspot` | `ss.netcollab.connect`<br>`ss.netcollab.connectWithMode`<br>`ss.netcollab.disconnect` |
| `F70` | **专用网络 / 防火墙状态** | 重叠·有差异 | **P0** | `ic.getPrivateNetworkStatus` | `ss.firewall.repair`<br>`ss.hwRadio.getState`<br>`ss.hwRadio.repair` |
| `F71` | **协同时间戳 / 初始化** | PC 特有 | **P2** | — | `ss.netcollab.init`<br>`ss.netcollab.setLastNetCollabTime`<br>`ss.netcollab.setManualNetDisconnTime` |
| `F72` | **定位权限** | HC 特有 | **P2** | `ic.getLocationAuthorizationStatus`<br>`ic.requestLocationPermission` | — |
| `F73` | **网络状态** | HC 特有 | **P2** | `ic.getNetworkStatus`<br>`ic.networkChanged` | — |

### 账号与设置（8 项）

| 编号 | 功能项 | 归属 | 优先级 | HC 证据 | PC 证据 |
| --- | --- | --- | ---: | --- | --- |
| `F74` | **功能设置读写** | 重叠·有差异 | **P0** | `ic.getFeatureSettings`<br>`ic.setFeatureSetting`<br>`ic.settingsChanged` | `ss.featureSettings.getAll`<br>`ss.featureSettings.getEarphoneQuickConnectEntryVisibility`<br>`ss.featureSettings.getFeature`<br>…共 7 条 |
| `F75` | **登录 / 登出** | 重叠·有差异 | **P0** | `ic.login`<br>`ic.logout`<br>`ic.syncAccount` | `ss.miAccount.login`<br>`ss.miAccount.logout`<br>`ss.miAccount.openWebsite` |
| `F76` | **登录状态** | 重叠·等价 | **P0** | `ic.accountChanged`<br>`ic.getAccountStatus` | `ss.miAccount.event`<br>`ss.miAccount.getLoginStatus` |
| `F77` | **省电模式** | PC 特有 | **P2** | — | `ss.power.event.powerSaveModeChanged`<br>`ss.power.setBatteryPowerSaveMode`<br>`ss.power.setPowerSaveMode` |
| `F78` | **托盘控制** | PC 特有 | **P2** | — | `ss.trayControl.event`<br>`ss.trayControl.init`<br>`ss.trayControl.uninit`<br>…共 4 条 |
| `F79` | **应用设置（远程文件管理）** | PC 特有 | **P2** | — | `ss.appSetting.getRemoteFileManagement`<br>`ss.appSetting.setRemoteFileManagement` |
| `F80` | **隐私授权** | HC 特有 | **P2** | `ic.acceptPrivacyConsent`<br>`ic.withdrawPrivacyConsent` | — |
| `F81` | **权限缺失提示** | HC 特有 | **P2** | `ic.permissionRequired` | — |

### 运维与诊断（14 项）

| 编号 | 功能项 | 归属 | 优先级 | HC 证据 | PC 证据 |
| --- | --- | --- | ---: | --- | --- |
| `F82` | **更新检查** | 重叠·有差异 | **P0** | `ic.checkUpdate`<br>`ic.updateStatusChanged` | `ss.update.checkUpdateInfo`<br>`ss.update.event`<br>`ss.update.getAutoDownloadEnabled`<br>…共 7 条 |
| `F83` | **环境检测 / 服务修复** | 重叠·有差异 | **P0** | `ic.checkEnv`<br>`ic.nativeError` | `ss.firewall.repair`<br>`ss.serviceChecker.event`<br>`ss.serviceChecker.ignoreRepairService`<br>…共 4 条 |
| `F84` | **调试接口** | PC 特有 | **P2** | `ic.click`<br>`ic.notifyAction` | `ss.debug.emitTestEvent`<br>`ss.debug.event.message`<br>`ss.debug.log`<br>…共 4 条 |
| `F85` | **系统级操作（关机/机型/降级）** | PC 特有 | **P2** | — | `ss.system.disableMiContRuntime`<br>`ss.system.getPcModel`<br>`ss.system.shutdown`<br>…共 4 条 |
| `F86` | **模块生命周期** | PC 特有 | **P2** | `system.handshake` | `ss.lifecycle.init`<br>`ss.lifecycle.initLog`<br>`ss.lifecycle.uninit` |
| `F87` | **窗口/主标签可见性** | PC 特有 | **P2** | — | `ss.common.event`<br>`ss.common.mainTabChange`<br>`ss.common.windowVisibilityChange` |
| `F88` | **事件通配订阅前缀** | PC 特有 | **P2** | — | `ss.audioShare.event`<br>`ss.desktop.event`<br>`ss.deviceInfo.event`<br>…共 11 条 |
| `F89` | **连接 / 服务在线态** | 重叠·有差异 | **P2** | `continuity.event.service_presence`<br>`ic.connectionChanged` | `ss.callback.list` |
| `F90` | **远端屏幕访问授权** | HC 特有 | **P2** | `system.getRemoteScreenAccessStatus`<br>`system.remoteScreenAccessDisabled` | — |
| `F91` | **回调注册** | PC 特有 | **P2** | — | `ss.callback.list`<br>`ss.callback.register`<br>`ss.callback.unregister` |
| `F92` | **摄像头扩展注册** | HC 特有 | **P2** | `system.registerCameraExtension` | — |
| `F93` | **MiTalk 设备 id** | HC 特有 | **P2** | `continuity.setMitalkId` | — |
| `F94` | **打开原生面板** | HC 特有 | **P2** | `ic.openNativePanel` | — |
| `F95` | **反馈提交** | HC 特有 | **P2** | `ic.submitFeedback` | — |

### 不做（3 项）

| 编号 | 功能项 | 归属 | 优先级 | HC 证据 | PC 证据 |
| --- | --- | --- | ---: | --- | --- |
| `F96` | **埋点** | 不做 | **P3** | `ic.analytics.deviceAction`<br>`ic.analytics.mirrorConnectFail`<br>`ic.analytics.mirrorConnectSuccess`<br>…共 5 条 | `ss.onetrack.getTrackManager`<br>`ss.onetrack.setEnableTrack`<br>`ss.onetrack.trackEvent` |
| `F97` | **埋点参数** | 不做 | **P3** | — | `ss.desktop.setTrackParameter` |
| `F98` | **应用商店** | 不做 | **P3** | — | — |

## 5.4 用法

1. **排期**：P0 全做完 = 可用的互联主干（设备 + 互传 + 桌面 + 接力 + 热点 + 账号）；
   P1 补完 = 对齐 HC 的产品完整度；P2 补完 = 对齐电脑管家。
2. **进度核对**：CSV 末列「实现状态」填 `TODO / WIP / DONE / SKIP`，
   与 `MiHome.Interconnect` 的方法面逐项对照。
3. **争议项**：`P3` 三项收到对应方法/事件时返回 `FEATURE_NOT_SUPPORTED` 或静默丢弃。

## 5.5 注意

- **P0 里 3 项带风险**：`F` 编号见下表，都是"两边语义有差异、必须适配"的主干项。
  直接照 HC 语义实现会在 PC 后关上表现不正确。

| 编号 | 功能项 | 风险 |
| --- | --- | --- |
| `F01` | 扫码 / 搜索添加设备 | PC 无五态时序，UI 需自行合成 |
| `F04` | 连接 / 断开 / 取消连接 | HC 折叠进 `switchDevice`，做不出「只断开不切换」 |
| `F18` | 传输进度与状态 | HC 推 / PC 拉，网关必须统一成推 |
