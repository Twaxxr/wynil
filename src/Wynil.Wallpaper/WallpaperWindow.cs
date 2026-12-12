using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Wynil.Core.Configuration;
using Wynil.Core.Logging;
using Wynil.Core.Models;
using Wynil.Core.Rendering;

namespace Wynil.Wallpaper;

internal enum SceneActivity { Running, Frozen, Suspended }

internal sealed class WallpaperWindow : Window, IDisposable
{
    private readonly WebView2 _webView = new();
    private readonly RendererBridge _bridge = new();
    private SceneActivity _activity;
    private int _activityVersion;

    public WallpaperWindow(System.Drawing.Rectangle bounds)
    {
        Bounds = bounds;
        Title = "Wynil wallpaper";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        AllowsTransparency = false;
        Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(11, 17, 26));
        Focusable = false;
        _webView.Focusable = false;
        _webView.DefaultBackgroundColor = SceneWebView.Background;
        Content = _webView;
        _bridge.CommandReceived += (_, command) => CommandReceived?.Invoke(this, command);
    }

    public System.Drawing.Rectangle Bounds { get; }
    public nint Handle => new WindowInteropHelper(this).Handle;
    public bool IsDisposed { get; private set; }
    public event EventHandler<RendererCommand>? CommandReceived;
    /// <summary>The browser process is gone; only a new window can recover.</summary>
    public event EventHandler? BrowserLost;

    public async Task InitializeAsync(bool hardwareAcceleration)
    {
        await SceneWebView.InitializeAsync(_webView, "WebView2", hardwareAcceleration);
        _webView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
        _webView.CoreWebView2.ProcessFailed += OnProcessFailed;
        _bridge.Attach(_webView.CoreWebView2);
        SceneWebView.Navigate(_webView);
    }

    public void SetTrack(MediaTrack track) => _bridge.UpdateTrack(track);
    public void SetAudio(AudioFrame frame) => _bridge.UpdateAudio(frame);
    public void SetInteraction(bool enabled) => _bridge.UpdateInteraction(enabled);
    public void Click() => _bridge.Click();

    public Task<bool> SetSettingsAsync(WallpaperSettings settings, bool requireAcknowledgement, CancellationToken cancellationToken) =>
        // A suspended page cannot answer; it applies the settings when it wakes up.
        _bridge.UpdateSettingsAsync(settings, requireAcknowledgement && _activity != SceneActivity.Suspended, cancellationToken);

    public void SetPointer(System.Drawing.Point cursor)
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
        _bridge.UpdatePointer(((cursor.X - Bounds.Left) / (double)Bounds.Width - .5) * 2, ((cursor.Y - Bounds.Top) / (double)Bounds.Height - .5) * 2);
    }

    public void SetActivity(SceneActivity activity)
    {
        if (_activity == activity || IsDisposed) return;
        _activity = activity;
        _ = ApplyActivityAsync(activity, ++_activityVersion);
    }

    private async Task ApplyActivityAsync(SceneActivity activity, int version)
    {
        try
        {
            var core = _webView.CoreWebView2;
            if (activity != SceneActivity.Suspended)
            {
                if (core is { IsSuspended: true }) core.Resume();
                _webView.Visibility = Visibility.Visible;
                _bridge.UpdatePaused(activity == SceneActivity.Frozen);
                return;
            }

            _bridge.UpdatePaused(true);
            await Task.Delay(80);
            if (version != _activityVersion || IsDisposed || core is null) return;
            // WebView2 only suspends a hidden view, which is fine here: something covers the whole monitor.
            _webView.Visibility = Visibility.Hidden;
            await Task.Delay(50);
            if (version != _activityVersion || IsDisposed) return;
            _ = await core.TrySuspendAsync();
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            AppLog.Error("wallpaper.activity_failed", exception);
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs args) => _bridge.HandleWebMessage(args.WebMessageAsJson);

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs args)
    {
        AppLog.Write("wallpaper.process_failed", new { kind = args.ProcessFailedKind.ToString(), reason = args.Reason.ToString() });
        if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) BrowserLost?.Invoke(this, EventArgs.Empty);
        else if (args.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
        {
            _bridge.Reset();
            _webView.CoreWebView2.Reload();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        Dispose();
        base.OnClosed(e);
    }

    public void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        _webView.Dispose();
    }
}
