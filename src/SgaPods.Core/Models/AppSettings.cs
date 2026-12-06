namespace SgaPods.Core.Models;

public enum AppThemeMode
{
    System = 0,
    Light = 1,
    Dark = 2
}

public enum TrayBatteryStyle
{
    PercentageWhenConnected = 0,
    IconOnly = 1,
    PercentageWhenLow = 2
}

public enum EarPauseMode
{
    BothEarsRemoved = 0,
    AnyEarRemoved = 1
}

public sealed class AppSettings
{
    public ulong BoundDeviceAddress { get; set; }
    public string BoundDeviceName { get; set; } = string.Empty;
    public bool AutoBindAppleDevice { get; set; } = true;
    public bool AutoPauseOnEarRemove { get; set; } = true;
    public EarPauseMode EarPauseMode { get; set; } = EarPauseMode.AnyEarRemoved;
    public int EarDebounceMs { get; set; } = 300;
    public bool PopupOnLidOpen { get; set; } = true;
    public bool SuppressPopupInFullscreen { get; set; } = true;
    public bool AutoConnectOnAudioPlay { get; set; }
    public bool AutoPreventHfp { get; set; } = true;
    public bool PowerSaverStereoOnly { get; set; } = false;
    public int IdleDisconnectMinutes { get; set; } = 15;
    public string PreferredMicrophoneId { get; set; } = string.Empty;
    public string FallbackOutputDeviceId { get; set; } = string.Empty;
    public bool GlobalHotkeysEnabled { get; set; } = true;
    public string ConnectHotkey { get; set; } = "Ctrl+Alt+A";
    public string PopupHotkey { get; set; } = "Ctrl+Alt+P";
    public bool LowBatteryAlertEnabled { get; set; } = true;
    public int LowBatteryThreshold { get; set; } = 20;
    public short RssiFloor { get; set; } = -80;
    public AppThemeMode ThemeMode { get; set; } = AppThemeMode.System;
    public TrayBatteryStyle TrayBatteryStyle { get; set; } = TrayBatteryStyle.PercentageWhenConnected;
    public string Language { get; set; } = string.Empty;
    public bool AutoStart { get; set; }

    public AppSettings Clone() => new()
    {
        BoundDeviceAddress = BoundDeviceAddress,
        BoundDeviceName = BoundDeviceName ?? string.Empty,
        AutoBindAppleDevice = AutoBindAppleDevice,
        AutoPauseOnEarRemove = AutoPauseOnEarRemove,
        EarPauseMode = EarPauseMode,
        EarDebounceMs = Math.Clamp(EarDebounceMs, 100, 1500),
        PopupOnLidOpen = PopupOnLidOpen,
        SuppressPopupInFullscreen = SuppressPopupInFullscreen,
        AutoConnectOnAudioPlay = AutoConnectOnAudioPlay,
        AutoPreventHfp = AutoPreventHfp,
        PowerSaverStereoOnly = PowerSaverStereoOnly,
        IdleDisconnectMinutes = Math.Clamp(IdleDisconnectMinutes, 0, 120),
        PreferredMicrophoneId = PreferredMicrophoneId ?? string.Empty,
        FallbackOutputDeviceId = FallbackOutputDeviceId ?? string.Empty,
        GlobalHotkeysEnabled = GlobalHotkeysEnabled,
        ConnectHotkey = string.IsNullOrWhiteSpace(ConnectHotkey) ? "Ctrl+Alt+A" : ConnectHotkey.Trim(),
        PopupHotkey = string.IsNullOrWhiteSpace(PopupHotkey) ? "Ctrl+Alt+P" : PopupHotkey.Trim(),
        LowBatteryAlertEnabled = LowBatteryAlertEnabled,
        LowBatteryThreshold = Math.Clamp(LowBatteryThreshold, 5, 50),
        RssiFloor = Math.Clamp(RssiFloor, (short)-100, (short)-40),
        ThemeMode = ThemeMode,
        TrayBatteryStyle = TrayBatteryStyle,
        Language = Language ?? string.Empty,
        AutoStart = AutoStart
    };
}
