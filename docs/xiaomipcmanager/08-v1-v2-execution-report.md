# 8. V1 / V2 执行报告（动态观测 + 全量字符串扫描）

本报告是 [07-verification-plan.md](07-verification-plan.md) §7.3 中 **V1（HC 扩展屏驱动来源）** 与
**V2（`mi_pc_iot_thrift` 服务端）** 的执行结果。执行时间 2026-11-01，执行环境为**当前分析机**
（Windows 11，装有 `小米电脑管家 6.0.0.39` + `HyperConnect 2.0.3.566`），**非**计划中的专用快照 VM。

> **边界说明（必读）**：本次是"**只读观测**"——没有安装/卸载任何驱动，没有启动/停止任何服务，
> 没有启动 PCManager 图形界面。**第二轮（§8.2.4）额外启动过一次 HC 图形界面**（WMI 脱离 shell 启动，
> 观测完即停止并确认无残留进程/管道），全程未在界面上执行任何业务操作。
> **V1 的交互式触发步骤**（在界面上开启"平板扩展"）已尝试，但本机**不具备触发条件**（设备能力位为 `false`、
> 原生实现为"未实现"桩），结论见 §8.2.4；**驱动落盘的 Procmon 抓取**仍未执行，见 §8.4。
> 证据级别沿用 [README](README.md#证据级别) 的 A/B/C。

---

## 8.1 执行环境实况（同时也是重要的观测样本）

| 项 | 观测结果 |
| --- | --- |
| PCManager 服务 | `XiaomiService.exe --service`、`MAFSvr.exe`、`micont_service.exe`、`DistributedService.exe`、`dist_service.exe`、`handoff_svc.exe`、`MiPlayCastService.exe` **均在运行**（路径仍是 `C:\Program Files\MI\XiaomiPCManager\6.0.0.39\`） |
| PCManager 进程 | `XiaomiHost.exe`(24696)、`XiaomiPcHost.exe`(18840)、`XiaomiService.exe`(30180，其后重启为 24464) 在运行；**`XiaomiPCManager.exe`（主界面）未运行**（PID 均为快照时刻） |
| HC 进程 | `MiPcContinuityService.exe`（x86，来自 `…\HyperConnect\2.0.3.566\resources\native-interconnect\win32\x86\`）、`micont_service`；**`hyperConnect.exe`（Electron 主界面）未运行**（§8.2.4 第二轮曾启动，观测后已停止并确认无残留） |
| 其它 MI 产品 | `MiService.exe` / `MiDeviceService.exe`（`C:\Program Files (x86)\Timi Personal Computing\MiService\4.1.1.726\`）、`AIService.exe`（`C:\Program Files\MI\AIService\2.3.0.677\`）在运行 |

> 注意：安装目录已被清理到 **93 个文件**（见 07 §7.0.1），但**已在运行的服务进程**仍持有已删除的映像，
> 这解释了"目录里没有 `MiSmartShareHost.exe`，却仍有部分互联服务在跑"的现象。静态扫描用的是完整快照
> `_re/XiaomiPCManager/6.0.0.39/`（4409/4410 命中）。

---

## 8.2 V1｜HC 扩展屏驱动来源 —— 结论：**HC 自身不带、也不装任何驱动**

> **本能力已移出实现范围（2026-11-04），以下为逆向证据。**
> 产品判断先行：屏幕扩展要加载 / 依赖 UMDF / IddCx 虚拟显示驱动，存在引发电脑崩溃（蓝屏）的风险，
> 本项目不承担这类风险，暂不考虑；技术事实是 HC 只有 `openNativePanel{panel:"padExtension"}` 未实现桩，
> 真实落地要由电脑管家安装驱动。本节证据全部保留，用于回答「为什么不做」。

### 8.2.1 静态层（三层穷举，B 级）

| 层 | 范围 | 关键字 | 命中 |
| --- | --- | ---: | --- |
| HC 原生字符串（既有产物） | `strings-hyperconnect/` 9 个文件 | `IddCx`、`WUDF`、`install_driver`、`pnputil`、`VirtualDisplay`、`driverUrl`、`SetupCopyOEMInf`、`DiInstallDriver` | **0**（`CreateService` 8 处全是服务） |
| HC 原生二进制（本次新扫） | `resources/native-interconnect` **85 个** `.exe/.dll` | 同上 + `DriverStore`、`InfDefaultInstall` | **0** |
| HC JS（本次新扫） | `_re/HyperConnect/02-js` **1667 个** js/cjs/mjs/json（2026-11-04 重建未包含该模块树，记录保留，待验证） | 同上 | **0** |
| HC 安装清单 | `04-diff/hyperconnect-index/files.csv` 6439 项 | 扩展名 `.sys`/`.inf` | `.sys` **0**、`.inf` **0**（唯一 `.cat` 是 `resources/python-win/python.cat`） |

补充定位（ASCII 精确命中，A 级）：

| 文件 | 关键字 | 命中 | 说明 |
| --- | --- | ---: | --- |
| `win32/MiSmartShareDLL.dll` | `openNativePanel` | 7 | `interconnect.openNativePanel`（JS 侧 `Bn.openNativePanel({panel:"padExtension"})` 的对端） |
| `win32/MiSmartShareDLL.dll` | `padExtension` | 3 | `smart_share::Device…distributedCamera…padExtension`（能力位字段） |

→ **"平板扩展"面板是由原生栈提供的能力**（JS 只负责调用），但原生栈里**没有任何装驱动的代码或文件**。

### 8.2.2 动态层（本机驱动仓库，A 级）

本机 `System32\DriverStore\FileRepository` 里有 **5 个 Xiaomi 驱动包**：

| 发布名 | Original Name | Class | 版本 | 签名者 |
| --- | --- | --- | --- | --- |
| `oem106.inf` | `virtualdisplaydriver.inf` | **Display** | `01/17/2023 1.0.0.4` | Microsoft Windows Hardware Compatibility Publisher |
| `oem91.inf` | `virtualhid.inf` | HIDClass | `06/12/2025 1.0.0.6` | 同上 |
| `oem44.inf` | `virtualaudio.inf` | MEDIA | `01/17/2023 1.0.0.5` | 同上 |
| `oem108.inf` | `virtualcamera.inf` | Camera | `12/20/2023 1.0.0.2` | 同上 |
| `oem39.inf` | `xiaomibusenumerator.inf` | SoftwareDevice | `03/06/2023 1.0.0.3` | 同上 |

**关键比对**：这 5 个包共 **16 个文件，与 PCManager 快照 `MiSmartShare/Drivers/` 逐字节一致**
（`08-dynamic/driverstore-vs-snapshot.csv`，`vsSnapshot` 全部 `IDENTICAL`）。
即：**本机安装的虚拟显示驱动来自电脑管家 6.0.0.39，不是 HyperConnect**——而 HC 的安装包里连一份 `.inf` 都没有。

**时间线交叉验证（新增，A 级）**——比"内容一致"更能定来源的是**落盘时间**：

| 对象 | 创建时间（= 落盘/安装时间） |
| --- | --- |
| `C:\Program Files\MI\XiaomiPCManager\6.0.0.39`（PC 安装目录） | **2026-11-01 14:00:53** |
| `xiaomibusenumerator` / `virtualaudio` 驱动包 | 2026-11-01 **14:02:02** |
| `virtualhid` / `virtualdisplaydriver` 驱动包 | 2026-11-01 **14:02:03** |
| `virtualcamera` 驱动包 | 2026-11-01 **14:02:04** |
| `C:\Program Files\MI\HyperConnect\2.0.3.566`（HC 安装目录） | **2026-10-28 20:48:31** |

→ 5 个驱动包**全部在电脑管家安装目录建好后的 70~71 秒内**落盘（PCManager 安装程序的"装驱动"步骤），
而 HC 是 **4 天前**（10-28）装的 —— **HC 那次安装没有落任何驱动包**。
（产物：`08-dynamic/driverstore-timeline-20261101.csv`；复算：`Get-ChildItem $env:SystemRoot\System32\DriverStore\FileRepository -Directory` 的 `CreationTime`）

> 口径提示：`CreationTime` 反映**本机这一次安装**的时间，不是驱动原始发布日期（后者看 INF 的 `DriverVer`）。
> 若该机曾多次重装产品，需以同一时间窗口内的"驱动包时间 vs 产品安装时间"二次核对。

进程/设备侧同时确认：

| 检查 | 结果 |
| --- | --- |
| `Get-PnpDevice -Class Display` | MuMu Virtual Display Adapter、OrayIddDriver、AMD、NVIDIA —— **没有 Xiaomi 显示设备节点** |
| `Get-PnpDevice` 过滤 `Xiaomi|Virtual` | 只有 NDIS 虚拟网络枚举器与 MSFT 虚拟磁盘，**无 Xiaomi 设备** |
| HC 侧解释器/驱动进程 | 只有 `MiPcContinuityService.exe`(x86) + `micont_service`；无 `MiSmartShareHost`、无 `MiScreenShare` |

### 8.2.3 判定

| 假设 | 判定 | 依据 |
| --- | --- | --- |
| H2 包内自带 IddCx 驱动 | **排除** | 包内 `.inf`/`.cat`（除 python）/`.sys` 全 0；原生+JS 全 0 命中 |
| H1 运行期从云端下载驱动 | **排除**（判定见 §8.2.4） | 首轮：本机已装驱动全部可溯源到 PCManager（逐字节一致 + 落盘时间仅晚 PC 安装 70 秒），HC 安装日未落任何驱动包；第二轮：HC 侧**不存在任何安装代码路径**（`pnputil`/`devcon`/`SetupCopyOEMInf`/`DiInstallDriver` 在 85 原生 + 1667 JS 文件里全 0），且 `padExtension` 在原生侧是**未实现桩** |
| H3 纯用户态镜像（不装驱动） | **对"屏幕扩展"不成立**；只适用于 HC 的镜像/投屏能力 | HC 有 `libmirror.dll`（镜像），但扩展屏入口 `openNativePanel{panel:"padExtension"}` 在 `MiSmartShareDLL.dll 1.2.0.34` 里返回未实现；无任何显示设备节点创建代码 |
| **H4（新增）复用电脑管家已安装的 IddCx 驱动** | **收敛为唯一实现方** | PC 侧 `MiSmartShareDLL.dll` 内含 `SetDisplayConfig`×14、`VirtualDisplayDriver`、`devcon`、`pnputil`，安装期由 `pnputil /add-driver …VirtualDisplayDriver.inf /install`（14:02:03）落盘、`devcon install …XiaomiBusEnumerator.inf`（14:02:01）建节点；HC 侧同批关键字全 0 |

> 结论：**"HyperConnect 自带/自动安装驱动"这一说法不成立**（A 级：驱动仓库逐字节比对 + 三层字符串穷举 + 安装链 setupapi 原文）。
> 第二轮交互段（§8.2.4）进一步确认：**HC 2.0.3.566 的"平板扩展"是未完成能力**，它既不会装驱动、也不会建显示设备节点；
> **扩展屏的唯一实现方是电脑管家**（H4）。
> **判别口径随之改变**：不是"HC 装了哪种驱动"，而是"HC 是否把这件事委托给了电脑管家"——`HC-only` 快照机上的预期是
> **功能不可用或提示安装电脑管家**（而非"下载安装驱动"）。

---

### 8.2.4 交互触发段（2026-11-01 16:18–16:30 二次执行）

**目的**：按 [07](07-verification-plan.md) §7.3 V1「步骤 2」做"打开平板扩展 → 看驱动是否落盘"这一段。
**结论先行**：**本机不具备触发条件**——① 在线平板的能力位 `padExtension=false`（UI 按钮直接置灰）；
② HC 原生侧对 `padExtension` 的实现是**"未实现"桩**。因此本轮把能观测到的部分（启动期 + 交互尝试期）
全部落盘，并把判定从"H1/H3/H4 待分"收敛为 **H1 排除、H4 唯一实现方**。

**执行步骤与时间线**

| 步骤 | 时刻 | 动作 | 结果 |
| ---: | --- | --- | --- |
| 1 | 16:18:24 | `capture_v1_state.ps1 -Label b1`（基线） | 驱动 485 / DriverStore 835 / PnP 249 / `setupapi.dev.log` 3,259,439 B |
| 2 | 16:18:41 | 第 1 次启动 HC（`Start-Process`） | 日志有 `miclaw started (win32 x64)`（P27964），但进程随后被会话作业对象回收（b2 快照无 `hyperConnect.exe`） |
| 3 | 16:19:13 | `-Label b2`（启动命令已下发、GUI 尚未成型） | **驱动/DriverStore/PnP 零变化**；无 `miclaw-interconnect-*` 管道 |
| 4 | 16:21:37 | 第 2 次启动 HC（WMI `Win32_Process.Create`，脱离 shell job） | `hyperConnect.exe` PID 5796 + 6 个子进程（16:21:37–46）；16:21:46 拉起 `MiPcContinuity.exe` PID 7972 |
| 5 | 16:24:18 / 16:25:07 | `hc_rpc_probe.cs`（1 + 4 次会话采样） | 4/4 连上；`interconnect.hello`/`ping` 正常；`interconnect.*` 全 `-32601`（详见发现 1） |
| 6 | 16:28:34 | 读 HC 设备能力位（日志 `listFileTransferDevices`） | 2 台设备均 `online:true`（其中 1 台 `type:"pad"`、`fileTransfer:true`），但 **`padExtension:false`** |
| 7 | 16:29:55 | `-Label b3`（GUI 运行期 + 探针后） | **驱动/DriverStore/PnP 仍然零变化**；管道 417 条且 **含 `miclaw-interconnect-86f75b0a…`** |
| 8 | ~16:31 | 停止 HC 全部进程 | 复查：无 `hyperConnect`/`MiPcContinuity` 进程、无 `miclaw` 管道（环境已复原） |

**快照差分（`08-dynamic/v1-interactive/b1..b3-*`）**

| 观测面 | b1（16:18:24） | b3（16:29:55，GUI 运行中） | 差分 |
| --- | ---: | ---: | --- |
| `System32\drivers` 文件数 | 485 | 485 | **0** |
| `DriverStore\FileRepository` 包数 | 835 | 835 | **0** |
| `pnputil /enum-drivers` 行数 | 1121 | 1121 | **0**（内容逐行相同） |
| PnP 设备数 | 249 | 249 | **0**（无 `Xiaomi\VirtualDisplay` 节点） |
| `setupapi.dev.log` 偏移 | 3,259,439 | 3,259,439 | **0 字节新增**（末次写入仍是 14:02:04） |
| 进程 | — | — | **+7 `hyperConnect` +1 `MiPcContinuity`**（Electron 进程组） |
| 管道 | 436 | 417（瞬态 `mojo`/`PSHost` 抖动） | **+ `miclaw-interconnect-<md5(用户)>`** |

> 读法提示：`b2` 是"启动命令已下发但 GUI 未成型"的快照（无 `hyperConnect.exe`、无互联管道），因此它证明的是
> "**拉起动作本身不碰驱动**"；`b3` 才是"GUI 运行期"快照。两次都没有任何驱动/设备节点写入。

**发现 1｜管道方向性（A 级，运行期 + 源码双证据）**

| 证据 | 内容 |
| --- | --- |
| 运行期日志 | `[InterconnectServer] JsonRpcServer starting: protocolVersion=1.0.0 serverName=miclaw-desktop serverVersion=0.1.0` → `listening on \\.\pipe\miclaw-interconnect-86f75b0a…`（**Electron 主进程是服务端**） |
| 运行期日志 | `[NativeHostLauncher] spawning native host { args: ['--socket','\\\\.\\pipe\\miclaw-interconnect-86f75b0a…'] }` → `native host process created { pid: 7972 }`（**原生宿主是客户端**） |
| 源码 | `src-main/packages/interconnect/src/InterconnectService.js:343` `openNativePanel()` → `this.call()` → `this.server.call(...)`；契约里 `interconnect.openNativePanel` 被标为 **`command`**（`interconnect-contract/src/methods.js:108`），而 `hello`/`ping` 是 `query` |
| 探针实测 | `hello`→`{"protocolVersion":"1.0.0","hostVersion":"0.1.0","platform":"win32","capabilities":["events","tasks","heartbeat"]}`；`ping`→`{"ts":1793521507874}`；`getPlatformStatus`/`getAccountStatus`/`listDevices`/`getFeatureSettings`/`getSharedDesktopStatus` **全部 `-32601 Method not found`**；`system.getRemoteScreenAccessStatus` → **`-32603 "Remote screen access status is only available to the native SDK client"`** |

→ **外部客户端无法从 RPC 触发"平板扩展"**：`interconnect.*` 是主进程 → 原生宿主的**反向调用**，
不是服务端对外的入站方法；`system.*` 还额外做了"仅原生 SDK 客户端"的来源校验。
这条同时修正了 [../hyperconnect/03-interconnect-rpc.md](../hyperconnect/03-interconnect-rpc.md) 此前"未实测方向"的表述。

**发现 2｜"显示设备创建链"只存在于电脑管家侧（A/B 级）**

| 关键字（按二进制定位） | PC 侧 | HC 侧 |
| --- | --- | --- |
| `SwDeviceCreate`（软件设备节点创建） | `VirtualDisplay.dll` **2** | **0** |
| `devcon` / `pnputil` | `MiSmartShareDLL.dll` 3 / 1，且随包分发 `devcon.exe`、`pnputil.exe`、`DeleteDriver.exe` | **0** |
| `VirtualDisplayDriver` / `Xiaomi\VirtualDisplay`（硬件 ID） | `MiSmartShareDLL.dll` 4 / 1、`Drivers/Display/VirtualDisplayDriver.dll` 3 | **0** |
| `SetDisplayConfig`（扩展/拓扑设置） | `MiSmartShareDLL.dll` **14** | **0**（HC 只有 ffmpeg 的 `cfgmgr32` 噪声） |
| `IddCx` / `WUDFRd` / `IndirectKmd` | 在驱动 INF/二进制内 | **0** |

同名 DLL 的**代际差异**（同一个文件名，完全不同的能力集）：

| 侧 | 大小 | 版本 | 显示相关能力 |
| --- | ---: | --- | --- |
| PC `MiSmartShare\MiSmartShareDLL.dll` | 8,728,664 B | 无 `RT_VERSION`（见 §7.9 R-4） | `SetDisplayConfig`×14、`VirtualDisplay.dll`/`VirtualDisplayDriver.dll`、`pnputil`/`devcon`、`屏幕扩展` |
| HC `native-interconnect\win32\MiSmartShareDLL.dll` | 5,739,608 B | **1.2.0.34**（`Xiaomi PC Continuity`） | `openNativePanel`×7、`padExtension`×3、`not implemented yet`×4 —— **无任何显示配置/驱动代码** |

**发现 3｜HC 的 `padExtension` 是"未实现"桩（A 级字符串原文）**

`win32/MiSmartShareDLL.dll` 中 `smart_share::InterconnectAdapter` 的日志串（偏移 4,395,194 / 4,396,304）：

```text
[InterconnectAdapter] <<< openNativePanel findDevice not implemented yet
[InterconnectAdapter] <<< openNativePanel padExtension not implemented yet
[InterconnectAdapter] <<< openNativePanel unknown panel type: … padExtension is not implemented yet
[InterconnectAdapter] openNativePanel panel=… cloudService has been removed
```

渲染层也被同一事实"锁死"：`src-renderer/index.js:55037` `He = e.type==="pad" && e.online && e.capabilities.padExtension===false`
→ `:55218` `disabled: nt`（`nt` 含 `He`）→ **"开启屏幕扩展"按钮置灰**；即便强行进入，`:55010` 的
`Bn.openNativePanel({panel:"padExtension",deviceId})` 也会抛错并回退 `openSystemSettings("display")`（`:34768–34770`）。
本机实测能力位正是 `padExtension:false`（设备 `lytree的Xiaomi Pad 9 Pro Max`，`online:true`、`type:"pad"`）。

**发现 4｜驱动与设备节点确实由电脑管家安装器建立（A 级 `setupapi.dev.log` 原文）**

| 时刻 | `cmd:`（父进程工作目录 = `…\XiaomiPCManager\6.0.0.39\MiSmartShare`） | 结果 |
| --- | --- | --- |
| 14:02:00–01 | `pnputil /delete-driver .\Drivers\{Audio,HID,Display,Camera,Bus}\*.inf /force`（8 条，均 `0x490` 未找到旧包） | 安装前清理 |
| **14:02:03.638** | **`pnputil /add-driver .\Drivers\Display\VirtualDisplayDriver.inf /install`** | 发布 `oem106.inf`（Display 类） |
| 14:02:02.681 / :03.150 / :04.15 | 同形式安装 `VirtualAudio` / `VirtualHID` / `virtualcamera` | `oem44` / `oem91` / `oem108` |
| **14:02:01.839** | **`. \devcon install .\Drivers\Bus\XiaomiBusEnumerator.inf Root\XiaomiBusEnumerator`** | **创建软件设备节点**（`Created Driver Node: HardwareID - Root\XiaomiBusEnumerator`，`Signer Score - WHQL`） |

配套注册表记账：`HKLM\SOFTWARE\MI\Driver\LastScanTime = 2026-11-01 14:05`（同批二进制里 `LastScanTime`
只出现在 `XiaomiPCManager.dll` 与 `modules\svrc\SvrCModule.dll`，后者还带 `xsa.InstallDriverRequest` 等驱动安装 RPC）。
另一侧：**`HKLM\SOFTWARE\MI\HyperConnect` 键根本不存在** → 与 HC 日志的
`[InterconnectConflict] markerPresent:false / xiaomiPcManagerInstalled:false / suppressUi:false` 完全吻合
（HC 在本机并不"认为"电脑管家已安装，因此也没有走"冲突抑制 UI"分支）。

**卡点清单（为什么交互段停在这里）**

| # | 卡点 | 证据 | 影响 |
| --- | --- | --- | --- |
| K1 | 在线平板**不支持**平板扩展 | 能力位 `padExtension:false`；UI 按钮 `disabled` | 无法从界面发起 |
| K2 | HC 侧实现本身是桩 | `padExtension is not implemented yet` | 即使强行发起也无后续动作 |
| K3 | 外部客户端无法发起 | `interconnect.*` 全 `-32601`；`system.*` `-32603` | 无法用脚本替代点击 |
| K4 | Electron 未暴露无障碍树 | UIA 枚举只得到 4 层空 `Pane` | 无法用 UIA 自动化点击 |
| K5 | 不能在用户桌面抢焦点/截图 | HC 窗口在第二屏且被遮挡；`PrintWindow` 返回全白（硬件合成） | 不做盲点，避免干扰用户会话（相关截图已删除） |
| K6 | 同机双装无法分离 H3/H4 | 本机同时装了电脑管家 | 即便能触发，也无法判定"是谁装的" |

**判定更新**

| 假设 | 更新后判定 | 关键新增依据 |
| --- | --- | --- |
| H1 云端下载驱动 | **排除** | HC 侧无任何安装 API/外部工具字符串（85 原生 + 1667 JS = 0）；启动与交互期驱动目录/驱动仓库/`setupapi` 全 0 变化；`padExtension` 为桩 |
| H2 包内自带驱动 | **排除**（不变） | 包内 `.inf`/`.sys` = 0 |
| H3 纯用户态镜像 | **不适用于"屏幕扩展"**（仅适用于 HC 的镜像/投屏，`libmirror.dll`） | HC 无 `SetDisplayConfig`、无设备节点创建；扩展入口为"未实现" |
| H4 复用电脑管家已验证的实现 | **唯一实现方** | 安装链（`pnputil`/`devcon`）与运行链（`SwDeviceCreate`/`SetDisplayConfig`）全部在电脑管家侧 |

> **对 `HC-only` 快照机的预期（人类可执行清单，仍建议执行一次以形成闭环）**
> 1. 干净 Win11 只装 HC → 登录 → 配对一台**支持平板扩展**的平板（能力位需为 `true`）；
> 2. 点"开启屏幕扩展"：预期得到"未实现/失败"提示并回退到 Windows 显示设置；`drivers`/`DriverStore`/`pnputil` 不应有任何新增；
> 3. 若**确实**出现新增驱动包 → H1 复活（须同时抓 `setupapi.dev.log` 与 Procmon 三个过滤器，见 §8.4）；
> 4. 若提示"需要电脑管家"或功能不可用 → H4 闭环，可把 [05](05-diff-vs-hyperconnect.md) §5.6 的扩展屏行直接标 ❌（HC 无实现）。

---

## 8.3 V2｜`mi_pc_iot_thrift` 服务端 —— 结论：**不存在服务端实现，只有客户端常量**

### 8.3.1 全量字符串扫描（本次执行，A/B 级）

工具：`06-tools/scan_keywords.cs`（ASCII + UTF-16LE 双编码，逐二进制定位，输出命中文件/次数/上下文）。

| 范围 | 二进制数 | 说明 |
| --- | ---: | --- |
| PCManager 快照根（递归） | **555** | 覆盖 `MiSmartShare/` 146 个 + 根目录托管/原生程序集 |
| HC `native-interconnect` | **85** | 对照用 |
| 其它 MI 产品 `MiService 4.1.1.726` | **142** | 排除"IoT 服务在别的产品里"的假设 |

命中结果（`08-static/v2-keyword-scan.csv`、`v2-pipe-owner-scan.csv`、`v2-pipe-const-scan.csv`、`v2-iot-owner-scan.csv`）：

| 管道常量 | 定义位置 | 原生二进制命中 | 运行时管道是否存在 |
| --- | --- | --- | --- |
| `mi_pc_business_thrift` | `Mi.Pc.Thrift.ThriftEndpoints`（托管） | **`XiaomiHost.exe`（ASCII 1）** | ✅ 存在 |
| `mi_pc_service_thrift` | 同上 | **`XiaomiHost.exe`、`XiaomiService.exe`（各 1）** | ✅ 存在 |
| `mi_pc_ui_service_thrift` | 同上 | **`XiaomiService.exe`（1）** | ✅ 存在 |
| `mi_pc_iot_thrift` | `ThriftEndpoints.IotBusinessPipeName`（托管） | **0**（只在 `XiaomiPCManager.dll`/`XiaomiClipboard.dll` 以 UTF-16 字面量出现） | ❌ **不存在** |
| `mi_pc_remotecontrol_thrift` | 同上 | **0**（仅两个托管程序集的 UTF-16 字面量） | ❌ 不存在 |
| `mi_pc_business_event_thrift` | 同上 | **0**（同上） | ❌ 不存在 |
| `xpm2_mi_smart_share_host_thrift_v1` | 原生 | `MiSmartShareHost.exe`（1，与 SACL 串同段） | ❌（宿主进程已随安装目录清理而退出） |

`iot.*` 业务方法名同样只出现在托管侧：`IotService.GetModuleEnableAsync` 连
`mi_pc_iot_thrift` 发 `iot.get.module.enable`（`XiaomiPCManager2.Services\IotService.cs:131`），
`GetBindAsync`/`GetWifiStatusAsync` 同理。**`IotService` 在 `XiaomiPCManager.dll` 里共 20 处命中，原生侧 0 处。**

### 8.3.2 运行时管道枚举（A 级）

```
Get-ChildItem \\.\pipe\ | Where-Object Name -match 'thrift|xpm2|miclaw|interconnect'
→ mi_pc_business_thrift
  mi_pc_service_thrift
  mi_pc_ui_service_thrift
（共 422 条管道，其余无关；无 miclaw-interconnect-*，因 HC 主界面未运行）
```

与静态归属一一对应（`XiaomiHost.exe` 在跑 + `XiaomiService.exe` 在跑）。
进一步验证：`MiService 4.1.1.726`（142 个二进制）**0 命中** `mi_pc_iot_thrift`/`IotService`，
排除"IoT 服务在另一款 MI 产品里"。

### 8.3.3 判定

**V2 关闭**：`mi_pc_iot_thrift`（以及 `remotecontrol`、`business_event` 两条）在本产品的**已安装组件里没有服务端**。
它们只是托管侧的**客户端端点常量**；`XiaomiPCManager.dll` 在 IoT 刷新时连它，连不上就按 `IotService` 的
`timeout`/`failed` 分支走（日志 `IotService.GetModuleEnableAsync: timeout`）。
→ 结论从"**未定位**"改为"**已穷举确认无服务端（客户端孤儿端点）**"，
并据此修正 [01](01-architecture.md) §1.3、[03](03-smartshare-rpc.md) §3.7 的"未定位"表述。

> 残余可能（C 级、不改变结论）：服务端可能是**按需安装/云端下发**的组件（如单独的 IoT 插件），
> 或仅在特定硬件（IoT 网关联动）场景启用的模块。若后续要追，可在装了 IoT 设备的机器上枚举同名管道。

---

## 8.4 未完成项（需要快照 VM 与交互操作）

| 项 | 为什么没做 | 需要的动作 |
| --- | --- | --- |
| V1 交互式触发 | **已尝试但无法触发**（§8.2.4 K1–K6）：本机在线平板 `padExtension:false`、HC 原生实现为"未实现"桩、外部客户端无法调用、Electron 无 a11y 树、不能抢用户焦点 | 在 `HC-only` 快照机：`snapshot-A` → 配对**支持平板扩展**的平板 → 开扩展屏 → `pnputil /enum-drivers` + drivers 目录 diff → `snapshot-B`（预期：功能不可用/提示装电脑管家，驱动零新增） |
| V1 驱动落盘 Procmon | 本机无 Procmon，且不允许在分析机上跑安装型动作 | 同上机器上挂三个过滤器（`Path` 含 `\System32\drivers\`、`Path` 以 `.inf/.cat` 结尾、`Operation=CreateFile` 且 `Path` 含 `\pipe\`） |
| V2 管道持有者精确归属 | 无 `handle64.exe`（Sysinternals 未安装） | 在 VM 上跑 `handle64.exe -a -p <pid>`；或用 Process Explorer 的 Find Handle |
| V2 服务端穷举的"未安装组件" | 只能扫已安装目录 | 若追到底：在 IoT 场景机（有米家网关）上抓管道 |
| V1 "运行期是否加载显示驱动模块" | 需要读服务进程（SYSTEM 属主）的模块列表；**非提权会话下 `$p.Modules` 返回空集合（本次尝试即如此，已作废该采样）** | 管理员令牌下对 `micont_service`/`MiPcContinuityService` 逐个读 `$p.Modules`，或 Process Explorer 看 Lower Pane |
| HC 其它版本是否实现 `padExtension` | 只有 2.0.3.566 一个版本样本 | 若关注"能力演进"，取旧版/新版包对 `native-interconnect\win32\MiSmartShareDLL.dll` 跑同一组关键字（工具见 §8.6） |

> 本报告的 §8.2/§8.3 结论**不依赖**上述未完成项：V1 的"自带/自装驱动"已可证伪（A 级：包内 0 驱动文件 + 三层字符串穷举 +
> 安装链 `setupapi` 原文 + 运行期驱动/设备零变化），V2 的"无服务端实现"已完成 555 + 85 + 142 个二进制的穷举（A/B 级）。

---

## 8.5 产物清单

| 产物 | 内容 |
| --- | --- |
| `06-tools/scan_keywords.cs` | 关键字全量扫描器（ASCII+UTF-16，输出 CSV：side/rel/size/keyword/counts/offset/context） |
| `06-tools/capture_v1_state.ps1` | 交互段可复算状态采集器（`-Label`）：drivers / DriverStore / pnputil / PnP / 管道 / 进程 / 服务 / `setupapi` 偏移与尾段 |
| `06-tools/hc_rpc_probe.cs` | HC JSON-RPC 只读探针（file-based app，复用 `src/MiHome.Interconnect`）：`hello`/`ping` + 5 个 `interconnect.*` + `system.getRemoteScreenAccessStatus`，支持多点采样 |
| `06-tools/uia_dump.ps1` | UIA 只读枚举窗口树（结论：Electron 未暴露 a11y，仅 4 层空 `Pane`） |
| `08-static/v2-keyword-scan.csv` | PC 146 + HC 85 个二进制对 6 个 IoT/管道关键字的命中 |
| `08-static/v2-pipe-owner-scan.csv` | PC 555 个二进制对 4 条管道名 + `IotService` 的命中（**唯一有价值的归属证据**） |
| `08-static/v2-pipe-const-scan.csv` | `remotecontrol`/`business_event` 两条管道常量的命中（仅托管） |
| `08-static/v2-iot-owner-scan.csv` | `MiService 4.1.1.726` 142 个二进制的对照（0 命中） |
| `08-static/v1-hc-panel-scan.csv` | HC 原生对 `openNativePanel`/`padExtension` 的命中定位 |
| `08-static/v1-displaydev-scan.csv` | PC 146 / HC 85 个二进制对"显示设备创建链"关键字（`SwDeviceCreate`/`devcon`/`pnputil`/硬件 ID/`IddCx`…）的对照 |
| `08-static/v1-mirror-scan.csv` | PC/HC 对抓屏与显示配置 API（`IDXGIOutputDuplication`/`Windows.Graphics.Capture`/`SetDisplayConfig`…）的对照（HC **无** `SetDisplayConfig`） |
| `08-static/v1-smartsharedll-pc-vs-hc.csv` | 同名 `MiSmartShareDLL.dll` 的逐关键字对照（含大小/版本/SHA256；PC 8.7 MB 有显示链、HC 5.7 MB 仅 `openNativePanel` 桩） |
| `08-static/v1-hc-padpanel-stub.txt` | HC `InterconnectAdapter` "padExtension not implemented yet" 的 ASCII 窗口原文 |
| `08-dynamic/pipes-all-20261101-155916.txt` | 运行时全部 422 条管道名 |
| `08-dynamic/pipes-thrift-20261101-155916.txt` | 过滤后的 3 条 `mi_pc_*_thrift` |
| `08-dynamic/mi-services-20261101-155916.csv` | MI 系服务/进程路径快照 |
| `08-dynamic/pnp-display-20261101-155916.csv` | 显示类 PnP 设备快照（无 Xiaomi 设备） |
| `08-dynamic/driverstore-vs-snapshot.csv` | 驱动仓库 16 个文件与 PC 快照的逐字节比对（全 IDENTICAL） |
| `08-dynamic/driverstore-timeline-20261101.csv` | 5 个驱动包与两个产品安装目录的 `CreationTime` 时间线（判别"谁装的驱动"） |
| `08-dynamic/drivers-before.csv`、`pnputil-before.txt` | 驱动目录与驱动仓库的基线快照（供 VM 上 diff 用） |
| `08-dynamic/v1-interactive/b1..b3-*.{csv,txt}`（10 类 × 3 次：drivers / DriverStore / pnputil / PnP / 管道 / 进程 / 服务 / `setupapi` 偏移 / `setupapi` 尾段 / 时间戳） | 交互段三态快照（交互前 / 启动命令下发后 / GUI 运行期 + 探针后） |
| `08-dynamic/v1-interactive/hc-probe-before.json`、`hc-probe-scan.json` | 探针原始返回（4 次会话 × 8 方法；`-32601`/`-32603` 原文） |
| `08-dynamic/v1-interactive/hc-log-20261101-launch.txt` | HC `main.log` 摘录：启动、管道监听、`--socket` 拉起原生宿主、设备能力位、冲突检测状态 |
| `08-dynamic/v1-interactive/setupapi-xiaomi-driver-20261101.txt` | `setupapi.dev.log` 摘录：`pnputil /add-driver …VirtualDisplayDriver.inf /install`、`devcon install …Root\XiaomiBusEnumerator`、`/delete-driver` 清理序列 |
| `08-dynamic/v1-interactive/registry-mi-20261101.txt` | `HKLM\SOFTWARE\MI` 子键、`MI\Driver\LastScanTime`、`MI\HyperConnect` 缺失（= HC 冲突标记为 false） |

---

## 8.6 复算命令

```powershell
# V2 全量字符串扫描（PC 555 + HC 85）
dotnet run _re/XiaomiPCManager/06-tools/scan_keywords.cs -- "_re\XiaomiPCManager\08-static\v2-keyword-scan.csv" `
  "pc:_re\XiaomiPCManager\6.0.0.39\MiSmartShare" `
  "hc:C:\Program Files\MI\HyperConnect\2.0.3.566\resources\native-interconnect" `
  -- "mi_pc_iot_thrift" "mi_pc_business_thrift" "mi_pc_service_thrift" "mi_pc_ui_service_thrift" "IotService" "xpm2_"

# V2 管道归属（PC 全快照 555 个二进制）
dotnet run _re/XiaomiPCManager/06-tools/scan_keywords.cs -- "_re\XiaomiPCManager\08-static\v2-pipe-owner-scan.csv" `
  "pc:_re\XiaomiPCManager\6.0.0.39" `
  -- "mi_pc_business_thrift" "mi_pc_iot_thrift" "mi_pc_service_thrift" "mi_pc_ui_service_thrift" "IotService" "IotBusiness"

# V1 显示设备创建链对照（PC 146 + HC 85；输出 v1-displaydev-scan.csv）
dotnet run _re/XiaomiPCManager/06-tools/scan_keywords.cs -- "_re\XiaomiPCManager\08-static\v1-displaydev-scan.csv" `
  "pc:_re\XiaomiPCManager\6.0.0.39\MiSmartShare" `
  "hc:C:\Program Files\MI\HyperConnect\2.0.3.566\resources\native-interconnect\win32" `
  -- "SwDeviceCreate" "SetupDiCreateDeviceInfo" "devcon" "pnputil" "VirtualDisplayDriver" "Xiaomi\VirtualDisplay" "IddCx" "IndirectKmd" "WUDFRd"

# V1 运行时：管道 + 服务 + 显示设备
Get-ChildItem \\.\pipe\ | Where-Object Name -match 'thrift|xpm2|miclaw'
Get-CimInstance Win32_Service | Where-Object { $_.PathName -match 'Program Files\\MI\\' } |
  Select-Object State, Name, PathName
Get-PnpDevice -Class Display | Select-Object Status, FriendlyName, InstanceId

# V1 驱动来源比对（驱动仓库 vs PC 快照 Drivers/）
Compare-Object (Get-ChildItem "$env:SystemRoot\System32\DriverStore\FileRepository" -Filter 'virtualdisplaydriver.inf_amd64_*' -Directory).Name `
  (Get-ChildItem "_re\XiaomiPCManager\6.0.0.39\MiSmartShare\Drivers\Display").Name

# V1 驱动落盘时间线（判断"谁装的驱动"）
Get-ChildItem "$env:SystemRoot\System32\DriverStore\FileRepository" -Directory |
  Where-Object Name -match 'virtualdisplaydriver|virtualhid|virtualaudio|virtualcamera|xiaomibusenumerator' |
  Select-Object Name, CreationTime, LastWriteTime
Get-Item 'C:\Program Files\MI\XiaomiPCManager\6.0.0.39','C:\Program Files\MI\HyperConnect\2.0.3.566' |
  Select-Object FullName, CreationTime, LastWriteTime

# V1 安装链原文（A 级）：谁在装驱动 / 谁在建设备节点
Select-String "$env:SystemRoot\INF\setupapi.dev.log" -Pattern 'cmd: pnputil|cmd: .\\devcon' |
  Select-Object -Last 15

# V1 交互段：三态快照（每次跑一遍；Label 取 b1/b2/b3）
pwsh -File _re/XiaomiPCManager/06-tools/capture_v1_state.ps1 -Label b3
# 启动 HC（必须脱离 shell 作业对象，否则命令结束即被回收）
Invoke-CimMethod -ClassName Win32_Process -MethodName Create `
  -Arguments @{ CommandLine = '"C:\Program Files\MI\HyperConnect\2.0.3.566\hyperConnect.exe"' }

# V1 交互段：RPC 只读探针（HC GUI 运行中）
dotnet run _re/XiaomiPCManager/06-tools/hc_rpc_probe.cs -- --attempts 4 `
  --out "_re\XiaomiPCManager\08-dynamic\v1-interactive\hc-probe-scan.json"

# 同名 DLL 关键字对照（PC vs HC，输出 v1-smartsharedll-pc-vs-hc.csv 的核心字段）
$pc = "_re\XiaomiPCManager\6.0.0.39\MiSmartShare\MiSmartShareDLL.dll"
$hc = "C:\Program Files\MI\HyperConnect\2.0.3.566\resources\native-interconnect\win32\MiSmartShareDLL.dll"
foreach ($f in $pc,$hc) {
  $b=[IO.File]::ReadAllBytes($f); $a=[Text.Encoding]::ASCII.GetString($b); $u=[Text.Encoding]::Unicode.GetString($b)
  foreach ($k in 'SetDisplayConfig','padExtension','not implemented yet','SwDeviceCreate','pnputil','devcon') {
    [pscustomobject]@{ file=Split-Path $f -Leaf; keyword=$k;
      ascii=([regex]::Matches($a,[regex]::Escape($k))).Count; utf16=([regex]::Matches($u,[regex]::Escape($k))).Count }
  }
} | Format-Table -AutoSize
```

---

## 8.7 回写位置（已同步）

| 结论 | 已写回 |
| --- | --- |
| HC 不带/不装驱动；本机驱动源于 PCManager 6.0.0.39（逐字节一致） | [02](02-native-stack.md) §2.7、[05](05-diff-vs-hyperconnect.md) §5.6 |
| H4（复用电脑管家已装 IddCx 驱动）**收敛为唯一实现方**；H1/H2 排除 | 本报告 §8.2.3/§8.2.4、[07](07-verification-plan.md) §7.0/§7.3 V1、[05](05-diff-vs-hyperconnect.md) §5.6/§5.11、[06](06-summary-report.md) §6.6 |
| HC `padExtension` 为"未实现"桩（`MiSmartShareDLL.dll 1.2.0.34`） | 本报告 §8.2.4、[05](05-diff-vs-hyperconnect.md) §5.6、[../hyperconnect/03-interconnect-rpc.md](../hyperconnect/03-interconnect-rpc.md) §3.4.1 |
| 互联管道方向性：主进程=服务端、`MiPcContinuity.exe --socket`=客户端、`interconnect.*` 为反向调用 | [../hyperconnect/03-interconnect-rpc.md](../hyperconnect/03-interconnect-rpc.md) §3.1.1 |
| `mi_pc_iot_thrift` 无服务端（客户端孤儿端点） | [01](01-architecture.md) §1.3、[03](03-smartshare-rpc.md) §3.7/§3.11、[05](05-diff-vs-hyperconnect.md) §5.4.2/§5.11、[02](02-native-stack.md) §2.8、[06](06-summary-report.md) §6.6 |
| 剩余验证（VM + 交互） | [07](07-verification-plan.md) §7.3 V1/V2 的"残余"段、§7.9 R-11～R-15 |
