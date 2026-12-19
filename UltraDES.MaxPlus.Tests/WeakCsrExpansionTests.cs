using System;
using Xunit;

namespace UltraDES.MaxPlus.Tests;

/// <summary>Checks cyclic partitions, weak CSR factors, transients and power evaluation.</summary>
/// <remarks>Examples use the arc convention of Baccelli et al. (1992), Chapter 3.</remarks>
public class WeakCsrExpansionTests
{
    private const string CoupledCycles = "[ε 4 ε ε 1; 4 ε ε ε ε; ε 1 ε ε 4; ε ε 4 ε ε; ε ε ε 4 ε]";

    /// <summary>Cross-checks both evaluation paths and the first complete period against direct powers.</summary>
    /// <param name="entries">An irreducible matrix in max-plus notation.</param>
    /// <param name="lambda">Expected maximum cycle mean.</param>
    /// <param name="period">Expected global cyclicity.</param>
    /// <param name="first">First positive exponent in the periodic regime.</param>
    /// <remarks>Includes the example of Heidergott, Olsder and van der Woude (2006), Chapters 1–3.</remarks>
    [Theory]
    [InlineData("[ε 3 3; 3 ε ε; ε 3 ε]", 3.0, 1, 5)]
    [InlineData("[3 7; 2 4]", 4.5, 2, 2)]
    [InlineData("[ε -5 ε; ε ε -2; -2 ε ε]", -3.0, 3, 1)]
    [InlineData(CoupledCycles, 4.0, 6, 7)]
    [InlineData("[5 1; 3 4]", 5.0, 1, 6)]
    [InlineData("[ε 2 ε 2; 2 ε 2 ε; ε 2 ε ε; ε ε 2 ε]", 2.0, 2, 3)]
    [InlineData("[0]", 0.0, 1, 1)]
    public void PowersMatchDirectMultiplication(string entries, double lambda, int period, int first)
    {
        var matrix = MaxPlusMatrix.Parse(entries);
        var result = matrix.ComputeWeakCsr(maxTransient: first, tolerance: 0);

        Assert.True(Spectral.IsIrreducible(matrix));
        Assert.Equal(lambda, result.Lambda.Value);
        Assert.Equal(period, result.Cyclicity);
        Assert.Equal(period, result.Residues.Count);
        Assert.Equal(Spectral.Cyclicity(matrix), result.CyclicClasses.Cyclicity);
        Assert.True(result.IsUltimatelyPeriodic);
        Assert.Equal(first, result.TCsr);

        var direct = MaxPlusMatrix.Identity(matrix.Rows);
        Assert.Equal(direct, result.PowerFast(0));
        for (var k = 1; k <= 30; k++)
        {
            direct *= matrix;
            Assert.Equal(direct, result.PowerFast(k));
            if (k >= first) Assert.Equal(direct, result.EvaluateCsrTerm(k));
            if (k == first - 1) Assert.NotEqual(direct, result.EvaluateCsrTerm(k));
        }

        var large = matrix.Power(100_000);
        Assert.Equal(large, result.PowerFast(100_000));
        Assert.Equal(large, result.EvaluateCsrTerm(100_000));
    }

    /// <summary>Checks the gcd rule and grouping of vertices at different depths.</summary>
    /// <remarks>Uses cyclic classes as in Baccelli et al. (1992), Chapter 3.</remarks>
    [Fact]
    public void CyclesOfLengthsTwoAndFourShareTwoClasses()
    {
        var matrix = MaxPlusMatrix.Parse("[ε 2 ε 2; 2 ε 2 ε; ε 2 ε ε; ε ε 2 ε]");
        var component = Assert.Single(matrix.ComputeCyclicClasses().Components);

        Assert.Equal(2, component.Period);
        Assert.Equal([0, 1, 2, 3], component.Nodes);
        Assert.Equal([0, 2], component.Classes[0]);
        Assert.Equal([1, 3], component.Classes[1]);

        var primitive = MaxPlusMatrix.Parse("[ε 3 3; 3 ε ε; ε 3 ε]");
        var single = Assert.Single(primitive.ComputeCyclicClasses().Components);
        Assert.Equal([0, 1, 2], Assert.Single(single.Classes));
    }

    /// <summary>Checks the direction of the cyclic classes for a reverse-indexed cycle.</summary>
    /// <remarks>In the convention of Baccelli et al. (1992), Chapter 3, A[i,j] gives j → i.</remarks>
    [Fact]
    public void ClassOrderFollowsArcsFromColumnToRow()
    {
        var matrix = MaxPlusMatrix.Parse("[ε -5 ε; ε ε -2; -2 ε ε]");
        var decomposition = Spectral.WeakCsrExpansion.ComputeCyclicClasses(matrix);
        var component = Assert.Single(decomposition.Components);

        Assert.Equal(3, component.Period);
        Assert.Equal([0], component.Classes[0]);
        Assert.Equal([2], component.Classes[1]);
        Assert.Equal([1], component.Classes[2]);
    }

    /// <summary>Checks separate critical components connected by weaker arcs and all six residues.</summary>
    /// <remarks>See Merlet, Nowak and Sergeev (2014), on periodic CSR products.</remarks>
    [Fact]
    public void CoupledCriticalComponentsUseLcmAndRetainNoncriticalLinksInS()
    {
        var matrix = MaxPlusMatrix.Parse(CoupledCycles);
        var result = Spectral.WeakCsrExpansion.ComputeWeakCsr(matrix);
        var components = result.CyclicClasses.Components;

        Assert.Equal(2, components.Count);
        Assert.Equal([0, 1], components[0].Nodes);
        Assert.Equal(2, components[0].Period);
        Assert.Equal([2, 3, 4], components[1].Nodes);
        Assert.Equal(3, components[1].Period);
        Assert.Equal(6, result.Cyclicity);
        Assert.DoesNotContain((1, 2), result.CyclicClasses.CriticalGraph.Arcs);
        Assert.Equal(-3.0, result.S[2, 1].Value);
        Assert.Equal(new MaxPlus(-4) * matrix, result.S);
        var star = result.S.Power(6).Star();
        Assert.Equal(star, result.C);
        Assert.Equal(star, result.R);
        for (var r = 0; r < 6; r++)
            Assert.Equal(result.C * result.S.Power(r) * result.R, result.Residues[r]);
    }

    /// <summary>Checks all three masks and distinguishes the CSR term from a transient power.</summary>
    /// <remarks>See Merlet, Nowak and Sergeev (2014), on subordinate paths.</remarks>
    [Fact]
    public void FactorsMaskNoncriticalNodesAndKeepPathsThroughThem()
    {
        var matrix = MaxPlusMatrix.Parse("[5 1; 3 4]");
        var result = matrix.ComputeWeakCsr();

        Assert.Equal([0], result.CyclicClasses.CriticalGraph.Nodes);
        Assert.Equal(MaxPlusMatrix.Parse("[0 ε; -2 ε]"), result.C);
        Assert.Equal(MaxPlusMatrix.Parse("[0 ε; ε ε]"), result.S);
        Assert.Equal(MaxPlusMatrix.Parse("[0 -4; ε ε]"), result.R);
        Assert.Equal(MaxPlusMatrix.Parse("[0 -4; -2 -6]"), Assert.Single(result.Residues));
        Assert.Equal(-1.0, result.EvaluateCsrTerm(1)[1, 1].Value);
        Assert.Equal(4.0, result.PowerFast(1)[1, 1].Value);
    }

    /// <summary>Checks the inclusive bound on the starting exponent, even for a longer period.</summary>
    /// <remarks>Uses the transient of the CSR term in Merlet, Nowak and Sergeev (2014).</remarks>
    [Fact]
    public void SearchLimitDoesNotForcePrematurePeriodicity()
    {
        var matrix = MaxPlusMatrix.Parse(CoupledCycles);
        var limited = matrix.ComputeWeakCsr(maxTransient: 6);
        Assert.False(limited.IsUltimatelyPeriodic);
        Assert.Null(limited.TCsr);
        Assert.NotEqual(matrix.Power(6), limited.EvaluateCsrTerm(6));
        Assert.Equal(matrix.Power(6), limited.PowerFast(6));
        Assert.Equal(matrix.Power(100_000), limited.PowerFast(100_000));
        Assert.Equal(7, matrix.ComputeWeakCsr(maxTransient: 7).TCsr);
    }

    /// <summary>Checks the exact fallback for a disjoint cycle with lower mean.</summary>
    /// <remarks>See Baccelli et al. (1992), Chapter 3, on reducible matrices.</remarks>
    [Fact]
    public void LowerMeanBlockRemainsPresentInLongPowers()
    {
        var matrix = MaxPlusMatrix.Parse("[2 ε; ε -1]");
        var result = matrix.ComputeWeakCsr(maxTransient: 12);

        Assert.False(result.IsUltimatelyPeriodic);
        Assert.Null(result.TCsr);
        const long k = (1L << 33) + 3;
        Assert.True(result.EvaluateCsrTerm(k)[1, 1].IsEpsilon);
        var power = result.PowerFast(k);
        Assert.Equal(2.0 * k, power[0, 0].Value);
        Assert.Equal(-(double)k, power[1, 1].Value);
        Assert.True(power[0, 1].IsEpsilon);
        Assert.True(power[1, 0].IsEpsilon);
    }

    /// <summary>Distinguishes acyclic source and sink nodes from a persistent lower-mean block.</summary>
    /// <remarks>Uses reachability in the sense of Baccelli et al. (1992), Chapter 3.</remarks>
    [Fact]
    public void AcyclicEndpointsAllowAgreementAfterThePathThroughTheCriticalLoop()
    {
        var matrix = MaxPlusMatrix.Parse("[ε ε ε; 2 3 ε; ε 4 ε]");
        var result = matrix.ComputeWeakCsr(maxTransient: 2);

        Assert.Equal([1], result.CyclicClasses.CriticalGraph.Nodes);
        Assert.True(result.IsUltimatelyPeriodic);
        Assert.Equal(2, result.TCsr);
        Assert.True(result.PowerFast(1)[2, 0].IsEpsilon);
        Assert.Equal(3.0, result.EvaluateCsrTerm(1)[2, 0].Value);
        Assert.Equal(matrix * matrix, result.PowerFast(2));
        Assert.Equal(matrix.Power(100_000), result.PowerFast(100_000));
    }

    /// <summary>Checks that selecting a residue does not lose low bits of a large integer exponent.</summary>
    /// <remarks>Uses the cyclicity theorem of Baccelli et al. (1992), Chapter 3.</remarks>
    [Fact]
    public void PeriodicReducibleMatrixUsesIntegerResiduesThroughLongMaxValue()
    {
        var matrix = MaxPlusMatrix.Parse("[ε 1 ε; -1 ε ε; ε ε 0]");
        var result = matrix.ComputeWeakCsr(maxTransient: 1);
        Assert.True(result.IsUltimatelyPeriodic);
        Assert.Equal(1, result.TCsr);
        Assert.Equal(2, result.Cyclicity);
        Assert.Equal(matrix, result.PowerFast(long.MaxValue));
        Assert.Equal(MaxPlusMatrix.Identity(3), result.EvaluateCsrTerm(long.MaxValue - 1));
    }

    /// <summary>Checks that a non-binary cycle mean is handled with floating-point tolerance.</summary>
    /// <remarks>See Karp (1978) on cycle means and Merlet, Nowak and Sergeev (2014) on normalization.</remarks>
    [Fact]
    public void FractionalMeanPreservesReachabilityAndGrowth()
    {
        var matrix = MaxPlusMatrix.Parse("[ε ε 1; 0 ε ε; ε 0 ε]");
        var result = matrix.ComputeWeakCsr();
        Assert.Equal(1.0 / 3, result.Lambda.Value);
        Assert.Equal(1, result.TCsr);
        Assert.True(matrix.Power(100_000).ApproximatelyEquals(result.PowerFast(100_000)));
    }

    /// <summary>Checks the matrix domain and the requirement for at least one circuit.</summary>
    /// <remarks>See Baccelli et al. (1992), Chapter 3, on the spectral radius of acyclic graphs.</remarks>
    [Fact]
    public void InvalidMatricesAreRejectedByBothExtensions()
    {
        Assert.Throws<ArgumentNullException>(() => WeakCsrExpansion.ComputeCyclicClasses(null!));
        Assert.Throws<ArgumentNullException>(() => WeakCsrExpansion.ComputeWeakCsr(null!));
        foreach (var matrix in new[] { new MaxPlusMatrix(2, 3), MaxPlusMatrix.Identity(1).With(0, 0, MaxPlus.Top) })
        {
            Assert.Throws<ArgumentException>(() => matrix.ComputeCyclicClasses());
            Assert.Throws<ArgumentException>(() => matrix.ComputeWeakCsr());
        }
        foreach (var matrix in new[] { new MaxPlusMatrix(0, 0), MaxPlusMatrix.Parse("[ε ε; 2 ε]") })
        {
            Assert.Throws<InvalidOperationException>(() => matrix.ComputeCyclicClasses());
            Assert.Throws<InvalidOperationException>(() => matrix.ComputeWeakCsr());
        }
    }

    /// <summary>Checks the valid domains of the tolerance, search limit and exponents.</summary>
    /// <remarks>See Merlet, Nowak and Sergeev (2014), on powers and transience.</remarks>
    [Fact]
    public void InvalidSearchParametersAndExponentsAreRejected()
    {
        var matrix = MaxPlusMatrix.Identity(1);
        foreach (var tolerance in new[] { -1.0, double.NaN, double.PositiveInfinity })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => matrix.ComputeCyclicClasses(tolerance));
            Assert.Throws<ArgumentOutOfRangeException>(() => matrix.ComputeWeakCsr(tolerance: tolerance));
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => matrix.ComputeWeakCsr(maxTransient: 0));
        var result = matrix.ComputeWeakCsr();
        Assert.Throws<ArgumentOutOfRangeException>(() => result.EvaluateCsrTerm(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => result.EvaluateCsrTerm(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => result.PowerFast(-1));
    }
}
