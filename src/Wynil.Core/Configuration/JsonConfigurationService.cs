using System.Text.Json;
using System.Text.Json.Serialization;
using Wynil.Core.Logging;

namespace Wynil.Core.Configuration;

public static class JsonConfigurationService
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true
    };

    static JsonConfigurationService() => SerializerOptions.Converters.Add(new JsonStringEnumConverter());

    /// <summary>Stable JSON text used to detect whether anything differs from the saved profile.</summary>
    public static string Snapshot(AppOptions options) => JsonSerializer.Serialize(options, SerializerOptions);

    /// <summary>Restores options from <see cref="Snapshot"/>.</summary>
    public static AppOptions Parse(string snapshot) => JsonSerializer.Deserialize<AppOptions>(snapshot, SerializerOptions)!;

    public static AppOptions Clone(AppOptions options) => Parse(Snapshot(options));

    public static async Task<AppOptions> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
        {
            var defaults = new AppOptions();
            MigrateAndNormalize(defaults);
            return defaults;
        }

        try
        {
            await using var stream = File.OpenRead(path);
            var options = await JsonSerializer.DeserializeAsync<AppOptions>(stream, SerializerOptions, cancellationToken)
                .ConfigureAwait(false) ?? new AppOptions();
            MigrateAndNormalize(options);
            AppLog.Write("settings.loaded", new { path, options.ConfigurationVersion });
            return options;
        }
        catch (JsonException)
        {
            var corruptPath = $"{path}.corrupt-{DateTime.UtcNow:yyyyMMddHHmmss}";
            File.Copy(path, corruptPath, true);
            AppLog.Write("settings.corrupt", new { path, corruptPath });
            var defaults = new AppOptions();
            MigrateAndNormalize(defaults);
            return defaults;
        }
    }

    public static async Task SaveAsync(string path, AppOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(options);
        MigrateAndNormalize(options);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
        await using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
        {
            await JsonSerializer.SerializeAsync(stream, options, SerializerOptions, cancellationToken).ConfigureAwait(false);
        }
        File.Move(temporaryPath, path, true);
        AppLog.Write("settings.saved", new { path, options.ConfigurationVersion });
    }

    public static Task ExportAsync(string path, AppOptions options, CancellationToken cancellationToken = default) =>
        SaveAsync(path, options, cancellationToken);

    /// <summary>Unlike <see cref="LoadAsync"/>, an unreadable file throws: importing it must not silently reset the profile.</summary>
    public static async Task<AppOptions> ImportAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        await using var stream = File.OpenRead(path);
        var options = await JsonSerializer.DeserializeAsync<AppOptions>(stream, SerializerOptions, cancellationToken).ConfigureAwait(false)
            ?? throw new JsonException("The file does not contain Wynil settings.");
        MigrateAndNormalize(options);
        return options;
    }

    public static AppOptions ResetToDefaults()
    {
        var defaults = new AppOptions();
        MigrateAndNormalize(defaults);
        return defaults;
    }

    private static void MigrateAndNormalize(AppOptions options)
    {
        options.General ??= new GeneralOptions();
        options.Wallpaper ??= new WallpaperOptions();
        options.Appearance ??= new AppearanceOptions();
        options.Animation ??= new AnimationOptions();
        options.Media ??= new MediaOptions();
        options.Performance ??= new PerformanceOptions();
        options.Scene ??= new WallpaperSettings();
        options.Interface ??= new InterfaceOptions();
        options.Schedule ??= new ScheduleOptions();
        options.History ??= new HistoryOptions();
        options.Shortcuts ??= [];
        options.Looks = [.. (options.Looks ?? []).Where(look => look is not null && !string.IsNullOrWhiteSpace(look.Name))];
        options.Schedule.DayStartsAt = Math.Clamp(options.Schedule.DayStartsAt, 0, 1439);
        options.Schedule.NightStartsAt = Math.Clamp(options.Schedule.NightStartsAt, 0, 1439);
        if (options.ConfigurationVersion < 2)
        {
            options.Scene.DeskMaterial = ParseDesk(options.Appearance.DeskMaterial);
            options.Scene.AlbumSleeveStyle = ParseSleeve(options.Appearance.SleeveStyle);
            options.Scene.FilmGrainEnabled = options.Appearance.FilmGrain;
            options.Scene.DustParticlesEnabled = options.Appearance.DustParticles;
            options.Scene.MouseParallaxEnabled = options.Appearance.MouseParallax;
            options.Scene.ArtworkAmbientLightingEnabled = options.Appearance.ArtworkAmbientLighting;
            options.Scene.ShowSongInformation = options.Appearance.ShowSongInformation;
            options.Scene.VinylSpeed = options.Animation.VinylSpeed;
            options.Scene.TransitionSeconds = options.Animation.TransitionSeconds;
            options.Scene.TonearmAnimation = options.Animation.TonearmAnimation;
            options.Scene.ReduceMotion = options.Animation.ReduceMotion;
            options.Scene.ParallaxStrength = options.Animation.MouseParallaxStrength;
            options.Scene.TargetFps = options.Wallpaper.TargetFramesPerSecond;
            options.Scene.PauseDuringFullscreenApps = options.Wallpaper.PauseForFullScreenApplications;
            options.Scene.LowPowerMode = options.Performance.LowPowerMode;
            options.Scene.SpanAcrossMonitors = options.General.SpanAcrossMonitors;
            options.Scene.SelectedMonitor = options.General.SelectedMonitor;
        }
        if (options.ConfigurationVersion < 3)
            options.Scene.AudioReactiveEnabled = options.Animation.AudioReactive;
        if (options.ConfigurationVersion < 4 && Enum.TryParse<RenderQuality>(options.Animation.Quality, true, out var quality))
            options.Scene.Quality = quality;
        options.Media.PreferredSource ??= string.Empty;
        options.Media.IgnoredApplications ??= [];
        options.Media.ArtworkCacheMegabytes = Math.Clamp(options.Media.ArtworkCacheMegabytes, 16, 4096);
        _ = WallpaperSettingsValidator.ValidateAndNormalize(options.Scene);
        options.ConfigurationVersion = AppOptions.CurrentConfigurationVersion;
    }

    private static DeskMaterial ParseDesk(string value) => value switch
    {
        "DarkOak" => DeskMaterial.DarkWalnut,
        "NaturalAsh" => DeskMaterial.NaturalOak,
        _ when Enum.TryParse<DeskMaterial>(value.Replace(" ", ""), true, out var parsed) => parsed,
        _ => DeskMaterial.WarmWalnut
    };

    private static AlbumSleeveStyle ParseSleeve(string value) =>
        Enum.TryParse<AlbumSleeveStyle>(value.Replace(" ", "").Replace("-", ""), true, out var parsed)
            ? parsed : AlbumSleeveStyle.Automatic;
}
