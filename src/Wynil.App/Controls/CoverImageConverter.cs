using System.Globalization;
using System.IO;
using System.Windows.Data;
using System.Windows.Media.Imaging;

namespace Wynil.App.Controls;

/// <summary>Loads a cached cover at thumbnail size. Covers are trimmed from the cache over time, so a missing file is normal.</summary>
public sealed class CoverImageConverter : IValueConverter
{
    private const int Capacity = 200;
    private static readonly Dictionary<string, BitmapSource?> Cache = [];

    public static BitmapSource? Load(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (Cache.TryGetValue(path, out var known)) return known;
        BitmapImage? image = null;
        try
        {
            if (File.Exists(path))
            {
                image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = 160;
                image.UriSource = new Uri(path);
                image.EndInit();
                image.Freeze();
            }
        }
        catch (Exception exception) when (exception is NotSupportedException or IOException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            image = null;
        }
        if (Cache.Count >= Capacity) Cache.Clear();
        return Cache[path] = image;
    }

    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture) => Load(value as string);
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
