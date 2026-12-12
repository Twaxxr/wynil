namespace Wynil.Core.Artwork;

public readonly record struct Rgb(byte R, byte G, byte B);

/// <summary>
/// The most characteristic colour of a cover, for the settings window. The scene does the same in
/// palette.ts; both let pixels vote for a hue, because averaging turns nearly every cover brown.
/// </summary>
public static class CoverPalette
{
    /// <param name="pixels">Rows of B, G, R, A bytes.</param>
    /// <returns>Hue in degrees, or null for a black-and-white cover.</returns>
    public static double? DominantHue(ReadOnlySpan<byte> pixels)
    {
        Span<double> weights = stackalloc double[24];
        Span<double> hues = stackalloc double[24];
        var count = 0;
        for (var index = 0; index + 3 < pixels.Length; index += 4)
        {
            if (pixels[index + 3] < 128) continue;
            count++;
            var (hue, saturation, lightness) = ToHsl(new(pixels[index + 2], pixels[index + 1], pixels[index]));
            var weight = saturation * saturation * Math.Sqrt(1 - Math.Abs(2 * lightness - 1));
            if (weight < .02) continue;
            var bin = (int)(hue / 15) % 24;
            weights[bin] += weight;
            hues[bin] += hue * weight;
        }
        var best = 0;
        for (var bin = 1; bin < 24; bin++) if (weights[bin] > weights[best]) best = bin;
        return count == 0 || weights[best] / count < .01 ? null : hues[best] / weights[best];
    }

    /// <summary>Darkens or lightens the hue until it reaches the contrast ratio against the background.</summary>
    public static Rgb Readable(double hue, double saturation, Rgb background, double ratio)
    {
        var darkBackground = Luminance(background) < .18;
        for (var step = 0; step <= 40; step++)
        {
            var color = FromHsl(hue, saturation, darkBackground ? .5 + step * .0125 : .5 - step * .0125);
            if (Contrast(color, background) >= ratio) return color;
        }
        return darkBackground ? new(255, 255, 255) : new(0, 0, 0);
    }

    public static double Contrast(Rgb first, Rgb second)
    {
        var (a, b) = (Luminance(first), Luminance(second));
        return (Math.Max(a, b) + .05) / (Math.Min(a, b) + .05);
    }

    private static double Luminance(Rgb color)
    {
        return .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
        static double Linear(byte channel) { var value = channel / 255d; return value <= .04045 ? value / 12.92 : Math.Pow((value + .055) / 1.055, 2.4); }
    }

    private static (double Hue, double Saturation, double Lightness) ToHsl(Rgb color)
    {
        double r = color.R / 255d, g = color.G / 255d, b = color.B / 255d;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), delta = max - min, lightness = (max + min) / 2;
        if (delta == 0) return (0, 0, lightness);
        var hue = max == r ? (g - b) / delta % 6 : max == g ? (b - r) / delta + 2 : (r - g) / delta + 4;
        return ((hue * 60 + 360) % 360, delta / (1 - Math.Abs(2 * lightness - 1)), lightness);
    }

    public static Rgb FromHsl(double hue, double saturation, double lightness)
    {
        var amplitude = saturation * Math.Min(lightness, 1 - lightness);
        return new(Channel(0), Channel(8), Channel(4));
        byte Channel(double offset)
        {
            var k = (offset + hue / 30) % 12;
            return (byte)Math.Round(255 * (lightness - amplitude * Math.Max(-1, Math.Min(k - 3, Math.Min(9 - k, 1)))));
        }
    }
}
