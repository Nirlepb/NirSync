namespace NirSync.Sync;

/// <summary>
/// Tracks clock skew between two independent Bluetooth crystal clocks over time
/// using ordinary least squares regression on repeated sync measurements.
/// </summary>
public sealed class DriftTracker
{
    private readonly List<(double ElapsedSeconds, double SkewMs)> _samples = [];

    public int SampleCount => _samples.Count;

    public void AddMeasurement(double elapsedSeconds, double signedSkewMs)
    {
        _samples.Add((elapsedSeconds, signedSkewMs));
    }

    public void Reset() => _samples.Clear();

    /// <summary>
    /// Returns estimated clock drift in parts per million (ppm) — 1 ppm ≈ 0.06 ms/min.
    /// Returns null if fewer than 2 measurements spaced at least 10 seconds apart exist.
    /// </summary>
    public double? EstimateDriftPpm()
    {
        if (_samples.Count < 2) return null;

        var minT = _samples.Min(s => s.ElapsedSeconds);
        var maxT = _samples.Max(s => s.ElapsedSeconds);
        if (maxT - minT < 10.0) return null;

        var meanT = _samples.Average(s => s.ElapsedSeconds);
        var meanSkew = _samples.Average(s => s.SkewMs);

        double numerator = 0.0;
        double denominator = 0.0;
        foreach (var (t, skew) in _samples)
        {
            var dt = t - meanT;
            numerator += dt * (skew - meanSkew);
            denominator += dt * dt;
        }

        if (denominator <= 1e-9) return null;

        // slope is ms per second -> multiply by 1000 to convert to ppm (ms / 1000 ms)
        var msPerSecond = numerator / denominator;
        return msPerSecond * 1000.0;
    }

    /// <summary>
    /// Predicts how many minutes until drift exceeds <paramref name="thresholdMs"/>.
    /// </summary>
    public double? PredictMinutesUntilResync(double thresholdMs = 10.0)
    {
        var ppm = EstimateDriftPpm();
        if (ppm is null) return null;
        var msPerMin = Math.Abs(ppm.Value) * 0.06;
        if (msPerMin < 0.01) return null;
        return thresholdMs / msPerMin;
    }
}
