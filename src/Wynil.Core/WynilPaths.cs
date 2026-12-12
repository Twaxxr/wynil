namespace Wynil.Core;

/// <summary>Every per-user location. WYNIL_DATA_DIR isolates a development or test instance from the real profile.</summary>
public static class WynilPaths
{
    public static string Root { get; } = Resolve();
    public static string Settings => Path.Combine(Root, "settings.json");
    public static string Artwork => Path.Combine(Root, "Artwork");
    public static string DeskImages => Path.Combine(Root, "DeskImages");
    public static string History => Path.Combine(Root, "history.json");
    public static string Logs => Path.Combine(Root, "Logs");
    public static string BrowserToken => Path.Combine(Root, "browser-token.txt");

    private static string Resolve()
    {
        var custom = Environment.GetEnvironmentVariable("WYNIL_DATA_DIR");
        return string.IsNullOrWhiteSpace(custom)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Wynil")
            : Path.GetFullPath(custom);
    }
}
