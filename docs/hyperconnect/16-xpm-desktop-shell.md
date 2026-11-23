# 16 · 小米电脑管家壳（6.0.0.39）反编译与主窗口复刻

这份文档是本轮「反编译 + 按功能适配」的记录：**壳长什么样、数值从哪来、我们映射到哪些文件**。
只写实测到的数字，不写推测。

---

## 16.1 反编译源与重跑命令

| 项 | 值 |
| --- | --- |
| 安装目录 | `C:\Program Files\MI\XiaomiPCManager\6.0.0.39` |
| 主程序集 | `XiaomiPCManager.dll`（28.6 MB，WPF + WebView2） |
| 工具 | `ilspycmd 11.2.0`（`dotnet tool`，`-p` 会把 BAML 一起还原成 XAML） |
| 产物 | `artifacts/decompile/xpm-project/`：**604 个 .cs + 39 个 .xaml**，30 MB |
| 网页资源 | 同目录 `dist/`（React 打包产物，主窗口界面在这里） |

```powershell
# 反编译（PowerShell，路径带空格必须用 & 调用）
& "$env:USERPROFILE\.dotnet\tools\.store\ilspycmd\11.2.0.10050\ilspycmd.win-x64\11.2.0.10050\tools\any\win-x64\ilspycmd.exe" `
  -p -o "F:\Code\Dotnet\MiHome\artifacts\decompile\xpm-project" `
  "C:\Program Files\MI\XiaomiPCManager\6.0.0.39\XiaomiPCManager.dll"
```

> `artifacts/` 在 `.gitignore` 里，`Clean` 会清掉；需要时按上面的命令重跑，别依赖它长期存在。
> `ilspycmd` 装的是 `win-x64` 变体，目录里的 `ilspycmd.cmd` 能被 cmd 调用，但从 bash 里直接调
> 会因为 `%*` 展开丢引号，用 PowerShell 调 `exe` 最稳。

## 16.2 关键结论：哪一层才是 WPF 壳

反编译后 C# 侧的窗口只有这些：

| 产物 | 形态 | 说明 |
| --- | --- | --- |
| `XiaomiPCManager2/MainWindow.xaml` | **8 行** | `Border` + `wv2:WebView2`。**主窗口界面是网页，不是 XAML** |
| `XiaomiPCManager2.ControlCenter.Views/ControlCenterWindow.xaml` | 11 行 | 328×568 透明浮层，四层亚克力 + `Frame` |
| `XiaomiPCManager2.ControlCenter.Views/MainViewPage.xaml` | 286 行 | 控制中心首页（账号头 / 设备卡片 / 功能宫格） |
| `XiaomiPCManager2.Tray/TrayPopupWindow.xaml` + `.cs` | 3 行 + 227 行 | 托盘右键菜单，菜单项在代码里拼 |
| `themes/lighttheme.xaml` / `darktheme.xaml` | 213 / 230 行 | 全部画刷键值（我们 `Colors.*.xaml` 的来源） |
| `controlcenter/resources/controlcenterstyles.xaml` | 721 行 | 控制中心全部控件模板 |
| `XiaomiPCManager2.Popups.Views/*`、`Notifications/*`、`MiDrop.Views/*` | 各 1~100 行 | 弹窗 / 通知卡 / 互传窗口 |

所以：**「复刻 WPF 壳」= 控制中心 + 托盘 + 弹窗 + 主题；「复刻主窗口」= 从 `dist/` 的网页里取布局**。
主窗口 C# 侧只有 `WindowChrome`（`CaptionHeight=0`、`GlassFrameThickness=0`）和 0.8px 白描边。

## 16.3 主窗口（来自 `dist/static/css`）

网页按 1160×756 设计，`rem` 由 JS 动态算：`rem = 20 * min(innerWidth/1160, innerHeight/756)`，
即**设计态 1rem = 20px**。对照表：

| 部件 | CSS | 像素（设计态） |
| --- | --- | --- |
| 顶栏 | `top-bar` h `2.4rem`、padding `0 .8rem` | 48 高、左右 16，整条 `-webkit-app-region: drag` |
| 品牌标志 | `brand-logo` `.8rem` + `margin-right .2rem` | 16×16、右间距 4 |
| 品牌名 | `brand-name` `font-size .7rem` / `line-height .9rem` | 14 号、行高 18、`rgba(0,0,0,.8)` |
| 账号按钮 | `avatar-btn` w `1.4rem`、`margin-right 6.4rem` | 28 宽，右侧给窗口按钮留 128 |
| 窗口按钮 | `window-control__*-wrapper` padding `0 1.1rem`，图标 `1rem` | 每个 64 宽、图标 20，只有**最小化 + 关闭** |
| 内容顶距 | `container` padding-top `2.8rem` | 56（48 顶栏 + 8） |
| 图标导航栏 | `side-bar` w `4.8rem` | 96 宽 |
| 导航项 | `nav-btn` `3.2rem × 3rem`、margin `0 .8rem 1.2rem`、radius `.4rem`、padding `.3rem` | 64×60、左右 16、下 24、圆角 8、内边距 6 |
| 导航图标 / 标签 | `nav-btn__icon` `1.4rem`；`nav-btn__label` `font .6rem`、`scale(.8333)` | 图标 28；标签 12 号再缩到约 10 |
| 导航选中 / 悬停 | `--pm-bg-tab` / `--pm-bg-tab-hover` / `--pm-color-link` | 白 40% / 黑 3.9% / `#3482ff` |
| 内容区 | `computer-admin` padding `0 1.6rem 1.6rem 0` | 右、下各 32 |

深色对应值：`text-primary` 白 89.8%、`text-app` 白 69.8%、`bg-tab` 白 20%、`bg-tab-hover` 白 26.7%。

## 16.4 控制中心（来自 XAML，可 1:1 对照）

| 部件 | 实测 |
| --- | --- |
| 窗口 | 328×568 固定、`AllowsTransparency`、`Topmost`、不进任务栏；内容 `Border` 0.8px `#28FFFFFF` |
| 背景 | 四层：`AcrylicLayerBase/Body/Lift/Tint` 依次叠加 |
| 内容栈 | `StackPanel Width=280`、`Margin 0,24,0,24`、水平居中 |
| 账号头 | 头像 42 圆、昵称 16 号 MiSansMedium、副标题 12 号 |
| 卡片 | `GlassCardBorder`：圆角 16，四段渐变描边（端点亮、中段 48/255 透明），阴影 `Blur 40 / Opacity .06` |
| 设备面板 | 卡高 70，设备 46 圆底 + 32 图标、右间距 16，「更多」46 圆角 23 + 16 图标 |
| 状态提示条 | 宽 280、最小高 36、圆角 12、底 `#E6EFFF`、边 `#99C0FF`、11 号字 |
| 功能宫格 | 宽 296、`UniformGrid Columns=4`、格子 74×88；圆 52 + 1.5 渐变描边、图标 26、标签 11 号（行高 20、上间距 6） |
| 子页头 | 高 48、`Margin 8,0,20,0`、返回 32×32 圆角 6、标题 14 号 |
| 托盘菜单 | 项 140×32（带副标题 44）、12 号、圆角 4、padding `8,4`、分隔线 1px + 上下 4 |

## 16.5 我们的映射（按功能适配，不逐像素）

| 官方 | 我们 | 备注 |
| --- | --- | --- |
| 主窗口 = WebView2 | `MainWindow.xaml` 全 WPF | **不引 WebView**（AGENTS 硬约束），按 16.3 的结构重画 |
| 96 图标栏 nav-btn | `Themes/Controls.xaml` → `NavRailItemStyle` + `MainWindow.BuildNavigation()` | 64×60、图标 28、标签 11；选中 = `#3482FF` 文字 + 40% 白底 |
| 顶栏账号 / 窗口按钮 | `TopBarAccountButtonStyle`、`CaptionButtonStyle`、`CloseCaptionButtonStyle` | 只保留账号 + 窗口按钮，控制中心不再占顶栏（官方本来就只放托盘）；窗口按钮按 Windows 习惯补回最大化 / 还原（官方 `CanMinimize` 只有最小化 + 关闭） |
| 四层亚克力控制中心 | `Views/ControlCenterWindow.xaml` | 保留我们自己的 48 头部（返回 + 「主界面」），官方没有 |
| GlassCardBorder | `CardStyle` + 显式 `CornerRadius=16` | WPF `Border` 的渐变描边做不到四段，用 `CardBorderBrush` 近似 |
| MainViewPage 宫格 | `Views/InterconnectHomeView.xaml` | 四个能力项固定，不做官方的「编辑与排序 / 可添加分组」 |
| 电池性能模式卡 | **不做** | 与互联无关（AGENTS §1 不实现范围） |
| 设备 / 耳机 / 平板等子页 | 只保留设备详情、互传、投屏、剪贴板 | 其余设备族不在产品线内 |

## 16.6 本轮改动清单

- `MainWindow.xaml`：标题栏改成官方顶栏（品牌 + 账号 / 最小化 / 最大化 / 关闭），左侧 216 文字导航换成
  96 图标栏，内容区右下留白对齐官方。
- `MainWindow.xaml.cs`：`BuildNavigation()` 去掉分组标题、标签改竖排、剪贴板项标签缩为「剪贴板」并加 ToolTip；
  顶栏窗口按钮补齐最小化 / 最大化（还原）/ 关闭，最大化时换「两个错开方框」的还原图标并去掉圆角与描边。
- `Themes/Controls.xaml`：新增 `NavRailItemStyle`、`CaptionButtonStyle`、`CloseCaptionButtonStyle`；
  删除旧的 `NavItemButtonStyle`。
- `Themes/Colors.Light.xaml` / `Colors.Dark.xaml`：新增 `TitleBarTextBrush`、`CaptionHover/PressedBrush`、
  `NavRailForeground/Hover/Active/ActiveForegroundBrush` 七个键（值取自 16.3 的 CSS 变量）。

### 16.6.1 导航收口（2026-11-19 追加）

- **去掉「设备互联」导航项**：它和「概览」用同一个彩点图标（`btnicon/deviceCenterLogo`），
  「概览」页里本来就有设备大图与「管理设备」入口，导航上再放一项等于重复。
  设备列表页（`DeviceCenterView`，Tag `devices`）仍然存在，只是不进导航，从概览进入；
  控制中心的「设备互联」入口照旧走 `InterconnectHost`。
- 导航项事件从 `Checked` 改为 **`Click`**：停留在「设备互联」这类不在导航里的页面时，
  导航项仍是选中态，点同一个项不会触发 `Checked`，改成 `Click` 才能回到该页；
  程序化跳转（托盘 / 控制中心）改为 `Navigate()` 里显式 `ShowPage()`。

### 16.6.2 顶栏账号信息（2026-11-19 追加）

官方顶栏右侧只有一个 1.4rem（28）的圆头像，点击进设置；我们保留同尺寸圆头像，并在右侧补一个昵称：

| 项 | 来源 / 行为 |
| --- | --- |
| 头像 | `get_login_info` 的 `user_icon`（远端图，`DecodePixelWidth=48`），无图时退回昵称首字底板 |
| 昵称 | `user_name`；未登录显示「未登录」，已登录但没昵称显示「已登录」 |
| Tooltip | `小米账号：<uid>` |
| 点击 | 切到「运行环境」页（登录 / 账号态都在那里） |
| 刷新时机 | 窗口 `Loaded`、每次 `Activated`（从官方登录窗回来能立刻更新）、`InterconnectSession.StateChanged` |

两个实现要点：

- **不能在 `MainWindow` 构造函数里碰 `AppServices`**：主窗口先于 `OnStartup` 里的 `Initialize` 建出来，
  会话事件的订阅放到 `Loaded` 里。
- **`get_login_info` 会偶发回空**：同一次启动里第一次拿到 `lytree / 2218394416`，下一次可能回 `null`。
  界面缓存最后一次成功的 `PcAccountInfo`，只有明确登出才清空；同时退回
  `interconnect.getAccountStatus`（只有登录态 + uid）兜底，避免头像昵称闪回「未登录」。
  实测启动第一次常常只拿到 uid，所以「已登录但没昵称」也会按 2.5 秒间隔重试（最多 3 次），
  日志里能看到 `未登录 → 已登录（uid） → lytree（uid）` 的收敛过程。

### 16.6.3 图标统一（2026-11-19 追加）

安装目录里的 SVG 是给官方网页配的**彩色插画**（彩色三圆点、橙色文档、蓝色信息圆），和线性控件混在一起风格很乱。
现在主壳与概览页统一到一套自绘线性图标：

| 规则 | 值 |
| --- | --- |
| 文件 | `src/MiHome.Desktop/Themes/Icons.xaml`（`StreamGeometry`，随 `App.xaml` 合并） |
| 网格 / 描边 | 24×24、`StrokeThickness=1.5`、圆头 + 圆角（`Round`） |
| 颜色 | 只用 `Stroke`，取使用处的 `Foreground`：导航项选中即 `#3482FF`，卡片里取 `TextPrimaryBrush` |
| 尺寸 | 导航 24、页内按钮 14~20、顶栏 18 |
| 图标 | 概览（四宫格）、互传（双向箭头）、妙享桌面（显示器）、剪贴板、设备互联（手机）、运行环境（心跳）、通知（铃铛）、日志（文档）、设置（滑杆） |

**仍然保留彩色 SVG 的地方**：设备行里的机型图标（`DeviceTypeIcon`）、空态插图、控制中心首页的四项功能圆钮——
它们本身就是产品插画 / 官方控制中心的视觉，不属于「界面图标」这一层。

### 16.6.4 顶栏收口与品牌图标（2026-11-19 追加）

- **删掉顶栏的「控制中心」按钮**：官方顶栏右侧只有头像和窗口按钮，控制中心只在托盘里。
  我们的主窗口多放了一个面板图标，既和账号按钮挤在一起，也和官方层次不符。
  现在顶栏右侧 = 账号（头像 + 昵称）→ 最小化 → 最大化 → 关闭；控制中心从**托盘左键 / 右键菜单**进入
  （`App.ShowControlCenter` 仍在，只是不再有顶栏入口），`TopBarIconButtonStyle` 与 `IconPanel` 几何一并删除。
- **重做应用图标** `src/MiHome.Desktop/Assets/mihome.ico`：原来的图标是安装目录里的彩色渐变蝴蝶结
  （白底、无透明、形状偏细），16px 托盘里糊成一团，和现在的线性界面也不搭。
  新图标 = **品牌蓝圆角方块（`#2F79FF → #7CB2FF`）+ 白色双向箭头**，与导航「小米互传」图标同源。
  - 10 个尺寸（16/20/24/32/40/48/64/96/128/256），**逐尺寸绘制**而不是单图缩放，≤24px 单独加粗笔触与箭头；
  - 同一份 `.ico` 同时用于窗口顶栏（`AppIcon`）、任务栏、托盘（`TrayIconService`）、exe（`ApplicationIcon`）；
  - 生成脚本 `tools/make-icon.py`（PIL，可重跑）：`python tools/make-icon.py src/MiHome.Desktop/Assets/mihome.ico`
    —— 脚本会额外输出 `.preview.png` / `.preview-dark.png`，用于在浅色 / 深色背景下检查各尺寸。

### 16.6.5 账号详情浮层（2026-11-19 追加）

**官方怎么做的**：顶栏 `avatar-btn` 的 onClick 是 `settings, true` —— 点头像直接打开 560 宽的设置弹窗，
账号信息是弹窗里的第一张 `.settings-card`：

| 官方元素 | 结构 / 数值（rem=20） |
| --- | --- |
| `.account-logged-in` | 横向 flex，padding 16、圆角 12、底色 `--pm-bg-settings-card`、下边距 24 |
| `.account-avatar` | 32×32 圆（`border-radius:1.4rem`） |
| `.account-name-text` | `user_name`，600 字重、14 号、主文字色、超长省略 |
| `.account-id` | `user_id`，11 号、次要文字色（官方没写「小米ID」前缀，就一个裸 ID） |
| `.account-actions` | 右侧三点，hover 才展开菜单：**管理**（跳 `account.xiaomi.com`）/ **退出登录**（危险项） |
| `.account-not-login` | 未登录时整行可点，文案「点击头像登录」 |

**我们的实现**：`Views/AccountFlyout.xaml`（UserControl）+ `MainWindow.xaml` 里的 `Popup`。
没有照搬「点头像跳设置页」，而是就地展开一张 320 宽的卡片 —— 我们本来就有独立的设置页，
再叠一个设置弹窗会重复；官方那张卡的层级（头像 / 昵称 / ID / 管理 / 退出）则原样保留。

| 我们的元素 | 说明 |
| --- | --- |
| 头像 44 圆 | `user_icon`，`DecodePixelWidth=88`；无图时昵称首字底板 |
| 昵称 + 「已登录」 | 15 号 Medium / 11 号次要色 |
| 小米ID + 复制 | 官方只显示裸 ID，这里给标签 + 一键复制（`Clipboard.SetText`） |
| 登录状态 | 已登录 / 未登录，便于和「服务不可用」区分 |
| 账号管理 | 打开 `https://account.xiaomi.com/`（默认浏览器），打开后收起浮层 |
| 退出登录 | 红字 + 红色门形图标；点击就地展开二次确认（官方也是先确认），确认后调 `request_logout` |
| 未登录态 | 「未登录 / 点击登录小米账号」整行可点，走官方 `MiUserLogon.exe`（`request_login`） |

**新增的账号能力**（`src/MiHome.Interconnect/PcBusiness/PcBusinessAccountClient.cs`）：

- `RequestLogoutAsync()` → `request_logout`；
- `PcAccountParser.ParseLogout()`：比 `get_login_info` 宽容一档 —— **没有 `is_login` 时只要 `code == 0` 就按已退出处理**
  （照抄 `AccountService.ParseLogoutResponse`）；
- `InterconnectSession.RequestPcLogoutAsync()` 返回 `bool`，供界面判断是否成功。

**三个实现坑**：

1. **`Popup` 不在可视树里，`PlacementTarget="{Binding ElementName=AccountButton}"` 解析不到**
   —— 绑定时 target 为 `null`，`Placement=Bottom` 退化成「跟随鼠标位置」，
   浮层会从点击处展开、看起来偏左偏下。必须在 code-behind 里 `AccountPopup.PlacementTarget = AccountButton;`。
2. **`StaysOpen=False` 会吃掉打开它的那次点击**：直接 `IsOpen = true` 会被同一次 MouseUp 当成外部点击关掉，
   要 `Dispatcher.BeginInvoke(DispatcherPriority.Input, ...)` 推迟到点击处理完之后。
3. **水平定位不要用按钮宽度猜**：账号按钮右边还有三枚窗口按钮，按按钮右对齐会显得浮层偏左。
   现在按窗口右边缘算：`offset = 窗口宽 - 12 - 332 - 按钮左边距`（332 = 卡片 320 + 左投影留白 12）。

**刷新链路**：浮层不自己打管道，由 `MainWindow.RefreshAccountAsync` 调 `Apply(...)` 推进来，
所以顶栏和浮层永远是同一次读取的结果；登录 / 退出成功后 `AccountChanged` → 清 `_cachedAccount` 与头像缓存 →
重读账号 + 刷新当前页。`hostAvailable` 用「业务管道是否回过包」判断（未登录时 `get_login_info` 也会正常回包），
用来区分「没登录」和「小米电脑管家没运行」。

### 16.6.6 概览改版与设置归一（2026-11-19 追加）

**概览页**（`Views/InterconnectOverviewPage.xaml`）从「左设备列表 + 右四张状态卡」改成两栏：

| 区域 | 内容 |
| --- | --- |
| 左 | 左上设备名 + 下拉箭头（点开浮层切换设备）→ 150 产品大图（展示用，不再点击跳转）→ 电量 / 在线 / 机型 → 底部两枚胶囊操作：设置为常用（`switchDevice`，已置顶则显示「已设为常用」并禁用）、响铃查找（`ringDevice`，响铃中变「停止响铃」） |
| 右 | 三张能力卡：小米互传（状态 + 可互传设备数 + 拖拽区 + 发送文件）、妙享桌面（状态 + 打开 / 断开）、跨设备剪贴板（开关 + 当前内容 + 刷新内容）；底部的「设备互联 · N 台设备 · 管理设备」一行已去掉（2026-11-19） |

- **去掉所有「更多 ›」**：卡片底部只留主按钮，互传 / 妙享桌面 / 剪贴板仍可从左侧导航进入详情页。
- **左卡对齐官方概览（2026-11-20）**：设备切换从顶部圆点改成「设备名 + 下拉」浮层；
  原左卡的「协同功能」两块入口（妙享桌面 / 小米互传）下线，这两个能力仍由右侧卡片提供；
  能力位摘要不再显示在左卡。**设备详情页不再有入口（2026-11-19）**：概览大图、控制中心设备磁贴、
  设备列表整行都只做选中，不再 `NavigateMain("detail")`。
- **互传卡支持拖拽**：拖拽区按 `DevicesViewModel.CanSendFiles` 判定光标与提示，
  松手走 `DevicesViewModel.SendFilesAsync`（与互传页共用 `TransferDropPolicy`，不另写一份校验）。
- **剪贴板卡直接显示内容**：`Services/ClipboardContentReader` 只读本机剪贴板当前内容（文本裁剪到 4 行 / 280 字，
  图片给缩略图，文件列前 3 个文件名），页面打开期间每 2 秒回读一次，卸载即停；
  **不监听、不留历史、不落盘**，同步本身仍由小米电脑管家负责。手机复制的内容由原生写进本机剪贴板，
  所以这里看到的就是刚拿到的那一条。

**设置页**（`Views/SettingsPage.xaml`）只留软件设置：

| 分组 | 分区 |
| --- | --- |
| 软件设置 | 外观、通知、托盘与启动 |
| 关于 | 版本与更新入口 |

- 互联三项的设置项放在各自的功能页（2026-11-19 按用户要求调整），且**同一视图按宿主分流**：
  主窗口左侧菜单里的这三页只留设置（互传拖放 / 设备列表、妙享桌面共享控制、剪贴板当前内容都隐藏），
  控制中心子页仍保留操作区（`Window.GetWindow(this) is ControlCenterWindow` 判定）。
  - `TransfersView`：到达与完成提醒、接收范围（只读）、文件保存位置；
  - `ScreenView`：控制栏位置、自动隐藏标题栏、任务栏入口、三个快捷键 + 恢复默认；
  - `ClipboardView`：同步开关、开关快捷键、托盘入口回读。
- 接收目录写入链路抽成 `Services/TransferSettingsService`（本地设置 + `setFeatureSetting{fileTransferSaveDirectory}`），
  互传页与设置服务共用，避免两处各写一遍只改到一半。
- **接收范围只有置灰下拉**：`TransferReceiveScope` 只有本机偏好、原生没有对应接口；按官方设置页的样式给
  「仅同账号设备 / 所有人」下拉，但 `IsEnabled=false` 并在副标题写明只存本机偏好，不给看起来能用的假选项。
- 保存位置按官方设置页做成下拉（下载 / 桌面 / 文档 / 当前自定义目录 + 「选择其他目录…」），
  选中即写入 `setFeatureSetting{fileTransferSaveDirectory}`，选「其他目录」才弹目录选择器。
- 妙享桌面的设置用轻量 `SharedDesktopSettingsViewModel`，**不在功能页 new `ScreenViewModel`** 的另一份
  （那个带会话、看门狗与轮询），功能页只在自身 VM 上挂一个 `Settings` 实例。
- `ClipboardView` 直接复用 `CapabilitiesViewModel`（原 `InterconnectSettingsViewModel` 随之删除），
  顶部保留当前剪贴板内容（只读、2 秒回读）。


