using Xunit;

namespace UltraDES.MaxPlus.Tests;

/// <summary>
/// Independent reviewer checks of the spectral and residuation code against definitions
/// (brute-force cycle means via matrix powers, cyclicity, residuation laws).
/// </summary>
public class ReviewerCrossCheckTests
{
    private const double Tol = 1e-7;

    [Fact]
    public void KarpAndHoward_MatchPowerDefinitionOfMaximumCycleMean()
    {
        var rng = new Random(20261215);
        for (var trial = 0; trial < 400; trial++)
        {
            var n = rng.Next(1, 13);
            var a = TestMatrices.Random(rng, n, n, rng.NextDouble(), integer: trial % 2 == 0, everyRowFinite: true);
            var expected = TestMatrices.BruteForceLambda(a);
            Assert.Equal(expected, Spectral.KarpEigenvalue(a).Value, 6);

            var eta = Spectral.Howard(a).CycleTime;
            var expectedEta = TestMatrices.BruteForceCycleTimeVector(a);
            for (var i = 0; i < n; i++)
                Assert.Equal(expectedEta[i], eta[i].Value, 6);
            Assert.Equal(expected, eta.Max().Value, 6);
        }
    }

    [Fact]
    public void Eigenvectors_AndTransient_OfIrreducibleMatrices_SatisfyDefinitions()
    {
        var rng = new Random(7);
        for (var trial = 0; trial < 200; trial++)
        {
            var n = rng.Next(1, 9);
            var a = TestMatrices.RandomIrreducible(rng, n, rng.NextDouble() * 0.5, integer: true);
            Assert.True(Spectral.IsIrreducible(a));
            var lambda = Spectral.KarpEigenvalue(a);

            var v = Spectral.Eigenvectors(a);
            Assert.True(v.Columns >= 1);
            for (var c = 0; c < v.Columns; c++)
                Assert.True((a * v.Column(c)).ApproximatelyEquals(lambda * v.Column(c), Tol));

            var t = Spectral.Transient(a);
            Assert.Equal(lambda.Value, t.Lambda.Value, 9);
            Assert.Equal(Spectral.Cyclicity(a), t.Cyclicity);
            var c0 = t.Cyclicity;
            var lc = new MaxPlus(lambda.Value * c0);
            var ak = a ^ t.K0;
            Assert.True((a ^ (t.K0 + c0)).ApproximatelyEquals(lc * ak, Tol));
            if (t.K0 > 0)
                Assert.False((a ^ (t.K0 - 1 + c0)).ApproximatelyEquals(lc * (a ^ (t.K0 - 1)), Tol));
            // No proper divisor of the cyclicity is a period of the ultimate regime.
            for (var d = 1; d < c0; d++)
                if (c0 % d == 0)
                    Assert.False((a ^ (t.K0 + d)).ApproximatelyEquals(new MaxPlus(lambda.Value * d) * ak, Tol));
        }
    }

    [Fact]
    public void CriticalGraph_ConsistsOfArcsOnCriticalCircuits()
    {
        var rng = new Random(99);
        for (var trial = 0; trial < 100; trial++)
        {
            var n = rng.Next(2, 8);
            var a = TestMatrices.RandomIrreducible(rng, n, 0.4, integer: true);
            var lambda = Spectral.KarpEigenvalue(a).Value;
            var normalized = new MaxPlus(-lambda) * a;
            var plus = normalized.Plus();
            var g = Spectral.CriticalGraph(a);
            // A node is critical iff (A_λ)+_ii = e (Baccelli et al. 1992, Section 3.7).
            var critical = Enumerable.Range(0, n).Where(i => Math.Abs(plus[i, i].Value) < 1e-9).ToHashSet();
            Assert.Equal(critical.OrderBy(i => i), g.Nodes.OrderBy(i => i));
            foreach (var (from, to) in g.Arcs)
            {
                // arc from -> to with weight A[to, from] closes a critical circuit: w + (A_λ)+[from, to] = 0.
                var closing = normalized[to, from].Value + plus[from, to].Value;
                Assert.True(Math.Abs(closing) < 1e-9);
            }
        }
    }

    [Fact]
    public void StarAndResiduation_SatisfyTheirDefiningLaws()
    {
        var rng = new Random(3);
        for (var trial = 0; trial < 200; trial++)
        {
            var n = rng.Next(1, 8);
            var a = TestMatrices.Random(rng, n, n, 0.5, integer: trial % 2 == 0, everyRowFinite: true);
            var lambda = Spectral.KarpEigenvalue(a).Value;
            var sub = new MaxPlus(-lambda) * a; // all circuits ≤ 0
            var star = sub.Star();
            Assert.True(star.ApproximatelyEquals(MaxPlusMatrix.Identity(n) + sub * star, Tol));
            var b = TestMatrices.RandomVector(rng, n, integer: true);
            var x = MaxPlusMatrix.SolveFixedPoint(sub, b);
            Assert.True(x.ApproximatelyEquals(sub * x + b, Tol));

            var m = rng.Next(1, 6);
            var rect = TestMatrices.Random(rng, m, n, 0.6, integer: true, everyRowFinite: true);
            var rhs = TestMatrices.Random(rng, m, 3, 1.0, integer: true);
            var div = rect.LeftDivide(rhs);
            Assert.True((rect * div).LessThanOrEqual(rhs, Tol));
            for (var probe = 0; probe < 5; probe++)
            {
                var xProbe = TestMatrices.Random(rng, n, 3, 1.0, integer: true);
                if ((rect * xProbe).LessThanOrEqual(rhs, Tol))
                    Assert.True(xProbe.LessThanOrEqual(div, Tol));
            }
            var right = rect.Transpose().RightDivide(rhs.Transpose());
            Assert.True((right * rect.Transpose()).LessThanOrEqual(rhs.Transpose(), Tol));
        }
    }
}
