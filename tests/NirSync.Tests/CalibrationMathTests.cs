using NirSync.Sync;
using Xunit;

namespace NirSync.Tests;

public sealed class CalibrationMathTests
{
    [Fact]
    public void ComputeSyncResult_DelaysFasterDeviceAndRejectsOutliers()
    {
        var trialsA = new List<DelayEstimate>
        {
            new(0, 120.0, 22, 10),
            new(0, 120.4, 21, 10),
            new(0, 119.8, 23, 10),
            new(0, 480.0, 19, 10) // Outlier (e.g., door slam)
        };

        var trialsB = new List<DelayEstimate>
        {
            new(0, 262.0, 20, 10),
            new(0, 262.5, 22, 10),
            new(0, 261.8, 19, 10),
            new(0, 99.0, 4, 1) // Low SNR noise — ignored
        };

        var result = CalibrationMath.ComputeSyncResult(trialsA, trialsB, ambientNoiseDb: -48.0);

        Assert.True(result.Success);
        Assert.Equal("Earpiece A", result.FasterDevice);
        Assert.InRange(result.DelayAMs, 141.0, 143.0);
        Assert.Equal(0.0, result.DelayBMs);
        Assert.Equal(3, result.ValidTrialsA);
        Assert.Equal(3, result.ValidTrialsB);
    }

    [Fact]
    public void ComputeSyncResult_FailsWhenNoValidChirps()
    {
        var weak = new List<DelayEstimate> { new(0, 10, 3.0, 0.2) };
        var result = CalibrationMath.ComputeSyncResult(weak, weak, ambientNoiseDb: -25.0);

        Assert.False(result.Success);
        Assert.NotEmpty(result.Message);
    }
}
