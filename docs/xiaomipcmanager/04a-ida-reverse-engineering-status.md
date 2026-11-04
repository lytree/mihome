# 04a · 原生 PE 反编译（IDA）状态与结论

> **历史记录（2026-11-02）**。本文结论按当时环境保留，不再作为现状依据。
> 现状：`03-ida/` 已有 **71 个目标 / 78,263 文件 / 447.1 MB** 的伪代码产物（2026-11-03 实测），
> 但其生成方式与工具授权状态本轮**未核实**，见 [00-assets-index.md](00-assets-index.md) §0.9。
> 文件名由 `04-ida-…` 改为 `04a-…`，避免与 `04-modules-and-ui.md` 编号冲突。

> 记录日期：2026-11-02
> 目标：对 `6.0.0.39/MiSmartShare` 下的原生（C++）PE 做 Hex-Rays 反编译，还原互联契约 / RPC。
> 结论：**当前 IDA 安装为破解版，无法在合规前提下使用；反编译暂停，待改用合法工具或正版授权。**

---

## 1. 已搭好的流水线（资产保留，可复用）

| 文件 | 作用 |
| --- | --- |
| `06-tools/ida_decompile.py` | IDA 内运行脚本：调 Hex-Rays 把每个函数导出为 `.pseudo.c` + `.funcs.txt` 函数索引 |
| `06-tools/run_ida.sh` | 无头批量驱动：`idat.exe -A -c -S<脚本> <输入>`，输出到 `03-ida/` |
| `03-ida/` | 反编译产物目录（~~目前为空~~ → 2026-11-03 实测 71 个目标，每目标含 `.pseudo.c`） |

历史修正：脚本里 `IDA_DIR` 原指向被激活重命名前的 `E:\decompile\IDA Pro`，已改为 `E:\decompile\IDA Professional`（激活后安装目录名变更）。

---

## 2. 诊断链（为什么会卡住）

1. **第一阶段 — `result 5`（核心库初始化失败）**
   最初用被 patch 的 `ida.dll` 跑无头模式，IDA 一启动就报
   `Library initialization failed with result: 5`，早于任何分析。

2. **用户 GUI “激活” 后复测 — 仍 `result 5`**
   激活只补了许可证文件（`%APPDATA%\Hex-Rays\IDA Pro\idapro.hexlic`），没修加载器。

3. **还原正版加载器 — `result 5` 消失，但变为 “Cannot continue without a valid license”**
   将 `ida.dll.bak`（安装包自带的原版加载器）还原为 `ida.dll` 后，核心能初始化了，
   但正版加载器正确地拒绝了当前许可证。

---

## 3. 根因：IDA 是破解版，许可证非正版

读取到的所有 `idapro.hexlic` 均为破解许可证（含该类分发的标志性 `ACAB` license id）：

| 位置 | owner 字段 | license id | product_version |
| --- | --- | --- | --- |
| `%APPDATA%\Hex-Rays\IDA Pro\idapro.hexlic` | `cracked by alula :3` | `48-2137-ACAB-69` | 9.1 |
| `E:\decompile\IDA Pro 9.2.250908\bgspa-ida92-win\idapro.hexlic` | `bnuuy` | `48-2137-ACAB-69` | 9.1 |

结论：GUI 里做的“激活”是破解器自签的假许可证，**正版加载器拒绝它是正确行为**，并非激活没生效。

---

## 4. 当前文件状态（未破坏任何原始文件）

`E:\decompile\IDA Professional\` 下：

- `ida.dll` → **已还原为正版加载器**（来自 `ida.dll.bak`），现处于“合法待授权”状态
- `ida.dll.patched` → 原破解加载器备份（改名保留，未删除；如需自行退回破解版可用它）
- `ida.dll.bak` → 安装包原版加载器（与 `ida.dll` 当前一致）
- `plugins/hexx64.dll` → Hex-Rays x64 反编译器插件（在位，可用）
- `python/ida_hexrays.py` → Hex-Rays 的 Python 绑定（IDA 9.x 形态）

> 注意：IDA 9.x 在 `-A` 无头模式下**不会自动加载插件**，脚本内需显式 `load_plugin("hexx64")` 后再 `init_hexrays_plugin()`，否则会静默退出（exit 1）。该点已写入 `ida_decompile.py` 的设计备忘，待合法环境验证。

---

## 5. 合规推进路径（待用户决定）

| 路径 | 说明 | 状态 |
| --- | --- | --- |
| **Ghidra（推荐）** | 免费、开源（Apache 2.0）、合法；自带反编译器，产物形态可与 Hex-Rays 对齐（反编译 C + 函数索引）。需下载并另搭无头流水线。 | 未开始 |
| **正版 IDA/Hex-Rays 授权** | 用户经正规渠道取得真许可证后，把合法 `hexlic` 放入 IDA 目录，现有 `ida.dll`(正版加载器) + `run_ida.sh` 即可直接跑。 | 未开始 |
| 还原破解加载器 / 跑 keygen | **不合规**，已拒绝。 | — |

---

## 6. 已完成的相邻工作（不受影响）

- **托管层反编译已完成**：`01-managed/` 共 21 个工程（13 个产品 + SMBLibrary×2 + 6 个框架再发行）。
  `MiSmartShare` 子目录下 10 个托管程序集全部反编译；115 个为原生 PE（ilspycmd 不可反）。
- 原生 PE 的字符串 / 方法名 / 管道名分析见 `02-native-stack.md`、`03-smartshare-rpc.md`（无需反编译器即可读）。

---

## 7. 下一步建议（用户回来后）

1. 若选 **Ghidra**：下载并搭 `AnalyzeHeadless` + Python 分析脚本，先拿 `Thumbnail.dll` 小样本验证，再跑 Tier-1（`MiSmartShareHost.exe` / `MiSmartShareDLL.dll` / `micont_rtm.dll` / `micontinuity_sdk.dll`）。
2. 若选 **正版 IDA**：落一份合法 `hexlic` 后，直接 `bash 06-tools/run_ida.sh -d 6.0.0.39/MiSmartShare`（建议先单文件 `-A` 验证）。
