# 小米电脑管家的用户管理（逆向记录）

> 2026-11-17 在小米电脑管家 6.0.0.39 / MiService 4.1.1.726 / SSO_SDK 4.0.4.9 上实测。
> 目的：搞清楚电脑管家怎么管账号，判断 MiHome 能不能「同样地」拿账号信息。
> 结论先行：**账号中枢是 MiService 里的 32 位 SSO_SDK，凭据按 Windows SID 绑定并加密；
> 它不是给第三方进程消费的接口**。但电脑管家自己也不直连 SSO —— WPF 外壳走的是
> `mi_pc_business_thrift` 管道上的 `get_login_info`（Thrift `InvokeJson`），
> **MiHome 照搬的就是这条**（见 §6）。

## 1. 分层

```
MiSmartShareHost.exe (x64)            ← 我们直连的 Thrift 宿主，只导入 MiSmartShareDLL.dll
  └─ MiSmartShareDLL.dll (x64, 8.7 MB)
       └─ MiAccountMgr
            HandleLogin(LoginWay) / HandleLogout / HandleGetLoginStatus
            GetUserInfo() / LoginSucceed(UserInfo) / OnMiServiceStateChanged(bool)
              │
              │  \\.\pipe\B582BD8E-707D-4B6A-A7DF-15819DB2C13C
              │  aiot.proto.* 请求 / 响应（protobuf）
              ▼
         MiService.exe (x86, 4.1.1.726)
              └─ SSO_SDK.dll (x86, 4.0.4.9, 命名空间 miaccount_sso)
                   ├─ IsLogin / GetUserId / GetCUserId / GetUserInfo / GetServiceToken
                   └─ SSO_dat.dll
                        dat_LoadPassToken / dat_SavePassToken / dat_VerifySignature
                          └─ %LOCALAPPDATA%\mi_login\{xx0.dat, userinfo.dat, ln.dat}
```

`MiSharedAuth.dll`（`misauth::mitrustservice::MiSharedAuth`）是另一条线：设备信任绑定
（`generateBindDataA/B`、`getAuthTokenA/B`、`getDeviceBindStatus`、`getDeviceSAID`、`getHATChallenge`），
不负责账号身份本身。

## 2. 凭据落地：MDAT 容器

`%LOCALAPPDATA%\mi_login\` 下三个文件，全部以 `MDAT` 开头，头部第 5–8 字节是版本：

| 文件 | 大小（本机） | 头部版本 | 内容 |
| --- | --- | --- | --- |
| `xx0.dat` | 332 B | `00 00 01 30` | passToken 凭据（账号主体） |
| `userinfo.dat` | 744 B | `00 00 02 c0` | 用户资料缓存 |
| `ln.dat` | 12 B | — | 登录标记 |

`SSO_dat.dll` 的 `dat_VerifySignature` 说明写入前会签名；`MiAccount.dll` 的
`SetAesOriginalKey` 说明数据走 AES。密钥与 Windows 账号 SID 绑定（见下），所以**换 Windows 账号读不到别人的**。
文件内容不可直接解析，只能经 SDK 读。

## 3. 实测：哪些接口能读、哪些不能

用 32 位进程加载 `SSO_SDK.dll`（`NativeLibrary.Load` + `GetDelegateForFunctionPointer`，cdecl）实测：

| 导出（demangle 后） | 结果 |
| --- | --- |
| `GetSDKVersion(wchar*, uint)` | ✅ `4.0.4.9` |
| `GetSID(wchar*, uint)` | ✅ `S-1-5-21-…-1001`（当前 Windows 账号） |
| `GetGUID(wchar*, uint)` | ✅ `7ABE058B-…` |
| `GetDeviceId(wchar*, uint)` | ✅ `pc_5fdd05…` |
| `GetDatPath(wchar*, uint)` | ✅ `%LOCALAPPDATA%\mi_login\xx0.dat` |
| `IsLogin()` | ❌ `false` |
| `GetUserId(wchar*, uint)` | ❌ `false`，值为空 |
| `GetUserInfo(void*, uint&)` | ❌ 访问冲突 `0xC0000005` |
| `InitialSpecialFolder_ByNormalProcess()` | ❌ 访问冲突 `0xC0000005` |

原因在 SSO 自己的日志里（`C:\ProgramData\MI\MiService\sso_log.txt` 与 `InitLog` 指定的文件）：

```
pass_token_dat_2.h, _LoadPassToken
_LoadPassToken, g_hDatLib is null, cannot find SSO_dat.dll
<<< miaccount_sso::GetUserId, b=0, userid=
```

SDK 内部用**不带路径的** `LoadLibrary("SSO_dat.dll")` 取凭据库，拿不到就 `g_hDatLib = null`，
后续任何账号读取都退化成 false 或空指针。已试过、均无效：

- `SetDllDirectoryW(SDK 目录)`
- `SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_DEFAULT_DIRS|USER_DIRS)` + `AddDllDirectory`
- 预先 `NativeLibrary.Load` 完整路径的 `SSO_dat.dll`
- 把 `SSO_dat.dll` 复制到 `%LOCALAPPDATA%\mi_login\`

对照 MiService 自己的日志，它是能跑通全流程的：

```
sso_dat.cpp, load pass token
_checkValidation, b = 1
utils_windows_account.cpp, GetAccountSID2 … sid2: S-1-5-21-…
LoadAccountGuid … AcquireGuid, b=1, guid=…
sso_dat.cpp, load pass token, b = 1, uid=…, passToken=303(V1:…)
miaccount_sso::GetUserId, b=1, userid=…
miaccount_sso::IsLogin, b=1
miaccount_sso::GetUserInfo, b=1, userInfoSize=1402, {"da…":0}
```

差别在于：MiService 是「被 SDK 认可的宿主」（SID 校验、dat 库自加载、日志目录都由它配置好），
外部进程只拿到「无状态」的那几个 getter。

## 4. 完整方法面（供以后版本升级时对比）

`SSO_SDK.dll` 导出 44 个，账号相关骨架：

- 读：`IsLogin`、`GetUserId`、`GetCUserId`、`GetUserInfo`、`GetServiceToken`、`GetServiceTokenExtra`、
  `GetAuthInfo`、`GetUserBaseInfo`、`CheckValidityOfPasstoken`
- 写：`SetPasstoken`、`SetServiceToken`、`SetUserInfo`、`SetAccountInfo`、`InvalidateServiceToken`、`Logout`
- 刷新：`RefreshServiceToken*`、`RefreshAuthInfo*`、`RefreshAccountInfo`
- 登录 UI：`ShowLoginWindow(callback, …)`
- 环境：`GetDatPath`、`SetDatName`、`GetSID`、`GetGUID`、`GetDeviceId`、`GetSDKVersion`、`InitLog`

`MiAccount.dll`（10 个，回调式高层封装）：`Login`、`Logout`、`GetUserInfo`、`GetAccountInfo`、
`GetAuthInfo`、`RefreshLocalToken`、`RefreshAuthInfo`、`SaveAccoutInfo`、`SetAesOriginalKey`、`SetLogger`。

`MiSmartShareDLL.dll` 里的 protobuf 契约（29 条），账号部分：
`AccountInfo`、`UserInfo`、`AuthInfo`、`CUserIdInfo`、`LogonInfo`、`SecurityInfo`、
`ServicToken`、`RefreshServicToken`、`RefreshServiceTokenByUrl`、`SetAccountInfo`、`Login`、`Logout`
各一对 `Request` / `Response`。

宿主侧日志串（可作字段参考）：

```
[Account] GetUserInfo success token: %v, id: %v, name: %v, icon: %v, icon_path: %v
```

即宿主内部**确实能拿到 token / id / name / icon**，只是没有暴露成 `smartshare.*` RPC。

## 5. 相关管道

`MiSmartShareDLL.dll` 里出现 6 个管道名，`B582BD8E-…` 是 SSO 那条（本机运行中）：

```
\\.\pipe\B582BD8E-707D-4B6A-A7DF-15819DB2C13C   ← MiService SSO
\\.\pipe\0CFC131D-4331-42F1-B393-E3FC05DE248F
\\.\pipe\0FA96678-709D-4D40-956C-845A144CE3CE
\\.\pipe\FA3B0A48-272C-4D35-945D-352C7D97BF93
\\.\pipe\midrop_share_data
\\.\pipe\updater
```

**账号链路不走共享内存**（2026-11-18 核对导入表与符号）：`MiSmartShareDLL.dll` 里的账号客户端是
`sso::SSOClientPipeHandler`，走 `B582BD8E-…` 命名管道 + `aiot.proto` 的 protobuf；MiService 内部
`SSO_SDK.dll` 是同进程加载。全目录里只有 `OpenFileMappingW` / `MapViewOfFile`（`HandleMiDropFileMapping`，
失败日志 `[midrop] open file mapping failed`）与 `CreateFileMappingA`（`MiPCAudio`），属于互传文件 /
音频的数据缓冲区，不含账号凭据。所以不存在「从共享内存读账号」的旁路；剩下的入口只有
pipe + protobuf（重写协议，不做）与 x86 的 SSO SDK（外部进程受限，见 §3）。

## 6. MiHome 的同等实现

不碰 SSO（属于「原生编解码重写」禁区，见 AGENTS.md §1）。账号走两条链路，**首选是电脑管家
WPF 外壳自己那条**：

### 6.1 首选：`mi_pc_business_thrift` 的 `get_login_info`

反编译 `XiaomiPCManager2.Services.AccountService`（`XiaomiPCManager.dll`，.NET 8 WPF）得到：

```csharp
using UiBusinessRpcClient rpc = new("mi_pc_business_thrift");
ParseLoginInfo(await rpc.InvokeJsonAsync("get_login_info", "{}", ct));
```

- 服务契约 `Mi.Pc.Thrift.UiBusiness`，只有一个业务方法
  `InvokeJson(method, requestJson) -> string`，另有两个回调注册方法；
- 传输是 Apache Thrift **TBinaryProtocol + 命名管道**（`NamedPipeClientStream`，无前后缀），
  与 `xpm2_mi_smart_share_host_thrift_v1` 同一套编解码；
- 回包：`{code, data:{is_login, user_name, user_icon|icon, user_id}}`，`is_login` 兼容
  `bool` / `0|1` / `"true"|"1"`，`code` 非 0 视为失败，未登录时三个资料字段置空。

本机 2026-11-17 实测（`XiaomiHost.exe` 启动后）：

```
IsHostAvailable = True（13 ms）
IsLoggedIn = True
NickName  = lytree
AvatarUrl = https://cdn.cnbj1.fds.api.mi-img.com/user-avatar/0e9380b1-….jpg
UserId    = 2218394416        ← 与米家 auth.json 的 userId 一致
```

**服务端链路**：普通权限启动 `XiaomiHost.exe` 即可，它会连带拉起 `XiaomiPcHost.exe`
（后者才是管道服务端）；两个进程都起来后管道才存在。计划任务 `XiaomiPCHostTask` 用
`XiaomiPcHost.exe --startup`（`HighestAvailable`）只是开机自启方式，不影响手工拉起。

### 6.2 降级：Thrift 宿主的 `interconnect.getAccountStatus`

管家没运行时用这条，只有登录态与 uid：

| 电脑管家 | MiHome 实现 |
| --- | --- |
| `miAccount.getLoginStatus`（部分版本给 `loggedIn`） | `XpmInterconnectCaller.AccountAsync` 第一跳 |
| `devicepin.getPinnedDevices` 的 `currentAccountId` | 同一个方法第二跳 → `AccountStatus.UserId` |
| `MiAccountMgr::GetUserInfo`（token/name/icon） | 走 §6.1 那条链路补齐 |
| `OnMiServiceStateChanged` | 运行环境页的 `MiService` 状态行 |
| 登录态与 SID 绑定 | 每次会话实时读，不落盘 |

### 6.3 代码位置

| 层 | 文件 |
| --- | --- |
| 客户端 + 解析 | `src/MiHome.Interconnect/PcBusiness/PcBusinessAccountClient.cs` |
| 会话接线 | `src/MiHome.Desktop/Services/InterconnectSession.cs`（`GetPcAccountAsync`） |
| 界面 | `src/MiHome.Desktop/ViewModels/InterconnectEnvironmentViewModel.cs`（`ApplyAccountAsync`） |
| 测试 | `tests/MiHome.Tests/PcBusinessAccountTests.cs`（含命名管道往返） |

默认**不主动拉起** `XiaomiHost.exe`：它会连带拉起管家主程序，副作用比 `MiSmartShareHost`
大得多（后者空闲自退）。管道不在时直接降级。

### 6.4 登录入口与「禁止网页登录」结论（2026-11-18 实测）

`mi_pc_business_thrift` 上还有 `request_login` / `request_logout`（反编译
`XiaomiPCManager2.Services.AccountService` 得到，`request_login` 超时 3 分钟）。实测调用
`request_login` 后拉起的是**独立进程**：

```
C:\Program Files (x86)\Timi Personal Computing\MiService\4.1.1.726\MiUserLogon.exe /Login /LoginUrl
窗口标题「账号登录」，CEF 内核（libcef.dll + SSO_cef.dll）
```

即：它不会打开管家 UI，但仍是 CEF 网页登录窗。`MiSmartShareHost.exe` 也注册了
`smartshare.miAccount.getLoginStatus` / `login` / `logout` / `openWebsite`，其中 `login` 内部同样
落到 SSO 登录窗（`aiot.proto.LoginRequest.urlparam` → `MiUserLogon` 的 `LoginUrl`）。

**登录这个环节允许使用网页，但只用官方那个窗**（用户 2026-11-18 决策）：

- MiHome 不内嵌 WebView、不做登录页，只调 `request_login` 让官方拉起 `MiUserLogon.exe`；
- 调用会**一直挂到窗口关闭 / 登录完成 / 官方 3 分钟超时**（实测：打开窗后 20 s 仍在等待，
  关窗后立即回包 `{"code":0,"data":{"cookies_valid":0,"is_login":0,…}}`），所以客户端给它
  210 s 超时（`PcBusinessAccountClient.RequestLoginAsync`），回包直接按 `get_login_info`
  同一套规则解析；
- 登录成功后 `get_login_info` 就有 `user_id` / 昵称 / 头像，互联设备列表随之恢复；
- 登录成功还会**自动刷新设备列表**：`InterconnectSession.RefreshDevicesAsync` 主动拉一次
  `deviceCenter.getDeviceList` 并广播 `DevicesChanged`（宿主不会在登录瞬间自己推列表事件），
  已打开的设备 / 互传 / 妙享桌面页立即按新账号刷新；拉取失败只降级成「设备列表未能刷新」，
  不回滚「已登录」这个结果；
- 不走 `smartshare.miAccount.login`：内部同样落 SSO 窗，但参数面不稳定；
- 米家凭据写进 SSO 仍然不做：`SSO_SDK` 是 x86，外部进程加载后 `SSO_dat.dll` 取不到
  （`g_hDatLib is null`，见 §3），MiService 的
  `aiot.proto.SetAccountInfoRequest{user_id,cuser_id,token}` 只在 `MiSmartShareDLL` 内部使用，
  没有暴露成 RPC；
- 因此账号统一是「同一个小米账号（uid）+ 两个独立登录动作」：米家云控制走米家扫码
  （`%APPDATA%\mihome\auth.json`），电脑管家走官方登录窗，两边凭据不共用。

## 7. 复现要点（升级版本时重跑）

1. 位数：`SSO_SDK.dll` 是 x86，必须用 32 位进程加载；桌面端 x64 不能直接 `DllImport`。
2. 依赖顺序：`SSO_log` → `SSO_json` → `SSO_curl` → `libcrypto-1_1` → `SSO_SDK`，全部按完整路径 `NativeLibrary.Load`。
3. 调用约定是 `__cdecl`（修饰名 `YA`），`wchar_t*` 用 `CharSet.Unicode` + `char[]`。
4. 先 `InitLog` 再看日志，否则读不到加载过程。
5. 只想确认版本 / 设备身份时，`GetSDKVersion` / `GetSID` / `GetGUID` / `GetDeviceId` / `GetDatPath`
   这几个不需要登录态，可直接用。
