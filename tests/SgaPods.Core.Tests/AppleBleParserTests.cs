using System.Buffers.Binary;
using SgaPods.Core.Models;
using SgaPods.Core.Protocol;
using Xunit;

namespace SgaPods.Core.Tests;

public sealed class AppleBleParserTests
{
    public static byte[] BuildPacket(
        ushort modelId = 0x2024,
        bool currInEar = false,
        bool bothInCase = false,
        bool anotInEar = false,
        bool broadcastFromLeft = true,
        byte currBattery = 8,
        byte anotBattery = 9,
        byte caseBattery = 7,
        bool currCharging = false,
        bool anotCharging = false,
        bool caseCharging = false,
        bool lidOpen = true,
        byte colorCode = 0x00)
    {
        var payload = new byte[27];
        payload[0] = 0x07;
        payload[1] = 0x19;
        payload[2] = 0x01;
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(3, 2), modelId);

        byte status = 0;
        if (currInEar) status |= 0x02;
        if (bothInCase) status |= 0x04;
        if (anotInEar) status |= 0x08;
        if (broadcastFromLeft) status |= 0x20;
        payload[5] = status;

        payload[6] = (byte)((currBattery & 0x0F) | ((anotBattery & 0x0F) << 4));

        byte bat2 = (byte)(caseBattery & 0x0F);
        if (currCharging) bat2 |= 0x10;
        if (anotCharging) bat2 |= 0x20;
        if (caseCharging) bat2 |= 0x40;
        payload[7] = bat2;

        payload[8] = lidOpen ? (byte)0x01 : (byte)0x09;
        payload[9] = colorCode;
        return payload;
    }

    [Theory]
    [InlineData((ushort)0x2002, AccessoryModel.AirPods1)]
    [InlineData((ushort)0x200F, AccessoryModel.AirPods2)]
    [InlineData((ushort)0x2013, AccessoryModel.AirPods3)]
    [InlineData((ushort)0x2019, AccessoryModel.AirPods4)]
    [InlineData((ushort)0x201B, AccessoryModel.AirPods4Anc)]
    [InlineData((ushort)0x2030, AccessoryModel.AirPods5)]
    [InlineData((ushort)0x2036, AccessoryModel.AirPods5)]
    [InlineData((ushort)0x200E, AccessoryModel.AirPodsPro)]
    [InlineData((ushort)0x2014, AccessoryModel.AirPodsPro2)]
    [InlineData((ushort)0x2024, AccessoryModel.AirPodsPro2UsbC)]
    [InlineData((ushort)0x2027, AccessoryModel.AirPodsPro3)]
    [InlineData((ushort)0x200A, AccessoryModel.AirPodsMax)]
    [InlineData((ushort)0x201F, AccessoryModel.AirPodsMaxUsbC)]
    [InlineData((ushort)0x202D, AccessoryModel.AirPodsMaxUsbC)]
    public void TryParse_MapsAllSupportedAirPodsModels(ushort modelId, AccessoryModel expected)
    {
        byte[] packet = BuildPacket(modelId: modelId);
        ParsedProximityPacket? parsed = AppleBleParser.TryParse(packet, 0x112233445566, -55, DateTimeOffset.UtcNow);

        Assert.NotNull(parsed);
        Assert.Equal(expected, parsed.Model);
    }

    [Fact]
    public void TryParse_FlipsSidesBasedOnBroadcastFromLeftFlag()
    {
        byte[] packetLeft = BuildPacket(
            broadcastFromLeft: true,
            currBattery: 9,
            anotBattery: 4,
            currCharging: true,
            anotCharging: false,
            currInEar: false,
            anotInEar: true);

        ParsedProximityPacket? leftBroadcast = AppleBleParser.TryParse(packetLeft, 1, -50, DateTimeOffset.UtcNow);
        Assert.NotNull(leftBroadcast);
        Assert.Equal(EarSide.Left, leftBroadcast.BroadcastingSide);
        Assert.Equal(90, leftBroadcast.LeftBattery.Percentage);
        Assert.True(leftBroadcast.LeftBattery.IsCharging);
        Assert.Equal(EarWearState.InCase, leftBroadcast.LeftEar);
        Assert.Equal(40, leftBroadcast.RightBattery.Percentage);
        Assert.False(leftBroadcast.RightBattery.IsCharging);
        Assert.Equal(EarWearState.InEar, leftBroadcast.RightEar);

        byte[] packetRight = BuildPacket(
            broadcastFromLeft: false,
            currBattery: 9,
            anotBattery: 4,
            currCharging: true,
            anotCharging: false,
            currInEar: false,
            anotInEar: true);

        ParsedProximityPacket? rightBroadcast = AppleBleParser.TryParse(packetRight, 1, -50, DateTimeOffset.UtcNow);
        Assert.NotNull(rightBroadcast);
        Assert.Equal(EarSide.Right, rightBroadcast.BroadcastingSide);
        Assert.Equal(40, rightBroadcast.LeftBattery.Percentage);
        Assert.Equal(EarWearState.InEar, rightBroadcast.LeftEar);
        Assert.Equal(90, rightBroadcast.RightBattery.Percentage);
        Assert.Equal(EarWearState.InCase, rightBroadcast.RightEar);
    }

    [Fact]
    public void TryParse_AppliesInEarChargingQuirkAndUnavailableNibbles()
    {
        byte[] packet = BuildPacket(
            currInEar: true,
            currCharging: true,
            anotBattery: 0x0F,
            caseBattery: 0x0A,
            lidOpen: false);

        ParsedProximityPacket? parsed = AppleBleParser.TryParse(packet, 1, -50, DateTimeOffset.UtcNow);
        Assert.NotNull(parsed);
        Assert.Equal(EarWearState.InCase, parsed.LeftEar);
        Assert.False(parsed.RightBattery.IsAvailable);
        Assert.Equal(EarWearState.Unknown, parsed.RightEar);
        Assert.Equal(100, parsed.CaseBattery.Percentage);
        Assert.False(parsed.IsLidOpen);
    }

    [Fact]
    public void TryParse_RejectsMalformedPackets()
    {
        byte[] valid = BuildPacket();

        Assert.Null(AppleBleParser.TryParse(valid.AsSpan(0, 26), 1, -50, DateTimeOffset.UtcNow));

        byte[] wrongType = (byte[])valid.Clone();
        wrongType[0] = 0x10;
        Assert.Null(AppleBleParser.TryParse(wrongType, 1, -50, DateTimeOffset.UtcNow));

        byte[] wrongLen = (byte[])valid.Clone();
        wrongLen[1] = 0x18;
        Assert.Null(AppleBleParser.TryParse(wrongLen, 1, -50, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void MaskAddress_HidesLeadingBytes()
    {
        Assert.Equal("XX:XX:XX:XX:XX:EF", AppleBleParser.MaskAddress(0x1122334455EFUL));
    }
}
