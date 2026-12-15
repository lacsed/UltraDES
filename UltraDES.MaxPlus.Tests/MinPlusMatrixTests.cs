using System.Globalization;
using Xunit;

namespace UltraDES.MaxPlus.Tests;

public class MinPlusMatrixTests
{
    private static MinPlusMatrix RandomNonNegative(Random rng, int rows, int cols, double density = 0.7)
    {
        var d = new double[rows, cols];
        for (var i = 0; i < rows; i++)
            for (var j = 0; j < cols; j++)
                d[i, j] = rng.NextDouble() < density ? rng.Next(0, 12) : double.PositiveInfinity;
        return new MinPlusMatrix(d);
    }

    /// <summary>
    /// Independent all-pairs shortest paths via Bellman–Ford from every source, under the Baccelli
    /// convention (A[i, j] finite is arc j → i). Returns dist[source, target].
    /// </summary>
    private static double[,] BellmanFordAllPairs(MinPlusMatrix a)
    {
        var n = a.Rows;
        var arcs = new List<(int From, int To, double W)>();
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
                if (!a[i, j].IsEpsilon)
                    arcs.Add((j, i, a[i, j].Value)); // arc j -> i

        var dist = new double[n, n];
        for (var s = 0; s < n; s++)
        {
            var d = new double[n];
            Array.Fill(d, double.PositiveInfinity);
            d[s] = 0.0;
            for (var iter = 0; iter < n - 1; iter++)
            {
                var changed = false;
                foreach (var (from, to, w) in arcs)
                {
                    if (double.IsPositiveInfinity(d[from])) continue;
                    var cand = d[from] + w;
                    if (cand < d[to]) { d[to] = cand; changed = true; }
                }
                if (!changed) break;
            }
            for (var t = 0; t < n; t++) dist[s, t] = d[t];
        }
        return dist;
    }

    [Fact]
    public void Constructors_Indexer_Dimensions()
    {
        var scalars = new MinPlus[,] { { 1, 2 }, { 3, 4 } };
        var a = new MinPlusMatrix(scalars);
        Assert.Equal(2, a.Rows);
        Assert.Equal(2, a.Columns);
        Assert.True(a.IsSquare);
        Assert.Equal(new MinPlus(1), a[0, 0]);
        Assert.Equal(new MinPlus(4), a[1, 1]);

        var doubles = new MinPlusMatrix(new double[,] { { 0, double.PositiveInfinity }, { -0.0, 5 } });
        Assert.Equal(MinPlus.E, doubles[0, 0]);
        Assert.Equal(MinPlus.Epsilon, doubles[0, 1]);
        Assert.Equal(MinPlus.E, doubles[1, 0]); // negative zero normalized
        Assert.Equal(new MinPlus(5), doubles[1, 1]);

        var zero = new MinPlusMatrix(2, 3);
        Assert.Equal(2, zero.Rows);
        Assert.Equal(3, zero.Columns);
        Assert.False(zero.IsSquare);
        Assert.All(Enumerable.Range(0, 2).SelectMany(r => Enumerable.Range(0, 3).Select(c => zero[r, c])),
            v => Assert.True(v.IsEpsilon));
        Assert.Equal(zero, MinPlusMatrix.Zero(2, 3));

        Assert.Throws<ArgumentNullException>(() => new MinPlusMatrix((MinPlus[,])null!));
        Assert.Throws<ArgumentNullException>(() => new MinPlusMatrix((double[,])null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MinPlusMatrix(new double[,] { { double.NaN } }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MinPlusMatrix(-1, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => a[2, 0]);
        Assert.Throws<ArgumentOutOfRangeException>(() => a[0, -1]);
    }

    [Fact]
    public void Identity_IsMultiplicativeUnit()
    {
        var e = MinPlusMatrix.Identity(3);
        for (var i = 0; i < 3; i++)
            for (var j = 0; j < 3; j++)
                Assert.Equal(i == j ? MinPlus.E : MinPlus.Epsilon, e[i, j]);

        var a = RandomNonNegative(new Random(1), 3, 3);
        Assert.Equal(a, e * a);
        Assert.Equal(a, a * e);
        Assert.Equal(MinPlusMatrix.Identity(0), MinPlusMatrix.Zero(0, 0));
    }

    [Fact]
    public void FromRows_DoubleAndScalar()
    {
        var a = MinPlusMatrix.FromRows(new[] { 1.0, 2.0 }, new[] { 3.0, 4.0 });
        Assert.Equal(new MinPlusMatrix(new double[,] { { 1, 2 }, { 3, 4 } }), a);

        var b = MinPlusMatrix.FromRows(new[] { new MinPlus(1), new MinPlus(2) }, new[] { new MinPlus(3), new MinPlus(4) });
        Assert.Equal(a, b);

        Assert.Equal(MinPlusMatrix.Zero(0, 0), MinPlusMatrix.FromRows(Array.Empty<double[]>()));
        Assert.Throws<ArgumentException>(() => MinPlusMatrix.FromRows(new[] { 1.0 }, new[] { 2.0, 3.0 }));
        Assert.Throws<ArgumentNullException>(() => MinPlusMatrix.FromRows(new double[][] { null! }));
        Assert.Throws<ArgumentOutOfRangeException>(() => MinPlusMatrix.FromRows(new[] { double.NaN }));
    }

    [Fact]
    public void Parse_ToString_RoundTrips_WithSymbolicElements()
    {
        var a = MinPlusMatrix.Parse("[3 7; 2 4]");
        Assert.Equal(new MinPlus(3), a[0, 0]);
        Assert.Equal("[3 7; 2 4]", a.ToString());

        var symbolic = MinPlusMatrix.Parse("[ε e; ⊤ 5]");
        Assert.Equal(MinPlus.Epsilon, symbolic[0, 0]); // +∞
        Assert.Equal(MinPlus.E, symbolic[0, 1]);       // 0
        Assert.Equal(MinPlus.Top, symbolic[1, 0]);     // -∞
        Assert.Equal(new MinPlus(5), symbolic[1, 1]);
        Assert.Equal("[ε e; ⊤ 5]", symbolic.ToString());
        Assert.Equal(symbolic, MinPlusMatrix.Parse(symbolic.ToString()));

        // "inf" is ε (+∞) and "-inf" is ⊤ (−∞) in min-plus.
        Assert.Equal(MinPlus.Epsilon, MinPlusMatrix.Parse("[inf]")[0, 0]);
        Assert.Equal(MinPlus.Top, MinPlusMatrix.Parse("[-inf]")[0, 0]);

        Assert.Equal(MinPlusMatrix.Zero(0, 0), MinPlusMatrix.Parse("[]"));
        Assert.Equal("[]", MinPlusMatrix.Zero(0, 0).ToString());
        Assert.Equal("[0 5]", MinPlusMatrix.Parse("[e 5]").ToString("E", CultureInfo.InvariantCulture));

        Assert.False(MinPlusMatrix.TryParse("[1 2", out _));
        Assert.False(MinPlusMatrix.TryParse("[1; 2 3]", out _));
        Assert.False(MinPlusMatrix.TryParse("[NaN]", out _));
        Assert.Throws<FormatException>(() => MinPlusMatrix.Parse("[1; 2 3]"));
        Assert.Throws<ArgumentNullException>(() => MinPlusMatrix.Parse(null!));
    }

    [Fact]
    public void Addition_IsEntrywiseMinimum()
    {
        var a = MinPlusMatrix.Parse("[1 5; ε 2]");
        var b = MinPlusMatrix.Parse("[3 2; 4 ε]");
        var sum = a + b;
        Assert.Equal(new MinPlus(1), sum[0, 0]);
        Assert.Equal(new MinPlus(2), sum[0, 1]);
        Assert.Equal(new MinPlus(4), sum[1, 0]);
        Assert.Equal(new MinPlus(2), sum[1, 1]);
        Assert.Equal(a, a + MinPlusMatrix.Zero(2, 2)); // ε is additive identity
        Assert.Throws<ArgumentException>(() => a + MinPlusMatrix.Zero(3, 3));
    }

    [Fact]
    public void Product_IsMinPlusDistanceProduct()
    {
        var a = MinPlusMatrix.Parse("[1 2; 3 4]");
        var b = MinPlusMatrix.Parse("[5 6; 7 8]");
        var p = a * b;
        Assert.Equal(new MinPlus(6), p[0, 0]); // min(1+5, 2+7)
        Assert.Equal(new MinPlus(7), p[0, 1]); // min(1+6, 2+8)
        Assert.Equal(new MinPlus(8), p[1, 0]); // min(3+5, 4+7)
        Assert.Equal(new MinPlus(9), p[1, 1]); // min(3+6, 4+8)

        // ε = +∞ absorbing, even against ⊤ = −∞.
        var eps = MinPlusMatrix.Parse("[ε ⊤]");
        var top = MinPlusMatrix.Parse("[⊤; ε]");
        Assert.Equal(MinPlus.Epsilon, (eps * top)[0, 0]);

        Assert.Throws<ArgumentException>(() => a * MinPlusMatrix.Zero(3, 2));
    }

    [Fact]
    public void Power_MatchesRepeatedMultiplication()
    {
        var a = MinPlusMatrix.Parse("[1 2; 3 0]");
        Assert.Equal(MinPlusMatrix.Identity(2), a ^ 0);
        Assert.Equal(a, a ^ 1);
        Assert.Equal(a * a, a ^ 2);
        Assert.Equal(a * a * a, a ^ 3);
        Assert.Equal(a * a * a * a, a.Power(4));
        Assert.Throws<InvalidOperationException>(() => MinPlusMatrix.Zero(2, 3).Power(2));
        Assert.Throws<ArgumentOutOfRangeException>(() => a.Power(-1));
    }

    [Fact]
    public void ScalarMultiplication_AddsToFiniteEntries()
    {
        var a = MinPlusMatrix.Parse("[1 ε; ⊤ 2]");
        var scaled = new MinPlus(3) * a;
        Assert.Equal(new MinPlus(4), scaled[0, 0]);
        Assert.Equal(MinPlus.Epsilon, scaled[0, 1]); // ε stays ε
        Assert.Equal(MinPlus.Top, scaled[1, 0]);     // ⊤ + 3 = ⊤
        Assert.Equal(new MinPlus(5), scaled[1, 1]);
        Assert.Equal(scaled, a * new MinPlus(3));
        Assert.Equal(MinPlusMatrix.Zero(2, 2), MinPlus.Epsilon * a); // ε scalar annihilates
    }

    [Fact]
    public void Transpose_ReversesProduct()
    {
        var rng = new Random(7);
        var a = RandomNonNegative(rng, 2, 3);
        var b = RandomNonNegative(rng, 3, 4);
        Assert.Equal((a * b).Transpose(), b.Transpose() * a.Transpose());
        var t = a.Transpose();
        Assert.Equal(3, t.Rows);
        Assert.Equal(2, t.Columns);
        Assert.Equal(a[0, 2], t[2, 0]);
        Assert.Equal(a, a.Transpose().Transpose());
    }

    [Fact]
    public void With_Deconstruct_AreImmutable()
    {
        var a = MinPlusMatrix.Parse("[1 2; 3 4]");
        var updated = a.With(0, 1, 9);
        Assert.Equal(new MinPlus(2), a[0, 1]);
        Assert.Equal(new MinPlus(9), updated[0, 1]);
        var (r, c) = a;
        Assert.Equal(2, r);
        Assert.Equal(2, c);
        Assert.Throws<ArgumentOutOfRangeException>(() => a.With(5, 0, 1));
    }

    [Fact]
    public void Equality_HashCode_ApproximatelyEquals()
    {
        var a = MinPlusMatrix.Parse("[1 2; 3 4]");
        var b = MinPlusMatrix.Parse("[1 2; 3 4]");
        Assert.True(a == b);
        Assert.False(a != b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.True(a.Equals((object)b));
        Assert.False(a.Equals(MinPlusMatrix.Parse("[1 2; 3 5]")));
        Assert.False(a.Equals(null));
        Assert.False(a.ApproximatelyEquals(null));

        var close = MinPlusMatrix.Parse("[1 2; 3 4.0000000001]");
        Assert.True(a.ApproximatelyEquals(close));
        Assert.False(a.ApproximatelyEquals(close, 0.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => a.ApproximatelyEquals(b, -1));
    }

    [Fact]
    public void Star_AgreesWithBellmanFord_OnSeededRandomMatrices()
    {
        for (var seed = 0; seed < 25; seed++)
        {
            var rng = new Random(seed);
            var n = rng.Next(1, 7);
            var a = RandomNonNegative(rng, n, n, 0.6);
            var star = a.Star();
            var dist = BellmanFordAllPairs(a);
            for (var i = 0; i < n; i++)
                for (var j = 0; j < n; j++)
                    Assert.True(MaxPlusTolerance.AreClose(dist[j, i], star[i, j].Value, 1e-9),
                        $"seed {seed}: star[{i},{j}]={star[i, j].Value} vs dist[{j},{i}]={dist[j, i]}");
            // Reflexive diagonal is e = 0.
            for (var i = 0; i < n; i++) Assert.Equal(MinPlus.E, star[i, i]);
        }
    }

    [Fact]
    public void Star_HandlesNegativeEdgesWithoutNegativeCircuit()
    {
        // DAG: arcs 1→0 (weight 5) and 2→1 (weight -2); no circuit.
        var a = MinPlusMatrix.Parse("[ε 5 ε; ε ε -2; ε ε ε]");
        var star = a.Star();
        var dist = BellmanFordAllPairs(a);
        for (var i = 0; i < 3; i++)
            for (var j = 0; j < 3; j++)
                Assert.True(MaxPlusTolerance.AreClose(dist[j, i], star[i, j].Value, 1e-9));
        Assert.Equal(new MinPlus(3), star[0, 2]); // 2→1→0: -2 + 5 = 3
    }

    [Fact]
    public void Star_ThrowsOnNegativeCircuit_AndTryStarReturnsFalse()
    {
        var a = MinPlusMatrix.Parse("[ε -1; -1 ε]"); // circuit 0→1→0 weight -2
        Assert.Throws<InvalidOperationException>(() => a.Star());
        Assert.False(a.TryStar(out var star));
        Assert.Null(star);

        Assert.Throws<InvalidOperationException>(() => MinPlusMatrix.Zero(2, 3).Star());
        Assert.Throws<InvalidOperationException>(() => MinPlusMatrix.Parse("[⊤]").Star());
        Assert.False(MinPlusMatrix.Parse("[⊤]").TryStar(out _));
    }

    [Fact]
    public void Star_SatisfiesFixedPointIdentity()
    {
        var a = MinPlusMatrix.Parse("[ε 2; 3 ε]");
        var s = a.Star();
        var e = MinPlusMatrix.Identity(2);
        Assert.True((e + a * s).ApproximatelyEquals(s));
        Assert.True((e + s * a).ApproximatelyEquals(s));
        Assert.Equal(MinPlusMatrix.Zero(0, 0), MinPlusMatrix.Zero(0, 0).Star());
    }

    [Fact]
    public void Conversions_RoundTrip_ByNegationWithoutTranspose()
    {
        var max = MaxPlusMatrix.Parse("[3 7; 2 4]");
        var min = (MinPlusMatrix)max;
        Assert.Equal(new MinPlus(-3), min[0, 0]);
        Assert.Equal(new MinPlus(-7), min[0, 1]); // NOT transposed
        Assert.Equal(new MinPlus(-2), min[1, 0]);
        Assert.Equal(max, (MaxPlusMatrix)min);

        var special = MaxPlusMatrix.Parse("[ε e; ⊤ 5]");
        var dual = (MinPlusMatrix)special;
        Assert.Equal(MinPlus.Epsilon, dual[0, 0]); // -(-∞) = +∞
        Assert.Equal(MinPlus.E, dual[0, 1]);
        Assert.Equal(MinPlus.Top, dual[1, 0]);     // -(+∞) = -∞
        Assert.Equal(special, (MaxPlusMatrix)dual);

        Assert.Throws<ArgumentNullException>(() => (MinPlusMatrix)(MaxPlusMatrix)null!);
        Assert.Throws<ArgumentNullException>(() => (MaxPlusMatrix)(MinPlusMatrix)null!);
    }

    [Fact]
    public void Conversions_IntertwineSumAndProduct()
    {
        var rng = new Random(11);
        var a = TestMatrices.Random(rng, 3, 3, 0.7, integer: true);
        var b = TestMatrices.Random(rng, 3, 3, 0.7, integer: true);
        var da = (MinPlusMatrix)a;
        var db = (MinPlusMatrix)b;
        Assert.Equal((MinPlusMatrix)(a + b), da + db);
        Assert.Equal((MinPlusMatrix)(a * b), da * db);
        Assert.Equal((MinPlusMatrix)(a ^ 3), da ^ 3);
    }

    [Fact]
    public void Star_Duality_MaxPlusStarNegatesToMinPlusStar()
    {
        // Max-plus matrix with all circuits ≤ 0 so both stars exist.
        var max = MaxPlusMatrix.Parse("[ε -2; -3 ε]"); // circuit weight -5 ≤ 0
        var min = (MinPlusMatrix)max;                  // circuit weight +5 ≥ 0
        var maxStar = max.Star();
        var minStar = min.Star();
        Assert.Equal((MinPlusMatrix)maxStar, minStar);
    }
}
