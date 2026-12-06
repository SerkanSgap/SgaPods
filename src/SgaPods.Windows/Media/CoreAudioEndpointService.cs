using System.Diagnostics;
using System.Runtime.InteropServices;
using SgaPods.Core.Abstractions;
using SgaPods.Core.Models;
using SgaPods.Windows.Interop;

namespace SgaPods.Windows.Media;

public sealed class CoreAudioEndpointService : IAudioEndpointService
{
    private static readonly string[] HandsFreeNameMarkers =
    [
        "Hands-Free",
        "AG Audio",
        "Headset Microphone"
    ];

    private static readonly string[] A2dpFilterMarkers = ["0000110A", "0000110B", "0000110C"];
    private static readonly string[] HfpFilterMarkers = ["0000111E", "BTHHFENUM"];

    private sealed record EndpointMeta(
        string Id,
        string Name,
        string ContainerId,
        string FilterId,
        bool IsBluetooth,
        bool IsHandsFree,
        bool IsA2dpStereo);

    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    private sealed class NotificationClient(Action onChanged) : IMMNotificationClient
    {
        public int OnDeviceStateChanged(string deviceId, uint newState)
        {
            onChanged();
            return 0;
        }

        public int OnDeviceAdded(string pwstrDeviceId)
        {
            onChanged();
            return 0;
        }

        public int OnDeviceRemoved(string deviceId)
        {
            onChanged();
            return 0;
        }

        public int OnDefaultDeviceChanged(EDataFlow flow, ERole role, string? defaultDeviceId)
        {
            onChanged();
            return 0;
        }

        public int OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) => 0;
    }

    private readonly object _sync = new();
    private IMMDeviceEnumerator? _notificationEnumerator;
    private NotificationClient? _notificationClient;
    private Timer? _notifyDebounceTimer;
    private bool _disposed;

    public CoreAudioEndpointService()
    {
        try
        {
            _notificationEnumerator = CreateEnumerator();
            if (_notificationEnumerator is not null)
            {
                _notificationClient = new NotificationClient(ScheduleEndpointsChanged);
                int hr = _notificationEnumerator.RegisterEndpointNotificationCallback(_notificationClient);
                if (hr != 0)
                {
                    _notificationClient = null;
                }
            }
        }
        catch
        {
            _notificationClient = null;
        }
    }

    public event EventHandler? AudioEndpointsChanged;

    private void ScheduleEndpointsChanged()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }
            _notifyDebounceTimer ??= new Timer(_ =>
            {
                if (!_disposed)
                {
                    AudioEndpointsChanged?.Invoke(this, EventArgs.Empty);
                }
            }, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _notifyDebounceTimer.Change(TimeSpan.FromMilliseconds(150), Timeout.InfiniteTimeSpan);
        }
    }

    public AudioProfileStatus GetAudioProfileStatus(ulong boundBluetoothAddress = 0)
    {
        IMMDeviceEnumerator? enumerator = CreateEnumerator();
        if (enumerator is null)
        {
            return AudioProfileStatus.Empty;
        }

        try
        {
            string defaultOutputId = string.Empty;
            string defaultOutputName = string.Empty;
            EndpointMeta? defaultOutputMeta = null;
            float volumeScalar = 0f;
            bool isMuted = false;

            IMMDevice? outDev = null;
            try
            {
                if (enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Multimedia, out outDev) == 0 &&
                    outDev is not null)
                {
                    defaultOutputMeta = InspectEndpoint(outDev);
                    defaultOutputId = defaultOutputMeta.Id;
                    defaultOutputName = defaultOutputMeta.Name;
                    ReadEndpointVolume(outDev, out volumeScalar, out isMuted);
                }
            }
            finally
            {
                SafeRelease(outDev);
            }

            EndpointMeta? commOutputMeta = ReadDefaultEndpointMeta(enumerator, EDataFlow.Render, ERole.Communications);
            EndpointMeta? defaultCommInputMeta = ReadDefaultEndpointMeta(enumerator, EDataFlow.Capture, ERole.Communications);
            EndpointMeta? defaultMultiInputMeta = ReadDefaultEndpointMeta(enumerator, EDataFlow.Capture, ERole.Multimedia);

            string defaultCommInputId = defaultCommInputMeta?.Id ?? string.Empty;
            string defaultCommInputName = defaultCommInputMeta?.Name ?? string.Empty;
            string defaultMultiInputId = defaultMultiInputMeta?.Id ?? string.Empty;
            string defaultMultiInputName = defaultMultiInputMeta?.Name ?? string.Empty;

            string activeInputId = !string.IsNullOrEmpty(defaultCommInputId) ? defaultCommInputId : defaultMultiInputId;
            string activeInputName = !string.IsNullOrEmpty(defaultCommInputName) ? defaultCommInputName : defaultMultiInputName;

            var renderMetas = EnumerateEndpointMetas(enumerator, EDataFlow.Render);
            var captureMetas = EnumerateEndpointMetas(enumerator, EDataFlow.Capture);

            (string addressToken, HashSet<string> boundContainerIds) =
                BuildBoundContainers(renderMetas.Concat(captureMetas), boundBluetoothAddress);

            bool IsBound(EndpointMeta? meta) =>
                BelongsToBoundDevice(meta, addressToken, boundContainerIds);

            EndpointMeta? preferredA2dpMeta = renderMetas.FirstOrDefault(m => m.IsA2dpStereo && IsBound(m));
            if (preferredA2dpMeta is null && string.IsNullOrEmpty(addressToken))
            {
                preferredA2dpMeta = renderMetas.FirstOrDefault(m =>
                    m.IsA2dpStereo &&
                    (m.Name.Contains("AirPods", StringComparison.OrdinalIgnoreCase) ||
                     m.Name.Contains("Beats", StringComparison.OrdinalIgnoreCase)));
            }

            bool isAirPodsOut = IsBound(defaultOutputMeta) ||
                                (string.IsNullOrEmpty(addressToken) &&
                                 defaultOutputMeta is not null &&
                                 (defaultOutputName.Contains("AirPods", StringComparison.OrdinalIgnoreCase) ||
                                  defaultOutputName.Contains("Beats", StringComparison.OrdinalIgnoreCase)));

            bool isBoundAudioActive = renderMetas.Any(IsBound);

            bool hasActiveHfpCaptureSession = HasActiveHfpCaptureSession(enumerator, captureMetas);
            bool isHfpMic = (defaultCommInputMeta?.IsHandsFree == true) ||
                            (defaultMultiInputMeta?.IsHandsFree == true) ||
                            hasActiveHfpCaptureSession;

            if (!string.IsNullOrEmpty(defaultMultiInputId) &&
                defaultMultiInputMeta?.IsHandsFree == true &&
                (defaultCommInputMeta is null || !defaultCommInputMeta.IsHandsFree))
            {
                activeInputId = defaultMultiInputId;
                activeInputName = defaultMultiInputName;
            }

            bool isHfpRender = (defaultOutputMeta?.IsHandsFree == true) ||
                               (commOutputMeta?.IsHandsFree == true && IsBound(commOutputMeta));

            var outputDevices = renderMetas
                .Select(m => new AudioDeviceInfo(
                    Id: m.Id,
                    Name: m.Name,
                    IsBluetooth: m.IsBluetooth,
                    IsDefault: string.Equals(m.Id, defaultOutputId, StringComparison.OrdinalIgnoreCase),
                    IsHandsFree: m.IsHandsFree,
                    IsA2dpStereo: m.IsA2dpStereo))
                .ToList();

            var alternativeMics = captureMetas
                .Where(m => !m.IsBluetooth && !m.IsHandsFree)
                .Select(m => new AudioDeviceInfo(
                    Id: m.Id,
                    Name: m.Name,
                    IsBluetooth: false,
                    IsDefault: string.Equals(m.Id, activeInputId, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            return new AudioProfileStatus(
                IsAirPodsAudioOutputActive: isAirPodsOut,
                IsHandsFreeMicActive: isHfpMic,
                IsHandsFreeRenderActive: isHfpRender,
                IsBoundDeviceAudioActive: isBoundAudioActive,
                ActiveOutputDeviceId: defaultOutputId,
                ActiveOutputDeviceName: defaultOutputName,
                ActiveInputDeviceId: activeInputId,
                ActiveInputDeviceName: activeInputName,
                PreferredA2dpOutputId: preferredA2dpMeta?.Id,
                OutputVolumeScalar: volumeScalar,
                IsOutputMuted: isMuted,
                OutputDevices: outputDevices,
                AlternativeMicrophones: alternativeMics);
        }
        catch
        {
            return AudioProfileStatus.Empty;
        }
        finally
        {
            SafeRelease(enumerator);
        }
    }

    public IReadOnlyList<AudioSessionSample> GetActiveAudioSessions(ulong boundBluetoothAddress = 0)
    {
        var results = new List<AudioSessionSample>();
        IMMDeviceEnumerator? enumerator = CreateEnumerator();
        if (enumerator is null)
        {
            return results;
        }

        try
        {
            var renderMetas = EnumerateEndpointMetas(enumerator, EDataFlow.Render);
            (string addressToken, HashSet<string> boundContainerIds) =
                BuildBoundContainers(renderMetas, boundBluetoothAddress);

            uint currentPid = (uint)Environment.ProcessId;
            foreach (EndpointMeta meta in renderMetas)
            {
                bool onAirPods = BelongsToBoundDevice(meta, addressToken, boundContainerIds);
                IMMDevice? device = null;
                object? mgrObj = null;
                IAudioSessionEnumerator? sessions = null;

                try
                {
                    if (enumerator.GetDevice(meta.Id, out device) != 0 || device is null)
                    {
                        continue;
                    }

                    Guid sessionMgrIid = CoreAudioGuids.IAudioSessionManager2Iid;
                    if (device.Activate(ref sessionMgrIid, DeviceStateMask.ClsCtxAll, IntPtr.Zero, out mgrObj) != 0 ||
                        mgrObj is not IAudioSessionManager2 manager)
                    {
                        continue;
                    }

                    if (manager.GetSessionEnumerator(out sessions) != 0 ||
                        sessions is null ||
                        sessions.GetCount(out int sessionCount) != 0)
                    {
                        continue;
                    }

                    for (int s = 0; s < sessionCount; s++)
                    {
                        IAudioSessionControl? ctrl = null;
                        try
                        {
                            if (sessions.GetSession(s, out ctrl) != 0 || ctrl is null)
                            {
                                continue;
                            }

                            if (ctrl.GetState(out AudioSessionState state) != 0 ||
                                state != AudioSessionState.Active)
                            {
                                continue;
                            }

                            uint pid = 0;
                            if (ctrl is IAudioSessionControl2 ctrl2 && ctrl2.GetProcessId(out pid) == 0 && pid == currentPid)
                            {
                                continue;
                            }

                            float peak = 0f;
                            try
                            {
                                if (ctrl is IAudioMeterInformation meter && meter.GetPeakValue(out float measured) == 0)
                                {
                                    peak = Math.Clamp(measured, 0f, 1f);
                                }
                            }
                            catch
                            {
                                peak = 0f;
                            }

                            results.Add(new AudioSessionSample(
                                ProcessId: pid,
                                ProcessName: ResolveProcessName(pid),
                                IsOnAirPodsEndpoint: onAirPods,
                                PeakLevel: peak));
                        }
                        finally
                        {
                            SafeRelease(ctrl);
                        }
                    }
                }
                finally
                {
                    SafeRelease(sessions);
                    SafeRelease(mgrObj);
                    SafeRelease(device);
                }
            }

            return results;
        }
        catch
        {
            return results;
        }
        finally
        {
            SafeRelease(enumerator);
        }
    }

    public bool HasExternalAudioPlayback()
    {
        IMMDeviceEnumerator? enumerator = CreateEnumerator();
        if (enumerator is null)
        {
            return false;
        }

        IMMDeviceCollection? collection = null;
        try
        {
            if (enumerator.EnumAudioEndpoints(EDataFlow.Render, DeviceStateMask.Active, out collection) != 0 ||
                collection is null ||
                collection.GetCount(out uint deviceCount) != 0)
            {
                return false;
            }

            uint currentPid = (uint)Environment.ProcessId;
            for (uint i = 0; i < deviceCount; i++)
            {
                IMMDevice? device = null;
                object? mgrObj = null;
                IAudioSessionEnumerator? sessions = null;

                try
                {
                    if (collection.Item(i, out device) != 0 || device is null)
                    {
                        continue;
                    }

                    Guid sessionMgrIid = CoreAudioGuids.IAudioSessionManager2Iid;
                    if (device.Activate(ref sessionMgrIid, DeviceStateMask.ClsCtxAll, IntPtr.Zero, out mgrObj) != 0 ||
                        mgrObj is not IAudioSessionManager2 manager)
                    {
                        continue;
                    }

                    if (manager.GetSessionEnumerator(out sessions) != 0 ||
                        sessions is null ||
                        sessions.GetCount(out int sessionCount) != 0)
                    {
                        continue;
                    }

                    for (int s = 0; s < sessionCount; s++)
                    {
                        IAudioSessionControl? ctrl = null;
                        try
                        {
                            if (sessions.GetSession(s, out ctrl) != 0 || ctrl is null)
                            {
                                continue;
                            }

                            if (ctrl.GetState(out AudioSessionState state) != 0 ||
                                state != AudioSessionState.Active)
                            {
                                continue;
                            }

                            if (ctrl is IAudioSessionControl2 ctrl2 &&
                                ctrl2.GetProcessId(out uint pid) == 0 &&
                                pid == currentPid)
                            {
                                continue;
                            }

                            return true;
                        }
                        finally
                        {
                            SafeRelease(ctrl);
                        }
                    }
                }
                finally
                {
                    SafeRelease(sessions);
                    SafeRelease(mgrObj);
                    SafeRelease(device);
                }
            }

            return false;
        }
        catch
        {
            return false;
        }
        finally
        {
            SafeRelease(collection);
            SafeRelease(enumerator);
        }
    }

    public bool SwitchDefaultMicrophone(string deviceId) => SetDefaultEndpointAllRoles(deviceId);

    public bool SwitchDefaultOutput(string deviceId) => SetDefaultEndpointAllRoles(deviceId);

    public bool SetOutputVolume(float scalar)
    {
        float clamped = Math.Clamp(scalar, 0f, 1f);
        IMMDeviceEnumerator? enumerator = CreateEnumerator();
        if (enumerator is null)
        {
            return false;
        }

        IMMDevice? device = null;
        object? volObj = null;
        try
        {
            if (enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Multimedia, out device) != 0 ||
                device is null)
            {
                return false;
            }

            Guid volIid = CoreAudioGuids.IAudioEndpointVolumeIid;
            if (device.Activate(ref volIid, DeviceStateMask.ClsCtxAll, IntPtr.Zero, out volObj) != 0 ||
                volObj is not IAudioEndpointVolume volume)
            {
                return false;
            }

            return volume.SetMasterVolumeLevelScalar(clamped, IntPtr.Zero) >= 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            SafeRelease(volObj);
            SafeRelease(device);
            SafeRelease(enumerator);
        }
    }

    public bool ToggleOutputMute()
    {
        IMMDeviceEnumerator? enumerator = CreateEnumerator();
        if (enumerator is null)
        {
            return false;
        }

        IMMDevice? device = null;
        object? volObj = null;
        try
        {
            if (enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Multimedia, out device) != 0 ||
                device is null)
            {
                return false;
            }

            Guid volIid = CoreAudioGuids.IAudioEndpointVolumeIid;
            if (device.Activate(ref volIid, DeviceStateMask.ClsCtxAll, IntPtr.Zero, out volObj) != 0 ||
                volObj is not IAudioEndpointVolume volume)
            {
                return false;
            }

            if (volume.GetMute(out bool muted) != 0)
            {
                return false;
            }

            return volume.SetMute(!muted, IntPtr.Zero) >= 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            SafeRelease(volObj);
            SafeRelease(device);
            SafeRelease(enumerator);
        }
    }

    private static EndpointMeta? ReadDefaultEndpointMeta(IMMDeviceEnumerator enumerator, EDataFlow flow, ERole role)
    {
        IMMDevice? dev = null;
        try
        {
            return enumerator.GetDefaultAudioEndpoint(flow, role, out dev) == 0 && dev is not null
                ? InspectEndpoint(dev)
                : null;
        }
        finally
        {
            SafeRelease(dev);
        }
    }

    private static (string AddressToken, HashSet<string> ContainerIds) BuildBoundContainers(
        IEnumerable<EndpointMeta> metas,
        ulong boundBluetoothAddress)
    {
        string addressToken = boundBluetoothAddress != 0 ? $"{boundBluetoothAddress:X12}" : string.Empty;
        var containerIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrEmpty(addressToken))
        {
            foreach (EndpointMeta meta in metas)
            {
                if (!string.IsNullOrEmpty(meta.ContainerId) &&
                    meta.FilterId.Contains(addressToken, StringComparison.OrdinalIgnoreCase))
                {
                    containerIds.Add(meta.ContainerId);
                }
            }
        }

        return (addressToken, containerIds);
    }

    private static bool BelongsToBoundDevice(EndpointMeta? meta, string addressToken, HashSet<string> boundContainerIds)
    {
        if (meta is null)
        {
            return false;
        }

        if (!string.IsNullOrEmpty(addressToken))
        {
            return meta.FilterId.Contains(addressToken, StringComparison.OrdinalIgnoreCase) ||
                   (!string.IsNullOrEmpty(meta.ContainerId) && boundContainerIds.Contains(meta.ContainerId));
        }

        return meta.Name.Contains("AirPods", StringComparison.OrdinalIgnoreCase) ||
               meta.Name.Contains("Beats", StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveProcessName(uint pid)
    {
        if (pid == 0)
        {
            return "System";
        }

        try
        {
            using Process proc = Process.GetProcessById((int)pid);
            return string.IsNullOrWhiteSpace(proc.ProcessName) ? $"PID {pid}" : proc.ProcessName;
        }
        catch
        {
            return $"PID {pid}";
        }
    }

    private static bool SetDefaultEndpointAllRoles(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return false;
        }

        IPolicyConfig? policy = null;
        try
        {
            Type? policyType = Type.GetTypeFromCLSID(CoreAudioGuids.PolicyConfigClsid);
            if (policyType is null)
            {
                return false;
            }

            policy = Activator.CreateInstance(policyType) as IPolicyConfig;
            if (policy is null)
            {
                return false;
            }

            int hr1 = policy.SetDefaultEndpoint(deviceId, ERole.Communications);
            int hr2 = policy.SetDefaultEndpoint(deviceId, ERole.Multimedia);
            int hr3 = policy.SetDefaultEndpoint(deviceId, ERole.Console);
            return hr1 >= 0 || hr2 >= 0 || hr3 >= 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            SafeRelease(policy);
        }
    }

    private static List<EndpointMeta> EnumerateEndpointMetas(IMMDeviceEnumerator enumerator, EDataFlow flow)
    {
        var list = new List<EndpointMeta>();
        IMMDeviceCollection? collection = null;
        try
        {
            if (enumerator.EnumAudioEndpoints(flow, DeviceStateMask.Active, out collection) != 0 ||
                collection is null ||
                collection.GetCount(out uint count) != 0)
            {
                return list;
            }

            for (uint i = 0; i < count; i++)
            {
                IMMDevice? device = null;
                try
                {
                    if (collection.Item(i, out device) != 0 || device is null)
                    {
                        continue;
                    }

                    EndpointMeta meta = InspectEndpoint(device);
                    if (!string.IsNullOrWhiteSpace(meta.Id))
                    {
                        list.Add(meta);
                    }
                }
                finally
                {
                    SafeRelease(device);
                }
            }

            return list;
        }
        finally
        {
            SafeRelease(collection);
        }
    }

    private static EndpointMeta InspectEndpoint(IMMDevice device)
    {
        string id = string.Empty;
        device.GetId(out id);
        string name = ReadPropertyString(device, CoreAudioGuids.PkeyDeviceFriendlyName);
        string containerId = ReadPropertyString(device, CoreAudioGuids.PkeyDeviceContainerId);
        string filterId = ReadConnectedTopologyFilterId(device);

        bool hasHfpMarker = HfpFilterMarkers.Any(m => filterId.Contains(m, StringComparison.OrdinalIgnoreCase)) ||
                            HandsFreeNameMarkers.Any(m =>
                                name.Contains(m, StringComparison.OrdinalIgnoreCase) ||
                                id.Contains(m, StringComparison.OrdinalIgnoreCase));

        bool hasA2dpMarker = !hasHfpMarker &&
                             A2dpFilterMarkers.Any(m => filterId.Contains(m, StringComparison.OrdinalIgnoreCase));

        bool isBt = hasHfpMarker ||
                    hasA2dpMarker ||
                    filterId.StartsWith("{2}.\\\\?\\BTH", StringComparison.OrdinalIgnoreCase) ||
                    id.Contains("BTH", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("AirPods", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Beats", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase);

        return new EndpointMeta(
            Id: id ?? string.Empty,
            Name: name,
            ContainerId: containerId,
            FilterId: filterId,
            IsBluetooth: isBt,
            IsHandsFree: hasHfpMarker,
            IsA2dpStereo: hasA2dpMarker);
    }

    private static bool HasActiveHfpCaptureSession(IMMDeviceEnumerator enumerator, List<EndpointMeta> captureMetas)
    {
        foreach (EndpointMeta meta in captureMetas.Where(m => m.IsHandsFree))
        {
            IMMDevice? device = null;
            object? mgrObj = null;
            IAudioSessionEnumerator? sessions = null;

            try
            {
                if (enumerator.GetDevice(meta.Id, out device) != 0 || device is null)
                {
                    continue;
                }

                Guid sessionMgrIid = CoreAudioGuids.IAudioSessionManager2Iid;
                if (device.Activate(ref sessionMgrIid, DeviceStateMask.ClsCtxAll, IntPtr.Zero, out mgrObj) != 0 ||
                    mgrObj is not IAudioSessionManager2 manager)
                {
                    continue;
                }

                if (manager.GetSessionEnumerator(out sessions) != 0 ||
                    sessions is null ||
                    sessions.GetCount(out int sessionCount) != 0)
                {
                    continue;
                }

                for (int s = 0; s < sessionCount; s++)
                {
                    IAudioSessionControl? ctrl = null;
                    try
                    {
                        if (sessions.GetSession(s, out ctrl) == 0 &&
                            ctrl is not null &&
                            ctrl.GetState(out AudioSessionState state) == 0 &&
                            state == AudioSessionState.Active)
                        {
                            return true;
                        }
                    }
                    finally
                    {
                        SafeRelease(ctrl);
                    }
                }
            }
            finally
            {
                SafeRelease(sessions);
                SafeRelease(mgrObj);
                SafeRelease(device);
            }
        }

        return false;
    }

    private static void ReadEndpointVolume(IMMDevice device, out float scalar, out bool isMuted)
    {
        scalar = 0f;
        isMuted = false;
        object? volObj = null;

        try
        {
            Guid volIid = CoreAudioGuids.IAudioEndpointVolumeIid;
            if (device.Activate(ref volIid, DeviceStateMask.ClsCtxAll, IntPtr.Zero, out volObj) != 0 ||
                volObj is not IAudioEndpointVolume volume)
            {
                return;
            }

            if (volume.GetMasterVolumeLevelScalar(out float level) == 0)
            {
                scalar = Math.Clamp(level, 0f, 1f);
            }

            if (volume.GetMute(out bool muted) == 0)
            {
                isMuted = muted;
            }
        }
        catch
        {
            // Ignore volume read failures on endpoints without volume controls
        }
        finally
        {
            SafeRelease(volObj);
        }
    }

    private static string ReadConnectedTopologyFilterId(IMMDevice device)
    {
        object? topoObj = null;
        try
        {
            Guid topoIid = CoreAudioGuids.IDeviceTopologyIid;
            if (device.Activate(ref topoIid, DeviceStateMask.ClsCtxAll, IntPtr.Zero, out topoObj) != 0 ||
                topoObj is not IDeviceTopology topology)
            {
                return string.Empty;
            }

            if (topology.GetConnectorCount(out uint count) != 0)
            {
                return string.Empty;
            }

            for (uint i = 0; i < count; i++)
            {
                IConnector? connector = null;
                try
                {
                    if (topology.GetConnector(i, out connector) != 0 || connector is null)
                    {
                        continue;
                    }

                    if (connector.GetDeviceIdConnectedTo(out string filterId) == 0 &&
                        !string.IsNullOrWhiteSpace(filterId))
                    {
                        return filterId;
                    }
                }
                finally
                {
                    SafeRelease(connector);
                }
            }
        }
        catch
        {
            // Ignore topology read failures
        }
        finally
        {
            SafeRelease(topoObj);
        }

        return string.Empty;
    }

    private static IMMDeviceEnumerator? CreateEnumerator()
    {
        try
        {
            Type? enumeratorType = Type.GetTypeFromCLSID(CoreAudioGuids.MMDeviceEnumeratorClsid);
            return enumeratorType is null ? null : Activator.CreateInstance(enumeratorType) as IMMDeviceEnumerator;
        }
        catch
        {
            return null;
        }
    }

    private static string ReadPropertyString(IMMDevice device, PropertyKey key)
    {
        IPropertyStore? store = null;
        try
        {
            if (device.OpenPropertyStore(DeviceStateMask.StgmRead, out store) != 0 || store is null)
            {
                return string.Empty;
            }

            if (store.GetValue(ref key, out PropVariant value) != 0)
            {
                return string.Empty;
            }

            return value.ReadStringAndClear() ?? string.Empty;
        }
        finally
        {
            SafeRelease(store);
        }
    }

    private static void SafeRelease(object? comObj)
    {
        if (comObj is not null && Marshal.IsComObject(comObj))
        {
            try
            {
                Marshal.ReleaseComObject(comObj);
            }
            catch
            {
                // Ignore already-released RCW
            }
        }
    }

    public void Dispose()
    {
        IMMDeviceEnumerator? enumerator;
        NotificationClient? client;
        Timer? timer;

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            timer = _notifyDebounceTimer;
            _notifyDebounceTimer = null;
            enumerator = _notificationEnumerator;
            _notificationEnumerator = null;
            client = _notificationClient;
            _notificationClient = null;
        }

        timer?.Dispose();

        if (enumerator is not null && client is not null)
        {
            try
            {
                enumerator.UnregisterEndpointNotificationCallback(client);
            }
            catch
            {
                // Ignore COM unregister failure on shutdown
            }
        }

        SafeRelease(enumerator);
    }
}
