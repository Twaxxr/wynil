using Wynil.Core.Rendering;
using Wynil.Media;

namespace Wynil.Tests;

[TestClass]
public sealed class SpectrumAnalyzerTests
{
    private const int SampleRate = 48_000;

    [TestMethod]
    public void SilenceProducesNoMovement()
    {
        var frame = Analyze(_ => 0);
        Assert.AreEqual(0, frame.Level);
        Assert.AreEqual(0, frame.Bass);
        Assert.HasCount(SpectrumAnalyzer.BandCount, frame.Bands);
    }

    [TestMethod]
    public void LowToneDrivesBassAndHighToneDoesNot()
    {
        var low = Analyze(time => .5 * Math.Sin(2 * Math.PI * 80 * time));
        var high = Analyze(time => .5 * Math.Sin(2 * Math.PI * 6000 * time));
        Assert.IsGreaterThan(high.Bass + .3f, low.Bass);
        Assert.IsGreaterThan(Peak(low), Peak(high));
    }

    private static int Peak(AudioFrame frame) => frame.Bands.ToList().IndexOf(frame.Bands.Max());

    private static AudioFrame Analyze(Func<double, double> signal)
    {
        var analyzer = new SpectrumAnalyzer(SampleRate, 2);
        var samples = new float[4096 * 2];
        for (var index = 0; index < samples.Length; index++) samples[index] = (float)signal(index / 2 / (double)SampleRate);
        analyzer.Add(samples);
        return analyzer.Analyze();
    }
}
