using Wynil.Core.Configuration;
using Wynil.Core.Models;
using Wynil.Core.Rendering;

namespace Wynil.Media;

/// <summary>Feeds scenes that run outside the app, such as the Lively package.</summary>
public interface IRendererBroadcaster
{
    bool HasViewers { get; }
    event EventHandler? ViewersChanged;
    event EventHandler<RendererCommand>? CommandReceived;
    void PublishTrack(MediaTrack track);
    void PublishSettings(WallpaperSettings settings);
    void PublishAudio(AudioFrame frame);
}
