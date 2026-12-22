using NirSync.Sync;
using Xunit;

namespace NirSync.Tests;

public sealed class DriftTrackerTests
{
    [Fact]
    public void EstimateDriftPpm_DetectsLinearClockSkew()
    {
        var tracker = new DriftTracker();
        // Simulated 25 ppm drift => 0.025 ms per second (1.5 ms/min)
        tracker.AddMeasurement(0, 0.0);
        tracker.AddMeasurement(60, 1.5);
        tracker.AddMeasurement(120, 3.0);
        tracker.AddMeasurement(180, 4.5);

        var ppm = tracker.EstimateDriftPpm();
        var minsToResync = tracker.PredictMinutesUntilResync(thresholdMs: 15.0);

        Assert.NotNull(ppm);
        Assert.InRange(ppm!.Value, 24.5, 25.5);
        Assert.NotNull(minsToResync);
        Assert.InRange(minsToResync!.Value, 9.5, 10.5);
    }
}
