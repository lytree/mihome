# 10 登录（账号 / SSO）链路

结论一句话：**电脑管家自己不做账号登录**。它只把 `request_login` 转成一次
`mi_pc_business_thrift` 上的 Thrift 调用，由 `XiaomiHost.exe` 加载的 `modules/svrc_adapter.dll`
→ `modules/svrc/SvrCModule.dll`（`sc::MiscModule`）里的账号客户端通过固定命名管道
`\\.\pipe\B582BD8E-707D-4B6A-A7DF-15819DB2C13C` 请求**独立安装的 MiService**
（`C:\Program Files (x86)\Timi Personal Computing\MiService\4.1.1.726`）。
真正的登录界面是 MiService 拉起的 `MiUserLogon.exe`（CEF 内嵌 `SSO_cef.dll`），
加载小米 SSO 网页 `https://sso.pc.mi.com/sts?…` 完成登录；令牌落在本机
`HKCU\Software\MI\Account` 与 `SSO_dat.dll` 的 `\mi_login\xx0.dat`，电脑管家只读结果。

## 10.1 链路图

```
[WPF 控制中心头像]                         [WebView2 React SPA 设置页「点击头像登录」]
XiaomiPCManager2.ControlCenter.             dist/static/js/main.js
  ViewModels/ControlCenterViewModel            user slice: Fd("user/loginInfo") → B("get_login_info")
  .AvatarClickAsync → AccountService           login()/logout() → B("request_login"/"request_logout")
  .RequestLoginAsync                             R("register_login_changed", …) 常驻订阅
        │                                              │
        └──────────── XiaomiPCManager2.Services/AccountService.cs｜WebViewService.cs ────────────┐
                                       Thrift UiBusiness.InvokeJson(method, json)
                                       pipe = mi_pc_business_thrift（request_login 超时 3 min；
                                       普通 JS→svrc 10 s / 默认 5 s，AccountService 自身 8 s）
                                                        │
                                          XiaomiHost.exe（UiBusinessProcessor / ModuleManager）
                                           modules/ 扫描 → svrc_adapter.dll（CreateBusinessModule）
                                           → PreloadSvrcDll → modules/svrc/SvrCModule.dll
                                                        │
                                   sc::MiscModule::MiAccountLogin / GetLoginInfo / MiAccountLogout
                                   账号客户端（aiot protobuf + sso::SSOController）
                                   \\.\pipe\B582BD8E-707D-4B6A-A7DF-15819DB2C13C（客户端）
                                                        │
                                   MiService.exe（Windows 服务，Auto 启动）
                                   AIotExService.dll：CreateNamedPipe + HandleLogReq（服务端）
                                   ├─ passToken 有效 → 直接回 AccountInfo/UserInfo
                                   └─ 需要登录 → 拉起 MiUserLogon.exe /Login /LoginUrl …
                                                    （内嵌 CEF：SSO_cef.dll / SSO_Cef_Sub.exe）
                                                    → https://sso.pc.mi.com/sts?sign=…&sid=i.mi.com
                                                    → 收集 Cookie（passToken/cUserId/serviceToken/
                                                      ssecurity/deviceId/userId）
                                                    → SSO_dat.dll 写 \mi_login\xx0.dat
                                                    → HKCU\Software\MI\Account
                                                        │
                                   JSON 结果 {is_login, cookies_valid, user_id, user_name, user_icon}
                                                        │
              WPF：AccountService.ParseLoginInfo → LoginStateChanged → 头像/昵称
              SPA：1===is_login 判定 + register_login_changed 推送
```

## 10.2 逐层证据

### 10.2.1 客户端触发（A：反编译源码）

| 位置 | 事实 |
| --- | --- |
| `XiaomiPCManager2.Services/AccountService.cs` | `RequestLoginAsync` 走 `new UiBusinessRpcClient("mi_pc_business_thrift").InvokeJsonAsync("request_login", "{}", …)`，超时 **3 min**；`GetLoginInfoAsync` 超时 **8 s**；`RequestLogoutAsync` 走 `request_logout` |
| 同上 `ParseLoginInfo` | 只认 `code==0`，从 `data`（或根）取 `is_login`（bool/int/long/字符串都兼容）、`user_name`、`user_icon`（缺省回退 `icon`）、`user_id`；**不解析 `cookies_valid`** |
| `XiaomiPCManager2.ControlCenter.ViewModels/ControlCenterViewModel.cs` | 头像点击 `AvatarClickAsync` → `RequestLoginAsync`；`ManageAccount` 打开 `https://account.xiaomi.com/`；`LogoutAsync` 只发布 `WebIntent.OpenLogoutConfirm(1011)`，实际登出由 SPA 调 `request_logout` |
| `XiaomiPCManager2.WebView/JsMethodDefine.cs` | 登录相关桥方法常量：`set_login_cookies` / `delete_login_cookies` / `request_login` / `request_logout` / `register_login_changed` / `get_login_info` |
| `XiaomiPCManager2.Services/WebViewService.cs` | 非 `smartshare.*` 的 JS 方法一律走 `mi_pc_business_thrift`；`request_login` 单独给 `LoginRpcTimeout = 3 min`；`register_login_changed` 以 `queryId=-1` 的回调转发到 `AccountService.HandleLoginStateChanged` |
| `XiaomiPCManager2.Interop/SvrcLegacyMethodRegistry.cs` | 151 个「svrc 方法」白名单含 `request_login`/`request_logout`/`get_login_info`/`register_login_changed`；`CallbackSubscriptions` 45 项含 `register_login_changed`、`set_login_cookies`、`delete_login_cookies` |
| `XiaomiPCManager2.Interop/UiBusinessCallbackServer.cs` | 反向回调是本地 Thrift 服务：管道 `mi_pc_ui_business_callback_thrift_{pid}_{nonce}`，带 `callbackToken` 校验；XiaomiHost 用 `InvokeJson(method, req)` 推事件，`BusinessEventHandler` 再分派给 `WebViewService` |
| `XiaomiPCManager2.Services/WebViewService.cs` `HandleCookiesEvent` | `set_login_cookies` 只往 WebView2 Cookie 里写 **客服/反馈页** 用的 `serviceToken`(`chat.kefu.mi.com`) 与 `cUserId`(`.mi.com`)，不是主登录会话 |

前端（`6.0.0.39/dist/static/js/main.js`，A）：

- 用户模型 `{is_login:0, cookies_valid:0, user_id:"", user_name:"", user_icon:""}`；
- `Fd = createAsyncThunk("user/loginInfo", () => B("get_login_info"))`；
- `login()`：`B("request_login")` → `1===r.is_login` 才更新并上报 `LoginSuccess` 埋点；
  `logout()`：`B("request_logout")` → `0===is_login` 才清空用户态；
- 设置页账号卡片：未登录文案「点击头像登录」，`loginLoading` 期间显示 loading；
- `register_login_changed` 注册为常驻回调（`R(...)`），收到推送后 `updateUserInfo`。

> 电脑管家根目录**没有**登录窗口：39 个主程序 XAML 里没有 `Login*/Account*` 页面，
> 也没有 `SSO_*`/`MiAccount*` 二进制。`dist/static/media/user-login.png` 只是设置页插图。

### 10.2.2 原生宿主与模块（B：字符串/符号）

| 二进制 | 命中 |
| --- | --- |
| `XiaomiHost.exe` | `mi_pc_business_thrift`（ASCII）； `UiBusinessProcessor`（Thrift 服务端）；`ModuleManager::LoadAllFromDirectory`、`CreateBusinessModule`、`[business] module loaded: name={} module_file={} methods={}` —— 启动时扫描 `modules/` 下 DLL 并按「模块 + 方法表」路由 |
| `modules/svrc_adapter.dll` | `[svrc] PreloadSvrcDll`、`refuse to load SvrCModule.dll`、`CreateBusinessModule`、`ModuleFactory@sc` RTTI；方法表里成组出现 `register_login_changed` / `set_login_cookies` / `delete_login_cookies` / `request_login` / `request_logout` |
| `modules/svrc/SvrCModule.dll` | `request_login` / `request_logout` / `register_login_changed` / `get_login_info` / `set_login_cookies` / `delete_login_cookies`（`0x010eb3d0` 起的方法名表）；`sc::MiscModule::Execute(...)`；`sc::MiscModule::MiAccountLogin/Logout/GetLoginInfo` 的 lambda RTTI（回调签名 `GetAccountInfoResult + std::wstring + LocalAccountInfo/UserInfo`）；`[Test AccountLogin Start/Success/False]`；JSON 键 `is_login` / `cookies_valid` / `user_id` / `user_name` / `user_icon` |

即：**`request_login` 的实现就在 `SvrCModule.dll` 的 `MiscModule`**，
宿主 `XiaomiHost.exe` 只负责 Thrift 收发与模块路由。

### 10.2.3 账号客户端 → MiService（B）

`SvrCModule.dll` 内是 TimiSDK 的账号/SSO 客户端（构建路径
`third_party\TimiSDK\src\SvrCModule`，`Sources\ClientPipeManager.cpp` / `IPCAsync.cpp`）：

| 证据 | 内容 |
| --- | --- |
| 管道 | `\\.\pipe\B582BD8E-707D-4B6A-A7DF-15819DB2C13C`（UTF-16，`SvrCModule.dll` 偏移 `0x013684b0`） |
| 账号缓存键 | `user_id` / `cuser_id` / `cuser_key` / `pass_token` / `local_token` / `local_token_timestamp` / `service_token` / `auth_token` / `auth_refresh_token` / `nickname` / `icon` / `windows_user_name`，注册表根 `Software\MI\Account` |
| SSO 端点 | `https://sso.pc.mi.com/`、`sso/profile`、`sso/convent/token`、`sso/c/r`、`sso/logout`、`tk/get`、`tk/save`、`tk/refresh`（`0x013682c8` 起）；`pcsso` |
| 协议 | `aiot.proto.LoginRequest/LoginResponse`、`AccountInfoRequest/Response`、`UserInfoRequest/Response`、`LogoutRequest/Response`、`AuthInfoRequest/Response`、`RefreshAuthInfo*`、`ServicToken*`、`CUserIdInfo*`、`LogonInfo*`、`SecurityInfo*`、`DeviceId*`、`SetAccountInfo*` |
| RTTI | `sso::SSOController` / `sso::ISSOController` / `sso::SSOClientPipeHandler` |
| 其它 | `[GetLoginInfo]Login success`、`[GetLoginInfo]Login failed, result:`、`PerformLogoutCloudAcc failed`、`fresh feedback servicetoken`（`FreshFeedbacktoken` 会顺带刷新客服 token） |

### 10.2.4 MiService 侧（A/B：另一产品的二进制，本机已装）

`MiService` 是独立产品/服务（`MiService.exe`，Windows 服务 `MiService`，Auto），
电脑管家安装根目录自带 `MiService2_Setup.exe`（271,356,768 B）并暴露
`get_mi_service_status` / `register_mi_service_status_change` / `repair_mi_service` 三个方法。

| 二进制 | 证据（UTF-16/ASCII 字符串） |
| --- | --- |
| `MiService.exe` | `LoadLibraryExW` 加载 `AIotExService.dll` 与 `SSO_SDK.dll`（账号服务宿主） |
| `AIotExService.dll` | `\\.\pipe\B582BD8E-…`（`0x0005f488`）+ `CreateNamedPipe:%s Success!` / `server pipe start:%d` → **管道服务端**；`HandleLogReq`：`IsServiceTokenValid` → `[AIOT] HandleLogReq ,appid=%d, call logonexe` → `\MiUserLogon.exe` + `/Login /LoginUrl `（另有 `\MiAccountBroker.exe` + `/Login`）；`USER LOGON SUCCESS! [%s:%s]` / `FAIL`；`ActiveLoginWnd`；`SetPasstoken`；`miaccount_sso::Logout`；`GetServiceToken` / `RefreshServicetoken` / `GetAuthInfo_` / `GetUserinfo` / `cUserId` / `ssecurity` / `deviceId`；`\Icon\`（curl 下载头像）；`Software\MI\Account` 同款字段；`SOFTWARE\MI\MiService`（`login_app_id`、`pcsso`） |
| `MiUserLogon.exe` | 入参 `/Login`、`/LoginUrl`；导入 **`SSO_cef.dll` / `SSO_SDK.dll`**；PDB `TimiSDK\src\MiAccount\lib\x86\Release\MiUserLogon.pdb` → **登录窗口进程**（x86，CEF） |
| `SSO_cef.dll` / `SSO_Cef_Sub.exe` | `https://sso.pc.mi.com/sts?`（`0x001252b4`）、`https://sso-qa-01.pc.mi.com/sts?`、`pass/serviceLogin?`、`https://i.mi.com/`、`sign=mF32YtfY7XReThOa0pZzXhZXJ0U=`、`sid=`、`followup=`、`&callback=`、`&_json=true`；Cookie 键 `passToken` / `cUserId` / `deviceId` / `userId` / `serviceToken` / `ssecurity`；`Response_Dealer::SetCookie`、`LOGIN ---…passToken/serviceToken/authToken`、`SSO_LOGIN_MUTEX`、`\mi_login\xx.dat`、`sso_cef_cache`、`MyToolbarWnd`/`GoBack` |
| `MiAccountBroker.exe` | `miaccount::Login(callback(GetAccountInfoResult, wstring, LocalAccountInfo), …)`；窗口类 `MiAssitantLoginWnd` / `ActiveLoginWnd`；`sso.pc.mi.com` + `p/Login`；导入 `libcef.dll` + `MiAccount.dll` |
| `MiAccount.dll` | `LoginInfoApi:GetPassToken / RefreshPassToken / GetAuthToken / RefreshAuthTokenByPasstoken / Logout`；`MiAccountMgr::GetUserInfo`（按 passToken 或 serviceToken）；`Software\MI\Account` 字段 |
| `SSO_SDK.ini` | `datName=\mi_login\xx0.dat`；协议/隐私/帮助中心链接 `account.xiaomi.com/...` |
| `SSO_dat.dll` / `SSO_SDK.dll` | 加密落盘 `_LoadData/_SaveData/_LoadPassToken/_SavePassToken/DeleteDat_PassToken`；依赖 `SSO_curl.dll`/`SSO_json.dll`/`SSO_log.dll` |

运行期旁证（`08-dynamic/`）：服务 `MiService` 处于 `Running/Auto`；
`pipes-all-20261101-155916.txt` 同时存在 `B582BD8E-707D-4B6A-A7DF-15819DB2C13C` 与 `mi_pc_business_thrift`。

## 10.3 一次登录的时序（客户端视角）

1. 用户点头像（WPF 控制中心）或设置页账号卡片（SPA）→ `request_login`。
2. `UiBusinessRpcClient` 连接 `mi_pc_business_thrift`；`XiaomiHost.exe` 只做 Thrift 解包，
   按方法名路由到 svrc 模块。
3. `SvrCModule` 的账号客户端校验本地 `passToken`；有效则直接取 `AccountInfo/UserInfo`
   返回 `{is_login:1, cookies_valid, user_id, user_name, user_icon}`；无效才向 MiService 请求登录。
4. MiService `AIotExService` 拉起 `MiUserLogon.exe`（CEF）显示 `sso.pc.mi.com` 登录页；
   用户在该窗口完成登录（网页侧决定账号密码/扫码等具体方式）。
5. MiService 收集 Cookie、换取/刷新 `serviceToken`、写 `\mi_login\xx0.dat` 与
   `HKCU\Software\MI\Account`，回推 `LoginResponse`/`UserInfoResponse`。
6. `SvrCModule` 组装 JSON 返回；同时以 `register_login_changed` 事件向已订阅的回调推送。
7. 电脑管家：`AccountService.HandleLoginStateChanged` → `LoginStateChanged` →
   `ControlCenterViewModel.ApplyLoginStateAsync`（头像/昵称/登录态）；SPA 收到推送后更新 `userInfo`。
8. 登出：SPA 确认后 `request_logout` → `MiscModule::MiAccountLogout` → `miaccount_sso::Logout`
   → `sso/logout` + 清本地 token → `{is_login:0}`。

## 10.4 与 HyperConnect 2.0.3.566 的差异

| 项 | 电脑管家 6.0.0.39 | HyperConnect 2.0.3.566 |
| --- | --- | --- |
| 账号客户端 | 自带 `SvrCModule` 内 TimiSDK 账号/SSO 客户端（Thrift `request_login`） | `MiSSO.dll` 3.0.0.6 + `interconnect` 侧 `login`/`logout`/`syncAccount` |
| 登录 UI | **外置**：MiService 的 `MiUserLogon.exe`（CEF） | 自带 x86 CEF 登录栈：`SSO_cef.dll`、`SSO_Cef_Sub.exe`、`SSO_SDK/dat/json/log/curl.dll` |
| 账号存储 | 共用 `HKCU\Software\MI\Account` + `SSO_dat`（由 MiService 维护） | 自有 SSO 存储（同族 `SSO_dat` 机制） |

> 这也解释了 `04-diff/binary-matrix.csv` 里 PC 侧没有 `SSO_*`：电脑管家的登录 UI
> 从来不在自己安装目录里，而在 MiService 产品目录。

### 10.4.1 与本项目现有 `MiService` 管道客户端的关系

`B582BD8E-…` 这条管道在本项目里已经有一份实现：
`src/MiHome.Interconnect/Hosting/MiServicePipeProtocol.cs` + `MiServicePipeClient.cs`，
它移植自 HyperConnect 的 `miservice-pipe.ts`（`login_req`=字段 3 / `logout_req`=字段 11，
4 字节 0 前缀 + protobuf-lite），语义是**账号态通知**（把本进程登录/登出告诉 MiService）。

电脑管家这条链路是**同一条管道上的另一组消息**：请求/应答体是 `aiot.proto.LoginRequest`
（含 `urlparam`，即登录页 URL）/ `LoginResponse`、`AccountInfo*`、`UserInfo*`、`Logout*`、
`AuthInfo*`、`ServicToken*` 等，服务端在 `AIotExService.dll::HandleLogReq`。
两者共用服务端与管道，但消息类型/封装不同 —— 若要从本项目发起"真正的登录"，
需要在现有 `MiServicePipeProtocol` 之外补一套 aiot 请求编码，并先用动态抓包确认外层类型头。

## 10.5 未由静态证据闭环的点（建议动态复核）

| 项 | 现状 | 建议 |
| --- | --- | --- |
| 登录窗口的具体形态（账号密码 / 扫码 / 验证码） | 页面由远端 `sso.pc.mi.com/sts` 决定，静态只见 URL 与 Cookie 处理 | 干净账号点一次登录，截图/抓窗口类名 |
| `B582BD8E-…` 管道服务端 PID | 静态指向 `AIotExService.dll`（`CreateNamedPipe`），运行期管道存在但未取 owner | 用 `GetNamedPipeServerProcessId` 或 Procmon 复核（需允许碰在跑的服务） |
| `MiUserLogon` vs `MiAccountBroker` 的选择条件 | 两者都在 `AIotExService::HandleLogReq` 出现，分支条件未读汇编 | 用不同 `appid`/`login_app_id` 复现 |
| `cookies_valid` 语义 | SPA 模型有该字段，C# 侧不解析；SvrCModule 有该键 | 断网/清 Cookie 后观察取值 |
| MiService 未安装时的行为 | 电脑管家带 `MiService2_Setup.exe` 与 `repair_mi_service`，登录失败路径未实测 | 干净机卸载 MiService 后点登录，观察提示与静默安装 |
| `B582…` 上两种消息的封装/类型头 | 本项目已实现的 `login_req`（字段 3/11）与电脑管家 `aiot.proto.LoginRequest` 共用同一管道，外层类型头未读 | 用 Procmon/管道抓包对比两种帧，确定请求类型字段与分帧规则 |

## 10.6 复算

```powershell
# 登录相关字符串（PC 侧）
dotnet run _re/XiaomiPCManager/06-tools/strings.cs -- _re/XiaomiPCManager/02-native/strings `
    _re/XiaomiPCManager/6.0.0.39/modules/svrc/SvrCModule.dll `
    _re/XiaomiPCManager/6.0.0.39/modules/svrc_adapter.dll

# 账号管道 / 协议名 owner 扫描（MiService + modules）
dotnet run _re/XiaomiPCManager/06-tools/scan_keywords.cs -- `
    _re/XiaomiPCManager/08-static/login-pipe-owner-scan.csv `
    "miservice:C:\Program Files (x86)\Timi Personal Computing\MiService\4.1.1.726" `
    "svrc:_re/XiaomiPCManager/6.0.0.39/modules" `
    -- "B582BD8E-707D-4B6A-A7DF-15819DB2C13C" "request_login" "MiUserLogon.exe"

# MiService 登录组件字符串
dotnet run _re/XiaomiPCManager/06-tools/strings.cs -- _re/XiaomiPCManager/02-native/strings/miservice `
    "C:\Program Files (x86)\Timi Personal Computing\MiService\4.1.1.726\AIotExService.dll" `
    "C:\Program Files (x86)\Timi Personal Computing\MiService\4.1.1.726\MiUserLogon.exe" `
    "C:\Program Files (x86)\Timi Personal Computing\MiService\4.1.1.726\MiAccount.dll" `
    "C:\Program Files (x86)\Timi Personal Computing\MiService\4.1.1.726\SSO_cef.dll" `
    "C:\Program Files (x86)\Timi Personal Computing\MiService\4.1.1.726\MiAccountBroker.exe"
```
