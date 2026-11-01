# 1. 总体架构（小米电脑管家 6.0.0.39）

## 1.1 技术栈

| 层 | 实现 | 证据 |
| --- | --- | --- |
| 入口 | `XiaomiPCManager.exe`（.NET **apphost**，非托管壳，0.33 MB） | 字符串含 `XiaomiPCManager.dll`、`.NET Runtime`、`You must install .NET Desktop Runtime…`、`Dotnet path: [%s]`、`apphost.pdb` —— **A/C** |
| 主程序 | `XiaomiPCManager.dll`，**.NET 8 WPF**（1896 个类型、604 个反编译文件、主程序 39 个 XAML；全树 48，含 `XiaomiClipboard` 的 9 个） | 引用 `PresentationFramework`/`PresentationCore`/`WindowsBase`/`System.Xaml`、`Microsoft.Web.WebView2.Wpf`、`CommunityToolkit.Mvvm`、`SharpVectors`、`Emoji.Wpf`、`Thrift`（程序集引用表）—— **A** |
| Web 页面 | `dist/`：React SPA（`static/js/main.js` 3.1 MB，`index.html` `data-ver="1.71.0"`，标题「小米电脑管家」） | `dist/index.html` 明文 —— **A** |
| WebView 桥 | `XiaomiPCManager2.WebViewContracts.dll`（102 类型：`JsRequest`/`JsResponse`/`WebIntent`/设置存储）+ `XiaomiPCManager2.WebView` | 反编译源码 —— **A** |
| 原生互联桥 | `MiSmartShare\MiSmartShareClrWrapper.dll`（**C++/CLI**，2.5 k 类型，含 33 个 `*Wrapper`：`MiDropBusinessCLRWrapper`、`MiracastWrapper`、`ClrClipboardSyncWrapper`、`EarphoneBusinessWrapper`、`PadCoopWrapper`、`TelephoneCooperationWrapper`、`CameraCooperationWrapper`、`NFCShareBusinessCLRWrapper`、`NetCollabBusinessCLRWrapper`、`DistFileBusinessCLRWrapper`、`CLRHandoffWrapper`、`CLRDesktopManagerWrapper` …） | `ilspycmd -l c` 类清单 + 反编译 —— **A/B** |
| 互联宿主 | `MiSmartShareHost.exe`（C++ Thrift 服务端） | 字符串 `xpm2_mi_smart_share_host_thrift_v1`、`[MiSmartShareHost] startup complete; Thrift pipe is listening, pid={}` —— **B** |
| RPC 框架 | **Apache Thrift**（托管侧 `Thrift.dll` 0.24，`TBinaryProtocol` + `TBufferedTransport` + 自定义 `AsyncNamedPipeTransport`；原生侧 `apache::thrift::TThreadedServer` + `TPipeServer`/`TNamedPipeServer`） | `UiBusinessRpcClient.cs`、`XiaomiHost.exe` 里的 `thrift::apache` 符号 —— **A/B** |
| 服务进程 | `XiaomiService.exe`（Windows 服务，原生 C++：`UiServiceProcessor`、`HostProcessLauncher`）、`XiaomiHost.exe`（原生 C++：`UiBusinessProcessor`） | 符号 + 管道字符串 —— **B** |

> 注意：主程序**没有** WinUI 3（那是 `modules/svrc/subtitle` 子应用单独的 .NET 6 + `Microsoft.WinUI` 工程）。

## 1.2 进程与组件

```
XiaomiPCManager.exe (apphost)
└── XiaomiPCManager.dll (.NET 8 / WPF 主进程, 单实例: Local\XiaomiPCManager2_SingleInstance)
    ├─ ControlCenter（WinUI 风格卡片 + 设备面板）   ← 本地 XAML
    ├─ MiDrop（互传列表/发送确认）                  ← 本地 XAML + Thrift
    ├─ Popups / Notifications / Tray                ← 本地 XAML
    ├─ WebView2 ──> dist/ React SPA (1.71.0)        ← JsRequest/WebIntent 契约
    ├─ MiSmartShareClrWrapper.dll (C++/CLI)  ──> MiSmartShareDLL.dll（进程内互联引擎）
    └─ Thrift 客户端 ──> 命名管道 ──> 原生宿主
                                     ├── MiSmartShareHost.exe    (xpm2_mi_smart_share_host_thrift_v1)
                                     ├── XiaomiHost.exe          (mi_pc_business_thrift / mi_pc_ui_business_callback_thrift_*)
                                     ├── XiaomiService.exe       (mi_pc_ui_service_thrift, LaunchHosts)
                                     └── XiaomiPcHost.exe        (\\.\pipe\EEE5A3CD-…, protobuf 弹窗通道)

独立子进程（按需拉起）:
    XiaomiClipboard.exe      跨设备剪贴板历史窗口（.NET 8 WPF，24 MB）
    OSDLauncher/OSDUtility   屏显（音量/亮度/大写锁定）
    XaAppStore.exe           应用商店
    MiSmartShare\MiScreenShare.exe / MiPCAudio.exe / MiPlayCastService.exe / mistreamservice.exe / SambaServer.exe …
    modules\svrc\subtitle\SubtitleTranscription.exe  (WinUI 3 视频字幕，.NET 6)
    modules\svrc\SvrCModule.dll (22 MB Qt 原生模块：壁纸/屏保、垃圾清理、ICC 色彩、OSD)
    Plugins\（CleanerEngine.dll、Qt5Core、netfilter2、7z）
```

## 1.3 命名管道拓扑（谁提供、谁消费）

| 管道名 | 服务端（提供方） | 客户端（消费方） | 协议/限制 | 证据 |
| --- | --- | --- | --- | --- |
| `xpm2_mi_smart_share_host_thrift_v1` | `MiSmartShareHost.exe` | `MiSmartShareHostRpcClient`（主程序、`XiaomiClipboard.dll`） | Thrift `UiBusiness` 三方法，buffer 16 KB、帧上限 4 MB、连接超时 30 s | **A**（`MiSmartShareHostRpcClient.cs`）+ **B**（宿主字符串） |
| `mi_pc_business_thrift` | `XiaomiHost.exe`（`UiBusinessProcessor`） | `WebViewService`、`AccountService`、`ControlCenterBusinessRpcService`、`PerformanceModeService`、`NoiseSuppressionRpcService` 等 | 同上（`UiBusiness.InvokeJson`） | **A**（调用点 `new UiBusinessRpcClient("mi_pc_business_thrift")`）+ **B**（宿主符号） |
| `mi_pc_ui_service_thrift` | `XiaomiService.exe`（`UiServiceProcessor`） | `UiServiceRpcClient`（主程序启动时 `LaunchHosts`） | 帧上限 64 KB、超时 3 s | **A** + **B** |
| `xpm2_client_command_thrift_v1` | 主程序 `ClientCommandServer` | `xpmcli.exe`（外部入口：右键菜单/快捷方式/脚本） | Thrift `ClientCommand`：`Execute`/`GetState`/`Ping`/`RegisterCallback`/`UnregisterCallback` | **A** + **B** |
| `\\.\pipe\EEE5A3CD-797C-4795-9794-667AA868AC07` | `XiaomiPcHost.exe` | `XiaomiPcHostPopupService` | `Xiaomi.Pc.Host` **protobuf** `Command`，8 字节头（type/version/group id/长度），body ≤ 128 KB | **A**（`XiaomiPcHostPopupProtocol.cs`）+ **B** |
| `XiaomiPCManager2_SingleInstance_Pipe_{SessionId}` | 首个实例 | 后续实例 | UTF-8 单行文本（把已有窗口置前） | **A**（`SingleInstanceManager.cs`） |
| `mi_pc_iot_thrift` | **无服务端实现**（仅托管常量） | `IotService` 的 `UiBusinessRpcClient` | 同 `UiBusiness` | **A**（调用点）+ **A**（555 个二进制穷举 + 运行时无此管道，见 [08](08-v1-v2-execution-report.md) §8.3） |
| `mi_pc_remotecontrol_thrift` / `mi_pc_business_event_thrift` / `mi_pc_ui_business_callback_thrift_*` | `XiaomiHost.exe`（仅 callback 前缀） | — | `remotecontrol`/`business_event` **原生侧 0 命中、运行时无此管道**；`ui_business_callback` 在 `XiaomiHost.exe` 里 1 处（ASCII） | **A/B**（[08](08-v1-v2-execution-report.md) §8.3） |

> `ThriftEndpoints.cs` 里 7 个常量有 3 个是**死常量**（`RemoteControlBusiness`、`BusinessEvent`、`ClientCommand` 的常量未被引用），
> 实际调用点都直接写字面量 —— 读代码时不要以常量文件为准。
> 其中 `IotBusinessPipeName` 是**有引用但无服务端**的孤例：`IotService` 用字面量 `"mi_pc_iot_thrift"` 连，
> 但全安装（555 个二进制）无该服务端实现，运行期也没有这条管道（见 [08](08-v1-v2-execution-report.md) §8.3）。

## 1.4 启动链路

1. `XiaomiPCManager.exe`（apphost）→ 加载 `XiaomiPCManager.dll`（缺 .NET Desktop Runtime 时弹官方引导链接）。
2. `SingleInstanceManager`：`Local\XiaomiPCManager2_SingleInstance` 互斥 + 会话级管道；已有实例则把窗口置前（`GetNamedPipeServerProcessId` → `AllowSetForegroundWindow`）。
3. `App.xaml.cs` 用 `UiServiceRpcClient()`（`mi_pc_ui_service_thrift`）调 `LaunchHosts` → 由 `XiaomiService.exe` 的 `HostProcessLauncher` 拉起原生宿主
   （`MiSmartShareHost.exe`、`XiaomiHost.exe`、`XiaomiPcHost.exe` 等）。
4. 主程序建立 `UiBusinessRpcClient("mi_pc_business_thrift")` 连 `XiaomiHost.exe`；`WebViewService` 用它把 React 页面的请求转成业务 RPC。
5. 互联侧：`SmartShareService`（反编译后 222 KB，代码量最大的单文件）通过 `xpm2_mi_smart_share_host_thrift_v1` 调 `InvokeJson("Invoke", {id, method, params})`，
   同时注册事件回调（`MiSmartShareClientCallback.OnJsonEvent`）。
6. WebView2 加载 `dist/index.html`，页面通过 `WebIntent`/`JsRequest` 与主程序交互（首页/驱动/清理/加速/电池/关于等）。

## 1.5 与 HyperConnect 的架构对照（摘要）

| 维度 | 小米电脑管家 6.0.0.39 | 小米互联服务 2.0.3.566 |
| --- | --- | --- |
| 壳 | 原生 apphost + .NET 8 WPF + WebView2（React 1.71.0） | Electron（Chromium + Node ≥22）+ React 单 chunk |
| 互联 RPC | Thrift 二进制协议，业务载荷 JSON（`smartshare.*`） | JSON-RPC 2.0 纯 JSON 帧（`interconnect.*`），管道名带 `md5(用户名)` |
| 互联宿主 | `MiSmartShareHost.exe`（Thrift 服务端 + JSON-RPC 语义） | `MiPcContinuity.exe` / `micont_service.exe`（JSON-RPC 客户端，`continuity-runtime`） |
| 原生引擎 | `MiSmartShareDLL.dll` + `micont_rtm.dll` 5.1.231.10 | 同族但为新构建：`MiSmartShareDLL.dll` 1.2.0.34 + `micont_rtm.dll` 6.0.456.10 |
| 额外产品线 | 系统工具（清理/驱动/壁纸/字幕/商店/OSD） | **miclaw Agent**（≈1665 个 TS 模块、MCP、Skills、A2A） |

详细差异见 [05-diff-vs-hyperconnect.md](05-diff-vs-hyperconnect.md)。
