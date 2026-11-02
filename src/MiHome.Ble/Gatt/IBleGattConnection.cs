namespace MiHome.Ble.Gatt;

/// <summary>
/// BLE GATT 连接抽象：把「扫描/建链、读写特征值、订阅通知」与协议层解耦。
/// </summary>
/// <remarks>
/// <para>
/// 平台实现只需要对接本接口即可复用 <see cref="MiServiceClient"/> 等协议层：
/// </para>
/// <list type="bullet">
/// <item>Windows：WinRT <c>BluetoothLEDevice</c>（<c>net10.0-windows10.0.17763</c>）</item>
/// <item>Linux：BlueZ D-Bus（<c>org.bluez.GattCharacteristic1</c>）</item>
/// <item>Android/iOS：各自的 CBPeripheral / BluetoothGatt</item>
/// </list>
/// <para>
/// 特征值一律用完整 128 位 <see cref="Guid"/>（16 位短 UUID 可用
/// <see cref="MiBleUuids.Expand"/> 展开）。
/// </para>
/// </remarks>
public interface IBleGattConnection : IAsyncDisposable
{
    /// <summary>设备 MAC（显示顺序）。</summary>
    string DeviceAddress { get; }

    /// <summary>建立 GATT 连接（幂等）。</summary>
    Task ConnectAsync(CancellationToken cancellationToken = default);

    /// <summary>读取特征值。</summary>
    Task<byte[]> ReadCharacteristicAsync(Guid characteristic, CancellationToken cancellationToken = default);

    /// <summary>写特征值。</summary>
    /// <param name="characteristic">特征值 UUID。</param>
    /// <param name="data">要写入的字节。</param>
    /// <param name="withResponse"><c>true</c> 走 Write With Response（可靠），
    /// <c>false</c> 走 Write Without Response（快，适合分包流）。</param>
    Task WriteCharacteristicAsync(
        Guid characteristic,
        ReadOnlyMemory<byte> data,
        bool withResponse = true,
        CancellationToken cancellationToken = default);

    /// <summary>订阅特征值通知，返回的 <see cref="IDisposable"/> 用于取消订阅。</summary>
    Task<IDisposable> SubscribeNotifyAsync(
        Guid characteristic,
        Action<byte[]> handler,
        CancellationToken cancellationToken = default);
}
