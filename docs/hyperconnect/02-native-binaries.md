# 2. 原生二进制清单

路径：`resources/native-interconnect/win32/`（x64）；`win32/x86/` 是 32 位辅助组件（SSO、服务安装器）。
`_re/HyperConnect/03-bin/` 抽取了与互联直接相关的 **14 个**文件并做了 IDA 分析
（安装目录下 dll/exe/node 共 86 个 / 168.8 MB，取舍理由与逐文件覆盖度见
[00-re-index.md](00-re-index.md) §0.3）。

> 这 14 个 = 11 个原生二进制 + 3 个 N-API 插件（`datastorage-addon.node`、
> `platform-native-addon.node`、`file-transfer-permission-addon.node`）。
> `03-bin/` 里的 `.i64` 是 IDA 数据库（可复跑），可读产物在 `04-decompiled/`
> （`.strings.txt` / `*.c` / `.info.json`）。下表里的 `storage.lyra` 是安装目录中的配置，
> **不在**这 14 个抽取件里。

## 2.1 核心

| 文件 | 体积 | 判断职责 | 依据 |
| --- | ---: | --- | --- |
| `micont_service.exe` | 47 KB | **Windows 服务外壳**："XiaoMi Continuity Service"，注册/启停服务，内部加载 `micont_rtm.dll`，服务名 `micont_service`，注册表 `Software\MI\MiContService`，支持 `/service`、`/restart` | 字符串：`Service installed successfully`、`StartServiceCtrlDispatcherA`、`RtmBinder@micont`、`RtmEnv@env` |
| `micont_rtm.dll` | 15.8 MB | **互联运行时**（Real-Time Messaging / RTM）：账号态、设备发现、会话与通道管理 | 导出 `micont::RtmEnv`、`RtmBinder`、`OnUserLogOn/Off`；PDB `svc\micont_service.pdb` |
| `micontinuity_sdk.dll` | 6.35 MB | **互联 SDK**：协议编解码、设备能力协商、文件/剪贴板/通知/投屏通道 | 13140 个函数、28k 字符串；含 `storage.lyra` 配置；被 addon 与 `MiPcContinuity.exe` 引用 |
| `MiPcContinuity.exe` | 206 KB | 原生宿主入口（`pc-continuity-app\src\MiPcContinuity`），做自检：`overallError / markerError / miConfigError / appPathsError / shellExtensionError / micontServiceError` | 日志字符串与 PDB 路径 |
| `MiScreenShare.exe` | 26.9 MB | 投屏/扩展屏 UI 进程（Qt/DuiLib 风格），自带 FFmpeg | 体积 + `Assets/pop_window`、`dragdrop` 资源 |
| `libmirror.dll` (+`avcodec/avformat/swscale/...`) | 1.1 MB | 镜像（投屏）编解码与渲染管线 | FFmpeg 依赖、`SDL2.dll`、`D3DX9_43.dll` |
| `MiDropTransfer.dll` | 1.55 MB | **文件互传**（MiDrop）传输引擎 | 与 `MiDropShellExt.dll`、`sqlite3_x64.dll` 同目录 |
| `MiDropShellExt.dll` | 73 KB | 资源管理器右键"发送到手机"扩展 | `wkernel` 菜单扩展资源 |
| `MiSmartShareDLL.dll` | 5.7 MB | **互联 JSON-RPC 宿主 + 跨端共享**：内嵌 `continuity_rpc_host` 模块（`rpc_host.cpp`、`EventBus.cpp` 与 10 个 Adapter），通过 `\\.\pipe\miclaw-interconnect-*` 与主进程双向 JSON-RPC；同时承载剪贴板/拖拽/最近文件 | 字符串里有源码路径 `src\MiSmartShareDLL\continuity_rpc_host\{rpc_host,EventBus}.cpp`、`adapters\{QrCode,Account,Device,File,Interconnect,InterconnectNotifyBridge,SharedDesktop,SharedDesktopTaskScheduler,Settings,Continuity}Adapter.cpp`、`[ContinuityRpcHost] All adapters installed`、`system.handshake`、`mi_ipc::MiIpcClient::performHandshake`、`\\.\pipe\miclaw-interconnect-` |
| `PPCS_API.dll` | 308 KB | 对端连接协议栈（PPCS = P2P connection service） | 被 `micontinuity_sdk` 引用 |
| `ConcurrentSession.dll` | 319 KB | 并发会话（多窗口/多任务会话隔离） | 与 `tray`、`file-transfer-permission-addon` 同域 |
| `storage.lyra` | 14 KB | 原生侧配置（SQLite/键值） | 与 `micont_service.exe` 字符串同名 |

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

## 2.4 宿主启动 / 重启策略（`nativeHostLauncher.ts`）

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
