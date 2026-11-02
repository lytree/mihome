#:project ../src/MiHome.Interconnect/MiHome.Interconnect.csproj
// 随包 MiSmartShare 宿主的端到端自检：
// 定位随包宿主 → 拉起它 → 等 Thrift 管道 → 真调一次 smartshare.debug.ping 与设备列表。
//
// 用法（先跑一次发布，产物里才有 smartshare/）：
//   dotnet run build/build.cs -- --target=PublishDesktop
//   dotnet run tools/smoke-smartshare-bundled.cs -- artifacts/publish/desktop
//
// 退出码：0 全部通过；1 没找到随包宿主；2 管道没起来；3 ping 失败。
using MiHome.Interconnect.SmartShare;

var baseDir = args.Length > 0 ? args[0] : AppContext.BaseDirectory;

var bundled = SmartShareHostLocator.LocateBundled(baseDir);
Console.WriteLine($"[1] 随包宿主定位：{bundled ?? "（未找到）"}");
if (bundled is null)
{
    return 1;
}

using var launcher = new SmartShareHostLauncher(new SmartShareHostLauncherOptions
{
    BinaryPath = bundled,
    Log = message => Console.WriteLine("    " + message),
});

launcher.Start();
var ready = await launcher.WaitForPipeAsync(SmartShareProtocol.HostPipeName, 15_000);
Console.WriteLine($"[2] 管道就绪：{ready}（pid={launcher.ProcessId}）");
if (!ready)
{
    return 2;
}

await using var backend = new SmartShareBackend(new SmartShareBackendOptions
{
    Client = new SmartShareClientOptions { PipeName = SmartShareProtocol.HostPipeName },
    EnableCallbacks = false,
    ConnectTimeoutMs = 10_000,
});

var state = await backend.StartAsync();
Console.WriteLine($"[3] 后端状态：{state}");

var ping = await backend.PingAsync();
Console.WriteLine($"[4] smartshare.debug.ping → {ping}");

var devices = await backend.InvokeAsync(SmartShareMethods.ConnectionGetDeviceList);
Console.WriteLine($"[5] 设备列表返回：{(devices is null ? "null" : devices.ToJsonString())}");

return ping ? 0 : 3;
