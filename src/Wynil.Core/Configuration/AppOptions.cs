namespace Wynil.Core.Configuration;

public sealed class AppOptions
{
    public const int CurrentConfigurationVersion = 5;
    public int ConfigurationVersion { get; set; }
    public string ProductName { get; set; } = "Wynil";
    public bool DeveloperSimulationMode { get; set; }
    public GeneralOptions General { get; set; } = new();
    public WallpaperOptions Wallpaper { get; set; } = new();
    public AppearanceOptions Appearance { get; set; } = new();
    public AnimationOptions Animation { get; set; } = new();
    public MediaOptions Media { get; set; } = new();
    public PerformanceOptions Performance { get; set; } = new();
    public WallpaperSettings Scene { get; set; } = new();
    public InterfaceOptions Interface { get; set; } = new();
    public ScheduleOptions Schedule { get; set; } = new();
    public HistoryOptions History { get; set; } = new();
    /// <summary>Global keyboard shortcuts by action, such as "Ctrl+Alt+W". A missing action has no shortcut.</summary>
    public Dictionary<ShortcutAction, string> Shortcuts { get; set; } = [];
    /// <summary>Looks saved by the user. The built-in ones live in <see cref="LookCatalog"/>.</summary>
    public List<SceneLook> Looks { get; set; } = [];
}

public enum DeskMaterial
{
    WarmWalnut, DarkWalnut, NaturalOak, BlackWood, WhiteStudio, DarkMarble, LightMarble, CustomImage
}

public enum AlbumSleeveStyle
{
    Automatic, OriginalArtwork, MinimalModern, BlackLuxury, WhiteMinimal, VintageVinyl,
    ArtworkAdaptive, SpotifyInspired, NoSleeve
}

public enum VinylStyle
{
    ClassicBlack, ArtworkTinted, Crimson, Cobalt, Emerald, Amber, Ivory
}

public enum DeckFinish
{
    Cream, Graphite, Silver, Walnut, Midnight
}

public enum LightMood
{
    Daylight, GoldenHour, Lamp
}

public enum InterfaceTheme
{
    System, Dark, Light
}

public enum ShortcutAction
{
    ToggleWallpaper, PlayPause, NextTrack, PreviousTrack, NextLook, MiniPlayer, OpenWynil
}

public enum RenderQuality
{
    Low, Balanced, High
}

/// <summary>The single renderer configuration consumed by both preview and desktop hosts.</summary>
public sealed class WallpaperSettings
{
    public DeskMaterial DeskMaterial { get; set; } = DeskMaterial.WarmWalnut;
    public AlbumSleeveStyle AlbumSleeveStyle { get; set; } = AlbumSleeveStyle.Automatic;
    public string? CustomDeskImagePath { get; set; }
    public VinylStyle VinylStyle { get; set; } = VinylStyle.ClassicBlack;
    public DeckFinish DeckFinish { get; set; } = DeckFinish.Cream;
    public LightMood LightMood { get; set; } = LightMood.Daylight;
    /// <summary>Puts the turntable on the left and the sleeve on the right.</summary>
    public bool Mirrored { get; set; }
    public double SceneScale { get; set; } = 1;
    /// <summary>Horizontal shift in percent of the screen width, to keep desktop icons clear.</summary>
    public double SceneOffset { get; set; }
    public bool ShowClock { get; set; }
    public RenderQuality Quality { get; set; } = RenderQuality.High;
    public bool ShowPlaybackProgress { get; set; } = true;
    public bool AudioVisualizerEnabled { get; set; } = true;
    public bool FilmGrainEnabled { get; set; } = true;
    public bool DustParticlesEnabled { get; set; } = true;
    public bool MouseParallaxEnabled { get; set; } = true;
    public bool ArtworkAmbientLightingEnabled { get; set; } = true;
    public bool ShowSongInformation { get; set; } = true;
    public double FilmGrainIntensity { get; set; } = .2;
    public double DustIntensity { get; set; } = .35;
    public double ParallaxStrength { get; set; } = .25;
    public double AmbientLightingIntensity { get; set; } = .6;
    public double VinylSpeed { get; set; } = 1;
    public double TransitionSeconds { get; set; } = .8;
    public bool TonearmAnimation { get; set; } = true;
    public bool AudioReactiveEnabled { get; set; }
    public bool ReduceMotion { get; set; }
    public int TargetFps { get; set; } = 60;
    public bool PauseDuringFullscreenApps { get; set; } = true;
    public bool LowPowerMode { get; set; }
    public bool SpanAcrossMonitors { get; set; }
    public string SelectedMonitor { get; set; } = "All monitors";

    public WallpaperSettings Clone() => (WallpaperSettings)MemberwiseClone();
}

public static class WallpaperSettingsValidator
{
    public static IReadOnlyList<string> ValidateAndNormalize(WallpaperSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var errors = new List<string>();
        if (!Enum.IsDefined(settings.DeskMaterial)) { errors.Add("Unknown desk material."); settings.DeskMaterial = DeskMaterial.WarmWalnut; }
        if (!Enum.IsDefined(settings.AlbumSleeveStyle)) { errors.Add("Unknown album sleeve style."); settings.AlbumSleeveStyle = AlbumSleeveStyle.Automatic; }
        if (!Enum.IsDefined(settings.VinylStyle)) { errors.Add("Unknown vinyl style."); settings.VinylStyle = VinylStyle.ClassicBlack; }
        if (!Enum.IsDefined(settings.DeckFinish)) { errors.Add("Unknown turntable finish."); settings.DeckFinish = DeckFinish.Cream; }
        if (!Enum.IsDefined(settings.LightMood)) { errors.Add("Unknown light."); settings.LightMood = LightMood.Daylight; }
        if (!Enum.IsDefined(settings.Quality)) { errors.Add("Unknown rendering quality."); settings.Quality = RenderQuality.High; }
        if (string.IsNullOrWhiteSpace(settings.SelectedMonitor)) settings.SelectedMonitor = "All monitors";
        settings.FilmGrainIntensity = Clamp(settings.FilmGrainIntensity, 0, 1, nameof(settings.FilmGrainIntensity), errors);
        settings.DustIntensity = Clamp(settings.DustIntensity, 0, 1, nameof(settings.DustIntensity), errors);
        settings.ParallaxStrength = Clamp(settings.ParallaxStrength, 0, 2, nameof(settings.ParallaxStrength), errors);
        settings.AmbientLightingIntensity = Clamp(settings.AmbientLightingIntensity, 0, 1, nameof(settings.AmbientLightingIntensity), errors);
        settings.VinylSpeed = Clamp(settings.VinylSpeed, .25, 2, nameof(settings.VinylSpeed), errors);
        settings.SceneScale = Clamp(settings.SceneScale, .5, 1.1, nameof(settings.SceneScale), errors);
        settings.SceneOffset = Clamp(settings.SceneOffset, -20, 20, nameof(settings.SceneOffset), errors);
        settings.TransitionSeconds = Clamp(settings.TransitionSeconds, 0, 3, nameof(settings.TransitionSeconds), errors);
        if (settings.TargetFps is not (30 or 60)) { errors.Add("Target FPS must be 30 or 60."); settings.TargetFps = 60; }
        return errors;
    }

    private static double Clamp(double value, double min, double max, string name, List<string> errors)
    {
        if (!double.IsFinite(value) || value < min || value > max) errors.Add($"{name} was outside its supported range.");
        return double.IsFinite(value) ? Math.Clamp(value, min, max) : min;
    }
}

public sealed class GeneralOptions
{
    public bool StartWithWindows { get; set; }
    public bool MinimizeToTray { get; set; } = true;
    public bool StartWallpaperAutomatically { get; set; }
    public bool SpanAcrossMonitors { get; set; }
    public string SelectedMonitor { get; set; } = "All monitors";
    public bool PauseOnBattery { get; set; } = true;
    public bool PauseWhenLocked { get; set; } = true;
    public bool ResumeAutomatically { get; set; } = true;
}

public sealed class InterfaceOptions
{
    public InterfaceTheme Theme { get; set; } = InterfaceTheme.System;
    public bool AccentFromCover { get; set; } = true;
    /// <summary>Where the mini player was left, in screen units.</summary>
    public double? MiniPlayerLeft { get; set; }
    public double? MiniPlayerTop { get; set; }
}

/// <summary>Changes the look twice a day. Times are minutes after midnight, local time.</summary>
public sealed class ScheduleOptions
{
    public bool Enabled { get; set; }
    public string DayLook { get; set; } = "Cozy Desk";
    public string NightLook { get; set; } = "Midnight Black";
    public int DayStartsAt { get; set; } = 7 * 60;
    public int NightStartsAt { get; set; } = 19 * 60;
    /// <summary>The look the schedule applied last. It acts again only when the other period begins.</summary>
    public string AppliedLook { get; set; } = string.Empty;

    public bool IsDay(TimeSpan timeOfDay)
    {
        var minute = (int)timeOfDay.TotalMinutes;
        return DayStartsAt <= NightStartsAt
            ? minute >= DayStartsAt && minute < NightStartsAt
            : minute >= DayStartsAt || minute < NightStartsAt;
    }

    public string LookAt(TimeSpan timeOfDay) => IsDay(timeOfDay) ? DayLook : NightLook;
}

public sealed class HistoryOptions
{
    public bool Enabled { get; set; } = true;
}

public sealed class WallpaperOptions
{
    public string Mode { get; set; } = "Native";
    public int TargetFramesPerSecond { get; set; } = 60;
    public bool PauseForFullScreenApplications { get; set; } = true;
}

public sealed class AppearanceOptions
{
    public string SleeveStyle { get; set; } = "Automatic";
    public string DeskMaterial { get; set; } = "WarmWalnut";
    public double DeskBrightness { get; set; } = 1;
    public double ShadowIntensity { get; set; } = .8;
    public bool FilmGrain { get; set; } = true;
    public bool DustParticles { get; set; } = true;
    public bool MouseParallax { get; set; } = true;
    public bool ArtworkAmbientLighting { get; set; } = true;
    public bool ShowSongInformation { get; set; } = true;
}

public sealed class AnimationOptions
{
    public string Quality { get; set; } = "High";
    public double VinylSpeed { get; set; } = 1;
    public double TransitionSeconds { get; set; } = .8;
    public bool TonearmAnimation { get; set; } = true;
    public bool AudioReactive { get; set; }
    public bool ReduceMotion { get; set; }
    public double MouseParallaxStrength { get; set; } = 1;
}

public sealed class MediaOptions
{
    public string PreferredSource { get; set; } = string.Empty;
    public string[] IgnoredApplications { get; set; } = [];
    public int ArtworkCacheMegabytes { get; set; } = 128;
    public bool BrowserFallbackEnabled { get; set; } = true;
}

public sealed class PerformanceOptions
{
    public bool LowPowerMode { get; set; }
    public bool DisableEffectsOnBattery { get; set; } = true;
    public bool HardwareAcceleration { get; set; } = true;
}
