using SgaPods.Core.Abstractions;
using SgaPods.Core.Models;
using SgaPods.Core.Services;
using Xunit;

namespace SgaPods.Core.Tests;

public sealed class SgaPodsCoordinatorTests
{
    private sealed class FakeScanner : IBleScanner
    {
        public event EventHandler<RawBleAdvertisement>? AdvertisementReceived;
        public event EventHandler<bool>? RunningChanged;
        public bool IsRunning { get; private set; }
        public int StartCalls { get; private set; }
        public int StopCalls { get; private set; }

        public void Start()
        {
            StartCalls++;
            IsRunning = true;
            RunningChanged?.Invoke(this, true);
        }

        public void Stop()
        {
            StopCalls++;
            IsRunning = false;
            RunningChanged?.Invoke(this, false);
        }

        public void Emit(ulong addr, short rssi, byte[] payload, DateTimeOffset ts) =>
            AdvertisementReceived?.Invoke(this, new RawBleAdvertisement(addr, rssi, payload, ts));

        public void Dispose() => Stop();
    }

    private sealed class FakeBtService : IBluetoothDeviceService
    {
        public event EventHandler<BluetoothConnectionChangedEventArgs>? ConnectionChanged;
        public int ConnectCalls { get; private set; }
        public bool? LastStereoOnlyArg { get; private set; }
        public int DisconnectHfpOnlyCalls { get; private set; }
        public int FindByAddressCalls { get; private set; }
        public bool NextConnectResult { get; set; } = true;
        public bool Connected { get; set; }
        public List<PairedBluetoothDevice> PairedDevices { get; } = [];

        public Task<IReadOnlyList<PairedBluetoothDevice>> GetPairedDevicesAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<PairedBluetoothDevice>>(PairedDevices.ToList());

        public Task<PairedBluetoothDevice?> FindByAddressAsync(ulong address, CancellationToken ct = default)
        {
            FindByAddressCalls++;
            PairedBluetoothDevice? found = PairedDevices.FirstOrDefault(d => d.Address == address);
            if (found is not null)
            {
                return Task.FromResult<PairedBluetoothDevice?>(found);
            }
            return Task.FromResult<PairedBluetoothDevice?>(new PairedBluetoothDevice(address, "AirPods", 0x2024, 0x004C, Connected));
        }

        public void MonitorAddress(ulong address) { }

        public Task<bool> ConnectAudioAsync(ulong address, bool stereoOnly = false, CancellationToken ct = default)
        {
            ConnectCalls++;
            LastStereoOnlyArg = stereoOnly;
            if (NextConnectResult)
            {
                Connected = true;
                ConnectionChanged?.Invoke(this, new BluetoothConnectionChangedEventArgs(address, true));
            }
            return Task.FromResult(NextConnectResult);
        }

        public Task<bool> DisconnectAudioAsync(ulong address, CancellationToken ct = default)
        {
            Connected = false;
            return Task.FromResult(true);
        }

        public Task<bool> DisconnectHfpOnlyAsync(ulong address, CancellationToken ct = default)
        {
            DisconnectHfpOnlyCalls++;
            return Task.FromResult(true);
        }

        public void Dispose() { }
    }

    private sealed class FakeMediaController : IMediaController
    {
        public bool Playing { get; set; }
        public int PauseCalls { get; private set; }
        public int PlayCalls { get; private set; }

        public Task<bool> IsPlayingAsync() => Task.FromResult(Playing);

        public Task<bool> PauseAsync()
        {
            PauseCalls++;
            Playing = false;
            return Task.FromResult(true);
        }

        public Task<bool> PlayAsync()
        {
            PlayCalls++;
            Playing = true;
            return Task.FromResult(true);
        }
    }

    private sealed class FakeAudioEndpointService : IAudioEndpointService
    {
        public event EventHandler? AudioEndpointsChanged;
        public bool ExternalPlaying { get; set; }
        public AudioProfileStatus NextStatus { get; set; } = AudioProfileStatus.Empty;
        public List<AudioSessionSample> ActiveSessions { get; } = [];
        public List<string> SwitchedMicrophones { get; } = [];
        public List<string> SwitchedOutputs { get; } = [];
        public float LastVolume { get; private set; }
        public int MuteToggleCalls { get; private set; }

        public void RaiseEndpointsChanged() => AudioEndpointsChanged?.Invoke(this, EventArgs.Empty);

        public int ProfileStatusCalls { get; private set; }
        public AudioProfileStatus GetAudioProfileStatus(ulong boundBluetoothAddress = 0)
        {
            ProfileStatusCalls++;
            return NextStatus;
        }
        public IReadOnlyList<AudioSessionSample> GetActiveAudioSessions(ulong boundBluetoothAddress = 0) => ActiveSessions.ToList();
        public bool HasExternalAudioPlayback() => ExternalPlaying;

        public bool SwitchDefaultMicrophone(string deviceId)
        {
            SwitchedMicrophones.Add(deviceId);
            return true;
        }

        public bool SwitchDefaultOutput(string deviceId)
        {
            SwitchedOutputs.Add(deviceId);
            return true;
        }

        public bool SetOutputVolume(float scalar)
        {
            LastVolume = scalar;
            return true;
        }

        public bool ToggleOutputMute()
        {
            MuteToggleCalls++;
            return true;
        }

        public void Dispose() { }
    }

    private sealed class FakeUserPresenceService : IUserPresenceService
    {
        public bool Busy { get; set; }
        public bool IsFullscreenOrBusy() => Busy;
    }

    private sealed class MemorySettingsStore(AppSettings initial) : ISettingsStore
    {
        private AppSettings _current = initial.Clone();
        public AppSettings Load() => _current.Clone();
        public void Save(AppSettings settings) => _current = settings.Clone();
    }

    [Fact]
    public async Task EarRemovalPausesPlayingMediaAndResumesOnlyWhenCoordinatorPaused()
    {
        var t0 = new DateTimeOffset(2026, 12, 5, 14, 0, 0, TimeSpan.Zero);
        var scanner = new FakeScanner();
        var bt = new FakeBtService();
        var media = new FakeMediaController { Playing = true };
        var audio = new FakeAudioEndpointService();
        var settings = new MemorySettingsStore(new AppSettings { AutoPauseOnEarRemove = true, EarDebounceMs = 300 });

        using var coordinator = new SgaPodsCoordinator(scanner, bt, media, audio, settings);
        await coordinator.StartAsync();

        // Baseline: both in ear
        scanner.Emit(0x112233445566UL, -50, AppleBleParserTests.BuildPacket(currInEar: true, anotInEar: true), t0);
        // Remove ears
        scanner.Emit(0x112233445566UL, -50, AppleBleParserTests.BuildPacket(currInEar: false, anotInEar: false), t0.AddSeconds(1));
        await coordinator.TickAsync(t0.AddMilliseconds(1350));

        Assert.Equal(1, media.PauseCalls);
        Assert.Equal(0, media.PlayCalls);

        // Re-insert ears -> resumes because coordinator paused it
        scanner.Emit(0x112233445566UL, -50, AppleBleParserTests.BuildPacket(currInEar: true, anotInEar: true), t0.AddSeconds(2));
        await coordinator.TickAsync(t0.AddMilliseconds(2350));

        Assert.Equal(1, media.PlayCalls);

        // Remove ears when media is NOT playing -> should not pause or later auto-play
        media.Playing = false;
        scanner.Emit(0x112233445566UL, -50, AppleBleParserTests.BuildPacket(currInEar: false, anotInEar: false), t0.AddSeconds(3));
        await coordinator.TickAsync(t0.AddMilliseconds(3350));
        scanner.Emit(0x112233445566UL, -50, AppleBleParserTests.BuildPacket(currInEar: true, anotInEar: true), t0.AddSeconds(4));
        await coordinator.TickAsync(t0.AddMilliseconds(4350));

        Assert.Equal(1, media.PauseCalls);
        Assert.Equal(1, media.PlayCalls);
    }

    [Fact]
    public async Task AudioAutoConnect_TriggersOnPlaybackStartAndRespectsFailureCooldown()
    {
        var t0 = new DateTimeOffset(2026, 12, 5, 14, 0, 0, TimeSpan.Zero);
        var scanner = new FakeScanner();
        var bt = new FakeBtService { NextConnectResult = false, Connected = false };
        var media = new FakeMediaController();
        var audio = new FakeAudioEndpointService { ExternalPlaying = false };
        var settings = new MemorySettingsStore(new AppSettings
        {
            BoundDeviceAddress = 0x112233445566UL,
            AutoConnectOnAudioPlay = true
        });

        using var coordinator = new SgaPodsCoordinator(scanner, bt, media, audio, settings);
        await coordinator.StartAsync();

        // Start playback -> 1 connect attempt (fails)
        audio.ExternalPlaying = true;
        await coordinator.TickAsync(t0);
        Assert.Equal(1, bt.ConnectCalls);

        // Continuous playback does not retry
        await coordinator.TickAsync(t0.AddSeconds(5));
        Assert.Equal(1, bt.ConnectCalls);

        // Stop for 2s and restart BEFORE 30s cooldown -> still blocked
        audio.ExternalPlaying = false;
        await coordinator.TickAsync(t0.AddSeconds(6));
        await coordinator.TickAsync(t0.AddSeconds(8));
        audio.ExternalPlaying = true;
        await coordinator.TickAsync(t0.AddSeconds(9));
        Assert.Equal(1, bt.ConnectCalls);

        // After 30s cooldown + 1.5s silence + new playback edge -> retries
        audio.ExternalPlaying = false;
        await coordinator.TickAsync(t0.AddSeconds(31));
        await coordinator.TickAsync(t0.AddSeconds(33));
        audio.ExternalPlaying = true;
        bt.NextConnectResult = true;
        await coordinator.TickAsync(t0.AddSeconds(34));
        Assert.Equal(2, bt.ConnectCalls);
    }

    [Fact]
    public async Task AutoBind_SelectsConnectedAppleDeviceOnStart_UnlessDisabled()
    {
        var scanner = new FakeScanner();
        var bt = new FakeBtService();
        bt.PairedDevices.Add(new PairedBluetoothDevice(0x6C12701E5B0EUL, "AirPods Pro - Find My", 0x2024, 0x004C, IsConnected: true));
        bt.PairedDevices.Add(new PairedBluetoothDevice(0x112233445566UL, "AirPods 3", 0x2013, 0x004C, IsConnected: false));
        var media = new FakeMediaController();
        var audio = new FakeAudioEndpointService();

        var autoEnabledStore = new MemorySettingsStore(new AppSettings { AutoBindAppleDevice = true });
        using (var coord1 = new SgaPodsCoordinator(scanner, bt, media, audio, autoEnabledStore))
        {
            await coord1.StartAsync();
            Assert.Equal(0x6C12701E5B0EUL, coord1.CurrentSettings.BoundDeviceAddress);
            Assert.Equal("AirPods Pro - Find My", coord1.CurrentSettings.BoundDeviceName);
        }

        var autoDisabledStore = new MemorySettingsStore(new AppSettings { AutoBindAppleDevice = false });
        using (var coord2 = new SgaPodsCoordinator(scanner, bt, media, audio, autoDisabledStore))
        {
            await coord2.StartAsync();
            Assert.Equal(0UL, coord2.CurrentSettings.BoundDeviceAddress);
        }
    }

    [Fact]
    public async Task HfpAutoGuard_SwitchesToPreferredPcMicAndRespectsCooldown()
    {
        var t0 = new DateTimeOffset(2026, 12, 5, 14, 0, 0, TimeSpan.Zero);
        var scanner = new FakeScanner();
        var bt = new FakeBtService { Connected = true };
        var media = new FakeMediaController();
        var altMics = new[]
        {
            new AudioDeviceInfo("mic-1", "Built-in Mic", IsBluetooth: false, IsDefault: false),
            new AudioDeviceInfo("mic-2", "BKD-11 Pro Audio Device", IsBluetooth: false, IsDefault: false)
        };
        var audio = new FakeAudioEndpointService
        {
            NextStatus = new AudioProfileStatus(
                IsAirPodsAudioOutputActive: true,
                IsHandsFreeMicActive: true,
                IsHandsFreeRenderActive: false,
                IsBoundDeviceAudioActive: true,
                ActiveOutputDeviceId: "a2dp-1",
                ActiveOutputDeviceName: "Kulaklıklar (AirPods Pro)",
                ActiveInputDeviceId: "hfp-mic",
                ActiveInputDeviceName: "Kulaklık (AirPods Pro)",
                PreferredA2dpOutputId: "a2dp-1",
                OutputVolumeScalar: 0.5f,
                IsOutputMuted: false,
                OutputDevices: Array.Empty<AudioDeviceInfo>(),
                AlternativeMicrophones: altMics)
        };
        var settings = new MemorySettingsStore(new AppSettings
        {
            BoundDeviceAddress = 0x6C12701E5B0EUL,
            AutoPreventHfp = true,
            PreferredMicrophoneId = "mic-2"
        });

        using var coordinator = new SgaPodsCoordinator(scanner, bt, media, audio, settings);
        string? fixedName = null;
        coordinator.HfpAutoCorrected += (_, name) => fixedName = name;

        await coordinator.StartAsync();
        coordinator.EvaluateHfpGuard(t0);

        Assert.Single(audio.SwitchedMicrophones);
        Assert.Equal("mic-2", audio.SwitchedMicrophones[0]);
        Assert.Equal("BKD-11 Pro Audio Device", fixedName);

        // Within 2s cooldown -> should NOT trigger again
        coordinator.EvaluateHfpGuard(t0.AddSeconds(1));
        Assert.Single(audio.SwitchedMicrophones);

        // Empty alternative mics -> must not crash or switch
        audio.NextStatus = audio.NextStatus with { AlternativeMicrophones = Array.Empty<AudioDeviceInfo>() };
        coordinator.EvaluateHfpGuard(t0.AddSeconds(5));
        Assert.Single(audio.SwitchedMicrophones);
    }

    [Fact]
    public void AudioBannerState_DoesNotShowStereoWhenDisconnected_AndCoversAllStates()
    {
        var disconnected = AudioProfileStatus.Empty;
        Assert.Equal(AudioBannerState.Disconnected, disconnected.ResolveBannerState(isBluetoothConnected: false, boundDeviceAddress: 0));
        Assert.Equal(AudioBannerState.Disconnected, disconnected.ResolveBannerState(isBluetoothConnected: true, boundDeviceAddress: 0x1122UL));

        var elsewhere = disconnected with
        {
            IsBoundDeviceAudioActive = true,
            IsAirPodsAudioOutputActive = false,
            PreferredA2dpOutputId = "a2dp-1"
        };
        Assert.Equal(AudioBannerState.ConnectedOutputElsewhere, elsewhere.ResolveBannerState(isBluetoothConnected: true, boundDeviceAddress: 0x1122UL));

        var stereo = elsewhere with { IsAirPodsAudioOutputActive = true };
        Assert.Equal(AudioBannerState.StereoActive, stereo.ResolveBannerState(isBluetoothConnected: true, boundDeviceAddress: 0x1122UL));

        var hfp = stereo with { IsHandsFreeMicActive = true };
        Assert.Equal(AudioBannerState.HfpWarning, hfp.ResolveBannerState(isBluetoothConnected: true, boundDeviceAddress: 0x1122UL));
    }

    [Fact]
    public async Task HandleSystemResume_RestartsScannerAndRefreshesState()
    {
        var scanner = new FakeScanner();
        var bt = new FakeBtService { Connected = true };
        var media = new FakeMediaController();
        var audio = new FakeAudioEndpointService();
        var settings = new MemorySettingsStore(new AppSettings
        {
            BoundDeviceAddress = 0x6C12701E5B0EUL,
            BoundDeviceName = "AirPods Pro"
        });

        using var coordinator = new SgaPodsCoordinator(scanner, bt, media, audio, settings);
        await coordinator.StartAsync();
        int initialFindCalls = bt.FindByAddressCalls;

        await coordinator.HandleSystemResumeAsync();

        Assert.True(scanner.StopCalls >= 1);
        Assert.Equal(2, scanner.StartCalls);
        Assert.True(scanner.IsRunning);
        Assert.True(bt.FindByAddressCalls > initialFindCalls);
    }

    [Fact]
    public async Task DiagnosticsRingBuffer_CapsAtFiftyAndMasksAddresses()
    {
        var t0 = new DateTimeOffset(2026, 12, 5, 14, 0, 0, TimeSpan.Zero);
        var scanner = new FakeScanner();
        var bt = new FakeBtService();
        var media = new FakeMediaController();
        var audio = new FakeAudioEndpointService();
        var settings = new MemorySettingsStore(new AppSettings());

        using var coordinator = new SgaPodsCoordinator(scanner, bt, media, audio, settings);
        await coordinator.StartAsync();

        byte[] payload = AppleBleParserTests.BuildPacket();
        for (int i = 0; i < 65; i++)
        {
            scanner.Emit(0xAABBCCDDEE11UL, -50, payload, t0.AddMilliseconds(i * 100));
        }

        IReadOnlyList<DiagnosticEntry> entries = coordinator.GetDiagnostics();
        Assert.Equal(SgaPodsCoordinator.MaxDiagnosticEntries, entries.Count);
        Assert.All(entries, e => Assert.Equal("XX:XX:XX:XX:XX:11", e.MaskedAddress));
    }

    [Fact]
    public async Task FullscreenDnd_SuppressesAutoLidPopupAndLowBatteryAlerts_WhenBusy()
    {
        var t0 = new DateTimeOffset(2026, 12, 5, 14, 0, 0, TimeSpan.Zero);
        var scanner = new FakeScanner();
        var bt = new FakeBtService();
        var media = new FakeMediaController();
        var audio = new FakeAudioEndpointService();
        var presence = new FakeUserPresenceService { Busy = true };
        var settings = new MemorySettingsStore(new AppSettings
        {
            PopupOnLidOpen = true,
            SuppressPopupInFullscreen = true,
            LowBatteryAlertEnabled = true,
            LowBatteryThreshold = 20
        });

        using var coordinator = new SgaPodsCoordinator(scanner, bt, media, audio, settings, presence);
        int popupCount = 0;
        int alertCount = 0;
        coordinator.PopupRequested += (_, _) => popupCount++;
        coordinator.LowBatteryAlertRaised += (_, _) => alertCount++;

        await coordinator.StartAsync();

        // Lid closed baseline
        scanner.Emit(0x112233445566UL, -50,
            AppleBleParserTests.BuildPacket(bothInCase: true, currCharging: true, anotCharging: true, lidOpen: false, currBattery: 1, anotBattery: 1),
            t0);
        // Lid opened with low battery while fullscreen busy -> suppressed
        scanner.Emit(0x112233445566UL, -50,
            AppleBleParserTests.BuildPacket(bothInCase: true, currCharging: true, anotCharging: true, lidOpen: true, currBattery: 1, anotBattery: 1),
            t0.AddSeconds(1));

        Assert.Equal(0, popupCount);
        Assert.Equal(0, alertCount);

        // Explicit user preview must still show
        coordinator.TriggerPreviewPopup();
        Assert.Equal(1, popupCount);
    }

    [Fact]
    public async Task Disconnect_SwitchesToFallbackOutputDeviceWhenConfigured()
    {
        var scanner = new FakeScanner();
        var bt = new FakeBtService { Connected = true };
        var media = new FakeMediaController();
        var audio = new FakeAudioEndpointService
        {
            NextStatus = new AudioProfileStatus(
                IsAirPodsAudioOutputActive: true,
                IsHandsFreeMicActive: false,
                IsHandsFreeRenderActive: false,
                IsBoundDeviceAudioActive: true,
                ActiveOutputDeviceId: "a2dp-1",
                ActiveOutputDeviceName: "AirPods Pro",
                ActiveInputDeviceId: "mic-1",
                ActiveInputDeviceName: "PC Mic",
                PreferredA2dpOutputId: "a2dp-1",
                OutputVolumeScalar: 0.7f,
                IsOutputMuted: false,
                OutputDevices: new[]
                {
                    new AudioDeviceInfo("a2dp-1", "AirPods Pro", IsBluetooth: true, IsDefault: true, IsA2dpStereo: true),
                    new AudioDeviceInfo("spk-pc", "Desktop Speakers", IsBluetooth: false, IsDefault: false)
                },
                AlternativeMicrophones: Array.Empty<AudioDeviceInfo>())
        };
        var settings = new MemorySettingsStore(new AppSettings
        {
            BoundDeviceAddress = 0x6C12701E5B0EUL,
            BoundDeviceName = "AirPods Pro",
            FallbackOutputDeviceId = "spk-pc"
        });

        using var coordinator = new SgaPodsCoordinator(scanner, bt, media, audio, settings);
        await coordinator.StartAsync();

        await coordinator.ToggleConnectionAsync();

        Assert.Contains("spk-pc", audio.SwitchedOutputs);
    }

    [Fact]
    public async Task PowerSaver_DetectsPhantomSilentSessionAfterThreshold_AndClearsOnAudiblePeak()
    {
        var t0 = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
        var scanner = new FakeScanner();
        var bt = new FakeBtService { Connected = true };
        var media = new FakeMediaController();
        var audio = new FakeAudioEndpointService();
        audio.ActiveSessions.Add(new AudioSessionSample(404, "chrome", IsOnAirPodsEndpoint: true, PeakLevel: 0f));

        var settings = new MemorySettingsStore(new AppSettings
        {
            BoundDeviceAddress = 0x6C12701E5B0EUL,
            IdleDisconnectMinutes = 0
        });

        using var coordinator = new SgaPodsCoordinator(scanner, bt, media, audio, settings);
        await coordinator.StartAsync();

        await coordinator.TickAsync(t0);
        Assert.Empty(coordinator.CurrentPhantomSessions);

        // 20s silent -> exceeds 15s threshold -> reported as phantom wake-lock
        await coordinator.TickAsync(t0.AddSeconds(20));
        Assert.Single(coordinator.CurrentPhantomSessions);
        Assert.Equal("chrome", coordinator.CurrentPhantomSessions[0].ProcessName);

        // Real audio starts playing -> clears phantom status
        audio.ActiveSessions[0] = new AudioSessionSample(404, "chrome", IsOnAirPodsEndpoint: true, PeakLevel: 0.25f);
        await coordinator.TickAsync(t0.AddSeconds(25));
        Assert.Empty(coordinator.CurrentPhantomSessions);
    }

    [Fact]
    public async Task PowerSaver_IdleAutoDisconnect_DisconnectsAfterConfiguredMinutesAndTriggersFallback()
    {
        var t0 = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
        var scanner = new FakeScanner();
        var bt = new FakeBtService { Connected = true };
        var media = new FakeMediaController();
        var audio = new FakeAudioEndpointService
        {
            NextStatus = new AudioProfileStatus(
                IsAirPodsAudioOutputActive: true,
                IsHandsFreeMicActive: false,
                IsHandsFreeRenderActive: false,
                IsBoundDeviceAudioActive: true,
                ActiveOutputDeviceId: "a2dp-1",
                ActiveOutputDeviceName: "AirPods Pro",
                ActiveInputDeviceId: "mic-1",
                ActiveInputDeviceName: "PC Mic",
                PreferredA2dpOutputId: "a2dp-1",
                OutputVolumeScalar: 0.5f,
                IsOutputMuted: false,
                OutputDevices: new[]
                {
                    new AudioDeviceInfo("a2dp-1", "AirPods Pro", IsBluetooth: true, IsDefault: true, IsA2dpStereo: true),
                    new AudioDeviceInfo("spk-pc", "Desktop Speakers", IsBluetooth: false, IsDefault: false)
                },
                AlternativeMicrophones: Array.Empty<AudioDeviceInfo>())
        };
        var settings = new MemorySettingsStore(new AppSettings
        {
            BoundDeviceAddress = 0x6C12701E5B0EUL,
            IdleDisconnectMinutes = 10,
            FallbackOutputDeviceId = "spk-pc"
        });

        using var coordinator = new SgaPodsCoordinator(scanner, bt, media, audio, settings);
        int? idleNoticeMinutes = null;
        coordinator.IdleDisconnected += (_, mins) => idleNoticeMinutes = mins;

        await coordinator.StartAsync();

        await coordinator.TickAsync(t0);
        Assert.True(bt.Connected);

        await coordinator.TickAsync(t0.AddMinutes(9));
        Assert.True(bt.Connected);

        await coordinator.TickAsync(t0.AddMinutes(11));
        Assert.False(bt.Connected);
        Assert.Equal(10, idleNoticeMinutes);
        Assert.Contains("spk-pc", audio.SwitchedOutputs);
    }

    [Fact]
    public async Task PowerSaver_StereoOnly_PassesFlagOnConnectAndDisconnectsHfpWhenToggledOn()
    {
        var scanner = new FakeScanner();
        var bt = new FakeBtService { Connected = false };
        var media = new FakeMediaController();
        var audio = new FakeAudioEndpointService();
        var settings = new MemorySettingsStore(new AppSettings
        {
            BoundDeviceAddress = 0x6C12701E5B0EUL,
            PowerSaverStereoOnly = false
        });

        using var coordinator = new SgaPodsCoordinator(scanner, bt, media, audio, settings);
        await coordinator.StartAsync();

        // Connect with StereoOnly = false
        await coordinator.ToggleConnectionAsync();
        Assert.False(bt.LastStereoOnlyArg);
        Assert.Equal(0, bt.DisconnectHfpOnlyCalls);

        // Enable PowerSaverStereoOnly while connected -> immediately drops HFP only
        AppSettings next = coordinator.CurrentSettings;
        next.PowerSaverStereoOnly = true;
        coordinator.UpdateSettings(next);
        Assert.Equal(1, bt.DisconnectHfpOnlyCalls);

        // Reconnect while PowerSaverStereoOnly = true -> passes stereoOnly: true
        await coordinator.ToggleConnectionAsync();
        await coordinator.ToggleConnectionAsync();
        Assert.True(bt.LastStereoOnlyArg);
    }

    [Fact]
    public async Task LastAudioProfileStatus_CachesLatestStatusWithoutExtraComScans()
    {
        var scanner = new FakeScanner();
        var bt = new FakeBtService();
        var media = new FakeMediaController();
        var audio = new FakeAudioEndpointService
        {
            NextStatus = AudioProfileStatus.Empty with { ActiveOutputDeviceName = "AirPods Pro" }
        };
        var settings = new MemorySettingsStore(new AppSettings());

        using var coordinator = new SgaPodsCoordinator(scanner, bt, media, audio, settings);
        await coordinator.StartAsync();

        int callsAfterStart = audio.ProfileStatusCalls;
        Assert.Equal("AirPods Pro", coordinator.LastAudioProfileStatus.ActiveOutputDeviceName);
        Assert.Equal(callsAfterStart, audio.ProfileStatusCalls);
    }

    [Theory]
    [InlineData("1.0.0", "v1.1.0", true)]
    [InlineData("1.0.0", "v1.0.1-beta.1", true)]
    [InlineData("1.0.0-beta.1", "v1.0.0", true)]
    [InlineData("1.0.0", "v1.0.0", false)]
    [InlineData("1.0.0", "v0.9.5", false)]
    [InlineData("1.0.0", "", false)]
    public void ReleaseVersionComparer_DetectsNewerVersionsCorrectly(string current, string latest, bool expected)
    {
        Assert.Equal(expected, ReleaseVersionComparer.IsNewerVersion(current, latest));
    }
}
