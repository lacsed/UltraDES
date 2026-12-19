using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;

namespace UltraDES.Diagnosability
{
    /// <summary>
    /// Provides algorithms for observer (diagnoser) construction and fault diagnosability verification of partially
    /// observed discrete event systems.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Fault diagnosability requires that any occurrence of an unobservable fault event can be detected within a
    /// uniformly bounded number of subsequent events based solely on the sequence of observable events. The standard
    /// workflow composes a plant <c>G</c> in parallel with a fault-labeler automaton (normal state <c>N</c>, faulty
    /// state <c>Y</c>) to form <c>K = Labeler || G</c>, constructs an observer via
    /// <see cref="CreateObserver(DeterministicFiniteAutomaton, HashSet{AbstractEvent})"/>, and verifies diagnosability
    /// via <see cref="IsDiagnosable(DeterministicFiniteAutomaton)"/>.
    /// </para>
    /// <para>
    /// Observers created by <see cref="CreateObserver(DeterministicFiniteAutomaton, HashSet{AbstractEvent})"/> are
    /// weakly associated with their originating plant and unobservable event set in an internal
    /// <see cref="ConditionalWeakTable{TKey, TValue}"/> so that <see cref="IsDiagnosable(DeterministicFiniteAutomaton)"/>
    /// can execute the exact polynomial-time twin-plant verifier without retaining observers in memory.
    /// </para>
    /// <para>
    /// References:
    /// M. Sampath, R. Sengupta, S. Lafortune, K. Sinnamohideen and D. Teneketzis, "Diagnosability of discrete-event systems",
    /// IEEE Transactions on Automatic Control 40(9), 1555-1575, 1995. doi:10.1109/9.412626;
    /// S. Jiang, Z. Huang, V. Chandra and R. Kumar, "A polynomial algorithm for testing diagnosability of discrete-event systems",
    /// IEEE Transactions on Automatic Control 46(8), 1318-1321, 2001. doi:10.1109/9.940942;
    /// T.-S. Yoo and S. Lafortune, "Polynomial-time verification of diagnosability of partially observed discrete-event systems",
    /// IEEE Transactions on Automatic Control 47(9), 1491-1495, 2002. doi:10.1109/TAC.2002.802763
    /// </para>
    /// </remarks>
    public static class DiagnosticsAlgoritms
    {
        private sealed class ObserverRegistration
        {
            public DeterministicFiniteAutomaton Plant { get; }
            public HashSet<AbstractEvent> UnobservableEvents { get; }

            public ObserverRegistration(
                DeterministicFiniteAutomaton plant,
                HashSet<AbstractEvent> unobservableEvents)
            {
                Plant = plant;
                UnobservableEvents = unobservableEvents;
            }
        }

        private static readonly ConditionalWeakTable<DeterministicFiniteAutomaton, ObserverRegistration> _observerRegistry = new();
        /// <summary>
        /// Constructs the observer (diagnoser) automaton of <paramref name="automaton"/> with respect to
        /// <paramref name="nonObservableEvents"/> via subset construction with unobservable reach, and registers the
        /// source plant for exact diagnosability verification in <see cref="IsDiagnosable(DeterministicFiniteAutomaton)"/>.
        /// </summary>
        /// <param name="automaton">
        /// The deterministic finite automaton <c>G</c> (or fault-labeled plant <c>K = Labeler || G</c>) from which to
        /// build the observer. Must not be <c>null</c> and must have a non-<c>null</c>
        /// <see cref="DeterministicFiniteAutomaton.InitialState"/>.
        /// </param>
        /// <param name="nonObservableEvents">
        /// The set of unobservable events <c>Sigma_uo</c>, or <c>null</c> to treat all events as observable. A
        /// defensive copy is stored internally.
        /// </param>
        /// <returns>
        /// A newly constructed <see cref="DeterministicFiniteAutomaton"/> named <c>"Observer"</c> over the observable
        /// events <c>Sigma \ Sigma_uo</c>. Each observer state is a <see cref="CompoundState"/> of its constituent
        /// states ordered lexicographically by <see cref="AbstractState.ToString"/>, marked if and only if at least one
        /// constituent state is marked.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <c>automaton.InitialState</c> is <c>null</c> (an empty automaton).
        /// </exception>
        /// <remarks>
        /// <para>
        /// <b>Algorithm:</b> Performs breadth-first subset construction over observable events: the initial observer
        /// state is the unobservable reach <c>UR(q_0)</c> (computed by breadth-first search along transitions in
        /// <paramref name="nonObservableEvents"/>), and from any estimate <c>X</c> the transition on observable event
        /// <c>e</c> leads to <c>UR({ delta(x, e) : x in X })</c> whenever that target set is nonempty.
        /// </para>
        /// <para>
        /// <b>Side effects and thread safety:</b> Neither <paramref name="automaton"/> nor
        /// <paramref name="nonObservableEvents"/> is mutated. The returned observer is weakly registered in a
        /// thread-safe <see cref="ConditionalWeakTable{TKey, TValue}"/> mapping it to <paramref name="automaton"/> and
        /// the copied unobservable event set so <see cref="IsDiagnosable(DeterministicFiniteAutomaton)"/> can run the
        /// exact twin-plant verifier without preventing garbage collection of the observer.
        /// </para>
        /// <para>
        /// <b>Complexity:</b> Let <c>|Q|</c> and <c>|delta|</c> be the state and transition counts of
        /// <paramref name="automaton"/>, <c>|Sigma_o|</c> be the number of observable events, and
        /// <c>|Q_obs| &lt;= 2^|Q| - 1</c> be the number of reachable observer states. Worst-case time complexity is
        /// exponential, <c>O(|Q_obs| * |Sigma_o| * (|delta| + |Q| log |Q|))</c> (plus final DFA indexing), and space
        /// complexity is <c>O(|Q_obs| * (|Q| + |Sigma_o|) + |delta|)</c>.
        /// </para>
        /// <para>
        /// References: C. G. Cassandras and S. Lafortune, "Introduction to Discrete Event Systems", 2nd ed., Springer,
        /// 2008. doi:10.1007/978-0-387-68612-7; Sampath et al. (1995).
        /// </para>
        /// </remarks>
        public static DeterministicFiniteAutomaton CreateObserver(
            DeterministicFiniteAutomaton automaton,
            HashSet<AbstractEvent> nonObservableEvents)
        {
            // Observer = subset construction over the observable events: the initial estimate is the unobservable
            // reach UR(x0) and the estimate after an observable event e is UR(delta(X, e)). Each estimate is a
            // CompoundState of the automaton's states (ordered by name), marked iff it contains a marked state.
            var unobs = nonObservableEvents != null
                ? new HashSet<AbstractEvent>(nonObservableEvents)
                : new HashSet<AbstractEvent>();

            var states = automaton.States.Distinct().OrderBy(s => s.ToString()).ThenBy(s => s.Marking).ToArray();
            var ids = new Dictionary<AbstractState, int>(states.Length);
            for (var i = 0; i < states.Length; i++) ids.Add(states[i], i);
            var observable = automaton.Events.Where(e => !unobs.Contains(e)).ToArray();
            var eventIds = new Dictionary<AbstractEvent, int>(observable.Length);
            for (var i = 0; i < observable.Length; i++) eventIds.Add(observable[i], i);

            var silent = new List<int>[states.Length];
            var visible = new List<(int Event, int Dest)>[states.Length];
            foreach (var t in automaton.Transitions)
            {
                var origin = ids[t.Origin];
                var dest = ids[t.Destination];
                if (unobs.Contains(t.Trigger))
                    (silent[origin] ??= new List<int>()).Add(dest);
                else
                    (visible[origin] ??= new List<(int, int)>()).Add((eventIds[t.Trigger], dest));
            }

            var known = new Dictionary<int[], CompoundState>(IntArrayComparator.GetInstance());
            var queue = new Queue<(int[] Members, CompoundState State)>();
            var reached = new List<int>();
            var seen = new bool[states.Length];
            void Include(int id)
            {
                if (seen[id]) return;
                seen[id] = true;
                reached.Add(id);
            }

            CompoundState InternClosure()
            {
                for (var i = 0; i < reached.Count; i++)
                {
                    var next = silent[reached[i]];
                    if (next != null)
                        foreach (var id in next) Include(id);
                }
                var members = reached.ToArray();
                foreach (var id in reached) seen[id] = false;
                reached.Clear();
                Array.Sort(members);
                if (known.TryGetValue(members, out var existing)) return existing;

                var state = new CompoundState(Array.ConvertAll(members, id => states[id]), allMarked: false);
                known.Add(members, state);
                queue.Enqueue((members, state));
                return state;
            }

            Include(ids[automaton.InitialState]);
            var initialState = InternClosure();
            var transitionsList = new List<Transition>();
            var active = new List<int>();
            var targets = new List<int>[observable.Length];
            while (queue.Count > 0)
            {
                var (estimate, current) = queue.Dequeue();
                active.Clear();
                foreach (var x in estimate)
                {
                    if (visible[x] == null) continue;
                    foreach (var (e, dest) in visible[x])
                    {
                        var bucket = targets[e] ??= new List<int>();
                        if (bucket.Count == 0) active.Add(e);
                        bucket.Add(dest);
                    }
                }
                active.Sort();
                foreach (var e in active)
                {
                    foreach (var dest in targets[e]) Include(dest);
                    targets[e].Clear();
                    transitionsList.Add(new Transition(current, observable[e], InternClosure()));
                }
            }

            var finalAutomaton = new DeterministicFiniteAutomaton(transitionsList, initialState, "Observer");

            // Remember the original plant and unobservable event set for exact diagnosability verification.
            _observerRegistry.AddOrUpdate(finalAutomaton, new ObserverRegistration(automaton, unobs));

            return finalAutomaton;
        }

        /// <summary>
        /// Determines whether the discrete event system represented by <paramref name="observador"/> is fault
        /// diagnosable.
        /// </summary>
        /// <param name="observador">
        /// The observer/diagnoser automaton to test, or <c>null</c>. Passing an instance returned by
        /// <see cref="CreateObserver(DeterministicFiniteAutomaton, HashSet{AbstractEvent})"/> enables exact
        /// twin-plant verification; passing an externally constructed observer triggers the conservative fallback test.
        /// </param>
        /// <returns>
        /// <c>true</c> if the system is diagnosable (or if <paramref name="observador"/> is <c>null</c>, empty, or
        /// contains no faulty states); otherwise, <c>false</c>.
        /// </returns>
        /// <remarks>
        /// <para>
        /// <b>Fault-labeling convention:</b> The plant <c>G</c> is composed in parallel with a fault-labeler automaton
        /// having normal state <c>N</c> and faulty state <c>Y</c> (transitions <c>N -f-&gt; Y</c> and
        /// <c>Y -f-&gt; Y</c> for fault events <c>f</c>), producing <c>K = Labeler || G</c>. A state of <c>K</c> is
        /// treated as faulty if and only if it is a <see cref="CompoundState"/> having a component (checked
        /// recursively) labeled <c>"Y"</c>, or (for non-compound states) splitting its <see cref="AbstractState.ToString"/>
        /// representation on <c>'|'</c> yields a trimmed token equal to <c>"Y"</c> (ordinal comparison).
        /// </para>
        /// <para>
        /// <b>Exact verification (registered observers):</b> When <paramref name="observador"/> was returned by
        /// <see cref="CreateObserver(DeterministicFiniteAutomaton, HashSet{AbstractEvent})"/>, this method retrieves
        /// the registered plant <c>K</c> and unobservable event set and builds the reachable twin-plant verifier over
        /// pairs <c>(x_1, x_2)</c> via BFS from <c>(q_0, q_0)</c>, with synchronized observable transitions and
        /// asynchronous unobservable transitions in either component. It extracts the induced subgraph of
        /// <c>(faulty, non-faulty)</c> pairs and uses iterative Tarjan's strongly connected components algorithm to
        /// check whether any SCC contains an internal edge (including a self-loop) that advances the faulty component
        /// <c>x_1</c>. The system is non-diagnosable if and only if such a cycle exists. Worst-case time and space
        /// complexity are <c>O(|Q|^2 + |Q| * |delta|)</c> (at most <c>O(|Q|^2 * |Sigma|)</c>) in the size of the
        /// registered plant <c>K</c>.
        /// </para>
        /// <para>
        /// <b>Fallback (unregistered observers):</b> When <paramref name="observador"/> was not created by
        /// <see cref="CreateObserver(DeterministicFiniteAutomaton, HashSet{AbstractEvent})"/>, this method collects
        /// all reachable states of <paramref name="observador"/>, restricts to uncertain states (states whose
        /// components—or tokens delimited by commas, whitespace, or braces for non-compound states—include both faulty
        /// and non-faulty labels), and checks via iterative Tarjan SCC whether the uncertain subgraph contains any
        /// cycle (including self-loops). This runs in <c>O(|Q_obs| + |delta_obs|)</c> time and space, but tests only
        /// the necessary condition of Sampath et al. (1995) and may conservatively return <c>false</c> for a
        /// diagnosable system (an uncertain cycle need not be indeterminate). Pass an observer produced by
        /// <see cref="CreateObserver(DeterministicFiniteAutomaton, HashSet{AbstractEvent})"/> for exact verification.
        /// Neither <paramref name="observador"/> nor the registered plant is mutated.
        /// </para>
        /// <para>
        /// References:
        /// S. Jiang, Z. Huang, V. Chandra and R. Kumar, "A polynomial algorithm for testing diagnosability of discrete-event systems",
        /// IEEE Transactions on Automatic Control 46(8), 1318-1321, 2001. doi:10.1109/9.940942;
        /// T.-S. Yoo and S. Lafortune, "Polynomial-time verification of diagnosability of partially observed discrete-event systems",
        /// IEEE Transactions on Automatic Control 47(9), 1491-1495, 2002. doi:10.1109/TAC.2002.802763;
        /// M. Sampath, R. Sengupta, S. Lafortune, K. Sinnamohideen and D. Teneketzis, "Diagnosability of discrete-event systems",
        /// IEEE Transactions on Automatic Control 40(9), 1555-1575, 1995. doi:10.1109/9.412626;
        /// R. E. Tarjan, "Depth-First Search and Linear Graph Algorithms",
        /// SIAM Journal on Computing 1(2), 146-160, 1972. doi:10.1137/0201010
        /// </para>
        /// </remarks>
        public static bool IsDiagnosable(DeterministicFiniteAutomaton observador)
        {
            if (observador == null)
                return true;

            if (_observerRegistry.TryGetValue(observador, out var registration))
                return IsDiagnosableVerifier(registration.Plant, registration.UnobservableEvents);

            return IsDiagnosableFallback(observador);
        }

        private static bool IsFaultyState(AbstractState state)
        {
            if (state == null)
                return false;

            if (state is CompoundState compound)
            {
                foreach (var component in compound.S)
                {
                    if (ReferenceEquals(component, state))
                        continue;
                    if (IsFaultyState(component))
                        return true;
                }
                return false;
            }

            return HasFaultLabelToken(state.ToString());
        }

        private static bool HasFaultLabelToken(string stateName)
        {
            if (string.IsNullOrEmpty(stateName))
                return false;

            var tokens = stateName.Split('|');
            foreach (var token in tokens)
            {
                if (string.Equals(token.Trim(), "Y", StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static bool IsUncertainObserverState(AbstractState state)
        {
            if (state == null)
                return false;

            var hasFaulty = false;
            var hasNonFaulty = false;

            if (state is CompoundState compound)
            {
                foreach (var component in compound.S)
                {
                    if (IsFaultyState(component))
                        hasFaulty = true;
                    else
                        hasNonFaulty = true;

                    if (hasFaulty && hasNonFaulty)
                        return true;
                }
                return false;
            }

            var name = state.ToString();
            if (string.IsNullOrEmpty(name))
                return false;

            var parts = name.Split(new[] { ',', ' ', '\t', '\r', '\n', '{', '}' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var part in parts)
            {
                if (HasFaultLabelToken(part))
                    hasFaulty = true;
                else
                    hasNonFaulty = true;

                if (hasFaulty && hasNonFaulty)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Exact polynomial-time twin-plant verifier (Jiang et al. 2001 / Yoo &amp; Lafortune 2002).
        /// </summary>
        private static bool IsDiagnosableVerifier(
            DeterministicFiniteAutomaton plant,
            HashSet<AbstractEvent> unobservableEvents)
        {
            if (plant == null || plant.InitialState == null)
                return true;

            var unobs = unobservableEvents ?? new HashSet<AbstractEvent>();

            var stateToId = new Dictionary<AbstractState, int>();
            var isFaultyList = new List<bool>();
            var hasAnyFaulty = false;

            int GetOrAddState(AbstractState s)
            {
                if (stateToId.TryGetValue(s, out var id))
                    return id;
                id = isFaultyList.Count;
                stateToId.Add(s, id);
                var faulty = IsFaultyState(s);
                if (faulty)
                    hasAnyFaulty = true;
                isFaultyList.Add(faulty);
                return id;
            }

            var initId = GetOrAddState(plant.InitialState);
            foreach (var s in plant.States)
                GetOrAddState(s);

            if (!hasAnyFaulty)
                return true;

            var stateCount = isFaultyList.Count;
            var obsAdj = new Dictionary<AbstractEvent, int>[stateCount];
            var unobsAdjSets = new HashSet<int>[stateCount];

            foreach (var t in plant.Transitions)
            {
                if (!stateToId.TryGetValue(t.Origin, out var o) ||
                    !stateToId.TryGetValue(t.Destination, out var d))
                    continue;

                if (unobs.Contains(t.Trigger))
                {
                    unobsAdjSets[o] ??= new HashSet<int>();
                    unobsAdjSets[o].Add(d);
                }
                else
                {
                    obsAdj[o] ??= new Dictionary<AbstractEvent, int>();
                    obsAdj[o][t.Trigger] = d;
                }
            }

            var unobsAdj = new int[stateCount][];
            for (var i = 0; i < stateCount; i++)
            {
                if (unobsAdjSets[i] != null)
                    unobsAdj[i] = unobsAdjSets[i].ToArray();
            }

            var isFaulty = isFaultyList.ToArray();

            static long PackPair(int x1, int x2) => ((long)x1 << 32) | (uint)x2;

            var visited = new HashSet<long>();
            var queue = new Queue<(int x1, int x2)>();

            var fnIdByPair = new Dictionary<long, int>();
            var fnEdges = new List<List<(int to, bool x1Moves)>>();

            int GetOrAddFnId(long pairKey)
            {
                if (fnIdByPair.TryGetValue(pairKey, out var id))
                    return id;
                id = fnEdges.Count;
                fnIdByPair.Add(pairKey, id);
                fnEdges.Add(new List<(int to, bool x1Moves)>());
                return id;
            }

            var initKey = PackPair(initId, initId);
            visited.Add(initKey);
            queue.Enqueue((initId, initId));

            void RecordMove(int curFnId, bool curInF, int nx1, int nx2, bool x1Moves)
            {
                var nxKey = PackPair(nx1, nx2);
                if (visited.Add(nxKey))
                    queue.Enqueue((nx1, nx2));

                if (curInF && isFaulty[nx1] && !isFaulty[nx2])
                {
                    var nxFnId = GetOrAddFnId(nxKey);
                    fnEdges[curFnId].Add((nxFnId, x1Moves));
                }
            }

            while (queue.Count > 0)
            {
                var (x1, x2) = queue.Dequeue();
                var curInF = isFaulty[x1] && !isFaulty[x2];
                var curFnId = curInF ? GetOrAddFnId(PackPair(x1, x2)) : -1;

                // 1) Synchronized observable moves: both x1 and x2 advance on the same observable event.
                var obs1 = obsAdj[x1];
                var obs2 = obsAdj[x2];
                if (obs1 != null && obs2 != null)
                {
                    if (obs1.Count <= obs2.Count)
                    {
                        foreach (var kv in obs1)
                        {
                            if (obs2.TryGetValue(kv.Key, out var nx2))
                                RecordMove(curFnId, curInF, kv.Value, nx2, x1Moves: true);
                        }
                    }
                    else
                    {
                        foreach (var kv in obs2)
                        {
                            if (obs1.TryGetValue(kv.Key, out var nx1))
                                RecordMove(curFnId, curInF, nx1, kv.Value, x1Moves: true);
                        }
                    }
                }

                // 2) Unobservable moves in x1: (x1, x2) -> (delta(x1, u), x2), x1 moves.
                var u1 = unobsAdj[x1];
                if (u1 != null)
                {
                    for (var i = 0; i < u1.Length; i++)
                        RecordMove(curFnId, curInF, u1[i], x2, x1Moves: true);
                }

                // 3) Unobservable moves in x2: (x1, x2) -> (x1, delta(x2, u)), x2 moves.
                var u2 = unobsAdj[x2];
                if (u2 != null)
                {
                    for (var i = 0; i < u2.Length; i++)
                        RecordMove(curFnId, curInF, x1, u2[i], x1Moves: false);
                }
            }

            if (fnEdges.Count == 0)
                return true;

            return !HasMarkedCycle(fnEdges.Count, fnEdges);
        }

        /// <summary>
        /// Fallback diagnoser test (Sampath et al. necessary condition):
        /// returns false iff the reachable part of the observer contains a cycle of uncertain states.
        /// </summary>
        private static bool IsDiagnosableFallback(DeterministicFiniteAutomaton observador)
        {
            if (observador.InitialState == null)
                return true;

            var adj = new Dictionary<AbstractState, List<AbstractState>>();
            foreach (var t in observador.Transitions)
            {
                if (!adj.TryGetValue(t.Origin, out var list))
                {
                    list = new List<AbstractState>();
                    adj.Add(t.Origin, list);
                }
                list.Add(t.Destination);
            }

            // Collect reachable states from InitialState.
            var reachable = new HashSet<AbstractState> { observador.InitialState };
            var queue = new Queue<AbstractState>();
            queue.Enqueue(observador.InitialState);

            while (queue.Count > 0)
            {
                var curr = queue.Dequeue();
                if (!adj.TryGetValue(curr, out var nexts))
                    continue;
                foreach (var nxt in nexts)
                {
                    if (reachable.Add(nxt))
                        queue.Enqueue(nxt);
                }
            }

            // Restrict to reachable uncertain states.
            var uncIdByState = new Dictionary<AbstractState, int>();
            var uncStates = new List<AbstractState>();
            foreach (var s in reachable)
            {
                if (IsUncertainObserverState(s))
                {
                    uncIdByState.Add(s, uncStates.Count);
                    uncStates.Add(s);
                }
            }

            if (uncStates.Count == 0)
                return true;

            var uncEdges = new List<List<(int to, bool isMarked)>>(uncStates.Count);
            for (var i = 0; i < uncStates.Count; i++)
            {
                var edges = new List<(int to, bool isMarked)>();
                if (adj.TryGetValue(uncStates[i], out var nexts))
                {
                    foreach (var nxt in nexts)
                    {
                        if (uncIdByState.TryGetValue(nxt, out var nxtId))
                            edges.Add((nxtId, true));
                    }
                }
                uncEdges.Add(edges);
            }

            return !HasMarkedCycle(uncStates.Count, uncEdges);
        }

        /// <summary>
        /// Computes SCCs via iterative Tarjan's algorithm and returns true iff some SCC contains
        /// an internal edge (including a self-loop) with <c>isMarked == true</c>.
        /// </summary>
        private static bool HasMarkedCycle(int nodeCount, List<List<(int to, bool isMarked)>> adj)
        {
            var index = new int[nodeCount];
            var lowlink = new int[nodeCount];
            var onStack = new bool[nodeCount];
            var sccId = new int[nodeCount];

            Array.Fill(index, -1);
            Array.Fill(sccId, -1);

            var tarjanStack = new Stack<int>();
            var callStack = new Stack<(int node, int edgeIdx)>();
            var nextIndex = 0;
            var nextScc = 0;

            for (var start = 0; start < nodeCount; start++)
            {
                if (index[start] != -1)
                    continue;

                index[start] = lowlink[start] = nextIndex++;
                tarjanStack.Push(start);
                onStack[start] = true;
                callStack.Push((start, 0));

                while (callStack.Count > 0)
                {
                    var (u, edgeIdx) = callStack.Pop();
                    var neighbors = adj[u];

                    if (neighbors != null && edgeIdx < neighbors.Count)
                    {
                        callStack.Push((u, edgeIdx + 1));

                        var v = neighbors[edgeIdx].to;
                        if (index[v] == -1)
                        {
                            index[v] = lowlink[v] = nextIndex++;
                            tarjanStack.Push(v);
                            onStack[v] = true;
                            callStack.Push((v, 0));
                        }
                        else if (onStack[v])
                        {
                            if (index[v] < lowlink[u])
                                lowlink[u] = index[v];
                        }
                    }
                    else
                    {
                        if (lowlink[u] == index[u])
                        {
                            while (true)
                            {
                                var w = tarjanStack.Pop();
                                onStack[w] = false;
                                sccId[w] = nextScc;
                                if (w == u)
                                    break;
                            }
                            nextScc++;
                        }

                        if (callStack.Count > 0)
                        {
                            var parent = callStack.Peek().node;
                            if (lowlink[u] < lowlink[parent])
                                lowlink[parent] = lowlink[u];
                        }
                    }
                }
            }

            for (var u = 0; u < nodeCount; u++)
            {
                var edges = adj[u];
                if (edges == null)
                    continue;

                var sccU = sccId[u];
                for (var i = 0; i < edges.Count; i++)
                {
                    var (v, isMarked) = edges[i];
                    if (isMarked && sccId[v] == sccU)
                        return true;
                }
            }

            return false;
        }
    }
}
