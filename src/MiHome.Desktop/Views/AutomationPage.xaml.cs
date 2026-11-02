using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;
using MiHome.Spec;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace MiHome.Desktop.Views;

/// <summary>自动化页：规则列表 + 规则编辑器 + Webhook 配置。</summary>
public sealed partial class AutomationPage : Page
{
    private readonly List<ActionRowEditor> _rows = new();
    private StackPanel? _actionsHost;

    /// <summary>创建页面。</summary>
    public AutomationPage()
    {
        InitializeComponent();
        ViewModel = new AutomationPageViewModel(App.Current.Hub, App.Current.Automation);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>视图模型。</summary>
    public AutomationPageViewModel ViewModel { get; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        App.Current.Automation.RulesChanged += OnRulesChanged;
        await ViewModel.LoadAsync();
        StatusText.Text = ViewModel.Status;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => App.Current.Automation.RulesChanged -= OnRulesChanged;

    private void OnRulesChanged(object? sender, EventArgs e)
    {
        // 只刷新已有行的文案，不重建列表：开关自己那一条时重建 ItemsSource 会把事件源从脚下抽掉
        foreach (var rule in ViewModel.Rules)
        {
            rule.Refresh();
        }

        StatusText.Text = ViewModel.Status;
    }

    // ---------------------------------------------------------------- 列表操作

    private void OnNewRuleClick(object sender, RoutedEventArgs e) => _ = ShowEditorAsync(null);

    private void OnEditRuleClick(object sender, RoutedEventArgs e)
    {
        if (FindEntry(sender) is { } entry)
        {
            _ = ShowEditorAsync(entry.Rule);
        }
    }

    private async void OnDeleteRuleClick(object sender, RoutedEventArgs e)
    {
        if (FindEntry(sender) is not { } entry)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "删除规则",
            Content = $"确定删除「{entry.Rule.Name}」吗？",
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            ViewModel.RemoveRule(entry);
            StatusText.Text = ViewModel.Status;
        }
    }

    private async void OnRunRuleClick(object sender, RoutedEventArgs e)
    {
        if (FindEntry(sender) is not { } entry)
        {
            return;
        }

        await ViewModel.RunNowAsync(entry);
        StatusText.Text = ViewModel.Status;
    }

    private async void OnTestWebhookClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.TestWebhookAsync();
        StatusText.Text = ViewModel.Status;
    }

    private static AutomationRuleViewModel? FindEntry(object sender)
        => (sender as FrameworkElement)?.DataContext as AutomationRuleViewModel;

    // ---------------------------------------------------------------- 编辑器

    private async Task ShowEditorAsync(AutomationRule? existing)
    {
        if (ViewModel.Devices.Count == 0)
        {
            await ViewModel.LoadAsync();
        }

        var rule = existing is null
            ? new AutomationRule { Name = $"规则 {ViewModel.Rules.Count + 1}" }
            : Clone(existing);

        var nameBox = new TextBox { Header = "规则名", Text = rule.Name };

        var triggerBox = new ComboBox { Header = "触发方式", HorizontalAlignment = HorizontalAlignment.Stretch };
        triggerBox.Items.Add("设备属性满足条件");
        triggerBox.Items.Add("每天定时");
        triggerBox.SelectedIndex = rule.TriggerType == AutomationTrigger.Time ? 1 : 0;

        // 属性触发
        var deviceBox = new ComboBox
        {
            Header = "设备",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            DisplayMemberPath = "Name",
            ItemsSource = ViewModel.Devices,
        };

        var propertyBox = new ComboBox { Header = "属性", HorizontalAlignment = HorizontalAlignment.Stretch };

        var operatorBox = new ComboBox { Header = "运算符", HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var (label, _) in Operators)
        {
            operatorBox.Items.Add(label);
        }

        operatorBox.SelectedIndex = Math.Max(0, Array.FindIndex(Operators, item => item.Value == rule.Operator));

        var valueHost = new ContentControl();
        Func<string?> readTriggerValue = () => null;

        var propertyPanel = new StackPanel { Spacing = 10 };
        propertyPanel.Children.Add(deviceBox);
        propertyPanel.Children.Add(propertyBox);
        propertyPanel.Children.Add(operatorBox);
        propertyPanel.Children.Add(valueHost);

        // 定时触发
        var timePicker = new TimePicker
        {
            Header = "触发时刻",
            ClockIdentifier = "24HourClock",
            MinuteIncrement = 1,
            SelectedTime = rule.TimeOfDay is { } time ? time.ToTimeSpan() : new TimeSpan(7, 0, 0),
        };

        var cooldownBox = new NumberBox
        {
            Header = "冷却时间（秒）",
            Minimum = 0,
            Maximum = 86_400,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
            Value = Math.Clamp(rule.CooldownSeconds, 0, 86_400),
        };

        _rows.Clear();
        _actionsHost = new StackPanel { Spacing = 8 };

        var addAction = new Button { Content = "添加动作" };
        addAction.Click += (_, _) =>
        {
            AddActionRow(new AutomationAction());
            RelayoutActions();
        };

        // 设备切换后重载属性
        deviceBox.SelectionChanged += async (_, _) =>
        {
            var did = (deviceBox.SelectedItem as DeviceOption)?.Did;
            IReadOnlyList<MiotProperty> properties = did is null ? Array.Empty<MiotProperty>() : await ViewModel.GetPropertiesAsync(did);

            propertyBox.ItemsSource = properties;
            propertyBox.DisplayMemberPath = nameof(MiotProperty.Description);

            var index = properties.ToList().FindIndex(property => DeviceHub.PropertyKey(property.Service.Iid, property.Iid) == rule.PropertyKey);
            propertyBox.SelectedIndex = index >= 0 ? index : properties.Count > 0 ? 0 : -1;
        };

        propertyBox.SelectionChanged += (_, _) =>
        {
            var property = propertyBox.SelectedItem as MiotProperty;
            var (editor, read) = BuildValueEditor(property, rule.Value);
            readTriggerValue = read;
            valueHost.Content = editor;
        };

        // 初始选中
        var deviceIndex = ViewModel.Devices.ToList().FindIndex(device => device.Did == rule.Did);
        deviceBox.SelectedIndex = deviceIndex >= 0 ? deviceIndex : ViewModel.Devices.Count > 0 ? 0 : -1;

        var cooldownPanel = new StackPanel { Spacing = 10 };
        cooldownPanel.Children.Add(cooldownBox);

        var typeSelector = new StackPanel { Spacing = 10 };
        typeSelector.Children.Add(triggerBox);
        typeSelector.Children.Add(propertyPanel);
        typeSelector.Children.Add(timePicker);

        void SyncTrigger()
        {
            var isTime = triggerBox.SelectedIndex == 1;
            propertyPanel.Visibility = isTime ? Visibility.Collapsed : Visibility.Visible;
            timePicker.Visibility = isTime ? Visibility.Visible : Visibility.Collapsed;
        }

        triggerBox.SelectionChanged += (_, _) => SyncTrigger();
        SyncTrigger();

        foreach (var action in rule.Actions)
        {
            AddActionRow(action);
        }

        RelayoutActions();

        var body = new StackPanel { Spacing = 12, Width = 520 };
        body.Children.Add(nameBox);
        body.Children.Add(typeSelector);
        body.Children.Add(cooldownPanel);
        body.Children.Add(new TextBlock { Text = "动作链（按顺序执行）", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        body.Children.Add(_actionsHost);
        body.Children.Add(addAction);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = existing is null ? "新建规则" : "编辑规则",
            Content = new ScrollViewer
            {
                MaxHeight = 560,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = body,
            },
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        rule.Name = string.IsNullOrWhiteSpace(nameBox.Text) ? "未命名规则" : nameBox.Text.Trim();
        rule.TriggerType = triggerBox.SelectedIndex == 1 ? AutomationTrigger.Time : AutomationTrigger.Property;
        rule.CooldownSeconds = double.IsNaN(cooldownBox.Value) ? 0 : (int)cooldownBox.Value;

        if (rule.TriggerType == AutomationTrigger.Time)
        {
            rule.Time = (timePicker.SelectedTime ?? new TimeSpan(7, 0, 0)).ToString(@"hh\:mm");
        }
        else
        {
            var device = deviceBox.SelectedItem as DeviceOption;
            var property = propertyBox.SelectedItem as MiotProperty;

            rule.Did = device?.Did;
            rule.DeviceName = device?.Name;
            rule.PropertyKey = property is null ? null : DeviceHub.PropertyKey(property.Service.Iid, property.Iid);
            rule.PropertyName = property is null ? null : ControlFormatter.Label(property);
            rule.Operator = operatorBox.SelectedIndex >= 0 ? Operators[operatorBox.SelectedIndex].Value : ">";
            rule.Value = readTriggerValue();
        }

        rule.Actions = CollectActions();

        ViewModel.SaveRule(rule);
        StatusText.Text = ViewModel.Status;
    }

    /// <summary>把动作行重建到容器里（行数变化后调用）。</summary>
    private void RelayoutActions()
    {
        if (_actionsHost is null)
        {
            return;
        }

        _actionsHost.Children.Clear();
        foreach (var row in _rows)
        {
            _actionsHost.Children.Add(row.Root);
        }

        if (_rows.Count == 0)
        {
            _actionsHost.Children.Add(new TextBlock
            {
                Text = "还没有动作。规则触发后什么都不做，加一个吧。",
                Style = (Style)Application.Current.Resources["CaptionStyle"],
                TextWrapping = TextWrapping.Wrap,
            });
        }
    }

    private void AddActionRow(AutomationAction action)
    {
        if (_rows.Count >= 6 || _actionsHost is null)
        {
            return;
        }

        var typeBox = new ComboBox { MinWidth = 120 };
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

        var deviceBox = new ComboBox
        {
            MinWidth = 140,
            DisplayMemberPath = "Name",
            ItemsSource = ViewModel.Devices,
        };
        deviceBox.SelectedIndex = ViewModel.Devices.ToList().FindIndex(device => device.Did == action.Did);

        var propertyBox = new ComboBox { MinWidth = 140 };
        var valueHost = new ContentControl();
        var readValue = new Func<string?>(() => action.Value);

        var sceneBox = new ComboBox
        {
            MinWidth = 180,
            DisplayMemberPath = "Name",
            ItemsSource = ViewModel.Scenes,
        };
        sceneBox.SelectedIndex = ViewModel.Scenes.ToList().FindIndex(scene => scene.Id == action.SceneId);

        var delayBox = new NumberBox
        {
            Minimum = 0,
            Maximum = 300,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
            Value = Math.Clamp(action.DelaySeconds, 0, 300),
            MinWidth = 120,
        };

        var messageBox = new TextBox
        {
            PlaceholderText = "通知正文，可用 {rule} / {message} / {reason}",
            MinWidth = 240,
        };

        var remove = new Button { Content = "移除" };

        var top = new Grid { ColumnSpacing = 8 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        top.Children.Add(typeBox);
        Grid.SetColumn(deviceBox, 1);
        top.Children.Add(deviceBox);
        Grid.SetColumn(propertyBox, 2);
        top.Children.Add(propertyBox);
        Grid.SetColumn(remove, 3);
        top.Children.Add(remove);

        var bottom = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        bottom.Children.Add(valueHost);
        bottom.Children.Add(sceneBox);
        bottom.Children.Add(delayBox);
        bottom.Children.Add(messageBox);

        var root = new StackPanel { Spacing = 8 };
        root.Children.Add(top);
        root.Children.Add(bottom);

        var row = new ActionRowEditor
        {
            Action = action,
            TypeBox = typeBox,
            DeviceBox = deviceBox,
            PropertyBox = propertyBox,
            ValueHost = valueHost,
            SceneBox = sceneBox,
            DelayBox = delayBox,
            MessageBox = messageBox,
            ReadValue = () => readValue(),
            Root = new Border
            {
                Style = (Style)Application.Current.Resources["ShellInsetCardStyle"],
                Padding = new Thickness(10),
                Child = root,
            },
        };

        void Sync()
        {
            var type = typeBox.SelectedIndex switch
            {
                1 => AutomationActionKind.Scene,
                2 => AutomationActionKind.Delay,
                3 => AutomationActionKind.Notify,
                _ => AutomationActionKind.Property,
            };

            deviceBox.Visibility = type == AutomationActionKind.Property ? Visibility.Visible : Visibility.Collapsed;
            propertyBox.Visibility = type == AutomationActionKind.Property ? Visibility.Visible : Visibility.Collapsed;
            valueHost.Visibility = type == AutomationActionKind.Property ? Visibility.Visible : Visibility.Collapsed;
            sceneBox.Visibility = type == AutomationActionKind.Scene ? Visibility.Visible : Visibility.Collapsed;
            delayBox.Visibility = type == AutomationActionKind.Delay ? Visibility.Visible : Visibility.Collapsed;
            messageBox.Visibility = type == AutomationActionKind.Notify ? Visibility.Visible : Visibility.Collapsed;
        }

        typeBox.SelectionChanged += (_, _) => Sync();

        deviceBox.SelectionChanged += async (_, _) =>
        {
            var did = (deviceBox.SelectedItem as DeviceOption)?.Did;
            IReadOnlyList<MiotProperty> properties = did is null ? Array.Empty<MiotProperty>() : await ViewModel.GetPropertiesAsync(did);

            propertyBox.ItemsSource = properties;
            propertyBox.DisplayMemberPath = nameof(MiotProperty.Description);

            var index = properties.ToList().FindIndex(property =>
                DeviceHub.PropertyKey(property.Service.Iid, property.Iid) == action.PropertyKey);
            propertyBox.SelectedIndex = index >= 0 ? index : properties.Count > 0 ? 0 : -1;
        };

        propertyBox.SelectionChanged += (_, _) =>
        {
            var property = propertyBox.SelectedItem as MiotProperty;
            var (editor, read) = BuildValueEditor(property, action.Value);
            readValue = read;
            valueHost.Content = editor;
        };

        remove.Click += (_, _) =>
        {
            _rows.Remove(row);
            RelayoutActions();
        };

        _rows.Add(row);

        // 首次进入：按当前设备把属性下拉填上
        if (action.Did is { Length: > 0 } did)
        {
            _ = LoadPropertiesAsync(did, propertyBox, action.PropertyKey);
        }

        Sync();
    }

    private async Task LoadPropertiesAsync(string did, ComboBox propertyBox, string? selectedKey)
    {
        var properties = await ViewModel.GetPropertiesAsync(did);
        propertyBox.ItemsSource = properties;
        propertyBox.DisplayMemberPath = nameof(MiotProperty.Description);

        var index = properties.ToList().FindIndex(property =>
            DeviceHub.PropertyKey(property.Service.Iid, property.Iid) == selectedKey);
        propertyBox.SelectedIndex = index >= 0 ? index : properties.Count > 0 ? 0 : -1;
    }

    /// <summary>把编辑器里的动作行读回模型。</summary>
    private List<AutomationAction> CollectActions()
    {
        var actions = new List<AutomationAction>();

        foreach (var row in _rows)
        {
            var type = row.TypeBox.SelectedIndex switch
            {
                1 => AutomationActionKind.Scene,
                2 => AutomationActionKind.Delay,
                3 => AutomationActionKind.Notify,
                _ => AutomationActionKind.Property,
            };

            var device = row.DeviceBox.SelectedItem as DeviceOption;
            var property = row.PropertyBox.SelectedItem as MiotProperty;
            var scene = row.SceneBox.SelectedItem as MiHome.Scenes.MijiaScene;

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
                DelaySeconds = type == AutomationActionKind.Delay && !double.IsNaN(row.DelayBox.Value)
                    ? (int)row.DelayBox.Value
                    : 0,
                Message = type == AutomationActionKind.Notify ? row.MessageBox.Text.Trim() : null,
            });
        }

        return actions;
    }

    // ---------------------------------------------------------------- 值编辑器

    private static readonly (string Label, string Value)[] Operators =
    {
        ("大于 >", ">"),
        ("不小于 ≥", ">="),
        ("小于 <", "<"),
        ("不大于 ≤", "<="),
        ("等于 =", "=="),
        ("不等于 ≠", "!="),
    };

    /// <summary>按属性类型给一个取值编辑器：布尔/枚举用下拉，数值用数字框，其余用文本框。</summary>
    private static (FrameworkElement Element, Func<string?> Read) BuildValueEditor(MiotProperty? property, string? current)
    {
        if (property is null)
        {
            var box = new TextBox { PlaceholderText = "取值", Text = current ?? string.Empty, MinWidth = 120 };
            return (box, () => box.Text.Trim());
        }

        if (property.Format == MiotFormat.Bool)
        {
            var combo = new ComboBox { MinWidth = 100, SelectedIndex = IsOn(current) ? 0 : 1 };
            combo.Items.Add("开");
            combo.Items.Add("关");
            return (combo, () => combo.SelectedIndex == 0 ? "开" : "关");
        }

        if (property.ValueList.Count > 0)
        {
            var combo = new ComboBox
            {
                MinWidth = 140,
                ItemsSource = property.ValueList.Select(item => item.Display).ToList(),
            };
            var index = property.ValueList.ToList().FindIndex(item => item.Display == current);
            combo.SelectedIndex = index >= 0 ? index : 0;
            return (combo, () => combo.SelectedItem as string);
        }

        if (property.Format is MiotFormat.Int or MiotFormat.UInt or MiotFormat.Float)
        {
            var (min, max, _) = ControlFormatter.Range(property);
            var number = new NumberBox
            {
                Minimum = min,
                Maximum = max,
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
                Value = double.TryParse(current, out var parsed) ? parsed : min,
                MinWidth = 120,
            };

            return (number, () => double.IsNaN(number.Value) ? string.Empty : number.Value.ToString("0.###"));
        }

        var text = new TextBox { PlaceholderText = "取值", Text = current ?? string.Empty, MinWidth = 120 };
        return (text, () => text.Text.Trim());
    }

    private static bool IsOn(string? text) => text?.Trim() is "开" or "1" or "true" or "on";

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
    private sealed class ActionRowEditor
    {
        public required AutomationAction Action { get; init; }

        public required ComboBox TypeBox { get; init; }

        public required ComboBox DeviceBox { get; init; }

        public required ComboBox PropertyBox { get; init; }

        public required ContentControl ValueHost { get; init; }

        public required ComboBox SceneBox { get; init; }

        public required NumberBox DelayBox { get; init; }

        public required TextBox MessageBox { get; init; }

        public required Func<string?> ReadValue { get; set; }

        public required UIElement Root { get; init; }
    }
}
