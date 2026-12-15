using Xunit;

namespace UltraDES.MaxPlus.Tests;

public class ResiduationTests
{
    private static MaxPlusMatrix RandomMatrix(Random rng, int rows, int cols, bool includeTop, bool realWeights = false)
    {
        var entries = new MaxPlus[rows, cols];
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                var p = rng.NextDouble();
                if (p < 0.25) entries[r, c] = MaxPlus.Epsilon;
                else if (includeTop && p < 0.35) entries[r, c] = MaxPlus.Top;
                else entries[r, c] = realWeights ? Math.Round(rng.NextDouble() * 20.0 - 10.0, 2) : rng.Next(-10, 15);
            }
        }

        return new MaxPlusMatrix(entries);
    }

    private static MaxPlusVector RandomVector(Random rng, int length, bool includeTop, bool realWeights = false)
    {
        var entries = new MaxPlus[length];
        for (var i = 0; i < length; i++)
        {
            var p = rng.NextDouble();
            if (p < 0.25) entries[i] = MaxPlus.Epsilon;
            else if (includeTop && p < 0.35) entries[i] = MaxPlus.Top;
            else entries[i] = realWeights ? Math.Round(rng.NextDouble() * 20.0 - 10.0, 2) : rng.Next(-10, 15);
        }

        return new MaxPlusVector(entries);
    }

    [Theory]
    [InlineData(false, false, 1001)]
    [InlineData(true, false, 2002)]
    [InlineData(false, true, 3003)]
    [InlineData(true, true, 4004)]
    public void ResiduationLaws_HoldOnSeededRandomMatricesAndVectors(bool includeTop, bool realWeights, int seed)
    {
        var rng = new Random(seed);
        var tol = realWeights ? 1e-9 : 0.0;

        for (var trial = 0; trial < 60; trial++)
        {
            var m = rng.Next(1, 7);
            var n = rng.Next(1, 7);
            var p = rng.Next(1, 7);

            var a = RandomMatrix(rng, m, n, includeTop, realWeights);
            var bLeft = RandomMatrix(rng, m, p, includeTop, realWeights);
            var xLeft = RandomMatrix(rng, n, p, includeTop, realWeights);

            // Left residuation A \ B: greatest X with A ⊗ X <= B
            var aLeftB = a.LeftDivide(bLeft);
            Assert.Equal((n, p), (aLeftB.Rows, aLeftB.Columns));

            // A ⊗ (A \ B) <= B
            Assert.True((a * aLeftB).LessThanOrEqual(bLeft, tol));
            // A \ (A ⊗ X) >= X
            var ax = a * xLeft;
            Assert.True(xLeft.LessThanOrEqual(a.LeftDivide(ax), tol));
            // Closure identities: A ⊗ (A \ (A ⊗ X)) == A ⊗ X and A \ (A ⊗ (A \ B)) == A \ B
            Assert.True((a * a.LeftDivide(ax)).ApproximatelyEquals(ax, tol));
            Assert.True(a.LeftDivide(a * aLeftB).ApproximatelyEquals(aLeftB, tol));

            // Right residuation B / A: greatest X with X ⊗ A <= B
            var bRight = RandomMatrix(rng, p, n, includeTop, realWeights);
            var xRight = RandomMatrix(rng, p, m, includeTop, realWeights);

            var bRightA = a.RightDivide(bRight);
            Assert.Equal((p, m), (bRightA.Rows, bRightA.Columns));

            // (B / A) ⊗ A <= B
            Assert.True((bRightA * a).LessThanOrEqual(bRight, tol));
            // (X ⊗ A) / A >= X
            var xa = xRight * a;
            Assert.True(xRight.LessThanOrEqual(a.RightDivide(xa), tol));
            // Closure identities
            Assert.True((a.RightDivide(xa) * a).ApproximatelyEquals(xa, tol));
            Assert.True(a.RightDivide(bRightA * a).ApproximatelyEquals(bRightA, tol));

            // Transpose duality: (B / A)^T == A^T \ B^T
            Assert.Equal(a.Transpose().LeftDivide(bRight.Transpose()), bRightA.Transpose());

            // Vector residuation A \ b
            var bv = RandomVector(rng, m, includeTop, realWeights);
            var xv = RandomVector(rng, n, includeTop, realWeights);

            var sub = a.GreatestSubsolution(bv);
            Assert.Equal(n, sub.Length);
            Assert.True((a * sub).LessThanOrEqual(bv, tol));
            Assert.True(xv.LessThanOrEqual(a.GreatestSubsolution(a * xv), tol));
            Assert.True((a * a.GreatestSubsolution(a * xv)).ApproximatelyEquals(a * xv, tol));

            // Columnwise agreement between LeftDivide and GreatestSubsolution
            for (var col = 0; col < p; col++)
            {
                Assert.Equal(a.GreatestSubsolution(bLeft.Column(col)), aLeftB.Column(col));
            }
        }
    }

    [Fact]
    public void LeftAndRightDivide_HandWorkedExamplesAndOperandRoleDistinction()
    {
        // A is 2x3, B_left is 2x2 => A \ B_left is 3x2
        var a = MaxPlusMatrix.Parse("[1 4 ε; 3 1 2]");
        var bLeft = MaxPlusMatrix.Parse("[6 2; 5 4]");

        // (A \ B)[i, j] = min_k (B[k, j] - A[k, i]):
        // i=0: col0 = min(6-1, 5-3) = 2; col1 = min(2-1, 4-3) = 1
        // i=1: col0 = min(6-4, 5-1) = 2; col1 = min(2-4, 4-1) = -2
        // i=2: col0 = min(6/ε, 5-2) = 3; col1 = min(2/ε, 4-2) = 2
        var leftRes = a.LeftDivide(bLeft);
        Assert.Equal(MaxPlusMatrix.Parse("[2 1; 2 -2; 3 2]"), leftRes);
        Assert.True((a * leftRes).LessThanOrEqual(bLeft));

        // B_right is 2x3 => A.RightDivide(B_right) = B_right / A is 2x2
        var bRight = MaxPlusMatrix.Parse("[7 6 5; 4 8 3]");
        // (B / A)[i, j] = min_k (B[i, k] - A[j, k]):
        // i=0, j=0: min(7-1, 6-4, 5/ε) = 2
        // i=0, j=1: min(7-3, 6-1, 5-2) = 3
        // i=1, j=0: min(4-1, 8-4, 3/ε) = 3
        // i=1, j=1: min(4-3, 8-1, 3-2) = 1
        var rightRes = a.RightDivide(bRight);
        Assert.Equal(MaxPlusMatrix.Parse("[2 3; 3 1]"), rightRes);
        Assert.True((rightRes * a).LessThanOrEqual(bRight));
        Assert.Equal(a.Transpose().LeftDivide(bRight.Transpose()), rightRes.Transpose());
    }

    [Fact]
    public void SpecialElements_EpsilonDivEpsilonIsTop_AllEpsilonColumnsAndRows()
    {
        // ε \ ε = ⊤ in 1x1
        var eps1 = MaxPlusMatrix.Parse("[ε]");
        Assert.Equal(MaxPlusMatrix.Parse("[⊤]"), eps1.LeftDivide(eps1));
        Assert.Equal(MaxPlusMatrix.Parse("[⊤]"), eps1.RightDivide(eps1));
        Assert.Equal(MaxPlusVector.Create([MaxPlus.Top]), eps1.GreatestSubsolution([MaxPlus.Epsilon]));

        // Matrix with an all-ε column (column 1): x[1] = ⊤, and A ⊗ x handles ε ⊗ ⊤ = ε cleanly
        var aWithEpsCol = MaxPlusMatrix.Parse("[2 ε 1; 4 ε 3]");
        MaxPlusVector b = [5, 7];

        var sub = aWithEpsCol.GreatestSubsolution(b);
        Assert.Equal(MaxPlusVector.Create([3, MaxPlus.Top, 4]), sub);
        Assert.Equal(b, aWithEpsCol * sub);

        Assert.True(aWithEpsCol.TrySolveExactly(b, out var sol));
        Assert.Equal(sub, sol);
        Assert.Equal(b, aWithEpsCol * sol);

        // All-ε row: solvable iff matching b entry is ε
        var aWithEpsRow = MaxPlusMatrix.Parse("[1 3; ε ε]");
        Assert.True(aWithEpsRow.TrySolveExactly([5, MaxPlus.Epsilon], out var solEpsRow));
        Assert.Equal(MaxPlusVector.Create([4, 2]), solEpsRow);
        Assert.Equal(MaxPlusVector.Create([5, MaxPlus.Epsilon]), aWithEpsRow * solEpsRow);

        Assert.False(aWithEpsRow.TrySolveExactly([5, 0], out var noSol));
        Assert.Null(noSol);

        // All-ε matrix
        var zero = MaxPlusMatrix.Zero(3, 2);
        var bMat = MaxPlusMatrix.Parse("[1 2; ε ⊤; -3 0]");
        Assert.Equal(MaxPlusMatrix.Parse("[⊤ ⊤; ⊤ ⊤]"), zero.LeftDivide(bMat));
        Assert.Equal(MaxPlusVector.Top(2), zero.GreatestSubsolution([1, MaxPlus.Epsilon, MaxPlus.Top]));

        // Top in A with finite b forces x_j = ε (since ⊤ ⊗ ε = ε <= b_i)
        var aWithTop = MaxPlusMatrix.Parse("[⊤ 2; ⊤ 5]");
        Assert.True(aWithTop.TrySolveExactly([4, 7], out var topSol));
        Assert.Equal(MaxPlusVector.Create([MaxPlus.Epsilon, 2]), topSol);
        Assert.Equal(MaxPlusVector.Create([4, 7]), aWithTop * topSol);

        // All-Top row with finite b has no solution (only ε gives <= finite, yielding ε != finite)
        var allTopRow = MaxPlusMatrix.Parse("[⊤ ⊤]");
        Assert.False(allTopRow.TrySolveExactly([3], out var noTopSol));
        Assert.Null(noTopSol);
        Assert.True(allTopRow.TrySolveExactly([MaxPlus.Epsilon], out var epsSol));
        Assert.Equal(MaxPlusVector.Epsilon(2), epsSol);
    }

    [Fact]
    public void ExactSolvability_ButkovicExamples_SolvableAndUnsolvable()
    {
        // Butkovič (2010), Section 1.6 & Corollary 3.1.2:
        // System A ⊗ x = b is solvable iff A ⊗ (A \ b) = b, in which case x̄ = A \ b is the greatest solution.
        var a = MaxPlusMatrix.Parse("[1 4; 3 1; 2 5]");

        // Solvable right-hand side b = [6, 5, 7] -> principal solution x̄ = [2, 2]
        MaxPlusVector bSolvable = [6, 5, 7];
        Assert.True(a.TrySolveExactly(bSolvable, out var xBar));
        Assert.Equal(MaxPlusVector.Create([2, 2]), xBar);
        Assert.Equal(bSolvable, a * xBar);

        // Increasing any coordinate of x̄ strictly violates A ⊗ x <= b
        Assert.False((a * xBar.With(0, xBar[0] * 0.1)).LessThanOrEqual(bSolvable));
        Assert.False((a * xBar.With(1, xBar[1] * 0.1)).LessThanOrEqual(bSolvable));

        // Unsolvable right-hand side b = [6, 5, 6] -> x̄ = [2, 1], A ⊗ x̄ = [5, 5, 6] != b
        MaxPlusVector bUnsolvable = [6, 5, 6];
        var subUnsolvable = a.GreatestSubsolution(bUnsolvable);
        Assert.Equal(MaxPlusVector.Create([2, 1]), subUnsolvable);
        Assert.Equal(MaxPlusVector.Create([5, 5, 6]), a * subUnsolvable);
        Assert.False(a.TrySolveExactly(bUnsolvable, out var none));
        Assert.Null(none);

        // Example with multiple exact solutions where x̄ is strictly greater than another solution:
        // A = [0 0; 2 0], b = [3; 4].
        // x1 = [2, 3] => A*x1 = [max(2,3), max(4,3)] = [3, 4] (principal/greatest solution).
        // x2 = [2, 3] is unique for x1, wait: for A = [0 0 0; 2 0 1], b = [3; 4]:
        // x̄ = [min(3,2), min(3,4), min(3,3)] = [2, 3, 3]; A*x̄ = [3, 4].
        // Also xOther = [2, 3, 0] satisfies A*xOther = [max(2,3,0), max(4,3,1)] = [3, 4] and xOther < x̄!
        var aMulti = MaxPlusMatrix.Parse("[0 0 0; 2 0 1]");
        MaxPlusVector bMulti = [3, 4];
        MaxPlusVector xOther = [2, 3, 0];
        Assert.Equal(bMulti, aMulti * xOther);

        Assert.True(aMulti.TrySolveExactly(bMulti, out var xGreatest));
        Assert.Equal(MaxPlusVector.Create([2, 3, 3]), xGreatest);
        Assert.Equal(bMulti, aMulti * xGreatest);
        Assert.True(xOther.LessThanOrEqual(xGreatest));
        Assert.NotEqual(xOther, xGreatest);
    }

    [Fact]
    public void ExactSolvability_SeededRandom_ConstructedImageAlwaysSolvableAndGreatest()
    {
        var rng = new Random(554433);
        for (var trial = 0; trial < 80; trial++)
        {
            var m = rng.Next(1, 8);
            var n = rng.Next(1, 8);
            var includeTop = trial % 2 == 0;
            var a = RandomMatrix(rng, m, n, includeTop);
            var xTrue = RandomVector(rng, n, includeTop);
            var b = a * xTrue;

            Assert.True(a.TrySolveExactly(b, out var xBar, tolerance: 0.0));
            Assert.Equal(b, a * xBar);
            Assert.True(xTrue.LessThanOrEqual(xBar));
        }
    }

    [Fact]
    public void EdgeCases_ZeroDimensionsAndArgumentValidation()
    {
        // 0x3 matrix: 0 constraints => residuation produces all ⊤
        var zeroRows = MaxPlusMatrix.Zero(0, 3);
        var zeroRowsB = MaxPlusMatrix.Zero(0, 2);
        Assert.Equal(MaxPlusMatrix.Parse("[⊤ ⊤; ⊤ ⊤; ⊤ ⊤]"), zeroRows.LeftDivide(zeroRowsB));
        Assert.Equal(MaxPlusVector.Top(3), zeroRows.GreatestSubsolution(new MaxPlusVector(0)));
        Assert.True(zeroRows.TrySolveExactly(new MaxPlusVector(0), out var topVec));
        Assert.Equal(MaxPlusVector.Top(3), topVec);

        // 3x0 matrix: RightDivide by 3x0 with 2x0 B has n=0 => all ⊤ (2x3)
        var zeroCols = MaxPlusMatrix.Zero(3, 0);
        var zeroColsB = MaxPlusMatrix.Zero(2, 0);
        Assert.Equal(MaxPlusMatrix.Parse("[⊤ ⊤ ⊤; ⊤ ⊤ ⊤]"), zeroCols.RightDivide(zeroColsB));
        Assert.Equal(new MaxPlusVector(0), zeroCols.GreatestSubsolution(MaxPlusVector.Unit(3)));
        Assert.True(zeroCols.TrySolveExactly(MaxPlusVector.Epsilon(3), out var emptySol));
        Assert.Equal(new MaxPlusVector(0), emptySol);
        Assert.False(zeroCols.TrySolveExactly(MaxPlusVector.Unit(3), out var emptyNoSol));
        Assert.Null(emptyNoSol);

        // 0x0 matrix
        var empty = MaxPlusMatrix.Zero(0, 0);
        Assert.Equal(empty, empty.LeftDivide(empty));
        Assert.Equal(empty, empty.RightDivide(empty));
        Assert.Equal(new MaxPlusVector(0), empty.GreatestSubsolution(new MaxPlusVector(0)));
        Assert.True(empty.TrySolveExactly(new MaxPlusVector(0), out var empty0));
        Assert.Equal(new MaxPlusVector(0), empty0);

        // Null & dimension & tolerance validation
        var a = MaxPlusMatrix.Parse("[1 2; 3 4; 5 6]"); // 3x2
        Assert.Throws<ArgumentNullException>(() => a.LeftDivide(null!));
        Assert.Throws<ArgumentNullException>(() => a.RightDivide(null!));
        Assert.Throws<ArgumentNullException>(() => a.GreatestSubsolution(null!));
        Assert.Throws<ArgumentNullException>(() => a.TrySolveExactly(null!, out _));

        Assert.Throws<ArgumentException>(() => a.LeftDivide(MaxPlusMatrix.Zero(2, 2)));
        Assert.Throws<ArgumentException>(() => a.RightDivide(MaxPlusMatrix.Zero(2, 3)));
        Assert.Throws<ArgumentException>(() => a.GreatestSubsolution(MaxPlusVector.Unit(2)));
        Assert.Throws<ArgumentException>(() => a.TrySolveExactly(MaxPlusVector.Unit(2), out _));

        foreach (var badTol in new[] { -1e-6, double.NaN, double.PositiveInfinity })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => a.TrySolveExactly(MaxPlusVector.Unit(3), out _, badTol));
        }
    }
}
