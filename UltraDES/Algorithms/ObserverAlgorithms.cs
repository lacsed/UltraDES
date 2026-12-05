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
        /// irrelevant self-loops. A layer-by-layer breadth-first search then explores ordered state pairs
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
        /// explores at most <c>|Q_M|^2 + 1</c> pairs and <c>O(|delta_M|^2)</c> transitions. Because each breadth-first
        /// layer computes <c>Qt.Except(Q)</c> over all discovered pairs and scans per-state transitions linearly per
        /// event, worst-case time complexity is <c>O(|Q_M|^4 + |Q_M| * |delta_M| * |Sigma| + |delta_M|^2 + |Q| * |delta|)</c>
        /// and worst-case space complexity is <c>O(|Q_M|^2 + |delta_M|^2)</c>.
        /// </para>
        /// <para>
        /// Reference: Feng and Wonham (2010) for the natural observer property of natural projections.
        /// </para>
        /// </remarks>
        public static bool ObserverPropertyVerify(this DeterministicFiniteAutomaton G, AbstractEvent[] relevantArray, out NondeterministicFiniteAutomaton Vg, bool returnOnDead = true)
        {
            var tau = new Event("Tau", Controllability.Controllable);
            var dead = new State("DEAD", Marking.Marked);
            bool findDead = false;
            var relevant = new HashSet<AbstractEvent>(relevantArray) {tau};
            var irrelevant = new HashSet<AbstractEvent>(G.Events.Except(relevant));
            var transitionsAux = G.Transitions.Union(G.MarkedStates.Select(q => (Transition) (q, tau, q))).ToList();

            var M = StronglyConnectedComponentsAutomaton((transitionsAux, G.InitialState), irrelevant);

            var transitions = M.transitions.GroupBy(t => t.Origin).ToDictionary(g => g.Key, g => g.ToArray());

            var Q = new HashSet<(AbstractState, AbstractState)>();
            var Qt = new HashSet<(AbstractState, AbstractState)>() {(M.initial, M.initial) };
            var vgTransitions = new HashSet<Transition>();

            //Vg = (VgTransitions, G.InitialState);

            while (Qt.Except(Q).Any())
            {
                var Qtemp = new HashSet<(AbstractState, AbstractState)>();
                foreach (var q in Qt.Except(Q))
                {
                    Q.Add(q);

                    var (q1, q2) = q;

                    var origin = q1 == q2
                        ? q1
                        : (new[] { q1, q2 }).OrderBy(qq => qq.ToString())
                        .Aggregate((a, b) => a.MergeWith(b));

                    var Enq1 = new HashSet<AbstractEvent>(transitions.TryGetValue(q1, out var transition)
                        ? transition.Select(t => t.Trigger)
                        : Array.Empty<AbstractEvent>()).Distinct(); 
                    var Enq2 = new HashSet<AbstractEvent>(transitions.TryGetValue(q2, out var transition1)
                        ? transition1.Select(t => t.Trigger)
                        : Array.Empty<AbstractEvent>()).Distinct();

                    foreach (var sigma in Enq1.Union(Enq2))
                    {
                        if (relevant.Contains(sigma))
                        {
                            if (Enq1.Contains(sigma) && Enq2.Contains(sigma))
                            {
                                var d1s = transitions[q1].Where(t => t.Trigger == sigma).Select(t => t.Destination);
                                var d2s = transitions[q2].Where(t => t.Trigger == sigma).Select(t => t.Destination);

                              

                                foreach (var d2 in d2s)
                                {
                                    foreach (var d1 in d1s)
                                    {
                                        var destination = d1 == d2
                                            ? d1
                                            : (new[] { d1, d2 }).OrderBy(qq => qq.ToString())
                                            .Aggregate((a, b) => a.MergeWith(b));
                                        Qtemp.Add((d1, d2));
                                        vgTransitions.Add((origin, sigma, destination));
                                    }
                                }
                            }
                            else if ((Enq1.Contains(sigma) && !Enq2.Intersect(irrelevant).Any()) ||
                                     (Enq2.Contains(sigma) && !Enq1.Intersect(irrelevant).Any()))
                            {
                                Qtemp.Add((dead, dead));
                                vgTransitions.Add((origin, sigma, dead));
                            }
                        }
                        else
                        {
                            if (Enq1.Contains(sigma))
                            {
                                var d1s = transitions[q1].Where(t => t.Trigger == sigma).Select(t => t.Destination);
                                foreach (var d1 in d1s)
                                {
                                    var destination = d1 == q2
                                        ? d1
                                        : (new[] { d1, q2 }).OrderBy(qq => qq.ToString())
                                        .Aggregate((a, b) => a.MergeWith(b));

                                    Qtemp.Add((d1, q2));
                                    vgTransitions.Add((origin, sigma, destination));
                                }
                                
                            }

                            if (Enq2.Contains(sigma))
                            { 
                                var d2s = transitions[q2].Where(t => t.Trigger == sigma).Select(t => t.Destination);
                                foreach (var d2 in d2s)
                                {
                                    var destination = q1 == d2
                                        ? q1
                                        : (new[] { q1, d2 }).OrderBy(qq => qq.ToString())
                                        .Aggregate((a, b) => a.MergeWith(b));

                                    Qtemp.Add((q1, d2));
                                    vgTransitions.Add((origin, sigma, destination));
                                }
                            }
                        }
                    }
                }

                Qt.UnionWith(Qtemp);
                if (Qtemp.Contains((dead, dead)))
                {
                    if (returnOnDead)
                    {
                        Vg = new NondeterministicFiniteAutomaton(vgTransitions, G.InitialState, $"OBS({G})");
                        return false;
                    }
                    else findDead = true;
                }
            }

            Vg = new NondeterministicFiniteAutomaton(vgTransitions, G.InitialState, $"OBS({G})");
            return !findDead;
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
        ///   <item><description>Computes the SCC condensation <c>M</c> over irrelevant transitions via <see cref="StronglyConnectedComponentsAutomaton"/> and builds the full pair-graph verifier.</description></item>
        ///   <item><description>If the violation state <c>(DEAD, DEAD)</c> is unreachable, filters the verifier transitions to ordered pairs with <c>string.CompareOrdinal(q1, q2) &gt;= 0</c>, merges distinct components via <see cref="AbstractState.MergeWith(AbstractState, bool)"/>, and returns the resulting <see cref="NondeterministicFiniteAutomaton"/>.</description></item>
        ///   <item><description>Otherwise, expands a backward frontier from transitions entering <c>(DEAD, DEAD)</c> along non-self-loop verifier transitions until a diagonal origin <c>(q1, q1)</c> is reached, selects the first constituent state of <c>q1</c> having an outgoing irrelevant transition, replaces that transition with a fresh relevant event <c>"{originalEvent}'_{k}"</c> preserving its <see cref="Controllability"/>, and iterates.</description></item>
        /// </list>
        /// <para>
        /// Neither <paramref name="G"/> nor <paramref name="relevantArray"/> is mutated. Because each refinement step
        /// replaces one irrelevant transition with a distinct relevant event, the outer loop executes at most
        /// <c>|delta_irr| + 1</c> times (assuming the located diagonal macro-state contains an irrelevant outgoing
        /// transition).
        /// </para>
        /// <para>
        /// <b>Complexity:</b> Each iteration runs SCC condensation and full verifier construction (polynomial in
        /// <c>|Q|</c> and <c>|delta|</c>, as in <see cref="ObserverPropertyVerify"/>), followed by an undeduplicated
        /// backward frontier expansion in the verifier graph (which can grow exponentially in the distance from a
        /// diagonal state to <c>(DEAD, DEAD)</c> if many paths converge).
        /// </para>
        /// <para>
        /// Reference: Feng and Wonham (2010) for enforcing the natural observer property by extending the projected
        /// alphabet.
        /// </para>
        /// </remarks>
        public static NondeterministicFiniteAutomaton ObserverPropertySearch(this DeterministicFiniteAutomaton G, AbstractEvent[] relevantArray)
        {
            var tau = new Event("Tau", Controllability.Controllable);
            var dead = new State("DEAD", Marking.Marked);

            var relevant = new HashSet<AbstractEvent>(relevantArray) { tau };
            var irrelevant = new HashSet<AbstractEvent>(G.Events.Except(relevant));
            var transitionsAux = G.Transitions.Select(t => (Transition)(t.Origin.Flatten, t.Trigger, t.Destination.Flatten))
                                              .Union(G.MarkedStates.Select(q => (Transition)(q, tau, q))).ToList();


            int renameIdx = 1;

            while (true)
            {
                var M = StronglyConnectedComponentsAutomaton((transitionsAux, G.InitialState), irrelevant);
                var hasDead = FindDead(M, relevant, irrelevant, dead, out HashSet<((AbstractState q1, AbstractState q2) o, AbstractEvent t, (AbstractState q1, AbstractState q2) d)> VgTransitions);

                if (!hasDead)
                {
                    return new NondeterministicFiniteAutomaton(VgTransitions.Where(t =>
                        string.CompareOrdinal(t.o.q1.ToString(), t.o.q2.ToString()) >= 0 &&
                        string.CompareOrdinal(t.d.q1.ToString(), t.d.q2.ToString()) >= 0).Select(
                        t =>
                        {
                            var origin = t.o.q1 == t.o.q2 ? t.o.q1 : t.o.q1.MergeWith(t.o.q2);
                            var destination = t.d.q1 == t.d.q2 ? t.d.q1 : t.d.q1.MergeWith(t.d.q2);
                            return new Transition(origin, t.t, destination);
                        }), M.initial, $"OBS({G})");
                }

                var initial = (dead, dead);
                var frontier =new List<((AbstractState q1, AbstractState q2) o, AbstractEvent t, (AbstractState q1, AbstractState q2) d)>();

                frontier.AddRange(VgTransitions.Where(t => t.d == initial));

                while (frontier.All(t => t.o.q1 != t.o.q2))
                {
                    var newFrontier = new List<((AbstractState q1, AbstractState q2) o, AbstractEvent t, (AbstractState q1, AbstractState q2) d)>();
                    foreach (var t2 in frontier)
                        newFrontier.AddRange(VgTransitions.Where(t => t.d == t2.o && t.d != t.o));

                    frontier = newFrontier;
                }

                var (o, _, _) = frontier.First(t => t.o.q1 == t.o.q2);

                foreach (var q in o.q1.S)
                {
                    
                    var trans = transitionsAux.Where(t => t.Origin == q && !relevant.Contains(t.Trigger));
                    if(!trans.Any()) continue;
                    var removeTrans = trans.First();
                    var originalEvent = removeTrans.Trigger;
                    var renamedEvent = new Event($"{originalEvent}'_{renameIdx++}", originalEvent.Controllability);
                    relevant.Add(renamedEvent);

                    transitionsAux.Remove(removeTrans);
                    transitionsAux.Add(new Transition(removeTrans.Origin, renamedEvent, removeTrans.Destination));
                    break;
                }
            }
        }

        /// <summary>
        /// Finds the dead.
        /// </summary>
        /// <param name="M">The m.</param>
        /// <param name="relevant">The relevant.</param>
        /// <param name="nonrelevant">The nonrelevant.</param>
        /// <param name="dead">The dead.</param>
        /// <param name="VgTransitions">The vg transitions.</param>
        /// <returns><c>true</c> if XXXX, <c>false</c> otherwise.</returns>
        private static bool FindDead((IEnumerable<Transition> transitions, AbstractState initial) M, HashSet<AbstractEvent> relevant, HashSet<AbstractEvent> nonrelevant, State dead, out HashSet<((AbstractState, AbstractState), AbstractEvent, (AbstractState, AbstractState))> VgTransitions)
        {
            var transitions = M.transitions.GroupBy(t => t.Origin).ToDictionary(g => g.Key, g => g.ToArray());
            var Q = new HashSet<(AbstractState, AbstractState)>();
            var Qt = new HashSet<(AbstractState, AbstractState)>() {(M.initial, M.initial)};
            VgTransitions = new HashSet<((AbstractState, AbstractState), AbstractEvent, (AbstractState, AbstractState))>();


            bool find = false;
            while (Qt.Except(Q).Any())
            {
                var Qtemp = new HashSet<(AbstractState, AbstractState)>();
                foreach (var q in Qt.Except(Q))
                {
                    Q.Add(q);

                    var (q1, q2) = q;

                    var Enq1 = new HashSet<AbstractEvent>(transitions.TryGetValue(q1, out var transition)
                        ? transition.Select(t => t.Trigger)
                        : Array.Empty<AbstractEvent>()).Distinct();
                    var Enq2 = new HashSet<AbstractEvent>(transitions.TryGetValue(q2, out var transition1)
                        ? transition1.Select(t => t.Trigger)
                        : Array.Empty<AbstractEvent>()).Distinct();

                    foreach (var sigma in Enq1.Union(Enq2))
                    {
                        if (relevant.Contains(sigma))
                        {
                            if (Enq1.Contains(sigma) && Enq2.Contains(sigma))
                            {
                                var d1s = transitions[q1].Where(t => t.Trigger == sigma).Select(t => t.Destination);
                                var d2s = transitions[q2].Where(t => t.Trigger == sigma).Select(t => t.Destination);


                                foreach (var d2 in d2s)
                                {
                                    foreach (var d1 in d1s)
                                    {
                                        Qtemp.Add((d1, d2));
                                        VgTransitions.Add(((q1, q2), sigma, (d1, d2)));
                                    }
                                }
                            }
                            else if ((Enq1.Contains(sigma) && !Enq2.Intersect(nonrelevant).Any()) ||
                                     (Enq2.Contains(sigma) && !Enq1.Intersect(nonrelevant).Any()))
                            {
                                Qtemp.Add((dead, dead));
                                VgTransitions.Add(((q1, q2), sigma, (dead, dead)));
                            }
                        }
                        else
                        {
                            if (Enq1.Contains(sigma))
                            {
                                var d1s = transitions[q1].Where(t => t.Trigger == sigma).Select(t => t.Destination);
                                foreach (var d1 in d1s)
                                {
                                    Qtemp.Add((d1, q2));
                                    VgTransitions.Add(((q1, q2), sigma, (d1, q2)));
                                }
                            }

                            if (Enq2.Contains(sigma))
                            {
                                var d2s = transitions[q2].Where(t => t.Trigger == sigma).Select(t => t.Destination);
                                foreach (var d2 in d2s)
                                {
                                    Qtemp.Add((q1, d2));
                                    VgTransitions.Add(((q1, q2), sigma, (q1, d2)));
                                }
                            }
                        }
                    }
                }

                Qt.UnionWith(Qtemp);
                if (Qtemp.Contains((dead, dead))) find = true;
            }

            return find;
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
        /// <see cref="TarjanSCC"/>. Each SCC is merged into a compound macro-state via
        /// <see cref="AbstractState.MergeWith(AbstractState, bool)"/>, while states not incident to any nonrelevant
        /// transition remain singleton flattened states. Every transition is then remapped to its origin and
        /// destination macro-states, discarding transitions whose trigger is in <paramref name="nonrelevant"/> and
        /// whose origin and destination coincide. The input collections are not mutated.
        /// </para>
        /// <para>
        /// <b>Complexity:</b> Let <c>|Q|</c> be the number of distinct flattened states appearing in
        /// <c>G.transitions</c> and <c>|delta|</c> be the total number of transitions. Computing SCCs via
        /// <see cref="TarjanSCC"/> takes <c>O(|Q| * |delta_nr| + |Q|)</c> time, and remapping each transition scans
        /// macro-states linearly in <c>O(|Q|)</c>, giving <c>O(|Q| * (|delta| + |Q|))</c> worst-case time and
        /// <c>O(|Q| + |delta|)</c> space.
        /// </para>
        /// <para>
        /// Reference: Tarjan (1972) for strongly connected components decomposition.
        /// </para>
        /// </remarks>
        public static (IEnumerable<Transition> transitions, AbstractState initial) StronglyConnectedComponentsAutomaton((List<Transition> transitions, AbstractState initial) G, HashSet<AbstractEvent> nonrelevant)
        {
            var trans = G.transitions.Select(t => (Transition) (t.Origin.Flatten, t.Trigger, t.Destination.Flatten)).ToList();
            var states = trans.SelectMany(t => new[] { t.Origin, t.Destination }).Distinct().ToArray();
            var partitions = TarjanSCC(trans.Where(t => nonrelevant.Contains(t.Trigger)).ToList());
            var macroStates = partitions.Select(p => p.Aggregate((a, b) => a.MergeWith(b))).ToList();
            macroStates.AddRange(states.Except(partitions.SelectMany(p => p)).Select(q => q.Flatten));

            var initial = macroStates.Single(q => q == G.initial.Flatten || (q is AbstractCompoundState state && state.S.Contains(G.initial.Flatten)));

            var transitions = new List<Transition>();
            foreach (var t in trans)
            {
                var origin = macroStates.Single(q => q == t.Origin || (q is AbstractCompoundState state && state.S.Contains(t.Origin)));
                var destination = macroStates.Single(q => q == t.Destination || (q is AbstractCompoundState state && state.S.Contains(t.Destination)));
                if (!nonrelevant.Contains(t.Trigger) || (origin != destination))
                {
                    transitions.Add((origin, t.Trigger, destination));
                }
            }

            return (transitions, initial);
        }

        /// <summary>
        /// Computes all strongly connected components (SCCs) of the directed graph induced by
        /// <paramref name="transitions"/> using Tarjan's depth-first search algorithm.
        /// </summary>
        /// <param name="transitions">
        /// The sequence of directed transitions defining the graph. Must not be <c>null</c>. Note that this sequence is
        /// enumerated once initially and once per distinct state, so callers should pass a materialized collection if
        /// re-enumeration is costly.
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
        /// <b>Algorithm:</b> Performs recursive depth-first search across all distinct states referenced by
        /// <paramref name="transitions"/>, assigning each state a discovery index and maintaining its low-link value
        /// and an active DFS stack. Whenever a root state satisfies <c>index[v] == lowlink[v]</c>, all states down to
        /// <c>v</c> are popped from the stack to form one SCC.
        /// </para>
        /// <para>
        /// <b>Complexity:</b> Unlike an adjacency-list implementation with an <c>O(1)</c> on-stack flag, this
        /// implementation locates outgoing transitions of each vertex by scanning <paramref name="transitions"/>
        /// linearly and tests stack membership via <see cref="Stack{T}.Contains(T)"/>. Consequently, worst-case time
        /// complexity is <c>O(|V| * |E| + |V|)</c>, where <c>|V|</c> is the number of distinct incident states and
        /// <c>|E|</c> is the number of transitions, and auxiliary space complexity is <c>O(|V|)</c> plus up to
        /// <c>O(|V|)</c> recursion stack depth.
        /// </para>
        /// <para>
        /// Reference: R. E. Tarjan, "Depth-First Search and Linear Graph Algorithms",
        /// SIAM Journal on Computing 1(2), 146-160, 1972. doi:10.1137/0201010
        /// </para>
        /// </remarks>
        public static List<List<AbstractState>> TarjanSCC(IEnumerable<Transition> transitions)
        {
            var components = new List<List<AbstractState>>();
            var stateIndex = new Dictionary<AbstractState, int>();
            var stateLowlink = new Dictionary<AbstractState, int>();
            var states = transitions.SelectMany(t => new[] { t.Origin, t.Destination }).Distinct().ToArray();
            
            var index = 0;
            var S = new Stack<AbstractState>();

            void StrongConnect(AbstractState v)
            {
                // Set the depth index for v to the smallest unused index
                stateIndex.Add(v, index);
                stateLowlink.Add(v, index);

                index = index + 1;
                S.Push(v);

                // Consider successors of v
                foreach (var w in transitions.Where(t => t.Origin == v).Select(t => t.Destination))
                {
                    if (!stateIndex.ContainsKey(w))
                    {
                        // Successor w has not yet been visited; recurse on it
                        StrongConnect(w);
                        stateLowlink[v] = (int) Math.Min(stateLowlink[v], stateLowlink[w]);
                    }
                    else if (S.Contains(w))
                    {
                        // Successor w is in stack S and hence in the current SCC
                        // If w is not on stack, then (v, w) is a cross-edge in the DFS tree and must be ignored
                        // Note: The next line may look odd - but is correct.
                        // It says w.index not w.lowlink; that is deliberate and from the original paper
                        stateLowlink[v] = (int)Math.Min(stateLowlink[v], stateIndex[w]);
                    }
                }

                // If v is a root node, pop the stack and generate an SCC
                if (stateIndex[v] != stateLowlink[v]) return;
                {
                    var component = new List<AbstractState>();
                    AbstractState w;
                    do
                    {
                        w = S.Pop();
                        component.Add(w);
                    } while (w != v);
                    components.Add(component);
                }

            }

            foreach (var s in states)
            {
                if (!stateIndex.ContainsKey(s)) StrongConnect(s);
            }

            return components;
        }
        
    }
}
