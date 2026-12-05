using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace UltraDES.Opacity
{
    /// <summary>
    /// Provides verification algorithms for opacity properties of partially observed discrete event systems:
    /// language-based opacity, initial-state opacity, initial-and-final-state opacity, current-step (current-state)
    /// opacity, and K-step opacity.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Opacity is an information-flow security property characterizing whether a passive intruder who knows the system
    /// model and observes only events in <c>Sigma_o = Sigma \ Sigma_uo</c> can ever deduce with certainty that a
    /// secret behavior or state occurred.
    /// </para>
    /// <para>
    /// State-based opacity methods construct a deterministic estimator automaton via breadth-first search over the
    /// observable alphabet and return it through an <c>out</c> parameter without mutating the input automaton.
    /// Overloads without an explicit <c>initialStates</c> parameter evaluate opacity from the singleton set
    /// <c>X0 = { automaton.InitialState }</c>; overloads accepting <c>initialStates</c> evaluate opacity with respect
    /// to an explicit nonempty set <c>X0 &lt;= Q</c> (passing <see cref="DeterministicFiniteAutomaton.States"/> treats
    /// every state as a possible initial state).
    /// </para>
    /// <para>
    /// References:
    /// A. Saboori and C. N. Hadjicostis, "Notions of security and opacity in discrete event systems",
    /// 46th IEEE CDC, 5056-5061, 2007. doi:10.1109/CDC.2007.4434515;
    /// A. Saboori and C. N. Hadjicostis, "Verification of K-Step Opacity and Analysis of Its Complexity",
    /// IEEE Transactions on Automation Science and Engineering 8(3), 549-559, 2011. doi:10.1109/TASE.2011.2106775;
    /// A. Saboori and C. N. Hadjicostis, "Verification of initial-state opacity in security applications of discrete event systems",
    /// Information Sciences 246, 115-132, 2013. doi:10.1016/j.ins.2013.05.033;
    /// F. Lin, "Opacity of discrete event systems and its applications",
    /// Automatica 47(3), 496-503, 2011. doi:10.1016/j.automatica.2011.01.002;
    /// Y.-C. Wu and S. Lafortune, "Comparative analysis of related notions of opacity in centralized and coordinated architectures",
    /// Discrete Event Dynamic Systems 23(3), 307-339, 2013. doi:10.1007/s10626-012-0145-z
    /// </para>
    /// </remarks>
    public static class OpacityAlgorithms
    {
        #region Projection and Language-Based Opacity

        /// <summary>
        /// Verifies language-based opacity (LBO): determines whether the natural projection of
        /// <paramref name="secretLanguage"/> is contained in the natural projection of
        /// <paramref name="nonSecretLanguage"/>, i.e., <c>P(L_s) &lt;= P(L_ns)</c>.
        /// </summary>
        /// <param name="secretLanguage">
        /// Regular expression defining the secret language <c>L_s</c>. Must not be <c>null</c>.
        /// </param>
        /// <param name="nonSecretLanguage">
        /// Regular expression defining the non-secret language <c>L_ns</c>. Must not be <c>null</c>.
        /// </param>
        /// <param name="unobservableEvents">
        /// Set of unobservable events <c>Sigma_uo</c> erased by the natural projection <c>P</c>, or <c>null</c> to
        /// treat all events as observable.
        /// </param>
        /// <returns>
        /// <c>true</c> if <c>P(L_s) &lt;= P(L_ns)</c> (including when <c>L_s</c> is empty); otherwise, <c>false</c>.
        /// </returns>
        /// <remarks>
        /// <para>
        /// <b>Algorithm:</b> Computes the projected regular expressions via
        /// <see cref="RegularExpression.Projection(HashSet{AbstractEvent})"/>, converts each to a minimized
        /// deterministic finite automaton (<see cref="RegularExpression.ToDFA"/> followed by
        /// <see cref="DeterministicFiniteAutomaton.Minimal"/>), and checks marked-language inclusion
        /// <c>L_m(G_s) &lt;= L_m(G_ns)</c> via breadth-first search over reachable state pairs <c>(q_s, q_ns)</c>
        /// (with <c>q_ns = null</c> representing a missing transition / dead state in <c>G_ns</c>). Returns
        /// <c>false</c> as soon as a reachable pair has <c>q_s</c> marked while <c>q_ns</c> is <c>null</c> or
        /// unmarked. Because this method operates on regular expressions rather than a system automaton, it does not
        /// take an initial-state set. None of the arguments are mutated.
        /// </para>
        /// <para>
        /// <b>Complexity:</b> Determinizing each projected regular expression via subset construction takes worst-case
        /// exponential time and space <c>O(2^|E_s|)</c> and <c>O(2^|E_ns|)</c> in the expression tree sizes
        /// <c>|E_s|</c> and <c>|E_ns|</c>, followed by DFA minimization. The subsequent product BFS inclusion test
        /// takes <c>O(|Q_s| * (|Q_ns| + 1) * |Sigma_o|)</c> time and
        /// <c>O(|Q_s| * (|Q_ns| + 1) + |delta_s| + |delta_ns|)</c> space, where <c>|Q_s|</c> and <c>|Q_ns|</c> are the
        /// state counts of the minimized projected DFAs and <c>|Sigma_o|</c> is the observable alphabet size.
        /// </para>
        /// <para>
        /// References: Lin (2011); Wu and Lafortune (2013).
        /// </para>
        /// </remarks>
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
        /// Verifies initial-state opacity (ISO) of <paramref name="automaton"/> starting from the singleton initial
        /// state set <c>X0 = { automaton.InitialState }</c>, and outputs the constructed initial-state estimator.
        /// </summary>
        /// <param name="automaton">
        /// Deterministic finite automaton <c>G</c> to verify. Must not be <c>null</c> and must have a non-<c>null</c>
        /// <see cref="DeterministicFiniteAutomaton.InitialState"/> and at least one state.
        /// </param>
        /// <param name="unobservableEvents">
        /// Set of unobservable events <c>Sigma_uo</c>, or <c>null</c> to treat all events as observable. Events not
        /// belonging to <paramref name="automaton"/> are ignored.
        /// </param>
        /// <param name="secretStates">
        /// Set of secret states <c>S</c>, or <c>null</c> to treat the secret set as empty (vacuously opaque).
        /// </param>
        /// <param name="estimator">
        /// When this method returns, receives a newly constructed <see cref="DeterministicFiniteAutomaton"/> named
        /// <c>"ISOAutomaton"</c> representing the pair-mapping estimator over observable events.
        /// </param>
        /// <returns>
        /// <c>true</c> if every reachable nonempty pair-estimate contains at least one pair whose initial component is
        /// not in <paramref name="secretStates"/>; otherwise, <c>false</c>.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="automaton"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="automaton"/> has no initial state or no states.
        /// </exception>
        /// <remarks>
        /// <para>
        /// Delegates to
        /// <see cref="InitialStateOpacity(DeterministicFiniteAutomaton, HashSet{AbstractEvent}, HashSet{AbstractState}, IEnumerable{AbstractState}, out DeterministicFiniteAutomaton)"/>
        /// with <c>X0 = { automaton.InitialState }</c>. Because <c>X0</c> is a singleton, the system is immediately
        /// non-opaque whenever <c>automaton.InitialState</c> is in <paramref name="secretStates"/> and vacuously
        /// opaque otherwise. For a non-trivial ISO check, call the overload accepting an explicit <c>initialStates</c>
        /// set <c>X0</c> containing both secret and non-secret states (or pass
        /// <see cref="DeterministicFiniteAutomaton.States"/> to allow any state to be initial).
        /// </para>
        /// <para>
        /// Reference: Saboori and Hadjicostis (2013).
        /// </para>
        /// </remarks>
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
        /// Verifies initial-state opacity (ISO) of <paramref name="automaton"/> with respect to an explicit nonempty
        /// set <paramref name="initialStates"/> (<c>X0</c>) of possible initial states, and outputs the constructed
        /// pair-mapping estimator.
        /// </summary>
        /// <param name="automaton">
        /// Deterministic finite automaton <c>G</c> to verify. Must not be <c>null</c>.
        /// </param>
        /// <param name="unobservableEvents">
        /// Set of unobservable events <c>Sigma_uo</c>, or <c>null</c> to treat all events as observable. Events not
        /// belonging to <paramref name="automaton"/> are ignored.
        /// </param>
        /// <param name="secretStates">
        /// Set of secret states <c>S</c>, or <c>null</c> to treat the secret set as empty (vacuously opaque). Secret
        /// states outside <paramref name="initialStates"/> do not affect the result.
        /// </param>
        /// <param name="initialStates">
        /// Nonempty sequence of possible initial states <c>X0</c>. Must not be <c>null</c>, empty, or contain
        /// <c>null</c>; every element must belong to <paramref name="automaton"/> (duplicates are ignored). Pass
        /// <see cref="DeterministicFiniteAutomaton.States"/> to treat every state as a possible initial state.
        /// </param>
        /// <param name="estimator">
        /// When this method returns, receives a newly constructed <see cref="DeterministicFiniteAutomaton"/> named
        /// <c>"ISOAutomaton"</c> whose states represent reachable sets of <c>(initial, current)</c> state pairs.
        /// </param>
        /// <returns>
        /// <c>true</c> if <paramref name="automaton"/> is initial-state opaque with respect to
        /// <paramref name="initialStates"/> and <paramref name="secretStates"/> (no reachable nonempty pair-estimate
        /// has all of its first components in <paramref name="secretStates"/>); otherwise, <c>false</c>.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="automaton"/> or <paramref name="initialStates"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="initialStates"/> is empty, contains a <c>null</c> state, or contains a state
        /// that does not belong to <paramref name="automaton"/>.
        /// </exception>
        /// <remarks>
        /// <para>
        /// <b>Algorithm:</b> Indexes all states and observable events of <paramref name="automaton"/> and precomputes
        /// the unobservable reach <c>UR(x)</c> (reflexive-transitive closure under <paramref name="unobservableEvents"/>)
        /// for every state via BFS. Next, constructs the initial-state pair-mapping estimator via BFS over observable
        /// events starting from <c>M_0 = { (x_0, x) : x_0 in X0, x in UR(x_0) }</c> with transitions
        /// <c>Next(M, sigma) = { (x_0, y) : (x_0, x) in M, y in UR(delta(x, sigma)) }</c> (omitted when empty). Each
        /// distinct pair-estimate is assigned a unique <see cref="State"/> labeled by its sorted <c>(x_0, x)</c> pairs
        /// (disambiguated with <c>#n</c> suffixes if formatted names collide). Finally, verifies that no reachable
        /// nonempty estimate <c>M</c> satisfies <c>{ x_0 : (x_0, x) in M } &lt;= S</c>. None of the inputs are mutated.
        /// </para>
        /// <para>
        /// <b>Complexity:</b> Precomputing <c>UR(x)</c> takes <c>O(|Q| * (|Q| + |delta_uo|))</c> time and
        /// <c>O(|Q|^2)</c> space. Because each pair-estimate is a subset of <c>X0 x Q</c>, there are up to
        /// <c>2^(|X0| * |Q|)</c> reachable estimator states in the worst case, giving
        /// <c>O(2^(|X0| * |Q|) * |X0| * |Q|^2 * |Sigma_o|)</c> worst-case time and
        /// <c>O(2^(|X0| * |Q|) * (|X0| * |Q| + |Sigma_o|))</c> space (plus final DFA indexing).
        /// </para>
        /// <para>
        /// Reference: A. Saboori and C. N. Hadjicostis, "Verification of initial-state opacity in security applications
        /// of discrete event systems", Information Sciences 246, 115-132, 2013. doi:10.1016/j.ins.2013.05.033
        /// </para>
        /// </remarks>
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
        /// Verifies initial-and-final-state opacity (IFSO) of <paramref name="automaton"/> starting from the singleton
        /// initial state set <c>X0 = { automaton.InitialState }</c>, and outputs the constructed pair-mapping
        /// estimator.
        /// </summary>
        /// <param name="automaton">
        /// Deterministic finite automaton <c>G</c> to verify. Must not be <c>null</c> and must have a non-<c>null</c>
        /// <see cref="DeterministicFiniteAutomaton.InitialState"/> and at least one state.
        /// </param>
        /// <param name="unobservableEvents">
        /// Set of unobservable events <c>Sigma_uo</c>, or <c>null</c> to treat all events as observable. Events not
        /// belonging to <paramref name="automaton"/> are ignored.
        /// </param>
        /// <param name="secretPairs">
        /// Set of secret <c>(initial, final)</c> state pairs, or <c>null</c> to treat the secret pair set as empty
        /// (vacuously opaque). Every tuple's <c>initial</c> (and <c>final</c> when <c>initial</c> belongs to
        /// <paramref name="automaton"/>) must be non-<c>null</c>; pairs referencing states outside
        /// <paramref name="automaton"/> are ignored.
        /// </param>
        /// <param name="estimator">
        /// When this method returns, receives a newly constructed <see cref="DeterministicFiniteAutomaton"/> named
        /// <c>"IFSOAutomaton"</c> representing the pair-mapping estimator over observable events.
        /// </param>
        /// <returns>
        /// <c>true</c> if no reachable nonempty pair-estimate is entirely contained in <paramref name="secretPairs"/>;
        /// otherwise, <c>false</c>.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="automaton"/> is <c>null</c>, or when <paramref name="secretPairs"/> contains a
        /// tuple with a <c>null</c> <c>initial</c> state (or a <c>null</c> <c>final</c> state paired with a valid
        /// <c>initial</c> state).
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="automaton"/> has no initial state or no states.
        /// </exception>
        /// <remarks>
        /// <para>
        /// Delegates to
        /// <see cref="InitialFinalStateOpacity(DeterministicFiniteAutomaton, HashSet{AbstractEvent}, HashSet{ValueTuple{AbstractState, AbstractState}}, IEnumerable{AbstractState}, out DeterministicFiniteAutomaton)"/>
        /// with <c>X0 = { automaton.InitialState }</c>. Because the initial component is fixed to
        /// <c>automaton.InitialState</c>, only ambiguity over the current (final) state can preserve opacity under
        /// this overload. For initial-state ambiguity as well, call the overload accepting an explicit
        /// <c>initialStates</c> set <c>X0</c> (or pass <see cref="DeterministicFiniteAutomaton.States"/>).
        /// </para>
        /// <para>
        /// References: Wu and Lafortune (2013); Saboori and Hadjicostis (2013).
        /// </para>
        /// </remarks>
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
        /// Verifies initial-and-final-state opacity (IFSO) of <paramref name="automaton"/> with respect to an explicit
        /// nonempty set <paramref name="initialStates"/> (<c>X0</c>) of possible initial states, and outputs the
        /// constructed pair-mapping estimator.
        /// </summary>
        /// <param name="automaton">
        /// Deterministic finite automaton <c>G</c> to verify. Must not be <c>null</c>.
        /// </param>
        /// <param name="unobservableEvents">
        /// Set of unobservable events <c>Sigma_uo</c>, or <c>null</c> to treat all events as observable. Events not
        /// belonging to <paramref name="automaton"/> are ignored.
        /// </param>
        /// <param name="secretPairs">
        /// Set of secret <c>(initial, final)</c> state pairs <c>S_p &lt;= Q x Q</c>, or <c>null</c> to treat the secret
        /// pair set as empty (vacuously opaque). Every tuple's <c>initial</c> (and <c>final</c> when <c>initial</c>
        /// belongs to <paramref name="automaton"/>) must be non-<c>null</c>; pairs referencing states outside
        /// <paramref name="automaton"/> are ignored.
        /// </param>
        /// <param name="initialStates">
        /// Nonempty sequence of possible initial states <c>X0</c>. Must not be <c>null</c>, empty, or contain
        /// <c>null</c>; every element must belong to <paramref name="automaton"/> (duplicates are ignored). Pass
        /// <see cref="DeterministicFiniteAutomaton.States"/> to treat every state as a possible initial state.
        /// </param>
        /// <param name="estimator">
        /// When this method returns, receives a newly constructed <see cref="DeterministicFiniteAutomaton"/> named
        /// <c>"IFSOAutomaton"</c> whose states represent reachable sets of <c>(initial, current)</c> state pairs.
        /// </param>
        /// <returns>
        /// <c>true</c> if <paramref name="automaton"/> is initial-and-final-state opaque (no reachable nonempty
        /// pair-estimate is a subset of <paramref name="secretPairs"/>); otherwise, <c>false</c>.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="automaton"/> or <paramref name="initialStates"/> is <c>null</c>, or when
        /// <paramref name="secretPairs"/> contains a tuple with a <c>null</c> <c>initial</c> state (or a <c>null</c>
        /// <c>final</c> state paired with a valid <c>initial</c> state).
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="initialStates"/> is empty, contains a <c>null</c> state, or contains a state
        /// that does not belong to <paramref name="automaton"/>.
        /// </exception>
        /// <remarks>
        /// <para>
        /// <b>Algorithm:</b> Precomputes unobservable reach <c>UR(x)</c> for every state and builds the pair-mapping
        /// estimator via BFS over observable events starting from
        /// <c>M_0 = { (x_0, x) : x_0 in X0, x in UR(x_0) }</c>, using transitions
        /// <c>Next(M, sigma) = { (x_0, y) : (x_0, x) in M, y in UR(delta(x, sigma)) }</c> (omitted when empty). Returns
        /// <c>false</c> if any reachable nonempty pair-estimate <c>M</c> satisfies <c>M &lt;= secretPairs</c>, and
        /// <c>true</c> otherwise. None of the inputs are mutated.
        /// </para>
        /// <para>
        /// <b>Complexity:</b> Precomputing <c>UR(x)</c> takes <c>O(|Q| * (|Q| + |delta_uo|))</c> time and
        /// <c>O(|Q|^2)</c> space. Because each pair-estimate is a subset of <c>X0 x Q</c>, there are up to
        /// <c>2^(|X0| * |Q|)</c> reachable estimator states in the worst case, giving
        /// <c>O(2^(|X0| * |Q|) * |X0| * |Q|^2 * |Sigma_o| + |secretPairs|)</c> worst-case time and
        /// <c>O(2^(|X0| * |Q|) * (|X0| * |Q| + |Sigma_o|) + |secretPairs|)</c> space (plus final DFA indexing).
        /// </para>
        /// <para>
        /// References: Y.-C. Wu and S. Lafortune, "Comparative analysis of related notions of opacity in centralized
        /// and coordinated architectures", Discrete Event Dynamic Systems 23(3), 307-339, 2013.
        /// doi:10.1007/s10626-012-0145-z; Saboori and Hadjicostis (2013).
        /// </para>
        /// </remarks>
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
        /// Verifies current-step (current-state) opacity (CSO) of <paramref name="automaton"/> starting from the
        /// singleton initial state set <c>X0 = { automaton.InitialState }</c>, and outputs the constructed
        /// current-state estimator.
        /// </summary>
        /// <param name="automaton">
        /// Deterministic finite automaton <c>G</c> to verify. Must not be <c>null</c> and must have a non-<c>null</c>
        /// <see cref="DeterministicFiniteAutomaton.InitialState"/> and at least one state.
        /// </param>
        /// <param name="unobservableEvents">
        /// Set of unobservable events <c>Sigma_uo</c>, or <c>null</c> to treat all events as observable. Events not
        /// belonging to <paramref name="automaton"/> are ignored.
        /// </param>
        /// <param name="secretStates">
        /// Set of secret states <c>S</c>, or <c>null</c> to treat the secret set as empty (vacuously opaque).
        /// </param>
        /// <param name="estimator">
        /// When this method returns, receives a newly constructed <see cref="DeterministicFiniteAutomaton"/> named
        /// <c>"CurrentStepAutomaton"</c> representing the observer (current-state estimator) over observable events.
        /// </param>
        /// <returns>
        /// <c>true</c> if every reachable nonempty current-state estimate contains at least one state not in
        /// <paramref name="secretStates"/>; otherwise, <c>false</c>.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="automaton"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="automaton"/> has no initial state or no states.
        /// </exception>
        /// <remarks>
        /// <para>
        /// Delegates to
        /// <see cref="CurrentStepOpacity(DeterministicFiniteAutomaton, HashSet{AbstractEvent}, HashSet{AbstractState}, IEnumerable{AbstractState}, out DeterministicFiniteAutomaton)"/>
        /// with <c>X0 = { automaton.InitialState }</c>. To verify current-state opacity over a larger set of possible
        /// initial states (or all states via <see cref="DeterministicFiniteAutomaton.States"/>), use that overload.
        /// </para>
        /// <para>
        /// References: Saboori and Hadjicostis (2007); Wu and Lafortune (2013).
        /// </para>
        /// </remarks>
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
        /// Verifies current-step (current-state) opacity (CSO) of <paramref name="automaton"/> with respect to an
        /// explicit nonempty set <paramref name="initialStates"/> (<c>X0</c>) of possible initial states, and outputs
        /// the constructed current-state estimator.
        /// </summary>
        /// <param name="automaton">
        /// Deterministic finite automaton <c>G</c> to verify. Must not be <c>null</c>.
        /// </param>
        /// <param name="unobservableEvents">
        /// Set of unobservable events <c>Sigma_uo</c>, or <c>null</c> to treat all events as observable. Events not
        /// belonging to <paramref name="automaton"/> are ignored.
        /// </param>
        /// <param name="secretStates">
        /// Set of secret states <c>S</c>, or <c>null</c> to treat the secret set as empty (vacuously opaque).
        /// </param>
        /// <param name="initialStates">
        /// Nonempty sequence of possible initial states <c>X0</c>. Must not be <c>null</c>, empty, or contain
        /// <c>null</c>; every element must belong to <paramref name="automaton"/> (duplicates are ignored). Pass
        /// <see cref="DeterministicFiniteAutomaton.States"/> to treat every state as a possible initial state.
        /// </param>
        /// <param name="estimator">
        /// When this method returns, receives a newly constructed <see cref="DeterministicFiniteAutomaton"/> named
        /// <c>"CurrentStepAutomaton"</c> representing the observer (subset construction with unobservable reach) over
        /// observable events.
        /// </param>
        /// <returns>
        /// <c>true</c> if <paramref name="automaton"/> is current-state opaque (no reachable nonempty state estimate is
        /// contained in <paramref name="secretStates"/>); otherwise, <c>false</c>.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="automaton"/> or <paramref name="initialStates"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="initialStates"/> is empty, contains a <c>null</c> state, or contains a state
        /// that does not belong to <paramref name="automaton"/>.
        /// </exception>
        /// <remarks>
        /// <para>
        /// <b>Algorithm:</b> Precomputes unobservable reach <c>UR(x)</c> for every state of <paramref name="automaton"/>
        /// and performs subset construction via BFS over observable events starting from <c>E_0 = UR(X0)</c>, with
        /// transitions <c>Next(E, sigma) = UR({ delta(x, sigma) : x in E })</c> (omitted when empty). Returns
        /// <c>false</c> if any reachable nonempty estimate <c>E</c> satisfies <c>E &lt;= secretStates</c>, and
        /// <c>true</c> otherwise. None of the inputs are mutated.
        /// </para>
        /// <para>
        /// <b>Complexity:</b> Precomputing <c>UR(x)</c> takes <c>O(|Q| * (|Q| + |delta_uo|))</c> time and
        /// <c>O(|Q|^2)</c> space. Subset construction explores up to <c>2^|Q| - 1</c> reachable estimates in the worst
        /// case, taking <c>O(2^|Q| * |Q|^2 * |Sigma_o|)</c> worst-case time and <c>O(2^|Q| * (|Q| + |Sigma_o|))</c>
        /// space (plus final DFA indexing).
        /// </para>
        /// <para>
        /// References: A. Saboori and C. N. Hadjicostis, "Notions of security and opacity in discrete event systems",
        /// 46th IEEE CDC, 5056-5061, 2007. doi:10.1109/CDC.2007.4434515; Wu and Lafortune (2013).
        /// </para>
        /// </remarks>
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
        /// Verifies K-step opacity of <paramref name="automaton"/> starting from the singleton initial state set
        /// <c>X0 = { automaton.InitialState }</c>, and outputs the constructed K-step estimator.
        /// </summary>
        /// <param name="automaton">
        /// Deterministic finite automaton <c>G</c> to verify. Must not be <c>null</c> and must have a non-<c>null</c>
        /// <see cref="DeterministicFiniteAutomaton.InitialState"/> and at least one state.
        /// </param>
        /// <param name="unobservableEvents">
        /// Set of unobservable events <c>Sigma_uo</c>, or <c>null</c> to treat all events as observable. Events not
        /// belonging to <paramref name="automaton"/> are ignored.
        /// </param>
        /// <param name="secretStates">
        /// Set of secret states <c>S</c>, or <c>null</c> to treat the secret set as empty (vacuously opaque).
        /// </param>
        /// <param name="k">
        /// Non-negative delay horizon <c>K &gt;= 0</c> (in number of observable events). When <c>0</c>, this reduces to
        /// current-step opacity.
        /// </param>
        /// <param name="estimator">
        /// When this method returns, receives a newly constructed <see cref="DeterministicFiniteAutomaton"/> named
        /// <c>"KStepsAutomaton"</c> when <paramref name="k"/> &gt; 0, or <c>"CurrentStepAutomaton"</c> when
        /// <paramref name="k"/> is 0.
        /// </param>
        /// <returns>
        /// <c>true</c> if <paramref name="automaton"/> is <paramref name="k"/>-step opaque from
        /// <c>{ automaton.InitialState }</c>; otherwise, <c>false</c>.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="k"/> is negative.
        /// </exception>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="automaton"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="automaton"/> has no initial state or no states.
        /// </exception>
        /// <remarks>
        /// <para>
        /// Delegates to
        /// <see cref="KStepsOpacity(DeterministicFiniteAutomaton, HashSet{AbstractEvent}, HashSet{AbstractState}, int, IEnumerable{AbstractState}, out DeterministicFiniteAutomaton)"/>
        /// with <c>X0 = { automaton.InitialState }</c>. When <paramref name="k"/> is <c>0</c>, that overload delegates
        /// directly to
        /// <see cref="CurrentStepOpacity(DeterministicFiniteAutomaton, HashSet{AbstractEvent}, HashSet{AbstractState}, IEnumerable{AbstractState}, out DeterministicFiniteAutomaton)"/>.
        /// </para>
        /// <para>
        /// Reference: Saboori and Hadjicostis (2011).
        /// </para>
        /// </remarks>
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
        /// Verifies K-step opacity of <paramref name="automaton"/> with respect to an explicit nonempty set
        /// <paramref name="initialStates"/> (<c>X0</c>) of possible initial states, and outputs the constructed
        /// K-step sliding-window estimator.
        /// </summary>
        /// <param name="automaton">
        /// Deterministic finite automaton <c>G</c> to verify. Must not be <c>null</c>.
        /// </param>
        /// <param name="unobservableEvents">
        /// Set of unobservable events <c>Sigma_uo</c>, or <c>null</c> to treat all events as observable. Events not
        /// belonging to <paramref name="automaton"/> are ignored.
        /// </param>
        /// <param name="secretStates">
        /// Set of secret states <c>S</c>, or <c>null</c> to treat the secret set as empty (vacuously opaque).
        /// </param>
        /// <param name="k">
        /// Non-negative delay horizon <c>K &gt;= 0</c> (in number of observable events). When <c>0</c>, delegates to
        /// <see cref="CurrentStepOpacity(DeterministicFiniteAutomaton, HashSet{AbstractEvent}, HashSet{AbstractState}, IEnumerable{AbstractState}, out DeterministicFiniteAutomaton)"/>.
        /// </param>
        /// <param name="initialStates">
        /// Nonempty sequence of possible initial states <c>X0</c>. Must not be <c>null</c>, empty, or contain
        /// <c>null</c>; every element must belong to <paramref name="automaton"/> (duplicates are ignored). Pass
        /// <see cref="DeterministicFiniteAutomaton.States"/> to treat every state as a possible initial state.
        /// </param>
        /// <param name="estimator">
        /// When this method returns, receives a newly constructed <see cref="DeterministicFiniteAutomaton"/> named
        /// <c>"KStepsAutomaton"</c> when <paramref name="k"/> &gt; 0 (with states representing sets of
        /// <c>(k + 1)</c>-state trajectory windows), or <c>"CurrentStepAutomaton"</c> when <paramref name="k"/> is 0.
        /// </param>
        /// <returns>
        /// <c>true</c> if <paramref name="automaton"/> is <paramref name="k"/>-step opaque (for every reachable
        /// nonempty window-estimate <c>E</c> and every delay position <c>j in {0, ..., k}</c>, at least one window in
        /// <c>E</c> has a non-secret state at index <c>j</c>); otherwise, <c>false</c>.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="k"/> is negative.
        /// </exception>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="automaton"/> or <paramref name="initialStates"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="initialStates"/> is empty, contains a <c>null</c> state, or contains a state
        /// that does not belong to <paramref name="automaton"/>.
        /// </exception>
        /// <remarks>
        /// <para>
        /// <b>Algorithm:</b> When <paramref name="k"/> is <c>0</c>, delegates to
        /// <see cref="CurrentStepOpacity(DeterministicFiniteAutomaton, HashSet{AbstractEvent}, HashSet{AbstractState}, IEnumerable{AbstractState}, out DeterministicFiniteAutomaton)"/>.
        /// For <paramref name="k"/> &gt; 0, precomputes unobservable reach <c>UR(x)</c> for every state and builds a
        /// sliding-window estimator via BFS over observable events whose states are sets of <c>(k + 1)</c>-tuples
        /// <c>(w_0, ..., w_k)</c>:
        /// </para>
        /// <list type="bullet">
        ///   <item><description>Initial estimate: <c>E_0 = { (x, ..., x) : x in UR(X0) }</c>.</description></item>
        ///   <item><description>Transition on <c>sigma in Sigma_o</c>: <c>Next(E, sigma) = { (w_1, ..., w_k, y) : (w_0, ..., w_k) in E, b in UR(w_k), y in UR(delta(b, sigma)) }</c> (omitted when empty), allowing unobservable moves from <c>w_k</c> before <c>sigma</c> while keeping <c>w_k</c> as the state recorded for that observation interval.</description></item>
        /// </list>
        /// <para>
        /// Returns <c>false</c> if any reachable nonempty estimate <c>E</c> and delay index <c>j in 0..k</c> satisfy
        /// <c>{ w[j] : w in E } &lt;= secretStates</c>, and <c>true</c> otherwise. None of the inputs are mutated.
        /// </para>
        /// <para>
        /// <b>Complexity:</b> For <paramref name="k"/> == 0, complexity matches
        /// <see cref="CurrentStepOpacity(DeterministicFiniteAutomaton, HashSet{AbstractEvent}, HashSet{AbstractState}, IEnumerable{AbstractState}, out DeterministicFiniteAutomaton)"/>.
        /// For <paramref name="k"/> &gt; 0, unlike the <c>O(|Q| * (|Sigma_o| + 1)^k * 2^|Q|)</c> delayed-state
        /// constructions of Saboori and Hadjicostis (2011), this implementation tracks explicit sets of
        /// <c>(k + 1)</c>-state windows from <c>Q^(k + 1)</c>, yielding a theoretical worst-case bound of up to
        /// <c>2^(|Q|^(k + 1))</c> estimator states (and <c>O(|E| * |Q|^2 * |Sigma_o|)</c> work per expanded estimate
        /// <c>E</c>), though in practice only reachable synchronized windows are explored.
        /// </para>
        /// <para>
        /// Reference: A. Saboori and C. N. Hadjicostis, "Verification of K-Step Opacity and Analysis of Its
        /// Complexity", IEEE Transactions on Automation Science and Engineering 8(3), 549-559, 2011.
        /// doi:10.1109/TASE.2011.2106775
        /// </para>
        /// </remarks>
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
