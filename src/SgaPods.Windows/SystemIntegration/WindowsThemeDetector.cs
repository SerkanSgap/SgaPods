using Microsoft.Win32;

namespace SgaPods.Windows.SystemIntegration;

public sealed class WindowsThemeDetector : IDisposable
{
    private const string PersonalizeKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AppsUseLightThemeValue = "AppsUseLightTheme";
    private bool _disposed;

    public event EventHandler<bool>? SystemDarkModeChanged;

    public WindowsThemeDetector()
    {
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    public static bool IsSystemDarkMode()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath, writable: false);
            object? value = key?.GetValue(AppsUseLightThemeValue);
            return value is int intVal && intVal == 0;
        }
        catch
        {
            return false;
        }
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General)
        {
            SystemDarkModeChanged?.Invoke(this, IsSystemDarkMode());
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }
}
