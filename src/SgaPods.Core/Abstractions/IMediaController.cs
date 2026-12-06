namespace SgaPods.Core.Abstractions;

public interface IMediaController
{
    Task<bool> IsPlayingAsync();
    Task<bool> PauseAsync();
    Task<bool> PlayAsync();
}
