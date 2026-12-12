using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Wynil.Core;
using Wynil.Core.Artwork;
using Wynil.Core.Configuration;
using Wynil.Core.Logging;
using Wynil.Core.Models;
using Wynil.Core.Rendering;

namespace Wynil.Media;

/// <summary>
/// Authenticated loopback endpoint. Browser extensions push media in; Lively scenes ("viewers")
/// receive the same protocol as the built-in wallpaper, with artwork over HTTP.
/// </summary>
public sealed class BrowserFallbackServer : IRendererBroadcaster, IAsyncDisposable
{
    public const int Port = 17842;
    private const int MaximumViewerMessageBytes = 4096;
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(5);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _shutdown = new();
    private readonly ConcurrentDictionary<Client, byte> _viewers = new();
    private readonly ArtworkCache _artworkCache;
    private readonly string _artworkDirectory;
    private readonly string _deskImageDirectory;
    private readonly string _baseUrl;
    private volatile LiveTrack _track = LiveTrack.Empty;
    private volatile WallpaperSettings _settings = new();
    private volatile Client? _source;
    private MediaTrack _sourceTrack = MediaTrack.Empty;
    private Task? _listenTask;

    public BrowserFallbackServer(string? tokenPath = null, int port = Port, string? artworkDirectory = null, string? deskImageDirectory = null)
    {
        Token = LoadOrCreateToken(tokenPath ?? WynilPaths.BrowserToken);
        _artworkDirectory = artworkDirectory ?? WynilPaths.Artwork;
        _deskImageDirectory = deskImageDirectory ?? WynilPaths.DeskImages;
        _artworkCache = new ArtworkCache(_artworkDirectory);
        _baseUrl = $"http://127.0.0.1:{port}/wynil/";
        _listener.Prefixes.Add(_baseUrl);
    }

    public string Token { get; }
    public bool HasViewers => !_viewers.IsEmpty;
    public event EventHandler<MediaTrack>? TrackReceived;
    public event EventHandler? ViewersChanged;
    public event EventHandler<RendererCommand>? CommandReceived;

    public Task StartAsync()
    {
        if (_listenTask is not null) return Task.CompletedTask;
        _listener.Start();
        _listenTask = ListenAsync(_shutdown.Token);
        return Task.CompletedTask;
    }

    public void PublishTrack(MediaTrack track)
    {
        _track = new LiveTrack(track);
        foreach (var viewer in _viewers.Keys) _ = FlushAsync(viewer);
    }

    public void PublishSettings(WallpaperSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings.Clone();
        foreach (var viewer in _viewers.Keys) _ = FlushAsync(viewer);
    }

    public void PublishAudio(AudioFrame frame)
    {
        if (_viewers.IsEmpty) return;
        var message = RendererProtocol.Create("audio.level", frame);
        // Audio frames are disposable: a viewer that is still busy simply skips this one.
        foreach (var viewer in _viewers.Keys) _ = SendIfIdleAsync(viewer, message);
    }

    /// <summary>Sends a transport command to the browser extension that supplied the current track.</summary>
    public async Task<bool> SendCommandAsync(string command, double? seconds = null)
    {
        var source = _source;
        if (source is null || source.Socket.State != WebSocketState.Open) return false;
        await source.SendLock.WaitAsync(_shutdown.Token).ConfigureAwait(false);
        try { return await TrySendAsync(source, JsonSerializer.Serialize(new { type = "command", command, seconds })).ConfigureAwait(false); }
        finally { source.SendLock.Release(); }
    }

    private async Task ListenAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            HttpListenerContext context;
            try { context = await _listener.GetContextAsync().WaitAsync(cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (HttpListenerException) when (cancellationToken.IsCancellationRequested) { break; }
            catch (HttpListenerException) { continue; }
            _ = HandleSafelyAsync(context, cancellationToken);
        }
    }

    private async Task HandleSafelyAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        try { await HandleAsync(context, cancellationToken).ConfigureAwait(false); }
        // Peers disappear without a close handshake all the time; that is not an application error.
        catch (Exception exception) when (exception is WebSocketException or OperationCanceledException or HttpListenerException or ObjectDisposedException or IOException) { }
        catch (Exception exception) { AppLog.Error("browser_bridge.request_failed", exception); }
    }

    private async Task HandleAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        if (!IsAuthorized(context.Request.QueryString["token"]))
        {
            Reject(context, HttpStatusCode.Unauthorized);
            return;
        }
        if (!context.Request.IsWebSocketRequest)
        {
            await ServeFileAsync(context, cancellationToken).ConfigureAwait(false);
            return;
        }

        var socketContext = await context.AcceptWebSocketAsync(null, TimeSpan.FromSeconds(20)).ConfigureAwait(false);
        using var client = new Client(socketContext.WebSocket);
        if (context.Request.QueryString["role"] == "viewer") await RunViewerAsync(client, cancellationToken).ConfigureAwait(false);
        else await RunSourceAsync(client, cancellationToken).ConfigureAwait(false);
    }

    private async Task RunViewerAsync(Client viewer, CancellationToken cancellationToken)
    {
        _viewers.TryAdd(viewer, 0);
        ViewersChanged?.Invoke(this, EventArgs.Empty);
        try
        {
            await FlushAsync(viewer).ConfigureAwait(false);
            while (await ReceiveTextAsync(viewer.Socket, MaximumViewerMessageBytes, cancellationToken).ConfigureAwait(false) is { } message)
            {
                try
                {
                    using var document = JsonDocument.Parse(message);
                    if (RendererCommands.TryParse(document.RootElement, out var command)) CommandReceived?.Invoke(this, command);
                }
                catch (JsonException) { }
            }
        }
        finally
        {
            _viewers.TryRemove(viewer, out _);
            ViewersChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task RunSourceAsync(Client source, CancellationToken cancellationToken)
    {
        try
        {
            while (await ReceiveTextAsync(source.Socket, BrowserMessageValidator.MaximumMessageBytes, cancellationToken).ConfigureAwait(false) is { } message)
            {
                BrowserMediaMessage? payload;
                try { payload = JsonSerializer.Deserialize<BrowserMediaMessage>(message, JsonOptions); }
                catch (JsonException) { continue; }
                if (payload?.Type == "ping") continue;
                if (payload?.Type == "idle")
                {
                    if (ReferenceEquals(_source, source)) ClearSource();
                    continue;
                }
                if (!BrowserMessageValidator.TryCreateTrack(payload, out var track)) continue;
                _source = source;
                track = track with { ArtworkPath = await ResolveArtworkAsync(track, payload!.ArtworkDataUrl, cancellationToken).ConfigureAwait(false) };
                _sourceTrack = track;
                TrackReceived?.Invoke(this, track);
            }
        }
        finally
        {
            // A closed browser must not leave its last song on the desktop forever.
            if (ReferenceEquals(_source, source)) ClearSource();
        }
    }

    private void ClearSource()
    {
        _source = null;
        _sourceTrack = MediaTrack.Empty;
        TrackReceived?.Invoke(this, MediaTrack.Empty);
    }

    /// <summary>The extension sends each cover once; later updates for the same song reuse it.</summary>
    private async Task<string?> ResolveArtworkAsync(MediaTrack track, string? dataUrl, CancellationToken cancellationToken)
    {
        var songKey = MediaStateReducer.SongKey(track);
        if (BrowserMessageValidator.TryDecodeArtwork(dataUrl, out var image))
        {
            using var stream = new MemoryStream(image);
            return await _artworkCache.StoreAsync(stream, songKey, cancellationToken).ConfigureAwait(false);
        }
        return MediaStateReducer.SongKey(_sourceTrack) == songKey ? _sourceTrack.ArtworkPath : null;
    }

    private static async Task<byte[]?> ReceiveTextAsync(WebSocket socket, int maximumBytes, CancellationToken cancellationToken)
    {
        var buffer = new byte[16 * 1024];
        using var message = new MemoryStream();
        while (socket.State == WebSocketState.Open)
        {
            var result = await socket.ReceiveAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, cancellationToken).ConfigureAwait(false);
                return null;
            }
            if (result.MessageType != WebSocketMessageType.Text || message.Length + result.Count > maximumBytes)
            {
                var status = result.MessageType != WebSocketMessageType.Text ? WebSocketCloseStatus.InvalidMessageType : WebSocketCloseStatus.MessageTooBig;
                await socket.CloseOutputAsync(status, null, cancellationToken).ConfigureAwait(false);
                return null;
            }
            message.Write(buffer, 0, result.Count);
            if (result.EndOfMessage) return message.ToArray();
        }
        return null;
    }

    /// <summary>Brings one viewer up to date. State is read inside the lock, so rapid updates collapse into the latest.</summary>
    private async Task FlushAsync(Client viewer)
    {
        try
        {
            await viewer.SendLock.WaitAsync(_shutdown.Token).ConfigureAwait(false);
            try
            {
                var settings = _settings;
                if (!ReferenceEquals(viewer.SentSettings, settings))
                {
                    if (!await TrySendAsync(viewer, RendererProtocol.Settings(settings, path => FileUrl("desk", path))).ConfigureAwait(false)) return;
                    viewer.SentSettings = settings;
                }
                // A viewer that connects in the middle of a song needs the position as it is now.
                var track = viewer.SentTrack is null ? _track.Now : _track.Track;
                foreach (var message in RendererProtocol.TrackMessages(viewer.SentTrack, track, path => FileUrl("artwork", path)))
                    if (!await TrySendAsync(viewer, message).ConfigureAwait(false)) return;
                viewer.SentTrack = track;
            }
            finally { viewer.SendLock.Release(); }
        }
        catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException) { }
    }

    private async Task SendIfIdleAsync(Client viewer, string message)
    {
        try
        {
            if (!viewer.SendLock.Wait(0)) return;
            try { await TrySendAsync(viewer, message).ConfigureAwait(false); }
            finally { viewer.SendLock.Release(); }
        }
        catch (ObjectDisposedException) { }
    }

    private async Task<bool> TrySendAsync(Client client, string message)
    {
        if (client.Socket.State != WebSocketState.Open) return false;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        timeout.CancelAfter(SendTimeout);
        try
        {
            await client.Socket.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, true, timeout.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception exception) when (exception is WebSocketException or OperationCanceledException or ObjectDisposedException or InvalidOperationException)
        {
            client.Socket.Abort();
            return false;
        }
    }

    private string? FileUrl(string kind, string? path) => path is null
        ? null : $"{_baseUrl}{kind}/{Uri.EscapeDataString(Path.GetFileName(path))}?token={Token}";

    private async Task ServeFileAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        var segments = context.Request.Url?.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries) ?? [];
        var directory = segments is ["wynil", var kind, _]
            ? kind switch { "artwork" => _artworkDirectory, "desk" => _deskImageDirectory, _ => null }
            : null;
        var name = directory is null ? string.Empty : Uri.UnescapeDataString(segments[2]);
        if (context.Request.HttpMethod != "GET" || directory is null || name.Length == 0 || name != Path.GetFileName(name) ||
            name.AsSpan().ContainsAny(Path.GetInvalidFileNameChars()) || !File.Exists(Path.Combine(directory, name)))
        {
            Reject(context, HttpStatusCode.NotFound);
            return;
        }

        var bytes = await File.ReadAllBytesAsync(Path.Combine(directory, name), cancellationToken).ConfigureAwait(false);
        var contentType = ImageSignature.ContentType(bytes);
        if (contentType is null)
        {
            Reject(context, HttpStatusCode.NotFound);
            return;
        }
        context.Response.ContentType = contentType;
        context.Response.ContentLength64 = bytes.Length;
        // The scene samples cover colours on a canvas, which needs an explicit CORS grant. The token still guards access.
        context.Response.AddHeader("Access-Control-Allow-Origin", "*");
        context.Response.AddHeader("X-Content-Type-Options", "nosniff");
        await context.Response.OutputStream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        context.Response.Close();
    }

    private bool IsAuthorized(string? supplied) => supplied is not null && CryptographicOperations.FixedTimeEquals(
        Encoding.UTF8.GetBytes(supplied), Encoding.UTF8.GetBytes(Token));

    private static void Reject(HttpListenerContext context, HttpStatusCode status)
    {
        context.Response.StatusCode = (int)status;
        context.Response.Close();
    }

    private static string LoadOrCreateToken(string path)
    {
        if (File.Exists(path))
        {
            var existing = File.ReadAllText(path).Trim();
            if (existing.Length == 64 && existing.All(char.IsAsciiHexDigitLower)) return existing;
        }
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, token);
        return token;
    }

    public async ValueTask DisposeAsync()
    {
        if (_shutdown.IsCancellationRequested) return;
        await _shutdown.CancelAsync().ConfigureAwait(false);
        foreach (var viewer in _viewers.Keys) viewer.Socket.Abort();
        _source?.Socket.Abort();
        _listener.Close();
        if (_listenTask is not null) await _listenTask.ConfigureAwait(false);
        _shutdown.Dispose();
    }

    private sealed class Client(WebSocket socket) : IDisposable
    {
        public WebSocket Socket { get; } = socket;
        public SemaphoreSlim SendLock { get; } = new(1, 1);
        public MediaTrack? SentTrack { get; set; }
        public WallpaperSettings? SentSettings { get; set; }

        public void Dispose()
        {
            Socket.Dispose();
            SendLock.Dispose();
        }
    }
}
