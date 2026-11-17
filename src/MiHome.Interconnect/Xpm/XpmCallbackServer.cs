using System.Globalization;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Protocol;

namespace MiHome.Interconnect.Xpm;

/// <summary>
/// XPM 宿主的事件回调服务端（替代轮询）。
/// <para>
/// 宿主通过 <c>smartshare.callback.register</c> 拿到我们的命名管道端点后，主动连上来调用 Thrift 方法
/// <c>OnJsonEvent(string eventJson)</c>（TBinaryProtocol、无 framing）。事件 JSON 形如
/// <c>{"method":"smartshare.midrop.event.taskArrived","params":{…}}</c>，这里翻译成互联的事件名，
/// 上层 <c>InterconnectClient.OnNotification</c> 的解码逻辑不用改。
/// </para>
/// <para>
/// 注册失败 / 宿主不接受回调时由调用方保留轮询作为兜底，不把连接判死。
/// </para>
/// </summary>
public sealed class XpmCallbackServer : IAsyncDisposable
{
    private const string EventMethod = "OnJsonEvent";
    private const int PipeSlots = 4;
    private const int MaxPipeInstances = 16;

    /// <summary>与官方客户端一致：订阅全部事件族，未识别的事件翻译阶段直接丢弃。</summary>
    private static readonly string[] Subscriptions =
    [
        "smartshare.deviceCenter.event.*",
        "smartshare.connection.event.*",
        "smartshare.devicepin.event.*",
        "smartshare.midrop.event.*",
        "smartshare.desktop.event.*",
        "smartshare.deviceRing.event.*",
        "smartshare.deviceInfo.event.*",
        "smartshare.relayBox.event.*",
        "smartshare.miAccount.event.*",
        "smartshare.appSetting.event.*",
        "smartshare.update.event.*",
        "smartshare.common.event.*",
    ];

    private readonly XpmSmartShareClient _client;
    private readonly XpmInterconnectCaller _caller;
    private readonly Action<string>? _log;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<Task> _slots = [];
    private bool _started;

    public XpmCallbackServer(
        XpmSmartShareClient client,
        XpmInterconnectCaller caller,
        Action<string>? log = null)
    {
        _client = client;
        _caller = caller;
        _log = log;

        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        ClientId = $"MiHome-{Environment.ProcessId}-{nonce}";
        Endpoint = $"xpm2_mi_smart_share_callback_thrift_mihome_{Environment.ProcessId}_{nonce}";
    }

    public string ClientId { get; }

    public string Endpoint { get; }

    /// <summary>翻译后的事件（topic 用互联契约名）。</summary>
    public event Action<string, JsonNode?>? Notification;

    /// <summary>
    /// 小米电脑管家自身的更新检查完成（<c>smartshare.update.event.manualCheckUpdate</c>），
    /// 参数形如 <c>{"version":"6.0.0.39","changeLogs":"","canSkip":false}</c>；
    /// 检查超时（<c>manualCheckTimeout</c>）时传 <c>null</c>。
    /// </summary>
    public event Action<JsonNode?>? HostUpdateChecked;

    /// <summary>
    /// 连接 / 置顶类事件到达：设备在线态、常用设备可能在变，但事件本身不带完整设备列表，
    /// 由会话方转成「立即拉一次设备列表」。
    /// </summary>
    public event Action? DeviceListInvalidated;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_started)
        {
            return;
        }

        _started = true;

        // 先把管道实例建出来（构造即开始监听），再注册；否则宿主收到注册后会连不上。
        var servers = new List<NamedPipeServerStream>(PipeSlots);
        for (var i = 0; i < PipeSlots; i++)
        {
            servers.Add(CreatePipe());
        }

        foreach (var server in servers)
        {
            var pipe = server;
            _slots.Add(Task.Run(() => SlotLoopAsync(pipe, _cts.Token)));
        }

        var subscriptions = new JsonArray();
        foreach (var item in Subscriptions)
        {
            subscriptions.Add(JsonValue.Create(item));
        }

        await _client.InvokeAsync(
            "smartshare.callback.register",
            new JsonObject
            {
                ["clientId"] = ClientId,
                ["protocol"] = "thrift",
                ["endpoint"] = Endpoint,
                ["subscriptions"] = subscriptions,
            },
            null,
            cancellationToken).ConfigureAwait(false);

        _log?.Invoke($"XPM 事件回调已注册：endpoint={Endpoint}，管道 {PipeSlots} 条");
    }

    private NamedPipeServerStream CreatePipe()
        => new(
            Endpoint,
            PipeDirection.InOut,
            MaxPipeInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            64 * 1024,
            64 * 1024);

    private async Task SlotLoopAsync(NamedPipeServerStream initial, CancellationToken cancellationToken)
    {
        var server = initial;
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                await HandleClientAsync(server, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (IOException ex)
            {
                _log?.Invoke($"XPM 回调管道断开：{ex.Message}");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log?.Invoke($"XPM 回调管道异常：{ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                await server.DisposeAsync().ConfigureAwait(false);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                server = CreatePipe();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log?.Invoke($"XPM 回调管道重建失败：{ex.Message}");
                break;
            }
        }
    }

    private async Task HandleClientAsync(NamedPipeServerStream server, CancellationToken cancellationToken)
    {
        while (server.IsConnected && !cancellationToken.IsCancellationRequested)
        {
            var call = await ThriftBinary.ReadCallStringAsync(server, cancellationToken).ConfigureAwait(false);
            if (call is null)
            {
                return;
            }

            if (string.Equals(call.Value.Name, EventMethod, StringComparison.Ordinal)
                && call.Value.Text is { Length: > 0 } json)
            {
                Dispatch(json);
            }

            var reply = ThriftBinary.EncodeEmptyReply(call.Value.Name, call.Value.SeqId);
            await server.WriteAsync(reply, cancellationToken).ConfigureAwait(false);
            await server.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private void Dispatch(string eventJson)
    {
        try
        {
            var root = JsonNode.Parse(eventJson);
            var method = root?["method"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(method))
            {
                _log?.Invoke($"XPM 回调事件缺少 method：{eventJson}");
                return;
            }

            var parameters = root?["params"];

            if (IsDeviceTopologyEvent(method))
            {
                DeviceListInvalidated?.Invoke();
            }

            // 先把任务状态记下来：respondToTransfer 需要 taskArrived 里的 nounce/channel。
            switch (method)
            {
                case "smartshare.midrop.event.taskArrived":
                    _caller.RememberTask(parameters?["task"], assumeReceive: true);
                    break;
                case "smartshare.midrop.event.taskCreated":
                    _caller.RememberTask(parameters?["task"]);
                    break;
                case "smartshare.midrop.event.taskSucceeded":
                case "smartshare.midrop.event.taskFailed":
                case "smartshare.midrop.event.taskStateChanged":
                case "smartshare.midrop.event.updateProgress":
                case "smartshare.midrop.event.updateTaskInfo":
                    _caller.RememberEvent(parameters);
                    break;
                case "smartshare.update.event.manualCheckUpdate":
                    HostUpdateChecked?.Invoke(parameters);
                    break;
                case "smartshare.update.event.manualCheckTimeout":
                    _log?.Invoke("XPM 更新检查超时（manualCheckTimeout）");
                    HostUpdateChecked?.Invoke(null);
                    break;
            }

            if (TranslateEvent(method, parameters, _caller.DirectionOf) is { } translated)
            {
                Notification?.Invoke(translated.Topic, translated.Payload);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 事件翻译失败不能打断回管道：宿主只关心我们有没有回执。
            _log?.Invoke($"XPM 回调事件处理失败：{ex.GetType().Name}: {ex.Message}（{eventJson}）");
        }
    }

    /// <summary>
    /// 解析 <c>manualCheckUpdate</c> 事件参数：取最新版本号与更新说明；
    /// 没有版本号（超时事件传 <c>null</c>）时返回 <c>null</c>。
    /// </summary>
    public static (string Version, string? ChangeLogs)? ParseHostUpdate(JsonNode? parameters)
    {
        var version = parameters?["version"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(version))
        {
            return null;
        }

        var logs = parameters?["changeLogs"]?.GetValue<string>();
        return (version.Trim(), string.IsNullOrWhiteSpace(logs) ? null : logs.Trim());
    }

    /// <summary>
    /// 原生事件 →互联事件。返回 <c>null</c> 表示该事件没有对应的互联语义（例如设备增删，
    /// 由轮询刷新设备列表补齐）。
    /// </summary>
    public static (string Topic, JsonNode? Payload)? TranslateEvent(
        string method,
        JsonNode? parameters,
        Func<string, string?>? directionOf = null)
    {
        string Direction(string? taskId)
            => directionOf?.Invoke(taskId ?? string.Empty) ?? "send";

        switch (method)
        {
            case "smartshare.midrop.event.taskArrived":
            {
                var task = parameters?["task"];
                var taskId = Text(task?["taskId"]);
                if (string.IsNullOrEmpty(taskId))
                {
                    return null;
                }

                // 宿主对本端自己发起的任务也会发 taskArrived：只有明确是「发送」时才按进度处理，
                // 否则界面会显示成「发给自己」并让用户点接收 / 拒绝，把这次发送弄失败。
                if (directionOf?.Invoke(taskId) == "send")
                {
                    return Progress(taskId, task?["deviceId"], "running", task?["fileCount"],
                        null, null, null, "send");
                }

                return (InterconnectEvents.TransferArrived, new JsonObject
                {
                    ["operationId"] = taskId,
                    ["taskId"] = taskId,
                    ["deviceId"] = XpmInterconnectCaller.UInt32ToHex(task?["deviceId"]),
                    ["fileCount"] = task?["fileCount"]?.DeepClone() ?? JsonValue.Create(0),
                    ["fileName"] = FirstFileName(task),
                    ["files"] = task?["files"]?.DeepClone(),
                });
            }

            case "smartshare.midrop.event.taskCreated":
            {
                var task = parameters?["task"];
                var taskId = Text(task?["taskId"]);
                return Progress(taskId, task?["deviceId"], "running", task?["fileCount"], null, null, null,
                    Direction(taskId));
            }

            case "smartshare.midrop.event.taskSucceeded":
            {
                var task = parameters?["task"] ?? parameters;
                var taskId = Text(task?["taskId"]);
                return Progress(taskId, task?["deviceId"], "succeeded", task?["fileCount"], null, null, null,
                    Direction(taskId));
            }

            case "smartshare.midrop.event.taskFailed":
            {
                var taskId = Text(parameters?["taskId"]);
                var error = Text(parameters?["error"]);
                return Progress(
                    taskId,
                    parameters?["deviceId"],
                    "failed",
                    parameters?["fileCount"],
                    null,
                    null,
                    string.IsNullOrEmpty(error) ? "传输失败" : error,
                    Direction(taskId));
            }

            case "smartshare.midrop.event.taskStateChanged":
            {
                var taskId = Text(parameters?["taskId"]);
                var status = XpmInterconnectCaller.MapTaskState(Int(parameters?["state"]));
                var direction = Int(parameters?["type"]) == 1 ? "receive" : Direction(taskId);
                return Progress(taskId, parameters?["deviceId"], status, null, null, null, null, direction);
            }

            case "smartshare.midrop.event.updateProgress":
            {
                var taskId = Text(parameters?["taskId"]);
                var current = Long(parameters?["currentProgress"]);
                var total = Long(parameters?["totalProgress"]);
                double? progress = total is > 0
                    ? Math.Clamp((double)(current ?? 0) / total.Value, 0, 1)
                    : null;
                return Progress(
                    taskId,
                    parameters?["deviceId"],
                    "running",
                    null,
                    current,
                    total,
                    null,
                    Direction(taskId),
                    progress);
            }

            case "smartshare.midrop.event.updateTaskInfo":
            {
                var taskId = Text(parameters?["taskId"]);
                var path = Text(parameters?["filePath"]);
                var fileName = string.IsNullOrWhiteSpace(path)
                    ? null
                    : System.IO.Path.GetFileName(path);
                return Progress(
                    taskId,
                    parameters?["deviceId"],
                    "running",
                    parameters?["fileCount"],
                    null,
                    null,
                    null,
                    Direction(taskId),
                    fileName: fileName);
            }

            case "smartshare.deviceCenter.event.devicesChanged":
            {
                if (parameters is null)
                {
                    return null;
                }

                var source = parameters is JsonArray
                    ? new JsonObject { ["devices"] = parameters.DeepClone() }
                    : parameters;
                return (InterconnectEvents.DeviceListChanged, new JsonObject
                {
                    ["devices"] = XpmInterconnectCaller.MapDevices(source),
                });
            }

            case "smartshare.desktop.event.deviceScreenShareOpened":
            {
                var status = Int(parameters?["state"]) switch
                {
                    0 => "closed",
                    1 => "open",
                    2 => "connecting",
                    _ => null,
                };
                if (status is null)
                {
                    return null;
                }

                return (InterconnectEvents.SharedDesktopStatus, new JsonObject
                {
                    ["status"] = status,
                    ["deviceId"] = Text(parameters?["deviceId"]) ?? string.Empty,
                });
            }

            case "smartshare.relayBox.event.clipboardSync.switchChanged":
                return (InterconnectEvents.SettingsChanged, new JsonObject
                {
                    ["crossDeviceClipboardEnabled"] =
                        Bool(parameters?["enabled"]) || Bool(parameters?["on"]),
                });

            case "smartshare.deviceRing.event.updateDeviceRingStatus":
                return (InterconnectEvents.RingStatusChanged, new JsonObject
                {
                    ["deviceId"] = Text(parameters?["deviceId"]) ?? string.Empty,
                    ["status"] = RingState(Int(parameters?["status"])),
                });

            case "smartshare.deviceRing.event.deviceRingError":
                return (InterconnectEvents.RingStatusChanged, new JsonObject
                {
                    ["deviceId"] = Text(parameters?["deviceId"]) ?? string.Empty,
                    ["status"] = "failed",
                    // 宿主给的是错误码（int），不是文案。
                    ["error"] = (Int(parameters?["error"] ?? parameters?["status"]) ?? -1).ToString(
                        CultureInfo.InvariantCulture),
                });

            case "smartshare.deviceInfo.event.phoneBatteryLevelResult":
                return (InterconnectEvents.DeviceBatteryChanged, new JsonObject
                {
                    ["deviceId"] = Text(parameters?["idhash"] ?? parameters?["deviceId"]) ?? string.Empty,
                    ["batteryLevel"] = Int(parameters?["batteryLevel"]),
                    ["charging"] = Int(parameters?["powerStatus"]) is > 0,
                });

            case "smartshare.miAccount.event.loginSuccess":
                return (InterconnectEvents.AccountChanged, new JsonObject
                {
                    ["loggedIn"] = true,
                    ["source"] = "xpm",
                    ["tokenAvailable"] = true,
                    ["miAccountId"] = Text(parameters?["miAccountId"]),
                });

            case "smartshare.miAccount.event.logout":
                return (InterconnectEvents.AccountChanged, new JsonObject
                {
                    ["loggedIn"] = false,
                    ["source"] = "xpm",
                    ["tokenAvailable"] = false,
                });

            default:
                return null;
        }
    }

    /// <summary>设备连接 / 置顶事件：只说明拓扑变了，设备列表要重新拉一次。</summary>
    private static bool IsDeviceTopologyEvent(string method)
        => method.StartsWith("smartshare.connection.event.", StringComparison.Ordinal)
            || method.StartsWith("smartshare.devicepin.event.", StringComparison.Ordinal);

    /// <summary><c>DeviceRingRuntimeState</c>（1 idle / 2 sendingRing / 3 ringing / 4 sendingStop）→互联状态词。</summary>
    internal static string RingState(int? state) => state switch
    {
        1 => "idle",
        2 => "sendingRing",
        3 => "ringing",
        4 => "sendingStop",
        _ => "unknown",
    };

    private static (string Topic, JsonNode? Payload)? Progress(
        string? taskId,
        JsonNode? deviceId,
        string status,
        JsonNode? fileCount,
        long? currentSize,
        long? totalSize,
        string? error,
        string direction,
        double? progress = null,
        string? fileName = null)
    {
        if (string.IsNullOrEmpty(taskId))
        {
            return null;
        }

        var payload = new JsonObject
        {
            ["operationId"] = taskId,
            ["taskId"] = taskId,
            ["deviceId"] = XpmInterconnectCaller.UInt32ToHex(deviceId),
            ["direction"] = direction,
            ["status"] = status,
            ["fileCount"] = fileCount?.DeepClone(),
            ["currentSize"] = currentSize,
            ["totalSize"] = totalSize is > 0 ? totalSize : null,
            ["progress"] = progress,
            ["fileName"] = fileName,
            ["error"] = error,
        };

        return (InterconnectEvents.TransferProgress, payload);
    }

    private static string? FirstFileName(JsonNode? task)
    {
        if (task?["files"] is not JsonArray files)
        {
            return null;
        }

        foreach (var file in files)
        {
            if (Text(file?["fileName"]) is { Length: > 0 } name)
            {
                return name;
            }
        }

        return null;
    }

    private static string? Text(JsonNode? node)
    {
        if (node is null)
        {
            return null;
        }

        return node is JsonValue value && value.TryGetValue<string>(out var text)
            ? text
            : node.ToJsonString();
    }

    private static bool Bool(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<bool>(out var flag) && flag;

    private static int? Int(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return null;
        }

        if (value.TryGetValue<int>(out var number))
        {
            return number;
        }

        if (value.TryGetValue<long>(out var large) && large is >= int.MinValue and <= int.MaxValue)
        {
            return (int)large;
        }

        return value.TryGetValue<string>(out var text) && int.TryParse(text, out var parsed) ? parsed : null;
    }

    private static long? Long(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return null;
        }

        if (value.TryGetValue<long>(out var number))
        {
            return number;
        }

        return value.TryGetValue<string>(out var text) && long.TryParse(text, out var parsed) ? parsed : null;
    }

    public async ValueTask DisposeAsync()
    {
        if (!_started)
        {
            _cts.Dispose();
            return;
        }

        _started = false;

        try
        {
            await _client.InvokeAsync(
                "smartshare.callback.unregister",
                new JsonObject { ["clientId"] = ClientId },
                null,
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InterconnectException or IOException or TimeoutException)
        {
            _log?.Invoke($"XPM 事件回调注销失败：{ex.Message}");
        }

        try
        {
            await _cts.CancelAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }

        foreach (var slot in _slots)
        {
            try
            {
                await slot.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException
                or AggregateException)
            {
            }
        }

        _cts.Dispose();
    }
}
