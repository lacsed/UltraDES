using System;
using System.Diagnostics.CodeAnalysis;

namespace UltraDES.MaxPlus;

public sealed partial class MaxPlusMatrix
{
    /// <summary>
    /// Computes the Kleene plus <c>A⁺ = ⊕_{k=1}^∞ A^⊗k</c> via the <c>O(n³)</c> max-plus Floyd–Warshall
    /// algorithm.
    /// </summary>
    /// <param name="tolerance">
    /// Finite non-negative tolerance used to detect strictly positive circuits (a diagonal entry
    /// exceeding <paramref name="tolerance"/> indicates a positive-weight circuit).
    /// </param>
    /// <param name="plus">
    /// Receives the row-major carrier array of <c>A⁺</c> on success, or <see langword="null"/> if the
    /// matrix is not square, contains a <see cref="MaxPlus.Top"/> entry, or has a positive-weight circuit.
    /// </param>
    /// <param name="failureReason">Receives a diagnostic message when the method returns <see langword="false"/>.</param>
    /// <returns><see langword="true"/> when <c>A⁺</c> exists as a finite-or-<c>ε</c> matrix; otherwise <see langword="false"/>.</returns>
    private bool TryComputeKleenePlusData(
        double tolerance,
        [NotNullWhen(true)] out double[]? plus,
        [NotNullWhen(false)] out string? failureReason)
    {
        if (!IsSquare)
        {
            plus = null;
            failureReason = $"Kleene closure requires a square matrix (got {Rows}x{Columns}).";
            return false;
        }

        var n = Rows;
        if (n == 0)
        {
            plus = Array.Empty<double>();
            failureReason = null;
            return true;
        }

        for (var idx = 0; idx < _data.Length; idx++)
        {
            if (double.IsPositiveInfinity(_data[idx]))
            {
                plus = null;
                failureReason = "Kleene closure is undefined when the matrix contains a Top (+∞) entry.";
                return false;
            }
        }

        var p = (double[])_data.Clone();

        for (var k = 0; k < n; k++)
        {
            var kRow = k * n;
            var pkk = p[kRow + k];
            if (double.IsPositiveInfinity(pkk) || pkk > tolerance)
            {
                plus = null;
                failureReason = $"Matrix precedence graph contains a positive-weight circuit through node {k} (weight {pkk}).";
                return false;
            }

            // Clamp tiny positive rounding residuals within tolerance to 0 so in-place relaxation
            // preserves the invariant P[k, k] <= 0 and cannot amplify floating-point noise.
            if (pkk > 0.0)
            {
                p[kRow + k] = 0.0;
            }

            for (var i = 0; i < n; i++)
            {
                var iRow = i * n;
                var pik = p[iRow + k];
                if (double.IsNegativeInfinity(pik)) continue;

                for (var j = 0; j < n; j++)
                {
                    var pkj = p[kRow + j];
                    if (double.IsNegativeInfinity(pkj)) continue;

                    var cand = pik + pkj;
                    if (cand == 0.0) cand = 0.0;
                    if (cand > p[iRow + j])
                    {
                        p[iRow + j] = cand;
                    }
                }
            }
        }

        for (var i = 0; i < n; i++)
        {
            var diagIdx = i * n + i;
            var pii = p[diagIdx];
            if (double.IsPositiveInfinity(pii) || pii > tolerance)
            {
                plus = null;
                failureReason = $"Matrix precedence graph contains a positive-weight circuit through node {i} (weight {pii}).";
                return false;
            }

            if (pii > 0.0)
            {
                p[diagIdx] = 0.0;
            }
        }

        plus = p;
        failureReason = null;
        return true;
    }

    /// <summary>
    /// Computes the Kleene star <c>A* = E ⊕ A ⊕ A^⊗2 ⊕ … = E ⊕ A⁺</c> of this square matrix using
    /// the <c>O(n³)</c> max-plus Floyd–Warshall algorithm.
    /// </summary>
    /// <param name="tolerance">
    /// A finite, non-negative tolerance for positive-circuit detection. A circuit whose total weight
    /// exceeds <paramref name="tolerance"/> is treated as strictly positive and causes an exception;
    /// tiny positive residuals in <c>(0, tolerance]</c> on the diagonal are clamped to <c>e = 0</c>.
    /// </param>
    /// <returns>
    /// The Kleene star matrix <c>A*</c>, satisfying <c>A* = E ⊕ A ⊗ A* = E ⊕ A* ⊗ A</c>.
    /// For a <c>0×0</c> matrix, returns the <c>0×0</c> matrix (consistent with <see cref="Identity(int)"/>).
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="tolerance"/> is negative, NaN, or infinite.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// This matrix is not square, contains a <see cref="MaxPlus.Top"/> (<c>+∞</c>) entry, or its
    /// precedence graph contains a circuit of strictly positive weight (exceeding <paramref name="tolerance"/>).
    /// </exception>
    /// <remarks>
    /// <para>
    /// Under the Baccelli convention (<c>A[i, j] ≠ ε</c> represents a directed arc <c>j → i</c> of
    /// weight <c>A[i, j]</c> in the precedence graph <c>G(A)</c>), the entry <c>A*[i, j]</c> equals the
    /// maximum weight over all walks of length <c>≥ 0</c> from node <c>j</c> to node <c>i</c> (with
    /// <c>A*[i, i] = e = 0</c> and <c>A*[i, j] = ε</c> when <c>i</c> is unreachable from <c>j</c>).
    /// </para>
    /// <para>
    /// When <c>G(A)</c> has no circuit of strictly positive weight, the series converges in at most
    /// <c>n − 1</c> powers: <c>A* = E ⊕ A ⊕ … ⊕ A^⊗(n−1)</c>.
    /// </para>
    /// <para>
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), <i>Synchronization and Linearity</i>, Wiley,
    /// Section 3.2 and Theorem 3.17; Heidergott, Olsder and van der Woude (2006), <i>Max Plus at Work</i>,
    /// Princeton University Press, Chapter 4; Butkovič (2010), <i>Max-linear Systems: Theory and
    /// Algorithms</i>, Springer, Section 1.6.
    /// </para>
    /// </remarks>
    public MaxPlusMatrix Star(double tolerance = MaxPlusTolerance.Default)
    {
        MaxPlusTolerance.Validate(tolerance);
        if (!TryComputeKleenePlusData(tolerance, out var data, out var failureReason))
        {
            throw new InvalidOperationException(failureReason);
        }

        var n = Rows;
        for (var i = 0; i < n; i++)
        {
            var diagIdx = i * n + i;
            if (data[diagIdx] < 0.0) data[diagIdx] = 0.0;
        }

        return new MaxPlusMatrix(n, n, data, takeOwnership: true);
    }

    /// <summary>
    /// Attempts to compute the Kleene star <c>A* = E ⊕ A⁺</c> of this matrix without throwing when
    /// the matrix is non-square, contains <see cref="MaxPlus.Top"/>, or has a positive-weight circuit.
    /// </summary>
    /// <param name="star">
    /// When this method returns <see langword="true"/>, receives the Kleene star matrix <c>A*</c>;
    /// otherwise <see langword="null"/>.
    /// </param>
    /// <param name="tolerance">
    /// A finite, non-negative tolerance for positive-circuit detection (default
    /// <see cref="MaxPlusTolerance.Default"/>).
    /// </param>
    /// <returns>
    /// <see langword="true"/> if this matrix is square, contains no <see cref="MaxPlus.Top"/> entries,
    /// and its precedence graph has no circuit of weight exceeding <paramref name="tolerance"/>;
    /// otherwise <see langword="false"/>.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="tolerance"/> is negative, NaN, or infinite.
    /// </exception>
    /// <remarks>
    /// Under the Baccelli convention (<c>A[i, j] ≠ ε</c> is arc <c>j → i</c>), <c>A*[i, j]</c> is the
    /// maximum weight of walks of length <c>≥ 0</c> from <c>j</c> to <c>i</c>.
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Theorem 3.17; Heidergott, Olsder and van der
    /// Woude (2006), Chapter 4; Butkovič (2010), Section 1.6.
    /// </remarks>
    public bool TryStar([NotNullWhen(true)] out MaxPlusMatrix? star, double tolerance = MaxPlusTolerance.Default)
    {
        MaxPlusTolerance.Validate(tolerance);
        if (!TryComputeKleenePlusData(tolerance, out var data, out _))
        {
            star = null;
            return false;
        }

        var n = Rows;
        for (var i = 0; i < n; i++)
        {
            var diagIdx = i * n + i;
            if (data[diagIdx] < 0.0) data[diagIdx] = 0.0;
        }

        star = new MaxPlusMatrix(n, n, data, takeOwnership: true);
        return true;
    }

    /// <summary>
    /// Computes the Kleene plus <c>A⁺ = A ⊕ A^⊗2 ⊕ … = A ⊗ A*</c> of this square matrix using the
    /// <c>O(n³)</c> max-plus Floyd–Warshall algorithm.
    /// </summary>
    /// <param name="tolerance">
    /// A finite, non-negative tolerance for positive-circuit detection. A circuit whose total weight
    /// exceeds <paramref name="tolerance"/> causes an <see cref="InvalidOperationException"/>.
    /// </param>
    /// <returns>
    /// The Kleene plus matrix <c>A⁺ = A ⊗ A* = A* ⊗ A</c>.
    /// For a <c>0×0</c> matrix, returns the <c>0×0</c> matrix.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="tolerance"/> is negative, NaN, or infinite.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// This matrix is not square, contains a <see cref="MaxPlus.Top"/> (<c>+∞</c>) entry, or its
    /// precedence graph contains a circuit of strictly positive weight (exceeding <paramref name="tolerance"/>).
    /// </exception>
    /// <remarks>
    /// <para>
    /// Under the Baccelli convention (<c>A[i, j] ≠ ε</c> represents a directed arc <c>j → i</c> of
    /// weight <c>A[i, j]</c> in <c>G(A)</c>), the entry <c>A⁺[i, j]</c> is the maximum weight over all
    /// nonempty walks (length <c>≥ 1</c>) from node <c>j</c> to node <c>i</c>, or <c>ε</c> if no
    /// nonempty walk exists. In particular, <c>A⁺[i, i]</c> is the maximum weight of a nonempty circuit
    /// passing through node <c>i</c> (or <c>ε</c> if node <c>i</c> lies on no circuit).
    /// </para>
    /// <para>
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), <i>Synchronization and Linearity</i>, Wiley,
    /// Section 3.2 and Theorem 3.17; Heidergott, Olsder and van der Woude (2006), <i>Max Plus at Work</i>,
    /// Princeton University Press, Chapter 4; Butkovič (2010), <i>Max-linear Systems: Theory and
    /// Algorithms</i>, Springer, Section 1.6.
    /// </para>
    /// </remarks>
    public MaxPlusMatrix Plus(double tolerance = MaxPlusTolerance.Default)
    {
        MaxPlusTolerance.Validate(tolerance);
        if (!TryComputeKleenePlusData(tolerance, out var data, out var failureReason))
        {
            throw new InvalidOperationException(failureReason);
        }

        return new MaxPlusMatrix(Rows, Columns, data, takeOwnership: true);
    }

    /// <summary>
    /// Attempts to compute the Kleene plus <c>A⁺ = A ⊗ A*</c> of this matrix without throwing when
    /// the matrix is non-square, contains <see cref="MaxPlus.Top"/>, or has a positive-weight circuit.
    /// </summary>
    /// <param name="plus">
    /// When this method returns <see langword="true"/>, receives the Kleene plus matrix <c>A⁺</c>;
    /// otherwise <see langword="null"/>.
    /// </param>
    /// <param name="tolerance">
    /// A finite, non-negative tolerance for positive-circuit detection (default
    /// <see cref="MaxPlusTolerance.Default"/>).
    /// </param>
    /// <returns>
    /// <see langword="true"/> if this matrix is square, contains no <see cref="MaxPlus.Top"/> entries,
    /// and its precedence graph has no circuit of weight exceeding <paramref name="tolerance"/>;
    /// otherwise <see langword="false"/>.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="tolerance"/> is negative, NaN, or infinite.
    /// </exception>
    /// <remarks>
    /// Under the Baccelli convention (<c>A[i, j] ≠ ε</c> is arc <c>j → i</c>), <c>A⁺[i, j]</c> is the
    /// maximum weight of nonempty walks (length <c>≥ 1</c>) from <c>j</c> to <c>i</c>.
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Theorem 3.17; Heidergott, Olsder and van der
    /// Woude (2006), Chapter 4; Butkovič (2010), Section 1.6.
    /// </remarks>
    public bool TryPlus([NotNullWhen(true)] out MaxPlusMatrix? plus, double tolerance = MaxPlusTolerance.Default)
    {
        MaxPlusTolerance.Validate(tolerance);
        if (!TryComputeKleenePlusData(tolerance, out var data, out _))
        {
            plus = null;
            return false;
        }

        plus = new MaxPlusMatrix(Rows, Columns, data, takeOwnership: true);
        return true;
    }

    /// <summary>
    /// Computes the least solution <c>x = A* ⊗ b</c> of the affine fixed-point equation
    /// <c>x = A ⊗ x ⊕ b</c> (equivalently, the least vector satisfying <c>x ≥ A ⊗ x ⊕ b</c>).
    /// </summary>
    /// <param name="a">A square <c>n × n</c> coefficient matrix <c>A</c>.</param>
    /// <param name="b">The constant vector <c>b</c> of length <c>n</c>.</param>
    /// <param name="tolerance">
    /// A finite, non-negative tolerance for positive-circuit detection in <c>A*</c> (default
    /// <see cref="MaxPlusTolerance.Default"/>).
    /// </param>
    /// <returns>The least fixed point <c>x = A* ⊗ b</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="a"/> or <paramref name="b"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="tolerance"/> is negative, NaN, or infinite.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="a"/> is not square, or <c>a.Rows != b.Length</c>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="a"/> contains a <see cref="MaxPlus.Top"/> (<c>+∞</c>) entry, or its precedence
    /// graph contains a circuit of strictly positive weight (exceeding <paramref name="tolerance"/>).
    /// </exception>
    /// <remarks>
    /// <para>
    /// By Theorem 3.17 of Baccelli et al. (1992), when the precedence graph <c>G(A)</c> (under the
    /// Baccelli convention, where <c>A[i, j] ≠ ε</c> is arc <c>j → i</c>) has no circuit of strictly
    /// positive weight, <c>x = A* ⊗ b</c> is the least solution to <c>x = A ⊗ x ⊕ b</c> (and to
    /// <c>A ⊗ x ⊕ b ≤ x</c>), i.e. <c>x ≤ y</c> for every <c>y</c> satisfying <c>A ⊗ y ⊕ b ≤ y</c>.
    /// When every circuit has strictly negative weight, <c>x = A* ⊗ b</c> is the unique finite solution
    /// for finite <c>b</c>.
    /// </para>
    /// <para>
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), <i>Synchronization and Linearity</i>, Wiley,
    /// Theorem 3.17; Heidergott, Olsder and van der Woude (2006), <i>Max Plus at Work</i>, Princeton
    /// University Press, Chapter 4; Butkovič (2010), <i>Max-linear Systems: Theory and Algorithms</i>,
    /// Springer, Section 1.6.
    /// </para>
    /// </remarks>
    public static MaxPlusVector SolveFixedPoint(
        MaxPlusMatrix a,
        MaxPlusVector b,
        double tolerance = MaxPlusTolerance.Default)
    {
        if (a is null) throw new ArgumentNullException(nameof(a));
        if (b is null) throw new ArgumentNullException(nameof(b));
        MaxPlusTolerance.Validate(tolerance);
        if (!a.IsSquare)
            throw new ArgumentException($"Coefficient matrix must be square (got {a.Rows}x{a.Columns}).", nameof(a));
        if (a.Rows != b.Length)
            throw new ArgumentException($"Matrix order ({a.Rows}) must match vector length ({b.Length}).", nameof(b));

        var star = a.Star(tolerance);
        return star * b;
    }

    /// <summary>
    /// Attempts to compute the least solution <c>x = A* ⊗ b</c> of the affine fixed-point equation
    /// <c>x = A ⊗ x ⊕ b</c>, returning <see langword="false"/> if <c>A*</c> does not exist due to a
    /// <see cref="MaxPlus.Top"/> entry or a positive-weight circuit in <c>G(A)</c>.
    /// </summary>
    /// <param name="a">A square <c>n × n</c> coefficient matrix <c>A</c>.</param>
    /// <param name="b">The constant vector <c>b</c> of length <c>n</c>.</param>
    /// <param name="solution">
    /// When this method returns <see langword="true"/>, receives the least solution <c>x = A* ⊗ b</c>;
    /// otherwise <see langword="null"/>.
    /// </param>
    /// <param name="tolerance">
    /// A finite, non-negative tolerance for positive-circuit detection in <c>A*</c> (default
    /// <see cref="MaxPlusTolerance.Default"/>).
    /// </param>
    /// <returns>
    /// <see langword="true"/> when <c>A*</c> exists and <paramref name="solution"/> was computed;
    /// <see langword="false"/> when <paramref name="a"/> contains <see cref="MaxPlus.Top"/> or a
    /// positive-weight circuit.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="a"/> or <paramref name="b"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="tolerance"/> is negative, NaN, or infinite.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="a"/> is not square, or <c>a.Rows != b.Length</c>.
    /// </exception>
    /// <remarks>
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Theorem 3.17; Heidergott, Olsder and van der
    /// Woude (2006), Chapter 4; Butkovič (2010), Section 1.6.
    /// </remarks>
    public static bool TrySolveFixedPoint(
        MaxPlusMatrix a,
        MaxPlusVector b,
        [NotNullWhen(true)] out MaxPlusVector? solution,
        double tolerance = MaxPlusTolerance.Default)
    {
        if (a is null) throw new ArgumentNullException(nameof(a));
        if (b is null) throw new ArgumentNullException(nameof(b));
        MaxPlusTolerance.Validate(tolerance);
        if (!a.IsSquare)
            throw new ArgumentException($"Coefficient matrix must be square (got {a.Rows}x{a.Columns}).", nameof(a));
        if (a.Rows != b.Length)
            throw new ArgumentException($"Matrix order ({a.Rows}) must match vector length ({b.Length}).", nameof(b));

        if (!a.TryStar(out var star, tolerance))
        {
            solution = null;
            return false;
        }

        solution = star * b;
        return true;
    }
}
