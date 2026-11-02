using System.Collections.ObjectModel;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using Microsoft.UI.Xaml;

namespace MiHome.Desktop.ViewModels;

/// <summary>一张场景卡片。</summary>
public sealed class SceneTileViewModel : ObservableObject
{
    private string _status = string.Empty;
    private bool _running;

    /// <summary>场景 id。</summary>
    public required string Id { get; init; }

    /// <summary>场景名。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>所属家庭。</summary>
    public string HomeName { get; set; } = string.Empty;

    /// <summary>中枢网关本地也保存了该场景。</summary>
    public bool Local { get; init; }

    /// <summary>来源标签。</summary>
    public string SourceText => Local ? "本地可执行" : "云端执行";

    /// <summary>最近一次执行结果。</summary>
    public string Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }

    /// <summary>是否正在执行。</summary>
    public bool Running
    {
        get => _running;
        set
        {
            if (SetProperty(ref _running, value))
            {
                OnPropertyChanged(nameof(IdleVisibility));
                OnPropertyChanged(nameof(RunVisibility));
            }
        }
    }

    /// <summary>空闲时显示的按钮。</summary>
    public Visibility IdleVisibility => Running ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>执行中显示进度环。</summary>
    public Visibility RunVisibility => Running ? Visibility.Visible : Visibility.Collapsed;
}

/// <summary>场景页视图模型。</summary>
public sealed class ScenesPageViewModel : ObservableObject
{
    private readonly DeviceHub _hub;
    private string _status = "正在读取场景…";
    private bool _isBusy;
    private bool _isEmpty;

    /// <summary>创建场景页视图模型。</summary>
    public ScenesPageViewModel(DeviceHub hub) => _hub = hub;

    /// <summary>场景卡片。</summary>
    public ObservableCollection<SceneTileViewModel> Scenes { get; } = new();

    /// <summary>状态行。</summary>
    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    /// <summary>是否正在加载。</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    /// <summary>空状态可见性。</summary>
    public Visibility EmptyVisibility => _isEmpty ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>加载场景列表。</summary>
    public async Task LoadAsync(bool force)
    {
        IsBusy = true;
        Status = "正在读取场景…";

        try
        {
            var scenes = await _hub.GetScenesAsync(force);

            Scenes.Clear();
            foreach (var scene in scenes)
            {
                Scenes.Add(new SceneTileViewModel
                {
                    Id = scene.Id,
                    Name = string.IsNullOrWhiteSpace(scene.Name) ? scene.Id : scene.Name!,
                    HomeName = _hub.HomeName(scene.HomeId) ?? string.Empty,
                    Local = scene.Local,
                });
            }

            _isEmpty = Scenes.Count == 0;
            OnPropertyChanged(nameof(EmptyVisibility));
            Status = Scenes.Count == 0
                ? "米家 App 里还没有手动场景（场景在米家 App 里创建）"
                : $"共 {Scenes.Count} 个场景";
        }
        catch (Exception ex)
        {
            Status = $"读取场景失败：{ex.Message}";
            App.Current.Notify(Status, error: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>执行场景。</summary>
    public async Task RunAsync(SceneTileViewModel scene)
    {
        if (scene.Running)
        {
            return;
        }

        scene.Running = true;
        scene.Status = "执行中…";

        try
        {
            var result = await _hub.RunSceneAsync(scene.Id);
            if (result.Success)
            {
                scene.Status = $"已执行 · {result.Channel?.ToString() ?? "云端"}";
                App.Current.Notify($"已执行场景「{scene.Name}」");
            }
            else
            {
                scene.Status = string.IsNullOrEmpty(result.Message) ? "执行失败" : result.Message!;
                App.Current.Notify($"场景「{scene.Name}」执行失败：{scene.Status}", error: true);
            }
        }
        catch (Exception ex)
        {
            scene.Status = ex.Message;
            App.Current.Notify($"场景「{scene.Name}」执行失败：{ex.Message}", error: true);
        }
        finally
        {
            scene.Running = false;
        }
    }
}
