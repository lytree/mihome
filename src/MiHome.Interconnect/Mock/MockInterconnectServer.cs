using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using MiHome.Interconnect.Client;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Rpc;
using MiHome.Interconnect.Transport;

namespace MiHome.Interconnect.Mock;

/// <summary>
/// 内存 Mock 宿主（移植自 packages/interconnect/src/testing/MockInterconnectService.ts）：
/// 两台固定设备、扫码添加的 waiting→scanned→confirming→success 状态流、可模拟的传输进度。
/// 通过 <see cref="InMemoryTransport"/> 暴露一个 <see cref="InterconnectClient"/> 可直接连接的连接器。
/// </summary>
public sealed class MockInterconnectServer : IAsyncDisposable
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly InMemoryTransport _transport = InMemoryTransport.Create();
    private readonly List<InterconnectDevice> _devices = [];
    private readonly List<FileTransferItem> _transfers = [];
    private readonly Dictionary<string, CancellationTokenSource> _qrSessions = new(StringComparer.Ordinal);
    private readonly JsonRpcServerHost _host;
    private readonly object _gate = new();

    private int _transferSequence;

    public MockInterconnectServer()
    {
        _devices.AddRange(CreateDefaultDevices());
        _host = new JsonRpcServerHost(new JsonRpcServerOptions(), _transport.Server);
        RegisterHandlers();
    }

    /// <summary>供 <see cref="InterconnectClient"/> 使用的连接器（进程内传输）。</summary>
    public IRpcConnector Connector => _transport.Client;

    public bool IsRunning => _host.IsListening;

    /// <summary>事件推送代理（与客户端 EventReceived 语义一致）。</summary>
    public event Action<string, JsonNode?>? EventEmitted;

    public IReadOnlyList<InterconnectDevice> Devices
    {
        get
        {
            lock (_gate)
            {
                return _devices.ToArray();
            }
        }
    }

    public Task StartAsync(CancellationToken cancellationToken = default) => _host.StartAsync(cancellationToken);

    /// <summary>创建一个连到本 Mock 的客户端（关闭自动重连，避免 Mock 停止后空转）。</summary>
    public InterconnectClient CreateClient()
        => new(new InterconnectClientOptions { Connector = _transport.Client, AutoReconnect = false });

    /// <summary>手动推送一个事件（用于测试 / 演示）。</summary>
    public Task EmitAsync(string topic, JsonNode? payload = null) => _host.EmitAsync(topic, payload);

    /// <summary>
    /// 模拟一次 0→100% 的传输进度（10 步，每步 400ms）。事件字段对齐原生 1.2.0.34 实测形状
    /// （<c>fileCount/fileName/fileType/thumbnailData</c>），并同步维护 <c>getFileTransferStatus</c> 的状态表。
    /// </summary>
    public async Task SimulateTransferAsync(
        string operationId,
        string deviceId,
        string? fileName = null,
        int fileCount = 1,
        CancellationToken cancellationToken = default)
    {
        const long totalSize = 20 * 1024 * 1024;
        var normalizedDevice = DeviceIdCodec.Normalize(deviceId) ?? deviceId;
        var fileType = FileTypeOf(fileName);

        for (var step = 0; step <= 10; step++)
        {
            var status = step == 10 ? "completed" : "running";
            var currentSize = totalSize * step / 10;

            UpsertTransfer(new FileTransferItem
            {
                OperationId = operationId,
                DeviceId = normalizedDevice,
                Direction = "send",
                Status = status,
                Progress = step / 10.0,
                CurrentSize = currentSize,
                TotalSize = totalSize,
                FileCount = fileCount,
                FileType = fileType,
            });

            await _host.EmitAsync(
                InterconnectEvents.TransferProgress,
                ToNode(new TransferProgress
                {
                    OperationId = operationId,
                    DeviceId = normalizedDevice,
                    Direction = "send",
                    Status = status,
                    CurrentSize = currentSize,
                    TotalSize = totalSize,
                    Progress = step / 10.0,
                    FileCount = fileCount,
                    FileName = fileName,
                    FileType = fileType,
                    ThumbnailData = string.Empty,
                }),
                null,
                cancellationToken).ConfigureAwait(false);

            if (step < 10)
            {
                await Task.Delay(400, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static Task<JsonNode?> Reply(JsonNode? node) => Task.FromResult(node);

    private static JsonObject Accepted(string? operationId)
        => new() { ["accepted"] = true, ["operationId"] = operationId };

    private void RegisterHandlers()
    {
        var h = _host;

        h.Handle(InterconnectMethods.Hello, (_, _) =>
            Reply(new JsonObject { ["accepted"] = true, ["serverName"] = "mock-host" }));

        h.Handle(InterconnectMethods.Ping, (_, _) =>
            Reply(new JsonObject { ["accepted"] = true }));

        h.Handle(InterconnectMethods.GetPlatformStatus, (_, _) =>
            Reply(ToNode(new PlatformStatus
            {
                Platform = "win",
                NativeHostAvailable = false,
                Availability = "degraded",
                ProtocolVersion = InterconnectProtocol.Version,
                HostVersion = "0.0.0-mock",
                SupportedMethods = AllMethods,
                Reason = "mock service",
            })));

        h.Handle(InterconnectMethods.GetAccountStatus, (_, _) =>
            Reply(ToNode(new AccountStatus
            {
                LoggedIn = true,
                UserId = "mock-user",
                DisplayName = "Mock Xiaomi Account",
                TokenAvailable = true,
                Source = "native-host",
            })));

        h.Handle(InterconnectMethods.SyncAccount, (_, _) =>
            Reply(new JsonObject { ["accepted"] = true }));

        h.Handle(InterconnectMethods.Login, (_, _) =>
            Reply(new JsonObject { ["accepted"] = false, ["reason"] = "mock service" }));

        h.Handle(InterconnectMethods.Logout, (_, _) =>
            Reply(new JsonObject { ["accepted"] = true }));

        h.Handle(InterconnectMethods.AcceptPrivacyConsent, (_, _) =>
            Reply(Accepted("mock-accept-privacy-consent")));

        h.Handle(InterconnectMethods.WithdrawPrivacyConsent, (_, _) =>
            Reply(Accepted("mock-withdraw-privacy-consent")));

        h.Handle(InterconnectMethods.ListDevices, (_, _) =>
            Reply(new JsonObject { ["devices"] = ToNode(Devices) }));

        h.Handle(InterconnectMethods.SwitchDevice, (parameters, _) => SwitchDeviceAsync(parameters));
        h.Handle(InterconnectMethods.RemoveDevice, (parameters, _) => RemoveDeviceAsync(parameters));
        h.Handle(InterconnectMethods.RequestAddDeviceQr, (parameters, _) => RequestAddDeviceQrAsync(parameters));
        h.Handle(InterconnectMethods.CancelAddDeviceQr, (parameters, _) => CancelAddDeviceQrAsync(parameters));

        h.Handle(InterconnectMethods.RefreshFileTransferDiscovery, (_, _) =>
            Reply(new JsonObject { ["accepted"] = true }));

        h.Handle(InterconnectMethods.OpenFileTransfer, (_, _) =>
            Reply(Accepted("mock-file-transfer")));

        h.Handle(InterconnectMethods.SendFileTransfer, (parameters, _) => SendFileTransferAsync(parameters));

        h.Handle(InterconnectMethods.SendFileListConfirmed, (_, _) =>
            Reply(Accepted("mock-send-file-list-confirmed")));

        h.Handle(InterconnectMethods.CancelFileTransfer, (parameters, _) => CancelFileTransferAsync(parameters));

        h.Handle(InterconnectMethods.GetFileTransferStatus, (_, _) => Reply(TransferStatusNode()));

        h.Handle(InterconnectMethods.RespondToTransfer, (parameters, _) => RespondToTransferAsync(parameters));

        h.Handle(InterconnectMethods.RespondToHotspotConfirm, (parameters, _) =>
            Reply(Accepted(Str(parameters?["operationId"]))));

        h.Handle(InterconnectMethods.CancelReceiveTransfer, (parameters, _) => CancelReceiveTransferAsync(parameters));

        h.Handle(InterconnectMethods.OpenSharedDesktop, (_, _) =>
            Reply(Accepted("mock-shared-desktop")));

        h.Handle(InterconnectMethods.ActivateSharedDesktop, (_, _) =>
            Reply(Accepted("mock-activate-shared-desktop")));

        h.Handle(InterconnectMethods.DisconnectSharedDesktop, (_, _) =>
            Reply(Accepted("mock-disconnect-shared-desktop")));

        h.Handle(InterconnectMethods.GetSharedDesktopStatus, (_, _) =>
            Reply(ToNode(new SharedDesktopStatus { Status = "closed" })));

        h.Handle(InterconnectMethods.GetSharedDesktopFocus, (_, _) =>
            Reply(ToNode(new SharedDesktopFocus { Focused = false })));

        h.Handle(InterconnectMethods.SendNavigationCommand, (_, _) =>
            Reply(new JsonObject { ["accepted"] = true }));

        h.Handle(InterconnectMethods.UpdateScreenExtensionSidebarPosition, (parameters, _) =>
            Reply(ToNode(new SidebarPositionResult
            {
                Position = Str(parameters?["position"]),
                Persisted = true,
                AppliedToActiveSession = false,
            })));

        h.Handle(InterconnectMethods.GetRecentApps, (_, _) =>
            Reply(new JsonObject { ["apps"] = ToNode(MockRecentApps) }));

        h.Handle(InterconnectMethods.CheckAppIsValid, (_, _) =>
            Reply(new JsonObject { ["valid"] = true }));

        h.Handle(InterconnectMethods.OpenRecentApp, (_, _) =>
            Reply(new JsonObject { ["accepted"] = false, ["reason"] = "mock service" }));

        h.Handle(InterconnectMethods.DisconnectRecentApp, (_, _) =>
            Reply(new JsonObject { ["accepted"] = false, ["reason"] = "mock service" }));

        h.Handle(InterconnectMethods.GetFeatureSettings, (_, _) =>
            Reply(new JsonObject { ["settings"] = ToNode(MockFeatureSettings) }));

        h.Handle(InterconnectMethods.SetFeatureSetting, (_, _) =>
            Reply(new JsonObject { ["accepted"] = true }));

        h.Handle(InterconnectMethods.GetNetworkStatus, (_, _) =>
            Reply(ToNode(new NetworkStatus
            {
                Connected = true,
                NetworkType = "wifi",
                HotspotActive = false,
                LanAvailable = true,
                Ssid = "mock-lan",
            })));

        h.Handle(InterconnectMethods.GetPrivateNetworkStatus, (_, _) =>
            Reply(ToNode(new PrivateNetworkStatus { Type = "a", IsPrivateNetworkAorB = true })));

        h.Handle(InterconnectMethods.GetHotspotAutoConnectEligibility, (_, _) =>
            Reply(ToNode(new HotspotEligibility { AutoShareEnabled = false, PhoneOnCellular = true })));

        h.Handle(InterconnectMethods.RequestHotspot, (_, _) =>
            Reply(new JsonObject { ["accepted"] = false, ["reason"] = "mock service" }));

        h.Handle(InterconnectMethods.DisconnectHotspot, (_, _) =>
            Reply(Accepted("mock-disconnect-hotspot")));

        h.Handle(InterconnectMethods.EnableHotspotAutoConnect, (_, _) =>
            Reply(Accepted("mock-enable-hotspot-auto-connect")));

        h.Handle(InterconnectMethods.CheckEnv, (_, _) =>
            Reply(ToNode(new EnvironmentCheckResult
            {
                WifiEnabled = true,
                BluetoothEnabled = true,
                AccountLoggedIn = true,
                InterconnectEnabled = true,
                AllReady = true,
                FixedItems = [],
            })));

        h.Handle(InterconnectMethods.RequestLocationPermission, (_, _) =>
            Reply(ToNode(new LocationPermissionResult
            {
                Accepted = true,
                Authorization = "granted",
                CanRequest = false,
                RequestSubmitted = false,
            })));

        h.Handle(InterconnectMethods.GetLocationAuthorizationStatus, (_, _) =>
            Reply(ToNode(new LocationAuthorizationStatus { Authorization = "granted", CanRequest = false })));

        h.Handle(InterconnectMethods.OpenNativePanel, (parameters, _) =>
            Reply(Accepted($"mock-native-panel-{Str(parameters?["panel"]) ?? "unknown"}")));

        h.Handle(InterconnectMethods.CheckUpdate, (_, _) =>
            Reply(new JsonObject { ["taskId"] = "mock-update", ["accepted"] = false }));

        h.Handle(InterconnectMethods.SubmitFeedback, (_, _) =>
            Reply(new JsonObject { ["taskId"] = "mock-feedback", ["accepted"] = false }));

        h.Handle(InterconnectMethods.RingDevice, (_, _) => Reply(Accepted("mock-ring")));
        h.Handle(InterconnectMethods.StopRing, (_, _) => Reply(Accepted("mock-stop-ring")));

        h.Handle(InterconnectMethods.GetRemoteScreenAccessStatus, (_, _) =>
            Reply(new JsonObject { ["granted"] = true }));
    }

    private Task<JsonNode?> SwitchDeviceAsync(JsonNode? parameters)
    {
        var deviceId = Str(parameters?["deviceId"]);
        lock (_gate)
        {
            var index = deviceId is null ? -1 : _devices.FindIndex(d => d.Id == deviceId);
            if (index < 0)
            {
                return Reply(new JsonObject { ["accepted"] = false, ["reason"] = "mock service" });
            }

            for (var i = 0; i < _devices.Count; i++)
            {
                _devices[i] = _devices[i] with { Selected = i == index };
            }
        }

        _ = _host.EmitAsync(InterconnectEvents.DeviceListChanged, new JsonObject { ["devices"] = ToNode(Devices) });
        return Reply(Accepted($"mock-switch-{deviceId}"));
    }

    private Task<JsonNode?> RemoveDeviceAsync(JsonNode? parameters)
    {
        var deviceId = Str(parameters?["deviceId"]);
        lock (_gate)
        {
            _devices.RemoveAll(d => d.Id == deviceId);
        }

        _ = _host.EmitAsync(InterconnectEvents.DeviceListChanged, new JsonObject { ["devices"] = ToNode(Devices) });
        return Reply(Accepted($"mock-remove-{deviceId}"));
    }

    private Task<JsonNode?> RequestAddDeviceQrAsync(JsonNode? parameters)
    {
        var ttlMs = parameters?["ttlMs"]?.GetValue<long>() ?? 120_000;
        var sessionId = $"mock-add-device-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
        var expiresAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + ttlMs;

        var session = new AddDeviceQrSession
        {
            SessionId = sessionId,
            ExpiresAt = expiresAt,
            RefreshAfterMs = (int)Math.Clamp(ttlMs - 30_000, 5_000, 90_000),
            Qr = new AddDeviceQr
            {
                Kind = "text",
                Value = $"mi-connect://add-device?payload=mock-{Uri.EscapeDataString(sessionId)}",
            },
        };

        var cts = new CancellationTokenSource();
        lock (_gate)
        {
            _qrSessions[sessionId] = cts;
        }

        _ = RunQrSequenceAsync(sessionId, expiresAt, cts.Token);
        return Reply(ToNode(session));
    }

    private async Task RunQrSequenceAsync(string sessionId, long expiresAt, CancellationToken cancellationToken)
    {
        try
        {
            await EmitQrAsync(new AddDeviceQrStatusEvent { SessionId = sessionId, Status = "waiting", ExpiresAt = expiresAt })
                .ConfigureAwait(false);

            await Task.Delay(900, cancellationToken).ConfigureAwait(false);
            await EmitQrAsync(new AddDeviceQrStatusEvent
            {
                SessionId = sessionId,
                Status = "scanned",
                ScannedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            }).ConfigureAwait(false);

            await Task.Delay(700, cancellationToken).ConfigureAwait(false);
            await EmitQrAsync(new AddDeviceQrStatusEvent { SessionId = sessionId, Status = "confirming" })
                .ConfigureAwait(false);

            await Task.Delay(900, cancellationToken).ConfigureAwait(false);

            var device = CreateQrDevice();
            lock (_gate)
            {
                _devices.RemoveAll(d => d.Id == device.Id);
                _devices.Insert(0, device);
                _qrSessions.Remove(sessionId, out var cts);
                cts?.Dispose();
            }

            await EmitQrAsync(new AddDeviceQrStatusEvent { SessionId = sessionId, Status = "success", Device = device })
                .ConfigureAwait(false);

            await _host.EmitAsync(
                InterconnectEvents.DeviceListChanged,
                new JsonObject { ["devices"] = ToNode(Devices) }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // 会话被取消
        }
    }

    private Task<JsonNode?> CancelAddDeviceQrAsync(JsonNode? parameters)
    {
        var sessionId = Str(parameters?["sessionId"]);
        if (sessionId is null)
        {
            return Reply(Accepted(null));
        }

        CancellationTokenSource? cts;
        lock (_gate)
        {
            _qrSessions.Remove(sessionId, out cts);
        }

        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }

        _ = EmitQrAsync(new AddDeviceQrStatusEvent { SessionId = sessionId, Status = "cancelled" });
        return Reply(Accepted(sessionId));
    }

    /// <summary>
    /// 发送文件的 Mock 行为对齐原生实测：deviceId 按十六进制解析（失败 → Invalid deviceId format）、
    /// 空文件列表 → No valid file paths provided、设备不在列表 → accepted:false + operationId
    /// 并额外推一条 failed 进度；成功时回 accepted:true + operationId。
    /// </summary>
    private Task<JsonNode?> SendFileTransferAsync(JsonNode? parameters)
    {
        var rawDeviceId = Str(parameters?["deviceId"]);
        var deviceId = DeviceIdCodec.Normalize(rawDeviceId);
        if (deviceId is null)
        {
            return Reply(new JsonObject
            {
                ["accepted"] = false,
                ["reason"] = "Invalid deviceId format: invalid stoul argument",
            });
        }

        var paths = (parameters?["filePaths"] as JsonArray)?
            .Select(node => node?.ToString())
            .Where(path => !string.IsNullOrEmpty(path))
            .Select(path => path!)
            .ToArray() ?? [];

        if (paths.Length == 0)
        {
            return Reply(new JsonObject { ["accepted"] = false, ["reason"] = "No valid file paths provided" });
        }

        var operationId = $"mock-send-file-transfer-{Interlocked.Increment(ref _transferSequence)}";
        var fileName = Path.GetFileName(paths[0]);

        bool known;
        lock (_gate)
        {
            known = _devices.Any(device => DeviceIdCodec.AreEquivalent(device.Id, deviceId));
        }

        if (!known)
        {
            EmitFailedProgress(operationId, deviceId, fileName, paths.Length, "Device not found");
            return Reply(new JsonObject
            {
                ["accepted"] = false,
                ["operationId"] = operationId,
                ["reason"] = "Device not found or unavailable",
            });
        }

        _ = SimulateTransferAsync(operationId, deviceId, fileName, paths.Length);
        return Reply(Accepted(operationId));
    }

    /// <summary>真实形状：<c>{"count":N,"transfers":[...]}</c>（含已完成/失败条目，原生不会自动清空）。</summary>
    private JsonNode TransferStatusNode()
    {
        lock (_gate)
        {
            var transfers = _transfers.ToArray();
            return new JsonObject
            {
                ["count"] = transfers.Length,
                ["transfers"] = new JsonArray(transfers.Select(item => (JsonNode?)ToNode(item)).ToArray()),
            };
        }
    }

    private Task<JsonNode?> RespondToTransferAsync(JsonNode? parameters)
    {
        var operationId = Str(parameters?["operationId"]);
        var acceptNode = parameters?["accept"];

        // 原生只认 accept：传 accepted 会直接报缺参数
        if (operationId is null || acceptNode is null)
        {
            return Reply(new JsonObject
            {
                ["accepted"] = false,
                ["reason"] = "Missing required params: operationId or accept",
            });
        }

        var accepted = string.Equals(acceptNode.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        var existing = FindTransfer(operationId);
        if (existing is null)
        {
            return Reply(new JsonObject
            {
                ["accepted"] = false,
                ["reason"] = $"operationId not found: {operationId}",
            });
        }

        UpsertTransfer(existing with
        {
            Status = accepted ? "completed" : "rejected",
            Progress = accepted ? 1.0 : existing.Progress,
            CurrentSize = accepted ? existing.TotalSize : existing.CurrentSize,
        });

        return Reply(Accepted(operationId));
    }

    private Task<JsonNode?> CancelReceiveTransferAsync(JsonNode? parameters)
    {
        var operationId = Str(parameters?["operationId"]);
        var existing = operationId is null ? null : FindTransfer(operationId);
        if (existing is null)
        {
            return Reply(new JsonObject
            {
                ["accepted"] = false,
                ["reason"] = $"operationId not found: {operationId}",
            });
        }

        UpsertTransfer(existing with { Status = "cancelled" });
        return Reply(Accepted(operationId));
    }

    private Task<JsonNode?> CancelFileTransferAsync(JsonNode? parameters)
    {
        var operationId = Str(parameters?["operationId"]);
        lock (_gate)
        {
            for (var i = 0; i < _transfers.Count; i++)
            {
                var item = _transfers[i];
                if (operationId is null ? item.IsActive : item.OperationId == operationId)
                {
                    _transfers[i] = item with { Status = "cancelled" };
                }
            }
        }

        return Reply(new JsonObject { ["accepted"] = true, ["reason"] = "All transfers cancelled" });
    }

    private void EmitFailedProgress(string operationId, string deviceId, string? fileName, int fileCount, string reason)
    {
        UpsertTransfer(new FileTransferItem
        {
            OperationId = operationId,
            DeviceId = deviceId,
            Direction = "send",
            Status = "failed",
            Progress = 0,
            CurrentSize = 0,
            TotalSize = 0,
            FileCount = fileCount,
            FileType = FileTypeOf(fileName),
            Message = reason,
        });

        var payload = ToNode(new TransferProgress
        {
            OperationId = operationId,
            DeviceId = deviceId,
            Direction = "send",
            Status = "failed",
            Progress = 0,
            CurrentSize = 0,
            TotalSize = 0,
            FileCount = fileCount,
            FileName = fileName,
            FileType = FileTypeOf(fileName),
            ThumbnailData = string.Empty,
            Error = reason,
            Message = reason,
        });

        _ = _host.EmitAsync(InterconnectEvents.TransferProgress, payload);
    }

    private void UpsertTransfer(FileTransferItem item)
    {
        lock (_gate)
        {
            var index = _transfers.FindIndex(t => t.OperationId == item.OperationId);
            if (index >= 0)
            {
                _transfers[index] = item;
            }
            else
            {
                _transfers.Insert(0, item);
            }
        }
    }

    private FileTransferItem? FindTransfer(string operationId)
    {
        lock (_gate)
        {
            return _transfers.FirstOrDefault(t => t.OperationId == operationId);
        }
    }

    /// <summary>
    /// 原生按扩展名推断 fileType：已知扩展名取扩展名本身，其余（含 .bin / 目录）一律 <c>file</c>
    /// （实测 probe-single.bin → file、bad|name.txt → txt、目录 → file）。
    /// </summary>
    private static string FileTypeOf(string? fileName)
    {
        var extension = Path.GetExtension(fileName)?.TrimStart('.').ToLowerInvariant();
        return string.IsNullOrEmpty(extension) || !KnownFileTypes.Contains(extension) ? "file" : extension;
    }

    private static readonly HashSet<string> KnownFileTypes = new(StringComparer.Ordinal)
    {
        "txt", "md", "csv", "json", "xml", "html", "pdf",
        "doc", "docx", "xls", "xlsx", "ppt", "pptx",
        "jpg", "jpeg", "png", "gif", "webp", "heic", "bmp",
        "mp4", "mov", "mkv", "avi", "mp3", "wav", "flac",
        "zip", "rar", "7z", "tar", "apk",
    };

    private async Task EmitQrAsync(AddDeviceQrStatusEvent payload)
    {
        var node = ToNode(payload);
        await _host.EmitAsync(InterconnectEvents.AddDeviceQrStatusChanged, node).ConfigureAwait(false);
        EventEmitted?.Invoke(InterconnectEvents.AddDeviceQrStatusChanged, node);
    }

    private static JsonNode? ToNode<T>(T value) => JsonSerializer.SerializeToNode(value, SerializerOptions);

    private static string? Str(JsonNode? node)
    {
        var value = node?.ToString();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static readonly IReadOnlyList<RecentApp> MockRecentApps =
    [
        new RecentApp { Id = "mock-gallery", Name = "相册", PackageName = "com.miui.gallery" },
        new RecentApp { Id = "mock-notes", Name = "笔记", PackageName = "com.miui.notes" },
    ];

    private static readonly FeatureSettings MockFeatureSettings = new()
    {
        FileTransferEnabled = true,
        SharedDesktopEnabled = true,
        ScreenMirroringAudioEnabled = true,
        CrossDeviceClipboardEnabled = true,
        NetworkCollaborationEnabled = true,
        KeyboardMouseShareEnabled = true,
        ServiceName = "小米互联服务",
        ServiceDescription = "本服务为您提供在不同设备之间进行文件互传、数据流转和桌面共享等跨端协同和控制功能。",
        IconUrl = "https://cdn.cnbj1.fds.api.mi-img.com/mi-connect/mi-connect-icon.png",
        UserAgreementUrl = "https://terms.miui.com/doc/eula/zh_CN.html",
        PrivacyPolicyUrl = "https://privacy.mi.com/Hyperconnect/zh_CN/",
    };

    private static readonly string[] AllMethods = typeof(InterconnectMethods)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.IsLiteral && f.FieldType == typeof(string))
        .Select(f => (string)f.GetRawConstantValue()!)
        .ToArray();

    private static InterconnectDevice[] CreateDefaultDevices() =>
    [
        new InterconnectDevice
        {
            Id = "mock-xiaomi-15",
            Name = "Xiaomi 15",
            Type = "phone",
            Online = true,
            Selected = true,
            SameAccount = true,
            History = true,
            ModelCode = "dada",
            ModelName = "Xiaomi 15",
            MarketName = "Xiaomi 15",
            Capabilities = new DeviceCapabilities
            {
                FileTransfer = true,
                SharedDesktop = true,
                ScreenMirroring = true,
                NetworkCollaboration = true,
                KeyboardMouseShare = true,
                Hotspot = true,
                Clipboard = true,
                RecentApps = true,
                DistributedCamera = true,
            },
        },
        new InterconnectDevice
        {
            Id = "mock-pad-7",
            Name = "Xiaomi Pad 7",
            Type = "pad",
            Online = false,
            Selected = false,
            SameAccount = true,
            History = true,
            ModelCode = "uke",
            ModelName = "Xiaomi Pad 7",
            MarketName = "Xiaomi Pad 7",
            Capabilities = new DeviceCapabilities
            {
                FileTransfer = true,
                ScreenMirroring = true,
                KeyboardMouseShare = true,
                Clipboard = true,
                DistributedCamera = true,
                PadExtension = true,
            },
        },
    ];

    private static InterconnectDevice CreateQrDevice() => new()
    {
        Id = "mock-qr-phone",
        Name = "扫码添加的 Xiaomi 手机",
        Type = "phone",
        Online = true,
        Selected = false,
        SameAccount = true,
        History = true,
        ModelCode = "mock-device",
        ModelName = "Xiaomi QR Mock",
        MarketName = "Xiaomi QR Mock",
        Capabilities = new DeviceCapabilities
        {
            FileTransfer = true,
            SharedDesktop = true,
            ScreenMirroring = true,
            NetworkCollaboration = true,
            KeyboardMouseShare = true,
            Hotspot = true,
            Clipboard = true,
            RecentApps = true,
            DistributedCamera = true,
        },
    };

    public async ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            foreach (var cts in _qrSessions.Values)
            {
                cts.Cancel();
                cts.Dispose();
            }

            _qrSessions.Clear();
        }

        await _host.DisposeAsync().ConfigureAwait(false);
        await _transport.DisposeAsync().ConfigureAwait(false);
    }
}
