// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace PaintClone;

/// <summary>Exact four-double-lane packing for the ordinary Denpa resampler.</summary>
internal static class DenpaResizeSimd
{
    internal static bool IsSupported => Avx.IsSupported && Sse41.IsSupported;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<double> Unpack(int pixel) =>
        Avx.ConvertToVector256Double(Sse41.ConvertToVector128Int32(Vector128.CreateScalarUnsafe(pixel).AsByte()));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Pack(int p00, int p10, int p01, int p11, double a, double b,
        double c, double d, double alpha)
    {
        // B, G, R execute the same left-associated double multiplies, adds and division
        // as the reference. FMA, replacing division with a reciprocal, or rearranging
        // the additions can round exact half-byte cases differently.
        var sum = Avx.Multiply(Unpack(p00), Vector256.Create(a));
        sum = Avx.Add(sum, Avx.Multiply(Unpack(p10), Vector256.Create(b)));
        sum = Avx.Add(sum, Avx.Multiply(Unpack(p01), Vector256.Create(c)));
        sum = Avx.Add(sum, Avx.Multiply(Unpack(p11), Vector256.Create(d)));
        // Each lane is a nonnegative weighted average of bytes. Rounding/truncation
        // already bounds it to 0–255 even if double error nudges 255 up by a few ulps.
        var bytes = Avx.ConvertToVector128Int32WithTruncation(Avx.Add(
            Avx.Divide(sum, Vector256.Create(alpha)), Vector256.Create(0.5)));
        return ((int)(alpha + 0.5) << 24) | (bytes.GetElement(2) << 16) |
            (bytes.GetElement(1) << 8) | bytes.GetElement(0);
    }
}
