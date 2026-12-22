namespace NirSync.Audio;

/// <summary>
/// Allocation-free single-producer single-consumer float ring buffer
/// designed for real-time audio threads.
/// </summary>
public sealed class LockFreeRingBuffer
{
    private readonly float[] _buffer;
    private readonly int _capacity;
    private int _writeIndex;
    private int _readIndex;
    private int _count;
    private long _underruns;
    private long _overruns;

    public LockFreeRingBuffer(int capacity)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        _capacity = capacity;
        _buffer = new float[capacity];
    }

    public int Capacity => _capacity;
    public int Count => Volatile.Read(ref _count);
    public long Underruns => Interlocked.Read(ref _underruns);
    public long Overruns => Interlocked.Read(ref _overruns);
    public double FillPercent => 100.0 * Count / _capacity;

    public void Clear()
    {
        Volatile.Write(ref _readIndex, 0);
        Volatile.Write(ref _writeIndex, 0);
        Volatile.Write(ref _count, 0);
    }

    public void ResetStats()
    {
        Interlocked.Exchange(ref _underruns, 0);
        Interlocked.Exchange(ref _overruns, 0);
    }

    /// <summary>
    /// Writes interleaved float samples. If the buffer overflows, oldest unread samples
    /// are dropped so live audio latency never grows unbounded.
    /// </summary>
    public void Write(ReadOnlySpan<float> samples)
    {
        var n = samples.Length;
        if (n == 0) return;

        var start = 0;
        if (n >= _capacity)
        {
            start = n - _capacity;
            Interlocked.Increment(ref _overruns);
            n = _capacity;
        }

        var available = _capacity - Volatile.Read(ref _count);
        if (n > available)
        {
            var toDrop = n - available;
            var oldRead = Volatile.Read(ref _readIndex);
            Volatile.Write(ref _readIndex, (oldRead + toDrop) % _capacity);
            Interlocked.Add(ref _count, -toDrop);
            Interlocked.Increment(ref _overruns);
        }

        var w = Volatile.Read(ref _writeIndex);
        for (var i = 0; i < n; i++)
        {
            _buffer[w] = samples[start + i];
            w++;
            if (w == _capacity) w = 0;
        }

        Volatile.Write(ref _writeIndex, w);
        Interlocked.Add(ref _count, n);
    }

    /// <summary>
    /// Reads up to <paramref name="destination"/>.Length samples. Any missing samples
    /// are zero-filled cleanly to prevent stale audio bursts.
    /// </summary>
    public int Read(Span<float> destination)
    {
        var requested = destination.Length;
        var current = Volatile.Read(ref _count);
        var toRead = Math.Min(requested, current);

        var r = Volatile.Read(ref _readIndex);
        for (var i = 0; i < toRead; i++)
        {
            destination[i] = _buffer[r];
            r++;
            if (r == _capacity) r = 0;
        }

        if (toRead > 0)
        {
            Volatile.Write(ref _readIndex, r);
            Interlocked.Add(ref _count, -toRead);
        }

        if (toRead < requested)
        {
            destination[toRead..].Clear();
            Interlocked.Increment(ref _underruns);
        }

        return toRead;
    }
}
