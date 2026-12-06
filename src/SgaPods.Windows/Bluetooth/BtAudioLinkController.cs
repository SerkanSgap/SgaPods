using System.Runtime.InteropServices;
using SgaPods.Windows.Interop;

namespace SgaPods.Windows.Bluetooth;

public static class BtAudioLinkController
{
    private const uint KsPropertyOneShotReconnect = 0;
    private const uint KsPropertyOneShotDisconnect = 1;
    private const uint KsPropertyTypeGet = 0x00000001;

    private static readonly string[] A2dpMarkers = ["0000110A", "0000110B", "0000110C"];
    private static readonly string[] HfpMarkers = ["0000111E", "BTHHFENUM"];

    private enum LinkMode
    {
        ConnectAll = 0,
        ConnectStereoOnly = 1,
        DisconnectAll = 2,
        DisconnectHfpOnly = 3
    }

    public static async Task<bool> SendLinkRequestAsync(
        ulong bluetoothAddress,
        bool connect,
        bool stereoOnly = false,
        CancellationToken cancellationToken = default)
    {
        LinkMode mode = connect
            ? (stereoOnly ? LinkMode.ConnectStereoOnly : LinkMode.ConnectAll)
            : LinkMode.DisconnectAll;

        bool ok = await Task.Run(
            () => ExecuteLinkRequestSync(bluetoothAddress, mode, cancellationToken),
            cancellationToken).ConfigureAwait(false);

        if (!ok && connect && !cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(600, cancellationToken).ConfigureAwait(false);
            ok = await Task.Run(
                () => ExecuteLinkRequestSync(bluetoothAddress, mode, cancellationToken),
                cancellationToken).ConfigureAwait(false);
        }

        return ok;
    }

    public static Task<bool> DisconnectHfpOnlyAsync(
        ulong bluetoothAddress,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(
            () => ExecuteLinkRequestSync(bluetoothAddress, LinkMode.DisconnectHfpOnly, cancellationToken),
            cancellationToken);
    }

    private static bool ExecuteLinkRequestSync(ulong bluetoothAddress, LinkMode mode, CancellationToken cancellationToken)
    {
        if (bluetoothAddress == 0 || cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        IMMDeviceEnumerator? enumerator = null;
        try
        {
            Type? enumeratorType = Type.GetTypeFromCLSID(CoreAudioGuids.MMDeviceEnumeratorClsid);
            if (enumeratorType is null)
            {
                return false;
            }

            enumerator = Activator.CreateInstance(enumeratorType) as IMMDeviceEnumerator;
            if (enumerator is null)
            {
                return false;
            }

            List<string> targetFilters = DiscoverTargetFilters(enumerator, bluetoothAddress, cancellationToken);
            if (targetFilters.Count == 0)
            {
                return false;
            }

            int succeeded = 0;

            if (mode == LinkMode.ConnectStereoOnly)
            {
                List<string> a2dpFilters = targetFilters.Where(IsA2dpFilter).ToList();
                List<string> connectFilters = a2dpFilters.Count > 0 ? a2dpFilters : targetFilters;

                foreach (string filterId in connectFilters)
                {
                    if (cancellationToken.IsCancellationRequested) return false;
                    if (SendKsLinkProperty(enumerator, filterId, KsPropertyOneShotReconnect))
                    {
                        succeeded++;
                    }
                }

                if (a2dpFilters.Count > 0)
                {
                    foreach (string hfpFilter in targetFilters.Where(IsHfpFilter))
                    {
                        if (cancellationToken.IsCancellationRequested) return false;
                        _ = SendKsLinkProperty(enumerator, hfpFilter, KsPropertyOneShotDisconnect);
                    }
                }

                return succeeded > 0;
            }

            if (mode == LinkMode.DisconnectHfpOnly)
            {
                foreach (string hfpFilter in targetFilters.Where(IsHfpFilter))
                {
                    if (cancellationToken.IsCancellationRequested) return false;
                    if (SendKsLinkProperty(enumerator, hfpFilter, KsPropertyOneShotDisconnect))
                    {
                        succeeded++;
                    }
                }
                return succeeded > 0;
            }

            uint propertyId = mode == LinkMode.ConnectAll ? KsPropertyOneShotReconnect : KsPropertyOneShotDisconnect;
            IEnumerable<string> ordered = mode == LinkMode.ConnectAll
                ? targetFilters.OrderByDescending(IsA2dpFilter)
                : targetFilters;

            foreach (string filterId in ordered)
            {
                if (cancellationToken.IsCancellationRequested) return false;
                if (SendKsLinkProperty(enumerator, filterId, propertyId))
                {
                    succeeded++;
                }
            }

            return succeeded > 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            SafeRelease(enumerator);
        }
    }

    private static List<string> DiscoverTargetFilters(
        IMMDeviceEnumerator enumerator,
        ulong bluetoothAddress,
        CancellationToken cancellationToken)
    {
        IMMDeviceCollection? collection = null;
        try
        {
            if (enumerator.EnumAudioEndpoints(
                    EDataFlow.All,
                    DeviceStateMask.Active | DeviceStateMask.Unplugged,
                    out collection) != 0 ||
                collection is null ||
                collection.GetCount(out uint count) != 0)
            {
                return [];
            }

            string addressToken = $"{bluetoothAddress:X12}";
            var candidates = new List<(string FilterId, string ContainerId)>();
            var matchingContainers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (uint i = 0; i < count; i++)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return [];
                }

                IMMDevice? endpoint = null;
                object? topoObj = null;
                try
                {
                    if (collection.Item(i, out endpoint) != 0 || endpoint is null)
                    {
                        continue;
                    }

                    string containerId = ReadContainerId(endpoint);
                    Guid topoIid = CoreAudioGuids.IDeviceTopologyIid;
                    if (endpoint.Activate(ref topoIid, DeviceStateMask.ClsCtxAll, IntPtr.Zero, out topoObj) != 0 ||
                        topoObj is not IDeviceTopology topology ||
                        topology.GetConnectorCount(out uint connectorCount) != 0)
                    {
                        continue;
                    }

                    for (uint c = 0; c < connectorCount; c++)
                    {
                        IConnector? connector = null;
                        try
                        {
                            if (topology.GetConnector(c, out connector) != 0 ||
                                connector is null ||
                                connector.GetDeviceIdConnectedTo(out string filterId) != 0 ||
                                string.IsNullOrWhiteSpace(filterId))
                            {
                                continue;
                            }

                            string upper = filterId.ToUpperInvariant();
                            if (!upper.StartsWith("{2}.\\\\?\\BTH", StringComparison.Ordinal))
                            {
                                continue;
                            }

                            if (!IsA2dpFilter(upper) && !IsHfpFilter(upper))
                            {
                                continue;
                            }

                            if (upper.Contains(addressToken, StringComparison.Ordinal) &&
                                !string.IsNullOrEmpty(containerId))
                            {
                                matchingContainers.Add(containerId);
                            }

                            candidates.Add((filterId, containerId));
                        }
                        finally
                        {
                            SafeRelease(connector);
                        }
                    }
                }
                catch
                {
                    // Skip individual unreadable endpoint
                }
                finally
                {
                    SafeRelease(topoObj);
                    SafeRelease(endpoint);
                }
            }

            return candidates
                .Where(c => c.FilterId.Contains(addressToken, StringComparison.OrdinalIgnoreCase) ||
                            (!string.IsNullOrEmpty(c.ContainerId) && matchingContainers.Contains(c.ContainerId)))
                .Select(c => c.FilterId)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        finally
        {
            SafeRelease(collection);
        }
    }

    private static bool SendKsLinkProperty(IMMDeviceEnumerator enumerator, string filterId, uint propertyId)
    {
        IMMDevice? filterDevice = null;
        object? ksObj = null;
        try
        {
            if (enumerator.GetDevice(filterId, out filterDevice) != 0 || filterDevice is null)
            {
                return false;
            }

            Guid ksIid = CoreAudioGuids.IKsControlIid;
            if (filterDevice.Activate(ref ksIid, DeviceStateMask.ClsCtxAll, IntPtr.Zero, out ksObj) != 0 ||
                ksObj is not IKsControl ksControl)
            {
                return false;
            }

            var property = new KsProperty
            {
                Set = CoreAudioGuids.KsPropSetIdBtAudio,
                Id = propertyId,
                Flags = KsPropertyTypeGet
            };

            return ksControl.KsProperty(
                ref property,
                (uint)Marshal.SizeOf<KsProperty>(),
                IntPtr.Zero,
                0,
                out _) >= 0;
        }
        finally
        {
            SafeRelease(ksObj);
            SafeRelease(filterDevice);
        }
    }

    private static bool IsA2dpFilter(string filterId) =>
        A2dpMarkers.Any(m => filterId.Contains(m, StringComparison.OrdinalIgnoreCase));

    private static bool IsHfpFilter(string filterId) =>
        HfpMarkers.Any(m => filterId.Contains(m, StringComparison.OrdinalIgnoreCase));

    private static string ReadContainerId(IMMDevice device)
    {
        IPropertyStore? store = null;
        try
        {
            if (device.OpenPropertyStore(DeviceStateMask.StgmRead, out store) != 0 || store is null)
            {
                return string.Empty;
            }

            PropertyKey key = CoreAudioGuids.PkeyDeviceContainerId;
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
}
