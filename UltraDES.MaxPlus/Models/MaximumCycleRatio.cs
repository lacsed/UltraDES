using System;
using System.Collections.Generic;
using System.Numerics;

namespace UltraDES.MaxPlus.Models;

/// <summary>A directed arc with an additive weight and a non-negative transit time.</summary>
/// <remarks>
/// In the cycle-ratio problem of Lawler (1976), <i>Combinatorial Optimization: Networks and
/// Matroids</i>, the two labels contribute to the numerator and denominator, respectively.
/// </remarks>
public readonly record struct CycleRatioEdge
{
    /// <summary>Creates an arc from one vertex to another.</summary>
    /// <param name="from">Zero-based source vertex.</param>
    /// <param name="to">Zero-based target vertex.</param>
    /// <param name="weight">Finite, possibly signed weight.</param>
    /// <param name="transitTime">Finite, non-negative contribution to the denominator.</param>
    /// <remarks>Labels are validated by <see cref="MaximumCycleRatio.Compute"/>; see Lawler (1976).</remarks>
    public CycleRatioEdge(int from, int to, double weight, double transitTime)
    {
        From = from;
        To = to;
        Weight = weight;
        TransitTime = transitTime;
    }

    /// <summary>Gets the source vertex.</summary>
    /// <value>The zero-based upstream index.</value>
    /// <remarks>Arc orientation follows Baccelli et al. (1992), <i>Synchronization and Linearity</i>, §3.2.</remarks>
    public int From { get; }

    /// <summary>Gets the target vertex.</summary>
    /// <value>The zero-based downstream index.</value>
    /// <remarks>Arc orientation follows Baccelli et al. (1992), §3.2.</remarks>
    public int To { get; }

    /// <summary>Gets the numerator contribution.</summary>
    /// <value>The arc weight, or place holding time for an event graph.</value>
    /// <remarks>See Baccelli et al. (1992), §2.5.</remarks>
    public double Weight { get; }

    /// <summary>Gets the denominator contribution.</summary>
    /// <value>The transit time, or initial token count for an event graph.</value>
    /// <remarks>Individual places may be unmarked; see Baccelli et al. (1992), §2.5.</remarks>
    public double TransitTime { get; }
}

/// <summary>The maximum cycle ratio and one directed circuit attaining it.</summary>
/// <remarks>
/// The witness uses original arcs, including parallel arcs, in traversal order. See Lawler (1976)
/// and Dasdan and Gupta (1998), “Faster maximum and minimum mean cycle algorithms for system
/// performance analysis”, <i>IEEE TCAD</i> 17(10).
/// </remarks>
public sealed class MaximumCycleRatioResult
{
    internal MaximumCycleRatioResult(double ratio, CycleRatioEdge[] cycle, int[] indices)
    {
        Ratio = ratio;
        CriticalCycle = Array.AsReadOnly(cycle);
        CriticalEdgeIndices = Array.AsReadOnly(indices);
    }

    /// <summary>Gets the maximum of total weight divided by total transit time.</summary>
    /// <value>Positive infinity for an unbounded ratio, negative infinity if no circuit contributes.</value>
    /// <remarks>Zero-transit circuits of non-positive weight impose no bound (Lawler 1976).</remarks>
    public double Ratio { get; }

    /// <summary>Gets the ratio as a max-plus scalar.</summary>
    /// <value>The cycle time, including <see cref="MaxPlus.Epsilon"/> and <see cref="MaxPlus.Top"/>.</value>
    /// <remarks>See Baccelli et al. (1992), §3.7.</remarks>
    public MaxPlus CycleTime => new(Ratio);

    /// <summary>Gets a simple critical circuit, including its closing arc.</summary>
    /// <value>Consecutive arcs in forward order, or an empty list if no circuit contributes.</value>
    /// <remarks>For a TEG, endpoints index <see cref="TimedEventGraph.Transitions"/> (Baccelli et al. 1992, §2.5).</remarks>
    public IReadOnlyList<CycleRatioEdge> CriticalCycle { get; }

    /// <summary>Gets the input position of each arc in <see cref="CriticalCycle"/>.</summary>
    /// <value>Zero-based indices into the supplied edge list or the original <see cref="TimedEventGraph.Places"/>.</value>
    /// <remarks>Distinct places can join the same transitions; see Baccelli et al. (1992), §2.5.</remarks>
    public IReadOnlyList<int> CriticalEdgeIndices { get; }
}

/// <summary>Computes maximum cycle ratios directly on weighted digraphs and timed event graphs.</summary>
/// <remarks>
/// Uses Lawler's (1976) parametric cycle criterion with Howard-style policy improvement on
/// incoming arcs. See Cochet-Terrasson, Cohen, Gaubert, McGettrick and Quadrat (1998),
/// “Numerical computation of spectral elements in max-plus algebra”, <i>IFAC SSC</i>, and
/// Dasdan and Gupta (1998), <i>IEEE TCAD</i> 17(10). No token-expanded matrix is formed.
/// </remarks>
public static class MaximumCycleRatio
{
    /// <summary>Maximizes the ratio of weight to transit time over directed circuits.</summary>
    /// <param name="vertexCount">Number of vertices, numbered from zero; isolated vertices are allowed.</param>
    /// <param name="edges">Directed arcs with finite weights and finite non-negative transit times.</param>
    /// <param name="tolerance">Finite non-negative bias improvement threshold, followed by exact refinement.</param>
    /// <returns>
    /// A maximizing circuit and its ratio. A positive-weight zero-transit circuit gives +∞;
    /// other zero-transit circuits are ignored. The empty maximum is −∞.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="edges"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Invalid vertex count, endpoint, label or tolerance.</exception>
    /// <remarks>
    /// For a trial ratio <c>p/q</c>, a circuit improves it precisely when its total reduced
    /// weight <c>q w − p t</c> is positive (Lawler 1976). Policy evaluation and improvement use
    /// linear storage in vertices and arcs. Binary floating-point labels are scaled to integers
    /// so that neither rounding nor the initial tolerance can mask a strict improvement.
    /// </remarks>
    public static MaximumCycleRatioResult Compute(int vertexCount, IReadOnlyList<CycleRatioEdge> edges,
        double tolerance = MaxPlusTolerance.Default)
    {
        if (vertexCount < 0) throw new ArgumentOutOfRangeException(nameof(vertexCount));
        if (edges is null) throw new ArgumentNullException(nameof(edges));
        MaxPlusTolerance.Validate(tolerance);

        var arcs = new (int From, int To, double Weight)[edges.Count];
        for (var i = 0; i < edges.Count; i++)
        {
            var e = edges[i];
            if ((uint)e.From >= (uint)vertexCount || (uint)e.To >= (uint)vertexCount)
                throw new ArgumentOutOfRangeException(nameof(edges), $"Edge {i} has an invalid endpoint.");
            if (double.IsNaN(e.Weight) || double.IsInfinity(e.Weight) ||
                double.IsNaN(e.TransitTime) || double.IsInfinity(e.TransitTime) || e.TransitTime < 0)
                throw new ArgumentOutOfRangeException(nameof(edges),
                    $"Edge {i} requires finite labels and a non-negative transit time.");
            arcs[i] = (e.From, e.To, e.Weight);
        }

        // No inter-component edge can occur in a circuit. In particular, long acyclic
        // chains need no policy improvements and cannot influence the numerical scale.
        var components = new PrecedenceGraph(vertexCount, arcs).StronglyConnectedComponents();
        var componentOf = new int[vertexCount];
        for (var c = 0; c < components.Count; c++)
            foreach (var v in components[c]) componentOf[v] = c;

        var internalEdges = new List<int>();
        var shift = 0;
        for (var i = 0; i < edges.Count; i++)
        {
            var e = edges[i];
            if (componentOf[e.From] != componentOf[e.To]) continue;
            internalEdges.Add(i);
            shift = Math.Max(shift, -Split(e.Weight).Exponent);
            shift = Math.Max(shift, -Split(e.TransitTime).Exponent);
        }

        if (internalEdges.Count == 0)
            return new MaximumCycleRatioResult(double.NegativeInfinity, Array.Empty<CycleRatioEdge>(), Array.Empty<int>());

        return Solve(vertexCount, edges, internalEdges, shift, tolerance);
    }

    /// <summary>Computes a TEG's cycle ratio and identifies the critical places directly.</summary>
    /// <param name="teg">The timed event graph, with optional external inputs and outputs.</param>
    /// <param name="tolerance">Finite non-negative bias improvement threshold before exact refinement.</param>
    /// <returns>The maximum holding time per token and the corresponding circuit of places.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="teg"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tolerance"/> is negative or non-finite.</exception>
    /// <remarks>
    /// Input transitions have no incoming places and cannot lie on a circuit. Each internal
    /// place contributes its holding time and marking (Baccelli et al. 1992, §§2.5 and 3.7).
    /// </remarks>
    public static MaximumCycleRatioResult ComputeMaximumCycleRatio(this TimedEventGraph teg,
        double tolerance = MaxPlusTolerance.Default)
    {
        if (teg is null) throw new ArgumentNullException(nameof(teg));
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < teg.Transitions.Count; i++) index.Add(teg.Transitions[i], i);
        foreach (var input in teg.Inputs) index.Add(input, index.Count);

        // Keep input places in their original slots; SCC filtering discards them.
        var edges = new CycleRatioEdge[teg.Places.Count];
        for (var i = 0; i < edges.Length; i++)
        {
            var p = teg.Places[i];
            edges[i] = new CycleRatioEdge(index[p.From], index[p.To], p.HoldingTime, p.InitialTokens);
        }
        return Compute(index.Count, edges, tolerance);
    }

    /// <summary>Computes the cycle time without constructing the augmented first-order system.</summary>
    /// <param name="teg">The timed event graph whose cycle time is computed.</param>
    /// <param name="tolerance">Finite non-negative bias improvement threshold before exact refinement.</param>
    /// <returns>
    /// The maximum holding time per token, <see cref="MaxPlus.Epsilon"/> if no circuit contributes,
    /// or <see cref="MaxPlus.Top"/> for a positive-time circuit without tokens.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="teg"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tolerance"/> is negative or non-finite.</exception>
    /// <remarks>
    /// On live graphs this equals <see cref="TimedEventGraph.CycleTime"/> (Baccelli et al. 1992,
    /// §3.7). The ratio convention for unmarked circuits is not a liveness test.
    /// </remarks>
    public static MaxPlus CycleTimeDirect(this TimedEventGraph teg, double tolerance = MaxPlusTolerance.Default)
        => teg.ComputeMaximumCycleRatio(tolerance).CycleTime;

    private static MaximumCycleRatioResult Solve(int n, IReadOnlyList<CycleRatioEdge> edges,
        List<int> indices, int shift, double tolerance)
    {
        var weight = new BigInteger[indices.Count];
        var time = new BigInteger[indices.Count];
        var reduced = new BigInteger[indices.Count];
        var policy = new int[n];
        Array.Fill(policy, -1);
        var minWeight = BigInteger.Zero;
        for (var i = 0; i < indices.Count; i++)
        {
            var edge = edges[indices[i]];
            weight[i] = Scale(edge.Weight, shift);
            time[i] = Scale(edge.TransitTime, shift);
            minWeight = BigInteger.Min(minWeight, weight[i]);
            // Seed even zero-label arcs so a long unmarked chain is evaluated in
            // one traversal instead of propagating an improvement one arc at a time.
            if (policy[edge.To] < 0) policy[edge.To] = i;
        }

        // A simple circuit has at most n arcs and any positive scaled transit is at
        // least one. This strict lower bound also admits all-negative optima.
        var p = n * minWeight - 1;
        var q = BigInteger.One;
        var witness = Array.Empty<int>();
        var order = new int[n];
        var position = new int[n];
        var bias = new BigInteger[n];
        var best = new BigInteger[n];
        var (mantissa, exponent) = Split(tolerance);
        var threshold = BigInteger.Zero;
        var initial = true;

        while (true)
        {
            var cycles = CutCycles(edges, indices, policy, order, position);
            if (initial || cycles.Count != 0)
            {
                // After the seed policy, each new circuit contains a strict improvement
                // and otherwise tight or improving arcs. Its reduced sum is positive.
                foreach (var cycle in cycles)
                {
                    var w = BigInteger.Zero;
                    var t = BigInteger.Zero;
                    foreach (var i in cycle)
                    {
                        w += weight[i];
                        t += time[i];
                    }
                    if (w * q <= p * t) continue;
                    if (t.IsZero) return Result(double.PositiveInfinity, cycle);
                    p = w;
                    q = t;
                    witness = cycle;
                }
                for (var i = 0; i < indices.Count; i++) reduced[i] = q * weight[i] - p * time[i];
                threshold = (q * mantissa) << (shift + exponent);
                initial = false;
            }

            // Retain the forest across ratio changes and evaluate it at the new parameter.
            foreach (var v in order)
            {
                var i = policy[v];
                bias[v] = i < 0 ? BigInteger.Zero : bias[edges[indices[i]].From] + reduced[i];
            }

            // Simultaneous strict improvements either form a cycle or increase
            // forest biases monotonically. There are only finitely many policies.
            Array.Copy(bias, best, n);
            var changed = false;
            for (var i = 0; i < indices.Count; i++)
            {
                var e = edges[indices[i]];
                var score = bias[e.From] + reduced[i];
                if (score <= best[e.To] || score - bias[e.To] <= threshold) continue;
                best[e.To] = score;
                policy[e.To] = i;
                changed = true;
            }
            if (changed) continue;
            if (!threshold.IsZero)
            {
                threshold = BigInteger.Zero;
                continue;
            }

            // Every reduced weight is now bounded by the corresponding bias
            // difference. Summing around any circuit certifies optimality.
            return Result(witness.Length == 0 ? double.NegativeInfinity : Quotient(p, q), witness);
        }

        MaximumCycleRatioResult Result(double ratio, int[] cycle)
        {
            var original = Array.ConvertAll(cycle, i => indices[i]);
            return new MaximumCycleRatioResult(ratio, Array.ConvertAll(original, i => edges[i]), original);
        }
    }

    // Follow predecessors iteratively. Cutting the last visited vertex's incoming
    // arc leaves a forest; reversing each walk puts parents before their children.
    private static List<int[]> CutCycles(IReadOnlyList<CycleRatioEdge> edges, List<int> indices,
        int[] policy, int[] order, int[] position)
    {
        var cycles = new List<int[]>();
        Array.Fill(position, -1);
        var count = 0;
        for (var start = 0; start < policy.Length; start++)
        {
            if (position[start] >= 0) continue;
            var first = count;
            var v = start;
            while (v >= 0 && position[v] < 0)
            {
                position[v] = count;
                order[count++] = v;
                var i = policy[v];
                v = i < 0 ? -1 : edges[indices[i]].From;
            }
            if (v >= 0 && position[v] >= first)
            {
                var cycle = new int[count - position[v]];
                for (var j = 0; j < cycle.Length; j++) cycle[j] = policy[order[count - 1 - j]];
                cycles.Add(cycle);
                policy[order[count - 1]] = -1;
            }
            Array.Reverse(order, first, count - first);
        }
        return cycles;
    }

    // Exact binary decomposition: value = mantissa * 2^exponent. Discard trailing
    // fractional zeros so integer-valued TEGs need no scaling at all.
    private static (long Mantissa, int Exponent) Split(double value)
    {
        if (value == 0) return (0, 0);
        var bits = BitConverter.DoubleToInt64Bits(value);
        var biased = (int)((bits >> 52) & 0x7ff);
        var mantissa = bits & ((1L << 52) - 1);
        if (biased != 0) mantissa |= 1L << 52;
        var exponent = Math.Max(1, biased) - 1075;
        while (exponent < 0 && (mantissa & 1) == 0)
        {
            mantissa >>= 1;
            exponent++;
        }
        return (value < 0 ? -mantissa : mantissa, exponent);
    }

    private static BigInteger Scale(double value, int shift)
    {
        var (mantissa, exponent) = Split(value);
        return new BigInteger(mantissa) << (exponent + shift);
    }

    // Round the quotient only once, even when neither scaled total fits in a double.
    private static double Quotient(BigInteger numerator, BigInteger denominator)
    {
        if (numerator.IsZero) return 0;
        var magnitude = BigInteger.Abs(numerator);
        var exponent = BitLength(magnitude) - BitLength(denominator);
        if ((magnitude << Math.Max(0, -exponent)) < (denominator << Math.Max(0, exponent))) exponent--;
        if (exponent > 1023) return numerator.Sign * double.PositiveInfinity;

        var unit = Math.Max(-1074, exponent - 52);
        if (unit < 0) magnitude <<= -unit;
        else denominator <<= unit;
        var rounded = BigInteger.DivRem(magnitude, denominator, out var remainder);
        var comparison = (remainder * 2).CompareTo(denominator);
        if (comparison > 0 || (comparison == 0 && !rounded.IsEven)) rounded++;
        return numerator.Sign * (double)rounded * Math.Pow(2.0, unit);
    }

    private static int BitLength(BigInteger positive)
    {
        var bytes = positive.ToByteArray();
        var bits = (bytes.Length - 1) * 8;
        for (var high = bytes[bytes.Length - 1]; high != 0; high >>= 1) bits++;
        return bits;
    }
}
