using System;
using System.Diagnostics.CodeAnalysis;

namespace UltraDES.MaxPlus;

public sealed partial class MaxPlusMatrix
{
    // All three reductions use MaxPlus.Residuate, which checks each rounded bound
    // before taking the minimum. Monotonicity then preserves every inequality.

    /// <summary>
    /// Computes the left residuation <c>A \ B</c>, where <c>A</c> is this <c>m × n</c> matrix and
    /// <c>B</c> is <paramref name="b"/> (<c>m × p</c>): the greatest <c>n × p</c> matrix <c>X</c>
    /// satisfying <c>A ⊗ X ≤ B</c>.
    /// </summary>
    /// <param name="b">
    /// The right-hand side matrix <c>B</c> of size <c>m × p</c> (must have the same number of rows as
    /// this matrix <c>A</c>).
    /// </param>
    /// <returns>
    /// The <c>n × p</c> residual matrix <c>X = A \ B</c> with entries
    /// <c>X[i, j] = min_{0 ≤ k &lt; m} (B[k, j] / A[k, i])</c>, where scalar residuation follows the
    /// complete-dioid rules (<c>ε / ε = ⊤</c>, <c>⊤ / ⊤ = ⊤</c>, <c>a / ε = ⊤</c>).
    /// When <c>m = 0</c>, every entry of the <c>n × p</c> result is <see cref="MaxPlus.Top"/> (<c>⊤</c>).
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="b"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// This matrix <c>A</c> and <paramref name="b"/> have different numbers of rows.
    /// </exception>
    /// <remarks>
    /// <para>
    /// <b>Operand roles:</b> the receiver is the left factor <c>A</c> (<c>m × n</c>) and the argument
    /// <paramref name="b"/> is the target upper bound <c>B</c> (<c>m × p</c>). Calling
    /// <c>A.LeftDivide(B)</c> solves the residuation of left multiplication <c>X ↦ A ⊗ X</c>, yielding
    /// <c>A \ B</c> (compare <see cref="RightDivide(MaxPlusMatrix)"/>, which computes <c>B / A</c>).
    /// </para>
    /// <para>
    /// Satisfies the fundamental Galois connection (residuation) identities over the completed dioid
    /// (with <c>ε ⊗ ⊤ = ⊤ ⊗ ε = ε</c>):
    /// <c>A ⊗ (A \ B) ≤ B</c>, <c>A \ (A ⊗ X) ≥ X</c>, <c>A ⊗ (A \ (A ⊗ X)) = A ⊗ X</c>, and
    /// <c>(B / A)ᵀ = Aᵀ \ Bᵀ</c>.
    /// </para>
    /// <para>
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), <i>Synchronization and Linearity</i>, Wiley,
    /// Sections 4.4–4.6; Heidergott, Olsder and van der Woude (2006), <i>Max Plus at Work</i>, Princeton
    /// University Press, Chapter 4; Butkovič (2010), <i>Max-linear Systems: Theory and Algorithms</i>,
    /// Springer, Section 1.6; Cuninghame-Green (1979), <i>Minimax Algebra</i>, Springer, Chapter 3.
    /// </para>
    /// </remarks>
    public MaxPlusMatrix LeftDivide(MaxPlusMatrix b)
    {
        if (b is null) throw new ArgumentNullException(nameof(b));
        if (Rows != b.Rows)
            throw new ArgumentException(
                $"Row counts must match for left division A \\ B ({Rows}x{Columns} and {b.Rows}x{b.Columns}).",
                nameof(b));

        var m = Rows;
        var n = Columns;
        var p = b.Columns;
        var total = checked(n * p);
        if (total == 0)
            return new MaxPlusMatrix(n, p, Array.Empty<double>(), takeOwnership: true);

        var result = new double[total];
        Array.Fill(result, double.PositiveInfinity);
        if (m == 0)
            return new MaxPlusMatrix(n, p, result, takeOwnership: true);

        var aData = _data;
        var bData = b._data;
        for (var k = 0; k < m; k++)
        {
            var aRow = k * n;
            var bRow = k * p;
            for (var i = 0; i < n; i++)
            {
                var aki = aData[aRow + i];
                if (double.IsNegativeInfinity(aki)) continue; // B[k, j] / ε = ⊤, cannot reduce min

                var rRow = i * p;
                for (var j = 0; j < p; j++)
                {
                    var q = MaxPlus.Residuate(bData[bRow + j], aki);
                    if (q < result[rRow + j]) result[rRow + j] = q;
                }
            }
        }

        return new MaxPlusMatrix(n, p, result, takeOwnership: true);
    }

    /// <summary>
    /// Computes the right residuation <c>B / A</c>, where <c>A</c> is this <c>m × n</c> matrix and
    /// <c>B</c> is <paramref name="b"/> (<c>p × n</c>): the greatest <c>p × m</c> matrix <c>X</c>
    /// satisfying <c>X ⊗ A ≤ B</c>.
    /// </summary>
    /// <param name="b">
    /// The right-hand side matrix <c>B</c> of size <c>p × n</c> (must have the same number of columns
    /// as this matrix <c>A</c>).
    /// </param>
    /// <returns>
    /// The <c>p × m</c> residual matrix <c>X = B / A</c> with entries
    /// <c>X[i, j] = min_{0 ≤ k &lt; n} (B[i, k] / A[j, k])</c>, where scalar residuation follows the
    /// complete-dioid rules (<c>ε / ε = ⊤</c>, <c>⊤ / ⊤ = ⊤</c>, <c>a / ε = ⊤</c>).
    /// When <c>n = 0</c>, every entry of the <c>p × m</c> result is <see cref="MaxPlus.Top"/> (<c>⊤</c>).
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="b"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// This matrix <c>A</c> and <paramref name="b"/> have different numbers of columns.
    /// </exception>
    /// <remarks>
    /// <para>
    /// <b>Operand roles:</b> the receiver is the right factor (divisor) <c>A</c> (<c>m × n</c>) and the
    /// argument <paramref name="b"/> is the target upper bound (dividend) <c>B</c> (<c>p × n</c>).
    /// Calling <c>A.RightDivide(B)</c> solves the residuation of right multiplication <c>X ↦ X ⊗ A</c>,
    /// yielding <c>B / A</c>, the greatest <c>X</c> such that <c>X ⊗ A ≤ B</c> (compare
    /// <see cref="LeftDivide(MaxPlusMatrix)"/>, which computes <c>A \ B</c>).
    /// </para>
    /// <para>
    /// Satisfies <c>(B / A) ⊗ A ≤ B</c>, <c>(X ⊗ A) / A ≥ X</c>, and the transpose duality
    /// <c>(B / A)ᵀ = Aᵀ \ Bᵀ</c> under the complete-dioid convention <c>ε ⊗ ⊤ = ⊤ ⊗ ε = ε</c>.
    /// </para>
    /// <para>
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), <i>Synchronization and Linearity</i>, Wiley,
    /// Sections 4.4–4.6; Heidergott, Olsder and van der Woude (2006), <i>Max Plus at Work</i>, Princeton
    /// University Press, Chapter 4; Butkovič (2010), <i>Max-linear Systems: Theory and Algorithms</i>,
    /// Springer, Section 1.6; Cuninghame-Green (1979), <i>Minimax Algebra</i>, Springer, Chapter 3.
    /// </para>
    /// </remarks>
    public MaxPlusMatrix RightDivide(MaxPlusMatrix b)
    {
        if (b is null) throw new ArgumentNullException(nameof(b));
        if (Columns != b.Columns)
            throw new ArgumentException(
                $"Column counts must match for right division B / A ({b.Rows}x{b.Columns} and {Rows}x{Columns}).",
                nameof(b));

        var m = Rows;
        var n = Columns;
        var p = b.Rows;
        var total = checked(p * m);
        if (total == 0)
            return new MaxPlusMatrix(p, m, Array.Empty<double>(), takeOwnership: true);

        var result = new double[total];
        if (n == 0)
        {
            Array.Fill(result, double.PositiveInfinity);
            return new MaxPlusMatrix(p, m, result, takeOwnership: true);
        }

        var aData = _data;
        var bData = b._data;
        for (var i = 0; i < p; i++)
        {
            var bRow = i * n;
            var rRow = i * m;
            for (var j = 0; j < m; j++)
            {
                var aRow = j * n;
                var acc = double.PositiveInfinity;
                for (var k = 0; k < n; k++)
                {
                    var ajk = aData[aRow + k];
                    if (double.IsNegativeInfinity(ajk)) continue; // B[i, k] / ε = ⊤, cannot reduce min

                    var q = MaxPlus.Residuate(bData[bRow + k], ajk);
                    if (q < acc)
                    {
                        acc = q;
                        if (double.IsNegativeInfinity(acc)) break;
                    }
                }

                result[rRow + j] = acc;
            }
        }

        return new MaxPlusMatrix(p, m, result, takeOwnership: true);
    }

    /// <summary>
    /// Computes the greatest subsolution (principal solution) <c>x = A \ b</c> of the max-linear
    /// inequality <c>A ⊗ x ≤ b</c>, where <c>A</c> is this <c>m × n</c> matrix and <c>b</c> has length <c>m</c>.
    /// </summary>
    /// <param name="b">The right-hand side vector <c>b</c> of length <see cref="Rows"/>.</param>
    /// <returns>
    /// The vector <c>x = A \ b</c> of length <see cref="Columns"/> with entries
    /// <c>x[j] = min_{0 ≤ i &lt; m} (b[i] / A[i, j])</c>.
    /// When <c>m = 0</c>, returns <see cref="MaxPlusVector.Top(int)"/> of length <see cref="Columns"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="b"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="b"/> does not have length <see cref="Rows"/>.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Satisfies <c>A ⊗ (A \ b) ≤ b</c> and <c>A \ (A ⊗ x) ≥ x</c> for every vector <c>x</c> of length
    /// <c>n</c>. If column <c>j</c> of <c>A</c> is identically <c>ε</c>, then <c>x[j] = ⊤</c> because
    /// <c>ε ⊗ ⊤ = ε</c> imposes no upper bound on <c>x[j]</c>.
    /// </para>
    /// <para>
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), <i>Synchronization and Linearity</i>, Wiley,
    /// Sections 4.4–4.6; Heidergott, Olsder and van der Woude (2006), <i>Max Plus at Work</i>, Princeton
    /// University Press, Chapter 4; Butkovič (2010), <i>Max-linear Systems: Theory and Algorithms</i>,
    /// Springer, Section 1.6; Cuninghame-Green (1979), <i>Minimax Algebra</i>, Springer, Chapter 3.
    /// </para>
    /// </remarks>
    public MaxPlusVector GreatestSubsolution(MaxPlusVector b)
    {
        if (b is null) throw new ArgumentNullException(nameof(b));
        if (Rows != b.Length)
            throw new ArgumentException($"Matrix rows ({Rows}) must match vector length ({b.Length}).", nameof(b));

        var m = Rows;
        var n = Columns;
        if (n == 0)
            return new MaxPlusVector(Array.Empty<double>(), takeOwnership: true);
        if (m == 0)
            return MaxPlusVector.Top(n);

        var result = new double[n];
        Array.Fill(result, double.PositiveInfinity);

        var aData = _data;
        var bData = b._data;
        for (var i = 0; i < m; i++)
        {
            var bi = bData[i];
            if (double.IsPositiveInfinity(bi)) continue; // ⊤ / anything = ⊤, cannot reduce min

            var rowOffset = i * n;
            for (var j = 0; j < n; j++)
            {
                var aij = aData[rowOffset + j];
                if (double.IsNegativeInfinity(aij)) continue; // bi / ε = ⊤, cannot reduce min

                var q = MaxPlus.Residuate(bi, aij);
                if (q < result[j]) result[j] = q;
            }
        }

        return new MaxPlusVector(result, takeOwnership: true);
    }

    /// <summary>
    /// Determines whether the max-linear system <c>A ⊗ x = b</c> admits a solution over the completed
    /// max-plus semiring, and if so returns its greatest solution <c>x = A \ b</c>.
    /// </summary>
    /// <param name="b">The right-hand side vector <c>b</c> of length <see cref="Rows"/>.</param>
    /// <param name="x">
    /// When this method returns <see langword="true"/>, receives the greatest (principal) solution
    /// <c>A \ b</c>; otherwise <see langword="null"/>.
    /// </param>
    /// <param name="tolerance">
    /// A finite, non-negative tolerance used by
    /// <see cref="MaxPlusVector.ApproximatelyEquals(MaxPlusVector?, double)"/> to test
    /// <c>A ⊗ (A \ b) = b</c> (default <see cref="MaxPlusTolerance.Default"/>).
    /// </param>
    /// <returns>
    /// <see langword="true"/> if <c>A ⊗ (A \ b)</c> equals <paramref name="b"/> within
    /// <paramref name="tolerance"/>; otherwise <see langword="false"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="b"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="tolerance"/> is negative, NaN, or infinite.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="b"/> does not have length <see cref="Rows"/>.
    /// </exception>
    /// <remarks>
    /// <para>
    /// By Corollary 3.1.2 of Butkovič (2010) (see also Cuninghame-Green 1979 and Baccelli et al. 1992,
    /// Section 4.4), the system <c>A ⊗ x = b</c> is solvable if and only if the principal subsolution
    /// <c>x̄ = A \ b</c> satisfies <c>A ⊗ x̄ = b</c>, and whenever a solution exists <c>x̄</c> is the
    /// unique greatest solution.
    /// </para>
    /// <para>
    /// Note that if a column <c>j</c> of <c>A</c> is identically <c>ε</c>, then <c>x̄[j] = ⊤</c> and
    /// <c>A ⊗ x̄</c> evaluates <c>ε ⊗ ⊤ = ε</c> cleanly so <c>x̄[j]</c> does not affect any product row.
    /// </para>
    /// <para>
    /// See Butkovič (2010), <i>Max-linear Systems: Theory and Algorithms</i>, Springer, Section 1.6 and
    /// Corollary 3.1.2; Baccelli, Cohen, Olsder and Quadrat (1992), <i>Synchronization and Linearity</i>,
    /// Wiley, Sections 4.4–4.6; Cuninghame-Green (1979), <i>Minimax Algebra</i>, Springer, Chapter 3.
    /// </para>
    /// </remarks>
    public bool TrySolveExactly(
        MaxPlusVector b,
        [NotNullWhen(true)] out MaxPlusVector? x,
        double tolerance = MaxPlusTolerance.Default)
    {
        if (b is null) throw new ArgumentNullException(nameof(b));
        MaxPlusTolerance.Validate(tolerance);
        if (Rows != b.Length)
            throw new ArgumentException($"Matrix rows ({Rows}) must match vector length ({b.Length}).", nameof(b));

        var candidate = GreatestSubsolution(b);
        var product = this * candidate;
        if (product.ApproximatelyEquals(b, tolerance))
        {
            x = candidate;
            return true;
        }

        x = null;
        return false;
    }
}
