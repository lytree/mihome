using System.Globalization;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;
using MiHome.Interconnect.Xpm;

namespace MiHome.Interconnect.PcBusiness;

/// <summary>
/// 小米电脑管家账号信息，对应 WPF 外壳 <c>AccountService.LoginInfo</c> 的四个字段。
/// </summary>
public sealed record PcAccountInfo(bool IsLoggedIn, string? NickName, string? AvatarUrl, string? UserId)
{
    /// <summary>未登录时的空值。</summary>
    public static readonly PcAccountInfo LoggedOut = new(false, null, null, null);
}

/// <summary>
/// 电脑管家「界面业务」RPC 客户端：连 <c>mi_pc_business_thrift</c> 管道调 <c>get_login_info</c>。
/// </summary>
/// <remarks>
/// 这是电脑管家 WPF 外壳自己取账号的方式（反编译 <c>XiaomiPCManager2.Services.AccountService</c> 得到）：
/// 服务契约 <c>Mi.Pc.Thrift.UiBusiness</c> 只有一个业务方法
/// <c>InvokeJson(method, requestJson) -&gt; string</c>，走 Apache Thrift TBinaryProtocol + 命名管道，
/// 与 <c>xpm2_mi_smart_share_host_thrift_v1</c> 是同一套编解码，所以直接复用 <see cref="ThriftBinary"/>。
/// <para>
/// 服务端是小 <c>XiaomiPcHost.exe --startup</c>（计划任务 <c>XiaomiPCHostTask</c>，最高权限）拉起的
/// <c>XiaomiHost.exe</c>；它没在跑时管道不存在，调用直接失败，调用方自行降级。
/// </para>
/// </remarks>
public sealed class PcBusinessAccountClient : IAsyncDisposable
{
    /// <summary>管道名（反编译得到，无前缀无用户后缀）。</summary>
    public const string DefaultPipeName = "mi_pc_business_thrift";

    private const string InvokeMethod = "InvokeJson";
    private const string GetLoginInfoMethod = "get_login_info";
    private const string RequestLoginMethod = "request_login";
    private const string RequestLogoutMethod = "request_logout";
    private const string EmptyRequest = "{}";

    /// <summary>
    /// <c>request_login</c> 的调用超时：官方外壳自己给的是 3 分钟，登录窗关掉或超时才回包。
    /// 这里多留 30 秒余量，避免正好卡在官方超时边界上。
    /// </summary>
    private static readonly TimeSpan LoginTimeout = TimeSpan.FromSeconds(210);

    private readonly string _pipeName;
    private readonly TimeSpan _connectTimeout;
    private readonly TimeSpan _callTimeout;
    private int _sequence;
    private bool _disposed;

    /// <summary>创建客户端。</summary>
    /// <param name="pipeName">管道名；默认 <see cref="DefaultPipeName"/>，测试时可换成临时管道。</param>
    /// <param name="connectTimeout">连接超时；管道不存在时很快失败，不需要长等。</param>
    /// <param name="callTimeout">单次调用超时。</param>
    public PcBusinessAccountClient(
        string? pipeName = null,
        TimeSpan? connectTimeout = null,
        TimeSpan? callTimeout = null)
    {
        _pipeName = string.IsNullOrWhiteSpace(pipeName) ? DefaultPipeName : pipeName!;
        _connectTimeout = connectTimeout ?? TimeSpan.FromMilliseconds(800);
        _callTimeout = callTimeout ?? TimeSpan.FromSeconds(4);
    }

    /// <summary>当前使用的管道名。</summary>
    public string PipeName => _pipeName;

    /// <summary>管道当前是否可连（不发起业务调用）。</summary>
    public async Task<bool> IsHostAvailableAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return false;
        }

        try
        {
            await using var pipe = new NamedPipeClientStream(
                ".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(_connectTimeout);
            await pipe.ConnectAsync(cts.Token).ConfigureAwait(false);
            return pipe.IsConnected;
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or TimeoutException
            or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// 取当前登录信息；宿主没运行、未登录、回包非法时一律返回 <c>null</c>，不抛异常。
    /// </summary>
    public async Task<PcAccountInfo?> GetLoginInfoAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        try
        {
            var reply = await InvokeJsonAsync(GetLoginInfoMethod, EmptyRequest, cancellationToken)
                .ConfigureAwait(false);
            return PcAccountParser.Parse(reply);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or OperationCanceledException
            or TimeoutException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// 拉起官方小米账号登录窗（<c>request_login</c>）并等它回包，返回登录后的账号信息。
    /// <para>
    /// 登录界面是官方 <c>MiUserLogon.exe</c>（独立进程、CEF 网页），不是管家主程序；
    /// 调用会一直挂到用户完成登录、关闭窗口或官方 3 分钟超时。宿主不可用 / 回包非法时返回
    /// <c>null</c>，与 <see cref="GetLoginInfoAsync"/> 一致，不抛异常。
    /// </para>
    /// </summary>
    public async Task<PcAccountInfo?> RequestLoginAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        try
        {
            var reply = await InvokeJsonAsync(
                RequestLoginMethod, EmptyRequest, LoginTimeout, cancellationToken).ConfigureAwait(false);
            return PcAccountParser.Parse(reply);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or OperationCanceledException
            or TimeoutException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// 退出当前小米账号（<c>request_logout</c>），返回退出后的账号态。
    /// <para>
    /// 与官方 <c>AccountService.RequestLogoutAsync</c> 同一条链路：回包里没有 <c>is_login</c> 时，
    /// 只要 <c>code == 0</c> 就按「已退出」处理。宿主不可用 / 回包非法时返回 <c>null</c>。
    /// </para>
    /// </summary>
    public async Task<PcAccountInfo?> RequestLogoutAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        try
        {
            var reply = await InvokeJsonAsync(RequestLogoutMethod, EmptyRequest, cancellationToken)
                .ConfigureAwait(false);
            return PcAccountParser.ParseLogout(reply);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or OperationCanceledException
            or TimeoutException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>调一条 <c>InvokeJson</c>；每次调用新建连接（账号读取频率低，省掉长连接维护）。</summary>
    public Task<string> InvokeJsonAsync(
        string method,
        string requestJson,
        CancellationToken cancellationToken = default)
        => InvokeJsonAsync(method, requestJson, null, cancellationToken);

    /// <summary>调一条 <c>InvokeJson</c>，可指定本次调用的超时；<c>null</c> 用默认值。</summary>
    public async Task<string> InvokeJsonAsync(
        string method,
        string requestJson,
        TimeSpan? timeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        ObjectDisposedException.ThrowIf(_disposed, this);

        await using var pipe = new NamedPipeClientStream(
            ".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);

        using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            connectCts.CancelAfter(_connectTimeout);
            try
            {
                await pipe.ConnectAsync(connectCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new InterconnectException(
                    InterconnectErrors.NativeHostNotReady,
                    $"小米电脑管家业务管道 {PipeName} 不可用（管家主机未运行）");
            }
        }

        var payload = ThriftBinary.EncodeInvokeJson(
            InvokeMethod, method, requestJson, Interlocked.Increment(ref _sequence));

        using var callCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        callCts.CancelAfter(timeout ?? _callTimeout);

        await pipe.WriteAsync(payload, callCts.Token).ConfigureAwait(false);
        await pipe.FlushAsync(callCts.Token).ConfigureAwait(false);

        return await ThriftBinary.ReadResultStringAsync(pipe, callCts.Token).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        _disposed = true;
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// <c>get_login_info</c> 回包解析，规则与 <c>AccountService.ParseLoginInfo</c> 完全一致：
/// <c>{code, data:{is_login, user_name, user_icon|icon, user_id}}</c>，
/// <c>is_login</c> 兼容 bool / 0|1 / "true"|"1" 三种写法，<c>code</c> 非 0 视为失败。
/// </summary>
public static class PcAccountParser
{
    /// <summary>解析 <c>get_login_info</c> / <c>request_login</c> 回包；格式不认识时返回 <c>null</c>（调用方据此降级）。</summary>
    public static PcAccountInfo? Parse(string? responseJson) => ParseCore(responseJson, allowMissingState: false);

    /// <summary>
    /// 解析 <c>request_logout</c> 回包：与登录回包同构，但官方允许「没有 <c>is_login</c>、只有
    /// <c>code == 0</c>」表示已退出，这里照抄这个宽容规则。
    /// </summary>
    public static PcAccountInfo? ParseLogout(string? responseJson) => ParseCore(responseJson, allowMissingState: true);

    private static PcAccountInfo? ParseCore(string? responseJson, bool allowMissingState)
    {
        if (string.IsNullOrWhiteSpace(responseJson))
        {
            return null;
        }

        try
        {
            if (JsonNode.Parse(responseJson) is not JsonObject root)
            {
                return null;
            }

            // code 缺失不判失败，只有明确非 0 才算失败（与原版一致）
            var hasCode = TryGetInt32(root["code"], out var code);
            if (hasCode && code != 0)
            {
                return null;
            }

            var data = root["data"] as JsonObject ?? root;
            if (!TryGetLoginState(data["is_login"], out var isLoggedIn))
            {
                return allowMissingState && hasCode ? PcAccountInfo.LoggedOut : null;
            }

            var nickName = Text(data["user_name"]);
            var avatarUrl = Text(data["user_icon"]);
            if (string.IsNullOrWhiteSpace(avatarUrl))
            {
                avatarUrl = Text(data["icon"]);
            }

            var userId = Text(data["user_id"]);

            return new PcAccountInfo(
                isLoggedIn,
                isLoggedIn ? Blank(nickName) : null,
                isLoggedIn ? Blank(avatarUrl) : null,
                isLoggedIn ? Blank(userId) : null);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static string? Text(JsonNode? node)
        => node is JsonValue value ? value.ToString() : null;

    private static string? Blank(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value;

    private static bool TryGetInt32(JsonNode? node, out int result)
    {
        result = 0;
        if (node is not JsonValue value)
        {
            return false;
        }

        if (value.TryGetValue<int>(out result))
        {
            return true;
        }

        if (value.TryGetValue<long>(out var wide))
        {
            result = (int)wide;
            return true;
        }

        return value.TryGetValue<string>(out var text)
            && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
    }

    private static bool TryGetLoginState(JsonNode? node, out bool isLoggedIn)
    {
        isLoggedIn = false;
        if (node is not JsonValue value)
        {
            return false;
        }

        if (value.TryGetValue<bool>(out isLoggedIn))
        {
            return true;
        }

        if (value.TryGetValue<int>(out var narrow))
        {
            isLoggedIn = narrow == 1;
            return true;
        }

        if (value.TryGetValue<long>(out var wide))
        {
            isLoggedIn = wide == 1;
            return true;
        }

        if (!value.TryGetValue<string>(out var text))
        {
            return false;
        }

        if (bool.TryParse(text, out var parsed))
        {
            isLoggedIn = parsed;
            return true;
        }

        if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numeric))
        {
            return false;
        }

        isLoggedIn = numeric == 1;
        return true;
    }
}
