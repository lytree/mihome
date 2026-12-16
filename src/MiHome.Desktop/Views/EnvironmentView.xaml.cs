using System.Windows.Controls;
using MiHome.Desktop.ViewModels;

namespace MiHome.Desktop.Views;

/// <summary>运行环境子页（控制中心内打开）：管家 / 宿主 / 服务状态、运行管理、防火墙与权限。</summary>
/// <remarks>
/// 与控制中心其它子页一样按导航重建：Loaded 里 <see cref="InterconnectEnvironmentViewModel.Attach"/>
/// 做一次检测，Unloaded 里 <see cref="InterconnectEnvironmentViewModel.Detach"/> 摘掉会话订阅。
/// 窄宽度下单列紧凑排布，宽版见 <see cref="InterconnectEnvironmentPage"/>。
/// </remarks>
public sealed partial class EnvironmentView : UserControl
{
    public EnvironmentView()
    {
        InitializeComponent();
        ViewModel = new InterconnectEnvironmentViewModel();
        DataContext = ViewModel;

        Loaded += (_, _) => ViewModel.Attach();
        Unloaded += (_, _) => ViewModel.Detach();
    }

    /// <summary>运行环境 ViewModel。</summary>
    public InterconnectEnvironmentViewModel ViewModel { get; }
}
