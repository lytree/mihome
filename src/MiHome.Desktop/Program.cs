using System.IO;
using AwAUI.Desktop;
using AwAUI.Platform;
using MiHome.Desktop;
using MiHome.Desktop.Services;

var cliArgs = Environment.GetCommandLineArgs();

// 提权进程：由「运行环境」页通过 runas 拉起的第二份 MiHome，只做一件事就退出。
// 必须放在单实例检查之前：它本来就该和主实例并存。
// ① 防火墙放行 / 清拦截 / 撤销放行（见 InterconnectFirewall）
if (InterconnectFirewall.TryRunFromCommandLine(cliArgs) is { } firewallExitCode)
{
    AppLog.Write($"提权防火墙操作结束（退出码 {firewallExitCode}）");
    Environment.Exit(firewallExitCode);
    return firewallExitCode;
}

// ② 互联核心服务的启动 / 停止（见 ElevatedServiceRunner）
if (ElevatedServiceRunner.TryRunFromCommandLine(cliArgs) is { } elevatedExitCode)
{
    AppLog.Write($"提权服务操作结束（退出码 {elevatedExitCode}）");
    Environment.Exit(elevatedExitCode);
    return elevatedExitCode;
}

// 提权重启实例：上一份进程还握着单实例锁、剪贴板热键与宿主管道，等它让出来再继续。
ElevatedRelaunch.WaitForPredecessor(cliArgs);

// 设置要在单实例检查之前读：默认提权开关决定这次启动是不是要换成管理员实例。
var settings = SettingsStore.Load();

if (settings.RunElevated && !ElevatedServiceRunner.IsElevated())
{
    if (ElevatedRelaunch.TryStart(out _))
    {
        AppLog.Write("默认以管理员权限运行：已拉起管理员实例，本进程退出");
        return 0;
    }

    AppLog.Warn("默认提权没有生效（已取消 UAC 或拉起失败），本次按普通权限启动");
}

// 单实例：第二个实例抢不到剪贴板热键（1409），还会撞上宿主单实例。
if (!MiHome.Desktop.Services.SingleInstanceGuard.TryAcquire())
{
    AppLog.Write("已有小米互联桌面端在运行：本次启动退出");
    return 0;
}

ThemeService.ApplyInitial(settings.Theme);
AccentColorService.Apply(settings.AccentColor);

// 进程 AUMID 必须在任何窗口 / 通知之前设好，AwAUI 通知服务按它找开始菜单快捷方式
MiHome.Desktop.Services.ToastRegistration.EnsureProcessAppUserModelId();

var platform = DesktopPlatform.Create();
var app = new App(platform, settings);
var builder = AwAppBuilder.Create()
    .UsePlatform(platform)
    .UseGpuRenderer(Array.IndexOf(cliArgs, "--software") < 0)
    .UseDefaultTextEngine()
    .ConfigureFonts(fonts =>
    {
        var fontDir = Path.Combine(AppContext.BaseDirectory, "Assets", "font");
        foreach (var file in new[] { "misans-regular.ttf", "misans-medium.ttf", "misans-demibold.ttf" })
        {
            var path = Path.Combine(fontDir, file);
            if (File.Exists(path))
            {
                fonts.RegisterFile(path);
            }
        }

        fonts.SetGenericFamily("sans-serif", "MiSans");
    })
    .UseStyleSheetFile(Path.Combine(AppContext.BaseDirectory, "Styles", "app.css"));

var exitCode = builder.RunApplication(app, cliArgs);
(platform as IDisposable)?.Dispose();
return exitCode;
