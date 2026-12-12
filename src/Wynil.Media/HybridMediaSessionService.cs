using System.Net;
using Wynil.Core.Configuration;
using Wynil.Core.Logging;
using Wynil.Core.Models;

namespace Wynil.Media;

public sealed class HybridMediaSessionService : IMediaSessionService
{
    private readonly IMediaSessionService _primary;
    private readonly BrowserFallbackServer _fallback;
    private readonly object _gate = new();
    private MediaTrack _fallbackTrack = MediaTrack.Empty;
    private bool _usingFallback;

    public HybridMediaSessionService(IMediaSessionService primary, BrowserFallbackServer fallback)
    {
        _primary = primary;
        _fallback = fallback;
    }

    public MediaTrack CurrentTrack { get; private set; } = MediaTrack.Empty;
    public IReadOnlyList<MediaTrack> Players { get { lock (_gate) return _fallbackTrack == MediaTrack.Empty ? _primary.Players : [.. _primary.Players, _fallbackTrack]; } }
    public event EventHandler<MediaTrack>? CurrentTrackChanged;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        _primary.CurrentTrackChanged += OnPrimaryTrackChanged;
        _fallback.TrackReceived += OnFallbackTrackReceived;
        // The local server must come up even when Windows media detection is unavailable, and vice versa.
        try { await _fallback.StartAsync().ConfigureAwait(false); }
        catch (HttpListenerException exception) { AppLog.Error("browser_bridge.start_failed", exception); }
        await _primary.StartAsync(cancellationToken).ConfigureAwait(false);
        PublishBest();
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        _primary.CurrentTrackChanged -= OnPrimaryTrackChanged;
        _fallback.TrackReceived -= OnFallbackTrackReceived;
        await _primary.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    public void ApplyOptions(MediaOptions options) => _primary.ApplyOptions(options);

    // Commands follow the source on screen; otherwise "pause" would start a different player.
    public Task<bool> TogglePlayPauseAsync() => _usingFallback ? _fallback.SendCommandAsync("toggle") : _primary.TogglePlayPauseAsync();
    public Task<bool> SkipNextAsync() => _usingFallback ? _fallback.SendCommandAsync("next") : _primary.SkipNextAsync();
    public Task<bool> SkipPreviousAsync() => _usingFallback ? _fallback.SendCommandAsync("previous") : _primary.SkipPreviousAsync();
    public Task<bool> SeekAsync(TimeSpan position) => _usingFallback ? _fallback.SendCommandAsync("seek", position.TotalSeconds) : _primary.SeekAsync(position);

    private void OnPrimaryTrackChanged(object? sender, MediaTrack track) => PublishBest();

    private void OnFallbackTrackReceived(object? sender, MediaTrack track)
    {
        lock (_gate) _fallbackTrack = track;
        PublishBest();
    }

    internal static bool PreferFallback(MediaTrack primary, MediaTrack fallback)
    {
        if (fallback == MediaTrack.Empty) return false;
        if (primary.IsPlaying) return false;
        return fallback.IsPlaying || primary == MediaTrack.Empty;
    }

    private void PublishBest()
    {
        MediaTrack selected;
        lock (_gate)
        {
            var primary = _primary.CurrentTrack;
            _usingFallback = PreferFallback(primary, _fallbackTrack);
            selected = _usingFallback ? _fallbackTrack : primary;
            if (selected == CurrentTrack) return;
            CurrentTrack = selected;
        }
        CurrentTrackChanged?.Invoke(this, selected);
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        await _fallback.DisposeAsync().ConfigureAwait(false);
        await _primary.DisposeAsync().ConfigureAwait(false);
    }
}
