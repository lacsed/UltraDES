using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace UltraDES.Detectability
{
    using DFA = DeterministicFiniteAutomaton;
    using NFA = NondeterministicFiniteAutomaton;

    /// <summary>
    /// Provides verification algorithms for state detectability of discrete event systems
    /// (strong, weak, strong periodic, and weak periodic detectability) and polynomial-size
    /// detector construction for <see cref="DeterministicFiniteAutomaton"/> models.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Following Shu, Lin and Ying (2007) and Shu and Lin (2011), detectability characterizes whether an
    /// external observer monitoring only the observable events <c>Sigma_o = Sigma \ Sigma_uo</c> can
    /// determine the current state of a deterministic finite automaton <c>G</c> after a finite number of
    /// observations (either permanently or periodically, along all or some infinite observations).
    /// </para>
    /// <para>
    /// Overloads without an explicit <c>initialStates</c> parameter use the singleton initial-state set
    /// <c>X0 = { automaton.InitialState }</c>. Overloads accepting <c>initialStates</c> evaluate
    /// detectability with respect to that explicit set <c>X0</c>; Shu and Lin's original unknown-initial-state
    /// setting corresponds to passing <see cref="DeterministicFiniteAutomaton.States"/>.
    /// </para>
    /// <para>
    /// All four properties are evaluated over the <em>infinite observations</em> of <c>G</c> (runs
    /// containing infinitely many observable events), which correspond bijectively to the infinite paths
    /// of the observer graph. Under the standing assumptions of Shu, Lin and Ying (2007) (deadlock-freedom
    /// and absence of unobservable cycles), this coincides with their definition; without those assumptions,
    /// runs that deadlock or remain forever in an unobservable cycle yield only finite observations and
    /// are ignored. When <c>G</c> admits no infinite observation at all, strong and strong periodic
    /// detectability hold vacuously (<c>true</c>), whereas weak and weak periodic detectability are
    /// <c>false</c>.
    /// </para>
    /// <para>
    /// All methods in this class are stateless extension methods that do not mutate the input automaton
    /// or event sets, do not cache results, and are safe for concurrent read-only invocations provided
    /// the inputs are not mutated concurrently.
    /// </para>
    /// <para>
    /// References:
    /// <list type="bullet">
    ///   <item><description>S. Shu, F. Lin and H. Ying, "Detectability of Discrete Event Systems", IEEE Transactions on Automatic Control 52(12), 2356-2359, 2007. doi:10.1109/TAC.2007.910713</description></item>
    ///   <item><description>S. Shu and F. Lin, "Generalized detectability for discrete event systems", Systems &amp; Control Letters 60(5), 310-317, 2011. doi:10.1016/j.sysconle.2011.02.001</description></item>
    ///   <item><description>R. E. Tarjan, "Depth-First Search and Linear Graph Algorithms", SIAM Journal on Computing 1(2), 146-160, 1972. doi:10.1137/0201010</description></item>
    /// </list>
    /// </para>
    /// </remarks>
    public static class DetectabilityAlgorithms
    {
        #region Strong Detectability

        /// <summary>
        /// Checks whether <paramref name="automaton"/> is strongly detectable from its initial state
        /// (<c>X0 = { automaton.InitialState }</c>) with respect to <paramref name="unobservableEvents"/>.
        /// A system is strongly detectable if there exists <c>k &gt;= 0</c> such that for every infinite
        /// observation, every state estimate after more than <c>k</c> observed events is a singleton.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Delegates to
        /// <see cref="IsStronglyDetectable(DeterministicFiniteAutomaton, HashSet{AbstractEvent}, IEnumerable{AbstractState})"/>
        /// with the singleton initial-state set <c>X0 = { automaton.InitialState }</c>. For Shu and Lin's
        /// original unknown-initial-state setting, call that overload with
        /// <see cref="DeterministicFiniteAutomaton.States"/>.
        /// </para>
        /// <para>
        /// Quantifies over infinite observations of <c>G</c> (runs with infinitely many observable events).
        /// Under deadlock-freedom and absence of unobservable cycles this matches Shu, Lin and Ying (2007);
        /// without those assumptions, runs that deadlock or end in an unobservable cycle have finite
        /// observations and are ignored. If <c>G</c> has no infinite observation, strong detectability holds
        /// vacuously (<c>true</c>).
        /// </para>
        /// <para>
        /// Verified in polynomial time using the detector <c>G_det</c> of Shu and Lin (2011), combined with
        /// observable-liveness analysis and iterative Tarjan strongly connected component decomposition so
        /// the criterion remains exact without deadlock-freedom or no-unobservable-cycle assumptions.
        /// Does not mutate inputs and is thread-safe for concurrent read-only calls.
        /// </para>
        /// <para>
        /// Complexity: <c>O(|Q|^4 |Sigma_o| + |Q|(|Q| log |Q| + |delta|))</c> worst-case time and
        /// <c>O(|Q|^4 + |delta|)</c> worst-case space, where <c>|Q|</c>, <c>|delta|</c>, and <c>|Sigma_o|</c>
        /// are the counts of states, transitions, and observable events of <paramref name="automaton"/>.
        /// </para>
        /// <para>
        /// References: Shu, Lin and Ying (2007); Shu and Lin (2011); Tarjan (1972).
        /// </para>
        /// </remarks>
        /// <param name="automaton">The deterministic finite automaton <c>G</c>. Must not be <c>null</c> and must have an initial state.</param>
        /// <param name="unobservableEvents">The set of unobservable events <c>Sigma_uo</c>. Must not be <c>null</c>; events not in <paramref name="automaton"/> are ignored.</param>
        /// <returns><c>true</c> if <paramref name="automaton"/> is strongly detectable (including vacuously when no infinite observation exists); otherwise, <c>false</c>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="automaton"/> or <paramref name="unobservableEvents"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException"><paramref name="automaton"/> has no initial state or contains no states.</exception>
        public static bool IsStronglyDetectable(
            this DFA automaton,
            HashSet<AbstractEvent> unobservableEvents)
        {
            var defaultInitialStates = GetDefaultInitialStates(automaton, unobservableEvents);
            return IsStronglyDetectable(automaton, unobservableEvents, defaultInitialStates);
        }

        /// <summary>
        /// Checks whether <paramref name="automaton"/> is strongly detectable with respect to an explicit
        /// set <paramref name="initialStates"/> (<c>X0</c>) of possible initial states and
        /// <paramref name="unobservableEvents"/>. A system is strongly detectable if there exists
        /// <c>k &gt;= 0</c> such that for every infinite observation, every state estimate after more than
        /// <c>k</c> observed events is a singleton.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Evaluates strong detectability starting from the unobservable reach <c>UR(X0)</c>, where
        /// <c>X0</c> is the set of states given by <paramref name="initialStates"/> (duplicates are
        /// ignored). Shu and Lin's original unknown-initial-state setting corresponds to passing
        /// <see cref="DeterministicFiniteAutomaton.States"/>.
        /// </para>
        /// <para>
        /// Quantifies over infinite observations of <c>G</c> (runs with infinitely many observable events).
        /// Under deadlock-freedom and absence of unobservable cycles this matches Shu, Lin and Ying (2007);
        /// without those assumptions, runs that deadlock or end in an unobservable cycle have finite
        /// observations and are ignored. If <c>G</c> admits no infinite observation from <c>UR(X0)</c>,
        /// strong detectability holds vacuously (<c>true</c>).
        /// </para>
        /// <para>
        /// <b>Algorithm:</b> (1) Precomputes the unobservable reach <c>UR(x)</c> for every state <c>x</c>
        /// by breadth-first search over unobservable transitions and forms <c>UR(X0)</c>. (2) Computes the
        /// observably live states of <c>G</c> (states that can reach a cycle containing at least one
        /// observable transition) using iterative Tarjan strongly connected components on the full transition
        /// graph of <c>G</c> followed by reverse BFS; if no state in <c>UR(X0)</c> is observably live,
        /// returns <c>true</c> vacuously. (3) Constructs the reachable polynomial-size detector <c>G_det</c>
        /// (Shu and Lin, 2011) by BFS from <c>UR(X0)</c> with deduplicated unlabelled adjacency (at most
        /// <c>1 + |Q| + |Q|(|Q| - 1) / 2 = O(|Q|^2)</c> states). (4) Runs iterative Tarjan SCC on
        /// <c>G_det</c>, marks all detector states reachable from any cycle (an SCC of size at least 2 or a
        /// self-loop) via forward BFS, and returns <c>false</c> if and only if some such detector state
        /// <c>S</c> has <c>|S| &gt;= 2</c> and contains at least one observably live state of <c>G</c>.
        /// </para>
        /// <para>
        /// Does not mutate inputs, does not cache results, and is thread-safe for concurrent read-only calls.
        /// Complexity: <c>O(|Q|^4 |Sigma_o| + |Q|(|Q| log |Q| + |delta|))</c> worst-case time and
        /// <c>O(|Q|^4 + |delta|)</c> worst-case space, where <c>|Q|</c>, <c>|delta|</c>, and <c>|Sigma_o|</c>
        /// are the counts of states, transitions, and observable events of <paramref name="automaton"/>.
        /// </para>
        /// <para>
        /// References: Shu, Lin and Ying (2007); Shu and Lin (2011); Tarjan (1972).
        /// </para>
        /// </remarks>
        /// <param name="automaton">The deterministic finite automaton <c>G</c>. Must not be <c>null</c>.</param>
        /// <param name="unobservableEvents">The set of unobservable events <c>Sigma_uo</c>. Must not be <c>null</c>; events not in <paramref name="automaton"/> are ignored.</param>
        /// <param name="initialStates">A nonempty sequence of possible initial states <c>X0</c> belonging to <paramref name="automaton"/> (duplicates are ignored; order does not matter). Pass <see cref="DeterministicFiniteAutomaton.States"/> for an unknown initial state.</param>
        /// <returns><c>true</c> if <paramref name="automaton"/> is strongly detectable (including vacuously when no infinite observation exists); otherwise, <c>false</c>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="automaton"/>, <paramref name="unobservableEvents"/>, or <paramref name="initialStates"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException"><paramref name="initialStates"/> is empty, contains <c>null</c>, or contains a state not in <see cref="DeterministicFiniteAutomaton.States"/>.</exception>
        public static bool IsStronglyDetectable(
            this DFA automaton,
            HashSet<AbstractEvent> unobservableEvents,
            IEnumerable<AbstractState> initialStates)
        {
            var (model, initialIndices) = PrepareModel(automaton, unobservableEvents, initialStates);

            var observablyLive = ComputeObservablyLiveStates(model);
            var initialEstimate = ComputeUnobservableReach(model, initialIndices);

            // If no state in UR(X0) can reach an observable cycle, G admits no infinite observation at all,
            // so strong detectability holds vacuously.
            var hasLiveInitial = false;
            for (var i = 0; i < initialEstimate.Length; i++)
            {
                if (observablyLive[initialEstimate[i]])
                {
                    hasLiveInitial = true;
                    break;
                }
            }

            if (!hasLiveInitial)
                return true;

            var detector = BuildDetector(model, initialEstimate, buildAdjacency: true, recordTransitions: false);
            var detCount = detector.States.Count;
            var scc = ComputeTarjanScc(detCount, detector.Adjacency, includeNode: null);

            // Compute all detector states reachable from a cycle of the reachable detector.
            var reachableFromCycle = new bool[detCount];
            var queue = new Queue<int>();
            for (var v = 0; v < detCount; v++)
            {
                if (scc.IsOnCycle(v))
                {
                    reachableFromCycle[v] = true;
                    queue.Enqueue(v);
                }
            }

            while (queue.Count > 0)
            {
                var curr = queue.Dequeue();
                var nexts = detector.Adjacency[curr];
                if (nexts == null)
                    continue;

                for (var i = 0; i < nexts.Count; i++)
                {
                    var nxt = nexts[i];
                    if (!reachableFromCycle[nxt])
                    {
                        reachableFromCycle[nxt] = true;
                        queue.Enqueue(nxt);
                    }
                }
            }

            // G is NOT strongly detectable iff some detector state S reachable from a cycle has |S| >= 2
            // and contains at least one observably live state of G.
            for (var v = 0; v < detCount; v++)
            {
                if (!reachableFromCycle[v])
                    continue;

                var members = detector.States[v];
                if (members.Length < 2)
                    continue;

                for (var i = 0; i < members.Length; i++)
                {
                    if (observablyLive[members[i]])
                        return false;
                }
            }

            return true;
        }

        #endregion

        #region Weak Detectability

        /// <summary>
        /// Checks whether <paramref name="automaton"/> is weakly detectable from its initial state
        /// (<c>X0 = { automaton.InitialState }</c>) with respect to <paramref name="unobservableEvents"/>.
        /// A system is weakly detectable if there exists <c>k &gt;= 0</c> and at least one infinite
        /// observation whose state estimates after more than <c>k</c> observed events are all singletons.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Delegates to
        /// <see cref="IsWeaklyDetectable(DeterministicFiniteAutomaton, HashSet{AbstractEvent}, IEnumerable{AbstractState})"/>
        /// with the singleton initial-state set <c>X0 = { automaton.InitialState }</c>. For Shu and Lin's
        /// original unknown-initial-state setting, call that overload with
        /// <see cref="DeterministicFiniteAutomaton.States"/>.
        /// </para>
        /// <para>
        /// Quantifies over infinite observations of <c>G</c> (runs with infinitely many observable events).
        /// Under deadlock-freedom and absence of unobservable cycles this matches Shu, Lin and Ying (2007);
        /// without those assumptions, runs that deadlock or end in an unobservable cycle have finite
        /// observations and are ignored. If <c>G</c> has no infinite observation, weak detectability is
        /// <c>false</c>.
        /// </para>
        /// <para>
        /// Verified via subset construction of the reachable observer graph <c>O</c> and iterative Tarjan
        /// strongly connected component cycle detection on the subgraph of <c>O</c> induced by singleton
        /// estimates. Does not mutate inputs and is thread-safe for concurrent read-only calls.
        /// </para>
        /// <para>
        /// Complexity: Let <c>R &lt;= 2^|Q| - 1</c> be the number of reachable observer estimates.
        /// Worst-case time is <c>O(R |Q|^2 |Sigma_o| + |Q|(|Q| log |Q| + |delta|))</c> (exponential in
        /// <c>|Q|</c>, up to <c>O(2^|Q| |Q|^2 |Sigma_o|)</c>) and worst-case space is
        /// <c>O(R (|Q| + |Sigma_o|) + |Q|^2 + |delta|)</c> (up to <c>O(2^|Q| (|Q| + |Sigma_o|))</c>).
        /// </para>
        /// <para>
        /// References: Shu, Lin and Ying (2007); Shu and Lin (2011); Tarjan (1972).
        /// </para>
        /// </remarks>
        /// <param name="automaton">The deterministic finite automaton <c>G</c>. Must not be <c>null</c> and must have an initial state.</param>
        /// <param name="unobservableEvents">The set of unobservable events <c>Sigma_uo</c>. Must not be <c>null</c>; events not in <paramref name="automaton"/> are ignored.</param>
        /// <returns><c>true</c> if <paramref name="automaton"/> is weakly detectable; otherwise, <c>false</c> (including when no infinite observation exists).</returns>
        /// <exception cref="ArgumentNullException"><paramref name="automaton"/> or <paramref name="unobservableEvents"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException"><paramref name="automaton"/> has no initial state or contains no states.</exception>
        public static bool IsWeaklyDetectable(
            this DFA automaton,
            HashSet<AbstractEvent> unobservableEvents)
        {
            var defaultInitialStates = GetDefaultInitialStates(automaton, unobservableEvents);
            return IsWeaklyDetectable(automaton, unobservableEvents, defaultInitialStates);
        }

        /// <summary>
        /// Checks whether <paramref name="automaton"/> is weakly detectable with respect to an explicit
        /// set <paramref name="initialStates"/> (<c>X0</c>) of possible initial states and
        /// <paramref name="unobservableEvents"/>. A system is weakly detectable if there exists
        /// <c>k &gt;= 0</c> and at least one infinite observation whose state estimates after more than
        /// <c>k</c> observed events are all singletons.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Evaluates weak detectability starting from <c>UR(X0)</c>, where <c>X0</c> is the set of states
        /// given by <paramref name="initialStates"/> (duplicates are ignored). Shu and Lin's original
        /// unknown-initial-state setting corresponds to passing
        /// <see cref="DeterministicFiniteAutomaton.States"/>.
        /// </para>
        /// <para>
        /// Quantifies over infinite observations of <c>G</c> (runs with infinitely many observable events).
        /// Under deadlock-freedom and absence of unobservable cycles this matches Shu, Lin and Ying (2007);
        /// without those assumptions, runs that deadlock or end in an unobservable cycle have finite
        /// observations and are ignored. If <c>G</c> has no infinite observation, weak detectability is
        /// <c>false</c>.
        /// </para>
        /// <para>
        /// <b>Algorithm:</b> (1) Precomputes <c>UR(x)</c> for every state <c>x</c> by BFS over unobservable
        /// transitions. (2) Performs a breadth-first subset construction from <c>UR(X0)</c> over observable
        /// events to build the reachable observer graph <c>O</c> with deduplicated unlabelled adjacency and
        /// singleton flags. (3) Runs iterative Tarjan strongly connected components on the subgraph of
        /// <c>O</c> induced by singleton estimates and returns <c>true</c> if and only if some singleton
        /// estimate lies on a cycle (an SCC of size at least 2 or a self-loop).
        /// </para>
        /// <para>
        /// Does not mutate inputs, does not cache results, and is thread-safe for concurrent read-only calls.
        /// Complexity: Let <c>R &lt;= 2^|Q| - 1</c> be the number of reachable observer estimates.
        /// Worst-case time is <c>O(R |Q|^2 |Sigma_o| + |Q|(|Q| log |Q| + |delta|))</c> (exponential in
        /// <c>|Q|</c>, up to <c>O(2^|Q| |Q|^2 |Sigma_o|)</c>) and worst-case space is
        /// <c>O(R (|Q| + |Sigma_o|) + |Q|^2 + |delta|)</c> (up to <c>O(2^|Q| (|Q| + |Sigma_o|))</c>).
        /// </para>
        /// <para>
        /// References: Shu, Lin and Ying (2007); Shu and Lin (2011); Tarjan (1972).
        /// </para>
        /// </remarks>
        /// <param name="automaton">The deterministic finite automaton <c>G</c>. Must not be <c>null</c>.</param>
        /// <param name="unobservableEvents">The set of unobservable events <c>Sigma_uo</c>. Must not be <c>null</c>; events not in <paramref name="automaton"/> are ignored.</param>
        /// <param name="initialStates">A nonempty sequence of possible initial states <c>X0</c> belonging to <paramref name="automaton"/> (duplicates are ignored; order does not matter). Pass <see cref="DeterministicFiniteAutomaton.States"/> for an unknown initial state.</param>
        /// <returns><c>true</c> if <paramref name="automaton"/> is weakly detectable; otherwise, <c>false</c> (including when no infinite observation exists).</returns>
        /// <exception cref="ArgumentNullException"><paramref name="automaton"/>, <paramref name="unobservableEvents"/>, or <paramref name="initialStates"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException"><paramref name="initialStates"/> is empty, contains <c>null</c>, or contains a state not in <see cref="DeterministicFiniteAutomaton.States"/>.</exception>
        public static bool IsWeaklyDetectable(
            this DFA automaton,
            HashSet<AbstractEvent> unobservableEvents,
            IEnumerable<AbstractState> initialStates)
        {
            var (model, initialIndices) = PrepareModel(automaton, unobservableEvents, initialStates);
            var observer = BuildObserver(model, initialIndices);

            // Weakly detectable iff the subgraph of O induced by singleton estimates contains a cycle.
            var scc = ComputeTarjanScc(observer.NodeCount, observer.Adjacency, includeNode: observer.IsSingleton);
            for (var v = 0; v < observer.NodeCount; v++)
            {
                if (observer.IsSingleton[v] && scc.IsOnCycle(v))
                    return true;
            }

            return false;
        }

        #endregion

        #region Strong Periodic Detectability

        /// <summary>
        /// Checks whether <paramref name="automaton"/> is strongly periodically detectable from its initial
        /// state (<c>X0 = { automaton.InitialState }</c>) with respect to <paramref name="unobservableEvents"/>.
        /// A system is strongly periodically detectable if there exists <c>k &gt;= 1</c> such that for every
        /// infinite observation, a singleton state estimate occurs at least once in every window of <c>k</c>
        /// consecutive observed events.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Delegates to
        /// <see cref="IsStronglyPeriodicallyDetectable(DeterministicFiniteAutomaton, HashSet{AbstractEvent}, IEnumerable{AbstractState})"/>
        /// with the singleton initial-state set <c>X0 = { automaton.InitialState }</c>. For Shu and Lin's
        /// original unknown-initial-state setting, call that overload with
        /// <see cref="DeterministicFiniteAutomaton.States"/>.
        /// </para>
        /// <para>
        /// Quantifies over infinite observations of <c>G</c> (runs with infinitely many observable events).
        /// Under deadlock-freedom and absence of unobservable cycles this matches Shu, Lin and Ying (2007);
        /// without those assumptions, runs that deadlock or end in an unobservable cycle have finite
        /// observations and are ignored. If <c>G</c> has no infinite observation, strong periodic
        /// detectability holds vacuously (<c>true</c>).
        /// </para>
        /// <para>
        /// Verified via subset construction of the reachable observer graph <c>O</c> and iterative Tarjan
        /// strongly connected component cycle detection on the subgraph of <c>O</c> induced by non-singleton
        /// estimates. Does not mutate inputs and is thread-safe for concurrent read-only calls.
        /// </para>
        /// <para>
        /// Complexity: Let <c>R &lt;= 2^|Q| - 1</c> be the number of reachable observer estimates.
        /// Worst-case time is <c>O(R |Q|^2 |Sigma_o| + |Q|(|Q| log |Q| + |delta|))</c> (exponential in
        /// <c>|Q|</c>, up to <c>O(2^|Q| |Q|^2 |Sigma_o|)</c>) and worst-case space is
        /// <c>O(R (|Q| + |Sigma_o|) + |Q|^2 + |delta|)</c> (up to <c>O(2^|Q| (|Q| + |Sigma_o|))</c>).
        /// </para>
        /// <para>
        /// References: Shu, Lin and Ying (2007); Shu and Lin (2011); Tarjan (1972).
        /// </para>
        /// </remarks>
        /// <param name="automaton">The deterministic finite automaton <c>G</c>. Must not be <c>null</c> and must have an initial state.</param>
        /// <param name="unobservableEvents">The set of unobservable events <c>Sigma_uo</c>. Must not be <c>null</c>; events not in <paramref name="automaton"/> are ignored.</param>
        /// <returns><c>true</c> if <paramref name="automaton"/> is strongly periodically detectable (including vacuously when no infinite observation exists); otherwise, <c>false</c>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="automaton"/> or <paramref name="unobservableEvents"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException"><paramref name="automaton"/> has no initial state or contains no states.</exception>
        public static bool IsStronglyPeriodicallyDetectable(
            this DFA automaton,
            HashSet<AbstractEvent> unobservableEvents)
        {
            var defaultInitialStates = GetDefaultInitialStates(automaton, unobservableEvents);
            return IsStronglyPeriodicallyDetectable(automaton, unobservableEvents, defaultInitialStates);
        }

        /// <summary>
        /// Checks whether <paramref name="automaton"/> is strongly periodically detectable with respect to
        /// an explicit set <paramref name="initialStates"/> (<c>X0</c>) of possible initial states and
        /// <paramref name="unobservableEvents"/>. A system is strongly periodically detectable if there
        /// exists <c>k &gt;= 1</c> such that for every infinite observation, a singleton state estimate
        /// occurs at least once in every window of <c>k</c> consecutive observed events.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Evaluates strong periodic detectability starting from <c>UR(X0)</c>, where <c>X0</c> is the set
        /// of states given by <paramref name="initialStates"/> (duplicates are ignored). Shu and Lin's
        /// original unknown-initial-state setting corresponds to passing
        /// <see cref="DeterministicFiniteAutomaton.States"/>.
        /// </para>
        /// <para>
        /// Quantifies over infinite observations of <c>G</c> (runs with infinitely many observable events).
        /// Under deadlock-freedom and absence of unobservable cycles this matches Shu, Lin and Ying (2007);
        /// without those assumptions, runs that deadlock or end in an unobservable cycle have finite
        /// observations and are ignored. If <c>G</c> has no infinite observation, strong periodic
        /// detectability holds vacuously (<c>true</c>).
        /// </para>
        /// <para>
        /// <b>Algorithm:</b> (1) Precomputes <c>UR(x)</c> for every state <c>x</c> by BFS over unobservable
        /// transitions. (2) Performs a breadth-first subset construction from <c>UR(X0)</c> over observable
        /// events to build the reachable observer graph <c>O</c>. (3) Runs iterative Tarjan strongly
        /// connected components on the subgraph of <c>O</c> induced by non-singleton estimates
        /// (<c>|U| &gt;= 2</c>) and returns <c>false</c> if and only if some non-singleton estimate lies on
        /// a cycle (an SCC of size at least 2 or a self-loop); otherwise returns <c>true</c>.
        /// </para>
        /// <para>
        /// Does not mutate inputs, does not cache results, and is thread-safe for concurrent read-only calls.
        /// Complexity: Let <c>R &lt;= 2^|Q| - 1</c> be the number of reachable observer estimates.
        /// Worst-case time is <c>O(R |Q|^2 |Sigma_o| + |Q|(|Q| log |Q| + |delta|))</c> (exponential in
        /// <c>|Q|</c>, up to <c>O(2^|Q| |Q|^2 |Sigma_o|)</c>) and worst-case space is
        /// <c>O(R (|Q| + |Sigma_o|) + |Q|^2 + |delta|)</c> (up to <c>O(2^|Q| (|Q| + |Sigma_o|))</c>).
        /// </para>
        /// <para>
        /// References: Shu, Lin and Ying (2007); Shu and Lin (2011); Tarjan (1972).
        /// </para>
        /// </remarks>
        /// <param name="automaton">The deterministic finite automaton <c>G</c>. Must not be <c>null</c>.</param>
        /// <param name="unobservableEvents">The set of unobservable events <c>Sigma_uo</c>. Must not be <c>null</c>; events not in <paramref name="automaton"/> are ignored.</param>
        /// <param name="initialStates">A nonempty sequence of possible initial states <c>X0</c> belonging to <paramref name="automaton"/> (duplicates are ignored; order does not matter). Pass <see cref="DeterministicFiniteAutomaton.States"/> for an unknown initial state.</param>
        /// <returns><c>true</c> if <paramref name="automaton"/> is strongly periodically detectable (including vacuously when no infinite observation exists); otherwise, <c>false</c>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="automaton"/>, <paramref name="unobservableEvents"/>, or <paramref name="initialStates"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException"><paramref name="initialStates"/> is empty, contains <c>null</c>, or contains a state not in <see cref="DeterministicFiniteAutomaton.States"/>.</exception>
        public static bool IsStronglyPeriodicallyDetectable(
            this DFA automaton,
            HashSet<AbstractEvent> unobservableEvents,
            IEnumerable<AbstractState> initialStates)
        {
            var (model, initialIndices) = PrepareModel(automaton, unobservableEvents, initialStates);
            var observer = BuildObserver(model, initialIndices);

            var isNonSingleton = new bool[observer.NodeCount];
            for (var v = 0; v < observer.NodeCount; v++)
                isNonSingleton[v] = !observer.IsSingleton[v];

            // NOT strongly periodically detectable iff the subgraph of O induced by non-singleton estimates contains a cycle.
            var scc = ComputeTarjanScc(observer.NodeCount, observer.Adjacency, includeNode: isNonSingleton);
            for (var v = 0; v < observer.NodeCount; v++)
            {
                if (isNonSingleton[v] && scc.IsOnCycle(v))
                    return false;
            }

            return true;
        }

        #endregion

        #region Weak Periodic Detectability

        /// <summary>
        /// Checks whether <paramref name="automaton"/> is weakly periodically detectable from its initial
        /// state (<c>X0 = { automaton.InitialState }</c>) with respect to <paramref name="unobservableEvents"/>.
        /// A system is weakly periodically detectable if there exists <c>k &gt;= 1</c> and at least one
        /// infinite observation in which a singleton state estimate occurs at least once in every window of
        /// <c>k</c> consecutive observed events.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Delegates to
        /// <see cref="IsWeaklyPeriodicallyDetectable(DeterministicFiniteAutomaton, HashSet{AbstractEvent}, IEnumerable{AbstractState})"/>
        /// with the singleton initial-state set <c>X0 = { automaton.InitialState }</c>. For Shu and Lin's
        /// original unknown-initial-state setting, call that overload with
        /// <see cref="DeterministicFiniteAutomaton.States"/>.
        /// </para>
        /// <para>
        /// Quantifies over infinite observations of <c>G</c> (runs with infinitely many observable events).
        /// Under deadlock-freedom and absence of unobservable cycles this matches Shu, Lin and Ying (2007);
        /// without those assumptions, runs that deadlock or end in an unobservable cycle have finite
        /// observations and are ignored. If <c>G</c> has no infinite observation, weak periodic
        /// detectability is <c>false</c>.
        /// </para>
        /// <para>
        /// Verified via subset construction of the reachable observer graph <c>O</c> and iterative Tarjan
        /// strongly connected component cycle detection on <c>O</c>. Does not mutate inputs and is
        /// thread-safe for concurrent read-only calls.
        /// </para>
        /// <para>
        /// Complexity: Let <c>R &lt;= 2^|Q| - 1</c> be the number of reachable observer estimates.
        /// Worst-case time is <c>O(R |Q|^2 |Sigma_o| + |Q|(|Q| log |Q| + |delta|))</c> (exponential in
        /// <c>|Q|</c>, up to <c>O(2^|Q| |Q|^2 |Sigma_o|)</c>) and worst-case space is
        /// <c>O(R (|Q| + |Sigma_o|) + |Q|^2 + |delta|)</c> (up to <c>O(2^|Q| (|Q| + |Sigma_o|))</c>).
        /// </para>
        /// <para>
        /// References: Shu, Lin and Ying (2007); Shu and Lin (2011); Tarjan (1972).
        /// </para>
        /// </remarks>
        /// <param name="automaton">The deterministic finite automaton <c>G</c>. Must not be <c>null</c> and must have an initial state.</param>
        /// <param name="unobservableEvents">The set of unobservable events <c>Sigma_uo</c>. Must not be <c>null</c>; events not in <paramref name="automaton"/> are ignored.</param>
        /// <returns><c>true</c> if <paramref name="automaton"/> is weakly periodically detectable; otherwise, <c>false</c> (including when no infinite observation exists).</returns>
        /// <exception cref="ArgumentNullException"><paramref name="automaton"/> or <paramref name="unobservableEvents"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException"><paramref name="automaton"/> has no initial state or contains no states.</exception>
        public static bool IsWeaklyPeriodicallyDetectable(
            this DFA automaton,
            HashSet<AbstractEvent> unobservableEvents)
        {
            var defaultInitialStates = GetDefaultInitialStates(automaton, unobservableEvents);
            return IsWeaklyPeriodicallyDetectable(automaton, unobservableEvents, defaultInitialStates);
        }

        /// <summary>
        /// Checks whether <paramref name="automaton"/> is weakly periodically detectable with respect to
        /// an explicit set <paramref name="initialStates"/> (<c>X0</c>) of possible initial states and
        /// <paramref name="unobservableEvents"/>. A system is weakly periodically detectable if there exists
        /// <c>k &gt;= 1</c> and at least one infinite observation in which a singleton state estimate occurs
        /// at least once in every window of <c>k</c> consecutive observed events.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Evaluates weak periodic detectability starting from <c>UR(X0)</c>, where <c>X0</c> is the set of
        /// states given by <paramref name="initialStates"/> (duplicates are ignored). Shu and Lin's original
        /// unknown-initial-state setting corresponds to passing
        /// <see cref="DeterministicFiniteAutomaton.States"/>.
        /// </para>
        /// <para>
        /// Quantifies over infinite observations of <c>G</c> (runs with infinitely many observable events).
        /// Under deadlock-freedom and absence of unobservable cycles this matches Shu, Lin and Ying (2007);
        /// without those assumptions, runs that deadlock or end in an unobservable cycle have finite
        /// observations and are ignored. If <c>G</c> has no infinite observation, weak periodic
        /// detectability is <c>false</c>.
        /// </para>
        /// <para>
        /// <b>Algorithm:</b> (1) Precomputes <c>UR(x)</c> for every state <c>x</c> by BFS over unobservable
        /// transitions. (2) Performs a breadth-first subset construction from <c>UR(X0)</c> over observable
        /// events to build the reachable observer graph <c>O</c>. (3) Runs iterative Tarjan strongly
        /// connected components on the full observer graph <c>O</c> and returns <c>true</c> if and only if
        /// some singleton estimate lies on a cycle of <c>O</c> (an SCC of size at least 2 or a self-loop).
        /// </para>
        /// <para>
        /// Does not mutate inputs, does not cache results, and is thread-safe for concurrent read-only calls.
        /// Complexity: Let <c>R &lt;= 2^|Q| - 1</c> be the number of reachable observer estimates.
        /// Worst-case time is <c>O(R |Q|^2 |Sigma_o| + |Q|(|Q| log |Q| + |delta|))</c> (exponential in
        /// <c>|Q|</c>, up to <c>O(2^|Q| |Q|^2 |Sigma_o|)</c>) and worst-case space is
        /// <c>O(R (|Q| + |Sigma_o|) + |Q|^2 + |delta|)</c> (up to <c>O(2^|Q| (|Q| + |Sigma_o|))</c>).
        /// </para>
        /// <para>
        /// References: Shu, Lin and Ying (2007); Shu and Lin (2011); Tarjan (1972).
        /// </para>
        /// </remarks>
        /// <param name="automaton">The deterministic finite automaton <c>G</c>. Must not be <c>null</c>.</param>
        /// <param name="unobservableEvents">The set of unobservable events <c>Sigma_uo</c>. Must not be <c>null</c>; events not in <paramref name="automaton"/> are ignored.</param>
        /// <param name="initialStates">A nonempty sequence of possible initial states <c>X0</c> belonging to <paramref name="automaton"/> (duplicates are ignored; order does not matter). Pass <see cref="DeterministicFiniteAutomaton.States"/> for an unknown initial state.</param>
        /// <returns><c>true</c> if <paramref name="automaton"/> is weakly periodically detectable; otherwise, <c>false</c> (including when no infinite observation exists).</returns>
        /// <exception cref="ArgumentNullException"><paramref name="automaton"/>, <paramref name="unobservableEvents"/>, or <paramref name="initialStates"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException"><paramref name="initialStates"/> is empty, contains <c>null</c>, or contains a state not in <see cref="DeterministicFiniteAutomaton.States"/>.</exception>
        public static bool IsWeaklyPeriodicallyDetectable(
            this DFA automaton,
            HashSet<AbstractEvent> unobservableEvents,
            IEnumerable<AbstractState> initialStates)
        {
            var (model, initialIndices) = PrepareModel(automaton, unobservableEvents, initialStates);
            var observer = BuildObserver(model, initialIndices);

            // Weakly periodically detectable iff some singleton estimate of O lies on a cycle of O.
            var scc = ComputeTarjanScc(observer.NodeCount, observer.Adjacency, includeNode: null);
            for (var v = 0; v < observer.NodeCount; v++)
            {
                if (observer.IsSingleton[v] && scc.IsOnCycle(v))
                    return true;
            }

            return false;
        }

        #endregion

        #region Detector Construction

        /// <summary>
        /// Builds the polynomial-size detector <c>G_det</c> (Shu and Lin, 2011) for
        /// <paramref name="automaton"/> starting from <c>X0 = { automaton.InitialState }</c> with respect
        /// to <paramref name="unobservableEvents"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Delegates to
        /// <see cref="CreateDetector(DeterministicFiniteAutomaton, HashSet{AbstractEvent}, IEnumerable{AbstractState})"/>
        /// with the singleton initial-state set <c>X0 = { automaton.InitialState }</c>. For Shu and Lin's
        /// original unknown-initial-state setting, call that overload with
        /// <see cref="DeterministicFiniteAutomaton.States"/>.
        /// </para>
        /// <para>
        /// The detector <c>G_det</c> is a nondeterministic finite automaton over the observable events
        /// <c>Sigma_o = Sigma \ Sigma_uo</c>. Its initial state is the unobservable reach <c>UR(X0)</c>
        /// (of any cardinality). From a detector state <c>S</c> and observable event <c>sigma</c>, let
        /// <c>N = UR(delta(S, sigma))</c>: if <c>N</c> is empty there is no transition; if <c>|N| &lt;= 2</c>
        /// there is a single transition <c>S --sigma--&gt; N</c>; if <c>|N| &gt; 2</c> there is one transition
        /// <c>S --sigma--&gt; {x, y}</c> for every 2-element subset <c>{x, y} &lt;= N</c>.
        /// </para>
        /// <para>
        /// Every detector state is a newly created unmarked <see cref="State"/> named by sorting its member
        /// states ordinally by <see cref="object.ToString()"/> (breaking ties by
        /// <see cref="AbstractState.IsMarked"/>), joining their names with <c>"|"</c>, and wrapping the
        /// result in braces (for example, <c>"{q0|q1}"</c>), appending <c>"#1"</c>, <c>"#2"</c>, etc. if a
        /// formatted name collides. Transitions reuse the original <see cref="AbstractEvent"/> instances from
        /// <paramref name="automaton"/>. Because <see cref="NondeterministicFiniteAutomaton.States"/> is
        /// derived from <see cref="NondeterministicFiniteAutomaton.Transitions"/>, if the detector has no
        /// transitions the returned <see cref="NondeterministicFiniteAutomaton"/> has empty
        /// <see cref="NondeterministicFiniteAutomaton.Transitions"/> (and therefore empty
        /// <see cref="NondeterministicFiniteAutomaton.States"/>) while its
        /// <see cref="NondeterministicFiniteAutomaton.InitialState"/> is still set to <c>UR(X0)</c>.
        /// </para>
        /// <para>
        /// Does not mutate inputs and is thread-safe for concurrent read-only calls.
        /// Complexity: At most <c>1 + |Q| + |Q|(|Q| - 1) / 2 = O(|Q|^2)</c> detector states and
        /// <c>O(|Q|^4 |Sigma_o|)</c> transitions; <c>O(|Q|^4 |Sigma_o| + |Q|(|Q| log |Q| + |delta|))</c>
        /// worst-case time and <c>O(|Q|^4 |Sigma_o| + |Q|^2 + |delta|)</c> worst-case space.
        /// </para>
        /// <para>
        /// References: Shu, Lin and Ying (2007); Shu and Lin (2011).
        /// </para>
        /// </remarks>
        /// <param name="automaton">The deterministic finite automaton <c>G</c>. Must not be <c>null</c> and must have an initial state.</param>
        /// <param name="unobservableEvents">The set of unobservable events <c>Sigma_uo</c>. Must not be <c>null</c>; events not in <paramref name="automaton"/> are ignored.</param>
        /// <returns>A new <see cref="NondeterministicFiniteAutomaton"/> named <c>"Detector(&lt;Name&gt;)"</c> representing the reachable detector <c>G_det</c>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="automaton"/> or <paramref name="unobservableEvents"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException"><paramref name="automaton"/> has no initial state or contains no states.</exception>
        public static NFA CreateDetector(
            this DFA automaton,
            HashSet<AbstractEvent> unobservableEvents)
        {
            var defaultInitialStates = GetDefaultInitialStates(automaton, unobservableEvents);
            return CreateDetector(automaton, unobservableEvents, defaultInitialStates);
        }

        /// <summary>
        /// Builds the polynomial-size detector <c>G_det</c> (Shu and Lin, 2011) for
        /// <paramref name="automaton"/> with respect to an explicit set <paramref name="initialStates"/>
        /// (<c>X0</c>) of possible initial states and <paramref name="unobservableEvents"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The detector <c>G_det</c> is a nondeterministic finite automaton over the observable events
        /// <c>Sigma_o = Sigma \ Sigma_uo</c>. Its initial state is the unobservable reach <c>UR(X0)</c>
        /// (of any cardinality). From a detector state <c>S</c> and observable event <c>sigma</c>, let
        /// <c>N = UR(delta(S, sigma))</c>: if <c>N</c> is empty there is no transition; if <c>|N| &lt;= 2</c>
        /// there is a single transition <c>S --sigma--&gt; N</c>; if <c>|N| &gt; 2</c> there is one transition
        /// <c>S --sigma--&gt; {x, y}</c> for every 2-element subset <c>{x, y} &lt;= N</c>.
        /// </para>
        /// <para>
        /// Shu and Lin's original unknown-initial-state setting corresponds to passing
        /// <see cref="DeterministicFiniteAutomaton.States"/> as <paramref name="initialStates"/>.
        /// </para>
        /// <para>
        /// <b>Algorithm and representation:</b> Precomputes <c>UR(x)</c> for every state <c>x</c> via BFS
        /// over unobservable transitions, then explores reachable detector states by BFS from <c>UR(X0)</c>
        /// processing active observable events in deterministic ordinal order (breaking ties by
        /// <see cref="AbstractEvent.Controllability"/>). Every detector state is a newly created unmarked
        /// <see cref="State"/> named by sorting its member states ordinally by
        /// <see cref="object.ToString()"/> (breaking ties by <see cref="AbstractState.IsMarked"/>), joining
        /// their names with <c>"|"</c>, and wrapping the result in braces (for example, <c>"{q0|q1}"</c>),
        /// appending <c>"#1"</c>, <c>"#2"</c>, etc. if a formatted name collides. Transitions reuse the
        /// original <see cref="AbstractEvent"/> instances from <paramref name="automaton"/>.
        /// </para>
        /// <para>
        /// Because <see cref="NondeterministicFiniteAutomaton.States"/> is derived from
        /// <see cref="NondeterministicFiniteAutomaton.Transitions"/>, if the detector has no transitions the
        /// returned <see cref="NondeterministicFiniteAutomaton"/> has empty
        /// <see cref="NondeterministicFiniteAutomaton.Transitions"/> (and therefore empty
        /// <see cref="NondeterministicFiniteAutomaton.States"/>) while its
        /// <see cref="NondeterministicFiniteAutomaton.InitialState"/> is still set to <c>UR(X0)</c>.
        /// </para>
        /// <para>
        /// Does not mutate inputs and is thread-safe for concurrent read-only calls.
        /// Complexity: At most <c>1 + |Q| + |Q|(|Q| - 1) / 2 = O(|Q|^2)</c> detector states and
        /// <c>O(|Q|^4 |Sigma_o|)</c> transitions; <c>O(|Q|^4 |Sigma_o| + |Q|(|Q| log |Q| + |delta|))</c>
        /// worst-case time and <c>O(|Q|^4 |Sigma_o| + |Q|^2 + |delta|)</c> worst-case space.
        /// </para>
        /// <para>
        /// References: Shu, Lin and Ying (2007); Shu and Lin (2011).
        /// </para>
        /// </remarks>
        /// <param name="automaton">The deterministic finite automaton <c>G</c>. Must not be <c>null</c>.</param>
        /// <param name="unobservableEvents">The set of unobservable events <c>Sigma_uo</c>. Must not be <c>null</c>; events not in <paramref name="automaton"/> are ignored.</param>
        /// <param name="initialStates">A nonempty sequence of possible initial states <c>X0</c> belonging to <paramref name="automaton"/> (duplicates are ignored; order does not matter). Pass <see cref="DeterministicFiniteAutomaton.States"/> for an unknown initial state.</param>
        /// <returns>A new <see cref="NondeterministicFiniteAutomaton"/> named <c>"Detector(&lt;Name&gt;)"</c> representing the reachable detector <c>G_det</c>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="automaton"/>, <paramref name="unobservableEvents"/>, or <paramref name="initialStates"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException"><paramref name="initialStates"/> is empty, contains <c>null</c>, or contains a state not in <see cref="DeterministicFiniteAutomaton.States"/>.</exception>
        public static NFA CreateDetector(
            this DFA automaton,
            HashSet<AbstractEvent> unobservableEvents,
            IEnumerable<AbstractState> initialStates)
        {
            var (model, initialIndices) = PrepareModel(automaton, unobservableEvents, initialStates);
            var initialEstimate = ComputeUnobservableReach(model, initialIndices);
            var detector = BuildDetector(model, initialEstimate, buildAdjacency: false, recordTransitions: true);

            var detCount = detector.States.Count;
            var nfaStates = new State[detCount];
            var usedNames = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < detCount; i++)
            {
                var baseName = FormatDetectorStateName(model.States, detector.States[i]);
                var name = baseName;
                if (!usedNames.Add(name))
                {
                    var suffix = 1;
                    do
                    {
                        name = $"{baseName}#{suffix++}";
                    } while (!usedNames.Add(name));
                }

                nfaStates[i] = new State(name, Marking.Unmarked);
            }

            var rawTransitions = detector.Transitions;
            var transitions = new Transition[rawTransitions.Count];
            for (var i = 0; i < rawTransitions.Count; i++)
            {
                var (originId, evIdx, destId) = rawTransitions[i];
                transitions[i] = new Transition(nfaStates[originId], model.ObservableEvents[evIdx], nfaStates[destId]);
            }

            return new NFA(transitions, nfaStates[0], $"Detector({automaton.Name})");
        }

        #endregion

        #region Internal Model and Graph Structures

        private sealed class AutomatonModel
        {
            public AbstractState[] States { get; }
            public Dictionary<AbstractState, int> StateToIndex { get; }
            public AbstractEvent[] ObservableEvents { get; }
            public List<(int EventIdx, int Dest)>[] ObsAdj { get; }
            public List<int>[] UnobsAdj { get; }
            public int[][] UnobservableReach { get; }

            public AutomatonModel(
                AbstractState[] states,
                Dictionary<AbstractState, int> stateToIndex,
                AbstractEvent[] observableEvents,
                List<(int EventIdx, int Dest)>[] obsAdj,
                List<int>[] unobsAdj,
                int[][] unobservableReach)
            {
                States = states;
                StateToIndex = stateToIndex;
                ObservableEvents = observableEvents;
                ObsAdj = obsAdj;
                UnobsAdj = unobsAdj;
                UnobservableReach = unobservableReach;
            }
        }

        private sealed class IntArrayKey : IEquatable<IntArrayKey>
        {
            public int[] Items { get; }
            private readonly int _hashCode;

            public IntArrayKey(int[] items)
            {
                Items = items;
                unchecked
                {
                    var hash = 17;
                    for (var i = 0; i < items.Length; i++)
                        hash = hash * 31 + items[i];
                    _hashCode = hash;
                }
            }

            public bool Equals(IntArrayKey other)
            {
                if (ReferenceEquals(this, other)) return true;
                if (other is null || _hashCode != other._hashCode || Items.Length != other.Items.Length)
                    return false;

                for (var i = 0; i < Items.Length; i++)
                {
                    if (Items[i] != other.Items[i])
                        return false;
                }

                return true;
            }

            public override bool Equals(object obj) => Equals(obj as IntArrayKey);
            public override int GetHashCode() => _hashCode;
        }

        private sealed class ObserverGraph
        {
            public int NodeCount { get; }
            public bool[] IsSingleton { get; }
            public List<int>[] Adjacency { get; }

            public ObserverGraph(int nodeCount, bool[] isSingleton, List<int>[] adjacency)
            {
                NodeCount = nodeCount;
                IsSingleton = isSingleton;
                Adjacency = adjacency;
            }
        }

        private sealed class DetectorGraph
        {
            public List<int[]> States { get; }
            public List<int>[] Adjacency { get; }
            public List<(int Origin, int EventIdx, int Dest)> Transitions { get; }

            public DetectorGraph(
                List<int[]> states,
                List<int>[] adjacency,
                List<(int Origin, int EventIdx, int Dest)> transitions)
            {
                States = states;
                Adjacency = adjacency;
                Transitions = transitions;
            }
        }

        private sealed class TarjanSccResult
        {
            public int[] SccId { get; }
            public int[] SccSize { get; }
            public bool[] HasSelfLoop { get; }

            public TarjanSccResult(int[] sccId, int[] sccSize, bool[] hasSelfLoop)
            {
                SccId = sccId;
                SccSize = sccSize;
                HasSelfLoop = hasSelfLoop;
            }

            public bool IsOnCycle(int v)
            {
                var id = SccId[v];
                return id >= 0 && (SccSize[id] >= 2 || HasSelfLoop[v]);
            }
        }

        #endregion

        #region Validation and Model Construction

        private static AbstractState[] GetDefaultInitialStates(
            DFA automaton,
            HashSet<AbstractEvent> unobservableEvents)
        {
            if (automaton == null)
                throw new ArgumentNullException(nameof(automaton));

            if (unobservableEvents == null)
                throw new ArgumentNullException(nameof(unobservableEvents));

            var initialState = automaton.InitialState;
            if (initialState == null || !automaton.States.Any())
                throw new ArgumentException("The automaton has no initial state.", nameof(automaton));

            return new[] { initialState };
        }

        private static (AutomatonModel Model, int[] InitialIndices) PrepareModel(
            DFA automaton,
            HashSet<AbstractEvent> unobservableEvents,
            IEnumerable<AbstractState> initialStates)
        {
            if (automaton == null)
                throw new ArgumentNullException(nameof(automaton));

            if (unobservableEvents == null)
                throw new ArgumentNullException(nameof(unobservableEvents));

            if (initialStates == null)
                throw new ArgumentNullException(nameof(initialStates), "The set of initial states cannot be null.");

            var model = BuildAutomatonModel(automaton, unobservableEvents);
            var initialIndices = ResolveInitialStateIndices(model, initialStates);
            return (model, initialIndices);
        }

        private static AutomatonModel BuildAutomatonModel(
            DFA automaton,
            HashSet<AbstractEvent> unobservableEvents)
        {
            var states = automaton.States
                .Distinct()
                .OrderBy(s => s.ToString() ?? string.Empty, StringComparer.Ordinal)
                .ThenBy(s => s.IsMarked)
                .ToArray();

            var stateToIndex = new Dictionary<AbstractState, int>(states.Length);
            for (var i = 0; i < states.Length; i++)
                stateToIndex[states[i]] = i;

            var observableEvents = automaton.Events
                .Where(e => !unobservableEvents.Contains(e))
                .Distinct()
                .OrderBy(e => e.ToString() ?? string.Empty, StringComparer.Ordinal)
                .ThenBy(e => e.Controllability)
                .ToArray();

            var obsEventToIndex = new Dictionary<AbstractEvent, int>(observableEvents.Length);
            for (var i = 0; i < observableEvents.Length; i++)
                obsEventToIndex[observableEvents[i]] = i;

            var obsAdj = new List<(int EventIdx, int Dest)>[states.Length];
            var unobsAdj = new List<int>[states.Length];

            foreach (var t in automaton.Transitions)
            {
                if (!stateToIndex.TryGetValue(t.Origin, out var originIdx) ||
                    !stateToIndex.TryGetValue(t.Destination, out var destIdx))
                    continue;

                if (unobservableEvents.Contains(t.Trigger))
                {
                    unobsAdj[originIdx] ??= new List<int>();
                    unobsAdj[originIdx].Add(destIdx);
                }
                else if (obsEventToIndex.TryGetValue(t.Trigger, out var evIdx))
                {
                    obsAdj[originIdx] ??= new List<(int EventIdx, int Dest)>();
                    obsAdj[originIdx].Add((evIdx, destIdx));
                }
            }

            // Precompute UR(x) = reflexive-transitive closure of {x} under unobservable transitions.
            var ur = new int[states.Length][];
            var visited = new bool[states.Length];
            var queue = new Queue<int>();
            var reached = new List<int>();

            for (var i = 0; i < states.Length; i++)
            {
                reached.Clear();
                visited[i] = true;
                queue.Enqueue(i);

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

                reached.Sort();
                ur[i] = reached.ToArray();
            }

            return new AutomatonModel(states, stateToIndex, observableEvents, obsAdj, unobsAdj, ur);
        }

        private static int[] ResolveInitialStateIndices(
            AutomatonModel model,
            IEnumerable<AbstractState> initialStates)
        {
            var indicesSet = new HashSet<int>();
            foreach (var state in initialStates)
            {
                if (state == null)
                    throw new ArgumentException("The set of initial states cannot contain a null state.", nameof(initialStates));

                if (!model.StateToIndex.TryGetValue(state, out var idx))
                    throw new ArgumentException($"Initial state '{state}' does not belong to the automaton.", nameof(initialStates));

                indicesSet.Add(idx);
            }

            if (indicesSet.Count == 0)
                throw new ArgumentException("The set of initial states cannot be empty.", nameof(initialStates));

            var indices = indicesSet.ToArray();
            Array.Sort(indices);
            return indices;
        }

        private static int[] ComputeUnobservableReach(AutomatonModel model, int[] seedIndices)
        {
            var inReach = new bool[model.States.Length];
            var reached = new List<int>();

            for (var i = 0; i < seedIndices.Length; i++)
            {
                var seed = seedIndices[i];
                if (inReach[seed])
                    continue;

                var ur = model.UnobservableReach[seed];
                for (var r = 0; r < ur.Length; r++)
                {
                    var y = ur[r];
                    if (!inReach[y])
                    {
                        inReach[y] = true;
                        reached.Add(y);
                    }
                }
            }

            reached.Sort();
            return reached.ToArray();
        }

        private static string FormatDetectorStateName(AbstractState[] states, int[] memberIndices)
        {
            var sb = new StringBuilder();
            sb.Append('{');
            for (var i = 0; i < memberIndices.Length; i++)
            {
                if (i > 0)
                    sb.Append('|');
                sb.Append(states[memberIndices[i]]);
            }
            sb.Append('}');
            return sb.ToString();
        }

        #endregion

        #region Observer, Detector, Liveness, and Tarjan SCC

        private static ObserverGraph BuildObserver(AutomatonModel model, int[] initialIndices)
        {
            var initialEstimate = ComputeUnobservableReach(model, initialIndices);
            var initialKey = new IntArrayKey(initialEstimate);

            var keyToId = new Dictionary<IntArrayKey, int> { [initialKey] = 0 };
            var estimates = new List<int[]> { initialEstimate };
            var adjList = new List<List<int>> { null };
            var queue = new Queue<int>();
            queue.Enqueue(0);

            var targetsByEvent = new List<int>[model.ObservableEvents.Length];
            var activeEvents = new List<int>();
            var inNext = new bool[model.States.Length];
            var nextList = new List<int>();
            var addedNeighbors = new HashSet<int>();

            while (queue.Count > 0)
            {
                var u = queue.Dequeue();
                var currentEstimate = estimates[u];

                activeEvents.Clear();
                for (var i = 0; i < currentEstimate.Length; i++)
                {
                    var obs = model.ObsAdj[currentEstimate[i]];
                    if (obs == null)
                        continue;

                    for (var k = 0; k < obs.Count; k++)
                    {
                        var (evIdx, dest) = obs[k];
                        var targets = targetsByEvent[evIdx];
                        if (targets == null)
                        {
                            targets = new List<int>();
                            targetsByEvent[evIdx] = targets;
                        }

                        if (targets.Count == 0)
                            activeEvents.Add(evIdx);

                        targets.Add(dest);
                    }
                }

                if (activeEvents.Count == 0)
                    continue;

                addedNeighbors.Clear();
                List<int> neighbors = null;

                for (var a = 0; a < activeEvents.Count; a++)
                {
                    var evIdx = activeEvents[a];
                    var targets = targetsByEvent[evIdx];

                    nextList.Clear();
                    for (var t = 0; t < targets.Count; t++)
                    {
                        var dest = targets[t];
                        if (inNext[dest])
                            continue;

                        var reach = model.UnobservableReach[dest];
                        for (var r = 0; r < reach.Length; r++)
                        {
                            var y = reach[r];
                            if (!inNext[y])
                            {
                                inNext[y] = true;
                                nextList.Add(y);
                            }
                        }
                    }

                    targets.Clear();

                    for (var i = 0; i < nextList.Count; i++)
                        inNext[nextList[i]] = false;

                    nextList.Sort();
                    var nextArr = nextList.ToArray();
                    var nextKey = new IntArrayKey(nextArr);

                    if (!keyToId.TryGetValue(nextKey, out var v))
                    {
                        v = estimates.Count;
                        keyToId.Add(nextKey, v);
                        estimates.Add(nextArr);
                        adjList.Add(null);
                        queue.Enqueue(v);
                    }

                    if (addedNeighbors.Add(v))
                    {
                        neighbors ??= new List<int>();
                        neighbors.Add(v);
                    }
                }

                adjList[u] = neighbors;
            }

            var nodeCount = estimates.Count;
            var isSingleton = new bool[nodeCount];
            for (var i = 0; i < nodeCount; i++)
                isSingleton[i] = estimates[i].Length == 1;

            return new ObserverGraph(nodeCount, isSingleton, adjList.ToArray());
        }

        private static DetectorGraph BuildDetector(
            AutomatonModel model,
            int[] initialEstimate,
            bool buildAdjacency,
            bool recordTransitions)
        {
            var initialKey = new IntArrayKey(initialEstimate);
            var keyToId = new Dictionary<IntArrayKey, int> { [initialKey] = 0 };
            var detStates = new List<int[]> { initialEstimate };
            var adjList = buildAdjacency ? new List<List<int>> { null } : null;
            var transitions = recordTransitions ? new List<(int Origin, int EventIdx, int Dest)>() : null;

            var queue = new Queue<int>();
            queue.Enqueue(0);

            var targetsByEvent = new List<int>[model.ObservableEvents.Length];
            var activeEvents = new List<int>();
            var inNext = new bool[model.States.Length];
            var nextList = new List<int>();
            var addedNeighbors = buildAdjacency ? new HashSet<int>() : null;

            int GetOrAddDetectorState(int[] subset)
            {
                var key = new IntArrayKey(subset);
                if (keyToId.TryGetValue(key, out var id))
                    return id;

                id = detStates.Count;
                keyToId.Add(key, id);
                detStates.Add(subset);
                if (buildAdjacency)
                    adjList.Add(null);
                queue.Enqueue(id);
                return id;
            }

            while (queue.Count > 0)
            {
                var u = queue.Dequeue();
                var currentState = detStates[u];

                activeEvents.Clear();
                for (var i = 0; i < currentState.Length; i++)
                {
                    var obs = model.ObsAdj[currentState[i]];
                    if (obs == null)
                        continue;

                    for (var k = 0; k < obs.Count; k++)
                    {
                        var (evIdx, dest) = obs[k];
                        var targets = targetsByEvent[evIdx];
                        if (targets == null)
                        {
                            targets = new List<int>();
                            targetsByEvent[evIdx] = targets;
                        }

                        if (targets.Count == 0)
                            activeEvents.Add(evIdx);

                        targets.Add(dest);
                    }
                }

                if (activeEvents.Count == 0)
                    continue;

                if (recordTransitions)
                    activeEvents.Sort();

                List<int> neighbors = null;
                if (buildAdjacency)
                    addedNeighbors.Clear();

                for (var a = 0; a < activeEvents.Count; a++)
                {
                    var evIdx = activeEvents[a];
                    var targets = targetsByEvent[evIdx];

                    nextList.Clear();
                    for (var t = 0; t < targets.Count; t++)
                    {
                        var dest = targets[t];
                        if (inNext[dest])
                            continue;

                        var reach = model.UnobservableReach[dest];
                        for (var r = 0; r < reach.Length; r++)
                        {
                            var y = reach[r];
                            if (!inNext[y])
                            {
                                inNext[y] = true;
                                nextList.Add(y);
                            }
                        }
                    }

                    targets.Clear();

                    for (var i = 0; i < nextList.Count; i++)
                        inNext[nextList[i]] = false;

                    nextList.Sort();

                    if (nextList.Count <= 2)
                    {
                        var v = GetOrAddDetectorState(nextList.ToArray());
                        if (recordTransitions)
                            transitions.Add((u, evIdx, v));
                        if (buildAdjacency && addedNeighbors.Add(v))
                        {
                            neighbors ??= new List<int>();
                            neighbors.Add(v);
                        }
                    }
                    else
                    {
                        // |N| > 2: add one transition S --sigma--> {x, y} for every 2-subset {x, y} <= N.
                        var count = nextList.Count;
                        for (var i = 0; i < count; i++)
                        {
                            var x = nextList[i];
                            for (var j = i + 1; j < count; j++)
                            {
                                var v = GetOrAddDetectorState(new[] { x, nextList[j] });
                                if (recordTransitions)
                                    transitions.Add((u, evIdx, v));
                                if (buildAdjacency && addedNeighbors.Add(v))
                                {
                                    neighbors ??= new List<int>();
                                    neighbors.Add(v);
                                }
                            }
                        }
                    }
                }

                if (buildAdjacency)
                    adjList[u] = neighbors;
            }

            return new DetectorGraph(detStates, adjList?.ToArray(), transitions);
        }

        /// <summary>
        /// Computes the observably live states of <c>G</c>: states from which some path reaches a cycle
        /// containing at least one observable transition.
        /// </summary>
        private static bool[] ComputeObservablyLiveStates(AutomatonModel model)
        {
            var n = model.States.Length;
            var fullAdj = new List<int>[n];
            var revAdj = new List<int>[n];

            for (var u = 0; u < n; u++)
            {
                var unobs = model.UnobsAdj[u];
                if (unobs != null)
                {
                    fullAdj[u] ??= new List<int>(unobs.Count);
                    for (var i = 0; i < unobs.Count; i++)
                    {
                        var dest = unobs[i];
                        fullAdj[u].Add(dest);
                        revAdj[dest] ??= new List<int>();
                        revAdj[dest].Add(u);
                    }
                }

                var obs = model.ObsAdj[u];
                if (obs != null)
                {
                    fullAdj[u] ??= new List<int>(obs.Count);
                    for (var i = 0; i < obs.Count; i++)
                    {
                        var dest = obs[i].Dest;
                        fullAdj[u].Add(dest);
                        revAdj[dest] ??= new List<int>();
                        revAdj[dest].Add(u);
                    }
                }
            }

            var scc = ComputeTarjanScc(n, fullAdj, includeNode: null);

            // Seed reverse BFS with every state having an observable transition internal to its SCC
            // (this includes observable self-loops and any observable edge inside a multi-node SCC).
            var isLive = new bool[n];
            var queue = new Queue<int>();

            for (var u = 0; u < n; u++)
            {
                var obs = model.ObsAdj[u];
                if (obs == null)
                    continue;

                var uScc = scc.SccId[u];
                for (var i = 0; i < obs.Count; i++)
                {
                    if (scc.SccId[obs[i].Dest] == uScc)
                    {
                        if (!isLive[u])
                        {
                            isLive[u] = true;
                            queue.Enqueue(u);
                        }
                        break;
                    }
                }
            }

            // Backward reachability in G (over both observable and unobservable transitions).
            while (queue.Count > 0)
            {
                var curr = queue.Dequeue();
                var preds = revAdj[curr];
                if (preds == null)
                    continue;

                for (var i = 0; i < preds.Count; i++)
                {
                    var prev = preds[i];
                    if (!isLive[prev])
                    {
                        isLive[prev] = true;
                        queue.Enqueue(prev);
                    }
                }
            }

            return isLive;
        }

        /// <summary>
        /// Iterative Tarjan strongly connected components algorithm (non-recursive).
        /// Optionally restricts traversal to vertices where <paramref name="includeNode"/> is <c>true</c>.
        /// </summary>
        private static TarjanSccResult ComputeTarjanScc(
            int nodeCount,
            List<int>[] adj,
            bool[] includeNode)
        {
            var index = new int[nodeCount];
            var lowlink = new int[nodeCount];
            var sccId = new int[nodeCount];
            for (var i = 0; i < nodeCount; i++)
            {
                index[i] = -1;
                sccId[i] = -1;
            }

            var onStack = new bool[nodeCount];
            var hasSelfLoop = new bool[nodeCount];
            var tarjanStack = new Stack<int>();
            var sccSizes = new List<int>();

            // Explicit DFS call stack (each vertex is pushed at most once).
            var dfsNode = new int[nodeCount];
            var dfsEdge = new int[nodeCount];
            var nextIndex = 0;

            for (var start = 0; start < nodeCount; start++)
            {
                if (includeNode != null && !includeNode[start])
                    continue;
                if (index[start] != -1)
                    continue;

                index[start] = lowlink[start] = nextIndex++;
                tarjanStack.Push(start);
                onStack[start] = true;
                dfsNode[0] = start;
                dfsEdge[0] = 0;
                var dfsTop = 1;

                while (dfsTop > 0)
                {
                    var v = dfsNode[dfsTop - 1];
                    var edgeIdx = dfsEdge[dfsTop - 1];
                    var neighbors = adj[v];
                    var degree = neighbors == null ? 0 : neighbors.Count;

                    if (edgeIdx < degree)
                    {
                        dfsEdge[dfsTop - 1] = edgeIdx + 1;
                        var w = neighbors[edgeIdx];
                        if (includeNode != null && !includeNode[w])
                            continue;

                        if (w == v)
                            hasSelfLoop[v] = true;

                        if (index[w] == -1)
                        {
                            index[w] = lowlink[w] = nextIndex++;
                            tarjanStack.Push(w);
                            onStack[w] = true;
                            dfsNode[dfsTop] = w;
                            dfsEdge[dfsTop] = 0;
                            dfsTop++;
                        }
                        else if (onStack[w])
                        {
                            if (index[w] < lowlink[v])
                                lowlink[v] = index[w];
                        }
                    }
                    else
                    {
                        dfsTop--;

                        if (lowlink[v] == index[v])
                        {
                            var currentScc = sccSizes.Count;
                            var count = 0;
                            while (true)
                            {
                                var member = tarjanStack.Pop();
                                onStack[member] = false;
                                sccId[member] = currentScc;
                                count++;
                                if (member == v)
                                    break;
                            }

                            sccSizes.Add(count);
                        }

                        if (dfsTop > 0)
                        {
                            var parent = dfsNode[dfsTop - 1];
                            if (lowlink[v] < lowlink[parent])
                                lowlink[parent] = lowlink[v];
                        }
                    }
                }
            }

            return new TarjanSccResult(sccId, sccSizes.ToArray(), hasSelfLoop);
        }

        #endregion
    }
}
