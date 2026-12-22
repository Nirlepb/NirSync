namespace NirSync.Sync;

/// <summary>
/// Generates Hann-windowed logarithmic sine sweeps (chirps) ideal for
/// robust acoustic arrival-time detection in noisy rooms.
/// </summary>
public static class ChirpGenerator
{
    public const double DefaultStartFreqHz = 250.0;
    public const double DefaultEndFreqHz = 5500.0;
    public const double DefaultDurationMs = 150.0;

    /// <summary>
    /// Creates a mono log-chirp buffer normalized to [-amplitude, +amplitude].
    /// </summary>
    public static float[] GenerateLogChirp(
        int sampleRate,
        double durationMs = DefaultDurationMs,
        double startFreqHz = DefaultStartFreqHz,
        double endFreqHz = DefaultEndFreqHz,
        float amplitude = 0.7f)
    {
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (durationMs <= 10) throw new ArgumentOutOfRangeException(nameof(durationMs));
        if (startFreqHz <= 0 || endFreqHz <= startFreqHz) throw new ArgumentException("Invalid chirp frequency range.");
        if (endFreqHz >= sampleRate * 0.48) throw new ArgumentOutOfRangeException(nameof(endFreqHz), "End frequency must stay below Nyquist.");

        var sampleCount = (int)Math.Round(sampleRate * durationMs / 1000.0);
        var durationSec = sampleCount / (double)sampleRate;
        var ratio = endFreqHz / startFreqHz;
        var logRatio = Math.Log(ratio);

        var buffer = new float[sampleCount];
        var fadeSamples = Math.Max(8, (int)(sampleCount * 0.1));

        for (var i = 0; i < sampleCount; i++)
        {
            var t = i / (double)sampleRate;
            var phase = 2.0 * Math.PI * startFreqHz * durationSec / logRatio * (Math.Pow(ratio, t / durationSec) - 1.0);
            var sample = Math.Sin(phase);

            // Smooth cosine taper at both ends to prevent speaker pops and spectral leakage
            double window = 1.0;
            if (i < fadeSamples)
                window = 0.5 * (1.0 - Math.Cos(Math.PI * i / fadeSamples));
            else if (i >= sampleCount - fadeSamples)
                window = 0.5 * (1.0 - Math.Cos(Math.PI * (sampleCount - 1 - i) / fadeSamples));

            buffer[i] = (float)(sample * window * amplitude);
        }

        return buffer;
    }
}
