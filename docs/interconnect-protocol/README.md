# 互联协议与功能项汇总（HyperConnect 2.0.3.566 · MiSmartShare 6.0.0.39）

> **历史副本（2026-10-31 口径）**：本册不再作为现行契约 / 资产入口；现行入口见 [../xiaomipcmanager/00-assets-index.md](../xiaomipcmanager/00-assets-index.md)。


本目录汇总两套反编译资料的**协议面**与**功能面**，作为 `MiHome.Interconnect`（契约层）与
`MiHome.Desktop`（互联分区）的实现依据。

两套资料覆盖的是**同一条产品线的两代技术栈**：

| 代号 | 资料源 | 是什么 | 传输底座 |
| --- | --- | --- | --- |
| **HC** | `E:\decompile\HyperConnect-2.0.3.566` | 小米互联服务 Electron 应用（`miclaw`，2.0.3-566.production） | JSON-RPC 2.0 over 命名管道（自研帧） |
| **PC** | `E:\decompile\MiSmartShare` + `_re/XiaomiPCManager/6.0.0.39/MiSmartShare` | 电脑管家 6.0.0.39 的互联原生栈（`MiSmartShareHost` + 100 个 DLL） | Thrift over 命名管道 → 内层 JSON-RPC |

> **范围说明**：只记录「设备互联 + 米家设备控制」中的**互联**部分。HC 侧 asar 里另有
> miclaw Agent 平台（`packages/engine*`）、云相册、笔记、会议等模块，按 `AGENTS.md` §1
> 不属于本仓库产品线，本文档只在其影响互联行为时引用（如 IPC 通道总数），不展开。

## 目录

| 文档 | 内容 |
| --- | --- |
| [00-artifact-inventory.md](00-artifact-inventory.md) | **资料总目录**：5 个来源（A/A′/B/C/D，共 ~4.7 GB）的目录树与规模、原始二进制清单与版本、反编译源码统计（C 伪代码 1595 万行 / C# 464 K 行）、两栈同族模块版本矩阵、覆盖度与缺口、查阅速查表、复现工具链 |
| [01-hyperconnect-rpc.md](01-hyperconnect-rpc.md) | HC 栈：进程拓扑、三条通道（JSON-RPC / MiService Protobuf / Electron IPC）、50 个 RPC 方法、31 个事件、12 个错误码、命名管道与拉起链、深链与端点 |
| [02-smartshare-native.md](02-smartshare-native.md) | PC 栈：Thrift 宿主协议、316 条 `smartshare.*`、129 个原生导出能力面、84 个业务编译单元、31 个屏幕共享消息编译单元（28 个处理器）、Lyra/IDM/dist 底座 |
| [02a-smartshare-methods.md](02a-smartshare-methods.md) | 附录：`smartshare.*` 全量 316 条逐条清单（script 生成，265 方法 + 31 事件 + 20 命名空间） |
| [03-feature-matrix.md](03-feature-matrix.md) | 两栈功能项对照矩阵：按域列出「功能 → HC 方法/事件 → PC 方法/模块 → 证据级别 → 缺口」 |
| [04-overlap-analysis.md](04-overlap-analysis.md) | **重叠 / 特有判定**：98 个功能项逐项归属，重叠 35（等价 14 + 有差异 21）、HC 特有 17、PC 特有 43、不做 3；含方法级重叠率（HC 74% / PC 29%）与按域分布 |
| [05-feature-checklist.md](05-feature-checklist.md) | **实现清单主表**：98 项逐行编号（F01–F98），含归属、建议优先级（P0 32 / P1 22 / P2 41 / P3 3）、两侧证据；配套 [CSV](05-feature-checklist.csv) 可勾选 |

## 协议分层全景

```
┌──────────────────────────────────────────────────────────────────────────┐
│  界面层：HC = Electron 渲染层（React） / PC = 电脑管家 UI（DuiLib）        │
├──────────────────────────────────────────────────────────────────────────┤
│  应用层协议                                                               │
│   HC：interconnect.*  ·  JSON-RPC 2.0  ·  4B 大端长度 + UTF-8 JSON        │
│   PC：smartshare.*    ·  JSON-RPC 2.0（内层，装进 Thrift string）          │
├──────────────────────────────────────────────────────────────────────────┤
│  传输层                                                                   │
│   HC：\\.\pipe\miclaw-interconnect-<md5(user[:ssid])>   （JS 侧作服务端）   │
│   PC：\\.\pipe\xpm2_mi_smart_share_host_thrift_v1      （JS/UI 作客户端）   │
│   旁路：\\.\pipe\B582BD8E-707D-4B6A-A7DF-15819DB2C13C（MiService 登录态）   │
├──────────────────────────────────────────────────────────────────────────┤
│  原生业务层                                                               │
│   HC：MiPcContinuity.exe + MiSmartShareDLL.dll（与 PC 同源）               │
│   PC：MiSmartShareDLL.dll（129 导出）→ smart_share / midrop / miracast …  │
├──────────────────────────────────────────────────────────────────────────┤
│  分布式底座                                                               │
│   Lyra（RpcBinder/Channel/Service/Netbus）· IDM · dist_*（data/fs/handoff  │
│   /hw_srv）· midist（分布式相机/音频）· libmirror（Miracast）· duo_screen_http│
└──────────────────────────────────────────────────────────────────────────┘
```

**关键结论**：HC 与 PC 的**原生业务层是同族同构、但独立构建且版本不同**。
HC 安装包的 `native-interconnect/win32/` 放的就是这套 DLL + `MiPcContinuity.exe` 宿主，
但版本领先一个代次（`micont_rtm`/`micontinuity_sdk`/`micont_service`：HC **6.0.456.10** vs PC **5.1.231.10**），
且 `MiSmartShareDLL.dll` 大小差 34%（PC 8.32 MB / HC 5.47 MB）—— PC 版含平板共享、剪贴板、
耳机等 PC 独有业务。逐模块版本对照见 [00-artifact-inventory.md](00-artifact-inventory.md) §0.6。

两栈的差异主要在**上层封装**：HC 用一套干净的 JSON-RPC 契约（50 方法）收口，
PC 用 Thrift 壳包 JSON-RPC，把 316 条 `smartshare.*` 直接透出。

## 证据分级

沿用 [../hyperconnect/00-re-index.md](../hyperconnect/00-re-index.md) §0.7 的分级，全库统一：

| 级别 | 含义 | 本文档中的典型来源 |
| --- | --- | --- |
| **A** | 源码级：能在还原出的 JS 模块或明文协议常量里读到 | `packages/interconnect-contract/src/methods.ts` 的 `xe` 表、`protocol.ts` 的超时常量、`miservice-pipe.ts` 的管道名、`MiSmartShareHost` 的 `smartshare.*` 字面量 |
| **B** | 符号级：来自导出表、源文件路径、日志字符串，语义靠命名与上下文 | `MiSmartShareDLL.dll` 的 129 个导出、`source_paths_all.csv` 的模块路径、`strings.tsv` 的 `Cmd_*` |
| **C** | 推断：由体积、同域目录、导入表推断，无直接证据 | 各 DLL 之间的调用方向、部分模块职责 |

文档里**每个结论都标级别**。没标的一律是 C，不要当事实用。

## 资料清单与规模

| 资料 | 位置 | 规模 | 本文档用到的部分 |
| --- | --- | ---: | --- |
| HC asar 解包 | `E:\decompile\HyperConnect-2.0.3.566\asar` | `dist-electron/main.js` 7.1 MB + 渲染层 43 个 chunk（30 MB） | `main.js` 全量、`preload.cjs`、`index-*.js` |
| HC native | `.../bins`、`.../native-decompiled` | 26 个 dll/exe + 9 组 IDA 伪代码 | 仅作佐证，不作为主证据 |
| MSS 符号面 | `E:\decompile\MiSmartShare\inventory` | 100 个 DLL 的 `exports_all.csv`（14.9 MB）、`source_paths_all.csv`（228 行） | 导出表、源码路径 |
| MSS 伪代码 | `.../decompiled`、`.../decompiled2` | MiSmartShareDLL 36 616 函数、MiSSO 2 265、MiStreamService 1 349、QcBtWrapper 26、QcBt 79 | 抽样验证 |
| MSS 托管层 | `.../decompiled/managed/MiSmartShareClrWrapper` | 13 个 C++/CLI wrapper（≈220 KB 有效代码） | 能力域与 vtable 方法序 |
| Thrift 宿主 | `_re/XiaomiPCManager/03-ida/MiSmartShareHost` | 6.2 MB 伪代码 + 242 KB 字符串 | `smartshare.*` 全量、Thrift 方法 |

**只有 5 个二进制做了函数级反编译**（MiSmartShareDLL / MiSSO / MiStreamService / QcBtWrapper /
MiSmartShareHost），其余 95 个只有导出符号。这是本文档最大的证据边界，详见各册「缺口」节。

## 与既有文档的关系

| 既有文档 | 关系 |
| --- | --- |
| [../hyperconnect/](../hyperconnect/) | 基于**上一代** HC 资料的深度分析（IPC 全表 647 条、Thrift 讨论、WinUI3 重写边界）。本目录的 `01` 是同一份 asar 的**协议聚焦版**，行号与数值可直接对齐 |
| [../xiaomipcmanager/](../xiaomipcmanager/) | PC 管家整体逆向状态、`smartshare.*` RPC 分析、登录链。`02` 与其 §3 互补：那边偏「怎么连」，这边偏「有什么」 |
| [../micontinuity/](../micontinuity/) | 双后端网关的**设计**文档（统一 `continuity.*` 方法面、路由、事件归一化）。本目录提供该设计的**数据源** |
| [../micontinuity/02-protocol.md](../micontinuity/02-protocol.md) | 方法映射表的字典来源即本目录 `01` §4 与 `02` §3 |
