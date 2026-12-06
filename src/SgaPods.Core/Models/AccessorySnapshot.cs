namespace SgaPods.Core.Models;

public sealed record AccessorySnapshot(
    AccessoryModel Model,
    string DisplayName,
    BatteryReading Left,
    BatteryReading Right,
    BatteryReading Case,
    EarWearState LeftEar,
    EarWearState RightEar,
    bool BothInCase,
    bool IsLidOpen,
    short Rssi,
    EarSide? PrimarySide,
    byte ColorCode,
    DateTimeOffset LastSeenUtc,
    bool IsBluetoothConnected)
{
    public int? MinimumPodBattery
    {
        get
        {
            if (!Model.HasChargingCase())
            {
                return Left.IsAvailable ? Left.Percentage : Right.Percentage;
            }

            return (Left.IsAvailable, Right.IsAvailable) switch
            {
                (true, true) => Math.Min(Left.Percentage!.Value, Right.Percentage!.Value),
                (true, false) => Left.Percentage,
                (false, true) => Right.Percentage,
                _ => null
            };
        }
    }

    public bool AnyInEar => LeftEar == EarWearState.InEar || RightEar == EarWearState.InEar;
}
