using MiHome.Desktop.Controls;
using MiHome.Desktop.Services;
using MiHome.Desktop.ViewModels;
using MiHome.Spec;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace MiHome.Desktop.Views;

/// <summary>设备详情页：按 MIoT-Spec 现画控件，不区分型号。</summary>
public sealed partial class DeviceDetailPage : Page
{
    private readonly Dictionary<string, Action> _refreshers = new(StringComparer.Ordinal);
    private readonly DeviceTrendViewModel _trend;
    private string _did = string.Empty;

    /// <summary>创建页面。</summary>
    public DeviceDetailPage()
    {
        InitializeComponent();
        ViewModel = new DeviceDetailViewModel(App.Current.Hub);
        _trend = new DeviceTrendViewModel(App.Current.Hub);
        Unloaded += OnUnloaded;
    }

    /// <summary>视图模型。</summary>
    public DeviceDetailViewModel ViewModel { get; }

    /// <inheritdoc />
    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        _did = e.Parameter as string ?? string.Empty;

        // 前进/后退可能让同一实例再次进入：先摘再挂，避免重复回调
        App.Current.Hub.ValueChanged -= OnHubValueChanged;
        App.Current.Hub.ValueChanged += OnHubValueChanged;
        SubscribeHistory();

        await ViewModel.LoadAsync(_did);
        _trend.Load(_did);
        Render();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        App.Current.Hub.ValueChanged -= OnHubValueChanged;

        if (App.Current.History is { } sampler)
        {
            sampler.Sampled -= OnSampled;
        }
    }

    private void SubscribeHistory()
    {
        if (App.Current.History is not { } sampler)
        {
            return;
        }

        sampler.Sampled -= OnSampled;
        sampler.Sampled += OnSampled;
    }

    /// <summary>后台刚采样完：把当前这台的曲线按最新数据重画一次。</summary>
    private void OnSampled(object? sender, EventArgs e)
    {
        if (_did.Length == 0)
        {
            return;
        }

        DispatcherQueue.TryEnqueue(() =>
        {
            _trend.Load(_did);
            Render();
        });
    }

    private void Render()
    {
        NameText.Text = ViewModel.Name;
        StatusText.Text = ViewModel.Status;
        BodyHost.Children.Clear();
        _refreshers.Clear();

        if (!ViewModel.HasSpec)
        {
            BodyHost.Children.Add(BuildNotice(
                "这台设备没有公开的功能规格",
                $"{ViewModel.SpecError}\n\n常见于纯蓝牙传感器：可以正常显示与改名，但给不出控制面板。"));
            return;
        }

        foreach (var section in ViewModel.Sections)
        {
            BodyHost.Children.Add(BuildSectionHeader(section));
            BodyHost.Children.Add(BuildSectionCard(section));
        }

        BodyHost.Children.Add(new TextBlock
        {
            Text = "趋势",
            Style = (Style)Application.Current.Resources["SectionTitleStyle"],
            Margin = new Thickness(2, 14, 0, 6),
        });

        BodyHost.Children.Add(BuildTrendCard());

        if (ViewModel.Actions.Count > 0)
        {
            BodyHost.Children.Add(new TextBlock
            {
                Text = "动作",
                Style = (Style)Application.Current.Resources["SectionTitleStyle"],
                Margin = new Thickness(2, 14, 0, 6),
            });

            BodyHost.Children.Add(BuildActionCard());
        }

        if (ViewModel.Sections.Count == 0 && ViewModel.Actions.Count == 0)
        {
            BodyHost.Children.Add(BuildNotice("规格里没有可操作的属性", "该设备的规格只包含设备信息，没有可读写的属性。"));
        }
    }

    private static TextBlock BuildSectionHeader(ControlSectionViewModel section) => new()
    {
        Text = section.Name,
        Style = (Style)Application.Current.Resources["SectionTitleStyle"],
    };

    private static Border BuildSectionCard(ControlSectionViewModel section)
    {
        var panel = new StackPanel { Spacing = 2 };

        for (var i = 0; i < section.Rows.Count; i++)
        {
            var row = section.Rows[i];
            panel.Children.Add(BuildRow(row));
        }

        return new Border
        {
            Style = (Style)Application.Current.Resources["CardBorderStyle"],
            Child = panel,
        };
    }

    private static Grid BuildRow(ControlRowViewModel row)
    {
        var grid = new Grid
        {
            Padding = new Thickness(2, 6, 2, 6),
            ColumnSpacing = 16,
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var labels = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        labels.Children.Add(new TextBlock
        {
            Text = row.Label,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        labels.Children.Add(new TextBlock
        {
            Text = row.Description,
            Style = (Style)Application.Current.Resources["CaptionStyle"],
        });

        var host = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };

        host.Children.Add(BuildControl(row));

        grid.Children.Add(labels);
        Grid.SetColumn(host, 1);
        grid.Children.Add(host);
        return grid;
    }

    private static FrameworkElement BuildControl(ControlRowViewModel row)
    {
        switch (row.Kind)
        {
            case ControlKind.Toggle:
            {
                var toggle = new ToggleSwitch
                {
                    IsOn = row.BoolValue,
                    IsEnabled = row.Writable,
                    MinWidth = 0,
                    OnContent = string.Empty,
                    OffContent = string.Empty,
                };
                toggle.Toggled += (_, _) => row.BoolValue = toggle.IsOn;
                return toggle;
            }

            case ControlKind.Number:
            {
                var value = new TextBlock
                {
                    Text = row.ValueText,
                    MinWidth = 74,
                    TextAlignment = TextAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                };

                var slider = new Slider
                {
                    Width = 190,
                    Minimum = row.Min,
                    Maximum = row.Max,
                    StepFrequency = row.Step > 0 ? row.Step : 1,
                    Value = row.Number,
                    IsEnabled = row.Writable,
                };

                // 拖动时只改数字，松手才真的写云端：一次拖动否则会打出几十个请求
                slider.ValueChanged += (_, e) => row.Number = e.NewValue;
                slider.PointerCaptureLost += async (_, _) => await row.CommitNumberAsync();

                row.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(ControlRowViewModel.ValueText))
                    {
                        value.Text = row.ValueText;
                    }

                    if (e.PropertyName == nameof(ControlRowViewModel.Number)
                        && Math.Abs(slider.Value - row.Number) > 0.001)
                    {
                        slider.Value = row.Number;
                    }
                };

                var host = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                host.Children.Add(slider);
                host.Children.Add(value);
                return host;
            }

            case ControlKind.Choice:
            {
                var combo = new ComboBox
                {
                    MinWidth = 150,
                    ItemsSource = row.Options,
                    SelectedIndex = row.SelectedIndex,
                    IsEnabled = row.Writable,
                };
                combo.SelectionChanged += (_, _) => row.SelectedIndex = combo.SelectedIndex;

                row.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(ControlRowViewModel.SelectedIndex)
                        && combo.SelectedIndex != row.SelectedIndex
                        && row.SelectedIndex >= 0)
                    {
                        combo.SelectedIndex = row.SelectedIndex;
                    }
                };

                return combo;
            }

            default:
            {
                var text = new TextBlock
                {
                    Text = row.ValueText,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 260,
                    TextAlignment = TextAlignment.Right,
                };
                row.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(ControlRowViewModel.ValueText))
                    {
                        text.Text = row.ValueText;
                    }
                };
                return text;
            }
        }
    }

    private Border BuildActionCard()
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };

        foreach (var action in ViewModel.Actions)
        {
            var button = new Button { Content = action.Label };
            var captured = action;
            button.Click += async (_, _) => await ConfirmAndRunAsync(captured);
            panel.Children.Add(button);
        }

        return new Border
        {
            Style = (Style)Application.Current.Resources["CardBorderStyle"],
            Child = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollMode = ScrollMode.Auto,
                Content = panel,
            },
        };
    }

    /// <summary>趋势卡片：时间窗切换、曲线、图例与导出。</summary>
    private Border BuildTrendCard()
    {
        var panel = new StackPanel { Spacing = 12 };

        var bar = new Grid { ColumnSpacing = 12 };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var windows = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var window in _trend.Windows)
        {
            var button = new Button { Content = window.Title };
            if (ReferenceEquals(window, _trend.SelectedWindow))
            {
                button.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
            }

            var captured = window;
            button.Click += (_, _) =>
            {
                if (ReferenceEquals(_trend.SelectedWindow, captured))
                {
                    return;
                }

                _trend.SelectedWindow = captured;
                _trend.Load(_did);
                Render();
            };

            windows.Children.Add(button);
        }

        var export = new Button { Content = "导出 CSV", IsEnabled = _trend.HasSeries };
        export.Click += (_, _) => _ = ExportCsvAsync();
        Grid.SetColumn(export, 1);

        bar.Children.Add(windows);
        bar.Children.Add(export);
        panel.Children.Add(bar);

        panel.Children.Add(new TextBlock
        {
            Text = _trend.Status,
            Style = (Style)Application.Current.Resources["CaptionStyle"],
            TextWrapping = TextWrapping.Wrap,
        });

        var chart = new TrendChart { Height = 150 };
        chart.SetSeries(_trend.ChartSeries);
        panel.Children.Add(chart);

        if (_trend.HasSeries)
        {
            panel.Children.Add(BuildTrendLegend());
        }

        return new Border
        {
            Style = (Style)Application.Current.Resources["CardBorderStyle"],
            Child = panel,
        };
    }

    /// <summary>图例：颜色块 + 属性名 + 最新值 + 区间与均值。</summary>
    private UIElement BuildTrendLegend()
    {
        var panel = new StackPanel { Spacing = 8 };

        foreach (var series in _trend.Series)
        {
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var dot = new Border
            {
                Width = 10,
                Height = 10,
                CornerRadius = new CornerRadius(5),
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(series.Color),
                VerticalAlignment = VerticalAlignment.Center,
            };

            var label = new StackPanel { Spacing = 2 };
            label.Children.Add(new TextBlock { Text = series.Label, TextTrimming = TextTrimming.CharacterEllipsis });
            label.Children.Add(new TextBlock
            {
                Text = $"范围 {series.RangeText} · 均值 {series.AverageText}",
                Style = (Style)Application.Current.Resources["CaptionStyle"],
            });

            var last = new TextBlock
            {
                Text = series.LastText,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
            };

            Grid.SetColumn(label, 1);
            Grid.SetColumn(last, 2);

            row.Children.Add(dot);
            row.Children.Add(label);
            row.Children.Add(last);
            panel.Children.Add(row);
        }

        return panel;
    }

    /// <summary>把当前时间窗的原始采样导成 CSV（UTF-8 带 BOM，Excel 直接双击可读）。</summary>
    private async Task ExportCsvAsync()
    {
        var export = _trend.ExportCsv(_did);
        if (export is not { } file)
        {
            App.Current.Notify("当前时间窗没有可导出的采样点", error: true);
            return;
        }

        try
        {
            var picker = new Windows.Storage.Pickers.FileSavePicker
            {
                SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary,
                SuggestedFileName = Path.GetFileNameWithoutExtension(file.FileName),
            };
            picker.FileTypeChoices.Add("CSV 表格", new List<string> { ".csv" });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, App.Current.WindowHandle);

            var target = await picker.PickSaveFileAsync();
            if (target is null)
            {
                return;
            }

            await Windows.Storage.FileIO.WriteTextAsync(target, file.Content);
            App.Current.Notify($"已导出 {file.Rows} 行 × {file.Columns} 列：{target.Path}");
        }
        catch (Exception ex)
        {
            App.Current.Notify($"导出失败：{ex.Message}", error: true);
        }
    }

    private static Border BuildNotice(string title, string detail)
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(new TextBlock { Text = title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        panel.Children.Add(new TextBlock
        {
            Text = detail,
            TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["CaptionStyle"],
        });

        return new Border
        {
            Style = (Style)Application.Current.Resources["CardBorderStyle"],
            Child = panel,
        };
    }

    private async Task ConfirmAndRunAsync(ActionRowViewModel action)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "执行动作",
            Content = $"确定对「{ViewModel.Name}」执行「{action.Label}」吗？",
            PrimaryButtonText = "执行",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.RunActionAsync(action);
        }
    }

    private async void OnRenameClick(object sender, RoutedEventArgs e)
    {
        var box = new TextBox
        {
            Text = ViewModel.Name,
            PlaceholderText = "留空则恢复云端原名",
            SelectionStart = ViewModel.Name.Length,
        };

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "自定义设备名称",
            Content = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock
                    {
                        Text = "只影响本机显示，不会改动手机端。",
                        Style = (Style)Application.Current.Resources["CaptionStyle"],
                    },
                    box,
                },
            },
            PrimaryButtonText = "保存",
            SecondaryButtonText = ViewModel.HasCustomName ? "恢复云端原名" : string.Empty,
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };

        if (!ViewModel.HasCustomName)
        {
            dialog.SecondaryButtonText = string.Empty;
        }

        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary)
        {
            ViewModel.Rename(box.Text);
            Render();
        }
        else if (result == ContentDialogResult.Secondary)
        {
            ViewModel.Rename(null);
            Render();
        }
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.RefreshValuesAsync();
        StatusText.Text = ViewModel.Status;
    }

    /// <summary>挑卡片副标题上显示哪两项数值。</summary>
    private async void OnMetricsClick(object sender, RoutedEventArgs e)
    {
        var settings = App.Current.Settings;
        settings.CardMetrics.TryGetValue(_did, out var current);

        var rows = ViewModel.Sections
            .SelectMany(section => section.Rows)
            .Where(row => row.Property.Format is MiotFormat.Int or MiotFormat.UInt or MiotFormat.Float)
            .ToList();

        if (rows.Count == 0)
        {
            App.Current.Notify("这台设备没有可显示的数值属性");
            return;
        }

        var panel = new StackPanel { Spacing = 4 };
        var boxes = new List<CheckBox>();

        foreach (var row in rows)
        {
            var box = new CheckBox
            {
                Content = $"{row.Label}（当前 {row.ValueText}）",
                IsChecked = current?.Contains(row.Key) == true,
                Tag = row.Key,
            };
            boxes.Add(box);
            panel.Children.Add(box);
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "卡片外显值",
            Content = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock
                    {
                        Text = "最多选两项，选中的数值会显示在设备卡片上。不选则自动挑温湿度这类主数值。",
                        Style = (Style)Application.Current.Resources["CaptionStyle"],
                        TextWrapping = TextWrapping.Wrap,
                    },
                    new ScrollViewer
                    {
                        MaxHeight = 340,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        Content = panel,
                    },
                },
            },
            PrimaryButtonText = "保存",
            SecondaryButtonText = "恢复自动",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };

        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary)
        {
            var keys = boxes
                .Where(box => box.IsChecked == true)
                .Select(box => (string)box.Tag)
                .Take(2)
                .ToList();

            if (keys.Count == 0)
            {
                settings.CardMetrics.Remove(_did);
            }
            else
            {
                settings.CardMetrics[_did] = keys;
            }

            App.Current.ApplySettings();
            App.Current.Notify("卡片外显值已更新，返回设备列表即可看到");
        }
        else if (result == ContentDialogResult.Secondary)
        {
            settings.CardMetrics.Remove(_did);
            App.Current.ApplySettings();
            App.Current.Notify("已恢复自动挑选");
        }
    }

    private void OnBackClick(object sender, RoutedEventArgs e)
    {
        if (App.Current.ShellFrame is { } frame)
        {
            if (frame.CanGoBack)
            {
                frame.GoBack();
                return;
            }

            frame.Navigate(typeof(DevicesPage));
        }
    }

    private void OnHubValueChanged(object? sender, DeviceValueEventArgs e)
    {
        if (!string.Equals(e.Did, _did, StringComparison.Ordinal))
        {
            return;
        }

        DispatcherQueue.TryEnqueue(() =>
        {
            var row = ViewModel.FindRow(e.Siid, e.Piid);
            row?.RefreshValue(e.Value);
        });
    }
}
