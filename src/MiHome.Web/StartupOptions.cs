namespace MiHome.Web;

/// <summary>命令行参数解析结果。</summary>
public sealed record StartupOptions(PlatformOptions Options, bool ShowHelp)
{
    public static StartupOptions Parse(string[] args)
    {
        string? auth = null;
        string? data = null;
        var listen = "http://127.0.0.1:5080";
        var demo = false;
        var lan = true;
        var central = true;
        var push = true;
        var history = true;
        var historyInterval = TimeSpan.FromMinutes(5);
        var historyDays = 7;
        var verbose = false;
        string? token = null;
        var noAuth = false;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--auth":
                case "-a":
                    auth = Next(args, ref i);
                    break;
                case "--data":
                case "-d":
                    data = Next(args, ref i);
                    break;
                case "--listen":
                case "-l":
                    listen = Next(args, ref i) ?? listen;
                    break;
                case "--demo":
                    demo = true;
                    break;
                case "--no-lan":
                    lan = false;
                    break;
                case "--no-central":
                    central = false;
                    break;
                case "--no-push":
                    push = false;
                    break;
                case "--no-history":
                    history = false;
                    break;
                case "--history-interval":
                    if (int.TryParse(Next(args, ref i), out var seconds))
                    {
                        historyInterval = TimeSpan.FromSeconds(Math.Clamp(seconds, 10, 3600));
                    }

                    break;
                case "--history-days":
                    if (int.TryParse(Next(args, ref i), out var days))
                    {
                        historyDays = Math.Clamp(days, 1, 90);
                    }

                    break;
                case "--token":
                case "-t":
                    token = Next(args, ref i);
                    break;
                case "--no-auth":
                    noAuth = true;
                    break;
                case "--verbose":
                case "-v":
                    verbose = true;
                    break;
                case "--help":
                case "-h":
                    return new StartupOptions(new PlatformOptions(), true);
            }
        }

        return new StartupOptions(
            new PlatformOptions
            {
                AuthFile = auth,
                DataDirectory = data,
                Listen = listen,
                Demo = demo,
                AuthToken = token,
                DisableAuth = noAuth,
                EnableLan = lan,
                EnableCentral = central,
                EnablePush = push,
                EnableHistory = history,
                HistoryInterval = historyInterval,
                HistoryDays = historyDays,
                Verbose = verbose,
            },
            false);
    }

    public static void PrintHelp()
    {
        Console.WriteLine("""
        米家设备管理平台

        用法:
          dotnet run --project src/MiHome.Web -- [选项]

        选项:
          -a, --auth <path>     凭据文件（默认 %APPDATA%\mihome\auth.json）
          -d, --data <dir>      平台数据目录（自定义配置、自动化规则）
          -l, --listen <url>    监听地址（默认 http://127.0.0.1:5080）
              --demo            演示模式：内置示例设备，不访问米家云
          -t, --token <令牌>    访问令牌（默认按监听地址自动决定，见下）
              --no-auth         关闭访问令牌校验（对外监听时不建议）
              --no-lan          不装配局域网 miIO 通道
              --no-central      不装配中枢网关本地通道
              --no-push         不订阅设备推送（云 MQTT / 中枢网关）
              --no-history      不做历史采样（不生成趋势图数据）
              --history-interval <秒>  历史采样间隔（默认 300，范围 10–3600）
              --history-days <天>      历史保留天数（默认 7，范围 1–90）
          -v, --verbose         打印通道路由调试日志
          -h, --help            显示帮助

        说明:
          首次使用在页面扫码登录；已登录凭据会被核心库自动续期。
          云推送需要先在命令行执行 `mihome login --oauth`，中枢网关本地控制需要 `mihome central cert`。
          历史曲线按采样间隔写入「数据目录/history」，只保留数值型属性。

          访问令牌：
            只监听 127.0.0.1 / ::1 时不要求令牌；一旦监听 0.0.0.0 或局域网地址就自动启用，
            令牌首次生成后写入「数据目录/access.json」，下次启动复用。
            手机等设备第一次访问可以用 http://<地址>:5080/?token=<令牌> 打开，换取 Cookie 后自动跳转。
        """);
    }

    private static string? Next(string[] args, ref int index)
        => index + 1 < args.Length ? args[++index] : null;
}
