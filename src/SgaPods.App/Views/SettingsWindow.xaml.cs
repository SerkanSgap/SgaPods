using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SgaPods.App.Localization;
using SgaPods.App.Theme;
using SgaPods.Core.Abstractions;
using SgaPods.Core.Models;
using SgaPods.Core.Protocol;
using SgaPods.Core.Services;
using SgaPods.Windows.SystemIntegration;

namespace SgaPods.App.Views;

public partial class SettingsWindow : Window
{
    private sealed record DeviceChoice(ulong Address, string RawName, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record FallbackChoice(string Id, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record IdleChoice(int Minutes, string Label)
    {
        public override string ToString() => Label;
    }

    private readonly SgaPodsCoordinator _coordinator;
    private readonly IBluetoothDeviceService _bluetoothService;
    private readonly ThemeManager _themeManager;
    private readonly WindowsAutoStartService _autoStartService;
    private readonly GlobalHotkeyService? _hotkeyService;
    private readonly IHandsfreeServiceController? _handsfreeService;
    private ulong _resolvedHandsfreeAddress;
    private string? _resolvedHandsfreeDeviceName;
    private HandsfreeServiceState _lastHandsfreeState = HandsfreeServiceState.Unavailable;
    private UpdateCheckResult? _pendingUpdateResult;
    private bool _suppressEvents;
    private bool _allowClose;

    public SettingsWindow(
        SgaPodsCoordinator coordinator,
        IBluetoothDeviceService bluetoothService,
        ThemeManager themeManager,
        WindowsAutoStartService autoStartService,
        GlobalHotkeyService? hotkeyService = null,
        IHandsfreeServiceController? handsfreeService = null)
    {
        InitializeComponent();

        _coordinator = coordinator;
        _bluetoothService = bluetoothService;
        _themeManager = themeManager;
        _autoStartService = autoStartService;
        _hotkeyService = hotkeyService;
        _handsfreeService = handsfreeService;

        try
        {
            Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/sgapods_icon.png", UriKind.Absolute));
        }
        catch
        {
            // Optional icon decode
        }

        Loaded += (_, _) => _themeManager.ApplyToWindow(this, enableMica: true);
        Strings.LanguageChanged += (_, _) => Dispatcher.BeginInvoke(RefreshLocalization);

        NavList.SelectedIndex = 0;
        RefreshLocalization();
        LoadFromSettings();
    }

    public void AllowClose() => _allowClose = true;

    public void SelectPage(int index, double scrollOffset = 0)
    {
        if (NavList is not null)
        {
            NavList.SelectedIndex = Math.Clamp(index, 0, 3);
        }
        if (PagesScrollViewer is not null)
        {
            PagesScrollViewer.ScrollToVerticalOffset(Math.Max(0, scrollOffset));
        }
    }

    public void ApplyHandsfreePreviewForScreenshot(string deviceName)
    {
        _resolvedHandsfreeAddress = 0x6C12701E5B0EUL;
        _resolvedHandsfreeDeviceName = deviceName;
        _lastHandsfreeState = HandsfreeServiceState.Disabled;
        ApplyHandsfreeUi(HandsfreeServiceState.Disabled, deviceName);
    }

    public void RefreshHotkeyStatus()
    {
        if (ConnectHotkeyStatusText is null || PopupHotkeyStatusText is null)
        {
            return;
        }

        AppSettings s = _coordinator.CurrentSettings;
        HotkeyEditorPanel.IsEnabled = s.GlobalHotkeysEnabled;

        if (!s.GlobalHotkeysEnabled || _hotkeyService is null)
        {
            ConnectHotkeyStatusText.Text = string.Empty;
            PopupHotkeyStatusText.Text = string.Empty;
            return;
        }

        ApplyHotkeyStatusLabel(ConnectHotkeyStatusText, _hotkeyService.ConnectHotkeyRegistered);
        ApplyHotkeyStatusLabel(PopupHotkeyStatusText, _hotkeyService.PopupHotkeyRegistered);
    }

    public void RefreshAudioStatus(AudioProfileStatus status)
    {
        AppSettings settings = _coordinator.CurrentSettings;
        bool isBtConnected = _coordinator.CurrentSnapshot?.IsBluetoothConnected == true || status.IsBoundDeviceAudioActive;
        AudioBannerState bannerState = status.ResolveBannerState(isBtConnected, settings.BoundDeviceAddress);

        switch (bannerState)
        {
            case AudioBannerState.HfpWarning:
                HfpStatusLabel.Text = Strings.AudioHfpWarning;
                SetHfpBadgeBackground("WarningBannerBgBrush");
                break;
            case AudioBannerState.StereoActive:
                HfpStatusLabel.Text = Strings.AudioStereoOk;
                SetHfpBadgeBackground("SuccessBannerBgBrush");
                break;
            case AudioBannerState.ConnectedOutputElsewhere:
                HfpStatusLabel.Text = Strings.AudioOutputElsewhere;
                SetHfpBadgeBackground("NeutralBannerBgBrush");
                break;
            default:
                HfpStatusLabel.Text = Strings.AudioDisconnected;
                SetHfpBadgeBackground("NeutralBannerBgBrush");
                break;
        }

        string outName = string.IsNullOrWhiteSpace(status.ActiveOutputDeviceName) ? "--" : status.ActiveOutputDeviceName;
        string inName = string.IsNullOrWhiteSpace(status.ActiveInputDeviceName) ? "--" : status.ActiveInputDeviceName;
        HfpEndpointsText.Text = $"{Strings.AudioOutputLabel} {outName}\n{Strings.AudioInputLabel} {inName}";

        AltMicCombo.ItemsSource = status.AlternativeMicrophones;
        AltMicCombo.IsEnabled = status.AlternativeMicrophones.Count > 0;
        SwitchMicButton.IsEnabled = status.AlternativeMicrophones.Count > 0;
        if (status.AlternativeMicrophones.Count > 0)
        {
            int preferredIdx = -1;
            if (!string.IsNullOrWhiteSpace(settings.PreferredMicrophoneId))
            {
                for (int i = 0; i < status.AlternativeMicrophones.Count; i++)
                {
                    if (string.Equals(status.AlternativeMicrophones[i].Id, settings.PreferredMicrophoneId, StringComparison.OrdinalIgnoreCase))
                    {
                        preferredIdx = i;
                        break;
                    }
                }
            }
            AltMicCombo.SelectedIndex = preferredIdx >= 0 ? preferredIdx : 0;
        }

        var fallbackChoices = new List<FallbackChoice>
        {
            new(string.Empty, Strings.FallbackOutputNone)
        };
        foreach (AudioDeviceInfo dev in status.OutputDevices.Where(d => !d.IsBluetooth && !d.IsHandsFree))
        {
            fallbackChoices.Add(new FallbackChoice(dev.Id, dev.Name));
        }

        _suppressEvents = true;
        FallbackOutputCombo.ItemsSource = fallbackChoices;
        int fbIdx = fallbackChoices.FindIndex(c =>
            string.Equals(c.Id, settings.FallbackOutputDeviceId, StringComparison.OrdinalIgnoreCase));
        FallbackOutputCombo.SelectedIndex = fbIdx >= 0 ? fbIdx : 0;
        _suppressEvents = false;
    }

    public void RefreshPhantomSessions(IReadOnlyList<PhantomAudioSession> phantoms)
    {
        if (PhantomSessionsText is null || PhantomSessionsBorder is null)
        {
            return;
        }

        if (phantoms.Count > 0)
        {
            string apps = string.Join(", ", phantoms
                .Select(p => $"{p.ProcessName} ({(int)Math.Max(1, Math.Floor(p.SilentDuration.TotalMinutes))}dk)")
                .Take(3));
            PhantomSessionsText.Text = Strings.PhantomSessionsWarning(apps);
            if (TryFindResource("WarningBannerBgBrush") is Brush warnBg)
            {
                PhantomSessionsBorder.Background = warnBg;
            }
        }
        else
        {
            PhantomSessionsText.Text = Strings.PhantomSessionsClean;
            if (TryFindResource("SuccessBannerBgBrush") is Brush okBg)
            {
                PhantomSessionsBorder.Background = okBg;
            }
        }
    }

    public void RefreshDiagnostics()
    {
        ScannerStatusText.Text = _coordinator.IsScannerRunning
            ? Strings.ScannerRunningText
            : Strings.ScannerStoppedText;

        var sb = new StringBuilder();
        foreach (DiagnosticEntry entry in _coordinator.GetDiagnostics().Reverse())
        {
            sb.AppendLine(
                $"[{entry.TimestampUtc.ToLocalTime():HH:mm:ss}] {entry.MaskedAddress} | {entry.Model} | RSSI:{entry.Rssi} | L:{FormatPct(entry.LeftPercent)} R:{FormatPct(entry.RightPercent)} C:{FormatPct(entry.CasePercent)} | Lid:{(entry.IsLidOpen ? "Open" : "Closed")} | {entry.Note}");
        }
        DiagnosticsBox.Text = sb.ToString();
    }

    public async void RefreshDeviceListAsync()
    {
        try
        {
            IReadOnlyList<PairedBluetoothDevice> devices = await _bluetoothService.GetPairedDevicesAsync();
            AppSettings current = _coordinator.CurrentSettings;

            var choices = new List<DeviceChoice>
            {
                new(0, string.Empty, Strings.AutoDetectOption)
            };

            foreach (PairedBluetoothDevice d in devices)
            {
                string tag = d.IsLikelyAppleAccessory ? " [Apple]" : string.Empty;
                string conn = d.IsConnected ? $" ({Strings.Connected})" : string.Empty;
                choices.Add(new DeviceChoice(d.Address, d.Name, $"{d.Name}{tag}{conn} — {AppleBleParser.MaskAddress(d.Address)}"));
            }

            _suppressEvents = true;
            DeviceCombo.ItemsSource = choices;
            int idx = choices.FindIndex(c => c.Address == current.BoundDeviceAddress);
            DeviceCombo.SelectedIndex = idx >= 0 ? idx : 0;
            _suppressEvents = false;
        }
        catch
        {
            // Keep UI responsive even if Bluetooth enumeration fails
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        LoadFromSettings();
        RefreshDiagnostics();
        RefreshHotkeyStatus();
        RefreshAudioStatus(_coordinator.GetAudioProfileStatus());
        RefreshPhantomSessions(_coordinator.CurrentPhantomSessions);
        RefreshHandsfreeStatusAsync();
    }

    public void RefreshHandsfreeStatus()
    {
        if (HandsfreeStateText is null || HandsfreeStateBorder is null || ToggleHandsfreeButton is null)
        {
            return;
        }

        ulong addr = _coordinator.CurrentSettings.BoundDeviceAddress;
        if (addr != 0)
        {
            _resolvedHandsfreeAddress = addr;
            _resolvedHandsfreeDeviceName = string.IsNullOrWhiteSpace(_coordinator.CurrentSettings.BoundDeviceName)
                ? null
                : _coordinator.CurrentSettings.BoundDeviceName;
            _lastHandsfreeState = _handsfreeService?.GetHandsfreeState(addr) ?? HandsfreeServiceState.Unavailable;
        }
        else if (_resolvedHandsfreeAddress != 0)
        {
            _lastHandsfreeState = _handsfreeService?.GetHandsfreeState(_resolvedHandsfreeAddress) ?? HandsfreeServiceState.Unavailable;
        }
        else
        {
            _lastHandsfreeState = HandsfreeServiceState.Unavailable;
        }

        ApplyHandsfreeUi(_lastHandsfreeState, _resolvedHandsfreeDeviceName);
    }

    public async void RefreshHandsfreeStatusAsync()
    {
        if (HandsfreeStateText is null || HandsfreeStateBorder is null || ToggleHandsfreeButton is null)
        {
            return;
        }

        try
        {
            ulong addr = _coordinator.CurrentSettings.BoundDeviceAddress;
            string? devName = string.IsNullOrWhiteSpace(_coordinator.CurrentSettings.BoundDeviceName)
                ? null
                : _coordinator.CurrentSettings.BoundDeviceName;

            if (addr == 0)
            {
                IReadOnlyList<PairedBluetoothDevice> paired = await _bluetoothService.GetPairedDevicesAsync();
                PairedBluetoothDevice? candidate =
                    paired.FirstOrDefault(d => d.IsLikelyAppleAccessory && d.IsConnected)
                    ?? paired.FirstOrDefault(d => d.IsLikelyAppleAccessory)
                    ?? paired.FirstOrDefault(d => d.IsConnected);

                if (candidate is not null)
                {
                    addr = candidate.Address;
                    devName = candidate.Name;
                }
            }

            _resolvedHandsfreeAddress = addr;
            _resolvedHandsfreeDeviceName = devName;

            if (addr == 0 || _handsfreeService is null)
            {
                _lastHandsfreeState = HandsfreeServiceState.Unavailable;
            }
            else
            {
                _lastHandsfreeState = await System.Threading.Tasks.Task.Run(() => _handsfreeService.GetHandsfreeState(addr));
            }

            ApplyHandsfreeUi(_lastHandsfreeState, _resolvedHandsfreeDeviceName);
        }
        catch
        {
            ApplyHandsfreeUi(HandsfreeServiceState.Unavailable, _resolvedHandsfreeDeviceName);
        }
    }

    private void ApplyHandsfreeUi(HandsfreeServiceState state, string? deviceName, string? noticeOverride = null, string? overrideBrushKey = null)
    {
        if (HandsfreeStateText is null || HandsfreeStateBorder is null || ToggleHandsfreeButton is null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(noticeOverride))
        {
            HandsfreeStateText.Text = noticeOverride;
        }
        else
        {
            HandsfreeStateText.Text = state switch
            {
                HandsfreeServiceState.Disabled => Strings.HandsfreeStateDisabled(deviceName),
                HandsfreeServiceState.Enabled => Strings.HandsfreeStateEnabled(deviceName),
                _ => Strings.HandsfreeStateUnavailable
            };
        }

        string bgKey = overrideBrushKey ?? state switch
        {
            HandsfreeServiceState.Disabled => "SuccessBannerBgBrush",
            HandsfreeServiceState.Enabled => "WarningBannerBgBrush",
            _ => "NeutralBannerBgBrush"
        };
        if (TryFindResource(bgKey) is Brush bannerBg)
        {
            HandsfreeStateBorder.Background = bannerBg;
        }

        bool canToggle = _handsfreeService is not null
            && _resolvedHandsfreeAddress != 0
            && (state == HandsfreeServiceState.Enabled || state == HandsfreeServiceState.Disabled);
        ToggleHandsfreeButton.IsEnabled = canToggle;
        ToggleHandsfreeButton.Content = state == HandsfreeServiceState.Disabled
            ? Strings.HandsfreeEnableButton
            : Strings.HandsfreeDisableButton;

        if (state == HandsfreeServiceState.Disabled)
        {
            if (TryFindResource("CardElevatedBrush") is Brush secondaryBg)
            {
                ToggleHandsfreeButton.Background = secondaryBg;
            }
            if (TryFindResource("TextPrimaryBrush") is Brush secondaryFg)
            {
                ToggleHandsfreeButton.Foreground = secondaryFg;
            }
        }
        else
        {
            if (TryFindResource("AccentBrush") is Brush accentBg)
            {
                ToggleHandsfreeButton.Background = accentBg;
            }
            if (TryFindResource("AccentTextBrush") is Brush accentFg)
            {
                ToggleHandsfreeButton.Foreground = accentFg;
            }
        }
    }

    private void ApplyHotkeyStatusLabel(TextBlock target, bool ok)
    {
        target.Text = ok ? Strings.HotkeyStatusOk : Strings.HotkeyStatusConflict;
        string key = ok ? "SuccessBrush" : "WarningBrush";
        if (TryFindResource(key) is Brush brush)
        {
            target.Foreground = brush;
        }
    }

    private void SetHfpBadgeBackground(string brushKey)
    {
        if (TryFindResource(brushKey) is Brush bg)
        {
            HfpBadgeBorder.Background = bg;
        }
    }

    private void RefreshLocalization()
    {
        _suppressEvents = true;

        SidebarSubtitle.Text = Strings.DriverlessBadge;
        NavDeviceItem.Content = Strings.TabDevice;
        NavAudioItem.Content = Strings.TabAudio;
        NavAppearanceItem.Content = Strings.TabAppearance;
        NavDiagnosticsItem.Content = Strings.TabDiagnostics;

        HeaderDeviceText.Text = Strings.TabDevice;
        BoundDeviceTitle.Text = Strings.BoundDeviceSection;
        BindDeviceButton.Content = Strings.BindSelected;
        RefreshDevicesButton.Content = Strings.RefreshDevices;
        ToggleConnectButton.Content = _coordinator.CurrentSnapshot?.IsBluetoothConnected == true
            ? Strings.Disconnect
            : Strings.Connect;
        AutoConnectCheck.Content = Strings.AutoConnectAudioTitle;
        AutoConnectDesc.Text = Strings.AutoConnectAudioDesc;
        AutoStartCheck.Content = Strings.AutoStartTitle;
        AutoStartDesc.Text = Strings.AutoStartDesc;
        AutoCheckUpdatesCheck.Content = Strings.AutoCheckUpdatesTitle;
        GlobalHotkeysCheck.Content = Strings.HotkeysTitle;
        GlobalHotkeysDesc.Text = Strings.HotkeysDesc;
        HotkeyConnectLabel.Text = Strings.HotkeyConnectLabel;
        HotkeyPopupLabel.Text = Strings.HotkeyPopupLabel;
        ApplyHotkeysButton.Content = Strings.HotkeyApply;
        RssiTitle.Text = Strings.RssiFloorTitle;

        HeaderAudioText.Text = Strings.TabAudio;
        EarDetectionCheck.Content = Strings.EarDetectionTitle;
        EarDetectionDesc.Text = Strings.EarDetectionDesc;
        EarPauseModeLabel.Text = Strings.EarPauseModeTitle;
        EarPauseModeCombo.ItemsSource = new[] { Strings.EarPauseModeBoth, Strings.EarPauseModeAny };
        DebounceTitle.Text = Strings.EarDebounceTitle;
        HfpTitle.Text = Strings.HfpGuardTitle;
        HfpDesc.Text = Strings.HfpGuardDesc;
        AutoPreventHfpCheck.Content = Strings.HfpAutoGuardTitle;
        AutoPreventHfpDesc.Text = Strings.HfpAutoGuardDesc;
        SwitchMicButton.Content = Strings.SwitchToPcMic;
        RefreshAudioButton.Content = Strings.RefreshAudioStatus;
        PowerSaverTitle.Text = Strings.PowerSaverTitle;
        PassiveBleBadgeText.Text = Strings.PassiveBleBadge;
        PowerSaverStereoOnlyCheck.Content = Strings.StereoOnlyTitle;
        PowerSaverStereoOnlyDesc.Text = Strings.StereoOnlyDesc;
        IdleDisconnectTitle.Text = Strings.IdleDisconnectTitle;
        IdleDisconnectCombo.ItemsSource = new IdleChoice[]
        {
            new(0, Strings.IdleOff),
            new(5, Strings.IdleMinutes(5)),
            new(10, Strings.IdleMinutes(10)),
            new(15, Strings.IdleMinutes(15)),
            new(30, Strings.IdleMinutes(30))
        };
        FallbackOutputTitle.Text = Strings.FallbackOutputTitle;
        HandsfreeTitle.Text = Strings.HandsfreeTitle;
        HandsfreeDesc.Text = Strings.HandsfreeDesc;

        HeaderAppearanceText.Text = Strings.TabAppearance;
        ThemeTitle.Text = Strings.ThemeTitle;
        LanguageTitle.Text = Strings.LanguageTitle;
        TrayStyleTitle.Text = Strings.TrayStyleTitle;
        LidPopupCheck.Content = Strings.LidPopupTitle;
        FullscreenDndCheck.Content = Strings.FullscreenDndTitle;
        FullscreenDndDesc.Text = Strings.FullscreenDndDesc;
        LowBatteryCheck.Content = Strings.LowBatteryAlertTitle;
        LowBatteryThresholdTitle.Text = Strings.LowBatteryThresholdTitle;
        PreviewPopupButton.Content = Strings.PreviewPopupButton;

        ThemeCombo.ItemsSource = new[] { Strings.ThemeSystem, Strings.ThemeLight, Strings.ThemeDark };
        LanguageCombo.ItemsSource = new[] { Strings.LanguageAuto, "Türkçe", "English" };
        TrayStyleCombo.ItemsSource = new[] { Strings.TrayStyleAlways, Strings.TrayStyleIcon, Strings.TrayStyleLow };

        HeaderDiagnosticsText.Text = Strings.DiagnosticsTitle;
        CopyDiagnosticsButton.Content = Strings.CopyDiagnostics;
        OpenLogsButton.Content = Strings.OpenLogsFolder;
        CheckUpdatesButton.Content = Strings.CheckForUpdates;

        _suppressEvents = false;
        LoadFromSettings();
        RefreshDiagnostics();
        RefreshHotkeyStatus();
        RefreshAudioStatus(_coordinator.GetAudioProfileStatus());
        RefreshPhantomSessions(_coordinator.CurrentPhantomSessions);
        RefreshHandsfreeStatus();
    }

    private void LoadFromSettings()
    {
        AppSettings s = _coordinator.CurrentSettings;
        _suppressEvents = true;

        AutoConnectCheck.IsChecked = s.AutoConnectOnAudioPlay;
        AutoStartCheck.IsChecked = s.AutoStart || _autoStartService.IsEnabled();
        AutoCheckUpdatesCheck.IsChecked = s.AutoCheckUpdates;
        GlobalHotkeysCheck.IsChecked = s.GlobalHotkeysEnabled;
        ConnectHotkeyBox.Text = s.ConnectHotkey;
        PopupHotkeyBox.Text = s.PopupHotkey;
        HotkeyEditorPanel.IsEnabled = s.GlobalHotkeysEnabled;
        RssiSlider.Value = s.RssiFloor;
        RssiValueText.Text = $"{s.RssiFloor} dBm";

        EarDetectionCheck.IsChecked = s.AutoPauseOnEarRemove;
        EarPauseModeCombo.SelectedIndex = s.EarPauseMode == EarPauseMode.AnyEarRemoved ? 1 : 0;
        DebounceCombo.SelectedIndex = s.EarDebounceMs <= 200 ? 0 : s.EarDebounceMs >= 500 ? 2 : 1;
        AutoPreventHfpCheck.IsChecked = s.AutoPreventHfp;
        PowerSaverStereoOnlyCheck.IsChecked = s.PowerSaverStereoOnly;

        if (IdleDisconnectCombo.ItemsSource is IdleChoice[] idleChoices)
        {
            int idleIdx = Array.FindIndex(idleChoices, c => c.Minutes == s.IdleDisconnectMinutes);
            IdleDisconnectCombo.SelectedIndex = idleIdx >= 0 ? idleIdx : 3;
        }

        ThemeCombo.SelectedIndex = (int)s.ThemeMode;
        LanguageCombo.SelectedIndex = s.Language.Equals("tr", StringComparison.OrdinalIgnoreCase)
            ? 1
            : s.Language.Equals("en", StringComparison.OrdinalIgnoreCase)
                ? 2
                : 0;
        TrayStyleCombo.SelectedIndex = (int)s.TrayBatteryStyle;

        LidPopupCheck.IsChecked = s.PopupOnLidOpen;
        FullscreenDndCheck.IsChecked = s.SuppressPopupInFullscreen;
        LowBatteryCheck.IsChecked = s.LowBatteryAlertEnabled;
        LowBatterySlider.Value = s.LowBatteryThreshold;
        LowBatteryThresholdValue.Text = $"{s.LowBatteryThreshold}%";
        LowBatterySlider.IsEnabled = s.LowBatteryAlertEnabled;

        ToggleConnectButton.Content = _coordinator.CurrentSnapshot?.IsBluetoothConnected == true
            ? Strings.Disconnect
            : Strings.Connect;

        _suppressEvents = false;
    }

    private void OnNavSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PageDevice is null || PageAudio is null || PageAppearance is null || PageDiagnostics is null)
        {
            return;
        }

        int idx = NavList.SelectedIndex;
        PageDevice.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;
        PageAudio.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
        PageAppearance.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
        PageDiagnostics.Visibility = idx == 3 ? Visibility.Visible : Visibility.Collapsed;

        if (_coordinator is null)
        {
            return;
        }

        if (idx == 3)
        {
            RefreshDiagnostics();
        }
        else if (idx == 1)
        {
            RefreshAudioStatus(_coordinator.GetAudioProfileStatus());
            RefreshPhantomSessions(_coordinator.CurrentPhantomSessions);
            RefreshHandsfreeStatusAsync();
        }
    }

    private async void OnBindDeviceClicked(object sender, RoutedEventArgs e)
    {
        if (DeviceCombo.SelectedItem is not DeviceChoice choice)
        {
            return;
        }

        await _coordinator.BindDeviceAsync(choice.Address, choice.RawName);
        _resolvedHandsfreeAddress = choice.Address;
        _resolvedHandsfreeDeviceName = string.IsNullOrWhiteSpace(choice.RawName) ? null : choice.RawName;
        RefreshHandsfreeStatusAsync();
    }

    private void OnRefreshDevicesClicked(object sender, RoutedEventArgs e) => RefreshDeviceListAsync();

    private async void OnToggleConnectClicked(object sender, RoutedEventArgs e)
    {
        await _coordinator.ToggleConnectionAsync();
        ToggleConnectButton.Content = _coordinator.CurrentSnapshot?.IsBluetoothConnected == true
            ? Strings.Disconnect
            : Strings.Connect;
    }

    private void OnApplyHotkeysClicked(object sender, RoutedEventArgs e)
    {
        if (_coordinator is null)
        {
            return;
        }

        AppSettings s = _coordinator.CurrentSettings;
        s.ConnectHotkey = GlobalHotkeyService.TryParseHotkey(ConnectHotkeyBox.Text, out _, out _)
            ? ConnectHotkeyBox.Text.Trim()
            : s.ConnectHotkey;
        s.PopupHotkey = GlobalHotkeyService.TryParseHotkey(PopupHotkeyBox.Text, out _, out _)
            ? PopupHotkeyBox.Text.Trim()
            : s.PopupHotkey;

        ConnectHotkeyBox.Text = s.ConnectHotkey;
        PopupHotkeyBox.Text = s.PopupHotkey;
        _coordinator.UpdateSettings(s);
        RefreshHotkeyStatus();
    }

    private void OnSimpleSettingChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents || _coordinator is null || !IsLoaded)
        {
            return;
        }

        AppSettings s = _coordinator.CurrentSettings;
        s.AutoConnectOnAudioPlay = AutoConnectCheck.IsChecked == true;
        s.AutoCheckUpdates = AutoCheckUpdatesCheck.IsChecked == true;
        s.GlobalHotkeysEnabled = GlobalHotkeysCheck.IsChecked == true;
        s.AutoPauseOnEarRemove = EarDetectionCheck.IsChecked == true;
        s.AutoPreventHfp = AutoPreventHfpCheck.IsChecked == true;
        s.PowerSaverStereoOnly = PowerSaverStereoOnlyCheck.IsChecked == true;
        s.PopupOnLidOpen = LidPopupCheck.IsChecked == true;
        s.SuppressPopupInFullscreen = FullscreenDndCheck.IsChecked == true;
        s.LowBatteryAlertEnabled = LowBatteryCheck.IsChecked == true;
        LowBatterySlider.IsEnabled = s.LowBatteryAlertEnabled;
        HotkeyEditorPanel.IsEnabled = s.GlobalHotkeysEnabled;
        _coordinator.UpdateSettings(s);
    }

    private void OnAutoStartChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents || _coordinator is null || !IsLoaded)
        {
            return;
        }

        bool enable = AutoStartCheck.IsChecked == true;
        _autoStartService.SetEnabled(enable);
        AppSettings s = _coordinator.CurrentSettings;
        s.AutoStart = enable;
        _coordinator.UpdateSettings(s);
    }

    private void OnRssiChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        short val = (short)Math.Round(e.NewValue);
        if (RssiValueText is not null)
        {
            RssiValueText.Text = $"{val} dBm";
        }
        if (_suppressEvents || _coordinator is null || !IsLoaded)
        {
            return;
        }

        AppSettings s = _coordinator.CurrentSettings;
        s.RssiFloor = val;
        _coordinator.UpdateSettings(s);
    }

    private void OnEarPauseModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents || _coordinator is null || !IsLoaded || EarPauseModeCombo.SelectedIndex < 0)
        {
            return;
        }

        AppSettings s = _coordinator.CurrentSettings;
        s.EarPauseMode = EarPauseModeCombo.SelectedIndex == 1
            ? EarPauseMode.AnyEarRemoved
            : EarPauseMode.BothEarsRemoved;
        _coordinator.UpdateSettings(s);
    }

    private void OnDebounceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents || _coordinator is null || !IsLoaded ||
            DebounceCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string raw)
        {
            return;
        }

        if (int.TryParse(raw, out int ms))
        {
            AppSettings s = _coordinator.CurrentSettings;
            s.EarDebounceMs = ms;
            _coordinator.UpdateSettings(s);
        }
    }

    private void OnFallbackOutputChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents || _coordinator is null || !IsLoaded ||
            FallbackOutputCombo.SelectedItem is not FallbackChoice choice)
        {
            return;
        }

        AppSettings s = _coordinator.CurrentSettings;
        s.FallbackOutputDeviceId = choice.Id;
        _coordinator.UpdateSettings(s);
    }

    private void OnIdleDisconnectChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents || _coordinator is null || !IsLoaded ||
            IdleDisconnectCombo.SelectedItem is not IdleChoice choice)
        {
            return;
        }

        AppSettings s = _coordinator.CurrentSettings;
        s.IdleDisconnectMinutes = choice.Minutes;
        _coordinator.UpdateSettings(s);
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents || _coordinator is null || !IsLoaded || ThemeCombo.SelectedIndex < 0)
        {
            return;
        }

        AppSettings s = _coordinator.CurrentSettings;
        s.ThemeMode = (AppThemeMode)ThemeCombo.SelectedIndex;
        _coordinator.UpdateSettings(s);
        _themeManager.ApplyMode(s.ThemeMode);
    }

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents || _coordinator is null || !IsLoaded || LanguageCombo.SelectedIndex < 0)
        {
            return;
        }

        AppSettings s = _coordinator.CurrentSettings;
        s.Language = LanguageCombo.SelectedIndex switch
        {
            1 => "tr",
            2 => "en",
            _ => string.Empty
        };
        _coordinator.UpdateSettings(s);
        Strings.SetLanguage(s.Language);
    }

    private void OnTrayStyleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents || _coordinator is null || !IsLoaded || TrayStyleCombo.SelectedIndex < 0)
        {
            return;
        }

        AppSettings s = _coordinator.CurrentSettings;
        s.TrayBatteryStyle = (TrayBatteryStyle)TrayStyleCombo.SelectedIndex;
        _coordinator.UpdateSettings(s);
    }

    private void OnLowBatterySliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        int val = (int)Math.Round(e.NewValue);
        if (LowBatteryThresholdValue is not null)
        {
            LowBatteryThresholdValue.Text = $"{val}%";
        }
        if (_suppressEvents || _coordinator is null || !IsLoaded)
        {
            return;
        }

        AppSettings s = _coordinator.CurrentSettings;
        s.LowBatteryThreshold = val;
        _coordinator.UpdateSettings(s);
    }

    private void OnSwitchMicClicked(object sender, RoutedEventArgs e)
    {
        if (AltMicCombo.SelectedItem is AudioDeviceInfo mic)
        {
            _coordinator.SwitchMicrophone(mic.Id);
            RefreshAudioStatus(_coordinator.GetAudioProfileStatus());
        }
    }

    private void OnRefreshAudioClicked(object sender, RoutedEventArgs e)
    {
        RefreshAudioStatus(_coordinator.GetAudioProfileStatus());
        RefreshHandsfreeStatusAsync();
    }

    private async void OnToggleHandsfreeClicked(object sender, RoutedEventArgs e)
    {
        if (_handsfreeService is null || _resolvedHandsfreeAddress == 0)
        {
            RefreshHandsfreeStatusAsync();
            return;
        }

        bool enable = _lastHandsfreeState == HandsfreeServiceState.Disabled;
        ulong targetAddr = _resolvedHandsfreeAddress;
        ToggleHandsfreeButton.IsEnabled = false;

        try
        {
            HandsfreeOperationResult result = await System.Threading.Tasks.Task.Run(
                () => _handsfreeService.SetHandsfreeEnabled(targetAddr, enable));

            _lastHandsfreeState = await System.Threading.Tasks.Task.Run(
                () => _handsfreeService.GetHandsfreeState(targetAddr));

            if (result.Succeeded)
            {
                ApplyHandsfreeUi(_lastHandsfreeState, _resolvedHandsfreeDeviceName);
                RefreshAudioStatus(_coordinator.GetAudioProfileStatus());
            }
            else if (result.CancelledByUser)
            {
                ApplyHandsfreeUi(
                    _lastHandsfreeState,
                    _resolvedHandsfreeDeviceName,
                    Strings.HandsfreeUacCancelled,
                    "NeutralBannerBgBrush");
            }
            else
            {
                ApplyHandsfreeUi(
                    _lastHandsfreeState,
                    _resolvedHandsfreeDeviceName,
                    Strings.HandsfreeOperationFailed(result.ErrorCode),
                    "WarningBannerBgBrush");
            }
        }
        finally
        {
            bool canToggle = _resolvedHandsfreeAddress != 0
                && (_lastHandsfreeState == HandsfreeServiceState.Enabled || _lastHandsfreeState == HandsfreeServiceState.Disabled);
            ToggleHandsfreeButton.IsEnabled = canToggle;
        }
    }

    private void OnPreviewPopupClicked(object sender, RoutedEventArgs e) =>
        _coordinator.TriggerPreviewPopup();

    private void OnCopyDiagnosticsClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(DiagnosticsBox.Text);
            CopyDiagnosticsButton.Content = Strings.Copied;
        }
        catch
        {
            // Ignore clipboard contention
        }
    }

    private void OnOpenLogsClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppFileLogger.LogDirectoryPath);
            Process.Start(new ProcessStartInfo("explorer.exe", AppFileLogger.LogDirectoryPath) { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell launch error
        }
    }

    private async void OnCheckUpdatesClicked(object sender, RoutedEventArgs e)
    {
        CheckUpdatesButton.IsEnabled = false;
        InstallUpdateButton.Visibility = Visibility.Collapsed;
        _pendingUpdateResult = null;
        UpdateStatusText.Visibility = Visibility.Visible;
        UpdateStatusText.Text = Strings.CheckingUpdates;
        if (TryFindResource("TextSecondaryBrush") is Brush mutedBrush)
        {
            UpdateStatusText.Foreground = mutedBrush;
        }

        UpdateCheckResult result = await GitHubUpdateChecker.CheckLatestAsync("1.2.0");
        CheckUpdatesButton.IsEnabled = true;

        if (!result.Succeeded)
        {
            UpdateStatusText.Text = Strings.UpdateCheckFailed;
            return;
        }

        if (result.UpdateAvailable)
        {
            UpdateStatusText.Text = Strings.UpdateAvailable(result.LatestVersion);
            if (TryFindResource("AccentBrush") is Brush accentBrush)
            {
                UpdateStatusText.Foreground = accentBrush;
            }

            if (!string.IsNullOrWhiteSpace(result.InstallerDownloadUrl))
            {
                _pendingUpdateResult = result;
                InstallUpdateButton.Content = Strings.DownloadAndInstallUpdate(result.LatestVersion);
                InstallUpdateButton.IsEnabled = true;
                InstallUpdateButton.Visibility = Visibility.Visible;
            }
            else if (!string.IsNullOrWhiteSpace(result.ReleaseUrl))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(result.ReleaseUrl) { UseShellExecute = true });
                }
                catch
                {
                    // Ignore browser launch error
                }
            }
        }
        else
        {
            UpdateStatusText.Text = Strings.UpToDate;
            if (TryFindResource("SuccessBrush") is Brush okBrush)
            {
                UpdateStatusText.Foreground = okBrush;
            }
        }
    }

    private async void OnInstallUpdateClicked(object sender, RoutedEventArgs e)
    {
        if (_pendingUpdateResult is null || string.IsNullOrWhiteSpace(_pendingUpdateResult.InstallerDownloadUrl))
        {
            return;
        }

        InstallUpdateButton.IsEnabled = false;
        CheckUpdatesButton.IsEnabled = false;
        UpdateStatusText.Visibility = Visibility.Visible;
        UpdateStatusText.Text = Strings.DownloadingUpdate(0);

        var progress = new Progress<double>(ratio =>
        {
            int pct = Math.Clamp((int)Math.Round(ratio * 100.0), 0, 100);
            UpdateStatusText.Text = pct >= 100 ? Strings.VerifyingUpdate : Strings.DownloadingUpdate(pct);
        });

        InstallerDownloadResult dl = await GitHubUpdateChecker.DownloadVerifiedInstallerAsync(
            _pendingUpdateResult.InstallerDownloadUrl,
            _pendingUpdateResult.ChecksumsDownloadUrl,
            progress);

        if (!dl.Succeeded || string.IsNullOrWhiteSpace(dl.LocalInstallerPath))
        {
            UpdateStatusText.Text = Strings.UpdateVerifyFailed;
            if (TryFindResource("WarningBrush") is Brush warnBrush)
            {
                UpdateStatusText.Foreground = warnBrush;
            }
            InstallUpdateButton.IsEnabled = true;
            CheckUpdatesButton.IsEnabled = true;
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(dl.LocalInstallerPath) { UseShellExecute = true });
            Application.Current.Shutdown(0);
        }
        catch
        {
            UpdateStatusText.Text = Strings.UpdateVerifyFailed;
            InstallUpdateButton.IsEnabled = true;
            CheckUpdatesButton.IsEnabled = true;
        }
    }

    private static string FormatPct(int? pct) => pct is int v ? $"{v}%" : "--";
}
