#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using UltraDES.PetriNets.Behaviour;

namespace UltraDES.PetriNets.Diagnosis
{
    /// <summary>
    /// The basis reachability graph (BRG) of a labelled Petri net system with an acyclic unobservable subnet:
    /// a deterministic graph whose nodes are the reachable basis markings and whose arcs are labelled with an
    /// observable event, the firing observable transition and a minimal e-vector. Introduced by M. P. Cabasino,
    /// A. Giua and C. Seatzu, "Fault detection for discrete event systems using Petri nets with unobservable
    /// transitions", Automatica 46(9):1531-1539, 2010, doi:10.1016/j.automatica.2010.06.013 (Definition 5.1,
    /// Algorithm 5.2), and extended to labelled nets in M. P. Cabasino, A. Giua, M. Pocci and C. Seatzu,
    /// "Discrete event diagnosis using labeled Petri nets. An application to manufacturing systems",
    /// Control Engineering Practice 19(9):989-1001, 2011.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each node (basis marking) is tagged with a binary vector indicating, for every fault class, whether a
    /// fault of that class may fire from the marking through unobservable transitions only (the constraint
    /// set <c>T_i(M)</c> of Proposition 4.5). Building the graph moves the computation of minimal explanations
    /// and of these feasibility tests off-line; on-line diagnosis then only walks the graph
    /// (Algorithm 5.4), accumulating j-vectors along the observed word.
    /// </para>
    /// <para>
    /// The graph is finite for bounded net systems. J-vectors are <em>not</em> stored on nodes: in a cyclic
    /// BRG the same basis marking may be reached with different j-vectors for different observed words
    /// (Example 5.6 of the 2010 paper), so they are tracked on-line by <see cref="Diagnose"/>.
    /// </para>
    /// <para>
    /// Obtain an instance with <see cref="BasisMarkingDiagnoser.BuildBasisReachabilityGraph"/>.
    /// </para>
    /// </remarks>
    public sealed class BasisReachabilityGraph
    {
        private readonly BasisMarkingDiagnoser _diagnoser;
        private readonly Dictionary<uint[], List<BasisReachabilityEdge>> _edgesFrom;

        internal BasisReachabilityGraph(
            BasisMarkingDiagnoser diagnoser,
            Marking initialMarking,
            IReadOnlyCollection<Marking> markings,
            IReadOnlyDictionary<Marking, IReadOnlyDictionary<string, bool>> faultFeasibility,
            IReadOnlyCollection<BasisReachabilityEdge> edges)
        {
            _diagnoser = diagnoser;
            InitialMarking = initialMarking;
            Markings = markings;
            FaultFeasibility = faultFeasibility;
            Edges = edges;

            _edgesFrom = new Dictionary<uint[], List<BasisReachabilityEdge>>(
                BehaviourNetIndex.FiniteVectorEqualityComparer.Instance);
            foreach (var edge in edges)
            {
                var key = diagnoser.ToVector(edge.From);
                if (!_edgesFrom.TryGetValue(key, out var list))
                {
                    list = new List<BasisReachabilityEdge>();
                    _edgesFrom[key] = list;
                }
                list.Add(edge);
            }
        }

        /// <summary>Gets the initial basis marking (the net's initial marking with an empty observation).</summary>
        public Marking InitialMarking { get; }

        /// <summary>Gets all reachable basis markings (the graph nodes), in breadth-first discovery order.</summary>
        public IReadOnlyCollection<Marking> Markings { get; }

        /// <summary>
        /// Gets the binary fault-feasibility tag of every node: for each basis marking and each fault class
        /// name, <c>true</c> if a fault of that class may fire from the marking through unobservable
        /// transitions only (the constraint set <c>T_i(M)</c> of Proposition 4.5 is feasible).
        /// </summary>
        public IReadOnlyDictionary<Marking, IReadOnlyDictionary<string, bool>> FaultFeasibility { get; }

        /// <summary>Gets all arcs of the graph, in breadth-first discovery order.</summary>
        public IReadOnlyCollection<BasisReachabilityEdge> Edges { get; }

        /// <summary>
        /// Returns the arcs leaving the basis marking <paramref name="marking"/>.
        /// </summary>
        /// <param name="marking">A finite marking. Must not be <c>null</c> and must not contain <c>ω</c>.</param>
        /// <returns>
        /// The arcs whose source equals <paramref name="marking"/>, or an empty collection if the marking is
        /// not a node of the graph or has no outgoing arcs.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="marking"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="marking"/> contains <c>ω</c>.</exception>
        public IReadOnlyCollection<BasisReachabilityEdge> EdgesFrom(Marking marking)
        {
            if (marking is null) throw new ArgumentNullException(nameof(marking));
            if (marking.HasOmega)
                throw new ArgumentException("Marking must be finite (no ω).", nameof(marking));
            return EdgesFromVector(_diagnoser.ToVector(marking));
        }

        /// <summary>
        /// Computes the diagnosis state of every fault class for the observed word
        /// <paramref name="observedWord"/> by walking the graph (Algorithm 5.4 of Cabasino et al. 2010),
        /// accumulating j-vectors on-line. The result equals
        /// <see cref="BasisMarkingDiagnoser.Diagnose"/> for the same word.
        /// </summary>
        /// <param name="observedWord">
        /// The observed word as a sequence of observable event labels. Must not be <c>null</c> or contain
        /// <c>null</c> or <see cref="Epsilon.EpsilonEvent"/> elements.
        /// </param>
        /// <returns>
        /// A read-only dictionary mapping each fault class name to its <see cref="DiagnosisState"/>, in
        /// ordinal class-name order.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="observedWord"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="observedWord"/> contains a <c>null</c> or silent event.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the observed word is not generatable by the net (no path in the graph produces it).
        /// </exception>
        public IReadOnlyDictionary<string, DiagnosisState> Diagnose(IEnumerable<AbstractEvent> observedWord)
        {
            var events = BasisMarkingDiagnoser.ValidateWord(observedWord);
            var states = _diagnoser.InitialStates();
            foreach (var ev in events)
            {
                var candidates = new List<(uint[] Marking, int[] JVector)>();
                foreach (var (m, y) in states)
                {
                    foreach (var edge in EdgesFromVector(m))
                    {
                        if (!edge.Event.Equals(ev)) continue;
                        var e = _diagnoser.ToVector(edge.Explanation);
                        var y2 = (int[])y.Clone();
                        for (int i = 0; i < y2.Length; i++) y2[i] += e[i];
                        candidates.Add((_diagnoser.ToVector(edge.To), y2));
                    }
                }
                states = _diagnoser.FilterMinimal(candidates);
            }

            return _diagnoser.DiagnoseStates(states);
        }

        internal IReadOnlyList<BasisReachabilityEdge> EdgesFromVector(uint[] marking) =>
            _edgesFrom.TryGetValue(marking, out var list) ? list : (IReadOnlyList<BasisReachabilityEdge>)Array.Empty<BasisReachabilityEdge>();
    }
}
