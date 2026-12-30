using NAudio.Wave;
using NirSync.Audio;
using Xunit;

namespace NirSync.Tests;

public sealed class AudioFormatConverterTests
{
    [Fact]
    public void ConvertToFloat_DecodesFloat32()
    {
        float[] src = [0.0f, 0.5f, -0.5f, 1.0f];
        var bytes = new byte[src.Length * 4];
        Buffer.BlockCopy(src, 0, bytes, 0, bytes.Length);
        var target = Array.Empty<float>();

        var count = AudioFormatConverter.ConvertToFloat(bytes, bytes.Length, WaveFormat.CreateIeeeFloatWaveFormat(48000, 2), ref target);

        Assert.Equal(4, count);
        Assert.Equal(0.5f, target[1], precision: 5);
        Assert.Equal(-0.5f, target[2], precision: 5);
    }

    [Fact]
    public void ConvertToFloat_DecodesPcm16()
    {
        var bytes = new byte[4];
        BitConverter.GetBytes((short)16384).CopyTo(bytes, 0);
        BitConverter.GetBytes((short)-16384).CopyTo(bytes, 2);
        var target = Array.Empty<float>();

        var count = AudioFormatConverter.ConvertToFloat(bytes, bytes.Length, new WaveFormat(48000, 16, 2), ref target);

        Assert.Equal(2, count);
        Assert.InRange(target[0], 0.499f, 0.501f);
        Assert.InRange(target[1], -0.501f, -0.499f);
    }

    [Fact]
    public void ConvertToFloat_DecodesPcm24()
    {
        // +0.5 in 24-bit signed little-endian = 0x400000
        byte[] bytes = [0x00, 0x00, 0x40, 0x00, 0x00, 0xC0];
        var target = Array.Empty<float>();

        var count = AudioFormatConverter.ConvertToFloat(bytes, bytes.Length, new WaveFormat(48000, 24, 2), ref target);

        Assert.Equal(2, count);
        Assert.InRange(target[0], 0.499f, 0.501f);
        Assert.InRange(target[1], -0.501f, -0.499f);
    }

    [Fact]
    public void ConvertToFloat_DecodesPcm32()
    {
        var bytes = new byte[8];
        BitConverter.GetBytes(1073741824).CopyTo(bytes, 0);  // +0.5
        BitConverter.GetBytes(-1073741824).CopyTo(bytes, 4); // -0.5
        var target = Array.Empty<float>();

        var count = AudioFormatConverter.ConvertToFloat(bytes, bytes.Length, new WaveFormat(48000, 32, 2), ref target);

        Assert.Equal(2, count);
        Assert.InRange(target[0], 0.499f, 0.501f);
        Assert.InRange(target[1], -0.501f, -0.499f);
    }
}
