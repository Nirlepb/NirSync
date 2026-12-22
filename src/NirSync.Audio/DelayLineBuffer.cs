namespace NirSync.Audio;

/// <summary>
/// Allocation-free stereo/multi-channel millisecond delay line with smooth
/// crossfade when delay time changes live (prevents clicks and pops while dragging slider).
/// </summary>
public sealed class DelayLineBuffer
{
    private readonly float[] _buffer;
    private readonly int _channels;
    private readonly int _sampleRate;
    private readonly int _maxFrames;
    private int _writeFrame;

    private double _currentDelayFrames;
    private double _targetDelayFrames;

    public DelayLineBuffer(int sampleRate, int channels, double maxDelayMs = 1500.0)
    {
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (channels <= 0) throw new ArgumentOutOfRangeException(nameof(channels));
        if (maxDelayMs <= 0) throw new ArgumentOutOfRangeException(nameof(maxDelayMs));

        _sampleRate = sampleRate;
        _channels = channels;
        _maxFrames = (int)Math.Ceiling(sampleRate * maxDelayMs / 1000.0) + 4;
        _buffer = new float[_maxFrames * _channels];
    }

    public double MaxDelayMs => (_maxFrames - 4) * 1000.0 / _sampleRate;

    public double DelayMs
    {
        get => Volatile.Read(ref _targetDelayFrames) * 1000.0 / _sampleRate;
        set
        {
            var clampedMs = Math.Clamp(value, 0.0, MaxDelayMs);
            var frames = clampedMs * _sampleRate / 1000.0;
            Volatile.Write(ref _targetDelayFrames, frames);
        }
    }

    public void Clear()
    {
        Array.Clear(_buffer, 0, _buffer.Length);
        _writeFrame = 0;
        _currentDelayFrames = Volatile.Read(ref _targetDelayFrames);
    }

    /// <summary>
    /// Processes interleaved samples in place.
    /// </summary>
    public void ProcessInPlace(Span<float> interleaved, int sampleCount)
    {
        var frameCount = sampleCount / _channels;
        var target = Volatile.Read(ref _targetDelayFrames);

        // Smooth ramp (~20 ms time constant) eliminates zipper noise while adjusting slider
        var maxStepPerFrame = Math.Max(0.25, 0.02);

        for (var f = 0; f < frameCount; f++)
        {
            var diff = target - _currentDelayFrames;
            if (Math.Abs(diff) <= 0.01)
            {
                _currentDelayFrames = target;
            }
            else if (Math.Abs(diff) > _sampleRate * 0.05)
            {
                // Large jump (e.g. applying auto-sync result): snap smoothly across small step
                _currentDelayFrames += Math.Sign(diff) * Math.Min(Math.Abs(diff), 8.0);
            }
            else
            {
                _currentDelayFrames += Math.Clamp(diff, -maxStepPerFrame, maxStepPerFrame);
            }

            var readPos = _writeFrame - _currentDelayFrames;
            if (readPos < 0) readPos += _maxFrames;
            var r0 = (int)readPos;
            var r1 = r0 + 1;
            if (r1 >= _maxFrames) r1 = 0;
            var frac = (float)(readPos - r0);

            var baseIdx = f * _channels;
            var writeBase = _writeFrame * _channels;
            var readBase0 = r0 * _channels;
            var readBase1 = r1 * _channels;

            for (var c = 0; c < _channels; c++)
            {
                var input = interleaved[baseIdx + c];
                _buffer[writeBase + c] = input;

                if (_currentDelayFrames < 0.05)
                {
                    interleaved[baseIdx + c] = input;
                }
                else
                {
                    var s0 = _buffer[readBase0 + c];
                    var s1 = _buffer[readBase1 + c];
                    interleaved[baseIdx + c] = s0 + (s1 - s0) * frac;
                }
            }

            _writeFrame++;
            if (_writeFrame >= _maxFrames) _writeFrame = 0;
        }
    }
}
