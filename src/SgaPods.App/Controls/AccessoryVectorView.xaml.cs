using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using SgaPods.Core.Models;

namespace SgaPods.App.Controls;

public partial class AccessoryVectorView : UserControl
{
    private static readonly Dictionary<AccessoryFormFactor, BitmapImage?> ImageCache = new();
    private readonly DoubleAnimation _floatAnimation;
    private bool _floating;

    public AccessoryVectorView()
    {
        InitializeComponent();

        _floatAnimation = new DoubleAnimation
        {
            From = -2.5,
            To = 2.5,
            Duration = TimeSpan.FromSeconds(1.8),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
    }

    public bool HasLoadedRenderImage { get; private set; }

    public void Update(AccessoryModel model, bool isChargingOrConnected)
    {
        AccessoryFormFactor factor = model.GetFormFactor();
        BitmapImage? hero = GetOrLoadAsset(factor);

        if (hero is not null)
        {
            HeroImage.Source = hero;
            HeroImage.Visibility = Visibility.Visible;
            StemBudsCanvas.Visibility = Visibility.Collapsed;
            ProBudsCanvas.Visibility = Visibility.Collapsed;
            OverEarCanvas.Visibility = Visibility.Collapsed;
            HasLoadedRenderImage = true;
        }
        else
        {
            HeroImage.Visibility = Visibility.Collapsed;
            HasLoadedRenderImage = false;
            StemBudsCanvas.Visibility = factor == AccessoryFormFactor.StemBuds ? Visibility.Visible : Visibility.Collapsed;
            ProBudsCanvas.Visibility = factor == AccessoryFormFactor.ProBuds ? Visibility.Visible : Visibility.Collapsed;
            OverEarCanvas.Visibility = factor == AccessoryFormFactor.OverEarHeadphones ? Visibility.Visible : Visibility.Collapsed;

            string ledResource = isChargingOrConnected ? "SuccessBrush" : "DeviceShadeBrush";
            if (TryFindResource(ledResource) is Brush ledBrush)
            {
                StemCaseLed.Fill = ledBrush;
                ProCaseLed.Fill = ledBrush;
            }
        }

        if (isChargingOrConnected)
        {
            GlowInnerStop.Color = Color.FromRgb(0x4A, 0xDE, 0x80);
            AmbientGlow.Opacity = 0.28;
        }
        else
        {
            GlowInnerStop.Color = Color.FromRgb(0x60, 0xCD, 0xFF);
            AmbientGlow.Opacity = 0.14;
        }
    }

    public void SetFloating(bool enable)
    {
        if (_floating == enable)
        {
            return;
        }
        _floating = enable;

        if (enable)
        {
            FloatTransform.BeginAnimation(TranslateTransform.YProperty, _floatAnimation);
        }
        else
        {
            FloatTransform.BeginAnimation(TranslateTransform.YProperty, null);
            FloatTransform.Y = 0;
        }
    }

    private static BitmapImage? GetOrLoadAsset(AccessoryFormFactor factor)
    {
        if (ImageCache.TryGetValue(factor, out BitmapImage? cached))
        {
            return cached;
        }

        string fileName = factor switch
        {
            AccessoryFormFactor.ProBuds => "airpods_pro.png",
            AccessoryFormFactor.OverEarHeadphones => "airpods_max.png",
            _ => "airpods_stem.png"
        };

        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri($"pack://application:,,,/Assets/{fileName}", UriKind.Absolute);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            ImageCache[factor] = bmp;
            return bmp;
        }
        catch
        {
            ImageCache[factor] = null;
            return null;
        }
    }
}
