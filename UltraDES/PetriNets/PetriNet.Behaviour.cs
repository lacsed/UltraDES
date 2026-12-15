#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UltraDES.PetriNets.Behaviour;
using UltraDES.Systems;

namespace UltraDES.PetriNets
{
    public partial class PetriNet
    {
        private const int DefaultMaxMarkings = 1_000_000;
        private const int DefaultUnboundedDeadlockSearchLimit = 10_000;

        /// <summary>
        /// Builds the explicit finite reachability graph <c>RG(N, M_0)</c> starting from <paramref name="m0"/> by
        /// breadth-first exploration.
        /// </summary>
        /// <param name="m0">
        /// The finite initial marking. Must not be <see langword="null"/> and must not contain <c>ω</c>
        /// (<see langword="null"/>) token counts.
        /// </param>
        /// <param name="maxMarkings">
        /// Maximum number of distinct reachable markings allowed before aborting exploration. Defaults to
        /// <c>1_000_000</c>. Must be at least <c>1</c>.
        /// </param>
        /// <returns>
        /// A <see cref="PetriReachabilityGraph"/> containing every reachable marking, every directed firing edge,
        /// and deterministic successor lookup.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="m0"/> contains <c>ω</c> (<see langword="null"/>) tokens.
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="maxMarkings"/> is less than <c>1</c>.
        /// </exception>
        /// <exception cref="StateSpaceLimitExceededException">
        /// Thrown when more than <paramref name="maxMarkings"/> reachable markings are discovered (including when
        /// the net is unbounded from <paramref name="m0"/>).
        /// </exception>
        /// <remarks>
        /// <para>
        /// Explores markings in breadth-first order using compact integer marking vectors and fires transitions in
        /// deterministic ordinal alias order. Runs in <c>O(|V| · |T| · (|P| + d))</c> time and <c>O(|V| · |P| + |E|)</c>
        /// space, where <c>|V|</c> is the number of reachable markings, <c>|E|</c> is the number of edges, and
        /// <c>d</c> is the maximum transition degree.
        /// </para>
        /// <para>
        /// Reference: T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE
        /// 77(4), 541-580, 1989, Section IV. doi:10.1109/5.24143
        /// </para>
        /// </remarks>
        public PetriReachabilityGraph ReachabilityGraph(Marking m0, int maxMarkings = DefaultMaxMarkings)
        {
            if (!TryReachabilityGraph(m0, maxMarkings, out var graph))
                throw new StateSpaceLimitExceededException(maxMarkings);

            return graph;
        }

        /// <summary>
        /// Attempts to build the explicit finite reachability graph <c>RG(N, M_0)</c> using the default limit of
        /// <c>1_000_000</c> markings.
        /// </summary>
        /// <param name="m0">
        /// The finite initial marking. Must not be <see langword="null"/> and must not contain <c>ω</c>
        /// (<see langword="null"/>) token counts.
        /// </param>
        /// <param name="graph">
        /// When this method returns <see langword="true"/>, contains the complete
        /// <see cref="PetriReachabilityGraph"/>; otherwise, <see langword="null"/>.
        /// </param>
        /// <returns>
        /// <see langword="true"/> if the complete reachable state space fits within <c>1_000_000</c> markings;
        /// otherwise, <see langword="false"/>.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="m0"/> contains <c>ω</c> (<see langword="null"/>) tokens.
        /// </exception>
        public bool TryReachabilityGraph(Marking m0, [NotNullWhen(true)] out PetriReachabilityGraph? graph) =>
            TryReachabilityGraph(m0, DefaultMaxMarkings, out graph);

        /// <summary>
        /// Attempts to build the explicit finite reachability graph <c>RG(N, M_0)</c> up to
        /// <paramref name="maxMarkings"/> reachable markings without throwing on state-space overflow.
        /// </summary>
        /// <param name="m0">
        /// The finite initial marking. Must not be <see langword="null"/> and must not contain <c>ω</c>
        /// (<see langword="null"/>) token counts.
        /// </param>
        /// <param name="maxMarkings">Maximum number of reachable markings allowed. Must be at least <c>1</c>.</param>
        /// <param name="graph">
        /// When this method returns <see langword="true"/>, contains the complete
        /// <see cref="PetriReachabilityGraph"/>; otherwise, <see langword="null"/>.
        /// </param>
        /// <returns>
        /// <see langword="true"/> if the entire reachable state space was explored within
        /// <paramref name="maxMarkings"/> markings; otherwise, <see langword="false"/>.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="m0"/> contains <c>ω</c> (<see langword="null"/>) tokens.
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="maxMarkings"/> is less than <c>1</c>.
        /// </exception>
        public bool TryReachabilityGraph(
            Marking m0,
            int maxMarkings,
            [NotNullWhen(true)] out PetriReachabilityGraph? graph)
        {
            ValidateFiniteMarkingAndLimit(m0, maxMarkings);

            var index = new BehaviourNetIndex(this);
            var initialVec = index.ToFiniteVector(m0);
            var initialMarking = index.ToMarking(initialVec);

            var vectors = new List<uint[]> { initialVec };
            var markings = new List<Marking> { initialMarking };
            var vecToId = new Dictionary<uint[], int>(BehaviourNetIndex.FiniteVectorEqualityComparer.Instance)
            {
                [initialVec] = 0
            };
            var markingToId = new Dictionary<Marking, int>
            {
                [initialMarking] = 0
            };

            var indexedAdjList = new List<(int TransitionIndex, int Target)[]>();
            var edgeList = new List<(Marking Source, Transition Transition, Marking Target)>();
            var queue = new Queue<int>();
            queue.Enqueue(0);

            int tCount = index.Transitions.Length;

            while (queue.Count > 0)
            {
                int u = queue.Dequeue();
                var uVec = vectors[u];
                var uMarking = markings[u];
                var uAdj = new List<(int TransitionIndex, int Target)>();

                for (int tIdx = 0; tIdx < tCount; tIdx++)
                {
                    if (!index.IsEnabledFinite(uVec, tIdx))
                        continue;

                    var nextVec = index.FireFinite(uVec, tIdx);
                    if (!vecToId.TryGetValue(nextVec, out int v))
                    {
                        if (vectors.Count >= maxMarkings)
                        {
                            graph = null;
                            return false;
                        }

                        v = vectors.Count;
                        var nextMarking = index.ToMarking(nextVec);
                        vectors.Add(nextVec);
                        markings.Add(nextMarking);
                        vecToId.Add(nextVec, v);
                        markingToId.Add(nextMarking, v);
                        queue.Enqueue(v);
                    }

                    uAdj.Add((tIdx, v));
                    edgeList.Add((uMarking, index.Transitions[tIdx], markings[v]));
                }

                indexedAdjList.Add(uAdj.ToArray());
            }

            int n = markings.Count;
            var outgoing = new IReadOnlyList<(Transition Transition, Marking Target)>[n];
            var enabled = new IReadOnlyList<Transition>[n];
            var transitionMap = new Dictionary<Transition, Marking>[n];

            for (int u = 0; u < n; u++)
            {
                var adj = indexedAdjList[u];
                var outArr = new (Transition Transition, Marking Target)[adj.Length];
                var enArr = new Transition[adj.Length];
                var tMap = new Dictionary<Transition, Marking>(adj.Length);

                for (int i = 0; i < adj.Length; i++)
                {
                    var tr = index.Transitions[adj[i].TransitionIndex];
                    var tgt = markings[adj[i].Target];
                    outArr[i] = (tr, tgt);
                    enArr[i] = tr;
                    tMap[tr] = tgt;
                }

                outgoing[u] = Array.AsReadOnly(outArr);
                enabled[u] = Array.AsReadOnly(enArr);
                transitionMap[u] = tMap;
            }

            graph = new PetriReachabilityGraph(
                this,
                initialMarking,
                markings.ToArray(),
                edgeList.ToArray(),
                markingToId,
                outgoing,
                enabled,
                transitionMap,
                indexedAdjList.ToArray(),
                index.Transitions,
                index.TransitionToIndex);

            return true;
        }

        /// <summary>
        /// Computes the minimal coverability graph of this Petri net from <paramref name="m0"/> using Karp-Miller
        /// exploration with monotone pruning (Reynier and Servais, 2011/2013).
        /// </summary>
        /// <param name="m0">The initial marking. Must not be <see langword="null"/>.</param>
        /// <returns>
        /// A <see cref="PetriCoverabilityGraph"/> whose <see cref="PetriCoverabilityGraph.Markings"/> form the
        /// unique Minimal Coverability Set (antichain of maximal <c>ω</c>-markings) and whose
        /// <see cref="PetriCoverabilityGraph.Edges"/> connect each node under each enabled transition to a
        /// deterministically chosen covering node.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <see langword="null"/>.</exception>
        /// <remarks>
        /// <para>
        /// Unlike Finkel's original minimal coverability tree (1991/1993), which can return an incomplete set when
        /// subtree pruning removes a witness needed on another branch (Finkel, Geeraerts, Raskin, and Van Begin,
        /// 2006), monotone pruning only deactivates active nodes strictly covered by a newly added node while
        /// preserving tree ancestry for <c>ω</c>-accelerations. This guarantees that the downward closure of the
        /// active set grows monotonically and equals the downward closure of the full Karp-Miller coverability set
        /// upon termination.
        /// </para>
        /// <para>
        /// For every node <c>m</c> in the returned graph and every transition <c>t</c> enabled at <c>m</c>, the
        /// <c>ω</c>-successor <c>Fire(m, t)</c> is covered by at least one node in the Minimal Coverability Set; the
        /// emitted edge targets the first covering node in the deterministically sorted marking list.
        /// </para>
        /// <para>
        /// References:
        /// P.-A. Reynier and F. Servais, "Minimal coverability set for Petri nets: Karp and Miller algorithm with
        /// pruning", Fundamenta Informaticae 122(1-2), 1-30, 2013 (conference version: Petri Nets 2011, LNCS 6709);
        /// A. Finkel, "The minimal coverability graph for Petri nets", LNCS 674, 210-243, 1993;
        /// A. Finkel, G. Geeraerts, J.-F. Raskin, and L. Van Begin, "On the ω-language expressive power of extended
        /// Petri nets", Theoretical Computer Science 356(3), 374-386, 2006;
        /// R. M. Karp and R. E. Miller, "Parallel program schemata", J. Comput. Syst. Sci. 3(2), 147-195, 1969.
        /// </para>
        /// </remarks>
        public PetriCoverabilityGraph MinimalCoverabilityGraph(Marking m0)
        {
            if (m0 is null) throw new ArgumentNullException(nameof(m0));

            var index = new BehaviourNetIndex(this);
            var initialVec = index.ToOmegaVector(m0);
            var initialMarking = index.ToMarking(initialVec);

            var mcs = BehaviourMinimalCoverability.ComputeMinimalCoverabilitySet(index, initialVec);
            int nodeCount = mcs.Count;

            var markings = new Marking[nodeCount];
            var vectors = new long[nodeCount][];
            var markingToId = new Dictionary<Marking, int>(nodeCount);

            for (int i = 0; i < nodeCount; i++)
            {
                vectors[i] = mcs[i];
                markings[i] = index.ToMarking(mcs[i]);
                markingToId[markings[i]] = i;
            }

            int initialNodeIdx = 0;
            for (int i = 0; i < nodeCount; i++)
            {
                if (BehaviourNetIndex.IsLessOrEqual(initialVec, vectors[i]))
                {
                    initialNodeIdx = i;
                    break;
                }
            }

            var edges = new List<(Marking Source, Transition Transition, Marking Target)>();
            var outgoing = new IReadOnlyList<(Transition Transition, Marking Target)>[nodeCount];
            var enabled = new IReadOnlyList<Transition>[nodeCount];
            int tCount = index.Transitions.Length;

            for (int i = 0; i < nodeCount; i++)
            {
                var srcVec = vectors[i];
                var srcMarking = markings[i];
                var outList = new List<(Transition Transition, Marking Target)>();
                var enList = new List<Transition>();

                for (int t = 0; t < tCount; t++)
                {
                    if (!index.IsEnabledOmega(srcVec, t))
                        continue;

                    var succVec = index.FireOmega(srcVec, t);

                    // Because ↓MCS is closed under firing, succVec is always covered by at least one node in MCS.
                    // Select the first covering node in the deterministically sorted MCS.
                    int targetIdx = 0;
                    for (int j = 0; j < nodeCount; j++)
                    {
                        if (BehaviourNetIndex.IsLessOrEqual(succVec, vectors[j]))
                        {
                            targetIdx = j;
                            break;
                        }
                    }

                    var tr = index.Transitions[t];
                    var targetMarking = markings[targetIdx];
                    outList.Add((tr, targetMarking));
                    enList.Add(tr);
                    edges.Add((srcMarking, tr, targetMarking));
                }

                outgoing[i] = Array.AsReadOnly(outList.ToArray());
                enabled[i] = Array.AsReadOnly(enList.ToArray());
            }

            return new PetriCoverabilityGraph(
                this,
                index,
                initialMarking,
                markings[initialNodeIdx],
                markings,
                vectors,
                edges.ToArray(),
                markingToId,
                outgoing,
                enabled);
        }

        /// <summary>
        /// Determines whether this Petri net is bounded from initial marking <paramref name="m0"/> (every place has
        /// a finite upper bound on its token count across all reachable markings).
        /// </summary>
        /// <param name="m0">The initial marking. Must not be <see langword="null"/>.</param>
        /// <returns>
        /// <see langword="true"/> if the net is bounded from <paramref name="m0"/>; otherwise,
        /// <see langword="false"/>.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <see langword="null"/>.</exception>
        /// <remarks>
        /// Decided via <see cref="MinimalCoverabilityGraph(Marking)"/>: a Petri net is bounded if and only if no
        /// <c>ω</c> appears in its coverability set (Karp and Miller, 1969; Murata, 1989, Section IV-B).
        /// </remarks>
        public bool IsBounded(Marking m0)
        {
            if (m0 is null) throw new ArgumentNullException(nameof(m0));
            return MinimalCoverabilityGraph(m0).IsBounded;
        }

        /// <summary>
        /// Computes the exact upper bound on the number of tokens in place <paramref name="p"/> over all markings
        /// reachable from <paramref name="m0"/>, or returns <see langword="null"/> if <paramref name="p"/> is
        /// unbounded.
        /// </summary>
        /// <param name="m0">The initial marking. Must not be <see langword="null"/>.</param>
        /// <param name="p">The place to query. Must not be <see langword="null"/>.</param>
        /// <returns>
        /// The maximum finite token count reachable in <paramref name="p"/>, or <see langword="null"/> if
        /// <paramref name="p"/> can accumulate arbitrarily many tokens. If <paramref name="p"/> is not incident to
        /// any arc in this net, returns its constant initial value <c>m0[p]</c>.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="m0"/> or <paramref name="p"/> is <see langword="null"/>.
        /// </exception>
        /// <remarks>
        /// Decided via <see cref="MinimalCoverabilityGraph(Marking)"/> (Karp and Miller, 1969; Murata, 1989,
        /// Section IV-B).
        /// </remarks>
        public uint? Bound(Marking m0, Place p)
        {
            if (m0 is null) throw new ArgumentNullException(nameof(m0));
            if (p is null) throw new ArgumentNullException(nameof(p));
            if (!_places.Contains(p)) return m0[p];
            return MinimalCoverabilityGraph(m0).Bound(p);
        }

        /// <summary>
        /// Computes the global upper bound on tokens across all places of this Petri net over all markings
        /// reachable from <paramref name="m0"/>, or returns <see langword="null"/> if any place is unbounded.
        /// </summary>
        /// <param name="m0">The initial marking. Must not be <see langword="null"/>.</param>
        /// <returns>
        /// The maximum finite bound across all places in <see cref="Places"/> (or <c>0</c> if the net has no
        /// places), or <see langword="null"/> if the net is unbounded.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <see langword="null"/>.</exception>
        /// <remarks>
        /// Decided via <see cref="MinimalCoverabilityGraph(Marking)"/> (Karp and Miller, 1969; Murata, 1989,
        /// Section IV-B).
        /// </remarks>
        public uint? Bound(Marking m0)
        {
            if (m0 is null) throw new ArgumentNullException(nameof(m0));
            return MinimalCoverabilityGraph(m0).Bound();
        }

        /// <summary>
        /// Determines whether this Petri net is <paramref name="k"/>-bounded from <paramref name="m0"/>, i.e., no
        /// place ever holds more than <paramref name="k"/> tokens in any reachable marking.
        /// </summary>
        /// <param name="m0">The initial marking. Must not be <see langword="null"/>.</param>
        /// <param name="k">The token bound threshold.</param>
        /// <returns>
        /// <see langword="true"/> if the net is bounded and <see cref="Bound(Marking)"/> is at most
        /// <paramref name="k"/>; otherwise, <see langword="false"/>.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <see langword="null"/>.</exception>
        /// <remarks>
        /// Reference: T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE
        /// 77(4), 541-580, 1989, Section IV-B. doi:10.1109/5.24143
        /// </remarks>
        public bool IsKBounded(Marking m0, uint k)
        {
            if (m0 is null) throw new ArgumentNullException(nameof(m0));
            return Bound(m0) is uint bound && bound <= k;
        }

        /// <summary>
        /// Determines whether this Petri net is safe (<c>1</c>-bounded) from <paramref name="m0"/>.
        /// </summary>
        /// <param name="m0">The initial marking. Must not be <see langword="null"/>.</param>
        /// <returns>
        /// <see langword="true"/> if every place holds at most <c>1</c> token in every reachable marking;
        /// otherwise, <see langword="false"/>.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <see langword="null"/>.</exception>
        /// <remarks>
        /// Equivalent to <see cref="IsKBounded(Marking, uint)"/> with <c>k = 1</c> (Murata, 1989, Section IV-B).
        /// </remarks>
        public bool IsSafe(Marking m0) => IsKBounded(m0, 1u);

        /// <summary>
        /// Determines the highest liveness level in Murata's L0–L4 hierarchy held by transition
        /// <paramref name="t"/> from initial marking <paramref name="m0"/>.
        /// </summary>
        /// <param name="m0">
        /// The finite initial marking. Must not be <see langword="null"/> and must not contain <c>ω</c>.
        /// </param>
        /// <param name="t">The transition to classify. Must belong to <see cref="Transitions"/>.</param>
        /// <param name="maxMarkings">
        /// Maximum number of reachable markings to explore for bounded nets. Defaults to <c>1_000_000</c>.
        /// </param>
        /// <returns>
        /// The highest <see cref="LivenessLevel"/> satisfied by <paramref name="t"/>, or
        /// <see cref="LivenessLevel.Unknown"/> if the net is unbounded (or exceeds <paramref name="maxMarkings"/>)
        /// and <paramref name="t"/> is not dead.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="m0"/> or <paramref name="t"/> is <see langword="null"/>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="m0"/> contains <c>ω</c> or <paramref name="t"/> does not belong to this net.
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="maxMarkings"/> is less than <c>1</c>.
        /// </exception>
        /// <remarks>
        /// <para>
        /// For bounded nets (within <paramref name="maxMarkings"/>), liveness is decided exactly from the strongly
        /// connected components (SCCs) of <see cref="ReachabilityGraph(Marking, int)"/>:
        /// <list type="bullet">
        ///   <item><description><see cref="LivenessLevel.L4Live"/> iff every terminal SCC contains an internal edge labelled <c>t</c>.</description></item>
        ///   <item><description><see cref="LivenessLevel.L3"/> iff some SCC contains an internal edge labelled <c>t</c> (including a self-loop). On finite reachability graphs, <see cref="LivenessLevel.L2"/> coincides with <see cref="LivenessLevel.L3"/>.</description></item>
        ///   <item><description><see cref="LivenessLevel.L1"/> iff <c>t</c> labels at least one edge.</description></item>
        ///   <item><description><see cref="LivenessLevel.L0Dead"/> iff <c>t</c> labels no edge.</description></item>
        /// </list>
        /// For unbounded nets (or when <paramref name="maxMarkings"/> is exceeded), <c>t</c> is reported as
        /// <see cref="LivenessLevel.L0Dead"/> iff it labels no edge of <see cref="MinimalCoverabilityGraph(Marking)"/>,
        /// and <see cref="LivenessLevel.Unknown"/> otherwise.
        /// </para>
        /// <para>
        /// Reference: T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE
        /// 77(4), 541-580, 1989, Section IV-C. doi:10.1109/5.24143
        /// </para>
        /// </remarks>
        public LivenessLevel Liveness(Marking m0, Transition t, int maxMarkings = DefaultMaxMarkings)
        {
            if (t is null) throw new ArgumentNullException(nameof(t));
            ValidateFiniteMarkingAndLimit(m0, maxMarkings);

            if (!_transitions.Contains(t))
                throw new ArgumentException($"Transition '{t}' does not belong to Petri net '{Name}'.", nameof(t));

            var levels = LivenessLevels(m0, maxMarkings);
            return levels[t];
        }

        /// <summary>
        /// Classifies the liveness level of every transition in <see cref="Transitions"/> from initial marking
        /// <paramref name="m0"/> according to Murata's L0–L4 hierarchy.
        /// </summary>
        /// <param name="m0">
        /// The finite initial marking. Must not be <see langword="null"/> and must not contain <c>ω</c>.
        /// </param>
        /// <param name="maxMarkings">
        /// Maximum number of reachable markings to explore for bounded nets. Defaults to <c>1_000_000</c>.
        /// </param>
        /// <returns>
        /// A read-only dictionary mapping each transition of this net to its highest <see cref="LivenessLevel"/>
        /// (or <see cref="LivenessLevel.Unknown"/> when undecided on an unbounded or truncated net).
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="m0"/> contains <c>ω</c>.</exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="maxMarkings"/> is less than <c>1</c>.
        /// </exception>
        /// <remarks>
        /// See <see cref="Liveness(Marking, Transition, int)"/> for the exact SCC characterization on bounded nets
        /// and coverability-based dead-transition detection on unbounded nets (Murata, 1989, Section IV-C).
        /// </remarks>
        public IReadOnlyDictionary<Transition, LivenessLevel> LivenessLevels(
            Marking m0,
            int maxMarkings = DefaultMaxMarkings)
        {
            ValidateFiniteMarkingAndLimit(m0, maxMarkings);

            var mcg = MinimalCoverabilityGraph(m0);
            var transitions = mcg.NetIndex.Transitions;
            int tCount = transitions.Length;
            var result = new Dictionary<Transition, LivenessLevel>(tCount);

            if (tCount == 0)
                return result;

            if (!mcg.IsBounded || !TryReachabilityGraph(m0, maxMarkings, out var rg))
            {
                for (int t = 0; t < tCount; t++)
                {
                    result[transitions[t]] = mcg.IsTransitionFireable(t)
                        ? LivenessLevel.Unknown
                        : LivenessLevel.L0Dead;
                }
                return result;
            }

            var scc = rg.GetSccDecomposition();
            int terminalSccCount = scc.TerminalSccIds.Length;

            var firedAtAll = new bool[tCount];
            var inSomeScc = new bool[tCount];
            var terminalHitCount = new int[tCount];
            var lastTerminalSccSeen = new int[tCount];
            Array.Fill(lastTerminalSccSeen, -1);

            for (int c = 0; c < scc.SccCount; c++)
            {
                bool terminal = scc.IsTerminal[c];
                var verts = scc.Sccs[c];
                for (int i = 0; i < verts.Length; i++)
                {
                    int u = verts[i];
                    var adj = rg.IndexedAdjacency[u];
                    for (int j = 0; j < adj.Length; j++)
                    {
                        int tIdx = adj[j].TransitionIndex;
                        int v = adj[j].Target;
                        firedAtAll[tIdx] = true;

                        if (scc.VertexToScc[v] == c)
                        {
                            inSomeScc[tIdx] = true;
                            if (terminal && lastTerminalSccSeen[tIdx] != c)
                            {
                                lastTerminalSccSeen[tIdx] = c;
                                terminalHitCount[tIdx]++;
                            }
                        }
                    }
                }
            }

            for (int t = 0; t < tCount; t++)
            {
                LivenessLevel level;
                if (terminalHitCount[t] == terminalSccCount)
                    level = LivenessLevel.L4Live;
                else if (inSomeScc[t])
                    level = LivenessLevel.L3;
                else if (firedAtAll[t])
                    level = LivenessLevel.L1;
                else
                    level = LivenessLevel.L0Dead;

                result[rg.IndexedTransitions[t]] = level;
            }

            return result;
        }

        /// <summary>
        /// Determines whether this Petri net is live (every transition is <see cref="LivenessLevel.L4Live"/>) from
        /// initial marking <paramref name="m0"/>.
        /// </summary>
        /// <param name="m0">
        /// The finite initial marking. Must not be <see langword="null"/> and must not contain <c>ω</c>.
        /// </param>
        /// <param name="maxMarkings">
        /// Maximum number of reachable markings to explore for bounded nets. Defaults to <c>1_000_000</c>.
        /// </param>
        /// <returns>
        /// <see langword="true"/> if every transition is L4-live (including vacuously when the net has no
        /// transitions); <see langword="false"/> if at least one transition is definitely not L4-live (including a
        /// dead transition in an unbounded net); or <see langword="null"/> if liveness cannot be decided (the net is
        /// unbounded or exceeds <paramref name="maxMarkings"/> and no transition is dead).
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="m0"/> contains <c>ω</c>.</exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="maxMarkings"/> is less than <c>1</c>.
        /// </exception>
        /// <remarks>
        /// Reference: T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE
        /// 77(4), 541-580, 1989, Section IV-C. doi:10.1109/5.24143
        /// </remarks>
        public bool? IsLive(Marking m0, int maxMarkings = DefaultMaxMarkings)
        {
            var levels = LivenessLevels(m0, maxMarkings);
            bool hasUnknown = false;

            foreach (var level in levels.Values)
            {
                if (level == LivenessLevel.Unknown)
                    hasUnknown = true;
                else if (level != LivenessLevel.L4Live)
                    return false;
            }

            return hasUnknown ? null : true;
        }

        /// <summary>
        /// Finds all reachable dead markings (markings at which no transition is enabled) starting from
        /// <paramref name="m0"/>.
        /// </summary>
        /// <param name="m0">
        /// The finite initial marking. Must not be <see langword="null"/> and must not contain <c>ω</c>.
        /// </param>
        /// <param name="maxMarkings">
        /// Maximum number of reachable markings allowed before aborting exploration. Defaults to <c>1_000_000</c>.
        /// </param>
        /// <returns>
        /// A read-only collection of all reachable dead markings in breadth-first discovery order (empty if the net
        /// is deadlock-free).
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="m0"/> contains <c>ω</c>.</exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="maxMarkings"/> is less than <c>1</c>.
        /// </exception>
        /// <exception cref="StateSpaceLimitExceededException">
        /// Thrown when more than <paramref name="maxMarkings"/> reachable markings are discovered (including when
        /// the net is unbounded).
        /// </exception>
        public IReadOnlyCollection<Marking> Deadlocks(Marking m0, int maxMarkings = DefaultMaxMarkings)
        {
            var rg = ReachabilityGraph(m0, maxMarkings);
            var deadlocks = new List<Marking>();

            for (int i = 0; i < rg.Markings.Count; i++)
            {
                if (rg.IndexedAdjacency[i].Length == 0)
                    deadlocks.Add(rg.Markings[i]);
            }

            return Array.AsReadOnly(deadlocks.ToArray());
        }

        /// <summary>
        /// Determines whether this Petri net is deadlock-free from <paramref name="m0"/> (every reachable marking
        /// enables at least one transition).
        /// </summary>
        /// <param name="m0">
        /// The finite initial marking. Must not be <see langword="null"/> and must not contain <c>ω</c>.
        /// </param>
        /// <returns>
        /// <see langword="true"/> if every reachable marking enables at least one transition;
        /// <see langword="false"/> if a reachable dead marking is found; or <see langword="null"/> if deadlock-freeness
        /// could not be decided within the search budget (for example, an unbounded net with no deadlock discovered
        /// within <c>10_000</c> breadth-first markings).
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="m0"/> contains <c>ω</c>.</exception>
        /// <remarks>
        /// <para>
        /// If the net contains an unconditionally enabled transition (no positively weighted input places),
        /// returns <see langword="true"/> immediately even for unbounded nets. Otherwise, boundedness is checked via
        /// <see cref="MinimalCoverabilityGraph(Marking)"/>: for bounded nets, breadth-first search explores up to
        /// <c>1_000_000</c> markings (stopping early upon finding a deadlock); for unbounded nets, breadth-first
        /// search explores up to <c>10_000</c> markings to detect reachable deadlocks, returning
        /// <see langword="false"/> if one is found and <see langword="null"/> otherwise. Use
        /// <see cref="IsDeadlockFree(Marking, int)"/> to specify a custom exploration budget.
        /// </para>
        /// </remarks>
        public bool? IsDeadlockFree(Marking m0)
        {
            ValidateFiniteMarkingAndLimit(m0, DefaultMaxMarkings);

            var index = new BehaviourNetIndex(this);
            if (index.HasUnconditionallyEnabledTransition)
                return true;

            int limit = MinimalCoverabilityGraph(m0).IsBounded
                ? DefaultMaxMarkings
                : DefaultUnboundedDeadlockSearchLimit;

            return SearchDeadlockFreeBfs(index, m0, limit);
        }

        /// <summary>
        /// Determines whether this Petri net is deadlock-free from <paramref name="m0"/> using a custom exploration
        /// limit <paramref name="maxMarkings"/>.
        /// </summary>
        /// <param name="m0">
        /// The finite initial marking. Must not be <see langword="null"/> and must not contain <c>ω</c>.
        /// </param>
        /// <param name="maxMarkings">
        /// Maximum number of reachable markings to inspect via breadth-first search. Must be at least <c>1</c>.
        /// </param>
        /// <returns>
        /// <see langword="true"/> if the entire state space was explored (or an unconditionally enabled transition
        /// exists) with no dead marking; <see langword="false"/> if a reachable dead marking is found within
        /// <paramref name="maxMarkings"/> markings; or <see langword="null"/> if the limit is reached without
        /// encountering a deadlock.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="m0"/> contains <c>ω</c>.</exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="maxMarkings"/> is less than <c>1</c>.
        /// </exception>
        public bool? IsDeadlockFree(Marking m0, int maxMarkings)
        {
            ValidateFiniteMarkingAndLimit(m0, maxMarkings);

            var index = new BehaviourNetIndex(this);
            if (index.HasUnconditionallyEnabledTransition)
                return true;

            return SearchDeadlockFreeBfs(index, m0, maxMarkings);
        }

        /// <summary>
        /// Determines whether this Petri net is reversible from <paramref name="m0"/> (the initial marking
        /// <paramref name="m0"/> is reachable from every reachable marking).
        /// </summary>
        /// <param name="m0">
        /// The finite initial marking. Must not be <see langword="null"/> and must not contain <c>ω</c>.
        /// </param>
        /// <param name="maxMarkings">
        /// Maximum number of reachable markings to explore for bounded nets. Defaults to <c>1_000_000</c>.
        /// </param>
        /// <returns>
        /// <see langword="true"/> if the net is bounded (within <paramref name="maxMarkings"/>) and its reachability
        /// graph is strongly connected; <see langword="false"/> if it is bounded and not strongly connected; or
        /// <see langword="null"/> if the net is unbounded or exceeds <paramref name="maxMarkings"/>.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="m0"/> contains <c>ω</c>.</exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="maxMarkings"/> is less than <c>1</c>.
        /// </exception>
        /// <remarks>
        /// Reference: T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE
        /// 77(4), 541-580, 1989, Section IV-D. doi:10.1109/5.24143
        /// </remarks>
        public bool? IsReversible(Marking m0, int maxMarkings = DefaultMaxMarkings)
        {
            ValidateFiniteMarkingAndLimit(m0, maxMarkings);

            if (!IsBounded(m0))
                return null;

            if (!TryReachabilityGraph(m0, maxMarkings, out var rg))
                return null;

            return rg.GetSccDecomposition().SccCount == 1;
        }

        /// <summary>
        /// Computes the set of home markings of a bounded Petri net from <paramref name="m0"/> — markings that are
        /// reachable from every reachable marking.
        /// </summary>
        /// <param name="m0">
        /// The finite initial marking. Must not be <see langword="null"/> and must not contain <c>ω</c>.
        /// </param>
        /// <param name="maxMarkings">
        /// Maximum number of reachable markings allowed. Defaults to <c>1_000_000</c>.
        /// </param>
        /// <returns>
        /// The markings belonging to the unique terminal SCC of the reachability graph if exactly one terminal SCC
        /// exists; otherwise, an empty collection.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="m0"/> contains <c>ω</c>.</exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="maxMarkings"/> is less than <c>1</c>.
        /// </exception>
        /// <exception cref="NotSupportedException">
        /// Thrown when the net is unbounded from <paramref name="m0"/>. Use
        /// <see cref="TryHomeMarkings(Marking, out IReadOnlyCollection{Marking})"/> to handle unbounded nets
        /// without throwing.
        /// </exception>
        /// <exception cref="StateSpaceLimitExceededException">
        /// Thrown when the net is bounded but has more than <paramref name="maxMarkings"/> reachable markings.
        /// </exception>
        /// <remarks>
        /// On a finite reachability graph, a marking is a home state if and only if the graph has a unique terminal
        /// (bottom) strongly connected component and the marking belongs to it (Murata, 1989, Section IV-D).
        /// </remarks>
        public IReadOnlyCollection<Marking> HomeMarkings(Marking m0, int maxMarkings = DefaultMaxMarkings)
        {
            ValidateFiniteMarkingAndLimit(m0, maxMarkings);

            if (!IsBounded(m0))
            {
                throw new NotSupportedException(
                    "Home markings cannot be computed from a finite reachability graph for an unbounded Petri net. " +
                    "Use TryHomeMarkings to avoid exceptions on unbounded nets.");
            }

            var rg = ReachabilityGraph(m0, maxMarkings);
            return ExtractHomeMarkings(rg);
        }

        /// <summary>
        /// Attempts to compute the set of home markings of this Petri net from <paramref name="m0"/> using the
        /// default limit of <c>1_000_000</c> markings, returning <see langword="false"/> if the net is unbounded or
        /// exceeds the limit.
        /// </summary>
        /// <param name="m0">
        /// The finite initial marking. Must not be <see langword="null"/> and must not contain <c>ω</c>.
        /// </param>
        /// <param name="homeMarkings">
        /// When this method returns <see langword="true"/>, contains the home markings (possibly empty if multiple
        /// terminal SCCs exist); otherwise, <see langword="null"/>.
        /// </param>
        /// <returns>
        /// <see langword="true"/> if the net is bounded and its reachability graph fit within <c>1_000_000</c>
        /// markings; otherwise, <see langword="false"/>.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="m0"/> contains <c>ω</c>.</exception>
        public bool TryHomeMarkings(
            Marking m0,
            [NotNullWhen(true)] out IReadOnlyCollection<Marking>? homeMarkings) =>
            TryHomeMarkings(m0, DefaultMaxMarkings, out homeMarkings);

        /// <summary>
        /// Attempts to compute the set of home markings of this Petri net from <paramref name="m0"/> up to
        /// <paramref name="maxMarkings"/> reachable markings, returning <see langword="false"/> if the net is
        /// unbounded or exceeds <paramref name="maxMarkings"/>.
        /// </summary>
        /// <param name="m0">
        /// The finite initial marking. Must not be <see langword="null"/> and must not contain <c>ω</c>.
        /// </param>
        /// <param name="maxMarkings">Maximum number of reachable markings allowed. Must be at least <c>1</c>.</param>
        /// <param name="homeMarkings">
        /// When this method returns <see langword="true"/>, contains the home markings (possibly empty if multiple
        /// terminal SCCs exist); otherwise, <see langword="null"/>.
        /// </param>
        /// <returns>
        /// <see langword="true"/> if the net is bounded and its reachability graph fit within
        /// <paramref name="maxMarkings"/> markings; otherwise, <see langword="false"/>.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="m0"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="m0"/> contains <c>ω</c>.</exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="maxMarkings"/> is less than <c>1</c>.
        /// </exception>
        public bool TryHomeMarkings(
            Marking m0,
            int maxMarkings,
            [NotNullWhen(true)] out IReadOnlyCollection<Marking>? homeMarkings)
        {
            ValidateFiniteMarkingAndLimit(m0, maxMarkings);

            if (!IsBounded(m0) || !TryReachabilityGraph(m0, maxMarkings, out var rg))
            {
                homeMarkings = null;
                return false;
            }

            homeMarkings = ExtractHomeMarkings(rg);
            return true;
        }

        private static IReadOnlyCollection<Marking> ExtractHomeMarkings(PetriReachabilityGraph rg)
        {
            var scc = rg.GetSccDecomposition();
            if (scc.TerminalSccIds.Length != 1)
                return Array.Empty<Marking>();

            var verts = scc.Sccs[scc.TerminalSccIds[0]];
            var result = new Marking[verts.Length];
            for (int i = 0; i < verts.Length; i++)
                result[i] = rg.Markings[verts[i]];

            return Array.AsReadOnly(result);
        }

        private static bool? SearchDeadlockFreeBfs(BehaviourNetIndex index, Marking m0, int maxMarkings)
        {
            var initialVec = index.ToFiniteVector(m0);
            var visited = new HashSet<uint[]>(BehaviourNetIndex.FiniteVectorEqualityComparer.Instance)
            {
                initialVec
            };
            var queue = new Queue<uint[]>();
            queue.Enqueue(initialVec);

            int tCount = index.Transitions.Length;
            bool limitHit = false;

            while (queue.Count > 0)
            {
                var u = queue.Dequeue();
                bool anyEnabled = false;

                for (int t = 0; t < tCount; t++)
                {
                    if (!index.IsEnabledFinite(u, t))
                        continue;

                    anyEnabled = true;
                    var next = index.FireFinite(u, t);
                    if (!visited.Contains(next))
                    {
                        if (visited.Count >= maxMarkings)
                        {
                            limitHit = true;
                        }
                        else
                        {
                            visited.Add(next);
                            queue.Enqueue(next);
                        }
                    }
                }

                if (!anyEnabled)
                    return false;
            }

            return limitHit ? null : true;
        }

        private static void ValidateFiniteMarkingAndLimit(Marking m0, int maxMarkings)
        {
            if (m0 is null) throw new ArgumentNullException(nameof(m0));
            if (maxMarkings < 1)
                throw new ArgumentOutOfRangeException(nameof(maxMarkings), maxMarkings, "maxMarkings must be at least 1.");
            if (BehaviourNetIndex.ContainsOmega(m0))
                throw new ArgumentException("The initial marking must not contain ω (null) tokens.", nameof(m0));
        }
    }
}
