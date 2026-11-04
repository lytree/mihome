using MiHome.Desktop.Mvvm;
using MiHome.Desktop.Services;

namespace MiHome.Desktop.ViewModels;

/// <summary>
/// 「设备互联」页只展示 HyperConnect 会话状态。
/// <para>
/// 这里以前放过 5 个本地开关（优先局域网 / 节能 / 应用接续 / 低电量 / 汽车网络），
/// 但 HC 侧没有对应 <c>setFeatureSetting</c> 键，拨了不影响任何行为，已移除；
/// 需要开关的能力请到各自页面（小米互传 / 妙享桌面 / 跨设备剪贴板）。
/// </para>
/// </summary>
public sealed class ConnectSettingsViewModel : ObservableObject
{
    /// <summary>底部一行：只反映 HC 会话状态（未连接时给出原因）。</summary>
    public string DataSourceText
    {
        get
        {
            var hc = AppServices.Interconnect;
            if (!hc.IsConnected)
            {
                var reason = hc.LastError ?? hc.StatusText ?? "未找到 HyperConnect 原生宿主";
                return $"未连接（{reason}）";
            }

            return string.IsNullOrWhiteSpace(hc.StatusText)
                ? "本机原生互联服务（已连接 HyperConnect）"
                : $"本机原生互联服务（{hc.StatusText}）";
        }
    }
}
