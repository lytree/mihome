# MiHome（小米互联桌面端）

纯 **Rust + GPUI** 实现的小米互联 Windows 桌面端，只承载**设备互联**能力：

- **小米互传**：文件 / 图片互传、选择器与拖拽发送、接收确认、取消、进度与传输列表
- **妙享桌面**：打开 / 激活 / 断开、返回键、控制栏与画面宿主
- **设备互联**：设备列表、扫码添加、切换 / 移除、能力位
- **跨设备剪贴板**：开关、托盘图标、全局快捷键、原生回读状态
- **运行环境**：小米互联服务检测、宿主与核心服务启停、防火墙入向放行、提权与官方卸载入口
- 另有通知中心、日志、主题 / 强调色、托盘与单实例、更新检查

后端直连本机安装的**小米互联服务（HyperConnect）原生宿主** `MiPcContinuity.exe`
（JSON-RPC over 命名管道）；找不到宿主时界面保持未连接并显示原因，不提供 Mock 数据。

## 目录结构

```
src/MiHome.Desktop.Gpui/   桌面端（Rust + GPUI）
  src/main.rs              入口：提权子命令 → 单实例 → 运行时 → 主窗口
  src/backend/             原生宿主 JSON-RPC 服务端、会话编排、互传 / 剪贴板 / 托盘 /
                           防火墙 / 环境探测 / 设置 / 通知 / 日志 / 更新
  src/ui/                  主窗口各页面、控制中心浮层、主题、通用控件、内嵌资源
  assets/                  字体（MiSans）、图标、背景、设备图（全部编译期内嵌）
  shaders/                 预编译着色器 .cso
tools/shader-build/        着色器构建工具
tools/make-icon.py         生成 mihome.ico
docs/                      历史设计与协议资料
```

## 构建与运行

需要 Rust stable（Windows 目标）与 .NET 无关环境：

```powershell
cargo build --release --manifest-path src/MiHome.Desktop.Gpui/Cargo.toml
cargo run --manifest-path src/MiHome.Desktop.Gpui/Cargo.toml
```

产物：`src/MiHome.Desktop.Gpui/target/x86_64-pc-windows-gnu/release/mihome.exe`（图标、字体、着色器已内嵌）。
运行要求：Windows 10 1809 或更高版本（x64），本机安装小米互联服务。
