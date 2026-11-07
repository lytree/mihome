using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using MiHome.Central;
using MiHome.Channels;
using MiHome.Cloud;
using MiHome.Cloud.Models;
using MiHome.Devices;
using MiHome.Diagnostics;
using MiHome.Local;
using MiHome.Scenes;
using MiHome.Json;
using MiHome.Spec;

namespace MiHome.Mcp;

/// <summary>MCP 工具的运行时上下文：复用同一个云客户端与登录状态。</summary>
public sealed class MijiaMcpContext : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly SemaphoreSlim _centralGate = new(1, 1);
    private MijiaApiClient? _api;
    private CentralMqttChannel? _central;
    private string? _centralError;
    private QrLoginSession? _loginSession;
    private Task<MiAuthData>? _loginTask;
    private string _loginStatus = "idle";
    private string _loginMessage = string.Empty;

    public MijiaMcpContext(string authFilePath, string? specCacheDirectory = null)
    {
        AuthFilePath = authFilePath;
        SpecClient = new MiotSpecClient(specCacheDirectory ?? Path.GetDirectoryName(authFilePath));
    }

    public string AuthFilePath { get; }

    public MiotSpecClient SpecClient { get; }

    /// <summary>当前登录状态：<c>idle</c> / <c>pending</c> / <c>success</c> / <c>error</c>。</summary>
    public string LoginStatus => _loginStatus;

    /// <summary>取（或初始化）云客户端；未登录时抛出带提示的异常。</summary>
    public async Task<MijiaApiClient> GetApiAsync(CancellationToken cancellationToken = default)
    {
        if (_api is not null)
        {
            await EnsureAvailableAsync(_api, cancellationToken).ConfigureAwait(false);
            return _api;
        }

        if (!File.Exists(AuthFilePath))
        {
            throw new InvalidOperationException(
                $"认证文件不存在: {AuthFilePath}，请先调用 login 工具完成扫码登录");
        }

        var api = new MijiaApiClient(new MijiaApiOptions { AuthFilePath = AuthFilePath });
        await EnsureAvailableAsync(api, cancellationToken).ConfigureAwait(false);
        _api = api;
        return api;
    }

    private static async Task EnsureAvailableAsync(MijiaApiClient api, CancellationToken cancellationToken)
    {
        if (await api.IsAvailableAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            await api.RefreshTokenAsync(force: true, cancellationToken).ConfigureAwait(false);
        }
        catch (MiLoginException)
        {
            throw new InvalidOperationException("认证已失效且无法自动刷新，请调用 login 工具重新登录");
        }

        if (!await api.IsAvailableAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("认证不可用，请调用 login 工具重新登录");
        }
    }

    /// <summary>发起二维码登录（后台长轮询），返回二维码链接。</summary>
    public async Task<string> BeginLoginAsync(CancellationToken cancellationToken = default)
    {
        if (_loginTask is { IsCompleted: false })
        {
            return $"已有登录正在进行中（{_loginStatus}），请调用 login_status 查询结果";
        }

        if (_api is not null)
        {
            if (await _api.IsAvailableAsync(cancellationToken).ConfigureAwait(false))
            {
                return "凭证仍然有效，无需重新登录";
            }
        }
        else if (File.Exists(AuthFilePath))
        {
            // 先尝试静默续期
            var existing = new MijiaApiClient(new MijiaApiOptions { AuthFilePath = AuthFilePath });
            try
            {
                await existing.RefreshTokenAsync(force: true, cancellationToken).ConfigureAwait(false);
                if (await existing.IsAvailableAsync(cancellationToken).ConfigureAwait(false))
                {
                    _api = existing;
                    return "Token 刷新成功，无需重新登录";
                }
            }
            catch (MiLoginException)
            {
                // 续期失败，继续走扫码
            }
        }

        var api = new MijiaApiClient(new MijiaApiOptions { AuthFilePath = AuthFilePath });
        var session = await api.BeginQrLoginAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("无法获取二维码，请检查网络");

        _loginSession = session;
        _loginStatus = "pending";
        _loginMessage = "等待扫码";
        _api = api;

        _loginTask = Task.Run(async () =>
        {
            try
            {
                var auth = await api.CompleteQrLoginAsync(session, CancellationToken.None).ConfigureAwait(false);
                _loginStatus = "success";
                _loginMessage = "登录成功";
                return auth;
            }
            catch (Exception ex)
            {
                _loginStatus = "error";
                _loginMessage = $"登录失败: {ex.Message}";
                throw;
            }
        });

        // 避免未观察的异常
        _ = _loginTask.ContinueWith(static t => _ = t.Exception, TaskScheduler.Default);

        return $"二维码已生成，请在{session.Timeout.TotalMinutes:F0}分钟内用米家APP扫码完成登录。\n"
            + $"二维码图片链接: {session.QrImageUrl}\n"
            + "扫码后请调用 login_status 查询登录结果。";
    }

    /// <summary>查询登录结果。</summary>
    public string GetLoginStatus()
    {
        if (_loginTask is null)
        {
            return "没有正在进行的登录，请先调用 login";
        }

        return _loginStatus switch
        {
            "pending" => "pending：仍在等待扫码",
            "success" => "success：登录成功，已切换到新凭证",
            _ => "error：" + _loginMessage,
        };
    }

    /// <summary>中枢网关证书目录（可用环境变量 <c>MIHOME_CERT_DIR</c> 覆盖）。</summary>
    public static string CentralCertificateDirectory =>
        Environment.GetEnvironmentVariable("MIHOME_CERT_DIR") is { Length: > 0 } dir
            ? dir
            : MipsCertificateStore.DefaultDirectory;

    /// <summary>上次获取本地通道失败的原因（成功时为 <c>null</c>）。</summary>
    public string? CentralUnavailableReason => _centralError;

    /// <summary>
    /// 取中枢网关本地通道；不可用时返回 <c>null</c>。
    /// </summary>
    /// <param name="retryOnFailure">已判定不可用时是否重新尝试（诊断类工具传 <c>true</c>）。</param>
    /// <remarks>
    /// 失败原因会被记住，避免每次工具调用都白等一次连接超时。
    /// 证书缺失属于「未配置」，不需要真去连网关，因此直接在本地判定。
    /// </remarks>
    public async Task<CentralMqttChannel?> TryGetCentralAsync(
        bool retryOnFailure = false,
        CancellationToken cancellationToken = default)
    {
        if (_central is not null)
        {
            return _central;
        }

        if (_centralError is not null && !retryOnFailure)
        {
            return null;
        }

        await _centralGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_central is not null)
            {
                return _central;
            }

            var uid = new AuthStore(AuthFilePath).Load()?.UserId;
            if (string.IsNullOrWhiteSpace(uid))
            {
                _centralError = "缺少账号 uid，请先调用 login 完成登录";
                return null;
            }

            var store = new MipsCertificateStore(CentralCertificateDirectory, uid);
            if (!store.HasClientCertificate)
            {
                _centralError = $"未申请中枢网关客户端证书（{store.CertFile}），请先运行 mihome central cert";
                return null;
            }

            var channel = new CentralMqttChannel(
                new CentralMipsOptions
                {
                    Uid = uid,
                    AuthFilePath = AuthFilePath,
                    CertDirectory = CentralCertificateDirectory,
                },
                store);

            try
            {
                await channel.RefreshDeviceListAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is MiHomeException or IOException
                                       or System.Net.Sockets.SocketException or OperationCanceledException)
            {
                await channel.DisposeAsync().ConfigureAwait(false);
                _centralError = ex.Message;
                return null;
            }

            _central = channel;
            _centralError = null;
            return channel;
        }
        finally
        {
            _centralGate.Release();
        }
    }

    /// <summary>中枢网关本地通道自检（不做失败缓存，每次都实际探测）。</summary>
    public async Task<CentralDiagnosis> CheckCentralAsync(
        bool probe,
        CancellationToken cancellationToken = default)
    {
        var uid = new AuthStore(AuthFilePath).Load()?.UserId;
        if (string.IsNullOrWhiteSpace(uid))
        {
            return new CentralDiagnosis { Error = "缺少账号 uid，请先调用 login 完成登录" };
        }

        return await CentralDiagnostics.CheckAsync(
                new CentralMipsOptions
                {
                    Uid = uid,
                    AuthFilePath = AuthFilePath,
                    CertDirectory = CentralCertificateDirectory,
                },
                probe,
                cancellationToken)
            .ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (_central is not null)
        {
            try
            {
                _central.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(3));
            }
            catch (Exception ex) when (ex is AggregateException or TimeoutException)
            {
                // 退出阶段忽略
            }
        }

        _centralGate.Dispose();
        _api?.Dispose();
        _gate.Dispose();
    }
}

/// <summary>米家 MCP 工具集：家庭/设备/场景/耗材/统计/音箱与登录。</summary>
public static class MijiaTools
{
    public static IReadOnlyList<McpToolDefinition> Create(MijiaMcpContext context) => new List<McpToolDefinition>
    {
        new("list_homes", "列出米家所有家庭及房间信息。返回每个家庭的名称、ID、地址、房间列表（含房间内设备名称）。",
            Schema(), async (_, ct) =>
            {
                var api = await context.GetApiAsync(ct).ConfigureAwait(false);
                var homes = await api.GetHomesListAsync(ct).ConfigureAwait(false);
                return Serialize(homes);
            }),

        new("list_devices", "列出米家设备列表（包含共享设备）。返回每个设备的名称、did、model、在线状态以及所属家庭(home)和房间(room)等。",
            Schema(("home_id", "string", "可选，指定家庭ID则仅列出该家庭的设备；不传则列出所有设备")),
            async (args, ct) =>
            {
                var api = await context.GetApiAsync(ct).ConfigureAwait(false);
                var devices = await api.GetDevicesListAsync(null, ct).ConfigureAwait(false);
                devices.AddRange(await api.GetSharedDevicesListAsync(ct).ConfigureAwait(false));
                var homes = await api.GetHomesListAsync(ct).ConfigureAwait(false);

                var locations = new Dictionary<string, (string Home, string Room)>(StringComparer.Ordinal);
                foreach (var home in homes)
                {
                    foreach (var (did, room) in EnumerateRooms(home))
                    {
                        locations[did] = (home.Name ?? string.Empty, room);
                    }
                }

                var homeId = GetString(args, "home_id");
                var output = new JsonArray();
                foreach (var device in devices)
                {
                    if (homeId is not null
                        && !string.Equals(device.HomeId, homeId, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var node = ToEntityJson(device);
                    var (homeName, roomName) = device.Did is not null && locations.TryGetValue(device.Did, out var loc)
                        ? loc
                        : ("未知", "未知");
                    node["home"] = homeName;
                    node["room"] = roomName;
                    output.Add(node);
                }

                return output.ToJsonString(JsonDefaults.Compact);
            }),

        new("list_scenes",
            "列出米家手动场景。返回 {local_available, local_reason, scenes:[…]}；"
            + "scenes 里 local=true 表示中枢网关本地也保存了该场景，断网也能执行。",
            Schema(("home_id", "string", "可选，指定家庭ID则仅列出该家庭的场景；不传则列出所有场景")),
            async (args, ct) =>
            {
                var api = await context.GetApiAsync(ct).ConfigureAwait(false);
                var scenes = await api.GetScenesListAsync(GetString(args, "home_id"), ct).ConfigureAwait(false);
                var localIds = await TryGetLocalActionGroupsAsync(context, ct).ConfigureAwait(false);

                var array = new JsonArray();
                foreach (var scene in scenes)
                {
                    var node = ToEntityJson(scene);
                    node["local"] = localIds is not null
                                    && scene.SceneId is not null
                                    && localIds.Contains(scene.SceneId);
                    array.Add(node);
                }

                return new JsonObject
                {
                    ["local_available"] = localIds is not null,
                    ["local_reason"] = localIds is null ? context.CentralUnavailableReason : null,
                    ["scenes"] = array,
                }.ToJsonString(JsonDefaults.Compact);
            }),

        new("list_consumables", "列出耗材列表（如滤芯、电池等需更换的配件）。",
            Schema(("home_id", "string", "可选，指定家庭ID则仅列出该家庭的耗材；不传则列出所有耗材")),
            async (args, ct) =>
            {
                var api = await context.GetApiAsync(ct).ConfigureAwait(false);
                var items = await api.GetConsumableItemsAsync(GetString(args, "home_id"), ct).ConfigureAwait(false);
                return Serialize(items);
            }),

        new("get_device_spec",
            "获取设备规格信息（属性和动作列表）。参数 spec_type 为 urn:miot-spec-v2:... 形式，"
            + "可从 list_devices 返回的 spec_type 字段获取。",
            Schema(("spec_type", "string", "设备规格类型（urn:miot-spec-v2:...）"), required: new[] { "spec_type" }),
            async (args, ct) =>
            {
                var specType = GetString(args, "spec_type")
                    ?? throw new ArgumentException("缺少参数 spec_type");
                var spec = await context.SpecClient.GetAsync(specType, ct).ConfigureAwait(false);
                return DescribeSpec(spec);
            }),

        new("get_device_properties",
            "获取设备属性值（无需 siid/piid）。prop_names 不传则返回所有可读属性。"
            + "local=true 时优先走中枢网关本地（断网可用），不可用会自动回退云端。",
            Schema(
                ("dev_name", "string", "设备名称（米家APP中设定），与 did 二选一"),
                ("did", "string", "设备did，优先于 dev_name"),
                ("prop_names", "array", "属性名列表，如 [\"brightness\", \"on\"]；不传则读全部可读属性"),
                ("local", "boolean", "是否优先走中枢网关本地，默认 false")),
            async (args, ct) =>
            {
                var device = await ResolveDeviceAsync(context, args, ct).ConfigureAwait(false);
                var names = GetStringArray(args, "prop_names");
                var targets = names.Count > 0
                    ? names
                    : device.Properties.Values.Where(p => p.Readable && p.Name.Contains('-') == false)
                        .Select(p => p.Name).ToList();

                var result = new JsonObject();
                foreach (var name in targets)
                {
                    if (!device.Properties.TryGetValue(name, out var property) || !property.Readable)
                    {
                        continue;
                    }

                    try
                    {
                        result[name] = JsonClr.FromClr(await device.GetAsync(name, ct).ConfigureAwait(false));
                    }
                    catch (Exception ex)
                    {
                        result[name] = $"<读取失败: {ex.Message}>";
                    }
                }

                return result.ToJsonString(JsonDefaults.Compact);
            }),

        new("set_device_property",
            "设置设备属性值（无需 siid/piid）。布尔值传 \"true\"/\"false\"，数值传数字字符串。"
            + "local=true 时优先走中枢网关本地（断网可用），不可用会自动回退云端。",
            Schema(
                ("prop_name", "string", "属性名，可从 get_device_spec 获取"),
                ("value", "string", "要设置的值"),
                ("dev_name", "string", "设备名称，与 did 二选一"),
                ("did", "string", "设备did，优先于 dev_name"),
                ("local", "boolean", "是否优先走中枢网关本地，默认 false"),
                required: new[] { "prop_name", "value" }),
            async (args, ct) =>
            {
                var propName = GetString(args, "prop_name")
                    ?? throw new ArgumentException("缺少参数 prop_name");
                var value = GetString(args, "value") ?? throw new ArgumentException("缺少参数 value");
                var device = await ResolveDeviceAsync(context, args, ct).ConfigureAwait(false);
                var result = await device.SetAsync(propName, value, ct).ConfigureAwait(false);
                return $"{device.Name}({device.Did}) 的 {propName} 已设置为 {value}（code={result.Code}）";
            }),

        new("run_device_action", "执行设备动作（无需 siid/aiid）。local=true 时优先走中枢网关本地。",
            Schema(
                ("action_name", "string", "动作名，可从 get_device_spec 获取"),
                ("dev_name", "string", "设备名称，与 did 二选一"),
                ("did", "string", "设备did，优先于 dev_name"),
                ("value", "array", "可选，动作参数列表"),
                ("local", "boolean", "是否优先走中枢网关本地，默认 false"),
                required: new[] { "action_name" }),
            async (args, ct) =>
            {
                var actionName = GetString(args, "action_name")
                    ?? throw new ArgumentException("缺少参数 action_name");
                var device = await ResolveDeviceAsync(context, args, ct).ConfigureAwait(false);
                var parameters = GetArray(args, "value");
                var result = await device.RunActionAsync(actionName, parameters, ct).ConfigureAwait(false);
                return $"{device.Name}({device.Did}) 的动作 {actionName} 执行成功（code={result.Code}）";
            }),

        new("run_scene",
            "运行米家手动场景。mode=auto（默认，本地优先、失败回退云端）/ local（只走中枢网关本地，"
            + "断网也能用，需要该场景已保存在网关上）/ cloud（只走云端）。返回实际使用的通道。",
            Schema(
                ("scene_id_or_name", "string", "场景ID或场景名称"),
                ("mode", "string", "auto / local / cloud，默认 auto"),
                ("home_id", "string", "可选，云端执行时指定家庭ID"),
                required: new[] { "scene_id_or_name" }),
            async (args, ct) =>
            {
                var target = GetString(args, "scene_id_or_name")
                    ?? throw new ArgumentException("缺少参数 scene_id_or_name");
                var homeId = GetString(args, "home_id");
                var mode = (GetString(args, "mode") ?? "auto").Trim().ToLowerInvariant();
                if (mode is not ("auto" or "local" or "cloud"))
                {
                    throw new ArgumentException("mode 只能是 auto / local / cloud");
                }

                var api = await context.GetApiAsync(ct).ConfigureAwait(false);
                var central = mode == "cloud"
                    ? null
                    : await context.TryGetCentralAsync(cancellationToken: ct).ConfigureAwait(false);

                if (mode == "local")
                {
                    if (central is null)
                    {
                        return $"本地通道不可用：{context.CentralUnavailableReason ?? "未配置中枢网关"}";
                    }

                    var service = new MijiaSceneService(new CloudSceneCatalog(api), central);
                    var localScenes = await service.ListAsync(homeId, ct).ConfigureAwait(false);
                    var normalized = NormalizeName(target);
                    var match = localScenes
                        .Where(scene => scene.Local)
                        .Where(scene => string.Equals(scene.Id, target, StringComparison.Ordinal)
                                        || (scene.Name is not null && NormalizeName(scene.Name) == normalized))
                        .ToList();

                    if (match.Count > 1)
                    {
                        return $"有 {match.Count} 个本地场景都叫「{target}」，请改用 id："
                               + string.Join(", ", match.Select(s => s.Id));
                    }

                    if (match.Count == 0)
                    {
                        var ids = localScenes.Where(s => s.Local).Select(s => s.Id).ToList();
                        return $"「{target}」不在网关本地保存的场景里（本地共 {ids.Count} 个：{string.Join(", ", ids)}）";
                    }

                    var local = await service.RunLocalAsync(match[0].Id, match[0].Name, ct).ConfigureAwait(false);
                    return DescribeSceneRun(local);
                }

                var runner = new MijiaSceneService(new CloudSceneCatalog(api), central);
                var result = await runner.RunAsync(target, homeId, preferLocal: true, ct).ConfigureAwait(false);

                var text = DescribeSceneRun(result);
                if (mode == "auto" && result.Success && result.Channel == ChannelKind.CloudHttp && central is null)
                {
                    text += $"\n（本地通道不可用：{context.CentralUnavailableReason ?? "未配置中枢网关"}，本次走云端）";
                }

                return text;
            }),

        new("get_local_status",
            "检查本地控制能力：中枢网关证书是否就绪、mDNS 能否发现网关、能否实际连上并拿到设备列表。"
            + "回答「能不能断网控制」之前先调用它。probe=false 时只做本地检查与发现，不连网关。",
            Schema(("probe", "boolean", "是否实际连接网关验证证书，默认 true")),
            async (args, ct) =>
            {
                var probe = GetBool(args, "probe", true);
                var diagnosis = await context.CheckCentralAsync(probe, ct).ConfigureAwait(false);

                return new JsonObject
                {
                    ["usable"] = diagnosis.Usable,
                    ["summary"] = diagnosis.Summary,
                    ["certificate_ready"] = diagnosis.CertificateReady,
                    ["certificate_directory"] = diagnosis.CertificateDirectory,
                    ["certificate_remaining_days"] = diagnosis.RemainingValidity?.TotalDays,
                    ["ca_ready"] = diagnosis.CaReady,
                    ["gateways"] = new JsonArray(diagnosis.Gateways
                        .Select(g => (JsonNode)new JsonObject
                        {
                            ["name"] = g.Name,
                            ["address"] = g.Address,
                            ["port"] = g.Port,
                            ["did"] = g.Did,
                            ["group_id"] = g.GroupId,
                            ["role"] = g.Role,
                            ["suite_mqtt"] = g.SuiteMqtt,
                            ["usable"] = g.IsUsable,
                        })
                        .ToArray()),
                    ["endpoint"] = diagnosis.Endpoint,
                    ["connected"] = diagnosis.Connected,
                    ["device_count"] = diagnosis.DeviceCount,
                    ["error"] = diagnosis.Error,
                }.ToJsonString(JsonDefaults.Compact);
            }),

        new("discover_devices",
            "在局域网内发现米家设备（UDP 握手 54321）与中枢网关（mDNS）。"
            + "返回 IP、deviceId、型号，以及设备是否在握手中直接回传 token（已绑定账号的设备不回传）。",
            Schema(
                ("timeout", "integer", "等待秒数，默认 3"),
                ("mdns", "boolean", "是否同时用 mDNS 查询设备（_miio._udp.local），默认 false")),
            async (args, ct) =>
            {
                var seconds = Math.Max(1, GetLong(args, "timeout") ?? 3);
                var timeout = TimeSpan.FromSeconds(seconds);
                var found = new List<DiscoveredMiioDevice>();
                found.AddRange(await MiioDiscovery.DiscoverAsync(timeout).ConfigureAwait(false));

                if (GetBool(args, "mdns", false))
                {
                    foreach (var device in await MiioDiscovery.DiscoverMdnsAsync(timeout).ConfigureAwait(false))
                    {
                        if (found.All(d => d.Address != device.Address))
                        {
                            found.Add(device);
                        }
                    }
                }

                var gateways = await MipsDiscovery.DiscoverAsync(timeout, ct).ConfigureAwait(false);

                var devicesJson = new JsonArray();
                foreach (var device in found)
                {
                    devicesJson.Add(new JsonObject
                    {
                        ["device_id"] = device.DeviceId == 0
                            ? null
                            : device.DeviceId.ToString(CultureInfo.InvariantCulture),
                        ["address"] = device.Address.ToString(),
                        ["port"] = device.Port,
                        ["name"] = device.Name,
                        ["model"] = device.Model,
                        ["has_token"] = device.Token is not null,
                    });
                }

                var gatewaysJson = new JsonArray();
                foreach (var gateway in gateways)
                {
                    gatewaysJson.Add(new JsonObject
                    {
                        ["name"] = gateway.Name,
                        ["address"] = gateway.Address,
                        ["port"] = gateway.Port,
                        ["did"] = gateway.Did,
                        ["group_id"] = gateway.GroupId,
                        ["role"] = gateway.Role,
                        ["suite_mqtt"] = gateway.SuiteMqtt,
                        ["usable"] = gateway.IsUsable,
                    });
                }

                return new JsonObject
                {
                    ["devices"] = devicesJson,
                    ["gateways"] = gatewaysJson,
                }.ToJsonString(JsonDefaults.Compact);
            }),

        new("get_statistics",
            "获取设备统计数据（如耗电量、使用时长）。key 通常为 siid.piid，"
            + "data_type 可为 stat_hour_v3 / stat_day_v3 / stat_week_v3 / stat_month_v3。",
            Schema(
                ("did", "string", "设备ID，可从 list_devices 获取"),
                ("key", "string", "统计键，通常为 siid.piid，例如 \"7.1\""),
                ("data_type", "string", "统计粒度"),
                ("limit", "integer", "返回最大条目数，默认 6"),
                ("time_start", "integer", "起始时间戳（秒），默认 30 天前"),
                ("time_end", "integer", "结束时间戳（秒），默认当前"),
                required: new[] { "did", "key", "data_type" }),
            async (args, ct) =>
            {
                var api = await context.GetApiAsync(ct).ConfigureAwait(false);
                var now = DateTimeOffset.UtcNow;
                var query = new StatisticsQuery
                {
                    Did = GetString(args, "did") ?? throw new ArgumentException("缺少参数 did"),
                    Key = GetString(args, "key") ?? throw new ArgumentException("缺少参数 key"),
                    DataType = GetString(args, "data_type") ?? "stat_day_v3",
                    Limit = (int)(GetLong(args, "limit") ?? 6),
                    TimeStart = FromUnix(GetLong(args, "time_start")) ?? now.AddDays(-30),
                    TimeEnd = FromUnix(GetLong(args, "time_end")) ?? now,
                };

                var items = await api.GetStatisticsAsync(query, ct).ConfigureAwait(false);
                return Serialize(items);
            }),

        new("run_speaker_command",
            "通过小爱音箱执行自然语言指令（如“打开卧室台灯”）。quiet 表示不语音播报。",
            Schema(
                ("prompt", "string", "自然语言指令"),
                ("speaker_name", "string", "小爱音箱名称，默认取第一台在线的小爱音箱"),
                ("quiet", "boolean", "是否静默执行，默认 true"),
                required: new[] { "prompt" }),
            async (args, ct) =>
            {
                var prompt = GetString(args, "prompt") ?? throw new ArgumentException("缺少参数 prompt");
                var quiet = GetBool(args, "quiet", true);
                var speaker = await FindSpeakerAsync(context, args, ct).ConfigureAwait(false);
                if (speaker is null)
                {
                    return await SpeakerNotFoundAsync(context, args, ct).ConfigureAwait(false);
                }

                var device = await CreateDeviceAsync(context, speaker, ct).ConfigureAwait(false);
                await device.RunSpeakerDirectiveAsync(prompt, quiet, ct).ConfigureAwait(false);
                return $"已通过 {speaker.Name} 执行: {prompt}";
            }),

        new("speaker_play", "通过小爱音箱朗读指定文本（play-text），不是执行设备控制指令。",
            Schema(
                ("text", "string", "要朗读的文本"),
                ("speaker_name", "string", "小爱音箱名称，默认取第一台在线的小爱音箱"),
                required: new[] { "text" }),
            async (args, ct) =>
            {
                var text = GetString(args, "text") ?? throw new ArgumentException("缺少参数 text");
                var speaker = await FindSpeakerAsync(context, args, ct).ConfigureAwait(false);
                if (speaker is null)
                {
                    return await SpeakerNotFoundAsync(context, args, ct).ConfigureAwait(false);
                }

                var device = await CreateDeviceAsync(context, speaker, ct).ConfigureAwait(false);
                await device.RunSpeakerPlayTextAsync(text, ct).ConfigureAwait(false);
                return $"已通过 {speaker.Name} 播放: {text}";
            }),

        new("login",
            "发起米家二维码登录。先尝试刷新 token，失败则生成二维码并在后台等待扫码。"
            + "返回二维码链接后请用米家APP扫码（默认 5 分钟内有效），再调用 login_status 查询结果。",
            Schema(),
            async (_, ct) => await context.BeginLoginAsync(ct).ConfigureAwait(false)),

        new("login_status", "查询 login 发起的二维码登录结果（pending / success / error）。",
            Schema(),
            (_, _) => Task.FromResult(context.GetLoginStatus())),
    };

    private static async Task<MijiaDevice> ResolveDeviceAsync(
        MijiaMcpContext context,
        JsonObject args,
        CancellationToken cancellationToken)
    {
        var did = GetString(args, "did");
        var name = GetString(args, "dev_name");
        if (did is null && name is null)
        {
            throw new ArgumentException("需要提供 did 或 dev_name");
        }

        var api = await context.GetApiAsync(cancellationToken).ConfigureAwait(false);
        var device = await MijiaDevice
            .CreateAsync(api, did, name, context.SpecClient, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (GetBool(args, "local", false))
        {
            var central = await context.TryGetCentralAsync(cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            if (central is null)
            {
                throw new InvalidOperationException(
                    $"本地通道不可用：{context.CentralUnavailableReason ?? "未配置中枢网关"}");
            }

            // 本地优先、失败回退云端：BLE/Zigbee 子设备不在网关直连列表里，会自动落到云端
            device.WithRouter(new MiChannelRouter()
                .Add(central)
                .Add(new CloudHttpChannel(api)));
        }

        return device;
    }

    private static async Task<MijiaDevice> CreateDeviceAsync(
        MijiaMcpContext context,
        DeviceInfo info,
        CancellationToken cancellationToken)
    {
        var api = await context.GetApiAsync(cancellationToken).ConfigureAwait(false);
        var spec = await context.SpecClient.GetAsync(info, cancellationToken).ConfigureAwait(false);
        return MijiaDevice.From(api, info, spec);
    }

    private static async Task<DeviceInfo?> FindSpeakerAsync(
        MijiaMcpContext context,
        JsonObject args,
        CancellationToken cancellationToken)
    {
        var api = await context.GetApiAsync(cancellationToken).ConfigureAwait(false);
        var devices = await api.GetDevicesListAsync(null, cancellationToken).ConfigureAwait(false);
        var speakers = devices.Where(XiaoiSpeaker.IsSpeaker).ToList();
        var name = GetString(args, "speaker_name");

        if (name is not null)
        {
            return speakers.FirstOrDefault(d => string.Equals(d.Name, name, StringComparison.Ordinal));
        }

        // 默认取一台在线的，避免指令发到离线音箱上静默失败
        return speakers.FirstOrDefault(d => d.IsOnline != false) ?? speakers.FirstOrDefault();
    }

    private static async Task<string> SpeakerNotFoundAsync(
        MijiaMcpContext context,
        JsonObject args,
        CancellationToken cancellationToken)
    {
        var api = await context.GetApiAsync(cancellationToken).ConfigureAwait(false);
        var speakers = (await api.GetDevicesListAsync(null, cancellationToken).ConfigureAwait(false))
            .Where(XiaoiSpeaker.IsSpeaker)
            .ToList();

        if (GetString(args, "speaker_name") is { } name)
        {
            return speakers.Count == 0
                ? $"未找到名为 {name} 的小爱音箱：账号里没有小爱音箱"
                : $"未找到名为 {name} 的小爱音箱，可用：{string.Join("、", speakers.Select(s => s.Name))}";
        }

        return "未找到小爱音箱设备";
    }

    /// <summary>取网关本地保存的场景 id；本地通道不可用时返回 <c>null</c>。</summary>
    private static async Task<HashSet<string>?> TryGetLocalActionGroupsAsync(
        MijiaMcpContext context,
        CancellationToken cancellationToken)
    {
        var central = await context.TryGetCentralAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        if (central is null)
        {
            return null;
        }

        try
        {
            var ids = await central.GetActionGroupsAsync(cancellationToken).ConfigureAwait(false);
            return ids.ToHashSet(StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is MiHomeException or IOException or ObjectDisposedException)
        {
            return null;
        }
    }

    private static string DescribeSceneRun(SceneRunResult result)
    {
        var name = string.IsNullOrEmpty(result.SceneName)
            ? result.SceneId
            : $"{result.SceneName}({result.SceneId})";

        var channel = result.Channel switch
        {
            ChannelKind.CentralMqtt => "中枢网关本地",
            ChannelKind.CloudHttp => "云端",
            ChannelKind.CloudMqtt => "云 MQTT",
            ChannelKind.LanMiio => "局域网 miIO",
            null => "未知通道",
            _ => result.Channel.ToString(),
        };

        return result.Success
            ? $"场景 {name} 已通过{channel}执行"
            : $"场景 {name} 执行失败（{channel}）：{result.Message}";
    }

    private static string NormalizeName(string text)
        => new string(text.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToLowerInvariant();

    private static IEnumerable<(string Did, string Room)> EnumerateRooms(HomeInfo home)
    {
        if (home.Additional is null
            || !home.Additional.TryGetValue("roomlist", out var rooms)
            || rooms.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (var room in rooms.EnumerateArray())
        {
            var roomName = room.TryGetProperty("name", out var nameElement)
                ? nameElement.GetString() ?? string.Empty
                : string.Empty;

            if (!room.TryGetProperty("dids", out var dids) || dids.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var did in dids.EnumerateArray())
            {
                if (did.GetString() is { } value)
                {
                    yield return (value, roomName);
                }
            }
        }
    }

    private static string DescribeSpec(MiotSpec spec)
    {
        var services = new JsonArray();
        foreach (var service in spec.Services)
        {
            var properties = new JsonArray();
            foreach (var property in service.Properties)
            {
                var node = new JsonObject
                {
                    ["name"] = property.Name,
                    ["description"] = property.Description,
                    ["format"] = property.FormatName,
                    ["access"] = property.Access.ToString().ToLowerInvariant(),
                };

                if (property.ValueRange is { } range)
                {
                    node["value_range"] = new JsonArray(range.Min, range.Max, range.Step);
                }

                if (property.ValueList.Count > 0)
                {
                    node["value_list"] = new JsonArray(property.ValueList
                        .Select(v => (JsonNode)new JsonObject
                        {
                            ["value"] = JsonClr.FromClr(v.Value),
                            ["description"] = v.Description,
                        }).ToArray());
                }

                properties.Add(node);
            }

            var actions = new JsonArray();
            foreach (var action in service.Actions)
            {
                actions.Add(new JsonObject
                {
                    ["name"] = action.Name,
                    ["description"] = action.Description,
                    ["in"] = new JsonArray(action.In.Select(a => (JsonNode)JsonValue.Create(a)!).ToArray()),
                });
            }

            services.Add(new JsonObject
            {
                ["siid"] = service.Iid,
                ["name"] = service.Name,
                ["description"] = service.Description,
                ["properties"] = properties,
                ["actions"] = actions,
            });
        }

        return new JsonObject
        {
            ["spec_type"] = spec.Type,
            ["description"] = spec.Description,
            ["services"] = services,
        }.ToJsonString(JsonDefaults.Compact);
    }

    private static JsonObject ToEntityJson(object entity)
    {
        var text = JsonSerializer.Serialize(entity, entity.GetType(), JsonDefaults.Compact);
        var node = JsonNode.Parse(text) as JsonObject ?? new JsonObject();

        // 未建模的字段放在 Additional 里，摊平回顶层
        var additional = entity.GetType().GetProperty("Additional")?.GetValue(entity)
            as Dictionary<string, JsonElement>;
        if (additional is not null)
        {
            foreach (var (key, value) in additional)
            {
                node[key] = JsonClr.FromClr(value);
            }
        }

        return node;
    }

    private static string Serialize<T>(IEnumerable<T> items)
    {
        var array = new JsonArray();
        foreach (var item in items)
        {
            array.Add(item is null ? null : ToEntityJson(item));
        }

        return array.ToJsonString(JsonDefaults.Compact);
    }

    private static DateTimeOffset? FromUnix(long? seconds) =>
        seconds is null ? null : DateTimeOffset.FromUnixTimeSeconds(seconds.Value);

    private static JsonObject Schema(
        (string Name, string Type, string Description)? p1 = null,
        (string Name, string Type, string Description)? p2 = null,
        (string Name, string Type, string Description)? p3 = null,
        (string Name, string Type, string Description)? p4 = null,
        (string Name, string Type, string Description)? p5 = null,
        (string Name, string Type, string Description)? p6 = null,
        string[]? required = null)
    {
        var properties = new JsonObject();
        var requiredNames = new JsonArray();
        var requiredSet = new HashSet<string>(required ?? Array.Empty<string>(), StringComparer.Ordinal);

        foreach (var item in new[] { p1, p2, p3, p4, p5, p6 })
        {
            if (item is not { } parameter)
            {
                continue;
            }

            properties[parameter.Name] = parameter.Type switch
            {
                "array" => new JsonObject
                {
                    ["type"] = "array",
                    ["description"] = parameter.Description,
                    ["items"] = new JsonObject { ["type"] = "string" },
                },
                "integer" or "boolean" => new JsonObject
                {
                    ["type"] = parameter.Type,
                    ["description"] = parameter.Description,
                },
                _ => new JsonObject
                {
                    ["type"] = "string",
                    ["description"] = parameter.Description,
                },
            };

            if (requiredSet.Contains(parameter.Name))
            {
                requiredNames.Add(parameter.Name);
            }
        }

        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["additionalProperties"] = false,
        };

        if (requiredNames.Count > 0)
        {
            schema["required"] = requiredNames;
        }

        return schema;
    }

    private static string? GetString(JsonObject args, string name)
    {
        var node = args[name];
        if (node is null)
        {
            return null;
        }

        return node is JsonValue value && value.TryGetValue<string>(out var text)
            ? text
            : node.ToJsonString().Trim('"');
    }

    private static long? GetLong(JsonObject args, string name) => args[name] switch
    {
        JsonValue value when value.TryGetValue<long>(out var l) => l,
        JsonValue value when value.TryGetValue<int>(out var i) => i,
        JsonValue value when value.TryGetValue<double>(out var d) => (long)d,
        JsonValue value when value.TryGetValue<string>(out var s)
            && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => null,
    };

    private static bool GetBool(JsonObject args, string name, bool fallback) => args[name] switch
    {
        JsonValue value when value.TryGetValue<bool>(out var b) => b,
        JsonValue value when value.TryGetValue<string>(out var s) => bool.TryParse(s, out var parsed) ? parsed : fallback,
        JsonValue value when value.TryGetValue<long>(out var l) => l != 0,
        _ => fallback,
    };

    private static List<object?> GetArray(JsonObject args, string name) => args[name] switch
    {
        JsonArray array => array.Select(item => JsonClr.ToClr(item)).ToList(),
        JsonNode node => new List<object?> { JsonClr.ToClr(node) },
        _ => new List<object?>(),
    };

    private static List<string> GetStringArray(JsonObject args, string name) => args[name] switch
    {
        JsonArray array => array.Select(item => item?.GetValue<string>() ?? string.Empty)
            .Where(x => x.Length > 0)
            .ToList(),
        JsonValue value when value.TryGetValue<string>(out var text) => new List<string> { text },
        _ => new List<string>(),
    };
}
