using System.Text.Json;
using System.Text.Json.Serialization;
using Wynil.Core.Configuration;
using Wynil.Core.Models;

namespace Wynil.Core.Rendering;

/// <summary>
/// The only place renderer messages are built. WebView2 and Lively viewers run the same scene,
/// so they must receive byte-for-byte the same protocol.
/// </summary>
public static class RendererProtocol
{
    public const int Version = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string Create(string type, object payload, string? requestId = null) =>
        JsonSerializer.Serialize(new { version = Version, type, requestId, payload }, JsonOptions);

    /// <summary>Returns only the messages needed to move a renderer from <paramref name="previous"/> to <paramref name="current"/>.</summary>
    public static IReadOnlyList<string> TrackMessages(MediaTrack? previous, MediaTrack current, Func<string?, string?> artworkUrl)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(artworkUrl);
        var diff = MediaStateReducer.Compare(previous, current);
        var messages = new List<string>(3);
        if (diff.Has(MediaChangeKind.Track | MediaChangeKind.Artwork | MediaChangeKind.Source))
        {
            messages.Add(Create("media.track", new
            {
                identity = diff.TrackIdentity,
                songKey = MediaStateReducer.SongKey(current),
                current.Title, current.Artist, current.Album, current.SourceApplication,
                artworkUrl = artworkUrl(current.ArtworkPath)
            }));
        }
        if (diff.Has(MediaChangeKind.Playback))
            messages.Add(Create("media.playback", new { current.IsPlaying, current.CanPlayPause, current.CanSkipNext, current.CanSkipPrevious, current.CanSeek }));
        if (diff.Has(MediaChangeKind.Timeline | MediaChangeKind.Playback))
            messages.Add(Create("media.timeline", new { positionSeconds = current.Position.TotalSeconds, durationSeconds = current.Duration.TotalSeconds }));
        return messages;
    }

    public static string Settings(WallpaperSettings settings, Func<string?, string?> deskImageUrl, string? requestId = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(deskImageUrl);
        var payload = JsonSerializer.SerializeToNode(settings, JsonOptions)!.AsObject();
        // The renderer gets a servable URL, never a local file path.
        payload.Remove("customDeskImagePath");
        payload["customDeskImageUrl"] = deskImageUrl(settings.CustomDeskImagePath);
        // The clock follows the regional format of Windows, which the browser engine does not know.
        payload["locale"] = System.Globalization.CultureInfo.CurrentCulture.Name;
        return Create("settings.update", payload, requestId);
    }
}

public static class RendererCommands
{
    /// <summary>Accepts the closed command set used by the scene; anything else is dropped.</summary>
    public static bool TryParse(string? command, double? seconds, out RendererCommand result)
    {
        result = default;
        switch (command)
        {
            case "toggle": result = new(RendererCommandKind.Toggle, TimeSpan.Zero); return true;
            case "next": result = new(RendererCommandKind.Next, TimeSpan.Zero); return true;
            case "previous": result = new(RendererCommandKind.Previous, TimeSpan.Zero); return true;
            case "seek" when seconds is >= 0 and <= 86_400:
                result = new(RendererCommandKind.Seek, TimeSpan.FromSeconds(seconds.Value));
                return true;
            default: return false;
        }
    }

    public static bool TryParse(JsonElement root, out RendererCommand result)
    {
        result = default;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("command", out var name) || name.ValueKind != JsonValueKind.String) return false;
        double? seconds = root.TryGetProperty("seconds", out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;
        return TryParse(name.GetString(), seconds, out result);
    }
}

public enum RendererCommandKind { Toggle, Next, Previous, Seek }

public readonly record struct RendererCommand(RendererCommandKind Kind, TimeSpan Position);
