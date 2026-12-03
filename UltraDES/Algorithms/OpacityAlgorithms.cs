using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace UltraDES.Opacity
{
    public static class OpacityAlgorithms
    {
        #region Projection and Language-Based Opacity

        /// <summary>
        /// Checks Language-Based Opacity: whether the projection of the secret language is contained
        /// in the projection of the non-secret language, i.e., P(Ls) &lt;= P(Lns).
        /// </summary>
        /// <param name="secretLanguage">Regular expression defining the secret language.</param>
        /// <param name="nonSecretLanguage">Regular expression defining the non-secret language.</param>
        /// <param name="unobservableEvents">Set of unobservable events.</param>
        /// <returns>True if P(Ls) is a subset of P(Lns); false otherwise.</returns>
        public static bool LanguageBasedOpacity(RegularExpression secretLanguage, RegularExpression nonSecretLanguage,
            HashSet<AbstractEvent> unobservableEvents )
        {
            var unobs = unobservableEvents ?? new HashSet<AbstractEvent>();
            var projectedSecret = secretLanguage.Projection(unobs);
            var projectedNonSecret = nonSecretLanguage.Projection(unobs);

            var Gs = projectedSecret.ToDFA.Minimal;
            var Gns = projectedNonSecret.ToDFA.Minimal;

            return IsMarkedLanguageSubset(Gs, Gns);
        }

        /// <summary>
        /// Checks whether Lm(gs) is a subset of Lm(gns) via BFS over pairs (qs, qns),
        /// where qns is null when gns has no matching transition ("dead" state).
        /// </summary>
        private static bool IsMarkedLanguageSubset(
            DeterministicFiniteAutomaton gs,
            DeterministicFiniteAutomaton gns)
        {
            if (gs == null || gs.InitialState == null)
                return true;

            var adjS = new Dictionary<AbstractState, List<(AbstractEvent Trigger, AbstractState Destination)>>();
            foreach (var t in gs.Transitions)
            {
                if (!adjS.TryGetValue(t.Origin, out var list))
                {
                    list = new List<(AbstractEvent, AbstractState)>();
                    adjS.Add(t.Origin, list);
                }
                list.Add((t.Trigger, t.Destination));
            }

            var adjNs = new Dictionary<AbstractState, Dictionary<AbstractEvent, AbstractState>>();
            if (gns != null && gns.InitialState != null)
            {
                foreach (var t in gns.Transitions)
                {
                    if (!adjNs.TryGetValue(t.Origin, out var map))
                    {
                        map = new Dictionary<AbstractEvent, AbstractState>();
                        adjNs.Add(t.Origin, map);
                    }
                    map[t.Trigger] = t.Destination;
                }
            }

            var initialPair = (qs: gs.InitialState, qns: gns?.InitialState);
            var visited = new HashSet<(AbstractState qs, AbstractState qns)> { initialPair };
            var queue = new Queue<(AbstractState qs, AbstractState qns)>();
            queue.Enqueue(initialPair);

            while (queue.Count > 0)
            {
                var (qs, qns) = queue.Dequeue();

                if (qs.IsMarked && (qns == null || !qns.IsMarked))
                    return false;

                if (!adjS.TryGetValue(qs, out var outgoing))
                    continue;

                Dictionary<AbstractEvent, AbstractState> nsOutgoing = null;
                if (qns != null)
                    adjNs.TryGetValue(qns, out nsOutgoing);

                foreach (var (trigger, nextQs) in outgoing)
                {
                    AbstractState nextQns = null;
                    if (nsOutgoing != null && nsOutgoing.TryGetValue(trigger, out var destNs))
                        nextQns = destNs;

                    var nextPair = (nextQs, nextQns);
                    if (visited.Add(nextPair))
                        queue.Enqueue(nextPair);
                }
            }

            return true;
        }

        #endregion

        #region Auxiliary Types and Methods for Building Estimators

        private sealed class AutomatonModel
        {
            public AbstractState[] States { get; }
            public Dictionary<AbstractState, int> StateToIndex { get; }
            public AbstractEvent[] ObservableEvents { get; }
            public Dictionary<int, int>[] ObsTransitions { get; }
            public int[][] UnobservableReach { get; }

            public AutomatonModel(
                AbstractState[] states,
                Dictionary<AbstractState, int> stateToIndex,
                AbstractEvent[] observableEvents,
                Dictionary<int, int>[] obsTransitions,
                int[][] unobservableReach)
            {
                States = states;
                StateToIndex = stateToIndex;
                ObservableEvents = observableEvents;
                ObsTransitions = obsTransitions;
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

        private sealed class LongArrayKey : IEquatable<LongArrayKey>
        {
            public long[] Items { get; }
            private readonly int _hashCode;

            public LongArrayKey(long[] items)
            {
                Items = items;
                unchecked
                {
                    var hash = 17;
                    for (var i = 0; i < items.Length; i++)
                        hash = hash * 31 + items[i].GetHashCode();
                    _hashCode = hash;
                }
            }

            public bool Equals(LongArrayKey other)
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

            public override bool Equals(object obj) => Equals(obj as LongArrayKey);
            public override int GetHashCode() => _hashCode;
        }

        private sealed class IntSequence : IEquatable<IntSequence>, IComparable<IntSequence>
        {
            private readonly int[] _items;
            private readonly int _hashCode;

            public IntSequence(int[] items)
            {
                _items = items;
                unchecked
                {
                    var hash = 17;
                    for (var i = 0; i < items.Length; i++)
                        hash = hash * 31 + items[i];
                    _hashCode = hash;
                }
            }

            public int Length => _items.Length;
            public int this[int index] => _items[index];

            public IntSequence ShiftAndAppend(int nextState)
            {
                var shifted = new int[_items.Length];
                Array.Copy(_items, 1, shifted, 0, _items.Length - 1);
                shifted[^1] = nextState;
                return new IntSequence(shifted);
            }

            public bool Equals(IntSequence other)
            {
                if (ReferenceEquals(this, other)) return true;
                if (other is null || _hashCode != other._hashCode || _items.Length != other._items.Length)
                    return false;
                for (var i = 0; i < _items.Length; i++)
                {
                    if (_items[i] != other._items[i])
                        return false;
                }
                return true;
            }

            public int CompareTo(IntSequence other)
            {
                if (ReferenceEquals(this, other)) return 0;
                if (other is null) return 1;
                var minLen = Math.Min(_items.Length, other._items.Length);
                for (var i = 0; i < minLen; i++)
                {
                    var cmp = _items[i].CompareTo(other._items[i]);
                    if (cmp != 0) return cmp;
                }
                return _items.Length.CompareTo(other._items.Length);
            }

            public override bool Equals(object obj) => Equals(obj as IntSequence);
            public override int GetHashCode() => _hashCode;
        }

        private sealed class KStepEstimateKey : IEquatable<KStepEstimateKey>
        {
            public IntSequence[] Windows { get; }
            private readonly int _hashCode;

            public KStepEstimateKey(IntSequence[] windows)
            {
                Windows = windows;
                unchecked
                {
                    var hash = 17;
                    for (var i = 0; i < windows.Length; i++)
                        hash = hash * 31 + windows[i].GetHashCode();
                    _hashCode = hash;
                }
            }

            public bool Equals(KStepEstimateKey other)
            {
                if (ReferenceEquals(this, other)) return true;
                if (other is null || _hashCode != other._hashCode || Windows.Length != other.Windows.Length)
                    return false;
                for (var i = 0; i < Windows.Length; i++)
                {
                    if (!Windows[i].Equals(other.Windows[i]))
                        return false;
                }
                return true;
            }

            public override bool Equals(object obj) => Equals(obj as KStepEstimateKey);
            public override int GetHashCode() => _hashCode;
        }

        private static long PackPair(int first, int second) => ((long)first << 32) | (uint)second;
        private static int UnpackFirst(long pair) => (int)(pair >> 32);
        private static int UnpackSecond(long pair) => (int)(uint)pair;

        private static AutomatonModel BuildAutomatonModel(
            DeterministicFiniteAutomaton automaton,
            HashSet<AbstractEvent> unobservableEvents)
        {
            var unobs = unobservableEvents ?? new HashSet<AbstractEvent>();

            var states = automaton.States
                .Distinct()
                .OrderBy(s => s.ToString(), StringComparer.Ordinal)
                .ThenBy(s => s.IsMarked)
                .ToArray();

            var stateToIndex = new Dictionary<AbstractState, int>(states.Length);
            for (var i = 0; i < states.Length; i++)
                stateToIndex[states[i]] = i;

            var observableEvents = automaton.Events
                .Where(e => !unobs.Contains(e))
                .Distinct()
                .OrderBy(e => e.ToString(), StringComparer.Ordinal)
                .ThenBy(e => e.Controllability)
                .ToArray();

            var obsEventToIndex = new Dictionary<AbstractEvent, int>(observableEvents.Length);
            for (var i = 0; i < observableEvents.Length; i++)
                obsEventToIndex[observableEvents[i]] = i;

            var obsTransitions = new Dictionary<int, int>[observableEvents.Length];
            for (var i = 0; i < observableEvents.Length; i++)
                obsTransitions[i] = new Dictionary<int, int>();

            var unobsAdj = new List<int>[states.Length];

            foreach (var t in automaton.Transitions)
            {
                if (!stateToIndex.TryGetValue(t.Origin, out var originIdx) ||
                    !stateToIndex.TryGetValue(t.Destination, out var destIdx))
                    continue;

                if (unobs.Contains(t.Trigger))
                {
                    unobsAdj[originIdx] ??= new List<int>();
                    unobsAdj[originIdx].Add(destIdx);
                }
                else if (obsEventToIndex.TryGetValue(t.Trigger, out var evIdx))
                {
                    obsTransitions[evIdx][originIdx] = destIdx;
                }
            }

            // Compute UR(x) = reflexive-transitive closure under unobservable events for every state x.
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
                    if (nexts == null) continue;

                    foreach (var nxt in nexts)
                    {
                        if (!visited[nxt])
                        {
                            visited[nxt] = true;
                            queue.Enqueue(nxt);
                        }
                    }
                }

                foreach (var idx in reached)
                    visited[idx] = false;

                reached.Sort();
                ur[i] = reached.ToArray();
            }

            return new AutomatonModel(states, stateToIndex, observableEvents, obsTransitions, ur);
        }

        private static State CreateUniqueEstimatorState(string baseName, HashSet<string> usedNames)
        {
            var name = baseName;
            if (!usedNames.Add(name))
            {
                var suffix = 1;
                do
                {
                    name = $"{baseName}#{suffix++}";
                } while (!usedNames.Add(name));
            }
            return new State(name);
        }

        private static string FormatSingleEstimate(AbstractState[] states, int[] indices)
        {
            if (indices.Length == 0) return string.Empty;
            var sb = new StringBuilder();
            for (var i = 0; i < indices.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('(').Append(states[indices[i]]).Append(')');
            }
            return sb.ToString();
        }

        private static string FormatPairEstimate(AbstractState[] states, long[] pairs)
        {
            if (pairs.Length == 0) return string.Empty;
            var sb = new StringBuilder();
            for (var i = 0; i < pairs.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('(')
                  .Append(states[UnpackFirst(pairs[i])])
                  .Append(", ")
                  .Append(states[UnpackSecond(pairs[i])])
                  .Append(')');
            }
            return sb.ToString();
        }

        private static string FormatKStepEstimate(AbstractState[] states, IntSequence[] windows)
        {
            if (windows.Length == 0) return string.Empty;
            var sb = new StringBuilder();
            for (var i = 0; i < windows.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('(');
                var w = windows[i];
                for (var j = 0; j < w.Length; j++)
                {
                    if (j > 0) sb.Append(',');
                    sb.Append(states[w[j]]);
                }
                sb.Append(')');
            }
            return sb.ToString();
        }

        /// <summary>
        /// Creates a DFA (estimator) from a list of transitions and an explicit initial state.
        /// Works even when <paramref name="transitionsHistory"/> is empty (returns a single-state DFA).
        /// </summary>
        private static DeterministicFiniteAutomaton BuildAutomatonFromTransitions(
            IEnumerable<Transition> transitionsHistory,
            AbstractState initialState,
            string automatonName)
        {
            var transitions = transitionsHistory as Transition[] ?? transitionsHistory.ToArray();
            return new DeterministicFiniteAutomaton(transitions, initialState, automatonName);
        }

        /// <summary>
        /// Auxiliary BFS function for mapping pairs of states (used in ISO and IFSO).
        /// Initial estimate: {(x0, x) : x0 in X0, x in UR(x0)}.
        /// Next(M, sigma) = {(x0, y) : (x0, x) in M, y in UR(delta(x, sigma))}.
        /// </summary>
        private static (List<Transition> transitionsHistory,
                        List<long[]> mappingHistory,
                        AbstractState initialState)
            BfsPairMapping(AutomatonModel model)
        {
            var n = model.States.Length;
            var initialPairsSet = new HashSet<long>();
            for (var x0 = 0; x0 < n; x0++)
            {
                foreach (var x in model.UnobservableReach[x0])
                    initialPairsSet.Add(PackPair(x0, x));
            }

            var initialPairs = initialPairsSet.ToArray();
            Array.Sort(initialPairs);
            var initialKey = new LongArrayKey(initialPairs);

            var usedNames = new HashSet<string>(StringComparer.Ordinal);
            var stateByKey = new Dictionary<LongArrayKey, State>();
            var initialEstimatorState = CreateUniqueEstimatorState(
                FormatPairEstimate(model.States, initialPairs),
                usedNames);
            stateByKey[initialKey] = initialEstimatorState;

            var transitionsHistory = new List<Transition>();
            var mappingHistory = new List<long[]> { initialPairs };

            var queue = new Queue<LongArrayKey>();
            queue.Enqueue(initialKey);

            var nextPairsSet = new HashSet<long>();

            while (queue.Count > 0)
            {
                var currentKey = queue.Dequeue();
                var currentMapping = currentKey.Items;
                var currentState = stateByKey[currentKey];

                for (var evIdx = 0; evIdx < model.ObservableEvents.Length; evIdx++)
                {
                    var obsEvent = model.ObservableEvents[evIdx];
                    var obsTrans = model.ObsTransitions[evIdx];
                    if (obsTrans.Count == 0)
                        continue;

                    nextPairsSet.Clear();
                    for (var i = 0; i < currentMapping.Length; i++)
                    {
                        var pair = currentMapping[i];
                        var x0 = UnpackFirst(pair);
                        var x = UnpackSecond(pair);
                        if (!obsTrans.TryGetValue(x, out var nextX))
                            continue;

                        var reach = model.UnobservableReach[nextX];
                        for (var r = 0; r < reach.Length; r++)
                            nextPairsSet.Add(PackPair(x0, reach[r]));
                    }

                    if (nextPairsSet.Count == 0)
                        continue;

                    var nextPairs = nextPairsSet.ToArray();
                    Array.Sort(nextPairs);
                    var nextKey = new LongArrayKey(nextPairs);

                    if (!stateByKey.TryGetValue(nextKey, out var nextState))
                    {
                        nextState = CreateUniqueEstimatorState(
                            FormatPairEstimate(model.States, nextPairs),
                            usedNames);
                        stateByKey[nextKey] = nextState;
                        mappingHistory.Add(nextPairs);
                        queue.Enqueue(nextKey);
                    }

                    transitionsHistory.Add(new Transition(currentState, obsEvent, nextState));
                }
            }

            return (transitionsHistory, mappingHistory, initialEstimatorState);
        }

        /// <summary>
        /// Auxiliary BFS function for mapping individual states (used in CurrentStepOpacity).
        /// Initial estimate: UR(X0) = all states.
        /// Next(X, sigma) = UR({ delta(x, sigma) : x in X }).
        /// </summary>
        private static (List<Transition> transitionsHistory,
                        List<int[]> mappingHistory,
                        AbstractState initialState)
            BfsSingleStateMapping(AutomatonModel model)
        {
            var n = model.States.Length;
            var initialIndices = new int[n];
            for (var i = 0; i < n; i++)
                initialIndices[i] = i;

            var initialKey = new IntArrayKey(initialIndices);

            var usedNames = new HashSet<string>(StringComparer.Ordinal);
            var stateByKey = new Dictionary<IntArrayKey, State>();
            var initialEstimatorState = CreateUniqueEstimatorState(
                FormatSingleEstimate(model.States, initialIndices),
                usedNames);
            stateByKey[initialKey] = initialEstimatorState;

            var transitionsHistory = new List<Transition>();
            var mappingHistory = new List<int[]> { initialIndices };

            var queue = new Queue<IntArrayKey>();
            queue.Enqueue(initialKey);

            var inNext = new bool[n];
            var nextList = new List<int>();

            while (queue.Count > 0)
            {
                var currentKey = queue.Dequeue();
                var currentMapping = currentKey.Items;
                var currentState = stateByKey[currentKey];

                for (var evIdx = 0; evIdx < model.ObservableEvents.Length; evIdx++)
                {
                    var obsEvent = model.ObservableEvents[evIdx];
                    var obsTrans = model.ObsTransitions[evIdx];
                    if (obsTrans.Count == 0)
                        continue;

                    nextList.Clear();
                    for (var i = 0; i < currentMapping.Length; i++)
                    {
                        var x = currentMapping[i];
                        if (!obsTrans.TryGetValue(x, out var nextX))
                            continue;

                        var reach = model.UnobservableReach[nextX];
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

                    if (nextList.Count == 0)
                        continue;

                    foreach (var y in nextList)
                        inNext[y] = false;

                    nextList.Sort();
                    var nextIndices = nextList.ToArray();
                    var nextKey = new IntArrayKey(nextIndices);

                    if (!stateByKey.TryGetValue(nextKey, out var nextState))
                    {
                        nextState = CreateUniqueEstimatorState(
                            FormatSingleEstimate(model.States, nextIndices),
                            usedNames);
                        stateByKey[nextKey] = nextState;
                        mappingHistory.Add(nextIndices);
                        queue.Enqueue(nextKey);
                    }

                    transitionsHistory.Add(new Transition(currentState, obsEvent, nextState));
                }
            }

            return (transitionsHistory, mappingHistory, initialEstimatorState);
        }

        /// <summary>
        /// Auxiliary BFS function for mapping K-step windows of length k+1 (used in KStepsOpacity).
        /// Initial estimate: {(x, ..., x) : x in UR(X0)}.
        /// Next(E, sigma) = {(w1, ..., wk, y) : (w0, ..., wk) in E, y in UR(delta(UR(wk), sigma))}.
        /// </summary>
        private static (List<Transition> transitionsHistory,
                        List<IntSequence[]> mappingHistory,
                        AbstractState initialState)
            BfsKStepMapping(AutomatonModel model, int k)
        {
            var n = model.States.Length;
            var windowLen = k + 1;

            var initialWindows = new IntSequence[n];
            for (var x = 0; x < n; x++)
            {
                var arr = new int[windowLen];
                Array.Fill(arr, x);
                initialWindows[x] = new IntSequence(arr);
            }
            Array.Sort(initialWindows);

            var initialKey = new KStepEstimateKey(initialWindows);

            var usedNames = new HashSet<string>(StringComparer.Ordinal);
            var stateByKey = new Dictionary<KStepEstimateKey, State>();
            var initialEstimatorState = CreateUniqueEstimatorState(
                FormatKStepEstimate(model.States, initialWindows),
                usedNames);
            stateByKey[initialKey] = initialEstimatorState;

            var transitionsHistory = new List<Transition>();
            var mappingHistory = new List<IntSequence[]> { initialWindows };

            var queue = new Queue<KStepEstimateKey>();
            queue.Enqueue(initialKey);

            var nextWindowsSet = new HashSet<IntSequence>();

            while (queue.Count > 0)
            {
                var currentKey = queue.Dequeue();
                var currentMapping = currentKey.Windows;
                var currentState = stateByKey[currentKey];

                for (var evIdx = 0; evIdx < model.ObservableEvents.Length; evIdx++)
                {
                    var obsEvent = model.ObservableEvents[evIdx];
                    var obsTrans = model.ObsTransitions[evIdx];
                    if (obsTrans.Count == 0)
                        continue;

                    nextWindowsSet.Clear();
                    for (var i = 0; i < currentMapping.Length; i++)
                    {
                        var window = currentMapping[i];
                        var lastState = window[windowLen - 1];
                        // The system may still move unobservably from wk (within the same observation interval)
                        // before sigma: wk stays the state recorded for this interval.
                        var before = model.UnobservableReach[lastState];
                        for (var b = 0; b < before.Length; b++)
                        {
                            if (!obsTrans.TryGetValue(before[b], out var nextX))
                                continue;

                            var reach = model.UnobservableReach[nextX];
                            for (var r = 0; r < reach.Length; r++)
                                nextWindowsSet.Add(window.ShiftAndAppend(reach[r]));
                        }
                    }

                    if (nextWindowsSet.Count == 0)
                        continue;

                    var nextWindows = nextWindowsSet.ToArray();
                    Array.Sort(nextWindows);
                    var nextKey = new KStepEstimateKey(nextWindows);

                    if (!stateByKey.TryGetValue(nextKey, out var nextState))
                    {
                        nextState = CreateUniqueEstimatorState(
                            FormatKStepEstimate(model.States, nextWindows),
                            usedNames);
                        stateByKey[nextKey] = nextState;
                        mappingHistory.Add(nextWindows);
                        queue.Enqueue(nextKey);
                    }

                    transitionsHistory.Add(new Transition(currentState, obsEvent, nextState));
                }
            }

            return (transitionsHistory, mappingHistory, initialEstimatorState);
        }

        #endregion

        #region Initial State Opacity (ISO)

        /// <summary>
        /// Checks Initial State Opacity (ISO). Internally creates an estimator with pairs of states
        /// and then checks if, in all reachable pair-estimates, there is at least one non-secret possible initial state.
        /// </summary>
        /// <param name="automaton">Deterministic finite automaton.</param>
        /// <param name="unobservableEvents">Set of non-observable events.</param>
        /// <param name="secretStates">Set of secret states.</param>
        /// <param name="estimator">Returns the generated estimator (auxiliary DFA).</param>
        /// <returns>True if the system is opaque with respect to the initial state; false otherwise.</returns>
        public static bool InitialStateOpacity(
            DeterministicFiniteAutomaton automaton,
            HashSet<AbstractEvent> unobservableEvents,
            HashSet<AbstractState> secretStates,
            out DeterministicFiniteAutomaton estimator)
        {
            var model = BuildAutomatonModel(automaton, unobservableEvents);
            var (transitionsHistory, mappingHistory, initialState) = BfsPairMapping(model);

            estimator = BuildAutomatonFromTransitions(transitionsHistory, initialState, "ISOAutomaton");

            var isSecret = new bool[model.States.Length];
            if (secretStates != null)
            {
                for (var i = 0; i < model.States.Length; i++)
                    isSecret[i] = secretStates.Contains(model.States[i]);
            }

            // Not opaque iff some reachable nonempty pair-estimate M has {x0 : (x0, x) in M} subset of secretStates.
            foreach (var mapping in mappingHistory)
            {
                if (mapping.Length == 0)
                    continue;

                var allInitialSecret = true;
                for (var i = 0; i < mapping.Length; i++)
                {
                    if (!isSecret[UnpackFirst(mapping[i])])
                    {
                        allInitialSecret = false;
                        break;
                    }
                }

                if (allInitialSecret)
                    return false;
            }

            return true;
        }

        #endregion

        #region Initial-Final State Opacity (IFSO)

        /// <summary>
        /// Checks Initial-Final State Opacity (IFSO). Creates the same estimator of pairs (x0, x),
        /// and verifies that no reachable nonempty pair-estimate is entirely contained in the set of secret pairs.
        /// </summary>
        /// <param name="automaton">Deterministic finite automaton.</param>
        /// <param name="unobservableEvents">Set of non-observable events.</param>
        /// <param name="secretPairs">Set of secret (initial, final) state pairs.</param>
        /// <param name="estimator">Returns the generated estimator.</param>
        /// <returns>True if the system is opaque with respect to initial and final states; false otherwise.</returns>
        public static bool InitialFinalStateOpacity(
            DeterministicFiniteAutomaton automaton,
            HashSet<AbstractEvent> unobservableEvents,
            HashSet<(AbstractState initial, AbstractState final)> secretPairs,
            out DeterministicFiniteAutomaton estimator)
        {
            var model = BuildAutomatonModel(automaton, unobservableEvents);
            var (transitionsHistory, mappingHistory, initialState) = BfsPairMapping(model);

            estimator = BuildAutomatonFromTransitions(transitionsHistory, initialState, "IFSOAutomaton");

            var secretPairSet = new HashSet<long>();
            if (secretPairs != null)
            {
                foreach (var (initial, final) in secretPairs)
                {
                    if (model.StateToIndex.TryGetValue(initial, out var i0) &&
                        model.StateToIndex.TryGetValue(final, out var i1))
                    {
                        secretPairSet.Add(PackPair(i0, i1));
                    }
                }
            }

            // Not opaque iff some reachable nonempty pair-estimate M has M subset of secretPairs.
            foreach (var mapping in mappingHistory)
            {
                if (mapping.Length == 0)
                    continue;

                var allPairsSecret = true;
                for (var i = 0; i < mapping.Length; i++)
                {
                    if (!secretPairSet.Contains(mapping[i]))
                    {
                        allPairsSecret = false;
                        break;
                    }
                }

                if (allPairsSecret)
                    return false;
            }

            return true;
        }

        #endregion

        #region Current Step Opacity

        /// <summary>
        /// Checks Current Step Opacity,
        /// by building an estimator with simple state mappings.
        /// </summary>
        /// <param name="automaton">Deterministic finite automaton.</param>
        /// <param name="unobservableEvents">Set of non-observable events.</param>
        /// <param name="secretStates">Set of secret states.</param>
        /// <param name="estimator">Returns the generated estimator.</param>
        /// <returns>True if the system is opaque in the current step; false otherwise.</returns>
        public static bool CurrentStepOpacity(
            DeterministicFiniteAutomaton automaton,
            HashSet<AbstractEvent> unobservableEvents,
            HashSet<AbstractState> secretStates,
            out DeterministicFiniteAutomaton estimator)
        {
            var model = BuildAutomatonModel(automaton, unobservableEvents);
            var (transitionsHistory, mappingHistory, initialState) = BfsSingleStateMapping(model);

            estimator = BuildAutomatonFromTransitions(transitionsHistory, initialState, "CurrentStepAutomaton");

            var isSecret = new bool[model.States.Length];
            if (secretStates != null)
            {
                for (var i = 0; i < model.States.Length; i++)
                    isSecret[i] = secretStates.Contains(model.States[i]);
            }

            // Not opaque iff some reachable nonempty estimate X has X subset of secretStates.
            foreach (var mapping in mappingHistory)
            {
                if (mapping.Length == 0)
                    continue;

                var allSecret = true;
                for (var i = 0; i < mapping.Length; i++)
                {
                    if (!isSecret[mapping[i]])
                    {
                        allSecret = false;
                        break;
                    }
                }

                if (allSecret)
                    return false;
            }

            return true;
        }

        #endregion

        #region K-Steps Opacity

        /// <summary>
        /// Checks opacity considering K steps. Builds an estimator
        /// tracking windows of states of length <c>k+1</c> and checks that no delayed estimate
        /// within the K-step window is entirely contained in the secret set.
        /// </summary>
        /// <param name="automaton">Deterministic finite automaton.</param>
        /// <param name="unobservableEvents">Set of non-observable events.</param>
        /// <param name="secretStates">Set of secret states.</param>
        /// <param name="k">Number of steps to consider (K >= 0).</param>
        /// <param name="estimator">Returns the generated estimator.</param>
        /// <returns>True if the system is K-opaque; false otherwise.</returns>
        public static bool KStepsOpacity(
            DeterministicFiniteAutomaton automaton,
            HashSet<AbstractEvent> unobservableEvents,
            HashSet<AbstractState> secretStates,
            int k,
            out DeterministicFiniteAutomaton estimator)
        {
            if (k < 0)
                throw new ArgumentOutOfRangeException(nameof(k), "k cannot be negative.");

            // If k=0, reuse the CurrentStepOpacity logic
            if (k == 0)
                return CurrentStepOpacity(automaton, unobservableEvents, secretStates, out estimator);

            var model = BuildAutomatonModel(automaton, unobservableEvents);
            var (transitionsHistory, mappingHistory, initialState) = BfsKStepMapping(model, k);

            estimator = BuildAutomatonFromTransitions(transitionsHistory, initialState, "KStepsAutomaton");

            var isSecret = new bool[model.States.Length];
            if (secretStates != null)
            {
                for (var i = 0; i < model.States.Length; i++)
                    isSecret[i] = secretStates.Contains(model.States[i]);
            }

            // Not opaque iff some reachable nonempty estimate E and some position j in 0..k
            // has {w[j] : w in E} subset of secretStates.
            foreach (var mapping in mappingHistory)
            {
                if (mapping.Length == 0)
                    continue;

                for (var j = 0; j <= k; j++)
                {
                    var allSecretAtJ = true;
                    for (var i = 0; i < mapping.Length; i++)
                    {
                        if (!isSecret[mapping[i][j]])
                        {
                            allSecretAtJ = false;
                            break;
                        }
                    }

                    if (allSecretAtJ)
                        return false;
                }
            }

            return true;
        }

        #endregion
    }
}
