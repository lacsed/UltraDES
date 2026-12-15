#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UltraDES.PetriNets.Behaviour;
using UltraDES.Systems;

namespace UltraDES.PetriNets
{
    /// <summary>
    /// Represents the explicit finite reachability graph <c>RG(N, M_0)</c> of a marked <see cref="PetriNet"/>,
    /// exposing all reachable markings, directed transition edges, deterministic successor lookup, and the
    /// <see cref="IFiniteTransitionSystem{TState, TLabel}"/> and
    /// <see cref="IDeterministicTransitionSystem{TState, TLabel}"/> interfaces.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every reachable marking in the graph is treated as marked (<see cref="IsMarked(Marking)"/> returns
    /// <see langword="true"/> for every marking in <see cref="Markings"/>), matching the prefix-closed language
    /// semantics <c>L(N, M_0)</c>.
    /// </para>
    /// <para>
    /// Markings are discovered in deterministic breadth-first order starting from <see cref="Initial"/>, with
    /// transitions explored in ordinal order of their aliases.
    /// </para>
    /// <para>
    /// Reference: T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE 77(4),
    /// 541-580, 1989, Section IV. doi:10.1109/5.24143
    /// </para>
    /// </remarks>
    public sealed class PetriReachabilityGraph
        : IFiniteTransitionSystem<Marking, Transition>,
          IDeterministicTransitionSystem<Marking, Transition>
    {
        private readonly Dictionary<Marking, int> _markingToId;
        private readonly IReadOnlyList<(Transition Transition, Marking Target)>[] _outgoing;
        private readonly IReadOnlyList<Transition>[] _enabled;
        private readonly Dictionary<Transition, Marking>[] _transitionMap;
        private readonly (int TransitionIndex, int Target)[][] _indexedAdjacency;
        private readonly Transition[] _transitions;
        private readonly Dictionary<Transition, int> _transitionToIndex;
        private BehaviourSccResult? _sccCache;

        internal PetriReachabilityGraph(
            PetriNet net,
            Marking initial,
            Marking[] markings,
            (Marking Source, Transition Transition, Marking Target)[] edges,
            Dictionary<Marking, int> markingToId,
            IReadOnlyList<(Transition Transition, Marking Target)>[] outgoing,
            IReadOnlyList<Transition>[] enabled,
            Dictionary<Transition, Marking>[] transitionMap,
            (int TransitionIndex, int Target)[][] indexedAdjacency,
            Transition[] transitions,
            Dictionary<Transition, int> transitionToIndex)
        {
            Net = net;
            Name = net.Name;
            Initial = initial;
            Markings = Array.AsReadOnly(markings);
            Edges = Array.AsReadOnly(edges);
            Alphabet = Array.AsReadOnly(transitions);
            _markingToId = markingToId;
            _outgoing = outgoing;
            _enabled = enabled;
            _transitionMap = transitionMap;
            _indexedAdjacency = indexedAdjacency;
            _transitions = transitions;
            _transitionToIndex = transitionToIndex;
        }

        /// <summary>Gets the underlying <see cref="PetriNet"/>.</summary>
        public PetriNet Net { get; }

        /// <summary>Gets the name of this reachability graph (inherited from <see cref="PetriNet.Name"/>).</summary>
        public string Name { get; }

        /// <summary>Gets the normalized initial marking <c>M_0</c> from which exploration started.</summary>
        public Marking Initial { get; }

        /// <summary>
        /// Gets all reachable markings in deterministic breadth-first discovery order, starting with
        /// <see cref="Initial"/>.
        /// </summary>
        public IReadOnlyList<Marking> Markings { get; }

        /// <summary>
        /// Gets all directed edges <c>(Source, Transition, Target)</c> of the reachability graph.
        /// </summary>
        public IReadOnlyList<(Marking Source, Transition Transition, Marking Target)> Edges { get; }

        /// <summary>Gets the transitions of the Petri net in deterministic ordinal alias order.</summary>
        public IReadOnlyList<Transition> Alphabet { get; }

        /// <summary>Gets the number of reachable markings in the graph.</summary>
        public int MarkingCount => Markings.Count;

        /// <summary>Gets the number of directed transition edges in the graph.</summary>
        public int EdgeCount => Edges.Count;

        /// <summary>
        /// Determines whether <paramref name="marking"/> is present in this reachability graph.
        /// </summary>
        /// <param name="marking">The marking to test. Must not be <see langword="null"/>.</param>
        /// <returns><see langword="true"/> if <paramref name="marking"/> is reachable; otherwise, <see langword="false"/>.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="marking"/> is <see langword="null"/>.</exception>
        public bool ContainsMarking(Marking marking)
        {
            if (marking is null) throw new ArgumentNullException(nameof(marking));
            return _markingToId.ContainsKey(marking);
        }

        /// <summary>
        /// Returns all outgoing edges <c>(Transition, Target)</c> from <paramref name="marking"/>.
        /// </summary>
        /// <param name="marking">The source marking. Must not be <see langword="null"/>.</param>
        /// <returns>
        /// A read-only list of outgoing edges, or an empty list if <paramref name="marking"/> is dead or not in
        /// this reachability graph.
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
        /// Returns all transitions enabled at <paramref name="marking"/> in this reachability graph.
        /// </summary>
        /// <param name="marking">The marking to inspect. Must not be <see langword="null"/>.</param>
        /// <returns>
        /// A read-only list of enabled transitions in ordinal alias order, or an empty list if
        /// <paramref name="marking"/> is dead or not in this reachability graph.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="marking"/> is <see langword="null"/>.</exception>
        public IReadOnlyList<Transition> Enabled(Marking marking)
        {
            if (marking is null) throw new ArgumentNullException(nameof(marking));
            return _markingToId.TryGetValue(marking, out int id)
                ? _enabled[id]
                : Array.Empty<Transition>();
        }

        /// <summary>
        /// Attempts to look up the unique successor marking obtained by firing <paramref name="transition"/> from
        /// <paramref name="marking"/>.
        /// </summary>
        /// <param name="marking">The source marking. Must not be <see langword="null"/>.</param>
        /// <param name="transition">The transition to fire. Must not be <see langword="null"/>.</param>
        /// <param name="target">
        /// When this method returns <see langword="true"/>, contains the successor marking; otherwise,
        /// <see langword="null"/>.
        /// </param>
        /// <returns>
        /// <see langword="true"/> if <paramref name="marking"/> belongs to this graph and
        /// <paramref name="transition"/> is enabled at it; otherwise, <see langword="false"/>.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="marking"/> or <paramref name="transition"/> is <see langword="null"/>.
        /// </exception>
        public bool TryGetSuccessor(Marking marking, Transition transition, [MaybeNullWhen(false)] out Marking target)
        {
            if (marking is null) throw new ArgumentNullException(nameof(marking));
            if (transition is null) throw new ArgumentNullException(nameof(transition));

            if (_markingToId.TryGetValue(marking, out int id) &&
                _transitionMap[id].TryGetValue(transition, out var next))
            {
                target = next;
                return true;
            }

            target = null;
            return false;
        }

        /// <summary>
        /// Returns the successor marking(s) reached from <paramref name="marking"/> by firing
        /// <paramref name="transition"/> (at most one, since firing a named transition is deterministic).
        /// </summary>
        /// <param name="marking">The source marking. Must not be <see langword="null"/>.</param>
        /// <param name="transition">The transition to fire. Must not be <see langword="null"/>.</param>
        /// <returns>
        /// A singleton sequence containing the successor marking when defined; otherwise, an empty sequence.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="marking"/> or <paramref name="transition"/> is <see langword="null"/>.
        /// </exception>
        public IEnumerable<Marking> Successors(Marking marking, Transition transition)
        {
            if (TryGetSuccessor(marking, transition, out var next))
                return new[] { next };
            return Array.Empty<Marking>();
        }

        /// <summary>
        /// Returns whether <paramref name="marking"/> is a marked (accepting) state of this transition system.
        /// Every reachable marking in <see cref="Markings"/> is marked.
        /// </summary>
        /// <param name="marking">The marking to test. Must not be <see langword="null"/>.</param>
        /// <returns>
        /// <see langword="true"/> if <paramref name="marking"/> belongs to this reachability graph; otherwise,
        /// <see langword="false"/>.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="marking"/> is <see langword="null"/>.</exception>
        public bool IsMarked(Marking marking) => ContainsMarking(marking);

        internal BehaviourSccResult GetSccDecomposition()
        {
            return _sccCache ??= BehaviourScc.Compute(Markings.Count, _indexedAdjacency);
        }

        internal (int TransitionIndex, int Target)[][] IndexedAdjacency => _indexedAdjacency;
        internal Transition[] IndexedTransitions => _transitions;
        internal Dictionary<Transition, int> TransitionToIndex => _transitionToIndex;

        #region IFiniteTransitionSystem / IDeterministicTransitionSystem

        IEnumerable<Transition> ITransitionRelation<Marking, Transition>.Alphabet => Alphabet;

        IEnumerable<Transition> ITransitionRelation<Marking, Transition>.Enabled(Marking state) => Enabled(state);

        IEnumerable<Marking> ITransitionRelation<Marking, Transition>.Successors(Marking state, Transition label) =>
            Successors(state, label);

        bool IDeterministicTransitionRelation<Marking, Transition>.TryStep(
            Marking state,
            Transition label,
            [MaybeNullWhen(false)] out Marking next) =>
            TryGetSuccessor(state, label, out next);

        IEnumerable<Marking> ILabelledTransitionSystem<Marking, Transition>.InitialStates => new[] { Initial };

        Marking IDeterministicTransitionSystem<Marking, Transition>.InitialState => Initial;

        bool ILabelledTransitionSystem<Marking, Transition>.IsMarked(Marking state) => IsMarked(state);

        IEnumerable<Marking> IFiniteTransitionSystem<Marking, Transition>.States => Markings;

        IEnumerable<(Marking Source, Transition Label, Marking Target)> IFiniteTransitionSystem<Marking, Transition>.Edges
        {
            get
            {
                foreach (var (source, transition, target) in Edges)
                    yield return (source, transition, target);
            }
        }

        #endregion
    }
}
