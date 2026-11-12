using System.Collections.ObjectModel;
using MiHome.Cloud.Models;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using MiHome.Devices;
using MiHome.Spec;

namespace MiHome.Desktop.ViewModels;

/// <summary>控件形态：规格里的数据类型决定界面上长什么样。</summary>
public enum ControlKind
{
    /// <summary>布尔 → 开关。</summary>
    Toggle,

    /// <summary>数值 → 滑块。</summary>
    Number,

    /// <summary>枚举 → 下拉框。</summary>
    Choice,

    /// <summary>只读或字符串 → 文本。</summary>
    Text,
}

/// <summary>详情页里的一个属性行。</summary>
public sealed class ControlRowViewModel : ObservableObject
{
    private string _valueText = "—";
    private bool _boolValue;
    private double _number;
    private int _selectedIndex = -1;
    private bool _syncing;
    private bool _busy;

    /// <summary>对应属性。</summary>
    public required MiotProperty Property { get; init; }

    /// <summary>控件形态。</summary>
    public ControlKind Kind { get; init; }

    /// <summary>标题。</summary>
    public string Label { get; init; } = string.Empty;

    /// <summary>副标题：类型、范围、只读说明。</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>属性键（<c>siid.piid</c>）。</summary>
    public string Key => DeviceHub.PropertyKey(Property.Service.Iid, Property.Iid);

    /// <summary>是否可写。</summary>
    public bool Writable => Property.Writable;

    /// <summary>可读且可写的行才画控件。</summary>
    public bool Interactive => Kind is not ControlKind.Text;

    /// <summary>枚举选项文案。</summary>
    public IReadOnlyList<string> Options { get; init; } = Array.Empty<string>();

    /// <summary>滑块下限。</summary>
    public double Min { get; init; }

    /// <summary>滑块上限。</summary>
    public double Max { get; init; } = 100;

    /// <summary>滑块步长。</summary>
    public double Step { get; init; } = 1;

    /// <summary>当前值的可读文案。</summary>
    public string ValueText
    {
        get => _valueText;
        set => SetProperty(ref _valueText, value);
    }

    /// <summary>开关状态。</summary>
    public bool BoolValue
    {
        get => _boolValue;
        set
        {
            if (!SetProperty(ref _boolValue, value) || _syncing)
            {
                return;
            }

            _ = WriteAsync(() => Writer?.SetBoolAsync(this, value) ?? Task.CompletedTask);
        }
    }

    /// <summary>滑块数值。</summary>
    public double Number
    {
        get => _number;
        set
        {
            if (!SetProperty(ref _number, value))
            {
                return;
            }

            // 拖动过程中只更新文案，松手才写云端（见 CommitNumberAsync）
            if (Kind == ControlKind.Number)
            {
                ValueText = Compose(value);
            }
        }
    }

    /// <summary>下拉选中项。</summary>
    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (!SetProperty(ref _selectedIndex, value) || _syncing || value < 0)
            {
                return;
            }

            _ = WriteAsync(() => Writer?.SetChoiceAsync(this, value) ?? Task.CompletedTask);
        }
    }

    /// <summary>是否正在写入。</summary>
    public bool Busy
    {
        get => _busy;
        set => SetProperty(ref _busy, value);
    }

    /// <summary>写入回调（由视图模型注入）。</summary>
    public IControlWriter? Writer { get; set; }

    /// <summary>把外部（推送/刷新）的新值写进来，不触发回写。</summary>
    public void RefreshValue(object? value)
    {
        _syncing = true;
        try
        {
            ValueText = ControlFormatter.Compose(Property, value);

            switch (Kind)
            {
                case ControlKind.Toggle:
                    BoolValue = ControlFormatter.AsBool(value);
                    break;
                case ControlKind.Number:
                    Number = ControlFormatter.SafeNumber(value);
                    break;
                case ControlKind.Choice:
                    SelectedIndex = IndexOfValue(value);
                    break;
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>滑块松手时调用：把值写到云端。</summary>
    public async Task CommitNumberAsync()
    {
        if (Kind != ControlKind.Number || Writer is null)
        {
            return;
        }

        await WriteAsync(() => Writer.SetNumberAsync(this, Number));
    }

    private int IndexOfValue(object? value)
    {
        if (Options.Count == 0 || value is null)
        {
            return -1;
        }

        var number = Convert.ToInt64(ControlFormatter.SafeNumber(value));
        for (var i = 0; i < Property.ValueList.Count; i++)
        {
            if (Convert.ToInt64(ControlFormatter.SafeNumber(Property.ValueList[i].Value)) == number)
            {
                return i;
            }
        }

        return -1;
    }

    private string Compose(double value)
    {
        var unit = ControlFormatter.Unit(Property);
        var text = ControlFormatter.Number(value);
        return string.IsNullOrEmpty(unit) ? text : $"{text} {unit}";
    }

    private async Task WriteAsync(Func<Task> action)
    {
        Busy = true;
        try
        {
            await action();
        }
        finally
        {
            Busy = false;
        }
    }
}

/// <summary>属性写入回调，由详情页视图模型实现。</summary>
public interface IControlWriter
{
    /// <summary>写布尔值。</summary>
    Task SetBoolAsync(ControlRowViewModel row, bool value);

    /// <summary>写数值。</summary>
    Task SetNumberAsync(ControlRowViewModel row, double value);

    /// <summary>写枚举。</summary>
    Task SetChoiceAsync(ControlRowViewModel row, int index);
}

/// <summary>按服务分组的一组属性。</summary>
public sealed class ControlSectionViewModel
{
    /// <summary>服务名（如「灯光」「环境」）。</summary>
    public required string Name { get; init; }

    /// <summary>服务描述，作为分组副标题。</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>属性行。</summary>
    public ObservableCollection<ControlRowViewModel> Rows { get; } = new();
}

/// <summary>可执行的动作。</summary>
public sealed class ActionRowViewModel
{
    /// <summary>动作。</summary>
    public required MiotAction Action { get; init; }

    /// <summary>按钮文案。</summary>
    public string Label => string.IsNullOrWhiteSpace(Action.Description) ? Action.Name : Action.Description;

    /// <summary>动作名（用于提示）。</summary>
    public string FullName => Action.FullName;
}

/// <summary>设备详情页视图模型。</summary>
public sealed class DeviceDetailViewModel : ObservableObject, IControlWriter
{
    private readonly DeviceHub _hub;

    private string _name = string.Empty;
    private string _status = string.Empty;
    private string _model = string.Empty;
    private string _room = string.Empty;
    private string _glyph = DeviceGlyphs.Default;
    private bool _hasSpec;
    private string? _specError;
    private bool _isBusy;

    /// <summary>创建设备详情视图模型。</summary>
    public DeviceDetailViewModel(DeviceHub hub) => _hub = hub;

    /// <summary>设备 id。</summary>
    public string Did { get; private set; } = string.Empty;

    /// <summary>显示名。</summary>
    public string Name
    {
        get => _name;
        private set => SetProperty(ref _name, value);
    }

    /// <summary>状态行：在线状态 · 型号 · 通道。</summary>
    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    /// <summary>型号。</summary>
    public string Model
    {
        get => _model;
        private set => SetProperty(ref _model, value);
    }

    /// <summary>房间。</summary>
    public string Room
    {
        get => _room;
        private set => SetProperty(ref _room, value);
    }

    /// <summary>页头的品类图标字形（灯 / 插座 / 传感器…）。</summary>
    public string Glyph
    {
        get => _glyph;
        private set => SetProperty(ref _glyph, value);
    }

    /// <summary>是否有规格。</summary>
    public bool HasSpec
    {
        get => _hasSpec;
        private set => SetProperty(ref _hasSpec, value);
    }

    /// <summary>规格缺失原因。</summary>
    public string? SpecError
    {
        get => _specError;
        private set => SetProperty(ref _specError, value);
    }

    /// <summary>是否正在加载。</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    /// <summary>属性分组。</summary>
    public ObservableCollection<ControlSectionViewModel> Sections { get; } = new();

    /// <summary>动作列表。</summary>
    public ObservableCollection<ActionRowViewModel> Actions { get; } = new();

    /// <summary>应用了自定义名称（可一键恢复）。</summary>
    public bool HasCustomName => _hub.Settings.CustomNameFor(Did) is not null;

    /// <summary>加载设备详情。</summary>
    public async Task LoadAsync(string did, bool refresh = true)
    {
        Did = did;
        IsBusy = true;

        try
        {
            await _hub.EnsureLoadedAsync();

            var info = _hub.Devices.FirstOrDefault(d => string.Equals(d.Did, did, StringComparison.Ordinal));
            if (info is null)
            {
                Status = "设备不存在或已被移除";
                SpecError = "设备不在当前账号的设备列表里";
                return;
            }

            var spec = _hub.FindSpec(did) ?? await _hub.LoadSpecAsync(info);
            Glyph = DeviceGlyphs.Resolve(info, spec);

            Name = _hub.DisplayName(info);
            Model = info.Model ?? "未知型号";
            Room = DeviceHub.RoomOf(info);
            OnPropertyChanged(nameof(HasCustomName));

            if (refresh && info.IsOnline != false)
            {
                try
                {
                    await _hub.ReadValuesAsync(new[] { did });
                }
                catch (Exception ex)
                {
                    App.Current.Notify($"读取属性失败：{ex.Message}", error: true);
                }
            }

            Status = $"{(info.IsOnline == false ? "离线" : "在线")} · {Model}"
                     + (_hub.ChannelOf(did) is { } channel ? $" · {channel}" : string.Empty);

            if (spec is null)
            {
                HasSpec = false;
                SpecError = _hub.SpecError(did) ?? "该设备在云端没有下发功能规格";
                Sections.Clear();
                Actions.Clear();
                return;
            }

            HasSpec = true;
            SpecError = null;
            BuildSpec(spec);
        }
        catch (Exception ex)
        {
            Status = $"加载失败：{ex.Message}";
            App.Current.Notify(Status, error: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>只重读数值（详情页的刷新按钮）。</summary>
    public async Task RefreshValuesAsync()
    {
        if (string.IsNullOrEmpty(Did))
        {
            return;
        }

        IsBusy = true;
        try
        {
            await _hub.ReadValuesAsync(new[] { Did });
            ApplySnapshot();
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>把缓存里的最新值铺到控件上。</summary>
    public void ApplySnapshot()
    {
        var values = _hub.Snapshot(Did);
        foreach (var section in Sections)
        {
            foreach (var row in section.Rows)
            {
                if (values.TryGetValue(row.Key, out var value))
                {
                    row.RefreshValue(value);
                }
            }
        }
    }

    /// <summary>按 <c>siid.piid</c> 找一行。</summary>
    public ControlRowViewModel? FindRow(int siid, int piid)
        => Sections.SelectMany(s => s.Rows)
            .FirstOrDefault(r => r.Property.Service.Iid == siid && r.Property.Iid == piid);

    /// <summary>改设备名（传 <c>null</c> 表示恢复云端原名）。</summary>
    public void Rename(string? name)
    {
        var settings = _hub.Settings;

        if (string.IsNullOrWhiteSpace(name))
        {
            settings.CustomNames.Remove(Did);
        }
        else
        {
            settings.CustomNames[Did] = name.Trim();
        }

        App.Current.ApplySettings();

        var info = _hub.Devices.FirstOrDefault(d => string.Equals(d.Did, Did, StringComparison.Ordinal));
        Name = info is null ? Did : _hub.DisplayName(info);
        OnPropertyChanged(nameof(HasCustomName));
    }

    private void BuildSpec(MiotSpec spec)
    {
        Sections.Clear();
        Actions.Clear();

        var values = _hub.Snapshot(Did);

        // 多键面板的虚拟子设备只负责自己那一路：另外两路的开关/动作画出来只会让人开错灯。
        // 用与卡片同一套选路规则（先按 siid 精确匹配、对不上再按顺序兜底），规格通道稀疏时也一致。
        var gang = MultiGangDevice.ChannelOf(Did);
        var ownSiid = gang is null ? null : MultiGangDevice.FindPowerProperty(spec, gang)?.Service.Iid;

        bool IsForeignGang(MiotService service)
            => ownSiid is { } mine
               && service.Iid != mine
               && service.Properties.Any(MultiGangDevice.IsPowerProperty);

        foreach (var service in spec.Services)
        {
            if (IsForeignGang(service))
            {
                continue;
            }

            var rows = service.Properties
                .Where(p => p.Readable || p.Writable)
                .Where(p => p.Service.Iid != 1)
                .ToList();

            if (rows.Count == 0)
            {
                continue;
            }

            var section = new ControlSectionViewModel
            {
                Name = string.IsNullOrWhiteSpace(service.Description) ? service.Name : service.Description,
                Description = service.Name,
            };

            foreach (var property in rows)
            {
                section.Rows.Add(CreateRow(property, values));
            }

            Sections.Add(section);
        }

        foreach (var action in spec.Actions.Where(a => a.In.Count == 0))
        {
            if (IsForeignGang(action.Service))
            {
                continue;
            }

            Actions.Add(new ActionRowViewModel { Action = action });
        }
    }

    private ControlRowViewModel CreateRow(MiotProperty property, Dictionary<string, object?> values)
    {
        var kind = property switch
        {
            _ when !property.Writable && property.Format != MiotFormat.Bool => ControlKind.Text,
            _ when property.Format == MiotFormat.Bool => ControlKind.Toggle,
            _ when property.ValueList.Count > 0 => ControlKind.Choice,
            _ when property.Format is MiotFormat.Int or MiotFormat.UInt or MiotFormat.Float => ControlKind.Number,
            _ => ControlKind.Text,
        };

        // 只读的开关也给控件（禁用态），用户能看到状态
        if (!property.Writable && property.Format == MiotFormat.Bool)
        {
            kind = ControlKind.Toggle;
        }

        var (min, max, step) = ControlFormatter.Range(property);

        var row = new ControlRowViewModel
        {
            Property = property,
            Kind = kind,
            Label = ControlFormatter.Label(property),
            Description = BuildDescription(property, min, max),
            Options = property.ValueList.Select(v => v.Display).ToList(),
            Min = min,
            Max = max,
            Step = step,
            Writer = this,
        };

        var key = DeviceHub.PropertyKey(property.Service.Iid, property.Iid);
        row.RefreshValue(values.TryGetValue(key, out var value) ? value : null);
        return row;
    }

    private static string BuildDescription(MiotProperty property, double min, double max)
    {
        if (!property.Writable)
        {
            return "只读";
        }

        return property.Format switch
        {
            MiotFormat.Bool => "可开关",
            MiotFormat.String => "文本",
            _ when property.ValueList.Count > 0 => $"{property.ValueList.Count} 个可选值",
            _ => $"{ControlFormatter.Number(min)} – {ControlFormatter.Number(max)}{Suffix(property)}",
        };

        static string Suffix(MiotProperty property)
        {
            var unit = ControlFormatter.Unit(property);
            return string.IsNullOrEmpty(unit) ? string.Empty : $" {unit}";
        }
    }

    // ---------------------------------------------------------------- 写入

    /// <inheritdoc />
    public async Task SetBoolAsync(ControlRowViewModel row, bool value)
        => await WriteAsync(row, value);

    /// <inheritdoc />
    public async Task SetNumberAsync(ControlRowViewModel row, double value)
        => await WriteAsync(row, value);

    /// <inheritdoc />
    public async Task SetChoiceAsync(ControlRowViewModel row, int index)
    {
        if (index < 0 || index >= row.Property.ValueList.Count)
        {
            return;
        }

        var raw = row.Property.ValueList[index].Value;
        await WriteAsync(row, raw);
    }

    private async Task WriteAsync(ControlRowViewModel row, object? value)
    {
        try
        {
            var result = await _hub.SetPropertyAsync(Did, row.Property, value);
            if (result.Code is not (0 or 1))
            {
                App.Current.Notify($"{row.Label} 写入失败：code={result.Code}", error: true);
                ApplySnapshot();
                return;
            }

            row.RefreshValue(value);
        }
        catch (ArgumentException ex)
        {
            App.Current.Notify($"{row.Label} 取值不合法：{ex.Message}", error: true);
            ApplySnapshot();
        }
        catch (Exception ex)
        {
            App.Current.Notify($"{row.Label} 写入失败：{ex.Message}", error: true);
            ApplySnapshot();
        }
    }

    /// <summary>执行动作。</summary>
    public async Task RunActionAsync(ActionRowViewModel action)
    {
        try
        {
            var result = await _hub.RunActionAsync(Did, action.Action.Service.Iid, action.Action.Iid);
            if (result.Code is not (0 or 1))
            {
                App.Current.Notify($"动作「{action.Label}」执行失败：code={result.Code}", error: true);
                return;
            }

            App.Current.Notify($"已执行「{action.Label}」");
        }
        catch (Exception ex)
        {
            App.Current.Notify($"动作「{action.Label}」执行失败：{ex.Message}", error: true);
        }
    }
}
