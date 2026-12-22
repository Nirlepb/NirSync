using System.Numerics;

namespace NirSync.Sync;

/// <summary>
/// Dependency-free iterative Cooley-Tukey radix-2 FFT / IFFT.
/// </summary>
public static class FftHelper
{
    public static int NextPowerOfTwo(int value)
    {
        if (value <= 1) return 1;
        var n = 1;
        while (n < value) n <<= 1;
        return n;
    }

    public static void Forward(Complex[] buffer) => Transform(buffer, inverse: false);

    public static void Inverse(Complex[] buffer) => Transform(buffer, inverse: true);

    private static void Transform(Complex[] buffer, bool inverse)
    {
        var n = buffer.Length;
        if (n == 0 || (n & (n - 1)) != 0)
            throw new ArgumentException("FFT length must be a power of two.", nameof(buffer));

        // Bit-reversal permutation
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
                j ^= bit;
            j ^= bit;

            if (i < j)
                (buffer[i], buffer[j]) = (buffer[j], buffer[i]);
        }

        var sign = inverse ? 1.0 : -1.0;
        for (var len = 2; len <= n; len <<= 1)
        {
            var angle = sign * 2.0 * Math.PI / len;
            var wLen = new Complex(Math.Cos(angle), Math.Sin(angle));

            for (var i = 0; i < n; i += len)
            {
                var w = Complex.One;
                var half = len >> 1;
                for (var j = 0; j < half; j++)
                {
                    var u = buffer[i + j];
                    var v = buffer[i + j + half] * w;
                    buffer[i + j] = u + v;
                    buffer[i + j + half] = u - v;
                    w *= wLen;
                }
            }
        }

        if (inverse)
        {
            var invN = 1.0 / n;
            for (var i = 0; i < n; i++)
                buffer[i] *= invN;
        }
    }
}
