using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace UltraDES.MaxPlus.Tests;

/// <summary>Checks tropical permanents, assignment certificates and strong nonsingularity.</summary>
/// <remarks>See Kuhn (1955), Munkres (1957) and Butkovič (2010), Chapters 1 and 6.</remarks>
public sealed class TropicalPermanentTests
{
    /// <summary>Compares the solver with enumeration of all permutations on dense and sparse matrices.</summary>
    /// <param name="n">The number of rows and columns.</param>
    /// <remarks>Uses the defining maximum and uniqueness criterion of Butkovič (2010), Chapters 1 and 6.</remarks>
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void ExhaustivePermutationOracleAgreesOnSeededMatrices(int n)
    {
        var random = new Random(1957 + n);
        for (var trial = 0; trial < 100; trial++)
        {
            var entries = new double[n, n];
            var forbiddenProbability = (trial % 4) * 0.2;
            for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
                entries[i, j] = random.NextDouble() < forbiddenProbability
                    ? double.NegativeInfinity
                    : random.Next(-4, 5) / 2.0;

            var matrix = new MaxPlusMatrix(entries);
            var (maximum, count) = EnumerateAssignments(matrix);
            var result = matrix.ComputeTropicalPermanent(tolerance: 0);
            Assert.Equal(maximum, result.Permanent.Value);
            Assert.Equal(count > 0, result.HasFiniteMatching);
            Assert.Equal(count == 1, result.IsStronglyNonsingular);
            Assert.Equal(count > 1, result.AlternatePermutation is not null);
            if (result.HasFiniteMatching) AssertCertificate(matrix, result);
        }
    }

    /// <summary>Checks a tight three-cycle with a preceding row that must keep its column.</summary>
    /// <remarks>Only the alternating cycle can be exchanged in the matching (Kuhn, 1955).</remarks>
    [Fact]
    public void MultipleOptimaRotateOnlyRowsOnTheCycle()
    {
        var matrix = MaxPlusMatrix.Parse("[7 ε 7 ε; ε 4 4 ε; ε ε 2 2; ε 8 ε 8]");
        Spectral.TropicalPermanentResult result = Spectral.TropicalPermanent.ComputeTropicalPermanent(matrix);
        Assert.Equal(21.0, result.Permanent.Value);
        Assert.False(result.IsStronglyNonsingular);
        Assert.False(matrix.IsStronglyNonsingular());
        var alternate = result.AlternatePermutation;
        Assert.NotNull(alternate);
        Assert.Equal(0, alternate[0]);
        for (var i = 1; i < 4; i++) Assert.NotEqual(result.OptimalPermutation[i], alternate[i]);
        AssertCertificate(matrix, result);
    }

    /// <summary>Distinguishes extra tight edges from a genuine alternating cycle.</summary>
    /// <remarks>Strong regularity requires a unique optimum, not unique row maxima (Butkovič, 2010, Chapter 6).</remarks>
    [Fact]
    public void AcyclicTightGraphHasOnlyOneOptimum()
    {
        var matrix = MaxPlusMatrix.Parse("[0 0 0; ε 0 0; ε ε 0]");
        var result = matrix.ComputeTropicalPermanent();
        Assert.True(result.IsStronglyNonsingular);
        Assert.Null(result.AlternatePermutation);
        Assert.Equal(new[] { 0, 1, 2 }, result.OptimalPermutation);
        AssertCertificate(matrix, result);
    }

    /// <summary>Checks infeasible support, including a Hall obstruction without isolated vertices.</summary>
    /// <param name="entries">A matrix with no perfect matching of finite entries.</param>
    /// <remarks>See Hall (1935), <i>On representatives of subsets</i>.</remarks>
    [Theory]
    [InlineData("[ε]")]
    [InlineData("[1 2; ε ε]")]
    [InlineData("[3 ε ε; 1 ε ε; ε 4 5]")]
    public void MissingFinitePerfectMatchingReturnsEpsilonAndNoCertificates(string entries)
    {
        var matrix = MaxPlusMatrix.Parse(entries);
        var result = matrix.ComputeTropicalPermanent();
        Assert.False(result.HasFiniteMatching);
        Assert.False(result.IsStronglyNonsingular);
        Assert.Equal(MaxPlus.Epsilon, result.Permanent);
        Assert.Equal(MaxPlus.Epsilon, matrix.TropicalPermanentValue());
        Assert.Empty(result.OptimalPermutation);
        Assert.Empty(result.RowPotentials);
        Assert.Empty(result.ColumnPotentials);
        Assert.Null(result.AlternatePermutation);
    }

    /// <summary>Checks the unique empty permutation and the multiplicative unit.</summary>
    /// <remarks>See Butkovič (2010), Chapter 1, for max-plus multiplication.</remarks>
    [Fact]
    public void EmptyAssignmentHasWeightZero()
    {
        var matrix = MaxPlusMatrix.Identity(0);
        var result = matrix.ComputeTropicalPermanent();
        Assert.Equal(MaxPlus.E, result.Permanent);
        Assert.True(result.HasFiniteMatching);
        Assert.True(result.IsStronglyNonsingular);
        Assert.Null(result.AlternatePermutation);
        AssertCertificate(matrix, result);
    }

    /// <summary>Checks negative weights on diagonal and permuted diagonal supports.</summary>
    /// <remarks>Each support forces one finite permutation (Butkovič, 2010, Chapter 6).</remarks>
    [Fact]
    public void NegativeMonomialMatricesHaveUniqueNegativePermanents()
    {
        var diagonal = MaxPlusMatrix.Parse("[-2 ε ε; ε -4 ε; ε ε -1]");
        var permuted = MaxPlusMatrix.Parse("[ε ε -2; -4 ε ε; ε -1 ε]");
        Assert.Equal(new[] { 0, 1, 2 }, diagonal.ComputeTropicalPermanent().OptimalPermutation);
        Assert.Equal(new[] { 2, 0, 1 }, permuted.ComputeTropicalPermanent().OptimalPermutation);
        foreach (var matrix in new[] { diagonal, permuted })
        {
            Assert.Equal(-7.0, matrix.TropicalPermanentValue().Value);
            Assert.True(matrix.IsStronglyNonsingular());
            AssertCertificate(matrix, matrix.ComputeTropicalPermanent());
        }
    }

    /// <summary>Checks complementary slackness after several rows compete for the same column.</summary>
    /// <remarks>Uses the dual optimality conditions of Kuhn (1955) and Munkres (1957).</remarks>
    [Fact]
    public void FractionalWeightsHaveFeasibleDualAndTightOptimalAssignment()
    {
        var matrix = MaxPlusMatrix.Parse("[9.5 8.25 1; 9 ε 3; 7 6 5.25]");
        var result = matrix.ComputeTropicalPermanent();
        Assert.Equal(22.5, result.Permanent.Value);
        Assert.Equal(new[] { 1, 0, 2 }, result.OptimalPermutation);
        Assert.True(result.IsStronglyNonsingular);
        AssertCertificate(matrix, result);
    }

    /// <summary>Checks that a forbidden edge does not discard slack from an earlier tree row.</summary>
    /// <remarks>Hungarian augmentation uses the entire alternating tree (Munkres, 1957).</remarks>
    [Fact]
    public void SparseAugmentationRetainsEarlierFrontierEdges()
    {
        var matrix = MaxPlusMatrix.Parse("[10 8 ε; 11 ε ε; ε 20 -2]");
        var result = matrix.ComputeTropicalPermanent();
        Assert.Equal(17.0, result.Permanent.Value);
        Assert.Equal(new[] { 1, 0, 2 }, result.OptimalPermutation);
        Assert.True(result.IsStronglyNonsingular);
        AssertCertificate(matrix, result);
    }

    /// <summary>Checks the inclusive absolute slack threshold without perturbing the objective.</summary>
    /// <remarks>The tolerance relaxes the equality graph of Kuhn (1955) only.</remarks>
    [Fact]
    public void ToleranceChangesTheTightGraphButNotTheMaximizer()
    {
        const double gap = 1.0 / 1024;
        var matrix = new MaxPlusMatrix(new double[,] { { 1024, 1024 - gap }, { 1024, 1024 } });
        Assert.True(matrix.IsStronglyNonsingular(0));
        Assert.True(matrix.IsStronglyNonsingular(gap / 2));
        var result = matrix.ComputeTropicalPermanent(gap);
        Assert.False(result.IsStronglyNonsingular);
        Assert.Equal(2048.0, result.Permanent.Value);
        Assert.Equal(new[] { 0, 1 }, result.OptimalPermutation);
        Assert.NotNull(result.AlternatePermutation);
        Assert.Equal(new[] { 1, 0 }, result.AlternatePermutation);
    }

    /// <summary>Exercises a dense 25-by-25 assignment with a known unique optimum.</summary>
    /// <remarks>The column bonus is constant over permutations (Kuhn, 1955). A factorial search
    /// would visit 25! assignments; the test does not depend on machine-specific timing.</remarks>
    [Fact]
    public void Dense25By25PerformanceCaseRecoversPlantedPermutation()
    {
        const int n = 25;
        var entries = new double[n, n];
        var expected = new int[n];
        for (var i = 0; i < n; i++)
        {
            expected[i] = (7 * i + 3) % n;
            for (var j = 0; j < n; j++)
            {
                var distance = j - expected[i];
                entries[i, j] = 3 * i - 2 * j + (j == 0 ? 1000 : 0) - distance * distance;
            }
        }
        var matrix = new MaxPlusMatrix(entries);
        var result = matrix.ComputeTropicalPermanent();
        Assert.Equal(1300.0, result.Permanent.Value);
        Assert.Equal(expected, result.OptimalPermutation);
        Assert.True(result.IsStronglyNonsingular);
        AssertCertificate(matrix, result);
    }

    /// <summary>Checks the square, finite-or-ε input domain and tolerance validation.</summary>
    /// <remarks>Assignment duality uses real labels (Munkres, 1957), excluding positive infinity.</remarks>
    [Fact]
    public void InvalidArgumentsAreRejectedEvenBeforeMatching()
    {
        Assert.Throws<ArgumentNullException>(() => TropicalPermanent.ComputeTropicalPermanent(null!));
        Assert.Throws<ArgumentException>(() => new MaxPlusMatrix(3, 2).TropicalPermanentValue());
        Assert.Throws<ArgumentException>(() => MaxPlusMatrix.Identity(2).With(0, 1, MaxPlus.Top).IsStronglyNonsingular());
        foreach (var invalid in new[] { -1.0, double.NaN, double.NegativeInfinity, double.PositiveInfinity })
            Assert.Throws<ArgumentOutOfRangeException>(() => new MaxPlusMatrix(2, 2).ComputeTropicalPermanent(invalid));
    }

    private static (double Maximum, int Count) EnumerateAssignments(MaxPlusMatrix matrix)
    {
        var maximum = double.NegativeInfinity;
        var count = 0;
        var used = new bool[matrix.Rows];
        Visit(0, 0.0);
        return (maximum, count);

        void Visit(int row, double sum)
        {
            if (row == matrix.Rows)
            {
                if (double.IsNegativeInfinity(sum)) return;
                if (sum > maximum)
                {
                    maximum = sum;
                    count = 1;
                }
                else if (sum == maximum) count++;
                return;
            }
            for (var j = 0; j < matrix.Columns; j++)
            {
                if (used[j]) continue;
                used[j] = true;
                Visit(row + 1, sum + matrix[row, j].Value);
                used[j] = false;
            }
        }
    }

    private static void AssertCertificate(MaxPlusMatrix matrix, Spectral.TropicalPermanentResult result)
    {
        Assert.True(result.HasFiniteMatching);
        var u = result.RowPotentials;
        var v = result.ColumnPotentials;
        Assert.Equal(matrix.Rows, u.Count);
        Assert.Equal(matrix.Columns, v.Count);
        Assert.Equal(result.Permanent.Value, u.Sum() + v.Sum(), 10);
        for (var i = 0; i < matrix.Rows; i++)
        for (var j = 0; j < matrix.Columns; j++)
            Assert.True(u[i] + v[j] >= matrix[i, j].Value - 1e-10, $"Negative slack at ({i}, {j}).");

        CheckPermutation(result.OptimalPermutation);
        if (result.AlternatePermutation is { } alternate)
        {
            Assert.False(result.OptimalPermutation.SequenceEqual(alternate));
            CheckPermutation(alternate);
        }

        void CheckPermutation(IReadOnlyList<int> permutation)
        {
            Assert.Equal(Enumerable.Range(0, matrix.Rows), permutation.OrderBy(j => j));
            var weight = 0.0;
            for (var i = 0; i < matrix.Rows; i++)
            {
                var j = permutation[i];
                Assert.True(matrix[i, j].IsFinite);
                Assert.Equal(matrix[i, j].Value, u[i] + v[j], 10);
                weight += matrix[i, j].Value;
            }
            Assert.Equal(result.Permanent.Value, weight, 10);
        }
    }
}
