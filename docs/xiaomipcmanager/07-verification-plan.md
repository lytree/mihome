# 7. 未决项验证计划

本计划承接 [06-summary-report.md](06-summary-report.md) §6.6「未决项与风险」，以及
[02](02-native-stack.md) §2.8、[03](03-smartshare-rpc.md) §3.11、[04](04-modules-and-ui.md) §4.8 的缺口表。
目标是把每条"静态分析到此为止"的结论，变成**可复算、可判真伪**的动作。

## 7.0 总览：7 条未决项 × 可验证性

| # | 未决项 | 当前证据级别 | 能否静态收尾 | 需要动态 | 优先级 |
| --- | --- | --- | --- | --- | --- |
| V1 | HC 扩展屏的驱动来源（安装包 `.sys` **0** 个、`.inf` **0** 个；**屏幕扩展已于 2026-11-04 移出实现范围**：依赖驱动、存在电脑崩溃风险，暂不考虑，本项仅存证据） | **A/B**（已执行，见 [08](08-v1-v2-execution-report.md) §8.2） | **静态+非交互动态已完成 → 判定收敛**：包内 0 个 `.inf/.cat` + 原生 85/JS 1667 全 0 + 运行期驱动/设备零变化 + HC 侧无任何安装 API → **H1/H2 排除、H4（电脑管家侧实现）为唯一实现方** | 否（`HC-only` 闭环随移出取消） | ~~P0~~ **已移出范围** |
| V2 | PC `mi_pc_iot_thrift` 的服务端进程 | **A/B**（已执行，见 [08](08-v1-v2-execution-report.md) §8.3） | **已完成 → 关闭**：555+85+142 个二进制穷举，该管道只存于托管代码，运行期不存在 → "客户端孤儿端点" | 否 | ~~P0~~ **已关闭** |
| V3 | `MiScreenShare.exe` 体积翻倍（12.15→25.70 MB） | **A**（已跑 PE 节表） | **已完成**（99% 的增量在 `.rsrc`，代码段仅 +6%） | 否 | **P1** |
| V4 | PC `MiSmartShareDLL.dll` 无版本资源 | **A**（已跑资源目录） | **已完成**（`RT_VERSION` 确实不存在） | 否 | P2 |
| V5 | 功能等价性（方法名 ≠ 行为一致） | A/B | 否（只能达成"契约级对齐"） | **必须**（真实调用） | **P0（L1 已关闭）** |
| V6 | 273 个方法的 `params`/返回结构（原写"约 40%"） | A | **已完成（见 [09](09-v5-v6-v7-execution-report.md) §9.2）**：177/273 有方法名字面量、120 带参数键、56 带返回解析 | 否 | **P1（已完成）** |
| V7 | 事件负载字段、`xpmcli` 语法、`*Wrapper` 映射、WebView 路由、`SvrCModule`/subtitle、`XiaomiClipboard` 订阅 | A/B/C | **已完成 6/6（见 [09](09-v5-v6-v7-execution-report.md) §9.3）** | 否 | **P2（已完成）** |

> **结论（2026-11-01 三轮执行后更新）**：7 条里 **V2 已执行并关闭**、**V3/V4 已在起草阶段一并跑完**（见 §7.9）、
> **V1 已完成静态 + 非交互动态 + 交互触发尝试**（H1/H2 排除，H4 收敛为唯一实现方）、
> **V5 的 L1（方法面/错误码）已关闭**（26/27 一致，1 条 `system.*` 偏差）、
> **V6 已精确化**（177/273 有字面量）、**V7 六个子项全部完成**（见 [09](09-v5-v6-v7-execution-report.md)）。
> 实际剩余只有 **V5 的 L2（行为级，需真机）** 与 **V1 的 `HC-only` 闭环确认（可选）**。
> 执行明细：[08](08-v1-v2-execution-report.md)（V1/V2）、[09](09-v5-v6-v7-execution-report.md)（V5/V6/V7）。

---

## 7.0.1 前置门禁：安装目录已漂移，用本地快照兜底（P-1）

本计划起草时做了一次**基线校验**，发现电脑管家安装目录已与盘点基线不一致（`_re/XiaomiPCManager/00-index/install-drift.csv`）：

| 项 | 基线（`files.csv`） | 当前磁盘（`C:\Program Files\…`） | 结论 |
| --- | ---: | ---: | --- |
| 文件数 | **4410** | **93** | 4317 个缺失、1 个尺寸变化、0 个新增 |
| 关键缺失 | `XiaomiPCManager.dll`、`MiSmartShare/MiSmartShareHost.exe`、`MiSmartShare/MiScreenShare.exe`、`MiSmartShare/Drivers/`、`dist/` | — | **静态 V3/V4 与动态 P0-c 都失去对象** |
| HC 侧 | 6439 文件 | 完好（`hyperConnect.exe`、`native-interconnect/manifest.json` 均在） | 无需复原 |

**但同一轮校验中找到了现成的兜底快照**：`_re/XiaomiPCManager/6.0.0.39/`（4410 文件 / 1348.2 MB，
与 `files.csv` 的体积合计完全一致）。对它跑同一门禁（`install-drift-snapshot.csv`）：

| 项 | 结果 |
| --- | --- |
| 文件数 | 4410 / 4410 |
| `present` | **4409** |
| `resized` | **1** —— `MiSmartShare/storage.lyra`（996 → 8664 B） |
| `missing` | **0** |

> `storage.lyra` 是运行时状态文件（`lyra_*` 分布式文件族的数据落盘），随运行时间增长属**正常可变数据**，
> 不是构建产物差异。→ **P-1 可判定为"已由 R2 满足"：静态分析对象齐全，V3/V4 无需重装即可执行**
> （本计划 §7.9 的实测就是在这个快照上跑的）。动态项（V1/V2/V5）仍要求一台**装过产品**的快照机。

```powershell
# 门禁：两个根都跑，snapshot 的那份才是静态分析的依据
pwsh -File _re/XiaomiPCManager/06-tools/verify_install.ps1                  # 装机的真实目录
pwsh -File _re/XiaomiPCManager/06-tools/verify_install.ps1 `
  -InstallRoot "f:\Code\Dotnet\MiHome\_re\XiaomiPCManager\6.0.0.39" `
  -Out "_re\XiaomiPCManager\00-index\install-drift-snapshot.csv"
# 判据：snapshot 的 present ≥ 4409 且 missing = 0 才能开静态阶段
```

复原选项（按优先级）：

| 选项 | 做法 | 备注 |
| --- | --- | --- |
| **R2（已满足）** | 用本地快照 `_re/XiaomiPCManager/6.0.0.39/` 作为**静态分析根** | 4409/4410 命中；仅 `storage.lyra` 尺寸不同 |
| R1 | 用 `6.0.0.39` 原始安装包重装到快照机（先 `snapshot-A`） | 需要同版本安装包；装完再跑门禁 |
| R3 | 只补关键二进制（`MiSmartShareHost.exe`、`MiScreenShare.exe`、`MiSmartShareDLL.dll`、`xpmcli.exe`、`Drivers/`） | 够支撑 V3/V4/V5-PC；`dist/` 与子应用可暂缺 |

> 复原后**重新生成一次清单**（`inventory.cs`）并与旧基线做 diff：若 sha256 不一致，说明拿到了不同构建，
> 文档中的版本类结论需要按新基线重写（属 A 级证据变化）。
> 另：`_re/` 被仓库根 `.gitignore` 忽略，快照**不入库**，换机器需重新落地（把目录拷到同一相对路径即可）。

---

## 7.1 前置原则与安全边界

| 项 | 约束 |
| --- | --- |
| 环境 | **专用 Windows 11 虚拟机 + 快照**（分析前 `snapshot-A`，装完 `snapshot-B`），不触碰生产机 |
| 网络 | 首次安装与登录按需联网；**动态观测阶段断网**（阻断遥测/OTA 对证据的污染） |
| 权限 | 仅用本机管理员做"观测"（Procmon/驱动目录 diff）；**不做**签名绕过、不做授权绕过、不改动官方二进制 |
| 只读 | 静态侧继续只读原安装目录；动态侧只读取 `%SystemRoot%` 与注册表，不写入 |
| 数据留存 | 动态产物落 `_re/XiaomiPCManager/08-dynamic/`（新建，已被 `_re/` 的 `.gitignore` 覆盖，不入库） |
| 合规 | 用途限定为**互操作研究**（重写 `MiHome.Interconnect` 的契约与兼容性验证）；不重分发、不剥离版权信息、不上传样本 |

> 单机同时装 PC 6.0.0.39 与 HC 2.0.3.566 会造成**管道/服务互相干扰**（两者都用 `MiSmartShare` 族文件），
> 因此 **V1/V2/V5 必须各用独立快照**，一次只装一个产品。

---

## 7.2 阶段划分

| 阶段 | 内容 | 依赖 | 工作量 | 状态 / 产出 |
| --- | --- | --- | --- | --- |
| **P-1（环境复原）** | 跑 `verify_install.ps1` 门禁；静态对象用本地快照兜底 | 无（快照已在本地） | ~~0.5~~ **0** | **✅ 已满足**：`install-drift-snapshot.csv`（4409 present / 0 missing） |
| **P0-a（静态收尾）** | V1 静态穷举、V2 全量字符串、V3 字符串层预判 | 无（现有 `_re` 产物） | ~~0.5~~ **0** | **✅ 已完成（2026-11-01）**：`08-static/v1-hc-panel-scan.csv`、`v2-{keyword,pipe-owner,pipe-const,iot-owner}-scan.csv`，见 [08](08-v1-v2-execution-report.md) §8.2–8.3 |
| **P0-b（动态观测 1：HC）** | V1 驱动来源、V5 契约实测（HC 侧） | HC 快照 | ~~1.0~~ **0.5** 人日 | **◐ 已做完本机可做部分**：驱动仓库哈希比对 + PnP + 三态快照 + RPC 探针（[08](08-v1-v2-execution-report.md) §8.1–§8.2.4）；剩 `HC-only` 快照机的**闭环确认**（可选） |
| **P0-c（动态观测 2：PC）** | V2 管道持有者、V5 契约实测（PC 侧） | PC 快照（P-1 静态部分已满足） | ~~1.0~~ **0.5** 人日 | **✅ 本机可做部分完成**：运行时管道枚举（422 条）+ 字符串级宿主归属（R-9）+ **V5 三目标负向探针**（native/rewrite/mock，26/27 一致，[09](09-v5-v6-v7-execution-report.md) §9.1）；剩 L2 真机行为段与可选 `handle64` 归属 |
| **P1** | ~~V3 节表对比~~（§7.9 已完成）、V6 params 覆盖度 | P0-a | ~~1.0~~ **0** | **✅ 已完成**：`sections.csv`、`params-coverage.csv`（346 行）+ `params-coverage-cli-vs-decompile.csv`（[09](09-v5-v6-v7-execution-report.md) §9.2） |
| **P2** | ~~V4~~（§7.9 已完成）、V7 六个子项 | P1 | ~~2.0~~ **0** | **✅ 已完成 6/6**：`event-fields.csv`、`wrapper-methods.csv`、`webview-routes.csv`、`svrc-inventory.csv`、`clipboard-subscriptions.csv`、`07-data/xpmcli-commands.csv`（[09](09-v5-v6-v7-execution-report.md) §9.3） |

**合计约 1.0 人日**（原估 4.5 → 3.3 → 1.0：V3/V4/P0-a/P1/P2 全部跑完，V5 的 L1 段也在本机完成）；
另计 **0.5 人日**用于建两台动态快照机（`HC-only` / `PC-only`）。2026-11-01 三轮执行后，真正剩余的只有
**V5 L2 行为段（需真机，~0.5）+ V1 `HC-only` 闭环（可选，~0.3）**。

---

## 7.3 逐项验证方案

### V1｜HC 扩展屏驱动来源（P0）

> **本能力已移出实现范围（2026-11-04），以下为逆向证据，V1 不再执行。**
> 产品判断先行：屏幕扩展要加载 / 依赖 UMDF / IddCx 虚拟显示驱动，存在引发电脑崩溃（蓝屏）的风险，
> 本项目不承担这类风险，暂不考虑；技术事实是 HC 只有 `openNativePanel{panel:"padExtension"}` 未实现桩，
> 真实落地要由电脑管家安装驱动。下面的步骤与判据只保留为回溯依据。

**假设候选**：H1 运行期从云端下载并安装驱动；H2 使用 Windows `Indirect Display`/`IddCx` 用户态驱动（**包内应有 `.inf`+`.cat`+`.dll`**）；H3 扩展屏实际走**纯用户态镜像**（不装驱动，只做窗口级副屏）。

> **口径修正（重要）**：PC 侧的扩展屏驱动 `MiSmartShare/Drivers/Display/` **没有 `.sys`**，
> 只有 `VirtualDisplayDriver.dll`(91 KB) + `.inf` + `.cat`。`VirtualDisplayDriver.inf` 原文已读（A 级）：
> `UmdfLibraryVersion=2.25.0`、`UmdfExtensions=IddCx0102`、`AddService=WUDFRd`、`UpperFilters=IndirectKmd`
> → **UMDF 间接显示驱动**（详见 [02](02-native-stack.md) §2.7）。
> 所以**判据应以 `.inf`/`.cat`/`.dll` 为准，`.sys` 计数是辅助**；只看 `.sys` 会得出"PC 也没驱动"的错误结论。

**步骤 1（静态，P0-a）**

```powershell
# 1) 包内有无驱动/安装描述类文件（用已有清单，不用解包）
Import-Csv _re/XiaomiPCManager/04-diff/hyperconnect-index/files.csv |
  Where-Object { $_.ext -in @('.sys','.inf','.cat','.mui','.dll') -and $_.rel -match 'native-interconnect' } |
  Group-Object ext | Format-Table Name,Count
# 已跑：native-interconnect 内 .sys=0 / .inf=0 / .cat=0；全包唯一 .cat 是 resources/python-win/python.cat

# 2) 关键字的**按二进制定位**（不要只统计总数）
Get-ChildItem "_re/XiaomiPCManager/04-diff/strings-hyperconnect" -Filter *.strings.txt |
  Select-String -Pattern 'IddCx|WUDF|install_driver|pnputil|CreateService|\.sys|\.inf|VirtualDisplay|driver_url|driverUrl|ota' |
  Select-Object -First 200
```

**已跑（首轮静态预判，P0-a 的一半）**：对 `strings-hyperconnect/` 全部 9 个字符串文件逐关键字计数：

| 关键字 | HC 侧命中 |
| --- | ---: |
| `IddCx` / `WUDF` / `install_driver` / `pnputil` | **0 / 0 / 0 / 0** |
| `VirtualDisplay` / `driverUrl` / `driver_url` | **0 / 0 / 0** |
| `SetupCopyOEMInf` / `UpdateDriverForPlugAndPlayDevices` / `DiInstallDriver` | **0 / 0 / 0** |
| `CreateService` | 8（全部是 **服务**而非驱动：`syswrapper::BleServiceProvider::OnCreateServiceProvider`、`CreateService failed (%d)`、`CreateServiceW`、`createServiceCheckerBusiness`） |

→ 原生侧没有任何"装驱动/装 INF"的迹象（连 `pnputil` 都没有）。**H2 的"包内自带 `.inf`+`.cat`"形态排除**
（但"运行期下发一个 IddCx 驱动"仍属 H1 的子情形，动态阶段需同时观察**是否落盘**与**落的是什么**）；
剩下 H1（云端下发）与 H3（纯用户态镜像）。

**已执行（2026-11-01，详见 [08](08-v1-v2-execution-report.md) §8.2）**

| 层 | 执行内容 | 结果 |
| --- | --- | --- |
| 静态 1 | HC 原生 **85 个** `.exe/.dll`（新工具 `scan_keywords.cs` 全量扫） | 驱动关键字 **0 命中** |
| 静态 2 | HC **1667 个** js/cjs/mjs/json（`_re/HyperConnect/02-js`；该模块树 2026-11-04 重建未包含，记录保留，待验证） | 驱动关键字 **0 命中** |
| 静态 3 | `openNativePanel` / `padExtension` 定位 | `win32/MiSmartShareDLL.dll`（7 / 3 处）→ 面板由**原生栈**提供 |
| 动态 1 | 本机驱动仓库（`pnputil /enum-drivers` + `FileRepository`） | 5 个 Xiaomi 包，16 个文件全部 `IDENTICAL` 于 PC 快照 `Drivers/` → **驱动来自电脑管家，不是 HC** |
| 动态 1b | 驱动包与产品目录的 `CreationTime` 时间线 | 5 个包落盘于 **11-01 14:02**（PCManager 安装目录创建 14:00:53 之后 70 秒）；HC 装于 **10-28**，当日**未落任何驱动包** → 进一步坐实"HC 不自装" |
| 动态 2 | `Get-PnpDevice -Class Display` | 无 Xiaomi 显示设备节点（只有 MuMu / OrayIdd / AMD / NVIDIA） |
| 动态 3 | HC 进程 | 只有 `MiPcContinuityService`(x86) + `micont_service`；`hyperConnect.exe` 未运行 |
| 动态 4 | **交互段三态快照**（`b1` 16:18 → 启动 HC → `b2` 16:19 → `b3` 16:29） | drivers 485→485、DriverStore 835→835、PnP 249→249、`pnputil` 1121 行不变、`setupapi.dev.log` 偏移 3,259,439 **不变** → **GUI 启动期零驱动动作** |
| 动态 5 | `hc_rpc_probe.cs`（4 次会话） | `hello`/`ping` 正常；5 个 `interconnect.*` 全 `-32601`；`system.getRemoteScreenAccessStatus` → `-32603`（仅原生 SDK 客户端） |
| 动态 6 | 设备能力位 + 原生实现 | 在线平板 `padExtension:false`（UI 按钮置灰）；HC `MiSmartShareDLL.dll 1.2.0.34` 里 `openNativePanel padExtension not implemented yet` |

**判定更新（收敛）**：H2 排除不变；**H1 也排除**（HC 侧 85 原生 + 1667 JS 里没有 `pnputil`/`devcon`/`SetupCopyOEMInf`/`DiInstallDriver`，
运行期零落盘，且扩展入口是"未实现"桩）；H3 仅适用于 HC 的镜像/投屏（`libmirror.dll`），**不适用于"屏幕扩展"**；
**H4 → 电脑管家是扩展屏的唯一实现方**：安装期 `pnputil /add-driver …VirtualDisplayDriver.inf /install`（14:02:03）
+ `devcon install …Root\XiaomiBusEnumerator`（14:02:01），运行期 `VirtualDisplay.dll` 的 `SwDeviceCreate` ×2
与 `MiSmartShareDLL.dll` 的 `SetDisplayConfig` ×14（见 [08](08-v1-v2-execution-report.md) §8.2.4 发现 2/4）。

残余验证（**可选闭环，本机不具备条件**）：在 `HC-only` 快照机 + 支持平板扩展的平板上点开"平板扩展"，
预期是"不可用/提示安装电脑管家"且 `drivers`/`pnputil` 零新增；若真出现新增驱动包 → H1 复活（须同时抓 `setupapi.dev.log` 与 Procmon）。
卡点与人类可执行清单见 [08](08-v1-v2-execution-report.md) §8.2.4 的 K1–K6 与该节末尾。

**步骤 2（动态，P0-b）**——已执行（本机可做部分），剩下的是快照机上的**闭环确认**

```powershell
# 观测前快照（管理员）
Get-ChildItem "$env:SystemRoot\System32\drivers" -File |
  Select-Object Name,Length,LastWriteTime |
  Export-Csv _re/XiaomiPCManager/08-dynamic/drivers-before.csv -NoTypeInformation
pnputil /enum-drivers > _re/XiaomiPCManager/08-dynamic/pnputil-before.txt
```

Procmon 过滤器（三个，逐个跑）：

| 过滤器 | 值 | 目的 |
| --- | --- | --- |
| `Path` | 包含 `\System32\drivers\` | 谁往驱动目录写文件 |
| `Path` | 以 `.inf` 或 `.cat` 结尾 | 驱动安装包落盘 |
| `Operation` | `CreateFile` + `Path` 包含 `\pipe\` | 顺带采集 HC 的管道使用（供 V5） |

操作路径：HC 界面 → 设备卡片 → "开启屏幕扩展"，等待状态从 pending → active。
**前提**：该平板的能力位 `padExtension` 必须为 `true`（否则按钮置灰、无法发起，见 [08](08-v1-v2-execution-report.md) §8.2.4 K1）。
结束后 `pnputil /enum-drivers` 再导一份，`diff` 前两份；同时 `Get-ChildItem` 按 `LastWriteTime -gt 操作开始时间` 过滤。

**成功判据（按 2026-11-01 收敛后的判定改写；屏幕扩展移出后仅作历史判据）**

| 结果 | 判定 | 回写 |
| --- | --- | --- |
| 界面提示"未实现/失败"并回退到 Windows 显示设置，且 drivers/INF **无新增** | **H4 闭环**（HC 无扩展屏实现，委托给电脑管家） | 05 §5.6「扩展屏」行标 ❌、06 §6.6 关闭该项（均已回写；该项 2026-11-04 移出范围） |
| drivers/INF 出现新增条目，且能反查到来源 URL/缓存路径 | **H1 复活**（与当前 A/B 级结论冲突，需重判；镜头已不做，不会执行） | 02 §2.7 与 05 §5.6 改 ✅（不再执行） |
| 无新增，但 Procmon 见 `IddCx`/WUDF 用户态句柄创建、且副屏为窗口级 | H3（纯用户态镜像；镜头已不做，不会执行） | 05 §5.6 保持 ◐，补注"驱动由外部提供"（不再执行） |

> 风险：安装驱动可能触发系统重启/蓝屏 → 只用快照机；若需重启，先记录再回滚。
> 屏幕扩展（2026-11-04 移出实现范围）：正是这条"驱动可能触发蓝屏"的风险让本能力不做，上述步骤不再执行。

---

### V2｜PC `mi_pc_iot_thrift` 服务端（P0）—— **✅ 已完成并关闭，结论：客户端孤儿端点**

**现状**：托管侧有 `IotService` 调用点；采样的 15 个原生二进制里没有该字符串；`MiSmartShareHost.exe` 只监听 `xpm2_mi_smart_share_host_thrift_v1`。

**步骤 1（静态，P0-a）**：把 `MiSmartShare/` 下 **214 个原生项全量**做"关键字扫描"（不落盘全文，避免 200 MB 级文本）：

```powershell
# 复用 strings.cs 的提取逻辑，但只输出命中行
$bins = Import-Csv _re/XiaomiPCManager/02-native/native-inventory.csv |
  Where-Object { $_.rel -match '\.(exe|dll)$' }
# 逐二进制：dotnet run strings.cs -- <临时目录> <bin>，然后立即 Select-String 命中再删临时文件
```

关键字：`mi_pc_iot_thrift`、`mi_pc_business_thrift`、`iot.`、`IotService`、`xpm2_`。

**已执行（2026-11-01，详见 [08](08-v1-v2-execution-report.md) §8.3）**

改用一次到位的 `06-tools/scan_keywords.cs`（ASCII + UTF-16LE 双编码、不落字符串文件，直接出 CSV）：

```powershell
dotnet run _re/XiaomiPCManager/06-tools/scan_keywords.cs -- "_re\XiaomiPCManager\08-static\v2-pipe-owner-scan.csv" `
  "pc:_re\XiaomiPCManager\6.0.0.39" "hc:C:\Program Files\MI\HyperConnect\2.0.3.566\resources\native-interconnect" `
  "miservice:C:\Program Files (x86)\Timi Personal Computing\MiService\4.1.1.726" `
  -- "mi_pc_iot_thrift" "mi_pc_business_thrift" "mi_pc_service_thrift" "mi_pc_ui_service_thrift" "IotService" "xpm2_"
```

| 管道常量 | 原生命中 | 运行时 |
| --- | --- | --- |
| `mi_pc_business_thrift` | `XiaomiHost.exe` | ✅ |
| `mi_pc_service_thrift` | `XiaomiHost.exe`、`XiaomiService.exe` | ✅ |
| `mi_pc_ui_service_thrift` | `XiaomiService.exe` | ✅ |
| **`mi_pc_iot_thrift`** | **0**（仅 `XiaomiPCManager.dll`/`XiaomiClipboard.dll` 的 UTF-16 字面量） | ❌ |
| `mi_pc_remotecontrol_thrift` / `mi_pc_business_event_thrift` | **0**（同上，仅常量） | ❌ |
| `xpm2_mi_smart_share_host_thrift_v1` | `MiSmartShareHost.exe` | ❌（宿主已退出） |

扫描总量：PC 快照 **555** + HC 原生 **85** + `MiService 4.1.1.726` **142** = 782 个二进制。
`MiService` 命中 0 → 排除"IoT 服务在另一款 MI 产品里"。

**结论（关闭）**：`mi_pc_iot_thrift` 在本产品**只有客户端端点，没有服务端实现**；运行期不创建该管道，
`IotService` 连不上就走 `timeout`/`failed` 分支（日志串已确认）。与"按需创建"不同——**已穷举证明不存在**。

**步骤 2（动态，P0-c）**：管道持有者精确定位（本机无 `handle64.exe`，本次未做；不影响结论）。

---

### V3｜`MiScreenShare.exe` 体积翻倍（P1，纯静态）—— **✅ 已完成，结论：资源膨胀，非能力扩充**

**做法**：PE 节表对比（判断增长发生在代码段还是资源段），再叠符号族计数。
`dumpbin` 不在 PATH，改用自写的 `06-tools/pe_probe.cs`（`PEReader` + 资源目录解析 + 节熵，见 §7.4）。

```powershell
dotnet run _re/XiaomiPCManager/06-tools/pe_probe.cs -- "_re/XiaomiPCManager/08-static" `
  "pc:_re/XiaomiPCManager/6.0.0.39/MiSmartShare/MiScreenShare.exe" `
  "hc:C:\Program Files\MI\HyperConnect\2.0.3.566\resources\native-interconnect\win32\MiScreenShare.exe"
# 产出 08-static/sections.csv（side,file,section,vsize,rawsize,entropy）
```

**实测节表**（`raw` = 文件内实际占用字节）：

| 节 | PC（12.74 MB） | HC（26.95 MB） | 增量 | 解读 |
| --- | ---: | ---: | ---: | --- |
| `.text`（代码） | 1,922,560 | 2,041,344 | **+118,784（+6.2%）** | 代码量基本持平 |
| `.rdata` | 559,104 | 584,192 | +25,088（+4.5%） | 只读数据持平 |
| `.data` | 70,656 | 71,680 | +1,024 | — |
| `.pdata` | 89,088 | 90,624 | +1,536 | — |
| **`.rsrc`（资源）** | **10,075,648** | **24,133,632** | **+14,057,984（+139.5%）** | **占比 98.9% 的增量在此** |
| `.reloc` | 14,848 | 14,848 | 0 | — |
| 合计 | 12,743,256 | 26,947,672 | +14,204,416 | — |

**资源类型（资源目录第 1 层）**：

| 侧 | 资源类型 |
| --- | --- |
| PC | 自定义 `JSON`、自定义 `ZIPRES`、`ICON(3)`、`STRING(6)`、`GROUP_ICON(14)`、`VERSION(16)`、`MANIFEST(24)` |
| HC | 同上 + **`RCDATA(10)`**；`.rsrc` 熵 7.746（PC 7.952，两者都是压缩数据） |

**符号族计数**（既有字符串文件，`Select-String -AllMatches`）：

| 族 | PC | HC | 差 |
| --- | ---: | ---: | --- |
| `screencast` | 14 | 15 | +1 |
| `player` | 12 | 13 | +1 |
| `pipe` | 68 | 77 | +9 |
| `onetrack` | 50 | 50 | 0 |
| `mirror` | 122 | 132 | +10 |
| `capture` | 4 | 4 | 0 |
| `video` | 99 | 116 | +17 |
| `decoder` | 28 | 32 | +4 |
| `avcodec` / `encoder` | 20 / 2 | 21 / 2 | +1 / 0 |

**判定**：`.text` 只 +6.2%、符号族全部个位数差异，而 `.rsrc` 涨了 **14 MB（2.4×）**
→ **H2 命中**：体积翻倍来自**内嵌资源（`ZIPRES`/`RCDATA` 压缩包）**，不是代码或能力扩充。

> 这同时解释了两件事：(a) 06 §6.2.3 的 "2.1×（未决）" 可以改成"资源膨胀"；
> (b) HC 侧体积大但**代码能力并未增加**，与 README 结论速览第 3 条（能力做减法）**不矛盾**。
> **残留子问题（可选，V3-b）**：`ZIPRES`/`RCDATA` 里装的是什么（解包对比）—— 若关心"HC 是否内置了额外前端/模型资源"，
> 可把资源节按 offset 导出后用 7-Zip 展开；不影响当前结论。

---

### V4｜PC `MiSmartShareDLL.dll` 版本对齐（P2，纯静态）—— **✅ 已完成，结论：确实没有版本资源**

1. 资源目录穷举（`08-static/pe-resources.csv`）：

| 侧 | 资源类型 | `FileVersionInfo` |
| --- | --- | --- |
| PC | 自定义 `JSON`、自定义 `TXT`、`ICON(3)`、`GROUP_ICON(14)`、`MANIFEST(24)` —— **没有 `VERSION(16)`** | 空（`FileVersion` / `ProductVersion` 都取不到） |
| HC | 同上 + **`VERSION(16)`** + `STRING(6)` | `1.2.0.34` / `1.2.0.34` |
| （旁证）PC `MiSmartShareHost.exe` | `VERSION(16)`、`MANIFEST(24)` | `6.0.0.39` / `6.0.0.39` |

2. 结论：PC 版 DLL **资源目录里根本没有 `RT_VERSION`**，不是提取失败 → 关闭为
   **"不可判定版本，已穷举资源目录"**，不再需要用字符串回溯作为主要证据。
3. 回写：在 [02](02-native-stack.md) §2.8 把该项从"未决"改为"已确认无版本资源（A 级：PE 资源目录）"。

---

### V5｜功能等价性（P0，唯一必须动态的项）

**分层**：把"等价"拆成两层，只有第一层能静态收尾。

| 层 | 内容 | 手段 | 现在能到哪 |
| --- | --- | --- | --- |
| L1 契约级 | 方法名 / 参数名 / 返回字段 / 错误码 / 事件名 | 静态（已做 60%）+ 真实调用探针 | 可到 ~95% |
| L2 行为级 | 同一操作在两端产生的副作用是否一致（如"响铃"是否真的响） | 只能在真机上按用例表执行 | 需人工用例 |

**HC 侧探针**（复用仓库已有的 `src/MiHome.Interconnect`，不重写协议）：

- `Client/InterconnectClient.cs` 已封装 typed 方法（`HelloAsync` / `PingAsync` / `ListDevicesAsync` / `GetPlatformStatusAsync`…），
  底层帧编解码见 `FileTransferCodec.cs`；`MockInterconnectServer.cs` 可**先离线跑通探针脚本**，再连真实宿主。

1. 先在本机用 `MockInterconnectServer` 跑一遍探针（验证探针自身无 bug，**不需装 HC**）；
2. 在 HC 快照机确认 `\\.\pipe\miclaw-interconnect-<md5(当前用户名)>` 存在；
3. 用 `InterconnectClient` 连接，先 `HelloAsync`（`system.handshake`），再按
   [../hyperconnect/03-interconnect-rpc.md](../hyperconnect/03-interconnect-rpc.md) §3.2 的 **50 个 `interconnect.*` 常量**
   （其中 **45 个**在原生 `MiSmartShareDLL.dll` 里能 grep 到，清单见 `07-data/hyperconnect-interconnect-names.txt`）
   做**只读探测**（`listDevices`、`getFeatureSettings`、`checkEnv`、`getRecentApps` 等）；
   写类方法（`sendFileTransfer`/`removeDevice`/`requestHotspot`）**只发非法参数**验证错误码，不产生真实副作用；
4. 记录 `{method, result|error.code, latency}` → `08-dynamic/hc-probe.csv`。

**PC 侧探针**（两条路，先易后难）：

| 路线 | 做法 | 优点 / 限制 |
| --- | --- | --- |
| 路线 A（推荐） | 复用 `xpmcli.exe`（快照根 1.33 MB）的 CLI 白名单（38 条）做黑盒探针：`xpmcli <command> --json`，逐条记录返回 JSON | 不用实现 Thrift 客户端；只能覆盖白名单 |
| 路线 B | 用 `Thrift.dll` 0.24 + `AsyncNamedPipeTransport`（源码已在 `01-managed/…/XiaomiPCManager2.Interop.Rpc/AsyncNamedPipeTransport.cs`，与 `MiSmartShareHostRpcClient.cs` 同款用法）写最小客户端，调 `UiBusiness.InvokeJson("Invoke", json)` | 覆盖 273 个方法；需自行还原 `params`（依赖 V6） |

**成功判据**（任一端跑通即视为 V5 关闭到 L1）：

| 指标 | 门槛 |
| --- | --- |
| 方法可调用率 | HC ≥ 45/50、PC ≥ 30/38（白名单）返回非 `TRANSPORT_ERROR` |
| 错误码一致性 | 非法参数返回的 `error.code` 落在已知集合（`InterconnectErrors` 12 个 / PC 4 个 `CLIENT_*`） |
| 参数覆盖率 | 与 V6 的 `params-coverage.csv` 对齐，剩余缺口列为"未探明" |

> **不做**：不发送真实文件、不触发响铃/移除设备、不改特性开关 —— 只读 + 非法参数。

**已执行（2026-11-01，见 [09](09-v5-v6-v7-execution-report.md) §9.1）**

| 项 | 结果 |
| --- | --- |
| 工具 | `06-tools/v5_write_probe.cs`，27 条负向用例，三目标（native / rewrite / mock） |
| 原生侧 | **24 条 `interconnect.*`（23 条写类 + `checkEnv` 只读对照） 全部 `-32601`**；`hello`/`ping` 正常；`system.*` 回 `-32603`（仅原生 SDK） |
| 重写侧 | **26/27 与原生一致**（`outcome`+`errorCode`）；唯一偏差：`system.getRemoteScreenAccessStatus` 重写回 `-32601`（未做来源校验） |
| Mock 侧 | 写类语义基本对齐 09 文档实测；已知偏差 2 条：非 hex `deviceId` 不报 `Invalid deviceId format`、`openNativePanel` 对未知面板返回 accepted |
| 成功判据 | **L1 达成**（错误码一致率 96.3%）；**L2（真实副作用）需真机** |

---

### V6｜`params` / 返回结构覆盖度（P1，纯静态）

**做法**：从反编译源码里抽"方法名常量 → 紧邻的 `JsonObject`/`JsonNode` 构造"，自动生成覆盖表：

```powershell
# 1) 方法名字面量（补采拼接串：匹配 "smartshare." + "xxx" 形式）
Get-ChildItem _re/XiaomiPCManager/01-managed -Recurse -Filter *.cs |
  Select-String -Pattern '"(smartshare\.[a-zA-Z0-9_.]+)"' -AllMatches |
  ForEach-Object { $_.Matches } | ForEach-Object { $_.Groups[1].Value } |
  Sort-Object -Unique > _re/XiaomiPCManager/07-data/methods-regex.txt

# 2) 参数构造点：方法名附近 N 行内出现 new JsonObject / ["key"] = 的行号
```

产出 `08-static/params-coverage.csv`（`method, hasParams, hasResultParser, sourceFile, line`），
用于把 [03](03-smartshare-rpc.md) §3.11 的"约 40%"换成精确百分比，并驱动 V5 路线 B 的最小可用参数集。

**已执行（2026-11-01，见 [09](09-v5-v6-v7-execution-report.md) §9.2）**：工具 `06-tools/coverage_scan.cs --mode methods`；
实际列比计划多两列（`paramKeys`、`paramForm`、`resultHints`），共 346 行调用点。结果：

| 指标 | 数值 |
| --- | --- |
| 有方法名字面量的方法 | **177 / 273（64.8%）** |
| 其中带参数键 | **120（44.0% / 273）** |
| 其中带返回解析 | **56（20.5% / 273）** |
| 交叉验证 | 用 `xpmcli help` 的官方 schema 对 19 个方法做参数级比对：一致 7、CLI 更全 3、**键名冲突 4**（`netcollab.*` 的 `deviceId` vs `devId`）、两边无参 6 |

---

### V7｜P2 覆盖度补全（各子项独立，可并行）

| 子项 | 做法 | 判据 | 回写 |
| --- | --- | --- | --- |
| 事件负载字段 | 同 V6 手段，抽 `OnCallbackEvent` 分支里的 `params[` 取值 | 覆盖率 ≥ 70% | 03 §3.6 |
| `xpmcli.exe` 语法 | 只跑 `xpmcli --help` / `xpmcli help <cmd>`（不执行业务），记录 usage | 38 条命令的 usage 全采 | 03 §3.8 |
| 33 个 `*Wrapper` ↔ 方法映射 | 在 `MiSmartShareClrWrapper` 反编译树里按类→字符串常量聚类 | 每个 Wrapper 至少 1 个方法名 | 04 §4.6 |
| WebView 路由 | 从 `dist/static/js/main.js` 抽路径字面量 × `JsMethodDefine` 327 方法做关联 | 页面 ≥ 10 个 | 04 §4.4 |
| `SvrCModule.dll` / subtitle | 仅补"文件 + 字符串 + 依赖"，不做反汇编（成本过高） | 归类完成 | 04 §4.6 标注"未反汇编" |
| `XiaomiClipboard` 订阅 | 反编译 `SmartShareRpcClient` 的 `subscriptions` 数组 | 清单完整 | 04 §4.8 |

**已执行（2026-11-01，见 [09](09-v5-v6-v7-execution-report.md) §9.3）**——六个子项全部完成，但 3 条判据需按实测修正：

| 子项 | 实测结果 | 判据修正 |
| --- | --- | --- |
| 事件负载字段 | 157 事件 / 20 族，**69 有字段**、88 无负载 | "≥70%" 的分母应剔除无负载事件（剔除后 69/69） |
| `xpmcli` 语法 | **21 条命令 / 19 RPC / 13 参数名 / 8 readonly + 13 exclusive** | "38 条"是映射表行数，**不是 CLI 命令数** |
| `*Wrapper` 映射 | **125 个 `*Wrapper.cs`**（37 class/58 enum/18 struct/12 interface），37 class 共 273 成员；**`"smartshare.*"` 字面量 = 0** | "每个 Wrapper 至少 1 个方法名"不成立，改为"类名→域"映射（55/125） |
| WebView 路由 | 18 常量 / **7 顶层路由** / 14 个 `?tab=` | "页面 ≥10" 仅在把 tab 计入时成立（7+14=21 个可寻址视图） |
| `SvrCModule` / subtitle | 14 个对象归类；subtitle 托管部分 43 个 `.cs` | 达成（明确不反汇编） |
| `XiaomiClipboard` 订阅 | 9 条订阅 + 16 个 RPC（字段是 snake_case） | 达成 |

---

## 7.4 工具与样本准备

| 类别 | 清单 | 用途 |
| --- | --- | --- |
| 观测 | **Process Monitor 4.x**、Process Explorer / `handle64.exe`、`pnputil`、`Get-PnpDevice`、`Get-ChildItem \\.\pipe\` | V1 驱动落盘、V2 管道持有者 |
| 静态 | `ilspycmd` 11.x、自写 `06-tools/pe_probe.cs`（节表 + 资源目录 + 版本资源 + 节熵）、自写 `06-tools/scan_keywords.cs`（ASCII + UTF-16LE 双编码关键字全量扫描，直接出 CSV）、自写 `06-tools/strings.cs`、自写 `06-tools/coverage_scan.cs`（V6/V7 五种模式的源码抽取） | V3 节表、V4 资源、V2 全量扫描、V6 覆盖度、V7 六子项 |
| 静态（可选） | `dumpbin`（VS Build Tools）或 `llvm-readobj` | 与 `pe_probe` 交叉校验；**本机 PATH 里没有 dumpbin，故默认走 `pe_probe.cs`** |
| 探针 | 仓库既有 `src/MiHome.Interconnect`（帧编解码/客户端）、`06-tools/hc_rpc_probe.cs`（HC 只读）、`06-tools/v5_write_probe.cs`（V5 三目标负向）、`Thrift.dll` 0.24（来自反编译产物） | V5 |
| 环境 | Windows 11 VM ×2 快照（`HC-only` / `PC-only`）、管理员账号、关闭自动更新 | 全部动态项 |
| 留存 | `_re/XiaomiPCManager/08-static/`（CSV/报告）、`08-dynamic/`（管道/服务/PNP 快照、Procmon `.pml`、探针 CSV） | 复算 |

工具用法（`06-tools/pe_probe.cs`，本次新增）：

```powershell
dotnet run _re/XiaomiPCManager/06-tools/pe_probe.cs -- <输出目录> "pc:<二进制>" "hc:<二进制>" ...
# 产出: <输出目录>/sections.csv（side,file,section,vsize,rawsize,entropy）
#       <输出目录>/pe-resources.csv（side,file,hasVersion,fileVersion,productVersion,resourceTypes）
```

工具用法（`06-tools/scan_keywords.cs`，2026-11-01 新增，V1/V2 主工具）：

```powershell
dotnet run _re/XiaomiPCManager/06-tools/scan_keywords.cs -- <输出CSV> "side:根目录" ... -- 关键字1 关键字2 ...
# 产出: <输出CSV>（side,rel,size,keyword,asciiCount,utf16Count,firstOffset,context）
# 特性: 只扫 .exe/.dll；ASCII 与 UTF-16LE 两种编码都数；不落字符串全文（200 MB 级也不怕）；
#       context 取命中点前后 ±32/48 字节的可打印窗口，便于判读
```

> 所有 `.pml` 与快照 diff 只留本地；入库只放**结论与可复算的小 CSV**。

---

## 7.5 里程碑与验收标准

| 里程碑 | 完成标志 | 验收 |
| --- | --- | --- |
| **M0**（已完成） | V3 节表结论、V4 资源目录结论、V1 静态关键字穷举、P-1 快照门禁 | ✅ 见 §7.9；`08-static/{sections,pe-resources,mss-symbols}.csv` 已落盘 |
| **M1**（P0-a 后）**✅ 2026-11-01 达成** | V1/V2 静态穷举完成 | ✅ 每条都有"命中/零命中"的可复算命令与输出：R-5/R-6/R-8/R-9 + [08](08-v1-v2-execution-report.md) §8.6 |
| **M2**（P0-b/c 后）**✅ 本机部分达成（2026-11-01）** | V1 判定收敛、V2 管道归属、V5 L1 探针跑通 | **V2 已关闭**（孤儿端点）、**V1 已收敛为 H4**（[08](08-v1-v2-execution-report.md) §8.2.4）、**V5 L1 已关闭**（26/27 一致，[09](09-v5-v6-v7-execution-report.md) §9.1）；仍缺：V5 L2（真机）；可选 `HC-only` 闭环随屏幕扩展移出（2026-11-04）取消 |
| **M3**（P1 后）**✅ 达成** | V6 精确覆盖率 | [03](03-smartshare-rpc.md) §3.11 已换成精确值（177/273 有字面量、120 带参数键、56 带解析） |
| **M4**（P2 后）**✅ 达成** | V7 六子项完成或明确放弃 | [04](04-modules-and-ui.md) §4.8 缺口表 5 行全部标记为已归类；3 条判据按实测修正（[09](09-v5-v6-v7-execution-report.md) §9.3） |

> **M2 的说明（2026-11-01 二次执行后更新）**：原验收要求"V1 二选一判定"，本机已把可分离的部分全部做完 ——
> 驱动仓库哈希比对证明**驱动不是 HC 自带的**（H2 排除）；PNP + 三态快照证明**运行期也没有新驱动/新设备节点**
> （H1 排除）；`padExtension` 桩与同名 DLL 对照证明**扩展屏入口在 HC 侧未实现**（H3 只对镜像成立）
> → **H4（电脑管家侧实现）收敛为唯一实现方**。
> 因此 M2 拆成 **M2a（非交互 + 交互尝试，已达成）** 与 **M2b（`HC-only` 快照机闭环，可选）**。
> **2026-11-04 更新**：屏幕扩展移出实现范围（驱动依赖有电脑崩溃风险，暂不考虑），**M2b 取消**，上述证据只作逆向留存。

**单条"关闭"的定义**（缺一不可）：

1. 有**可复算命令**与原始输出（或原始日志文件路径）；
2. 结论落到文档对应小节，并标注**证据级别**（A/B/C）；
3. 若结论反转了既有判断（例如 05 §5.6 的 ◐ → ❌/✅），必须同时更新 [06](06-summary-report.md) §6.0 摘要与 §6.6 表。

---

## 7.6 风险登记

| 风险 | 触发条件 | 缓解 |
| --- | --- | --- |
| 静态对象丢失（**已实际发生**） | 安装目录被清到 93 文件 | 改用快照根 `_re/XiaomiPCManager/6.0.0.39/` + 每次开工跑 `verify_install.ps1`（§7.0.1） |
| 工具链缺口 | 本机无 `dumpbin` | 统一用 `06-tools/pe_probe.cs`（等效：节表/资源/版本/熵），必要时再交叉校验 |
| 动态运行触发遥测/OTA，污染证据 | 联网状态 | 观测阶段断网；操作前记录 OTA 版本 |
| 驱动安装导致系统不可用 | V1 执行扩展屏 | 只做快照机；先 `pnputil` 备份；失败即回滚 `snapshot-A`（屏幕扩展已于 2026-11-04 移出范围：正是"依赖驱动、有电脑崩溃风险"导致不做，V1 不再执行） |
| 两个产品同机互踩（同名服务/管道） | 同机安装 | **一次一台**，独立快照（见 §7.1） |
| 探针误发写操作 | V5 | 写类方法只发非法参数；先跑只读方法 |
| 反编译工程与真实构建不一致 | V6/V7 静态统计 | 结论标注"基于 ilspycmd 反编译树，可能与原始 IL 有偏差"（沿用 A 级说明） |
| 结论过度外推 | 所有 B/C 级统计 | 沿用 06 §6.1 的"口径警示"，符号计数不判等价 |

---

## 7.7 结果回写映射

| 未决项 | 要更新的文档位置 |
| --- | --- |
| V1 驱动来源 | [02](02-native-stack.md) §2.7、[05](05-diff-vs-hyperconnect.md) §5.6、[06](06-summary-report.md) §6.6、[../hyperconnect/03-interconnect-rpc.md](../hyperconnect/03-interconnect-rpc.md) §3.4.1 —— **✅ 已回写**（02 §2.7 四段判定、05 §5.6 扩展屏行改 ❌ / §5.11、06 §6.0 第 8 句 + §6.2.2 + §6.6）；屏幕扩展 2026-11-04 移出实现范围，剩余动作全部取消，证据保留 |
| V2 IoT 服务端 | [01](01-architecture.md) §1.3、[03](03-smartshare-rpc.md) §3.11、06 §6.6 —— **✅ 已回写并关闭**（01 §1.3 标"无服务端实现"、02 §2.8、03 §3.11 标"已关闭"、05 §5.11、06 §6.6） |
| V3 `MiScreenShare` 体积 | [02](02-native-stack.md) §2.8、[05](05-diff-vs-hyperconnect.md) §5.4.2、06 §6.2.3 —— **✅ 已回写**（02 §2.5.2/§2.8、05 §5.4.2/§5.11、06 §6.2.3/§6.6） |
| V4 版本对齐 | [02](02-native-stack.md) §2.8、05 §5.4.2 —— **✅ 已回写**（02 §2.8 标注"已穷举 PE 资源目录"） |
| V5 功能等价 | [05](05-diff-vs-hyperconnect.md) §5.6「证据」列、06 §6.4、README「结论速览」—— **✅ L1 已回写**（26/27 一致 + `system.*` 偏差，[09](09-v5-v6-v7-execution-report.md) §9.1）；L2 待真机 |
| V6/V7 覆盖度 | [03](03-smartshare-rpc.md) §3.6/§3.8/§3.11、[04](04-modules-and-ui.md) §4.4/§4.6/§4.8 —— **✅ 已回写**（03 §3.6 事件字段、§3.8.1 CLI=21 条、§3.11 精确覆盖度；04 §4.1/§4.4/§4.8） |

---

## 7.8 立即可做（不需装任何东西）

**步骤 0（每次开工前，30 秒）**：门禁 + 目录漂移确认。若 `missing > 0`，静态阶段改用快照根（§7.0.1）。

```powershell
pwsh -File _re/XiaomiPCManager/06-tools/verify_install.ps1
pwsh -File _re/XiaomiPCManager/06-tools/verify_install.ps1 `
  -InstallRoot "f:\Code\Dotnet\MiHome\_re\XiaomiPCManager\6.0.0.39" `
  -Out "_re\XiaomiPCManager\00-index\install-drift-snapshot.csv"
```

> 注意：`foreach (...) { } | Format-Table` 在 PowerShell 里是**解析期错误**（`foreach` 不能直接接管道），
> 下面统一先赋值给 `$rows` 再输出。03/04/05/06 里任何"计数类"结论复算前，都先过这一关。

```powershell
# ① V3 家族计数（用已采的字符串，1 分钟）—— 已跑，导出 08-static/mss-symbols.csv
$pc='_re\XiaomiPCManager\02-native\strings\MiScreenShare.exe.strings.txt'
$hc='_re\XiaomiPCManager\04-diff\strings-hyperconnect\MiScreenShare.exe.strings.txt'
$rows = foreach ($f in 'screencast','player','pipe','onetrack','mirror','capture','video','decoder','avcodec','encoder') {
  [pscustomobject]@{
    family=$f
    pc=(Select-String -Path $pc -Pattern $f -AllMatches).Matches.Count
    hc=(Select-String -Path $hc -Pattern $f -AllMatches).Matches.Count
  }
}
$rows | Format-Table -AutoSize | Out-String -Width 120
$rows | Export-Csv _re\XiaomiPCManager\08-static\mss-symbols.csv -NoTypeInformation -Encoding UTF8

# ② V1 静态穷举（HC 包内是否真的一个驱动文件都没有）—— 已跑：仅 1 个 .cat（python-win）
Import-Csv _re/XiaomiPCManager\04-diff\hyperconnect-index\files.csv |
  Where-Object { $_.ext -in @('.sys','.inf','.cat') } | Select-Object rel,size

# ③ V6 方法名补采（含拼接串，修正 273 这个口径）—— 未跑，属 P0-a
$names = Get-ChildItem _re/XiaomiPCManager\01-managed -Recurse -Filter *.cs |
  Select-String -Pattern '"(smartshare\.[a-zA-Z0-9_.]+)"' -AllMatches |
  ForEach-Object { $_.Matches } | ForEach-Object { $_.Groups[1].Value } |
  Sort-Object -Unique
$names | Measure-Object | Select-Object Count   # 与 273 对比，差额就是"拼接串/漏采"
$names | Set-Content _re\XiaomiPCManager\07-data\methods-regex.txt -Encoding UTF8
```

---

## 7.9 首轮静态结果（已在起草阶段跑完，可直接引用的证据清单）

| # | 结论 | 证据级别 | 产物 | 对应回写 |
| --- | --- | --- | --- | --- |
| R-1 | 本地快照 `_re/XiaomiPCManager/6.0.0.39/` 与基线一致（4410 文件 / 4409 present / 1 resized / 0 missing） | **A**（逐文件体积比对） | `00-index/install-drift-snapshot.csv` | §7.0.1、§7.2 |
| R-2 | `MiScreenShare.exe` 体积 12.74 MB → 26.95 MB，**98.9% 的增量在 `.rsrc`**（10.08 → 24.13 MB），`.text` 仅 +6.2% | **A**（PE 节表） | `08-static/sections.csv` | 02 §2.5.2 / §2.8、05 §5.4.2、06 §6.2.3 |
| R-3 | HC 侧 `MiScreenShare.exe` 的符号族与 PC 基本持平（`screencast` 14→15、`pipe` 68→77、`mirror` 122→132、`onetrack` 50→50） | **B**（字符串计数） | `08-static/mss-symbols.csv` | 06 §6.2.3 |
| R-4 | PC `MiSmartShareDLL.dll` **资源目录无 `RT_VERSION`**（不是提取失败）；HC 侧有 `1.2.0.34` | **A**（PE 资源目录） | `08-static/pe-resources.csv` | 02 §2.2 / §2.8、05 §5.4.2 |
| R-5 | HC 安装包内**无任何驱动安装迹象**：`IddCx`/`WUDF`/`install_driver`/`pnputil`/`SetupCopyOEMInf` 命中数全为 **0**，`CreateService` 8 处全是服务 | **B**（字符串计数） | 本文件 §V1 | 02 §2.7、05 §5.6（已随 R-13/R-14 收敛为 ❌） |
| R-6 | HC **原生 85 个**二进制与 **JS 1667 个**文件对驱动关键字同样 **0 命中**；`openNativePanel`/`padExtension` 只落在 `win32/MiSmartShareDLL.dll`（7/3 处） | **B** | `08-static/v1-hc-panel-scan.csv` | [08](08-v1-v2-execution-report.md) §8.2.1 |
| R-7 | 本机驱动仓库的 5 个 Xiaomi 包（含 `oem106.inf` Display / `01/17/2023 1.0.0.4`）**16 个文件与 PC 快照 `Drivers/` 逐字节一致**；`Get-PnpDevice -Class Display` 无 Xiaomi 设备节点；**时间线**：5 个包落盘于 PCManager 安装目录创建后 70 秒（11-01 14:02），而 HC 是 10-28 装的、当日未落任何驱动包 | **A**（哈希比对 + PnP 枚举 + 目录时间线） | `08-dynamic/driverstore-vs-snapshot.csv`、`driverstore-timeline-20261101.csv`、`pnp-display-20261101-155916.csv` | 02 §2.7、05 §5.6、06 §6.6 |
| R-8 | `mi_pc_iot_thrift` 在 **555（PC）+ 85（HC）+ 142（MiService）** 个二进制里**无原生实现**，运行时也不存在 → 客户端孤儿端点 | **A/B** | `08-static/v2-{keyword,pipe-owner,iot-owner}-scan.csv`、`08-dynamic/pipes-thrift-20261101-155916.txt` | 01 §1.3、02 §2.8、03 §3.11、05 §5.4.2/§5.11、06 §6.6 |
| R-9 | 三条在位管道（`business`/`service`/`ui_service`）的宿主可由字符串归属：`XiaomiHost.exe`（business、service、`ui_business_callback`）、`XiaomiService.exe`（service、ui_service） | **A/B** | 同上 | 01 §1.3 |
| R-10 | 本机运行时状态：PCManager 服务 7 个 + `XiaomiHost`/`XiaomiPcHost`/`XiaomiService` 在跑，`XiaomiPCManager.exe` 与 `hyperConnect.exe` 均未运行；422 条管道中 `miclaw-interconnect-*` 不存在 | **A**（进程/管道枚举） | `08-dynamic/pipes-all-*.txt`、`mi-services-*.csv` | 08 §8.1 |
| R-11 | **显示设备创建链只在电脑管家侧**：PC `VirtualDisplay.dll` 有 `SwDeviceCreate`×2、`MiSmartShareDLL.dll` 有 `SetDisplayConfig`×14 / `VirtualDisplayDriver` / `pnputil` / `devcon`；HC 侧同批关键字**全 0**（仅 ffmpeg 的 `cfgmgr32` 噪声） | **A/B**（逐二进制定位 + 同名 DLL 对照） | `08-static/v1-displaydev-scan.csv`、`v1-mirror-scan.csv`、`v1-smartsharedll-pc-vs-hc.csv` | 02 §2.7、05 §5.6、08 §8.2.4 发现 2 |
| R-12 | **HC GUI 启动 + 交互尝试期驱动/设备零变化**：drivers 485→485、DriverStore 835→835、PnP 249→249、`setupapi.dev.log` 偏移 3,259,439 不变（三态快照 b1/b2/b3） | **A**（三态快照差分） | `08-dynamic/v1-interactive/b1..b3-*` | 08 §8.2.4 |
| R-13 | 互联管道**方向性**：Electron 主进程是服务端（`listening on \\.\pipe\miclaw-interconnect-…`），`MiPcContinuity.exe` 是客户端（`--socket`）；外部客户端调 `interconnect.*` 一律 `-32601`，`system.getRemoteScreenAccessStatus` 回 `-32603 "only available to the native SDK client"` | **A**（运行期日志 + 探针 + 源码 `server.call()`） | `08-dynamic/v1-interactive/hc-probe-scan.json`、`hc-log-20261101-launch.txt` | ../hyperconnect/03-interconnect-rpc.md §3.1.1 |
| R-14 | HC `MiSmartShareDLL.dll 1.2.0.34` 的 `padExtension` 是**未实现桩**（`[InterconnectAdapter] <<< openNativePanel padExtension not implemented yet`）；在线平板能力位 `padExtension:false` → UI 按钮置灰 | **A**（字符串原文 + 运行期能力位） | `08-static/v1-hc-padpanel-stub.txt`、`08-dynamic/v1-interactive/hc-log-20261101-launch.txt` | 02 §2.7、05 §5.6、08 §8.2.4 发现 3、../hyperconnect/03-interconnect-rpc.md §3.4.1 |
| R-15 | 驱动与设备节点的**安装链归属**由 `setupapi.dev.log` 原文确认：14:02:01.839 `devcon install .\Drivers\Bus\XiaomiBusEnumerator.inf Root\XiaomiBusEnumerator`（建节点）、14:02:03.638 `pnputil /add-driver .\Drivers\Display\VirtualDisplayDriver.inf /install`（发布 `oem106.inf`），cwd 均为电脑管家安装目录；`HKLM\SOFTWARE\MI\Driver\LastScanTime=14:05` | **A**（系统日志原文 + 注册表） | `08-dynamic/v1-interactive/setupapi-xiaomi-driver-20261101.txt`、`registry-mi-20261101.txt` | 02 §2.7、05 §5.6、08 §8.2.4 发现 4 |
| R-16 | **HC 主进程服务端只登记入站方法**：24 条 `interconnect.*`（23 条写类 + `checkEnv` 只读对照） 负向调用**全部 `-32601`**，`hello`/`ping` 正常，`system.*` 回 `-32603 "only available to the native SDK client"` | **A**（运行期三目标探针） | `08-dynamic/v6v7/v5-probe-native.csv`、`v5-probe-native.json` | 09 §9.1、../hyperconnect/03-interconnect-rpc.md §3.1.1 |
| R-17 | **重写入站方法面与原生一致 26/27**，唯一偏差是 `system.getRemoteScreenAccessStatus`（原生 `-32603`、重写 `-32601`） | **A**（同一矩阵进程内回放） | `08-dynamic/v6v7/v5-write-equivalence.csv`、`v5-probe-rewrite.csv` | 09 §9.1.3 |
| R-18 | `params` 覆盖度精确化：**177/273** 方法有字面量、**120** 带参数键（44.0%）、**56** 带返回解析；346 行调用点 | **A**（反编译树正则抽取） | `08-static/params-coverage.csv` | 09 §9.2、03 §3.11 |
| R-19 | `xpmcli` **实际 21 条命令 / 19 个 RPC / 13 个参数名**，带 `readonly|exclusive`；与反编译参数键比对：一致 7、CLI 更全 3、**冲突 4**（`netcollab.*` 的 `deviceId` vs `devId`） | **A**（CLI 自身 schema + 交叉比对） | `07-data/xpmcli-commands.csv`、`08-static/params-coverage-cli-vs-decompile.csv`、`08-dynamic/v6v7/xpmcli-schema/` | 09 §9.2.3、03 §3.8.1 |
| R-20 | 事件负载字段：**157 事件 / 20 族 / 69 有字段**（88 条为无负载信号或原样转发） | **A**（事件块级抽取） | `08-static/event-fields.csv` | 09 §9.3.1、03 §3.6 |
| R-21 | V7 其余四项：`*Wrapper` **125 个**（37 class/58 enum/18 struct/12 interface，`smartshare.*` 字面量 0）；路由 18 常量/7 顶层/14 tab；`svrc` 14 对象；剪贴板 9 订阅 + 16 RPC | **A/B** | `08-static/{wrapper-methods,webview-routes,svrc-inventory,clipboard-subscriptions}.csv` | 09 §9.3.3–§9.3.6、04 §4.4/§4.8 |

**仍未动的**（2026-11-01 执行后更新）：

| 剩余项 | 为什么卡住 | 需要的条件 |
| --- | --- | --- |
| **V1 的"交互式触发"段**（现已降为**可选闭环**） | 已执行：HC GUI 启动 + 三态快照 + RPC 探针 + 显示链对照，判定已收敛（H1/H2 排除、H4 唯一实现方）。仍无法"真的点一下"：在线平板 `padExtension:false`（按钮置灰）、HC 原生为"未实现"桩、外部客户端 `-32601`/`-32603`、Electron 无 a11y 树、不能抢用户焦点 | `HC-only` 快照机（干净 Win11 + 只装 HC）+ **支持平板扩展的平板** + Procmon；预期结论是"不可用/提示装电脑管家" |
| **V2 的 handle 归属**（可选） | 已用**字符串归属**替代（R-9，A/B 级），精确到"哪个进程 open 了这条管道"需要 Sysinternals `handle64.exe` | 管理员 + `handle64.exe`（本机缺） |
| **V5 L2 行为等价** | L1 已关闭（26/27 一致）；L2 需真实副作用 | `PC-only` 快照机 + 已配对设备（按 §7.3 V5 的 L2 用例表） |
| **`netcollab.*` 参数键名冲突**（4 条） | CLI schema 写 `deviceId`、C# 调用点写 `devId`，静态无法裁决 | 抓一次真实入参，或读原生 `netcollab` 适配器 |
| ~~V6 params 覆盖度~~ | **已完成**（177/273 有字面量、120 带参数键、56 带解析） | — |
| ~~V7 六个子项~~ | **已完成 6/6**（事件字段 / CLI / Wrapper / 路由 / svrc / 剪贴板） | — |

> 对应 §7.2：**P0-a 已完成**（V1 静态 + V2 全量 + V3 预判全跑完）、
> **P0-b 已做完本机可做部分**（三态快照 + 探针 + 显示链对照，剩可选快照机闭环）、
> **P0-c 本机可做部分完成**（V5 三目标负向探针，剩 L2 与可选 handle 归属）、
> **P1(V6)/P2(V7) 已完成**（见 [09](09-v5-v6-v7-execution-report.md)）。
> 执行报告见 [08](08-v1-v2-execution-report.md)；其中 V2 已**关闭**，V3/V4 已完成，**V1 判定已收敛（H4）**。

**复算顺序建议**：R-1 门禁 → R-2/R-3（1 分钟）→ R-5/R-6（2 分钟）→ R-7（哈希比对，2 分钟）
→ R-8/R-9/R-10（全量扫描 + 运行时枚举，5 分钟）→ R-11/R-15（显示链对照 + `setupapi` 原文，3 分钟）
→ R-12/R-13/R-14/R-16/R-17（三态快照 + 探针 + 桩串 + V5 三目标，10 分钟，需启动 HC）
→ R-18/R-20/R-21（coverage_scan 四模式，1 分钟）→ R-19（xpmcli help + 交叉比对，2 分钟）。
这样即使动态阶段要换机器/等安装包，**静态与运行期结论都已落盘可复算**。
