# 4. Electron IPC 面（渲染进程 ↔ 主进程）


> **路径提示（2026-11-04）**：文中 `_re/HyperConnect/...` 已重建到 `_re/HyperConnect/2.0.3.566/`（**8,650 文件 / 1,056.32 MB**，含 2026-11-04 从安装目录补入的 `MiSmartShareDLL.dll`；见 [README](README.md) 与 [00-re-index.md](00-re-index.md) §0.4.1）；`07-data/ipc-channels-*.json` 本批次**未重建**，文中 647 条为旧批次数据（待验证）。

全量清单见 [`generated/ipc-channels.md`](generated/ipc-channels.md)（**647** 条 / **139** 个命名空间，
其中包含 CSS/Tailwind 类名与 XML 片段等正则噪声）。原始数据是
`_re/HyperConnect/2.0.3.566/07-data/ipc-channels-all.json`（**本批次未重建**，旧批次产物；asar 647 / main 296 / renderer 47，合并去重后 647），
提取器正则见旧批次 `_re/HyperConnect/06-tools/extract_ipc.js`（**该脚本不在现有工具集**，本批次 `06-tools/extract.js` 只负责解包 asar）：只认 `"ns:action"` / `"ns:action/sub"` 形式的字符串字面量，
并过滤 URL scheme、时间、盘符等。下面是**真实业务通道**的整理。

> 这些 IPC 通道在 WinUI3 重写里已不存在：`interconnect:*` 去掉前缀即映射到 `interconnect.*` RPC 方法，
> 其余主进程本地通道由 VM / 服务实现。逐条映射与载荷格式见
> [10-comm-and-ui-spec.md](10-comm-and-ui-spec.md) §10.4.1。

## 4.1 互联（`interconnect:*`，64 条，对应 `preload.cjs` 的 `interconnect` API）

> 计数来源：`_re/HyperConnect/2.0.3.566/07-data/ipc-channels-all.json`（**本批次未重建**，旧批次数据）的 `namespaces.interconnect`，**64 条**（此前文档写 65 条，已按数据纠正）。
> 下面按"查询 / 动作 / 推送"三类全量列出，与 JSON 一一对应。

查询（19）：`isReady`、`getNativeRuntimeStatus`、`getPlatformStatus`、`getAccountStatus`、
`getCachedDeviceSnapshot`、`listDevices`、`listFileTransferDevices`、`getFileTransferStatus`、
`getSharedDesktopStatus`、`getSharedDesktopFocus`、`getRecentApps`、`checkAppIsValid`、
`getFeatureSettings`、`getNetworkStatus`、`getPrivateNetworkStatus`、`getLocationAuthorizationStatus`、
`getHotspotAutoConnectEligibility`、`isFeatureDisabled`、`isXiaomiPcManagerInstalled`。

动作（42）：`login`、`logout`、`acceptPrivacyConsent`、`withdrawPrivacyConsent`、`switchDevice`、
`removeDevice`、`removeCachedDevice`、`requestAddDeviceQr`、`cancelAddDeviceQr`、`openFileTransfer`、
`sendFileTransfer`、`sendFileListConfirmed`、`cancelFileTransfer`、`cancelReceiveTransfer`、
`cancelTransfer`、`respondToTransfer`、`respondToHotspotConfirm`、`refreshFileTransferDiscovery`、
`openSharedDesktop`、`activateSharedDesktop`、`disconnectSharedDesktop`、
`updateScreenExtensionSidebarPosition`、`resetScreenExtensionSidebarPosition`、
`sendNavigationCommand`、`requestHotspot`、`disconnectHotspot`、`enableHotspotAutoConnect`、
`openRecentApp`、`disconnectRecentApp`、`setFeatureSetting`、`forceSetFeatureSetting`、
`ringDevice`、`stopRing`、`requestLocationPermission`、`openNativePanel`、`checkUpdate`、
`submitFeedback`、`setPermissionModalVisible`、`showRingConfirmDialog`、`eventListenersReady`、
`activateXiaomiPcManager`、`restartAfterXiaomiPcManagerUninstall`。

推送/调试（3）：`emitAccountChanged`、`pcManagerConflictChanged`、`emitFileTransferMock`
（最后一个需要显式开启 mock，否则主进程回 `INVALID_PARAMS`："file transfer mock is disabled"）。

三点容易踩的细节：

- `interconnect:*` 的 IPC 命名空间比 RPC 方法表**多**：`isReady` / `isFeatureDisabled` /
  `removeCachedDevice` / `forceSetFeatureSetting` / `setPermissionModalVisible` /
  `showRingConfirmDialog` / `eventListenersReady` / `isXiaomiPcManagerInstalled` /
  `activateXiaomiPcManager` / `restartAfterXiaomiPcManagerUninstall` 都是**主进程本地实现**，
  没有对应的 `interconnect.*` RPC 方法。
- 三个"小米电脑管家（XiaomiPcManager）冲突"通道（`pcManagerConflictChanged` /
  `activateXiaomiPcManager` / `restartAfterXiaomiPcManagerUninstall`）对应
  `packages/interconnect/src/windows/interconnectConflict.js` 与 `registryLauncher.js`，
  属于 Windows 专属的互斥/拉起逻辑。
- 事件推送走**独立命名规律**，不在上面的 64 条里：`preload.cjs` 的
  `interconnect.onEvent(topic, cb)` 实际订阅 `interconnect:event:<topic>`（如
  `interconnect:event:interconnect.transferProgress`），渲染层还需要先调
  `interconnect:eventListenersReady` 通知主进程"可以开始推送了"。
  因为旧批次 `extract_ipc.js` 的正则只允许**一个**冒号，这类双冒号通道**没有**被统计进 647 条
  —— 用旧批次 `07-data/ipc-channels-all.json`（本批次未重建）做"事件"清单时会漏，需单独按
  `03-interconnect-rpc.md` §3.5 的事件表对照。

## 4.2 其它主要命名空间

| 命名空间 | 作用 |
| --- | --- |
| `account:*` | 小米账号：登录/登出/资料/业务服务令牌/隐私撤回（`openPassportPage` 打开 SSO 窗口） |
| `notification:*` | 手机通知同步：权限、目标设备、偏好、测试通知 |
| `fileRecords:*` | 传输文件记录：落库、缩略图、云跳转、保存到本地、重新发送 |
| `fileTransferSend:*`、`fileDownload:*` | 发送面板窗口、下载到缓存/默认目录、批量保存与进度 |
| `remoteControl:*` | 端侧 Agent 远程会话（会话 CRUD、帧、权限问答、文件同步、订阅） |
| `shell:*`、`dialog:*`、`window:*` | 系统集成：打开路径/在资源管理器显示、文件选择、窗口置顶/缩放/工作区 |
| `ms-settings:*` | 跳系统设置页（蓝牙/Wi-Fi/通知/隐私-位置/麦克风） |
| `ota:*`、`appUpdate:*`、`appInfo:*` | 更新、版本、开机自启 |
| `tray`、`screenshot-overlay:*` | 托盘、截图浮层 |
| `labs:*`、`diag:*`、`log:*`、`otelViewer:*` | 实验开关、诊断、日志导出、OTel 查看器 |
| `skills:*`/`mcp:*`、`agent:*`、`scheduledTask:*` | miclaw Agent 侧能力（本次不重写） |

## 4.3 窗口

| 窗口 | 用途 |
| --- | --- |
| 主窗口 | React 工作区（设备/传输/协作/设置/Agent 会话） |
| `accountLoginWindow` | SSO 登录页（`preload-passport-jsb.cjs`） |
| `superXiaoAiWindow` | 超级小爱浮窗（`super-xiaoai` 子应用） |
| `fileTransferSend` | 拖拽/选择文件后的发送确认面板 |
| `fileInfoWindow` | 文件详情 |
| `meetingWindow` / `meetingPopup` | 会议助手 |
| `screenshot-overlay` | 截图选区 |
| `adaptiveNotification` | 手机通知的镜像气泡（高度自适应、悬停暂停） |
| `tray` | 托盘菜单（最近应用、传输状态） |
