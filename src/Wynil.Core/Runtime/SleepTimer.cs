using Wynil.Core.Models;

namespace Wynil.Core.Runtime;

public enum SleepMode { Off, Minutes15, Minutes30, Minutes45, Minutes60, EndOfSong }

/// <summary>Decides when music should be paused for the night. The caller polls it and does the pausing.</summary>
public sealed class SleepTimer(TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private DateTimeOffset _endsAt;
    private string _song = string.Empty;

    public SleepMode Mode { get; private set; }

    public void Set(SleepMode mode, MediaTrack track)
    {
        Mode = mode;
        _song = MediaStateReducer.SongKey(track);
        _endsAt = _time.GetUtcNow() + TimeSpan.FromMinutes(mode switch
        {
            SleepMode.Minutes15 => 15, SleepMode.Minutes30 => 30, SleepMode.Minutes45 => 45, SleepMode.Minutes60 => 60, _ => 0
        });
    }

    /// <summary>Time left, or null when it is off or waits for the end of the song.</summary>
    public TimeSpan? Remaining => Mode is SleepMode.Off or SleepMode.EndOfSong ? null
        : _endsAt > _time.GetUtcNow() ? _endsAt - _time.GetUtcNow() : TimeSpan.Zero;

    /// <summary>True exactly once, when the moment has come; the timer is off afterwards.</summary>
    public bool Expired(MediaTrack track)
    {
        ArgumentNullException.ThrowIfNull(track);
        var due = Mode switch
        {
            SleepMode.Off => false,
            SleepMode.EndOfSong => MediaStateReducer.SongKey(track) != _song,
            _ => Remaining == TimeSpan.Zero
        };
        if (due) Mode = SleepMode.Off;
        return due;
    }
}
