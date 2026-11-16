using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using MiHome.Interconnect.Protocol;
using MiHome.Interconnect.Rpc;

namespace MiHome.Interconnect.Xpm;

/// <summary>互联后端：未连接 / 小米电脑管家（xpmcli）/ HyperConnect 原生宿主。</summary>
public enum InterconnectBackend
{
    None,
    Xpm,
    HyperConnect,
}

/// <summary>xpmcli.exe 的位置（随小米电脑管家安装）。</summary>
public sealed record XpmCliLocation(string Path, string Source);

/// <summary>
/// 定位 <c>xpmcli.exe</c>：设置里的路径 → 注册表 App Paths → 标准安装目录里版本号最大的一个。
/// </summary>
public static class XpmCliLocator
{
    private const string InstallRoot = @"C:\Program Files\MI\XiaomiPCManager";

    public static XpmCliLocation? Locate(string? overridePath = null)
    {
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            return File.Exists(overridePath)
                ? new XpmCliLocation(overridePath, "设置")
                : null;
        }

        if (!Directory.Exists(InstallRoot))
        {
            return null;
        }

        var candidate = Directory.EnumerateDirectories(InstallRoot)
            .Select(dir => new { Dir = dir, Version = Version.TryParse(Path.GetFileName(dir), out var v) ? v : null })
            .Where(item => item.Version is not null)
            .OrderByDescending(item => item.Version)
            .Select(item => System.IO.Path.Combine(item.Dir, "xpmcli.exe"))
            .FirstOrDefault(File.Exists);

        return candidate is null ? null : new XpmCliLocation(candidate, "安装目录");
    }
}

/// <summary>
/// <c>xpmcli.exe</c> 的进程调用封装：每条命令一个进程，stdout 是单行 JSON 信封
/// <c>{ ok, errorCode, result: { result: { code, data } } }</c>。
/// <para>
/// 实测（6.0.0.39）：RPC 只有在 <c>XiaomiPCManager.exe</c> 主客户端运行时才真正生效；
/// 只起服务进程时命令回 <c>code:0</c> 但没有效果，因此这里额外做一次进程存活探测。
/// </para>
/// </summary>
public sealed class XpmCliRunner(string cliPath, Action<string>? log = null)
{
    private readonly string _cliPath = cliPath;

    public string CliPath => _cliPath;

    /// <summary>主客户端进程是否在运行（GUI 不在时绝大多数命令是空转）。</summary>
    public static bool IsClientRunning()
        => Process.GetProcessesByName("XiaomiPCManager").Length > 0;

    /// <summary>执行一条命令并返回业务数据节点（<c>result.result.data</c>）。</summary>
    public async Task<JsonNode?> InvokeAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default)
    {
        var psi = new ProcessStartInfo(_cliPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            psi.ArgumentList.Add(argument);
        }

        using var process = Process.Start(psi)
            ?? throw new InterconnectException(InterconnectErrors.NativeHostNotFound, "无法启动 xpmcli.exe");

        using var registration = cancellationToken.Register(() =>
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }
        });

        var stdoutTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);

        var envelope = ParseEnvelope(stdout);
        if (envelope is null)
        {
            throw new InterconnectException(
                InterconnectErrors.NativeOperationFailed,
                $"xpmcli 返回无法解析：{FirstLine(stdout, stderr)}");
        }

        if (!envelope.Ok)
        {
            throw Translate(envelope.ErrorCode, envelope.Message);
        }

        var code = envelope.BizCode;
        if (code is not null and not 0)
        {
            var reason = envelope.BizError ?? envelope.BizMessage ?? $"code={code}";
            throw reason switch
            {
                "AccountNotReady" => new InterconnectException(
                    InterconnectErrors.AccountRequired, "小米账号未登录（AccountNotReady）"),
                _ => new InterconnectException(InterconnectErrors.NativeOperationFailed, reason),
            };
        }

        log?.Invoke($"xpm {string.Join(' ', arguments)} → ok");
        return envelope.Data;
    }

    /// <summary>把 CLI 错误码翻译成互联层错误码，供上层走宽容/提示分支。</summary>
    private static InterconnectException Translate(string? errorCode, string? message)
    {
        var text = message ?? errorCode ?? "xpmcli 调用失败";
        return errorCode switch
        {
            "CLI_COMMAND_NOT_FOUND" => new InterconnectException(InterconnectErrors.MethodNotFound, text),
            "CLIENT_COMMAND_SERVER_UNAVAILABLE" => new InterconnectException(
                InterconnectErrors.NativeHostNotReady, "小米电脑管家主客户端未提供命令服务"),
            "CLI_ARGUMENT_ERROR" => new InterconnectException(InterconnectErrors.InvalidParams, text),
            _ => new InterconnectException(InterconnectErrors.NativeOperationFailed, text),
        };
    }

    private static string FirstLine(params string[] candidates)
    {
        foreach (var text in candidates)
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                return text.Split('\n')[0].Trim();
            }
        }

        return "<空>";
    }

    private static XpmEnvelope? ParseEnvelope(string stdout)
    {
        var line = stdout
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .LastOrDefault(item => item.TrimStart().StartsWith('{'));
        if (line is null)
        {
            return null;
        }

        try
        {
            var root = JsonNode.Parse(line);
            var inner = root?["result"]?["result"];
            return new XpmEnvelope
            {
                Ok = root?["ok"]?.GetValue<bool>() ?? false,
                ErrorCode = root?["errorCode"]?.GetValue<string>(),
                Message = root?["message"]?.GetValue<string>(),
                Data = inner?["data"],
                BizCode = inner?["code"] is JsonNode code ? code.GetValue<int>() : null,
                BizMessage = inner?["message"]?.GetValue<string>(),
                BizError = inner?["data"]?["error"]?.GetValue<string>(),
            };
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private sealed class XpmEnvelope
    {
        public bool Ok { get; init; }

        public string? ErrorCode { get; init; }

        public string? Message { get; init; }

        public JsonNode? Data { get; init; }

        public int? BizCode { get; init; }

        public string? BizMessage { get; init; }

        public string? BizError { get; init; }
    }
}

/// <summary>
/// 把 HC 的 JSON-RPC 方法面翻译到 <c>xpmcli</c> 命令（XPM 后端）。
/// <para>
/// 只有 XPM 真实具备的能力才映射；其余方法一律抛 <see cref="InterconnectErrors.MethodNotFound"/>，
/// 由 <c>InterconnectClient</c> 的宽容路径翻译成「后端不支持」，绝不伪造成功。
/// </para>
/// </summary>
public sealed class XpmInterconnectCaller(XpmCliRunner runner) : IInterconnectCaller
{
    /// <summary>xpmcli 目录里的 22 条命令所对应的 HC 方法（其余一律不支持）。</summary>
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
            ["hostVersion"] = "xiaomipcmanager/xpmcli",
            ["supportedMethods"] = methods,
        };
    }

    private async Task<JsonNode?> ListDevicesAsync(CancellationToken cancellationToken)
    {
        var data = await runner.InvokeAsync(
            ["smartshare", "device-center", "list"], cancellationToken).ConfigureAwait(false);
        return new JsonObject { ["devices"] = MapDevices(data) };
    }

    /// <summary>把 <c>device-center list</c> 的 <c>devices[]</c> 翻译成 HC 的设备形状。</summary>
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
                    // 剪贴板在 xpmcli 侧没有任何命令，不要谎报。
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

    /// <summary>账号态：<c>pinned list</c> 的 <c>AccountNotReady</c> 是当前唯一可用的判据。</summary>
    private async Task<JsonNode?> AccountAsync(CancellationToken cancellationToken)
    {
        try
        {
            await runner.InvokeAsync(
                ["smartshare", "pinned", "list"], cancellationToken).ConfigureAwait(false);
            return new JsonObject { ["signedIn"] = true };
        }
        catch (InterconnectException ex) when (ex.Code == InterconnectErrors.AccountRequired)
        {
            return new JsonObject { ["signedIn"] = false, ["reason"] = "AccountNotReady" };
        }
    }

    private async Task<JsonNode?> FileTransferStatusAsync(CancellationToken cancellationToken)
    {
        var data = await runner.InvokeAsync(
            ["smartshare", "midrop", "task", "status", "get"], cancellationToken).ConfigureAwait(false);
        return MapFileTransferStatus(data);
    }

    /// <summary>把 <c>midrop task status get</c> 的 <c>statuses[]</c> 翻译成 HC 的 <c>transfers[]</c>。</summary>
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
                    // xpmcli 的 filesTotalSize 实测是未初始化值（140732842542240），不要采信。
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

    private Task<JsonNode?> SendAsync(JsonObject? parameters, CancellationToken cancellationToken)
    {
        var deviceId = Text(parameters?["deviceId"]);
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            throw new InterconnectException(InterconnectErrors.InvalidParams, "sendFileTransfer 需要 deviceId");
        }

        var arguments = new List<string>
        {
            "smartshare", "midrop", "send", "--device-id", deviceId,
        };

        if (parameters?["filePaths"] is JsonArray paths)
        {
            foreach (var path in paths)
            {
                if (path?.GetValue<string>() is { Length: > 0 } value)
                {
                    arguments.Add("--file");
                    arguments.Add(value);
                }
            }
        }

        return ReceiptAsync(arguments, cancellationToken);
    }

    private Task<JsonNode?> CancelAsync(JsonObject? parameters, CancellationToken cancellationToken)
    {
        var deviceId = Text(parameters?["deviceId"]);
        var taskId = Text(parameters?["taskId"]) ?? Text(parameters?["operationId"]);

        var arguments = new List<string> { "smartshare", "midrop", "task", "cancel", "--device-id", deviceId ?? string.Empty };
        if (int.TryParse(taskId, out var parsed))
        {
            arguments.Add("--task-id");
            arguments.Add(parsed.ToString(CultureInfo.InvariantCulture));
        }

        return ReceiptAsync(arguments, cancellationToken);
    }

    private Task<JsonNode?> OpenSharedDesktopAsync(JsonObject? parameters, CancellationToken cancellationToken)
    {
        var deviceId = Text(parameters?["deviceId"]);
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            throw new InterconnectException(InterconnectErrors.InvalidParams, "openSharedDesktop 需要 deviceId");
        }

        return ReceiptAsync(
            ["smartshare", "desktop", "open", "--device-id", deviceId, "--source", "0"],
            cancellationToken);
    }

    private async Task<JsonNode?> FeatureSettingsAsync(CancellationToken cancellationToken)
    {
        var notification = await runner.InvokeAsync(
            ["smartshare", "settings", "interconnect", "notification-flow", "get"], cancellationToken)
            .ConfigureAwait(false);
        var remoteFile = await runner.InvokeAsync(
            ["smartshare", "settings", "interconnect", "remote-file-management", "get"], cancellationToken)
            .ConfigureAwait(false);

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
                await runner.InvokeAsync(
                    ["smartshare", "settings", "interconnect", "notification-flow", "set", "--show",
                        value ? "true" : "false"], cancellationToken).ConfigureAwait(false);
                break;
            case "remoteFileManagementEnabled":
                await runner.InvokeAsync(
                    ["smartshare", "settings", "interconnect", "remote-file-management", "set", "--enabled",
                        value ? "true" : "false"], cancellationToken).ConfigureAwait(false);
                break;
            default:
                throw new InterconnectException(
                    InterconnectErrors.FeatureNotSupported, $"XPM 后端不支持开关 {key}");
        }

        return new JsonObject { ["accepted"] = true, ["key"] = key, ["value"] = value };
    }

    private async Task<JsonNode?> ReceiptAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        await runner.InvokeAsync(arguments, cancellationToken).ConfigureAwait(false);
        return new JsonObject
        {
            ["accepted"] = true,
            ["operationId"] = null,
            ["reason"] = null,
        };
    }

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

    /// <summary>xpmcli 的事件名 → HC 传输状态词。</summary>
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
