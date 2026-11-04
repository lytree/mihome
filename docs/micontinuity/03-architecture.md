# 3. 技术架构：WinUI 3 + XAML / MVVM

> **2026-11-04 口径更新**：`SmartShareSession` 等电脑管家后端已整栈移除，本文相关引用为**历史记录**。

UI 当前继续使用 XAML：完全沿用 `MiHome.Desktop` 互联分区已验证的
「XAML 只做布局 + 逻辑全在 ViewModel + 静态组合根」模式
（见 [../hyperconnect/06-winui3-rewrite.md](../hyperconnect/06-winui3-rewrite.md) §2），
按 [01-features.md](01-features.md) 的 11 页扩展。

> **基线变更（2026-11-02）**：原独立的 `MiHome.HyperConnect` 应用已并入 `MiHome.Desktop`
> （设备控制 + 设备互联单一应用，见 [../desktop-merge/README.md](../desktop-merge/README.md)）。
> 本文中「新建 `MiHome.Continuity` / 原地扩展 `MiHome.HyperConnect`」的取舍属设计期记录，
> 若后续实施应改为「在 `MiHome.Desktop` 互联分区上扩展」。
（Reactor / 声明式方案已评估并搁置，理由见 [README.md](README.md) 结论速览 §3。）

## 3.1 分层与项目结构

```
src/MiHome.Interconnect            net10.0，零第三方依赖（只 BCL），进 MiHome.sln —— 协议层
├─ Protocol/…                      （已有）HC 契约 / DeviceIdCodec / 管道端点
├─ Rpc/…  Transport/…              （已有）帧编解码 / JSON-RPC 服务端/客户端 / 命名管道 / InMemory
├─ Client/…                        （已有）InterconnectModels / InterconnectClient / FileTransferCodec
├─ Hosting/…                       （已有）进度归一化 / 设备历史 / 宿主拉起与定位 / 投屏窗口选择
├─ SmartShare/                     ★新增：PC 后端（M1 已完成）
│  ├─ Thrift/TBinaryCodec.cs           最小 Thrift 编解码（message/string/i32…，4 MiB 上限、递归 64）
│  ├─ Thrift/ThriftTransport.cs        命名管道/内存流传输 + 连接池（4 条，连接内串行、退避）
│  ├─ SmartShareContract.cs            管道名、方法名、31 条事件前缀、错误码、宽松成功判定
│  ├─ SmartShareRpcClient.cs           InvokeJson("Invoke", jsonrpc) 正向调用 + 直通模式 + 超时/重试
│  ├─ SmartShareCallbackServer.cs      双回调管道（无 token / callbackToken 校验）+ 16 实例
│  ├─ SmartShareBackend.cs             会话门面：探活→注册回调（3 次重试）→ Online/Degraded/Offline
│  ├─ UiServiceLauncher.cs             UiService.LaunchHosts（实测 oneway，以管道出现为成功判据）
│  └─ Mock/MockSmartShareHost.cs       进程内宿主替身（单测/M2 双后端 Mock 端到端）
├─ Gateway/                        ★新增：统一门面
│  ├─ ICapabilityBackend.cs            后端契约 + BackendState
│  ├─ ContinuityGateway.cs             统一 continuity.* API、能力路由、双后端聚合
│  ├─ CapabilityRegistry.cs            统一方法 → 后端映射表（生成自两份方法字典）
│  ├─ EventNormalizer.cs               事件名归一化 + 同名合并 + 100ms 合帧
│  ├─ UnifiedDevice.cs                 统一设备模型（01-features §1.2）
│  └─ HostOrchestrator.cs              双宿主并行探测/拉起/健康监控（找不到宿主时保持未连接，不回退 Mock）
└─ Mock/…                          （扩展）MockSmartShareHost + 双后端聚合 Mock（**仅单元测试**）

src/MiHome.Continuity              net8.0-windows10.0.19041.0，WinUI 3，不进 sln —— UI 层
├─ App.xaml(.cs) / MainWindow.xaml(.cs)   入口 + NavigationView（11 页）+ 底部状态栏
├─ Mvvm/                            从 MiHome.HyperConnect 原样迁入（ObservableObject /
│                                   RelayCommand / AsyncRelayCommand / 布尔转换器）
├─ Services/
│  ├─ SettingsService.cs            %LOCALAPPDATA%\MiHome.Continuity\settings.json
│  ├─ ContinuitySession.cs          ★InterconnectSession 升级版：Gateway 单例、
│  │                                设备快照流、事件→通知分发、双后端状态
│  ├─ WindowInterop.cs / MirrorWindowHost.cs   原样迁入（投屏 HWND 嵌入）
│  ├─ NotificationService.cs        迁入 + 扩展（耳机/通话/Miracast 验证码场景）
│  └─ AppServices.cs                静态组合根（InitializeAsync 拉起 HostOrchestrator）
├─ ViewModels/                      11 个页面 VM + 共享子 VM（DeviceItemViewModel、
│                                   TransferItemViewModel、RecentAppViewModel…）
└─ Views/                           11 个 XAML 页面（布局 + 绑定，无逻辑）

tests/MiHome.Tests                 新增 SmartShareTests / GatewayTests（进 sln，跨平台可跑）
src/MiHome.Cli                     continuity 命令组（§2.9）
```

### 为什么新建 `MiHome.Continuity` 而不是继续改 `MiHome.HyperConnect`

| 选项 | 结论 |
| --- | --- |
| A. 新建 `MiHome.Continuity`，迁入 HyperConnect 的 Mvvm/Services/Views 骨架 | **推荐**：产品范围已从「4 页互联」扩到「11 页双后端」，新项目名与范围对齐；HyperConnect 项目保留至 P1 结束后归档删除，期间可对照运行 |
| B. 原地扩展 `MiHome.HyperConnect` | 备选：少一次搬运，但项目名与能力不符，且 11 页后 MainWindow/导航需大改，渐进收益低 |

两案共同约束：**csproj 构建要点原样保留**——`WindowsPackageType=None` +
`WindowsAppSDKSelfContained=true` + 显式 `Platform=x64` / `win-x64`；`MainWindow` 不写
`Width/Height`（XAML 编译器静默失败问题）；不进 `MiHome.sln`（Ubuntu CI），CI 单独作业构建。

## 3.2 依赖方向（一条单向链）

```
MiHome.Continuity ──► MiHome.Interconnect ──► (BCL only)
MiHome.Cli        ──► MiHome.Interconnect
tests             ──► MiHome.Interconnect（Mock/InMemory，跨平台）
```

- UI **不直接**引用 HC/PC 的任何类型：只消费 `ContinuityGateway`、`UnifiedDevice`、
  归一化事件与 `InterconnectException`（错误码表）。
- `MiHome.Interconnect` 保持零第三方依赖（SmartShare 的 Thrift 是**自研最小编解码**，
  不是 Apache.Thrift 包），Linux CI 可继续构建与测试。

## 3.3 状态与会话：`ContinuitySession`

现有 `InterconnectSession`（单后端）升级为双后端聚合会话，仍是 UI 的**唯一状态源**：

```csharp
public sealed class ContinuitySession : IAsyncDisposable
{
    // 状态快照（UI 绑定，ObservableCollection / INPC）
    public BackendHealth HcHealth { get; }        // Online/Offline/Degraded + 宿主路径 + 探测来源
    public BackendHealth PcHealth { get; }
    public ObservableCollection<DeviceItemViewModel> Devices { get; }
    public ObservableCollection<TransferItemViewModel> Transfers { get; }
    public DesktopState Desktop { get; }           // 状态机：closed→opening→open→active…
    public AccountState Account { get; }
    // 运行期没有 Mock 状态位：Mock 仅供单元测试（不暴露 IsMock）

    // 能力入口（ViewModel 只调这些）
    public ContinuityGateway Gateway { get; }
}
```

规则（沿用已验证语义并扩展）：

1. **事件 → 状态的映射全部在 Session**：`continuity.device.listChanged` → 合并刷新 Devices；
   `continuity.transfer.progress` → 经 `TransferProgressNormalizer`（代次、taskId 映射、
   热点合成，全部保留）→ 更新 Transfers；UI 不订阅原始事件。
2. **双后端状态独立上报**：底部状态栏同时显示 HC / PC 两条通道灯（不再有 Mock 指示；Mock 仅单元测试）。
3. **线程模型**：Gateway 回调在线程池，Session 统一经 `DispatcherQueue` 切主线程再改集合
  （沿用现有 Services 模式）。
4. **高频进度节流**：`transfer.progress` 在 Gateway 已 100ms 合帧，VM 侧不再节流；
   进度条绑定 `TransferItemViewModel.Progress`（double, 0–1）。

## 3.4 ViewModel / View 约定（延续现有约定）

- XAML 只有布局与绑定；`x:Bind` 编译绑定 + `Mode=OneWay`，事件用 `Command`；
- 每页一个 VM，构造注入 `ContinuitySession`（经 `AppServices` 静态组合根获取，不引 DI 容器）；
- 异步命令用 `AsyncRelayCommand`（防重入），结果落 `StatusText / LastError` 属性而非弹窗；
- **能力灰显规则**：`DeviceItemViewModel.IsCapabilityVisible(cap)` =
  `device.Capabilities[cap] && session.IsBackendOnline(device, cap)`——PC 独有能力在无 PC
  后端时整页折叠，设备卡片上对应按钮灰显并提示「需要小米电脑管家」；
- 11 个页面里 4 个（设备/互传/协同/设置）由现有页面扩展迁移，7 个新增
  （接续/剪贴板/网络/外设/媒体/远程文件/诊断拆页）按同一模板复制起步。

**未来切换 Reactor 的隔离保证**：所有业务状态与命令都在 Session/VM 层，Views 只是绑定壳；
若引入声明式框架，只替换 Views + 绑定声明，不动 Session/Gateway。

## 3.5 关键 UI 场景的技术承接

| 场景 | 承接方案 |
| --- | --- |
| 投屏画面（共享桌面/镜像） | 沿用 HWND 嵌入：`MirrorWindowSelector` + `WindowInterop` + `MirrorWindowHost`（1s 轮询 → SetParent → 物理像素定位）；`embedMirrorWindow=false` 时回退 `MiScreenShare.exe` 独立窗口（08 文档的 airspace 限制照旧） |
| Miracast 接收（PC 独有） | 模式选择/验证码/驱动更新三个对话框（XAML `ContentDialog`），画面同样走 HWND 宿主 |
| 扫码添加 | `ContentDialog` + 二维码渲染（`requestAddDeviceQr` 返回 `{kind:"text|image", value}`；text 用 ZXing 移植或复用仓库 `MiHome.Cli --qr-out` 的渲染路径）+ 五态时序（waiting→scanned→confirming→success/过期） |
| 剪贴板历史 | `relayBox.clipboardSync` 事件驱动列表；窗口置顶浮层（`XiaomiClipboard` 的 PC 子进程不依赖，纯本进程 UI） |
| 通话/耳机 | 小型状态卡片 + `ContentDialog`（接听/挂断/转接），来电事件到达时弹系统通知（`NotificationService` 扩展） |
| 拖放发送 | 现有互传页 `FileOpenPicker` + 窗口句柄绑定模式，加 `Grid` 拖放事件（`DataPackageView`） |
| 深浅色 | 沿用现有主题设置；基础控件走 WinUI 系统主题，无自绘需求 |

## 3.6 配置文件

`%LOCALAPPDATA%\MiHome.Continuity\settings.json`（在 HyperConnect 键基础上新增）：

| 键 | 含义 |
| --- | --- |
| ~~`useMockService` / `allowMockFallback`~~ | 已移除：不提供手动 Mock 开关，运行期不回退 Mock（Mock 仅供单元测试） |
| `backendPolicy` | `auto`（默认，能力路由）/ `hcOnly` / `pcOnly` |
| `enablePcBackend` | 是否探测并使用电脑管家宿主（默认 true） |
| `nativeHostPath` / `pcHostPath` | HC / PC 宿主路径覆盖（留空自动探测） |
| `embedMirrorWindow` / `notifyOnTransfer` / `notifyOnDeviceChange` / `rememberedDeviceId` | 保留 |
| `analyticsEnabled` | 遥测开关（默认 false，对应 `privacy.set_tracking` 双写点，默认不启用） |

设备历史沿用版本 2 文件（`devices.json`，20 台 / 4320h / uniDid 迁移语义不变）。

## 3.7 构建与 CI

```powershell
dotnet build MiHome.sln -c Release                                        # 协议层（跨平台）
dotnet build src/MiHome.Continuity/MiHome.Continuity.csproj -c Release -p:Platform=x64   # UI（Windows）
dotnet test tests/MiHome.Tests -c Release --filter "FullyQualifiedName~SmartShare|FullyQualifiedName~Gateway|FullyQualifiedName~FileTransfer|FullyQualifiedName~Interconnect|FullyQualifiedName~NativeHost"
```

CI：现有 `hyperconnect` Windows 作业改为/新增 `continuity` 作业构建 UI 项目；
Ubuntu 流水线只构建 sln（协议层），不受影响。
