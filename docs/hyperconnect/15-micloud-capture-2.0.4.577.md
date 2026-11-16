# 15 · 小米云服务运行期抓包（2.0.4.577）：micloud IPC 与上游 HTTP 证据

> 对象：`C:\Program Files\MI\HyperConnect\2.0.4.577`（`2.0.4-577.production`，Electron 40.2.1 / Chromium 144 / Node 24.11.1）。
> 日期：2026-11-13。本文只补**运行期证据**，仍不改 `src/` 与 `tests/`。
> 前置结论见 [14-micloud-service-2.0.4.577.md](14-micloud-service-2.0.4.577.md)（静态反编译）与
> [13-album-notes-find-device.md](13-album-notes-find-device.md)（2.0.3.566 基线）。
> 产物：`_re/HyperConnect/2.0.4.577/03-capture/`（脚本 + NDJSON 日志，`_re/` 已被 `.gitignore` 排除）。

---

## 0. 结论先行

1. **上游 HTTP 已抓到真机报文**：`galleryapi / noteapi / cloudkit / api.micloud / g.interconnectapi / i.mi.com / account.xiaomi.com`，含
   签名参数、服务令牌 Cookie、E2EE 状态头、加密回包（A 级证据）。
2. **E2EE 在本账号上处于关闭态**：`getEncInfo?hsid=2&appId=micloud` 返回后
   `E2EEService refreshStatus: {"isEnabled":false,"shouldValidate":false}`；请求头 `X-E2EE: 1.0.0.0`、`X-E2EE-STATUS: false`。
3. **主机不是写死的**：启动先打 `g.interconnectapi.micloud.xiaomi.net/mic/redirect/v1/user/relocation`，回包给出 8 个业务主机
   （note / web / find / interconnect / gallery / key / status / DC），代码可整体改道。
4. **URL 参数即密文**：`Pie(method, pathname, params, ssecurity)` 把每个参数值做 AES-CBC 加密后 base64 进 query，
   再附 `signature`（sha1 排序串再 base64）；回包整体同样 AES-CBC 加密。抓到的 query 全是密文，符合静态结论。
5. **IPC 侧只拿到「运行期注册面」**：钩子在主进程实测记录到 **83 条 `micloud:*` 处理器注册**；
   第二轮在 `preload.cjs` 里补插 `ipcRenderer.invoke` 采集后，**相册详情与笔记编辑的入参/回包已补齐**（§4.3 / §5.1）。
6. **笔记保存走 `POST /mic/note/pc/v3.1/user/note/<syncId>`**，`application/x-www-form-urlencoded`，只有一个 `entry=<密文>`；
   删除走 `POST …/user/full/<syncId>/delete`，参数是 `tag` / `ckey` / `signature`。
7. **相册详情不产生远程请求**：`getMediaDetail` 直接读本地库；缩略图走独立 CDN
   `kssh2thumb.xmssdn.micloud.mi.com`（无 Cookie），相册名走 `GET /mic/gallery/pc/v3/user/galleries`。

## 1. 采集方法（可复现）

### 1.1 先说结论：Electron 40 把常规手段全封了

| 手段 | 实测结果 | 证据 |
| --- | --- | --- |
| `NODE_OPTIONS=--require=…` | 被拒 | stderr：`Most NODE_OPTIONs are not supported in packaged apps.` |
| `--inspect=9229` | inspector 端口能起，但进程随即退出（exit 1） | stderr：`Debugger listening on ws://127.0.0.1:9229/…` 紧跟 `[security] Debugging switches are unavailable in packaged applications.` |
| `--remote-debugging-port=9222` | 端口未监听（同上被安全策略拦掉） | 探活 `127.0.0.1:9222` 连接被拒 |
| Electron fuse | 官方包已加固 | fuse wire `10111101`：`RunAsNode=on`、`NodeOptions=off`、`CliInspect=off`、`AsarIntegrity=on`、`OnlyLoadAppFromAsar=on` |

### 1.2 实际走的路：改 `_re` 副本，不动官方安装

1. **复制安装目录**到 `_re/HyperConnect/2.0.4.577/02-run/`（6,439 文件 / 1,026 MB）。
2. **打开 fuse**（`patch-fuses.ps1`）：`EnableNodeOptionsEnvironmentVariable`、`EnableNodeCliInspectArguments` 置 `1`，
   再把 `EnableEmbeddedAsarIntegrityValidation`、`OnlyLoadAppFromAsar` 置 `0`。
3. **注入钩子**（`build-injected-asar.ps1` + `hook-main.cjs`）：
   - 复制 asar 树到 `05-asar-patched`，加入 `dist-electron/micloud-capture-hook.cjs`；
   - 在 `dist-electron/quickLock.js`（`package.json` 的 `main`，动态 `import("./main.js")` 之前）顶部插入
     `import "./micloud-capture-hook.cjs";`；
   - 直接把补丁树作为 **`resources/app/` 目录**运行（删掉 `app.asar`，走目录模式），原生 `.node` 与 `libvips` 因此按普通文件加载，
     不再受 asar 打包影响（`sharp` 在 asar 模式下 `ERR_DLOPEN_FAILED`，目录模式正常）。
4. **钩子覆盖五层**：`ipcMain.handle/on`、`webContents.send`、`protocol.handle`（`micloud/xiaoai-rn/webview-app/note/search/rag`）、
   `globalThis.fetch` 与 `http(s).request`；第二轮再往**所有 `*preload*.cjs` 顶部**注入渲染层采集
   （包住 `ipcRenderer.invoke`，因为 preload 在 sandbox 里不能写文件，改用 `ipcRenderer.send('__cap')` 回传主进程落盘）。
   输出 NDJSON 到 `03-capture/logs/main-<pid>-<ts>.ndjson`，Cookie / serviceToken / ssecurity 只保留长度与短哈希。

> 只改 `_re` 副本；`C:\Program Files\MI\HyperConnect\2.0.4.577` 原样未动。收工后请用官方快捷方式启动原版。
> 脚本：`03-capture/` 下 `patch-fuses.ps1`、`build-injected-asar.ps1`、`hook-main.cjs`、`start-capture.ps1`、
> `summarize.js`、`summarize-protocol.js`、`extract-evidence.js`、`inspect-asar.js`、`list-unpacked.js`。

> 断点：钩子要真正跑起来，必须**目录模式 + 关闭 asar 完整性 + 注入 import** 三件同时满足；
> 单靠 fuse 或 `NODE_OPTIONS` 在 40.x 上都不行。

## 2. 服务令牌链（每次启动都走一遍）

| 序号 | 请求 | 说明 |
| --- | --- | --- |
| 1 | `GET https://account.xiaomi.com/pass/serviceLogin?_locale=zh_CN&_snsNone=true&sid=micloud&_json=true` | 返回 `ssecurity` + `passToken`（回包前缀 `&&&START&&&`） |
| 2 | `GET https://api.micloud.xiaomi.net/sts?d=<deviceId>&ticket=0&pwd=0&p_ts=…&fid=2&p_lm=7&p_ur=CN&auth=…` | `{"R":"","S":"OK"}` + `Set-Cookie` |
| 3 | 同上，对 `sid=passportapi` / `miclaw` / `miclaw-ecology` / `i.mi.com` 各来一遍 | `i.mi.com/sts` 带 `&m=1&_group=D` |

- `ssecurity` 回包样例（脱敏保存在 NDJSON 里，值形如 `9tMbxNVoGCn9B2Fc8DT0qg==`，16 字节 AES key）。
- 主进程日志：`[SSO:ServiceTokenManager] ✓ ServiceToken refreshed for sid "micloud": 2.0&V1…`，长度 409，
  附加 Cookie `userId` / `micloud_slh` / `micloud_ph`。

## 3. 业务主机表（relocation 回包，A 级）

```
GET https://g.interconnectapi.micloud.xiaomi.net/mic/redirect/v1/user/relocation?signature=…
200 {"result":"ok","code":0,"data":{
  "note":         {"host":"https://noteapi.micloud.xiaomi.net"},
  "web":          {"host":"https://i.mi.com"},
  "find":         {"host":"https://cn.find.api.micloud.xiaomi.net","support":true,"supportFindApple":true,
                   "webHomeUrl":"https://i.mi.com/find?_locale=und"},
  "interconnect": {"host":"https://cn.interconnectapi.micloud.xiaomi.net"},
  "gallery":      {"host":"https://galleryapi.micloud.xiaomi.net"},
  "key":          {"host":"https://keyapi.micloud.xiaomi.net"},
  "status":       {"host":"https://statusapi.micloud.xiaomi.net"},
  "DC":"CN" }}
```

要点：**查找设备真正的 API 主机是 `cn.find.api.micloud.xiaomi.net`**，`i.mi.com/find` 只是它的 Web 外壳；
`keyapi` 与 `statusapi` 是此前静态分析里没出现的两条。

> **2026-11-13 范围收敛**：查找设备**不再处理**，本节主机表仅作为已获得的客观证据保留（见 §8）。

## 4. 云相册

### 4.1 启动同步（抓到的真实报文）

```
GET https://galleryapi.micloud.xiaomi.net/mic/gallery/pc/v3/user/quota?signature=zF3sZ2f…   -> 200 (353ms)
GET https://galleryapi.micloud.xiaomi.net/mic/gallery/pc/v3/user/full
    ?syncTag=SbufaSbfn+eeuJEnqaUW70eHRlB7L9xRLrjC/hBYbKA=
    &limit=ZNa0Z7to26HX9vy0Jsc4zA==
    &syncExtraInfo=N5IHKJ3boxsmBiovTZtRrLrU8CkVn0eAkf7PqNNlY8TSg7+7lr+Pa+np/pSMMo8ne5PwbEGb8J5NKbwrRepZLorDkZPe3cwTCRqxWOZ0dS5voI78+0AmuWrMUeaesZ3r
    &returnHiddenData=…&returnSystemAlbum=…&returnHiddenType=…
    &signature=8jpVuaBmLPselrSYJpdgcrvnz3g=                                            -> 200 (98ms)
```

请求头（脱敏后原样）：

```
X-E2EE: 1.0.0.0
X-E2EE-STATUS: false
X-XIAOMI-SUPPORT-REDIRECT: true
Cookie: serviceToken=<409B>; userId=<10B>; cUserId=<27B>
```

回包：`content-type: application/json; charset=utf-8`、`content-encoding: gzip`，正文是 **base64 密文**（服务端一律加密）。

参数语义（静态核对 + 运行期一致）：`syncTag` 是同步游标、`limit` 也走加密、`syncExtraInfo` 是客户端状态串，
`returnHiddenData/returnSystemAlbum/returnHiddenType` 是三个布尔开关（加密后仍是密文）。

### 4.2 其它已确认通道

`micloud:gallery:*` 22 条（列表 / 删除区 / 详情 / 视频播放信息 / 上传 / 下载 / 移动 / 复制 / 增删改相册 / 同步与状态 / 三个推送事件）
在运行期**全部注册成功**（见 §7），但本轮没有触发对应的 HTTP，故**没有** `getMediaDetail`、`downloadMedias` 的报文形状。

### 4.3 列表与详情（IPC 入参 / 回包，A 级）

`micloud:gallery:listPhotos` —— 入参 `[{}]`，回包：

```json
{"code":"OK","data":{"total":105,"items":[
  {"fileId":"27038679752148128","fileName":"Screenshot_2026-11-06-16-11-32-639_com.tencent.mm.jpg",
   "type":"image","size":2351766,"status":0,
   "dataTaken":1793952692000,"dataModified":1793952692717,"deleteTime":0,
   "groupId":"2","duration":0,"coverImageId":"","tag":"27038680192681120"}
]}}
```

分页/排序不在入参里：用户滚动时是**继续调用同一个 `{}`**，由服务端游标（`syncTag`）与本地表游标控制；
`total` 是本账号云端照片总数（本次 105），`items` 一次 13 条。`groupId` 是相册 id，`tag` 是服务端版本戳，
`coverImageId` 只有视频非空。

`micloud:gallery:getMediaDetail` —— 入参 `[{"id":"<fileId>"}]`，回包：

```json
{"code":"OK","data":{"id":"27038679752148128","fileName":"…jpg","type":"image","groupId":"2",
  "size":2351766,"dateTaken":1793952692000,"status":0,"tag":"27038680192681120",
  "exifInfo":{"dateTime":"2026:11:06 16:11:32","imageWidth":3408,"orientation":1,"imageLength":2272}}}
```

要点：**详情完全本地读取**（`8ms` 返回，无任何上游请求）；字段名与列表不同——列表用 `dataTaken` / `dataModified`，
详情用 `dateTaken` + `exifInfo`；`exifInfo` 只有拍照时间、宽高与 orientation，没有 GPS、机型等。

配套的两条真实上游（本轮新抓）：

```
GET https://galleryapi.micloud.xiaomi.net/mic/gallery/pc/v3/user/galleries?ids=<加密>&signature=<sig>
    -> 200 (351ms)，正文密文（相册 id → 名称/封面）

GET https://kssh2thumb.xmssdn.micloud.mi.com/2/1595215017082/get_thumbnail?data=<加密串>
    -> 200 image/jpeg (172 KB)
    头：无 Cookie、无 X-E2EE；请求由渲染层 <img src="micloud://gallery/thumb/…"> 触发，
    主进程协议处理器再代取（CDN 直连，签名在 query 里）
```

## 5. 云笔记 / 待办

```
GET https://noteapi.micloud.xiaomi.net/mic/note/pc/v3.1/user/full
    ?syncTag=E0VxzUJ2MlHzI2xzdazy5TUA/331vct7tpXLFMVR0Y4=
    &limit=lIz7A7aEk26vPrIKJQlxSQ==
    &syncExtraInfo=MTBvK1hh2JFjtxS7ZbSzwQ7EcjShfVGpq7+XemYfhnCNC3DHuS6F339+/elffRW39
    &signature=h2fgo/ZbX0rl5vMAPUSar+0kJEE=                                        -> 200 (211ms)
    回包头多一条：x-xiaomi-status-code: 200

GET https://noteapi.micloud.xiaomi.net/mic/todo/pc/v1/user/records
    ?limit=WAPQO83uO397MnqClVlgBw==&syncToken=SiWWJ5J3NqFWGGwb9kwjFxfWuSaiLsCAg3ig…      -> 200 (210ms)
```

- 笔记版本是 **v3.1**（相册是 v3），待办与笔记**同主机**、走 `v1/records` + `syncToken`（不是 `syncTag`）。
- 附件/图片走 `cloudkit`：
  ```
  GET  https://cloudkit.micloud.xiaomi.net/mic/cloudkit/file/v1/records/sync?limit=…&syncToken=…&X-App-Id=…&apk-version=…
  POST https://cloudkit.micloud.xiaomi.net/mic/cloudkit/file/v1/files/create
  ```
  `X-App-Id`、`apk-version`、`user-agen…` 也作为加密 query 参数出现（键名本身可见，值被加密）。

### 5.1 列表与编辑（IPC 入参 / 回包，A 级）

`micloud:note:listNotes` —— `data` 直接是数组（不是 `{items}`），一条笔记 20 个字段：

```
uuid subject content snippet createDate modifyDate deletedAt status
syncId syncTag stickyTime extraInfo attachment setting noteType subNotes
alertDate folderSyncId relationType colorId
```

`micloud:note:updateNote` —— 入参是**单个笔记对象**（整篇覆盖，不是 patch）：

```json
[{"uuid":"b1585b33-8095-4050-8364-d7e00478d80c","subject":"","content":"…markdown…",
  "snippet":"…首行摘要…","createDate":1792366711954,"modifyDate":1794579531963,
  "deletedAt":0,"status":"normal","syncId":"52111397204280256","syncTag":"52275251471598208",
  "stickyTime":0,
  "extraInfo":"{\"title\":\"\",\"note_content_type\":\"main\",\"isPrivate\":false,\"clientUuid\":\"…\",\"relationType\":\"main\",\"deviceId\":\"765f7648def803c4\"}",
  "attachment":"","setting":{"stickyTime":0,"version":0,"themeId":0,"totalSize":0},
  "noteType":"mdNote","subNotes":"","alertDate":0,"folderSyncId":"0","relationType":"","colorId":0}]
```

回包结构与入参同构（`{"code":"OK","data":{…}}`），差异只在 `modifyDate`：入参是客户端时间 `1794579531963`，
回包是 `1793616819616`（服务端保留的旧值），说明**本地新旧判断要以回包为准**，否则会反复覆盖。

`extraInfo` 是 **JSON 字符串**（不是对象），`noteType` 实测为 `mdNote`；`folderSyncId:"0"` 表示未归文件夹。

对应的两条真实上游：

```
POST https://noteapi.micloud.xiaomi.net/mic/note/pc/v3.1/user/note/52111397204280256      -> 200 (216ms)
  Content-Type: application/x-www-form-urlencoded
  entry=<整篇笔记 JSON 的 AES-CBC 密文，urlencoded>          # 只有一个 entry 字段
  头：X-E2EE:1.0.0.0 / X-E2EE-STATUS:false / X-XIAOMI-SUPPORT-REDIRECT:true + serviceToken Cookie

POST https://noteapi.micloud.xiaomi.net/mic/note/pc/v3.1/user/full/52383124234846944/delete -> 200 (348ms)
  tag=<加密>&ckey=<加密>&signature=<sig>

GET  https://noteapi.micloud.xiaomi.net/mic/note/v3/user/status?signature=<sig>             -> 200 (470ms)
```

注意：保存是 **路径里带 syncId 的 POST**，不出现 `/full`；删除才带 `/full/<syncId>/delete`，
且删除用 `tag` + `ckey`（`ckey` 是内容密钥/幂等键一类，静态代码里对应 `encryptParam`）。

## 6. E2EE 状态（本账号为关闭）
```
GET  https://i.mi.com/mic/getEncInfo?hsid=2&appId=micloud            -> 200
日志 [E2EEService] refreshStatus: result {"isEnabled":false,"shouldValidate":false}
日志 [MiCloudAccess] access state changed {"phase":"checking -> ready","privacyProbe":"ok",
      "localAccepted":true,"remotePrivacyStatus":"ON","e2eeShouldValidate":false}
GET  https://api.micloud.xiaomi.net/mic/user/privacy/status/get?bizType=<enc>&signature=…  -> 200（正文密文）
```

- E2EE 探测走 `i.mi.com/mic/getEncInfo`（`hsid=2&appId=micloud`），不是 micloud 域。
- 隐私状态 `bizType` 有三个取值（`MICLOUD_ALL`、两个加密值），回包是密文。
- 由此可确认：**本账号未开启端到端加密**，所以 §4/§5 的报文只体现「服务令牌 + 参数加密」，没有设备信任链与验证码流程的实测。

## 7. IPC 通道运行期注册面（83 条，A 级）

钩子在 `ipcMain.handle` 上记录到的注册清单（与静态 95 条的差集 = 10 条未注册，多为 `debug:*` 内部通道）：

| 域 | 运行期注册数 | 例子 |
| --- | ---: | --- |
| access | 3 | `getState` / `refreshState` / `acceptPrivacyPolicy` |
| e2ee | 5 | `getDeviceInfo` / `getUserTrustDevices` / `sendCaptcha` / `verifyCaptcha` / `verifyScreenLock` |
| find | 3 | `prepare` / `jsb` / `offlineFindAuthComplete` |
| gallery | 16 | `listPhotos` / `listDeletedPhotos` / `getMediaDetail` / `getVideoPlayInfo` / `uploadMedias` / `downloadMedias` / `gallerySync` / `getGallerySyncStatus` … |
| note | 24 | `listNotes` / `listByFolder` / `getNote` / `createNote` / `updateNote` / `uploadImage` / `uploadAttachment` / `sync` / `getSyncStatus` … |
| todo | 7 | `list` / `create` / `update` / `remove` / `sync` / `getSyncStatus` |
| transfer | 5 | `listTasks` / `deleteTasks` / `clearTasks` / `retryTasks` / `retryAllTasks` / `showTaskFile` |
| user / common | 6 | `getAccountInfo` / `getUserQuota` / `getPrivacyStatus` / `authorizeFilePaths` / `openBrowser` |
| debug / track | 6 | `getServiceToken` / `getUserDataPath` / `setOffline` / `setNextPickPaths` / `setNextDragPaths` / `track:event` |
| 其它 | 2 | `webview:note:message`、`micloud:gallery:onMediaChanged`（推送） |

推送侧实测收到 21 条 `main→renderer`：`gallery/note/todo:onSyncStatusChanged` 各 6 条、`access:onStateChanged` 3 条。

第二轮（preload 插桩）共抓到 **34 次**渲染层调用，分布：

```
gallerySync 3、listPhotos 1、getMediaDetail 2、prioritizeThumbnails 1、getGallerySyncStatus 1
listNotes 1、listFolders 1、listDeleted 1、getSortField 1、updateNote 2、deleteNote 1、sync 2
checkOldNotesNotice 1、dismissOldNotesNotice 1、getOldNotesNoticeDismissed 1
todo:list 1、todo:sync 2、access:getState 1、access:refreshState 3
user:getAccountInfo 1、getUserQuota 1、getPrivacyStatus 1、track:event 4
```

`micloud:note:getNote` **没有被调用**——笔记正文由 `listNotes` 一次性带回，编辑器只在 `updateNote` 时回写整篇。

## 8. 未获证据（如实标注）

| 缺口 | 现象 | 影响 | 下一步 |
| --- | --- | --- | --- |
| `renderer→main` 调用载荷 | ~~未观测~~ **已补齐**：`preload.cjs` 插桩后抓到 34 次 `micloud:*` invoke（含入参与回包） | 相册详情 / 笔记编辑已可写文档 | 已由 §4.3 / §5.1 覆盖；`micloud://` 协议层仍为 0 请求（缩略图走 `<img>` 加载，未被 `protocol` 钩子覆盖） |
| 相册下载 / 上传 | 详情已抓到；`downloadMedias` / `uploadMedias` 只有注册记录 | **2026-11-13 决定：不再采集**（放弃）。原因：需要持续在注入副本里手工操作，而官方版会抢占单实例把副本顶掉，投入产出不划算 | 不推进；如后续重启，需先解决「官方版抢占单实例」再采 |
| 笔记新建 / 图片附件 | 保存、删除、`note/v3/user/status` 已抓到；`createNote` / `uploadImage` / `uploadAttachment` 只有注册记录 | **2026-11-13 决定：不再采集**（放弃），原因同上 | 不推进 |
| 查找设备 | ~~待补~~ **2026-11-13 决定：不再处理**。已确认的只有 relocation 里 `find.host = cn.find.api.micloud.xiaomi.net`、`webHomeUrl = https://i.mi.com/find?_locale=und`；`micloud:find:*` 注册成功但未触发 jsb | 无 | 不推进；如后续重启该能力，从此处继续（需 `appKey` / `findDeviceKey` 的实测） |
| E2EE 开启态 | 账号 `isEnabled:false`，`shouldValidate:false` | 缺设备信任链、验证码、`micloud_e2ee_appkeys` 实测 | 在小米账号侧开启端到端加密后再采一轮 |

> 说明：`micloud.log`（`%LOCALAPPDATA%\MI\ContinuityApp\logs\micloud.log`）可与 NDJSON 互证；
> 本轮它同样只记录到启动同步，说明**不是钩子丢了上游请求**，而是这几个动作确实没产生远端调用。

## 9. 与静态结论的差异

1. `find` 的真实 API 主机是 `cn.find.api.micloud.xiaomi.net`（静态只看到 `i.mi.com/find` 网页）。
2. 静态里 `TJ` 常量表没有 `cloudkit`，运行期笔记附件确实走 `cloudkit.micloud.xiaomi.net/mic/cloudkit/file/v1/*`。
3. 笔记是 `note/pc/v3.1`、待办是 `noteapi` 主机的 `todo/pc/v1`（此前只按 IPC 名推断）。
4. `keyapi.micloud.xiaomi.net` 与 `statusapi` 出现在 relocation 回包里，功能未验证。

## 10. 复现步骤

```powershell
$RE = "f:\Code\Dotnet\MiHome\_re\HyperConnect\2.0.4.577"
# 1) 复制官方安装目录到 $RE\02-run（robocopy /E）
# 2) 打开 fuse：NodeOptions / CliInspect = 1，AsarIntegrity / OnlyLoadAppFromAsar = 0
powershell -NoProfile -ExecutionPolicy Bypass -File "$RE\03-capture\patch-fuses.ps1"
# 3) 注入钩子并切到目录模式（注入 import + 删除 app.asar，保留 resources\app）
powershell -NoProfile -ExecutionPolicy Bypass -File "$RE\03-capture\build-injected-asar.ps1"
# 4) 启动（后台常驻，避免被父进程回收）
$env:MICLOUD_CAP="1"; $env:MICLOUD_CAP_DIR="$RE\03-capture"; $env:MICLOUD_CAP_HTTP="1"
Start-Process "$RE\02-run\hyperConnect.exe" -WorkingDirectory "$RE\02-run"
# 5) 汇总
node "$RE\03-capture\summarize.js" "$RE\03-capture\logs"
node "$RE\03-capture\extract-evidence.js" "$RE\03-capture\logs"
```

> 收工：结束 `_re` 副本进程后，用官方快捷方式重新启动 `C:\Program Files\MI\HyperConnect\2.0.4.577\hyperConnect.exe`。
