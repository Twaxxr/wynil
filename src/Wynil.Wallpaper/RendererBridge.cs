using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Wynil.Core.Configuration;
using Wynil.Core.Models;
using Wynil.Core.Rendering;

namespace Wynil.Wallpaper;

/// <summary>Keeps one scene in sync. Every Update call is remembered, so a late or reloaded renderer catches up on "ready".</summary>
internal sealed class RendererBridge
{
    private readonly Dictionary<string, TaskCompletionSource<bool>> _pendingSettings = [];
    private CoreWebView2? _webView;
    private MediaTrack? _sentTrack;
    private LiveTrack _track = LiveTrack.Empty;
    private WallpaperSettings _settings = new();
    private bool _ready;
    private bool _interactive;
    private bool _paused;
    private (double X, double Y) _pointer;

    public event EventHandler<RendererCommand>? CommandReceived;

    public void Attach(CoreWebView2 webView) => _webView = webView;

    /// <summary>Stops sending until the scene reports "ready" again.</summary>
    public void Reset() => _ready = false;

    private void SetReady()
    {
        _ready = true;
        _sentTrack = null;
        Post(RendererProtocol.Settings(_settings, SceneWebView.DeskUrl));
        PostTrack(_track.Now);
        Post(RendererProtocol.Create("interaction.update", new { enabled = _interactive }));
        Post(RendererProtocol.Create("runtime.pause", new { paused = _paused }));
        PostPointer();
    }

    public void UpdateInteraction(bool enabled)
    {
        if (_interactive == enabled) return;
        _interactive = enabled;
        Post(RendererProtocol.Create("interaction.update", new { enabled }));
    }

    public void UpdatePaused(bool paused)
    {
        if (_paused == paused) return;
        _paused = paused;
        Post(RendererProtocol.Create("runtime.pause", new { paused }));
    }

    public void UpdatePointer(double x, double y)
    {
        var next = (Math.Round(Math.Clamp(x, -1, 1), 3), Math.Round(Math.Clamp(y, -1, 1), 3));
        if (_pointer == next) return;
        _pointer = next;
        PostPointer();
    }

    public void Click() => Post(RendererProtocol.Create("pointer.click", new { x = _pointer.X, y = _pointer.Y }));

    public void UpdateAudio(AudioFrame frame)
    {
        if (!_paused) Post(RendererProtocol.Create("audio.level", frame));
    }

    public void UpdateTrack(MediaTrack track)
    {
        _track = new LiveTrack(track);
        PostTrack(track);
    }

    private void PostTrack(MediaTrack track)
    {
        if (!CanPost) return;
        foreach (var message in RendererProtocol.TrackMessages(_sentTrack, track, SceneWebView.ArtworkUrl)) Post(message);
        _sentTrack = track;
    }

    public async Task<bool> UpdateSettingsAsync(WallpaperSettings settings, bool requireAcknowledgement, CancellationToken cancellationToken = default)
    {
        _settings = settings.Clone();
        if (!CanPost) return !requireAcknowledgement;
        if (!requireAcknowledgement)
        {
            Post(RendererProtocol.Settings(_settings, SceneWebView.DeskUrl));
            return true;
        }

        var requestId = Guid.NewGuid().ToString("N");
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingSettings[requestId] = completion;
        Post(RendererProtocol.Settings(_settings, SceneWebView.DeskUrl, requestId));
        try { return await completion.Task.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(true); }
        catch (TimeoutException) { return false; }
        finally { _pendingSettings.Remove(requestId); }
    }

    public void HandleWebMessage(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String) return;
        switch (type.GetString())
        {
            case "ready":
                SetReady();
                break;
            case "settings.applied":
                var requestId = root.TryGetProperty("requestId", out var request) ? request.GetString() : null;
                var success = !root.TryGetProperty("success", out var result) || result.ValueKind != JsonValueKind.False;
                if (requestId is not null && _pendingSettings.Remove(requestId, out var pending)) pending.TrySetResult(success);
                break;
            case "command":
                if (RendererCommands.TryParse(root, out var command)) CommandReceived?.Invoke(this, command);
                break;
        }
    }

    private bool CanPost => _ready && _webView is not null;
    private void PostPointer() => Post(RendererProtocol.Create("pointer.update", new { x = _pointer.X, y = _pointer.Y }));
    private void Post(string message) { if (CanPost) _webView!.PostWebMessageAsJson(message); }
}
