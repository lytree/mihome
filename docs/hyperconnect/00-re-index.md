# 0. 逆向资料索引（`_re/HyperConnect`）

本文件是逆向产物（asar 解包、JS 模块还原、IDA 反编译、IPC 提取）的**索引与质量报告**：
每个目录里是什么、怎么生成的、覆盖到什么程度、哪些地方还缺证据。

产物本身在仓库根目录 `_re/HyperConnect/`，该目录**不进版本库**（见 `.gitignore` 的 `_re/`），
所以这里记录的是"可复核的结论 + 复核方式"，而不是二进制与反编译文本本身。

## 0.1 目录

| 目录 | 内容 | 生成者 | 规模 |
| --- | --- | --- | --- |
| `00-index/` | （空）预留索引位；本索引改放在 `docs/hyperconnect/00-re-index.md` 以便进版本库 | — | 0 |
| `01-asar/` | `app.asar` 解包结果：`dist/`（React 渲染层）、`dist-electron/`（主进程 `main.js` 7.1 MB、`preload.cjs` 62 KB 及各 webview preload）、`package.json` | asar 解包 | 1 个 SPA + 8 个 preload |
| `02-js/` | 按 esbuild 模块注册表还原的源码树：`src-main/`（`_modules.json` 记录 1665 个模块）+ `src-renderer/index.js`（9 MB 单 chunk，未拆） | `06-tools/split_bundle.js` | 1665 模块 / 23 个包 |
| `03-bin/` | 从安装目录复制的 **14 个**与互联相关的二进制 + 同名 `.i64`（IDA 数据库） | `run_stage_a.ps1` / `run_stage_b.ps1` 的 `Copy-Item` | 68 MB（含 .i64 共 ~600 MB） |
| `04-decompiled/` | IDA 产物（`.c` / `.targeted.c` / `.info.json` / `.index.json` / `.targets.json` / `.strings.txt`）与批处理日志 | `idat.exe -A -c -S ida_dump.py` / `ida_targeted.py` | 14 组 |
| `05-protocol/` | （空）预留"原生协议分析"位；现有结论写在 `03-interconnect-rpc.md` 与 `07-comm-channels.md` | — | 0 |
| `06-tools/` | 提取脚本：`split_bundle.js`、`tree.js`、`extract_ipc.js`、`merge_ipc.js`、`ida_dump.py`、`ida_targeted.py`、`run_stage_a.ps1`、`run_stage_b.ps1` | 手写（Node / Python / PowerShell） | 8 个脚本 + 1 个重复目录 |
| `07-data/` | IPC 通道提取结果：`ipc-channels-asar.json`（647）、`-main.json`（296）、`-renderer.json`（47）、`-all.json`（合并去重 647 / 139 命名空间） | `extract_ipc.js` + `merge_ipc.js` | 4 个 JSON |

## 0.2 产物命名规范

| 后缀 | 由谁产生 | 内容 |
| --- | --- | --- |
| `<name>.info.json` | 两个 IDA 脚本都会写（字段不同） | `ida_dump`：`md5/sha256/proc/is_64bit/imagebase/entry/segments/imports/exports/function_count`；`ida_targeted`：`function_count/string_count/string_seeds/seed_funcs/decompiled`（**会覆盖前者**，定向阶段后只剩轻量字段） |
| `<name>.strings.txt` | 两个脚本 | `<含偏移地址16进制>\t<string>`，IDA 默认字符串类型（C 风格，**不含宽字符**） |
| `<name>.index.json` | `ida_dump` | 全量反编译函数索引 `[{name, ea, size, lines}]` |
| `<name>.targets.json` | `ida_targeted` | 定向清单 `[{name, ea, size, why, lines}]`，`why` 是种子来源（`str:...` / `exp:...` / `callee d1`） |
| `<name>.c` | `ida_dump` | Hex-Rays 全量伪代码，函数以 `//===== name @ EA size=...` 分隔 |
| `<name>.targeted.c` | `ida_targeted` | 定向伪代码（同上分隔头，多一个 `why=`） |
| `<name>.i64` | IDA | 数据库文件（可直接用 GUI 打开继续分析），体积大于二进制本身，勿提交 |
| `_log_<name>.txt` / `_tlog_<name>.txt` | `idat.exe -L` | IDA 控制台日志（插件告警、license、hexrays 初始化） |
| `_batch.log` / `_targeted.log` | 两个 ps1 | 每个目标的起止时间与耗时；`_batch.log` 里的 `MISSING` 行就是源文件缺失记录 |
| `_probe.txt` / `_log_smoke*.txt` | 手工 | 首次跑通 IDA 批处理时的排错记录 |

## 0.3 覆盖度矩阵（14 个二进制）

`函数`＝IDA 识别函数数，`字符串`＝`.strings.txt` 行数，`反编译`＝有伪代码的函数数，`协议`＝是否命中 JSON-RPC 契约字符串。

| 文件 | 大小 | 函数 | 字符串 | 反编译 | 方式 | 协议字符串 |
| --- | ---: | ---: | ---: | ---: | --- | --- |
| `MiSmartShareDLL.dll` | 5.7 MB | 26 222 | 8 463 | 391 | 定向（`depth=1, max=500`） | **有**（76 条 `interconnect.*` + `system.handshake` + `continuity-runtime` + `\\.\pipe\miclaw-interconnect-`） |
| `micont_rtm.dll` | 15.8 MB | 34 785 | 39 095 | 300 | 定向（`depth=0, max=300`，种子 `Rtm`） | 无 |
| `micontinuity_sdk.dll` | 6.35 MB | 13 140 | 28 058 | 0 | 定向（种子 `HCSDK`，**空结果**） | 无 |
| `MiScreenShare.exe` | 26.9 MB | 11 718 | 4 744 | 0 | 定向（种子 `SharedDesktop`，**空结果**） | 无 |
| `MiDropTransfer.dll` | 1.55 MB | 5 640 | — | 5 628 | 全量 | 无 |
| `libmirror.dll` | 1.1 MB | 3 576 | — | 3 569 | 全量 | 无 |
| `ConcurrentSession.dll` | 319 KB | 1 449 | — | 1 447 | 全量 | 无 |
| `MiPcContinuity.exe` | 206 KB | 922 | — | 921 | 全量 | 无 |
| `PPCS_API.dll` | 308 KB | 415 | — | 415 | 全量 | 无 |
| `platform-native-addon.node` | 246 KB | 1 003 | — | 999 | 全量 | 无 |
| `file-transfer-permission-addon.node` | 209 KB | 814 | — | 812 | 全量 | 无 |
| `datastorage-addon.node` | 148 KB | 533 | — | 530 | 全量 | 无 |
| `MiDropShellExt.dll` | 73 KB | 238 | — | 238 | 全量 | 无 |
| `micont_service.exe` | 47 KB | 193 | — | 193 | 全量 | 无 |

（`—` 表示该方法未写 `string_count` 字段；全量方式的字符串在 `.strings.txt` 里但没有计数。）

**关键结论（直接影响 `03-interconnect-rpc.md` 的定位）**

1. `MiSmartShareDLL.dll` 是**已抽取二进制中唯一**能实证 JSON-RPC 原生宿主的东西：
   管道前缀、`jsonrpc`、`system.handshake`、`continuity-runtime`，以及
   `continuity_rpc_host` 模块的源码路径（`rpc_host.cpp`、`EventBus.cpp`）与
   10 个 Adapter（`QrCode/Account/Device/File/Continuity/Interconnect/InterconnectNotifyBridge/
   SharedDesktop/SharedDesktopTaskScheduler/Settings`）的日志字符串。
   原生侧的 `interconnect.*` 服务端就是这一层。
2. `micont_rtm.dll`（15.8 MB，运行时）与 `micontinuity_sdk.dll`（编解码/发现/传输）里
   **一条 `interconnect.*` 字符串都没有**。它们的 `Rtm*` / `HCSDK` 导出属于更底层的
   会话/通道/编解码，不直接承载 miclaw 的 JSON-RPC 契约。
3. 定向反编译只对 `MiSmartShareDLL` / `micont_rtm` 有产出（391 / 300 个函数）；
   `micontinuity_sdk`（28 k 字符串）与 `MiScreenShare`（4.7 k 字符串）的种子正则**零命中**，
   留下的 `.targeted.c` 只有 84 / 81 字节的空壳 —— 不代表"没有逻辑"，只是"没找到入口"。

## 0.4 复现

前置条件：IDA Pro 9.2 已安装并在 GUI 里**接受过 license**（否则批处理直接报
`License not yet accepted, cannot run in batch mode`）；`idapyswitch` 未配置 Python 3 只会让
IDA 插件失效，不影响脚本本身（脚本用的是自带的 IDAPython）。

```powershell
$re = 'F:\Code\Dotnet\MiHome\_re\HyperConnect'

# 1) JavaScript：按模块注册表还原源码树（产出 02-js/src-main + _modules.json）
node "$re\06-tools\split_bundle.js" "$re\01-asar\dist-electron\main.js" "$re\02-js\src-main"
node "$re\06-tools\tree.js" "$re\02-js\src-main\packages" 3   # 只看目录结构

# 2) IPC 通道：asar（含 preload/main/renderer）-> 单个 JSON，再合并
node "$re\06-tools\extract_ipc.js" "$re\01-asar" "$re\07-data\ipc-channels-asar.json"
node "$re\06-tools\merge_ipc.js" "$re\07-data\ipc-channels-asar.json" `
    "$re\07-data\ipc-channels-main.json" "$re\07-data\ipc-channels-renderer.json" `
    "$re\07-data\ipc-channels-all.json"

# 3) 二进制：全量（A 阶段）+ 定向（B 阶段）
powershell -File "$re\06-tools\run_stage_a.ps1"   # 10 个目标，约 10 min，写 .c/.index.json
powershell -File "$re\06-tools\run_stage_b.ps1"   # 4 个目标，约 7 min，写 .targeted.c/.targets.json
```

环境变量（脚本内部已设默认）：`IDA_OUTDIR`（输出目录）、`IDA_DECOMPILE=1`、
`IDA_MAXFUNC`（0=全部）、`IDA_STRPAT`（定向种子正则）、`IDA_SEEDS`（导出名子串，逗号分隔）、
`IDA_DEPTH`（被调者展开层数）。

实测耗时（`_batch.log` / `_targeted.log`）：`MiDropTransfer` 309 s、`libmirror` 164 s、
`micont_rtm` 226 s、`MiSmartShareDLL` 132 s，其余每个 7–60 s。

## 0.5 已知缺口与噪声

| 缺口 | 影响 | 状态 |
| --- | --- | --- |
| 安装目录 `native-interconnect/win32` 共 **86 个** dll/exe/node（168.8 MB），只抽取 14 个 | 蓝牙/SSO/隐私/MTP/编解码等支撑组件无函数级分析 | 按"与互联相关"取舍，未抽取 |
| `DataStorage.dll` 在安装目录不存在（`_batch.log`：`MISSING native-interconnect\win32\DataStorage.dll`） | 无 | 存储能力实际由 `datastorage-addon.node` 提供 |
| `MiSmartShareDLL` 中**找不到** `interconnect.hello` / `login` / `logout` / `requestHotspot` / `ringDevice` / `transferHotspotConfirmRequired` 等名称（ASCII 与 UTF-16 双查） | 这些方法在原生侧的实现位置未定位 | 可能由"前缀 + 运行时拼接"生成，或在未抽取的二进制里 |
| `micontinuity_sdk` / `MiScreenShare` 定向反编译为空 | 投屏/编解码无伪代码 | 需要换种子（导出名/交叉引用）重跑 B 阶段 |
| `.strings.txt` 只含 C 风格字符串，无 UTF-16 宽字符 | 中文提示词、部分资源名缺失 | 需要 `idautils.Strings(strtypes=...)` 扩展脚本 |
| `06-tools/06-tools/` 是重复目录（旧版 `ida_dump.py` 5071 B + `.venv`） | 易误用旧脚本 | 建议删除，只保留 `06-tools/*.py` |
| `07-data/*.json` 的 `generatedFrom` / `sources.file` 是绝对路径 `F:\...` | 换机器后不可比 | 仅作溯源记录 |
| `02-js/src-main/src/` 只有 `src/main` 子树（61 个模块），其余在 `packages/` | 按路径找文件容易走错：契约在 `src-main/packages/interconnect-contract/src/*.js` | 已在 `03` / `04` 中写明真实路径 |
| 还原出的文件是 `.js`（esbuild 产物），首行注释保留原 `.ts` 模块路径 | 文档里写 `.ts` 会找不到文件 | 引用时以 `.js` 为准 |
| `dist-electron/main.js` 中 `packages/base/src/internal/ipc/endpoint.ts` 对应文件为空壳 | 端点构造逻辑在 bundle 内联（`main.js` 约 offset 58 121） | 已在 `03`/`07` 中给出内联证据 |

## 0.6 资料 ↔ 文档对应

| 文档 | 主要输入 |
| --- | --- |
| [01-architecture.md](01-architecture.md) | `01-asar/package.json`、`02-js/src-main/_modules.json`、`dist-electron/*.cjs` |
| [02-native-binaries.md](02-native-binaries.md) | `03-bin/*.strings.txt`、`04-decompiled/*.info.json`、安装目录清单 |
| [03-interconnect-rpc.md](03-interconnect-rpc.md) | `02-js/src-main/packages/{interconnect-contract,base,interconnect}/src/*.js`、`dist-electron/main.js` 内联的 endpoint 与消息归一化函数、`MiSmartShareDLL.dll.strings.txt` |
| [04-ipc-surface.md](04-ipc-surface.md) | `01-asar/dist-electron/{preload.cjs,main.js}`、`07-data/ipc-channels-all.json` |
| [05-feature-map.md](05-feature-map.md) | `03` / `04` 的汇总（无独立原始输入） |
| [06-winui3-rewrite.md](06-winui3-rewrite.md) | 全部资料 + `src/MiHome.Interconnect` |
| [07-comm-channels.md](07-comm-channels.md) | 各通道源码片段（IPC / JSON-RPC / MiService 管道 / 单实例 TCP / continuity / 本机 HTTP / 原生栈 / URL 深链 `miclaw://`·`hyperConnect://`） |
| [generated/ipc-channels.md](generated/ipc-channels.md) | `07-data/ipc-channels-all.json`（647 条） |

## 0.7 证据可信度分级

写文档时请按此分级标注，避免把推断写成事实：

| 级别 | 含义 | 可复核方式 |
| --- | --- | --- |
| **A｜源码级** | 在还原出的 JS/ts 模块里能读到实现 | 打开 `02-js/src-main/...` 对应 `.js`，行号可对上 |
| **B｜字符串级** | 只在原生二进制的字符串表里出现，语义靠命名与日志上下文推断 | `Select-String` / `rg` 对应 `.strings.txt` |
| **C｜推断** | 由体积、导入表、目录同域关系推断，无直接证据 | 需补充实验（运行期抓包/断点）才可升级 |

`03` / `04` / `07` 中出现的协议细节，除特别标注外均为 **A** 级；
`02` 中"判断职责"一列多为 **B/C** 级。
