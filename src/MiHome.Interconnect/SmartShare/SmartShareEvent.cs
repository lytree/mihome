using System.Text.Json.Nodes;

namespace MiHome.Interconnect.SmartShare;

/// <summary>
/// 事件族 = 宿主事件方法名的第二段（<c>smartshare.&lt;family&gt;.event.&lt;name&gt;</c>）。
/// 取值来自 <c>docs/xiaomipcmanager/03-smartshare-rpc.md</c> §3.6 的 31 条通配订阅表。
/// </summary>
public enum SmartShareEventFamily
{
    Unknown = 0,

    /// <summary><c>register_smart_share_service_error</c>（31 条订阅里唯一不带 <c>smartshare.</c> 前缀的条目）。</summary>
    Service,

    Callback,
    Common,
    Connection,
    DeviceCenter,
    DeviceInfo,
    DevicePin,
    DeviceRing,
    Desktop,
    RelayBox,
    MiDrop,
    Handoff,
    Miracast,
    NetCollab,
    NfcShare,
    Earphone,
    PadShare,
    CameraCooperation,
    TelephoneCooperation,
    AudioShare,
    Power,
    LowPowerNotification,
    HwRadio,
    Update,
    FeatureSettings,
    AppSetting,
    ServiceChecker,
    TrayControl,
    Debug,
    Onetrack,
    System,
    Firewall,
    DistributedFile,
    ShareSearch,
    MiAccount,
}

/// <summary>
/// 一条强类型化的 <c>smartshare.*</c> 事件（基类）。
/// <para>
/// 字段映射依据：<c>_re/XiaomiPCManager/08-static/event-fields.csv</c>（157 事件 / 69 有负载字段，
/// A 级反编译 <c>SmartShareService.HandleXxxEvent</c> 的逐行字段读取）。各子类只保留**该族实际读取的字段**，
/// 未识别的字段仍可通过 <see cref="Payload"/> 取原始 JSON。
/// </para>
/// </summary>
public abstract record SmartShareEvent
{
    /// <summary>完整方法名，如 <c>smartshare.relayBox.event.clipboardSync.switchChanged</c>。</summary>
    public required string Method { get; init; }

    public required SmartShareEventFamily Family { get; init; }

    /// <summary>去掉 <c>smartshare.&lt;family&gt;.event.</c> 前缀后的事件名，如 <c>clipboardSync.switchChanged</c>。</summary>
    public required string EventName { get; init; }

    /// <summary>事件负载（回调里的 <c>params</c> 或 <c>response</c> 节点）；非对象负载时为空对象。</summary>
    public JsonObject Payload { get; init; } = new();

    /// <summary>原始 JSON（排障/回放用）。</summary>
    public string? RawJson { get; init; }

    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.Now;

    /// <summary><c>Family</c> + <c>EventName</c> 的展示键（日志、测试断言用）。</summary>
    public string Key => $"{Family}.{EventName}";

    public bool Is(SmartShareEventFamily family, string name)
        => Family == family && string.Equals(EventName, name, StringComparison.Ordinal);
}

/// <summary>未建模的事件族（无字段或暂未归类）：只保留方法名与原始负载。</summary>
public sealed record SmartShareRawEvent : SmartShareEvent;

/// <summary>
/// 跨设备剪贴板（<c>relayBox</c>，26 个事件、11 个带字段）。
/// 字段来源 <c>event-fields.csv</c> 第 2–11 行；<c>clipboardSync.switchChanged</c> 的 <c>enabled</c>
/// 在反编译里是 <c>protocolFields</c>（协议层字段），载荷里同样存在。
/// </summary>
public sealed record ClipboardSyncEvent : SmartShareEvent
{
    /// <summary><c>clipboardSync.switchChanged</c>：同步开关的新值。</summary>
    public bool? Enabled { get; init; }

    public string? DeviceId { get; init; }

    public string? DeviceName { get; init; }

    /// <summary><c>popUpDialog</c>：来源（phone / pad）。</summary>
    public string? Source { get; init; }

    /// <summary><c>popUpDialog</c> / <c>transferProgress</c>：展示文案。</summary>
    public string? TextShow { get; init; }

    /// <summary><c>popUpDialog</c> / <c>closeDialog</c>：对话框类型。</summary>
    public string? DialogType { get; init; }

    /// <summary><c>requestResult</c>：错误类型（原生 <c>errorType</c>）。</summary>
    public string? ErrorType { get; init; }

    /// <summary><c>requestResult</c>：请求序号。</summary>
    public string? SeqId { get; init; }

    /// <summary><c>showClipBoardMsg</c> / <c>showSmartClipBoardMsg</c>：是否来自平板。</summary>
    public bool? IsPad { get; init; }

    /// <summary><c>showClipBoardMsg</c> / <c>showSmartClipBoardMsg</c>：提示文案。</summary>
    public string? Message { get; init; }

    /// <summary><c>popUpDialog</c> / <c>conflictToastTip</c>：事件 id（原生 <c>eventId</c>）。</summary>
    public int? EventId { get; init; }

    public long? TotalLength { get; init; }

    public long? TransferredLength { get; init; }

    /// <summary>
    /// <c>transferProgress</c> 的 clipboard 进程字段名（<c>totalSize</c>/<c>currentSize</c>，
    /// 见 <c>08-static/clipboard-subscriptions.csv</c>）；与 <see cref="TotalLength"/> 同义。
    /// </summary>
    public long? TotalSize { get; init; }

    public long? CurrentSize { get; init; }

    /// <summary>
    /// <c>requestResult</c> 的 <c>errorType</c>：主程序里是字符串，clipboard 进程里是数字
    /// （<c>ClipboradSyncErrorType</c>：0 成功 / 1 失败 / 2 超时 / 3 取消 / 4 文件不存在 / 5 无）。
    /// </summary>
    public int? ErrorCode { get; init; }

    /// <summary><c>thumbnailDataList</c>：剪贴板条目列表（远端与本地混排）。</summary>
    public IReadOnlyList<ClipboardItem> Items { get; init; } = Array.Empty<ClipboardItem>();

    /// <summary>传输进度（0–1）；两种字段命名（<c>totalLength</c> / <c>totalSize</c>）都认。</summary>
    public double? Progress
    {
        get
        {
            var total = TotalLength ?? TotalSize;
            var current = TransferredLength ?? CurrentSize ?? 0;
            return total is > 0 ? Math.Clamp(current / (double)total.Value, 0d, 1d) : null;
        }
    }
}

/// <summary>
/// 文件互传（<c>midrop</c>，19 个事件、7 个带字段）：任务进度、状态、失败、接收确认。
/// 字段来源 <c>event-fields.csv</c> 第 141–159 行。
/// </summary>
public sealed record TransferEvent : SmartShareEvent
{
    public string? TaskId { get; init; }

    public string? DeviceId { get; init; }

    /// <summary><c>taskStateChanged</c>：任务状态码（原生未导出枚举，按原值透传）。</summary>
    public int? State { get; init; }

    /// <summary><c>taskStateChanged</code> / <c>showPopDialog</c>：任务类型。</summary>
    public string? TaskType { get; init; }

    /// <summary><c>updateProgress</c>：整体进度（原生按 0–100 分支，按原值透传）。</summary>
    public double? TotalProgress { get; init; }

    /// <summary><c>updateProgress</c>：当前文件进度。</summary>
    public double? CurrentProgress { get; init; }

    /// <summary><c>updateProgress</c>：剩余秒数。</summary>
    public int? RemainedSeconds { get; init; }

    public int? FileCount { get; init; }

    public string? FilePath { get; init; }

    /// <summary><c>changeTaskReceivingStatus</c>：是否正在接收。</summary>
    public bool? Receiving { get; init; }

    /// <summary><c>taskFailed</c>：错误码。</summary>
    public int? Error { get; init; }

    /// <summary><c>taskFailed</c>：是否接收方向失败。</summary>
    public bool? Receive { get; init; }

    /// <summary><c>taskSucceeded</c>：任务对象（原生直接塞整个 task）。</summary>
    public JsonObject? Task { get; init; }

    /// <summary><c>createSendTaskResult</c>：0 表示成功。</summary>
    public int? Result { get; init; }
}

/// <summary>
/// 应用接续（<c>handoff</c>，15 个事件、4 个带字段）的进度与抢占失败。
/// 字段来源 <c>event-fields.csv</c> 第 64–67 行。
/// </summary>
public sealed record HandoffEvent : SmartShareEvent
{
    /// <summary><c>businessType</c>：业务类型（下载 / 打开 WPS 等）。</summary>
    public string? BusinessType { get; init; }

    public string? Reason { get; init; }

    public long? Total { get; init; }

    public long? Transferred { get; init; }

    /// <summary>进度（0–1）；<see cref="Total"/> 缺失或为 0 时为 null。</summary>
    public double? Progress => Total is > 0
        ? Math.Clamp((Transferred ?? 0) / (double)Total.Value, 0d, 1d)
        : null;
}

/// <summary>
/// 设备连接 / 设备中心（<c>connection</c> 7 个事件 + <c>deviceCenter</c>）。
/// 这些事件大多无独立字段，负载里带设备对象；统一解析成 <see cref="SmartShareDevice"/>。
/// </summary>
public sealed record DeviceListEvent : SmartShareEvent
{
    public string? DeviceId { get; init; }

    public string? DeviceName { get; init; }

    /// <summary>事件里带的设备（<c>deviceAdded</c> / <c>deviceRemoved</c> / <c>deviceListGetResult</c>）。</summary>
    public IReadOnlyList<SmartShareDevice> Devices { get; init; } = Array.Empty<SmartShareDevice>();
}

/// <summary>
/// 互传设备列表事件（<c>smartshare.midrop.event.deviceAdded / deviceUpdated / deviceRemoved</c>）。
/// <para>
/// 电脑管家在 <c>SmartShareService.HandleMiDropEvent</c> 里按这些事件维护互传设备列表
/// （<c>deviceAdded/deviceUpdated</c> 读 <c>device</c> 对象、<c>deviceRemoved</c> 读 <c>deviceId</c>），
/// 互传页因此不需要重新拉快照就能看到附近设备。
/// </para>
/// </summary>
public sealed record MiDropDeviceListEvent : SmartShareEvent
{
    /// <summary>事件里的单台设备（<c>device</c> 对象，<c>deviceAdded/deviceUpdated</c>）。</summary>
    public MiDropDevice? Device { get; init; }

    /// <summary>事件里的设备 id（<c>deviceRemoved</c> 的数字 <c>deviceId</c>）。</summary>
    public string? DeviceId { get; init; }

    /// <summary><c>deviceRssiChanged</c>：信号强度。</summary>
    public int? Rssi { get; init; }

    /// <summary>事件里带的完整设备列表（<c>devices[]</c>，没有时为空）。</summary>
    public IReadOnlyList<MiDropDevice> Devices { get; init; } = Array.Empty<MiDropDevice>();

    /// <summary><c>deviceRemoved</c>：设备已离开。</summary>
    public bool IsRemoval => EventName == "deviceRemoved";
}

/// <summary>
/// 设备信息（<c>deviceInfo</c>，11 个事件、8 个带字段）：电量、锁屏、前台应用、NFC 提示。
/// 字段来源 <c>event-fields.csv</c> 第 93–101 行。
/// </summary>
public sealed record DeviceInfoEvent : SmartShareEvent
{
    /// <summary><c>phoneBatteryLevelResult</c>：设备标识（原生字段名 <c>idhash</c>）。</summary>
    public string? IdHash { get; init; }

    /// <summary><c>showNfcUsage</c>：设备标识（原生字段名 <c>deviceId</c>）。</summary>
    public string? DeviceId { get; init; }

    public int? BatteryLevel { get; init; }

    /// <summary><c>phoneBatteryLevelResult</c>：0 未充电、非 0 充电中（对齐 <c>ParseDevice</c>）。</summary>
    public int? PowerStatus { get; init; }

    public bool IsCharging => PowerStatus is not null && PowerStatus != 0;

    /// <summary><c>phoneLockStateChange</c>：是否锁屏。</summary>
    public bool? Locked { get; init; }

    /// <summary><c>getPhoneInfoResult</c>：手机名。</summary>
    public string? PhoneName { get; init; }

    /// <summary><c>displayDeviceModelImage</c>：机型图路径。</summary>
    public string? ImagePath { get; init; }

    /// <summary><c>updateActiveApp</c>：前台应用包名。</summary>
    public string? AppId { get; init; }

    public string? AppName { get; init; }

    public string? AppType { get; init; }

    public string? AppIcon { get; init; }

    public string? AppendInfo { get; init; }

    /// <summary><c>showNfcUsage</c>：是否展示 NFC 用法提示。</summary>
    public bool? Show { get; init; }
}

/// <summary>
/// 响铃找设备（<c>deviceRing</c>，3 个事件均带字段）。
/// 字段来源 <c>event-fields.csv</c> 第 102–104 行。
/// </summary>
public sealed record DeviceRingEvent : SmartShareEvent
{
    /// <summary><c>deviceSupportRing</c>：设备是否支持响铃。</summary>
    public bool? DeviceSupportRing { get; init; }

    /// <summary><c>deviceSupportRing</c>：手机端 App 是否支持。</summary>
    public bool? PackageSupport { get; init; }

    /// <summary><c>deviceSupportRing</c>：PC 端是否支持。</summary>
    public bool? PcSupportRing { get; init; }

    /// <summary><c>updateDeviceRingStatus</c>：响铃状态（1 开始 / 2 停止，原生按原值分支）。</summary>
    public int? Status { get; init; }

    /// <summary><c>deviceRingError</c>：错误码。</summary>
    public int? Error { get; init; }

    /// <summary><c>deviceRingError</c>：出错的方法名（原生字段名就是 <c>method</c>）。</summary>
    public string? TargetMethod { get; init; }
}

/// <summary>
/// 耳机（<c>earphone</c>，19 个事件、14 个带字段）。
/// 字段来源 <c>event-fields.csv</c> 第 105–119 行；<c>id</c> 是弹窗实体 id，<c>localId</c> 是连接实体 id。
/// </summary>
public sealed record EarphoneEvent : SmartShareEvent
{
    public int? LocalId { get; init; }

    /// <summary>弹窗事件的耳机 id（原生字段名 <c>id</c>）。</summary>
    public string? EarphoneId { get; init; }

    public string? Name { get; init; }

    /// <summary><c>popup.connectState</c> / <c>connectState</c>：连接状态码。</summary>
    public int? ConnectState { get; init; }

    /// <summary><c>connectState</c>：状态字符串（原生按字符串分支）。</summary>
    public string? State { get; init; }

    public int? ErrorCode { get; init; }

    /// <summary><c>info.mode</c>：降噪 / 通透模式（对齐 <see cref="EarphoneNoiseMode"/>）。</summary>
    public int? Mode { get; init; }

    public string? MmaStatus { get; init; }

    /// <summary><c>popup.sameAccountDevice</c>：是否同账号设备。</summary>
    public bool? SameAccountDevice { get; init; }

    /// <summary><c>sameAccountDevice</c>：同账号判定结果（原生字段名 <c>isSameAccount</c>）。</summary>
    public bool? IsSameAccount { get; init; }

    public string? PicPath { get; init; }

    /// <summary><c>deviceAdded</c>：完整设备对象。</summary>
    public SmartShareDevice? Device { get; init; }
}

/// <summary>
/// 平板协同（<c>padshare</c>，33 个事件、11 个带字段）。
/// 字段来源 <c>event-fields.csv</c> 第 46–62 行（share/coop/dragdrop）与第 133–140 行（mouseTrigger）。
/// </summary>
public sealed record PadShareEvent : SmartShareEvent
{
    /// <summary><c>coop.dropFuncStatus</c> / <c>share.shareModeStatus</c>：功能是否可用。</summary>
    public bool? IsEnable { get; init; }

    /// <summary><c>coop.monitorPositionChange</c>：显示器位置（与 <see cref="SmartShareGateway"/> 的 0–3 口径一致）。</summary>
    public int? Position { get; init; }

    public string? Exception { get; init; }

    /// <summary><c>triggerWindow*</c> / <c>promptWindowShow</c>：方向（left / right / top / bottom）。</summary>
    public string? Direction { get; init; }

    public double? PosX { get; init; }

    /// <summary><c>triggerWindowClose</c> / <c>confirmResult</c>：是否可以开始。</summary>
    public bool? CanStart { get; init; }

    /// <summary><c>triggerWindowClose</c> / <c>connectResult</c>：是否成功。</summary>
    public bool? Success { get; init; }

    public string? DeviceId { get; init; }
}

/// <summary>
/// 投屏接收（<c>miracast</c>，19 个事件、4 个带字段）。
/// 字段来源 <c>event-fields.csv</c> 第 68–82 行。
/// </summary>
public sealed record MiracastEvent : SmartShareEvent
{
    /// <summary><c>verifyResult</c>：验证码校验结果（0 成功）。</summary>
    public int? Result { get; init; }

    /// <summary><c>switchModeResult</c>：模式切换结果（对齐 <see cref="MiracastProjectionMode"/>）。</summary>
    public int? Mode { get; init; }

    /// <summary><c>firstPictureEvent</c>：是否由模式切换触发。</summary>
    public bool? IsSwitchMode { get; init; }

    /// <summary><c>deviceDisconnected</c>：是否正常断开（false = 异常断开）。</summary>
    public bool? Normally { get; init; }

    public string? DeviceId { get; init; }
}

/// <summary>
/// 网络协同（<c>netcollab</c>，9 个事件、5 个带字段）。
/// 字段来源 <c>event-fields.csv</c> 第 38–44 行；该族统一用 <c>devId</c>（不是 <c>deviceId</c>）。
/// </summary>
public sealed record NetCollabEvent : SmartShareEvent
{
    public string? DevId { get; init; }

    public int? Status { get; init; }

    public int? Error { get; init; }

    public string? ErrorString { get; init; }

    public string? RequestId { get; init; }

    public long? SetTime { get; init; }
}

/// <summary>NFC 触碰结果态（<c>nfcShare.arrived</c> / <c>succeeded</c> / <c>failed</c>）。</summary>
public enum NfcTouchOutcome
{
    Unknown = 0,
    Arrived = 1,
    Succeeded = 2,
    Failed = 3,
}

/// <summary>
/// NFC 触碰传文件（<c>nfcShare</c>，5 个事件、3 个带字段）。
/// 字段来源 <c>event-fields.csv</c> 第 34–36 行。
/// </summary>
public sealed record NfcTouchEvent : SmartShareEvent
{
    /// <summary><c>arrived</c>：待接收文件数。</summary>
    public int? Count { get; init; }

    public string? DeviceName { get; init; }

    public NfcTouchOutcome Outcome { get; init; }
}

/// <summary>
/// 屏幕协同（<c>desktop</c>，27 个事件、3 个带字段）。
/// 字段来源 <c>event-fields.csv</c> 第 21–31 行。
/// </summary>
public sealed record DesktopEvent : SmartShareEvent
{
    public string? DeviceId { get; init; }

    /// <summary><c>deviceScreenShareOpened</c>：共享桌面状态码（原生按 <c>state</c> 分支）。</summary>
    public int? State { get; init; }

    public string? DeviceName { get; init; }

    /// <summary><c>showRunPinAppTips</c>：提示类型（原生字段名 <c>type</c>）。</summary>
    public string? TipType { get; init; }
}

/// <summary>
/// 省电（<c>power</c>）：<c>powerSaveModeChanged</c>。该族在反编译里是"未解析"
/// （<c>event-fields.csv</c> 第 63 行），字段名按 <c>enabled</c> 兜底。
/// </summary>
public sealed record PowerEvent : SmartShareEvent
{
    public bool? Enabled { get; init; }
}
