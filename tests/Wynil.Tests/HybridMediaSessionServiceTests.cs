using Wynil.Core.Models;
using Wynil.Media;

namespace Wynil.Tests;

[TestClass]
public sealed class HybridMediaSessionServiceTests
{
    private static readonly MediaTrack Playing = MediaTrack.Empty with { Title = "Song", IsPlaying = true };
    private static readonly MediaTrack Paused = Playing with { IsPlaying = false };

    [TestMethod]
    public void BrowserIsUsedOnlyWhenWindowsHasNothingPlaying()
    {
        Assert.IsFalse(HybridMediaSessionService.PreferFallback(Playing, Playing));
        Assert.IsTrue(HybridMediaSessionService.PreferFallback(Paused, Playing));
        Assert.IsFalse(HybridMediaSessionService.PreferFallback(Paused, Paused));
        Assert.IsTrue(HybridMediaSessionService.PreferFallback(MediaTrack.Empty, Paused));
        Assert.IsFalse(HybridMediaSessionService.PreferFallback(MediaTrack.Empty, MediaTrack.Empty));
    }
}
