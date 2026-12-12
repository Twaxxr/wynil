using Wynil.Core.Artwork;
using Wynil.Core.Configuration;
using Wynil.Core.Models;
using Wynil.Core.Runtime;

namespace Wynil.Tests;

[TestClass]
public sealed class SleepTimerTests
{
    private static readonly MediaTrack First = MediaTrack.Empty with { Title = "One", IsPlaying = true };

    [TestMethod]
    public void ItExpiresOnceAfterTheChosenTime()
    {
        var time = new ManualTime();
        var timer = new SleepTimer(time);
        Assert.IsFalse(timer.Expired(First));
        timer.Set(SleepMode.Minutes15, First);
        time.Advance(14 * 60);
        Assert.IsFalse(timer.Expired(First));
        Assert.AreEqual(TimeSpan.FromMinutes(1), timer.Remaining);
        time.Advance(61);
        Assert.IsTrue(timer.Expired(First));
        Assert.IsFalse(timer.Expired(First));
        Assert.AreEqual(SleepMode.Off, timer.Mode);
    }

    [TestMethod]
    public void EndOfSongWaitsForAnotherSongAndIgnoresALateCover()
    {
        var timer = new SleepTimer(new ManualTime());
        timer.Set(SleepMode.EndOfSong, First);
        Assert.IsFalse(timer.Expired(First with { ArtworkPath = "late.png", Duration = TimeSpan.FromMinutes(3) }));
        Assert.IsTrue(timer.Expired(First with { Title = "Two" }));
    }
}

[TestClass]
public sealed class ShortcutTests
{
    [TestMethod]
    [DataRow("ctrl + alt + w", "Ctrl+Alt+W")]
    [DataRow("Shift+Ctrl+Right", "Ctrl+Shift+Right")]
    [DataRow("Win+F9", "Win+F9")]
    public void ReadableTextIsNormalized(string text, string expected)
    {
        Assert.IsTrue(Shortcut.TryParse(text, out var shortcut));
        Assert.AreEqual(expected, shortcut.ToString());
    }

    [TestMethod]
    [DataRow("")]
    [DataRow(null)]
    [DataRow("W")]
    [DataRow("Ctrl+C")]
    [DataRow("F5")]
    [DataRow("Ctrl+Alt+")]
    [DataRow("Ctrl+Alt+Enter")]
    [DataRow("Ctrl+6+W")]
    public void CombinationsThatWouldDisturbOtherProgramsAreRefused(string? text) => Assert.IsFalse(Shortcut.TryParse(text, out _));
}

[TestClass]
public sealed class UndoHistoryTests
{
    [TestMethod]
    public void OneDragIsOneStepAndRedoEndsWithANewEdit()
    {
        var time = new ManualTime();
        var history = new UndoHistory("a", time);
        history.Record("b");
        time.Advance(.1);
        history.Record("c");
        time.Advance(2);
        history.Record("d");

        Assert.AreEqual("c", history.Undo());
        Assert.AreEqual("a", history.Undo());
        Assert.IsNull(history.Undo());
        Assert.AreEqual("c", history.Redo());
        history.Record("e");
        Assert.IsFalse(history.CanRedo);
        Assert.AreEqual("c", history.Undo());
    }

    [TestMethod]
    public void AutomaticChangesAreNotOfferedForUndo()
    {
        var history = new UndoHistory("a", new ManualTime());
        history.Rebase("night");
        Assert.IsFalse(history.CanUndo);
        history.Record("b");
        Assert.AreEqual("night", history.Undo());
    }
}

[TestClass]
public sealed class CoverPaletteTests
{
    [TestMethod]
    public void TheDominantColourWinsOverTheAverage()
    {
        // B, G, R, A: mostly grey, some strong blue, one red pixel.
        var pixels = Enumerable.Repeat(new byte[] { 120, 120, 120, 255 }, 60).Concat(Enumerable.Repeat(new byte[] { 230, 60, 20, 255 }, 30)).Append([10, 10, 240, 255]).SelectMany(pixel => pixel).ToArray();
        var hue = CoverPalette.DominantHue(pixels);
        Assert.IsNotNull(hue);
        Assert.IsTrue(hue is > 200 and < 250, $"hue {hue}");
    }

    [TestMethod]
    public void BlackAndWhiteCoversHaveNoColour() =>
        Assert.IsNull(CoverPalette.DominantHue(Enumerable.Repeat(new byte[] { 90, 90, 90, 255 }, 50).SelectMany(pixel => pixel).ToArray()));

    [TestMethod]
    public void EveryHueStaysReadableOnBothPanels()
    {
        foreach (var panel in new Rgb[] { new(0x1B, 0x1C, 0x1E), new(0xED, 0xEA, 0xE2) })
            for (var hue = 0; hue < 360; hue += 10)
                Assert.IsGreaterThanOrEqualTo(4.6, CoverPalette.Contrast(CoverPalette.Readable(hue, .62, panel, 4.6), panel));
    }
}
