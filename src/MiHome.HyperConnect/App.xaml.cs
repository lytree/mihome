using Microsoft.UI.Xaml;

namespace MiHome.HyperConnect;

public partial class App : Application
{
    private MainWindow? _window;

    public App()
    {
        InitializeComponent();

        // 非打包 WinUI3 崩在 XAML/WinRT 里时控制台不留东西，先把异常落到文件
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            LogCrash(e.ExceptionObject as Exception, "AppDomain");
        UnhandledException += (_, e) => LogCrash(e.Exception, "Xaml");
    }

    /// <summary>主窗口（页面里需要窗口句柄做文件选择器等 WinRT 交互）。</summary>
    public static MainWindow? MainWindow { get; private set; }

    public static nint MainWindowHandle => MainWindow is null ? 0 : WinRT.Interop.WindowNative.GetWindowHandle(MainWindow);

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            _window = new MainWindow();
            MainWindow = _window;
            _window.Activate();
        }
        catch (Exception ex)
        {
            LogCrash(ex, "OnLaunched");
            throw;
        }
    }

    private static void LogCrash(Exception? exception, string source)
    {
        try
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MiHome.HyperConnect",
                "crash.log");

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(
                path,
                $"[{DateTimeOffset.Now:O}] {source}: {exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception)
        {
            // 记录崩溃本身失败时不再抛
        }
    }
}
