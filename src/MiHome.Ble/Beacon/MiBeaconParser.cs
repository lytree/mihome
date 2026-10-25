using MiHome.Channels;

namespace MiHome.Ble.Beacon;

/// <summary>
/// MiBeacon 广播（0xFE95 service data）解析器：帧头 → （可选解密）→ object TLV → 读数 / 事件。
/// </summary>
/// <remarks>
/// <para>
/// 支持的帧形态：
/// </para>
/// <list type="bullet">
/// <item>v4/v5（帧头 <c>0x?4??/0x?5??</c>）：载荷一律 AES-CCM 加密，需 16 字节 bindkey（即米家 token）</item>
/// <item>v2/v3：frame control bit3 置位时为旧版加密（解密不校验标签，靠 object 结构检查过滤垃圾）</item>
/// <item>未加密帧：object 直接可读（老固件温湿度计常见）</item>
/// </list>
/// <para>
/// mesh 设备（frame control bit7）走 mesh 协议而不是 MiBeacon object，这里只标记不解析。
/// </para>
/// </remarks>
public sealed class MiBeaconParser
{
    /// <summary>解析一条 service data。</summary>
    /// <param name="serviceData">0xFE95 的 service data 字节（不含 AD 结构头）。</param>
    /// <param name="sourceMac">广播源 MAC（显示顺序，如 <c>A4:C1:38:12:34:56</c>）；用于校验帧内 MAC。</param>
    /// <param name="rssi">信号强度（保留在结果里方便上层展示）。</param>
    /// <param name="bindKey">bindkey（即米家 token），加密帧必填。</param>
    public MiBeaconParseResult Parse(
        ReadOnlySpan<byte> serviceData,
        string? sourceMac = null,
        int rssi = 0,
        byte[]? bindKey = null)
    {
        if (serviceData.Length < 5)
        {
            return new MiBeaconParseResult { Error = $"service data 太短（{serviceData.Length} 字节）" };
        }

        var frctrl = serviceData[0] | (serviceData[1] << 8);
        var offset = 5;
        var macBuffer = new byte[6];
        var hasFrameMac = false;
        if ((frctrl & 0x0010) != 0) // mac_include
        {
            if (serviceData.Length < offset + 6)
            {
                return new MiBeaconParseResult { Error = "帧里声明包含 MAC 但长度不足" };
            }

            // 帧内 MAC 为反序，恢复成显示顺序
            for (var i = 0; i < 6; i++)
            {
                macBuffer[i] = serviceData[offset + 5 - i];
            }

            hasFrameMac = true;
            offset += 6;
        }
        else if (sourceMac is not null)
        {
            // 帧内不带 MAC 的固件：用广播源地址补齐，保证上层拿到的 Did 一致
            macBuffer = MiBleUuids.ParseAddress(sourceMac);
        }

        if (hasFrameMac && sourceMac is not null
            && !string.Equals(sourceMac, MiBleUuids.FormatAddress(macBuffer), StringComparison.OrdinalIgnoreCase))
        {
            return new MiBeaconParseResult
            {
                Error = $"帧内 MAC {MiBleUuids.FormatAddress(macBuffer)} 与广播源 {sourceMac} 不一致（疑似伪造或抓包截断）",
            };
        }

        byte? capabilityByte = null;
        byte? capabilityIo = null;
        if ((frctrl & 0x0020) != 0) // capability_include
        {
            if (serviceData.Length <= offset)
            {
                return new MiBeaconParseResult { Error = "帧里声明包含 capability 但长度不足" };
            }

            capabilityByte = serviceData[offset++];

            if ((capabilityByte & 0x20) != 0)
            {
                if (serviceData.Length <= offset)
                {
                    return new MiBeaconParseResult { Error = "帧里声明包含 capability IO 但长度不足" };
                }

                capabilityIo = serviceData[offset++];
            }
        }

        var frame = new MiBeaconFrame
        {
            Version = frctrl >> 12,
            AuthMode = (frctrl >> 10) & 0x03,
            Mesh = (frctrl & 0x0080) != 0,
            Solicited = (frctrl & 0x0200) != 0,
            Registered = (frctrl & 0x0100) != 0,
            Encrypted = (frctrl & 0x0008) != 0,
            ObjectIncluded = (frctrl & 0x0040) != 0,
            ProductId = serviceData[2] | (serviceData[3] << 8),
            FrameCounter = serviceData[4],
            Mac = macBuffer,
            Capability = capabilityByte,
            CapabilityIo = capabilityIo,
            Raw = serviceData.ToArray(),
        };

        if (frame.Version < 2)
        {
            return new MiBeaconParseResult { Error = $"不支持的 MiBeacon 版本 {frame.Version}（旧版 0x01 格式）" };
        }

        if (frame.Mesh)
        {
            // mesh 设备的控制/上报走 mesh 协议，MiBeacon 只承载身份
            return new MiBeaconParseResult { Frame = frame };
        }

        if (!frame.ObjectIncluded)
        {
            return new MiBeaconParseResult { Frame = frame };
        }

        byte[] payload;
        try
        {
            if (frame.Encrypted)
            {
                if (bindKey is null)
                {
                    return new MiBeaconParseResult { Frame = frame, NeedsBindKey = true };
                }

                // nonce 里的 MAC：帧内带就是帧内原字节（反序），否则用广播源地址反序
                Span<byte> macReversed = stackalloc byte[6];
                if (hasFrameMac)
                {
                    serviceData.Slice(5, 6).CopyTo(macReversed);
                }
                else
                {
                    for (var i = 0; i < 6; i++)
                    {
                        macReversed[i] = macBuffer[5 - i];
                    }
                }

                payload = frame.Version >= 4
                    ? MiBeaconCrypto.DecryptV4V5(serviceData, offset, macReversed, bindKey)
                    : MiBeaconCrypto.DecryptV2V3(serviceData, offset, macReversed, bindKey);
            }
            else
            {
                payload = serviceData[offset..].ToArray();
            }
        }
        catch (MiBleException)
        {
            return new MiBeaconParseResult { Frame = frame, DecryptionFailed = true };
        }

        var readings = new List<MiBeaconReading>();
        var unknown = new List<MiBeaconObject>();

        var position = 0;
        while (position + 3 <= payload.Length)
        {
            var objectId = (ushort)(payload[position] | (payload[position + 1] << 8));
            var length = payload[position + 2];
            if (position + 3 + length > payload.Length)
            {
                // TLV 越界：旧版解密失败时的典型垃圾形态
                return new MiBeaconParseResult { Frame = frame, DecryptionFailed = true };
            }

            var data = payload[(position + 3)..(position + 3 + length)];
            var reading = MiBeaconObjects.Decode(objectId, data);
            if (reading is null)
            {
                unknown.Add(new MiBeaconObject(objectId, data));
            }
            else
            {
                readings.Add(reading);
            }

            position += 3 + length;
        }

        if (readings.Count == 0 && unknown.Count == 0)
        {
            // 一个 object 都没有：对旧版加密来说就是解出了垃圾
            if (frame.Encrypted && frame.Version < 4)
            {
                return new MiBeaconParseResult { Frame = frame, DecryptionFailed = true };
            }
        }

        return new MiBeaconParseResult
        {
            Frame = frame,
            Readings = readings,
            UnknownObjects = unknown,
        };
    }

    /// <summary>
    /// 把解析结果转成设备事件流：<c>Did</c> 用 MAC，<c>Piid</c> 用 object id，
    /// 读数为 <see cref="DeviceEventKind.PropertyChanged"/>、瞬时信号为 <see cref="DeviceEventKind.Event"/>。
    /// </summary>
    public static IEnumerable<DeviceEvent> ToDeviceEvents(MiBeaconParseResult result)
    {
        if (result.Frame is null)
        {
            yield break;
        }

        foreach (var reading in result.Readings)
        {
            yield return new DeviceEvent
            {
                Did = result.Frame.MacText,
                Kind = reading.IsEvent ? DeviceEventKind.Event : DeviceEventKind.PropertyChanged,
                Piid = reading.ObjectId,
                Value = reading.Value,
                Arguments = reading.Arguments,
            };
        }
    }
}
