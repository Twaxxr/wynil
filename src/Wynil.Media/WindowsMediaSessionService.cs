using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Media.Control;
using Wynil.Core.Configuration;
using Wynil.Core.Logging;
using Wynil.Core.Models;

namespace Wynil.Media;

public sealed class WindowsMediaSessionService : IMediaSessionService
{
    private static readonly TimeSpan ArtworkMaximumAge = TimeSpan.FromDays(60);
    private readonly ArtworkCache _artworkCache;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    // Windows raises session events on thread-pool threads; every access to this state takes the gate.
    private readonly object _gate = new();
    private readonly Dictionary<GlobalSystemMediaTransportControlsSession, SessionState> _sessions = [];
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _activeSession;
    private string _preferredSource = string.Empty;
    private string[] _ignoredSources = [];
    private long _cacheLimitBytes = 128L * 1024 * 1024;
    private int _storedSinceTrim;
    private int _refreshVersion;
    private volatile bool _disposed;

    public WindowsMediaSessionService(ArtworkCache artworkCache) => _artworkCache = artworkCache;

    public MediaTrack CurrentTrack { get; private set; } = MediaTrack.Empty;
    public IReadOnlyList<MediaTrack> Players { get { lock (_gate) return [.. _sessions.Values.Select(state => state.Track).OfType<MediaTrack>()]; } }
    public event EventHandler<MediaTrack>? CurrentTrackChanged;

    public void ApplyOptions(MediaOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        bool changed;
        lock (_gate)
        {
            changed = _preferredSource != options.PreferredSource || !_ignoredSources.SequenceEqual(options.IgnoredApplications);
            _preferredSource = options.PreferredSource;
            _ignoredSources = [.. options.IgnoredApplications];
            _cacheLimitBytes = options.ArtworkCacheMegabytes * 1024L * 1024;
        }
        if (changed && _manager is not null) QueueRefresh();
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        TrimArtwork();
        _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(cancellationToken);
        _manager.SessionsChanged += OnSessionsChanged;
        AttachSessions();
        await RefreshAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_manager is not null) _manager.SessionsChanged -= OnSessionsChanged;
        lock (_gate)
        {
            foreach (var session in _sessions.Keys.ToArray()) Detach(session);
            _activeSession = null;
        }
        return Task.CompletedTask;
    }

    public async Task<bool> TogglePlayPauseAsync()
    {
        var session = ActiveSession;
        return session is not null && await session.TryTogglePlayPauseAsync();
    }

    public async Task<bool> SkipNextAsync()
    {
        var session = ActiveSession;
        return session is not null && await session.TrySkipNextAsync();
    }

    public async Task<bool> SkipPreviousAsync()
    {
        var session = ActiveSession;
        return session is not null && await session.TrySkipPreviousAsync();
    }

    public async Task<bool> SeekAsync(TimeSpan position)
    {
        var session = ActiveSession;
        if (session is null) return false;
        var start = session.GetTimelineProperties().StartTime;
        return await session.TryChangePlaybackPositionAsync((start + position).Ticks);
    }

    private GlobalSystemMediaTransportControlsSession? ActiveSession { get { lock (_gate) return _activeSession; } }

    private void OnSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args)
    {
        AttachSessions();
        QueueRefresh();
    }

    private void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, object args)
    {
        lock (_gate)
        {
            if (!_sessions.TryGetValue(sender, out var state)) return;
            state.LastUpdated = DateTimeOffset.UtcNow;
            state.Revision++;
        }
        QueueRefresh(TimeSpan.FromMilliseconds(150));
    }

    private void OnPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, object args)
    {
        MediaTrack? immediate = null;
        lock (_gate)
        {
            if (!_sessions.TryGetValue(sender, out var state)) return;
            state.LastUpdated = DateTimeOffset.UtcNow;
            if (sender.Equals(_activeSession) && state.IsCurrent) immediate = state.Track;
        }
        if (immediate is not null) TryPublishLive(sender, immediate);
        // Always reselect: the active player may have paused while another one started.
        QueueRefresh(TimeSpan.FromMilliseconds(150));
    }

    private void OnTimelinePropertiesChanged(GlobalSystemMediaTransportControlsSession sender, object args)
    {
        MediaTrack? track;
        lock (_gate)
        {
            // While metadata is stale the new timeline belongs to a song we have not read yet.
            if (!sender.Equals(_activeSession) || !_sessions.TryGetValue(sender, out var state) || !state.IsCurrent) return;
            track = state.Track;
        }
        if (track is not null) TryPublishLive(sender, track);
    }

    private void AttachSessions()
    {
        if (_manager is null || _disposed) return;
        var current = _manager.GetSessions().ToHashSet();
        lock (_gate)
        {
            foreach (var removed in _sessions.Keys.Where(session => !current.Contains(session)).ToArray()) Detach(removed);
            foreach (var session in current.Where(session => !_sessions.ContainsKey(session)))
            {
                _sessions.Add(session, new SessionState());
                session.MediaPropertiesChanged += OnMediaPropertiesChanged;
                session.PlaybackInfoChanged += OnPlaybackInfoChanged;
                session.TimelinePropertiesChanged += OnTimelinePropertiesChanged;
            }
        }
    }

    private void Detach(GlobalSystemMediaTransportControlsSession session)
    {
        session.MediaPropertiesChanged -= OnMediaPropertiesChanged;
        session.PlaybackInfoChanged -= OnPlaybackInfoChanged;
        session.TimelinePropertiesChanged -= OnTimelinePropertiesChanged;
        _sessions.Remove(session);
    }

    private void QueueRefresh(TimeSpan delay = default) => _ = RefreshLaterAsync(delay);

    private async Task RefreshLaterAsync(TimeSpan delay)
    {
        var version = Interlocked.Increment(ref _refreshVersion);
        if (delay > TimeSpan.Zero) await Task.Delay(delay).ConfigureAwait(false);
        if (_disposed || version != Volatile.Read(ref _refreshVersion)) return;
        try { await RefreshAsync(CancellationToken.None).ConfigureAwait(false); }
        catch (ObjectDisposedException) { }
        catch (Exception exception) { AppLog.Error("media.refresh_failed", exception); }
    }

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        await _refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            (GlobalSystemMediaTransportControlsSession Session, SessionState State, int Revision, MediaTrack? Cached)[] pending;
            string preferred;
            string[] ignored;
            lock (_gate)
            {
                pending = [.. _sessions.Select(pair => (pair.Key, pair.Value, pair.Value.Revision, pair.Value.IsCurrent ? pair.Value.Track : null))];
                preferred = _preferredSource;
                ignored = _ignoredSources;
            }

            var snapshots = new List<(GlobalSystemMediaTransportControlsSession Session, MediaSessionCandidate Candidate)>();
            foreach (var (session, state, revision, cached) in pending)
            {
                try
                {
                    // Metadata and artwork are expensive, playback state is not: the latter is always read fresh.
                    var track = WithLiveState(session, cached ?? await ReadMetadataAsync(session, cancellationToken).ConfigureAwait(false));
                    DateTimeOffset lastUpdated;
                    lock (_gate)
                    {
                        state.Track = track;
                        state.ReadRevision = revision;
                        lastUpdated = state.LastUpdated;
                    }
                    snapshots.Add((session, new MediaSessionCandidate(track, lastUpdated)));
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // A player can exit between enumeration and the read; the others must still be usable.
                    AppLog.Write("media.session_unreadable", new { error = exception.Message });
                }
            }

            var selected = MediaSessionSelector.Select(snapshots.Select(item => item.Candidate), preferred, ignored);
            var match = selected is null ? default : snapshots.First(item => ReferenceEquals(item.Candidate, selected));
            lock (_gate) _activeSession = match.Session;
            Publish(selected?.Track ?? MediaTrack.Empty);
        }
        finally { _refreshLock.Release(); }
    }

    private void TryPublishLive(GlobalSystemMediaTransportControlsSession session, MediaTrack basis)
    {
        try
        {
            var next = WithLiveState(session, basis);
            lock (_gate)
            {
                if (!_sessions.TryGetValue(session, out var state) || !state.IsCurrent) return;
                state.Track = next;
            }
            Publish(next);
        }
        catch (Exception exception) { AppLog.Write("media.session_unreadable", new { error = exception.Message }); }
    }

    private static MediaTrack WithLiveState(GlobalSystemMediaTransportControlsSession session, MediaTrack track)
    {
        var playback = session.GetPlaybackInfo();
        var timeline = session.GetTimelineProperties();
        var controls = playback.Controls;
        var playing = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        var duration = timeline.EndTime > timeline.StartTime ? timeline.EndTime - timeline.StartTime : TimeSpan.Zero;
        return track with
        {
            IsPlaying = playing,
            Duration = duration,
            Position = PlaybackClock.Advance(timeline.Position - timeline.StartTime, duration, timeline.LastUpdatedTime, DateTimeOffset.UtcNow, playing, playback.PlaybackRate ?? 1),
            CanPlayPause = controls.IsPlayEnabled || controls.IsPauseEnabled || controls.IsPlayPauseToggleEnabled,
            CanSkipNext = controls.IsNextEnabled,
            CanSkipPrevious = controls.IsPreviousEnabled,
            CanSeek = controls.IsPlaybackPositionEnabled && duration > TimeSpan.Zero
        };
    }

    private void Publish(MediaTrack nextTrack)
    {
        if (_disposed) return;
        var diff = MediaStateReducer.Compare(CurrentTrack, nextTrack);
        if (diff.Changes == MediaChangeKind.None) return;
        if (diff.Has(MediaChangeKind.Track | MediaChangeKind.Artwork | MediaChangeKind.Source))
            AppLog.Write("media.changed", new { changes = diff.Changes.ToString(), diff.TrackIdentity, nextTrack.SourceApplication });
        CurrentTrack = nextTrack;
        CurrentTrackChanged?.Invoke(this, nextTrack);
    }

    private async Task<MediaTrack> ReadMetadataAsync(GlobalSystemMediaTransportControlsSession session, CancellationToken cancellationToken)
    {
        var properties = await session.TryGetMediaPropertiesAsync().AsTask(cancellationToken);
        string? artworkPath = null;
        if (properties.Thumbnail is not null)
        {
            try
            {
                using var randomAccessStream = await properties.Thumbnail.OpenReadAsync().AsTask(cancellationToken);
                await using var stream = randomAccessStream.AsStreamForRead();
                artworkPath = await _artworkCache.StoreAsync(
                    stream, $"{session.SourceAppUserModelId}|{properties.Title}|{properties.Artist}|{properties.AlbumTitle}", cancellationToken)
                    .ConfigureAwait(false);
                if (Interlocked.Increment(ref _storedSinceTrim) >= 50) TrimArtwork();
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // A song without its cover is still worth showing.
                AppLog.Write("media.artwork_unreadable", new { error = exception.Message });
            }
        }

        return MediaTrack.Empty with
        {
            Title = properties.Title ?? string.Empty,
            Artist = string.IsNullOrWhiteSpace(properties.Artist) ? properties.AlbumArtist ?? string.Empty : properties.Artist,
            Album = properties.AlbumTitle ?? string.Empty,
            SourceApplication = FriendlySourceName(session.SourceAppUserModelId),
            SourceId = session.SourceAppUserModelId,
            ArtworkPath = artworkPath
        };
    }

    private void TrimArtwork()
    {
        Interlocked.Exchange(ref _storedSinceTrim, 0);
        long limit;
        lock (_gate) limit = _cacheLimitBytes;
        _ = Task.Run(() =>
        {
            try { _artworkCache.Trim(limit, ArtworkMaximumAge); }
            catch (Exception exception) { AppLog.Error("artwork.trim_failed", exception); }
        });
    }

    internal static string FriendlySourceName(string sourceId)
    {
        (string Match, string Name)[] known =
        [
            ("Spotify", "Spotify"), ("AppleMusic", "Apple Music"), ("iTunes", "iTunes"), ("TIDAL", "TIDAL"), ("Deezer", "Deezer"),
            ("YouTubeMusic", "YouTube Music"), ("YouTube Music", "YouTube Music"), ("foobar2000", "foobar2000"), ("vlc", "VLC"),
            ("ZuneMusic", "Media Player"), ("Chrome", "Chrome"), ("MSEdge", "Edge"), ("Edge", "Edge"), ("Firefox", "Firefox"),
            ("308046B0AF4A39CB", "Firefox"), ("Brave", "Brave"), ("Opera", "Opera"), ("Vivaldi", "Vivaldi")
        ];
        foreach (var (match, name) in known)
            if (sourceId.Contains(match, StringComparison.OrdinalIgnoreCase)) return name;

        // "Publisher.App_hash!Entry" and "player.exe" both reduce to the readable application part.
        var package = sourceId.Split('!')[0].Split('_')[0];
        if (package.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) package = package[..^4];
        var friendly = package.Split('\\', '.').LastOrDefault(part => part.Length > 0);
        return string.IsNullOrWhiteSpace(friendly) ? sourceId : friendly;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        await StopAsync().ConfigureAwait(false);
        _disposed = true;
        // A refresh may still hold the lock; waiting for it keeps Release() from hitting a disposed semaphore.
        await _refreshLock.WaitAsync().ConfigureAwait(false);
        _refreshLock.Dispose();
    }

    private sealed class SessionState
    {
        public DateTimeOffset LastUpdated { get; set; } = DateTimeOffset.UtcNow;
        public MediaTrack? Track { get; set; }
        public int Revision { get; set; }
        public int ReadRevision { get; set; } = -1;
        public bool IsCurrent => Track is not null && ReadRevision == Revision;
    }
}
