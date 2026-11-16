# 13. 云相册 / 云笔记逆向分析（HyperConnect 2.0.4.577）

> 目标程序：`C:\Program Files\MI\HyperConnect\2.0.4.577`（小米互联服务 2.0.4.577）
> 分析日期：2026-11-16
> 方法：`@electron/asar` 解包 + 主进程/预加载/渲染层静态检索；原生二进制字符串比对
> 产物：`_re/HyperConnect-2.0.4.577/app-asar/`（`_re/` 已被 `.gitignore` 忽略，不入库）

## 1. 结论

1. **「相册」「笔记」不是设备互联能力**，而是内置的**小米云服务（micloud）桌面端**：
   渲染层是 React 页面，主进程 `MiCloudSystem` 直连 `galleryapi / noteapi / fileapi .micloud.xiaomi.net`，
   本地用 SQLite 做镜像与增量同步，内容经 E2EE 加密。
2. **完全不经过 HyperConnect 原生栈**：不经过 `MiPcContinuity.exe`、`MiSmartShareDLL.dll`、
   `micont_*`、Lyra 通道或 `\\.\pipe\miclaw-interconnect-*`。手机与 PC 之间通过**小米云**中转，
   不是局域网直连、不是互传（MiDrop）通道。
3. 与设备互联（互传 / 妙享桌面 / 设备互联 / 跨设备剪贴板）是**两条独立技术栈**，
   只在同一个 Electron 进程和同一个侧边栏里共存。
4. 按 [AGENTS.md](../../AGENTS.md) §1，该能力属于「米家设备云 API 之外的新增业务域 / 云服务」，
   **不属于两条产品线，本项目不实现**；本文只做逆向记录。

## 2. 取证范围与方法

### 2.1 解包

```powershell
npx --yes @electron/asar extract `
  "C:\Program Files\MI\HyperConnect\2.0.4.577\resources\app.asar" `
  "E:\github\MiHome\_re\HyperConnect-2.0.4.577\app-asar"
```

解包后关键文件：

| 文件 | 作用 |
| --- | --- |
| `dist-electron/main.js`（7.1 MB，单行压缩） | 主进程全部业务：`MiCloudSystem`、相册/笔记引擎、IPC 注册 |
| `dist-electron/preload.cjs` | 主窗口 `contextBridge`，暴露 `window.electron.micloud.*` |
| `dist/assets/index-*.js`（6.1 MB） | React 渲染层：侧边栏、相册网格、笔记列表/编辑器 |
| `dist-electron/note-markdown-export-worker.js` | 笔记 Markdown/ZIP 导出的 `worker_threads` 实现 |
| `dist-electron/webview-note-preload.cjs` | 另一套 `appId=note` 的 webview 桥（未参与云笔记主界面） |

> 230 万字节以上的行内偏移（下文 `@xxxxx`）是解包后 `main.js` 的**字节偏移**，用于复核；
> 升级版本后偏移会变化，检索关键字优先。

### 2.2 证据分级

| 级别 | 含义 | 本文用法 |
| --- | --- | --- |
| A | 代码/字符串直接命中（可给出路径、偏移、方法名） | 默认，未标注即为 A |
| B | 由调用链与命名推断，未逐字段验证 | 标「推断」 |
| C | 未验证（例如具体服务端返回形状） | 标「待验证」 |

## 3. 总体架构与调用链

```
React 渲染层（dist/assets/index-*.js）
  ├─ 侧边栏「云服务」：相册 / 笔记 / 查找设备
  ├─ 路由：MDe = { micloudGallery: "/gallery/photos", micloudNote: "/note/all" }
  └─ window.electron.micloud.*（preload.cjs）
        │  ipcRenderer.invoke("micloud:gallery:*" / "micloud:note:*" / "micloud:transfer:*")
        ▼
Electron 主进程 MiCloudSystem（main.js @≈6,270,000）
  ├─ GalleryEngine   Frn（@≈6,187,000）  照片 DAO / 相册 / 缩略图 / 上传 / 下载
  ├─ NoteEngine      Bin（@≈6,242,000）  笔记 DAO / 文件夹 / 脏队列 / 拉取 / 推送 / 附件
  ├─ TodoEngine      Jin               与笔记同构的待办（附带）
  ├─ E2EE            @mi/micloud-e2ee-node + 本地 app key 表
  ├─ Access          隐私协议 / E2EE 授权 / 配额状态机
  └─ PushRouter      MiPush 主题 micloud.gallery.sync / micloud.note.sync / micloud.todo.sync
        │
        ▼
HTTPS（encryptedServiceFetch + serviceToken Cookie + X-E2EE 头）
  ├─ https://galleryapi.micloud.xiaomi.net
  ├─ https://noteapi.micloud.xiaomi.net
  ├─ https://fileapi.micloud.xiaomi.net
  ├─ https://statusapi.micloud.xiaomi.net
  └─ https://i.mi.com（SSO 票据刷新）
```

### 3.1 渲染层入口

- 侧边栏项：`testId="main-menu-cloud-photo"`（标签 key `mainSidebarCloudPhoto`＝「相册」）、
  `testId="main-menu-cloud-note"`（`mainSidebarCloudNote`＝「笔记」）。
- 路由表：`micloudGallery:"/gallery/photos"`、`micloudNote:"/note/all"`；云服务子路由前缀为
  `/gallery`、`/note`、`/todo`。
- 两页均为 **React 原生页面**；`webview` 只用于「查找设备」（`https://i.mi.com/find`，独立分区
  `persist:find` + Cookie 注入）。

### 3.2 preload 暴露面（节选）

```js
// dist-electron/preload.cjs
micloud: {
  access:  { getState, refreshState, acceptPrivacyPolicy },
  gallery: { addAlbum, deleteAlbum, updateAlbum, moveMedias, copyMedias,
             deleteMedias, purgeMedias, recoveryMedias, getMediaDetail,
             getVideoPlayInfo, gallerySync, galleryDeletedSync,
             getGallerySyncStatus, listPhotos, listDeletedPhotos,
             prioritizeThumbnails, chooseMedias, uploadMedias, downloadMedias },
  note:    { sync, getSyncStatus, listNotes, listByFolder, listDeleted, getNote,
             createNote, updateNote, deleteNote, restoreNote, hardDeleteNote,
             listFolders, createFolder, deleteFolder, renameFolder,
             moveNoteToFolder, removeNoteFromFolder, syncDeleted,
             pickImageFile, uploadImage, uploadImageData, resolveMediaSrc,
             uploadAttachment, exportImageForDrag, getSortField, setSortField },
  transfer:{ listTasks, deleteTasks, clearTasks, retryTasks, retryAllTasks,
             showTaskFile, onProgress },
  user:    { getAccountInfo, getUserQuota, getPrivacyStatus }
}
```

### 3.3 IPC 通道命名空间

`main.js @≈268,000` 的常量表 `Au` 定义了全部通道，按前缀分组：

| 前缀 | 代表通道 | 说明 |
| --- | --- | --- |
| `micloud:access:*` | `getState` / `refreshState` / `acceptPrivacyPolicy` / `onStateChanged` | 云服务可用性状态机 |
| `micloud:gallery:*` | `gallerySync`、`galleryDeletedSync`、`listPhotos`、`listDeletedPhotos`、`prioritizeThumbnails`、`getMediaDetail`、`getVideoPlayInfo`、`addAlbum`、`deleteAlbum`、`updateAlbum`、`moveMedias`、`copyMedias`、`deleteMedias`、`purgeMedias`、`recoveryMedias`、`uploadMedias`、`downloadMedias`、`onSyncStatusChanged`、`onMediaChanged` | 相册全部读写 |
| `micloud:note:*` | `sync`、`syncDeleted`、`listNotes`、`listByFolder`、`listDeleted`、`getNote`、`createNote`、`updateNote`、`deleteNote`、`restoreNote`、`hardDeleteNote`、`listFolders`、`createFolder`、`deleteFolder`、`renameFolder`、`moveNoteToFolder`、`removeNoteFromFolder`、`pickImageFile`、`uploadImage`、`uploadImageData`、`resolveMediaSrc`、`uploadAttachment`、`exportImageForDrag`、`getSortField`、`setSortField` | 笔记全部读写 |
| `micloud:transfer:*` | `listTasks`、`deleteTasks`、`clearTasks`、`retryTasks`、`retryAllTasks`、`showTaskFile`、`onProgress` | 与互传共用「传输列表」的 UI 形态 |
| `micloud:user:*` | `getAccountInfo`、`getUserQuota`、`getPrivacyStatus` | 账号/配额/隐私 |
| `micloud:todo:*` | `sync`、`list`、`create`、`update`、`remove` | 与笔记同构的待办 |
| `micloud:e2ee:*` | `getDeviceInfo`、`getUserTrustDevices`、`sendCaptcha`、`verifyCaptcha`、`verifyScreenLock` | E2EE 授权 |

所有 `invoke` 在注册时统一包了一层 `nsn()` 包装器（`main.js @≈6,284,000`）：
生成随机 `REQ@<base64url>` 关联日志、对敏感参数 `[REDACTED]`、统一把异常映射为
`{ ok:false, error:{ code, message } }` 形状。

### 3.4 MiCloudSystem 的构造与依赖

`Ban()`（`main.js @≈6,297,081`）在 SSO 登录/切换账号后创建系统单例：

```js
Sg = ann.create({
  db: e.getDatabase(),                 // 主库 miclaw.sqlite（better-sqlite3）
  userId, secureStorage,               // 账号 + 安全存储（keytar）
  userData: app.getPath("userData"),
  downloads: app.getPath("downloads"),
  videoThumbnailGenerator,
  refreshToken: s => sso.refreshServiceToken("micloud"),
  pushMessageSource,                   // MiPushRuntime
  getDownloadRoot: () => app_config.cloudService.downloadPath ?? downloads
})
```

构造函数内固定了三条云端主机与本地目录：

```js
TJ = {
  GALLERY: "https://galleryapi.micloud.xiaomi.net",
  NOTE:    "https://noteapi.micloud.xiaomi.net",
  FILE:    "https://fileapi.micloud.xiaomi.net",
  STATUS:  "https://statusapi.micloud.xiaomi.net",
  IMICOM:  "https://i.mi.com"
}

gallery = new Frn({
  thumbsDir:      `${userData}/micloud/gallery/thumbs`,
  galleryRoot:    `${userData}/micloud/gallery`,
  uploadTmpDir:   `${userData}/micloud/gallery/upload-tmp`,
  downloadTmpDir: `${userData}/micloud/gallery/download-tmp`,
  ...
})
note = new Bin({
  noteDir:        `${userData}/micloud/note`,
  attachmentsDir: `${userData}/micloud/note/attachments`,
  ...
})
```

## 4. 相册

### 4.1 模块拆分

`Frn`（日志名 `[GalleryEngine]`）组合：

| 成员 | 职责 |
| --- | --- |
| `photoDao` | 本地照片/相册记录（SQLite） |
| `thumbnailService` | 缩略图下载、落盘、按可见性优先 |
| `photoService` | 列表、详情、删除/恢复/彻底删除、视频播放信息 |
| `albumService` | 新建/删除/重命名相册、移动/复制照片 |
| `_upload` / `_download` | 上传/下载任务引擎，进度 1 s 节流 |
| `engine` | 增量同步（`refreshAll` / `refreshRecycle`）+ 水位 |

### 4.2 云 API

主机 `galleryapi.micloud.xiaomi.net`；路径前缀 `/mic/gallery/pc/v3/user`。

| 能力 | 方法与路径 | 关键参数 |
| --- | --- | --- |
| 增量列表 | `GET /full` | `syncTag`、`limit`、`syncExtraInfo`、`returnSystemAlbum`、`returnHiddenType` |
| 回收站列表 | `GET /full/deleted/list` | `syncTag`、`limit` |
| 相册查询 | `GET /galleries` | `ids`（逗号分隔） |
| 新建相册 | `POST /full/album` | `data={"content":{fileName,type:"group"}}` |
| 删除/重命名 | `POST /full/album/{id}/delete`、`/rename` | `id`、`tag` |
| 移动/复制 | `POST /full/image/{id}/move`、`/copy` | `toAlbumId`、`tag`、`recordKey` |
| 批量删除 | `POST /full/image/batchdelete`、`batchpurge`、`batchrecovery` | `ids` |
| 配额 | `GET /quota` | — |
| 上传建任务 | `POST /full`（视频 `/full/video`） | 文件元信息 |
| 上传确认 | `POST /full/{uploadId}/storage`（视频同） | 分片 commit |
| 下载 | 分片块 URL + `request_download`（推断，与 `fileapi` 同形） | `fileId`、`type` |

> 删除/恢复的操作对象是「照片 + 相册 tag」；所有长整型 `id/tag` 用 `json-bigint` 以 BigInt 处理，
> 避免 JS Number 精度丢失（`xJ()` / `Ken` 序列化）。

### 4.3 同步算法

1. 水位存 `micloud_sync_watermark` 表（`module='gallery'`，`key='syncTag' | 'syncExtraInfo'`）；
   表结构由 `EZt` 定义。
2. `refreshAll()`：从水位开始分页拉 `GET /full`，按 `syncId` 合并到 `photoDao`；删除集走
   `refreshRecycle()` → `GET /full/deleted/list`。
3. 触发点：
   - 登录/切号后 `syncAllOnAccessReady()`（`access.phase === "ready"`）；
   - MiPush 主题 `micloud.gallery.sync`，用 BigInt 比较推送 tag 与本地 `syncTag`，仅更新才拉；
   - 上传完成 1 s 后 `triggerRefreshAll()`；
   - 渲染层手动 `micloud:gallery:gallerySync`。
4. `sync()` 在 E2EE 状态需要验证（`shouldValidate`）时不执行，等授权完成再同步。
5. 状态回推：`gallerySyncStateChange` → `micloud:gallery:onSyncStatusChanged`；
   `photosChanged` → `micloud:gallery:onMediaChanged`。

### 4.4 缩略图与自定义协议

- 缩略图落盘 `${userData}/micloud/gallery/thumbs/<fileId>_<size>`，尺寸档位 `small` / `large`。
- 渲染层不直接读文件，而是通过自定义协议：

```
micloud://gallery/thumb/<fileId>?size=small|large
```

  主进程注册 `protocol.handle("micloud", ...)`（`main.js @≈6,296,000`），交
  `MiCloudSystem.handleProtocolRequest()` 分发：
  `host === "gallery"` → `gallery.serve(url)`；`host === "note"` → `note.serve(url)`；
  其他 host 返回 404。未登录时返回 `503 not logged in`。
- `prioritizeThumbnails(ids, size)` 让网格优先下载当前可见项；缩略图同样受 E2EE 保护
  （下载分片后按块解密）。

### 4.5 上传

- 入口 `micloud:gallery:uploadMedias({ paths, groupId })`：
  1. 路径必须经授权：来自 `dialog.showOpenDialog`、拖拽（`webUtils.getPathForFile`）
     或 `file-transfer-permission-addon`；否则抛 `Unauthorized file path`。
  2. `createUploadTask()` 建云端任务（`/full` 或 `/full/video`）。
  3. 上传分片到返回的节点（`nodeUrl` + `fileMeta` + `secureKey` + `blockMetas`）。
  4. `confirmUploadComplete()` → `POST /full/{id}/storage` 提交。
- 完成后回调 `triggerRefreshAll()`；任务进入统一传输列表，进度 1 s 节流回推
  `micloud:transfer:onProgress`。

### 4.6 下载与传输列表

- `micloud:gallery:downloadMedias({ ids, groupInfos, targetDir, preserveAlbumFolder })`：
  1. `isn()` 校验 `targetDir`：必须是已存在目录，且位于系统下载目录或用户显式授权目录内，
     否则 `targetDir must be inside the downloads folder`；路径会被 `realpath` 解析，防符号链接逃逸。
  2. 下载引擎按块拉取（每块独立 URL），E2EE 开启时对块调用
     `e2ee.decryptFileChunk(Gallery, chunk, encryptInfo, blockIndex)`，然后按顺序写入临时文件。
  3. 写完后 `combineBlocks()` 合并到目标路径；失败进入 `DownloadErrCmn` /
     `HttpServerError`（带 `serverErrorCode`）。
  4. 任务状态持久化到 `download_tasks` + `download_blocks`，`loadCache()` 在启动时恢复。
- 相册与互传共用「传输列表」界面，但**底层任务队列完全独立**：相册走 `micloud:transfer:*`，
  互传走 `fileTransfer.*` IPC / MiDrop。

### 4.7 本地存储

| 位置 | 内容 |
| --- | --- |
| `miclaw.sqlite`（userData） | `photos`、`albums`、`upload_tasks`、`download_tasks`/`download_blocks`、`micloud_sync_watermark`、`micloud_schema_version`、`micloud_e2ee_appkeys` |
| `${userData}/micloud/gallery/` | 缩略图根、上传/下载临时目录 |
| 下载目标目录 | 原始照片/视频（按相册可选建子目录） |

> 表名在压缩后的常量里（`un.photos` 等），本文只列语义名；精确 DDL 可用 SQLite 打开现场库复核。

## 5. 笔记

### 5.1 模块拆分

`Bin`（日志名 `[NoteEngine]`）组合：

| 成员 | 职责 |
| --- | --- |
| `noteDao` / `folderDao` | 本地笔记/文件夹（SQLite） |
| `dirtyDao` | 离线待推送操作队列（create/update/delete/restore/purge） |
| `pullService` | 增量拉取 + 回收站拉取 + 水位 |
| `pushService` | 脏队列重放、失败退避、联网重试 |
| `attachmentService` | 图片/附件上传下载、加解密、缓存 |
| `noteService` | 写操作（创建/更新/删除/恢复/彻底删除/文件夹） |

笔记类型：`mdNote`（Markdown）、`mindMap`（脑图）、`handNote`（手写）。
`noteType=mindMap` 时初始内容由固定脑图 JSON 模板生成（`{ currentPage:"/overview", data:{...} }`）。

### 5.2 云 API

主机 `noteapi.micloud.xiaomi.net`，基数 `/mic/note/pc/v3.1/user`；
写操作统一追加随机 `ckey`（UUID）做幂等/去重。

| 能力 | 方法与路径 | 关键参数 |
| --- | --- | --- |
| 增量拉取 | `GET /full` | `syncTag`、`limit=50`、`syncExtraInfo`、`filterTag` |
| 单条 | `GET /full/{syncId}` | — |
| 新建 | `POST /note` | `entry`（BigInt 安全的 JSON）+ `ckey` |
| 更新 | `POST /note/{id}` | `entry{...id}` + `ckey` |
| 删除 | `POST /full/{id}/delete` | `tag` + `ckey` |
| 彻底删除 | `POST /full/{id}/purge` | `tag` + `ckey` |
| 恢复 | `POST /note/{id}/restore` | `ckey` |
| 回收站 | `GET /full/deleted` | `syncTag`、`limit` |
| 文件夹 | `POST /folder`、`POST /folder/{id}`、`/folder/{id}/restore` | `entry` + `ckey` |
| 引导状态 | `GET /guide/status`、`POST /guide/status` | — |
| 用户状态 | `GET /mic/note/v3/user/status` | 判断老笔记提示 |

附件走 `fileapi.micloud.xiaomi.net`：

| 能力 | 路径 | 参数 |
| --- | --- | --- |
| 申请下载 | `GET /mic/file/v3/user/request_download` | `fileId`、`type=note_img` |
| 申请上传 | `POST /mic/file/v3/user/request_upload` | `request`、`kss`、`encryptInfo` |
| 提交 | `POST /mic/file/v3/user/commit` | `commit`、`encryptInfo` |

### 5.3 同步与离线队列

```
sync():
  if syncing or e2ee.shouldValidate: return
  pullService.pull()            # 分页 GET /full，按 syncTag 增量
    → 更新 noteDao / folderDao
    → attachmentService.download(新增笔记的图片，异步)
  pullService.pullDeleted()     # GET /full/deleted
  pushService.drainQueue()      # 重放 dirtyDao 中的离线修改
  emit noteSyncStatusChange: syncing | success | failed
```

- 水位：`micloud_sync_watermark`（`module='note'`）。
- 脏队列：`noteDirty` 表记录 `todo/noteId/operation/retryCount/lastError`，
  指数退避 `min(30s * 2^n, 60min)`，联网 `onNetworkOnline()` 与启动时冲刷。
- 推送：主题 `micloud.note.sync`，BigInt 比较 tag 后决定是否 `sync()`。
- 事件：`notesChanged` / `foldersChanged` / `noteSyncStatusChange` → 对应
  `micloud:note:on*` 通道回推渲染层。

### 5.4 笔记数据表（本地镜像）

`notes` 表字段（与云端 envelope 一一对应）：

```
uuid, subject, content, snippet, create_date, modify_date, deleted_at,
sync_id, sync_tag, sticky_time, extra_info, attachment, setting,
note_type, sub_notes, alert_date, folder_sync_id, relation_type, color_id
```

- `setting` 为 JSON（序列化/反序列化失败降级为 `{}`）。
- `status` 由 `deleted_at` 派生：`normal / deleted / purged`。
- `attachment` / `sub_notes` / `extra_info` 保存图片、子笔记与扩展字段。
- 文件夹单独一表（`folderDao`），以 `folder_sync_id` 关联。

### 5.5 附件

- 图片缓存目录：`${userData}/micloud/note/attachments`；界面用
  `micloud://note/attach/<imageId>` 读取，主进程 `note.serve()` 解密后返回字节。
- 粘贴图片：`micloud:note:uploadImageData` 先写临时文件
  `micloud_note_paste_<ts>_<rand>.<ext>`，再走上传，最后删除临时文件。
- 上传分片：`request_upload` 返回 `nodeUrl / file_meta / secure_key / block_metas`，
  分片写入后 `commitUpload`。
- 下载分片：`request_download` 返回 `storage.kss.blocks[].urls[]` + `secure_key` +
  `encryptInfo`；先按 `secure_key`（hex）做一层解密，再按块 `decryptFileChunk(Micloud, ...)`，
  最后本地 `cipher.encrypt()` 落盘（本地缓存也是密文）。
- 拖动导出：`exportImageForDrag` 只接受 `micloud://note/attach/` 前缀，解密后写到临时 jpg，
  `webContents.startDrag()`，10 分钟后清理。

### 5.6 Markdown / ZIP 导出

- 主进程维护 `worker_threads` 池：并发上限 5、单任务 300 s 超时、FIFO 队列。
- `note-markdown-export-worker.js`：
  1. 重写 Markdown 中的附件引用（原 src → `archivePath` 或 `markdownPath`）；
  2. `mode=markdown`：只写 `.md`（临时文件 + `rename` 原子替换）；
  3. 否则用 `yazl` 打 zip：`note.md` + 附件（`compress:false`，避免二次压缩）；
  4. 统计输出字节数、附件扩展名分布（`NOTE_MARKDOWN_EXPORT_PROFILE=true` 时打印 profile）。

## 6. 加密机制

### 6.1 传输层鉴权

| 环节 | 实现 |
| --- | --- |
| 票据来源 | 小米 SSO；`MiCloudSystem` 构造时传入 `refreshToken: sso.refreshServiceToken("micloud")` |
| Cookie 形状 | `serviceToken=...; userId=...; cUserId=...`（`buildServiceTokenCookie`） |
| 请求封装 | `encryptedServiceFetch`（`packages/infra/src/network/encryptedServiceFetch.ts`） |
| 失败处理 | 401 → 刷新 serviceToken 后重试；308 → 跟随 `redirectUrl`/`redirectHost`，带重定向缓存；最多 3 次 |
| 超时 | 默认 15 s；重试退避 1 s、2 s、4 s（上限 10 s） |
| 域名白名单 | 仅 `xiaomi.com / xiaomi.net / mi.com / mi-img.com` 等（`isXiaomiDomain`） |

### 6.2 E2EE（端到端加密）

- 依赖 `@mi/micloud-e2ee-node`，业务类型枚举 `E2EEBussinessType`：
  `Gallery`、`Note`、`Micloud` 等；每类独立 app key。
- 请求头（所有 micloud 客户端统一注入）：

```
X-E2EE: 1.0.0.0
X-E2EE-STATUS: true | false
```

- App Key 存储 `micloud_e2ee_appkeys`：

```
user_id, bussiness_type, app_key_version, encrypted_app_key, updated_at
PRIMARY KEY (user_id, bussiness_type, app_key_version)
```

  `encrypted_app_key` 由本地 `cipher` 加密；`cipher` 的密钥来自 `secureStorage`
  （Windows 上是 keytar/凭据管理器），首次使用时生成并写入。
- 冲突恢复：服务端返回 `E2EE_STATE_MISMATCH` 时，读响应头 `X-E2EE-STATUS` 反向修正本地状态，
  通知 `access` 重新走授权；必要时触发验证码/锁屏验证
  （`micloud:e2ee:sendCaptcha` / `verifyCaptcha` / `verifyScreenLock`）。
- 加密粒度：
  - 笔记：`content / snippet / subNotes` 为密文；`title` 等在 `extraInfo` 内受保护；
  - 相册：文件分片按块加密（`encryptFileChunk(Gallery, chunk, encryptInfo, index)`），
    缩略图同样加密；下载后按块解密再合并。
- 状态闸门：`e2ee.getStatus().shouldValidate === true` 时 `gallery.sync()` / `note.sync()`
  直接跳过，避免用旧密钥覆盖云端数据。

### 6.3 本地加密

- 云端返回的笔记附件以密文缓存，读时解密（`cipher.decrypt`），写时再加密（`cipher.encrypt`）。
- 图片/视频上传前先加密（`encryptFile` + 分片 `encryptFileChunk`），临时明文在上传完成后删除。
- SSO 凭据放 `secureStorage`（keytar），不落普通配置文件。

### 6.4 访问状态机（Access）

`access.phase`：

| 状态 | 含义 | 界面行为 |
| --- | --- | --- |
| `checking` | 初始化检查中 | 等待，不触发同步 |
| `ready` | 云服务可用 | 三业务（gallery/note/todo）后台同步 |
| `failed` | 检查失败 | 重试入口 |
| `privacyConsentRequired` | 未同意云服务隐私协议 | 弹协议确认 |
| `privacyRevoked` | 云端已撤销授权 | 引导重新授权 |
| `e2eeAuthRequired` | 需要高级数据保护授权 | 走 E2EE 验证 |

`acceptPrivacyPolicy` → `/mic/user/privacy/status/set`；`getPrivacyStatus` →
`/mic/user/privacy/status/get`。只有 `ready` 才 `syncAllOnAccessReady()`。

### 6.5 推送

- `MiPushRuntime`（MIPUSH 长连接）以 `micloud` 服务票据订阅；消息体形如：

```xml
<item name="micloud.gallery.sync">1700000000123</item>
```

- `PushRouter.handle()`：
  - 先脱敏 `from="<id>@..."`；
  - `access.phase !== "ready"` 直接丢弃；
  - 解析 `<item name=...>tag</item>`；
  - gallery/note 用 BigInt 比较 tag，只有「推送 tag > 本地 syncTag」才同步；
  - todo 不做比较，直接同步。

## 7. 与设备互联的边界

### 7.1 原生侧无实现（实测）

在 2.0.4.577 原生目录做 ASCII 字符串计数：

| 文件 | `galleryapi` | `noteapi` | `mic/gallery` | `mic/note` | `micloud` | `gallery` |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| `MiPcContinuity.exe`（206 KB） | 0 | 0 | 0 | 0 | 0 | 0 |
| `MiSmartShareDLL.dll`（5.7 MB） | 0 | 0 | 0 | 0 | 4 | 2 |

结论：相册/笔记没有任何原生入口；`MiSmartShareDLL` 的 4 处 `micloud` / 2 处 `gallery`
是零散字符串，不构成 API 域名或业务链路。

### 7.2 两套栈对比

| 维度 | 设备互联（4 项） | 云相册 / 云笔记 |
| --- | --- | --- |
| 原生依赖 | `MiPcContinuity.exe` + `MiSmartShareDLL.dll` + `micont_*` | 无 |
| 通道 | `\\.\pipe\miclaw-interconnect-<md5(user)>`，4 字节大端长度 + JSON | HTTPS REST（`*.micloud.xiaomi.net`） |
| 发现/会话 | Lyra（mDNS/UDP 5353、`micont_service`） | 无（云端账号即可） |
| 传输 | MiDrop HTTP/HTTPS 10000、屏幕共享内存、虚拟 HID | 云分片上传/下载 + 传输列表 |
| 账号 | MiService SSO + MiTrust 设备认证 | SSO serviceToken + E2EE |
| 数据落点 | 接收目录、剪贴板、窗口宿主 | `miclaw.sqlite` 镜像 + `${userData}/micloud/*` |
| 离线行为 | 需要两端在线/同网 | 本地缓存 + 脏队列，联网后同步 |
| 隐私边界 | 局域网直连，数据不过云 | **数据上云**，由 E2EE 保护 |

### 7.3 唯一共享点

- 同一个 Electron 主进程、同一个侧边栏、同一个「传输列表」UI 组件形态；
- 同一个 SQLite 主库（不同表）、同一个日志/遥测封装；
- 渲染层权限模型共用 `file-transfer-permission-addon` 与拖拽路径授权。

除此之外**没有代码复用**：相册/笔记不读互传的设备列表，互传不读云账号的相册/笔记数据。

### 7.4 产品边界

[AGENTS.md](../../AGENTS.md) §1 规定只实现「设备互联 4 项 + 米家设备控制」。
云相册/云笔记是小米云服务的桌面端形态，属于「与本产品无关的业务 / 米家设备云 API 之外的新增业务域」，
因此：

- 不在 `MiHome.Core` / `MiHome.Interconnect` / `MiHome.Desktop` 中新增对应页面、IPC、数据表或 Mock；
- 不做「先放个入口、以后再补」；
- 本文只作为逆向资料，供判断「为什么不做」与「如果要做需要哪些前置能力」。

## 8. 复现

```powershell
# 1) 解包
npx --yes @electron/asar extract `
  "C:\Program Files\MI\HyperConnect\2.0.4.577\resources\app.asar" `
  "E:\github\MiHome\_re\HyperConnect-2.0.4.577\app-asar"

# 2) 关键检索（压缩后是单行，用 node 按关键字切片）
node -e "const fs=require('fs');const s=fs.readFileSync('.../dist-electron/main.js','utf8');
for(const k of ['micloud:gallery:','micloud:note:','MiCloudSystem','E2EE_STATE_MISMATCH',
'galleryapi.micloud','noteapi.micloud']){let i=-1;while((i=s.indexOf(k,i+1))>=0)
console.log(k,'@',i,s.slice(i,i+200));}"

# 3) 原生侧边界复核
node -e "const fs=require('fs');const s=fs.readFileSync(
'C:/Program Files/MI/HyperConnect/2.0.4.577/resources/native-interconnect/win32/MiSmartShareDLL.dll')
.toString('latin1');for(const k of ['galleryapi','noteapi','mic/gallery','mic/note'])
console.log(k,s.split(k).length-1);"
```

## 9. 未验证项与风险

| 项 | 状态 | 说明 |
| --- | --- | --- |
| 相册下载的精确 REST 端点 | 待验证（B） | 引擎按「块 URL 列表」下载，申请下载的入口推断与 `fileapi` 同形，未逐字段抓包 |
| 共享相册 / 隐藏相册 | 待验证 | 列表参数有 `returnHiddenData` / `returnHiddenType`，权限与配额行为未验证 |
| 本地表精确 DDL | 待验证 | 表名来自压缩常量（`un.*`），可用现场 `miclaw.sqlite` 复核 |
| E2EE 密钥轮换 | 待验证 | 只看到 `app_key_version` 多版本读取与 `E2EE_STATE_MISMATCH` 恢复，未验证轮换触发条件 |
| `webview-note-preload.cjs` 的归属 | 待验证 | `appId=note` 的通用 webview 桥，未在云笔记主链路中被引用 |

**风险提示**：这些能力涉及账号票据、E2EE 密钥与用户照片/笔记明文边界。任何抓包或调试都应
只在本机、只读、且不导出凭据；本文不提供绕过 E2EE 或提取密钥的方法。
