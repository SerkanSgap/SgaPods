using System.Globalization;

namespace SgaPods.Core.Services;

public sealed record HandsfreeCliRequest(ulong BluetoothAddress, bool Enable);

public static class HandsfreeCliParser
{
    public const string FlagName = "--set-handsfree";

    public static string[] BuildArgs(ulong bluetoothAddress, bool enable)
    {
        if (bluetoothAddress == 0)
            throw new ArgumentOutOfRangeException(nameof(bluetoothAddress), "Bluetooth address cannot be zero.");

        return [FlagName, $"{bluetoothAddress:X12}", enable ? "enable" : "disable"];
    }

    public static bool TryParse(string[]? args, out HandsfreeCliRequest? request)
    {
        request = null;
        if (args is null || args.Length != 3)
            return false;

        if (!string.Equals(args[0], FlagName, StringComparison.OrdinalIgnoreCase))
            return false;

        string addressToken = args[1];
        if (addressToken.Length != 12)
            return false;

        foreach (char ch in addressToken)
        {
            if (!char.IsAsciiHexDigit(ch))
                return false;
        }

        if (!ulong.TryParse(addressToken, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong address) || address == 0)
            return false;

        string actionToken = args[2];
        if (string.Equals(actionToken, "enable", StringComparison.OrdinalIgnoreCase))
        {
            request = new HandsfreeCliRequest(address, true);
            return true;
        }

        if (string.Equals(actionToken, "disable", StringComparison.OrdinalIgnoreCase))
        {
            request = new HandsfreeCliRequest(address, false);
            return true;
        }

        return false;
    }
}
