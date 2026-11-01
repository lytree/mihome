using MiHome.Interconnect.Client;
using Xunit;

namespace MiHome.Tests;

/// <summary>设备模型 UI 辅助字段（能力位文本）—— 卡片直接绑定，避免在 XAML 里堆转换器。</summary>
public class InterconnectModelTests
{
    [Fact]
    public void CapabilitiesText_ListsEnabledCapabilitiesInFixedOrder()
    {
        var device = new InterconnectDevice
        {
            Name = "Phone",
            Capabilities = new DeviceCapabilities
            {
                FileTransfer = true,
                SharedDesktop = true,
                ScreenMirroring = true,
                NetworkCollaboration = false,
                KeyboardMouseShare = true,
                Hotspot = false,
                Clipboard = true,
                RecentApps = true,
                DistributedCamera = true,
                PadExtension = true,
            },
        };

        Assert.Equal(
            "互传 · 共享桌面 · 屏幕镜像 · 键鼠共享 · 剪贴板 · 接续 · 相机 · 扩展屏",
            device.CapabilitiesText);
    }

    [Fact]
    public void CapabilitiesText_ReportsEmptyState()
    {
        var device = new InterconnectDevice { Name = "Old Phone" };

        Assert.Equal("无互联能力位", device.CapabilitiesText);
    }

    [Fact]
    public void DisplayName_PrefersMarketName()
    {
        Assert.Equal("Xiaomi 15", new InterconnectDevice { Name = "Phone", MarketName = "Xiaomi 15" }.DisplayName);
        Assert.Equal("Phone", new InterconnectDevice { Name = "Phone", MarketName = " " }.DisplayName);
    }
}
