# 5. 功能清单 → 页面/服务映射

> **2026-11-04 口径更新**：屏幕镜像 / 键鼠共享（电脑管家 `padshare.*`）与 `SmartShareGateway` 已整栈移除；
> 本文中「更多协同」相关落点为**历史记录**，不再存在于仓库。

按"用户能看到什么"整理。左列是逆向出的能力（IPC 通道 / RPC 方法），右列是 WinUI3 重写里的落点。

## 5.1 设备互联（核心）

| 能力 | 逆向来源 | WinUI3 落点 |
| --- | --- | --- |
| 设备列表（在线/历史、同账号、选中态、能力位） | `interconnect:listDevices` / `interconnect.listDevices` + `deviceHistory` | **设备页** `DevicesPage` + `DevicesViewModel` |
| 切换当前设备 | `interconnect:switchDevice` | 设备卡片"设为当前" |
| 移除设备（历史） | `interconnect:removeDevice` / `removeCachedDevice` | 设备卡片菜单 |
| 扫码添加设备（二维码 + 扫码/确认/成功状态流） | `interconnect:requestAddDeviceQr`、`cancelAddDeviceQr`、`addDeviceQrStatusChanged` | **添加设备对话框**（`AddDeviceDialog`） |
| 响铃找设备 | `interconnect:ringDevice` / `stopRing` / `ringStatusChanged` | 设备卡片"响铃"按钮 |
| 环境自检（Wi-Fi/蓝牙/账号/互联开关） | `interconnect.checkEnv` + `checkEnv` IPC | **诊断/设置页**"一键体检" |

## 5.2 文件互传（MiDrop）

| 能力 | 逆向来源 | 落点 |
| --- | --- | --- |
| 发送文件（拖拽/选择，多文件） | `interconnect:sendFileTransfer`、`fileTransferSend:*` | **传输页** 拖放区 + `TransfersViewModel`（原生 `DragDrop` + 文件选择器） |
| 发送前文件列表确认 | `sendFileListConfirmed` / `interconnect:sendFileListConfirmed` | 发送确认对话框 |
| 接收确认（接受/拒绝） | `respondToTransfer` / `transferArrived` | 到达通知 + 传输列表操作 |
| 进度（发送/接收，B/KB/MB/GB） | `transferProgress` / `interconnect:transferProgress` | 进度条与吞吐文本 |
| 取消 / 取消接收 | `cancelFileTransfer` / `cancelReceiveTransfer` | 列表"取消" |
| 热点中转确认（设备用蜂窝网络时） | `transferHotspotConfirmRequired`、`respondToHotspotConfirm` | 确认对话框 |
| 传输状态查询（忙判断） | `getFileTransferStatus` | 发送按钮禁用态 |
| 通知（完成/失败/取消/等待） | `midrop.transfer.*` 文案键 + `notify.*` 事件 | Windows 通知（`AppNotificationManager`） |

> 原生 `MiPcContinuity.exe` 1.2.0.34 实测：`sendFileListConfirmed`、`refreshFileTransferDiscovery`
> **未实现**（`-32601`），`openFileTransfer` 回 `{accepted:false, reason:"MiDropUI not available"}`；
> `getFileTransferStatus` 的真实返回是 `{count, transfers[]}` 而不是 `{running,status,progress}`，
> 接收确认字段是 `accept`（不是 `accepted`）。逐项证据与形状见
> [09-file-transfer.md](09-file-transfer.md)。

## 5.3 屏幕协同（共享桌面 / 扩展屏 / 投屏）

> **2026-11-04 能力移出**：本节的「屏幕扩展 / 扩展屏」子能力已移出实现范围（驱动层崩溃风险，暂不考虑）；
> 表格保留逆向证据，其中 `padshare.share.*` 现仅服务键鼠共享。

| 能力 | 逆向来源 | 落点 |
| --- | --- | --- |
| 打开共享桌面 | `openSharedDesktop` | **屏幕协同页**"开始协同" |
| 激活 / 断开（含原因） | `activateSharedDesktop` / `disconnectSharedDesktop(reason)` | 状态机按钮 |
| 状态（closed/opening/open/active/interrupted/failed） | `getSharedDesktopStatus` / `sharedDesktopStatus` | 状态卡片 |
| 焦点查询 | `getSharedDesktopFocus` | 是否前台提示 |
| 扩展屏侧栏位置（记忆）（**2026-11-04 移出范围**，仅存证据） | `updateScreenExtensionSidebarPosition` | ~~设置项~~ |
| 最近应用接续（**2026-11-03 明确不做**） | `getRecentApps` / `openRecentApp` / `disconnectRecentApp` / `recentAppsChanged` | **屏幕协同页**最近应用列表（打开 / 断开 / 自动刷新） |
| 键鼠/导航指令 | `sendNavigationCommand`（`command` + `down`） | 屏幕协同页「发送返回键」（`command="back"`，按下/抬起成对发送；渲染层模板里有该取值） |
| 远端屏幕权限 | `system.getRemoteScreenAccessStatus` | 权限提示 |

## 5.3b 电脑管家独有互联能力（`smartshare.*` / Thrift）

这些能力 HyperConnect 已经裁掉（见 [../xiaomipcmanager/05-diff-vs-hyperconnect.md](../xiaomipcmanager/05-diff-vs-hyperconnect.md) §5.6），
但原生实现仍在本机电脑管家的 `MiSmartShareHost.exe` 里；本重写直接接这套 Thrift 管道，
统一落在 **互联能力页** `CapabilitiesPage` + `SmartShareGateway`。

> **2026-11-03 口径收敛 + 2026-11-04 追加**：互联侧只保留 **6 项**（小米互传、妙享桌面、设备互联、屏幕镜像、键鼠共享、跨设备剪切板）。
> 屏幕扩展**整项移出**：加载 / 依赖 UMDF / IddCx 虚拟显示驱动存在引发电脑崩溃的风险，本项目不承担，暂不考虑；
> 技术事实是 HC 只有 `openNativePanel{panel:"padExtension"}` 未实现桩，真实落地要电脑管家装驱动。
> 下表平板协同（拖拽/接管）、耳机、通话协作、分布式相机、NFC、应用接续、SMB 远程文件管理、通知展示已明确不做；
> 行内方法名与落点仅作逆向证据保留，不再作为实现范围（清单见 [../micontinuity/01-features.md](../micontinuity/01-features.md) §1.1 **D**）。

| 能力 | 逆向来源（A 级，反编译 `SmartShareService.cs`） | WinUI3 落点 |
| --- | --- | --- |
| 设备列表 / 连接 | `deviceCenter.getDeviceList`、`connection.connectDevice/disconnectDevice/switchDeviceList`、`devicepin.setDevicePinned`、`deviceRing.start/stopRingingDevice` | 页顶设备下拉 + 连接/断开/设为当前/响铃/置顶按钮（含能力位与电量） |
| 平板协同（拖拽/接管）（**2026-11-03 明确不做**；`padshare.share.start/exit/isRunning`、`get·setMonitorPosition` 现**只服务键鼠共享**） | `padshare.coop.dropToPad/castExit/getCurMode`、`padshare.mouseTrigger.confirmShare` | 「平板协同」分组仅作证据；键鼠共享仍复用 `padshare.share.*` |
| 投屏接收（Miracast） | `miracast.start/stop/cancel/switchMode/getWindowList/inputVerifyCode/updateDriver` | 「投屏接收」分组：模式、窗口列表、验证码、驱动更新 |
| 耳机（**2026-11-03 明确不做**） | `earphone.devices.connect/disconnect/unpair/reloadAllPods/is·enableAutoFlow`、`earphone.info.setCloseMode/setReduceNoiseMode/setTransMode` | 「耳机」分组：降噪模式、自动连接、连接/断开/解绑 |
| 通话协作（**2026-11-03 明确不做**） | `telephoneCooperation.answer/reject/hangup/silence/init/uninit` | 「通话协作」分组：接听/拒接/挂断/静音 |
| 分布式相机（**2026-11-03 明确不做**） | `cameraCooperation.getCameraList/selectCombinedCamera` | 「分布式相机」分组：相机列表、选择、重置 |
| NFC 触碰传文件（**2026-11-03 明确不做**） | `nfcShare.receiveTouchFiles/rejectTouchFiles` | 「NFC」分组：接收/拒绝 |
| 剪贴板同步 | `relayBox.clipboardSync.getSwitch/setSwitch`、`relayBox.openSmartClipBoard` | 「剪贴板 / 接续 / 远程文件」分组 |
| 应用接续开关（**2026-11-03 明确不做**） | `handoff.getSwitch/setSwitch` | 同上 |
| 远程文件管理（SMB）（**2026-11-03 明确不做**） | `appSetting.getRemoteFileManagement/setRemoteFileManagement` | 同上 |
| 通知展示（**2026-11-03 明确不做**） | `appSetting.getShowNotification/setShowNotification` | 同上 |
| 热点共享 | HyperConnect `requestHotspot` / `disconnectHotspot` / `getHotspotAutoConnectEligibility` | 「网络协同（热点）」分组 |

> 返回值解析统一支持两种信封：原生 `result` 与电脑管家的 `{code:0,data,message}`；
> 设备能力位支持数组/对象/数字/字符串四种形状。找不到电脑管家 / 原生宿主时，`SmartShareSession` 保持未连接并显示原因
> （**运行期不回退 Mock**）；进程内 `MockSmartShareHost` 只用于单元测试（典型测试数据：手机 / 平板 / 耳机各一台 + 投屏窗口 + 双相机）。
>
> **UI 收敛**：本重写只保留 **键鼠共享 / 跨设备剪贴板** 两个分区（同一个 `CapabilitiesPage`，
> 由二级导航参数切换；屏幕扩展自 2026-11-04 起移出范围，不再有分区与开关）；上表其它能力（投屏接收、耳机、通话、相机、NFC、热点、接续、远程文件、通知）
> 仅在 `SmartShareGateway` 里保留协议实现，不再提供界面入口。其中 **平板协同、应用接续、通知镜像、
> 跨设备低电量提醒、耳机与通话协作、NFC、分布式相机、SMB 远程文件管理** 自 2026-11-03 起**明确不做**，
> 协议实现只作历史证据保留（见 [../micontinuity/01-features.md](../micontinuity/01-features.md) §1.1 **D**）。


## 5.4 通知同步

> **2026-11-03 口径收敛**：通知镜像（手机通知气泡同步到电脑）已明确不做，保留下表仅作逆向证据参考。

| 能力 | 逆向来源 | 落点 |
| --- | --- | --- |
| 权限状态 / 请求 / 跳系统设置 | `notification:checkPermission`、`getPermissionStatus`、`openSystemSettings`、`ms-settings:notifications` | **设置页**「系统通知」状态 + **测试通知**（`AppNotificationManager`） |
| 目标设备与偏好 | `notification:getPhoneNotifSyncTargets`、`getPreferences`、`setPreferences` | 设置页「同步手机通知到电脑」开关（原生宿主经 `interconnect.notify.show` 推送） |
| 测试通知 | `notification:sendTest` | "发一条测试通知" |
| 镜像气泡 | `adaptiveNotification:*` | 后续阶段（独立浮窗；原生载荷未在契约中定义） |

## 5.5 账号与设置

| 能力 | 逆向来源 | 落点 |
| --- | --- | --- |
| 登录/登出/账号状态 | `interconnect:login|logout`、`account:*`、`passport-jsb:*` | **账号区**（复用 `MiHome.Core` 的云登录，后续接 SSO 窗口） |
| 特性开关（互传/共享桌面/剪贴板/音频/键鼠） | `getFeatureSettings` / `setFeatureSetting` / `settingsChanged` | **设置页** 开关组 |
| 保存目录 | `fileTransferSaveDirectory`、`downloadPath` | 目录选择（Windows 文件夹选择器） |
| 网络/私有网络/位置授权 | `getNetworkStatus`、`getPrivateNetworkStatus`、`getLocationAuthorizationStatus` | 诊断卡片 |
| 更新/反馈 | `checkUpdate`、`submitFeedback`、`ota:*` | 设置页「检查更新」（`interconnect.checkUpdate`）；反馈参数形状未在逆向中确认，暂不伪造 |
| 日志/诊断 | `log:*`、`diag:*`、`labs:*` | 设置页「诊断」：`getPlatformStatus` / `getPrivateNetworkStatus` / `getLocationAuthorizationStatus` + 崩溃日志落盘 |

## 5.6 明确不在本次范围

- **miclaw Agent**（`packages/engine*`、`skills`、`mcp`、`remoteControl`、`superXiaoAi`）：
  ≈900 个模块的 Agent 平台，属于独立产品线，重写需单独立项。
- **原生编解码实现**（投屏/传输协议本身）：阶段二通过 P/Invoke 或 sidecar 进程复用
  `micontinuity_sdk.dll` / `MiScreenShare.exe`，不在纯 C# 里重写 H.264/自研传输协议。
- **互联 6 项之外的 9 项（2026-11-03 收敛 8 项 + 2026-11-04 移出屏幕扩展）**：平板协同、应用接续、通知镜像、跨设备低电量提醒、
  耳机与通话协作、NFC、分布式相机、SMB 远程文件管理，以及**屏幕扩展**。前 8 项在 6.0.0.39 / 2.0.3.566 上或整族移除
  （`Earphone` 462→0、`Telephone` 71→0、`NfcShare` 41→0、`CameraCoop` 40→0、`Samba` 7→0），
  或仅剩符号残留（`PadShare` 210→12、`PadCoop` 116→5），没有可交付契约；屏幕扩展则是
  **驱动层风险判断在前**——加载 / 依赖 UMDF / IddCx 虚拟显示驱动存在引发电脑崩溃的风险，本项目不承担，暂不考虑，
  技术事实是 HC 只有 `openNativePanel{panel:"padExtension"}` 未实现桩；
  清单见 [../micontinuity/01-features.md](../micontinuity/01-features.md) §1.1 **D**。
