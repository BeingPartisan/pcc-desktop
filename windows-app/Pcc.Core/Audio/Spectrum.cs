// How loud each band of pitches is, worked out the way the browser's AnalyserNode does it, so
// the island's bars (native) look like the ones PCCAudio.bands() draws in the pages
// (renderer/visualizer/audio.js): a 2048-sample FFT through a Blackman window, each bin
// smoothed against its last reading (0.72), shown through -88..-22 dB, then grouped into
// bands spaced like hearing (40 Hz to 14 kHz), each band taking its loudest bin.
// Plain maths with no Windows in it, so it can be tested on its own.
using System;

namespace Pcc.Core.Audio;

public sealed class Spectrum
{
    public int FftSize { get; }
    public double Smoothing { get; }
    public double MinDb { get; }
    public double MaxDb { get; }

    readonly double[] _window, _re, _im, _smoothed, _cos, _sin;
    readonly int[] _reverse;
    readonly byte[] _bytes;   // 0..255 per bin, like getByteFrequencyData

    public Spectrum(int fftSize = 2048, double smoothing = 0.72, double minDb = -88, double maxDb = -22)
    {
        if (fftSize < 32 || (fftSize & (fftSize - 1)) != 0) throw new ArgumentException("fftSize must be a power of two", nameof(fftSize));
        FftSize = fftSize; Smoothing = smoothing; MinDb = minDb; MaxDb = maxDb;
        _window = new double[fftSize];
        _re = new double[fftSize]; _im = new double[fftSize];
        _smoothed = new double[fftSize / 2];
        _bytes = new byte[fftSize / 2];
        // Blackman, as the Web Audio spec asks for (alpha 0.16).
        for (int i = 0; i < fftSize; i++)
        {
            double x = (double)i / fftSize;
            _window[i] = 0.42 - 0.5 * Math.Cos(2 * Math.PI * x) + 0.08 * Math.Cos(4 * Math.PI * x);
        }
        _cos = new double[fftSize / 2]; _sin = new double[fftSize / 2];
        for (int i = 0; i < fftSize / 2; i++) { _cos[i] = Math.Cos(-2 * Math.PI * i / fftSize); _sin[i] = Math.Sin(-2 * Math.PI * i / fftSize); }
        _reverse = new int[fftSize];
        int bits = (int)Math.Log2(fftSize);
        for (int i = 0; i < fftSize; i++)
        {
            int r = 0;
            for (int b = 0; b < bits; b++) if ((i & (1 << b)) != 0) r |= 1 << (bits - 1 - b);
            _reverse[i] = r;
        }
    }

    /// <summary>Bin levels 0..255 from the last Update (half the FFT size of them).</summary>
    public ReadOnlySpan<byte> Bins => _bytes;

    /// <summary>Forget the smoothing (after a gap in the sound).</summary>
    public void Reset() { Array.Clear(_smoothed); Array.Clear(_bytes); }

    /// <summary>A new reading from the newest FftSize samples, oldest first (fewer are padded with silence in front).</summary>
    public void Update(ReadOnlySpan<float> samples)
    {
        int n = FftSize, pad = Math.Max(0, n - samples.Length);
        var src = samples.Length > n ? samples[^n..] : samples;
        for (int i = 0; i < n; i++)
        {
            double s = i < pad ? 0 : src[i - pad];
            int j = _reverse[i];
            _re[j] = s * _window[i];
            _im[j] = 0;
        }
        // Radix-2 FFT, in place.
        for (int size = 2; size <= n; size <<= 1)
        {
            int half = size >> 1, step = n / size;
            for (int start = 0; start < n; start += size)
                for (int k = 0; k < half; k++)
                {
                    double wr = _cos[k * step], wi = _sin[k * step];
                    int a = start + k, b = a + half;
                    double tr = _re[b] * wr - _im[b] * wi, ti = _re[b] * wi + _im[b] * wr;
                    _re[b] = _re[a] - tr; _im[b] = _im[a] - ti;
                    _re[a] += tr; _im[a] += ti;
                }
        }
        double scale = 1.0 / n, range = MaxDb - MinDb;
        for (int k = 0; k < n / 2; k++)
        {
            double mag = Math.Sqrt(_re[k] * _re[k] + _im[k] * _im[k]) * scale;
            double v = Smoothing * _smoothed[k] + (1 - Smoothing) * mag;
            if (double.IsNaN(v) || double.IsInfinity(v)) v = 0;
            _smoothed[k] = v;
            double db = v > 0 ? 20 * Math.Log10(v) : double.NegativeInfinity;
            double b = 255 / range * (db - MinDb);
            _bytes[k] = (byte)Math.Clamp(double.IsNegativeInfinity(b) ? 0 : Math.Floor(b), 0, 255);
        }
    }

    /// <summary>n levels 0..1, low pitches first: PCCAudio.bands(n) from the last Update.</summary>
    public float[] Bands(int n, double sampleRate) => Bands(_bytes, n, sampleRate / FftSize);

    /// <summary>Overall loudness 0..1: the average of 16 bands, like PCCAudio.level().</summary>
    public float Level(double sampleRate)
    {
        var b = Bands(16, sampleRate);
        float sum = 0;
        foreach (var v in b) sum += v;
        return sum / b.Length;
    }

    /// <summary>The grouping audio.js uses: log-spaced 40 Hz..14 kHz, each band its loudest bin.</summary>
    public static float[] Bands(ReadOnlySpan<byte> bins, int n, double binHz)
    {
        var o = new float[Math.Max(0, n)];
        if (n <= 0 || binHz <= 0) return o;
        double lo = Math.Log(40), hi = Math.Log(14000);
        for (int i = 0; i < n; i++)
        {
            int a = Math.Max(1, (int)Math.Floor(Math.Exp(lo + (hi - lo) * i / n) / binHz));
            int b = Math.Max(a + 1, (int)Math.Floor(Math.Exp(lo + (hi - lo) * (i + 1) / n) / binHz));
            int peak = 0;
            for (int k = a; k < b && k < bins.Length; k++) if (bins[k] > peak) peak = bins[k];
            o[i] = peak / 255f;
        }
        return o;
    }
}
