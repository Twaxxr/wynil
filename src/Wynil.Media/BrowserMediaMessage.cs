namespace Wynil.Media;

public sealed class BrowserMediaMessage
{
    /// <summary>"media" (default), "idle" when the page stopped publishing, or "ping" to keep the extension worker alive.</summary>
    public string? Type { get; set; }
    public string? Title { get; set; }
    public string? Artist { get; set; }
    public string? Album { get; set; }
    public string? SourceApplication { get; set; }
    public string? SourceId { get; set; }
    public bool IsPlaying { get; set; }
    public double PositionSeconds { get; set; }
    public double DurationSeconds { get; set; }
    public string? ArtworkDataUrl { get; set; }
    public bool CanPlayPause { get; set; }
    public bool CanSkipNext { get; set; }
    public bool CanSkipPrevious { get; set; }
    public bool CanSeek { get; set; }
}
