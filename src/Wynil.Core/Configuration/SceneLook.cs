namespace Wynil.Core.Configuration;

/// <summary>
/// The decorative part of the scene under a name. Applying a look never touches performance,
/// monitor or layout settings: those belong to the computer, not to the style.
/// </summary>
public sealed record SceneLook
{
    public string Name { get; init; } = string.Empty;
    public DeskMaterial Desk { get; init; } = DeskMaterial.WarmWalnut;
    public string? DeskImagePath { get; init; }
    public DeckFinish Deck { get; init; } = DeckFinish.Cream;
    public VinylStyle Vinyl { get; init; } = VinylStyle.ClassicBlack;
    public AlbumSleeveStyle Sleeve { get; init; } = AlbumSleeveStyle.Automatic;
    public LightMood Light { get; init; } = LightMood.Daylight;
    public bool Ambient { get; init; } = true;
    public double AmbientIntensity { get; init; } = .6;
    public bool Grain { get; init; } = true;
    public double GrainIntensity { get; init; } = .2;
    public bool Dust { get; init; } = true;
    public double DustIntensity { get; init; } = .35;

    public static SceneLook From(string name, WallpaperSettings scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return new SceneLook
        {
            Name = name, Desk = scene.DeskMaterial, DeskImagePath = scene.DeskMaterial == DeskMaterial.CustomImage ? scene.CustomDeskImagePath : null,
            Deck = scene.DeckFinish, Vinyl = scene.VinylStyle, Sleeve = scene.AlbumSleeveStyle, Light = scene.LightMood,
            Ambient = scene.ArtworkAmbientLightingEnabled, AmbientIntensity = scene.AmbientLightingIntensity,
            Grain = scene.FilmGrainEnabled, GrainIntensity = scene.FilmGrainIntensity,
            Dust = scene.DustParticlesEnabled, DustIntensity = scene.DustIntensity
        };
    }

    public void ApplyTo(WallpaperSettings scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        scene.DeskMaterial = Desk;
        if (DeskImagePath is not null) scene.CustomDeskImagePath = DeskImagePath;
        scene.DeckFinish = Deck; scene.VinylStyle = Vinyl; scene.AlbumSleeveStyle = Sleeve; scene.LightMood = Light;
        scene.ArtworkAmbientLightingEnabled = Ambient; scene.AmbientLightingIntensity = AmbientIntensity;
        scene.FilmGrainEnabled = Grain; scene.FilmGrainIntensity = GrainIntensity;
        scene.DustParticlesEnabled = Dust; scene.DustIntensity = DustIntensity;
    }

    public bool Matches(WallpaperSettings scene) => From(Name, scene) == this;
}

public static class LookCatalog
{
    public const int MaximumNameLength = 40;

    public static IReadOnlyList<SceneLook> BuiltIn { get; } =
    [
        new() { Name = "Warm Walnut" },
        new() { Name = "Midnight Black", Desk = DeskMaterial.BlackWood, Deck = DeckFinish.Midnight, Sleeve = AlbumSleeveStyle.BlackLuxury, Light = LightMood.Lamp, Dust = false, GrainIntensity = .12, AmbientIntensity = .7 },
        new() { Name = "White Studio", Desk = DeskMaterial.WhiteStudio, Deck = DeckFinish.Silver, Sleeve = AlbumSleeveStyle.WhiteMinimal, Grain = false, Dust = false, AmbientIntensity = .35 },
        new() { Name = "Vintage Vinyl", Desk = DeskMaterial.DarkWalnut, Deck = DeckFinish.Walnut, Vinyl = VinylStyle.Amber, Sleeve = AlbumSleeveStyle.VintageVinyl, Light = LightMood.GoldenHour, GrainIntensity = .28, AmbientIntensity = .55 },
        new() { Name = "Luxury Marble", Desk = DeskMaterial.DarkMarble, Deck = DeckFinish.Graphite, Sleeve = AlbumSleeveStyle.BlackLuxury, Dust = false, GrainIntensity = .1, AmbientIntensity = .7 },
        new() { Name = "Cozy Desk", Desk = DeskMaterial.NaturalOak, Sleeve = AlbumSleeveStyle.ArtworkAdaptive, Light = LightMood.GoldenHour, GrainIntensity = .16, AmbientIntensity = .72 },
        new() { Name = "Minimal", Desk = DeskMaterial.LightMarble, Deck = DeckFinish.Silver, Vinyl = VinylStyle.Ivory, Sleeve = AlbumSleeveStyle.OriginalArtwork, Grain = false, Dust = false, AmbientIntensity = .25 },
        new() { Name = "Artwork Adaptive", Desk = DeskMaterial.BlackWood, Deck = DeckFinish.Graphite, Vinyl = VinylStyle.ArtworkTinted, Sleeve = AlbumSleeveStyle.ArtworkAdaptive, Dust = false, GrainIntensity = .12, AmbientIntensity = .85 }
    ];

    public static SceneLook? Find(AppOptions options, string? name)
    {
        ArgumentNullException.ThrowIfNull(options);
        return All(options).FirstOrDefault(look => string.Equals(look.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    public static IEnumerable<SceneLook> All(AppOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.Looks.Concat(BuiltIn);
    }

    /// <summary>The look after the one on screen, or the first one when the scene matches none.</summary>
    public static SceneLook Next(AppOptions options)
    {
        var looks = All(options).ToArray();
        return looks[(Array.FindIndex(looks, look => look.Matches(options.Scene)) + 1) % looks.Length];
    }

    /// <summary>Saves the scene under a name. Saving an existing own name replaces it; built-in names are taken.</summary>
    public static bool TrySave(AppOptions options, string name)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(name);
        name = name.Trim();
        if (name.Length is 0 or > MaximumNameLength || BuiltIn.Any(look => string.Equals(look.Name, name, StringComparison.OrdinalIgnoreCase))) return false;
        var look = SceneLook.From(name, options.Scene);
        var index = options.Looks.FindIndex(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
        if (index >= 0) options.Looks[index] = look; else options.Looks.Insert(0, look);
        return true;
    }

    /// <summary>A random combination that stays readable: materials change, intensities keep to a pleasant range.</summary>
    public static SceneLook Surprise(Random random, WallpaperSettings current)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(current);
        SceneLook look;
        do
        {
            look = new SceneLook
            {
                Name = "Surprise",
                Desk = Pick(random, DeskMaterial.CustomImage),
                Deck = Pick<DeckFinish>(random), Vinyl = Pick<VinylStyle>(random),
                Sleeve = Pick(random, AlbumSleeveStyle.NoSleeve), Light = Pick<LightMood>(random),
                AmbientIntensity = Math.Round(.4 + random.NextDouble() * .5, 2),
                Grain = random.Next(3) > 0, GrainIntensity = .15, Dust = random.Next(2) > 0
            };
        }
        while (look.Desk == current.DeskMaterial && look.Vinyl == current.VinylStyle);
        return look;
    }

    private static T Pick<T>(Random random, params T[] except) where T : struct, Enum
    {
        var values = Enum.GetValues<T>().Except(except).ToArray();
        return values[random.Next(values.Length)];
    }
}
