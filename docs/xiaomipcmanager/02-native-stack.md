# 2. 原生栈：`MiSmartShare`（小米电脑管家 6.0.0.39）

本章只谈**原生（C/C++）**部分：目录族谱、版本与**构建来源**、宿主进程、与 HyperConnect
`resources/native-interconnect/` 的同名对照、两端独占项、驱动/虚拟设备，以及没查清的缺口。

数据来源：`_re/XiaomiPCManager/02-native/native-inventory.csv`（214 项，含体积/架构/版本）、
`00-index/files.csv`、`04-diff/binary-matrix.csv`（75 行同名对照、同一名字多路径时会有多行）、
其去重版 `04-diff/binary-matrix-dedup.csv`（**60 行**，每名字一行 + `pcCount`/`hcCount`）、
`02-native/strings/*.strings.txt` 与 `04-diff/strings-hyperconnect/*.strings.txt`。
证据级别沿用 [README](README.md#证据级别) 的 A/B/C。

## 2.1 目录族谱与体量

| 目录 | 文件数 | 体积 | 内容 |
| --- | ---: | ---: | --- |
| `MiSmartShare/`（根） | 152 | — | 互联运行时、业务 DLL、宿主 exe、媒体/加密/网络三方库 |
| `MiSmartShare/Assets/` | 706 | — | 图标、音效、资源（绝大多数是资源文件，不含代码） |
| `MiSmartShare/Drivers/` | 48 | — | 驱动包：虚拟音频/相机/显示器/HID、`VirtualFileSystem2.sys`、Realtek BT/WLAN（含 `rtwlane601.sys` 8.3 MB、`mtkwlan.dat` 13 MB） |
| `MiSmartShare/handoff/` | 11 | — | 接续（Handoff）子服务：`dist_handoff_srv.dll` 7.66 MB、`handoff_svc.exe`、abseil/re2（gRPC 风格依赖） |
| **合计** | **917** | **385.1 MB** | 占总体积（1348 MB）的约 29% |

对照：HyperConnect 的 `resources/native-interconnect/` 只有 **175 个文件 / 192.8 MB**，
但它的 `resources/` 总量是 672.7 MB（多出来的是 `app.asar`、`python-win`、`mingit`、`aisearch` 等 **Agent 平台**资产，
与互联无关）。→ 互联网关体积 PCManager 更大，**多出来的是驱动、Samba、投屏、音频、平板/多设备族**。

## 2.2 构建来源：三层仓库，基础 SDK 同源

字符串里保留了 `__FILE__` 路径，可以直接读出编译时的仓库布局。三种不同的根路径在 PCManager 侧同时存在，
说明它的安装包是**多个仓库的产物拼装**（而 HyperConnect 的互联栈只有两个根）。

| 层 | 组件 | PCManager 版本 / 构建根 | HyperConnect 版本 / 构建根 | 证据 |
| --- | --- | --- | --- | --- |
| **基础 SDK**（`miconnect`） | `micont_rtm.dll` | `5.1.231.10`<br>`D:\Users\lyt\Code\autoPackage\miconnectBuild\miconnect\native\runtime\…` | `6.0.456.10`<br>**同一路径** `…\miconnectBuild\miconnect\native\runtime\…` | **B**（两侧字符串里 `autoPackage\miconnectBuild\miconnect\native\…` 命中数 79/80） |
| 基础 SDK | `micontinuity_sdk.dll` | `5.1.231.10`<br>`…\miconnect\native\sdk\src\core\channel\miplay_roster.cpp` | `6.0.456.10`<br>同一路径 | **B**（两侧 `autoPackage\…\native\sdk\…` 命中数 43/43） |
| 基础 SDK | `micont_service.exe` | `5.1.231.10`<br>pdb `C:\Users\lyt.DESKTOP-MBR0UGJ\5.1.231.10\windows\cache\windows\svc\micont_service.pdb` | `6.0.456.10`<br>pdb `…\6.0.456.10\windows\…` | **B**（版本目录名＝版本号，自动化打包流水线） |
| **互联业务层** | `MiSmartShareDLL.dll` | 无版本资源，8.32 MB | `1.2.0.34`，5.47 MB | **C**（PE 版本资源） |
| 互联业务层 | `MiScreenShare.exe` | `1.0.0.999`，12.15 MB<br>`D:\workgroup\XiaomiPCManager2\src\MiSmartShare\MiScreenShare\{pipe,screencast,onetrack}` | `1.0.0.999`，**25.70 MB**<br>`D:\workgoup\pc-continuity-app\src\MiScreenShare\…` | **B**（字符串 + **C**（体积） |
| 互联业务层 | `MiDropTransfer.dll` | 无版本，1.48 MB<br>`…\MiService\src\TimiSDK\src\pipe2\IPC\Sources\IPCAsync.cpp`（PC 侧 `MiSmartShareDLL.dll` 里也出现该路径） | 无版本，1.48 MB<br>`D:\workgoup\pc-continuity-app\src\boost_1_78_0\…` + 同 `MiService\src\TimiSDK` 路径 | **B** |
| **产品壳/宿主** | `MiSmartShareHost.exe` | `6.0.0.39`，1.68 MB<br>`D:\code\XiaomiPCManager2\src\MiSmartShare\MiSmartShareHost\{host_main.cpp,src\rpc_method_registry.cpp,…}` | **不存在** | **B** |
| 产品壳/宿主 | `MiPcContinuity.exe` | 不存在 | `0.20 MB`，`D:\workgoup\pc-continuity-app\src\MiPcContinuity\MiPcContinuity.cpp` | **B** |

三个关键结论：

1. **`micont_rtm` / `micontinuity_sdk` 是同一份源码（`miconnect`）的两个构建**——
   版本号 `5.1.231.10` → `6.0.456.10`，源码路径完全一致，连 protobuf 3.x 的
   `D:\temp\protobuf-21.12\…` 中间目录都一样。**所以「互联底层」不是重写，而是同一 SDK 的版本升级**。
2. **业务层不是同一仓库**：PCManager 走 `XiaomiPCManager2\src\MiSmartShare\…`（并且混入了
   `D:\code\`、`D:\workgroup\`、`D:\workspace\workspace\MiService\` 三种根），
   HyperConnect 走 `pc-continuity-app\src\…`（一个根，拼写为 `workgoup`——不是笔误，两边字符串里都是 `workgoup`）。
3. **`TiMiSDK\pipe2\IPC` 被两边共用**——PCManager 的 `MiSmartShareDLL.dll` 与 HyperConnect 的
   `MiPcContinuity.exe` / `MiDropTransfer.dll` 都含 `D:\workspace\workspace\MiService\src\TimiSDK\src\pipe2\IPC\Sources\{IPCAsync,IPCClient,IPCServer}.cpp`
   路径，说明**跨进程管道基座**（`IPCAsync`）是复用的第三方组件。

## 2.3 宿主进程清单

| 可执行文件 | 版本 | 职责（依据字符串/导出） | 证据 |
| --- | --- | --- | --- |
| `MiSmartShareHost.exe` | `6.0.0.39` | **互联主宿主**：Thrift 服务端 `xpm2_mi_smart_share_host_thrift_v1`，装配 `rpc_method_registry`/`feature_settings`/`host_sta_dispatcher`/`power_save_mode_controller`，日志前缀 `[MiSmartShareHost] JSON-RPC request id={} thriftMethod={} rpcMethod={} params={}` | **B**（源码文件路径 + 日志串） |
| `micont_service.exe` | `5.1.231.10` | `miconnect` 体系的 Windows 服务壳（`windows\svc\micont_service.pdb`） | **B** |
| `MiScreenShare.exe` | `1.0.0.999` | 投屏/跨屏协作：`screencast/player/AudioDecode.cpp`、`pipe/pipe_to_mishare.cpp`、`onetrack/…` | **B** |
| `MiPCAudio.exe` | `2.1.5112421` | 小米妙播（PC 音频接入/输出） | **B**（PE 描述「小米妙播服务框架」） |
| `MiPlayCastService.exe` | `3.0.4061910` | Miplay 投播服务框架 | **B** |
| `mistreamservice.exe` | 无版本，9.67 MB | 流媒体服务（`MiStreamService.dll` 配套） | **C** |
| `SambaServer.exe` / `sambaservice.dll` | `1.0.0.0` | SMB 共享（`SMBLibrary.dll` 托管实现 + `dokan2.dll` 文件系统代理） | **C** |
| `distfile.exe` / `dist_service.exe` / `DistributedService.exe` | — | 分布式文件（`lyra_dist_*` 族 + `dist_fs_svr_sdk.dll`） | **C** |
| `MiDistributedCameraBroker(32).exe` | — | 分布式相机中转（x64/x86 双份） | **C** |
| `handoff_svc.exe` | — | 接续服务（`handoff/` 子目录） | **C** |
| `devcon.exe` / `pnputil.exe` / `DeleteDriver.exe` / `FixServiceTool.exe` | 微软/自带工具 | **安装/卸载驱动**用工具链 | **C** |
| `MAFSvr.exe` / `MiSmartShareDevice.exe` / `MiSmartShareHandoff.exe` | — | 设备侧/接续的辅助进程 | **C** |

> `MiSmartShareHost.exe` 是**这版电脑管家互联的核心宿主**：它是唯一同时具备
> 「Thrift 服务端 + `smartshare.*` 方法注册表 + 特性开关（`feature_settings.cpp`）」的进程，
> 见 [03-smartshare-rpc.md](03-smartshare-rpc.md)。

## 2.4 `MiSmartShareDLL.dll`：两代的形态差异

同名 DLL 在两端的**内部结构完全不同**（同一名字，不同产品分支）：

| 符号（字符串子串命中数） | PCManager | HyperConnect |
| --- | ---: | ---: |
| `continuity_rpc_host` | 0 | 12 |
| `rpc_host` | 0 | 16 |
| `QrCodeAdapter` | 0 | 35 |
| `DeviceAdapter` | 0 | 36 |
| `FileAdapter` | 0 | 143 |
| `AccountAdapter` | 0 | 16 |
| `ContinuityAdapter` | 0 | 108 |
| `EventBus` | 0 | 10 |
| 体积 / 版本 | 8.32 MB / 无版本 | 5.47 MB / `1.2.0.34` |

解读（**B** 级）：

- **HyperConnect 版**把 RPC 宿主、事件总线、五个业务适配器**编进了同一个 DLL**，
  由它独占 `\\.\pipe\miclaw-interconnect-*`（见 [../hyperconnect/03-interconnect-rpc.md](../hyperconnect/03-interconnect-rpc.md) §3.10）。
- **PCManager 版**没有这些符号，它的 RPC 面被搬到独立进程 `MiSmartShareHost.exe`（Thrift 实现），
  DLL 本体更偏向"引擎 + 能力实现"，由 `MiSmartShareClrWrapper.dll`（C++/CLI）在**主程序进程内**调用。
- 佐证 PCManager 是"进程内 .NET 互操作"形态：`MiSmartShare/Ijwhost.dll`、
  `Microsoft.Extensions.DependencyInjection.dll`、`System.Text.Json.dll`（10.0.25）、
  `System.Diagnostics.DiagnosticSource.dll` 全在这个目录 —— HyperConnect 侧**没有** `Ijwhost.dll`（纯原生 + JSON-RPC 管道）。

## 2.5 与 HyperConnect 的 75 项同名对照

`04-diff/binary-matrix.csv`（75 行；同一名字出现在多个子目录时会出现多行，例如 `cares.dll`/`libcurl.dll`/`zlib1.dll`；
按 `name` 去重后为 **60 个唯一组件**，见 `04-diff/binary-matrix-dedup.csv`）。
按"是否有实质变化"分组：

### 2.5.1 完全一致（同版本、同体积、同架构）

`avcodec.dll 60.36.100`、`avdevice 60.4.100`、`avfilter 9.14.101`、`avformat 60.20.100`、`avutil 58.36.100`、
`swresample 4.13.100`、`swscale 7.6.100`、`postproc 57.4.100`（FFmpeg 全族）、
`D3DX9_43.dll 9.29.952.3111`、`libmirror.dll 3.0.5091811`、`libsodium 1.0.17.0`、`libwinpthread-1`、
`log4cplus.dll`、`pthreadVC2 2,9,1,0`、`SDL2 2,0,12,0`、`sqlite3_x64 3.31.1.0`、`MiDropShellExt 1.0.0.1`、
`MiDropTransfer`、`PPCS_API`、`mtp.dll`、`miss.dll`、`exiv2.dll`、`libpng16.dll`、`DuiLib.dll`、
`ConcurrentSession 1.0.0.1`、`QcBtWrapper`、`qrencode`、`RealtekBTXiaomi 2.0.0.2`、
`MIPrivacyAgreement 1.0.0.3`、`PrivacyAuthorization 1.0.0.26`。

→ 互联的"外围三方件"（编解码、P2P、SQLite、UI 库、隐私弹窗）是**同一批**预编译二进制，
说明两边都从同一个内部制品库取件；`avcodec` 都在 **35.76 MB** 量级（同一 FFmpeg 5.1.git 分支）。

### 2.5.2 版本升级（同一组件、新构建）

| 组件 | PCManager | HyperConnect | 说明 |
| --- | --- | --- | --- |
| `micont_rtm.dll` | `5.1.231.10` / 14.45 MB | `6.0.456.10` / 15.06 MB | 互联 runtime（**同源码**，见 §2.2） |
| `micontinuity_sdk.dll` | `5.1.231.10` / 5.85 MB | `6.0.456.10` / 6.06 MB | 同上 |
| `micont_service.exe` | `5.1.231.10` | `6.0.456.10` | 同上 |
| `miexpress.dll` | `2.3.9.25062400` | `2.6.0.26080700` | MiExpress（快捷传输面板），版本号内嵌日期：2025-06-24 → 2026-08-07 |
| `MiSSO.dll` | `3.0.0.3` | `3.0.0.6` | 账号 SSO |
| `dmsdk.dll` | `1.3.0.0` | `1.3.1.0` | 设备管理 SDK |
| `libcrypto-3-x64` / `libssl-3-x64` | `3.1.2` | `3.2.3` | OpenSSL 3 小版本升级（4.32→4.90 MB） |
| `MiScreenShare.exe` | `1.0.0.999` / 12.15 MB | `1.0.0.999` / **25.70 MB** | 同版本号、体积翻倍，但 **98.9% 的增量在 `.rsrc`**（内嵌 `ZIPRES`/`RCDATA` 资源），`.text` 仅 +6.2% → **资源膨胀，不是能力扩充**（A 级，见 [07](07-verification-plan.md) §7.3 V3） |
| `MiSmartShareDLL.dll` | 无版本 / 8.32 MB | `1.2.0.34` / 5.47 MB | 见 §2.4，结构不同 |
| `RadioOpt.dll` | `1.0.0.1` / 0.25 MB | `1.0.0.1` / 0.32 MB | 同版本不同构建（体积差 28%） |
| `msvcp140` / `vcruntime140` / `vcruntime140_1` | `14.40.33810.0` | `14.40.33810.0`（x86 版 `14.42.34438.0`） | VC 运行库，HC 侧另有 x86 副本 |
| `System.Text.Json` / `DiagnosticSource` / `Encodings.Web` | `10.0.25.52411` | mingit 内 `8.0.x` | PC 侧给 C++/CLI 用的 .NET 10 库 |

### 2.5.3 架构差异（同一组件、不同位数）

`7z.dll`（PC `9.38 beta` x64 → HC `15.12` **x86**）、`cares`/`curlpp`/`libcurl`/`libssh2`/`ssleay32`/`libeay32`/`libcurl_wrapper`/`OneTrackDll`/`OneTrackService`/`msvcp140` ——
PC 侧是 **x64 单套**，HC 侧在 `win32/` 与 `win32/x86/` **双套并存**（32 位子系统 `MiPcContinuityService.exe`
和 `SSO_*.dll` 必须跑 x86）。

> 这也解释了 `files-diff.csv` 里 `vcruntime140*.dll` 变成 `moved`：内容逐字节相同，只是路径从根换到了
> `resources/native-interconnect/win32/`。

## 2.6 两端独占（按名字，不含 `mingit`/`python` 噪声）

### 2.6.1 只有 PCManager 有（`MiSmartShare/` 下 82 个名字，节选分类）

| 分类 | 代表 |
| --- | --- |
| 互联宿主/包装 | `MiSmartShareHost.exe`、`MiSmartShareClrWrapper.dll`、`Ijwhost.dll`、`MiSmartShareDevice.exe`、`MiSmartShareHandoff.exe` |
| 平板/多设备族 | `MiMultiDeviceConnection.dll`、`MiSharedAuth.dll`、`MiScanner.dll` |
| 耳机/通话族 | `libMiPods.dll`、`MiTwsRecords.dll`、`MiTelephone.dll`、`LibAudioRecorder.dll`、`fdk-aac.dll`、`qcsencode.dll` |
| 分布式相机/音频 | `MiDistributedCamera.dll`、`MiDistributedCameraBroker(32).exe`、`MiDistributedCameraHelp(32).dll`、`MiDistributedAudio.dll`、`VirtualCameraSDK.dll` |
| SMB/文件系统 | `SambaServer.exe/.dll`、`sambaservice.dll`、`SMBLibrary(.Win32).dll`、`dokan2.dll` |
| 分布式文件（Lyra） | `lyra_dist_{data_srv,file_srv,file_sys,fs_service,srv_sdk}.dll`、`lyra_rpc.dll`、`dist_{data,fs_svr,hw_srv}_sdk.dll`、`dist_hw_srv.dll`、`distfile.exe`、`dist_service.exe`、`DistributedService.exe`、`MiDistributedFileServer.dll` |
| 接续（Handoff） | `dist_handoff_srv.dll`、`dist_handoff_sys_sdk.dll`、`handoff_svc.exe`、`abseil_dll.dll`、`re2.dll` |
| IDM/身份 | `idmruntime.dll`、`idmsdk.dll`、`IDMWrapper.dll`、`idm_lyra_compat.dll`、`libWinMiTrustService.dll` |
| 投屏/音频设备 | `MiPlayCastSDK.dll`、`MiPlayCastService.exe`、`MiPCAudio.exe`、`MiPlayPCAudioDll.dll`、`mistreamservice.exe`、`MiStreamService.dll`、`recorder.dll`、`yuv.dll`、`amf_b.dll` |
| 应用/商店/助手 | `AndrowsInstaller.exe`（应用宝）、`PcyybAssistant.exe`、`pcyyb_sdk_dll.dll`、`aisearchservice.dll` |
| 驱动工具 | `devcon.exe`、`pnputil.exe`、`DeleteDriver.exe`、`RtkBtManServ.exe`、`mtkihvx.dll` |
| 虚拟设备 | `VirtualDisplay.dll`、`thumbnail.dll`、`Update.dll`、`MiEventTrack.dll`、`json-c.dll` |

### 2.6.2 只有 HyperConnect 有（互联相关 34 个名字）

| 分类 | 代表 |
| --- | --- |
| 互联宿主 | `MiPcContinuity.exe`、`MiPcContinuityService.exe`（x86）、`SystemControlService.dll`（x86） |
| 剪贴板 | `dist_clipboard.dll`（2.19 MB） |
| SSO/登录（CEF 版） | `SSO_cef.dll`、`SSO_Cef_Sub.exe`、`SSO_SDK.dll`、`SSO_dat.dll`、`SSO_json.dll`、`SSO_log.dll`、`SSO_curl.dll` |
| IoT | `IoTApi.dll`、`AIotExService.dll`（x86） |
| 反馈/埋点 | `FeedbackService.dll`（x86）、`Tracker_x86.dll` |
| 工具 | `curl.exe`（x86）、`sqlite3.dll`（x86）、`libcrypto-1_1(.dll/-x64.dll)` |
| 应用壳 | `hyperConnect.exe`、`MiSetupHandoff.exe`（`resources/misetup-handoff/`）、`aisearch.exe`/`fq.exe`（`resources/aisearch/`） |

> 一句话：**PCManager 独占"外设/多设备/文件系统"类子系统**（耳机、相机、平板、Samba、分布式文件、驱动）；
> **HyperConnect 独占"新 RPC 宿主 + 新 SSO/CEF + 剪贴板新实现"**。这与 [05](05-diff-vs-hyperconnect.md) 的符号计数一致。

## 2.7 驱动与虚拟设备（PCManager 独有）

`MiSmartShare/Drivers/` **48 个文件**（12 个 `.sys` + 13 个 `.inf` + 13 个 `.cat` + 3 个 `.dll` + 5 个 `.dat` + 1 个 `.exe` + 1 个 `.txt`，共 32.3 MB），
全部 **PCManager 侧独有**。HyperConnect 装机目录里 `.sys` 与 `.inf` **都是 0 个**，唯一的 `.cat` 是
`resources/python-win/python.cat`（Python 发行包的目录签名），即 **不带任何驱动**。
（全安装 `.sys` 合计 **13** 个 = `Drivers/` 12 个 + `Plugins/netfilter2/netfilter2.sys`；`.inf` 合计 **14** 个。）

| 类别 | 文件 |
| --- | --- |
| 虚拟音频 | `Audio/VirtualAudio.sys` + `.inf/.cat` |
| 虚拟相机 | `Camera/VirtualCamera.sys`、`VirtualCameraMft0.dll`（Media Foundation 变换） |
| 虚拟显示器 | `Display/VirtualDisplayDriver.dll/.inf`（扩展屏/副屏；**2026-11-04 已移出范围**：依赖 UMDF/IddCx 驱动，存在电脑崩溃风险，暂不考虑，证据保留） |
| 虚拟 HID | `HID/VirtualHID.sys`、`VHID/VHid.sys`、`VirtualControlHID/VirtualControlHID.sys`（跨设备键鼠/触控） |
| 虚拟文件系统 | `distfile/VirtualFileSystem2.sys`（395 KB，配合 `dokan2.dll` → 对端文件直接挂成盘符） |
| EC/总线 | `EcIo/XiaomiEcIo.sys`、`Bus/XiaomiBusEnumerator.sys` |
| 蓝牙过滤 | `BT/mtkbtfilterx.sys`、`RTBT/RtkBtfilter.sys`（892 KB） |
| WLAN | `RTWlan/rtwlane601.sys`（8.5 MB）、`WLAN/mtkwl6ex.sys`（1.6 MB）、`mtkwlan.dat`（13 MB） |

推论（标注 **A** 者已读原文，其余为 **C** 级、需运行期验证）：

> **屏幕扩展已移出实现范围（2026-11-04），以下驱动证据保留为逆向证据。**
> 产品判断先行：屏幕扩展要加载 / 依赖 UMDF / IddCx 虚拟显示驱动，存在引发电脑崩溃（蓝屏）的风险，
> 本项目不承担这类风险，暂不考虑；技术事实是 HC 只有 `openNativePanel{panel:"padExtension"}` 未实现桩，
> 真实落地要由电脑管家安装驱动。下面关于虚拟显示器 / INF 的内容只用于回答「为什么不做」。

- PCManager 具备**扩展屏 / 虚拟相机 / 虚拟 HID / 远端文件系统挂载**的原生条件；
  HyperConnect 装机包**没有**这些驱动，但它的契约里有 `openSharedDesktop`、`padExtensionStatusChanged`、
  `updateScreenExtensionSidebarPosition`（见 [../hyperconnect/03-interconnect-rpc.md](../hyperconnect/03-interconnect-rpc.md) §3.4）。
  → 两种可能：① 驱动**运行期按需下发**（安装包内不带）；② 只用现有显示拓扑做"扩屏"而不装虚拟显示器。
  仅凭静态文件无法判定，属于**未决项**（验证方案见 [07](07-verification-plan.md) §7.3 V1）。
- **`Display/` 里没有 `.sys`**：只有 `VirtualDisplayDriver.dll`（91 KB）+ `.inf` + `.cat`，`MiSmartShare/` 根还有
  `VirtualDisplay.dll`（165 KB）。**已读到 `.inf` 原文（A 级，快照副本）**，确认是 **UMDF 2.25 + IddCx0102 间接显示驱动**：

  | INF 关键行 | 值 |
  | --- | --- |
  | `Class` / `ClassGUID` | `Display` / `{4D36E968-E325-11CE-BFC1-08002BE10318}` |
  | `Provider` / `DeviceName` | `Xiaomi` / `Virtual Display` |
  | `UmdfLibraryVersion` / `UmdfExtensions` | `2.25.0` / **`IddCx0102`** |
  | `ServiceBinary` | `%12%\UMDF\VirtualDisplayDriver.dll`（`DestinationDirs UMDriverCopy=12,UMDF`） |
  | `AddService` / `UpperFilters` | `WUDFRd` / `IndirectKmd` |
  | 硬件 ID | `Xiaomi\VirtualDisplayDriver`、`VirtualDisplayDriver` |
  | `DriverVer` / `CatalogFile` | `01/17/2023, 1.0.0.4` / `VirtualDisplayDriver.cat` |

  INF 里还留着微软 `IddSample` 模板的 `TODO: edit hw-id` 注释，说明该驱动是**在微软 IddSampleDriver 样例上改的**，
  用户态 DLL 经 `WUDFRd` 反射到内核 `IndirectKmd`，因此**不会落 `.sys`**。→ 判断"有没有显示类驱动"必须以
  **`.inf` + `.cat` + 同名 `.dll`** 为准，**不能只数 `.sys`**（本条已从 C 级推断升为 **A** 级）。
- `MiSmartShareDLL.dll` 的 HyperConnect 版字符串里 `VirtualDisplay` / `VirtualHID` / `install_driver` 命中数为 **0**，
  只有 `MiDropPb.VirtualCameraCmd`（protobuf 消息名，2 次）。即**该 DLL 自身不负责装驱动**——
  如果 HC 要扩屏，驱动逻辑必然在别处（CEF/Node 侧或运行期下载）。

> HC 侧首轮静态穷举（2026-11，B 级）：`strings-hyperconnect/` 全部 9 个字符串文件里
> `IddCx` / `WUDF` / `install_driver` / `pnputil` / `VirtualDisplay` / `driverUrl` / `SetupCopyOEMInf` /
> `UpdateDriverForPlugAndPlayDevices` / `DiInstallDriver` **全部 0 命中**；`CreateService` 共 8 处，但都是**服务**
> （`BleServiceProvider::OnCreateServiceProvider`、`CreateServiceW`、`createServiceCheckerBusiness`、`CreateService failed`）。
> → "安装包自带 IddCx 驱动"这一可能性基本排除，剩下"云端下发（H1）"与"纯用户态镜像（H3）"两种。
> 详见 [07](07-verification-plan.md) §7.3 V1 与 §7.9 R-5。
>
> **第二轮执行结果（2026-11-01，A 级，见 [08](08-v1-v2-execution-report.md) §8.2）**：HC 原生 **85 个**二进制 +
> **1667 个** JS 文件对驱动/面板关键字**仍然 0 命中**；反查本机 `DriverStore` 发现 5 个 Xiaomi 驱动包
> **16 个文件与 PCManager 快照 `Drivers/` 逐字节一致**，且落盘时间（11-01 14:02）**比 HC 的安装时间（10-28）晚 4 天、
> 仅比 PCManager 安装目录创建晚 70 秒** → **驱动由电脑管家安装，HC 不自装**。
>
> **交互触发段（同一天二次执行）后判定已收敛（A 级，见 [08](08-v1-v2-execution-report.md) §8.2.4）**：
>
> - **H1「运行期云端下发」→ 排除**：HC 侧 85 原生 + 1667 JS 里 `pnputil`/`devcon`/`SetupCopyOEMInf`/`DiInstallDriver`
>   全 0 命中；启动 HC GUI、拉起原生宿主并做交互尝试后，`System32\drivers`（485）、`DriverStore`（835）、
>   PnP 设备（249）、`setupapi.dev.log` 偏移（3,259,439）**全部零变化**。
> - **H2「包内自带」→ 排除**（不变）：包内 `.inf` 0、`.sys` 0。
> - **H3「纯用户态镜像」→ 只适用于 HC 的镜像/投屏（`libmirror.dll`），不适用于"屏幕扩展"**：
>   HC 侧无 `SetDisplayConfig`、无 `SwDeviceCreate`；扩展入口 `openNativePanel{panel:"padExtension"}` 在
>   `MiSmartShareDLL.dll 1.2.0.34` 里是 `padExtension is not implemented yet` 桩；在线平板能力位
>   `padExtension:false` → 渲染层直接把按钮置灰。
> - **H4「复用电脑管家已装好的 IddCx 驱动」→ 收敛为唯一实现方**：安装期 `devcon install .\Drivers\Bus\XiaomiBusEnumerator.inf
>   Root\XiaomiBusEnumerator`（14:02:01，建软件设备节点）、`pnputil /add-driver .\Drivers\Display\VirtualDisplayDriver.inf /install`
>   （14:02:03，发布 `oem106.inf`）；运行期 `VirtualDisplay.dll` 的 `SwDeviceCreate`×2 与
>   `MiSmartShareDLL.dll`（PC 版）的 `SetDisplayConfig`×14——这些在 HC 侧同批关键字全为 0。
>
> 残余只剩"`HC-only` 快照机上的闭环确认"（可选，本机不具备条件）：预期是**功能不可用/提示装电脑管家**，
> 而不是"下载安装驱动"。若真出现新增驱动包 → H1 需复活重查。

## 2.8 缺口与不确定项

| 项 | 现状 | 影响 |
| --- | --- | --- |
| ~~`mi_pc_iot_thrift` 的服务端~~ | **已穷举（A/B 级，见 [08](08-v1-v2-execution-report.md) §8.3）**：555 个 PC 二进制 + 85 个 HC 二进制 + 142 个 `MiService` 二进制里，`mi_pc_iot_thrift` **只以托管字面量**出现在 `XiaomiPCManager.dll`/`XiaomiClipboard.dll`；运行时该管道**不存在** | 结论改为"**客户端孤儿端点**"：本产品未提供 IoT RPC 服务端（`IotService` 连不上就走 timeout 分支） |
| ~~`MiScreenShare.exe` 体积翻倍（12.15 → 25.70 MB）~~ | **已消歧（A 级，PE 节表）**：`.rsrc` 10.08 → 24.13 MB，占增量的 **98.9%**；`.text` 仅 +6.2%，符号族持平 | **不是能力扩充，是内嵌资源（`ZIPRES`/`RCDATA`）膨胀**；残留可选子项：资源里装了什么（见 [07](07-verification-plan.md) §7.3 V3） |
| ~~PCManager `MiSmartShareDLL.dll` 无版本资源~~ | **已确认（A 级，PE 资源目录）**：资源里只有自定义 `JSON`/`TXT` + `ICON`/`GROUP_ICON`/`MANIFEST`，**没有 `RT_VERSION`**；同目录 `MiSmartShareHost.exe` 有 `6.0.0.39` | 版本只能按体积/符号判为"另一分支"，不再作为未决项（见 [07](07-verification-plan.md) §7.9 R-4） |
| `binary-matrix.csv` 同名多行 | 同一文件名出现在多个子目录（如 `cares.dll` 三行） | 已补 `binary-matrix-dedup.csv`（60 行，按 `name` 去重并记 `pcCount`/`hcCount`），引用时用去重版 |
| ~~HyperConnect 驱动来源~~ | **已收敛（A 级，见 §2.7 末段与 [08](08-v1-v2-execution-report.md) §8.2.4）**：装机包无 `.sys`/`.inf`；原生 85 + JS 1667 个文件里 `IddCx`/`install_driver`/`pnputil`/`devcon`/`DiInstallDriver` 全 0 命中；本机驱动仓库的 5 个 Xiaomi 包**逐字节等于 PCManager `Drivers/`**、落盘在 PCManager 安装后 70 秒；HC 启动与交互期驱动/设备**零变化**；`padExtension` 原生侧为"未实现"桩 | 判定 **H1/H2 排除、H4（电脑管家侧实现）为扩展屏唯一实现方**；HC 自身不提供扩展屏。残余仅为可选闭环（`HC-only` 快照机） |

> 复算：`pwsh -File _re/XiaomiPCManager/06-tools/native_matrix.ps1`（重生成 `native-inventory.csv` 与 `binary-matrix.csv`）；
> 字符串重采见 [README](README.md#复现方式) 第 3 步。
