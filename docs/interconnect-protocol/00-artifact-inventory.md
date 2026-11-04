# 0. 反编译资料总目录

> **历史副本（2026-10-31 口径）**：本册不再作为现行契约 / 资产入口；现行入口见 [../xiaomipcmanager/00-assets-index.md](../xiaomipcmanager/00-assets-index.md)。


本仓库涉及两个产品的逆向资料，散落在 **5 个位置、约 4.7 GB**。本册是它们的总索引：
每个目录里是什么、规模多大、覆盖到什么程度、要查某个结论该去哪个文件。

> 与 [../hyperconnect/00-re-index.md](../hyperconnect/00-re-index.md) 的关系：那份索引只覆盖
> `_re/HyperConnect/2.0.3.566/`（2026-11-04 已从 `E:\decompile` 复制重建并补入 `MiSmartShareDLL.dll`，**8,650 文件 / 1,056.32 MB**），本册覆盖**当前实际存在的全部资料**，包含后续新增的
> `E:\decompile\*` 与 `_re/XiaomiPCManager/`。

## 0.1 全景

| 代号 | 路径 | 体积 | 文件数 | 是什么 |
| --- | --- | ---: | ---: | --- |
| **A** | `E:\decompile\HyperConnect-2.0.3.566` | 459 MB | ≈1.4 万 | HC 2.0.3.566 的 asar 解包 + 24 个原生二进制 + IDA 产物 |
| **A′** | `E:\decompile\hyperconnect` | 107 MB | 8 348 | 同一版 HC 的**另一次**解包，附带完整清单（`MANIFEST.tsv` 8 017 行） |
| **B** | `E:\decompile\MiSmartShare` | 961 MB | ≈4.5 万 | PC 管家 `MiSmartShare\` 目录 77 个二进制 + 4 组伪代码 + 全量导出/字符串表 |
| **C** | `F:\Code\Dotnet\MiHome\_re` | 2.2 GB | ≈8.8 万 | 逆向工作区：PC 管家安装副本（1.4 GB）+ IDA 产物（602 MB）+ 托管反编译（72 MB） |
| **D** | `C:\Program Files\MI\HyperConnect\2.0.3.566` | 1.1 GB | 6 439 | **HC 原始安装目录（实机）**，含完整 `native-interconnect\win32` |

**A′ 与 A 的关系**：两者解的是同一个 `app.asar`。A 是手工解包（`asar/dist`、`dist-electron`、
`node_modules`），A′ 额外产出了 `MANIFEST.tsv`（asar 内 8 017 个文件的路径/大小/压缩方式）
与 `NATIVE_INVENTORY.md`（原生模块按「小米自有 / 第三方」分类）。查「asar 里到底有哪些文件」用 A′。

**PC 管家未实机安装**：`C:\Program Files\MI\` 下只有 `AIService` 与 `HyperConnect`，
PC 侧全部资料来自 `_re/XiaomiPCManager/6.0.0.39` 这份安装副本。

> **2026-11-03 校准**（以 [`../xiaomipcmanager/00-assets-index.md`](../xiaomipcmanager/00-assets-index.md) 为准）：
> `_re` 实测 **1,994.2 MB / 87,498 文件**（非 2.2 GB / 8.8 万）；
> `03-ida` 实测 **447.1 MB / 78,263 文件 / 71 个目标**（体积与本文所记 602 MB 不同，文件数一致，差额疑为已删的 `.i64`/临时产物，**待验证**）；
> 托管反编译实测 **62.7 MB / 4,647 文件 / 21 个工程**（非 72 MB）。

### 不属于本产品线的目录（排除）

`E:\decompile\` 下还有一批 Android 逆向产物，与「设备互联 / 米家设备控制」无关，
本文档不纳入：

| 目录 | 内容 | 判定依据 |
| --- | --- | --- |
| `dump\`、`dex\`（55 MB `classes.dex`）、`apk_entries.txt`、`AndroidManifest.bin` | Android 应用解包 | 无互联相关包名 |
| `shots\`（13 张截图，含 `04_bank_list.png`、`06_exam_q1.png`） | 另一个 App 的界面取证 | 银行 / 考试业务 |
| `tools\`（264 MB，`dexscan*.sh`、`JadxRunner.java`） | Android 工具链 | — |
| `dnSpy\`、`jd-cli\` | 通用反编译工具（非资料） | 工具本体 |

## 0.2 A：HC 2.0.3.566 解包产物

```
E:\decompile\HyperConnect-2.0.3.566\
├── asar\                       解包后的 app.asar
│   ├── dist\                   React 渲染层（index.html + assets\ 177 个文件 + mind-map\）
│   ├── dist-electron\          主进程：main.js 7.1 MB、preload.cjs 62 KB、10 个 webview preload
│   ├── node_modules\           254 个包（含 @mi/micloud-e2ee-*、electron-onetrack-sdk）
│   └── package.json            2.0.3-566.production / miclawProductVersions
├── bins\                       24 个原生二进制（从 native-interconnect\win32 抽样）
├── native-decompiled\          24 个 .c 伪代码，合计 2 533 660 行
├── ida-db\                     20 个 .i64 数据库（可直接用 IDA GUI 续分析）
├── ida_decompile.py            单目标反编译脚本
└── run_ida_batch.sh            批处理入口
```

| 产物 | 数量 | 规模 |
| --- | ---: | --- |
| `asar/dist/assets/*.js` | 43 | 1 524 行（压缩单行） |
| `asar/dist/assets` 全部文件 | 177 | 30 MB |
| `asar/dist-electron/main.js` | 1 | 7 145 506 B / 7 700 行 |
| `asar/dist-electron/*.cjs` | 9 | 733 行 |
| `bins\` 二进制 | 24 | 42 MB |
| `native-decompiled\*.c` | 24 | 2.53 M 行 |
| `ida-db\*.i64` | 20 | ≈600 MB |

`native-decompiled` 里最大的三个：`micontinuity_sdk.c`（411 980 行）、`micont_rtm.c`（327 214）、
`dist_clipboard.c`（249 003）。

## 0.3 A′：hyperconnect（第二份解包 + 清单）

```
E:\decompile\hyperconnect\
├── MANIFEST.tsv            8017 行：asar 内每个文件的 路径/大小/存储方式/来源
├── NATIVE_INVENTORY.md     原生模块分类清单（24 个小米自有 + 第三方库）
├── STRINGS_core.txt        核心模块字符串抽样（22 KB，含 transferRtt* 等协议字段）
├── app\                    解包后的 asar（assets / dist / dist-electron / node_modules）
├── decompiled\QcBtWrapper\ 蓝牙封装的反编译
├── work\                   IDA 工作目录（target_test.exe、ida_dec.py）
├── extract.js / hex.js / inventory.js / strings.py / ida_batch.py   提取脚本
└── ida.log
```

**唯一价值**：`MANIFEST.tsv` 与 `NATIVE_INVENTORY.md` 是 A 没有的清单类产物。
`STRINGS_core.txt` 记录的原生路径 `C:/Program Files/MI/HyperConnect/2.0.3.566/resources/native-interconnect/win32/`
是定位 D 的线索。

## 0.4 B：MiSmartShare 6.0.0.39 反编译

```
E:\decompile\MiSmartShare\
├── work\bin\               77 个二进制（从 6.0.0.39\MiSmartShare 复制，IDA 输入）
├── decompiled\             4 个二进制的伪代码
│   ├── MiSmartShareDLL\    .c（1 168 097 行）+ funcs\（36 616 个单函数文件）+ exports/functions/strings.tsv
│   ├── MiSSO\              2 265 funcs
│   ├── MiStreamService\    1 349 funcs
│   ├── QcBtWrapper\        26 funcs
│   └── managed\MiSmartShareClrWrapper\   2 267 个 .cs（C++/CLI 反编译）
├── decompiled2\QcBt\       79 funcs（第二版脚本产出）
├── inventory\              20 个文件：exports_all.csv（14.9 MB）、source_paths_all.csv（228 行）
├── tools\                  提取脚本
├── queue_runner.py / run_queue.ps1 / ida_decomp*.py   批处理与断点续跑
├── targets.txt             77 个目标清单（name|源路径）
└── queue_runner.log        逐目标耗时与成败
```

| 产物 | 数量 | 规模 |
| --- | ---: | --- |
| `decompiled\**\*.c` | 40 260 | 2 572 197 行 |
| `decompiled\managed\**\*.cs` | 2 267 | 103 116 行（有效代码仅 13 个 wrapper，其余是 Windows SDK 互操作类型） |
| `decompiled\**\funcs\` | ≈40 000 | 每函数一文件 |
| `inventory\exports_all.csv` | 1 | 14.9 MB（100 个二进制的全量导出） |
| `inventory\source_paths_all.csv` | 1 | 228 行 PDB 残留路径 → 模块结构 |

`queue_runner.log` 记录了每个目标的实际耗时与失败重试，是判断「哪些没跑成功」的第一手依据。

## 0.5 C：`_re` 逆向工作区

```
F:\Code\Dotnet\MiHome\_re\XiaomiPCManager\
├── 6.0.0.39\          1.4 GB / 4410 文件 —— PC 管家 6.0.0.39 安装副本（原始程序）
├── 03-ida\            602 MB / 78 263 文件 —— 71 个二进制的 IDA 全量产物
├── 01-managed\        72 MB / 4 647 文件 —— dnSpy/ILSpy 反编译的 .NET 源码（4 537 .cs + 48 .xaml + 21 csproj）
├── 02-native\         82 MB / 29 文件 —— 原生模块副本 + strings
├── 04-diff\           53 MB / 15 文件 —— 两栈二进制/文件差异矩阵
├── 00-index\          1.3 MB / 6 文件 —— 文件清单、程序集清单、安装漂移快照
├── 07-data\           76 KB / 8 文件 —— 方法面清单（`*smartshare-methods*.txt`、`xpmcli-commands.csv`）
├── 08-dynamic\        1.1 MB / 76 文件 —— 运行期取证（管道快照、驱动、服务、PnP）
├── 08-static\         231 KB / 22 文件 —— 静态分析（符号、事件字段、参数覆盖、PE 节）
└── 06-tools\          168 KB / 22 文件 —— 采集与反编译脚本
```

### 03-ida：主力反编译产物

| 项 | 值 |
| --- | ---: |
| 覆盖二进制 | **71** 个 |
| `.pseudo.c` 汇总文件 | 71 个，合计 **10 849 238 行** |
| `funcs\` 单函数文件 | 77 554 个 |
| 附带产物 | 每个目标有 `exports.tsv` / `functions.tsv` / `imports.tsv` / `strings.tsv` / `segments.tsv` / `progress.txt` |

按行数 TOP 8：

| 二进制 | 行数 | 说明 |
| --- | ---: | --- |
| `micont_rtm` | 2 378 101 | Rtm 实时消息运行时（最大单体） |
| `idmruntime` | 686 088 | IDM 旧底座运行时 |
| `mistreamservice_exe` | 674 402 | 流服务 |
| `MiPCAudio` | 586 284 | PC 音频通道 |
| `micontinuity_sdk` | 471 606 | 互联 SDK |
| `dmsdk` | 447 760 | 设备发现 |
| `MiScreenShare` | 394 678 | 投屏/镜像 |
| `dist_hw_srv` | 362 482 | 硬件服务 |

### 01-managed：.NET 反编译源码

| 项 | 值 |
| --- | ---: |
| `.cs` 文件 | 4 537（合计 361 079 行） |
| `.xaml` | 48（6 244 行） |
| `.csproj` | 21（可直接用 IDE 打开） |
| 最大单体 | `MiSmartShareClrWrapper/-Module-.cs` 5.6 MB（C++/CLI 类型表） |

对应原始程序集：`6.0.0.39\XiaomiPCManager.dll`（28.6 MB）、`XiaomiClipboard.dll`（24.2 MB）、
`MiSceneClient.dll`、`OneTrackDll.dll`、各 `*Plugs.dll`、`Thrift.dll`、`Google.Protobuf.dll` 等
共 60 个顶层 dll/exe。

## 0.6 原始程序（二进制）清单

### D：HC 安装目录的 `native-interconnect\win32`

顶层 **57 个 dll/exe**，另有 `x86\` 子目录（28 个）、`Assets\`、`manifest.json`、`storage.lyra`、`cacert.pem`；递归统计共 85 个二进制。A 的 `bins\` 从中抽了 24 个（小米自有核心，清单见下）：

| 名称 | 版本 | 大小 |
| --- | --- | ---: |
| `micont_rtm.dll` | **6.0.456.10** | 15.0 MB |
| `micontinuity_sdk.dll` | **6.0.456.10** | 6.1 MB |
| `micont_service.exe` | **6.0.456.10** | 47 KB |
| `MiScreenShare.exe` | 1.0.0.999 | 25.7 MB |
| `MiSmartShareDLL.dll` | 1.2.0.34 | 5.5 MB |
| `MiPcContinuity.exe` | 1.2.0.34 | 201 KB |
| `dmsdk.dll` | 1.3.1.0 | 3.4 MB |
| `miexpress.dll` | 2.6.0.26080700 | 871 KB |
| `miss.dll` | — | 1.1 MB |
| `mtp.dll` | — | 1.1 MB |
| `libmirror.dll` | 3.0.5091811 | 1.1 MB |
| `MiDropTransfer.dll` | — | 1.5 MB |
| `dist_clipboard.dll` | 1.0.4.6 | 2.2 MB |
| `MiSSO.dll` | 3.0.0.6 | 472 KB |
| `ConcurrentSession.dll` | 1.0.0.1 | 312 KB |
| `IoTApi.dll` | 26.0.0.1 | 638 KB |
| `MIPrivacyAgreement.dll` / `PrivacyAuthorization.dll` | 1.0.0.3 / 1.0.0.26 | 4.8 MB / 476 KB |
| `OneTrackDll.dll` / `OneTrackService.dll` | 1.0.0.2 | 926 KB / 1.0 MB |
| `PPCS_API.dll` / `RadioOpt.dll` / `RealtekBTXiaomi.dll` / `QcBtWrapper.dll` / `MiDropShellExt.dll` / `DuiLib.dll` | — | 30 KB–1.4 MB |

另有 `manifest.json`（完整性清单：fileCount + sha256）、`storage.lyra`、`cacert.pem`。

### C：PC 管家 `6.0.0.39\MiSmartShare`

**131 个 dll/exe**（比 HC 的 60 个多，因为 PC 侧把更多支撑模块堆在这里），含 `Assets\`、
`Drivers\`、`handoff\` 三个子目录。

### 两栈同族模块版本矩阵

`04-diff/binary-matrix.csv` 已按名称对齐 75 个二进制，其中 **73 个版本或大小不同**、
仅 2 个完全一致。关键差异：

| 模块 | PC 6.0.0.39 | HC 2.0.3.566 | 含义 |
| --- | --- | --- | --- |
| `micont_rtm.dll` | 5.1.231.10（14.45 MB） | **6.0.456.10**（15.06 MB） | HC 的运行时更新一代 |
| `micontinuity_sdk.dll` | 5.1.231.10（5.85 MB） | **6.0.456.10**（6.06 MB） | 同上 |
| `micont_service.exe` | 5.1.231.10 | **6.0.456.10** | 同上 |
| `MiSmartShareDLL.dll` | 8.32 MB | 1.2.0.34（5.47 MB） | **PC 版更大**：含 PC 独有业务（平板/剪贴板/耳机等） |
| `MiScreenShare.exe` | 12.15 MB | 25.7 MB | **HC 版更大**：内置更多编解码 |
| `dmsdk.dll` | 1.3.0.0 | 1.3.1.0 | 小版本前进 |
| `miexpress.dll` | 2.3.9.25062400 | 2.6.0.26080700 | 跨两个小版本 |
| `MiSSO.dll` | 3.0.0.3 | 3.0.0.6 | 登录组件更新 |
| `libmirror.dll` / `ConcurrentSession.dll` / `MiDropShellExt.dll` | 相同 | 相同 | 未变 |

> **这修正了一个常见误判**：两栈不是「同一份原生代码的两套外壳」，而是
> **同族、独立构建、版本不同**（HC 的 micont 系新一个代次）。`MiSmartShareDLL` 的
> 大小差（8.32 vs 5.47 MB）正是 [04](04-overlap-analysis.md) 里「PC 特有 43 项」的物理证据。

## 0.7 反编译源码统计（去重口径）

| 类别 | 位置 | 文件数 | 行数 |
| --- | --- | ---: | ---: |
| **C 伪代码**（IDA Hex-Rays） | `_re/.../03-ida`（71 二进制） | 77 554 + 71 汇总 | **10 849 238** |
| | `E:\decompile\MiSmartShare\decompiled`（4 二进制） | 40 260 | 2 572 197 |
| | `E:\decompile\HyperConnect-2.0.3.566\native-decompiled`（24 二进制） | 24 | 2 533 660 |
| **C# 源码**（ILSpy/dnSpy） | `_re/.../01-managed` | 4 537 | 361 079 |
| | `E:\decompile\MiSmartShare\decompiled\managed` | 2 267 | 103 116 |
| **XAML** | `_re/.../01-managed` | 48 | 6 244 |
| **JS / CJS** | `HyperConnect-2.0.3.566\asar\dist-electron` | 13 | 12 702 |
| **JS（渲染层）** | `HyperConnect-2.0.3.566\asar\dist\assets` | 43 | 1 524 |

**关于重复**：三组 C 伪代码有**目标重叠但产物不同**——

- `03-ida` 用 `ida_decompile_full.py` 产 `.pseudo.c` + `funcs/` 拆分；
- `MiSmartShare\decompiled` 用 `ida_decomp*.py` 产 `.c` + `funcs/`，且带 `progress.txt` 断点续跑；
- `native-decompiled` 用 `ida_decompile.py` 产单文件 `.c`。

同一二进制（如 `MiSmartShareDLL`）在三处都有伪代码，**深度与格式不同**，不能简单相加。
查具体函数时优先用 `03-ida`（覆盖最广、71 个目标）。

## 0.8 覆盖度与缺口

### 已覆盖

| 层 | 覆盖情况 |
| --- | --- |
| HC 应用层（JS/TS） | ✅ 100%（asar 全解包，主进程 + 渲染层 + preload） |
| HC 原生层 | ⚠️ 24/85 个二进制有伪代码（28%） |
| PC 原生层 | ⚠️ 71 个目标有伪代码，其中 `MiSmartShareHost`、`MiScreenShare` 等关键目标产出为 0 |
| PC 托管层 | ✅ 全部 .NET 程序集反编译（4 537 .cs + 21 csproj） |
| 协议方法面 | ✅ 双侧全量（HC 50 + PC 316 条） |
| 协议参数 schema | ❌ 未系统提取 |

### 缺口

| 缺口 | 位置 | 影响 | 补法 |
| --- | --- | --- | --- |
| HC `native-interconnect\win32` 共 85 个二进制，只抽了 24 | D 有全量，A 只抽样 | 蓝牙/SSO/隐私/MTP 支撑组件无函数级分析 | 用 `ida_decompile.py` 补跑，`NATIVE_INVENTORY.md` 已分类 |
| `MiScreenShare` 在 `03-ida` 为 0 函数 | `_re/.../03-ida/MiScreenShare` | 投屏/键鼠/通知镜像的二进制协议缺失 | 换种子重跑（`06-tools/ida_targets.txt`） |
| `MiSmartShareHost` 在 `03-ida` 有 6.2 MB 伪代码，但 `funcs/` 为 0 | `03-ida/MiSmartShareHost` | Thrift 层无函数级索引 | 已用 `strings.tsv` 提取方法面（见 [02](02-smartshare-native.md) §2.3） |
| 95 个 PC 二进制只有导出符号 | `inventory/exports_all.csv` | 底层底座（lyra/idm/dist）无伪代码 | 同上 |
| `MiSmartShare\decompiled` 的 `managed` 目录 90% 是 SDK 类型 | — | 查阅时易被噪声淹没 | 只看 13 个 `*Wrapper.cs` |

## 0.9 查阅速查

| 要查什么 | 去哪个文件 |
| --- | --- |
| asar 里有哪些文件、多大 | `E:\decompile\hyperconnect\MANIFEST.tsv` |
| HC 的 RPC 方法/事件/错误码定义 | `HyperConnect-2.0.3.566\asar\dist-electron\main.js`（搜 `packages/interconnect-contract`） |
| HC 的端点构造与拉起链 | 同上（搜 `miclaw-interconnect`、`MICLAW_INTERCONNECT_WIN32_HOST`） |
| HC 渲染层有哪些页面/组件 | `asar\dist\assets\*.js` + `dist\index.html` |
| PC 的 `smartshare.*` 方法名全集 | `03-ida/MiSmartShareHost/strings.tsv` |
| PC 各二进制的导出函数 | `_re/.../03-ida/<name>/exports.tsv` 或 `E:\decompile\MiSmartShare\inventory\exports_all.csv` |
| PC 原生模块的源文件路径 | `E:\decompile\MiSmartShare\inventory\source_paths_all.csv` |
| 某原生函数的伪代码 | `_re/.../03-ida/<name>/funcs/<ea>_<name>.c` 或 `.pseudo.c` 里搜函数名 |
| PC 管家 UI 逻辑 | `_re/.../01-managed/XiaomiPCManager*.cs`（4 537 个） |
| 两栈二进制版本差异 | `_re/.../04-diff/binary-matrix.csv` |
| 运行期管道/服务/驱动快照 | `_re/.../08-dynamic/*.csv`、`pipes-*.txt` |
| 两栈协议与功能汇总 | [01](01-hyperconnect-rpc.md) / [02](02-smartshare-native.md) / [03](03-feature-matrix.md) / [04](04-overlap-analysis.md) / [05](05-feature-checklist.md) |

## 0.10 工具链与复现

| 工具 | 位置 | 用途 |
| --- | --- | --- |
| `ida_decompile.py` | `HyperConnect-2.0.3.566\` | 单目标全量伪代码 |
| `ida_batch.py` / `run_ida_batch.sh` / `ida.log` | `hyperconnect\` | HC 侧批处理 |
| `ida_decomp.py` / `ida_decomp2.py` / `ida_decomp_resume.py` | `MiSmartShare\` | PC 侧，支持断点续跑 |
| `queue_runner.py` / `run_queue.ps1` / `targets.txt` | `MiSmartShare\` | 队列式批处理（77 个目标） |
| `extract.js` / `hex.js` / `inventory.js` / `strings.py` | `hyperconnect\` | asar 清单、十六进制、字符串抽取 |
| `inventory.cs` / `native_matrix.ps1` / `compare_files.ps1` / `coverage_scan.cs` / `hc_rpc_probe.cs` | `_re\...\06-tools\` | 程序集清单、原生矩阵、文件比对、覆盖率扫描、RPC 探针 |
| `ida_decompile_full.py` / `ida_make_index.ps1` / `ida_targets.txt` | `_re\...\06-tools\` | `03-ida` 的产出脚本 |

反编译环境：**IDA Pro 9.2**（需在 GUI 里接受过 license，否则批处理报
`License not yet accepted`）。`.i64` 数据库可直接用 GUI 打开续分析。

### 复现顺序（HC 侧）

```powershell
# 1) asar 解包（产物 = A）
npx asar extract "C:\Program Files\MI\HyperConnect\2.0.3.566\resources\app.asar" .\asar

# 2) 文件清单（产物 = A' 的 MANIFEST.tsv）
node inventory.js .\asar > MANIFEST.tsv

# 3) 原生模块反编译（产物 = native-decompiled）
idat.exe -A -S"ida_decompile.py <outdir>" <binary>
```
