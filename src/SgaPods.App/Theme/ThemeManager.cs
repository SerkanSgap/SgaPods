using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using SgaPods.Core.Models;
using SgaPods.Windows.SystemIntegration;

namespace SgaPods.App.Theme;

public sealed class ThemeManager : IDisposable
{
    private readonly WindowsThemeDetector _detector = new();
    private AppThemeMode _mode = AppThemeMode.System;
    private bool _isDarkMode;
    private bool _disposed;

    public event EventHandler<bool>? ThemeChanged;

    public bool IsDarkMode => _isDarkMode;

    public ThemeManager()
    {
        _detector.SystemDarkModeChanged += (_, _) =>
        {
            if (_mode == AppThemeMode.System)
            {
                Application.Current?.Dispatcher.BeginInvoke(() => ApplyMode(_mode));
            }
        };
    }

    public void ApplyMode(AppThemeMode mode)
    {
        _mode = mode;
        bool dark = mode switch
        {
            AppThemeMode.Dark => true,
            AppThemeMode.Light => false,
            _ => WindowsThemeDetector.IsSystemDarkMode()
        };

        _isDarkMode = dark;
        var themeUri = new Uri(
            dark ? "pack://application:,,,/Theme/DarkTheme.xaml" : "pack://application:,,,/Theme/LightTheme.xaml",
            UriKind.Absolute);
        var fluentUri = new Uri(
            "pack://application:,,,/Theme/FluentControls.xaml",
            UriKind.Absolute);

        if (Application.Current is not null)
        {
            var dictionaries = Application.Current.Resources.MergedDictionaries;
            dictionaries.Clear();
            dictionaries.Add(new ResourceDictionary { Source = themeUri });
            dictionaries.Add(new ResourceDictionary { Source = fluentUri });

            foreach (Window window in Application.Current.Windows)
            {
                bool useMica = window.Tag is string tag && tag == "UseMica";
                ApplyToWindow(window, enableMica: useMica);
            }
        }

        ThemeChanged?.Invoke(this, dark);
    }

    public void ApplyToWindow(Window window, bool enableMica = false)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        if (enableMica)
        {
            window.Tag = "UseMica";
            if (DwmWindowHelper.TryEnableMica(hwnd, _isDarkMode))
            {
                window.Background = Brushes.Transparent;
                if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target)
                {
                    target.BackgroundColor = Colors.Transparent;
                }
                return;
            }

            window.SetResourceReference(Control.BackgroundProperty, "WindowBackgroundBrush");
            return;
        }

        if (window.AllowsTransparency)
        {
            DwmWindowHelper.ApplyWindowChrome(hwnd, _isDarkMode, roundedCorners: true);
        }
        else
        {
            DwmWindowHelper.ApplyPopupBorder(hwnd, _isDarkMode);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _detector.Dispose();
    }
}
