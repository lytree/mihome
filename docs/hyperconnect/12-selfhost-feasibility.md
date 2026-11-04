# 12 · HyperConnect 原生服务自实现可行性评估

> 范围：把 `MiPcContinuity.exe`（及其带出的 `MiScreenShare.exe`、`MiSmartShareDLL.dll` 等）承担的实质实现改为 C# 自实现，只保留 MiService 账号管道。
> 依据：`_re/HyperConnect/2.0.3.566/04-decompiled/`（IDA Hex-Rays 伪代码，函数名为 `sub_*`，函数体内保留源码路径与日志原文）。
> 本文只做结论与方案，不含代码改动。

---

## 0. 结论先行

1. **「全部自实现、只留 MiService」在当前证据下不可行**。RPC 之上的适配层（`continuity_rpc_host/adapters/*`）可以在 C# 里重写，但**发现、配对、通道、流传输全部在 `micont_rtm.dll` / `micontinuity_sdk.dll` / Lyra 运行时**，当前只有字符串级证据，没有逐字节协议、密钥交换、报文 schema。
2. **可被替换的是「编排层」，不是「协议层」**：`listDevices` 合并、`sendFileTransfer` 读盘与进度、`openSharedDesktop` 状态机、剪贴板开关，这些是适配器逻辑；真正的字节搬运、mDNS/Lyra 发现、P2P 打洞、屏幕流都在原生运行时。
3. **妙享桌面是「接收端」而非「发送端」**：`MiScreenShare.exe` 只做 H.264/H.265 **解码**（FFmpeg）+ D3D11 渲染 + 触摸板输入采集，**整个反编译集里找不到任何编码器、也找不到 Desktop Duplication / WGC 采集调用**。因此自实现不需要写 H.264 编码器，与 AGENTS.md「不自研编解码」的冲突比预期小。
4. **小米互传是「PC 当 HTTP 服务端 + PC 管 SoftAP」**：`MiDropTransfer.dll` 里可见 `WSAStartup` / `bind` / `listen` / `AcceptEx`、`X-Device-*` HTTP 头常量、`multipart/form-data`；但热点参数、设备发现（Lyra）与鉴权头内容**证据不足**。
5. **跨设备剪贴板是真同步，不只是开关位**：`ClipboardSyncServiceMgr::Init` 会初始化 `dist_clipboard` 剪贴板服务并从注册表读开关，`SyncClipboardMessageHandler` / `HandleClipboardMessage` 走 Lyra 会话通道；内容协议与通道同样证据不足。
6. **建议路线**：先补证据（抓包 + 符号），再落 Phase 1「本地后端骨架 + 账号态（MiService）+ 设备历史 + 能力探测」；Phase 2 起才碰发现/通道。不要在证据不足时开写传输层。

---

## 1. 原生分层（反编译可见的真实分工）

| 模块 | 实际职责 | 证据 |
| --- | --- | --- |
| `MiPcContinuity.exe` | 只是外壳：自检（`micontServiceError` / `appPathsError` / `markerError`）、`InitMiSmartShare` / `UnInitMiSmartShare`、连 `MiPcContinuityService`、作为 JSON-RPC **客户端**连我们的管道、通过 TimiSDK IPC 读写 MiService 账号管道 | `MiPcContinuity.c:1763/1807/1851`（错误字段）、`:4195-4230`（Init/UnInit）、`:2372`「connecting to MiPcContinuityService」、`:23493` `MiService\src\TimiSDK\src\pipe2\IPC\Sources\IPCAsync.cpp` |
| `MiSmartShareDLL.dll`（continuity_rpc_host） | RPC 方法实现 + 适配器编排：`DeviceAdapter` / `FileAdapter` / `SharedDesktopAdapter` / `ClipboardSyncServiceMgr`；`miscreenshare_pipe_server` 与 `MiScreenShare.exe` 通信 | 路径串 `pc-continuity-app\src\MiSmartShareDLL\continuity_rpc_host\adapters\FileAdapter.cpp`（`MiSmartShareDLL.c:263654`）、`...\DLL\pipe\miscreenshare_pipe_server.cpp`（`:201197`） |
| `micont_rtm.dll` | 设备发现/会话运行时：mDNS 错误码、Lyra 身份与账号设备列表、BLE、PPCS 等 | `micont_rtm.c:10057` `"mdns failed"`、`:5989` `lyra-identity-p2p-pair-keypair`、`:6551` `lyra-account-device-list` |
| `micontinuity_sdk.dll` | 通道/P2P/设备服务（`InterconnectDevicesMgr` 等），同样含 mDNS、热点错误码 | `micontinuity_sdk.c:4783` `"mdns failed"`；设备列表要求登录：`MiSmartShareDLL.c:328602` `[InterconnectDevicesMgr] HandleGetDeviceList user_id_ is null` |
| `MiDropTransfer.dll` | 小米互传引擎：HTTP 服务端（`WSAStartup`/`bind`/`listen`/`AcceptEx`）、`X-Device-*` 头、`multipart/form-data` 上传 | `MiDropTransfer.c:17`、`:84376`、`:84709`、`:84500`/`:84563`、`:15055-15059`、`:20311` |
| `MiScreenShare.exe` + `libmirror.dll` | 妙享桌面**接收端**：FFmpeg 解 H.264/H.265、D3D11 渲染、触摸板输入窗口 | `MiScreenShare.c:85636`「AV_CODEC_ID_H264 success」、`:85670` H265、`:88425` `D3D11CreateDevice`、`:90658` 窗口类 `MiScreenShareTouchpadInput`、`:90668` `TouchpadInputManager::Impl::Init`（`touchpad_input.cpp`） |
| `dist_clipboard.dll` | 系统剪贴板监听/写入后端（被 `ClipboardSyncServiceMgr` 使用） | `MiSmartShareDLL.c:70489`「Failed to get ClipboardService instance」、`:70547`「Initialize clipboard service」 |

**关键否定证据**：对 25 个反编译单元全文检索
`DuplicateOutput|OutputDuplication|GraphicsCapture|CreateCaptureItem|DesktopDuplication` → **0 命中**；
`avcodec_find_encoder|avcodec_send_frame|avcodec_encode_video2|MFVideoFormat_H264|EncoderMFT` → **0 命中**；
`nvenc|qsv|amf|x264` → **0 命中**。
即：**PC 侧没有屏幕采集、没有编码器**，妙享桌面在 PC 上只解码/显示并把输入回传。

---

## 2. 逐项可行性表

| 能力 | 原生当前承担的部分 | 反编译出处 | 纯 C# 可行性 | 缺失能力与依赖 | 工作量 | 验证手段 |
| --- | --- | --- | --- | --- | --- | --- |
| 设备互联 · `listDevices` | `DeviceAdapter` 合并「原生快照 + 互传发现设备」，计算 `sameAccount` | `MiSmartShareDLL.c:258706`/`:261264`（序列化 `nativeSnapshot`）；`:328602`（`HandleGetDeviceList` 需 `user_id`）；`:147283`（`sameAccount=false source=uidHashComparison reason=localAccountLoggedOut`）；`:263656` `FileAdapter::ParseDeviceId` | **有条件可** | 需自实现 Lyra/netbus 发现与账号设备列表（`lyra-account-device-list`、`lyra-identity-p2p-pair-keypair`）；协议 schema 缺失 | L | 同机双端对比「原生 vs 自实现」设备数与字段；断网/登出/换账号三类场景 |
| 设备互联 · `sameAccount`/配对态 | UID hash 比较 + Lyra 身份密钥对 | 同上 `:147283-:147660`；`micont_rtm.c:5989` | **有条件可** | 需复刻 UID hash 规则与身份密钥存储（`\mi_login`、`SOFTWARE\Mi_SSO`，见 `DataStorage.c:32592/32645`） | M | 单元测试用固定 UID/uidHash 黄金向量 |
| 小米互传 · 发送与传输 | `FileAdapter` 读盘、注册 pending transfer；`MiDropTransfer` 以 HTTP 服务端承载字节；PC 创建/回收 SoftAP | `MiSmartShareDLL.c:263656`（`FileAdapter::ParseDeviceId`）、`:176296`「`[midrop] update skip_softap state false`」、`:176912`「`[midrop][Cancel] TaskType=Send, ... StopSoftAP`」；`MiDropTransfer.c:84376/84709`（bind/listen）、`:84500`（AcceptEx）、`:20311`（multipart） | **有条件可**（协议外形可见） | SoftAP 参数与创建方角色、`X-Device-*` 鉴权内容、手机端 MiDrop 服务版本/路径未知；Lyra 服务发现缺失 | XL | 真机 + Wireshark 抓包对齐；先复刻 GET/POST 语义再验证大文件与断点 |
| 小米互传 · `requestHotspot`/`disconnectHotspot` | 热点控制（midrop 模块 + SDK 热点错误码） | `MiSmartShareDLL.c:135027/135065`（`[midrop][lyra]StartServerFound / StartBroadcastFound`）；`micontinuity_sdk.c` 热点错误码字符串 | **有条件可** | 需 Windows 移动热点/wlanapi 封装（Desktop 侧）+ 热点凭据传递协议；具体热点 RPC 实现函数**证据不足** | M（封装）/ L（协议） | 实机：开关热点后手机能否自动加入；用 `netsh wlan show hostednetwork`/移动热点 API 观测 |
| 小米互传 · 接收确认/取消/进度 | `FileAdapter::RegisterPendingTransfer` + midrop Cancel + 事件回传 | `MiSmartShareDLL.c:264033`（`RegisterPendingTransfer`）、`:176912`（Cancel/StopSoftAP） | **可**（本层是编排） | 无（可与传输层解耦） | S | 现有 `FileTransferCodecTests`/`TransferDropPolicyTests` 扩展 |
| 妙享桌面 · 打开/激活/断开/状态 | `SharedDesktopAdapter` 状态机 + 通过 `miscreenshare` 管道拉起/驱动 `MiScreenShare.exe` | `MiSmartShareDLL.c:201197`（`miscreenshare_pipe_server.cpp`）、`:201263`（`HandleStreamShow`）、`:201530`（pipe disconnected）；画面通道 `:366063` `lyra_cast::LyraCastChannelListener::OnChannelCreated` | **有条件可**（仅接收端） | 需 LyraCast 通道协议 + H.264 帧封装；解码可用系统 Media Foundation H.264 MFT；渲染 `SwapChainPanel`/D3D11 在 Desktop；输入报文 schema 缺失 | XL | 双机实机：打开/断开/断网；抓包对齐帧边界；40–60fps 下 CPU/GPU 占用对比原生 |
| 妙享桌面 · `sendNavigationCommand` | 经 `miscreenshare` 管道 -> 设备（返回键等） | `MiSmartShareDLL.c:201215-201530`（pipe handler 各分支） | **有条件可** | 需输入/导航消息编码（`TouchpadInputManager` 只解释了 PC 侧采集，消息体未还原） | M | 双机：点返回键后设备侧行为一致；抓包比对消息体 |
| 跨设备剪贴板 · 开关 | 注册表开关位 + 能力校验 | `MiSmartShareDLL.c:70617`「Loaded switch state from registry, enabled=」 | **可** | 无 | S | 现有 `ClipboardSyncPolicyTests`（14 条）可直接复用 |
| 跨设备剪贴板 · 内容同步 | 真同步：`ClipboardService`（`dist_clipboard`）+ `SyncClipboardMessageHandler` + seq_id 粘贴取消 | `MiSmartShareDLL.c:70392`（`ClipboardSyncServiceMgr::Init`）、`:447967`（`SyncClipboardMessageHandler` vtable）、`:463811`（`HandleClipboardMessage`）、`:70489/70547` | **有条件可** | 需 Lyra 会话通道 + `com.mi.aiot.ClipData` schema；本机剪贴板监听/写入需 Win32（Desktop） | L | 双机：文本/图片/文件列表三类；粘贴取消与 seq_id 时序 |
| 账号态（保留 MiService） | 原生也走 MiService 管道取账号 | `MiPcContinuity.c:23493`（TimiSDK `IPCAsync.cpp`） | **已是 C#** | 无（现有 `MiServicePipeClient` 已接） | — | 现有 `MiServicePipeTests` |
| JSON-RPC 管道 / 宿主编排 | 我们当服务端、原生当客户端 | `docs/hyperconnect/03-interconnect-rpc.md` §1 | **可删除**（自实现后无外部宿主） | 需把 UI 依赖改为本地后端接口 | M | 后端契约测试 + UI 冒烟 |

> 关于 `deviceId` 十六进制：原生入口在 `FileAdapter::ParseDeviceId`（`MiSmartShareDLL.c:263656`，源码路径 `continuity_rpc_host\adapters\FileAdapter.cpp`），与我们 `Protocol/DeviceIdCodec.cs` 的 8 位小写十六进制规范化一致；但**逐字节黄金向量缺失**，只能算「函数级证据」，不算「协议级证据」。

---

## 3. 五个问题的直接回答

### 3.1 `listDevices` 的真实数据来源

- **不是**我们自己维护的设备库，**也不只是**纯局域网发现：`DeviceAdapter` 把「原生侧设备快照（`nativeSnapshot`）」与「互传发现到的设备」合并后再序列化（`MiSmartShareDLL.c:258706`、`:261264`）。
- 原生快照来自 `InterconnectDevicesMgr`（`micontinuity_sdk`），**必须已登录**：`[InterconnectDevicesMgr] HandleGetDeviceList user_id_ is null`（`MiSmartShareDLL.c:328602`）。
- 发现层同时存在 mDNS（`micont_rtm.c:10057`、`micontinuity_sdk.c:4783` 的 `"mdns failed"` 错误码）与 Lyra 服务广播/发现（`[midrop][lyra]StartServerFound` / `StartBroadcastFound`，`MiSmartShareDLL.c:135027/135065`；`MiLyraShareServiceListener OnServiceOnline`，`:148046`）。
- **云端**：`lyra-account-device-list` 与 `lyra-identity-p2p-pair-keypair` 两个 proto 文件名在运行时里（`micont_rtm.c:6551/5989`），说明账号设备列表是 Lyra 体系的一部分；但**具体云端拉取调用点未还原** → 这一条**证据不足**。
- 配对态：`sameAccount` 由 **本地 UID 与远端 uidHash 比较**得出（`MiSmartShareDLL.c:147283-147660`），不是云端字段；真正的设备配对密钥是 `lyra-identity-p2p-pair-keypair`。
- **能否不碰 MiService**：不能。账号态与 Lyra 运行时由 MiService 供给（`MiPcContinuity.c:23493` 链接了 MiService `TimiSDK` 的 `IPCAsync`；本地痕迹见 `DataStorage.c:32592` `\mi_login`、`:32645` `SOFTWARE\Mi_SSO`）。保留 MiService 的前提是允许的，所以这不是阻塞项；但「只保留 MiService、其余全自实现」等价于要重写 Lyra 发现与身份体系。
- **结论**：`listDevices` 的**合并与格式**可自实现；**发现与账号设备列表**不可（证据不足）。

### 3.2 互传：字节怎么真的送过去

- RPC 只收 `{deviceId, filePaths}`，**文件内容由原生自己读盘**（`FileAdapter::RegisterPendingTransfer`，`MiSmartShareDLL.c:264033`；`docs/hyperconnect/09-file-transfer.md` 实测一致）。
- 传输是 **HTTP**：`MiDropTransfer.c` 有 `WSAStartup`（`:17`）、`bind`（`:84376`）、`listen`（`:84709`）、`AcceptEx`（`:84500`/`:84563`）、HTTP 头常量 `X-Device-Accept*`（`:15055-15059`）、`multipart/form-data; boundary=`（`:20311`）。**PC 侧是 HTTP 服务端（上传/下载端点），不是自研 TCP**。
- **热点角色**：PC 是创建方/管理方——`[midrop] update skip_softap state false`（`MiSmartShareDLL.c:176296`）与取消时 `[midrop][Cancel] TaskType=Send, ... StopSoftAP`（`:176912`）；手机加入。发现侧由手机广播 `MiLyraShareService`（`:148046`）。
- **对端服务**：手机上的 MiDrop/互传服务（`MiLyraShareServiceListener`），PC 依赖 Lyra 发现它；版本/鉴权**证据不足**（只能看到 `X-Device-*` 头名，看不到取值与校验逻辑）。
- 分段对应：`sendFileTransfer`→`FileAdapter` 读盘注册；`respondToTransfer`→接收确认回调；`cancelFileTransfer`→midrop Cancel + `StopSoftAP`；`transferProgress`→`FileAdapter` 事件；`requestHotspot`/`disconnectHotspot`→midrop 热点模块（具体函数**证据不足**）。
- **结论**：HTTP 语义可自实现，但「设备发现 + 热点凭据 + 鉴权」链条缺失，端到端不可。

### 3.3 妙享桌面链路

- `openSharedDesktop` / `activateSharedDesktop` / `sendNavigationCommand` / `getSharedDesktopStatus` / `disconnectSharedDesktop` 都落在 `SharedDesktopAdapter`（`MiSmartShareDLL.c:300252` 起）；它通过 `miscreenshare` 命名管道驱动 `MiScreenShare.exe`（管道服务端在 `MiSmartShareDLL`：`:201197`、`:201263`、`:201530`）。
- **画面采集**：**不存在**。全量检索无 Desktop Duplication / WGC / `Bitmap` 采集；PC 只收到设备侧推来的 H.264/H.265 流（通道为 `lyra_cast`，`:366063` `LyraCastChannelListener::OnChannelCreated`）。
- **解码/渲染**：`MiScreenShare.exe` 用 FFmpeg 解 H.264/H.265（`:85636`、`:85670`），D3D11 渲染（`:88425`），触摸板输入窗口 `MiScreenShareTouchpadInput`（`:90658`、`:90668`）。
- **传输**：画面走 LyraCast 通道（PDCP/私有封装），进程内再经 `miscreenshare` 管道交给 `MiScreenShare.exe`；不是走我们这支 JSON-RPC 管道。
- **`MiScreenShare.exe` 职责**：接收、解码、渲染、采集输入并回传；不含编码。
- **纯 C# 可行性**：**有条件可**。可行部分：Media Foundation H.264/H.265 解码 MFT（系统自带，无需第三方）、D3D11/SwapChainPanel 渲染（放 `MiHome.Desktop`）、触摸/键盘输入采集（Win32）。不可行部分：LyraCast 通道协议与帧封装、输入消息 schema。性能上系统硬解 + DX 渲染可打平原生，风险主要在通道未知，不在编解码。
- **MiHome.Interconnect 约束**：解码/渲染/输入全部是 Windows 专属 → 必须落 `MiHome.Desktop`；契约层只保留「打开/状态/导航」的抽象接口。

### 3.4 跨设备剪贴板深度

- **是真内容同步**：`ClipboardSyncServiceMgr::Init` 初始化剪贴板服务（`:70392`、`:70547`），从注册表读开关（`:70617`），`SyncClipboardMessageHandler`（`:447967`）与 `HandleClipboardMessage`（`:463811`）负责收发，另有 seq_id 粘贴取消与文件接收取消（`docs/hyperconnect/02-native-binaries.md` §2.4.2）。
- **通道**：Lyra 会话通道（与设备互联同一套会话），不是我们 JSON-RPC 面；协议体是 `com.mi.aiot.ClipData` protobuf（字段名与发送函数**证据不足**）。
- **前提**：已配对的同账号设备在线（与 `setFeatureSetting{crossDeviceClipboardEnabled}` 的能力位一致）。
- **自实现需要**：Lyra 会话通道 + ClipData schema + 本机剪贴板 Win32 监听（Desktop）。**若只要「开关 + 生效状态 + 热键 + 托盘」，今天就能自实现（S）；内容同步是 L 且被通道阻塞**。

### 3.5 架构落差

- 现状方向（我们是 JSON-RPC 服务端、宿主是客户端）**存在的唯一理由**是原生服务封装了 RPC 方法、适配器与传输，我们只能被动提供回调面。
- 自实现后宿主不存在，**应当反转**：由我们在本地进程内主动发现/发起，RPC 面退化为内部 API（`IInterconnectBackend`），仅在需要兼容或做契约测试时保留一层「JSON-RPC 适配器」。
- 对 4 项能力：设备互联可先翻（只读聚合）；互传/妙享/剪贴板必须随通道一起翻，翻不动则保持原生。
- 对 73 条定向用例（12 client + 11 host + 9 protocol + 16 file codec + 14 clipboard policy + 11 transfer drop）：
  - **可直接复用 41 条**：`FileTransferCodecTests`(16)、`ClipboardSyncPolicyTests`(14)、`TransferDropPolicyTests`(11)；
  - **需改写 12 条**：`InterconnectClientTests`（从 RPC 客户端改为后端调用）；
  - **会失效 20 条**：`InterconnectHostTests`(11，宿主握手/进程管理)、`InterconnectProtocolTests`(9，管道帧/黄金向量)——若保留 RPC 适配器可保留其中帧编解码用例，否则替换为后端契约测试。
  - 净结果：73 → 约 53 条保留/改写 + 新增后端契约、协议黄金向量用例。

---

## 4. AGENTS.md 约束需要改到什么程度

现约束原文：「原生编解码重写（H.264、自研传输协议、Miracast RTSP）一律经原生宿主 / sidecar 复用，不在 C# 里重写」。

建议改成**按能力拆分的两条**（不是全放开）：

1. **禁止**：在 C# 里自研 H.264/H.265 编解码器、自研 Miracast RTSP、自研私有传输协议栈。
2. **允许**：调用 Windows 系统能力来实现「采集/解码/渲染/输入」——Media Foundation 解码 MFT、D3D11/DXGI、WGC/Desktop Duplication（若未来需要采集）、Win32 剪贴板与输入注入、wlanapi/移动热点 API；系统 API 封装一律放 `MiHome.Desktop`，`MiHome.Interconnect` 只留抽象接口，保持纯 BCL 跨平台可构建。
3. **附加门槛**：任何自实现协议必须有**逐字节黄金向量或真实抓包**依据；没有证据就明确报「不可用」，不得 Mock、不得假装可用。

这正好覆盖妙享桌面的真实形态：**只用系统解码器 + 系统渲染，不自研编解码**，冲突面收敛为一个 API 调用边界，而不是重写编解码器。

---

## 5. 阶段化实施顺序

> 原则：Phase 1 独立编译、独立验证、不改变现网 4 项能力的默认路径；Phase 2 起每一步都以「证据」为入口门槛。

### Phase 0（先行，不写产品代码）· 证据补采
- 双机抓包（Lyra 发现、MiDrop HTTP、LyraCast 流、ClipData），导出报文样本；补齐 `micont_rtm` / `micontinuity_sdk` 的导出符号与调用点。
- **出口条件**：至少 1 条能力（建议剪贴板文本）拿到完整报文样本；否则后续阶段不启动。

### Phase 1 · 本地后端骨架（可独立交付）
- `MiHome.Interconnect`：新增 `IInterconnectBackend` 与 `SelfHostedInterconnectBackend`，未实现方法统一返回 `FEATURE_NOT_SUPPORTED`；默认仍走 `NativeHost`，通过显式配置切换。
- 自实现且可验证的部分：账号态（复用 `MiServicePipeClient`）、设备历史（本地存储 v2）、剪贴板开关策略、能力探测。
- `MiHome.Desktop`：只加后端选择与「自实现后端：未实现」的明确提示，不新增假数据。
- **验收标准（可测试/可实测）**：
  1. `dotnet build` 与 `dotnet build src/MiHome.Desktop` 均为 0 警告 0 错误；
  2. 73 条定向用例全通过、0 失败 0 跳过；
  3. 新增单测：账号态与原生宿主 `getAccountStatus` 数值一致；设备历史写入/读取/清理往返一致；未实现方法全部返回 `FEATURE_NOT_SUPPORTED`；
  4. 实机：默认配置下设备列表数量与改动前一致；切到自实现后端后，UI 明确显示不可用原因，无崩溃、无 Mock 数据。

### Phase 2 · 设备发现（只读）· L
- 按 Phase 0 样本实现 mDNS/Lyra 只读发现与 `sameAccount` 计算；不发起任何写操作。
- 验收：同一局域网内发现集合与原生 `listDevices` 逐项一致（id/uniDid/online/sameAccount），差异率 0；换账号/登出用例正确降级。

### Phase 3 · 跨设备剪贴板内容同步 · L
- 复用 Phase 2 通道 + `ClipData` schema + Desktop 剪贴板监听。
- 验收：文本/图片/文件列表三类双机往返；seq_id 粘贴取消时序正确；开关关闭时不收不发。

### Phase 4 · 小米互传 · XL
- 复刻 HTTP 端点与 multipart、SoftAP 创建/回收、发现与接收确认、进度事件。
- 验收：与真机互传 1 GB 文件成功、进度单调、取消后热点关闭、断网报错明确；抓包与原生同构。

### Phase 5 · 妙享桌面 · XL
- LyraCast 通道 + 系统 H.264 解码 + D3D11 渲染 + 输入/导航回传（全部 Windows 侧）。
- 验收：双机打开/激活/断开；1080p 30fps 下 CPU/GPU 占用不高于原生 120%；返回键/触摸事件行为一致；无画面时明确报不可用。

---

## 6. 注定做不到的部分（不美化）

1. **手机端协议**：MiDrop/妙享桌面的对端在 Android 设备上，PC 侧反编译无法给出对端的服务实现与版本差异 → 端到端兼容只能靠抓包试错。
2. **Lyra 身份与云端设备列表**：`lyra-identity-p2p-pair-keypair`、`lyra-account-device-list` 只有 proto 名，没有字段、签名算法、云端端点与证书链 → 无法保证配对与账号列表一致。
3. **PPCS/P2P 打洞与中继**：`PPCS_API.dll` 只有流程外壳与错误码，没有打洞/中继报文 → 跨网段（非同一局域网）传输无法自实现。
4. **LyraCast 流封装与输入报文**：仅有通道回调名与 `parseH264NAL` 片段，没有时间戳/分片/丢包恢复规则 → 妙享桌面无法保证帧同步与输入语义。
5. **纯 C# H.264 编码**：本场景不需要（PC 不采集），但若未来要「屏幕扩展」这类 PC→设备投屏，纯 BCL 不可能，必须系统编码器（且屏幕扩展已被产品明确移出）。
6. **MiHome.Interconnect 纯 BCL 下的 Windows 能力**：SoftAP、剪贴板、Media Foundation、D3D11 均不能进契约层；只能在 `MiHome.Desktop`，这意味着「一个跨平台程序集搞定全部」不成立。

---

## 7. 证据缺口清单（明确标注「证据不足」）

| 缺口 | 影响能力 | 现状 |
| --- | --- | --- |
| Lyra 设备列表云端拉取调用点与报文 | 设备互联 | 只有 proto 名（`micont_rtm.c:6551`），调用点未还原 |
| MiDrop 鉴权头取值与校验、手机端服务版本 | 小米互传 | 只见头名（`MiDropTransfer.c:15055-15059`） |
| `requestHotspot`/`disconnectHotspot` 具体实现函数 | 小米互传 | 只见 `skip_softap`/`StopSoftAP` 日志（`:176296`、`:176912`） |
| LyraCast 帧封装/时间戳/输入消息 schema | 妙享桌面 | 只有通道回调与解码器证据 |
| `ClipData` 字段与序列化、seq_id 规则 | 剪贴板 | 只有处理器与 vtable 名 |
| `deviceId` 十六进制逐字节规则 | 设备互联 | 只有 `FileAdapter::ParseDeviceId` 函数级证据 |

> 结论：**当前证据足以支撑「Phase 1 本地后端 + 控制面」，不足以支撑「Phase 4/5 传输层」**。若目标是「完全不依赖原生」的 4 项能力，正确路径是先做 Phase 0 证据补采，否则会在传输层反复试错且无法验收。
