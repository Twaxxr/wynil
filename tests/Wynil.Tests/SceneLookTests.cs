using Wynil.Core.Configuration;

namespace Wynil.Tests;

[TestClass]
public sealed class SceneLookTests
{
    [TestMethod]
    public void ApplyingALookKeepsPerformanceLayoutAndMonitorSettings()
    {
        var scene = new WallpaperSettings { TargetFps = 30, LowPowerMode = true, SelectedMonitor = "X", SceneScale = .7, Mirrored = true, TransitionSeconds = 2, CustomDeskImagePath = "mine.png" };
        var look = LookCatalog.BuiltIn.Single(item => item.Name == "Luxury Marble");

        look.ApplyTo(scene);

        Assert.AreEqual(DeskMaterial.DarkMarble, scene.DeskMaterial);
        Assert.AreEqual(DeckFinish.Graphite, scene.DeckFinish);
        Assert.IsTrue(look.Matches(scene));
        Assert.AreEqual(30, scene.TargetFps);
        Assert.IsTrue(scene.LowPowerMode && scene.Mirrored);
        Assert.AreEqual("X", scene.SelectedMonitor);
        Assert.AreEqual(.7, scene.SceneScale);
        Assert.AreEqual(2d, scene.TransitionSeconds);
        Assert.AreEqual("mine.png", scene.CustomDeskImagePath);
    }

    [TestMethod]
    public void TheDefaultSceneIsTheFirstBuiltInLook() =>
        Assert.IsTrue(LookCatalog.BuiltIn[0].Matches(new WallpaperSettings()));

    [TestMethod]
    public void NextGoesThroughEveryLookAndStartsAgain()
    {
        var options = new AppOptions();
        var seen = new List<string>();
        for (var step = 0; step < LookCatalog.BuiltIn.Count; step++)
        {
            var look = LookCatalog.Next(options);
            look.ApplyTo(options.Scene);
            seen.Add(look.Name);
        }
        CollectionAssert.AreEquivalent(LookCatalog.BuiltIn.Select(look => look.Name).ToArray(), seen);
    }

    [TestMethod]
    public void SavingReplacesAnOwnLookButNeverABuiltInOne()
    {
        var options = new AppOptions();
        Assert.IsTrue(LookCatalog.TrySave(options, " Evening "));
        options.Scene.VinylStyle = VinylStyle.Cobalt;
        Assert.IsTrue(LookCatalog.TrySave(options, "evening"));
        Assert.IsFalse(LookCatalog.TrySave(options, "minimal"));
        Assert.IsFalse(LookCatalog.TrySave(options, "  "));

        Assert.HasCount(1, options.Looks);
        Assert.AreEqual(VinylStyle.Cobalt, LookCatalog.Find(options, "EVENING")!.Vinyl);
    }

    [TestMethod]
    public void SurpriseNeverNeedsAnImageAndAlwaysChangesSomething()
    {
        var random = new Random(7);
        var scene = new WallpaperSettings();
        for (var attempt = 0; attempt < 200; attempt++)
        {
            var look = LookCatalog.Surprise(random, scene);
            Assert.AreNotEqual(DeskMaterial.CustomImage, look.Desk);
            Assert.AreNotEqual(AlbumSleeveStyle.NoSleeve, look.Sleeve);
            Assert.IsFalse(look.Desk == scene.DeskMaterial && look.Vinyl == scene.VinylStyle);
            look.ApplyTo(scene);
            Assert.IsEmpty(WallpaperSettingsValidator.ValidateAndNormalize(scene));
        }
    }

    [TestMethod]
    [DataRow(7 * 60, 19 * 60, 12, true)]
    [DataRow(7 * 60, 19 * 60, 19, false)]
    [DataRow(7 * 60, 19 * 60, 3, false)]
    [DataRow(22 * 60, 6 * 60, 23, true)]
    [DataRow(22 * 60, 6 * 60, 12, false)]
    public void ScheduleAlsoWorksAcrossMidnight(int day, int night, int hour, bool expected) =>
        Assert.AreEqual(expected, new ScheduleOptions { DayStartsAt = day, NightStartsAt = night }.IsDay(TimeSpan.FromHours(hour)));
}
