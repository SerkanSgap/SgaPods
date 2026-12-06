using SgaPods.Core.Models;

namespace SgaPods.Core.Abstractions;

public sealed record PairedBluetoothDevice(
    ulong Address,
    string Name,
    ushort ProductId,
    ushort VendorId,
    bool IsConnected)
{
    public bool IsLikelyAppleAccessory => VendorId == 0x004C ||
        AccessoryModelExtensions.FromAppleModelId(ProductId) != AccessoryModel.Unknown ||
        Name.Contains("AirPods", StringComparison.OrdinalIgnoreCase) ||
        Name.Contains("Beats", StringComparison.OrdinalIgnoreCase);
}

public sealed class BluetoothConnectionChangedEventArgs(ulong address, bool isConnected) : EventArgs
{
    public ulong Address { get; } = address;
    public bool IsConnected { get; } = isConnected;
}

public interface IBluetoothDeviceService : IDisposable
{
    event EventHandler<BluetoothConnectionChangedEventArgs>? ConnectionChanged;

    Task<IReadOnlyList<PairedBluetoothDevice>> GetPairedDevicesAsync(CancellationToken cancellationToken = default);
    Task<PairedBluetoothDevice?> FindByAddressAsync(ulong address, CancellationToken cancellationToken = default);
    void MonitorAddress(ulong address);
    Task<bool> ConnectAudioAsync(ulong address, bool stereoOnly = false, CancellationToken cancellationToken = default);
    Task<bool> DisconnectAudioAsync(ulong address, CancellationToken cancellationToken = default);
    Task<bool> DisconnectHfpOnlyAsync(ulong address, CancellationToken cancellationToken = default);
}
