using Xunit;

namespace UltraDES.MaxPlus.Tests;

public class KleeneTests
{
    private static MaxPlusMatrix IterativeStar(MaxPlusMatrix a)
    {
        var n = a.Rows;
        var sum = MaxPlusMatrix.Identity(n);
        if (n <= 1) return sum;

        var power = a;
        sum = sum + power;
        for (var k = 2; k < n; k++)
        {
            power = power * a;
            sum = sum + power;
        }

        return sum;
    }

    private static MaxPlusMatrix IterativePlus(MaxPlusMatrix a)
    {
        var n = a.Rows;
        if (n == 0) return MaxPlusMatrix.Zero(0, 0);

        var power = a;
        var sum = power;
        for (var k = 2; k <= n; k++)
        {
            power = power * a;
            sum = sum + power;
        }

        return sum;
    }

    /// <summary>
    /// Generates a random n×n matrix guaranteed to have no strictly positive circuits by applying
    /// a potential shift A[i, j] = pi[i] - pi[j] - slack, with optional zero-slack entries to create
    /// zero-weight circuits while still having mixed positive and negative weights.
    /// </summary>
    private static MaxPlusMatrix RandomNonPositiveCycleMatrix(
        Random rng,
        int n,
        double density = 0.5,
        bool realWeights = false,
        double zeroSlackProb = 0.2)
    {
        var pi = new double[n];
        for (var i = 0; i < n; i++)
        {
            pi[i] = realWeights ? Math.Round(rng.NextDouble() * 20.0 - 10.0, 2) : rng.Next(-10, 11);
        }

        var entries = new MaxPlus[n, n];
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                if (rng.NextDouble() > density)
                {
                    entries[i, j] = MaxPlus.Epsilon;
                    continue;
                }

                double slack;
                if (rng.NextDouble() < zeroSlackProb)
                {
                    slack = 0.0;
                }
                else
                {
                    slack = realWeights ? Math.Round(rng.NextDouble() * 8.0 + 0.1, 2) : rng.Next(1, 9);
                }

                entries[i, j] = pi[i] - pi[j] - slack;
            }
        }

        return new MaxPlusMatrix(entries);
    }

    private static MaxPlusMatrix RandomDag(Random rng, int n, double density = 0.6)
    {
        // Random topological order
        var perm = Enumerable.Range(0, n).ToArray();
        for (var i = n - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (perm[i], perm[j]) = (perm[j], perm[i]);
        }

        var entries = new MaxPlus[n, n];
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++) entries[i, j] = MaxPlus.Epsilon;
        }

        // Baccelli convention: A[to, from] != eps is arc from -> to
        for (var a = 0; a < n; a++)
        {
            for (var b = a + 1; b < n; b++)
            {
                if (rng.NextDouble() <= density)
                {
                    var from = perm[a];
                    var to = perm[b];
                    entries[to, from] = rng.Next(-5, 12);
                }
            }
        }

        return new MaxPlusMatrix(entries);
    }

    [Fact]
    public void StarAndPlus_TextbookDagExample_BaccelliConvention()
    {
        // Precedence graph arcs (j -> i): 0 -> 1 (weight 3), 1 -> 2 (weight 4), 0 -> 2 (weight 5)
        // So A[1,0] = 3, A[2,1] = 4, A[2,0] = 5; longest path 0 -> 1 -> 2 has weight 7.
        var a = MaxPlusMatrix.Parse("[ε ε ε; 3 ε ε; 5 4 ε]");

        var star = a.Star();
        var plus = a.Plus();

        Assert.Equal(MaxPlusMatrix.Parse("[e ε ε; 3 e ε; 7 4 e]"), star);
        Assert.Equal(MaxPlusMatrix.Parse("[ε ε ε; 3 ε ε; 7 4 ε]"), plus);
        Assert.Equal(MaxPlusMatrix.Identity(3) + a * star, star);
        Assert.Equal(a * star, plus);
        Assert.Equal(star * a, plus);
        Assert.Equal(IterativeStar(a), star);
        Assert.Equal(IterativePlus(a), plus);
    }

    [Fact]
    public void StarAndPlus_NegativeAndZeroCycles_MatchExactAlgebraicIdentities()
    {
        // Cycle 0 -> 1 -> 0 has weight 2 + (-5) = -3 (negative).
        // Cycle 1 -> 2 -> 1 has weight 4 + (-4) = 0 (zero-weight cycle).
        // Arc 2 -> 0 has weight -3 => cycle 0 -> 1 -> 2 -> 0 has weight 2 + 4 - 3 = 3? No, keep <= 0:
        // Use A[1,0] = 2 (0->1), A[0,1] = -5 (1->0), A[2,1] = 4 (1->2), A[1,2] = -4 (2->1), A[0,2] = -6 (2->0).
        // Cycles: 0->1->0 = -3; 1->2->1 = 0; 0->1->2->0 = 2+4-6 = 0.
        var a = MaxPlusMatrix.Parse("[ε -5 -6; 2 ε -4; ε 4 ε]");

        var star = a.Star();
        var plus = a.Plus();
        var e = MaxPlusMatrix.Identity(3);

        Assert.Equal(IterativeStar(a), star);
        Assert.Equal(IterativePlus(a), plus);
        Assert.Equal(e + a * star, star);
        Assert.Equal(e + star * a, star);
        Assert.Equal(a * star, plus);
        Assert.Equal(star * a, plus);
        Assert.Equal(e + plus, star);
        Assert.Equal(star, star * star);
        Assert.Equal(star, star.Star());

        // Diagonal of A+ reflects max nonempty circuit weights: all three nodes lie on a zero cycle.
        Assert.Equal(MaxPlus.E, plus[0, 0]);
        Assert.Equal(MaxPlus.E, plus[1, 1]);
        Assert.Equal(MaxPlus.E, plus[2, 2]);
    }

    [Fact]
    public void StarAndPlus_PureNegativeCycle_PlusDiagonalIsStrictlyNegative()
    {
        // 0 -> 1 (weight 2), 1 -> 0 (weight -5): cycle weight -3
        var a = MaxPlusMatrix.Parse("[ε -5; 2 ε]");

        var star = a.Star();
        var plus = a.Plus();

        Assert.Equal(MaxPlusMatrix.Parse("[e -5; 2 e]"), star);
        Assert.Equal(MaxPlusMatrix.Parse("[-3 -5; 2 -3]"), plus);
        Assert.Equal(a * star, plus);
        Assert.Equal(MaxPlusMatrix.Identity(2) + plus, star);
    }

    [Fact]
    public void StarAndPlus_SeededRandomDagsAndNonPositiveCycles_MatchIterativePowers()
    {
        var rng = new Random(20261215);

        // Random DAGs (integer weights)
        for (var trial = 0; trial < 40; trial++)
        {
            var n = rng.Next(1, 9);
            var a = RandomDag(rng, n, density: 0.55);

            Assert.True(a.TryStar(out var star));
            Assert.True(a.TryPlus(out var plus));

            var expectedStar = IterativeStar(a);
            var expectedPlus = IterativePlus(a);
            var e = MaxPlusMatrix.Identity(n);

            Assert.Equal(expectedStar, star);
            Assert.Equal(expectedPlus, plus);
            Assert.Equal(star, e + a * star);
            Assert.Equal(star, e + star * a);
            Assert.Equal(plus, a * star);
            Assert.Equal(plus, star * a);
            Assert.Equal(star, star * star);
        }

        // Random potential-shifted non-positive-cycle matrices (integer and real weights)
        for (var trial = 0; trial < 50; trial++)
        {
            var n = rng.Next(1, 9);
            var real = trial >= 25;
            var a = RandomNonPositiveCycleMatrix(rng, n, density: 0.55, realWeights: real);

            Assert.True(a.TryStar(out var star));
            Assert.True(a.TryPlus(out var plus));

            var expectedStar = IterativeStar(a);
            var expectedPlus = IterativePlus(a);
            var e = MaxPlusMatrix.Identity(n);

            Assert.True(star.ApproximatelyEquals(expectedStar, 1e-9), $"Star mismatch on trial {trial}");
            Assert.True(plus.ApproximatelyEquals(expectedPlus, 1e-9), $"Plus mismatch on trial {trial}");
            Assert.True((e + a * star).ApproximatelyEquals(star, 1e-9));
            Assert.True((e + star * a).ApproximatelyEquals(star, 1e-9));
            Assert.True((a * star).ApproximatelyEquals(plus, 1e-9));
            Assert.True((star * a).ApproximatelyEquals(plus, 1e-9));
            Assert.True((e + plus).ApproximatelyEquals(star, 1e-9));
            Assert.True((star * star).ApproximatelyEquals(star, 1e-9));
        }
    }

    [Fact]
    public void PositiveCircuit_DetectedByStarTryStarPlusTryPlusAndFixedPoint()
    {
        var positiveMatrices = new[]
        {
            // 1x1 positive self-loop
            MaxPlusMatrix.Parse("[0.5]"),
            // Positive self-loop at last node
            MaxPlusMatrix.Parse("[ε ε ε; 1 ε ε; ε 2 0.01]"),
            // Positive 2-cycle (weight 7 + (-6) = 1 > 0)
            MaxPlusMatrix.Parse("[ε -6; 7 ε]"),
            // Positive 3-cycle: 0 -> 1 (-2), 1 -> 2 (-3), 2 -> 0 (6) => weight +1
            MaxPlusMatrix.Parse("[ε ε 6; -2 ε ε; ε -3 ε]"),
            // Disconnected graph: nodes 0-1 acyclic, nodes 2-3 have positive cycle (weight +2)
            MaxPlusMatrix.Parse("[ε ε ε ε; 5 ε ε ε; ε ε ε 3; ε ε -1 ε]"),
            // Heidergott running example [3 7; 2 4] has positive circuits
            MaxPlusMatrix.Parse("[3 7; 2 4]")
        };

        foreach (var a in positiveMatrices)
        {
            var b = MaxPlusVector.Unit(a.Rows);

            Assert.Throws<InvalidOperationException>(() => a.Star());
            Assert.Throws<InvalidOperationException>(() => a.Plus());
            Assert.Throws<InvalidOperationException>(() => MaxPlusMatrix.SolveFixedPoint(a, b));

            Assert.False(a.TryStar(out var star));
            Assert.Null(star);
            Assert.False(a.TryPlus(out var plus));
            Assert.Null(plus);
            Assert.False(MaxPlusMatrix.TrySolveFixedPoint(a, b, out var sol));
            Assert.Null(sol);
        }
    }

    [Fact]
    public void TopEntry_RejectedByStarAndPlus()
    {
        // Even in a DAG (no cycle), Top (+inf) is rejected for Kleene closure.
        var a = MaxPlusMatrix.Parse("[ε ε; ⊤ ε]");
        var b = MaxPlusVector.Create([0, 0]);

        Assert.Throws<InvalidOperationException>(() => a.Star());
        Assert.Throws<InvalidOperationException>(() => a.Plus());
        Assert.Throws<InvalidOperationException>(() => MaxPlusMatrix.SolveFixedPoint(a, b));

        Assert.False(a.TryStar(out var star));
        Assert.Null(star);
        Assert.False(a.TryPlus(out var plus));
        Assert.Null(plus);
        Assert.False(MaxPlusMatrix.TrySolveFixedPoint(a, b, out var sol));
        Assert.Null(sol);
    }

    [Fact]
    public void ZeroWeightCycle_ToleranceClamping_HandlesFloatingPointRounding()
    {
        // 3-cycle whose weight is 1e-12 (within default 1e-9 tolerance, positive under tolerance 0)
        var a = MaxPlusMatrix.FromRows(
            new[] { double.NegativeInfinity, double.NegativeInfinity, 1.0 / 3.0 + 1e-12 },
            new[] { -1.0 / 6.0, double.NegativeInfinity, double.NegativeInfinity },
            new[] { double.NegativeInfinity, -1.0 / 6.0, double.NegativeInfinity });

        Assert.True(a.TryStar(out var star));
        Assert.Equal(MaxPlus.E, star[0, 0]);
        Assert.Equal(MaxPlus.E, star[1, 1]);
        Assert.Equal(MaxPlus.E, star[2, 2]);
        Assert.True((MaxPlusMatrix.Identity(3) + a * star).ApproximatelyEquals(star, 1e-9));

        // With strict zero tolerance, the +1e-12 cycle is rejected as positive
        Assert.False(a.TryStar(out _, tolerance: 0.0));
        Assert.Throws<InvalidOperationException>(() => a.Star(tolerance: 0.0));
    }

    [Fact]
    public void SolveFixedPoint_SatisfiesEquationAndIsLeastSolution()
    {
        // Baccelli et al. (1992), Theorem 3.17: x = A* ⊗ b is the least solution of x = A ⊗ x ⊕ b
        // Matrix with a zero-weight cycle (0 <-> 1) and an edge into node 2
        var a = MaxPlusMatrix.Parse("[ε -2 ε; 2 ε ε; 1 3 -1]");
        MaxPlusVector b = [1, 0, 2];

        var x = MaxPlusMatrix.SolveFixedPoint(a, b);
        Assert.True(MaxPlusMatrix.TrySolveFixedPoint(a, b, out var tryX));
        Assert.Equal(x, tryX);

        // Fixed-point equation x = A ⊗ x ⊕ b
        Assert.Equal(x, a * x + b);

        // Construct another solution y > x using an eigenvector of the zero cycle [0, 2, 5] shifted up
        MaxPlusVector y = [10, 12, 15];
        Assert.Equal(y, a * y + b);
        Assert.True(x.LessThanOrEqual(y));
        Assert.NotEqual(x, y);

        // Randomized check of fixed-point equation and minimality over sub-solutions A ⊗ y ⊕ b <= y
        var rng = new Random(98765);
        for (var trial = 0; trial < 40; trial++)
        {
            var n = rng.Next(1, 8);
            var mat = RandomNonPositiveCycleMatrix(rng, n, density: 0.5, realWeights: trial >= 20);
            var vecEntries = new MaxPlus[n];
            for (var i = 0; i < n; i++)
            {
                vecEntries[i] = rng.NextDouble() < 0.2 ? MaxPlus.Epsilon : rng.Next(-5, 10);
            }
            var rhs = new MaxPlusVector(vecEntries);

            var least = MaxPlusMatrix.SolveFixedPoint(mat, rhs);
            Assert.True((mat * least + rhs).ApproximatelyEquals(least, 1e-9));

            // Any y = A* ⊗ (rhs ⊕ delta) satisfies A ⊗ y ⊕ rhs <= y and must satisfy least <= y
            var deltaEntries = new MaxPlus[n];
            for (var i = 0; i < n; i++) deltaEntries[i] = rng.Next(-3, 15);
            var yCandidate = mat.Star() * (rhs + new MaxPlusVector(deltaEntries));
            Assert.True((mat * yCandidate + rhs).LessThanOrEqual(yCandidate, 1e-9));
            Assert.True(least.LessThanOrEqual(yCandidate, 1e-9));
        }
    }

    [Fact]
    public void SolveFixedPoint_WithEpsilonAndTopInRhs()
    {
        var a = MaxPlusMatrix.Parse("[ε ε ε; 2 ε ε; ε -1 ε]");
        MaxPlusVector b = [MaxPlus.Epsilon, 5, MaxPlus.Top];

        var x = MaxPlusMatrix.SolveFixedPoint(a, b);
        Assert.Equal(MaxPlusVector.Create([MaxPlus.Epsilon, 5, MaxPlus.Top]), x);
        Assert.Equal(x, a * x + b);
    }

    [Fact]
    public void EdgeCases_EmptyOneByOneZeroIdentityDisconnectedAndValidation()
    {
        // 0x0 matrix
        var empty = MaxPlusMatrix.Zero(0, 0);
        Assert.Equal(empty, empty.Star());
        Assert.Equal(empty, empty.Plus());
        Assert.True(empty.TryStar(out var emptyStar));
        Assert.Equal(empty, emptyStar);
        Assert.True(empty.TryPlus(out var emptyPlus));
        Assert.Equal(empty, emptyPlus);
        Assert.Equal(new MaxPlusVector(0), MaxPlusMatrix.SolveFixedPoint(empty, new MaxPlusVector(0)));

        // 1x1 cases
        var eps1 = MaxPlusMatrix.Parse("[ε]");
        Assert.Equal(MaxPlusMatrix.Parse("[e]"), eps1.Star());
        Assert.Equal(MaxPlusMatrix.Parse("[ε]"), eps1.Plus());

        var zero1 = MaxPlusMatrix.Parse("[0]");
        Assert.Equal(MaxPlusMatrix.Parse("[e]"), zero1.Star());
        Assert.Equal(MaxPlusMatrix.Parse("[e]"), zero1.Plus());

        var neg1 = MaxPlusMatrix.Parse("[-4]");
        Assert.Equal(MaxPlusMatrix.Parse("[e]"), neg1.Star());
        Assert.Equal(MaxPlusMatrix.Parse("[-4]"), neg1.Plus());

        // All-epsilon and Identity
        var z4 = MaxPlusMatrix.Zero(4, 4);
        Assert.Equal(MaxPlusMatrix.Identity(4), z4.Star());
        Assert.Equal(z4, z4.Plus());

        var id4 = MaxPlusMatrix.Identity(4);
        Assert.Equal(id4, id4.Star());
        Assert.Equal(id4, id4.Plus());

        // Disconnected nodes: isolated node 2 with no incoming/outgoing arcs
        var disc = MaxPlusMatrix.Parse("[ε -3 ε; 1 ε ε; ε ε ε]");
        Assert.Equal(MaxPlusMatrix.Parse("[e -3 ε; 1 e ε; ε ε e]"), disc.Star());
        Assert.Equal(MaxPlusMatrix.Parse("[-2 -3 ε; 1 -2 ε; ε ε ε]"), disc.Plus());

        // Non-square matrix
        var rect = MaxPlusMatrix.Zero(2, 3);
        Assert.Throws<InvalidOperationException>(() => rect.Star());
        Assert.Throws<InvalidOperationException>(() => rect.Plus());
        Assert.False(rect.TryStar(out var rStar));
        Assert.Null(rStar);
        Assert.False(rect.TryPlus(out var rPlus));
        Assert.Null(rPlus);
        Assert.Throws<ArgumentException>(() => MaxPlusMatrix.SolveFixedPoint(rect, MaxPlusVector.Unit(2)));
        Assert.Throws<ArgumentException>(() => MaxPlusMatrix.TrySolveFixedPoint(rect, MaxPlusVector.Unit(2), out _));

        // Mismatched vector length & null checks
        Assert.Throws<ArgumentException>(() => MaxPlusMatrix.SolveFixedPoint(id4, MaxPlusVector.Unit(3)));
        Assert.Throws<ArgumentException>(() => MaxPlusMatrix.TrySolveFixedPoint(id4, MaxPlusVector.Unit(3), out _));
        Assert.Throws<ArgumentNullException>(() => MaxPlusMatrix.SolveFixedPoint(null!, MaxPlusVector.Unit(1)));
        Assert.Throws<ArgumentNullException>(() => MaxPlusMatrix.SolveFixedPoint(id4, null!));
        Assert.Throws<ArgumentNullException>(() => MaxPlusMatrix.TrySolveFixedPoint(null!, MaxPlusVector.Unit(1), out _));
        Assert.Throws<ArgumentNullException>(() => MaxPlusMatrix.TrySolveFixedPoint(id4, null!, out _));

        // Invalid tolerances
        foreach (var badTol in new[] { -1e-9, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => id4.Star(badTol));
            Assert.Throws<ArgumentOutOfRangeException>(() => id4.TryStar(out _, badTol));
            Assert.Throws<ArgumentOutOfRangeException>(() => id4.Plus(badTol));
            Assert.Throws<ArgumentOutOfRangeException>(() => id4.TryPlus(out _, badTol));
            Assert.Throws<ArgumentOutOfRangeException>(() => MaxPlusMatrix.SolveFixedPoint(id4, MaxPlusVector.Unit(4), badTol));
            Assert.Throws<ArgumentOutOfRangeException>(() => MaxPlusMatrix.TrySolveFixedPoint(id4, MaxPlusVector.Unit(4), out _, badTol));
        }
    }
}
