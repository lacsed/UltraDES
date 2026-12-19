using System;
using System.Collections.Generic;
#if NET8_0_OR_GREATER
using System.Runtime.InteropServices;
#endif

namespace UltraDES.Symbolic;

/// <summary>
/// DSM-based BDD variable ordering heuristics (Weighted Cuthill-McKee, Sloan, and DCSH) and
/// Weighted Event Span (WES) evaluation over automata, following Thuijsman, Hendriks and Reniers (2024).
/// </summary>
internal static class SymbolicVariableOrdering
{
    private const int SloanW1 = 1;
    private const int SloanW2 = 2;

    private const byte StatusInactive = 0;
    private const byte StatusPreactive = 1;
    private const byte StatusActive = 2;
    private const byte StatusPostactive = 3;

    /// <summary>
    /// Computes the automaton BDD variable order, concrete order used, and its Weighted Event Span.
    /// </summary>
    /// <param name="automatonCount">Total number of automata (plants followed by specifications).</param>
    /// <param name="eventAutomata">For each event, the array of distinct automaton indices having that event in their alphabet.</param>
    /// <param name="requestedOrder">The requested ordering strategy.</param>
    /// <returns>
    /// A tuple containing the automaton order (<c>Order[pos]</c> is the automaton placed at BDD position <c>pos</c>),
    /// the concrete <see cref="SymbolicVariableOrder"/> chosen (never <see cref="SymbolicVariableOrder.Dcsh"/>),
    /// and its Weighted Event Span.
    /// </returns>
    public static (int[] Order, SymbolicVariableOrder OrderUsed, double WeightedEventSpan) ComputeOrder(
        int automatonCount,
        int[][] eventAutomata,
        SymbolicVariableOrder requestedOrder)
    {
        if (automatonCount == 0)
        {
            var concrete = requestedOrder == SymbolicVariableOrder.Dcsh
                ? SymbolicVariableOrder.WeightedCuthillMcKee
                : requestedOrder;
            return (Array.Empty<int>(), concrete, 0.0);
        }

        switch (requestedOrder)
        {
            case SymbolicVariableOrder.Natural:
            {
                var order = CreateNaturalOrder(automatonCount);
                return (order, SymbolicVariableOrder.Natural, ComputeWeightedEventSpan(order, eventAutomata));
            }
            case SymbolicVariableOrder.ReverseNatural:
            {
                var order = ReverseCopy(CreateNaturalOrder(automatonCount));
                return (order, SymbolicVariableOrder.ReverseNatural, ComputeWeightedEventSpan(order, eventAutomata));
            }
            case SymbolicVariableOrder.WeightedCuthillMcKee:
            {
                BuildGraph(automatonCount, eventAutomata, out var ndsm, out var neighbors, out var degrees, out var components);
                var order = ComputeWeightedCuthillMcKee(automatonCount, ndsm, neighbors, degrees, components);
                return (order, SymbolicVariableOrder.WeightedCuthillMcKee, ComputeWeightedEventSpan(order, eventAutomata));
            }
            case SymbolicVariableOrder.ReverseWeightedCuthillMcKee:
            {
                BuildGraph(automatonCount, eventAutomata, out var ndsm, out var neighbors, out var degrees, out var components);
                var order = ReverseCopy(ComputeWeightedCuthillMcKee(automatonCount, ndsm, neighbors, degrees, components));
                return (order, SymbolicVariableOrder.ReverseWeightedCuthillMcKee, ComputeWeightedEventSpan(order, eventAutomata));
            }
            case SymbolicVariableOrder.Sloan:
            {
                BuildGraph(automatonCount, eventAutomata, out _, out var neighbors, out var degrees, out var components);
                var order = ComputeSloan(automatonCount, neighbors, degrees, components);
                return (order, SymbolicVariableOrder.Sloan, ComputeWeightedEventSpan(order, eventAutomata));
            }
            case SymbolicVariableOrder.ReverseSloan:
            {
                BuildGraph(automatonCount, eventAutomata, out _, out var neighbors, out var degrees, out var components);
                var order = ReverseCopy(ComputeSloan(automatonCount, neighbors, degrees, components));
                return (order, SymbolicVariableOrder.ReverseSloan, ComputeWeightedEventSpan(order, eventAutomata));
            }
            case SymbolicVariableOrder.Dcsh:
            {
                BuildGraph(automatonCount, eventAutomata, out var ndsm, out var neighbors, out var degrees, out var components);

                var wcm = ComputeWeightedCuthillMcKee(automatonCount, ndsm, neighbors, degrees, components);
                var rwcm = ReverseCopy(wcm);
                var sloan = ComputeSloan(automatonCount, neighbors, degrees, components);
                var rsloan = ReverseCopy(sloan);

                var bestOrder = wcm;
                var bestKind = SymbolicVariableOrder.WeightedCuthillMcKee;
                var bestWes = ComputeWeightedEventSpan(wcm, eventAutomata);

                var rwcmWes = ComputeWeightedEventSpan(rwcm, eventAutomata);
                if (rwcmWes < bestWes)
                {
                    bestOrder = rwcm;
                    bestKind = SymbolicVariableOrder.ReverseWeightedCuthillMcKee;
                    bestWes = rwcmWes;
                }

                var sloanWes = ComputeWeightedEventSpan(sloan, eventAutomata);
                if (sloanWes < bestWes)
                {
                    bestOrder = sloan;
                    bestKind = SymbolicVariableOrder.Sloan;
                    bestWes = sloanWes;
                }

                var rsloanWes = ComputeWeightedEventSpan(rsloan, eventAutomata);
                if (rsloanWes < bestWes)
                {
                    bestOrder = rsloan;
                    bestKind = SymbolicVariableOrder.ReverseSloan;
                    bestWes = rsloanWes;
                }

                return (bestOrder, bestKind, bestWes);
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(requestedOrder), requestedOrder, "Unsupported variable order.");
        }
    }

    /// <summary>
    /// Computes the Weighted Event Span (Eq. 5 of Thuijsman, Hendriks and Reniers, 2024) for a given automaton order
    /// with positions <c>0 .. |X| - 1</c>.
    /// </summary>
    public static double ComputeWeightedEventSpan(int[] order, int[][] eventAutomata)
    {
        var n = order.Length;
        if (n == 0 || eventAutomata.Length == 0) return 0.0;

        var nonEmptyEvents = 0;
        for (var e = 0; e < eventAutomata.Length; e++)
            if (eventAutomata[e].Length > 0) nonEmptyEvents++;

        if (nonEmptyEvents == 0) return 0.0;

        var posOf = new int[n];
        for (var pos = 0; pos < n; pos++) posOf[order[pos]] = pos;

        var invN = 1.0 / n;
        var invNE = 1.0 / ((double)n * nonEmptyEvents);
        var wes = 0.0;

        for (var e = 0; e < eventAutomata.Length; e++)
        {
            var auts = eventAutomata[e];
            if (auts.Length == 0) continue;

            var xh = int.MaxValue;
            var xl = int.MinValue;
            for (var i = 0; i < auts.Length; i++)
            {
                var p = posOf[auts[i]];
                if (p < xh) xh = p;
                if (p > xl) xl = p;
            }

            wes += (2.0 * xl * invN) * ((xl - xh + 1) * invNE);
        }

        return wes;
    }

    private static int[] CreateNaturalOrder(int n)
    {
        var order = new int[n];
        for (var i = 0; i < n; i++) order[i] = i;
        return order;
    }

    private static int[] ReverseCopy(int[] order)
    {
        var n = order.Length;
        var rev = new int[n];
        for (var i = 0; i < n; i++) rev[i] = order[n - 1 - i];
        return rev;
    }

    /// <summary>
    /// Builds the Numerical Design Structure Matrix (NDSM), the unweighted adjacency graph,
    /// vertex degrees, and connected components sorted by descending size (isolated nodes last,
    /// ties broken by ascending smallest automaton index).
    /// </summary>
    private static void BuildGraph(
        int n,
        int[][] eventAutomata,
        out Dictionary<int, int>[] ndsm,
        out int[][] neighbors,
        out int[] degrees,
        out List<int[]> components)
    {
        static void Increment(Dictionary<int, int> row, int vertex)
        {
#if NET8_0_OR_GREATER
            CollectionsMarshal.GetValueRefOrAddDefault(row, vertex, out _)++;
#else
            row.TryGetValue(vertex, out var weight);
            row[vertex] = weight + 1;
#endif
        }

        ndsm = new Dictionary<int, int>[n];
        for (var e = 0; e < eventAutomata.Length; e++)
        {
            var auts = eventAutomata[e];
            var len = auts.Length;
            for (var i = 0; i < len; i++)
            {
                var a = auts[i];
                for (var j = i + 1; j < len; j++)
                {
                    var b = auts[j];
                    if (a == b) continue;
                    Increment(ndsm[a] ??= new Dictionary<int, int>(), b);
                    Increment(ndsm[b] ??= new Dictionary<int, int>(), a);
                }
            }
        }

        neighbors = new int[n][];
        degrees = new int[n];
        for (var i = 0; i < n; i++)
        {
            var row = ndsm[i];
            degrees[i] = row?.Count ?? 0;
            var adj = degrees[i] == 0 ? Array.Empty<int>() : new int[degrees[i]];
            row?.Keys.CopyTo(adj, 0);
            Array.Sort(adj);
            neighbors[i] = adj;
        }

        var visited = new bool[n];
        var queue = new int[n];
        components = new List<int[]>();

        for (var start = 0; start < n; start++)
        {
            if (visited[start]) continue;

            if (degrees[start] == 0)
            {
                visited[start] = true;
                components.Add(new[] { start });
                continue;
            }

            var head = 0;
            var tail = 0;
            visited[start] = true;
            queue[tail++] = start;

            while (head < tail)
            {
                var v = queue[head++];
                var adj = neighbors[v];
                for (var i = 0; i < adj.Length; i++)
                {
                    var w = adj[i];
                    if (visited[w]) continue;
                    visited[w] = true;
                    queue[tail++] = w;
                }
            }

            var comp = new int[tail];
            Array.Copy(queue, 0, comp, 0, tail);
            Array.Sort(comp);
            components.Add(comp);
        }

        components.Sort((a, b) =>
        {
            var cmp = b.Length.CompareTo(a.Length);
            return cmp != 0 ? cmp : a[0].CompareTo(b[0]);
        });
    }

    /// <summary>
    /// Finds a pseudo-peripheral vertex pair <c>(start, end)</c> in a connected component using
    /// the George-Liu iteration on the unweighted graph.
    /// </summary>
    private static (int Start, int End) FindPseudoPeripheralPair(
        int[] component,
        int[][] neighbors,
        int[] degrees,
        int[] distBuf,
        int[] queueBuf)
    {
        // Initial root: minimum degree in component (ties by smallest index; component is sorted ascending).
        var root = component[0];
        var minDeg = degrees[root];
        for (var i = 1; i < component.Length; i++)
        {
            var v = component[i];
            if (degrees[v] < minDeg)
            {
                minDeg = degrees[v];
                root = v;
            }
        }

        var depthRoot = RunBfsLevels(root, component, neighbors, distBuf, queueBuf, out var lastStart, out var lastEnd);

        while (true)
        {
            // Choose a vertex in the last level of root with minimum degree (ties by smallest index).
            var candidate = queueBuf[lastStart];
            var candDeg = degrees[candidate];
            for (var i = lastStart + 1; i < lastEnd; i++)
            {
                var v = queueBuf[i];
                var d = degrees[v];
                if (d < candDeg || (d == candDeg && v < candidate))
                {
                    candDeg = d;
                    candidate = v;
                }
            }

            var depthCand = RunBfsLevels(candidate, component, neighbors, distBuf, queueBuf, out var candLastStart, out var candLastEnd);
            if (depthCand > depthRoot)
            {
                root = candidate;
                depthRoot = depthCand;
                lastStart = candLastStart;
                lastEnd = candLastEnd;
            }
            else
            {
                return (root, candidate);
            }
        }
    }

    /// <summary>
    /// Runs BFS from <paramref name="root"/> over <paramref name="component"/>, filling <paramref name="distBuf"/>
    /// and <paramref name="queueBuf"/>, and returns the maximum distance (eccentricity) together with the slice
    /// <c>[lastStart, lastEnd)</c> in <paramref name="queueBuf"/> containing the farthest level.
    /// </summary>
    private static int RunBfsLevels(
        int root,
        int[] component,
        int[][] neighbors,
        int[] distBuf,
        int[] queueBuf,
        out int lastStart,
        out int lastEnd)
    {
        for (var i = 0; i < component.Length; i++) distBuf[component[i]] = -1;

        var head = 0;
        var tail = 0;
        distBuf[root] = 0;
        queueBuf[tail++] = root;

        var maxDist = 0;
        lastStart = 0;

        while (head < tail)
        {
            var v = queueBuf[head++];
            var dv = distBuf[v];
            if (dv > maxDist)
            {
                maxDist = dv;
                lastStart = head - 1;
            }

            var nextDist = dv + 1;
            var adj = neighbors[v];
            for (var i = 0; i < adj.Length; i++)
            {
                var w = adj[i];
                if (distBuf[w] >= 0) continue;
                distBuf[w] = nextDist;
                queueBuf[tail++] = w;
            }
        }

        lastEnd = tail;
        return maxDist;
    }

    /// <summary>
    /// Weighted Cuthill-McKee ordering (Algorithm 3 of Thuijsman, Hendriks and Reniers, 2024).
    /// </summary>
    private static int[] ComputeWeightedCuthillMcKee(
        int n,
        Dictionary<int, int>[] ndsm,
        int[][] neighbors,
        int[] degrees,
        List<int[]> components)
    {
        var order = new int[n];
        var pos = 0;
        var visited = new bool[n];
        var distBuf = new int[n];
        var queueBuf = new int[n];
        var unvisited = new List<int>();

        for (var c = 0; c < components.Count; c++)
        {
            var comp = components[c];
            if (comp.Length == 1)
            {
                order[pos++] = comp[0];
                continue;
            }

            var (start, _) = FindPseudoPeripheralPair(comp, neighbors, degrees, distBuf, queueBuf);

            var head = 0;
            var tail = 0;
            visited[start] = true;
            queueBuf[tail++] = start;

            while (head < tail)
            {
                var v = queueBuf[head++];
                order[pos++] = v;

                unvisited.Clear();
                var adj = neighbors[v];
                for (var i = 0; i < adj.Length; i++)
                {
                    var w = adj[i];
                    if (!visited[w]) unvisited.Add(w);
                }

                if (unvisited.Count > 1)
                {
                    var current = v;
                    unvisited.Sort((a, b) =>
                    {
                        // Descending edge weight to current node.
                        var cmp = ndsm[current][b].CompareTo(ndsm[current][a]);
                        if (cmp != 0) return cmp;
                        // Ascending unweighted degree.
                        cmp = degrees[a].CompareTo(degrees[b]);
                        if (cmp != 0) return cmp;
                        // Ascending automaton index.
                        return a.CompareTo(b);
                    });
                }

                for (var i = 0; i < unvisited.Count; i++)
                {
                    var w = unvisited[i];
                    visited[w] = true;
                    queueBuf[tail++] = w;
                }
            }
        }

        return order;
    }

    // Indexed heap ordered by decreasing priority, then increasing vertex index.
    // Priorities only increase, so every update (including insertion) sifts up.
    private sealed class SloanQueue
    {
        private readonly int[] _priority;
        private readonly int[] _heap;
        private readonly int[] _position; // One-based; zero means absent.
        private int _count;

        public SloanQueue(int[] priority)
        {
            _priority = priority;
            _heap = new int[priority.Length + 1];
            _position = new int[priority.Length];
        }

        private bool Before(int a, int b) => _priority[a] > _priority[b] ||
            (_priority[a] == _priority[b] && a < b);

        private void Place(int index, int vertex)
        {
            _heap[index] = vertex;
            _position[vertex] = index;
        }

        public void InsertOrRaise(int vertex)
        {
            var i = _position[vertex];
            if (i == 0) i = ++_count;
            while (i > 1 && Before(vertex, _heap[i / 2]))
            {
                Place(i, _heap[i / 2]);
                i /= 2;
            }
            Place(i, vertex);
        }

        public int Pop()
        {
            var best = _heap[1];
            _position[best] = 0;
            var last = _heap[_count--];
            if (_count == 0) return best;
            var i = 1;
            while (i <= _count / 2)
            {
                var child = i * 2;
                if (child < _count && Before(_heap[child + 1], _heap[child])) child++;
                if (!Before(_heap[child], last)) break;
                Place(i, _heap[child]);
                i = child;
            }
            Place(i, last);
            return best;
        }
    }

    /// <summary>
    /// Standard Sloan (1989) profile/wavefront reduction ordering on the unweighted interaction graph,
    /// with weights <c>W1 = 1</c> and <c>W2 = 2</c>, applied per connected component.
    /// </summary>
    private static int[] ComputeSloan(
        int n,
        int[][] neighbors,
        int[] degrees,
        List<int[]> components)
    {
        var order = new int[n];
        var pos = 0;
        var distBuf = new int[n];
        var queueBuf = new int[n];
        var status = new byte[n];
        var priority = new int[n];
        var candidates = new SloanQueue(priority);

        void Promote(int vertex)
        {
            if (status[vertex] == StatusPostactive) return;
            priority[vertex] += SloanW2;
            if (status[vertex] == StatusInactive) status[vertex] = StatusPreactive;
            candidates.InsertOrRaise(vertex);
        }

        for (var c = 0; c < components.Count; c++)
        {
            var comp = components[c];
            if (comp.Length == 1)
            {
                order[pos++] = comp[0];
                continue;
            }

            var (start, end) = FindPseudoPeripheralPair(comp, neighbors, degrees, distBuf, queueBuf);

            // Compute shortest-path distances to end.
            RunBfsLevels(end, comp, neighbors, distBuf, queueBuf, out _, out _);

            for (var i = 0; i < comp.Length; i++)
            {
                var v = comp[i];
                status[v] = StatusInactive;
                priority[v] = SloanW1 * distBuf[v] - SloanW2 * (degrees[v] + 1);
            }

            status[start] = StatusPreactive;
            candidates.InsertOrRaise(start);

            for (var step = 0; step < comp.Length; step++)
            {
                var bestNode = candidates.Pop();
                if (status[bestNode] == StatusPreactive)
                    foreach (var j in neighbors[bestNode]) Promote(j);

                status[bestNode] = StatusPostactive;
                order[pos++] = bestNode;

                var adjBest = neighbors[bestNode];
                for (var i = 0; i < adjBest.Length; i++)
                {
                    var j = adjBest[i];
                    if (status[j] != StatusPreactive) continue;

                    status[j] = StatusActive;
                    Promote(j);
                    foreach (var k in neighbors[j]) Promote(k);
                }
            }
        }

        return order;
    }
}
