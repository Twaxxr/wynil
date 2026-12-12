using System.Text.Json;
using Wynil.Core.Configuration;
using Wynil.Core.Models;
using Wynil.Core.Rendering;

namespace Wynil.Tests;

[TestClass]
public sealed class RendererProtocolTests
{
    private static readonly MediaTrack Track = new("Title", "Artist", "Album", "Spotify", "spotify", @"C:\covers\a.img", true,
        TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(3), true, true, true);

    [TestMethod]
    public void FirstUpdateSendsEverythingAndLaterOnesOnlyTheDifference()
    {
        Assert.AreEqual("media.track media.playback media.timeline", Types(null, Track));
        Assert.AreEqual(string.Empty, Types(Track, Track));
        Assert.AreEqual("media.timeline", Types(Track, Track with { Position = TimeSpan.FromSeconds(20) }));
        Assert.AreEqual("media.playback media.timeline", Types(Track, Track with { IsPlaying = false }));
    }

    [TestMethod]
    public void LateArtworkKeepsTheSongKeySoTheRecordIsNotSwappedTwice()
    {
        var late = RendererProtocol.TrackMessages(Track with { ArtworkPath = null }, Track, path => path is null ? null : "https://covers/a.img");
        Assert.HasCount(1, late);
        var first = RendererProtocol.TrackMessages(null, Track with { ArtworkPath = null }, path => path);
        Assert.AreEqual(Payload(first[0]).GetProperty("songKey").GetString(), Payload(late[0]).GetProperty("songKey").GetString());
        Assert.AreEqual("https://covers/a.img", Payload(late[0]).GetProperty("artworkUrl").GetString());
    }

    [TestMethod]
    public void SettingsNeverExposeALocalPath()
    {
        var message = RendererProtocol.Settings(new WallpaperSettings { CustomDeskImagePath = @"C:\Users\someone\desk.jpg" }, _ => "https://desk/desk.jpg", "42");
        Assert.DoesNotContain("someone", message);
        using var document = JsonDocument.Parse(message);
        Assert.AreEqual("42", document.RootElement.GetProperty("requestId").GetString());
        Assert.AreEqual("https://desk/desk.jpg", Payload(message).GetProperty("customDeskImageUrl").GetString());
        Assert.AreEqual("ClassicBlack", Payload(message).GetProperty("vinylStyle").GetString());
    }

    [TestMethod]
    [DataRow("""{"command":"toggle"}""", true)]
    [DataRow("""{"command":"seek","seconds":61.5}""", true)]
    [DataRow("""{"command":"seek"}""", false)]
    [DataRow("""{"command":"seek","seconds":-1}""", false)]
    [DataRow("""{"command":"shutdown"}""", false)]
    [DataRow("""{"command":7}""", false)]
    [DataRow("[]", false)]
    public void OnlyKnownCommandsAreAccepted(string json, bool expected)
    {
        using var document = JsonDocument.Parse(json);
        Assert.AreEqual(expected, RendererCommands.TryParse(document.RootElement, out _));
    }

    private static string Types(MediaTrack? previous, MediaTrack current) =>
        string.Join(' ', RendererProtocol.TrackMessages(previous, current, path => path).Select(message => JsonDocument.Parse(message).RootElement.GetProperty("type").GetString()));

    private static JsonElement Payload(string message) => JsonDocument.Parse(message).RootElement.GetProperty("payload");
}
