namespace NirSync.Audio;

/// <summary>
/// Gentle tanh soft limiter preventing harsh digital clipping and reconnect pops.
/// </summary>
public static class SoftLimiter
{
    private const float Knee = 0.85f;
    private const float Headroom = 1.0f - Knee;

    public static float Process(float sample)
    {
        if (sample > Knee)
            return Knee + Headroom * MathF.Tanh((sample - Knee) / Headroom);
        if (sample < -Knee)
            return -Knee - Headroom * MathF.Tanh((-sample - Knee) / Headroom);
        return sample;
    }

    public static void ProcessInPlace(Span<float> buffer)
    {
        for (var i = 0; i < buffer.Length; i++)
            buffer[i] = Process(buffer[i]);
    }
}
