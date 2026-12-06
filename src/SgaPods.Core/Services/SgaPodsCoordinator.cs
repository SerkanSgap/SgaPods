using SgaPods.Core.Abstractions;
using SgaPods.Core.Alerts;
using SgaPods.Core.Models;
using SgaPods.Core.Protocol;

namespace SgaPods.Core.Services;

public sealed record DiagnosticEntry(
    DateTimeOffset TimestampUtc,
    string MaskedAddress,
    AccessoryModel Model,
    short Rssi,
    int? LeftPercent,
    int? RightPercent,
    int? CasePercent,
    bool IsLidOpen,
    EarWearState LeftEar,
    EarWearState RightEar,
    string Note);

public sealed class SgaPodsCoordinator : IDisposable
{
    public const int MaxDiagnosticEntries = 50;
    public static readonly TimeSpan SilenceResetDuration = TimeSpan.FromMilliseconds(1500);
    public static readonly TimeSpan AutoConnectFailureCooldown = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan AutoBindRetryInterval = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan AutoHfpFixCooldown = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan PowerPollInterval = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan PhantomSilentThreshold = TimeSpan.FromSeconds(15);
    public const float AudiblePeakThreshold = 0.0005f;

    private readonly IBleScanner _bleScanner;
    private readonly IBluetoothDeviceService _bluetoothService;
    private readonly IMediaController _mediaController;
    private readonly IAudioEndpointService _audioEndpointService;
    private readonly ISettingsStore _settingsStore;
    private readonly IUserPresenceService? _userPresenceService;
    private readonly AccessoryStateTracker _tracker = new();
    private readonly LowBatteryAlertMonitor _alertMonitor = new();
    private readonly BatteryTimeEstimator _batteryEstimator = new();
    private readonly Queue<DiagnosticEntry> _diagnostics = new();
    private readonly Dictionary<(uint Pid, string Name), DateTimeOffset> _silentSessionSinceUtc = new();
    private readonly object _sync = new();

    private AppSettings _settings;
    private bool _started;
    private bool _pausedByCoordinator;
    private bool _isBluetoothConnected;
    private bool _wasExternalAudioPlaying;
    private DateTimeOffset? _externalSilenceSinceUtc;
    private bool _armedForAudioAutoConnect = true;
    private DateTimeOffset? _lastAutoConnectFailureUtc;
    private bool _autoConnectInFlight;
    private DateTimeOffset? _lastAutoBindAttemptUtc;
    private bool _autoBindInFlight;
    private DateTimeOffset? _lastAutoHfpFixUtc;
    private DateTimeOffset? _lastPowerPollUtc;
    private DateTimeOffset? _lastPhantomNotifyUtc;
    private DateTimeOffset? _lastAudibleActivityUtc;
    private IReadOnlyList<PhantomAudioSession> _currentPhantomSessions = Array.Empty<PhantomAudioSession>();
    private AudioProfileStatus _lastAudioProfileStatus = AudioProfileStatus.Empty;

    public SgaPodsCoordinator(
        IBleScanner bleScanner,
        IBluetoothDeviceService bluetoothService,
        IMediaController mediaController,
        IAudioEndpointService audioEndpointService,
        ISettingsStore settingsStore,
        IUserPresenceService? userPresenceService = null)
    {
        _bleScanner = bleScanner;
        _bluetoothService = bluetoothService;
        _mediaController = mediaController;
        _audioEndpointService = audioEndpointService;
        _settingsStore = settingsStore;
        _userPresenceService = userPresenceService;

        _settings = _settingsStore.Load();
        ApplyTrackerConfiguration();
    }

    public event EventHandler<AccessorySnapshot?>? SnapshotChanged;
    public event EventHandler<AccessorySnapshot>? PopupRequested;
    public event EventHandler? PopupDismissRequested;
    public event EventHandler<LowBatteryAlert>? LowBatteryAlertRaised;
    public event EventHandler<AudioProfileStatus>? AudioProfileChanged;
    public event EventHandler<string>? HfpAutoCorrected;
    public event EventHandler<DiagnosticEntry>? DiagnosticRecorded;
    public event EventHandler<bool>? ScannerStateChanged;
    public event EventHandler<AppSettings>? SettingsChanged;
    public event EventHandler<IReadOnlyList<PhantomAudioSession>>? PhantomSessionsChanged;
    public event EventHandler<int>? IdleDisconnected;

    public IReadOnlyList<PhantomAudioSession> CurrentPhantomSessions
    {
        get
        {
            lock (_sync)
            {
                return _currentPhantomSessions;
            }
        }
    }

    public AppSettings CurrentSettings
    {
        get
        {
            lock (_sync)
            {
                return _settings.Clone();
            }
        }
    }

    public AccessorySnapshot? CurrentSnapshot => _tracker.CurrentSnapshot;

    public TimeSpan? EstimatedRemainingBattery
    {
        get
        {
            AccessorySnapshot? snapshot = _tracker.CurrentSnapshot;
            lock (_sync)
            {
                return _batteryEstimator.GetEstimatedRemaining(snapshot);
            }
        }
    }

    public bool IsScannerRunning => _bleScanner.IsRunning;

    public IReadOnlyList<DiagnosticEntry> GetDiagnostics()
    {
        lock (_sync)
        {
            return _diagnostics.ToArray();
        }
    }

    public AudioProfileStatus LastAudioProfileStatus
    {
        get
        {
            lock (_sync)
            {
                return _lastAudioProfileStatus;
            }
        }
    }

    public AudioProfileStatus GetAudioProfileStatus()
    {
        AudioProfileStatus status = _audioEndpointService.GetAudioProfileStatus(CurrentSettings.BoundDeviceAddress);
        lock (_sync)
        {
            _lastAudioProfileStatus = status;
        }
        AudioProfileChanged?.Invoke(this, status);
        return status;
    }

    public AudioProfileStatus EvaluateHfpGuard(DateTimeOffset? nowUtc = null)
    {
        DateTimeOffset utcNow = nowUtc ?? DateTimeOffset.UtcNow;
        AppSettings settings = CurrentSettings;
        AudioProfileStatus status = _audioEndpointService.GetAudioProfileStatus(settings.BoundDeviceAddress);

        bool connected;
        bool cooldownElapsed;
        lock (_sync)
        {
            if (settings.BoundDeviceAddress != 0 && status.IsBoundDeviceAudioActive && !_isBluetoothConnected)
            {
                _isBluetoothConnected = true;
                _tracker.SetBluetoothConnected(true);
            }
            connected = _isBluetoothConnected;
            cooldownElapsed = _lastAutoHfpFixUtc is null || utcNow - _lastAutoHfpFixUtc.Value >= AutoHfpFixCooldown;
        }

        string? fixedMicName = null;
        bool changed = false;

        if (settings.AutoPreventHfp &&
            cooldownElapsed &&
            (connected || status.IsBoundDeviceAudioActive || status.IsAirPodsAudioOutputActive))
        {
            if (status.IsHandsFreeMicActive && status.AlternativeMicrophones.Count > 0)
            {
                AudioDeviceInfo targetMic = ResolvePreferredMicrophone(settings.PreferredMicrophoneId, status.AlternativeMicrophones);
                lock (_sync)
                {
                    _lastAutoHfpFixUtc = utcNow;
                }

                if (_audioEndpointService.SwitchDefaultMicrophone(targetMic.Id))
                {
                    fixedMicName = targetMic.Name;
                    changed = true;
                }
            }

            if (status.IsHandsFreeRenderActive && !string.IsNullOrEmpty(status.PreferredA2dpOutputId))
            {
                lock (_sync)
                {
                    _lastAutoHfpFixUtc = utcNow;
                }

                if (_audioEndpointService.SwitchDefaultOutput(status.PreferredA2dpOutputId))
                {
                    changed = true;
                }
            }
        }

        if (changed)
        {
            status = _audioEndpointService.GetAudioProfileStatus(settings.BoundDeviceAddress);
        }

        lock (_sync)
        {
            _lastAudioProfileStatus = status;
        }

        AudioProfileChanged?.Invoke(this, status);

        if (fixedMicName is not null)
        {
            HfpAutoCorrected?.Invoke(this, fixedMicName);
        }

        return status;
    }

    public bool SwitchMicrophone(string deviceId)
    {
        bool switched = _audioEndpointService.SwitchDefaultMicrophone(deviceId);
        if (switched)
        {
            AppSettings next = CurrentSettings;
            if (!string.Equals(next.PreferredMicrophoneId, deviceId, StringComparison.OrdinalIgnoreCase))
            {
                next.PreferredMicrophoneId = deviceId;
                UpdateSettings(next);
            }
            GetAudioProfileStatus();
        }
        return switched;
    }

    public bool SwitchOutput(string deviceId)
    {
        bool switched = _audioEndpointService.SwitchDefaultOutput(deviceId);
        if (switched)
        {
            GetAudioProfileStatus();
        }
        return switched;
    }

    public bool SetOutputVolume(float scalar)
    {
        bool ok = _audioEndpointService.SetOutputVolume(scalar);
        if (ok)
        {
            GetAudioProfileStatus();
        }
        return ok;
    }

    public bool ToggleOutputMute()
    {
        bool ok = _audioEndpointService.ToggleOutputMute();
        if (ok)
        {
            GetAudioProfileStatus();
        }
        return ok;
    }

    public bool RestoreStereoAudio()
    {
        AppSettings settings = CurrentSettings;
        AudioProfileStatus status = _audioEndpointService.GetAudioProfileStatus(settings.BoundDeviceAddress);
        bool switchedAny = false;

        if (status.IsHandsFreeMicActive && status.AlternativeMicrophones.Count > 0)
        {
            AudioDeviceInfo targetMic = ResolvePreferredMicrophone(settings.PreferredMicrophoneId, status.AlternativeMicrophones);
            if (_audioEndpointService.SwitchDefaultMicrophone(targetMic.Id))
            {
                switchedAny = true;
            }
        }

        if (!string.IsNullOrEmpty(status.PreferredA2dpOutputId) &&
            !string.Equals(status.ActiveOutputDeviceId, status.PreferredA2dpOutputId, StringComparison.OrdinalIgnoreCase))
        {
            if (_audioEndpointService.SwitchDefaultOutput(status.PreferredA2dpOutputId))
            {
                switchedAny = true;
            }
        }

        GetAudioProfileStatus();
        return switchedAny;
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (_started)
            {
                return;
            }
            _started = true;
        }

        _bleScanner.AdvertisementReceived += OnAdvertisementReceived;
        _bleScanner.RunningChanged += OnScannerRunningChanged;
        _bluetoothService.ConnectionChanged += OnBluetoothConnectionChanged;
        _audioEndpointService.AudioEndpointsChanged += OnAudioEndpointsChanged;

        await TryAutoBindPairedAppleDeviceAsync(DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
        await RefreshBoundDeviceAsync(cancellationToken).ConfigureAwait(false);
        _bleScanner.Start();

        AppSettings bootSettings = CurrentSettings;
        bool connectedAtStart;
        lock (_sync)
        {
            connectedAtStart = _isBluetoothConnected;
        }
        if (connectedAtStart && bootSettings.PowerSaverStereoOnly && bootSettings.BoundDeviceAddress != 0)
        {
            await _bluetoothService
                .DisconnectHfpOnlyAsync(bootSettings.BoundDeviceAddress, cancellationToken)
                .ConfigureAwait(false);
        }

        EvaluateHfpGuard();
    }

    public void Stop()
    {
        lock (_sync)
        {
            if (!_started)
            {
                return;
            }
            _started = false;
        }

        _bleScanner.AdvertisementReceived -= OnAdvertisementReceived;
        _bleScanner.RunningChanged -= OnScannerRunningChanged;
        _bluetoothService.ConnectionChanged -= OnBluetoothConnectionChanged;
        _audioEndpointService.AudioEndpointsChanged -= OnAudioEndpointsChanged;
        _bleScanner.Stop();
    }

    public void UpdateSettings(AppSettings updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        AppSettings sanitized = updated.Clone();
        bool addressChanged;
        bool alertDisabled;
        bool hfpGuardEnabled;
        bool stereoOnlyEnabled;
        bool connectedNow;

        lock (_sync)
        {
            addressChanged = _settings.BoundDeviceAddress != sanitized.BoundDeviceAddress;
            alertDisabled = !sanitized.LowBatteryAlertEnabled;
            hfpGuardEnabled = !_settings.AutoPreventHfp && sanitized.AutoPreventHfp;
            stereoOnlyEnabled = !_settings.PowerSaverStereoOnly && sanitized.PowerSaverStereoOnly;
            connectedNow = _isBluetoothConnected;
            _settings = sanitized;
        }

        _settingsStore.Save(sanitized);
        ApplyTrackerConfiguration();

        if (alertDisabled)
        {
            _alertMonitor.Reset();
        }

        if (addressChanged)
        {
            _tracker.Reset();
            _alertMonitor.Reset();
            lock (_sync)
            {
                _batteryEstimator.Reset();
            }
            _pausedByCoordinator = false;
            _bluetoothService.MonitorAddress(sanitized.BoundDeviceAddress);
            SnapshotChanged?.Invoke(this, null);
        }

        if (stereoOnlyEnabled && connectedNow && sanitized.BoundDeviceAddress != 0)
        {
            _ = _bluetoothService.DisconnectHfpOnlyAsync(sanitized.BoundDeviceAddress);
        }

        if (hfpGuardEnabled)
        {
            EvaluateHfpGuard();
        }

        SettingsChanged?.Invoke(this, sanitized);
    }

    public async Task BindDeviceAsync(ulong address, string name, CancellationToken cancellationToken = default)
    {
        AppSettings next = CurrentSettings;
        next.BoundDeviceAddress = address;
        next.BoundDeviceName = name;
        next.AutoBindAppleDevice = address != 0;

        if (address != 0)
        {
            List<SavedDeviceProfile> updatedRecent = next.RecentDevices
                .Where(d => d.Address != 0 && d.Address != address)
                .Prepend(new SavedDeviceProfile(address, name))
                .Take(6)
                .ToList();
            next.RecentDevices = updatedRecent;
        }

        UpdateSettings(next);
        await RefreshBoundDeviceAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> SwitchToDeviceAsync(ulong address, string name, CancellationToken cancellationToken = default)
    {
        if (address == 0)
        {
            return false;
        }

        await BindDeviceAsync(address, name, cancellationToken).ConfigureAwait(false);

        bool connectedNow;
        lock (_sync)
        {
            connectedNow = _isBluetoothConnected;
        }

        if (!connectedNow)
        {
            await _bluetoothService
                .ConnectAudioAsync(address, CurrentSettings.PowerSaverStereoOnly, cancellationToken)
                .ConfigureAwait(false);
            await Task.Delay(350, cancellationToken).ConfigureAwait(false);
            await RefreshBoundDeviceAsync(cancellationToken).ConfigureAwait(false);
        }

        GetAudioProfileStatus();
        lock (_sync)
        {
            return _isBluetoothConnected;
        }
    }

    public async Task RefreshBoundDeviceAsync(CancellationToken cancellationToken = default)
    {
        ulong boundAddress = CurrentSettings.BoundDeviceAddress;
        if (boundAddress == 0)
        {
            _bluetoothService.MonitorAddress(0);
            SetBluetoothConnectedState(false);
            return;
        }

        _bluetoothService.MonitorAddress(boundAddress);
        PairedBluetoothDevice? device = await _bluetoothService
            .FindByAddressAsync(boundAddress, cancellationToken)
            .ConfigureAwait(false);

        if (device is not null)
        {
            AccessoryModel model = AccessoryModelExtensions.FromAppleModelId(device.ProductId);
            AppSettings settings = CurrentSettings;
            _tracker.Configure(settings.RssiFloor, settings.EarDebounceMs, model, device.Name, settings.EarPauseMode);
            AudioProfileStatus audio = _audioEndpointService.GetAudioProfileStatus(boundAddress);
            SetBluetoothConnectedState(device.IsConnected || audio.IsBoundDeviceAudioActive);
        }
        else
        {
            SetBluetoothConnectedState(false);
        }
    }

    public async Task<bool> ToggleConnectionAsync(CancellationToken cancellationToken = default)
    {
        AppSettings settings = CurrentSettings;
        ulong address = settings.BoundDeviceAddress;
        if (address == 0)
        {
            return false;
        }

        bool currentlyConnected;
        lock (_sync)
        {
            currentlyConnected = _isBluetoothConnected;
        }

        bool ok = currentlyConnected
            ? await _bluetoothService.DisconnectAudioAsync(address, cancellationToken).ConfigureAwait(false)
            : await _bluetoothService.ConnectAudioAsync(address, settings.PowerSaverStereoOnly, cancellationToken).ConfigureAwait(false);

        await Task.Delay(350, cancellationToken).ConfigureAwait(false);

        PairedBluetoothDevice? refreshed = await _bluetoothService
            .FindByAddressAsync(address, cancellationToken)
            .ConfigureAwait(false);
        AudioProfileStatus audio = _audioEndpointService.GetAudioProfileStatus(address);
        bool actualConnected;

        if (!currentlyConnected)
        {
            actualConnected = ok || refreshed?.IsConnected == true || audio.IsBoundDeviceAudioActive;
            if (actualConnected && !string.IsNullOrEmpty(audio.PreferredA2dpOutputId) && !audio.IsAirPodsAudioOutputActive)
            {
                _audioEndpointService.SwitchDefaultOutput(audio.PreferredA2dpOutputId);
            }
        }
        else
        {
            actualConnected = ok
                ? (refreshed?.IsConnected == true)
                : (refreshed?.IsConnected == true || audio.IsBoundDeviceAudioActive);
        }

        SetBluetoothConnectedState(actualConnected);
        EvaluateHfpGuard();

        return ok;
    }

    public async Task HandleSystemResumeAsync(CancellationToken cancellationToken = default)
    {
        bool isStarted;
        lock (_sync)
        {
            isStarted = _started;
        }

        if (!isStarted)
        {
            return;
        }

        _bleScanner.Stop();
        _bleScanner.Start();
        await TryAutoBindPairedAppleDeviceAsync(DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
        await RefreshBoundDeviceAsync(cancellationToken).ConfigureAwait(false);
        EvaluateHfpGuard();
    }

    public async Task TickAsync(DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        if (_tracker.CheckExpiry(nowUtc))
        {
            _alertMonitor.Reset();
            _pausedByCoordinator = false;
            SnapshotChanged?.Invoke(this, null);
        }

        EarWearState? pendingEar = _tracker.EvaluatePendingDebounce(nowUtc);
        if (pendingEar is not null)
        {
            await HandleEarTransitionAsync(pendingEar.Value).ConfigureAwait(false);
        }

        await TryAutoBindPairedAppleDeviceAsync(nowUtc, cancellationToken).ConfigureAwait(false);
        await EvaluateAudioAutoConnectAsync(nowUtc, cancellationToken).ConfigureAwait(false);
        await EvaluatePowerSaverAsync(nowUtc, cancellationToken).ConfigureAwait(false);
    }

    public AccessorySnapshot CreatePreviewSnapshot()
    {
        AccessorySnapshot? current = _tracker.CurrentSnapshot;
        if (current is not null)
        {
            return current;
        }

        return new AccessorySnapshot(
            Model: AccessoryModel.AirPodsPro2UsbC,
            DisplayName: "AirPods Pro 2 (Preview)",
            Left: new BatteryReading(90, false),
            Right: new BatteryReading(80, false),
            Case: new BatteryReading(70, true),
            LeftEar: EarWearState.InEar,
            RightEar: EarWearState.InEar,
            BothInCase: false,
            IsLidOpen: true,
            Rssi: -52,
            PrimarySide: EarSide.Left,
            ColorCode: 0x00,
            LastSeenUtc: DateTimeOffset.UtcNow,
            IsBluetoothConnected: true);
    }

    public void TriggerPreviewPopup()
    {
        PopupRequested?.Invoke(this, CreatePreviewSnapshot());
    }

    private async Task TryAutoBindPairedAppleDeviceAsync(DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            if (_settings.BoundDeviceAddress != 0 || !_settings.AutoBindAppleDevice || _autoBindInFlight)
            {
                return;
            }

            if (_lastAutoBindAttemptUtc is not null && nowUtc - _lastAutoBindAttemptUtc.Value < AutoBindRetryInterval)
            {
                return;
            }

            _lastAutoBindAttemptUtc = nowUtc;
            _autoBindInFlight = true;
        }

        try
        {
            IReadOnlyList<PairedBluetoothDevice> paired = await _bluetoothService
                .GetPairedDevicesAsync(cancellationToken)
                .ConfigureAwait(false);

            List<PairedBluetoothDevice> appleDevices = paired.Where(d => d.IsLikelyAppleAccessory).ToList();
            PairedBluetoothDevice? candidate = appleDevices.FirstOrDefault(d => d.IsConnected)
                ?? (appleDevices.Count == 1 ? appleDevices[0] : null);

            if (candidate is not null)
            {
                await BindDeviceAsync(candidate.Address, candidate.Name, cancellationToken).ConfigureAwait(false);
            }
        }
        catch
        {
            // Ignore transient Bluetooth enumeration errors during auto-bind
        }
        finally
        {
            lock (_sync)
            {
                _autoBindInFlight = false;
            }
        }
    }

    private static AudioDeviceInfo ResolvePreferredMicrophone(
        string preferredMicId,
        IReadOnlyList<AudioDeviceInfo> alternatives)
    {
        if (!string.IsNullOrWhiteSpace(preferredMicId))
        {
            AudioDeviceInfo? match = alternatives.FirstOrDefault(m =>
                string.Equals(m.Id, preferredMicId, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return alternatives[0];
    }

    private void ApplyTrackerConfiguration()
    {
        AppSettings settings = CurrentSettings;
        _tracker.Configure(
            settings.RssiFloor,
            settings.EarDebounceMs,
            AccessoryModel.Unknown,
            settings.BoundDeviceName,
            settings.EarPauseMode);
    }

    private void OnScannerRunningChanged(object? sender, bool running) =>
        ScannerStateChanged?.Invoke(this, running);

    private void OnAudioEndpointsChanged(object? sender, EventArgs e) =>
        EvaluateHfpGuard();

    private void OnBluetoothConnectionChanged(object? sender, BluetoothConnectionChangedEventArgs e)
    {
        if (e.Address != 0 && e.Address == CurrentSettings.BoundDeviceAddress)
        {
            SetBluetoothConnectedState(e.IsConnected);
            EvaluateHfpGuard();
        }
    }

    private void SetBluetoothConnectedState(bool connected)
    {
        bool wasConnected;
        string fallbackOutputId;
        ulong boundAddress;
        lock (_sync)
        {
            wasConnected = _isBluetoothConnected;
            _isBluetoothConnected = connected;
            fallbackOutputId = _settings.FallbackOutputDeviceId;
            boundAddress = _settings.BoundDeviceAddress;
        }

        _tracker.SetBluetoothConnected(connected);
        AccessorySnapshot? snap = _tracker.CurrentSnapshot;
        if (snap is not null)
        {
            SnapshotChanged?.Invoke(this, snap);
        }

        if (wasConnected && !connected)
        {
            lock (_sync)
            {
                _batteryEstimator.Reset();
            }
        }

        if (wasConnected && !connected && !string.IsNullOrWhiteSpace(fallbackOutputId))
        {
            AudioProfileStatus status = _audioEndpointService.GetAudioProfileStatus(boundAddress);
            bool available = status.OutputDevices.Any(d =>
                string.Equals(d.Id, fallbackOutputId, StringComparison.OrdinalIgnoreCase));
            if (available && !string.Equals(status.ActiveOutputDeviceId, fallbackOutputId, StringComparison.OrdinalIgnoreCase))
            {
                _audioEndpointService.SwitchDefaultOutput(fallbackOutputId);
                GetAudioProfileStatus();
            }
        }
    }

    private void OnAdvertisementReceived(object? sender, RawBleAdvertisement adv)
    {
        ParsedProximityPacket? packet = AppleBleParser.TryParse(
            adv.Payload,
            adv.BleAddress,
            adv.Rssi,
            adv.TimestampUtc);

        if (packet is null)
        {
            return;
        }

        StateUpdateResult? result = _tracker.ProcessPacket(packet);
        RecordDiagnostic(packet, result is not null ? "accepted" : "filtered");
        if (result is null)
        {
            return;
        }

        lock (_sync)
        {
            _batteryEstimator.RecordSample(result.Snapshot, packet.TimestampUtc);
        }

        if (result.StateChanged)
        {
            SnapshotChanged?.Invoke(this, result.Snapshot);
        }

        AppSettings settings = CurrentSettings;
        bool busyFullscreen = settings.SuppressPopupInFullscreen &&
                              _userPresenceService?.IsFullscreenOrBusy() == true;

        if (result.LidOpenedTransition == true && settings.PopupOnLidOpen && !busyFullscreen)
        {
            PopupRequested?.Invoke(this, result.Snapshot);
        }
        else if (result.LidOpenedTransition == false)
        {
            PopupDismissRequested?.Invoke(this, EventArgs.Empty);
        }

        if (!busyFullscreen)
        {
            IReadOnlyList<LowBatteryAlert> alerts = _alertMonitor.Evaluate(
                result.Snapshot,
                settings.LowBatteryAlertEnabled,
                settings.LowBatteryThreshold);
            foreach (LowBatteryAlert alert in alerts)
            {
                LowBatteryAlertRaised?.Invoke(this, alert);
            }
        }

        if (result.DebouncedAggregateEarTransition is not null)
        {
            _ = HandleEarTransitionAsync(result.DebouncedAggregateEarTransition.Value);
        }
    }

    private async Task HandleEarTransitionAsync(EarWearState earState)
    {
        if (!CurrentSettings.AutoPauseOnEarRemove)
        {
            return;
        }

        if (earState == EarWearState.OutOfEar || earState == EarWearState.InCase)
        {
            bool playing = await _mediaController.IsPlayingAsync().ConfigureAwait(false);
            if (playing && await _mediaController.PauseAsync().ConfigureAwait(false))
            {
                lock (_sync)
                {
                    _pausedByCoordinator = true;
                }
            }
        }
        else if (earState == EarWearState.InEar)
        {
            bool shouldResume;
            lock (_sync)
            {
                shouldResume = _pausedByCoordinator;
                _pausedByCoordinator = false;
            }

            if (shouldResume)
            {
                await _mediaController.PlayAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task EvaluateAudioAutoConnectAsync(DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        AppSettings settings = CurrentSettings;
        if (!settings.AutoConnectOnAudioPlay || settings.BoundDeviceAddress == 0)
        {
            return;
        }

        lock (_sync)
        {
            if (_isBluetoothConnected)
            {
                _wasExternalAudioPlaying = false;
                _externalSilenceSinceUtc = nowUtc;
                return;
            }
        }

        bool isPlaying = _audioEndpointService.HasExternalAudioPlayback();
        ulong? targetAddressToConnect = null;

        lock (_sync)
        {
            if (_isBluetoothConnected)
            {
                _wasExternalAudioPlaying = isPlaying;
                _externalSilenceSinceUtc = isPlaying ? null : nowUtc;
                return;
            }

            if (!isPlaying)
            {
                if (_wasExternalAudioPlaying || _externalSilenceSinceUtc is null)
                {
                    _externalSilenceSinceUtc = nowUtc;
                }

                if (nowUtc - _externalSilenceSinceUtc.Value >= SilenceResetDuration)
                {
                    _armedForAudioAutoConnect = true;
                }

                _wasExternalAudioPlaying = false;
                return;
            }

            bool risingEdge = !_wasExternalAudioPlaying;
            _wasExternalAudioPlaying = true;
            _externalSilenceSinceUtc = null;

            bool cooldownElapsed = _lastAutoConnectFailureUtc is null ||
                nowUtc - _lastAutoConnectFailureUtc.Value >= AutoConnectFailureCooldown;

            if (risingEdge && _armedForAudioAutoConnect && cooldownElapsed && !_autoConnectInFlight)
            {
                _armedForAudioAutoConnect = false;
                _autoConnectInFlight = true;
                targetAddressToConnect = settings.BoundDeviceAddress;
            }
        }

        if (targetAddressToConnect is null)
        {
            return;
        }

        bool connected = false;
        try
        {
            connected = await _bluetoothService
                .ConnectAudioAsync(targetAddressToConnect.Value, settings.PowerSaverStereoOnly, cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            connected = false;
        }
        finally
        {
            lock (_sync)
            {
                _autoConnectInFlight = false;
                if (connected)
                {
                    _isBluetoothConnected = true;
                }
                else
                {
                    _lastAutoConnectFailureUtc = nowUtc;
                }
            }
        }

        if (connected)
        {
            _tracker.SetBluetoothConnected(true);
            AccessorySnapshot? snap = _tracker.CurrentSnapshot;
            if (snap is not null)
            {
                SnapshotChanged?.Invoke(this, snap);
                bool busyFullscreen = settings.SuppressPopupInFullscreen &&
                                      _userPresenceService?.IsFullscreenOrBusy() == true;
                if (!busyFullscreen)
                {
                    PopupRequested?.Invoke(this, snap);
                }
            }
            EvaluateHfpGuard(nowUtc);
        }
    }

    private async Task EvaluatePowerSaverAsync(DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        AppSettings settings = CurrentSettings;
        ulong boundAddress = settings.BoundDeviceAddress;
        bool connected;
        bool shouldPoll;

        lock (_sync)
        {
            connected = _isBluetoothConnected;
            if (!connected || boundAddress == 0)
            {
                bool hadPhantoms = _currentPhantomSessions.Count > 0;
                _silentSessionSinceUtc.Clear();
                _lastAudibleActivityUtc = null;
                _lastPowerPollUtc = null;
                _lastPhantomNotifyUtc = null;
                _currentPhantomSessions = Array.Empty<PhantomAudioSession>();
                if (hadPhantoms)
                {
                    PhantomSessionsChanged?.Invoke(this, _currentPhantomSessions);
                }
                return;
            }

            shouldPoll = _lastPowerPollUtc is null || nowUtc - _lastPowerPollUtc.Value >= PowerPollInterval;
            if (!shouldPoll)
            {
                return;
            }

            _lastPowerPollUtc = nowUtc;
            _lastAudibleActivityUtc ??= nowUtc;
        }

        IReadOnlyList<AudioSessionSample> allSessions = _audioEndpointService.GetActiveAudioSessions(boundAddress);
        List<AudioSessionSample> airPodsSessions = allSessions.Where(s => s.IsOnAirPodsEndpoint).ToList();
        if (airPodsSessions.Count == 0 && allSessions.Count > 0)
        {
            AudioProfileStatus profile = _audioEndpointService.GetAudioProfileStatus(boundAddress);
            if (profile.IsAirPodsAudioOutputActive)
            {
                airPodsSessions = allSessions.ToList();
            }
        }

        var silentKeys = new HashSet<(uint Pid, string Name)>();
        bool anyAudible = false;

        foreach (AudioSessionSample sample in airPodsSessions)
        {
            var key = (sample.ProcessId, sample.ProcessName);
            if (sample.PeakLevel > AudiblePeakThreshold)
            {
                anyAudible = true;
                silentKeys.Remove(key);
            }
            else
            {
                silentKeys.Add(key);
            }
        }

        IReadOnlyList<PhantomAudioSession> nextPhantoms;
        bool shouldNotifyPhantoms;
        bool shouldIdleDisconnect = false;

        lock (_sync)
        {
            if (anyAudible)
            {
                _lastAudibleActivityUtc = nowUtc;
            }

            foreach (var staleKey in _silentSessionSinceUtc.Keys.Where(k => !silentKeys.Contains(k)).ToList())
            {
                _silentSessionSinceUtc.Remove(staleKey);
            }

            foreach (var key in silentKeys)
            {
                _silentSessionSinceUtc.TryAdd(key, nowUtc);
            }

            var phantomList = new List<PhantomAudioSession>();
            foreach (var kv in _silentSessionSinceUtc)
            {
                TimeSpan silentDuration = nowUtc - kv.Value;
                if (silentDuration >= PhantomSilentThreshold)
                {
                    phantomList.Add(new PhantomAudioSession(kv.Key.Pid, kv.Key.Name, silentDuration));
                }
            }

            phantomList.Sort((a, b) => b.SilentDuration.CompareTo(a.SilentDuration));
            nextPhantoms = phantomList;

            bool setChanged = !PhantomKeySetEquals(_currentPhantomSessions, nextPhantoms);
            bool minuteRefresh = nextPhantoms.Count > 0 &&
                (_lastPhantomNotifyUtc is null || nowUtc - _lastPhantomNotifyUtc.Value >= TimeSpan.FromMinutes(1));
            shouldNotifyPhantoms = setChanged || minuteRefresh;

            if (shouldNotifyPhantoms)
            {
                _currentPhantomSessions = nextPhantoms;
                _lastPhantomNotifyUtc = nowUtc;
            }

            if (settings.IdleDisconnectMinutes > 0 &&
                _lastAudibleActivityUtc is not null &&
                nowUtc - _lastAudibleActivityUtc.Value >= TimeSpan.FromMinutes(settings.IdleDisconnectMinutes))
            {
                shouldIdleDisconnect = true;
                _lastAudibleActivityUtc = nowUtc;
            }
        }

        if (shouldNotifyPhantoms)
        {
            PhantomSessionsChanged?.Invoke(this, nextPhantoms);
        }

        if (shouldIdleDisconnect)
        {
            bool disconnected = false;
            try
            {
                disconnected = await _bluetoothService
                    .DisconnectAudioAsync(boundAddress, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch
            {
                disconnected = false;
            }

            if (disconnected)
            {
                lock (_sync)
                {
                    _silentSessionSinceUtc.Clear();
                    _currentPhantomSessions = Array.Empty<PhantomAudioSession>();
                }
                SetBluetoothConnectedState(false);
                PhantomSessionsChanged?.Invoke(this, Array.Empty<PhantomAudioSession>());

                bool busyFullscreen = settings.SuppressPopupInFullscreen &&
                                      _userPresenceService?.IsFullscreenOrBusy() == true;
                if (!busyFullscreen)
                {
                    IdleDisconnected?.Invoke(this, settings.IdleDisconnectMinutes);
                }
            }
        }
    }

    private static bool PhantomKeySetEquals(
        IReadOnlyList<PhantomAudioSession> a,
        IReadOnlyList<PhantomAudioSession> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (int i = 0; i < a.Count; i++)
        {
            if (a[i].ProcessId != b[i].ProcessId ||
                !string.Equals(a[i].ProcessName, b[i].ProcessName, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private void RecordDiagnostic(ParsedProximityPacket packet, string note)
    {
        var entry = new DiagnosticEntry(
            TimestampUtc: packet.TimestampUtc,
            MaskedAddress: AppleBleParser.MaskAddress(packet.BleAddress),
            Model: packet.Model,
            Rssi: packet.Rssi,
            LeftPercent: packet.LeftBattery.Percentage,
            RightPercent: packet.RightBattery.Percentage,
            CasePercent: packet.CaseBattery.Percentage,
            IsLidOpen: packet.IsLidOpen,
            LeftEar: packet.LeftEar,
            RightEar: packet.RightEar,
            Note: note);

        lock (_sync)
        {
            while (_diagnostics.Count >= MaxDiagnosticEntries)
            {
                _diagnostics.Dequeue();
            }
            _diagnostics.Enqueue(entry);
        }

        DiagnosticRecorded?.Invoke(this, entry);
    }

    public void Dispose()
    {
        Stop();
        _bleScanner.Dispose();
        _bluetoothService.Dispose();
        _audioEndpointService.Dispose();
    }
}
