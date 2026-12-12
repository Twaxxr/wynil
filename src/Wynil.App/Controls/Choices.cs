using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Data;
using Wynil.Core.Configuration;
using Wynil.Core.Runtime;

namespace Wynil.App.Controls;

public enum DisplayMode { EveryDisplay, OneDisplay, Stretched }

public enum PlayerRule { Automatic, Preferred, Ignored }

/// <summary>The options offered by the pickers, in display order.</summary>
public static class Choices
{
    public static IReadOnlyList<DeskMaterial> Desks { get; } = Enum.GetValues<DeskMaterial>();
    public static IReadOnlyList<DeckFinish> Decks { get; } = Enum.GetValues<DeckFinish>();
    public static IReadOnlyList<VinylStyle> Vinyls { get; } = Enum.GetValues<VinylStyle>();
    public static IReadOnlyList<AlbumSleeveStyle> Sleeves { get; } = Enum.GetValues<AlbumSleeveStyle>();
    public static IReadOnlyList<LightMood> Lights { get; } = Enum.GetValues<LightMood>();
    public static IReadOnlyList<RenderQuality> Qualities { get; } = Enum.GetValues<RenderQuality>();
    public static IReadOnlyList<InterfaceTheme> Themes { get; } = Enum.GetValues<InterfaceTheme>();
    public static IReadOnlyList<DisplayMode> Displays { get; } = Enum.GetValues<DisplayMode>();
    public static IReadOnlyList<PlayerRule> PlayerRules { get; } = Enum.GetValues<PlayerRule>();
    public static IReadOnlyList<int> FrameRates { get; } = [30, 60];
    public static IReadOnlyList<bool> SleeveSides { get; } = [false, true];

    /// <summary>Every half hour, in minutes after midnight.</summary>
    public static IReadOnlyList<int> Times { get; } = [.. Enumerable.Range(0, 48).Select(index => index * 30)];
}

public sealed partial class LabelConverter : IValueConverter
{
    public static string Label(object? value) => value switch
    {
        DeskMaterial.CustomImage => "My image",
        VinylStyle.ClassicBlack => "Black",
        VinylStyle.ArtworkTinted => "Cover",
        AlbumSleeveStyle.OriginalArtwork => "Cover only",
        AlbumSleeveStyle.ArtworkAdaptive => "Cover colours",
        AlbumSleeveStyle.SpotifyInspired => "Green label",
        LightMood.Lamp => "Desk lamp",
        InterfaceTheme.System => "Auto",
        PlayerRule.Automatic => "Auto",
        PlayerRule.Preferred => "Prefer",
        PlayerRule.Ignored => "Ignore",
        SleepMode.EndOfSong => "At the end of this song",
        SleepMode mode and not SleepMode.Off => $"In {mode.ToString()[7..]} minutes",
        ShortcutAction.ToggleWallpaper => "Start or stop the wallpaper",
        ShortcutAction.PlayPause => "Play or pause",
        ShortcutAction.NextTrack => "Next song",
        ShortcutAction.PreviousTrack => "Previous song",
        ShortcutAction.MiniPlayer => "Mini player",
        ShortcutAction.OpenWynil => "Open Wynil",
        int framesPerSecond => $"{framesPerSecond} fps",
        bool mirrored => mirrored ? "Right" : "Left",
        Enum name => Sentence(name.ToString()),
        _ => value?.ToString() ?? string.Empty
    };

    private static string Sentence(string name)
    {
        var words = WordStart().Replace(name, " $1");
        return words[..1] + words[1..].ToLowerInvariant();
    }

    [GeneratedRegex("(?<!^)([A-Z])")]
    private static partial Regex WordStart();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => Label(value);
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Minutes after midnight in the clock format of Windows.</summary>
public sealed class TimeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        DateTime.Today.AddMinutes(value is int minutes ? minutes : 0).ToString("t", CultureInfo.CurrentCulture);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
