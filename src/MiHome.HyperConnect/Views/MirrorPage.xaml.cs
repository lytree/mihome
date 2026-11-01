using MiHome.HyperConnect.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.HyperConnect.Views;

/// <summary>屏幕镜像页：控制栏位置 / 屏幕比例 / 音频输出（本地持久化）+ 镜像启动控制。</summary>
public sealed partial class MirrorPage : Page
{
    public MirrorPage()
    {
        InitializeComponent();
        ViewModel = new ScreenViewModel();
        Loaded += (_, _) => _ = ViewModel.RefreshAsync();
        Unloaded += (_, _) => ViewModel.Detach();
    }

    public ScreenViewModel ViewModel { get; }
}
