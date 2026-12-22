// The island's music bars come from the same maths as the pages' PCCAudio.bands():
// these check the FFT, the loudness window and the band grouping.
using Pcc.Core.Audio;

namespace Pcc.Tests;

public class SpectrumTests
{
    const int Rate = 48000;

    static float[] Sine(double hz, double amp, int n = 2048) =>
        Enumerable.Range(0, n).Select(i => (float)(amp * Math.Sin(2 * Math.PI * hz * i / Rate))).ToArray();

    [Fact]
    public void Silence_is_all_zero()
    {
        var s = new Spectrum();
        s.Update(new float[2048]);
        Assert.All(s.Bands(32, Rate), v => Assert.Equal(0f, v));
        Assert.Equal(0f, s.Level(Rate));
    }

    [Fact]
    public void A_tone_lights_up_its_own_band()
    {
        var s = new Spectrum();
        var tone = Sine(1000, 0.5);
        for (int i = 0; i < 20; i++) s.Update(tone);   // let the smoothing settle
        var bands = s.Bands(24, Rate);
        int loudest = Array.IndexOf(bands, bands.Max());
        // 1 kHz on a 40 Hz..14 kHz log scale of 24 bands is band floor(24 * ln(25) / ln(350)) = 13.
        Assert.Equal(13, loudest);
        Assert.True(bands[13] > 0.9f);
        Assert.True(bands[2] < 0.2f, "a low band stays quiet");
    }

    [Fact]
    public void A_full_scale_tone_sits_where_the_browser_puts_it()
    {
        // |X|/N for a Blackman-windowed sine of amplitude 1 is about 0.21 (-13.5 dB): above -22 dB, so the bin is full.
        var s = new Spectrum(smoothing: 0);
        int bin = 100;
        s.Update(Sine(bin * (double)Rate / 2048, 1.0));
        Assert.Equal(255, s.Bins[bin]);
        // And a very quiet one (-100 dB) is below the window: empty.
        s.Update(Sine(bin * (double)Rate / 2048, 1e-5 / 0.21));
        Assert.Equal(0, s.Bins[bin]);
    }

    [Fact]
    public void Smoothing_eases_in()
    {
        var s = new Spectrum();
        var tone = Sine(2000, 0.05);
        s.Update(tone);
        float first = s.Bands(16, Rate).Max();
        for (int i = 0; i < 10; i++) s.Update(tone);
        Assert.True(s.Bands(16, Rate).Max() > first);
    }

    [Fact]
    public void Band_edges_match_audio_js()
    {
        // Bins 1..1023 each set to their own index (capped), so a band's value says which bin was its last.
        var bins = Enumerable.Range(0, 1024).Select(i => (byte)Math.Min(255, i)).ToArray();
        var b = Spectrum.Bands(bins, 8, Rate / 2048.0);
        // In JavaScript: band 0 is bins 1 and 2 (40 Hz up to 83 Hz at 23.4 Hz a bin; the end is left out), so its peak is bin 2.
        Assert.Equal(2 / 255f, b[0], 5);
        Assert.Equal(1f, b[7]);
    }
}
