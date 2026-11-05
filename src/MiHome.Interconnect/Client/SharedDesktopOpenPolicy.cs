namespace MiHome.Interconnect.Client;

/// <summary><c>openSharedDesktop</c> 回执的语义分类。</summary>
public enum SharedDesktopOpenOutcome
{
    /// <summary>原生受理了本次打开请求。</summary>
    Accepted,

    /// <summary>原生已有打开任务在途（幂等拒绝），应继续等待画面而不是报失败。</summary>
    InProgress,

    /// <summary>设备已经打开共享桌面（重复打开被原生当作 no-op）。</summary>
    AlreadyOpen,

    /// <summary>真正的失败（原生拒收且原因不是幂等码）。</summary>
    Failed,
}

/// <summary>
/// 妙享桌面打开请求的策略：回执分类 + in-flight 保护。
/// <para>
/// 原生 <c>SharedDesktopAdapter</c> 在「设备正在连接」或「已有 active task」时回
/// <c>{accepted:false, reason:"shared-desktop-open-in-progress"}</c>，这是幂等拒绝而不是真失败
/// （<c>MiSmartShareDLL.c:300370 / :300605 / :300653</c>）；重复打开已连接的设备则回 <c>"already-open"</c>。
/// </para>
/// </summary>
public sealed class SharedDesktopOpenPolicy
{
    /// <summary>原生「打开进行中」幂等码。</summary>
    public const string OpenInProgressReason = "shared-desktop-open-in-progress";

    /// <summary>原生「已经打开」幂等码。</summary>
    public const string AlreadyOpenReason = "already-open";

    private readonly object _gate = new();
    private string? _inFlightDeviceId;

    /// <summary>当前是否有打开请求在途。</summary>
    public bool IsInFlight
    {
        get
        {
            lock (_gate)
            {
                return _inFlightDeviceId is not null;
            }
        }
    }

    /// <summary>把回执分成「受理 / 进行中 / 已打开 / 失败」四类。</summary>
    public static SharedDesktopOpenOutcome Classify(NativeReceipt receipt)
    {
        // 幂等码优先：already-open 即使被原生标成 accepted 也不该再走「等手机确认」分支
        if (Matches(receipt.Reason, AlreadyOpenReason))
        {
            return SharedDesktopOpenOutcome.AlreadyOpen;
        }

        if (Matches(receipt.Reason, OpenInProgressReason))
        {
            return SharedDesktopOpenOutcome.InProgress;
        }

        return receipt.Accepted
            ? SharedDesktopOpenOutcome.Accepted
            : SharedDesktopOpenOutcome.Failed;
    }

    /// <summary>登记一次打开请求；已有请求在途时返回 <c>false</c>，调用方不要重复打到原生。</summary>
    public bool TryBegin(string deviceId)
    {
        lock (_gate)
        {
            if (_inFlightDeviceId is not null)
            {
                return false;
            }

            _inFlightDeviceId = deviceId;
            return true;
        }
    }

    /// <summary>结束打开请求；传入的 deviceId 与在途设备不一致时不清理。</summary>
    public void End(string? deviceId = null)
    {
        lock (_gate)
        {
            if (deviceId is null || string.Equals(_inFlightDeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
            {
                _inFlightDeviceId = null;
            }
        }
    }

    private static bool Matches(string? reason, string expected)
        => string.Equals(reason, expected, StringComparison.OrdinalIgnoreCase);
}
