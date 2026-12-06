using SgaPods.Core.Abstractions;
using Windows.Media.Control;

namespace SgaPods.Windows.Media;

public sealed class WinRtMediaController : IMediaController
{
    public async Task<bool> IsPlayingAsync()
    {
        try
        {
            GlobalSystemMediaTransportControlsSessionManager manager =
                await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().ConfigureAwait(false);
            GlobalSystemMediaTransportControlsSession? session = manager.GetCurrentSession();
            if (session is null)
            {
                return false;
            }

            GlobalSystemMediaTransportControlsSessionPlaybackInfo info = session.GetPlaybackInfo();
            return info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        }
        catch
        {
            return false;
        }
    }

    public async Task<bool> PauseAsync()
    {
        try
        {
            GlobalSystemMediaTransportControlsSessionManager manager =
                await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().ConfigureAwait(false);
            GlobalSystemMediaTransportControlsSession? session = manager.GetCurrentSession();
            if (session is null)
            {
                return false;
            }

            return await session.TryPauseAsync().AsTask().ConfigureAwait(false);
        }
        catch
        {
            return false;
        }
    }

    public async Task<bool> PlayAsync()
    {
        try
        {
            GlobalSystemMediaTransportControlsSessionManager manager =
                await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().ConfigureAwait(false);
            GlobalSystemMediaTransportControlsSession? session = manager.GetCurrentSession();
            if (session is null)
            {
                return false;
            }

            return await session.TryPlayAsync().AsTask().ConfigureAwait(false);
        }
        catch
        {
            return false;
        }
    }
}
