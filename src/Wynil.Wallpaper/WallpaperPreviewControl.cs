using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Wynil.Core.Configuration;
using Wynil.Core.Logging;
using Wynil.Core.Models;

namespace Wynil.Wallpaper;

public sealed class WallpaperPreviewControl : System.Windows.Controls.UserControl, IDisposable
{
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(
        nameof(Track), typeof(MediaTrack), typeof(WallpaperPreviewControl),
        new PropertyMetadata(MediaTrack.Empty, (sender, _) => ((WallpaperPreviewControl)sender).PushTrack()));

    public static readonly DependencyProperty SettingsProperty = DependencyProperty.Register(
        nameof(Settings), typeof(WallpaperSettings), typeof(WallpaperPreviewControl),
        new PropertyMetadata(null, (sender, _) => ((WallpaperPreviewControl)sender).PushSettings()));

    private readonly WebView2 _webView = new();
    private readonly RendererBridge _bridge = new();
    private bool _initialized;
    private bool _disposed;

    public WallpaperPreviewControl()
    {
        ClipToBounds = true;
        Focusable = false;
        IsTabStop = false;
        _webView.DefaultBackgroundColor = SceneWebView.Background;
        Content = _webView;
        Loaded += OnLoaded;
    }

    public MediaTrack Track { get => (MediaTrack)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public WallpaperSettings? Settings { get => (WallpaperSettings?)GetValue(SettingsProperty); set => SetValue(SettingsProperty, value); }

    /// <summary>Freezes the preview while nobody can see it.</summary>
    public void SetPaused(bool paused) => _bridge.UpdatePaused(paused);

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialized || _disposed) return;
        _initialized = true;
        try
        {
            await SceneWebView.InitializeAsync(_webView, "PreviewWebView2", hardwareAcceleration: true);
            if (_disposed) return;
            _webView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
            _webView.CoreWebView2.ProcessFailed += OnProcessFailed;
            _bridge.Attach(_webView.CoreWebView2);
            PushTrack();
            PushSettings();
            SceneWebView.Navigate(_webView);
        }
        catch (Exception exception)
        {
            // The preview is optional: without it the settings must still be usable.
            AppLog.Error("preview.start_failed", exception);
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e) => _bridge.HandleWebMessage(e.WebMessageAsJson);

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        if (e.ProcessFailedKind != CoreWebView2ProcessFailedKind.RenderProcessExited) return;
        _bridge.Reset();
        _webView.CoreWebView2.Reload();
    }

    private void PushTrack() { if (!_disposed) _bridge.UpdateTrack(Track ?? MediaTrack.Empty); }
    private void PushSettings() { if (!_disposed) _ = _bridge.UpdateSettingsAsync(Settings ?? new WallpaperSettings(), false); }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Loaded -= OnLoaded;
        _webView.Dispose();
        GC.SuppressFinalize(this);
    }
}
