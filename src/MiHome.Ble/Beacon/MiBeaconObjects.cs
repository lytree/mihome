namespace MiHome.Ble.Beacon;

/// <summary>
/// MiBeacon object 的解码：object id → 语义读数 / 事件。
/// </summary>
/// <remarks>
/// 覆盖常见传感器与事件（温湿度、电量、光照、人体、门窗、按键、门锁、秤等），
/// 换算公式与 Home Assistant <c>xiaomi_ble</c>、ble_monitor 的实现对齐。
/// 识别不了的 object 原样返回（<see cref="MiBeaconParseResult.UnknownObjects"/>），绝不静默丢弃。
/// 注意部分 object（如 0x100A 的电池电压、0x1007 的「亮/暗」阈值）在不同固件上含义不同，
/// 这里只做设备无关的通用换算。
/// </remarks>
public static class MiBeaconObjects
{
    /// <summary>解码单个 object；返回 <c>null</c> 表示不认识。</summary>
    public static MiBeaconReading? Decode(ushort id, byte[] data)
    {
        if (data.Length == 0)
        {
            return null;
        }

        var reading = DecodeCore(id, data);
        return reading is null ? null : reading with { ObjectId = id };
    }

    private static MiBeaconReading? DecodeCore(ushort id, byte[] data) => id switch
        {
            0x0003 => Event("motion", data),
            0x0006 => Event("fingerprint", data),
            0x0007 => Event("door", DoorLabel(data[0])),
            0x0008 => Event("arming", (data[0] ^ 1) != 0),
            0x000B => DecodeLock(data),
            0x000F => Event("motion", null, new object?[] { (int)data[0], (int)ReadUShort(data, 1) }),
            0x1001 => Event("button", null, new object?[] { (int)data[0], (int)ReadUShort(data, 1) }),
            0x1004 => Reading("temperature", ReadShort(data, 0) / 10.0, "°C"),
            0x1006 => Reading("humidity", ReadUShort(data, 0) / 10.0, "%"),
            0x1007 => Reading("illuminance", ReadUInt24(data, 0), "lx"),
            0x1008 => Reading("moisture", (int)data[0], "%"),
            0x1009 => Reading("conductivity", ReadUShort(data, 0), "µS/cm"),
            0x100A => DecodeBattery(data),
            0x100D => DecodeTempHumidity(data),
            0x1010 => Reading("formaldehyde", ReadUShort(data, 0) / 100.0, "mg/m³"),
            0x1013 => Reading("consumable", (int)data[0], "%"),
            0x1017 => Reading("no_motion", ReadUInt(data, 0), "s"),
            0x2000 => DecodeBodyTemp(data),
            0x4801 or 0x4C01 => Reading("temperature", ReadFloat(data, 0), "°C"),
            0x4802 or 0x4C02 => Reading("humidity", data.Length >= 4 ? ReadFloat(data, 0) : (object)(int)data[0], "%"),
            0x4803 or 0x5003 => Reading("battery", (int)data[0], "%"),
            0x4805 => Reading("illuminance", ReadFloat(data, 0), "lx"),
            0x4804 => Event("door", data[0] == 1 ? "open" : "closed"),
            0x4806 or 0x487B or 0x4A68 => Reading("water_leak", data[0] > 0),
            0x4818 => Reading("no_motion", ReadUShort(data, 0), "s"),
            0x483C => Reading("presence", (int)data[0]),
            0x4A01 or 0x4E01 => Reading("low_battery", data[0] != 0),
            0x4A08 => Event("motion", data[0] != 0, new object?[] { ReadFloat(data, Math.Min(1, data.Length - 4)) }),
            0x4A0C => Event("click", "single"),
            0x4A0D => Event("click", "double"),
            0x4A0E => Event("click", "long"),
            0x4A12 => Event("door", data[0] == 1 ? "open" : "closed"),
            0x4E16 => Reading("weight", ReadUInt(data, 1) / 100.0, "kg"),
            0x6E16 => DecodeScale(data),
            0x5422 => Reading("charging", (int)data[0]),
            _ => null,
        };

    private static MiBeaconReading DecodeBattery(byte[] data)
    {
        if (data.Length < 3)
        {
            return Reading("battery", (int)data[0], "%");
        }

        // 电压原始毫伏值（不同电池型号的实际电压换算系数不同，这里保留原始值）
        var voltageMv = (int)ReadUShort(data, 1);
        return Reading("battery", (int)data[0], "%", arguments: new object?[] { voltageMv });
    }

    private static MiBeaconReading DecodeTempHumidity(byte[] data)
    {
        if (data.Length < 4)
        {
            return Reading("temperature_humidity", null);
        }

        var temperature = ReadShort(data, 0) / 10.0;
        var humidity = ReadUShort(data, 2) / 10.0;
        return Reading("temperature_humidity", temperature, "°C", arguments: new object?[] { humidity });
    }

    private static MiBeaconReading DecodeBodyTemp(byte[] data)
    {
        if (data.Length < 5)
        {
            return Reading("body_temperature", null);
        }

        var temp1 = ReadShort(data, 0);
        var temp2 = ReadShort(data, 2);
        var battery = data[4];
        var bodyTemp = 3.71934e-11 * Math.Exp(0.69314 * temp1 / 100.0)
                       - 1.02801e-8 * Math.Exp(0.53871 * temp2 / 100.0)
                       + 36.413;
        return Reading("body_temperature", Math.Round(bodyTemp, 2), "°C", arguments: new object?[] { (int)battery });
    }

    private static MiBeaconReading DecodeLock(byte[] data)
    {
        if (data.Length < 5)
        {
            return Event("lock", null, new object?[] { Convert.ToHexString(data) });
        }

        var action = data[0] & 0x0F;
        var method = data[0] >> 4;
        var keyId = ReadUInt(data, 1);
        return Event("lock", new { action, method, key_id = keyId }, new object?[] { action, method, keyId });
    }

    private static MiBeaconReading DecodeScale(byte[] data)
    {
        if (data.Length < 4)
        {
            return Reading("weight", null);
        }

        var raw = ReadUInt(data, 0);
        var weight = (raw & 0x7FF) / 10.0;
        var heartRate = ((raw >> 11) & 0x7F) + 50;
        var impedance = (raw >> 18) / 10.0;
        return Reading("weight", weight, "kg", arguments: new object?[] { heartRate, impedance });
    }

    private static string DoorLabel(byte code) => code switch
    {
        0x00 => "open",
        0x01 => "closed",
        0x02 => "timeout_not_closed",
        0x03 => "knock",
        0x04 => "pry",
        0x05 => "stuck",
        _ => $"unknown_0x{code:X2}",
    };

    private static MiBeaconReading Reading(string name, object? value, string? unit = null, IReadOnlyList<object?>? arguments = null)
        => new(name, value, unit, IsEvent: false, Arguments: arguments);

    private static MiBeaconReading Event(string name, object? value, IReadOnlyList<object?>? arguments = null)
        => new(name, value, null, IsEvent: true, Arguments: arguments);

    private static short ReadShort(byte[] data, int offset) => data.Length < offset + 2
        ? (short)0
        : (short)(data[offset] | (data[offset + 1] << 8));

    private static ushort ReadUShort(byte[] data, int offset) => data.Length < offset + 2
        ? (ushort)0
        : (ushort)(data[offset] | (data[offset + 1] << 8));

    private static uint ReadUInt24(byte[] data, int offset)
    {
        var value = (uint)(data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16));
        if (data.Length < offset + 4)
        {
            return value;
        }

        return value | (uint)(data[offset + 3] << 24);
    }

    private static uint ReadUInt(byte[] data, int offset) => data.Length < offset + 4
        ? 0u
        : (uint)(data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24));

    private static float ReadFloat(byte[] data, int offset) => data.Length < offset + 4
        ? 0f
        : BitConverter.ToSingle(data, offset);
}
