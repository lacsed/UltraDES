using System;
using System.Diagnostics.CodeAnalysis;

namespace UltraDES.MaxPlus.Solvers;

/// <summary>Controls the descending residuation iteration for two-sided max-plus systems.</summary>
/// <remarks>See Cuninghame-Green and Butkovič (2003), <i>Theoretical Computer Science</i> 293(1):3–12.</remarks>
public sealed record TwoSidedSolverOptions
{
    /// <summary>Creates iteration and residual comparison settings.</summary>
    /// <param name="MaxIterations">Positive maximum number of projection steps.</param>
    /// <param name="Tolerance">Finite, non-negative comparison tolerance; zero requests exact comparisons.</param>
    /// <remarks>Settings are validated when solving. See Butkovič (2010), Chapter 7.</remarks>
    public TwoSidedSolverOptions(int MaxIterations = 100_000, double Tolerance = MaxPlusTolerance.Default)
    {
        this.MaxIterations = MaxIterations;
        this.Tolerance = Tolerance;
    }

    /// <summary>Gets the maximum number of projection steps.</summary>
    /// <value>A positive integer, by default 100,000.</value>
    /// <remarks>Iteration counts can depend on coefficient magnitudes (Cuninghame-Green and Butkovič 2003).</remarks>
    public int MaxIterations { get; init; }

    /// <summary>Gets the tolerance used to verify the original rows.</summary>
    /// <value>A finite, non-negative number, by default <see cref="MaxPlusTolerance.Default"/>.</value>
    /// <remarks>Uses <see cref="MaxPlusTolerance"/> for the fixed-point test of Butkovič (2010), Chapter 7.</remarks>
    public double Tolerance { get; init; }
}

/// <summary>The outcome of a search for a finite solution of a two-sided max-plus system.</summary>
/// <remarks>
/// A solution, a proof of infeasibility and an exhausted iteration budget are distinct outcomes.
/// See Butkovič and Zimmermann (2006), <i>Discrete Applied Mathematics</i> 154(3):437–446.
/// </remarks>
public sealed class TwoSidedSolutionResult
{
    internal TwoSidedSolutionResult(MaxPlusVector? solution, int iterations,
        string? infeasibilityReason = null, int? conflictingRow = null)
    {
        Solution = solution;
        Iterations = iterations;
        InfeasibilityReason = infeasibilityReason;
        ConflictingRow = conflictingRow;
    }

    /// <summary>Gets whether a finite solution passed the residual check.</summary>
    /// <value>True if and only if <see cref="Solution"/> is non-null.</value>
    /// <remarks>Only finite witnesses count, as in Butkovič (2010), Chapter 7.</remarks>
    public bool IsFeasible => Solution is not null;

    /// <summary>Gets the verified finite solution, if found.</summary>
    /// <value>The original unknowns, or null if no solution was found.</value>
    /// <remarks>
    /// Nonempty homogeneous solutions have maximum zero. Inhomogeneous solutions have the extra
    /// coordinate shifted to zero and removed (Butkovič 2010, Chapter 7).
    /// </remarks>
    public MaxPlusVector? Solution { get; }

    /// <summary>Gets the number of projection steps performed.</summary>
    /// <value>Zero if the initial vector or a structural conflict settled the system.</value>
    /// <remarks>One step uses simultaneous residual bounds (Cuninghame-Green and Butkovič 2003).</remarks>
    public int Iterations { get; }

    /// <summary>Gets the reason a finite solution cannot exist.</summary>
    /// <value>A diagnostic for a certified conflict, otherwise null.</value>
    /// <remarks>See the finite feasibility problem in Butkovič and Zimmermann (2006).</remarks>
    public string? InfeasibilityReason { get; }

    /// <summary>Gets the row witnessing an incompatible pair of supports.</summary>
    /// <value>The zero-based row index, or null if there is no single-row certificate.</value>
    /// <remarks>An all-ε row cannot dominate a finite term (Butkovič 2010, Chapter 7).</remarks>
    public int? ConflictingRow { get; }

    /// <summary>Gets whether the iteration budget ran out without deciding feasibility.</summary>
    /// <value>True if neither a witness nor an infeasibility certificate was obtained.</value>
    /// <remarks>Slow descent alone is not a certificate (Cuninghame-Green and Butkovič 2003).</remarks>
    public bool IterationLimitReached => Solution is null && InfeasibilityReason is null;
}

/// <summary>Finds finite solutions of homogeneous and inhomogeneous two-sided max-plus systems.</summary>
/// <remarks>
/// <para>
/// With ε = −∞, coefficients belong to ℝ ∪ {ε}. From the all-zero vector, apply
/// <c>F(x) = min(x, A \ (B ⊗ x))</c>, also taking the minimum with <c>B \ (A ⊗ x)</c>
/// for equality. By residuation, the original rows hold exactly when <c>F(x) = x</c>.
/// Testing those rows avoids mistaking a fixed point modulo translation for a solution.
/// Each dense step costs O(mn) time and O(m + n) temporary space.
/// </para>
/// <para>
/// See Cuninghame-Green and Butkovič (2003), <i>Theoretical Computer Science</i> 293(1):3–12;
/// Butkovič and Zimmermann (2006), <i>Discrete Applied Mathematics</i> 154(3):437–446;
/// Butkovič (2010), <i>Max-linear Systems: Theory and Algorithms</i>, Chapter 7; and
/// Gaubert and Sergeev (2013), “The level set method for the two-sided max-plus eigenproblem”.
/// </para>
/// </remarks>
public static class TwoSidedTropicalSolver
{
    /// <summary>Tries to find a finite solution of <c>A ⊗ x = B ⊗ x</c>.</summary>
    /// <param name="a">The left coefficient matrix.</param>
    /// <param name="b">The right coefficient matrix of the same size.</param>
    /// <param name="solution">The normalized witness on success, otherwise null.</param>
    /// <param name="options">Optional iteration budget and comparison tolerance.</param>
    /// <returns>True if a finite witness was verified, false on infeasibility or budget exhaustion.</returns>
    /// <exception cref="ArgumentNullException">A matrix is null.</exception>
    /// <exception cref="ArgumentException">Dimensions differ or a coefficient is +∞.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The budget or tolerance is invalid.</exception>
    /// <exception cref="ArithmeticException">A finite row or projection bound overflowed.</exception>
    /// <remarks>
    /// Use <see cref="SolveTwoSidedEquality"/> for diagnostics. See Cuninghame-Green and Butkovič (2003).
    /// </remarks>
    public static bool TrySolveTwoSidedEquality(this MaxPlusMatrix a, MaxPlusMatrix b,
        [NotNullWhen(true)] out MaxPlusVector? solution, TwoSidedSolverOptions? options = null)
    {
        solution = a.SolveTwoSidedEquality(b, options).Solution;
        return solution is not null;
    }

    /// <summary>Solves <c>A ⊗ x = B ⊗ x</c> for a finite vector.</summary>
    /// <param name="a">The left m-by-n coefficient matrix.</param>
    /// <param name="b">The right m-by-n coefficient matrix.</param>
    /// <param name="options">Optional iteration budget and comparison tolerance.</param>
    /// <returns>The normalized solution or diagnostics explaining why none was returned.</returns>
    /// <exception cref="ArgumentNullException">A matrix is null.</exception>
    /// <exception cref="ArgumentException">Dimensions differ or a coefficient is +∞.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The budget or tolerance is invalid.</exception>
    /// <exception cref="ArithmeticException">A finite row or projection bound overflowed.</exception>
    /// <remarks>Both directions use the same iterate. See Cuninghame-Green and Butkovič (2003).</remarks>
    public static TwoSidedSolutionResult SolveTwoSidedEquality(this MaxPlusMatrix a, MaxPlusMatrix b,
        TwoSidedSolverOptions? options = null)
        => Solve(a, b, options, equality: true);

    /// <summary>Solves <c>A ⊗ x ≤ B ⊗ x</c> for a finite vector.</summary>
    /// <param name="a">The left m-by-n coefficient matrix.</param>
    /// <param name="b">The right m-by-n coefficient matrix.</param>
    /// <param name="options">Optional iteration budget and comparison tolerance.</param>
    /// <returns>The normalized solution or diagnostics explaining why none was returned.</returns>
    /// <exception cref="ArgumentNullException">A matrix is null.</exception>
    /// <exception cref="ArgumentException">Dimensions differ or a coefficient is +∞.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The budget or tolerance is invalid.</exception>
    /// <exception cref="ArithmeticException">A finite row or projection bound overflowed.</exception>
    /// <remarks>Only the forward residual bounds the iterate. See Butkovič and Zimmermann (2006).</remarks>
    public static TwoSidedSolutionResult SolveTwoSidedInequality(this MaxPlusMatrix a, MaxPlusMatrix b,
        TwoSidedSolverOptions? options = null)
        => Solve(a, b, options, equality: false);

    /// <summary>Solves <c>A ⊗ x ⊕ c = B ⊗ x ⊕ d</c> for a finite vector.</summary>
    /// <param name="a">The left m-by-n coefficient matrix.</param>
    /// <param name="b">The right m-by-n coefficient matrix.</param>
    /// <param name="c">The m left constants.</param>
    /// <param name="d">The m right constants.</param>
    /// <param name="options">Optional iteration budget and comparison tolerance.</param>
    /// <returns>The solution in the original n coordinates, or failure diagnostics.</returns>
    /// <exception cref="ArgumentNullException">A matrix or vector is null.</exception>
    /// <exception cref="ArgumentException">Dimensions are incompatible or a coefficient is +∞.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The budget or tolerance is invalid.</exception>
    /// <exception cref="ArithmeticException">A finite row or projection bound overflowed.</exception>
    /// <remarks>Appends c and d as columns and fixes the last coordinate to zero (Butkovič 2010, Chapter 7).</remarks>
    public static TwoSidedSolutionResult SolveInhomogeneousEquality(this MaxPlusMatrix a, MaxPlusMatrix b,
        MaxPlusVector c, MaxPlusVector d, TwoSidedSolverOptions? options = null)
        => Solve(a, b, options, equality: true, c: c ?? throw new ArgumentNullException(nameof(c)),
            d: d ?? throw new ArgumentNullException(nameof(d)));

    /// <summary>Solves <c>A ⊗ x ⊕ c ≤ B ⊗ x ⊕ d</c> for a finite vector.</summary>
    /// <param name="a">The left m-by-n coefficient matrix.</param>
    /// <param name="b">The right m-by-n coefficient matrix.</param>
    /// <param name="c">The m left constants.</param>
    /// <param name="d">The m right constants.</param>
    /// <param name="options">Optional iteration budget and comparison tolerance.</param>
    /// <returns>The solution in the original n coordinates, or failure diagnostics.</returns>
    /// <exception cref="ArgumentNullException">A matrix or vector is null.</exception>
    /// <exception cref="ArgumentException">Dimensions are incompatible or a coefficient is +∞.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The budget or tolerance is invalid.</exception>
    /// <exception cref="ArithmeticException">A finite row or projection bound overflowed.</exception>
    /// <remarks>Homogenization preserves the order under translation (Butkovič and Zimmermann 2006).</remarks>
    public static TwoSidedSolutionResult SolveInhomogeneousInequality(this MaxPlusMatrix a, MaxPlusMatrix b,
        MaxPlusVector c, MaxPlusVector d, TwoSidedSolverOptions? options = null)
        => Solve(a, b, options, equality: false, c: c ?? throw new ArgumentNullException(nameof(c)),
            d: d ?? throw new ArgumentNullException(nameof(d)));

    private static TwoSidedSolutionResult Solve(MaxPlusMatrix a, MaxPlusMatrix b,
        TwoSidedSolverOptions? options, bool equality, MaxPlusVector? c = null, MaxPlusVector? d = null)
    {
        if (a is null) throw new ArgumentNullException(nameof(a));
        if (b is null) throw new ArgumentNullException(nameof(b));
        if (a.Rows != b.Rows || a.Columns != b.Columns)
            throw new ArgumentException("The two coefficient matrices must have the same dimensions.", nameof(b));

        options ??= new TwoSidedSolverOptions();
        if (options.MaxIterations < 1)
            throw new ArgumentOutOfRangeException(nameof(options), "MaxIterations must be at least one.");
        MaxPlusTolerance.Validate(options.Tolerance, nameof(options));
        ValidateCoefficients(a.DataSpan, nameof(a));
        ValidateCoefficients(b.DataSpan, nameof(b));

        var left = c is null ? a : AppendColumn(a, c, nameof(c));
        var right = d is null ? b : AppendColumn(b, d, nameof(d));
        var n = left.Columns;
        var maxSpread = 0.0;
        for (var i = 0; i < left.Rows; i++)
        {
            var (aMin, aMax) = RowRange(left.DataSpan.Slice(i * n, n));
            var (bMin, bMax) = RowRange(right.DataSpan.Slice(i * n, n));
            var emptyLeft = double.IsNegativeInfinity(aMax);
            var emptyRight = double.IsNegativeInfinity(bMax);
            if ((!emptyLeft && emptyRight) || (equality && emptyLeft && !emptyRight))
                return new TwoSidedSolutionResult(null, 0,
                    $"Row {i} has an all-ε {(emptyRight ? "right" : "left")} side opposite a finite term.", i);
            if (!emptyLeft && !emptyRight)
                maxSpread = Math.Max(maxSpread, Math.Max(aMax, bMax) - Math.Min(aMin, bMin));
        }

        // At a feasible point, fix one maximizing right term per inequality. The resulting
        // difference constraints have a bounded witness: a simple path uses at most n-1
        // coefficient differences. Descent from zero dominates that normalized witness.
        var spanBound = 2.0 * n * maxSpread + 1.0;
        var x = MaxPlusVector.Unit(n);
        for (var iteration = 0; ; iteration++)
        {
            var ax = left * x;
            var bx = right * x;

            // Check the actual rows, including after the last permitted update. Relative
            // tolerance is not translation invariant, so restore the affine origin first.
            var candidate = x;
            var lhs = ax;
            var rhs = bx;
            if (c is not null && x._data[n - 1] != 0.0)
            {
                candidate = new MaxPlus(-x._data[n - 1]) * x;
                lhs = left * candidate;
                rhs = right * candidate;
            }
            if (equality ? lhs.ApproximatelyEquals(rhs, options.Tolerance) : lhs.LessThanOrEqual(rhs, options.Tolerance))
            {
                CheckProduct(left, lhs);
                CheckProduct(right, rhs);
                var solution = c is null ? candidate : MaxPlusVector.FromValues(candidate.DataSpan.Slice(0, n - 1));
                return new TwoSidedSolutionResult(solution, iteration);
            }
            if (iteration == options.MaxIterations)
                return new TwoSidedSolutionResult(null, iteration);

            var forward = left.GreatestSubsolution(bx);
            var reverse = equality ? right.GreatestSubsolution(ax) : null;
            var next = new double[n];
            var min = double.PositiveInfinity;
            var max = double.NegativeInfinity;
            for (var j = 0; j < n; j++)
            {
                var value = Math.Min(x._data[j], forward._data[j]);
                if (reverse is not null) value = Math.Min(value, reverse._data[j]);
                next[j] = value;
                min = Math.Min(min, value);
                max = Math.Max(max, value);
            }

            if (double.IsNegativeInfinity(min))
                throw new ArithmeticException("A finite residual bound overflowed during projection.");
            if (max - min > spanBound)
                return new TwoSidedSolutionResult(null, iteration + 1,
                    $"The iterate span {max - min} exceeds the finite-solution bound {spanBound}.");

            // By monotonicity, every normalized solution lies below every iterate from
            // zero. Strict descent in all coordinates contradicts its zero maximum, even
            // when the span stays zero (e.g. 1 ⊗ x ≤ x with a single unknown).
            if (max < -options.Tolerance)
                return new TwoSidedSolutionResult(null, iteration + 1,
                    "Every coordinate fell strictly below zero; no normalized finite solution exists.");

            for (var j = 0; j < n; j++) next[j] -= max;
            x = new MaxPlusVector(next, takeOwnership: true);
        }
    }

    // Equal infinities compare equal, but only a structurally empty row may produce ε.
    private static void CheckProduct(MaxPlusMatrix matrix, MaxPlusVector product)
    {
        for (var i = 0; i < product.Length; i++)
        {
            if (!double.IsInfinity(product._data[i])) continue;
            var row = matrix.DataSpan.Slice(i * matrix.Columns, matrix.Columns);
            if (!double.IsNegativeInfinity(RowRange(row).Max))
                throw new ArithmeticException($"Row {i} overflowed while verifying the solution.");
        }
    }

    private static void ValidateCoefficients(ReadOnlySpan<double> data, string paramName)
    {
        if (data.IndexOf(double.PositiveInfinity) >= 0)
            throw new ArgumentException("Coefficients must be finite or ε (−∞).", paramName);
    }

    private static MaxPlusMatrix AppendColumn(MaxPlusMatrix matrix, MaxPlusVector column, string paramName)
    {
        if (column.Length != matrix.Rows)
            throw new ArgumentException("The constant vector must contain one entry per row.", paramName);
        ValidateCoefficients(column.DataSpan, paramName);
        var width = checked(matrix.Columns + 1);
        var data = new double[checked(matrix.Rows * width)];
        for (var i = 0; i < matrix.Rows; i++)
        {
            Array.Copy(matrix._data, i * matrix.Columns, data, i * width, matrix.Columns);
            data[i * width + matrix.Columns] = column._data[i];
        }
        return new MaxPlusMatrix(matrix.Rows, width, data, takeOwnership: true);
    }

    private static (double Min, double Max) RowRange(ReadOnlySpan<double> row)
    {
        var min = double.PositiveInfinity;
        var max = double.NegativeInfinity;
        foreach (var value in row)
        {
            if (double.IsNegativeInfinity(value)) continue;
            min = Math.Min(min, value);
            max = Math.Max(max, value);
        }
        return (min, max);
    }
}
