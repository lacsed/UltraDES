using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraDES;

using DFA = DeterministicFiniteAutomaton;

partial class DeterministicFiniteAutomaton
{
    private const int CompositionalTauEvent = -1;

    private sealed class ComponentLts
    {
        public int StateCount;
        public int InitialState;
        public bool[] IsMarked;
        public List<(int Origin, int EventId, int Dest)> Transitions;
        public HashSet<int> Alphabet;

        public ComponentLts(
            int stateCount,
            int initialState,
            bool[] isMarked,
            List<(int Origin, int EventId, int Dest)> transitions,
            HashSet<int> alphabet)
        {
            StateCount = stateCount;
            InitialState = initialState;
            IsMarked = isMarked;
            Transitions = transitions;
            Alphabet = alphabet;
        }
    }

    /// <summary>
    /// Determines whether the modular system formed by the synchronous product of
    /// <paramref name="supervisors"/> is conflicting (blocking), using compositional
    /// conflict-preserving abstraction.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Verifies the exact same nonblocking property as <see cref="IsConflicting(IEnumerable{DFA})"/>:
    /// returns <c>true</c> if and only if some reachable state of the synchronous product of all
    /// components cannot reach any marked composite state, where each event synchronizes all
    /// components whose alphabet (<see cref="Events"/>) contains it and a composite state is marked
    /// if and only if every component is in a marked state. Input automata are never mutated.
    /// </para>
    /// <para>
    /// <b>Conflict-preserving abstraction rules</b>:
    /// <list type="number">
    ///   <item><description>
    ///     <b>Local-event hiding</b>: events belonging to only one remaining component's alphabet
    ///     are replaced by the silent action <c>tau</c> (which never synchronizes with other components).
    ///   </description></item>
    ///   <item><description>
    ///     <b>Accessibility restriction</b>: unreachable states and their transitions are removed
    ///     while preserving the component's visible alphabet.
    ///   </description></item>
    ///   <item><description>
    ///     <b>Blocking-state merging</b>: all states unable to reach any marked state (via visible
    ///     or <c>tau</c> transitions) are merged into a single unmarked dead state with no outgoing
    ///     transitions (retaining incoming transitions); if the initial state cannot reach a marked
    ///     state, the entire system is immediately reported as conflicting.
    ///   </description></item>
    ///   <item><description>
    ///     <b>Observation-equivalence quotient</b>: computes the coarsest weak bisimulation
    ///     partition with marking encoded as a visible <c>omega</c> self-loop on every marked state,
    ///     and replaces the component by its quotient (dropping <c>tau</c> self-loops; a block is
    ///     marked iff it contains a marked state).
    ///   </description></item>
    ///   <item><description>
    ///     <b>Disjoint-component elimination</b>: any component sharing no visible event with any
    ///     other remaining component is verified independently and removed if nonblocking.
    ///   </description></item>
    /// </list>
    /// </para>
    /// <para>
    /// <b>Composition heuristic</b>: while multiple components remain and every component shares
    /// at least one visible event with another, the pair <c>(i, j)</c> sharing at least one event
    /// that minimizes <c>|Q_i| * |Q_j|</c> is chosen (breaking ties by larger number of shared
    /// events, then smaller component indices), composed into its reachable synchronous product,
    /// hidden, simplified, and substituted back into the system.
    /// </para>
    /// <para>
    /// <b>Guarantee and complexity</b>: because every applied rule preserves conflict equivalence,
    /// the returned value is guaranteed to match <see cref="IsConflicting(IEnumerable{DFA})"/> on
    /// all valid inputs (including edge cases). Worst-case time and space remain exponential in the
    /// number of components (as in monolithic verification), and each observation-equivalence
    /// abstraction costs <c>O(n^3)</c> in the worst case for a component with <c>n</c> states;
    /// however, hiding and abstraction typically keep intermediate state spaces far smaller than
    /// the monolithic product on loosely coupled modular systems.
    /// </para>
    /// <para>
    /// References:
    /// <list type="bullet">
    ///   <item><description>H. Flordal and R. Malik, "Compositional verification in supervisory control," <em>SIAM Journal on Control and Optimization</em>, vol. 48, no. 3, pp. 1914–1938, 2009.</description></item>
    ///   <item><description>R. Malik, D. Streader, and S. Reeves, "Conflicts and fair testing," <em>International Journal of Foundations of Computer Science</em>, vol. 17, no. 4, pp. 797–814, 2006.</description></item>
    ///   <item><description>P. N. Pena, J. E. R. Cury, and S. Lafortune, "Verification of nonconflict of supervisors using abstractions," <em>IEEE Transactions on Automatic Control</em>, vol. 54, no. 12, pp. 2803–2815, 2009.</description></item>
    /// </list>
    /// </para>
    /// </remarks>
    /// <param name="supervisors">An enumerable collection of supervisor DFAs.</param>
    /// <returns>
    /// <c>true</c> if the synchronous product of <paramref name="supervisors"/> is blocking
    /// (conflicting); otherwise, <c>false</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="supervisors"/> is <c>null</c> or contains a <c>null</c> element.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="supervisors"/> contains no elements.
    /// </exception>
    public static bool IsConflictingCompositional(IEnumerable<DFA> supervisors) =>
        IsConflictingCompositional(supervisors, out _);

    /// <summary>
    /// Determines whether the modular system formed by the synchronous product of
    /// <paramref name="supervisors"/> is conflicting (blocking), using compositional
    /// conflict-preserving abstraction, and reports the largest intermediate state count
    /// encountered during verification.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Verifies the exact same nonblocking property as <see cref="IsConflicting(IEnumerable{DFA})"/>:
    /// returns <c>true</c> if and only if some reachable state of the synchronous product of all
    /// components cannot reach any marked composite state, where each event synchronizes all
    /// components whose alphabet (<see cref="Events"/>) contains it and a composite state is marked
    /// if and only if every component is in a marked state. Input automata are never mutated.
    /// </para>
    /// <para>
    /// <b>Conflict-preserving abstraction rules</b>:
    /// <list type="number">
    ///   <item><description>
    ///     <b>Local-event hiding</b>: events belonging to only one remaining component's alphabet
    ///     are replaced by the silent action <c>tau</c> (which never synchronizes with other components).
    ///   </description></item>
    ///   <item><description>
    ///     <b>Accessibility restriction</b>: unreachable states and their transitions are removed
    ///     while preserving the component's visible alphabet.
    ///   </description></item>
    ///   <item><description>
    ///     <b>Blocking-state merging</b>: all states unable to reach any marked state (via visible
    ///     or <c>tau</c> transitions) are merged into a single unmarked dead state with no outgoing
    ///     transitions (retaining incoming transitions); if the initial state cannot reach a marked
    ///     state, the entire system is immediately reported as conflicting.
    ///   </description></item>
    ///   <item><description>
    ///     <b>Observation-equivalence quotient</b>: computes the coarsest weak bisimulation
    ///     partition with marking encoded as a visible <c>omega</c> self-loop on every marked state,
    ///     and replaces the component by its quotient (dropping <c>tau</c> self-loops; a block is
    ///     marked iff it contains a marked state).
    ///   </description></item>
    ///   <item><description>
    ///     <b>Disjoint-component elimination</b>: any component sharing no visible event with any
    ///     other remaining component is verified independently and removed if nonblocking.
    ///   </description></item>
    /// </list>
    /// </para>
    /// <para>
    /// <b>Composition heuristic</b>: while multiple components remain and every component shares
    /// at least one visible event with another, the pair <c>(i, j)</c> sharing at least one event
    /// that minimizes <c>|Q_i| * |Q_j|</c> is chosen (breaking ties by larger number of shared
    /// events, then smaller component indices), composed into its reachable synchronous product,
    /// hidden, simplified, and substituted back into the system.
    /// </para>
    /// <para>
    /// <b>Guarantee and complexity</b>: because every applied rule preserves conflict equivalence,
    /// the returned value is guaranteed to match <see cref="IsConflicting(IEnumerable{DFA})"/> on
    /// all valid inputs (including edge cases). Worst-case time and space remain exponential in the
    /// number of components (as in monolithic verification), and each observation-equivalence
    /// abstraction costs <c>O(n^3)</c> in the worst case for a component with <c>n</c> states;
    /// however, hiding and abstraction typically keep intermediate state spaces far smaller than
    /// the monolithic product on loosely coupled modular systems.
    /// </para>
    /// <para>
    /// References:
    /// <list type="bullet">
    ///   <item><description>H. Flordal and R. Malik, "Compositional verification in supervisory control," <em>SIAM Journal on Control and Optimization</em>, vol. 48, no. 3, pp. 1914–1938, 2009.</description></item>
    ///   <item><description>R. Malik, D. Streader, and S. Reeves, "Conflicts and fair testing," <em>International Journal of Foundations of Computer Science</em>, vol. 17, no. 4, pp. 797–814, 2006.</description></item>
    ///   <item><description>P. N. Pena, J. E. R. Cury, and S. Lafortune, "Verification of nonconflict of supervisors using abstractions," <em>IEEE Transactions on Automatic Control</em>, vol. 54, no. 12, pp. 2803–2815, 2009.</description></item>
    /// </list>
    /// </para>
    /// </remarks>
    /// <param name="supervisors">An enumerable collection of supervisor DFAs.</param>
    /// <param name="largestIntermediateStates">
    /// Receives the largest number of states of any automaton handled during the run (each initial
    /// accessible component entering abstraction and each synchronous product before abstraction).
    /// </param>
    /// <returns>
    /// <c>true</c> if the synchronous product of <paramref name="supervisors"/> is blocking
    /// (conflicting); otherwise, <c>false</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="supervisors"/> is <c>null</c> or contains a <c>null</c> element.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="supervisors"/> contains no elements.
    /// </exception>
    public static bool IsConflictingCompositional(
        IEnumerable<DFA> supervisors,
        out int largestIntermediateStates)
    {
        if (supervisors == null)
            throw new ArgumentNullException(nameof(supervisors));

        var supervisorArray = supervisors as DFA[] ?? supervisors.ToArray();
        if (supervisorArray.Length == 0)
            throw new InvalidOperationException("Sequence contains no elements.");

        var k = supervisorArray.Length;
        for (var i = 0; i < k; i++)
        {
            if (supervisorArray[i] == null)
                throw new ArgumentNullException(nameof(supervisors), "Supervisor collection cannot contain null elements.");
        }

        largestIntermediateStates = 0;

        // Step 1: Convert each DFA to an accessible integer LTS with shared global event IDs.
        var eventToId = new Dictionary<AbstractEvent, int>();
        var eventComponentCount = new List<int>();
        var components = new List<ComponentLts>(k);

        for (var i = 0; i < k; i++)
        {
            if (!TryExtractAccessibleLts(
                supervisorArray[i],
                eventToId,
                eventComponentCount,
                out var lts,
                out var hasMarked))
            {
                return true; // Early exit: empty DFA (no initial state / Size 0).
            }

            if (lts.StateCount > largestIntermediateStates)
                largestIntermediateStates = lts.StateCount;

            if (!hasMarked)
                return true; // Early exit: accessible part has no marked states.

            components.Add(lts);
        }

        if (components.Count == 1)
            return IsComponentBlocking(components[0]);

        // Step 2 & 3: Hide local events and simplify each component with conflict-preserving rules.
        for (var i = 0; i < components.Count; i++)
        {
            HideLocalEvents(components[i], eventComponentCount);
            if (SimplifyComponent(components[i]))
                return true; // Early exit: initial state cannot reach any marked state.
        }

        // Step 4: Iteratively verify/remove disjoint components or compose and abstract pairs.
        while (components.Count > 1)
        {
            var disjointIdx = FindDisjointComponent(components, eventComponentCount);
            if (disjointIdx >= 0)
            {
                var comp = components[disjointIdx];
                if (IsComponentBlocking(comp))
                    return true;

                foreach (var ev in comp.Alphabet)
                {
                    if (eventComponentCount[ev] > 0)
                        eventComponentCount[ev]--;
                }

                components.RemoveAt(disjointIdx);
                continue;
            }

            SelectPairToCompose(components, out var bestI, out var bestJ);

            var ci = components[bestI];
            var cj = components[bestJ];
            var product = ComposeAccessibleProduct(ci, cj);

            if (product.StateCount > largestIntermediateStates)
                largestIntermediateStates = product.StateCount;

            // Update event participation counts for replacing ci and cj with product.
            foreach (var ev in ci.Alphabet)
                eventComponentCount[ev]--;
            foreach (var ev in cj.Alphabet)
                eventComponentCount[ev]--;
            foreach (var ev in product.Alphabet)
                eventComponentCount[ev]++;

            HideLocalEvents(product, eventComponentCount);
            if (SimplifyComponent(product))
                return true;

            components[bestI] = product;
            components.RemoveAt(bestJ);
        }

        // Step 5: Check whether the single remaining component is blocking.
        return IsComponentBlocking(components[0]);
    }

    private static bool TryExtractAccessibleLts(
        DFA dfa,
        Dictionary<AbstractEvent, int> eventToId,
        List<int> eventComponentCount,
        out ComponentLts lts,
        out bool hasMarked)
    {
        int RegisterGlobalEvent(AbstractEvent ev, HashSet<int> alphabet)
        {
            if (!eventToId.TryGetValue(ev, out var globalId))
            {
                globalId = eventComponentCount.Count;
                eventToId.Add(ev, globalId);
                eventComponentCount.Add(0);
            }

            if (alphabet.Add(globalId))
                eventComponentCount[globalId]++;

            return globalId;
        }

        // Fast path: single-component DFA with no _validStates filter.
        // Index 0 of _statesList[0] is guaranteed to be the initial state.
        if (dfa._statesList.Count == 1 && dfa._validStates == null)
        {
            var states = dfa._statesList[0];
            var totalStates = states.Length;
            if (totalStates == 0 || dfa.IsEmpty())
            {
                lts = null;
                hasMarked = false;
                return false;
            }

            var localEvents = dfa._eventsUnion ?? Array.Empty<AbstractEvent>();
            var alphabet = new HashSet<int>();
            var localToGlobal = new int[localEvents.Length];
            for (var e = 0; e < localEvents.Length; e++)
                localToGlobal[e] = RegisterGlobalEvent(localEvents[e], alphabet);

            var adj = dfa._adjacencyList[0];
            var oldToNew = new int[totalStates];
            for (var s = 0; s < totalStates; s++)
                oldToNew[s] = -1;

            var queue = new int[totalStates];
            int head = 0, tail = 0;
            oldToNew[0] = 0;
            queue[tail++] = 0;

            var transitions = new List<(int Origin, int EventId, int Dest)>();
            var seenTransitions = new HashSet<(int Origin, int EventId, int Dest)>();

            while (head < tail)
            {
                var oldU = queue[head++];
                var newU = oldToNew[oldU];
                var row = adj[oldU];

                for (var idx = 0; idx < row.Count; idx++)
                {
                    var (localEv, oldV) = row[idx];
                    var newV = oldToNew[oldV];
                    if (newV == -1)
                    {
                        newV = tail;
                        oldToNew[oldV] = newV;
                        queue[tail++] = oldV;
                    }

                    var triple = (newU, localToGlobal[localEv], newV);
                    if (seenTransitions.Add(triple))
                    {
                        if (transitions.Count >= MaxProductEdges)
                            throw new InvalidOperationException("Automaton transition table is too large.");
                        transitions.Add(triple);
                    }
                }
            }

            var accCount = tail;
            var isMarked = new bool[accCount];
            hasMarked = false;
            for (var i = 0; i < accCount; i++)
            {
                if (states[queue[i]].IsMarked)
                {
                    isMarked[i] = true;
                    hasMarked = true;
                }
            }

            lts = new ComponentLts(accCount, 0, isMarked, transitions, alphabet);
            return true;
        }

        // Fallback path: multi-component DFAs or DFAs with _validStates != null.
        if (dfa.IsEmpty())
        {
            lts = null;
            hasMarked = false;
            return false;
        }

        var initial = dfa.InitialState;
        if (initial == null)
        {
            lts = null;
            hasMarked = false;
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

        var totalFallbackStates = stateList.Count;
        if (!initialFound || totalFallbackStates == 0)
        {
            lts = null;
            hasMarked = false;
            return false;
        }

        var fallbackAlphabet = new HashSet<int>();
        if (dfa._eventsUnion != null)
        {
            foreach (var ev in dfa._eventsUnion)
                RegisterGlobalEvent(ev, fallbackAlphabet);
        }

        var outAdj = new List<(int EventId, int Dest)>[totalFallbackStates];
        foreach (var tr in dfa.Transitions)
        {
            if (!stateToId.TryGetValue(tr.Origin, out var u) || !stateToId.TryGetValue(tr.Destination, out var v))
                continue;

            var globalEv = RegisterGlobalEvent(tr.Trigger, fallbackAlphabet);
            outAdj[u] ??= new List<(int EventId, int Dest)>();
            outAdj[u].Add((globalEv, v));
        }

        var fbOldToNew = new int[totalFallbackStates];
        for (var s = 0; s < totalFallbackStates; s++)
            fbOldToNew[s] = -1;

        var fbQueue = new int[totalFallbackStates];
        int fbHead = 0, fbTail = 0;
        fbOldToNew[0] = 0;
        fbQueue[fbTail++] = 0;

        var fbTransitions = new List<(int Origin, int EventId, int Dest)>();
        var fbSeenTransitions = new HashSet<(int Origin, int EventId, int Dest)>();

        while (fbHead < fbTail)
        {
            var oldU = fbQueue[fbHead++];
            var newU = fbOldToNew[oldU];
            var edges = outAdj[oldU];
            if (edges == null)
                continue;

            for (var idx = 0; idx < edges.Count; idx++)
            {
                var (globalEv, oldV) = edges[idx];
                var newV = fbOldToNew[oldV];
                if (newV == -1)
                {
                    newV = fbTail;
                    fbOldToNew[oldV] = newV;
                    fbQueue[fbTail++] = oldV;
                }

                var triple = (newU, globalEv, newV);
                if (fbSeenTransitions.Add(triple))
                {
                    if (fbTransitions.Count >= MaxProductEdges)
                        throw new InvalidOperationException("Automaton transition table is too large.");
                    fbTransitions.Add(triple);
                }
            }
        }

        var fbAccCount = fbTail;
        var fbMarked = new bool[fbAccCount];
        hasMarked = false;
        for (var i = 0; i < fbAccCount; i++)
        {
            if (stateList[fbQueue[i]].IsMarked)
            {
                fbMarked[i] = true;
                hasMarked = true;
            }
        }

        lts = new ComponentLts(fbAccCount, 0, fbMarked, fbTransitions, fallbackAlphabet);
        return true;
    }

    private static void HideLocalEvents(ComponentLts lts, List<int> eventComponentCount)
    {
        HashSet<int> hiddenEvents = null;
        foreach (var ev in lts.Alphabet)
        {
            if (eventComponentCount[ev] <= 1)
            {
                hiddenEvents ??= new HashSet<int>();
                hiddenEvents.Add(ev);
            }
        }

        if (hiddenEvents == null)
            return;

        foreach (var ev in hiddenEvents)
        {
            lts.Alphabet.Remove(ev);
            if (eventComponentCount[ev] > 0)
                eventComponentCount[ev]--;
        }

        var oldTransitions = lts.Transitions;
        var newTransitions = new List<(int Origin, int EventId, int Dest)>(oldTransitions.Count);
        var seenTau = new HashSet<(int Origin, int Dest)>();

        for (var i = 0; i < oldTransitions.Count; i++)
        {
            var (u, ev, v) = oldTransitions[i];
            if (ev == CompositionalTauEvent || hiddenEvents.Contains(ev))
            {
                if (u == v)
                    continue; // Drop silent self-loops.
                if (seenTau.Add((u, v)))
                    newTransitions.Add((u, CompositionalTauEvent, v));
            }
            else
            {
                newTransitions.Add((u, ev, v));
            }
        }

        lts.Transitions = newTransitions;
    }

    /// <summary>
    /// Repeatedly applies (a) accessibility, (b) blocking-state merging, and (c) observation-equivalence
    /// quotient with omega-marking until reaching a fixed point.
    /// Returns <c>true</c> if the initial state cannot reach any marked state (system is conflicting).
    /// </summary>
    private static bool SimplifyComponent(ComponentLts lts)
    {
        var firstPass = true;
        while (true)
        {
            var changed = RestrictToAccessible(lts);

            if (ApplyBlockingStateRule(lts, out var blockingChanged))
                return true;

            if (blockingChanged)
                changed = true;

            // Observation-equivalence quotient is idempotent when neither (a) nor (b) changed the LTS.
            if (!firstPass && !changed)
                return false;

            firstPass = false;

            if (!ApplyObservationEquivalenceQuotient(lts))
                return false;
        }
    }

    private static bool RestrictToAccessible(ComponentLts lts)
    {
        var n = lts.StateCount;
        var transitions = lts.Transitions;
        var m = transitions.Count;

        var outCounts = new int[n];
        for (var i = 0; i < m; i++)
            outCounts[transitions[i].Origin]++;

        var outOffsets = new int[n + 1];
        for (var s = 0; s < n; s++)
            outOffsets[s + 1] = outOffsets[s] + outCounts[s];

        var outDests = new int[m];
        var cursor = outCounts;
        Array.Copy(outOffsets, cursor, n);
        for (var i = 0; i < m; i++)
        {
            var (u, _, v) = transitions[i];
            outDests[cursor[u]++] = v;
        }

        var oldToNew = new int[n];
        for (var s = 0; s < n; s++)
            oldToNew[s] = -1;

        var queue = new int[n];
        int head = 0, tail = 0;
        oldToNew[lts.InitialState] = 0;
        queue[tail++] = lts.InitialState;

        while (head < tail)
        {
            var u = queue[head++];
            for (int idx = outOffsets[u], end = outOffsets[u + 1]; idx < end; idx++)
            {
                var v = outDests[idx];
                if (oldToNew[v] == -1)
                {
                    oldToNew[v] = tail;
                    queue[tail++] = v;
                }
            }
        }

        var accCount = tail;
        if (accCount == n && lts.InitialState == 0)
            return false;

        var newMarked = new bool[accCount];
        for (var i = 0; i < accCount; i++)
            newMarked[i] = lts.IsMarked[queue[i]];

        var newTransitions = new List<(int Origin, int EventId, int Dest)>(m);
        for (var i = 0; i < m; i++)
        {
            var (u, ev, v) = transitions[i];
            var nu = oldToNew[u];
            if (nu != -1)
                newTransitions.Add((nu, ev, oldToNew[v]));
        }

        var changed = accCount < n || newTransitions.Count < m;
        lts.StateCount = accCount;
        lts.InitialState = 0;
        lts.IsMarked = newMarked;
        lts.Transitions = newTransitions;
        return changed;
    }

    private static (bool[] Coaccessible, int Count) ComputeCoaccessible(ComponentLts lts)
    {
        var n = lts.StateCount;
        var transitions = lts.Transitions;
        var m = transitions.Count;

        var revCounts = new int[n];
        for (var i = 0; i < m; i++)
            revCounts[transitions[i].Dest]++;

        var revOffsets = new int[n + 1];
        for (var s = 0; s < n; s++)
            revOffsets[s + 1] = revOffsets[s] + revCounts[s];

        var revOrigins = new int[m];
        var revCursor = revCounts;
        Array.Copy(revOffsets, revCursor, n);
        for (var i = 0; i < m; i++)
        {
            var (u, _, v) = transitions[i];
            revOrigins[revCursor[v]++] = u;
        }

        var coacc = new bool[n];
        var queue = new int[n];
        int head = 0, tail = 0;

        for (var s = 0; s < n; s++)
        {
            if (lts.IsMarked[s])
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

        return (coacc, tail);
    }

    private static bool ApplyBlockingStateRule(ComponentLts lts, out bool changed)
    {
        changed = false;
        var n = lts.StateCount;
        var (coacc, coaccCount) = ComputeCoaccessible(lts);

        if (!coacc[lts.InitialState])
            return true; // Initial state is in D -> whole system is conflicting.

        var blockingCount = n - coaccCount;
        if (blockingCount == 0)
            return false;

        var transitions = lts.Transitions;
        var m = transitions.Count;

        if (blockingCount == 1)
        {
            var hasOutgoingFromBlocking = false;
            for (var i = 0; i < m; i++)
            {
                if (!coacc[transitions[i].Origin])
                {
                    hasOutgoingFromBlocking = true;
                    break;
                }
            }

            if (!hasOutgoingFromBlocking)
                return false;
        }

        var oldToNew = new int[n];
        var deadState = coaccCount;
        var nextId = 0;
        for (var s = 0; s < n; s++)
        {
            if (coacc[s])
                oldToNew[s] = nextId++;
            else
                oldToNew[s] = deadState;
        }

        var newStateCount = coaccCount + 1;
        var newMarked = new bool[newStateCount];
        for (var s = 0; s < n; s++)
        {
            if (coacc[s] && lts.IsMarked[s])
                newMarked[oldToNew[s]] = true;
        }

        var newTransitions = new List<(int Origin, int EventId, int Dest)>(m);
        var seen = new HashSet<(int Origin, int EventId, int Dest)>();

        for (var i = 0; i < m; i++)
        {
            var (u, ev, v) = transitions[i];
            if (!coacc[u])
                continue; // Drop outgoing transitions from blocking states.

            var triple = (oldToNew[u], ev, oldToNew[v]);
            if (seen.Add(triple))
                newTransitions.Add(triple);
        }

        changed = newStateCount != n || newTransitions.Count != m;
        lts.StateCount = newStateCount;
        lts.InitialState = oldToNew[lts.InitialState];
        lts.IsMarked = newMarked;
        lts.Transitions = newTransitions;
        return false;
    }

    private static bool ApplyObservationEquivalenceQuotient(ComponentLts lts)
    {
        var n = lts.StateCount;
        var transitions = lts.Transitions;
        var m = transitions.Count;

        if (n <= 1)
        {
            var hadTauLoop = false;
            for (var i = 0; i < m; i++)
            {
                if (transitions[i].EventId == CompositionalTauEvent && transitions[i].Origin == transitions[i].Dest)
                {
                    hadTauLoop = true;
                    break;
                }
            }

            if (!hadTauLoop)
                return false;

            var filtered = new List<(int Origin, int EventId, int Dest)>(m);
            for (var i = 0; i < m; i++)
            {
                var t = transitions[i];
                if (t.EventId == CompositionalTauEvent && t.Origin == t.Dest)
                    continue;
                filtered.Add(t);
            }

            lts.Transitions = filtered;
            return true;
        }

        var globalToLocal = new Dictionary<int, int>();
        var localTransitions = new List<(int Origin, int EventIdx, int Dest)>(m);
        for (var i = 0; i < m; i++)
        {
            var (u, ev, v) = transitions[i];
            if (ev == CompositionalTauEvent)
            {
                localTransitions.Add((u, -1, v));
            }
            else
            {
                if (!globalToLocal.TryGetValue(ev, out var localEv))
                {
                    localEv = globalToLocal.Count;
                    globalToLocal.Add(ev, localEv);
                }

                localTransitions.Add((u, localEv, v));
            }
        }

        // Saturation for observation equivalence is quadratic when tau-closures are large (many hidden events);
        // above the budget use the strong-bisimulation quotient instead: it is finer, hence still conflict
        // preserving, and needs no saturation. Only the amount of reduction changes, never the verdict.
        var (blockOf, blockCount) = UltraDES.Bisimulation.BisimulationAlgorithms.ObservationEquivalenceSaturationExceeds(
                n, localTransitions, UltraDES.Bisimulation.BisimulationAlgorithms.ObservationEquivalenceSaturationBudget)
            ? UltraDES.Bisimulation.BisimulationAlgorithms
                .ComputeStrongBisimulationPartitionCore(n, globalToLocal.Count, lts.IsMarked, localTransitions)
            : UltraDES.Bisimulation.BisimulationAlgorithms
                .ComputeObservationEquivalencePartitionCore(n, globalToLocal.Count, lts.IsMarked, localTransitions);

        // Canonicalize block IDs deterministically by smallest member index (initial state 0 gets block 0).
        var rawToCanonical = new int[blockCount];
        for (var b = 0; b < blockCount; b++)
            rawToCanonical[b] = -1;

        var canonicalBlockOf = new int[n];
        var nextCanonical = 0;
        for (var s = 0; s < n; s++)
        {
            var raw = blockOf[s];
            var cid = rawToCanonical[raw];
            if (cid == -1)
            {
                cid = nextCanonical++;
                rawToCanonical[raw] = cid;
            }

            canonicalBlockOf[s] = cid;
        }

        var newMarked = new bool[blockCount];
        for (var s = 0; s < n; s++)
        {
            if (lts.IsMarked[s])
                newMarked[canonicalBlockOf[s]] = true;
        }

        var newTransitions = new List<(int Origin, int EventId, int Dest)>(m);
        var seen = new HashSet<(int Origin, int EventId, int Dest)>();

        for (var i = 0; i < m; i++)
        {
            var (u, ev, v) = transitions[i];
            var bu = canonicalBlockOf[u];
            var bv = canonicalBlockOf[v];

            if (ev == CompositionalTauEvent && bu == bv)
                continue; // Drop silent self-loops in the quotient.

            var triple = (bu, ev, bv);
            if (seen.Add(triple))
                newTransitions.Add(triple);
        }

        var changed = blockCount < n || newTransitions.Count < m;
        if (changed)
        {
            lts.StateCount = blockCount;
            lts.InitialState = canonicalBlockOf[lts.InitialState];
            lts.IsMarked = newMarked;
            lts.Transitions = newTransitions;
        }

        return changed;
    }

    private static bool IsComponentBlocking(ComponentLts lts)
    {
        var n = lts.StateCount;
        if (n == 0)
            return true;

        var (coacc, coaccCount) = ComputeCoaccessible(lts);
        if (!coacc[lts.InitialState])
            return true;
        if (coaccCount == n)
            return false;

        var transitions = lts.Transitions;
        var m = transitions.Count;

        var outCounts = new int[n];
        for (var i = 0; i < m; i++)
            outCounts[transitions[i].Origin]++;

        var outOffsets = new int[n + 1];
        for (var s = 0; s < n; s++)
            outOffsets[s + 1] = outOffsets[s] + outCounts[s];

        var outDests = new int[m];
        var cursor = outCounts;
        Array.Copy(outOffsets, cursor, n);
        for (var i = 0; i < m; i++)
        {
            var (u, _, v) = transitions[i];
            outDests[cursor[u]++] = v;
        }

        var visited = new bool[n];
        var queue = new int[n];
        int head = 0, tail = 0;
        visited[lts.InitialState] = true;
        queue[tail++] = lts.InitialState;

        while (head < tail)
        {
            var u = queue[head++];
            for (int idx = outOffsets[u], end = outOffsets[u + 1]; idx < end; idx++)
            {
                var v = outDests[idx];
                if (!visited[v])
                {
                    if (!coacc[v])
                        return true;
                    visited[v] = true;
                    queue[tail++] = v;
                }
            }
        }

        return false;
    }

    private static int FindDisjointComponent(List<ComponentLts> components, List<int> eventComponentCount)
    {
        for (var i = 0; i < components.Count; i++)
        {
            var sharesEvent = false;
            foreach (var ev in components[i].Alphabet)
            {
                if (eventComponentCount[ev] > 1)
                {
                    sharesEvent = true;
                    break;
                }
            }

            if (!sharesEvent)
                return i;
        }

        return -1;
    }

    private static void SelectPairToCompose(List<ComponentLts> components, out int bestI, out int bestJ)
    {
        bestI = -1;
        bestJ = -1;
        var bestProdSize = long.MaxValue;
        var bestShared = -1;

        var count = components.Count;
        for (var i = 0; i < count - 1; i++)
        {
            var ci = components[i];
            for (var j = i + 1; j < count; j++)
            {
                var cj = components[j];
                var shared = CountSharedEvents(ci.Alphabet, cj.Alphabet);
                if (shared == 0)
                    continue;

                var prodSize = (long)ci.StateCount * cj.StateCount;
                if (bestI == -1 ||
                    prodSize < bestProdSize ||
                    (prodSize == bestProdSize && shared > bestShared))
                {
                    bestI = i;
                    bestJ = j;
                    bestProdSize = prodSize;
                    bestShared = shared;
                }
            }
        }
    }

    private static int CountSharedEvents(HashSet<int> a, HashSet<int> b)
    {
        var smaller = a.Count <= b.Count ? a : b;
        var larger = ReferenceEquals(smaller, a) ? b : a;
        var count = 0;
        foreach (var ev in smaller)
        {
            if (larger.Contains(ev))
                count++;
        }

        return count;
    }

    private static ComponentLts ComposeAccessibleProduct(ComponentLts ci, ComponentLts cj)
    {
        var ni = ci.StateCount;
        var nj = cj.StateCount;
        var alphI = ci.Alphabet;
        var alphJ = cj.Alphabet;

        var privI = new List<(int EventId, int Dest)>[ni];
        var sharedI = new Dictionary<int, List<int>>[ni];

        for (var idx = 0; idx < ci.Transitions.Count; idx++)
        {
            var (u, ev, u2) = ci.Transitions[idx];
            if (ev != CompositionalTauEvent && alphJ.Contains(ev))
            {
                var map = sharedI[u];
                if (map == null)
                {
                    map = new Dictionary<int, List<int>>();
                    sharedI[u] = map;
                }

                if (!map.TryGetValue(ev, out var list))
                {
                    list = new List<int>();
                    map.Add(ev, list);
                }

                list.Add(u2);
            }
            else
            {
                privI[u] ??= new List<(int EventId, int Dest)>();
                privI[u].Add((ev, u2));
            }
        }

        var privJ = new List<(int EventId, int Dest)>[nj];
        var sharedJ = new Dictionary<int, List<int>>[nj];

        for (var idx = 0; idx < cj.Transitions.Count; idx++)
        {
            var (v, ev, v2) = cj.Transitions[idx];
            if (ev != CompositionalTauEvent && alphI.Contains(ev))
            {
                var map = sharedJ[v];
                if (map == null)
                {
                    map = new Dictionary<int, List<int>>();
                    sharedJ[v] = map;
                }

                if (!map.TryGetValue(ev, out var list))
                {
                    list = new List<int>();
                    map.Add(ev, list);
                }

                list.Add(v2);
            }
            else
            {
                privJ[v] ??= new List<(int EventId, int Dest)>();
                privJ[v].Add((ev, v2));
            }
        }

        var visited = new Dictionary<long, int>();
        var queueU = new List<int>();
        var queueV = new List<int>();
        var marked = new List<bool>();
        var prodTransitions = new List<(int Origin, int EventId, int Dest)>();

        int GetOrAddState(int u, int v)
        {
            var key = ((long)u << 32) | (uint)v;
            if (visited.TryGetValue(key, out var id))
                return id;

            if (queueU.Count >= MaxProductStates)
                throw new InvalidOperationException("Product too large: state count exceeds supported limit.");

            id = queueU.Count;
            visited.Add(key, id);
            queueU.Add(u);
            queueV.Add(v);
            marked.Add(ci.IsMarked[u] && cj.IsMarked[v]);
            return id;
        }

        GetOrAddState(ci.InitialState, cj.InitialState);

        for (var head = 0; head < queueU.Count; head++)
        {
            var u = queueU[head];
            var v = queueV[head];

            var pI = privI[u];
            if (pI != null)
            {
                for (var idx = 0; idx < pI.Count; idx++)
                {
                    var (ev, u2) = pI[idx];
                    var nextId = GetOrAddState(u2, v);
                    if (ev == CompositionalTauEvent && nextId == head)
                        continue;

                    if (prodTransitions.Count >= MaxProductEdges)
                        throw new InvalidOperationException("Product too large: edge count exceeds supported limit.");
                    prodTransitions.Add((head, ev, nextId));
                }
            }

            var pJ = privJ[v];
            if (pJ != null)
            {
                for (var idx = 0; idx < pJ.Count; idx++)
                {
                    var (ev, v2) = pJ[idx];
                    var nextId = GetOrAddState(u, v2);
                    if (ev == CompositionalTauEvent && nextId == head)
                        continue;

                    if (prodTransitions.Count >= MaxProductEdges)
                        throw new InvalidOperationException("Product too large: edge count exceeds supported limit.");
                    prodTransitions.Add((head, ev, nextId));
                }
            }

            var sI = sharedI[u];
            var sJ = sharedJ[v];
            if (sI != null && sJ != null)
            {
                if (sI.Count <= sJ.Count)
                {
                    foreach (var kv in sI)
                    {
                        if (!sJ.TryGetValue(kv.Key, out var destsJ))
                            continue;

                        var ev = kv.Key;
                        var destsI = kv.Value;
                        for (var a = 0; a < destsI.Count; a++)
                        {
                            var u2 = destsI[a];
                            for (var b = 0; b < destsJ.Count; b++)
                            {
                                var nextId = GetOrAddState(u2, destsJ[b]);
                                if (prodTransitions.Count >= MaxProductEdges)
                                    throw new InvalidOperationException("Product too large: edge count exceeds supported limit.");
                                prodTransitions.Add((head, ev, nextId));
                            }
                        }
                    }
                }
                else
                {
                    foreach (var kv in sJ)
                    {
                        if (!sI.TryGetValue(kv.Key, out var destsI))
                            continue;

                        var ev = kv.Key;
                        var destsJ = kv.Value;
                        for (var a = 0; a < destsI.Count; a++)
                        {
                            var u2 = destsI[a];
                            for (var b = 0; b < destsJ.Count; b++)
                            {
                                var nextId = GetOrAddState(u2, destsJ[b]);
                                if (prodTransitions.Count >= MaxProductEdges)
                                    throw new InvalidOperationException("Product too large: edge count exceeds supported limit.");
                                prodTransitions.Add((head, ev, nextId));
                            }
                        }
                    }
                }
            }
        }

        var prodAlphabet = new HashSet<int>(alphI);
        prodAlphabet.UnionWith(alphJ);

        return new ComponentLts(queueU.Count, 0, marked.ToArray(), prodTransitions, prodAlphabet);
    }
}
