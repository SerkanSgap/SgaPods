using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SgaPods.Core.Models;

namespace SgaPods.App.Controls;

public partial class BatteryRingControl : UserControl
{
    public BatteryRingControl()
    {
        InitializeComponent();
    }

    public void Update(string label, BatteryReading reading)
    {
        TitleText.Text = label;

        if (!reading.IsAvailable)
        {
            PercentText.Text = "--";
            ChargingBolt.Visibility = Visibility.Collapsed;
            ProgressArc.Data = null;
            return;
        }

        int pct = Math.Clamp(reading.Percentage!.Value, 0, 100);
        PercentText.Text = $"{pct}%";
        ChargingBolt.Visibility = reading.IsCharging ? Visibility.Visible : Visibility.Collapsed;

        string brushKey = pct <= 15
            ? "DangerBrush"
            : pct <= 30
                ? "WarningBrush"
                : "SuccessBrush";

        if (TryFindResource(brushKey) is Brush brush)
        {
            ProgressArc.Stroke = brush;
        }

        ProgressArc.Data = BuildArcGeometry(pct);
    }

    private static Geometry? BuildArcGeometry(int percentage)
    {
        if (percentage <= 0)
        {
            return null;
        }

        const double center = 30.0;
        const double radius = 27.5;
        double angle = percentage >= 100 ? 359.9 : percentage * 3.6;

        double startRad = -Math.PI / 2.0;
        double endRad = startRad + (angle * Math.PI / 180.0);

        Point start = new(center + radius * Math.Cos(startRad), center + radius * Math.Sin(startRad));
        Point end = new(center + radius * Math.Cos(endRad), center + radius * Math.Sin(endRad));

        var segment = new ArcSegment(
            end,
            new Size(radius, radius),
            rotationAngle: 0,
            isLargeArc: angle > 180.0,
            sweepDirection: SweepDirection.Clockwise,
            isStroked: true);

        var figure = new PathFigure(start, new[] { segment }, closed: false);
        return new PathGeometry(new[] { figure });
    }
}
