#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace UltraDES.PetriNets.Structural
{
    /// <summary>
    /// Internal Farkas / Martinez-Silva (1982) elimination engine with Colom-Silva (1991) / Fukuda-Prodon (1996)
    /// minimal-support adjacency pruning for computing the canonical minimal-support generating set of
    /// <c>{ y ∈ Z_&gt;=0^m \ {0} : y^T A = 0 }</c>.
    /// </summary>
    internal static class StructuralFarkas
    {
        public static List<int[]> ComputeMinimalSemipositiveInvariants(int[,] matrix, int maxRows)
        {
            if (maxRows <= 0)
                throw new ArgumentOutOfRangeException(nameof(maxRows), "Maximum row limit must be positive.");

            int m = matrix.GetLength(0);
            int n = matrix.GetLength(1);
            if (m == 0) return new List<int[]>();

            List<int[]> result;
            try
            {
                result = ComputeWithLong(matrix, m, n, maxRows);
            }
            catch (OverflowException)
            {
                result = ComputeWithBigInteger(matrix, m, n, maxRows);
            }

            result.Sort(CompareInvariantVectors);
            return result;
        }

        private sealed class LongRow
        {
            public readonly long[] D;
            public readonly long[] B;
            public readonly ulong[] Supp;

            public LongRow(long[] d, long[] b, ulong[] supp)
            {
                D = d;
                B = b;
                Supp = supp;
            }
        }

        private sealed class BigRow
        {
            public readonly BigInteger[] D;
            public readonly BigInteger[] B;
            public readonly ulong[] Supp;

            public BigRow(BigInteger[] d, BigInteger[] b, ulong[] supp)
            {
                D = d;
                B = b;
                Supp = supp;
            }
        }

        private static List<int[]> ComputeWithLong(int[,] matrix, int m, int n, int maxRows)
        {
            if (m > maxRows)
                throw new InvalidOperationException($"Invariant computation exceeded the maximum row limit of {maxRows}.");

            int words = (m + 63) >> 6;
            var rows = new List<LongRow>(m);
            for (int i = 0; i < m; i++)
            {
                var d = new long[m];
                d[i] = 1L;
                var b = new long[n];
                for (int j = 0; j < n; j++)
                    b[j] = matrix[i, j];
                var supp = new ulong[words];
                supp[i >> 6] = 1UL << (i & 63);
                rows.Add(new LongRow(d, b, supp));
            }

            var eliminated = new bool[n];
            int nonZeroEliminated = 0;

            for (int step = 0; step < n; step++)
            {
                if (rows.Count == 0) break;

                int col = SelectNextColumnLong(rows, eliminated, n);
                eliminated[col] = true;

                var zeroRows = new List<LongRow>();
                var posIndices = new List<int>();
                var negIndices = new List<int>();

                for (int r = 0; r < rows.Count; r++)
                {
                    long v = rows[r].B[col];
                    if (v == 0L)
                        zeroRows.Add(rows[r]);
                    else if (v > 0L)
                        posIndices.Add(r);
                    else
                        negIndices.Add(r);
                }

                if (posIndices.Count == 0 && negIndices.Count == 0)
                    continue;

                nonZeroEliminated++;
                int maxSupport = nonZeroEliminated + 1;

                var nextRows = new List<LongRow>(zeroRows.Count + Math.Min(posIndices.Count * negIndices.Count, 64));
                nextRows.AddRange(zeroRows);
                if (nextRows.Count > maxRows)
                    throw new InvalidOperationException($"Invariant computation exceeded the maximum row limit of {maxRows}.");

                if (posIndices.Count > 0 && negIndices.Count > 0)
                {
                    var index = new SupportIndex(m);
                    foreach (var row in rows) index.Add(row.Supp);
                    for (int pi = 0; pi < posIndices.Count; pi++)
                    {
                        int pIdx = posIndices[pi];
                        var pRow = rows[pIdx];
                        long bp = pRow.B[col];

                        for (int ni = 0; ni < negIndices.Count; ni++)
                        {
                            int qIdx = negIndices[ni];
                            var qRow = rows[qIdx];

                            // Algebraic rank bound: any extreme ray after nonZeroEliminated constraints
                            // has support cardinality at most nonZeroEliminated + 1.
                            int size = UnionPopCount(pRow.Supp, qRow.Supp);
                            if (size > maxSupport)
                                continue;

                            // Combinatorial adjacency test (Colom-Silva 1991 / Fukuda-Prodon 1996):
                            // (p, q) yields an extreme ray iff no other existing ray r has supp(r) ⊆ supp(p) ∪ supp(q).
                            if (index.HasOtherSubset(pRow.Supp, qRow.Supp, size))
                                continue;

                            long bq = checked(-qRow.B[col]);
                            long g = GcdLong(bp, bq);
                            long cp = bq / g;
                            long cq = bp / g;

                            var newD = new long[m];
                            long rowGcd = 0L;
                            for (int i = 0; i < m; i++)
                            {
                                long val = checked(cp * pRow.D[i] + cq * qRow.D[i]);
                                newD[i] = val;
                                if (val != 0L)
                                    rowGcd = rowGcd == 0L ? val : GcdLong(rowGcd, val);
                            }

                            var newB = new long[n];
                            for (int j = 0; j < n; j++)
                            {
                                if (eliminated[j]) continue;
                                newB[j] = checked(cp * pRow.B[j] + cq * qRow.B[j]);
                            }

                            if (rowGcd > 1L)
                            {
                                for (int i = 0; i < m; i++)
                                    newD[i] /= rowGcd;
                                for (int j = 0; j < n; j++)
                                {
                                    if (!eliminated[j])
                                        newB[j] /= rowGcd;
                                }
                            }

                            var newSupp = OrBitsets(pRow.Supp, qRow.Supp);
                            nextRows.Add(new LongRow(newD, newB, newSupp));
                            if (nextRows.Count > maxRows)
                                throw new InvalidOperationException($"Invariant computation exceeded the maximum row limit of {maxRows}.");
                        }
                    }
                }

                rows = nextRows;
            }

            var result = new List<int[]>(rows.Count);
            foreach (var row in rows)
            {
                var vec = new int[m];
                for (int i = 0; i < m; i++)
                {
                    if (row.D[i] > int.MaxValue)
                        throw new OverflowException("Minimal invariant weight exceeds Int32.MaxValue.");
                    vec[i] = (int)row.D[i];
                }
                result.Add(vec);
            }

            return result;
        }

        private static List<int[]> ComputeWithBigInteger(int[,] matrix, int m, int n, int maxRows)
        {
            if (m > maxRows)
                throw new InvalidOperationException($"Invariant computation exceeded the maximum row limit of {maxRows}.");

            int words = (m + 63) >> 6;
            var rows = new List<BigRow>(m);
            for (int i = 0; i < m; i++)
            {
                var d = new BigInteger[m];
                d[i] = BigInteger.One;
                var b = new BigInteger[n];
                for (int j = 0; j < n; j++)
                    b[j] = matrix[i, j];
                var supp = new ulong[words];
                supp[i >> 6] = 1UL << (i & 63);
                rows.Add(new BigRow(d, b, supp));
            }

            var eliminated = new bool[n];
            int nonZeroEliminated = 0;

            for (int step = 0; step < n; step++)
            {
                if (rows.Count == 0) break;

                int col = SelectNextColumnBig(rows, eliminated, n);
                eliminated[col] = true;

                var zeroRows = new List<BigRow>();
                var posIndices = new List<int>();
                var negIndices = new List<int>();

                for (int r = 0; r < rows.Count; r++)
                {
                    int s = rows[r].B[col].Sign;
                    if (s == 0)
                        zeroRows.Add(rows[r]);
                    else if (s > 0)
                        posIndices.Add(r);
                    else
                        negIndices.Add(r);
                }

                if (posIndices.Count == 0 && negIndices.Count == 0)
                    continue;

                nonZeroEliminated++;
                int maxSupport = nonZeroEliminated + 1;

                var nextRows = new List<BigRow>(zeroRows.Count + Math.Min(posIndices.Count * negIndices.Count, 64));
                nextRows.AddRange(zeroRows);
                if (nextRows.Count > maxRows)
                    throw new InvalidOperationException($"Invariant computation exceeded the maximum row limit of {maxRows}.");

                if (posIndices.Count > 0 && negIndices.Count > 0)
                {
                    var index = new SupportIndex(m);
                    foreach (var row in rows) index.Add(row.Supp);
                    for (int pi = 0; pi < posIndices.Count; pi++)
                    {
                        int pIdx = posIndices[pi];
                        var pRow = rows[pIdx];
                        var bp = pRow.B[col];

                        for (int ni = 0; ni < negIndices.Count; ni++)
                        {
                            int qIdx = negIndices[ni];
                            var qRow = rows[qIdx];

                            int size = UnionPopCount(pRow.Supp, qRow.Supp);
                            if (size > maxSupport)
                                continue;

                            if (index.HasOtherSubset(pRow.Supp, qRow.Supp, size))
                                continue;

                            var bq = BigInteger.Negate(qRow.B[col]);
                            var g = BigInteger.GreatestCommonDivisor(bp, bq);
                            var cp = bq / g;
                            var cq = bp / g;

                            var newD = new BigInteger[m];
                            var rowGcd = BigInteger.Zero;
                            for (int i = 0; i < m; i++)
                            {
                                var val = cp * pRow.D[i] + cq * qRow.D[i];
                                newD[i] = val;
                                if (!val.IsZero)
                                    rowGcd = rowGcd.IsZero ? val : BigInteger.GreatestCommonDivisor(rowGcd, val);
                            }

                            var newB = new BigInteger[n];
                            for (int j = 0; j < n; j++)
                            {
                                if (eliminated[j]) continue;
                                newB[j] = cp * pRow.B[j] + cq * qRow.B[j];
                            }

                            if (rowGcd > BigInteger.One)
                            {
                                for (int i = 0; i < m; i++)
                                    newD[i] /= rowGcd;
                                for (int j = 0; j < n; j++)
                                {
                                    if (!eliminated[j])
                                        newB[j] /= rowGcd;
                                }
                            }

                            var newSupp = OrBitsets(pRow.Supp, qRow.Supp);
                            nextRows.Add(new BigRow(newD, newB, newSupp));
                            if (nextRows.Count > maxRows)
                                throw new InvalidOperationException($"Invariant computation exceeded the maximum row limit of {maxRows}.");
                        }
                    }
                }

                rows = nextRows;
            }

            var result = new List<int[]>(rows.Count);
            foreach (var row in rows)
            {
                var vec = new int[m];
                for (int i = 0; i < m; i++)
                {
                    if (row.D[i] > int.MaxValue)
                        throw new OverflowException("Minimal invariant weight exceeds Int32.MaxValue.");
                    vec[i] = (int)row.D[i];
                }
                result.Add(vec);
            }

            return result;
        }

        private static int SelectNextColumnLong(List<LongRow> rows, bool[] eliminated, int n)
        {
            int bestCol = -1;
            long bestProduct = long.MaxValue;
            int bestNonZero = int.MaxValue;

            for (int j = 0; j < n; j++)
            {
                if (eliminated[j]) continue;
                int pos = 0, neg = 0;
                for (int r = 0; r < rows.Count; r++)
                {
                    long v = rows[r].B[j];
                    if (v > 0L) pos++;
                    else if (v < 0L) neg++;
                }

                long prod = (long)pos * neg;
                int nz = pos + neg;
                if (bestCol < 0 || prod < bestProduct || (prod == bestProduct && nz < bestNonZero))
                {
                    bestCol = j;
                    bestProduct = prod;
                    bestNonZero = nz;
                    if (prod == 0 && nz == 0) break;
                }
            }

            return bestCol;
        }

        private static int SelectNextColumnBig(List<BigRow> rows, bool[] eliminated, int n)
        {
            int bestCol = -1;
            long bestProduct = long.MaxValue;
            int bestNonZero = int.MaxValue;

            for (int j = 0; j < n; j++)
            {
                if (eliminated[j]) continue;
                int pos = 0, neg = 0;
                for (int r = 0; r < rows.Count; r++)
                {
                    int s = rows[r].B[j].Sign;
                    if (s > 0) pos++;
                    else if (s < 0) neg++;
                }

                long prod = (long)pos * neg;
                int nz = pos + neg;
                if (bestCol < 0 || prod < bestProduct || (prod == bestProduct && nz < bestNonZero))
                {
                    bestCol = j;
                    bestProduct = prod;
                    bestNonZero = nz;
                    if (prod == 0 && nz == 0) break;
                }
            }

            return bestCol;
        }

        // A subset's first set bit must occur in the candidate union. Index each
        // nonempty support once, and reject larger supports before comparing words.
        private sealed class SupportIndex
        {
            private readonly List<(ulong[] Bits, int Size)>?[] _byFirstBit;

            public SupportIndex(int dimension) => _byFirstBit = new List<(ulong[], int)>?[dimension];

            public void Add(ulong[] bits)
            {
                int word = 0;
                while (bits[word] == 0) word++;
                int first = word * 64 + FirstBit(bits[word]);
                int size = 0;
                for (int w = word; w < bits.Length; w++) size += PopCount(bits[w]);
                (_byFirstBit[first] ??= new()).Add((bits, size));
            }

            public bool HasOtherSubset(ulong[] p, ulong[] q, int size)
            {
                for (int w = 0; w < p.Length; w++)
                {
                    for (ulong bits = p[w] | q[w]; bits != 0; bits &= bits - 1)
                    {
                        var bucket = _byFirstBit[w * 64 + FirstBit(bits)];
                        if (bucket == null) continue;
                        foreach (var (candidate, count) in bucket)
                        {
                            if (count > size || candidate == p || candidate == q) continue;
                            int i = w;
                            while (i < p.Length && (candidate[i] & ~(p[i] | q[i])) == 0) i++;
                            if (i == p.Length) return true;
                        }
                    }
                }
                return false;
            }

            private static int FirstBit(ulong bits) => PopCount((bits & unchecked(0UL - bits)) - 1);
        }

        private static ulong[] OrBitsets(ulong[] a, ulong[] b)
        {
            var res = new ulong[a.Length];
            for (int w = 0; w < a.Length; w++)
                res[w] = a[w] | b[w];
            return res;
        }

        private static int UnionPopCount(ulong[] a, ulong[] b)
        {
            int count = 0;
            for (int w = 0; w < a.Length; w++)
                count += PopCount(a[w] | b[w]);
            return count;
        }

        private static int PopCount(ulong x)
        {
#if NET8_0_OR_GREATER
            return BitOperations.PopCount(x);
#else
            x -= (x >> 1) & 0x5555555555555555UL;
            x = (x & 0x3333333333333333UL) + ((x >> 2) & 0x3333333333333333UL);
            x = (x + (x >> 4)) & 0x0F0F0F0F0F0F0F0FUL;
            return (int)((x * 0x0101010101010101UL) >> 56);
#endif
        }

        private static long GcdLong(long a, long b)
        {
            if (a < 0) a = checked(-a);
            if (b < 0) b = checked(-b);
            while (b != 0L)
            {
                long t = a % b;
                a = b;
                b = t;
            }
            return a;
        }

        private static int CompareInvariantVectors(int[] a, int[] b)
        {
            // Order lexicographically by support indices, then by weights.
            int len = a.Length;
            for (int i = 0; i < len; i++)
            {
                bool aPos = a[i] > 0;
                bool bPos = b[i] > 0;
                if (aPos != bPos) return aPos ? -1 : 1;
            }
            for (int i = 0; i < len; i++)
            {
                int cmp = a[i].CompareTo(b[i]);
                if (cmp != 0) return cmp;
            }
            return 0;
        }
    }
}
