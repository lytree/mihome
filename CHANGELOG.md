# 更新日志

本文件记录各发布版本的中文修改说明，新版本条目追加在最上方。
发布时 `release.yml` 会取对应版本小节作为 GitHub Release 说明；每次打 `v*` tag 前必须补齐条目。

## 0.9.1 — 2026-12-16

### 变更

- **撤销 AwAUI，界面栈回退 WPF**：`src/MiHome.Desktop` 整体恢复为 2026-11-18 的 WPF 实现（`net10.0-windows10.0.19041.0` + `UseWPF`，XAML / `Themes/*.xaml` / `WindowChrome`），移除 `.awaui` 标记、`Styles/app.css` 与自绘窗口；运行时摊包恢复携带 `Microsoft.WindowsDesktop.App`。功能口径不变（互传、妙享桌面、设备互联、剪贴板、运行环境页），HyperConnect 更新卡片的改名保留。
- **系统 Toast 改为惰性加载**：全部 WinRT 引用（`Windows.UI.Notifications` / `Windows.Data.Xml.Dom`）集中到新文件 `Services/ToastChannel.cs`，启动路径只注册开始菜单快捷方式、不再读 `ToastNotifier.Setting`；`Microsoft.Windows.SDK.NET.dll`（约 25 MB）与 `WinRT.Runtime.dll` 改为「第一次真正弹通知或进设置页读状态」时才加载。实测启动工作集从 179.6 MB 降到 163.7 MB。
- **移除合并带入但未接线到产品代码的三个组件**（`BoundedOperationIdSet`、`TransferOperationMetadata`、`WeakReferenceRegistry`）及其测试；通知中心自 0.8.6 起本就有界（200 条上限 + JSON 落盘），不需要额外持久化组件。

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
