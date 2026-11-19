using System.Windows.Input;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;

namespace MiHome.Desktop.ViewModels;

/// <summary>
/// 设置页「妙享桌面」分区：控制栏位置、标题栏 / 任务栏入口与三个按键。
/// </summary>
/// <remarks>
/// 只是 <see cref="SettingsService"/> 上那几个妙享桌面偏好的轻量门面——
/// 设置页不创建 <see cref="ScreenViewModel"/>（那个带会话、看门狗与轮询，进设置页不该起一轮连接逻辑）。
/// 写入后立即落盘，下次打开妙享桌面时由原生宿主读取。
/// </remarks>
public sealed class SharedDesktopSettingsViewModel : ObservableObject
{
    private readonly SettingsService _settings = AppServices.Settings;
    private string _status = string.Empty;

    public SharedDesktopSettingsViewModel()
    {
        ResetShortcutsCommand = new RelayCommand(ResetShortcuts);
    }

    /// <summary>在任务栏显示妙享桌面入口。</summary>
    public bool TaskbarEntry
    {
        get => _settings.SharedDesktopTaskbarEntry;
        set
        {
            if (value == _settings.SharedDesktopTaskbarEntry)
            {
                return;
            }

            _settings.SharedDesktopTaskbarEntry = value;
            OnPropertyChanged();
            Status = value ? "已在任务栏显示妙享桌面入口" : "已隐藏任务栏里的妙享桌面入口";
        }
    }

    /// <summary>自动隐藏标题栏与虚拟导航键。</summary>
    public bool AutoHideTitleBar
    {
        get => _settings.SharedDesktopAutoHideTitleBar;
        set
        {
            if (value == _settings.SharedDesktopAutoHideTitleBar)
            {
                return;
            }

            _settings.SharedDesktopAutoHideTitleBar = value;
            OnPropertyChanged();
            Status = value ? "妙享桌面会自动隐藏标题栏" : "妙享桌面会保留标题栏";
        }
    }

    /// <summary>控制栏位置：0 隐藏 / 1 左侧 / 2 右侧。</summary>
    public int ControlBarPosition
    {
        get => _settings.MirrorControlBarPosition;
        set
        {
            if (value == _settings.MirrorControlBarPosition)
            {
                return;
            }

            _settings.MirrorControlBarPosition = value;
            NotifyControlBar();
            Status = value switch
            {
                1 => "控制栏已放到左侧",
                2 => "控制栏已放到右侧",
                _ => "控制栏已隐藏",
            };
        }
    }

    public bool ControlBarHidden
    {
        get => ControlBarPosition == 0;
        set
        {
            if (value)
            {
                ControlBarPosition = 0;
            }
        }
    }

    public bool ControlBarLeft
    {
        get => ControlBarPosition == 1;
        set
        {
            if (value)
            {
                ControlBarPosition = 1;
            }
        }
    }

    public bool ControlBarRight
    {
        get => ControlBarPosition == 2;
        set
        {
            if (value)
            {
                ControlBarPosition = 2;
            }
        }
    }

    /// <summary>返回键快捷键。</summary>
    public string ShortcutBack
    {
        get => _settings.SharedDesktopShortcutBack;
        set => SetShortcut(_settings.SharedDesktopShortcutBack, value,
            v => _settings.SharedDesktopShortcutBack = v, nameof(ShortcutBack));
    }

    /// <summary>回到桌面快捷键。</summary>
    public string ShortcutDesktop
    {
        get => _settings.SharedDesktopShortcutDesktop;
        set => SetShortcut(_settings.SharedDesktopShortcutDesktop, value,
            v => _settings.SharedDesktopShortcutDesktop = v, nameof(ShortcutDesktop));
    }

    /// <summary>最近任务快捷键。</summary>
    public string ShortcutRecentTask
    {
        get => _settings.SharedDesktopShortcutRecentTask;
        set => SetShortcut(_settings.SharedDesktopShortcutRecentTask, value,
            v => _settings.SharedDesktopShortcutRecentTask = v, nameof(ShortcutRecentTask));
    }

    public ICommand ResetShortcutsCommand { get; }

    /// <summary>这一分区最近一次写入的反馈。</summary>
    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    private void ResetShortcuts()
    {
        _settings.SharedDesktopShortcutBack = "Alt+B";
        _settings.SharedDesktopShortcutDesktop = "Alt+H";
        _settings.SharedDesktopShortcutRecentTask = "Alt+R";
        OnPropertyChanged(nameof(ShortcutBack));
        OnPropertyChanged(nameof(ShortcutDesktop));
        OnPropertyChanged(nameof(ShortcutRecentTask));
        Status = "快捷键已恢复默认";
    }

    private void SetShortcut(string current, string value, Action<string> apply, string propertyName)
    {
        if (value == current)
        {
            return;
        }

        apply(value);
        OnPropertyChanged(propertyName);
        Status = "快捷键已保存";
    }

    private void NotifyControlBar()
    {
        OnPropertyChanged(nameof(ControlBarPosition));
        OnPropertyChanged(nameof(ControlBarHidden));
        OnPropertyChanged(nameof(ControlBarLeft));
        OnPropertyChanged(nameof(ControlBarRight));
    }
}
