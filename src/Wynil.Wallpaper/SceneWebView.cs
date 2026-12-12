using System.IO;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Wynil.Core;

namespace Wynil.Wallpaper;

/// <summary>Shared WebView2 setup, so the settings preview and the desktop always run the scene the same way.</summary>
internal static class SceneWebView
{
    private const string AppHost = "app.wynil.local";
    private const string ArtworkHost = "artwork.wynil.local";
    private const string DeskHost = "desk.wynil.local";

    public static System.Drawing.Color Background { get; } = System.Drawing.Color.FromArgb(255, 11, 17, 26);
    public static string FrontendDirectory { get; } = Path.Combine(AppContext.BaseDirectory, "Frontend");

    public static async Task InitializeAsync(WebView2 webView, string profile, bool hardwareAcceleration)
    {
        var index = Path.Combine(FrontendDirectory, "index.html");
        if (!File.Exists(index)) throw new FileNotFoundException("The wallpaper frontend has not been built.", index);
        Directory.CreateDirectory(WynilPaths.Artwork);
        Directory.CreateDirectory(WynilPaths.DeskImages);

        // WebView2 refuses two sets of browser arguments on one profile folder while either is alive.
        var userData = Path.Combine(WynilPaths.Root, hardwareAcceleration ? profile : $"{profile}-software");
        var options = new CoreWebView2EnvironmentOptions(hardwareAcceleration ? null : "--disable-gpu");
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: userData, options: options);
        await webView.EnsureCoreWebView2Async(environment);

        var core = webView.CoreWebView2;
        core.SetVirtualHostNameToFolderMapping(AppHost, FrontendDirectory, CoreWebView2HostResourceAccessKind.DenyCors);
        // Allow (not DenyCors): the scene reads cover pixels to derive the ambient colour.
        core.SetVirtualHostNameToFolderMapping(ArtworkHost, WynilPaths.Artwork, CoreWebView2HostResourceAccessKind.Allow);
        core.SetVirtualHostNameToFolderMapping(DeskHost, WynilPaths.DeskImages, CoreWebView2HostResourceAccessKind.Allow);
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.NavigationStarting += (_, args) =>
        {
            if (!args.Uri.StartsWith($"https://{AppHost}/", StringComparison.OrdinalIgnoreCase)) args.Cancel = true;
        };
        core.NewWindowRequested += (_, args) => args.Handled = true;
    }

    public static void Navigate(WebView2 webView) => webView.CoreWebView2.Navigate($"https://{AppHost}/index.html");

    public static string? ArtworkUrl(string? path) => Url(ArtworkHost, path);
    public static string? DeskUrl(string? path) => Url(DeskHost, path);

    private static string? Url(string host, string? path) => string.IsNullOrEmpty(path)
        ? null : $"https://{host}/{Uri.EscapeDataString(Path.GetFileName(path))}";
}
