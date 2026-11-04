# MiHome.Desktop × MiHome.HyperConnect 合并为单一应用 —— 设计文档

> **2026-11-04 口径更新**：电脑管家 `SmartShareHost` / `SmartShareSession` 已整栈移除，本文中相关
> 引用均为**历史记录**；当前互联分区只依赖 HyperConnect。

> 状态：**已实施**（2026-11-02；设计稿保留作决策记录，实施差异见 §10）。
> 决策来源：架构收敛讨论中用户选定「**合并为单一应用**」+「**统一数据根目录**」，并追加「旧目录删除」。
> 本文所有现状数据均来自对当前代码的实际盘点（文件清单、行数、引用面均已核对）。

---

## 1. 目标与非目标

### 目标

1. **一个可执行、一个窗口、一个导航**：设备控制（原 `MiHome.Desktop`）与设备互联
   （原 `MiHome.HyperConnect`）合并进单一 WinUI 3 应用，托盘 / 挂件 / 更新检测 / 通知等桌面体验只留一套。
2. **消除四类真实重复**：MVVM 基础设施 ×2、设置持久化骨架 ×2、WinAppSDK 版本漂移（2.6.4 vs 1.8.x）、
   CI / build 脚本里的双作业。
3. **统一数据根目录**：`%LOCALAPPDATA%\MiHome.NET`，老目录一次性迁移，旧文件保留不删。

### 非目标（本次合并不碰）

- 不改 `MiHome.Interconnect` 契约层（零依赖、进 sln 的约束原样保留）
- 不合并两个 Mock（`Mock/` 与 `SmartShare/Mock/` 是两套协议的模拟器，不是重复）
- 不实现 micontinuity 设计里的 PC 独有能力域（耳机 / 通话 / NFC / SMB 等），本合并只搬**已有**页面
- 不动 CLI / Web / MCP 三条控制台形态
- 托盘与互联功能打通（如托盘菜单里加互传入口）留作后续可选项

---

## 2. 现状盘点（已核对）

### 2.1 重复项量化

| 重复项 | Desktop 侧 | HyperConnect 侧 | 说明 |
| --- | --- | --- | --- |
| MVVM 基类 | `Infrastructure/ObservableObject.cs`（32 行，`Raise`/`Set`） | `Mvvm/ObservableObject.cs`（144 行，`SetProperty` + `RelayCommand` + `AsyncRelayCommand` + `TrackAsync`） | API 名不同、语义重复；HC 版功能更全 |
| 转换器 | 无 | `Mvvm/BoolToVisibilityConverter.cs`（25 行） | 随 MVVM 一起合并 |
| 设置持久化 | `Services/AppSettings.cs`（196 行：`SettingsStore` 静态 + `File.Replace` 原子写） | `Services/SettingsService.cs`（393 行：实例 + `File.Move` + 逐属性自动落盘） | 「读-容错-临时文件-替换」骨架重复约 80 行 ×2 |
| WinAppSDK | 2.6.4（框架依赖） | 1.8.251106002（自包含） | 两个运行时版本并存 |
| CI / build | ci.yml desktop job + `build/build.cs` 的 `BuildDesktop` target | ci.yml hyperconnect job + `BuildHyperConnect` target（build.cs 37-38、128-129 行） | 双作业维护两份 |

### 2.2 外部引用面（删除旧项目时要动的地方）

| 位置 | 引用内容 |
| --- | --- |
| `build/build.cs` | `BuildHyperConnect` target（第 38 行）与 `WinUI` 聚合依赖（第 129 行） |
| `.github/workflows/ci.yml` | hyperconnect 独立 build job（约第 130 行） |
| `README.md` | 桌面端 / 互联 UI 章节的双应用描述 |
| `tests/MiHome.Tests/NativeHostTests.cs` | 仅字符串里的安装路径（`"HyperConnect"` 目录名），**不是项目引用，无需改** |
| `MiHome.sln` | 本来就不含两个 UI 项目，无需改 |
| `.github/workflows/release.yml` | 新增 `desktop` 作业：WinUI 3 桌面端与 CLI 一起发到同一个 Release |
| `docs/` | `hyperconnect/06-winui3-rewrite.md`、`micontinuity/03-architecture.md`、`PROJECT-SUMMARY.md` 的落点描述 |

### 2.3 两侧接线差异（合并的关键摩擦点）

| 维度 | Desktop | HyperConnect |
| --- | --- | --- |
| 组合根 | `App.Current`（实例属性：Settings / Hub / Scheduler / Tray） | `AppServices`（静态：Settings / Notifications / Session / SmartShare / Dispatcher） |
| 壳结构 | `MainWindow` → `RootFrameHost`(Frame) → `ShellPage`(NavigationView)，登录对话框（无凭据时在主壳上盖一层 `LoginDialog`，关掉即可只用设备互联） | `MainWindow` 自带 NavigationView，无登录门控 |
| 页面 → 壳 | `App.Current.ShellFrame` / `App.OpenSettings()` | `App.MainWindow?.SelectNav(tag)` / `App.MainWindowHandle` |
| 主题 | `App.ApplyTheme` + `AccentColorService` + 缩放 | `MainWindow.ApplyThemePreference` + Mica + 自绘标题栏 + Fluent2 令牌（`App.xaml` 265 行） |
| 崩溃日志 | `AppLog`（滚动文件） | `crash.log`（追加） |

---

## 3. 目标架构

```
MiHome.Desktop（唯一 WinUI 3 应用，assembly: mihome-desktop，不进 sln）
├─ 引用：MiHome.Core + MiHome.Interconnect + QRCoder；WinAppSDK 2.6.4
├─ Mvvm/            ObservableObject(完整版) + RelayCommand + AsyncRelayCommand + BoolToVisibilityConverter
├─ Services/        原有 11 个 + AppServices(互联组合根) + InterconnectSession + SmartShareSession
│                   + MirrorWindowHost + WindowInterop + NotificationService
├─ ViewModels/      原有 5 个 + 互联 7 个（SettingsViewModel → InterconnectSettingsViewModel）
├─ Views/           原有 7 页 + 互联 6 页 + Controls/（ScaleHost + CapabilityCards + DevicePanel）
└─ Controls/        合并后的公共控件
```

导航分组（`ShellPage` 的 `NavigationView`）：

```
[设备控制]            [设备互联]                     [底部]
 设备    devices       概览      ihome                设置  settings
 场景    scenes        设备互联  iconnect
                      互联设备  idevices
                      文件互传  itransfers
                      妙享桌面  iscreen
                      屏幕镜像  imirror
                      更多协同  iextension → CapabilitiesPage(extension|keyboard|clipboard 参数)
```

互联 tag 统一加 `i` 前缀，与设备控制侧 `devices/scenes` 命名空间隔离。

---

## 4. 模块映射表（HyperConnect → Desktop）

| HyperConnect 文件 | 落点 | 处理 |
| --- | --- | --- |
| `Mvvm/ObservableObject.cs` | `Desktop/Mvvm/ObservableObject.cs` | 直接替换 Desktop 32 行旧版；Desktop 5 个 VM 的 `Set`/`Raise` 机械改为 `SetProperty`/`OnPropertyChanged` |
| `Mvvm/BoolToVisibilityConverter.cs` | `Desktop/Mvvm/` | 原样（命名空间改 `MiHome.Desktop.Mvvm`） |
| `Services/AppServices.cs` | `Desktop/Services/` | 生命周期改为由 `App.OnLaunched` 显式 `Initialize(settings)`（见 §5-D2） |
| `Services/InterconnectSession.cs` / `SmartShareSession.cs` / `MirrorWindowHost.cs` / `WindowInterop.cs` / `NotificationService.cs` | `Desktop/Services/` 同名 | 仅命名空间迁移 |
| `Services/SettingsService.cs` | 拆解（见 §5-D3） | `SettingsData` → `AppSettings.Interconnect` 嵌套节；门面属性 API 保留 |
| `ViewModels/CapabilitiesViewModel.cs`（1553 行）等 7 个 | `Desktop/ViewModels/` | 命名空间迁移；`SettingsViewModel` → `InterconnectSettingsViewModel` |
| `Views/HomePage` + `HomeViewModel` | `InterconnectHomePage` + `InterconnectHomeViewModel` | 改名（避免与 Desktop 语义冲突）；`App.MainWindow?.SelectNav(x)` → `App.Current.SelectNav("i"+x)` |
| `Views/DevicesPage` | `InterconnectDevicesPage` | 改名（与 Desktop `DevicesPage` 类名冲突） |
| `Views/ConnectPage` / `TransfersPage` / `ScreenPage` / `MirrorPage` / `CapabilitiesPage` | 同名直迁 | tag 加 `i` 前缀；`ScreenPage` 即「妙享桌面」 |
| `Views/SettingsPage`（264 行 XAML + 692 行 VM） | **不整页移植** | 卡片并入 Desktop `SettingsPage` 新增「设备互联」分区，绑定 `InterconnectSettingsViewModel` |
| `Views/Controls/CapabilityCardsControl` / `DevicePanelControl` | `Desktop/Views/Controls/` | 原样 |
| `App.xaml`（Fluent2 令牌 265 行） | 合并进 Desktop `App.xaml` | `Shell*` 前缀键与 Desktop 的 `CardBorderStyle`/`SectionTitleStyle`/`CaptionStyle` 无冲突；转换器资源一并搬 |
| `MainWindow.xaml(.cs)`（Mica、自绘标题栏、导航） | **不移植壳** | 壳沿用 Desktop `MainWindow`+`ShellPage`；Mica/标题栏主题作为 P5 可选增强 |
| `App.xaml.cs`（crash.log） | 退役 | 崩溃统一走 `AppLog` |
| `xc-err.txt` / `xc-out.txt`（编译残留） | 随项目删除 | 垃圾文件 |

命名空间统一替换：`MiHome.HyperConnect.*` → `MiHome.Desktop.*`（含 XAML 的 `x:Class` / `using:` / `xmlns`）。

---

## 5. 关键设计决策

### D1 保留项目与发布身份
合并后**保留 `MiHome.Desktop` 项目**（删除 `MiHome.HyperConnect`）：Desktop 服务面更全（托盘 / 挂件 / 更新 / 定时 / 自启 / 强调色），assembly 名 `mihome-desktop` 已是 GitHub Releases 更新检测的对账标识，保留可避免发布身份断裂。窗口标题不再沿用 HyperConnect 侧的「小米电脑管家」。

### D2 双组合根共存，边界明确
`App.Current` 继续管设备控制域（Hub / Scheduler / Tray / Board）；`AppServices` 继续管互联域（Session / SmartShare / Notifications），但**生命周期挂到 App**：

- `App.OnLaunched`：`AppServices.Dispatcher = _window.DispatcherQueue; _ = AppServices.InitializeAsync();`
- `App.ExitApplication`：`await AppServices.ShutdownAsync();`
- `AppServices.Settings` 由 App 注入（`Initialize(AppSettings)`），不再静态构造期自建 —— 消除「静态构造早于 `App.Current` 就绪」的时序问题。

### D3 设置：单文件 + 嵌套节 + 门面
- `AppSettings` 新增 `public InterconnectSettings Interconnect { get; set; } = new();`（原 `SettingsData` 的 35 个字段整体搬入）。
- `SettingsService` 降级为**门面**：属性 API（`ThemeMode`…）原样保留，读写转发到 `App.Current.Settings.Interconnect`，写后经 `SettingsStore.Save` 落盘 —— 互联侧 8 个消费方（Session ×2 / Notification / 7 个 VM）**零改动**。（`UseMockService` / `AllowMockFallback` 两个属性随后已移除：AGENTS §3 要求运行期不回退 Mock，Mock 宿主只用于单元测试。）
- 落盘格式沿用 Desktop 的 PascalCase + `UnsafeRelaxedJsonEscaping`；旧 HyperConnect 文件是 camelCase，只在**迁移读取**时用 camelCase 选项（见 §6）。

### D4 主题与资源
Desktop 的 `ApplyTheme` / `AccentColorService` / `UiScale` 是超集，沿用；HyperConnect 的 `ThemeMode` 设置映射到同一 `AppSettings.Theme`（互联设置页的主题切换 UI 随分区合并移除，避免双入口）。Fluent2 令牌（`Shell*` 键）整体并入 `App.xaml`，供互联页继续 `{ThemeResource}` 引用。

### D5 页面 → 壳的桥接
- `App` 新增 `SelectNav(string tag)`：`ShellFrame?.Content is ShellPage shell ? shell.SelectPage(tag) : null`；互联页的 `App.MainWindow?.SelectNav(x)` 全部替换。
- `App` 新增 `WindowHandle`（`WindowNative.GetWindowHandle(Window)`）替换 `App.MainWindowHandle`（文件选择器 `InitializeWithWindow` 与 `MirrorWindowHost` 两处消费）。

### D6 登录门控放开互联
互联不依赖米家凭据。登录不再占满主窗口、也不另开窗口，而是**主壳之上的 `ContentDialog`**：
启动时无凭据 → `Navigate(ShellPage)` 后再 `App.ShowLogin()` 盖一层对话框，关掉（「暂不登录，只用设备互联」）即 `SelectNav("ihome")` 停在互联概览；`DevicesPage` 在 `Hub.HasCredentials == false` 的
空态里给「扫码登录」按钮，`SettingsPage` 的凭据卡片也放了同一入口，登录成功后 `ShellPage.RefreshAfterAuthChanged()` 原地重读设备目录。

### D7 WinAppSDK 版本统一到 2.6.4
互联代码从 1.8 编译环境迁到 2.6.4，需冒烟的行为差异点：`AppNotificationManager.Register`（非打包场景）、`MicaBackdrop`、`AppWindow.TitleBar` 着色、HWND `SetParent` 嵌入（`MirrorWindowHost`）。`AllowUnsafeBlocks` 若 `WindowInterop` 需要，在 Desktop csproj 打开。

### D8 迁移逻辑的可测性
`SettingsStore` 的迁移写成**无 UI 依赖的纯静态方法**（输入路径 → 输出 `AppSettings`）。Desktop 是 WinUI WinExe，测试项目不便直接引用；验证方式：迁移函数放进同一文件供手动调用 + P4 阶段用一次性脚本核对三个来源目录的组合（全新 / 仅 desktop 旧 / 双旧）。

---

## 6. 数据迁移（一次性，旧文件保留不删）

统一根：`%LOCALAPPDATA%\MiHome.NET`（`desktop` 子目录退役）。

| 旧位置 | 新位置 | 规则 |
| --- | --- | --- |
| `MiHome.NET\desktop\settings.json` | `MiHome.NET\settings.json` | 新文件不存在时整体读入（同为 PascalCase）；已有 `Interconnect` 节的以新文件为准 |
| `MiHome.HyperConnect\settings.json` | `settings.json` 的 `Interconnect` 节 | camelCase 选项读入 `InterconnectSettings`；仅当目标节仍是默认值时合并（不覆盖用户新改动） |
| `MiHome.HyperConnect\device-history.json` | `MiHome.NET\device-history.json` | `SettingsService.DeviceHistoryPath` 改指新根；新不存在且旧存在时复制 |
| `MiHome.HyperConnect\crash.log` | — | 退役，统一 `AppLog` |
| 两个旧目录 | 原样保留 | 回滚安全网；不做删除 |

---

## 7. 实施阶段与验收

| 阶段 | 内容 | 验收 |
| --- | --- | --- |
| **P1 MVVM 统一** | HyperConnect 版 `Mvvm/` 进 Desktop，删 `Infrastructure/ObservableObject.cs`，5 个 Desktop VM 适配 | `dotnet build src/MiHome.Desktop` 过；现有 VM 相关测试不受影响 |
| **P2 服务移植** | 6 个互联 Service + `AppServices` 生命周期挂接（D2）+ csproj 加 Interconnect 引用、WinAppSDK 统一 | 编译过；`dotnet build`（sln）不受影响 |
| **P3 页面与导航** | 8 页 + 2 控件 + 7 VM 迁移改名，`ShellPage` 加互联分组，D5/D6 桥接 | 编译过；单测 Mock 模式下 9 个导航项全部点通（运行期不启用 Mock，缺失宿主时保持未连接） |
| **P4 设置与迁移** | D3 门面 + §6 迁移矩阵 + 设置页「设备互联」分区 | 三种来源目录组合手动核对；互联设置改动即时落盘到新根 |
| **P5 收尾** | 删 `src/MiHome.HyperConnect`；改 `build/build.cs`（删 `BuildHyperConnect`）、ci.yml（合并 job）、README、AGENTS.md、docs 落点注记 | `dotnet run build/build.cs -- --target=Ci` 过；全仓 `grep MiHome.HyperConnect` 仅剩 docs 历史文档与 `_re/` |

**改动规模估算**：移植约 30 个 .cs + 9 个 .xaml，修改约 12 个现有文件，删除 1 个项目（41 文件）。

---

## 8. 风险与未决项

| # | 风险 / 未决 | 处置 |
| --- | --- | --- |
| R1 | WinAppSDK 1.8→2.6.4 行为差异（通知 / Mica / HWND 嵌入） | P2 后立即冒烟这三点，出现差异则逐个适配（不回退版本） |
| R2 | 互联页在无米家凭据下的空态体验（D6） | P3 验收项；`DevicesPage` 空态卡片为必做，其余页面默认可独立工作（互联不依赖米家账号） |
| R3 | 设置页分区合并的 UI 工作量（692 行 VM + 264 行 XAML 并入 381 行页面） | 若 P4 工期超预期，降级方案：`InterconnectSettingsPage` 独立页挂「i」导航组，标记为过渡态 |
| R4 | XAML 资源键冲突 | 盘点结论是无冲突（Desktop 3 个键 vs `Shell*` 前缀），以 XAML 编译器为准 |
| R5 | `AppServices` 与 `App.Current` 双组合根的边界漂移 | 约定：互联域一律走 `AppServices`，设备控制域一律走 `App.Current`，新增跨域依赖需先过设计 |
| R6 | Mica / 自绘标题栏是否吸收进 Desktop 壳 | P5 可选项，默认不做（Desktop 现有壳已可用） |
| R7 | 用户已装旧版两应用并存 | 合并版独立目录，不卸载旧应用；README 注明可手动卸载 HyperConnect 版 |

---

## 9. 文档与约定收尾清单（P5 一并完成）

- `AGENTS.md` §1 判定表与 §3 约束：界面层描述改为「互联走 `MiHome.Interconnect` → `MiHome.Desktop`（互联分区）」；「不进 sln」的项目列表去掉 HyperConnect
- `docs/hyperconnect/06-winui3-rewrite.md`：代码落点表加注「UI 已并入 `MiHome.Desktop`」
- `docs/micontinuity/03-architecture.md`、`docs/PROJECT-SUMMARY.md`：同步单应用架构
- `README.md`：桌面端章节合并、数据目录说明更新
- 本次合并不新增任何「明确不做」项（能力范围与既有清单一致）

---

## 10. 实施结果（2026-11-02）

### 10.1 与设计稿的差异

| 项 | 设计稿 | 实际落地 |
| --- | --- | --- |
| 设置 UI（R3） | 风险项：692 行 VM + 264 行 XAML 并入 381 行设置页，工期超预期则降级为独立页 | **未降级**：改成 `InterconnectSettingsControl`（UserControl）整块嵌入桌面端设置页「设备互联」分区；页头、主题卡与嵌套 `ScrollViewer` 移除，主题统一由桌面端设置页管理 |
| 旧数据目录 | 原样保留作回滚安全网 | 按用户追加要求**迁移成功后删除**旧设置/历史/崩溃日志，并回收空目录（`SettingsStore.MigrateLegacy`） |
| 导航 | 8 个互联入口 | 7 个：概览 / 设备互联 / 互联设备 / 文件互传 / 妙享桌面 / 屏幕镜像 / 更多协同（键鼠·剪贴板共用一页）；扩展屏分区随 2026-11-04 移出范围下架 |
| `ShellViewModel` | 未明确 | 删除（只服务旧壳的状态栏） |
| WinAppSDK | 统一到 2.6.4 | 已统一；`MiHome.Desktop` 编译 0 警告 0 错误 |

### 10.2 代码改动清单

| 动作 | 文件 |
| --- | --- |
| 新增 | `Mvvm/ObservableObject.cs`（完整版）、`Mvvm/BoolToVisibilityConverter.cs` |
| 新增 | `Services/InterconnectSettings.cs`（31 个互联设置字段）、`Services/SettingsService.cs`（门面）、`Services/AppServices.cs`、`InterconnectSession.cs`、`SmartShareSession.cs`、`MirrorWindowHost.cs`、`WindowInterop.cs`、`NotificationService.cs` |
| 新增 | `Views/InterconnectHomePage`、`InterconnectDevicesPage`、`ConnectPage`、`TransfersPage`、`ScreenPage`、`MirrorPage`、`CapabilitiesPage`、`Views/Controls/InterconnectSettingsControl` + 两个既有控件 |
| 新增 | 7 个互联 ViewModel（含 `InterconnectSettingsViewModel`） |
| 修改 | `App.xaml`（并入 Fluent 2 令牌与转换器）、`App.xaml.cs`（`AppServices.Initialize` / `StartAsync` / `ShutdownAsync`、`SelectNav`、`WindowHandle`、`StartOnInterconnect`）、`ShellPage.xaml(.cs)`（互联导航分组 + 参数化「更多协同」）、`SettingsPage.xaml`（嵌入互联分区）、`LoginPage.xaml(.cs)`（「暂不登录，只用设备互联」旁路）、`AppSettings.cs`（`Interconnect` 嵌套节 + 统一目录 + 迁移）、`MiHome.Desktop.csproj`（引用 `MiHome.Interconnect`） |
| 删除 | `src/MiHome.HyperConnect`（45 个跟踪文件，含 `xc-err.txt` / `xc-out.txt` 残留）、`Infrastructure/ObservableObject.cs` |
| 构建/CI | `build/build.cs` 删 `BuildHyperConnect`；`ci.yml` 删 `hyperconnect` 作业、desktop 缓存键加 Interconnect csproj |
| 文档 | `AGENTS.md`、`README.md`、`docs/hyperconnect/{README,06,08,09,10,11}`、`docs/micontinuity/{README,03}`、`docs/PROJECT-SUMMARY.md` |

### 10.3 验证

| 项 | 结果 |
| --- | --- |
| `dotnet build src/MiHome.Desktop` | ✅ 0 警告 0 错误 |
| `dotnet build MiHome.sln` | ✅ 0 警告 0 错误 |
| `dotnet test --filter "Interconnect\|NativeHost\|FileTransfer\|SmartShare"` | ✅ 267 通过 / 0 失败 |
| GUI 启动冒烟 | ⏳ 未执行：本环境未启动桌面窗口，需在目标机 `dotnet run --project src/MiHome.Desktop` 验证互联 7 页与"找不到宿主时保持未连接并显示原因"（不回退 Mock） |
| 迁移分支 | ⏳ 未执行：需用真实旧目录（`%LOCALAPPDATA%\MiHome.NET\desktop`、`%LOCALAPPDATA%\MiHome.HyperConnect`）跑一次首次启动验证 |
