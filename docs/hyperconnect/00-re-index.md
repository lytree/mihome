# 0. 逆向资料索引（`_re/HyperConnect`）

本文件是逆向产物（asar 解包、JS 模块还原、IDA 反编译、IPC 提取）的**索引与质量报告**：
每个目录里是什么、怎么生成的、覆盖到什么程度、哪些地方还缺证据。

产物本身在仓库根目录 `_re/HyperConnect/2.0.3.566/`，该目录**不进版本库**（见 `.gitignore` 的 `_re/`），
所以这里记录的是"可复核的结论 + 复核方式"，而不是二进制与反编译文本本身。

> **2026-11-04 重建**：`_re/HyperConnect/2.0.3.566/` 已从 `E:\decompile\hyperconnect` 与
> `E:\decompile\HyperConnect-2.0.3.566` **复制**重建完毕，两源去重后合计 **8,638 文件 / 918.82 MB**；
> 同日又从安装目录**复制补入** `MiSmartShareDLL.dll`（5,739,608 B）并完成 IDA 全量反编译，
> 现合计 **8,650 文件 / 1,056.32 MB**（逐子树核对见 §0.1 与 §0.4）。旧版的 `02-js`（模块树）与
> `07-data` 的 IPC JSON 在本批次**未重建**（源目录与现有工具集里都没有对应的还原脚本/产物），相关段落已标「待验证」。
> 统一入口见 [`../xiaomipcmanager/00-assets-index.md`](../xiaomipcmanager/00-assets-index.md)。

## 0.1 目录

以下路径均相对 `_re/HyperConnect/2.0.3.566/`（保留版本目录层级；`.gitignore` 的 `_re/` 覆盖整个 `_re`）。

| 目录 | 内容 | 生成者 | 规模（2026-11-04 实测） |
| --- | --- | --- | --- |
| `00-index/` | 不创建（规范里的空预留位；本索引在 `docs/hyperconnect/00-re-index.md`，避免空占位） | — | 0 |
| `01-asar/` | `app.asar` 完整解包结果：`dist/`（React 渲染层 232 文件）、`dist-electron/`（主进程 `main.js` 等 27 文件）、`assets/`（120 文件）、`node_modules/`（7,638 文件）、`package.json` | `06-tools/extract.js`（旧批次产物） | **8,018 文件 / 130.82 MB** |
| `02-js/` | **本批次未重建**：旧版按 esbuild 模块注册表还原的 `src-main/`（`_modules.json` 1,665 模块）+ `src-renderer/index.js`，源目录无此产物，`split_bundle.js` 不在现有工具集 | （旧版 `split_bundle.js`） | 0（待验证） |
| `03-bin/` | 顶层 **25** 个原生二进制（`MiScreenShare.exe`、`micont_rtm.dll`、`micontinuity_sdk.dll`、`MiDropTransfer.dll`、`MiSSO.dll`、`mtp.dll`、**`MiSmartShareDLL.dll`** 等）；`ida-db/<名字>/` 下 **25 组** IDA 数据库（`.id0/.id1/.id2/.nam/.til` + 二进制副本 + `log.txt`）。**注意**：`MiSmartShareDLL.dll` 不在两个来源目录里，2026-11-04 从安装目录 `C:\Program Files\MI\HyperConnect\2.0.3.566\resources\native-interconnect\win32\` **复制**补入 | 复制自 `HyperConnect-2.0.3.566\bins\` 与 `ida-db\`；`MiSmartShareDLL.dll` 补自安装目录 | **225 文件 / 824.17 MB**（二进制 25 / 66.92 MB + ida-db 200 / 757.26 MB） |
| `04-decompiled/` | IDA 反编译产物：每个目标 `<名字>.c` + `<名字>.ida.log` + `<名字>.stdout.log`（本批次**没有** `.targeted.c`/`.info.json`/`.index.json`/`.targets.json`/`.strings.txt`） | 旧批次 `ida_decompile.py` / `run_ida_batch.sh`；`MiSmartShareDLL.c` 为 2026-11-04 IDA 9.3 补跑 | **75 文件 / 94.23 MB**（25 组） |
| `05-protocol/` | 不创建（规范里的空预留位；协议结论在 `03-interconnect-rpc.md` / `07-comm-channels.md`） | — | 0 |
| `06-tools/` | 实际脚本：`extract.js`、`inventory.js`、`hex.js`、`strings.py`、`ida_batch.py`、`test_hdr.js`、`ida_decompile.py`、`run_ida_batch.sh`；另含 `package.json`/`package-lock.json`、`node_modules/`、`work/` | 复制自 `hyperconnect` 与 `HyperConnect-2.0.3.566` 根 | **328 文件 / 6.52 MB**（8 脚本 + 2 个 package 文件 + node_modules 315 + work 3） |
| `07-data/` | 实际产物：`MANIFEST.tsv`（8,017 行 asar 清单）、`STRINGS_core.txt`、`NATIVE_INVENTORY.md`、`ida.log`；旧版 4 个 `ipc-channels-*.json` **未生成**（`extract_ipc.js` / `merge_ipc.js` 不在现有工具集） | 复制自 `hyperconnect` 根 | **4 文件 / 0.58 MB**（IPC JSON 待验证） |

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

> **本批次实际形态**（2026-11-04 重建）：`04-decompiled/` 只有 `<name>.c` + `<name>.ida.log`
> + `<name>.stdout.log`，`03-bin/` 只有二进制副本与 `ida-db/<name>/`（`.id0/.id1/.id2/.nam/.til`
> + 二进制副本 + `log.txt`）。上表中的 `.info.json` / `.index.json` / `.targets.json` /
> `.targeted.c` / `.strings.txt` / `.i64` **本批次没有**，属旧批次的命名约定，保留作溯源参考。

## 0.3 覆盖度矩阵（2026-11-04 批次 25 个目标；含补入的 `MiSmartShareDLL`）

> **口径差异**：下表的**函数/字符串/方式**三列仍来自**旧批次**（带 `.strings.txt` / `.info.json` 的统计）。
> 2026-11-04 重建来自 `E:\decompile` 的两份现成产物，形态为 **24 组 `<name>.c` + `<name>.ida.log`
> + `<name>.stdout.log`**（不含 `MiSmartShareDLL`），且 `micontinuity_sdk.c`（13.51 MB）与
> `MiScreenShare.c`（8.46 MB）都已全量反编译，旧批次的「定向空结果」不适用于这批产物。
> `MiSmartShareDLL` 一行例外：2026-11-04 从安装目录补入二进制并按同一 IDA 流程**全量**补跑，
> 函数/反编译两列已是实测值（见 §0.4.1）。其余各行的旧批次数字保留作溯源参考。

`函数`＝IDA 识别函数数，`字符串`＝`.strings.txt` 行数（旧批次统计，本批次无该产物），`反编译`＝有伪代码的函数数，`协议`＝是否命中 JSON-RPC 契约字符串。

| 文件 | 大小 | 函数 | 字符串 | 反编译 | 方式 | 协议字符串 |
| --- | ---: | ---: | ---: | ---: | --- | --- |
| `MiSmartShareDLL.dll` | 5.7 MB | **26 226**（2026-11-04 实测） | 8 463 | **26 226（0 失败）** | **全量**（2026-11-04 补跑） | **有**（76 条 `interconnect.*` + `system.handshake` + `continuity-runtime` + `\\.\pipe\miclaw-interconnect-`） |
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
3. 定向反编译只对 `MiSmartShareDLL` / `micont_rtm` 有产出（旧批次 391 / 300 个函数）；
   2026-11-04 补入 `MiSmartShareDLL` 后改为**全量**（26 226 个函数、0 失败），定向阶段的 391
   只是入口邻域子集，不再作为该 DLL 的覆盖度口径。

## 0.4 重建与复现

### 0.4.1 2026-11-04 重建核对

来源（复制，不移动、不破坏原件）：

- `E:\decompile\hyperconnect`：**8,348 文件 / 137.91 MB**
- `E:\decompile\HyperConnect-2.0.3.566`：**8,308 文件 / 911.73 MB**
  （其中 `asar\` 与来源 A 的 `app\` 是同一份解包结果，**8,018 文件 / 130.82 MB**，去重只保留一份）

落盘：`_re/HyperConnect/2.0.3.566/`，逐子树核对：

| 子树 | 来源 | 重建实测 | 核对 |
| --- | --- | --- | --- |
| `01-asar/` | `hyperconnect\app` = `HyperConnect-2.0.3.566\asar` | **8,018 文件 / 130.82 MB** | ✅ 与来源一致 |
| `03-bin/`（顶层 24 个） | `HyperConnect-2.0.3.566\bins\` | **24 文件 / 61.44 MB** | ✅ 与来源一致（**不含** `MiSmartShareDLL.dll`） |
| `03-bin/MiSmartShareDLL.dll`（2026-11-04 补入） | `C:\Program Files\MI\HyperConnect\2.0.3.566\resources\native-interconnect\win32\MiSmartShareDLL.dll`（**复制，不移动**） | **1 文件 / 5.49 MB（5,739,608 B）**；SHA-256 `2CB0E0361A8E72773B67C4E0016A314A1DB1E6DDE7C1341DEE75C985519F6F79` | ✅ 源与产物哈希一致 |
| `03-bin/ida-db/` | `HyperConnect-2.0.3.566\ida-db\` + 2026-11-04 补跑的 `MiSmartShareDLL/` | **200 文件 / 757.26 MB**（**25 组**） | ✅ 24 组与来源一致；第 25 组为本机 IDA 9.3 产出 |
| `04-decompiled/` | `HyperConnect-2.0.3.566\native-decompiled\` + 2026-11-04 补跑的 `MiSmartShareDLL` 三件套 | **75 文件 / 94.23 MB**（**25 组** `.c` + `.ida.log` + `.stdout.log`） | ✅ 24 组与来源一致；第 25 组 `MiSmartShareDLL.c`（21.4 MB，26 226 函数 / 0 失败） |
| `06-tools/` | 两源根目录（A 的 12 个根文件 + `node_modules/` + `work/`；B 的 `ida_decompile.py` / `run_ida_batch.sh`） | **328 文件 / 6.52 MB** | ✅ 与来源一致（补跑用的 IDA 工作目录已清出，不留在 `work/`） |
| `07-data/` | `hyperconnect\` 根的 4 个文件（`MANIFEST.tsv` / `STRINGS_core.txt` / `NATIVE_INVENTORY.md` / `ida.log`） | **4 文件 / 0.58 MB** | ✅ 与来源一致 |
| **合计** | 去重并集 8,348 + 8,308 − 8,018，再加 2026-11-04 补入的 **12** 个文件 | **8,650 文件 / 1,056.32 MB** | ✅ 公式与实测相符（8,638 + 1 二进制 + 8 个 `ida-db/MiSmartShareDLL/` 文件 + 3 个反编译产物） |

未重建（源目录与现有工具集都没有对应产物，不建空目录占位）：`00-index/`、`02-js/`、
`05-protocol/`，以及 `07-data/ipc-channels-*.json`。

### 0.4.2 本批次实际存在的脚本

`_re/HyperConnect/2.0.3.566/06-tools/` 下的可执行脚本（复制自两源根目录）：

| 脚本 | 作用 | 备注 |
| --- | --- | --- |
| `extract.js` | 解包 `app.asar` → `01-asar/`（+ `07-data/MANIFEST.tsv`） | 源内写死安装路径 `C:\Program Files\MI\HyperConnect\2.0.3.566\resources\app.asar`（待验证） |
| `inventory.js` | 生成原生二进制清单 `07-data/NATIVE_INVENTORY.md` | 同上，写死安装路径（待验证） |
| `hex.js` | 十六进制辅助查看 | — |
| `strings.py` | 抽取字符串表 `07-data/STRINGS_core.txt` | — |
| `ida_batch.py` | IDA 批处理驱动（全量/定向） | 对应 `.c` / `.ida.log` 产物 |
| `ida_decompile.py` | IDAPython 反编译脚本（`idat.exe -S` 加载） | 由 `run_ida_batch.sh` 调用 |
| `run_ida_batch.sh` | 批处理入口 | — |
| `test_hdr.js` | 帧头（4 字节大端长度 + UTF-8 JSON）快速校验 | — |

> `extract.js` / `inventory.js` 的写死路径来自源文件内容，本批次未逐行复核，标**待验证**；
> 若换机器重跑，需先把路径改到 `_re/HyperConnect/2.0.3.566/01-asar`。

### 0.4.3 旧批次命令（脚本缺失，待验证）

下面的命令来自旧批次记录，本批次**未重建这几个脚本**，照抄会找不到文件，仅作溯源参考：

```powershell
$re = 'F:\Code\Dotnet\MiHome\_re\HyperConnect\2.0.3.566'

# 缺失：split_bundle.js / tree.js（02-js 未重建）
node "$re\06-tools\split_bundle.js" "$re\01-asar\dist-electron\main.js" "$re\02-js\src-main"

# 缺失：extract_ipc.js / merge_ipc.js（07-data 的 IPC JSON 未重建）
node "$re\06-tools\extract_ipc.js" "$re\01-asar" "$re\07-data\ipc-channels-asar.json"
node "$re\06-tools\merge_ipc.js" "$re\07-data\ipc-channels-asar.json" `
    "$re\07-data\ipc-channels-main.json" "$re\07-data\ipc-channels-renderer.json" `
    "$re\07-data\ipc-channels-all.json"

# 缺失：run_stage_a.ps1 / run_stage_b.ps1（A/B 阶段的封装入口；本批次只有 ida_batch.py + run_ida_batch.sh）
```

前置条件（旧批次实测，未在本批次复跑）：IDA Pro 9.2 已安装并在 GUI 里**接受过 license**
（否则批处理直接报 `License not yet accepted, cannot run in batch mode`）；`idapyswitch`
未配置 Python 3 只会让 IDA 插件失效，不影响脚本本身（脚本用的是自带的 IDAPython）。

环境变量（`ida_batch.py` 内部默认值，待验证）：`IDA_OUTDIR`（输出目录）、`IDA_DECOMPILE=1`、
`IDA_MAXFUNC`（0=全部）、`IDA_STRPAT`（定向种子正则）、`IDA_SEEDS`（导出名子串，逗号分隔）、
`IDA_DEPTH`（被调者展开层数）。

旧批次实测耗时（`_batch.log` / `_targeted.log`）：`MiDropTransfer` 309 s、`libmirror` 164 s、
`micont_rtm` 226 s、`MiSmartShareDLL` 132 s（定向），其余每个 7–60 s。

> **2026-11-04 补跑 `MiSmartShareDLL` 的复现命令**（本机 IDA 9.3，`DECOMPILE_OUT` 指向
> `04-decompiled/MiSmartShareDLL.c`，`-L` 指向 `06-tools/work/MiSmartShareDLL/log.txt`）：
>
> ```powershell
> $ida = 'E:\decompile\IDA Professional\idat.exe'
> $dll = 'F:\Code\Dotnet\MiHome\_re\HyperConnect\2.0.3.566\03-bin\MiSmartShareDLL.dll'
> $out = 'F:\Code\Dotnet\MiHome\_re\HyperConnect\2.0.3.566\04-decompiled\MiSmartShareDLL.c'
> $env:DECOMPILE_OUT = $out
> & $ida -A -S'F:\Code\Dotnet\MiHome\_re\HyperConnect\2.0.3.566\06-tools\ida_decompile.py' -L"F:\Code\Dotnet\MiHome\_re\HyperConnect\2.0.3.566\06-tools\work\MiSmartShareDLL\log.txt" $dll
> ```
>
> 全量 `auto_wait()` + 26 226 个函数反编译耗时约 25 分钟；`idat` 退出码为 1，但脚本尾部
> 明确写出 `// ===== TOTAL decompiled: 26226, failed: 0 =====`，产物完整，不作为失败处理。

## 0.5 已知缺口与噪声

| 缺口 | 影响 | 状态 |
| --- | --- | --- |
| 安装目录 `native-interconnect/win32` 共 **86 个** dll/exe/node（168.8 MB）：`03-bin/` 现复制了 **25 个**（含 2026-11-04 补入的 `MiSmartShareDLL.dll`），这 25 个在 `04-decompiled/` 都有 `.c` | 无（旧缺口已关闭） | ✅ 2026-11-04 已从安装目录**复制**补入 `MiSmartShareDLL.dll`（哈希一致）并全量反编译 26 226 函数，76 条 `interconnect.*` 字符串复核成立 |
| `DataStorage.dll` 在安装目录不存在（`_batch.log`：`MISSING native-interconnect\win32\DataStorage.dll`） | 无 | 存储能力实际由 `datastorage-addon.node` 提供（`03-bin/` 里另有同名复制件，来源待验证） |
| `MiSmartShareDLL` 中**找不到** `interconnect.hello` / `login` / `logout` / `requestHotspot` / `ringDevice` / `transferHotspotConfirmRequired` 等名称（ASCII 与 UTF-16 双查；2026-11-04 全量反编译后按复制二进制复测仍为 0 命中，只有 `interconnect.ping` 存在） | 这些方法在原生侧的实现位置未定位 | 可能由"前缀 + 运行时拼接"生成，或在未抽取的二进制里；需运行期抓管道帧才能确认 |
| **旧批次**里 `micontinuity_sdk` / `MiScreenShare` 定向反编译为空 | 旧批次投屏/编解码无伪代码 | 2026-11-04 批次的 `micontinuity_sdk.c`（13.51 MB）/ `MiScreenShare.c`（8.46 MB）已全量反编译，可改以新批次为准（待验证） |
| `.strings.txt` 只含 C 风格字符串，无 UTF-16 宽字符 | 中文提示词、部分资源名缺失 | 需要 `idautils.Strings(strtypes=...)` 扩展脚本（本批次未重建该产物） |
| `06-tools/06-tools/` 旧版重复目录（`ida_dump.py` + `.venv`） | 易误用旧脚本 | 2026-11-04 重建后**已不存在**（未复制），`06-tools/` 只剩本批次 8 个脚本 |
| `07-data/ipc-channels-*.json` 的 `generatedFrom` / `sources.file` 是绝对路径 `F:\...` | 换机器后不可比 | 该 JSON 本批次**未重建**，仅历史溯源 |
| `02-js/src-main/src/` 只有 `src/main` 子树（61 个模块），其余在 `packages/` | 按路径找文件容易走错：契约在 `src-main/packages/interconnect-contract/src/*.js` | `02-js` 本批次**未重建**；相关结论改引 `01-asar/dist-electron/main.js` |
| 还原出的文件是 `.js`（esbuild 产物），首行注释保留原 `.ts` 模块路径 | 文档里写 `.ts` 会找不到文件 | 引用时以 `.js` 为准 |
| `dist-electron/main.js` 中 `packages/base/src/internal/ipc/endpoint.ts` 对应文件为空壳 | 端点构造逻辑在 bundle 内联（`main.js` 约 offset 58 121） | 已在 `03`/`07` 中给出内联证据 |

## 0.6 资料 ↔ 文档对应

以下路径均相对 `_re/HyperConnect/2.0.3.566/`：

| 文档 | 主要输入 |
| --- | --- |
| [01-architecture.md](01-architecture.md) | `01-asar/package.json`、`01-asar/dist/index.html`、`01-asar/dist-electron/{quickLock.js,main.js}`（`02-js/src-main/_modules.json` 本批次未重建） |
| [02-native-binaries.md](02-native-binaries.md) | `03-bin/`（25 个原生二进制）、`03-bin/ida-db/`（25 组）、`04-decompiled/MiSmartShareDLL.c`、`07-data/NATIVE_INVENTORY.md`、安装目录清单 |
| [03-interconnect-rpc.md](03-interconnect-rpc.md) | `01-asar/dist-electron/main.js`（内联的 endpoint 与消息归一化函数）；`04-decompiled/MiSmartShareDLL.c`（76 条 `interconnect.*` 字符串与 Adapter 日志，2026-11-04 实测）；`02-js` 未重建 |
| [04-ipc-surface.md](04-ipc-surface.md) | `01-asar/dist-electron/{preload.cjs,main.js}`（`07-data/ipc-channels-all.json` 本批次未重建，647 条为旧批次数据） |
| [05-feature-map.md](05-feature-map.md) | `03` / `04` 的汇总（无独立原始输入） |
| [06-winui3-rewrite.md](06-winui3-rewrite.md) | 全部资料 + `src/MiHome.Interconnect` |
| [07-comm-channels.md](07-comm-channels.md) | 各通道源码片段（IPC / JSON-RPC / MiService 管道 / 单实例 TCP / continuity / 本机 HTTP / 原生栈 / URL 深链 `miclaw://`·`hyperConnect://`） |
| [generated/ipc-channels.md](generated/ipc-channels.md) | 旧批次 `07-data/ipc-channels-all.json`（647 条）；本批次未重建该 JSON |

## 0.7 证据可信度分级

写文档时请按此分级标注，避免把推断写成事实：

| 级别 | 含义 | 可复核方式 |
| --- | --- | --- |
| **A｜源码级** | 在还原出的 JS/ts 模块里能读到实现 | `02-js` 未重建时改看 `01-asar/dist-electron/main.js`（bundle 内联，行号可对上）；若旧批次 `02-js/src-main/...` 仍在别处留存才引用 |
| **B｜字符串级** | 只在原生二进制的字符串表里出现，语义靠命名与日志上下文推断 | `Select-String` / `rg` 对应 `.strings.txt` |
| **C｜推断** | 由体积、导入表、目录同域关系推断，无直接证据 | 需补充实验（运行期抓包/断点）才可升级 |

`03` / `04` / `07` 中出现的协议细节，除特别标注外均为 **A** 级；
`02` 中"判断职责"一列多为 **B/C** 级。
