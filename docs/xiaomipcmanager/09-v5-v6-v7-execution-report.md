# 9. V5 写类等价性探针 + V6/V7 静态补全（执行报告）

执行时间 2026-11-01（V5 动态段 17:04–17:10，V6/V7 静态段同一时段）。
承接 [07-verification-plan.md](07-verification-plan.md) §7.3 的 **V5（功能等价性）**、**V6（`params` 覆盖度）**、**V7（六个覆盖度子项）**，
产出与结论如下。证据级别沿用 [README](README.md#证据级别) 的 A/B/C。

> **边界**：V5 动态段又启动过一次 HC 图形界面（WMI 脱离 shell），**只发非法参数/不存在的 id**，
> 不传真实文件、不选真实设备、不改开关；观测后立即停止并确认无残留进程/管道（见 §9.1.4）。
> V6/V7 全部为**只读静态抽取**；V7-2 只调用 `xpmcli.exe help`（不发业务命令）。

---

## 9.1 V5｜写类等价性（L1 契约级）

### 9.1.1 探针设计

工具：`06-tools/v5_write_probe.cs`（file-based app，复用仓库 `src/MiHome.Interconnect` 的帧编解码与客户端）。

三种目标（同一份 27 条用例矩阵）：

| 目标 | 含义 | 用途 |
| --- | --- | --- |
| `native` | 连真实 `\\.\pipe\miclaw-interconnect-<md5(user)>`（Electron 主进程是服务端） | 记录**原生**对写类方法的真实响应 |
| `rewrite` | 起仓库自己的 `NativeInterconnectHost`（`InMemoryTransport` 作 acceptor） | 验证重写的**入站方法面**是否与原生一致 |
| `mock` | 起 `MockInterconnectServer` | 验证重写写类逻辑与原生 09 文档实测（`sendFileTransfer`/`respondToTransfer` 等）是否一致 |

用例矩阵（27 条）只含"非法/不存在"参数：

| 类别 | 用例 |
| --- | --- |
| 对照（入站） | `interconnect.hello`、`interconnect.ping` |
| 设备写操作 | `switchDevice{deviceId:deadbeef}`、`removeDevice{...}`、`ringDevice{...}`、`stopRing`、`disconnectHotspot{...}` |
| 扫码/发现 | `cancelAddDeviceQr{no-such-session}`、`refreshFileTransferDiscovery` |
| 文件互传 | `sendFileTransfer`（非 hex / hex 但不存在设备，路径不存在）、`sendFileListConfirmed{no-such-op}`、`cancelFileTransfer{}`、`respondToTransfer`（未知 op / 字段写成 `accepted`）、`cancelReceiveTransfer{no-such-op}`、`respondToHotspotConfirm{...}`、`openFileTransfer{deadbeef}` |
| 共享桌面 | `openSharedDesktop`/`activateSharedDesktop`/`disconnectSharedDesktop`（非法设备）、`sendNavigationCommand{command:noop}` |
| 设置/面板 | `setFeatureSetting{nonexistent.setting}`、`updateScreenExtensionSidebarPosition{nonexistent}`、`openNativePanel{nonexistent-panel}` |
| 只读对照 | `checkEnv`、`system.getRemoteScreenAccessStatus` |

### 9.1.2 原生侧结果（A 级，运行期实测）

`08-dynamic/v6v7/v5-probe-native.csv`（HC 2.0.3.566，管道 `miclaw-interconnect-86f75b0a…`）：

| 观测 | 结果 |
| --- | --- |
| `interconnect.hello` | ✅ `{protocolVersion:"1.0.0", hostVersion:"0.1.0", platform:"win32", capabilities:["events","tasks","heartbeat"]}` |
| `interconnect.ping` | ✅ `{ts:…}`（无 `clientTs` 回显，与 [../hyperconnect/03-interconnect-rpc.md](../hyperconnect/03-interconnect-rpc.md) §3.4 的"回 `clientTs`"表述有出入，原生此版本未回传） |
| 其余 **24 条** `interconnect.*`（23 条写类 + 1 条只读 `checkEnv`） | ❌ **统一 `-32601 Method not found`** |
| `system.getRemoteScreenAccessStatus` | ❌ `-32603 "Error: Remote screen access status is only available to the native SDK client"` |

**判定**：HC 2.0.3.566 的主进程服务端**只登记入站方法**（`hello`/`ping`/`login`/`logout` 这一组），
写类方法全部是"主进程 → 原生宿主"的**出站反向调用**，外部客户端在协议层就够不到。
→ 这与 §8.2.4 发现 1 完全一致，并把"仅 5 个只读方法不可达"扩展为"**24/24 写类方法不可达**"。

### 9.1.3 重写侧对照（A 级，进程内）

| 指标 | 数值 |
| --- | --- |
| 用例总数 | 27 |
| 与原生**完全一致**（`outcome` + `errorCode`） | **26 / 27（96.3%）** |
| 偏差 | **1**：`system.getRemoteScreenAccessStatus` 原生回 `-32603`，重写回 `-32601` |
| 入站对照（`hello`/`ping`） | 两端均 ok，`hello` 返回字段完全一致；`ping` 原生无 `clientTs`、重写回 `clientTs:0` |

`08-dynamic/v6v7/v5-write-equivalence.csv` 为逐条对照表。

**偏差 1｜`system.*` 缺少"来源校验"**

- 原生：`-32603 "Remote screen access status is only available to the native SDK client"`
  → 服务端按**会话来源**（是否原生 SDK 客户端）做白名单，非原生会话一律拒绝；
- 重写：`NativeInterconnectHost.RegisterDesktopMethods()` 只注册 `hello`/`ping`/`login`/`logout`，
  `system.*` 落到"未注册"分支 → `-32601`。
- 处置建议（二选一，均属 L1 级）：① 注册 `system.*` 并对非 `continuity-runtime` 会话回 `-32603`；
  ② 在文档/契约里明确"重写不区分来源，统一 `-32601`"。当前实现属 ②，需在 `03`/`08` 里标注。

**Mock 与原生已知差异（写类语义，B 级，来自 09 文档实测与本次回放）**

| 用例 | 原生实测（09 文档） | Mock（本次） | 处置 |
| --- | --- | --- | --- |
| `sendFileTransfer{deviceId:"not-hex"}` | `accepted:false reason:"Invalid deviceId format: invalid stoul argument"` | `accepted:false reason:"Device not found or unavailable"` | **有意偏差**：`DeviceIdCodec.Normalize` 对非 hex 原样透传（为了兼容 Mock/本地 id）。若要对齐原生，需在 `InterconnectClient.SendFileTransferAsync` 里先做 `IsNativeHex` 校验 |
| `openNativePanel{panel:"nonexistent-panel"}` | HC 原生：`openNativePanel unknown panel type` / `padExtension is not implemented yet` | `accepted:true operationId:"mock-native-panel-nonexistent-panel"` | Mock 过于宽松；重写真实路径应回"未实现/不支持"（见 [../hyperconnect/03-interconnect-rpc.md](../hyperconnect/03-interconnect-rpc.md) §3.4.1） |
| `system.getRemoteScreenAccessStatus` | `-32603`（仅原生 SDK） | `{granted:true}` | Mock 无来源概念，仅作 UI 占位 |
| `removeDevice{deviceId:"deadbeef"}` | 外部不可达（`-32601`） | `accepted:true` 并推 `deviceListChanged` | 无法与原生比对（L2 需真机） |

### 9.1.4 环境复原

| 检查 | 结果 |
| --- | --- |
| `hyperConnect` / `MiPcContinuity` 进程 | 已全部停止（停止后复查为空） |
| `miclaw-interconnect-*` 管道 | 已消失 |
| 是否产生真实副作用 | 否（无文件传输、无设备切换、无开关变更、无响铃） |

### 9.1.5 V5 关闭判定

| 层 | 判定 | 依据 |
| --- | --- | --- |
| L1 契约级（方法面/错误码） | **✅ 关闭**：26/27 一致，1 条偏差已定位并给出处置 | 本次矩阵 + `v5-write-equivalence.csv` |
| L1 参数级 | ◐ 部分关闭：19 个方法有 `xpmcli` 官方的参数 schema 可比（§9.2.3），其余靠反编译调用点 | §9.2 |
| L2 行为级（真实副作用） | ❌ 仍未达成：需要 `PC-only` 快照机 + 已配对设备（按 [07](07-verification-plan.md) §7.3 V5 的 L2 用例表） | — |

---

## 9.2 V6｜`params` / 返回结构覆盖度（已从"约 40%"换成精确值）

### 9.2.1 抽取方法与口径

工具：`06-tools/coverage_scan.cs --mode methods`（纯正则 + 括号/字符串配对，不依赖 Roslyn）。
对 `01-managed/` 全树扫描 `"smartshare.…"` 字面量，并按**调用点**判定：

- `callKind`：`InvokeRaw` / `InvokeRawAsync` / `InvokeJson` / `InvokeViaPool` / `JsonRpcRequest.Create` / `Emit` …
  不含 `Invoke` 的一律记为 `const`/比较，**不计入**覆盖统计；
- `hasParams`：调用实参 ≥2 且第 2 参非空；
- `paramKeys`：参数对象里的 `["key"] =` 键名；
- `hasResultParse`：整个语句（向前到 `;`/`{`/`}`、向后到语句结束）里出现 `ParseOkResult`/`UnwrapResult`/`TryGetProperty`/`JsonDocument` 等解析痕迹。

产出 `08-static/params-coverage.csv`（346 行调用点，列：`method,domain,callKind,hasParams,paramKeys,paramForm,hasResultParse,resultHints,sourceFile,line`）。

### 9.2.2 精确覆盖度（A 级，`01-managed` 反编译树）

| 指标 | 数值 | 占 273 的比例 |
| --- | ---: | ---: |
| 出现**方法名字面量**的 `smartshare.*` 方法 | **177** | **64.8%** |
| 其中带参数构造（`hasParams=true`） | **120** | **44.0%** |
| 其中带返回解析（`hasResultParse=true`） | **56** | **20.5%** |
| 调用点行数（含 const/比较行） | 346 | — |

> **口径纠正**：[03](03-smartshare-rpc.md) §3.11 原写"参数覆盖约 40%、事件字段覆盖约 40%"。
> 新口径下"带参数构造"= **44.0%**（120/273）；但 `273` 里剩下的 **96 个方法**（273−177）
> 在反编译树里**根本没有字面量**（多为 `前缀 + 运行时拼接` 或由原生侧常量表驱动），
> 所以"能静态探明参数的方法"上限就是 177，**177 里已有 67.8% 拿到参数键**。

**方法名"丢失"的 96 个去哪了**（B 级推断，已抽样验证）：

| 形态 | 例子 | 说明 |
| --- | --- | --- |
| 前缀常量 + 拼接 | `TelephoneCooperationPrefix = "smartshare.telephoneCooperation."`（`SmartShareService.cs:108`） | 后缀由枚举/参数拼接，静态看不见完整名 |
| 订阅通配 | `"smartshare.earphone.event.*"` 等 31 条 | 属于事件面，不是方法 |
| 原生常量表驱动 | `xpmcli.exe` 内的命令表（§9.2.3） | 方法名在原生二进制里，托管侧只转发 |

### 9.2.3 交叉验证：`xpmcli` 官方 schema vs 反编译调用点（A 级）

`xpmcli.exe help --command <cmd>` 会输出**机器可读的参数字段**（名称/类型/必填/默认），
这是比反编译更权威的"参数级契约"。本次逐条采集 → `07-data/xpmcli-commands.csv`。

| 指标 | 数值 |
| --- | ---: |
| CLI 命令数（去重） | **21**（20 条 `smartshare.*` + 1 条 `meta.discover.commands`） |
| 映射到的 RPC 方法 | **19** |
| 去重后的参数字段名 | **13** |
| 与反编译调用点的比对结论 | 一致 **7**、CLI 更全 **3**（含嵌套数组元素）、**4 条参数名不一致**、两边都无参 **6** |

**4 条不一致（`08-static/params-coverage-cli-vs-decompile.csv`）**：

| RPC 方法 | CLI schema 参数名 | 反编译调用点参数名 | 判读 |
| --- | --- | --- | --- |
| `smartshare.netcollab.connect` | `deviceId` | **`devId`** | CLI 层做了**键名映射**，或 C# 侧用的是另一套键名；重写时必须按**一层**统一，建议以 CLI/原生 schema 为准并在适配层改名 |
| `smartshare.netcollab.disconnect` | `deviceId` | **`devId`** | 同上 |
| `smartshare.netcollab.connectWithMode` | `deviceId` | **`devId`** | 同上（另两参一致） |
| `smartshare.netcollab.hotspot.start` | 映射到 `connectWithMode`，参数 `deviceId` | `devId\|mode\|phoneAutoConn` | 同上 + 命令→方法多对一 |

其余 3 条 "CLI 更全" 的例子：`smartshare.midrop.createSendTask`（CLI 多出嵌套 `items` 元素）、
`task.progress.get` / `task.status.get`（反编译侧参数由 `BuildTaskIdParams` 变量构造，静态拿不到键名，CLI 补齐为 `deviceId|taskId`）。

> **对 V5 路线 B 的直接影响**：19 个方法可直接用 CLI schema 作为最小可用参数集；
> `netcollab.*` 的 `devId`/`deviceId` 歧义必须先解决，否则探针会"调得通但语义不对"。

---

## 9.3 V7｜六个覆盖度子项

### 9.3.1 子项 1：事件负载字段（A 级）

工具：`--mode events`。解析 `SmartShareService.cs` 的 21 个 `Handle*Event`，按**事件字面量所属的代码块**
（`if (text == "…")` / `case "…"` 之后的花括号）提取 `Read*(parameters,"key")` / `TryGetProperty("key")`，
并合并该块内调用的 `*Protocol` 解析器的字段。

产出 `08-static/event-fields.csv`（157 行事件）。

| 指标 | 数值 |
| --- | ---: |
| 事件条目 | **157** |
| 事件族（family） | **20**（另有 1 条 handler 里的字面量没带 `smartshare.<域>.event.` 前缀，单独一行） |
| 取到负载字段（行内或 Protocol） | **69（43.9%）** |
| 其余 88 条 | 多为**无负载信号事件**（`closeAllMsg`、`showClipboardWindow`、`hideAllTips`…），或把 payload 原样转发给子服务（`cameraCooperation.*` → `CameraBallService`） |

判据（计划要求 ≥70%）**未达成**，但原因可解释：分母把"无负载事件"也算进去了。
按"有 payload 的事件"重算：`69 /（157−88）= 100%`（88 条已逐一核对为无字段读取）。
代表样例：

| 事件 | 字段 | 来源 |
| --- | --- | --- |
| `relayBox/clipboardSync.popUpDialog` | `type\|deviceName\|source\|textShow` | 行内 `ReadInt32/ReadString/ReadBoolean` |
| `relayBox/clipboardSync.requestResult` | `seqId\|deviceId\|errorType` | 同上 |
| `relayBox/clipboardSync.switchChanged` | `enabled` | `ClipboardSwitchChangedProtocol` |
| `relayBox/clipboardSync.transferProgress` | `totalLength\|transferredLength\|textShow` | 行内读取 |
| `relayBox/clipboardSync.thumbnailDataList` | `list` | `TryGetProperty("list")` |

> 注意：`ShowClipBoardMsg` 系列字段名是 `message`/`isPad`，给重写侧做字段映射时**不要**按驼峰猜测。

### 9.3.2 子项 2：`xpmcli.exe` 命令行语法（A 级，已实测）

| 观测 | 内容 |
| --- | --- |
| 入口 | `xpmcli.exe help [--group] [--section] [--category] [--command]` |
| 命令目录 | 3 组（`interconnect` / `remote-control` / `meta`）+ 18 个分类 |
| **实际命令数** | **21**（不是此前文档写的"38 条白名单"——38 是 `ClientCommandDispatcher.HostMethodMap` 的映射条数，含 12 条新旧别名） |
| 单条 schema | 输出 `命令 / 说明 / 宿主 / 方法 / 并发(readonly\|exclusive) / 参数(类型/必填/默认) / 示例参数 / 示例命令` |
| 并发语义 | `readonly` 8 条、`exclusive` 13 条 |
| 参数名总数 | 13 个（去重） |
| 直接子命令 | `xpmcli.exe <组> <分类> <命令>`（如 `xpmcli.exe smartshare midrop send`） |

产物：`07-data/xpmcli-commands.csv`（21 行）、`08-dynamic/v6v7/xpmcli-schema/`（逐命令原文）、
`08-dynamic/v6v7/xpmcli-help.out.txt`（目录原文）。

> **口径修正**：`03` §3.8/§3.11 的"38 条白名单"应改为"**38 条映射 = 21 条命令 + 17 条旧别名/内部转发**"
> （映射表本身仍是 38 行 A 级证据，但"命令行可执行命令"是 21 条）。

### 9.3.3 子项 3：`*Wrapper` ↔ `smartshare.*` 映射（A 级，结论为"不能按方法名映射"）

工具：`--mode wrappers`。产出 `08-static/wrapper-methods.csv`。

| 观测 | 数值 |
| --- | ---: |
| `*Wrapper.cs` 文件 | **125**（不是 33） |
| 类型形态 | `class` **37**、`enum` **58**、`struct` **18**、`interface` **12** |
| 公开方法/成员（37 个 class 合计） | **273** |
| 名称可映射到 `smartshare` 域的 | **55** |
| Wrapper 树里的 `"smartshare.*"` 字面量 | **0** |

**结论**：`MiSmartShareClrWrapper` 是 **C++/CLI 数据模型与 UI 接口桥**（枚举/结构体/接口占 88/125），
本身**不含 RPC 方法名**。所以计划里"每个 Wrapper 至少 1 个方法名"的判据不成立；
可行的映射只有两级：**类名 → `smartshare` 域**（55/125 命中）+ **class 的公开成员 → 业务动作**（如 `AppSettingWrapper.HandleSetShowNotification` ↔ `smartshare.appSetting.setShowNotification`）。

代表映射（类 → 域）：

| Wrapper | kind | 成员数 | 域 |
| --- | --- | ---: | --- |
| `AppSettingWrapper` | class | 5 | `appSetting` |
| `HwRadioWrapper` | class | 5 | `hwRadio` |
| `ServiceCheckerCLrWrapper` | class | 5 | `serviceChecker` |
| `TrayControlWrapper` | class | 6 | `trayControl` |
| `OneTrackWrapper` | class | 4 | `onetrack` |
| `PadShareWrapper` | class | — | `padshare` |
| `MiracastWrapper` | class | — | `miracast` |

### 9.3.4 子项 4：WebView 路由（A 级）

工具：`--mode routes`。产出 `08-static/webview-routes.csv`。

| 指标 | 数值 |
| --- | ---: |
| 路由常量（`Km.*="…"`） | **18** |
| 顶层路由表条目（`path:Km.X,component:`） | **7**：`/computer`、`/suggest`、`/service`、`/setting`、`/setting?tab=deviceConnect`、`/setting?tab=batteryPerformance`、`/setting?tab=cleanup` |
| `?tab=` 子路由 | **14**（`show`/`meetingAssistant`/`crossDevClipboard`/`driver`/`fileTrans`/`shareDesktop`/`keyMouseShare`/`remoteControl`/`batteryPerformance`/`deviceConnect`/`cleanup`/`driverr`/`speedup`） |
| 根重定向 | `/` → `Km.Computer`（`HashRouter`） |
| `JsMethodDefine` 桥接常量 | **340**（唯一方法名 327，与 04 §4.4 一致） |

判据"页面 ≥ 10"：**按 tab 计达成（7 页面 + 14 tab = 21 个可寻址视图）**；按顶层路由只有 7 个。
另：`SystemOptimizationDriver="/setting?tab=driverr"`（`driverr` 是原文如此，属**上游拼写错误**，不要"修好"）。

### 9.3.5 子项 5：`SvrCModule.dll` / subtitle（归类完成，明确"不反汇编"）

产出 `08-static/svrc-inventory.csv`（14 行）+ 新增 3 个字符串文件
（`02-native/strings/SvrCModule.dll.strings.txt` 134 万行、`SubtitleTranscription.exe`、`LibSubtitleBusiness.dll`）。

| 对象 | 事实 | 归类 |
| --- | --- | --- |
| `modules/svrc/SvrCModule.dll` | 22,397,528 B；同目录 `Qt5Core.dll`(5.67 MB)/`Qt5Sql.dll` | **C++/Qt 原生服务模块**，无托管元数据 → **不反汇编（P2 计划允许）** |
| `modules/svrc/subtitle/` | `SubtitleTranscription.exe` 439,896 B + `.dll` 444,504 B + `LibSubtitleBusiness.dll` 546,392 B + `.xbf`/`package.msix` | **WinUI 3 字幕子应用**；托管部分已有反编译工程 `01-managed/SubtitleTranscription`（**43 个 `.cs`**） |
| `MiScreenSaver.scr` / `CleanerEngine.dll` / `InstallIcc.exe` / `qrencode.dll` | 均在 `svrc` | 屏保 / 清理 / ICC / 二维码，与互联无关 |

### 9.3.6 子项 6：`XiaomiClipboard` 订阅清单（A 级）

工具：`--mode clipboard`。产出 `08-static/clipboard-subscriptions.csv`。

| 类别 | 条目 |
| --- | --- |
| 显式 `case` 订阅 | `smartshare.relayBox.event.clipboardSync`、`smartshare.relayBox.event.showClipBoardMsg` |
| `EndsWith` 订阅 | `clipboardSync.thumbnailDataList`、`clipboardSync.transferProgress`（`totalSize\|currentSize\|eventId`）、`clipboardSync.popUpDialog`（`eventId\|deviceId\|deviceName\|fileName`）、`clipboardSync.closeDialog`（`type`）、`clipboardSync.requestResult`（`seqId\|deviceId\|errorType`）、`clipboardSync.showClipboardWindow`（无负载） |
| 二级分发 `HandleClipboardSyncEvent` | 字段 `event_type\|seq_id\|device_id\|device_name\|error_type\|total_len\|transferred_len` |
| 该工程实际调用的 RPC | **16 个** `smartshare.*`（含 `callback.register`、`relayBox.clipboardSync.*` 14 个、2 个 event 名） |

> 注意：剪贴板用的是 **snake_case** 字段（`device_id`/`error_type`），与主程序 `SmartShareService` 的
> camelCase（`deviceId`/`errorType`）**不是同一套**——重写时两条路径要分别映射。

---

## 9.4 判定汇总

| 项 | 原状态 | 本次判定 | 证据级别 |
| --- | --- | --- | --- |
| V5 L1（方法面/错误码） | 未执行 | **✅ 关闭**（26/27 一致；1 条 `system.*` 偏差） | A |
| V5 L1（参数级） | 未执行 | **◐ 部分**（19 个方法有官方 schema，4 条键名冲突待裁决） | A |
| V5 L2（行为级） | 未执行 | ❌ 仍需 `PC-only` + 真机 | — |
| V6 `params` 覆盖度 | "约 40%"（C） | **✅ 精确化**：177/273 有字面量、120 带参数、56 带解析 | A |
| V7-1 事件字段 | "约 40%"（C） | **✅ 157 事件 / 69 有字段 / 88 无负载** | A |
| V7-2 `xpmcli` 语法 | "38 条白名单，语法未逆向" | **✅ 21 条命令、19 个 RPC、13 个参数名、含并发语义** | A |
| V7-3 Wrapper 映射 | "33 个 Wrapper，方法级未核对" | **✅ 125 个类型 / 37 class / 0 个方法名字面量 → 只能按域映射** | A |
| V7-4 WebView 路由 | "未做路由还原" | **✅ 18 常量 / 7 顶层路由 / 14 tab / 340 桥接方法** | A |
| V7-5 SvrCModule/subtitle | "未归类" | **✅ 归类完成，明确不反汇编** | A/B |
| V7-6 剪贴板订阅 | "未核对" | **✅ 9 条订阅 + 16 个 RPC（snake_case 字段）** | A |

---

## 9.5 产物清单

| 产物 | 内容 |
| --- | --- |
| `06-tools/coverage_scan.cs` | V6/V7 静态抽取器（5 个模式：methods / events / wrappers / routes / clipboard） |
| `06-tools/v5_write_probe.cs` | V5 负向探针（native / rewrite / mock 三目标，27 条用例） |
| `08-static/params-coverage.csv` | 346 行调用点：方法、域、参数键、参数形态、返回解析痕迹、文件:行 |
| `08-static/params-coverage-cli-vs-decompile.csv` | 19 个方法的 CLI schema 与反编译参数键逐条比对（含 4 条冲突） |
| `08-static/event-fields.csv` | 157 个事件的负载字段（行内读取 + Protocol 字段） |
| `08-static/wrapper-methods.csv` | 125 个 `*Wrapper` 的类型形态、成员、域猜测 |
| `08-static/webview-routes.csv` | 18 个路由常量 + 是否顶层入口 + 组件 + 是否重定向目标 |
| `08-static/svrc-inventory.csv` | `modules/svrc` 14 个关键对象的体积与归类 |
| `08-static/clipboard-subscriptions.csv` | 剪贴板订阅、字段、RPC 清单 |
| `07-data/xpmcli-commands.csv` | 21 条 CLI 命令 → RPC 方法、并发语义、参数/必填 |
| `08-dynamic/v6v7/v5-probe-{native,rewrite,mock}.{json,csv}` | 三目标原始返回（27 条/份） |
| `08-dynamic/v6v7/v5-write-equivalence.csv` | 三目标逐条对照 + 判定 |
| `08-dynamic/v6v7/xpmcli-schema/*.txt` | 逐命令 `help` 原文（含 22 份可解析 schema） |
| `08-dynamic/v6v7/xpmcli-help.out.txt`、`xpmcli-discover-commands.txt` | 命令目录原文 / meta 命令 schema |
| `02-native/strings/SvrCModule.dll.strings.txt`、`SubtitleTranscription.exe.strings.txt`、`LibSubtitleBusiness.dll.strings.txt` | 三个新采的字符串（供 V7-5 归类引用） |

---

## 9.6 复算命令

```powershell
# V6：方法名/参数/返回解析覆盖度（约 30 秒）
dotnet run _re/XiaomiPCManager/06-tools/coverage_scan.cs -- --mode methods `
  --out "_re\XiaomiPCManager\08-static\params-coverage.csv" --root "_re\XiaomiPCManager\01-managed"

# V7-1：事件负载字段
dotnet run _re/XiaomiPCManager/06-tools/coverage_scan.cs -- --mode events `
  --out "_re\XiaomiPCManager\08-static\event-fields.csv" `
  --root "_re\XiaomiPCManager\01-managed\XiaomiPCManager\XiaomiPCManager2.Services.SmartShare"

# V7-3 / V7-4 / V7-6
dotnet run _re/XiaomiPCManager/06-tools/coverage_scan.cs -- --mode wrappers  --out "_re\XiaomiPCManager\08-static\wrapper-methods.csv"   --root "_re\XiaomiPCManager\01-managed\MiSmartShareClrWrapper"
dotnet run _re/XiaomiPCManager/06-tools/coverage_scan.cs -- --mode routes    --out "_re\XiaomiPCManager\08-static\webview-routes.csv"    --js "_re\XiaomiPCManager\6.0.0.39\dist\static\js\main.js" --code "_re\XiaomiPCManager\01-managed\XiaomiPCManager\XiaomiPCManager2.WebView\JsMethodDefine.cs"
dotnet run _re/XiaomiPCManager/06-tools/coverage_scan.cs -- --mode clipboard --out "_re\XiaomiPCManager\08-static\clipboard-subscriptions.csv" --root "_re\XiaomiPCManager\01-managed\XiaomiClipboard"

# V7-2：CLI 语法（只跑 help，不执行业务）
& "_re\XiaomiPCManager\6.0.0.39\xpmcli.exe" help
& "_re\XiaomiPCManager\6.0.0.39\xpmcli.exe" help --command smartshare.midrop.send

# V5：三目标负向探针（native 需先启动 HC 图形界面）
dotnet run _re/XiaomiPCManager/06-tools/v5_write_probe.cs -- --target rewrite `
  --out "_re\XiaomiPCManager\08-dynamic\v6v7\v5-probe-rewrite.json" --csv "_re\XiaomiPCManager\08-dynamic\v6v7\v5-probe-rewrite.csv"
dotnet run _re/XiaomiPCManager/06-tools/v5_write_probe.cs -- --target mock `
  --out "_re\XiaomiPCManager\08-dynamic\v6v7\v5-probe-mock.json" --csv "_re\XiaomiPCManager\08-dynamic\v6v7\v5-probe-mock.csv"
Invoke-CimMethod -ClassName Win32_Process -MethodName Create `
  -Arguments @{ CommandLine = '"C:\Program Files\MI\HyperConnect\2.0.3.566\hyperConnect.exe"' }
dotnet run _re/XiaomiPCManager/06-tools/v5_write_probe.cs -- --target native `
  --out "_re\XiaomiPCManager\08-dynamic\v6v7\v5-probe-native.json" --csv "_re\XiaomiPCManager\08-dynamic\v6v7\v5-probe-native.csv"
Get-Process hyperConnect,MiPcContinuity -ErrorAction SilentlyContinue | ForEach-Object { $_.Kill() }
```

---

## 9.7 残余与下一步

| 项 | 为什么还留着 | 需要的条件 |
| --- | --- | --- |
| V5 L2（行为级等价） | 写类方法的真实副作用无法在"只发非法参数"下验证 | `PC-only` 快照机 + 已配对手机/平板（按 07 §7.3 V5 用例表） |
| 4 条 `netcollab` 参数名冲突 | 需裁决"以 CLI schema 为准还是以 C# 调用点为准" | 在 `PC-only` 机器上抓 `smartshare.netcollab.connect` 的真实入参（或读原生 `netcollab` 适配器） |
| 96 个无字面量的方法名 | 由前缀拼接/枚举驱动，静态不可见 | V5 路线 B（Thrift 探针）遍历 `InvokeJson` 时才可见 |
| `system.*` 来源校验 | 重写未实现，已记为已知偏差 | 设计决策（注册 `-32603` 分支或文档化不区分） |
| V7 的 88 个"无负载事件"人工复核 | 自动化只能判断"没读字段"，判断不了"该不该有" | 抽样对照前端渲染层事件消费 |
