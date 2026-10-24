namespace MiHome;

/// <summary>MiHome.NET 所有异常的基类。</summary>
public class MiHomeException : Exception
{
    public MiHomeException(string message) : base(message)
    {
    }

    public MiHomeException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>米家云返回的业务错误（携带错误码与中文说明）。</summary>
public class MiApiException : MiHomeException
{
    public MiApiException(int code, string? message = null)
        : base($"code: {code}, message: {message ?? MiErrorCodes.GetMessage(code)}")
    {
        Code = code;
        ServerMessage = message;
    }

    /// <summary>米家云错误码。</summary>
    public int Code { get; }

    /// <summary>服务端返回的原始消息。</summary>
    public string? ServerMessage { get; }
}

/// <summary>登录或刷新 Token 失败。</summary>
public class MiLoginException : MiHomeException
{
    public MiLoginException(int code, string message)
        : base($"code: {code}, message: {message}")
    {
        Code = code;
    }

    public int Code { get; }
}

/// <summary>未找到指定设备。</summary>
public class DeviceNotFoundException : MiHomeException
{
    public DeviceNotFoundException(string key)
        : base($"未找到 '{key}' 对应的设备，请检查设备名称或 did 是否正确")
    {
    }
}

/// <summary>按名称匹配到多台设备，需要改用 DID 或更精确的名字。</summary>
public class MultipleDevicesFoundException : MiHomeException
{
    public MultipleDevicesFoundException(string message) : base(message)
    {
    }
}

/// <summary>读取属性失败。</summary>
public class DeviceGetException : MiHomeException
{
    public DeviceGetException(string deviceName, string property, int code)
        : base($"获取设备 '{deviceName}' 的属性 '{property}' 时失败, code: {code}, message: {MiErrorCodes.GetMessage(code)}")
    {
        Code = code;
    }

    public int Code { get; }
}

/// <summary>写入属性失败。</summary>
public class DeviceSetException : MiHomeException
{
    public DeviceSetException(string deviceName, string property, int code)
        : base($"设置设备 '{deviceName}' 的属性 '{property}' 时失败, code: {code}, message: {MiErrorCodes.GetMessage(code)}")
    {
        Code = code;
    }

    public int Code { get; }
}

/// <summary>执行动作失败。</summary>
public class DeviceActionException : MiHomeException
{
    public DeviceActionException(string deviceName, string action, int code)
        : base($"执行设备 '{deviceName}' 的动作 '{action}' 时失败, code: {code}, message: {MiErrorCodes.GetMessage(code)}")
    {
        Code = code;
    }

    public int Code { get; }
}

/// <summary>获取 MIoT-Spec 规格失败。</summary>
public class MiotSpecException : MiHomeException
{
    public MiotSpecException(string specType, string? reason = null)
        : base($"获取设备规格 '{specType}' 失败" + (string.IsNullOrEmpty(reason) ? string.Empty : $"：{reason}"))
    {
        SpecType = specType;
    }

    public string SpecType { get; }
}
