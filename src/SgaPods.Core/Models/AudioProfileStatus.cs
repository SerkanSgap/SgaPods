namespace SgaPods.Core.Models;

public enum AudioBannerState
{
    Disconnected = 0,
    ConnectedOutputElsewhere = 1,
    StereoActive = 2,
    HfpWarning = 3
}

public sealed record AudioSessionSample(
    uint ProcessId,
    string ProcessName,
    bool IsOnAirPodsEndpoint,
    float PeakLevel);

public sealed record PhantomAudioSession(
    uint ProcessId,
    string ProcessName,
    TimeSpan SilentDuration);

public sealed record AudioDeviceInfo(
    string Id,
    string Name,
    bool IsBluetooth,
    bool IsDefault,
    bool IsHandsFree = false,
    bool IsA2dpStereo = false)
{
    public override string ToString() => Name;
}

public sealed record AudioProfileStatus(
    bool IsAirPodsAudioOutputActive,
    bool IsHandsFreeMicActive,
    bool IsHandsFreeRenderActive,
    bool IsBoundDeviceAudioActive,
    string ActiveOutputDeviceId,
    string ActiveOutputDeviceName,
    string ActiveInputDeviceId,
    string ActiveInputDeviceName,
    string? PreferredA2dpOutputId,
    float OutputVolumeScalar,
    bool IsOutputMuted,
    IReadOnlyList<AudioDeviceInfo> OutputDevices,
    IReadOnlyList<AudioDeviceInfo> AlternativeMicrophones)
{
    public static AudioProfileStatus Empty { get; } = new(
        IsAirPodsAudioOutputActive: false,
        IsHandsFreeMicActive: false,
        IsHandsFreeRenderActive: false,
        IsBoundDeviceAudioActive: false,
        ActiveOutputDeviceId: string.Empty,
        ActiveOutputDeviceName: string.Empty,
        ActiveInputDeviceId: string.Empty,
        ActiveInputDeviceName: string.Empty,
        PreferredA2dpOutputId: null,
        OutputVolumeScalar: 0f,
        IsOutputMuted: false,
        OutputDevices: Array.Empty<AudioDeviceInfo>(),
        AlternativeMicrophones: Array.Empty<AudioDeviceInfo>());

    public AudioBannerState ResolveBannerState(bool isBluetoothConnected, ulong boundDeviceAddress)
    {
        bool connected = isBluetoothConnected || IsBoundDeviceAudioActive || IsAirPodsAudioOutputActive;

        if (connected && (IsHandsFreeMicActive || IsHandsFreeRenderActive))
        {
            return AudioBannerState.HfpWarning;
        }

        if (connected && IsAirPodsAudioOutputActive)
        {
            return AudioBannerState.StereoActive;
        }

        if (connected && !IsAirPodsAudioOutputActive && !string.IsNullOrEmpty(PreferredA2dpOutputId))
        {
            return AudioBannerState.ConnectedOutputElsewhere;
        }

        return AudioBannerState.Disconnected;
    }
}
