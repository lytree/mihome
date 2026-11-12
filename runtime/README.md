# runtime/ —— 已停用（2026-11-12）

这个目录曾用来放**随包**的 HyperConnect 原生运行时（`native-interconnect/win32`，约 194 MB 第三方二进制），
构建时复制进桌面端产物，让设备互联不依赖用户本机安装的小米互联服务。

## 现在不随包了

- `MiHome.Desktop.csproj` 里复制 `runtime/native-interconnect/win32/` 的 ItemGroup 已删除；
- `NativeHostLocator` 的 `bundled` 一级已删除，只按
  「设置里的路径 → 注册表 App Paths → 标准安装目录扫描」定位**系统安装**的 HyperConnect；
- 产物里不会再出现 `native-interconnect/`，`build.cs` 的 `PublishWindows` 会把它的回归当成构建失败。

## 为什么

1. 194 MB 第三方二进制不该跟着应用分发，版本还与用户装的 HyperConnect 各走各的；
2. `MiPcContinuity.exe` 是**进程级全局单实例**，随包副本和系统安装版同时存在时只会互相挤掉，
   表现为「拉起成功 → 20 秒后报没握手」。

## 本地残留

`runtime/native-interconnect/` 已于 2026-11-12 从工作区删除（`.gitignore` 仍保留忽略规则，防止误提交）。
**不要再把二进制放回来**：需要互联能力时，请在目标机安装小米互联服务（HyperConnect）。
