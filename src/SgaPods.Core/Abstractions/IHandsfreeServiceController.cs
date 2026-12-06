namespace SgaPods.Core.Abstractions;

public enum HandsfreeServiceState
{
    Unknown = 0,
    Enabled = 1,
    Disabled = 2,
    Unavailable = 3
}

public sealed record HandsfreeOperationResult(
    bool Succeeded,
    bool CancelledByUser,
    int? ErrorCode = null,
    string? Message = null);

public interface IHandsfreeServiceController
{
    HandsfreeServiceState GetHandsfreeState(ulong bluetoothAddress);

    HandsfreeOperationResult SetHandsfreeEnabled(ulong bluetoothAddress, bool enable);
}
