using Xunit;

namespace UltraDES.MaxPlus.Tests;

public class SemiringMatrixTests
{
    private static MinPlusMatrix RandomMinPlus(Random rng, int rows, int cols)
    {
        var d = new double[rows, cols];
        for (var i = 0; i < rows; i++)
            for (var j = 0; j < cols; j++)
                d[i, j] = rng.NextDouble() < 0.7 ? rng.Next(-5, 11) : double.PositiveInfinity;
        return new MinPlusMatrix(d);
    }

    [Fact]
    public void MaxPlusGeneric_AgreesWithSpecialized_OnSeededRandomMatrices()
    {
        for (var seed = 0; seed < 20; seed++)
        {
            var rng = new Random(seed);
            var m = rng.Next(1, 5);
            var p = rng.Next(1, 5);
            var n = rng.Next(1, 5);
            var a = TestMatrices.Random(rng, m, p, 0.7, integer: true);
            var b = TestMatrices.Random(rng, p, n, 0.7, integer: true);
            var a2 = TestMatrices.Random(rng, m, p, 0.7, integer: true);
            var ga = SemiringMatrix.FromMaxPlus(a);
            var gb = SemiringMatrix.FromMaxPlus(b);
            var ga2 = SemiringMatrix.FromMaxPlus(a2);

            Assert.Equal(a + a2, (ga + ga2).ToMaxPlus());
            Assert.Equal(a * b, (ga * gb).ToMaxPlus());
            Assert.Equal(a.Transpose(), ga.Transpose().ToMaxPlus());

            var sq = TestMatrices.Random(rng, p, p, 0.7, integer: true);
            var gsq = SemiringMatrix.FromMaxPlus(sq);
            for (var k = 0; k <= 4; k++)
                Assert.Equal(sq ^ k, (gsq ^ k).ToMaxPlus());
        }
    }

    [Fact]
    public void MinPlusGeneric_AgreesWithSpecialized_OnSeededRandomMatrices()
    {
        for (var seed = 0; seed < 20; seed++)
        {
            var rng = new Random(100 + seed);
            var m = rng.Next(1, 5);
            var p = rng.Next(1, 5);
            var n = rng.Next(1, 5);
            var a = RandomMinPlus(rng, m, p);
            var b = RandomMinPlus(rng, p, n);
            var a2 = RandomMinPlus(rng, m, p);
            var ga = SemiringMatrix.FromMinPlus(a);
            var gb = SemiringMatrix.FromMinPlus(b);
            var ga2 = SemiringMatrix.FromMinPlus(a2);

            Assert.Equal(a + a2, (ga + ga2).ToMinPlus());
            Assert.Equal(a * b, (ga * gb).ToMinPlus());
            Assert.Equal(a.Transpose(), ga.Transpose().ToMinPlus());

            var sq = RandomMinPlus(rng, p, p);
            var gsq = SemiringMatrix.FromMinPlus(sq);
            for (var k = 0; k <= 4; k++)
                Assert.Equal(sq ^ k, (gsq ^ k).ToMinPlus());
        }
    }

    [Fact]
    public void MatrixVector_AgreesWithSpecialized()
    {
        var rng = new Random(5);
        var a = TestMatrices.Random(rng, 3, 4, 0.8, integer: true);
        var x = TestMatrices.RandomVector(rng, 4, integer: true);
        var ga = SemiringMatrix.FromMaxPlus(a);

        var expected = a * x;
        var viaArray = ga * ToArray(x);
        var viaSpan = ga * ToArray(x).AsSpan();
        Assert.Equal(expected, new MaxPlusVector(viaArray));
        Assert.Equal(expected, new MaxPlusVector(viaSpan));

        // Min-plus matrix–vector via the negation duality: A ⊗min x = −((−A) ⊗max (−x)).
        var min = RandomMinPlus(rng, 3, 4);
        var gmin = SemiringMatrix.FromMinPlus(min);
        var xv = Enumerable.Range(0, 4).Select(_ => new MinPlus(rng.Next(-3, 8))).ToArray();
        var dualA = (MaxPlusMatrix)min;
        var dualX = new MaxPlusVector(xv.Select(v => new MaxPlus(-v.Value)).ToArray());
        var expectedMax = dualA * dualX;
        var actualMin = gmin * xv;
        Assert.Equal(3, actualMin.Length);
        for (var i = 0; i < 3; i++)
            Assert.Equal(-expectedMax[i].Value, actualMin[i].Value);
    }

    private static MaxPlus[] ToArray(MaxPlusVector v)
    {
        var arr = new MaxPlus[v.Length];
        for (var i = 0; i < v.Length; i++) arr[i] = v[i];
        return arr;
    }

    [Fact]
    public void Identity_Zero_AgreeWithSpecialized()
    {
        Assert.Equal(MaxPlusMatrix.Identity(3), SemiringMatrix<MaxPlus>.Identity(3).ToMaxPlus());
        Assert.Equal(MaxPlusMatrix.Zero(2, 3), SemiringMatrix<MaxPlus>.Zero(2, 3).ToMaxPlus());
        Assert.Equal(MinPlusMatrix.Identity(3), SemiringMatrix<MinPlus>.Identity(3).ToMinPlus());
        Assert.Equal(MinPlusMatrix.Zero(2, 3), SemiringMatrix<MinPlus>.Zero(2, 3).ToMinPlus());
    }

    [Fact]
    public void Conversions_RoundTrip()
    {
        var max = MaxPlusMatrix.Parse("[3 7; 2 4]");
        Assert.Equal(max, SemiringMatrix.FromMaxPlus(max).ToMaxPlus());
        var min = MinPlusMatrix.Parse("[3 7; 2 4]");
        Assert.Equal(min, SemiringMatrix.FromMinPlus(min).ToMinPlus());

        Assert.Throws<ArgumentNullException>(() => SemiringMatrix.FromMaxPlus(null!));
        Assert.Throws<ArgumentNullException>(() => SemiringMatrix.FromMinPlus(null!));
        Assert.Throws<ArgumentNullException>(() => ((SemiringMatrix<MaxPlus>)null!).ToMaxPlus());
        Assert.Throws<ArgumentNullException>(() => ((SemiringMatrix<MinPlus>)null!).ToMinPlus());
    }

    [Fact]
    public void Indexer_Dimensions_Equals_ToString()
    {
        var a = SemiringMatrix.FromMaxPlus(MaxPlusMatrix.Parse("[3 ε; e 4]"));
        Assert.Equal(2, a.Rows);
        Assert.Equal(2, a.Columns);
        Assert.True(a.IsSquare);
        Assert.Equal(new MaxPlus(3), a[0, 0]);
        Assert.Equal(MaxPlus.Epsilon, a[0, 1]);
        Assert.Equal(MaxPlus.E, a[1, 0]);
        Assert.Equal("[3 ε; e 4]", a.ToString());
        Assert.Equal(MaxPlusMatrix.Parse("[3 ε; e 4]").ToString(), a.ToString());

        var b = SemiringMatrix.FromMaxPlus(MaxPlusMatrix.Parse("[3 ε; e 4]"));
        Assert.True(a.Equals(b));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.False(a.Equals(SemiringMatrix.FromMaxPlus(MaxPlusMatrix.Parse("[3 ε; e 5]"))));
        Assert.Equal("[]", SemiringMatrix<MaxPlus>.Zero(0, 0).ToString());
        Assert.Throws<ArgumentOutOfRangeException>(() => a[2, 0]);
        Assert.Throws<ArgumentOutOfRangeException>(() => SemiringMatrix<MaxPlus>.Identity(-1));
        Assert.Throws<InvalidOperationException>(() => SemiringMatrix<MaxPlus>.Zero(2, 3).Power(2));
        Assert.Throws<ArgumentOutOfRangeException>(() => a.Power(-1));
    }
}
