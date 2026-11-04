# 5. 差异项总表：小米电脑管家 6.0.0.39 ↔ 小米互联服务 2.0.3.566

本篇是这次逆向的**结论页**：把 [01](01-architecture.md)～[04](04-modules-and-ui.md) 的细节
压成可对照的差异清单，并标注每条的**证据级别**（A 源码 / B 符号 / C 结构统计，见 [README](README.md#证据级别)）。
任务与方法层面的整体总结见 [06-summary-report.md](06-summary-report.md)。

## 5.0 一句话结论

> **它们不是同一产品的两个版本，而是同一套原生互联引擎（`miconnect` SDK + `MiSmartShare`/`MiScreenShare` 业务层）
> 上的两条产品线**：电脑管家是「PC 全能工具箱」（WPF + WebView2，互联只是其中一个模块），
> 小米互联服务是「PC 互联 + miclaw Agent」（Electron，互联是壳的核心但**只保留 8 类能力**）。
> 互联协议也从 **Thrift 二进制信封** 换成 **JSON-RPC 2.0**，底层 SDK 由 `5.1.231.10` 升到 `6.0.456.10`。

## 5.1 版本与定位

| 项 | 电脑管家 | 互联服务 | 差异性质 |
| --- | --- | --- | --- |
| 版本 | `6.0.0.39` | `2.0.3.566`（`2.0.3-566.production`） | 两套版本线（**C**） |
| 构建日期 | 2026-09-18 17:25（`XiaomiPCManager.dll`） | 2026-10-22 16:14（`hyperConnect.exe`） | HC **晚约 1 个月**（**C**） |
| 渠道标识 | `Channel.ini`：`AppId = 35`、`Channel = preload` | `Channel.ini`：`appid = com.xiaomi.hyperConnect`、`channel = generic` | 两套渠道体系（**A**，纯文本） |
| 安装体积 | 4410 文件 / **1348 MB** | 6439 文件 / **1026 MB** | PC 更大但文件更少（**C**） |
| 主可执行 | `XiaomiPCManager.exe` 0.33 MB（apphost → `XiaomiPCManager.dll` 27.3 MB） | `hyperConnect.exe` **204 MB**（Electron 内嵌 Node） | **C** |
| 产品定位 | 电脑管家：驱动/清理/加速/壁纸/字幕/商店/投屏/互传 | 互联服务：设备互联 + Agent | **C** |

## 5.2 文件级差异

`04-diff/files-diff.csv`（比对范围：`.dll/.exe/.sys/.node/.json/.ini/.cfg/.xml/.asar/.yml`，共 589 + 1023 个文件）：

| 状态 | 数量 | 说明 |
| --- | ---: | --- |
| `same`（同路径同内容） | **0** | **两端没有任何一个文件逐字节相同**（**C**，SHA-256） |
| `modified`（同路径不同内容） | 2 | `Channel.ini`（45→61 B）、`Uninstall.exe`（19.0→23.8 MB） |
| `moved`（内容相同、换了路径） | 2 | `vcruntime140.dll`、`vcruntime140_1.dll`（PC 在根目录，HC 在 `resources/native-interconnect/win32/`） |
| `only-a`（仅电脑管家） | **585**（898.3 MB） | 系统工具、驱动、平板/耳机/相机子系统、WPF 依赖 |
| `only-b`（仅互联服务） | **1019**（776.1 MB） | Electron/Chromium、`mingit`、`python-win`、`app.asar`、Agent Skills |

> 这条数字最能说明问题：**两个安装包几乎没有任何共享文件**（除 VC 运行库外）。
> 常见的"同一产品小版本升级"不可能出现这种形态 —— 它们是**独立打包、独立发布**的两个产品。

## 5.3 技术栈差异

| 层 | 电脑管家 | 互联服务 |
| --- | --- | --- |
| 运行时 | **.NET 8（WPF）** + .NET Framework 4.7/4.8 插件 + .NET 6 子应用 | **Electron（Chromium + Node ≥22）** |
| 主进程 | `XiaomiPCManager.dll`（1896 类型 / 604 `.cs`） | `dist-electron/main.js`（7.1 MB，**1665 个 TS 模块**） |
| UI | WPF 39 个 XAML（控制中心/设备页/通知/弹窗）+ WebView2 React SPA（`app.xpm2`，1.71.0） | React 单 chunk（9 MB）+ 多辅助窗口（登录/AI 搜索/文件信息/会议/截图/通知） |
| 桥 | 327 个 JS 白名单方法（`JsMethodDefine`）+ Thrift 管道 | 64 条 `interconnect:*` IPC + JSON-RPC 管道 |
| 原生互操作 | **C++/CLI**（`MiSmartShareClrWrapper.dll` 2504 类型，`Ijwhost.dll` 存在） | 无 C++/CLI，纯原生进程 + 管道（**无** `Ijwhost.dll`） |
| 额外平台 | 系统工具（Qt `SvrCModule.dll` 21.4 MB、`CleanerEngine`、ICC、OSD、`XaAppStore`） | **miclaw Agent**（`packages/engine*` 1132 模块、MCP/Skills/A2A/云沙箱） |
| 三方 UI 库 | `CommunityToolkit.Mvvm` 8.4、`SharpVectors` 1.8.4、`Emoji.Wpf`、`Typography.OpenFont` | React 18 + Tailwind（无 WPF 依赖） |

## 5.4 原生互联栈差异

### 5.4.1 目录与来源

| 项 | 电脑管家 | 互联服务 |
| --- | --- | --- |
| 位置 | `MiSmartShare/`（917 文件 / **385.1 MB**，含 `Drivers/` 48 个文件＝12 `.sys`＋13 `.inf`、`Assets/` 706） | `resources/native-interconnect/`（175 文件 / **192.8 MB**，**不含任何驱动**：`.sys` 0、`.inf` 0） |
| 打包方式 | 随安装包整体分发（无版本清单） | **npm 制品** `@mi/native-interconnect-win32`，`resources/native-interconnect/win32/manifest.json` 可读 |
| 源码仓库 | `D:\code\XiaomiPCManager2`、`D:\workgroup\XiaomiPCManager2`、`D:\workspace\workspace\MiService`（**三种根**） | `git@git.n.xiaomi.com:pc-continuity/pc-continuity-app.git`（branch `main`，commit `ba379a5f…`） |
| 制品版本 | `MiSmartShareHost.exe` 6.0.0.39；`MiSmartShareDLL.dll` **无版本资源** | `manifest.version = 1.2.0-34`、`windowsVersion = 1.2.0.34`、`fileCount = 171`、`buildDate = 2026-10-21` |
| 入口 | `MiSmartShareHost.exe`（Thrift 服务端） | `runtime/MiPcContinuity.exe`（`entry`），另有 x86 `MiPcContinuityService.exe` |
| 通信协议声明 | 无 | `manifest.protocolVersion = "1.0"` |

> **A/B 级证据**：HC 的 `manifest.json` 直接写明 `@mi/native-interconnect-win32` 是一个独立 npm 制品，
> 由 `pc-continuity-app` 仓库构建、单独版本化（`1.2.0-34`）—— 这与电脑管家"整套一起发版"是根本不同的供应链形态。
> 而 `micont_rtm.dll` / `micontinuity_sdk.dll` 在两边都来自 `…\miconnectBuild\miconnect\native\…`（**同源码，见 [02](02-native-stack.md) §2.2**）。

### 5.4.2 关键二进制

| 二进制 | 电脑管家 | 互联服务 | 变化 |
| --- | --- | --- | --- |
| `micont_rtm.dll` | 5.1.231.10 / 14.45 MB | 6.0.456.10 / 15.06 MB | 升级 |
| `micontinuity_sdk.dll` | 5.1.231.10 / 5.85 MB | 6.0.456.10 / 6.06 MB | 升级 |
| `micont_service.exe` | 5.1.231.10 | 6.0.456.10 | 升级 |
| `MiSmartShareDLL.dll` | 无版本 / 8.32 MB（**无** RPC 宿主/适配器符号） | 1.2.0.34 / 5.47 MB（**含** `continuity_rpc_host`、`QrCodeAdapter` 等） | **结构重写** |
| `MiScreenShare.exe` | 1.0.0.999 / 12.15 MB | 1.0.0.999 / **25.70 MB** | 同版本、体积翻倍，但 **98.9% 增量在 `.rsrc`**（`.text` 仅 +6.2%，符号族持平）→ **资源膨胀**（A 级，见 [07](07-verification-plan.md) §7.3 V3） |
| `miexpress.dll` | 2.3.9.25062400 | 2.6.0.26080700 | 升级 |
| `MiSSO.dll` | 3.0.0.3 | 3.0.0.6 | 升级 |
| `dmsdk.dll` | 1.3.0.0 | 1.3.1.0 | 升级 |
| `MiPcContinuity.exe` | — | 0.20 MB | **仅 HC** |
| `MiSmartShareHost.exe` | 1.68 MB | — | **仅 PC** |
| `dist_clipboard.dll` | — | 2.19 MB | **仅 HC**（剪贴板新实现） |
| `SSO_cef.dll` / `SSO_*` 6 个 | — | 共 4.8 MB（x86） | **仅 HC**（CEF 登录） |
| `libMiPods.dll` / `MiTelephone.dll` / `VirtualCameraSDK.dll` / `SambaServer.exe` / `lyra_dist_*` 5 个 | 有 | — | **仅 PC**（外设/多设备/SMB/分布式文件） |
| 驱动（全装 **13** 个 `.sys` + **14** 个 `.inf`） | 有（虚拟音频/相机/显示（UMDF DLL）/HID/VFS、Realtek BT/WLAN、`netfilter2.sys`） | **0 个** | **仅 PC**（见 [02](02-native-stack.md) §2.7） |

### 5.4.3 `MiSmartShareDLL.dll` 的符号取舍（B 级，字符串子串命中数）

| 能力域关键字 | 电脑管家 | 互联服务 | 判读 |
| --- | ---: | ---: | --- |
| `MiDrop`（文件互传） | 741 | 559 | 保留（HC 精简） |
| `Handoff`（接续） | 415 | 246 | 保留 |
| `NetCollab`（网络协同） | 235 | 97 | 保留 |
| `Lyra`（分布式文件底座） | 935 | 619 | 保留 |
| `ClipboardSync`（剪贴板） | 206 | 69 | 保留 |
| `screenShare` | 128 | 103 | 保留 |
| `DistFile`（分布式文件） | 60 | 37 | 保留 |
| **`Earphone`（耳机）** | **462** | **0** | **裁掉** |
| **`Telephone`（通话协作）** | **71** | **0** | **裁掉** |
| **`NfcShare`（NFC 触碰）** | **41** | **0** | **裁掉** |
| **`CameraCoop`（相机协作）** | **40** | **0** | **裁掉** |
| **`Samba`** | **7** | **0** | **裁掉** |
| `MiPods` | 20 | 1 | 裁掉 |
| **`Miracast`（投屏接收）** | **409** | **4** | **裁掉**（HC 侧只留 4 个残留符号） |
| **`PadShare`（平板协同）** | **210** | **12** | 裁掉（仅留 padExtension 边角；屏幕扩展已于 2026-11-04 移出实现范围，此处仅作证据） |
| **`PadCoop`** | **116** | **5** | 裁掉 |
| `Hotspot` | 11 | 6 | 保留 |
| **`SharedDesktop`（共享桌面）** | **0** | **109** | **新增** |
| **`RecentApps`（最近应用）** | **0** | **50** | **新增** |
| `PadExtension` | 0 | 3 | 新增（少量；仅为能力位/桩，2026-11-04 已移出实现范围） |

> 口径警告：这是**字符串子串命中**，只能说明"该名字是否还在二进制里"，不能证明功能等价（**B/C**）。
> 但 `Earphone 462→0` 这种"整族消失"不是裁剪分支能做到的，是**编译期就移除了代码**。

## 5.5 协议差异

| 维度 | 电脑管家（详见 [03](03-smartshare-rpc.md)） | 互联服务（详见 [../hyperconnect/03-interconnect-rpc.md](../hyperconnect/03-interconnect-rpc.md)） |
| --- | --- | --- |
| 外层编码 | **Apache Thrift** `TBinaryProtocol`（`Thrift.dll` 0.24 / 原生 `apache::thrift`） | 自定义帧 `[uint32 BE len][UTF-8 JSON]` |
| 管道名 | `\\.\pipe\xpm2_mi_smart_share_host_thrift_v1`（固定、无用户隔离） | `\\.\pipe\miclaw-interconnect-<md5(用户名)>` |
| 会话 | 无握手、无 clientName、无版本协商 | `system.handshake`（protocolVersion/clientName/capabilities + 保留 ID） |
| 方法面 | Thrift 3 方法 + 内层 JSON：**`smartshare.*` 273 个 / 36 域** | JSON-RPC 原生：**`interconnect.*` 50 个 + `system.*` 1 个** |
| 事件 | 31 条通配订阅，`smartshare.<域>.event.<名>` | 31 个 `interconnect.*` 事件 + `system.remoteScreenAccessDisabled` |
| 反向调用 | 客户端开 **两条** 回调管（`xpm2_mi_smart_share_callback_thrift_pcm2_*`、`mi_pc_ui_business_callback_thrift_*`，16 实例，后者带 token） | 单一双向管道（原生侧 `continuity-runtime` 上线，同一连接反向调用） |
| 并发 | 连接池 4 条 × 连接内串行（Thrift 有序） | 单管道多路复用（`id` → pending） |
| 超时 | 全局 10 s（`disableMiContRuntime` 35 s）+ 连接失败退避 30 s | QUERY 15 s / COMMAND 30 s / TASK 60 s / HELLO 10 s / PING 5 s |
| 心跳 | 无 | 常量定义 15 s 心跳 + 5 min 静默（Electron 侧未实现） |
| 方法数比例 | 273 : 50 ≈ **5.5 : 1** | — |

**残留的"同源痕迹"**：两边都是"命名管道 + JSON 业务载荷 + 客户端反向服务端收事件"，
`{id, method, params}` / `{result|error}` / `{method, params}` 三件套语义一致（**A/B**）。
所以协议换代的**真实工作量**在"编解码 + 会话 + 并发模型"，不在业务消息结构。

## 5.6 功能能力矩阵（互联部分）

图例：✅ 有明确实现证据（方法名/符号/契约）｜◐ 有残留/部分｜❌ 无｜— 不适用。
"PC" = 电脑管家，"HC" = 互联服务。

| 能力 | PC | 证据（PC 侧） | HC | 证据（HC 侧） |
| --- | :-: | --- | :-: | --- |
| 设备列表/当前设备切换 | ✅ | `connection.getDeviceList/connectDevice/switchDeviceList`、`deviceCenter.getDeviceList` | ✅ | `interconnect.listDevices` / `switchDevice` |
| 设备置顶/移除 | ✅ | `devicepin.setDevicePinned/getPinnedDevices/clearLocalPinnedDevices` | ✅（移除）/❌（置顶） | `removeDevice`；无 pin 方法 |
| 扫码添加设备 | ✅ | `shareSearch.open/init`（+ `qrencode.dll`） | ✅ | `requestAddDeviceQr` / `addDeviceQrStatusChanged` |
| 响铃找设备 | ✅ | `deviceRing.startRingingDevice/stopRingingDevice` | ✅ | `ringDevice` / `stopRing` |
| 文件互传（MiDrop） | ✅ | `midrop.createSendTask/receiveTask/cancelTask/task.progress.get` | ✅ | `sendFileTransfer` / `respondToTransfer` / `transferProgress` |
| 热点中转确认 | ◐ | `netcollab.connectWithMode` + `lowPowerNotification.*` | ✅ | `transferHotspotConfirmRequired` / `respondToHotspotConfirm` |
| 共享桌面（协同） | ✅ | `desktop.open/close/clearTaskbar/getShortcutKey/setTrackParameter` | ✅ | `openSharedDesktop` / `activateSharedDesktop` / `disconnectSharedDesktop` |
| 扩展屏/副屏（padshare；**已移出实现范围 2026-11-04，以下为逆向证据**：依赖 UMDF/IddCx 驱动，存在电脑崩溃风险，暂不考虑） | ✅ | `padshare.share.start/takeOver`、`padshare.coop.setMonitorPosition`、驱动 `VirtualDisplayDriver`（UMDF/IddCx）、`SetDisplayConfig`×14 | ❌ | 只剩**契约残留**（`padExtensionStatusChanged`、`updateScreenExtensionSidebarPosition`、`openNativePanel("padExtension")`）：原生侧是 `padExtension is not implemented yet` 桩、包内无任何驱动、无 `SetDisplayConfig`/`SwDeviceCreate`；两台在线平板的能力位 `padExtension:false` 令按钮置灰 → **扩展屏实际由电脑管家实现**（[08](08-v1-v2-execution-report.md) §8.2.4）。注：`padshare.share.*` 现在只服务键鼠共享 |
| 投屏接收（Miracast） | ✅ | `miracast.start/stop/switchMode/inputVerifyCode/updateDriver` | ❌ | 符号仅 4 个残留 |
| 最近应用接续 | ◐ | `handoff.openRelayApp/openSubMirror/downloadApp`（接续族） | ✅ | `getRecentApps` / `openRecentApp` / `disconnectRecentApp` |
| 剪贴板同步 | ✅ | `relayBox.clipboardSync.*`（21 个方法） | ✅ | `capabilities.clipboard` + `dist_clipboard.dll` |
| 网络协同/热点共享 | ✅ | `netcollab.connect/disconnect/getAutoConnectCar/setAutoConnectCar` | ✅ | `requestHotspot` / `disconnectHotspot` / `enableHotspotAutoConnect` |
| 键鼠共享 | ✅ | `padshare.mouseTrigger.*`、`VirtualHID.sys` | ✅ | `capabilities.keyboardMouseShare` |
| 耳机（TWS/降噪/通透） | ✅ | `earphone.devices.*` 22 个方法、`libMiPods.dll` | ❌ | `Earphone` 符号 0 |
| 通话协作（接听/挂断/转接） | ✅ | `telephoneCooperation.*` 12 个方法、`MiTelephone.dll` | ❌ | `Telephone` 符号 0 |
| NFC 触碰传文件 | ✅ | `nfcShare.receiveTouchFiles/rejectTouchFiles` | ❌ | `NfcShare` 符号 0 |
| 分布式相机 | ✅ | `cameraCooperation.*`、`MiDistributedCameraBroker.exe`、虚拟相机驱动 | ◐ | `capabilities.distributedCamera`（能力位在，无驱动/无符号） |
| 平板协同（padshare/padcoop） | ✅ | `padshare.coop/share/dragdrop` 共 35 个方法 | ❌/◐ | `PadShare` 12、`PadCoop` 5（残留） |
| SMB 远程文件管理 | ✅ | `SambaServer.exe`（15.46 MB）+ `SMBLibrary` 619 类型 + `dokan2.dll` | ❌ | `Samba` 符号 0，无二进制 |
| 分布式文件（Lyra/虚拟盘） | ✅ | `lyra_dist_*` 5 个 dll、`VirtualFileSystem2.sys`、`distributedFile.server.init/enable` | ◐ | `Lyra` 619 个符号（底座在），无 VFS 驱动 |
| 应用接续/跨端打开 | ✅ | `handoff.*` 15 个方法、`dist_handoff_srv.dll` 7.66 MB | ✅ | `openRecentApp`、`Handoff` 246 个符号 |
| 账号（登录/登出/同账号判定） | ✅ | `miAccount.login/logout/getLoginStatus/openWebsite`、`MiSSO.dll` 3.0.0.3 | ✅ | `login` / `logout` / `syncAccount`、`MiSSO.dll` 3.0.0.6、CEF 登录 |
| 特性开关 | ✅ | `featureSettings.*` 7 个方法 | ✅ | `getFeatureSettings` / `setFeatureSetting` |
| 环境自检/服务修复 | ✅ | `checkEnv`（PC 由 `serviceChecker.repairService` + `CheckEnv` 页） | ✅ | `checkEnv` |
| 更新 | ✅ | `update.checkUpdateInfo/requestPackege/installPackege` | ✅ | `checkUpdate`（task） |
| 埋点 | ✅ | `onetrack.*` + `privacy.set_tracking`（双写） | ✅ | `interconnect.analytics.*` |
| IoT 模块 | ✅ | `iot.get.module.*`、`mi_pc_iot_thrift`（**无服务端：客户端孤儿端点**，见 [08](08-v1-v2-execution-report.md) §8.3） | ❌ | 无 `iot.*` |
| CLI 入口 | ✅ | `xpmcli.exe` → `xpm2_client_command_thrift_v1`（38 条映射） | ❌ | 无 |
| Agent / MCP / Skills | ❌ | — | ✅ | `packages/engine*` 1132 模块、`resources/SKILLs/` |

**计数对照**：PC 侧 `smartshare.*` 273（宿主）/ 191（客户端调用）↔ HC 侧 `interconnect.*` 50。
能力项上，HC 保留的是 **互传、共享桌面、最近应用、剪贴板、网络协同/热点、键鼠、账号、特性开关、更新**，
明确放弃的是 **耳机、通话、NFC、分布式相机、平板协同、Miracast 接收、SMB、虚拟盘/VFS**。

## 5.7 设备模型差异

| 项 | 电脑管家 | 互联服务 |
| --- | --- | --- |
| 设备类型 | **5 类**：手机 / 平板 / 电视 / 车机 / 耳机（各一个 XAML 页） | **2 类**：`phone` / `pad` |
| 能力位 | 分散在 `featureSettings` + 各域方法 | 统一 `capabilities` 对象（`fileTransfer`/`sharedDesktop`/`screenMirroring`/`networkCollaboration`/`keyboardMouseShare`/`hotspot`/`clipboard`/`recentApps`/`distributedCamera`/`padExtension`） |
| 设备标识 | `SmartShareDevice`（`ParseDevice`，含 `deviceId`/`model`/`battery` 等） | `id`/`uniDid`/`modelCode`/`modelName`/`marketName`/`buildRegion`/`osVersion`/`connectionType` |
| 历史设备 | `devicepin.getPinnedDevices`（置顶） | `DeviceHistoryStore`（历史 + 选中态） |
| 电量 | `deviceInfo.getDeviceBatteryLevel` | 未在契约中（渲染层从设备对象取） |

## 5.8 UI 差异

| 项 | 电脑管家 | 互联服务 |
| --- | --- | --- |
| 壳形态 | WPF 桌面窗口（可拖动/托盘/自绘弹窗） | 无边框 Electron 窗口（网页自绘标题栏） |
| 主界面 | `ControlCenterWindow`（WPF，18 个 XAML） | React SPA（单 chunk 9 MB） |
| 设备页 | 5 个（Phone/Pad/TV/Car/Earphone）+ PadShare 2 个教学页 | 设备列表 + 添加设备对话框 |
| 投屏相关窗口 | 5 个（模式选择/窗口选择/验证码/驱动更新/冲突提示） | 无（HC 不做 Miracast） |
| 通知 | 6 个 WPF 通知控件（音频分享/耳机/通话/提示） | 系统通知 + 渲染层 `notify.*` |
| 设置的落点 | WPF 设置页 + WebView 设置页（双套） | 单一 React 设置页 |
| 主题 | `darktheme.xaml` / `lighttheme.xaml` 两套资源字典 | CSS 变量/Tailwind |
| 额外窗口 | — | 登录、AI 搜索、文件信息、文件传输、会议、截图浮层、自适应通知 |

## 5.9 相同点（别只盯着差异）

1. **底层 SDK 同源**：`micont_rtm` / `micontinuity_sdk` 编译自同一 `miconnect` 源码树。
2. **业务层同源**：`MiScreenShare` 的 `screencast/pipe/onetrack` 子目录、`MiDropTransfer` 的
   `TimiSDK/pipe2/IPC` 基座都在两边出现（同一 `MiService` 仓库的组件）。
3. **三方件几乎一致**：FFmpeg 5.1.git 全族（`avcodec 60.36.100` 等）、`libmirror 3.0.5091811`、
   `PPCS_API`、`sqlite3 3.31.1`、`SDL2`、`libsodium 1.0.17`、`log4cplus`、`MIPrivacyAgreement`、`PrivacyAuthorization`。
4. **隐私合规件一致**：`MIPrivacyAgreement.dll 1.0.0.3` + `PrivacyAuthorization.dll 1.0.0.26` 两边同版本。
5. **消息语义一致**：`{id, method, params}` 请求 / `{result|error}` 响应 / `{method, params}` 事件。

## 5.10 对 `MiHome` 项目的可利用结论

（仓库里已有 `src/MiHome.Interconnect`、`src/MiHome.HyperConnect` 的重写产物，以下只列**新增**可用信息）

| 结论 | 用法 |
| --- | --- |
| HC 原生栈是 npm 制品 `@mi/native-interconnect-win32` 1.2.0-34 | 可用 `manifest.json` 的 `sha256`/`fileCount` 做**版本探测**，比读 PE 版本更可靠 |
| PC 侧 `smartshare.*` 273 个方法名 | 可作为"能力字典"，补齐 HC 契约里缺失的能力项（尤其 handoff/padshare/netcollab） |
| 两边事件命名规律（`<域>.event.<名>`） | 事件名可直接按前缀族生成，不必逐个枚举 |
| `CallbackBridge` 的"客户端当服务端 + 随机 nonce 管道" | 是 HC 单管道多路复用的**替代实现**，可作 fallback 设计参考 |
| 驱动清单（PC 的 13 个 `.sys` + 14 个 `.inf`，含 `Display/` 的 UMDF 显示驱动） | 仅作逆向证据：屏幕扩展已于 2026-11-04 移出实现范围（依赖驱动、存在电脑崩溃风险，暂不考虑） |

## 5.11 未决与风险

| 项 | 风险 | 下一步 |
| --- | --- | --- |
| ~~HC 扩展屏是否**运行期下载驱动**~~（**屏幕扩展已移出实现范围 2026-11-04，以下为逆向证据**：驱动层存在电脑崩溃风险，暂不考虑） | **已收敛（A 级）**：除"包内 `.sys`/`.inf` 0 个、原生 85 + JS 1667 个文件对安装关键字全 0"外，又补了三条——① HC 启动 GUI 与交互尝试期 `drivers`/`DriverStore`/PnP/`setupapi.dev.log` **零变化**；② `padExtension` 在 `MiSmartShareDLL.dll 1.2.0.34` 里是"未实现"桩；③ `setupapi.dev.log` 原文确认安装链由电脑管家安装器执行（`devcon install …Root\XiaomiBusEnumerator` + `pnputil /add-driver …VirtualDisplayDriver.inf`） | **H1/H2 排除、H4（电脑管家侧实现）为唯一实现方**；仅作证据保留，不再作为待办（`HC-only` 闭环不再执行，[08](08-v1-v2-execution-report.md) §8.2.4） |
| ~~PC `mi_pc_iot_thrift` 服务端~~ | **已关闭**：555 个 PC 二进制 + 142 个 `MiService` 二进制穷举无原生实现，运行期无该管道 | 判定"客户端孤儿端点"（[08](08-v1-v2-execution-report.md) §8.3） |
| ~~`MiScreenShare.exe` 体积翻倍（12.15→25.70 MB）~~ | **已消歧（A 级）**：`.rsrc` 占增量 98.9%，`.text` +6.2% | 已关闭；可选子项：解包 `ZIPRES`/`RCDATA` 看资源内容（[07](07-verification-plan.md) §7.3 V3-b） |
| `binary-matrix.csv` 同名多行 | 统计易误算 | 按 `name` 去重后是 60 个唯一组件 |
| 功能等价性 | 符号/方法名 ≠ 行为一致 | 只能运行期验证（[07](07-verification-plan.md) §7.3 V5） |

## 5.12 一页速查

```
电脑管家 6.0.0.39                         互联服务 2.0.3.566
──────────────────────────────────────── ────────────────────────────────────────
.NET 8 WPF + WebView2 (React 1.71.0)     Electron 33+ (React 单 chunk)
XiaomiPCManager.dll 27.3MB / 1896 类型    hyperConnect.exe 204MB / 1665 TS 模块
MiSmartShare/ 385MB（Drivers/ 48 文件）  native-interconnect/ 193MB（无驱动）
MiSmartShareHost.exe 1.68MB（Thrift）     MiPcContinuity.exe 0.20MB（JSON-RPC）
Thrift TBinaryProtocol + JSON 信封         JSON-RPC 2.0 纯 JSON 帧
xpm2_mi_smart_share_host_thrift_v1        \\.\pipe\miclaw-interconnect-<md5(user)>
smartshare.* 273 方法 / 36 域             interconnect.* 50 方法 / 1 system.*
micont_rtm 5.1.231.10                     micont_rtm 6.0.456.10（同源码新构建）
MiSmartShareDLL 无版本 8.32MB             MiSmartShareDLL 1.2.0.34 5.47MB（含 RPC 宿主）
共享桌面 无 / 耳机 462 / 平板 210         共享桌面 109 / 耳机 0 / 平板 12
文件级共享 0 个（仅 vcruntime140 换路径）
```
