# 更新日志

本文件记录各发布版本的中文修改说明，新版本条目追加在最上方。
发布时 `release.yml` 会取对应版本小节作为 GitHub Release 说明；每次打 `v*` tag 前必须补齐条目。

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
