using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace UltraDES;

using DFA = DeterministicFiniteAutomaton;

/// <summary>
/// Partial implementation of <see cref="DeterministicFiniteAutomaton"/> providing core automaton operations:
/// accessible/coaccessible parts, trim, minimization, prefix closure, parallel composition, product,
/// natural projection, inverse projection, and isomorphism testing.
/// </summary>
partial class DeterministicFiniteAutomaton
{
    /// <summary>
    /// Gets a new automaton containing only the states reachable from <see cref="InitialState"/>.
    /// </summary>
    /// <value>
    /// A new <see cref="DeterministicFiniteAutomaton"/> whose state set is restricted to states accessible from the
    /// initial state, preserving <see cref="Name"/> and both the generated and marked languages. Returns an empty
    /// clone when this automaton is empty.
    /// </value>
    /// <remarks>
    /// <para>
    /// Clones this instance and runs a parallel depth-first search (controlled by <see cref="Multicore"/>) from the
    /// initial composite state tuple to retain only reachable states. This instance is not mutated.
    /// </para>
    /// <para>
    /// Complexity: O(|Q_acc| * |Sigma| * n + S) time and O(|Q_acc| + S) space, where |Q_acc| is the number of
    /// accessible composite states, |Sigma| is the size of <see cref="Events"/>, n is the number of internal
    /// components, and S is the size of the cloned component tables.
    /// </para>
    /// <para>
    /// Reference: C. G. Cassandras and S. Lafortune, "Introduction to Discrete Event Systems", 2nd ed., Springer,
    /// 2008. doi:10.1007/978-0-387-68612-7
    /// </para>
    /// </remarks>
    public DFA AccessiblePart
    {
        get
        {
            var G = Clone();
            G.RemoveNoAccessibleStates();
            return G;
        }
    }

    /// <summary>
    /// Gets a new automaton containing only the coaccessible (coreachable) states—those from which at least one
    /// marked state is reachable.
    /// </summary>
    /// <value>
    /// A new <see cref="DeterministicFiniteAutomaton"/> restricted to coaccessible states, preserving
    /// <see cref="Name"/> and the marked language. Returns an empty automaton (<see cref="Size"/> equal to 0) if no
    /// marked composite state exists.
    /// </value>
    /// <remarks>
    /// <para>
    /// Clones this instance, builds per-component reverse transition tables (treating events outside a component's
    /// local alphabet as self-loops), seeds a work stack with all valid marked composite states, and executes a
    /// parallel backward search (controlled by <see cref="Multicore"/>) to keep every state that can reach a marked
    /// state. Unreachable coaccessible states are not pruned; use <see cref="Trim"/> to retain only states that are
    /// both accessible and coaccessible. This instance is not mutated.
    /// </para>
    /// <para>
    /// Complexity: O(sum_i (|Q_i| * |Sigma| + |delta_i|) + prod_i |Q_m,i| + |delta_coac|) time and
    /// O(sum_i (|Q_i| * |Sigma| + |delta_i|) + |Q_coac|) space, where |Q_i|, |Q_m,i|, and |delta_i| are the state,
    /// marked-state, and transition counts of internal component i, |Sigma| is the event count, and |Q_coac| and
    /// |delta_coac| are the coaccessible states and explored backward transitions.
    /// </para>
    /// <para>
    /// Reference: C. G. Cassandras and S. Lafortune, "Introduction to Discrete Event Systems", 2nd ed., Springer,
    /// 2008. doi:10.1007/978-0-387-68612-7
    /// </para>
    /// </remarks>
    public DFA CoaccessiblePart
    {
        get
        {
            var G = Clone();
            G.RemoveBlockingStates();
            return G;
        }
    }

    /// <summary>
    /// Gets the Kleene closure of this automaton. Currently unimplemented.
    /// </summary>
    /// <value>Not applicable; this property always throws <see cref="NotImplementedException"/>.</value>
    /// <exception cref="NotImplementedException">Always thrown because Kleene closure is not yet implemented.</exception>
    public int KleeneClosure => throw new NotImplementedException("Sorry. This is still in TO-DO List");

    /// <summary>
    /// Gets a minimal equivalent automaton with the fewest states preserving both the generated and marked languages.
    /// </summary>
    /// <value>
    /// A new single-component <see cref="DeterministicFiniteAutomaton"/> named <c>"Min(&lt;Name&gt;)"</c> with
    /// equivalent states merged, or an unmodified empty clone if this automaton is empty.
    /// </value>
    /// <remarks>
    /// <para>
    /// Computes <see cref="AccessiblePart"/>, flattens it to a single-component representation, and runs
    /// Hopcroft-style partition refinement over a Compressed Sparse Row (CSR) reverse-transition table. Starting
    /// from the initial partition <c>{unmarked, marked}</c>, every initial block and every newly split smaller half
    /// is processed in FIFO order as a splitter. Because all initial blocks are refined on this partial DFA, two
    /// states are merged if and only if they agree on both future generated strings and future marked strings (thus
    /// preserving both L(G) and L_m(G)). Merged states are combined via
    /// <see cref="AbstractState.MergeWith(AbstractState, bool)"/> or <see cref="CompoundState"/>, with the initial
    /// state's equivalence class placed at index 0. This instance is not mutated.
    /// </para>
    /// <para>
    /// Complexity: O((|Q_acc| + |delta_acc|) log |Q_acc|) time and O(|Q_acc| + |delta_acc| + |Sigma|) space for the
    /// partition refinement phase, after O(|Q_acc| * |Sigma| * n) preprocessing to extract and flatten the accessible
    /// part (where |Q_acc| and |delta_acc| are the accessible state and transition counts, |Sigma| is the alphabet
    /// size, and n is the number of internal components).
    /// </para>
    /// <para>
    /// References:
    /// J. Hopcroft, "An n log n algorithm for minimizing states in a finite automaton", in Theory of Machines and
    /// Computations, Academic Press, 189-196, 1971. doi:10.1016/B978-0-12-417750-5.50022-1;
    /// A. Valmari, "Fast brief practical DFA minimization", Information Processing Letters 112(6), 213-217, 2012.
    /// doi:10.1016/j.ipl.2011.12.004
    /// </para>
    /// </remarks>
    public DFA Minimal
    {
        get
        {
            if (IsEmpty()) return Clone();

            var G = AccessiblePart;
            G.Simplify();
            G.Minimize();
            return G;
        }
    }

    /// <summary>
    /// Gets a new automaton in which every state is marked, so that its marked language equals this automaton's
    /// generated language.
    /// </summary>
    /// <value>
    /// A new single-component <see cref="DeterministicFiniteAutomaton"/> named <c>"Prefix(&lt;Name&gt;)"</c> whose
    /// states are all marked via <see cref="AbstractState.ToMarked"/>.
    /// </value>
    /// <remarks>
    /// Retains the indexed transition graph, isolated states and the entire alphabet. If marking makes
    /// two states equal, a unique label keeps their outgoing transitions distinct. This instance is not mutated.
    /// </remarks>
    public DFA PrefixClosure
    {
        get
        {
            var result = Clone();
            result.Name = $"Prefix({Name})";
            if (IsEmpty()) return result;
            result.Simplify();
            var marked = result._statesList[0].Select(q => q.ToMarked).ToArray();
            var used = new HashSet<AbstractState>();
            for (var i = 0; i < marked.Length; ++i)
            {
                if (used.Add(marked[i])) continue;
                var suffix = 0;
                AbstractState distinct;
                do distinct = new State($"{marked[i]}#{i}_{suffix++}", Marking.Marked);
                while (!used.Add(distinct));
                marked[i] = distinct;
            }
            result._statesList[0] = marked;
            return result;
        }
    }

    /// <summary>
    /// Gets the trimmed automaton containing only states that are both accessible from <see cref="InitialState"/>
    /// and coaccessible (able to reach a marked state).
    /// </summary>
    /// <value>
    /// A new nonblocking <see cref="DeterministicFiniteAutomaton"/> preserving <see cref="Name"/> and the marked
    /// language L_m(G), with generated language equal to the prefix closure of L_m(G). Returns an empty automaton
    /// (<see cref="Size"/> equal to 0) if no marked state is reachable from <see cref="InitialState"/>.
    /// </value>
    /// <remarks>
    /// <para>
    /// Computes <see cref="AccessiblePart"/> and then removes blocking (non-coaccessible) states in place on that
    /// copy. Removing non-coaccessible states from an accessible automaton preserves accessibility of all remaining
    /// states, so the result equals Trim(G) = CoAc(Ac(G)). This instance is not mutated.
    /// </para>
    /// <para>
    /// Complexity: O(|Q_acc| * |Sigma| * n + sum_i (|Q_i| * |Sigma| + |delta_i|) + prod_i |Q_m,i| + |delta_acc|)
    /// time and O(sum_i (|Q_i| * |Sigma| + |delta_i|) + |Q_acc|) space, where |Q_acc| and |delta_acc| are the
    /// accessible state and transition counts, |Sigma| is the alphabet size, n is the number of internal components,
    /// and |Q_i|, |Q_m,i|, |delta_i| are the per-component state, marked-state, and transition counts.
    /// </para>
    /// <para>
    /// Reference: C. G. Cassandras and S. Lafortune, "Introduction to Discrete Event Systems", 2nd ed., Springer,
    /// 2008. doi:10.1007/978-0-387-68612-7
    /// </para>
    /// </remarks>
    public DFA Trim
    {
        get
        {
            var G = AccessiblePart;
            G.RemoveBlockingStates();
            return G;
        }
    }

    /// <summary>
    /// Builds the product (state-space) of the automaton.
    /// This method computes the full set of reachable composite states (the product) and stores them in _validStates.
    /// </summary>
    private void BuildProduct()
    {
        if (IsEmpty() || _statesList.Count == 0 || _statesList.Any(states => states.Length == 0))
        {
            Size = 0;
            _validStates = null;
            return;
        }

        int numAutomata = _statesList.Count;
        var origin = new int[numAutomata];
        var destination = new int[numAutomata];
        var statesStack = new Stack<StatesTuple>();

        // Create the initial composite state tuple.
        var initialState = new StatesTuple(origin, _bits, _tupleSize);
        statesStack.Push(initialState);

        _validStates = new Dictionary<StatesTuple, bool>(StatesTupleComparator.GetInstance())
        {
            { initialState, false }
        };

        var nextState = new StatesTuple(_tupleSize);
        // Explore the product state space.
        while (statesStack.Count > 0)
        {
            statesStack.Pop().Get(origin, _bits, _maxSize);

            for (var e = 0; e < _eventsUnion.Length; ++e)
            {
                bool nextEvent = false;
                for (var i = 0; i < numAutomata; ++i)
                {
                    if (_adjacencyList[i].TryGet(origin[i], e, out int val))
                        destination[i] = val;
                    else
                    {
                        nextEvent = true;
                        break;
                    }
                }

                if (nextEvent) continue;
                nextState.Set(destination, _bits);

                if (_validStates.ContainsKey(nextState)) continue;
                statesStack.Push(nextState);
                _validStates.Add(nextState, false);
                nextState = new StatesTuple(_tupleSize);
            }
        }

        Size = _validStates.Count;
    }

    /// <summary>
    /// Concatenates two automata into one.
    /// Combines the component tables and remaps each operand to the shared event alphabet.
    /// </summary>
    /// <param name="G1">The first automaton.</param>
    /// <param name="G2">The second automaton.</param>
    /// <returns>A new DFA representing the concatenation of G1 and G2.</returns>
    private static DFA Concatenation(DFA G1, DFA G2)
    {
        if (G1.IsEmpty() || G2.IsEmpty())
            return EmptyComposition(G1.Name + "||" + G2.Name, G1.Events.Union(G2.Events));

        G1 = FlattenFiltered(G1);
        G2 = FlattenFiltered(G2);
        var n = G1._statesList.Count + G2._statesList.Count;
        var G12 = new DFA(n)
        {
            Name = G1.Name + "||" + G2.Name,
            // An overflowing implicit product must not masquerade as empty before reachability runs.
            Size = G2.Size > 0 && G1.Size > long.MaxValue / G2.Size ? long.MaxValue : G1.Size * G2.Size,
            _eventsUnion = G1._eventsUnion.Union(G2._eventsUnion).OrderBy(e => e.Controllability).ToArray()
        };
        G12._statesList.AddRange(G1._statesList);
        G12._statesList.AddRange(G2._statesList);

        // Compute new tuple sizes and bit masks.
        G12._tupleSize = 1;
        int k = 0;
        for (var i = 0; i < n; ++i)
        {
            G12._bits[i] = k;
            int p = MinNumOfBits(G12._statesList[i].Length);
            G12._maxSize[i] = (1 << p) - 1;
            k += p;
            if (k <= sizeof(int) * 8) continue;

            G12._bits[i] = 0;
            ++G12._tupleSize;
            k = p;
        }

        var eventIndex = IndexEvents(G12._eventsUnion);
        AppendComponents(G1);
        AppendComponents(G2);

        void AppendComponents(DFA operand)
        {
            var oldEventToNew = operand._eventsUnion.Select(e => eventIndex[e]).ToArray();
            for (var i = 0; i < operand._statesList.Count; ++i)
            {
                var flags = new bool[eventIndex.Count];
                for (var e = 0; e < oldEventToNew.Length; ++e)
                    flags[oldEventToNew[e]] = operand._eventsList[i][e];
                G12._eventsList.Add(flags);

                var source = operand._adjacencyList[i];
                var adjacency = new AdjacencyMatrix(source.Length, flags.Length);
                for (var j = 0; j < source.Length; ++j)
                    foreach (var (e, target) in source.EnumerateTransitions(j))
                        adjacency.Add(j, oldEventToNew[e], target);
                G12._adjacencyList.Add(adjacency);
            }
        }

        return G12;
    }

    private static DFA EmptyComposition(string name, IEnumerable<AbstractEvent> alphabet)
    {
        var events = alphabet.Distinct().OrderBy(e => e.Controllability).ToArray();
        var result = new DFA(1) { Name = name, _eventsUnion = events, _tupleSize = 1 };
        result._statesList.Add(Array.Empty<AbstractState>());
        result._eventsList.Add(Enumerable.Repeat(true, events.Length).ToArray());
        result._adjacencyList.Add(new AdjacencyMatrix(0, events.Length));
        return result;
    }

    private static DFA FlattenFiltered(DFA operand)
    {
        if (operand._validStates == null) return operand;
        // Simplify reads the component data and replaces all component lists. Give it private list
        // containers without deep-cloning the matrices or the filter it will immediately discard.
        var copy = new DFA(operand._statesList.Count)
        {
            Name = operand.Name,
            Size = operand.Size,
            _eventsUnion = operand._eventsUnion,
            _validStates = operand._validStates,
            _bits = operand._bits,
            _maxSize = operand._maxSize,
            _tupleSize = operand._tupleSize
        };
        copy._statesList.AddRange(operand._statesList);
        copy._eventsList.AddRange(operand._eventsList);
        copy._adjacencyList.AddRange(operand._adjacencyList);
        copy.Simplify();
        return copy;
    }

    private static Dictionary<AbstractEvent, int> IndexEvents(AbstractEvent[] events)
    {
        var index = new Dictionary<AbstractEvent, int>(events.Length);
        for (var e = 0; e < events.Length; ++e) index.Add(events[e], e);
        return index;
    }

    /// <summary>
    /// Returns the minimum number of bits required to represent a number.
    /// This method uses a de Bruijn sequence to efficiently determine the number of bits.
    /// </summary>
    /// <param name="n">The number to represent.</param>
    /// <returns>The minimum number of bits required to represent n.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int MinNumOfBits(int n)
    {
        // De Bruijn sequence lookup table for 32-bit integers.
        // Note: multiplyDeBruijnBitPosition2[ ] has been defined as a static readonly field.
        var v = (uint)n;
        v--;
        v |= v >> 1;
        v |= v >> 2;
        v |= v >> 4;
        v |= v >> 8;
        v |= v >> 16;
        v++;

        return multiplyDeBruijnBitPosition2[(v * 0x077CB531U) >> 27];
    }

    // Lookup table used in MinNumOfBits.
    static readonly int[] multiplyDeBruijnBitPosition2 =
    {
        1,
        1, 28, 2, 29, 14, 24, 3, 30, 22, 20, 15, 25, 17, 4, 8, 31, 27, 13, 23, 21, 19, 16, 7, 26, 12, 18,
        6, 11, 5, 10, 9
    };

    /// <summary>
    /// Computes the inverse natural projection of this automaton with respect to the specified events by adding
    /// self-loops for all events not already in <see cref="Events"/>.
    /// </summary>
    /// <param name="events">
    /// The events to lift into the automaton's alphabet. Must not be <c>null</c> or contain <c>null</c> elements
    /// when this automaton is non-empty. Events already present in <see cref="Events"/> are ignored.
    /// </param>
    /// <returns>
    /// A new <see cref="DeterministicFiniteAutomaton"/> named <c>"InvProjection(&lt;Name&gt;)"</c> whose generated
    /// and marked languages are P^-1(L(G)) and P^-1(L_m(G)), where P erases the newly added events; or an unmodified
    /// empty clone if this automaton is empty.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when this automaton is non-empty and <paramref name="events"/> is <c>null</c>.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Clones this automaton, computes the set of new events <c>events \ Events</c>, extends the event union
    /// (keeping uncontrollable events ordered before controllable events), and rebuilds each component's adjacency
    /// matrix with a self-loop at every state for every newly added event. If no new events are supplied, the
    /// structure is unchanged apart from the name. This instance is not mutated.
    /// </para>
    /// <para>
    /// Complexity: O(S * |Sigma'| + |Sigma'|^2) time and O(S * |Sigma'| + D) space, where S = sum_i |Q_i| is the
    /// sum of component state counts, D = sum_i |delta_i| is the sum of component transition counts, and
    /// |Sigma'| = |Events union events|.
    /// </para>
    /// <para>
    /// Reference: C. G. Cassandras and S. Lafortune, "Introduction to Discrete Event Systems", 2nd ed., Springer,
    /// 2008. doi:10.1007/978-0-387-68612-7
    /// </para>
    /// </remarks>
    public DFA InverseProjection(IEnumerable<AbstractEvent> events)
    {
        if (IsEmpty()) return Clone();

        // Calculate the events that are not originally in the automaton.
        var evs = events.Except(Events).ToList();
        var invProj = Clone();

        if (evs.Count > 0)
        {
            int envLength = _eventsUnion.Length + evs.Count;

            // Update the union of events and create mapping arrays.
            invProj._eventsUnion = invProj._eventsUnion.Union(evs)
                                                       .OrderBy(i => i.Controllability)
                                                       .ToArray();
            var eventIndex = IndexEvents(invProj._eventsUnion);
            var evMap = _eventsUnion.Select(e => eventIndex[e]).ToArray();
            var evMapNew = evs.Select(e => eventIndex[e]).ToArray();

            // Update the transitions and events availability for each component.
            for (var i = 0; i < _statesList.Count; ++i)
            {
                invProj._adjacencyList[i] = new AdjacencyMatrix(_statesList[i].Length, envLength);
                for (var j = 0; j < _statesList[i].Length; ++j)
                {
                    foreach (var (e, target) in _adjacencyList[i].EnumerateTransitions(j))
                        invProj._adjacencyList[i].Add(j, evMap[e], target);
                    for (var e = 0; e < evs.Count; ++e)
                        invProj._adjacencyList[i].Add(j, evMapNew[e], j);
                }

                invProj._eventsList[i] = new bool[envLength];
                for (var e = 0; e < _eventsUnion.Length; ++e)
                    invProj._eventsList[i][evMap[e]] = _eventsList[i][e];
                for (var e = 0; e < evs.Count; ++e)
                    invProj._eventsList[i][evMapNew[e]] = true;
            }
        }

        invProj.Name = $"InvProjection({Name})";
        return invProj;
    }

    /// <summary>
    /// Computes the inverse natural projection of this automaton with respect to the specified events by adding
    /// self-loops for all events not already in <see cref="Events"/>.
    /// </summary>
    /// <param name="events">
    /// The events to lift into the automaton's alphabet. Must not be <c>null</c> or contain <c>null</c> elements
    /// when this automaton is non-empty.
    /// </param>
    /// <returns>
    /// A new <see cref="DeterministicFiniteAutomaton"/> resulting from the inverse projection, or an empty clone if
    /// this automaton is empty. See <see cref="InverseProjection(IEnumerable{AbstractEvent})"/> for full semantics.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when this automaton is non-empty and <paramref name="events"/> is <c>null</c>.
    /// </exception>
    public DFA InverseProjection(params AbstractEvent[] events) => InverseProjection((IEnumerable<AbstractEvent>)events);

    /// <summary>
    /// Computes the parallel (synchronous) composition of a non-empty collection of automata.
    /// </summary>
    /// <param name="list">
    /// The non-empty sequence of automata to compose. Must not be <c>null</c>, empty, or contain <c>null</c>
    /// elements.
    /// </param>
    /// <param name="removeNoAccessibleStates">
    /// <c>true</c> (default) to prune inaccessible composite states after each pairwise composition step;
    /// <c>false</c> to retain the lazy Cartesian representation without exploring reachability.
    /// </param>
    /// <returns>
    /// A <see cref="DeterministicFiniteAutomaton"/> representing the parallel composition G_1 || G_2 || ... || G_m.
    /// When <paramref name="list"/> contains a single automaton, that exact instance is returned unchanged.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="list"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="list"/> is empty.</exception>
    /// <remarks>
    /// <para>
    /// Events shared by multiple automata synchronize (all components owning the event must execute it together);
    /// private events owned by a single component interleave freely. A composite state is marked if and only if all
    /// of its component states are marked.
    /// </para>
    /// <para>
    /// Aggregates <paramref name="list"/> left-to-right using
    /// <see cref="ParallelCompositionWith(DeterministicFiniteAutomaton, bool)"/>. Filtered operands are flattened on copies.
    /// </para>
    /// <para>
    /// Complexity: Worst-case exponential in the number of automata m, with up to |Q_acc| &lt;= prod_i |Q_i|
    /// reachable composite states, O(|Q_acc| * |Sigma_union| * m) time and O(|Q_acc|) space when
    /// <paramref name="removeNoAccessibleStates"/> is <c>true</c> (plus intermediate pairwise simplification costs).
    /// </para>
    /// <para>
    /// Reference: C. G. Cassandras and S. Lafortune, "Introduction to Discrete Event Systems", 2nd ed., Springer,
    /// 2008. doi:10.1007/978-0-387-68612-7
    /// </para>
    /// </remarks>
    public static DFA ParallelComposition(IEnumerable<DFA> list, bool removeNoAccessibleStates = true) =>
        list.Aggregate((a, b) => a.ParallelCompositionWith(b, removeNoAccessibleStates));

    /// <summary>
    /// Computes the accessible parallel (synchronous) composition of <paramref name="A"/> with one or more
    /// additional automata.
    /// </summary>
    /// <param name="A">The first automaton. Must not be <c>null</c>.</param>
    /// <param name="others">
    /// One or more additional automata to compose in parallel with <paramref name="A"/>. Must not be <c>null</c>,
    /// empty, or contain <c>null</c> elements.
    /// </param>
    /// <returns>
    /// A new accessible <see cref="DeterministicFiniteAutomaton"/> representing <paramref name="A"/> || others[0] ||
    /// ... See <see cref="ParallelComposition(IEnumerable{DeterministicFiniteAutomaton}, bool)"/> for semantics and
    /// side effects.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="others"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="others"/> is empty.</exception>
    public static DFA ParallelComposition(DFA A, params DFA[] others) => A.ParallelCompositionWith(others, true);

    /// <summary>
    /// Computes the parallel (synchronous) composition of this automaton with <paramref name="G2"/>.
    /// </summary>
    /// <param name="G2">The second automaton to compose with. Must not be <c>null</c>.</param>
    /// <param name="removeNoAccessibleStates">
    /// <c>true</c> (default) to explore reachability and retain only accessible composite states; <c>false</c> to
    /// return the lazy Cartesian multi-component representation without pruning unreachable states.
    /// </param>
    /// <returns>
    /// A new <see cref="DeterministicFiniteAutomaton"/> named <c>"&lt;Name&gt;||&lt;G2.Name&gt;"</c> representing
    /// the synchronous composition of this automaton and <paramref name="G2"/>.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Events belonging to both alphabets synchronize, whereas events belonging to only one alphabet interleave
    /// independently. A composite state is marked if and only if both constituent states are marked.
    /// </para>
    /// <para>
    /// Filtered operands are flattened on copies. Reachability uses parallel DFS when <see cref="Multicore"/> is enabled.
    /// </para>
    /// <para>
    /// Complexity: O(sum_i (|Q_i| + |delta_i|) * |Sigma_union|) to merge component tables (plus flattening cost if
    /// an operand has an active valid-state filter), followed by O(|Q_acc| * |Sigma_union| * n) time and O(|Q_acc|)
    /// space when <paramref name="removeNoAccessibleStates"/> is <c>true</c>, where |Q_acc| &lt;= |Q_1| * |Q_2| is
    /// the number of reachable composite states, |Sigma_union| is the union alphabet size, and n is the total number
    /// of internal components.
    /// </para>
    /// <para>
    /// Reference: C. G. Cassandras and S. Lafortune, "Introduction to Discrete Event Systems", 2nd ed., Springer,
    /// 2008. doi:10.1007/978-0-387-68612-7
    /// </para>
    /// </remarks>
    public DFA ParallelCompositionWith(DFA G2, bool removeNoAccessibleStates = true)
    {
        var G1G2 = Concatenation(this, G2);

        if (!removeNoAccessibleStates || G1G2.IsEmpty()) return G1G2;

        G1G2.RemoveNoAccessibleStates();

        return G1G2;
    }

    /// <summary>
    /// Computes the parallel (synchronous) composition of this automaton with a non-empty collection of automata.
    /// </summary>
    /// <param name="list">
    /// The non-empty sequence of automata to compose with this instance. Must not be <c>null</c>, empty, or contain
    /// <c>null</c> elements.
    /// </param>
    /// <param name="removeNoAccessibleStates">
    /// <c>true</c> (default) to remove inaccessible states at each composition step; <c>false</c> to retain the
    /// lazy Cartesian representation.
    /// </param>
    /// <returns>
    /// A new <see cref="DeterministicFiniteAutomaton"/> representing the parallel composition of this automaton with
    /// all automata in <paramref name="list"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="list"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="list"/> is empty.</exception>
    /// <remarks>
    /// First composes the automata in <paramref name="list"/> left-to-right and then composes this automaton with
    /// the result via <see cref="ParallelCompositionWith(DeterministicFiniteAutomaton, bool)"/>.
    /// </remarks>
    public DFA ParallelCompositionWith(IEnumerable<DFA> list, bool removeNoAccessibleStates = true) =>
        ParallelCompositionWith(list.Aggregate((a, b) => a.ParallelCompositionWith(b, removeNoAccessibleStates)),
                                  removeNoAccessibleStates);

    /// <summary>
    /// Computes the accessible parallel (synchronous) composition of this automaton with one or more additional
    /// automata.
    /// </summary>
    /// <param name="others">
    /// One or more automata to compose in parallel with this instance. Must not be <c>null</c>, empty, or contain
    /// <c>null</c> elements.
    /// </param>
    /// <returns>
    /// A new accessible <see cref="DeterministicFiniteAutomaton"/> representing the parallel composition. See
    /// <see cref="ParallelCompositionWith(IEnumerable{DeterministicFiniteAutomaton}, bool)"/> for semantics and side
    /// effects.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="others"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="others"/> is empty.</exception>
    public DFA ParallelCompositionWith(params DFA[] others) => ParallelCompositionWith(others, true);

    /// <summary>
    /// Computes the textbook product (completely synchronous composition) G_1 x G_2 x ... x G_k of a collection of
    /// automata, whose generated and marked languages are the intersections of the component languages.
    /// </summary>
    /// <param name="list">
    /// The collection of automata to intersect. Must not be <c>null</c> or contain <c>null</c> elements. Enumerated
    /// up to twice.
    /// </param>
    /// <returns>
    /// A new accessible <see cref="DeterministicFiniteAutomaton"/> representing the product, or <c>null</c> if
    /// <paramref name="list"/> is empty.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="list"/> is <c>null</c>.</exception>
    /// <remarks>
    /// <para>
    /// An event is enabled at a product state if and only if it is enabled in <b>every</b> component, so
    /// L(G_1 x ... x G_k) = intersection_i L(G_i) and L_m(G_1 x ... x G_k) = intersection_i L_m(G_i). Events that
    /// belong to the alphabet of only a subset of the components are never enabled. This differs from
    /// <see cref="ParallelComposition(IEnumerable{DeterministicFiniteAutomaton}, bool)"/>, where private events
    /// interleave independently.
    /// </para>
    /// <para>
    /// Algorithm: flattens composite inputs on private copies (so inputs are never mutated and
    /// lazily composed inputs preserve their own parallel semantics), combines their tables, marks every event in
    /// the union alphabet as owned by every component, and runs a single-threaded depth-first search from the
    /// initial tuple to build the accessible product state space.
    /// </para>
    /// <para>
    /// Complexity: O(|Q_prod| * |Sigma_union| * k + sum_i (|Q_i| + |delta_i|) * |Sigma_union|) time (plus
    /// single-component flattening of any multi-component inputs) and O(|Q_prod| + sum_i (|Q_i| + |delta_i|)) space,
    /// where k is the number of automata, |Q_prod| &lt;= prod_i |Q_i| is the reachable product state count, and
    /// |Sigma_union| is the size of the union of all event alphabets.
    /// </para>
    /// <para>
    /// Reference: C. G. Cassandras and S. Lafortune, "Introduction to Discrete Event Systems", 2nd ed., Springer,
    /// 2008. doi:10.1007/978-0-387-68612-7
    /// </para>
    /// </remarks>
    public static DFA Product(IEnumerable<DFA> list)
    {
        return BuildTextbookProduct(list);
    }

    /// <summary>
    /// Computes the textbook product (language intersection) of <paramref name="G"/> with zero or more additional
    /// automata.
    /// </summary>
    /// <param name="G">The first automaton. Must not be <c>null</c>.</param>
    /// <param name="others">
    /// Additional automata to intersect with <paramref name="G"/>. Must not be <c>null</c> or contain <c>null</c>
    /// elements. May be empty, in which case an accessible flattened copy of <paramref name="G"/> is returned.
    /// </param>
    /// <returns>
    /// A new accessible <see cref="DeterministicFiniteAutomaton"/> representing the product without mutating the
    /// inputs. See <see cref="Product(IEnumerable{DeterministicFiniteAutomaton})"/> for semantics and complexity.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="others"/> is <c>null</c>.</exception>
    public static DFA Product(DFA G, params DFA[] others) => G.ProductWith(others);

    /// <summary>
    /// Computes the textbook product (language intersection) of this automaton with zero or more additional
    /// automata.
    /// </summary>
    /// <param name="Gs">
    /// Additional automata to intersect with this instance. Must not be <c>null</c> or contain <c>null</c> elements.
    /// May be empty.
    /// </param>
    /// <returns>
    /// A new accessible <see cref="DeterministicFiniteAutomaton"/> representing the product without mutating this
    /// instance or <paramref name="Gs"/>. See <see cref="Product(IEnumerable{DeterministicFiniteAutomaton})"/> for
    /// semantics and complexity.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="Gs"/> is <c>null</c>.</exception>
    public DFA ProductWith(params DFA[] Gs) => ProductWith((IEnumerable<DFA>)Gs);

    /// <summary>
    /// Computes the textbook product (language intersection) of this automaton with a collection of automata.
    /// </summary>
    /// <param name="list">
    /// Additional automata to intersect with this instance. Must not be <c>null</c> or contain <c>null</c> elements.
    /// May be empty, in which case an accessible flattened copy of this automaton is returned.
    /// </param>
    /// <returns>
    /// A new accessible <see cref="DeterministicFiniteAutomaton"/> representing the product without mutating this
    /// instance or any automaton in <paramref name="list"/>. See
    /// <see cref="Product(IEnumerable{DeterministicFiniteAutomaton})"/> for full semantics and complexity.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="list"/> is <c>null</c>.</exception>
    public DFA ProductWith(IEnumerable<DFA> list) => BuildTextbookProduct(new[] { this }.Concat(list));

    /// <summary>
    /// Builds the textbook product of the given automata without mutating them. Each input is first flattened to a
    /// single component (so that a lazily composed automaton keeps its own parallel semantics), the components are
    /// concatenated and every component is told that all events of the union belong to its alphabet, so a missing
    /// transition means "event disabled" (intersection) instead of "event ignored" (parallel composition).
    /// </summary>
    private static DFA BuildTextbookProduct(IEnumerable<DFA> automata)
    {
        var operands = automata.ToArray();
        if (operands.Length == 0) return null;
        if (operands.Any(g => g.IsEmpty()))
            return EmptyComposition(string.Join("||", operands.Select(g => g.Name)), operands.SelectMany(g => g.Events));
        var flat = operands.Select(g =>
        {
            if (g._validStates != null) return FlattenFiltered(g);
            if (operands.Length > 1 && g._statesList.Count == 1) return g;
            var c = g.Clone();
            if (c._statesList.Count > 1) c.Simplify();
            return c;
        }).ToList();

        var product = flat.Count == 1 ? flat[0] : flat.Aggregate(Concatenation);

        foreach (var flags in product._eventsList)
            for (var e = 0; e < flags.Length; ++e)
                flags[e] = true;

        product.BuildProduct();
        return product;
    }

    /// <summary>
    /// Computes the natural projection of this automaton obtained by erasing all events in
    /// <paramref name="removeEvents"/>.
    /// </summary>
    /// <param name="removeEvents">
    /// The events to erase (treat as unobservable / epsilon transitions)—note that this parameter specifies the
    /// events to <b>remove</b>, not the observable events to keep. Must not be <c>null</c>.
    /// </param>
    /// <returns>
    /// A new accessible <see cref="DeterministicFiniteAutomaton"/> named <c>"P(&lt;Name&gt;)"</c> satisfying
    /// L(G') = P(L(G)) and L_m(G') = P(L_m(G)), where P erases every event in <paramref name="removeEvents"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="removeEvents"/> is <c>null</c>, or when this automaton is empty (so
    /// <see cref="InitialState"/> is <c>null</c>).
    /// </exception>
    /// <remarks>
    /// <para>
    /// Replaces every transition labeled with an event in <paramref name="removeEvents"/> by an
    /// <see cref="Epsilon.EpsilonEvent"/> transition, wraps the result in a
    /// <see cref="NondeterministicFiniteAutomaton"/>, and determinizes it via
    /// <see cref="NondeterministicFiniteAutomaton.Determinize"/> (standard subset construction with iterative-DFS
    /// epsilon-closure). The initial state of the projection is the epsilon-closure of <see cref="InitialState"/>,
    /// and a subset state is marked if and only if it contains at least one marked state. Cycles of erased events
    /// are handled. This instance is not mutated.
    /// </para>
    /// <para>
    /// Complexity: Worst-case exponential due to the subset construction: up to 2^|Q| subset states,
    /// O(2^|Q| * (|Q| + |delta|)) time (plus quadratic transition indexing in the resulting DFA constructor) and
    /// O(2^|Q| * |Q|) space, where |Q| and |delta| are the state and transition counts of this automaton.
    /// </para>
    /// <para>
    /// References:
    /// C. G. Cassandras and S. Lafortune, "Introduction to Discrete Event Systems", 2nd ed., Springer, 2008.
    /// doi:10.1007/978-0-387-68612-7;
    /// J. E. Hopcroft, R. Motwani and J. D. Ullman, "Introduction to Automata Theory, Languages, and Computation",
    /// 2nd/3rd ed., Addison-Wesley/Pearson (2001/2006).
    /// </para>
    /// </remarks>
    public DFA Projection(IEnumerable<AbstractEvent> removeEvents)
    {
        var removed = new HashSet<AbstractEvent>(removeEvents);
        var transitions = Transitions.Select(t =>
            removed.Contains(t.Trigger)
                ? new Transition(t.Origin, Epsilon.EpsilonEvent, t.Destination)
                : t).ToList();
        return new NondeterministicFiniteAutomaton(transitions, InitialState, Name).Determinize;
    }

    /// <summary>
    /// Computes the natural projection of this automaton obtained by erasing all events in
    /// <paramref name="removeEvents"/>.
    /// </summary>
    /// <param name="removeEvents">
    /// The events to erase (treat as unobservable). Must not be <c>null</c>.
    /// </param>
    /// <returns>
    /// A new accessible <see cref="DeterministicFiniteAutomaton"/> representing the projected automaton. See
    /// <see cref="Projection(IEnumerable{AbstractEvent})"/> for full semantics and complexity.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="removeEvents"/> is <c>null</c>, or when this automaton is empty.
    /// </exception>
    public DFA Projection(params AbstractEvent[] removeEvents) => Projection((IEnumerable<AbstractEvent>)removeEvents);

    /// <summary>
    /// Determines whether two deterministic finite automata are structurally isomorphic.
    /// </summary>
    /// <param name="G1">The first automaton. Must not be <c>null</c>.</param>
    /// <param name="G2">The second automaton. Must not be <c>null</c>.</param>
    /// <returns>
    /// <c>true</c> if there exists a marking-preserving, initial-state-preserving, transition-preserving bijection
    /// between the state sets of <paramref name="G1"/> and <paramref name="G2"/> over identical event alphabets (or
    /// if both automata are empty); otherwise, <c>false</c>.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Two automata G1 and G2 are isomorphic if they have the same event alphabet (<see cref="Events"/>) and there
    /// exists a bijection f : Q_1 -&gt; Q_2 such that f(q_0,1) = q_0,2, q and f(q) have identical
    /// <see cref="AbstractState.Marking"/>, and (q, e, q') is a transition of G1 if and only if (f(q), e, f(q')) is
    /// a transition of G2. Two empty automata (<see cref="Size"/> equal to 0 or <see cref="InitialState"/> equal to
    /// <c>null</c>) are isomorphic; an empty automaton is never isomorphic to a non-empty one.
    /// </para>
    /// <para>
    /// Algorithm: checks alphabet, state-count, and transition-count equality, then runs a breadth-first search
    /// from (<c>G1.InitialState</c>, <c>G2.InitialState</c>) to construct the unique forced bijection on the
    /// reachable sub-automata. If unreachable states exist, attempts to extend the bijection over the remaining
    /// unreachable states via backtracking. Neither input automaton is mutated.
    /// </para>
    /// <para>
    /// Complexity: O(|Q| + |delta| + |Sigma|) expected time and O(|Q| + |delta|) space for accessible automata,
    /// where |Q|, |delta|, and |Sigma| are the state, transition, and event counts. When u &gt; 0 unreachable states
    /// are present, worst-case time is O(u! * (|Q| + |delta|)) due to backtracking over unreachable states.
    /// </para>
    /// </remarks>
    public static bool Isomorphism(DFA G1, DFA G2)
    {
        var empty1 = G1.IsEmpty() || G1.InitialState == null;
        var empty2 = G2.IsEmpty() || G2.InitialState == null;
        if (empty1 || empty2) return empty1 && empty2;

        if (!new HashSet<AbstractEvent>(G1.Events).SetEquals(new HashSet<AbstractEvent>(G2.Events)))
            return false;

        var states1 = G1.States.ToArray();
        var states2 = G2.States.ToArray();
        if (states1.Length != states2.Length) return false;

        var tran1 = states1.ToDictionary(q => q, q => new Dictionary<AbstractEvent, AbstractState>());
        var tran2 = states2.ToDictionary(q => q, q => new Dictionary<AbstractEvent, AbstractState>());
        var count1 = 0;
        var count2 = 0;
        foreach (var t in G1.Transitions) { tran1[t.Origin][t.Trigger] = t.Destination; ++count1; }
        foreach (var t in G2.Transitions) { tran2[t.Origin][t.Trigger] = t.Destination; ++count2; }
        if (count1 != count2) return false;

        // f: G1 -> G2 and its inverse g, built from the initial states (the correspondence is forced for the
        // reachable part because the automata are deterministic).
        var f = new Dictionary<AbstractState, AbstractState>();
        var g = new Dictionary<AbstractState, AbstractState>();
        var queue = new Queue<(AbstractState, AbstractState)>();

        bool Match(AbstractState q1, AbstractState q2)
        {
            if (f.TryGetValue(q1, out var image)) return image.Equals(q2);
            if (g.ContainsKey(q2)) return false;
            if (q1.Marking != q2.Marking) return false;
            if (!tran1[q1].Keys.ToHashSet().SetEquals(tran2[q2].Keys)) return false;
            f[q1] = q2;
            g[q2] = q1;
            queue.Enqueue((q1, q2));
            return true;
        }

        if (!Match(G1.InitialState, G2.InitialState)) return false;

        while (queue.Count > 0)
        {
            var (q1, q2) = queue.Dequeue();
            foreach (var kv in tran1[q1])
                if (!Match(kv.Value, tran2[q2][kv.Key])) return false;
        }

        if (f.Count == states1.Length) return true;

        // Remaining (unreachable) states: exact matching by backtracking.
        var rest1 = states1.Where(q => !f.ContainsKey(q)).ToArray();
        var rest2 = states2.Where(q => !g.ContainsKey(q)).ToArray();

        bool Consistent(AbstractState q, AbstractState r) =>
            tran1[q].All(kv => !f.TryGetValue(kv.Value, out var d) || d.Equals(tran2[r][kv.Key]));

        bool Extend(int idx)
        {
            if (idx == rest1.Length)
                return states1.All(q => tran1[q].All(kv => f[kv.Value].Equals(tran2[f[q]][kv.Key])));

            var q = rest1[idx];
            foreach (var r in rest2)
            {
                if (g.ContainsKey(r) || q.Marking != r.Marking) continue;
                if (!tran1[q].Keys.ToHashSet().SetEquals(tran2[r].Keys)) continue;
                f[q] = r;
                g[r] = q;
                if (Consistent(q, r) && Extend(idx + 1)) return true;
                f.Remove(q);
                g.Remove(r);
            }

            return false;
        }

        return Extend(0);
    }
}
