using SgaPods.Core.Models;

namespace SgaPods.Core.Alerts;

public enum BatteryComponentKind
{
    Left,
    Right,
    Case
}

public sealed record LowBatteryAlert(BatteryComponentKind Component, int Percentage);

public sealed class LowBatteryAlertMonitor
{
    private const int RearmHysteresis = 5;

    private readonly HashSet<BatteryComponentKind> _alerted = new();

    public void Reset() => _alerted.Clear();

    public IReadOnlyList<LowBatteryAlert> Evaluate(
        AccessorySnapshot snapshot,
        bool enabled,
        int threshold)
    {
        if (!enabled)
        {
            _alerted.Clear();
            return Array.Empty<LowBatteryAlert>();
        }

        int clampedThreshold = Math.Clamp(threshold, 5, 50);
        var alerts = new List<LowBatteryAlert>();

        CheckComponent(BatteryComponentKind.Left, snapshot.Left, clampedThreshold, alerts);
        if (snapshot.Model.HasChargingCase())
        {
            CheckComponent(BatteryComponentKind.Right, snapshot.Right, clampedThreshold, alerts);
            CheckComponent(BatteryComponentKind.Case, snapshot.Case, clampedThreshold, alerts);
        }

        return alerts;
    }

    private void CheckComponent(
        BatteryComponentKind kind,
        BatteryReading reading,
        int threshold,
        List<LowBatteryAlert> alerts)
    {
        if (!reading.IsAvailable)
        {
            return;
        }

        int level = reading.Percentage!.Value;
        if (reading.IsCharging || level >= threshold + RearmHysteresis)
        {
            _alerted.Remove(kind);
            return;
        }

        if (level <= threshold && _alerted.Add(kind))
        {
            alerts.Add(new LowBatteryAlert(kind, level));
        }
    }
}
