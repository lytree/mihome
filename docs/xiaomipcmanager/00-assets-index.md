# 0. 反编译资产总索引（唯一入口）

本页是**查反编译资产的唯一入口**。`_re/` 下的产物变化快、目录层级深，本页只做"分层 + 分类 + 一句话用途 + 路径"，
逐文件细节不在这里重复，指到各自的清单文件（`00-index/*.csv`、`08-static/*.csv` 等）。

数据口径：**2026-11-03 实测**（`Get-ChildItem -Recurse` 计数与求和），不是引用旧文。
凡与旧文不一致处，以本页为准并在 §0.6 注明差额原因。

---

## 0.1 资产分层（一句话看懂 `_re/`）

`_re/` 根下当前有 `XiaomiPCManager/` 与 `HyperConnect/` 两个资产目录；`_re/HyperConnect/2.0.3.566/` 已于 2026-11-04 从 `E:\decompile` 复制重建，并从安装目录补入 `MiSmartShareDLL.dll` 完成全量反编译（现 **8,650 文件 / 1,056.32 MB**，见 §0.6）。

| 层 | 目录 | 文件数 | 体积 | 来源版本 | 一句话用途 | 与两条产品线的关系 |
| --- | --- | ---: | ---: | --- | --- | --- |
| **L0 原始快照** | [_re/XiaomiPCManager/6.0.0.39](../../_re/XiaomiPCManager/6.0.0.39) | 4,410 | 1,348.2 MB | PC 6.0.0.39 | 安装目录逐字节快照（程序、原生栈、驱动、前端、资源） | 互联主资产 + 大量系统工具（后者不实现） |
| **L1 托管反编译** | [_re/XiaomiPCManager/01-managed](../../_re/XiaomiPCManager/01-managed) | 4,647（4,537 `.cs` / 48 `.xaml`） | 62.7 MB | PC 6.0.0.39 | `ilspycmd` 反编译的 21 个工程 | 主程序 / 互联服务 / 剪贴板 / 商店插件 |
| **L2 原生字符串** | [_re/XiaomiPCManager/02-native](../../_re/XiaomiPCManager/02-native) | 29 | 80.9 MB | PC 6.0.0.39 | 28 个关键二进制的 ASCII+UTF-16LE 字符串 + 214 项原生清单 | 协议名、管道名、错误串的唯一取证源 |
| **L3 IDA 伪代码** | [_re/XiaomiPCManager/03-ida](../../_re/XiaomiPCManager/03-ida) | 78,263 | 447.1 MB | PC 6.0.0.39 | 71 个原生目标 × `.pseudo.c` + 函数级 `.c` | 原生实现细节（镜像/扩展屏/互传/设备发现） |
| **L4 差异对照** | [_re/XiaomiPCManager/04-diff](../../_re/XiaomiPCManager/04-diff) | 15 | 52.9 MB | PC 6.0.0.39 ↔ HC 2.0.3.566 | 文件级 diff、同名二进制矩阵、HC 侧索引与 9 份字符串 | PC↔HC 差异结论的底层数据 |
| **L5 静态抽取** | [_re/XiaomiPCManager/08-static](../../_re/XiaomiPCManager/08-static) | 22 | 0.2 MB | 派生 | V1/V2/V6/V7 的 CSV（参数覆盖、事件字段、路由、符号…） | 结论可复算的中间层 |
| **L6 动态观测** | [_re/XiaomiPCManager/08-dynamic](../../_re/XiaomiPCManager/08-dynamic) | 76 | 0.7 MB | 2026-11-01 本机 | 驱动/PnP/管道/服务三态快照、RPC 探针、V5 三目标结果 | V1/V2/V5 的运行时证据 |
| **L7 基础数据** | [_re/XiaomiPCManager/07-data](../../_re/XiaomiPCManager/07-data) | 8 | 0.1 MB | 派生 | 方法名全表、36 个域、`xpmcli` 命令、探针笔记 | 契约字典（写代码时先查这里） |
| **L7b 工具** | [_re/XiaomiPCManager/06-tools](../../_re/XiaomiPCManager/06-tools) | 22 | 0.1 MB | — | 21 个脚本（C#/PS/PY）+ `ida_targets.txt` | 全部结论的复算入口 |
| **L8 索引** | [_re/XiaomiPCManager/00-index](../../_re/XiaomiPCManager/00-index) | 6 | 1.3 MB | — | `files.csv` / `assemblies.csv` / 引用图 / 漂移记录 | 基线（改动前后 diff 用） |
| **合计** | `_re/XiaomiPCManager/` | **87,498** | **1,994.2 MB** | | | |

> `_re/` 被仓库根 `.gitignore` 忽略，**不入库**；换机器需按
> [_re 工作区 README §复现](../../_re/XiaomiPCManager/00-index/README.md) 重新生成。
> 本页链接指向本地路径，仓库内查看时若文件不存在，说明该机尚未落地 `_re/`。

### 本批资产只覆盖"设备互联"一条线

两条产品线里，这批反编译输入**只对应设备互联**。米家设备控制侧没有外部反编译资产
（其协议来自 MIoT-Spec 与本项目实现），因此下文的分类表只按互联能力展开。

---

## 0.2 L0 安装快照内部分类（`6.0.0.39/`）

| 子目录 | 文件数 | 体积 | 一句话用途 | 归类 |
| --- | ---: | ---: | --- | --- |
| `MiSmartShare/` | 917 | 385.1 MB | 互联原生栈：宿主、业务 DLL、媒体/加密/网络三方库、驱动包、互传资源 | **互联主资产** |
| `modules/` | 1,002 | 418.4 MB | `svrc/` 系统工具（清理/驱动管理/壁纸/ICC/OSD/字幕/更新/隐私） | **不实现**（见 AGENTS §1）；仅 `10-login-chain` 引用的登录模块算支撑 |
| `dist/` | 214 | 86.3 MB | WebView 前端构建产物（151 `.svg` / 56 `.png` / 3 `.ttf`，`.js` 仅 1 个） | 界面参考（大部分是运营页，不实现） |
| `res/` | 1,759 | 30.6 MB | 图标 / 图片 / 音效 | 资产（可参考，不搬） |
| `Plugins/` | 31 | 16.2 MB | `netfilter2.sys` 等网络过滤插件 | **不实现** |
| `ControlCenter/` | 305 | 7.8 MB | 本地 WPF 控制中心资源 | 界面参考 |
| `skin/` | 103 | 0.2 MB | 皮肤资源 | 界面参考 |
| `Tray/` | 3 | 0.4 MB | 托盘图标 / 资源 | 桌面体验参考 |
| `runtimes/` | 2 | 0.3 MB | .NET 运行时目录标记 | 支撑 |
| `en-US/` | 1 | 0.1 MB | 本地化资源 | 支撑 |
| `Assets/` | 2 | <0.1 MB | 根级资源 | 资产 |
| 根目录散文件 | 71 | — | `XiaomiPCManager.exe/.dll`、`xpmcli.exe`、第三方托管/原生依赖 | 主程序 |

`MiSmartShare/` 内部四分（合计 917 / 385.1 MB）：

| 子目录 | 文件数 | 一句话用途 |
| --- | ---: | --- |
| 根 | 152 | 互联运行时、`MiSmartShareHost.exe`、`MiScreenShare.exe`、`MiDropTransfer.dll`、三方库 |
| `Assets/` | 706 | 图标/音效/资源（几乎无代码） |
| `Drivers/` | 48 | 驱动包：虚拟显示（UMDF 2.25 + IddCx0102）、虚拟相机/音频/HID、VFS、Realtek BT/WLAN |
| `handoff/` | 11 | 接续子服务（`dist_handoff_srv.dll`、`handoff_svc.exe`） |

---

## 0.2.1 L1 关键程序集（全量 241 个见 `00-index/assemblies.csv`）

| 程序集 | 类型数 | TFM | 角色 | 与产品线 |
| --- | ---: | --- | --- | --- |
| `XiaomiPCManager.dll` | 1,896 | net8.0 | 主程序（WPF + 全部业务） | 互联界面 / 控制中心 |
| `MiSmartShare/MiSmartShareClrWrapper.dll` | 2,504 | net6.0 | C++/CLI 包装层（125 个 `*Wrapper.cs`） | 互联（桥接原生） |
| `XiaomiClipboard.dll` | 184 | net8.0 | 跨设备剪贴板独立窗口 | 互联（6 项之一） |
| `XiaomiPCManager2.WebViewContracts.dll` | 102 | net8.0 | WebView 契约 / 首页状态 / 隐私 gate | 界面（含大量运营页，不实现） |
| `MiSmartShare/SMBLibrary(.Win32).dll` | 619 | netstandard2.0 | 纯托管 SMB 服务端（`SambaServer.exe`） | **范围外（保留资产）** |
| `AppStoreHPlugs/CPlugs`、`AppShorePlugs`、`StorePlugs` | 159 / 58 / 16 | net4.8 | 应用商店插件 | **不实现** |
| `MiMigrateCSharp.dll` | 15 | net4.8 | 数据迁移 | 不实现 |
| `XiaomiPCManager2.Logging.dll` | 15 | net8.0 | 日志（`AppLog`） | 支撑 |

> 类型数来自 `assemblies.csv` 的 `typeDefs` 列（元数据计数），详细清单见 [04](04-modules-and-ui.md) §4.1。

---

## 0.3 六项互联能力 → 资产映射

> 口径：按 2026-11-04 收敛后的 **6 项**主线（小米互传、妙享桌面、设备互联、屏幕镜像、键鼠共享、跨设备剪切板）。
> **屏幕扩展整项移出实现范围**：加载 / 依赖 UMDF / IddCx 虚拟显示驱动存在引发电脑崩溃的风险，本项目不承担，暂不考虑；
> 技术事实是 HC 只有 `openNativePanel{panel:"padExtension"}` 未实现桩，真实落地要电脑管家装驱动。
> 其资产（`Drivers/Display/`、`VirtualDisplay`、显示设备扫描 CSV）仍留在 `_re/`，归入"范围外（保留资产）"，不设入口，见 §0.9。
> [AGENTS.md](../../AGENTS.md) §1「不属于两条产品线（不实现）」里列出的耳机 / 通话 / NFC / 相机 / SMB / 平板协同 / 应用接续 / 通知镜像，其资产同样保留、不设入口。

| 能力 | 托管层（L1） | 原生层（L0 / L2） | IDA 目标（L3） | 派生数据（L5/L6） | 证据强度 |
| --- | --- | --- | --- | --- | --- |
| 小米互传 | `XiaomiPCManager2.MiDrop.*` | `MiDropTransfer.dll`、`MiDropShellExt`、`dist_fs_svr_sdk` / `lyra_dist_file_srv` | `MiDropTransfer`、`MiDropShellExt`、`lyra_dist_file_srv`、`lyra_dist_file_sys`、`dist_fs_svr_sdk`、`dist_hw_srv` | `04-diff/binary-matrix-dedup.csv`、`09` §9.3.6 | A（源码+IDA） |
| 设备互联 | `XiaomiPCManager2.Services.SmartShare`（`SmartShareService.cs` 222 KB） | `MiSmartShareHost.exe`（Thrift 服务端）、`MiSmartShareDLL.dll`、`MiScanner`、`MiSharedAuth`、`micontinuity_sdk`、`micont_rtm`、`ConcurrentSession` | `MiSmartShareHost`、`MiSmartShareDevice`、`micont_rtm`、`micontinuity_sdk`、`ConcurrentSession`、`MiScanner`、`MiSharedAuth` | `07-data/*methods*`、`08-static/params-coverage.csv`、`08-dynamic/v5*` | A（`03`/`09`） |
| 屏幕镜像 | `XiaomiPCManager2.Services.Miracast` | `MiScreenShare.exe`、`libmirror.dll`、`MiPlayCastSDK/Service`、`MiStreamService`、`MiPCAudio` | `MiScreenShare`、`libmirror`、`MiPlayCastSDK`、`MiPlayCastService`、`MiStreamService`、`mistreamservice_exe`、`MiPCAudio`、`MiPlayPCAudioDll`、`MiDistributedAudio` | `08-static/sections.csv`（体积差归因）、`08-dynamic/v1-interactive` | A（IDA 全量） |
| ~~屏幕扩展~~（**2026-11-04 移出范围**，证据见下方补充说明） | `ControlCenter` 设备子页 + 原生面板 | `Drivers/Display/`（`.inf`/`.cat`/`VirtualDisplayDriver.dll`）、`MiSmartShareDLL.dll` 的 `openNativePanel` | `VirtualDisplay` | `08-static/v1-displaydev-scan.csv`、`08-dynamic/drivers-before.csv`、`pnp-display-*.csv` | A（`08` §8.2） |
| 跨设备剪贴板 | `XiaomiClipboard`（独立 exe，184 类型） | `XiaomiClipboard.exe` 字符串 | —（原生逻辑在 `MiSmartShareDLL` 内，未单独反编译） | `08-static/clipboard-subscriptions.csv` | A/B |
| 键鼠共享 | `XiaomiPCManager2.Services.*` 调用点 | `MiSmartShareDLL.dll` 符号、`Drivers/HID/` | **缺**（`03-ida` 无 `MiSmartShareDLL` 目标） | `08-static/mss-symbols.csv` | **B（待验证）** |
| 妙享桌面 | `Services.SmartShare` + `ApplicationSideActionService` | `handoff/`（`dist_handoff_srv.dll`） | `MiSmartShareHandoff`、`dist_handoff_sys_sdk`、`ApplicationSideAction` | `07-data` 方法表 | **B/C（PC 侧证据薄，多为 HC 新增）** |

补充说明：

- **键鼠共享**没有独立原生镜像，`03-ida/MiSmartShareDLL` 缺失是当前最大的一处原生细节缺口（§0.9）；
  `padshare.share.*`（`share.start/exit/isRunning`、`get·setMonitorPosition`）**现在只服务键鼠共享**，不要当成扩展屏残留。
- **屏幕扩展**自 **2026-11-04 移出实现范围**：驱动层风险优先——加载 / 依赖 UMDF / IddCx 虚拟显示驱动存在引发电脑崩溃的风险，
  本项目不承担，暂不考虑；技术事实是 HC 只有 `openNativePanel{panel:"padExtension"}` 未实现桩。驱动归属已在
  [08](08-v1-v2-execution-report.md) §8.2.4 收敛为"电脑管家安装器建立"，本页只指路径，证据段保留。
- **妙享桌面**在 PC 6.0.0.39 侧只有 handoff/接续类符号；"共享桌面"是 HC 2.0.3.566 的新增能力（符号 0→109），
  HC 侧原始资料在 `E:\decompile\hyperconnect`（外部，见 §0.4）。

---

## 0.4 外部原始资料（不在仓库，不入库）

| 路径 | 文件数 | 体积 | 内容 | 状态 |
| --- | ---: | ---: | --- | --- |
| `E:\decompile\MiSmartShare` | 42,942 | 2.97 GB | PC 6.0.0.39 原生源码/头文件/构建产物（`03-ida` 的输入） | 实测存在 |
| `E:\decompile\HyperConnect-2.0.3.566` | 8,308 | 0.89 GB | HC 安装包解包 | 实测存在 |
| `E:\decompile\hyperconnect` | 8,348 | 0.13 GB | HC `app.asar` 解包 + JS | 实测存在 |
| `E:\decompile\IDA Professional` | 3,173 | 0.97 GB | IDA 安装 | 工具 |
| `E:\decompile\dnSpy` / `dump` / `dex` / `jd-cli` / `tools` / `shots` | 1,742 | 0.75 GB | 反编译工具与中间产物 | 辅助 |

> 这些目录是 `_re/` 的上游。仓库内的 [04-diff](../../_re/XiaomiPCManager/04-diff) 已把 HC 侧关键结论
> （文件哈希、同名矩阵、9 份字符串）**固化到仓库外的 `_re/`**，所以即使 `E:` 盘不在，差异结论仍可复算。

---

## 0.5 按问题查资产（查询路径）

| 你想查 | 先看 | 再看 |
| --- | --- | --- |
| 某个 `smartshare.*` 方法是否存在 / 参数长什么样 | [_re/.../07-data/pcmanager-smartshare-methods-clean.txt](../../_re/XiaomiPCManager/07-data/pcmanager-smartshare-methods-clean.txt) | [03](03-smartshare-rpc.md) §3.3/§3.8.1、[08-static/params-coverage.csv](../../_re/XiaomiPCManager/08-static/params-coverage.csv) |
| `xpmcli` 有哪些可执行命令 | [_re/.../07-data/xpmcli-commands.csv](../../_re/XiaomiPCManager/07-data/xpmcli-commands.csv) | [03](03-smartshare-rpc.md) §3.8.1 |
| 某原生函数怎么实现的 | [_re/.../03-ida](../../_re/XiaomiPCManager/03-ida) 对应目标目录的 `.pseudo.c` | [02](02-native-stack.md) §2.4–2.7 |
| 某字符串 / 管道名 / 错误串出自哪个二进制 | [_re/.../02-native/strings](../../_re/XiaomiPCManager/02-native/strings) | [03](03-smartshare-rpc.md) §3.1 |
| PC 与 HC 同一个文件是否一致 | [_re/.../04-diff/files-diff.csv](../../_re/XiaomiPCManager/04-diff/files-diff.csv) | [05](05-diff-vs-hyperconnect.md) |
| 某能力在两端符号还有多少 | [_re/.../04-diff/binary-matrix-dedup.csv](../../_re/XiaomiPCManager/04-diff/binary-matrix-dedup.csv) | [02](02-native-stack.md) §2.5、[05](05-diff-vs-hyperconnect.md) §5.2 |
| 运行时证据（驱动/设备/管道） | [_re/.../08-dynamic](../../_re/XiaomiPCManager/08-dynamic) | [08](08-v1-v2-execution-report.md) §8.1–8.2 |
| 方法面 / 事件字段的抽取口径 | [09](09-v5-v6-v7-execution-report.md) §9.2–9.3 | `06-tools/coverage_scan.cs` |
| 当前契约缺口与重写完成度 | [07](07-verification-plan.md) §7.3 | [09](09-v5-v6-v7-execution-report.md) §9.4 |

---

## 0.6 三套文档对齐：有效 / 过时 / 重复

### 0.6.1 逐册结论

| 文档 | 篇数 | 状态 | 处理 |
| --- | ---: | --- | --- |
| [xiaomipcmanager](README.md) | 12 + 本页 | **现行（唯一入口）** | 本页接管资产索引；README 补入口行 |
| [micontinuity](../micontinuity/README.md) | 6 | **现行**（重写的目标/协议/架构/路线；`05` §5.10 为最新状态） | 保留，不动 |
| [hyperconnect](../hyperconnect/README.md) | 12 | **现行** | 2026-11-04 `_re/HyperConnect/2.0.3.566/` 已重建并补入 `MiSmartShareDLL.dll`（**8,650 文件 / 1,056.32 MB**）；`02-js` 与 IPC JSON 仍未重建，相关引用已补注 |
| [interconnect-protocol](../interconnect-protocol/README.md) | 8 + 1 CSV | **历史副本**（2026-10-31 口径：方法面 316、PC UI 记为 DuiLib） | 全册标注"历史"，入口让位本页 |
| [desktop-merge](../desktop-merge/README.md) | 1 | 现行（产品决策，非资产） | 保留 |
| [PROJECT-SUMMARY](../PROJECT-SUMMARY.md) | 1 | 现行但**路径/计数过时** | 修正 `_re` 树与文档数 |

### 0.6.2 重复副本（同一份信息的多个副本）

| # | 信息 | 副本 A（保留） | 副本 B（降级） | 判定 |
| --- | --- | --- | --- | --- |
| 1 | HC 的 JSON-RPC 契约 | [hyperconnect/03](../hyperconnect/03-interconnect-rpc.md) | [interconnect-protocol/01](../interconnect-protocol/01-hyperconnect-rpc.md) | B 是 10-31 的副本，数值同源 |
| 2 | PC `smartshare.*` 方法面 | [xiaomipcmanager/03](03-smartshare-rpc.md) §3.3 + `07-data/*.txt` | [interconnect-protocol/02](../interconnect-protocol/02-smartshare-native.md)、[02a](../interconnect-protocol/02a-smartshare-methods.md) | B 按 **316 口径**（含 31 事件 + 20 命名空间），现行 273 口径 |
| 3 | 资产盘点 | **本页** + [_re 工作区 README](../../_re/XiaomiPCManager/00-index/README.md) | [interconnect-protocol/00](../interconnect-protocol/00-artifact-inventory.md) | 旧册已自述"被取代"，本页再接管 |
| 4 | 能力矩阵 / 缺口状态 | [micontinuity/05](../micontinuity/05-gap-vs-pcmanager.md) §5.10 | [interconnect-protocol/03](../interconnect-protocol/03-feature-matrix.md)、[04](../interconnect-protocol/04-overlap-analysis.md)、[05](../interconnect-protocol/05-feature-checklist.md) | B 是 98 项规划工件，状态已被 §5.10 覆盖 |
| 5 | HC 产物命名/覆盖度 | [hyperconnect/00](../hyperconnect/00-re-index.md)（2026-11-04 已重建并核对） | [interconnect-protocol/00](../interconnect-protocol/00-artifact-inventory.md) §0.2 | 前者已可复核；后者仍是历史口径 |

> **不算重复**：[05](05-diff-vs-hyperconnect.md)（明细）与 [06](06-summary-report.md)（摘要）是同一结论的两层，
> 保留双层结构；[07](07-verification-plan.md) 与 [08](08-v1-v2-execution-report.md)/[09](09-v5-v6-v7-execution-report.md)
> 是"计划 → 执行记录"，同样保留。

### 0.6.3 已修正的口径不一致（本页实测）

| 项 | 旧表述 | 实测 | 依据 |
| --- | --- | ---: | --- |
| `_re/HyperConnect/` | 2026-11-03 曾不存在 | **2026-11-04 已重建并补入 `MiSmartShareDLL.dll`**：`2.0.3.566/` **8,650 文件 / 1,056.32 MB**（8,638 / 918.82 MB 为补入前） | 目录计数 |
| `03-bin/`（HyperConnect） | 24 个二进制 / 24 组 IDA 库 | **25 个二进制 / 66.92 MB；`ida-db` 25 组 / 200 文件 / 757.26 MB** | 目录计数（2026-11-04 补入 `MiSmartShareDLL.dll`） |
| `04-decompiled/`（HyperConnect） | 24 组 | **25 组 / 75 文件 / 94.23 MB**（`MiSmartShareDLL.c` 26 226 函数） | 目录计数 |
| `01-managed` 工程数 | 13 | **21**（15 业务 + 6 框架再发行） | 目录计数 |
| `02-native/strings` 文件数 | 15 | **28** | 目录计数 |
| `08-static` 文件数 | 19 | **22** | 目录计数 |
| `06-tools` 文件数 | 14 | **22**（21 脚本 + `ida_targets.txt`） | 目录计数 |
| `03-ida` | 未列入工作区索引；旧状态文档称"空" | **71 目标 / 78,263 文件 / 447.1 MB** | 目录计数 |
| `03-res/` | 存在 | **空目录**（本轮删除） | 目录计数 |
| `03-ida` 体积 | 602 MB（`interconnect-protocol/00`） | **447.1 MB**（同一 78,263 文件数） | 差额疑为已删的 `.i64`/临时文件，**待验证** |

---

## 0.7 归并与下架建议

1. **本页为唯一入口**：`docs/xiaomipcmanager/README.md`、`docs/hyperconnect/README.md`、
   `docs/interconnect-protocol/README.md`、`docs/PROJECT-SUMMARY.md` 都指向本页（已加链接）。
2. **`interconnect-protocol/` 整册降级为历史副本**：文件不删、结论不删，仅在册首加"历史口径"提示；
   其 8 篇不再作为查资产/查契约的入口。
3. **`hyperconnect/00-re-index.md` 保留**：`_re/HyperConnect/2.0.3.566/` 已于 2026-11-04 重建并逐子树核对，
   它的**产物命名规范**与**重建核对表**都是本仓 `_re` 布局的来源。
4. **`xiaomipcmanager/04-ida-reverse-engineering-status.md` 改名 `04a-`**：解决与 `04-modules-and-ui.md`
   的编号冲突；正文标注"历史状态：当时 IDA 未跑通，现已 71/71 产出"。
5. **不合并的文件**：`05`↔`06`（明细/摘要）、`07`↔`08`/`09`（计划/执行）、`micontinuity` 全册（设计输入）。
6. **`PROJECT-SUMMARY.md` 只做校正**（路径、目录计数），保留其项目总览定位。

---

## 0.8 校验与复算

```powershell
# 1) 复算本页的分层数字（_re 总量 / 各层文件数与体积）
Get-ChildItem _re/XiaomiPCManager -Directory | ForEach-Object {
  $f = Get-ChildItem $_.FullName -Recurse -File
  [pscustomobject]@{ Dir=$_.Name; Files=$f.Count; MB=[math]::Round(($f | Measure-Object Length -Sum).Sum/1MB,1) }
} | Sort-Object Dir

# 2) 复算安装快照分类
Get-ChildItem _re/XiaomiPCManager/6.0.0.39 -Directory | ForEach-Object {
  $f = Get-ChildItem $_.FullName -Recurse -File
  [pscustomobject]@{ Dir=$_.Name; Files=$f.Count; MB=[math]::Round(($f | Measure-Object Length -Sum).Sum/1MB,1) }
} | Sort-Object Dir

# 3) 确认 IDA 目标全部有产物（应为 71 / 0）
(Get-ChildItem _re/XiaomiPCManager/03-ida -Directory).Count
(Get-ChildItem _re/XiaomiPCManager/03-ida -Directory | Where-Object {
  (Get-ChildItem $_.FullName -File -Filter *.pseudo.c).Count -eq 0 }).Count

# 4) 确认外部上游是否在本机
Test-Path E:\decompile\MiSmartShare; Test-Path E:\decompile\hyperconnect
```

链接与表格校验结果见 §0.10。

---

## 0.9 仍未收口

| 项 | 现状 | 下一步 |
| --- | --- | --- |
| `MiSmartShareDLL.dll` 无 IDA 产物（PC `03-ida` 侧） | 71 个目标里缺它；键鼠共享、剪贴板原生逻辑靠符号（B 级）。**HC 侧已于 2026-11-04 补入并全量反编译**（26 226 函数，见 [../hyperconnect/02-native-binaries.md](../hyperconnect/02-native-binaries.md) §2.4），本行仅指 PC 6.0.0.39 的 `03-ida` | PC 侧如需逐函数对照，加 `ida_targets.txt` 目标重跑（`06-tools/ida_decompile_full.py`）；HC 侧不再缺 |
| 妙享桌面的 PC 侧实现 | 只有 handoff/接续符号，PC 与 HC 的能力边界未逐函数对齐 | 以 `MiSmartShareHandoff` 伪代码 + HC `SharedDesktop` 符号对照 |
| `03-ida` 体积差额 602 → 447.1 MB | 文件数一致、体积不一致 | 核对旧册统计时是否含 `.i64`；不影响结论 |
| 6 项 vs AGENTS 清单 | **已对齐（2026-11-04）**：AGENTS §1 与本节均收敛为 6 项（小米互传、妙享桌面、设备互联、屏幕镜像、键鼠共享、跨设备剪切板）；屏幕扩展移出范围 | 无；后续改动以 AGENTS.md 为准 |
| `_re/HyperConnect/` 曾缺失 | 12 篇 hyperconnect 文档的复现路径曾失效 | **2026-11-04 已从 `E:\decompile` 复制重建并从安装目录补入 `MiSmartShareDLL.dll`**（**8,650 文件 / 1,056.32 MB**）；`02-js` 与 IPC JSON 仍未重建，待验证 |

---

## 0.10 校验记录（2026-11-03）

- **相对链接**：扫描 `docs/**/*.md` 全部 `](path)` 链接（跳过 `http`/`mailto`/`file:`/`computer:`/纯锚点），
  逐条按所在目录解析为绝对路径并 `Test-Path`：**397 条，0 失效**。
- **表格列数**：逐表比对表头与每行的 `|` 数（跳过围栏代码块，`|` 不计入行内反引号）：
  **0 处列数不一致**。
- 复算命令（可重跑）：

```powershell
# 链接
Get-ChildItem docs -Recurse -File -Filter *.md | ForEach-Object {
  $f=$_; [regex]::Matches([IO.File]::ReadAllText($f),'\[[^\]]*\]\(([^)\s]+)') | ForEach-Object {
    $t=$_.Groups[1].Value; if($t -notmatch '^(https?:|mailto:|file:|computer:|#)'){ $p=($t -split '#')[0]
      if($p -and -not (Test-Path (Join-Path $f.DirectoryName $p))){ "BROKEN $($f.Name) -> $t" } } }
}
```

> 本次校验同时覆盖新增的 `00-assets-index.md` 与被改名/加注的 13 篇文档。
