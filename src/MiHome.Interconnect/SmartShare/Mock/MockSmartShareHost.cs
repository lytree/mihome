using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using MiHome.Interconnect.SmartShare.Thrift;
using MiHome.Interconnect.Transport;

namespace MiHome.Interconnect.SmartShare.Mock;

/// <summary>
/// 进程内 <c>MiSmartShareHost.exe</code> 替身：应答 Thrift <c>InvokeJson</c> 并按内层 JSON-RPC
/// 信封返回 <c>{jsonrpc,id,result}</c>。用于单测与 Mock 端到端（无需真实宿主）。
/// </summary>
public sealed class MockSmartShareHost : IAsyncDisposable
{
    private readonly ConcurrentBag<Stream> _streams = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly List<string> _received = [];
    private readonly List<string> _receivedThriftMethods = [];
    private readonly ThriftCodecOptions _codec;
    private int _connectionCount;

    public MockSmartShareHost(ThriftCodecOptions? codec = null)
    {
        _codec = codec ?? new ThriftCodecOptions();
    }

    /// <summary>收到的内层 <c>smartshare.*</code> 方法名（按到达顺序）。</summary>
    public IReadOnlyList<string> ReceivedMethods
    {
        get
        {
            lock (_received)
            {
                return [.. _received];
            }
        }
    }

    /// <summary>收到的 Thrift 层方法名（正常宿主方向应全是字面量 <c>Invoke</c>）。</summary>
    public IReadOnlyList<string> ReceivedThriftMethods
    {
        get
        {
            lock (_receivedThriftMethods)
            {
                return [.. _receivedThriftMethods];
            }
        }
    }

    /// <summary>已建立的连接数。</summary>
    public int ConnectionCount => Volatile.Read(ref _connectionCount);

    /// <summary>
    /// 业务处理器：入参是 <c>smartshare.*</c> 方法名与 params，返回 <c>result</c> 节点；
    /// 返回 null 表示返回 <c>{ok:true}</c>；抛出 <see cref="MockRpcError"/> 表示返回 <c>error</c>。
    /// </summary>
    public Func<string, JsonNode?, JsonNode?>? Handler { get; set; }

    /// <summary>注入给 <see cref="SmartShareClientOptions.TransportFactory"/> 的连接工厂。</summary>
    public ThriftTransportFactory CreateTransportFactory() => (_, _) =>
    {
        var pair = InMemoryDuplexStream.CreatePair();
        _streams.Add(pair.Server);
        Interlocked.Increment(ref _connectionCount);

        var token = _lifetime.Token;
        _ = Task.Run(() => ServeAsync(pair.Server, token), CancellationToken.None);
        return Task.FromResult<IThriftTransport>(new StreamThriftTransport(pair.Client));
    };

    private async Task ServeAsync(Stream stream, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var message = await TBinaryCodec.ReadAsync(stream, _codec, cancellationToken).ConfigureAwait(false);
                if (message is null)
                {
                    break;
                }

                if (message.Type == ThriftMessageType.Oneway)
                {
                    continue;
                }

                var responseText = Handle(message);
                var reply = TBinaryCodec.EncodeReply(
                    message.Name,
                    message.SequenceId,
                    [new ThriftField(0, ThriftType.String, responseText)],
                    _codec);

                await stream.WriteAsync(reply, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ThriftException or ObjectDisposedException)
        {
            // 关闭/断开：静默
        }
    }

    private string Handle(ThriftMessage message)
    {
        var method = message.GetString(1) ?? string.Empty;
        var requestJson = message.GetString(2) ?? "{}";

        JsonObject request;
        try
        {
            request = JsonNode.Parse(requestJson) as JsonObject ?? new JsonObject();
        }
        catch (System.Text.Json.JsonException)
        {
            return """{"jsonrpc":"2.0","id":0,"error":{"code":-32700,"message":"Parse error"}}""";
        }

        var rpcMethod = request["method"]?.ToString() ?? string.Empty;
        var id = request["id"]?.DeepClone() ?? JsonValue.Create(0);

        lock (_receivedThriftMethods)
        {
            _receivedThriftMethods.Add(method);
        }

        lock (_received)
        {
            _received.Add(rpcMethod);
        }

        var parameters = request["params"];
        try
        {
            var result = Handler?.Invoke(rpcMethod, parameters) ?? DefaultResult(rpcMethod, parameters);
            var response = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["result"] = result?.DeepClone() ?? new JsonObject { ["ok"] = true },
            };
            return response.ToJsonString();
        }
        catch (MockRpcError error)
        {
            return BuildError(id, error.Code, error.Message);
        }
    }

    private JsonNode DefaultResult(string rpcMethod, JsonNode? parameters) => rpcMethod switch
    {
        SmartShareMethods.Ping => new JsonObject { ["ok"] = true },
        SmartShareMethods.GetDeviceList or SmartShareMethods.ConnectionGetDeviceList => new JsonObject
        {
            ["devices"] = new JsonArray
            {
                new JsonObject
                {
                    ["idhash"] = "mock-phone-1",
                    ["name"] = "Mock 手机",
                    ["modelName"] = "Xiaomi 15",
                    ["deviceType"] = 1,
                    ["source"] = "lyra",
                    ["sameAccount"] = true,
                    ["connectedDevice"] = true,
                    ["connectStatus"] = 2,
                    ["batteryLevel"] = 76,
                    ["isCharging"] = false,
                    ["features"] = new JsonArray { "batteryLevel", "ringDevice", "hotspot", "mirror" },
                },
                new JsonObject
                {
                    ["idhash"] = "mock-pad-1",
                    ["name"] = "Mock 平板",
                    ["modelName"] = "Xiaomi Pad 7",
                    ["deviceType"] = 2,
                    ["source"] = "padshare",
                    ["sameAccount"] = true,
                    ["connectedDevice"] = false,
                    ["connectStatus"] = 0,
                    ["batteryLevel"] = 58,
                    ["features"] = new JsonArray { "padShare", "padMirror", "batteryLevel" },
                },
                new JsonObject
                {
                    ["idhash"] = "mock-buds-1",
                    ["name"] = "Mock 耳机",
                    ["modelName"] = "Xiaomi Buds 5",
                    ["deviceType"] = 5,
                    ["source"] = "earphone",
                    ["localId"] = 12,
                    ["connectedDevice"] = true,
                    ["connectStatus"] = 2,
                    ["leftBattery"] = 88,
                    ["rightBattery"] = 84,
                    ["boxBattery"] = 90,
                    ["mod"] = "1",
                    ["features"] = new JsonArray { "batteryLevel" },
                },
            },
        },
        SmartShareMethods.GetDeviceBatteryLevel => new JsonObject { ["batteryLevel"] = 76 },
        SmartShareMethods.GetPinnedDevices => new JsonObject { ["devices"] = new JsonArray() },
        SmartShareMethods.PadShareStart => SetPadShareRunning(true),
        SmartShareMethods.PadShareExit => SetPadShareRunning(false),
        SmartShareMethods.PadShareIsRunning => new JsonObject { ["running"] = _padShareRunning },
        SmartShareMethods.PadShareSetMonitorPosition => SetPadShareMonitorPosition(parameters),
        SmartShareMethods.PadShareGetMonitorPosition => new JsonObject { ["position"] = PadShareMonitorPosition },
        SmartShareMethods.PadCoopGetCurMode => new JsonObject { ["mode"] = 2 },
        SmartShareMethods.MiracastGetWindowList => new JsonObject
        {
            ["windows"] = new JsonArray
            {
                new JsonObject
                {
                    ["hwnd"] = 65537,
                    ["windowTitle"] = "Mock 投屏窗口",
                    ["windowPath"] = @"C:\Windows\System32\notepad.exe",
                    ["width"] = 1280,
                    ["height"] = 720,
                },
            },
        },
        SmartShareMethods.CameraGetList => new JsonObject
        {
            ["cameras"] = new JsonArray
            {
                new JsonObject
                {
                    ["cameraId"] = "mock-phone-1_back",
                    ["deviceName"] = "Mock 手机（后置）",
                    ["cameraType"] = 1,
                },
                new JsonObject
                {
                    ["cameraId"] = "mock-phone-1_front",
                    ["deviceName"] = "Mock 手机（前置）",
                    ["cameraType"] = 2,
                },
            },
        },
        SmartShareMethods.ClipboardGetSwitch => new JsonObject { ["enabled"] = _clipboardSyncOn },
        SmartShareMethods.ClipboardSetSwitch => SetClipboardSyncSwitch(parameters),
        SmartShareMethods.HandoffGetSwitch => new JsonObject { ["on"] = true },
        SmartShareMethods.GetRemoteFileManagement => new JsonObject { ["enabled"] = false },
        SmartShareMethods.GetShowNotification => new JsonObject { ["enabled"] = true },
        SmartShareMethods.EarphoneIsAutoFlowSupported => new JsonObject { ["support"] = true },
        SmartShareMethods.EarphoneIsAutoFlowEnabled => new JsonObject { ["enable"] = false },
        SmartShareMethods.EarphoneSetTransparencyMode
            or SmartShareMethods.EarphoneSetNoiseCancellationMode
            or SmartShareMethods.EarphoneSetCloseMode => new JsonObject { ["result"] = 100 },

        // ---- 2026-11-02 补全方法的 Mock 形状 ----
        SmartShareMethods.DesktopGetCanSupportWlan or SmartShareMethods.DesktopIsSupportWlan
            => new JsonObject { ["support"] = true },
        SmartShareMethods.DesktopGetTitleState => new JsonObject { ["show"] = _desktopTitleVisible },
        SmartShareMethods.DesktopSetTitleState => SetDesktopTitleVisible(parameters),
        SmartShareMethods.DesktopGetCloseWindowForConnecting => new JsonObject { ["closeWindow"] = true },
        SmartShareMethods.DesktopGetPeerDeviceModel => new JsonObject { ["model"] = "Xiaomi 15" },
        SmartShareMethods.DesktopCheckShortcut => new JsonObject { ["available"] = true },
        SmartShareMethods.DesktopGetShortcutKey => new JsonObject
        {
            ["state"] = parameters?["state"]?.DeepClone() ?? 1,
            ["firstKey"] = "Alt",
            ["secondKey"] = "B",
        },
        SmartShareMethods.PadCoopGetAudioSource => new JsonObject { ["usePcAudio"] = _padUsesPcAudio },
        SmartShareMethods.PadCoopSetAudioSource => SetPadUsesPcAudio(parameters),
        SmartShareMethods.PadCoopGetDockerStatus => new JsonObject { ["dockerStatus"] = (int)PadCoopDockPosition },
        SmartShareMethods.PadCoopSetDockerStatus => SetPadDockPosition(parameters),
        SmartShareMethods.PadCoopGetPadResolution => new JsonObject { ["followPc"] = _padFollowPc },
        SmartShareMethods.PadCoopSetPadResolution => SetPadFollowPc(parameters),
        SmartShareMethods.PadDragDropIsUsingV10 or SmartShareMethods.PadDragDropIsUsingV20
            => new JsonObject { ["using"] = false },
        SmartShareMethods.EarphoneGetTwsSwitch => new JsonObject { ["on"] = true },
        SmartShareMethods.EarphoneGetCurAnim => new JsonObject { ["anim"] = "idle" },
        SmartShareMethods.EarphoneIsShowTip2TwsOn => new JsonObject { ["on"] = true },
        SmartShareMethods.EarphoneGetSupport => new JsonObject
        {
            ["podType"] = 1,
            ["pairedFlow"] = true,
            ["unpairedFlow"] = true,
            ["showBattery"] = true,
            ["enableAnti"] = true,
            ["enableTransparent"] = true,
            ["wearType"] = 0,
        },
        SmartShareMethods.HandoffIsWpsProcessing => new JsonObject { ["processing"] = false },
        SmartShareMethods.HandoffIsAppMirrorExist => new JsonObject { ["accept"] = true, ["exist"] = true },
        SmartShareMethods.NfcGetTouchMonitorEnabled => new JsonObject { ["enabled"] = true },
        SmartShareMethods.FeatureSettingsGetGlobal => new JsonObject { ["globalEnabled"] = true },
        SmartShareMethods.FeatureSettingsGetSetting => new JsonObject
        {
            ["key"] = parameters?["key"]?.DeepClone() ?? "mock",
            ["value"] = true,
        },
        SmartShareMethods.FeatureSettingsGetEarphoneQuickConnectEntryVisibility
            => new JsonObject { ["visible"] = true },
        SmartShareMethods.MiAccountGetLoginStatus => new JsonObject { ["loggedIn"] = true },
        SmartShareMethods.HwRadioGetState => new JsonObject { ["state"] = true },
        SmartShareMethods.CallbackList => new JsonObject { ["clients"] = new JsonArray() },
        SmartShareMethods.NetCollabGetPendingConnect => new JsonObject { ["pending"] = false },
        SmartShareMethods.ShareSearchGetShortcutKey => new JsonObject
        {
            ["firstKey"] = "Alt",
            ["secondKey"] = "S",
        },
        SmartShareMethods.ShareSearchCheckShortcut => new JsonObject { ["available"] = true },
        _ => new JsonObject { ["ok"] = true },
    };

    /// <summary>Mock 的扩展屏控制栏位置。</summary>
    public PadDockPosition PadCoopDockPosition { get; private set; } = PadDockPosition.Left;

    private bool _desktopTitleVisible = true;
    private bool _padUsesPcAudio = true;
    private bool _padFollowPc;

    private JsonNode SetDesktopTitleVisible(JsonNode? parameters)
    {
        if (parameters is JsonObject payload
            && payload["show"] is JsonValue value
            && value.TryGetValue<bool>(out var show))
        {
            _desktopTitleVisible = show;
        }

        return new JsonObject { ["ok"] = true };
    }

    private JsonNode SetPadUsesPcAudio(JsonNode? parameters)
    {
        if (parameters is JsonObject payload
            && payload["usePcAudio"] is JsonValue value
            && value.TryGetValue<bool>(out var usePcAudio))
        {
            _padUsesPcAudio = usePcAudio;
        }

        return new JsonObject { ["ok"] = true };
    }

    private JsonNode SetPadDockPosition(JsonNode? parameters)
    {
        if (parameters is JsonObject payload
            && payload["dockerStatus"] is JsonValue value
            && value.TryGetValue<int>(out var dockerStatus)
            && Enum.IsDefined(typeof(PadDockPosition), dockerStatus))
        {
            PadCoopDockPosition = (PadDockPosition)dockerStatus;
        }

        return new JsonObject { ["ok"] = true };
    }

    private JsonNode SetPadFollowPc(JsonNode? parameters)
    {
        if (parameters is JsonObject payload
            && payload["followPc"] is JsonValue value
            && value.TryGetValue<bool>(out var followPc))
        {
            _padFollowPc = followPc;
        }

        return new JsonObject { ["ok"] = true };
    }

    /// <summary>Mock 的扩展屏位置（对齐 <c>PadExtendPosition</c>：0 上 / 1 下 / 3 左 / 6 右）。</summary>
    public int PadShareMonitorPosition { get; set; } = 1;

    private bool _padShareRunning;
    private bool _clipboardSyncOn = true;

    private JsonNode SetPadShareRunning(bool running)
    {
        _padShareRunning = running;
        return new JsonObject { ["ok"] = true };
    }

    private JsonNode SetPadShareMonitorPosition(JsonNode? parameters)
    {
        if (parameters is JsonObject payload
            && payload["position"] is JsonValue value
            && value.TryGetValue<int>(out var position))
        {
            PadShareMonitorPosition = position;
        }

        return new JsonObject { ["ok"] = true };
    }

    private JsonNode SetClipboardSyncSwitch(JsonNode? parameters)
    {
        if (parameters is JsonObject payload
            && payload["enabled"] is JsonValue value
            && value.TryGetValue<bool>(out var enabled))
        {
            _clipboardSyncOn = enabled;
        }

        return new JsonObject { ["ok"] = true };
    }

    private static string BuildError(JsonNode? id, int code, string message)
        => new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
        }.ToJsonString();

    public ValueTask DisposeAsync()
    {
        _lifetime.Cancel();
        while (_streams.TryTake(out var stream))
        {
            stream.Dispose();
        }

        _lifetime.Dispose();
        return ValueTask.CompletedTask;
    }
}

/// <summary>Mock 宿主返回错误响应用。</summary>
public sealed class MockRpcError(int code, string message) : Exception(message)
{
    public int Code { get; } = code;
}
