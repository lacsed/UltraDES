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
        /// Because this method operates on regular expressions rather than an automaton, it has no initial state.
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

        private static AbstractState[] GetDefaultInitialStates(DeterministicFiniteAutomaton automaton)
        {
            if (automaton == null)
                throw new ArgumentNullException(nameof(automaton));

            var initialState = automaton.InitialState;
            if (initialState == null || !automaton.States.Any())
                throw new ArgumentException("The automaton has no initial state.", nameof(automaton));

            return new[] { initialState };
        }

        private static int[] ResolveInitialStateIndices(
            AutomatonModel model,
            IEnumerable<AbstractState> initialStates)
        {
            if (initialStates == null)
                throw new ArgumentNullException(nameof(initialStates), "The set of initial states cannot be null.");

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

        /// <summary>
        /// Auxiliary BFS function for mapping pairs of states (used in ISO and IFSO).
        /// Initial estimate: {(x0, x) : x0 in X0, x in UR(x0)}.
        /// Next(M, sigma) = {(x0, y) : (x0, x) in M, y in UR(delta(x, sigma))}.
        /// </summary>
        private static (List<Transition> transitionsHistory,
                        List<long[]> mappingHistory,
                        AbstractState initialState)
            BfsPairMapping(AutomatonModel model, int[] initialStateIndices)
        {
            var initialPairsSet = new HashSet<long>();
            foreach (var x0 in initialStateIndices)
            {
                var reach = model.UnobservableReach[x0];
                for (var r = 0; r < reach.Length; r++)
                    initialPairsSet.Add(PackPair(x0, reach[r]));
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
        /// Initial estimate: UR(X0).
        /// Next(X, sigma) = UR({ delta(x, sigma) : x in X }).
        /// </summary>
        private static (List<Transition> transitionsHistory,
                        List<int[]> mappingHistory,
                        AbstractState initialState)
            BfsSingleStateMapping(AutomatonModel model, int[] initialStateIndices)
        {
            var n = model.States.Length;
            var inNext = new bool[n];
            var nextList = new List<int>();

            foreach (var x0 in initialStateIndices)
            {
                var reach = model.UnobservableReach[x0];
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

            foreach (var y in nextList)
                inNext[y] = false;

            nextList.Sort();
            var initialIndices = nextList.ToArray();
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
            BfsKStepMapping(AutomatonModel model, int k, int[] initialStateIndices)
        {
            var windowLen = k + 1;

            var initialReachSet = new HashSet<int>();
            foreach (var x0 in initialStateIndices)
            {
                var reach = model.UnobservableReach[x0];
                for (var r = 0; r < reach.Length; r++)
                    initialReachSet.Add(reach[r]);
            }

            var initialReach = initialReachSet.ToArray();
            Array.Sort(initialReach);

            var initialWindows = new IntSequence[initialReach.Length];
            for (var i = 0; i < initialReach.Length; i++)
            {
                var arr = new int[windowLen];
                Array.Fill(arr, initialReach[i]);
                initialWindows[i] = new IntSequence(arr);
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
        /// Checks Initial State Opacity (ISO) starting from the automaton's initial state
        /// (<c>X0 = { automaton.InitialState }</c>). Internally creates an estimator with pairs of states
        /// and verifies that, in every reachable nonempty pair-estimate, there is at least one non-secret
        /// possible initial state.
        /// </summary>
        /// <remarks>
        /// Following Saboori &amp; Hadjicostis (2013, "Verification of initial-state opacity in security applications of DES"),
        /// initial-state opacity is defined over a set <c>X0</c> of possible initial states with secret set <c>S &lt;= X0</c>.
        /// With the default singleton <c>X0 = { automaton.InitialState }</c>, if the initial state is secret the system is
        /// never initial-state opaque (because the only possible initial state is secret). For a meaningful ISO check,
        /// use the overload accepting an explicit <c>initialStates</c> set <c>X0</c> containing both secret and non-secret
        /// initial states (or pass <c>automaton.States</c> to reproduce the previous behaviour where every state may be initial).
        /// </remarks>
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
            return InitialStateOpacity(
                automaton,
                unobservableEvents,
                secretStates,
                GetDefaultInitialStates(automaton),
                out estimator);
        }

        /// <summary>
        /// Checks Initial State Opacity (ISO) with respect to an explicit set <paramref name="initialStates"/>
        /// (<c>X0</c>) of possible initial states. Internally creates an estimator with pairs of states
        /// <c>(x0, x)</c> starting from <c>{ (x0, x) : x0 in X0, x in UR(x0) }</c>, and verifies that no
        /// reachable nonempty pair-estimate has all of its first components contained in <paramref name="secretStates"/>.
        /// </summary>
        /// <remarks>
        /// Following Saboori &amp; Hadjicostis (2013, "Verification of initial-state opacity in security applications of DES"),
        /// initial-state opacity is defined over a set <c>X0</c> of possible initial states with secret set <c>S &lt;= X0</c>
        /// (secret states outside <c>X0</c> do not affect the result). For a meaningful ISO check, provide an explicit
        /// <c>X0</c> containing both secret and non-secret initial states; pass <c>automaton.States</c> to reproduce
        /// the previous behaviour where every state may be initial.
        /// </remarks>
        /// <param name="automaton">Deterministic finite automaton.</param>
        /// <param name="unobservableEvents">Set of non-observable events.</param>
        /// <param name="secretStates">Set of secret states.</param>
        /// <param name="initialStates">Nonempty set <c>X0</c> of possible initial states (all must belong to <paramref name="automaton"/>; duplicates are ignored). Pass <c>automaton.States</c> to treat every state as a possible initial state.</param>
        /// <param name="estimator">Returns the generated estimator (auxiliary DFA).</param>
        /// <returns>True if the system is opaque with respect to the initial state; false otherwise.</returns>
        public static bool InitialStateOpacity(
            DeterministicFiniteAutomaton automaton,
            HashSet<AbstractEvent> unobservableEvents,
            HashSet<AbstractState> secretStates,
            IEnumerable<AbstractState> initialStates,
            out DeterministicFiniteAutomaton estimator)
        {
            if (automaton == null)
                throw new ArgumentNullException(nameof(automaton));

            var model = BuildAutomatonModel(automaton, unobservableEvents);
            var initialStateIndices = ResolveInitialStateIndices(model, initialStates);
            var (transitionsHistory, mappingHistory, initialState) = BfsPairMapping(model, initialStateIndices);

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
        /// Checks Initial-Final State Opacity (IFSO) starting from the automaton's initial state
        /// (<c>X0 = { automaton.InitialState }</c>). Creates an estimator of pairs <c>(x0, x)</c> and verifies
        /// that no reachable nonempty pair-estimate is entirely contained in <paramref name="secretPairs"/>.
        /// </summary>
        /// <remarks>
        /// As in initial-state opacity (Saboori &amp; Hadjicostis, 2013, "Verification of initial-state opacity in security
        /// applications of DES"), initial-final state opacity is defined over a set <c>X0</c> of possible initial states.
        /// With the default singleton <c>X0 = { automaton.InitialState }</c>, the initial component is uniquely fixed to
        /// <c>automaton.InitialState</c> (so a secret initial state removes initial-state ambiguity). For a meaningful
        /// IFSO check, use the overload accepting an explicit <c>initialStates</c> set <c>X0</c> containing secret and
        /// non-secret initial states (or pass <c>automaton.States</c> to reproduce the previous behaviour where every
        /// state may be initial).
        /// </remarks>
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
            return InitialFinalStateOpacity(
                automaton,
                unobservableEvents,
                secretPairs,
                GetDefaultInitialStates(automaton),
                out estimator);
        }

        /// <summary>
        /// Checks Initial-Final State Opacity (IFSO) with respect to an explicit set <paramref name="initialStates"/>
        /// (<c>X0</c>) of possible initial states. Creates an estimator of pairs <c>(x0, x)</c> starting from
        /// <c>{ (x0, x) : x0 in X0, x in UR(x0) }</c>, and verifies that no reachable nonempty pair-estimate is
        /// entirely contained in <paramref name="secretPairs"/>.
        /// </summary>
        /// <remarks>
        /// As in initial-state opacity (Saboori &amp; Hadjicostis, 2013, "Verification of initial-state opacity in security
        /// applications of DES"), initial-final state opacity is defined over a set <c>X0</c> of possible initial states.
        /// For a meaningful IFSO check, provide an explicit <c>X0</c> containing both secret and non-secret initial states;
        /// pass <c>automaton.States</c> to reproduce the previous behaviour where every state may be initial.
        /// </remarks>
        /// <param name="automaton">Deterministic finite automaton.</param>
        /// <param name="unobservableEvents">Set of non-observable events.</param>
        /// <param name="secretPairs">Set of secret (initial, final) state pairs.</param>
        /// <param name="initialStates">Nonempty set <c>X0</c> of possible initial states (all must belong to <paramref name="automaton"/>; duplicates are ignored). Pass <c>automaton.States</c> to treat every state as a possible initial state.</param>
        /// <param name="estimator">Returns the generated estimator.</param>
        /// <returns>True if the system is opaque with respect to initial and final states; false otherwise.</returns>
        public static bool InitialFinalStateOpacity(
            DeterministicFiniteAutomaton automaton,
            HashSet<AbstractEvent> unobservableEvents,
            HashSet<(AbstractState initial, AbstractState final)> secretPairs,
            IEnumerable<AbstractState> initialStates,
            out DeterministicFiniteAutomaton estimator)
        {
            if (automaton == null)
                throw new ArgumentNullException(nameof(automaton));

            var model = BuildAutomatonModel(automaton, unobservableEvents);
            var initialStateIndices = ResolveInitialStateIndices(model, initialStates);
            var (transitionsHistory, mappingHistory, initialState) = BfsPairMapping(model, initialStateIndices);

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
        /// Checks Current Step Opacity (CSO) starting from the automaton's initial state
        /// (<c>X0 = { automaton.InitialState }</c>), by building an estimator starting from <c>UR(X0)</c>
        /// and checking that no reachable nonempty estimate is contained in <paramref name="secretStates"/>.
        /// </summary>
        /// <remarks>
        /// To check opacity over an explicit set <c>X0</c> of possible initial states (or to reproduce the previous
        /// behaviour where every state may be initial by passing <c>automaton.States</c>), use the overload accepting
        /// <c>initialStates</c>.
        /// </remarks>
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
            return CurrentStepOpacity(
                automaton,
                unobservableEvents,
                secretStates,
                GetDefaultInitialStates(automaton),
                out estimator);
        }

        /// <summary>
        /// Checks Current Step Opacity (CSO) with respect to an explicit set <paramref name="initialStates"/>
        /// (<c>X0</c>) of possible initial states, by building an estimator starting from <c>UR(X0)</c> and
        /// checking that no reachable nonempty estimate is contained in <paramref name="secretStates"/>.
        /// </summary>
        /// <remarks>
        /// Pass <c>automaton.States</c> as <paramref name="initialStates"/> to reproduce the previous behaviour
        /// where every state may be initial.
        /// </remarks>
        /// <param name="automaton">Deterministic finite automaton.</param>
        /// <param name="unobservableEvents">Set of non-observable events.</param>
        /// <param name="secretStates">Set of secret states.</param>
        /// <param name="initialStates">Nonempty set <c>X0</c> of possible initial states (all must belong to <paramref name="automaton"/>; duplicates are ignored). Pass <c>automaton.States</c> to treat every state as a possible initial state.</param>
        /// <param name="estimator">Returns the generated estimator.</param>
        /// <returns>True if the system is opaque in the current step; false otherwise.</returns>
        public static bool CurrentStepOpacity(
            DeterministicFiniteAutomaton automaton,
            HashSet<AbstractEvent> unobservableEvents,
            HashSet<AbstractState> secretStates,
            IEnumerable<AbstractState> initialStates,
            out DeterministicFiniteAutomaton estimator)
        {
            if (automaton == null)
                throw new ArgumentNullException(nameof(automaton));

            var model = BuildAutomatonModel(automaton, unobservableEvents);
            var initialStateIndices = ResolveInitialStateIndices(model, initialStates);
            var (transitionsHistory, mappingHistory, initialState) = BfsSingleStateMapping(model, initialStateIndices);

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
        /// Checks opacity considering K steps starting from the automaton's initial state
        /// (<c>X0 = { automaton.InitialState }</c>). Builds an estimator tracking windows of states of length
        /// <c>k+1</c> starting from <c>{ (x, ..., x) : x in UR(X0) }</c>, and checks that no delayed estimate
        /// within the K-step window is entirely contained in <paramref name="secretStates"/>.
        /// </summary>
        /// <remarks>
        /// When <paramref name="k"/> is 0, this method delegates to <see cref="CurrentStepOpacity(DeterministicFiniteAutomaton, HashSet{AbstractEvent}, HashSet{AbstractState}, IEnumerable{AbstractState}, out DeterministicFiniteAutomaton)"/>.
        /// To check opacity over an explicit set <c>X0</c> of possible initial states (or to reproduce the previous
        /// behaviour where every state may be initial by passing <c>automaton.States</c>), use the overload accepting
        /// <c>initialStates</c>.
        /// </remarks>
        /// <param name="automaton">Deterministic finite automaton.</param>
        /// <param name="unobservableEvents">Set of non-observable events.</param>
        /// <param name="secretStates">Set of secret states.</param>
        /// <param name="k">Number of steps to consider (K &gt;= 0).</param>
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

            return KStepsOpacity(
                automaton,
                unobservableEvents,
                secretStates,
                k,
                GetDefaultInitialStates(automaton),
                out estimator);
        }

        /// <summary>
        /// Checks opacity considering K steps with respect to an explicit set <paramref name="initialStates"/>
        /// (<c>X0</c>) of possible initial states. Builds an estimator tracking windows of states of length
        /// <c>k+1</c> starting from <c>{ (x, ..., x) : x in UR(X0) }</c>, and checks that no delayed estimate
        /// within the K-step window is entirely contained in <paramref name="secretStates"/>.
        /// </summary>
        /// <remarks>
        /// When <paramref name="k"/> is 0, this method delegates to <see cref="CurrentStepOpacity(DeterministicFiniteAutomaton, HashSet{AbstractEvent}, HashSet{AbstractState}, IEnumerable{AbstractState}, out DeterministicFiniteAutomaton)"/>
        /// with the same <paramref name="initialStates"/>. Pass <c>automaton.States</c> as <paramref name="initialStates"/>
        /// to reproduce the previous behaviour where every state may be initial.
        /// </remarks>
        /// <param name="automaton">Deterministic finite automaton.</param>
        /// <param name="unobservableEvents">Set of non-observable events.</param>
        /// <param name="secretStates">Set of secret states.</param>
        /// <param name="k">Number of steps to consider (K &gt;= 0).</param>
        /// <param name="initialStates">Nonempty set <c>X0</c> of possible initial states (all must belong to <paramref name="automaton"/>; duplicates are ignored). Pass <c>automaton.States</c> to treat every state as a possible initial state.</param>
        /// <param name="estimator">Returns the generated estimator.</param>
        /// <returns>True if the system is K-opaque; false otherwise.</returns>
        public static bool KStepsOpacity(
            DeterministicFiniteAutomaton automaton,
            HashSet<AbstractEvent> unobservableEvents,
            HashSet<AbstractState> secretStates,
            int k,
            IEnumerable<AbstractState> initialStates,
            out DeterministicFiniteAutomaton estimator)
        {
            if (k < 0)
                throw new ArgumentOutOfRangeException(nameof(k), "k cannot be negative.");

            // If k=0, reuse the CurrentStepOpacity logic
            if (k == 0)
                return CurrentStepOpacity(automaton, unobservableEvents, secretStates, initialStates, out estimator);

            if (automaton == null)
                throw new ArgumentNullException(nameof(automaton));

            var model = BuildAutomatonModel(automaton, unobservableEvents);
            var initialStateIndices = ResolveInitialStateIndices(model, initialStates);
            var (transitionsHistory, mappingHistory, initialState) = BfsKStepMapping(model, k, initialStateIndices);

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
