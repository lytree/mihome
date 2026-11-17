# 5. 功能清单 → 页面/服务映射

> **2026-11-04 口径更新**：屏幕镜像 / 键鼠共享与旧 Thrift 门面已整栈移除；
> 本文中「更多协同」相关落点为**历史记录**，不再存在于仓库。

按"用户能看到什么"整理。左列是逆向出的能力（IPC 通道 / RPC 方法），右列是 WinUI3 重写里的落点。

## 5.1 设备互联（核心）

| 能力 | 逆向来源 | WinUI3 落点 |
| --- | --- | --- |
| 设备列表（在线/历史、同账号、选中态、能力位） | `interconnect:listDevices` / `interconnect.listDevices` + `deviceHistory` | **设备页** `DevicesPage` + `DevicesViewModel` |
| 切换当前设备 | `interconnect:switchDevice` | 设备卡片"设为当前" |
| 移除设备（历史） | `interconnect:removeDevice` / `removeCachedDevice` | 设备卡片菜单 |
| 扫码添加设备（二维码 + 扫码/确认/成功状态流） | `requestAddDeviceQr`、`cancelAddDeviceQr`、`addDeviceQrStatusChanged` | **互联设备页**内联扫码卡片：`requestAddDeviceQr` 只回 `{sessionId,expiresAt}`（2026-11-04 实测 **不含二维码**），二维码由随后 `addDeviceQrStatusChanged{status:"waiting",qr:{kind,value}}` 下发；随后按 `scanned → confirming → success/cancelled/expired/failed` 更新状态，成功后重拉列表并选中新设备 |
| 响铃找设备 | `interconnect:ringDevice` / `stopRing` / `ringStatusChanged` | **不提供**：`ringDevice`/`stopRing` 不在宿主自报的 31 个方法里（16 个 `-32601` 之一），界面不放入口，功能项里如实标「原生未实现」 |
| 功能项清单（能力位三态） | `listDevices[].capabilities`（9 位：`fileTransfer`/`sharedDesktop`/`screenMirroring`/`recentApps`/`clipboard`/`keyboardMouseShare`/`ring`/`hotspot`/`networkCollaboration`/`distributedCamera`/`padExtension`） | **互联页右栏「功能项」卡**（`DeviceFeatureCatalog`）：能力位为 true → 可用；false → 「对方未开放」；宿主无对应方法（响铃/键鼠/热点/网络协同/相机/平板扩展）→ 「原生未实现」。换设备或列表刷新时重算 |
| 环境自检（Wi-Fi/蓝牙/账号/互联开关） | `interconnect.checkEnv` + `checkEnv` IPC | **设置页「设备互联」› 诊断 › 一键体检**（真实结果：`accountLoggedIn` / `wifiEnabled` / `bluetoothEnabled` / `interconnectEnabled` / `allReady` / `fixedItems`），同时读 `getNetworkStatus` 显示网络类型、局域网与热点状态 |

> **2026-11-12 补充：设备列表 = 原生发现 + HC 本地历史**
> 原生 `interconnect.listDevices` 只回「此刻发现到的设备」，对端离线时就是 `{"devices":[]}`；
> 官方界面另外会把 `%LOCALAPPDATA%\MI\ContinuityApp\interconnect\device-history.json`
> 里当前账号（按 uid 分组）的设备补成离线项。我们照同样口径合并（`DeviceHistoryArchive` +
> `DeviceListMerge`，`DevicesViewModel.MergeHistory`）：同一 id 保原生那条，历史只补位、
> 统一标 `online=false`，按 `lastSeenAt` 倒序最多补 20 台。只读，不写回 HC 的任何文件。
>
> **2026-11-12 补充：空列表要先排除「运行时没起来」**
> 设备发现与账号设备列表都在 `micont_rtm.dll` 里，由 Windows 服务
> `XiaoMi Continuity Service`（服务名 `micont_service`）承载。服务停了时宿主日志是
> `[desktop_manager][OnMiContServiceStateChanged] running:0` →
> `[LyraWrapper] InitBinder ... condition is not met, cannot call initialization`，
> 之后 `listDevices` 恒为 `count=0`，扫码也拿不到二维码（QR 会话同样走 Lyra）。
> 本机 2026-11-10 22:45 服务无声退出（恢复策略只有「延迟 5 秒重启一次」，按 0 退出不触发），
> 之后两台设备全部「消失」，看起来像界面 bug。
> 因此设备页在「一台在线设备都没有」时读一次服务状态（`InterconnectRuntime.Check`，SCM 只读查询），
> 把原因写在页头告警条里；服务存在但没在跑时给「启动运行时」（`InterconnectRuntime.TryStartElevated`，
> `sc start micont_service` 提权，复用防火墙放行那条 UAC 路径）。

## 5.2 文件互传（MiDrop）

| 能力 | 逆向来源 | 落点 |
| --- | --- | --- |
| 发送文件（拖拽/选择，多文件） | `interconnect:sendFileTransfer`、`fileTransferSend:*` | 两处入口，共用 `TransferDropPolicy` 校验：**传输页**拖放区 + `TransfersViewModel`；**互联设备页右侧「小米互传」能力卡片**直接拖放或「选择文件」发到当前设备（`DevicesViewModel.SendFilesAsync`，卡片内显示进度） |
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
> 表格保留逆向证据。

| 能力 | 逆向来源 | 落点 |
| --- | --- | --- |
| 打开共享桌面 | `openSharedDesktop` | **屏幕协同页**"开始协同" |
| 激活 / 断开（含原因） | `activateSharedDesktop` / `disconnectSharedDesktop(reason)` | 状态机按钮 |
| 状态（closed/opening/open/active/interrupted/failed） | `getSharedDesktopStatus` / `sharedDesktopStatus` | 状态卡片 |
| 焦点查询 | `getSharedDesktopFocus` | 是否前台提示 |
| 扩展屏侧栏位置（记忆）（**2026-11-04 移出范围**，仅存证据） | `updateScreenExtensionSidebarPosition` | ~~设置项~~ |
| 最近应用接续 | `getRecentApps{deviceId}` / `checkAppIsValid` / `openRecentApp` / `disconnectRecentApp` / `recentAppsChanged` | **妙享桌面页**「最近应用」卡片：跟随选中设备拉列表（必须带 `deviceId`，空参数实测回空）、图标按裸 base64 解码、打开前先 `checkAppIsValid`（失效回退打开手机桌面）、断开单条；事件到达时按 `deviceId` 刷新 |
| 键鼠/导航指令（**宿主未实现**，2026-11-04 实测 `-32601`） | `sendNavigationCommand`（`command` + `down`） | 屏幕协同页「发送返回键」保留按钮，宿主自报不含该方法时直接提示"未实现"，不发往返 |
| 远端屏幕权限（**宿主未实现**） | `system.getRemoteScreenAccessStatus` | ~~权限提示~~（该版本无此方法） |

## 5.4 通知同步

> **2026-11-03 口径收敛**：通知镜像（手机通知气泡同步到电脑）已明确不做，保留下表仅作逆向证据参考。
> **2026-11-17 命名更正**：电脑管家侧产品名是「通知流转」（宿主 `appSetting.showNotification`，
> 新命名空间 `settings.interconnect.notification-flow`），PC 端只有开关、不接收通知内容。
> 实测与代价见 [xpm-smartshare-surface.md](../xpm-smartshare-surface.md) §5.1。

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
| 特性开关（互传/共享桌面/剪贴板/音频/键鼠） | `getFeatureSettings` / `setFeatureSetting` / `settingsChanged` | **设置页「功能开关」卡**（2026-11-05）：实测只有 5 项 —— 3 个布尔（`crossDeviceClipboardEnabled`（入口在剪贴板页）/ `sharedDesktopAutoHideControls` / `userExperienceProgramEnabled`）+ 2 个路径（`fileTransferSaveDirectory` / `downloadPath`，只读展示 + 打开目录）。写入走 `setFeatureSetting{key,value}` → `getFeatureSettings` 回读确认，不一致或被拒就还原界面值 |
| 原生面板（**本版本是空壳**，2026-11-05 实测） | `openNativePanel{panel}` | 原生只认 `padExtension`（回"未实现"），其余一律 `Unknown panel type`；37 个候选名 0 个 accepted。不提供入口 |
| 保存目录 | `fileTransferSaveDirectory`、`downloadPath` | 目录选择（Windows 文件夹选择器） |
| 网络 | `getNetworkStatus` | 设置页诊断「一键体检」的网络行（`connected` / `networkType` / `lanAvailable` / `hotspotActive`） |
| 隐私协议（同意 / 撤回） | `acceptPrivacyConsent` / `withdrawPrivacyConsent`（载荷 `{reason,source,requestedAt}`，只在明确拒绝时回 `accepted:false`） | 设置页「隐私与通知」：同意直接提交；撤回先弹确认框再提交；本机记录同意状态 |
| 私有网络 / 位置授权（**宿主未实现**，2026-11-04 实测 `-32601`） | `getPrivateNetworkStatus`、`getLocationAuthorizationStatus` | 诊断卡片显示"宿主未实现" |
| 更新/反馈（**宿主未实现**，2026-11-04 实测 `-32601`） | `checkUpdate`、`submitFeedback`、`ota:*` | 设置页「检查更新」走 GitHub Releases（`UpdateService`），不经 `interconnect.checkUpdate` |
| 日志/诊断 | `log:*`、`diag:*`、`labs:*` | 设置页「诊断」：`getPlatformStatus`（含 `supportedMethods` 基线）+ 崩溃日志落盘 |

## 5.6 明确不在本次范围

- **miclaw Agent**（`packages/engine*`、`skills`、`mcp`、`remoteControl`、`superXiaoAi`）：
  ≈900 个模块的 Agent 平台，属于独立产品线，重写需单独立项。
- **原生编解码实现**（投屏/传输协议本身）：阶段二通过 P/Invoke 或 sidecar 进程复用
  `micontinuity_sdk.dll` / `MiScreenShare.exe`，不在纯 C# 里重写 H.264/自研传输协议。
- **互联 6 项之外的 9 项（2026-11-03 收敛 8 项 + 2026-11-04 移出屏幕扩展）**：平板协同、应用接续、通知镜像、跨设备低电量提醒、
  耳机与通话协作、NFC、分布式相机、SMB 远程文件管理，以及**屏幕扩展**。前 8 项在 HC 2.0.3.566 上或整族移除
  （`Earphone` 462→0、`Telephone` 71→0、`NfcShare` 41→0、`CameraCoop` 40→0、`Samba` 7→0），
  或仅剩符号残留（`PadShare` 210→12、`PadCoop` 116→5），没有可交付契约；屏幕扩展则是
  **驱动层风险判断在前**——加载 / 依赖 UMDF / IddCx 虚拟显示驱动存在引发电脑崩溃的风险，本项目不承担，暂不考虑，
  技术事实是 HC 只有 `openNativePanel{panel:"padExtension"}` 未实现桩。
  以 [AGENTS.md](../../AGENTS.md) §1 与本文 §5.6 为准。
