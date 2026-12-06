namespace SgaPods.Core.Abstractions;

public sealed record RawBleAdvertisement(
    ulong BleAddress,
    short Rssi,
    byte[] Payload,
    DateTimeOffset TimestampUtc);

public interface IBleScanner : IDisposable
{
    event EventHandler<RawBleAdvertisement>? AdvertisementReceived;
    event EventHandler<bool>? RunningChanged;

    bool IsRunning { get; }

    void Start();
    void Stop();
}
