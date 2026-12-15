using System;
using System.Collections.Generic;

namespace UltraDES.MaxPlus;

/// <summary>
/// Represents the weighted precedence graph <c>G(A) = (V, E)</c> associated with a square max-plus
/// matrix <c>A ∈ ℝmax^(n×n)</c>.
/// </summary>
/// <param name="NodeCount">The number of vertices <c>n = |V|</c> (indexed <c>0</c> through <c>n - 1</c>).</param>
/// <param name="Arcs">
/// The directed weighted arcs <c>(From, To, Weight)</c>. Under Baccelli's convention, an entry
/// <c>A[i, j] ≠ ε</c> defines an arc <c>j → i</c> of weight <c>A[i, j]</c> (so <c>From = j</c> and
/// <c>To = i</c>), meaning that <c>x_i(k + 1)</c> depends on <c>x_j(k)</c>.
/// </param>
/// <remarks>
/// <para>
/// <b>Baccelli convention:</b> throughout UltraDES.MaxPlus, a finite entry <c>A[i, j] ≠ ε</c>
/// induces an arc <c>j → i</c> of weight <c>A[i, j]</c> in <c>G(A)</c>, matching the recurrence
/// <c>x_i(k + 1) = ⊕_j (A[i, j] ⊗ x_j(k))</c> (note that Butkovič 2010 uses the transposed
/// orientation <c>i → j</c>).
/// </para>
/// <para>
/// See Baccelli, Cohen, Olsder and Quadrat (1992), <i>Synchronization and Linearity</i>, Wiley,
/// Section 3.2 and Section 3.7; Heidergott, Olsder and van der Woude (2006), <i>Max Plus at Work</i>,
/// Princeton University Press, Chapter 2; Butkovič (2010), <i>Max-linear Systems: Theory and
/// Algorithms</i>, Springer, Chapter 1.
/// </para>
/// </remarks>
public sealed record PrecedenceGraph(int NodeCount, IReadOnlyList<(int From, int To, double Weight)> Arcs)
{
    /// <summary>
    /// Constructs the precedence graph <c>G(A)</c> of a square max-plus matrix <paramref name="matrix"/>
    /// with finite or <c>ε</c> entries.
    /// </summary>
    /// <param name="matrix">
    /// A square <see cref="MaxPlusMatrix"/> containing no <see cref="MaxPlus.Top"/> (<c>+∞</c>) entries.
    /// </param>
    /// <returns>
    /// A <see cref="PrecedenceGraph"/> with <see cref="NodeCount"/> equal to <c>matrix.Rows</c> and one
    /// arc <c>(From: j, To: i, Weight: A[i, j].Value)</c> for every finite entry <c>A[i, j]</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="matrix"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="matrix"/> is not square, or contains a <see cref="MaxPlus.Top"/> (<c>+∞</c>) entry.
    /// </exception>
    /// <remarks>
    /// Uses Baccelli's convention: <c>A[i, j] ≠ ε</c> produces an arc <c>j → i</c> of weight
    /// <c>A[i, j]</c>, reflecting the dependence of <c>x_i(k + 1)</c> on <c>x_j(k)</c>.
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2; Heidergott, Olsder and van der
    /// Woude (2006), Section 2.1.
    /// </remarks>
    public static PrecedenceGraph Of(MaxPlusMatrix matrix)
    {
        ValidateSquareNoTop(matrix, nameof(matrix));

        var n = matrix.Rows;
        var data = matrix._data;
        var arcs = new List<(int From, int To, double Weight)>();

        for (var i = 0; i < n; i++)
        {
            var rowOffset = i * n;
            for (var j = 0; j < n; j++)
            {
                var w = data[rowOffset + j];
                if (!double.IsNegativeInfinity(w))
                {
                    // Baccelli convention: A[i, j] != ε is arc j -> i (x_i(k+1) depends on x_j(k)).
                    arcs.Add((j, i, w));
                }
            }
        }

        return new PrecedenceGraph(n, arcs.AsReadOnly());
    }

    /// <summary>
    /// Computes the strongly connected components (SCCs) of this precedence graph using an iterative
    /// implementation of Tarjan's linear-time algorithm.
    /// </summary>
    /// <returns>
    /// A read-only list of strongly connected components, where each component is a read-only list of
    /// vertex indices sorted in ascending order. Components are returned in reverse topological order
    /// of the condensation DAG (for every inter-component arc <c>u → v</c>, the component of <c>v</c>
    /// precedes the component of <c>u</c>).
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <see cref="NodeCount"/> is negative, or an arc endpoint is outside <c>[0, NodeCount - 1]</c>.
    /// </exception>
    /// <exception cref="ArgumentNullException"><see cref="Arcs"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// <para>
    /// Runs in <c>O(|V| + |E|)</c> time and space without recursion, preventing stack overflows on large
    /// graphs. Under Baccelli's convention (<c>A[i, j] ≠ ε</c> is arc <c>j → i</c>), strongly connected
    /// components correspond to communication classes of the discrete-event system.
    /// </para>
    /// <para>
    /// See Tarjan (1972), "Depth-first search and linear graph algorithms", <i>SIAM Journal on Computing</i>
    /// 1(2):146–160; Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2; Heidergott, Olsder and
    /// van der Woude (2006), Section 2.1.
    /// </para>
    /// </remarks>
    public IReadOnlyList<IReadOnlyList<int>> StronglyConnectedComponents()
    {
        ValidateGraphState();

        if (NodeCount == 0)
            return Array.Empty<IReadOnlyList<int>>();

        BuildCsrAdjacency(NodeCount, Arcs, out var adjStart, out var adjTo);
        return ComputeSccsFromCsr(NodeCount, adjStart, adjTo);
    }

    /// <summary>
    /// Gets a value indicating whether this precedence graph is strongly connected (equivalently,
    /// whether the underlying matrix is irreducible in max-plus algebra).
    /// </summary>
    /// <value>
    /// <see langword="false"/> if <see cref="NodeCount"/> is <c>0</c>; for <see cref="NodeCount"/>
    /// equal to <c>1</c>, <see langword="true"/> if and only if a self-loop <c>0 → 0</c> is present;
    /// for <see cref="NodeCount"/> <c>≥ 2</c>, <see langword="true"/> if and only if the graph has
    /// exactly one strongly connected component.
    /// </value>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <see cref="NodeCount"/> is negative, or an arc endpoint is outside <c>[0, NodeCount - 1]</c>.
    /// </exception>
    /// <exception cref="ArgumentNullException"><see cref="Arcs"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// <para>
    /// <b>Single-node convention (<c>NodeCount == 1</c>):</b> in max-plus spectral theory, a <c>1×1</c>
    /// matrix <c>[ε]</c> has no arc <c>0 → 0</c> and no finite eigenvalue, so it is reducible (not
    /// strongly connected), whereas <c>[a]</c> with finite <c>a</c> has the self-loop <c>0 → 0</c> and
    /// is irreducible (strongly connected). For <c>NodeCount ≥ 2</c>, having a single SCC implies a
    /// non-empty directed path between every ordered pair of vertices (including closed walks).
    /// </para>
    /// <para>
    /// Under Baccelli's convention, arc <c>j → i</c> corresponds to <c>A[i, j] ≠ ε</c>.
    /// See Baccelli, Cohen, Olsder and Quadrat (1992), Section 3.2 and Theorem 3.23; Heidergott,
    /// Olsder and van der Woude (2006), Definition 2.6; Butkovič (2010), Section 1.5.
    /// </para>
    /// </remarks>
    public bool IsStronglyConnected
    {
        get
        {
            ValidateGraphState();

            if (NodeCount == 0)
                return false;

            if (NodeCount == 1)
            {
                for (var i = 0; i < Arcs.Count; i++)
                {
                    if (Arcs[i].From == 0 && Arcs[i].To == 0)
                        return true;
                }
                return false;
            }

            return StronglyConnectedComponents().Count == 1;
        }
    }

    private void ValidateGraphState()
    {
        if (NodeCount < 0)
            throw new ArgumentOutOfRangeException(nameof(NodeCount), NodeCount, "NodeCount must be non-negative.");
        if (Arcs is null)
            throw new ArgumentNullException(nameof(Arcs));

        for (var i = 0; i < Arcs.Count; i++)
        {
            var arc = Arcs[i];
            if ((uint)arc.From >= (uint)NodeCount)
                throw new ArgumentOutOfRangeException(nameof(Arcs), arc.From, $"Arc {i} source {arc.From} is outside [0, {NodeCount - 1}].");
            if ((uint)arc.To >= (uint)NodeCount)
                throw new ArgumentOutOfRangeException(nameof(Arcs), arc.To, $"Arc {i} target {arc.To} is outside [0, {NodeCount - 1}].");
        }
    }

    /// <summary>
    /// Validates that <paramref name="matrix"/> is non-null, square, and contains no <c>⊤</c> (<c>+∞</c>) entries.
    /// </summary>
    internal static void ValidateSquareNoTop(MaxPlusMatrix matrix, string paramName)
    {
        if (matrix is null)
            throw new ArgumentNullException(paramName);
        if (!matrix.IsSquare)
            throw new ArgumentException($"Matrix must be square (got {matrix.Rows}x{matrix.Columns}).", paramName);

        var n = matrix.Rows;
        var data = matrix._data;
        for (var idx = 0; idx < data.Length; idx++)
        {
            if (double.IsPositiveInfinity(data[idx]))
            {
                var r = idx / n;
                var c = idx % n;
                throw new ArgumentException(
                    $"Matrix contains Top (+∞) at ({r}, {c}), which is not supported for spectral and precedence graph analysis.",
                    paramName);
            }
        }
    }

    /// <summary>
    /// Builds CSR outgoing adjacency arrays (<c>From → To</c>) from a square matrix using Baccelli's convention
    /// (<c>A[i, j] ≠ ε</c> is arc <c>j → i</c>).
    /// </summary>
    internal static void BuildCsrFromMatrix(
        MaxPlusMatrix matrix,
        out int[] adjStart,
        out int[] adjTo,
        out double[] adjWeight)
    {
        var n = matrix.Rows;
        var data = matrix._data;
        var outDeg = new int[n];
        var edgeCount = 0;

        for (var i = 0; i < n; i++)
        {
            var rowOffset = i * n;
            for (var j = 0; j < n; j++)
            {
                if (!double.IsNegativeInfinity(data[rowOffset + j]))
                {
                    outDeg[j]++; // arc j -> i
                    edgeCount++;
                }
            }
        }

        adjStart = new int[n + 1];
        for (var u = 0; u < n; u++)
            adjStart[u + 1] = adjStart[u] + outDeg[u];

        adjTo = new int[edgeCount];
        adjWeight = new double[edgeCount];
        var cursor = new int[n];
        Array.Copy(adjStart, cursor, n);

        for (var i = 0; i < n; i++)
        {
            var rowOffset = i * n;
            for (var j = 0; j < n; j++)
            {
                var w = data[rowOffset + j];
                if (!double.IsNegativeInfinity(w))
                {
                    var pos = cursor[j]++;
                    adjTo[pos] = i; // arc j -> i
                    adjWeight[pos] = w;
                }
            }
        }
    }

    private static void BuildCsrAdjacency(
        int nodeCount,
        IReadOnlyList<(int From, int To, double Weight)> arcs,
        out int[] adjStart,
        out int[] adjTo)
    {
        var outDeg = new int[nodeCount];
        for (var i = 0; i < arcs.Count; i++)
            outDeg[arcs[i].From]++;

        adjStart = new int[nodeCount + 1];
        for (var u = 0; u < nodeCount; u++)
            adjStart[u + 1] = adjStart[u] + outDeg[u];

        adjTo = new int[arcs.Count];
        var cursor = new int[nodeCount];
        Array.Copy(adjStart, cursor, nodeCount);

        for (var i = 0; i < arcs.Count; i++)
        {
            var arc = arcs[i];
            adjTo[cursor[arc.From]++] = arc.To;
        }
    }

    /// <summary>
    /// Iterative Tarjan's SCC algorithm on CSR adjacency (<c>adjStart[u]..adjStart[u + 1]</c>).
    /// Emits components in reverse topological order of the condensation DAG, each sorted ascending.
    /// </summary>
    internal static IReadOnlyList<IReadOnlyList<int>> ComputeSccsFromCsr(int nodeCount, int[] adjStart, int[] adjTo)
    {
        if (nodeCount == 0)
            return Array.Empty<IReadOnlyList<int>>();

        var index = new int[nodeCount];
        Array.Fill(index, -1);
        var lowlink = new int[nodeCount];
        var onStack = new bool[nodeCount];

        var sccStack = new int[nodeCount];
        var sccTop = 0;

        // Explicit DFS call stack (each vertex enters at most once, so capacity nodeCount suffices).
        var callNode = new int[nodeCount];
        var callEdge = new int[nodeCount];
        var callTop = 0;

        var currentIndex = 0;
        var components = new List<IReadOnlyList<int>>();

        for (var start = 0; start < nodeCount; start++)
        {
            if (index[start] != -1)
                continue;

            index[start] = lowlink[start] = currentIndex++;
            sccStack[sccTop++] = start;
            onStack[start] = true;

            callNode[callTop] = start;
            callEdge[callTop] = adjStart[start];
            callTop++;

            while (callTop > 0)
            {
                var u = callNode[callTop - 1];
                var ei = callEdge[callTop - 1];

                if (ei < adjStart[u + 1])
                {
                    callEdge[callTop - 1] = ei + 1;
                    var v = adjTo[ei];

                    if (index[v] == -1)
                    {
                        index[v] = lowlink[v] = currentIndex++;
                        sccStack[sccTop++] = v;
                        onStack[v] = true;

                        callNode[callTop] = v;
                        callEdge[callTop] = adjStart[v];
                        callTop++;
                    }
                    else if (onStack[v])
                    {
                        if (index[v] < lowlink[u])
                            lowlink[u] = index[v];
                    }
                }
                else
                {
                    callTop--;

                    if (lowlink[u] == index[u])
                    {
                        var comp = new List<int>();
                        int w;
                        do
                        {
                            w = sccStack[--sccTop];
                            onStack[w] = false;
                            comp.Add(w);
                        } while (w != u);

                        comp.Sort();
                        components.Add(comp.AsReadOnly());
                    }

                    if (callTop > 0)
                    {
                        var parent = callNode[callTop - 1];
                        if (lowlink[u] < lowlink[parent])
                            lowlink[parent] = lowlink[u];
                    }
                }
            }
        }

        return components.AsReadOnly();
    }
}
