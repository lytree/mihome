using MiHome.Interconnect.Client;

namespace MiHome.Desktop.Views;

/// <summary>
/// 互联视图的宿主导航：控制中心浮层与主窗口各自注册一次，
/// 内部视图统一通过这里打开子页 / 返回，不必互相持有窗口引用。
/// </summary>
/// <remarks>
/// 注册按栈管理：主窗口在构造时注册常驻宿主（子页 = 主窗口左侧导航项），
/// 控制中心浮层显示时临时压在上面、隐藏时注销；
/// 浮层关掉后自动回落到主窗口的导航，不会出现「没人接 Open」的空窗。
/// </remarks>
public static class InterconnectHost
{
    private sealed record Entry(Action<string> Open, Action Back);

    private static readonly List<Entry> Entries = [];

    /// <summary>
    /// 待进详情页的设备：概览页 / 设备列表点中后写入，主窗口按导航重建详情页时读取。
    /// 控制中心浮层不走这里（它直接把选中设备传给详情页构造）。
    /// </summary>
    public static InterconnectDevice? PendingDetailDevice { get; set; }

    /// <summary>注册导航动作；返回值 Dispose 时注销（页面 Loaded/Unloaded 成对调用）。</summary>
    public static IDisposable Attach(Action<string> open, Action back)
    {
        var entry = new Entry(open, back);
        lock (Entries)
        {
            Entries.Add(entry);
        }

        return new Registration(entry);
    }

    /// <summary>打开子页（transfers / screen / devices / clipboard / environment）。</summary>
    public static void Open(string tag) => Current()?.Open(tag);

    /// <summary>回到首页。</summary>
    public static void Back() => Current()?.Back();

    /// <summary>当前是否有宿主在接导航（没有时按钮要禁用，不能点下去没反应）。</summary>
    public static bool IsAttached => Current() is not null;

    private static Entry? Current()
    {
        lock (Entries)
        {
            return Entries.Count == 0 ? null : Entries[^1];
        }
    }

    private sealed class Registration(Entry entry) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            lock (Entries)
            {
                Entries.Remove(entry);
            }
        }
    }
}
