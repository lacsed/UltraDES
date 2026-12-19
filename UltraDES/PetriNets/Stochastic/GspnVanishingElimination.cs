#nullable enable
using System;
using System.Collections.Generic;

namespace UltraDES.PetriNets.Stochastic
{
    /// <summary>
    /// Result of eliminating the vanishing markings of a GSPN reachability graph: the reduced CTMC generator
    /// over tangible markings together with the auxiliary quantities needed to recover immediate-transition
    /// throughputs.
    /// </summary>
    internal sealed class GspnReduction
    {
        public GspnReduction(
            Marking[] tangible,
            Marking[] vanishing,
            Dictionary<Marking, int> tangibleIndex,
            GspnSparseMatrix generator,
            GspnTransientFlow flow,
            GspnSparseMatrix timedToVanishing,
            (Transition Transition, double Probability)[][] switching,
            (Transition Transition, double Rate)[][] timedFirings,
            double[] initial)
        {
            Tangible = tangible;
            Vanishing = vanishing;
            TangibleIndex = tangibleIndex;
            Generator = generator;
            Flow = flow;
            TimedToVanishing = timedToVanishing;
            Switching = switching;
            TimedFirings = timedFirings;
            Initial = initial;
        }

        /// <summary>The tangible markings, in reachability-graph discovery order.</summary>
        public Marking[] Tangible { get; }

        /// <summary>The vanishing markings, in reachability-graph discovery order.</summary>
        public Marking[] Vanishing { get; }

        /// <summary>Maps each tangible marking to its row/column index in <see cref="Generator"/>.</summary>
        public Dictionary<Marking, int> TangibleIndex { get; }

        /// <summary>The reduced CTMC generator over tangible markings.</summary>
        public GspnSparseMatrix Generator { get; }
        public GspnTransientFlow Flow { get; }
        public double[] Initial { get; }
        public GspnSparseMatrix TimedToVanishing { get; }

        /// <summary>For each vanishing marking, the immediate transitions that may fire there and their switching probabilities.</summary>
        public (Transition Transition, double Probability)[][] Switching { get; }

        /// <summary>For each tangible marking, the enabled timed transitions and their effective firing rates.</summary>
        public (Transition Transition, double Rate)[][] TimedFirings { get; }
    }

    /// <summary>
    /// Eliminates vanishing markings from a GSPN reachability graph and builds the CTMC generator over the
    /// tangible markings, following the standard GSPN-to-CTMC reduction.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A marking is <em>vanishing</em> when at least one immediate transition is enabled, and <em>tangible</em>
    /// otherwise. At a vanishing marking only the enabled immediate transitions of the highest priority level
    /// can fire; the conflict among them is resolved probabilistically with probabilities proportional to their
    /// weights. The absorption probabilities <c>B</c> from vanishing to tangible markings satisfy
    /// <c>(I − P_VV) B = P_VT</c>, where <c>P_VV</c> and <c>P_VT</c> collect the one-step switching probabilities
    /// into vanishing and tangible markings respectively; the system is solved per strongly connected
    /// component. Only positive-probability paths from the initial marking can lead to a timeless trap.
    /// </para>
    /// <para>
    /// References: M. Ajmone Marsan, G. Balbo, G. Conte, S. Donatelli and G. Franceschinis, "Modelling with
    /// Generalized Stochastic Petri Nets", Wiley, 1995, Chapters 3 and 6; M. Ajmone Marsan, G. Conte and
    /// G. Balbo, "A class of generalized stochastic Petri nets for the performance evaluation of multiprocessor
    /// systems", ACM Transactions on Computer Systems 2(2), 93-122, 1984.
    /// </para>
    /// </remarks>
    internal static class GspnVanishingElimination
    {
        public static GspnReduction Reduce(GeneralizedStochasticPetriNet gspn, PetriReachabilityGraph graph)
        {
            int total = graph.MarkingCount;
            var fullIndex = new Dictionary<Marking, int>(total);
            for (int i = 0; i < total; i++)
                fullIndex[graph.Markings[i]] = i;

            var kind = new bool[total]; // true = vanishing
            var localIndex = new int[total];
            var tangible = new List<Marking>();
            var vanishing = new List<Marking>();

            for (int i = 0; i < total; i++)
            {
                var marking = graph.Markings[i];
                bool isVanishing = false;
                foreach (var t in graph.Enabled(marking))
                {
                    if (gspn.IsImmediate(t))
                    {
                        isVanishing = true;
                        break;
                    }
                }

                kind[i] = isVanishing;
                localIndex[i] = isVanishing ? vanishing.Count : tangible.Count;
                (isVanishing ? vanishing : tangible).Add(marking);
            }

            int n = tangible.Count;
            int m = vanishing.Count;

            if (n == 0)
                throw new InvalidOperationException(
                    "The GSPN has no tangible reachable marking: every reachable marking enables an immediate transition (timeless trap).");

            var tangibleIndex = new Dictionary<Marking, int>(n);
            for (int i = 0; i < n; i++)
                tangibleIndex[tangible[i]] = i;

            // One-step switching probabilities at vanishing markings.
            // Columns [0,m) are vanishing; columns [m,m+n) are tangible exits.
            var jumps = new Dictionary<int, double>[m];
            var switching = new (Transition Transition, double Probability)[m][];

            for (int v = 0; v < m; v++)
            {
                jumps[v] = new();
                var marking = vanishing[v];
                var enabledImmediate = new List<Transition>();
                int maxPriority = 0;
                foreach (var t in graph.Enabled(marking))
                {
                    if (!gspn.IsImmediate(t)) continue;
                    int priority = gspn.PriorityOf(t);
                    if (priority > maxPriority)
                    {
                        maxPriority = priority;
                        enabledImmediate.Clear();
                    }

                    if (priority == maxPriority)
                        enabledImmediate.Add(t);
                }

                double scale = 0.0;
                foreach (var t in enabledImmediate) scale = Math.Max(scale, gspn.WeightOf(t));
                double totalWeight = 0.0;
                foreach (var t in enabledImmediate) totalWeight += gspn.WeightOf(t) / scale;
                var list = new List<(Transition, double)>();
                foreach (var t in enabledImmediate)
                {
                    double probability = (gspn.WeightOf(t) / scale) / totalWeight;
                    list.Add((t, probability));

                    if (!graph.TryGetSuccessor(marking, t, out var target))
                        throw new InvalidOperationException(
                            $"Immediate transition '{t}' is enabled at vanishing marking '{marking}' but has no successor in the reachability graph.");

                    int full = fullIndex[target];
                    GspnSparseMatrix.Add(jumps[v], kind[full] ? localIndex[full] : m + localIndex[full], probability);
                }
                switching[v] = list.ToArray();
            }

            var q = new Dictionary<int, double>[n];
            var timedToVanishing = new Dictionary<int, double>[n];
            var timedFirings = new (Transition Transition, double Rate)[n][];

            for (int i = 0; i < n; i++)
            {
                q[i] = new();
                timedToVanishing[i] = new();
                var marking = tangible[i];
                var firings = new List<(Transition, double)>();

                foreach (var t in graph.Enabled(marking))
                {
                    double rate = gspn.RateOf(t, marking);
                    if (double.IsNaN(rate) || double.IsInfinity(rate) || rate <= 0.0)
                        throw new InvalidOperationException(
                            $"Timed transition '{t}' must have a finite, strictly positive firing rate at enabled marking " +
                            $"'{marking}', but evaluated to {rate}.");

                    firings.Add((t, rate));

                    if (!graph.TryGetSuccessor(marking, t, out var target))
                        throw new InvalidOperationException(
                            $"Timed transition '{t}' is enabled at tangible marking '{marking}' but has no successor in the reachability graph.");

                    int full = fullIndex[target];
                    if (kind[full])
                        GspnSparseMatrix.Add(timedToVanishing[i], localIndex[full], rate);
                    else if (localIndex[full] != i)
                        GspnSparseMatrix.Add(q[i], localIndex[full], rate);
                }
                timedFirings[i] = firings.ToArray();
            }

            // Keep the public graph's state order, but ignore paths suppressed by immediate priority.
            int start = fullIndex[graph.Initial];
            int root = kind[start] ? localIndex[start] : m + localIndex[start];
            var reachable = new bool[total];
            var queue = new Queue<int>();
            void Discover(int state)
            {
                if (reachable[state]) return;
                reachable[state] = true;
                queue.Enqueue(state);
            }
            Discover(root);
            while (queue.Count != 0)
            {
                int state = queue.Dequeue();
                if (state < m)
                {
                    foreach (int target in jumps[state].Keys) Discover(target);
                }
                else
                {
                    foreach (int target in timedToVanishing[state - m].Keys) Discover(target);
                    foreach (int target in q[state - m].Keys) Discover(m + target);
                }
            }
            // Check graph connectivity, not the product of probabilities along a path:
            // the latter can underflow to zero even when every edge is positive.
            var jumpMatrix = new GspnSparseMatrix(jumps);
            var components = jumpMatrix.Components();
            var canReachTrap = new bool[components.SccCount];
            // Tarjan emits SCCs in reverse topological order. Keep rates for suppressed
            // states where reduction is well-defined, but never solve a closed class.
            for (int id = 0; id < components.SccCount; id++)
            {
                bool closed = true;
                foreach (int v in components.Sccs[id])
                foreach (var (target, _) in jumpMatrix.Row(v))
                {
                    if (target >= m) closed = false;
                    else if (components.VertexToScc[target] != id)
                    {
                        closed = false;
                        canReachTrap[id] |= canReachTrap[components.VertexToScc[target]];
                    }
                }
                canReachTrap[id] |= closed;
                int member = components.Sccs[id][0];
                if (closed && reachable[member])
                    throw new InvalidOperationException(
                        $"Timeless trap detected: vanishing marking '{vanishing[member]}' cannot reach a tangible marking.");
            }

            var flow = new GspnTransientFlow(jumpMatrix, components);
            var initial = new double[n];
            if (root >= m) initial[root - m] = 1.0;
            else
            {
                var absorbed = new Dictionary<int, double>();
                flow.AddInflow(root, 1.0);
                flow.Drain(absorbed);
                foreach (var (k, probability) in absorbed) initial[k] = probability;
            }

            for (int i = 0; i < n; i++)
            {
                foreach (var (v, rate) in timedToVanishing[i])
                    if (!canReachTrap[components.VertexToScc[v]]) flow.AddInflow(v, rate);
                flow.Drain(q[i]);
                q[i].Remove(i);
                double exit = 0.0;
                foreach (double rate in q[i].Values) exit += rate;
                if (exit > 0.0) q[i].Add(i, -exit);
            }

            return new GspnReduction(tangible.ToArray(), vanishing.ToArray(), tangibleIndex,
                new GspnSparseMatrix(q), flow, new GspnSparseMatrix(timedToVanishing),
                switching, timedFirings, initial);
        }
    }
}
