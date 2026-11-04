# 小米电脑管家 6.0.0.39 逆向整理 + 与小米互联服务 2.0.3.566 的差异项

本目录是对 `C:\Program Files\MI\XiaomiPCManager\6.0.0.39` 的**静态逆向整理**，并把它与
[`C:\Program Files\MI\HyperConnect\2.0.3.566`（小米互联服务 / HyperConnect）](../hyperconnect/README.md)
做**逐层差异对照**（技术栈、原生栈、互联协议、功能域、UI 形态）。

逆向产物（文件清单、托管反编译、原生字符串、对照 CSV）放在仓库根目录 `_re/XiaomiPCManager/`，
本目录只保留**可读结论**，不复制二进制。

## 采集信息

| 项 | 小米电脑管家 | 小米互联服务 |
| --- | --- | --- |
| 安装路径 | `C:\Program Files\MI\XiaomiPCManager\6.0.0.39` | `C:\Program Files\MI\HyperConnect\2.0.3.566` |
| 版本 | `6.0.0.39` | `2.0.3.566`（`2.0.3-566.production`） |
| 构建日期（文件 mtime） | 2026-09-18 | 2026-10-22（**更新约一个月**） |
| 文件数 / 体积 | 4410 / 1348 MB | 6439 / 1026 MB |
| 主体 | `XiaomiPCManager.exe`（apphost）+ `XiaomiPCManager.dll`（WPF 主程序） | `hyperConnect.exe`（Electron 主进程） |
| 互联原生栈 | `MiSmartShare\`（`micont_rtm.dll` 5.1.231.10） | `resources\native-interconnect\win32\`（`micont_rtm.dll` 6.0.456.10） |
| 前端 | 本地 WPF + WebView2（React `dist/` 1.71.0） | Electron + React 单 chunk |

## 文档索引

| 文档 | 内容 |
| --- | --- |
| [00-assets-index.md](00-assets-index.md) | **反编译资产总索引（唯一入口）**：`_re/` 分层/体积/来源、安装快照分类、六项互联能力→资产映射、三套文档的有效/过时/重复判定、查询路径与复算命令 |
| [01-architecture.md](01-architecture.md) | 进程/组件/技术栈、启动链路、命名管道拓扑（谁提供、谁消费） |
| [02-native-stack.md](02-native-stack.md) | `MiSmartShare` 原生栈清单、版本与构建来源、与 HyperConnect 原生栈的同名对照 |
| [03-smartshare-rpc.md](03-smartshare-rpc.md) | 互联 RPC 契约：Apache Thrift over 命名管道、`smartshare.*` 273 个方法名、回调与事件、客户端命令 |
| [04-modules-and-ui.md](04-modules-and-ui.md) | 托管程序集、WPF/WinUI/Web 三层 UI、`modules/svrc` 服务模块、独立子进程 |
| [05-diff-vs-hyperconnect.md](05-diff-vs-hyperconnect.md) | **差异项总表**：二进制、协议、功能能力矩阵、产品形态、对未收录能力的提示 |
| [06-summary-report.md](06-summary-report.md) | **本轮总结报告**：任务/方法/证据分级、四层差异分类、协议对照、对本项目的结论、未决项、产出与自洽性修正 |
| [07-verification-plan.md](07-verification-plan.md) | **未决项验证计划**：7 条未决项 × 可验证性、目录漂移门禁（P-1）、阶段与工作量、逐项判据、工具/里程碑/风险、**静态与运行期证据账（§7.9，R-1～R-21）** |
| [08-v1-v2-execution-report.md](08-v1-v2-execution-report.md) | **V1/V2 执行报告**：HC 驱动来源（三层穷举 + 本机驱动仓库逐字节比对 + `setupapi.dev.log` 安装链原文 → H1/H2 排除、H4 收敛为唯一实现方）、`mi_pc_iot_thrift` 全量扫描（→ "客户端孤儿端点"）、**交互触发段三态快照 + RPC 探针 + `padExtension` 桩定位（§8.2.4）**、运行时管道/服务/设备快照、未完成项与复算命令 |
| [09-v5-v6-v7-execution-report.md](09-v5-v6-v7-execution-report.md) | **V5/V6/V7 执行报告**：写类等价性三目标探针（native 24/24 `-32601`、重写 26/27 一致、1 条 `system.*` 偏差）、`params` 覆盖度精确化（177/273）、`xpmcli` 21 条命令、事件字段 157/69、`*Wrapper` 125 个、路由 18/7/14、`svrc` 归类、剪贴板 9 订阅 |
| [10-login-chain.md](10-login-chain.md) | **登录（账号 / SSO）链路**：`request_login` → `mi_pc_business_thrift` → `XiaomiHost` + `SvrCModule::MiscModule` → `\\.\pipe\B582BD8E-…` → MiService `AIotExService` → `MiUserLogon.exe`（CEF `sso.pc.mi.com`）；含结果字段、令牌落盘、事件推送与 HyperConnect 差异 |

逆向明细（可复算）：

> `_re/` 已被仓库根 `.gitignore` 忽略，属**本地工作区**（不入库）；下面的路径是复现后的落点。

| 产物 | 说明 |
| --- | --- |
| `_re/XiaomiPCManager/00-index/README.md` | 产物目录说明、CSV 列约定、`state` 口径、复现命令、常用 grep 入口 |
| `_re/XiaomiPCManager/00-index/files.csv` | 全量文件（rel, size, sha256, kind），4410 行 |
| `_re/XiaomiPCManager/00-index/assemblies.csv` | 托管程序集（name/version/TFM/类型数），241 行 |
| `_re/XiaomiPCManager/00-index/assembly-refs.csv` | 托管程序集引用关系 |
| `_re/XiaomiPCManager/6.0.0.39/` | 安装目录逐字节快照（4410 文件 / 1348.2 MB；含 `MiSmartShare/`、`Drivers/`、`dist/`、`modules/`） |
| `_re/XiaomiPCManager/01-managed/` | ilspycmd 反编译工程（**21 个工程**：15 业务 + 6 框架再发行；主程序 1896 类型 / 604 文件 / 39 个 XAML） |
| `_re/XiaomiPCManager/02-native/strings/` | 关键原生二进制的 ASCII/UTF-16 字符串（**28 份**，含管道名、源码路径、日志前缀） |
| `_re/XiaomiPCManager/03-ida/` | IDA 伪代码：**71 个目标 / 78,263 文件 / 447.1 MB**（每目标 `.pseudo.c` + 函数级 `.c`） |
| `_re/XiaomiPCManager/02-native/native-inventory.csv` | 原生栈清单（214 项：体积/架构/版本） |
| `_re/XiaomiPCManager/04-diff/files-diff.csv` | 两端文件级差异（1608 行：same 0 / modified 2 / moved 2 / only-a 585 / only-b 1019） |
| `_re/XiaomiPCManager/04-diff/binary-matrix.csv` | 同名二进制对照（75 行：版本/体积/架构/同构判断） |
| `_re/XiaomiPCManager/04-diff/binary-matrix-dedup.csv` | 上一张表的去重版（60 行，按 `name` 一行 + `pcCount`/`hcCount`），**统计时用这张** |
| `_re/XiaomiPCManager/04-diff/strings-hyperconnect/` | HyperConnect 侧同款二进制的字符串（用于对照） |
| `_re/XiaomiPCManager/07-data/pcmanager-smartshare-methods-clean.txt` | 273 个 `smartshare.*` 方法名（来自 `MiSmartShareHost.exe`） |
| `_re/XiaomiPCManager/07-data/smartshare-domains.csv` | 上述方法按 36 个功能域计数 |
| `_re/XiaomiPCManager/07-data/hyperconnect-interconnect-names.txt` | HyperConnect 原生 `MiSmartShareDLL.dll` 里的 45 个 `interconnect.*` 名称 |
| `_re/XiaomiPCManager/08-static/sections.csv` | PE 节表（5 个二进制 × 6 节：`vsize`/`rawsize`/`entropy`），V3「体积翻倍＝资源膨胀」的依据 |
| `_re/XiaomiPCManager/08-static/pe-resources.csv` | PE 资源目录类型 + `FileVersionInfo`，V4「PC 侧无 `RT_VERSION`」的依据 |
| `_re/XiaomiPCManager/08-static/mss-symbols.csv` | `MiScreenShare.exe` 两侧 10 个符号族的命中数（PC vs HC） |
| `_re/XiaomiPCManager/08-static/v1-smartsharedll-pc-vs-hc.csv` | 同名 `MiSmartShareDLL.dll` 逐关键字对照（36 行：PC 8.7 MB 有 `SetDisplayConfig`×14/`pnputil`/`devcon`，HC 5.7 MB 只有 `openNativePanel`×7 + `padExtension` 桩 ×3） |
| `_re/XiaomiPCManager/08-static/v1-displaydev-scan.csv`、`v1-mirror-scan.csv` | "显示设备创建链"与"抓屏/显示配置 API"的两端对照（HC 侧 `SetDisplayConfig`/`SwDeviceCreate` 全 0） |
| `_re/XiaomiPCManager/08-dynamic/v1-interactive/` | 交互触发段产物：三态快照 `b1..b3-*`、`hc-probe-*.json`、`hc-log-20261101-launch.txt`、`setupapi-xiaomi-driver-20261101.txt`、`registry-mi-20261101.txt` |
| `_re/XiaomiPCManager/08-static/params-coverage.csv` | V6：346 行 `smartshare.*` 调用点（方法/域/参数键/参数形态/返回解析/文件:行） |
| `_re/XiaomiPCManager/08-static/params-coverage-cli-vs-decompile.csv` | V6：19 个方法的 CLI schema 与反编译参数键逐条比对（含 4 条 `netcollab` 键名冲突） |
| `_re/XiaomiPCManager/08-static/webview-params-coverage.csv` | V8：273 行 WebView 前端（`main.js`）参数覆盖（是否进包 / ip() 调用次数 / 参数键） |
| `_re/XiaomiPCManager/08-static/webview-vs-csharp-crosscheck.csv` | V8：前端参数键与 C# 反编译侧（`params-coverage.csv`）逐方法对照 + 判定（0 个键名冲突） |
| `_re/XiaomiPCManager/08-static/event-fields.csv` | V7-1：157 个事件的负载字段（行内 `Read*` + `*Protocol` 字段） |
| `_re/XiaomiPCManager/08-static/wrapper-methods.csv` | V7-3：125 个 `*Wrapper` 的类型形态/公开成员/域猜测 |
| `_re/XiaomiPCManager/08-static/webview-routes.csv` | V7-4：18 个路由常量、7 个顶层路由入口、重定向目标 |
| `_re/XiaomiPCManager/08-static/svrc-inventory.csv` | V7-5：`modules/svrc` 14 个关键对象的体积与归类 |
| `_re/XiaomiPCManager/08-static/clipboard-subscriptions.csv` | V7-6：剪贴板订阅、字段（snake_case）与该工程调用的 16 个 RPC |
| `_re/XiaomiPCManager/07-data/xpmcli-commands.csv` | V7-2：21 条 CLI 命令 → RPC 方法、并发语义、参数/必填 |
| `_re/XiaomiPCManager/08-dynamic/v6v7/` | V5 三目标探针（`v5-probe-{native,rewrite,mock}` + `v5-write-equivalence.csv`）、`xpmcli-schema/` 逐命令原文 |
| `_re/XiaomiPCManager/00-index/install-drift-snapshot.csv` | 安装目录快照 `6.0.0.39/` 与基线的一致性报告（4409 present / 0 missing） |

## 结论速览

1. **两者不是同一产品的两个版本号，而是同一原生引擎上的两套产品外壳**：
   互联核心（`micont_rtm.dll` / `micontinuity_sdk.dll` / `MiSmartShareDLL.dll` / `MiScreenShare.exe`）
   在两边都存在，且**源码根目录不同**（`D:\workgroup\XiaomiPCManager2\…` vs `D:\workgoup\pc-continuity-app\…`），
   属于**同族代码、不同产品线的独立构建**，HyperConnect 的互联 runtime 更新（`5.1.231.10` → `6.0.456.10`）。
2. **协议换了一代**：电脑管家是 **Apache Thrift（TBinaryProtocol）over 命名管道**，
   业务载荷再包一层 JSON（`UiBusiness.InvokeJson(method, json)`），方法名统一 `smartshare.*`；
   HyperConnect 是 **JSON-RPC 2.0 over `\\.\pipe\miclaw-interconnect-<md5(用户名)>`**，方法名 `interconnect.*`，
   原生侧直接实现适配器（`[QrCodeAdapter]`/`[DeviceAdapter]`/`[FileAdapter]`…）。
3. **原生能力被大幅裁剪**（同一 `MiSmartShareDLL.dll` 的符号计数）：
   `Earphone` 462→0、`Telephone` 71→0、`NfcShare` 41→0、`CameraCoop` 40→0、`Samba` 7→0、
   `Miracast` 409→4、`PadShare` 210→12、`PadCoop` 116→5；
   反向新增 `SharedDesktop` 0→109、`RecentApps` 0→50。→ HyperConnect **专做**「文件互传 + 共享桌面 + 最近应用接续 + 剪贴板 + 网络协同」
   （扩展屏仅为桩，且本项目已于 2026-11-04 移出该能力范围），
   **放弃**耳机、通话协作、NFC 触碰、分布式相机、平板协同、SMB 远程文件管理、投屏接收。
4. **电脑管家的互联面更宽**：`MiSmartShareHost.exe` 内含 **273 个 `smartshare.*` 方法名 / 36 个功能域**
   （`padshare` 35、`desktop` 27、`relayBox` 25、`earphone` 22、`midrop` 19、`handoff` 15、`telephoneCooperation` 12、`miracast` 12 …）。
5. **UI 形态不同**：电脑管家是 `XiaomiPCManager.exe`（apphost）→ `XiaomiPCManager.dll`（**.NET 8 WPF**，1896 类型、
   主程序 39 个 XAML（全树 48，含 `XiaomiClipboard` 的 9 个））+ **WebView2 承载的 React 页面**（`dist/` 1.71.0）
   + 独立子进程（`XiaomiClipboard.exe`、`OSDLauncher.exe`、`XaAppStore.exe`、
   `modules/svrc/subtitle` 的 WinUI 3 字幕应用…）；HyperConnect 是 **Electron 单壳**，
   且主进程里还有 **≈1665 个 TS 模块的 miclaw Agent 平台**（互联只占 30 个模块）。
6. **文件级几乎没有共享**：两端 589 + 1023 个 dll/exe/sys/node/json（`.dll/.exe/.sys/.node/.json/.ini/.cfg/.xml/.asar/.yml/.yaml`）
   中，**同路径同内容 0 个**；`moved` 2 个（`vcruntime140*.dll`，内容相同但换了目录）、
   `modified` 2 个（`Channel.ini`、`Uninstall.exe`），其余 585 / 1019 个全部只在各自一侧。
7. 电脑管家额外带 **系统工具属性**：`modules/svrc`（Qt 原生模块 `SvrCModule.dll` 22 MB：壁纸/屏保、垃圾清理、ICC 色彩、字幕）、
   `Plugins`（`CleanerEngine`、`netfilter2`、`7z`）、`XaAppStore`、驱动管理、OSD 屏显等 —— 这些与互联无关，HyperConnect 完全没有。
8. **已完成的动态/全量验证**（详见 [08](08-v1-v2-execution-report.md)）：
   `mi_pc_iot_thrift` 在 555+85+142 个二进制中零原生命中、运行时也不存在 → **客户端孤儿端点**（V2 关闭）；
   HyperConnect 的驱动关键字在原生 85 + JS 1667 个文件中零命中，而本机 DriverStore 里的 5 个 Xiaomi 驱动包
   **16 个文件与电脑管家 `MiSmartShare/Drivers/` 逐字节一致** → 驱动来自电脑管家，HC **既不自带也不自装**。
9. **扩展屏判定已收敛（H4；该能力已于 2026-11-04 移出实现范围，以下为逆向证据）**：交互触发段（启动 HC GUI → 拉起原生宿主 → 只读 RPC 探针 → 三态快照）证明
   HC 侧 `drivers`/`DriverStore`/PnP/`setupapi.dev.log` **零变化**，扩展入口 `openNativePanel("padExtension")`
   在 `MiSmartShareDLL.dll 1.2.0.34` 里是 `padExtension is not implemented yet` 桩，在线平板能力位
   `padExtension:false` 使按钮置灰；驱动与设备节点由电脑管家安装器建立（`devcon`/`pnputil` 原文）
   → **H1/H2 排除，电脑管家是扩展屏唯一实现方**；屏幕扩展移出的产品原因是依赖驱动存在电脑崩溃风险，暂不考虑，
   `HC-only` 快照机闭环相应取消（§8.2.4）。
10. **V5/V6/V7 已收口**（详见 [09](09-v5-v6-v7-execution-report.md)）：HC 主进程服务端**只登记入站方法**
    （24 条 `interconnect.*`（23 条写类 + `checkEnv` 只读对照） 负向调用全部 `-32601`），重写入站方法面与原生 **26/27 一致**
    （唯一偏差是 `system.getRemoteScreenAccessStatus` 的来源校验）；`params` 覆盖度精确到
    **177/273 有字面量、120 带参数键、56 带返回解析**；`xpmcli` 实际 **21 条命令**（不是 38）；
    事件字段 **157 事件/69 有字段**、`*Wrapper` **125 个**、路由 **18/7/14**、剪贴板 **9 订阅 + 16 RPC**。

## 复现方式

```powershell
# 1) 文件/程序集清单（两端各跑一次）
dotnet run _re/XiaomiPCManager/06-tools/inventory.cs -- "C:\Program Files\MI\XiaomiPCManager\6.0.0.39" `
    _re/XiaomiPCManager/00-index XiaomiPCManager
dotnet run _re/XiaomiPCManager/06-tools/inventory.cs -- "C:\Program Files\MI\HyperConnect\2.0.3.566" `
    _re/XiaomiPCManager/04-diff/hyperconnect-index HyperConnect

# 2) 文件级差异 + 原生栈对照
pwsh -File _re/XiaomiPCManager/06-tools/compare_files.ps1
pwsh -File _re/XiaomiPCManager/06-tools/native_matrix.ps1

# 3) 原生字符串（管道名/源码路径/日志前缀的来源）
dotnet run _re/XiaomiPCManager/06-tools/strings.cs -- _re/XiaomiPCManager/02-native/strings `
    "<MiSmartShare 下各 dll/exe>"

# 4) 托管反编译
ilspycmd -p -o _re/XiaomiPCManager/01-managed/XiaomiPCManager `
    "C:\Program Files\MI\XiaomiPCManager\6.0.0.39\XiaomiPCManager.dll"
```

## 证据级别

| 级别 | 含义 | 本文档中的例子 |
| --- | --- | --- |
| **A** | 源码级（反编译得到的 C#、可读的 TS/JS 源码） | `ThriftEndpoints.cs`、`MiSmartShareHostRpcClient.cs`、WebView 契约类 |
| **B** | 二进制字符串/符号级（可 grep 到明确名字，但无法读实现） | `xpm2_mi_smart_share_host_thrift_v1`、`[MiSmartShareHost] JSON-RPC request …`、模块符号计数 |
| **C** | 结构/统计推断（文件清单、体积、版本号、目录命名） | 体积对比、`only-a/only-b` 统计、架构（x64/x86）判断 |

> 计数类结论（如「`Earphone` 462→0」）来自**字符串子串命中数**（ASCII + UTF-16，大小写敏感），
> 只能证明「该名字是否仍在二进制里」，不能证明功能是否等价 —— 属于 B/C 级，正文已标注。
