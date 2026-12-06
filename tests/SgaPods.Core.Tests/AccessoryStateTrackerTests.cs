using SgaPods.Core.Models;
using SgaPods.Core.Protocol;
using Xunit;

namespace SgaPods.Core.Tests;

public sealed class AccessoryStateTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void MergesLeftAndRightBroadcastsIntoSingleSnapshot()
    {
        var tracker = new AccessoryStateTracker();
        tracker.Configure(-80, 300);

        var leftPkt = AppleBleParser.TryParse(
            AppleBleParserTests.BuildPacket(broadcastFromLeft: true, currBattery: 8, anotBattery: 0x0F, caseBattery: 6),
            0xAA01, -55, T0)!;
        var rightPkt = AppleBleParser.TryParse(
            AppleBleParserTests.BuildPacket(broadcastFromLeft: false, currBattery: 7, anotBattery: 0x0F, caseBattery: 0x0F),
            0xAA02, -58, T0.AddMilliseconds(100))!;

        var res1 = tracker.ProcessPacket(leftPkt);
        var res2 = tracker.ProcessPacket(rightPkt);

        Assert.NotNull(res1);
        Assert.NotNull(res2);
        Assert.Equal(80, res2.Snapshot.Left.Percentage);
        Assert.Equal(70, res2.Snapshot.Right.Percentage);
        Assert.Equal(60, res2.Snapshot.Case.Percentage);
    }

    [Fact]
    public void EnforcesRssiFloorForUnknownAddress_ButAcceptsKnownAddressBelowFloor()
    {
        var tracker = new AccessoryStateTracker();
        tracker.Configure(-70, 300);

        var weakUnknown = AppleBleParser.TryParse(AppleBleParserTests.BuildPacket(), 0xAA01, -85, T0)!;
        Assert.Null(tracker.ProcessPacket(weakUnknown));

        var strongKnown = AppleBleParser.TryParse(AppleBleParserTests.BuildPacket(), 0xAA01, -50, T0.AddSeconds(1))!;
        Assert.NotNull(tracker.ProcessPacket(strongKnown));

        var weakKnown = AppleBleParser.TryParse(AppleBleParserTests.BuildPacket(currBattery: 7), 0xAA01, -88, T0.AddSeconds(2))!;
        Assert.NotNull(tracker.ProcessPacket(weakKnown));
    }

    [Fact]
    public void IgnoresDifferentModelAndConflictingStrangerPacket()
    {
        var tracker = new AccessoryStateTracker();
        tracker.Configure(-80, 300);

        var first = AppleBleParser.TryParse(
            AppleBleParserTests.BuildPacket(modelId: 0x2024, currBattery: 9, anotBattery: 9),
            0xAA01, -55, T0)!;
        Assert.NotNull(tracker.ProcessPacket(first));

        var otherModel = AppleBleParser.TryParse(
            AppleBleParserTests.BuildPacket(modelId: 0x2013, currBattery: 9, anotBattery: 9),
            0xBB01, -45, T0.AddSeconds(1))!;
        Assert.Null(tracker.ProcessPacket(otherModel));

        var conflictingBatteryWeaker = AppleBleParser.TryParse(
            AppleBleParserTests.BuildPacket(modelId: 0x2024, currBattery: 2, anotBattery: 2),
            0xCC01, -60, T0.AddSeconds(1))!;
        Assert.Null(tracker.ProcessPacket(conflictingBatteryWeaker));
    }

    [Fact]
    public void ExpiresStaleDeviceAfterTimeout()
    {
        var tracker = new AccessoryStateTracker();
        tracker.Configure(-80, 300);

        var pkt = AppleBleParser.TryParse(AppleBleParserTests.BuildPacket(), 0xAA01, -50, T0)!;
        Assert.NotNull(tracker.ProcessPacket(pkt));
        Assert.False(tracker.CheckExpiry(T0.AddSeconds(5)));
        Assert.True(tracker.CheckExpiry(T0.AddSeconds(11)));
        Assert.Null(tracker.CurrentSnapshot);
    }

    [Fact]
    public void EmitsLidPopupOnClosedToOpenWithCooldown()
    {
        var tracker = new AccessoryStateTracker();
        tracker.Configure(-80, 300);

        var closed = AppleBleParser.TryParse(
            AppleBleParserTests.BuildPacket(bothInCase: true, currCharging: true, anotCharging: true, lidOpen: false),
            0xAA01, -50, T0)!;
        var resClosed = tracker.ProcessPacket(closed);
        Assert.Null(resClosed!.LidOpenedTransition);

        var opened = AppleBleParser.TryParse(
            AppleBleParserTests.BuildPacket(bothInCase: true, currCharging: true, anotCharging: true, lidOpen: true),
            0xAA01, -50, T0.AddSeconds(1))!;
        Assert.True(tracker.ProcessPacket(opened)!.LidOpenedTransition);

        var reClosed = AppleBleParser.TryParse(
            AppleBleParserTests.BuildPacket(bothInCase: true, currCharging: true, anotCharging: true, lidOpen: false),
            0xAA01, -50, T0.AddSeconds(2))!;
        Assert.False(tracker.ProcessPacket(reClosed)!.LidOpenedTransition);

        // Within 8s cooldown -> suppressed
        var reOpenedEarly = AppleBleParser.TryParse(
            AppleBleParserTests.BuildPacket(bothInCase: true, currCharging: true, anotCharging: true, lidOpen: true),
            0xAA01, -50, T0.AddSeconds(4))!;
        Assert.Null(tracker.ProcessPacket(reOpenedEarly)!.LidOpenedTransition);

        // After cooldown -> fires
        var reClosed2 = AppleBleParser.TryParse(
            AppleBleParserTests.BuildPacket(bothInCase: true, currCharging: true, anotCharging: true, lidOpen: false),
            0xAA01, -50, T0.AddSeconds(11))!;
        tracker.ProcessPacket(reClosed2);
        var reOpenedAfterCooldown = AppleBleParser.TryParse(
            AppleBleParserTests.BuildPacket(bothInCase: true, currCharging: true, anotCharging: true, lidOpen: true),
            0xAA01, -50, T0.AddSeconds(12))!;
        Assert.True(tracker.ProcessPacket(reOpenedAfterCooldown)!.LidOpenedTransition);
    }

    [Fact]
    public void EarDetectionDebounce_RequiresStabilityAndCancelsTransientBlip()
    {
        var tracker = new AccessoryStateTracker();
        tracker.Configure(-80, 300);

        var inEar = AppleBleParser.TryParse(
            AppleBleParserTests.BuildPacket(currInEar: true, anotInEar: true),
            0xAA01, -50, T0)!;
        Assert.Null(tracker.ProcessPacket(inEar)!.DebouncedAggregateEarTransition);

        // Brief transient out-of-ear blip
        var outOfEar = AppleBleParser.TryParse(
            AppleBleParserTests.BuildPacket(currInEar: false, anotInEar: false),
            0xAA01, -50, T0.AddMilliseconds(100))!;
        Assert.Null(tracker.ProcessPacket(outOfEar)!.DebouncedAggregateEarTransition);
        Assert.Null(tracker.EvaluatePendingDebounce(T0.AddMilliseconds(250)));

        // Back in ear before 300ms -> cancels pending transition
        var backInEar = AppleBleParser.TryParse(
            AppleBleParserTests.BuildPacket(currInEar: true, anotInEar: true),
            0xAA01, -50, T0.AddMilliseconds(260))!;
        tracker.ProcessPacket(backInEar);
        Assert.Null(tracker.EvaluatePendingDebounce(T0.AddMilliseconds(600)));

        // Sustained removal >= 300ms -> fires OutOfEar
        var sustainedOut = AppleBleParser.TryParse(
            AppleBleParserTests.BuildPacket(currInEar: false, anotInEar: false),
            0xAA01, -50, T0.AddSeconds(1))!;
        tracker.ProcessPacket(sustainedOut);
        Assert.Null(tracker.EvaluatePendingDebounce(T0.AddMilliseconds(1250)));
        Assert.Equal(EarWearState.OutOfEar, tracker.EvaluatePendingDebounce(T0.AddMilliseconds(1350)));
    }

    [Fact]
    public void AnyEarRemovedMode_PausesWhenOneBudRemoved_AndAllowsSingleBudInCase()
    {
        var tracker = new AccessoryStateTracker();
        tracker.Configure(-80, 300, earPauseMode: EarPauseMode.AnyEarRemoved);

        // Baseline: both in ear
        var bothIn = AppleBleParser.TryParse(
            AppleBleParserTests.BuildPacket(currInEar: true, anotInEar: true),
            0xAA01, -50, T0)!;
        Assert.Null(tracker.ProcessPacket(bothIn)!.DebouncedAggregateEarTransition);

        // Take right bud out while left stays in -> should pause (OutOfEar) after debounce
        var oneOut = AppleBleParser.TryParse(
            AppleBleParserTests.BuildPacket(broadcastFromLeft: true, currInEar: true, anotInEar: false),
            0xAA01, -50, T0.AddSeconds(1))!;
        tracker.ProcessPacket(oneOut);
        Assert.Equal(EarWearState.OutOfEar, tracker.EvaluatePendingDebounce(T0.AddMilliseconds(1350)));

        // Re-insert right bud -> resumes InEar
        var bothBack = AppleBleParser.TryParse(
            AppleBleParserTests.BuildPacket(currInEar: true, anotInEar: true),
            0xAA01, -50, T0.AddSeconds(2))!;
        tracker.ProcessPacket(bothBack);
        Assert.Equal(EarWearState.InEar, tracker.EvaluatePendingDebounce(T0.AddMilliseconds(2350)));

        // Deliberate single-ear listening (left InEar, right charging InCase) -> remains InEar
        var singleInCase = AppleBleParser.TryParse(
            AppleBleParserTests.BuildPacket(broadcastFromLeft: true, currInEar: true, anotInEar: false, anotCharging: true),
            0xAA01, -50, T0.AddSeconds(3))!;
        tracker.ProcessPacket(singleInCase);
        Assert.Null(tracker.EvaluatePendingDebounce(T0.AddMilliseconds(3500)));

        // Remove the active single ear -> pauses
        var singleOut = AppleBleParser.TryParse(
            AppleBleParserTests.BuildPacket(broadcastFromLeft: true, currInEar: false, anotInEar: false, anotCharging: true),
            0xAA01, -50, T0.AddSeconds(4))!;
        tracker.ProcessPacket(singleOut);
        Assert.Equal(EarWearState.OutOfEar, tracker.EvaluatePendingDebounce(T0.AddMilliseconds(4350)));
    }

    [Fact]
    public void RollingRssiWindow_ResistsModerateStrangerConflict()
    {
        var tracker = new AccessoryStateTracker();
        tracker.Configure(-85, 300);

        for (int i = 0; i < 4; i++)
        {
            var pkt = AppleBleParser.TryParse(
                AppleBleParserTests.BuildPacket(modelId: 0x2024, currBattery: 9, anotBattery: 9),
                0xAA01, -55, T0.AddMilliseconds(i * 100))!;
            Assert.NotNull(tracker.ProcessPacket(pkt));
        }

        // Stranger only 8 dB higher than rolling avg (-55 vs -47): must be rejected (requires +12 dB hysteresis)
        var strangerWeakSpike = AppleBleParser.TryParse(
            AppleBleParserTests.BuildPacket(modelId: 0x2024, currBattery: 3, anotBattery: 3),
            0xBB01, -47, T0.AddSeconds(1))!;
        Assert.Null(tracker.ProcessPacket(strangerWeakSpike));

        // Stranger >= +12 dB stronger (-42 vs -55) -> accepted
        var strangerMuchStronger = AppleBleParser.TryParse(
            AppleBleParserTests.BuildPacket(modelId: 0x2024, currBattery: 3, anotBattery: 3),
            0xCC01, -42, T0.AddSeconds(2))!;
        Assert.NotNull(tracker.ProcessPacket(strangerMuchStronger));
    }
}
