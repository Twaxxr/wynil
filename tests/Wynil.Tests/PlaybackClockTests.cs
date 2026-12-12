using Wynil.Core.Models;
using Wynil.Media;

namespace Wynil.Tests;

[TestClass]
public sealed class PlaybackClockTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Song = TimeSpan.FromMinutes(3);

    [TestMethod]
    public void PlayingPositionAdvancesWithTheRateAndStopsAtTheEnd()
    {
        Assert.AreEqual(TimeSpan.FromSeconds(30), Advance(10, TimeSpan.FromSeconds(10), rate: 2));
        Assert.AreEqual(Song, Advance(170, TimeSpan.FromSeconds(60)));
    }

    [TestMethod]
    public void PausedOrImplausibleTimestampsKeepTheReportedPosition()
    {
        Assert.AreEqual(TimeSpan.FromSeconds(10), Advance(10, TimeSpan.FromSeconds(10), playing: false));
        Assert.AreEqual(TimeSpan.FromSeconds(10), Advance(10, TimeSpan.FromDays(365 * 400)));
        Assert.AreEqual(TimeSpan.FromSeconds(10), Advance(10, TimeSpan.FromSeconds(-5)));
    }

    [TestMethod]
    public void LiveTrackMovesOnlyWhilePlayingAndNeverPastTheEnd()
    {
        var playing = new LiveTrack(MediaTrack.Empty with { IsPlaying = true, Position = TimeSpan.FromSeconds(10), Duration = Song });
        Assert.AreEqual(TimeSpan.FromSeconds(25), playing.PositionAfter(TimeSpan.FromSeconds(15)));
        Assert.AreEqual(Song, playing.PositionAfter(TimeSpan.FromHours(1)));
        var paused = new LiveTrack(playing.Track with { IsPlaying = false });
        Assert.AreEqual(TimeSpan.FromSeconds(10), paused.PositionAfter(TimeSpan.FromSeconds(15)));
    }

    private static TimeSpan Advance(double position, TimeSpan age, bool playing = true, double rate = 1) =>
        PlaybackClock.Advance(TimeSpan.FromSeconds(position), Song, Now - age, Now, playing, rate);
}
