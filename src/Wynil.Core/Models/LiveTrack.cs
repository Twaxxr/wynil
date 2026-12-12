using System.Diagnostics;

namespace Wynil.Core.Models;

/// <summary>
/// A track plus the moment it was received. Players report a position only now and then,
/// so anything that joins in the middle of a song needs the position as it is now.
/// </summary>
public sealed class LiveTrack(MediaTrack track)
{
    private readonly long _receivedAt = Stopwatch.GetTimestamp();

    public static LiveTrack Empty { get; } = new(MediaTrack.Empty);

    public MediaTrack Track { get; } = track;
    public TimeSpan Position => PositionAfter(Stopwatch.GetElapsedTime(_receivedAt));
    public MediaTrack Now => Track.IsPlaying ? Track with { Position = Position } : Track;

    public TimeSpan PositionAfter(TimeSpan elapsed)
    {
        if (!Track.IsPlaying) return Track.Position;
        var position = Track.Position + elapsed;
        return Track.Duration > TimeSpan.Zero && position > Track.Duration ? Track.Duration : position;
    }
}
