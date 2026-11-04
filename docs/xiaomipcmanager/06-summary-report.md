# 6. 本轮逆向与差异分析总结报告

**范围**：`C:\Program Files\MI\XiaomiPCManager\6.0.0.39`（下称 **PC**）↔ `C:\Program Files\MI\HyperConnect\2.0.3.566`（下称 **HC**）
**性质**：静态分析为主（反编译 + 二进制字符串/符号 + 文件哈希）；
**动态部分仅限"非交互观测"**（进程/命名管道/服务/PnP 设备/驱动仓库枚举，见 [08](08-v1-v2-execution-report.md) §8.1），
**未启动任何产品 GUI、未做交互式功能触发**
**结论页**：[05-diff-vs-hyperconnect.md](05-diff-vs-hyperconnect.md)｜细节：[01](01-architecture.md)～[04](04-modules-and-ui.md)

---

## 6.0 摘要（先看这八句）

1. **不是版本升级，是两条产品线。** 两端可执行/库文件 **589 + 1023** 个里，同路径同内容 **0 个**（SHA-256），
   仅 2 个文件"内容相同换了路径"、2 个"同路径不同内容"。同一产品的小版本迭代不可能出现这种形态。**（C）**
2. **底层互联引擎同源。** `micont_rtm.dll` / `micontinuity_sdk.dll` 两侧都编译自同一
   `…\miconnectBuild\miconnect\native\…` 源码树，只是版本从 `5.1.231.10` → `6.0.456.10`。**（B）**
3. **供应链形态不同。** HC 的互联栈是独立 npm 制品 `@mi/native-interconnect-win32`（`1.2.0-34`，
   `manifest.json` 明写 commit/`fileCount`/`sha256`）；PC 侧整套随安装包发版、无版本清单。**（A/B）**
4. **协议换代，但消息语义没变。** PC 用 **Apache Thrift（TBinaryProtocol）over 命名管道 + 内层 JSON 信封**；
   HC 用 **JSON-RPC 2.0 over `\\.\pipe\miclaw-interconnect-<md5(用户名)>`**。请求/响应/事件三件套结构一致。**（A）**
5. **互联方法面差 5.5 倍。** PC `smartshare.*` **273 个 / 36 域**（客户端实际调用 191 个，CLI 白名单 38 条）；
   HC `interconnect.*` **50 个 + 1 个 `system.*`**。**（A/B）**
6. **能力做减法 + 少量加法。** 同一 `MiSmartShareDLL.dll` 符号计数：`Earphone` 462→0、`Telephone` 71→0、
   `NfcShare` 41→0、`CameraCoop` 40→0、`Samba` 7→0、`Miracast` 409→4、`PadShare` 210→12、`PadCoop` 116→5；
   反向新增 `SharedDesktop` 0→109、`RecentApps` 0→50。**（B/C）**
7. **产品定位分叉。** PC 是"PC 全能工具箱"（WPF + WebView2 + 驱动/清理/壁纸/字幕/商店）；
   HC 是"互联 + miclaw Agent"（Electron + 1665 个 TS 模块，互联只占 30 个模块）。**（A/C）**
8. **屏幕扩展已移出实现范围（2026-11-04），以下为逆向证据。** 产品判断先行：屏幕扩展要加载 / 依赖
   UMDF / IddCx 虚拟显示驱动，存在引发电脑崩溃（蓝屏）的风险，本项目不承担这类风险，暂不考虑；
   技术事实是 HC 2.0.3.566 既不自带驱动（包内 `.inf`/`.sys` = 0）也不自装
   （原生 85 + JS 1667 个文件对 `pnputil`/`devcon`/`DiInstallDriver` 全 0，启动与交互期驱动/设备零变化），
   扩展入口 `openNativePanel("padExtension")` 是"未实现"桩；驱动与设备节点由电脑管家安装器建立
   （`setupapi.dev.log` 原文：`devcon install …Root\XiaomiBusEnumerator`、`pnputil /add-driver …VirtualDisplayDriver.inf`）。**（A）**

---

## 6.1 任务与范围

| 项 | 内容 |
| --- | --- |
| 任务 | ① 对 PC 6.0.0.39 做反编译整理；② 与 HC 2.0.3.566 做差异项对照 |
| 输入 | 两个只读安装目录（未运行、未注入、未联网） |
| 手段 | `ilspycmd -p` 反编译托管程序集；`System.Reflection.Metadata` 解析程序集元数据；SHA-256 去重；PE 架构/版本资源读取；ASCII + UTF-16LE 字符串提取（可 grep 符号） |
| 未做 | 动态调试、网络抓包、驱动反汇编、`dist/` 前端逐文件还原、`.asar` 解包（HC 侧沿用既有 `_re/HyperConnect`） |
| 规模 | 读取 4410（PC）/ 6439（HC）个文件的哈希；反编译 13 个托管工程；提取 **24 个**关键二进制的字符串（PC 15 + HC 9，合计 **109 MB** 文本） |

### 证据分级

| 级别 | 含义 | 本轮例子 |
| --- | --- | --- |
| **A** | 源码级（反编译 C#、可读 JS/JSON/INI） | `ThriftEndpoints.cs`、`MiSmartShareHostRpcClient.cs`、`Channel.ini`、HC `manifest.json` |
| **B** | 符号级（能 grep 到名字，看不到实现） | 管道名 `xpm2_mi_smart_share_host_thrift_v1`、`[MiSmartShareHost] JSON-RPC request …`、各能力域命中数 |
| **C** | 结构统计（哈希、体积、版本资源、目录命名） | `same=0`、`only-a/only-b`、`5.1.231.10 → 6.0.456.10` |

> **口径警示**：所有"能力域命中数"是**字符串子串计数**，只能证明"名字是否还在二进制里"。
> `Earphone 462→0` 这类"整族归零"可判为编译期移除；`409→4`、`210→12` 这类残留只能判为"大幅裁剪"。

---

## 6.2 差异的四层分类（按"是否根本性"排序）

### 6.2.1 根本性差异（换的是形态，不是参数）

| # | 维度 | PC | HC | 判读 |
| --- | --- | --- | --- | --- |
| 1 | 运行时/壳 | .NET 8 **WPF**（1896 类型 / 604 `.cs` / 39 XAML）+ WebView2 React 1.71.0 | **Electron**（`hyperConnect.exe` 204 MB，1665 TS 模块） | 完全不同技术栈 |
| 2 | 原生互操作 | **C++/CLI** `MiSmartShareClrWrapper.dll`（2504 类型）+ `Ijwhost.dll` | 纯原生进程 + 管道（**无** `Ijwhost.dll`） | 进程内互操作 vs 进程分离 |
| 3 | 互联协议 | Thrift 二进制 + 内层 JSON 信封 | JSON-RPC 2.0 纯 JSON 帧 | 编解码/会话/并发全换 |
| 4 | 并发模型 | 连接池 4 条 × 连接内串行，两条反向回调管（16 实例，UI 侧带 token） | 单管道多路复用（`id → pending`），同一连接反向调用 | 状态机不同 |

### 6.2.2 能力差异（同一引擎的裁剪/新增）

| 方向 | 能力 | 证据 |
| --- | --- | --- |
| **HC 完全裁掉** | 耳机（`Earphone` 462→0、`libMiPods.dll` 仅 PC）、通话协作（`Telephone` 71→0、`MiTelephone.dll`）、NFC 触碰（41→0）、分布式相机（40→0）、SMB 远程文件（`Samba` 7→0、`SambaServer.exe` 15.46 MB 仅 PC）、Miracast 接收（409→4）、平板协同（`PadShare` 210→12 / `PadCoop` 116→5）、**平板扩展**（`padExtension` 原生为"未实现"桩，[08](08-v1-v2-execution-report.md) §8.2.4；已在 2026-11-04 移出实现范围）、IoT（无 `iot.*`） | B/A |
| **HC 大幅精简** | 文件互传 741→559、接续 415→246、网络协同 235→97、剪贴板 206→69、分布式文件底座 `Lyra` 935→619 | B |
| **HC 新增** | 共享桌面 0→109、最近应用 0→50、`capabilities` 统一能力位、`dist_clipboard.dll`、CEF 登录（`SSO_*` 6 个）、miclaw Agent（MCP/Skills/A2A） | B/A |
| **仅 PC** | **13 个 `.sys` + 14 个 `.inf`** 驱动（`Drivers/` 48 文件：虚拟显示/相机/HID/音频/VFS、Realtek BT/WLAN，另有 `Plugins/netfilter2.sys`）、`xpmcli.exe`（38 条 CLI 映射）、系统工具（Qt `SvrCModule.dll` 21.4 MB、`CleanerEngine`、ICC、OSD、`XaAppStore`）；**安装期由电脑管家安装器建立**（`setupapi.dev.log` 原文：`devcon install …Root\XiaomiBusEnumerator`、`pnputil /add-driver …VirtualDisplayDriver.inf`） | A |

### 6.2.3 量级差异（同类实现，规模不同）

| 项 | PC | HC | 倍数 |
| --- | ---: | ---: | ---: |
| 安装体积 | 1348 MB / 4410 文件 | 1026 MB / 6439 文件 | 体积 1.31×，文件数 0.68× |
| 互联原生目录 | `MiSmartShare/` 385.1 MB（917 文件，含 48 驱动） | `native-interconnect/` 192.8 MB（175 文件，0 驱动） | 2.0× |
| 互联宿主 | `MiSmartShareHost.exe` 1.68 MB（Thrift 服务端） | `MiPcContinuity.exe` 0.20 MB（`entry`） | 8.4× |
| 方法面 | 273（宿主）/ 191（客户端） | 50 | 5.5× / 3.8× |
| `MiScreenShare.exe` | 12.15 MB | **25.70 MB**（版本号相同） | 2.1×，但 **98.9% 的增量在 `.rsrc` 资源段**（`.text` 仅 +6.2%）→ **资源膨胀，非能力扩充**（见 6.5 与 [07](07-verification-plan.md) §7.3 V3） |
| 主进程 | `XiaomiPCManager.dll` 27.3 MB | `dist-electron/main.js` + `app.asar` | — |

### 6.2.4 相同点（同源证据，不能只写差异）

| # | 相同点 | 证据级别 |
| --- | --- | --- |
| 1 | 底层 SDK 同源码：`micont_rtm` / `micontinuity_sdk` 均来自 `miconnect` 树 | B |
| 2 | 业务层同源：`MiScreenShare` 的 `screencast/pipe/onetrack`、`MiDropTransfer` 的 `TimiSDK/pipe2/IPC` 两侧同构 | B |
| 3 | 三方件几乎一致：FFmpeg 5.1.git 全族、`libmirror 3.0.5091811`、`sqlite3 3.31.1`、`SDL2`、`libsodium 1.0.17`、`log4cplus`、`PPCS_API` | B |
| 4 | 隐私合规件同版本：`MIPrivacyAgreement 1.0.0.3`、`PrivacyAuthorization 1.0.0.26` | B |
| 5 | 消息语义一致：`{id,method,params}` / `{result|error}` / `{method,params}` | A |
| 6 | 同名二进制 75 行（唯一 60 个组件）中，FFmpeg 全族、`libmirror`、`SDL2`、`sqlite3` 等**版本/体积/架构完全一致** | C |

---

## 6.3 关键协议对照（一表）

| 维度 | PC（Thrift 面） | HC（JSON-RPC 面） |
| --- | --- | --- |
| 外层编码 | `TBinaryProtocol`（托管 `Thrift.dll` 0.24 / 原生 `apache::thrift`） | `[uint32 BE len][UTF-8 JSON]`（≤16 MiB） |
| 管道 | `xpm2_mi_smart_share_host_thrift_v1` 等 **7 条**固定名 | `miclaw-interconnect-<md5(用户名)>`（用户隔离） |
| 会话 | 无握手 / 无版本协商 | `system.handshake`（protocolVersion + clientName + capabilities） |
| 方法 | 3 个 Thrift 方法承载全部业务：`InvokeJson` / `RegisterClientCallback` / `UnregisterClientCallback`，内层 `smartshare.*` 273 | `interconnect.*` 50 + `system.*` 1 |
| 事件 | 31 条通配订阅，命名 `smartshare.<域>.event.<名>` | 31 个事件 + `system.remoteScreenAccessDisabled` |
| 反向调用 | 客户端自开回调管：`xpm2_mi_smart_share_callback_thrift_pcm2_{pid}_{nonce}`（16 实例）、`mi_pc_ui_business_callback_thrift_{pid}_{nonce}`（**带 token 校验**） | 单管道上原生侧反向调用 |
| 超时 | 全局 10 s / `disableMiContRuntime` 35 s / 连接失败退避 30 s | QUERY 15 s / COMMAND 30 s / TASK 60 s / HELLO 10 s / PING 5 s |
| 第三面 | `xpm2_client_command_thrift_v1`（`xpmcli.exe` 38 条白名单映射，`GetState` 恒 `not_implemented`） | 无 |

> 三个"端口面"在 PC 侧同时存在（宿主 RPC / 客户端命令 / UI 业务回调），HC 只有一条双向管道 —— 
> 这是**架构级差异**，也是 `MiHome.Interconnect` 重写时选择"单管道多路复用"的现实依据。

---

## 6.4 对本项目（`MiHome`）的可用结论

| # | 结论 | 落地方式 |
| --- | --- | --- |
| 1 | HC 原生栈版本可用 `manifest.json` 的 `sha256`/`fileCount`/`version` 探测 | 比读 PE 版本资源更可靠，可做启动期兼容性检查 |
| 2 | PC 侧 273 个 `smartshare.*` 是**能力字典**，覆盖 HC 契约缺口 | 扩展 `MiHome.Interconnect` 时按域补齐（`handoff`/`padshare`/`netcollab` 优先） |
| 3 | 事件名有稳定规律 `smartshare.<域>.event.<名>` | 事件族可按前缀生成，无需逐个硬编码 |
| 4 | PC 的 `CallbackBridge`（随机 nonce 管道 + 客户端当服务端） | 可作 HC 单管道多路复用失败时的 fallback 方案 |
| 5 | HC 安装包内 **`.sys` 0 个、`.inf` 0 个**（唯一 `.cat` 是 Python 发行包签名），但契约有 `padExtensionStatusChanged` | 屏幕扩展已移出范围（2026-11-04）：依赖 UMDF/IddCx 虚拟显示驱动，存在电脑崩溃风险，暂不考虑；证据保留 |
| 6 | PC 侧 CLI：**映射表 38 条（含 12 条别名）**，但 `xpmcli help` 实际只暴露 **21 条命令**（19 个 RPC + 13 个参数名，带 `readonly/exclusive`） | 可作为"最小可用命令集"设计参考（`GetState` 未实现，说明官方也没做完）；参数级 schema 比反编译更权威（[09](09-v5-v6-v7-execution-report.md) §9.3.2） |
| 7 | 重写入站方法面已与原生对齐（**26/27**，仅 `system.*` 来源校验缺失）；写类方法在原生侧一律 `-32601`，只能由主进程反向调用 | 重写时**不要**把 50 个方法都挂到服务端分发表；`system.*` 需补 `-32603` 分支（[09](09-v5-v6-v7-execution-report.md) §9.1） |

---

## 6.5 本轮产出与自洽性修正

| 产出 | 位置 |
| --- | --- |
| 结论/差异总表 | `docs/xiaomipcmanager/05-diff-vs-hyperconnect.md` |
| V1/V2 执行报告 | `docs/xiaomipcmanager/08-v1-v2-execution-report.md` |
| V5/V6/V7 执行报告 | `docs/xiaomipcmanager/09-v5-v6-v7-execution-report.md` |
| 分章细节 | `docs/xiaomipcmanager/01-architecture.md`、`02-native-stack.md`、`03-smartshare-rpc.md`、`04-modules-and-ui.md` |
| 索引与采集信息 | `docs/xiaomipcmanager/README.md` |
| 复现产物说明 | `_re/XiaomiPCManager/00-index/README.md`（CSV 列约定、`state` 口径、脚本用法） |
| 交叉链接 | 仓库根 `README.md` §1.6、`docs/hyperconnect/README.md` |

**本轮修正的不一致项**（均为实测复核后改正）：

| 项 | 原表述 | 修正为 | 依据 |
| --- | --- | --- | --- |
| 比对文件数 | 510 + 1019 | **589 + 1023** | `files-diff.csv` 分组计数（only-a 585 + modified 2 + moved 2） |
| 文件级共享 | 同路径同内容 2 个 | **0 个**（另 2 个是 moved） | 无 `same` 分组行 |
| XAML 数量 | 47 | **主程序 39 / 全树 48（含剪贴板 9）** | 反编译树 `.xaml` 计数（安装目录内为 0，已编译进 BAML） |
| 反编译工程 | 9 个程序集 | **13 个工程** | `01-managed/` 子目录计数 |
| 同名二进制统计 | 75 行 | 75 行 → **去重 60 个组件**（新增 `binary-matrix-dedup.csv`） | 按 `name` 分组 |
| 驱动文件计数 | `Drivers/` 48 个文件口径写作"48 个 `.sys`" | **全装 13 个 `.sys` + 14 个 `.inf`**（`Drivers/` 48 个文件＝12 `.sys`＋13 `.inf`＋13 `.cat`＋3 `.dll`＋5 `.dat`＋1 `.exe`＋1 `.txt`） | 按扩展名分组（`files.csv`） |
| 扩展屏驱动形态 | 按 `.sys` 计数判断"PC 也无 `.sys` 显示驱动" | **UMDF 2.25 + IddCx0102 用户态驱动**（`.inf` + `.cat` + DLL） | 读 `VirtualDisplayDriver.inf` 原文 |
| `xpmcli` 命令数 | "白名单 38 条" | **映射表 38 条 ≠ CLI 命令**：`xpmcli help` 实测只有 **21 条**可执行命令 | `07-data/xpmcli-commands.csv`（[09](09-v5-v6-v7-execution-report.md) §9.3.2） |
| `*Wrapper` 数量 | "33 个 `*Wrapper` 类" | **125 个 `*Wrapper.cs`**（37 class / 58 enum / 18 struct / 12 interface） | `08-static/wrapper-methods.csv` |
| `params` 覆盖率 | "约 40%" | **177/273 有字面量、120 带参数键（44.0%）、56 带返回解析** | `08-static/params-coverage.csv` |
| `MiScreenShare` 体积差 | 2.1×「未决」 | **`.rsrc` 占增量 98.9%**（资源膨胀，非能力扩充） | `08-static/sections.csv`（PE 节表） |

---

## 6.6 未决项与风险

| 项 | 现状 | 风险 | 下一步 |
| --- | --- | --- | --- |
| ~~HC 扩展屏驱动来源~~（**屏幕扩展已移出实现范围，2026-11-04，以下为逆向证据**：驱动层存在电脑崩溃风险，暂不考虑） | **已收敛（A 级）**："自带/自装"被证伪——包内 `.sys` 0、`.inf` 0；原生 85 + JS 1667 个文件对安装关键字**全 0 命中**；本机驱动仓库 5 个 Xiaomi 包与 PC 快照**逐字节一致**（落盘仅比 PCManager 安装晚 70 秒）；HC GUI 启动与交互尝试期驱动/设备**零变化**；`padExtension` 为"未实现"桩 | 若假设"HC 自行安装驱动"会误判；HC 的扩展屏**不可用**；驱动依赖本身有崩溃风险，故不做 | **H1/H2 排除、H4（电脑管家侧实现）为唯一实现方**；仅作证据保留，不再作为待办 |
| ~~PC `mi_pc_iot_thrift` 服务端~~ | **已关闭**：555 个 PC 二进制 + 85 个 HC 二进制 + 142 个 `MiService` 二进制穷举，该管道**只存在于托管代码**、运行期不存在 | 判定"客户端孤儿端点"，`IotService` 走 timeout 分支 | 见 [08](08-v1-v2-execution-report.md) §8.3 |
| ~~`MiScreenShare.exe` 体积翻倍~~ | **已关闭**：`.rsrc` 占增量 98.9%、`.text` +6.2%、符号族持平 | —— | 可选子项：解包 `ZIPRES`/`RCDATA` 看资源内容（07 §7.3 V3-b） |
| 功能等价性 | 静态证据 + **只读 RPC 探针**（`hello`/`ping` 正常、5 个 `interconnect.*` 回 `-32601`） | 方法名/符号 ≠ 行为一致 | 只能运行期验证（本次未发任何写类调用）→ 07 §7.3 V5 |
| ~~`MiSmartShareDLL.dll`（PC）无版本资源~~ | **已确认**：PE 资源目录无 `RT_VERSION`（不是提取失败） | 无法与 `miconnect` 版本对齐 | 已关闭（07 §7.9 R-4）；版本只能按体积/符号判为"另一分支" |

> **完整验证方案**（7 条未决项 × 阶段 × 判据 × 工具 × 回写位置）见 [07-verification-plan.md](07-verification-plan.md)；
> 其中 V3/V4 已在 [07 §7.9](07-verification-plan.md#79-首轮静态结果已在起草阶段跑完可直接引用的证据清单) 跑完，证据级别从 C 升到 **A**；
> **V2 与 V1 在 2026-11-01 执行完毕**（[08](08-v1-v2-execution-report.md)），V2 已关闭；
> V1 已完成"静态 + 非交互动态 + 交互触发尝试"三段，判定收敛为 **H4（电脑管家是扩展屏唯一实现方）**；
> 屏幕扩展已于 **2026-11-04 移出实现范围**（驱动层存在电脑崩溃风险，暂不考虑），§8.2.4 的 `HC-only` 可选闭环
> 不再执行，相关证据只作逆向留存（§8.2.4 的 K1–K6 说明本机为何无法真实点击）。
> **V5（L1）/V6/V7 已在 2026-11-01 三轮执行中完成**（[09](09-v5-v6-v7-execution-report.md)）：
> V5 入站方法面 26/27 与原生一致（1 条 `system.*` 偏差）、V6 覆盖度精确化、V7 六个子项全部完成；
> 只剩 **V5 L2（行为级，需真机）**；V1 的可选 `HC-only` 闭环随屏幕扩展移出（2026-11-04）不再执行。
> 另：安装目录 `C:\Program Files\MI\XiaomiPCManager\6.0.0.39` 已被清理（4410 → 93 文件），
> 静态分析改用本地快照 `_re/XiaomiPCManager/6.0.0.39/`（4409/4410 命中），见 07 §7.0.1。

---

## 6.7 复算入口

```powershell
# 文件/程序集清单（两端）
dotnet run _re/XiaomiPCManager/06-tools/inventory.cs -- "C:\Program Files\MI\XiaomiPCManager\6.0.0.39" `
    _re/XiaomiPCManager/00-index XiaomiPCManager
dotnet run _re/XiaomiPCManager/06-tools/inventory.cs -- "C:\Program Files\MI\HyperConnect\2.0.3.566" `
    _re/XiaomiPCManager/04-diff/hyperconnect-index HyperConnect

# 差异表 + 同名二进制矩阵
pwsh -File _re/XiaomiPCManager/06-tools/compare_files.ps1
pwsh -File _re/XiaomiPCManager/06-tools/native_matrix.ps1

# 关键口径复核：应输出 modified=2 / moved=2 / only-a=585 / only-b=1019（**没有** same 分组）
Import-Csv _re/XiaomiPCManager/04-diff/files-diff.csv | Group-Object state | Select-Object Name,Count
# 同名组件去重后 60 个
(Import-Csv _re/XiaomiPCManager/04-diff/binary-matrix.csv | Group-Object name).Count

# V1/V2 全量关键字扫描（ASCII + UTF-16LE；管道名有无原生服务端）
dotnet run _re/XiaomiPCManager/06-tools/scan_keywords.cs -- "_re\XiaomiPCManager\08-static\v2-pipe-owner-scan.csv" `
    "pc:_re\XiaomiPCManager\6.0.0.39" -- "mi_pc_iot_thrift" "mi_pc_business_thrift" "mi_pc_service_thrift" "IotService"

# V1 驱动来源：DriverStore 里的 Xiaomi 包与 PC 快照 Drivers/ 逐字节比对（应全部 IDENTICAL）
Import-Csv _re/XiaomiPCManager/08-dynamic/driverstore-vs-snapshot.csv | Group-Object vsSnapshot | Select-Object Name,Count

# V6/V7 静态覆盖度（coverage_scan 四模式；约 1 分钟）
dotnet run _re/XiaomiPCManager/06-tools/coverage_scan.cs -- --mode methods `
    --out "_re\XiaomiPCManager\08-static\params-coverage.csv" --root "_re\XiaomiPCManager\01-managed"
dotnet run _re/XiaomiPCManager/06-tools/coverage_scan.cs -- --mode events `
    --out "_re\XiaomiPCManager\08-static\event-fields.csv" `
    --root "_re\XiaomiPCManager\01-managed\XiaomiPCManager\XiaomiPCManager2.Services.SmartShare"

# V7-2：CLI 命令目录（只跑 help，不执行业务）
& "_re\XiaomiPCManager\6.0.0.39\xpmcli.exe" help

# V5：三目标负向探针（native 需先启动 HC，跑完记得 Kill）
dotnet run _re/XiaomiPCManager/06-tools/v5_write_probe.cs -- --target rewrite `
    --out "_re\XiaomiPCManager\08-dynamic\v6v7\v5-probe-rewrite.json" `
    --csv "_re\XiaomiPCManager\08-dynamic\v6v7\v5-probe-rewrite.csv"
```

> 说明：`_re/` 被仓库根 `.gitignore` 忽略，属本地工作区；本目录文档为入库的可读结论。
