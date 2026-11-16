# 11. Fluent 2 界面适配（WinUI 3）

本文件记录 `src/MiHome.Desktop` 从旧深色皮肤改成 **Fluent 2（Windows 11 设计语言）**
的那一层改动，以及验证方式。协议与业务语义没有变化（`MiHome.Interconnect` 未改动）。

---

## 11.1 改造前 / 后

| 维度 | 改造前 | 改造后 |
| --- | --- | --- |
| 主题 | `RequestedTheme="Dark"` 写死，只有一套深色渐变 | Light / Dark / HighContrast 三套 `ThemeDictionaries`，跟随系统 |
| 导航 | 自绘图标栏（56px）+ 二级列表（196px），手写胶囊按钮模板与选中态 | `NavigationView`（`PaneDisplayMode=Left`，232px）+ 页脚 `PaneFooter` + 系统自带选中指示条 |
| 窗口背景 | `LinearGradientBrush` 三色渐变 | `MicaBackdrop`（不支持 Mica 的 Win10 回落 `ShellWindowBrush` 纯色底） |
| 标题栏 | 自绘，窗口按钮颜色写死为浅色（深底可用） | 自绘，`AppWindow.TitleBar` 颜色按 `ActualTheme` 计算，主题切换时刷新 |
| 颜色 | 页面里大量 `#xxFFFFFF` 直接写死 | 统一走 `Shell*` 令牌（`{ThemeResource}`），令牌在 App.xaml 主题字典里定义 |
| 圆角 | 10 / 16 / 19 / 20 混杂 | 控件 4、卡片 8（Fluent 2 两档） |
| 字号 | 9.5 / 10.5 / 11 / 11.5 / 12 / 12.5 / 13 / 17 / 19 | 12 / 14 / 20 / 24 四档，走 `Shell*TextStyle` |
| 按钮 | 自绘模板（丢失焦点视觉与键盘态） | 原生 `Button` 模板，只覆盖底色 / 圆角等属性 |
| 页头 | 卡片包一层「图标 + 标题」 | 36×36 强调色图标块 + 20px 标题 + 12px 描述（与三个能力分区联动字形） |

> 品牌色（米橙 logo、蓝色手机示意图）保留为跨主题常量，不随主题变化。

---

## 11.2 令牌层（`App.xaml`）

`ResourceDictionary.ThemeDictionaries` 里按 `Light / Dark / HighContrast` 三套给出同一批 key：

| key | 用途 | Light | Dark |
| --- | --- | --- | --- |
| `ShellWindowBrush` | 窗口底（无 Mica 时的回落） | `#F3F3F3` | `#202020` |
| `ShellBackgroundBrush` | 页面底 | 透明 | 透明 |
| `ShellCardBackgroundBrush` | 卡片底 | `#B3FFFFFF` | `#14FFFFFF` |
| `ShellCardBorderBrush` | 卡片描边 | `#0F000000` | `#1AFFFFFF` |
| `ShellDividerBrush` | 分割线 | `#14000000` | `#12FFFFFF` |
| `ShellPrimaryTextBrush` / `Secondary` / `Tertiary` | 文字三级 | `#E4000000` / `#9E000000` / `#72000000` | `#FFFFFFFF` / `#9EFFFFFF` / `#72FFFFFF` |
| `ShellAccentBrush` / `ShellOnAccentBrush` | 强调色 / 强调色上的前景 | `SystemAccentColor` / 白 | `SystemAccentColor` / 黑 |
| `ShellStatusOnlineBrush` / `ShellWarningBrush` | 在线 / 警告 | `#0F7B0F` / `#9D5D00` | `#6CCB5F` / `#FCE100` |
| `ShellIllustrationFillBrush` / `Stroke` / `Detail` / `Shadow` | 示意图材质 | 4%/14%/30%/8% 黑 | 10%/20%/40%/20% 白 |
| `ShellMediaSurfaceBrush` | 投屏画面宿主底（固定深色） | `#FF111111` | `#FF111111` |
| `ShellHeroScreenBrush` / `ShellHeroPaneBrush` | 设备互联页的设备示意图 | 浅蓝 / 浅黄渐变 | 深蓝 / 深橄榄渐变 |
| `ShellSurfaceBrush` / `ShellSurfaceStrokeBrush` | 设备外壳与描边 | 白 / 15% 黑 | 20% 白 / 33% 白 |

HighContrast 一套全部落到 `SystemColor*`（`WindowColor` / `WindowTextColor` / `GrayTextColor` /
`HighlightColor` / `HighlightTextColor`），保证高对比模式下由系统接管配色。

字号 / 样式：

| 样式 | 字号 / 字重 | 用途 |
| --- | --- | --- |
| `ShellPageTitleStyle` | 24 / SemiBold | 页面主标题 |
| `ShellSubtitleStyle` | 20 / SemiBold | 分区页头 |
| `ShellSectionTitleStyle` | 14 / SemiBold | 卡片标题、分组标题 |
| `ShellBodyStyle` / `ShellSecondaryBodyStyle` | 14 / 常规 | 正文 |
| `ShellDescriptionStyle` / `ShellCaptionStyle` | 12 / 三级、二级色 | 说明文字 |
| `ShellCardStyle` | 卡片材质 + 1px 描边 + 圆角 8 | 所有卡片 |

> 页头（`PageHeaderControl`）只有「页名 + 状态副标题」两行文字，不再带强调色图标块：
> 页名在左侧导航里已有对应项，顶部再加一块图标只会比内容更抢眼。

> ⚠️ 自定义资源（`BoolToVisibilityConverter`）必须声明在 `ThemeDictionaries` **之后**：
> WinUI 的 XamlCompiler 在 `ThemeDictionaries` 之前遇到自定义类型资源时会静默退出（exit 1，无错误明细），
> 表现为 `MSB3073`。这是本次踩到的构建坑，已按「转换器放到字典末尾」规避。

---

## 11.3 外壳（`MainWindow`）

- `NavigationView`：9 个菜单项 + 内置「设置」页脚项；选中态、悬停、焦点视觉、键盘导航全部交给控件。
- 页脚 `PaneFooter` 显示连接状态（原生；不再有 Mock 模式指示），单行 + 省略号，不再被面板宽度截断。
- 页面映射（`Tag → Page`）：

| Tag | 菜单项 | 页面 |
| --- | --- | --- |
| `home` | 首页 | `HomePage` |
| `dashboard` | 互联概览 | `DevicesPage`（设备面板 + 两张能力卡片：小米互传 / 妙享桌面；屏幕扩展卡片 2026-11-04 移出） |
| `connect` | 设备互联 | `ConnectPage`（五个开关） |
| `transfers` | 小米互传 | `TransfersPage` |
| `screen` | 妙享桌面 | `ScreenPage` |
| `mirror` | 屏幕镜像 | `MirrorPage` |
| ~~`extension`~~ / `keyboard` / `clipboard` | ~~屏幕扩展 /~~ 键鼠共享 / 跨设备剪贴板（屏幕扩展 2026-11-04 移出范围） | `CapabilitiesPage`（现为两分区） |
| 内置设置项 | 设置 | `SettingsPage` |

页面内快捷入口（首页卡片、设备面板「设备互联设置」、能力卡片）仍调用 `MainWindow.SelectNav(tag)`：
已是当前项时直接重放导航（保证同页换分区仍然生效），否则改 `SelectedItem` 由控件触发。

---

## 11.4 验证

| 项 | 方式 | 结果 |
| --- | --- | --- |
| 编译 | `dotnet build src/MiHome.Desktop/MiHome.Desktop.csproj` | 0 警告 0 错误 |
| 启动 | 直接运行 `MiHome.HyperConnect.exe`（非打包 + 自带 WindowsAppSDK） | 窗口正常，Mica / 主题字典 / NavigationView 生效 |
| 页间切换 | UI Automation 依次选择「屏幕扩展 / 跨设备剪贴板 / 设置」（2026-11-04 前记录；屏幕扩展分区现已下架） | 三次切换均成功，进程存活，`%LOCALAPPDATA%\MiHome.HyperConnect\crash.log` 未新增 |
| 回归 | `MiHome.Interconnect` 未改动 | 未跑（改动不触及协议层） |

> 运行态截图见提交说明，不随仓库提交。

---

## 11.5 本轮补齐的 Fluent 2 项

| 项 | 做法 | 落点 |
| --- | --- | --- |
| 设置页 SettingsCard 式布局 | 每项统一为「图标块 + 标题 + 描述 + 右侧控件」，去掉散落的裸按钮与调试开关 | `Views/SettingsPage.xaml` |
| 高级项折叠 | 数据来源（不提供 Mock 开关，找不到宿主时保持未连接并显示原因）、原生宿主、投屏嵌入、环境自检、诊断、更新收进 `Expander` | 同上 |
| 错误 / 状态提示 | 页面底部统一 `InfoBar`，不再只靠灰色文本 | `SettingsPage`、`CapabilitiesPage`、`ScreenPage`、`MirrorPage`、`TransfersPage` |
| 诊断信息折叠 | 跨设备剪贴板的事件流收进「同步事件（诊断）」`Expander`，默认不占首屏 | `CapabilitiesPage` |
| 页头统一 | 图标块 + 20px 标题 + 12px 说明，文件互传页补齐页头图标 | `TransfersPage` 等 |
| 窄窗口自适应 | 宽度 < 860 时自动收起 `NavigationView` 面板并显示汉堡按钮 | `MainWindow.xaml.cs` `OnShellSizeChanged` |
| 主题手动切换 | 设置页「外观」：跟随系统 / 浅色 / 深色；写入 `settings.json` 并即时刷新标题栏 | `SettingsService.ThemeMode`、`SettingsViewModel.ThemeIndex`、`MainWindow.ApplyThemePreference` |
| 设备面板按类型呈现 | 手机 / 平板各自示意图与快捷能力入口；无设备时显示空状态与扫码按钮 | `DevicePanelControl.xaml` |
| 扫码添加可见 | 设备页顶部出现扫码卡片（二维码内容 / 状态 / 取消 / 重新生成） | `DevicesPage.xaml` |
