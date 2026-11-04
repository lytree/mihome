# 2. 原生二进制清单


> **路径提示（2026-11-04）**：文中 `_re/HyperConnect/...` 已重建到 `_re/HyperConnect/2.0.3.566/`（8,650 文件 / 1,056.32 MB，见 [README](README.md) 与 [00-re-index.md](00-re-index.md) §0.4.1）。

路径：`resources/native-interconnect/win32/`（x64）；`win32/x86/` 是 32 位辅助组件（SSO、服务安装器）。
`_re/HyperConnect/2.0.3.566/03-bin/` 顶层复制的 **25 个**原生文件（2026-11-04 补入安装目录的 `MiSmartShareDLL.dll`），在
`04-decompiled/` 里各自都有 `<name>.c`（2026-11-04 批次形态与旧批次不同，见
[00-re-index.md](00-re-index.md) §0.3 的口径说明）。安装目录下 dll/exe/node 共 86 个 / 168.8 MB，
取舍理由与逐文件覆盖度见 [00-re-index.md](00-re-index.md) §0.3 / §0.5。`MiSmartShareDLL.dll` 本批次已从安装目录**复制**补入并完成全量反编译（见 §2.1 与该行依据）。


> 旧批次的 14 个 = 11 个原生二进制 + 3 个 N-API 插件（`datastorage-addon.node`、
> `platform-native-addon.node`、`file-transfer-permission-addon.node`）；2026-11-04 批次为 25 个目标（含补入的 `MiSmartShareDLL.dll`）。
> `_re/HyperConnect/2.0.3.566/03-bin/ida-db/<名字>/` 下是 IDA 数据库（`.id0/.id1/.id2/.nam/.til`
> + 二进制副本 + `log.txt`，可复跑）；可读产物在 `_re/HyperConnect/2.0.3.566/04-decompiled/`
> （本批次只有 `<name>.c` + `<name>.ida.log` + `<name>.stdout.log`，没有旧册说的
> `.strings.txt` / `.info.json`）。下表里的 `storage.lyra` 是安装目录中的配置，
> **不在**这 14 个抽取件里。

## 2.1 核心

| 文件 | 体积 | 判断职责 | 依据 |
| --- | ---: | --- | --- |
| `micont_service.exe` | 47 KB | **Windows 服务外壳**："XiaoMi Continuity Service"，注册/启停服务，内部加载 `micont_rtm.dll`，服务名 `micont_service`，注册表 `Software\MI\MiContService`，支持 `/service`、`/restart` | 字符串：`Service installed successfully`、`StartServiceCtrlDispatcherA`、`RtmBinder@micont`、`RtmEnv@env` |
| `micont_rtm.dll` | 15.8 MB | **互联运行时**（Real-Time Messaging / RTM）：账号态、设备发现、会话与通道管理 | 导出 `micont::RtmEnv`、`RtmBinder`、`OnUserLogOn/Off`；PDB `svc\micont_service.pdb` |
| `micontinuity_sdk.dll` | 6.35 MB | **互联 SDK**：协议编解码、设备能力协商、文件/剪贴板/通知/投屏通道 | 13140 个函数、28k 字符串；含 `storage.lyra` 配置；被 addon 与 `MiPcContinuity.exe` 引用 |
| `MiPcContinuity.exe` | 206 KB | 原生宿主入口（`pc-continuity-app\src\MiPcContinuity`），做自检：`overallError / markerError / miConfigError / appPathsError / shellExtensionError / micontServiceError` | 日志字符串与 PDB 路径 |
| `MiScreenShare.exe` | 26.9 MB | 投屏/扩展屏 UI 进程（Qt/DuiLib 风格），自带 FFmpeg（**屏幕扩展已 2026-11-04 移出范围，本行为产物证据**） | 体积 + `Assets/pop_window`、`dragdrop` 资源 |
| `libmirror.dll` (+`avcodec/avformat/swscale/...`) | 1.1 MB | 镜像（投屏）编解码与渲染管线 | FFmpeg 依赖、`SDL2.dll`、`D3DX9_43.dll` |
| `MiDropTransfer.dll` | 1.55 MB | **文件互传**（MiDrop）传输引擎 | 与 `MiDropShellExt.dll`、`sqlite3_x64.dll` 同目录 |
| `MiDropShellExt.dll` | 73 KB | 资源管理器右键"发送到手机"扩展 | `wkernel` 菜单扩展资源 |
| `MiSmartShareDLL.dll` | 5.7 MB（5,739,608 B） | **互联 JSON-RPC 宿主 + 跨端共享**：内嵌 `continuity_rpc_host` 模块（`rpc_host.cpp`、`EventBus.cpp` 与 10 个 Adapter），通过 `\\.\pipe\miclaw-interconnect-*` 与主进程双向 JSON-RPC；同时承载剪贴板/拖拽/最近文件 | **2026-11-04 已实测复核**：源 `C:\Program Files\MI\HyperConnect\2.0.3.566\resources\native-interconnect\win32\MiSmartShareDLL.dll`，SHA-256 `2CB0E0…9F6F79`，复制后哈希一致；IDA 全量反编译 **26,226 函数 / 0 失败**（`04-decompiled/MiSmartShareDLL.c`），唯一含 76 条 `interconnect.*` 字符串的二进制，45 个不同方法/事件名；依据见 §2.4 |
| `PPCS_API.dll` | 308 KB | 对端连接协议栈（PPCS = P2P connection service） | 被 `micontinuity_sdk` 引用 |
| `ConcurrentSession.dll` | 319 KB | 并发会话（多窗口/多任务会话隔离） | 与 `tray`、`file-transfer-permission-addon` 同域 |
| `storage.lyra` | 14 KB | 原生侧配置（SQLite/键值） | 与 `micont_service.exe` 字符串同名 |

> **`MiSmartShareDLL.dll` 的导入依赖（2026-11-04 只读 import 表，未乱拷）**：
> 共 53 个导入 DLL。非系统依赖里**已在 `03-bin/` 的**有 `ConcurrentSession.dll`、
> `dist_clipboard.dll`、`micontinuity_sdk.dll`、`MiDropTransfer.dll`、`miexpress.dll`、`RadioOpt.dll`；
> 安装目录同目录**存在但本批次未收录**的有 `exiv2.dll`（约 2.9 MB，图片/媒体元数据）与
> `LIBEAY32.dll`（约 2.1 MB，OpenSSL 旧版）——两者都不是互联协议必需，
> 只有做图片/媒体元数据或 TLS 复现时才需要补。

## 2.2 支撑

| 文件 | 用途 |
| --- | --- |
| `SSO_SDK.dll` / `MiSSO.dll` / `miss.dll` / `MiSSO` 系列 | 小米账号 SSO（x86，登录页由其驱动） |
| `MiPcContinuityService.exe` / `SystemControlService.dll` / `AIotExService.dll` | 服务与系统控制（x86） |
| `OneTrackDll.dll`、`OneTrackService.dll` | 埋点上报 |
| `PrivacyAuthorization.dll`、`MIPrivacyAgreement.dll` | 隐私协议授权 |
| `qrencode.dll` | 扫码配对 |
| `RadioOpt.dll`、`RealtekBTXiaomi.dll`、`QcBtWrapper.dll` | 蓝牙（靠近发现/热点） |
| `IoTApi.dll`、`miexpress.dll`、`mtp.dll`、`exiv2.dll`、`sharp` | 设备 API、MTP、图片/媒体元数据 |
| `log4cplus.dll`、`libcurl*.dll`、`libsodium.dll`、`libssh2.dll` | 日志、HTTP、加密、SSH 隧道 |

## 2.3 N-API 插件（Electron 侧）

| 插件 | 职责 |
| --- | --- |
| `platform-native-addon.node` | 平台能力：系统信息、托盘、窗口、权限、蓝牙/热点、隐私协议、Looking-Glass 等（1003 个函数，导入 `DwmSetWindowAttribute`/`NetUserGetInfo`/`RegGetValueW` 等） |
| `datastorage-addon.node` | SQLite/键值持久化（`better-sqlite3` 之外的原生存储） |
| `file-transfer-permission-addon.node` | 文件传输权限（系统目录访问、授权对话框） |

## 2.4 函数级映射（键鼠共享 / 跨设备剪切板，2026-11-04 实测）

产物：`_re/HyperConnect/2.0.3.566/04-decompiled/MiSmartShareDLL.c`（26,226 个函数，IDA 9.3 全量）。
函数名来自 Hex-Rays 的 `sub_*`（无 PDB），映射依据是函数内**日志字符串/源码路径**与 vtable 同域证据，属 **A/B 级**（见 [00-re-index.md](00-re-index.md) §0.7）。

### 2.4.1 键鼠共享（走 `screen_share` 管道 + 协同 protobuf，不是 `interconnect.*`）

| HC 方法面 | 原生函数 | 证据 |
| --- | --- | --- |
| 特性键 `keyboardMouseShare`（能力位枚举 → 键名） | `sub_180166AA0`（返回 `fileTransfer/sharedDesktop/networkCollaboration/keyboardMouseShare/hotspot/clipboard/recentApps/distributedCamera/padExtension/unknown`） | 同一函数内的 10 个字面量 |
| `interconnect.getFeatureSettings` / `interconnect.setFeatureSetting` | `sub_18018FF40`（`InterconnectAdapter::Register`，日志 `7 core handlers registered`） | 该函数体内 9 条 `interconnect.*` 字面量含这两条 |
| 共享开关 / 状态 | `sub_1802960F0`（`com.mi.aiot.ShareSwitch`）、`sub_1802963C0`（`ShareStateChange`） | protobuf 类型名字面量 |
| 鼠标控制消息 | `sub_180292650`（`com.mi.aiot.MouseTransfer`）、`sub_180294E40`（`MouseCursorControl`）、`sub_18028A590`（`MousePointerChangeMessageHandler` 收包） | 类型名 + 处理器日志 |
| 鼠标事件转发（本机 → 远端） | `sub_180116160` | 日志 `[screen_share][pipe_server_handler] Transit mouse message to remote device, type ` |
| 拖拽 / 共享开始结束 | `sub_1802943D0`（`DragDrop`）、`sub_180292090`/`sub_180292150`（`ShareRequest`/`ShareResponse`）、`sub_180294BC0`（`ShareExit`）、`sub_180294C80`（`ShareInterruptControl`） | protobuf 类型名字面量 |

> 结论：键鼠共享的**实际入口是 `screen_share` 管道处理器 `sub_180116160`**，方法面只有特性开关
> （`keyboardMouseShare`），没有独立的 `interconnect.*` 方法；鼠标/拖拽/开关消息全部走 `com.mi.aiot.*`
> 二进制 protobuf，键盘本身在本 DLL 里没有独立消息类型（只有 `keyboardMouseShare` 这个特性键）。

### 2.4.2 跨设备剪切板（本机服务回调 + `ClipData` protobuf）

| HC 方法面 | 原生函数 | 证据 |
| --- | --- | --- |
| 对外导出：创建剪贴板业务 | `CreateClipboardSyncBusiness`（导出） | 导出表 |
| 对外导出：刷新剪贴板 UI | `SetClipboardSyncUI`（导出） | 导出表 |
| `Init` / `Unint`（生命周期） | `sub_18005B510` / `sub_18005BD00` | `ClipboardSyncServiceMgr::Init` / `::Unint` 日志 |
| `HandleSetClipBoardSyncSwitch` / `HandleGetClipBoardSyncSwitch` | `sub_18005CAD0` / `sub_18005CC70` | 方法名日志 |
| `HandleCancelPaste` / `HandleStopReciveFile` | `sub_18005C390` / `sub_18005C0A0` | 方法名日志 |
| `HandleSyncProgress` / `HandleDisableClipBoardSyncTipMsg` | `sub_18005BE50` / `sub_18005C8E0` | `HandleSyncProgress - seq_id=`、`HandleDisableClipBoardSyncTipMsg - User closed tip message` |
| `OnLocalClipUpdated`（本机复制 → 发送） | `sub_18005D730` | 方法名日志 |
| `OnRemoteClipReceived`（远端剪贴板 → 写入本机） | `sub_18005E610` | 方法名日志 |
| `OnDeviceOnline` / `OnDeviceOffline` | `sub_18005CE00` / `sub_18005D360` | 方法名日志 |
| 传输进度 / 完成 / 错误 | `sub_18005E900` / `sub_18005F390` / `sub_18005F960` / `sub_1800600D0` | `OnTransferStart/Progress/Complete/OnError` 日志 |
| 剪贴板开关的配置读取 | `sub_1801BBE80`（`SettingsAdapter` 的 `settings.get`） | 返回 `clipboardSyncEnabled`；源码路径 `adapters\SettingsAdapter.cpp` |
| 剪贴板内容协议 | `sub_180293460`（`com.mi.aiot.ClipData`）、`sub_180292F10`（`ClipData.File`） | protobuf 类型名字面量 |

> 结论：剪贴板同步的**实际入口是导出函数 `CreateClipboardSyncBusiness` + `ClipboardSyncServiceMgr::Init`**，
> 对外开关读取走 `settings.get` 的 `clipboardSyncEnabled`；没有 `interconnect.*` 方法。
> `dist_clipboard.dll` 是它的系统剪贴板后端（本 DLL 的导入表里有）。

## 2.5 宿主启动 / 重启策略（`nativeHostLauncher.ts`）

- `binaryPath` 不存在 → 仅告警、不启动（便于无原生环境的开发）。
- `spawn(binaryPath, args, { cwd: dirname(binaryPath), stdio:["ignore","pipe","pipe"], env: {...process.env, ...extra} })`；
  stdout/stderr 打日志；诊断环境变量只记录 `MICLAW_INTERCONNECT_SOCK`、`MICLAW_INTERCONNECT_NATIVE_HOST`。
- 崩溃重启：退避表 `[1s, 2s, 5s, 10s, 30s]`，`maxRestarts` 默认 **5**；`shouldRestart(reason)` 可被策略覆盖
  （`reason` 取值：`spawn-throw` / `error` / `exit` / `delayed-restart`）。
- `restartCount` **不会随稳定运行清零**（代码里没有"存活超过 N 秒就重置"的逻辑），
  所以这 5 次额度是整个进程生命周期的总量；耗尽后只打 `giving up after restart limit reached`。
- `stop()` 会把 `stopped` 置真，此后 `start()` 直接返回（**不可复用**同一实例，重启应用需新建 launcher）；
  `stopMonitoring(reason)` 只摘监听、不杀子进程（用于"重启外壳但不重启原生宿主"）。
- `cwd` 取 `dirname(binaryPath)`：Windows 盘符路径走 `path.win32` 分支（避免 `PATH` 解析差异）；
  `stdio` 为 `["ignore","pipe","pipe"]`，stdout/stderr 逐行打 `[native-host stdout|stderr]` 日志。
