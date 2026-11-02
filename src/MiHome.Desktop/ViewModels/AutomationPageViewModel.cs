using System.Collections.ObjectModel;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using MiHome.Scenes;
using MiHome.Spec;

namespace MiHome.Desktop.ViewModels;

/// <summary>自动化页里的一条规则。</summary>
public sealed class AutomationRuleViewModel : ObservableObject
{
    private readonly AutomationService _service;

    /// <summary>创建规则行。</summary>
    public AutomationRuleViewModel(AutomationRule rule, AutomationService service)
    {
        Rule = rule;
        _service = service;
    }

    /// <summary>规则本体。</summary>
    public AutomationRule Rule { get; }

    /// <summary>规则名。</summary>
    public string Name => Rule.Name;

    /// <summary>触发条件文字。</summary>
    public string TriggerText => Rule.DescribeTrigger();

    /// <summary>动作链文字。</summary>
    public string ActionText => Rule.DescribeActions();

    /// <summary>最近一次执行结果。</summary>
    public string LastText => Rule.LastResult is { Length: > 0 } result
        ? $"{result}{(Rule.LastRunAt is { } at ? $"（{at.ToLocalTime():MM-dd HH:mm}）" : string.Empty)}"
        : "还没执行过";

    /// <summary>是否启用。</summary>
    public bool Enabled
    {
        get => Rule.Enabled;
        set
        {
            if (Rule.Enabled == value)
            {
                return;
            }

            Rule.Enabled = value;
            OnPropertyChanged();
            _service.Save();
        }
    }

    /// <summary>规则被编辑后刷新文案。</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(TriggerText));
        OnPropertyChanged(nameof(ActionText));
        OnPropertyChanged(nameof(LastText));
    }
}

/// <summary>自动化页：规则列表、Webhook 配置与执行状态。</summary>
public sealed class AutomationPageViewModel : ObservableObject
{
    private readonly DeviceHub _hub;
    private readonly AutomationService _service;

    private bool _webhookEnabled;
    private string _webhookUrl = string.Empty;
    private int _webhookFormatIndex;
    private string _webhookHint = string.Empty;
    private string _status = string.Empty;
    private bool _busy;

    /// <summary>创建视图模型。</summary>
    public AutomationPageViewModel(DeviceHub hub, AutomationService service)
    {
        _hub = hub;
        _service = service;

        _webhookEnabled = hub.Settings.Webhook.Enabled;
        _webhookUrl = hub.Settings.Webhook.Url;
        _webhookFormatIndex = FormatIndexOf(hub.Settings.Webhook.Format);
        _webhookHint = DescribeWebhook();

        ReloadRules();
    }

    /// <summary>Webhook 格式选项。</summary>
    public IReadOnlyList<string> WebhookFormats { get; } = new[] { "企业微信 / 钉钉", "自建接收端（generic）" };

    /// <summary>规则列表。</summary>
    public ObservableCollection<AutomationRuleViewModel> Rules { get; } = new();

    /// <summary>可配置的设备。</summary>
    public ObservableCollection<DeviceOption> Devices { get; } = new();

    /// <summary>场景列表（执行场景动作用）。</summary>
    public ObservableCollection<MijiaScene> Scenes { get; } = new();

    /// <summary>规则为空时的提示。</summary>
    public string Hint => Rules.Count == 0
        ? "还没有自动化规则。规则只在应用运行期间生效，关掉程序不会触发。"
        : "规则只在应用运行期间生效；同一条件在冷却时间内不会重复触发。";

    /// <summary>状态行。</summary>
    public string Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }

    /// <summary>是否正在忙。</summary>
    public bool Busy
    {
        get => _busy;
        private set => SetProperty(ref _busy, value);
    }

    /// <summary>启用 Webhook 通知。</summary>
    public bool WebhookEnabled
    {
        get => _webhookEnabled;
        set
        {
            if (!SetProperty(ref _webhookEnabled, value))
            {
                return;
            }

            _hub.Settings.Webhook.Enabled = value;
            App.Current.ApplySettings();
            WebhookHint = DescribeWebhook();
        }
    }

    /// <summary>Webhook 地址。</summary>
    public string WebhookUrl
    {
        get => _webhookUrl;
        set
        {
            if (SetProperty(ref _webhookUrl, value))
            {
                _hub.Settings.Webhook.Url = value.Trim();
                App.Current.ApplySettings();
                WebhookHint = DescribeWebhook();
            }
        }
    }

    /// <summary>Webhook 格式下标。</summary>
    public int WebhookFormatIndex
    {
        get => _webhookFormatIndex;
        set
        {
            if (!SetProperty(ref _webhookFormatIndex, value))
            {
                return;
            }

            _hub.Settings.Webhook.Format = value == 1 ? "generic" : "wecom";
            App.Current.ApplySettings();
            WebhookHint = DescribeWebhook();
        }
    }

    /// <summary>Webhook 状态说明。</summary>
    public string WebhookHint
    {
        get => _webhookHint;
        private set => SetProperty(ref _webhookHint, value);
    }

    /// <summary>刷新规则列表。</summary>
    public void ReloadRules()
    {
        Rules.Clear();
        foreach (var rule in _service.Rules.OrderBy(rule => rule.Name, StringComparer.CurrentCulture))
        {
            Rules.Add(new AutomationRuleViewModel(rule, _service));
        }

        OnPropertyChanged(nameof(Hint));
    }

    /// <summary>刷新设备与场景清单（编辑规则的下拉用）。</summary>
    public async Task LoadAsync()
    {
        Busy = true;
        try
        {
            await _hub.EnsureLoadedAsync();

            Devices.Clear();
            foreach (var device in _hub.Devices.Where(device => device.Did is { Length: > 0 }))
            {
                Devices.Add(new DeviceOption { Did = device.Did!, Name = _hub.DisplayName(device) });
            }

            Scenes.Clear();
            try
            {
                foreach (var scene in await _hub.GetScenesAsync())
                {
                    Scenes.Add(scene);
                }
            }
            catch (Exception ex)
            {
                Status = $"读取场景失败：{ex.Message}";
            }

            ReloadRules();
        }
        catch (Exception ex)
        {
            Status = $"读取设备失败：{ex.Message}";
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>取某台设备可配置的属性（读或写都行，跳过设备信息）。</summary>
    public async Task<IReadOnlyList<MiotProperty>> GetPropertiesAsync(string did)
    {
        var info = _hub.Devices.FirstOrDefault(device => string.Equals(device.Did, did, StringComparison.Ordinal));
        if (info is null)
        {
            return Array.Empty<MiotProperty>();
        }

        var spec = _hub.FindSpec(did) ?? await _hub.LoadSpecAsync(info);
        if (spec is null)
        {
            return Array.Empty<MiotProperty>();
        }

        return spec.Properties
            .Where(property => property.Readable || property.Writable)
            .Where(property => property.Service.Iid != 1)
            .OrderByDescending(property => property.Writable)
            .ThenBy(property => property.Service.Iid)
            .ThenBy(property => property.Iid)
            .ToList();
    }

    /// <summary>保存一条规则（新增或覆盖）。</summary>
    public void SaveRule(AutomationRule rule)
    {
        var existing = _service.Rules.FirstOrDefault(item => string.Equals(item.Id, rule.Id, StringComparison.Ordinal));
        if (existing is not null)
        {
            _service.Rules.Remove(existing);
        }

        _service.Rules.Add(rule);
        _service.Save();
        ReloadRules();
        Status = $"已保存规则「{rule.Name}」";
    }

    /// <summary>删除一条规则。</summary>
    public void RemoveRule(AutomationRuleViewModel entry)
    {
        _service.Rules.Remove(entry.Rule);
        _service.Save();
        ReloadRules();
        Status = $"已删除规则「{entry.Rule.Name}」";
    }

    /// <summary>试跑一条规则。</summary>
    public async Task RunNowAsync(AutomationRuleViewModel entry)
    {
        Busy = true;
        try
        {
            var run = await _service.RunNowAsync(entry.Rule);
            entry.Refresh();
            Status = run.Summary;
        }
        catch (Exception ex)
        {
            Status = $"试跑失败：{ex.Message}";
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>发送一条测试通知。</summary>
    public async Task TestWebhookAsync()
    {
        var result = await _service.SendTestNotificationAsync();
        Status = result.Message;
        WebhookHint = DescribeWebhook();
    }

    private string DescribeWebhook()
    {
        var webhook = _hub.Settings.Webhook;
        if (!webhook.Enabled)
        {
            return "通知未启用：规则里的「发送通知」动作会直接跳过。";
        }

        if (!WebhookNotifier.TryValidate(webhook.Url, out _, out var error))
        {
            return error;
        }

        return $"已启用，发往 {WebhookNotifier.MaskUrl(webhook.Url)}；同样内容 {webhook.MinIntervalSeconds} 秒内只发一次。";
    }

    private static int FormatIndexOf(string format) => format == "generic" ? 1 : 0;
}
