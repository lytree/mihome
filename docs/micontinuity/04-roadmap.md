# 4. 实施路线、验证与风险

> **2026-11-04 口径更新**：电脑管家 Thrift 栈已整栈移除，本文中依赖它的里程碑与验证项不再执行。

## 4.1 里程碑

| 里程碑 | 内容 | 完成判据 |
| --- | --- | --- |
| **M0：骨架迁移** | 新建 `MiHome.Continuity`，迁入 Mvvm/Services/Views 骨架，`InterconnectSession` 更名/升级为 `ContinuitySession`（内部仍是单 HC 后端），导航扩为 11 页（7 个空页占位） | 四个既有页面在新项目行为与 `MiHome.HyperConnect` 一致；`dotnet run` 可用；找不到宿主时保持未连接并显示原因（不回退 Mock） |
| **M1：SmartShare 后端** ✅ **已完成（2026-11-01）** | `SmartShare/Thrift/TBinaryCodec` + 管道 transport + 连接池 + `SmartShareBackend` + `SmartShareCallbackServer`（双回调管道、token 校验、3 次注册重试） | 单测：Thrift 编解码往返、4 MiB 上限、宽松成功判定、回调 token 失配丢弃（39 项全绿）；生产代码对真实 Thrift 宿主（`mi_pc_business_thrift`）实测往返成功（详见 §4.1.1） |
| **M2：统一网关** | `ContinuityGateway` + `CapabilityRegistry`（映射表生成）+ `EventNormalizer` + `HostOrchestrator` + `UnifiedDevice` 聚合 + 双协议 Mock（仅单元测试）+ `settings.backendPolicy` | 单测：路由决策（hc 优先/回落/pc only）、事件归一化与同名合并、设备去重（uniDid）、100ms 合帧；Mock 双后端端到端（仅测试）；CLI `continuity` 命令组冒烟 |
| **M3：P0/P1 页面接通** | 设备中心（聚合列表/置顶/电量）、互传、屏幕协同、账号设置、诊断页接 Gateway；应用接续、剪贴板、网络协同三新页落地 | 装有 HyperConnect 的真机全流程可用；装有电脑管家的真机至少设备/互传/桌面三域可用 |
| **M4：PC 独有能力页** | 外设协作（耳机/通话）、跨端媒体（相机/NFC）、远程文件（SMB/分布式文件）、Miracast 接收、平板协同、键鼠共享 | 各页在装有电脑管家的真机可用；无 PC 后端时灰显/折叠正确 |
| **M5：体验完善** | 托盘常驻（`Shell_NotifyIcon` + 消息窗口）、开机自启、单实例（命名互斥量）、MSIX 或绿色包 + `checkUpdate` 接入、通知镜像气泡 | 原 06 文档阶段五/六验收项顺延通过 |

依赖关系：M0→M1→M2→M3 串行；M4 各页相互独立可并行；M5 独立。

> **2026-11-03 口径收敛**：M3 的「应用接续」、M4 的「外设协作 / 跨端媒体 / 远程文件 / 平板协同」、
> M5 的「通知镜像气泡」随互联 **6 项**收敛取消；**2026-11-04 追加**：屏幕扩展（扩展屏 / 副屏）整项移出范围
> ——加载 / 依赖 UMDF / IddCx 虚拟显示驱动存在引发电脑崩溃的风险，本项目不承担，暂不考虑，
> 相关里程碑（含 V1 驱动来源跟踪）标注「已取消，仅留证据」。里程碑文本保留为历史规划（清单见
> [01-features.md](01-features.md) §1.1 **D**）。

### 4.1.1 M1 完成情况（2026-11-01）

交付：`src/MiHome.Interconnect/SmartShare/`（`Thrift/TBinaryCodec.cs`、`Thrift/ThriftTransport.cs`、
`SmartShareContract.cs`、`SmartShareRpcClient.cs`、`SmartShareCallbackServer.cs`、`SmartShareBackend.cs`、
`UiServiceLauncher.cs`、`Mock/MockSmartShareHost.cs`）；测试 `SmartShareThriftTests` /
`SmartShareContractTests` / `SmartShareClientTests`。详见
`_re/XiaomiPCManager/07-data/m1-smartshare-report.md`。要点：

- **验证**：`--filter FullyQualifiedName~SmartShare` 39 项全绿；HC 契约回归 94 项全绿；
  真实服务冒烟（`06-tools/smartshare_smoke.cs`，生产代码）对在线 `mi_pc_business_thrift`
  完成往返并正确解码（A 级）。
- **实现期修正**：回调 nonce 实为 16 位十六进制；`LaunchHosts` 实测为 oneway；
  `system.resume` 在 XiaomiHost 未实现；回调 `endpoint` 字段格式留 `UseBareEndpointName` 备用待 P-2。
- **转 M2/真机**：`smartshare.debug.ping` 直测与 P-2 回调绑定需完整版电脑管家；
  连接池并发压测与宿主重启重连语义待真机验证。

## 4.2 探针计划（写代码前先验证的假设）

| # | 假设 | 验证方式 | 失败时的设计回退 |
| --- | --- | --- | --- |
| P-1 | 自研 `TBinaryCodec` 能与真实 `MiSmartShareHost.exe` 通话 | 探针程序连 `xpm2_mi_smart_share_host_thrift_v1` 发 `smartshare.debug.ping`（500ms 轮询至超时） | 对照 Thrift 0.24 托管库抓包修正字段序；仍失败则引入 Apache.Thrift 包（放弃零依赖，仅限 SmartShare 子目录） |
| P-2 | 回调管道命名/注册参数与反编译一致 | 注册后等待 `OnJsonEvent` 推送（订阅 `smartshare.common.event.*`） | 降级为轮询模式（`midrop.task.progress.get` 500ms） |
| P-3 | `LaunchHosts` 拉起链可用（宿主未运行时） | 停服务 → `mi_pc_ui_service_thrift` 调 `LaunchHosts` → 等管道出现 | 提示用户手动启动电脑管家 |
| P-4 | 双宿主并存无互斥（HC 的 `MiPcContinuity` 与 PC 的 `MiSmartShareHost` 可同时在线） | 两服务同时运行，观察管道与事件流 | `backendPolicy` 支持「互斥模式」：检测到互斥时只启用用户指定后端 |
| P-5 | `smartshare.*` 各方法 `params` 形状（缺口：273 个方法大多数只有名字） | 按需对 P1/P2 页面涉及的方法做一轮探针实测（对齐 09 文档的 FileAdapter 方法） | 未实测方法标 `Experimental`，UI 隐藏或放诊断页 |

> 探针工具建议放 `_re/XiaomiPCManager/06-tools/`（与既有探针脚本同目录管理，不入库）。

### 4.2.1 P-1 / P-3 实测结果（2026-11-01，探针 `_re/XiaomiPCManager/06-tools/thrift_probe.cs`，证据 `_re/XiaomiPCManager/07-data/p1-thrift-probe.md`）

- **P-1 编解码假设：PASS（决定性）**。自研最小 TBinaryProtocol（严格版本头 + string 字段 + stop）
  对真实 Thrift 管道服务 `mi_pc_business_thrift`（XiaomiHost.exe，UiBusinessProcessor，与
  MiSmartShareHost 同 IDL 同栈）完成完整往返：`InvokeJson("probe.not_exists","{}")` →
  `Reply method='InvokeJson' seq=1 #0:str({"code":-1,"message":"dispatch failed","hr":2147500033})`
  （E_NOTIMPL=方法不存在，符合预期、无副作用）。请求被完整解析并进入分发，回复帧解码正确。
  **M1 可按此实现 `TBinaryCodec.cs`**；附带把 UiBusiness 错误信封 `{code,message,hr}` 证据升为 A 级实测。
- **P-3 拉起链：部分验证**。`UiService.LaunchHosts()` 被接受、连接未重置、**无回包**（实测符合
  `oneway` 语义——新增证据，原 03 文档未标注）；调用后未拉起新进程。
- **环境限制**：本机电脑管家 6.0.0.39 为精简安装（93 文件 vs 逆向 4410，无
  `MiSmartShareHost.exe`/`xpmcli.exe`/WPF 主程序），`xpm2_mi_smart_share_host_thrift_v1`
  无法在本机出现 → `smartshare.debug.ping` 直测与 P-2 回调验证推迟到装有完整版的机器，
  复测命令见探针文件头部注释。
- **管道 ACL**：普通用户权限即可连接（两次连接 5ms/0ms 成功）。

## 4.3 测试策略

- **单测（tests/MiHome.Tests，跨平台，进 sln）**：
  - Thrift 编解码：message begin/end 往返、string/i32 边界、4 MiB 上限、坏帧容错；
  - SmartShare 契约：宽松成功判定（`{ok:true}`/`{code:0}`/空对象）、错误码映射、事件前缀表展开；
  - Gateway：路由决策矩阵、事件归一化/同名合并/合帧、`UnifiedDevice` 去重与能力位并集、
    后端回落（Unsupported→PC、离线→保持未连接并显示原因，不回退 Mock）；
  - **现有 99 个 HC 用例语义不动**（回归线）。
- **Mock 端到端（仅单元测试）**：双协议 Mock 起双后端，验证聚合/路由/事件链；运行期不启用 Mock。
- **真机**：M1/M3/M4 各配一台装有对应原生服务的机器做验收；探针记录写回
  `_re/…/07-data/`，结论更新到对应文档。
- 单元测试执行口径：只跑与修改相关的过滤集（见 03-architecture §3.7 命令）。

## 4.4 风险与缓解

| 风险 | 等级 | 缓解 |
| --- | --- | --- |
| **PC 独有能力依赖驱动/子进程**（13 个 `.sys` + 14 `.inf`：虚拟显示/HID/VFS、Realtek BT/WLAN、`netfilter2`；`XiaomiClipboard.exe`、`SambaServer.exe`、`dokan2.dll`） | 高 | M4 各页启动前做 `checkEnv` 前置检查，缺驱动时给出「需安装电脑管家」引导；不随本客户端分发任何驱动；**依赖驱动的能力（虚拟显示 / VFS / HID / 相机，尤其屏幕扩展）存在电脑崩溃风险，暂不考虑** |
| HC 扩展屏/键鼠共享**无驱动**（HC 安装包 `.sys`/`.inf` 为 0，未决项 V1：可能云端下发或纯用户态） | 高 | **屏幕扩展已移出范围（2026-11-04，驱动层崩溃风险，暂不考虑）；`padshare.share.*` 现只服务键鼠共享**，键鼠只经 PC 后端提供（`backendPolicy` 自动路由）；V1 驱动来源跟踪转为历史证据 |
| `smartshare.*` params 覆盖率低（宿主 273 中仅少量有解析器，事件字段覆盖约 40%） | 中 | §4.2 P-5 按页探针；映射表标证据级别，未实测不进 P0/P1 |
| Thrift 自研编解码正确性（宿主 `TThreadedServer` 行为未知细节） | 中 | P-1 探针先行；失败回退到官方 Thrift 包 |
| 双宿主状态冲突（同一设备双写） | 中 | §2.6 设备级路由（写操作单后端）+ 只读聚合 |
| 版本漂移（HyperConnect / 电脑管家升级改协议） | 中 | 探测用 `manifest.json`（HC）/ 管道探测（PC）；诊断页显示宿主版本；契约层按域隔离，单域损坏不拖垮整体 |
| `mi_pc_iot_thrift` 宿主未定位（未决项 V2） | 低 | IoT 走 `MiHome.Core` 集成点（01-features §1.5），不经 smartshare 通道 |
| 法律/生态：非官方客户端调小米私有协议 | — | 仓库既有定位不变（逆向研究 + 自用重写）；不内置任何小米签名二进制，运行时按用户已安装的宿主探测 |

## 4.5 与既有未决项的衔接

[../xiaomipcmanager/07-verification-plan.md](../xiaomipcmanager/07-verification-plan.md) 的
V1–V7 中与本项目相关的：V1（HC 扩展屏驱动来源，**2026-11-04 已移出范围，结果仅作证据保留**）→ §4.4 已纳入；V2（IoT 宿主）→ 绕开；
V5（功能等价性）→ §4.3 真机验收；V6（params 覆盖度）→ §4.2 P-5；
V7（xpmcli 语法与事件字段）→ M1/M2 探针顺带覆盖。新结论按仓库惯例回写证据分级。
