using Wynil.Core.Configuration;
using Wynil.Core.Models;

namespace Wynil.Media;

public interface IMediaSessionService : IAsyncDisposable
{
    MediaTrack CurrentTrack { get; }
    /// <summary>One entry for every player Windows knows about, whether or not it is the one on screen.</summary>
    IReadOnlyList<MediaTrack> Players => CurrentTrack == MediaTrack.Empty ? [] : [CurrentTrack];
    event EventHandler<MediaTrack>? CurrentTrackChanged;
    Task StartAsync(CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
    Task<bool> TogglePlayPauseAsync();
    Task<bool> SkipNextAsync();
    Task<bool> SkipPreviousAsync();
    Task<bool> SeekAsync(TimeSpan position) => Task.FromResult(false);

    /// <summary>Applies source preferences without restarting detection.</summary>
    void ApplyOptions(MediaOptions options) { }
}
