using SgaPods.Core.Abstractions;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace SgaPods.Windows.Bluetooth;

public sealed class WinRtBluetoothDeviceService : IBluetoothDeviceService
{
    private const string PropDeviceAddress = "System.DeviceInterface.Bluetooth.DeviceAddress";
    private const string PropProductId = "System.DeviceInterface.Bluetooth.ProductId";
    private const string PropVendorId = "System.DeviceInterface.Bluetooth.VendorId";

    private readonly object _monitorLock = new();
    private BluetoothDevice? _monitoredDevice;
    private ulong _monitoredAddress;
    private bool _disposed;

    public event EventHandler<BluetoothConnectionChangedEventArgs>? ConnectionChanged;

    public async Task<IReadOnlyList<PairedBluetoothDevice>> GetPairedDevicesAsync(
        CancellationToken cancellationToken = default)
    {
        var results = new List<PairedBluetoothDevice>();

        try
        {
            string selector = BluetoothDevice.GetDeviceSelectorFromPairingState(true);
            string[] requestedProperties = [PropDeviceAddress, PropProductId, PropVendorId];

            DeviceInformationCollection infos = await DeviceInformation
                .FindAllAsync(selector, requestedProperties)
                .AsTask(cancellationToken)
                .ConfigureAwait(false);

            foreach (DeviceInformation info in infos)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    using BluetoothDevice bt = await BluetoothDevice
                        .FromIdAsync(info.Id)
                        .AsTask(cancellationToken)
                        .ConfigureAwait(false);
                    if (bt is null)
                    {
                        continue;
                    }

                    ushort productId = TryReadUShort(info.Properties, PropProductId);
                    ushort vendorId = TryReadUShort(info.Properties, PropVendorId);
                    string name = string.IsNullOrWhiteSpace(bt.Name) ? info.Name : bt.Name;

                    results.Add(new PairedBluetoothDevice(
                        Address: bt.BluetoothAddress,
                        Name: name ?? "Bluetooth Audio",
                        ProductId: productId,
                        VendorId: vendorId,
                        IsConnected: bt.ConnectionStatus == BluetoothConnectionStatus.Connected));
                }
                catch
                {
                    // Skip transient WinRT device read errors
                }
            }
        }
        catch
        {
            // Return empty list if Bluetooth radio is off/unavailable
        }

        return results
            .OrderByDescending(d => d.IsLikelyAppleAccessory)
            .ThenByDescending(d => d.IsConnected)
            .ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public async Task<PairedBluetoothDevice?> FindByAddressAsync(
        ulong address,
        CancellationToken cancellationToken = default)
    {
        if (address == 0)
        {
            return null;
        }

        try
        {
            using BluetoothDevice bt = await BluetoothDevice
                .FromBluetoothAddressAsync(address)
                .AsTask(cancellationToken)
                .ConfigureAwait(false);
            if (bt is null)
            {
                return null;
            }

            ushort productId = 0;
            ushort vendorId = 0;
            try
            {
                DeviceInformation info = await DeviceInformation
                    .CreateFromIdAsync(bt.DeviceInformation.Id, [PropProductId, PropVendorId])
                    .AsTask(cancellationToken)
                    .ConfigureAwait(false);
                productId = TryReadUShort(info.Properties, PropProductId);
                vendorId = TryReadUShort(info.Properties, PropVendorId);
            }
            catch
            {
                // Optional metadata
            }

            return new PairedBluetoothDevice(
                Address: bt.BluetoothAddress,
                Name: bt.Name ?? "AirPods",
                ProductId: productId,
                VendorId: vendorId,
                IsConnected: bt.ConnectionStatus == BluetoothConnectionStatus.Connected);
        }
        catch
        {
            return null;
        }
    }

    public void MonitorAddress(ulong address)
    {
        lock (_monitorLock)
        {
            if (_disposed || _monitoredAddress == address)
            {
                return;
            }

            ClearMonitorLocked();
            _monitoredAddress = address;
        }

        if (address == 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                BluetoothDevice? bt = await BluetoothDevice
                    .FromBluetoothAddressAsync(address)
                    .AsTask()
                    .ConfigureAwait(false);
                if (bt is null)
                {
                    return;
                }

                lock (_monitorLock)
                {
                    if (_disposed || _monitoredAddress != address)
                    {
                        bt.Dispose();
                        return;
                    }
                    _monitoredDevice = bt;
                    bt.ConnectionStatusChanged += OnConnectionStatusChanged;
                }

                ConnectionChanged?.Invoke(
                    this,
                    new BluetoothConnectionChangedEventArgs(
                        address,
                        bt.ConnectionStatus == BluetoothConnectionStatus.Connected));
            }
            catch
            {
                // Ignore if device unavailable
            }
        });
    }

    public Task<bool> ConnectAudioAsync(ulong address, bool stereoOnly = false, CancellationToken cancellationToken = default) =>
        BtAudioLinkController.SendLinkRequestAsync(address, connect: true, stereoOnly: stereoOnly, cancellationToken);

    public Task<bool> DisconnectAudioAsync(ulong address, CancellationToken cancellationToken = default) =>
        BtAudioLinkController.SendLinkRequestAsync(address, connect: false, stereoOnly: false, cancellationToken);

    public Task<bool> DisconnectHfpOnlyAsync(ulong address, CancellationToken cancellationToken = default) =>
        BtAudioLinkController.DisconnectHfpOnlyAsync(address, cancellationToken);

    private void OnConnectionStatusChanged(BluetoothDevice sender, object args)
    {
        ConnectionChanged?.Invoke(
            this,
            new BluetoothConnectionChangedEventArgs(
                sender.BluetoothAddress,
                sender.ConnectionStatus == BluetoothConnectionStatus.Connected));
    }

    private void ClearMonitorLocked()
    {
        if (_monitoredDevice is not null)
        {
            _monitoredDevice.ConnectionStatusChanged -= OnConnectionStatusChanged;
            _monitoredDevice.Dispose();
            _monitoredDevice = null;
        }
    }

    private static ushort TryReadUShort(IReadOnlyDictionary<string, object> props, string key)
    {
        if (!props.TryGetValue(key, out object? raw) || raw is null)
        {
            return 0;
        }

        return raw switch
        {
            ushort u => u,
            short s when s >= 0 => (ushort)s,
            uint ui when ui <= ushort.MaxValue => (ushort)ui,
            int i when i is >= 0 and <= ushort.MaxValue => (ushort)i,
            _ => 0
        };
    }

    public void Dispose()
    {
        lock (_monitorLock)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _monitoredAddress = 0;
            ClearMonitorLocked();
        }
    }
}
