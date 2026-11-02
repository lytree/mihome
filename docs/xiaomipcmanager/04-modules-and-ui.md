# 4. 托管程序集、模块与 UI（小米电脑管家 6.0.0.39）

本章回答两个问题：**这套程序由哪些模块组成**、**界面是怎么摆的**。
所有结论来自 `_re/XiaomiPCManager/00-index/assemblies.csv`（241 个托管程序集）、
`01-managed/`（ilspycmd 反编译的 9 个工程）与 `00-index/files.csv`。

## 4.1 托管程序集全景

安装目录里有 **241 个托管程序集**（`.NET Framework 4.7/4.8` 与 `.NET 6/8` 混装），
其中与主程序直接相关的（根目录，无子路径）如下：

| 程序集 | 版本 | TFM | 类型数 | 角色 |
| --- | --- | --- | ---: | --- |
| `XiaomiPCManager.dll` | 1.0.0.0 | net8.0 | **1896** | **主程序**（WPF + 全部业务） |
| `XiaomiClipboard.dll` | 1.0.0.0 | net8.0 | 184 | 跨设备剪贴板窗口（独立 exe 承载，23.1 MB） |
| `XiaomiPCManager2.WebViewContracts.dll` | 1.0.0.0 | net8.0 | 102 | WebView 契约/首页状态/隐私授权 gate |
| `XiaomiPCManager2.Logging.dll` | 1.0.0.0 | net8.0 | 15 | 日志（`AppLog`） |
| `MiSmartShare/MiSmartShareClrWrapper.dll` | 1.0.9695.31902 | **net6.0** | **2504** | **C++/CLI** 包装层（**125 个 `*Wrapper.cs`**：37 class / 58 enum / 18 struct / 12 interface，见 [09](09-v5-v6-v7-execution-report.md) §9.3.3） |
| `MiSmartShare/SMBLibrary(.Win32).dll` | 1.5.5.0 | netstandard2.0 | 619 | 纯托管 SMB 服务端（`SambaServer.exe` 用） |
| `AppStoreHPlugs.dll` / `AppStoreCPlugs.dll` / `AppShorePlugs.dll` / `StorePlugs.dll` | — | net4.8 / 4.7.2 | 159 / 58 / 16 / — | 应用商店插件 |
| `MiMigrateCSharp.dll` | 1.0.0.0 | net4.8 | 15 | 数据迁移（配套 `MiMigrateCPlus.dll`） |
| `Stfu.dll` | 0.1.1.0 | net3.1 | 17 | 小工具（命名可疑，实际是启动辅助） |

第三方 UI 依赖（都在根目录，版本可读）：

| 库 | 版本 | 用途 |
| --- | --- | --- |
| `CommunityToolkit.Mvvm` | 8.4.0 | MVVM 源生成（`ObservableObject`/`RelayCommand`） |
| `Microsoft.Xaml.Behaviors` | 1.1.0 | WPF 行为 |
| `SharpVectors.*`（6 个） | 1.8.4 | SVG 渲染（`Control`/`Wpf`/`Gdi`/`Css`/`Dom`） |
| `Emoji.Wpf` | 0.3.4 | Emoji 显示 |
| `Typography.OpenFont` / `Typography.GlyphLayout` | 1.0.0 | 字体排版 |
| `Microsoft.Web.WebView2.*` | 1.0.2592.51 | WebView2（Core/Wpf/WinForms） |
| `Google.Protobuf` | 3.17.3 | 弹窗通道 protobuf（`Xiaomi.Pc.Host`） |
| `Thrift` | **0.24.0** | 互联 RPC（见 [03](03-smartshare-rpc.md)） |

> 注意 `modules/svrc/subtitle/` 里还带了**一整套 .NET 6 + WinUI 3 运行时**
> （`Microsoft.WinUI.dll` 3.0、`Microsoft.Windows.SDK.NET.dll` 36 146 类型、`System.Private.CoreLib` 6.0…），
> 那是**字幕子应用自带的独立运行时**，与主程序（net8.0 WPF）无关 —— 只是同名文件堆在一起容易看错。

## 4.2 主程序模块地图（命名空间 = 目录）

`XiaomiPCManager` 反编译工程共 604 个 `.cs` / 39 个 `.xaml`，顶层命名空间即模块边界：

| 命名空间 | XAML | 职责 |
| --- | ---: | --- |
| `XiaomiPCManager2` | App、MainWindow | 入口、单实例、窗口生命周期、全局异常 |
| `XiaomiPCManager2.ControlCenter.*`（Views/SubViews/Controls/ViewModels/Models/Services/Converters/Localization） | 18 | **控制中心**（首页/设备面板/子页），MVVM 分层最完整 |
| `XiaomiPCManager2.MiDrop.*` | 2 | 互传窗口（列表/发送确认/取消对话框） |
| `XiaomiPCManager2.Notifications` | 6 | 通知卡片（音频分享/耳机/通话/通用提示） |
| `XiaomiPCManager2.Popups.*`（Views/Handlers/Services/Models/ViewModels） | 7 | 弹窗（投屏模式/窗口选择/验证码/驱动更新/相机提示/退出确认） |
| `XiaomiPCManager2.Tray` | 1 | 托盘与托盘弹窗 |
| `XiaomiPCManager2.Services`（28 个文件） | — | `WebViewService`（143 KB）、`AccountService`、`IotService`、`TelephoneCooperationService`、`ApplicationSideActionService` 等 |
| `XiaomiPCManager2.Services.SmartShare` | — | **互联服务**：`SmartShareService.cs`（**222 KB**，代码量最大单文件）、`CallbackBridge`、`SmartShareProtocol`、`MiSmartShareHostRpcClient` |
| `XiaomiPCManager2.Services.SmartShare.Rpc` | — | 连接池（`RpcConnectionPool`/`PooledRpcConnection`） |
| `XiaomiPCManager2.Services.Miracast` / `Services.ClientCommand` | — | 投屏服务 / CLI 命令服务端 |
| `XiaomiPCManager2.Interop(.Rpc)` | — | Thrift 客户端、反向回调桥、`XiaomiPcHostPopupProtocol` |
| `XiaomiPCManager2.WebView` | — | `JsMethodDefine`（**340 个常量 / 327 个唯一方法名**）、`JsRequestHandler`（16 KB）、`WebIntent` |
| `XiaomiPCManager2.Startup` / `Settings` / `Themes(.Localization)` / `Common` / `Resources` | — | 启动探针（`StartupProbe`）、设置存储、主题（深浅色 XAML 各一套）、本地化 |
| `XiaomiPCManager2.MeetingAssistant` | — | 会议助手（与音频分享/降噪联动） |
| `Mi.Pc.Thrift.*`（6 个） | — | Thrift 生成代码（`UiBusiness`/`UiService`/`ClientCommand` + 3 个回调） |
| `Xiaomi.Pc.Host` | — | 弹窗 protobuf 通道（`Command`） |
| `XiaomiPcManager.WebView.Setting` | — | WebView 首选项 |
| `System.Text.RegularExpressions.Generated` / `CommunityToolkit.Mvvm.ComponentModel.__Internals` | — | **源生成器产物**（不是手写代码） |

代码量与职责的"热区"很清楚：**ControlCenter（18 XAML + 完整 MVVM）> WebView 桥 > SmartShare**。
换句话说，电脑管家的主界面是**本地 WPF 控制中心**，WebView 页承担的是"设置/驱动/清理/商店"这类运营页。

## 4.3 WPF UI：39 个 XAML（主程序）

| 分组 | 文件 |
| --- | --- |
| 主窗口 | `MainWindow`、`MainViewPage`、`SubViewPage`、`PageStateControl` |
| 控制中心 | `ControlCenterWindow`、`DevicePanel`、`DeviceCenterListPage`、`DeviceCenterListItemControl`、`NativeLoadingIndicator` |
| 设备子页（8） | `PhoneDevicePage`、`PadDevicePage`、`TVDevicePage`、`CarDevicePage`、`EarphoneDevicePage`、`PadShareEdgePage`、`PadShareEdgeTeachingPage`、`EyeProtectionPage`、`NoiseSuppressionPage` |
| 互传 | `MiDropWindow`、`MiDropCancelTransferDialog` |
| 投屏/弹窗（7） | `MiracastModeWindow`、`MiracastWindowSelectWindow`、`MiracastDriverUpdateWindow`、`MiracastMiDropConflictWindow`、`VerifyCodeWindow`、`CameraInfoWindow`、`ExitConfirmWindow` |
| 通知（6） | `NotificationWindow`、`AudioShareNotificationControl`、`EarphoneNotificationControl`、`TelephoneNotificationControl`、`PromptNotificationControl`、`PromptNotificationItemControl` |
| 托盘 | `TrayPopupWindow` |
| 主题/样式 | `darktheme`、`lighttheme`（两套）、`controlcenterstyles`、`notificationcardstyles`、`App.xaml`（资源字典入口） |

`XiaomiClipboard` 工程另有 **9 个 XAML**（`App`、`MainWindow`、`DragWindow`、`LoadingIndicator` + 2 主题 + 3 样式），
所以整个反编译树是 **48 个 XAML**（主程序 39 + 剪贴板 9）。

从文件名可以直接读出**设备能力模型**：Phone / Pad / TV / Car / Earphone 五种设备卡片，
PadShare 还有"边缘协同（Edge）"和"教学页（Teaching）"两个独立页面；
`EyeProtectionPage`、`NoiseSuppressionPage` 是纯 PC 侧设置页（HyperConnect 没有）。

## 4.4 WebView2：本地 React SPA

| 项 | 值 | 证据 |
| --- | --- | --- |
| 入口 | `https://app.xpm2/index.html`（`SetVirtualHostNameToFolderMapping("app.xpm2", <BaseDir>\dist, Allow)`） | **A**（`MainWindow.xaml.cs:543`） |
| 调试入口 | `http://pc-manager.com:3000`（`WebViewService.IsWebDebugMode` 时） | **A**（同上 `:558`） |
| 前端版本 | `data-ver="1.71.0"`，`<title>小米电脑管家</title>`，`#root` + `#modal-root` | **A**（`dist/index.html`） |
| 体积 | `static/js/main.js` **3.1 MB**、`main.css` 765 KB、字体 `MiSans` 3 套（7.7 MB/套） | **C** |
| 资源 | `static/media/` 约 200 个 svg/png：驱动（`normal-*`/`error-*`/`update-*` 按硬件分类）、清理/加速、设备连接（`device_connect_iphone/pad`）、投屏（`system_cast_mode_1..3`）、互传、`smart_hub_*`、隐私屏、手势教学（`hapticScreen_*`、`screenGesture_*`、`touchpadEdge_*`） | **C** |
| 运行时要求 | 缺 WebView2 Runtime 时弹"缺少 Microsoft Edge WebView2 运行时…"并退出 | **A**（`MainWindow.xaml.cs:531`） |
| 非客户区 | `Settings.IsNonClientRegionSupportEnabled = true`（网页可拖拽标题栏区域） | **A** |
| 桥面 | `JsMethodDefine` 340 个常量 / **327 个唯一方法**（`get*` 112、`set*` 81、`register*` 39、`open*` 17） | **A** |
| 路由 | `HashRouter`；**18 个路由常量**、**7 个顶层路由**（`/computer`、`/suggest`、`/service`、`/setting`、`/setting?tab=deviceConnect`、`/setting?tab=batteryPerformance`、`/setting?tab=cleanup`）、**14 个 `?tab=` 子路由**；`/` 重定向到 `/computer`（`08-static/webview-routes.csv`，见 [09](09-v5-v6-v7-execution-report.md) §9.3.4） | **A** |
| 方向 | JS→原生 `JsRequest/JsQuery`，原生→JS `JsResponse/JsCallbackManager`；`WebIntent` 表示"页面意图"（切页/弹窗/关闭确认交给 `ClientWindowCloseProtocol`） | **A** |
| 隐私 | `PrivacyAuthorizationGate` + `_privacyAuthorizationGate.IsTrustedSource(args.Source)`，非可信来源的 `postMessage` 直接拒收（`OnWebMessageReceived: rejected untrusted source=`） | **A**（`WebViewService.cs:4097`） |

> 与 HyperConnect 的结构性差别：HyperConnect 是 **Electron 单壳 + React 单 chunk**，
> 界面与"主进程业务"通过 `preload.cjs` 的 `contextBridge` 直接相连；
> 电脑管家是 **WPF 壳 + WebView2 双 UI**，网页只能经 327 个白名单方法访问原生能力，
> 且**控制中心/设备面板/通知这些"常用界面"根本不走 WebView**（纯 WPF）。

## 4.5 服务层要点

- **`SmartShareService.cs`（222 KB）**：互联的唯一门面。持有 `RpcConnectionPool`、`CallbackBridge`、
  设备缓存（`ReplaceKnownDevices`）、`_miracastDeviceIdentityMap`、事件分派（`OnCallbackEvent` → `HandleConnectionEvent` /
  `HandleDeviceCenterEvent` / 精确 `switch`）。所有 `smartshare.*` 调用点有 149 处在这个文件里。
- **`WebViewService.cs`（143 KB）**：JS 方法分发（`HandleJsRequest`/`HandleJsQuery`）、图标资源虚拟路径
  （`mi://service_center/{system_accelerate,rubbish_cleanup,function_key}/icons/*`）、埋点、隐私 gate。
- **`AccountService.cs` / `IotService.cs` / `TelephoneCooperationService.cs`**：账号与 IoT 走 `mi_pc_business_thrift`；
  通话协作走 `smartshare.telephoneCooperation.*`。账号登录链路的完整还原（含 MiService / `MiUserLogon.exe`）见 [10](10-login-chain.md)。
- **`ApplicationSideActionService.cs`（16 KB）+ Mapper/Handler/ResultBuilder 4 件套**：把网页里的"快捷动作"
  （清理/加速/功能键图标）落到本地执行 —— 这是 WebView 与系统工具之间的桥。

## 4.6 独立进程与插件（与互联无关，但对差异对照重要）

| 进程/模块 | 位置 | 说明 |
| --- | --- | --- |
| `XiaomiClipboard.exe` + `XiaomiClipboard.dll`（23.1 MB） | 根目录 | 剪贴板历史窗口（.NET 8 WPF，独立进程） |
| `modules/svrc/SvrCModule.dll`（**21.4 MB**，Qt5） | `modules/svrc` | 系统工具模块：壁纸/屏保（`MiScreenSaver.scr`）、垃圾清理（`CleanerEngine.dll`/`CleanerProxy.dll`）、ICC 色彩（`InstallIcc.exe`/`Color_Verification.dll`）、OSD |
| `modules/svrc/subtitle/` | 460 个文件 | **WinUI 3 字幕应用**（`SubtitleTranscription.exe`，自带 .NET 6 运行时） |
| `modules/svrc/rubbish_cleanup/`（185）、`ssres/`（238）、`gallery/`（39）、`icc/`（29） | — | 清理规则库/资源/图库/色彩配置 |
| `OSDLauncher.exe` | 根目录 | 屏显（音量/亮度/大写锁定） |
| `XaAppStore.exe` + `AppStore*Plugs.dll` | 根目录 | 应用商店 |
| `Plugins/`（18 个） | 根目录 | `netfilter2`、`7z`、`Qt5Core` 等 |
| `xpmcli.exe`（1.27 MB） | 根目录 | CLI（见 [03](03-smartshare-rpc.md) §3.8） |
| `MiSmartShare/*.exe` | `MiSmartShare/` | 投屏/音频/文件/接续（见 [02](02-native-stack.md) §2.3） |

## 4.7 与 HyperConnect 的 UI/模块对照

| 维度 | 电脑管家 6.0.0.39 | HyperConnect 2.0.3.566 |
| --- | --- | --- |
| 壳 | `XiaomiPCManager.exe`（apphost）→ `.NET 8 WPF` | `hyperConnect.exe`（Electron + Node ≥22） |
| 主界面 | WPF `ControlCenterWindow`（设备卡片 + 子页） | React SPA（`dist/index.html`，`InterconnectService` 驱动） |
| 次界面 | WebView2 React SPA（`app.xpm2`，1.71.0）负责驱动/清理/加速/商店/设置 | 同一 SPA 内的页面 + 多辅助窗口（登录/AI 搜索/文件信息/会议/截图浮层/自适应通知） |
| 桥面 | 327 个 JS 方法（白名单）+ Thrift 管道 | 64 条 `interconnect:*` IPC + JSON-RPC |
| 设备模型 | Phone / Pad / TV / Car / Earphone 五类（5 个 XAML 页面） | Phone / Pad 两类（`type: "phone"\|"pad"`），**无 TV/Car/Earphone** |
| 额外产品线 | 系统工具（清理/驱动/壁纸/字幕/商店/OSD/色彩） | **miclaw Agent**（1665 个 TS 模块：自研 Agent 内核、MCP、Skills、A2A、云沙箱） |
| 设置项 | `featureSettings` 7 个方法 + WPF 设置页 | `getFeatureSettings` / `setFeatureSetting`（2 个方法） |
| 通知 | 6 个 WPF 通知控件（音频/耳机/通话/提示） | 系统通知（`AppNotificationManager`）+ 渲染层 `notify.*` 事件 |
| 托盘 | `TrayPopupWindow`（WPF 自绘托盘弹窗） | Electron `Tray` + `adaptiveNotification` 窗口 |

> 结论：**UI 技术栈完全不同**（WPF 桌面应用 vs Electron Web 应用），
> **页面数量与设备类型**电脑管家更多（5 类设备页 + 5 个投屏弹窗），
> 而 HyperConnect 把"界面"统一成一个 React 壳，把复杂度转移到 **Agent 平台**。

## 4.8 缺口

| 项 | 现状 |
| --- | --- |
| ~~`MiSmartShareClrWrapper.dll` 的 `*Wrapper` 与 `smartshare.*` 的映射~~ | **已归类（A 级，见 [09](09-v5-v6-v7-execution-report.md) §9.3.3）**：实际 **125 个** `*Wrapper.cs`（37 class / 58 enum / 18 struct / 12 interface），37 个 class 共 **273 个公开成员**；Wrapper 树里 **`"smartshare.*"` 字面量为 0**，所以只能做"类名 → 域"（55/125 命中）+ "成员名 → 业务动作"两级映射 |
| ~~WebView SPA 的页面路由~~ | **已还原（A 级，见 [09](09-v5-v6-v7-execution-report.md) §9.3.4）**：18 个路由常量 / 7 个顶层路由 / 14 个 `?tab=` 子路由；注意 `SystemOptimizationDriver="/setting?tab=driverr"` 是**上游拼写错误，原文如此** |
| ~~`SvrCModule.dll`（21.4 MB Qt）~~ | **已归类（A/B 级）**：22,397,528 B，同目录 `Qt5Core.dll`/`Qt5Sql.dll`，**C++/Qt 原生模块，无托管元数据 → 明确不反汇编**（`08-static/svrc-inventory.csv`，[09](09-v5-v6-v7-execution-report.md) §9.3.5） |
| ~~`modules/svrc/subtitle` 的 WinUI 3 应用~~ | **已归类**：`SubtitleTranscription.exe`(439,896 B) + `.dll`(444,504 B) + `LibSubtitleBusiness.dll`(546,392 B) + `.xbf`/`package.msix`；托管部分已有反编译工程（**43 个 `.cs`**） |
| ~~`XiaomiClipboard` 与互联的交互~~ | **已核对（A 级，见 [09](09-v5-v6-v7-execution-report.md) §9.3.6）**：9 条事件订阅 + 该工程实际调用 **16 个** `smartshare.*`（`08-static/clipboard-subscriptions.csv`）；字段是 **snake_case**（`device_id`/`error_type`），与主程序 camelCase 不同套 |

> 复算：`assemblies.csv` 由 `_re/XiaomiPCManager/06-tools/inventory.cs` 生成；
> 反编译命令见 [README](README.md#复现方式) 第 4 步（`ilspycmd -p`，每个程序集一个工程）。
>
> 本表的逐项验证方案见 [07-verification-plan.md](07-verification-plan.md) §7.3 V7
> （33 个 `*Wrapper` 映射、WebView 路由、`SvrCModule`/subtitle、`XiaomiClipboard` 订阅清单）。
