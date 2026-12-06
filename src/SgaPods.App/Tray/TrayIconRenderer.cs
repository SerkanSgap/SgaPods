using System;
using System.Runtime.InteropServices;
using Drawing = System.Drawing;

namespace SgaPods.App.Tray;

public static class TrayIconRenderer
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public static Drawing.Icon CreateIcon(int? batteryPercent, bool isDarkTheme)
    {
        using var bitmap = new Drawing.Bitmap(32, 32);
        using var g = Drawing.Graphics.FromImage(bitmap);
        g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.TextRenderingHint = Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.Clear(Drawing.Color.Transparent);

        if (batteryPercent is int pct)
        {
            Drawing.Color badgeColor = pct <= 15
                ? Drawing.Color.FromArgb(220, 38, 38)
                : pct <= 30
                    ? Drawing.Color.FromArgb(217, 119, 6)
                    : Drawing.Color.FromArgb(22, 163, 74);

            using var bgBrush = new Drawing.SolidBrush(badgeColor);
            using var rectPath = CreateRoundedRect(new Drawing.RectangleF(1, 3, 30, 26), 7f);
            g.FillPath(bgBrush, rectPath);

            string text = pct >= 100 ? "100" : pct.ToString();
            float fontSize = pct >= 100 ? 9.5f : 12.5f;
            using var font = new Drawing.Font("Segoe UI", fontSize, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Point);
            using var textBrush = new Drawing.SolidBrush(Drawing.Color.White);
            using var sf = new Drawing.StringFormat
            {
                Alignment = Drawing.StringAlignment.Center,
                LineAlignment = Drawing.StringAlignment.Center
            };
            g.DrawString(text, font, textBrush, new Drawing.RectangleF(0, 3, 32, 26), sf);
        }
        else
        {
            Drawing.Color primary = isDarkTheme
                ? Drawing.Color.FromArgb(240, 244, 248)
                : Drawing.Color.FromArgb(26, 32, 44);
            Drawing.Color accent = isDarkTheme
                ? Drawing.Color.FromArgb(96, 205, 255)
                : Drawing.Color.FromArgb(0, 120, 212);

            using var bandPen = new Drawing.Pen(primary, 3f)
            {
                StartCap = Drawing.Drawing2D.LineCap.Round,
                EndCap = Drawing.Drawing2D.LineCap.Round
            };
            g.DrawArc(bandPen, 5, 5, 22, 20, 180, 180);

            using var cupBrush = new Drawing.SolidBrush(accent);
            g.FillEllipse(cupBrush, 3, 14, 7, 12);
            g.FillEllipse(cupBrush, 22, 14, 7, 12);
        }

        IntPtr hIcon = bitmap.GetHicon();
        try
        {
            using var temp = Drawing.Icon.FromHandle(hIcon);
            return (Drawing.Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static Drawing.Drawing2D.GraphicsPath CreateRoundedRect(Drawing.RectangleF rect, float radius)
    {
        var path = new Drawing.Drawing2D.GraphicsPath();
        float d = radius * 2f;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
