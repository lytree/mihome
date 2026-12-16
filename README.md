# MiHome.NET

[![CI](https://github.com/lytree/mihome/actions/workflows/ci.yml/badge.svg)](https://github.com/lytree/mihome/actions/workflows/ci.yml)
[![Release](https://github.com/lytree/mihome/actions/workflows/release.yml/badge.svg)](https://github.com/lytree/mihome/actions/workflows/release.yml)

米家（Mi Home）设备的 **.NET 10** 客户端库（SDK）+ 小米互联桌面端。

> **2026-11-18 产品线收敛**：桌面端（`MiHome.Desktop`）只承载**设备互联**；米家设备控制保留为
> 可独立构建的 SDK（`MiHome.Core` / `MiHome.Ble`），**不集成进桌面端**。`MiHome.Cli` 与
> `MiHome.Mcp` 已随米家产品线一并移除，本文件从「快速开始」起的 SDK 用法仍按类库说明保留。

- **米家云 API**：二维码登录、Token 静默续期、家庭/设备/场景/耗材、属性读写、动作、统计、小爱音箱
- **MIoT-Spec**：规格模型、解析、磁盘缓存、参数本地校验、多语言
- **局域网 miIO**：UDP 54321 直连的读属性 / 写属性（分片）/ 执行动作 / `miIO.info`，运行时不需要云端
- **通道路由**：中枢网关 MQTT → 局域网 miIO → 云 HTTP 统一抽象，按设备自动选路、失败逐级降级
- **云 MQTT 推送**：OAuth2 授权 + 手写 MQTT 5 客户端，属性变化/事件/上下线改为推送，不再轮询
- **中枢网关本地 MQTT**：mDNS 发现 + mTLS 证书 + `_MipsMessage` 帧，断网也能控制与收事件
- **场景本地执行**：米家手动场景在中枢网关本地按动作组执行，失败自动回退云端
- **型号定制**：677 条型号级差异（属性隐藏、类型覆盖、轮询间隔等）
- **模板引擎**：数据表里的表达式模板需要一个 Jinja 子集解释器
- **蓝牙 BLE**（`MiHome.Ble`）：MiBeacon 广播解析（温湿度计 / 人体传感器 / 门锁 / 按键 / 体脂秤等），
  v4/v5 加密用平台 AES-CCM 校验 token，v2/v3 旧版手工 CCM-CTR；Mi Service GATT 客户端与平台抽象
- **桌面端**（`MiHome.Desktop`）：**AwAUI** 自绘窗口（纯 C# 引擎 + `.awaui` 标记 + CSS），只做设备互联的 4 项能力（小米互传、妙享桌面、
  设备互联、跨设备剪贴板）+ 运行环境、通知、日志与设置；主题 / 强调色、托盘常驻与更新检测
- **互联服务重写**（`MiHome.Desktop` + `MiHome.Interconnect`）：用 .NET 接小米电脑管家的 SmartShare 宿主
  —— Thrift 管道、按方法名映射 `interconnect.*` 契约、
  **按原生 `FileAdapter` 实测形状做文件互传编解码**（deviceId 十六进制规范化、`count/transfers` 状态、
  `accept` 确认、事件新字段与热点事件合成）、进度归一化、设备历史、事件回调；没装管家时回落到
  小米互联服务（HyperConnect）的原生宿主 `MiPcContinuity.exe`（JSON-RPC over 命名管道）。
  **不提供进程内 Mock**（两个宿主都找不到时界面保持未连接并显示原因）

```
MiHome.sln
├─ src/MiHome.Core        类库（零第三方依赖，仅 BCL）—— 米家 SDK，不集成进桌面端
│  ├─ Cloud/              米家云：加密签名、二维码登录、Token 刷新、属性/动作/场景/统计
│  │  └─ Mqtt/            MQTT 5 报文编解码与极简客户端（TLS、订阅、心跳）
│  ├─ Spec/               MIoT-Spec：规格模型、解析、缓存、多语言翻译
│  ├─ Devices/            设备门面：属性读写校验、型号定制
│  ├─ Central/            中枢网关：MIPS 帧编解码、RPC 载荷、mDNS 发现、mTLS 证书
│  ├─ Channels/           通道路由 + 事件源：统一调用面、优先级、自动降级、云/本地推送
│  ├─ Scenes/             场景服务：云端目录 + 本地动作组合并、本地优先与云端回退
│  ├─ Diagnostics/        中枢网关自检：证书 → 发现 → 实连 → 设备列表，给出下一步建议
│  ├─ Local/              局域网 miIO：UDP 报文、AES 加解密、分片
│  ├─ Templating/         Jinja 模板子集引擎
│  ├─ Data/               领域数据表（嵌入资源）
│  └─ Json/               JSON 助手
├─ src/MiHome.Ble         蓝牙 BLE：MiBeacon 广播解析（v2–v5 加密）+ Mi Service GATT 客户端
├─ src/MiHome.Interconnect 互联 RPC 契约层：Thrift 编解码、命名管道传输、文件互传编解码、设备/传输/共享桌面模型（零依赖、跨平台，只对接小米电脑管家）
├─ src/MiHome.Desktop     桌面端：AwAUI 单窗口承载设备互联（不进 sln，Windows 专用，见 1.2 / 1.3）
├─ tests/MiHome.Tests     xUnit 测试
├─ .github/workflows      CI（双平台构建+测试）与 tag 发布流水线
├─ build/build.cs         本地构建脚本（Cake.Sdk 单文件，需要 .NET 10 SDK）
└─ tools/MiHomeDataGen.cs 数据表生成脚本（单文件，dotnet run 直接执行，不属于解决方案）
```

```bash
dotnet build            # 构建全部项目
dotnet test             # 定向跑与本次改动相关的用例

# 同样的流程也可以走 build/build.cs（Cake.Sdk 单文件脚本，需要 .NET 10 SDK，
# 且必须在仓库根目录执行——file-based app 没有 RunWorkingDirectory）
dotnet run build/build.cs                         # 默认：Clean → Build → Test
dotnet run build/build.cs -- --target=Ci          # CI 的构建测试作业：构建 → 测试
dotnet run build/build.cs -- --description        # 列出全部 target
```

> `tools/MiHomeDataGen.cs` 是 .NET 10 的 **file-based app**：没有 csproj、不进 sln，
> 用 `dotnet run tools/MiHomeDataGen.cs` 直接跑。类库与脚本的目标框架一致，都要求 .NET 10。

---

## 1. 快速开始

### 1.1 作为库使用

```csharp
using MiHome.Cloud;
using MiHome.Devices;

// 1) 登录（首次扫码，之后自动用 passToken 静默续期）
using var api = new MijiaApiClient();
await api.LoginAsync(async (qr, ct) =>
{
    Console.WriteLine(qr.LoginUrl);   // 也可用 QRCoder 渲染成图片
    await Task.CompletedTask;
});

// 2) 列设备
foreach (var device in await api.GetDevicesListAsync())
{
    Console.WriteLine($"{device.Name} {device.Model} {device.Did}");
}

// 3) 设备门面：按属性名读写，自动加载 MIoT-Spec
var lamp = await MijiaDevice.CreateAsync(api, name: "台灯");
Console.WriteLine(await lamp.GetAsync("on"));      // True / False
await lamp.SetAsync("brightness", 60);             // 越界会抛 ArgumentException
await lamp.RunActionAsync("toggle");

// 4) 批量读（一次请求）
var snapshot = await lamp.GetAllAsync(new[] { "on", "brightness", "color_temperature" });
```

通道路由：中枢网关本地优先，其次局域网直连，云端兜底：

```csharp
using MiHome.Central;
using MiHome.Channels;

// 中枢网关：先拉一次设备列表，只有挂在这台网关下的设备才会被本地通道接管
await using var central = new CentralMqttChannel(new CentralMipsOptions { Uid = "123456" });
await central.RefreshDeviceListAsync();

// 局域网 miIO：IP 与 token 可以从云端设备信息取，也可以手动 Add(did, ip, token)
var lan = new LanMiioChannel();
lan.AddRange(await api.GetDevicesListAsync());

var router = new MiChannelRouter()
    .Add(central)                      // 优先级 0：中枢网关本地 MQTT
    .Add(lan)                          // 优先级 1：局域网 miIO（仅 IP 设备）
    .Add(new CloudHttpChannel(api));   // 兜底：米家云 HTTP

lamp.WithRouter(router);
await lamp.GetAsync("on");             // 本地优先；都不可用时切到云端并冷却 60s
Console.WriteLine(router.LastChannel(lamp.Did));   // CentralMqtt / LanMiio / CloudHttp
```

订阅推送（需要先 `login --oauth`）：属性变化、事件、上下线都从云 MQTT 来：

```csharp
using MiHome.Channels;
using MiHome.Cloud;

using var oauth = new MiOAuthClient(new MiOAuthOptions { CloudServer = "cn" });
await using var mqtt = new CloudMqttChannel(oauth);

router.AddEventSource(mqtt);        // 事件源只负责推送，不参与读写选路

var events = await lamp.EnableEventsAsync();     // 内部完成连接 + SUBSCRIBE，幂等
using var subscription = events!.Subscribe(new CallbackObserver<DeviceEvent>(e =>
    Console.WriteLine($"{e.Timestamp:HH:mm:ss} {e.Kind} {e.Siid}.{e.Piid} value={e.Value} args={e.Arguments?.Count}")));

await Task.Delay(TimeSpan.FromMinutes(5));       // 期间属性变化会即时到达
```

也可以手动固定某条通道（`router.Pin(did, ChannelKind.CloudHttp)`），强制某个设备走云端或网关。

场景：本地优先执行，失败自动回退云端（需要先 `central cert` 申请网关证书）：

```csharp
using MiHome.Central;
using MiHome.Channels;
using MiHome.Scenes;

await using var central = new CentralMqttChannel(new CentralMipsOptions { Uid = "123456" });
var scenes = new MijiaSceneService(new CloudSceneCatalog(api), central)
{
    Log = Console.WriteLine,      // 回退原因会写到这里
};

foreach (var scene in await scenes.ListAsync())
{
    Console.WriteLine($"{scene.Name} [{scene.Id}]{(scene.Local ? " 本地" : "")}");
}

var result = await scenes.RunAsync("回家");          // 名称或 id 都行
Console.WriteLine($"{result.Success} via {result.Channel}");   // CentralMqtt / CloudHttp
```

型号定制与翻译：

```csharp
using MiHome.Devices;
using MiHome.Spec;

// 合并了 "*" → "*.light.*" → "yeelink.light.*" → 精确型号 的所有定制项
var customize = DeviceCustomizes.Get("yeelink.light.color1");
Console.WriteLine(string.Join(" ← ", customize!.Sources));
Console.WriteLine(string.Join(", ", customize.ExcludeMiotProperties));
Console.WriteLine(customize.ChunkProperties);

// 枚举值的中文名
Console.WriteLine(MiTranslations.ListDescriptions(property, "zh"));   // ["自动", "手动"]
```

### 1.2 桌面端（AwAUI）

`src/MiHome.Desktop` 是 **原生 Windows 界面**（C# + AwAUI 自绘，`.awaui` 标记 + CSS），只承载**设备互联**：
小米互传、妙享桌面、设备互联、跨设备剪贴板，外加运行环境、通知、日志与设置。
米家设备控制不再进桌面端（`MiHome.Core` / `MiHome.Ble` 保留为 SDK，见 §1.1）。

> 2026-12-16 起界面栈由 WPF 整体换成 **AwAUI 0.2.19**（`net10.0-windows10.0.19041.0`，不再设 `UseWPF`），
> 布局与视觉以反编译的小米电脑管家壳为准：1160×756 主窗口（48 顶栏 + 96 图标导航栏，按官方
> `dist` 网页的骨架用 AwAUI 自绘重画，不引 WebView）+ 328×568 托盘控制中心浮层，
> MiSans 字体、SVG 图标与亚克力底板都来自壳的安装目录（字体 / 图标 / 背景 / `Styles/app.css` 随产物复制）。
> 壳的实测数值与映射见 [docs/hyperconnect/16-xpm-desktop-shell.md](docs/hyperconnect/16-xpm-desktop-shell.md)。

```bash
# 运行（开发机需要 .NET 10 SDK / 运行时；不需要 Windows App Runtime / WebView2）
dotnet run --project src/MiHome.Desktop

# 直接 publish 出来的是「框架依赖」目录（不含运行时，目标机需装 .NET 10 运行时）；
# 要拿到能直接双击运行的包，走下面的 PublishDesktop
dotnet publish src/MiHome.Desktop -c Release -o out/desktop

# 与 CI / Release 同一条命令：发布运行包 = 应用 + **单独放置的运行时**（host/ + shared/）
# 会校验 exe / dll / Assets/icons，并反向断言运行时没有漏回根目录
dotnet run build/build.cs -- --target=PublishDesktop --app-version=0.3.0

# 产物固定是 artifacts/publish/desktop/（2026-11-21 起只有这一个发布 target，
# 不再有 publish/windows/<版本> 那一层复制）；脚本自己不产 zip，
# 需要压缩包的只有 release 作业从这份目录现打。
```

> 运行包布局（2026-11-21 起，仿 OpenList.Net/build）：应用按「框架依赖 + RID」发布，
> 目录里只有本应用自己的程序集与资源；`.NET 运行时单独摊在 host/ + shared/` 两个目录里
> （= `dotnet-install` 装出来的安装布局，不是自包含发布那种扁平形状），由 apphost 内嵌的
> `AppHostRelativeDotNet="."` 指过去：
>
> ```
> mihome-desktop.exe ─┐
> mihome-desktop.dll  ├─→ host/fxr/<ver>/hostfxr.dll
> Assets/ Styles/     │   shared/Microsoft.NETCore.App/<ver>/
> MiHome.*.dll        └
> ```
>
> 于是目标机**不需要预装 .NET**，运行时也不再以「上百个 dll 平铺在根目录」的形式出现。
> exe / dll / Assets / host / shared 必须保持相对位置（只拷 exe 出去跑不起来）。

> 发布产物**不随包任何原生互联运行时**：设备互联依赖目标机安装的小米电脑管家（`MiSmartShareHost.exe`）
> 或小米互联服务（`MiPcContinuity.exe`）。两者都没装时界面保持未连接并显示原因，**不回退进程内 Mock**。

> AwAUI 界面由源码生成 + SDK 编译，不走 WinUI 的 PRI / MRT 工具链，只装 dotnet SDK 的机器也能直接发布；
> 应用程序集与 exe 同级，SVG 图标、MiSans 字体与 `Styles/app.css` 随产物复制，运行时单独在 `host/` + `shared/`。

**页面与功能**

| 区域 | 内容 |
| --- | --- |
| **概览** | 设备面板（每台一张小卡、当前设备整行强调色、行内 hover 出「设为常用」、刷新、移除、扫码添加、响铃查找 / 电量回读）+ 能力卡片（小米互传卡可直接拖放或「选择文件」发送到当前设备，妙享桌面卡跳转） |
| **运行环境** | 只读检测互联宿主（`MiSmartShareHost` / `MiPcContinuity`）与安装版本、6 个核心服务；一键刷新、以管理员权限执行服务启停、防火墙入向放行与撤销、登录小米账号（官方登录窗） |
| **系统托盘** | Win32 `Shell_NotifyIcon` + 专用 STA 线程上的隐藏顶层窗口；**左键单击弹出 / 收起控制中心浮层、双击打开主界面**（单击推迟一个系统双击间隔执行，避免双击时浮层闪一下）、右键菜单按当前状态现算（打开或隐藏主界面、控制中心、设备互联、运行环境、设置、跨设备剪贴板勾选开关、托盘与自启开关、退出）；关窗可收进托盘（首次提示一次「程序仍在运行」），Explorer 重启后自动恢复图标 |
| **控制中心** | 328×568 浮层：账号头、跨设备剪贴板、妙享桌面、小米互传三个入口与设备在线状态 |
| **设置** | 主题（跟随系统/浅色/深色）、强调色（预设 + 取色板）、系统通知与测试、互传 / 设备上下线通知、开机自启动（HKCU Run）、托盘三项开关、默认以管理员权限运行、跨设备剪贴板（开关 / 快捷键 / 托盘入口回读）、检查更新、数据目录 |

**几个实现取舍**

- **账号只有小米电脑管家**：桌面端不自建账号体系、不做登录页；需要登录时调
  `mi_pc_business_thrift` 的 `request_login`，由官方拉起 `MiUserLogon.exe`（独立 CEF 进程）
- **托盘常驻但进程只有一个**：窗口 `Hide()` 后进程继续跑，`ShutdownMode=OnExplicitShutdown`，
  退出统一走 `ExitApplication`（摘托盘 → 关窗口 → 回收互联会话 → 落日志）
- **强调色只覆盖主题变量**：`AccentColorService` / `UiTheme` 整套生成 CSS 变量，切换时所有页面跟着变，
  页面标记与 CSS 里不写死颜色
- **更新检测**：`UpdateService` 读 GitHub Releases `latest`，比对程序集版本；启动时静默检查，
  手动检查才把网络错误弹出来

**构建上的两个坑（都写进 csproj 了）**

- `.awaui` 标记编译进程序集；但 `Assets/icons/**/*.svg`、`Assets/font/*.ttf` 与 `Styles/app.css`
  是按文件路径加载的 Content，漏拷会让界面降级成「只剩文字」或丢失样式，`PublishDesktop` / CI 因此守着它们是否在产物里
- 桌面工程**不进 `MiHome.sln`**：`net10.0-windows` 桌面工程只在 Windows 上构建，
  进了 sln 会让 Linux 那条 CI 直接红。CI 里单独有一个 `desktop` 作业在 windows-latest 上构建它

**数据文件**（`%LOCALAPPDATA%\MiHome.NET`）：

| 文件 | 内容 |
| --- | --- |
| `settings.json` | 设置文件（整份 JSON）：主题、强调色、托盘与启动、通知开关、互联设置、窗口尺寸 |
| `notifications.json` | 应用内通知中心（互传 / 设备 / 系统，最多 200 条） |
| `logs\desktop-YYYYMMDD.log` | Serilog 运行日志：启动关键路径、互联宿主拉起 / 连接、传输操作与未处理异常（按天滚动，保留 7 天，单文件超过 10 MB 再切） |

> 界面相关的问题先看 `logs\desktop-*.log`：桌面程序崩在界面构建 / 渲染里时控制台什么都留不下，
> 启动到哪一步、抛了什么异常、小米电脑管家宿主是否拉起并握手成功，只有这个文件里有。

### 1.3 设备互联（AwAUI）

桌面端左侧导航的「设备互联」分区，是把设备互联这一层用 **C# + AwAUI** 实现的原生界面
（与托盘控制中心共用同一份设置与同一个数据目录）。协议与业务语义在
`src/MiHome.Interconnect`（`net10.0`、零第三方依赖、跨平台可构建）；逆向整理见
[`docs/hyperconnect/`](docs/hyperconnect/README.md)，模块映射表见
[`06-winui3-rewrite.md`](docs/hyperconnect/06-winui3-rewrite.md)，通讯格式与界面功能对照见
[`10-comm-and-ui-spec.md`](docs/hyperconnect/10-comm-and-ui-spec.md)。

> 互联侧两个后端：小米电脑管家的 `MiSmartShareHost.exe`（Thrift 管道）优先，
> 没装管家时回落小米互联服务的 `MiPcContinuity.exe`（JSON-RPC over 命名管道）；
> 两条链路的方法名都沿用 `interconnect.*` 契约，也不再随包任何原生依赖。
> 耳机 / 通话协作、NFC、分布式相机、平板协同、SMB 远程文件管理等
> 自 **2026-11-03 起明确不做**，不再作为扩展范围。

```bash
# 直接运行（开发机需要 .NET 10 桌面运行时）
dotnet run --project src/MiHome.Desktop

# 发布绿色包（应用 + 单独的 host/ + shared/ 运行时，目标机不需要装 .NET）
dotnet run build/build.cs -- --target=PublishDesktop
```

| 页面 | 内容 |
| --- | --- |
| **首页** | 本机名 + 小米互传 / 妙享桌面两张卡片（纯跳转，无通讯） |
| **概览** | 原「互联设备」页并入此处（导航不再单列）：设备面板（设备列表：每台一张小卡、当前设备整行强调色、行内 hover 出「设为常用」、刷新、移除、扫码添加、**响铃查找 / 停止响铃**、**电量（列表或 `deviceInfo.getDeviceBatteryLevel` 回读）**）+ 能力卡片（**小米互传卡可直接拖放或「选择文件」发送到当前设备**并显示卡内进度，妙享桌面卡跳转） |
| **设备互联** | 只读的能力清单（设备互联 / 小米互传 / 妙享桌面 / 跨设备剪贴板）+ 互联会话状态。~~五个本地开关~~ 已于 2026-11-04 移除：原生侧没有对应 `setFeatureSetting` 键，拨了不起作用 |
| **小米互传** | 接收范围、保存位置、目标设备、传输列表与进度（真实 `count/transfers` 形状：文件名/文件数/体积/失败原因）、**发送（文件选择器或窗口拖拽）**、取消传输、收件接受/拒绝/取消接收、到达与完成弹系统通知 |
| **妙享桌面** | 任务栏入口（`desktop.get/setTaskbarSwitch`）、**优先局域网互联（`get/setCanSupportWlan`）**、**投屏标题栏显示（`get/setTitleState`）**、**三个快捷键可编辑 / 回读 / 恢复默认（`get/updateShortcutKey{state:1/2/3}` + `checkShortcut` 冲突校验 + `resetShortcuts`）**、自动隐藏标题栏、打开/激活/断开、投屏返回键（`sendNavigationCommand`，**当前宿主未实现，按钮保留并提示**）、**投屏画面**（原生 `MiScreenShare.exe` 窗口嵌入页面，可切回独立窗口）、**最近应用**（`getRecentApps{deviceId}`，图标解码自原生裸 base64，打开前 `checkAppIsValid` 校验、失效回退打开手机桌面，可单条断开） |
| **跨设备剪贴板** | 精简单页：剪贴板开关 + `getFeatureSettings` 回读的生效状态、同步开关快捷键、托盘入口状态、**原生「打开剪贴板」快捷键（`get/updateShortcutKey{state:10}` + `checkShortcut` 冲突校验）**；状态以原生回读为准，不以请求值为准 |
| **设置** | 账号登录/退出、外观（跟随系统/浅色/深色）、**系统通知（测试通知）**；「设备互联」区块：小米电脑管家连接状态与宿主位置 + 重新连接、互传保存目录；诊断信息（平台 / 日志目录）、检查更新 |
| **运行环境** | 只读检测互联宿主（`MiSmartShareHost` / `MiPcContinuity`）与安装版本 / 6 个核心服务、检查管家自身更新，以及官方组件（小米互联服务、AIService）的卸载入口 |

> 投屏接收（Miracast）、耳机、通话协作、分布式相机、NFC、热点、应用接续、远程文件管理，与平板协同、
> 通知镜像、跨设备低电量提醒、屏幕扩展、屏幕镜像、键鼠共享同属**明确不做**（2026-11-03 收敛 8 项，
> 2026-11-04 再移出屏幕扩展与屏幕镜像 / 键鼠共享）。旧 Thrift 栈的方法面统计与协议实现已随该栈删除，
> 不再保留；现行范围以 [AGENTS.md](AGENTS.md) §1 与 [`docs/hyperconnect/05-feature-map.md`](docs/hyperconnect/05-feature-map.md) 为准。
> 页面上有入口的项，逐控件对应的通讯方法与载荷见
> [`docs/hyperconnect/10-comm-and-ui-spec.md`](docs/hyperconnect/10-comm-and-ui-spec.md)。
> 平台 / 私有网络 / 定位授权三项诊断已接到设置页「高级设置」。

> **无 WebView**：原 Electron 客户端是 Web 技术栈（Electron + React），
> 本重写的界面**全部是 AwAUI 自绘控件**——不引用 `Microsoft.Web.WebView2`、不内嵌浏览器、不走 JS 桥。

> **界面形态照小米电脑管家的壳**（2026-11-18；2026-12-16 由 WPF 换成 AwAUI）：主窗口 1160×756（自绘标题栏 + 左侧导航 +
> 内容区），托盘控制中心是 328×568 的独立浮层（AwAUI `WindowBackdrop.Acrylic`）；
> 字体 MiSans、图标 SVG 与强调色 `#3482FF` 均取自壳的安装目录，色板由 `UiTheme` 生成 CSS 变量
> （Light / Dark 两套，跟随系统实时切换），控件样式在 `Styles/app.css` 与各页 `.awaui.global.css`（全部自绘，不用系统默认边框）。
> 历史设计文档 [`docs/hyperconnect/11-fluent2-ui.md`](docs/hyperconnect/11-fluent2-ui.md) 是 WinUI 3 时期的口径，仅作参考。

**互联后端：管家优先，互联服务回落**：设备互联先连小米电脑管家 `MiSmartShareHost.exe` 的 Thrift 管道
（`\\.\pipe\xpm2_mi_smart_share_host_thrift_v1`，TBinaryProtocol，服务方法 `InvokeJson(method, request)`，
返回值是 JSON-RPC 2.0 文本），宿主没在跑时由我们拉起（空闲会自己退出）。事件优先走宿主回调
（`smartshare.callback.register` + `OnJsonEvent`），注册失败时保留轮询兜底，两条路径都翻译成同一套
`interconnect.*` 事件名。
没装管家时回落到小米互联服务（HyperConnect）的原生宿主：定位 `MiPcContinuity.exe`
（配置 → 注册表 `App Paths` → `%ProgramFiles%\MI\HyperConnect\<版本>` 扫描），
本端作 JSON-RPC 服务端，建 `\\.\pipe\miclaw-interconnect-generic-<md5(用户名)>`
（2.0.5.610 的宿主只认这条，`--socket` 参数不生效），等 `system.handshake` 后反向调用同一套
`interconnect.*` 方法。
宿主是全局单实例：官方 `hyperConnect.exe` 在跑时拉不起第二个，界面会提示先退出官方客户端。

**两个宿主都找不到时不伪造连接**：契约层不编译任何 Mock 实现，桌面端找不到
`MiSmartShareHost.exe` / `MiPcContinuity.exe` 时会话保持未连接，界面显示失败原因。

**协议层的几个硬点**：

- Apache Thrift TBinaryProtocol（strict、无 framing）手写编解码；管道固定
  `\\.\pipe\xpm2_mi_smart_share_host_thrift_v1`
- 设备两套 ID：`deviceCenter` / `connection` / `desktop` 用 8 位十六进制 idhash，
  `midrop` 收发任务用宿主内 `uint id`；发送 / 取消前用 `getCachedDeviceList` 换号
- 文件互传：只发任务与路径，内容不过 RPC（由宿主自己读写盘）；`taskArrived` 的
  `{taskId,deviceId,fileCount,nounce,channel}` 用于 `receiveTask` / `rejectTask`
- 设备历史：单文件、版本 2、每账号 20 台、4320 小时、按 `uniDid` 迁移身份、临时文件原子写

**和原程序的差异**（有意的）：

| 项 | 原实现 | 本重写 |
| --- | --- | --- |
| UI 通信 | React + Electron IPC（647 条通道） | AwAUI 页面（`.awaui` + CSS）+ MVVM，VM 直接调契约层（没有 IPC 桥、没有 WebView） |
| 原生编解码 | `micontinuity_sdk.dll` / `libmirror.dll` | 不重写：互联走小米电脑管家 `MiSmartShareHost.exe` 的 Thrift 管道 |
| 文件互传形状 | JS 按契约文档做归一化 | 按 `FileAdapter` 1.2.0.34 **实测形状**编解码（`count/transfers`、`accept`、`fileType`），旧形状仅作兼容读取 |
| Agent 平台 | `packages/engine*`（≈900 个模块） | 不做（端侧 AI Agent 与互联无关） |
| Mock | JS 版测试替身 | 不提供：找不到小米电脑管家时界面保持未连接并显示原因 |

> `MiHome.Desktop`（只做设备互联）**不进 `MiHome.sln`**（`net10.0-windows` 桌面工程只在 Windows 构建），
> CI 里单独有一个 `desktop` 作业；契约层 `MiHome.Interconnect` 在 sln 里，Linux 也能构建与跑测试。

---

## 2. 实现要点

**云请求加密链**

1. `nonce = base64(8 字节随机 + 大端分钟数)`
2. `signed_nonce = base64(sha256(base64_decode(ssecurity) ‖ base64_decode(nonce)))`
3. 明文参数签名 → `rc4_hash__`；随后用 `RC4(signed_nonce)`（丢弃前 1024 字节）加密每个参数
4. 对密文参数再签名 → `signature`，附带 `ssecurity`、`_nonce`
5. 响应若是 gzip 流则先解压（按魔数 `1F 8B` 判断）

**模板引擎**：数据表里出现 176 个不同的表达式模板，涉及
`{{ }}`、`{% set %}`、`int/default/round/string/max/from_json/regex_replace` 等过滤器、
三元链、`in`、切片（`ids[0:1]`、`'000'~value[-3:]`）、字典字面量、方法调用（`.split`/`.get`）。
求值遵循 Jinja 语义：真值判定、`//` 向下取整、banker's rounding、`repr()` 规则、任意精度整数。

还有一个容易踩的点：**整个模板只有单个表达式时必须返回原生对象**而不是字符串，
否则 `set_template` 返回的 `{"method": ..., "params": [...]}` 会退化成字符串。

**通道路由**

- `IDeviceChannel` 统一 `get/set/action` 调用面，`CanHandle(did)` 声明能服务哪些设备；
  `MiChannelRouter` 按 `ChannelKind` 的枚举值排序（中枢 MQTT → 局域网 miIO → 云 MQTT → 云 HTTP），
  与注册顺序无关，可用 `Pin(did, kind)` 强制某条通道
- 只有「这条通道走不通」才降级：`ChannelUnavailableException`、`MiioException{IsOffline}`、
  `SocketException`、`IOException`、超时；业务错误（属性不支持、参数非法）原样抛出，不掩盖真实原因
- 失败通道按设备进入冷却（默认 60s），冷却期内优先其它通道；全部冷却时仍按序重试，避免永久不可用
- 读写按 did 分组选路，结果按请求顺序返回；`GetAllAsync` 的批量语义保持不变

**局域网 miIO（运行时不需要云端）**

| 能力 | miIO 方法 | 说明 |
| --- | --- | --- |
| 读属性 | `get_properties` | 支持批量，按请求顺序返回 |
| 写属性 | `set_properties` | 超过 15 条自动分片 |
| 执行动作 | `action` | 入参是 `in: [...]`，与云端 `/miotspec/action` 同形 |
| 设备信息 / 校验 token | `miIO.info` | 返回 deviceId、固件、MAC 等 |

- 认证：`token` 派生 key/iv，AES-128-CBC 加密 + MD5 校验；报文 `21 31 | length | 00000000 | deviceId | timestamp | md5 | payload`
- **token 来源可以完全脱离云端**：桌面端优先用云端设备信息里的 `localip`/`token`；拿不到时在设置 →「控制通道」手动登记 did + IP + token，控制阶段不再访问云端
- 时间戳取「本地时间 − 握手得到的设备时间差」，避免设备时钟漂移导致消息被拒
- 适用面：只有带 IP 的 Wi-Fi 设备；Zigbee/BLE 子设备没有 IP，走中枢网关
- 不包含（2026-11-09 移除）：UDP 广播 / `_miio._udp.local` 设备发现、`miio2miot` 私有属性映射、`mihome local/discover` 命令

**云 MQTT 推送**

- 授权：OAuth 2.0 授权码模式。`client_id=2882303761520251711`、回调 `http://homeassistant.local:8123`
  这一组值由小米 OAuth 服务登记，普通开发者无法自行注册；回调页本身打不开不影响，
  只要把浏览器地址栏里的 `?code=` 复制回来即可。换令牌走
  `GET https://ha.api.io.mi.com/app/v2/ha/oauth/get_token?data={client_id,redirect_uri,code,device_id}`
- 令牌：`expires_in` 按 70% 折减后缓存在 `auth.json` 的 `oauth.*` 扩展字段里，过期自动用 refresh_token 续期
- 连接：`{region}-ha.mqtt.io.mi.com:8883`，MQTT 5.0，`clean_start=true`，keepalive 60s，
  TLS 严格校验主机名（系统根证书，无需客户端证书）；用户名是 OAuth `client_id`，密码是 `access_token`，
  客户端标识是 `mihome-net.{uuid}`
- 订阅：每台设备三条 —— `device/{did}/up/properties_changed/#`、`device/{did}/up/event_occured/#`、
  `device/{did}/state/#`。注意官方主题里 `occured` 确实少一个 r，不能"顺手修正"
- 载荷：属性 `{"params":{"siid":2,"piid":1,"value":true}}`、事件 `{"params":{"siid":3,"eiid":1,"arguments":[…]}}`、
  上下线 `{"device_id":"…","event":"online","timestamp":…}`；时间戳缺失时用本地时间兜底
- 报文：CONNECT / SUBSCRIBE / CONNACK / SUBACK / PUBLISH / PUBACK / PINGREQ / DISCONNECT 全部手写，
  属性块一律按「长度前缀 + 内容」跳过；订阅 QoS 1，入站 QoS 1 回 PUBACK、QoS 2 回 PUBREC，避免 broker 反复投递
- 事件源与通道分离：`IDeviceEventSource` 不实现 `IDeviceChannel`，否则路由会在每次读写时先试一次
  只能订阅、不能请求-响应的通道，白白多一次失败
- 重连：5s 间隔重连并补订阅；新连接会清空订阅去重表，单台设备订阅失败不会阻塞其它设备

**中枢网关本地 MQTT**

- 发现：mDNS 查询 `_miot-central._tcp.local`，TXT 里的 `profile` 是 Base64 的 24 字节块 ——
  字节 1–8 为网关 did（大端），9–16 为 group id（倒序后转十六进制），字节 20 高 4 位是角色，
  字节 22 的第 1 位表示是否支持 MQTT 套件；只有「主网关 + 支持 MQTT」才能作为本地入口
- 鉴权：**mTLS 客户端证书**，没有用户名密码。私钥由本地生成 → 生成 CSR → 云端
  `POST /app/v2/ha/oauth/get_central_crt` 签发（请求体 `{"csr":"<base64(PEM)>"}`，
  `Authorization: Bearer{token}` 中间没有空格）；证书 CN 固定为 `mips.{uid}.{sha1(虚拟did)}.2`，
  `虚拟did` 必须跨进程稳定，否则重启后证书与客户端标识对不上
- 帧格式：`_MipsMessage` 是 TLV——「4 字节小端长度 + 1 字节类型 + 数据（字符串带 `\0`）」，
  类型 `0=ID / 1=RET_TOPIC / 2=PAYLOAD / 3=FROM`；没有 magic、版本号与校验和，
  解析必须按类型分派（FROM、RET_TOPIC 都是可选的）
- 主题：请求发 `master/proxy/get`（读，扁平 `{did,siid,piid}`）、`master/proxy/rpcReq`（写/动作，
  外层套 `rpc{id,method,params}`）、`master/proxy/getDevList`；帧里带 `ret_topic={虚拟did}/reply`，
  网关按帧里的 ID 回包，因此**关联只靠 ID**；通知走 `master/appMsg/notify/iot/{did}/property/#`
  与 `.../event/#`，设备列表变更走 `master/appMsg/devListChange`
- 增量：`devListChange` 的载荷是**变化的 did 列表**（`{"devList":["…"]}`），不含详情。
  收到后再发一次带 `{"filter":{"did":[…]}}` 的 `proxy/getDevList`，把「请求了但没返回」的 did
  判为移除。若网关忽略 filter 返回全量，则不会有 did 落在「没返回」里，因此不会误删
- 入站 QoS 2 补齐了 PUBREL → PUBCOMP，出站实现 QoS 0/1/2（发布请求用 QoS 1）
- 与官方实现的差异：官方用 **Ed25519** 生成私钥，而 .NET 的 TLS 栈无法加载 Ed25519
  （实测 `1.3.101.112 is not a known key algorithm`），本库改用 **ECDSA P-256**；
  证书主题、CN 格式、CSR 提交方式保持一致。若网关拒绝 P-256 客户端证书，只能退回到
  支持 Ed25519 的运行时（如官方 HA 集成）中转
- Windows 上客户端证书必须经 PFX 重导入后再交给 `SslStream`，直接用 PEM 加载会握手失败
  （已实测，代码里固定这么做）

**场景（本地执行）**

- 米家手动场景在云端是 `AppSceneService` 的 scene，在中枢网关本地是 **action group**，
  两者用**同一个 id** 关联，所以「能不能本地执行」只需要判断 id 在不在
  `proxy/getMijiaActionGroupList` 返回的列表里，不必理解场景内容
- 本地执行：`master/proxy/execMijiaActionGroup`，载荷只有 `{"id":"<场景id>"}`；
  回复 `code` 为 `0` 或 `1` 都算成功（`1` 表示已受理但结果未知）
- 网关只保存 id、不保存名字，场景名要回云端 `GetSimpleSceneList` 关联；
  云端目录不可用时仍能按 id 列出并执行本地场景
- `MijiaSceneService` 的语义：本地优先 → 本地失败自动回退云端 → 两条路都失败返回
  `Success=false` 的结果而不抛异常（批量执行时不会中断）；同名场景会抛
  `MultipleDevicesFoundException` 提示改用 id
- 回退只发生在「本地通道走不通」，云端业务失败不会被掩盖：`Message` 保留原始错误

**规格缓存**：`%LOCALAPPDATA%\mihome\miot-spec-cache\{urn}.json`，带 `format`/`version` 校验，
格式不匹配会自动重新拉取。

---

## 3. 数据表

`src/MiHome.Core/Data/` 下 3 个 JSON 以嵌入资源打包，随程序集一起分发：

| 文件 | 内容 |
| --- | --- |
| `device_customizes.json` | 677 条型号定制 |
| `translation_languages.json` | 9 种语言、1793 条词条 |
| `custom_templates.json` | 16 个具名模板 |

这些 JSON 是**本库的一等数据资产**，不是构建产物。需要从外部数据模块更新时：

```bash
# 生成（--out 缺省为 src/MiHome.Core/Data）
dotnet run tools/MiHomeDataGen.cs -- import --source <数据模块目录>

# 只校验现有 JSON（适合放进 CI）
dotnet run tools/MiHomeDataGen.cs -- verify
```

脚本自带一个 Python 字面量解析器（字典/列表/元组/字符串隐式拼接/四则运算/`**` 展开），
不需要 Python 运行时，也不依赖任何第三方包。它额外识别两种数据组织方式：

- `set_callback_via_param_index(n)`：生成 `{"__callback__": ..., "__args__": [n]}` 标记
- `名称.update({item: 名称[src] for src, dest in {...}.items() for item in dest})`：展开批量别名

`verify` 会校验结构、计数以及"键里混入了注释"这类历史问题，适合放进 CI。

脚本是 .NET 10 file-based app（单文件、无 csproj），**构建类库与改动数据表都只需要 .NET 10 SDK**。
产物写到用户目录的临时缓存里，不会在仓库内留下 `bin/`、`obj/`。

---

## 4. 测试

```bash
dotnet test
```

核心原则是用**逐字节固定的黄金向量**做比对，而不是「自己和自己对拍」：

- `CryptoTests`：`signed_nonce`、签名、5 个加密参数（含顺序）、RC4 密文、gzip 响应解密
- `MiioProtocolTests`：完整报文字节 hex 比对，另含往返、越界、坏 token 用例
- `MiotSpecTests`：规格解析、`siid.piid` 查找、下划线别名、取值域/枚举/步长校验、重名消歧
- `CloudClientTests`：假的 HTTP 通道会**解密请求并重新校验两级签名**，再返回 RC4 加密响应，覆盖
  `prop/get`、错误码、家庭列表，以及「设备列表 → 规格加载 → 读属性 → 写属性 → 本地校验失败」全链路
- `TemplateEngineTests`：全部 176 个模板 × 14 组上下文（**2324 个断言**），
  逐条比对字符串输出与原生返回值（含 277 次预期异常的类型）
- `DeviceCustomizeTests`：通配优先级（`*` → `*.light.*` → `yeelink.light.*`）、逗号列表拆分、翻译与枚举展开
- `ChannelRouterTests`：优先级排序、本地→云端降级、冷却期内跳过、冷却过期后重试、
  业务错误不降级、`Pin` 覆盖优先级、无通道可用的报错、多设备请求顺序
- `MqttProtocolTests`：CONNECT/SUBSCRIBE/PUBLISH 报文**逐字节 hex 比对**、变长整数的 8 个边界值、
  超长变长整数被拒、CONNACK/SUBACK 解析
- `MiOAuthTests`：授权链接参数、回调地址里 `code` 的提取（完整 URL / URL 编码 / 裸码 / 非法输入）、
  `device_id` 跨实例持久化、令牌读写与清除、换令牌请求（`data` 参数编码）与 401 处理、区域主机名推导
- `CloudMqttTests`：属性变化/事件/上下线三类载荷解析、未知主题与坏 JSON 被忽略、整数值不被转成 double、
  事件流多订阅者与失败隔离、路由器事件源的注册/去重/订阅调用
- `MipsMessageTests`：MIPS 帧**逐字节 hex 比对**、往返、未知字段跳过、截断/缺 PAYLOAD/ID 长度错误被拒
- `MipsRpcTests`：读/写/动作载荷结构（含布尔与中文字符串）、四种回复形态（扁平 / `result` 对象 /
  `result` 数组 / `error`）、取值与设备列表解析、通知解析（属性 / 事件 / 主题兜底 did）、
  场景动作组载荷（`{"id":...}`）与四种列表形态解析、带 `filter` 的增量设备列表载荷（逐字节）、
  `devListChange` 的三种载荷形态（did 数组 / 对象数组 / 设备映射）
- `MipsDiscoveryTests`：`profile` 解码（did / group id / 角色 / MQTT 位）、查询报文、SRV+TXT+A 组装、
  缺 profile / 缺 A 记录 / 用解析器兜底
- `MipsCertificateTests`：内置 CA 的 SHA-256 校验与自动修复、根 + 中间证书两段、CN 格式与稳定性、
  密钥复用、CSR 主题、证书保存后能取回私钥、剩余有效期
- `MiOAuthCentralCertTests`：签发请求的 `Authorization`（Bearer 无空格）、`X-Client-BizId`、
  `X-Client-AppId`、`csr` 的 Base64 编码、缺 cert 时报错
- `MqttClientPublishTests`：进程内假 broker 验证 QoS 0/1/2 发布（含 PUBREC / PUBREL / PUBCOMP 四段握手）
  与未连接时的报错
- `MijiaSceneServiceTests`：本地标注与本地独有场景合并、云端目录不可用时退回本地列表、
  本地优先、本地失败回退云端、`preferLocal:false` 只走云、按 id 直连不走云端目录、
  名称忽略空白与大小写、同名场景报错、两条路都失败时的结果形态
- `CentralDiagnosticsTests`：无证书时的下一步建议、证书存在但不连网关时的结论、
  已连接时的一句话摘要、（未发现网关 / 非主网关 / 未探测 / 连接失败）四种失败文案
- `CentralMqttChannelTests`：**进程内假网关**（真实 TLS + MQTT 5 + MIPS 帧 + 客户端证书校验）做端到端验证：
  mTLS 握手与订阅广播主题、`proxy/get` 读属性并核对载荷、`rpcReq` 写属性 / 动作、
  `devListChange` 增量增删（新增带详情并补订阅、未返回即移除）、
  属性 / 事件推送进事件流、场景动作组本地列表与执行、网关不回复时的超时报错、
  断线后自动重连并补订阅已知设备
- `MiBeaconCryptoTests`：手工 CCM-CTR 与平台 `AesCcm` **对拍**（保证跳标签路径正确）、
  错 key 抛异常、12 字节旧 key 的补齐规则
- `MiBeaconParserTests`：4 个 v5 加密**真实抓包黄金向量**（取自 HA `xiaomi_ble` 公开测试数据，
  CGG1 / CGDK2 / LYWSD03MMC / MJWSD06MMC）解出预期温湿度、无 key / 错 key 的状态区分、
  v3 旧版帧识别与垃圾过滤、明文帧（温度 / 按键事件 / 电量电压 / 未知 object 保留）、
  mesh 帧只标记不解析、帧内 MAC 与广播源不一致被拒、capability 字节偏移
- `MiServiceClientTests`：假 GATT 连接验证 Product ID / Version / Device ID 读取、token 写入与长度校验
- `InterconnectProtocolTests`：4 字节大端帧往返（长度头 / 16 MiB 上限 / 截断 / EOF）、现代与旧版
  `{kind,payload}` 信封解码、方法与超时映射、管道名 md5、错误码可重试判定
- `InterconnectHostTests`：服务端握手（`system.handshake` / 旧版 `name` 字段）、反向调用与 `-32601` /
  业务错误码映射、入站处理器（`Hello` / `Ping` / `Login` / `notifyAction`）、原生宿主定位
  （显式配置 / App Paths / 标准目录扫描 / 多版本取最高 / 未找到返回 null / `MiScreenShare.exe` 同目录推导）、
  **契约层不含任何进程内 Mock**（`InterconnectAssembly_ContainsNoInProcessMock`）
- `InterconnectClientTests`：发送空列表 / 非法文件名 / 相对路径 / 文件夹在本地就拦、设备忙时返回
  `FILE_TRANSFER_DEVICE_BUSY`、`respondToTransfer` 只发 `accept`、`transferArrived` 解码、功能开关按 key-value 下发
- `FileTransferCodecTests`：deviceId 十六进制规范化 / 等价判定、真实 `{count,transfers}` 与旧形状解码、
  同设备忙判定、`taskId → operationId` 回退、`message → error`、`transferArrived` 的 `files` 三种形状、
  热点事件「确认占位 + 失败合成」两条规则、进度归一化（发送代次过期、`Percent` / `SizeText`）
- `MiServicePipeTests`：MiService 登录通知管道的 `login_req` / `logout_req` **逐字节黄金向量**
  （4 字节 0 头 + 字段 3 / 11 + `{1: appId=44, 2: 1}`）、多字节 varint appId、`login_rsp` 嵌套包装
  与 `logout_rsp` 扁平结构解码、失败 `result` 保留、未知字段忽略、分包帧长度判断、
  **内存管道端到端**（发帧 → 假 MiService 收帧 → 回包 → 事件回调）、账号统一门面的两路合并与去重、
  断线重连后补发当前状态、**回声过滤与外部广播**（自己请求的应答 3 秒窗口内忽略、外部广播触发
  事件且 `AcceptExternalState` 对齐本地记账不回发）
- `MiUserProfileTests`：扫码确认响应里的 `nickName` / `icon` 落进凭据扩展字段并随 `auth.json`
  持久化、无资料字段时属性为空、头像按魔数判定扩展名落盘（PNG）且二次调用命中缓存、
  取图请求带 `userId` / `passToken` Cookie
- `ClipboardSyncPolicyTests`：剪贴板开关的纯逻辑（未连接 / 无目标设备 / 目标离线 / 能力位缺失时拒绝、
  `-32601` 与超时的可读原因、回读不一致或缺失不报已启用、回读一致才确认、状态落盘往返与损坏文件降级）

---

## 5. 持续集成与发布

两个工作流，构建与打包全部走 `build/build.cs`（与本地同一条命令），没有第三方构建 action；
各作业统一装 **.NET 10 SDK**——脚本是 file-based app，SDK 8 跑不了：

| 工作流 | 触发 | 做什么 |
| --- | --- | --- |
| `ci.yml` | push `main` / PR / 手动 | Ubuntu + Windows 双平台 `restore → build → test`（Linux 侧只用来守住契约层跨平台可构建，不发包）；桌面端作业先**初始化版本号**（tag → tag 版本，否则 `<props 版本>-ci.<构建号>`），再跑 `PublishDesktop`（发布清单 exe / dll / `Assets/icons`、运行时在 `host/` + `shared/`、运行时不许漏回根目录、根目录不许有脚本 / 不许残留 `bin/` 或 `native-interconnect/` / 脚本不产 zip），最后把运行包**目录**作为附件上传 |
| `release.yml` | push tag `v*` | 解析 tag → 先跑全量测试（红了不出包）→ Windows 运行包（`PublishDesktop`，应用 + 单独的 `host/` + `shared/` 运行时）→ 归档 + `SHA256SUMS.txt` → 创建 GitHub Release（2026-11-17 起不再附带 CLI） |

**只发 Windows 产物，也不再发 nupkg**（2026-11-08 收敛）：非 Windows 的 CLI
（linux-x64 / linux-arm64 / osx-arm64 / osx-x64）与 `MiHome.Core` / `MiHome.Ble` 的 nuget 包整项移出——
跨架构产物在 CI 上只能交叉编译、跑不起来，发出去等于没验证过。`Directory.Build.props` 里
`<IsPackable>false</IsPackable>` 兜底，`dotnet pack` 不会再产出包。

发布一个版本就是打 tag：

```bash
git tag v0.3.0
git push origin v0.3.0
```

- **tag 是版本的唯一真相**（`v1.2.3` 或 `v1.2.3-rc.1`）：构建时用 `--app-version` 注入（脚本转成 `-p:Version`），
  `Directory.Build.props` 里的值只作参考；版本号带 `-` 自动标成 prerelease。
- 产物命名：`mihome-windows-<版本>-x64.zip`（Windows 运行包），以及 `SHA256SUMS.txt`。
  **2026-11-17 起 Release 只发桌面端**，CLI 不再随发版。
- Windows 运行包**与本地跑的是同一份产物**（2026-11-21 起发布只有 `PublishDesktop` 一个 target）：
  `artifacts/publish/desktop/`，没有 `publish/windows/<版本>` 那一层复制。
  `mihome-desktop.exe`、`mihome-desktop.dll` 与其余应用 dll 同级，
  界面资源（`Assets/`：SVG 图标与 ico；字体已打进程序集）也在根目录，
  **.NET 运行时单独放在** `host/`（hostfxr）与 `shared/`（Microsoft.NETCore.App +
  Microsoft.WindowsDesktop.App）里，apphost 内嵌 `AppHostRelativeDotNet="."` 指过去；
  另带 `LICENSE` 与 `README-WINDOWS.txt`。构建时会校验运行时布局、
  **反向断言运行时没有漏回根目录**（出现 `coreclr.dll` / `System.Private.CoreLib.dll` 即失败）、
  拒绝根目录出现 `.cmd` / `.ps1` 中转脚本、拒绝残留 `bin/` 与 `native-interconnect/`；
  **脚本不产 zip**（2026-11-17），Release 附件里的 `mihome-windows-<版本>-x64.zip`
  由 release 作业从这份目录现打。
- 运行包**自带 .NET 运行时**（`host/` + `shared/`，约 155 MB），目标机不再需要装
  .NET 10 桌面运行时或 Windows App Runtime；互联 / 妙享桌面仍需另行安装**小米电脑管家**，
  缺失时**不回退进程内 Mock**，界面保持未连接并显示原因。`README-WINDOWS.txt` 写明了这两条。
- 流水线会用桌面端程序集的 `ProductVersion`（形如 `0.4.0+<sha>`）自检产物版本是否等于 tag，
  避免「发出去的包还是上个版本」。
- 不再发布到 nuget.org（2026-11-08）：`Pack` target 与 `NUGET_API_KEY` 推送步骤一并删除，
  Release 附件只剩一个 zip 与 `SHA256SUMS.txt`。

本地复现核心发布命令（不需要 Docker）：

```bash
# 与 release.yml 的 desktop 作业一致
dotnet run build/build.cs -- --target=PublishDesktop --app-version=0.4.0
```

---

## 6. 设计取舍

| 项 | 说明 |
| --- | --- |
| 实体层 | 不提供 Entity/Coordinator 抽象。要做面板或自动化，直接消费 `MiotSpec` + `MijiaDevice` |
| 零第三方依赖 | `MiHome.Core` 只用 BCL；二维码渲染由使用方自己接（桌面端已不再提供米家扫码登录） |
| 模板覆盖范围 | 只实现数据表实际用到的子集。未实现的过滤器会抛 `No filter named ...`，不会静默算错 |
| 位运算 | 数据表未使用 `&`/`\|`/`^`/`<<`（`\|` 只作过滤器），故未实现；自定义模板请改用函数形式 |
| 浮点步长校验 | 用 `(value-min)/step` 是否接近整数判断，避免 `0.5`、步长 `0.1` 这类合法值被误杀 |
| 中枢网关密钥 | 官方用 Ed25519，.NET 无法加载该私钥（TLS 栈限制），改用 ECDSA P-256。宁可偏离算法也不引入 BouncyCastle 或自写 TLS；若网关不接受 P-256，本地通道会如实报错并降级到云 |
| 场景执行结果 | 不抛异常而返回 `Success`/`Channel`/`Message`：批量执行场景时不该被一个失败打断；只有「输入本身有歧义」（同名场景）才抛异常 |
| 场景本地判定 | 只比对 id，不解析场景内容。网关存的是 id 列表，云端存的是 id+名称，两边靠 id 对齐，避免复制一份场景编排逻辑 |
| MIPS 主题解析 | 不依赖主题前缀判断设备：载荷里总有 `did`，主题只在缺失时兜底。不同固件对 `master/` 广播主题的改写方式不一致，靠主题匹配很容易踩坑 |
| 通道抽象 | 只统一 `get/set/action`，不抽象「设备类型」。推送走独立的 `IDeviceEventSource`，云 MQTT 与中枢网关 MQTT 都已实现 |
| BLE 覆盖范围 | 广播链路（MiBeacon 全量解析 + v2–v5 解密）是 BLE 设备的主要数据来源，全量实现并用真实抓包做黄金向量；GATT 控制链路只实现 Mi Service 的身份读取与平台抽象（`IBleGattConnection`），标准认证（SDS）涉及 ECDH 协商未实现——没有认证的 GATT 读写会被固件拒绝，宁缺毋滥 |
| 本地通道失败缓存 | 诊断侧记住上次失败原因：没证书时立刻返回「未配置」，不让每个调用都白等一次连接超时；诊断类工具每次都重新实测，避免修好证书后仍被缓存挡住 |
| 设备列表变更 | `devListChange` 载荷是 did 列表而非完整设备表，收到后按 did 再查一次（带 `filter`）。「请求了但没返回」才判移除，网关忽略 filter 时不会误删 |
| 日志 | 通道通过 `Log` 回调输出（如 `CentralMqttChannel.Log`），库本身不依赖任何日志框架 |

---

## 7. 许可证与致谢

本仓库以 **GPL-3.0** 发布，见 `LICENSE`。

> **为什么不是 MIT**：本库的云 API 层（`MiHome.Cloud`）衍生自 GPL-3.0 项目。
> 把代码翻译成另一种语言仍构成衍生作品，因此这部分不能改用 MIT。
> 若确实需要宽松许可，唯一合法路径是把 `Cloud/` 依据协议事实做独立重写
> （不参照现有 GPL 实现），工作量约 1500 行，且需要能证明重写过程独立。

技术与数据来源：

- [al-one/hass-xiaomi-miot](https://github.com/al-one/hass-xiaomi-miot)（Apache-2.0）：MIoT-Spec 模型、
  型号定制与翻译数据
- [Do1e/mijia-api](https://github.com/Do1e/mijia-api)（GPL-3.0）：米家云 API、加密签名与设备门面
- [AlexxIT/XiaomiGateway3](https://github.com/AlexxIT/XiaomiGateway3)：miIO 报文的原始实现
- [Squachen/micloud](https://github.com/Squachen/micloud)：云加密链的原始实现

仅供学习研究，请遵守米家服务条款；因使用本库产生的任何后果由使用者自行承担。
