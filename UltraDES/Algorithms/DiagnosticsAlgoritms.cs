using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;

namespace UltraDES.Diagnosability
{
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
        /// Creates an observer automaton from a given DFA (automaton), considering observable and unobservable events.
        /// </summary>
        /// <param name="automaton">Original deterministic finite automaton.</param>
        /// <param name="nonObservableEvents">Set of unobservable events.</param>
        /// <returns>The resulting observer automaton.</returns>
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

            var successors = new Dictionary<AbstractState, List<(AbstractEvent e, AbstractState d)>>();
            foreach (var t in automaton.Transitions)
            {
                if (!successors.TryGetValue(t.Origin, out var list))
                    successors[t.Origin] = list = new List<(AbstractEvent, AbstractState)>();
                list.Add((t.Trigger, t.Destination));
            }

            var marked = new HashSet<AbstractState>(automaton.MarkedStates);
            var observable = automaton.Events.Where(e => !unobs.Contains(e)).ToArray();

            HashSet<AbstractState> UnobservableReach(IEnumerable<AbstractState> seeds)
            {
                var reach = new HashSet<AbstractState>(seeds);
                var stack = new Stack<AbstractState>(reach);
                while (stack.Count > 0)
                {
                    var x = stack.Pop();
                    if (!successors.TryGetValue(x, out var outs)) continue;
                    foreach (var (e, d) in outs)
                        if (unobs.Contains(e) && reach.Add(d))
                            stack.Push(d);
                }

                return reach;
            }

            AbstractState AsObserverState(HashSet<AbstractState> estimate)
            {
                var ordered = estimate.OrderBy(st => st.ToString()).ToArray();
                return new CompoundState(ordered, ordered.Any(marked.Contains) ? Marking.Marked : Marking.Unmarked);
            }

            var initialEstimate = UnobservableReach(new[] { automaton.InitialState });
            var initialState = AsObserverState(initialEstimate);

            var known = new Dictionary<AbstractState, HashSet<AbstractState>> { { initialState, initialEstimate } };
            var queue = new Queue<AbstractState>();
            queue.Enqueue(initialState);
            var transitionsList = new List<Transition>();

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                var estimate = known[current];

                foreach (var e in observable)
                {
                    var targets = new List<AbstractState>();
                    foreach (var x in estimate)
                    {
                        if (!successors.TryGetValue(x, out var outs)) continue;
                        foreach (var (ev, d) in outs)
                            if (ev.Equals(e))
                                targets.Add(d);
                    }

                    if (targets.Count == 0) continue;

                    var nextEstimate = UnobservableReach(targets);
                    var next = AsObserverState(nextEstimate);
                    if (!known.ContainsKey(next))
                    {
                        known.Add(next, nextEstimate);
                        queue.Enqueue(next);
                    }

                    transitionsList.Add(new Transition(current, e, next));
                }
            }

            var finalAutomaton = new DeterministicFiniteAutomaton(transitionsList, initialState, "Observer");

            // Remember the original plant and unobservable event set for exact diagnosability verification.
            _observerRegistry.AddOrUpdate(finalAutomaton, new ObserverRegistration(automaton, unobs));

            return finalAutomaton;
        }

        /// <summary>
        /// Determines whether the system represented by <paramref name="observador"/> is diagnosable.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Fault-labeling convention:</b> The plant <c>G</c> is composed in parallel with a labeler automaton
        /// having normal state <c>N</c> and faulty state <c>Y</c> (transitions <c>N -f-&gt; Y</c>, <c>Y -f-&gt; Y</c>
        /// for fault events <c>f</c>), producing <c>K = Labeler || G</c>. A state of <c>K</c> is considered faulty
        /// if and only if it is a <see cref="CompoundState"/> having a component (recursively) named exactly
        /// <c>"Y"</c>, or (if non-compound) splitting its name on <c>'|'</c> yields a trimmed token equal to <c>"Y"</c>.
        /// </para>
        /// <para>
        /// <b>Exact verification (registered observers):</b> When <paramref name="observador"/> was returned by
        /// <see cref="CreateObserver(DeterministicFiniteAutomaton, HashSet{AbstractEvent})"/>, this method uses the
        /// polynomial-time twin-plant verifier (Jiang et al. 2001 / Yoo &amp; Lafortune 2002) on the registered plant
        /// <c>K</c>. The system is not diagnosable if and only if the reachable verifier contains a cycle of
        /// <c>(faulty, non-faulty)</c> state pairs with at least one transition advancing the faulty component,
        /// detected in linear time via strongly connected components (iterative Tarjan).
        /// </para>
        /// <para>
        /// <b>Fallback (unregistered observers):</b> When <paramref name="observador"/> was constructed outside
        /// <see cref="CreateObserver(DeterministicFiniteAutomaton, HashSet{AbstractEvent})"/>, this method falls back
        /// to checking whether the observer contains a reachable cycle made solely of uncertain states (states whose
        /// components include both faulty and non-faulty <c>K</c> states). Note that this fallback checks only the
        /// necessary condition of Sampath et al. and can report <c>false</c> (not diagnosable) for a diagnosable
        /// system; pass an observer returned by <see cref="CreateObserver(DeterministicFiniteAutomaton, HashSet{AbstractEvent})"/>
        /// to obtain the exact test.
        /// </para>
        /// </remarks>
        /// <param name="observador">The DFA observer/diagnoser.</param>
        /// <returns><c>true</c> if diagnosable; otherwise <c>false</c>.</returns>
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
