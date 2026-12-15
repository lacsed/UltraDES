using Xunit;

namespace UltraDES.MaxPlus.Tests;

public class SpectralTests
{
    [Fact]
    public void HeidergottRunningExample_AllSpectralElements()
    {
        // Heidergott, Olsder & van der Woude (2006), Chapters 1-3: A = [3 7; 2 4]
        var a = MaxPlusMatrix.Parse("[3 7; 2 4]");

        Assert.True(Spectral.IsIrreducible(a));

        var lambda = Spectral.KarpEigenvalue(a);
        Assert.True(lambda.ApproximatelyEquals(4.5, 1e-12));

        var h = Spectral.Howard(a);
        Assert.True(h.CycleTime.ApproximatelyEquals(MaxPlusVector.Parse("[4.5 4.5]"), 1e-12));
        Assert.True((a * h.Bias).ApproximatelyEquals(lambda * h.Bias, 1e-9));
        Assert.Equal([1, 0], h.Policy);
        Assert.True(h.Iterations >= 1);

        var chi = Spectral.CycleTimeVector(a);
        Assert.True(chi.ApproximatelyEquals(MaxPlusVector.Parse("[4.5 4.5]"), 1e-12));

        var cg = Spectral.CriticalGraph(a);
        Assert.Equal([0, 1], cg.Nodes);
        Assert.Equal(2, cg.Arcs.Count);
        Assert.Contains((0, 1), cg.Arcs);
        Assert.Contains((1, 0), cg.Arcs);
        Assert.Single(cg.Components);
        Assert.Equal([0, 1], cg.Components[0]);

        Assert.Equal(2, Spectral.Cyclicity(a));

        var evecs = Spectral.Eigenvectors(a);
        Assert.Equal(2, evecs.Rows);
        Assert.Equal(1, evecs.Columns);
        var v = evecs.Column(0);
        Assert.True((a * v).ApproximatelyEquals(lambda * v, 1e-9));
        // Eigenvector of [3 7; 2 4] is [0, -2.5] up to scalar shift (difference v[0] - v[1] = 2.5).
        Assert.Equal(2.5, v[0].Value - v[1].Value, 9);

        // Matrix transient: A^(k+2) = 9 ⊗ A^k for k >= 2 (A^2 = [9 11; 6 9], A^4 = [18 20; 15 18]).
        var tm = Spectral.Transient(a);
        Assert.Equal(2, tm.K0);
        Assert.Equal(2, tm.Cyclicity);
        Assert.True(tm.Lambda.ApproximatelyEquals(4.5, 1e-12));
        VerifyMatrixTransientBruteForce(a, tm);

        // Vector transient from x0 = [0, 0]: x(0)=[0,0], x(1)=[7,4], x(2)=[11,9], x(3)=[16,13]=9⊗x(1) => K0 = 1.
        MaxPlusVector x0 = [0, 0];
        var tv = Spectral.Transient(a, x0);
        Assert.Equal(1, tv.K0);
        Assert.Equal(2, tv.Cyclicity);
        Assert.True(tv.Lambda.ApproximatelyEquals(4.5, 1e-12));
        VerifyVectorTransientBruteForce(a, x0, tv);
    }

    [Fact]
    public void MultipleCriticalClasses_LcmCyclicityAndMultiDimensionalEigenspace()
    {
        // Two critical SCCs of mean λ = 4, coupled into one irreducible graph via weaker arcs:
        // Critical SCC 1: 0 <-> 1 (cycle length 2, weights 4 and 4 => mean 4, cyclicity 2)
        // Critical SCC 2: 2 -> 3 -> 4 -> 2 (cycle length 3, weights 4, 4, 4 => mean 4, cyclicity 3)
        // Coupling arcs: 1 -> 2 (weight 1) and 4 -> 0 (weight 1) => irreducible, non-critical.
        // Expected: λ = 4, 2 critical components ({0,1} and {2,3,4}), cyclicity = lcm(2, 3) = 6,
        //           2 independent fundamental eigenvectors.
        var a = MaxPlusMatrix.Parse("[ε 4 ε ε 1; 4 ε ε ε ε; ε 1 ε ε 4; ε ε 4 ε ε; ε ε ε 4 ε]");

        Assert.True(Spectral.IsIrreducible(a));
        var lambda = Spectral.KarpEigenvalue(a);
        Assert.True(lambda.ApproximatelyEquals(4.0, 1e-12));

        var cg = Spectral.CriticalGraph(a);
        Assert.Equal([0, 1, 2, 3, 4], cg.Nodes);
        Assert.Equal(5, cg.Arcs.Count);
        Assert.Equal(2, cg.Components.Count);
        Assert.Equal([0, 1], cg.Components[0]);
        Assert.Equal([2, 3, 4], cg.Components[1]);

        Assert.Equal(6, Spectral.Cyclicity(a));

        var evecs = Spectral.Eigenvectors(a);
        Assert.Equal(5, evecs.Rows);
        Assert.Equal(2, evecs.Columns);
        var v0 = evecs.Column(0);
        var v1 = evecs.Column(1);
        Assert.True((a * v0).ApproximatelyEquals(lambda * v0, 1e-9));
        Assert.True((a * v1).ApproximatelyEquals(lambda * v1, 1e-9));
        // v0 and v1 are not max-plus scalar multiples of each other.
        var shift = v0[0].Value - v1[0].Value;
        Assert.False(v0.ApproximatelyEquals(new MaxPlus(shift) * v1, 1e-6));

        var tm = Spectral.Transient(a);
        Assert.Equal(6, tm.Cyclicity);
        VerifyMatrixTransientBruteForce(a, tm);
    }

    [Fact]
    public void SingleCriticalComponent_WithCoprimeCycleLengths_HasCyclicityOne()
    {
        // Critical component on {0, 1, 2} with both a 2-cycle (0 -> 1 -> 0) and a 3-cycle (0 -> 1 -> 2 -> 0),
        // all arcs having weight 3 => λ = 3, cyclicity = gcd(2, 3) = 1.
        var a = MaxPlusMatrix.Parse("[ε 3 3; 3 ε ε; ε 3 ε]");

        Assert.True(Spectral.IsIrreducible(a));
        Assert.True(Spectral.KarpEigenvalue(a).ApproximatelyEquals(3.0, 1e-12));
        Assert.Equal(1, Spectral.Cyclicity(a));

        var cg = Spectral.CriticalGraph(a);
        Assert.Single(cg.Components);
        Assert.Equal([0, 1, 2], cg.Components[0]);

        var tm = Spectral.Transient(a);
        Assert.Equal(1, tm.Cyclicity);
        VerifyMatrixTransientBruteForce(a, tm);
    }

    [Fact]
    public void BaccelliAndButkovicExamples_CriticalGraphAndEigenspace()
    {
        // Butkovic (2010) style 3x3 matrix with two critical self-loops at nodes 0 and 2 (weight 5),
        // non-critical node 1 with self-loop 2, and connecting arcs making it irreducible.
        var a = MaxPlusMatrix.Parse("[5 1 2; 3 2 1; 1 2 5]");
        Assert.True(Spectral.IsIrreducible(a));
        var lambda = Spectral.KarpEigenvalue(a);
        Assert.True(lambda.ApproximatelyEquals(5.0, 1e-12));

        var cg = Spectral.CriticalGraph(a);
        Assert.Equal([0, 2], cg.Nodes);
        Assert.Equal(2, cg.Arcs.Count);
        Assert.Contains((0, 0), cg.Arcs);
        Assert.Contains((2, 2), cg.Arcs);
        Assert.Equal(2, cg.Components.Count);
        Assert.Equal([0], cg.Components[0]);
        Assert.Equal([2], cg.Components[1]);
        Assert.Equal(1, Spectral.Cyclicity(a));

        var evecs = Spectral.Eigenvectors(a);
        Assert.Equal(3, evecs.Rows);
        Assert.Equal(2, evecs.Columns);
        for (var col = 0; col < evecs.Columns; col++)
        {
            var v = evecs.Column(col);
            Assert.True((a * v).ApproximatelyEquals(lambda * v, 1e-9));
        }

        // Baccelli et al. (1992) §3.7 style 3x3 example: critical 3-cycle 0 -> 1 -> 2 -> 0 of weight 2+5+2 = 9 (λ = 3).
        var b = MaxPlusMatrix.Parse("[1 ε 2; 2 0 ε; ε 5 1]");
        Assert.True(Spectral.IsIrreducible(b));
        Assert.True(Spectral.KarpEigenvalue(b).ApproximatelyEquals(3.0, 1e-12));
        Assert.Equal(3, Spectral.Cyclicity(b));
        var vb = Spectral.Eigenvectors(b).Column(0);
        Assert.True((b * vb).ApproximatelyEquals(new MaxPlus(3.0) * vb, 1e-9));
        VerifyMatrixTransientBruteForce(b, Spectral.Transient(b));
    }

    [Fact]
    public void ReducibleMatrices_KarpAndHowardCycleTimeVectors()
    {
        // Case 1: Upstream faster than downstream (arc 0 -> 1, A[1,0]=0).
        // x0(k+1) = 5 + x0(k), x1(k+1) = max(x0(k), 2 + x1(k)) => chi = [5, 5].
        var a1 = MaxPlusMatrix.Parse("[5 ε; 0 2]");
        Assert.False(Spectral.IsIrreducible(a1));
        Assert.True(Spectral.KarpEigenvalue(a1).ApproximatelyEquals(5.0, 1e-12));
        var h1 = Spectral.Howard(a1);
        Assert.True(h1.CycleTime.ApproximatelyEquals(MaxPlusVector.Parse("[5 5]"), 1e-12));
        Assert.Equal(new[] { 5.0, 5.0 }, Spectral.SccMaxReachableEigenvalues(a1));

        // Case 2: Downstream faster than upstream (arc 0 -> 1, A[1,0]=0).
        // x0(k+1) = 2 + x0(k), x1(k+1) = max(x0(k), 5 + x1(k)) => chi = [2, 5].
        var a2 = MaxPlusMatrix.Parse("[2 ε; 0 5]");
        Assert.False(Spectral.IsIrreducible(a2));
        Assert.True(Spectral.KarpEigenvalue(a2).ApproximatelyEquals(5.0, 1e-12));
        var h2 = Spectral.Howard(a2);
        Assert.True(h2.CycleTime.ApproximatelyEquals(MaxPlusVector.Parse("[2 5]"), 1e-12));
        Assert.Equal(new[] { 2.0, 5.0 }, Spectral.SccMaxReachableEigenvalues(a2));

        // Case 3: 4-node chain: SCC0={0} (mean 3) -> node 1 (acyclic) -> SCC2={2} (mean 1) -> SCC3={3} (mean 4).
        // Under Baccelli convention j -> i:
        // A[0,0]=3, A[1,0]=0, A[2,1]=0, A[2,2]=1, A[3,2]=0, A[3,3]=4 => chi = [3, 3, 3, 4].
        var a3 = MaxPlusMatrix.Parse("[3 ε ε ε; 0 ε ε ε; ε 0 1 ε; ε ε 0 4]");
        Assert.True(Spectral.KarpEigenvalue(a3).ApproximatelyEquals(4.0, 1e-12));
        var h3 = Spectral.Howard(a3);
        var expected3 = Spectral.SccMaxReachableEigenvalues(a3);
        Assert.Equal(new[] { 3.0, 3.0, 3.0, 4.0 }, expected3);
        Assert.True(h3.CycleTime.ApproximatelyEquals(MaxPlusVector.Parse("[3 3 3 4]"), 1e-12));

        // Case 4: Reducible matrix with two equal-mean critical SCCs: Eigenvectors still satisfies A ⊗ v = λ ⊗ v.
        var a4 = MaxPlusMatrix.Parse("[5 ε; 2 5]");
        var v4 = Spectral.Eigenvectors(a4);
        Assert.Equal(2, v4.Columns);
        for (var col = 0; col < v4.Columns; col++)
        {
            var v = v4.Column(col);
            Assert.True((a4 * v).ApproximatelyEquals(new MaxPlus(5.0) * v, 1e-9));
        }
    }

    [Fact]
    public void ReducibleWithAllEpsilonRow_KarpSucceedsAndHowardThrows()
    {
        // Row 0 is all ε (no incoming arcs into node 0); node 1 has a self-loop of weight 6.
        var a = MaxPlusMatrix.Parse("[ε ε; 1 6]");
        Assert.True(Spectral.KarpEigenvalue(a).ApproximatelyEquals(6.0, 1e-12));
        Assert.Throws<ArgumentException>(() => Spectral.Howard(a));
        Assert.Throws<ArgumentException>(() => Spectral.CycleTimeVector(a));
    }

    [Fact]
    public void NegativeAndZeroWeights_HandledAccurately()
    {
        // All negative weights: critical cycle 0 <-> 1 has mean (-3 + -5)/2 = -4.
        var neg = MaxPlusMatrix.Parse("[-10 -3; -5 -8]");
        var lambda = Spectral.KarpEigenvalue(neg);
        Assert.True(lambda.ApproximatelyEquals(-4.0, 1e-12));
        var h = Spectral.Howard(neg);
        Assert.True(h.CycleTime.ApproximatelyEquals(MaxPlusVector.Parse("[-4 -4]"), 1e-12));
        Assert.Equal(2, Spectral.Cyclicity(neg));
        var v = Spectral.Eigenvectors(neg).Column(0);
        Assert.True((neg * v).ApproximatelyEquals(lambda * v, 1e-9));

        // Zero eigenvalue from cancelling positive and negative weights: 0 <-> 1 has weights +5 and -5 => λ = 0.
        var zeroMean = MaxPlusMatrix.Parse("[-2 5; -5 -1]");
        var zLambda = Spectral.KarpEigenvalue(zeroMean);
        Assert.True(zLambda.ApproximatelyEquals(0.0, 1e-12));
        Assert.Equal(0.0, zLambda.Value);
        Assert.Equal(2, Spectral.Cyclicity(zeroMean));
        VerifyMatrixTransientBruteForce(zeroMean, Spectral.Transient(zeroMean));
    }

    [Fact]
    public void SingleNodeAndAcyclicEdgeCases()
    {
        // 1x1 finite matrix
        var s = MaxPlusMatrix.Parse("[5]");
        Assert.True(Spectral.IsIrreducible(s));
        Assert.Equal(new MaxPlus(5.0), Spectral.KarpEigenvalue(s));
        var hs = Spectral.Howard(s);
        Assert.Equal(1, hs.Iterations);
        Assert.Equal(MaxPlusVector.Parse("[5]"), hs.CycleTime);
        Assert.Equal(1, Spectral.Cyclicity(s));
        var ts = Spectral.Transient(s);
        Assert.Equal(0, ts.K0);
        Assert.Equal(1, ts.Cyclicity);
        Assert.Equal(new MaxPlus(5.0), ts.Lambda);
        var tsv = Spectral.Transient(s, [10]);
        Assert.Equal(0, tsv.K0);
        Assert.Equal(1, tsv.Cyclicity);

        // Acyclic matrix (strictly lower triangular)
        var acyclic = MaxPlusMatrix.Parse("[ε ε ε; 2 ε ε; 1 3 ε]");
        Assert.False(Spectral.IsIrreducible(acyclic));
        Assert.Equal(MaxPlus.Epsilon, Spectral.KarpEigenvalue(acyclic));
        var cg = Spectral.CriticalGraph(acyclic);
        Assert.Empty(cg.Nodes);
        Assert.Empty(cg.Arcs);
        Assert.Empty(cg.Components);
        Assert.Throws<InvalidOperationException>(() => Spectral.Eigenvectors(acyclic));
        Assert.Throws<InvalidOperationException>(() => Spectral.Cyclicity(acyclic));
        Assert.Throws<ArgumentException>(() => Spectral.Transient(acyclic));
        Assert.Throws<ArgumentException>(() => Spectral.Transient(acyclic, [0, 0, 0]));

        // 0x0 matrix
        var empty = MaxPlusMatrix.Zero(0, 0);
        Assert.Equal(MaxPlus.Epsilon, Spectral.KarpEigenvalue(empty));
        Assert.Empty(Spectral.CriticalGraph(empty).Nodes);
        Assert.Throws<ArgumentException>(() => Spectral.Howard(empty));
        Assert.Throws<InvalidOperationException>(() => Spectral.Eigenvectors(empty));
        Assert.Throws<InvalidOperationException>(() => Spectral.Cyclicity(empty));
        Assert.Throws<ArgumentException>(() => Spectral.Transient(empty));
    }

    [Fact]
    public void TransientAndHoward_ErrorHandlingAndLimits()
    {
        var a = MaxPlusMatrix.Parse("[3 7; 2 4]");

        // Transient maxSteps too small
        Assert.Throws<InvalidOperationException>(() => Spectral.Transient(a, maxSteps: 2));
        Assert.Throws<InvalidOperationException>(() => Spectral.Transient(a, [0, 0], maxSteps: 2));

        // Invalid arguments
        Assert.Throws<ArgumentOutOfRangeException>(() => Spectral.Transient(a, maxSteps: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Spectral.Transient(a, tolerance: -1e-5));
        Assert.Throws<ArgumentNullException>(() => Spectral.Transient(a, null!));
        Assert.Throws<ArgumentException>(() => Spectral.Transient(a, [0, 0, 0]));
        Assert.Throws<ArgumentException>(() => Spectral.Transient(a, [0, MaxPlus.Top]));

        // Howard options validation
        Assert.Throws<ArgumentOutOfRangeException>(() => Spectral.Howard(a, new HowardOptions(MaxIterations: 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Spectral.Howard(a, new HowardOptions(Tolerance: -1.0)));

        // Non-converging Howard when MaxIterations is artificially capped to 1 on a matrix needing >= 2 iterations.
        // Initial policy picks max entry per row: row 0 -> 1 (weight 10), row 1 -> 1 (weight 5), cycle mean = 5.
        // Actually cycle 0 <-> 1 has weight (10 + 4)/2 = 7 > 5, so iter 1 improves policy and iter 2 converges.
        var twoIter = MaxPlusMatrix.Parse("[ε 10; 4 5]");
        Assert.Throws<InvalidOperationException>(() => Spectral.Howard(twoIter, new HowardOptions(MaxIterations: 1)));
        var ok = Spectral.Howard(twoIter, new HowardOptions(MaxIterations: 10));
        Assert.True(ok.CycleTime.ApproximatelyEquals(MaxPlusVector.Parse("[7 7]"), 1e-12));
        Assert.True(ok.Iterations >= 2);
    }

    [Fact]
    public void Transient_VectorOverloadWithEpsilonInitialState()
    {
        var a = MaxPlusMatrix.Parse("[3 7; 2 4]");
        var tv = Spectral.Transient(a, MaxPlusVector.Epsilon(2));
        Assert.Equal(0, tv.K0);
        Assert.Equal(2, tv.Cyclicity);
        Assert.True(tv.Lambda.ApproximatelyEquals(4.5, 1e-12));
    }

    private static void VerifyMatrixTransientBruteForce(MaxPlusMatrix a, TransientResult t)
    {
        var shift = t.Lambda.Pow(t.Cyclicity);
        // Verify A^(k + c) == λ^c ⊗ A^k for k = K0, K0 + 1, K0 + 2
        for (var k = t.K0; k <= t.K0 + 2; k++)
        {
            var ak = a.Power(k);
            var akc = a.Power(k + t.Cyclicity);
            Assert.True(akc.ApproximatelyEquals(shift * ak, 1e-7),
                $"Expected A^({k + t.Cyclicity}) ≈ λ^{t.Cyclicity} ⊗ A^{k}");
        }

        // Verify minimality: if K0 > 0, then A^(K0 - 1 + c) != λ^c ⊗ A^(K0 - 1)
        if (t.K0 > 0)
        {
            var prev = a.Power(t.K0 - 1);
            var prevC = a.Power(t.K0 - 1 + t.Cyclicity);
            Assert.False(prevC.ApproximatelyEquals(shift * prev, 1e-9),
                $"Expected K0={t.K0} to be minimal.");
        }
    }

    private static void VerifyVectorTransientBruteForce(MaxPlusMatrix a, MaxPlusVector x0, TransientResult t)
    {
        var shift = t.Lambda.Pow(t.Cyclicity);
        for (var k = t.K0; k <= t.K0 + 3; k++)
        {
            var xk = a.Power(k) * x0;
            var xkc = a.Power(k + t.Cyclicity) * x0;
            Assert.True(xkc.ApproximatelyEquals(shift * xk, 1e-7),
                $"Expected x({k + t.Cyclicity}) ≈ λ^{t.Cyclicity} ⊗ x({k})");
        }

        if (t.K0 > 0)
        {
            var prev = a.Power(t.K0 - 1) * x0;
            var prevC = a.Power(t.K0 - 1 + t.Cyclicity) * x0;
            Assert.False(prevC.ApproximatelyEquals(shift * prev, 1e-9),
                $"Expected K0={t.K0} to be minimal for vector trajectory.");
        }
    }
}
