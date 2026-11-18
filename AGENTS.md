# AGENTS.md

给 AI / Agent 的仓库级约定。动手前先读本文件；与需求冲突时，以本文件为准并向用户确认。

## 1. 核心规则：只实现「设备互联 + 米家设备控制」产品能力

本仓库有两条产品线，其余能力一律不实现：

1. **设备互联**：HyperConnect（小米互联服务）里「把两台设备连起来」的那一层
2. **米家设备控制**：扫码登录、设备目录与控制、场景、定时、耗材、推送、中枢网关、BLE、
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

互联侧只保留 **4 项**能力（2026-11-04 收敛：屏幕镜像、键鼠共享整栈移除；超出这 4 项的一律不实现，见下方「不属于两条产品线」表）：

1. **小米互传**：文件 / 图片互传、发送（选择器与拖拽）、接收确认、取消、进度与传输列表、热点直连
2. **妙享桌面**：打开 / 激活 / 断开、返回键、控制栏、画面宿主嵌入
3. **设备互联**：设备列表、扫码添加、切换 / 移除、能力位、设为常用
4. **跨设备剪贴板**：开关、托盘图标、快捷键、原生回读状态

- 支撑上述能力的协议与结构：帧编解码、JSON-RPC 服务端 / 客户端、原生宿主拉起与定位、设备历史、进度归一化
- 互联运行环境管理（2026-11-17）：检测小米电脑管家的安装 / 版本、`MiSmartShareHost` 进程、
  6 个常驻服务与 `MiService` 状态并提供一键刷新；**运行管理**只对核心服务与管家主服务做
  启动 / 停止（`StartService` / `ControlService`，SYSTEM 身份需管理员权限）；普通权限被拒时由界面
  「以管理员权限执行」按 `runas` 再拉一份自身（`--elevated-service-op`，见
  `Services/ElevatedServiceRunner.cs`）只做启停后退出，**不另建提权 exe、不用 PowerShell `Stop-Service`**；
  清理**只允许调用独立产品自带的官方卸载器**
  （小米互联服务 HyperConnect、AIService），**不得**删除小米电脑管家安装目录、不得改服务注册、
  不得做通用系统清理 / 加速
- **防火墙入向放行（2026-11-17）**：互联的入向流量（互传的 TCP 端口、妙享桌面的 UDP 视频流）
  按程序放行——没有放行规则时包在进入 socket 前就被丢；存在入向「阻止」规则时阻止优先于允许，
  必须先删规则。只读检测与判定走 `HNetCfg.FwPolicy2`（普通权限即可），**增删规则只允许改三类**：
  给宿主目录下 4 个互联程序（`MiSmartShareHost` / `MiScreenShare` / `MiSmartShareHandoff` / `MiPCAudio`）
  补一条名字带 `MiHome.NET 互联放行` 前缀的入向允许规则、删除指向这些程序的入向阻止规则、
  撤销本应用自己建的那几条放行规则；**不得**改防火墙开关、不碰别人的规则、不用 `netsh` / PowerShell。
  提权同样按 `runas` 再拉一份自身（`--elevated-firewall-op allow|unblock|revoke|allow+unblock`，
  见 `Services/InterconnectFirewall.cs`），做完把计数写回临时文件就退出。
  检测、状态与全部按钮集中在「运行环境」页；妙享桌面卡片只保留「检测到拦截时」的修复入口
- **默认以管理员权限运行（2026-11-17）**：`AppSettings.RunElevated`（「运行环境」页的勾选，
  `SettingsStore` 落盘）打开后，启动时按 `runas` 拉起自身
  （`--elevated-restart --wait-pid <父 PID>`，见 `Services/ElevatedRelaunch.cs`）：
  父进程拉起后立刻 `ExitApplication()`，子进程等父进程退出（最多 20 秒）再抢单实例锁——否则会被
  「已有实例」直接让路。**不要把 `app.manifest` 改成 `requireAdministrator`**：那会让资源管理器把文件
  拖进窗口被 UIPI 拦掉（小米互传的拖拽发送直接不可用），HKCU 自启动项在登录时也弹不出 UAC。
  单次操作仍走各自的 `--elevated-*` 提权开关，不做「重启后常驻管理员」之外的其它形态

### 属于米家设备控制（可以做）

- 米家云 API：二维码登录、Token 续期、家庭 / 设备 / 场景 / 耗材、属性读写、动作、统计、小爱音箱
- MIoT-Spec、型号定制、模板引擎、翻译与规格缓存
- 中枢网关本地 MQTT、局域网 miIO 控制（读 / 写 / 动作）、云 MQTT 推送、场景本地执行、通道降级
- BLE：MiBeacon 广播解析与 Mi Service GATT 客户端
- 控制台形态：`MiHome.Cli`、`MiHome.Mcp`、`MiHome.Desktop`
- 桌面端体验：设备卡片 / 详情、房间分组与排序、场景、定时、趋势曲线、自动化规则与通知、
  托盘常驻、小爱语音输入、主题 / 强调色、更新检测、本地缓存
- 支撑上述能力的协议与结构：加密链、MQTT / MIPS 报文、证书、数据表、历史采样、通知通道

### 不属于两条产品线（不实现）

| 类别 | 例子 |
| --- | --- |
| 系统工具 | 清理 / 加速、驱动管理、壁纸、ICC 校色、字幕、应用商店、OSD 屏显、屏保 |
| 埋点与遥测 | `onetrack`（`getTrackManager` / `setEnableTrack` / `trackEvent`）—— 也与本项目「隐私优先」的定位冲突 |
| miclaw Agent 平台 | `packages/engine*` 等 ≈900 个 TS 模块：Agent、Skills、MCP、`remoteControl`、`superXiaoAi` —— 独立产品线 |
| 原生编解码重写 | H.264、自研传输协议、Miracast RTSP —— 一律经原生宿主 / sidecar 复用，不在 C# 里重写 |
| miIO 设备发现与 miio2miot（2026-11-09 移除） | `MiioDiscovery`（UDP 广播握手 + `_miio._udp.local`）、`miio2miot` 适配与数据表、`mihome local/discover` 命令已删除；**局域网 miIO 控制通道保留**（`LanMiioChannel` + `MiioClient`/`MiioProtocol`，IP/token 可来自云端设备信息或设置页手动登记），本地发现统一走中枢网关 mDNS（`_miot-central._tcp.local`） |
| 与本产品无关的业务 | 米家设备云 API 之外的新增业务域、发行 / 运营 / 账号体系改造 |
| 独立浮层窗口 | 桌面挂件与托盘快捷面板（2026-11-02 合并回主窗口：浮层置顶会压住主窗口内容，且要额外维护定位 / 透明度 / 置顶三套逻辑） |
| 本地 Web 控制台 | `MiHome.Web`（2026-11-02 移除）：手机 / 浏览器远程访问的场景已取消，控制入口只保留 CLI、MCP 与桌面端 |
| 屏幕扩展（2026-11-04 移除） | **驱动层风险判断在前**：屏幕扩展要加载 / 依赖 UMDF / IddCx 虚拟显示驱动，存在引发电脑崩溃（蓝屏）的风险，本项目不承担这类风险，暂不考虑；**技术事实在后**：HC 自身只有 `openNativePanel{panel:"padExtension"}` 未实现桩，真实落地要由上游安装虚拟显示驱动 |
| 互联 4 项之外的 11 项（2026-11-03 收敛 8 项 + 2026-11-04 移出屏幕扩展、屏幕镜像、键鼠共享） | 平板协同、应用接续、通知镜像、跨设备低电量提醒、耳机与通话协作、NFC、分布式相机、SMB 远程文件管理、**屏幕扩展**、**屏幕镜像**、**键鼠共享**：前 8 项在 HC 2.0.3.566 上或整族移除（`Earphone` 462→0、`Telephone` 71→0、`NfcShare` 41→0、`CameraCoop` 40→0、`Samba` 7→0），或仅剩符号残留（`PadShare` 210→12、`PadCoop` 116→5），没有可交付契约；**屏幕镜像 / 键鼠共享**在 HC 侧没有独立 RPC（旧 Thrift 栈已于 2026-11-04 整栈删除），不做 |

## 2. 现有「明确不做」清单（有争议时以这些为准）

| 文档 | 位置 | 内容 |
| --- | --- | --- |
| 本文件 | §1「不属于两条产品线」表 | 系统工具、埋点与遥测、Agent 平台、原生编解码重写、屏幕扩展、屏幕镜像 / 键鼠共享 |
| [docs/hyperconnect/05-feature-map.md](docs/hyperconnect/05-feature-map.md) | §5.6 明确不在本次范围 | miclaw Agent、原生编解码；互联 4 项之外的 11 项（2026-11-03 收敛 8 项 + 2026-11-04 移出屏幕扩展、屏幕镜像、键鼠共享） |
| [docs/hyperconnect/06-winui3-rewrite.md](docs/hyperconnect/06-winui3-rewrite.md) | §1 重写边界 | 逐个 TS 模块的「重写 / 不做 / 不重写」 |
| [docs/hyperconnect/13-micloud-gallery-note.md](docs/hyperconnect/13-micloud-gallery-note.md) | §7 与设备互联的边界 | **云相册 / 云笔记**（2026-11-16 记录）：纯 micloud 云服务（`galleryapi` / `noteapi` + E2EE + 本地 SQLite 镜像），不经 HyperConnect 原生栈，属于「米家设备云 API 之外的新增业务域」，不是互联 4 项、也不服务于米家设备控制，不实现 |

新增「不做」项时，追加到上述清单里一句话原因，而不是只写在提交说明里。

> **2026-11-10 移除「界面缩放」**：`ScaleHost`（按倍数重排子元素 + `RenderTransform`）与
> `AppSettings.UiScale` / 设置页滑杆一并删除。缩放叠加在系统 DPI 之上会把 WinUI 的命中测试、
> 滚动与浮层定位带进两套坐标系，收益（系统缩放已能解决）远小于维护成本；需要更大字号走 Windows
> 自身的显示缩放。`Controls/ScaleHost.cs` 已删，不要再加回来。

> **2026-11-12 移除随包原生运行时 + 运行包回退平铺（`PublishBin` → `PublishWindows`）**：
> 删除 `runtime/native-interconnect/` 的复制链路（`MiHome.Desktop.csproj` 的 ItemGroup 与 `NativeHostLocator` 的
> `bundled` 一级），设备互联只使用**系统安装**的 HyperConnect：设置里的路径 → App Paths → 标准目录扫描。
> 理由：194 MB 第三方二进制不该进产物，随包副本还会和系统安装版各自拉起宿主抢全局单实例。
> 同时删除 `build.cs` 的 `PatchAppHost` / `AssertAppHostPatched`，运行包回到**平铺目录**（exe 与 dll 同级）——
> 原「根启动器 + bin/」布局的唯一动机就是把随包运行时塞进 `bin/`，随包没了这套 patch 就没有存在理由。
> 产物名从 `mihome-windows-<ver>-x64-bin` 变为 `mihome-windows-<ver>-x64`。
> **配套改动**：`NativeHostGuard` 不能再按「路径含 `\HyperConnect\`」判定官方客户端（现在宿主本来就是那个路径，
> 否则系统安装版永远连不上），只看 `hyperConnect.exe` 进程是否在跑。

> **2026-11-17 `PublishWindows` 不再产 zip**：运行包只交平铺目录
> `artifacts/publish/windows/mihome-windows-<ver>-x64/`，脚本里不再有
> `ZipFile.CreateFromDirectory`（留了一条反向断言：目录下出现 `*.zip` 就构建失败）。
> 理由：本地交付只需要目录，压缩包等于把 40 MB 再复制一份；需要 zip 的只有 GitHub Release，
> 由 `release.yml` 的 release 作业从上传的目录现打，包内根目录名与附件名仍保持一致。
> CI / Release 的校验对象随之从「恰好一个 zip」改为「恰好一个目录」，别再按 zip 找产物。

> **2026-11-04 互联口径收敛（6 → 4 项）**：互联侧只保留 4 项（小米互传、妙享桌面、设备互联、跨设备剪贴板）。
> **屏幕镜像 / 键鼠共享**整项移出：HC 没有独立 RPC，旧 Thrift 门面与随包原生宿主已于 2026-11-04 整栈删除。
> **屏幕扩展**整项移出（2026-11-04，驱动层风险优先）：要加载 / 依赖 UMDF / IddCx 虚拟显示驱动，存在引发电脑崩溃（蓝屏）的风险，
> 本项目不承担这类风险，暂不考虑；技术事实是 HC 自身只有 `openNativePanel{panel:"padExtension"}` 未实现桩。

## 3. 其他硬约束（改动时会踩到）

- **界面栈是 WPF，不是 WinUI 3**（2026-11-18 整体替换）：`MiHome.Desktop` 用 `net10.0-windows10.0.19041.0`
  + `UseWPF=true`，不再引用 WindowsAppSDK；`Windows.*`（Toast、Storage.Pickers）由 TFM 的 Windows SDK 投影提供。
  布局与视觉以反编译的小米电脑管家 WPF 壳为准：**主窗口 1160×756 左导航壳 + 托盘控制中心浮层 328×568**
  （四层亚克力叠加、MiSans、强调色 `#3482FF`、卡片圆角 16）。壳里与互联无关的功能项不实现。
  反编译资料原先放在 `artifacts/decompile/xpm-project` 与旧视图副本 `artifacts/port-reference`，
  两者都在 `artifacts/` 下（会被 `Clean` 清掉）；需要时按 `_re/` 的流程重新反编译，不要依赖它们长期存在。
- **无 WebView**：界面只用 WPF 原生控件，不引 `Microsoft.Web.WebView2`、不内嵌浏览器、不走 JS 桥；
  上游 Electron 侧只接协议层，不搬它的网页界面。
- **`MiHome.Interconnect` 保持零第三方依赖**（仅 BCL）且跨平台可构建；它进 `MiHome.sln`，
  而 `MiHome.Desktop`（设备控制 + 设备互联的单一界面）是 `net10.0-windows`，**不进 sln**。
- **没有原生服务就不能跑**：找不到原生宿主时**不回退进程内 Mock**，界面保持未连接并显示原因。
  不提供演示数据与手动 Mock 开关，也不保留 `--demo` / 内置示例家庭。
- **控件边框一律自绘，不用系统默认**：按钮 / 输入框 / 下拉框 / 勾选 / 开关 / 滑块 / 列表项 /
  卡片 / 浮层的描边与填充全部由 `src/MiHome.Desktop/Themes/Controls.xaml` 接管
  （1px 平描边、控件圆角 6、卡片圆角 16，聚焦是整圈强调色而非下划线）。页面 XAML 里不要再写
  系统默认边框，卡片走 `CardStyle` / `SolidCardStyle` / `InnerCardStyle`；颜色只引 `Themes/Colors.*.xaml`
  里的键（`ThemesService` 整套替换色板切深浅色），不要写死颜色。
- **字体与图标来自小米电脑管家安装目录**（2026-11-18 提取复用）：`Assets/font/misans-*.ttf` 以 Resource
  打进程序集（`MiSans` / `MiSansMedium` / `MiSansDemiBold` 三个 FontFamily 资源），
  `Assets/icons/**/*.svg` 以 Content 随产物复制，由 `Controls/SvgIcon`（SharpVectors）按
  `Icon="btnicon/xxx"` 加载；`btnicon` 有 `Light` / `Dark` 两套，深色主题自动换白色变体。
  SVG 里 `width="auto"` / `height="auto"` SharpVectors 解析不了，提取时已剔除，新增图标要照做。
- **窗口外框也自绘，不再用系统标题栏**：`MainWindow.xaml` 用 `WindowStyle=None` + WPF 的
  `System.Windows.Shell.WindowChrome`（`CaptionHeight=0`、`ResizeBorderThickness=6`、`CornerRadius=8`），
  系统的拖动 / 双击最大化 / 贴边吸附 / 四边改大小都由 WindowChrome 交给系统；标题栏拖动与双击在
  `MainWindow.OnTitleBarMouseDown` 里处理。外观是 1px 外框 + 圆角 8，最大化时去掉圆角与描边；
  标题栏左侧是米家登录状态胶囊，右侧 `ButtonPanel` 里是三枚窗口按钮 —— 新按钮放进去就能点。
- **窗口默认居中打开**：落位一律走 `Services/WindowPlacement.cs`（按显示器工作区居中），
  不要依赖系统给的默认位置。独立浮层只保留托盘控制中心（`Views/ControlCenterWindow.xaml`，328×568），
  不要再加别的独立浮层窗口。
- **设备互联只有一个后端：小米电脑管家（XPM）**（2026-11-16 按用户决策调整为单后端）。
  > **2026-11-16 移除 HyperConnect 原生后端**：`MiPcContinuity.exe` 宿主、随包 `runtime/native-interconnect`、
  > HC JSON-RPC 服务端 / 帧编解码 / 命名管道传输、MiService 账号桥、入站防火墙放行与 HC 专属设置页
  > 已整栈删除；共享的 `interconnect.*` 方法契约与 `InterconnectClient` 保留（XPM 仍按这套方法名映射）。
  > 找不到小米电脑管家时不再回落任何其它宿主，会话保持未连接并显示原因。`docs/hyperconnect/` 仅作历史资料保留。
  - XPM 后端：**直接连小米电脑管家 SmartShare 宿主的 Thrift 管道，不经 `xpmcli.exe` 子进程**
    （2026-11-16 按用户决策调整）。宿主是随管家安装的
    `C:\Program Files\MI\XiaomiPCManager\<版本>\MiSmartShare\MiSmartShareHost.exe`，
    管道路径 `\\.\pipe\xpm2_mi_smart_share_host_thrift_v1`，
    协议是 Apache Thrift TBinaryProtocol（strict、无 framing，只有 BCL 可用的手写编解码，
    见 `src/MiHome.Interconnect/Xpm/XpmSmartShareClient.cs`），服务方法
    `InvokeJson(method: string, request: string)`，返回值是一个 JSON-RPC 2.0 文本。
    宿主没在跑时由我们拉起（它空闲会自己退出）：启动参数带 `--owner-pid <当前进程 PID>`，
    宿主随 MiHome 退出，**用户不需要启动小米电脑管家 UI**，也不会留下孤儿宿主。
  - XPM 的真实方法面（6.0.0.39 逐条实测，方法名就叫 `smartshare.xxx`）：
    设备列表 / 连接 `deviceCenter.getDeviceList`、`connection.connect/disconnectDevice{idhash}`、
    置顶 `devicepin.getDevicePinned/setDevicePinned`、
    响铃与电量 `deviceRing.startRingingDevice` / `stopRingingDevice`、`deviceInfo.getDeviceBatteryLevel`
    （电量也经 `deviceInfo.event.phoneBatteryLevelResult` 异步回来）、
    互传 `midrop.getCachedDeviceList` / `createSendTask` / `cancelTask` / `cancelAllTaskOfAllDevice` /
    `task.status.get` / `task.progress.get` / `receiveTask` / `rejectTask` / `getDeviceDiscoveryStatus` /
    `switchDeviceDiscoveryStatus` / `get/setDownloadFolder` / `downloadFileExplorer`、
    妙享桌面 `desktop.open` / `close` / `isDeviceScreenShare` / `setTrackParameter` / `get/setTaskbarSwitch` /
    `get/updateShortcutKey{state:1/2/3}` / `checkShortcut` / `resetShortcuts` / `get/setCanSupportWlan` /
    `get/setTitleState`、
    跨设备剪贴板 `relayBox.clipboardSync.get/setSwitch` / `get/setTrayIconVisible` /
    `get/updateShortcutKey{state:10}` / `checkShortcut`、
    开关 `appSetting.get/setShowNotification` / `get/setRemoteFileManagement`。
    **未实现**（调用回 `-32601 method not found`）：`midrop.users.list`、`settings.*`（`relayBox.*` 之外的开关）、
    `miracast.*`、`padshare.*`、`desktop.app.open`；扫码添加设备在这条链路上不存在，能力位不要谎报。
  - 设备有两套 ID：`deviceCenter` / `connection` / `desktop` 用 8 位十六进制 idhash（`D367017C`），
    `midrop` 的收发任务用宿主内的 `uint id`（十进制）；发送 / 取消前用 `getCachedDeviceList` 换号
    （`XpmInterconnectCaller.ResolveMidropDeviceIdAsync`）。
  - 事件优先走宿主回调（与官方客户端同一套）：`smartshare.callback.register{clientId,protocol:"thrift",
    endpoint,subscriptions}` 之后宿主连上我们的命名管道调 Thrift 方法 `OnJsonEvent(string)`，
    实现见 `src/MiHome.Interconnect/Xpm/XpmCallbackServer.cs`（`Raw` 编解码在 `XpmSmartShareClient.cs` 的
    `ThriftBinary`）。注册失败时保留 `XpmEventPoller` 轮询兜底；两条路径都翻译成 HC 事件名。
  - 接收确认用 `taskArrived` 里的 `{taskId,deviceId,fileCount,nounce,channel}` 调 `receiveTask`，
    拒绝走 `rejectTask`；这些参数由 `XpmInterconnectCaller` 从事件 / 状态快照缓存。
  - 不要再引入第二个原生宿主；接收文件由小米电脑管家自己处理，不需要在本机做入站防火墙放行。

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
dotnet run build/build.cs -- --target=PublishWindows       # Windows 运行包（平铺目录，仅 Windows）
dotnet run build/build.cs -- --description      # 列出全部 target
```

- 全量测试只在用户明确要求时执行。
- 改协议 / 编解码要有逐字节黄金向量或真实载荷形状的用例；改界面以编译通过 + 相关 VM 测试为准。
- **发布只出 Windows 产物、且只发桌面端，不发 nupkg**（2026-11-08 / 2026-11-17 收敛）：`ci.yml` 不跑
  非 Windows 的 CLI 发布冒烟（Linux 作业只做 restore → build → test，用来守跨平台可构建）；
  `release.yml` **不再发 CLI**（`PublishCli` target 已删，`MiHome.Cli` 项目保留、可本地自行发布，但不进
  Release 附件）；`Pack` target、`NUGET_API_KEY` 推送步骤与打包元数据已删，`Directory.Build.props` 里
  `IsPackable=false` 兜底。原因是跨架构产物在 CI 上只能交叉编译、跑不起来，发出去等于没验证过；
  发版只保留桌面端运行包。要恢复任一方向，先和用户确认，不要顺手加回来。
