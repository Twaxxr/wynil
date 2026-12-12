using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Wynil.App.Controls;
using Wynil.Core.Artwork;
using Wynil.Core.Configuration;
using Color = System.Windows.Media.Color;

namespace Wynil.App;

/// <summary>Chooses the dark or light panel and takes the accent from the album cover.</summary>
internal static class ThemeManager
{
    private const double DefaultHue = 36;
    private static ResourceDictionary? _palette;

    public static bool IsDark { get; private set; } = true;
    public static event EventHandler? Changed;

    public static void Apply(InterfaceOptions options, string? artworkPath)
    {
        var dark = options.Theme switch { InterfaceTheme.Dark => true, InterfaceTheme.Light => false, _ => WindowsUsesDarkApps() };
        var resources = System.Windows.Application.Current.Resources;
        if (_palette is null || dark != IsDark)
        {
            IsDark = dark;
            _palette = new ResourceDictionary { Source = new Uri($"/Wynil.App;component/Themes/{(dark ? "Dark" : "Light")}.xaml", UriKind.Relative) };
            resources.MergedDictionaries[0] = _palette;
            Changed?.Invoke(null, EventArgs.Empty);
        }

        var hue = options.AccentFromCover ? CoverHue(artworkPath) : null;
        var panel = ((SolidColorBrush)_palette["PanelBrush"]).Color;
        var background = new Rgb(panel.R, panel.G, panel.B);
        // Surfaces and lamps need 3:1 against the panel, text needs 4.5:1.
        var accent = CoverPalette.Readable(hue ?? DefaultHue, hue is null ? .8 : .62, background, dark ? 5 : 3);
        var ink = new Rgb(0x16, 0x14, 0x10);
        var paper = new Rgb(255, 255, 255);
        Set("AccentBrush", accent);
        Set("AccentTextBrush", CoverPalette.Readable(hue ?? DefaultHue, hue is null ? .8 : .62, background, 4.6));
        Set("OnAccentBrush", CoverPalette.Contrast(accent, ink) >= CoverPalette.Contrast(accent, paper) ? ink : paper);

        void Set(string key, Rgb color)
        {
            var brush = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
            brush.Freeze();
            resources[key] = brush;
        }
    }

    private static double? CoverHue(string? path)
    {
        if (CoverImageConverter.Load(path) is not { } image) return null;
        var pixels = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var stride = pixels.PixelWidth * 4;
        var bytes = new byte[stride * pixels.PixelHeight];
        pixels.CopyPixels(bytes, stride, 0);
        return CoverPalette.DominantHue(bytes);
    }

    private static bool WindowsUsesDarkApps() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;
}
