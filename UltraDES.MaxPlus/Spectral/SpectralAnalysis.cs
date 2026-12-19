using System;
using System.Collections.Generic;

namespace UltraDES.MaxPlus;

/// <summary>
/// Represents the critical graph <c>G^c(A)</c> of a square max-plus matrix <c>A</c>: the subgraph of
/// <c>G(A)</c> formed by all vertices and arcs belonging to at least one circuit of maximum average
/// weight <c>λ(A)</c>.
/// </summary>
/// <param name="Nodes">The critical vertex indices, sorted in ascending order.</param>
/// <param name="Arcs">
/// The critical directed arcs <c>(From, To)</c>. Under Baccelli's convention, an arc <c>j → i</c>
/// corresponds to entry <c>A[i, j]</c> belonging to a critical circuit.
/// </param>
/// <param name="Components">
/// The strongly connected components (critical classes) of <c>G^c(A)</c>, each sorted in ascending
/// vertex order and ordered by their smallest vertex index.
/// </param>
/// <remarks>
/// <para>
/// Under Baccelli's convention (<c>A[i, j] ≠ ε</c> is arc <c>j → i</c>), each critical component
/// contributes one independent fundamental eigenvector of <c>A</c> (Baccelli et al. 1992,
/// Theorem 3.101), and the cyclicity of <c>A</c> is the least common multiple of the cyclicities of
/// all critical components (Baccelli et al. 1992, Theorem 3.23).
/// </para>
/// <para>
/// See Baccelli, Cohen, Olsder and Quadrat (1992), <i>Synchronization and Linearity</i>, Wiley,
/// Section 3.7; Heidergott, Olsder and van der Woude (2006), <i>Max Plus at Work</i>, Princeton
/// University Press, Chapters 2–3; Butkovič (2010), <i>Max-linear Systems: Theory and Algorithms</i>,
/// Springer, Chapter 4.
/// </para>
/// </remarks>
public sealed record CriticalGraph(
    IReadOnlyList<int> Nodes,
    IReadOnlyList<(int From, int To)> Arcs,
    IReadOnlyList<IReadOnlyList<int>> Components);

/// <summary>
/// Result of transient (periodic regime) analysis for an irreducible max-plus matrix <c>A</c>.
/// </summary>
/// <param name="K0">
/// The coupling (transient) time <c>K_0 ≥ 0</c>: the smallest non-negative integer such that
/// <c>A^(k + c) = λ^c ⊗ A^k</c> (for matrix powers) or <c>x(k + c) = λ^c ⊗ x(k)</c> (for a state
/// trajectory) holds for all <c>k ≥ K_0</c> up to the specified tolerance.
/// </param>
/// <param name="Cyclicity">The cyclicity (period) <c>c ≥ 1</c> of the matrix <c>A</c>.</param>
/// <param name="Lambda">The unique finite eigenvalue (maximum cycle mean) <c>λ(A)</c>.</param>
/// <remarks>
/// By the Cyclicity Theorem (Baccelli et al. 1992, Theorem 3.112; Heidergott et al. 2006,
/// Theorem 3.9), every irreducible max-plus matrix is ultimately periodic with period equal to its
/// cyclicity <c>c</c> and growth rate <c>λ(A)</c>.
/// </remarks>
public sealed record TransientResult(int K0, int Cyclicity, MaxPlus Lambda);

public static partial class Spectral
{
    /// <summary>
    /// Computes the critical graph <c>G^c(A)</c> of a square max-plus matrix, consisting of all nodes
    /// and arcs that lie on at least one directed circuit of maximum cycle mean <c>λ(A)</c>.
    /// </summary>
    /// <param name="matrix">A square matrix containing no <see cref="MaxPlus.Top"/> (<c>+∞</c>) entries.</param>
    /// <param name="tolerance">
    /// A finite, non-negative tolerance used to identify zero-weight circuits in the normalized matrix
    /// <c>A_λ = A − λ</c> (default <see cref="MaxPlusTolerance.Default"/>).
    /// </param>
    /// <returns>
    /// The <see cref="UltraDES.MaxPlus.CriticalGraph"/> of <paramref name="matrix"/>, or an empty
    /// critical graph if <paramref name="matrix"/> is acyclic or <c>0×0</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="matrix"/> is not square, or contains a <see cref="MaxPlus.Top"/> (<c>+∞</c>) entry.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="tolerance"/> is negative, NaN, or infinite.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Uses Baccelli's convention: <c>A[i, j] ≠ ε</c> is an arc <c>j → i</c> in <c>G(A)</c>. Let
    /// <c>P = (A_λ)^+</c> be the Kleene plus of the normalized matrix <c>A_λ</c> with entries
    /// <c>A[i, j] − λ</c>. A node <c>i</c> is critical iff <c>P[i, i] = 0</c> (within tolerance), and
    /// an arc <c>j → i</c> between critical nodes is critical iff <c>A[i, i] − λ = 0</c> (for
    /// <c>i = j</c>) or <c>(A[i, j] − λ) + P[j, i] = 0</c> (for <c>i ≠ j</c>), where <c>P[j, i]</c>
    /// is the maximum normalized weight of a walk from <c>i</c> back to <c>j</c>.
    /// </para>
    /// <para>
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.7; Heidergott, Olsder and van der
    /// Woude (2006), Section 2.5 and Chapter 3; Butkovič (2010), Section 4.4.
    /// </para>
    /// </remarks>
    public static CriticalGraph CriticalGraph(MaxPlusMatrix matrix, double tolerance = MaxPlusTolerance.Default)
    {
        PrecedenceGraph.ValidateSquareNoTop(matrix, nameof(matrix));
        MaxPlusTolerance.Validate(tolerance);

        var lambda = KarpEigenvalue(matrix);
        if (lambda.IsEpsilon)
            return EmptyCriticalGraph();

        var p = ComputeNormalizedPlus(matrix, lambda.Value);
        return BuildCriticalGraphFromNormalizedPlus(matrix, lambda.Value, p, tolerance);
    }

    /// <summary>
    /// Computes a basis of fundamental eigenvectors of a square max-plus matrix <paramref name="matrix"/>
    /// associated with its spectral radius <c>λ(A)</c>, returning one column of <c>(A_λ)^+</c> per
    /// strongly connected component of the critical graph <c>G^c(A)</c>.
    /// </summary>
    /// <param name="matrix">
    /// A square matrix with at least one directed circuit (so <c>λ(A) &gt; ε</c>) and no
    /// <see cref="MaxPlus.Top"/> (<c>+∞</c>) entries.
    /// </param>
    /// <param name="tolerance">
    /// A finite, non-negative tolerance used to identify the critical graph (default
    /// <see cref="MaxPlusTolerance.Default"/>).
    /// </param>
    /// <returns>
    /// An <c>n × k</c> <see cref="MaxPlusMatrix"/> whose <c>k</c> columns are fundamental eigenvectors
    /// (one per critical SCC, selecting the smallest vertex index in each critical SCC). Every column
    /// <c>v</c> satisfies <c>A ⊗ v = λ ⊗ v</c> (within tolerance).
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="matrix"/> is not square, or contains a <see cref="MaxPlus.Top"/> (<c>+∞</c>) entry.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="tolerance"/> is negative, NaN, or infinite.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="matrix"/> is acyclic (or <c>0×0</c>) and therefore has no finite eigenvalue or
    /// critical components.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Under Baccelli's convention (<c>A[i, j] ≠ ε</c> is arc <c>j → i</c>), let <c>P = (A_λ)^+</c>
    /// for <c>λ = λ(A)</c>. For every critical node <c>j</c>, <c>P[j, j] = 0</c>, so column <c>j</c>
    /// of <c>P = (A_λ)^+</c> coincides with column <c>j</c> of <c>(A_λ)^* = E ⊕ (A_λ)^+</c>, hence
    /// <c>A_λ ⊗ P_{:, j} = P_{:, j}</c> and therefore <c>A ⊗ P_{:, j} = λ ⊗ P_{:, j}</c>. Two critical
    /// nodes in the same critical SCC yield scalar-multiple columns, while representatives of distinct
    /// critical SCCs form a basis of the eigenspace associated with <c>λ(A)</c>.
    /// </para>
    /// <para>
    /// For irreducible matrices, every column entry is finite. For reducible matrices with at least one
    /// circuit, entries on vertices not reachable from the representative critical node <c>j</c> in
    /// <c>G(A)</c> are <c>ε</c>, and every returned column still satisfies <c>A ⊗ v = λ ⊗ v</c>.
    /// </para>
    /// <para>
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Theorem 3.101; Heidergott, Olsder and van der
    /// Woude (2006), Theorem 2.23; Butkovič (2010), Section 4.4 (Theorem 4.4.5).
    /// </para>
    /// </remarks>
    public static MaxPlusMatrix Eigenvectors(MaxPlusMatrix matrix, double tolerance = MaxPlusTolerance.Default)
    {
        PrecedenceGraph.ValidateSquareNoTop(matrix, nameof(matrix));
        MaxPlusTolerance.Validate(tolerance);

        var lambda = KarpEigenvalue(matrix);
        if (lambda.IsEpsilon)
            throw new InvalidOperationException("An acyclic or empty matrix has no finite eigenvalue and no fundamental eigenvectors.");

        var n = matrix.Rows;
        var p = ComputeNormalizedPlus(matrix, lambda.Value);
        var cg = BuildCriticalGraphFromNormalizedPlus(matrix, lambda.Value, p, tolerance);

        if (cg.Components.Count == 0)
            throw new InvalidOperationException("No critical components were found for the matrix.");

        var k = cg.Components.Count;
        var result = new double[n * k];
        for (var col = 0; col < k; col++)
        {
            var repNode = cg.Components[col][0];
            for (var row = 0; row < n; row++)
            {
                var v = p[row * n + repNode].Value;
                result[row * k + col] = v == 0.0 ? 0.0 : v;
            }
        }

        return new MaxPlusMatrix(n, k, result, takeOwnership: true);
    }

    /// <summary>
    /// Computes the cyclicity (period) <c>c(A)</c> of a square max-plus matrix as the least common
    /// multiple of the cyclicities (gcd of directed cycle lengths) of all strongly connected components
    /// of its critical graph <c>G^c(A)</c>.
    /// </summary>
    /// <param name="matrix">
    /// A square matrix with at least one directed circuit and no <see cref="MaxPlus.Top"/> (<c>+∞</c>)
    /// entries.
    /// </param>
    /// <param name="tolerance">
    /// A finite, non-negative tolerance used to identify the critical graph (default
    /// <see cref="MaxPlusTolerance.Default"/>).
    /// </param>
    /// <returns>The positive integer cyclicity <c>c(A) ≥ 1</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="matrix"/> is not square, or contains a <see cref="MaxPlus.Top"/> (<c>+∞</c>) entry.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="tolerance"/> is negative, NaN, or infinite.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="matrix"/> is acyclic (or <c>0×0</c>) and therefore has no critical circuits.
    /// </exception>
    /// <remarks>
    /// <para>
    /// For each strongly connected component <c>C</c> of the critical graph <c>G^c(A)</c> (under
    /// Baccelli's convention <c>j → i</c>), the component cyclicity <c>c_C</c> is computed in linear
    /// time via the BFS-level method (Balcer–Veinott / Denardo): assigning shortest-path depths
    /// <c>level[v]</c> from <c>C[0]</c>, <c>c_C = gcd_{(u → v) ∈ E(C)} |level[u] + 1 − level[v]|</c>.
    /// The matrix cyclicity is <c>lcm_C c_C</c>.
    /// </para>
    /// <para>
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.7 and Theorem 3.23; Heidergott, Olsder
    /// and van der Woude (2006), Chapter 3 (Section 3.2); Butkovič (2010), Section 8.2.
    /// </para>
    /// </remarks>
    public static int Cyclicity(MaxPlusMatrix matrix, double tolerance = MaxPlusTolerance.Default)
    {
        PrecedenceGraph.ValidateSquareNoTop(matrix, nameof(matrix));
        MaxPlusTolerance.Validate(tolerance);

        var cg = CriticalGraph(matrix, tolerance);
        if (cg.Components.Count == 0)
            throw new InvalidOperationException("Cannot compute cyclicity of an acyclic or empty matrix (no critical circuits).");

        return ComputeCyclicityFromCriticalGraph(cg);
    }

    /// <summary>
    /// Computes the transient (coupling) time <c>K_0</c>, cyclicity <c>c</c>, and eigenvalue <c>λ</c>
    /// for the state trajectory <c>x(k) = A^⊗k ⊗ x_0</c> of an irreducible max-plus matrix.
    /// </summary>
    /// <param name="matrix">
    /// An irreducible square matrix containing no <see cref="MaxPlus.Top"/> (<c>+∞</c>) entries.
    /// </param>
    /// <param name="initialState">
    /// The initial state vector <c>x_0</c> of length <c>matrix.Rows</c>, containing no
    /// <see cref="MaxPlus.Top"/> (<c>+∞</c>) entries.
    /// </param>
    /// <param name="maxSteps">
    /// Maximum step index <c>k + c</c> inspected before throwing <see cref="InvalidOperationException"/>
    /// (must be at least <c>1</c>; default <c>10_000</c>).
    /// </param>
    /// <param name="tolerance">
    /// A finite, non-negative tolerance for the critical graph and an absolute sup-norm bound for checking
    /// <c>B^(k + c) ⊗ x_0 ≈ B^k ⊗ x_0</c>, where <c>B = A − λ</c> (default
    /// <see cref="MaxPlusTolerance.Default"/>).
    /// </param>
    /// <returns>
    /// A <see cref="TransientResult"/> giving the smallest <c>K_0 ≥ 0</c> (with <c>K_0 + c ≤ maxSteps</c>)
    /// such that <c>x(k + c) = λ^c ⊗ x(k)</c> for all <c>k ≥ K_0</c>, together with <c>c</c> and <c>λ</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="matrix"/> or <paramref name="initialState"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="matrix"/> is not square, contains <see cref="MaxPlus.Top"/>, is reducible or
    /// empty, or <paramref name="initialState"/> has mismatched length or contains <see cref="MaxPlus.Top"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="maxSteps"/> is less than <c>1</c>, or <paramref name="tolerance"/> is invalid.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The periodic regime was not reached within <paramref name="maxSteps"/> steps.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Normalizes <c>B = A − λ</c> so iterates <c>y(k) = B^⊗k ⊗ x_0</c> remain bounded and checks
    /// <c>y(k + c) ≈ y(k)</c> using a circular buffer of the last <c>c</c> iterates. Because <c>B</c>
    /// is non-expansive in the sup-norm, once <c>y(K_0 + c) ≈ y(K_0)</c>, the periodic relation
    /// <c>x(k + c) = λ^c ⊗ x(k)</c> holds for all <c>k ≥ K_0</c>.
    /// </para>
    /// <para>
    /// Uses Baccelli's convention (<c>A[i, j] ≠ ε</c> is arc <c>j → i</c>).
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.7 (Theorem 3.112); Heidergott,
    /// Olsder and van der Woude (2006), Chapter 3 (Theorem 3.9); Butkovič (2010), Section 8.2.
    /// </para>
    /// </remarks>
    public static TransientResult Transient(
        MaxPlusMatrix matrix,
        MaxPlusVector initialState,
        int maxSteps = 10_000,
        double tolerance = MaxPlusTolerance.Default)
    {
        if (initialState is null)
            throw new ArgumentNullException(nameof(initialState));
        ValidateTransientInputs(matrix, maxSteps, tolerance);

        if (initialState.Length != matrix.Rows)
        {
            throw new ArgumentException(
                $"Initial state length ({initialState.Length}) must match matrix order ({matrix.Rows}).",
                nameof(initialState));
        }

        for (var i = 0; i < initialState.Length; i++)
        {
            if (initialState[i].IsTop)
            {
                throw new ArgumentException(
                    $"Initial state contains Top (+∞) at index {i}, which is not supported for transient analysis.",
                    nameof(initialState));
            }
        }

        var (lambda, cyclicity, normalized) = PrepareTransient(matrix, tolerance);

        if (NeedsCompensation(matrix, initialState._data, tolerance))
            return CompensatedTransient(matrix, initialState._data, 1, lambda, cyclicity, maxSteps, tolerance);

        var history = new MaxPlusVector[cyclicity];
        var current = initialState;
        history[0] = current;

        for (var step = 1; step <= maxSteps; step++)
        {
            current = normalized * current;
            if (step >= cyclicity)
            {
                var slot = step % cyclicity;
                if (WithinAbsoluteTolerance(current._data, history[slot]._data, tolerance))
                    return new TransientResult(step - cyclicity, cyclicity, lambda);
            }
            history[step % cyclicity] = current;
        }

        throw new InvalidOperationException(
            $"Periodic regime was not reached within {maxSteps} steps (cyclicity {cyclicity}, eigenvalue {lambda}).");
    }

    /// <summary>
    /// Computes the transient (coupling) time <c>K_0</c>, cyclicity <c>c</c>, and eigenvalue <c>λ</c>
    /// for the matrix powers <c>A^⊗k</c> of an irreducible max-plus matrix.
    /// </summary>
    /// <param name="matrix">
    /// An irreducible square matrix containing no <see cref="MaxPlus.Top"/> (<c>+∞</c>) entries.
    /// </param>
    /// <param name="maxSteps">
    /// Maximum exponent <c>k + c</c> inspected before throwing <see cref="InvalidOperationException"/>
    /// (must be at least <c>1</c>; default <c>10_000</c>).
    /// </param>
    /// <param name="tolerance">
    /// A finite, non-negative tolerance for the critical graph and an absolute sup-norm bound for checking
    /// <c>B^(k + c) ≈ B^k</c>, where <c>B = A − λ</c> (default <see cref="MaxPlusTolerance.Default"/>).
    /// </param>
    /// <returns>
    /// A <see cref="TransientResult"/> giving the smallest <c>K_0 ≥ 0</c> (with <c>K_0 + c ≤ maxSteps</c>)
    /// such that <c>A^(k + c) = λ^c ⊗ A^k</c> for all <c>k ≥ K_0</c>, together with <c>c</c> and <c>λ</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="matrix"/> is not square, contains <see cref="MaxPlus.Top"/>, or is reducible or empty.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="maxSteps"/> is less than <c>1</c>, or <paramref name="tolerance"/> is invalid.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The periodic regime was not reached within <paramref name="maxSteps"/> steps.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Normalizes <c>B = A − λ</c> so matrix powers <c>B^⊗k</c> (starting from <c>B^0 = E</c>) stay
    /// bounded, and checks <c>B^(k + c) ≈ B^k</c> using a circular buffer of the last <c>c</c> powers.
    /// Uses Baccelli's convention (<c>A[i, j] ≠ ε</c> is arc <c>j → i</c>).
    /// </para>
    /// <para>
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.7 (Theorem 3.112); Heidergott,
    /// Olsder and van der Woude (2006), Chapter 3 (Theorem 3.9); Butkovič (2010), Section 8.2.
    /// </para>
    /// </remarks>
    public static TransientResult Transient(
        MaxPlusMatrix matrix,
        int maxSteps = 10_000,
        double tolerance = MaxPlusTolerance.Default)
    {
        ValidateTransientInputs(matrix, maxSteps, tolerance);

        var (lambda, cyclicity, normalized) = PrepareTransient(matrix, tolerance);

        var current = MaxPlusMatrix.Identity(matrix.Rows);
        if (NeedsCompensation(matrix, current._data, tolerance))
            return CompensatedTransient(matrix, current._data, matrix.Rows, lambda, cyclicity, maxSteps, tolerance);

        var history = new MaxPlusMatrix[cyclicity];
        history[0] = current;

        for (var step = 1; step <= maxSteps; step++)
        {
            current = normalized * current;
            if (step >= cyclicity)
            {
                var slot = step % cyclicity;
                if (WithinAbsoluteTolerance(current._data, history[slot]._data, tolerance))
                    return new TransientResult(step - cyclicity, cyclicity, lambda);
            }
            history[step % cyclicity] = current;
        }

        throw new InvalidOperationException(
            $"Periodic regime was not reached within {maxSteps} steps (cyclicity {cyclicity}, eigenvalue {lambda}).");
    }

    private static bool NeedsCompensation(MaxPlusMatrix matrix, double[] initial, double tolerance)
    {
        // At large offsets even a single addition can swallow a change larger
        // than the fixed coupling tolerance. Keep the SIMD path at ordinary scales.
        var limit = tolerance / (2.220446049250313e-16 * matrix.Rows);
        foreach (var value in matrix._data)
            if (!double.IsInfinity(value) && Math.Abs(value) > limit) return true;
        foreach (var value in initial)
            if (!double.IsInfinity(value) && Math.Abs(value) > limit) return true;
        return false;
    }

    private static TransientResult CompensatedTransient(MaxPlusMatrix matrix, double[] initial, int columns,
        MaxPlus lambda, int cyclicity, int maxSteps, double tolerance)
    {
        var n = matrix.Rows;
        var weights = NormalizeWeights(matrix, lambda.Value);
        var history = new WalkWeight[cyclicity][];
        var current = Array.ConvertAll(initial, value => new WalkWeight(value));
        history[0] = current;
        WalkWeight[]? spare = null;
        for (var step = 1; step <= maxSteps; step++)
        {
            var next = spare ?? new WalkWeight[initial.Length];
            Array.Fill(next, WalkWeight.Missing);
            for (var i = 0; i < n; i++)
            for (var k = 0; k < n; k++)
            {
                var weight = weights[i * n + k];
                if (double.IsNegativeInfinity(weight.Value)) continue;
                for (var j = 0; j < columns; j++)
                {
                    var previous = current[k * columns + j];
                    if (double.IsNegativeInfinity(previous.Value)) continue;
                    var candidate = weight.Add(previous);
                    ref var best = ref next[i * columns + j];
                    if (candidate.GreaterThan(best)) best = candidate;
                }
            }

            var slot = step % cyclicity;
            spare = history[slot];
            if (spare != null && WithinAbsoluteTolerance(next, spare, tolerance))
                return new TransientResult(step - cyclicity, cyclicity, lambda);
            history[slot] = current = next;
        }
        throw new InvalidOperationException(
            $"Periodic regime was not reached within {maxSteps} steps (cyclicity {cyclicity}, eigenvalue {lambda}).");
    }

    private static bool WithinAbsoluteTolerance(WalkWeight[] current, WalkWeight[] previous, double tolerance)
    {
        for (var i = 0; i < current.Length; i++)
        {
            if (double.IsNegativeInfinity(current[i].Value) || double.IsNegativeInfinity(previous[i].Value))
            {
                if (current[i].Value != previous[i].Value) return false;
            }
            else if (Math.Abs(current[i].Difference(previous[i])) > tolerance) return false;
        }
        return true;
    }

    private static bool WithinAbsoluteTolerance(double[] current, double[] previous, double tolerance)
    {
        // Only a fixed sup-norm bound is preserved by non-expansiveness. Epsilon
        // must match exactly; a large common offset must not hide drift.
        for (var i = 0; i < current.Length; i++)
            if (current[i] != previous[i] && Math.Abs(current[i] - previous[i]) > tolerance)
                return false;
        return true;
    }

    private static void ValidateTransientInputs(MaxPlusMatrix matrix, int maxSteps, double tolerance)
    {
        PrecedenceGraph.ValidateSquareNoTop(matrix, nameof(matrix));
        if (maxSteps < 1)
            throw new ArgumentOutOfRangeException(nameof(maxSteps), maxSteps, "maxSteps must be at least 1.");
        MaxPlusTolerance.Validate(tolerance);

        if (!IsIrreducible(matrix))
        {
            throw new ArgumentException(
                "Transient analysis requires an irreducible (strongly connected) max-plus matrix.",
                nameof(matrix));
        }
    }

    private static (MaxPlus Lambda, int Cyclicity, MaxPlusMatrix Normalized) PrepareTransient(
        MaxPlusMatrix matrix,
        double tolerance)
    {
        var lambda = KarpEigenvalue(matrix);
        var p = ComputeNormalizedPlus(matrix, lambda.Value);
        var cg = BuildCriticalGraphFromNormalizedPlus(matrix, lambda.Value, p, tolerance);
        if (cg.Components.Count == 0 || cg.Arcs.Count == 0)
            throw new InvalidOperationException("Transient analysis requires a non-empty critical graph. Check the numerical tolerance.");
        var cyclicity = ComputeCyclicityFromCriticalGraph(cg);

        var n = matrix.Rows;
        var src = matrix._data;
        var normData = new double[src.Length];
        var lam = lambda.Value;
        for (var idx = 0; idx < src.Length; idx++)
        {
            var v = src[idx];
            if (double.IsNegativeInfinity(v))
            {
                normData[idx] = double.NegativeInfinity;
            }
            else
            {
                var d = v - lam;
                normData[idx] = d == 0.0 ? 0.0 : d;
            }
        }

        var normalized = new MaxPlusMatrix(n, n, normData, takeOwnership: true);
        return (lambda, cyclicity, normalized);
    }

    private static WalkWeight[] NormalizeWeights(MaxPlusMatrix matrix, double lambda)
        => Array.ConvertAll(matrix._data, w => double.IsNegativeInfinity(w)
            ? WalkWeight.Missing : new WalkWeight(w).Add(-lambda));

    // Floyd-Warshall on nonempty walks in A - lambda. A normalized cycle cannot
    // improve a walk. Ignore gains within the error of n rounded copies of
    // lambda, or overlapping near-zero cycles can amplify roundoff exponentially.
    private static WalkWeight[] ComputeNormalizedPlus(MaxPlusMatrix matrix, double lambda)
    {
        var n = matrix.Rows;
        var roundoff = n * 2.220446049250313e-16 * Math.Abs(lambda);
        var p = NormalizeWeights(matrix, lambda);

        for (var k = 0; k < n; k++)
        {
            for (var i = 0; i < n; i++)
            {
                var ik = p[i * n + k];
                if (i == k || double.IsNegativeInfinity(ik.Value)) continue;
                for (var j = 0; j < n; j++)
                {
                    var kj = p[k * n + j];
                    if (j == k || double.IsNegativeInfinity(kj.Value)) continue;
                    var candidate = ik.Add(kj);
                    ref var best = ref p[i * n + j];
                    if (double.IsNegativeInfinity(best.Value) ||
                        (candidate.GreaterThan(best) && candidate.Difference(best) > roundoff))
                        best = candidate;
                }
            }
        }
        return p;
    }

    private static CriticalGraph BuildCriticalGraphFromNormalizedPlus(
        MaxPlusMatrix matrix,
        double lambda,
        WalkWeight[] p,
        double tolerance)
    {
        var n = matrix.Rows;
        var data = matrix._data;
        var effTol = tolerance * Math.Max(1.0, Math.Abs(lambda));

        var isCritical = new bool[n];
        var criticalNodes = new List<int>();
        for (var i = 0; i < n; i++)
        {
            var diag = p[i * n + i].Value;
            if (!double.IsNegativeInfinity(diag) && Math.Abs(diag) <= effTol)
            {
                isCritical[i] = true;
                criticalNodes.Add(i);
            }
        }

        if (criticalNodes.Count == 0)
            return EmptyCriticalGraph();

        var criticalArcs = new List<(int From, int To)>();
        for (var i = 0; i < n; i++)
        {
            if (!isCritical[i])
                continue;

            var rowOffset = i * n;
            for (var j = 0; j < n; j++)
            {
                if (!isCritical[j])
                    continue;

                var aij = data[rowOffset + j];
                if (double.IsNegativeInfinity(aij))
                    continue;

                var normWeight = new WalkWeight(aij).Add(-lambda);
                if (i == j)
                {
                    if (Math.Abs(normWeight.Value) <= effTol)
                        criticalArcs.Add((j, i)); // self-loop i -> i
                }
                else
                {
                    // Under Baccelli's convention, A[i, j] is arc j -> i; closing the circuit needs
                    // a walk from i back to j, whose max normalized weight is P[j, i].
                    var back = p[j * n + i];
                    if (!double.IsNegativeInfinity(back.Value) && Math.Abs(normWeight.Add(back).Value) <= effTol)
                        criticalArcs.Add((j, i));
                }
            }
        }

        // Compute SCCs of the critical subgraph (criticalNodes, criticalArcs).
        var cCount = criticalNodes.Count;
        var localOf = new int[n];
        Array.Fill(localOf, -1);
        for (var idx = 0; idx < cCount; idx++)
            localOf[criticalNodes[idx]] = idx;

        var outDeg = new int[cCount];
        for (var e = 0; e < criticalArcs.Count; e++)
            outDeg[localOf[criticalArcs[e].From]]++;

        var adjStart = new int[cCount + 1];
        for (var u = 0; u < cCount; u++)
            adjStart[u + 1] = adjStart[u] + outDeg[u];

        var adjTo = new int[criticalArcs.Count];
        var cursor = new int[cCount];
        Array.Copy(adjStart, cursor, cCount);
        for (var e = 0; e < criticalArcs.Count; e++)
        {
            var (from, to) = criticalArcs[e];
            adjTo[cursor[localOf[from]]++] = localOf[to];
        }

        var localSccs = PrecedenceGraph.ComputeSccsFromCsr(cCount, adjStart, adjTo);
        var components = new List<IReadOnlyList<int>>(localSccs.Count);
        for (var s = 0; s < localSccs.Count; s++)
        {
            var localComp = localSccs[s];
            var mapped = new int[localComp.Count];
            for (var k = 0; k < localComp.Count; k++)
                mapped[k] = criticalNodes[localComp[k]];
            Array.Sort(mapped);
            components.Add(Array.AsReadOnly(mapped));
        }

        components.Sort((a, b) => a[0].CompareTo(b[0]));

        return new CriticalGraph(
            criticalNodes.AsReadOnly(),
            criticalArcs.AsReadOnly(),
            components.AsReadOnly());
    }

    private static int ComputeCyclicityFromCriticalGraph(CriticalGraph cg)
    {
        // Map global node -> component index and local index within component.
        var maxNode = 0;
        for (var i = 0; i < cg.Nodes.Count; i++)
        {
            if (cg.Nodes[i] > maxNode)
                maxNode = cg.Nodes[i];
        }

        var compOf = new int[maxNode + 1];
        var localOf = new int[maxNode + 1];
        Array.Fill(compOf, -1);

        var numComps = cg.Components.Count;
        var compArcs = new List<(int From, int To)>[numComps];
        for (var c = 0; c < numComps; c++)
        {
            compArcs[c] = new List<(int From, int To)>();
            var comp = cg.Components[c];
            for (var t = 0; t < comp.Count; t++)
            {
                compOf[comp[t]] = c;
                localOf[comp[t]] = t;
            }
        }

        for (var e = 0; e < cg.Arcs.Count; e++)
        {
            var (from, to) = cg.Arcs[e];
            var cf = compOf[from];
            if (cf >= 0 && cf == compOf[to])
                compArcs[cf].Add((localOf[from], localOf[to]));
        }

        long globalLcm = 1;
        for (var c = 0; c < numComps; c++)
        {
            var m = cg.Components[c].Count;
            var arcs = compArcs[c];

            // Build adjacency for BFS from local node 0.
            var adj = new List<int>[m];
            for (var u = 0; u < m; u++)
                adj[u] = new List<int>();
            for (var e = 0; e < arcs.Count; e++)
                adj[arcs[e].From].Add(arcs[e].To);

            var level = new int[m];
            Array.Fill(level, -1);
            var queue = new int[m];
            var qHead = 0;
            var qTail = 0;

            level[0] = 0;
            queue[qTail++] = 0;

            while (qHead < qTail)
            {
                var u = queue[qHead++];
                var nextLevel = level[u] + 1;
                var neighbors = adj[u];
                for (var k = 0; k < neighbors.Count; k++)
                {
                    var v = neighbors[k];
                    if (level[v] == -1)
                    {
                        level[v] = nextLevel;
                        queue[qTail++] = v;
                    }
                }
            }

            var g = 0;
            for (var e = 0; e < arcs.Count; e++)
            {
                var (u, v) = arcs[e];
                var diff = Math.Abs(level[u] + 1 - level[v]);
                if (diff > 0)
                    g = Gcd(g, diff);
            }

            if (g == 0)
                throw new InvalidOperationException("Critical component has no directed cycles; cannot determine cyclicity.");

            globalLcm = checked(globalLcm / Gcd(globalLcm, g) * g);
        }

        return checked((int)globalLcm);
    }

    private static CriticalGraph EmptyCriticalGraph()
        => new(
            Array.Empty<int>(),
            Array.Empty<(int From, int To)>(),
            Array.Empty<IReadOnlyList<int>>());

    private static int Gcd(int a, int b)
    {
        while (b != 0)
        {
            var t = a % b;
            a = b;
            b = t;
        }
        return a;
    }

    private static long Gcd(long a, long b)
    {
        while (b != 0)
        {
            var t = a % b;
            a = b;
            b = t;
        }
        return a;
    }
}
