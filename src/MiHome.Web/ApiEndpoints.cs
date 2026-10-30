using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MiHome.Web;

/// <summary>所有 HTTP 端点。前端只依赖这些 JSON 结构。</summary>
public static class ApiEndpoints
{
    private static readonly JsonSerializerOptions SseJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static void Map(WebApplication app)
    {
        MapAuth(app);
        MapSession(app);
        MapDevices(app);
        MapHistory(app);
        MapScenes(app);
        MapRules(app);
        MapEvents(app);
        MapNotifications(app);
        MapSettings(app);
    }

    // ---------------------------------------------------------------- 访问令牌

    private static void MapAuth(WebApplication app)
    {
        // 这三个不需要令牌：前端要靠它判断该不该显示输入框
        app.MapGet("/api/auth/status", (HttpContext context, AccessControl access) => Results.Ok(access.Status(context)));

        app.MapPost("/api/auth/login", (LoginRequest? request, HttpContext context, AccessControl access, AccessThrottle throttle) =>
        {
            var source = context.Connection.RemoteIpAddress?.ToString() ?? "local";
            var now = DateTimeOffset.UtcNow;

            if (throttle.Blocked(source, now))
            {
                return Results.Json(new { error = "尝试次数过多，请稍后再试", code = "throttled" }, statusCode: 429);
            }

            if (!access.Required)
            {
                return Results.Ok(new { ok = true, required = false });
            }

            if (!access.Matches(request?.Token))
            {
                throttle.RecordFailure(source, now);
                return Results.Json(new { error = "访问令牌不正确", code = "invalid_token" }, statusCode: 401);
            }

            throttle.Reset(source);
            access.SignIn(context);
            return Results.Ok(new { ok = true, required = true });
        });

        app.MapPost("/api/auth/logout", (HttpContext context, AccessControl access) =>
        {
            access.SignOut(context);
            return Results.Ok(new { ok = true });
        });
    }

    // ---------------------------------------------------------------- 会话

    private static void MapSession(WebApplication app)
    {
        app.MapGet("/api/session", (PlatformService platform) => Results.Ok(platform.GetSession()));

        app.MapPost("/api/session/qr", (LoginManager login, CancellationToken ct) => Guard(async () =>
            Results.Ok(await login.StartAsync(ct))));

        app.MapGet("/api/session/qr/{id}", (string id, LoginManager login) => Results.Ok(login.Poll(id)));

        app.MapPost("/api/session/logout", async (PlatformService platform) =>
        {
            platform.Logout();
            await Task.CompletedTask;
            return Results.Ok(platform.GetSession());
        });

        app.MapPost("/api/session/refresh", (PlatformService platform, CancellationToken ct) => Guard(async () =>
        {
            await platform.EnsureLoadedAsync(force: true, ct);
            return Results.Ok(platform.GetSession());
        }));
    }

    // ---------------------------------------------------------------- 设备

    private static void MapDevices(WebApplication app)
    {
        app.MapGet("/api/overview", (PlatformService platform, RuleEngine rules, CancellationToken ct) => Guard(async () =>
        {
            await platform.EnsureLoadedAsync(cancellationToken: ct);
            var cards = await platform.GetCardsAsync(refreshValues: false, ct);

            IReadOnlyList<SceneDto> scenes;
            try
            {
                scenes = await platform.GetScenesAsync(force: false, ct);
            }
            catch (PlatformException)
            {
                scenes = Array.Empty<SceneDto>();
            }

            var homes = platform.Devices
                .GroupBy(d => d.HomeId ?? string.Empty)
                .Select(g => new HomeDto(
                    g.Key.Length == 0 ? null : g.Key,
                    g.Key.Length == 0 ? "未分组" : platform.DescribeHome(g.Key),
                    g.Count(),
                    g.Count(d => d.IsOnline != false)))
                .ToList();

            var rooms = cards
                .Select(c => c.Room)
                .Where(r => !string.IsNullOrWhiteSpace(r))
                .Distinct(StringComparer.Ordinal)
                .Count();

            var allRules = rules.Rules;
            var gateway = platform.DiagnosticsGateway();

            return Results.Ok(new OverviewDto(
                Devices: cards.Count,
                Online: cards.Count(c => c.Online),
                Favorites: cards.Count(c => c.Favorite && !c.Hidden),
                Scenes: scenes.Count,
                LocalScenes: scenes.Count(s => s.Local),
                Rules: allRules.Count,
                EnabledRules: allRules.Count(r => r.Enabled),
                Rooms: rooms,
                Gateway: gateway,
                Homes: homes,
                Cards: cards.Where(c => !c.Hidden).ToList(),
                RecentEvents: platform.Hub.Recent(30),
                RecentRuns: rules.RecentRuns(8)));
        }));

        app.MapGet("/api/devices", (PlatformService platform, bool? values, CancellationToken ct) => Guard(async () =>
            Results.Ok(await platform.GetCardsAsync(values == true, ct))));

        app.MapPost("/api/devices/values", (ReadValuesRequest request, PlatformService platform, CancellationToken ct) => Guard(async () =>
            Results.Ok(await platform.ReadValuesAsync(request.Dids, ct))));

        app.MapGet("/api/devices/{did}", (string did, bool? refresh, PlatformService platform, CancellationToken ct) => Guard(async () =>
            Results.Ok(await platform.GetPanelAsync(did, refresh == true, ct))));

        app.MapPost("/api/devices/{did}/properties", (string did, SetPropertyRequest request, PlatformService platform, CancellationToken ct) => Guard(async () =>
        {
            var value = Clr(request.Value);
            var result = await platform.SetPropertyAsync(did, request.Siid, request.Piid, value, ct);
            return Results.Ok(result);
        }));

        app.MapPost("/api/devices/{did}/actions", (string did, RunActionRequest request, PlatformService platform, CancellationToken ct) => Guard(async () =>
        {
            var args = request.Arguments?.Select(a => Clr(a)).ToList();
            var result = await platform.RunActionAsync(did, request.Siid, request.Aiid, args, ct);
            return Results.Ok(result);
        }));
    }

    // ---------------------------------------------------------------- 历史

    private static void MapHistory(WebApplication app)
    {
        // hours 与 max 都在服务端夹紧：前端传什么都不会把几十万个点拉给浏览器
        app.MapGet("/api/history/{did}", (string did, double? hours, int? max, HistoryService history, CancellationToken ct) => Guard(async () =>
            Results.Ok(await history.GetSeriesAsync(did, hours ?? 24, max ?? 180, ct))));

        // 导出的是原始采样行而不是曲线上的分桶平均值；CSV 自带 BOM，Excel 打开中文不乱码
        app.MapGet("/api/history/{did}/export", (string did, double? hours, HistoryService history, CancellationToken ct) => Guard(async () =>
        {
            var file = await history.ExportCsvAsync(did, hours ?? 24, ct);
            var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(file.Content);
            return Results.File(bytes, "text/csv; charset=utf-8", file.FileName);
        }));
    }

    // ---------------------------------------------------------------- 场景

    private static void MapScenes(WebApplication app)
    {
        app.MapGet("/api/scenes", (bool? refresh, PlatformService platform, CancellationToken ct) => Guard(async () =>
            Results.Ok(await platform.GetScenesAsync(refresh == true, ct))));

        app.MapPost("/api/scenes/{id}/run", (string id, RunSceneRequest? request, PlatformService platform, CancellationToken ct) => Guard(async () =>
        {
            var (success, name, channel, message) = await platform.RunSceneAsync(id, request?.PreferLocal ?? true, ct);
            return Results.Ok(new SceneRunDto(success, channel, message ?? (success ? $"{name ?? id} 已执行" : "执行失败")));
        }));
    }

    // ---------------------------------------------------------------- 自动化

    private static void MapRules(WebApplication app)
    {
        app.MapGet("/api/rules", (RuleEngine rules, PlatformService platform) =>
            Results.Ok(rules.Rules.Select(r => ToDto(r, platform)).ToList()));

        app.MapPost("/api/rules", (AutomationRule rule, RuleEngine rules, PlatformService platform) =>
        {
            var created = rules.Add(rule);
            return Results.Ok(ToDto(created, platform));
        });

        app.MapPut("/api/rules/{id}", (string id, AutomationRule rule, RuleEngine rules, PlatformService platform) =>
        {
            var updated = rules.Update(id, rule);
            return updated is null
                ? Results.Json(new { error = "规则不存在" }, statusCode: 404)
                : Results.Ok(ToDto(updated, platform));
        });

        app.MapDelete("/api/rules/{id}", (string id, RuleEngine rules) =>
            rules.Delete(id) ? Results.Ok(new { ok = true }) : Results.Json(new { error = "规则不存在" }, statusCode: 404));

        app.MapPost("/api/rules/{id}/toggle", (string id, ToggleRequest request, RuleEngine rules, PlatformService platform) =>
        {
            var updated = rules.SetEnabled(id, request.Enabled);
            return updated is null
                ? Results.Json(new { error = "规则不存在" }, statusCode: 404)
                : Results.Ok(ToDto(updated, platform));
        });

        app.MapPost("/api/rules/{id}/run", (string id, RuleEngine rules, PlatformService platform, CancellationToken ct) => Guard(async () =>
        {
            var rule = rules.Rules.FirstOrDefault(r => r.Id == id);
            if (rule is null)
            {
                return Results.Json(new { error = "规则不存在" }, statusCode: 404);
            }

            var run = await rules.RunAsync(rule, ct);
            return Results.Ok(run);
        }));
    }

    // ---------------------------------------------------------------- 事件

    private static void MapEvents(WebApplication app)
    {
        app.MapGet("/api/events", (int? limit, EventHub hub) => Results.Ok(hub.Recent(limit ?? 60)));

        app.MapGet("/api/events/stream", async (HttpContext context, EventHub hub) =>
        {
            context.Response.Headers.ContentType = "text/event-stream; charset=utf-8";
            context.Response.Headers.CacheControl = "no-cache";
            context.Response.Headers["X-Accel-Buffering"] = "no";

            using var writeLock = new SemaphoreSlim(1, 1);
            var cancelled = context.RequestAborted;

            async Task WriteAsync(string payload)
            {
                await writeLock.WaitAsync(cancelled).ConfigureAwait(false);
                try
                {
                    await context.Response.WriteAsync(payload, cancelled).ConfigureAwait(false);
                    await context.Response.Body.FlushAsync(cancelled).ConfigureAwait(false);
                }
                finally
                {
                    writeLock.Release();
                }
            }

            using var subscription = hub.Subscribe((e, _) => WriteAsync($"data: {JsonSerializer.Serialize(e, SseJson)}\n\n"));

            await WriteAsync(": connected\n\n").ConfigureAwait(false);

            try
            {
                while (!cancelled.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromSeconds(15), cancelled).ConfigureAwait(false);
                    await WriteAsync(": ping\n\n").ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // 客户端关闭
            }
        });
    }

    // ---------------------------------------------------------------- 通知

    private static void MapNotifications(WebApplication app)
    {
        app.MapGet("/api/notifications", (NotificationService notifications) =>
            Results.Ok(notifications.Snapshot()));

        app.MapPut("/api/notifications", (NotificationSettings settings, NotificationService notifications) =>
        {
            try
            {
                return Results.Ok(notifications.Update(settings));
            }
            catch (PlatformException ex)
            {
                return Results.Json(new { error = ex.Message }, statusCode: ex.StatusCode);
            }
        });

        // 测试消息绕过去重：连续点两次「发送测试」都应该真的发出
        app.MapPost("/api/notifications/test", async (NotificationService notifications) =>
            Results.Ok(await notifications.SendAsync(
                "测试消息",
                $"【米家】这是一条测试通知，来自 {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}。",
                isTest: true)));
    }

    // ---------------------------------------------------------------- 设置 / 诊断

    private static void MapSettings(WebApplication app)
    {
        app.MapPut("/api/customizations/{did}", (string did, CustomizationRequest request, PlatformService platform) =>
        {
            var updated = platform.Customizations.Update(did, item =>
            {
                if (request.Alias is not null)
                {
                    item.Alias = request.Alias;
                }

                if (request.Room is not null)
                {
                    item.Room = request.Room;
                }

                if (request.Favorite is { } favorite)
                {
                    item.Favorite = favorite;
                }

                if (request.Hidden is { } hidden)
                {
                    item.Hidden = hidden;
                }

                if (request.Order is { } order)
                {
                    item.Order = order;
                }

                if (request.ShowOnCard is { } show)
                {
                    item.ShowOnCard = show;
                }
            });

            return Results.Ok(updated);
        });

        app.MapDelete("/api/customizations/{did}", (string did, PlatformService platform) =>
            platform.Customizations.Remove(did) ? Results.Ok(new { ok = true }) : Results.Json(new { error = "没有自定义配置" }, statusCode: 404));

        app.MapGet("/api/customizations", (PlatformService platform) =>
            Results.Ok(platform.Customizations.Snapshot.Devices));

        app.MapGet("/api/diagnostics", (PlatformService platform, CancellationToken ct) => Guard(async () =>
            Results.Ok(await platform.GetDiagnosticsAsync(ct))));

        app.MapGet("/api/discover", (int? seconds, PlatformService platform, CancellationToken ct) => Guard(async () =>
        {
            var timeout = TimeSpan.FromSeconds(Math.Clamp(seconds ?? 4, 1, 15));
            return Results.Ok(await platform.DiscoverAsync(timeout, ct));
        }));
    }

    // ---------------------------------------------------------------- 辅助

    private static RuleDto ToDto(AutomationRule rule, PlatformService platform) => new(
        rule.Id,
        rule.Name,
        rule.Enabled,
        rule.TriggerType,
        rule.Did,
        rule.Did is null ? null : platform.DescribeDevice(rule.Did),
        rule.Property,
        rule.Operator,
        rule.Value is { } v ? RuleEngine.ToClr(v) : null,
        rule.Time,
        rule.Days,
        rule.Actions.Select(a => new RuleActionDto(
            a.Type,
            a.Did,
            a.Did is null ? null : platform.DescribeDevice(a.Did),
            a.Property,
            a.Value is { } av ? RuleEngine.ToClr(av) : null,
            a.SceneId,
            null,
            a.DelayMs)).ToList(),
        rule.CooldownSeconds,
        rule.LastResult,
        rule.LastRunAt);

    private static object? Clr(JsonElement element)
        => element.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? null : RuleEngine.ToClr(element);

    private static async Task<IResult> Guard(Func<Task<IResult>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (PlatformException ex)
        {
            return Results.Json(new { error = ex.Message }, statusCode: ex.StatusCode);
        }
        catch (OperationCanceledException)
        {
            return Results.Json(new { error = "请求已取消" }, statusCode: 499);
        }
        catch (Exception ex)
        {
            return Results.Json(new { error = ex.Message }, statusCode: 500);
        }
    }

    /// <summary>访问令牌登录请求。</summary>
    public sealed record LoginRequest(string? Token);

    /// <summary>场景执行请求。</summary>
    public sealed record RunSceneRequest(bool PreferLocal = true);

    /// <summary>规则开关请求。</summary>
    public sealed record ToggleRequest(bool Enabled);

    /// <summary>设备自定义请求（只更新出现的字段）。</summary>
    public sealed record CustomizationRequest(
        string? Alias,
        string? Room,
        bool? Favorite,
        bool? Hidden,
        int? Order,
        bool? ShowOnCard);
}
