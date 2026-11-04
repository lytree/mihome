using System.Windows.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;
using MiHome.Interconnect.Client;
using Windows.Storage.Streams;

namespace MiHome.Desktop.ViewModels;

/// <summary>
/// 妙享桌面页「最近应用」的一条（HC <c>getRecentApps</c> 的 app 条目 + 解码后的图标）。
/// <para>
/// 原生 <c>iconUrl</c> 是**裸 base64（PNG）**，这里解码成 <see cref="BitmapImage"/>；
/// 解码失败只回退成首字母色块，不影响列表本身。
/// </para>
/// <para>
/// 打开 / 断开命令挂在条目上（而不是 VM 上），这样 DataTemplate 里可以直接
/// <c>{x:Bind OpenCommand}</c>，不必在模板里绕回页面 VM。
/// </para>
/// </summary>
public sealed class RecentAppItem : ObservableObject
{
    private ImageSource? _icon;
    private bool _iconRequested;
    private bool _isBusy;

    public RecentAppItem(
        RecentApp app,
        Func<RecentAppItem, Task> open,
        Func<RecentAppItem, Task> disconnect)
    {
        App = app;
        OpenCommand = new RelayCommand(_ => _ = open(this), _ => !IsBusy);
        DisconnectCommand = new RelayCommand(_ => _ = disconnect(this), _ => !IsBusy);
    }

    public RecentApp App { get; }

    public string Id => App.Id;

    public string Title => App.DisplayName;

    /// <summary>图标解码失败时的占位字符。</summary>
    public string Initial => string.IsNullOrEmpty(Title) ? "?" : Title[..1].ToUpperInvariant();

    public ImageSource? Icon
    {
        get => _icon;
        private set
        {
            if (SetProperty(ref _icon, value))
            {
                OnPropertyChanged(nameof(HasIcon));
            }
        }
    }

    public bool HasIcon => _icon is not null;

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetProperty(ref _isBusy, value))
            {
                (OpenCommand as RelayCommand)?.RaiseCanExecuteChanged();
                (DisconnectCommand as RelayCommand)?.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>在共享桌面里打开这个应用。</summary>
    public ICommand OpenCommand { get; }

    /// <summary>断开这个应用。</summary>
    public ICommand DisconnectCommand { get; }

    /// <summary>按需解码图标（只解一次；失败不重试）。</summary>
    public async Task EnsureIconAsync()
    {
        if (_iconRequested)
        {
            return;
        }

        _iconRequested = true;
        var raw = App.IconBase64;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        try
        {
            var bytes = Convert.FromBase64String(raw);
            var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }

            stream.Seek(0);
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            Icon = bitmap;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or IOException or InvalidOperationException)
        {
            AppLog.Write($"最近应用图标解码失败（{App.Id}）：{ex.Message}");
        }
    }
}
