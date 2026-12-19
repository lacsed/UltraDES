using System;
#if NET8_0_OR_GREATER
using System.Numerics;
using Simd = System.Numerics.Vector;
#endif

namespace UltraDES.MaxPlus;

internal static class TropicalProduct
{
    // The caller initializes the flat result to the appropriate additive identity.
    internal static void Multiply(double[] a, double[] b, double[] result, int m, int p, int n, bool maximize)
    {
        var epsilon = maximize ? double.NegativeInfinity : double.PositiveInfinity;
        const int tile = 32;
        for (var ii = 0; ii < m; ii += tile)
        for (var kk = 0; kk < p; kk += tile)
        for (var jj = 0; jj < n; jj += 2 * tile)
        {
            var iEnd = Math.Min(ii + tile, m);
            var kEnd = Math.Min(kk + tile, p);
            var jEnd = Math.Min(jj + 2 * tile, n);
            for (var i = ii; i < iEnd; i++)
            {
                var rRow = i * n;
                for (var k = kk; k < kEnd; k++)
                {
                    var aik = a[i * p + k];
                    if (aik == epsilon) continue;
                    var bRow = k * n;
                    var j = jj;
#if NET8_0_OR_GREATER
                    // A finite broadcast can safely add either infinity. Top must use
                    // the scalar path so it never adds an opposite infinity (epsilon).
                    if (Simd.IsHardwareAccelerated && double.IsFinite(aik))
                    {
                        var left = new Vector<double>(aik);
                        for (; j <= jEnd - Vector<double>.Count; j += Vector<double>.Count)
                        {
                            var product = left + new Vector<double>(b, bRow + j);
                            var acc = new Vector<double>(result, rRow + j);
                            (maximize ? Simd.Max(acc, product) : Simd.Min(acc, product)).CopyTo(result, rRow + j);
                        }
                    }
#endif
                    for (; j < jEnd; j++)
                    {
                        var bkj = b[bRow + j];
                        if (bkj == epsilon) continue;
                        var product = aik + bkj;
                        ref var acc = ref result[rRow + j];
                        if (maximize ? product > acc : product < acc) acc = product;
                    }
                }
            }
        }
    }
}
