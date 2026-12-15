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
            double[,] generator,
            double[,] vanishingJump,
            double[,] absorption,
            double[,] timedToVanishing,
            (Transition Transition, double Probability)[][] switching,
            (Transition Transition, double Rate)[][] timedFirings,
            int initialTangibleIndex,
            int initialVanishingIndex)
        {
            Tangible = tangible;
            Vanishing = vanishing;
            TangibleIndex = tangibleIndex;
            Generator = generator;
            VanishingJump = vanishingJump;
            Absorption = absorption;
            TimedToVanishing = timedToVanishing;
            Switching = switching;
            TimedFirings = timedFirings;
            InitialTangibleIndex = initialTangibleIndex;
            InitialVanishingIndex = initialVanishingIndex;
        }

        /// <summary>The tangible markings, in reachability-graph discovery order.</summary>
        public Marking[] Tangible { get; }

        /// <summary>The vanishing markings, in reachability-graph discovery order.</summary>
        public Marking[] Vanishing { get; }

        /// <summary>Maps each tangible marking to its row/column index in <see cref="Generator"/>.</summary>
        public Dictionary<Marking, int> TangibleIndex { get; }

        /// <summary>The reduced CTMC generator over tangible markings.</summary>
        public double[,] Generator { get; }

        /// <summary>The vanishing-to-vanishing switching probability matrix <c>P_VV</c>.</summary>
        public double[,] VanishingJump { get; }

        /// <summary>The vanishing-to-tangible absorption probability matrix <c>B</c>.</summary>
        public double[,] Absorption { get; }

        /// <summary>Aggregate rate <c>[i,v]</c> at which tangible marking <c>i</c> fires timed transitions into vanishing marking <c>v</c>.</summary>
        public double[,] TimedToVanishing { get; }

        /// <summary>For each vanishing marking, the immediate transitions that may fire there and their switching probabilities.</summary>
        public (Transition Transition, double Probability)[][] Switching { get; }

        /// <summary>For each tangible marking, the enabled timed transitions and their effective firing rates.</summary>
        public (Transition Transition, double Rate)[][] TimedFirings { get; }

        /// <summary>Index of the initial marking among the tangible markings, or <c>−1</c> if it is vanishing.</summary>
        public int InitialTangibleIndex { get; }

        /// <summary>Index of the initial marking among the vanishing markings, or <c>−1</c> if it is tangible.</summary>
        public int InitialVanishingIndex { get; }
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
    /// into vanishing and tangible markings respectively; the system is solved by Gaussian elimination with
    /// partial pivoting, which handles vanishing loops exactly. A closed set of vanishing markings with no path
    /// to any tangible marking (a <em>timeless trap</em>) is detected structurally and rejected.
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
            var pVV = new double[m, m];
            var pVT = new double[m, n];
            var switching = new (Transition Transition, double Probability)[m][];

            for (int v = 0; v < m; v++)
            {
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

                double totalWeight = 0.0;
                foreach (var t in enabledImmediate)
                    totalWeight += gspn.WeightOf(t);

                var list = new List<(Transition, double)>();
                foreach (var t in enabledImmediate)
                {
                    double probability = gspn.WeightOf(t) / totalWeight;
                    list.Add((t, probability));

                    if (!graph.TryGetSuccessor(marking, t, out var target))
                        throw new InvalidOperationException(
                            $"Immediate transition '{t}' is enabled at vanishing marking '{marking}' but has no successor in the reachability graph.");

                    int full = fullIndex[target];
                    if (kind[full])
                        pVV[v, localIndex[full]] += probability;
                    else
                        pVT[v, localIndex[full]] += probability;
                }

                switching[v] = list.ToArray();
            }

            // Timeless trap detection: a vanishing marking must be able to reach a tangible marking.
            var canExit = new bool[m];
            var queue = new Queue<int>();
            for (int v = 0; v < m; v++)
            {
                double exit = 0.0;
                for (int k = 0; k < n; k++)
                    exit += pVT[v, k];
                if (exit > 0.0)
                {
                    canExit[v] = true;
                    queue.Enqueue(v);
                }
            }

            while (queue.Count > 0)
            {
                int u = queue.Dequeue();
                for (int v = 0; v < m; v++)
                {
                    if (!canExit[v] && pVV[v, u] > 0.0)
                    {
                        canExit[v] = true;
                        queue.Enqueue(v);
                    }
                }
            }

            for (int v = 0; v < m; v++)
            {
                if (!canExit[v])
                    throw new InvalidOperationException(
                        $"Timeless trap detected: vanishing marking '{vanishing[v]}' can never reach a tangible marking " +
                        "(a closed set of immediate transitions). Add a timed exit or revise the immediate transitions.");
            }

            // Absorption probabilities: (I - P_VV) B = P_VT.
            var absorption = new double[m, n];
            if (m > 0)
            {
                var identityMinusP = new double[m, m];
                for (int i = 0; i < m; i++)
                    for (int j = 0; j < m; j++)
                        identityMinusP[i, j] = (i == j ? 1.0 : 0.0) - pVV[i, j];

                absorption = GspnLinearAlgebra.SolveMultiple(identityMinusP, pVT);

                for (int v = 0; v < m; v++)
                {
                    double rowSum = 0.0;
                    for (int k = 0; k < n; k++)
                    {
                        if (absorption[v, k] < 0.0) absorption[v, k] = 0.0;
                        rowSum += absorption[v, k];
                    }

                    if (rowSum > 0.0)
                        for (int k = 0; k < n; k++)
                            absorption[v, k] /= rowSum;
                }
            }

            // Reduced generator over tangible markings.
            var q = new double[n, n];
            var timedToVanishing = new double[n, m];
            var timedFirings = new (Transition Transition, double Rate)[n][];

            for (int i = 0; i < n; i++)
            {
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
                    {
                        int v = localIndex[full];
                        timedToVanishing[i, v] += rate;
                        for (int k = 0; k < n; k++)
                            if (k != i)
                                q[i, k] += rate * absorption[v, k];
                    }
                    else
                    {
                        int k = localIndex[full];
                        if (k != i)
                            q[i, k] += rate;
                    }
                }

                timedFirings[i] = firings.ToArray();
            }

            for (int i = 0; i < n; i++)
            {
                double exit = 0.0;
                for (int k = 0; k < n; k++)
                    if (k != i)
                        exit += q[i, k];
                q[i, i] = -exit;
            }

            int initialFull = fullIndex[graph.Initial];
            int initialTangible = kind[initialFull] ? -1 : localIndex[initialFull];
            int initialVanishing = kind[initialFull] ? localIndex[initialFull] : -1;

            return new GspnReduction(
                tangible.ToArray(),
                vanishing.ToArray(),
                tangibleIndex,
                q,
                pVV,
                absorption,
                timedToVanishing,
                switching,
                timedFirings,
                initialTangible,
                initialVanishing);
        }
    }
}
