namespace Wynil.Core.Rendering;

/// <summary>One smoothed-by-the-renderer audio snapshot. Values are 0..1; no samples ever leave the analyzer.</summary>
public sealed record AudioFrame(float Level, float Bass, IReadOnlyList<float> Bands)
{
    public static AudioFrame Silent { get; } = new(0, 0, []);
}
