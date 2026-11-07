using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MiHome;
using MiHome.Cli;
using MiHome.Central;
using MiHome.Channels;
using MiHome.Cloud;
using MiHome.Cloud.Models;
using MiHome.Devices;
using MiHome.Diagnostics;
using MiHome.Mcp;
using MiHome.Mcp.Logging;
using MiHome.Json;
using MiHome.Local;
using MiHome.Scenes;
using MiHome.Spec;
using QRCoder;

Console.OutputEncoding = Encoding.UTF8;

// 控制台日志走 stderr，stdout 留给 --json / 表格；只记命令名与异常，
// 不记录 argv 原文（--token 这类敏感值不落盘）。
AppLog.Configure("cli", "cli", consoleToStandardError: true);

try
{
    return await Cli.RunAsync(args);
}
catch (MiHomeException ex)
{
    AppLog.Error("command", ex, "命令执行失败：米家接口返回错误");
    Console.Error.WriteLine($"✗ {ex.Message}");
    return 1;
}
catch (ArgumentException ex)
{
    AppLog.Warn("command", "命令参数不合法：{Message}", ex.Message);
    Console.Error.WriteLine($"✗ {ex.Message}");
    return 2;
}
catch (OperationCanceledException)
{
    AppLog.Warn("command", "命令已取消");
    Console.Error.WriteLine("✗ 已取消");
    return 130;
}
finally
{
    AppLog.Flush();
}

namespace MiHome.Cli
{
    internal static class Cli
    {
        private const string HelpText = """
        mihome —— 米家设备命令行工具（MiHome.NET）

        用法：
          mihome login                [-p <auth.json>] [--qr-out <qr.png>]   扫码登录
          mihome login --oauth [--redirect <回调地址|code>] [--status]       OAuth2 授权（云 MQTT 推送用）
          mihome logout               [-p <auth.json>]                       清除本地凭据
          mihome list homes|devices|scenes|consumables [--home-id <id>] [--json]
          mihome spec  <spec_type>    [--json]                               查看 MIoT-Spec
          mihome info  --device <名称|did>                                   查看设备属性/动作
          mihome get   --device <名称|did> --prop <属性>[,<属性>] [--json]
          mihome set   --device <名称|did> --prop <属性> --value <值> [--delay <ms>]
          mihome action --device <名称|did> --action <动作> [--value <JSON 数组>]
          mihome stats --device <名称|did> --key <siid.piid> [--type stat_day_v3] [--limit 30] [--days 30]
          mihome discover [--timeout 5] [--mdns] [--json]                      局域网发现设备
          mihome watch --device <名称|did> [--seconds 60] [--json]             订阅属性变化/事件（云 MQTT）
          mihome watch --central [--device <名称|did>] [--seconds 60]          订阅本地推送（中枢网关 MQTT）
          mihome scene list [--home-id <id>] [--central] [--json]              列出场景并标注能否本地执行
          mihome scene run <场景名|id> [--home-id <id>] [--central]            执行场景（本地优先，失败回退云端）
          mihome central discover [--timeout 5] [--json]                       发现中枢网关（mDNS）
          mihome central cert [--uid <uid>] [--vdid <虚拟did>] [--dir <证书目录>]
          mihome central devlist [--host <ip>] [--port 8883] [--json]           经中枢网关读取设备列表
          mihome central actions [--json]                                      列出网关本地保存的场景（动作组）
          mihome central run <场景id|场景名> [--home-id <id>]                    本地执行场景（不走云端）
          mihome doctor [--timeout 2] [--online] [--no-central] [--json]       连通性自检（凭据/缓存/局域网/网关）
          mihome local info   --host <ip> --token <hex>
          mihome local get    --host <ip> --token <hex> --did <did> --siid 2 --piid 1
          mihome local set    --host <ip> --token <hex> --did <did> --siid 2 --piid 1 --value true
          mihome local action --host <ip> --token <hex> --did <did> --siid 2 --aiid 1 [--value <JSON>]
          mihome miio2miot --model <型号> [--prop prop.2.1]                    查看 miIO→MIoT 适配规则
          mihome customize --model <型号> [--json]                             查看型号定制（DEVICE_CUSTOMIZES）
          mihome translate <文本> [--lang zh] [--service <服务>] [--prop <属性>] 查看多语言翻译
          mihome mcp [--auth-path <auth.json>]                                 以 MCP stdio 服务器运行

        通用参数：
          -p, --auth-path <path>   凭据文件（默认 %APPDATA%\mihome\auth.json）
          --json                   以 JSON 输出
          --delay <ms>             读写间隔，默认 500（0 表示不等待）
          --lan                    get/set/action/info 优先走局域网 miIO，失败自动降级到云端
          --mdns                   discover 时同时用 mDNS 查询（_miio._udp.local）
          --central                get/set/action/info/watch/scene 优先走中枢网关本地 MQTT（需先 central cert）
          --insecure               跳过中枢网关的服务器证书校验（仅调试）
          -V, --version            显示版本
        """;

        /// <summary>发布流水线用：`mihome --version` 必须等于打出去的 tag。</summary>
        public static string Version
            => typeof(Cli).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                   is { Length: > 0 } info
                ? info.Split('+')[0]
                : typeof(Cli).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

        public static async Task<int> RunAsync(string[] args)
        {
            var cli = CommandLine.Parse(args);
            var command = cli.Positional.Count > 0 ? cli.Positional[0] : string.Empty;
            AppLog.Info(
                "command",
                "执行命令 {Command}",
                cli.Has("version") || cli.Has("V") || command is "version"
                    ? "version"
                    : string.IsNullOrEmpty(command) ? "help" : command);

            if (cli.Has("version") || cli.Has("V") || command is "version")
            {
                Console.WriteLine($"mihome {Version}");
                return 0;
            }

            if (cli.Has("help") || string.IsNullOrEmpty(command) || command is "help")
            {
                Console.WriteLine(HelpText);
                return 0;
            }

            switch (command)
            {
                case "login":
                    return await LoginAsync(cli);
                case "logout":
                    return Logout(cli);
                case "list":
                    return await ListAsync(cli);
                case "spec":
                    return await SpecAsync(cli);
                case "info":
                    return await InfoAsync(cli);
                case "get":
                    return await GetAsync(cli);
                case "set":
                    return await SetAsync(cli);
                case "action":
                    return await ActionAsync(cli);
                case "stats":
                    return await StatsAsync(cli);
                case "discover":
                    return await DiscoverAsync(cli);
                case "doctor":
                    return await DoctorAsync(cli);
                case "central":
                    return await CentralAsync(cli);
                case "watch":
                    return await WatchAsync(cli);
                case "scene":
                    return await SceneAsync(cli);
                case "local":
                    return await LocalAsync(cli);
                case "miio2miot":
                    return Miio2MiotCommand(cli);
                case "customize":
                    return CustomizeCommand(cli);
                case "translate":
                    return TranslateCommand(cli);
                case "mcp":
                    return await McpAsync(cli);
                default:
                    Console.Error.WriteLine($"✗ 未知命令：{command}\n");
                    Console.WriteLine(HelpText);
                    return 2;
            }
        }

        private static MijiaApiClient CreateClient(CommandLine cli)
            => new(new MijiaApiOptions
            {
                AuthFilePath = cli.Get("p", "auth-path"),
                ValidateTokenBeforeRequest = true,
            });

        private static async Task<int> LoginAsync(CommandLine cli)
        {
            if (cli.Has("oauth"))
            {
                return await OAuthLoginAsync(cli);
            }

            using var client = CreateClient(cli);
            var before = client.AuthData.SSecurity;

            await client.LoginAsync(async (session, _) =>
            {
                Console.WriteLine("请使用米家 App 扫描下方二维码：\n");
                PrintQr(session.LoginUrl);

                if (cli.Get("qr-out") is { } png)
                {
                    SaveQrPng(session.LoginUrl, png);
                    Console.WriteLine($"二维码图片已保存：{Path.GetFullPath(png)}");
                }

                Console.WriteLine($"也可访问链接查看二维码：{session.QrImageUrl}");
                Console.WriteLine($"二维码内容：{session.LoginUrl}\n");
                await Task.CompletedTask;
            });

            if (before is not null && before == client.AuthData.SSecurity)
            {
                Console.WriteLine("Token 仍然有效，无需重新登录。");
            }
            else
            {
                Console.WriteLine($"登录成功，凭据已保存：{client.AuthFilePath}");
                if (client.AuthData.ExpiresAt is { } expires)
                {
                    Console.WriteLine($"有效期至：{expires.LocalDateTime:yyyy-MM-dd HH:mm}");
                }
            }

            return 0;
        }

        private static int Logout(CommandLine cli)
        {
            using var client = CreateClient(cli);
            client.Logout();
            Console.WriteLine($"已清除凭据：{client.AuthFilePath}");
            return 0;
        }

        private static async Task<int> ListAsync(CommandLine cli)
        {
            var what = cli.Positional.Count > 1 ? cli.Positional[1] : "devices";
            var homeId = cli.Get("home-id", "home_id");
            var json = cli.Has("json");

            using var client = CreateClient(cli);

            switch (what)
            {
                case "homes":
                {
                    var homes = await client.GetHomesListAsync();
                    if (json)
                    {
                        WriteJson(homes);
                        return 0;
                    }

                    WriteTable(
                        new[] { "家庭 ID", "名称", "UID" },
                        homes.Select(h => new[] { h.Id ?? string.Empty, h.Name ?? string.Empty, h.Uid ?? string.Empty }));
                    return 0;
                }

                case "devices":
                {
                    var devices = await client.GetDevicesListAsync(homeId);
                    if (json)
                    {
                        WriteJson(devices);
                        return 0;
                    }

                    WriteTable(
                        new[] { "名称", "did", "型号", "在线", "规格" },
                        devices.Select(d => new[]
                        {
                            d.Name ?? string.Empty,
                            d.Did ?? string.Empty,
                            d.Model ?? string.Empty,
                            d.IsOnline is null ? "-" : d.IsOnline.Value ? "是" : "否",
                            MiotSpec.ShortName(d.EffectiveSpecType),
                        }));
                    Console.WriteLine($"共 {devices.Count} 台设备");
                    return 0;
                }

                case "scenes":
                {
                    var scenes = await client.GetScenesListAsync(homeId);
                    if (json)
                    {
                        WriteJson(scenes);
                        return 0;
                    }

                    WriteTable(
                        new[] { "场景 ID", "名称", "家庭 ID" },
                        scenes.Select(s => new[] { s.SceneId ?? string.Empty, s.Name ?? string.Empty, s.HomeId ?? string.Empty }));
                    return 0;
                }

                case "consumables":
                {
                    var items = await client.GetConsumableItemsAsync(homeId);
                    if (json)
                    {
                        WriteJson(items);
                        return 0;
                    }

                    WriteTable(
                        new[] { "设备", "名称", "详情" },
                        items.Select(i => new[] { i.Name ?? string.Empty, i.Did ?? string.Empty, i.Details?.ToString() ?? string.Empty }));
                    return 0;
                }

                default:
                    throw new ArgumentException($"未知列表类型：{what}（可选 homes/devices/scenes/consumables）");
            }
        }

        private static async Task<int> SpecAsync(CommandLine cli)
        {
            if (cli.Positional.Count < 2)
            {
                throw new ArgumentException("缺少 spec_type，例如 urn:miot-spec-v2:device:light:0000A001:yeelink-lamp4:1");
            }

            var specType = cli.Positional[1];
            var specClient = new MiotSpecClient();
            var spec = await specClient.GetAsync(specType);

            if (cli.Has("json"))
            {
                WriteJson(new
                {
                    spec.Type,
                    spec.Description,
                    services = spec.Services.Select(s => new
                    {
                        siid = s.Iid,
                        name = s.Name,
                        s.Description,
                        properties = s.Properties.Select(p => new
                        {
                            piid = p.Iid,
                            p.Name,
                            p.Description,
                            p.FormatName,
                            access = p.Access.ToString(),
                            range = p.ValueRange?.ToString(),
                            p.Unit,
                            values = p.ValueList.Select(v => new { v.Value, v.Display }),
                        }),
                        actions = s.Actions.Select(a => new { aiid = a.Iid, a.Name, a.Description, a.In }),
                        events = s.Events.Select(e => new { eiid = e.Iid, e.Name, e.Description }),
                    }),
                });
                return 0;
            }

            Console.WriteLine($"{spec.Description}  ({spec.Type})");
            foreach (var service in spec.Services)
            {
                Console.WriteLine($"\n[siid={service.Iid}] {service.Name} - {service.Description}");

                foreach (var property in service.Properties)
                {
                    var rw = (property.Readable ? "r" : string.Empty) + (property.Writable ? "w" : string.Empty);
                    var range = property.ValueRange is { } r ? $", range={r}" : string.Empty;
                    var unit = property.Unit is null ? string.Empty : $", unit={property.Unit}";
                    Console.WriteLine($"  piid={property.Iid,-2} {property.Name,-22} {property.Description,-12} {property.FormatName,-8} {rw}{range}{unit}");

                    foreach (var value in property.ValueList)
                    {
                        Console.WriteLine($"        {value.Value} = {value.Display}");
                    }
                }

                foreach (var action in service.Actions)
                {
                    var parameters = action.In.Count == 0 ? string.Empty : $"  ← [{string.Join(", ", action.In)}]";
                    Console.WriteLine($"  aiid={action.Iid,-2} {action.Name,-22} {action.Description}{parameters}");
                }
            }

            return 0;
        }

        private static async Task<int> InfoAsync(CommandLine cli)
        {
            using var client = CreateClient(cli);
            var device = await ResolveDeviceAsync(client, cli);

            if (cli.Has("json"))
            {
                WriteJson(new
                {
                    device.Did,
                    device.Name,
                    device.Model,
                    device.SpecType,
                    properties = device.Properties
                        .Where(kv => !kv.Key.Contains('_'))
                        .Select(kv => new
                        {
                            name = kv.Value.Name,
                            description = kv.Value.Description,
                            format = kv.Value.FormatName,
                            readable = kv.Value.Readable,
                            writable = kv.Value.Writable,
                            range = kv.Value.ValueRange?.ToString(),
                            values = kv.Value.ValueList.Select(v => new { v.Value, v.Display }),
                            siid = kv.Value.Service.Iid,
                            piid = kv.Value.Iid,
                        }),
                    actions = device.Actions.Values.Distinct().Select(a => new
                    {
                        name = a.Name,
                        description = a.Description,
                        siid = a.Service.Iid,
                        aiid = a.Iid,
                    }),
                });
                return 0;
            }

            Console.WriteLine(device.Describe());
            return 0;
        }

        private static async Task<int> GetAsync(CommandLine cli)
        {
            using var client = CreateClient(cli);
            var device = await ResolveDeviceAsync(client, cli);
            var properties = cli.Require("prop", "prop_name", "prop-name").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            if (properties.Length == 1)
            {
                var value = await device.GetAsync(properties[0]);
                if (cli.Has("json"))
                {
                    WriteJson(new Dictionary<string, object?> { [properties[0]] = value });
                }
                else
                {
                    Console.WriteLine($"{properties[0]} = {Format(value)}");
                }

                return 0;
            }

            var values = await device.GetAllAsync(properties);
            if (cli.Has("json"))
            {
                WriteJson(values);
            }
            else
            {
                foreach (var (key, value) in values)
                {
                    Console.WriteLine($"{key} = {Format(value)}");
                }
            }

            return 0;
        }

        private static async Task<int> SetAsync(CommandLine cli)
        {
            using var client = CreateClient(cli);
            var device = await ResolveDeviceAsync(client, cli);
            var property = cli.Require("prop", "prop_name", "prop-name");
            var raw = cli.Require("value", "v");

            var result = await device.SetAsync(property, raw);
            Console.WriteLine($"已写入 {property} = {raw}（code={result.Code}, {result.Message}）");
            return 0;
        }

        private static async Task<int> ActionAsync(CommandLine cli)
        {
            using var client = CreateClient(cli);
            var device = await ResolveDeviceAsync(client, cli);
            var action = cli.Require("action", "action_name", "action-name");
            var arguments = ParseArguments(cli.Get("value", "v"));

            var result = await device.RunActionAsync(action, arguments);
            Console.WriteLine($"已执行 {action}（code={result.Code}, {result.Message}）");
            return 0;
        }

        private static async Task<int> StatsAsync(CommandLine cli)
        {
            using var client = CreateClient(cli);
            var device = await ResolveDeviceAsync(client, cli);
            var key = cli.Require("key");

            var query = new StatisticsQuery
            {
                Did = device.Did,
                Key = key,
                DataType = cli.Get("type") ?? "stat_day_v3",
                Limit = cli.GetInt("limit") ?? 30,
                TimeStart = DateTimeOffset.UtcNow.AddDays(-(cli.GetInt("days") ?? 30)),
                TimeEnd = DateTimeOffset.UtcNow,
            };

            var items = await client.GetStatisticsAsync(query);
            if (cli.Has("json"))
            {
                WriteJson(items);
                return 0;
            }

            WriteTable(
                new[] { "时间", "值" },
                items.Select(i => new[] { i.Timestamp.LocalDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), i.Value ?? string.Empty }));
            return 0;
        }

        private static int Miio2MiotCommand(CommandLine cli)
        {
            var model = cli.Require("model");
            var config = Miio2MiotRegistry.Get(model);
            if (config is null)
            {
                Console.Error.WriteLine($"✗ 型号 {model} 没有 miio2miot 适配规则");
                return 1;
            }

            var adapter = new Miio2Miot(config);

            if (cli.Get("prop") is { } propKey)
            {
                if (!config.Specs.TryGetValue(propKey, out var spec))
                {
                    Console.Error.WriteLine($"✗ {model} 里没有 {propKey}");
                    return 1;
                }

                WriteJson(new
                {
                    model,
                    key = propKey,
                    prop = spec.Prop,
                    setter = spec.Setter ?? (spec.SetterFromProp ? $"set_{spec.Prop}" : null),
                    format = spec.Format,
                    template = spec.Template,
                    set_template = spec.SetTemplate,
                    dict = spec.Dict,
                    value_ratio = spec.ValueRatio,
                    set_callback = spec.CallbackParamIndex,
                });
                return 0;
            }

            if (cli.Has("json"))
            {
                WriteJson(new
                {
                    model,
                    extend_model = config.ExtendModel,
                    without_props = config.WithoutProps,
                    ignore_result = config.IgnoreResult,
                    chunk_properties = config.ChunkProperties,
                    miio_props = adapter.MiioProps,
                    miio_template = config.MiioTemplate,
                    entity_attrs = config.EntityAttrs.Count > 0 ? config.EntityAttrs : config.EntityAttrMap.Keys,
                    commands = config.Commands.Select(c => new
                    {
                        method = c.Method,
                        @params = c.Params,
                        values = c.Values,
                        template = c.Template,
                        delay = c.Delay,
                    }),
                    miio_specs = config.Specs.ToDictionary(
                        kv => kv.Key,
                        kv => new
                        {
                            prop = kv.Value.Prop,
                            setter = kv.Value.Setter ?? (kv.Value.SetterFromProp ? $"set_{kv.Value.Prop}" : null),
                            format = kv.Value.Format,
                        }),
                });
                return 0;
            }

            Console.WriteLine($"型号：{model}");
            if (config.ExtendModel is { } parent)
            {
                Console.WriteLine($"继承：{parent}");
            }

            Console.WriteLine($"miIO 属性（{adapter.MiioProps.Count}）：{string.Join(", ", adapter.MiioProps)}");
            Console.WriteLine($"MIoT 映射（{config.Specs.Count}）：");
            WriteTable(
                new[] { "键", "miIO 属性", "写方法", "转换" },
                config.Specs.Select(kv => new[]
                {
                    kv.Key,
                    kv.Value.Prop ?? "-",
                    kv.Value.Setter ?? (kv.Value.SetterFromProp ? $"set_{kv.Value.Prop}" : "-"),
                    kv.Value.Format ?? (kv.Value.SetTemplate is not null ? "template" : "-"),
                }));
            return 0;
        }

        private static int CustomizeCommand(CommandLine cli)
        {
            var model = cli.Require("model");
            var customize = DeviceCustomizes.Get(model);
            if (customize is null)
            {
                Console.Error.WriteLine($"✗ 型号 {model} 没有内置定制项");
                return 1;
            }

            if (cli.Has("json"))
            {
                WriteJson(new
                {
                    model,
                    matched = customize.Pattern,
                    values = customize.Values,
                });
                return 0;
            }

            Console.WriteLine($"型号：{model}");
            Console.WriteLine($"匹配链：{string.Join(" ← ", customize.Sources)}");
            foreach (var (key, value) in customize.Values)
            {
                Console.WriteLine($"  {key} = {FormatValue(value)}");
            }

            return 0;

            static string FormatValue(object? value) => value switch
            {
                null => "null",
                string s => s,
                bool b => b ? "true" : "false",
                long or int or double => value.ToString() ?? string.Empty,
                _ => JsonSerializer.Serialize(value, JsonDefaults.Compact),
            };
        }

        private static int TranslateCommand(CommandLine cli)
        {
            var text = cli.Positional.Count > 1
                ? string.Join(' ', cli.Positional.Skip(1))
                : cli.Require("text");
            var language = cli.Get("lang") ?? "zh";
            var scopes = new List<string>();
            if (cli.Get("service") is { } service)
            {
                scopes.Add(service);
            }

            if (cli.Get("prop") is { } property)
            {
                scopes.Add(property);
            }

            var translated = MiTranslations.Translate(text, language, scopes.ToArray());
            Console.WriteLine(translated);
            return 0;
        }

        private static async Task<int> McpAsync(CommandLine cli)
        {
            using var context = new MijiaMcpContext(
                cli.Get("p", "auth-path") ?? AuthStore.DefaultPath);
            var server = new McpServer(() => MijiaTools.Create(context));
            await server.RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput());
            return 0;
        }

        private static async Task<int> CentralAsync(CommandLine cli)
        {
            var sub = cli.Positional.Count > 1 ? cli.Positional[1] : string.Empty;

            return sub switch
            {
                "discover" or "find" => await CentralDiscoverAsync(cli),
                "cert" or "certificate" => await CentralCertAsync(cli),
                "devlist" or "devices" => await CentralDevicesAsync(cli),
                "actions" or "scenes" => await CentralActionsAsync(cli),
                "run" => await CentralRunAsync(cli),
                _ => throw new ArgumentException("用法：mihome central discover|cert|devlist|actions|run"),
            };
        }

        private static async Task<int> CentralDiscoverAsync(CommandLine cli)
        {
            var seconds = Math.Max(1, cli.GetInt("timeout") ?? 5);
            var services = await MipsDiscovery.DiscoverAsync(TimeSpan.FromSeconds(seconds));

            if (cli.Has("json"))
            {
                WriteJson(services);
                return 0;
            }

            if (services.Count == 0)
            {
                Console.WriteLine($"未发现中枢网关（等待 {seconds}s）。");
                Console.WriteLine("请确认网关已升级到支持本地 MQTT 的固件，且与本机处于同一局域网。");
                return 0;
            }

            WriteTable(
                new[] { "地址", "端口", "group id", "网关 did", "角色", "本地 MQTT", "可用" },
                services.Select(s => new[]
                {
                    s.Address,
                    s.Port.ToString(CultureInfo.InvariantCulture),
                    s.GroupId,
                    s.Did,
                    s.Role.ToString(CultureInfo.InvariantCulture),
                    s.SuiteMqtt ? "是" : "否",
                    s.IsUsable ? "✓" : "-",
                }));

            Console.WriteLine($"共发现 {services.Count} 个中枢网关服务");
            return 0;
        }

        private static async Task<int> CentralCertAsync(CommandLine cli)
        {
            using var client = CreateClient(cli);
            var uid = cli.Get("uid") ?? client.AuthData.UserId;
            if (string.IsNullOrWhiteSpace(uid))
            {
                throw new ArgumentException("缺少 uid：请用 --uid 指定，或先 mihome login 扫码登录以便从凭据中读取");
            }

            var cloudServer = cli.Get("cloud") ?? "cn";
            var authPath = cli.Get("p", "auth-path");
            var store = new MipsCertificateStore(cli.Get("dir"), uid, cloudServer);
            var virtualDid = cli.Get("vdid") ?? MipsIdentity.GetOrCreateVirtualDid(authPath);

            Console.WriteLine($"证书目录：{store.DirectoryPath}");
            Console.WriteLine($"虚拟 did：{virtualDid}");
            Console.WriteLine($"证书 CN：{MipsCertificateStore.BuildCommonName(uid, virtualDid)}");

            store.EnsureCaFile();
            var key = store.EnsureKey();
            var csr = store.GenerateCsr(key, uid, virtualDid);

            using var oauth = new MiOAuthClient(
                new MiOAuthOptions { CloudServer = cloudServer },
                new AuthStore(authPath));

            Console.WriteLine("正在向云端申请客户端证书…");
            var certificate = await oauth.GetCentralCertificateAsync(csr).ConfigureAwait(false);
            store.SaveCertificate(certificate);

            Console.WriteLine($"✓ 证书已保存：{store.CertFile}");
            if (store.RemainingValidity() is { } remaining)
            {
                Console.WriteLine($"  有效期剩余 {remaining.TotalDays:0.#} 天");
            }

            Console.WriteLine();
            Console.WriteLine("下一步：mihome central devlist   # 连接网关并读取设备列表");
            return 0;
        }

        private static async Task<int> CentralDevicesAsync(CommandLine cli)
        {
            using var client = CreateClient(cli);
            await using var channel = new CentralMqttChannel(ResolveCentralOptions(cli, client));

            if (cli.Has("debug"))
            {
                channel.Log = message => Console.Error.WriteLine($"  · {message}");
            }

            var devices = await channel.RefreshDeviceListAsync().ConfigureAwait(false);

            if (cli.Has("json"))
            {
                WriteJson(new
                {
                    endpoint = channel.Endpoint,
                    group_id = channel.GroupId,
                    virtual_did = channel.VirtualDid,
                    devices,
                });
                return 0;
            }

            Console.WriteLine($"网关：{channel.Endpoint}  group={channel.GroupId ?? "-"}");

            if (devices.Count == 0)
            {
                Console.WriteLine("网关未上报任何设备。");
                return 0;
            }

            WriteTable(
                new[] { "名称", "did", "型号", "在线", "推送" },
                devices.Select(d => new[]
                {
                    d.Name ?? "-",
                    d.Did,
                    d.Model ?? "-",
                    d.Online ? "✓" : "-",
                    d.PushAvailable ? "✓" : "-",
                }));

            Console.WriteLine($"共 {devices.Count} 台设备");
            return 0;
        }

        private static async Task<int> CentralActionsAsync(CommandLine cli)
        {
            using var client = CreateClient(cli);
            await using var channel = new CentralMqttChannel(ResolveCentralOptions(cli, client));

            if (cli.Has("debug"))
            {
                channel.Log = message => Console.Error.WriteLine($"  · {message}");
            }

            var ids = await channel.GetActionGroupsAsync().ConfigureAwait(false);

            // 网关只存 id，名称要回云端目录取
            var names = new Dictionary<string, string?>(StringComparer.Ordinal);
            try
            {
                foreach (var scene in await client.GetScenesListAsync())
                {
                    if (scene.SceneId is { } id)
                    {
                        names[id] = scene.Name;
                    }
                }
            }
            catch (MiHomeException ex)
            {
                Console.Error.WriteLine($"! 未能从云端取到场景名称：{ex.Message}");
            }

            if (cli.Has("json"))
            {
                WriteJson(new
                {
                    endpoint = channel.Endpoint,
                    group_id = channel.GroupId,
                    action_groups = ids.Select(id => new { id, name = names.GetValueOrDefault(id) }),
                });
                return 0;
            }

            if (ids.Count == 0)
            {
                Console.WriteLine("网关本地没有保存任何米家场景。");
                Console.WriteLine("请先在米家 App 里创建手动场景，并让网关同步一次。");
                return 0;
            }

            WriteTable(
                new[] { "名称", "场景 id" },
                ids.Select(id => new[] { names.GetValueOrDefault(id) ?? "-", id }));

            Console.WriteLine($"共 {ids.Count} 个本地场景");
            return 0;
        }

        private static async Task<int> CentralRunAsync(CommandLine cli)
        {
            var key = cli.Positional.Count > 2
                ? cli.Positional[2]
                : cli.Get("scene", "name", "id")
                  ?? throw new ArgumentException("用法：mihome central run <场景id|场景名>");

            using var client = CreateClient(cli);
            await using var channel = new CentralMqttChannel(ResolveCentralOptions(cli, client));

            if (cli.Has("debug"))
            {
                channel.Log = message => Console.Error.WriteLine($"  · {message}");
            }

            var service = new MijiaSceneService(new CloudSceneCatalog(client), channel);
            var result = await service.RunAsync(key, cli.Get("home-id", "home_id"), preferLocal: true)
                .ConfigureAwait(false);

            if (cli.Has("json"))
            {
                WriteJson(result);
            }
            else if (result.Success)
            {
                Console.WriteLine($"✓ 已执行场景 {result.SceneName ?? result.SceneId}（{Describe(result.Channel)}）");
            }
            else
            {
                Console.Error.WriteLine($"✗ 执行场景失败：{result.Message}");
            }

            return result.Success ? 0 : 1;
        }

        private static async Task<int> SceneAsync(CommandLine cli)
        {
            var sub = cli.Positional.Count > 1 ? cli.Positional[1] : "list";

            return sub switch
            {
                "list" or "ls" => await SceneListAsync(cli),
                "run" or "exec" => await SceneRunAsync(cli),
                _ => throw new ArgumentException("用法：mihome scene list|run"),
            };
        }

        private static async Task<int> SceneListAsync(CommandLine cli)
        {
            using var client = CreateClient(cli);
            await using var central = cli.Has("central")
                ? new CentralMqttChannel(ResolveCentralOptions(cli, client))
                : null;

            var service = new MijiaSceneService(new CloudSceneCatalog(client), central);
            if (cli.Has("debug"))
            {
                service.Log = message => Console.Error.WriteLine($"  · {message}");
            }

            var scenes = await service.ListAsync(cli.Get("home-id", "home_id")).ConfigureAwait(false);

            if (cli.Has("json"))
            {
                WriteJson(scenes);
                return 0;
            }

            if (scenes.Count == 0)
            {
                Console.WriteLine("没有手动场景。");
                return 0;
            }

            WriteTable(
                new[] { "名称", "场景 id", "本地" },
                scenes.Select(scene => new[]
                {
                    scene.Name ?? "-",
                    scene.Id,
                    scene.Local ? "✓" : "-",
                }));

            var local = scenes.Count(scene => scene.Local);
            Console.WriteLine(central is null
                ? $"共 {scenes.Count} 个场景（未连接中枢网关，本地列不可用）"
                : $"共 {scenes.Count} 个场景，其中 {local} 个可本地执行");
            return 0;
        }

        private static async Task<int> SceneRunAsync(CommandLine cli)
        {
            var key = cli.Positional.Count > 2
                ? cli.Positional[2]
                : cli.Get("scene", "name", "id")
                  ?? throw new ArgumentException("用法：mihome scene run <场景名|id>");

            using var client = CreateClient(cli);
            await using var central = cli.Has("central")
                ? new CentralMqttChannel(ResolveCentralOptions(cli, client))
                : null;

            var service = new MijiaSceneService(new CloudSceneCatalog(client), central);
            if (cli.Has("debug"))
            {
                service.Log = message => Console.Error.WriteLine($"  · {message}");
            }

            var result = await service
                .RunAsync(key, cli.Get("home-id", "home_id"), preferLocal: central is not null)
                .ConfigureAwait(false);

            if (cli.Has("json"))
            {
                WriteJson(result);
            }
            else if (result.Success)
            {
                Console.WriteLine($"✓ 已执行场景 {result.SceneName ?? result.SceneId}（{Describe(result.Channel)}）");
            }
            else
            {
                Console.Error.WriteLine($"✗ 执行场景失败：{result.Message}");
            }

            return result.Success ? 0 : 1;
        }

        private static string Describe(ChannelKind? kind) => kind switch
        {
            ChannelKind.CentralMqtt => "本地",
            ChannelKind.LanMiio => "局域网",
            ChannelKind.CloudHttp => "云端",
            ChannelKind.CloudMqtt => "云推送",
            _ => "未知通道",
        };

        private static CentralMipsOptions ResolveCentralOptions(CommandLine cli, MijiaApiClient client)
        {
            var uid = cli.Get("uid") ?? client.AuthData.UserId;
            if (string.IsNullOrWhiteSpace(uid))
            {
                throw new ArgumentException("使用中枢网关需要账号 uid：请用 --uid 指定，或先 mihome login 扫码登录");
            }

            return new CentralMipsOptions
            {
                Uid = uid,
                CloudServer = cli.Get("cloud") ?? "cn",
                VirtualDid = cli.Get("vdid"),
                AuthFilePath = cli.Get("p", "auth-path"),
                CertDirectory = cli.Get("dir"),
                CaFilePath = cli.Get("ca"),
                Host = cli.Get("host"),
                Port = cli.GetInt("port") ?? CentralMqttChannel.DefaultPort,
                GroupId = cli.Get("group"),
                AllowUntrustedServerCertificate = cli.Has("insecure"),
            };
        }

        private static async Task<int> DoctorAsync(CommandLine cli)
        {
            var seconds = Math.Max(1, cli.GetInt("timeout") ?? 2);
            var store = new AuthStore(cli.Get("p", "auth-path"));
            var auth = store.Load();
            var rows = new List<string[]>();

            // 1) 凭据
            var authStatus = "缺失";
            var authDetail = $"未找到 {store.FilePath}，运行 mihome login 扫码登录";

            if (auth is not null)
            {
                authStatus = auth.IsComplete ? "存在" : "不完整";
                authDetail = DescribeExpiry(auth);

                if (cli.Has("online"))
                {
                    using var client = CreateClient(cli);
                    try
                    {
                        var available = await client.IsAvailableAsync();
                        authStatus = available ? "可用" : "已失效";
                        authDetail = available
                            ? authDetail
                            : "已失效，运行 mihome login 重新扫码";
                    }
                    catch (MiHomeException ex)
                    {
                        authStatus = "不可用";
                        authDetail = ex.Message;
                    }
                }
                else
                {
                    authDetail += "（未验证网络，加 --online 实测）";
                }
            }

            rows.Add(new[] { "凭据", authStatus, authDetail });

            // 2) 规格缓存
            var cacheDir = MiotSpecClient.DefaultCacheDirectory;
            var cached = Directory.Exists(cacheDir)
                ? Directory.EnumerateFiles(cacheDir, "*.json").Count()
                : 0;
            rows.Add(new[]
            {
                "规格缓存",
                cached > 0 ? "已缓存" : "空",
                cached > 0 ? $"{cached} 份（{cacheDir}）" : $"尚无缓存，首次读取设备时会自动下载（{cacheDir}）",
            });

            // 3) 局域网发现
            var lanDevices = (await MiioDiscovery.DiscoverAsync(TimeSpan.FromSeconds(seconds))).ToList();
            rows.Add(new[]
            {
                "局域网",
                lanDevices.Count > 0 ? $"发现 {lanDevices.Count} 台" : "未发现",
                lanDevices.Count > 0
                    ? $"其中 {lanDevices.Count(d => d.Token is not null)} 台直接返回 token，可用 --lan 直连"
                    : $"等待 {seconds}s 无响应；确认设备与主机同网段（跨 VLAN 或开启 AP 隔离时不可用）",
            });

            // 4) 中枢网关
            var uid = cli.Get("uid") ?? auth?.UserId;
            CentralDiagnosis? central = null;
            if (cli.Has("no-central"))
            {
                rows.Add(new[] { "中枢网关", "跳过", "--no-central" });
            }
            else if (string.IsNullOrWhiteSpace(uid))
            {
                rows.Add(new[] { "中枢网关", "无法检查", "缺少账号 uid，先 mihome login 或用 --uid 指定" });
            }
            else
            {
                central = await CentralDiagnostics.CheckAsync(
                    new CentralMipsOptions
                    {
                        Uid = uid,
                        AuthFilePath = cli.Get("p", "auth-path"),
                        CertDirectory = cli.Get("dir"),
                        Host = cli.Get("host"),
                        Port = cli.GetInt("port") ?? CentralMqttChannel.DefaultPort,
                        GroupId = cli.Get("group"),
                        AllowUntrustedServerCertificate = cli.Has("insecure"),
                        DiscoveryTimeout = TimeSpan.FromSeconds(seconds),
                    },
                    connect: cli.Has("online") || cli.Get("host") is not null);

                rows.Add(new[]
                {
                    "中枢网关",
                    central.Connected ? "可用" : central.CertificateReady ? "不可用" : "未配置",
                    central.Summary,
                });
            }

            if (cli.Has("json"))
            {
                WriteJson(new
                {
                    auth = new
                    {
                        path = store.FilePath,
                        exists = auth is not null,
                        status = authStatus,
                        detail = authDetail,
                        uid = auth?.UserId,
                        expires_at = auth?.ExpiresAt,
                    },
                    spec_cache = new { directory = cacheDir, count = cached },
                    lan = lanDevices.Select(d => new
                    {
                        device_id = d.DeviceId == 0 ? null : d.DeviceId.ToString(CultureInfo.InvariantCulture),
                        address = d.Address.ToString(),
                        port = d.Port,
                        name = d.Name,
                        model = d.Model,
                        has_token = d.Token is not null,
                    }),
                    central = central is null ? null : new
                    {
                        certificate_ready = central.CertificateReady,
                        certificate_directory = central.CertificateDirectory,
                        remaining_days = central.RemainingValidity?.TotalDays,
                        ca_ready = central.CaReady,
                        gateways = central.Gateways.Select(g => new
                        {
                            name = g.Name,
                            address = g.Address,
                            port = g.Port,
                            did = g.Did,
                            group_id = g.GroupId,
                            role = g.Role,
                            suite_mqtt = g.SuiteMqtt,
                            usable = g.IsUsable,
                        }),
                        endpoint = central.Endpoint,
                        connected = central.Connected,
                        device_count = central.DeviceCount,
                        error = central.Error,
                        summary = central.Summary,
                    },
                });

                return 0;
            }

            Console.WriteLine("米家连通性自检\n");
            WriteTable(new[] { "检查项", "状态", "说明" }, rows);

            if (central is { Connected: false, CertificateReady: true, Error: null })
            {
                Console.WriteLine("\n提示：证书已就绪，加 --online 可实际连接网关验证证书是否被接受。");
            }

            return 0;
        }

        private static string DescribeExpiry(MiAuthData auth)
            => auth.ExpiresAt is { } expires
                ? $"有效期至 {expires.ToLocalTime():yyyy-MM-dd HH:mm}"
                : "无过期信息";

        private static async Task<int> DiscoverAsync(CommandLine cli)
        {
            var seconds = Math.Max(1, cli.GetInt("timeout") ?? 5);
            var timeout = TimeSpan.FromSeconds(seconds);
            var devices = new List<DiscoveredMiioDevice>();

            devices.AddRange(await MiioDiscovery.DiscoverAsync(timeout));

            if (cli.Has("mdns"))
            {
                foreach (var device in await MiioDiscovery.DiscoverMdnsAsync(timeout))
                {
                    if (devices.All(d => d.Address != device.Address))
                    {
                        devices.Add(device);
                    }
                }
            }

            if (cli.Has("json"))
            {
                WriteJson(devices);
                return 0;
            }

            if (devices.Count == 0)
            {
                Console.WriteLine($"未发现设备（等待 {seconds}s）。请确认设备与本机处于同一局域网且已联网。");
                return 0;
            }

            WriteTable(
                new[] { "设备 ID", "地址", "名称", "型号", "token" },
                devices.Select(d => new[]
                {
                    d.DeviceId == 0 ? "-" : d.DeviceId.ToString(CultureInfo.InvariantCulture),
                    $"{d.Address}:{d.Port}",
                    d.Name ?? "-",
                    d.Model ?? "-",
                    d.Token ?? "未知（已绑定）",
                }));

            Console.WriteLine($"共发现 {devices.Count} 台设备");
            if (devices.Any(d => d.Token is null))
            {
                Console.WriteLine("提示：已绑定账号的设备不会在握手中回传 token，可用 `mihome get --device <名称> --lan` 让库自动从云端取 token 后走局域网。");
            }

            return 0;
        }

        private static async Task<int> LocalAsync(CommandLine cli)
        {
            var sub = cli.Positional.Count > 1 ? cli.Positional[1] : string.Empty;
            var host = cli.Require("host", "h");
            var token = cli.Require("token", "t");
            var client = new MiioClient(host, token, timeout: TimeSpan.FromSeconds(cli.GetInt("timeout") ?? 3));

            if (cli.Has("debug"))
            {
                client.Log = message => Console.Error.WriteLine($"  · {message}");
            }

            switch (sub)
            {
                case "info":
                {
                    var info = await client.InfoAsync();
                    if (info is null)
                    {
                        Console.Error.WriteLine("✗ 设备无响应（IP / token 是否正确？设备是否在同一局域网？）");
                        return 1;
                    }

                    if (cli.Has("json"))
                    {
                        WriteJson(info);
                    }
                    else
                    {
                        foreach (var (key, value) in info)
                        {
                            Console.WriteLine($"{key} = {value?.ToString()}");
                        }
                    }

                    return 0;
                }

                case "get":
                {
                    var did = cli.Require("did");
                    var siid = cli.GetInt("siid") ?? throw new ArgumentException("缺少参数 --siid");
                    var piid = cli.GetInt("piid") ?? throw new ArgumentException("缺少参数 --piid");

                    var results = await client.GetPropertiesAsync(did, new[] { (siid, piid) });
                    foreach (var result in results)
                    {
                        Console.WriteLine($"siid={result.Siid} piid={result.Piid} code={result.Code} value={Format(result.Value)}");
                    }

                    return 0;
                }

                case "set":
                {
                    var did = cli.Require("did");
                    var siid = cli.GetInt("siid") ?? throw new ArgumentException("缺少参数 --siid");
                    var piid = cli.GetInt("piid") ?? throw new ArgumentException("缺少参数 --piid");
                    var raw = cli.Require("value", "v");

                    await client.SetPropertyAsync(did, siid, piid, ParseScalar(raw));
                    Console.WriteLine($"已写入 siid={siid} piid={piid} value={raw}");
                    return 0;
                }

                case "action":
                {
                    var did = cli.Require("did");
                    var siid = cli.GetInt("siid") ?? throw new ArgumentException("缺少参数 --siid");
                    var aiid = cli.GetInt("aiid") ?? throw new ArgumentException("缺少参数 --aiid");

                    await client.RunActionAsync(did, siid, aiid, ParseArguments(cli.Get("value", "v")));
                    Console.WriteLine($"已执行 siid={siid} aiid={aiid}");
                    return 0;
                }

                default:
                    throw new ArgumentException("用法：mihome local info|get|set|action --host <ip> --token <hex> ...");
            }
        }

        private static MiOAuthClient CreateOAuthClient(CommandLine cli, MijiaApiClient client)
            => new(
                new MiOAuthOptions { CloudServer = client.Region.ToLowerInvariant() },
                new AuthStore(cli.Get("p", "auth-path")));

        private static async Task<int> OAuthLoginAsync(CommandLine cli)
        {
            using var client = CreateClient(cli);
            using var oauth = CreateOAuthClient(cli, client);

            if (cli.Has("status"))
            {
                if (oauth.Token is not { } current)
                {
                    Console.WriteLine("尚未完成 OAuth 授权。运行 `mihome login --oauth` 开始授权。");
                    return 1;
                }

                Console.WriteLine($"已授权：{current}");
                Console.WriteLine($"有效期至：{current.ExpiresAt.LocalDateTime:yyyy-MM-dd HH:mm}");
                Console.WriteLine($"凭据文件：{oauth.AuthFilePath}");
                return 0;
            }

            var url = oauth.BuildAuthorizeUrl();
            Console.WriteLine("云 MQTT 推送需要一次 OAuth2 授权。\n");
            Console.WriteLine("1) 在浏览器打开以下链接并登录米家账号：\n");
            Console.WriteLine(url);
            Console.WriteLine();
            Console.WriteLine($"2) 登录后会跳转到 {oauth.Options.RedirectUri}（页面打不开是正常的），");
            Console.WriteLine("   把浏览器地址栏的完整地址复制回来即可。\n");

            var input = cli.Get("redirect", "code");
            if (string.IsNullOrWhiteSpace(input))
            {
                Console.Write("粘贴回调地址（或授权码）：");
                input = Console.ReadLine();
            }

            var code = MiOAuthClient.ExtractCode(input)
                ?? throw new ArgumentException("没有从输入中识别到授权码，请粘贴包含 code= 的完整地址");

            var token = await oauth.ExchangeCodeAsync(code);
            Console.WriteLine($"\n✓ 授权成功，令牌有效期至 {token.ExpiresAt.LocalDateTime:yyyy-MM-dd HH:mm}");
            Console.WriteLine($"  凭据已保存：{oauth.AuthFilePath}");
            Console.WriteLine("  下一步：mihome watch --device <名称> 订阅设备推送");
            return 0;
        }

        private static async Task<int> WatchAsync(CommandLine cli)
        {
            if (cli.Has("central"))
            {
                return await WatchCentralAsync(cli);
            }

            var seconds = cli.GetInt("seconds") ?? cli.GetInt("timeout") ?? 0;
            var json = cli.Has("json");

            using var client = CreateClient(cli);
            var device = await ResolveDeviceAsync(client, cli);
            using var oauth = CreateOAuthClient(cli, client);

            if (!oauth.HasToken)
            {
                Console.Error.WriteLine("✗ 尚未完成 OAuth 授权，请先运行：mihome login --oauth");
                return 1;
            }

            await using var mqtt = new CloudMqttChannel(oauth);
            if (cli.Has("debug"))
            {
                mqtt.Log = message => Console.Error.WriteLine($"  · {message}");
            }

            var names = new Dictionary<(int Siid, int Piid), string>();
            foreach (var property in device.Spec.Properties)
            {
                names[(property.Service.Iid, property.Iid)] = property.Name;
            }

            using var done = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                done.Cancel();
            };

            if (seconds > 0)
            {
                done.CancelAfter(TimeSpan.FromSeconds(seconds));
            }

            using var subscription = mqtt.Events.Subscribe(new CallbackObserver<DeviceEvent>(notification =>
            {
                var label = names.TryGetValue((notification.Siid, notification.Piid), out var name)
                    ? name
                    : $"{notification.Siid}.{notification.Piid}";

                if (json)
                {
                    WriteJson(new
                    {
                        did = notification.Did,
                        kind = notification.Kind.ToString(),
                        siid = notification.Siid,
                        piid = notification.Piid,
                        name = label,
                        value = notification.Value,
                        arguments = notification.Arguments,
                        timestamp = notification.Timestamp,
                    });
                    return;
                }

                var time = notification.Timestamp.LocalDateTime.ToString("HH:mm:ss");
                switch (notification.Kind)
                {
                    case DeviceEventKind.PropertyChanged:
                        Console.WriteLine($"{time}  {label} = {Format(notification.Value)}");
                        break;
                    case DeviceEventKind.Event:
                        var arguments = notification.Arguments is null
                            ? "-"
                            : "[" + string.Join(", ", notification.Arguments.Select(Format)) + "]";
                        Console.WriteLine($"{time}  事件 {label} {arguments}");
                        break;
                    default:
                        Console.WriteLine($"{time}  {(notification.Kind == DeviceEventKind.Online ? "设备上线" : "设备离线")}");
                        break;
                }
            }));

            await mqtt.SubscribeAsync(device.Did, done.Token);
            Console.Error.WriteLine(
                $"已订阅 {device.Name}（{device.Did}），等待推送… {(seconds > 0 ? $"{seconds}s 后退出" : "Ctrl+C 退出")}");

            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, done.Token);
            }
            catch (OperationCanceledException)
            {
                // 到时或 Ctrl+C
            }

            Console.Error.WriteLine("已停止订阅。");
            return 0;
        }

        /// <summary>订阅中枢网关的本地推送（断网也收得到）。</summary>
        private static async Task<int> WatchCentralAsync(CommandLine cli)
        {
            var seconds = cli.GetInt("seconds") ?? cli.GetInt("timeout") ?? 0;
            var json = cli.Has("json");

            using var client = CreateClient(cli);
            await using var channel = new CentralMqttChannel(ResolveCentralOptions(cli, client));
            if (cli.Has("debug"))
            {
                channel.Log = message => Console.Error.WriteLine($"  · {message}");
            }

            var labels = new Dictionary<(string Did, int Siid, int Piid), string>();
            var deviceNames = new Dictionary<string, string>(StringComparer.Ordinal);

            var single = cli.Get("did") ?? cli.Get("device", "dev-name", "dev_name");
            if (!string.IsNullOrWhiteSpace(single))
            {
                // 只订阅一台：借云端规格把 siid.piid 翻成可读的属性名
                var device = await ResolveDeviceCoreAsync(client, cli);
                deviceNames[device.Did] = device.Name;
                foreach (var property in device.Spec.Properties)
                {
                    labels[(device.Did, property.Service.Iid, property.Iid)] = property.Name;
                }

                await channel.SubscribeAsync(device.Did).ConfigureAwait(false);
            }
            else
            {
                // 不指定设备：订阅网关下挂的全部设备
                foreach (var device in await channel.RefreshDeviceListAsync().ConfigureAwait(false))
                {
                    deviceNames[device.Did] = device.Name ?? device.Model ?? device.Did;
                    await channel.SubscribeAsync(device.Did).ConfigureAwait(false);
                }
            }

            using var done = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                done.Cancel();
            };

            if (seconds > 0)
            {
                done.CancelAfter(TimeSpan.FromSeconds(seconds));
            }

            var showDevice = deviceNames.Count != 1;

            using var subscription = channel.Events.Subscribe(new CallbackObserver<DeviceEvent>(notification =>
            {
                var label = labels.TryGetValue((notification.Did, notification.Siid, notification.Piid), out var name)
                    ? name
                    : $"{notification.Siid}.{notification.Piid}";
                var who = deviceNames.TryGetValue(notification.Did, out var deviceName)
                    ? deviceName
                    : notification.Did;

                if (json)
                {
                    WriteJson(new
                    {
                        did = notification.Did,
                        device = who,
                        kind = notification.Kind.ToString(),
                        siid = notification.Siid,
                        piid = notification.Piid,
                        name = label,
                        value = notification.Value,
                        arguments = notification.Arguments,
                        timestamp = notification.Timestamp,
                        channel = "central",
                    });
                    return;
                }

                var time = notification.Timestamp.LocalDateTime.ToString("HH:mm:ss");
                var prefix = $"{time}  {(showDevice ? who + "  " : string.Empty)}";

                switch (notification.Kind)
                {
                    case DeviceEventKind.PropertyChanged:
                        Console.WriteLine($"{prefix}{label} = {Format(notification.Value)}");
                        break;
                    case DeviceEventKind.Event:
                        var arguments = notification.Arguments is null
                            ? "-"
                            : "[" + string.Join(", ", notification.Arguments.Select(Format)) + "]";
                        Console.WriteLine($"{prefix}事件 {label} {arguments}");
                        break;
                    default:
                        Console.WriteLine($"{prefix}{(notification.Kind == DeviceEventKind.Online ? "设备上线" : "设备离线")}");
                        break;
                }
            }));

            Console.Error.WriteLine(deviceNames.Count == 0
                ? "网关未上报设备，等待广播…"
                : $"已订阅 {(showDevice ? $"{deviceNames.Count} 台设备" : deviceNames.Values.First())}（本地 MQTT），" +
                  $"等待推送… {(seconds > 0 ? $"{seconds}s 后退出" : "Ctrl+C 退出")}");

            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, done.Token);
            }
            catch (OperationCanceledException)
            {
                // 到时或 Ctrl+C
            }

            Console.Error.WriteLine("已停止订阅。");
            return 0;
        }

        private static async Task<MijiaDevice> ResolveDeviceAsync(MijiaApiClient client, CommandLine cli)
        {
            var device = await ResolveDeviceCoreAsync(client, cli).ConfigureAwait(false);

            if (cli.Has("central") || cli.Has("lan"))
            {
                var router = new MiChannelRouter();

                if (cli.Has("central"))
                {
                    // 该通道随进程存活，交给设备门面持续使用，故此处不释放
                    var central = new CentralMqttChannel(ResolveCentralOptions(cli, client));
                    if (cli.Has("debug"))
                    {
                        central.Log = message => Console.Error.WriteLine($"  · {message}");
                    }

                    try
                    {
                        await central.RefreshDeviceListAsync().ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is MiHomeException or OperationCanceledException)
                    {
                        Console.Error.WriteLine($"! 中枢网关不可用，将使用其它通道：{ex.Message}");
                    }

                    router.Add(central);
                }

                if (cli.Has("lan"))
                {
                    var lan = new LanMiioChannel();
                    if (LanMiioChannel.GetLocalIp(device.Info) is { } ip && LanMiioChannel.GetToken(device.Info) is { } token)
                    {
                        lan.Add(device.Did, ip, token);
                    }

                    router.Add(lan);
                }

                router.Add(new CloudHttpChannel(client));
                if (cli.Has("debug"))
                {
                    router.Log = message => Console.Error.WriteLine($"  · {message}");
                }

                device.WithRouter(router);
            }

            return device;
        }

        /// <summary>只解析设备门面，不装配通道路由（供本地订阅等已有通道的场景使用）。</summary>
        private static async Task<MijiaDevice> ResolveDeviceCoreAsync(MijiaApiClient client, CommandLine cli)
        {
            var delay = cli.GetInt("delay") ?? 500;
            var sleep = TimeSpan.FromMilliseconds(Math.Max(0, delay));

            if (cli.Get("did") is { } did)
            {
                return await MijiaDevice.CreateAsync(client, did: did, sleepBetweenRequests: sleep).ConfigureAwait(false);
            }

            var key = cli.Require("device", "dev-name", "dev_name");
            try
            {
                return await MijiaDevice.CreateAsync(client, name: key, sleepBetweenRequests: sleep).ConfigureAwait(false);
            }
            catch (DeviceNotFoundException) when (key.All(char.IsDigit))
            {
                return await MijiaDevice.CreateAsync(client, did: key, sleepBetweenRequests: sleep).ConfigureAwait(false);
            }
        }

        private static IReadOnlyList<object?>? ParseArguments(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            var text = raw!.Trim();
            if (text.StartsWith('['))
            {
                if (JsonNode.Parse(text) is not JsonArray array)
                {
                    throw new ArgumentException($"--value 需要 JSON 数组：{raw}");
                }

                return array.Select(JsonClr.ToClr).ToList();
            }

            return new[] { ParseScalar(text) };
        }

        private static object? ParseScalar(string raw)
        {
            var text = raw.Trim();
            if (bool.TryParse(text, out var boolean))
            {
                return boolean;
            }

            if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer))
            {
                return integer;
            }

            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var real))
            {
                return real;
            }

            return raw;
        }

        private static string Format(object? value) => value switch
        {
            null => "null",
            bool b => b ? "true" : "false",
            object[] array => "[" + string.Join(", ", array.Select(Format)) + "]",
            Dictionary<string, object?> map => "{" + string.Join(", ", map.Select(kv => $"{kv.Key}={Format(kv.Value)}")) + "}",
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
        };

        private static void PrintQr(string text)
        {
            using var generator = new QRCodeGenerator();
            using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
            var matrix = data.ModuleMatrix;
            const string dark = "  ";
            const string light = "██";

            var border = new string('█', (matrix.Count + 4) * 2);
            Console.WriteLine(border);
            foreach (var row in matrix)
            {
                var sb = new StringBuilder("██");
                for (var x = 0; x < row.Length; x++)
                {
                    sb.Append(row[x] ? light : dark);
                }

                sb.Append("██");
                Console.WriteLine(sb.ToString());
            }

            Console.WriteLine(border);
        }

        private static void SaveQrPng(string text, string path)
        {
            using var generator = new QRCodeGenerator();
            using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
            var png = new PngByteQRCode(data).GetGraphic(10);
            var directory = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllBytes(path, png);
        }

        private static void WriteJson(object value)
            => Console.WriteLine(JsonSerializer.Serialize(value, new JsonSerializerOptions(JsonDefaults.Pretty)));

        private static void WriteTable(string[] headers, IEnumerable<string[]> rows)
        {
            var data = rows.ToList();
            var widths = headers.Select((h, i) => Math.Max(DisplayWidth(h), data.Count == 0 ? 0 : data.Max(r => i < r.Length ? DisplayWidth(r[i]) : 0))).ToArray();

            Console.WriteLine(string.Join("  ", headers.Select((h, i) => Pad(h, widths[i]))));
            Console.WriteLine(string.Join("  ", widths.Select(w => new string('-', w))));

            foreach (var row in data)
            {
                Console.WriteLine(string.Join("  ", widths.Select((w, i) => Pad(i < row.Length ? row[i] : string.Empty, w))));
            }
        }

        private static int DisplayWidth(string text)
            => text.Sum(c => c > 0x2E80 ? 2 : 1);

        private static string Pad(string text, int width)
            => text + new string(' ', Math.Max(0, width - DisplayWidth(text)));
    }
}
