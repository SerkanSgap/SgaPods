using System.Runtime.InteropServices.WindowsRuntime;
using SgaPods.Core.Abstractions;
using SgaPods.Core.Protocol;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Storage.Streams;

namespace SgaPods.Windows.Bluetooth;

public sealed class WinRtBleScanner : IBleScanner
{
    private readonly object _sync = new();
    private BluetoothLEAdvertisementWatcher? _watcher;
    private Timer? _retryTimer;
    private bool _wanted;
    private bool _running;
    private bool _disposed;

    public event EventHandler<RawBleAdvertisement>? AdvertisementReceived;
    public event EventHandler<bool>? RunningChanged;

    public bool IsRunning
    {
        get
        {
            lock (_sync)
            {
                return _running;
            }
        }
    }

    public void Start()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }
            _wanted = true;
            if (_running)
            {
                return;
            }
            StartWatcherLocked();
        }
    }

    public void Stop()
    {
        BluetoothLEAdvertisementWatcher? watcherToStop;
        lock (_sync)
        {
            _wanted = false;
            _retryTimer?.Dispose();
            _retryTimer = null;
            watcherToStop = _watcher;
            _watcher = null;
            _running = false;
        }

        if (watcherToStop is not null)
        {
            try
            {
                watcherToStop.Received -= OnWatcherReceived;
                watcherToStop.Stopped -= OnWatcherStopped;
                watcherToStop.Stop();
            }
            catch
            {
                // Ignore shutdown errors
            }
        }

        RunningChanged?.Invoke(this, false);
    }

    private void StartWatcherLocked()
    {
        try
        {
            _retryTimer?.Dispose();
            _retryTimer = null;

            var watcher = new BluetoothLEAdvertisementWatcher
            {
                ScanningMode = BluetoothLEScanningMode.Passive
            };
            watcher.AdvertisementFilter.Advertisement.ManufacturerData.Add(
                new BluetoothLEManufacturerData { CompanyId = AppleBleParser.AppleCompanyId });

            watcher.Received += OnWatcherReceived;
            watcher.Stopped += OnWatcherStopped;
            watcher.Start();

            _watcher = watcher;
            _running = true;
            RunningChanged?.Invoke(this, true);
        }
        catch
        {
            _running = false;
            ScheduleRetryLocked();
        }
    }

    private void ScheduleRetryLocked()
    {
        if (!_wanted || _disposed || _retryTimer is not null)
        {
            return;
        }

        _retryTimer = new Timer(_ =>
        {
            lock (_sync)
            {
                _retryTimer?.Dispose();
                _retryTimer = null;
                if (_wanted && !_running && !_disposed)
                {
                    StartWatcherLocked();
                }
            }
        }, null, TimeSpan.FromSeconds(3), Timeout.InfiniteTimeSpan);
    }

    private void OnWatcherReceived(
        BluetoothLEAdvertisementWatcher sender,
        BluetoothLEAdvertisementReceivedEventArgs args)
    {
        try
        {
            foreach (BluetoothLEManufacturerData section in args.Advertisement.ManufacturerData)
            {
                if (section.CompanyId != AppleBleParser.AppleCompanyId ||
                    section.Data.Length != AppleBleParser.ProximityPairingPacketLength)
                {
                    continue;
                }

                byte[] payload = new byte[section.Data.Length];
                using DataReader reader = DataReader.FromBuffer(section.Data);
                reader.ReadBytes(payload);

                AdvertisementReceived?.Invoke(
                    this,
                    new RawBleAdvertisement(
                        args.BluetoothAddress,
                        args.RawSignalStrengthInDBm,
                        payload,
                        args.Timestamp.ToUniversalTime()));
            }
        }
        catch
        {
            // Ignore malformed OS advertisement frames
        }
    }

    private void OnWatcherStopped(
        BluetoothLEAdvertisementWatcher sender,
        BluetoothLEAdvertisementWatcherStoppedEventArgs args)
    {
        bool shouldRetry;
        lock (_sync)
        {
            if (!ReferenceEquals(_watcher, sender))
            {
                return;
            }
            _running = false;
            shouldRetry = _wanted && !_disposed;
            if (shouldRetry)
            {
                _watcher = null;
                ScheduleRetryLocked();
            }
        }

        RunningChanged?.Invoke(this, false);
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
        }
        Stop();
    }
}
