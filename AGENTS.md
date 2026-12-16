# AGENTS.md

给 AI / Agent 的仓库级约定。动手前先读本文件；与需求冲突时，以本文件为准并向用户确认。

## 1. 核心规则：桌面端只做「设备互联」，米家设备控制只保留 SDK

**桌面端产品线只有一条：设备互联**（小米互联服务 / 小米电脑管家里「把两台设备连起来」的那一层）。
米家设备控制（`MiHome.Core` / `MiHome.Ble`）**保留为可独立构建的 SDK**，但**不集成进桌面端产物**：
桌面端不引用、不加载、不提供任何米家页面 / 导航 / 托盘入口 / 设置项。CLI 与 MCP 已随米家产品线一并移除。

**不属于上述范围的能力一律不实现**：

- 不写代码、不建项目 / 页面 / 控件、不加设置项与导航入口
- 不补对应接口、协议常量、数据表或 Mock
- 不做「先放个空页面 / 占位入口，以后再补」这种半成品

### 判定方法

问一句：**这个能力是否服务于「两台设备互联」，或属于 `MiHome.Core` / `MiHome.Ble` 这两个独立 SDK？**

| 答案 | 处理 |
| --- | --- |
| 是（互联能力，或其必需的支撑层） | 按现有模式实现：契约层（`MiHome.Interconnect`）→ 界面层（`MiHome.Desktop`）→ 测试 |
| 是（米家设备控制能力） | 只改 `MiHome.Core` / `MiHome.Ble` 与其测试；**不进 `MiHome.Desktop`**，也不新开 CLI / MCP |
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

### 属于米家设备控制（只做 SDK，不集成桌面端）

> 2026-11-18 按用户决策：米家设备控制**整条移出桌面端**，`MiHome.Core` / `MiHome.Ble` 保留为可独立构建的 SDK；
> `MiHome.Desktop` 不再引用 Core，`MiHome.Cli` 与 `MiHome.Mcp` 已删除。

- 米家云 API：二维码登录、Token 续期、家庭 / 设备 / 场景 / 耗材、属性读写、动作、统计、小爱音箱
- MIoT-Spec、型号定制、模板引擎、翻译与规格缓存
- 中枢网关本地 MQTT、局域网 miIO 控制（读 / 写 / 动作）、云 MQTT 推送、场景本地执行、通道降级
- BLE：MiBeacon 广播解析与 Mi Service GATT 客户端
- 支撑上述能力的协议与结构：加密链、MQTT / MIPS 报文、证书、数据表、历史采样
- **控制台形态只剩 SDK 项目本身**；不要再加 CLI / MCP 项目，也不要把这些能力接回桌面端

### 不属于两条产品线（不实现）

| 类别 | 例子 |
| --- | --- |
| 系统工具 | 清理 / 加速、驱动管理、壁纸、ICC 校色、字幕、应用商店、OSD 屏显、屏保 |
| 埋点与遥测 | `onetrack`（`getTrackManager` / `setEnableTrack` / `trackEvent`）—— 也与本项目「隐私优先」的定位冲突 |
| miclaw Agent 平台 | `packages/engine*` 等 ≈900 个 TS 模块：Agent、Skills、MCP、`remoteControl`、`superXiaoAi` —— 独立产品线 |
| 原生编解码重写 | H.264、自研传输协议、Miracast RTSP —— 一律经原生宿主 / sidecar 复用，不在 C# 里重写 |
| miIO 设备发现与 miio2miot（2026-11-09 移除） | `MiioDiscovery`（UDP 广播握手 + `_miio._udp.local`）、`miio2miot` 适配与数据表、`mihome local/discover` 命令已删除；**局域网 miIO 控制通道保留**（`LanMiioChannel` + `MiioClient`/`MiioProtocol`，IP/token 可来自云端设备信息或设置页手动登记），本地发现统一走中枢网关 mDNS（`_miot-central._tcp.local`） |
| 与本产品无关的业务 | 米家设备云 API 之外的新增业务域、发行 / 运营、自建账号体系 / 自建登录页（账号身份统一到小米账号，登录走官方网页登录窗，见 §3「账号身份统一到小米账号，登录走官方网页窗」） |
| 独立浮层窗口 | 桌面挂件与托盘快捷面板（2026-11-02 合并回主窗口：浮层置顶会压住主窗口内容，且要额外维护定位 / 透明度 / 置顶三套逻辑） |
| 本地 Web 控制台 | `MiHome.Web`（2026-11-02 移除）：手机 / 浏览器远程访问的场景已取消，控制入口只保留桌面端 |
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
> 同时删除 `build.cs` 的 `PatchAppHost` / `AssertAppHostPatched`，运行包回到**平铺目录**（exe 与 dll 同级；
> 2026-11-21 起运行时改为单独放 `host/` + `shared/`，见下一条）——
> 原「根启动器 + bin/」布局的唯一动机就是把随包运行时塞进 `bin/`，随包没了这套 patch 就没有存在理由。
> 产物名从 `mihome-windows-<ver>-x64-bin` 变为 `mihome-windows-<ver>-x64`。
> **配套改动**：`NativeHostGuard` 不能再按「路径含 `\HyperConnect\`」判定官方客户端（现在宿主本来就是那个路径，
> 否则系统安装版永远连不上），只看 `hyperConnect.exe` 进程是否在跑。

> **2026-11-21 发布只留 `PublishDesktop`，运行时单独放置**（仿 OpenList.Net/build）：
> 删掉 `PublishWindows`——它只是把 `publish/desktop` 整份拷到 `publish/windows/<版本>-x64/` 再补
> LICENSE / README，多一层复制还多一条「目录名要跟附件名对齐」的约束。现在 `artifacts/publish/desktop/`
> 本身就是运行包，也是 release 作业打 zip 的唯一来源。
> 同时把「运行时怎么发」改成：应用按**框架依赖 + RID** 发布（`SelfContained=false`，
> publish 时给 `AppHostDotNetSearch=AppRelative` + `AppHostRelativeDotNet="."`，这些属性**不写进 csproj**，
> bin/ 下的 build / F5 仍用机器上装的 .NET）；.NET 运行时由 `BuildRuntimeRoot` 从 NuGet runtime pack
> （`Microsoft.NETCore.App` + `Microsoft.WindowsDesktop.App`）摊成一份安装布局 ——
> `host/fxr/<ver>/hostfxr.dll` + `shared/<框架>/<ver>/` —— 放在应用同级。
> 目标机因此**不再需要预装 .NET 10 桌面运行时**。
> 版本号不猜：先跑一次 `SelfContained=true` 的还原把 pack 拉进缓存，再从 `project.assets.json` 的
> `downloadDependencies` 读出 SDK 选定的版本（包目录也从这个文件的 `packageFolders` 取，别假设 `~/.nuget/packages`）。
> 两条反向断言必须留着：根目录出现 `hostfxr.dll` / `coreclr.dll` / `System.Private.CoreLib.dll` 即失败
> （说明又退回自包含），`host/` + `shared/` 缺任一框架目录也失败。

> **2026-11-17 `PublishWindows` 不再产 zip**：运行包只交平铺目录
> `artifacts/publish/windows/mihome-windows-<ver>-x64/`，脚本里不再有
> `ZipFile.CreateFromDirectory`（留了一条反向断言：目录下出现 `*.zip` 就构建失败）。
> 理由：本地交付只需要目录，压缩包等于把 40 MB 再复制一份；需要 zip 的只有 GitHub Release，
> 由 `release.yml` 的 release 作业从上传的目录现打，包内根目录名与附件名仍保持一致。
> CI / Release 的校验对象随之从「恰好一个 zip」改为「恰好一个目录」，别再按 zip 找产物。

> **2026-11-25 发版不再经 Actions 附件**：`release.yml` 的 desktop / release 两个作业合并成一个 Windows 作业，
> 发布完运行包后原地打 zip、写 `SHA256SUMS.txt`、`gh release create` 一起做完。
> 理由：私有仓库的 Actions 附件额度只有 500 MB，而运行包压缩后 ≈ 60–70 MB / 452 个文件，
> 额度一满 `upload-artifact` 就报「Artifact storage quota has been hit」，发版整条卡死，
> 而那份附件只是跨作业搬一次文件。`permissions` 相应只剩 `contents: write`（附件走 Release API，
> 不占 Actions 额度），**别再往发布路径上加 `upload-artifact` / `download-artifact`**。

> **2026-12-16 撤销 AwAUI，界面栈回退 WPF（按用户决策）**：当天合入的 AwAUI 重写
> （`Views/*.awaui` + `Styles/app.css` + 自绘窗口）整条撤销，`src/MiHome.Desktop` 回到
> 2026-11-18 的 WPF 实现（`net10.0-windows10.0.19041.0` + `UseWPF`，XAML / Themes/*.xaml /
> WindowChrome），`build/build.cs` 的运行时摊包恢复携带 `Microsoft.WindowsDesktop.App`。
> 合并带入但未接线到产品代码的三个纯 BCL 组件（`BoundedOperationIdSet` / `TransferOperationMetadata` /
> `WeakReferenceRegistry`）及其测试一并移除，别再加回来。
> **内存口径（2026-12-16）**：系统 Toast 走**纯 COM**——Win32 入口由 CsWin32 生成
> （`NativeMethods.txt` / `NativeMethods.json`，`allowMarshaling: false`），WinRT 工厂 / 实例
> 经 `RoGetActivationFactory` / `RoActivateInstance` 拿裸指针后按 vtable 槽位直调，全部隔离在
> `Services/ToastChannel.cs`。TFM 用不带 SDK 版本的 `net10.0-windows`：**产物不携带
> `Microsoft.Windows.SDK.NET.dll` / `WinRT.Runtime.dll`，进程不加载它们**（vtable 槽位常量按
> Microsoft.Windows.SDK.NET 元数据核对：IToastNotification2 put_Tag=6 / put_Group=8，
> IToastNotifier Show=6 / get_Setting=8）。`NotificationService` 与启动路径**不得**出现
> `Windows.*` 投影类型或 RCW 封送（`Marshal.GetIUnknownForObject` 拿到的是敏捷包装代理，
> 不是对象本体，vtable 直调必须用裸指针）。实测启动工作集 163 MB 上下的构成：
> 通知中心已有界（200 条 + JSON 落盘）、设置是纯 JSON 文件，当前没有需要 SQLite / linq2db
> 承接的内存集合；引入数据库只会加大产物与常驻内存。

> **控制中心图标（2026-12-16 起）**：图标构建期由 `tools/SvgIconGen`（SharpVectors 只进这个
> 工具，不进桌面端）转成 `Themes/Icons.generated.xaml` 的 DrawingImage 资源，内嵌 base64
> 位图落 `Assets/genicons/*.png`（内容哈希命名 + 去重）。运行时 `SvgIcon` 继承 `Image`，
> `IconLoader` 只查程序集内目录，**不读 SVG 文件、不引用 SharpVectors**；`build/build.cs`
> 与产物断言因此不含 `Assets/icons`。图标随小米电脑管家升级变化后重跑
> `dotnet run --project tools/SvgIconGen` 重新生成。运行时内存开关实测结论（csproj 注释有详情）：
> `InvariantGlobalization` 击穿 WPF 字体缓存不能开，`ConcurrentGarbageCollection=false`
> 反升 ~18 MB——**别再往 csproj / runtimeconfig 里加这类「优化」**。

> **2026-12-16 发版必写中文变更说明**：每次打 `v*` tag 前，在仓库根 `CHANGELOG.md` 顶部追加
> `## <版本> — <日期>` 中文条目（变更 / 修复分条），并把 `Directory.Build.props` 的 `<Version>` 同步到该版本。
> `release.yml` 优先取 `CHANGELOG.md` 对应版本小节作为 GitHub Release 说明（`--notes-file`），
> 找不到小节才退回 `--generate-notes`；**不要把发版说明只写在提交信息里**。

> **2026-11-04 互联口径收敛（6 → 4 项）**：互联侧只保留 4 项（小米互传、妙享桌面、设备互联、跨设备剪贴板）。
> **屏幕镜像 / 键鼠共享**整项移出：HC 没有独立 RPC，旧 Thrift 门面与随包原生宿主已于 2026-11-04 整栈删除。
> **屏幕扩展**整项移出（2026-11-04，驱动层风险优先）：要加载 / 依赖 UMDF / IddCx 虚拟显示驱动，存在引发电脑崩溃（蓝屏）的风险，
> 本项目不承担这类风险，暂不考虑；技术事实是 HC 自身只有 `openNativePanel{panel:"padExtension"}` 未实现桩。

## 3. 其他硬约束（改动时会踩到）

- **界面栈是 WPF，不是 WinUI 3**（2026-11-18 整体替换）：`MiHome.Desktop` 用 `net10.0-windows10.0.19041.0`
  + `UseWPF=true`，不再引用 WindowsAppSDK；`Windows.*`（Toast、Storage.Pickers）由 TFM 的 Windows SDK 投影提供。
  布局与视觉以反编译的小米电脑管家壳为准：**主窗口 1160×756（48 顶栏 + 96 图标导航栏）+ 托盘控制中心浮层 328×568**
  （四层亚克力叠加、MiSans、强调色 `#3482FF`、卡片圆角 16）。壳里与互联无关的功能项不实现。
  **主窗口本体是 WebView2 + 网页 UI**：官方 C# 侧只有窗口外壳，左栏是 96 宽图标导航（`dist/static/css` 里
  `side-bar` 4.8rem / `nav-btn` 3.2×3rem，rem = 20px）；我们按功能适配这套骨架、用 WPF 原生控件重画，
  不做逐像素复刻。数值与映射见 [docs/hyperconnect/16-xpm-desktop-shell.md](docs/hyperconnect/16-xpm-desktop-shell.md)。
  反编译资料放在 `artifacts/decompile/xpm-project`（`artifacts/` 会被 `Clean` 清掉），
  重跑命令见该文档 §1。
- **无 WebView**：界面只用 WPF 原生控件，不引 `Microsoft.Web.WebView2`、不内嵌浏览器、不走 JS 桥；
  上游 Electron 侧只接协议层，不搬它的网页界面。
- **`MiHome.Interconnect` 保持零第三方依赖**（仅 BCL）且跨平台可构建；它进 `MiHome.sln`，
  而 `MiHome.Desktop`（只有设备互联界面）是 `net10.0-windows`，**不进 sln**。
- **桌面端不引用米家 SDK**：`MiHome.Desktop` 不引用 `MiHome.Core` / `MiHome.Ble`，也没有米家页面、
  导航、托盘入口与设置项；这两个项目仍进 sln 并可独立构建（给未来的 SDK 使用方）。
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
  标题栏左侧是应用名，右侧 `ButtonPanel` 里是三枚窗口按钮 —— 新按钮放进去就能点。
- **窗口默认居中打开**：落位一律走 `Services/WindowPlacement.cs`（按显示器工作区居中），
  不要依赖系统给的默认位置。独立浮层只保留托盘控制中心（`Views/ControlCenterWindow.xaml`，328×568），
  不要再加别的独立浮层窗口。
- **账号身份统一到小米账号，登录走官方网页窗**（2026-11-18 按用户决策）：
  - 唯一账号是小米账号（电脑管家那个 uid）；**不自建账号体系，也不做登录页**。
  - **登录环节允许使用网页，但只允许官方的那个窗**：电脑管家侧调用 `mi_pc_business_thrift` 的
    `request_login`，官方会拉起独立进程
    `C:\Program Files (x86)\Timi Personal Computing\MiService\<ver>\MiUserLogon.exe /Login /LoginUrl`
    （CEF，标题「账号登录」，**不是电脑管家主程序**）；登录完成后用 `get_login_info` 刷新账号态。
    登录成功后由 `InterconnectSession.RefreshDevicesAsync` 主动补拉一次设备列表并广播
    `DevicesChanged`（宿主不会因登录立刻推列表事件），已打开的设备 / 互传 / 妙享桌面页随之刷新。
    实现见 `PcBusinessAccountClient.RequestLoginAsync` 与运行环境页的「登录小米账号」按钮。
  - **界面栈仍然无 WebView**（与本条 §3 前面的「无 WebView」不冲突）：不引 `Microsoft.Web.WebView2`、
    不内嵌浏览器、不走 JS 桥、不自建登录页；只唤起上面那个官方进程。
  - 桌面端**不再提供米家扫码登录**：米家账号那套（`MiOAuth` / `auth.json`）随设备控制一起移出为 SDK；
    控制中心账号头与运行环境页统一显示电脑管家账号。
  - 管家账号凭据（`%LOCALAPPDATA%\mi_login` 的 MDAT + MiService 的 32 位 SSO）**只读**：
    不复制、不转存、不尝试解密、不在 C# 里重写 SSO（外部进程也读不到，见 `docs/xpm-user-management.md`）。
    写入方向 `SSO_SDK.SetPasstoken` / `SetAccountInfo` 在外部进程实测失效，不做。
  - 不要用 `smartshare.miAccount.login` / `openWebsite` 替代 `request_login`：它们内部同样落到
    SSO 登录窗，但参数面不稳定；账号读取固定 `get_login_info` → 降级
    `interconnect.getAccountStatus`（`smartshare.miAccount.getLoginStatus`）。
  - 排查「设备列表为空 / 搜不到手机平板」先看管家账号是否已登录：`%LOCALAPPDATA%\mi_login\xx0.dat`
    是否存在、`C:\ProgramData\MI\MiService\sso_log.txt` 的 `IsLogin` 是否为 1。未登录时
    `deviceCenter.getDeviceList` 只回空缓存快照（`dataSource=cacheSnapshot`）、`devicepin.getPinnedDevices`
    回 `AccountNotReady`，与本端代码无关 —— 互联的鉴权在宿主内部，无法绕开管家账号，只能按上面的
    `request_login` 登录一次。
- **设备互联后端：小米电脑管家（XPM）优先，小米互联服务（HyperConnect）原生宿主回落**
  （2026-12-07 按用户决策恢复 HC 回落；2026-11-16 曾收敛为单后端）。
  > **2026-12-07 恢复 HyperConnect 原生后端（作为回落后端）**：只装了「小米互联服务」的机器上
  > 没有 `MiSmartShareHost.exe`，只留 XPM 后端等于永远连不上。会话顺序改为
  > XPM（`MiSmartShareHost.exe` + Thrift 管道）→ HC 原生宿主（`MiPcContinuity.exe` + JSON-RPC）。
  > 恢复的是**最小集**：`Hosting/NativeHostLocator`、`Hosting/NativeHostGuard`、
  > `Hosting/NativeInterconnectHost`、`Rpc/JsonRpcFraming`、`Rpc/JsonRpcServerHost`、
  > `Rpc/RpcTrace`、`Transport/RpcAcceptors`、`Transport/NamedPipeTransport`；
  > **不恢复** MiService 账号桥、随包原生运行时、`nativeHostPath` 设置项。
  > 宿主定位：配置（无设置项，仅代码传参）→ 注册表
  > `App Paths\MiPcContinuity.exe` → 标准目录扫描（`%ProgramFiles%\MI\HyperConnect\<版本>`，
  > 取版本号最大的一个）。本机实测两条 App Paths 都指向
  > `C:\Program Files\MI\HyperConnect\2.0.5.610\resources\native-interconnect\win32\MiPcContinuity.exe`。
  > 管道名固定 `\\.\pipe\miclaw-interconnect-generic-<md5(用户名)>`：2.0.5.610 实测宿主**不认**
  > `--socket` / `MICLAW_INTERCONNECT_sock`，只会去连这条（2026-11-04 在 2.0.3.566 上记的
  > 「传裸管道名/`--pipe` 不握手」是旧行为，参数照传只为兼容旧版本）。
  > 本端作 JSON-RPC **服务端**，等 `system.handshake`（clientName `continuity-runtime`）后反向调用
  > `interconnect.*`。2026-12-07 实机验证：宿主 1.0.0.100、协议 1.0.0、自报可用方法 31 个，
  > 账号已登录时 `listDevices` 正常回包（`getFileTransferStatus` / `getFeatureSettings` /
  > `getSharedDesktopStatus` 均按契约形状返回）。
  > **单实例冲突只按进程名判定**（`hyperConnect.exe` 在跑，或另有 `MiPcContinuity.exe`），
  > 不看路径 —— 本端宿主本来就在 `\HyperConnect\` 目录下，按路径判定会把所有宿主都当成官方客户端的。
  > 官方客户端在跑时宿主拉不起来，界面文案要求用户「退出官方客户端后再连接」。
  > 防火墙入向放行的程序清单同步加上 `MiPcContinuity.exe`（HC 宿主目录里只有它和 `MiScreenShare.exe`）。

  > **2026-11-16 移除 HyperConnect 原生后端**：`MiPcContinuity.exe` 宿主、随包 `runtime/native-interconnect`、
  > HC JSON-RPC 服务端 / 帧编解码 / 命名管道传输、MiService 账号桥、入站防火墙放行与 HC 专属设置页
  > 已整栈删除；共享的 `interconnect.*` 方法契约与 `InterconnectClient` 保留（XPM 仍按这套方法名映射）。
  > 找不到小米电脑管家时不再回落任何其它宿主，会话保持未连接并显示原因。`docs/hyperconnect/` 仅作历史资料保留。
  > （2026-12-07 起改为回落到 HC 原生宿主，见上一条。）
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
  - XPM 后端不要再引入第二个原生宿主；接收文件由小米电脑管家自己处理，不需要在本机做入站防火墙放行
    （HC 回落后端才需要——它的接收端口在 `MiPcContinuity.exe` 里，按程序放行见 §1「防火墙入向放行」）。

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
dotnet run build/build.cs -- --target=PublishDesktop       # 桌面端运行包（应用 + host/ + shared/，仅 Windows）
dotnet run build/build.cs -- --description      # 列出全部 target
```

- 全量测试只在用户明确要求时执行。
- 改协议 / 编解码要有逐字节黄金向量或真实载荷形状的用例；改界面以编译通过 + 相关 VM 测试为准。
- **发布只出 Windows 产物、且只发桌面端，不发 nupkg**（2026-11-08 / 2026-11-17 收敛）：`ci.yml` 不跑
  非 Windows 的 CLI 发布冒烟（Linux 作业只做 restore → build → test，用来守跨平台可构建）；
  `release.yml` 只发桌面端运行包（`MiHome.Cli` / `MiHome.Mcp` 项目已于 2026-11-18 随米家产品线删除）；
  `Pack` target、`NUGET_API_KEY` 推送步骤与打包元数据已删，`Directory.Build.props` 里
  `IsPackable=false` 兜底。原因是跨架构产物在 CI 上只能交叉编译、跑不起来，发出去等于没验证过；
  发版只保留桌面端运行包。要恢复任一方向，先和用户确认，不要顺手加回来。
