# 文件互传真实编解码（阶段四落地说明）

本文件记录阶段四：把「互传」从 Mock / 伪进度换成**对真实原生宿主 `MiPcContinuity.exe`
（FileAdapter 1.2.0.34）的编解码**。结论先行：

- 文件内容**不走 RPC**。`sendFileTransfer` 只传 `{deviceId, filePaths}`，原生自己从磁盘读
  （实测日志 `[FileAdapter] Added file: ...`），网络传输与校验都在 `micont_rtm.dll` / `micontinuity_sdk.dll` 里。
  C# 侧没有任何"文件分块 / binary-channel"逻辑，也不应该有。
- 契约文档（[03-interconnect-rpc.md](03-interconnect-rpc.md) §3.8）里的 `{running,status,progress}`
  与实测形状**不一致**；真实形状是 `{count,transfers[]}`，本层两种都读，写回给 UI 用真实形状。
- `respondToTransfer` 只认 **`accept`**，传 `accepted` 会被原生拒绝。
- `deviceId` 在原生侧按**十六进制**解析，事件里回写成 8 位小写 hex；不规范化会出现"设备号对不上"。

## 1. 链路总览

```
WinUI3 互传页（TransfersPage / TransfersViewModel）
   └─ InterconnectClient（本地校验 + 参数规范化 + 结果解码）
        └─ FileTransferCodec（JSON ↔ 模型，宽容解析）
             └─ NativeInterconnectHost（C# 作 RPC 服务端，见 08 文档）
                  └─ MiPcContinuity.exe / FileAdapter（读盘、建连、传文件、推事件）
```

| 谁做 | 做什么 |
| --- | --- |
| C#（`MiHome.Interconnect`） | 参数拼装（deviceId 规范化、`accept` 字段）、本地前置校验、忙判定、把原生事件/状态解码成模型、热点事件合成进度 |
| 原生 FileAdapter | 从 `filePaths` 读盘、`RegisterPendingTransfer`、按扩展名推断 `fileType`、传输与进度上报、接收确认后落盘到 `fileTransferSaveDirectory` |
| 原生运行时（`micont_rtm.dll` 等） | 设备发现/建连/实际传输，C# 不参与 |

## 2. 探针方法与实测环境

- 宿主：`C:\Program Files\MI\HyperConnect\2.0.3.566\resources\native-interconnect\win32\MiPcContinuity.exe`
  （`--socket \\.\pipe\...` 启动，`getPlatformStatus` 回 `hostVersion = 1.0.0.100`、`platform = win32`）。
- 探针：临时进程内工程 `%TEMP%\miconset-probe`（引用 `MiHome.Interconnect`，用
  `NativeInterconnectHost` + `JsonRpcServerHost` 起服务端再拉起宿主），日志
  `%TEMP%\probe-transfer.log`、`%TEMP%\probe-transfer2.log`。
- 复现要点（与 `NativeHostTests` 的真实链路用例同一套代码）：
  1. `new NativeInterconnectHost(options)` → `StartAsync()`（起命名管道服务端并拉起宿主）；
  2. `host.CallAsync("interconnect.xxx", params, timeoutMs)` 反向调用；
  3. 订阅 `host.Notification` 抓 `interconnect.transferProgress` 等事件。

**一个容易踩的坑**：方法名必须带 `interconnect.` 前缀。探针第一轮用小写无前缀名字调用，
原生回的全是 `method not found: getFileTransferStatus`（`-32601`），看起来像"未实现"；
带上前缀后同一方法正常返回。因此判断"某方法没实现"时，必须先确认调用名是完整方法名。

## 3. 实测证据（原文摘录）

```
[call] interconnect.sendFileTransfer params={"deviceId":"10001","filePaths":["C:\\...\\probe-single.bin"]}
    => {"accepted":false,"operationId":"op-808494902","reason":"Device not found or unavailable"}
[event] interconnect.transferProgress payload={"currentSize":0,"deviceId":"00010001","direction":"send",
    "error":"Device not found","fileCount":1,"fileName":"probe-single.bin","fileType":"file",
    "operationId":"op-808494902","progress":0.0,"status":"failed","thumbnailData":"","totalSize":0}
[call] interconnect.getFileTransferStatus params=<null>
    => {"count":1,"transfers":[{"currentSize":0,"deviceId":"00010001","fileCount":1,"fileType":"file",
        "message":"Device not found","operationId":"op-808494902","progress":0.0,"status":"failed",
        "thumbnailData":"","totalSize":0}]}
[call] interconnect.respondToTransfer params={"operationId":"probe-operation","deviceId":"probe-device","accepted":true}
    => {"accepted":false,"reason":"Missing required params: operationId or accept"}
[call] interconnect.openFileTransfer params={}
    => {"accepted":false,"reason":"MiDropUI not available"}
[call] interconnect.cancelFileTransfer params={}
    => {"accepted":true,"reason":"All transfers cancelled"}
[call] interconnect.sendFileListConfirmed params={"operationId":"probe-operation","accepted":true}
    FAILED: [-32601] Method not found
```

对应原生日志（说明"原生自己读盘 + deviceId 十六进制"）：

```
[FileAdapter] Request params: {"deviceId":"10001","filePaths":[...]}
[FileAdapter] deviceId (from hex string '10001'): 65537
[FileAdapter] Added file: C:\Users\hiyan\AppData\Local\Temp\miconset-probe-files\probe-single.bin
[FileAdapter] RegisterPendingTransfer: operationId=op-808494902 deviceId=65537 fileCount=1
    fileName=probe-single.bin fileType=file thumbnailDataSize=0
```

### 3.1 各调用的实测行为

| 调用 | 实测返回 / 行为 |
| --- | --- |
| `sendFileTransfer`（`deviceId:"10001"`，真实文件） | 原生先 `Added file`、建 `op-<9位>`，设备不存在 → `{accepted:false, operationId, reason:"Device not found or unavailable"}`，**并推一条 failed 的 `transferProgress`** |
| `sendFileTransfer`（`filePaths: []`） | `{accepted:false, reason:"No valid file paths provided"}`（deviceId 合法时才会走到这条） |
| `sendFileTransfer`（`deviceId:"probe-device"`） | `{accepted:false, reason:"Invalid deviceId format: invalid stoul argument"}`；**先校验 deviceId，再校验文件** |
| `sendFileTransfer`（不存在的文件路径） | 仍 `Added file:` 并建 operationId，随后按"设备不存在"失败；**不校验文件是否存在** |
| `sendFileTransfer`（文件名含 `\|`） | 原生**不校验**非法字符（`bad\|name.txt` 照收，`fileType:"txt"`）；非法字符是 JS 层规则 |
| `sendFileTransfer`（目录） | 照收，`fileName:"folder"`、`fileType:"file"`（目录不当普通文件，但原生不拒） |
| `respondToTransfer`（`accept:true`，id 不存在） | `{accepted:false, reason:"operationId not found: probe-operation"}` |
| `respondToTransfer`（只有 `accepted:true`） | `{accepted:false, reason:"Missing required params: operationId or accept"}` |
| `cancelReceiveTransfer`（id 不存在） | `{accepted:false, reason:"operationId not found: ..."}` |
| `cancelFileTransfer({})` | `{accepted:true, reason:"All transfers cancelled"}` |
| `openFileTransfer({})` / `（带 filePaths）` | `{accepted:false, reason:"MiDropUI not available"}`（HyperConnect 不带 MIdrop UI） |
| `refreshFileTransferDiscovery` | `-32601`（**未实现**，且 `getPlatformStatus.supportedMethods` 里也没有） |
| `sendFileListConfirmed` | `-32601`（**未实现**） |
| `getFileTransferStatus`（空闲） | `{"count":0,"transfers":[]}` |
| `getFeatureSettings` | `{"settings":{crossDeviceClipboardEnabled,downloadPath,fileTransferSaveDirectory,sharedDesktopAutoHideControls,userExperienceProgramEnabled}}`（**只有 5 项**，没有 `fileTransferEnabled` 等布尔位） |
| `listDevices` | `{"devices":[]}`（本机 0 台，故**成功传输 / 接收路径无法端到端实测**） |

`getPlatformStatus.supportedMethods`（32 个）：`ping/getPlatformStatus/getNetworkStatus/getFeatureSettings/
setFeatureSetting/acceptPrivacyConsent/withdrawPrivacyConsent/openNativePanel/checkEnv/getAccountStatus/
syncAccount/listDevices/switchDevice/removeDevice/openSharedDesktop/activateSharedDesktop/
disconnectSharedDesktop/getSharedDesktopStatus/getSharedDesktopFocus/getRecentApps/openRecentApp/
checkAppIsValid/disconnectRecentApp/openFileTransfer/sendFileTransfer/cancelFileTransfer/
getFileTransferStatus/respondToTransfer/cancelReceiveTransfer/requestAddDeviceQr/cancelAddDeviceQr`。

## 4. 真实数据形状

### 4.1 `deviceId`

- 原生 `std::stoul(deviceId, nullptr, 16)`：`"10001"` → `65537`，事件/状态回写 `"00010001"`。
- 非十六进制串 → `Invalid deviceId format: invalid stoul argument`（`accepted:false`，不抛异常）。
- 落到 `DeviceIdCodec`：去空白与 `0x` 前缀；1–8 位 hex → 固定 8 位小写（`ToString("x8")`）；
  其余原样透传（Mock 的 `mock-xiaomi-15` 这类 id 不能被改坏）；`AreEquivalent("10001","00010001") == true`。

### 4.2 `sendFileTransfer` 参数

```jsonc
{ "deviceId": "00010001",          // 必填，已规范化为 8 位 hex
  "filePaths": ["C:\\...\\a.bin"] } // 必填，非空；绝对路径；原生自行读盘
```

没有 `totalSize`、没有文件内容、没有 `fileId`。总大小只在 JS 层用于**回填进度事件**
（`TransferProgressNormalizer.RecordSendPreparation`），不发给原生。

### 4.3 `interconnect.transferProgress`（发送方向）

| 字段 | 说明 |
| --- | --- |
| `operationId` | `op-<9 位数字>`；原生状态/事件一致。老版本可能只给 `taskId` |
| `deviceId` | 8 位小写 hex（规范化后的 deviceId） |
| `direction` | `send` / `receive`（**事件**用 `direction`；热点事件用 `role`） |
| `status` | `running` / `completed` / `failed` / `cancelled` / `rejected` / `waiting` |
| `progress` | `0.0`–`1.0` 的比例（失败/未开始为 `0.0`） |
| `currentSize` / `totalSize` | 字节数；设备不存在时都是 `0` |
| `fileCount` / `fileName` / `fileType` | 本次传输文件数与首文件名；`fileType` 由扩展名推断 |
| `thumbnailData` | 缩略图（字符串，实测为空串） |
| `error` / `message` | 失败原因（事件里叫 `error`，`getFileTransferStatus` 里叫 `message`） |

### 4.4 `getFileTransferStatus`（真实形状）

```jsonc
{ "count": 1,
  "transfers": [ { "operationId","deviceId","direction"?, "status","progress",
                   "currentSize","totalSize","fileCount","fileType","thumbnailData","message" } ] }
```

- 已完成/失败的条目**不会被原生清空**（会一直是 `failed`），所以"是否忙"必须按状态过滤，
  不能看 `count`。
- 真实条目**没有** `direction`（发送/接收方向在状态表里缺失），UI 用 `send` 作为默认并靠
  `transferProgress` 事件纠正。
  > 只适用于旧 HyperConnect 宿主（`MiPcContinuity.exe`）。**现行 XPM 后端**（小米电脑管家
  > `MiSmartShareHost.exe`）的 `midrop.task.status.get` 每条都带 `type`（0 = 发送 / 1 = 接收，
  > 与 `receive:bool` 同义），见 [../xpm-smartshare-surface.md](../xpm-smartshare-surface.md) §2.1。
  > 因此「等确认的接收请求」必须**按方向过滤**（`TransferIncomingPolicy`），不能只看
  > `status == waiting`：发送任务也会停在 waiting。

### 4.5 `fileType` 推断

| 输入（实测） | `fileType` |
| --- | --- |
| `probe-single.bin` | `file` |
| `bad\|name.txt` | `txt` |
| 目录 `folder` | `file` |

规则：按扩展名对照白名单，命中 → 扩展名本身（大写小写按原生实现内部归一）；未知扩展名与目录
→ `file`。除 `.txt` / `.bin` / 目录三种情况外，`.jpg` / `.png` / `.mp4` 等属于**按同一规则的推断**
（本机无设备、无法构造真实图片传输来实测）。Mock 与原生一致（`KnownFileTypes` 白名单 + 未知回落
`file`），保证界面在 Mock 下也是同一套表现。

### 4.6 `respondToTransfer` / `cancelReceiveTransfer`

```jsonc
// 接受/拒绝
{ "operationId": "op-123", "accept": true, "deviceId": "00010001" }   // deviceId 可选
// 取消接收
{ "operationId": "op-123", "deviceId": "00010001" }
```

- `accept` 是**布尔字段名**，不是 `accepted`；缺 `operationId` 或 `accept` → 
  `Missing required params: operationId or accept`。
- id 必须来自真实的 `operationId`/`transferArrived`，否则 `operationId not found: <id>`。

### 4.7 `transferArrived`（未实测，按 JS 规则宽容解析）

本机 `listDevices = 0`，没有任何设备能真正发起接收，所以到达事件只做了**形状宽容**：
`files` 可能是数组、单个对象、或字符串；缺 `files` 时用 `fileName` + `fileCount`
（都没有则计 0）；`operationId` 与 `taskId` 任一存在即可，都没有则整条忽略。

### 4.8 失败码链路（2026-11-07 实测，手机 ↔ 小米平板）

真实失败的完整链路（860 MB 视频，`op-50596640` / `taskId=43671`）：

```
12:20:05  sendFileTransfer accepted，原生 Added file + RegisterPendingTransfer，开始 kFileSending
12:26:21  currentSize == totalSize == 902064719（100%），但 status 仍是 running
12:26:54  [midrop][lyra]OnChannelTransferProgressUpdate kMiContPacketTransferStateFailed
          DestroyChannel, channel_id=40, err_code=0
12:26:54  OnChannelRelease channel_id=40 err_code=52014 MiContGetErrMsg="channel destroy manually"
12:26:54  task set error 402 → kFailed
12:26:55  FileAdapter OnTransferFailed: error=402 normalizedError=LYRA_CHANNEL_RELEASE
```

- **失败发生在收尾阶段，不是传输中断**：字节数已达 100%，在等对端确认的那 32 秒里通道被释放。
  这条判据（`currentSize >= totalSize`）比错误码本身更能说明用户该做什么，界面据此区分
  「发完等确认失败」与「传到一半断了」。
- `LYRA_CHANNEL_RELEASE` 是 **FileAdapter 的归一化值**，不是 lyra 原码：`error=402` 是 midrop 任务错误，
  `52014 / channel destroy manually` 是通道释放码。
- 释放方是通道的一端（`DestroyChannel` 在本地是失败后的清理动作），对齐到实际体验：对端退出接收、
  切到后台或落盘失败，发送端只能看到"通道没了"。**没有**热点断开、也没有设备掉线（`OnServiceOffline` 无记录），
  所以不要把它当成网络路径问题去排查。
- 界面文案统一走 `TransferFailureText`（`Client/TransferFailureText.cs`）：认识的码翻中文，
  不认识的码原样透传（保留按码搜日志的能力），并叠加上面那条"已发完"判据。
  原始码仍会以 `HC 传输失败：… error=…` 的形态落到 `desktop-.log`。

## 4.9 接收失败：入站防火墙没放行宿主（2026-11-07 实测，手机 / 平板 → PC）

> **2026-11-12 现状**：本节记录的失败发生在「随包宿主」时期。不再随包后实际跑的就是安装版，
> 官方安装器通常已写好 `MiPcContinuity` 规则；但升级换了版本目录、绿色解压或自定义 `nativeHostPath`
> 仍会缺规则，所以「检测 + 一键提权放行」保留，只是触发概率大幅下降。

**现象**（`desktop-.log` + `%ProgramData%\MI\Lyra\Log\micont_service_micont_*.log`）：

```
13:29:09  [midrop][lyra]MiLyraShareServiceListener OnServiceChanged service_name=...:miLyraShare device_id=7A6B12A2
13:29:10  [midrop][lyra]OnChannelConfirm device_id=7A6B12A2 service_name=pcmanager:miLyraShareTransfer channel_id=47
13:29:10  [midrop][lyra]OnReceiveSessionRequestResult result.code=0
13:29:10  [midrop][lyra]receive file ConfirmChannel kMiContChannelConfirmResultAccepted err_code=0
13:29:10  lyra-channel: ... local_addr=192.168.x.104, addr=192.168.x.103, port=63180 ...   # 本机开的接收端口
          —— 之后 19 秒无任何 file_send_request / OnChannelReceive / OnReceiveTaskArrived ——
13:29:29  lyra-channel: HandleChannelRemove channel_id=47, error_code=52014, msg="channel destroy manually"
```

同时 `getFileTransferStatus` 全程 `{"count":0,"transfers":[]}`，本进程没有 `transferArrived`、
`HC 收到互传请求` 一条都没有 —— 看起来像"手机根本没发"，实际是**对端连不进本机**。

**原因**：接收方向的字节流不走 RPC，也不复用 Lyra 的长连接，而是由原生在**本机开一个 TCP 端口**
（`NotifyChannelServerCreated port=63180`，`ChannelHandler::HandleChannelCreate ... is_socket=1`），
对端连进来后发 `file_send_request`。Windows 防火墙按**程序**放行入站：当时随包宿主
（产物 / 仓库里的 `native-interconnect\win32\MiPcContinuity.exe`）没有任何入站规则，
被 default-inbound=Block 静默丢弃；安装版宿主由 HC 安装器写过 `MiPcContinuity` 规则（Profile=Any），
所以「官方客户端能收、我们的能发不能收」。

**证据**（`HNetCfg.FwPolicy2` 枚举 688 条规则 / 267 条启用中的入站允许）：

| 宿主路径 | 命中的入站允许规则 |
| --- | --- |
| `F:\...\artifacts\publish\...\native-interconnect\win32\MiPcContinuity.exe`（随包） | **0 条** → BLOCKED |
| `C:\Program Files\MI\HyperConnect\2.0.4.577\resources\native-interconnect\win32\MiPcContinuity.exe` | `MiPcContinuity` → ALLOWED |

**修复**：给**实际在跑的那个宿主 exe** 加一条入站放行（任意配置文件，程序级即可，端口是动态的）：

```powershell
netsh advfirewall firewall add rule name="MiHome.NET 互联接收（MiPcContinuity）" `
  dir=in action=allow program="<宿主 exe 绝对路径>" enable=yes profile=any
```

界面入口：设置 → 设备互联 → 「接收文件（手机 / 平板 → 本机）」一行 + 「放行接收（需要管理员）」
（`Services/NativeHostFirewall.cs`：COM 只读检查 + `netsh` 提权添加）。

**启动自动处理**（`InterconnectSession.EnsureInboundFirewallAsync`，在 `InitializeCoreAsync` 里、**拉起宿主之前**执行）：

1. 先用 `NativeHostLocator` 解析出宿主 exe 路径（只定位、不拉起），对这份 `MiPcContinuity.exe` 做 `Check()`；
   已放行直接返回，不打扰；
2. 未放行 → 申请提权（`runas`）执行上面那条 netsh；进程本身已经是管理员时直接跑，不弹 UAC；
   顺序很关键：规则必须在 `MiPcContinuity.exe` **开始监听之前**就位，后补只对之后的连接生效，
   第一波从手机发来的连接仍会被丢；
3. 用户点了 UAC 的「否」→ 把该宿主路径记进 `Interconnect.FirewallDeclinedHostPath`，
   之后同一路径的启动**不再自动申请**（换路径——比如重新发布到新目录——才会再问一次）；
4. 结果都落到 `desktop-.log`（`HC 接收放行：…`），设置页那行状态同步刷新。

规则是**程序级 + 绝对路径**，所以重新发布到别的目录、换机器都要重新放行一次；
手动按钮任何时候都能重试，不受"拒绝过"的记忆影响。

> **只能按路径放行，不能按文件名**：Windows 防火墙规则没有 `MiPcContinuity.exe` 这种通配写法，
> 匹配的是进程映像的**绝对路径**。所以"按名字检查"只用于诊断：`Check()` 会把「已为另一份
> `MiPcContinuity.exe` 放行（如官方安装版）」写进状态里 —— 这时接收仍然是坏的，因为当前跑的是随包那份。

**排查口径**：发送方向（PC → 手机）正常、只有接收失败时，先看这一行状态，不要先去怀疑热点 / 网络路径；
`transferArrived` 全无 + 通道 19 秒后被 `channel destroy manually` 是这条问题的指纹。

### 4.10 XPM 发送失败：`error=404` 背后是 lyra 通道建不起来（2026-11-17 实测，PC → 平板）

现行 XPM 后端（`MiSmartShareHost.exe`，6.0.0.39）把失败原因放在 `task.status.get` 的
**`statuses[].error`**（整数），不是 `message`。一个字节都没发出去时的实测快照：

```jsonc
{"statuses":[{"deviceId":3546743164,"error":404,"event":"taskFailed","receive":false,"state":6,
  "task":{"channel":143,"fileCount":1,"filePath":"C:\\Users\\…\\qbank-0.0.62.apk","files":[],
          "nounce":62240,"taskId":26144,"taskType":0},"taskId":26144,"type":0}]}
```

同一时刻的原生日志（`C:\ProgramData\MI\AIoT\Log\smart_share_log.txt`）才是真原因：

```
23:31:53,243 [midrop] task_id 26144 set state 2, kWaitReceive
23:31:53,244 [midrop][lyra]SendFile send RequestJoinSession()
23:31:53,245 [midrop][lyra]send file CreateChannel com.miui.mishare.connectivity, conn_medium_type=32, send_channel_id_=752
23:31:53,675 [midrop][lyra]OnChannelConfirm … channel_id=752 trust_level=16 connect_medium_type=32
23:31:53,675 [midrop][lyra]ConfirmChannel kMiContChannelConfirmResultAccepted err_code=0
            —— 之后 11 秒没有任何 ConnectSocketServer / file_send_request ——
23:32:05,085 [midrop][lyra]OnChannelCreateFailed … err_code=33006 MiContGetErrMsg="kcp trans timeout"
23:32:05,086 [midrop] task set error 404
23:32:05,086 [midrop] call StopSoftAP task_id 26144
23:32:05,086 [midrop] task_id 26144 set state 6, kFailed
23:32:05,086 WARNING message_channel_selector.cpp BT&WIFI channel neither valid
```

- **`404` 不是「文件没找到」，是 midrop 的通道失败码**：`state` 从 2（等对端接手）直接跳到 6（失败），
  `currentSize` 始终 0。lyra 侧的真码是 `33006 kcp trans timeout` —— 对端在 KCP（UDP）数据面上没有回应，
  于是 `BT&WIFI channel neither valid`，任务收尾时把刚起的 SoftAP 停掉。
- **不是本机防火墙**：同一台机器上 `MiSmartShareHost.exe` 的入站 / 出站 `Allow` 规则齐全（`Profile=Any`），
  而且剪贴板的 `shared_channel`（TCP）在同一次会话里 120 ms 就 `ConnectSocketServer` 成功；
  只有 `miLyraShareTransfer` 这条通道在确认后收不到任何数据包。
- **`402` 是同一族的另一个码**：对端主动释放通道（§4.8 的 `LYRA_CHANNEL_RELEASE`）。
- **落点**：`XpmInterconnectCaller.MapFileTransferStatus` 现在把 `statuses[].error` 透出成
  `transfers[].error`（`0` / 缺失为 `null`），`TransferFailureText` 认 `402` / `404`，
  其余纯数字码统一写成「传输失败（原生错误码 N）」；之前这个字段没带出去，界面只能显示
  「原生未说明失败原因」，用户与日志都拿不到线索。

**排查口径**：0 字节 + `error=404` + 原生 `OnChannelCreateFailed` 三件套 = 对端没应答，
按「设备侧」查（平板是否唤醒、小米互传接收服务是否在跑、两台设备是否同一 Wi-Fi），不要按文件问题查。

**失败原因的送达顺序（2026-11-17 23:45 实测，容易白改一次）**

同一个失败会从两条路各来一次，**先到的往往没有原因**：

| 来源 | 形状 | 带错误码 |
| --- | --- | --- |
| 宿主回调 `taskStateChanged` | `{"state":6,"type":0,"taskId":21131}` | ❌ |
| 轮询 `task.status.get` | `{"statuses":[{"state":6,"error":404,…}]}` | ✅ |

界面「最近传输失败记录」是按 op 只写一次的，所以只要回调先到，那一条就会永久停在
「原生未说明失败原因」——`MapFileTransferStatus` 已经把码带出来了也没用。
落点：`TransfersViewModel.RecordHistory` 允许**用后到的真实原因原地替换**那条占位记录
（`IsUninformative` 判 null / 「原生未说明失败原因」/「传输失败」），日志里留一行
`传输失败原因已补全：op=… … → …`。

### 4.11 已确认的原生缺陷：midrop 的 P2P 介质升级会把通道自己走死（2026-11-18 实测）

**现象**：PC → 小米平板 9 Pro，任何文件都是 0 字节失败；**官方客户端同样失败**，
所以与本仓库的调用路径无关。两种网络拓扑（PC 走有线 / PC 走 Wi-Fi）都复现。

lyra 服务日志（`C:\ProgramData\MI\Lyra\Log\micont_service_micont_*.log`）的固定剧本：

```
00:04:03.057  CreateChannel miLyraShareTransfer, connect_medium_type=20(p2p)
00:04:03.058  复用已有物理连接 phys=C27C6A0D, medium=100(wifi_lan1)
              trans_addr = 本机 192.x.x.101:62732 ↔ 平板 192.x.x.102:42083（家庭路由）
00:04:03.459  OnChannelConfirm … trust_level=10(same account)         ← 握手过
00:04:03.494  LogiWorkflow → 18(kMediumUpgradeAsServer)               ← 开始介质升级
00:04:03.821  p2p started（PC 开 Wi-Fi Direct 热点 192.168.x.1）
              平板为加入该热点离开家庭 Wi-Fi，192.x.x.102 失效
00:04:09.475  OnConnectPhysDisconnect phys=C27C6A0D err=33006 "kcp trans timeout"
00:04:18.473  logical conn timeout → 15006 → channel 787 失败
```

- **平板确实连上了热点**：一次成功案例里 lyra 在新路径上为另一个服务建过 KCP
  （`192.x.x.1:58013 ↔ 192.168.x.184:42083`，`[QOS] srtt=15`，收发正常），说明热点与驱动不是完全不可用；
  只有 `miLyraShareTransfer` 这条通道**没有迁移过去**——它一直停在 `kMediumUpgradeAsServer`，
  收尾时我们这侧 `send_count=556, sent_count=556`（全"发出"到旧地址），对方一个包也没收到。
- 两个错误码是同一件事的两种收尾：`33006 kcp trans timeout`（旧路径随平板换网而死）、
  `15006 logical conn timeout`（更靠前，连逻辑握手都没应答）。界面统一按 `404` 显示。
- **不是防火墙**：`MiSmartShareHost.exe` 入站/出站 `Allow`（Profile=Any）齐全；
  **不是文件**：`currentSize` 恒为 0；**不是我们的参数**：`createSendTask` / `taskCreated` / `state 2` /
  `OnChannelConfirm accepted` 全部正常。
- **RPC 层无法干预**：宿主只暴露 23 个 `midrop.*` 方法
  （`createSendTask` / `cancelTask` / `receiveTask` / `getCachedDeviceList` / `setDownloadFolder` …），
  没有任何一个能指定或锁定传输介质；介质由宿主内部按 p2p 申请。

**机器侧线索**：`netsh wlan show drivers` → `支持的承载网络: 否`；Intel AX200 驱动 22.240.0.6（2023-06）。
"STA + GO 并发"在旧驱动上出问题的可能性存在，升级无线驱动是唯一可能改变原生行为的软改动。

**实用结论**：在这台机器 / 这组版本（电脑管家 6.0.0.39，lyra 5.1.231.10）上，
小米互传发送不可用；要传文件先走别的通道（SMB / 妙享桌面 / 局域网共享），
并把上面这段剧本反馈给小米（`kMediumUpgradeAsServer` + 33006/15006 是明确指纹）。

### 4.12 第二种失败模式：对端在逻辑握手阶段直接拒绝（`error=302`，2026-11-18 实测）

与 §4.11 的 404（介质升级走死）**不同**：这次对端在 `LOGI_CONN_REQUEST` 后 ~270 ms 内回
`LOGI_CONN_RESPONSE status:3`，主动拒绝，PC → 小米 15 与 PC → 平板 9 Pro Max 都复现（22:58 / 23:00 / 23:01 / 23:07 四轮）。

```
# smart_share_log.txt（C:\ProgramData\MI\AIoT\Log）
[midrop] HandleCreateSendTask device_id 3546743164, selected_parent_dir …, size 1, TaskFromType 3
[midrop] task 9702 created / execute, type 0 / set state 2, kWaitReceive
[midrop][lyra] SendFile send RequestJoinSession()
[midrop][lyra] send file CreateChannel …miLyraShareTransfer, conn_medium_type=32, send_channel_id_=242
[midrop][lyra] OnChannelCreateFailed device_id=D367017C … err_code=3 MiContGetErrMsg=unknown
[ERROR] [midrop] task set error 302 → set state 6, kFailed

# micont_service_micont_*.log（C:\ProgramData\MI\Lyra\Log）
HeteroChannel::CreateChannel … options={trust_level=48, timeout=10000}（宿主内部发起，与我方参数无关）
ConnectionManager::RequestConnection … medium_type=20(p2p), confirm=1, my_device_id=C11CDE2B
LogiConnClientHandler::RequestConnectPhysServer … reuse phys_conn_id=4F38E460, medium=100(wifi_lan1)  ← 复用物理连接成功
LogiStateAuthClient::HandleReceiveConnectData … auth reuse success, reuse key_index=3           ← 账号鉴权通过
LogiConnProtocol::PrintFrame frame=logi_frame{frame_type:LOGI_CONN_RESPONSE(2), frame_response{status:3, private_data_size:168}}
LogiStateConnectFailed::OnStateEnter … err_code=15015 err_msg="logical conn connection remote reject"
ChannelClientHandler::OnConnectFailed :525 user reject, reason: 3 (inner: 15015)
IRtmChannelListenerImpl::OnChannelCreateFailed … code:3
```

- **不是本端实现**：宿主只暴露 `createSendTask`，官方客户端 `MiDropViewModel.SendFileToDevice`
  调的是同一方法、同一参数形状（`deviceId + selectedParentDir + type=3 + files`），lyra 建连完全在宿主内部；
  我方代码没有任何可影响握手的入口。
- **不是设备离线 / 忙**：失败前后 `getCachedDeviceList` 里两台设备都是
  `offline:false, busyWithMe:false, sendState:0, receiveState:0, discovered:true`；
  物理连接上的 keep-alive 正常，剪贴板等其它服务仍走同一物理连接。
- **不是账号鉴权**：`auth reuse success`，同步帧里 `encrypted_cred_size:142` 完整。
- **302 的官方语义**：反编译 `MiDropErrorDescription.DescribeTaskError` 里
  `302 → MiDrop_ConnectDeviceBusy`（「对方设备正忙」），配套 `MiDropTransferPresentationPolicy`
  把 302 的标题也归到「对方设备正忙」。`TransferFailureText` 已收录该码族并给出可操作文案。
- **与 404 的区分**：404 = 通道确认后数据面无响应（介质升级走死，§4.11）；
  302 = 逻辑握手即被对端拒绝。两者的 `OnChannelCreateFailed` 前置过程完全不同，
  lyra 内码也不同（33006/15006 vs 15015）。
- **待排除（设备侧，本机无法验证）**：手机 / 平板的互传快捷开关、锁屏状态、
  「仅同账号设备」接收限制、设备端 mishare 服务状态；以及反向（手机 → PC）是否成功——
  若反向成功而正向持续 302，则是设备端对接收会话的拒绝策略，同样超出 RPC 层可控范围。

### 4.13 `switchDeviceDiscoveryStatus` 空参数 = 关闭可被发现，会当场取消进行中的任务（2026-11-19 实测）

**现象**：点发送后任务瞬间变 `state 8 / kCancelled`，进度恒空、无错误码，界面显示「已取消」；
手机 → PC 也发不过来（手机上表现为取消发送）。

**根因**：`smartshare.midrop.switchDeviceDiscoveryStatus` 的参数是宿主 UI 的两处「可被发现」布尔开关，
不是无参方法：

```jsonc
// 开启（CanBeFoundStatus=2，status 查询变 2）
{"controlCenterStatus": true, "settingPageStatus": true}
// 只开设置页开关（CanBeFoundStatus=1，status 查询变 1）
{"settingPageStatus": true}
// 空参数 = 两个开关都关（CanBeFoundStatus=0）——旧实现就是这么调的
{}
```

空参数调用后宿主依次执行 `HandleSwitchDeviceDiscoveryStatus control_center_status=0 setting_page_status=0`
→ `DealWithCanBeFoundStatus CanBeFoundStatus=0` → `taskmgr RemoveReceivingTask cancel current receiving task`
→ 刚创建、还在 `kWaitReceive` 的任务立刻 `state 8, kCancelled`。原生日志顺序固定：

```
10:13:14,549 task_id 61509 set state 2, kWaitReceive
10:13:14,552 HandleSwitchDeviceDiscoveryStatus control_center_status=0 setting_page_status=0
10:13:14,552 RemoveReceivingTask cancel current receiving task
10:13:14,552 task_id 61509 set state 8, kCancelled
```

**触发路径**：Web/UI 侧只要「刷新互传页」或「发送成功后刷新」就会调到它。旧实现 `RefreshDiscoveryAsync`
在 status=0 时发空载荷，等于每次刷新都把本机摘出附近设备并把进行中的任务取消。

**落点**：`XpmInterconnectCaller.RefreshDiscoveryAsync` 改为显式 `{controlCenterStatus:true, settingPageStatus:true}`；
`TransfersViewModel.RefreshAsync(refreshDiscovery:false)` 用于发送成功后与有进行中任务时——
这两处都不再切换发现状态。反向验证（不经 switch 直接 `createSendTask`）任务 1 秒内 `2 → 3 → 5 → 12 kDone`。

## 5. C# 落点

| 文件 | 职责 |
| --- | --- |
| `Protocol/DeviceIdCodec.cs` | deviceId 规范化 / `IsNativeHex` / `AreEquivalent` |
| `Client/FileTransferCodec.cs` | `DecodeStatus`、`DecodeProgress`、`DecodeArrival`、`DecodeHotspot`、`ComposeHotspotPending`、`ComposeHotspotFailure`、`BuildSendPayload`、`BuildRespondPayload` |
| `Client/TransferFailureText.cs` | 原生失败码 → 中文文案；叠加「已发字节 == 总字节」判据区分收尾失败（§4.8） |
| `Client/InterconnectModels.cs` | `FileTransferStatus`（新增 `Count/Transfers` + `EffectiveStatus`/`IsBusyFor`）、`FileTransferItem`、`TransferArrival`、`TransferFile`、`HotspotTransferEvent`；`TransferProgress` 增 `FileCount/FileName/FileType/ThumbnailData/Message/TitleText` |
| `Client/InterconnectClient.cs` | 发送前置校验 → deviceId 规范化 → `IsBusyFor` 忙判定 → `BeginSend/RecordSendPreparation` → 发请求 → 成功才 `RecordSendAccepted`；`GetFileTransferStatusAsync` 走 `DecodeStatus`；`RespondToTransferAsync(operationId, accept, deviceId)` 走 `BuildRespondPayload`；`TryRefreshFileTransferDiscoveryAsync` 容忍 `-32601` |
| `Mock/MockInterconnectServer.cs` | 对齐原生：`count/transfers` 状态表、空列表/非法 deviceId/未知设备/`accept` 字段/`operationId not found`/`All transfers cancelled`、事件字段补齐、`fileType` 白名单推断 |
| `MiHome.Desktop/ViewModels/TransfersViewModel.cs` | `SyncFromStatus` 把 `transfers[]` 并入列表；事件按 `DecodeProgress/DecodeArrival/DecodeHotspot` 解码后分派；接受/拒绝/取消都检查回执 `Accepted`；刷新区分"原生不支持刷新设备发现" |
| `MiHome.Desktop/Views/TransfersPage.xaml` | 列表项 = 方向 + 文件名/文件数 + 状态；第二行进度条 + 体积 + deviceId；失败原因单独一行（`HasError` 控制可见） |
| `MiHome.Desktop/Services/NativeHostFirewall.cs` | 原生宿主 exe 的入站放行检查（`HNetCfg.FwPolicy2` 只读）+ 提权放行（`netsh`，固定规则名） |
| `MiHome.Desktop/Services/InterconnectSession.cs` | 连接后 `RefreshInboundFirewall()`；未放行落一条带命令的警告日志 |
| `MiHome.Desktop/ViewModels/InterconnectSettingsViewModel.cs` | 「接收文件」状态行 + 「放行接收（需要管理员）」命令（见 §4.9） |

### 5.1 与 JS 业务规则的对应

| JS（`InterconnectService.ts`） | C# |
| --- | --- |
| `Bpr(filePaths)`：所有路径必须是普通文件，否则总大小 `undefined`；总和 ≤0 也 `undefined` | `InterconnectClient.SumFileSize` 返回 `long?`（任一不存在/读不了/总和非正 → null） |
| 忙判定：顶层状态不在可接受集合 → `FILE_TRANSFER_DEVICE_BUSY` | `FileTransferStatus.IsBusyFor`（真实形状按设备过滤，旧形状回落顶层 `Status`） |
| 归一化：`operationId ← operationId\|taskId`；`send` 缺 `deviceId` 回填；同设备缺 `totalSize` 回填；`taskId` 存 `nativeTaskId` | `DecodeProgress`（taskId 作候选）+ `TransferProgressNormalizer.Normalize`（未改动） |
| 热点事件用 `role`，`role:"send" && success:false` 额外合成 failed 进度 | `DecodeHotspot` + `ComposeHotspotFailure` |
| 渲染层收到 `TRANSFER_HOTSPOT_CONFIRM_REQUIRED`（`role:"send"` 且有 op/deviceId）时 upsert 一条 `running`/0% | `ComposeHotspotPending` |
| `respondToTransfer` 直接透传调用方 payload | 保留原始 `JsonObject` 重载；新增强类型重载固定发 `accept` |

`TransferProgressNormalizer` 本身**不需要改**：它的输入仍是"未归一化的 `TransferProgress`"，
解码器只负责把原生形状变成该输入。

## 6. 与契约文档的差异（已在 03 文档校正）

| 项 | 03 文档原写法 | 实测 |
| --- | --- | --- |
| `getFileTransferStatus` | `{running, status, progress}` | `{count, transfers[]}`（旧形状作为兼容保留在模型里） |
| `transferProgress` 字段 | 8 个 | 额外有 `fileCount/fileName/fileType/thumbnailData`（状态表里还有 `message`） |
| `respondToTransfer` | `{operationId, accepted}` | 只认 `accept` |
| `getFeatureSettings` | 13 个布尔/字符串 | 只有 5 项（`crossDeviceClipboardEnabled`、`downloadPath`、`fileTransferSaveDirectory`、`sharedDesktopAutoHideControls`、`userExperienceProgramEnabled`） |
| `refreshFileTransferDiscovery` / `sendFileListConfirmed` | 契约里有 | 原生未实现（`-32601`） |
| `openFileTransfer` | 打开互传 UI | `MiDropUI not available`（HyperConnect 没有该 UI） |

## 7. 已知缺口

- **成功传输路径未端到端验证**：本机 `listDevices = 0`（未登录同账号设备），只能验证
  "设备不存在 → failed + 状态表回读"，无法验证真实发送进度、接收确认、`transferArrived`、
  `fileTransferSaveDirectory` 落盘。
  （2026-11-07 补：手机 → 小米平板 的真实发送跑通了 0% → 100% 的全过程，但收尾阶段失败，
  见 §4.8；**"completed" 这一条终态仍未实测**。）
- `MiDropUI not available`：`openFileTransfer` 在本产品里不可用，互传页不提供"打开原生互传面板"入口。
- 缩略图：`thumbnailData` 只透传，不渲染（原生实测为空串）。
- 保存目录：原生 `fileTransferSaveDirectory` / `downloadPath` 默认都是 `C:\Users\<用户>\Downloads`；
  设置页目前只读展示（`getFeatureSettings` 只回 5 项，写入需要 `setFeatureSetting`，未在阶段四接入 UI）。
- 无 binary-channel：文件字节不经过 JSON-RPC；若将来要做"拖拽进应用再从内存发送"，
  得先把文件落到磁盘再传路径（原生只接受路径）。
- 方法未实现是**正常状态**，不是错误：`TryRefreshFileTransferDiscoveryAsync` 返回 null 表示
  "原生宿主不支持"，UI 提示而不是报错。
- **接收依赖入站放行**：宿主 exe 没有防火墙规则时，接收会被静默丢弃（§4.9）。2026-11-12 起只跑系统安装版，
  官方安装器一般已放行；换版本目录 / 自定义路径时仍要重新放行。这条不能靠代码自动
  修（加规则需要管理员），所以只做了「检测 + 一键提权放行」，跨机器 / 换版本都要重新检查。

## 8. 验证

```powershell
# 只跑与文件互传 / 互联相关的用例（不跑全量）
$env:DOTNET_ROLL_FORWARD='LatestMajor'
dotnet test tests/MiHome.Tests -c Release --filter "FullyQualifiedName~FileTransfer|FullyQualifiedName~Interconnect|FullyQualifiedName~NativeHost"

dotnet build src/MiHome.Interconnect/MiHome.Interconnect.csproj -c Release
dotnet build src/MiHome.Desktop/MiHome.Desktop.csproj -c Release -p:Platform=x64
```

`tests/MiHome.Tests/FileTransferCodecTests.cs`（34 个用例）覆盖：

- `DeviceIdCodec`：`10001 → 00010001`、大写/`0x` 前缀、超长与非 hex 原样透传、null、`AreEquivalent`。
- `DecodeStatus`：真实 `{count,transfers}`、空形状、旧 `{running,status,progress}`、按设备过滤忙判定、非对象返回 null。
- `DecodeProgress`：真实失败事件、`taskId` 回退为 `operationId`、`message → error`、方向/状态缺省、
  与 `TransferProgressNormalizer` 串起来（回填 `totalSize`、映射 `taskId`）。
- `DecodeArrival`：`files` 数组 / 单对象 / 字符串、缺 `operationId` 忽略、`taskId` 回退、`fileCount` 缺省。
- `DecodeHotspot` + `ComposeHotspotPending/ComposeHotspotFailure`：`role` 判定、`receive`/成功不合成。
- `BuildRespondPayload`：只发 `accept`、空 `operationId` 抛 `INVALID_PARAMS`；`BuildSendPayload`：deviceId 规范化。
- 客户端真实链路（`InMemoryTransport`）：请求里的 deviceId 被规范化、真实形状同设备忙、
  强类型 respond 发 `accept`、`TryRefresh` 容忍 `-32601`。
- Mock 对齐：真实形状状态、未知设备失败 + 事件、空列表、`respond` 的 `accept` 要求。

`tests/MiHome.Tests/TransferFailureTextTests.cs`（11 个用例）覆盖失败文案：`LYRA_CHANNEL_RELEASE`
在「未发完 / 已发完」两种字节数下的两套文案、无原因兜底、未知码原样透传、未知 `LYRA_*` 归类、
`Device not found` / `FILE_TRANSFER_DEVICE_BUSY` 翻译、midrop `402` / `404` 与未收录纯数字码（§4.10）。
