using Wynil.Core.Models;

namespace Wynil.Tests;

[TestClass]
public sealed class ListeningHistoryTests
{
    private static MediaTrack Song(string title, bool playing = true, string? artwork = null) =>
        MediaTrack.Empty with { Title = title, Artist = "Artist " + title[0], SourceApplication = "Player", SourceId = "player", IsPlaying = playing, ArtworkPath = artwork };

    [TestMethod]
    public void SkippedSongsAreNotRemembered()
    {
        var time = new ManualTime();
        var history = new ListeningHistory(time);
        history.Update(Song("A"));
        time.Advance(5);
        history.Update(Song("B"));
        time.Advance(25);
        Assert.IsTrue(history.Update(Song("B")));

        Assert.HasCount(1, history.Songs);
        Assert.AreEqual("B", history.Songs[0].Title);
        Assert.AreEqual(25d, history.Songs[0].ListenedSeconds);
    }

    [TestMethod]
    public void PausedTimeDoesNotCountAndTheSongStaysOneEntry()
    {
        var time = new ManualTime();
        var history = new ListeningHistory(time);
        history.Update(Song("A"));
        time.Advance(15);
        history.Update(Song("A", playing: false));
        time.Advance(50);
        history.Update(Song("A"));
        time.Advance(15);
        history.Update(Song("A", artwork: "cover.png"));

        Assert.HasCount(1, history.Songs);
        Assert.AreEqual(30d, history.Songs[0].ListenedSeconds);
        Assert.AreEqual("cover.png", history.Songs[0].ArtworkPath);
    }

    [TestMethod]
    public void SleepingPcDoesNotListen()
    {
        var time = new ManualTime();
        var history = new ListeningHistory(time);
        history.Update(Song("A"));
        time.Advance(8 * 3600);
        history.Update(Song("A"));
        Assert.AreEqual(60d, history.Songs[0].ListenedSeconds);
    }

    [TestMethod]
    public void SummaryCountsTodayAndTheWeek()
    {
        var time = new ManualTime();
        var history = new ListeningHistory(time);
        Play("Old", 40);
        time.Advance(8 * 86400);
        Play("B", 30);
        time.Advance(86400);
        Play("C", 50);

        var summary = history.Summarize();
        Assert.AreEqual(TimeSpan.FromSeconds(50), summary.Today);
        Assert.AreEqual(TimeSpan.FromSeconds(80), summary.Week);
        Assert.AreEqual(2, summary.SongsThisWeek);
        Assert.AreEqual("Artist C", summary.TopArtist);

        void Play(string title, int seconds)
        {
            history.Update(Song(title));
            time.Advance(seconds);
            history.Update(MediaTrack.Empty);
        }
    }

    [TestMethod]
    public async Task ItSurvivesARestartAndADamagedFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"wynil-history-{Guid.NewGuid():N}.json");
        try
        {
            var time = new ManualTime();
            var history = new ListeningHistory(time);
            history.Update(Song("A"));
            time.Advance(30);
            history.Update(Song("A"));
            await history.SaveAsync(path);
            var loaded = new ListeningHistory(time);
            await loaded.LoadAsync(path);
            Assert.AreEqual(history.Songs[0], loaded.Songs[0]);

            await File.WriteAllTextAsync(path, "{ not json");
            var damaged = new ListeningHistory(time);
            await damaged.LoadAsync(path);
            Assert.IsEmpty(damaged.Songs);
        }
        finally { File.Delete(path); }
    }
}
