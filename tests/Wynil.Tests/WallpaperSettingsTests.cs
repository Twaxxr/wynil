using System.Text.Json;
using Wynil.Core.Configuration;

namespace Wynil.Tests;

[TestClass]
public sealed class WallpaperSettingsTests
{
    [TestMethod]
    public async Task LegacySettingsAreMigratedToAuthoritativeScene()
    {
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, """{"appearance":{"deskMaterial":"DarkOak","sleeveStyle":"Vintage Vinyl","filmGrain":false},"wallpaper":{"targetFramesPerSecond":30}}""");
            var options = await JsonConfigurationService.LoadAsync(path);
            Assert.AreEqual(AppOptions.CurrentConfigurationVersion, options.ConfigurationVersion);
            Assert.AreEqual(DeskMaterial.DarkWalnut, options.Scene.DeskMaterial);
            Assert.AreEqual(AlbumSleeveStyle.VintageVinyl, options.Scene.AlbumSleeveStyle);
            Assert.IsFalse(options.Scene.FilmGrainEnabled);
            Assert.AreEqual(30, options.Scene.TargetFps);
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public async Task AudioReactiveAnimationSettingIsMigratedToScene()
    {
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, """{"configurationVersion":2,"animation":{"audioReactive":true}}""");
            var options = await JsonConfigurationService.LoadAsync(path);
            Assert.AreEqual(AppOptions.CurrentConfigurationVersion, options.ConfigurationVersion);
            Assert.IsTrue(options.Scene.AudioReactiveEnabled);
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public async Task CorruptConfigurationFallsBackAndIsPreserved()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "settings.json");
        await File.WriteAllTextAsync(path, "{broken");
        try
        {
            var options = await JsonConfigurationService.LoadAsync(path);
            Assert.AreEqual(DeskMaterial.WarmWalnut, options.Scene.DeskMaterial);
            Assert.HasCount(1, Directory.GetFiles(directory, "settings.json.corrupt-*"));
        }
        finally { Directory.Delete(directory, true); }
    }

    [TestMethod]
    public void InvalidRendererValuesAreNormalized()
    {
        var settings = new WallpaperSettings { TargetFps = 17, DustIntensity = 8, ParallaxStrength = double.NaN };
        var errors = WallpaperSettingsValidator.ValidateAndNormalize(settings);
        Assert.HasCount(3, errors);
        Assert.AreEqual(60, settings.TargetFps);
        Assert.AreEqual(1, settings.DustIntensity);
        Assert.AreEqual(0, settings.ParallaxStrength);
    }

    [TestMethod]
    public async Task EnumMappingsRoundTripAsReadableJson()
    {
        var path = Path.GetTempFileName();
        try
        {
            var options = JsonConfigurationService.ResetToDefaults();
            options.Scene.DeskMaterial = DeskMaterial.DarkMarble;
            options.Scene.AlbumSleeveStyle = AlbumSleeveStyle.SpotifyInspired;
            await JsonConfigurationService.SaveAsync(path, options);
            var json = await File.ReadAllTextAsync(path);
            StringAssert.Contains(json, "DarkMarble");
            StringAssert.Contains(json, "SpotifyInspired");
            var restored = await JsonConfigurationService.LoadAsync(path);
            Assert.AreEqual(options.Scene.DeskMaterial, restored.Scene.DeskMaterial);
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public async Task SettingsFromVersionFourKeepTheirSceneAndGainTheNewOptions()
    {
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, """
                {"configurationVersion":4,"scene":{"deskMaterial":"LightMarble","targetFps":30},"looks":[null,{"name":""},{"name":"Mine","vinyl":"Amber"}],
                 "schedule":{"dayStartsAt":-5},"shortcuts":{"PlayPause":"Ctrl+Alt+P"}}
                """);
            var options = await JsonConfigurationService.LoadAsync(path);
            Assert.AreEqual(AppOptions.CurrentConfigurationVersion, options.ConfigurationVersion);
            Assert.AreEqual(DeskMaterial.LightMarble, options.Scene.DeskMaterial);
            Assert.AreEqual(DeckFinish.Cream, options.Scene.DeckFinish);
            Assert.AreEqual(1d, options.Scene.SceneScale);
            Assert.IsTrue(options.History.Enabled);
            Assert.AreEqual(0, options.Schedule.DayStartsAt);
            Assert.AreEqual(VinylStyle.Amber, options.Looks.Single().Vinyl);
            Assert.AreEqual("Ctrl+Alt+P", options.Shortcuts[ShortcutAction.PlayPause]);

            var copy = JsonConfigurationService.Clone(options);
            Assert.AreEqual(options.Looks[0], copy.Looks[0]);
            Assert.AreEqual(JsonConfigurationService.Snapshot(options), JsonConfigurationService.Snapshot(copy));
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public async Task AnimationQualityBecomesRenderQuality()
    {
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, """{"configurationVersion":3,"animation":{"quality":"Low"},"media":null}""");
            var options = await JsonConfigurationService.LoadAsync(path);
            Assert.AreEqual(RenderQuality.Low, options.Scene.Quality);
            Assert.IsNotNull(options.Media);
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public void SnapshotSeesEveryEditAndItsReversal()
    {
        var options = JsonConfigurationService.ResetToDefaults();
        var saved = JsonConfigurationService.Snapshot(options);
        options.Media.IgnoredApplications = ["Discord"];
        Assert.AreNotEqual(saved, JsonConfigurationService.Snapshot(options));
        Assert.AreEqual(saved, JsonConfigurationService.Snapshot(JsonConfigurationService.Parse(saved)));
    }

    [TestMethod]
    public async Task ImportingAnUnreadableFileFailsInsteadOfResetting()
    {
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, "{broken");
            await Assert.ThrowsAsync<JsonException>(() => JsonConfigurationService.ImportAsync(path));
        }
        finally { File.Delete(path); }
    }
}
