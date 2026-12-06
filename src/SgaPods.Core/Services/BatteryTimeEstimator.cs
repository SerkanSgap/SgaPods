using SgaPods.Core.Models;

namespace SgaPods.Core.Services;

/// <summary>
/// Estimates remaining playback battery time from 10%-stepped Apple BLE readings.
/// </summary>
public sealed class BatteryTimeEstimator
{
    private const int MaxSamplesPerSide = 4;
    private const double MinMinutesPer10Percent = 4.0;
    private const double MaxMinutesPer10Percent = 120.0;

    private sealed class SideTracker
    {
        public int? AnchorPercent { get; set; }
        public DateTimeOffset? AnchorTimestampUtc { get; set; }
        public Queue<double> MinutesPerPercentSamples { get; } = new();

        public void Reset()
        {
            AnchorPercent = null;
            AnchorTimestampUtc = null;
            MinutesPerPercentSamples.Clear();
        }
    }

    private readonly SideTracker _left = new();
    private readonly SideTracker _right = new();

    public void Reset()
    {
        _left.Reset();
        _right.Reset();
    }

    public void RecordSample(AccessorySnapshot? snapshot, DateTimeOffset nowUtc)
    {
        if (snapshot is null)
        {
            return;
        }

        UpdateSide(_left, snapshot.Left, nowUtc);
        if (snapshot.Model.HasChargingCase())
        {
            UpdateSide(_right, snapshot.Right, nowUtc);
        }
        else
        {
            _right.Reset();
        }
    }

    public TimeSpan? GetEstimatedRemaining(AccessorySnapshot? snapshot)
    {
        if (snapshot is null)
        {
            return null;
        }

        if (!snapshot.Model.HasChargingCase())
        {
            return EstimateSide(_left, snapshot.Left);
        }

        TimeSpan? leftEst = EstimateSide(_left, snapshot.Left);
        TimeSpan? rightEst = EstimateSide(_right, snapshot.Right);

        return (leftEst, rightEst) switch
        {
            (TimeSpan l, TimeSpan r) => l <= r ? l : r,
            (TimeSpan l, null) => l,
            (null, TimeSpan r) => r,
            _ => null
        };
    }

    private static void UpdateSide(SideTracker tracker, BatteryReading reading, DateTimeOffset nowUtc)
    {
        if (!reading.IsAvailable || reading.IsCharging || reading.Percentage is not int pct || pct <= 0)
        {
            tracker.Reset();
            return;
        }

        if (tracker.AnchorPercent is not int prevPct || tracker.AnchorTimestampUtc is not DateTimeOffset prevTime)
        {
            tracker.AnchorPercent = pct;
            tracker.AnchorTimestampUtc = nowUtc;
            return;
        }

        if (pct > prevPct)
        {
            // Percentage increased (e.g., fresh charge or transient swap): reset baseline
            tracker.Reset();
            tracker.AnchorPercent = pct;
            tracker.AnchorTimestampUtc = nowUtc;
            return;
        }

        if (pct < prevPct)
        {
            int deltaPct = prevPct - pct;
            double deltaMinutes = (nowUtc - prevTime).TotalMinutes;
            double minPer10Pct = deltaMinutes / (deltaPct / 10.0);

            if (deltaMinutes > 0 && minPer10Pct is >= MinMinutesPer10Percent and <= MaxMinutesPer10Percent)
            {
                tracker.MinutesPerPercentSamples.Enqueue(deltaMinutes / deltaPct);
                while (tracker.MinutesPerPercentSamples.Count > MaxSamplesPerSide)
                {
                    tracker.MinutesPerPercentSamples.Dequeue();
                }
            }

            tracker.AnchorPercent = pct;
            tracker.AnchorTimestampUtc = nowUtc;
        }
    }

    private static TimeSpan? EstimateSide(SideTracker tracker, BatteryReading reading)
    {
        if (!reading.IsAvailable || reading.IsCharging || reading.Percentage is not int pct || pct <= 0)
        {
            return null;
        }

        if (tracker.MinutesPerPercentSamples.Count == 0)
        {
            return null;
        }

        double avgMinutesPerPercent = tracker.MinutesPerPercentSamples.Average();
        double totalMinutes = pct * avgMinutesPerPercent;
        if (totalMinutes <= 0 || double.IsNaN(totalMinutes) || double.IsInfinity(totalMinutes))
        {
            return null;
        }

        return TimeSpan.FromMinutes(Math.Round(totalMinutes));
    }
}
