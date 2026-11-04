# 附录 A：`smartshare.*` 全量清单（316 条）

> **历史副本（2026-10-31 口径）**：本册不再作为现行契约 / 资产入口；现行入口见 [../xiaomipcmanager/00-assets-index.md](../xiaomipcmanager/00-assets-index.md)。


由 `MiSmartShareHost` 字符串表去重生成，脚本产出、不作手工修改。

| 类型 | 含义 | 条数 |
| --- | --- | ---: |
| `m` | 可调用的方法级条目 | 265 |
| `ev` | 事件（`*.event` 及其子项） | 31 |
| `ns` | 命名空间前缀（通配订阅用） | 20 |

域按条目数降序。

---

## `smartshare.padshare`（37）

| 类型 | 完整名 |
| --- | --- |
| `m` | `smartshare.padshare.coop.castExit` |
| `m` | `smartshare.padshare.coop.deviceChange` |
| `m` | `smartshare.padshare.coop.displayChange` |
| `m` | `smartshare.padshare.coop.dropToPad` |
| `m` | `smartshare.padshare.coop.getAudioSource` |
| `m` | `smartshare.padshare.coop.getCurMode` |
| `m` | `smartshare.padshare.coop.getDockerStatus` |
| `m` | `smartshare.padshare.coop.getPadResolution` |
| `m` | `smartshare.padshare.coop.screenLocked` |
| `m` | `smartshare.padshare.coop.setAudioSource` |
| `m` | `smartshare.padshare.coop.setDockerStatus` |
| `m` | `smartshare.padshare.coop.setMonitorPosition` |
| `m` | `smartshare.padshare.coop.setPadResolution` |
| `m` | `smartshare.padshare.coop.takeOver` |
| `m` | `smartshare.padshare.dragdrop.cancelV10` |
| `m` | `smartshare.padshare.dragdrop.cancelV20` |
| `m` | `smartshare.padshare.dragdrop.isUsingV10` |
| `m` | `smartshare.padshare.dragdrop.isUsingV20` |
| `ev` | `smartshare.padshare.event` |
| `ev` | `smartshare.padshare.event.coop.takeOverResult` |
| `ev` | `smartshare.padshare.event.share.takeOverResult` |
| `m` | `smartshare.padshare.mouseTrigger` |
| `m` | `smartshare.padshare.mouseTrigger.addDevice` |
| `m` | `smartshare.padshare.mouseTrigger.confirmShare` |
| `m` | `smartshare.padshare.mouseTrigger.getSettings` |
| `m` | `smartshare.padshare.mouseTrigger.lostDevice` |
| `m` | `smartshare.padshare.mouseTrigger.padShareStatus` |
| `m` | `smartshare.padshare.mouseTrigger.setSettings` |
| `m` | `smartshare.padshare.mouseTrigger.triggerWindowStatus` |
| `m` | `smartshare.padshare.share` |
| `m` | `smartshare.padshare.share.deviceChange` |
| `m` | `smartshare.padshare.share.exit` |
| `m` | `smartshare.padshare.share.getMonitorPosition` |
| `m` | `smartshare.padshare.share.isRunning` |
| `m` | `smartshare.padshare.share.setMonitorPosition` |
| `m` | `smartshare.padshare.share.start` |
| `m` | `smartshare.padshare.share.takeOver` |

## `smartshare.desktop`（28）

| 类型 | 完整名 |
| --- | --- |
| `ns` | `smartshare.desktop` |
| `m` | `smartshare.desktop.checkConcurrent` |
| `m` | `smartshare.desktop.checkShortcut` |
| `m` | `smartshare.desktop.clearTaskbar` |
| `m` | `smartshare.desktop.close` |
| `m` | `smartshare.desktop.closeEnterTaskbar` |
| `ev` | `smartshare.desktop.event` |
| `m` | `smartshare.desktop.getCanSupportWlan` |
| `m` | `smartshare.desktop.getCloseWindowForConnecting` |
| `m` | `smartshare.desktop.getPeerDeviceModel` |
| `m` | `smartshare.desktop.getShortcutKey` |
| `m` | `smartshare.desktop.getTaskbarSwitch` |
| `m` | `smartshare.desktop.getTitleState` |
| `m` | `smartshare.desktop.init` |
| `m` | `smartshare.desktop.isDeviceScreenShare` |
| `m` | `smartshare.desktop.isLyraDevice` |
| `m` | `smartshare.desktop.isSupportWlan` |
| `m` | `smartshare.desktop.open` |
| `m` | `smartshare.desktop.resetClipboardShortcuts` |
| `m` | `smartshare.desktop.resetShortcuts` |
| `m` | `smartshare.desktop.setActivelyClose` |
| `m` | `smartshare.desktop.setCanSupportWlan` |
| `m` | `smartshare.desktop.setCloseWindowForConnecting` |
| `m` | `smartshare.desktop.setTaskbarSwitch` |
| `m` | `smartshare.desktop.setTitleState` |
| `m` | `smartshare.desktop.setTrackParameter` |
| `m` | `smartshare.desktop.showEnterTaskbar` |
| `m` | `smartshare.desktop.updateShortcutKey` |

## `smartshare.relayBox`（27）

| 类型 | 完整名 |
| --- | --- |
| `ns` | `smartshare.relayBox` |
| `m` | `smartshare.relayBox.clipboardSync.cancelPaste` |
| `m` | `smartshare.relayBox.clipboardSync.channelError` |
| `m` | `smartshare.relayBox.clipboardSync.checkShortcut` |
| `m` | `smartshare.relayBox.clipboardSync.conflictToastTip` |
| `m` | `smartshare.relayBox.clipboardSync.dataSyncNotify` |
| `m` | `smartshare.relayBox.clipboardSync.deleteListItem` |
| `m` | `smartshare.relayBox.clipboardSync.disableTip` |
| `m` | `smartshare.relayBox.clipboardSync.getShortcutKey` |
| `m` | `smartshare.relayBox.clipboardSync.getSwitch` |
| `m` | `smartshare.relayBox.clipboardSync.getTrayIconVisible` |
| `m` | `smartshare.relayBox.clipboardSync.openRemoteUrl` |
| `m` | `smartshare.relayBox.clipboardSync.setClipboardData` |
| `m` | `smartshare.relayBox.clipboardSync.setSwitch` |
| `m` | `smartshare.relayBox.clipboardSync.setTrayIconVisible` |
| `m` | `smartshare.relayBox.clipboardSync.showClipboardList` |
| `m` | `smartshare.relayBox.clipboardSync.startCopy` |
| `m` | `smartshare.relayBox.clipboardSync.startPaste` |
| `m` | `smartshare.relayBox.clipboardSync.stopReceiveFile` |
| `m` | `smartshare.relayBox.clipboardSync.syncProgress` |
| `m` | `smartshare.relayBox.clipboardSync.updateShortcutKey` |
| `m` | `smartshare.relayBox.clipboardSync.updateTransferProgress` |
| `m` | `smartshare.relayBox.disableClipBoardMsg` |
| `ev` | `smartshare.relayBox.event` |
| `ev` | `smartshare.relayBox.event.clipboardSync.switchChanged` |
| `m` | `smartshare.relayBox.openSmartClipBoard` |
| `m` | `smartshare.relayBox.openUrl` |

## `smartshare.earphone`（24）

| 类型 | 完整名 |
| --- | --- |
| `ns` | `smartshare.earphone` |
| `m` | `smartshare.earphone.devices.clearAllPods` |
| `m` | `smartshare.earphone.devices.connect` |
| `m` | `smartshare.earphone.devices.connectAutoFlow` |
| `m` | `smartshare.earphone.devices.disableMiPods` |
| `m` | `smartshare.earphone.devices.disconnect` |
| `m` | `smartshare.earphone.devices.disconnectRemote` |
| `m` | `smartshare.earphone.devices.enableAutoFlow` |
| `m` | `smartshare.earphone.devices.enableMiPods` |
| `m` | `smartshare.earphone.devices.enableTws` |
| `m` | `smartshare.earphone.devices.getCurAnim` |
| `m` | `smartshare.earphone.devices.getSupport` |
| `m` | `smartshare.earphone.devices.getTwsSwitch` |
| `m` | `smartshare.earphone.devices.isEnableAutoFlow` |
| `m` | `smartshare.earphone.devices.isShowTip2TwsOn` |
| `m` | `smartshare.earphone.devices.isSupportAutoFlowPod` |
| `m` | `smartshare.earphone.devices.reconnect` |
| `m` | `smartshare.earphone.devices.reloadAllPods` |
| `m` | `smartshare.earphone.devices.retry` |
| `m` | `smartshare.earphone.devices.unpair` |
| `ev` | `smartshare.earphone.event` |
| `m` | `smartshare.earphone.info.setCloseMode` |
| `m` | `smartshare.earphone.info.setReduceNoiseMode` |
| `m` | `smartshare.earphone.info.setTransMode` |

## `smartshare.midrop`（21）

| 类型 | 完整名 |
| --- | --- |
| `ns` | `smartshare.midrop` |
| `m` | `smartshare.midrop.cancelAllTaskOfAllDevice` |
| `m` | `smartshare.midrop.cancelTask` |
| `m` | `smartshare.midrop.createSendTask` |
| `m` | `smartshare.midrop.createSendTaskFromMenu` |
| `m` | `smartshare.midrop.downloadFileExplorer` |
| `ev` | `smartshare.midrop.event` |
| `m` | `smartshare.midrop.executeFile` |
| `m` | `smartshare.midrop.getCachedDeviceList` |
| `m` | `smartshare.midrop.getDeviceDiscoveryStatus` |
| `m` | `smartshare.midrop.getDeviceName` |
| `m` | `smartshare.midrop.getDownloadFolder` |
| `m` | `smartshare.midrop.isDeviceSameAccount` |
| `m` | `smartshare.midrop.openMiracastExplorer` |
| `m` | `smartshare.midrop.receiveTask` |
| `m` | `smartshare.midrop.rejectTask` |
| `m` | `smartshare.midrop.setDeviceName` |
| `m` | `smartshare.midrop.setDownloadFolder` |
| `m` | `smartshare.midrop.switchDeviceDiscoveryStatus` |
| `m` | `smartshare.midrop.task.progress.get` |
| `m` | `smartshare.midrop.task.status.get` |

## `smartshare.handoff`（17）

| 类型 | 完整名 |
| --- | --- |
| `ns` | `smartshare.handoff` |
| `m` | `smartshare.handoff.cancelDownloadApp` |
| `m` | `smartshare.handoff.downloadApp` |
| `ev` | `smartshare.handoff.event` |
| `m` | `smartshare.handoff.getSwitch` |
| `m` | `smartshare.handoff.init` |
| `m` | `smartshare.handoff.isAppMirrorExist` |
| `m` | `smartshare.handoff.isWpsProcessing` |
| `m` | `smartshare.handoff.openRelayApp` |
| `m` | `smartshare.handoff.openSubMirror` |
| `m` | `smartshare.handoff.openWps` |
| `m` | `smartshare.handoff.pauseDownloadApp` |
| `m` | `smartshare.handoff.resumeDownloadApp` |
| `m` | `smartshare.handoff.sendAdvancedConnectionResult` |
| `m` | `smartshare.handoff.setSwitch` |
| `m` | `smartshare.handoff.taskbarMsg` |
| `m` | `smartshare.handoff.tryCloseTaskbarApp` |

## `smartshare.telephoneCooperation`（14）

| 类型 | 完整名 |
| --- | --- |
| `ns` | `smartshare.telephoneCooperation` |
| `m` | `smartshare.telephoneCooperation.answer` |
| `m` | `smartshare.telephoneCooperation.callInfo` |
| `m` | `smartshare.telephoneCooperation.callState` |
| `ev` | `smartshare.telephoneCooperation.event` |
| `m` | `smartshare.telephoneCooperation.hangup` |
| `m` | `smartshare.telephoneCooperation.init` |
| `m` | `smartshare.telephoneCooperation.reject` |
| `m` | `smartshare.telephoneCooperation.release` |
| `m` | `smartshare.telephoneCooperation.releaseReply` |
| `m` | `smartshare.telephoneCooperation.ring` |
| `m` | `smartshare.telephoneCooperation.silence` |
| `m` | `smartshare.telephoneCooperation.transfer` |
| `m` | `smartshare.telephoneCooperation.uninit` |

## `smartshare.miracast`（13）

| 类型 | 完整名 |
| --- | --- |
| `ns` | `smartshare.miracast` |
| `m` | `smartshare.miracast.cancel` |
| `ev` | `smartshare.miracast.event` |
| `ev` | `smartshare.miracast.event.startswitchmode` |
| `m` | `smartshare.miracast.getWindowList` |
| `m` | `smartshare.miracast.inputVerifyCode` |
| `m` | `smartshare.miracast.resolveMiDropProcessing` |
| `m` | `smartshare.miracast.start` |
| `m` | `smartshare.miracast.stop` |
| `m` | `smartshare.miracast.switchMode` |
| `m` | `smartshare.miracast.updateDriver` |
| `m` | `smartshare.miracast.verifyCodeTimeout` |
| `m` | `smartshare.miracast.windowVisibilityChange` |

## `smartshare.netcollab`（11）

| 类型 | 完整名 |
| --- | --- |
| `ns` | `smartshare.netcollab` |
| `m` | `smartshare.netcollab.connect` |
| `m` | `smartshare.netcollab.connectWithMode` |
| `m` | `smartshare.netcollab.disconnect` |
| `ev` | `smartshare.netcollab.event` |
| `m` | `smartshare.netcollab.getAutoConnectCar` |
| `m` | `smartshare.netcollab.getPendingConnect` |
| `m` | `smartshare.netcollab.init` |
| `m` | `smartshare.netcollab.setAutoConnectCar` |
| `m` | `smartshare.netcollab.setLastNetCollabTime` |
| `m` | `smartshare.netcollab.setManualNetDisconnTime` |

## `smartshare.connection`（8）

| 类型 | 完整名 |
| --- | --- |
| `ns` | `smartshare.connection` |
| `m` | `smartshare.connection.cancelConnect` |
| `m` | `smartshare.connection.connectDevice` |
| `m` | `smartshare.connection.disconnectDevice` |
| `ev` | `smartshare.connection.event` |
| `m` | `smartshare.connection.getDeviceList` |
| `m` | `smartshare.connection.switchDeviceInfo` |
| `m` | `smartshare.connection.switchDeviceList` |

## `smartshare.nfcShare`（8）

| 类型 | 完整名 |
| --- | --- |
| `ns` | `smartshare.nfcShare` |
| `m` | `smartshare.nfcShare.activeWindow` |
| `m` | `smartshare.nfcShare.cancelTouchFiles` |
| `ev` | `smartshare.nfcShare.event` |
| `m` | `smartshare.nfcShare.getTouchMonitorEnabled` |
| `m` | `smartshare.nfcShare.ignoreUsage` |
| `m` | `smartshare.nfcShare.receiveTouchFiles` |
| `m` | `smartshare.nfcShare.rejectTouchFiles` |

## `smartshare.system`（8）

| 类型 | 完整名 |
| --- | --- |
| `m` | `smartshare.system.disableMiContRuntime` |
| `m` | `smartshare.system.display.getSettings` |
| `m` | `smartshare.system.display.setResolution` |
| `m` | `smartshare.system.display.setScale` |
| `m` | `smartshare.system.getPcModel` |
| `m` | `smartshare.system.openDisplaySettings` |
| `m` | `smartshare.system.shutdown` |
| `m` | `smartshare.system.windowVisibilityChange` |

## `smartshare.distributedFile`（7）

| 类型 | 完整名 |
| --- | --- |
| `ns` | `smartshare.distributedFile` |
| `m` | `smartshare.distributedFile.distFile.toastResponse` |
| `ev` | `smartshare.distributedFile.event` |
| `m` | `smartshare.distributedFile.miTrust.cancelAuthentication` |
| `m` | `smartshare.distributedFile.miTrust.startAccessAuthentication` |
| `m` | `smartshare.distributedFile.server.enable` |
| `m` | `smartshare.distributedFile.server.init` |

## `smartshare.featureSettings`（7）

| 类型 | 完整名 |
| --- | --- |
| `m` | `smartshare.featureSettings.getAll` |
| `m` | `smartshare.featureSettings.getEarphoneQuickConnectEntryVisibility` |
| `m` | `smartshare.featureSettings.getFeature` |
| `m` | `smartshare.featureSettings.getGlobal` |
| `m` | `smartshare.featureSettings.getSetting` |
| `m` | `smartshare.featureSettings.setFeature` |
| `m` | `smartshare.featureSettings.setGlobal` |

## `smartshare.update`（7）

| 类型 | 完整名 |
| --- | --- |
| `m` | `smartshare.update.checkUpdateInfo` |
| `ev` | `smartshare.update.event` |
| `m` | `smartshare.update.getAutoDownloadEnabled` |
| `m` | `smartshare.update.getIgnoreUpdate` |
| `m` | `smartshare.update.installPackege` |
| `m` | `smartshare.update.requestPackege` |
| `m` | `smartshare.update.setAutoDownloadEnabled` |

## `smartshare.cameraCooperation`（6）

| 类型 | 完整名 |
| --- | --- |
| `ns` | `smartshare.cameraCooperation` |
| `m` | `smartshare.cameraCooperation.deviceChange` |
| `ev` | `smartshare.cameraCooperation.event` |
| `m` | `smartshare.cameraCooperation.getCameraList` |
| `m` | `smartshare.cameraCooperation.init` |
| `m` | `smartshare.cameraCooperation.selectCombinedCamera` |

## `smartshare.deviceRing`（6）

| 类型 | 完整名 |
| --- | --- |
| `ns` | `smartshare.deviceRing` |
| `m` | `smartshare.deviceRing.clearDeviceRingingCapability` |
| `m` | `smartshare.deviceRing.deviceRingInitFinished` |
| `ev` | `smartshare.deviceRing.event` |
| `m` | `smartshare.deviceRing.startRingingDevice` |
| `m` | `smartshare.deviceRing.stopRingingDevice` |

## `smartshare.shareSearch`（6）

| 类型 | 完整名 |
| --- | --- |
| `ns` | `smartshare.shareSearch` |
| `m` | `smartshare.shareSearch.checkShortcut` |
| `m` | `smartshare.shareSearch.getShortcutKey` |
| `m` | `smartshare.shareSearch.init` |
| `m` | `smartshare.shareSearch.open` |
| `m` | `smartshare.shareSearch.updateShortcutKey` |

## `smartshare.devicepin`（5）

| 类型 | 完整名 |
| --- | --- |
| `ns` | `smartshare.devicepin` |
| `m` | `smartshare.devicepin.clearLocalPinnedDevices` |
| `ev` | `smartshare.devicepin.event.pinnedDevicesChanged` |
| `m` | `smartshare.devicepin.getPinnedDevices` |
| `m` | `smartshare.devicepin.setDevicePinned` |

## `smartshare.miAccount`（5）

| 类型 | 完整名 |
| --- | --- |
| `ev` | `smartshare.miAccount.event` |
| `m` | `smartshare.miAccount.getLoginStatus` |
| `m` | `smartshare.miAccount.login` |
| `m` | `smartshare.miAccount.logout` |
| `m` | `smartshare.miAccount.openWebsite` |

## `smartshare.appSetting`（4）

| 类型 | 完整名 |
| --- | --- |
| `m` | `smartshare.appSetting.getRemoteFileManagement` |
| `m` | `smartshare.appSetting.getShowNotification` |
| `m` | `smartshare.appSetting.setRemoteFileManagement` |
| `m` | `smartshare.appSetting.setShowNotification` |

## `smartshare.debug`（4）

| 类型 | 完整名 |
| --- | --- |
| `m` | `smartshare.debug.emitTestEvent` |
| `ev` | `smartshare.debug.event.message` |
| `m` | `smartshare.debug.log` |
| `m` | `smartshare.debug.ping` |

## `smartshare.deviceInfo`（4）

| 类型 | 完整名 |
| --- | --- |
| `ns` | `smartshare.deviceInfo` |
| `ev` | `smartshare.deviceInfo.event` |
| `m` | `smartshare.deviceInfo.getDeviceBatteryLevel` |
| `m` | `smartshare.deviceInfo.openActiveApp` |

## `smartshare.power`（4）

| 类型 | 完整名 |
| --- | --- |
| `ns` | `smartshare.power` |
| `ev` | `smartshare.power.event.powerSaveModeChanged` |
| `m` | `smartshare.power.setBatteryPowerSaveMode` |
| `m` | `smartshare.power.setPowerSaveMode` |

## `smartshare.trayControl`（4）

| 类型 | 完整名 |
| --- | --- |
| `ev` | `smartshare.trayControl.event` |
| `m` | `smartshare.trayControl.init` |
| `m` | `smartshare.trayControl.uninit` |
| `m` | `smartshare.trayControl.updateTheme` |

## `smartshare.appManager`（3）

| 类型 | 完整名 |
| --- | --- |
| `ns` | `smartshare.appManager` |
| `m` | `smartshare.appManager.openApp` |
| `m` | `smartshare.appManager.openAppInNewWindow` |

## `smartshare.audioShare`（3）

| 类型 | 完整名 |
| --- | --- |
| `ns` | `smartshare.audioShare` |
| `ev` | `smartshare.audioShare.event` |
| `m` | `smartshare.audioShare.init` |

## `smartshare.callback`（3）

| 类型 | 完整名 |
| --- | --- |
| `m` | `smartshare.callback.list` |
| `m` | `smartshare.callback.register` |
| `m` | `smartshare.callback.unregister` |

## `smartshare.common`（3）

| 类型 | 完整名 |
| --- | --- |
| `ev` | `smartshare.common.event` |
| `m` | `smartshare.common.mainTabChange` |
| `m` | `smartshare.common.windowVisibilityChange` |

## `smartshare.deviceCenter`（3）

| 类型 | 完整名 |
| --- | --- |
| `ns` | `smartshare.deviceCenter` |
| `ev` | `smartshare.deviceCenter.event.devicesChanged` |
| `m` | `smartshare.deviceCenter.getDeviceList` |

## `smartshare.hwRadio`（3）

| 类型 | 完整名 |
| --- | --- |
| `ev` | `smartshare.hwRadio.event` |
| `m` | `smartshare.hwRadio.getState` |
| `m` | `smartshare.hwRadio.repair` |

## `smartshare.lifecycle`（3）

| 类型 | 完整名 |
| --- | --- |
| `m` | `smartshare.lifecycle.init` |
| `m` | `smartshare.lifecycle.initLog` |
| `m` | `smartshare.lifecycle.uninit` |

## `smartshare.lowPowerNotification`（3）

| 类型 | 完整名 |
| --- | --- |
| `m` | `smartshare.lowPowerNotification.disconnectChannel` |
| `ev` | `smartshare.lowPowerNotification.event` |
| `m` | `smartshare.lowPowerNotification.powerSavingMode` |

## `smartshare.onetrack`（3）

| 类型 | 完整名 |
| --- | --- |
| `m` | `smartshare.onetrack.getTrackManager` |
| `m` | `smartshare.onetrack.setEnableTrack` |
| `m` | `smartshare.onetrack.trackEvent` |

## `smartshare.serviceChecker`（3）

| 类型 | 完整名 |
| --- | --- |
| `ev` | `smartshare.serviceChecker.event` |
| `m` | `smartshare.serviceChecker.ignoreRepairService` |
| `m` | `smartshare.serviceChecker.repairService` |

## `smartshare.firewall`（1）

| 类型 | 完整名 |
| --- | --- |
| `m` | `smartshare.firewall.repair` |


---

合计 **316** 条。
