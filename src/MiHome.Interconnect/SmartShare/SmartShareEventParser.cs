using System.Text.Json;
using System.Text.Json.Nodes;

namespace MiHome.Interconnect.SmartShare;

/// <summary>
/// 事件方法名 → (事件族, 事件名) 的拆分与强类型解析。
/// <para>
/// 方法名规律见 <c>docs/xiaomipcmanager/03-smartshare-rpc.md</c> §3.6：
/// <c>smartshare.&lt;family&gt;.event.&lt;name&gt;</c>，少数事件名为多段（如 <c>share.startShareMode</c>）。
/// 字段映射依据 <c>_re/XiaomiPCManager/08-static/event-fields.csv</c>。
/// </para>
/// </summary>
public static class SmartShareEventParser
{
    private const string Prefix = "smartshare.";
    private const string EventMarker = ".event.";

    private static readonly Dictionary<string, SmartShareEventFamily> FamilyByToken =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["callback"] = SmartShareEventFamily.Callback,
            ["common"] = SmartShareEventFamily.Common,
            ["connection"] = SmartShareEventFamily.Connection,
            ["deviceCenter"] = SmartShareEventFamily.DeviceCenter,
            ["deviceInfo"] = SmartShareEventFamily.DeviceInfo,
            ["devicepin"] = SmartShareEventFamily.DevicePin,
            ["deviceRing"] = SmartShareEventFamily.DeviceRing,
            ["desktop"] = SmartShareEventFamily.Desktop,
            ["relayBox"] = SmartShareEventFamily.RelayBox,
            ["midrop"] = SmartShareEventFamily.MiDrop,
            ["handoff"] = SmartShareEventFamily.Handoff,
            ["miracast"] = SmartShareEventFamily.Miracast,
            ["netcollab"] = SmartShareEventFamily.NetCollab,
            ["nfcShare"] = SmartShareEventFamily.NfcShare,
            ["earphone"] = SmartShareEventFamily.Earphone,
            ["padshare"] = SmartShareEventFamily.PadShare,
            ["cameraCooperation"] = SmartShareEventFamily.CameraCooperation,
            ["telephoneCooperation"] = SmartShareEventFamily.TelephoneCooperation,
            ["audioShare"] = SmartShareEventFamily.AudioShare,
            ["power"] = SmartShareEventFamily.Power,
            ["lowPowerNotification"] = SmartShareEventFamily.LowPowerNotification,
            ["hwRadio"] = SmartShareEventFamily.HwRadio,
            ["update"] = SmartShareEventFamily.Update,
            ["featureSettings"] = SmartShareEventFamily.FeatureSettings,
            ["appSetting"] = SmartShareEventFamily.AppSetting,
            ["serviceChecker"] = SmartShareEventFamily.ServiceChecker,
            ["trayControl"] = SmartShareEventFamily.TrayControl,
            ["debug"] = SmartShareEventFamily.Debug,
            ["onetrack"] = SmartShareEventFamily.Onetrack,
            ["system"] = SmartShareEventFamily.System,
            ["firewall"] = SmartShareEventFamily.Firewall,
            ["distributedFile"] = SmartShareEventFamily.DistributedFile,
            ["shareSearch"] = SmartShareEventFamily.ShareSearch,
            ["miAccount"] = SmartShareEventFamily.MiAccount,
        };

    /// <summary>解析回调服务已归一化的事件（<see cref="SmartShareCallbackEvent"/>）。</summary>
    public static SmartShareEvent Parse(SmartShareCallbackEvent callbackEvent)
    {
        ArgumentNullException.ThrowIfNull(callbackEvent);
        return Parse(callbackEvent.Method, callbackEvent.Payload, callbackEvent.RawJson);
    }

    /// <summary>解析方法名 + 负载；无法识别的族回落为 <see cref="SmartShareRawEvent"/>。</summary>
    public static SmartShareEvent Parse(
        string method,
        JsonNode? payload,
        string? rawJson = null,
        DateTimeOffset? occurredAt = null)
    {
        ArgumentNullException.ThrowIfNull(method);

        var (family, name) = SplitMethod(method);
        var fields = payload as JsonObject ?? new JsonObject();
        var at = occurredAt ?? DateTimeOffset.Now;

        return family switch
        {
            SmartShareEventFamily.RelayBox => new ClipboardSyncEvent
            {
                Method = method,
                Family = family,
                EventName = name,
                Payload = fields,
                RawJson = rawJson,
                OccurredAt = at,
                Enabled = EventFields.Bool(fields, "enabled"),
                DeviceId = EventFields.Text(fields, "deviceId"),
                DeviceName = EventFields.Text(fields, "deviceName"),
                Source = EventFields.Text(fields, "source"),
                TextShow = EventFields.Text(fields, "textShow"),
                DialogType = EventFields.Text(fields, "type"),
                ErrorType = EventFields.Text(fields, "errorType"),
                SeqId = EventFields.Text(fields, "seqId"),
                IsPad = EventFields.Bool(fields, "isPad"),
                Message = EventFields.Text(fields, "message"),
                EventId = EventFields.Int(fields, "eventId"),
                TotalLength = EventFields.Long(fields, "totalLength"),
                TransferredLength = EventFields.Long(fields, "transferredLength"),
                TotalSize = EventFields.Long(fields, "totalSize"),
                CurrentSize = EventFields.Long(fields, "currentSize"),
                ErrorCode = EventFields.Int(fields, "errorType"),
                Items = ClipboardProtocol.ParseItems(fields),
            },

            SmartShareEventFamily.MiDrop => ParseMiDrop(method, family, name, fields, rawJson, at),

            SmartShareEventFamily.Handoff => new HandoffEvent
            {
                Method = method,
                Family = family,
                EventName = name,
                Payload = fields,
                RawJson = rawJson,
                OccurredAt = at,
                BusinessType = EventFields.Text(fields, "businessType"),
                Reason = EventFields.Text(fields, "reason"),
                Total = EventFields.Long(fields, "total"),
                Transferred = EventFields.Long(fields, "transferred"),
            },

            SmartShareEventFamily.Connection or SmartShareEventFamily.DeviceCenter => new DeviceListEvent
            {
                Method = method,
                Family = family,
                EventName = name,
                Payload = fields,
                RawJson = rawJson,
                OccurredAt = at,
                DeviceId = EventFields.Text(fields, "deviceId", "devId", "idhash", "id"),
                DeviceName = EventFields.Text(fields, "deviceName", "name"),
                Devices = SmartShareJson.ParseDevices(fields),
            },

            SmartShareEventFamily.DeviceInfo => new DeviceInfoEvent
            {
                Method = method,
                Family = family,
                EventName = name,
                Payload = fields,
                RawJson = rawJson,
                OccurredAt = at,
                IdHash = EventFields.Text(fields, "idhash"),
                DeviceId = EventFields.Text(fields, "deviceId"),
                BatteryLevel = EventFields.Int(fields, "batteryLevel"),
                PowerStatus = EventFields.Int(fields, "powerStatus"),
                Locked = EventFields.Bool(fields, "locked"),
                PhoneName = EventFields.Text(fields, "phoneName"),
                ImagePath = EventFields.Text(fields, "miuiImagePath"),
                AppId = EventFields.Text(fields, "appId"),
                AppName = EventFields.Text(fields, "appName"),
                AppType = EventFields.Text(fields, "appType"),
                AppIcon = EventFields.Text(fields, "appIcon"),
                AppendInfo = EventFields.Text(fields, "appendInfo"),
                Show = EventFields.Bool(fields, "show"),
            },

            SmartShareEventFamily.DeviceRing => new DeviceRingEvent
            {
                Method = method,
                Family = family,
                EventName = name,
                Payload = fields,
                RawJson = rawJson,
                OccurredAt = at,
                DeviceSupportRing = EventFields.Bool(fields, "deviceSupportRing"),
                PackageSupport = EventFields.Bool(fields, "packageSupport"),
                PcSupportRing = EventFields.Bool(fields, "pcSupportRing"),
                Status = EventFields.Int(fields, "status"),
                Error = EventFields.Int(fields, "error"),
                TargetMethod = EventFields.Text(fields, "method"),
            },

            SmartShareEventFamily.Earphone => new EarphoneEvent
            {
                Method = method,
                Family = family,
                EventName = name,
                Payload = fields,
                RawJson = rawJson,
                OccurredAt = at,
                LocalId = EventFields.Int(fields, "localId"),
                EarphoneId = EventFields.Text(fields, "id"),
                Name = EventFields.Text(fields, "name"),
                ConnectState = EventFields.Int(fields, "connectState"),
                State = EventFields.Text(fields, "state"),
                ErrorCode = EventFields.Int(fields, "errorCode"),
                Mode = EventFields.Int(fields, "mode"),
                MmaStatus = EventFields.Text(fields, "mmaStatus"),
                SameAccountDevice = EventFields.Bool(fields, "sameAccountDevice"),
                IsSameAccount = EventFields.Bool(fields, "isSameAccount"),
                PicPath = EventFields.Text(fields, "picPath"),
                Device = EventFields.Device(fields, "device"),
            },

            SmartShareEventFamily.PadShare => new PadShareEvent
            {
                Method = method,
                Family = family,
                EventName = name,
                Payload = fields,
                RawJson = rawJson,
                OccurredAt = at,
                IsEnable = EventFields.Bool(fields, "isEnable"),
                Position = EventFields.Int(fields, "position"),
                Exception = EventFields.Text(fields, "exception"),
                Direction = EventFields.Text(fields, "direction"),
                PosX = EventFields.Double(fields, "posX"),
                CanStart = EventFields.Bool(fields, "canStart"),
                Success = EventFields.Bool(fields, "success"),
                DeviceId = EventFields.Text(fields, "deviceId"),
            },

            SmartShareEventFamily.Miracast => new MiracastEvent
            {
                Method = method,
                Family = family,
                EventName = name,
                Payload = fields,
                RawJson = rawJson,
                OccurredAt = at,
                Result = EventFields.Int(fields, "result"),
                Mode = EventFields.Int(fields, "mode"),
                IsSwitchMode = EventFields.Bool(fields, "isSwitchMode"),
                Normally = EventFields.Bool(fields, "normally"),
                DeviceId = EventFields.Text(fields, "deviceId"),
            },

            SmartShareEventFamily.NetCollab => new NetCollabEvent
            {
                Method = method,
                Family = family,
                EventName = name,
                Payload = fields,
                RawJson = rawJson,
                OccurredAt = at,
                DevId = EventFields.Text(fields, "devId"),
                Status = EventFields.Int(fields, "status"),
                Error = EventFields.Int(fields, "error"),
                ErrorString = EventFields.Text(fields, "errorString"),
                RequestId = EventFields.Text(fields, "requestId"),
                SetTime = EventFields.Long(fields, "setTime"),
            },

            SmartShareEventFamily.NfcShare => new NfcTouchEvent
            {
                Method = method,
                Family = family,
                EventName = name,
                Payload = fields,
                RawJson = rawJson,
                OccurredAt = at,
                Count = EventFields.Int(fields, "count"),
                DeviceName = EventFields.Text(fields, "deviceName"),
                Outcome = ResolveNfcOutcome(name),
            },

            SmartShareEventFamily.Desktop => new DesktopEvent
            {
                Method = method,
                Family = family,
                EventName = name,
                Payload = fields,
                RawJson = rawJson,
                OccurredAt = at,
                DeviceId = EventFields.Text(fields, "deviceId"),
                State = EventFields.Int(fields, "state"),
                DeviceName = EventFields.Text(fields, "deviceName"),
                TipType = EventFields.Text(fields, "type"),
            },

            SmartShareEventFamily.Power => new PowerEvent
            {
                Method = method,
                Family = family,
                EventName = name,
                Payload = fields,
                RawJson = rawJson,
                OccurredAt = at,
                Enabled = EventFields.Bool(fields, "enabled"),
            },

            _ => new SmartShareRawEvent
            {
                Method = method,
                Family = family,
                EventName = name,
                Payload = fields,
                RawJson = rawJson,
                OccurredAt = at,
            },
        };
    }

    /// <summary>拆分 <c>smartshare.&lt;family&gt;.event.&lt;name&gt;</c>；非该前缀的方法整体作为事件名。</summary>
    public static (SmartShareEventFamily Family, string Name) SplitMethod(string method)
    {
        if (string.IsNullOrWhiteSpace(method))
        {
            return (SmartShareEventFamily.Unknown, string.Empty);
        }

        if (!method.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            // register_smart_share_service_error：31 条订阅里唯一不带前缀的条目
            var family = method.Equals(SmartShareEvents.ServiceError, StringComparison.Ordinal)
                ? SmartShareEventFamily.Service
                : SmartShareEventFamily.Unknown;
            return (family, method);
        }

        var rest = method[Prefix.Length..];
        var marker = rest.IndexOf(EventMarker, StringComparison.OrdinalIgnoreCase);
        if (marker >= 0)
        {
            return (ResolveFamily(rest[..marker]), rest[(marker + EventMarker.Length)..]);
        }

        // 兜底：无 .event. 段时按「族 = 第一段，其余为事件名」
        var dot = rest.IndexOf('.');
        return dot < 0
            ? (ResolveFamily(rest), rest)
            : (ResolveFamily(rest[..dot]), rest[(dot + 1)..]);
    }

    /// <summary>方法名第二段 → 事件族；未知时回落 <see cref="SmartShareEventFamily.Unknown"/>。</summary>
    public static SmartShareEventFamily ResolveFamily(string token)
        => FamilyByToken.TryGetValue(token, out var family) ? family : SmartShareEventFamily.Unknown;

    /// <summary>
    /// 互传族：设备列表事件（<c>deviceAdded/deviceUpdated/deviceRemoved/deviceRssiChanged</c>）
    /// 与任务事件分开建模——前者更新设备选择器，后者更新传输任务。
    /// </summary>
    private static SmartShareEvent ParseMiDrop(
        string method,
        SmartShareEventFamily family,
        string name,
        JsonObject fields,
        string? rawJson,
        DateTimeOffset at)
    {
        if (name is "deviceAdded" or "deviceUpdated" or "deviceRemoved"
            or "deviceRssiChanged" or "deviceListGetResult")
        {
            return new MiDropDeviceListEvent
            {
                Method = method,
                Family = family,
                EventName = name,
                Payload = fields,
                RawJson = rawJson,
                OccurredAt = at,
                Device = fields["device"] is JsonObject device ? MiDropProtocol.ParseDevice(device) : null,
                DeviceId = EventFields.Text(fields, "deviceId"),
                Rssi = EventFields.Int(fields, "rssi"),
                Devices = MiDropProtocol.ParseDevices(fields),
            };
        }

        return new TransferEvent
        {
            Method = method,
            Family = family,
            EventName = name,
            Payload = fields,
            RawJson = rawJson,
            OccurredAt = at,
            TaskId = EventFields.Text(fields, "taskId"),
            DeviceId = EventFields.Text(fields, "deviceId"),
            State = EventFields.Int(fields, "state"),
            TaskType = EventFields.Text(fields, "type"),
            TotalProgress = EventFields.Double(fields, "totalProgress"),
            CurrentProgress = EventFields.Double(fields, "currentProgress"),
            RemainedSeconds = EventFields.Int(fields, "remainedSeconds"),
            FileCount = EventFields.Int(fields, "fileCount"),
            FilePath = EventFields.Text(fields, "filePath"),
            Receiving = EventFields.Bool(fields, "receiving"),
            Error = EventFields.Int(fields, "error"),
            Receive = EventFields.Bool(fields, "receive"),
            Task = fields["task"] as JsonObject,
            Result = EventFields.Int(fields, "result"),
        };
    }

    private static NfcTouchOutcome ResolveNfcOutcome(string name) => name switch
    {
        "arrived" => NfcTouchOutcome.Arrived,
        "succeeded" => NfcTouchOutcome.Succeeded,
        "failed" => NfcTouchOutcome.Failed,
        _ => NfcTouchOutcome.Unknown,
    };
}

/// <summary>
/// 事件字段读取：驼峰与下划线两种命名都接受（电脑管家用 camelCase，
/// <c>XiaomiClipboard.exe</c> 用 snake_case，见 <c>docs/xiaomipcmanager/04-modules-and-ui.md</c> §4.8）。
/// 顶层找不到时再看一层 <c>data</c> 对象（少数事件把字段包在信封里）。
/// </summary>
internal static class EventFields
{
    public static string? Text(JsonObject fields, params string[] names)
    {
        foreach (var name in Expand(names))
        {
            var text = SmartShareJson.ReadString(Resolve(fields, name));
            if (!string.IsNullOrWhiteSpace(text))
            {
                return text;
            }
        }

        return null;
    }

    public static int? Int(JsonObject fields, params string[] names)
    {
        foreach (var name in Expand(names))
        {
            if (SmartShareJson.TryReadInt32(Resolve(fields, name), out var value))
            {
                return value;
            }
        }

        return null;
    }

    public static long? Long(JsonObject fields, params string[] names)
    {
        foreach (var name in Expand(names))
        {
            var node = Resolve(fields, name);
            if (SmartShareJson.TryReadUInt64(node, out var value))
            {
                return (long)value;
            }

            if (SmartShareJson.TryReadInt32(node, out var negative) && negative < 0)
            {
                return negative;
            }
        }

        return null;
    }

    public static double? Double(JsonObject fields, params string[] names)
    {
        foreach (var name in Expand(names))
        {
            if (Resolve(fields, name) is not JsonValue value)
            {
                continue;
            }

            switch (value.GetValueKind())
            {
                case JsonValueKind.Number:
                    if (value.TryGetValue<double>(out var number))
                    {
                        return number;
                    }

                    break;
                case JsonValueKind.String:
                    if (double.TryParse(value.GetValue<string>(), out var parsed))
                    {
                        return parsed;
                    }

                    break;
            }
        }

        return null;
    }

    public static bool? Bool(JsonObject fields, params string[] names)
    {
        foreach (var name in Expand(names))
        {
            if (SmartShareJson.TryReadBooleanNode(Resolve(fields, name), out var value))
            {
                return value;
            }
        }

        return null;
    }

    public static SmartShareDevice? Device(JsonObject fields, params string[] names)
    {
        foreach (var name in Expand(names))
        {
            if (Resolve(fields, name) is JsonObject device)
            {
                return SmartShareJson.ParseDevice(device);
            }
        }

        return null;
    }

    private static JsonNode? Resolve(JsonObject fields, string name)
        => fields[name] ?? (fields["data"] is JsonObject data ? data[name] : null);

    /// <summary>原名 + 自动推导的 snake_case 别名（去重，保持原顺序）。</summary>
    private static IEnumerable<string> Expand(string[] names)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            if (seen.Add(name))
            {
                yield return name;
            }

            var snake = ToSnakeCase(name);
            if (!string.Equals(snake, name, StringComparison.Ordinal) && seen.Add(snake))
            {
                yield return snake;
            }
        }
    }

    private static string ToSnakeCase(string name)
    {
        var builder = new System.Text.StringBuilder(name.Length + 4);
        foreach (var ch in name)
        {
            if (char.IsUpper(ch))
            {
                if (builder.Length > 0)
                {
                    builder.Append('_');
                }

                builder.Append(char.ToLowerInvariant(ch));
            }
            else
            {
                builder.Append(ch);
            }
        }

        return builder.ToString();
    }
}

/// <summary>
/// 已建模事件的事件名常量（方法名去掉 <c>smartshare.&lt;family&gt;.event.</c> 前缀）。
/// 同一名字可能出现在多个族（如 <c>updateProgress</c> 同时在 <c>midrop</c> 与 <c>handoff</c>），
/// 断言时请配合 <see cref="SmartShareEvent.Family"/> 或 <see cref="SmartShareEvent.Is"/>。
/// </summary>
public static class SmartShareEventNames
{
    // relayBox / 剪贴板
    public const string ClipboardSwitchChanged = "clipboardSync.switchChanged";
    public const string ClipboardTransferProgress = "clipboardSync.transferProgress";
    public const string ClipboardRequestResult = "clipboardSync.requestResult";
    public const string ClipboardPopUpDialog = "clipboardSync.popUpDialog";
    public const string ClipboardShowMessage = "showClipBoardMsg";

    // midrop / 互传
    public const string TransferDeviceAdded = "deviceAdded";
    public const string TransferDeviceUpdated = "deviceUpdated";
    public const string TransferDeviceRemoved = "deviceRemoved";
    public const string TransferDeviceRssiChanged = "deviceRssiChanged";
    public const string TransferProgress = "updateProgress";
    public const string TransferTaskStateChanged = "taskStateChanged";
    public const string TransferTaskFailed = "taskFailed";
    public const string TransferTaskSucceeded = "taskSucceeded";
    public const string TransferReceivingChanged = "changeTaskReceivingStatus";
    public const string TransferSendTaskCreated = "createSendTaskResult";

    // handoff / 接续
    public const string HandoffProgress = "updateProgress";
    public const string HandoffPreemptFailed = "preemtFailed";

    // deviceInfo
    public const string DeviceBatteryLevel = "phoneBatteryLevelResult";
    public const string DeviceLockState = "phoneLockStateChange";
    public const string DeviceActiveApp = "updateActiveApp";
    public const string DevicePhoneInfo = "getPhoneInfoResult";

    // deviceRing
    public const string DeviceRingSupported = "deviceSupportRing";
    public const string DeviceRingStatus = "updateDeviceRingStatus";
    public const string DeviceRingError = "deviceRingError";

    // padshare
    public const string PadShareModeStatus = "share.shareModeStatus";
    public const string PadCoopMonitorPosition = "coop.monitorPositionChange";
    public const string PadShareException = "share.exceptionToast";

    // miracast
    public const string MiracastVerifyResult = "verifyResult";
    public const string MiracastSwitchModeResult = "switchModeResult";
    public const string MiracastDeviceConnected = "deviceConnected";
    public const string MiracastDeviceDisconnected = "deviceDisconnected";

    // power
    public const string PowerSaveModeChanged = "powerSaveModeChanged";
}
