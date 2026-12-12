using Wynil.Core.Configuration;
using Wynil.Core.Models;
using Wynil.Core.Rendering;
using Wynil.Core.Runtime;

namespace Wynil.Wallpaper;

public interface IWallpaperHost : IAsyncDisposable
{
    bool IsRunning { get; }
    PauseReason PauseReason { get; }
    event EventHandler<RendererCommand>? CommandReceived;
    event EventHandler? PauseReasonChanged;
    Task StartAsync(CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
    void UpdateTrack(MediaTrack track);
    void UpdateAudio(AudioFrame frame);
    Task<bool> UpdateSettingsAsync(AppOptions options, bool requireAcknowledgement = true, CancellationToken cancellationToken = default);
    /// <summary>Leaves the paused state kept by "resume automatically" being off.</summary>
    void ResumeNow();
}
