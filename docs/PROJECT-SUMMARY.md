# MiHome.NET 项目资料汇总

> 生成时间：2026-11-02。本文件是对仓库现有资料的**只读汇总**（README、AGENTS.md、`docs/` 三套文档、源码结构），
> 不引入新结论；细节以各原始文档为准。

---

## 1. 项目定位

**MiHome.NET** = 米家设备的 .NET 10 客户端库 + 命令行 + MCP Server + WinUI 3 桌面端，
外加**小米互联服务（HyperConnect / 电脑管家）「设备互联」层的 C# 重写**。

按 `AGENTS.md`，仓库只有两条产品线，其余一律不实现：

| 产品线 | 范围 | 落地路径 |
| --- | --- | --- |
| **米家设备控制** | 扫码登录、设备目录与控制、场景、定时、耗材、推送、局域网/中枢网关、BLE、CLI/MCP/桌面端形态、托盘/挂件/小爱语音 | `MiHome.Core` → CLI / MCP / Desktop |
| **设备互联** | 设备列表、扫码添加、小米互传、妙享桌面/屏幕镜像/扩展、键鼠共享、跨设备剪贴板、接续、通知镜像、耳机/通话/NFC/相机/SMB（协议层） | `MiHome.Interconnect`（契约）→ `MiHome.Desktop` 的互联分区（界面） |

明确不做：电脑管家系统工具（清理/驱动/壁纸…）、`onetrack` 埋点、`xpmcli` 服务端工具、
miclaw Agent 平台（≈900 个 TS 模块）、原生编解码重写（H.264/私有传输一律经原生宿主）。

许可证：**GPL-3.0**（Cloud 层与 MCP 衍生自 GPL 项目，不可改 MIT）。

---

## 2. 仓库结构总览

```
MiHome/
├─ AGENTS.md                 仓库级 AI 约定（产品线判定、硬约束、构建测试规则）
├─ README.md                 项目主文档（功能、用法、实现要点、测试、CI、设计取舍）
├─ MiHome.sln                进 sln：Core / Cli / Ble / Mcp / Interconnect / Tests
├─ Directory.Build.props     版本参考（真实版本以 tag 为准）
├─ docs/                     三套逆向/设计文档（见 §3）
├─ src/                      6 个项目（见 §4）
├─ tests/MiHome.Tests        xUnit，550 个用例
├─ tools/MiHomeDataGen.cs    数据表生成脚本（.NET 10 file-based app，不进 sln）
├─ .github/workflows         ci.yml / release.yml
└─ _re/                      本地逆向工作区（gitignore，不入库）
   ├─ HyperConnect/          asar 解包、1665 个 TS 模块还原、IDA 反编译、IPC 提取（7 个产物目录 + 工具）
   └─ XiaomiPCManager/       文件/程序集清单、ilspycmd 反编译、原生字符串、差异 CSV、动态探针
```

不进 sln 的 Windows 专用工程：`MiHome.Desktop`（设备控制 + 设备互联合并后的单一应用；`net10.0-windows` + XAML 编译器仅 Windows，
进了 sln 会让 Linux CI 红；CI 里各设单独作业）。

---

## 3. 文档地图（docs/，共 28 篇 + 索引）

### 3.1 docs/hyperconnect/（12 篇）— HyperConnect 2.0.3.566 逆向 + WinUI3 重写

| 文档 | 主题 |
| --- | --- |
| README.md | 目录导览 + 结论速览 + 复现命令 |
| 00-re-index.md | `_re/HyperConnect/` 产物索引、14 个二进制覆盖度矩阵、证据分级 |
| 01-architecture.md | 进程/组件/技术栈、启动链路（Electron，主进程 1665 个 TS 模块） |
| 02-native-binaries.md | 原生二进制清单（micont_service → micont_rtm → micontinuity_sdk → MiSmartShareDLL…） |
| 03-interconnect-rpc.md | **互联 JSON-RPC 契约**：管道名、帧格式、握手、方法/事件/错误码/超时 |
| 04-ipc-surface.md | Electron IPC 命名空间（渲染层 ↔ 主进程） |
| 05-feature-map.md | 功能清单 → 页面/服务映射 + 明确不做范围 |
| 06-winui3-rewrite.md | WinUI3 重写方案、模块映射表（四阶段已全部完成） |
| 07-comm-channels.md | **通讯通道总览**：8 条通道逐条端点/帧/认证/降级（见 §5.2） |
| 08-native-host-and-mirror.md | 原生宿主接入（C# 作 RPC 服务端拉起 MiPcContinuity.exe）、MiScreenShare.exe HWND 嵌入 |
| 09-file-transfer.md | 文件互传真实编解码（FileAdapter 1.2.0.34 实测形状、deviceId 规范化、accept 字段） |
| 10-comm-and-ui-spec.md | 通讯 × 界面规范：三条在用通道、逐页逐控件方法与载荷矩阵 |
| 11-fluent2-ui.md | Fluent 2 界面适配：主题令牌、Mica + NavigationView 外壳 |
| generated/ipc-channels.md | 647 条 IPC 通道全量清单（脚本生成） |

### 3.2 docs/micontinuity/（6 篇）— 两家互联能力**合并设计**（MiContinuity，只设计不含实现）

| 文档 | 主题 |
| --- | --- |
| README.md | 合并可行性结论：两套协议语义同构（`{id,method,params}` 三件套），差异在外层编码/会话/命名/并发 |
| 01-features.md | 合并能力矩阵、统一设备模型、能力分级（核心/扩展/PC 独有/HC 独有） |
| 02-protocol.md | 双后端架构、统一 `continuity.*` 方法面、事件/错误归一化、Thrift 最小编解码 |
| 03-architecture.md | WinUI 3 + XAML/MVVM 分层、双后端会话、HWND 嵌入适配 |
| 04-roadmap.md | 里程碑、测试策略、风险与未决项 |
| 05-gap-vs-pcmanager.md | 实现缺口核对：261 个 `smartshare.*` 中已登记 248（95%），逐域明细与证据分级 |

能力互补结论（符号级证据）：HC 独有 SharedDesktop(0→109)/RecentApps(0→50)；PC 独有（HC 编译期裁掉）
耳机(462→0)、通话(71→0)、NFC(41→0)、分布式相机(40→0)、Miracast 接收(409→4)、平板协同(210→12)、SMB(7→0)。

### 3.3 docs/xiaomipcmanager/（10 篇）— 电脑管家 6.0.0.39 逆向 + 与 HC 差异对照

| 文档 | 主题 |
| --- | --- |
| README.md | 采集信息、产物索引（`_re/XiaomiPCManager/`）、结论速览、复现命令、A/B/C 证据分级 |
| 01-architecture.md | 进程/组件/技术栈（.NET 8 WPF + WebView2 React）、命名管道拓扑 |
| 02-native-stack.md | `MiSmartShare\` 原生栈清单与 HC 同名对照（micont_rtm 5.1.231.10 vs 6.0.456.10） |
| 03-smartshare-rpc.md | **Thrift over 命名管道契约**：`smartshare.*` 273 方法 / 36 域、回调与事件 |
| 04-modules-and-ui.md | 托管程序集、WPF/WinUI/Web 三层 UI、svrc 服务模块、独立子进程 |
| 05-diff-vs-hyperconnect.md | 两端差异总表：二进制、协议、能力矩阵、产品形态 |
| 06-summary-report.md | 本轮总结：方法/证据分级、四层差异分类、未决项 |
| 07-verification-plan.md | 7 条未决项验证计划、运行期证据账（R-1～R-21） |
| 08-v1-v2-execution-report.md | V1/V2 执行报告：驱动来源收敛（电脑管家是扩展屏唯一实现方）、`mi_pc_iot_thrift` 判孤儿端点 |
| 09-v5-v6-v7-execution-report.md | V5/V6/V7 收口：入站方法面 26/27 一致、params 覆盖 177/273、xpmcli 21 条命令 |

核心结论：两者是**同一原生引擎上的两套产品外壳**（源码根目录不同、同族独立构建）；
文件级几乎零共享（同路径同内容 0 个）；HC 专做互传+共享桌面+接续+剪贴板+网络协同，裁掉了外设/媒体协作域。

---

## 4. 架构与实现资料

### 4.1 分层架构

```
┌─────────────────────── 前端形态（消费同一套核心库）───────────────────────┐
│ MiHome.Cli（命令行）  MiHome.Mcp（MCP Server，16 工具）                    │
│ MiHome.Desktop（WinUI 3：设备控制 + 设备互联双分区）                        │
└────────────┬──────────────────────────────────────────┬──────────────────┘
             │                                            │
   ┌─────────▼────────── MiHome.Core（零第三方依赖，仅 BCL）──────────┐      │
   │ Channels/   通道路由：中枢MQTT → 局域网miIO → 云MQTT → 云HTTP，   │      │
   │             失败降级 + 60s 冷却 + Pin 固定；事件源独立接口        │      │
   │ Cloud/      米家云：加密签名链、二维码登录、Token 续期、OAuth、MQTT5 │      │
   │ Spec/       MIoT-Spec：模型、解析、磁盘缓存、多语言                │      │
   │ Devices/    设备门面：属性读写校验、miio2miot、型号定制            │      │
   │ Central/    中枢网关：MIPS 帧、RPC、mDNS、mTLS 证书（ECDSA P-256） │      │
   │ Local/      局域网 miIO：UDP 报文、AES-128-CBC、分片、发现         │      │
   │ Scenes/     场景：云端目录 + 本地动作组，本地优先/云端回退          │      │
   │ Diagnostics/自检：证书 → 发现 → 实连 → 设备列表                    │      │
   │ Templating/ Jinja 子集引擎（176 模板 × 14 上下文）                 │      │
   │ Data/       4 个数据表（嵌入资源，见 §6）                          │      │
   └──────────────────────────────────────────────────────────────────┘      │
                                                                             │
   ┌──────────────────────────────────────────────────────────────────────────▼──┐
   │ MiHome.Interconnect（互联契约层，net10.0，零第三方依赖，进 sln，跨平台）          │
   │ Protocol/ 帧编解码   Rpc/ JSON-RPC 服务端+客户端+类型化客户端                    │
   │ Client/  互传编解码（DeviceIdCodec/FileTransferCodec）、进度归一化、设备历史     │
   │ Hosting/ 原生宿主定位三级回落（NativeHostLocator）与拉起（NativeInterconnectHost）│
   │ SmartShare/ 电脑管家 Thrift 门面（Gateway 按域分文件 + Mock）                    │
   │ Mock/ 进程内 Mock 宿主（MockInterconnectServer：真实帧+握手，无原生服务也能跑）  │
   │ Transport/ 管道传输                                                              │
   └──────────────────────────────────────────────────────────────────────────────┘
```

### 4.2 各项目实现要点

| 项目 | 关键实现 |
| --- | --- |
| **MiHome.Core** | 云加密链（nonce → signed_nonce → RC4 参数加密 → 双级签名）；miIO 报文（key=md5(token)，时钟差校正）；手写 MQTT 5 客户端；MIPS TLV 帧（4B 小端长 + 1B 类型）；模板引擎遵循 Jinja 语义 |
| **MiHome.Ble** | MiBeacon v2–v5 广播解析（v4/v5 平台 AesCcm、v2/v3 手工 CCM-CTR）；Mi Service GATT 客户端（身份读取 + `IBleGattConnection` 抽象；SDS 认证未实现） |
| **MiHome.Cli** | 单文件 `CommandLine.cs`：login/list/info/get/set/action/spec/local/discover/watch/central/scene/doctor/miio2miot/customize/translate/mcp |
| **MiHome.Mcp** | 手写 JSON-RPC 2.0 over stdio；16 个工具；本地优先可选；中枢失败原因缓存 |
| **MiHome.Desktop** | `DeviceHub` 缝合云客户端+路由+规格+场景；规格驱动渲染；趋势曲线（JSONL 采样 + 等宽分桶 + CSV 导出）；自动化规则（属性/定时触发 + 动作链 + Webhook）；托盘（Shell_NotifyIcon）、小爱语音（execute-text-directive/play-text）、本地定时（20s 比对、超 3 分钟不补）、更新检测（GitHub Releases） |
| **MiHome.Interconnect** | 4B 大端帧 + UTF-8 JSON（16 MiB 上限）；握手 `system.handshake` v1.0.0；超时按方法类查表（query 15s/command 30s/task 60s）；文件互传按 FileAdapter 实测形状（deviceId 8 位小写 hex、`count/transfers`、`accept`、taskId↔operationId 归一化）；设备历史（单文件 v2、20 台、4320h）；SmartShare Thrift 门面 |
| **MiHome.Desktop（互联分区）** | 6 个互联页（概览/设备互联/互联设备/文件互传/妙享桌面/屏幕镜像）+ 更多协同（扩展屏/键鼠/剪贴板）；Fluent 2 令牌；投屏 HWND 嵌入（MiScreenShare.exe → SetParent）；双后端会话（InterconnectSession + SmartShareSession）；设置页内嵌互联分区 |

### 4.3 测试（tests/MiHome.Tests，550 用例）

核心原则：**逐字节黄金向量**而非自证对拍。覆盖：Crypto / MiioProtocol / MiotSpec / CloudClient /
TemplateEngine（2324 断言）/ Miio2Miot / DeviceCustomize / McpServer / ChannelRouter / MiioDiscovery /
MqttProtocol / MiOAuth / CloudMqtt / MipsMessage / MipsRpc / MipsDiscovery / MipsCertificate /
MqttClientPublish / MijiaSceneService / CentralDiagnostics / CentralMqttChannel（进程内假网关端到端）/
MiBeacon（HA 真实抓包向量）/
Interconnect 协议与宿主 / FileTransferCodec / NativeHost / SmartShare 五件套。

### 4.4 CI / 发布

| 工作流 | 触发 | 内容 |
| --- | --- | --- |
| ci.yml | push main / PR / 手动 | Ubuntu+Windows 双平台 restore→build→test；发布冒烟（自包含 CLI 自报版本）；desktop 单独 Windows 作业（构建 + PublishDesktop 冒烟） |
| release.yml | push tag `v*` | 全量测试 → 5 个 RID 自包含 CLI + win-x64 桌面端（各自独立打包）→ 归档 + nupkg + SHA256SUMS → 同一个 GitHub Release；tag 是版本唯一真相 |

---

## 5. 通讯资料

### 5.1 米家侧（设备控制）

| 通道 | 端点/形式 | 要点 |
| --- | --- | --- |
| 米家云 HTTP | 区域主机名（如 `*.io.mi.com`） | 加密链见 §4.2；Token 用 passToken 静默续期 |
| OAuth 2.0 | `ha.api.io.mi.com/app/v2/ha/oauth/get_token` | `client_id=2882303761520251711`、回调 `homeassistant.local:8123`（小米登记，开发者无法注册）；令牌 70% 折减缓存于 auth.json |
| 云 MQTT | `{region}-ha.mqtt.io.mi.com:8883` | MQTT 5.0、TLS 严格校验；用户名=client_id、密码=access_token；每设备 3 条订阅（`properties_changed`/`event_occured`（原文少 r）/`state`）；QoS1 订阅、5s 重连补订阅 |
| 局域网 miIO | UDP `255.255.255.255:54321` / 设备直连 | 32B HELLO；已绑定设备 token 位为 `ff`；报文 21 31 头 + md5 + AES-128-CBC |
| mDNS 发现 | `224.0.0.251:5353` | `_miio._udp.local`（握手拿 id/token，mDNS 拿名称/型号，互补） |
| 中枢网关 MQTT | mDNS `_miot-central._tcp.local` 发现 | TXT `profile`（Base64 24B：did/group/角色/MQTT 位）；mTLS 客户端证书（云端 `get_central_crt` 签发，`Authorization: Bearer{token}` 无空格）；`_MipsMessage` TLV 帧；主题 `master/proxy/get|rpcReq|getDevList`、通知 `master/appMsg/notify/iot/{did}/...`；关联只靠帧内 ID |
| BLE | MiBeacon 广播 / Mi Service GATT | v2–v5 加密；GATT 只实现身份读取（SDS 认证未实现） |

### 5.2 互联侧（HyperConnect 逆向出的 8 条通道，docs/hyperconnect/07）

| # | 通道 | 端点 | 帧格式 |
| --- | --- | --- | --- |
| ① | Electron IPC | ipcMain/ipcRenderer | 647 条通道 / 139 命名空间（重写后不适用：VM 直调契约层） |
| ② | 互联 JSON-RPC | `\\.\pipe\miclaw-interconnect-<md5(用户名)>` | `[u32 大端长度][UTF-8 JSON]`，16 MiB 上限；握手 `system.handshake`，保留 ID `continuity-runtime`/`xiaoai-host` |
| ③ | MiService SSO 登录通知 | `\\.\pipe\B582BD8E-707D-4B6A-A7DF-15819DB2C13C`（固定 GUID） | 4B 全 0 头 + protobuf-lite varint（appId=44） |
| ④ | 单实例 argv 转交 | `127.0.0.1:<随机端口>`（端口文件 `windows-file-transfer-port.json`） | 首行 token（32B hex）+ 每行一个 JSON 数组 |
| ⑤ | continuity/mitalk A2A | 端点未定位（C 级） | miclaw Agent 间通道，本重写不覆盖 |
| ⑥ | 本机 HTTP | `127.0.0.1:0` 随机端口 | Internal API / DevDriver（仅开发构建） |
| ⑦ | 原生互联栈 | DLL 直连 | micont_service → micont_rtm → micontinuity_sdk → MiDropTransfer/libmirror/PPCS_API/Lyra（私有协议，经原生宿主复用，不重写） |
| ⑧ | URL 深链 | `miclaw://` / `hyperConnect://` | 单向入站；transfer/super-xiaoai/focus-window/notification-action/session 路由表 |

重写后**实际在用**的三条：② interconnect JSON-RPC（C# 作服务端，拉起 `MiPcContinuity.exe` 反向调用）、
电脑管家 Thrift 管道、进程内 Mock。③ MiService 登录通知已由 `MiServicePipeClient` +
`MiServiceAccountBridge` 接入（账号态单向通知系统侧）。

### 5.3 电脑管家侧（Thrift）

- `MiSmartShareHost.exe` 是 Thrift 服务端（`xpm2_mi_smart_share_host_thrift_v1`）；
  外层 `InvokeJson(method, requestJson)`、内层 `{jsonrpc, method, params, id}`
- 方法面 273 个 `smartshare.*` / 36 域；仓库已登记 248/261 可调用方法（95%）
- `MiHome.Interconnect/SmartShare/` 内含 `TBinaryProtocol` 最小实现（无 Thrift 库依赖）
- 拉起链：宿主没在跑时先用 `mi_pc_ui_service_thrift` 的 `LaunchHosts`，仍连不上回退 `MockSmartShareHost`

---

## 6. 服务依赖

### 6.1 外部网络服务

| 依赖 | 用途 | 备注 |
| --- | --- | --- |
| 米家云 API（区域主机名） | 登录/设备/场景/耗材/属性/动作/统计 | 服务条款风险自担 |
| 小米 OAuth 服务 | 云 MQTT 与中枢证书的授权 | client_id 为固定登记值 |
| `{region}-ha.mqtt.io.mi.com:8883` | 云推送 | TLS 系统根证书 |
| 中枢网关（局域网 mDNS） | 本地控制/推送 | 需云端签发的客户端证书 |
| GitHub Releases `latest` | Desktop/HyperConnect 更新检测 | 比对程序集版本 |

### 6.2 本机原生依赖（互联线）

| 依赖 | 角色 | 探测/回落 |
| --- | --- | --- |
| `MiPcContinuity.exe`（HyperConnect） | 互联原生宿主（握手成 `continuity-runtime`） | `NativeHostLocator` 三级回落：设置 → App Paths 注册表 → 电脑管家 InstallPath → 标准安装目录 |
| `MiSmartShareHost.exe`（电脑管家） | Thrift 服务端 | 随包 `smartshare/` → 电脑管家 `LaunchHosts` → `MockSmartShareHost` 兜底 |
| `MiScreenShare.exe` | 投屏画面渲染 | HWND 嵌入（libmirror.dll 只有 C++ 修饰名导出） |
| `micont_service`（Windows 服务） | 原生栈拉起 | 私有协议，不重写 |

### 6.3 运行时与构建依赖

| 依赖 | 谁需要 |
| --- | --- |
| .NET 10 | 全部类库与应用（Core 仅 BCL，零第三方包） |
| Windows App Runtime 2.6 | Desktop / HyperConnect（可自包含发布） |
| Visual Studio UWP 构建任务（AppxPackage） | Desktop PRI 生成；缺失时自动 `EnableCoreMrtTooling=false` 退化为松散 .xbf |
| QRCoder | 仅 CLI / Desktop 的二维码渲染，不进核心库 |
| .NET 10 SDK | 仅 `tools/MiHomeDataGen.cs`（file-based app，改数据表才需要） |
| Node.js + PowerShell + IDA 9.2 + ilspycmd | 仅 `_re/` 逆向工具链（不入库） |

### 6.4 数据文件

| 文件 | 位置 | 内容 |
| --- | --- | --- |
| `auth.json` | `%APPDATA%\mihome` | 凭据 + OAuth 扩展字段（明文 token，等同账号权限） |
| `settings.json` / `app.log` | `%LOCALAPPDATA%\MiHome.NET\desktop` | Desktop 设置与日志（2MB 滚动） |
| `miot-spec-cache/{urn}.json` | `%LOCALAPPDATA%\mihome` | 规格缓存（带 format/version 校验） |
| 设备历史 | 单文件 v2 | 每账号 20 台、4320 小时、按 `uniDid` 迁移 |
| `src/MiHome.Core/Data/*.json`（4 个） | 嵌入资源 | miio2miot_specs（241 型号/706 映射）、device_customizes（677）、translation_languages（9 语言/1793 词条）、custom_templates（16） |

### 6.5 MiSmartShare 随包文件（发布产物）

发布桌面端时，原生宿主 `MiSmartShareHost.exe`（Thrift 管道 `xpm2_mi_smart_share_host_thrift_v1`）
连同它的本地依赖会**直接复制**进产物的 `desktop/smartshare/`：装了小米电脑管家时用系统的，
没装时桌面端自己拉起随包宿主（`SmartShareHostLocator` → `SmartShareHostLauncher`），互联能力照样能跑。

| 项 | 内容 |
| --- | --- |
| 源目录 | `_re/XiaomiPCManager/6.0.0.39/MiSmartShare`（本地逆向资料，**不入库**）；可用 `-p:MiHomeSmartShareSourceDir=<目录>` 覆盖 |
| 清单 | `build/smartshare-assets.proj`（生成物，417 个文件、约 122 MB）：PE import 闭包 + `Assets/handoff`、`Assets/distfile`、`Assets/vtcamera` 等宿主要读的资源 |
| 生成 | `python tools/collect-smartshare-files.py --source _re/XiaomiPCManager/6.0.0.39/MiSmartShare --entry MiSmartShareHost.exe --entry MiSmartShareHandoff.exe --entry MiSmartShareDevice.exe --entry MiScreenShare.exe --asset Assets/handoff/ --asset Assets/distfile/ --asset Assets/vtcamera/ --asset Assets/midrop_logo.ico --asset Assets/LockScreenLogo.scale-200.png --format proj > build/smartshare-assets.proj` |
| 复制 | `src/MiHome.Desktop/MiHome.Desktop.csproj` 的 `_CopySmartShareRuntime` 目标（`AfterTargets="Publish"`）；`build/build.cs` 的 `PublishDesktop` 负责校验 |
| 不收 | `Assets/earphone/`（87 MB 设备图）、`Assets/font/`（23 MB）：宿主只按方法名引用耳机域，不读这两处图片 |
| 缺源目录时 | 整段跳过（产物不带 `smartshare/`），`build.cs` 打警告；桌面端回退到电脑管家或进程内服务 |
| 自检 | `dotnet run tools/smoke-smartshare-bundled.cs -- artifacts/publish/desktop`：定位 → 拉起 → 等管道 → 真调 `smartshare.debug.ping` 与设备列表 |

---

## 7. 硬约束（改动会踩到）

1. **无 WebView**：界面只用 WinUI 3 原生控件，不引 WebView2、不走 JS 桥；电脑管家只接协议层。
2. **`MiHome.Interconnect` 零第三方依赖**（仅 BCL）、跨平台可构建、进 sln；Desktop / HyperConnect 不进 sln。
3. **没有原生服务也能跑**：Mock 宿主（`AllowMockFallback` 默认开）保证界面可完整点通。
4. 构建测试：`dotnet build` / `dotnet test --filter`（只跑相关用例，全量需用户明确要求）；
   改协议/编解码要有逐字节黄金向量；改界面以编译通过 + VM 测试为准。
5. 数据表是一等资产：更新走 `tools/MiHomeDataGen.cs`，`verify` 可进 CI。
6. 官方中枢证书用 Ed25519，.NET TLS 无法加载 → 改 ECDSA P-256（宁可偏离算法不引 BouncyCastle）。

---

## 8. 快速索引

- 项目主文档 / 用法 / API：`README.md`
- 仓库约定 / 产品线判定：`AGENTS.md`
- 互联协议权威文档：`docs/hyperconnect/03-interconnect-rpc.md`（JSON-RPC 契约）、
  `docs/xiaomipcmanager/03-smartshare-rpc.md`（Thrift 契约）
- 通道全景：`docs/hyperconnect/07-comm-channels.md` + `10-comm-and-ui-spec.md`
- 合并设计（未实现）：`docs/micontinuity/`
- 逆向复现工具：`_re/HyperConnect/06-tools/`（split_bundle / extract_ipc / IDA 脚本）、
  `_re/XiaomiPCManager/06-tools/`（inventory / compare_files / strings）
