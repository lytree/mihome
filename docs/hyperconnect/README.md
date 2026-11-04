# 小米互联服务（HyperConnect 2.0.3.566）逆向整理 + WinUI3 重写

本目录是对 `C:\Program Files\MI\HyperConnect\2.0.3.566` 的**静态逆向结果整理**，以及
在 `MiHome.sln` 基础上用 **C# / WinUI3** 重写落地时的架构决策记录。

逆向产物（asar 解包、JS 模块还原、IDA 反编译、IPC 通道提取）放在仓库根目录的
`_re/HyperConnect/2.0.3.566/`，本目录只保留**可读的结论**，不复制二进制与反编译文本。

> **2026-11-04 已重建**：`_re/HyperConnect/` 在 2026-11-03 曾从本机缺失，现已从
> `E:\decompile\hyperconnect`（8,348 文件 / 137.91 MB）与 `E:\decompile\HyperConnect-2.0.3.566`
> （8,308 文件 / 911.73 MB）**复制**重建到 `_re/HyperConnect/2.0.3.566/`，去重后实测
> **8,638 文件 / 918.82 MB**；同日又从安装目录**复制补入** `MiSmartShareDLL.dll`（5,739,608 B，
> SHA-256 一致）并完成 IDA 全量反编译（26 226 函数），现合计 **8,650 文件 / 1,056.32 MB**
> （逐子树核对见 [00-re-index.md](00-re-index.md) §0.4.1）。
> 旧版的 `02-js`（模块树）与 `07-data/ipc-channels-*.json` **本批次未重建**，相关引用已标「待验证」。
> 资产归属与统一入口见
> [`../xiaomipcmanager/00-assets-index.md`](../xiaomipcmanager/00-assets-index.md)。

> **同一原生引擎的另一副外壳**：小米电脑管家 6.0.0.39（`C:\Program Files\MI\XiaomiPCManager\6.0.0.39`）
> 用的是同一套 `micont_rtm.dll` / `micontinuity_sdk.dll` / `MiSmartShareDLL.dll`（更早的构建 `5.1.231.10`），
> 但互联协议是 **Apache Thrift over 命名管道**，方法面 273 个 `smartshare.*`（vs 本文的
> **76 条 `interconnect.*` 字符串 / 45 个方法·事件名**，2026-11-04 实测复核）。
> 逐层差异与「HyperConnect 裁掉了哪些互联能力」见
> [`../xiaomipcmanager/05-diff-vs-hyperconnect.md`](../xiaomipcmanager/05-diff-vs-hyperconnect.md)。

## 文档索引

| 文档 | 内容 |
| --- | --- |
| [00-re-index.md](00-re-index.md) | **反编译资料索引与质量报告**：`_re/HyperConnect/2.0.3.566/` 目录结构、重建核对表、产物命名、二进制覆盖度矩阵（旧批次 14 个口径 + 2026-11-04 批次差异）、复现命令、已知缺口、证据分级 |
| [01-architecture.md](01-architecture.md) | 进程/组件/技术栈、启动链路、主进程包的职责划分 |
| [02-native-binaries.md](02-native-binaries.md) | 原生二进制清单与职责、原生宿主启动与重启策略 |
| [03-interconnect-rpc.md](03-interconnect-rpc.md) | 互联服务 JSON-RPC 契约（管道名/帧格式/握手/方法/事件/错误码/超时） |
| [04-ipc-surface.md](04-ipc-surface.md) | Electron IPC 命名空间（渲染进程 ↔ 主进程） |
| [05-feature-map.md](05-feature-map.md) | 功能清单 → 页面/服务映射 |
| [06-winui3-rewrite.md](06-winui3-rewrite.md) | WinUI3 重写方案、模块映射表、已实现范围与后续阶段 |
| [07-comm-channels.md](07-comm-channels.md) | **通讯通道总览**：IPC / JSON-RPC 管道 / MiService SSO 管道 / 单实例 argv TCP / continuity A2A / 本机 HTTP / 原生栈 / URL 深链，逐条给端点、帧、认证、降级规则 |
| [08-native-host-and-mirror.md](08-native-host-and-mirror.md) | **原生宿主接入与画面投屏**：C# 作 RPC 服务端拉起 `MiPcContinuity.exe`、宿主定位三级回落、探针实测结果、`MiScreenShare.exe` 窗口嵌入与 airspace 限制 |
| [09-file-transfer.md](09-file-transfer.md) | **文件互传真实编解码**：`FileAdapter` 1.2.0.34 探针证据、真实请求/响应/事件形状、deviceId 十六进制规则、`accept` 字段、`fileType` 推断、未实现方法与已知缺口 |
| [10-comm-and-ui-spec.md](10-comm-and-ui-spec.md) | **通讯 × 界面功能格式规范**：三条在用通道（IPC 原版对照 / interconnect JSON-RPC / 电脑管家 Thrift）的帧与超时、逐页逐控件的方法与载荷矩阵、MiService 登录通知与 Mi Service GATT 两条同名通道、字段与降级约定 |
| [11-fluent2-ui.md](11-fluent2-ui.md) | **Fluent 2 界面适配**：主题令牌（Light/Dark/HighContrast）、Mica + `NavigationView` 外壳、字体层级与卡片规范、页间映射、构建与运行验证、后续可选项 |
| [generated/ipc-channels.md](generated/ipc-channels.md) | 647 条 IPC 通道全量清单（脚本生成） |

## 结论速览

- 目标程序是 **Electron 应用**（`hyperConnect.exe` 213 MB，`resources/app.asar` 94 MB），
  `main` 入口是 `dist-electron/quickLock.js`（快速锁屏窗口），主进程逻辑在 `dist-electron/main.js`。
- 产品不止"手机互联"：主进程有 **1665 个还原出的 TS 模块**（旧批次 `02-js` 统计，本批次未重建，待验证），其中
  - `packages/interconnect`（30 个模块）＝ 设备互联/文件互传/屏幕协同（**本次重写的核心**）；
  - `packages/engine*`（≈900 个模块）＝ 端侧 AI Agent（miclaw）运行时、工具、技能、MCP；
  - `packages/service`、`packages/infra*`、`packages/telemetry`、`packages/a2a-*` ＝ 会话、存储、遥测、设备间 A2A。
- 互联能力**真正的协议实现**分两层：**契约服务端**在 `MiSmartShareDLL.dll` 的 `continuity_rpc_host`
  （10 个 Adapter），底层会话/发现/传输在 `micont_rtm.dll` / `micontinuity_sdk.dll`（由 `micont_service.exe` 拉起）。
  Electron 只做两件事：① 用 **JSON-RPC over 命名管道** 驱动原生宿主；② 用 Electron IPC 暴露给 React 渲染层。
  通道全景见 [07-comm-channels.md](07-comm-channels.md)（含 MiService SSO 管道、单实例 TCP、URL 深链等 8 条通道）。
- 管道名：`\\.\pipe\miclaw-interconnect-<md5(用户名)>`；帧格式：**4 字节大端长度 + UTF-8 JSON**（上限 16 MiB）；
  协议版本 `1.0.0`，客户端标识 `continuity-runtime`（原生宿主）/ `miclaw-desktop-main`（主进程自连）。
- 重写策略：把"JSON-RPC 契约 + 互联业务语义"整体搬到 .NET（`MiHome.Interconnect`），
  UI 用 WinUI3（现已并入 `MiHome.Desktop` 的「设备互联」分区）；设备账号/云服务继续复用现有 `MiHome.Core`，
  原生编解码能力通过原生宿主进程接入（**阶段二已完成**：C# 作 JSON-RPC 服务端拉起 `MiPcContinuity.exe`；
  **阶段三已完成**：`MiScreenShare.exe` 窗口嵌入页面显示投屏画面；
  **阶段四已完成**：文件互传按 `FileAdapter` 实测形状真实编解码，见
  [08-native-host-and-mirror.md](08-native-host-and-mirror.md) 与
  [09-file-transfer.md](09-file-transfer.md)）。Mock 宿主仍保留，作为无原生服务时的演示/调试路径。

## 代码落地

重写成果在同一个仓库：

| 目录 | 内容 |
| --- | --- |
| `src/MiHome.Interconnect` | 契约层：帧编解码、JSON-RPC 服务端/客户端、类型化客户端、文件互传编解码（`DeviceIdCodec` / `FileTransferCodec`）、进度归一化、设备历史、原生宿主定位与接入（`NativeHostLocator` / `NativeInterconnectHost`）、投屏窗口选择、Mock 宿主（`net10.0` 零第三方依赖） |
| `src/MiHome.Desktop` | WinUI 3 单一应用：设备控制 + 设备互联分区（概览 / 设备互联 / 互联设备 / 互传 / 妙享桌面 / 屏幕镜像 / 更多协同）+ 系统通知 + 投屏画面宿主区（不进 `MiHome.sln`，只能在 Windows 构建；合并说明见 [../desktop-merge/README.md](../desktop-merge/README.md)） |
| `tests/MiHome.Tests/NativeHostTests.cs` 等 | `dotnet test --filter "FullyQualifiedName~FileTransfer\|FullyQualifiedName~Interconnect\|FullyQualifiedName~NativeHost"`（99 个用例） |

方案、模块映射表与后续阶段见 [06-winui3-rewrite.md](06-winui3-rewrite.md)。

## 复现方式

产物已按 `_re/HyperConnect/2.0.3.566/` 重建（2026-11-04，**8,650 文件 / 1,056.32 MB**，见
[00-re-index.md](00-re-index.md) §0.4.1；含补入的 `MiSmartShareDLL.dll` 与 `MiSmartShareDLL.c`）。
`06-tools/` 里本批次只有 `extract.js`、`inventory.js`、
`hex.js`、`strings.py`、`ida_batch.py`、`ida_decompile.py`、`run_ida_batch.sh`、`test_hdr.js`；
下列旧命令中的 `split_bundle.js`、`extract_ipc.js`、`merge_ipc.js`、`run_stage_a.ps1`、
`run_stage_b.ps1` **已不存在**，对应产物（`02-js`、`07-data` 的 IPC JSON）本批次也未重建，
这些命令仅作溯源参考：

```powershell
$RE = "f:\Code\Dotnet\MiHome\_re\HyperConnect\2.0.3.566"

# 1) 缺失脚本：bundle -> TS 模块树（1665 个模块 + _modules.json）
node "$RE\06-tools\split_bundle.js" "$RE\01-asar\dist-electron\main.js" "$RE\02-js\src-main"

# 2) 缺失脚本：IPC 通道（647 条 / 139 个命名空间）
node "$RE\06-tools\extract_ipc.js" "$RE\01-asar" "$RE\07-data\ipc-channels-asar.json"
node "$RE\06-tools\merge_ipc.js" "$RE\07-data\ipc-channels-asar.json" "$RE\07-data\ipc-channels-all.json"

# 3) 缺失脚本：IDA 反编译入口（本批次改为 ida_batch.py + run_ida_batch.sh）
pwsh "$RE\06-tools\run_stage_a.ps1"   # 10 个目标全量反编译
pwsh "$RE\06-tools\run_stage_b.ps1"   # 4 个目标定向种子反编译
```

> `generated/ipc-channels.md` 由旧批次 `07-data/ipc-channels-all.json` 渲染而来（本批次未重建）；
> `06-tools/06-tools/` 旧脚本副本在重建后已不存在（见 [00-re-index.md](00-re-index.md) §0.5）。
