using System.Text;
using MiHome.Ble.Beacon;

namespace MiHome.Ble.Gatt;

/// <summary>
/// Mi Service（0xFE95）GATT 客户端：读取设备身份信息与写入 token。
/// </summary>
/// <remarks>
/// <para>
/// 覆盖官方《米家 BLE 连接协议》中不需要安全认证就能访问的部分：Product ID、Version、
/// Device ID 读取与 Token 写入。特征值定义见 <see cref="MiBleUuids"/>。
/// </para>
/// <para>
/// <b>未实现</b>：标准认证（SDS，Security Auth 0x0016）与增强认证（0x0010 Authentication）。
/// 两者涉及 ECDH 密钥协商与挑战应答，固件实现为 mijia_ble_secure / mible SDK；
/// 完成认证前，多数设备会拒绝其他特征值的读写。需要配网或控制时，请先实现
/// <see cref="IBleGattConnection"/> 的平台层，再按官方协议补认证流程。
/// </para>
/// </remarks>
public sealed class MiServiceClient : IAsyncDisposable
{
    private readonly IBleGattConnection _connection;

    /// <summary>创建客户端（不自动连接）。</summary>
    public MiServiceClient(IBleGattConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        _connection = connection;
    }

    /// <summary>底层 GATT 连接。</summary>
    public IBleGattConnection Connection => _connection;

    /// <summary>读取 Product ID（2 字节小端）。</summary>
    public async Task<int> ReadProductIdAsync(CancellationToken cancellationToken = default)
    {
        var data = await ReadAsync(MiBleUuids.ProductId, 2, cancellationToken).ConfigureAwait(false);
        return data[0] | (data[1] << 8);
    }

    /// <summary>读取 Version（10 字节，<c>x.x.x_xxxx</c> 字符串）。</summary>
    public async Task<string> ReadVersionAsync(CancellationToken cancellationToken = default)
    {
        var data = await ReadAsync(MiBleUuids.Version, 1, cancellationToken).ConfigureAwait(false);
        return Encoding.UTF8.GetString(data).TrimEnd('\0');
    }

    /// <summary>读取 Device ID（最长 20 字节字符串）。</summary>
    public async Task<string> ReadDeviceIdAsync(CancellationToken cancellationToken = default)
    {
        var data = await ReadAsync(MiBleUuids.DeviceId, 1, cancellationToken).ConfigureAwait(false);
        return Encoding.UTF8.GetString(data).TrimEnd('\0');
    }

    /// <summary>写入 Token（12 字节，用于配网绑定；需在认证流程内）。</summary>
    public Task WriteTokenAsync(ReadOnlyMemory<byte> token, CancellationToken cancellationToken = default)
    {
        if (token.Length != 12)
        {
            throw new ArgumentException("Token 应为 12 字节", nameof(token));
        }

        return _connection.WriteCharacteristicAsync(MiBleUuids.Token, token, withResponse: true, cancellationToken);
    }

    private async Task<byte[]> ReadAsync(Guid characteristic, int minLength, CancellationToken cancellationToken)
    {
        var data = await _connection.ReadCharacteristicAsync(characteristic, cancellationToken).ConfigureAwait(false);
        if (data.Length < minLength)
        {
            throw new MiBleException($"特征值 {characteristic:B} 返回 {data.Length} 字节，至少需要 {minLength}");
        }

        return data;
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _connection.DisposeAsync();
}
