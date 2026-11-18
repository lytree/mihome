using System.Collections.Specialized;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;
using MiHome.Scenes;
using MiHome.Spec;

namespace MiHome.Desktop.Views;

/// <summary>「自动化」页：规则列表 + 内联规则编辑器 + Webhook 配置。</summary>
/// <remarks>
/// 编辑器里的动作行由代码构建：动作类型决定要露哪几个下拉 / 输入框，XAML 里写死四套面板反而更难维护。
/// 编辑只碰 <see cref="AutomationRule"/> 里真实存在的字段，保存走 <see cref="AutomationPageViewModel.SaveRule"/>。
/// </remarks>
public sealed partial class AutomationPage : UserControl, IRefreshablePage
{
    private static readonly (string Label, string Value)[] Operators =
    {
        ("大于 >", ">"),
        ("不小于 ≥", ">="),
        ("小于 <", "<"),
        ("不大于 ≤", "<="),
        ("等于 =", "=="),
        ("不等于 ≠", "!="),
    };

    private readonly List<ActionRow> _actionRows = [];

    private bool _loaded;
    private AutomationRule? _editing;
    private StackPanel? _actionHost;
    private TextBox? _nameBox;
    private ComboBox? _triggerBox;
    private ComboBox? _deviceBox;
    private ComboBox? _propertyBox;
    private ComboBox? _operatorBox;
    private TextBox? _timeBox;
    private TextBox? _cooldownBox;
    private Func<string?>? _readTriggerValue;

    /// <summary>创建自动化页。</summary>
    public AutomationPage()
    {
        InitializeComponent();

        ViewModel = new AutomationPageViewModel(App.Current.Hub, App.Current.Automation);
        DataContext = ViewModel;

        ViewModel.Rules.CollectionChanged += OnRulesCollectionChanged;
        App.Current.Automation.RulesChanged += OnServiceRulesChanged;
        Loaded += OnLoaded;
        Unloaded += (_, _) => Detach();

        UpdateRuleState();
    }

    /// <summary>页面 ViewModel。</summary>
    public AutomationPageViewModel ViewModel { get; }

    /// <inheritdoc />
    public string PageTag => "automation";

    /// <inheritdoc />
    public void Refresh() => _ = ViewModel.LoadAsync();

    /// <inheritdoc />
    public void Detach()
    {
        ViewModel.Rules.CollectionChanged -= OnRulesCollectionChanged;
        App.Current.Automation.RulesChanged -= OnServiceRulesChanged;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_loaded)
        {
            return;
        }

        _loaded = true;
        await ViewModel.LoadAsync();
        UpdateRuleState();
    }

    private void OnRulesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => UpdateRuleState();

    /// <summary>规则引擎跑完一轮后只刷新已有行的文案，不重建列表（否则会从开关脚下抽掉事件源）。</summary>
    private void OnServiceRulesChanged(object? sender, EventArgs e)
    {
        foreach (var rule in ViewModel.Rules)
        {
            rule.Refresh();
        }

        UpdateRuleState();
    }

    private void UpdateRuleState()
        => EmptyPanel.Visibility = ViewModel.Rules.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    // ---------------------------------------------------------------- 列表操作

    private void OnNewRuleClick(object sender, RoutedEventArgs e) => _ = ShowEditorAsync(null);

    private async void OnEditRuleClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is AutomationRuleViewModel entry)
        {
            await ShowEditorAsync(entry.Rule);
        }
    }

    private async void OnDeleteRuleClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not AutomationRuleViewModel entry)
        {
            return;
        }

        var confirmed = await DialogService.ConfirmAsync(
            "删除规则",
            $"确定删除「{entry.Rule.Name}」吗？",
            "删除",
            "取消");
        if (!confirmed)
        {
            return;
        }

        ViewModel.RemoveRule(entry);
        UpdateRuleState();
    }

    private async void OnRunRuleClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is AutomationRuleViewModel entry)
        {
            await ViewModel.RunNowAsync(entry);
        }
    }

    private async void OnTestWebhookClick(object sender, RoutedEventArgs e) => await ViewModel.TestWebhookAsync();

    // ---------------------------------------------------------------- 编辑器

    private async Task ShowEditorAsync(AutomationRule? existing)
    {
        // 设备 / 场景清单是下拉的数据源，第一次打开编辑器时补一次
        if (ViewModel.Devices.Count == 0)
        {
            await ViewModel.LoadAsync();
        }

        var rule = existing is null
            ? new AutomationRule { Name = $"规则 {ViewModel.Rules.Count + 1}" }
            : Clone(existing);

        _editing = rule;
        EditorTitle.Text = existing is null ? "新建规则" : "编辑规则";
        BuildEditor(rule);

        EditorPanel.Visibility = Visibility.Visible;
        EditorPanel.BringIntoView();
    }

    private void BuildEditor(AutomationRule rule)
    {
        EditorHost.Children.Clear();
        _actionRows.Clear();
        _actionHost = null;
        _readTriggerValue = null;

        _nameBox = new TextBox { Text = rule.Name, Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
        EditorHost.Children.Add(Field("规则名", _nameBox));

        _triggerBox = new ComboBox { Width = 220, HorizontalAlignment = HorizontalAlignment.Left };
        _triggerBox.Items.Add("设备属性满足条件");
        _triggerBox.Items.Add("每天定时");
        _triggerBox.SelectedIndex = rule.TriggerType == AutomationTrigger.Time ? 1 : 0;
        EditorHost.Children.Add(Field("触发方式", _triggerBox));

        _deviceBox = new ComboBox
        {
            Width = 260,
            HorizontalAlignment = HorizontalAlignment.Left,
            DisplayMemberPath = "Name",
            ItemsSource = ViewModel.Devices,
        };

        _propertyBox = new ComboBox { Width = 260, HorizontalAlignment = HorizontalAlignment.Left };

        _operatorBox = new ComboBox { Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (label, _) in Operators)
        {
            _operatorBox.Items.Add(label);
        }

        _operatorBox.SelectedIndex = Math.Max(0, Array.FindIndex(Operators, item => item.Value == rule.Operator));

        var valueHost = new ContentControl { HorizontalAlignment = HorizontalAlignment.Left };
        var valuePanel = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        valuePanel.Children.Add(Caption("取值"));
        valueHost.Margin = new Thickness(0, 4, 0, 0);
        valuePanel.Children.Add(valueHost);

        var propertyPanel = new StackPanel();
        propertyPanel.Children.Add(Field("设备", _deviceBox));
        propertyPanel.Children.Add(Field("属性", _propertyBox));
        propertyPanel.Children.Add(Field("运算符", _operatorBox));
        propertyPanel.Children.Add(valuePanel);

        _timeBox = new TextBox { Text = rule.Time, Width = 120, HorizontalAlignment = HorizontalAlignment.Left };
        var timePanel = Field("触发时刻（HH:mm）", _timeBox);

        // 属性变化：重读该设备的属性下拉，再按选中的属性重建取值编辑器
        _deviceBox.SelectionChanged += async (_, _) =>
            await LoadPropertiesAsync((_deviceBox.SelectedItem as DeviceOption)?.Did, _propertyBox, rule.PropertyKey);

        _propertyBox.SelectionChanged += (_, _) =>
        {
            var property = (_propertyBox.SelectedItem as PropertyChoice)?.Property;
            var (editor, read) = BuildValueEditor(property, rule.Value);
            _readTriggerValue = read;
            valueHost.Content = editor;
        };

        EditorHost.Children.Add(propertyPanel);
        EditorHost.Children.Add(timePanel);

        _cooldownBox = new TextBox
        {
            Text = Math.Clamp(rule.CooldownSeconds, 0, 86_400).ToString(CultureInfo.InvariantCulture),
            Width = 120,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        EditorHost.Children.Add(Field("冷却时间（秒）", _cooldownBox));

        void SyncTrigger()
        {
            var isTime = _triggerBox.SelectedIndex == 1;
            propertyPanel.Visibility = isTime ? Visibility.Collapsed : Visibility.Visible;
            timePanel.Visibility = isTime ? Visibility.Visible : Visibility.Collapsed;
        }

        _triggerBox.SelectionChanged += (_, _) => SyncTrigger();
        SyncTrigger();

        EditorHost.Children.Add(new TextBlock
        {
            Text = "动作链（按顺序执行）",
            Style = (Style)FindResource("SectionTitleTextStyle"),
            Margin = new Thickness(0, 6, 0, 8),
        });

        _actionHost = new StackPanel();
        EditorHost.Children.Add(_actionHost);

        foreach (var action in rule.Actions)
        {
            AddActionRow(action);
        }

        RelayoutActions();

        var addAction = new Button
        {
            Content = "添加动作",
            Style = (Style)FindResource("BaseButtonStyle"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 14),
        };
        addAction.Click += (_, _) =>
        {
            if (_actionRows.Count >= 6)
            {
                ViewModel.Status = "一条规则最多 6 个动作";
                return;
            }

            AddActionRow(new AutomationAction());
            RelayoutActions();
        };
        EditorHost.Children.Add(addAction);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
        };

        var cancel = new Button
        {
            Content = "取消",
            Style = (Style)FindResource("GhostButtonStyle"),
            MinWidth = 76,
        };
        cancel.Click += OnEditorCancelClick;

        var save = new Button
        {
            Content = "保存",
            Style = (Style)FindResource("PrimaryButtonStyle"),
            MinWidth = 76,
            Margin = new Thickness(8, 0, 0, 0),
        };
        save.Click += OnEditorSaveClick;

        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        EditorHost.Children.Add(buttons);

        // 选中的设备 / 属性：设置 SelectedIndex 会触发上面的 SelectionChanged，属性与取值自动补齐
        var deviceIndex = ViewModel.Devices.ToList().FindIndex(device => device.Did == rule.Did);
        _deviceBox.SelectedIndex = deviceIndex;

        // 规则里的设备不在当前清单里（未登录 / 设备已移除）时，用存下来的属性键补一次属性下拉
        if (deviceIndex < 0 && rule.Did is { Length: > 0 } did)
        {
            _ = LoadPropertiesAsync(did, _propertyBox, rule.PropertyKey);
        }
    }

    private void OnEditorCancelClick(object sender, RoutedEventArgs e) => CloseEditor();

    private void CloseEditor()
    {
        EditorPanel.Visibility = Visibility.Collapsed;
        EditorHost.Children.Clear();
        _actionRows.Clear();
        _actionHost = null;
        _editing = null;
    }

    private void OnEditorSaveClick(object sender, RoutedEventArgs e)
    {
        if (_editing is not { } rule
            || _nameBox is null
            || _triggerBox is null
            || _cooldownBox is null)
        {
            return;
        }

        rule.Name = string.IsNullOrWhiteSpace(_nameBox.Text) ? "未命名规则" : _nameBox.Text.Trim();
        rule.CooldownSeconds = ParseInt(_cooldownBox.Text, rule.CooldownSeconds, 0, 86_400);

        var isTime = _triggerBox.SelectedIndex == 1;
        rule.TriggerType = isTime ? AutomationTrigger.Time : AutomationTrigger.Property;

        if (isTime)
        {
            var time = _timeBox is not null && TimeOnly.TryParse(_timeBox.Text.Trim(), out var parsed)
                ? parsed
                : new TimeOnly(7, 0);
            rule.Time = time.ToString("HH:mm", CultureInfo.InvariantCulture);
        }
        else
        {
            var device = _deviceBox?.SelectedItem as DeviceOption;
            var property = (_propertyBox?.SelectedItem as PropertyChoice)?.Property;

            rule.Did = device?.Did;
            rule.DeviceName = device?.Name;
            rule.PropertyKey = property is null ? null : DeviceHub.PropertyKey(property.Service.Iid, property.Iid);
            rule.PropertyName = property is null ? null : ControlFormatter.Label(property);
            rule.Operator = _operatorBox is { SelectedIndex: >= 0 } ? Operators[_operatorBox.SelectedIndex].Value : ">";
            rule.Value = _readTriggerValue?.Invoke();
        }

        rule.Actions = CollectActions();
        ViewModel.SaveRule(rule);
        CloseEditor();
    }

    private async Task LoadPropertiesAsync(string? did, ComboBox propertyBox, string? selectedKey)
    {
        try
        {
            IReadOnlyList<MiotProperty> properties = did is null
                ? Array.Empty<MiotProperty>()
                : await ViewModel.GetPropertiesAsync(did);

            var choices = properties
                .Select(property => new PropertyChoice(property, ControlFormatter.Label(property)))
                .ToList();

            propertyBox.ItemsSource = choices;
            var index = choices.FindIndex(choice =>
                DeviceHub.PropertyKey(choice.Property.Service.Iid, choice.Property.Iid) == selectedKey);
            propertyBox.SelectedIndex = index >= 0 ? index : (choices.Count > 0 ? 0 : -1);
        }
        catch (Exception ex)
        {
            propertyBox.ItemsSource = null;
            ViewModel.Status = $"读取属性失败：{ex.Message}";
        }
    }

    // ---------------------------------------------------------------- 动作行

    private void AddActionRow(AutomationAction action)
    {
        if (_actionHost is null || _actionRows.Count >= 6)
        {
            return;
        }

        var typeBox = new ComboBox { Width = 130 };
        foreach (var label in new[] { "写属性", "执行场景", "等待", "发送通知" })
        {
            typeBox.Items.Add(label);
        }

        typeBox.SelectedIndex = action.Type switch
        {
            AutomationActionKind.Scene => 1,
            AutomationActionKind.Delay => 2,
            AutomationActionKind.Notify => 3,
            _ => 0,
        };

        var remove = new Button
        {
            Content = "移除",
            Style = (Style)FindResource("LinkButtonStyle"),
            VerticalAlignment = VerticalAlignment.Center,
        };

        var top = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.Children.Add(typeBox);
        Grid.SetColumn(remove, 2);
        top.Children.Add(remove);

        var deviceBox = new ComboBox
        {
            Width = 180,
            DisplayMemberPath = "Name",
            ItemsSource = ViewModel.Devices,
        };

        var propertyBox = new ComboBox { Width = 180 };
        var valueHost = new ContentControl();
        var sceneBox = new ComboBox
        {
            Width = 200,
            DisplayMemberPath = "Name",
            ItemsSource = ViewModel.Scenes,
        };
        var delayBox = new TextBox
        {
            Width = 100,
            Text = Math.Clamp(action.DelaySeconds, 0, 300).ToString(CultureInfo.InvariantCulture),
        };
        var messageBox = new TextBox { Width = 280, Text = action.Message ?? string.Empty };

        var propertyPanel = new StackPanel { Orientation = Orientation.Horizontal };
        propertyPanel.Children.Add(InlineField("设备", deviceBox));
        propertyPanel.Children.Add(InlineField("属性", propertyBox));
        propertyPanel.Children.Add(InlineField("取值", valueHost));

        var scenePanel = new StackPanel { Orientation = Orientation.Horizontal };
        scenePanel.Children.Add(InlineField("场景", sceneBox));

        var delayPanel = new StackPanel { Orientation = Orientation.Horizontal };
        delayPanel.Children.Add(InlineField("秒数（0–300）", delayBox));

        var notifyPanel = new StackPanel { Orientation = Orientation.Horizontal };
        notifyPanel.Children.Add(InlineField("通知正文（{rule} / {message} / {reason}）", messageBox));

        var body = new StackPanel();
        body.Children.Add(propertyPanel);
        body.Children.Add(scenePanel);
        body.Children.Add(delayPanel);
        body.Children.Add(notifyPanel);

        var root = new Border
        {
            Style = (Style)FindResource("InnerCardStyle"),
            Margin = new Thickness(0, 0, 0, 8),
        };

        var stack = new StackPanel();
        stack.Children.Add(top);
        stack.Children.Add(body);
        root.Child = stack;

        Func<string?> readValue = () => action.Value;
        var row = new ActionRow
        {
            TypeBox = typeBox,
            DeviceBox = deviceBox,
            PropertyBox = propertyBox,
            SceneBox = sceneBox,
            DelayBox = delayBox,
            MessageBox = messageBox,
            ReadValue = () => readValue(),
            Root = root,
        };

        void SyncFields()
        {
            var type = typeBox.SelectedIndex switch
            {
                1 => AutomationActionKind.Scene,
                2 => AutomationActionKind.Delay,
                3 => AutomationActionKind.Notify,
                _ => AutomationActionKind.Property,
            };

            propertyPanel.Visibility = type == AutomationActionKind.Property ? Visibility.Visible : Visibility.Collapsed;
            scenePanel.Visibility = type == AutomationActionKind.Scene ? Visibility.Visible : Visibility.Collapsed;
            delayPanel.Visibility = type == AutomationActionKind.Delay ? Visibility.Visible : Visibility.Collapsed;
            notifyPanel.Visibility = type == AutomationActionKind.Notify ? Visibility.Visible : Visibility.Collapsed;
        }

        typeBox.SelectionChanged += (_, _) => SyncFields();

        deviceBox.SelectionChanged += async (_, _) =>
            await LoadPropertiesAsync((deviceBox.SelectedItem as DeviceOption)?.Did, propertyBox, action.PropertyKey);

        propertyBox.SelectionChanged += (_, _) =>
        {
            var property = (propertyBox.SelectedItem as PropertyChoice)?.Property;
            var (editor, read) = BuildValueEditor(property, action.Value);
            readValue = read;
            valueHost.Content = editor;
        };

        remove.Click += (_, _) =>
        {
            _actionRows.Remove(row);
            RelayoutActions();
        };

        sceneBox.SelectedIndex = ViewModel.Scenes.ToList().FindIndex(scene => scene.Id == action.SceneId);

        _actionRows.Add(row);
        SyncFields();

        // 已有动作带上设备时，先把属性下拉填出来；否则等用户选设备
        if (action.Did is { Length: > 0 } did)
        {
            deviceBox.SelectedIndex = ViewModel.Devices.ToList().FindIndex(device => device.Did == did);
            if (deviceBox.SelectedIndex < 0)
            {
                _ = LoadPropertiesAsync(did, propertyBox, action.PropertyKey);
            }
        }
    }

    private void RelayoutActions()
    {
        if (_actionHost is null)
        {
            return;
        }

        _actionHost.Children.Clear();
        foreach (var row in _actionRows)
        {
            _actionHost.Children.Add(row.Root);
        }

        if (_actionRows.Count == 0)
        {
            _actionHost.Children.Add(new TextBlock
            {
                Text = "还没有动作。规则触发后什么都不做，先添加一个吧。",
                Style = (Style)FindResource("CaptionTextStyle"),
                TextWrapping = TextWrapping.Wrap,
            });
        }
    }

    private List<AutomationAction> CollectActions()
    {
        var actions = new List<AutomationAction>();

        foreach (var row in _actionRows)
        {
            var type = row.TypeBox.SelectedIndex switch
            {
                1 => AutomationActionKind.Scene,
                2 => AutomationActionKind.Delay,
                3 => AutomationActionKind.Notify,
                _ => AutomationActionKind.Property,
            };

            var device = row.DeviceBox.SelectedItem as DeviceOption;
            var property = (row.PropertyBox.SelectedItem as PropertyChoice)?.Property;
            var scene = row.SceneBox.SelectedItem as MijiaScene;

            actions.Add(new AutomationAction
            {
                Type = type,
                Did = type == AutomationActionKind.Property ? device?.Did : null,
                DeviceName = type == AutomationActionKind.Property ? device?.Name : null,
                PropertyKey = type == AutomationActionKind.Property && property is not null
                    ? DeviceHub.PropertyKey(property.Service.Iid, property.Iid)
                    : null,
                PropertyName = type == AutomationActionKind.Property && property is not null
                    ? ControlFormatter.Label(property)
                    : null,
                Value = type == AutomationActionKind.Property ? row.ReadValue() : null,
                SceneId = type == AutomationActionKind.Scene ? scene?.Id : null,
                SceneName = type == AutomationActionKind.Scene ? scene?.Name : null,
                DelaySeconds = type == AutomationActionKind.Delay
                    ? ParseInt(row.DelayBox.Text, 5, 0, 300)
                    : 0,
                Message = type == AutomationActionKind.Notify ? row.MessageBox.Text.Trim() : null,
            });
        }

        return actions;
    }

    // ---------------------------------------------------------------- 值编辑器

    /// <summary>按属性类型给一个取值编辑器：布尔 / 枚举用下拉，数值与字符串用文本框。</summary>
    private static (FrameworkElement Element, Func<string?> Read) BuildValueEditor(MiotProperty? property, string? current)
    {
        if (property is null)
        {
            var fallback = new TextBox { Width = 160, Text = current ?? string.Empty };
            return (fallback, () => fallback.Text.Trim());
        }

        if (property.Format == MiotFormat.Bool)
        {
            var combo = new ComboBox { Width = 120 };
            combo.Items.Add("开");
            combo.Items.Add("关");
            combo.SelectedIndex = IsOn(current) ? 0 : 1;
            return (combo, () => combo.SelectedIndex == 0 ? "开" : "关");
        }

        if (property.ValueList.Count > 0)
        {
            var combo = new ComboBox
            {
                Width = 160,
                ItemsSource = property.ValueList.Select(item => item.Display).ToList(),
            };

            var index = property.ValueList.ToList().FindIndex(item => item.Display == current);
            combo.SelectedIndex = index >= 0 ? index : 0;
            return (combo, () => combo.SelectedItem as string ?? string.Empty);
        }

        var text = new TextBox { Width = 160, Text = current ?? string.Empty };
        if (property.Format is MiotFormat.Int or MiotFormat.UInt or MiotFormat.Float)
        {
            var (min, max, _) = ControlFormatter.Range(property);
            text.ToolTip = $"取值范围 {ControlFormatter.Number(min)}–{ControlFormatter.Number(max)}";
        }

        return (text, () => text.Text.Trim());
    }

    private static bool IsOn(string? text) => text?.Trim() is "开" or "1" or "true" or "on";

    // ---------------------------------------------------------------- 小工具

    private static int ParseInt(string? text, int fallback, int min, int max)
        => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? Math.Clamp(value, min, max)
            : Math.Clamp(fallback, min, max);

    private TextBlock Caption(string text) => new()
    {
        Text = text,
        Style = (Style)FindResource("CaptionTextStyle"),
    };

    private FrameworkElement Field(string label, FrameworkElement input)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        panel.Children.Add(Caption(label));
        input.Margin = new Thickness(0, 4, 0, 0);
        panel.Children.Add(input);
        return panel;
    }

    private FrameworkElement InlineField(string label, FrameworkElement input)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 10, 4) };
        panel.Children.Add(Caption(label));
        input.Margin = new Thickness(0, 4, 0, 0);
        panel.Children.Add(input);
        return panel;
    }

    private static AutomationRule Clone(AutomationRule source) => new()
    {
        Id = source.Id,
        Name = source.Name,
        Enabled = source.Enabled,
        TriggerType = source.TriggerType,
        Did = source.Did,
        DeviceName = source.DeviceName,
        PropertyKey = source.PropertyKey,
        PropertyName = source.PropertyName,
        Operator = source.Operator,
        Value = source.Value,
        Time = source.Time,
        CooldownSeconds = source.CooldownSeconds,
        LastResult = source.LastResult,
        LastRunAt = source.LastRunAt,
        LastRunDay = source.LastRunDay,
        Actions = source.Actions.Select(action => new AutomationAction
        {
            Type = action.Type,
            Did = action.Did,
            DeviceName = action.DeviceName,
            PropertyKey = action.PropertyKey,
            PropertyName = action.PropertyName,
            Value = action.Value,
            SceneId = action.SceneId,
            SceneName = action.SceneName,
            DelaySeconds = action.DelaySeconds,
            Message = action.Message,
        }).ToList(),
    };

    /// <summary>编辑器里的一行动作。</summary>
    private sealed class ActionRow
    {
        public required ComboBox TypeBox { get; init; }

        public required ComboBox DeviceBox { get; init; }

        public required ComboBox PropertyBox { get; init; }

        public required ComboBox SceneBox { get; init; }

        public required TextBox DelayBox { get; init; }

        public required TextBox MessageBox { get; init; }

        public required Func<string?> ReadValue { get; set; }

        public required Border Root { get; init; }
    }

    /// <summary>属性下拉的一项：符号用 <see cref="MiotProperty"/>，显示用中文描述。</summary>
    private sealed record PropertyChoice(MiotProperty Property, string Label)
    {
        public override string ToString() => Label;
    }
}
