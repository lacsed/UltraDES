#nullable enable
using System;
using System.Collections.Generic;
using UltraDES.PetriNets.Behaviour;

namespace UltraDES.PetriNets
{
    /// <summary>
    /// Represents the minimal coverability graph of a marked <see cref="PetriNet"/>, whose vertices form the unique
    /// Minimal Coverability Set (MCS) — the finite antichain of maximal <c>ω</c>-markings with the same downward
    /// closure as the full reachable marking set — together with deterministic coverability edges among them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Computed via Karp-Miller exploration with monotone pruning (Reynier and Servais, 2011/2013), avoiding the
    /// incompleteness flaw of Finkel's original minimal coverability tree algorithm identified by Finkel, Geeraerts,
    /// Raskin, and Van Begin (2006).
    /// </para>
    /// <para>
    /// Edge convention: for every node <c>m</c> in <see cref="Markings"/> and every transition <c>t</c> enabled at
    /// <c>m</c>, the <c>ω</c>-successor <c>m' = Fire(m, t)</c> is guaranteed to be covered by at least one node in
    /// <see cref="Markings"/>. If <c>m'</c> belongs to <see cref="Markings"/>, the edge targets <c>m'</c> uniquely;
    /// otherwise, the edge deterministically targets the first node in the lexicographically sorted
    /// <see cref="Markings"/> list that covers <c>m'</c>.
    /// </para>
    /// <para>
    /// References:
    /// P.-A. Reynier and F. Servais, "Minimal coverability set for Petri nets: Karp and Miller algorithm with
    /// pruning", Fundamenta Informaticae 122(1-2), 1-30, 2013 (conference version: Petri Nets 2011, LNCS 6709);
    /// A. Finkel, "The minimal coverability graph for Petri nets", LNCS 674, 210-243, 1993 (APN 1991);
    /// A. Finkel, G. Geeraerts, J.-F. Raskin, and L. Van Begin, "On the ω-language expressive power of extended
    /// Petri nets", Theoretical Computer Science 356(3), 374-386, 2006;
    /// R. M. Karp and R. E. Miller, "Parallel program schemata", J. Comput. Syst. Sci. 3(2), 147-195, 1969.
    /// </para>
    /// </remarks>
    public sealed class PetriCoverabilityGraph
    {
        private readonly BehaviourNetIndex _index;
        private readonly long[][] _vectors;
        private readonly Dictionary<Marking, int> _markingToId;
        private readonly IReadOnlyList<(Transition Transition, Marking Target)>[] _outgoing;
        private readonly IReadOnlyList<Transition>[] _enabled;
        private readonly uint?[] _placeBounds;
        private readonly uint? _overallBound;

        internal PetriCoverabilityGraph(
            PetriNet net,
            BehaviourNetIndex index,
            Marking initialMarking,
            Marking initialNode,
            Marking[] markings,
            long[][] vectors,
            (Marking Source, Transition Transition, Marking Target)[] edges,
            Dictionary<Marking, int> markingToId,
            IReadOnlyList<(Transition Transition, Marking Target)>[] outgoing,
            IReadOnlyList<Transition>[] enabled)
        {
            Net = net;
            Name = net.Name;
            _index = index;
            InitialMarking = initialMarking;
            InitialNode = initialNode;
            Markings = Array.AsReadOnly(markings);
            _vectors = vectors;
            Edges = Array.AsReadOnly(edges);
            _markingToId = markingToId;
            _outgoing = outgoing;
            _enabled = enabled;

            int placeCount = index.Places.Length;
            _placeBounds = new uint?[placeCount];
            bool bounded = true;
            uint maxAll = 0u;

            for (int p = 0; p < placeCount; p++)
            {
                uint maxP = 0u;
                bool pUnbounded = false;
                for (int i = 0; i < vectors.Length; i++)
                {
                    long v = vectors[i][p];
                    if (v == BehaviourNetIndex.Omega)
                    {
                        pUnbounded = true;
                        bounded = false;
                        break;
                    }
                    if ((uint)v > maxP)
                        maxP = (uint)v;
                }

                _placeBounds[p] = pUnbounded ? null : maxP;
                if (!pUnbounded && maxP > maxAll)
                    maxAll = maxP;
            }

            IsBounded = bounded;
            _overallBound = bounded ? maxAll : null;
        }

        /// <summary>Gets the underlying <see cref="PetriNet"/>.</summary>
        public PetriNet Net { get; }

        /// <summary>Gets the name of this coverability graph (inherited from <see cref="PetriNet.Name"/>).</summary>
        public string Name { get; }

        /// <summary>Gets the normalized initial marking <c>M_0</c> from which coverability was computed.</summary>
        public Marking InitialMarking { get; }

        /// <summary>
        /// Gets the deterministic node in <see cref="Markings"/> that covers <see cref="InitialMarking"/>.
        /// Equals <see cref="InitialMarking"/> whenever <see cref="InitialMarking"/> is maximal in the coverability
        /// set.
        /// </summary>
        public Marking InitialNode { get; }

        /// <summary>
        /// Gets the Minimal Coverability Set (MCS): the finite antichain of maximal <c>ω</c>-markings, sorted
        /// deterministically in lexicographic order over the net's places.
        /// </summary>
        public IReadOnlyList<Marking> Markings { get; }

        /// <summary>
        /// Gets all directed coverability edges <c>(Source, Transition, Target)</c> among nodes of
        /// <see cref="Markings"/>.
        /// </summary>
        /// <remarks>
        /// For each node <c>m</c> and enabled transition <c>t</c>, <c>Target</c> is the first node in
        /// <see cref="Markings"/> covering <c>Fire(m, t)</c>.
        /// </remarks>
        public IReadOnlyList<(Marking Source, Transition Transition, Marking Target)> Edges { get; }

        /// <summary>Gets the number of nodes in the Minimal Coverability Set.</summary>
        public int MarkingCount => Markings.Count;

        /// <summary>Gets the number of directed edges in this minimal coverability graph.</summary>
        public int EdgeCount => Edges.Count;

        /// <summary>
        /// Gets a value indicating whether the net is bounded from <see cref="InitialMarking"/>, i.e., no marking
        /// in <see cref="Markings"/> contains <c>ω</c> (<see langword="null"/>).
        /// </summary>
        public bool IsBounded { get; }

        /// <summary>
        /// Determines whether <paramref name="marking"/> is one of the maximal nodes in <see cref="Markings"/>.
        /// </summary>
        /// <param name="marking">The marking to test. Must not be <see langword="null"/>.</param>
        /// <returns><see langword="true"/> if <paramref name="marking"/> is a node of this graph; otherwise, <see langword="false"/>.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="marking"/> is <see langword="null"/>.</exception>
        public bool ContainsMarking(Marking marking)
        {
            if (marking is null) throw new ArgumentNullException(nameof(marking));
            return _markingToId.ContainsKey(marking);
        }

        /// <summary>
        /// Determines whether <paramref name="marking"/> is covered by at least one node in <see cref="Markings"/>
        /// (i.e., there exists <c>m ∈ Markings</c> such that <c>marking &lt;= m</c> on all places of
        /// <see cref="Net"/>).
        /// </summary>
        /// <param name="marking">The marking (finite or <c>ω</c>-marking) to check. Must not be <see langword="null"/>.</param>
        /// <returns><see langword="true"/> if <paramref name="marking"/> is coverable; otherwise, <see langword="false"/>.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="marking"/> is <see langword="null"/>.</exception>
        public bool Covers(Marking marking)
        {
            if (marking is null) throw new ArgumentNullException(nameof(marking));
            var vec = _index.ToOmegaVector(marking);
            for (int i = 0; i < _vectors.Length; i++)
            {
                if (BehaviourNetIndex.IsLessOrEqual(vec, _vectors[i]))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Returns the upper bound on tokens in <paramref name="place"/> over all reachable markings, or
        /// <see langword="null"/> if <paramref name="place"/> is unbounded.
        /// </summary>
        /// <param name="place">The place to query. Must not be <see langword="null"/>.</param>
        /// <returns>
        /// The maximum finite token count reachable in <paramref name="place"/>, <see langword="null"/> if
        /// unbounded, or <c>0</c> if <paramref name="place"/> does not belong to <see cref="Net"/>.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="place"/> is <see langword="null"/>.</exception>
        public uint? Bound(Place place)
        {
            if (place is null) throw new ArgumentNullException(nameof(place));
            return _index.PlaceToIndex.TryGetValue(place, out int pIdx) ? _placeBounds[pIdx] : 0u;
        }

        /// <summary>
        /// Returns the maximum token bound across all places of <see cref="Net"/>, or <see langword="null"/> if
        /// the net is unbounded.
        /// </summary>
        /// <returns>
        /// The largest finite bound across all places (or <c>0</c> if the net has no places), or
        /// <see langword="null"/> if any place is unbounded.
        /// </returns>
        public uint? Bound() => _overallBound;

        /// <summary>
        /// Returns all outgoing coverability edges <c>(Transition, Target)</c> from <paramref name="marking"/>.
        /// </summary>
        /// <param name="marking">The source node. Must not be <see langword="null"/>.</param>
        /// <returns>
        /// A read-only list of outgoing edges, or an empty list if <paramref name="marking"/> has no enabled
        /// transitions or is not a node of this graph.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="marking"/> is <see langword="null"/>.</exception>
        public IReadOnlyList<(Transition Transition, Marking Target)> OutgoingEdges(Marking marking)
        {
            if (marking is null) throw new ArgumentNullException(nameof(marking));
            return _markingToId.TryGetValue(marking, out int id)
                ? _outgoing[id]
                : Array.Empty<(Transition, Marking)>();
        }

        /// <summary>
        /// Returns all transitions enabled at <paramref name="marking"/> in this coverability graph.
        /// </summary>
        /// <param name="marking">The node to inspect. Must not be <see langword="null"/>.</param>
        /// <returns>
        /// A read-only list of enabled transitions in ordinal alias order, or an empty list if
        /// <paramref name="marking"/> has no enabled transitions or is not a node of this graph.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="marking"/> is <see langword="null"/>.</exception>
        public IReadOnlyList<Transition> Enabled(Marking marking)
        {
            if (marking is null) throw new ArgumentNullException(nameof(marking));
            return _markingToId.TryGetValue(marking, out int id)
                ? _enabled[id]
                : Array.Empty<Transition>();
        }

        internal bool IsTransitionFireable(int transitionIndex)
        {
            for (int i = 0; i < _vectors.Length; i++)
            {
                if (_index.IsEnabledOmega(_vectors[i], transitionIndex))
                    return true;
            }
            return false;
        }

        internal BehaviourNetIndex NetIndex => _index;
    }
}
