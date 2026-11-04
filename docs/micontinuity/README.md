# MiContinuity：HyperConnect + 小米电脑管家 互联能力合并设计

> 本目录是**合并功能设计文档**：把小米互联服务（HyperConnect 2.0.3.566）与
> 小米电脑管家（XiaomiPCManager 6.0.0.39）的**互联功能与协议**合并为一个统一的
> .NET 桌面客户端，技术栈使用 **WinUI 3 + XAML**（延续现有 `MiHome.HyperConnect`
> 的 XAML 页面 + MVVM 模式，不引入新的 UI 范式）。
>
> 本文档只做设计，不含实现。所有事实性结论均标注逆向证据出处：
> [../hyperconnect/](../hyperconnect/README.md)（HC，JSON-RPC 契约，A 级源码证据）
> 与 [../xiaomipcmanager/](../xiaomipcmanager/README.md)（PC，Thrift 契约，A 级反编译证据）。

## 文档索引

| 文档 | 内容 |
| --- | --- |
| [01-features.md](01-features.md) | **功能设计**：合并能力矩阵、统一设备模型、页面与功能模块划分、能力分级（核心/扩展/PC 独有/HC 独有） |
| [02-protocol.md](02-protocol.md) | **协议合并设计**：双后端架构、统一 `continuity.*` 方法面、事件/结果/错误归一化、Thrift 最小编解码、宿主编排与能力路由 |
| [03-architecture.md](03-architecture.md) | **技术架构**：WinUI 3 + XAML/MVVM 分层设计、页面与 ViewModel 结构、双后端会话、HWND 嵌入适配、项目结构 |
| [04-roadmap.md](04-roadmap.md) | **实施路线**：里程碑划分、测试与验证策略、风险与未决项 |
| [05-gap-vs-pcmanager.md](05-gap-vs-pcmanager.md) | **实现缺口核对**：当前代码 vs 电脑管家 6.0.0.39 的逐域方法差（261 → 140，缺 121，P0-1～P0-4 已落地）、事件字段、产品级系统工具、UI 页数与补齐顺序 |

## 结论速览

1. **合并的可行性有硬证据**：两个产品的互联协议在语义层是**同一套路**——
   `{id, method, params}` 请求 / `{result|error}` 响应 / `{method, params}` 事件三件套完全一致
   （[../xiaomipcmanager/03-smartshare-rpc.md](../xiaomipcmanager/03-smartshare-rpc.md) §3.10，A/B 级）。
   差异只在**外层编码**（Thrift 二进制 vs 纯 JSON 帧）、**会话模型**（无握手 vs `system.handshake`）、
   **方法命名**（`smartshare.*` 273 个 vs `interconnect.*` 50 个）与**并发模型**（连接池 4×串行 vs 单管道多路复用）。
   → 合并的本质是：**在这两套传输之上建一个统一的能力门面（Gateway），把两份方法字典映射到同一套统一 API**。

2. **能力互补，不是简单并集**（符号级证据，[../xiaomipcmanager/05-diff-vs-hyperconnect.md](../xiaomipcmanager/05-diff-vs-hyperconnect.md) §5.4.3）：
   - **HC 独有/新增**：SharedDesktop（0→109）、RecentApps（0→50）、扫码配对新时序、热点中转确认事件；
   - **PC 独有（HC 编译期裁掉）**：耳机（462→0）、通话协作（71→0）、NFC 触碰（41→0）、
     分布式相机（40→0）、Miracast 接收（409→4）、平板协同（210→12）、SMB（7→0）；
   - **两边都有**：文件互传、共享桌面、接续、剪贴板、网络协同/热点、键鼠共享、账号、特性开关、更新、环境自检。
   → 统一客户端以 **HC 协议为主干**（更新、有握手与用户隔离），**PC 后端补足被裁掉的能力域**。

3. **技术栈**：UI **当前继续使用 WinUI 3 + XAML + MVVM**——直接扩展现有
   `MiHome.HyperConnect` 的页面/ViewModel/Services 模式（`Mvvm/` 自带
   `ObservableObject` / `RelayCommand` / `AsyncRelayCommand`），新增页面按同一套约定落，
   不引入新 UI 范式。
   > 备注：曾评估过 React 风格声明式框架（Microsoft.UI.Reactor / Reactor.Maui），
   > 但 nuget.org **不存在官方 `Microsoft.UI.Reactor` 包**（2026-11-01 检索），生态仅有
   > adospace 的 `Reactor.Maui` 4.0.19；引入需 vendored 维护成本，故**搁置**。
   > 若未来切换，UI 层已通过 ViewModel 与服务层隔离（见 [03-architecture.md](03-architecture.md) §3.4），
   > 只需替换 Views 层。协议/业务层沿用并扩展已完成四阶段重写的
   > `src/MiHome.Interconnect`（零第三方依赖，进 sln）。

4. **复用已有资产**：
   - `MiHome.Interconnect`：HC 契约、文件互传编解码（原生实测形状）、进度归一化、设备历史、
     原生宿主拉起、投屏窗口嵌入——全部保留，只**新增** SmartShare 后端与统一网关；
   - `MiHome.Core`：账号（OAuth/扫码）、IoT 设备（可选集成点，见 [01-features.md](01-features.md) §5）。

## 产品定义

| 项 | 值 |
| --- | --- |
| 工作名 | **MiContinuity**（代码名 `MiHome.Continuity`，最终命名由实现阶段定） |
| 定位 | 小米生态 PC 统一互联客户端：设备管理 + 文件互传 + 屏幕协同（妙享桌面/屏幕镜像）+ 键鼠共享 + 跨设备剪贴板（互联 **6 项**，2026-11-04 收敛；屏幕扩展因驱动层崩溃风险移出） |
| 目标用户 | 同时使用小米手机/平板/耳机/电视/车机 与 Windows PC 的用户；已安装 HyperConnect 或电脑管家其一 |
| 运行形态 | WinUI 3 unpackaged（`WindowsPackageType=None` + self-contained x64），桌面窗口 + 托盘常驻（后期） |
| 非目标 | ① 电脑管家**系统工具**（清理/驱动管理/壁纸/字幕/商店/OSD，与互联无关）；② miclaw Agent 平台（≈900 TS 模块，独立产品线）；③ 原生编解码层重写（H.264/自研传输，一律经原生宿主进程）；④ 互联 6 项之外的 9 项（平板协同、应用接续、通知镜像、跨设备低电量提醒、耳机与通话协作、NFC、分布式相机、SMB 远程文件管理，2026-11-03 收敛；**屏幕扩展，2026-11-04 移出：依赖 UMDF/IddCx 虚拟显示驱动，存在电脑崩溃风险，暂不考虑**） |

## 与现有重写成果的关系

```
已存在（docs/hyperconnect/06-winui3-rewrite.md，四阶段已完成）      本设计在其上扩展
──────────────────────────────────────────────                ─────────────────────────────────
MiHome.Interconnect  = HC JSON-RPC 契约 + 文件互传编解码 + 宿主   + SmartShare Thrift 后端
                       + Mock 宿主 + 进度归一化 + 设备历史          + 统一网关（能力路由/事件归一化）
MiHome.Desktop（互联分区）= XAML + MVVM 互联页 UI                  → 沿用 XAML/MVVM 范式扩展页面
                                                                     （新增 7 页吸收 PC 独有能力，
                                                                       Services 升级为双后端会话）
```

设计原则：**契约层只加不改**（HC 侧已验证的 99 个测试用例语义不动），UI 层延续既有 XAML + MVVM 范式。
