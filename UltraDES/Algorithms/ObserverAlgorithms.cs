using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES
{
    /// <summary>
    /// Provides extension and utility methods for verifying and enforcing the natural observer property of a natural
    /// projection on a <see cref="DeterministicFiniteAutomaton"/>, together with Tarjan's strongly connected components
    /// algorithm and SCC quotient automaton construction.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A natural projection <c>P: Sigma* -&gt; Sigma_r*</c> onto a set of relevant events <c>Sigma_r</c> satisfies the
    /// observer property for an automaton <c>G</c> when every extension in <c>P(L_m(G))</c> of an observed string
    /// <c>P(s)</c> can be realized in <c>G</c> from <c>s</c> itself, preserving nonblocking and enabling faithful
    /// high-level abstractions in hierarchical and modular supervisory control.
    /// </para>
    /// <para>
    /// References:
    /// L. Feng and W. M. Wonham, "On the Computation of Natural Observers in Discrete-Event Systems",
    /// Discrete Event Dynamic Systems 20(1), 63-102, 2010 (online 2008). doi:10.1007/s10626-008-0054-3;
    /// R. E. Tarjan, "Depth-First Search and Linear Graph Algorithms",
    /// SIAM Journal on Computing 1(2), 146-160, 1972. doi:10.1137/0201010
    /// </para>
    /// </remarks>
    public static class ObserverAlgorithms
    {
        /// <summary>
        /// Verifies whether the natural projection of <paramref name="G"/> onto <paramref name="relevantArray"/>
        /// satisfies the observer property (with respect to both generated and marked languages), constructing the
        /// verifier automaton in <paramref name="Vg"/>.
        /// </summary>
        /// <param name="G">
        /// The deterministic finite automaton to verify. Must not be <c>null</c>, and its
        /// <see cref="DeterministicFiniteAutomaton.InitialState"/> must be either marked or incident to at least one
        /// transition in <paramref name="G"/>.
        /// </param>
        /// <param name="relevantArray">
        /// The array of relevant (projected) events <c>Sigma_r</c>. Must not be <c>null</c>.
        /// </param>
        /// <param name="Vg">
        /// When this method returns, receives a newly constructed <see cref="NondeterministicFiniteAutomaton"/> named
        /// <c>OBS({G})</c> containing the explored verifier transitions (partial if <paramref name="returnOnDead"/> is
        /// <c>true</c> and a violation is detected early). Its
        /// <see cref="NondeterministicFiniteAutomaton.InitialState"/> is set to <c>G.InitialState</c>.
        /// </param>
        /// <param name="returnOnDead">
        /// If <c>true</c> (default), terminates immediately after the first breadth-first layer that reaches the
        /// violation state <c>DEAD</c>; if <c>false</c>, explores the entire reachable verifier graph before returning.
        /// </param>
        /// <returns>
        /// <c>true</c> if the natural projection of <paramref name="G"/> onto <paramref name="relevantArray"/>
        /// satisfies the observer property (the <c>DEAD</c> state is unreachable); otherwise, <c>false</c>.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="relevantArray"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when <c>G.InitialState</c> is unmarked and has no incident transitions in <paramref name="G"/>,
        /// preventing <see cref="StronglyConnectedComponentsAutomaton"/> from locating its macro-state.
        /// </exception>
        /// <remarks>
        /// <para>
        /// <b>Algorithm:</b> Adds a synthetic controllable event <c>"Tau"</c> to the relevant event set and attaches a
        /// self-loop <c>(q, Tau, q)</c> to every marked state of <paramref name="G"/> so that marked-language
        /// preservation is encoded as a relevant event. Next, collapses strongly connected components of irrelevant
        /// (<c>G.Events \ relevant</c>) transitions into macro-states via
        /// <see cref="StronglyConnectedComponentsAutomaton"/>, yielding a condensed automaton <c>M</c> with no
        /// irrelevant self-loops. A layer-by-layer breadth-first search then explores unordered state pairs
        /// <c>(q1, q2)</c> starting from <c>(M.initial, M.initial)</c>:
        /// </para>
        /// <list type="bullet">
        ///   <item><description>For a relevant event enabled at both <c>q1</c> and <c>q2</c>, synchronous transitions <c>(q1, q2) -sigma-&gt; (d1, d2)</c> are added.</description></item>
        ///   <item><description>For a relevant event enabled at only one component while the other component has no enabled irrelevant events, a transition to the synthetic marked state <c>"DEAD"</c> is added, witnessing an observer-property violation.</description></item>
        ///   <item><description>For an irrelevant event, asynchronous transitions <c>(q1, q2) -sigma-&gt; (d1, q2)</c> and/or <c>(q1, q2) -sigma-&gt; (q1, d2)</c> are added.</description></item>
        /// </list>
        /// <para>
        /// In <paramref name="Vg"/>, distinct pair components are merged into a canonical compound state ordered
        /// lexicographically by <see cref="AbstractState.ToString"/> via
        /// <see cref="AbstractState.MergeWith(AbstractState, bool)"/>, whereas diagonal pairs <c>(q, q)</c> use
        /// <c>q</c>. Note that the returned <paramref name="Vg"/> sets its initial state to <c>G.InitialState</c>
        /// rather than <c>M.initial</c>. Neither <paramref name="G"/> nor <paramref name="relevantArray"/> is mutated.
        /// </para>
        /// <para>
        /// <b>Complexity:</b> Let <c>|Q_M| &lt;= |Q|</c> and <c>|delta_M| &lt;= |delta| + |Q_m|</c> be the state and
        /// transition counts of the condensed automaton <c>M</c>, and <c>|Sigma|</c> be the alphabet size. The verifier
        /// explores at most <c>|Q_M|^2 + 1</c> unordered pairs. Each pair is expanded once using indexed
        /// outgoing transitions and the graph is stored in space linear in the explored pairs and edges.
        /// </para>
        /// <para>
        /// Reference: Feng and Wonham (2010) for the natural observer property of natural projections.
        /// </para>
        /// </remarks>
        public static bool ObserverPropertyVerify(this DeterministicFiniteAutomaton G, AbstractEvent[] relevantArray, out NondeterministicFiniteAutomaton Vg, bool returnOnDead = true)
        {
            var tau = new MarkingEvent();
            var relevant = new HashSet<AbstractEvent>(relevantArray) { tau };
            var irrelevant = new HashSet<AbstractEvent>(G.Events.Except(relevant));
            var augmented = G.Transitions.Concat(G.MarkedStates.Select(q => new Transition(q, tau, q))).ToList();
            var model = StronglyConnectedComponentsAutomaton((augmented, G.InitialState), irrelevant);
            var violation = BuildVerifier(model, irrelevant, returnOnDead, descending: false, out var edges);
            Vg = new NondeterministicFiniteAutomaton(edges, G.InitialState, $"OBS({G})");
            return violation == null;
        }

        /// <summary>
        /// Iteratively enforces the observer property on <paramref name="G"/> by relabeling offending irrelevant
        /// transitions with fresh relevant events until no violation exists, and returns the resulting verifier
        /// automaton.
        /// </summary>
        /// <param name="G">
        /// The deterministic finite automaton whose natural projection is to be refined. Must not be <c>null</c>, and
        /// its <see cref="DeterministicFiniteAutomaton.InitialState"/> must be either marked or incident to at least
        /// one transition in <paramref name="G"/>.
        /// </param>
        /// <param name="relevantArray">
        /// The initial array of relevant (projected) events <c>Sigma_r</c>. Must not be <c>null</c>.
        /// </param>
        /// <returns>
        /// A newly constructed <see cref="NondeterministicFiniteAutomaton"/> named <c>OBS({G})</c>, whose initial state
        /// is the final SCC macro-state containing <c>G.InitialState</c> and whose transitions are the canonical
        /// (lexicographically ordered pair) transitions of the final violation-free verifier, including any newly
        /// created relevant events named <c>"{event}'_{k}"</c>.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="relevantArray"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when <c>G.InitialState</c> is unmarked and has no incident transitions in <paramref name="G"/>,
        /// preventing <see cref="StronglyConnectedComponentsAutomaton"/> from locating its macro-state.
        /// </exception>
        /// <remarks>
        /// <para>
        /// <b>Algorithm:</b> Flattens the transition endpoints of <paramref name="G"/>, augments marked states with
        /// synthetic controllable <c>"Tau"</c> self-loops, and repeats until the observer property holds:
        /// </para>
        /// <list type="number">
        ///   <item><description>Computes the SCC condensation <c>M</c> over irrelevant transitions via <see cref="StronglyConnectedComponentsAutomaton"/> and builds the pair-graph verifier.</description></item>
        ///   <item><description>If no violation is reachable, returns the verifier with each pair independently ordered and merged.</description></item>
        ///   <item><description>Otherwise, relabels an irrelevant transition at the last diagonal on a witness path with a fresh relevant event preserving controllability, and iterates.</description></item>
        /// </list>
        /// <para>
        /// Neither <paramref name="G"/> nor <paramref name="relevantArray"/> is mutated. Because each refinement step
        /// replaces one irrelevant transition with a distinct relevant event, the outer loop executes at most
        /// <c>|delta_irr| + 1</c> times (assuming the located diagonal macro-state contains an irrelevant outgoing
        /// transition).
        /// </para>
        /// <para>
        /// <b>Complexity:</b> Each iteration runs SCC condensation and full verifier construction (polynomial in
        /// <c>|Q|</c> and <c>|delta|</c>, as in <see cref="ObserverPropertyVerify"/>). A witness is tracked during exploration.
        /// </para>
        /// <para>
        /// Reference: Feng and Wonham (2010) for enforcing the natural observer property by extending the projected
        /// alphabet.
        /// </para>
        /// </remarks>
        public static NondeterministicFiniteAutomaton ObserverPropertySearch(this DeterministicFiniteAutomaton G, AbstractEvent[] relevantArray)
        {
            var tau = new MarkingEvent();
            var relevant = new HashSet<AbstractEvent>(relevantArray) { tau };
            var irrelevant = new HashSet<AbstractEvent>(G.Events.Except(relevant));
            var augmented = G.Transitions.Select(t => new Transition(t.Origin.Flatten, t.Trigger, t.Destination.Flatten))
                .Concat(G.MarkedStates.Select(q => new Transition(q.Flatten, tau, q.Flatten))).ToList();
            var renameIdx = 1;
            while (true)
            {
                var model = StronglyConnectedComponentsAutomaton((augmented, G.InitialState), irrelevant);
                var violation = BuildVerifier(model, irrelevant, returnOnDead: true, descending: true, out var edges);
                if (violation == null)
                    return new NondeterministicFiniteAutomaton(edges, model.initial, $"OBS({G})");

                // The witness diverged at this diagonal, either via an irrelevant edge or within a
                // nontrivial silent SCC. In both cases at least one internal or outgoing edge can be refined.
                var sources = new HashSet<AbstractState>(violation.S);
                var index = augmented.FindIndex(t => sources.Contains(t.Origin) && irrelevant.Contains(t.Trigger));
                if (index < 0)
                    throw new InvalidOperationException("No irrelevant transition at the verifier divergence.");
                var edge = augmented[index];
                Event renamed;
                do
                {
                    renamed = new Event($"{edge.Trigger}'_{renameIdx++}", edge.Trigger.Controllability);
                } while (irrelevant.Contains(renamed) || !relevant.Add(renamed));
                augmented[index] = new Transition(edge.Origin, renamed, edge.Destination);
            }
        }

        // Derive directly from the abstract types: Event and State compare subclasses by alias.
        [Serializable]
        private sealed class MarkingEvent : AbstractEvent
        {
            public MarkingEvent() => Controllability = Controllability.Controllable;
            public override string ToString() => "Tau";
            public override bool Equals(object obj) => ReferenceEquals(this, obj);
            public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
        }

        [Serializable]
        private sealed class ViolationState : AbstractState
        {
            public ViolationState() => Marking = Marking.Marked;
            public override AbstractState ToMarked => this;
            public override AbstractState ToUnmarked => new State(ToString());
            public override AbstractState[] S => new AbstractState[] { this };
            public override AbstractState Flatten => this;
            public override AbstractCompoundState MergeWith(AbstractState s2, bool allMarked) =>
                new CompoundState(S.Concat(s2.S).ToArray(), allMarked);
            public override string ToString() => "DEAD";
            public override bool Equals(object obj) => ReferenceEquals(this, obj);
            public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
        }

        // Remember the last diagonal before each pair diverged. This supplies a finite refinement
        // witness even if the verifier contains cycles, without a second backward graph search.
        private static AbstractState BuildVerifier(
            (IEnumerable<Transition> transitions, AbstractState initial) model,
            HashSet<AbstractEvent> irrelevant, bool returnOnDead, bool descending, out HashSet<Transition> edges)
        {
            var outgoing = model.transitions.GroupBy(t => t.Origin).ToDictionary(g => g.Key,
                g => g.ToLookup(t => t.Trigger, t => t.Destination));
            var silentSources = new HashSet<AbstractState>(model.transitions
                .Where(t => irrelevant.Contains(t.Trigger)).Select(t => t.Origin));
            var dead = new ViolationState();
            var pairs = new Dictionary<(AbstractState, AbstractState), AbstractState>();
            var queue = new Queue<(AbstractState First, AbstractState Second, AbstractState Divergence)>();
            var result = new HashSet<Transition>();
            edges = result;
            AbstractState violation = null;

            AbstractState Intern(AbstractState first, AbstractState second, AbstractState divergence)
            {
                if (pairs.TryGetValue((first, second), out var state)) return state;
                if (first == second)
                {
                    state = divergence = first;
                }
                else
                {
                    // Canonicalize each endpoint separately: a swap is a real self-loop of the merged pair.
                    var order = string.CompareOrdinal(first.ToString(), second.ToString());
                    if (order == 0) order = first.Marking.CompareTo(second.Marking);
                    state = (descending ? order < 0 : order > 0) ? second.MergeWith(first) : first.MergeWith(second);
                    pairs.Add((second, first), state);
                }
                pairs.Add((first, second), state);
                queue.Enqueue((first, second, divergence));
                return state;
            }

            Intern(model.initial, model.initial, model.initial);
            while (queue.Count != 0 && (!returnOnDead || violation == null))
            {
                for (var remaining = queue.Count; remaining > 0; remaining--)
                {
                    var (first, second, divergence) = queue.Dequeue();
                    var origin = pairs[(first, second)];
                    outgoing.TryGetValue(first, out var left);
                    outgoing.TryGetValue(second, out var right);

                    void Expand(ILookup<AbstractEvent, AbstractState> from, ILookup<AbstractEvent, AbstractState> other,
                        AbstractState stationary, bool synchronize)
                    {
                        if (from == null) return;
                        foreach (var group in from)
                        {
                            var sigma = group.Key;
                            if (irrelevant.Contains(sigma))
                            {
                                foreach (var d in group)
                                    result.Add((origin, sigma, Intern(d, stationary, divergence)));
                            }
                            else if (other != null && other.Contains(sigma))
                            {
                                if (!synchronize) continue;
                                foreach (var d1 in group)
                                    foreach (var d2 in other[sigma])
                                        result.Add((origin, sigma, Intern(d1, d2, divergence)));
                            }
                            else if (!silentSources.Contains(stationary))
                            {
                                violation ??= divergence;
                                result.Add((origin, sigma, dead));
                            }
                        }
                    }

                    Expand(left, right, second, synchronize: true);
                    if (first != second) Expand(right, left, first, synchronize: false);
                }
            }
            return violation;
        }

        /// <summary>
        /// Condenses an automaton by collapsing every strongly connected component (SCC) induced by transitions
        /// labeled with events in <paramref name="nonrelevant"/> into a single macro-state and removing nonrelevant
        /// self-loops.
        /// </summary>
        /// <param name="G">
        /// A tuple <c>(transitions, initial)</c> providing the transition list and initial state of the automaton to
        /// condense. Its <c>transitions</c> list must not be <c>null</c>, and <c>G.initial.Flatten</c> must appear as
        /// an origin or destination in <c>G.transitions</c>.
        /// </param>
        /// <param name="nonrelevant">
        /// The set of irrelevant (unprojected) events whose transitions induce the SCCs to collapse. Must not be
        /// <c>null</c>.
        /// </param>
        /// <returns>
        /// A tuple <c>(transitions, initial)</c> where <c>transitions</c> is a newly allocated <see cref="List{T}"/>
        /// of <see cref="Transition"/> instances between the condensed macro-states (with nonrelevant self-loops
        /// omitted and all relevant transitions preserved) and <c>initial</c> is the unique macro-state containing
        /// <c>G.initial.Flatten</c>.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <c>G.transitions</c> is <c>null</c>.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when <c>G.initial.Flatten</c> does not appear in any transition of <c>G.transitions</c> (for example,
        /// an empty transition list or an isolated initial state), or matches more than one macro-state.
        /// </exception>
        /// <remarks>
        /// <para>
        /// <b>Algorithm:</b> Flattens all transition origins and destinations via <see cref="AbstractState.Flatten"/>,
        /// extracts transitions with triggers in <paramref name="nonrelevant"/>, and computes their SCCs using
        /// <see cref="TarjanSCC"/>. Each SCC is merged into a compound macro-state in one pass, while states not incident to any nonrelevant
        /// transition remain singleton flattened states. Every transition is then remapped to its origin and
        /// destination macro-states, discarding transitions whose trigger is in <paramref name="nonrelevant"/> and
        /// whose origin and destination coincide. The input collections are not mutated.
        /// </para>
        /// <para>
        /// <b>Complexity:</b> Let <c>|Q|</c> be the number of distinct flattened states appearing in
        /// <c>G.transitions</c> and <c>|delta|</c> be the total number of transitions. Computing SCCs via
        /// <see cref="TarjanSCC"/> and indexing the macro-state of each member takes expected
        /// <c>O(|Q| + |delta|)</c> time and space.
        /// </para>
        /// <para>
        /// Reference: Tarjan (1972) for strongly connected components decomposition.
        /// </para>
        /// </remarks>
        public static (IEnumerable<Transition> transitions, AbstractState initial) StronglyConnectedComponentsAutomaton((List<Transition> transitions, AbstractState initial) G, HashSet<AbstractEvent> nonrelevant)
        {
            var trans = G.transitions.Select(t => (Transition) (t.Origin.Flatten, t.Trigger, t.Destination.Flatten)).ToList();
            var macro = new Dictionary<AbstractState, AbstractState>();
            foreach (var component in TarjanSCC(trans.Where(t => nonrelevant.Contains(t.Trigger))))
            {
                var state = component.Count == 1 ? component[0] : new CompoundState(component.ToArray());
                foreach (var member in component) macro.Add(member, state);
            }

            var transitions = new List<Transition>(trans.Count);
            foreach (var t in trans)
            {
                if (!macro.TryGetValue(t.Origin, out var origin)) macro.Add(t.Origin, origin = t.Origin);
                if (!macro.TryGetValue(t.Destination, out var destination)) macro.Add(t.Destination, destination = t.Destination);
                if (!nonrelevant.Contains(t.Trigger) || origin != destination)
                    transitions.Add((origin, t.Trigger, destination));
            }
            if (!macro.TryGetValue(G.initial.Flatten, out var initial))
                throw new InvalidOperationException("The initial state does not occur in the transition list.");

            return (transitions, initial);
        }

        /// <summary>
        /// Computes all strongly connected components (SCCs) of the directed graph induced by
        /// <paramref name="transitions"/> using Tarjan's depth-first search algorithm.
        /// </summary>
        /// <param name="transitions">
        /// The sequence of directed transitions defining the graph. Must not be <c>null</c>. The sequence is enumerated once.
        /// </param>
        /// <returns>
        /// A newly allocated <see cref="List{T}"/> of SCCs (each a <see cref="List{T}"/> of
        /// <see cref="AbstractState"/> instances) in reverse topological order of the condensation DAG, or an empty
        /// list if <paramref name="transitions"/> is empty. Only states appearing as the origin or destination of at
        /// least one transition are included.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="transitions"/> is <c>null</c>.
        /// </exception>
        /// <remarks>
        /// <para>
        /// <b>Algorithm:</b> Performs iterative depth-first search across all distinct states referenced by
        /// <paramref name="transitions"/>, assigning each state a discovery index and maintaining its low-link value
        /// and an active DFS stack. Whenever a root state satisfies <c>index[v] == lowlink[v]</c>, all states down to
        /// <c>v</c> are popped from the stack to form one SCC.
        /// </para>
        /// <para>
        /// <b>Complexity:</b> Expected <c>O(|V| + |E|)</c> time and space using indexed adjacency lists.
        /// </para>
        /// <para>
        /// Reference: R. E. Tarjan, "Depth-First Search and Linear Graph Algorithms",
        /// SIAM Journal on Computing 1(2), 146-160, 1972. doi:10.1137/0201010
        /// </para>
        /// </remarks>
        public static List<List<AbstractState>> TarjanSCC(IEnumerable<Transition> transitions)
        {
            return transitions.Select(t => (t.Origin, t.Destination))
                .StronglyConnectedComponents((a, b) => a == b);
        }
    }
}
