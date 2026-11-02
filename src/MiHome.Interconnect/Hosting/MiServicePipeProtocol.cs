namespace MiHome.Interconnect.Hosting;

/// <summary>MiService 管道上报的通知类型。</summary>
public enum MiServiceNotification
{
    /// <summary>无法识别的帧。</summary>
    Unknown = 0,

    /// <summary>登录通知（请求字段 3，响应字段 4）。</summary>
    Login,

    /// <summary>登出通知（请求字段 11，响应字段 12）。</summary>
    Logout,
}

/// <summary>MiService 对一次通知的应答：<see cref="Result"/> 为 0 才算成功。</summary>
public readonly record struct MiServiceResponse(MiServiceNotification Kind, int AppId, int Result)
{
    /// <summary>服务端是否处理成功。</summary>
    public bool Succeeded => Result == 0;
}

/// <summary>
/// MiService 登录通知管道的帧编解码（逐字节移植自原版
/// <c>src/main/libs/xiaomi/miservice-pipe.ts</c> 的 <c>GMi</c> / <c>KMi</c> / <c>VMi</c>）。
/// </summary>
/// <remarks>
/// 帧格式：<c>4 字节全 0 前缀 + protobuf-lite</c>。请求体统一是
/// <c>login_req</c> = 字段 3 / <c>logout_req</c> = 字段 11，值都是 <c>{ 1: appId, 2: 1 }</c>；
/// 应答是 <c>login_rsp</c> = 字段 4（多一层 <c>{ 1: { 1: appId, 2: result } }</c> 包装）、
/// <c>logout_rsp</c> = 字段 12（直接 <c>{ 1: appId, 2: result }</c>）。
/// 只用 BCL 手写 varint，不引第三方 protobuf。
/// </remarks>
public static class MiServicePipeProtocol
{
    /// <summary>完整管道路径（与原版常量一致，固定 GUID）。</summary>
    public const string PipePath = @"\\.\pipe\B582BD8E-707D-4B6A-A7DF-15819DB2C13C";

    /// <summary>裸管道名（供 <c>NamedPipeClientStream</c> 使用）。</summary>
    public const string PipeName = "B582BD8E-707D-4B6A-A7DF-15819DB2C13C";

    /// <summary>原版 HyperConnect 的 appId（<c>RTe = 44</c>）。</summary>
    public const int DefaultAppId = 44;

    /// <summary>每条帧前面的 4 字节 0 前缀长度。</summary>
    public const int PreambleLength = 4;

    /// <summary>请求体里恒为 1 的标志字段取值（原版 <c>XV(2, 1)</c>）。</summary>
    private const int FlagField = 2;

    private const int FlagValue = 1;

    private const int LoginRequestField = 3;

    private const int LogoutRequestField = 11;

    private const int LoginResponseField = 4;

    private const int LogoutResponseField = 12;

    private const int WireVarint = 0;

    private const int WireBytes = 2;

    /// <summary>编码 <c>login_req</c>。</summary>
    public static byte[] EncodeLoginRequest(int appId = DefaultAppId)
        => EncodeRequest(LoginRequestField, appId);

    /// <summary>编码 <c>logout_req</c>。</summary>
    public static byte[] EncodeLogoutRequest(int appId = DefaultAppId)
        => EncodeRequest(LogoutRequestField, appId);

    /// <summary>编码请求体 <c>{ 1: appId, 2: 1 }</c>（不含 4 字节前缀与外层字段头）。</summary>
    public static byte[] EncodeRequestBody(int appId = DefaultAppId)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(appId);

        var body = new List<byte>(4);
        WriteVarint(body, Tag(1, WireVarint));
        WriteVarint(body, (uint)appId);
        WriteVarint(body, Tag(FlagField, WireVarint));
        WriteVarint(body, FlagValue);
        return [.. body];
    }

    private static byte[] EncodeRequest(int field, int appId)
    {
        var body = EncodeRequestBody(appId);
        var frame = new List<byte>(PreambleLength + 2 + body.Length);
        frame.AddRange(new byte[PreambleLength]);
        WriteVarint(frame, Tag(field, WireBytes));
        WriteVarint(frame, (uint)body.Length);
        frame.AddRange(body);
        return [.. frame];
    }

    /// <summary>
    /// 读取缓冲区里第一帧的总长度；缓冲区不足时返回 <c>false</c> 并给出还差多少字节。
    /// </summary>
    /// <param name="buffer">已收到的字节。</param>
    /// <param name="length">第一帧的完整长度（不含多余尾随数据）。</param>
    /// <param name="needMore">
    /// 为 <c>true</c> 表示数据尚未收齐（<paramref name="length"/> 是当前至少要凑齐的长度）；
    /// 为 <c>false</c> 表示这串字节不是合法帧。
    /// </param>
    public static bool TryGetFrameLength(ReadOnlySpan<byte> buffer, out int length, out bool needMore)
    {
        length = 0;
        needMore = true;

        var pos = PreambleLength;
        if (buffer.Length < pos)
        {
            length = pos;
            return false;
        }

        if (!TryReadVarint(buffer, ref pos, out var tag))
        {
            length = pos + 1;
            return false;
        }

        var field = (int)(tag >> 3);
        var wire = (int)(tag & 0x07);
        if (field <= 0 || wire != WireBytes)
        {
            needMore = false;
            return false;
        }

        if (!TryReadVarint(buffer, ref pos, out var size))
        {
            length = pos + 1;
            return false;
        }

        var total = pos + (long)size;
        if (total > int.MaxValue)
        {
            needMore = false;
            return false;
        }

        length = (int)total;
        return buffer.Length >= length;
    }

    /// <summary>解析一帧应答；不是 login_rsp / logout_rsp 时返回 <c>null</c>。</summary>
    public static MiServiceResponse? Decode(ReadOnlySpan<byte> frame)
    {
        if (frame.Length <= PreambleLength)
        {
            return null;
        }

        var pos = PreambleLength;
        if (!TryReadVarint(frame, ref pos, out var tag))
        {
            return null;
        }

        var field = (int)(tag >> 3);
        var wire = (int)(tag & 0x07);
        if (wire != WireBytes || !TryReadVarint(frame, ref pos, out var size))
        {
            return null;
        }

        if (pos + (long)size > frame.Length)
        {
            return null;
        }

        var body = frame.Slice(pos, (int)size);
        return field switch
        {
            LoginResponseField => DecodeWrapped(body, MiServiceNotification.Login),
            LogoutResponseField => DecodeFlat(body, MiServiceNotification.Logout),
            _ => null,
        };
    }

    /// <summary>
    /// <c>login_rsp</c> 的 body 是 <c>{ 1: { 1: appId, 2: result } }</c>；个别版本会省掉外层包装，
    /// 所以内层没有再套一层时直接按扁平结构读。
    /// </summary>
    private static MiServiceResponse? DecodeWrapped(ReadOnlySpan<byte> body, MiServiceNotification kind)
    {
        var nested = ReadBytesField(body, 1);
        return nested is { Length: > 0 }
            ? DecodeFlat(nested, kind)
            : DecodeFlat(body, kind);
    }

    private static MiServiceResponse? DecodeFlat(ReadOnlySpan<byte> body, MiServiceNotification kind)
    {
        var appId = 0;
        var result = 0;
        var pos = 0;

        while (pos < body.Length)
        {
            if (!TryReadVarint(body, ref pos, out var tag))
            {
                return null;
            }

            var field = (int)(tag >> 3);
            var wire = (int)(tag & 0x07);
            if (wire != WireVarint)
            {
                // 协议里只用到两个 varint 字段，其它类型整帧判失败，避免误读
                return null;
            }

            if (!TryReadVarint(body, ref pos, out var value))
            {
                return null;
            }

            if (field == 1)
            {
                appId = (int)value;
            }
            else if (field == FlagField)
            {
                result = (int)value;
            }
        }

        return new MiServiceResponse(kind, appId, result);
    }

    private static ReadOnlySpan<byte> ReadBytesField(ReadOnlySpan<byte> body, int target)
    {
        var pos = 0;
        while (pos < body.Length)
        {
            if (!TryReadVarint(body, ref pos, out var tag))
            {
                return default;
            }

            var field = (int)(tag >> 3);
            var wire = (int)(tag & 0x07);
            if (wire == WireVarint)
            {
                if (!TryReadVarint(body, ref pos, out _))
                {
                    return default;
                }

                continue;
            }

            if (wire != WireBytes || !TryReadVarint(body, ref pos, out var size) || pos + (long)size > body.Length)
            {
                return default;
            }

            if (field == target)
            {
                return body.Slice(pos, (int)size);
            }

            pos += (int)size;
        }

        return default;
    }

    private static ulong Tag(int field, int wire) => ((ulong)field << 3) | (uint)wire;

    private static void WriteVarint(List<byte> buffer, ulong value)
    {
        var current = value;
        while (current >= 0x80)
        {
            buffer.Add((byte)(current | 0x80));
            current >>= 7;
        }

        buffer.Add((byte)current);
    }

    private static bool TryReadVarint(ReadOnlySpan<byte> buffer, ref int pos, out ulong value)
    {
        value = 0;
        var shift = 0;
        while (pos < buffer.Length)
        {
            var current = buffer[pos++];
            value |= (ulong)(current & 0x7F) << shift;
            if ((current & 0x80) == 0)
            {
                return true;
            }

            shift += 7;
            if (shift >= 64)
            {
                return false;
            }
        }

        return false;
    }
}
