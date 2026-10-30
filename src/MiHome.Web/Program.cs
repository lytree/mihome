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
builder.Services.AddSingleton(_ => new CustomizationStore(parsed.Options.ResolveDataDirectory()));
builder.Services.AddSingleton<EventHub>();
builder.Services.AddSingleton(_ => new NotificationService(parsed.Options.ResolveDataDirectory()));
builder.Services.AddSingleton<PlatformService>();
builder.Services.AddSingleton<RuleEngine>();
builder.Services.AddSingleton<LoginManager>();
builder.Services.AddSingleton<HistoryService>();

var app = builder.Build();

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
    var line = new string('─', 58);
    Console.WriteLine();
    Console.WriteLine(line);
    Console.WriteLine("  米家设备管理平台  MiHome Platform");
    Console.WriteLine(line);
    Console.WriteLine($"  地址      {options.Listen}");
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
