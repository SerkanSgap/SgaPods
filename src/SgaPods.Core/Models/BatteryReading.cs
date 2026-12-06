namespace SgaPods.Core.Models;

public readonly record struct BatteryReading(
    int? Percentage,
    bool IsCharging,
    BatterySource Source = BatterySource.Ble)
{
    public static BatteryReading Unavailable => new(null, false, BatterySource.Ble);

    public bool IsAvailable => Percentage is >= 0 and <= 100;
}
