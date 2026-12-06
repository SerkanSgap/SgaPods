using Microsoft.Win32;

namespace SgaPods.Windows.SystemIntegration;

public sealed class PowerResumeMonitor : IDisposable
{
    private readonly object _sync = new();
    private Timer? _resumeTimer;
    private bool _disposed;

    public PowerResumeMonitor()
    {
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    public event EventHandler? Resumed;

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume)
        {
            return;
        }

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }
            _resumeTimer ??= new Timer(_ =>
            {
                if (!_disposed)
                {
                    Resumed?.Invoke(this, EventArgs.Empty);
                }
            }, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _resumeTimer.Change(TimeSpan.FromMilliseconds(1500), Timeout.InfiniteTimeSpan);
        }
    }

    public void Dispose()
    {
        Timer? timer;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            timer = _resumeTimer;
            _resumeTimer = null;
        }

        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        timer?.Dispose();
    }
}
