using System.Text.Json;
using Wynil.Core.Logging;

namespace Wynil.Core.Models;

public sealed record PlayedSong(string Title, string Artist, string Album, string Source, string? ArtworkPath, DateTimeOffset StartedAt, double ListenedSeconds);

public sealed record ListeningSummary(TimeSpan Today, TimeSpan Week, int SongsThisWeek, string? TopArtist);

/// <summary>
/// Remembers what was played, on this computer only. A song counts once it has been heard for a while,
/// so skipping through an album does not fill the list.
/// </summary>
public sealed class ListeningHistory(TimeProvider? time = null)
{
    public const int Capacity = 500;
    private static readonly TimeSpan CountsAfter = TimeSpan.FromSeconds(20);
    /// <summary>Longer gaps mean the PC was asleep, not that somebody was listening.</summary>
    private static readonly TimeSpan LongestStep = TimeSpan.FromMinutes(1);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly List<PlayedSong> _songs = [];
    private MediaTrack _track = MediaTrack.Empty;
    private string _key = string.Empty;
    private DateTimeOffset _startedAt;
    private long _playingSince;
    private TimeSpan _listened;
    private bool _recorded;

    /// <summary>Newest first.</summary>
    public IReadOnlyList<PlayedSong> Songs => _songs;

    /// <summary>Call on every media change and now and then while music plays. Returns true when the list changed.</summary>
    public bool Update(MediaTrack track)
    {
        ArgumentNullException.ThrowIfNull(track);
        var changed = Accumulate();
        var key = MediaStateReducer.SongKey(track);
        if (key != _key)
        {
            _key = key;
            _startedAt = _time.GetLocalNow();
            _listened = TimeSpan.Zero;
            _recorded = false;
        }
        _track = track;
        _playingSince = track.IsPlaying ? _time.GetTimestamp() : 0;
        // The cover often arrives after the song has been counted.
        if (_recorded && _songs.Count > 0 && _songs[0].ArtworkPath is null && track.ArtworkPath is not null)
        {
            _songs[0] = _songs[0] with { ArtworkPath = track.ArtworkPath };
            changed = true;
        }
        return changed;
    }

    private bool Accumulate()
    {
        if (_playingSince == 0 || string.IsNullOrWhiteSpace(_track.Title)) return false;
        var now = _time.GetTimestamp();
        var elapsed = _time.GetElapsedTime(_playingSince, now);
        _listened += elapsed < LongestStep ? elapsed : LongestStep;
        _playingSince = now;
        if (_recorded && _songs.Count > 0)
        {
            _songs[0] = _songs[0] with { ListenedSeconds = Math.Round(_listened.TotalSeconds) };
            return true;
        }
        if (_listened < CountsAfter) return false;
        _songs.Insert(0, new PlayedSong(_track.Title, _track.Artist, _track.Album, _track.SourceApplication, _track.ArtworkPath, _startedAt, Math.Round(_listened.TotalSeconds)));
        if (_songs.Count > Capacity) _songs.RemoveRange(Capacity, _songs.Count - Capacity);
        _recorded = true;
        return true;
    }

    public ListeningSummary Summarize()
    {
        var now = _time.GetLocalNow();
        var week = _songs.Where(song => now - song.StartedAt < TimeSpan.FromDays(7)).ToArray();
        var top = week.Where(song => song.Artist.Length > 0).GroupBy(song => song.Artist, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Sum(song => song.ListenedSeconds)).FirstOrDefault()?.Key;
        return new(Total(week.Where(song => song.StartedAt.LocalDateTime.Date == now.LocalDateTime.Date)), Total(week), week.Length, top);

        static TimeSpan Total(IEnumerable<PlayedSong> songs) => TimeSpan.FromSeconds(songs.Sum(song => song.ListenedSeconds));
    }

    /// <summary>Empties the list. A song that is still playing starts counting again from zero.</summary>
    public void Clear()
    {
        _songs.Clear();
        _listened = TimeSpan.Zero;
        _recorded = false;
        _startedAt = _time.GetLocalNow();
        if (_playingSince != 0) _playingSince = _time.GetTimestamp();
    }

    public async Task LoadAsync(string path)
    {
        if (!File.Exists(path)) return;
        try
        {
            await using var stream = File.OpenRead(path);
            var songs = await JsonSerializer.DeserializeAsync<List<PlayedSong>>(stream, JsonOptions).ConfigureAwait(false);
            _songs.AddRange((songs ?? []).Where(song => song is { Title: not null, Artist: not null }).Take(Capacity));
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            AppLog.Error("history.load_failed", exception);
        }
    }

    public async Task SaveAsync(string path)
    {
        var json = JsonSerializer.Serialize(_songs, JsonOptions);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + ".tmp";
        await File.WriteAllTextAsync(temporary, json).ConfigureAwait(false);
        File.Move(temporary, path, true);
    }
}
