using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SgaPods.App.Localization;
using SgaPods.App.Theme;
using SgaPods.App.Tray;
using SgaPods.App.Views;
using SgaPods.Core.Abstractions;
using SgaPods.Core.Alerts;
using SgaPods.Core.Models;
using SgaPods.Core.Services;
using SgaPods.Windows.Bluetooth;
using SgaPods.Windows.Media;
using SgaPods.Windows.SystemIntegration;

namespace SgaPods.App;

public partial class App : Application
{
    private const string WakeEventName = @"Local\SgaPods_SingleInstance_WakeEvent";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _wakeEvent;
    private RegisteredWaitHandle? _wakeRegistration;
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
        bool captureScreenshots = TryGetScreenshotOutputDir(e.Args, out string? screenshotDir);
        bool headlessRun = smokeTest || captureScreenshots;
        if (headlessRun)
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
                if (EventWaitHandle.TryOpenExisting(WakeEventName, out EventWaitHandle? existingWake))
                {
                    using (existingWake)
                    {
                        existingWake.Set();
                    }
                }
                Shutdown(0);
                return;
            }

            _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName);
            _wakeRegistration = ThreadPool.RegisterWaitForSingleObject(
                _wakeEvent,
                (_, _) => Dispatcher.BeginInvoke(ShowInteractiveFlyoutFromWake),
                null,
                Timeout.Infinite,
                executeOnlyOnce: false);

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

        string? tempSmokeDir = headlessRun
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

        _hotkeyService = headlessRun ? null : new GlobalHotkeyService();
        _popupWindow = new PopupWindow();

        if (headlessRun)
        {
            try
            {
                if (captureScreenshots && !string.IsNullOrWhiteSpace(screenshotDir))
                {
                    CaptureScreenshots(screenshotDir);
                }
                else
                {
                    RunSmokeVerification();
                }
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
        await RefreshTrayExtrasAsync();
        SyncAllViews(_coordinator.CurrentSnapshot, _coordinator.LastAudioProfileStatus);
        AppFileLogger.Info("SgaPods v1.2.0 started cleanly.");
        AppFileLogger.TrimWorkingSet();
        _ = CheckForUpdatesInBackgroundAsync();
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
            _ = RefreshTrayExtrasAsync();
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
            _popupWindow.UpdateView(
                snap,
                _coordinator.LastAudioProfileStatus,
                _coordinator.CurrentSettings,
                _coordinator.CurrentPhantomSessions,
                _coordinator.EstimatedRemainingBattery);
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
        _tray.ToggleHandsfreeRequested += async (_, _) => await ToggleHandsfreeFromTrayAsync();
        _tray.SwitchDeviceRequested += async (_, device) => await SwitchDeviceFromTrayAsync(device);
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

        _popupWindow.UpdateView(
            _coordinator.CurrentSnapshot,
            _coordinator.GetAudioProfileStatus(),
            _coordinator.CurrentSettings,
            _coordinator.CurrentPhantomSessions,
            _coordinator.EstimatedRemainingBattery);
        _popupWindow.ShowPopup(activate: true, autoHide: false);
    }

    private void ShowInteractiveFlyoutFromWake()
    {
        if (_coordinator is null || _popupWindow is null)
        {
            return;
        }

        _popupWindow.UpdateView(
            _coordinator.CurrentSnapshot,
            _coordinator.GetAudioProfileStatus(),
            _coordinator.CurrentSettings,
            _coordinator.CurrentPhantomSessions,
            _coordinator.EstimatedRemainingBattery);
        _popupWindow.ShowPopup(activate: true, autoHide: false);
    }

    private async Task RefreshTrayExtrasAsync()
    {
        if (_coordinator is null || _btService is null || _handsfreeService is null || _tray is null)
        {
            return;
        }

        try
        {
            IReadOnlyList<PairedBluetoothDevice> paired = await _btService.GetPairedDevicesAsync();
            List<SavedDeviceProfile> combined = paired
                .Where(d => d.Address != 0 && (d.IsLikelyAppleAccessory || d.Address == _coordinator.CurrentSettings.BoundDeviceAddress))
                .Select(d => new SavedDeviceProfile(d.Address, d.Name))
                .ToList();

            _tray.UpdateAvailableDevices(combined);

            ulong targetAddr = _coordinator.CurrentSettings.BoundDeviceAddress;
            if (targetAddr == 0)
            {
                PairedBluetoothDevice? candidate = paired.FirstOrDefault(d => d.IsLikelyAppleAccessory && d.IsConnected)
                    ?? paired.FirstOrDefault(d => d.IsLikelyAppleAccessory);
                targetAddr = candidate?.Address ?? 0;
            }

            HandsfreeServiceState hfState = targetAddr != 0
                ? await Task.Run(() => _handsfreeService.GetHandsfreeState(targetAddr))
                : HandsfreeServiceState.Unavailable;
            _tray.UpdateHandsfreeState(hfState);
        }
        catch
        {
            // Keep tray responsive on transient Bluetooth lookup failures
        }
    }

    private async Task ToggleHandsfreeFromTrayAsync()
    {
        if (_coordinator is null || _btService is null || _handsfreeService is null || _tray is null)
        {
            return;
        }

        ulong targetAddr = _coordinator.CurrentSettings.BoundDeviceAddress;
        if (targetAddr == 0)
        {
            IReadOnlyList<PairedBluetoothDevice> paired = await _btService.GetPairedDevicesAsync();
            targetAddr = (paired.FirstOrDefault(d => d.IsLikelyAppleAccessory && d.IsConnected)
                ?? paired.FirstOrDefault(d => d.IsLikelyAppleAccessory))?.Address ?? 0;
        }

        if (targetAddr == 0)
        {
            return;
        }

        HandsfreeServiceState currentState = await Task.Run(() => _handsfreeService.GetHandsfreeState(targetAddr));
        if (currentState is not (HandsfreeServiceState.Enabled or HandsfreeServiceState.Disabled))
        {
            return;
        }

        bool enable = currentState == HandsfreeServiceState.Disabled;
        HandsfreeOperationResult result = await Task.Run(() => _handsfreeService.SetHandsfreeEnabled(targetAddr, enable));
        HandsfreeServiceState nextState = await Task.Run(() => _handsfreeService.GetHandsfreeState(targetAddr));
        _tray.UpdateHandsfreeState(nextState);

        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.RefreshHandsfreeStatusAsync();
        }

        if (result.Succeeded)
        {
            SyncAllViews(_coordinator.CurrentSnapshot, _coordinator.GetAudioProfileStatus());
            _tray.ShowBalloon(Strings.AppTitle, Strings.HandsfreeToggledToast(enable), warning: false);
        }
        else if (result.CancelledByUser)
        {
            _tray.ShowBalloon(Strings.AppTitle, Strings.HandsfreeUacCancelled, warning: true);
        }
        else
        {
            _tray.ShowBalloon(Strings.AppTitle, Strings.HandsfreeOperationFailed(result.ErrorCode), warning: true);
        }
    }

    private async Task SwitchDeviceFromTrayAsync(SavedDeviceProfile device)
    {
        if (_coordinator is null || _popupWindow is null)
        {
            return;
        }

        _popupWindow.SetConnectionBusy(true, connecting: true);
        try
        {
            await _coordinator.SwitchToDeviceAsync(device.Address, device.Name);
            await RefreshTrayExtrasAsync();
            if (_settingsWindow is { IsVisible: true })
            {
                _settingsWindow.RefreshDeviceListAsync();
                _settingsWindow.RefreshHandsfreeStatusAsync();
            }
        }
        finally
        {
            _popupWindow.SetConnectionBusy(false, connecting: false);
            SyncAllViews(_coordinator.CurrentSnapshot, _coordinator.GetAudioProfileStatus());
        }
    }

    private async Task CheckForUpdatesInBackgroundAsync()
    {
        if (_coordinator is null)
        {
            return;
        }

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(10));
            AppSettings settings = _coordinator.CurrentSettings;
            if (!settings.AutoCheckUpdates)
            {
                return;
            }

            if (settings.LastUpdateCheckUtc is DateTimeOffset lastCheck &&
                DateTimeOffset.UtcNow - lastCheck < TimeSpan.FromHours(24))
            {
                return;
            }

            UpdateCheckResult result = await GitHubUpdateChecker.CheckLatestAsync("1.2.0");
            if (!result.Succeeded)
            {
                return;
            }

            AppSettings updated = _coordinator.CurrentSettings;
            updated.LastUpdateCheckUtc = DateTimeOffset.UtcNow;
            _coordinator.UpdateSettings(updated);

            if (result.UpdateAvailable)
            {
                await Dispatcher.InvokeAsync(() =>
                    _tray?.ShowBalloon(Strings.AppTitle, Strings.UpdateAvailableToast(result.LatestVersion), warning: false));
            }
        }
        catch
        {
            // Ignore silent background update errors
        }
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
            await RefreshTrayExtrasAsync();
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

    private static bool TryGetScreenshotOutputDir(string[] args, out string? outputDir)
    {
        outputDir = null;
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--capture-screenshots", StringComparison.OrdinalIgnoreCase))
            {
                outputDir = args[i + 1];
                return !string.IsNullOrWhiteSpace(outputDir);
            }
        }
        return false;
    }

    private void CaptureScreenshots(string outputDir)
    {
        if (_coordinator is null || _popupWindow is null || _themeManager is null)
        {
            throw new InvalidOperationException("Application components not initialized.");
        }

        Directory.CreateDirectory(outputDir);
        _themeManager.ApplyMode(AppThemeMode.Dark);
        Strings.SetLanguage("en");

        var altMics = new[] { new AudioDeviceInfo("mic-1", "PC Microphone (Desk)", IsBluetooth: false, IsDefault: true) };
        var outputs = new[]
        {
            new AudioDeviceInfo("a2dp-1", "AirPods Pro - Find My (Stereo)", IsBluetooth: true, IsDefault: true, IsA2dpStereo: true),
            new AudioDeviceInfo("spk-1", "Desktop Speakers", IsBluetooth: false, IsDefault: false)
        };
        var stereoStatus = new AudioProfileStatus(
            IsAirPodsAudioOutputActive: true,
            IsHandsFreeMicActive: false,
            IsHandsFreeRenderActive: false,
            IsBoundDeviceAudioActive: true,
            ActiveOutputDeviceId: "a2dp-1",
            ActiveOutputDeviceName: "AirPods Pro - Find My (Stereo)",
            ActiveInputDeviceId: "mic-1",
            ActiveInputDeviceName: "PC Microphone (Desk)",
            PreferredA2dpOutputId: "a2dp-1",
            OutputVolumeScalar: 0.72f,
            IsOutputMuted: false,
            OutputDevices: outputs,
            AlternativeMicrophones: altMics);

        var snap = new AccessorySnapshot(
            Model: AccessoryModel.AirPodsPro2UsbC,
            DisplayName: "AirPods Pro - Find My",
            Left: new BatteryReading(85, false),
            Right: new BatteryReading(80, false),
            Case: new BatteryReading(95, true),
            LeftEar: EarWearState.InEar,
            RightEar: EarWearState.InEar,
            BothInCase: false,
            IsLidOpen: true,
            Rssi: -48,
            PrimarySide: EarSide.Left,
            ColorCode: 0x00,
            LastSeenUtc: DateTimeOffset.UtcNow,
            IsBluetoothConnected: true);

        AppSettings previewSettings = _coordinator.CurrentSettings;
        previewSettings.BoundDeviceAddress = 0x6C12701E5B0EUL;
        previewSettings.BoundDeviceName = "AirPods Pro - Find My";
        previewSettings.AutoPreventHfp = true;

        // 1. Capture PopupWindow (Dark Mode)
        _popupWindow.UpdateView(
            snap,
            stereoStatus,
            previewSettings,
            Array.Empty<PhantomAudioSession>(),
            TimeSpan.FromMinutes(220));
        _popupWindow.ShowActivated = false;
        _popupWindow.ShowInTaskbar = false;
        _popupWindow.Left = -32000;
        _popupWindow.Top = -32000;
        _popupWindow.Show();
        _popupWindow.PrepareForStaticCapture();
        RenderWindowToPng(_popupWindow, Path.Combine(outputDir, "popup-dark.png"));
        _popupWindow.Hide();

        // 2. Capture SettingsWindow (Audio & Battery tab, Dark Mode)
        SettingsWindow settingsWindow = EnsureSettingsWindow();
        settingsWindow.SelectPage(1, scrollOffset: 330);
        settingsWindow.RefreshAudioStatus(stereoStatus);
        settingsWindow.RefreshPhantomSessions(Array.Empty<PhantomAudioSession>());
        settingsWindow.ApplyHandsfreePreviewForScreenshot("AirPods Pro - Find My");
        settingsWindow.ShowActivated = false;
        settingsWindow.ShowInTaskbar = false;
        settingsWindow.Left = -32000;
        settingsWindow.Top = -32000;
        settingsWindow.Show();
        settingsWindow.UpdateLayout();
        settingsWindow.SelectPage(1, scrollOffset: 330);
        Brush? settingsBg = TryFindResource("WindowBackgroundBrush") as Brush ?? settingsWindow.Background;
        RenderWindowToPng(settingsWindow, Path.Combine(outputDir, "settings-dark.png"), settingsBg);
        settingsWindow.Hide();
    }

    private static void RenderWindowToPng(Window window, string filePath, Brush? backgroundBrush = null)
    {
        window.UpdateLayout();
        DispatcherFrame frame = new();
        Dispatcher.CurrentDispatcher.BeginInvoke(
            DispatcherPriority.Render,
            new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);

        if (window.Content is not FrameworkElement root)
        {
            throw new InvalidOperationException($"Window {window.GetType().Name} has no content element.");
        }

        double width = Math.Max(1, root.ActualWidth > 0 ? root.ActualWidth : window.ActualWidth);
        double height = Math.Max(1, root.ActualHeight > 0 ? root.ActualHeight : window.ActualHeight);
        const double dpi = 144.0;
        double scale = dpi / 96.0;

        var rtb = new RenderTargetBitmap(
            (int)Math.Ceiling(width * scale),
            (int)Math.Ceiling(height * scale),
            dpi,
            dpi,
            PixelFormats.Pbgra32);

        if (backgroundBrush is not null && !Equals(backgroundBrush, Brushes.Transparent))
        {
            var dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                dc.DrawRectangle(backgroundBrush, null, new Rect(0, 0, width, height));
            }
            rtb.Render(dv);
        }

        rtb.Render(root);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using FileStream fs = File.Create(filePath);
        encoder.Save(fs);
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
            _popupWindow.UpdateView(
                snap,
                audioStatus,
                settings,
                _coordinator.CurrentPhantomSessions,
                _coordinator.EstimatedRemainingBattery);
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
        _wakeRegistration?.Unregister(null);
        _wakeEvent?.Dispose();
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
