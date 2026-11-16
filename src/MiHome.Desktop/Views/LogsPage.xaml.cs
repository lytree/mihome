using MiHome.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace MiHome.Desktop.Views;

/// <summary>日志页：查看运行日志，用于排障互联 / 设备控制的请求、回执与失败原因。</summary>
public sealed partial class LogsPage : Page
{
    /// <summary>创建页面并初始化视图模型。</summary>
    public LogsPage()
    {
        InitializeComponent();
        ViewModel = new LogsPageViewModel();
    }

    /// <summary>视图模型。</summary>
    public LogsPageViewModel ViewModel { get; }

    /// <inheritdoc />
    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await ViewModel.LoadAsync();
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await ViewModel.LoadAsync();

    private void OnOpenDirectoryClick(object sender, RoutedEventArgs e) => ViewModel.OpenDirectoryCommand.Execute(null);

    private void OnKeywordChanged(object sender, TextChangedEventArgs e)
        => ViewModel.Keyword = KeywordBox.Text;
}
