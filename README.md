# MiHome.NET

[![CI](https://github.com/lytree/mihome/actions/workflows/ci.yml/badge.svg)](https://github.com/lytree/mihome/actions/workflows/ci.yml)
[![Release](https://github.com/lytree/mihome/actions/workflows/release.yml/badge.svg)](https://github.com/lytree/mihome/actions/workflows/release.yml)

米家（Mi Home）设备的 **.NET 10** 客户端库 + 命令行 + MCP Server。

- **米家云 API**：二维码登录、Token 静默续期、家庭/设备/场景/耗材、属性读写、动作、统计、小爱音箱
- **MIoT-Spec**：规格模型、解析、磁盘缓存、参数本地校验、多语言
- **局域网 miIO**：UDP 握手、AES-128-CBC、报文封装、分片、重试
- **通道路由**：云 HTTP 与局域网 miIO 统一抽象，按设备自动选路、失败逐级降级
- **云 MQTT 推送**：OAuth2 授权 + 手写 MQTT 5 客户端，属性变化/事件/上下线改为推送，不再轮询
- **中枢网关本地 MQTT**：mDNS 发现 + mTLS 证书 + `_MipsMessage` 帧，断网也能控制与收事件
- **场景本地执行**：米家手动场景在中枢网关本地按动作组执行，失败自动回退云端
- **设备发现**：UDP 广播握手 + mDNS（`_miio._udp.local`），不必事先知道设备 IP
- **老设备适配**：把只有 miIO 属性的老设备映射成 MIoT 语义（241 个型号 / 706 条映射）
- **型号定制**：677 条型号级差异（属性隐藏、类型覆盖、轮询间隔等）
- **模板引擎**：数据表里的表达式模板需要一个 Jinja 子集解释器
- **本地自检**：`mihome doctor` 一次看清凭据 / 规格缓存 / 局域网 / 中枢网关哪里不通
- **MCP Server**：16 个工具，stdio + JSON-RPC 2.0，零外部依赖；设备读写与场景执行可选择本地优先
- **管理平台**（`MiHome.Web`）：本地 Web 控制台，设备面板由 MIoT-Spec 自动生成，含场景、自动化、实时推送与通道诊断；
  趋势数据可导出 CSV，规则命中可推送到企业微信 / 钉钉群机器人；对外监听时自动启用访问令牌
- **蓝牙 BLE**（`MiHome.Ble`）：MiBeacon 广播解析（温湿度计 / 人体传感器 / 门锁 / 按键 / 体脂秤等），
  v4/v5 加密用平台 AES-CCM 校验 token，v2/v3 旧版手工 CCM-CTR；Mi Service GATT 客户端与平台抽象
- **桌面端**（`MiHome.Desktop`）：**WinUI 3** 原生窗口，扫码登录、按房间浏览设备、卡片直接开关、
  详情面板按 MIoT-Spec 现画控件（开关 / 滑块 / 下拉 / 动作按钮）、场景一键执行、本地定时开关、
  自定义设备名、主题 / 强调色 / 界面缩放，以及系统托盘、桌面挂件、小爱语音、更新检测
- **互联服务重写**（`MiHome.Desktop` 的互联分区 + `MiHome.Interconnect`）：把小米互联服务（HyperConnect 2.0.3.566）
  的「设备互联」用 .NET 重写 —— JSON-RPC over 命名管道契约（握手/超时/错误码）、**按原生 `FileAdapter`
  实测形状做文件互传编解码**（deviceId 十六进制规范化、`count/transfers` 状态、`accept` 确认、
  事件新字段与热点事件合成）、进度归一化、设备历史、原生宿主拉起，外加同一窗口内的 WinUI 3 互联分区与
  进程内 Mock 宿主（没装原生服务也能把界面点完整）

```
MiHome.sln
├─ src/MiHome.Core        类库（零第三方依赖，仅 BCL）
│  ├─ Cloud/              米家云：加密签名、二维码登录、Token 刷新、属性/动作/场景/统计
│  │  └─ Mqtt/            MQTT 5 报文编解码与极简客户端（TLS、订阅、心跳）
│  ├─ Spec/               MIoT-Spec：规格模型、解析、缓存、多语言翻译
│  ├─ Devices/            设备门面：属性读写校验、miio2miot 适配、型号定制
│  ├─ Central/            中枢网关：MIPS 帧编解码、RPC 载荷、mDNS 发现、mTLS 证书
│  ├─ Channels/           通道路由 + 事件源：统一调用面、优先级、自动降级、云/本地推送
│  ├─ Scenes/             场景服务：云端目录 + 本地动作组合并、本地优先与云端回退
│  ├─ Diagnostics/        中枢网关自检：证书 → 发现 → 实连 → 设备列表，给出下一步建议
│  ├─ Local/              局域网 miIO：UDP 报文、AES 加解密、分片、设备发现
│  ├─ Templating/         Jinja 模板子集引擎
│  ├─ Data/               领域数据表（嵌入资源）
│  └─ Json/               JSON 助手
├─ src/MiHome.Cli         命令行工具 mihome
├─ src/MiHome.Ble         蓝牙 BLE：MiBeacon 广播解析（v2–v5 加密）+ Mi Service GATT 客户端
├─ src/MiHome.Mcp         MCP Server
├─ src/MiHome.Web         管理平台：ASP.NET Core API + 免构建前端（wwwroot）
├─ src/MiHome.Interconnect 互联 RPC 契约层：帧编解码、JSON-RPC 服务端/客户端、文件互传编解码、原生宿主定位与接入、投屏窗口选择、电脑管家 Thrift 门面（平板协同/耳机/通话/NFC/相机/Miracast）、Mock 宿主（零依赖、跨平台）
├─ src/MiHome.Desktop     桌面端：WinUI 3 单窗口承载两条产品线 —— 设备控制 + 设备互联分区（不进 sln，Windows 专用，见 1.5 / 1.6）
├─ tests/MiHome.Tests     xUnit 测试（523 个用例）
├─ .github/workflows      CI（双平台构建+测试）与 tag 发布流水线
├─ build/build.cs         本地构建脚本（Cake.Sdk 单文件，需要 .NET 10 SDK）
└─ tools/MiHomeDataGen.cs 数据表生成脚本（单文件，dotnet run 直接执行，不属于解决方案）
```

```bash
dotnet build            # 构建全部项目
dotnet test             # 523 个用例

# 同样的流程也可以走 build/build.cs（Cake.Sdk 单文件脚本，需要 .NET 10 SDK，
# 且必须在仓库根目录执行——file-based app 没有 RunWorkingDirectory）
dotnet run build/build.cs                         # 默认：Clean → Build → Test
dotnet run build/build.cs -- --target=Ci          # CI 的构建测试作业（构建 + 前端语法 + 测试）
dotnet run build/build.cs -- --description        # 列出全部 target
```

> `tools/MiHomeDataGen.cs` 是 .NET 10 的 **file-based app**：没有 csproj、不进 sln，
> 用 `dotnet run tools/MiHomeDataGen.cs` 直接跑。类库与脚本的目标框架一致，都要求 .NET 10。

---

## 1. 快速开始

### 1.1 命令行

```bash
# 扫码登录（会打印二维码，也可导出 PNG）
dotnet run --project src/MiHome.Cli -- login --qr-out qr.png

# 列出设备
dotnet run --project src/MiHome.Cli -- list devices

# 查看设备支持哪些属性/动作
dotnet run --project src/MiHome.Cli -- info --device 台灯

# 读属性（支持一次读多个）
dotnet run --project src/MiHome.Cli -- get --device 台灯 --prop on,brightness

# 写属性（类型/范围/枚举会先本地校验）
dotnet run --project src/MiHome.Cli -- set --device 台灯 --prop brightness --value 60

# 执行动作（参数为 JSON 数组）
dotnet run --project src/MiHome.Cli -- action --device 扫地机 --action start-clean --value '[18]'

# 查看 MIoT-Spec
dotnet run --project src/MiHome.Cli -- spec "urn:miot-spec-v2:device:light:0000A001:yeelink-lamp4:1"

# 局域网直连（不经云，需要设备 IP + token）
dotnet run --project src/MiHome.Cli -- local info --host 192.168.1.50 --token 00112233445566778899aabbccddeeff
dotnet run --project src/MiHome.Cli -- local get  --host 192.168.1.50 --token <token> --did 123456 --siid 2 --piid 1

# 发现局域网内的设备（默认广播握手，--mdns 同时查询 _miio._udp.local）
dotnet run --project src/MiHome.Cli -- discover --timeout 5

# 读写时优先走局域网（IP 与 token 自动从云端设备信息取），失败自动降级到云端
dotnet run --project src/MiHome.Cli -- get --device 台灯 --prop on --lan

# 云 MQTT 推送：先做一次 OAuth2 授权（打印链接，把回调地址粘回来），再订阅设备事件
dotnet run --project src/MiHome.Cli -- login --oauth
dotnet run --project src/MiHome.Cli -- watch --device 台灯 --seconds 60

# 中枢网关本地控制：发现网关 → 申请客户端证书 → 读设备列表 → 本地读写
dotnet run --project src/MiHome.Cli -- central discover --timeout 5
dotnet run --project src/MiHome.Cli -- central cert            # 用 CSR 向云端换证书（需先 login --oauth）
dotnet run --project src/MiHome.Cli -- central devlist
dotnet run --project src/MiHome.Cli -- get --device 台灯 --prop on --central

# 本地场景与本地推送：--central 表示「本地优先，失败回退云端」
dotnet run --project src/MiHome.Cli -- scene list --central      # 标注哪些场景断网也能执行
dotnet run --project src/MiHome.Cli -- scene run 回家 --central
dotnet run --project src/MiHome.Cli -- watch --central --seconds 60
dotnet run --project src/MiHome.Cli -- central actions           # 只看网关本地保存的动作组
dotnet run --project src/MiHome.Cli -- central run <场景id>      # 只走本地，不回退

# 一通百通的自检：凭据 / 规格缓存 / 局域网 / 中枢网关
dotnet run --project src/MiHome.Cli -- doctor
dotnet run --project src/MiHome.Cli -- doctor --online           # 真的发请求、真的连网关

# 老设备适配规则 / 型号定制 / 翻译
dotnet run --project src/MiHome.Cli -- miio2miot --model 090615.switch.xswitch02
dotnet run --project src/MiHome.Cli -- miio2miot --model chuangmi.plug.v1 --prop prop.2.1
dotnet run --project src/MiHome.Cli -- customize --model yeelink.light.color1
dotnet run --project src/MiHome.Cli -- translate off --lang zh

# 作为 MCP Server 运行（stdio）
dotnet run --project src/MiHome.Mcp
```

`--json` 可用于 `list`、`spec`、`info`、`get`、`stats`、`miio2miot`、`customize`，便于脚本消费。

凭据默认落在 `%APPDATA%\mihome\auth.json`（非 Windows 为 `~/.config/mihome/auth.json`），
可用 `-p <path>` 指定；MCP Server 用 `--auth <path>` 或环境变量 `MIHOME_AUTH_FILE` 指定。

### 1.2 作为库使用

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

通道路由：局域网优先，云端兜底（`--lan` 对应的库用法）：

```csharp
using MiHome.Channels;

// 从云端设备信息里自动取 localip 与 token；没有 IP 的设备会被跳过
var lan = new LanMiioChannel();
lan.AddRange(await api.GetDevicesListAsync(), log: Console.WriteLine);

var router = new MiChannelRouter()
    .Add(lan)                          // 优先级 1：局域网 miIO
    .Add(new CloudHttpChannel(api));   // 优先级 2：米家云 HTTP

lamp.WithRouter(router);
await lamp.GetAsync("on");             // 走局域网；设备离线时自动切到云端并冷却 60s
Console.WriteLine(router.LastChannel(lamp.Did));   // LanMiio 或 CloudHttp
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

也可以手动固定某条通道（`router.Pin(did, ChannelKind.CloudHttp)`），或只关心发现结果：
```csharp
using MiHome.Local;

foreach (var device in await MiioDiscovery.DiscoverAsync(TimeSpan.FromSeconds(5)))
{
    Console.WriteLine($"{device.Address}:{device.Port} id={device.DeviceId} token={device.Token ?? "已绑定"}");
}
```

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

老 miIO 设备（只有 miIO 属性、没有 miot-spec 属性）走 `Miio2Miot`：

```csharp
using MiHome.Devices;
using MiHome.Local;

// 1) 按型号拿适配规则（内部已处理别名与 extend_model 继承）
var adapter = Miio2Miot.FromModel("chuangmi.plug.v1", spec);

// 2) 用局域网 miIO 通道读原始属性
var transport = new MiioClientTransport(new MiioClient(host, token));
var values = await adapter.ReadMiioPropsAsync(transport);
// values: { on: "on", temperature: 32, usb_on: "off", wifi_led: "on" }

// 3) 映射成 miot 属性（onoff / dict / value_ratio / template 全部生效）
foreach (var prop in adapter.MapProperties(new[] { "prop.2.1", "prop.2.101" }))
{
    Console.WriteLine($"{prop.Siid}.{prop.Piid} = {prop.Value}");
}

// 4) 写属性：自动拼出 miIO 命令（含 set_template 返回的 {"method": ...}）
var result = await adapter.SetPropertyAsync(transport, 2, 1, true);
// 实际发出：set_on [1]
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

### 1.3 MCP Server

```jsonc
// 在支持 MCP 的客户端里配置
{
  "command": "dotnet",
  "args": ["run", "--project", "src/MiHome.Mcp", "--", "--auth", "C:\\Users\\你\\AppData\\Roaming\\mihome\\auth.json"]
}
```

16 个工具：`list_homes`、`list_devices`、`list_scenes`、`list_consumables`、`get_device_spec`、
`get_device_properties`、`set_device_property`、`run_device_action`、`run_scene`、`get_local_status`、
`discover_devices`、`get_statistics`、`run_speaker_command`、`speaker_play`、`login`、`login_status`。

本地能力相关：

- `get_local_status`：中枢网关自检（证书 → mDNS → 实连 → 设备列表），返回 `usable` 与一句 `summary`，
  回答「能不能断网控制」之前先调它；`probe=false` 只看本地状态不连网关
- `discover_devices`：局域网 UDP 握手 + 中枢网关 mDNS，返回 IP / deviceId / 型号 / 是否回传 token
- `run_scene` 的 `mode`：`auto`（默认，本地优先、失败回退）/ `local`（只走网关，断网可用）/ `cloud`
- `get_device_properties`、`set_device_property`、`run_device_action` 的 `local=true`：
  优先走中枢网关本地，设备不在网关直连列表（BLE/Zigbee 子设备）时自动落到云端
- 中枢通道惰性建立并缓存失败原因：没证书时立刻按「未配置」返回，不会让每个工具都白等一次连接超时

### 1.4 管理平台（Web 控制台）

```bash
# 默认只监听本机回环，打开 http://127.0.0.1:5080 扫码登录
dotnet run --project src/MiHome.Web

# 没有账号也可以看界面：内置 6 台示例设备，不访问米家云
dotnet run --project src/MiHome.Web -- --demo

# 局域网里其它设备访问：会自动生成访问令牌，控制台里会打印带令牌的地址
dotnet run --project src/MiHome.Web -- --listen http://0.0.0.0:5080

# 自己指定令牌（至少 8 位），或用 --no-auth 明确关掉校验
dotnet run --project src/MiHome.Web -- --listen http://0.0.0.0:5080 --token my-secret-token
```

页面分五块：

| 页面 | 内容 |
| --- | --- |
| **概览** | 设备/在线/场景/自动化统计、收藏设备卡片（开关直接可控）、实时事件流 |
| **设备** | 按房间分组、搜索、快捷开关；点开设备是自动生成的控制面板，底部是最近 6 小时 / 24 小时 / 7 天的趋势曲线，可一键导出当前时间窗的 CSV |
| **场景** | 米家手动场景列表，标注「可本地执行」，一键运行（本地优先、失败回退云端） |
| **自动化** | 规则 CRUD：属性满足条件或每天定时触发，串行执行「写属性 / 执行场景 / 等待 / 发送通知」 |
| **设置** | 登录与退出、设备别名/房间/收藏、通道自检、局域网设备发现、规则通知（Webhook）、访问控制状态 |

**面板是怎么来的**：没有针对型号写死任何控件。平台把 MIoT-Spec 的属性翻译成控件类型 ——
`bool → 开关`、`value-list → 分段选择`、`value-range → 滑块`、`0..0xFFFFFF 的 color → 取色器`、
只读属性 → 数值展示；服务按 `device-information` 过滤，枚举值优先取 `description_zh_cn`。
所以台灯、插座、窗帘、传感器共用同一套渲染逻辑，新设备接进来就有面板。

**趋势曲线是怎么来的**：后台每 5 分钟批量读一次在线设备的数值属性，追加到「数据目录/history」
下的 JSONL（每台设备一个文件，一行一次采样）。只记录数值型属性 —— 开关量、枚举、颜色不画线
（把它们连成折线没有意义）；查询时按时间窗过滤后做等宽分桶平均，一次最多给前端 180 个点，
所以保存 7 天也不会把几十万个点丢进浏览器。曲线由内联 SVG 绘制，没有图表库。

采样节奏与保留时长可调：`--history-interval 60`（秒，10–3600）、`--history-days 30`（1–90），
`--no-history` 直接关掉（此时设备面板不显示趋势区）。演示模式会一次性补最近 6 小时的合成曲线，
方便没有账号时看效果。

**导出 CSV**：趋势区右上角的「导出 CSV」直接请求 `GET /api/history/{did}/export`，拿到的是**原始采样行**
而不是曲线上的点 —— 曲线的等宽分桶会做平均，拿平均值去核对电费是错的。文件是 UTF-8 带 BOM
（Excel 双击打开中文不乱码）、CRLF 换行、本地时间，表头取规格里的中文标签与单位（`温度(°C)`），
列顺序与页面曲线一致；某一行没采到某个属性时留空，不拿 0 顶替。单次最多 5 万行（默认 5 分钟采样
7 天只有 2016 行，只有把采样调到 10 秒才会撞上）。

**命中通知**：给规则加一个「发送通知」动作，执行完就把摘要 POST 到 Webhook。企业微信与钉钉的
文本消息是同一套结构（`msgtype=text`），填机器人地址即可；`generic` 发 `{title,text,at}` 给自建接收端。
同一条内容在「最小间隔」（默认 20 秒）内只发一次，挡住属性抖动刷屏；HTTP 5xx 与网络错误重试一次，
机器人返回 `errcode != 0` 直接判失败（密钥错了重试没有意义）。动作的 `value` 支持自定义模板
（`{rule}` / `{message}` / `{reason}`），留空则发「规则名 + ✓/✗ + 做了什么 + 触发原因」。
通知失败只会在事件流里留一条提示，不会影响规则本身的执行结果。

几个实现上的取舍：

- **读写统一走通道路由**：设备读写与命令行一致，中枢网关 → 局域网 miIO → 云 HTTP 逐级降级，
  每次成功读写都会在设备卡片上留下实际走的是哪条通道
- **批量读值而不是逐条读**：一台设备一次请求读主控服务的可读属性 + 关键传感器（上限 20 个），
  避免空调/扫地机这类上百属性的设备把云端打出限流
- **乐观更新**：写属性成功后本地立即更新，界面不等推送；收到推送再覆盖一次，值一致所以不会跳
- **实时通道用 SSE**：`/api/events/stream` 把 `DeviceEvent` 直接推给浏览器，断线由 `EventSource` 自动重连
- **自动化只做一层**：单触发 + 动作链，条件交给属性的比较运算符。规则有冷却时间与执行期互斥，
  不会因为「自己触发自己」打转；每次执行结果写进规则卡片
- **不引入前端构建链**：`wwwroot` 下三个文件（`index.html` / `styles.css` / `app.js`），
  没有 npm、没有打包步骤，`dotnet run` 直接可用

**REST API**（前端只依赖这些 JSON）：

```
GET  /api/auth/status             是否需要令牌、当前浏览器是否已通过
POST /api/auth/login|logout       令牌换 Cookie / 清除 Cookie
GET  /api/session                 登录态、凭据路径、数据目录
POST /api/session/qr              生成二维码（SVG 内联，无需图片资源）
GET  /api/session/qr/{id}         轮询扫码结果
POST /api/session/logout|refresh  退出 / 重新加载设备

GET  /api/overview                概览（统计 + 设备卡片 + 最近事件 + 规则执行记录）
GET  /api/devices                 设备卡片（?values=true 会顺带刷新一次读数）
GET  /api/devices/{did}?refresh=true   设备面板（控件模型）
POST /api/devices/{did}/properties     写属性（服务端按规格校验，非法值 400）
POST /api/devices/{did}/actions        执行动作

GET  /api/history/{did}?hours=&max=    趋势曲线（按属性分组，服务端降采样）
GET  /api/history/{did}/export?hours=   导出原始采样 CSV（UTF-8 带 BOM）

GET  /api/scenes                  场景列表
POST /api/scenes/{id}/run         执行场景（preferLocal=true 本地优先）

GET|POST /api/rules              规则列表 / 新建
PUT|DELETE /api/rules/{id}       更新 / 删除
POST /api/rules/{id}/toggle|run  启停 / 立即执行

GET  /api/events?limit=           最近事件
GET|PUT /api/notifications        通知配置与状态（回显地址时 query 被遮掉）
POST /api/notifications/test      发一条测试消息（绕过去重）
GET  /api/events/stream           SSE 实时事件
PUT  /api/customizations/{did}    别名、房间、收藏、隐藏
GET  /api/diagnostics             凭据、通道、网关证书、规格缓存自检
GET  /api/discover?seconds=4      局域网发现（UDP 握手 + mDNS）
```

**数据文件**：平台自己的配置落在凭据同目录（默认 `%APPDATA%\mihome`）：

| 文件 | 内容 |
| --- | --- |
| `platform.json` | 设备别名、房间、收藏、隐藏、排序 |
| `rules.json` | 自动化规则与最近执行结果 |
| `history/{did}.jsonl` | 设备数值历史，一行一次采样；按保留天数自动裁剪 |
| `notify.json` | 规则通知的 Webhook 配置（启用、地址、格式、最小间隔） |
| `access.json` | 访问令牌（只监听回环时不生成；Unix 上权限 600） |

**实时推送的前提**：中枢网关证书已签发（`mihome central cert`）时自动订阅网关本地通知；
云 MQTT 需要先执行一次 `mihome login --oauth`（令牌与 `auth.json` 共用）。两者都没有时平台照常可用，
只是事件流为空、状态需要手动刷新 —— 面板与开关仍然走云 API。

**访问令牌**：只监听 `127.0.0.1` / `localhost` / `::1` 时不要求令牌（本机浏览器每次输入没有意义）；
一旦 `--listen` 里出现 `0.0.0.0`、局域网 IP 或域名，就自动启用并要求令牌。令牌首次生成后写入
「数据目录/`access.json`」，下次启动复用；也可以用 `--token` 自己指定（此时不落盘），
`--no-auth` 则强制关闭（对外监听时会打印警告）。

- 浏览器登录后保存的是 **HMAC-SHA256(令牌)** 的 HttpOnly Cookie，而不是令牌本身；服务重启后
  仍然有效，因为派生是无状态的。想换绑就换令牌，旧 Cookie 立即失效。
- 手机/平板第一次访问不方便输令牌时，用控制台打印的 `http://<地址>:5080/?token=<令牌>` 打开一次，
  服务种完 Cookie 会 302 跳到不带令牌的地址（API 请求则直接用这次参数放行，方便下载 CSV）。
- 同一来源连续输错 5 次会锁定 60 秒（`429`），避免对着 401 页面蛮力猜。
- 静态资源与 `/api/auth/*` 不校验，因为前端要靠它们渲染令牌输入框；其余 `/api/*`（含 SSE 事件流）
  一律 401。

**仍然要提醒**：令牌只保护「谁能点开关」，不保护「数据本身」。凭据文件是明文 token，等同于米家账号
权限，别把数据目录共享出去；真要放到公网，仍然建议套一层反向代理 + TLS。

### 1.5 桌面端（WinUI 3）

`src/MiHome.Desktop` 是同一套核心库上的 **原生 Windows 界面**（C# + WinUI 3），
对标 [MiHome-Windows](https://github.com/huanyuejue/MiHome-Windows) 的 PySide6 版本，
把「窗口 + 托盘 + 挂件」那套 Python 实现换成了 .NET：界面逻辑仍是 MIoT-Spec 驱动，不针对型号写控件。

```bash
# 运行（需要 .NET 10+ 运行时与 Windows App Runtime 2.6）
dotnet run --project src/MiHome.Desktop

# 发布（框架依赖：目标机需装 .NET 10 桌面运行时 + Windows App Runtime 2.6）
dotnet publish src/MiHome.Desktop -c Release -o out/desktop
```

> **不要**用 `-p:WindowsAppSDKSelfContained=true` 出「绿色包」：只装 dotnet SDK 的机器上
> 缺 VS 的 MRT/PRI 工具链（`EnableCoreMrtTooling` 只能关掉），产物拿不到本应用的 `resources.pri`，
> 启动会在 `Microsoft.UI.Xaml.dll` 里以 `0xC000027B` 崩掉。发绿色包需要装了 Visual Studio
> （含 UWP 构建任务）的机器来打。

**页面与功能**

| 区域 | 内容 |
| --- | --- |
| **登录** | 米家 App 扫码；二维码用 QRCoder 算点阵后由 WinUI 直接画（不落图片、不反色，深色主题下照样能扫）。凭据与 `mihome` 命令行共用同一份 `auth.json` |
| **设备** | 按房间分组，卡片显示主数值（温湿度/功率）与在线状态，卡上开关直接可控；搜索、房间标签（可拖拽排序、可设启动默认）、环境概览胶囊（温湿度 / 开启数 / 耗材不足）、按间隔自动刷新 |
| **详情** | 标题旁可改本机设备名（不影响手机端，可一键恢复）；可挑「外显值」决定卡片上显示哪两项数值；面板按规格现画：`bool → 开关`、`value-range → 滑块`（松手才写云端）、`value-list → 下拉`、只读 → 数值；动作按钮带二次确认 |
| **场景** | 米家手动场景一键执行，标注「本地可执行」，执行结果显示在卡片上；可在设置里隐藏导航入口 |
| **系统托盘** | Win32 `Shell_NotifyIcon` + 隐藏顶层消息窗口；左键弹快捷控制面板、双击回主窗口、右键出菜单（主界面 / 快捷面板 / 显示或隐藏挂件 / 设置 / 退出）；关窗可收进托盘，Explorer 重启后自动恢复图标 |
| **桌面挂件** | 独立置顶窗口，显示自选设备与场景；可调内容不透明度、可收起为细条；设备清单在挂件内点「选择设备」维护 |
| **小爱语音** | 右下角悬浮按钮：选择账号里的音箱，发送自然语言指令（`execute-text-directive`）或朗读文本（`play-text`），可静默执行 |
| **设置** | 主题（跟随系统/浅色/深色）、强调色（预设 + 取色板）、界面缩放（50%–200%）、托盘与挂件、开机自启动（HKCU Run）、隐藏离线或无规格设备、场景入口开关、默认房间与房间排序、刷新间隔、局域网与云推送开关、定时开关规则、自定义名称管理、检查更新、退出登录、数据目录 |

**几个实现取舍**

- **复用 `MiHome.Core` 而不是抄一遍协议**：`DeviceHub` 只是把云客户端、`MiChannelRouter`、
  `MiotSpecClient`、`MijiaSceneService` 缝起来；读写仍然走「中枢网关 → 局域网 miIO → 云 HTTP」的降级链
- **规格驱动渲染**：详情页没有任何按型号的分支，控件类型由 `MiotFormat` / `ValueList` / `ValueRange` 决定，
  所以新设备接进来就有面板；没有公开规格的蓝牙设备退化成「只能改名 + 显示状态」
- **滑块不边拖边写**：拖动只更新本地数字，`PointerCaptureLost` 才发一次请求，
  否则一条滑块能打出几十个云端调用（也避免"拖到一半断网"留下一串中间态）
- **定时开关只在本机**：`ScheduleService` 每 20 秒比对一次规则，到点写属性；**只在应用运行时生效**，
  错过超过 3 分钟不补执行，只提示一次 —— 补执行会让人回家发现灯自己亮了
- **乐观更新 + 推送回写**：写成功先改本地值，收到云端/网关推送再覆盖一次，值一致所以不会跳；
  写失败则把控件拨回原状态并弹提示条

**与参考项目的对应与取舍**

| 功能 | 本实现 |
| --- | --- |
| 系统托盘 | `TrayIconService` 用 `Shell_NotifyIcon` + 一个隐藏的顶层窗口收消息；图标来自 `Assets/mihome.ico`（同时作为程序图标），缺失时退回系统默认应用图标；托盘初始化失败时关窗仍是退出，不会把窗口藏到找不回来的地方 |
| 桌面挂件 | `BoardWindow` 是独立置顶窗口，透明度和置顶直接改窗口属性；「不透明度」作用于内容层（不是分层透明窗口），效果是控件整体变淡 |
| 小爱语音 | 走音箱规格里的 `execute-text-directive` / `play-text`；找不到音箱或规格拉不下来时会明确报错，不静默失败 |
| 界面缩放 | `ScaleHost` 自定义面板按倍数重排子元素并同步 `RenderTransform`，滚动与命中区域一起缩放，不是把位图拉大 |
| 自定义强调色 | 覆盖 `AccentFillColor*` / `AccentButtonBackground` / `ToggleSwitchFillOn` 等主题画刷；「跟随系统」时移除覆盖 |
| 更新检测 | `UpdateService` 读 GitHub Releases `latest`，比对程序集版本；启动时静默检查，手动检查才把网络错误弹出来 |

**构建上的两个坑（都写进 csproj 了）**

- WinUI 3 的 PRI 生成/打包输出组依赖 **Visual Studio 的 UWP 构建任务**（`AppxPackage` 目录下的
  `Microsoft.Build.AppxPackage.dll`）。只装了 dotnet SDK 的机器上没有这些任务，会报 `MSB4062`；
  csproj 里会探测该 DLL 是否存在，不存在就设 `EnableCoreMrtTooling=false` —— XAML 仍编译成 `.xbf`
  松散文件随产物输出，非打包应用照常运行
- 桌面工程**不进 `MiHome.sln`**：`net10.0-windows` + XAML 编译器只存在于 Windows，
  进了 sln 会让 Linux 那条 CI 直接红。CI 里单独有一个 `desktop` 作业在 windows-latest 上构建它

**数据文件**（`%LOCALAPPDATA%\MiHome.NET\desktop`）：

| 文件 | 内容 |
| --- | --- |
| `settings.json` | 主题、强调色、界面缩放、托盘 / 挂件、场景入口、房间顺序与默认房间、过滤开关、刷新间隔、自定义设备名、卡片外显值、定时规则、上次房间、窗口尺寸 |
| `app.log` | 启动关键路径与未处理异常（超过 2 MB 滚一次到 `app.log.1`） |

> 界面相关的问题先看 `app.log`：桌面程序崩在 XAML/WinRT 里时控制台什么都留不下，
> 启动到哪一步、抛了什么异常，只有这个文件里有。

### 1.6 小米互联服务重写（WinUI 3）

桌面端左侧导航的「设备互联」分区，是把小米互联服务 HyperConnect 2.0.3.566（Electron 版）
里「设备互联」那一层用 **C# + WinUI 3** 重写出的原生实现（与设备控制共用同一个窗口、同一份设置与同一个数据目录）。协议与业务语义在
`src/MiHome.Interconnect`（`net10.0`、零第三方依赖、跨平台可构建）；逆向整理见
[`docs/hyperconnect/`](docs/hyperconnect/README.md)，模块映射表见
[`06-winui3-rewrite.md`](docs/hyperconnect/06-winui3-rewrite.md)，通讯格式与界面功能对照见
[`10-comm-and-ui-spec.md`](docs/hyperconnect/10-comm-and-ui-spec.md)。

> 同一套原生互联引擎还有另一副外壳：**小米电脑管家 6.0.0.39**（`.NET 8 WPF` + WebView2，
> 原生栈为 `MiSmartShare\`，互联协议是 **Thrift over 命名管道**）。两者的逐层差异（二进制、
> 协议、功能能力矩阵）见 [`docs/xiaomipcmanager/05-diff-vs-hyperconnect.md`](docs/xiaomipcmanager/05-diff-vs-hyperconnect.md)，
> 整体整理见 [`docs/xiaomipcmanager/`](docs/xiaomipcmanager/README.md)。它对本项目的主要价值是
> **保留了 HyperConnect 已裁掉的互联能力**（耳机/通话协作、NFC、分布式相机、平板协同、SMB 远程文件管理），
> 可作为 `MiHome.Interconnect` 后续扩展的方法名与语义参考。

```bash
# 直接运行（非打包 + 自带 Windows App SDK 运行时）
dotnet run --project src/MiHome.Desktop

# 发布绿色包
dotnet publish src/MiHome.Desktop -c Release -o out/desktop
```

| 页面 | 内容 |
| --- | --- |
| **首页** | 本机名 + 小米互传 / 妙享桌面两张卡片（纯跳转，无通讯） |
| **互联概览** | 设备面板：下拉切换（在线/能力位）、刷新、移除、扫码添加（二维码 + 等待/已扫/确认/成功状态）、设为常用、响铃查找；右侧三张能力卡片（小米互传 / 妙享桌面 / 屏幕扩展） |
| **设备互联** | 五个开关：优先局域网互联、互联节能模式、应用接续、跨设备低电量通知、自动连接汽车网络（只存本地，不下发原生） |
| **小米互传** | 接收范围、保存位置、目标设备、传输列表与进度（真实 `count/transfers` 形状：文件名/文件数/体积/失败原因）、**发送（文件选择器或窗口拖拽）**、取消传输、收件接受/拒绝/取消接收、到达与完成弹系统通知 |
| **妙享桌面** | 任务栏入口、自动隐藏标题栏、三个快捷键（`Alt+B/H/R` 可恢复默认）、打开/激活/断开、**投屏返回键**（`sendNavigationCommand`）、**投屏画面**（原生 `MiScreenShare.exe` 窗口嵌入页面，可切回独立窗口） |
| **屏幕镜像** | 独立 `MirrorViewModel`：只列可镜像平板，走 `padshare.coop.dropToPad(Clone)` 开始镜像、`castExit` 停止；控制栏位置（隐藏/左/右）、屏幕比例、音频输出同步给宿主，状态由 `padshare` 事件回写 |
| **屏幕扩展 / 键鼠共享 / 跨设备剪贴板** | 同一页三分区（电脑管家 Thrift 管道）：设备下拉、设备管理（高级 Expander：连接/断开/切换/响铃/停止响铃/置顶）、屏幕扩展（位置/开始/停止）、键鼠边缘快捷连接与接管确认、跨设备剪贴板开关/托盘图标/快捷键/事件流 |
| **设置** | 账号登录/退出/隐私授权、四个功能开关（互传/共享桌面/剪贴板/键鼠）、接收目录、外观（跟随系统/浅色/深色）、**系统通知（同步手机通知 / 测试通知）**；高级 Expander 收口数据来源（原生/Mock，两套）、原生宿主探测、投屏嵌入、环境自检、平台/私有网络/定位诊断、检查更新 |

> 投屏接收（Miracast）、耳机、通话协作、分布式相机、NFC、热点、应用接续、远程文件管理等电脑管家能力
> 只在 `SmartShareGateway` 保留协议实现，**当前不提供界面入口**；页面上有入口的项，
> 逐控件对应的通讯方法与载荷见 [`docs/hyperconnect/10-comm-and-ui-spec.md`](docs/hyperconnect/10-comm-and-ui-spec.md)。
> 平台 / 私有网络 / 定位授权三项诊断已接到设置页「高级设置」。
>
> **方法面覆盖（2026-11-02）**：电脑管家 261 个可调用 `smartshare.*` 方法中，仓库已登记 **248 个（95%）**；
> 剩余 13 个按约定不实现（`update.*` 5 条自更新、`system.*` 3 条系统工具、`onetrack.*` 3 条埋点、
> 2 条上游字面量粘连）。逐域明细与证据分级见
> [`docs/micontinuity/05-gap-vs-pcmanager.md`](docs/micontinuity/05-gap-vs-pcmanager.md) §5.10。

> **无 WebView**：上游两条产品线都是 Web 技术栈（HyperConnect = Electron，电脑管家 = WPF + WebView2），
> 本重写的界面**全部是 WinUI3 原生控件**——不引用 `Microsoft.Web.WebView2`、不内嵌浏览器、不走 JS 桥；
> 电脑管家侧只在协议层接入（`MiSmartShareHost.exe` 的 Thrift 命名管道），不搬运它的网页界面。

> **界面规范是 Fluent 2（Windows 11）**：外壳为 Mica 背景 + `NavigationView`（9 个功能项 + 设置页脚 +
> 连接状态页脚），颜色 / 字号 / 圆角全部走 `App.xaml` 的主题令牌（Light / Dark / HighContrast 三套，
> 跟随系统实时切换），不再写死深色皮肤；令牌表、页间映射与验证方式见
> [`docs/hyperconnect/11-fluent2-ui.md`](docs/hyperconnect/11-fluent2-ui.md)，与电脑管家的实现缺口复核见
> [`docs/micontinuity/05-gap-vs-pcmanager.md`](docs/micontinuity/05-gap-vs-pcmanager.md) §5.9。

**接的是真实原生宿主**：C# 侧扮演 Electron 主进程——起 JSON-RPC 服务端（`\\.\pipe\miclaw-interconnect-<md5>`）、
拉起 `MiPcContinuity.exe`（`--pipe` + `MICLAW_INTERCONNECT_SOCK` 环境变量）、等它握手成 `continuity-runtime`，
再**反向调用** `interconnect.*` 并把事件转发给 UI。宿主路径按「设置 → App Paths 注册表 → 电脑管家 InstallPath →
标准安装目录」三级回落自动探测（`NativeHostLocator`）。妙享桌面画面由原生 `MiScreenShare.exe` 渲染，
`libmirror.dll` 只有 C++ 修饰名导出，所以用 HWND 嵌入：轮询找到窗口 → `SetParent` 到 XAML 内容岛 →
按页面区域换算物理像素定位，页面离开时还原。细节见
[`08-native-host-and-mirror.md`](docs/hyperconnect/08-native-host-and-mirror.md)。

**电脑管家那句「连接」也接上了**：`MiSmartShareHost.exe` 是 Thrift 服务端（`xpm2_mi_smart_share_host_thrift_v1`），
外层 `InvokeJson(method, requestJson)`、内层 `{jsonrpc, method, params, id}`。`SmartShareGateway` 按反编译
`SmartShareService.cs` 的实测载荷封装了设备连接、平板协同、Miracast、耳机、通话、NFC、分布式相机、
剪贴板同步、应用接续、远程文件管理；「互联能力」页用原生控件驱动，宿主没在跑时先用
`mi_pc_ui_service_thrift` 的 `LaunchHosts` 拉起，仍连不上就回退进程内 `MockSmartShareHost`。

**没装原生服务也能跑**：契约层自带一个进程内 Mock 宿主（`MockInterconnectServer`），
走的是真实的 4 字节大端帧 + JSON-RPC 握手，挂着两条假设备（含扫码添加的完整状态流与十步传输进度）。
原生服务连不上时（`AllowMockFallback`，默认开）自动回退 Mock，所以界面可以完整点一遍。

**协议层的几个硬点**（细节见文档）：

- 管道 `\\.\pipe\miclaw-interconnect-<md5(用户名)>`；帧是 **4 字节大端长度 + UTF-8 JSON**，单帧上限 16 MiB
- 握手 `system.handshake`（协议版本 `1.0.0`）；保留 ID（`continuity-runtime` / `xiaoai-host`）已握手时，
  同名新连接回 `-32600 Reserved client ID in use`，其它同名 ID 踢旧连新
- 超时按方法查表：query 15s / command 30s / task 60s，未登记的方法一律按 command
- 文件互传：先拦空列表与非法文件名（`" * / : < > ? \ |`）；`deviceId` 必须规范成原生接受的
  **8 位小写十六进制**（`"10001"` → `"00010001"`）；设备忙返回 `FILE_TRANSFER_DEVICE_BUSY` 而不抛异常；
  `getFileTransferStatus` 的真实返回是 `{count, transfers[]}`（不是契约里的 `{running,status,progress}`）；
  接收确认的布尔字段叫 **`accept`**（传 `accepted` 会被原生拒）；进度事件要经过
  「发送代次 + 原生 taskId ↔ operationId」归一化才交给 UI。文件内容**不过 RPC**：只发路径，
  原生自己读盘传输（细节见 [`09-file-transfer.md`](docs/hyperconnect/09-file-transfer.md)）
- 设备历史：单文件、版本 2、每账号 20 台、4320 小时、按 `uniDid` 迁移身份、临时文件原子写

**和原程序的差异**（有意的）：

| 项 | 原实现 | 本重写 |
| --- | --- | --- |
| UI 通信 | React + Electron IPC（647 条通道） | WinUI 3 五页 + MVVM，VM 直接调契约层（没有 IPC 桥、没有 WebView） |
| 原生编解码 | `micontinuity_sdk.dll` / `libmirror.dll` | 不重写：互联走真实原生宿主（C# 作 RPC 服务端），投屏画面用 HWND 嵌入原生 `MiScreenShare.exe` 窗口 |
| 文件互传形状 | JS 按契约文档做归一化 | 按 `FileAdapter` 1.2.0.34 **实测形状**编解码（`count/transfers`、`accept`、`fileType`），旧形状仅作兼容读取 |
| Agent 平台 | `packages/engine*`（≈900 个模块） | 不做（端侧 AI Agent 与互联无关） |
| Mock | JS 版测试替身 | 进程内 JSON-RPC 宿主（复用同一套帧 / 握手 / 分发代码） |

> `MiHome.Desktop`（设备控制 + 设备互联）**不进 `MiHome.sln`**（WinUI 3 只能在 Windows 构建），
> CI 里单独有一个 `desktop` 作业；契约层 `MiHome.Interconnect` 在 sln 里，Linux 也能构建与跑测试。

---

## 2. 实现要点

**云请求加密链**

1. `nonce = base64(8 字节随机 + 大端分钟数)`
2. `signed_nonce = base64(sha256(base64_decode(ssecurity) ‖ base64_decode(nonce)))`
3. 明文参数签名 → `rc4_hash__`；随后用 `RC4(signed_nonce)`（丢弃前 1024 字节）加密每个参数
4. 对密文参数再签名 → `signature`，附带 `ssecurity`、`_nonce`
5. 响应若是 gzip 流则先解压（按魔数 `1F 8B` 判断）

**miIO 报文**

```
21 31 | length(2) | 00000000 | deviceId(4) | timestamp(4) | md5(16) | AES-128-CBC(payload)
                                        key = md5(token), iv = md5(key ‖ token)
```

时间戳取 `本地时间 - (握手时设备时间与本地时间之差)`，避免设备时钟漂移导致消息被拒。

**模板引擎**：数据表里出现 176 个不同的表达式模板，涉及
`{{ }}`、`{% set %}`、`int/default/round/string/max/from_json/regex_replace` 等过滤器、
三元链、`in`、切片（`ids[0:1]`、`'000'~value[-3:]`）、字典字面量、方法调用（`.split`/`.get`）。
求值遵循 Jinja 语义：真值判定、`//` 向下取整、banker's rounding、`repr()` 规则、任意精度整数。

还有一个容易踩的点：**整个模板只有单个表达式时必须返回原生对象**而不是字符串，
否则 `set_template` 返回的 `{"method": ..., "params": [...]}` 会退化成字符串。

**MCP Server**：手写 JSON-RPC 2.0（`initialize`/`tools/list`/`tools/call`/`ping`，换行分隔消息），
零外部依赖，`mihome mcp` 子命令直接复用同一份实现。工具内部的异常按 MCP 约定放进 `isError` 内容，
只有未知方法/未知工具才回协议错误。

**通道路由**

- `IDeviceChannel` 统一 `get/set/action` 调用面，`CanHandle(did)` 声明能服务哪些设备；
  `MiChannelRouter` 按 `ChannelKind` 的枚举值排序（中枢 MQTT → 局域网 miIO → 云 MQTT → 云 HTTP），
  与注册顺序无关，可用 `Pin(did, kind)` 强制某条通道
- 只有「这条通道走不通」才降级：`ChannelUnavailableException`、`MiioException{IsOffline}`、
  `SocketException`、`IOException`、超时；业务错误（属性不支持、参数非法）原样抛出，不掩盖真实原因
- 失败通道按设备进入冷却（默认 60s），冷却期内优先其它通道；全部冷却时仍按序重试，避免永久不可用
- 读写按 did 分组选路，结果按请求顺序返回；`GetAllAsync` 的批量语义保持不变

**设备发现**

- 广播握手：向 `255.255.255.255:54321` 与各网卡定向广播地址发送 32 字节 HELLO，
  响应头给出 deviceId 与设备时钟；已绑定账号的设备把 token 位置填 `ff`，token 必须从云端取
- mDNS：向 `224.0.0.251:5353` 查询 `_miio._udp.local`，解析 PTR/SRV/TXT/A（含 DNS 名称压缩指针），
  得到实例名、端口与型号
- 两者互补：握手拿 deviceId 与（未绑定设备的）token，mDNS 拿名称与型号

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

`src/MiHome.Core/Data/` 下 4 个 JSON 以嵌入资源打包，随程序集一起分发：

| 文件 | 内容 |
| --- | --- |
| `miio2miot_specs.json` | 241 个型号（102 个别名、53 个继承）、706 条属性映射 |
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

**523 个用例**，核心原则是用**逐字节固定的黄金向量**做比对，而不是「自己和自己对拍」：

- `CryptoTests`：`signed_nonce`、签名、5 个加密参数（含顺序）、RC4 密文、gzip 响应解密
- `MiioProtocolTests`：完整报文字节 hex 比对，另含往返、越界、坏 token 用例
- `MiotSpecTests`：规格解析、`siid.piid` 查找、下划线别名、取值域/枚举/步长校验、重名消歧
- `CloudClientTests`：假的 HTTP 通道会**解密请求并重新校验两级签名**，再返回 RC4 加密响应，覆盖
  `prop/get`、错误码、家庭列表，以及「设备列表 → 规格加载 → 读属性 → 写属性 → 本地校验失败」全链路
- `TemplateEngineTests`：全部 176 个模板 × 14 组上下文（**2324 个断言**），
  逐条比对字符串输出与原生返回值（含 277 次预期异常的类型）
- `Miio2MiotTests`：别名解析、`extend_model` 合并、`onoff` 双向转换、`set_template` 生成 `{"method": ...}`、
  `set_callback` 回写 props、`ignore_result`、`miio_commands` 取值
- `DeviceCustomizeTests`：通配优先级（`*` → `*.light.*` → `yeelink.light.*`）、逗号列表拆分、翻译与枚举展开
- `McpServerTests`：`initialize`/`tools/list`/`tools/call` 往返、未知方法/未知工具、通知无响应、
  工具内部异常走 `isError` 内容、未登录时的报错文案
- `ChannelRouterTests`：优先级排序、局域网→云端降级、冷却期内跳过、冷却过期后重试、
  业务错误不降级、`Pin` 覆盖优先级、无通道可用的报错、多设备请求顺序、从设备信息读 localip/token
- `MiioDiscoveryTests`：mDNS 查询报文逐字节、握手响应解析（未绑定带 token / 已绑定为 `ff`）、
  mDNS 响应解析（压缩指针、TXT 型号、无 A 记录时的兜底解析）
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
- `WebPlatformTests`：规格→控件类型推导（开关/滑块/枚举/取色器/只读）、类别从 URN 或型号回退、
  面板服务分组与别名覆盖、规则比较运算符（含非数值不误判）、自定义配置落盘与空白别名归一化、
  演示规格可解析、命令行参数解析
- `HistoryTests`：JSONL 写入与按时间窗读取、坏行容错、等宽分桶降采样（点数不超上限、时间有序）、
  超出保留天数的裁剪与空文件清理、非有限值被丢弃、设备 id 文件名安全化（`a:b` 与 `a_b` 不撞名）、
  演示模式一次性补 6 小时曲线、曲线接口的标签/单位/排序、未登录与关闭采样两种降级、参数夹紧、
  原始行读取不降采样（超限保留最新）、CSV 的 BOM/中文表头/时间格式/缺值留空/文件名安全化
- `AccessTests`：监听地址回环识别（含 IPv6 与混合列表）、对外监听自动生成令牌并复用、
  显式 `--token` 覆盖且不落盘、`--no-auth` 关闭、损坏令牌文件降级、Cookie 由令牌派生且不含明文、
  错令牌/空令牌拒绝、登录失败 5 次锁定与到期恢复、成功登录清零、窗口外的失败不累计
- `NotificationTests`：企业微信/钉钉/自定义三种载荷结构、`errcode != 0` 判失败且不重试、
  5xx 重试一次 / 4xx 不重试、同内容最小间隔去重（测试消息可绕过）、未启用直接跳过、
  启用时地址必须 http(s)、越界参数夹紧、URL query 脱敏、配置落盘与损坏文件降级
- `InterconnectProtocolTests`：4 字节大端帧往返（长度头 / 16 MiB 上限 / 截断 / EOF）、现代与旧版
  `{kind,payload}` 信封解码、方法与超时映射、管道名 md5、错误码可重试判定
- `InterconnectHostingTests`：进度归一化（发送代次过期、原生 taskId 重映射到 operationId、热点 id 双向映射、
  `Percent` / `SizeText`）、设备历史（合并 / 单选 / 20 台裁剪 / 4320 小时过期 / `uniDid` 迁移 / 版本守卫）、
  **进程内 Mock 宿主端到端**（握手、设备列表、切换广播、扫码事件序列）、客户端本地规则（空列表 / 非法文件名 /
  设备忙时返回 `FILE_TRANSFER_DEVICE_BUSY` / 未登记方法透出 `-32601`）
- `FileTransferCodecTests`：deviceId 十六进制规范化 / 等价判定、真实 `{count,transfers}` 与旧形状解码、
  同设备忙判定、`taskId → operationId` 回退、`message → error`、`transferArrived` 的 `files` 三种形状、
  热点事件「确认占位 + 失败合成」两条规则、`respondToTransfer` 只发 `accept`、
  `refreshFileTransferDiscovery` 容忍 `-32601`、Mock 与原生形状对齐（34 个用例）
- `NativeHostTests`：原生宿主定位（显式配置 / App Paths / 电脑管家 InstallPath / 标准目录扫描 / 多版本取最高 /
  未找到返回 null / `MiScreenShare.exe` 同目录推导）、**真实链路反向调用**（C# 作服务端 + `InMemoryTransport`
  模拟 `continuity-runtime` 客户端，类型化客户端拿到 `getPlatformStatus` 结果）、服务端 `Hello` / `Ping`、
  事件双向转发、握手前调用与握手超时的 `NATIVE_HOST_NOT_READY`、投屏窗口选择（标题优先 / 面积兜底 /
  过滤隐藏与非法句柄 / 进程名带 `.exe`）
- `SmartShareGatewayTests`：电脑管家门面（设备列表三种信封/能力位四种形状、剪贴板 `enabled`、接续 `on`、
  平板协同 `projectStatus`、Miracast `selectWindow`、耳机三方法降噪映射与 `localId` 校验、通话载荷、
  NFC 无参、相机 facing 与选择载荷、电量两种返回形状、热点协同 `mode`）
- `SmartShareThriftTests`：`TBinaryProtocol` 最小实现（严格/旧式头、标量类型、未知字段跳过、
  4 MiB 上限、`ApplicationException` 解码、流末尾返回 null）
- `SmartShareContractTests`：宽松成功判定与失败形态、`result` 信封展开、错误码/错误文案提取、
  订阅通配表、超时表、回调管道名模板、回调 token 失配丢弃、宿主管道缺失时停在离线
- `SmartShareClientTests`：`InvokeJson` 字面量与结果透出、`code:0` 视为成功、宿主错误映射、
  静默超时、连接池串行复用、后端上线并注册回调、回调注册失败降级
- `JsonRpcClientLinkTests`：握手失败必须回滚连接状态（否则后续 `ConnectAsync` 会误判已连接）、
  未握手时调用返回 `NATIVE_HOST_NOT_READY`
- `InterconnectModelTests`：设备能力位展示文本（固定顺序、空态）与市场名优先

---

## 5. 持续集成与发布

两个工作流，构建与打包全部走 `build/build.cs`（与本地同一条命令），没有第三方构建 action；
各作业统一装 **.NET 10 SDK**——脚本是 file-based app，SDK 8 跑不了：

| 工作流 | 触发 | 做什么 |
| --- | --- | --- |
| `ci.yml` | push `main` / PR / 手动 | Ubuntu + Windows 双平台 `restore → build → test`；`node --check` 兜前端语法（前端没有构建链）；再跑一次**发布冒烟**：自包含单文件 CLI 必须能启动并自报版本，Web 发布目录里必须有 `wwwroot` |
| `release.yml` | push tag `v*` | 解析 tag → 先跑全量测试（红了不出包）→ 五个 RID 出自包含 CLI、Win/Linux 出自包含 Web → 归档 + nupkg + `SHA256SUMS.txt` → 创建 GitHub Release |

发布一个版本就是打 tag：

```bash
git tag v0.1.0
git push origin v0.1.0
```

- **tag 是版本的唯一真相**（`v1.2.3` 或 `v1.2.3-rc.1`）：构建时用 `--app-version` 注入（脚本转成 `-p:Version`），
  `Directory.Build.props` 里的值只作参考；版本号带 `-` 自动标成 prerelease。
- 产物命名：`mihome-<版本>-<rid>.tar.gz|.zip`（CLI，单文件自包含，解压即用）、
  `mihome-web-<版本>-<rid>.tar.gz|.zip`（Web，解开后 `./mihome-web --listen http://0.0.0.0:5080`）、
  `MiHome.Core.<版本>.nupkg` / `MiHome.Ble.<版本>.nupkg`，外加 `SHA256SUMS.txt`。
- 流水线会用 `mihome --version` 自检产物版本是否等于 tag，避免「发出去的包还是上个版本」。
- 想发布到 nuget.org：在仓库 Secrets 里加 `NUGET_API_KEY`；没配就只把 nupkg 附在 Release 上。
- 跨架构产物（linux-arm64 / osx-*）在 CI 上只能交叉编译、无法执行，因此只校验文件存在；
  原生架构（linux-x64 / win-x64）才真正跑一遍。

本地复现核心发布命令（不需要 Docker）：

```bash
dotnet publish src/MiHome.Cli -c Release -r linux-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o out/cli
dotnet publish src/MiHome.Web -c Release -r linux-x64 --self-contained true -o out/web
```

---

## 6. 设计取舍

| 项 | 说明 |
| --- | --- |
| 实体层 | 不提供 Entity/Coordinator 抽象。要做面板或自动化，直接消费 `MiotSpec` + `MijiaDevice` + `Miio2Miot` |
| 零第三方依赖 | `MiHome.Core` 只用 BCL。QR 图片渲染在 CLI 层用 QRCoder，不进核心库 |
| 历史存储 | 为一根曲线不引入 SQLite（多一个原生包、多一套迁移）：每设备一个 JSONL，纯追加写、进程被杀最多丢最后一行；查询时按时间窗降采样，前端拿到的点数固定 |
| 模板覆盖范围 | 只实现数据表实际用到的子集。未实现的过滤器会抛 `No filter named ...`，不会静默算错 |
| 位运算 | 数据表未使用 `&`/`\|`/`^`/`<<`（`\|` 只作过滤器），故未实现；自定义模板请改用函数形式 |
| 浮点步长校验 | 用 `(value-min)/step` 是否接近整数判断，避免 `0.5`、步长 `0.1` 这类合法值被误杀 |
| 错误响应 | 区分 `SendAsync`（返回原始响应，含 error）与 `SendForResultAsync`（抛 `MiioException`），便于定位问题 |
| 中枢网关密钥 | 官方用 Ed25519，.NET 无法加载该私钥（TLS 栈限制），改用 ECDSA P-256。宁可偏离算法也不引入 BouncyCastle 或自写 TLS；若网关不接受 P-256，本地通道会如实报错并降级到云 |
| 场景执行结果 | 不抛异常而返回 `Success`/`Channel`/`Message`：批量执行场景时不该被一个失败打断；只有「输入本身有歧义」（同名场景）才抛异常 |
| 场景本地判定 | 只比对 id，不解析场景内容。网关存的是 id 列表，云端存的是 id+名称，两边靠 id 对齐，避免复制一份场景编排逻辑 |
| MIPS 主题解析 | 不依赖主题前缀判断设备：载荷里总有 `did`，主题只在缺失时兜底。不同固件对 `master/` 广播主题的改写方式不一致，靠主题匹配很容易踩坑 |
| 通道抽象 | 只统一 `get/set/action`，不抽象「设备类型」。推送走独立的 `IDeviceEventSource`，云 MQTT 与中枢网关 MQTT 都已实现 |
| BLE 覆盖范围 | 广播链路（MiBeacon 全量解析 + v2–v5 解密）是 BLE 设备的主要数据来源，全量实现并用真实抓包做黄金向量；GATT 控制链路只实现 Mi Service 的身份读取与平台抽象（`IBleGattConnection`），标准认证（SDS）涉及 ECDH 协商未实现——没有认证的 GATT 读写会被固件拒绝，宁缺毋滥 |
| 本地通道失败缓存 | MCP 侧记住上次失败原因：没证书时立刻返回「未配置」，不让每个工具都白等一次连接超时；诊断类工具每次都重新实测，避免修好证书后仍被缓存挡住 |
| 设备列表变更 | `devListChange` 载荷是 did 列表而非完整设备表，收到后按 did 再查一次（带 `filter`）。「请求了但没返回」才判移除，网关忽略 filter 时不会误删 |
| 日志 | 用 `MiioClient.Log` 回调，库本身不依赖任何日志框架 |
| MCP 传输 | 只实现 stdio；HTTP/SSE 传输未实现 |
| 管理平台形态 | 本地 Web 控制台，不引入前端构建链（三份静态文件）与数据库：配置是 `platform.json`、规则是 `rules.json`，备份就等于复制目录 |
| 面板生成 | 只从 MIoT-Spec 推导控件，不内置任何型号面板；型号差异交给已有的 `device_customizes` 数据表，避免面板逻辑与型号耦合 |
| 平台鉴权 | 只监听回环时不设防（免掉本机每次输令牌），对外监听自动启用令牌；Cookie 存令牌的 HMAC 而非明文，无状态因而重启不失效。它持有的是米家账号凭据，公网仍建议加反向代理 |
| 自动化边界 | 只做「单触发 + 动作链」，不做条件树与设备影子。复杂编排仍留在米家 App，平台负责跨设备组合与本地优先执行 |

---

## 7. 许可证与致谢

本仓库以 **GPL-3.0** 发布，见 `LICENSE`。

> **为什么不是 MIT**：本库的云 API 层（`MiHome.Cloud`）与 MCP 工具定义衍生自 GPL-3.0 项目。
> 把代码翻译成另一种语言仍构成衍生作品，因此这部分不能改用 MIT。
> 若确实需要宽松许可，唯一合法路径是把 `Cloud/` 与 `MiHome.Mcp/` 依据协议事实做独立重写
> （不参照现有 GPL 实现），工作量约 1500 行，且需要能证明重写过程独立。

技术与数据来源：

- [al-one/hass-xiaomi-miot](https://github.com/al-one/hass-xiaomi-miot)（Apache-2.0）：MIoT-Spec 模型、
  miIO 协议、miio2miot 适配规则、型号定制与翻译数据
- [Do1e/mijia-api](https://github.com/Do1e/mijia-api)（GPL-3.0）：米家云 API、加密签名、设备门面与
  MCP 工具定义
- [AlexxIT/XiaomiGateway3](https://github.com/AlexxIT/XiaomiGateway3)：miIO 报文的原始实现
- [Squachen/micloud](https://github.com/Squachen/micloud)：云加密链的原始实现

仅供学习研究，请遵守米家服务条款；因使用本库产生的任何后果由使用者自行承担。
