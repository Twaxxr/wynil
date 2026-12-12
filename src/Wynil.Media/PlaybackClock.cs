namespace Wynil.Media;

public static class PlaybackClock
{
    /// <summary>
    /// Windows reports the position as of <paramref name="lastUpdated"/>, and some players refresh it
    /// only every few seconds. Advancing it avoids a needle that starts behind the music.
    /// </summary>
    public static TimeSpan Advance(TimeSpan position, TimeSpan duration, DateTimeOffset lastUpdated, DateTimeOffset now, bool playing, double rate)
    {
        if (!playing || !double.IsFinite(rate) || rate <= 0) return position;
        var elapsed = now - lastUpdated;
        // Players that never set the timestamp report 1601; a value from the future is equally unusable.
        if (elapsed <= TimeSpan.Zero || elapsed > TimeSpan.FromHours(12)) return position;
        var advanced = position + elapsed * rate;
        return duration > TimeSpan.Zero && advanced > duration ? duration : advanced;
    }
}
