# 1. 功能设计：合并能力矩阵

把两个产品的互联功能压成**一个统一的能力目录**，按「谁有证据」分级，再映射到统一客户端的页面与模块。
能力证据出处：

- HC 侧：`interconnect.*` 50 方法 + 32 事件（[../hyperconnect/03-interconnect-rpc.md](../hyperconnect/03-interconnect-rpc.md) §3.4/§3.5，A 级）
- PC 侧：`smartshare.*` 273 方法 / 36 域（[../xiaomipcmanager/03-smartshare-rpc.md](../xiaomipcmanager/03-smartshare-rpc.md) §3.5，宿主 273 / 客户端调用点 191）
- 能力取舍符号证据：[../xiaomipcmanager/05-diff-vs-hyperconnect.md](../xiaomipcmanager/05-diff-vs-hyperconnect.md) §5.4.3 / §5.6

图例：✅ 有实现证据｜◐ 部分/残留｜❌ 无｜`—` 不适用。

## 1.1 合并能力总矩阵

「落点」列为统一客户端的页面/模块（见 §1.3）；「后端」列指该能力由哪个原生宿主提供
（HC = `MiPcContinuity.exe` JSON-RPC；PC = `MiSmartShareHost.exe` Thrift；Both = 两者皆有，路由见 [02-protocol.md](02-protocol.md) §2.6）。

### A. 核心域（两端都有，做双后端 + 自动路由）

| 能力 | HC | PC | 统一 API（`continuity.*`） | 后端策略 | 落点 |
| --- | :-: | :-: | --- | --- | --- |
| 设备列表（在线/历史/选中/能力位） | ✅ | ✅ | `device.list/switch/remove` | 聚合去重（[02](02-protocol.md) §2.6） | 设备中心 |
| 设备置顶 | ❌ | ✅ `devicepin.setDevicePinned` | `device.pin/unpin` | PC only | 设备中心 |
| 扫码添加设备 | ✅ `requestAddDeviceQr` + 状态流 | ✅ `shareSearch.open/init` | `device.addQr/cancelQr` | HC 优先（时序完整），PC 兜底 | 添加设备对话框 |
| 响铃找设备 | ✅ | ✅ `deviceRing.*` | `device.ring/stopRing` | Both | 设备中心 |
| 文件互传（发送/接收/进度/取消） | ✅ | ✅ `midrop.*` 19 方法 | `transfer.send/respond/cancel/status` | HC 优先（编解码已实测）；PC 补 MiDrop 窗口路径 | 文件互传 |
| 接收确认 / 热点中转确认 | ✅（事件完备） | ◐（无热点确认事件） | 同上 | HC | 文件互传 |
| 共享桌面（协同） | ✅ `open/activate/disconnect` | ✅ `desktop.*` 27 方法 | `desktop.open/activate/close/focus` | HC 优先；PC 补 `clearTaskbar/getShortcutKey/setTrackParameter` 等增强 | 屏幕协同 |
| 扩展屏 / 副屏（**2026-11-04 已移出范围**：驱动层崩溃风险，暂不考虑） | ◐ `padExtensionStatusChanged`（无驱动） | ✅ `padshare.coop.*` + 显示驱动 | `desktop.extend.*` | PC only（HC 无 `.sys`/`.inf`） | 屏幕协同 |
| 应用接续 / 最近应用（**2026-11-03 明确不做**） | ✅ `getRecentApps/openRecentApp` | ✅ `handoff.*` 15 方法 | `apps.recent/open/disconnect` | HC 优先；PC 补 `downloadApp/openSubMirror` | 应用接续 |
| 剪贴板同步 | ✅（`capabilities.clipboard` + `dist_clipboard.dll`） | ✅ `relayBox.clipboardSync.*` 21 方法 | `clipboard.enable/sync/history` | Both | 剪贴板 |
| 网络协同 / 热点共享 | ✅ `requestHotspot` 族 | ✅ `netcollab.*` 9 方法 | `network.connect/disconnect/autoConnect` | Both（PC 补 `connectWithMode` 低功耗模式） | 网络协同 |
| 键鼠共享 | ✅（能力位） | ✅ `padshare.mouseTrigger.*` + `VirtualHID.sys` | `input.share.*` | PC only（需要 HID 驱动） | 屏幕协同 |
| 账号登录/登出/同账号判定 | ✅ `login/logout/syncAccount` | ✅ `miAccount.*` | `account.login/logout/status` | Both + MiHome.Core OAuth 备选 | 账号与设置 |
| 特性开关 / 保存目录 | ✅ `getFeatureSettings/setFeatureSetting` | ✅ `featureSettings.*` 7 方法 | `settings.get/set` | Both（键名归一化，见 [02-protocol.md](02-protocol.md) §5） | 账号与设置 |
| 环境自检 / 服务修复 | ✅ `checkEnv` | ✅ + `serviceChecker.repairService` | `diagnostics.checkEnv/repair` | Both | 诊断 |
| 更新 / 反馈 | ✅ `checkUpdate/submitFeedback`（task） | ✅ `update.*` 6 方法 | `update.check/install` | Both | 账号与设置 |
| 埋点 | ✅ `interconnect.analytics.*` | ✅ `onetrack.*`（双写 `privacy.set_tracking`） | `analytics.*` | 默认关闭（隐私优先） | — |

### B. PC 独有域（HC 编译期裁掉，统一客户端的增量价值）

> **2026-11-03 口径收敛**：下表耳机、通话协作、NFC、分布式相机、平板协同、SMB 远程文件管理、低功耗通知已归入「明确不做」（见 §1.1 D）；
> 保留行仅作逆向证据与历史语义参考，不再作为实现范围。**2026-11-04 追加**：屏幕扩展（扩展屏/副屏）整项移出范围，
> 原因是加载 / 依赖 UMDF / IddCx 虚拟显示驱动存在引发电脑崩溃的风险，本项目不承担；以下证据行保留。

| 能力 | PC 证据 | 统一 API | 前置条件 | 落点 |
| --- | --- | --- | --- | --- |
| 耳机（TWS 连接/降噪/通透）（**2026-11-03 明确不做**） | `earphone.*` 22 方法、`libMiPods.dll` | `peripherals.earphone.*` | 电脑管家安装（含 `MiPods` 运行时） | 外设协作 |
| 通话协作（接听/挂断/转接）（**2026-11-03 明确不做**） | `telephoneCooperation.*` 12 方法、`MiTelephone.dll` | `peripherals.telephone.*` | 同上 | 外设协作 |
| NFC 触碰传文件（**2026-11-03 明确不做**） | `nfcShare.*` 5 方法 | `media.nfc.*` | 同上 | 跨端媒体 |
| 分布式相机（**2026-11-03 明确不做**；依赖虚拟相机驱动，存在崩溃风险，暂不考虑） | `cameraCooperation.*`、虚拟相机驱动 | `media.camera.*` | 虚拟相机驱动 | 跨端媒体 |
| Miracast 投屏接收 | `miracast.*` 12 方法 | `screen.receive.*` | 显示驱动 | 屏幕协同 |
| 平板协同（拖拽/接管）（**2026-11-03 明确不做**；`share.start/exit/get·setMonitorPosition` 现仅服务键鼠共享） | `padshare.coop/dragdrop/takeOver` 等（`padshare.share.*` 只服务键鼠共享） | `desktop.padCoop.*` | 显示/HID 驱动 | 屏幕协同 |
| SMB 远程文件管理（**2026-11-03 明确不做**；依赖驱动，存在崩溃风险，暂不考虑） | `SambaServer.exe` + `SMBLibrary` + `dokan2.dll` | `files.remote.*` | dokan2/VFS 驱动 | 远程文件 |
| 分布式文件（Lyra/虚拟盘）（依赖驱动，存在崩溃风险，暂不考虑） | `lyra_dist_*` 5 dll、`distributedFile.*` 5 方法 | `files.distributed.*` | `VirtualFileSystem2.sys` | 远程文件 |
| 低功耗通知（**2026-11-03 明确不做**） | `lowPowerNotification.*` | `network.lowPowerNotify` | — | 网络协同 |
| CLI 入口 | `xpmcli.exe` → 38 条映射 | （并入 `mihome` CLI `continuity` 命令组） | — | 命令行 |

### C. HC 独有域（PC 侧无对应）

| 能力 | HC 证据 | 统一 API | 落点 |
| --- | --- | --- | --- |
| 共享桌面（新实现，109 符号） | `openSharedDesktop` 族 + `SharedDesktopTaskScheduler` Adapter | `desktop.*`（同 A 域，HC 优先） | 屏幕协同 |
| 最近应用接续（新实现，50 符号）（**2026-11-03 明确不做**） | `getRecentApps` 族 | `apps.*`（同 A 域） | 应用接续 |
| 通知镜像气泡（**2026-11-03 明确不做**） | `adaptiveNotification:*` | `notify.bubble.*` | 通知中心（后期） |
| 远端屏幕访问权限 | `system.getRemoteScreenAccessStatus` / `remoteScreenAccessDisabled` | `screen.access.*` | 屏幕协同 |

### D. 明确不做

| 项 | 原因 |
| --- | --- |
| 互联 6 项之外的 9 项：平板协同、应用接续、通知镜像、跨设备低电量提醒、耳机与通话协作、NFC、分布式相机、SMB 远程文件管理（**2026-11-03 收敛**）、屏幕扩展（**2026-11-04 移出**） | 前 8 项在 6.0.0.39 / 2.0.3.566 上或整族移除（`Earphone` 462→0、`Telephone` 71→0、`NfcShare` 41→0、`CameraCoop` 40→0、`Samba` 7→0），或仅剩符号残留（`PadShare` 210→12、`PadCoop` 116→5），没有可交付契约。互联侧只保留小米互传、妙享桌面、设备互联、屏幕镜像、键鼠共享、跨设备剪切板 **6 项**（[../../AGENTS.md](../../AGENTS.md) §1） |
| 屏幕扩展（扩展屏 / 副屏，**2026-11-04 移出**） | **驱动层风险优先**：屏幕扩展要加载 / 依赖 UMDF / IddCx 虚拟显示驱动，存在引发电脑崩溃（蓝屏）的风险，本项目不承担这类风险，暂不考虑；**技术事实**：HC 自身只有 `openNativePanel{panel:"padExtension"}` 未实现桩，真实落地要由电脑管家安装驱动（逆向证据保留，见 [../xiaomipcmanager/08-v1-v2-execution-report.md](../xiaomipcmanager/08-v1-v2-execution-report.md) §8.2） |
| miclaw Agent / MCP / Skills | ≈900 TS 模块独立产品线（[../hyperconnect/06-winui3-rewrite.md](../hyperconnect/06-winui3-rewrite.md) §1） |
| 电脑管家系统工具（清理/驱动/壁纸/ICC/字幕/商店/OSD） | 与互联无关，属 `modules/svrc` Qt 模块与 `Plugins` |
| 原生编解码（H.264/自研传输/Miracast RTSP） | 经原生宿主进程复用，不在 C# 重写（现有 HWND 嵌入策略不变） |
| IoT 模块（`mi_pc_iot_thrift`） | PC 侧服务端未定位（未决项 V2）；米家设备走 `MiHome.Core` 集成点（§5） |
| `update.requestPackege`/`installPackege`/`getAutoDownloadEnabled`/`setAutoDownloadEnabled`/`getIgnoreUpdate` | 电脑管家**自身安装包**的自更新通道，不是设备互联能力；本客户端升级另行立项（[05](05-gap-vs-pcmanager.md) §5.2.4） |
| `system.shutdown` / `system.getPcModel` / `system.windowVisibilityChange` | 本机关机 / 本机机型 / 页面可见性内部状态，属系统工具或内部实现（[05](05-gap-vs-pcmanager.md) §5.2.4） |

## 1.2 统一设备模型（`UnifiedDevice`）

合并两套设备模型（[../xiaomipcmanager/05-diff-vs-hyperconnect.md](../xiaomipcmanager/05-diff-vs-hyperconnect.md) §5.7）：

```jsonc
{
  // 身份（HC 字段为主干，PC 字段并入）
  "id": "...",                  // HC 设备 id（发送侧还要过 DeviceIdCodec hex 规范化）
  "uniDid": "...",              // 跨产品线稳定身份，双后端设备去重键（02 §2.6）
  "name": "Xiaomi 15", "modelCode": "dada", "modelName": "...", "marketName": "...",

  // 类型：HC 只有 phone/pad；PC 有 5 类（手机/平板/电视/车机/耳机）→ 取并集
  "type": "phone|pad|tv|car|earphone",

  // 状态
  "online": true, "selected": true, "sameAccount": true, "history": false,
  "connectionType": "wifi|usb",
  "battery": { "level": 80, "charging": false },   // PC：deviceInfo.getDeviceBatteryLevel
  "lastSeenAt": 1730000000,

  // 能力位：HC capabilities 对象 + PC 侧按方法存在性推导的位，统一 15 位
  "capabilities": {
    "fileTransfer": true, "sharedDesktop": true, "screenMirroring": true,       // 投出
    "screenReceive": false,                                                     // Miracast 接收（PC）
    "networkCollaboration": true, "keyboardMouseShare": true, "hotspot": true,
    "clipboard": true, "recentApps": true, "padExtension": false,
    "distributedCamera": false, "earphone": false, "telephone": false,          // PC 独有
    "nfc": false, "remoteFiles": false                                         // PC 独有
  },

  // 来源：能力路由用（HC / PC / Both），由 Gateway 维护，UI 只读
  "backends": ["hc", "pc"]
}
```

规则：

1. **能力位归一化**：HC 设备的 `capabilities` 原样保留；PC 侧设备无统一能力对象
   （分散在 `featureSettings` 与各域方法），由 Gateway 按「后端方法表 × 设备类型」推导补齐。
2. **`screenMirroring`（投出）与 `screenReceive`（Miracast 接收）拆开**——两产品把这两个语义混在
   不同的域（HC 无接收、PC 有），统一模型必须区分。
3. **UI 展示能力 = 能力位 × 后端在线 × 宿主可用**（如耳机能力位为真但 PC 宿主未装 → 灰显 + 引导安装）。

## 1.3 页面与模块划分（WinUI 3 XAML 页面 + MVVM，详见 03-architecture）

> **2026-11-03 口径收敛**：下表第 4（应用接续）、7（外设协作）、8（跨端媒体）、9（远程文件）四页随互联 6 项收敛取消，
> 行内容仅作历史设计记录；第 6 页「低功耗通知」同属明确不做。**2026-11-04 追加**：屏幕协同页中的
> 「扩展屏 / 副屏」子能力移出范围（驱动层崩溃风险，暂不考虑），页面保留妙享桌面 / 屏幕镜像 / 键鼠共享。

| # | 页面 | 内容 | 数据来源 |
| --- | --- | --- | --- |
| 1 | **设备中心** `DeviceCenter` | 设备卡片流（5 类）、当前设备切换、移除/置顶、扫码添加（二维码 + 五态时序）、响铃、电量、设备历史合并 | A 域 |
| 2 | **文件互传** `Transfer` | 拖放/多选发送、传输列表（真实 `count/transfers` 形状）、进度与吞吐、接收确认、热点确认对话框、忙判断禁用态、保存目录、完成通知 | A 域 |
| 3 | **屏幕协同** `ScreenCollaboration` | 共享桌面状态机（closed→opening→open→active…）、Miracast 接收（模式选择/验证码窗口）、键鼠共享、**投屏画面 HWND 宿主区**、远端访问权限（**扩展屏 / 副屏 2026-11-04 移出范围**） | A + B 域 |
| 4 | **应用接续** `AppContinuity`（**2026-11-03 明确不做**） | 最近应用列表（图标/名称/包名）、跨端打开、断开、应用下载/子镜像（PC handoff 增强） | A + B 域 |
| 5 | **剪贴板** `Clipboard` | 同步开关、剪贴板历史、智能剪贴板入口 | A 域 |
| 6 | **网络协同** `Network` | 热点连接/断开、自动连接、低功耗通知、私网判定、网络状态 | A + B 域 |
| 7 | **外设协作** `Peripherals`（**2026-11-03 明确不做**） | 耳机管理（连接/TWS/降噪/通透）、通话协作（接听/挂断/转接/静音） | B 域（PC only） |
| 8 | **跨端媒体** `CrossMedia`（**2026-11-03 明确不做**） | 分布式相机预览、NFC 触碰传文件确认 | B 域（PC only） |
| 9 | **远程文件** `RemoteFiles`（**2026-11-03 明确不做**） | SMB 设备目录浏览、分布式文件/虚拟盘开关、访问认证 | B 域（PC only，驱动依赖） |
| 10 | **账号与设置** `Settings` | 登录（SSO / MiHome.Core OAuth）、特性开关组、保存目录、检查更新、隐私授权、遥测开关 | A 域 |
| 11 | **诊断** `Diagnostics` | 一键体检（checkEnv）、宿主探测（HC manifest 探测 + PC 安装探测）、通道状态、服务修复、日志导出 | A 域 |

导航结构：`NavigationView` 左侧 11 项（PC-only 页在无 PC 后端时折叠进「未启用能力」入口）；
底部状态栏常显：HC 通道状态 / PC 通道状态 / 当前设备（不显示 Mock 指示：运行期不回退 Mock）。

## 1.4 功能分级（实现优先级）

| 级别 | 范围 | 依据 |
| --- | --- | --- |
| **P0（骨架可用）** | 设备中心、文件互传、屏幕协同（共享桌面 + HWND 投屏）、账号与设置、诊断 | HC 后端已四阶段完成；迁移既有 XAML 页面即可获得 |
| **P1（合并价值）** | SmartShare 后端 + 双后端聚合设备列表、应用接续（**2026-11-03 明确不做**）、剪贴板、网络协同 | 两端都有的核心域，体现「合并」 |
| **P2（PC 增量）** | 外设协作、Miracast 接收、平板协同、NFC、跨端媒体、远程文件（**2026-11-03 明确不做**；仅 Miracast 接收保留） | PC 独有；依赖电脑管家安装（含 13 个驱动） |
| **P3（体验完善）** | 托盘常驻、开机自启、单实例、MSIX 打包与自动更新、通知镜像气泡（**2026-11-03 明确不做**） | 原 06 文档阶段五/六顺延 |

## 1.5 与 MiHome 生态的集成点（可选，不阻塞主线）

`MiHome.Core` 已有米家云 API、局域网 miIO、中枢网关本地 MQTT、BLE。统一客户端可作为
「设备中心」的第二个 Tab（米家 IoT 设备卡片，复用 `MiHome.Desktop` 的 MIoT-Spec 自动控件思路），
对应 PC 管家的 `iot.get.module.*`（其 Thrift 服务端未定位，故**不经 smartshare 通道**，直接复用 Core）。
此项独立立项，不进 P0–P2。
