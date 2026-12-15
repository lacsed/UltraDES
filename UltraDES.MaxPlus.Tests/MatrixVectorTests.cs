using System.Globalization;
using Xunit;

namespace UltraDES.MaxPlus.Tests;

public class MatrixVectorTests
{
    private static MaxPlusMatrix RandomMatrix(Random rng, int rows, int cols, bool includeTop = false)
    {
        var data = new MaxPlus[rows, cols];
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                var p = rng.NextDouble();
                if (p < 0.25) data[r, c] = MaxPlus.Epsilon;
                else if (includeTop && p < 0.35) data[r, c] = MaxPlus.Top;
                else data[r, c] = rng.Next(-10, 15);
            }
        }
        return new MaxPlusMatrix(data);
    }

    private static MaxPlusVector RandomVector(Random rng, int length, bool includeTop = false)
    {
        var data = new MaxPlus[length];
        for (var i = 0; i < length; i++)
        {
            var p = rng.NextDouble();
            if (p < 0.25) data[i] = MaxPlus.Epsilon;
            else if (includeTop && p < 0.35) data[i] = MaxPlus.Top;
            else data[i] = rng.Next(-10, 15);
        }
        return new MaxPlusVector(data);
    }

    [Fact]
    public void TextbookRunningExample_ParseCollectionExpressionAndProduct()
    {
        // Heidergott, Olsder & van der Woude (2006) running example
        var A = MaxPlusMatrix.Parse("[3 7; 2 4]");
        MaxPlusVector x0 = [0, 0];
        var x1 = A * x0;

        Assert.Equal(MaxPlusVector.Create([7, 4]), x1);
        Assert.Equal(new MaxPlus(7), x1[0]);
        Assert.Equal(new MaxPlus(4), x1[1]);

        var (r, c) = A;
        Assert.Equal(2, r);
        Assert.Equal(2, c);
        Assert.True(A.IsSquare);
    }

    [Fact]
    public void Vector_FactoriesConstructorsAndAccessors()
    {
        var eps = MaxPlusVector.Epsilon(3);
        Assert.Equal(3, eps.Length);
        Assert.Equal(3, eps.Count);
        Assert.All(eps, v => Assert.True(v.IsEpsilon));

        var unit = MaxPlusVector.Unit(3);
        Assert.All(unit, v => Assert.True(v.IsE));

        var top = MaxPlusVector.Top(2);
        Assert.All(top, v => Assert.True(v.IsTop));

        var basis = MaxPlusVector.Basis(4, 2);
        Assert.Equal(MaxPlus.Epsilon, basis[0]);
        Assert.Equal(MaxPlus.Epsilon, basis[1]);
        Assert.Equal(MaxPlus.E, basis[2]);
        Assert.Equal(MaxPlus.Epsilon, basis[3]);

        var fromDoubles = MaxPlusVector.FromValues(new[] { -0.0, 2.5, double.NegativeInfinity, double.PositiveInfinity });
        Assert.Equal(MaxPlus.E, fromDoubles[0]);
        Assert.Equal(new MaxPlus(2.5), fromDoubles[1]);
        Assert.Equal(MaxPlus.Epsilon, fromDoubles[2]);
        Assert.Equal(MaxPlus.Top, fromDoubles[3]);

        // Immutability via With
        var updated = unit.With(1, 5);
        Assert.Equal(MaxPlus.E, unit[1]);
        Assert.Equal(new MaxPlus(5), updated[1]);

        // Max & Min
        MaxPlusVector v = [MaxPlus.Epsilon, -3, 0, 12];
        Assert.Equal(new MaxPlus(12), v.Max());
        Assert.Equal(MaxPlus.Epsilon, v.Min());

        Assert.Throws<ArgumentOutOfRangeException>(() => new MaxPlusVector(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => MaxPlusVector.FromValues(new[] { double.NaN }));
        Assert.Throws<ArgumentOutOfRangeException>(() => MaxPlusVector.Basis(3, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => v[4]);
        Assert.Throws<ArgumentOutOfRangeException>(() => v.With(-1, 0));
    }

    [Fact]
    public void Vector_ParseAndFormat_RoundTrips()
    {
        var v1 = MaxPlusVector.Parse("[0 3 ε ⊤]");
        var v2 = MaxPlusVector.Parse("[e, 3, eps, top]");
        Assert.Equal(v1, v2);
        Assert.Equal(v1.GetHashCode(), v2.GetHashCode());
        Assert.Equal("[e 3 ε ⊤]", v1.ToString());
        Assert.Equal("[0 3 ε ⊤]", v1.ToString("E", CultureInfo.InvariantCulture));
        Assert.Equal(v1, MaxPlusVector.Parse(v1.ToString()));

        var empty = MaxPlusVector.Parse("[]");
        Assert.Equal(0, empty.Length);
        Assert.Equal("[]", empty.ToString());

        Assert.False(MaxPlusVector.TryParse("", out _));
        Assert.False(MaxPlusVector.TryParse("   ", out _));
        Assert.False(MaxPlusVector.TryParse("[1; 2]", out _));
        Assert.False(MaxPlusVector.TryParse("[1 2", out _));
        Assert.False(MaxPlusVector.TryParse("[NaN]", out _));
        Assert.Throws<FormatException>(() => MaxPlusVector.Parse("[1; 2]"));
    }

    [Fact]
    public void Matrix_ConstructorsFactoriesParseFormatAndSlicing()
    {
        var a = MaxPlusMatrix.FromRows(
            new[] { 1.0, double.NegativeInfinity, -0.0 },
            new[] { double.PositiveInfinity, 4.5, -2.0 });
        var b = MaxPlusMatrix.FromRows(
            new MaxPlus[] { 1, MaxPlus.Epsilon, MaxPlus.E },
            new MaxPlus[] { MaxPlus.Top, 4.5, -2 });
        var c = new MaxPlusMatrix(new double[,] { { 1, double.NegativeInfinity, 0 }, { double.PositiveInfinity, 4.5, -2 } });
        var d = MaxPlusMatrix.Parse("[1 ε e; ⊤ 4.5 -2]");
        var e = MaxPlusMatrix.Parse("1, eps, 0\ntop, 4.5, -2");

        Assert.Equal(a, b);
        Assert.Equal(a, c);
        Assert.Equal(a, d);
        Assert.Equal(a, e);
        Assert.Equal(a.GetHashCode(), d.GetHashCode());
        Assert.Equal(a, MaxPlusMatrix.Parse(a.ToString()));
        Assert.Equal("[1 ε e; ⊤ 4.5 -2]", a.ToString());
        Assert.Equal("[1 ε 0; ⊤ 4.5 -2]", a.ToString("E", CultureInfo.InvariantCulture));

        Assert.Equal(MaxPlusVector.Create([1, MaxPlus.Epsilon, MaxPlus.E]), a.Row(0));
        Assert.Equal(MaxPlusVector.Create([MaxPlus.Epsilon, 4.5]), a.Column(1));

        // Immutability via With
        var updated = a.With(0, 1, 9);
        Assert.Equal(MaxPlus.Epsilon, a[0, 1]);
        Assert.Equal(new MaxPlus(9), updated[0, 1]);

        // Error cases
        Assert.Throws<ArgumentException>(() => MaxPlusMatrix.FromRows(new[] { 1.0, 2.0 }, new[] { 3.0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MaxPlusMatrix(new double[,] { { double.NaN } }));
        Assert.Throws<FormatException>(() => MaxPlusMatrix.Parse("[1 2; 3]"));
        Assert.False(MaxPlusMatrix.TryParse("", out _));
        Assert.False(MaxPlusMatrix.TryParse("[1 2; 3 4", out _));
        Assert.Throws<InvalidOperationException>(() => a.Power(2));
        Assert.Throws<ArgumentOutOfRangeException>(() => MaxPlusMatrix.Identity(2).Power(-1));
    }

    [Fact]
    public void MatrixAndVector_AlgebraicLaws_HoldOnSeededRandomData()
    {
        var rng = new Random(1234);
        for (var trial = 0; trial < 25; trial++)
        {
            var m = rng.Next(1, 6);
            var p = rng.Next(1, 6);
            var n = rng.Next(1, 6);
            var A = RandomMatrix(rng, m, p);
            var A2 = RandomMatrix(rng, m, p);
            var B = RandomMatrix(rng, p, n);
            var B2 = RandomMatrix(rng, p, n);
            var C = RandomMatrix(rng, n, rng.Next(1, 6));
            var x = RandomVector(rng, p);
            var y = RandomVector(rng, n);
            MaxPlus s = rng.Next(-5, 6);

            // Addition laws
            Assert.Equal(A + A2, A2 + A);
            Assert.Equal(A, A + A);
            Assert.Equal(A, A + MaxPlusMatrix.Zero(m, p));

            // Identity & zero for multiplication
            Assert.Equal(A, MaxPlusMatrix.Identity(m) * A);
            Assert.Equal(A, A * MaxPlusMatrix.Identity(p));
            Assert.Equal(MaxPlusMatrix.Zero(m, n), MaxPlusMatrix.Zero(m, p) * B);
            Assert.Equal(MaxPlusMatrix.Zero(m, n), A * MaxPlusMatrix.Zero(p, n));

            // Associativity & distributivity
            Assert.Equal((A * B) * C, A * (B * C));
            Assert.Equal(A * (B + B2), (A * B) + (A * B2));
            Assert.Equal((A + A2) * B, (A * B) + (A2 * B));

            // Transpose laws: (A ⊗ B)^T = B^T ⊗ A^T
            Assert.Equal(A, A.Transpose().Transpose());
            Assert.Equal((A * B).Transpose(), B.Transpose() * A.Transpose());

            // Matrix-vector & scalar laws
            Assert.Equal((A * B) * y, A * (B * y));
            Assert.Equal(s * A, A * s);
            Assert.Equal(s * x, x * s);
            Assert.Equal((s * A) * x, s * (A * x));
            Assert.Equal((A * x) + (A2 * x), (A + A2) * x);

            // Vector inner product matches 1x1 matrix product
            var rowVec = MaxPlusMatrix.FromRows(x.Select(v => v).ToArray());
            var colVec = MaxPlusMatrix.FromRows(x.Select(v => new[] { v }).ToArray());
            Assert.Equal(x * x, (rowVec * colVec)[0, 0]);
        }
    }

    [Fact]
    public void Matrix_Powers_SatisfyExponentLaws()
    {
        var rng = new Random(777);
        for (var trial = 0; trial < 15; trial++)
        {
            var n = rng.Next(1, 6);
            var A = RandomMatrix(rng, n, n);

            Assert.Equal(MaxPlusMatrix.Identity(n), A ^ 0);
            Assert.Equal(MaxPlusMatrix.Identity(n), A.Power(0));
            Assert.Equal(A, A ^ 1);
            Assert.Equal(A * A, A ^ 2);
            Assert.Equal(A * A * A, A ^ 3);

            // Check binary exponentiation against iterative multiplication and A^(k+l) = A^k * A^l
            var iter = MaxPlusMatrix.Identity(n);
            for (var k = 0; k <= 13; k++)
            {
                Assert.Equal(iter, A ^ k);
                iter = iter * A;
            }
            Assert.Equal(A ^ 11, (A ^ 4) * (A ^ 7));
            Assert.Equal(A ^ 13, (A ^ 5) * (A ^ 8));
        }
    }

    [Fact]
    public void AllMultiplicationKernels_EnforceEpsilonTimesTopEqualsEpsilon()
    {
        // Matrix * Matrix
        var A = MaxPlusMatrix.Parse("[ε ⊤; 2 ε]");
        var B = MaxPlusMatrix.Parse("[⊤ ε; ε 3]");
        // (0,0): (ε⊗⊤) ⊕ (⊤⊗ε) = ε ⊕ ε = ε
        // (0,1): (ε⊗ε) ⊕ (⊤⊗3) = ε ⊕ ⊤ = ⊤
        // (1,0): (2⊗⊤) ⊕ (ε⊗ε) = ⊤ ⊕ ε = ⊤
        // (1,1): (2⊗ε) ⊕ (ε⊗3) = ε ⊕ ε = ε
        var AB = A * B;
        Assert.Equal(MaxPlusMatrix.Parse("[ε ⊤; ⊤ ε]"), AB);

        // Matrix * Vector
        MaxPlusVector v = [MaxPlus.Top, MaxPlus.Epsilon];
        // row 0: (ε⊗⊤) ⊕ (⊤⊗ε) = ε
        // row 1: (2⊗⊤) ⊕ (ε⊗ε) = ⊤
        var Av = A * v;
        Assert.Equal(MaxPlusVector.Create([MaxPlus.Epsilon, MaxPlus.Top]), Av);

        // Scalar * Matrix and Matrix * Scalar
        Assert.Equal(MaxPlusMatrix.Zero(2, 2), MaxPlus.Epsilon * A);
        Assert.Equal(MaxPlusMatrix.Zero(2, 2), A * MaxPlus.Epsilon);
        Assert.Equal(MaxPlusMatrix.Parse("[ε ⊤; ⊤ ε]"), MaxPlus.Top * A);

        // Scalar * Vector and Vector * Scalar
        Assert.Equal(MaxPlusVector.Epsilon(2), MaxPlus.Epsilon * v);
        Assert.Equal(MaxPlusVector.Epsilon(2), v * MaxPlus.Epsilon);
        Assert.Equal(MaxPlusVector.Create([MaxPlus.Top, MaxPlus.Epsilon]), MaxPlus.Top * v);

        // Vector * Vector inner product
        MaxPlusVector u = [MaxPlus.Epsilon, MaxPlus.Top];
        Assert.Equal(MaxPlus.Epsilon, u * v);
        Assert.Equal(MaxPlus.Top, v * v);
    }

    [Fact]
    public void ZeroSizedDimensions_AreHandledCleanly()
    {
        var v0 = MaxPlusVector.Epsilon(0);
        Assert.Equal(0, v0.Length);
        Assert.Equal(v0, v0 + MaxPlusVector.Unit(0));
        Assert.Equal(v0, new MaxPlus(5) * v0);
        Assert.Equal(MaxPlus.Epsilon, v0 * v0);
        Assert.Throws<InvalidOperationException>(() => v0.Max());
        Assert.Throws<InvalidOperationException>(() => v0.Min());

        var m00 = MaxPlusMatrix.Zero(0, 0);
        Assert.Equal(m00, MaxPlusMatrix.Identity(0));
        Assert.Equal(m00, MaxPlusMatrix.Parse("[]"));
        Assert.Equal(m00, MaxPlusMatrix.FromRows(Array.Empty<double[]>()));
        Assert.Equal(m00, m00 ^ 0);
        Assert.Equal(m00, m00 ^ 5);
        Assert.Equal("[]", m00.ToString());

        var m30 = MaxPlusMatrix.Zero(3, 0);
        var m02 = MaxPlusMatrix.Zero(0, 2);
        var prod = m30 * m02;
        Assert.Equal(MaxPlusMatrix.Zero(3, 2), prod);
        Assert.Equal(MaxPlusVector.Epsilon(3), m30 * v0);
        Assert.Equal(MaxPlusMatrix.Zero(0, 3), m30.Transpose());
    }

    [Fact]
    public void ApproximatelyEqualsAndLessThanOrEqual_WorkForMatricesAndVectors()
    {
        var A = MaxPlusMatrix.Parse("[1 2; ε ⊤]");
        var B = MaxPlusMatrix.Parse("[1.0000000001 2; ε ⊤]");
        var C = MaxPlusMatrix.Parse("[1 3; ε ⊤]");

        Assert.False(A == B);
        Assert.True(A.ApproximatelyEquals(B));
        Assert.False(A.ApproximatelyEquals(B, tolerance: 1e-12));
        Assert.False(A.ApproximatelyEquals(null));
        Assert.False(A.ApproximatelyEquals(MaxPlusMatrix.Zero(1, 2)));

        Assert.True(A.LessThanOrEqual(C));
        Assert.False(C.LessThanOrEqual(A));
        Assert.False(B.LessThanOrEqual(A, tolerance: 0.0));
        Assert.True(B.LessThanOrEqual(A, tolerance: 1e-9));

        MaxPlusVector u = [1, MaxPlus.Epsilon, MaxPlus.Top];
        MaxPlusVector w = [1.0 + 1e-10, MaxPlus.Epsilon, MaxPlus.Top];
        Assert.True(u.ApproximatelyEquals(w));
        Assert.False(u.ApproximatelyEquals(w, 1e-12));
        Assert.True(u.LessThanOrEqual(w));
        Assert.False(w.LessThanOrEqual(u));
        Assert.True(w.LessThanOrEqual(u, 1e-9));
    }
}
