using MiHome.HyperConnect.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.HyperConnect.Views;

/// <summary>
/// 屏幕镜像页：把电脑画面镜像到平板（<c>padshare.coop</c> 的 Clone 模式），
/// 与「妙享桌面」（手机共享桌面）是两个不同能力。
/// </summary>
public sealed partial class MirrorPage : Page
{
    public MirrorPage()
    {
        InitializeComponent();
        ViewModel = new MirrorViewModel();
        Loaded += (_, _) => _ = ViewModel.RefreshAsync();
        Unloaded += (_, _) => ViewModel.Detach();
    }

    public MirrorViewModel ViewModel { get; }
}
