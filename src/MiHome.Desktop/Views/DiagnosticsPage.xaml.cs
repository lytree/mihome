using System.ComponentModel;
using MiHome.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MiHome.Desktop.Views;

/// <summary>诊断页：运行时监测 + 日志查看。</summary>
public sealed partial class DiagnosticsPage : Page
{
    public DiagnosticsPage()
    {
        ViewModel = new DiagnosticsViewModel();
        InitializeComponent();

        // 子控件与页面内部都用经典绑定
        DataContext = ViewModel;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public DiagnosticsViewModel ViewModel { get; }

    private async void OnLoaded(object sender, RoutedEventArgs e) => await ViewModel.LoadAsync();

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.Detach();
    }

    /// <summary>
    /// 日志刷新后滚到底部。必须等这一轮布局跑完再滚：刚换 Text 时 ScrollableHeight
    /// 还是旧值，直接 ChangeView 只会停在上一屏的位置。
    /// </summary>
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(DiagnosticsViewModel.LogText) || !ViewModel.AutoFollow)
        {
            return;
        }

        DispatcherQueue.TryEnqueue(() =>
        {
            LogScroller.UpdateLayout();
            LogScroller.ChangeView(null, LogScroller.ScrollableHeight, null, disableAnimation: true);
        });
    }
}
