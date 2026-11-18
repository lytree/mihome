# 电脑管家 WPF 外壳的互联方法面（盘点）

> 2026-11-17 反编译 `XiaomiPCManager.dll`（6.0.0.39，.NET 8 WPF，28 MB）统计。
> 目的：把「外壳能做的所有互联功能」列全，再按 AGENTS.md 的两条产品线收敛到 4 项。
> 结论：外壳直接调 <b>139 个</b> <c>smartshare.*</c> 方法，落在 4 项内的只有 <b>4 类</b>，
> 其余属于明确不做项（屏幕镜像、键鼠协同、平板协同、耳机 / 通话、分布式相机、NFC、SMB、应用接续等）。

## 1. 外壳连了哪些管道

| 管道 | 用途 | MiHome 是否使用 |
| --- | --- | --- |
| `xpm2_mi_smart_share_host_thrift_v1` | SmartShare 宿主，`smartshare.*` 全量方法 | ✅ 主链路 |
| `mi_pc_business_thrift` | 界面业务（账号 `get_login_info`、系统工具） | ✅ 账号（见 [xpm-user-management.md](xpm-user-management.md)） |
| `mi_pc_business_event_thrift` | 业务事件推送 | ❌ 用宿主回调替代 |
| `mi_pc_iot_thrift` | IoT 模块状态（Wi-Fi / 绑定） | ❌ 不属于 4 项 |
| `mi_pc_remotecontrol_thrift` | 远程控制 | ❌ 不属于 4 项 |
| `mi_pc_ui_service_thrift` / `mi_pc_ui_business_callback_thrift_*` | 外壳自身 UI 回调 | ❌ 界面内部 |
| `xpm2_client_command_thrift_v1` | 客户端命令（拉起宿主等） | ❌ 由 `XpmHostLocator` 替代 |

## 2. 四项能力内的现状

### 2.1 小米互传（`midrop.*`）

| 方法 | 状态 |
| --- | --- |
| `getCachedDeviceList` / `getDeviceDiscoveryStatus` / `switchDeviceDiscoveryStatus` | 已有 |
| `createSendTask` / `cancelTask` / `cancelAllTaskOfAllDevice` / `receiveTask` / `rejectTask` | 已有 |
| `task.status.get` / `task.progress.get` / `downloadFileExplorer` | 已有 |
| **`getDownloadFolder` / `setDownloadFolder`** | **本次新增**：设置页「接收目录」可改 |
| **`getDeviceName` / `setDeviceName`** | **本次新增**：设置页「本机名称」可改 |
| `isDeviceSameAccount` | 不做：`deviceCenter.getDeviceList` 每台设备已带 `sameAccount` |
| `createSendTaskFromMenu` / `executeFile` / `folder.open` | 不做：依赖资源管理器右键菜单集成，桌面端有自己的发送入口与打开方式 |
| `devices.list` / `users.list` / `task.cancel` / `task.progress` | 不做：旧版接口，已被 `getCachedDeviceList` + `task.*` 覆盖 |
| `openMiracastExplorer` | 不做：属屏幕镜像 |

**任务方向与「等本端确认」（2026-11-17 实测，6.0.0.39）**

`createSendTask` 之后宿主的回调序列：

```
taskCreated      {"task":{…,"taskId":54085,"taskType":0,…}}   0 = 发送 / 1 = 接收
taskStateChanged {"state":2,"type":0,"taskId":54085}           0/1/2 都映射成 waiting
task.status.get  {"statuses":[{"type":0,"receive":false,"event":"taskFailed","state":6,"task":{…}}]}
```

> 上面这条 `taskFailed / state 6` 已是**失败终态**，不是「等对端接手」：`statuses[].error`
> 会给失败码（`404` = lyra 通道建不起来，原生日志 `kcp trans timeout`；`402` = 对端释放通道），
> 现在由 `MapFileTransferStatus` 透出并翻成中文，见
> [hyperconnect/09-file-transfer.md](hyperconnect/09-file-transfer.md) §4.10。

**`state 0/1/2 = waiting` 对收发两个方向都成立**：发送任务也在 waiting 里等对端接手。
所以「对方发来、等本端确认」的判定必须是 `direction == receive && status in (waiting,pending)`
（`TransferIncomingPolicy`），只看状态会让发送方自己弹出一条「xxx 请求发送 N 个文件」，
点接受时又没有接收参数（`nounce` / `channel`）而失败，表现为「文件传给了自己」并把这次发送弄成 failed。

### 2.2 妙享桌面（`desktop.*`）

| 方法 | 状态 |
| --- | --- |
| `open` / `close` | 已有（`openSharedDesktop` / `disconnectSharedDesktop`） |
| `getTaskbarSwitch` / `setTaskbarSwitch` | 已有 |
| `getShortcutKey` / `updateShortcutKey` / `checkShortcut` / `resetShortcuts` | 已有 |
| `getCanSupportWlan` / `setCanSupportWlan` | 已有（优先局域网互联） |
| `getTitleState` / `setTitleState` | 已有（投屏窗口标题栏） |
| `isDeviceScreenShare` | 不做：MiHome 用 `sharedDesktopStatus` 事件判断，不需要额外轮询 |
| `setTrackParameter` | 不做：埋点 |

### 2.3 设备互联（`connection.*` / `deviceCenter.*` / `devicepin.*` / `deviceRing.*`）

| 方法 | 状态 |
| --- | --- |
| `deviceCenter.getDeviceList` / `connection.getDeviceList` | 已有 |
| `connection.connectDevice` / `disconnectDevice` / `setDevicePinned` | 已有（「设为常用」= 置顶即切换） |
| `devicepin.getPinnedDevices` / `setDevicePinned` | 已有 |
| `deviceRing.startRingingDevice` / `stopRingingDevice` | 已有 |
| `deviceInfo.getDeviceBatteryLevel` | 已有 |
| `connection.cancelConnect` / `switchDeviceInfo` / `switchDeviceList` | 不做：MiHome 没有「连接中」状态机，切换由置顶直接完成 |
| `devicepin.clearLocalPinnedDevices` | 不做：设备页逐个取消更可控 |
| `pinned.list` / `pinned.set` | 不做：旧接口，已被 `devicepin.*` 取代 |

### 2.4 跨设备剪贴板（`relayBox.*`）

| 方法 | 状态 |
| --- | --- |
| `clipboardSync.getSwitch` / `setSwitch` | 已有 |
| `clipboardSync.getShortcutKey` / `updateShortcutKey` / `checkShortcut` | 已有 |
| `clipboardSync.cancelPaste` | 不做：界面内部交互，MiHome 自己的剪贴板链路不需要 |
| `disableClipBoardMsg` / `openSmartClipBoard` | 不做：开关与面板由 MiHome 自己实现 |

## 3. 明确不做（按 AGENTS.md §1）

| 方法族 | 归属 |
| --- | --- |
| `miracast.*`（start / stop / switchMode / inputVerifyCode / getWindowList / updateDriver …） | 屏幕镜像 / 屏幕扩展 |
| `netcollab.*`（connect / disconnect / hotspot / autoConnectCar …） | 键鼠协同 / 网络协同 |
| `padshare.*`（share / dragdrop / coop / mouseTrigger …） | 平板协同 |
| `earphone.*`（connect / noise mode / autoFlow …） | 耳机协作 |
| `telephoneCooperation.*` | 通话协作 |
| `cameraCooperation.*` | 分布式相机 |
| `nfcShare.*` | NFC 一碰传 |
| `distributedFile.*` / `appSetting.*RemoteFileManagement` | SMB 远程文件管理 |
| `handoff.*` / `settings.interconnect.handoff.*` | 应用接力（见 §5.2） |
| `lowPowerNotification.*` / `power.*` | 跨设备低电量提醒 |
| `appSetting.get/setShowNotification` | 通知流转（见 §5.1） |
| `shareSearch.open` | 搜索投送 |
| `system.*`（shutdown / displaySettings / disableMiContRuntime） | 系统工具 |
| `firewall.*` / `hwRadio.*` | 系统修复工具 |
| `onetrack.*` | 埋点（与「隐私优先」冲突） |
| `callback.*` / `lifecycle.*` / `common.*` | 宿主内部机制，MiHome 用自己的实现 |
| `update.checkUpdateInfo` | 已有（`InterconnectSession.CheckHostUpdateAsync`） |
| `featureSettings.*` | 已有（`GetFeatureSettings` / `SetFeatureSetting`） |
| `debug.ping` | 已有（`interconnect.ping`） |

## 4. 本次新增的接口

| 互联方法 | XPM 原生 | 载荷 / 返回 |
| --- | --- | --- |
| `interconnect.getFileTransferFolder` | `midrop.getDownloadFolder` | 返回 `{folder}` |
| `interconnect.setFileTransferFolder` | `midrop.setDownloadFolder` | 载荷 `{folder}` → 回执 |
| `interconnect.getLocalDeviceName` | `midrop.getDeviceName` | 返回 `{name}` |
| `interconnect.setLocalDeviceName` | `midrop.setDeviceName` | 载荷 `{name}` → 回执 |

实测（6.0.0.39）：

```
getDownloadFolder → {"downloadFolder":"C:\\Users\\hiyan\\Downloads"}
getDeviceName     → {"deviceName":"杨子豪"}
```

UI 落在「设置 → 设备互联 → 文件目录」：接收目录新增「更改」（目录选择器），
并新增「本机名称」一行（输入 + 保存）。

## 5. 附：两条「不做项」的实证

> 这两项最常被问「到底是什么、能不能只在 PC 端做」。本节把实测证据与代价记下来，避免重复调研。
> 结论先给：**两项的核心都在手机端，PC 端只是开关与展示位。**

### 5.1 通知流转（`notification-flow`）

产品里叫「通知流转」，不是「通知镜像」。

| 项 | 实测 |
| --- | --- |
| 宿主方法 | `smartshare.appSetting.getShowNotification` / `setShowNotification` |
| 载荷 | `{show: bool}` |
| 新别名 | `smartshare.settings.interconnect.notification-flow.get/set` |
| 别名实现 | `ClientCommandDispatcher.HostMethodMap` 一对一映射到上面两个旧方法 |
| 开关共用 | `settings.interconnect.low-power-notification.get/set` **也**映射到同一个 `appSetting.*ShowNotification` —— 外壳把「通知流转」与「低电量通知」收敛成一个宿主开关 |
| 改动后动作 | 只向 WebView 发 `smartshare.appSetting.event.showNotificationChanged` |
| 宿主侧业务 | 只有 `lowPowerNotification.*`（跨设备低电量提醒），**没有**通用通知转发 |

也就是说，PC 端在这条链路上的职责只有两件：**存一个 bool**、**通知 UI 刷新**。
通知内容本身不经过宿主 —— 发送方是手机端的互联服务（同账号 + 邻近通道）。
所以只做 PC 端，得到的是一个点了不会有任何可见效果的开关。

### 5.2 应用接力（`handoff`）

独立子系统，不在 Thrift 主链路上：

```
MiSmartShare/handoff/
  handoff_svc.exe        43 KB   启动器
  dist_handoff_srv.dll    8 MB   Distributed Handoff Service 0.3.1.2.26051911 (with lyra 5.1.220.10)
  abseil_dll / cares / re2 / libssl-3   → gRPC + protobuf（app_handoff.proto）
```

| 项 | 实测 |
| --- | --- |
| gRPC 服务 | `/com.xiaomi.dist.handoff.IAppHandoffService/connect`（双向流） |
| proto | `app_handoff.proto`；`MessageToClient` / `MessageToServer` |
| 传输 | `micont::CreateChannel` / `ConfirmChannel` / `Send` / `DestroyChannel`，走 Lyra（`micont_service`）设备通道 |
| 依赖 | binder 绑定 `micont_service`；失败后每 1 s 重试，服务未起时 `INFINITE` 等待 |

会话流程（手机是 client，PC 是 server）：

1. 手机 `RegisterSession(activity_instance_id, activity_task_id, activity_full_name, package_name)` → `session_id`
2. PC 回调手机取 `GetDeepLink` / `GetAppLink` / `HasDeepLinkCallback`，再 `OnSaveSessionState` 取 `state_data`（App 私有格式）
3. 手机 `UpdateHandoffSession(session_id, state, ref_tag)` 推进状态；`SetInMultiWindowMode` 报告分屏
4. PC 侧 `[DeepLink] StartSubProcess` 拉起目标 Activity，成功即 `start handoff act success, remove task_id=…` —— **手机任务被移除**（迁移，不是投屏）
5. 没有 PC 客户端时走 `[Applink] OpenAppLinkByBrowser`
6. 结束：`CancelHandoffSession` / `OnHandoffDone` / `OnError`

限制与失败态（日志原文）：

| 日志 | 含义 |
| --- | --- |
| `UpdateHandoffSession failed, reason: in multi window mode` | 手机分屏 / 小窗时不能接续 |
| `[Cast] … in splitscreen or smallwindowmode, break down` | 同条件下转投屏分支 |
| `handoff.preemtFailed` | 会话被另一台设备抢走且抢占失败 |
| `[Cast] does not support miui plus mirror` | App 不支持镜像时的降级拒绝 |
| `[Applink] IsSecurityChecked result=%d, app_id=%d, pkg=%s` | **逐 App 安全校验**，任意程序拉不起来 |

支持面：DLL 内置包名白名单约 **158** 条（`com.miui.video` / `com.miui.player` / `com.miui.notes` /
`com.android.browser` / `com.duokan.reader` / `com.hunantv.imgo` …），逐 App 适配
`activity_full_name` 与 deeplink，不存在通用协议。

> **别和「最近应用」混淆**：`getRecentApps` / `openRecentApp`（见
> [hyperconnect/05-feature-map.md](hyperconnect/05-feature-map.md) §5.3）是妙享桌面里打开手机上的应用，
> 应用仍跑在手机、画面串过来；`handoff.*` 是**把应用状态迁到 PC 本地跑**，手机端任务被移除。
> 前者属于妙享桌面的附属能力，后者才是独立的应用接力子系统。

### 5.3 代价对照

| | 通知流转 | 应用接力 |
| --- | --- | --- |
| PC 端可独立完成 | 读写一个 bool | 开关 + 进度窗（`handoff.showProgressWindow` / `updateProgress` / `hideProgressWindow`） |
| 核心在哪 | 手机端通知发送 | 手机端 App 适配 + PC 端 8 MB gRPC 服务 |
| 要复刻什么 | —— | `app_handoff.proto` 全套消息、gRPC 双向流、`micont` 通道、Lyra binder、158 包白名单、`state_data` 私有格式 |
| 对端是否接受第三方 | —— | **否**：`IsSecurityChecked` 按 `app_id` + 包名校验 |
| 结论 | 不做 | 不做 |

两条的结论都不是「工作量大小」，而是**协议对端不认我们**：即使把 `dist_handoff_srv` 重写一遍，
手机端也不会把会话发过来 —— PC 侧在这套设计里只是被选中的接收端。

如果只需要「让用户看见管家这边开没开」，可以只读 `appSetting.getShowNotification` 与
`handoff.getSwitch`，在运行环境页展示一行状态。这是展示项而非功能项，目前**未实现**。
