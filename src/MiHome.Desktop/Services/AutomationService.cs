using MiHome.Spec;
using Microsoft.UI.Dispatching;

namespace MiHome.Desktop.Services;

/// <summary>
/// 自动化规则引擎：属性满足条件或每天到点触发，按顺序执行动作链。
/// </summary>
/// <remarks>
/// <para>只在应用运行期间生效（最小化到托盘也算）：关掉程序不会触发，界面上写清楚。</para>
/// <para>属性触发挂在设备推送 / 写回的 <see cref="DeviceHub.ValueChanged"/> 上，
/// 用冷却时间与「执行中」集合挡住自己触发自己打转。</para>
/// <para>动作失败不中断后续动作：批量控制时不该被一个失败打断，失败原因写进规则卡片。</para>
/// </remarks>
public sealed class AutomationService : IDisposable
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan LateTolerance = TimeSpan.FromMinutes(3);

    private readonly DeviceHub _hub;
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherQueueTimer _timer;
    private readonly WebhookNotifier _webhook = new();
    private readonly HashSet<string> _running = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    private bool _ticking;

    /// <summary>创建规则引擎。</summary>
    public AutomationService(DeviceHub hub, DispatcherQueue dispatcher)
    {
        _hub = hub;
        _dispatcher = dispatcher;

        _timer = dispatcher.CreateTimer();
        _timer.Interval = TickInterval;
        _timer.IsRepeating = true;
        _timer.Tick += async (_, _) => await TickAsync().ConfigureAwait(false);
    }

    /// <summary>需要提示给用户的提示（执行成功、失败、错过）：窗口内提示条与系统通知共用。</summary>
    public event Action<AppNotice>? Notified;

    /// <summary>规则执行完（无论成败）后触发，界面刷新列表。</summary>
    public event EventHandler? RulesChanged;

    /// <summary>规则列表（存在设置里，和设置页共用同一个设置库）。</summary>
    public List<AutomationRule> Rules => _hub.Settings.Automations;

    /// <summary>Webhook 配置。</summary>
    public WebhookSettings Webhook => _hub.Settings.Webhook;

    /// <summary>开始监听属性变化与定时。</summary>
    public void Start()
    {
        _hub.ValueChanged -= OnValueChanged;
        _hub.ValueChanged += OnValueChanged;

        if (!_timer.IsRunning)
        {
            _timer.Start();
        }
    }

    /// <summary>停止监听。</summary>
    public void Stop()
    {
        _hub.ValueChanged -= OnValueChanged;
        _timer.Stop();
    }

    /// <summary>手动试跑一条规则（不受冷却限制）。</summary>
    public Task<AutomationRun> RunNowAsync(AutomationRule rule)
        => RunAsync(rule, "手动执行", ignoreCooldown: true, CancellationToken.None);

    /// <summary>把规则改动落到设置文件，并通知界面刷新。</summary>
    public void Save()
    {
        SettingsStore.Save(_hub.Settings);
        RaiseRulesChanged();
    }

    /// <summary>发一条测试通知，绕过去重。</summary>
    public Task<WebhookResult> SendTestNotificationAsync()
        => _webhook.SendAsync(
            _hub.Settings.Webhook,
            "测试消息",
            $"【米家】这是一条测试通知，来自 {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}。",
            isTest: true);

    /// <summary>检查一次定时触发（测试与手动刷新也用它）。</summary>
    public async Task TickAsync(DateTimeOffset? now = null)
    {
        if (_ticking)
        {
            return;
        }

        _ticking = true;
        try
        {
            var moment = now ?? DateTimeOffset.Now;
            var changed = false;

            // 复制一份：执行过程中用户可能在页面上增删规则
            foreach (var rule in Rules.ToList())
            {
                if (!rule.Enabled || rule.TriggerType != AutomationTrigger.Time || rule.TimeOfDay is not { } target)
                {
                    continue;
                }

                var today = moment.ToString("yyyy-MM-dd");
                if (string.Equals(rule.LastRunDay, today, StringComparison.Ordinal))
                {
                    continue;
                }

                var todayTarget = new DateTimeOffset(moment.Year, moment.Month, moment.Day,
                    target.Hour, target.Minute, 0, moment.Offset);

                if (moment < todayTarget)
                {
                    continue;
                }

                rule.LastRunDay = today;
                changed = true;

                if (moment - todayTarget > LateTolerance)
                {
                    rule.LastResult = $"错过 {rule.Time}，未补执行";
                    Notify("自动化未执行", $"错过了「{rule.Name}」的定时（{rule.Time}），未补执行", error: true);
                    continue;
                }

                await RunAsync(rule, "定时触发", ignoreCooldown: true, CancellationToken.None).ConfigureAwait(false);
            }

            if (changed)
            {
                SettingsStore.Save(_hub.Settings);
                RaiseRulesChanged();
            }
        }
        finally
        {
            _ticking = false;
        }
    }

    /// <summary>执行一条规则的动作链。</summary>
    private async Task<AutomationRun> RunAsync(
        AutomationRule rule,
        string reason,
        bool ignoreCooldown,
        CancellationToken cancellationToken)
    {
        if (!ignoreCooldown
            && rule.LastRunAt is { } last
            && DateTimeOffset.UtcNow - last < TimeSpan.FromSeconds(Math.Clamp(rule.CooldownSeconds, 0, 86_400)))
        {
            return new AutomationRun(false, "冷却中", Array.Empty<string>());
        }

        lock (_gate)
        {
            if (!_running.Add(rule.Id))
            {
                return new AutomationRun(false, "上一次还在执行", Array.Empty<string>());
            }
        }

        var steps = new List<string>();

        try
        {
            foreach (var action in rule.Actions.ToList())
            {
                var (ok, detail) = await ExecuteAsync(rule, action, cancellationToken).ConfigureAwait(false);
                steps.Add($"{(ok ? "✓" : "✗")} {action.Describe()}{(ok || detail is null ? string.Empty : $"：{detail}")}");
            }

            var success = steps.Count > 0 && steps.All(step => step.StartsWith('✓'));
            var summary = steps.Count == 0 ? "没有动作" : string.Join("；", steps);

            rule.LastResult = summary;
            rule.LastRunAt = DateTimeOffset.UtcNow;
            SettingsStore.Save(_hub.Settings);

            Notify(
                success ? "自动化已执行" : "自动化执行有失败",
                $"「{rule.Name}」{reason}：{summary}",
                error: !success);
            RaiseRulesChanged();

            return new AutomationRun(success, summary, steps);
        }
        finally
        {
            lock (_gate)
            {
                _running.Remove(rule.Id);
            }
        }
    }

    /// <summary>执行单个动作，返回是否成功与失败原因。</summary>
    private async Task<(bool Ok, string? Detail)> ExecuteAsync(
        AutomationRule rule,
        AutomationAction action,
        CancellationToken cancellationToken)
    {
        try
        {
            switch (action.Type)
            {
                case AutomationActionKind.Delay:
                {
                    var seconds = Math.Clamp(action.DelaySeconds, 0, 300);
                    await Task.Delay(TimeSpan.FromSeconds(seconds), cancellationToken).ConfigureAwait(false);
                    return (true, null);
                }

                case AutomationActionKind.Scene:
                {
                    if (string.IsNullOrEmpty(action.SceneId))
                    {
                        return (false, "没有选择场景");
                    }

                    var result = await _hub.RunSceneAsync(action.SceneId, cancellationToken).ConfigureAwait(false);
                    return (result.Success, result.Message);
                }

                case AutomationActionKind.Notify:
                {
                    var text = Render(action.Message, rule, "已执行");
                    var result = await _webhook.SendAsync(_hub.Settings.Webhook, rule.Name, text, cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                    return (result.Ok, result.Message);
                }

                default:
                    return await WritePropertyAsync(action, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            return (false, "已取消");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    /// <summary>写一个属性（值按规格解释：布尔、数值或枚举文字）。</summary>
    private async Task<(bool Ok, string? Detail)> WritePropertyAsync(AutomationAction action, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(action.Did) || string.IsNullOrEmpty(action.PropertyKey))
        {
            return (false, "没有选择设备或属性");
        }

        var spec = _hub.FindSpec(action.Did);
        var property = FindProperty(spec, action.PropertyKey);
        if (property is null)
        {
            return (false, "设备规格里找不到该属性");
        }

        if (!property.Writable)
        {
            return (false, "该属性只读");
        }

        if (!TryConvert(property, action.Value, out var value, out var error))
        {
            return (false, error);
        }

        var result = await _hub.SetPropertyAsync(action.Did, property, value, cancellationToken).ConfigureAwait(false);
        return result.Code is 0 or 1 ? (true, null) : (false, $"code={result.Code}");
    }

    /// <summary>属性变化：命中规则就异步跑一遍（不阻塞推送线程）。</summary>
    private void OnValueChanged(object? sender, DeviceValueEventArgs e)
    {
        var key = DeviceHub.PropertyKey(e.Siid, e.Piid);
        var matched = Rules
            .Where(rule => rule.Enabled && rule.TriggerType == AutomationTrigger.Property)
            .Where(rule => string.Equals(rule.Did, e.Did, StringComparison.Ordinal))
            .Where(rule => string.Equals(rule.PropertyKey, key, StringComparison.Ordinal))
            .Where(rule => Matches(rule, e.Did, e.Siid, e.Piid, e.Value))
            .ToList();

        foreach (var rule in matched)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await RunAsync(rule, "属性触发", ignoreCooldown: false, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    AppLog.Error($"自动化规则「{rule.Name}」执行失败", ex);
                }
            });
        }
    }

    /// <summary>判断一次属性变化是否满足规则条件。</summary>
    private bool Matches(AutomationRule rule, string did, int siid, int piid, object? actual)
    {
        if (actual is null)
        {
            return false;
        }

        var property = _hub.FindSpec(did)?.GetProperty(siid, piid);
        if (property is null)
        {
            return false;
        }

        if (property.Format == MiotFormat.Bool)
        {
            var expected = ParseBool(rule.Value);
            var value = ControlFormatter.AsBool(actual);

            return rule.Operator switch
            {
                "==" => value == expected,
                "!=" => value != expected,
                _ => false,
            };
        }

        if (property.ValueList.Count > 0)
        {
            // 枚举按文字比：界面上下拉选的是描述，存下来也是描述
            var text = property.ValueList
                .FirstOrDefault(item => Convert.ToInt64(ControlFormatter.SafeNumber(item.Value))
                                        == Convert.ToInt64(ControlFormatter.SafeNumber(actual)))?.Display;

            return rule.Operator switch
            {
                "==" => string.Equals(text, rule.Value, StringComparison.Ordinal),
                "!=" => !string.Equals(text, rule.Value, StringComparison.Ordinal),
                _ => false,
            };
        }

        var number = ControlFormatter.SafeNumber(actual);
        if (!double.TryParse(rule.Value, out var target))
        {
            return false;
        }

        return rule.Operator switch
        {
            ">" => number > target,
            ">=" => number >= target,
            "<" => number < target,
            "<=" => number <= target,
            "==" => Math.Abs(number - target) < 0.0001,
            "!=" => Math.Abs(number - target) >= 0.0001,
            _ => false,
        };
    }

    /// <summary>把规则里的文本值按属性类型转成可写入的值。</summary>
    public static bool TryConvert(MiotProperty property, string? text, out object? value, out string error)
    {
        value = null;
        error = string.Empty;

        if (property.Format == MiotFormat.Bool)
        {
            value = ParseBool(text);
            return true;
        }

        if (property.ValueList.Count > 0)
        {
            var match = property.ValueList.FirstOrDefault(item =>
                string.Equals(item.Display, text, StringComparison.Ordinal)
                || string.Equals(item.Description, text, StringComparison.Ordinal)
                || string.Equals(item.Value?.ToString(), text, StringComparison.Ordinal));

            if (match is null)
            {
                error = $"取值必须是：{string.Join(" / ", property.ValueList.Select(item => item.Display))}";
                return false;
            }

            value = match.Value;
            return true;
        }

        if (!double.TryParse(text, out var number))
        {
            error = "取值必须是数字";
            return false;
        }

        value = property.Format is MiotFormat.Int or MiotFormat.UInt
            ? (int)Math.Round(number)
            : number;

        return true;
    }

    /// <summary>找属性：先按 <c>siid.piid</c>，解析不出来再按属性名兜底。</summary>
    public static MiotProperty? FindProperty(MiotSpec? spec, string? key)
    {
        if (spec is null || string.IsNullOrEmpty(key))
        {
            return null;
        }

        var dot = key.IndexOf('.', StringComparison.Ordinal);
        if (dot > 0
            && int.TryParse(key.AsSpan(0, dot), out var siid)
            && int.TryParse(key.AsSpan(dot + 1), out var piid)
            && spec.GetProperty(siid, piid) is { } property)
        {
            return property;
        }

        return spec.Properties.FirstOrDefault(candidate => string.Equals(candidate.Name, key, StringComparison.Ordinal));
    }

    /// <summary>把模板里的占位符换掉（<c>{rule}</c> / <c>{message}</c> / <c>{reason}</c>）。</summary>
    public static string Render(string? template, AutomationRule rule, string reason)
    {
        var text = string.IsNullOrWhiteSpace(template)
            ? $"{rule.Name} 已执行（{reason}）"
            : template;

        return text
            .Replace("{rule}", rule.Name, StringComparison.Ordinal)
            .Replace("{message}", rule.DescribeTrigger(), StringComparison.Ordinal)
            .Replace("{reason}", reason, StringComparison.Ordinal);
    }

    private static bool ParseBool(string? text) => text?.Trim().ToLowerInvariant() is "1" or "true" or "on" or "开" or "打开" or "是";

    private void RaiseRulesChanged() => _dispatcher.TryEnqueue(() => RulesChanged?.Invoke(this, EventArgs.Empty));

    private void Notify(string title, string body, bool error = false)
    {
        var notice = new AppNotice(title, body, error);
        _dispatcher.TryEnqueue(() => Notified?.Invoke(notice));
    }

    /// <inheritdoc />
    public void Dispose() => Stop();
}

/// <summary>一次规则执行的结果。</summary>
/// <param name="Success">所有动作都成功。</param>
/// <param name="Summary">一句话摘要。</param>
/// <param name="Steps">逐步结果。</param>
public sealed record AutomationRun(bool Success, string Summary, IReadOnlyList<string> Steps);
