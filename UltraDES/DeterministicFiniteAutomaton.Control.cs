using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace UltraDES;

using DFA = DeterministicFiniteAutomaton;

/// <summary>
/// Partial implementation of <see cref="DeterministicFiniteAutomaton"/> providing Ramadge-Wonham supervisory
/// control operations: controllability and disabled-event analysis, conflict checking, monolithic and local
/// modular supervisor synthesis, and experimental supervisor reduction and localization.
/// </summary>
partial class DeterministicFiniteAutomaton
{
    /// <summary>
    /// Computes the next state arrays for both the plant and the supervisor given specific event triggers.
    /// </summary>
    /// <param name="plant">The plant DFA.</param>
    /// <param name="numPlant">The number of components in the plant.</param>
    /// <param name="numSup">The number of components in the supervisor.</param>
    /// <param name="stateArrPlant">The current state array of the plant.</param>
    /// <param name="stateArrSup">The current state array of the supervisor.</param>
    /// <param name="evPlant">
    /// The index of the event in the plant's event list. <c>-1</c> means the event is not in the plant's alphabet;
    /// a plant never generates an event outside its alphabet, so in that case the plant has no move
    /// (<c>hasNextPlant</c> is <c>false</c>).
    /// </param>
    /// <param name="evSup">
    /// The index of the event in the supervisor's event list. <c>-1</c> means the event is not in the supervisor's
    /// alphabet; such an event is free for the supervisor (it does not constrain it), so the supervisor stays in its
    /// current state and <c>hasNextSup</c> is <c>true</c>.
    /// </param>
    /// <returns>
    /// A tuple containing:
    /// <list type="bullet">
    ///   <item><description><c>hasNextPlant</c>: <c>true</c> if a valid next state exists for the plant; otherwise, <c>false</c>.</description></item>
    ///   <item><description><c>hasNextSup</c>: <c>true</c> if a valid next state exists for the supervisor; otherwise, <c>false</c>.</description></item>
    /// </list>
    /// </returns>
    /// <param name="stateArrPlantNext">Reusable destination buffer for the plant.</param>
    /// <param name="stateArrSupNext">Reusable destination buffer for the supervisor.</param>
    private (bool hasNextPlant, bool hasNextSup) CheckState(DFA plant, int numPlant, int numSup,
        int[] stateArrPlant, int[] stateArrSup, int evPlant, int evSup, int[] stateArrPlantNext, int[] stateArrSupNext)
    {
        bool hasNextPlant = true, hasNextSup = true;
        if (evPlant == -1)
        {
            // The event is outside the plant's alphabet: the plant can never generate it.
            hasNextPlant = false;
            for (var p = 0; p < numPlant; ++p)
                stateArrPlantNext[p] = stateArrPlant[p];
        }
        else
        {
            for (var p = 0; p < numPlant; ++p)
            {
                if (!plant._eventsList[p][evPlant])
                    stateArrPlantNext[p] = stateArrPlant[p];
                else
                {
                    if (!plant._adjacencyList[p].TryGet(stateArrPlant[p], evPlant, out int val))
                    {
                        hasNextPlant = false;
                        break;
                    }
                    stateArrPlantNext[p] = val;
                }
            }
        }

        if (evSup == -1)
        {
            for (var s = 0; s < numSup; ++s)
                stateArrSupNext[s] = stateArrSup[s];
        }
        else
        {
            for (var s = 0; s < numSup; ++s)
            {
                if (!_eventsList[s][evSup])
                    stateArrSupNext[s] = stateArrSup[s];
                else
                {
                    if (!_adjacencyList[s].TryGet(stateArrSup[s], evSup, out int val))
                    {
                        hasNextSup = false;
                        break;
                    }
                    stateArrSupNext[s] = val;
                }
            }
        }

        return (hasNextPlant, hasNextSup);
    }

    /// <summary>
    /// Determines whether this automaton (acting as a supervisor or specification) is controllable with respect to
    /// the parallel composition of <paramref name="plants"/>.
    /// </summary>
    /// <param name="plants">
    /// One or more plant automata whose parallel composition defines the plant G. Must not be <c>null</c>, empty,
    /// or contain <c>null</c> elements.
    /// </param>
    /// <returns>
    /// <see cref="UltraDES.Controllability.Controllable"/> if no uncontrollable event enabled by the plant is
    /// disabled by this automaton at any jointly reachable state pair; otherwise,
    /// <see cref="UltraDES.Controllability.Uncontrollable"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="plants"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="plants"/> is empty.</exception>
    /// <remarks>
    /// Delegates to <see cref="Controllability(IEnumerable{DeterministicFiniteAutomaton})"/>, stopping as soon as a
    /// controllability violation is encountered. See
    /// <see cref="ControllabilityAndDisabledEvents(IEnumerable{DeterministicFiniteAutomaton}, bool)"/> for algorithm
    /// details, thread-safety caveats, and complexity (Ramadge and Wonham, 1987).
    /// </remarks>
    public Controllability Controllability(params DFA[] plants) =>
        Controllability((IEnumerable<DFA>)plants);

    /// <summary>
    /// Determines whether this automaton (acting as a supervisor or specification) is controllable with respect to
    /// the parallel composition of <paramref name="plants"/>.
    /// </summary>
    /// <param name="plants">
    /// A non-empty collection of plant automata whose parallel composition defines the plant G. Must not be
    /// <c>null</c>, empty, or contain <c>null</c> elements.
    /// </param>
    /// <returns>
    /// <see cref="UltraDES.Controllability.Controllable"/> if every uncontrollable event enabled by the plant at
    /// every jointly reachable pair (g, s) is also enabled by this automaton; otherwise,
    /// <see cref="UltraDES.Controllability.Uncontrollable"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="plants"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="plants"/> is empty.</exception>
    /// <remarks>
    /// Calls <see cref="ControllabilityAndDisabledEvents(IEnumerable{DeterministicFiniteAutomaton}, bool)"/> with
    /// <c>getDisabledEvents</c> set to <c>false</c>, terminating immediately upon detecting an uncontrollable
    /// violation (Ramadge and Wonham, 1987).
    /// </remarks>
    public Controllability Controllability(IEnumerable<DFA> plants) =>
        ControllabilityAndDisabledEvents(plants, false).Item1;

    /// <summary>
    /// Checks controllability of this automaton (as supervisor/specification) with respect to the parallel
    /// composition of <paramref name="plants"/> and collects all events disabled at each reachable supervisor state.
    /// </summary>
    /// <param name="plants">
    /// One or more plant automata whose parallel composition defines the plant G. Must not be <c>null</c>, empty,
    /// or contain <c>null</c> elements.
    /// </param>
    /// <returns>
    /// A tuple whose first element is <see cref="UltraDES.Controllability.Controllable"/> or
    /// <see cref="UltraDES.Controllability.Uncontrollable"/>, and whose second element maps every reachable state of
    /// this automaton to the deduplicated list of plant-enabled events disabled at that state (empty list if none).
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="plants"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="plants"/> is empty.</exception>
    /// <remarks>
    /// Delegates to <see cref="ControllabilityAndDisabledEvents(IEnumerable{DeterministicFiniteAutomaton}, bool)"/>
    /// with <c>getDisabledEvents</c> set to <c>true</c> (Ramadge and Wonham, 1987).
    /// </remarks>
    public (Controllability, Dictionary<AbstractState, List<AbstractEvent>>) ControllabilityAndDisabledEvents(params DFA[] plants) =>
        ControllabilityAndDisabledEvents(plants, true);

    /// <summary>
    /// Checks Ramadge-Wonham controllability of this automaton (acting as a supervisor or specification S) with
    /// respect to the plant G = ParallelComposition(<paramref name="plants"/>), and optionally collects all events
    /// disabled by S at each jointly reachable supervisor state.
    /// </summary>
    /// <param name="plants">
    /// A non-empty collection of plant automata whose parallel composition defines the plant G. Must not be
    /// <c>null</c>, empty, or contain <c>null</c> elements.
    /// </param>
    /// <param name="getDisabledEvents">
    /// <c>true</c> (default) to explore all jointly reachable pairs and populate the disabled-events dictionary;
    /// <c>false</c> to skip collecting disabled events (returning an empty dictionary) and stop immediately upon the
    /// first uncontrollable violation.
    /// </param>
    /// <returns>
    /// A tuple containing:
    /// <list type="bullet">
    ///   <item>
    ///     <description>
    ///       <see cref="UltraDES.Controllability.Controllable"/> if every uncontrollable event enabled by G at every
    ///       jointly reachable pair (g, s) is also enabled by S at s; otherwise,
    ///       <see cref="UltraDES.Controllability.Uncontrollable"/>.
    ///     </description>
    ///   </item>
    ///   <item>
    ///     <description>
    ///       When <paramref name="getDisabledEvents"/> is <c>true</c>, a dictionary containing an entry for every
    ///       state of this automaton reached in the joint search, mapping it to the deduplicated union of events
    ///       (both controllable and uncontrollable) enabled by G at some paired plant state g and disabled by S at
    ///       that state (empty list if none are disabled); when <paramref name="getDisabledEvents"/> is <c>false</c>,
    ///       an empty dictionary.
    ///     </description>
    ///   </item>
    /// </list>
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="plants"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="plants"/> is empty.</exception>
    /// <remarks>
    /// <para>
    /// Algorithm: lazily composes <paramref name="plants"/> with
    /// <see cref="ParallelComposition(IEnumerable{DeterministicFiniteAutomaton}, bool)"/>
    /// (<c>removeNoAccessibleStates: false</c>), orders the union alphabet with uncontrollable events first, and
    /// performs a single-threaded iterative depth-first search over jointly reachable state pairs (g, s). Events
    /// outside G's alphabet are never generated by G and therefore never cause a violation or disabling; events
    /// outside S's alphabet are unconstrained by S (parallel-composition convention) and are never disabled by it;
    /// events enabled by S but not by G at (g, s) are not joint moves and are ignored. If this automaton is empty
    /// (with an active valid-state filter), no pairs are explored and the result is
    /// <see cref="UltraDES.Controllability.Controllable"/> with an empty dictionary.
    /// </para>
    /// <para>
    /// All traversal buffers and visited sets are local. Filtered operands are never modified.
    /// </para>
    /// <para>
    /// Complexity: O(|Q_joint| * |Sigma_union| * (n_G + n_S)) time and
    /// O(|Q_joint| * (n_G + n_S) + |Q_S| * |Sigma_union|) space (plus plant composition overhead), where
    /// |Q_joint| &lt;= |Q_G| * |Q_S| is the number of jointly reachable pairs, |Sigma_union| is the size of the
    /// union alphabet, and n_G, n_S are the numbers of internal components of G and S.
    /// </para>
    /// <para>
    /// References:
    /// P. J. Ramadge and W. M. Wonham, "Supervisory Control of a Class of Discrete Event Processes", SIAM Journal
    /// on Control and Optimization 25(1), 206-230, 1987. doi:10.1137/0325013;
    /// C. G. Cassandras and S. Lafortune, "Introduction to Discrete Event Systems", 2nd ed., Springer, 2008.
    /// doi:10.1007/978-0-387-68612-7
    /// </para>
    /// </remarks>
    public (Controllability, Dictionary<AbstractState, List<AbstractEvent>>) ControllabilityAndDisabledEvents(
        IEnumerable<DFA> plants, bool getDisabledEvents = true)
    {
        var plant = ParallelComposition(plants, false);
        var numPlant = plant._statesList.Count;
        var numSup = _statesList.Count;
        var stateArrSup = new int[numSup];
        var evs = _eventsUnion.Union(plant._eventsUnion).OrderBy(i => i.Controllability).ToArray();
        var numUncontEvs = 0;
        var plantStack = new Stack<int[]>();
        var supStack = new Stack<int[]>();
        var filteredStates = _validStates != null;
        var GfilteredStates = plant._validStates != null;
        var evsMapG = new int[evs.Length];
        var evsMapS = new int[evs.Length];
        var statePlant = new StatesTuple(plant._tupleSize);
        var stateSup = new StatesTuple(_tupleSize);
        var controllable = UltraDES.Controllability.Controllable;
        var disabled = new Dictionary<AbstractState, List<AbstractEvent>>();
        if (IsEmpty() || plant.IsEmpty()) return (controllable, disabled);
        var nextPlant = new int[numPlant];
        var nextSup = new int[numSup];
        List<AbstractEvent> currentDisabled = null;
        var comparer = StatesTupleComparator.GetInstance();

        // Visited set of reachable PAIRS (plant tuple, supervisor tuple), indexed by supervisor tuple.
        // A supervisor state may be reached together with several plant states, and every such pair must be
        // expanded (Ramadge-Wonham controllability is a property of the reachable pairs, not of supervisor states).
        // Keys and set elements are copies: statePlant/stateSup are reused buffers.
        var plantLayout = new SearchLayout(plant);
        var supLayout = new SearchLayout(this);
        var packed = plantLayout.Width + supLayout.Width <= 64 ? new HashSet<ulong>() : null;
        var visited = packed == null ? new Dictionary<StatesTuple, HashSet<StatesTuple>>(comparer) : null;
        var plantEvents = IndexEvents(plant._eventsUnion);
        var supEvents = IndexEvents(_eventsUnion);

        for (var e = 0; e < evs.Length; ++e)
        {
            if (!evs[e].IsControllable)
                ++numUncontEvs;
            evsMapG[e] = plantEvents.TryGetValue(evs[e], out var g) ? g : -1;
            evsMapS[e] = supEvents.TryGetValue(evs[e], out var h) ? h : -1;
        }

        stateSup.Set(stateArrSup, _bits);
        if (!filteredStates || _validStates.ContainsKey(stateSup))
        {
            var initialPlant = new int[numPlant];
            plantStack.Push(initialPlant);
            supStack.Push(stateArrSup);
            MarkVisited(initialPlant, stateArrSup);
        }

        var stopSearch = false;

        while (supStack.Count > 0)
        {
            var stateArrPlant = plantStack.Pop();
            stateArrSup = supStack.Pop();

            if (getDisabledEvents)
            {
                // The same supervisor state may be popped several times (with different plant states):
                // its list is created once and accumulates the union of the events disabled at all its pairs.
                var currentState = ComposeState(stateArrSup);
                if (!disabled.TryGetValue(currentState, out currentDisabled))
                {
                    currentDisabled = new List<AbstractEvent>();
                    disabled.Add(currentState, currentDisabled);
                }
            }

            for (var e = 0; e < evs.Length; ++e)
            {
                var t = CheckState(plant, numPlant, numSup, stateArrPlant, stateArrSup, evsMapG[e], evsMapS[e], nextPlant, nextSup);
                var hasNextPlant = t.hasNextPlant;
                var hasNextSup = t.hasNextSup;

                if (hasNextPlant && GfilteredStates)
                {
                    statePlant.Set(nextPlant, plant._bits);
                    hasNextPlant = plant._validStates.ContainsKey(statePlant);
                }

                if (hasNextSup && filteredStates)
                {
                    stateSup.Set(nextSup, _bits);
                    hasNextSup = _validStates.ContainsKey(stateSup);
                }

                // The plant cannot execute the event here (or the event is outside the plant's alphabet):
                // there is no joint move, nothing to explore and nothing to disable.
                if (!hasNextPlant)
                    continue;

                if (!hasNextSup)
                {
                    if (e < numUncontEvs)
                    {
                        controllable = UltraDES.Controllability.Uncontrollable;
                        if (!getDisabledEvents)
                        {
                            stopSearch = true;
                            break;
                        }
                    }

                    if (getDisabledEvents && !currentDisabled.Contains(evs[e]))
                        currentDisabled.Add(evs[e]);
                }
                else if (MarkVisited(nextPlant, nextSup))
                {
                    plantStack.Push((int[])nextPlant.Clone());
                    supStack.Push((int[])nextSup.Clone());
                }
            }

            if (stopSearch)
                break;
        }

        return (controllable, disabled);

        // Marks the pair (plant tuple, supervisor tuple) as visited. Returns false if it had already been visited.
        bool MarkVisited(int[] arrPlant, int[] arrSup)
        {
            if (packed != null)
                return packed.Add(plantLayout.Pack(arrPlant) | (supLayout.Pack(arrSup) << plantLayout.Width));

            stateSup.Set(arrSup, _bits);
            if (!visited.TryGetValue(stateSup, out var plantStates))
            {
                plantStates = new HashSet<StatesTuple>(comparer);
                visited.Add(stateSup.Copy(), plantStates);
            }

            statePlant.Set(arrPlant, plant._bits);
            if (plantStates.Contains(statePlant))
                return false;
            plantStates.Add(statePlant.Copy());
            return true;
        }
    }

    /// <summary>
    /// Computes the events disabled by this automaton (as supervisor) at each reachable supervisor state when
    /// operating on the parallel composition of <paramref name="plants"/>.
    /// </summary>
    /// <param name="plants">
    /// One or more plant automata whose parallel composition defines the plant G. Must not be <c>null</c>, empty,
    /// or contain <c>null</c> elements.
    /// </param>
    /// <returns>
    /// A dictionary mapping every jointly reachable state of this automaton to the deduplicated list of
    /// plant-enabled events disabled at that state (both controllable and uncontrollable; empty list if none).
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="plants"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="plants"/> is empty.</exception>
    public Dictionary<AbstractState, List<AbstractEvent>> DisabledEvents(params DFA[] plants) =>
        DisabledEvents((IEnumerable<DFA>)plants);

    /// <summary>
    /// Computes the events disabled by this automaton (as supervisor) at each reachable supervisor state when
    /// operating on the parallel composition of <paramref name="plants"/>.
    /// </summary>
    /// <param name="plants">
    /// A non-empty collection of plant automata whose parallel composition defines the plant G. Must not be
    /// <c>null</c>, empty, or contain <c>null</c> elements.
    /// </param>
    /// <returns>
    /// A dictionary mapping every jointly reachable state of this automaton to the deduplicated list of
    /// plant-enabled events disabled at that state (both controllable and uncontrollable; empty list if none).
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="plants"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="plants"/> is empty.</exception>
    /// <remarks>
    /// Equivalent to <c>ControllabilityAndDisabledEvents(plants, true).Item2</c>. See
    /// <see cref="ControllabilityAndDisabledEvents(IEnumerable{DeterministicFiniteAutomaton}, bool)"/> for full
    /// semantics, thread-safety caveats, and complexity.
    /// </remarks>
    public Dictionary<AbstractState, List<AbstractEvent>> DisabledEvents(IEnumerable<DFA> plants) =>
        ControllabilityAndDisabledEvents(plants).Item2;

    /// <summary>
    /// Synthesizes the supervisor for the automaton using the provided number of plant states.
    /// Optionally ensures that the supervisor is nonblocking.
    /// </summary>
    /// <param name="nPlant">The number of states in the plant.</param>
    /// <param name="nonBlocking">
    /// If set to <c>true</c>, the method enforces nonblocking behavior during supervisor synthesis.
    /// </param>
    private void FindSupervisor(int nPlant, bool nonBlocking)
    {
        var statesStack = new Stack<StatesTuple>();
        var removeBadStates = new Stack<bool>();

        _validStates = new Dictionary<StatesTuple, bool>(StatesTupleComparator.GetInstance());

        MakeReverseTransitions();

        var initialIndex = new StatesTuple(_tupleSize);
        statesStack.Push(initialIndex);
        removeBadStates.Push(false);

        var tasks = new Task[NumberOfThreads - 1];
        for (var i = 0; i < tasks.Length; ++i)
            tasks[i] = Task.Run(() => FindStates(nPlant, statesStack, removeBadStates));

        FindStates(nPlant, statesStack, removeBadStates);
        Task.WaitAll(tasks);

        foreach (var s in _validStates.Where(s => s.Value).Select(s => s.Key).ToArray())
            _validStates.Remove(s);

        bool vNewBadStates;
        do
        {
            vNewBadStates = DepthFirstSearch(false, true);

            if (nonBlocking)
                vNewBadStates |= RemoveBlockingStates(true);
        } while (vNewBadStates);
        ReleaseReverseTransitions();
    }

    /// <summary>
    /// Determines whether a non-empty collection of modular supervisors is conflicting, i.e., whether their
    /// synchronous composition is blocking.
    /// </summary>
    /// <param name="supervisors">
    /// A non-empty collection of supervisor automata to check for nonconflict. Must not be <c>null</c>, empty, or
    /// contain <c>null</c> elements.
    /// </param>
    /// <returns>
    /// <c>true</c> if the synchronous product of <paramref name="supervisors"/> is blocking (contains at least one
    /// reachable state from which no marked composite state is reachable, or has no reachable marked state / empty
    /// component); otherwise, <c>false</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="supervisors"/> is <c>null</c> or contains a <c>null</c> element.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <paramref name="supervisors"/> is empty, or when an input transition table or the synchronous
    /// product state/edge count exceeds the maximum supported 32-bit array capacity.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Algorithm (single-threaded on-the-fly check, without mutating any input automaton):
    /// <list type="number">
    ///   <item>
    ///     <description>
    ///       Flattens each supervisor into a compact Compressed Sparse Row (CSR) representation, assigns global
    ///       event IDs, and computes local coaccessibility per component via backward BFS. Immediately returns
    ///       <c>true</c> if any component is empty, has no marked state, or has a non-coaccessible initial state.
    ///     </description>
    ///   </item>
    ///   <item>
    ///     <description>
    ///       For a single supervisor (k = 1), performs forward BFS from the initial state and checks that every
    ///       reachable state is locally coaccessible (evaluating the accessible part only, consistent with
    ///       k &gt;= 2).
    ///     </description>
    ///   </item>
    ///   <item>
    ///     <description>
    ///       For k &gt;= 2 supervisors, packs composite state tuples into either a single 64-bit integer (when total
    ///       bit width &lt;= 64, using XOR transition deltas) or a multi-word <c>uint[]</c>, explores the reachable
    ///       synchronous product by forward BFS while recording an unlabeled CSR graph (omitting self-loops), and
    ///       exits early with <c>true</c> whenever any reachable tuple contains a locally non-coaccessible component
    ///       state.
    ///     </description>
    ///   </item>
    ///   <item>
    ///     <description>
    ///       Builds the reverse CSR of the reachable product graph and runs backward BFS from all reachable marked
    ///       composite states; returns <c>true</c> if and only if at least one reachable state is not coreachable.
    ///     </description>
    ///   </item>
    /// </list>
    /// </para>
    /// <para>
    /// Complexity: O(sum_i (|Q_i| + |delta_i|) + |Q_prod| * (k + w) + |delta_prod| * w + E_scan) time and
    /// O(sum_i (|Q_i| + |delta_i|) + |Q_prod| * w + |delta_prod|) space, where k is the number of supervisors,
    /// |Q_prod| &lt;= prod_i |Q_i| and |delta_prod| are the reachable product state and non-self-loop edge counts,
    /// w = ceil(sum_i b_i / 32) is the number of 32-bit words per packed tuple, and E_scan is the sum of local
    /// out-degrees scanned across visited product states.
    /// </para>
    /// <para>
    /// Reference: W. M. Wonham and P. J. Ramadge, "Modular supervisory control of discrete-event systems",
    /// Mathematics of Control, Signals, and Systems 1(1), 13-30, 1988. doi:10.1007/BF02551233
    /// </para>
    /// </remarks>
    public static bool IsConflicting(IEnumerable<DFA> supervisors)
    {
        if (supervisors == null)
            throw new ArgumentNullException(nameof(supervisors));

        var supervisorArray = supervisors as DFA[] ?? supervisors.ToArray();
        if (supervisorArray.Length == 0)
            throw new InvalidOperationException("Sequence contains no elements.");

        return IsConflictingOnTheFly(supervisorArray);
    }

    /// <summary>
    /// Reference implementation kept for differential testing and benchmarking; unused by the public API.
    /// </summary>
    private static bool IsConflictingFullComposition(IEnumerable<DFA> supervisors)
    {
        // Parallel.ForEach(supervisors, new ParallelOptions { MaxDegreeOfParallelism = NumberOfThreads }, s => s.Simplify());

        var composition = ParallelComposition(supervisors);
        var oldSize = composition.Size;
        composition.RemoveBlockingStates();
        return composition.Size != oldSize;
    }

    /// <summary>
    /// Determines whether this automaton (acting as a supervisor or specification) is controllable with respect to
    /// the parallel composition of <paramref name="plants"/>.
    /// </summary>
    /// <param name="plants">
    /// One or more plant automata whose parallel composition defines the plant G. Must not be <c>null</c>, empty,
    /// or contain <c>null</c> elements.
    /// </param>
    /// <returns>
    /// <c>true</c> if <see cref="Controllability(DeterministicFiniteAutomaton[])"/> returns
    /// <see cref="UltraDES.Controllability.Controllable"/>; otherwise, <c>false</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="plants"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="plants"/> is empty.</exception>
    public bool IsControllable(params DFA[] plants) =>
        IsControllable((IEnumerable<DFA>)plants);

    /// <summary>
    /// Determines whether this automaton (acting as a supervisor or specification) is controllable with respect to
    /// the parallel composition of <paramref name="plants"/>.
    /// </summary>
    /// <param name="plants">
    /// A non-empty collection of plant automata whose parallel composition defines the plant G. Must not be
    /// <c>null</c>, empty, or contain <c>null</c> elements.
    /// </param>
    /// <returns>
    /// <c>true</c> if <see cref="Controllability(IEnumerable{DeterministicFiniteAutomaton})"/> returns
    /// <see cref="UltraDES.Controllability.Controllable"/>; otherwise, <c>false</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="plants"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="plants"/> is empty.</exception>
    public bool IsControllable(IEnumerable<DFA> plants) =>
        Controllability(plants) == UltraDES.Controllability.Controllable;

    /// <summary>
    /// Synthesizes a set of nonconflicting local modular supervisors—one per specification—using only the coupled
    /// local plant subsystem relevant to each specification.
    /// </summary>
    /// <param name="plants">
    /// The collection of plant component automata. Must not be <c>null</c> or contain <c>null</c> elements.
    /// </param>
    /// <param name="specifications">
    /// The collection of local specification automata. Must not be <c>null</c> or contain <c>null</c> elements, and
    /// every specification must share at least one event with at least one plant in <paramref name="plants"/>.
    /// </param>
    /// <param name="conflictResolvingSupervisor">
    /// Optional collection of additional coordinator/conflict-resolving supervisors to include in the nonconflict
    /// check and returned supervisor set; treated as empty when <c>null</c>.
    /// </param>
    /// <returns>
    /// A materialized <see cref="List{T}"/> containing the synthesized local supervisors unioned with
    /// <paramref name="conflictResolvingSupervisor"/>, verified to be globally nonconflicting.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="plants"/> or <paramref name="specifications"/> is <c>null</c>, or when
    /// <paramref name="conflictResolvingSupervisor"/> contains a <c>null</c> element.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when any specification shares no events with any plant in <paramref name="plants"/>, when the combined
    /// supervisor set is empty, or when the nonconflict check exceeds supported product size limits.
    /// </exception>
    /// <exception cref="Exception">
    /// Thrown with message <c>"Conflicting Supervisors"</c> when <see cref="IsConflicting(IEnumerable{DeterministicFiniteAutomaton})"/>
    /// detects that the synthesized local supervisors (together with <paramref name="conflictResolvingSupervisor"/>)
    /// are conflicting.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Algorithm (local modular supervisory control; de Queiroz and Cury, 2000):
    /// <list type="number">
    ///   <item>
    ///     <description>
    ///       For each specification E_j, forms its local plant group by taking all plants sharing at least one event
    ///       with E_j and expanding transitively to include every remaining plant that shares an event with any
    ///       plant already in the group. Lazily composes the selected plants and caches the local plant by the
    ///       selected plant-index tuple so specifications sharing the same subsystem reuse the composition.
    ///     </description>
    ///   </item>
    ///   <item>
    ///     <description>
    ///       Synthesizes one nonblocking local supervisor per specification in parallel (controlled by
    ///       <see cref="Multicore"/>) via
    ///       <see cref="MonolithicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, bool)"/>.
    ///     </description>
    ///   </item>
    ///   <item>
    ///     <description>
    ///       Unions the local supervisors with <paramref name="conflictResolvingSupervisor"/>, verifies global
    ///       nonconflict via <see cref="IsConflicting(IEnumerable{DeterministicFiniteAutomaton})"/>.
    ///     </description>
    ///   </item>
    /// </list>
    /// </para>
    /// <para>
    /// Cached filtered plants are flattened on private copies before parallel synthesis.
    /// </para>
    /// <para>
    /// Complexity: Grouping plants takes O(p^2 * |Sigma|) per specification; local synthesis is exponential in the
    /// number of components in each local plant group; the final global conflict check is worst-case exponential in
    /// the number of supervisors (proportional to their reachable synchronous product).
    /// </para>
    /// <para>
    /// References:
    /// M. H. de Queiroz and J. E. R. Cury, "Modular Supervisory Control of Large Scale Discrete Event Systems", in
    /// Discrete Event Systems: Analysis and Control (WODES 2000), Kluwer, 103-110, 2000.
    /// doi:10.1007/978-1-4615-4493-7_10;
    /// W. M. Wonham and P. J. Ramadge, "Modular supervisory control of discrete-event systems", Mathematics of
    /// Control, Signals, and Systems 1(1), 13-30, 1988. doi:10.1007/BF02551233
    /// </para>
    /// </remarks>
    public static IEnumerable<DFA> LocalModularSupervisor(IEnumerable<DFA> plants, IEnumerable<DFA> specifications, IEnumerable<DFA> conflictResolvingSupervisor = null)
    {
        var plantArray = plants as DFA[] ?? plants.ToArray();
        var specificationArray = specifications as DFA[] ?? specifications.ToArray();
        conflictResolvingSupervisor ??= Array.Empty<DFA>();
        var localPlantCache = new Dictionary<string, DFA>();

        var localProblems = specificationArray
            .Select(e => (Plant: GetCachedLocalPlant(plantArray, e, localPlantCache), Specification: e))
            .ToArray();

        var supervisors = localProblems.AsParallel().WithDegreeOfParallelism(NumberOfThreads)
            .Select(automata => MonolithicSupervisor(new[] { automata.Plant }, new[] { automata.Specification }))
            .ToList();

        var complete = supervisors.Union(conflictResolvingSupervisor).ToList();

        if (IsConflicting(complete))
            throw new Exception("Conflicting Supervisors");
        return complete;
    }

    /// <summary>
    /// Synthesizes a set of nonconflicting local modular supervisors and outputs the lazily composed local compound
    /// plant associated with each specification.
    /// </summary>
    /// <param name="plants">
    /// The collection of plant component automata. Must not be <c>null</c> or contain <c>null</c> elements.
    /// </param>
    /// <param name="specifications">
    /// The collection of local specification automata. Must not be <c>null</c> or contain <c>null</c> elements, and
    /// every specification must share at least one event with at least one plant in <paramref name="plants"/>.
    /// </param>
    /// <param name="compoundPlants">
    /// When this method returns, contains the list of composed local plant automata—one per specification, in the
    /// order of <paramref name="specifications"/> (shared instances when multiple specifications map to the same
    /// local plant subset).
    /// </param>
    /// <param name="conflictResolvingSupervisor">
    /// Optional collection of additional coordinator/conflict-resolving supervisors to include in the nonconflict
    /// check and returned supervisor set; treated as empty when <c>null</c>.
    /// </param>
    /// <returns>
    /// A materialized <see cref="List{T}"/> containing the synthesized local supervisors unioned with
    /// <paramref name="conflictResolvingSupervisor"/>, verified to be globally nonconflicting.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="plants"/> or <paramref name="specifications"/> is <c>null</c>, or when
    /// <paramref name="conflictResolvingSupervisor"/> contains a <c>null</c> element.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when any specification shares no events with any plant in <paramref name="plants"/>, when the combined
    /// supervisor set is empty, or when the nonconflict check exceeds supported product size limits.
    /// </exception>
    /// <exception cref="Exception">
    /// Thrown with message <c>"Conflicting Supervisors"</c> when the combined supervisors conflict.
    /// </exception>
    /// <remarks>
    /// Identical to
    /// <see cref="LocalModularSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton})"/>,
    /// additionally returning the per-specification local compound plants in <paramref name="compoundPlants"/>
    /// (de Queiroz and Cury, 2000; Wonham and Ramadge, 1988).
    /// </remarks>
    public static IEnumerable<DFA> LocalModularSupervisor(IEnumerable<DFA> plants, IEnumerable<DFA> specifications,
        out List<DFA> compoundPlants, IEnumerable<DFA> conflictResolvingSupervisor = null)
    {
        var plantArray = plants as DFA[] ?? plants.ToArray();
        var specificationArray = specifications as DFA[] ?? specifications.ToArray();
        conflictResolvingSupervisor ??= Array.Empty<DFA>();
        var localPlantCache = new Dictionary<string, DFA>();

        var localProblems = specificationArray
            .Select(e => (Plant: GetCachedLocalPlant(plantArray, e, localPlantCache), Specification: e))
            .ToList();

        var supervisors = localProblems.AsParallel().WithDegreeOfParallelism(NumberOfThreads)
            .Select(automata => MonolithicSupervisor(new[] { automata.Plant }, new[] { automata.Specification }))
            .ToList();

        var complete = supervisors.Union(conflictResolvingSupervisor).ToList();

        if (IsConflicting(complete))
            throw new Exception("Conflicting Supervisors");

        compoundPlants = localProblems.Select(automata => automata.Plant).ToList();
        return complete;
    }

    /// <summary>
    /// Gets the plant associated with a local specification, reusing previous compositions when
    /// different specifications depend on the same subset of plants.
    /// </summary>
    /// <param name="plants">The complete plant array.</param>
    /// <param name="specification">The local specification.</param>
    /// <param name="cache">A cache indexed by the selected plant positions.</param>
    /// <returns>The composed local plant for the specification.</returns>
    private static DFA GetCachedLocalPlant(DFA[] plants, DFA specification, Dictionary<string, DFA> cache)
    {
        var selectedPlantIndexes = GetLocalModularPlantIndexes(plants, specification);

        var cacheKey = string.Join(",", selectedPlantIndexes);

        if (cache.TryGetValue(cacheKey, out var localPlant))
            return localPlant;

        localPlant = selectedPlantIndexes
            .Select(index => plants[index])
            .Aggregate((a, b) => a.ParallelCompositionWith(b, false));

        localPlant = FlattenFiltered(localPlant);
        cache[cacheKey] = localPlant;
        return localPlant;
    }

    /// <summary>
    /// Gets the indexes of plants that belong to a local modular group for a specification.
    /// The group starts with plants that share events with the specification and is then
    /// expanded until every plant that shares events with any plant in the group is included.
    /// </summary>
    /// <param name="plants">The complete plant array.</param>
    /// <param name="specification">The local specification.</param>
    /// <returns>The indexes of plants included in the local modular group.</returns>
    private static int[] GetLocalModularPlantIndexes(DFA[] plants, DFA specification)
    {
        var specificationEvents = new HashSet<AbstractEvent>(specification._eventsUnion);
        var selectedPlantIndexes = new List<int>();
        var selectedPlantIndexesSet = new HashSet<int>();
        var groupEvents = new HashSet<AbstractEvent>();

        for (var i = 0; i < plants.Length; ++i)
        {
            if (!specificationEvents.Overlaps(plants[i]._eventsUnion))
                continue;

            selectedPlantIndexes.Add(i);
            selectedPlantIndexesSet.Add(i);
            groupEvents.UnionWith(plants[i]._eventsUnion);
        }

        var changed = true;
        while (changed)
        {
            changed = false;

            for (var i = 0; i < plants.Length; ++i)
            {
                if (selectedPlantIndexesSet.Contains(i) || !groupEvents.Overlaps(plants[i]._eventsUnion))
                    continue;

                selectedPlantIndexes.Add(i);
                selectedPlantIndexesSet.Add(i);
                groupEvents.UnionWith(plants[i]._eventsUnion);
                changed = true;
            }
        }

        return selectedPlantIndexes.ToArray();
    }

    /// <summary>
    /// Synthesizes the maximally permissive (supremal) monolithic supervisor for the synchronous composition of
    /// <paramref name="plants"/> and <paramref name="specifications"/>.
    /// </summary>
    /// <param name="plants">
    /// A non-empty collection of plant component automata whose parallel composition forms the plant G. Must not be
    /// <c>null</c>, empty, or contain <c>null</c> elements.
    /// </param>
    /// <param name="specifications">
    /// A non-empty collection of specification automata whose parallel composition forms the specification E. Must
    /// not be <c>null</c>, empty, or contain <c>null</c> elements.
    /// </param>
    /// <param name="nonBlocking">
    /// <c>true</c> (default) to enforce nonblocking (coaccessibility) so that the supervisor realizes the supremal
    /// controllable and nonblocking sublanguage of L_m(G || E); <c>false</c> to enforce controllability and
    /// accessibility only.
    /// </param>
    /// <returns>
    /// A new <see cref="DeterministicFiniteAutomaton"/> named <c>"Sup(&lt;plant&gt;||&lt;spec&gt;)"</c> realizing
    /// the supremal controllable (and, when <paramref name="nonBlocking"/> is <c>true</c>, nonblocking) supervisor.
    /// Returns an empty automaton (<see cref="Size"/> equal to 0) if the supremal controllable sublanguage is empty.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="plants"/> or <paramref name="specifications"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <paramref name="plants"/> or <paramref name="specifications"/> is empty.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Algorithm (Ramadge-Wonham supremal controllable sublanguage fixed-point synthesis):
    /// <list type="number">
    ///   <item>
    ///     <description>
    ///       Lazily composes all <paramref name="plants"/> into G, all <paramref name="specifications"/> into E, and
    ///       forms G || E without pruning unreachable states.
    ///     </description>
    ///   </item>
    ///   <item>
    ///     <description>
    ///       Constructs per-component reverse transition tables and executes a multi-threaded forward DFS (controlled
    ///       by <see cref="Multicore"/>) from the initial composite state. Any state at which an uncontrollable
    ///       event enabled by G is disabled by E is rejected as bad, and backward uncontrollable propagation marks
    ///       all states that can uncontrollably reach a bad state.
    ///     </description>
    ///   </item>
    ///   <item>
    ///     <description>
    ///       Iterates until a fixed point is reached: removes states unreachable from the initial state (propagating
    ///       uncontrollable predecessors of pruned states), and—when <paramref name="nonBlocking"/> is
    ///       <c>true</c>—removes blocking (non-coaccessible) states and propagates uncontrollable predecessors of
    ///       blocking states.
    ///     </description>
    ///   </item>
    /// </list>
    /// </para>
    /// <para>
    /// Filtered operands are flattened on private copies.
    /// </para>
    /// <para>
    /// Complexity: Let |Q| &lt;= prod_i |Q_G,i| * prod_j |Q_E,j| be the composite state space size, |Sigma| the
    /// union alphabet size, and n the total number of plant and specification components. Each fixed-point pass
    /// takes O(|Q| * |Sigma| * n) time (with up to O(|Q|) passes in the worst case, so O(|Q|^2 * |Sigma| * n)
    /// worst-case time) and O(|Q| + sum_i (|Q_i| * |Sigma| + |delta_i|)) space.
    /// </para>
    /// <para>
    /// References:
    /// P. J. Ramadge and W. M. Wonham, "Supervisory Control of a Class of Discrete Event Processes", SIAM Journal
    /// on Control and Optimization 25(1), 206-230, 1987. doi:10.1137/0325013;
    /// W. M. Wonham and P. J. Ramadge, "On the Supremal Controllable Sublanguage of a Given Language", SIAM Journal
    /// on Control and Optimization 25(3), 637-659, 1987. doi:10.1137/0325036;
    /// C. G. Cassandras and S. Lafortune, "Introduction to Discrete Event Systems", 2nd ed., Springer, 2008.
    /// doi:10.1007/978-0-387-68612-7
    /// </para>
    /// </remarks>
    public static DFA MonolithicSupervisor(IEnumerable<DFA> plants, IEnumerable<DFA> specifications, bool nonBlocking = true)
    {
        var plant = plants.Aggregate((a, b) => a.ParallelCompositionWith(b, false));
        var specification = specifications.Aggregate((a, b) => a.ParallelCompositionWith(b, false));
        plant = FlattenFiltered(plant);
        var result = plant.ParallelCompositionWith(specification, false);
        if (!result.IsEmpty()) result.FindSupervisor(plant._statesList.Count, nonBlocking);

        result.Name = $"Sup({result.Name})";
        if (!result.IsEmpty()) result._numberOfPlants = plant._statesList.Count;

        return result;
    }

    /// <summary>
    /// Obsolete legacy routine that synthesizes a monolithic supervisor for a single <paramref name="plant"/> and
    /// <paramref name="spec"/>. Use
    /// <see cref="MonolithicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, bool)"/>
    /// instead.
    /// </summary>
    /// <param name="plant">The plant automaton. Must not be <c>null</c>.</param>
    /// <param name="spec">The specification automaton. Must not be <c>null</c>.</param>
    /// <returns>
    /// A new single-component <see cref="DeterministicFiniteAutomaton"/> named <c>"sup(&lt;plant&gt;||&lt;spec&gt;)"</c>
    /// built from the transitions whose origin and destination are not in the computed forbidden-state set.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Kept only for backward compatibility; prefer
    /// <see cref="MonolithicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, bool)"/>.
    /// Computes <c>sup = plant.ParallelCompositionWith(spec)</c>, seeds forbidden states where an uncontrollable
    /// event enabled in <paramref name="plant"/> is absent in <c>sup</c>, and iterates backward uncontrollable
    /// propagation and backward nonblocking verification before rebuilding the automaton from the remaining
    /// transitions (Wonham and Ramadge, 1987). Iteration stops when the forbidden set stabilizes.
    /// </para>
    /// </remarks>
    [Obsolete("MonolithicSupervisorLegacy is deprecated, please use MonolithicSupervisor instead.")]
    public static DFA MonolithicSupervisorLegacy(DFA plant, DFA spec)
    {
        var forbidden = new HashSet<AbstractState>();
        var sup = plant.ParallelCompositionWith(spec);
        var name = $"sup({sup.Name})";
        if (!sup.IsEmpty())
        {
            SupervisorPlantState(sup, plant, forbidden);
            // Propagation reaches a fixed point internally. Only new blocking states can restart it.
            do
            {
                VerifyControllability(sup, forbidden);
            } while (VerifyBlocking(sup, forbidden));
        }

        if (sup.IsEmpty() || forbidden.Contains(sup.InitialState))
            return EmptyComposition(name, sup.Events);

        var trans = sup.Transitions.Where(t => !forbidden.Contains(t.Origin) && !forbidden.Contains(t.Destination));
        return new DFA(trans, sup.InitialState, name, sup.Events).AccessiblePart;
    }

    /// <summary>
    /// Removes blocking states from the automaton.
    /// </summary>
    /// <param name="checkForBadStates">
    /// If <c>true</c>, the method also checks for and removes bad states.
    /// </param>
    /// <returns>
    /// <c>true</c> if new bad states were found and removed; otherwise, <c>false</c>.
    /// </returns>
    private bool RemoveBlockingStates(bool checkForBadStates = false)
    {
        if (IsEmpty()) return false;
        int n = _statesList.Count, i;

        var markedStates = new List<int>[n];
        var pos = new int[n];
        var statePos = new int[n];
        pos[n - 1] = -1;
        var statesStack = new Stack<StatesTuple>();

        var acceptAll = _validStates == null;
        _validStates ??= new Dictionary<StatesTuple, bool>(StatesTupleComparator.GetInstance());

        // Only the smaller seed set matters. Saturation avoids overflow on large implicit products.
        long markedCount = 1;
        for (i = 0; i < n; ++i)
        {
            var marked = markedStates[i] = new List<int>();
            for (var j = 0; j < _statesList[i].Length; ++j)
                if (_statesList[i][j].IsMarked) marked.Add(j);
            markedCount = Math.Min((long)_validStates.Count + 1, markedCount * marked.Count);
        }

        var scanValid = !acceptAll && _validStates.Count < markedCount;
        if (scanValid)
        {
            foreach (var state in _validStates.Keys)
            {
                state.Get(statePos, _bits, _maxSize);
                if (IsMarketState(statePos)) statesStack.Push(state);
            }
            foreach (var state in statesStack) _validStates[state] = true;
        }

        var scratch = new StatesTuple(_tupleSize);
        while (!scanValid && markedCount != 0)
        {
            for (i = n - 1; i >= 0; --i)
            {
                ++pos[i];
                if (pos[i] < markedStates[i].Count)
                    break;
                pos[i] = 0;
            }

            if (i < 0)
                break;

            for (i = 0; i < n; ++i)
                statePos[i] = markedStates[i][pos[i]];
            scratch.Set(statePos, _bits);
            if (!acceptAll && !_validStates.ContainsKey(scratch)) continue;
            var tuple = scratch.Copy();
            _validStates[tuple] = true;
            statesStack.Push(tuple);
        }

        Size = 0;
        if (statesStack.Count != 0 || checkForBadStates) MakeReverseTransitions();
        if (statesStack.Count != 0)
        {
            var tasks = new Task[NumberOfThreads - 1];
            for (i = 0; i < tasks.Length; ++i)
                tasks[i] = Task.Run(() => InverseSearchThread(acceptAll, statesStack));
            InverseSearchThread(acceptAll, statesStack);
            Task.WaitAll(tasks);
        }

        var vNewBadStates = false;
        var uncontrollableEventsCount = UncontrollableEventsCount;

        if (checkForBadStates)
        {
            var removedStates = (_validStates.Where(p => !p.Value).Select(p => p.Key)).ToList();
            vNewBadStates = removedStates.Aggregate(vNewBadStates, (current, p) => current | RemoveBadStates(p, uncontrollableEventsCount, true));
        }

        ReleaseReverseTransitions();
        foreach (var key in _validStates.Keys.ToArray())
            if (!_validStates[key]) _validStates.Remove(key);
            else _validStates[key] = false;

        return vNewBadStates;
    }

    private void ReleaseReverseTransitions()
    {
        _reverse = null;
        _participants = null;
        // Discard any old-format reverse table restored from a legacy file, too.
        if (_reverseTransitionsList != null) _reverseTransitionsList = null;
    }

    /// <summary>
    /// Maps supervisor states to corresponding plant states by traversing their transitions.
    /// </summary>
    /// <param name="sup">The supervisor DFA.</param>
    /// <param name="plant">The plant DFA.</param>
    /// <param name="forbidden">
    /// A set of forbidden abstract states that are not allowed in the mapping.
    /// </param>
    /// <returns>
    /// A dictionary mapping each supervisor state to its corresponding plant state.
    /// </returns>
    private static Dictionary<AbstractState, AbstractState> SupervisorPlantState(DFA sup, DFA plant, HashSet<AbstractState> forbidden)
    {
        var transG = plant.Transitions.ToLookup(t => t.Origin, t => (t.Trigger, t.Destination));
        var transS = sup.Transitions.ToLookup(t => t.Origin, t => (t.Trigger, t.Destination));

        var map = new Dictionary<AbstractState, AbstractState>((int)sup.Size);

        var frontier = new HashSet<(AbstractState, AbstractState)> { (sup.InitialState, plant.InitialState) };

        while (frontier.Any())
        {
            var newFrontier = new HashSet<(AbstractState, AbstractState)>();
            foreach (var (qs, qp) in frontier)
                map.Add(qs, qp);

            foreach (var (qs, qp) in frontier)
                foreach (var (e, dp) in transG[qp])
                {
                    var ds = transS[qs].Where(t => t.Trigger == e).DefaultIfEmpty((null, null)).SingleOrDefault().Destination;

                    if (ds == null)
                    {
                        if (!e.IsControllable)
                            forbidden.Add(qs);
                        continue;
                    }

                    if (!map.ContainsKey(ds))
                        newFrontier.Add((ds, dp));
                }

            frontier = newFrontier;
        }

        return map;
    }

    /// <summary>
    /// Verifies whether the supervisor is blocking by traversing reverse transitions.
    /// </summary>
    /// <param name="sup">The supervisor DFA.</param>
    /// <param name="forbidden">A set of forbidden abstract states.</param>
    /// <returns>
    /// <c>true</c> if blocking is detected; otherwise, <c>false</c>.
    /// </returns>
    private static bool VerifyBlocking(DFA sup, HashSet<AbstractState> forbidden)
    {
        var reverseTrans = sup.Transitions
            .Where(t => !forbidden.Contains(t.Origin) && !forbidden.Contains(t.Destination))
            .ToLookup(t => t.Destination, t => t.Origin);

        var frontier = new HashSet<AbstractState>(sup.MarkedStates.Except(forbidden));
        var visited = new HashSet<AbstractState>();

        while (frontier.Any())
        {
            visited.UnionWith(frontier);
            frontier = new HashSet<AbstractState>(frontier.SelectMany(d =>
                reverseTrans[d].Where(o => !visited.Contains(o))));
        }

        var unvisited = sup.States.Except(forbidden).Except(visited).ToList();
        forbidden.UnionWith(unvisited);

        return unvisited.Any();
    }

    /// <summary>
    /// Verifies the controllability of the supervisor by propagating forbidden states via uncontrollable transitions.
    /// </summary>
    /// <param name="sup">The supervisor DFA.</param>
    /// <param name="forbidden">A set of forbidden abstract states.</param>
    /// <returns>
    /// <c>true</c> if the supervisor is controllable; otherwise, <c>false</c>.
    /// </returns>
    private static bool VerifyControllability(DFA sup, HashSet<AbstractState> forbidden)
    {
        var controllable = true;
        var uncontrollableTrans = sup.Transitions.Where(t => !t.Trigger.IsControllable).ToList();
        while (true)
        {
            var newForbidden = uncontrollableTrans.AsParallel().WithDegreeOfParallelism(NumberOfThreads)
                .Where(t => forbidden.Contains(t.Destination) && !forbidden.Contains(t.Origin))
                .Select(t => t.Origin).ToList();

            if (!newForbidden.Any())
                return controllable;
            controllable = false;

            forbidden.UnionWith(newForbidden);
        }
    }

    /// <summary>
    /// [Experimental] Computes a control-equivalent reduced supervisor with fewer states relative to
    /// <paramref name="plant"/> by merging compatible supervisor states.
    /// </summary>
    /// <param name="plant">The plant automaton G. Must not be <c>null</c>.</param>
    /// <param name="supervisor">
    /// The supervisor automaton S to reduce. Must not be <c>null</c> or empty; every state of
    /// <paramref name="supervisor"/> should be reachable in synchronization with <paramref name="plant"/>.
    /// </param>
    /// <param name="maxIt">
    /// Maximum cumulative number of mergibility stack iterations allowed across the entire reduction search.
    /// Defaults to <see cref="long.MaxValue"/> (effectively unbounded); smaller values stop merging early and return
    /// a partially reduced supervisor.
    /// </param>
    /// <returns>
    /// A new <see cref="DeterministicFiniteAutomaton"/> named <c>"RED(&lt;supervisor.Name&gt;)"</c> representing the
    /// reduced supervisor.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <paramref name="plant"/> or <paramref name="supervisor"/> is empty.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Algorithm (based on the Su-Wonham supervisor reduction algorithm):
    /// <list type="number">
    ///   <item>
    ///     <description>
    ///       Completes the alphabets of <paramref name="plant"/> and <paramref name="supervisor"/> with self-loops
    ///       and finds synchronously matching plant-supervisor state pairs by BFS from their initial states.
    ///     </description>
    ///   </item>
    ///   <item>
    ///     <description>
    ///       For each supervisor state q, computes its enabled event set E(q), disabled controllable event set D(q)
    ///       (controllable plant events enabled at a matching plant state but disabled at q), supervisor marking
    ///       M(q), and matched plant marking T(q), defining compatibility R(q_1, q_2) as no enable/disable conflict
    ///       and consistent marking (note: this implementation enforces <c>T[q1] != T[q2] || M[q1] == M[q2]</c>,
    ///       which also requires M(q_1) = M(q_2) when both T(q_1) and T(q_2) are false).
    ///     </description>
    ///   </item>
    ///   <item>
    ///     <description>
    ///       Orders states by ascending |D(q)| then descending |E(q)| and greedily merges pairs of equivalence
    ///       classes whose transitive closure under shared outgoing transitions remains pairwise R-compatible and
    ///       within <paramref name="maxIt"/> total checks, forming the quotient automaton with numbered states
    ///       (<c>"0"</c>, <c>"1"</c>, ...) and dropping self-loop-only events outside the plant alphabet.
    ///     </description>
    ///   </item>
    /// </list>
    /// Neither <paramref name="plant"/> nor <paramref name="supervisor"/> is mutated.
    /// </para>
    /// <para>
    /// Complexity: Computing matching pairs takes O(|Q_P| * |Q_S| * |Sigma|) worst-case time; greedy merging tries
    /// up to O(|Q_S|^2) representative pairs with cumulative inner stack steps bounded by <paramref name="maxIt"/>
    /// (polynomial in |Q_S| and |Sigma|, worst-case O(|Q_S|^4 * |Sigma|) when unbounded). Space is
    /// O(|Q_P| * |Q_S| + |Q_S|^2 + |delta_P| + |delta_S|).
    /// </para>
    /// <para>
    /// References:
    /// R. Su and W. M. Wonham, "Supervisor Reduction for Discrete-Event Systems", Discrete Event Dynamic Systems
    /// 14(1), 31-53, 2004. doi:10.1023/B:DISC.0000005009.40749.b6;
    /// W. M. Wonham and K. Cai, "Supervisory Control of Discrete-Event Systems", Springer (Communications and
    /// Control Engineering), 2019. doi:10.1007/978-3-319-77452-7
    /// </para>
    /// </remarks>
    public static DFA ReduceSupervisor(DFA plant, DFA supervisor, long maxIt = long.MaxValue)
    {
        var (trans, initial, alphabet) = Reduction(plant, supervisor, null, maxIt);
        return new DFA(trans, initial, $"RED({supervisor.Name})", alphabet);
    }

    /// <summary>
    /// [Experimental] Decomposes a global <paramref name="supervisor"/> into one localized supervisor per agent in
    /// <paramref name="agents"/> relative to <paramref name="globalPlant"/>.
    /// </summary>
    /// <param name="globalPlant">The composed global plant automaton. Must not be <c>null</c>.</param>
    /// <param name="supervisor">The global supervisor automaton to localize. Must not be <c>null</c> or empty.</param>
    /// <param name="agents">
    /// The collection of agent (component plant) automata for which localized supervisors are constructed. Must not
    /// be <c>null</c> or contain <c>null</c> elements.
    /// </param>
    /// <param name="maxIt">
    /// Maximum cumulative number of mergibility stack iterations allowed per agent reduction. Defaults to
    /// <see cref="long.MaxValue"/>.
    /// </param>
    /// <returns>
    /// A materialized array of localized supervisor automata—one per agent, each named
    /// <c>"LOC(&lt;supervisor.Name&gt;, (&lt;agent.Name&gt;))"</c>. Because agents are processed in parallel without
    /// ordering, the returned order may not match the order of <paramref name="agents"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="agents"/> is <c>null</c>.</exception>
    /// <exception cref="AggregateException">
    /// Thrown when reduction fails for one or more agents (for example, wrapping <see cref="KeyNotFoundException"/>
    /// or <see cref="InvalidOperationException"/>).
    /// </exception>
    /// <remarks>
    /// <para>
    /// Standard SCT assumes Sigma_S is a subset of Sigma_G. If not, the first input agent (if any)
    /// also retains all supervisor-only events, even pure self-loops. The plant stutters on them,
    /// so they are disabled exactly where the supervisor has no transition (Cai and Wonham, 2010).
    /// </para>
    /// <para>
    /// For each agent G_k in <paramref name="agents"/> (processed in parallel with concurrency controlled by
    /// <see cref="Multicore"/>), runs the control-cover reduction algorithm of
    /// <see cref="ReduceSupervisor(DeterministicFiniteAutomaton, DeterministicFiniteAutomaton, long)"/> with the
    /// disabled-event target set restricted to G_k's alphabet E_k. The resulting localized supervisor retains E_k
    /// together with only those communication events outside E_k that label a non-self-loop transition in the
    /// reduced automaton. Inputs are not mutated.
    /// </para>
    /// <para>
    /// Complexity: Executes one supervisor reduction per agent (see
    /// <see cref="ReduceSupervisor(DeterministicFiniteAutomaton, DeterministicFiniteAutomaton, long)"/>),
    /// parallelized across worker threads.
    /// </para>
    /// <para>
    /// References:
    /// W. M. Wonham and K. Cai, "Supervisory Control of Discrete-Event Systems", Springer (Communications and
    /// Control Engineering), 2019. doi:10.1007/978-3-319-77452-7;
    /// R. Su and W. M. Wonham, "Supervisor Reduction for Discrete-Event Systems", Discrete Event Dynamic Systems
    /// 14(1), 31-53, 2004. doi:10.1023/B:DISC.0000005009.40749.b6
    /// </para>
    /// </remarks>
    public static IEnumerable<DFA> LocalizeSupervisor(DFA globalPlant, DFA supervisor, IEnumerable<DFA> agents, long maxIt = long.MaxValue)
    {
        var extras = supervisor.Events.Except(globalPlant.Events).ToArray();
        DFA Localize(DFA agent, bool includeExtras)
        {
            var targets = agent.Events.ToSet();
            if (includeExtras) targets.UnionWith(extras);
            var (trans, initial, alphabet) = Reduction(globalPlant, supervisor, targets, maxIt);
            return new DFA(trans, initial, $"LOC({supervisor.Name}, ({agent.Name}))", alphabet);
        }

        if (extras.Length == 0)
            return agents.AsParallel().WithDegreeOfParallelism(NumberOfThreads).Select(agent => Localize(agent, false)).ToArray();

        return agents.Select((agent, index) => (agent, index)).AsParallel().WithDegreeOfParallelism(NumberOfThreads)
            .Select(item => Localize(item.agent, item.index == 0)).ToArray();
    }

    /// <summary>
    /// [Experimental] Synthesizes a nonblocking monolithic supervisor for <paramref name="plants"/> and
    /// <paramref name="specifications"/> and localizes it to each plant component.
    /// </summary>
    /// <param name="plants">
    /// A non-empty, re-enumerable collection of plant component automata. Must not be <c>null</c>, empty, or contain
    /// <c>null</c> elements (enumerated twice: once for parallel composition and once for localization).
    /// </param>
    /// <param name="specifications">
    /// A non-empty collection of specification automata. Must not be <c>null</c>, empty, or contain <c>null</c>
    /// elements.
    /// </param>
    /// <param name="maxIt">
    /// Maximum cumulative number of mergibility stack iterations allowed per agent localization. Defaults to
    /// <see cref="long.MaxValue"/>.
    /// </param>
    /// <returns>
    /// A materialized array of localized supervisor automata, one per plant in <paramref name="plants"/> (in
    /// unspecified parallel order).
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="plants"/> or <paramref name="specifications"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <paramref name="plants"/> or <paramref name="specifications"/> is empty.
    /// </exception>
    /// <exception cref="AggregateException">
    /// Thrown when localization fails for one or more plant components (for example, when the synthesized monolithic
    /// supervisor is empty).
    /// </exception>
    /// <remarks>
    /// Composes the global plant with <see cref="ParallelComposition(IEnumerable{DeterministicFiniteAutomaton}, bool)"/>,
    /// computes the nonblocking monolithic supervisor via
    /// <see cref="MonolithicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, bool)"/>,
    /// and delegates to
    /// <see cref="LocalizeSupervisor(DeterministicFiniteAutomaton, DeterministicFiniteAutomaton, IEnumerable{DeterministicFiniteAutomaton}, long)"/>
    /// (Wonham and Cai, 2019; Su and Wonham, 2004).
    /// </remarks>
    public static IEnumerable<DFA> MonolithicLocalizedSupervisor(IEnumerable<DFA> plants, IEnumerable<DFA> specifications, long maxIt = long.MaxValue)
    {
        var plant = ParallelComposition(plants);
        var sup = MonolithicSupervisor(new[] { plant }, specifications, true);
        return LocalizeSupervisor(plant, sup, plants, maxIt);
    }

    /// <summary>
    /// [Experimental] Synthesizes a nonblocking monolithic supervisor for <paramref name="plants"/> and
    /// <paramref name="specifications"/> and reduces it with
    /// <see cref="ReduceSupervisor(DeterministicFiniteAutomaton, DeterministicFiniteAutomaton, long)"/>.
    /// </summary>
    /// <param name="plants">
    /// A non-empty collection of plant component automata. Must not be <c>null</c>, empty, or contain <c>null</c>
    /// elements.
    /// </param>
    /// <param name="specifications">
    /// A non-empty collection of specification automata. Must not be <c>null</c>, empty, or contain <c>null</c>
    /// elements.
    /// </param>
    /// <param name="maxIt">
    /// Maximum cumulative number of mergibility stack iterations allowed during supervisor reduction. Defaults to
    /// <see cref="long.MaxValue"/>.
    /// </param>
    /// <returns>
    /// A new <see cref="DeterministicFiniteAutomaton"/> representing the reduced monolithic supervisor.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="plants"/> or <paramref name="specifications"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <paramref name="plants"/> or <paramref name="specifications"/> is empty, or when the synthesized
    /// monolithic supervisor is empty.
    /// </exception>
    /// <remarks>
    /// Composes the global plant with <see cref="ParallelComposition(IEnumerable{DeterministicFiniteAutomaton}, bool)"/>,
    /// computes the nonblocking monolithic supervisor via
    /// <see cref="MonolithicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, bool)"/>,
    /// and reduces it via <see cref="ReduceSupervisor(DeterministicFiniteAutomaton, DeterministicFiniteAutomaton, long)"/>
    /// (Su and Wonham, 2004; Wonham and Cai, 2019).
    /// </remarks>
    public static DFA MonolithicReducedSupervisor(IEnumerable<DFA> plants, IEnumerable<DFA> specifications, long maxIt = long.MaxValue)
    {
        var plant = ParallelComposition(plants);
        var sup = MonolithicSupervisor(new[] { plant }, specifications, true);
        return ReduceSupervisor(plant, sup, maxIt);
    }

    /// <summary>
    /// [Experimental] Synthesizes nonconflicting local modular supervisors—one per specification—and localizes each
    /// local supervisor to its directly participating plant components.
    /// </summary>
    /// <param name="plants">
    /// A thread-safe re-enumerable collection of plant component automata (enumerated concurrently across
    /// specifications). Must not be <c>null</c> or contain <c>null</c> elements.
    /// </param>
    /// <param name="specifications">
    /// A non-empty collection of local specification automata, each sharing at least one event with at least one
    /// plant in <paramref name="plants"/>. Must not be <c>null</c> or contain <c>null</c> elements.
    /// </param>
    /// <param name="maxIt">
    /// Maximum cumulative number of mergibility stack iterations allowed per agent localization. Defaults to
    /// <see cref="long.MaxValue"/>.
    /// </param>
    /// <returns>
    /// A materialized array containing all localized supervisors flattened across all specifications (in unspecified
    /// parallel order).
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="specifications"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <paramref name="specifications"/> is empty or when the conflict check exceeds supported product
    /// size limits.
    /// </exception>
    /// <exception cref="AggregateException">
    /// Thrown when a parallel local-synthesis or localization task fails (for example, if <paramref name="plants"/>
    /// is <c>null</c>, if a specification shares no events with any plant, or if localization fails on a component).
    /// </exception>
    /// <exception cref="Exception">
    /// Thrown with message <c>"Conflicting Supervisors"</c> when <see cref="IsConflicting(IEnumerable{DeterministicFiniteAutomaton})"/>
    /// detects a conflict among the synthesized local supervisors.
    /// </exception>
    /// <remarks>
    /// <para>
    /// For each specification (in parallel, controlled by <see cref="Multicore"/>), selects the plants directly
    /// sharing at least one event with that specification (unlike
    /// <see cref="LocalModularSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton})"/>,
    /// this does not take the transitive event-sharing closure across plants), composes them into a local plant,
    /// synthesizes a nonblocking local supervisor, verifies global nonconflict of all local supervisors via
    /// <see cref="IsConflicting(IEnumerable{DeterministicFiniteAutomaton})"/>,
    /// and localizes each local supervisor to its selected local plants via
    /// <see cref="LocalizeSupervisor(DeterministicFiniteAutomaton, DeterministicFiniteAutomaton, IEnumerable{DeterministicFiniteAutomaton}, long)"/>.
    /// </para>
    /// <para>
    /// References: de Queiroz and Cury (2000); Wonham and Cai (2019); Su and Wonham (2004).
    /// </para>
    /// </remarks>
    public static IEnumerable<DFA> LocalModularLocalizedSupervisor(IEnumerable<DFA> plants, IEnumerable<DFA> specifications, long maxIt = long.MaxValue)
    {
        var supervisors = specifications.AsParallel().WithDegreeOfParallelism(NumberOfThreads).Select(spec =>
        {
            var localPlants = plants.Where(p => p._eventsUnion.Intersect(spec._eventsUnion).Any()).ToArray();
            var localPlant = ParallelComposition(localPlants);
            var localSup = MonolithicSupervisor(new[] { localPlant }, new[] { spec }, true);
            return (localPlant, localSup, localPlants);
        }).ToList();

        if (IsConflicting(supervisors.Select(t => t.localSup)))
            throw new Exception("Conflicting Supervisors");
        return supervisors.AsParallel().WithDegreeOfParallelism(NumberOfThreads).SelectMany(t => LocalizeSupervisor(t.localPlant, t.localSup, t.localPlants, maxIt)).ToArray();
    }

    /// <summary>
    /// [Experimental] Synthesizes nonconflicting local modular supervisors—one per specification—and reduces each
    /// local supervisor relative to its local plant.
    /// </summary>
    /// <param name="plants">
    /// A thread-safe re-enumerable collection of plant component automata (enumerated concurrently across
    /// specifications). Must not be <c>null</c> or contain <c>null</c> elements.
    /// </param>
    /// <param name="specifications">
    /// A non-empty collection of local specification automata, each sharing at least one event with at least one
    /// plant in <paramref name="plants"/>. Must not be <c>null</c> or contain <c>null</c> elements.
    /// </param>
    /// <param name="maxIt">
    /// Maximum cumulative number of mergibility stack iterations allowed per local supervisor reduction. Defaults to
    /// <see cref="long.MaxValue"/>.
    /// </param>
    /// <returns>
    /// A materialized array containing one reduced local supervisor per specification (in unspecified parallel
    /// order).
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="specifications"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when <paramref name="specifications"/> is empty or when the conflict check exceeds supported product
    /// size limits.
    /// </exception>
    /// <exception cref="AggregateException">
    /// Thrown when a parallel local-synthesis or reduction task fails (for example, if <paramref name="plants"/> is
    /// <c>null</c>, if a specification shares no events with any plant, or if reduction fails on a local supervisor).
    /// </exception>
    /// <exception cref="Exception">
    /// Thrown with message <c>"Conflicting Supervisors"</c> when <see cref="IsConflicting(IEnumerable{DeterministicFiniteAutomaton})"/>
    /// detects a conflict among the synthesized local supervisors.
    /// </exception>
    /// <remarks>
    /// <para>
    /// For each specification (in parallel, controlled by <see cref="Multicore"/>), selects the plants directly
    /// sharing at least one event with that specification (without transitive closure over other plants), composes
    /// them into a local plant, synthesizes a nonblocking local supervisor, verifies global nonconflict of all local
    /// supervisors via <see cref="IsConflicting(IEnumerable{DeterministicFiniteAutomaton})"/>, and reduces each local supervisor via
    /// <see cref="ReduceSupervisor(DeterministicFiniteAutomaton, DeterministicFiniteAutomaton, long)"/>.
    /// </para>
    /// <para>
    /// References: de Queiroz and Cury (2000); Su and Wonham (2004).
    /// </para>
    /// </remarks>
    public static IEnumerable<DFA> LocalModularReducedSupervisor(IEnumerable<DFA> plants, IEnumerable<DFA> specifications, long maxIt = long.MaxValue)
    {
        var supervisors = specifications.AsParallel().WithDegreeOfParallelism(NumberOfThreads).Select(spec =>
        {
            var localPlants = plants.Where(p => p._eventsUnion.Intersect(spec._eventsUnion).Any()).ToArray();
            var localPlant = ParallelComposition(localPlants);
            var localSup = MonolithicSupervisor(new[] { localPlant }, new[] { spec }, true);
            return (localPlant, localSup);
        }).ToList();

        if (IsConflicting(supervisors.Select(t => t.localSup)))
            throw new Exception("Conflicting Supervisors");
        return supervisors.AsParallel().WithDegreeOfParallelism(NumberOfThreads).Select(t => ReduceSupervisor(t.localPlant, t.localSup, maxIt)).ToArray();
    }

    /// <summary>
    /// Performs the reduction of the supervisor relative to the plant.
    /// </summary>
    /// <param name="P">The plant DFA.</param>
    /// <param name="S">The supervisor DFA.</param>
    /// <param name="Ek">
    /// A set of events to be localized; if <c>null</c>, all events from the plant are considered.
    /// </param>
    /// <param name="maxIt">The maximum number of iterations allowed.</param>
    /// <returns>
    /// A tuple containing:
    /// <list type="bullet">
    ///   <item><description>An array of transitions for the reduced DFA.</description></item>
    ///   <item><description>The initial abstract state of the reduced DFA.</description></item>
    ///   <item><description>The retained alphabet, including events disabled in every state.</description></item>
    /// </list>
    /// </returns>
    private static (Transition[] trans, AbstractState initial, HashSet<AbstractEvent> alphabet) Reduction(DFA P, DFA S, HashSet<AbstractEvent> Ek, long maxIt = long.MaxValue)
    {
        if (S.IsEmpty() || P.IsEmpty()) throw new InvalidOperationException("Reduction requires nonempty automata.");
        AbstractEvent[] events;
        var localizing = Ek != null;
        if (!localizing)
        {
            Ek = P.Events.ToSet();
            events = Ek.Where(e => e.IsControllable).ToArray();
        }
        else
            events = Ek.ToArray();

        var eventsP = P.Events.Except(S.Events).ToArray();
        var eventsS = S.Events.Except(P.Events).ToArray();

        var transP = P.Transitions.Union(P.States.SelectMany(q => eventsS.Select(e => new Transition(q, e, q)))).GroupBy(t => t.Origin).ToDictionary(g => g.Key, g => g.ToArray());
        var transS = S.Transitions.Union(S.States.SelectMany(q => eventsP.Select(e => new Transition(q, e, q)))).GroupBy(t => t.Origin).ToDictionary(g => g.Key, g => g.ToArray());

        foreach (var q in P.States) transP.TryAdd(q, Array.Empty<Transition>());
        foreach (var q in S.States) transS.TryAdd(q, Array.Empty<Transition>());
        var pairs = MatchingPairs(P, S, transP, transS);
        foreach (var q in transS.Keys) pairs.TryAdd(q, Array.Empty<AbstractState>());

        var E = transS.ToDictionary(k => k.Key, k => new HashSet<AbstractEvent>(k.Value.Select(t => t.Trigger)));
        var D = transS.ToDictionary(k => k.Key, k => events.Where(e => k.Value.All(t => t.Trigger != e) &&
            (eventsS.Contains(e) || pairs[k.Key].Any(qp => transP[qp].Any(t => t.Trigger == e)))).ToSet());
        var M = transS.ToDictionary(k => k.Key, k => k.Key.IsMarked);
        var T = pairs.ToDictionary(k => k.Key, k => k.Value.Any(qp => qp.IsMarked));

        bool R(AbstractState q1, AbstractState q2) =>
            !E[q1].Intersect(D[q2]).Any() &&
            !E[q2].Intersect(D[q1]).Any() &&
            (T[q1] != T[q2] || M[q1] == M[q2]);

        var states = S.States.OrderBy(q => D[q].Count).ThenByDescending(q => E[q].Count).ToArray();
        var stateIdx = Enumerable.Range(0, states.Length).ToDictionary(i => states[i], i => i);
        var C = Enumerable.Range(0, states.Length).Select(i => new HashSet<int> { i }).ToArray();
        var waitList = new HashSet<(int, int)>();
        int cnode, it = 0;

        bool CheckMergibility(int i, int j)
        {
            var stack = new Stack<Tuple<int, int>>();
            stack.Push(new Tuple<int, int>(i, j));

            while (stack.Count > 0)
            {
                if (it++ > maxIt)
                    return false;

                var pair = stack.Pop();
                i = pair.Item1;
                j = pair.Item2;

                var Xp = waitList.Where(p => p.Item1 == i).Select(p => p.Item2)
                    .Union(waitList.Where(p => p.Item2 == i).Select(p => p.Item1))
                    .Aggregate((IEnumerable<int>)C[i], (acc, e) => acc.Union(C[e]));

                foreach (var xp in Xp)
                {
                    var Xq = waitList.Where(p => p.Item1 == j).Select(p => p.Item2)
                        .Union(waitList.Where(p => p.Item2 == j).Select(p => p.Item1))
                        .Aggregate((IEnumerable<int>)C[j], (acc, e) => acc.Union(C[e]));

                    foreach (var xq in Xq)
                    {
                        if (waitList.Contains((xp, xq)) || waitList.Contains((xq, xp)))
                            continue;
                        if (!R(states[xp], states[xq]))
                            return false;
                        waitList.Add((xp, xq));
                        var evs = transS[states[xp]].Select(t => t.Trigger)
                            .Intersect(transS[states[xq]].Select(t => t.Trigger));
                        foreach (var ev in evs)
                        {
                            var xpd = stateIdx[transS[states[xp]].Single(t => t.Trigger == ev).Destination];
                            var xqd = stateIdx[transS[states[xq]].Single(t => t.Trigger == ev).Destination];

                            if (xpd == xqd || waitList.Contains((xqd, xpd)) || waitList.Contains((xpd, xqd)))
                                continue;
                            if (C[xpd].Min() < cnode || C[xqd].Min() < cnode)
                                return false;
                            stack.Push(new Tuple<int, int>(xpd, xqd));
                        }
                    }
                }
            }

            return true;
        }

        for (int i = 0; i < states.Length; i++)
        {
            if (i > C[i].Min())
                continue;
            for (int j = i + 1; j < states.Length; j++)
            {
                if (j > C[j].Min())
                    continue;
                waitList.Clear();
                cnode = i;
                var flag = false;

                flag = CheckMergibility(i, j);

                if (!flag)
                    continue;

                foreach (var (x, y) in waitList)
                {
                    var set = C[x];
                    set.UnionWith(C[y]);

                    foreach (var k in set)
                        C[k] = set;
                }
            }
        }

        var cover = C.Distinct().ToArray();
        var snum = 0;
        var cover2state = cover.OrderBy(x => x.Contains(stateIdx[S.InitialState]) ? 0 : 1)
            .ToDictionary(set => set, set => new State($"{snum++}", set.Any(q => states[q].IsMarked) &&
                (!localizing || eventsS.Length == 0 || !set.Any(q => T[states[q]] && !M[states[q]]))
                ? Marking.Marked : Marking.Unmarked));

        var trans = transS.SelectMany(k => k.Value)
            .Select(t => new Transition(cover2state[C[stateIdx[t.Origin]]], t.Trigger, cover2state[C[stateIdx[t.Destination]]]))
            .Distinct().ToArray();

        var Ecom = S.Events.Except(Ek).Where(e => trans.Any(t => t.Origin != t.Destination && t.Trigger == e)).ToArray();
        var Eloc = Ek.Union(Ecom).ToSet();
        if (!localizing)
            Eloc.UnionWith(S.Events.Except(trans.Select(t => t.Trigger)));

        trans = trans.Where(t => Eloc.Contains(t.Trigger)).ToArray();

        var initial = cover2state[cover.Single(x => x.Contains(stateIdx[S.InitialState]))];

        return (trans, initial, Eloc);
    }

    /// <summary>
    /// Computes matching pairs between plant and supervisor states based on common transitions.
    /// </summary>
    /// <param name="P">The plant DFA.</param>
    /// <param name="S">The supervisor DFA.</param>
    /// <param name="transP">A dictionary grouping plant transitions by origin state.</param>
    /// <param name="transS">A dictionary grouping supervisor transitions by origin state.</param>
    /// <returns>
    /// A dictionary mapping each supervisor state to an array of corresponding plant states.
    /// </returns>
    private static Dictionary<AbstractState, AbstractState[]> MatchingPairs(DFA P, DFA S, Dictionary<AbstractState, Transition[]> transP, Dictionary<AbstractState, Transition[]> transS)
    {
        var visited = new HashSet<(AbstractState qp, AbstractState qs)>();
        var front = new HashSet<(AbstractState, AbstractState)> { (P.InitialState, S.InitialState) };

        while (front.Any())
        {
            visited.UnionWith(front);

            var nextFront = new HashSet<(AbstractState, AbstractState)>();

            foreach (var (qp, qs) in front)
            {
                var events = transP[qp].Select(t => t.Trigger).Intersect(transS[qs].Select(t => t.Trigger)).ToArray();
                foreach (var ev in events)
                {
                    var qpd = transP[qp].Single(t => t.Trigger == ev).Destination;
                    var qsd = transS[qs].Single(t => t.Trigger == ev).Destination;
                    var dest = (qpd, qsd);

                    if (!visited.Contains(dest))
                        nextFront.Add(dest);
                }
            }

            front = nextFront;
        }

        return visited.GroupBy(p => p.qs).ToDictionary(g => g.Key, g => g.Select(p => p.qp).ToArray());
    }
}
