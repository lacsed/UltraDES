using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace UltraDES.Bisimulation
{
    using DFA = DeterministicFiniteAutomaton;
    using NFA = NondeterministicFiniteAutomaton;

    /// <summary>
    /// Provides strong bisimulation and observation equivalence (weak bisimulation) algorithms
    /// for <see cref="DeterministicFiniteAutomaton"/> and <see cref="NondeterministicFiniteAutomaton"/>
    /// models: equivalence checking, coarsest partition computation, and quotient construction.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Strong bisimulation</b> (Milner, 1980, 1989): the largest relation <c>R</c> on states such that
    /// <c>(x, y) in R</c> implies <c>x.IsMarked == y.IsMarked</c>, every transition
    /// <c>x --e--&gt; x'</c> is matched by a transition <c>y --e--&gt; y'</c> with <c>(x', y') in R</c>,
    /// and symmetrically. Events are compared using <see cref="object.Equals(object)"/>; alphabets
    /// that differ only by events without transitions do not affect bisimilarity. For deterministic
    /// finite automata, strong bisimilarity of the accessible parts coincides with equality of both
    /// generated and marked languages.
    /// </para>
    /// <para>
    /// <b>Observation equivalence / weak bisimulation</b> (Milner, 1980, 1989; Malik, Streader and
    /// Reeves, 2006; Flordal and Malik, 2009): parameterized by a set <c>U</c> of unobservable events
    /// treated as the silent action <c>tau</c> (events in <c>U</c> not appearing in the automaton are
    /// ignored). Marking is represented as a visible event <c>omega</c> with a self-loop at every marked
    /// state, so a marked state can only be observationally equivalent to states that can reach a marked
    /// state via <c>tau</c>-moves. This <c>omega</c>-marking convention makes observation equivalence
    /// <em>conflict-preserving</em>, enabling sound state-space reduction in compositional nonblocking
    /// verification of discrete event systems.
    /// </para>
    /// <para>
    /// Formally, define weak moves <c>x ==eps==&gt; y</c> iff <c>y in tau*(x)</c> (reflexive-transitive
    /// closure of <c>tau</c>-moves), and <c>x ==e==&gt; y</c> (for observable <c>e</c> or <c>e = omega</c>)
    /// iff <c>x ==eps==&gt; x1 --e--&gt; x2 ==eps==&gt; y</c>. A relation <c>R</c> is a weak bisimulation
    /// iff for every <c>(x, y) in R</c>: every <c>x --tau--&gt; x'</c> is matched by
    /// <c>y ==eps==&gt; y'</c> with <c>(x', y') in R</c>, every <c>x --e--&gt; x'</c> (observable <c>e</c>,
    /// or <c>e = omega</c> with <c>x' = x</c> at a marked <c>x</c>) is matched by <c>y ==e==&gt; y'</c>
    /// with <c>(x', y') in R</c>, and symmetrically. Observation equivalence is the largest weak
    /// bisimulation, computed by saturating the transition relation (for <c>eps</c>, every observable
    /// event, and <c>omega</c>) and running strong partition refinement on the saturated LTS starting
    /// from a single initial block (since <c>omega</c> encodes marking).
    /// </para>
    /// <para>
    /// <b>Algorithm and complexity</b>: Partition refinement uses Paige and Tarjan's relational
    /// coarsest partition algorithm generalized to labelled transition systems (Paige and Tarjan,
    /// 1987; Fernandez, 1990) with the "process the smaller half" rule and per-(state, event,
    /// compound block) transition counters, running in <c>O((n + m) log n)</c> time and <c>O(n + m)</c>
    /// space for <c>n</c> states and <c>m</c> deduplicated transitions. Observation equivalence is
    /// dominated by weak-transition saturation in <c>O(n^3 (|Sigma_o| + 1))</c> worst-case time and
    /// <c>O(n^2 + m_sat)</c> worst-case space (where <c>m_sat &lt;= n^2 (|Sigma_o| + 2)</c> is the number
    /// of saturated transitions), followed by <c>O((n + m_sat) log n)</c> time and <c>O(n + m_sat)</c>
    /// space partition refinement. All public methods are stateless, do not mutate inputs, and are
    /// thread-safe for concurrent read-only calls.
    /// </para>
    /// <para>
    /// References:
    /// <list type="bullet">
    ///   <item><description>R. Milner, "A Calculus of Communicating Systems", LNCS 92, Springer, 1980. doi:10.1007/3-540-10235-3 (see also R. Milner, "Communication and Concurrency", Prentice Hall, 1989)</description></item>
    ///   <item><description>R. Paige and R. E. Tarjan, "Three Partition Refinement Algorithms", SIAM Journal on Computing 16(6), 973-989, 1987. doi:10.1137/0216062</description></item>
    ///   <item><description>J.-C. Fernandez, "An implementation of an efficient algorithm for bisimulation equivalence", Science of Computer Programming 13(2-3), 219-236, 1990. doi:10.1016/0167-6423(90)90071-K</description></item>
    ///   <item><description>R. Malik, D. Streader and S. Reeves, "Conflicts and Fair Testing", International Journal of Foundations of Computer Science 17(4), 797-813, 2006. doi:10.1142/S012905410600411X</description></item>
    ///   <item><description>H. Flordal and R. Malik, "Compositional Verification in Supervisory Control", SIAM Journal on Control and Optimization 48(3), 1914-1938, 2009. doi:10.1137/070695526</description></item>
    /// </list>
    /// </para>
    /// </remarks>
    public static class BisimulationAlgorithms
    {
        #region Strong Bisimulation Equivalence

        /// <summary>
        /// Checks whether two deterministic finite automata <paramref name="first"/> and
        /// <paramref name="second"/> are strongly bisimilar (i.e., their initial states lie in the
        /// same strong bisimulation equivalence class of their disjoint union).
        /// </summary>
        /// <remarks>
        /// <para>
        /// Strong bisimulation is the largest relation <c>R</c> such that <c>(x, y) in R</c> implies
        /// <c>x.IsMarked == y.IsMarked</c>, every transition <c>x --e--&gt; x'</c> is matched by
        /// <c>y --e--&gt; y'</c> with <c>(x', y') in R</c>, and symmetrically. Events are compared with
        /// <see cref="object.Equals(object)"/>; alphabets that differ only by events without transitions
        /// do not affect the result. For DFAs, strong bisimilarity of the accessible parts coincides with
        /// equality of generated and marked languages.
        /// </para>
        /// <para>
        /// <b>Algorithm:</b> After validating both automata, returns <c>true</c> immediately if
        /// <paramref name="first"/> and <paramref name="second"/> are the same reference. Otherwise,
        /// extracts deterministic state and deduplicated transition tables, builds the disjoint union
        /// (indexing shared <see cref="AbstractState"/> instances independently while unifying equal
        /// <see cref="AbstractEvent"/> labels), constructs a reverse CSR adjacency representation, runs
        /// Paige–Tarjan labelled partition refinement initialized by marking, and tests whether both
        /// initial states occupy the same final block.
        /// </para>
        /// <para>
        /// Does not mutate inputs and is thread-safe for concurrent read-only calls.
        /// Complexity: <c>O((n + m) log n)</c> worst-case time and <c>O(n + m)</c> space, where
        /// <c>n = |Q1| + |Q2|</c> and <c>m = |delta1| + |delta2|</c> are the combined state and
        /// deduplicated transition counts.
        /// </para>
        /// <para>
        /// References: Milner (1980, 1989); Paige and Tarjan (1987); Fernandez (1990).
        /// </para>
        /// </remarks>
        /// <param name="first">The first deterministic finite automaton. Must not be <c>null</c> and must have an initial state.</param>
        /// <param name="second">The second deterministic finite automaton. Must not be <c>null</c> and must have an initial state.</param>
        /// <returns><c>true</c> if <paramref name="first"/> and <paramref name="second"/> are strongly bisimilar; otherwise, <c>false</c>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="first"/> or <paramref name="second"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException"><paramref name="first"/> or <paramref name="second"/> has no initial state (empty DFA).</exception>
        public static bool IsBisimilarTo(this DFA first, DFA second)
        {
            ValidatePairWithInitialStates(first, second);

            if (ReferenceEquals(first, second))
                return true;

            var union = BuildDisjointUnion(ExtractDfa(first), ExtractDfa(second));
            var (blockOf, _) = RunPaigeTarjan(
                union.StateCount,
                union.EventCount,
                union.IsMarked,
                union.RevOffsets,
                union.RevOrigins,
                union.RevEvents,
                splitByMarking: true);

            return blockOf[union.FirstInitial] == blockOf[union.SecondInitial];
        }

        /// <summary>
        /// Checks whether two nondeterministic finite automata <paramref name="first"/> and
        /// <paramref name="second"/> are strongly bisimilar (i.e., their initial states lie in the
        /// same strong bisimulation equivalence class of their disjoint union).
        /// </summary>
        /// <remarks>
        /// <para>
        /// Strong bisimulation is the largest relation <c>R</c> such that <c>(x, y) in R</c> implies
        /// <c>x.IsMarked == y.IsMarked</c>, every transition <c>x --e--&gt; x'</c> is matched by
        /// <c>y --e--&gt; y'</c> with <c>(x', y') in R</c>, and symmetrically. Events are compared with
        /// <see cref="object.Equals(object)"/>; alphabets that differ only by events without transitions
        /// do not affect the result. For each NFA, the state set comprises all states appearing in
        /// <see cref="NondeterministicFiniteAutomaton.Transitions"/> (a <c>null</c> transition sequence is
        /// treated as empty) together with <see cref="NondeterministicFiniteAutomaton.InitialState"/>.
        /// </para>
        /// <para>
        /// <b>Algorithm:</b> After validating both automata, returns <c>true</c> immediately if
        /// <paramref name="first"/> and <paramref name="second"/> are the same reference. Otherwise,
        /// builds the disjoint union (so shared <see cref="AbstractState"/> instances are indexed
        /// independently while equal <see cref="AbstractEvent"/> labels are unified), constructs a reverse
        /// CSR adjacency representation, runs Paige–Tarjan labelled partition refinement initialized by
        /// marking, and tests whether both initial states occupy the same final block.
        /// </para>
        /// <para>
        /// Does not mutate inputs and is thread-safe for concurrent read-only calls.
        /// Complexity: <c>O((n + m) log n)</c> worst-case time and <c>O(n + m)</c> space, where
        /// <c>n = |Q1| + |Q2|</c> and <c>m = |delta1| + |delta2|</c> are the combined state and
        /// deduplicated transition counts.
        /// </para>
        /// <para>
        /// References: Milner (1980, 1989); Paige and Tarjan (1987); Fernandez (1990).
        /// </para>
        /// </remarks>
        /// <param name="first">The first nondeterministic finite automaton. Must not be <c>null</c> and must have an initial state.</param>
        /// <param name="second">The second nondeterministic finite automaton. Must not be <c>null</c> and must have an initial state.</param>
        /// <returns><c>true</c> if <paramref name="first"/> and <paramref name="second"/> are strongly bisimilar; otherwise, <c>false</c>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="first"/> or <paramref name="second"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException"><paramref name="first"/> or <paramref name="second"/> has no initial state.</exception>
        public static bool IsBisimilarTo(this NFA first, NFA second)
        {
            ValidatePairWithInitialStates(first, second);

            if (ReferenceEquals(first, second))
                return true;

            var union = BuildDisjointUnion(ExtractNfa(first), ExtractNfa(second));
            var (blockOf, _) = RunPaigeTarjan(
                union.StateCount,
                union.EventCount,
                union.IsMarked,
                union.RevOffsets,
                union.RevOrigins,
                union.RevEvents,
                splitByMarking: true);

            return blockOf[union.FirstInitial] == blockOf[union.SecondInitial];
        }

        #endregion

        #region Observation Equivalence

        /// <summary>
        /// Checks whether two deterministic finite automata <paramref name="first"/> and
        /// <paramref name="second"/> are observationally equivalent (weakly bisimilar) with respect
        /// to <paramref name="unobservableEvents"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Events in <paramref name="unobservableEvents"/> are treated as the silent action <c>tau</c>
        /// (events not appearing in either automaton are ignored). Events are compared using
        /// <see cref="object.Equals(object)"/>; alphabets differing only by events without transitions
        /// do not affect equivalence.
        /// </para>
        /// <para>
        /// Marking is encoded as a visible event <c>omega</c> with a self-loop at every marked state
        /// (Malik, Streader and Reeves, 2006; Flordal and Malik, 2009), so a marked state can only
        /// be equivalent to states that can reach a marked state via <c>tau</c>-moves. This makes
        /// observation equivalence conflict-preserving for compositional nonblocking verification.
        /// </para>
        /// <para>
        /// <b>Algorithm:</b> After validating arguments, returns <c>true</c> immediately if
        /// <paramref name="first"/> and <paramref name="second"/> are the same reference. Otherwise,
        /// builds the disjoint union of both automata, computes reflexive-transitive <c>tau*</c> closures
        /// via BFS from every state, saturates the transition relation for <c>eps</c> (<c>tau*</c>),
        /// <c>omega</c> (<c>tau* --omega--&gt; tau*</c>), and every observable event
        /// (<c>tau* --e--&gt; tau*</c>), and runs Paige–Tarjan partition refinement from a single initial
        /// block before comparing the blocks of the two initial states.
        /// </para>
        /// <para>
        /// Does not mutate inputs and is thread-safe for concurrent read-only calls.
        /// Complexity: <c>O(n^3 (|Sigma_o| + 1) + (n + m_sat) log n)</c> worst-case time and
        /// <c>O(n^2 + m_sat)</c> worst-case space, where <c>n = |Q1| + |Q2|</c>, <c>|Sigma_o|</c> is the
        /// number of distinct observable events labeling transitions, and
        /// <c>m_sat &lt;= n^2 (|Sigma_o| + 2)</c> is the number of saturated transitions.
        /// </para>
        /// <para>
        /// References: Milner (1980, 1989); Paige and Tarjan (1987); Fernandez (1990);
        /// Malik, Streader and Reeves (2006); Flordal and Malik (2009).
        /// </para>
        /// </remarks>
        /// <param name="first">The first deterministic finite automaton. Must not be <c>null</c> and must have an initial state.</param>
        /// <param name="second">The second deterministic finite automaton. Must not be <c>null</c> and must have an initial state.</param>
        /// <param name="unobservableEvents">The set of unobservable events treated as <c>tau</c>. Must not be <c>null</c>; events absent from both automata are ignored.</param>
        /// <returns><c>true</c> if <paramref name="first"/> and <paramref name="second"/> are observationally equivalent; otherwise, <c>false</c>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="first"/>, <paramref name="second"/>, or <paramref name="unobservableEvents"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException"><paramref name="first"/> or <paramref name="second"/> has no initial state (empty DFA).</exception>
        public static bool IsObservationallyEquivalentTo(
            this DFA first,
            DFA second,
            HashSet<AbstractEvent> unobservableEvents)
        {
            ValidatePairWithInitialStates(first, second, unobservableEvents);

            if (ReferenceEquals(first, second))
                return true;

            var union = BuildDisjointUnionRaw(ExtractDfa(first), ExtractDfa(second));
            var saturated = BuildSaturatedLts(
                union.StateCount,
                union.IsMarked,
                union.Events,
                union.Transitions,
                unobservableEvents);

            var (blockOf, _) = RunPaigeTarjan(
                saturated.StateCount,
                saturated.EventCount,
                union.IsMarked,
                saturated.RevOffsets,
                saturated.RevOrigins,
                saturated.RevEvents,
                splitByMarking: false);

            return blockOf[union.FirstInitial] == blockOf[union.SecondInitial];
        }

        /// <summary>
        /// Checks whether two nondeterministic finite automata <paramref name="first"/> and
        /// <paramref name="second"/> are observationally equivalent (weakly bisimilar) with respect
        /// to <paramref name="unobservableEvents"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Events in <paramref name="unobservableEvents"/> are treated as the silent action <c>tau</c>
        /// (events not appearing in either automaton are ignored). Events are compared using
        /// <see cref="object.Equals(object)"/>; alphabets differing only by events without transitions
        /// do not affect equivalence. For each NFA, the state set comprises all states appearing in
        /// <see cref="NondeterministicFiniteAutomaton.Transitions"/> (a <c>null</c> transition sequence is
        /// treated as empty) together with <see cref="NondeterministicFiniteAutomaton.InitialState"/>.
        /// </para>
        /// <para>
        /// Marking is encoded as a visible event <c>omega</c> with a self-loop at every marked state
        /// (Malik, Streader and Reeves, 2006; Flordal and Malik, 2009), so a marked state can only
        /// be equivalent to states that can reach a marked state via <c>tau</c>-moves. This makes
        /// observation equivalence conflict-preserving for compositional nonblocking verification.
        /// </para>
        /// <para>
        /// <b>Algorithm:</b> After validating arguments, returns <c>true</c> immediately if
        /// <paramref name="first"/> and <paramref name="second"/> are the same reference. Otherwise,
        /// builds the disjoint union of both automata, computes reflexive-transitive <c>tau*</c> closures
        /// via BFS from every state, saturates the transition relation for <c>eps</c> (<c>tau*</c>),
        /// <c>omega</c> (<c>tau* --omega--&gt; tau*</c>), and every observable event
        /// (<c>tau* --e--&gt; tau*</c>), and runs Paige–Tarjan partition refinement from a single initial
        /// block before comparing the blocks of the two initial states.
        /// </para>
        /// <para>
        /// Does not mutate inputs and is thread-safe for concurrent read-only calls.
        /// Complexity: <c>O(n^3 (|Sigma_o| + 1) + (n + m_sat) log n)</c> worst-case time and
        /// <c>O(n^2 + m_sat)</c> worst-case space, where <c>n = |Q1| + |Q2|</c>, <c>|Sigma_o|</c> is the
        /// number of distinct observable events labeling transitions, and
        /// <c>m_sat &lt;= n^2 (|Sigma_o| + 2)</c> is the number of saturated transitions.
        /// </para>
        /// <para>
        /// References: Milner (1980, 1989); Paige and Tarjan (1987); Fernandez (1990);
        /// Malik, Streader and Reeves (2006); Flordal and Malik (2009).
        /// </para>
        /// </remarks>
        /// <param name="first">The first nondeterministic finite automaton. Must not be <c>null</c> and must have an initial state.</param>
        /// <param name="second">The second nondeterministic finite automaton. Must not be <c>null</c> and must have an initial state.</param>
        /// <param name="unobservableEvents">The set of unobservable events treated as <c>tau</c>. Must not be <c>null</c>; events absent from both automata are ignored.</param>
        /// <returns><c>true</c> if <paramref name="first"/> and <paramref name="second"/> are observationally equivalent; otherwise, <c>false</c>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="first"/>, <paramref name="second"/>, or <paramref name="unobservableEvents"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException"><paramref name="first"/> or <paramref name="second"/> has no initial state.</exception>
        public static bool IsObservationallyEquivalentTo(
            this NFA first,
            NFA second,
            HashSet<AbstractEvent> unobservableEvents)
        {
            ValidatePairWithInitialStates(first, second, unobservableEvents);

            if (ReferenceEquals(first, second))
                return true;

            var union = BuildDisjointUnionRaw(ExtractNfa(first), ExtractNfa(second));
            var saturated = BuildSaturatedLts(
                union.StateCount,
                union.IsMarked,
                union.Events,
                union.Transitions,
                unobservableEvents);

            var (blockOf, _) = RunPaigeTarjan(
                saturated.StateCount,
                saturated.EventCount,
                union.IsMarked,
                saturated.RevOffsets,
                saturated.RevOrigins,
                saturated.RevEvents,
                splitByMarking: false);

            return blockOf[union.FirstInitial] == blockOf[union.SecondInitial];
        }

        #endregion

        #region Partitions

        /// <summary>
        /// Computes the coarsest strong bisimulation partition of all states (reachable or not) of
        /// <paramref name="automaton"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Two states belong to the same block if and only if they are strongly bisimilar: they have
        /// the same marking (<see cref="AbstractState.IsMarked"/>) and can match each other's outgoing
        /// transitions step-for-step into equivalent blocks. Events are compared with
        /// <see cref="object.Equals(object)"/>; events without transitions do not affect the partition.
        /// For DFAs, strong bisimilarity of the accessible part coincides with equality of generated
        /// and marked languages.
        /// </para>
        /// <para>
        /// <b>Algorithm:</b> Extracts and deterministically orders all distinct states (ordinally by
        /// <see cref="object.ToString()"/>, then by <see cref="AbstractState.IsMarked"/>), builds a
        /// reverse CSR adjacency representation of deduplicated transitions, runs Paige–Tarjan labelled
        /// partition refinement initialized by marking, and materializes blocks ordered by their
        /// smallest sorted member index. Does not mutate <paramref name="automaton"/> and is thread-safe
        /// for concurrent read-only calls.
        /// </para>
        /// <para>
        /// Complexity: <c>O((n + m) log n)</c> worst-case time and <c>O(n + m)</c> space for <c>n</c>
        /// states and <c>m</c> deduplicated transitions.
        /// </para>
        /// <para>
        /// References: Milner (1980, 1989); Paige and Tarjan (1987); Fernandez (1990).
        /// </para>
        /// </remarks>
        /// <param name="automaton">The deterministic finite automaton. Must not be <c>null</c>.</param>
        /// <returns>
        /// A newly allocated <see cref="List{T}"/> of strong bisimulation equivalence classes, each
        /// represented as a <see cref="HashSet{T}"/> of original <see cref="AbstractState"/> objects,
        /// in deterministic order. Returns an empty list if <paramref name="automaton"/> has no states.
        /// </returns>
        /// <exception cref="ArgumentNullException"><paramref name="automaton"/> is <c>null</c>.</exception>
        public static List<HashSet<AbstractState>> BisimulationPartition(this DFA automaton)
        {
            if (automaton == null)
                throw new ArgumentNullException(nameof(automaton));

            var raw = ExtractDfa(automaton);
            return ComputeStrongPartition(raw);
        }

        /// <summary>
        /// Computes the coarsest strong bisimulation partition of all states of
        /// <paramref name="automaton"/> (the states appearing in
        /// <see cref="NondeterministicFiniteAutomaton.Transitions"/> plus
        /// <see cref="NondeterministicFiniteAutomaton.InitialState"/> if non-<c>null</c>).
        /// </summary>
        /// <remarks>
        /// <para>
        /// Two states belong to the same block if and only if they are strongly bisimilar: they have
        /// the same marking (<see cref="AbstractState.IsMarked"/>) and can match each other's outgoing
        /// transitions step-for-step into equivalent blocks. Events are compared with
        /// <see cref="object.Equals(object)"/>; events without transitions do not affect the partition.
        /// A <c>null</c> <see cref="NondeterministicFiniteAutomaton.Transitions"/> sequence is treated as
        /// empty.
        /// </para>
        /// <para>
        /// <b>Algorithm:</b> Collects and deterministically orders all distinct states (ordinally by
        /// <see cref="object.ToString()"/>, then by <see cref="AbstractState.IsMarked"/>), builds a
        /// reverse CSR adjacency representation of deduplicated transitions, runs Paige–Tarjan labelled
        /// partition refinement initialized by marking, and materializes blocks ordered by their
        /// smallest sorted member index. Does not mutate <paramref name="automaton"/> and is thread-safe
        /// for concurrent read-only calls.
        /// </para>
        /// <para>
        /// Complexity: <c>O((n + m) log n)</c> worst-case time and <c>O(n + m)</c> space for <c>n</c>
        /// states and <c>m</c> deduplicated transitions.
        /// </para>
        /// <para>
        /// References: Milner (1980, 1989); Paige and Tarjan (1987); Fernandez (1990).
        /// </para>
        /// </remarks>
        /// <param name="automaton">The nondeterministic finite automaton. Must not be <c>null</c>.</param>
        /// <returns>
        /// A newly allocated <see cref="List{T}"/> of strong bisimulation equivalence classes, each
        /// represented as a <see cref="HashSet{T}"/> of original <see cref="AbstractState"/> objects,
        /// in deterministic order. Returns an empty list if <paramref name="automaton"/> has no states
        /// (<see cref="NondeterministicFiniteAutomaton.InitialState"/> is <c>null</c> and there are no
        /// transitions).
        /// </returns>
        /// <exception cref="ArgumentNullException"><paramref name="automaton"/> is <c>null</c>.</exception>
        public static List<HashSet<AbstractState>> BisimulationPartition(this NFA automaton)
        {
            if (automaton == null)
                throw new ArgumentNullException(nameof(automaton));

            var raw = ExtractNfa(automaton);
            return ComputeStrongPartition(raw);
        }

        /// <summary>
        /// Computes the coarsest observation equivalence (weak bisimulation) partition of all states
        /// (reachable or not) of <paramref name="automaton"/> with respect to
        /// <paramref name="unobservableEvents"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Events in <paramref name="unobservableEvents"/> are treated as the silent action <c>tau</c>
        /// (events not present in <paramref name="automaton"/> are ignored). Marking is treated as a
        /// visible event <c>omega</c> with a self-loop at every marked state (Malik, Streader and
        /// Reeves, 2006; Flordal and Malik, 2009), making observation equivalence conflict-preserving
        /// for compositional nonblocking verification.
        /// </para>
        /// <para>
        /// <b>Algorithm:</b> Extracts and deterministically orders all distinct states, computes
        /// reflexive-transitive <c>tau*</c> closures via BFS, saturates the transition relation for
        /// <c>eps</c> (<c>tau*</c>), <c>omega</c>, and every observable event, runs Paige–Tarjan
        /// partition refinement from a single initial block, and materializes blocks ordered by their
        /// smallest sorted member index. Does not mutate inputs and is thread-safe for concurrent
        /// read-only calls.
        /// </para>
        /// <para>
        /// Complexity: <c>O(n^3 (|Sigma_o| + 1) + (n + m_sat) log n)</c> worst-case time and
        /// <c>O(n^2 + m_sat)</c> worst-case space, where <c>n</c> is the state count, <c>|Sigma_o|</c>
        /// is the number of distinct observable events labeling transitions, and
        /// <c>m_sat &lt;= n^2 (|Sigma_o| + 2)</c> is the number of saturated transitions.
        /// </para>
        /// <para>
        /// References: Milner (1980, 1989); Paige and Tarjan (1987); Fernandez (1990);
        /// Malik, Streader and Reeves (2006); Flordal and Malik (2009).
        /// </para>
        /// </remarks>
        /// <param name="automaton">The deterministic finite automaton. Must not be <c>null</c>.</param>
        /// <param name="unobservableEvents">The set of unobservable events treated as <c>tau</c>. Must not be <c>null</c>; events not in <paramref name="automaton"/> are ignored.</param>
        /// <returns>
        /// A newly allocated <see cref="List{T}"/> of observation equivalence classes, each represented
        /// as a <see cref="HashSet{T}"/> of original <see cref="AbstractState"/> objects, in
        /// deterministic order. Returns an empty list if <paramref name="automaton"/> has no states.
        /// </returns>
        /// <exception cref="ArgumentNullException"><paramref name="automaton"/> or <paramref name="unobservableEvents"/> is <c>null</c>.</exception>
        public static List<HashSet<AbstractState>> ObservationEquivalencePartition(
            this DFA automaton,
            HashSet<AbstractEvent> unobservableEvents)
        {
            if (automaton == null)
                throw new ArgumentNullException(nameof(automaton));
            if (unobservableEvents == null)
                throw new ArgumentNullException(nameof(unobservableEvents));

            var raw = ExtractDfa(automaton);
            return ComputeObservationEquivalencePartition(raw, unobservableEvents);
        }

        /// <summary>
        /// Computes the coarsest observation equivalence (weak bisimulation) partition of all states
        /// of <paramref name="automaton"/> (the states appearing in
        /// <see cref="NondeterministicFiniteAutomaton.Transitions"/> plus
        /// <see cref="NondeterministicFiniteAutomaton.InitialState"/> if non-<c>null</c>) with respect to
        /// <paramref name="unobservableEvents"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Events in <paramref name="unobservableEvents"/> are treated as the silent action <c>tau</c>
        /// (events not present in <paramref name="automaton"/> are ignored). Marking is treated as a
        /// visible event <c>omega</c> with a self-loop at every marked state (Malik, Streader and
        /// Reeves, 2006; Flordal and Malik, 2009), making observation equivalence conflict-preserving
        /// for compositional nonblocking verification. A <c>null</c>
        /// <see cref="NondeterministicFiniteAutomaton.Transitions"/> sequence is treated as empty.
        /// </para>
        /// <para>
        /// <b>Algorithm:</b> Collects and deterministically orders all distinct states, computes
        /// reflexive-transitive <c>tau*</c> closures via BFS, saturates the transition relation for
        /// <c>eps</c> (<c>tau*</c>), <c>omega</c>, and every observable event, runs Paige–Tarjan
        /// partition refinement from a single initial block, and materializes blocks ordered by their
        /// smallest sorted member index. Does not mutate inputs and is thread-safe for concurrent
        /// read-only calls.
        /// </para>
        /// <para>
        /// Complexity: <c>O(n^3 (|Sigma_o| + 1) + (n + m_sat) log n)</c> worst-case time and
        /// <c>O(n^2 + m_sat)</c> worst-case space, where <c>n</c> is the state count, <c>|Sigma_o|</c>
        /// is the number of distinct observable events labeling transitions, and
        /// <c>m_sat &lt;= n^2 (|Sigma_o| + 2)</c> is the number of saturated transitions.
        /// </para>
        /// <para>
        /// References: Milner (1980, 1989); Paige and Tarjan (1987); Fernandez (1990);
        /// Malik, Streader and Reeves (2006); Flordal and Malik (2009).
        /// </para>
        /// </remarks>
        /// <param name="automaton">The nondeterministic finite automaton. Must not be <c>null</c>.</param>
        /// <param name="unobservableEvents">The set of unobservable events treated as <c>tau</c>. Must not be <c>null</c>; events not in <paramref name="automaton"/> are ignored.</param>
        /// <returns>
        /// A newly allocated <see cref="List{T}"/> of observation equivalence classes, each represented
        /// as a <see cref="HashSet{T}"/> of original <see cref="AbstractState"/> objects, in
        /// deterministic order. Returns an empty list if <paramref name="automaton"/> has no states
        /// (<see cref="NondeterministicFiniteAutomaton.InitialState"/> is <c>null</c> and there are no
        /// transitions).
        /// </returns>
        /// <exception cref="ArgumentNullException"><paramref name="automaton"/> or <paramref name="unobservableEvents"/> is <c>null</c>.</exception>
        public static List<HashSet<AbstractState>> ObservationEquivalencePartition(
            this NFA automaton,
            HashSet<AbstractEvent> unobservableEvents)
        {
            if (automaton == null)
                throw new ArgumentNullException(nameof(automaton));
            if (unobservableEvents == null)
                throw new ArgumentNullException(nameof(unobservableEvents));

            var raw = ExtractNfa(automaton);
            return ComputeObservationEquivalencePartition(raw, unobservableEvents);
        }

        #endregion

        #region Quotients

        /// <summary>
        /// Constructs the strong bisimulation quotient of <paramref name="automaton"/> as a
        /// deterministic finite automaton named <c>"Bisim(&lt;Name&gt;)"</c>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Each state of the quotient represents an equivalence class of strong bisimulation: a
        /// singleton block reuses the original <see cref="AbstractState"/> instance, while a block
        /// with multiple members becomes a new <see cref="State"/> named
        /// <c>"{" + string.Join("|", memberNamesSortedOrdinal) + "}"</c> with the common marking of its
        /// members (appending <c>"#1"</c>, <c>"#2"</c>, etc. if a generated state collides with another
        /// quotient state). Transitions are <c>[x] --e--&gt; [x']</c> for every original transition
        /// <c>x --e--&gt; x'</c> (deduplicated, reusing original <see cref="AbstractEvent"/> instances),
        /// which is deterministic because bisimilar states have bisimilar successors. The initial state
        /// is the block of <see cref="DeterministicFiniteAutomaton.InitialState"/>.
        /// </para>
        /// <para>
        /// Because the quotient is constructed via the transition-based
        /// <see cref="DeterministicFiniteAutomaton"/> constructor, events labeling no transitions and
        /// isolated non-initial blocks with no incident transitions are omitted from the returned
        /// automaton. If <paramref name="automaton"/> is empty (<see cref="DeterministicFiniteAutomaton.Size"/>
        /// is 0 or <see cref="DeterministicFiniteAutomaton.InitialState"/> is <c>null</c>), a clone
        /// (<see cref="DeterministicFiniteAutomaton.Clone()"/>) preserving the original name is returned.
        /// For DFAs, strong bisimilarity of the accessible parts coincides with equality of generated
        /// and marked languages, so the quotient preserves both languages.
        /// </para>
        /// <para>
        /// Does not mutate <paramref name="automaton"/> and is thread-safe for concurrent read-only calls.
        /// Complexity: <c>O((n + m) log n)</c> time and <c>O(n + m)</c> space for Paige–Tarjan
        /// refinement and quotient transition construction, plus <c>O(m_q (n_q + |Sigma_q|))</c> time to
        /// construct the resulting <see cref="DeterministicFiniteAutomaton"/> (where <c>n_q &lt;= n</c>,
        /// <c>m_q &lt;= m</c>, and <c>|Sigma_q|</c> are the quotient's state, transition, and active-event
        /// counts).
        /// </para>
        /// <para>
        /// References: Milner (1980, 1989); Paige and Tarjan (1987); Fernandez (1990).
        /// </para>
        /// </remarks>
        /// <param name="automaton">The deterministic finite automaton. Must not be <c>null</c>.</param>
        /// <returns>
        /// A new <see cref="DeterministicFiniteAutomaton"/> representing the strong bisimulation
        /// quotient named <c>"Bisim(&lt;Name&gt;)"</c>, or a clone via
        /// <see cref="DeterministicFiniteAutomaton.Clone()"/> if <paramref name="automaton"/> is empty.
        /// </returns>
        /// <exception cref="ArgumentNullException"><paramref name="automaton"/> is <c>null</c>.</exception>
        public static DFA BisimulationQuotient(this DFA automaton)
        {
            if (automaton == null)
                throw new ArgumentNullException(nameof(automaton));

            if (automaton.Size == 0 || automaton.InitialState == null)
                return automaton.Clone();

            var raw = ExtractDfa(automaton);
            var (blockOf, blockCount) = ComputeStrongBlocks(raw);
            var (blockStates, canonicalBlockOf) = BuildBlockStates(raw.States, blockOf, blockCount);

            var transitions = BuildQuotientTransitions(
                raw.Transitions,
                raw.Events,
                canonicalBlockOf,
                blockStates,
                dropUnobservableSelfLoops: false,
                isUnobservableEvent: null);

            var initialBlockState = blockStates[canonicalBlockOf[raw.InitialIndex]];
            return new DFA(transitions, initialBlockState, $"Bisim({automaton.Name})");
        }

        /// <summary>
        /// Constructs the strong bisimulation quotient of <paramref name="automaton"/> as a
        /// nondeterministic finite automaton named <c>"Bisim(&lt;Name&gt;)"</c>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Each state of the quotient represents an equivalence class of strong bisimulation: a
        /// singleton block reuses the original <see cref="AbstractState"/> instance, while a block
        /// with multiple members becomes a new <see cref="State"/> named
        /// <c>"{" + string.Join("|", memberNamesSortedOrdinal) + "}"</c> marked iff its members are
        /// marked (appending <c>"#1"</c>, <c>"#2"</c>, etc. if a generated state collides with another
        /// quotient state). For every original transition <c>x --e--&gt; x'</c>, the quotient contains
        /// <c>[x] --e--&gt; [x']</c> (deduplicated, reusing the original <see cref="AbstractEvent"/>
        /// instances). The initial state is the block of
        /// <see cref="NondeterministicFiniteAutomaton.InitialState"/>.
        /// </para>
        /// <para>
        /// Because <see cref="NondeterministicFiniteAutomaton.States"/> is derived from
        /// <see cref="NondeterministicFiniteAutomaton.Transitions"/>, isolated blocks without incident
        /// transitions do not appear in <see cref="NondeterministicFiniteAutomaton.States"/>, while
        /// <see cref="NondeterministicFiniteAutomaton.InitialState"/> is always set to the initial
        /// block state. A <c>null</c> <see cref="NondeterministicFiniteAutomaton.Transitions"/> sequence
        /// is treated as empty.
        /// </para>
        /// <para>
        /// Does not mutate <paramref name="automaton"/> and is thread-safe for concurrent read-only calls.
        /// Complexity: <c>O((n + m) log n)</c> worst-case time and <c>O(n + m)</c> space for <c>n</c>
        /// states and <c>m</c> deduplicated transitions.
        /// </para>
        /// <para>
        /// References: Milner (1980, 1989); Paige and Tarjan (1987); Fernandez (1990).
        /// </para>
        /// </remarks>
        /// <param name="automaton">The nondeterministic finite automaton. Must not be <c>null</c> and must have an initial state.</param>
        /// <returns>A new <see cref="NondeterministicFiniteAutomaton"/> named <c>"Bisim(&lt;Name&gt;)"</c> representing the strong bisimulation quotient.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="automaton"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException"><paramref name="automaton"/> has no initial state.</exception>
        public static NFA BisimulationQuotient(this NFA automaton)
        {
            if (automaton == null)
                throw new ArgumentNullException(nameof(automaton));
            if (automaton.InitialState == null)
                throw new ArgumentException("The automaton has no initial state.", nameof(automaton));

            var raw = ExtractNfa(automaton);
            var (blockOf, blockCount) = ComputeStrongBlocks(raw);
            var (blockStates, canonicalBlockOf) = BuildBlockStates(raw.States, blockOf, blockCount);

            var transitions = BuildQuotientTransitions(
                raw.Transitions,
                raw.Events,
                canonicalBlockOf,
                blockStates,
                dropUnobservableSelfLoops: false,
                isUnobservableEvent: null);

            var initialBlockState = blockStates[canonicalBlockOf[raw.InitialIndex]];
            return new NFA(transitions, initialBlockState, $"Bisim({automaton.Name})");
        }

        /// <summary>
        /// Constructs the observation equivalence (weak bisimulation) quotient of
        /// <paramref name="automaton"/> with respect to <paramref name="unobservableEvents"/> as a
        /// nondeterministic finite automaton named <c>"OE(&lt;Name&gt;)"</c>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Uses the <c>omega</c>-marking convention (Malik, Streader and Reeves, 2006; Flordal and
        /// Malik, 2009), where marking is modeled as a visible self-loop event <c>omega</c> at every
        /// marked state, making observation equivalence conflict-preserving for compositional
        /// nonblocking verification.
        /// </para>
        /// <para>
        /// Each state of the quotient represents an observation equivalence class: a singleton block
        /// reuses the original <see cref="AbstractState"/> instance, while a block with multiple
        /// members becomes a new <see cref="State"/> named
        /// <c>"{" + string.Join("|", memberNamesSortedOrdinal) + "}"</c> that is marked if and only if
        /// at least one member is marked (appending <c>"#1"</c>, <c>"#2"</c>, etc. if a generated state
        /// collides with another quotient state). For every original transition <c>x --e--&gt; x'</c>,
        /// the quotient contains <c>[x] --e--&gt; [x']</c> (deduplicated, reusing the original
        /// <see cref="AbstractEvent"/> instances), except that self-loops on unobservable events
        /// (<c>[x] == [x']</c> with <c>e in unobservableEvents</c>) are omitted since silent self-loops
        /// do not affect weak bisimulation. Returned as a <see cref="NondeterministicFiniteAutomaton"/>
        /// because merging observationally equivalent states may introduce nondeterminism; isolated
        /// blocks without incident transitions do not appear in
        /// <see cref="NondeterministicFiniteAutomaton.States"/>, while
        /// <see cref="NondeterministicFiniteAutomaton.InitialState"/> is always set to the block of
        /// <see cref="DeterministicFiniteAutomaton.InitialState"/>.
        /// </para>
        /// <para>
        /// Does not mutate inputs and is thread-safe for concurrent read-only calls.
        /// Complexity: <c>O(n^3 (|Sigma_o| + 1) + (n + m_sat) log n)</c> worst-case time and
        /// <c>O(n^2 + m_sat)</c> worst-case space, where <c>n</c> is the state count, <c>|Sigma_o|</c>
        /// is the number of distinct observable events labeling transitions, and
        /// <c>m_sat &lt;= n^2 (|Sigma_o| + 2)</c> is the number of saturated transitions.
        /// </para>
        /// <para>
        /// References: Milner (1980, 1989); Paige and Tarjan (1987); Fernandez (1990);
        /// Malik, Streader and Reeves (2006); Flordal and Malik (2009).
        /// </para>
        /// </remarks>
        /// <param name="automaton">The deterministic finite automaton. Must not be <c>null</c> and must have an initial state.</param>
        /// <param name="unobservableEvents">The set of unobservable events treated as <c>tau</c>. Must not be <c>null</c>; events not in <paramref name="automaton"/> are ignored.</param>
        /// <returns>A new <see cref="NondeterministicFiniteAutomaton"/> named <c>"OE(&lt;Name&gt;)"</c> representing the observation equivalence quotient.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="automaton"/> or <paramref name="unobservableEvents"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException"><paramref name="automaton"/> has no initial state (empty DFA).</exception>
        public static NFA ObservationEquivalenceQuotient(
            this DFA automaton,
            HashSet<AbstractEvent> unobservableEvents)
        {
            if (automaton == null)
                throw new ArgumentNullException(nameof(automaton));
            if (unobservableEvents == null)
                throw new ArgumentNullException(nameof(unobservableEvents));
            if (automaton.InitialState == null)
                throw new ArgumentException("The automaton has no initial state.", nameof(automaton));

            var raw = ExtractDfa(automaton);
            return BuildObservationEquivalenceQuotient(raw, unobservableEvents, automaton.Name);
        }

        /// <summary>
        /// Constructs the observation equivalence (weak bisimulation) quotient of
        /// <paramref name="automaton"/> with respect to <paramref name="unobservableEvents"/> as a
        /// nondeterministic finite automaton named <c>"OE(&lt;Name&gt;)"</c>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Uses the <c>omega</c>-marking convention (Malik, Streader and Reeves, 2006; Flordal and
        /// Malik, 2009), where marking is modeled as a visible self-loop event <c>omega</c> at every
        /// marked state, making observation equivalence conflict-preserving for compositional
        /// nonblocking verification.
        /// </para>
        /// <para>
        /// Each state of the quotient represents an observation equivalence class: a singleton block
        /// reuses the original <see cref="AbstractState"/> instance, while a block with multiple
        /// members becomes a new <see cref="State"/> named
        /// <c>"{" + string.Join("|", memberNamesSortedOrdinal) + "}"</c> that is marked if and only if
        /// at least one member is marked (appending <c>"#1"</c>, <c>"#2"</c>, etc. if a generated state
        /// collides with another quotient state). For every original transition <c>x --e--&gt; x'</c>,
        /// the quotient contains <c>[x] --e--&gt; [x']</c> (deduplicated, reusing the original
        /// <see cref="AbstractEvent"/> instances), except that self-loops on unobservable events
        /// (<c>[x] == [x']</c> with <c>e in unobservableEvents</c>) are omitted since silent self-loops
        /// do not affect weak bisimulation. Because <see cref="NondeterministicFiniteAutomaton.States"/>
        /// is derived from <see cref="NondeterministicFiniteAutomaton.Transitions"/>, isolated blocks
        /// without incident transitions do not appear in
        /// <see cref="NondeterministicFiniteAutomaton.States"/>, while
        /// <see cref="NondeterministicFiniteAutomaton.InitialState"/> is always set to the block of
        /// <paramref name="automaton"/>'s initial state. A <c>null</c>
        /// <see cref="NondeterministicFiniteAutomaton.Transitions"/> sequence is treated as empty.
        /// </para>
        /// <para>
        /// Does not mutate inputs and is thread-safe for concurrent read-only calls.
        /// Complexity: <c>O(n^3 (|Sigma_o| + 1) + (n + m_sat) log n)</c> worst-case time and
        /// <c>O(n^2 + m_sat)</c> worst-case space, where <c>n</c> is the state count, <c>|Sigma_o|</c>
        /// is the number of distinct observable events labeling transitions, and
        /// <c>m_sat &lt;= n^2 (|Sigma_o| + 2)</c> is the number of saturated transitions.
        /// </para>
        /// <para>
        /// References: Milner (1980, 1989); Paige and Tarjan (1987); Fernandez (1990);
        /// Malik, Streader and Reeves (2006); Flordal and Malik (2009).
        /// </para>
        /// </remarks>
        /// <param name="automaton">The nondeterministic finite automaton. Must not be <c>null</c> and must have an initial state.</param>
        /// <param name="unobservableEvents">The set of unobservable events treated as <c>tau</c>. Must not be <c>null</c>; events not in <paramref name="automaton"/> are ignored.</param>
        /// <returns>A new <see cref="NondeterministicFiniteAutomaton"/> named <c>"OE(&lt;Name&gt;)"</c> representing the observation equivalence quotient.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="automaton"/> or <paramref name="unobservableEvents"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException"><paramref name="automaton"/> has no initial state.</exception>
        public static NFA ObservationEquivalenceQuotient(
            this NFA automaton,
            HashSet<AbstractEvent> unobservableEvents)
        {
            if (automaton == null)
                throw new ArgumentNullException(nameof(automaton));
            if (unobservableEvents == null)
                throw new ArgumentNullException(nameof(unobservableEvents));
            if (automaton.InitialState == null)
                throw new ArgumentException("The automaton has no initial state.", nameof(automaton));

            var raw = ExtractNfa(automaton);
            return BuildObservationEquivalenceQuotient(raw, unobservableEvents, automaton.Name);
        }

        #endregion

        #region Internal LTS Construction and Saturation

        private sealed class RawAutomaton
        {
            public AbstractState[] States { get; }
            public bool[] IsMarked { get; }
            public int InitialIndex { get; }
            public AbstractEvent[] Events { get; }
            public List<(int Origin, int EventIdx, int Dest)> Transitions { get; }

            public RawAutomaton(
                AbstractState[] states,
                bool[] isMarked,
                int initialIndex,
                AbstractEvent[] events,
                List<(int Origin, int EventIdx, int Dest)> transitions)
            {
                States = states;
                IsMarked = isMarked;
                InitialIndex = initialIndex;
                Events = events;
                Transitions = transitions;
            }
        }

        private sealed class DisjointUnionRaw
        {
            public int StateCount { get; }
            public bool[] IsMarked { get; }
            public int FirstInitial { get; }
            public int SecondInitial { get; }
            public AbstractEvent[] Events { get; }
            public List<(int Origin, int EventIdx, int Dest)> Transitions { get; }

            public DisjointUnionRaw(
                int stateCount,
                bool[] isMarked,
                int firstInitial,
                int secondInitial,
                AbstractEvent[] events,
                List<(int Origin, int EventIdx, int Dest)> transitions)
            {
                StateCount = stateCount;
                IsMarked = isMarked;
                FirstInitial = firstInitial;
                SecondInitial = secondInitial;
                Events = events;
                Transitions = transitions;
            }
        }

        private sealed class DisjointUnionCsr
        {
            public int StateCount { get; }
            public int EventCount { get; }
            public bool[] IsMarked { get; }
            public int FirstInitial { get; }
            public int SecondInitial { get; }
            public int[] RevOffsets { get; }
            public int[] RevOrigins { get; }
            public int[] RevEvents { get; }

            public DisjointUnionCsr(
                int stateCount,
                int eventCount,
                bool[] isMarked,
                int firstInitial,
                int secondInitial,
                int[] revOffsets,
                int[] revOrigins,
                int[] revEvents)
            {
                StateCount = stateCount;
                EventCount = eventCount;
                IsMarked = isMarked;
                FirstInitial = firstInitial;
                SecondInitial = secondInitial;
                RevOffsets = revOffsets;
                RevOrigins = revOrigins;
                RevEvents = revEvents;
            }
        }

        private sealed class SaturatedLtsCsr
        {
            public int StateCount { get; }
            public int EventCount { get; }
            public int[] RevOffsets { get; }
            public int[] RevOrigins { get; }
            public int[] RevEvents { get; }

            public SaturatedLtsCsr(
                int stateCount,
                int eventCount,
                int[] revOffsets,
                int[] revOrigins,
                int[] revEvents)
            {
                StateCount = stateCount;
                EventCount = eventCount;
                RevOffsets = revOffsets;
                RevOrigins = revOrigins;
                RevEvents = revEvents;
            }
        }

        private static void ValidatePairWithInitialStates(DFA first, DFA second)
        {
            if (first == null)
                throw new ArgumentNullException(nameof(first));
            if (second == null)
                throw new ArgumentNullException(nameof(second));
            if (first.InitialState == null)
                throw new ArgumentException("The first automaton has no initial state.", nameof(first));
            if (second.InitialState == null)
                throw new ArgumentException("The second automaton has no initial state.", nameof(second));
        }

        private static void ValidatePairWithInitialStates(NFA first, NFA second)
        {
            if (first == null)
                throw new ArgumentNullException(nameof(first));
            if (second == null)
                throw new ArgumentNullException(nameof(second));
            if (first.InitialState == null)
                throw new ArgumentException("The first automaton has no initial state.", nameof(first));
            if (second.InitialState == null)
                throw new ArgumentException("The second automaton has no initial state.", nameof(second));
        }

        private static void ValidatePairWithInitialStates(
            DFA first,
            DFA second,
            HashSet<AbstractEvent> unobservableEvents)
        {
            if (first == null)
                throw new ArgumentNullException(nameof(first));
            if (second == null)
                throw new ArgumentNullException(nameof(second));
            if (unobservableEvents == null)
                throw new ArgumentNullException(nameof(unobservableEvents));
            if (first.InitialState == null)
                throw new ArgumentException("The first automaton has no initial state.", nameof(first));
            if (second.InitialState == null)
                throw new ArgumentException("The second automaton has no initial state.", nameof(second));
        }

        private static void ValidatePairWithInitialStates(
            NFA first,
            NFA second,
            HashSet<AbstractEvent> unobservableEvents)
        {
            if (first == null)
                throw new ArgumentNullException(nameof(first));
            if (second == null)
                throw new ArgumentNullException(nameof(second));
            if (unobservableEvents == null)
                throw new ArgumentNullException(nameof(unobservableEvents));
            if (first.InitialState == null)
                throw new ArgumentException("The first automaton has no initial state.", nameof(first));
            if (second.InitialState == null)
                throw new ArgumentException("The second automaton has no initial state.", nameof(second));
        }

        private static RawAutomaton ExtractDfa(DFA automaton)
        {
            var states = automaton.States
                .Distinct()
                .OrderBy(s => s.ToString() ?? string.Empty, StringComparer.Ordinal)
                .ThenBy(s => s.IsMarked)
                .ToArray();

            var stateToIndex = new Dictionary<AbstractState, int>(states.Length);
            var isMarked = new bool[states.Length];
            for (var i = 0; i < states.Length; i++)
            {
                stateToIndex[states[i]] = i;
                isMarked[i] = states[i].IsMarked;
            }

            var initialIndex = -1;
            var initialState = automaton.InitialState;
            if (initialState != null && stateToIndex.TryGetValue(initialState, out var idx))
                initialIndex = idx;

            var eventToIndex = new Dictionary<AbstractEvent, int>();
            var events = new List<AbstractEvent>();
            var transitions = new List<(int Origin, int EventIdx, int Dest)>();
            var seenTransitions = new HashSet<(int Origin, int EventIdx, int Dest)>();

            if (states.Length > 0)
            {
                foreach (var t in automaton.Transitions)
                {
                    if (!stateToIndex.TryGetValue(t.Origin, out var o) ||
                        !stateToIndex.TryGetValue(t.Destination, out var d))
                        continue;

                    if (!eventToIndex.TryGetValue(t.Trigger, out var e))
                    {
                        e = events.Count;
                        eventToIndex.Add(t.Trigger, e);
                        events.Add(t.Trigger);
                    }

                    var triple = (o, e, d);
                    if (seenTransitions.Add(triple))
                        transitions.Add(triple);
                }
            }

            return new RawAutomaton(states, isMarked, initialIndex, events.ToArray(), transitions);
        }

        private static RawAutomaton ExtractNfa(NFA automaton)
        {
            var rawTransitions = automaton.Transitions != null
                ? (automaton.Transitions as IList<Transition> ?? automaton.Transitions.ToList())
                : Array.Empty<Transition>();

            var stateSet = new HashSet<AbstractState>();
            if (automaton.InitialState != null)
                stateSet.Add(automaton.InitialState);

            for (var i = 0; i < rawTransitions.Count; i++)
            {
                var t = rawTransitions[i];
                stateSet.Add(t.Origin);
                stateSet.Add(t.Destination);
            }

            var states = stateSet
                .OrderBy(s => s.ToString() ?? string.Empty, StringComparer.Ordinal)
                .ThenBy(s => s.IsMarked)
                .ToArray();

            var stateToIndex = new Dictionary<AbstractState, int>(states.Length);
            var isMarked = new bool[states.Length];
            for (var i = 0; i < states.Length; i++)
            {
                stateToIndex[states[i]] = i;
                isMarked[i] = states[i].IsMarked;
            }

            var initialIndex = -1;
            if (automaton.InitialState != null && stateToIndex.TryGetValue(automaton.InitialState, out var idx))
                initialIndex = idx;

            var eventToIndex = new Dictionary<AbstractEvent, int>();
            var events = new List<AbstractEvent>();
            var transitions = new List<(int Origin, int EventIdx, int Dest)>(rawTransitions.Count);
            var seenTransitions = new HashSet<(int Origin, int EventIdx, int Dest)>();

            for (var i = 0; i < rawTransitions.Count; i++)
            {
                var t = rawTransitions[i];
                var o = stateToIndex[t.Origin];
                var d = stateToIndex[t.Destination];

                if (!eventToIndex.TryGetValue(t.Trigger, out var e))
                {
                    e = events.Count;
                    eventToIndex.Add(t.Trigger, e);
                    events.Add(t.Trigger);
                }

                var triple = (o, e, d);
                if (seenTransitions.Add(triple))
                    transitions.Add(triple);
            }

            return new RawAutomaton(states, isMarked, initialIndex, events.ToArray(), transitions);
        }

        private static DisjointUnionRaw BuildDisjointUnionRaw(RawAutomaton first, RawAutomaton second)
        {
            var n1 = first.States.Length;
            var n2 = second.States.Length;
            var totalStates = n1 + n2;

            var isMarked = new bool[totalStates];
            Array.Copy(first.IsMarked, 0, isMarked, 0, n1);
            Array.Copy(second.IsMarked, 0, isMarked, n1, n2);

            // Share event indices across both automata using AbstractEvent.Equals.
            var eventToIndex = new Dictionary<AbstractEvent, int>(first.Events.Length + second.Events.Length);
            var events = new List<AbstractEvent>(first.Events.Length + second.Events.Length);

            var firstEventMap = new int[first.Events.Length];
            for (var i = 0; i < first.Events.Length; i++)
            {
                var ev = first.Events[i];
                if (!eventToIndex.TryGetValue(ev, out var id))
                {
                    id = events.Count;
                    eventToIndex.Add(ev, id);
                    events.Add(ev);
                }
                firstEventMap[i] = id;
            }

            var secondEventMap = new int[second.Events.Length];
            for (var i = 0; i < second.Events.Length; i++)
            {
                var ev = second.Events[i];
                if (!eventToIndex.TryGetValue(ev, out var id))
                {
                    id = events.Count;
                    eventToIndex.Add(ev, id);
                    events.Add(ev);
                }
                secondEventMap[i] = id;
            }

            var transitions = new List<(int Origin, int EventIdx, int Dest)>(
                first.Transitions.Count + second.Transitions.Count);

            for (var i = 0; i < first.Transitions.Count; i++)
            {
                var (o, e, d) = first.Transitions[i];
                transitions.Add((o, firstEventMap[e], d));
            }

            for (var i = 0; i < second.Transitions.Count; i++)
            {
                var (o, e, d) = second.Transitions[i];
                transitions.Add((n1 + o, secondEventMap[e], n1 + d));
            }

            return new DisjointUnionRaw(
                totalStates,
                isMarked,
                first.InitialIndex,
                n1 + second.InitialIndex,
                events.ToArray(),
                transitions);
        }

        private static DisjointUnionCsr BuildDisjointUnion(RawAutomaton first, RawAutomaton second)
        {
            var union = BuildDisjointUnionRaw(first, second);
            var (revOffsets, revOrigins, revEvents) = BuildReverseCsr(union.StateCount, union.Transitions);
            return new DisjointUnionCsr(
                union.StateCount,
                union.Events.Length,
                union.IsMarked,
                union.FirstInitial,
                union.SecondInitial,
                revOffsets,
                revOrigins,
                revEvents);
        }

        /// <summary>
        /// Upper bound, in saturated transitions, above which the compositional conflict check replaces the
        /// observation-equivalence quotient by the strong-bisimulation quotient (see
        /// <see cref="ObservationEquivalenceSaturationExceeds"/>).
        /// </summary>
        internal const long ObservationEquivalenceSaturationBudget = 2_000_000;

        /// <summary>
        /// Estimates, with work bounded by <paramref name="budget"/>, whether the saturated LTS built for observation
        /// equivalence would exceed <paramref name="budget"/> transitions. The estimate counts the eps moves
        /// (sum of |tau*(x)|) plus, for every state x, the weak observable moves sum over y in tau*(x) and every
        /// observable transition (y, e, z) of |tau*(z)|; this is an upper bound of the deduplicated saturation and
        /// grows quadratically when tau-closures are large. This first pass has no marking information;
        /// the partition entry point completes the check with the actual marking before saturation.
        /// </summary>
        internal static bool ObservationEquivalenceSaturationExceeds(
            int stateCount,
            IReadOnlyList<(int Origin, int EventIdx, int Dest)> transitions,
            long budget) => SaturationExceedsWithMarking(stateCount, transitions, budget, null);

        internal static bool SaturationExceedsWithMarking(
            int stateCount,
            IReadOnlyList<(int Origin, int EventIdx, int Dest)> transitions,
            long budget,
            bool[] isMarked)
        {
            var tau = new List<int>[stateCount];
            var obsDests = new List<int>[stateCount];
            for (var i = 0; i < transitions.Count; i++)
            {
                var (o, e, d) = transitions[i];
                if (e < 0)
                {
                    if (o != d)
                        (tau[o] ??= new List<int>()).Add(d);
                }
                else
                {
                    (obsDests[o] ??= new List<int>()).Add(d);
                }
            }

            var visited = new int[stateCount];
            var stamp = 0;
            var stack = new Stack<int>();
            long total = 0;

            // Visits tau*(x), calling visit for every member; stops early once the running total exceeds the budget.
            bool Walk(int x, Func<int, long> weight)
            {
                stamp++;
                visited[x] = stamp;
                stack.Push(x);
                while (stack.Count > 0)
                {
                    var y = stack.Pop();
                    var increment = weight(y);
                    if (increment > budget - total)
                    {
                        stack.Clear();
                        return true;
                    }
                    total += increment;

                    var next = tau[y];
                    if (next == null)
                        continue;
                    for (var k = 0; k < next.Count; k++)
                    {
                        var z = next[k];
                        if (visited[z] == stamp)
                            continue;
                        visited[z] = stamp;
                        stack.Push(z);
                    }
                }

                return false;
            }

            var closureSize = new long[stateCount];
            for (var x = 0; x < stateCount; x++)
            {
                var before = total;
                if (Walk(x, _ => 1))
                    return true;
                closureSize[x] = total - before;
            }

            var weakOut = new long[stateCount];
            for (var y = 0; y < stateCount; y++)
            {
                var dests = obsDests[y];
                if (dests == null)
                    continue;
                for (var k = 0; k < dests.Count; k++)
                    weakOut[y] += closureSize[dests[k]];
            }

            // A marked y contributes tau*(y) via its omega loop. The union of these closures
            // is contained in tau*(x), so cap the upper bound to avoid cubic estimates on cycles.
            long omega = 0;
            long Weight(int y)
            {
                if (isMarked != null && isMarked[y]) omega += closureSize[y];
                return weakOut[y];
            }

            Func<int, long> weakWeight = Weight;
            for (var x = 0; x < stateCount; x++)
            {
                omega = 0;
                if (Walk(x, weakWeight)) return true;
                var markingMoves = Math.Min(omega, closureSize[x]);
                if (markingMoves > budget - total) return true;
                total += markingMoves;
            }

            return false;
        }

        /// <summary>
        /// Coarsest strong bisimulation that respects marking on an integer LTS whose silent transitions
        /// (<c>EventIdx &lt; 0</c>) are treated as an ordinary label. It refines observation equivalence, so its
        /// quotient also preserves conflicts, and it costs O(m log n) with no saturation.
        /// </summary>
        internal static (int[] BlockOf, int BlockCount) ComputeStrongBisimulationPartitionCore(
            int stateCount,
            int visibleEventCount,
            bool[] isMarked,
            IReadOnlyList<(int Origin, int EventIdx, int Dest)> transitions)
        {
            if (stateCount == 0)
                return (Array.Empty<int>(), 0);

            if (stateCount == 1)
                return (new[] { 0 }, 1);

            var tauLabel = visibleEventCount;
            var labelled = new List<(int Origin, int EventIdx, int Dest)>(transitions.Count);
            for (var i = 0; i < transitions.Count; i++)
            {
                var (o, e, d) = transitions[i];
                labelled.Add((o, e < 0 ? tauLabel : e, d));
            }

            var (revOffsets, revOrigins, revEvents) = BuildReverseCsr(stateCount, labelled);
            return RunPaigeTarjan(stateCount, visibleEventCount + 1, isMarked, revOffsets, revOrigins, revEvents, splitByMarking: true);
        }

        private static (int[] RevOffsets, int[] RevOrigins, int[] RevEvents) BuildReverseCsr(
            int stateCount,
            List<(int Origin, int EventIdx, int Dest)> transitions)
        {
            var m = transitions.Count;
            var revCounts = new int[stateCount];
            for (var i = 0; i < m; i++)
                revCounts[transitions[i].Dest]++;

            var revOffsets = new int[stateCount + 1];
            for (var s = 0; s < stateCount; s++)
                revOffsets[s + 1] = revOffsets[s] + revCounts[s];

            var revOrigins = new int[m];
            var revEvents = new int[m];
            var cursor = new int[stateCount];
            Array.Copy(revOffsets, cursor, stateCount);

            for (var i = 0; i < m; i++)
            {
                var (o, e, d) = transitions[i];
                var pos = cursor[d]++;
                revOrigins[pos] = o;
                revEvents[pos] = e;
            }

            return (revOffsets, revOrigins, revEvents);
        }

        /// <summary>
        /// Saturates an LTS with respect to <paramref name="unobservableEvents"/>:
        /// computes reflexive-transitive <c>tau*</c> closures, then constructs weak transitions for
        /// <c>eps</c> (<c>x ==eps==&gt; y</c> iff <c>y in tau*(x)</c>), every observable event <c>e</c>
        /// (<c>x ==e==&gt; y</c> iff <c>x tau* --e--&gt; tau* y</c>), and the marking event <c>omega</c>
        /// (<c>x ==omega==&gt; y</c> iff there exists a marked <c>m in tau*(x)</c> with
        /// <c>y in tau*(m)</c>).
        /// </summary>
        private static SaturatedLtsCsr BuildSaturatedLts(
            int stateCount,
            bool[] isMarked,
            AbstractEvent[] events,
            List<(int Origin, int EventIdx, int Dest)> transitions,
            HashSet<AbstractEvent> unobservableEvents)
        {
            // Map original events to either unobservable (-1) or dense observable indices [0..obsCount).
            var obsMap = new int[events.Length];
            var obsCount = 0;
            for (var i = 0; i < events.Length; i++)
            {
                if (unobservableEvents.Contains(events[i]))
                    obsMap[i] = -1;
                else
                    obsMap[i] = obsCount++;
            }

            var unobsAdj = new List<int>[stateCount];
            var obsAdj = new List<(int ObsEventIdx, int Dest)>[stateCount];

            for (var i = 0; i < transitions.Count; i++)
            {
                var (o, e, d) = transitions[i];
                var obsIdx = obsMap[e];
                if (obsIdx == -1)
                {
                    if (o == d)
                        continue; // tau self-loops do not affect tau* closure
                    unobsAdj[o] ??= new List<int>();
                    unobsAdj[o].Add(d);
                }
                else
                {
                    obsAdj[o] ??= new List<(int ObsEventIdx, int Dest)>();
                    obsAdj[o].Add((obsIdx, d));
                }
            }

            return BuildSaturatedLtsCore(
                stateCount,
                obsCount,
                isMarked,
                unobsAdj,
                obsAdj,
                transitions.Count);
        }

        /// <summary>
        /// Computes the compositional observation equivalence partition (or the finer strong partition
        /// if including marking exceeds the saturation budget) on an integer
        /// labelled transition system with marking encoded as an <c>omega</c> self-loop on marked states.
        /// Visible events must be dense indices in <c>[0, visibleEventCount)</c>; silent (<c>tau</c>)
        /// transitions use <c>EventIdx &lt; 0</c>.
        /// </summary>
        internal static (int[] BlockOf, int BlockCount) ComputeObservationEquivalencePartitionCore(
            int stateCount,
            int visibleEventCount,
            bool[] isMarked,
            IReadOnlyList<(int Origin, int EventIdx, int Dest)> transitions)
        {
            if (stateCount == 0)
                return (Array.Empty<int>(), 0);

            if (stateCount == 1)
                return (new[] { 0 }, 1);

            // Only the compositional partition path uses the budget. Skip the second pass if
            // even the complete labelled graph (including epsilon and omega) fits.
            if ((long)stateCount * stateCount > ObservationEquivalenceSaturationBudget / (visibleEventCount + 2L)
                && Array.IndexOf(isMarked, true) >= 0
                && SaturationExceedsWithMarking(stateCount, transitions, ObservationEquivalenceSaturationBudget, isMarked))
                return ComputeStrongBisimulationPartitionCore(stateCount, visibleEventCount, isMarked, transitions);

            var unobsAdj = new List<int>[stateCount];
            var obsAdj = new List<(int ObsEventIdx, int Dest)>[stateCount];

            for (var i = 0; i < transitions.Count; i++)
            {
                var (o, e, d) = transitions[i];
                if (e < 0)
                {
                    if (o == d)
                        continue; // tau self-loops do not affect tau* closure
                    unobsAdj[o] ??= new List<int>();
                    unobsAdj[o].Add(d);
                }
                else
                {
                    obsAdj[o] ??= new List<(int ObsEventIdx, int Dest)>();
                    obsAdj[o].Add((e, d));
                }
            }

            var saturated = BuildSaturatedLtsCore(
                stateCount,
                visibleEventCount,
                isMarked,
                unobsAdj,
                obsAdj,
                transitions.Count);

            return RunPaigeTarjan(
                saturated.StateCount,
                saturated.EventCount,
                isMarked,
                saturated.RevOffsets,
                saturated.RevOrigins,
                saturated.RevEvents,
                splitByMarking: false);
        }

        private static SaturatedLtsCsr BuildSaturatedLtsCore(
            int stateCount,
            int obsCount,
            bool[] isMarked,
            List<int>[] unobsAdj,
            List<(int ObsEventIdx, int Dest)>[] obsAdj,
            int transitionHint)
        {
            // Compute tau*(x) for every state x using iterative BFS with a reusable visited array.
            var tauClosure = new int[stateCount][];
            var visited = new bool[stateCount];
            var queue = new Queue<int>();
            var reached = new List<int>();

            for (var x = 0; x < stateCount; x++)
            {
                if (unobsAdj[x] == null)
                {
                    tauClosure[x] = new[] { x };
                    continue;
                }

                reached.Clear();
                visited[x] = true;
                queue.Enqueue(x);

                while (queue.Count > 0)
                {
                    var curr = queue.Dequeue();
                    reached.Add(curr);

                    var nexts = unobsAdj[curr];
                    if (nexts == null)
                        continue;

                    for (var k = 0; k < nexts.Count; k++)
                    {
                        var nxt = nexts[k];
                        if (!visited[nxt])
                        {
                            visited[nxt] = true;
                            queue.Enqueue(nxt);
                        }
                    }
                }

                for (var k = 0; k < reached.Count; k++)
                    visited[reached[k]] = false;

                tauClosure[x] = reached.ToArray();
            }

            // Build the saturated transition list:
            //   0 .. obsCount - 1 : observable events
            //   obsCount          : eps (reflexive-transitive tau*)
            //   obsCount + 1      : omega (marking self-loop saturated with tau* before and after)
            var epsLabel = obsCount;
            var omegaLabel = obsCount + 1;
            var satEventCount = obsCount + 2;

            var satTransitions = new List<(int Origin, int EventIdx, int Dest)>(
                Math.Max(stateCount, transitionHint));

            var seenDest = new int[stateCount];
            var currentStamp = 0;

            void NextStamp()
            {
                if (currentStamp == int.MaxValue)
                {
                    Array.Clear(seenDest, 0, stateCount);
                    currentStamp = 1;
                }
                else
                {
                    currentStamp++;
                }
            }

            var targetsByEvent = new List<int>[obsCount];
            var activeEvents = new List<int>();

            for (var x = 0; x < stateCount; x++)
            {
                var xClosure = tauClosure[x];

                // 1) Weak silent moves: x ==eps==> y for every y in tau*(x) (reflexive).
                for (var i = 0; i < xClosure.Length; i++)
                    satTransitions.Add((x, epsLabel, xClosure[i]));

                // 2) Weak marking moves: x ==omega==> y iff exists marked m in tau*(x) with y in tau*(m).
                NextStamp();
                for (var i = 0; i < xClosure.Length; i++)
                {
                    var m = xClosure[i];
                    if (!isMarked[m])
                        continue;

                    // By transitivity of tau*, if m was already emitted from an earlier marked state,
                    // then tau*(m) was already fully emitted.
                    if (seenDest[m] == currentStamp)
                        continue;

                    var mClosure = tauClosure[m];
                    for (var j = 0; j < mClosure.Length; j++)
                    {
                        var y = mClosure[j];
                        if (seenDest[y] != currentStamp)
                        {
                            seenDest[y] = currentStamp;
                            satTransitions.Add((x, omegaLabel, y));
                        }
                    }
                }

                // 3) Weak observable moves: x ==e==> y iff x -tau*-> x1 -e-> x2 -tau*-> y.
                if (obsCount == 0)
                    continue;

                activeEvents.Clear();
                for (var i = 0; i < xClosure.Length; i++)
                {
                    var obs = obsAdj[xClosure[i]];
                    if (obs == null)
                        continue;

                    for (var k = 0; k < obs.Count; k++)
                    {
                        var (evIdx, x2) = obs[k];
                        var list = targetsByEvent[evIdx];
                        if (list == null)
                        {
                            list = new List<int>();
                            targetsByEvent[evIdx] = list;
                        }

                        if (list.Count == 0)
                            activeEvents.Add(evIdx);

                        list.Add(x2);
                    }
                }

                for (var a = 0; a < activeEvents.Count; a++)
                {
                    var evIdx = activeEvents[a];
                    var targets = targetsByEvent[evIdx];

                    NextStamp();
                    for (var t = 0; t < targets.Count; t++)
                    {
                        var x2 = targets[t];
                        if (seenDest[x2] == currentStamp)
                            continue;

                        var x2Closure = tauClosure[x2];
                        for (var j = 0; j < x2Closure.Length; j++)
                        {
                            var y = x2Closure[j];
                            if (seenDest[y] != currentStamp)
                            {
                                seenDest[y] = currentStamp;
                                satTransitions.Add((x, evIdx, y));
                            }
                        }
                    }

                    targets.Clear();
                }
            }

            var (revOffsets, revOrigins, revEvents) = BuildReverseCsr(stateCount, satTransitions);
            return new SaturatedLtsCsr(stateCount, satEventCount, revOffsets, revOrigins, revEvents);
        }

        #endregion

        #region Paige-Tarjan Partition Refinement

        /// <summary>
        /// Computes the relational coarsest partition of an LTS using Paige &amp; Tarjan's
        /// <c>O((n + m) log n)</c> algorithm generalized to labelled transitions (Paige &amp; Tarjan,
        /// 1987; Fernandez, 1990).
        /// </summary>
        /// <remarks>
        /// Maintains the refined partition <c>P</c> and a coarser compound partition <c>X</c> such that
        /// <c>P</c> is stable with respect to <c>X</c> for every event label. Each transition carries
        /// an index into a counter array holding <c>count(u, e, S) = |{ v in S : u --e--&gt; v }|</c>
        /// for its destination's current compound block <c>S</c>. Repeatedly selecting a block
        /// <c>B &lt;= S</c> with <c>|B| &lt;= |S| / 2</c> (the smaller of the first two blocks of
        /// <c>S</c>) and scanning only the incoming transitions to <c>B</c> splits every affected block
        /// of <c>P</c> simultaneously with respect to <c>pre_e(B)</c> and <c>pre_e(S \ B)</c> without
        /// scanning <c>S \ B</c>.
        /// </remarks>
        private static (int[] BlockOf, int BlockCount) RunPaigeTarjan(
            int stateCount,
            int eventCount,
            bool[] isMarked,
            int[] revOffsets,
            int[] revOrigins,
            int[] revEvents,
            bool splitByMarking)
        {
            if (stateCount == 0)
                return (Array.Empty<int>(), 0);

            if (stateCount == 1)
                return (new[] { 0 }, 1);

            var m = revOrigins.Length;

            // Refinable partition P: states of block b occupy elements[blockStart[b]..blockEnd[b]).
            var elements = new int[stateCount];
            var location = new int[stateCount];
            var blockOf = new int[stateCount];
            var blockStart = new int[stateCount];
            var blockEnd = new int[stateCount];

            // Compound partition X: doubly-linked list of blocks of P inside each compound block.
            var compOfBlock = new int[stateCount];
            var compHead = new int[stateCount];
            var compBlockCount = new int[stateCount];
            var blockPrev = new int[stateCount];
            var blockNext = new int[stateCount];
            var compInQueue = new bool[stateCount];
            var compoundQueue = new Queue<int>();

            int blockCount;
            var compCount = 1;

            if (!splitByMarking)
            {
                for (var s = 0; s < stateCount; s++)
                {
                    elements[s] = s;
                    location[s] = s;
                    blockOf[s] = 0;
                }

                blockStart[0] = 0;
                blockEnd[0] = stateCount;
                blockCount = 1;

                compOfBlock[0] = 0;
                compHead[0] = 0;
                compBlockCount[0] = 1;
                blockPrev[0] = -1;
                blockNext[0] = -1;
            }
            else
            {
                var unmarkedCount = 0;
                for (var s = 0; s < stateCount; s++)
                {
                    if (!isMarked[s])
                        unmarkedCount++;
                }

                if (unmarkedCount == 0 || unmarkedCount == stateCount)
                {
                    for (var s = 0; s < stateCount; s++)
                    {
                        elements[s] = s;
                        location[s] = s;
                        blockOf[s] = 0;
                    }

                    blockStart[0] = 0;
                    blockEnd[0] = stateCount;
                    blockCount = 1;

                    compOfBlock[0] = 0;
                    compHead[0] = 0;
                    compBlockCount[0] = 1;
                    blockPrev[0] = -1;
                    blockNext[0] = -1;
                }
                else
                {
                    var uPos = 0;
                    var mPos = unmarkedCount;
                    for (var s = 0; s < stateCount; s++)
                    {
                        if (!isMarked[s])
                        {
                            elements[uPos] = s;
                            location[s] = uPos;
                            blockOf[s] = 0;
                            uPos++;
                        }
                        else
                        {
                            elements[mPos] = s;
                            location[s] = mPos;
                            blockOf[s] = 1;
                            mPos++;
                        }
                    }

                    blockStart[0] = 0;
                    blockEnd[0] = unmarkedCount;
                    blockStart[1] = unmarkedCount;
                    blockEnd[1] = stateCount;
                    blockCount = 2;

                    compOfBlock[0] = 0;
                    compOfBlock[1] = 0;
                    compHead[0] = 0;
                    compBlockCount[0] = 2;
                    blockPrev[0] = -1;
                    blockNext[0] = 1;
                    blockPrev[1] = 0;
                    blockNext[1] = -1;
                    compInQueue[0] = true;
                    compoundQueue.Enqueue(0);
                }
            }

            if (m == 0 || eventCount == 0)
                return (blockOf, blockCount);

            // Scratch structures for partition splitting.
            var splitCount = new int[stateCount];
            var splitEnd = new int[stateCount];
            var touchedBlocks = new List<int>();

            void SplitPartitionBySubset(List<int> subset)
            {
                touchedBlocks.Clear();
                for (var i = 0; i < subset.Count; i++)
                {
                    var u = subset[i];
                    var b = blockOf[u];
                    if (splitCount[b] == 0)
                    {
                        touchedBlocks.Add(b);
                        splitEnd[b] = blockStart[b];
                    }

                    var loc = location[u];
                    var target = splitEnd[b];
                    if (loc >= target)
                    {
                        var other = elements[target];
                        elements[target] = u;
                        elements[loc] = other;
                        location[u] = target;
                        location[other] = loc;
                        splitEnd[b] = target + 1;
                        splitCount[b]++;
                    }
                }

                for (var i = 0; i < touchedBlocks.Count; i++)
                {
                    var b = touchedBlocks[i];
                    var countIn = splitCount[b];
                    splitCount[b] = 0;

                    var start = blockStart[b];
                    var end = blockEnd[b];
                    var total = end - start;
                    if (countIn == total)
                        continue;

                    var newBlock = blockCount++;
                    var countOut = total - countIn;
                    var mid = start + countIn;

                    // Assign the smaller half to newBlock so total blockOf updates stay O(n log n).
                    if (countIn <= countOut)
                    {
                        blockStart[newBlock] = start;
                        blockEnd[newBlock] = mid;
                        blockStart[b] = mid;
                    }
                    else
                    {
                        blockStart[newBlock] = mid;
                        blockEnd[newBlock] = end;
                        blockEnd[b] = mid;
                    }

                    for (var k = blockStart[newBlock]; k < blockEnd[newBlock]; k++)
                        blockOf[elements[k]] = newBlock;

                    // Insert newBlock into the same compound block as b.
                    var comp = compOfBlock[b];
                    compOfBlock[newBlock] = comp;
                    var oldHead = compHead[comp];
                    blockPrev[newBlock] = -1;
                    blockNext[newBlock] = oldHead;
                    if (oldHead != -1)
                        blockPrev[oldHead] = newBlock;
                    compHead[comp] = newBlock;
                    compBlockCount[comp]++;

                    if (compBlockCount[comp] >= 2 && !compInQueue[comp])
                    {
                        compInQueue[comp] = true;
                        compoundQueue.Enqueue(comp);
                    }
                }
            }

            // Per-(origin, event, compound block) transition counters, pointed to directly by each edge.
            var edgeCount = new int[m];
            var countVal = new int[Math.Max(16, m + 1)];
            var countValLen = 0;
            var freeCounters = new Stack<int>();

            int AllocateCounter()
            {
                if (freeCounters.Count > 0)
                    return freeCounters.Pop();

                if (countValLen == countVal.Length)
                    Array.Resize(ref countVal, countVal.Length * 2);

                return countValLen++;
            }

            var newCidForState = new int[stateCount];
            for (var s = 0; s < stateCount; s++)
                newCidForState[s] = -1;
            var oldCidForState = new int[stateCount];

            var transByEvent = new List<int>[eventCount];
            var touchedEvents = new List<int>();
            var touchedPreds = new List<int>();
            var onlyBPreds = new List<int>();

            // Step 0: Initialize counters for X = { Q } and split P by pre_e(Q) for every active event e,
            // establishing the invariant that P is stable with respect to X.
            for (var r = 0; r < m; r++)
            {
                var e = revEvents[r];
                var list = transByEvent[e];
                if (list == null)
                {
                    list = new List<int>();
                    transByEvent[e] = list;
                }

                if (list.Count == 0)
                    touchedEvents.Add(e);

                list.Add(r);
            }

            for (var ti = 0; ti < touchedEvents.Count; ti++)
            {
                var e = touchedEvents[ti];
                var allForEvent = transByEvent[e];
                touchedPreds.Clear();

                for (var ii = 0; ii < allForEvent.Count; ii++)
                {
                    var r = allForEvent[ii];
                    var u = revOrigins[r];
                    var cid = newCidForState[u];
                    if (cid == -1)
                    {
                        cid = AllocateCounter();
                        countVal[cid] = 0;
                        newCidForState[u] = cid;
                        touchedPreds.Add(u);
                    }

                    countVal[cid]++;
                    edgeCount[r] = cid;
                }

                allForEvent.Clear();

                for (var pi = 0; pi < touchedPreds.Count; pi++)
                    newCidForState[touchedPreds[pi]] = -1;

                SplitPartitionBySubset(touchedPreds);
                if (blockCount == stateCount)
                    return (blockOf, blockCount);
            }

            // Main Paige-Tarjan refinement loop.
            while (compoundQueue.Count > 0 && blockCount < stateCount)
            {
                var compS = compoundQueue.Dequeue();
                compInQueue[compS] = false;

                if (compBlockCount[compS] < 2)
                    continue;

                // Pick the smaller of the first two blocks of compS (guaranteed |B| <= |S| / 2).
                var b1 = compHead[compS];
                var b2 = blockNext[b1];
                var size1 = blockEnd[b1] - blockStart[b1];
                var size2 = blockEnd[b2] - blockStart[b2];
                var blockB = size1 <= size2 ? b1 : b2;

                // Remove blockB from compS.
                var prev = blockPrev[blockB];
                var next = blockNext[blockB];
                if (prev != -1)
                    blockNext[prev] = next;
                else
                    compHead[compS] = next;
                if (next != -1)
                    blockPrev[next] = prev;
                compBlockCount[compS]--;

                if (compBlockCount[compS] >= 2 && !compInQueue[compS])
                {
                    compInQueue[compS] = true;
                    compoundQueue.Enqueue(compS);
                }

                // Place blockB into a new compound block compB.
                var compB = compCount++;
                compOfBlock[blockB] = compB;
                compHead[compB] = blockB;
                blockPrev[blockB] = -1;
                blockNext[blockB] = -1;
                compBlockCount[compB] = 1;
                compInQueue[compB] = false;

                // Snapshot incoming transitions into blockB grouped by event before splitting P
                // (blockB itself may split during earlier events, while compB stays the full original B).
                touchedEvents.Clear();
                var bStart = blockStart[blockB];
                var bEnd = blockEnd[blockB];
                for (var i = bStart; i < bEnd; i++)
                {
                    var dest = elements[i];
                    var rStart = revOffsets[dest];
                    var rEnd = revOffsets[dest + 1];
                    for (var r = rStart; r < rEnd; r++)
                    {
                        var e = revEvents[r];
                        var list = transByEvent[e];
                        if (list == null)
                        {
                            list = new List<int>();
                            transByEvent[e] = list;
                        }

                        if (list.Count == 0)
                            touchedEvents.Add(e);

                        list.Add(r);
                    }
                }

                // Refine P for each event with incoming transitions into B.
                for (var ti = 0; ti < touchedEvents.Count; ti++)
                {
                    var e = touchedEvents[ti];
                    var incoming = transByEvent[e];

                    touchedPreds.Clear();
                    onlyBPreds.Clear();

                    for (var ii = 0; ii < incoming.Count; ii++)
                    {
                        var r = incoming[ii];
                        var u = revOrigins[r];
                        var oldCid = edgeCount[r];
                        var newCid = newCidForState[u];
                        if (newCid == -1)
                        {
                            newCid = AllocateCounter();
                            countVal[newCid] = 0;
                            newCidForState[u] = newCid;
                            oldCidForState[u] = oldCid;
                            touchedPreds.Add(u);
                        }

                        countVal[oldCid]--;
                        countVal[newCid]++;
                        edgeCount[r] = newCid;
                    }

                    incoming.Clear();

                    for (var pi = 0; pi < touchedPreds.Count; pi++)
                    {
                        var u = touchedPreds[pi];
                        var oldCid = oldCidForState[u];
                        if (countVal[oldCid] == 0)
                        {
                            onlyBPreds.Add(u);
                            freeCounters.Push(oldCid);
                        }
                        newCidForState[u] = -1;
                    }

                    // Three-way split of every touched block C <= pre_e(S):
                    //   1) C \ pre_e(B)                (only transitions into S \ B)
                    //   2) C cap pre_e(B) \ onlyBPreds (transitions into both B and S \ B)
                    //   3) C cap onlyBPreds            (only transitions into B)
                    SplitPartitionBySubset(touchedPreds);
                    if (blockCount == stateCount)
                        return (blockOf, blockCount);

                    if (onlyBPreds.Count > 0)
                    {
                        SplitPartitionBySubset(onlyBPreds);
                        if (blockCount == stateCount)
                            return (blockOf, blockCount);
                    }
                }
            }

            return (blockOf, blockCount);
        }

        #endregion

        #region Partition Materialization and Quotient Construction

        private static (int[] BlockOf, int BlockCount) ComputeStrongBlocks(RawAutomaton raw)
        {
            var n = raw.States.Length;
            if (n == 0)
                return (Array.Empty<int>(), 0);

            var (revOffsets, revOrigins, revEvents) = BuildReverseCsr(n, raw.Transitions);
            return RunPaigeTarjan(
                n,
                raw.Events.Length,
                raw.IsMarked,
                revOffsets,
                revOrigins,
                revEvents,
                splitByMarking: true);
        }

        private static (int[] BlockOf, int BlockCount) ComputeObservationEquivalenceBlocks(
            RawAutomaton raw,
            HashSet<AbstractEvent> unobservableEvents)
        {
            var n = raw.States.Length;
            if (n == 0)
                return (Array.Empty<int>(), 0);

            var saturated = BuildSaturatedLts(
                n,
                raw.IsMarked,
                raw.Events,
                raw.Transitions,
                unobservableEvents);

            return RunPaigeTarjan(
                saturated.StateCount,
                saturated.EventCount,
                raw.IsMarked,
                saturated.RevOffsets,
                saturated.RevOrigins,
                saturated.RevEvents,
                splitByMarking: false);
        }

        private static List<HashSet<AbstractState>> ComputeStrongPartition(RawAutomaton raw)
        {
            var (blockOf, blockCount) = ComputeStrongBlocks(raw);
            return MaterializePartition(raw.States, blockOf, blockCount);
        }

        private static List<HashSet<AbstractState>> ComputeObservationEquivalencePartition(
            RawAutomaton raw,
            HashSet<AbstractEvent> unobservableEvents)
        {
            var (blockOf, blockCount) = ComputeObservationEquivalenceBlocks(raw, unobservableEvents);
            return MaterializePartition(raw.States, blockOf, blockCount);
        }

        /// <summary>
        /// Converts raw block IDs into equivalence classes ordered deterministically by the
        /// smallest member index.
        /// </summary>
        private static List<HashSet<AbstractState>> MaterializePartition(
            AbstractState[] states,
            int[] blockOf,
            int blockCount)
        {
            var result = new List<HashSet<AbstractState>>(blockCount);
            if (states.Length == 0)
                return result;

            var canonicalBlock = new int[blockCount];
            for (var b = 0; b < blockCount; b++)
                canonicalBlock[b] = -1;

            for (var i = 0; i < states.Length; i++)
            {
                var rawBlock = blockOf[i];
                var cid = canonicalBlock[rawBlock];
                if (cid == -1)
                {
                    cid = result.Count;
                    canonicalBlock[rawBlock] = cid;
                    result.Add(new HashSet<AbstractState>());
                }

                result[cid].Add(states[i]);
            }

            return result;
        }

        /// <summary>
        /// Assigns canonical block IDs (ordered by smallest member index) and creates quotient
        /// <see cref="AbstractState"/> objects: singleton blocks reuse the original state object,
        /// while multi-member blocks become <c>new State("{" + string.Join("|", sortedNames) + "}", marking)</c>
        /// marked if and only if at least one member is marked.
        /// </summary>
        private static (AbstractState[] BlockStates, int[] CanonicalBlockOf) BuildBlockStates(
            AbstractState[] states,
            int[] blockOf,
            int blockCount)
        {
            var n = states.Length;
            var rawToCanonical = new int[blockCount];
            for (var b = 0; b < blockCount; b++)
                rawToCanonical[b] = -1;

            var membersByBlock = new List<int>[blockCount];
            var canonicalBlockOf = new int[n];
            var nextCanonical = 0;

            for (var i = 0; i < n; i++)
            {
                var rawBlock = blockOf[i];
                var cid = rawToCanonical[rawBlock];
                if (cid == -1)
                {
                    cid = nextCanonical++;
                    rawToCanonical[rawBlock] = cid;
                    membersByBlock[cid] = new List<int>();
                }

                canonicalBlockOf[i] = cid;
                membersByBlock[cid].Add(i);
            }

            var blockStates = new AbstractState[blockCount];
            var usedStates = new HashSet<AbstractState>();

            // First pass: singleton blocks reuse their original AbstractState object.
            for (var cid = 0; cid < blockCount; cid++)
            {
                var members = membersByBlock[cid];
                if (members.Count == 1)
                {
                    var original = states[members[0]];
                    blockStates[cid] = original;
                    usedStates.Add(original);
                }
            }

            // Second pass: multi-member blocks get "{name1|name2|...}" sorted ordinally.
            var nameBuffer = new List<string>();
            var sb = new StringBuilder();
            for (var cid = 0; cid < blockCount; cid++)
            {
                var members = membersByBlock[cid];
                if (members.Count == 1)
                    continue;

                var anyMarked = false;
                nameBuffer.Clear();
                for (var k = 0; k < members.Count; k++)
                {
                    var st = states[members[k]];
                    if (st.IsMarked)
                        anyMarked = true;
                    nameBuffer.Add(st.ToString() ?? string.Empty);
                }

                nameBuffer.Sort(StringComparer.Ordinal);

                sb.Clear();
                sb.Append('{');
                for (var k = 0; k < nameBuffer.Count; k++)
                {
                    if (k > 0)
                        sb.Append('|');
                    sb.Append(nameBuffer[k]);
                }
                sb.Append('}');

                var baseName = sb.ToString();
                var marking = anyMarked ? Marking.Marked : Marking.Unmarked;
                AbstractState candidate = new State(baseName, marking);

                if (!usedStates.Add(candidate))
                {
                    var suffix = 1;
                    do
                    {
                        candidate = new State($"{baseName}#{suffix++}", marking);
                    } while (!usedStates.Add(candidate));
                }

                blockStates[cid] = candidate;
            }

            return (blockStates, canonicalBlockOf);
        }

        private static Transition[] BuildQuotientTransitions(
            List<(int Origin, int EventIdx, int Dest)> rawTransitions,
            AbstractEvent[] events,
            int[] canonicalBlockOf,
            AbstractState[] blockStates,
            bool dropUnobservableSelfLoops,
            bool[] isUnobservableEvent)
        {
            var seen = new HashSet<(int OriginBlock, int EventIdx, int DestBlock)>();
            var result = new List<Transition>(rawTransitions.Count);

            for (var i = 0; i < rawTransitions.Count; i++)
            {
                var (o, e, d) = rawTransitions[i];
                var ob = canonicalBlockOf[o];
                var db = canonicalBlockOf[d];

                if (dropUnobservableSelfLoops && ob == db && isUnobservableEvent[e])
                    continue;

                if (seen.Add((ob, e, db)))
                    result.Add(new Transition(blockStates[ob], events[e], blockStates[db]));
            }

            return result.ToArray();
        }

        private static NFA BuildObservationEquivalenceQuotient(
            RawAutomaton raw,
            HashSet<AbstractEvent> unobservableEvents,
            string automatonName)
        {
            var (blockOf, blockCount) = ComputeObservationEquivalenceBlocks(raw, unobservableEvents);
            var (blockStates, canonicalBlockOf) = BuildBlockStates(raw.States, blockOf, blockCount);

            var isUnobservable = new bool[raw.Events.Length];
            for (var i = 0; i < raw.Events.Length; i++)
                isUnobservable[i] = unobservableEvents.Contains(raw.Events[i]);

            var transitions = BuildQuotientTransitions(
                raw.Transitions,
                raw.Events,
                canonicalBlockOf,
                blockStates,
                dropUnobservableSelfLoops: true,
                isUnobservableEvent: isUnobservable);

            var initialBlockState = blockStates[canonicalBlockOf[raw.InitialIndex]];
            return new NFA(transitions, initialBlockState, $"OE({automatonName})");
        }

        #endregion
    }
}
