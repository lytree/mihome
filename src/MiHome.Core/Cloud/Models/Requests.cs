namespace MiHome.Cloud.Models;

/// <summary>属性读取请求。</summary>
/// <param name="Did">设备 did。</param>
/// <param name="Siid">服务 ID。</param>
/// <param name="Piid">属性 ID。</param>
public readonly record struct PropertyRequest(string Did, int Siid, int Piid);

/// <summary>属性写入请求。</summary>
/// <param name="Did">设备 did。</param>
/// <param name="Siid">服务 ID。</param>
/// <param name="Piid">属性 ID。</param>
/// <param name="Value">要写入的值。</param>
public readonly record struct PropertyWrite(string Did, int Siid, int Piid, object? Value);

/// <summary>动作执行请求。</summary>
/// <param name="Did">设备 did。</param>
/// <param name="Siid">服务 ID。</param>
/// <param name="Aiid">动作 ID。</param>
/// <param name="Value">动作入参（可空）。</param>
public readonly record struct ActionRequest(string Did, int Siid, int Aiid, IReadOnlyList<object?>? Value = null);
