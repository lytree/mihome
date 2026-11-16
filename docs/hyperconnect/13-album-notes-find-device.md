# 13 · 相册 / 笔记 / 查找设备 可行性与口径评估

> **2026-11-13 修订**：2.0.4.577 已反编译复核，三项在该版本中作为**小米云服务**存在（云相册 / 云笔记 / 查找设备），
> 结论、证据与实现方案以 [14-micloud-service-2.0.4.577.md](14-micloud-service-2.0.4.577.md) 为准；本文保留 2.0.3.566 基线。

> 范围：回答「相册、笔记、查找设备（三个场景）能不能做、归哪条产品线、缺什么证据」。
> 本文**只做文档评估**，不含任何代码改动，`src/` 与 `tests/` 未动。
> 依据：现有文档（[03](03-interconnect-rpc.md) / [04](04-ipc-surface.md) / [05](05-feature-map.md) / [10](10-comm-and-ui-spec.md) /
> [12](12-selfhost-feasibility.md)）、[generated/ipc-channels.md](generated/ipc-channels.md)（647 条 IPC，旧批次数据）、
> 以及仓库现值代码。`_re/HyperConnect/2.0.3.566/` 本机当前不存在，凡依赖反编译原文的结论一律转引上述文档并标注。

---

## 0. 结论先行

| 能力 | 上游证据 | 本项目现状 | 可交付性 | 建议 |
| --- | --- | --- | --- | --- |
| 相册 | HC 无相册产品：647 条 IPC 无 `album` / `gallery` / `photo` 命名空间，相近通道属于文件记录与 AI 图片 | `MiHome.Core` 云端点无相册接口 | **不可交付** | 不做；若要做只能定位为「米家设备相册 / 云存储」，需先补云端接口证据 |
| 笔记 | 无任何笔记通道或 RPC；`miclaw:noteScrollTo` 是滚动辅助、`webview-knowledge-preload.cjs` 是 miclaw 知识库 | 无存储、无同步实现 | **不可交付** | 不做 |
| 查找设备 · A 找回手机/平板 | 小米云 find-device 服务；HC 的 `ringDevice` / `stopRing` 原生字符串 0 命中、运行期 `-32601` | 只保留一个未使用的事件常量 `interconnect.ringStatusChanged` | **不可交付** | 待补云端证据后再立项 |
| 查找设备 · B 米家设备响铃 | MIoT action 通用通道可用（`/miotspec/action`、miIO `action`） | 通道与路由齐备，但**没有任何设备 spec 含响铃 action 的证据** | **有条件可做** | 先用真实设备 spec 实测 `siid`/`aiid`，再定入口与能力过滤 |
| 查找设备 · C 互联设备定位 | 只有 `capabilities.ring` 能力位与 `ringStatusChanged` 事件；无 RPC | 能力位仅展示为「原生未实现」 | **不可交付** | 不做 |

一句话：**相册与笔记不属于 AGENTS §1 的两条产品线；查找设备只有「米家设备响铃」勉强落在设备控制侧，但缺设备 spec 证据，其余两个场景上游没有可调用契约。**

## 1. 判定口径

按 [AGENTS.md](../../AGENTS.md) §1：能力必须服务于「两台设备互联」或「米家设备控制」（含必需支撑层与桌面体验），
否则不实现，只在「明确不做」清单里留一行原因。逐项套用：

- 相册 / 笔记是**独立的小米云业务域**（既不是米家设备控制，也不是 HC 互联 4 项之一），仓库里也没有对应凭据、端点或数据模型。
- 查找设备要先明确是「找手机 / 平板」「找米家设备」还是「找互联设备」——三者归属不同，证据也完全不同。

## 2. 相册

### 2.1 上游 HyperConnect 侧

- 647 条 IPC 的 139 个命名空间里**没有** `album` / `gallery` / `photo`（[generated/ipc-channels.md](generated/ipc-channels.md) 命名空间表）。
- 名字相近但语义不同的通道：
  - `fileRecords:downloadCloudFile` / `fileRecords:syncCloudFiles` / `fileRecords:updateCloudStatus` —— **文件互传记录**的云端状态，不是相册（[generated/ipc-channels.md](generated/ipc-channels.md)）。
  - `xiaoai:imageDownload` / `imagePoll` / `imageSaveToUserPath`、`shell:saveImage`、`dialog:compressImageDataUrl` —— 小爱 / 对话框里的图片落盘，不是相册。
  - `system-thumbnail`、`screenshot-overlay` —— 系统缩略图与截图浮层。
- 互联 4 项（小米互传、妙享桌面、设备互联、跨设备剪贴板）也没有「相册」入口；照片只能通过小米互传按文件发送。

### 2.2 本项目侧

- `MiHome.Core` 的米家云端点只有家庭、设备、场景、耗材、MIoT 属性/动作、统计、消息与图标
  （[MijiaApiClient.cs](../../src/MiHome.Core/Cloud/MijiaApiClient.cs)），**没有相册列表 / 云存储 / 媒体下载接口**。
- `src/` 全量搜索 `相册 / album / gallery`：唯一命中是测试样例里的最近应用名 `com.miui.gallery`
  （[InterconnectDiagnosticsTests.cs](../../tests/MiHome.Tests/InterconnectDiagnosticsTests.cs#L28-L31)），不构成功能。

### 2.3 结论

不可交付。要落地只有两条路，都超出当前口径：

1. **米家设备相册**（摄像头云存储 / 事件图片）：需要米家云端媒体接口与存储凭据，仓库无任何证据，得先抓包验证。
2. **本机相册浏览**（读本地图片目录）：与两条产品线无关，属于新业务，不应顺手实现。

## 3. 笔记

### 3.1 上游 HyperConnect 侧

- 命名空间表里**没有** `notes` / `memo`；`miclaw:noteScrollTo` 是 miclaw UI 的滚动定位辅助，
  `WebviewRouter:note` 是 WebView 路由备注，均与笔记产品无关（[generated/ipc-channels.md](generated/ipc-channels.md)）。
- `webview-knowledge-preload.cjs`（[01-architecture.md](01-architecture.md#L12)）属于 miclaw Agent 平台的知识库 WebView，
  [06-winui3-rewrite.md](06-winui3-rewrite.md#L27) 已把 `packages/engine*` 整族标为「不做」。

### 3.2 本项目侧

- 无笔记模型、无本地存储、无云同步；`MiHome.Core` 云端点同样没有 notes 接口。
- 桌面端唯一的「Notes」字段是更新检查的发布说明（[UpdateService.cs](../../src/MiHome.Desktop/Services/UpdateService.cs)），与笔记无关。

### 3.3 结论

不可交付。小米笔记是独立云业务，接它等于新增一条产品线；本机笔记则与两条产品线都无关。
两者都需要先改 [AGENTS.md](../../AGENTS.md) §1 的范围定义。

## 4. 查找设备

### 4.1 场景 A：找回手机 / 平板

需要小米云 find-device 服务（账号态 + 定位/响铃/锁定指令 + 设备绑定关系）。仓库里**没有任何证据**：
`MiHome.Core` 的云端点不含 find-device，`MiHome.Interconnect` 也不访问云（上一轮已确认互联数据面纯本地）。

HC 侧只有半条链：

| 证据 | 内容 |
| --- | --- |
| JS 契约（A 级） | `ringDevice` / `stopRing` 在 command 方法表里（[03-interconnect-rpc.md](03-interconnect-rpc.md#L126)） |
| Electron IPC | `interconnect:ringDevice`、`interconnect:showRingConfirmDialog`、`interconnect:stopRing`（[generated/ipc-channels.md](generated/ipc-channels.md)）、[04-ipc-surface.md](04-ipc-surface.md#L27-L37) 的 42 个动作之一 |
| 事件 | `interconnect.ringStatusChanged`；本项目只定义了常量、没有任何调用方（[InterconnectContract.cs](../../src/MiHome.Interconnect/Protocol/InterconnectContract.cs#L192)） |
| 原生字符串 | `MiSmartShareDLL.dll` 与其余 14 个已抽取二进制里 `ringDevice` / `stopRing` **ASCII 与 UTF-16 双查 0 命中**（[00-re-index.md](00-re-index.md#L189)、[03-interconnect-rpc.md](03-interconnect-rpc.md#L389-L392)） |
| 运行期 | 2026-11-04 实测 `-32601 Method not found`；界面明确「不提供」（[05-feature-map.md](05-feature-map.md#L16)、[10-comm-and-ui-spec.md](10-comm-and-ui-spec.md#L170)） |

结论：走 HC 不可交付；走小米云 find-device 需单独立项补证据。

### 4.2 场景 B：米家设备响铃

这是三项里唯一**通道已存在**的：

- 云端动作：`POST /miotspec/action`（[MijiaApiClient.cs](../../src/MiHome.Core/Cloud/MijiaApiClient.cs)）→ `MiChannelRouter.RunActionAsync`
  （[MiChannelRouter.cs](../../src/MiHome.Core/Channels/MiChannelRouter.cs#L252-L262)）。
- 局域网动作：`MiioClient.RunActionAsync`（[MiioClient.cs](../../src/MiHome.Core/Local/MiioClient.cs#L256-L282)）。
- 能力发现：`MiotSpec` 可查 service / action（参考 [XiaoiSpeaker.FindAction](../../src/MiHome.Core/Devices/XiaoiSpeaker.cs#L46-L53)）。

缺口在**证据**而不是代码：

- `src/MiHome.Core/Data/` 全量搜索 `响铃|查找设备|find-device|"ring"`：**0 命中**，即当前内置的型号定制/模板数据里没有响铃 action。
- 需要先用真实设备（网关、传感器、音箱、扫地机等常见带「查找」能力的品类）拉取 MIoT-Spec，确认存在可直接调用的 action（`siid`/`aiid`/入参），
  再决定入口位置（设备详情页动作区 vs 独立「查找设备」页）与不支持时的文案。

结论：归类为**米家设备控制**是成立的，但属于「有条件可做」——先实测 spec，再按现有 action 通道实现，不得凭猜测硬编码 `siid/aiid`。

### 4.3 场景 C：互联设备定位

- 设备能力位里确有 `ring`（[05-feature-map.md](05-feature-map.md#L17) 能力位清单之一），本项目把它展示为「原生未实现」
  （[DeviceFeatureCatalog.cs](../../src/MiHome.Interconnect/Client/DeviceFeatureCatalog.cs)）。
- 但没有对应 RPC，也没有位置/在线历史以外的定位数据；`listDevices` 只给在线态与历史时间。
- 结论：不可交付，与 4.1 共用同一处缺口（HC 原生未实现响铃）。

## 5. 若要落地，各需要什么

| 能力 | 必需证据 / 前置条件 | 归属 |
| --- | --- | --- |
| 米家设备相册 | 米家云媒体/云存储接口的真实请求与回包（抓包）；存储配额与鉴权；隐私口径 | 需先扩产品线定义 |
| 笔记 | 小米笔记云接口或本机存储方案；同步冲突策略 | 需先扩产品线定义 |
| 查找设备 · A | 小米云 find-device 端点、鉴权链、设备绑定关系；或 HC 后续版本补上 `ringDevice` RPC | 互联或独立云通道 |
| 查找设备 · B | 真实 MIoT-Spec 中响铃 action 的 `siid`/`aiid`/入参；至少 2 个品类实测 | 米家设备控制 |
| 查找设备 · C | HC 原生实现 `interconnect.ringDevice` / `stopRing` | 设备互联 |

## 6. 文档口径待修正

评估中发现三处表述不一致（1、2 未改，仅记录；3 已在本次补入）：

1. [05-feature-map.md](05-feature-map.md#L16) 写「`ringDevice`/`stopRing` 不在宿主自报的 31 个方法里（16 个 `-32601` 之一）」，
   但 [InterconnectContract.cs](../../src/MiHome.Interconnect/Protocol/InterconnectContract.cs#L149-L157) 的 16 项 `HostUnimplementedBaseline`
   **不含** `ringDevice`（C# 根本没定义 `RingDevice` / `StopRing` 常量）。建议统一为：
   「JS 契约有、原生字符串双编码 0 命中、运行期 `-32601`、C# 不建模」。
2. [README.md](README.md#L53) 「设备账号/云服务继续复用现有 `MiHome.Core`」建议精确为
   「账号凭据与设备目录复用 `MiHome.Core`；互联数据面仅本地管道，不访问云」。
3. [README.md](README.md#L20-L38) 文档索引原先缺 `12-selfhost-feasibility.md` 与本文，已在本次补入两行。

## 7. 建议的后续动作（待确认）

- **维持现行口径（推荐）**：把「相册 / 笔记 / 找回手机」追加到 [AGENTS.md](../../AGENTS.md) §1「不属于两条产品线」表
  与 [05-feature-map.md](05-feature-map.md) §5.6，各一句话原因；「米家设备响铃」不进不做清单，但标注「待 spec 实测」。
- **只做米家设备响铃**：先抓 2 个品类的 MIoT-Spec，确认 action 后按 `MiChannelRouter.RunActionAsync` 落地，入口放设备详情页。
- **相册 / 笔记**：需要先改产品线定义，不在当前迭代内推进。

## 8. 复现命令

```bash
# 上游 IPC 面：有无相册 / 笔记 / 查找设备通道
grep -niE "album|gallery|photo|note|find|ring" docs/hyperconnect/generated/ipc-channels.md

# 本项目：相册 / 笔记 / 响铃是否已有实现
grep -rniE "相册|笔记|查找设备|album|gallery|ringDevice|stopRing" src/

# 内置设备数据：有无响铃 action
grep -rnE "响铃|查找设备|find-device|\"ring\"" src/MiHome.Core/Data/
```
