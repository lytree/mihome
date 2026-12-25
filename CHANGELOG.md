# 更新日志

本文件记录各发布版本的中文修改说明，新版本条目追加在最上方。
发布时 `release.yml` 会取对应版本小节作为 GitHub Release 说明；每次打 `v*` tag 前必须补齐条目。

## 1.1.6 — 2026-12-25

### 修复

- 修复“检查更新”始终失败的问题：显式配置 ureq 的 native-tls 连接器，恢复对 GitHub Releases 的 HTTPS 请求。

## 1.1.5 — 2026-12-25

### 性能与精简

- 界面改用 Windows 系统默认字体（Microsoft YaHei UI），不再内嵌 MiSans 字体文件，运行包与常驻内存进一步缩小；标题字重随系统字体略有变化。
- 后端异步运行时固定为 2 个工作线程，环境探测、检查更新与提权授权等阻塞操作移入阻塞线程池。
- 移除未使用的背景、设备图片与图标资源。
- 日志页只读取文件末尾并在离开页面后释放内容，避免大日志拉高内存。

## 1.1.4 — 2026-12-23

### 妙享桌面

- 检测互联服务的妙享桌面组件与接口，仅对当前在线且支持的设备提供打开入口。
- 在概览、妙享桌面页和托盘显示不可用原因，支持断开已有会话。
- 修正打开状态识别与设备能力标识。

## 1.1.3 — 2026-12-23

### 设备互联与界面

- 调整设备概览与互传页面布局，优化传输任务展示、历史记录和接收确认。
- 精简字体使用与界面字重，优化控制中心状态同步和提示显示。

### 剪贴板

- 通过 Windows 剪贴板变更通知刷新状态，监听失败时回退到定时检查。
- 仅在主动显示时读取预览，限制文本读取长度并清理隐藏后的缓存。

## 1.1.2 — 2026-12-20

### 小米互传

- 托盘传输任务增加清理已结束按钮，保留进行中的任务和本地文件。

## 1.1.1 — 2026-12-19

### 账号状态

- 修复连接后未收到账号变更通知时，界面可能一直显示“未登录”的问题。
- 连接期间，未登录或状态未知时每 5 秒重查，已登录时每 30 秒核对一次。

## 1.1.0 — 2026-12-19

### 界面与修复

- 设备切换列表改为浮层，展开时保持首页布局稳定。
- 连接后主动读取账号状态，区分未登录、未连接和状态未知。
- 修复托盘控制中心返回箭头显示，增加关闭按钮并修正标题栏按钮点击。

## 1.0.3 — 2026-12-19

### 界面与操作

- 主导航精简为六项。运行环境和日志移入设置，连接异常时可以直接进入运行环境。服务管理、组件卸载和防火墙详细操作收进高级管理。
- 小米互传优先显示待确认请求和传输任务。首页、互传页和托盘支持点击选择多个文件，保留拖拽发送。
- 妙享桌面按需展开设置和诊断。剪贴板正文默认隐藏，主窗口与托盘统一显示同步状态。
- 精简通知操作和托盘信息，移除传输请求中的内部编号。

### 修复

- 扫码添加设备时显示可扫描的二维码，兼容宿主通过异步事件返回二维码，并按会话更新扫码和确认状态。

## 1.0.2 — 2026-12-19

### 修复

- **修复残留宿主进程导致启动失败**：启动时若检测到已有 `MiPcContinuity.exe` 主进程，先等待其重连当前管道，超时后自动结束残留宿主并重新拉起；同时通过 Windows Job 对象绑定宿主，应用退出或异常退出时自动回收，避免下次启动被 `secondary launch ignored` 阻断。
- **修复已运行服务重复启动报错**：启动核心服务前先检查运行状态，已运行直接视为成功，并兼容 Windows 错误 1056。

## 1.0.1 — 2026-12-19

### 变更

- **托盘控制中心补齐旧版功能**：子页改为在浮层内直接打开，顶部支持返回与标题切换；点击设备图标可直接切换当前设备并高亮选中项。补回小米互传、妙享桌面、设备互联、跨设备剪贴板、运行环境五个子页的操作区，包括拖拽发送、传输任务进度与取消、接收请求确认、投屏打开 / 激活 / 返回 / 断开、最近应用、设备分组切换、剪贴板开关与内容预览、快捷键切换、核心服务启停与防火墙修复。
- **主页补充设备切换功能**：概览页设备名改为下拉入口，展开后显示全部设备与「常用」标记，点击即可切换当前设备，并同步刷新控制中心与概览状态。
- **控制中心状态同步**：主窗口异步操作完成后自动刷新控制中心快照，剪贴板预览随系统剪贴板变化定时同步。

## 1.0.0 — 2026-12-19

### 变更

- **桌面端整体重写为纯 Rust + GPUI**：移除全部 C# 项目（`MiHome.Core` / `MiHome.Ble` / `MiHome.Interconnect` / `MiHome.Desktop` / 测试工程与 Cake 构建脚本），仓库根目录改为单一 Cargo 工程，产物为单文件 `target/release/mihome.exe`。无 WebView，MiSans 字体、图标、背景与预编译着色器（`.cso`）全部编译期内嵌，运行时不读外部资源。
- **能力收敛为设备互联 4 项 + 运行环境管理**：保留小米互传、妙享桌面、设备互联、跨设备剪贴板，以及运行环境页（HyperConnect 宿主与核心服务检测 / 启停、防火墙入向放行、提权与官方卸载入口）；通知中心、日志、主题 / 强调色、托盘与单实例、更新检查一并保留。米家设备控制与系统工具等不再实现。
- **后端只连 HyperConnect 原生宿主**：通过命名管道 JSON-RPC 对接 `MiPcContinuity.exe`；找不到宿主时界面保持未连接并显示原因，不提供 Mock 数据。
- **窗口管理补充**：支持主窗口最小化与还原（`ShowWindow` + 前台窗口管理）。
- **构建与 CI 只面向 Windows x64**：CI 在 `windows-latest` 上执行 `cargo build --release --locked` 并校验 `mihome.exe`；Release 工作流同步改为 Rust 构建，产出 `mihome-windows-<版本>-x64.zip` 与 `SHA256SUMS.txt`。
- 清理 C# 专用工具（`tools/SvgIconGen` 等）与旧版文档。

## 0.10.0 — 2026-12-17

### 变更

- **撤销 AwAUI，界面栈回退 WPF**：`src/MiHome.Desktop` 整体恢复为 2026-11-18 的 WPF 实现（`net10.0-windows10.0.19041.0` + `UseWPF`，XAML / `Themes/*.xaml` / `WindowChrome`），移除 `.awaui` 标记、`Styles/app.css` 与自绘窗口；运行时摊包恢复携带 `Microsoft.WindowsDesktop.App`。功能口径不变（互传、妙享桌面、设备互联、剪贴板、运行环境页），HyperConnect 更新卡片的改名保留。
- **系统 Toast 改走纯 COM（CsWin32）**：Win32 入口（`RoGetActivationFactory` / `WindowsCreateString` 等）由 `Microsoft.Windows.CsWin32` 源生成（`allowMarshaling: false` 拿裸指针），WinRT 对象按 vtable 槽位直调，全部隔离在 `Services/ToastChannel.cs`；目标框架降为 `net10.0-windows`（不带 SDK 版本），产物**不再携带** `Microsoft.Windows.SDK.NET.dll`（约 25 MB）与 `WinRT.Runtime.dll`，启动 / 弹通知都不加载它们。启动只注册开始菜单快捷方式，系统通知状态改在弹 Toast 或设置页读状态时惰性获取；实测启动工作集约 163 MB（投影加载时代 179.6 MB）。
- **移除合并带入但未接线到产品代码的三个组件**（`BoundedOperationIdSet`、`TransferOperationMetadata`、`WeakReferenceRegistry`）及其测试；通知中心自 0.8.6 起本就有界（200 条上限 + JSON 落盘），不需要额外持久化组件。
- **控制中心图标构建期转 DrawingImage，SharpVectors 整体退出**：新增构建期工具 `tools/SvgIconGen`（沿用 SharpVectors 的 `FileSvgReader` 转换管线，175/175 全部转换），产出 `Themes/Icons.generated.xaml`（保留每个子路径的画刷 / 画笔，内嵌 base64 位图落盘为 `Assets/genicons/*.png` 并按内容哈希去重、限解码尺寸）；`SvgIcon` 改为继承 `Image`，`IconLoader` 改查程序集内的图标目录，运行包**不再携带** 9 个 SharpVectors DLL 与 4 MB SVG 文件，运行时零 SVG 解析。图标随小米电脑管家升级变化后重跑 `dotnet run --project tools/SvgIconGen` 即可。
- **日志瘦身**：GUI 进程无控制台，移除 Serilog Console sink（产物不再携带 `Serilog.Sinks.Console.dll`），日志级别 Debug → Information；文件日志行为不变。
- **运行时内存开关的实测结论**（试过即撤，结论写进 csproj 注释防再踩）：`InvariantGlobalization` 会击穿 WPF 字体缓存（`MS.Internal.FontCache.MajorLanguages` 静态构造器抛 `CultureNotFoundException`），不能开；`ConcurrentGarbageCollection=false` 实测 Private 反升约 18 MB，撤。

### 修复

- 运行包运行时恢复 `Microsoft.NETCore.App` + `Microsoft.WindowsDesktop.App` 双框架布局，发布校验同步调整。

## 0.9.0 — 2026-12-16

### 变更

- **界面栈整体由 WPF 换成 AwAUI 0.2.19**：桌面端改为纯 C# 自绘界面（`.awaui` 标记 + CSS 主题），不再引用 WPF / WinUI / WebView2；主窗口 1160×756（自绘标题栏 + 左侧导航），托盘控制中心浮层 328×568，沿用小米电脑管家壳的布局、MiSans 字体与强调色。
- **系统通知改走 AwAUI 平台通知服务**：不再直接调用 `Windows.UI.Notifications` / `Windows.Data.Xml.Dom`，目标框架由 `net10.0-windows10.0.19041.0` 收敛为 `net10.0`，运行包不再携带 `Microsoft.Windows.SDK.NET.dll`（约 25 MB）与 `WinRT.Runtime.dll`。仍保留原生系统 Toast，系统拦截或管理员权限下退回托盘气泡。
- **「最近应用」卡片从「妙享桌面」页移到「概览」页**：刷新、应用图标、打开、单条断开保持原样。
- **运行环境页更新卡片改名「HyperConnect 更新」**：卡片标题、状态与错误提示统一使用 HyperConnect。
- 运行包运行时只携带 `Microsoft.NETCore.App`（AwAUI 不再依赖 `Microsoft.WindowsDesktop.App`），发布校验同步调整。
- 移除合并后残留的 EF Core / SQLite 包引用（设置自 0.8.3 起已是纯 JSON 文件），运行包不再携带相关 10 个 DLL（约 8 MB）。

### 修复

- 修复合并后遗漏的编译错误，运行包不再混入多余框架运行时。
