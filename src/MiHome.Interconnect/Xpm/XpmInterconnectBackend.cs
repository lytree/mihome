using System.Globalization;
using System.Text.Json.Nodes;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Rpc;

namespace MiHome.Interconnect.Xpm;

/// <summary>互联后端：未连接 / 小米电脑管家（MiSmartShareHost）/ HyperConnect 原生宿主。</summary>
public enum InterconnectBackend
{
    None,
    Xpm,
    HyperConnect,
}

/// <summary>
/// 把 HC 的 JSON-RPC 方法面翻译到小米电脑管家的 SmartShare RPC（XPM 后端）。
/// <para>
/// 只映射 <c>MiSmartShareHost</c> 真实实现的方法（6.0.0.39 逐条实测）；其余一律抛
/// <see cref="InterconnectErrors.MethodNotFound"/>，由 <c>InterconnectClient</c> 的宽容路径
/// 翻译成「后端不支持」，绝不伪造成功。
/// </para>
/// </summary>
public sealed class XpmInterconnectCaller(XpmSmartShareClient client) : IInterconnectCaller
{
    /// <summary>XPM 宿主真实提供的能力所对应的 HC 方法（其余一律不支持）。</summary>
    public static readonly IReadOnlyList<string> SupportedMethods =
    [
        InterconnectMethods.Ping,
        InterconnectMethods.GetPlatformStatus,
        InterconnectMethods.ListDevices,
        InterconnectMethods.GetAccountStatus,
        InterconnectMethods.GetFileTransferStatus,
        InterconnectMethods.SendFileTransfer,
        InterconnectMethods.CancelFileTransfer,
        InterconnectMethods.OpenSharedDesktop,
        InterconnectMethods.GetSharedDesktopStatus,
        InterconnectMethods.GetFeatureSettings,
        InterconnectMethods.SetFeatureSetting,
    ];

    public async Task<JsonNode?> CallAsync(
        string method,
        JsonObject? parameters,
        int? timeoutMs,
        CancellationToken cancellationToken)
    {
        return method switch
        {
            InterconnectMethods.Ping => Ping(parameters),
            InterconnectMethods.GetPlatformStatus => PlatformStatus(),
            InterconnectMethods.ListDevices => await ListDevicesAsync(cancellationToken).ConfigureAwait(false),
            InterconnectMethods.GetAccountStatus => await AccountAsync(cancellationToken).ConfigureAwait(false),
            InterconnectMethods.GetFileTransferStatus => await FileTransferStatusAsync(cancellationToken)
                .ConfigureAwait(false),
            InterconnectMethods.SendFileTransfer => await SendAsync(parameters, cancellationToken)
                .ConfigureAwait(false),
            InterconnectMethods.CancelFileTransfer => await CancelAsync(parameters, cancellationToken)
                .ConfigureAwait(false),
            InterconnectMethods.OpenSharedDesktop => await OpenSharedDesktopAsync(parameters, cancellationToken)
                .ConfigureAwait(false),
            InterconnectMethods.GetSharedDesktopStatus => new JsonObject { ["open"] = false, ["supported"] = true },
            InterconnectMethods.GetFeatureSettings => await FeatureSettingsAsync(cancellationToken)
                .ConfigureAwait(false),
            InterconnectMethods.SetFeatureSetting => await SetFeatureAsync(parameters, cancellationToken)
                .ConfigureAwait(false),
            _ => throw new InterconnectException(
                InterconnectErrors.MethodNotFound,
                $"XPM 后端未提供 {method}"),
        };
    }

    private static JsonObject Ping(JsonObject? parameters)
        => new()
        {
            ["clientTs"] = parameters?["clientTs"]?.DeepClone(),
            ["ts"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            ["backend"] = "xpm",
        };

    /// <summary>
    /// 平台状态：自报 <see cref="SupportedMethods"/>，让 <c>InterconnectClient</c> 把其余方法
    /// 直接判定为「后端不支持」，不去白发一轮调用。
    /// </summary>
    private static JsonObject PlatformStatus()
    {
        var methods = new JsonArray();
        foreach (var method in SupportedMethods)
        {
            methods.Add(JsonValue.Create(method));
        }

        return new JsonObject
        {
            ["protocolVersion"] = InterconnectProtocol.ProtocolVersion,
            ["hostVersion"] = "xiaomipcmanager/mi-smart-share-host",
            ["supportedMethods"] = methods,
        };
    }

    private async Task<JsonNode?> ListDevicesAsync(CancellationToken cancellationToken)
    {
        var data = await client.InvokeAsync(
            "smartshare.deviceCenter.getDeviceList", null, null, cancellationToken).ConfigureAwait(false);
        return new JsonObject { ["devices"] = MapDevices(data) };
    }

    /// <summary>把 <c>deviceCenter.getDeviceList</c> 的 <c>devices[]</c> 翻译成 HC 的设备形状。</summary>
    public static JsonArray MapDevices(JsonNode? data)
    {
        var devices = new JsonArray();
        if (data?["devices"] is not JsonArray source)
        {
            return devices;
        }

        foreach (var item in source)
        {
            if (item?["deviceId"]?.GetValue<string>() is not { Length: > 0 } id)
            {
                continue;
            }

            var features = item["displayedFeatures"];
            var miDrop = Bool(features?["miDropAvailable"]) || Bool(item["miDropAvailable"]);
            var mirror = Bool(features?["mirror"]);
            var padMirror = Bool(features?["padMirror"]);

            devices.Add(new JsonObject
            {
                ["id"] = id,
                ["name"] = item["name"]?.GetValue<string>() ?? id,
                ["online"] = !Bool(item["offline"]),
                ["sameAccount"] = Bool(item["sameAccount"]),
                ["modelCode"] = item["modelCode"]?.GetValue<string>() ?? string.Empty,
                ["type"] = DeviceTypeText(item["deviceType"]),
                ["selected"] = false,
                ["capabilities"] = new JsonObject
                {
                    ["fileTransfer"] = miDrop,
                    // XPM 没有「妙享桌面」独立能力位，用投屏 / 平板镜像位近似（实测该设备可正常拉起）。
                    ["sharedDesktop"] = mirror || padMirror,
                    ["ring"] = Bool(features?["ringDevice"]),
                    ["hotspot"] = Bool(features?["hotspot"]),
                    ["networkCollaboration"] = Bool(features?["hotspot"]),
                    // 剪贴板在 XPM 侧没有任何可调用方法，不要谎报。
                    ["clipboard"] = false,
                },
            });
        }

        return devices;
    }

    private static string DeviceTypeText(JsonNode? node)
    {
        var value = node is null ? 0 : (int)Math.Round(Double(node) ?? 0);
        return value switch
        {
            1 => "phone",
            2 => "tablet",
            3 => "pc",
            _ => "unknown",
        };
    }

    /// <summary>账号态：<c>getPinnedDevices</c> 的 <c>AccountNotReady</c> 是当前唯一可用的判据。</summary>
    private async Task<JsonNode?> AccountAsync(CancellationToken cancellationToken)
    {
        try
        {
            await client.InvokeAsync(
                "smartshare.devicepin.getPinnedDevices", null, null, cancellationToken).ConfigureAwait(false);
            return new JsonObject
            {
                ["loggedIn"] = true,
                ["source"] = "xpm",
                ["tokenAvailable"] = true,
            };
        }
        catch (InterconnectException ex) when (ex.Code == InterconnectErrors.AccountRequired)
        {
            return new JsonObject
            {
                ["loggedIn"] = false,
                ["source"] = "xpm",
                ["tokenAvailable"] = false,
                ["reason"] = "AccountNotReady",
            };
        }
    }

    private async Task<JsonNode?> FileTransferStatusAsync(CancellationToken cancellationToken)
    {
        var data = await client.InvokeAsync(
            "smartshare.midrop.task.status.get", null, null, cancellationToken).ConfigureAwait(false);
        return MapFileTransferStatus(data);
    }

    /// <summary>把 <c>midrop.task.status.get</c> 的 <c>statuses[]</c> 翻译成 HC 的 <c>transfers[]</c>。</summary>
    public static JsonObject MapFileTransferStatus(JsonNode? data)
    {
        var transfers = new JsonArray();
        if (data?["statuses"] is JsonArray statuses)
        {
            foreach (var item in statuses)
            {
                var task = item?["task"];
                transfers.Add(new JsonObject
                {
                    ["operationId"] = Text(item?["taskId"]),
                    ["taskId"] = Text(item?["taskId"]),
                    ["deviceId"] = UInt32ToHex(item?["deviceId"] ?? task?["deviceId"]),
                    ["direction"] = "send",
                    ["status"] = MapStatus(Text(item?["event"])),
                    ["fileCount"] = task?["fileCount"]?.DeepClone(),
                    ["fileName"] = string.Empty,
                    // 原生 filesTotalSize 实测是未初始化值（140732842542240），不要采信。
                    ["totalSize"] = null,
                });
            }
        }

        return new JsonObject
        {
            ["transfers"] = transfers,
            ["count"] = transfers.Count,
        };
    }

    private async Task<JsonNode?> SendAsync(JsonObject? parameters, CancellationToken cancellationToken)
    {
        var deviceId = Text(parameters?["deviceId"]);
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            throw new InterconnectException(InterconnectErrors.InvalidParams, "sendFileTransfer 需要 deviceId");
        }

        var files = new JsonArray();
        if (parameters?["filePaths"] is JsonArray paths)
        {
            foreach (var path in paths)
            {
                if (path?.GetValue<string>() is { Length: > 0 } value)
                {
                    files.Add(JsonValue.Create(value));
                }
            }
        }

        await client.InvokeAsync(
            "smartshare.midrop.createSendTask",
            new JsonObject
            {
                ["deviceId"] = deviceId,
                ["files"] = files,
                ["selectedParentDir"] = string.Empty,
                ["type"] = 0,
            },
            null,
            cancellationToken).ConfigureAwait(false);

        return Receipt();
    }

    private async Task<JsonNode?> CancelAsync(JsonObject? parameters, CancellationToken cancellationToken)
    {
        var deviceId = Text(parameters?["deviceId"]) ?? string.Empty;
        var taskId = Text(parameters?["taskId"]) ?? Text(parameters?["operationId"]);

        var request = new JsonObject
        {
            ["deviceId"] = deviceId,
            ["allTask"] = string.IsNullOrWhiteSpace(taskId),
        };
        if (int.TryParse(taskId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            request["taskId"] = parsed;
        }

        await client.InvokeAsync("smartshare.midrop.cancelTask", request, null, cancellationToken)
            .ConfigureAwait(false);
        return Receipt();
    }

    private async Task<JsonNode?> OpenSharedDesktopAsync(
        JsonObject? parameters,
        CancellationToken cancellationToken)
    {
        var deviceId = Text(parameters?["deviceId"]);
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            throw new InterconnectException(InterconnectErrors.InvalidParams, "openSharedDesktop 需要 deviceId");
        }

        await client.InvokeAsync(
            "smartshare.desktop.open",
            new JsonObject { ["deviceId"] = deviceId, ["source"] = 0 },
            null,
            cancellationToken).ConfigureAwait(false);
        return Receipt();
    }

    private async Task<JsonNode?> FeatureSettingsAsync(CancellationToken cancellationToken)
    {
        var notification = await client.InvokeAsync(
            "smartshare.appSetting.getShowNotification", null, null, cancellationToken).ConfigureAwait(false);
        var remoteFile = await client.InvokeAsync(
            "smartshare.appSetting.getRemoteFileManagement", null, null, cancellationToken).ConfigureAwait(false);

        return new JsonObject
        {
            ["notificationFlowEnabled"] = Bool(notification?["show"]),
            ["remoteFileManagementEnabled"] = Bool(remoteFile?["enabled"]),
        };
    }

    private async Task<JsonNode?> SetFeatureAsync(JsonObject? parameters, CancellationToken cancellationToken)
    {
        var key = Text(parameters?["key"]);
        var value = Bool(parameters?["value"]);

        switch (key)
        {
            case "notificationFlowEnabled":
                await client.InvokeAsync(
                    "smartshare.appSetting.setShowNotification",
                    new JsonObject { ["show"] = value },
                    null,
                    cancellationToken).ConfigureAwait(false);
                break;
            case "remoteFileManagementEnabled":
                await client.InvokeAsync(
                    "smartshare.appSetting.setRemoteFileManagement",
                    new JsonObject { ["enabled"] = value },
                    null,
                    cancellationToken).ConfigureAwait(false);
                break;
            default:
                throw new InterconnectException(
                    InterconnectErrors.FeatureNotSupported, $"XPM 后端不支持开关 {key}");
        }

        return new JsonObject { ["accepted"] = true, ["key"] = key, ["value"] = value };
    }

    private static JsonObject Receipt()
        => new() { ["accepted"] = true, ["operationId"] = null, ["reason"] = null };

    /// <summary>XPM 的 uint32 设备号 → 8 位大写十六进制（<c>D367017C</c>），与桌面端 id 同形。</summary>
    public static string? UInt32ToHex(JsonNode? node)
    {
        if (node is null)
        {
            return null;
        }

        try
        {
            var value = (uint)node.GetValue<long>();
            return value.ToString("X8", CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or OverflowException)
        {
            return Text(node);
        }
    }

    /// <summary>原生事件名 → HC 传输状态词。</summary>
    public static string MapStatus(string? eventName) => eventName switch
    {
        null or "" => "running",
        "taskSucceeded" => "succeeded",
        "taskFailed" => "failed",
        "taskCanceled" or "taskCancelled" => "canceled",
        "transferArrived" => "waiting",
        _ => eventName,
    };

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
    {
        if (node is not JsonValue value)
        {
            return false;
        }

        return value.TryGetValue<bool>(out var flag) ? flag : false;
    }

    private static double? Double(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return null;
        }

        try
        {
            return value.GetValue<double>();
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}
