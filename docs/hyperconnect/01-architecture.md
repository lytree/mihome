# 1. 总体架构


> **路径提示（2026-11-04）**：文中 `_re/HyperConnect/...` 已重建到 `_re/HyperConnect/2.0.3.566/`（**8,650 文件 / 1,056.32 MB**，含 2026-11-04 从安装目录补入的 `MiSmartShareDLL.dll` 与 `04-decompiled/MiSmartShareDLL.c`；见 [README](README.md) 与 [00-re-index.md](00-re-index.md) §0.4.1）；`02-js` 本批次未重建，相关行已注明。

## 1.1 技术栈

| 层 | 实现 | 证据 |
| --- | --- | --- |
| 容器 | Electron（Chromium + Node 22+） | `resources/app.asar`、`*.pak`、`ffmpeg.dll`、`LICENSE.electron.txt` |
| 主进程 | TypeScript → esbuild 单文件 bundle（`dist-electron/main.js`，7.1 MB） | `_re/HyperConnect/2.0.3.566/01-asar/dist-electron/main.js`（直接可读；旧批次 `02-js/src-main/_modules.json` 记录的 1665 个模块本批次**未重建**，待验证） |
| 预加载 | `preload.cjs`（62 KB，`contextBridge`）、`preload-passport-jsb.cjs`、`webview-aiSearch-preload.cjs`、`webview-knowledge-preload.cjs`、`findDevicePreload.cjs` | 同目录 |
| 渲染层 | React 18 单 chunk（`dist/assets/index-*.js`，实测 `index-BlMd8QfA.js` 6.1 MB）+ Tailwind 类名进入 IPC 提取噪声 | `_re/HyperConnect/2.0.3.566/01-asar/dist/index.html`（4.3 KB） |
| 原生扩展 | N-API 插件：`platform-native-addon.node`、`datastorage-addon.node`、`file-transfer-permission-addon.node` | 安装目录 `app.asar.unpacked/dist-electron/native/`（本批次只解包 `app.asar`，未复制 unpacked，待验证） |
| 原生互联 | `micontinuity_sdk.dll`、`micont_rtm.dll`、`micont_service.exe`、`MiPcContinuity.exe`、`MiScreenShare.exe`、`MiDropTransfer.dll`、`libmirror.dll`、FFmpeg/OpenSSL/SDL2 等 | `resources/native-interconnect/win32/` |

## 1.2 进程与组件

```
hyperConnect.exe (Electron main, quickLock.js -> main.js)
├── BrowserWindow: 主窗口 (React SPA, dist/index.html)
│   └── preload.cjs  ── contextBridge ──> window.<api>（64 条 interconnect IPC 通道）
├── 辅助窗口：accountLoginWindow / superXiaoAiWindow / fileInfoWindow /
│             fileTransferSend / meetingWindow / screenshot-overlay /
│             adaptiveNotification / tray
├── Miclaw Agent 运行时（packages/engine*）：会话编排、工具、技能、MCP、记忆
├── InterconnectService（packages/interconnect）
│   └── JSON-RPC（命名管道）──> MiSmartShareDLL.dll 内的 continuity_rpc_host（C++ 侧服务端）
└── NativeHostLauncher ── spawn ──> MiPcContinuity.exe / micont_service.exe
                                    └── micont_rtm.dll（互联运行时）
                                        ├── micontinuity_sdk.dll（编解码/发现/传输）
                                        ├── MiDropTransfer.dll（文件互传）
                                        ├── libmirror.dll + avcodec（投屏）
                                        └── PPCS_API.dll（对端 P2P 连接）
```

要点：

1. **Electron 不直接跑协议**。它通过 `InterconnectService` 把 UI 意图转成
   `interconnect.*` RPC 调用，由原生宿主（`continuity-runtime`）执行；原生侧反过来用
   `interconnect.*` 事件（`deviceListChanged`、`transferProgress`…）推状态。
2. **双向 RPC**：同一管道既是客户端也是服务端。原生宿主也会调用主进程的方法
   （`interconnect.login`、`interconnect.logout`），主进程注册 handler 后回
   `{accepted:true, message}`，再由 UI 弹登录框（见 `InterconnectService.registerHandlers`）。
3. **多宿主适配**：`SdkAddonBridge`（dlopen `hyperconnect_addon.node`）、
   `SdkWorkerThreadBridge`（`interconnect-worker.js` 线程内加载）、`JsonRpcServer`（命名管道）
   三种实现同一接口（`call/emit/onEvent/handle/hasConnection`），按平台/版本选择。
   Windows 生产版走**命名管道**这条路（addon 文件在 `resources/libs` 中并不存在）。
4. **谁在管道另一端**：`\\.\pipe\miclaw-interconnect-*` 的宿主是 `MiSmartShareDLL.dll` 里的
   `continuity_rpc_host`（`rpc_host.cpp` + `EventBus.cpp` + 10 个 Adapter）；
   `micont_rtm` / `micontinuity_sdk` 是更底层的会话与编解码，不直接接这个管道（B 级，见
   [02-native-binaries.md](02-native-binaries.md) §2.1、[03-interconnect-rpc.md](03-interconnect-rpc.md) §3.10）。

> 全部进程间/跨端通道（含 MiService SSO 管道、单实例 argv TCP、URL 深链、本机 HTTP）见
> [07-comm-channels.md](07-comm-channels.md)；反编译资料与覆盖度见 [00-re-index.md](00-re-index.md)。

## 1.3 主进程模块划分（还原出的包路径）

| 包 | 模块数 | 职责 |
| --- | ---: | --- |
| `packages/base` | 64 | 日志、IPC 编解码（`FrameCodec`/`JsonRpcServer`）、HTTP、SQLite、平台差异 |
| `packages/service` | 90 | 会话编排、文件记录、通知、反馈、云沙箱、商业化、隐私撤回 |
| `packages/infra`(+`infra-dal`) | 87 | 存储层、迁移、锁、消息总线 |
| `packages/engine` | 596 | Agent 内核：查询引擎、工具调度、上下文、记忆 |
| `packages/engine-extensions-*` | 536 | A2A、memory、cloud-fusion、tools、file-artifacts、skills、mcp、find-device、oauth… |
| `packages/agent-engine-service` | 179 | Agent 服务化外壳（运行、沙箱、恢复） |
| `packages/interconnect` | 30 | **设备互联**（本次重写对象） |
| `packages/interconnect-contract` | 10 | 互联 RPC 方法/事件/错误/协议常量（重写的契约来源） |
| `packages/telemetry` | 32 | OpenTelemetry（trace/metrics/logs） |
| `packages/a2a-gateway`(+`a2a-notification`) | 36 | 设备间 P2P/A2A 通道与通知 |
| `packages/shared-types` | 9 | 共享类型 |

## 1.4 启动链路（互联部分）

1. `quickLock.js` 先处理快速锁屏窗口与启动诊断（`startup-performance.jsonl`）。
2. `main.js` 建立 `InterconnectService`（`new JsonRpcServer({ socketPath: defaultEndpoint("miclaw-interconnect"), serverName:"miclaw-desktop", protocolVersion:"1.0.0" })`）。
3. `NativeHostLauncher` 检查 `binaryPath` 是否存在，`spawn` 原生宿主（cwd＝二进制目录，
   env 透传 `MICLAW_INTERCONNECT_SOCK` / `MICLAW_INTERCONNECT_NATIVE_HOST`）。
4. 原生宿主以 `system.handshake` 上线（`clientName:"continuity-runtime"`），握手成功后主进程才能 `call`。
5. 主进程 `listDevices()` → 原生返回设备数组 → `DeviceHistoryStore` 合并历史（去重、选择态、能力位）。
6. 渲染层通过 `interconnect:*` IPC 拿到同一份状态；事件（`transferProgress` 等）由主进程转发。
