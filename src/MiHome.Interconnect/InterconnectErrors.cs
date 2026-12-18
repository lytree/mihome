namespace MiHome.Interconnect;

/// <summary>
/// 互联错误码。唯一后端是小米互联服务（HyperConnect 原生宿主，JSON-RPC over 命名管道）；
/// 这里集中登记「宿主未就绪 / 超时 / 断连 / 账号未登录」等跨域共用的码。
/// </summary>
public static class InterconnectErrors
{
    public const string NativeHostNotFound = "NATIVE_HOST_NOT_FOUND";
    public const string NativeHostNotReady = "NATIVE_HOST_NOT_READY";

    /// <summary>宿主槽位被占：原生宿主是全局单实例，官方客户端在跑时拉不起第二个。</summary>
    public const string NativeHostBusy = "NATIVE_HOST_BUSY";
    public const string NativeRpcTimeout = "NATIVE_RPC_TIMEOUT";
    public const string NativeRpcDisconnected = "NATIVE_RPC_DISCONNECTED";
    public const string UnsupportedPlatform = "UNSUPPORTED_PLATFORM";
    public const string AccountRequired = "ACCOUNT_REQUIRED";
    public const string PermissionRequired = "PERMISSION_REQUIRED";
    public const string DeviceNotFound = "DEVICE_NOT_FOUND";
    public const string FeatureNotSupported = "FEATURE_NOT_SUPPORTED";
    public const string NativeOperationFailed = "NATIVE_OPERATION_FAILED";
    public const string ProtocolVersionMismatch = "PROTOCOL_VERSION_MISMATCH";
    public const string InvalidParams = "INVALID_PARAMS";

    /// <summary>JSON-RPC 标准错误码：宿主没有实现该方法。</summary>
    public const string MethodNotFound = "-32601";

    private static readonly HashSet<string> RetryableSet = new(StringComparer.Ordinal)
    {
        NativeHostNotReady, NativeRpcTimeout, NativeRpcDisconnected,
        AccountRequired, PermissionRequired, NativeOperationFailed,
    };

    public static bool IsRetryable(string code) => RetryableSet.Contains(code);
}
