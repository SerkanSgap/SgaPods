using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SgaPods.App.Localization;
using SgaPods.Core.Models;

namespace SgaPods.App.Views;

public partial class PopupWindow : Window
{
    private readonly DispatcherTimer _autoHideTimer;
    private AccessorySnapshot? _snapshot;
    private AudioProfileStatus _audioStatus = AudioProfileStatus.Empty;
    private AppSettings _settings = new();
    private AudioBannerState _currentBannerState = AudioBannerState.Disconnected;
    private bool _suppressVolumeEvents;
    private bool _suppressDrawerEvents;
    private bool _drawerExpanded;
    private bool _autoHideMode = true;
    private bool _connectionBusy;
    private DateTimeOffset _lastDeactivatedUtc = DateTimeOffset.MinValue;

    public PopupWindow()
    {
        InitializeComponent();

        _autoHideTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(6)
        };
        _autoHideTimer.Tick += (_, _) =>
        {
            _autoHideTimer.Stop();
            HidePopup();
        };

        MouseEnter += (_, _) => _autoHideTimer.Stop();
        MouseLeave += (_, _) =>
        {
            if (IsVisible && _autoHideMode)
            {
                _autoHideTimer.Start();
            }
        };

        SizeChanged += (_, _) =>
        {
            if (IsVisible)
            {
                PositionNearTaskbar();
            }
        };

        Deactivated += (_, _) =>
        {
            if (OutputCombo.IsDropDownOpen || MicCombo.IsDropDownOpen)
            {
                return;
            }
            _lastDeactivatedUtc = DateTimeOffset.UtcNow;
            if (IsVisible && !_autoHideMode)
            {
                HidePopup();
            }
        };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && IsVisible)
            {
                HidePopup();
                e.Handled = true;
            }
        };
    }

    public bool WasRecentlyDeactivated =>
        (DateTimeOffset.UtcNow - _lastDeactivatedUtc).TotalMilliseconds < 250;

    public bool HasLoadedHeroRender => VectorView.HasLoadedRenderImage;

    public event EventHandler? PrimaryActionRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? RestoreStereoRequested;
    public event EventHandler? SwitchOutputToAirPodsRequested;
    public event EventHandler? OpenBluetoothSettingsRequested;
    public event EventHandler<bool>? AutoPreventHfpToggled;
    public event EventHandler<float>? VolumeChanged;
    public event EventHandler? MuteToggled;
    public event EventHandler<string>? OutputDeviceSelected;
    public event EventHandler<string>? MicrophoneSelected;

    public void SetConnectionBusy(bool busy, bool connecting)
    {
        _connectionBusy = busy;
        PrimaryActionButton.IsEnabled = !busy;
        if (busy)
        {
            PrimaryActionButton.Content = connecting ? Strings.Connecting : Strings.Disconnecting;
        }
        else
        {
            UpdatePrimaryButtonLabel();
        }
    }

    public void UpdateView(
        AccessorySnapshot? snapshot,
        AudioProfileStatus audioStatus,
        AppSettings settings,
        IReadOnlyList<PhantomAudioSession>? phantomSessions = null,
        TimeSpan? estimatedRemaining = null)
    {
        _snapshot = snapshot;
        _audioStatus = audioStatus;
        _settings = settings;

        SettingsButton.Content = Strings.Settings;
        AudioDrawerHeaderText.Text = Strings.AudioDrawerHeader;
        OutputDrawerLabel.Text = Strings.OutputDeviceLabel;
        MicDrawerLabel.Text = Strings.MicrophoneLabel;

        bool isBtConnected = snapshot?.IsBluetoothConnected == true || audioStatus.IsBoundDeviceAudioActive;

        if (snapshot is null)
        {
            TitleText.Text = string.IsNullOrWhiteSpace(settings.BoundDeviceName)
                ? Strings.AppTitle
                : settings.BoundDeviceName;
            SubtitleText.Text = isBtConnected
                ? $"{Strings.Connected} • {Strings.DriverlessBadge}"
                : Strings.WaitingForSignal;
            SetStatusDot(isBtConnected);

            VectorView.Update(AccessoryModel.AirPodsPro2, isChargingOrConnected: isBtConnected);
            LeftRing.Visibility = Visibility.Visible;
            RightRing.Visibility = Visibility.Visible;
            CaseRing.Visibility = Visibility.Visible;
            LeftRing.Update(Strings.Left, BatteryReading.Unavailable);
            RightRing.Update(Strings.Right, BatteryReading.Unavailable);
            CaseRing.Update(Strings.Case, BatteryReading.Unavailable);
        }
        else
        {
            TitleText.Text = snapshot.DisplayName;
            string connText = isBtConnected ? Strings.Connected : Strings.Disconnected;
            string etaText = estimatedRemaining is TimeSpan rem && rem.TotalMinutes >= 5
                ? $" • {Strings.EstimatedRemaining(rem)}"
                : string.Empty;
            SubtitleText.Text = $"{connText} • {Strings.DriverlessBadge}{etaText}";
            SetStatusDot(isBtConnected);

            bool anyCharging = snapshot.Left.IsCharging || snapshot.Right.IsCharging || snapshot.Case.IsCharging;
            VectorView.Update(snapshot.Model, anyCharging || isBtConnected);

            if (snapshot.Model.HasChargingCase())
            {
                LeftRing.Visibility = Visibility.Visible;
                RightRing.Visibility = Visibility.Visible;
                CaseRing.Visibility = Visibility.Visible;

                LeftRing.Update(FormatEarLabel(Strings.Left, snapshot.LeftEar), snapshot.Left);
                RightRing.Update(FormatEarLabel(Strings.Right, snapshot.RightEar), snapshot.Right);
                CaseRing.Update(Strings.Case, snapshot.Case);
            }
            else
            {
                LeftRing.Visibility = Visibility.Visible;
                RightRing.Visibility = Visibility.Collapsed;
                CaseRing.Visibility = Visibility.Collapsed;
                LeftRing.Update(Strings.HeadsetBattery, snapshot.Left);
            }
        }

        // Volume row
        bool showVolume = isBtConnected || audioStatus.IsAirPodsAudioOutputActive ||
                          !string.IsNullOrEmpty(audioStatus.ActiveOutputDeviceId);
        VolumeRow.Visibility = showVolume ? Visibility.Visible : Visibility.Collapsed;
        if (showVolume)
        {
            MuteButton.Content = audioStatus.IsOutputMuted ? "🔇" : "🔊";
            int pct = (int)Math.Round(Math.Clamp(audioStatus.OutputVolumeScalar, 0f, 1f) * 100f);
            VolumePercentText.Text = $"{pct}%";
            if (!VolumeSlider.IsMouseCaptureWithin)
            {
                _suppressVolumeEvents = true;
                VolumeSlider.Value = pct;
                _suppressVolumeEvents = false;
            }
        }

        // Smart 4-state banner
        _currentBannerState = audioStatus.ResolveBannerState(isBtConnected, settings.BoundDeviceAddress);
        ApplyAudioBanner(audioStatus, settings);

        // Phantom silent audio drain chip (only shown when silent wake-locks detected)
        if (phantomSessions is { Count: > 0 } && isBtConnected)
        {
            string appNames = string.Join(", ", phantomSessions
                .Select(p => $"{p.ProcessName} ({(int)Math.Max(1, Math.Floor(p.SilentDuration.TotalMinutes))}dk)")
                .Take(2));
            PhantomDrainText.Text = Strings.PhantomPopupChip(appNames);
            PhantomDrainBanner.Visibility = Visibility.Visible;
        }
        else
        {
            PhantomDrainBanner.Visibility = Visibility.Collapsed;
        }

        // HFP shield chip
        if (audioStatus.AlternativeMicrophones.Count > 0)
        {
            HfpShieldBorder.Visibility = Visibility.Visible;
            HfpShieldCheck.IsChecked = settings.AutoPreventHfp;
            HfpShieldCheck.Content = settings.AutoPreventHfp
                ? Strings.HfpAutoGuardChipOn
                : Strings.HfpAutoGuardChipOff;
            ActiveMicSummaryText.Text = string.IsNullOrWhiteSpace(audioStatus.ActiveInputDeviceName)
                ? string.Empty
                : audioStatus.ActiveInputDeviceName;
        }
        else
        {
            HfpShieldBorder.Visibility = Visibility.Collapsed;
        }

        // Audio output & microphone quick drawer
        List<AudioDeviceInfo> outputs = audioStatus.OutputDevices.Where(d => !d.IsHandsFree).ToList();
        bool showDrawer = outputs.Count > 0 || audioStatus.AlternativeMicrophones.Count > 0;
        AudioDrawerBorder.Visibility = showDrawer ? Visibility.Visible : Visibility.Collapsed;
        if (showDrawer && !OutputCombo.IsDropDownOpen && !MicCombo.IsDropDownOpen)
        {
            _suppressDrawerEvents = true;
            OutputCombo.ItemsSource = outputs;
            OutputCombo.IsEnabled = outputs.Count > 0;
            int outIdx = outputs.FindIndex(d => d.IsDefault);
            OutputCombo.SelectedIndex = outIdx >= 0 ? outIdx : (outputs.Count > 0 ? 0 : -1);

            MicCombo.ItemsSource = audioStatus.AlternativeMicrophones;
            MicCombo.IsEnabled = audioStatus.AlternativeMicrophones.Count > 0;
            int micIdx = -1;
            for (int i = 0; i < audioStatus.AlternativeMicrophones.Count; i++)
            {
                if (audioStatus.AlternativeMicrophones[i].IsDefault)
                {
                    micIdx = i;
                    break;
                }
            }
            MicCombo.SelectedIndex = micIdx >= 0 ? micIdx : (audioStatus.AlternativeMicrophones.Count > 0 ? 0 : -1);
            _suppressDrawerEvents = false;
        }

        if (!_connectionBusy)
        {
            UpdatePrimaryButtonLabel();
        }
    }

    public void ShowPopup(bool activate, bool autoHide = true)
    {
        _autoHideMode = autoHide;
        UpdateLayout();
        PositionNearTaskbar();
        ShowActivated = activate;

        CardBorder.Opacity = 0;
        SlideTransform.Y = 18;
        Show();
        if (activate)
        {
            Activate();
        }
        VectorView.SetFloating(true);

        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(210))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var slide = new DoubleAnimation(18, 0, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        CardBorder.BeginAnimation(OpacityProperty, fade);
        SlideTransform.BeginAnimation(TranslateTransform.YProperty, slide);

        _autoHideTimer.Stop();
        if (autoHide)
        {
            _autoHideTimer.Start();
        }
    }

    public void PrepareForStaticCapture()
    {
        _autoHideTimer.Stop();
        CardBorder.BeginAnimation(OpacityProperty, null);
        SlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
        CardBorder.Opacity = 1;
        SlideTransform.Y = 0;
        VectorView.SetFloating(false);
    }

    public void HidePopup()
    {
        _autoHideTimer.Stop();
        VectorView.SetFloating(false);
        if (IsVisible)
        {
            Hide();
        }
    }

    private void ApplyAudioBanner(AudioProfileStatus status, AppSettings settings)
    {
        switch (_currentBannerState)
        {
            case AudioBannerState.HfpWarning:
                AudioStatusText.Text = Strings.AudioHfpWarning;
                SetBannerBackground("WarningBannerBgBrush");
                SetBannerAction(
                    visible: status.AlternativeMicrophones.Count > 0 || !string.IsNullOrEmpty(status.PreferredA2dpOutputId),
                    label: Strings.RestoreStereo,
                    useWarningColors: true);
                break;

            case AudioBannerState.StereoActive:
                AudioStatusText.Text = Strings.AudioStereoOk;
                SetBannerBackground("SuccessBannerBgBrush");
                SetBannerAction(visible: false, label: string.Empty, useWarningColors: false);
                break;

            case AudioBannerState.ConnectedOutputElsewhere:
                AudioStatusText.Text = Strings.AudioOutputElsewhere;
                SetBannerBackground("NeutralBannerBgBrush");
                SetBannerAction(
                    visible: !string.IsNullOrEmpty(status.PreferredA2dpOutputId),
                    label: Strings.SwitchAudioToAirPods,
                    useWarningColors: false);
                break;

            default:
                bool hasBoundDevice = settings.BoundDeviceAddress != 0;
                AudioStatusText.Text = hasBoundDevice ? Strings.AudioDisconnected : Strings.AudioPairHint;
                SetBannerBackground("NeutralBannerBgBrush");
                SetBannerAction(
                    visible: !hasBoundDevice,
                    label: Strings.OpenBluetoothSettings,
                    useWarningColors: false);
                break;
        }
    }

    private void SetBannerBackground(string brushKey)
    {
        if (TryFindResource(brushKey) is Brush bg)
        {
            AudioBanner.Background = bg;
        }
    }

    private void SetBannerAction(bool visible, string label, bool useWarningColors)
    {
        AudioBannerActionButton.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible)
        {
            return;
        }

        AudioBannerActionButton.Content = label;
        if (useWarningColors)
        {
            if (TryFindResource("WarningBrush") is Brush warnBg)
            {
                AudioBannerActionButton.Background = warnBg;
            }
            AudioBannerActionButton.Foreground = new SolidColorBrush(Color.FromRgb(0x11, 0x11, 0x11));
        }
        else
        {
            if (TryFindResource("AccentBrush") is Brush accentBg)
            {
                AudioBannerActionButton.Background = accentBg;
            }
            if (TryFindResource("AccentTextBrush") is Brush accentFg)
            {
                AudioBannerActionButton.Foreground = accentFg;
            }
        }
    }

    private void UpdatePrimaryButtonLabel()
    {
        if (_settings.BoundDeviceAddress == 0)
        {
            PrimaryActionButton.Content = Strings.OpenBluetoothSettings;
            return;
        }

        bool connected = _snapshot?.IsBluetoothConnected == true || _audioStatus.IsBoundDeviceAudioActive;
        PrimaryActionButton.Content = connected ? Strings.Disconnect : Strings.Connect;
    }

    private void SetStatusDot(bool connected)
    {
        string key = connected ? "SuccessBrush" : "TextSecondaryBrush";
        if (TryFindResource(key) is Brush brush)
        {
            StatusDot.Fill = brush;
        }
    }

    private void PositionNearTaskbar()
    {
        Rect workArea = SystemParameters.WorkArea;
        double effectiveHeight = ActualHeight > 0
            ? ActualHeight
            : Math.Max(DesiredSize.Height, MinHeight);
        Left = workArea.Right - Width - 12;
        Top = workArea.Bottom - effectiveHeight - 12;
    }

    private static string FormatEarLabel(string baseName, EarWearState wear) => wear switch
    {
        EarWearState.InEar => $"{baseName} • {Strings.InEar}",
        _ => baseName
    };

    private void OnCloseClicked(object sender, RoutedEventArgs e) => HidePopup();

    private void OnPrimaryActionClicked(object sender, RoutedEventArgs e)
    {
        if (_settings.BoundDeviceAddress == 0)
        {
            OpenBluetoothSettingsRequested?.Invoke(this, EventArgs.Empty);
            return;
        }
        PrimaryActionRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnSettingsClicked(object sender, RoutedEventArgs e)
    {
        HidePopup();
        SettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnBannerActionClicked(object sender, RoutedEventArgs e)
    {
        switch (_currentBannerState)
        {
            case AudioBannerState.HfpWarning:
                RestoreStereoRequested?.Invoke(this, EventArgs.Empty);
                break;
            case AudioBannerState.ConnectedOutputElsewhere:
                SwitchOutputToAirPodsRequested?.Invoke(this, EventArgs.Empty);
                break;
            case AudioBannerState.Disconnected:
                OpenBluetoothSettingsRequested?.Invoke(this, EventArgs.Empty);
                break;
        }
    }

    private void OnHfpShieldClicked(object sender, RoutedEventArgs e)
    {
        bool enabled = HfpShieldCheck.IsChecked == true;
        AutoPreventHfpToggled?.Invoke(this, enabled);
    }

    private void OnAudioDrawerToggled(object sender, RoutedEventArgs e)
    {
        _drawerExpanded = !_drawerExpanded;
        AudioDrawerPanel.Visibility = _drawerExpanded ? Visibility.Visible : Visibility.Collapsed;
        AudioDrawerChevron.Text = _drawerExpanded ? "▴" : "▾";
        UpdateLayout();
        if (IsVisible)
        {
            PositionNearTaskbar();
        }
    }

    private void OnOutputComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressDrawerEvents || !IsLoaded || OutputCombo.SelectedItem is not AudioDeviceInfo dev)
        {
            return;
        }
        if (!dev.IsDefault)
        {
            OutputDeviceSelected?.Invoke(this, dev.Id);
        }
    }

    private void OnMicComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressDrawerEvents || !IsLoaded || MicCombo.SelectedItem is not AudioDeviceInfo dev)
        {
            return;
        }
        if (!dev.IsDefault)
        {
            MicrophoneSelected?.Invoke(this, dev.Id);
        }
    }

    private void OnMuteClicked(object sender, RoutedEventArgs e) =>
        MuteToggled?.Invoke(this, EventArgs.Empty);

    private void OnVolumeSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressVolumeEvents || !IsLoaded)
        {
            return;
        }

        int pct = (int)Math.Round(e.NewValue);
        VolumePercentText.Text = $"{pct}%";
        VolumeChanged?.Invoke(this, (float)(pct / 100.0));
    }
}
