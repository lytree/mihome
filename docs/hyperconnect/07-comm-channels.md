# 7. 通讯通道总览

HyperConnect 里"通讯"不止一条线。这份文档把**所有进程间/跨端通道**收敛到一张表，
每条给出端点、帧格式、认证/重连策略和证据位置；协议细节按 [00-re-index.md](00-re-index.md)
§0.7 的 A/B/C 分级标注。

> 本文是**逆向侧的通道清单**；重写后实际在用的两条（② JSON-RPC / ③ 电脑管家 Thrift）以及
> 每条通道对应的界面控件、载荷字段与事件回写，见
> [10-comm-and-ui-spec.md](10-comm-and-ui-spec.md)。

```
                    ┌─────────────────────────────┐
   React 渲染层 ◄──►│ ① Electron IPC (647 通道)    │
                    │                             │
                    │   Electron 主进程            │
                    ├─────────────────────────────┤
   原生宿主     ◄──►│ ② JSON-RPC 命名管道          │◄──► ③ MiService SSO 管道
 (MiSmartShareDLL)  │   \\.\pipe\miclaw-interconnect
   第二实例     ───►│                             │◄──► ④ 单实例 argv TCP
                    │                             │◄──► ⑤ continuity / mitalk (A2A)
   本机 HTTP 客户端 ─►│ ⑥ 127.0.0.1 临时端口        │
   浏览器/通知中心  ─►│ ⑧ miclaw:// / hyperConnect://│
                    └─────────────────────────────┘
                               │ spawn
                               ▼
                    ⑦ 原生互联栈（micont_service → micont_rtm → micontinuity_sdk → 对端）
```

## 7.1 一览

| # | 通道 | 端点 | 方向 | 帧格式 | 证据 |
| --- | --- | --- | --- | --- | --- |
| ① | Electron IPC | `ipcMain` / `ipcRenderer`（无端口） | 双向 | 通道名 + 结构化参数 | `_re/HyperConnect/2.0.3.566/01-asar/dist-electron/preload.cjs`、`main.js` 的 `ipcMain.handle` 注册 |
| ② | 互联 JSON-RPC | `\\.\pipe\miclaw-interconnect-<md5(用户名)>` | 双向（主进程=服务端，原生宿主=客户端，同一连接上也反向调用） | `[u32 大端长度][UTF-8 JSON]`，上限 16 MiB | `_re/HyperConnect/2.0.3.566/01-asar/dist-electron/main.js` 内联 `defaultEndpoint`（旧批次 `02-js/src-main/packages/base/src/internal/ipc/*.js` 本批次未重建，待验证） |
| ③ | MiService 登录通知 | `\\.\pipe\B582BD8E-707D-4B6A-A7DF-15819DB2C13C`（**固定 GUID**） | 主进程 → MiService 服务 | 4 字节 0 头 + protobuf-lite（varint 字段） | 旧批次 `02-js/src-main/src/main/libs/xiaomi/miservice-pipe.js`（`02-js` 未重建，待验证） |
| ④ | 单实例 argv 转交 | `127.0.0.1:<临时端口>` | 第二实例 → 第一实例 | 首行 token + 每行一个 JSON 数组 | `main.js` 的 `windows-file-transfer-port.json` 相关函数 |
| ⑤ | continuity / mitalk（A2A） | 由原生 continuity（Lyra）与 MiTalk SDK 承载，端点未定位 | 双向 | JSON-RPC 方法 + 事件 | 旧批次 `02-js/src-main/packages/interconnect-contract/src/continuity.js`（未重建，待验证）；`04-decompiled/MiSmartShareDLL.c` 已复核 `continuity.event.*` 事件集与 `[ContinuityAdapter] continuity.init`（2026-11-04） |
| ⑥ | 本机 HTTP | `127.0.0.1:0`（启动时随机端口） | 外部 → 应用 | HTTP + JSON | 旧批次 `02-js/src-main/src/main/platform/internalApiServer.js`、`devDriverServer.js`（未重建，待验证） |
| ⑦ | 原生互联栈 | DLL 直连 + 私有协议（PPCS / Lyra / MiDrop） | 双向 | 私有 | `02-native-binaries.md`（B/C 级） |
| ⑧ | 自定义 URL scheme（深链） | `miclaw://…` / `hyperConnect://…`（系统级协议客户端注册） | 外部 → 应用（Windows 走 `second-instance` argv，macOS 走 `open-url`） | URL，`host` 决定路由、查询参数带数据 | `main.js` 的 `routeProtocolUrl`（`VLi`）、`legacyHyperConnectTransferUrl`（`kgr`）、super-xiaoai 协议解析（`jLi`） |

## 7.2 ① 渲染进程 ↔ 主进程（Electron IPC）

- 规模：旧批次 `07-data/ipc-channels-all.json`（**本批次未重建**，待验证）去重后 **647 条 / 139 个命名空间**，其中互联相关 64 条。
- 形状：`interconnect:<动作>`（无子路径），参数为对象；主进程侧统一用
  `ipcMain.handle(channel, handler)` 注册、渲染层用 `ipcRenderer.invoke` 调用。
- 事件方向另有 `interconnect:emitAccountChanged`、`interconnect:pcManagerConflictChanged`、
  `interconnect:transfer*` 等推送通道，由主进程 `webContents.send` 发到窗口。
- 细节与全量清单见 [04-ipc-surface.md](04-ipc-surface.md) 与
  [generated/ipc-channels.md](generated/ipc-channels.md)。

## 7.3 ② 主进程 ↔ 原生宿主（JSON-RPC over 命名管道）

互联契约的权威文档是 [03-interconnect-rpc.md](03-interconnect-rpc.md)，这里只补三条容易踩的事实：

1. **端点由代码拼出**：`defaultEndpoint(prefix = "miclaw-interconnect", scope?)`。
   Windows 返回 `"\\\\.\\pipe\\" + prefix + "-" + md5hex(用户名 | "用户名:scope")`，
   用户名为空时用 `"default"`；非 Windows 返回 `$XDG_RUNTIME_DIR/<prefix>[-scope].sock` 或
   `/tmp/<prefix>[-scope]-<uid>.sock`（**scope 在 uid 之前**）。
   `endpoint.js` 在还原出的源码树里是空壳，真身内联在 `main.js`（约 offset 58 121）。
2. **同一个连接上双向调用**：主进程注册 `interconnect.hello / ping / login / logout`
   供原生回调；原生注册其余 `interconnect.*` 供主进程调用。原生还会调用
   `interconnect.notifyAction`（通知按钮回传，`{id, source, action, buttonId, metadata}`），
   这个通道**不在 TS 契约的 `InterconnectMethods` 里**，只在 `MiSmartShareDLL.dll` 字符串和
   主进程的 `notifyActionPort` 里出现。
3. **原生侧实现位置**：`MiSmartShareDLL.dll` 的 Adapter 层
   （`QrCodeAdapter` / `AccountAdapter` / `DeviceAdapter` / `FileAdapter` / `ContinuityAdapter`），
   证据是该 DLL 的日志字符串与 `\\.\pipe\miclaw-interconnect-` 前缀（2026-11-04 已全量反编译，
   26 226 函数；函数级入口与键鼠 / 剪贴板映射见 [02-native-binaries.md](02-native-binaries.md) §2.4；
   `micont_rtm` / `micontinuity_sdk` 中零命中，见 [00-re-index.md](00-re-index.md) §0.3）。

## 7.4 ③ MiService 登录通知管道

用途：把"小米账号登录/登出"事件通知给 MiService（系统侧服务），不是业务数据通道。

| 项 | 值 |
| --- | --- |
| 端点 | `\\.\pipe\B582BD8E-707D-4B6A-A7DF-15819DB2C13C` |
| 认证 | 无（固定管道名，靠本机权限位） |
| 帧 | 4 字节全 0 前缀 + protobuf-lite 变长字段（varint，7 bit/字节） |
| 请求 | `login_req` = 字段 3 → `{ 1: appId(44), 2: 1 }`；`logout_req` = 字段 11 → 同结构 |
| 响应 | 字段 4 → `login_rsp{appId, result}`（`result == 0` 才算成功）；字段 12 → `logout_rsp{appId, result}` |
| 重连 | 连接失败/关闭后每 5 s 重试；连接成功把计数清零；`status` 只上报 0/1 变化 |
| 证据 | `src/main/libs/xiaomi/miservice-pipe.js`（A 级）；`appId` 常量 `RTe = 44` |

## 7.5 ④ 单实例 argv 转交（文件互传/截图唤起）

用途：用户把文件拖到已运行实例的图标、或第二实例带 `--sc` 启动时，把命令行参数交给第一实例。

| 项 | 值 |
| --- | --- |
| 端点 | 第一实例 `net.createServer().listen(0, "127.0.0.1")`，随机端口 |
| 端口发现 | 写 `%APPDATA%\<userData>\windows-file-transfer-port.json`（`{port, pid, token}`，`mode 384`），退出时删除 |
| 认证 | 首行必须是 token（32 字节随机 hex），不匹配立即 `destroy()` |
| 帧 | 第一行 token；之后每行一个 JSON 数组（argv） |
| 超时 | 客户端 3 s（`mtr = 3e3`），超时视为发送失败 |
| 证据 | `main.js` 的 `Zun/eln/JJ/Yun/Jun` 系列函数（A 级） |

## 7.6 ⑤ continuity / mitalk（设备间 A2A）

与 ② 的 `interconnect.*` 是**两条独立通道**，服务于 `packages/a2a-gateway` 的 Agent 之间消息与文件传输。

- 契约常量（`packages/interconnect-contract/src/continuity.js`）：
  `continuity.setMitalkId`（参数 `{ mitalkId: fullSuid }`）、`continuity.event.service_presence`。
- 原生字符串（`MiSmartShareDLL.dll`，B 级）给出完整事件集：
  `continuity.event.{channel_ready, channel_create_failed, initial_snapshot, service_presence,
  device_presence, message, file_received, receive_progress, receive_done, send_progress,
  send_done, send_task_done, transport_lost, transport_restored}` 与 `continuity.settings.changed`；
  初始化等待 `LyraReady`（`[ContinuityAdapter] continuity.init`）。
- 主进程侧由 `packages/a2a-gateway/src/transport/a2aTransport.js` 组合两条"腿"：
  `mitalk`（`resources/libs/miTalkSdk.min.js`）与 `continuity`；任一腿成功即算送达，
  两腿都失败才报错（`both legs failed; continuity=...; mitalk=...`）。
- 端点/帧格式**未定位**（C 级），本次 WinUI3 重写不覆盖此通道。

## 7.7 ⑥ 本机 HTTP 服务

| 服务 | 端点 | 认证 | 用途 | 证据 |
| --- | --- | --- | --- | --- |
| Internal API | `127.0.0.1:0`（随机端口，进程内 `l3i()` 返回 `http://127.0.0.1:<port>`） | — | 供计划任务/Agent 会话/商业化检查等本地调用 | `src/main/platform/internalApiServer.js` |
| DevDriver（仅开发构建） | `127.0.0.1:0`，端口 + token 写入 `%TMP%\rc-dev-driver.json`（`mode 384`） | token | 调试壳体：转发 inbound RPC、发送文件、订阅传输事件（内存环形缓冲 2000 条） | `src/main/platform/devDriverServer.js` |

两者都只监听回环地址，重启即换端口；路由/鉴权细节尚未逐个反查（C 级）。

## 7.8 ⑦ 原生互联栈内部

`micont_service.exe`（Windows 服务 "XiaoMi Continuity Service"）拉起 `micont_rtm.dll`；
后者依赖 `micontinuity_sdk.dll`（编解码/发现）、`MiDropTransfer.dll`（文件互传）、
`libmirror.dll` + FFmpeg（投屏）、`PPCS_API.dll` / Lyra（对端连接）、`MiSmartShareDLL.dll`（RPC 适配器层）。
这份关系是 B/C 级（字符串、导入表、目录同域），详见 [02-native-binaries.md](02-native-binaries.md)。

## 7.9 ⑧ 自定义 URL scheme（深链）

注册与分发（A 级，`main.js`）：

- 启动时（`win32` / `darwin`）遍历 `supportedDeepLinkSchemes`（`Nur = new Set([lMe, uMe])`，
  即 `miclaw`、`hyperConnect`）执行 `setAsDefaultProtocolClient`；注册失败只告警
  （"Action Center deep link may not work"），dev 模式会把 `process.argv[1]` 与 flavor 参数带进注册命令。
- 入站：macOS 走 `app.on("open-url")` → `routeProtocolUrl(url)`；
  Windows 走 `second-instance` → 在 argv 里按 `<scheme>://` 前缀找 URL
  （`normalizedDeepLinkSchemes` 是小写集合，`yVt` 只做 `startsWith`）→ `routeProtocolUrl(url)`。
  启动早期的 URL 进 `openUrlCollector` / `pendingSecondInstance` 队列，`whenReady` 后补投。
- 过滤：先 `URL` 解析，`protocol` 去掉冒号小写后必须属于 scheme 白名单，
  否则**静默丢弃**（不报错、不提示）；未识别的 `hostname` 也在末尾 `return`。

路由表（同一个 `routeProtocolUrl`（由 `VLi` 工厂返回）的各分支；分支间的分工从工厂参数名就能看出：
`requestLegacyHyperConnectTransfer` / `handleSuperXiaoAiProtocolIntent` /
`handleNativeNotificationAction` / `openSessionFromNotification` / `enqueuePendingTransferUrl`）：

| URL | 行为 |
| --- | --- |
| `miclaw://transfer?filePaths=<JSON>` | `filePaths` 必须是**字符串数组**（JSON 解析失败或元素非 string 直接拒）；条数上限 `JDe = 50`，超出只告警并截断；逐条 `fs.stat` 校验本地存在 + 路径去重；全部无效则回退为"原样 URL 入队"，有效则触发互传 |
| `hyperConnect://transfer?filePaths=…` | 旧版兼容分支（`kgr`，`legacyHyperConnectTransferUrl.ts`）：值可以是 JSON 数组，也可以是一整串（解析失败当单路径，`bgr`）；命中后交给 `requestLegacyHyperConnectTransfer` |
| `miclaw://super-xiaoai?…` | `jLi`：`action` 只认 `open` / `close`（缺省 `open`）；`close` 必须带合法 `launcherSessionId` 否则丢弃；`open` 可带 `route` / `sessionId` / `messageId` / `targetDeviceId` / `targetDeviceName`。等价 CLI 形式 `--miclaw-launch=super-xiaoai` / `--miclaw-window=super-xiaoai` + `--miclaw-route=…` 等（`xKt`） |
| `miclaw://focus-window` | 唤醒并聚焦主窗口（`restore` + `show`；`MICLAW_NO_FOCUS_ON_SHOW=1` 时改 `showInactive`） |
| `miclaw://notification-action?routeKey=&intent=` | 原生通知按钮回传；`routeKey` 缺失直接返回，`intent` 只认 `copy-only`，其余按 `primary` |
| `miclaw://session/<uuid>` | 兜底分支：`pathname` 必须匹配 UUID v4 正则（`KLi`），否则拒；随后向渲染层 `webContents.send("notification:action", {action:"open-session", sessionId})` |
| `miclaw:service-open?manifest=…` | macOS 文件转交服务（`DNe`）：`manifest` 指向一个 JSON，含待转交文件清单；Windows 上不命中 |

要点：

- 深链是**单向入站**通道：应用不通过 URL scheme 回调外部进程，状态回传仍走 ② / ①。
- ⑧ 与 ④ 的区别是"谁发起"：④ 是同版本第二实例把 argv 交给第一实例（本机 TCP + token）；
  ⑧ 是操作系统按协议注册把 URL 交给应用（Windows 也表现为 `second-instance`，
  但参数是 URL 而非 `--miclaw-file-transfer` 文件列表，两者在 `second-instance` 处理里先分流）。
- 沙箱/权限：URL 只能带路径，不能直接带文件内容；`fs.stat` 失败即视为无效，
  所以"从聊天软件拖动文件"这类场景实际依赖文件仍在原路径可读。

## 7.10 降级与一致性规则

| 场景 | 行为 |
| --- | --- |
| 原生宿主二进制不存在 | 主进程仍启动 JSON-RPC 服务端；`call` 直接报 `NATIVE_HOST_NOT_FOUND`（[nativeHostLauncher.ts] 只告警不 spawn） |
| 原生宿主未握手 | 任何请求回 `-32600 Handshake required`；握手超时＝`timeoutMs`（互联取 `COMMAND_MS = 30 s`） |
| 客户端 ID 重名 | 旧会话被踢；若旧会话已握手且是保留 ID（`continuity-runtime` / `xiaoai-host`）→ `-32600 Reserved client ID in use` 并断开 |
| 协议版本不一致 | 只打 warn，不拒绝 |
| 无 MiService 管道 | 账号态记在本地，连接恢复后补发一次；不影响登录与设备控制 |
| 调试/演示 | `interconnect:emitFileTransferMock` 需显式开启，否则回 `INVALID_PARAMS`（"file transfer mock is disabled"） |
| 深链未注册或被降权 | `setAsDefaultProtocolClient` 返回 false 只写日志，不阻断启动；此时通知中心点击不会回到应用 |
| 深链内容非法 | 静默丢弃（scheme 不在白名单 / host 未知 / JSON 坏 / 文件不存在），只在日志留 `routeProtocolUrl` 相关 warn |

## 7.11 未验证清单

- continuity / mitalk 的端点、握手与帧格式（只有方法名与事件名）。
- 原生栈的 HTTP 路由与鉴权（只确认监听回环随机端口）。
- `MiScreenShare.exe` 与 `PPCS_API.dll` 的私有协议（无定向反编译产出）。
- 端口文件 `windows-file-transfer-port.json` 在多用户/多实例下的并发语义。
- Windows 通知中心/热键实际触发的 argv 形态（代码只按 `<scheme>://` 前缀匹配，未做运行期抓取）。
- `miclaw:service-open` 的 manifest 字段结构（macOS 专用，Windows 侧不可验证）。
