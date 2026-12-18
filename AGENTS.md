# AGENTS.md

给 AI / Agent 的仓库级约定。动手前先读本文件；与需求冲突时，以本文件为准并向用户确认。

## 1. 仓库定位：只保留「设备互联」，全部 Rust 实现

本仓库**只保留设备互联桌面端**（小米互联服务 / 小米电脑管家「把两台设备连起来」的能力），
**桌面端是纯 Rust + GPUI 实现**，不包含任何 C# 项目（原 `MiHome.Core` / `MiHome.Ble` /
`MiHome.Interconnect` / `MiHome.Desktop` 与 `tests` 已删除）。

### 属于设备互联（可以做）

互联侧只保留 **4 项**能力：

1. **小米互传**：文件 / 图片互传、发送（选择器与拖拽）、接收确认、取消、进度与传输列表、热点直连
2. **妙享桌面**：打开 / 激活 / 断开、返回键、控制栏、画面宿主嵌入
3. **设备互联**：设备列表、扫码添加、切换 / 移除、能力位、设为常用
4. **跨设备剪贴板**：开关、托盘图标、快捷键、原生回读状态

支撑上述能力的协议与结构（都在 `src/MiHome.Desktop.Gpui/src/backend/`）：
帧编解码、JSON-RPC 服务端 / 客户端、原生宿主拉起与定位、设备历史、进度归一化。

运行环境管理（`运行环境` 页）：

- 检测小米互联服务的宿主（`MiPcContinuity.exe`）与常驻服务（`micont_service`、`MiService`、
  `MiPcContinuityService`）并提供一键刷新；运行管理只启动 / 停止核心服务与主机服务
  （`StartService` / `ControlService`，SYSTEM 服务需要管理员权限）；普通权限被拒时由界面按
  `runas` 再拉一份自身（`--elevated-service-op`）只做启停后退出，不另建提权 exe、不用
  PowerShell `Stop-Service`；清理只允许调用独立产品自带的官方卸载器（HyperConnect、AIService），
  不得删除安装目录、不得改服务注册。
- **防火墙入向放行**：入向流量按程序放行，存在入向「阻止」规则时阻止优先，必须先删规则。
  只读检测走 `HNetCfg.FwPolicy2`；增删规则只允许改三类：给 HyperConnect 宿主目录下的互联程序补
  一条名字带 `MiHome.NET 互联放行` 前缀的入向允许规则、删除指向这些程序的入向阻止规则、撤销本
  应用自己建的放行规则；不得改防火墙开关、不碰别人的规则、不用 `netsh` / PowerShell。
  提权同样按 `runas` 再拉一份自身（`--elevated-firewall-op allow|unblock|revoke|allow+unblock`）。
- **默认以管理员权限运行**：`AppSettings.run_elevated` 打开后启动时按 `runas` 拉起自身
  （`--elevated-restart --wait-pid <父 PID>`），父进程立刻退出、子进程等待父进程退出后再抢单实例锁。
  **不要把嵌入清单改成 `requireAdministrator`**：会让拖拽文件被 UIPI 拦掉，自启动也会弹 UAC。

### 不再实现的部分

- **米家设备控制**（云 API、MIoT-Spec、MQTT、BLE、场景等）已整体删除，不实现、不建占位。
- 系统工具（清理 / 加速、驱动管理、壁纸、ICC 校色、字幕、应用商店、OSD、屏保）
- 埋点与遥测（`onetrack`），与隐私优先定位冲突
- miclaw Agent 平台、原生编解码重写（H.264 等）、miIO 发现、独立浮层窗口（托盘控制中心除外）
- 互联 4 项之外的能力：平板协同、应用接续、通知镜像、低电量提醒、耳机与通话协作、NFC、
  分布式相机、SMB、屏幕扩展、屏幕镜像、键鼠共享、云相册 / 云笔记
- 本地 Web 控制台、CLI、MCP 项目

新增「不做」项时，追加到这里一句话原因，而不是只写在提交说明里。

## 2. 后端：只连小米互联服务（HyperConnect）原生宿主

- 宿主 `MiPcContinuity.exe` 的定位：注册表 `App Paths\MiPcContinuity.exe` → 标准目录扫描
  `%ProgramFiles%\MI\HyperConnect\<版本>`（取版本号最大的一个）。
- 管道名固定 `\\.\pipe\miclaw-interconnect-generic-<md5(用户名)>`；本端作 JSON-RPC **服务端**，
  等 `system.handshake`（clientName `continuity-runtime`）后反向调用 `interconnect.*`。
- **单实例冲突只按进程名判定**（`hyperConnect.exe` 在跑，或另有 `MiPcContinuity.exe`），不看路径。
  官方客户端在跑时宿主拉不起来，界面文案要求用户「退出官方客户端后再连接」。
- **找不到原生宿主时不回退进程内 Mock**，界面保持未连接并显示原因；不提供演示数据与 `--demo`。
- 账号态读取固定 `interconnect.getAccountStatus`（登录态 + uid），**不自建账号体系与登录页**，
  不复制 / 转存 / 解密小米账号凭据。
- 若设备列表为空，先确认本机小米互联服务是否已登录且宿主能连接，与本端代码无关。

## 3. 界面与代码约束

- **界面栈是 Rust + GPUI**（`src/MiHome.Desktop.Gpui`，`gpui` / `gpui_platform` 0.3.0）。
  主窗口 1160×756（48 顶栏 + 96 图标导航栏）+ 托盘控制中心浮层 328×568，MiSans 字体、
  强调色 `#3482FF`、卡片圆角 16。
- **无 WebView**：不引 WebView2、不内嵌浏览器、不走 JS 桥。
- 字体 / 图标 / 背景 / 预编译着色器（`.cso`）全部内嵌进二进制（`src/ui/assets.rs` 的
  `include_bytes!` 与 `icons!` 静态表），运行时不读外部资源文件；图标源文件在
  `src/MiHome.Desktop.Gpui/assets/`。改着色器后用 `tools/shader-build` 重新生成。
- 主题颜色集中在 `src/ui/theme.rs`，不要在各页面写死颜色；卡片与控件描边统一走
  `src/ui/widgets.rs` 的辅助函数。
- 托盘：`backend/tray.rs`（`Shell_NotifyIcon` + 独立消息线程）；单实例 / 自启动 / 提权重启在
  `backend/platform.rs`、`backend/elevated.rs`。
- 设置与通知落盘在 `%LOCALAPPDATA%\MiHome.NET`（`settings.json` / `notifications.json`），
  写文件走临时文件再替换，避免半份 JSON。
- 窗口默认按显示器工作区居中（`main.rs` 里 `Bounds::centered`）。

## 4. 构建

```powershell
cargo build --release --manifest-path src/MiHome.Desktop.Gpui/Cargo.toml
cargo build --manifest-path src/MiHome.Desktop.Gpui/Cargo.toml
cargo run --manifest-path src/MiHome.Desktop.Gpui/Cargo.toml
```

- 目标固定为 `x86_64-pc-windows-gnu` 并用 `rust-lld` 链接（`.cargo/config.toml` 已设 `[build] target`，
  需要 `rustup target add x86_64-pc-windows-gnu`）；产物在 `target/x86_64-pc-windows-gnu/release/mihome.exe`。
- 依赖从 `Cargo.lock` 锁定；发布走 `cargo build --release --locked`。
- CI / Release（`.github/workflows/ci.yml`、`release.yml`）只构建 Windows 运行包
  `mihome.exe`，产物目录 `artifacts/publish/desktop`；版本号与
  `src/MiHome.Desktop.Gpui/Cargo.toml` 保持一致，发版前先同步并更新 `CHANGELOG.md` 中文小节。
