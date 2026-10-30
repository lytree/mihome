using MiHome.Web;

var parsed = StartupOptions.Parse(args);
if (parsed.ShowHelp)
{
    StartupOptions.PrintHelp();
    return 0;
}

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = Array.Empty<string>(),
    ContentRootPath = AppContext.BaseDirectory,
});

builder.WebHost.UseUrls(parsed.Options.Listen);
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(console =>
{
    console.SingleLine = true;
    console.TimestampFormat = "HH:mm:ss ";
});
builder.Logging.SetMinimumLevel(parsed.Options.Verbose ? LogLevel.Debug : LogLevel.Information);
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

builder.Services.AddSingleton(parsed.Options);
AccessControl access;
try
{
    access = new AccessControl(parsed.Options);
}
catch (ArgumentException ex)
{
    Console.WriteLine($"参数错误：{ex.Message}");
    return 1;
}

builder.Services.AddSingleton(access);
builder.Services.AddSingleton(new AccessThrottle());
builder.Services.AddSingleton(_ => new CustomizationStore(parsed.Options.ResolveDataDirectory()));
builder.Services.AddSingleton<EventHub>();
builder.Services.AddSingleton(_ => new NotificationService(parsed.Options.ResolveDataDirectory()));
builder.Services.AddSingleton<PlatformService>();
builder.Services.AddSingleton<RuleEngine>();
builder.Services.AddSingleton<LoginManager>();
builder.Services.AddSingleton<HistoryService>();

var app = builder.Build();

// 鉴权在静态文件之前：接口一律先过令牌，页面本身放行给前端显示输入框
app.UseMiddleware<AccessMiddleware>();
app.UseDefaultFiles();
app.UseStaticFiles();
ApiEndpoints.Map(app);

// SPA 兜底：只有非 API 路径才回落到首页
app.MapFallback(async context =>
{
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        await context.Response.WriteAsJsonAsync(new { error = $"未知接口：{context.Request.Path}" });
        return;
    }

    context.Response.ContentType = "text/html; charset=utf-8";
    await context.Response.SendFileAsync(Path.Combine(app.Environment.ContentRootPath, "wwwroot", "index.html"));
});

// 后台预热：不阻塞监听，页面首屏自己会轮询加载状态
_ = Task.Run(async () =>
{
    try
    {
        // 先拿到采样服务：注册的是单例，解析一次才会真正启动定时器
        app.Services.GetRequiredService<HistoryService>();
        await app.Services.GetRequiredService<PlatformService>().EnsureLoadedAsync();
    }
    catch (Exception ex)
    {
        app.Logger.LogInformation("预热失败（稍后可由页面触发重新加载）：{Message}", ex.Message);
    }
});

Banner(parsed.Options, app);
app.Run();
return 0;

static void Banner(PlatformOptions options, WebApplication app)
{
    var session = app.Services.GetRequiredService<PlatformService>().GetSession();
    var access = app.Services.GetRequiredService<AccessControl>();
    var line = new string('─', 58);
    Console.WriteLine();
    Console.WriteLine(line);
    Console.WriteLine("  米家设备管理平台  MiHome Platform");
    Console.WriteLine(line);
    Console.WriteLine($"  地址      {options.Listen}");
    if (access.Required)
    {
        Console.WriteLine($"  访问令牌  {access.Token}");
        var url = RemoteUrl(options.Listen);
        if (url is not null)
        {
            Console.WriteLine($"  手机访问  {url}/?token={access.Token}");
        }
    }
    else if (options.DisableAuth && !access.LoopbackOnly)
    {
        Console.WriteLine("  ⚠ 访问控制  已用 --no-auth 关闭，任何能连上这个端口的人都能操作设备");
    }
    else
    {
        Console.WriteLine("  访问控制  仅本机（换成 --listen 0.0.0.0 会自动要求访问令牌）");
    }

    Console.WriteLine($"  数据目录  {session.DataDirectory}");
    Console.WriteLine($"  凭据文件  {session.AuthFile}");
    Console.WriteLine($"  登录状态  {(session.Demo ? "演示模式（示例设备）" : session.LoggedIn ? $"已登录（uid {session.UserId}）" : "未登录，请打开页面扫码")}");
    Console.WriteLine($"  历史曲线  {(options.EnableHistory ? $"{IntervalText(options.HistoryInterval)}采样一次，保留 {options.HistoryDays} 天" : "已关闭（--no-history）")}");
    if (!string.IsNullOrEmpty(session.AuthError))
    {
        Console.WriteLine($"  最近错误  {session.AuthError}");
    }

    Console.WriteLine(line);
    Console.WriteLine("  Ctrl+C 停止服务");
    Console.WriteLine();
}

static string IntervalText(TimeSpan interval)
    => interval.TotalSeconds < 60
        ? $"每 {interval.TotalSeconds:0} 秒"
        : interval.TotalMinutes < 60
            ? $"每 {interval.TotalMinutes:0.#} 分钟"
            : $"每 {interval.TotalHours:0.#} 小时";

// 监听 0.0.0.0 时，控制台里给一个手机真能打开的地址（第一块非回环网卡的 IPv4）
static string? RemoteUrl(string listen)
{
    var entry = listen
        .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .FirstOrDefault(e => !e.Contains("127.0.0.1", StringComparison.Ordinal) && !e.Contains("localhost", StringComparison.OrdinalIgnoreCase));

    if (entry is null || !Uri.TryCreate(entry, UriKind.Absolute, out var uri))
    {
        return null;
    }

    var wildcard = uri.Host is "0.0.0.0" or "::" or "[::]" or "*" or "+" or "[::+]";
    if (!wildcard)
    {
        return AccessControl.IsLoopbackHost(uri.Host) ? null : uri.GetLeftPart(UriPartial.Authority);
    }

    var ip = LocalIpv4();
    return ip is null ? null : $"{uri.Scheme}://{ip}:{uri.Port}";
}

static string? LocalIpv4()
{
    foreach (var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
    {
        if (nic.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up ||
            nic.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback)
        {
            continue;
        }

        foreach (var address in nic.GetIPProperties().UnicastAddresses)
        {
            if (address.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork &&
                !System.Net.IPAddress.IsLoopback(address.Address))
            {
                return address.Address.ToString();
            }
        }
    }

    return null;
}