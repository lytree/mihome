# 14 · 小米云服务（2.0.4.577）：云相册 / 云笔记 / 查找设备 反编译结论与实现方案

> 对象：`C:\Program Files\MI\HyperConnect\2.0.4.577`（`package.json` version `2.0.4-577.production`）。
> 日期：2026-11-13。本文只做反编译核对与方案确认，**未改任何代码**。
> **2026-11-13 补充**：运行期抓包证据见 [15-micloud-capture-2.0.4.577.md](15-micloud-capture-2.0.4.577.md)
> （上游 HTTP、relocation 主机表、E2EE 状态、83 条 IPC 运行期注册面）。
> 产物：`_re/HyperConnect/2.0.4.577/01-asar/`（`app.asar` 94,348,195 B → **8,018 文件 / 130.86 MB**，`.gitignore` 已排除 `_re/`）。
> 与 [13-album-notes-find-device.md](13-album-notes-find-device.md) 的关系：13 是 **2.0.3.566** 基线；本版三项能力**已作为独立产品面存在**，结论以本文为准。

---

## 0. 结论先行

1. **三项在 2.0.4.577 里是「小米云服务」侧栏**：云相册（照片 / 相册 / 视频 / 最近删除 / 上传 / 移动复制 / 下载 / 同步）、云笔记（列表 / 文件夹 / 编辑 / 图片附件 / 历史 / 同步 / Markdown 导出）、查找设备（`https://i.mi.com/find` WebView），另有传输列表与待办（`micloud:todo`）。
2. **实现形态是「React 渲染层 + 主进程 JS + 95 条 `micloud:*` IPC + `@mi/micloud-e2ee-*`」**（E2EE 为纯 JS，AES 加解密），**不经过 HyperConnect 原生 RPC**。查找设备是 WebView + `micloud:find:jsb` 桥（cookie 注入与 find-device key 加解密）。
3. **互联 RPC 面完全没变**：native-interconnect 仍是 `1.2.0-34`（buildDate 2026-10-21），`MiSmartShareDLL.dll` 仍是 76 条 `interconnect.*`，`ringDevice` / `stopRing` 仍是 **0 命中**，`openNativePanel findDevice` 仍是 `not implemented yet` 桩。
4. **对现有 MiHome 的结论：不需要改代码**。三项属 AGENTS §1 之外的**第三条产品线（小米云服务）**；即便要接，也受「无 WebView」硬约束与 E2EE 证据缺口限制。

## 1. 版本与产物核对

| 项 | 2.0.4.577 实测 | 与 2.0.3.566 对比 |
| --- | --- | --- |
| app.asar | 94,348,195 B → 8,018 文件 / 130.86 MB | 文件数相同（8,018），体积 +0.04 MB 级 |
| 主进程 bundle | `dist-electron/main.js` 7,170,972 B | — |
| preload 面 | 13 个文件，新增 `webview-note-preload.cjs`、`note-markdown-export-worker.js`、`webview-meeting( Popup )-preload.cjs`、`xiaoaiSubscriptionPreload.cjs` | 2.0.3.566 文档记录 5 个 preload，无 note / meeting |
| 原生包版本 | `native-interconnect/win32/manifest.json`：`1.2.0-34`、`windowsVersion 1.2.0.34`、commit `ba379a5`、buildDate `2026-10-21` | 版本号相同 |
| `MiSmartShareDLL.dll` | 5,739,608 B，SHA-256 `73DFADD4F9074DB5EF47B6FB22768662FC1FD771DAC0AD49D2B0559D5B324209` | 同尺寸；旧版哈希 `2CB0E036…9F6F79`（应为重签名/时间戳差异） |
| `interconnect.*` 字符串 | **76 条**（ASCII 全量统计） | 与 2.0.3.566 的 76 条一致 |
| `ringDevice` / `stopRing` | ASCII / UTF-16 **均 0 命中** | 结论不变 |
| `cloudService` | 3 处，仍是 `cloudService has been removed` | 结论不变 |
| `openNativePanel findDevice` | `[InterconnectAdapter] <<< openNativePanel findDevice not implemented yet` | 原生侧仍未实现 |

> 说明：本版**没有**对 `MiSmartShareDLL.dll` 重新做 IDA 全量反编译（版本号与字符串面未变）；上表只做哈希与字符串核对。
> `dist-electron/main.js` 内 `interconnect.*` 字符串 163 处（含事件与日志），属 JS 侧契约引用，量级与旧版同源。

## 2. 云服务能力面（95 条 `micloud:*` IPC）

| 域 | 条数 | 关键通道 |
| --- | ---: | --- |
| access | 4 | `getState` / `refreshState` / `acceptPrivacyPolicy` / `onStateChanged` |
| e2ee | 5 | `getDeviceInfo` / `getUserTrustDevices` / `sendCaptcha` / `verifyCaptcha` / `verifyScreenLock` |
| find | 4 | `prepare` / `jsb` / `onOfflineFindAuthRequested` / `offlineFindAuthComplete` |
| gallery | 22 | `listPhotos` / `listDeletedPhotos` / `getMediaDetail` / `getVideoPlayInfo` / `uploadMedias` / `downloadMedias` / `deleteMedias` / `recoveryMedias` / `purgeMedias` / `moveMedias` / `copyMedias` / `addAlbum` / `updateAlbum` / `deleteAlbum` / `gallerySync` / `getGallerySyncStatus` / `onMediaChanged` / `onSyncStatusChanged` … |
| note | 26 | `listNotes` / `listDeleted` / `getNote` / `createNote` / `updateNote` / `deleteNote` / `hardDeleteNote` / `restoreNote` / `listFolders` / `createFolder` / `renameFolder` / `deleteFolder` / `moveNoteToFolder` / `uploadImage` / `uploadAttachment` / `pickImageFile` / `resolveMediaSrc` / `exportImageForDrag` / `sync` / `syncDeleted` / `getSyncStatus` / `onNotesChanged` / `onFoldersChanged` … |
| todo | 7 | `list` / `create` / `update` / `remove` / `sync` / `onTodosChanged` / `getSyncStatus` |
| common / debug | 8 | `authorizeFilePaths` / `openBrowser` / `getServiceToken` / `getUserDataPath` / `setOffline` … |

UI 侧证据（`dist/assets/zh-CN-*.js`）：

- `HEADER_CLOUD_GALLERY: "云相册"`、`SIDEBAR_CLOUD_GALLERY / SIDEBAR_PHOTOS / SIDEBAR_ALBUMS / SIDEBAR_VIDEOS / SIDEBAR_RECENTLY_DELETED`、`UPLOAD_MODAL_TITLE: "上传到相册"`、`MOVE_TO_DONE_TOAST: "已移动到“{album_name}”相册"`。
- `HEADER_CLOUD_NOTE: "云笔记"`、`NOTE_TOOLBAR_HISTORY / DELETE / MORE`、`NOTE_DELETE_CONFIRM_MESSAGE: "已经登录云服务的设备上的笔记也将被删除…"`、`NOTE_UNSUPPORTED_FORMAT`、`NOTE_IMAGE_COUNT_LIMIT`。
- `UNAUTH_FIND_TITLE: "查找设备"`、`UNAUTH_FIND_DESC: "查看小米设备位置，还可以让设备响铃"`、`FIND_LOAD_ERROR: "查找设备页面加载失败"`、`FIND_OFFLINE_TITLE: "当前网络不可用"`。
- `WELCOME_MODAL_TITLE: "小米云服务"`、`WELCOME_MODAL_DESC: "您可通过本应用实现同步您的相册、笔记等内容到云端"`。

补充：

- 查找设备页就是 `https://i.mi.com/find`（`main.js` 内 `xan="https://i.mi.com/find"`、`persist:find`、cookie 域 `.i.mi.com`），preload 暴露 `nativeBridge.callMethod` → `micloud:find:jsb`，能力位含 `decryptWithAppKey` / `decryptWithFindDeviceKey` / `injectCookies` / `showFindDeviceAuthPage`。
- `webview-note-preload.cjs`（appId `note`）主要被 **MeetingPortal** 使用（`webview:note:response`、`note_audio`、会议队列），与 `MicloudNoteToolProvider`（engine-extensions-micloud-note）并列；`note-markdown-export-worker.js` 负责本地 Markdown 导出。
- E2EE 依赖在 `node_modules/@mi/micloud-e2ee-{base,node,types}`，全部是 **JS**（node 版 32 KB），关键词统计：`encrypt` 49 / `decrypt` 44 / `aes` 18 / `crypto` 24，无 `nacl` / `x25519` / `hkdf` 字样。

## 3. 实现方案（三选一）

### 方案 A：不实现（推荐，符合 AGENTS.md）

云相册 / 云笔记 / 查找设备是**小米云服务**（i.mi.com）在 HC 里的第三个产品面，不服务「两台设备互联」或「米家设备控制」。
按 AGENTS §1 处理：不建项目、不加导航入口，只在「明确不做」清单追加一行原因。现有互联 4 项与设备控制不受影响。

### 方案 B：原生 C# 重写（无 WebView，需单独立项）

若确定要做，必须按下面四层补齐证据，缺一层都不能开工：

| 层 | 需要什么 | 当前证据 |
| --- | --- | --- |
| 账号与令牌 | 小米账号 OAuth、`serviceToken` / `ssecurity`、`micloud:debug:getServiceToken` 的换取方式 | 仓库有 `MiOAuth` / `MiCrypto`，但无 micloud 服务令牌链 |
| E2EE | 设备信任链（`getDeviceInfo` / `getUserTrustDevices`）、验证码与锁屏验证、密钥派生与 AES 报文格式 | 只有 32 KB JS 模块 + 5 条 IPC 名，**无算法说明与黄金向量** |
| 相册 | 照片 / 相册 / 删除 / 上传下载 / 同步游标 / 缩略图与视频播放信息 | 只有 22 条 IPC 名，无 HTTP 端点与回包 |
| 笔记 | 笔记 / 文件夹 CRUD、图片与附件上传、历史版本、冲突合并、Markdown 导出 | 只有 26 条 IPC 名，无数据结构与同步协议 |
| 查找设备 | i.mi.com/find 的 API、JSB 的 app key / find-device key 加解密、离线查找授权 | 只有 preload 能力位与 WebView URL |

建议阶段：①抓 `micloud:*` IPC 与上游 HTTP（含 E2EE 报文）→ ②逆向 `micloud-e2ee-base` 32 KB 模块 → ③先做只读（列表 / 详情）→ ④再做写操作（上传 / 编辑 / 删除）→ ⑤最后做查找设备定位与响铃。
在 ①完成前，不得凭 IPC 名硬编码任何端点或字段。

### 方案 C：内嵌 i.mi.com WebView 复用

与 AGENTS「无 WebView、不内嵌浏览器、不走 JS 桥」直接冲突，**不做**。

## 4. 对现有代码与文档的影响

- `src/`、`tests/` **零改动**；`MiHome.Interconnect` 的 31 个宿主方法、16 个 `-32601` 基线与本文核对一致，无需调整。
- [13-album-notes-find-device.md](13-album-notes-find-device.md) 的 2.0.3.566 结论被本版修订：三项在 2.0.4.577 已存在，但实现形态是云服务 + WebView，不是 HC RPC。
- 若确认「不做」，按 AGENTS §2 在 [05-feature-map.md](05-feature-map.md) §5.6 与 `AGENTS.md` §1 追加一行原因（本轮未改，待确认）。

## 5. 复现命令

```powershell
# 解包（asar CLI）
asar extract "C:\Program Files\MI\HyperConnect\2.0.4.577\resources\app.asar" `
  "f:\Code\Dotnet\MiHome\_re\HyperConnect\2.0.4.577\01-asar"

# 云服务 IPC 面（应为 95 条）
$t=[IO.File]::ReadAllText("...\dist-electron\main.js")
[regex]::Matches($t,'micloud:[a-zA-Z0-9:_\-]+') | ForEach-Object Value | Sort-Object -Unique

# 原生 DLL 字符串核对（ASCII + UTF-16）
$b=[IO.File]::ReadAllBytes("C:\Program Files\MI\HyperConnect\2.0.4.577\resources\native-interconnect\win32\MiSmartShareDLL.dll")
([Text.Encoding]::Latin1.GetString($b) + [Text.Encoding]::Unicode.GetString($b)) -match 'ringDevice|stopRing|cloudService'
```
