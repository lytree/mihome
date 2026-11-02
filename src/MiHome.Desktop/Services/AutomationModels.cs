namespace MiHome.Desktop.Services;

/// <summary>规则触发方式。</summary>
public static class AutomationTrigger
{
    /// <summary>属性满足条件时触发。</summary>
    public const string Property = "property";

    /// <summary>每天固定时刻触发。</summary>
    public const string Time = "time";
}

/// <summary>动作类型。</summary>
public static class AutomationActionKind
{
    /// <summary>写设备属性。</summary>
    public const string Property = "property";

    /// <summary>执行米家场景。</summary>
    public const string Scene = "scene";

    /// <summary>等待若干秒。</summary>
    public const string Delay = "delay";

    /// <summary>发送 Webhook 通知。</summary>
    public const string Notify = "notify";
}

/// <summary>规则里的一步动作。</summary>
public sealed class AutomationAction
{
    /// <summary>动作类型（见 <see cref="AutomationActionKind"/>）。</summary>
    public string Type { get; set; } = AutomationActionKind.Property;

    /// <summary>目标设备 id（写属性用）。</summary>
    public string? Did { get; set; }

    /// <summary>设备名（只用于展示）。</summary>
    public string? DeviceName { get; set; }

    /// <summary>属性键（<c>siid.piid</c>）。</summary>
    public string? PropertyKey { get; set; }

    /// <summary>属性中文名（只用于展示）。</summary>
    public string? PropertyName { get; set; }

    /// <summary>写入值（文本，运行时按属性类型解释）。</summary>
    public string? Value { get; set; }

    /// <summary>场景 id（执行场景用）。</summary>
    public string? SceneId { get; set; }

    /// <summary>场景名（只用于展示）。</summary>
    public string? SceneName { get; set; }

    /// <summary>等待秒数（等待动作）。</summary>
    public int DelaySeconds { get; set; } = 5;

    /// <summary>通知正文模板（支持 <c>{rule}</c> / <c>{message}</c> / <c>{reason}</c>）。</summary>
    public string? Message { get; set; }

    /// <summary>动作的一句话说明。</summary>
    public string Describe() => Type switch
    {
        AutomationActionKind.Scene => $"执行场景「{SceneName ?? SceneId ?? "未选择"}」",
        AutomationActionKind.Delay => $"等待 {Math.Clamp(DelaySeconds, 0, 300)} 秒",
        AutomationActionKind.Notify => string.IsNullOrWhiteSpace(Message) ? "发送通知" : $"通知：{Message}",
        _ => $"{(DeviceName is { Length: > 0 } name ? name : Did ?? "设备")} {PropertyName ?? PropertyKey} → {Value ?? "?"}",
    };
}

/// <summary>
/// 一条自动化规则：一个触发条件 + 一串动作。
/// </summary>
/// <remarks>与设置页的「定时开关」相比，这里能串多个动作、加冷却、发通知；两边各存一份，互不影响。</remarks>
public sealed class AutomationRule
{
    /// <summary>规则标识。</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("n")[..8];

    /// <summary>规则名。</summary>
    public string Name { get; set; } = "新规则";

    /// <summary>是否启用。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>触发方式（见 <see cref="AutomationTrigger"/>）。</summary>
    public string TriggerType { get; set; } = AutomationTrigger.Property;

    /// <summary>触发设备 id。</summary>
    public string? Did { get; set; }

    /// <summary>触发设备名（只用于展示）。</summary>
    public string? DeviceName { get; set; }

    /// <summary>触发属性键（<c>siid.piid</c>）。</summary>
    public string? PropertyKey { get; set; }

    /// <summary>触发属性名（只用于展示）。</summary>
    public string? PropertyName { get; set; }

    /// <summary>比较运算符：<c>&gt;</c> / <c>&gt;=</c> / <c>&lt;</c> / <c>&lt;=</c> / <c>==</c> / <c>!=</c>。</summary>
    public string Operator { get; set; } = ">";

    /// <summary>比较值（文本，运行时按属性类型解释）。</summary>
    public string? Value { get; set; }

    /// <summary>定时触发时刻（<c>HH:mm</c>）。</summary>
    public string Time { get; set; } = "07:00";

    /// <summary>动作链。</summary>
    public List<AutomationAction> Actions { get; set; } = new();

    /// <summary>冷却时间（秒）：这段时间内不重复触发。</summary>
    public int CooldownSeconds { get; set; } = 60;

    /// <summary>最近一次执行结果。</summary>
    public string? LastResult { get; set; }

    /// <summary>最近一次执行时间。</summary>
    public DateTimeOffset? LastRunAt { get; set; }

    /// <summary>定时触发最近一次执行的日期（<c>yyyy-MM-dd</c>），保证一天只触发一次。</summary>
    public string? LastRunDay { get; set; }

    /// <summary>解析定时时刻；格式不合法时返回 <c>null</c>。</summary>
    public TimeOnly? TimeOfDay => TimeOnly.TryParse(Time, out var parsed) ? parsed : null;

    /// <summary>触发条件的一句话说明。</summary>
    public string DescribeTrigger()
    {
        if (TriggerType == AutomationTrigger.Time)
        {
            return $"每天 {Time}";
        }

        var device = DeviceName is { Length: > 0 } name ? name : Did ?? "设备";
        return $"{device} 的 {PropertyName ?? PropertyKey ?? "属性"} {OperatorText} {Value ?? "?"}";
    }

    /// <summary>运算符的界面文字。</summary>
    public string OperatorText => Operator switch
    {
        ">=" => "≥",
        "<=" => "≤",
        "==" => "=",
        "!=" => "≠",
        _ => Operator,
    };

    /// <summary>动作链的一句话说明。</summary>
    public string DescribeActions()
        => Actions.Count == 0 ? "没有动作" : string.Join(" → ", Actions.Select(action => action.Describe()));
}

/// <summary>规则命中通知的 Webhook 配置。</summary>
public sealed class WebhookSettings
{
    /// <summary>是否启用。</summary>
    public bool Enabled { get; set; }

    /// <summary>机器人 / 接收端地址。</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>载荷格式：<c>wecom</c> / <c>dingtalk</c> / <c>generic</c>。</summary>
    public string Format { get; set; } = "generic";

    /// <summary>同样内容的最小发送间隔（秒），挡住属性抖动刷屏。</summary>
    public int MinIntervalSeconds { get; set; } = 20;
}
