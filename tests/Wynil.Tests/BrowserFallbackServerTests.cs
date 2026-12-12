using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Wynil.Core.Configuration;
using Wynil.Core.Models;
using Wynil.Core.Rendering;
using Wynil.Media;

namespace Wynil.Tests;

[TestClass]
public sealed class BrowserFallbackServerTests : IAsyncDisposable
{
    private const string Pixel = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";
    private readonly CancellationTokenSource _timeout = new(TimeSpan.FromSeconds(10));
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"wynil-bridge-{Guid.NewGuid():N}");
    private readonly int _port = FreePort();
    private BrowserFallbackServer _server = null!;

    [TestInitialize]
    public async Task Start()
    {
        _server = new BrowserFallbackServer(Path.Combine(_directory, "token.txt"), _port, Path.Combine(_directory, "art"), Path.Combine(_directory, "desk"));
        await _server.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _server.DisposeAsync();
        _timeout.Dispose();
        Directory.Delete(_directory, true);
    }

    [TestMethod]
    public async Task WrongTokenIsRejected()
    {
        using var socket = new ClientWebSocket();
        await Assert.ThrowsAsync<WebSocketException>(() => socket.ConnectAsync(new Uri($"ws://127.0.0.1:{_port}/wynil/?token=wrong&role=viewer"), _timeout.Token));
        using var http = new HttpClient();
        using var response = await http.GetAsync(new Uri($"http://127.0.0.1:{_port}/wynil/artwork/a.img"), _timeout.Token);
        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task ViewerReceivesASnapshotAndItsCommandsComeBack()
    {
        _server.PublishSettings(new WallpaperSettings { DeskMaterial = DeskMaterial.DarkMarble });
        _server.PublishTrack(MediaTrack.Empty with { Title = "Song", IsPlaying = true });
        var command = new TaskCompletionSource<RendererCommand>();
        _server.CommandReceived += (_, received) => command.TrySetResult(received);

        using var viewer = await ConnectAsync("viewer");
        var settings = await ReceiveAsync(viewer);
        Assert.AreEqual("settings.update", settings.GetProperty("type").GetString());
        Assert.AreEqual("DarkMarble", settings.GetProperty("payload").GetProperty("deskMaterial").GetString());
        Assert.AreEqual("Song", (await ReceiveAsync(viewer)).GetProperty("payload").GetProperty("title").GetString());
        Assert.IsTrue(_server.HasViewers);

        await SendAsync(viewer, """{"command":"seek","seconds":12}""");
        Assert.AreEqual(new RendererCommand(RendererCommandKind.Seek, TimeSpan.FromSeconds(12)), await command.Task.WaitAsync(_timeout.Token));
    }

    [TestMethod]
    public async Task ExtensionTrackCarriesArtworkReceivesCommandsAndEndsWithTheConnection()
    {
        var tracks = System.Threading.Channels.Channel.CreateUnbounded<MediaTrack>();
        _server.TrackReceived += (_, track) => tracks.Writer.TryWrite(track);

        using var extension = await ConnectAsync("source");
        await SendAsync(extension, $$"""{"title":"Web song","isPlaying":true,"canPlayPause":true,"artworkDataUrl":"data:image/png;base64,{{Pixel}}"}""");
        var track = await tracks.Reader.ReadAsync(_timeout.Token);
        Assert.AreEqual("Web song", track.Title);
        Assert.IsNotNull(track.ArtworkPath);

        using var http = new HttpClient();
        var url = $"http://127.0.0.1:{_port}/wynil/artwork/{Path.GetFileName(track.ArtworkPath)}?token={_server.Token}";
        using var image = await http.GetAsync(new Uri(url), _timeout.Token);
        Assert.AreEqual("image/png", image.Content.Headers.ContentType?.MediaType);

        // The cover is sent once; a later update for the same song keeps it.
        await SendAsync(extension, """{"title":"Web song","isPlaying":false}""");
        Assert.AreEqual(track.ArtworkPath, (await tracks.Reader.ReadAsync(_timeout.Token)).ArtworkPath);

        Assert.IsTrue(await _server.SendCommandAsync("next"));
        Assert.AreEqual("next", (await ReceiveAsync(extension)).GetProperty("command").GetString());

        extension.Abort();
        Assert.AreEqual(MediaTrack.Empty, await tracks.Reader.ReadAsync(_timeout.Token));
        Assert.IsFalse(await _server.SendCommandAsync("next"));
    }

    [TestMethod]
    [DataRow("artwork/..%5Ctoken.txt")]
    [DataRow("artwork/notes.img")]
    [DataRow("logs/wynil.jsonl")]
    public async Task OnlyImagesFromTheSharedFoldersAreServed(string path)
    {
        await File.WriteAllTextAsync(Path.Combine(_directory, "art", "notes.img"), "not an image");
        using var http = new HttpClient();
        using var response = await http.GetAsync(new Uri($"http://127.0.0.1:{_port}/wynil/{path}?token={_server.Token}"), _timeout.Token);
        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
    }

    private async Task<ClientWebSocket> ConnectAsync(string role)
    {
        var socket = new ClientWebSocket();
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{_port}/wynil/?token={_server.Token}&role={role}"), _timeout.Token);
        return socket;
    }

    private Task SendAsync(ClientWebSocket socket, string message) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, true, _timeout.Token);

    private async Task<JsonElement> ReceiveAsync(ClientWebSocket socket)
    {
        var buffer = new byte[64 * 1024];
        var result = await socket.ReceiveAsync(buffer, _timeout.Token);
        return JsonDocument.Parse(buffer.AsMemory(0, result.Count)).RootElement;
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
