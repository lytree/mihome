# AGENTS.md

给 AI / Agent 的仓库级约定。动手前先读本文件；与需求冲突时，以本文件为准并向用户确认。

## 1. 核心规则：只实现「设备互联 + 米家设备控制」产品能力

本仓库有两条产品线，其余能力一律不实现：

1. **设备互联**：电脑管家里「把两台设备连起来」的那一层
2. **米家设备控制**：扫码登录、设备目录与控制、场景、定时、耗材、推送、局域网 / 中枢网关、BLE、
   CLI / MCP / 桌面端等控制台形态，以及桌面端的托盘、挂件、小爱语音等使用体验

**不属于这两条产品线的能力一律不实现**：

- 不写代码、不建项目 / 页面 / 控件、不加设置项与导航入口
- 不补对应接口、协议常量、数据表或 Mock
- 不做「先放个空页面 / 占位入口，以后再补」这种半成品

### 判定方法

问一句：**这个能力是否服务于「两台设备互联」或「米家设备控制」（含其必需的支撑层与桌面体验）？**

| 答案 | 处理 |
| --- | --- |
| 是（互联能力 / 设备控制能力，或其必需的支撑层） | 按现有模式实现：互联走契约层（`MiHome.Interconnect`）→ 界面层（`MiHome.Desktop` 的互联分区）→ 测试；设备控制走 `MiHome.Core` → CLI / MCP / `MiHome.Desktop` → 测试 |
| 否（与两条产品线无关的外围能力） | **不实现**，只在文档的「明确不做」清单里留一行原因，然后回到用户确认 |

拿不准时**不要**按「顺手做掉」处理，先问用户。

### 属于设备互联（可以做）

互联侧只保留 **6 项**能力（2026-11-04 收敛，屏幕扩展整项移出；超出这 6 项的一律不实现，见下方「不属于两条产品线」表）：

1. **小米互传**：文件 / 图片互传、发送（选择器与拖拽）、接收确认、取消、进度与传输列表、热点直连
2. **妙享桌面**：打开 / 激活 / 断开、返回键、控制栏、画面宿主嵌入
3. **设备互联**：设备列表、扫码添加、切换 / 移除 / 响铃、能力位、设为常用
4. **屏幕镜像**：平板镜像开始 / 停止、镜像控制栏与比例
5. **键鼠共享**：边缘触发连接、接管确认
6. **跨设备剪切板**：开关、托盘图标、快捷键、条目粘贴链

- 支撑上述能力的协议与结构：帧编解码、JSON-RPC 服务端 / 客户端、电脑管家 Thrift 门面、
  原生宿主拉起与定位、进程内 Mock 宿主、设备历史、进度归一化

### 属于米家设备控制（可以做）

- 米家云 API：二维码登录、Token 续期、家庭 / 设备 / 场景 / 耗材、属性读写、动作、统计、小爱音箱
- MIoT-Spec、miio2miot 适配、型号定制、模板引擎、翻译与规格缓存
- 局域网 miIO、设备发现、中枢网关本地 MQTT、云 MQTT 推送、场景本地执行、通道降级
- BLE：MiBeacon 广播解析与 Mi Service GATT 客户端
- 控制台形态：`MiHome.Cli`、`MiHome.Mcp`、`MiHome.Desktop`
- 桌面端体验：设备卡片 / 详情、房间分组与排序、场景、定时、趋势曲线、自动化规则与通知、
  托盘常驻、小爱语音输入、主题 / 强调色 / 界面缩放、更新检测、本地缓存
- 支撑上述能力的协议与结构：加密链、MQTT / MIPS 报文、证书、数据表、历史采样、通知通道

### 不属于两条产品线（不实现）

| 类别 | 例子 |
| --- | --- |
| 电脑管家系统工具 | 清理 / 加速、驱动管理、壁纸、ICC 校色、字幕、应用商店、OSD 屏显、屏保 |
| 埋点与遥测 | `onetrack`（`getTrackManager` / `setEnableTrack` / `trackEvent`）—— 也与本项目「隐私优先」的定位冲突 |
| 服务端形态 | `xpmcli` 等服务端工具 |
| miclaw Agent 平台 | `packages/engine*` 等 ≈900 个 TS 模块：Agent、Skills、MCP、`remoteControl`、`superXiaoAi` —— 独立产品线 |
| 原生编解码重写 | H.264、自研传输协议、Miracast RTSP —— 一律经原生宿主 / sidecar 复用，不在 C# 里重写 |
| 与本产品无关的业务 | 米家设备云 API 之外的新增业务域、发行 / 运营 / 账号体系改造 |
| 独立浮层窗口 | 桌面挂件与托盘快捷面板（2026-11-02 合并回主窗口：浮层置顶会压住主窗口内容，且要额外维护定位 / 透明度 / 置顶三套逻辑） |
| 本地 Web 控制台 | `MiHome.Web`（2026-11-02 移除）：手机 / 浏览器远程访问的场景已取消，控制入口只保留 CLI、MCP 与桌面端 |
| 屏幕扩展（2026-11-04 移除） | **驱动层风险判断在前**：屏幕扩展要加载 / 依赖 UMDF / IddCx 虚拟显示驱动，存在引发电脑崩溃（蓝屏）的风险，本项目不承担这类风险，暂不考虑；**技术事实在后**：HC 自身只有 `openNativePanel{panel:"padExtension"}` 未实现桩，真实落地要由电脑管家安装驱动。逆向证据保留在 [docs/xiaomipcmanager/08-v1-v2-execution-report.md](docs/xiaomipcmanager/08-v1-v2-execution-report.md) §8.2 |
| 互联 6 项之外的 9 项（2026-11-03 收敛 8 项 + 2026-11-04 移出屏幕扩展） | 平板协同、应用接续、通知镜像、跨设备低电量提醒、耳机与通话协作、NFC、分布式相机、SMB 远程文件管理、**屏幕扩展**：前 8 项在 6.0.0.39 / 2.0.3.566 上或整族移除（`Earphone` 462→0、`Telephone` 71→0、`NfcShare` 41→0、`CameraCoop` 40→0、`Samba` 7→0），或仅剩符号残留（`PadShare` 210→12、`PadCoop` 116→5），没有可交付契约；屏幕扩展见上一行与 [docs/micontinuity/01-features.md](docs/micontinuity/01-features.md) §1.1 **D. 明确不做** |

## 2. 现有「明确不做」清单（有争议时以这些为准）

| 文档 | 位置 | 内容 |
| --- | --- | --- |
| [docs/micontinuity/01-features.md](docs/micontinuity/01-features.md) | §1.1 **D. 明确不做** | Agent 平台、系统工具、原生编解码、IoT 模块；**互联 6 项之外的 9 项**（平板协同、应用接续、通知镜像、跨设备低电量提醒、耳机与通话协作、NFC、分布式相机、SMB 远程文件管理，2026-11-03 收敛；**屏幕扩展**，2026-11-04 移出，驱动层崩溃风险优先） |
| [docs/micontinuity/05-gap-vs-pcmanager.md](docs/micontinuity/05-gap-vs-pcmanager.md) | 能力矩阵 / P3 段 | 系统工具、`onetrack`、`xpmcli` 列为「建议不做」 |
| [docs/micontinuity/01-features.md](docs/micontinuity/01-features.md) | §1.1 **D. 明确不做**（追加项） | **屏幕扩展（2026-11-04 移出）**：驱动层风险优先——加载 / 依赖 UMDF / IddCx 虚拟显示驱动存在引发电脑崩溃（蓝屏）的风险，本项目不承担，暂不考虑；技术事实是 HC 只有 `openNativePanel{panel:"padExtension"}` 未实现桩，真实落地需电脑管家装驱动 |
| [docs/hyperconnect/05-feature-map.md](docs/hyperconnect/05-feature-map.md) | §5.6 明确不在本次范围 | miclaw Agent、原生编解码；互联 6 项之外的 9 项（2026-11-03 收敛 8 项 + 2026-11-04 移出屏幕扩展） |
| [docs/hyperconnect/06-winui3-rewrite.md](docs/hyperconnect/06-winui3-rewrite.md) | §1 重写边界 | 逐个 TS 模块的「重写 / 不做 / 不重写」 |
| [docs/xiaomipcmanager/04-modules-and-ui.md](docs/xiaomipcmanager/04-modules-and-ui.md) | §4.6 | 独立进程与插件（与互联无关） |

新增「不做」项时，追加到上述清单里一句话原因，而不是只写在提交说明里。

> **2026-11-04 互联口径收敛（7 → 6 项）**：互联侧只保留 6 项（小米互传、妙享桌面、设备互联、屏幕镜像、键鼠共享、跨设备剪切板）。
> **屏幕扩展**整项移出：产品判断优先——屏幕扩展要加载 / 依赖 UMDF / IddCx 虚拟显示驱动，存在引发电脑崩溃（蓝屏）的风险，
> 本项目不承担这类风险，暂不考虑；技术事实是 HC 自身只有 `openNativePanel{panel:"padExtension"}` 未实现桩，
> 真实落地要由电脑管家安装驱动。相关逆向证据（驱动来源、UMDF/IddCx 模板、`MiScreenShare` 产物）保留，
> 见 [docs/xiaomipcmanager/08-v1-v2-execution-report.md](docs/xiaomipcmanager/08-v1-v2-execution-report.md) §8.2。
> 2026-11-03 收敛的 8 项（平板协同、应用接续、通知镜像、跨设备低电量提醒、耳机与通话协作、NFC、分布式相机、SMB 远程文件管理）
> 仍不实现：在 6.0.0.39 / 2.0.3.566 上或整族移除（`Earphone` 462→0、`Telephone` 71→0、`NfcShare` 41→0、
> `CameraCoop` 40→0、`Samba` 7→0），或仅剩符号残留（`PadShare` 210→12、`PadCoop` 116→5）。
> 清单落在 [docs/micontinuity/01-features.md](docs/micontinuity/01-features.md) §1.1 **D. 明确不做**。

## 3. 其他硬约束（改动时会踩到）

- **无 WebView**：界面只用 WinUI 3 原生控件，不引 `Microsoft.Web.WebView2`、不内嵌浏览器、不走 JS 桥；
  电脑管家侧只接协议层，不搬它的网页界面。
- **`MiHome.Interconnect` 保持零第三方依赖**（仅 BCL）且跨平台可构建；它进 `MiHome.sln`，
  而 `MiHome.Desktop`（设备控制 + 设备互联的单一界面）是 `net10.0-windows`，**不进 sln**。
- **没有原生服务就不能跑**：找不到原生宿主 / 电脑管家时**不回退进程内 Mock**，界面保持未连接并显示原因。
  不提供演示数据与手动 Mock 开关，也不保留 `--demo` / 内置示例家庭。
- **控件边框一律自绘，不用系统默认**：按钮 / 输入框 / 下拉框 / 勾选 / 开关 / 滑块 / 列表项 /
  卡片 / 浮层的描边与填充全部由 `src/MiHome.Desktop/Themes/ControlBorders.xaml` 接管
  （1px 平描边、控件圆角 6、浮层 8，聚焦是整圈强调色而非下划线）。页面 XAML 里不要再写
  `CardStrokeColorDefaultBrush`、`ButtonBorderBrush` 这类系统边框画刷，卡片走 `ShellCardStyle` /
  `CardBorderStyle`；新增控件族时改 `tools/gen-control-borders.py` 的 `FAMILIES` 后重新生成
  （`uv run python tools/gen-control-borders.py`），不要手改那份字典。
- **窗口外框也自绘，不再用系统标题栏**：`MainWindow` 走 `Services/WindowChrome.cs`
  —— `WM_NCCALCSIZE` 吃掉系统标题栏与边框，`InputNonClientPointerSource` 把标题栏和四边声明成
  非客户区（WinUI 的内容岛会吃掉 WM_NCHITTEST，光在子类过程里返回 HT* 不生效），拖动 / 双击
  最大化 / 贴边吸附 / 右键系统菜单 / 四边改大小都交给系统。外观在 `Views/MainWindow.xaml`
  （1px 外框 + 圆角 8）+ `Controls/WindowCaptionBar.xaml`（最小化左侧是米家登录状态胶囊，
  再往右三枚窗口按钮，关闭悬停走系统红）。标题栏右侧整块是 `ButtonPanel`，命中测试整块排除在
  拖动区之外，所以新加的按钮放进去就能点、不必再改 `WindowChrome`。
- **窗口默认居中打开**：落位一律走 `Services/WindowPlacement.cs`（按显示器工作区居中），
  不要依赖系统给的默认位置，也不要再加独立浮层窗口。
- **MiSmartShare 原生宿主默认不随包（2026-11-04 产品决定）**：HyperConnect 原生宿主已是主路径，
  发布包**默认不再携带** `smartshare/`（`MiHomeBundleSmartShare` 默认 `false`，`build/smartshare-assets.proj`
  的清单整体跳过）；需要手动恢复时用 `--bundle-smartshare=true`（或直接
  `-p:MiHomeBundleSmartShare=true -p:MiHomeSmartShareSourceDir=<目录>`）。清单仍是资产来源记录（PE import
  闭包），依赖变了要用 `tools/collect-smartshare-files.py` 重算，别手改。运行时仍优先用随包宿主
  （`SmartShareHostLocator` → `SmartShareHostLauncher`）、没有随包再走电脑管家的 `LaunchHosts`；
  两条都没有时不回退进程内服务，屏幕镜像 / 键鼠共享等 padshare 能力显示「不可用」。

## 4. 构建与测试

```bash
dotnet build
dotnet build src/MiHome.Desktop      # Windows 专用界面（不在 sln 里，单独构建）
dotnet test                     # 只跑与本次改动相关的用例，不做全量
dotnet test --filter <表达式>    # 定向跑某个测试类 / 方法
```

也可以走 `build/build.cs`（Cake.Sdk 单文件脚本，target 与 CI 步骤一一对应；需要 .NET 10 SDK，
且必须在仓库根目录执行）：

```bash
dotnet run build/build.cs                       # Clean → Build → Test
dotnet run build/build.cs -- --target=Ci        # CI 作业：构建 → 前端语法 → 测试
dotnet run build/build.cs -- --target=BuildDesktop       # 桌面端（仅 Windows）
dotnet run build/build.cs -- --description      # 列出全部 target
```

- 全量测试只在用户明确要求时执行。
- 改协议 / 编解码要有逐字节黄金向量或真实载荷形状的用例；改界面以编译通过 + 相关 VM 测试为准。
