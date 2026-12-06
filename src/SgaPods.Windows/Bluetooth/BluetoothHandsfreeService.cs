using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using SgaPods.Core.Abstractions;
using SgaPods.Core.Services;
using SgaPods.Windows.SystemIntegration;

namespace SgaPods.Windows.Bluetooth;

public sealed class BluetoothHandsfreeService : IHandsfreeServiceController
{
    private static readonly Guid HandsfreeServiceClassGuid = new("0000111e-0000-1000-8000-00805f9b34fb");
    private static readonly Guid HeadsetServiceClassGuid = new("00001108-0000-1000-8000-00805f9b34fb");

    private const uint ErrorSuccess = 0;
    private const uint ErrorMoreData = 234;
    private const uint ErrorNotFound = 1168;
    private const int ErrorCancelled = 1223;
    private const uint BluetoothServiceDisable = 0x00;
    private const uint BluetoothServiceEnable = 0x01;

    public HandsfreeServiceState GetHandsfreeState(ulong bluetoothAddress)
    {
        if (bluetoothAddress == 0)
        {
            return HandsfreeServiceState.Unavailable;
        }

        try
        {
            BluetoothDeviceInfo info = CreateDeviceInfo(bluetoothAddress);
            uint infoErr = BluetoothGetDeviceInfo(IntPtr.Zero, ref info);
            if (infoErr != ErrorSuccess || (!info.fRemembered && !info.fConnected))
            {
                return HandsfreeServiceState.Unavailable;
            }

            uint serviceCount = 0;
            uint enumErr = BluetoothEnumerateInstalledServices(IntPtr.Zero, ref info, ref serviceCount, null);
            if (enumErr == ErrorSuccess && serviceCount == 0)
            {
                return HandsfreeServiceState.Disabled;
            }

            if (enumErr != ErrorSuccess && enumErr != ErrorMoreData)
            {
                return HandsfreeServiceState.Unknown;
            }

            if (serviceCount == 0)
            {
                return HandsfreeServiceState.Disabled;
            }

            var services = new Guid[serviceCount];
            enumErr = BluetoothEnumerateInstalledServices(IntPtr.Zero, ref info, ref serviceCount, services);
            if (enumErr == ErrorMoreData && serviceCount > services.Length)
            {
                services = new Guid[serviceCount];
                enumErr = BluetoothEnumerateInstalledServices(IntPtr.Zero, ref info, ref serviceCount, services);
            }

            if (enumErr != ErrorSuccess)
            {
                return HandsfreeServiceState.Unknown;
            }

            int limit = Math.Min((int)serviceCount, services.Length);
            for (int i = 0; i < limit; i++)
            {
                if (services[i] == HandsfreeServiceClassGuid || services[i] == HeadsetServiceClassGuid)
                {
                    return HandsfreeServiceState.Enabled;
                }
            }

            return HandsfreeServiceState.Disabled;
        }
        catch (Exception ex)
        {
            AppFileLogger.Error($"Failed to query Hands-Free service state for 0x{bluetoothAddress:X12}", ex);
            return HandsfreeServiceState.Unknown;
        }
    }

    public HandsfreeOperationResult SetHandsfreeEnabled(ulong bluetoothAddress, bool enable)
    {
        if (bluetoothAddress == 0)
        {
            return new HandsfreeOperationResult(false, false, -1, "Bluetooth address is missing.");
        }

        if (IsProcessElevated())
        {
            int directCode = ApplyHandsfreeStateDirect(bluetoothAddress, enable);
            return new HandsfreeOperationResult(
                directCode == ErrorSuccess,
                false,
                directCode,
                directCode == ErrorSuccess ? null : $"Win32 error {directCode}");
        }

        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return new HandsfreeOperationResult(false, false, -1, "Executable path unavailable.");
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = string.Join(" ", HandsfreeCliParser.BuildArgs(bluetoothAddress, enable)),
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };

            using Process? process = Process.Start(startInfo);
            if (process is null)
            {
                return new HandsfreeOperationResult(false, false, -1, "Failed to launch elevated helper.");
            }

            if (!process.WaitForExit(15000))
            {
                return new HandsfreeOperationResult(false, false, -1, "Timed out waiting for Hands-Free helper.");
            }

            return process.ExitCode == 0
                ? new HandsfreeOperationResult(true, false, 0)
                : new HandsfreeOperationResult(false, false, process.ExitCode, $"Helper exited with code {process.ExitCode}");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            AppFileLogger.Info($"User cancelled UAC prompt for Hands-Free {(enable ? "enable" : "disable")} on 0x{bluetoothAddress:X12}.");
            return new HandsfreeOperationResult(false, true, ErrorCancelled, "UAC cancelled by user.");
        }
        catch (Exception ex)
        {
            AppFileLogger.Error($"Failed to elevate Hands-Free {(enable ? "enable" : "disable")} on 0x{bluetoothAddress:X12}", ex);
            return new HandsfreeOperationResult(false, false, -1, ex.Message);
        }
    }

    public static int ApplyHandsfreeStateDirect(ulong bluetoothAddress, bool enable)
    {
        if (bluetoothAddress == 0)
        {
            return -1;
        }

        BluetoothDeviceInfo info = CreateDeviceInfo(bluetoothAddress);
        uint infoErr = BluetoothGetDeviceInfo(IntPtr.Zero, ref info);
        if (infoErr != ErrorSuccess)
        {
            AppFileLogger.Error($"BluetoothGetDeviceInfo failed for 0x{bluetoothAddress:X12} with Win32 error {infoErr}.");
            return unchecked((int)infoErr);
        }

        uint serviceFlag = enable ? BluetoothServiceEnable : BluetoothServiceDisable;
        Guid hfpGuid = HandsfreeServiceClassGuid;
        uint hfpErr = BluetoothSetServiceState(IntPtr.Zero, ref info, ref hfpGuid, serviceFlag);

        if (!enable)
        {
            if (hfpErr == ErrorNotFound)
            {
                hfpErr = ErrorSuccess;
            }

            Guid hspGuid = HeadsetServiceClassGuid;
            uint hspErr = BluetoothSetServiceState(IntPtr.Zero, ref info, ref hspGuid, serviceFlag);
            if (hspErr == ErrorNotFound)
            {
                hspErr = ErrorSuccess;
            }

            uint finalErr = hfpErr != ErrorSuccess ? hfpErr : hspErr;
            if (finalErr != ErrorSuccess)
            {
                AppFileLogger.Error($"BluetoothSetServiceState(disable) failed for 0x{bluetoothAddress:X12} with Win32 error {finalErr}.");
                return unchecked((int)finalErr);
            }

            AppFileLogger.Info($"Disabled Hands-Free Telephony (HFP/HSP) for 0x{bluetoothAddress:X12}.");
            return 0;
        }

        if (hfpErr != ErrorSuccess)
        {
            AppFileLogger.Error($"BluetoothSetServiceState(enable) failed for 0x{bluetoothAddress:X12} with Win32 error {hfpErr}.");
            return unchecked((int)hfpErr);
        }

        AppFileLogger.Info($"Enabled Hands-Free Telephony (HFP) for 0x{bluetoothAddress:X12}.");
        return 0;
    }

    private static bool IsProcessElevated()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static BluetoothDeviceInfo CreateDeviceInfo(ulong bluetoothAddress)
    {
        return new BluetoothDeviceInfo
        {
            dwSize = (uint)Marshal.SizeOf<BluetoothDeviceInfo>(),
            Address = bluetoothAddress,
            szName = string.Empty
        };
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BluetoothDeviceInfo
    {
        public uint dwSize;
        public ulong Address;
        public uint ulClassofDevice;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fConnected;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fRemembered;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fAuthenticated;
        public ushort stLastSeenYear;
        public ushort stLastSeenMonth;
        public ushort stLastSeenDayOfWeek;
        public ushort stLastSeenDay;
        public ushort stLastSeenHour;
        public ushort stLastSeenMinute;
        public ushort stLastSeenSecond;
        public ushort stLastSeenMilliseconds;
        public ushort stLastUsedYear;
        public ushort stLastUsedMonth;
        public ushort stLastUsedDayOfWeek;
        public ushort stLastUsedDay;
        public ushort stLastUsedHour;
        public ushort stLastUsedMinute;
        public ushort stLastUsedSecond;
        public ushort stLastUsedMilliseconds;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)]
        public string szName;
    }

    [DllImport("BluetoothApis.dll", SetLastError = true)]
    private static extern uint BluetoothGetDeviceInfo(IntPtr hRadio, ref BluetoothDeviceInfo pbtdi);

    [DllImport("BluetoothApis.dll", SetLastError = true)]
    private static extern uint BluetoothEnumerateInstalledServices(
        IntPtr hRadio,
        ref BluetoothDeviceInfo pbtdi,
        ref uint pcServiceInout,
        [Out] Guid[]? pGuidServices);

    [DllImport("BluetoothApis.dll", SetLastError = true)]
    private static extern uint BluetoothSetServiceState(
        IntPtr hRadio,
        ref BluetoothDeviceInfo pbtdi,
        ref Guid pGuidService,
        uint dwServiceFlags);
}
