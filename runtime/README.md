# runtime/ —— 随包原生运行时（不进仓库）

这个目录放**第三方原生二进制**，由构建时复制进桌面端产物，用来让设备互联不依赖用户本机安装的小米互联服务。

```
runtime/
└─ native-interconnect/
   └─ win32/              ← 从 HyperConnect 2.0.3.566 的 resources/native-interconnect/win32 整体复制
      ├─ MiPcContinuity.exe      ← 原生宿主入口（JSON-RPC over 命名管道）
      ├─ MiScreenShare.exe       ← 妙享桌面画面窗口（HWND 嵌入用）
      ├─ MiSmartShareDLL.dll     ← continuity_rpc_host + 适配器
      ├─ micont_rtm.dll / micontinuity_sdk.dll / micont_service.exe / …
      └─ Assets/ 等资源
```

## 怎么放

把 HyperConnect 安装目录下的 `resources/native-interconnect/win32` **整个目录**复制到
`runtime/native-interconnect/win32`（约 194 MB / 175 个文件，保持原样，不要只挑 exe）。

## 怎么生效

- `MiHome.Desktop.csproj`：该目录存在时按 `native-interconnect\win32\` 布局复制到 `bin/` 与 `publish/`；不存在整段跳过。
- `NativeHostLocator`：定位顺序为「设置里的路径 → **随包** → 注册表 App Paths → 标准目录扫描」，
  所以随包版本优先于本机安装版本，同一份产物在任何机器上跑同一个宿主。

## 注意

- **不要提交到 git**：这是小米的闭源二进制，`.gitignore` 已忽略 `runtime/native-interconnect/`。
  分发时由构建产物（`artifacts/publish/windows/...`）承载，不随源码仓库走。
- 升级宿主 = 用新版本 HyperConnect 的同名目录整体替换；替换后跑一次
  `dotnet run --project src/MiHome.Desktop` 确认 `%LOCALAPPDATA%\MiHome.NET\logs` 里出现
  「定位原生宿主：… （随包）」且握手成功。
- 只放 HyperConnect 的运行时；电脑管家（`MiSmartShareHost.exe` / Thrift 栈）的二进制不放这里。
