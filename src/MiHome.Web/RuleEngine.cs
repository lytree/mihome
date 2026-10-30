using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using MiHome.Json;

namespace MiHome.Web;

/// <summary>自动化规则（落地为 <c>rules.json</c>）。</summary>
public sealed class AutomationRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("n")[..8];

    public string Name { get; set; } = "未命名规则";

    public bool Enabled { get; set; } = true;

    /// <summary>触发方式：<c>property</c>（属性满足条件）、<c>schedule</c>（每天定时）、<c>manual</c>（仅手动）。</summary>
    public string TriggerType { get; set; } = "property";

    /// <summary>触发设备 did。</summary>
    public string? Did { get; set; }

    /// <summary>触发属性名（如 <c>motion</c>、<c>temperature</c>）。</summary>
    public string? Property { get; set; }

    /// <summary>比较方式：eq / ne / gt / gte / lt / lte / changed。</summary>
    public string Operator { get; set; } = "eq";

    /// <summary>比较目标值。</summary>
    public JsonElement? Value { get; set; }

    /// <summary>定时触发的时刻，<c>HH:mm</c>。</summary>
    public string? Time { get; set; }

    /// <summary>定时触发的星期（0=周日，1..6=周一..周六）；空表示每天。</summary>
    public List<int>? Days { get; set; }

    /// <summary>两次触发之间的最小间隔（秒）。</summary>
    public int CooldownSeconds { get; set; } = 5;

    public List<RuleAction> Actions { get; set; } = new();

    public DateTimeOffset? LastRunAt { get; set; }

    public string? LastResult { get; set; }
}

/// <summary>规则里的单个动作。</summary>
public sealed class RuleAction
{
    /// <summary><c>set</c> 写属性 / <c>scene</c> 执行场景 / <c>delay</c> 等待 / <c>notify</c> 只记日志。</summary>
    public string Type { get; set; } = "set";

    public string? Did { get; set; }

    public string? Property { get; set; }

    public JsonElement? Value { get; set; }

    public string? SceneId { get; set; }

    /// <summary>执行前的等待毫秒数（0 表示不等待）。</summary>
    public int DelayMs { get; set; }
}

/// <summary>
/// 自动化引擎：消费设备事件，匹配规则并串行执行动作。
/// </summary>
/// <remarks>
/// 只支持「单触发 + 动作链」这一层：条件判断交给属性的比较运算符，复杂编排仍应留在米家 App 里。
/// 规则之间不会级联到无限循环——同一条规则受冷却时间约束，且执行期间不会重入。
/// </remarks>
public sealed class RuleEngine : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _path;
    private readonly EventHub _hub;
    private readonly PlatformService _platform;
    private readonly NotificationService? _notifications;
    private readonly object _gate = new();
    private readonly List<AutomationRule> _rules = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastFired = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _running = new(StringComparer.Ordinal);
    private readonly LinkedList<RuleRunDto> _runs = new();
    private readonly IDisposable _subscription;
    private readonly Timer _timer;

    public RuleEngine(PlatformService platform, EventHub hub, NotificationService? notifications = null)
    {
        _platform = platform;
        _hub = hub;
        _notifications = notifications;
        _path = Path.Combine(platform.DataDirectory, "rules.json");
        Load();

        _subscription = _hub.Subscribe((e, _) =>
        {
            if (e.Kind == "PropertyChanged")
            {
                OnEvent(e);
            }

            return Task.CompletedTask;
        });

        // 定时触发器：20 秒粒度足够（定时场景误差不超过半分钟）
        _timer = new Timer(_ => OnTick(), null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20));
    }

    /// <summary>全部规则（按添加顺序）。</summary>
    public IReadOnlyList<AutomationRule> Rules
    {
        get
        {
            lock (_gate)
            {
                return _rules.ToArray();
            }
        }
    }

    /// <summary>最近执行记录（新→旧）。</summary>
    public IReadOnlyList<RuleRunDto> RecentRuns(int limit = 20)
    {
        lock (_gate)
        {
            return _runs.Take(Math.Clamp(limit, 1, 200)).ToArray();
        }
    }

    /// <summary>新增规则。</summary>
    public AutomationRule Add(AutomationRule rule)
    {
        if (string.IsNullOrWhiteSpace(rule.Id))
        {
            rule.Id = Guid.NewGuid().ToString("n")[..8];
        }

        lock (_gate)
        {
            _rules.Add(rule);
            Save();
        }

        return rule;
    }

    /// <summary>更新规则（按 id 覆盖）。</summary>
    public AutomationRule? Update(string id, AutomationRule rule)
    {
        lock (_gate)
        {
            var index = _rules.FindIndex(r => r.Id == id);
            if (index < 0)
            {
                return null;
            }

            rule.Id = id;
            _rules[index] = rule;
            Save();
            return rule;
        }
    }

    /// <summary>删除规则。</summary>
    public bool Delete(string id)
    {
        lock (_gate)
        {
            var removed = _rules.RemoveAll(r => r.Id == id) > 0;
            if (removed)
            {
                Save();
            }

            return removed;
        }
    }

    /// <summary>启用 / 停用规则。</summary>
    public AutomationRule? SetEnabled(string id, bool enabled)
    {
        lock (_gate)
        {
            var rule = _rules.FirstOrDefault(r => r.Id == id);
            if (rule is null)
            {
                return null;
            }

            rule.Enabled = enabled;
            Save();
            return rule;
        }
    }

    /// <summary>手动执行一条规则。</summary>
    public async Task<RuleRunDto> RunAsync(AutomationRule rule, CancellationToken cancellationToken = default)
    {
        var result = await ExecuteAsync(rule, "手动触发", cancellationToken).ConfigureAwait(false);
        rule.LastRunAt = result.At;
        rule.LastResult = result.Message;
        lock (_gate)
        {
            Save();
        }

        return result;
    }

    private void OnEvent(EventDto e)
    {
        foreach (var rule in Rules)
        {
            if (!rule.Enabled || rule.TriggerType != "property" || rule.Actions.Count == 0)
            {
                continue;
            }

            if (!string.Equals(rule.Did, e.Did, StringComparison.Ordinal))
            {
                continue;
            }

            if (!string.Equals(rule.Property, e.Property, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!Matches(e.Value, rule.Operator, rule.Value))
            {
                continue;
            }

            if (InCooldown(rule))
            {
                continue;
            }

            _ = ExecuteAsync(rule, $"{e.Label ?? e.Property} 触发", CancellationToken.None)
                .ContinueWith(t =>
                {
                    if (t.IsFaulted)
                    {
                        _hub.PublishNotice("rule", $"规则「{rule.Name}」执行异常：{t.Exception?.GetBaseException().Message}");
                    }
                }, TaskScheduler.Default);
        }
    }

    private void OnTick()
    {
        var now = DateTimeOffset.Now;
        foreach (var rule in Rules)
        {
            if (!rule.Enabled || rule.TriggerType != "schedule" || rule.Actions.Count == 0 || rule.Time is null)
            {
                continue;
            }

            if (!TimeOnly.TryParse(rule.Time, out var target))
            {
                continue;
            }

            if (now.Hour != target.Hour || now.Minute != target.Minute)
            {
                continue;
            }

            if (rule.Days is { Count: > 0 } days && !days.Contains((int)now.DayOfWeek))
            {
                continue;
            }

            if (rule.LastRunAt is { } last && last.LocalDateTime.Date == now.LocalDateTime.Date
                && last.LocalDateTime.Hour == now.Hour && last.LocalDateTime.Minute == now.Minute)
            {
                continue;
            }

            if (InCooldown(rule))
            {
                continue;
            }

            _ = ExecuteAsync(rule, $"定时 {rule.Time}", CancellationToken.None);
        }
    }

    private bool InCooldown(AutomationRule rule)
    {
        if (_lastFired.TryGetValue(rule.Id, out var last)
            && DateTimeOffset.UtcNow - last < TimeSpan.FromSeconds(Math.Max(1, rule.CooldownSeconds)))
        {
            return true;
        }

        return false;
    }

    private async Task<RuleRunDto> ExecuteAsync(AutomationRule rule, string reason, CancellationToken cancellationToken)
    {
        if (!_running.TryAdd(rule.Id, 0))
        {
            return Record(rule, false, "上一次执行尚未结束", reason);
        }

        _lastFired[rule.Id] = DateTimeOffset.UtcNow;
        var hasNotify = rule.Actions.Any(action => action.Type == "notify");
        try
        {
            var notes = new List<string>();
            foreach (var action in rule.Actions)
            {
                if (action.DelayMs > 0)
                {
                    await Task.Delay(Math.Min(action.DelayMs, 30_000), cancellationToken).ConfigureAwait(false);
                }

                switch (action.Type)
                {
                    case "set":
                    {
                        if (action.Did is null || action.Property is null)
                        {
                            notes.Add("跳过：写属性动作缺少设备或属性");
                            break;
                        }

                        var value = ToClr(action.Value);
                        await _platform.SetPropertyByNameAsync(action.Did, action.Property, value, cancellationToken)
                            .ConfigureAwait(false);
                        notes.Add($"{_platform.DescribeDevice(action.Did)}.{action.Property}={Format(value)}");
                        break;
                    }

                    case "scene":
                    {
                        if (action.SceneId is null)
                        {
                            notes.Add("跳过：场景动作缺少场景 id");
                            break;
                        }

                        var run = await _platform.RunSceneAsync(action.SceneId, preferLocal: true, cancellationToken)
                            .ConfigureAwait(false);
                        notes.Add($"场景 {run.Name ?? action.SceneId} {(run.Success ? "已执行" : "执行失败")}");
                        break;
                    }

                    case "delay":
                        break;

                    case "notify":
                        // 真正的发送放在动作链跑完之后：否则通知里只有「已命中」，没有「做了什么」
                        break;

                    default:
                        notes.Add($"未知动作 {action.Type}");
                        break;
                }
            }

            var message = notes.Count == 0
                ? hasNotify
                    ? $"{reason}：命中条件，没有其它动作"
                    : $"{reason}：没有可执行的动作"
                : string.Join("；", notes);

            var executed = Record(rule, true, message, reason);
            await NotifyAsync(rule, executed, reason, hasNotify).ConfigureAwait(false);
            return executed;
        }
        catch (Exception ex)
        {
            var failed = Record(rule, false, $"{reason}：{ex.Message}", reason);
            await NotifyAsync(rule, failed, reason, hasNotify).ConfigureAwait(false);
            return failed;
        }
        finally
        {
            _running.TryRemove(rule.Id, out _);
        }
    }

    /// <summary>规则里只要有一个 <c>notify</c> 动作，就在执行后按配置推送一条摘要。</summary>
    private async Task NotifyAsync(AutomationRule rule, RuleRunDto run, string reason, bool hasNotify)
    {
        if (_notifications is null || !hasNotify)
        {
            return;
        }

        // 「仅失败时通知」的规则成功执行后就安静地留在页面上
        if (string.Equals(_notifications.Settings.NotifyOn, "failure", StringComparison.OrdinalIgnoreCase)
            && run.Success)
        {
            return;
        }

        var text = CustomNotifyText(rule) is { } template
            ? template
                .Replace("{rule}", rule.Name, StringComparison.Ordinal)
                .Replace("{message}", run.Message, StringComparison.Ordinal)
                .Replace("{reason}", reason, StringComparison.Ordinal)
            : $"【米家】{rule.Name}\n{(run.Success ? "✓" : "✗")} {run.Message}\n触发：{reason}";

        try
        {
            var result = await _notifications.SendAsync(rule.Name, text).ConfigureAwait(false);
            _hub.PublishNotice("Notify", result.Ok
                ? $"「{rule.Name}」{result.Message}"
                : $"通知未发出：{result.Message}");
        }
        catch (Exception ex)
        {
            // 通知失败不能反过来影响规则本身，页面上留一条提示即可
            _hub.PublishNotice("Notify", $"通知发送异常：{ex.Message}");
        }
    }

    /// <summary>动作里写了字符串模板就用它，支持 <c>{rule}</c> / <c>{message}</c> / <c>{reason}</c>。</summary>
    private static string? CustomNotifyText(AutomationRule rule)
    {
        foreach (var action in rule.Actions)
        {
            if (action.Type != "notify"
                || action.Value is not { } value
                || value.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var text = value.GetString();
            if (!string.IsNullOrWhiteSpace(text))
            {
                return text;
            }
        }

        return null;
    }

    private RuleRunDto Record(AutomationRule rule, bool success, string message, string reason)
    {
        var dto = new RuleRunDto(rule.Id, rule.Name, success, message, DateTimeOffset.Now);
        lock (_gate)
        {
            _runs.AddFirst(dto);
            while (_runs.Count > 100)
            {
                _runs.RemoveLast();
            }

            var stored = _rules.FirstOrDefault(r => r.Id == rule.Id);
            if (stored is not null)
            {
                stored.LastRunAt = dto.At;
                stored.LastResult = message;
                Save();
            }
        }

        _hub.PublishNotice("Rule", $"{(success ? "✓" : "✗")} {rule.Name} · {message}");
        return dto;
    }

    /// <summary>按运算符比较实际值与期望值。</summary>
    public static bool Matches(object? actual, string op, JsonElement? expected)
    {
        if (string.Equals(op, "changed", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (expected is null || expected.Value.ValueKind == JsonValueKind.Null
            || expected.Value.ValueKind == JsonValueKind.Undefined)
        {
            return false;
        }

        var target = ToClr(expected);

        switch (op.ToLowerInvariant())
        {
            case "eq":
                return ValueEquals(actual, target);
            case "ne":
                return !ValueEquals(actual, target);
        }

        if (!TryNumber(actual, out var a) || !TryNumber(target, out var b))
        {
            return false;
        }

        return op.ToLowerInvariant() switch
        {
            "gt" => a > b,
            "gte" => a >= b,
            "lt" => a < b,
            "lte" => a <= b,
            _ => false,
        };
    }

    private static bool ValueEquals(object? actual, object? expected)
    {
        if (TryNumber(actual, out var a) && TryNumber(expected, out var b))
        {
            return Math.Abs(a - b) < 1e-9;
        }

        if (actual is bool ba && expected is bool bb)
        {
            return ba == bb;
        }

        return string.Equals(actual?.ToString(), expected?.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>把值当数值比较（布尔按 0/1，数字字符串也能解析）。</summary>
    public static bool TryNumber(object? value, out double number)
    {
        switch (value)
        {
            case null:
                number = 0;
                return false;
            case bool b:
                number = b ? 1 : 0;
                return true;
            case JsonElement { ValueKind: JsonValueKind.Number } element:
                return element.TryGetDouble(out number);
            case JsonElement { ValueKind: JsonValueKind.True }:
                number = 1;
                return true;
            case JsonElement { ValueKind: JsonValueKind.False }:
                number = 0;
                return true;
        }

        if (value is JsonElement { ValueKind: JsonValueKind.String } text)
        {
            return double.TryParse(text.GetString(), out number);
        }

        if (value is string s)
        {
            return double.TryParse(s, out number);
        }

        if (value is IConvertible)
        {
            try
            {
                number = Convert.ToDouble(value);
                return true;
            }
            catch
            {
                number = 0;
                return false;
            }
        }

        number = 0;
        return false;
    }

    /// <summary>把 JSON 值转成 CLR 值（写属性时用）。</summary>
    public static object? ToClr(JsonElement? element)
        => element is null ? null : JsonClr.ToClr(JsonNode.Parse(element.Value.GetRawText()));

    private static string Format(object? value) => value switch
    {
        null => "null",
        bool b => b ? "开" : "关",
        double d => d.ToString("0.##"),
        _ => value.ToString() ?? string.Empty,
    };

    private void Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return;
            }

            var rules = JsonSerializer.Deserialize<List<AutomationRule>>(File.ReadAllText(_path), JsonOptions);
            if (rules is { Count: > 0 })
            {
                _rules.AddRange(rules);
            }
        }
        catch (JsonException)
        {
            // 损坏的规则文件不应阻止平台启动
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_rules, JsonOptions));
            File.Move(temp, _path, overwrite: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _timer.Dispose();
        _subscription.Dispose();
    }
}
