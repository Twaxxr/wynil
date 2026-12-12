using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Wynil.Core.Configuration;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace Wynil.App.Controls;

/// <summary>Paints a material the way the scene does. The colours mirror style.css.</summary>
public sealed class SwatchConverter : IValueConverter
{
    private static readonly Dictionary<object, Brush> Cache = [];

    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is null) return null;
        if (Cache.TryGetValue(value, out var known)) return known;
        var brush = Create(value);
        brush.Freeze();
        return Cache[value] = brush;
    }

    private static Brush Create(object value) => value switch
    {
        DeskMaterial.CustomImage => Gradient("#8A8F98", "#4B4F57"),
        DeskMaterial desk => Image($"Desk{desk}.jpg"),
        DeckFinish.Cream => Gradient("#DBD2BD", "#A9A18E"),
        DeckFinish.Graphite => Gradient("#4A4C4F", "#26282A"),
        DeckFinish.Silver => Gradient("#ECEEF0", "#A9ADB1"),
        DeckFinish.Walnut => Image("DeskDarkWalnut.jpg"),
        DeckFinish.Midnight => Gradient("#2B3246", "#0D1018"),
        VinylStyle.ArtworkTinted => new LinearGradientBrush([new(Parse("#E0523F"), 0), new(Parse("#D9A021"), .33), new(Parse("#2F9E78"), .66), new(Parse("#3E62D9"), 1)], 45),
        VinylStyle.Crimson => Solid("#C4242F"),
        VinylStyle.Cobalt => Solid("#2E5BD6"),
        VinylStyle.Emerald => Solid("#159463"),
        VinylStyle.Amber => Solid("#DB8418"),
        VinylStyle.Ivory => Solid("#EFE6D2"),
        AlbumSleeveStyle.Automatic => Gradient("#34302D", "#0C0C0C"),
        AlbumSleeveStyle.OriginalArtwork => new RadialGradientBrush([new(Parse("#E3A25F"), 0), new(Parse("#6B2F49"), .55), new(Parse("#181623"), 1)]) { GradientOrigin = new(.3, .28), Center = new(.4, .4), RadiusX = .9, RadiusY = .9 },
        AlbumSleeveStyle.NoSleeve => Brushes.Transparent.Clone(),
        AlbumSleeveStyle sleeve => Image($"Sleeve{sleeve}.jpg"),
        LightMood.GoldenHour => Gradient("#5CFFA640", "#4D260A1C"),
        LightMood.Lamp => new RadialGradientBrush([new(Parse("#12FFBA68"), 0), new(Parse("#4D09080C"), .55), new(Parse("#A004050C"), 1)]) { RadiusX = .7, RadiusY = .95 },
        _ => Brushes.Transparent.Clone()
    };

    private static Color Parse(string color) => (Color)ColorConverter.ConvertFromString(color);
    private static SolidColorBrush Solid(string color) => new(Parse(color));
    private static LinearGradientBrush Gradient(string from, string to) => new(Parse(from), Parse(to), 45);
    private static ImageBrush Image(string file) => new(new BitmapImage(new Uri($"pack://application:,,,/Wynil.App;component/Assets/Thumbs/{file}"))) { Stretch = Stretch.UniformToFill };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
