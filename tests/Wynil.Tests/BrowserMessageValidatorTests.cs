using Wynil.Media;

namespace Wynil.Tests;

[TestClass]
public sealed class BrowserMessageValidatorTests
{
    [TestMethod]
    public void ValidMessageIsSanitizedAndConverted()
    {
        var valid = BrowserMessageValidator.TryCreateTrack(new BrowserMediaMessage
        {
            Title = "A\0 Song",
            Artist = "Artist",
            IsPlaying = true,
            DurationSeconds = 200
        }, out var track);

        Assert.IsTrue(valid);
        Assert.AreEqual("A Song", track.Title);
        Assert.IsTrue(track.IsPlaying);
    }

    [TestMethod]
    public void OversizedArtworkIsRejected()
    {
        var valid = BrowserMessageValidator.TryCreateTrack(new BrowserMediaMessage
        {
            Title = "Song",
            ArtworkDataUrl = new string('x', BrowserMessageValidator.MaximumMessageBytes + 1)
        }, out _);
        Assert.IsFalse(valid);
    }

    [TestMethod]
    [DataRow("data:image/png;base64,iVBORw0KGgoAAAA=", true)]
    [DataRow("data:image/png;base64,PHN2Zz48L3N2Zz4=", false)]
    [DataRow("data:text/html;base64,iVBORw0KGgoAAAA=", false)]
    [DataRow("data:image/png;base64,***", false)]
    [DataRow("https://example.com/cover.png", false)]
    [DataRow(null, false)]
    public void ArtworkMustBeARealImage(string? dataUrl, bool expected) =>
        Assert.AreEqual(expected, BrowserMessageValidator.TryDecodeArtwork(dataUrl, out _));
}
