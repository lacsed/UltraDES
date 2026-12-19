using System;
using System.Collections.Generic;

namespace UltraDES.MaxPlus;

/// <summary>
/// Spectral analysis algorithms for square max-plus matrices: irreducibility, maximum cycle mean
/// (Karp's algorithm), policy iteration (Howard's algorithm), fundamental eigenvectors, critical
/// graph, cyclicity, and transient analysis.
/// </summary>
/// <remarks>
/// <para>
/// <b>Baccelli convention:</b> throughout this class, a finite entry <c>A[i, j] ≠ ε</c> represents
/// a directed arc <c>j → i</c> of weight <c>A[i, j]</c> in the precedence graph <c>G(A)</c>,
/// matching the state recurrence <c>x_i(k + 1) = ⊕_j (A[i, j] ⊗ x_j(k))</c>.
/// </para>
/// <para>
/// See Baccelli, Cohen, Olsder and Quadrat (1992), <i>Synchronization and Linearity</i>, Wiley,
/// Section 3.7, Theorem 3.23 and Theorem 3.101; Heidergott, Olsder and van der Woude (2006),
/// <i>Max Plus at Work</i>, Princeton University Press, Chapters 2, 3 and 6; Karp (1978), "A
/// characterization of the minimum cycle mean in a digraph", <i>Discrete Mathematics</i> 23(3):309–311;
/// Cochet-Terrasson, Cohen, Gaubert, McGettrick and Quadrat (1998), "Numerical computation of spectral
/// elements in max-plus algebra", <i>IFAC Conference on System Structure and Control</i>; Butkovič
/// (2010), <i>Max-linear Systems: Theory and Algorithms</i>, Springer, Chapters 4 and 8.
/// </para>
/// </remarks>
public static partial class Spectral
{
    /// <summary>
    /// Determines whether a square max-plus matrix <paramref name="matrix"/> is irreducible, i.e.,
    /// whether its precedence graph <c>G(A)</c> is strongly connected.
    /// </summary>
    /// <param name="matrix">A square matrix containing no <see cref="MaxPlus.Top"/> (<c>+∞</c>) entries.</param>
    /// <returns>
    /// <see langword="true"/> if <c>G(A)</c> is strongly connected (for <c>1×1</c>, if and only if
    /// <c>A[0, 0]</c> is finite; <see langword="false"/> for <c>0×0</c>); otherwise <see langword="false"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="matrix"/> is not square, or contains a <see cref="MaxPlus.Top"/> (<c>+∞</c>) entry.
    /// </exception>
    /// <remarks>
    /// Under Baccelli's convention (<c>A[i, j] ≠ ε</c> is arc <c>j → i</c>), an irreducible matrix has
    /// a unique finite eigenvalue equal to its maximum cycle mean (Baccelli et al. 1992, Theorem 3.23;
    /// Heidergott, Olsder and van der Woude 2006, Definition 2.6 and Theorem 2.17).
    /// </remarks>
    public static bool IsIrreducible(MaxPlusMatrix matrix)
        => PrecedenceGraph.Of(matrix).IsStronglyConnected;

    /// <summary>
    /// Computes the maximum cycle mean (spectral radius) <c>λ(A)</c> of a square max-plus matrix using
    /// Karp's <c>O(n · m)</c> algorithm applied to each strongly connected component of <c>G(A)</c>.
    /// </summary>
    /// <param name="matrix">A square matrix containing no <see cref="MaxPlus.Top"/> (<c>+∞</c>) entries.</param>
    /// <returns>
    /// The maximum cycle mean <c>λ = max_C (w(C) / |C|)</c> over all directed circuits <c>C</c> of
    /// <c>G(A)</c>, or <see cref="MaxPlus.Epsilon"/> if <c>G(A)</c> is acyclic (or <c>0×0</c>).
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="matrix"/> is not square, or contains a <see cref="MaxPlus.Top"/> (<c>+∞</c>) entry.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Under Baccelli's convention (<c>A[i, j] ≠ ε</c> is arc <c>j → i</c> of weight <c>A[i, j]</c>),
    /// every directed circuit lies inside a single strongly connected component (SCC). For each SCC
    /// <c>C</c> of size <c>m = |C| ≥ 2</c>, choosing an arbitrary source <c>s ∈ C</c> and computing
    /// longest walk weights <c>D_k(v)</c> of length <c>k = 0, …, m</c> within <c>C</c> yields:
    /// <c>λ_C = max_{v ∈ C : D_m(v) &gt; −∞} min_{0 ≤ k &lt; m : D_k(v) &gt; −∞} (D_m(v) − D_k(v)) / (m − k)</c>.
    /// For singleton SCCs (<c>m = 1</c>), <c>λ_C = A[u, u]</c> if a self-loop exists, or <c>ε</c>
    /// otherwise. For reducible matrices, the method returns the global maximum <c>max_C λ_C</c>, which
    /// equals the spectral radius of <c>A</c>.
    /// </para>
    /// <para>
    /// See Karp (1978), "A characterization of the minimum cycle mean in a digraph", <i>Discrete
    /// Mathematics</i> 23(3):309–311 (dualized to maximum cycle mean); Baccelli, Cohen, Olsder and
    /// Quadrat (1992), Section 3.7 and Theorem 3.23; Heidergott, Olsder and van der Woude (2006),
    /// Section 2.4; Butkovič (2010), Section 4.1.
    /// </para>
    /// </remarks>
    public static MaxPlus KarpEigenvalue(MaxPlusMatrix matrix)
    {
        PrecedenceGraph.ValidateSquareNoTop(matrix, nameof(matrix));

        var n = matrix.Rows;
        if (n == 0)
            return MaxPlus.Epsilon;

        PrecedenceGraph.BuildCsrFromMatrix(matrix, out var adjStart, out var adjTo, out var adjWeight);
        var sccs = PrecedenceGraph.ComputeSccsFromCsr(n, adjStart, adjTo);
        var sccOf = BuildNodeToSccMap(n, sccs);

        var globalMax = double.NegativeInfinity;
        for (var c = 0; c < sccs.Count; c++)
        {
            var lambdaC = ComputeSccKarpEigenvalue(c, sccs[c], sccOf, matrix, adjStart, adjTo, adjWeight);
            if (lambdaC > globalMax)
                globalMax = lambdaC;
        }

        return new MaxPlus(globalMax);
    }

    /// <summary>
    /// Computes, for each node <c>i</c>, the maximum cycle mean over all cyclic SCCs that can reach
    /// <c>i</c> in <c>G(A)</c> (under Baccelli's convention <c>j → i</c>), or <c>−∞</c> if no circuit
    /// reaches <c>i</c>. Used to cross-check Howard's multichain cycle-time vector on reducible matrices.
    /// </summary>
    internal static double[] SccMaxReachableEigenvalues(MaxPlusMatrix matrix)
    {
        PrecedenceGraph.ValidateSquareNoTop(matrix, nameof(matrix));

        var n = matrix.Rows;
        if (n == 0)
            return Array.Empty<double>();

        PrecedenceGraph.BuildCsrFromMatrix(matrix, out var adjStart, out var adjTo, out var adjWeight);
        var sccs = PrecedenceGraph.ComputeSccsFromCsr(n, adjStart, adjTo);
        var sccCount = sccs.Count;
        var sccOf = BuildNodeToSccMap(n, sccs);

        var sccLambda = new double[sccCount];
        for (var c = 0; c < sccCount; c++)
            sccLambda[c] = ComputeSccKarpEigenvalue(c, sccs[c], sccOf, matrix, adjStart, adjTo, adjWeight);

        // Tarjan emits components in reverse topological order of G(A): for any inter-SCC arc j -> i,
        // sccOf[i] < sccOf[j]. Iterating c from sccCount - 1 down to 0 therefore visits SCCs in
        // topological order so all upstream predecessors j of nodes in component c are already resolved.
        var reachableMax = new double[sccCount];
        var data = matrix._data;

        for (var c = sccCount - 1; c >= 0; c--)
        {
            var best = sccLambda[c];
            var comp = sccs[c];
            for (var idx = 0; idx < comp.Count; idx++)
            {
                var i = comp[idx];
                var rowOffset = i * n;
                for (var j = 0; j < n; j++)
                {
                    if (double.IsNegativeInfinity(data[rowOffset + j]))
                        continue;

                    var predScc = sccOf[j]; // arc j -> i
                    if (predScc != c && reachableMax[predScc] > best)
                        best = reachableMax[predScc];
                }
            }
            reachableMax[c] = best;
        }

        var result = new double[n];
        for (var i = 0; i < n; i++)
        {
            var v = reachableMax[sccOf[i]];
            result[i] = v == 0.0 ? 0.0 : v;
        }
        return result;
    }

    private static int[] BuildNodeToSccMap(int n, IReadOnlyList<IReadOnlyList<int>> sccs)
    {
        var sccOf = new int[n];
        for (var c = 0; c < sccs.Count; c++)
        {
            var comp = sccs[c];
            for (var k = 0; k < comp.Count; k++)
                sccOf[comp[k]] = c;
        }
        return sccOf;
    }

    private static double ComputeSccKarpEigenvalue(
        int sccId,
        IReadOnlyList<int> component,
        int[] sccOf,
        MaxPlusMatrix matrix,
        int[] adjStart,
        int[] adjTo,
        double[] adjWeight)
    {
        var m = component.Count;
        if (m == 1)
        {
            var u = component[0];
            return matrix._data[u * matrix.Rows + u]; // finite self-loop weight or -inf
        }

        // Map global vertex indices in component to local indices 0..m-1.
        var localIndex = new Dictionary<int, int>(m);
        for (var t = 0; t < m; t++)
            localIndex[component[t]] = t;

        // Extract sparse internal arcs (u -> v, w) within this SCC.
        var internalEdges = new List<(int From, int To, double Weight)>();
        for (var localU = 0; localU < m; localU++)
        {
            var u = component[localU];
            var end = adjStart[u + 1];
            for (var ei = adjStart[u]; ei < end; ei++)
            {
                var v = adjTo[ei];
                if (sccOf[v] == sccId)
                    internalEdges.Add((localU, localIndex[v], adjWeight[ei]));
            }
        }

        // First find D_m, then replay D_0 through D_(m-1), reducing the ratios
        // as each prefix becomes available. This retains Karp's full min over k
        // in O(m) DP space, at the cost of a second pass over the internal arcs.
        var current = new WalkWeight[m];
        var next = new WalkWeight[m];
        Array.Fill(current, WalkWeight.Missing);
        current[0] = default;

        void Advance()
        {
            Array.Fill(next, WalkWeight.Missing);
            foreach (var (u, v, w) in internalEdges)
            {
                if (double.IsNegativeInfinity(current[u].Value)) continue;
                var candidate = current[u].Add(w);
                if (candidate.GreaterThan(next[v])) next[v] = candidate;
            }
            (current, next) = (next, current);
        }

        for (var k = 0; k < m; k++) Advance();
        var last = current;
        current = new WalkWeight[m];
        Array.Fill(current, WalkWeight.Missing);
        current[0] = default;
        var minimum = new double[m];
        Array.Fill(minimum, double.PositiveInfinity);
        for (var k = 0; k < m; k++)
        {
            if (k != 0) Advance();
            for (var v = 0; v < m; v++)
            {
                if (double.IsNegativeInfinity(last[v].Value) || double.IsNegativeInfinity(current[v].Value))
                    continue;
                var ratio = last[v].Difference(current[v]) / (m - k);
                if (ratio < minimum[v]) minimum[v] = ratio;
            }
        }

        var maxMean = double.NegativeInfinity;
        foreach (var mean in minimum)
            if (mean < double.PositiveInfinity && mean > maxMean) maxMean = mean;

        return maxMean;
    }
}
