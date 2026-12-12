using NAudio.Dsp;
using Wynil.Core.Rendering;

namespace Wynil.Media;

/// <summary>Turns interleaved float samples into a level, a bass value and logarithmic frequency bands.</summary>
public sealed class SpectrumAnalyzer
{
    public const int BandCount = 48;
    private const int FftSize = 2048;
    private const int FftPower = 11;
    private const double MinimumFrequency = 40;
    private const double MaximumFrequency = 14_000;
    private const double FloorDecibels = -72;
    private const double CeilingDecibels = -18;

    private readonly float[] _ring = new float[FftSize];
    private readonly Complex[] _fft = new Complex[FftSize];
    private readonly float[] _window = new float[FftSize];
    private readonly (int From, int To)[] _bins = new (int, int)[BandCount];
    private readonly int _bassBands;
    private readonly int _channels;
    private int _position;

    public SpectrumAnalyzer(int sampleRate, int channels)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 8000);
        ArgumentOutOfRangeException.ThrowIfLessThan(channels, 1);
        _channels = channels;
        for (var index = 0; index < FftSize; index++) _window[index] = (float)FastFourierTransform.HannWindow(index, FftSize);
        var top = Math.Min(MaximumFrequency, sampleRate / 2d);
        for (var band = 0; band < BandCount; band++)
        {
            var low = MinimumFrequency * Math.Pow(top / MinimumFrequency, band / (double)BandCount);
            var high = MinimumFrequency * Math.Pow(top / MinimumFrequency, (band + 1) / (double)BandCount);
            var from = Math.Clamp((int)Math.Floor(low * FftSize / sampleRate), 1, FftSize / 2 - 1);
            _bins[band] = (from, Math.Clamp((int)Math.Ceiling(high * FftSize / sampleRate), from + 1, FftSize / 2));
            if (low < 160) _bassBands = band + 1;
        }
    }

    public void Add(ReadOnlySpan<float> interleaved)
    {
        for (var index = 0; index + _channels <= interleaved.Length; index += _channels)
        {
            var sum = 0f;
            for (var channel = 0; channel < _channels; channel++) sum += interleaved[index + channel];
            _ring[_position] = float.IsFinite(sum) ? sum / _channels : 0;
            _position = (_position + 1) % FftSize;
        }
    }

    public AudioFrame Analyze()
    {
        double energy = 0;
        for (var index = 0; index < FftSize; index++)
        {
            var sample = _ring[(_position + index) % FftSize];
            energy += sample * sample;
            _fft[index].X = sample * _window[index];
            _fft[index].Y = 0;
        }
        FastFourierTransform.FFT(true, FftPower, _fft);

        var bands = new float[BandCount];
        double bass = 0;
        for (var band = 0; band < BandCount; band++)
        {
            double peak = 0;
            for (var bin = _bins[band].From; bin < _bins[band].To; bin++)
                peak = Math.Max(peak, Math.Sqrt(_fft[bin].X * _fft[bin].X + _fft[bin].Y * _fft[bin].Y));
            // Music falls off with frequency; the tilt keeps the upper bands visible.
            var decibels = 20 * Math.Log10(peak * 4 + 1e-9) + band * .35;
            var value = Math.Clamp((decibels - FloorDecibels) / (CeilingDecibels - FloorDecibels), 0, 1);
            bands[band] = (float)Math.Round(value, 3);
            if (band < _bassBands) bass += value;
        }
        var level = Math.Clamp(Math.Sqrt(energy / FftSize) * 3, 0, 1);
        return new AudioFrame((float)Math.Round(level, 3), (float)Math.Round(bass / _bassBands, 3), bands);
    }
}
