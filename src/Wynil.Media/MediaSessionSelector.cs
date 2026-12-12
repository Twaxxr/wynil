namespace Wynil.Media;

public static class MediaSessionSelector
{
    public static MediaSessionCandidate? Select(
        IEnumerable<MediaSessionCandidate> candidates,
        string? preferredSource = null,
        IEnumerable<string>? ignoredSources = null)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        var ignored = ignoredSources?.Where(source => !string.IsNullOrWhiteSpace(source)).ToArray() ?? [];

        return candidates
            .Where(candidate => !Array.Exists(ignored, source => Matches(candidate, source)))
            .OrderByDescending(candidate => Matches(candidate, preferredSource))
            .ThenByDescending(candidate => candidate.Track.IsPlaying)
            .ThenByDescending(candidate => candidate.LastUpdated)
            .FirstOrDefault();
    }

    /// <summary>
    /// Matches either the friendly name or the Windows application ID. IDs look like
    /// "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", so people type "spotify" and expect it to work.
    /// </summary>
    private static bool Matches(MediaSessionCandidate candidate, string? source)
    {
        if (string.IsNullOrWhiteSpace(source)) return false;
        var term = source.Trim();
        return candidate.Track.SourceId.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            candidate.Track.SourceApplication.Contains(term, StringComparison.OrdinalIgnoreCase);
    }
}
