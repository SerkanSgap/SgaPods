namespace SgaPods.Core.Abstractions;

/// <summary>
/// Clean extension seam for optional accessory control channels (e.g. AAP/ANC)
/// without coupling core or UI to any third-party driver.
/// </summary>
public interface IAccessoryControlChannel : IDisposable
{
    event EventHandler<bool>? ConnectionChanged;

    bool IsAvailable { get; }
    bool IsConnected { get; }

    Task<bool> ConnectAsync(ulong address, CancellationToken cancellationToken = default);
    Task DisconnectAsync();
}
