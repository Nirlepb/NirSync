using System.Runtime.InteropServices;
using NAudio.Wave;

namespace NirSync.Audio;

/// <summary>
/// Converts common Windows PCM and IEEE float capture buffers into normalized float samples.
/// </summary>
public static class AudioFormatConverter
{
    public static int ConvertToFloat(byte[] buffer, int bytesRecorded, WaveFormat format, ref float[] target)
    {
        if (bytesRecorded <= 0) return 0;

        if (format.Encoding == WaveFormatEncoding.IeeeFloat && format.BitsPerSample == 32)
        {
            var count = bytesRecorded / 4;
            if (target.Length < count) target = new float[count];
            Buffer.BlockCopy(buffer, 0, target, 0, count * 4);
            return count;
        }

        if (format.Encoding == WaveFormatEncoding.Pcm && format.BitsPerSample == 16)
        {
            var count = bytesRecorded / 2;
            if (target.Length < count) target = new float[count];
            var shorts = MemoryMarshal.Cast<byte, short>(buffer.AsSpan(0, count * 2));
            for (var i = 0; i < count; i++)
                target[i] = shorts[i] / 32768f;
            return count;
        }

        if (format.Encoding == WaveFormatEncoding.Pcm && format.BitsPerSample == 32)
        {
            var count = bytesRecorded / 4;
            if (target.Length < count) target = new float[count];
            var ints = MemoryMarshal.Cast<byte, int>(buffer.AsSpan(0, count * 4));
            for (var i = 0; i < count; i++)
                target[i] = ints[i] / 2147483648f;
            return count;
        }

        if (format.Encoding == WaveFormatEncoding.Pcm && format.BitsPerSample == 24)
        {
            var count = bytesRecorded / 3;
            if (target.Length < count) target = new float[count];
            for (var i = 0; i < count; i++)
            {
                var idx = i * 3;
                var val = (buffer[idx + 2] << 24 | buffer[idx + 1] << 16 | buffer[idx] << 8) >> 8;
                target[i] = val / 8388608f;
            }
            return count;
        }

        if (format.Encoding == WaveFormatEncoding.Extensible && format is WaveFormatExtensible ext)
        {
            return ConvertToFloat(buffer, bytesRecorded, ext.ToStandardWaveFormat(), ref target);
        }

        return 0;
    }
}
