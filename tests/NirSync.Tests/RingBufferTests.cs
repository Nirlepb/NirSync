using NirSync.Audio;
using Xunit;

namespace NirSync.Tests;

public sealed class RingBufferTests
{
    [Fact]
    public void RingBuffer_HandlesWrapAroundAccurately()
    {
        var rb = new LockFreeRingBuffer(8);
        rb.Write([1f, 2f, 3f, 4f, 5f]);

        var out1 = new float[3];
        Assert.Equal(3, rb.Read(out1));
        Assert.Equal([1f, 2f, 3f], out1);

        rb.Write([6f, 7f, 8f, 9f, 10f]);
        var out2 = new float[7];
        Assert.Equal(7, rb.Read(out2));
        Assert.Equal([4f, 5f, 6f, 7f, 8f, 9f, 10f], out2);
        Assert.Equal(0, rb.Underruns);
    }

    [Fact]
    public void RingBuffer_ZeroFillsOnUnderrunAndDropsOldestOnOverrun()
    {
        var rb = new LockFreeRingBuffer(4);
        rb.Write([1f, 2f, 3f, 4f, 5f, 6f]);
        Assert.True(rb.Overruns >= 1);

        var outBuf = new float[6];
        var read = rb.Read(outBuf);
        Assert.Equal(4, read);
        Assert.Equal([3f, 4f, 5f, 6f, 0f, 0f], outBuf);
        Assert.Equal(1, rb.Underruns);
    }

    [Fact]
    public void SoftLimiter_ClampsExtremePeaksSmoothly()
    {
        Assert.Equal(0.5f, SoftLimiter.Process(0.5f), precision: 5);
        Assert.InRange(SoftLimiter.Process(5.0f), 0.99f, 1.0f);
        Assert.InRange(SoftLimiter.Process(-5.0f), -1.0f, -0.99f);
    }

    [Fact]
    public void DelayLine_DelaysImpulseByExpectedSamples()
    {
        const int sr = 1000; // 1 sample per ms makes testing exact
        var dl = new DelayLineBuffer(sr, channels: 1, maxDelayMs: 200);
        dl.DelayMs = 20;
        dl.Clear();

        var buf = new float[50];
        buf[0] = 1.0f;
        dl.ProcessInPlace(buf, buf.Length);

        var peakIndex = Array.IndexOf(buf, buf.Max());
        Assert.InRange(peakIndex, 19, 21);
    }
}
