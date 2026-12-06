using SgaPods.Core.Models;

namespace SgaPods.Core.Abstractions;

public interface IAudioEndpointService : IDisposable
{
    event EventHandler? AudioEndpointsChanged;

    AudioProfileStatus GetAudioProfileStatus(ulong boundBluetoothAddress = 0);
    IReadOnlyList<AudioSessionSample> GetActiveAudioSessions(ulong boundBluetoothAddress = 0);
    bool HasExternalAudioPlayback();
    bool SwitchDefaultMicrophone(string deviceId);
    bool SwitchDefaultOutput(string deviceId);
    bool SetOutputVolume(float scalar);
    bool ToggleOutputMute();
}
