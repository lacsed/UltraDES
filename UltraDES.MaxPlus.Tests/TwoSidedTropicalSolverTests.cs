using System;
using UltraDES.MaxPlus.Solvers;
using Xunit;

namespace UltraDES.MaxPlus.Tests;

/// <summary>Checks finite witnesses, infeasibility certificates and two-sided solver diagnostics.</summary>
/// <remarks>See Cuninghame-Green and Butkovič (2003) and Butkovič (2010), Chapter 7.</remarks>
public sealed class TwoSidedTropicalSolverTests
{
    private static MaxPlusVector Witness(TwoSidedSolutionResult result)
    {
        Assert.True(result.IsFeasible, result.InfeasibilityReason);
        Assert.Null(result.InfeasibilityReason);
        Assert.Null(result.ConflictingRow);
        Assert.False(result.IterationLimitReached);
        var x = Assert.IsType<MaxPlusVector>(result.Solution);
        Assert.All(x, entry => Assert.True(entry.IsFinite));
        return x;
    }

    private static void AssertInfeasible(TwoSidedSolutionResult result)
    {
        Assert.False(result.IsFeasible);
        Assert.Null(result.Solution);
        Assert.False(result.IterationLimitReached);
        Assert.False(string.IsNullOrWhiteSpace(result.InfeasibilityReason));
    }

    /// <summary>Checks a solvable and an unsolvable principal system with a shared scale variable.</summary>
    /// <remarks>Homogenizes the examples in ResiduationTests for Butkovič (2010), Corollary 3.1.2.</remarks>
    [Fact]
    public void Equality_ButkovicExamplesAgreeWithPrincipalSolutionCriterion()
    {
        var a = MaxPlusMatrix.Parse("[1 4 ε; 3 1 ε; 2 5 ε]");
        var b = MaxPlusMatrix.Parse("[ε ε 6; ε ε 5; ε ε 7]");
        var x = Witness(a.SolveTwoSidedEquality(b));
        Assert.Equal(MaxPlusVector.FromValues(0, 0, -2), x);
        Assert.Equal(a * x, b * x);
        Assert.True(a.TrySolveTwoSidedEquality(b, out var found));
        Assert.Equal(x, found);

        var impossible = b.With(2, 2, 6);
        AssertInfeasible(a.SolveTwoSidedEquality(impossible));
        Assert.False(a.TrySolveTwoSidedEquality(impossible, out var missing));
        Assert.Null(missing);
    }

    /// <summary>Checks an eigenproblem and rejects a non-eigenvalue for the same matrix.</summary>
    /// <remarks>Uses the Butkovič-style two-critical-class example from SpectralTests (Butkovič 2010, Chapter 4).</remarks>
    [Fact]
    public void Equality_ButkovicEigenproblemHasNormalizedWitnessOnlyAtCycleMean()
    {
        var a = MaxPlusMatrix.Parse("[5 1 2; 3 2 1; 1 2 5]");
        var b = Spectral.KarpEigenvalue(a) * MaxPlusMatrix.Identity(3);
        var x = Witness(a.SolveTwoSidedEquality(b));
        Assert.Equal(MaxPlusVector.FromValues(0, -2, 0), x);
        Assert.Equal(a * x, b * x);
        AssertInfeasible(a.SolveTwoSidedEquality(new MaxPlus(1) * b));
    }

    /// <summary>Checks that the two directions can tighten different coordinates.</summary>
    /// <remarks>Both projections use the same iterate (Cuninghame-Green and Butkovič 2003).</remarks>
    [Fact]
    public void Equality_UsesBothResidualsAndPreservesAnUnconstrainedColumn()
    {
        var a = MaxPlusMatrix.Parse("[2 ε ε ε; ε ε 0 ε]");
        var b = MaxPlusMatrix.Parse("[ε ε 0 ε; ε 3 ε ε]");
        var x = Witness(a.SolveTwoSidedEquality(b));
        Assert.Equal(MaxPlusVector.FromValues(-2, -3, 0, 0), x);
        Assert.Equal(a * x, b * x);
        Assert.Equal(x, Witness(b.SolveTwoSidedEquality(a)));

        var y = Witness(a.SolveTwoSidedInequality(b));
        Assert.Equal(MaxPlusVector.FromValues(-2, 0, 0, 0), y);
        Assert.True((a * y).LessThanOrEqual(b * y));
        Assert.NotEqual(a * y, b * y);
    }

    /// <summary>Checks identical matrices, including empty dimensions and empty supports.</summary>
    /// <remarks>The all-zero initial vector is already fixed (Butkovič 2010, Chapter 7).</remarks>
    [Fact]
    public void IdenticalSides_AcceptTheInitialVectorWithoutProjection()
    {
        foreach (var a in new[] { MaxPlusMatrix.Identity(3), MaxPlusMatrix.Zero(2, 4),
                     MaxPlusMatrix.Zero(0, 3), MaxPlusMatrix.Zero(2, 0), MaxPlusMatrix.Identity(0) })
        {
            var result = a.SolveTwoSidedEquality(a);
            Assert.Equal(0, result.Iterations);
            Assert.Equal(MaxPlusVector.Unit(a.Columns), Witness(result));
            Assert.Equal(result.Solution, Witness(a.SolveTwoSidedInequality(a)));
        }
    }

    /// <summary>Checks direction-sensitive conflicts between finite and all-ε rows.</summary>
    /// <remarks>Every supported row is finite on finite vectors (Butkovič 2010, Chapter 7).</remarks>
    [Fact]
    public void EmptyRow_ProvidesAnOriginalRowCertificateOnlyInTheConflictingDirection()
    {
        var a = MaxPlusMatrix.Parse("[ε ε; ε -3; 2 0]");
        var b = MaxPlusMatrix.Parse("[ε ε; ε ε; 2 0]");
        foreach (var result in new[] { a.SolveTwoSidedEquality(b), b.SolveTwoSidedEquality(a),
                     a.SolveTwoSidedInequality(b) })
        {
            AssertInfeasible(result);
            Assert.Equal(1, result.ConflictingRow);
            Assert.Equal(0, result.Iterations);
        }
        Assert.Equal(MaxPlusVector.Unit(2), Witness(b.SolveTwoSidedInequality(a)));
    }

    /// <summary>Rejects a strictly decreasing orbit with zero span.</summary>
    /// <remarks>A projective eigenvector need not be a fixed point (Gaubert and Sergeev 2013).</remarks>
    [Fact]
    public void UniformDescent_IsNotConvergenceAfterNormalization()
    {
        var a = MaxPlusMatrix.Parse("[1 ε; ε 1]");
        var b = MaxPlusMatrix.Identity(2);
        AssertInfeasible(a.SolveTwoSidedEquality(b));
        AssertInfeasible(a.SolveTwoSidedInequality(b));
        Assert.Equal(MaxPlusVector.Unit(2), Witness(b.SolveTwoSidedInequality(a)));
    }

    /// <summary>Checks the strict finite span cutoff when one coordinate stays at zero.</summary>
    /// <remarks>Only a nonfinite first coordinate could solve this system (Butkovič 2010, Chapter 7).</remarks>
    [Fact]
    public void PartialDescent_ExceedsSpanBoundAndDoesNotReturnAnEpsilonWitness()
    {
        var a = MaxPlusMatrix.Parse("[1 ε]");
        var b = MaxPlusMatrix.Parse("[0 ε]");
        foreach (var result in new[] { a.SolveTwoSidedEquality(b), a.SolveTwoSidedInequality(b) })
        {
            AssertInfeasible(result);
            Assert.Null(result.ConflictingRow);
            Assert.Contains("span", result.InfeasibilityReason!);
            Assert.Equal(6, result.Iterations); // 2 * 2 * 1 + 1 = 5 is still within the bound.
        }
    }

    /// <summary>Checks both signs in a uniquely determined affine witness.</summary>
    /// <remarks>The added scale coordinate must be restored to zero (Butkovič 2010, Chapter 7).</remarks>
    [Fact]
    public void InhomogeneousEquality_RestoresTheOriginAndDropsTheExtraCoordinate()
    {
        var a = MaxPlusMatrix.Parse("[0 ε; ε ε; ε 2]");
        var b = MaxPlusMatrix.Parse("[ε ε; ε 0; -4 ε]");
        var c = MaxPlusVector.Parse("[ε -3 -1]");
        var d = MaxPlusVector.Parse("[3 ε ε]");
        var x = Witness(a.SolveInhomogeneousEquality(b, c, d));
        Assert.Equal(MaxPlusVector.FromValues(3, -3), x);
        Assert.Equal(a * x + c, b * x + d);
        Assert.Equal(x, Witness(b.SolveInhomogeneousEquality(a, d, c)));
        AssertInfeasible(a.SolveInhomogeneousEquality(b, c, d.With(0, 4)));
    }

    /// <summary>Checks lower and upper bounds supplied by opposite constant columns.</summary>
    /// <remarks>These are scalar instances of the inequalities of Butkovič and Zimmermann (2006).</remarks>
    [Fact]
    public void InhomogeneousInequality_DistinguishesAnIntervalFromContradictoryBounds()
    {
        var a = MaxPlusMatrix.Parse("[ε; 0]");
        var b = MaxPlusMatrix.Parse("[0; ε]");
        var c = MaxPlusVector.Parse("[2 ε]");
        var d = MaxPlusVector.Parse("[ε 5]");
        var x = Witness(a.SolveInhomogeneousInequality(b, c, d));
        Assert.InRange(x[0].Value, 2.0, 5.0);
        Assert.True((a * x + c).LessThanOrEqual(b * x + d));
        AssertInfeasible(a.SolveInhomogeneousInequality(b, c, d.With(1, 1)));
        AssertInfeasible(a.SolveInhomogeneousEquality(b, c, d));
    }

    /// <summary>Checks constant-only rows, including an all-ε side after augmentation.</summary>
    /// <remarks>Homogenization applies even without original unknowns (Butkovič 2010, Chapter 7).</remarks>
    [Fact]
    public void InhomogeneousSystems_CheckConstantsWhenThereAreNoVariables()
    {
        var a = MaxPlusMatrix.Zero(2, 0);
        var c = MaxPlusVector.FromValues(-1, 3);
        var d = MaxPlusVector.FromValues(0, 3);
        Assert.Empty(Witness(a.SolveInhomogeneousEquality(a, c, c)));
        Assert.Empty(Witness(a.SolveInhomogeneousInequality(a, c, d)));
        AssertInfeasible(a.SolveInhomogeneousEquality(a, c, d));
        var conflict = a.SolveInhomogeneousInequality(a, c, d.With(1, MaxPlus.Epsilon));
        AssertInfeasible(conflict);
        Assert.Equal(1, conflict.ConflictingRow);
    }

    /// <summary>Checks the final permitted update and distinguishes timeout from a contradiction.</summary>
    /// <remarks>Each projection propagates the bound one link (Cuninghame-Green and Butkovič 2003).</remarks>
    [Fact]
    public void IterationBudget_ChecksLastCandidateWithoutClaimingInfeasibilityOnTimeout()
    {
        var a = MaxPlusMatrix.Parse("[2 ε ε; ε 3 ε]");
        var b = MaxPlusMatrix.Parse("[ε 0 ε; ε ε 0]");
        var options = new TwoSidedSolverOptions(MaxIterations: 1);
        var limited = a.SolveTwoSidedEquality(b, options);
        Assert.True(limited.IterationLimitReached);
        Assert.False(limited.IsFeasible);
        Assert.Equal(1, limited.Iterations);
        Assert.Null(limited.Solution);
        Assert.Null(limited.InfeasibilityReason);
        Assert.Null(limited.ConflictingRow);
        Assert.False(a.TrySolveTwoSidedEquality(b, out var missing, options));
        Assert.Null(missing);

        var complete = a.SolveTwoSidedEquality(b, options with { MaxIterations = 2 });
        Assert.Equal(2, complete.Iterations);
        Assert.Equal(MaxPlusVector.FromValues(-5, -3, 0), Witness(complete));
    }

    /// <summary>Checks residual tolerance against both near-zero and large row values.</summary>
    /// <param name="left">The larger coefficient.</param>
    /// <param name="right">The smaller coefficient within default tolerance.</param>
    /// <remarks>Uses the library comparison rule for the equations of Butkovič (2010), Chapter 7.</remarks>
    [Theory]
    [InlineData(0.0000000005, 0.0)]
    [InlineData(1000000000.5, 1000000000.0)]
    public void Tolerance_AppliesToProductsAndCanBeSetToZero(double left, double right)
    {
        var a = new MaxPlusMatrix(new double[,] { { left } });
        var b = new MaxPlusMatrix(new double[,] { { right } });
        Assert.Equal(MaxPlusVector.Unit(1), Witness(a.SolveTwoSidedEquality(b)));
        Assert.Equal(MaxPlusVector.Unit(1), Witness(a.SolveTwoSidedInequality(b)));
        var exact = new TwoSidedSolverOptions { Tolerance = 0 };
        AssertInfeasible(a.SolveTwoSidedEquality(b, exact));
        AssertInfeasible(a.SolveTwoSidedInequality(b, exact));
    }

    /// <summary>Checks relative tolerance at the original scale, not at the augmented origin.</summary>
    /// <remarks>Translation preserves exact equations but changes relative errors (Butkovič 2010, Chapter 7).</remarks>
    [Fact]
    public void InhomogeneousEquality_ChecksToleranceAfterRestoringTheOrigin()
    {
        var a = MaxPlusMatrix.Parse("[0; 0]");
        var b = MaxPlusMatrix.Zero(2, 1);
        var c = MaxPlusVector.Epsilon(2);
        var d = MaxPlusVector.FromValues(1e9, 1e9 + 0.5);
        var x = Witness(a.SolveInhomogeneousEquality(b, c, d, new TwoSidedSolverOptions(MaxIterations: 1)));
        Assert.True((a * x + c).ApproximatelyEquals(b * x + d));
        AssertInfeasible(a.SolveInhomogeneousEquality(b, c, d, new TwoSidedSolverOptions(Tolerance: 0)));
    }

    /// <summary>Prevents two overflowing products from impersonating equal empty rows.</summary>
    /// <remarks>Supported rows must stay finite on a finite solution (Butkovič 2010, Chapter 7).</remarks>
    [Fact]
    public void Equality_RejectsSpuriousEpsilonProductsFromOverflow()
    {
        const double eps = double.NegativeInfinity;
        var a = new MaxPlusMatrix(new[,] { { 1e308, eps }, { -1.6e308, eps } });
        var b = new MaxPlusMatrix(new[,] { { eps, 0.0 }, { -1.7e308, eps } });
        Assert.Throws<ArithmeticException>(() => a.SolveTwoSidedEquality(b));
    }

    /// <summary>Cross-checks all pairs of two-by-two matrices over {ε, 0, 1} by enumeration.</summary>
    /// <remarks>
    /// For two unknowns, fixing maximizing terms gives interval constraints on their difference
    /// with finite endpoints in {−1, 0, 1} (Butkovič 2010, Chapter 7). Thus three probes suffice.
    /// </remarks>
    [Fact]
    public void SmallSystems_AgreeWithIndependentFiniteWitnessEnumeration()
    {
        var values = new[] { double.NegativeInfinity, 0.0, 1.0 };
        var matrices = new MaxPlusMatrix[81];
        for (var i = 0; i < matrices.Length; i++)
            matrices[i] = new MaxPlusMatrix(new double[,]
            {
                { values[i % 3], values[i / 3 % 3] },
                { values[i / 9 % 3], values[i / 27] }
            });

        var probes = new[] { MaxPlusVector.FromValues(-1, 0), MaxPlusVector.Unit(2), MaxPlusVector.FromValues(0, -1) };
        var options = new TwoSidedSolverOptions(MaxIterations: 10, Tolerance: 0);
        foreach (var a in matrices)
        foreach (var b in matrices)
        {
            var hasEquality = false;
            var hasInequality = false;
            foreach (var probe in probes)
            {
                var left = a * probe;
                var right = b * probe;
                hasEquality |= left == right;
                hasInequality |= left.LessThanOrEqual(right);
            }

            var equality = a.SolveTwoSidedEquality(b, options);
            if (hasEquality)
            {
                var x = Witness(equality);
                Assert.Equal(MaxPlus.E, x.Max());
                Assert.Equal(a * x, b * x);
            }
            else AssertInfeasible(equality);

            var inequality = a.SolveTwoSidedInequality(b, options);
            if (hasInequality)
            {
                var x = Witness(inequality);
                Assert.Equal(MaxPlus.E, x.Max());
                Assert.True((a * x).LessThanOrEqual(b * x));
            }
            else AssertInfeasible(inequality);
        }
    }

    /// <summary>Checks invalid coefficient arrays, shapes and constant columns.</summary>
    /// <remarks>The finite formulation uses real or ε coefficients (Butkovič 2010, Chapter 7).</remarks>
    [Fact]
    public void InvalidInputs_AreRejectedBeforeIteration()
    {
        var a = MaxPlusMatrix.Identity(2);
        var c = MaxPlusVector.Unit(2);
        var top = a.With(1, 1, MaxPlus.Top);
        Assert.Throws<ArgumentNullException>(() => TwoSidedTropicalSolver.SolveTwoSidedEquality(null!, a));
        Assert.Throws<ArgumentNullException>(() => a.TrySolveTwoSidedEquality(null!, out _));
        Assert.Throws<ArgumentNullException>(() => a.SolveInhomogeneousEquality(a, null!, c));
        Assert.Throws<ArgumentNullException>(() => a.SolveInhomogeneousInequality(a, c, null!));
        Assert.Throws<ArgumentException>(() => a.SolveTwoSidedEquality(MaxPlusMatrix.Zero(1, 2)));
        Assert.Throws<ArgumentException>(() => a.SolveTwoSidedInequality(MaxPlusMatrix.Zero(2, 1)));
        Assert.Throws<ArgumentException>(() => a.SolveInhomogeneousEquality(a, MaxPlusVector.Unit(1), c));
        Assert.Throws<ArgumentException>(() => a.SolveInhomogeneousInequality(a, c, MaxPlusVector.Unit(3)));
        Assert.Throws<ArgumentException>(() => top.SolveTwoSidedEquality(a));
        Assert.Throws<ArgumentException>(() => a.SolveTwoSidedInequality(top));
        Assert.Throws<ArgumentException>(() => a.SolveInhomogeneousEquality(a, MaxPlusVector.Top(2), c));
        Assert.Throws<ArgumentException>(() => a.SolveInhomogeneousInequality(a, c, MaxPlusVector.Top(2)));
    }

    /// <summary>Checks invalid budgets and tolerances even on a trivial system.</summary>
    /// <remarks>These settings control the projection iteration of Cuninghame-Green and Butkovič (2003).</remarks>
    [Fact]
    public void InvalidOptions_AreRejectedBeforeTheInitialResidualCheck()
    {
        var a = MaxPlusMatrix.Identity(1);
        foreach (var budget in new[] { 0, -1 })
            Assert.Throws<ArgumentOutOfRangeException>(() => a.SolveTwoSidedEquality(a, new TwoSidedSolverOptions(budget)));
        foreach (var tolerance in new[] { -1.0, double.NaN, double.NegativeInfinity, double.PositiveInfinity })
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                a.SolveTwoSidedInequality(a, new TwoSidedSolverOptions(Tolerance: tolerance)));
    }
}
