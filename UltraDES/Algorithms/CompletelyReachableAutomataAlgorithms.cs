using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES;

/// <summary>
/// Result of deciding complete reachability of a deterministic finite automaton.
/// </summary>
/// <remarks>
/// A complete deterministic finite automaton <c>A = (Q, Sigma, delta)</c> is completely reachable if every
/// nonempty subset <c>S</c> of <c>Q</c> is the image <c>delta(Q, w)</c> of some word <c>w</c>.
/// Computed by the polynomial-time reduction-graph algorithm of Ferens and Szykuła (ICALP 2023; arXiv:2208.05956).
/// </remarks>
public sealed class CompleteReachabilityResult
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CompleteReachabilityResult"/> class.
    /// </summary>
    /// <param name="isCompletelyReachable">Whether every nonempty state subset is reachable from <c>Q</c>.</param>
    /// <param name="isComplete">Whether the input automaton has a completely defined transition function.</param>
    /// <param name="stateCount">The number of states in the automaton.</param>
    /// <param name="alphabetSize">The number of events in the automaton alphabet.</param>
    /// <param name="witnessUnreachableSubset">A maximal unreachable witness subset when not completely reachable, or empty.</param>
    /// <param name="maximalWitnesses">All maximal witness subsets discovered when the reduction graph stalls.</param>
    /// <param name="reductionBlocks">The final partition of states in the reduction graph.</param>
    /// <param name="reductionUpdates">The number of reduction-graph edge/contraction updates performed.</param>
    public CompleteReachabilityResult(
        bool isCompletelyReachable,
        bool isComplete,
        int stateCount,
        int alphabetSize,
        IReadOnlyList<AbstractState> witnessUnreachableSubset,
        IReadOnlyList<IReadOnlyList<AbstractState>> maximalWitnesses,
        IReadOnlyList<IReadOnlyList<AbstractState>> reductionBlocks,
        int reductionUpdates)
    {
        IsCompletelyReachable = isCompletelyReachable;
        IsComplete = isComplete;
        StateCount = stateCount;
        AlphabetSize = alphabetSize;
        WitnessUnreachableSubset = witnessUnreachableSubset ?? Array.Empty<AbstractState>();
        MaximalWitnesses = maximalWitnesses ?? Array.Empty<IReadOnlyList<AbstractState>>();
        ReductionBlocks = reductionBlocks ?? Array.Empty<IReadOnlyList<AbstractState>>();
        ReductionUpdates = reductionUpdates;
    }

    /// <summary>Gets a value indicating whether every nonempty subset of states is reachable from all states.</summary>
    public bool IsCompletelyReachable { get; }

    /// <summary>Gets a value indicating whether the input automaton is complete.</summary>
    public bool IsComplete { get; }

    /// <summary>Gets the number of states in the analyzed automaton.</summary>
    public int StateCount { get; }

    /// <summary>Gets the number of events in the analyzed automaton alphabet.</summary>
    public int AlphabetSize { get; }

    /// <summary>
    /// Gets a maximal unreachable witness subset <c>W</c> when the automaton is complete but not completely reachable;
    /// otherwise an empty list.
    /// </summary>
    public IReadOnlyList<AbstractState> WitnessUnreachableSubset { get; }

    /// <summary>
    /// Gets all maximal unreachable witness subsets corresponding to minimal leaves of the final reduction graph.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<AbstractState>> MaximalWitnesses { get; }

    /// <summary>
    /// Gets the final vertex blocks of the reduction graph. A completely reachable automaton collapses to a single block containing all states.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<AbstractState>> ReductionBlocks { get; }

    /// <summary>Gets the number of reduction-graph updates performed (at most <c>2n - 2</c>).</summary>
    public int ReductionUpdates { get; }
}

/// <summary>
/// Result of searching for a word <c>w</c> such that <c>delta(Q, w) = S</c> for a target state subset <c>S</c>.
/// </summary>
public sealed class SubsetWordResult
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SubsetWordResult"/> class.
    /// </summary>
    /// <param name="isReachable">Whether a word reaching <paramref name="targetSubset"/> was found.</param>
    /// <param name="word">The constructed word, or an empty list if unreachable or if <c>S = Q</c>.</param>
    /// <param name="targetSubset">The requested target subset.</param>
    /// <param name="reachedSubset">The image <c>delta(Q, word)</c> when reachable, or empty when unreachable.</param>
    /// <param name="quadraticUpperBound">The Ferens–Szykuła quadratic upper bound <c>2n(n - |S|)</c>.</param>
    public SubsetWordResult(
        bool isReachable,
        IReadOnlyList<AbstractEvent> word,
        IReadOnlyList<AbstractState> targetSubset,
        IReadOnlyList<AbstractState> reachedSubset,
        int quadraticUpperBound)
    {
        IsReachable = isReachable;
        Word = word ?? Array.Empty<AbstractEvent>();
        TargetSubset = targetSubset ?? Array.Empty<AbstractState>();
        ReachedSubset = reachedSubset ?? Array.Empty<AbstractState>();
        QuadraticUpperBound = quadraticUpperBound;
    }

    /// <summary>Gets a value indicating whether the target subset is reachable as <c>delta(Q, w)</c>.</summary>
    public bool IsReachable { get; }

    /// <summary>Gets the constructed word <c>w</c> satisfying <c>delta(Q, w) = TargetSubset</c>.</summary>
    public IReadOnlyList<AbstractEvent> Word { get; }

    /// <summary>Gets the requested target subset of states.</summary>
    public IReadOnlyList<AbstractState> TargetSubset { get; }

    /// <summary>Gets the state subset reached by applying <see cref="Word"/> to all states.</summary>
    public IReadOnlyList<AbstractState> ReachedSubset { get; }

    /// <summary>
    /// Gets the quadratic length upper bound <c>2n(n - |S|)</c> guaranteed for completely reachable automata.
    /// </summary>
    public int QuadraticUpperBound { get; }
}

/// <summary>
/// Result of testing synchronizability and computing a reset (synchronizing) word for a deterministic finite automaton.
/// </summary>
public sealed class SynchronizingWordResult
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SynchronizingWordResult"/> class.
    /// </summary>
    /// <param name="isSynchronizing">Whether the automaton admits a synchronizing word.</param>
    /// <param name="isComplete">Whether the automaton is complete.</param>
    /// <param name="word">The synchronizing word if synchronizing, or empty otherwise.</param>
    /// <param name="synchronizedState">The unique target state reached from all states, or <c>null</c>.</param>
    /// <param name="unmergeablePair">A witness pair of distinct states that cannot be merged when not synchronizing, or <c>null</c>.</param>
    public SynchronizingWordResult(
        bool isSynchronizing,
        bool isComplete,
        IReadOnlyList<AbstractEvent> word,
        AbstractState synchronizedState,
        Tuple<AbstractState, AbstractState> unmergeablePair)
    {
        IsSynchronizing = isSynchronizing;
        IsComplete = isComplete;
        Word = word ?? Array.Empty<AbstractEvent>();
        SynchronizedState = synchronizedState;
        UnmergeablePair = unmergeablePair;
    }

    /// <summary>Gets a value indicating whether the automaton is synchronizing.</summary>
    public bool IsSynchronizing { get; }

    /// <summary>Gets a value indicating whether the automaton is complete.</summary>
    public bool IsComplete { get; }

    /// <summary>Gets a reset word <c>w</c> such that <c>|delta(Q, w)| = 1</c>, or empty if none exists.</summary>
    public IReadOnlyList<AbstractEvent> Word { get; }

    /// <summary>Gets the unique state reached after applying <see cref="Word"/>, or <c>null</c> if not synchronizing.</summary>
    public AbstractState SynchronizedState { get; }

    /// <summary>Gets an unmergeable witness pair of distinct states when not synchronizing, or <c>null</c>.</summary>
    public Tuple<AbstractState, AbstractState> UnmergeablePair { get; }
}

/// <summary>
/// Result of computing a preset homing word for a deterministic finite automaton using state markings as outputs.
/// </summary>
public sealed class HomingWordResult
{
    /// <summary>
    /// Initializes a new instance of the <see cref="HomingWordResult"/> class.
    /// </summary>
    /// <param name="hasHomingWord">Whether a preset homing word exists.</param>
    /// <param name="isComplete">Whether the automaton is complete.</param>
    /// <param name="word">The homing word if one exists, or empty otherwise.</param>
    /// <param name="indistinguishablePair">A witness pair of distinct states that can neither be merged nor separated by marking, or <c>null</c>.</param>
    public HomingWordResult(
        bool hasHomingWord,
        bool isComplete,
        IReadOnlyList<AbstractEvent> word,
        Tuple<AbstractState, AbstractState> indistinguishablePair)
    {
        HasHomingWord = hasHomingWord;
        IsComplete = isComplete;
        Word = word ?? Array.Empty<AbstractEvent>();
        IndistinguishablePair = indistinguishablePair;
    }

    /// <summary>Gets a value indicating whether a preset homing word exists.</summary>
    public bool HasHomingWord { get; }

    /// <summary>Gets a value indicating whether the automaton is complete.</summary>
    public bool IsComplete { get; }

    /// <summary>Gets the computed preset homing word, or empty if none exists.</summary>
    public IReadOnlyList<AbstractEvent> Word { get; }

    /// <summary>Gets a witness pair of distinct states that prevents homing, or <c>null</c>.</summary>
    public Tuple<AbstractState, AbstractState> IndistinguishablePair { get; }
}

/// <summary>
/// Compact bitset representation of a state subset <c>S &lt;= Q</c> supporting arbitrary state counts.
/// </summary>
internal readonly struct StateSubset : IEquatable<StateSubset>
{
    private readonly ulong[] _words;
    private readonly int _hashCode;

    public StateSubset(ulong[] words, int count)
    {
        _words = words;
        Count = count;
        unchecked
        {
            int h = 17;
            for (int i = 0; i < words.Length; i++)
            {
                ulong w = words[i];
                h = h * 31 + (int)(w ^ (w >> 32));
            }
            _hashCode = h;
        }
    }

    public int Count { get; }

    public int WordCount => _words.Length;

    public bool Contains(int stateIndex)
    {
        return (_words[stateIndex >> 6] & (1UL << (stateIndex & 63))) != 0UL;
    }

    public static StateSubset Full(int n)
    {
        int wc = (n + 63) >> 6;
        var words = new ulong[wc];
        int fullWords = n >> 6;
        for (int i = 0; i < fullWords; i++)
            words[i] = ulong.MaxValue;
        int rem = n & 63;
        if (rem > 0)
            words[fullWords] = (1UL << rem) - 1UL;
        return new StateSubset(words, n);
    }

    public static StateSubset FromIndices(IEnumerable<int> indices, int n)
    {
        int wc = (n + 63) >> 6;
        var words = new ulong[wc];
        int count = 0;
        foreach (int idx in indices)
        {
            ulong mask = 1UL << (idx & 63);
            int wi = idx >> 6;
            if ((words[wi] & mask) == 0UL)
            {
                words[wi] |= mask;
                count++;
            }
        }
        return new StateSubset(words, count);
    }

    public StateSubset Union(StateSubset other)
    {
        int wc = _words.Length;
        var words = new ulong[wc];
        int count = 0;
        for (int i = 0; i < wc; i++)
        {
            ulong w = _words[i] | other._words[i];
            words[i] = w;
            count += PopCount(w);
        }
        return new StateSubset(words, count);
    }

    public int[] ToIndices()
    {
        var result = new int[Count];
        int pos = 0;
        for (int wi = 0; wi < _words.Length; wi++)
        {
            ulong w = _words[wi];
            int baseIdx = wi << 6;
            while (w != 0UL)
            {
                ulong lsb = w & (~w + 1UL);
                int bit = TrailingZeroCount(lsb);
                result[pos++] = baseIdx + bit;
                w ^= lsb;
            }
        }
        return result;
    }

    public bool Equals(StateSubset other)
    {
        if (Count != other.Count || _hashCode != other._hashCode)
            return false;
        if (ReferenceEquals(_words, other._words))
            return true;
        if (_words == null || other._words == null || _words.Length != other._words.Length)
            return false;
        for (int i = 0; i < _words.Length; i++)
        {
            if (_words[i] != other._words[i])
                return false;
        }
        return true;
    }

    public override bool Equals(object obj) => obj is StateSubset other && Equals(other);

    public override int GetHashCode() => _hashCode;

    public static bool operator ==(StateSubset left, StateSubset right) => left.Equals(right);

    public static bool operator !=(StateSubset left, StateSubset right) => !left.Equals(right);

    private static int PopCount(ulong x)
    {
        x -= (x >> 1) & 0x5555555555555555UL;
        x = (x & 0x3333333333333333UL) + ((x >> 2) & 0x3333333333333333UL);
        x = (x + (x >> 4)) & 0x0F0F0F0F0F0F0F0FUL;
        return (int)((x * 0x0101010101010101UL) >> 56);
    }

    private static int TrailingZeroCount(ulong singleBit)
    {
        int c = 0;
        if ((singleBit & 0xFFFFFFFF00000000UL) != 0UL) { c += 32; singleBit >>= 32; }
        if ((singleBit & 0x00000000FFFF0000UL) != 0UL) { c += 16; singleBit >>= 16; }
        if ((singleBit & 0x000000000000FF00UL) != 0UL) { c += 8; singleBit >>= 8; }
        if ((singleBit & 0x00000000000000F0UL) != 0UL) { c += 4; singleBit >>= 4; }
        if ((singleBit & 0x000000000000000CUL) != 0UL) { c += 2; singleBit >>= 2; }
        if ((singleBit & 0x0000000000000002UL) != 0UL) { c += 1; }
        return c;
    }
}

/// <summary>
/// Dense integer-indexed representation of a DFA for polynomial-time reachability, synchronization, and game algorithms.
/// </summary>
internal sealed class IndexedDfa
{
    public AbstractState[] States { get; }
    public AbstractEvent[] Events { get; }
    public Dictionary<AbstractState, int> StateIndex { get; }
    public Dictionary<AbstractEvent, int> EventIndex { get; }
    public int[][] Delta { get; }
    public int[][][] PreImages { get; }
    public int[][] ExcludedStates { get; }
    public int[][] DuplicatedStates { get; }
    public bool IsComplete { get; }
    public int StateCount => States.Length;
    public int AlphabetSize => Events.Length;

    private IndexedDfa(
        AbstractState[] states,
        AbstractEvent[] events,
        Dictionary<AbstractState, int> stateIndex,
        Dictionary<AbstractEvent, int> eventIndex,
        int[][] delta,
        bool isComplete,
        int[][][] preImages,
        int[][] excludedStates,
        int[][] duplicatedStates)
    {
        States = states;
        Events = events;
        StateIndex = stateIndex;
        EventIndex = eventIndex;
        Delta = delta;
        IsComplete = isComplete;
        PreImages = preImages;
        ExcludedStates = excludedStates;
        DuplicatedStates = duplicatedStates;
    }

    public static IndexedDfa From(DFA automaton)
    {
        if (automaton == null)
            throw new ArgumentNullException(nameof(automaton));

        var states = automaton.States.ToArray();
        var events = automaton.Events.ToArray();
        int n = states.Length;
        int m = events.Length;

        var stateIndex = new Dictionary<AbstractState, int>(n);
        for (int i = 0; i < n; i++)
            stateIndex[states[i]] = i;

        var eventIndex = new Dictionary<AbstractEvent, int>(m);
        for (int e = 0; e < m; e++)
            eventIndex[events[e]] = e;

        var delta = new int[m][];
        for (int e = 0; e < m; e++)
        {
            delta[e] = new int[n];
            for (int q = 0; q < n; q++)
                delta[e][q] = -1;
        }

        foreach (var t in automaton.Transitions)
        {
            if (stateIndex.TryGetValue(t.Origin, out int o) &&
                eventIndex.TryGetValue(t.Trigger, out int e) &&
                stateIndex.TryGetValue(t.Destination, out int d))
            {
                delta[e][o] = d;
            }
        }

        bool isComplete = n > 0;
        for (int e = 0; e < m && isComplete; e++)
        {
            var row = delta[e];
            for (int q = 0; q < n; q++)
            {
                if (row[q] < 0)
                {
                    isComplete = false;
                    break;
                }
            }
        }

        if (!isComplete)
        {
            return new IndexedDfa(states, events, stateIndex, eventIndex, delta, false, null, null, null);
        }

        var preImages = new int[m][][];
        var excluded = new int[m][];
        var duplicated = new int[m][];

        for (int e = 0; e < m; e++)
        {
            var counts = new int[n];
            var row = delta[e];
            for (int q = 0; q < n; q++)
                counts[row[q]]++;

            var pre = new int[n][];
            var excList = new List<int>();
            var dupList = new List<int>();
            for (int q = 0; q < n; q++)
            {
                pre[q] = counts[q] == 0 ? Array.Empty<int>() : new int[counts[q]];
                if (counts[q] == 0)
                    excList.Add(q);
                else if (counts[q] >= 2)
                    dupList.Add(q);
            }

            var pos = new int[n];
            for (int q = 0; q < n; q++)
            {
                int dest = row[q];
                pre[dest][pos[dest]++] = q;
            }

            preImages[e] = pre;
            excluded[e] = excList.ToArray();
            duplicated[e] = dupList.ToArray();
        }

        return new IndexedDfa(states, events, stateIndex, eventIndex, delta, true, preImages, excluded, duplicated);
    }

    public StateSubset ApplyEvent(StateSubset subset, int eventIdx)
    {
        int n = StateCount;
        int wc = (n + 63) >> 6;
        var words = new ulong[wc];
        int count = 0;
        var row = Delta[eventIdx];
        var indices = subset.ToIndices();
        for (int i = 0; i < indices.Length; i++)
        {
            int dest = row[indices[i]];
            if (dest < 0)
                continue;
            ulong mask = 1UL << (dest & 63);
            int wi = dest >> 6;
            if ((words[wi] & mask) == 0UL)
            {
                words[wi] |= mask;
                count++;
            }
        }
        return new StateSubset(words, count);
    }

    public StateSubset ApplyWord(StateSubset subset, IReadOnlyList<int> word)
    {
        var current = subset;
        for (int i = 0; i < word.Count; i++)
            current = ApplyEvent(current, word[i]);
        return current;
    }

    public bool TryPreImage(StateSubset subset, int eventIdx, out StateSubset preImage)
    {
        // A subset T has an a-predecessor iff every state in T has at least one incoming a-transition,
        // equivalently every excluded state of a lies outside T.
        var exc = ExcludedStates[eventIdx];
        for (int i = 0; i < exc.Length; i++)
        {
            if (subset.Contains(exc[i]))
            {
                preImage = default;
                return false;
            }
        }

        int n = StateCount;
        int wc = (n + 63) >> 6;
        var words = new ulong[wc];
        int count = 0;
        var pre = PreImages[eventIdx];
        var indices = subset.ToIndices();
        for (int i = 0; i < indices.Length; i++)
        {
            var incoming = pre[indices[i]];
            for (int j = 0; j < incoming.Length; j++)
            {
                int src = incoming[j];
                ulong mask = 1UL << (src & 63);
                int wi = src >> 6;
                if ((words[wi] & mask) == 0UL)
                {
                    words[wi] |= mask;
                    count++;
                }
            }
        }
        preImage = new StateSubset(words, count);
        return true;
    }

    public bool TryPreImageWord(StateSubset subset, IReadOnlyList<int> word, out StateSubset preImage)
    {
        var current = subset;
        for (int i = word.Count - 1; i >= 0; i--)
        {
            if (!TryPreImage(current, word[i], out current))
            {
                preImage = default;
                return false;
            }
        }
        preImage = current;
        return true;
    }

    public IReadOnlyList<AbstractState> ToStateList(StateSubset subset)
    {
        var indices = subset.ToIndices();
        var list = new AbstractState[indices.Length];
        for (int i = 0; i < indices.Length; i++)
            list[i] = States[indices[i]];
        return Array.AsReadOnly(list);
    }

    public IReadOnlyList<AbstractEvent> ToEventList(IReadOnlyList<int> eventIndices)
    {
        var list = new AbstractEvent[eventIndices.Count];
        for (int i = 0; i < eventIndices.Count; i++)
            list[i] = Events[eventIndices[i]];
        return Array.AsReadOnly(list);
    }
}

/// <summary>
/// Polynomial-time algorithms for completely reachable automata, synchronizing (reset) words, and preset homing words.
/// </summary>
/// <remarks>
/// <para>
/// References:
/// </para>
/// <list type="bullet">
/// <item>
/// <description>
/// R. Ferens and M. Szykuła, "Completely Reachable Automata: A Polynomial Algorithm and Quadratic Upper Bounds",
/// <em>ICALP 2023</em>, LIPIcs 261, 59:1–59:17, doi:10.4230/LIPIcs.ICALP.2023.59 (full version arXiv:2208.05956).
/// </description>
/// </item>
/// <item>
/// <description>
/// E. A. Bondar and M. V. Volkov, "Completely Reachable Automata", <em>Descriptional Complexity of Formal Systems
/// (DCFS 2016)</em>, LNCS 9777, pp. 1–17, doi:10.1007/978-3-319-41114-9_1.
/// </description>
/// </item>
/// <item>
/// <description>
/// D. Eppstein, "Reset Sequences for Monotonic Automata", <em>SIAM Journal on Computing</em> 19(3), 500–510, 1990.
/// </description>
/// </item>
/// </list>
/// </remarks>
public static class CompletelyReachableAutomataAlgorithms
{
    /// <summary>
    /// Creates the classic <paramref name="stateCount"/>-state Černý automaton <c>C_n</c>.
    /// </summary>
    /// <param name="stateCount">The number of states <c>n &gt;= 2</c>.</param>
    /// <param name="name">Optional automaton name; defaults to <c>"Cerny(n)"</c>.</param>
    /// <returns>
    /// A complete binary DFA with events <c>a</c> and <c>b</c> where <c>b</c> cyclically permutes all states
    /// (<c>q_i -&gt; q_{(i+1) mod n}</c>) and <c>a</c> fixes <c>q_0, ..., q_{n-2}</c> while mapping <c>q_{n-1} -&gt; q_0</c>.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="stateCount"/> is less than 2.</exception>
    public static DFA CreateCernyAutomaton(int stateCount, string name = null)
    {
        if (stateCount < 2)
            throw new ArgumentOutOfRangeException(nameof(stateCount), "Cerny automaton requires at least 2 states.");

        var states = new State[stateCount];
        for (int i = 0; i < stateCount; i++)
            states[i] = new State($"q{i}", i == 0 ? Marking.Marked : Marking.Unmarked);

        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);

        var transitions = new List<Transition>(2 * stateCount);
        for (int i = 0; i < stateCount; i++)
        {
            transitions.Add(new Transition(states[i], a, i == stateCount - 1 ? states[0] : states[i]));
            transitions.Add(new Transition(states[i], b, states[(i + 1) % stateCount]));
        }

        return new DFA(transitions, states[0], name ?? $"Cerny({stateCount})");
    }

    /// <summary>
    /// Checks whether <paramref name="automaton"/> is nonempty and has an outgoing transition for every state-event pair.
    /// </summary>
    /// <param name="automaton">The deterministic finite automaton to inspect.</param>
    /// <returns><c>true</c> if <paramref name="automaton"/> is complete; otherwise <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="automaton"/> is <c>null</c>.</exception>
    public static bool IsCompleteAutomaton(this DFA automaton)
    {
        return IndexedDfa.From(automaton).IsComplete;
    }

    /// <summary>
    /// Computes the image <c>delta(states, word)</c> obtained by applying <paramref name="word"/> to <paramref name="states"/>.
    /// </summary>
    /// <param name="automaton">The deterministic finite automaton.</param>
    /// <param name="states">The initial subset of states.</param>
    /// <param name="word">The sequence of events to apply.</param>
    /// <returns>The distinct states reached after applying <paramref name="word"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when any argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown when a state or event does not belong to <paramref name="automaton"/>.</exception>
    public static IReadOnlyList<AbstractState> ApplyWordToStates(
        this DFA automaton,
        IEnumerable<AbstractState> states,
        IEnumerable<AbstractEvent> word)
    {
        if (automaton == null) throw new ArgumentNullException(nameof(automaton));
        if (states == null) throw new ArgumentNullException(nameof(states));
        if (word == null) throw new ArgumentNullException(nameof(word));

        var dfa = IndexedDfa.From(automaton);
        var stateIndices = new List<int>();
        foreach (var s in states)
        {
            if (s == null || !dfa.StateIndex.TryGetValue(s, out int idx))
                throw new ArgumentException($"State '{s}' does not belong to automaton '{automaton.Name}'.", nameof(states));
            stateIndices.Add(idx);
        }

        var eventIndices = new List<int>();
        foreach (var ev in word)
        {
            if (ev == null || !dfa.EventIndex.TryGetValue(ev, out int eIdx))
                throw new ArgumentException($"Event '{ev}' does not belong to automaton '{automaton.Name}'.", nameof(word));
            eventIndices.Add(eIdx);
        }

        var subset = StateSubset.FromIndices(stateIndices, dfa.StateCount);
        var image = dfa.ApplyWord(subset, eventIndices);
        return dfa.ToStateList(image);
    }

    /// <summary>
    /// Computes the image <c>delta(Q, word)</c> obtained by applying <paramref name="word"/> to all states of <paramref name="automaton"/>.
    /// </summary>
    /// <param name="automaton">The deterministic finite automaton.</param>
    /// <param name="word">The sequence of events to apply.</param>
    /// <returns>The distinct states reached from the full state set <c>Q</c>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when any argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown when an event does not belong to <paramref name="automaton"/>.</exception>
    public static IReadOnlyList<AbstractState> ImageOfWord(this DFA automaton, IEnumerable<AbstractEvent> word)
    {
        if (automaton == null) throw new ArgumentNullException(nameof(automaton));
        if (word == null) throw new ArgumentNullException(nameof(word));

        var dfa = IndexedDfa.From(automaton);
        var eventIndices = new List<int>();
        foreach (var ev in word)
        {
            if (ev == null || !dfa.EventIndex.TryGetValue(ev, out int eIdx))
                throw new ArgumentException($"Event '{ev}' does not belong to automaton '{automaton.Name}'.", nameof(word));
            eventIndices.Add(eIdx);
        }

        var image = dfa.ApplyWord(StateSubset.Full(dfa.StateCount), eventIndices);
        return dfa.ToStateList(image);
    }

    /// <summary>
    /// Decides in polynomial time (<c>O(|Sigma| * n^2)</c> time, <c>O(|Sigma| * n)</c> space) whether
    /// <paramref name="automaton"/> is completely reachable, returning a maximal unreachable witness when false.
    /// </summary>
    /// <param name="automaton">The deterministic finite automaton to check.</param>
    /// <returns>
    /// A <see cref="CompleteReachabilityResult"/> indicating completeness, complete reachability, any maximal
    /// unreachable witness subsets, and the final reduction-graph partition.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="automaton"/> is <c>null</c>.</exception>
    public static CompleteReachabilityResult CheckCompleteReachability(this DFA automaton)
    {
        var dfa = IndexedDfa.From(automaton);
        int n = dfa.StateCount;
        int m = dfa.AlphabetSize;

        if (!dfa.IsComplete)
        {
            return new CompleteReachabilityResult(
                isCompletelyReachable: false,
                isComplete: false,
                stateCount: n,
                alphabetSize: m,
                witnessUnreachableSubset: Array.Empty<AbstractState>(),
                maximalWitnesses: Array.Empty<IReadOnlyList<AbstractState>>(),
                reductionBlocks: Array.Empty<IReadOnlyList<AbstractState>>(),
                reductionUpdates: 0);
        }

        if (n == 1)
        {
            var singleBlock = Array.AsReadOnly(new[] { dfa.States[0] });
            return new CompleteReachabilityResult(
                isCompletelyReachable: true,
                isComplete: true,
                stateCount: 1,
                alphabetSize: m,
                witnessUnreachableSubset: Array.Empty<AbstractState>(),
                maximalWitnesses: Array.Empty<IReadOnlyList<AbstractState>>(),
                reductionBlocks: Array.AsReadOnly(new IReadOnlyList<AbstractState>[] { singleBlock }),
                reductionUpdates: 0);
        }

        // Ferens & Szykula (2023) reduction-graph algorithm (Algorithms 2, 3, 4, 5).
        // Each active vertex V is a disjoint nonempty subset of Q with out-degree <= 1 (nextVertex[V]).
        var vertexStates = new List<int>[n];
        var active = new bool[n];
        var nextVertex = new int[n];
        var vertexOf = new int[n];
        for (int i = 0; i < n; i++)
        {
            vertexStates[i] = new List<int> { i };
            active[i] = true;
            nextVertex[i] = -1;
            vertexOf[i] = i;
        }

        int activeCount = n;
        int updates = 0;
        var invV = new List<int>(n);
        var inInvVStamp = new int[n];
        int stamp = 0;
        var minLeaves = new List<int>(n);
        var cycleNodes = new List<int>(n);
        var inCycleStamp = new int[n];
        int cycleStamp = 0;

        void AddEdge(int sourceLeaf, int targetVertex)
        {
            updates++;
            // Check whether targetVertex reaches sourceLeaf along nextVertex (creating a directed cycle).
            bool formsCycle = false;
            int cur = targetVertex;
            while (cur != -1)
            {
                if (cur == sourceLeaf)
                {
                    formsCycle = true;
                    break;
                }
                cur = nextVertex[cur];
            }

            if (!formsCycle)
            {
                nextVertex[sourceLeaf] = targetVertex;
                return;
            }

            // Contract all vertices on the cycle targetVertex -> ... -> sourceLeaf into sourceLeaf.
            cycleNodes.Clear();
            cycleStamp++;
            cur = targetVertex;
            while (cur != sourceLeaf)
            {
                cycleNodes.Add(cur);
                inCycleStamp[cur] = cycleStamp;
                cur = nextVertex[cur];
            }

            for (int i = 0; i < cycleNodes.Count; i++)
            {
                int merged = cycleNodes[i];
                var mergedStates = vertexStates[merged];
                for (int j = 0; j < mergedStates.Count; j++)
                {
                    int q = mergedStates[j];
                    vertexStates[sourceLeaf].Add(q);
                    vertexOf[q] = sourceLeaf;
                }
                mergedStates.Clear();
                active[merged] = false;
                nextVertex[merged] = -1;
                activeCount--;
            }

            // Redirect any remaining active vertex pointing into a contracted vertex to sourceLeaf.
            for (int v = 0; v < n; v++)
            {
                if (active[v] && nextVertex[v] != -1 && inCycleStamp[nextVertex[v]] == cycleStamp)
                    nextVertex[v] = sourceLeaf;
            }

            nextVertex[sourceLeaf] = -1;
        }

        while (activeCount > 1)
        {
            int minLeafSize = int.MaxValue;
            minLeaves.Clear();
            for (int v = 0; v < n; v++)
            {
                if (!active[v] || nextVertex[v] != -1)
                    continue;
                int sz = vertexStates[v].Count;
                if (sz < minLeafSize)
                {
                    minLeafSize = sz;
                    minLeaves.Clear();
                    minLeaves.Add(v);
                }
                else if (sz == minLeafSize)
                {
                    minLeaves.Add(v);
                }
            }

            bool reduced = false;
            for (int li = 0; li < minLeaves.Count && !reduced; li++)
            {
                int leaf = minLeaves[li];
                var leafStates = vertexStates[leaf];

                for (int e = 0; e < m; e++)
                {
                    var exc = dfa.ExcludedStates[e];
                    if (exc.Length > minLeafSize)
                        continue;

                    bool allExcludedInLeaf = true;
                    for (int i = 0; i < exc.Length; i++)
                    {
                        if (vertexOf[exc[i]] != leaf)
                        {
                            allExcludedInLeaf = false;
                            break;
                        }
                    }
                    if (!allExcludedInLeaf)
                        continue;

                    // Compute complement of T' = delta^{-1}(Q  V, e), which equals delta^{-1}(V, e).
                    invV.Clear();
                    var pre = dfa.PreImages[e];
                    for (int i = 0; i < leafStates.Count; i++)
                    {
                        var incoming = pre[leafStates[i]];
                        for (int j = 0; j < incoming.Length; j++)
                            invV.Add(incoming[j]);
                    }

                    if (invV.Count < minLeafSize)
                    {
                        // |T'| > |T|: letter e properly extends Q  V. Any duplicated state outside V gives a reduction.
                        var dup = dfa.DuplicatedStates[e];
                        int targetState = -1;
                        for (int i = 0; i < dup.Length; i++)
                        {
                            if (vertexOf[dup[i]] != leaf)
                            {
                                targetState = dup[i];
                                break;
                            }
                        }

                        AddEdge(leaf, vertexOf[targetState]);
                        reduced = true;
                        break;
                    }

                    // Otherwise |invV| == minLeafSize, so |T'| == |T|.
                    // Check whether invV is itself a minimal leaf of the reduction graph.
                    int firstVertex = vertexOf[invV[0]];
                    bool isMinimalLeaf = nextVertex[firstVertex] == -1 && vertexStates[firstVertex].Count == minLeafSize;
                    if (isMinimalLeaf)
                    {
                        for (int i = 1; i < invV.Count; i++)
                        {
                            if (vertexOf[invV[i]] != firstVertex)
                            {
                                isMinimalLeaf = false;
                                break;
                            }
                        }
                    }

                    if (isMinimalLeaf)
                        continue;

                    // GetImpliedReduction (Algorithm 2): follow path from firstVertex to find r not in invV (i.e. r in T').
                    stamp++;
                    for (int i = 0; i < invV.Count; i++)
                        inInvVStamp[invV[i]] = stamp;

                    int reductionStateInTPrime = -1;
                    int cur = firstVertex;
                    while (cur != -1 && reductionStateInTPrime < 0)
                    {
                        var curStates = vertexStates[cur];
                        for (int i = 0; i < curStates.Count; i++)
                        {
                            int candidate = curStates[i];
                            if (inInvVStamp[candidate] != stamp)
                            {
                                reductionStateInTPrime = candidate;
                                break;
                            }
                        }
                        cur = nextVertex[cur];
                    }

                    int mappedTarget = dfa.Delta[e][reductionStateInTPrime];
                    AddEdge(leaf, vertexOf[mappedTarget]);
                    reduced = true;
                    break;
                }
            }

            if (!reduced)
            {
                // Every minimal leaf V yields a maximal unreachable witness Q  V.
                var witnesses = new List<IReadOnlyList<AbstractState>>(minLeaves.Count);
                for (int li = 0; li < minLeaves.Count; li++)
                {
                    int leaf = minLeaves[li];
                    var witnessStates = new List<AbstractState>(n - vertexStates[leaf].Count);
                    for (int q = 0; q < n; q++)
                    {
                        if (vertexOf[q] != leaf)
                            witnessStates.Add(dfa.States[q]);
                    }
                    witnesses.Add(Array.AsReadOnly(witnessStates.ToArray()));
                }

                var blocks = BuildReductionBlocks(dfa, active, vertexStates);
                return new CompleteReachabilityResult(
                    isCompletelyReachable: false,
                    isComplete: true,
                    stateCount: n,
                    alphabetSize: m,
                    witnessUnreachableSubset: witnesses[0],
                    maximalWitnesses: Array.AsReadOnly(witnesses.ToArray()),
                    reductionBlocks: blocks,
                    reductionUpdates: updates);
            }
        }

        var finalBlocks = BuildReductionBlocks(dfa, active, vertexStates);
        return new CompleteReachabilityResult(
            isCompletelyReachable: true,
            isComplete: true,
            stateCount: n,
            alphabetSize: m,
            witnessUnreachableSubset: Array.Empty<AbstractState>(),
            maximalWitnesses: Array.Empty<IReadOnlyList<AbstractState>>(),
            reductionBlocks: finalBlocks,
            reductionUpdates: updates);
    }

    private static IReadOnlyList<IReadOnlyList<AbstractState>> BuildReductionBlocks(
        IndexedDfa dfa,
        bool[] active,
        List<int>[] vertexStates)
    {
        var blocks = new List<IReadOnlyList<AbstractState>>();
        for (int v = 0; v < active.Length; v++)
        {
            if (!active[v])
                continue;
            var list = new AbstractState[vertexStates[v].Count];
            for (int i = 0; i < list.Length; i++)
                list[i] = dfa.States[vertexStates[v][i]];
            blocks.Add(Array.AsReadOnly(list));
        }
        return Array.AsReadOnly(blocks.ToArray());
    }

    /// <summary>
    /// Decides in polynomial time whether <paramref name="automaton"/> is completely reachable.
    /// </summary>
    /// <param name="automaton">The deterministic finite automaton to check.</param>
    /// <returns><c>true</c> if <paramref name="automaton"/> is complete and completely reachable; otherwise <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="automaton"/> is <c>null</c>.</exception>
    public static bool IsCompletelyReachable(this DFA automaton)
    {
        return CheckCompleteReachability(automaton).IsCompletelyReachable;
    }

    /// <summary>
    /// Constructs a word <c>w</c> such that <c>delta(Q, w) == targetSubset</c>.
    /// </summary>
    /// <param name="automaton">The deterministic finite automaton.</param>
    /// <param name="targetSubset">The nonempty target subset of states.</param>
    /// <param name="maxFallbackBfsStates">
    /// Maximum number of subset states explored by the fallback BFS when <paramref name="automaton"/> is not completely reachable.
    /// </param>
    /// <returns>
    /// A <see cref="SubsetWordResult"/> containing the constructed word. When <paramref name="automaton"/> is completely reachable,
    /// uses the polynomial-time Ferens–Szykuła constructive procedure guaranteeing <c>|w| &lt;= 2n(n - |S|)</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="automaton"/> or <paramref name="targetSubset"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="targetSubset"/> is empty or contains states outside <paramref name="automaton"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <paramref name="automaton"/> is not completely reachable and the fallback subset BFS exceeds <paramref name="maxFallbackBfsStates"/>.
    /// </exception>
    public static SubsetWordResult FindWordForSubset(
        this DFA automaton,
        IEnumerable<AbstractState> targetSubset,
        int maxFallbackBfsStates = 65536)
    {
        if (automaton == null) throw new ArgumentNullException(nameof(automaton));
        if (targetSubset == null) throw new ArgumentNullException(nameof(targetSubset));
        if (maxFallbackBfsStates <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxFallbackBfsStates), "BFS state limit must be positive.");

        var dfa = IndexedDfa.From(automaton);
        int n = dfa.StateCount;

        var targetIndices = new List<int>();
        foreach (var s in targetSubset)
        {
            if (s == null || !dfa.StateIndex.TryGetValue(s, out int idx))
                throw new ArgumentException($"State '{s}' does not belong to automaton '{automaton.Name}'.", nameof(targetSubset));
            targetIndices.Add(idx);
        }

        if (targetIndices.Count == 0)
            throw new ArgumentException("Target subset must be nonempty.", nameof(targetSubset));

        var target = StateSubset.FromIndices(targetIndices, n);
        var targetList = dfa.ToStateList(target);
        int quadBound = 2 * n * (n - target.Count);

        if (!dfa.IsComplete)
        {
            return new SubsetWordResult(false, Array.Empty<AbstractEvent>(), targetList, Array.Empty<AbstractState>(), quadBound);
        }

        if (target.Count == n)
        {
            return new SubsetWordResult(true, Array.Empty<AbstractEvent>(), targetList, targetList, 0);
        }

        var check = CheckCompleteReachability(automaton);
        if (check.IsCompletelyReachable)
        {
            var segments = new List<List<int>>();
            var current = target;
            while (current.Count < n)
            {
                var extWord = FindShortProperlyExtendingWord(dfa, current);
                segments.Add(extWord);
                dfa.TryPreImageWord(current, extWord, out current);
            }

            var fullWord = new List<int>();
            for (int i = segments.Count - 1; i >= 0; i--)
                fullWord.AddRange(segments[i]);

            var events = dfa.ToEventList(fullWord);
            var reached = dfa.ToStateList(dfa.ApplyWord(StateSubset.Full(n), fullWord));
            return new SubsetWordResult(true, events, targetList, reached, quadBound);
        }

        // Automaton is complete but not completely reachable: use exact bounded subset BFS from Q.
        return FindWordForSubsetBfs(dfa, target, targetList, quadBound, maxFallbackBfsStates);
    }

    private readonly struct TraceEntry
    {
        public bool IsStart { get; }
        public bool IsLetter { get; }
        public int Letter { get; }
        public StateSubset UnionLeft { get; }
        public StateSubset UnionRight { get; }

        public static TraceEntry Start() => new TraceEntry(true, false, -1, default, default);
        public static TraceEntry FromLetter(int letter) => new TraceEntry(false, true, letter, default, default);
        public static TraceEntry FromUnion(StateSubset left, StateSubset right) => new TraceEntry(false, false, -1, left, right);

        private TraceEntry(bool isStart, bool isLetter, int letter, StateSubset left, StateSubset right)
        {
            IsStart = isStart;
            IsLetter = isLetter;
            Letter = letter;
            UnionLeft = left;
            UnionRight = right;
        }
    }

    /// <summary>
    /// Finds a short properly extending word for <paramref name="subset"/> in a completely reachable automaton
    /// (Ferens and Szykuła, arXiv:2208.05956, Section 5.1, Algorithm 6).
    /// </summary>
    /// <remarks>
    /// Line 9 considers every key in Trace, including queued predecessors and sets discovered before a restart.
    /// A union must strictly enlarge the current set and still omit a state of Q. Only the queue is reset;
    /// the trace retains both operands so reconstruction can follow the one extended by the word built so far.
    /// </remarks>
    private static List<int> FindShortProperlyExtendingWord(IndexedDfa dfa, StateSubset subset)
    {
        int n = dfa.StateCount;
        int m = dfa.AlphabetSize;

        var trace = new Dictionary<StateSubset, TraceEntry>();
        var queue = new Queue<StateSubset>();

        trace[subset] = TraceEntry.Start();
        queue.Enqueue(subset);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();

            // No proper intermediate union exists when only one state is missing.
            var merged = current;
            StateSubset mate = default;
            if (current.Count < n - 1)
            {
                foreach (var candidate in trace.Keys)
                {
                    var union = current.Union(candidate);
                    if (union == current || union.Count == n)
                        continue;

                    merged = union;
                    mate = candidate;
                    break;
                }
            }

            if (merged != current)
            {
                trace[merged] = TraceEntry.FromUnion(current, mate);
                queue.Clear();
                queue.Enqueue(merged);
                continue;
            }

            for (int e = 0; e < m; e++)
            {
                if (!dfa.TryPreImage(current, e, out var pred))
                    continue;

                if (!trace.ContainsKey(pred))
                {
                    trace[pred] = TraceEntry.FromLetter(e);
                    if (pred.Count > current.Count)
                        return ReconstructExtendingWord(dfa, pred, subset, trace);
                    queue.Enqueue(pred);
                }
            }
        }

        throw new InvalidOperationException("Failed to find an extending word in an automaton verified as completely reachable.");
    }

    private static List<int> ReconstructExtendingWord(
        IndexedDfa dfa,
        StateSubset current,
        StateSubset start,
        Dictionary<StateSubset, TraceEntry> trace)
    {
        var word = new List<int>();
        while (current != start)
        {
            var entry = trace[current];
            if (entry.IsLetter)
            {
                int e = entry.Letter;
                word.Add(e);
                current = dfa.ApplyEvent(current, e);
            }
            else
            {
                // Word properly extends UnionLeft U UnionRight, so it properly extends at least one of them.
                if (dfa.TryPreImageWord(entry.UnionLeft, word, out var leftPre) && leftPre.Count > entry.UnionLeft.Count)
                    current = entry.UnionLeft;
                else
                    current = entry.UnionRight;
            }
        }
        return word;
    }

    private static SubsetWordResult FindWordForSubsetBfs(
        IndexedDfa dfa,
        StateSubset target,
        IReadOnlyList<AbstractState> targetList,
        int quadBound,
        int maxStates)
    {
        int n = dfa.StateCount;
        int m = dfa.AlphabetSize;
        var start = StateSubset.Full(n);

        var parent = new Dictionary<StateSubset, (StateSubset Prev, int Event)>();
        var queue = new Queue<StateSubset>();
        parent[start] = (default, -1);
        queue.Enqueue(start);

        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            for (int e = 0; e < m; e++)
            {
                var next = dfa.ApplyEvent(cur, e);
                if (parent.ContainsKey(next))
                    continue;
                parent[next] = (cur, e);
                if (next == target)
                {
                    var rev = new List<int>();
                    var node = target;
                    while (true)
                    {
                        var (prev, ev) = parent[node];
                        if (ev < 0) break;
                        rev.Add(ev);
                        node = prev;
                    }
                    rev.Reverse();
                    var events = dfa.ToEventList(rev);
                    return new SubsetWordResult(true, events, targetList, targetList, quadBound);
                }

                if (parent.Count >= maxStates)
                {
                    throw new InvalidOperationException(
                        $"Subset BFS exceeded maxFallbackBfsStates ({maxStates}) on a non-completely-reachable automaton.");
                }
                queue.Enqueue(next);
            }
        }

        return new SubsetWordResult(false, Array.Empty<AbstractEvent>(), targetList, Array.Empty<AbstractState>(), quadBound);
    }

    /// <summary>
    /// Decides in <c>O(|Sigma| * n^2)</c> time whether <paramref name="automaton"/> is synchronizing.
    /// </summary>
    /// <param name="automaton">The deterministic finite automaton to check.</param>
    /// <returns><c>true</c> if <paramref name="automaton"/> is complete and admits a synchronizing word; otherwise <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="automaton"/> is <c>null</c>.</exception>
    public static bool IsSynchronizing(this DFA automaton)
    {
        var dfa = IndexedDfa.From(automaton);
        if (!dfa.IsComplete)
            return false;
        if (dfa.StateCount <= 1)
            return true;

        var pairGraph = BuildPairMergingBfs(dfa, includeMarkingDistinction: false);
        return pairGraph.AllPairsCovered;
    }

    /// <summary>
    /// Computes a synchronizing (reset) word using Eppstein's greedy variant of Natarajan's pair-merging
    /// algorithm in <c>O(n^3 + |Sigma| * n^2)</c> time.
    /// </summary>
    /// <remarks>
    /// Eppstein (1990, "Reset Sequences for General Automata", Algorithm 1 and the discussion after Theorem 7)
    /// chooses an active pair with a shortest merging word. This is a shortest word shrinking the active set.
    /// With k active states, the classical Frankl–Pin compression bound gives at most <c>C(n - k + 2, 2)</c>
    /// letters for that step. Summing over k from n down to 2 gives the classical cubic bound <c>(n^3 - n)/6</c>.
    /// </remarks>
    /// <param name="automaton">The deterministic finite automaton.</param>
    /// <returns>
    /// A <see cref="SynchronizingWordResult"/> with a reset word if synchronizing, or an unmergeable witness
    /// pair for a complete nonsynchronizing automaton. The reset word need not be shortest.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="automaton"/> is <c>null</c>.</exception>
    public static SynchronizingWordResult FindSynchronizingWord(this DFA automaton)
    {
        var dfa = IndexedDfa.From(automaton);
        int n = dfa.StateCount;
        if (!dfa.IsComplete)
        {
            return new SynchronizingWordResult(false, false, Array.Empty<AbstractEvent>(), null, null);
        }

        if (n == 1)
        {
            return new SynchronizingWordResult(true, true, Array.Empty<AbstractEvent>(), dfa.States[0], null);
        }

        var bfs = BuildPairMergingBfs(dfa, includeMarkingDistinction: false);
        if (!bfs.AllPairsCovered)
        {
            var witness = Tuple.Create(dfa.States[bfs.UncoveredP], dfa.States[bfs.UncoveredQ]);
            return new SynchronizingWordResult(false, true, Array.Empty<AbstractEvent>(), null, witness);
        }

        var active = StateSubset.Full(n);
        var word = new List<int>();
        var pairWord = new List<int>();

        while (active.Count > 1)
        {
            var states = active.ToIndices();
            int bestP = -1;
            int bestQ = -1;
            int bestDist = int.MaxValue;

            for (int i = 0; i < states.Length; i++)
            {
                int p = states[i];
                for (int j = i + 1; j < states.Length; j++)
                {
                    int q = states[j];
                    int d = bfs.Dist[PairIndex(p, q, n)];
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestP = p;
                        bestQ = q;
                        if (d == 1)
                            break;
                    }
                }
                if (bestDist == 1)
                    break;
            }

            bfs.TracePairWord(bestP, bestQ, n, pairWord);
            word.AddRange(pairWord);
            active = dfa.ApplyWord(active, pairWord);
        }

        int finalIdx = active.ToIndices()[0];
        return new SynchronizingWordResult(true, true, dfa.ToEventList(word), dfa.States[finalIdx], null);
    }

    /// <summary>
    /// Computes a minimum-length synchronizing (reset) word by breadth-first search on the power-set automaton.
    /// </summary>
    /// <param name="automaton">The deterministic finite automaton.</param>
    /// <param name="maxSubsetStates">Maximum number of subset states explored before aborting.</param>
    /// <returns>A <see cref="SynchronizingWordResult"/> containing a shortest reset word if synchronizing.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="automaton"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxSubsetStates"/> is not positive.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the subset BFS exceeds <paramref name="maxSubsetStates"/>.</exception>
    public static SynchronizingWordResult FindShortestSynchronizingWord(this DFA automaton, int maxSubsetStates = 65536)
    {
        if (maxSubsetStates <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxSubsetStates), "Subset state limit must be positive.");

        var dfa = IndexedDfa.From(automaton);
        int n = dfa.StateCount;
        if (!dfa.IsComplete)
            return new SynchronizingWordResult(false, false, Array.Empty<AbstractEvent>(), null, null);
        if (n == 1)
            return new SynchronizingWordResult(true, true, Array.Empty<AbstractEvent>(), dfa.States[0], null);

        var bfs = BuildPairMergingBfs(dfa, includeMarkingDistinction: false);
        if (!bfs.AllPairsCovered)
        {
            var witness = Tuple.Create(dfa.States[bfs.UncoveredP], dfa.States[bfs.UncoveredQ]);
            return new SynchronizingWordResult(false, true, Array.Empty<AbstractEvent>(), null, witness);
        }

        int m = dfa.AlphabetSize;
        var start = StateSubset.Full(n);
        var parent = new Dictionary<StateSubset, (StateSubset Prev, int Event)>();
        var queue = new Queue<StateSubset>();
        parent[start] = (default, -1);
        queue.Enqueue(start);

        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            for (int e = 0; e < m; e++)
            {
                var next = dfa.ApplyEvent(cur, e);
                if (parent.ContainsKey(next))
                    continue;
                parent[next] = (cur, e);
                if (next.Count == 1)
                {
                    var rev = new List<int>();
                    var node = next;
                    while (true)
                    {
                        var (prev, ev) = parent[node];
                        if (ev < 0) break;
                        rev.Add(ev);
                        node = prev;
                    }
                    rev.Reverse();
                    int finalIdx = next.ToIndices()[0];
                    return new SynchronizingWordResult(true, true, dfa.ToEventList(rev), dfa.States[finalIdx], null);
                }

                if (parent.Count >= maxSubsetStates)
                {
                    throw new InvalidOperationException(
                        $"Shortest synchronizing word BFS exceeded maxSubsetStates ({maxSubsetStates}). " +
                        "Use FindSynchronizingWord for polynomial-time greedy reset word construction.");
                }
                queue.Enqueue(next);
            }
        }

        return new SynchronizingWordResult(false, true, Array.Empty<AbstractEvent>(), null, null);
    }

    /// <summary>
    /// Verifies whether <paramref name="word"/> is a synchronizing (reset) word for <paramref name="automaton"/>.
    /// </summary>
    /// <param name="automaton">The deterministic finite automaton.</param>
    /// <param name="word">The candidate reset word.</param>
    /// <returns><c>true</c> if <paramref name="automaton"/> is complete and <c>|delta(Q, word)| == 1</c>; otherwise <c>false</c>.</returns>
    public static bool IsSynchronizingWord(this DFA automaton, IEnumerable<AbstractEvent> word)
    {
        if (automaton == null) throw new ArgumentNullException(nameof(automaton));
        if (word == null) throw new ArgumentNullException(nameof(word));

        var dfa = IndexedDfa.From(automaton);
        if (!dfa.IsComplete)
            return false;

        var image = ImageOfWord(automaton, word);
        return image.Count == 1;
    }

    /// <summary>
    /// Verifies whether <paramref name="word"/> is a preset homing word for <paramref name="automaton"/>
    /// with respect to state markings (<see cref="AbstractState.IsMarked"/>).
    /// </summary>
    /// <remarks>
    /// The observations include the initial marking and the marking after each letter. See E. F. Moore,
    /// "Gedanken-experiments on sequential machines", <em>Automata Studies</em>, 1956, pp. 129–154.
    /// </remarks>
    /// <param name="automaton">The deterministic finite automaton.</param>
    /// <param name="word">The candidate homing word.</param>
    /// <returns>
    /// <c>true</c> if <paramref name="automaton"/> is complete and observing the sequence of markings during
    /// <paramref name="word"/> uniquely determines the final state; otherwise <c>false</c>.
    /// </returns>
    public static bool IsHomingWord(this DFA automaton, IEnumerable<AbstractEvent> word)
    {
        if (automaton == null) throw new ArgumentNullException(nameof(automaton));
        if (word == null) throw new ArgumentNullException(nameof(word));

        var dfa = IndexedDfa.From(automaton);
        if (!dfa.IsComplete)
            return false;

        int n = dfa.StateCount;
        if (n <= 1)
            return true;

        var eventIndices = new List<int>();
        foreach (var ev in word)
        {
            if (ev == null || !dfa.EventIndex.TryGetValue(ev, out int eIdx))
                throw new ArgumentException($"Event '{ev}' does not belong to automaton '{automaton.Name}'.", nameof(word));
            eventIndices.Add(eIdx);
        }

        // Partition states by initial marking, then iteratively split by marking after each event.
        var blocks = SplitByMarking(dfa, new List<int[]> { Enumerable.Range(0, n).ToArray() });
        for (int i = 0; i < eventIndices.Count; i++)
        {
            int e = eventIndices[i];
            var nextBlocks = new List<int[]>(blocks.Count);
            for (int b = 0; b < blocks.Count; b++)
            {
                var mapped = new HashSet<int>();
                var blk = blocks[b];
                for (int j = 0; j < blk.Length; j++)
                    mapped.Add(dfa.Delta[e][blk[j]]);
                nextBlocks.Add(mapped.ToArray());
            }
            blocks = SplitByMarking(dfa, nextBlocks);
        }

        for (int b = 0; b < blocks.Count; b++)
        {
            if (blocks[b].Length > 1)
                return false;
        }
        return true;
    }

    /// <summary>
    /// Computes a preset homing word for <paramref name="automaton"/> (using state markings as observable outputs)
    /// in <c>O(n^3 + |Sigma| * n^2)</c> time.
    /// </summary>
    /// <remarks>
    /// In a preset experiment the entire input is fixed before observing any output. See E. F. Moore,
    /// "Gedanken-experiments on sequential machines", <em>Automata Studies</em>, 1956, pp. 129–154.
    /// </remarks>
    /// <param name="automaton">The deterministic finite automaton.</param>
    /// <returns>
    /// A <see cref="HomingWordResult"/> containing a preset homing word when one exists, or a witness pair of
    /// distinct states that can neither be merged nor separated by marking.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="automaton"/> is <c>null</c>.</exception>
    public static HomingWordResult FindHomingWord(this DFA automaton)
    {
        var dfa = IndexedDfa.From(automaton);
        int n = dfa.StateCount;
        if (!dfa.IsComplete)
            return new HomingWordResult(false, false, Array.Empty<AbstractEvent>(), null);
        if (n <= 1)
            return new HomingWordResult(true, true, Array.Empty<AbstractEvent>(), null);

        var bfs = BuildPairMergingBfs(dfa, includeMarkingDistinction: true);
        if (!bfs.AllPairsCovered)
        {
            var witness = Tuple.Create(dfa.States[bfs.UncoveredP], dfa.States[bfs.UncoveredQ]);
            return new HomingWordResult(false, true, Array.Empty<AbstractEvent>(), witness);
        }

        var blocks = SplitByMarking(dfa, new List<int[]> { Enumerable.Range(0, n).ToArray() });
        var word = new List<int>();
        var pairWord = new List<int>();

        while (true)
        {
            int bestP = -1;
            int bestQ = -1;
            int bestDist = int.MaxValue;

            for (int b = 0; b < blocks.Count; b++)
            {
                var blk = blocks[b];
                if (blk.Length <= 1)
                    continue;
                for (int i = 0; i < blk.Length; i++)
                {
                    int p = blk[i];
                    for (int j = i + 1; j < blk.Length; j++)
                    {
                        int q = blk[j];
                        int d = bfs.Dist[PairIndex(p, q, n)];
                        if (d < bestDist)
                        {
                            bestDist = d;
                            bestP = p;
                            bestQ = q;
                        }
                    }
                }
            }

            if (bestP < 0)
                break;

            bfs.TracePairWord(bestP, bestQ, n, pairWord);
            for (int i = 0; i < pairWord.Count; i++)
            {
                int e = pairWord[i];
                word.Add(e);
                var nextBlocks = new List<int[]>(blocks.Count);
                for (int b = 0; b < blocks.Count; b++)
                {
                    var mapped = new HashSet<int>();
                    var blk = blocks[b];
                    for (int j = 0; j < blk.Length; j++)
                        mapped.Add(dfa.Delta[e][blk[j]]);
                    nextBlocks.Add(mapped.ToArray());
                }
                blocks = SplitByMarking(dfa, nextBlocks);
            }
        }

        return new HomingWordResult(true, true, dfa.ToEventList(word), null);
    }

    private static List<int[]> SplitByMarking(IndexedDfa dfa, List<int[]> blocks)
    {
        var result = new List<int[]>(blocks.Count);
        var marked = new List<int>();
        var unmarked = new List<int>();
        for (int b = 0; b < blocks.Count; b++)
        {
            var blk = blocks[b];
            if (blk.Length <= 1)
            {
                if (blk.Length == 1)
                    result.Add(blk);
                continue;
            }
            marked.Clear();
            unmarked.Clear();
            for (int i = 0; i < blk.Length; i++)
            {
                if (dfa.States[blk[i]].IsMarked)
                    marked.Add(blk[i]);
                else
                    unmarked.Add(blk[i]);
            }
            if (marked.Count > 0) result.Add(marked.ToArray());
            if (unmarked.Count > 0) result.Add(unmarked.ToArray());
        }
        return result;
    }

    private static int PairIndex(int p, int q, int n)
    {
        if (p > q)
        {
            int tmp = p;
            p = q;
            q = tmp;
        }
        return p * n - (p * (p + 1)) / 2 + (q - p - 1);
    }

    private sealed class PairBfsResult
    {
        public int[] Dist { get; }
        public int[] Letter { get; }
        public int[] NextPair { get; }
        public bool AllPairsCovered { get; }
        public int UncoveredP { get; }
        public int UncoveredQ { get; }

        public PairBfsResult(int[] dist, int[] letter, int[] nextPair, bool allCovered, int uncoveredP, int uncoveredQ)
        {
            Dist = dist;
            Letter = letter;
            NextPair = nextPair;
            AllPairsCovered = allCovered;
            UncoveredP = uncoveredP;
            UncoveredQ = uncoveredQ;
        }

        public void TracePairWord(int p, int q, int n, List<int> buffer)
        {
            buffer.Clear();
            int idx = PairIndex(p, q, n);
            while (idx >= 0 && Letter[idx] >= 0)
            {
                buffer.Add(Letter[idx]);
                idx = NextPair[idx];
            }
        }
    }

    private static PairBfsResult BuildPairMergingBfs(IndexedDfa dfa, bool includeMarkingDistinction)
    {
        int n = dfa.StateCount;
        int m = dfa.AlphabetSize;
        int totalPairs = n * (n - 1) / 2;

        var dist = new int[totalPairs];
        var letter = new int[totalPairs];
        var nextPair = new int[totalPairs];
        for (int i = 0; i < totalPairs; i++)
        {
            dist[i] = -1;
            letter[i] = -1;
            nextPair[i] = -1;
        }

        var queueP = new Queue<int>();
        var queueQ = new Queue<int>();
        int covered = 0;

        // Distance-0 seed for homing: pairs already distinguished by state marking.
        if (includeMarkingDistinction)
        {
            for (int p = 0; p < n; p++)
            {
                bool mp = dfa.States[p].IsMarked;
                for (int q = p + 1; q < n; q++)
                {
                    if (mp != dfa.States[q].IsMarked)
                    {
                        int idx = PairIndex(p, q, n);
                        dist[idx] = 0;
                        covered++;
                        queueP.Enqueue(p);
                        queueQ.Enqueue(q);
                    }
                }
            }
        }

        // Distance-1 seed: pairs directly merged by a single letter.
        for (int e = 0; e < m; e++)
        {
            var pre = dfa.PreImages[e];
            for (int dest = 0; dest < n; dest++)
            {
                var inc = pre[dest];
                if (inc.Length < 2)
                    continue;
                for (int i = 0; i < inc.Length; i++)
                {
                    int p = inc[i];
                    for (int j = i + 1; j < inc.Length; j++)
                    {
                        int q = inc[j];
                        int idx = PairIndex(p, q, n);
                        if (dist[idx] < 0)
                        {
                            dist[idx] = 1;
                            letter[idx] = e;
                            nextPair[idx] = -1;
                            covered++;
                            queueP.Enqueue(p);
                            queueQ.Enqueue(q);
                        }
                    }
                }
            }
        }

        // Backward BFS through the inverse pair graph.
        while (queueP.Count > 0)
        {
            int u = queueP.Dequeue();
            int v = queueQ.Dequeue();
            int uvIdx = PairIndex(u, v, n);
            int nextDist = dist[uvIdx] + 1;

            for (int e = 0; e < m; e++)
            {
                var preU = dfa.PreImages[e][u];
                if (preU.Length == 0)
                    continue;
                var preV = dfa.PreImages[e][v];
                if (preV.Length == 0)
                    continue;

                for (int i = 0; i < preU.Length; i++)
                {
                    int p = preU[i];
                    for (int j = 0; j < preV.Length; j++)
                    {
                        int q = preV[j];
                        if (p == q)
                            continue;
                        int pqIdx = PairIndex(p, q, n);
                        if (dist[pqIdx] < 0)
                        {
                            dist[pqIdx] = nextDist;
                            letter[pqIdx] = e;
                            nextPair[pqIdx] = uvIdx;
                            covered++;
                            queueP.Enqueue(p);
                            queueQ.Enqueue(q);
                        }
                    }
                }
            }
        }

        if (covered == totalPairs)
            return new PairBfsResult(dist, letter, nextPair, true, -1, -1);

        int uncP = -1;
        int uncQ = -1;
        for (int p = 0; p < n && uncP < 0; p++)
        {
            for (int q = p + 1; q < n; q++)
            {
                if (dist[PairIndex(p, q, n)] < 0)
                {
                    uncP = p;
                    uncQ = q;
                    break;
                }
            }
        }

        return new PairBfsResult(dist, letter, nextPair, false, uncP, uncQ);
    }
}
