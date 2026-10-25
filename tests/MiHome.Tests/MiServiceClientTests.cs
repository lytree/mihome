using MiHome.Ble;
using MiHome.Ble.Gatt;
using Xunit;

namespace MiHome.Tests;

/// <summary>Mi Service GATT 客户端测试（假 GATT 连接）。</summary>
public class MiServiceClientTests
{
    [Fact]
    public async Task ReadProductIdAsync_ParsesLittleEndian()
    {
        var connection = new FakeGattConnection();
        connection.Set(MiBleUuids.ProductId, new byte[] { 0x48, 0x0B });
        await using var client = new MiServiceClient(connection);

        Assert.Equal(0x0B48, await client.ReadProductIdAsync());
    }

    [Fact]
    public async Task ReadVersionAsync_TrimsPadding()
    {
        var connection = new FakeGattConnection();
        var version = "2.1.1_0001"u8.ToArray();
        connection.Set(MiBleUuids.Version, version);
        await using var client = new MiServiceClient(connection);

        Assert.Equal("2.1.1_0001", await client.ReadVersionAsync());
    }

    [Fact]
    public async Task ReadDeviceIdAsync_ReadsCharacteristic()
    {
        var connection = new FakeGattConnection();
        connection.Set(MiBleUuids.DeviceId, "12345678\0\0\0"u8.ToArray());
        await using var client = new MiServiceClient(connection);

        Assert.Equal("12345678", await client.ReadDeviceIdAsync());
    }

    [Fact]
    public async Task WriteTokenAsync_WritesTokenCharacteristic()
    {
        var connection = new FakeGattConnection();
        await using var client = new MiServiceClient(connection);
        var token = new byte[12];
        Random.Shared.NextBytes(token);

        await client.WriteTokenAsync(token);

        Assert.Equal(token, connection.Written[MiBleUuids.Token]);
    }

    [Fact]
    public async Task WriteTokenAsync_WrongLength_Throws()
    {
        await using var client = new MiServiceClient(new FakeGattConnection());

        await Assert.ThrowsAsync<ArgumentException>(
            () => client.WriteTokenAsync(new byte[11]));
    }

    [Fact]
    public async Task Read_TooShortResponse_Throws()
    {
        var connection = new FakeGattConnection();
        connection.Set(MiBleUuids.ProductId, new byte[] { 0x48 });
        await using var client = new MiServiceClient(connection);

        await Assert.ThrowsAsync<MiHome.Ble.Beacon.MiBleException>(
            () => client.ReadProductIdAsync());
    }

    /// <summary>最简 GATT 假实现：字典存特征值，记录写入。</summary>
    private sealed class FakeGattConnection : IBleGattConnection
    {
        private readonly Dictionary<Guid, byte[]> _characteristics = new();
        private readonly List<IDisposable> _subscriptions = new();

        public string DeviceAddress => "A4:C1:38:12:34:56";

        public Dictionary<Guid, byte[]> Written { get; } = new();

        public void Set(Guid characteristic, byte[] value) => _characteristics[characteristic] = value;

        public Task ConnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<byte[]> ReadCharacteristicAsync(Guid characteristic, CancellationToken cancellationToken = default)
            => Task.FromResult(_characteristics.TryGetValue(characteristic, out var value)
                ? value
                : throw new KeyNotFoundException($"特征值 {characteristic:B} 不存在"));

        public Task WriteCharacteristicAsync(
            Guid characteristic,
            ReadOnlyMemory<byte> data,
            bool withResponse = true,
            CancellationToken cancellationToken = default)
        {
            Written[characteristic] = data.ToArray();
            return Task.CompletedTask;
        }

        public Task<IDisposable> SubscribeNotifyAsync(
            Guid characteristic,
            Action<byte[]> handler,
            CancellationToken cancellationToken = default)
        {
            var subscription = new Subscription();
            subscription.OnDispose = () => _subscriptions.Remove(subscription);
            _subscriptions.Add(subscription);
            return Task.FromResult<IDisposable>(subscription);
        }

        public ValueTask DisposeAsync()
        {
            foreach (var subscription in _subscriptions)
            {
                subscription.Dispose();
            }

            return ValueTask.CompletedTask;
        }

        private sealed class Subscription : IDisposable
        {
            public Action? OnDispose;
            private bool _disposed;

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                OnDispose?.Invoke();
            }
        }
    }
}
