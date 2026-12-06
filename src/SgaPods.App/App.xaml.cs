using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using SgaPods.App.Localization;
using SgaPods.App.Theme;
using SgaPods.App.Tray;
using SgaPods.App.Views;
using SgaPods.Core.Alerts;
using SgaPods.Core.Models;
using SgaPods.Core.Services;
using SgaPods.Windows.Bluetooth;
using SgaPods.Windows.Media;
using SgaPods.Windows.SystemIntegration;

namespace SgaPods.App;

public partial class App : Application
{
    private Mutex? _instanceMutex;
    private ThemeManager? _themeManager;
    private WinRtBluetoothDeviceService? _btService;
    private BluetoothHandsfreeService? _handsfreeService;
    private WindowsAutoStartService? _autoStartService;
    private SgaPodsCoordinator? _coordinator;
    private TrayIconController? _tray;
    private PopupWindow? _popupWindow;
    private SettingsWindow? _settingsWindow;
    private GlobalHotkeyService? _hotkeyService;
    private PowerResumeMonitor? _powerResumeMonitor;
    private DispatcherTimer? _tickTimer;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (HandsfreeCliParser.TryParse(e.Args, out HandsfreeCliRequest? handsfreeRequest) && handsfreeRequest is not null)
        {
            int exitCode = BluetoothHandsfreeService.ApplyHandsfreeStateDirect(
                handsfreeRequest.BluetoothAddress,
                handsfreeRequest.Enable);
            Shutdown(exitCode);
            return;
        }

        bool smokeTest = e.Args.Any(a => string.Equals(a, "--smoke-test", StringComparison.OrdinalIgnoreCase));
        if (smokeTest)
        {
            DispatcherUnhandledException += (_, args) =>
            {
                args.Handled = true;
                Console.Error.WriteLine(args.Exception);
                Shutdown(1);
            };
        }
        else
        {
            _instanceMutex = new Mutex(initiallyOwned: true, @"Global\SgaPods_SingleInstance_Mutex", out bool createdNew);
            if (!createdNew)
            {
                Shutdown(0);
                return;
            }

            DispatcherUnhandledException += (_, args) =>
            {
                AppFileLogger.Error("Unhandled UI exception", args.Exception);
                args.Handled = true;
            };
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
                AppFileLogger.Error("Unhandled AppDomain exception", args.ExceptionObject as Exception);
            TaskScheduler.UnobservedTaskException += (_, args) =>
            {
                AppFileLogger.Error("Unobserved task exception", args.Exception);
                args.SetObserved();
            };
        }

        string? tempSmokeDir = smokeTest
            ? Path.Combine(Path.GetTempPath(), $"SgaPods_Smoke_{Guid.NewGuid():N}")
            : null;

        var settingsStore = new JsonSettingsStore(tempSmokeDir);
        var bleScanner = new WinRtBleScanner();
        _btService = new WinRtBluetoothDeviceService();
        _handsfreeService = new BluetoothHandsfreeService();
        var mediaController = new WinRtMediaController();
        var audioService = new CoreAudioEndpointService();
        _autoStartService = new WindowsAutoStartService();
        var userPresence = new UserNotificationStateService();

        _themeManager = new ThemeManager();
        _coordinator = new SgaPodsCoordinator(bleScanner, _btService, mediaController, audioService, settingsStore, userPresence);

        AppSettings initialSettings = _coordinator.CurrentSettings;
        Strings.SetLanguage(initialSettings.Language);
        _themeManager.ApplyMode(initialSettings.ThemeMode);

        _hotkeyService = smokeTest ? null : new GlobalHotkeyService();
        _popupWindow = new PopupWindow();

        if (smokeTest)
        {
            try
            {
                RunSmokeVerification();
                Shutdown(0);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                Shutdown(1);
            }
            finally
            {
                if (tempSmokeDir is not null && Directory.Exists(tempSmokeDir))
                {
                    try { Directory.Delete(tempSmokeDir, recursive: true); } catch { }
                }
            }
            return;
        }

        _tray = new TrayIconController();
        _powerResumeMonitor = new PowerResumeMonitor();

        WireEvents();
        _hotkeyService?.Configure(
            initialSettings.GlobalHotkeysEnabled,
            initialSettings.ConnectHotkey,
            initialSettings.PopupHotkey);

        _tickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _tickTimer.Tick += async (_, _) =>
        {
            if (_coordinator is not null)
            {
                await _coordinator.TickAsync(DateTimeOffset.UtcNow);
            }
        };
        _tickTimer.Start();

        await _coordinator.StartAsync();
        SyncAllViews(_coordinator.CurrentSnapshot, _coordinator.LastAudioProfileStatus);
        AppFileLogger.Info("SgaPods v1.1.0 started cleanly.");
        AppFileLogger.TrimWorkingSet();
    }

    private SettingsWindow EnsureSettingsWindow()
    {
        if (_settingsWindow is not null)
        {
            return _settingsWindow;
        }

        if (_coordinator is null || _btService is null || _themeManager is null || _autoStartService is null)
        {
            throw new InvalidOperationException("Application services are not initialized.");
        }

        var win = new SettingsWindow(_coordinator, _btService, _themeManager, _autoStartService, _hotkeyService, _handsfreeService);
        win.IsVisibleChanged += (_, _) =>
        {
            if (!win.IsVisible)
            {
                AppFileLogger.TrimWorkingSet();
            }
        };
        _settingsWindow = win;
        return win;
    }

    private void WireEvents()
    {
        if (_coordinator is null || _tray is null || _popupWindow is null || _themeManager is null)
        {
            return;
        }

        _coordinator.SnapshotChanged += (_, snap) => Dispatcher.BeginInvoke(() =>
            SyncAllViews(snap, _coordinator.LastAudioProfileStatus));

        _coordinator.AudioProfileChanged += (_, status) => Dispatcher.BeginInvoke(() =>
            SyncAllViews(_coordinator.CurrentSnapshot, status));

        _coordinator.SettingsChanged += (_, updated) => Dispatcher.BeginInvoke(() =>
        {
            _hotkeyService?.Configure(updated.GlobalHotkeysEnabled, updated.ConnectHotkey, updated.PopupHotkey);
            if (_settingsWindow is not null)
            {
                _settingsWindow.RefreshHotkeyStatus();
            }
            SyncAllViews(_coordinator.CurrentSnapshot, _coordinator.LastAudioProfileStatus);
        });

        _coordinator.HfpAutoCorrected += (_, micName) => Dispatcher.BeginInvoke(() =>
            _tray.ShowBalloon(Strings.AppTitle, Strings.HfpFixedToast(micName), warning: false));

        _coordinator.PhantomSessionsChanged += (_, phantoms) => Dispatcher.BeginInvoke(() =>
        {
            if (_popupWindow.IsVisible)
            {
                _popupWindow.UpdateView(_coordinator.CurrentSnapshot, _coordinator.LastAudioProfileStatus, _coordinator.CurrentSettings, phantoms);
            }
            if (_settingsWindow is { IsVisible: true })
            {
                _settingsWindow.RefreshPhantomSessions(phantoms);
            }
        });

        _coordinator.IdleDisconnected += (_, minutes) => Dispatcher.BeginInvoke(() =>
            _tray.ShowBalloon(Strings.AppTitle, Strings.IdleDisconnectToast(minutes), warning: false));

        _coordinator.PopupRequested += (_, snap) => Dispatcher.BeginInvoke(() =>
        {
            _popupWindow.UpdateView(snap, _coordinator.LastAudioProfileStatus, _coordinator.CurrentSettings, _coordinator.CurrentPhantomSessions);
            _popupWindow.ShowPopup(activate: false, autoHide: true);
        });

        _coordinator.PopupDismissRequested += (_, _) => Dispatcher.BeginInvoke(() =>
            _popupWindow.HidePopup());

        _coordinator.LowBatteryAlertRaised += (_, alert) => Dispatcher.BeginInvoke(() =>
        {
            string componentName = alert.Component switch
            {
                BatteryComponentKind.Left => Strings.Left,
                BatteryComponentKind.Right => Strings.Right,
                _ => Strings.Case
            };
            _tray.ShowBalloon(Strings.LowBatteryTitle, Strings.LowBatteryBody(componentName, alert.Percentage), warning: true);
        });

        _coordinator.DiagnosticRecorded += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (_settingsWindow is { IsVisible: true })
            {
                _settingsWindow.RefreshDiagnostics();
            }
        });

        _themeManager.ThemeChanged += (_, _) => Dispatcher.BeginInvoke(() =>
            SyncAllViews(_coordinator.CurrentSnapshot, _coordinator.LastAudioProfileStatus));

        Strings.LanguageChanged += (_, _) => Dispatcher.BeginInvoke(() =>
            SyncAllViews(_coordinator.CurrentSnapshot, _coordinator.LastAudioProfileStatus));

        _tray.ShowPopupRequested += (_, _) => ToggleInteractiveFlyout();
        _tray.ShowSettingsRequested += (_, _) => OpenSettingsWindow();
        _tray.ConnectToggleRequested += async (_, _) => await ToggleConnectionFromUiAsync();
        _tray.SwitchOutputToAirPodsRequested += (_, _) => SwitchOutputToAirPods();
        _tray.ToggleAutoHfpRequested += (_, _) => ToggleAutoHfp(!_coordinator.CurrentSettings.AutoPreventHfp);
        _tray.SwitchMicrophoneRequested += (_, micId) => _coordinator.SwitchMicrophone(micId);
        _tray.QuitRequested += (_, _) => Shutdown(0);

        _popupWindow.PrimaryActionRequested += async (_, _) => await ToggleConnectionFromUiAsync();
        _popupWindow.SettingsRequested += (_, _) => OpenSettingsWindow();
        _popupWindow.RestoreStereoRequested += (_, _) => _coordinator.RestoreStereoAudio();
        _popupWindow.SwitchOutputToAirPodsRequested += (_, _) => SwitchOutputToAirPods();
        _popupWindow.OpenBluetoothSettingsRequested += (_, _) => OpenWindowsBluetoothSettings();
        _popupWindow.AutoPreventHfpToggled += (_, enabled) => ToggleAutoHfp(enabled);
        _popupWindow.VolumeChanged += (_, scalar) => _coordinator.SetOutputVolume(scalar);
        _popupWindow.MuteToggled += (_, _) => _coordinator.ToggleOutputMute();
        _popupWindow.OutputDeviceSelected += (_, outputId) => _coordinator.SwitchOutput(outputId);
        _popupWindow.MicrophoneSelected += (_, micId) => _coordinator.SwitchMicrophone(micId);

        if (_hotkeyService is not null)
        {
            _hotkeyService.TogglePopupRequested += (_, _) => Dispatcher.BeginInvoke(ToggleInteractiveFlyout);
            _hotkeyService.ToggleConnectRequested += async (_, _) =>
                await Dispatcher.InvokeAsync(ToggleConnectionFromUiAsync).Task.Unwrap();
        }

        if (_powerResumeMonitor is not null)
        {
            _powerResumeMonitor.Resumed += async (_, _) =>
            {
                if (_coordinator is not null)
                {
                    await _coordinator.HandleSystemResumeAsync();
                    AppFileLogger.Info("Resumed from sleep/suspend and refreshed Bluetooth state.");
                }
            };
        }
    }

    private void ToggleInteractiveFlyout()
    {
        if (_coordinator is null || _popupWindow is null)
        {
            return;
        }

        if (_popupWindow.IsVisible)
        {
            _popupWindow.HidePopup();
            return;
        }

        if (_popupWindow.WasRecentlyDeactivated)
        {
            return;
        }

        _popupWindow.UpdateView(_coordinator.CurrentSnapshot, _coordinator.GetAudioProfileStatus(), _coordinator.CurrentSettings, _coordinator.CurrentPhantomSessions);
        _popupWindow.ShowPopup(activate: true, autoHide: false);
    }

    private async Task ToggleConnectionFromUiAsync()
    {
        if (_coordinator is null || _popupWindow is null)
        {
            return;
        }

        bool connecting = _coordinator.CurrentSnapshot?.IsBluetoothConnected != true;
        _popupWindow.SetConnectionBusy(true, connecting);
        try
        {
            await _coordinator.ToggleConnectionAsync();
        }
        finally
        {
            _popupWindow.SetConnectionBusy(false, false);
            SyncAllViews(_coordinator.CurrentSnapshot, _coordinator.GetAudioProfileStatus());
        }
    }

    private void SwitchOutputToAirPods()
    {
        if (_coordinator is null)
        {
            return;
        }

        AudioProfileStatus status = _coordinator.GetAudioProfileStatus();
        if (!string.IsNullOrEmpty(status.PreferredA2dpOutputId))
        {
            _coordinator.SwitchOutput(status.PreferredA2dpOutputId);
        }
    }

    private void ToggleAutoHfp(bool enabled)
    {
        if (_coordinator is null)
        {
            return;
        }

        AppSettings next = _coordinator.CurrentSettings;
        next.AutoPreventHfp = enabled;
        _coordinator.UpdateSettings(next);
        if (enabled)
        {
            _coordinator.EvaluateHfpGuard();
        }
    }

    private static void OpenWindowsBluetoothSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell launch failures
        }
    }

    private void RunSmokeVerification()
    {
        if (_coordinator is null || _popupWindow is null || _themeManager is null)
        {
            throw new InvalidOperationException("Application components not initialized.");
        }

        SettingsWindow settingsWindow = EnsureSettingsWindow();
        AccessorySnapshot preview = _coordinator.CreatePreviewSnapshot();
        AppSettings settings = _coordinator.CurrentSettings;
        var altMics = new[] { new AudioDeviceInfo("mic-1", "PC Microphone", IsBluetooth: false, IsDefault: true) };
        var outputs = new[]
        {
            new AudioDeviceInfo("a2dp-1", "AirPods Pro", IsBluetooth: true, IsDefault: true, IsA2dpStereo: true),
            new AudioDeviceInfo("spk-1", "Monitor", IsBluetooth: false, IsDefault: false)
        };

        var disconnectedStatus = AudioProfileStatus.Empty;
        var elsewhereStatus = new AudioProfileStatus(
            IsAirPodsAudioOutputActive: false,
            IsHandsFreeMicActive: false,
            IsHandsFreeRenderActive: false,
            IsBoundDeviceAudioActive: true,
            ActiveOutputDeviceId: "spk-1",
            ActiveOutputDeviceName: "Monitor",
            ActiveInputDeviceId: "mic-1",
            ActiveInputDeviceName: "PC Microphone",
            PreferredA2dpOutputId: "a2dp-1",
            OutputVolumeScalar: 0.65f,
            IsOutputMuted: false,
            OutputDevices: outputs,
            AlternativeMicrophones: altMics);
        var stereoStatus = elsewhereStatus with
        {
            IsAirPodsAudioOutputActive = true,
            ActiveOutputDeviceId = "a2dp-1",
            ActiveOutputDeviceName = "AirPods Pro"
        };
        var hfpStatus = stereoStatus with
        {
            IsHandsFreeMicActive = true,
            ActiveInputDeviceName = "AirPods Hands-Free"
        };

        _themeManager.ApplyMode(AppThemeMode.Dark);
        Strings.SetLanguage("tr");
        var mockPhantoms = new[] { new PhantomAudioSession(4242, "chrome", TimeSpan.FromMinutes(3)) };
        foreach (AudioProfileStatus status in new[] { disconnectedStatus, elsewhereStatus, stereoStatus, hfpStatus })
        {
            _popupWindow.UpdateView(preview, status, settings, mockPhantoms);
            if (!_popupWindow.HasLoadedHeroRender)
            {
                throw new InvalidOperationException("ProBuds Imagen hero asset failed to load.");
            }
            if (_popupWindow.PrimaryActionButton.Visibility != Visibility.Visible)
            {
                throw new InvalidOperationException("PopupWindow PrimaryActionButton must remain visible.");
            }
            settingsWindow.RefreshAudioStatus(status);
        }
        settingsWindow.RefreshPhantomSessions(mockPhantoms);
        settingsWindow.RefreshHandsfreeStatus();
        settingsWindow.RefreshDiagnostics();

        _themeManager.ApplyMode(AppThemeMode.Light);
        Strings.SetLanguage("en");
        _popupWindow.UpdateView(preview with { Model = AccessoryModel.AirPodsMax }, stereoStatus, settings);
        if (!_popupWindow.HasLoadedHeroRender)
        {
            throw new InvalidOperationException("OverEar Imagen hero asset failed to load.");
        }
        _popupWindow.UpdateView(preview with { Model = AccessoryModel.AirPods4 }, hfpStatus, settings);
        if (!_popupWindow.HasLoadedHeroRender)
        {
            throw new InvalidOperationException("StemBuds Imagen hero asset failed to load.");
        }

        using var icon = TrayIconRenderer.CreateIcon(85, isDarkTheme: true);
        if (icon.Handle == IntPtr.Zero)
        {
            throw new InvalidOperationException("Tray icon rendering failed.");
        }
    }

    private void OpenSettingsWindow()
    {
        if (_coordinator is null)
        {
            return;
        }

        SettingsWindow win = EnsureSettingsWindow();
        win.RefreshDeviceListAsync();
        win.RefreshAudioStatus(_coordinator.GetAudioProfileStatus());
        win.RefreshPhantomSessions(_coordinator.CurrentPhantomSessions);
        win.RefreshHandsfreeStatusAsync();
        win.RefreshDiagnostics();
        win.RefreshHotkeyStatus();
        win.Show();
        if (win.WindowState == WindowState.Minimized)
        {
            win.WindowState = WindowState.Normal;
        }
        win.Activate();
    }

    private void SyncAllViews(AccessorySnapshot? snap, AudioProfileStatus audioStatus)
    {
        if (_coordinator is null || _themeManager is null)
        {
            return;
        }

        AppSettings settings = _coordinator.CurrentSettings;
        _tray?.UpdateState(snap, audioStatus, settings, _themeManager.IsDarkMode);
        if (_popupWindow is not null && _popupWindow.IsVisible)
        {
            _popupWindow.UpdateView(snap, audioStatus, settings, _coordinator.CurrentPhantomSessions);
        }
        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.RefreshAudioStatus(audioStatus);
            _settingsWindow.RefreshPhantomSessions(_coordinator.CurrentPhantomSessions);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tickTimer?.Stop();
        _powerResumeMonitor?.Dispose();
        _hotkeyService?.Dispose();
        _settingsWindow?.AllowClose();
        _settingsWindow?.Close();
        _popupWindow?.Close();
        _tray?.Dispose();
        _coordinator?.Dispose();
        _themeManager?.Dispose();
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }
}
