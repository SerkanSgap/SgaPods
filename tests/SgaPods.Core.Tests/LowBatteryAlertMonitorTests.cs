using SgaPods.Core.Alerts;
using SgaPods.Core.Models;
using Xunit;

namespace SgaPods.Core.Tests;

public sealed class LowBatteryAlertMonitorTests
{
    private static AccessorySnapshot MakeSnapshot(int left, bool leftCharging, int right = 80, int kase = 80) =>
        new(
            Model: AccessoryModel.AirPodsPro2,
            DisplayName: "AirPods Pro 2",
            Left: new BatteryReading(left, leftCharging),
            Right: new BatteryReading(right, false),
            Case: new BatteryReading(kase, false),
            LeftEar: EarWearState.InEar,
            RightEar: EarWearState.InEar,
            BothInCase: false,
            IsLidOpen: true,
            Rssi: -50,
            PrimarySide: EarSide.Left,
            ColorCode: 0,
            LastSeenUtc: DateTimeOffset.UtcNow,
            IsBluetoothConnected: true);

    [Fact]
    public void FiresOnceAtThresholdAndRearmsAfterHysteresisOrCharging()
    {
        var monitor = new LowBatteryAlertMonitor();

        var first = monitor.Evaluate(MakeSnapshot(20, false), enabled: true, threshold: 20);
        Assert.Single(first);
        Assert.Equal(BatteryComponentKind.Left, first[0].Component);
        Assert.Equal(20, first[0].Percentage);

        // Does not re-fire while still low
        Assert.Empty(monitor.Evaluate(MakeSnapshot(10, false), enabled: true, threshold: 20));

        // 22% is within hysteresis (< 25%), still suppressed
        Assert.Empty(monitor.Evaluate(MakeSnapshot(22, false), enabled: true, threshold: 20));

        // Charging rearms
        Assert.Empty(monitor.Evaluate(MakeSnapshot(15, true), enabled: true, threshold: 20));

        // Drops again while not charging -> fires again
        var retriggered = monitor.Evaluate(MakeSnapshot(15, false), enabled: true, threshold: 20);
        Assert.Single(retriggered);
    }
}
