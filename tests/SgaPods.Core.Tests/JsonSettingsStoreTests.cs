using SgaPods.Core.Models;
using SgaPods.Core.Services;
using Xunit;

namespace SgaPods.Core.Tests;

public sealed class JsonSettingsStoreTests : IDisposable
{
    private readonly string _tempRoot;

    public JsonSettingsStoreTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"SgaPods_Şükrü_Öğrenci_Çalışma_{Guid.NewGuid():N}");
    }

    [Fact]
    public void SaveAndLoad_WorksInTurkishUnicodePaths()
    {
        var store = new JsonSettingsStore(_tempRoot);
        var original = new AppSettings
        {
            BoundDeviceAddress = 0x112233445566UL,
            BoundDeviceName = "Serkan'ın AirPods Pro'su",
            AutoPauseOnEarRemove = false,
            EarDebounceMs = 600,
            PopupOnLidOpen = false,
            AutoConnectOnAudioPlay = true,
            LowBatteryAlertEnabled = true,
            LowBatteryThreshold = 15,
            RssiFloor = -75,
            ThemeMode = AppThemeMode.Dark,
            TrayBatteryStyle = TrayBatteryStyle.PercentageWhenLow,
            Language = "tr",
            AutoStart = true
        };

        store.Save(original);
        string rawJson = File.ReadAllText(store.SettingsFilePath);
        Assert.Contains("Ctrl+Alt+A", rawJson);
        Assert.DoesNotContain("\\u002B", rawJson);

        AppSettings loaded = store.Load();

        Assert.Equal(original.BoundDeviceAddress, loaded.BoundDeviceAddress);
        Assert.Equal(original.BoundDeviceName, loaded.BoundDeviceName);
        Assert.Equal(original.AutoPauseOnEarRemove, loaded.AutoPauseOnEarRemove);
        Assert.Equal(original.EarDebounceMs, loaded.EarDebounceMs);
        Assert.Equal(original.PopupOnLidOpen, loaded.PopupOnLidOpen);
        Assert.Equal(original.AutoConnectOnAudioPlay, loaded.AutoConnectOnAudioPlay);
        Assert.Equal(original.LowBatteryThreshold, loaded.LowBatteryThreshold);
        Assert.Equal(original.RssiFloor, loaded.RssiFloor);
        Assert.Equal(original.ThemeMode, loaded.ThemeMode);
        Assert.Equal(original.TrayBatteryStyle, loaded.TrayBatteryStyle);
        Assert.Equal(original.Language, loaded.Language);
        Assert.Equal(original.AutoStart, loaded.AutoStart);
    }

    [Fact]
    public void Load_CorruptJsonFallsBackToDefaults()
    {
        Directory.CreateDirectory(_tempRoot);
        var store = new JsonSettingsStore(_tempRoot);
        File.WriteAllText(store.SettingsFilePath, "{ not valid json !!!");

        AppSettings loaded = store.Load();
        Assert.True(loaded.AutoPauseOnEarRemove);
        Assert.Equal(300, loaded.EarDebounceMs);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); } catch { }
        }
    }
}
