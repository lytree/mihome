using System.ComponentModel;
using MiHome.HyperConnect.Services;
using MiHome.HyperConnect.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.HyperConnect.Views;

/// <summary>
/// 妙享桌面页：设置项 + 共享桌面控制；除命令绑定外，还负责把原生投屏窗口（MiScreenShare.exe）
/// 嵌进 <c>MirrorHostArea</c>——画面由原生进程渲染，libmirror 只有 C++ 导出，无法纯托管绘制。
/// </summary>
public sealed partial class ScreenPage : Page
{
    private MirrorWindowHost? _mirrorHost;

    public ScreenPage()
    {
        InitializeComponent();
        ViewModel = new ScreenViewModel();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _ = ViewModel.RefreshAsync();
    }

    public ScreenViewModel ViewModel { get; }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_mirrorHost is null)
        {
            _mirrorHost = new MirrorWindowHost(MirrorHostArea, () => App.MainWindowHandle);
            _mirrorHost.StateChanged += OnMirrorStateChanged;
            ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        _mirrorHost.SetEmbedding(ViewModel.EmbedMirrorWindow);
        _mirrorHost.Start();
        ViewModel.UpdateMirrorStatus(_mirrorHost.State);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.Detach();

        if (_mirrorHost is not null)
        {
            _mirrorHost.StateChanged -= OnMirrorStateChanged;
            _mirrorHost.Dispose();
            _mirrorHost = null;
        }

        ViewModel.UpdateMirrorStatus(MirrorHostState.Idle);
    }

    private void OnMirrorStateChanged(MirrorHostState state) => ViewModel.UpdateMirrorStatus(state);

    private async void OnSendBackKeyClick(object sender, RoutedEventArgs e) => await ViewModel.SendBackKeyAsync();

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ScreenViewModel.EmbedMirrorWindow))
        {
            _mirrorHost?.SetEmbedding(ViewModel.EmbedMirrorWindow);
        }
    }
}
