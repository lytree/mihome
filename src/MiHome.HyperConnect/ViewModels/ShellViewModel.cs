using MiHome.HyperConnect.Services;

namespace MiHome.HyperConnect.ViewModels;

/// <summary>外壳状态：连接状态、账号、模式（原生 / Mock）。</summary>
public sealed class ShellViewModel : Mvvm.ObservableObject
{
    private string _statusText = "未连接";
    private string _accountText = "未登录";
    private string _modeText = "原生";

    public ShellViewModel()
    {
        AppServices.Session.StateChanged += Refresh;
        Refresh();
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string AccountText
    {
        get => _accountText;
        private set => SetProperty(ref _accountText, value);
    }

    public string ModeText
    {
        get => _modeText;
        private set => SetProperty(ref _modeText, value);
    }

    public void Refresh()
        => AppServices.Post(() =>
        {
            StatusText = AppServices.Session.StatusText;
            ModeText = AppServices.Session.Mode == InterconnectMode.Mock ? "Mock" : "原生";
        });

    /// <summary>读取账号信息（登录状态变化时刷新）。</summary>
    public async Task RefreshAccountAsync()
    {
        var client = AppServices.Session.Client;
        if (client is null)
        {
            AccountText = "未登录";
            return;
        }

        try
        {
            var account = await client.GetAccountStatusAsync().ConfigureAwait(true);
            AccountText = account is { LoggedIn: true }
                ? account.DisplayName ?? account.UserId ?? "已登录"
                : "未登录";
        }
        catch (MiHome.Interconnect.InterconnectException)
        {
            AccountText = "未登录";
        }
    }
}
