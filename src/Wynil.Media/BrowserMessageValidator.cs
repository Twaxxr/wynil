using Wynil.Core.Artwork;
using Wynil.Core.Models;

namespace Wynil.Media;

public static class BrowserMessageValidator
{
    public const int MaximumMessageBytes = 6 * 1024 * 1024;

    public static bool TryCreateTrack(BrowserMediaMessage? message, out MediaTrack track)
    {
        track = MediaTrack.Empty;
        if (message is null || string.IsNullOrWhiteSpace(message.Title) || message.Title.Length > 500) return false;
        if (message.Artist?.Length > 500 || message.Album?.Length > 500 || message.SourceApplication?.Length > 100 || message.SourceId?.Length > 200) return false;
        if (!double.IsFinite(message.PositionSeconds) || !double.IsFinite(message.DurationSeconds)) return false;
        if (message.PositionSeconds < 0 || message.DurationSeconds < 0 || message.PositionSeconds > 86_400 || message.DurationSeconds > 86_400) return false;
        if (message.ArtworkDataUrl is { Length: > MaximumMessageBytes }) return false;

        track = new MediaTrack(
            Clean(message.Title), Clean(message.Artist), Clean(message.Album),
            Clean(message.SourceApplication, "Browser"), Clean(message.SourceId, "browser-extension"),
            null, message.IsPlaying, TimeSpan.FromSeconds(message.PositionSeconds),
            TimeSpan.FromSeconds(message.DurationSeconds),
            message.CanPlayPause, message.CanSkipNext, message.CanSkipPrevious, message.CanSeek && message.DurationSeconds > 0);
        return true;
    }

    /// <summary>
    /// Decodes a base64 image data URL. The declared type is ignored in favour of the file signature,
    /// so only real raster images ever reach the cache that the renderer serves.
    /// </summary>
    public static bool TryDecodeArtwork(string? dataUrl, out byte[] image)
    {
        image = [];
        if (dataUrl is null || dataUrl.Length > MaximumMessageBytes || !dataUrl.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)) return false;
        var comma = dataUrl.IndexOf(',', StringComparison.Ordinal);
        if (comma < 0 || !dataUrl.AsSpan(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase)) return false;
        var buffer = new byte[(dataUrl.Length - comma) / 4 * 3 + 3];
        if (!Convert.TryFromBase64Chars(dataUrl.AsSpan(comma + 1), buffer, out var written)) return false;
        if (ImageSignature.ContentType(buffer.AsSpan(0, written)) is null) return false;
        image = buffer[..written];
        return true;
    }

    private static string Clean(string? value, string fallback = "") =>
        string.IsNullOrWhiteSpace(value)
            ? fallback
            : new string(value.Where(character => !char.IsControl(character) || character is '\t').ToArray()).Trim();
}
