using System.Numerics;

namespace NirSync.Sync;

/// <summary>
/// Result of correlating a recorded signal against a known reference chirp.
/// </summary>
public readonly record struct DelayEstimate(
    double DelaySamples,
    double DelayMs,
    double SnrDb,
    double PeakMagnitude);

/// <summary>
/// Estimates arrival delay using FFT cross-correlation with parabolic sub-sample refinement.
/// </summary>
public static class DelayEstimator
{
    public const double DefaultMinSnrDb = 10.0;

    /// <summary>
    /// Computes the lag at which <paramref name="reference"/> best matches inside <paramref name="recorded"/>.
    /// </summary>
    public static DelayEstimate Estimate(
        ReadOnlySpan<float> recorded,
        ReadOnlySpan<float> reference,
        int sampleRate,
        double maxExpectedDelayMs = 1500.0)
    {
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (reference.Length == 0 || recorded.Length < reference.Length)
            return new DelayEstimate(0, 0, -90, 0);

        var minSize = recorded.Length + reference.Length - 1;
        var fftSize = FftHelper.NextPowerOfTwo(minSize);

        var recBuf = new Complex[fftSize];
        var refBuf = new Complex[fftSize];

        for (var i = 0; i < recorded.Length; i++)
            recBuf[i] = new Complex(recorded[i], 0);
        for (var i = 0; i < reference.Length; i++)
            refBuf[i] = new Complex(reference[i], 0);

        FftHelper.Forward(recBuf);
        FftHelper.Forward(refBuf);

        // Cross-correlation spectrum: REC(f) * conj(REF(f))
        for (var i = 0; i < fftSize; i++)
            recBuf[i] *= Complex.Conjugate(refBuf[i]);

        FftHelper.Inverse(recBuf);

        var maxLag = Math.Min(
            recorded.Length - reference.Length,
            (int)Math.Ceiling(sampleRate * maxExpectedDelayMs / 1000.0));
        maxLag = Math.Max(0, maxLag);

        // Find peak magnitude in valid non-negative lag window
        var bestLag = 0;
        var bestMag = 0.0;
        double sumSq = 0.0;

        for (var lag = 0; lag <= maxLag; lag++)
        {
            var mag = Math.Abs(recBuf[lag].Real);
            sumSq += mag * mag;
            if (mag > bestMag)
            {
                bestMag = mag;
                bestLag = lag;
            }
        }

        // Compute noise RMS excluding a small guard zone around the main peak
        var guardRadius = Math.Max(16, reference.Length / 10);
        double noiseSumSq = 0.0;
        var noiseCount = 0;
        for (var lag = 0; lag <= maxLag; lag++)
        {
            if (Math.Abs(lag - bestLag) <= guardRadius)
                continue;
            var mag = Math.Abs(recBuf[lag].Real);
            noiseSumSq += mag * mag;
            noiseCount++;
        }

        var noiseRms = noiseCount > 0 ? Math.Sqrt(noiseSumSq / noiseCount) : Math.Sqrt(sumSq / Math.Max(1, maxLag + 1));
        var snrDb = noiseRms > 1e-12 ? 20.0 * Math.Log10(bestMag / noiseRms) : 0.0;

        // Parabolic sub-sample peak interpolation for < 1 ms precision
        double refinedLag = bestLag;
        if (bestLag > 0 && bestLag < maxLag)
        {
            var y0 = Math.Abs(recBuf[bestLag - 1].Real);
            var y1 = bestMag;
            var y2 = Math.Abs(recBuf[bestLag + 1].Real);
            var denom = y0 - 2.0 * y1 + y2;
            if (Math.Abs(denom) > 1e-12)
            {
                var delta = 0.5 * (y0 - y2) / denom;
                refinedLag += Math.Clamp(delta, -0.5, 0.5);
            }
        }

        return new DelayEstimate(
            DelaySamples: refinedLag,
            DelayMs: refinedLag * 1000.0 / sampleRate,
            SnrDb: snrDb,
            PeakMagnitude: bestMag);
    }

    /// <summary>
    /// Computes RMS level of a float audio buffer in dBFS.
    /// </summary>
    public static double ComputeRmsDb(ReadOnlySpan<float> samples)
    {
        if (samples.Length == 0) return -90.0;
        double sumSq = 0.0;
        for (var i = 0; i < samples.Length; i++)
            sumSq += samples[i] * samples[i];
        var rms = Math.Sqrt(sumSq / samples.Length);
        return rms <= 1e-5 ? -90.0 : 20.0 * Math.Log10(rms);
    }
}
