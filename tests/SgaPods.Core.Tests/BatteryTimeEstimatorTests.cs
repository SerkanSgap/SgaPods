using SgaPods.Core.Models;
using SgaPods.Core.Services;
using Xunit;

namespace SgaPods.Core.Tests;

public sealed class BatteryTimeEstimatorTests
{
    private static AccessorySnapshot MakeSnapshot(
        int leftPct,
        int rightPct,
        DateTimeOffset nowUtc,
        AccessoryModel model = AccessoryModel.AirPodsPro2UsbC,
        bool leftCharging = false,
        bool rightCharging = false)
    {
        return new AccessorySnapshot(
            Model: model,
            DisplayName: "AirPods Pro 2",
            Left: new BatteryReading(leftPct, leftCharging),
            Right: new BatteryReading(rightPct, rightCharging),
            Case: new BatteryReading(90, false),
            LeftEar: EarWearState.InEar,
            RightEar: EarWearState.InEar,
            BothInCase: false,
            IsLidOpen: false,
            Rssi: -52,
            PrimarySide: EarSide.Left,
            ColorCode: 0,
            LastSeenUtc: nowUtc,
            IsBluetoothConnected: true);
    }

    [Fact]
    public void GetEstimatedRemaining_ComputesFromRollingSteps_AndPicksMinimumBud()
    {
        var estimator = new BatteryTimeEstimator();
        DateTimeOffset t0 = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

        estimator.RecordSample(MakeSnapshot(90, 80, t0), t0);
        Assert.Null(estimator.GetEstimatedRemaining(MakeSnapshot(90, 80, t0)));

        // Left drops 10% in 30 min (3 min/%), Right drops 10% in 20 min (2 min/%)
        DateTimeOffset t1 = t0.AddMinutes(20);
        var s1 = MakeSnapshot(90, 70, t1);
        estimator.RecordSample(s1, t1);

        DateTimeOffset t2 = t0.AddMinutes(30);
        var s2 = MakeSnapshot(80, 70, t2);
        estimator.RecordSample(s2, t2);

        // Left est = 80 * 3 = 240 min; Right est = 70 * 2 = 140 min -> picks 140 min
        TimeSpan? est = estimator.GetEstimatedRemaining(s2);
        Assert.NotNull(est);
        Assert.Equal(140, (int)est!.Value.TotalMinutes);
    }

    [Fact]
    public void RecordSample_ResetsWhenChargingOrPercentageIncreases()
    {
        var estimator = new BatteryTimeEstimator();
        DateTimeOffset t0 = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

        estimator.RecordSample(MakeSnapshot(90, 90, t0), t0);
        var s1 = MakeSnapshot(80, 80, t0.AddMinutes(30));
        estimator.RecordSample(s1, t0.AddMinutes(30));
        Assert.NotNull(estimator.GetEstimatedRemaining(s1));

        // Put buds on charge -> clears estimates
        var chargingSnap = MakeSnapshot(80, 80, t0.AddMinutes(35), leftCharging: true, rightCharging: true);
        estimator.RecordSample(chargingSnap, t0.AddMinutes(35));
        Assert.Null(estimator.GetEstimatedRemaining(chargingSnap));
    }

    [Fact]
    public void RecordSample_IgnoresUnrealisticGlitchOrSleepGapSamples()
    {
        var estimator = new BatteryTimeEstimator();
        DateTimeOffset t0 = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

        estimator.RecordSample(MakeSnapshot(90, 90, t0), t0);

        // Too fast: 10% drop in 1 minute (below 4 min/10% floor)
        var fastSnap = MakeSnapshot(80, 80, t0.AddMinutes(1));
        estimator.RecordSample(fastSnap, t0.AddMinutes(1));
        Assert.Null(estimator.GetEstimatedRemaining(fastSnap));

        // Too slow: 10% drop after 5 hours sleep gap (above 120 min/10% ceiling)
        var gapSnap = MakeSnapshot(70, 70, t0.AddHours(5));
        estimator.RecordSample(gapSnap, t0.AddHours(5));
        Assert.Null(estimator.GetEstimatedRemaining(gapSnap));
    }

    [Fact]
    public void GetEstimatedRemaining_SupportsSingleBatteryAirPodsMax()
    {
        var estimator = new BatteryTimeEstimator();
        DateTimeOffset t0 = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

        estimator.RecordSample(MakeSnapshot(80, -1, t0, model: AccessoryModel.AirPodsMax), t0);
        var s1 = MakeSnapshot(70, -1, t0.AddMinutes(60), model: AccessoryModel.AirPodsMax);
        estimator.RecordSample(s1, t0.AddMinutes(60));

        TimeSpan? est = estimator.GetEstimatedRemaining(s1);
        Assert.NotNull(est);
        Assert.Equal(420, (int)est!.Value.TotalMinutes); // 70 * 6 min/%
    }
}
