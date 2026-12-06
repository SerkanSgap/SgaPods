using System.Buffers.Binary;
using SgaPods.Core.Models;

namespace SgaPods.Core.Protocol;

public sealed record ParsedProximityPacket(
    ulong BleAddress,
    short Rssi,
    AccessoryModel Model,
    EarSide BroadcastingSide,
    BatteryReading LeftBattery,
    BatteryReading RightBattery,
    BatteryReading CaseBattery,
    EarWearState LeftEar,
    EarWearState RightEar,
    bool BothInCase,
    bool IsLidOpen,
    byte ColorCode,
    DateTimeOffset TimestampUtc);

public static class AppleBleParser
{
    public const ushort AppleCompanyId = 0x004C;
    public const int ProximityPairingPacketLength = 27;
    private const byte ProximityPairingPacketType = 0x07;
    private const byte ExpectedRemainingLength = 0x19;

    public static ParsedProximityPacket? TryParse(
        ReadOnlySpan<byte> payload,
        ulong bleAddress,
        short rssi,
        DateTimeOffset timestampUtc)
    {
        if (payload.Length != ProximityPairingPacketLength)
        {
            return null;
        }

        if (payload[0] != ProximityPairingPacketType || payload[1] != ExpectedRemainingLength)
        {
            return null;
        }

        ushort modelId = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(3, 2));
        AccessoryModel model = AccessoryModelExtensions.FromAppleModelId(modelId);

        byte status = payload[5];
        bool currInEarRaw = (status & 0x02) != 0;
        bool bothInCase = (status & 0x04) != 0;
        bool anotInEarRaw = (status & 0x08) != 0;
        bool broadcastFromLeft = (status & 0x20) != 0;

        byte bat1 = payload[6];
        int currNibble = bat1 & 0x0F;
        int anotNibble = (bat1 >> 4) & 0x0F;

        byte bat2 = payload[7];
        int caseNibble = bat2 & 0x0F;
        bool currCharging = (bat2 & 0x10) != 0;
        bool anotCharging = (bat2 & 0x20) != 0;
        bool caseCharging = (bat2 & 0x40) != 0;

        byte lidByte = payload[8];
        bool isLidOpen = (lidByte & 0x08) == 0;
        byte colorCode = payload[9];

        BatteryReading currBattery = DecodeBattery(currNibble, currCharging);
        BatteryReading anotBattery = DecodeBattery(anotNibble, anotCharging);
        BatteryReading caseBattery = DecodeBattery(caseNibble, caseCharging);

        EarWearState currEar = DeriveEarState(currBattery, currInEarRaw, bothInCase);
        EarWearState anotEar = DeriveEarState(anotBattery, anotInEarRaw, bothInCase);

        EarSide broadcastingSide = broadcastFromLeft ? EarSide.Left : EarSide.Right;
        BatteryReading leftBattery = broadcastFromLeft ? currBattery : anotBattery;
        BatteryReading rightBattery = broadcastFromLeft ? anotBattery : currBattery;
        EarWearState leftEar = broadcastFromLeft ? currEar : anotEar;
        EarWearState rightEar = broadcastFromLeft ? anotEar : currEar;

        return new ParsedProximityPacket(
            BleAddress: bleAddress,
            Rssi: rssi,
            Model: model,
            BroadcastingSide: broadcastingSide,
            LeftBattery: leftBattery,
            RightBattery: rightBattery,
            CaseBattery: caseBattery,
            LeftEar: leftEar,
            RightEar: rightEar,
            BothInCase: bothInCase,
            IsLidOpen: isLidOpen,
            ColorCode: colorCode,
            TimestampUtc: timestampUtc);
    }

    public static string MaskAddress(ulong address)
    {
        byte lastByte = (byte)(address & 0xFF);
        return $"XX:XX:XX:XX:XX:{lastByte:X2}";
    }

    private static BatteryReading DecodeBattery(int nibble, bool isCharging)
    {
        if (nibble < 0 || nibble > 10)
        {
            return BatteryReading.Unavailable;
        }

        return new BatteryReading(nibble * 10, isCharging, BatterySource.Ble);
    }

    private static EarWearState DeriveEarState(BatteryReading battery, bool rawInEar, bool bothInCase)
    {
        if (!battery.IsAvailable)
        {
            return EarWearState.Unknown;
        }

        // Apple Continuity quirk: a charging pod can report inEar=1 spuriously.
        if (battery.IsCharging || bothInCase)
        {
            return EarWearState.InCase;
        }

        return rawInEar ? EarWearState.InEar : EarWearState.OutOfEar;
    }
}
