using System;

namespace UltraDES.MaxPlus;

/// <summary>
/// Configuration options controlling Howard's multichain policy iteration algorithm
/// (<see cref="Spectral.Howard(MaxPlusMatrix, HowardOptions?)"/>).
/// </summary>
/// <param name="MaxIterations">
/// Maximum number of policy evaluation and improvement iterations allowed before throwing
/// <see cref="InvalidOperationException"/> (must be at least <c>1</c>; default <c>10_000</c>).
/// </param>
/// <param name="Tolerance">
/// Non-negative finite tolerance used in policy improvement comparisons (default
/// <see cref="MaxPlusTolerance.Default"/>).
/// </param>
/// <remarks>
/// See Cochet-Terrasson, Cohen, Gaubert, McGettrick and Quadrat (1998), "Numerical computation of
/// spectral elements in max-plus algebra", <i>IFAC Conference on System Structure and Control</i>;
/// Heidergott, Olsder and van der Woude (2006), <i>Max Plus at Work</i>, Princeton University Press,
/// Section 6.3.
/// </remarks>
public sealed record HowardOptions(int MaxIterations = 10_000, double Tolerance = MaxPlusTolerance.Default);

/// <summary>
/// Result of Howard's multichain policy iteration algorithm
/// (<see cref="Spectral.Howard(MaxPlusMatrix, HowardOptions?)"/>), containing the generalized
/// eigenpair <c>(η, v)</c>, the optimal policy <c>π</c>, and the iteration count.
/// </summary>
/// <param name="CycleTime">
/// The cycle-time vector <c>η = χ(A) = lim_{k → ∞} x(k) / k</c> of length <c>n</c>. For irreducible
/// matrices, all entries equal the unique eigenvalue <c>λ(A)</c>; for reducible matrices,
/// <c>η_i</c> equals the maximum cycle mean over all circuits reaching node <c>i</c> in <c>G(A)</c>.
/// </param>
/// <param name="Bias">
/// The bias (generalized eigenvector) vector <c>v</c> of length <c>n</c> satisfying
/// <c>v_i + η_i = max_{j : η_j = η_i} (A[i, j] + v_j)</c> for every node <c>i</c>. For irreducible
/// matrices, <c>A ⊗ v = λ ⊗ v</c>.
/// </param>
/// <param name="Policy">
/// The optimal stationary policy array <c>π</c> of length <c>n</c>, where <c>π[i] = j</c> selects an
/// incoming arc <c>j → i</c> (corresponding to finite entry <c>A[i, j]</c> under Baccelli's
/// convention) achieving the optimal cycle time and bias at node <c>i</c>.
/// </param>
/// <param name="Iterations">The number of policy iterations performed until convergence (<c>≥ 1</c>).</param>
/// <remarks>
/// Under Baccelli's convention (<c>A[i, j] ≠ ε</c> is arc <c>j → i</c>), the optimal policy maps
/// each node <c>i</c> to a predecessor <c>j = π[i]</c> on which <c>x_i(k + 1)</c> depends.
/// See Cochet-Terrasson, Cohen, Gaubert, McGettrick and Quadrat (1998), "Numerical computation of
/// spectral elements in max-plus algebra", <i>IFAC Conference on System Structure and Control</i>;
/// Heidergott, Olsder and van der Woude (2006), Section 6.3; Butkovič (2010), Chapter 8.
/// </remarks>
public sealed record HowardResult(MaxPlusVector CycleTime, MaxPlusVector Bias, int[] Policy, int Iterations);

public static partial class Spectral
{
    /// <summary>
    /// Computes the cycle-time vector <c>η</c>, bias vector <c>v</c>, and optimal policy <c>π</c> of a
    /// square max-plus matrix using Howard's multichain policy iteration algorithm.
    /// </summary>
    /// <param name="matrix">
    /// A non-empty square matrix (<c>n ≥ 1</c>) containing no <see cref="MaxPlus.Top"/> (<c>+∞</c>)
    /// entries, such that <b>every row has at least one finite entry</b>.
    /// </param>
    /// <param name="options">
    /// Optional iteration limit and numerical tolerance; defaults to <c>new HowardOptions()</c>.
    /// </param>
    /// <returns>
    /// A <see cref="HowardResult"/> containing the cycle-time vector <c>η</c>, bias vector <c>v</c>,
    /// optimal policy <c>π</c>, and number of iterations performed.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="matrix"/> is not square, is <c>0×0</c>, contains a <see cref="MaxPlus.Top"/>
    /// (<c>+∞</c>) entry, or has a row whose entries are all <see cref="MaxPlus.Epsilon"/> (<c>ε</c>).
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <c>options.MaxIterations &lt; 1</c>, or <c>options.Tolerance</c> is negative, NaN, or infinite.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Convergence was not reached within <see cref="HowardOptions.MaxIterations"/> iterations.
    /// </exception>
    /// <remarks>
    /// <para>
    /// <b>Row precondition:</b> every row <c>i</c> of <paramref name="matrix"/> must contain at least
    /// one finite entry <c>A[i, j] ≠ ε</c> (equivalently, under Baccelli's convention where
    /// <c>A[i, j] ≠ ε</c> is arc <c>j → i</c>, every vertex <c>i</c> must have at least one incoming
    /// arc in <c>G(A)</c>). If a row is all <c>ε</c>, the matrix has no stationary policy at that node
    /// and <see cref="ArgumentException"/> is thrown.
    /// </para>
    /// <para>
    /// Works for both irreducible and reducible matrices. Each iteration performs exact <c>O(n)</c>
    /// value determination on the functional policy graph <c>i ↦ π[i]</c> (computing cycle means and
    /// bias via reverse policy traversal from the minimum-index reference node of each cycle), followed
    /// by two-stage policy improvement (first maximizing cycle time <c>η[j]</c>, and only when no
    /// cycle-time improvement exists, maximizing bias <c>A[i, j] − η[i] + v[j]</c> among equal-cycle-time
    /// predecessors).
    /// </para>
    /// <para>
    /// See Cochet-Terrasson, Cohen, Gaubert, McGettrick and Quadrat (1998), "Numerical computation of
    /// spectral elements in max-plus algebra", <i>IFAC Conference on System Structure and Control</i>,
    /// Algorithm 1; Heidergott, Olsder and van der Woude (2006), <i>Max Plus at Work</i>, Section 6.3;
    /// Butkovič (2010), Chapter 8.
    /// </para>
    /// </remarks>
    public static HowardResult Howard(MaxPlusMatrix matrix, HowardOptions? options = null)
    {
        PrecedenceGraph.ValidateSquareNoTop(matrix, nameof(matrix));

        var n = matrix.Rows;
        if (n == 0)
            throw new ArgumentException("Howard's algorithm requires a non-empty square matrix (n >= 1).", nameof(matrix));

        var opts = options ?? new HowardOptions();
        if (opts.MaxIterations < 1)
            throw new ArgumentOutOfRangeException(nameof(options), opts.MaxIterations, "MaxIterations must be at least 1.");
        MaxPlusTolerance.Validate(opts.Tolerance, nameof(options));

        var tol = opts.Tolerance;
        var data = matrix._data;

        // Build sparse CSR row adjacency for row i: finite entries A[i, j] (incoming arcs j -> i).
        var rowStart = new int[n + 1];
        var totalFinite = 0;
        for (var i = 0; i < n; i++)
        {
            var rowOffset = i * n;
            var count = 0;
            for (var j = 0; j < n; j++)
            {
                if (!double.IsNegativeInfinity(data[rowOffset + j]))
                    count++;
            }
            if (count == 0)
            {
                throw new ArgumentException(
                    $"Row {i} contains only ε (−∞); Howard's algorithm requires at least one finite entry in every row.",
                    nameof(matrix));
            }
            totalFinite += count;
            rowStart[i + 1] = totalFinite;
        }

        var rowCol = new int[totalFinite];
        var rowVal = new double[totalFinite];
        var policy = new int[n];
        var policyWeight = new double[n];

        for (var i = 0; i < n; i++)
        {
            var rowOffset = i * n;
            var pos = rowStart[i];
            var bestCol = -1;
            var bestVal = double.NegativeInfinity;

            for (var j = 0; j < n; j++)
            {
                var w = data[rowOffset + j];
                if (double.IsNegativeInfinity(w))
                    continue;

                rowCol[pos] = j;
                rowVal[pos] = w;
                pos++;

                if (bestCol == -1 || w > bestVal)
                {
                    bestCol = j;
                    bestVal = w;
                }
            }

            policy[i] = bestCol;
            policyWeight[i] = bestVal;
        }

        var eta = new double[n];
        var bias = new double[n];
        var newPolicy = new int[n];
        var newPolicyWeight = new double[n];

        // Reusable workspaces for O(n) value determination (zero allocations per iteration).
        var revHead = new int[n];
        var revNext = new int[n];
        var state = new byte[n]; // 0 = unvisited, 1 = on current walk, 2 = resolved
        var queue = new int[n];

        for (var iter = 1; iter <= opts.MaxIterations; iter++)
        {
            // Step 1: O(n) value determination on the functional graph i -> policy[i].
            Array.Fill(revHead, -1);
            Array.Clear(state, 0, n);

            for (var i = 0; i < n; i++)
            {
                var p = policy[i];
                revNext[i] = revHead[p];
                revHead[p] = i;
            }

            for (var start = 0; start < n; start++)
            {
                if (state[start] != 0)
                    continue;

                var u = start;
                while (state[u] == 0)
                {
                    state[u] = 1;
                    u = policy[u];
                }

                // u is now on the unique cycle of this weakly connected component.
                var curr = u;
                var sum = 0.0;
                var len = 0;
                var refNode = curr;
                do
                {
                    sum += policyWeight[curr];
                    len++;
                    if (curr < refNode)
                        refNode = curr;
                    curr = policy[curr];
                } while (curr != u);

                var cycleMean = sum / len;
                eta[refNode] = cycleMean;
                bias[refNode] = 0.0;
                state[refNode] = 2;

                // Reverse BFS from refNode visits every vertex in this component (both cycle and trees).
                var qHead = 0;
                var qTail = 0;
                queue[qTail++] = refNode;

                while (qHead < qTail)
                {
                    var x = queue[qHead++];
                    for (var child = revHead[x]; child != -1; child = revNext[child])
                    {
                        if (state[child] == 2)
                            continue;
                        state[child] = 2;
                        eta[child] = cycleMean;
                        bias[child] = policyWeight[child] - cycleMean + bias[x];
                        queue[qTail++] = child;
                    }
                }
            }

            // Step 2 (Stage 1): Cycle-time improvement.
            var improvedStage1 = false;
            for (var i = 0; i < n; i++)
            {
                var startIdx = rowStart[i];
                var endIdx = rowStart[i + 1];

                // Pass 1: find maximum eta[j] across finite entries in row i.
                var maxEta = double.NegativeInfinity;
                for (var e = startIdx; e < endIdx; e++)
                {
                    var ej = eta[rowCol[e]];
                    if (ej > maxEta)
                        maxEta = ej;
                }

                var etaTol = ScaledTolerance(tol, maxEta, eta[i]);
                if (maxEta > eta[i] + etaTol)
                {
                    // Pass 2: among j achieving maxEta within tolerance, break ties by A[i, j] + v[j].
                    var bestJ = -1;
                    var bestWeight = 0.0;
                    var bestTie = double.NegativeInfinity;

                    for (var e = startIdx; e < endIdx; e++)
                    {
                        var j = rowCol[e];
                        var ej = eta[j];
                        var tieTol = ScaledTolerance(tol, maxEta, ej);
                        if (ej >= maxEta - tieTol)
                        {
                            var w = rowVal[e];
                            var score = w + bias[j];
                            if (bestJ == -1 || score > bestTie)
                            {
                                bestJ = j;
                                bestWeight = w;
                                bestTie = score;
                            }
                        }
                    }

                    newPolicy[i] = bestJ;
                    newPolicyWeight[i] = bestWeight;
                    improvedStage1 = true;
                }
                else
                {
                    newPolicy[i] = policy[i];
                    newPolicyWeight[i] = policyWeight[i];
                }
            }

            if (improvedStage1)
            {
                Array.Copy(newPolicy, policy, n);
                Array.Copy(newPolicyWeight, policyWeight, n);
                continue;
            }

            // Step 3 (Stage 2): Bias improvement (only when Stage 1 made no improvements).
            var improvedStage2 = false;
            for (var i = 0; i < n; i++)
            {
                var startIdx = rowStart[i];
                var endIdx = rowStart[i + 1];
                var etaI = eta[i];
                var bestJ = -1;
                var bestWeight = 0.0;
                var bestVal = double.NegativeInfinity;

                for (var e = startIdx; e < endIdx; e++)
                {
                    var j = rowCol[e];
                    var ej = eta[j];
                    var eqTol = ScaledTolerance(tol, etaI, ej);
                    if (ej >= etaI - eqTol)
                    {
                        var w = rowVal[e];
                        var val = w - etaI + bias[j];
                        if (bestJ == -1 || val > bestVal)
                        {
                            bestJ = j;
                            bestWeight = w;
                            bestVal = val;
                        }
                    }
                }

                var biasTol = ScaledTolerance(tol, bestVal, bias[i]);
                if (bestJ != -1 && bestVal > bias[i] + biasTol)
                {
                    newPolicy[i] = bestJ;
                    newPolicyWeight[i] = bestWeight;
                    improvedStage2 = true;
                }
                else
                {
                    newPolicy[i] = policy[i];
                    newPolicyWeight[i] = policyWeight[i];
                }
            }

            if (improvedStage2)
            {
                Array.Copy(newPolicy, policy, n);
                Array.Copy(newPolicyWeight, policyWeight, n);
                continue;
            }

            // Converged: normalize -0.0 before transferring array ownership.
            for (var i = 0; i < n; i++)
            {
                if (eta[i] == 0.0) eta[i] = 0.0;
                if (bias[i] == 0.0) bias[i] = 0.0;
            }

            return new HowardResult(
                new MaxPlusVector(eta, takeOwnership: true),
                new MaxPlusVector(bias, takeOwnership: true),
                policy,
                iter);
        }

        throw new InvalidOperationException(
            $"Howard's policy iteration did not converge within {opts.MaxIterations} iterations.");
    }

    /// <summary>
    /// Computes the asymptotic cycle-time vector <c>χ(A) = lim_{k → ∞} x(k) / k</c> of a square
    /// max-plus matrix via <see cref="Howard(MaxPlusMatrix, HowardOptions?)"/>.
    /// </summary>
    /// <param name="matrix">
    /// A non-empty square matrix (<c>n ≥ 1</c>) with no <see cref="MaxPlus.Top"/> entries and at least
    /// one finite entry in every row.
    /// </param>
    /// <param name="options">Optional Howard iteration limit and tolerance.</param>
    /// <returns>The cycle-time vector <c>χ(A)</c> of length <c>n</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="matrix"/> is not square, is <c>0×0</c>, contains <see cref="MaxPlus.Top"/>, or
    /// has a row with all <see cref="MaxPlus.Epsilon"/> entries.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <c>options.MaxIterations &lt; 1</c>, or <c>options.Tolerance</c> is invalid.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Convergence was not reached within <see cref="HowardOptions.MaxIterations"/> iterations.
    /// </exception>
    /// <remarks>
    /// Under Baccelli's convention (<c>A[i, j] ≠ ε</c> is arc <c>j → i</c>), component <c>i</c> of
    /// <c>χ(A)</c> is the maximum cycle mean over all directed circuits reaching node <c>i</c> in
    /// <c>G(A)</c>. For irreducible matrices, every entry equals <c>λ(A)</c>.
    /// See Cochet-Terrasson, Cohen, Gaubert, McGettrick and Quadrat (1998), IFAC SSC; Heidergott,
    /// Olsder and van der Woude (2006), Section 6.3.
    /// </remarks>
    public static MaxPlusVector CycleTimeVector(MaxPlusMatrix matrix, HowardOptions? options = null)
        => Howard(matrix, options).CycleTime;

    private static double ScaledTolerance(double tol, double a, double b)
    {
        if (tol == 0.0)
            return 0.0;
        var scale = Math.Max(1.0, Math.Max(Math.Abs(a), Math.Abs(b)));
        return tol * scale;
    }
}
