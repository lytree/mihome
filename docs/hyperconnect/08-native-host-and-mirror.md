# 原生宿主接入与画面投屏（阶段二 / 阶段三落地说明）

本文件记录阶段二、阶段三的落地方式：

- **阶段二（接真实小米互联服务）**：C# 侧扮演 Electron 主进程，作为 **JSON-RPC 服务端**，
  拉起并驱动本机 `MiPcContinuity.exe`（原生互联宿主），完成握手、反向调用 `interconnect.*`、转发事件。
- **阶段三（投屏画面）**：妙享桌面画面由原生 `MiScreenShare.exe` 独立窗口渲染（`libmirror.dll` 只有
  C++ 修饰名导出），因此采用 **HWND 宿主嵌入**：轮询找到该窗口 → `SetParent` 挂到 WinUI3 内容岛 →
  按 XAML 区域换算物理像素定位；失败或关闭时回退到原生独立窗口。

## 1. 为什么是"服务端"而不是"客户端"

逆向结论（见 [07-comm-channels.md](07-comm-channels.md) §7.8）：Electron 主进程才是 RPC **服务端**
（`ServerName = miclaw-desktop`，协议 `1.0.0`，默认客户端 `continuity-runtime`，
保留 id `xiaoai-host`），`MiPcContinuity.exe` 是**客户端**：它连上管道、实现 `interconnect.*` 方法、
主动推送 `interconnect.*` 事件。

所以重写后的链路是：

```
WinUI3 (MiHome.HyperConnect)
   └─ InterconnectClient ──► NativeInterconnectHost（IInterconnectChannel）
                                 ├─ JsonRpcServerHost + NamedPipeAcceptor  \\.\pipe\miclaw-interconnect-<md5(用户名)>
                                 └─ NativeHostLauncher: MiPcContinuity.exe --socket \\.\pipe\<pipe>
                                        ▲  握手 system.handshake(clientName=continuity-runtime)
                                        │  反向调用 interconnect.*（服务端 → 客户端）
                                        └  推送 interconnect.* 事件（客户端 → 服务端）
```

与 Mock 走的是**同一条协议路径**（`InMemoryTransport` 换掉命名管道），业务代码与 UI 不需要分支。

## 2. 原生宿主定位（`NativeHostLocator`）

三级回落（第一级来自本项目，后两级移植自逆向的 `windows/registryLauncher.ts`），全部输入可注入以便跨平台单测：

| 顺序 | 来源 | 说明 |
| --- | --- | --- |
| 1 | `configured` | 设置里的 `nativeHostPath`：支持 exe、安装目录、`native-interconnect` 目录、版本目录 |
| 2 | `registry:app-paths` | `HKLM\Software\Microsoft\Windows\CurrentVersion\App Paths\MiPcContinuity.exe` 默认值 |
| 3 | `scan` | `%ProgramFiles%\MI`、`%ProgramFiles(x86)%\MI`、`%ProgramW6432%\MI`、`%LOCALAPPDATA%\MI`、`%LOCALAPPDATA%\Programs%\MI` |

> **2026-11-12 起不再有 `bundled` 一级**：原随包目录（产物 `native-interconnect\win32\` 与仓库
> `runtime/native-interconnect/win32/`）整段移除，`MiHome.Desktop.csproj` 不再复制，只使用**系统安装**的
> HyperConnect。`MiScreenShare.exe` 仍在宿主同目录，`MirrorExecutablePath` 照旧可用。
> 原因见 [runtime/README.md](../../runtime/README.md)：194 MB 第三方二进制不该进产物，且随包副本会与系统安装版
> 抢 `MiPcContinuity.exe` 的全局单实例。

- 版本目录按 `Version` 排序取**最高版本**；宿主相对路径 `resources\native-interconnect\win32\MiPcContinuity.exe`
  （实测 win32 下没有 `runtime` 子目录）。
- 读注册表用 `advapi32` 的 `RegOpenKeyExW` / `RegQueryValueExW` / `RegCloseKey` P/Invoke，
  **不引入 `Microsoft.Win32.Registry` 包**（`MiHome.Interconnect` 保持 net10.0 零第三方依赖、Linux 可构建），
  非 Windows 直接返回 null。
- `NativeHostLocation.MirrorExecutablePath` 给出同目录的 `MiScreenShare.exe`。

本机探针实测（`MiPcContinuity.exe --socket \\.\pipe\...` + `MICLAW_INTERCONNECT_sock` / `MICLAW_INTERCONNECT_NATIVE_HOST`）：

| 调用 | 返回 |
| --- | --- |
| `getPlatformStatus` | `hostVersion = 1.0.0.100`，`platform = win32` |
| `getAccountStatus` | `loggedIn = true`，`userId = 2218394416` |
| `listDevices` | `0` 台（未在同账号下发现设备） |
| `getSharedDesktopStatus` | `closed` |
| `getFeatureSettings` / `getNetworkStatus` | 正常返回 |

冷启动握手约 1–3 秒（`HandshakeTimeoutMs` 默认 20 秒）。

## 3. C# 侧的服务端职责（`NativeInterconnectHost`）

- 起 `JsonRpcServerHost`（默认 `NamedPipeAcceptor`，可注入 `IRpcAcceptor` 用于单测）。
- 拉起宿主：`Args = ["--socket", @"\\.\pipe\<pipe>"]`，环境变量 `MICLAW_INTERCONNECT_sock`（同时兼容大写 `_SOCK`）、`MICLAW_INTERCONNECT_NATIVE_HOST`；
  stdout/stderr 通过 `Log` 回调透传；崩溃重启策略沿用 `NativeHostLauncher`（1/2/5/10/30 秒退避）。
- 等待握手：200 ms 轮询直到出现已握手会话（优先 `continuity-runtime`）；超时抛
  `InterconnectException(NATIVE_HOST_NOT_READY)`。
- **反向调用**：`CallAsync(method, params)` → `JsonRpcServerHost.CallAsync(method, params, clientId)`；
  无会话时直接抛 `NATIVE_HOST_NOT_READY`。
- **链路心跳**：握手成功后 `InterconnectSession` 起 `InterconnectHeartbeat`，每 15 s 调一次
  `interconnect.ping`（单次 5 s 超时），连续 3 次失败判 `Lost`（`链路无响应，需要重新连接`），
  成功即回到 `Healthy`。设置页「设备互联」显示这一行；心跳失败也会写 `[WRN]` 日志。
  用途是把「对端崩溃 / 被单实例挤掉 / 网络模块挂了」从一堆零散 RPC timeout 收敛成一个明确状态。
- **事件转发**：`JsonRpcServerHost.OnEvent("*")` → `Notification` 事件 → `InterconnectClient` → `InterconnectSession.EventReceived` → 页面。
- **服务端方法**（原生宿主反向调用主进程时用）：`Hello`（`{protocolVersion, hostVersion, platform:"win32", capabilities}`）、
  `Ping`（回显 `clientTs` + 本机 `ts`）、`Login` / `Logout`（`{accepted:true, message}`）。
- `EmitAsync(topic, payload)` 可主动向原生宿主推送事件（对齐逆向的 `server.emit`）。
- 释放：默认结束自己拉起的子进程（`KeepNativeHostRunning = false`）；`StopNativeHost(reason)` 供"重启原生宿主"用。

### 3.1 单实例占用：为什么不能和官方客户端同时连

实测 2.0.3.566：`MiPcContinuity.exe` 是**进程级全局单实例**，只要系统里已有一条在跑，
新拉起的那个约 70 ms 就 `exit 0` 静默退出（换成别的 `--socket` 名字也一样）。
官方 `hyperConnect.exe` 运行时必然自带一条宿主，而且它自己就是同名管道的 JSON-RPC 服务端，
因此 MiHome 与官方客户端的互联能力**互斥**。

`NativeHostGuard` 把这个坑显式化，避免表现成"拉起成功 → 20 秒后说没握手"：

| 场景 | 行为 |
| --- | --- |
| 官方客户端在跑（`hyperConnect.exe` 进程） | 拉起前直接 `NATIVE_HOST_BUSY`，文案让用户退出官方客户端 |
| 上一会话残留的同目录宿主 | 先等 3 s 让它自然退出，仍存活才报 `NATIVE_HOST_BUSY` |
| 已拉起但秒退（exit 0） | 握手与进程退出赛跑，退出即失败并附冲突原因 |
| 槽位空着 | 正常握手（实测冷启动约 275 ms） |

> **2026-11-12 修正**：`NativeHostGuard` 原先还用「宿主路径含 `\HyperConnect\`」兜底识别官方那条。
> 不再随包后，我们要用的宿主本来就在那个路径下，这条规则会把系统安装版误判成「客户端占用」而永远连不上；
> 现在只认 `hyperConnect.exe` 进程，其余 `MiPcContinuity.exe` 一律按单实例被占处理（文案带上 pid 与路径）。

另外 `InterconnectSession.InitializeAsync` 用信号量串行化：并发初始化会各拉起一条宿主，
互相把对方挤出单实例槽位，日志上表现为连续多条"已拉起原生宿主"却全部握手超时。

## 4. 投屏画面嵌入（`MirrorWindowHost` + `WindowInterop`）

| 组件 | 职责 |
| --- | --- |
| `MirrorWindowSelector` | 纯函数选择策略：跳过隐藏 / 零尺寸 / 其它进程 / 已排除句柄；标题命中（妙享/投屏/镜像/screen/mirror/cast）优先，其次面积最大 |
| `WindowInterop` | `EnumWindows` 枚举 `MiScreenShare` 进程窗口；`FindContentHost` 找 `DesktopChildSiteBridge`/`ContentIsland` 子窗口；`Attach` 保存原始快照后改 `WS_CHILD`（清 `WS_POPUP/WS_CAPTION/WS_THICKFRAME/WS_SYSMENU/...`）并 `SetParent`；`Detach` 还原父窗口、样式与位置 |
| `MirrorWindowHost` | `DispatcherQueueTimer`（1 s）轮询 → 找到窗口即嵌入 → `Layout()` 按 `TransformToVisual(null)` + `RasterizationScale` 换算物理像素并 `SetWindowPos`；页面卸载 `Stop()` 还原 |

回退与限制：

- 勾掉"嵌入到本窗口"（`embedMirrorWindow=false`）时只 `Detach`，保留 `MiScreenShare.exe` 自身的独立窗口。
- **airspace 限制**：嵌入的原生窗口永远盖住该区域内的 XAML（内容岛的低层绘制），
  因此 `MirrorHostArea` 区域内不放交互控件，占位提示文案只在未嵌入时可见；开关与按钮都放在区域外。
- 嵌入失败（找不到内容岛、子窗口更具限制）→ `MirrorHostState.Failed` + 文案提示，下一次 tick 自动重试。
- 宿主退回顶层窗口时用 `GetClientOffset` 补偿客户区偏移（正常走内容岛时不加偏移）。
- 键盘/鼠标共享仍由原生宿主接管，嵌入只影响"画在哪"。

## 5. 配置项

`%LOCALAPPDATA%\MiHome.HyperConnect\settings.json` 新增：

| 键 | 默认 | 含义 |
| --- | --- | --- |
| `nativeHostPath` | 空 | 可选：显式指定宿主 exe / 安装目录（空则自动探测） |
| `embedMirrorWindow` | `true` | 投屏画面是否嵌入本窗口（false = 用原生独立窗口） |

设置页新增两张卡片：**原生宿主**（显示命中路径与来源、`探测 MiPcContinuity.exe`、`重新连接`）与
**投屏画面**（`嵌入到本窗口` 开关）；屏幕协同页右上角也有同一个开关，中间 `*` 区域即投屏宿主区。

## 6. 验证

```powershell
# 相关用例（不进全量）：原生宿主定位 / 反向调用 / 事件转发 / 窗口选择
dotnet test tests/MiHome.Tests --filter "FullyQualifiedName~NativeHostTests|FullyQualifiedName~Interconnect"

dotnet build MiHome.sln -c Release
dotnet build src/MiHome.Desktop/MiHome.Desktop.csproj -c Release
```

用例覆盖：定位器的显式配置（exe / 安装目录 / `native-interconnect` 目录）与 App Paths、
标准目录扫描（多版本取最高）、未找到返回 null、`MirrorExecutablePath`；
真实链路（`NativeInterconnectHost` + `InMemoryTransport` 模拟原生客户端）的类型化客户端反向调用、
服务端 `Hello`/`Ping`、事件双向转发、握手前调用与握手超时的错误码；
投屏窗口选择的标题优先 / 面积兜底 / 过滤隐藏与非法句柄 / 进程名带 `.exe`。
