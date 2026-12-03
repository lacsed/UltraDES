using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES;

using DFA = DeterministicFiniteAutomaton;

partial class DeterministicFiniteAutomaton
{
    // Safe upper bounds below CLR max array length so array growth and index math
    // never silently wrap around 32-bit signed integers.
    private const int MaxArrayLength = 0x7FEFFFFF;
    private const int MaxProductStates = MaxArrayLength - 1; // outOffsets needs numStates + 1
    private const int MaxProductEdges = MaxArrayLength;

    private readonly struct FlattenedDfa
    {
        public readonly int StateCount;
        public readonly bool[] IsMarked;
        public readonly bool[] LocalCoaccessible;
        public readonly int[] OutOffsets;
        public readonly int[] OutEvents;
        public readonly int[] OutDests;
        public readonly int BitsRequired;

        public FlattenedDfa(
            int stateCount,
            bool[] isMarked,
            bool[] localCoaccessible,
            int[] outOffsets,
            int[] outEvents,
            int[] outDests,
            int bitsRequired)
        {
            StateCount = stateCount;
            IsMarked = isMarked;
            LocalCoaccessible = localCoaccessible;
            OutOffsets = outOffsets;
            OutEvents = outEvents;
            OutDests = outDests;
            BitsRequired = bitsRequired;
        }
    }

    private readonly struct PackedTupleKey
    {
        public readonly uint[] Words;

        public PackedTupleKey(uint[] words) => Words = words;
    }

    private sealed class PackedTupleKeyComparer : IEqualityComparer<PackedTupleKey>
    {
        public static readonly PackedTupleKeyComparer Instance = new();

        public bool Equals(PackedTupleKey x, PackedTupleKey y)
        {
            var a = x.Words;
            var b = y.Words;
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Length != b.Length) return false;
            for (var i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i]) return false;
            }

            return true;
        }

        public int GetHashCode(PackedTupleKey obj)
        {
            var words = obj.Words;
            if (words == null) return 0;
            unchecked
            {
                var h = 2166136261U;
                for (var i = 0; i < words.Length; i++)
                {
                    h ^= words[i];
                    h *= 16777619U;
                }

                return (int)h;
            }
        }
    }

    /// <summary>
    /// Single-threaded on-the-fly nonblocking check of the synchronous product of the given supervisors.
    /// Does not mutate any input DFA.
    /// </summary>
    /// <remarks>
    /// Deliberate difference from legacy <see cref="IsConflictingFullComposition"/>: for a single
    /// supervisor (k = 1), this method evaluates nonblocking on the accessible part only (matching
    /// the semantics for k &gt;= 2) rather than counting unreachable blocking states, and never mutates
    /// input automata. This difference is irrelevant for trimmed/accessible supervisors.
    /// </remarks>
    private static bool IsConflictingOnTheFly(DFA[] supervisors)
    {
        var k = supervisors.Length;
        for (var i = 0; i < k; i++)
        {
            if (supervisors[i] == null)
                throw new ArgumentNullException(nameof(supervisors), "Supervisor collection cannot contain null elements.");
        }

        var components = new FlattenedDfa[k];
        var eventToId = new Dictionary<AbstractEvent, int>();
        var eventNeedList = new List<int>();
        var lastDfaSeenEvent = new List<int>();

        int RegisterEvent(AbstractEvent ev, int dfaIndex)
        {
            if (!eventToId.TryGetValue(ev, out var globalId))
            {
                globalId = eventNeedList.Count;
                eventToId.Add(ev, globalId);
                eventNeedList.Add(1);
                lastDfaSeenEvent.Add(dfaIndex);
            }
            else if (lastDfaSeenEvent[globalId] != dfaIndex)
            {
                lastDfaSeenEvent[globalId] = dfaIndex;
                eventNeedList[globalId]++;
            }

            return globalId;
        }

        long totalBits = 0;

        for (var i = 0; i < k; i++)
        {
            var dfa = supervisors[i];
            if (!TryFlattenDfa(dfa, i, RegisterEvent, out var flattened))
                return true; // Early exit: empty DFA, no marked state, or initial state not locally coaccessible.

            components[i] = flattened;
            totalBits += flattened.BitsRequired;
        }

        if (k == 1)
            return IsSingleComponentBlocking(components[0]);

        var eventNeed = eventNeedList.ToArray();
        return totalBits <= 64
            ? IsProductBlockingPacked64(components, eventNeed)
            : IsProductBlockingPackedMultiWord(components, eventNeed);
    }

    private static bool TryFlattenDfa(
        DFA dfa,
        int dfaIndex,
        Func<AbstractEvent, int, int> registerEvent,
        out FlattenedDfa flattened)
    {
        int stateCount;
        bool[] isMarked;
        int[] outOffsets;
        int[] outEvents;
        int[] outDests;

        // Fast path: single-component DFA with no _validStates filter.
        // In this representation index 0 of _statesList[0] is guaranteed to be the initial state
        // (enforced by constructors, Minimize, and InitialState = ComposeState(new int[1])).
        if (dfa._statesList.Count == 1 && dfa._validStates == null)
        {
            var states = dfa._statesList[0];
            stateCount = states.Length;
            if (stateCount == 0 || dfa.IsEmpty())
            {
                flattened = default;
                return false;
            }

            isMarked = new bool[stateCount];
            var hasMarked = false;
            for (var s = 0; s < stateCount; s++)
            {
                if (states[s].IsMarked)
                {
                    isMarked[s] = true;
                    hasMarked = true;
                }
            }

            // Early exit (a): component has no marked states at all.
            if (!hasMarked)
            {
                flattened = default;
                return false;
            }

            var localEvents = dfa._eventsUnion;
            var localToGlobal = new int[localEvents.Length];
            for (var e = 0; e < localEvents.Length; e++)
                localToGlobal[e] = registerEvent(localEvents[e], dfaIndex);

            var adj = dfa._adjacencyList[0];
            outOffsets = new int[stateCount + 1];
            var initialEdgeCap = Math.Max(16, stateCount * 2);
            if (initialEdgeCap > MaxProductEdges)
                initialEdgeCap = MaxProductEdges;
            outEvents = new int[initialEdgeCap];
            outDests = new int[initialEdgeCap];
            var edgeCount = 0;

            for (var s = 0; s < stateCount; s++)
            {
                outOffsets[s] = edgeCount;
                var transitions = adj[s];
                for (var j = 0; j < transitions.Count; j++)
                {
                    if (edgeCount >= MaxProductEdges)
                        throw new InvalidOperationException("Automaton transition table is too large.");

                    if (edgeCount >= outEvents.Length)
                    {
                        var nextCap = ComputeNextCapacity(outEvents.Length, edgeCount + 1, MaxProductEdges);
                        Array.Resize(ref outEvents, nextCap);
                        Array.Resize(ref outDests, nextCap);
                    }

                    var (localEv, dest) = transitions[j];
                    outEvents[edgeCount] = localToGlobal[localEv];
                    outDests[edgeCount] = dest;
                    edgeCount++;
                }
            }

            outOffsets[stateCount] = edgeCount;
        }
        else
        {
            // Fallback path for multi-component DFAs or DFAs with _validStates != null.
            if (dfa.IsEmpty())
            {
                flattened = default;
                return false;
            }

            var initial = dfa.InitialState;
            if (initial == null)
            {
                flattened = default;
                return false;
            }

            var stateList = new List<AbstractState>();
            var stateToId = new Dictionary<AbstractState, int>();
            var initialFound = false;

            foreach (var st in dfa.States)
            {
                if (stateToId.ContainsKey(st))
                    continue;

                if (!initialFound && st == initial)
                {
                    initialFound = true;
                    if (stateList.Count > 0)
                    {
                        var oldZero = stateList[0];
                        var movedIdx = stateList.Count;
                        stateList[0] = st;
                        stateList.Add(oldZero);
                        stateToId[st] = 0;
                        stateToId[oldZero] = movedIdx;
                    }
                    else
                    {
                        stateList.Add(st);
                        stateToId[st] = 0;
                    }
                }
                else
                {
                    stateToId[st] = stateList.Count;
                    stateList.Add(st);
                }
            }

            stateCount = stateList.Count;
            if (!initialFound || stateCount == 0)
            {
                flattened = default;
                return false;
            }

            isMarked = new bool[stateCount];
            var hasMarked = false;
            for (var s = 0; s < stateCount; s++)
            {
                if (stateList[s].IsMarked)
                {
                    isMarked[s] = true;
                    hasMarked = true;
                }
            }

            if (!hasMarked)
            {
                flattened = default;
                return false;
            }

            foreach (var ev in dfa.Events)
                registerEvent(ev, dfaIndex);

            var outCounts = new int[stateCount];
            var rawOrigins = new List<int>();
            var rawEvents = new List<int>();
            var rawDests = new List<int>();

            foreach (var tr in dfa.Transitions)
            {
                if (!stateToId.TryGetValue(tr.Origin, out var u) || !stateToId.TryGetValue(tr.Destination, out var v))
                    continue;

                if (rawOrigins.Count >= MaxProductEdges)
                    throw new InvalidOperationException("Automaton transition table is too large.");

                var globalEv = registerEvent(tr.Trigger, dfaIndex);
                rawOrigins.Add(u);
                rawEvents.Add(globalEv);
                rawDests.Add(v);
                outCounts[u]++;
            }

            var totalEdges = rawOrigins.Count;
            outOffsets = new int[stateCount + 1];
            for (var s = 0; s < stateCount; s++)
                outOffsets[s + 1] = outOffsets[s] + outCounts[s];

            outEvents = new int[totalEdges];
            outDests = new int[totalEdges];
            var cursor = outCounts; // Reuse outCounts as write cursor.
            Array.Copy(outOffsets, cursor, stateCount);

            for (var idx = 0; idx < totalEdges; idx++)
            {
                var pos = cursor[rawOrigins[idx]]++;
                outEvents[pos] = rawEvents[idx];
                outDests[pos] = rawDests[idx];
            }
        }

        // Early exit (b): compute local coaccessibility over this component's own transitions.
        var localCoacc = ComputeLocalCoaccessible(stateCount, isMarked, outOffsets, outDests);
        if (!localCoacc[0])
        {
            flattened = default;
            return false;
        }

        flattened = new FlattenedDfa(
            stateCount,
            isMarked,
            localCoacc,
            outOffsets,
            outEvents,
            outDests,
            ComputeBitsRequired(stateCount));
        return true;
    }

    private static bool[] ComputeLocalCoaccessible(int stateCount, bool[] isMarked, int[] outOffsets, int[] outDests)
    {
        var edgeCount = outOffsets[stateCount];
        var revCounts = new int[stateCount];
        for (var idx = 0; idx < edgeCount; idx++)
            revCounts[outDests[idx]]++;

        var revOffsets = new int[stateCount + 1];
        for (var s = 0; s < stateCount; s++)
            revOffsets[s + 1] = revOffsets[s] + revCounts[s];

        var revOrigins = new int[edgeCount];
        var revCursor = revCounts;
        Array.Copy(revOffsets, revCursor, stateCount);

        for (var u = 0; u < stateCount; u++)
        {
            for (int idx = outOffsets[u], end = outOffsets[u + 1]; idx < end; idx++)
                revOrigins[revCursor[outDests[idx]]++] = u;
        }

        var coacc = new bool[stateCount];
        var queue = new int[stateCount];
        int head = 0, tail = 0;

        for (var s = 0; s < stateCount; s++)
        {
            if (isMarked[s])
            {
                coacc[s] = true;
                queue[tail++] = s;
            }
        }

        while (head < tail)
        {
            var v = queue[head++];
            for (int idx = revOffsets[v], end = revOffsets[v + 1]; idx < end; idx++)
            {
                var u = revOrigins[idx];
                if (!coacc[u])
                {
                    coacc[u] = true;
                    queue[tail++] = u;
                }
            }
        }

        return coacc;
    }

    private static bool IsSingleComponentBlocking(in FlattenedDfa comp)
    {
        // comp.LocalCoaccessible[0] is already verified true before calling this method.
        var visited = new bool[comp.StateCount];
        var queue = new int[comp.StateCount];
        int head = 0, tail = 0;
        visited[0] = true;
        queue[tail++] = 0;

        while (head < tail)
        {
            var u = queue[head++];
            for (int idx = comp.OutOffsets[u], end = comp.OutOffsets[u + 1]; idx < end; idx++)
            {
                var v = comp.OutDests[idx];
                if (!visited[v])
                {
                    if (!comp.LocalCoaccessible[v])
                        return true;
                    visited[v] = true;
                    queue[tail++] = v;
                }
            }
        }

        return false;
    }

    private static bool IsProductBlockingPacked64(FlattenedDfa[] components, int[] eventNeed)
    {
        var k = components.Length;
        var numEvents = eventNeed.Length;
        var shifts = new int[k];
        var masks = new ulong[k];
        var bitPos = 0;
        for (var i = 0; i < k; i++)
        {
            shifts[i] = bitPos;
            var w = components[i].BitsRequired;
            masks[i] = (1UL << w) - 1UL;
            bitPos += w;
        }

        var initMarked = true;
        for (var i = 0; i < k; i++)
        {
            if (!components[i].IsMarked[0])
            {
                initMarked = false;
                break;
            }
        }

        var visited = new Dictionary<ulong, int>(1024) { { 0UL, 0 } };
        var stateKeys = new ulong[1024];
        stateKeys[0] = 0UL;
        var outOffsets = new int[1025];
        var outDests = new int[2048];
        var markedIds = new List<int>();
        if (initMarked)
            markedIds.Add(0);

        var numStates = 1;
        var edgeCount = 0;

        var eventCount = new int[numEvents];
        var eventXorDelta = new ulong[numEvents];
        var touchedEvents = new int[numEvents];

        for (var head = 0; head < numStates; head++)
        {
            var curKey = stateKeys[head];
            outOffsets[head] = edgeCount;
            var touchedCount = 0;

            for (var i = 0; i < k; i++)
            {
                var shift = shifts[i];
                var s = (int)((curKey >> shift) & masks[i]);
                ref readonly var comp = ref components[i];
                var start = comp.OutOffsets[s];
                var end = comp.OutOffsets[s + 1];
                var sUlong = (ulong)s;

                for (var idx = start; idx < end; idx++)
                {
                    var e = comp.OutEvents[idx];
                    var dest = comp.OutDests[idx];
                    var delta = (sUlong ^ (ulong)dest) << shift;
                    var cnt = eventCount[e];
                    if (cnt == 0)
                    {
                        touchedEvents[touchedCount++] = e;
                        eventXorDelta[e] = delta;
                    }
                    else
                    {
                        eventXorDelta[e] ^= delta;
                    }

                    eventCount[e] = cnt + 1;
                }
            }

            for (var t = 0; t < touchedCount; t++)
            {
                var e = touchedEvents[t];
                var cnt = eventCount[e];
                eventCount[e] = 0;
                if (cnt != eventNeed[e])
                    continue;

                var nextKey = curKey ^ eventXorDelta[e];
                if (!visited.TryGetValue(nextKey, out var nextId))
                {
                    var allMarked = true;
                    for (var i = 0; i < k; i++)
                    {
                        var si = (int)((nextKey >> shifts[i]) & masks[i]);
                        if (!components[i].LocalCoaccessible[si])
                            return true; // Sound early exit: reachable tuple has non-coaccessible component.
                        if (allMarked && !components[i].IsMarked[si])
                            allMarked = false;
                    }

                    if (numStates >= MaxProductStates)
                        throw new InvalidOperationException("Product too large: state count exceeds supported limit.");

                    nextId = numStates++;
                    if (nextId >= stateKeys.Length)
                        Array.Resize(ref stateKeys, ComputeNextCapacity(stateKeys.Length, nextId + 1, MaxProductStates));
                    if (numStates >= outOffsets.Length)
                        Array.Resize(ref outOffsets, ComputeNextCapacity(outOffsets.Length, numStates + 1, MaxArrayLength));

                    stateKeys[nextId] = nextKey;
                    visited.Add(nextKey, nextId);
                    if (allMarked)
                        markedIds.Add(nextId);
                }

                if (nextId != head)
                {
                    if (edgeCount >= MaxProductEdges)
                        throw new InvalidOperationException("Product too large: edge count exceeds supported limit.");
                    if (edgeCount >= outDests.Length)
                        Array.Resize(ref outDests, ComputeNextCapacity(outDests.Length, edgeCount + 1, MaxProductEdges));
                    outDests[edgeCount++] = nextId;
                }
            }
        }

        outOffsets[numStates] = edgeCount;

        // Release forward lookup structures before building reverse CSR.
        visited = null;
        stateKeys = null;

        return HasUnreachableFromMarked(numStates, edgeCount, outOffsets, outDests, markedIds);
    }

    private static bool IsProductBlockingPackedMultiWord(FlattenedDfa[] components, int[] eventNeed)
    {
        var k = components.Length;
        var numEvents = eventNeed.Length;
        var wordIdx = new int[k];
        var bitShift = new int[k];
        var bitMask = new uint[k];

        var curWord = 0;
        var curBit = 0;
        for (var i = 0; i < k; i++)
        {
            var w = components[i].BitsRequired;
            if (curBit + w > 32)
            {
                curWord = checked(curWord + 1);
                curBit = 0;
            }

            wordIdx[i] = curWord;
            bitShift[i] = curBit;
            bitMask[i] = (1U << w) - 1U;
            curBit += w;
        }

        var tupleWords = checked(curWord + 1);

        var initMarked = true;
        for (var i = 0; i < k; i++)
        {
            if (!components[i].IsMarked[0])
            {
                initMarked = false;
                break;
            }
        }

        var initWords = new uint[tupleWords];
        var visited = new Dictionary<PackedTupleKey, int>(1024, PackedTupleKeyComparer.Instance)
        {
            { new PackedTupleKey(initWords), 0 }
        };
        var stateTuples = new uint[1024][];
        stateTuples[0] = initWords;
        var outOffsets = new int[1025];
        var outDests = new int[2048];
        var markedIds = new List<int>();
        if (initMarked)
            markedIds.Add(0);

        var numStates = 1;
        var edgeCount = 0;

        var curState = new int[k];
        var eventCount = new int[numEvents];
        var eventHead = new int[numEvents];
        var touchedEvents = new int[numEvents];
        var listCap = Math.Max(64, k * 4);
        var listComp = new int[listCap];
        var listDest = new int[listCap];
        var listNext = new int[listCap];
        var scratchWords = new uint[tupleWords];
        var scratchKey = new PackedTupleKey(scratchWords);

        for (var head = 0; head < numStates; head++)
        {
            var curWords = stateTuples[head];
            outOffsets[head] = edgeCount;
            var touchedCount = 0;
            var listCount = 0;

            for (var i = 0; i < k; i++)
            {
                var s = (int)((curWords[wordIdx[i]] >> bitShift[i]) & bitMask[i]);
                curState[i] = s;
                ref readonly var comp = ref components[i];
                var start = comp.OutOffsets[s];
                var end = comp.OutOffsets[s + 1];

                for (var idx = start; idx < end; idx++)
                {
                    var e = comp.OutEvents[idx];
                    var dest = comp.OutDests[idx];
                    var cnt = eventCount[e];
                    if (cnt == 0)
                    {
                        touchedEvents[touchedCount++] = e;
                        eventHead[e] = -1;
                    }

                    eventCount[e] = cnt + 1;

                    if (listCount >= listComp.Length)
                    {
                        var nextCap = ComputeNextCapacity(listComp.Length, listCount + 1, MaxArrayLength);
                        Array.Resize(ref listComp, nextCap);
                        Array.Resize(ref listDest, nextCap);
                        Array.Resize(ref listNext, nextCap);
                    }

                    listComp[listCount] = i;
                    listDest[listCount] = dest;
                    listNext[listCount] = eventHead[e];
                    eventHead[e] = listCount++;
                }
            }

            for (var t = 0; t < touchedCount; t++)
            {
                var e = touchedEvents[t];
                var cnt = eventCount[e];
                eventCount[e] = 0;
                if (cnt != eventNeed[e])
                    continue;

                Array.Copy(curWords, scratchWords, tupleWords);
                for (var node = eventHead[e]; node != -1; node = listNext[node])
                {
                    var ci = listComp[node];
                    var dest = listDest[node];
                    if (!components[ci].LocalCoaccessible[dest])
                        return true; // Sound early exit: reachable tuple has non-coaccessible component.

                    scratchWords[wordIdx[ci]] ^= ((uint)curState[ci] ^ (uint)dest) << bitShift[ci];
                }

                if (!visited.TryGetValue(scratchKey, out var nextId))
                {
                    var allMarked = true;
                    for (var i = 0; i < k; i++)
                    {
                        var si = (int)((scratchWords[wordIdx[i]] >> bitShift[i]) & bitMask[i]);
                        if (!components[i].IsMarked[si])
                        {
                            allMarked = false;
                            break;
                        }
                    }

                    if (numStates >= MaxProductStates)
                        throw new InvalidOperationException("Product too large: state count exceeds supported limit.");

                    nextId = numStates++;
                    if (nextId >= stateTuples.Length)
                        Array.Resize(ref stateTuples, ComputeNextCapacity(stateTuples.Length, nextId + 1, MaxProductStates));
                    if (numStates >= outOffsets.Length)
                        Array.Resize(ref outOffsets, ComputeNextCapacity(outOffsets.Length, numStates + 1, MaxArrayLength));

                    var ownedWords = new uint[tupleWords];
                    Array.Copy(scratchWords, ownedWords, tupleWords);
                    stateTuples[nextId] = ownedWords;
                    visited.Add(new PackedTupleKey(ownedWords), nextId);
                    if (allMarked)
                        markedIds.Add(nextId);
                }

                if (nextId != head)
                {
                    if (edgeCount >= MaxProductEdges)
                        throw new InvalidOperationException("Product too large: edge count exceeds supported limit.");
                    if (edgeCount >= outDests.Length)
                        Array.Resize(ref outDests, ComputeNextCapacity(outDests.Length, edgeCount + 1, MaxProductEdges));
                    outDests[edgeCount++] = nextId;
                }
            }
        }

        outOffsets[numStates] = edgeCount;

        visited = null;
        stateTuples = null;

        return HasUnreachableFromMarked(numStates, edgeCount, outOffsets, outDests, markedIds);
    }

    private static bool HasUnreachableFromMarked(
        int numStates,
        int edgeCount,
        int[] outOffsets,
        int[] outDests,
        List<int> markedIds)
    {
        if (markedIds.Count == 0)
            return true;
        if (markedIds.Count == numStates)
            return false;

        var revCounts = new int[numStates];
        for (var idx = 0; idx < edgeCount; idx++)
            revCounts[outDests[idx]]++;

        var revOffsets = new int[numStates + 1];
        for (var s = 0; s < numStates; s++)
            revOffsets[s + 1] = revOffsets[s] + revCounts[s];

        var revOrigins = new int[edgeCount];
        var revCursor = revCounts;
        Array.Copy(revOffsets, revCursor, numStates);

        for (var u = 0; u < numStates; u++)
        {
            for (int idx = outOffsets[u], end = outOffsets[u + 1]; idx < end; idx++)
                revOrigins[revCursor[outDests[idx]]++] = u;
        }

        var coreachable = new bool[numStates];
        var queue = new int[numStates];
        int qHead = 0, qTail = 0;

        for (var i = 0; i < markedIds.Count; i++)
        {
            var m = markedIds[i];
            if (!coreachable[m])
            {
                coreachable[m] = true;
                queue[qTail++] = m;
            }
        }

        while (qHead < qTail)
        {
            var v = queue[qHead++];
            for (int idx = revOffsets[v], end = revOffsets[v + 1]; idx < end; idx++)
            {
                var u = revOrigins[idx];
                if (!coreachable[u])
                {
                    coreachable[u] = true;
                    queue[qTail++] = u;
                }
            }
        }

        return qTail < numStates;
    }

    private static int ComputeBitsRequired(int stateCount)
    {
        if (stateCount <= 2)
            return 1;

        var maxIndex = (uint)(stateCount - 1);
        var bits = 0;
        while (maxIndex != 0)
        {
            bits++;
            maxIndex >>= 1;
        }

        return bits;
    }

    private static int ComputeNextCapacity(int currentLength, int required, int maxLimit)
    {
        if (required > maxLimit)
            throw new InvalidOperationException("Product too large: capacity exceeds supported limit.");

        var doubled = (long)currentLength * 2;
        if (doubled < required)
            doubled = required;
        if (doubled > maxLimit)
            doubled = maxLimit;
        return (int)doubled;
    }
}
