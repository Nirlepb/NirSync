using NirSync.Sync;
using Xunit;

namespace NirSync.Tests;

public sealed class ChirpAndDelayTests
{
    [Theory]
    [InlineData(0.0)]
    [InlineData(17.5)]
    [InlineData(42.0)]
    [InlineData(138.25)]
    [InlineData(265.0)]
    public void DelayEstimator_RecoversExactSyntheticDelay(double expectedDelayMs)
    {
        const int sampleRate = 48000;
        var chirp = ChirpGenerator.GenerateLogChirp(sampleRate, durationMs: 150, amplitude: 0.7f);
        var recorded = new float[sampleRate]; // 1 second window

        var startSample = (int)Math.Round(expectedDelayMs * sampleRate / 1000.0);
        Array.Copy(chirp, 0, recorded, startSample, chirp.Length);

        var estimate = DelayEstimator.Estimate(recorded, chirp, sampleRate);

        Assert.InRange(estimate.DelayMs, expectedDelayMs - 0.5, expectedDelayMs + 0.5);
        Assert.True(estimate.SnrDb > 18.0, $"Expected high SNR, got {estimate.SnrDb:F1} dB");
    }

    [Fact]
    public void DelayEstimator_SurvivesWhiteNoise()
    {
        const int sampleRate = 48000;
        const double expectedDelayMs = 112.5;

        var chirp = ChirpGenerator.GenerateLogChirp(sampleRate, durationMs: 150, amplitude: 0.5f);
        var recorded = new float[sampleRate];
        var rng = new Random(42);

        for (var i = 0; i < recorded.Length; i++)
            recorded[i] = (float)((rng.NextDouble() * 2.0 - 1.0) * 0.15);

        var startSample = (int)Math.Round(expectedDelayMs * sampleRate / 1000.0);
        for (var i = 0; i < chirp.Length; i++)
            recorded[startSample + i] += chirp[i];

        var estimate = DelayEstimator.Estimate(recorded, chirp, sampleRate);

        Assert.InRange(estimate.DelayMs, expectedDelayMs - 1.0, expectedDelayMs + 1.0);
        Assert.True(estimate.SnrDb > 12.0, $"Expected SNR > 12 dB in noisy room, got {estimate.SnrDb:F1} dB");
    }
}
