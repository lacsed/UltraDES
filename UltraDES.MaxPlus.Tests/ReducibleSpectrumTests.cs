using System;
using System.Linq;
using Xunit;

namespace UltraDES.MaxPlus.Tests;

/// <summary>Checks the finite right spectrum, its distinguished classes and its generating rays.</summary>
/// <remarks>Uses the precedence convention of Baccelli et al. (1992), Chapter 3.</remarks>
public sealed class ReducibleSpectrumTests
{
    /// <summary>Checks a non-integral cycle mean and two proportional critical columns.</summary>
    /// <remarks>Running example of Heidergott, Olsder and van der Woude (2006), Chapters 1–3.</remarks>
    [Fact]
    public void IrreducibleCycleAgreesWithExistingSpectralAnalysis()
    {
        var matrix = MaxPlusMatrix.Parse("[3 7; 2 4]");
        Spectral.ReducibleSpectrumResult result = Spectral.ReducibleSpectrum.Analyze(matrix);
        Spectral.SccSpectralComponent component = Assert.Single(result.Components);
        Assert.Equal(new[] { 0, 1 }, component.Nodes);
        Assert.True(component.IsDistinguished);
        Assert.Equal(Spectral.KarpEigenvalue(matrix), component.LocalEigenvalue);
        Assert.Equal(4.5, Assert.Single(result.Eigenvalues).Value);
        Spectral.EigenvalueEigenspace space = Assert.Single(result.Eigenspaces);
        Assert.Same(component, Assert.Single(space.DistinguishedComponents));
        var vector = Assert.Single(space.Generators);
        Assert.Equal(MaxPlusVector.Parse("[0 -2.5]"), vector);
        Assert.Equal(Spectral.Eigenvectors(matrix).Column(0), vector);
        AssertEigenpairs(matrix, result);
    }

    /// <summary>Checks both directions of a coupling between two nontrivial diagonal blocks.</summary>
    /// <remarks>For the right eigenproblem, column-to-row reachability is decisive (Baccelli et al. 1992, Chapter 3).</remarks>
    [Fact]
    public void ReversingCouplingSuppressesExactlyTheSlowerUpstreamClass()
    {
        // Means 5 and 2; the only off-block arc is 1 → 2 with weight 8.
        var lower = MaxPlusMatrix.Parse("[ε 6 ε ε; 4 ε ε ε; ε 8 ε 3; ε ε 1 ε]");
        var result = lower.Analyze();
        Assert.Equal(new[] { 5.0, 2.0 }, result.Eigenvalues.Select(x => x.Value));
        Assert.Equal(new[] { 0, 1 }, result.Components[0].Nodes);
        Assert.Equal(new[] { 2, 3 }, result.Components[1].Nodes);
        Assert.All(result.Components, c => Assert.True(c.IsDistinguished));
        Assert.Equal(MaxPlusVector.Parse("[0 -1 2 -2]"), Assert.Single(lower.EigenconeGenerators(5)));
        Assert.Equal(MaxPlusVector.Parse("[ε ε 0 -1]"), Assert.Single(lower.EigenconeGenerators(2)));
        AssertEigenpairs(lower, result);

        var upper = lower.Transpose();
        var reversed = ReducibleSpectrum.Analyze(upper);
        Assert.Equal(5.0, Assert.Single(reversed.Eigenvalues).Value);
        var slow = reversed.Components[0];
        Assert.Equal(new[] { 2, 3 }, slow.Nodes);
        Assert.Equal(2.0, slow.LocalEigenvalue.Value);
        Assert.Equal(5.0, slow.MaxReachableEigenvalue.Value);
        Assert.False(slow.IsDistinguished);
        Assert.True(reversed.Components[1].IsDistinguished);
        Assert.Empty(upper.EigenconeGenerators(2));
        Assert.Equal(MaxPlusVector.Parse("[0 1 ε ε]"), Assert.Single(upper.EigenconeGenerators(5)));
        AssertEigenpairs(upper, reversed);
    }

    /// <summary>Checks that a faster class suppresses a slower ancestor even across an acyclic singleton.</summary>
    /// <remarks>Tests the transitive spectral-class criterion of Butkovič (2010), Chapter 4.</remarks>
    [Fact]
    public void ReachabilityCrossesAcyclicBridgesAndIncludesDownstreamTails()
    {
        var matrix = MaxPlusMatrix.Parse("[2 ε ε ε; 7 ε ε ε; ε 3 6 ε; ε ε 4 ε]");
        var result = matrix.Analyze();
        Assert.Equal(new[] { 0, 1, 2, 3 }, result.Components.Select(c => Assert.Single(c.Nodes)));
        Assert.Equal(new[] { false, false, true, false }, result.Components.Select(c => c.IsDistinguished));
        Assert.Equal(new[] { 6.0, 6.0, 6.0, double.NegativeInfinity },
            result.Components.Select(c => c.MaxReachableEigenvalue.Value));
        Assert.True(result.Components[1].LocalEigenvalue.IsEpsilon);
        Assert.Equal(MaxPlusVector.Parse("[ε ε 0 -2]"), Assert.Single(Assert.Single(result.Eigenspaces).Generators));
        AssertEigenpairs(matrix, result);
    }

    /// <summary>Checks negative, zero and positive eigenvalues in three disconnected blocks.</summary>
    /// <remarks>Independent classes give independent supports (Gaubert 1992; Butkovič 2010, Chapter 4).</remarks>
    [Fact]
    public void DisconnectedBlocksKeepThreeDistinctEigenvaluesAndOriginalCoordinates()
    {
        var matrix = MaxPlusMatrix.Parse("[-3 ε ε ε; ε ε 4 ε; ε -1 ε ε; ε ε ε 0]");
        var result = matrix.Analyze();
        Assert.Equal(new[] { 1.5, 0.0, -3.0 }, result.Eigenvalues.Select(x => x.Value));
        Assert.Equal(MaxPlusVector.Parse("[ε 0 -2.5 ε]"), Assert.Single(result.Eigenspaces[0].Generators));
        Assert.Equal(MaxPlusVector.Basis(4, 3), Assert.Single(result.Eigenspaces[1].Generators));
        Assert.Equal(MaxPlusVector.Basis(4, 0), Assert.Single(result.Eigenspaces[2].Generators));
        Assert.Empty(matrix.EigenconeGenerators(1));
        AssertEigenpairs(matrix, result);
    }

    /// <summary>Checks that two critical classes in one SCC give exactly two rays, even with identical support.</summary>
    /// <remarks>Tests the critical-column basis theorem of Baccelli et al. (1992), Theorem 3.101.</remarks>
    [Fact]
    public void TwoCriticalCyclesInOneComponentGenerateAllTheirMaxPlusCombinations()
    {
        var matrix = MaxPlusMatrix.Parse("[ε 6 ε ε; 2 ε ε 0; ε 1 ε 5; ε ε 3 ε]");
        var result = matrix.Analyze();
        var space = Assert.Single(result.Eigenspaces);
        Assert.Single(space.DistinguishedComponents);
        Assert.Equal(4.0, space.Eigenvalue.Value);
        Assert.Collection(space.Generators,
            v => Assert.Equal(MaxPlusVector.Parse("[0 -2 -5 -6]"), v),
            v => Assert.Equal(MaxPlusVector.Parse("[-3 -5 0 -1]"), v));
        var left = space.Generators[0];
        var right = space.Generators[1];
        var mixture = new MaxPlus(1) * left + new MaxPlus(-1) * right;
        Assert.Equal(MaxPlusVector.Parse("[1 -1 -1 -2]"), mixture);
        for (var shift = -8; shift <= 8; shift++)
        {
            var combination = left + new MaxPlus(shift) * right;
            Assert.Equal(space.Eigenvalue * combination, matrix * combination);
        }
        AssertEigenpairs(matrix, result);
    }

    /// <summary>Checks nested supports and the best of several paths to a transient node.</summary>
    /// <remarks>Equality of downstream means is allowed by the criterion of Butkovič (2010), Chapter 4.</remarks>
    [Fact]
    public void EqualMeansAlongOneWayCouplingGiveTwoGeneratorsInOneCone()
    {
        var matrix = MaxPlusMatrix.Parse("[3 ε ε; 5 3 ε; 0 7 ε]");
        var result = matrix.Analyze();
        var space = Assert.Single(result.Eigenspaces);
        Assert.Equal(2, space.DistinguishedComponents.Count);
        Assert.Collection(space.Generators,
            v => Assert.Equal(MaxPlusVector.Parse("[0 2 6]"), v),
            v => Assert.Equal(MaxPlusVector.Parse("[ε 0 4]"), v));
        AssertEigenpairs(matrix, result);
    }

    /// <summary>Excludes a noncritical node from a distinguished class's generating set.</summary>
    /// <remarks>The diagonal must be tested before adding the identity (Baccelli et al. 1992, Chapter 3).</remarks>
    [Fact]
    public void NoncriticalNodeDoesNotContributeAnIdentityColumn()
    {
        var matrix = MaxPlusMatrix.Parse("[1 5; 2 6]");
        Assert.Equal(MaxPlusVector.Parse("[-1 0]"), Assert.Single(matrix.EigenconeGenerators(6)));
    }

    /// <summary>Checks nilpotent matrices, including the empty graph and a loopless singleton.</summary>
    /// <remarks>Without a cycle there is no finite eigenvalue (Baccelli et al. 1992, Chapter 3).</remarks>
    [Fact]
    public void AcyclicMatricesHaveComponentsButNoFiniteEigenpairs()
    {
        var chain = MaxPlusMatrix.Parse("[ε ε ε; 5 ε ε; 0 -2 ε]");
        Assert.Equal(MaxPlusMatrix.Zero(3, 3), chain.Power(3));
        foreach (var matrix in new[] { chain, new MaxPlusMatrix(1, 1), new MaxPlusMatrix(0, 0) })
        {
            var result = matrix.Analyze();
            Assert.Equal(matrix.Rows, result.Components.Count);
            Assert.All(result.Components, c =>
            {
                Assert.True(c.LocalEigenvalue.IsEpsilon);
                Assert.True(c.MaxReachableEigenvalue.IsEpsilon);
                Assert.False(c.IsDistinguished);
            });
            Assert.Empty(result.Eigenvalues);
            Assert.Empty(result.Eigenspaces);
            Assert.Empty(matrix.AllEigenvalues());
            Assert.Empty(matrix.EigenconeGenerators(MaxPlus.Epsilon));
            Assert.Empty(matrix.EigenconeGenerators(0));
        }
    }

    /// <summary>Checks that equal means in disconnected singleton classes preserve every independent ray.</summary>
    /// <remarks>The identity fixes the full cone (Butkovič 2010, Chapter 4).</remarks>
    [Fact]
    public void IdentityHasOneEigenvalueAndOneRayPerCoordinate()
    {
        var matrix = MaxPlusMatrix.Identity(5);
        var result = matrix.Analyze(0);
        Assert.Equal(MaxPlus.E, Assert.Single(result.Eigenvalues));
        var space = Assert.Single(result.Eigenspaces);
        Assert.Equal(5, space.DistinguishedComponents.Count);
        Assert.Equal(Enumerable.Range(0, 5).Select(i => MaxPlusVector.Basis(5, i)), space.Generators);
        AssertEigenpairs(matrix, result);
    }

    /// <summary>Checks tolerance grouping and exact comparison of nearby negative means.</summary>
    /// <remarks>Uses the scaled tolerance on cycle means from the spectral problem of Gaubert (1992).</remarks>
    [Fact]
    public void ToleranceGroupsCloseMeansButDoesNotMergeDisjointSupports()
    {
        var matrix = MaxPlusMatrix.Parse("[-10 ε; ε -10.000000005]");
        var result = matrix.Analyze();
        Assert.Equal(-10.0, Assert.Single(result.Eigenvalues).Value);
        Assert.Equal(2, Assert.Single(result.Eigenspaces).Generators.Count);
        AssertEigenpairs(matrix, result);
        Assert.Equal(new[] { -10.0, -10.000000005 }, matrix.AllEigenvalues(0).Select(x => x.Value));
        Assert.Equal(MaxPlusVector.Basis(2, 1), Assert.Single(matrix.EigenconeGenerators(-10.000000005, 0)));
        Assert.Empty(matrix.EigenconeGenerators(MaxPlus.Top));
    }

    /// <summary>Ensures that a tolerance tie is assessed on the mean, not the whole circuit weight.</summary>
    /// <remarks>Critical circuit means follow Baccelli et al. (1992), Chapter 3.</remarks>
    [Fact]
    public void GroupedCycleMeansDoNotAccumulateToleranceAcrossArcs()
    {
        var matrix = MaxPlusMatrix.Parse("[1 ε ε; ε ε 0.9999999993; ε 0.9999999993 ε]");
        var result = matrix.Analyze();
        var space = Assert.Single(result.Eigenspaces);
        Assert.Equal(1.0, space.Eigenvalue.Value);
        Assert.Collection(space.Generators,
            v => Assert.Equal(MaxPlusVector.Basis(3, 0), v),
            v => Assert.Equal(MaxPlusVector.Parse("[ε 0 0]"), v));
        AssertEigenpairs(matrix, result);
    }

    /// <summary>Checks that vector verification catches loss of precision on a downstream arc.</summary>
    /// <remarks>The full equation of Baccelli et al. (1992), Chapter 3, must hold even outside the critical class.</remarks>
    [Fact]
    public void UnrepresentableDownstreamOffsetFailsVerificationButNotEigenvalueDiscovery()
    {
        // Rounding 1 - 1e20 to -1e20 makes the second coordinate of λ ⊗ v zero instead of one.
        var matrix = new MaxPlusMatrix(new double[,] { { 1e20, double.NegativeInfinity }, { 1, double.NegativeInfinity } });
        Assert.Equal(1e20, Assert.Single(matrix.AllEigenvalues()).Value);
        Assert.Throws<InvalidOperationException>(() => matrix.Analyze());
        Assert.Throws<InvalidOperationException>(() => matrix.EigenconeGenerators(1e20));
    }

    /// <summary>Checks validation of matrices outside the finite-or-ε spectral domain.</summary>
    /// <remarks>Uses the square matrix domain of Baccelli et al. (1992), Chapter 3.</remarks>
    [Fact]
    public void InvalidMatricesAreRejectedByEveryEntryPoint()
    {
        Assert.Throws<ArgumentNullException>(() => ReducibleSpectrum.Analyze(null!));
        Assert.Throws<ArgumentNullException>(() => ReducibleSpectrum.AllEigenvalues(null!));
        Assert.Throws<ArgumentNullException>(() => ReducibleSpectrum.EigenconeGenerators(null!, 0));
        foreach (var matrix in new[] { new MaxPlusMatrix(2, 1), MaxPlusMatrix.Identity(2).With(0, 1, MaxPlus.Top) })
        {
            Assert.Throws<ArgumentException>(() => matrix.Analyze());
            Assert.Throws<ArgumentException>(() => matrix.AllEigenvalues());
            Assert.Throws<ArgumentException>(() => matrix.EigenconeGenerators(0));
        }
    }

    /// <summary>Checks tolerance validation even when the spectrum is empty.</summary>
    /// <param name="tolerance">A negative or non-finite tolerance.</param>
    /// <remarks>Numerical checks concern the eigenproblem of Butkovič (2010), Chapter 4.</remarks>
    [Theory]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(double.PositiveInfinity)]
    public void InvalidTolerancesAreRejected(double tolerance)
    {
        var matrix = new MaxPlusMatrix(0, 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => matrix.Analyze(tolerance));
        Assert.Throws<ArgumentOutOfRangeException>(() => matrix.AllEigenvalues(tolerance));
        Assert.Throws<ArgumentOutOfRangeException>(() => matrix.EigenconeGenerators(0, tolerance));
    }

    private static void AssertEigenpairs(MaxPlusMatrix matrix, Spectral.ReducibleSpectrumResult result)
    {
        Assert.Equal(result.Eigenvalues, matrix.AllEigenvalues());
        Assert.Equal(result.Eigenvalues, result.Eigenspaces.Select(s => s.Eigenvalue));
        foreach (var space in result.Eigenspaces)
        {
            Assert.NotEmpty(space.Generators);
            Assert.Equal(space.Generators, Spectral.ReducibleSpectrum.EigenconeGenerators(matrix, space.Eigenvalue));
            foreach (var vector in space.Generators)
            {
                Assert.Equal(matrix.Rows, vector.Length);
                Assert.True(vector.Max().IsFinite);
                Assert.True((matrix * vector).ApproximatelyEquals(space.Eigenvalue * vector));
            }
        }
    }
}
