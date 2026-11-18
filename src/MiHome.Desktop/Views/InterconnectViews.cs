using System.Windows;

namespace MiHome.Desktop.Views;

/// <summary>互联子页工厂：控制中心与概览页共用同一批视图，避免两边各写一套。</summary>
public static class InterconnectViews
{
    /// <summary>控制中心首页（账号头 + 设备行 + 四项功能宫格）。</summary>
    public static FrameworkElement CreateOverview() => new InterconnectHomeView();

    /// <summary>按能力 Tag 创建子页；未知 Tag 返回 <c>null</c>。</summary>
    public static FrameworkElement? CreateSub(string tag) => tag switch
    {
        "transfers" => new TransfersView(),
        "screen" => new ScreenView(),
        "devices" => new DeviceCenterView(),
        "clipboard" => new ClipboardView(),
        "environment" => new EnvironmentView(),
        _ => null,
    };
}
