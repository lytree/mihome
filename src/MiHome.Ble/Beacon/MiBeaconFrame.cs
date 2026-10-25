namespace MiHome.Ble.Beacon;

/// <summary>MiBeacon 广播帧的头部字段（0xFE95 service data）。</summary>
public sealed record MiBeaconFrame
{
    /// <summary>MiBeacon 版本（frame control 最高 4 位，2–5）。</summary>
    public required int Version { get; init; }

    /// <summary>认证模式（bits 10–11）。</summary>
    public int AuthMode { get; init; }

    /// <summary>是否为 mesh 设备（mesh 设备不走 MiBeacon 协议）。</summary>
    public bool Mesh { get; init; }

    /// <summary>是否请求 App 注册绑定（bit 9）。</summary>
    public bool Solicited { get; init; }

    /// <summary>是否已注册绑定（bit 8）。</summary>
    public bool Registered { get; init; }

    /// <summary>载荷是否加密（bit 3；v4/v5 一律加密）。</summary>
    public bool Encrypted { get; init; }

    /// <summary>产品 ID（frame control 之后的 2 字节小端）。</summary>
    public required int ProductId { get; init; }

    /// <summary>帧计数（1 字节；v4/v5 另有 3 字节扩展计数参与 nonce）。</summary>
    public required int FrameCounter { get; init; }

    /// <summary>v4/v5 的 3 字节扩展计数（原样字节，参与 nonce）。</summary>
    public byte[]? ExtendedCounter { get; init; }

    /// <summary>设备 MAC（已从帧内反序恢复为显示顺序，6 字节）。</summary>
    public required byte[] Mac { get; init; }

    /// <summary>设备 MAC（<c>AA:BB:CC:DD:EE:FF</c> 大写冒号分隔）。</summary>
    public string MacText => MiBleUuids.FormatAddress(Mac);

    /// <summary>Capability 字节（存在时）。</summary>
    public byte? Capability { get; init; }

    /// <summary>Capability 的 IO 字节（capability bit5 置位时存在）。</summary>
    public byte? CapabilityIo { get; init; }

    /// <summary>是否包含 object 数据（bit 6）。</summary>
    public bool ObjectIncluded { get; init; }

    /// <summary>原始 service data。</summary>
    public required byte[] Raw { get; init; }

    /// <inheritdoc />
    public override string ToString()
        => $"v{Version} pid=0x{ProductId:X4} counter={FrameCounter} {MacText}{(Encrypted ? " 加密" : "")}";
}

/// <summary>解密后的 MiBeacon object（TLV）。</summary>
/// <param name="Id">object id（小端 2 字节）。</param>
/// <param name="Data">object 数据。</param>
public sealed record MiBeaconObject(ushort Id, byte[] Data)
{
    /// <inheritdoc />
    public override string ToString() => $"0x{Id:X4}({Data.Length}B)={Convert.ToHexString(Data)}";
}

/// <summary>解析出的 MiBeacon 读数或事件。</summary>
/// <param name="Name">语义名称（如 <c>temperature</c>、<c>door</c>）。</param>
/// <param name="Value">换算后的值（温度 double、电量 int 等）。</param>
/// <param name="Unit">单位（<c>°C</c>、<c>%</c> 等；事件类为 <c>null</c>）。</param>
/// <param name="IsEvent">是否为瞬时事件（按键、开门等；否则为属性读数）。</param>
/// <param name="Arguments">事件参数（事件类使用；与原始 object 字节一致）。</param>
/// <param name="ObjectId">来源 object id，便于上层对未知 object 做二次处理。</param>
public sealed record MiBeaconReading(
    string Name,
    object? Value,
    string? Unit = null,
    bool IsEvent = false,
    IReadOnlyList<object?>? Arguments = null,
    ushort ObjectId = 0);

/// <summary>MiBeacon 广播的解析结果。</summary>
public sealed class MiBeaconParseResult
{
    /// <summary>帧头字段；格式非法或 MAC 与广播源不一致时为 <c>null</c>。</summary>
    public MiBeaconFrame? Frame { get; init; }

    /// <summary>格式非法 / MAC 不匹配时的原因说明。</summary>
    public string? Error { get; init; }

    /// <summary>帧已加密但未提供 bindkey。</summary>
    public bool NeedsBindKey { get; init; }

    /// <summary>提供了 bindkey 但解密失败（token 错误或载荷不是合法 object）。</summary>
    public bool DecryptionFailed { get; init; }

    /// <summary>解析出的读数与事件（按 object 顺序）。</summary>
    public IReadOnlyList<MiBeaconReading> Readings { get; init; } = Array.Empty<MiBeaconReading>();

    /// <summary>无法识别的 object（原样保留，不静默丢弃）。</summary>
    public IReadOnlyList<MiBeaconObject> UnknownObjects { get; init; } = Array.Empty<MiBeaconObject>();
}
