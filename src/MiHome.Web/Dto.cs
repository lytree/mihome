namespace MiHome.Web;

// ------------------------------------------------------------------ 会话

/// <summary>当前会话状态。</summary>
public sealed record SessionDto(
    bool LoggedIn,
    bool Demo,
    string AuthFile,
    string? UserId,
    string? AuthError,
    string DataDirectory);

/// <summary>二维码登录会话。</summary>
public sealed record QrSessionDto(string SessionId, string QrSvg, string Status, string? Message);

/// <summary>登录轮询结果。</summary>
public sealed record QrPollDto(string Status, string? Message);

// ------------------------------------------------------------------ 设备

/// <summary>设备卡片（列表页用）。</summary>
public sealed record DeviceCardDto(
    string Did,
    string Name,
    string DisplayName,
    string Model,
    string? SpecType,
    bool Online,
    string? HomeId,
    string? Room,
    string Category,
    bool Favorite,
    bool Hidden,
    bool HasPanel,
    string? LastChannel,
    string? PrimaryProperty,
    int? PrimarySiid,
    int? PrimaryPiid,
    object? PrimaryValue,
    string? Headline);

/// <summary>控件类型（前端据此渲染）。</summary>
public sealed record PropertyDto(
    int Siid,
    int Piid,
    string Name,
    string Label,
    string Format,
    string Kind,
    bool Readable,
    bool Writable,
    double? Min,
    double? Max,
    double? Step,
    string? Unit,
    IReadOnlyList<OptionDto>? Options,
    object? Value,
    bool Primary);

/// <summary>枚举取值。</summary>
public sealed record OptionDto(object? Value, string Label);

/// <summary>动作。</summary>
public sealed record ActionDto(
    int Siid,
    int Aiid,
    string Name,
    string Label,
    IReadOnlyList<string> Arguments,
    bool NeedsArguments);

/// <summary>服务分组。</summary>
public sealed record ServiceDto(
    int Iid,
    string Name,
    string Label,
    IReadOnlyList<PropertyDto> Properties,
    IReadOnlyList<ActionDto> Actions);

/// <summary>设备面板（详情页用）。</summary>
public sealed record DevicePanelDto(
    string Did,
    string Name,
    string DisplayName,
    string Model,
    string? SpecType,
    bool Online,
    string? Room,
    string? Category,
    bool Favorite,
    string? LastChannel,
    IReadOnlyList<ServiceDto> Services,
    IReadOnlyList<PropertyDto> Sensors,
    long? SpecLoadedAt);

/// <summary>属性写入请求。</summary>
public sealed record SetPropertyRequest(int Siid, int Piid, System.Text.Json.JsonElement Value);

/// <summary>动作执行请求。</summary>
public sealed record RunActionRequest(int Siid, int Aiid, IReadOnlyList<System.Text.Json.JsonElement>? Arguments);

/// <summary>批量读值请求。</summary>
public sealed record ReadValuesRequest(IReadOnlyList<string> Dids);

/// <summary>批量写值结果。</summary>
public sealed record WriteResultDto(bool Ok, int Code, string? Message, string? Channel);

// ------------------------------------------------------------------ 场景 / 自动化

/// <summary>场景。</summary>
public sealed record SceneDto(string Id, string? Name, string? HomeId, bool Local);

/// <summary>场景执行结果。</summary>
public sealed record SceneRunDto(bool Success, string? Channel, string? Message);

/// <summary>自动化规则。</summary>
public sealed record RuleDto(
    string Id,
    string Name,
    bool Enabled,
    string TriggerType,
    string? Did,
    string? DeviceName,
    string? Property,
    string? Operator,
    object? Value,
    string? Time,
    IReadOnlyList<int>? Days,
    IReadOnlyList<RuleActionDto> Actions,
    int CooldownSeconds,
    string? LastResult,
    DateTimeOffset? LastRunAt);

/// <summary>规则动作。</summary>
public sealed record RuleActionDto(
    string Type,
    string? Did,
    string? DeviceName,
    string? Property,
    object? Value,
    string? SceneId,
    string? SceneName,
    int DelayMs);

/// <summary>规则执行记录。</summary>
public sealed record RuleRunDto(
    string RuleId,
    string RuleName,
    bool Success,
    string Message,
    DateTimeOffset At);

// ------------------------------------------------------------------ 事件

/// <summary>推送事件。</summary>
public sealed record EventDto(
    long Seq,
    string Did,
    string? DeviceName,
    string Kind,
    int Siid,
    int Piid,
    string? Property,
    string? Label,
    object? Value,
    IReadOnlyList<object?>? Arguments,
    DateTimeOffset Timestamp,
    string? Message);

// ------------------------------------------------------------------ 历史 / 趋势

/// <summary>曲线上的一个点。</summary>
public sealed record HistoryPointDto(long T, double V);

/// <summary>一条曲线（对应一个数值属性）。</summary>
public sealed record HistorySeriesDto(
    string Key,
    string Name,
    string Label,
    string? Unit,
    IReadOnlyList<HistoryPointDto> Points,
    double Min,
    double Max,
    double Avg,
    double? Last,
    double? Change);

/// <summary>设备趋势数据。</summary>
public sealed record HistoryDto(
    string Did,
    string DeviceName,
    bool Enabled,
    int IntervalSeconds,
    int RetentionDays,
    DateTimeOffset From,
    DateTimeOffset To,
    IReadOnlyList<HistorySeriesDto> Series);

/// <summary>历史导出结果：文件名 + 完整 CSV 文本（含 BOM）。</summary>
public sealed record HistoryExportDto(
    string FileName,
    string Content,
    int Rows,
    int Columns,
    bool Truncated);

// ------------------------------------------------------------------ 概览 / 诊断

/// <summary>概览统计。</summary>
public sealed record OverviewDto(
    int Devices,
    int Online,
    int Favorites,
    int Scenes,
    int LocalScenes,
    int Rules,
    int EnabledRules,
    int Rooms,
    string? Gateway,
    IReadOnlyList<HomeDto> Homes,
    IReadOnlyList<DeviceCardDto> Cards,
    IReadOnlyList<EventDto> RecentEvents,
    IReadOnlyList<RuleRunDto> RecentRuns);

/// <summary>家庭。</summary>
public sealed record HomeDto(string? Id, string? Name, int DeviceCount, int OnlineCount);

/// <summary>局域网发现结果。</summary>
public sealed record DiscoveredDto(
    string Address,
    int Port,
    string? DeviceId,
    string? Name,
    string? Model,
    bool Bound);

/// <summary>诊断信息。</summary>
public sealed record DiagnosticsDto(
    bool CloudReady,
    bool TokenValid,
    string AuthFile,
    bool AuthFileExists,
    int DeviceCount,
    int LanDevices,
    bool CentralConfigured,
    TimeSpan? CertificateValidity,
    string? CentralError,
    string SpecCacheDirectory,
    int SpecCachedFiles,
    IReadOnlyList<string> Channels,
    string PlatformVersion);
