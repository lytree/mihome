using MiHome.Cloud.Models;

namespace MiHome.Channels;

/// <summary>设备通信通道类型，按优先级从高到低排列。</summary>
public enum ChannelKind
{
    /// <summary>中枢网关局域网 MQTT：本地毫秒级、断网可用。</summary>
    CentralMqtt = 0,

    /// <summary>局域网 miIO：UDP 54321 直连，仅 IP 设备。</summary>
    LanMiio = 1,

    /// <summary>米家云 MQTT：只做订阅推送，不参与读写选路。</summary>
    CloudMqtt = 2,

    /// <summary>米家云 HTTP API：覆盖全部设备，作为兜底通道。</summary>
    CloudHttp = 3,
}

/// <summary>推送事件的类型。</summary>
public enum DeviceEventKind
{
    /// <summary>属性变化。</summary>
    PropertyChanged,

    /// <summary>设备事件（门铃、报警等瞬时信号）。</summary>
    Event,

    /// <summary>设备上线。</summary>
    Online,

    /// <summary>设备离线。</summary>
    Offline,
}

/// <summary>通道推送的设备事件。</summary>
public sealed record DeviceEvent
{
    /// <summary>设备 did。</summary>
    public required string Did { get; init; }

    /// <summary>事件类型。</summary>
    public DeviceEventKind Kind { get; init; } = DeviceEventKind.PropertyChanged;

    /// <summary>服务 ID（事件类消息为事件所属服务）。</summary>
    public int Siid { get; init; }

    /// <summary>属性 ID（事件类消息为事件 ID）。</summary>
    public int Piid { get; init; }

    /// <summary>属性值（属性变化类消息）。</summary>
    public object? Value { get; init; }

    /// <summary>事件参数（仅 <see cref="DeviceEventKind.Event"/> 有值）。</summary>
    public IReadOnlyList<object?>? Arguments { get; init; }

    /// <summary>事件时间。</summary>
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;

    /// <inheritdoc />
    public override string ToString() => $"{Did} {Kind} {Siid}.{Piid}={Value}";
}

/// <summary>
/// 设备通信通道：统一的属性/动作调用面，可选地提供事件推送。
/// </summary>
/// <remarks>
/// 实现方通过 <see cref="CanHandle"/> 声明自己能服务哪些设备（例如局域网通道只认已配置 IP 与 token 的设备），
/// 由 <see cref="MiChannelRouter"/> 负责挑选与降级。
/// </remarks>
public interface IDeviceChannel
{
    /// <summary>通道类型。</summary>
    ChannelKind Kind { get; }

    /// <summary>通道名称（用于日志与诊断）。</summary>
    string Name { get; }

    /// <summary>该通道当前能否服务指定设备。</summary>
    bool CanHandle(string did);

    /// <summary>读取属性（可跨多个设备，实现方按 did 分组）。</summary>
    Task<List<PropertyResult>> GetPropertiesAsync(
        IReadOnlyList<PropertyRequest> requests,
        CancellationToken cancellationToken = default);

    /// <summary>写入属性（可跨多个设备，实现方按 did 分组）。</summary>
    Task<List<ActionResult>> SetPropertiesAsync(
        IReadOnlyList<PropertyWrite> writes,
        CancellationToken cancellationToken = default);

    /// <summary>执行动作。</summary>
    Task<ActionResult> RunActionAsync(
        string did,
        int siid,
        int aiid,
        IReadOnlyList<object?>? arguments = null,
        CancellationToken cancellationToken = default);

    /// <summary>事件流；纯请求-响应通道为 <c>null</c>。</summary>
    IObservable<DeviceEvent>? Events { get; }
}

/// <summary>通道不可用（离线、超时、缺少地址或 token），可作为切换到下一通道的信号。</summary>
public class ChannelUnavailableException : MiHomeException
{
    public ChannelUnavailableException(ChannelKind kind, string message, Exception? innerException = null)
        : base(message, innerException!)
        => Kind = kind;

    /// <summary>出问题的通道类型。</summary>
    public ChannelKind Kind { get; }
}
