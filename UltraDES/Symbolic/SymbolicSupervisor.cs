using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

namespace UltraDES.Symbolic;

/// <summary>
/// Represents a symbolically synthesized monolithic supervisor backed by reduced ordered binary decision diagrams
/// (ROBDDs) without explicitly enumerating the synchronous product state space.
/// </summary>
/// <remarks>
/// <para>
/// A <see cref="SymbolicSupervisor"/> encodes the closed-loop controlled behavior of a set of plant automata
/// (<see cref="Plants"/>) and specification automata (<see cref="Specifications"/>) synthesized via
/// <see cref="DeterministicFiniteAutomaton.SymbolicMonolithicSupervisor(IEnumerable{DeterministicFiniteAutomaton}, IEnumerable{DeterministicFiniteAutomaton}, SymbolicSynthesisOptions)"/>
/// or modular symbolic synthesis. Each component automaton <c>a</c> in <see cref="Automata"/> has its local states
/// indexed <c>0 .. |Q_a| - 1</c> (with its initial state assigned code <c>0</c>) and encoded using
/// <c>ceil(log2(|Q_a|))</c> interleaved current-state/next-state MSB-first Boolean variables in <see cref="Manager"/>
/// (zero variables for single-state automata).
/// </para>
/// <para>
/// Internally, the supervisor holds referenced BDD roots in <see cref="Manager"/> for the allowed-state
/// (controlled-behavior) predicate <c>N</c>, the reachable state set <c>R</c>, the controllable event guards
/// <c>G_e = N AND pre_e(N)</c>, unpartitioned transition relations, the initial predicate <c>X0</c>, and the
/// marked predicate <c>Xm</c>. Local transition tables support stepping for all events, including those whose
/// BDD partitions were released after synthesis. Query methods validate tuples in <see cref="Automata"/> order and
/// evaluate the underlying BDDs directly without materializing an explicit automaton.
/// </para>
/// <para>
/// <b>Thread safety.</b> Not thread-safe when the underlying <see cref="Manager"/> is concurrently modified or
/// shared with other symbolic operations. Do not call <see cref="BddManager.DelRef"/> on handles owned by this
/// instance.
/// </para>
/// <para>
/// References:
/// P. J. Ramadge and W. M. Wonham, "Supervisory Control of a Class of Discrete Event Processes",
/// SIAM Journal on Control and Optimization 25(1), 206-230, 1987. doi:10.1137/0325013;
/// W. M. Wonham and P. J. Ramadge, "On the Supremal Controllable Sublanguage of a Given Language",
/// SIAM Journal on Control and Optimization 25(3), 637-659, 1987. doi:10.1137/0325036;
/// S. B. Thuijsman, D. Hendriks and M. A. Reniers, "Reducing the computational effort of symbolic supervisor
/// synthesis", Discrete Event Dynamic Systems 34, 689-732, 2024. doi:10.1007/s10626-024-00403-4
/// </para>
/// </remarks>
public sealed class SymbolicSupervisor
{
    private readonly DeterministicFiniteAutomaton[] _automata;
    private readonly AbstractEvent[] _events;
    private readonly Dictionary<AbstractEvent, int> _eventToIndex;
    private readonly AbstractState[][] _automatonStates;
    private readonly Dictionary<AbstractState, int>[] _stateToCode;
    private readonly int[] _bitCount;
    private readonly int[] _firstVar;
    private readonly int[][] _eventAutomata;
    private readonly Dictionary<int, Dictionary<int, int>>[] _transitionsByAutomaton;

    private readonly BddManager _manager;
    private readonly SymbolicSharedContext _sharedContext;
    private readonly SymbolicSharedContext.AutomatonBlock[] _sharedBlocks;
    private readonly int _controlledBehavior;
    private readonly int _reachable;
    private readonly int[] _controllableGuards;
    private readonly int[] _transitions;
    private readonly int _initialPredicate;
    private readonly int _markedPredicate;
    private readonly AbstractState[] _initialState;
    private bool _released;

    internal SymbolicSupervisor(
        DeterministicFiniteAutomaton[] plants,
        DeterministicFiniteAutomaton[] specifications,
        DeterministicFiniteAutomaton[] automata,
        AbstractEvent[] events,
        Dictionary<AbstractEvent, int> eventToIndex,
        AbstractState[][] automatonStates,
        Dictionary<AbstractState, int>[] stateToCode,
        int[] bitCount,
        int[] firstVar,
        int[][] eventAutomata,
        Dictionary<int, Dictionary<int, int>>[] transitionsByAutomaton,
        BddManager manager,
        int controlledBehavior,
        int reachable,
        int[] controllableGuards,
        int[] transitions,
        int initialPredicate,
        int markedPredicate,
        bool isEmpty,
        BigInteger reachableStateCount,
        AbstractState[] initialState,
        SymbolicSynthesisStatistics statistics,
        SymbolicSharedContext sharedContext = null,
        SymbolicSharedContext.AutomatonBlock[] sharedBlocks = null)
    {
        Plants = Array.AsReadOnly(plants);
        Specifications = Array.AsReadOnly(specifications);
        _automata = automata;
        Automata = Array.AsReadOnly(automata);
        _events = events;
        Events = Array.AsReadOnly(events);
        _eventToIndex = eventToIndex;
        _automatonStates = automatonStates;
        _stateToCode = stateToCode;
        _bitCount = bitCount;
        _firstVar = firstVar;
        _eventAutomata = eventAutomata;
        _transitionsByAutomaton = transitionsByAutomaton;

        _manager = manager;
        _sharedContext = sharedContext;
        _sharedBlocks = sharedBlocks;
        _controlledBehavior = controlledBehavior;
        _reachable = reachable;
        _controllableGuards = controllableGuards;
        _transitions = transitions;
        _initialPredicate = initialPredicate;
        _markedPredicate = markedPredicate;
        _initialState = initialState;

        IsEmpty = isEmpty;
        ReachableStateCount = reachableStateCount;
        Statistics = statistics;
    }

    /// <summary>
    /// Gets a read-only list of the plant automata in the order supplied to synthesis.
    /// </summary>
    public IReadOnlyList<DeterministicFiniteAutomaton> Plants { get; }

    /// <summary>
    /// Gets a read-only list of the specification automata in the order supplied to synthesis (may be empty).
    /// </summary>
    public IReadOnlyList<DeterministicFiniteAutomaton> Specifications { get; }

    /// <summary>
    /// Gets a read-only list of all automata participating in synthesis (<see cref="Plants"/> followed by
    /// <see cref="Specifications"/>), defining the exact tuple order required by state query methods such as
    /// <see cref="IsReachable"/>, <see cref="IsAllowed"/>, <see cref="IsEnabled"/>, <see cref="EnabledEvents"/>,
    /// and <see cref="TryStep"/>.
    /// </summary>
    public IReadOnlyList<DeterministicFiniteAutomaton> Automata { get; }

    /// <summary>
    /// Gets a read-only list of all distinct events appearing across the alphabets and transitions of
    /// <see cref="Plants"/> and <see cref="Specifications"/>, in model discovery order.
    /// </summary>
    public IReadOnlyList<AbstractEvent> Events { get; }

    /// <summary>
    /// Gets a value indicating whether the synthesized supervisor has empty closed-loop behavior
    /// (no allowed initial state exists, or an input automaton has no initial state).
    /// </summary>
    public bool IsEmpty { get; }

    /// <summary>
    /// Gets the exact number of composite states reachable from <see cref="InitialState"/> in the closed-loop system
    /// under supervision (<see cref="BigInteger.Zero"/> when <see cref="IsEmpty"/> is <c>true</c>).
    /// </summary>
    public BigInteger ReachableStateCount { get; }

    /// <summary>
    /// Gets the <see cref="SymbolicSynthesisStatistics"/> collected during synthesis of this supervisor.
    /// </summary>
    public SymbolicSynthesisStatistics Statistics { get; }

    /// <summary>
    /// Gets the underlying <see cref="BddManager"/> owning the BDD handles of this supervisor (for advanced inspection).
    /// </summary>
    /// <remarks>
    /// Mutating reference counts of handles held internally by this supervisor will invalidate subsequent queries.
    /// </remarks>
    public BddManager Manager => _manager;

    /// <summary>
    /// Gets the number of distinct non-terminal BDD nodes shared across the controlled-behavior predicate <c>N</c> and
    /// all controllable event guard predicates (equal to <see cref="SymbolicSynthesisStatistics.SupervisorBddNodes"/>).
    /// </summary>
    public int SupervisorBddNodes => Statistics.SupervisorBddNodes;

    /// <summary>
    /// Gets a newly allocated array containing the initial composite state tuple in <see cref="Automata"/> order,
    /// or <c>null</c> if <see cref="IsEmpty"/> is <c>true</c>.
    /// </summary>
    /// <remarks>
    /// Returns a defensive clone of the internal tuple on every access.
    /// </remarks>
    public AbstractState[] InitialState => _initialState == null ? null : (AbstractState[])_initialState.Clone();

    internal int[] BitCount => _bitCount;

    internal int[] FirstVar => _firstVar;

    internal int ControlledBehavior => _controlledBehavior;

    internal int[] ControllableGuards => _controllableGuards;

    internal SymbolicSharedContext SharedContext => _sharedContext;

    internal SymbolicSharedContext.AutomatonBlock[] SharedBlocks => _sharedBlocks;

    internal bool IsReleased => _released;

    internal DeterministicFiniteAutomaton[] AutomataArray => _automata;

    internal AbstractEvent[] EventsArray => _events;

    internal Dictionary<AbstractEvent, int> EventToIndex => _eventToIndex;

    internal AbstractState[][] AutomatonStates => _automatonStates;

    internal Dictionary<AbstractState, int>[] StateToCode => _stateToCode;

    internal int[][] EventAutomata => _eventAutomata;

    internal Dictionary<int, Dictionary<int, int>>[] TransitionsByAutomaton => _transitionsByAutomaton;

    internal int ReachablePredicate => _reachable;

    internal int InitialPredicate => _initialPredicate;

    internal int MarkedPredicate => _markedPredicate;

    internal int[] TransitionsArray => _transitions;

    internal AbstractState[] InitialStateInternal => _initialState;

    internal string SupervisorName => BuildSupervisorName();

    /// <summary>
    /// Releases all BDD root references held by this supervisor in its <see cref="BddManager"/>
    /// exactly once and marks it released. A released supervisor must never be returned to callers.
    /// </summary>
    internal void Release()
    {
        if (_released) return;
        _released = true;

        _manager.DelRef(_controlledBehavior);
        _manager.DelRef(_reachable);
        _manager.DelRef(_initialPredicate);
        _manager.DelRef(_markedPredicate);

        for (var i = 0; i < _controllableGuards.Length; i++)
            _manager.DelRef(_controllableGuards[i]);

        for (var i = 0; i < _transitions.Length; i++)
            _manager.DelRef(_transitions[i]);
    }

    /// <summary>
    /// Determines whether the specified composite state tuple is reachable from <see cref="InitialState"/> in the
    /// closed-loop supervised system.
    /// </summary>
    /// <param name="state">A composite state tuple with one local state per automaton in <see cref="Automata"/> order.</param>
    /// <returns><c>true</c> if <paramref name="state"/> is reachable under supervision; otherwise <c>false</c>.</returns>
    /// <remarks>
    /// Validates and binary-encodes <paramref name="state"/> into current-state BDD variables and evaluates the
    /// reachable-state ROBDD <c>R</c>.
    /// Complexity: O(n + V) time and space, where n = <see cref="Automata"/> count and V = <see cref="BddManager.VariableCount"/>.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> or one of its elements is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="state"/> does not have length equal to <see cref="Automata"/> count, or contains a state not
    /// belonging to the corresponding automaton.
    /// </exception>
    public bool IsReachable(IReadOnlyList<AbstractState> state)
    {
        var codes = new int[_automata.Length];
        var assignment = new bool[_manager.VariableCount];
        ValidateAndEncodeState(state, codes, assignment);
        return _manager.Evaluate(_reachable, assignment);
    }

    /// <summary>
    /// Determines whether the specified composite state tuple belongs to the final allowed-state
    /// (controlled-behavior) predicate <c>N</c>.
    /// </summary>
    /// <param name="state">A composite state tuple with one local state per automaton in <see cref="Automata"/> order.</param>
    /// <returns><c>true</c> if <paramref name="state"/> satisfies <c>N</c>; otherwise <c>false</c>.</returns>
    /// <remarks>
    /// A state may satisfy <c>N</c> (be safe, controllable, and coreachable) without being forward-reachable from
    /// <see cref="InitialState"/>; use <see cref="IsReachable"/> to test closed-loop reachability.
    /// Complexity: O(n + V) time and space, where n = <see cref="Automata"/> count and V = <see cref="BddManager.VariableCount"/>.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> or one of its elements is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="state"/> does not have length equal to <see cref="Automata"/> count, or contains a state not
    /// belonging to the corresponding automaton.
    /// </exception>
    public bool IsAllowed(IReadOnlyList<AbstractState> state)
    {
        var codes = new int[_automata.Length];
        var assignment = new bool[_manager.VariableCount];
        ValidateAndEncodeState(state, codes, assignment);
        return _manager.Evaluate(_controlledBehavior, assignment);
    }

    /// <summary>
    /// Determines whether event <paramref name="e"/> is enabled in the closed-loop system at <paramref name="state"/>.
    /// </summary>
    /// <param name="state">A composite state tuple with one local state per automaton in <see cref="Automata"/> order.</param>
    /// <param name="e">The event to query.</param>
    /// <returns>
    /// <c>true</c> if <paramref name="state"/> satisfies <c>N</c>, <paramref name="e"/> belongs to
    /// <see cref="Events"/>, and <paramref name="e"/> is enabled under supervision at <paramref name="state"/>;
    /// otherwise <c>false</c>.
    /// </returns>
    /// <remarks>
    /// After confirming <paramref name="state"/> satisfies <c>N</c>, evaluates the controllable event guard BDD
    /// <c>G_e = N AND pre_e(N)</c> when <paramref name="e"/> is controllable, or checks local transition availability
    /// across all participating automata when <paramref name="e"/> is uncontrollable (since <c>N</c> already excludes
    /// uncontrollable specification violations).
    /// Complexity: O(n + V) time and space, where n = <see cref="Automata"/> count and V = <see cref="BddManager.VariableCount"/>.
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="state"/>, one of its elements, or <paramref name="e"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="state"/> does not have length equal to <see cref="Automata"/> count, or contains a state not
    /// belonging to the corresponding automaton.
    /// </exception>
    public bool IsEnabled(IReadOnlyList<AbstractState> state, AbstractEvent e)
    {
        if (e == null) throw new ArgumentNullException(nameof(e));
        var codes = new int[_automata.Length];
        var assignment = new bool[_manager.VariableCount];
        ValidateAndEncodeState(state, codes, assignment);

        if (!_manager.Evaluate(_controlledBehavior, assignment)) return false;
        if (!_eventToIndex.TryGetValue(e, out var evIdx)) return false;

        return IsEventEnabledInAllowedState(evIdx, codes, assignment);
    }

    /// <summary>
    /// Returns all events enabled in the closed-loop system at <paramref name="state"/>, in <see cref="Events"/> order.
    /// </summary>
    /// <param name="state">A composite state tuple with one local state per automaton in <see cref="Automata"/> order.</param>
    /// <returns>
    /// A newly allocated list of enabled events at <paramref name="state"/>, or an empty list if
    /// <paramref name="state"/> does not satisfy <c>N</c> or enables no events.
    /// </returns>
    /// <remarks>
    /// Encodes <paramref name="state"/> once, checks membership in <c>N</c>, and tests each event in
    /// <see cref="Events"/> against its controllable guard BDD or local uncontrollable transition tables.
    /// Complexity: O(|Sigma| * (n + V)) time and O(n + V + |Sigma|) space, where |Sigma| = <see cref="Events"/> count,
    /// n = <see cref="Automata"/> count, and V = <see cref="BddManager.VariableCount"/>.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> or one of its elements is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="state"/> does not have length equal to <see cref="Automata"/> count, or contains a state not
    /// belonging to the corresponding automaton.
    /// </exception>
    public IReadOnlyList<AbstractEvent> EnabledEvents(IReadOnlyList<AbstractState> state)
    {
        var codes = new int[_automata.Length];
        var assignment = new bool[_manager.VariableCount];
        ValidateAndEncodeState(state, codes, assignment);

        if (!_manager.Evaluate(_controlledBehavior, assignment))
            return Array.Empty<AbstractEvent>();

        var enabled = new List<AbstractEvent>();
        for (var evIdx = 0; evIdx < _events.Length; evIdx++)
        {
            if (IsEventEnabledInAllowedState(evIdx, codes, assignment))
                enabled.Add(_events[evIdx]);
        }

        return enabled;
    }

    /// <summary>
    /// Computes the unique deterministic closed-loop successor of <paramref name="state"/> under event <paramref name="e"/>.
    /// </summary>
    /// <param name="state">A composite state tuple with one local state per automaton in <see cref="Automata"/> order.</param>
    /// <param name="e">The triggering event.</param>
    /// <param name="next">
    /// When this method returns <c>true</c>, receives a newly allocated composite state tuple in <see cref="Automata"/>
    /// order (with participating automata advanced along their <paramref name="e"/>-transitions and non-participating
    /// automata unchanged); receives <c>null</c> when this method returns <c>false</c>.
    /// </param>
    /// <returns>
    /// <c>true</c> if <paramref name="state"/> satisfies <c>N</c> and <paramref name="e"/> is enabled at
    /// <paramref name="state"/>; otherwise <c>false</c>.
    /// </returns>
    /// <remarks>
    /// Complexity: O(n + V) time and space, where n = <see cref="Automata"/> count and V = <see cref="BddManager.VariableCount"/>.
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="state"/>, one of its elements, or <paramref name="e"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="state"/> does not have length equal to <see cref="Automata"/> count, or contains a state not
    /// belonging to the corresponding automaton.
    /// </exception>
    public bool TryStep(IReadOnlyList<AbstractState> state, AbstractEvent e, out AbstractState[] next)
    {
        if (e == null) throw new ArgumentNullException(nameof(e));
        var codes = new int[_automata.Length];
        var assignment = new bool[_manager.VariableCount];
        ValidateAndEncodeState(state, codes, assignment);

        if (!_manager.Evaluate(_controlledBehavior, assignment) ||
            !_eventToIndex.TryGetValue(e, out var evIdx) ||
            !IsEventEnabledInAllowedState(evIdx, codes, assignment))
        {
            next = null;
            return false;
        }

        next = ComputeNextState(evIdx, codes);
        return true;
    }

    /// <summary>
    /// Materializes the reachable closed-loop behavior of this symbolic supervisor as an explicit
    /// <see cref="DeterministicFiniteAutomaton"/> via breadth-first search starting from <see cref="InitialState"/>.
    /// </summary>
    /// <param name="maxStates">
    /// Positive upper bound on the number of reachable composite states allowed for explicit enumeration.
    /// Defaults to <c>1_000_000</c>.
    /// </param>
    /// <returns>
    /// A new explicit <see cref="DeterministicFiniteAutomaton"/> representing the reachable controlled system, named
    /// <c>SymSup(A1||A2||...)</c> and preserving the full alphabet <see cref="Events"/>.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Enumerates reachable composite states by breadth-first search over encoded tuples and event guards.
    /// Each explicit <see cref="State"/> is named by joining its component state string representations with
    /// <c>'|'</c>, adding a numeric suffix on collisions, and is marked if every component local state is marked. Events
    /// that are disabled at every reachable state are retained in the returned automaton's alphabet so that subsequent
    /// parallel compositions preserve synchronization semantics.
    /// </para>
    /// <para>
    /// Complexity: O(|R| * |Sigma| * (n + V)) time and O(|R| * (n + |Sigma|)) space, where |R| =
    /// <see cref="ReachableStateCount"/> (&lt;= <paramref name="maxStates"/>), |Sigma| = <see cref="Events"/> count,
    /// n = <see cref="Automata"/> count, and V = <see cref="BddManager.VariableCount"/>.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxStates"/> is less than or equal to zero.</exception>
    /// <exception cref="InvalidOperationException">
    /// <see cref="IsEmpty"/> is <c>true</c>, <see cref="ReachableStateCount"/> exceeds <paramref name="maxStates"/>,
    /// or breadth-first discovery attempts to exceed <paramref name="maxStates"/> states.
    /// </exception>
    public DeterministicFiniteAutomaton ToDeterministicFiniteAutomaton(int maxStates = 1_000_000)
    {
        if (maxStates <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxStates), maxStates, "maxStates must be positive.");
        if (IsEmpty)
            throw new InvalidOperationException("Cannot convert an empty symbolic supervisor to a DeterministicFiniteAutomaton.");
        if (ReachableStateCount > maxStates)
            throw new InvalidOperationException(
                $"The symbolic supervisor has {ReachableStateCount} reachable states, which exceeds maxStates ({maxStates}).");

        var numAut = _automata.Length;
        var initCodes = new int[numAut];
        var usedNames = new HashSet<string>(StringComparer.Ordinal);
        var initState = CreateCompositeState(initCodes, usedNames);

        var visited = new Dictionary<int[], State>(IntArrayEqualityComparer.Instance)
        {
            [initCodes] = initState
        };

        var queue = new Queue<(int[] Codes, State CompositeState)>();
        queue.Enqueue((initCodes, initState));

        var transitions = new List<Transition>();
        var assignment = new bool[_manager.VariableCount];
        var nextCodes = new int[numAut];

        while (queue.Count > 0)
        {
            var (codes, currentState) = queue.Dequeue();
            for (var a = 0; a < numAut; a++) EncodeCurrentCode(a, codes[a], assignment);
            if (!_manager.Evaluate(_controlledBehavior, assignment)) continue;

            for (var evIdx = 0; evIdx < _events.Length; evIdx++)
            {
                var ev = _events[evIdx];
                if (ev.IsControllable && !_manager.Evaluate(_controllableGuards[evIdx], assignment)) continue;
                if (!TryStepCodes(evIdx, codes, nextCodes)) continue;

                if (!visited.TryGetValue(nextCodes, out var nextState))
                {
                    if (visited.Count >= maxStates)
                        throw new InvalidOperationException(
                            $"Reachable state enumeration exceeded maxStates ({maxStates}).");

                    // The scratch array is reused across events. Only newly discovered keys need storage.
                    var key = (int[])nextCodes.Clone();
                    nextState = CreateCompositeState(key, usedNames);
                    visited.Add(key, nextState);
                    queue.Enqueue((key, nextState));
                }

                transitions.Add(new Transition(currentState, ev, nextState));
            }
        }

        // Keep the whole alphabet (also events disabled everywhere): it matters in parallel compositions.
        return new DeterministicFiniteAutomaton(transitions, initState, BuildSupervisorName(), _events);
    }

    /// <summary>
    /// Determines symbolically whether the synchronous composition of the closed-loop behaviors of
    /// <paramref name="supervisors"/> is conflicting (blocking), i.e. whether some reachable composite state cannot
    /// reach a state that is marked in every participating automaton.
    /// </summary>
    /// <param name="supervisors">The non-empty collection of symbolic supervisors to check for conflict.</param>
    /// <returns>
    /// <c>true</c> if the composed closed-loop system is blocking, has no allowed initial state, or any supervisor in
    /// <paramref name="supervisors"/> is empty; otherwise <c>false</c>.
    /// </returns>
    /// <remarks>
    /// Delegates to <see cref="IsConflicting(IReadOnlyList{SymbolicSupervisor}, out BigInteger)"/> using default
    /// <see cref="SymbolicSynthesisOptions"/>. Semantics match
    /// <see cref="DeterministicFiniteAutomaton.IsConflicting(IEnumerable{DeterministicFiniteAutomaton})"/> applied to
    /// the explicit conversions of <paramref name="supervisors"/>, without materializing any explicit automaton.
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="supervisors"/> is <c>null</c> or contains a <c>null</c> element.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="supervisors"/> contains no elements.
    /// </exception>
    /// <exception cref="OutOfMemoryException">
    /// The BDD node table reaches maximum capacity (<c>2^30</c> slots) and garbage collection cannot reclaim any slots.
    /// </exception>
    public static bool IsConflicting(IReadOnlyList<SymbolicSupervisor> supervisors) =>
        IsConflicting(supervisors, out _);

    /// <summary>
    /// Determines symbolically whether the synchronous composition of the closed-loop behaviors of
    /// <paramref name="supervisors"/> is conflicting (blocking) and reports the exact number of reachable composite
    /// states in the composed closed-loop system.
    /// </summary>
    /// <param name="supervisors">The non-empty collection of symbolic supervisors to check for conflict.</param>
    /// <param name="reachableStates">
    /// Receives the exact number of reachable states in the composed closed-loop system, or <see cref="BigInteger.Zero"/>
    /// if any supervisor in <paramref name="supervisors"/> is empty or the global initial state is disallowed.
    /// </param>
    /// <returns>
    /// <c>true</c> if the composed closed-loop system is blocking, has no allowed initial state, or any supervisor in
    /// <paramref name="supervisors"/> is empty; otherwise <c>false</c>.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Semantics match
    /// <see cref="DeterministicFiniteAutomaton.IsConflicting(IEnumerable{DeterministicFiniteAutomaton})"/> applied to
    /// the explicit conversions of <paramref name="supervisors"/>, without materializing any explicit automaton.
    /// </para>
    /// <para>
    /// <b>Algorithm.</b> (1) Returns <c>true</c> immediately with <paramref name="reachableStates"/> set to <c>0</c>
    /// if any supervisor has <see cref="IsEmpty"/> equal to <c>true</c>. (2) If all supervisors share the same
    /// internal shared BDD context (produced by modular symbolic synthesis with
    /// <see cref="SymbolicSynthesisOptions.ShareBddManagerAcrossModules"/> enabled), conjoins their <c>N</c>
    /// predicates and controllable event guards directly without copying; otherwise forms the union of automata by
    /// reference equality, allocates a fresh <see cref="BddManager"/> using default
    /// <see cref="SymbolicSynthesisOptions"/> (DCSH variable ordering, Chaining reachability), and structurally
    /// translates each supervisor's <c>N</c> and controllable guards into the union manager via memoized recursion.
    /// (3) Forms the global initial set <c>X0 AND allN</c>, global marked set <c>Xm AND allN</c>, and guarded global
    /// transition relations. (4) Computes the forward-reachable set <c>R</c>, sets
    /// <paramref name="reachableStates"/> = <c>SatCount(R)</c>, computes the coreachable set
    /// <c>C = BRS(R, edges, R AND globalMarked)</c>, and returns <c>true</c> if and only if <c>R \ C</c> is non-empty.
    /// </para>
    /// <para>
    /// <b>Complexity.</b> Worst-case exponential in the total number of BDD variables of the union of automata, as
    /// ROBDD sizes during symbolic reachability can grow exponentially in the worst case.
    /// </para>
    /// <para>
    /// References:
    /// W. M. Wonham and P. J. Ramadge, "Modular supervisory control of discrete-event systems",
    /// Mathematics of Control, Signals, and Systems 1(1), 13-30, 1988. doi:10.1007/BF02551233;
    /// M. H. de Queiroz and J. E. R. Cury, "Modular Supervisory Control of Large Scale Discrete Event Systems",
    /// in Discrete Event Systems: Analysis and Control (WODES 2000), Kluwer, 103-110, 2000.
    /// doi:10.1007/978-1-4615-4493-7_10;
    /// S. B. Thuijsman, D. Hendriks and M. A. Reniers, "Reducing the computational effort of symbolic supervisor
    /// synthesis", Discrete Event Dynamic Systems 34, 689-732, 2024. doi:10.1007/s10626-024-00403-4
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="supervisors"/> is <c>null</c> or contains a <c>null</c> element.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="supervisors"/> contains no elements.
    /// </exception>
    /// <exception cref="OutOfMemoryException">
    /// The BDD node table reaches maximum capacity (<c>2^30</c> slots) and garbage collection cannot reclaim any slots.
    /// </exception>
    public static bool IsConflicting(IReadOnlyList<SymbolicSupervisor> supervisors, out BigInteger reachableStates) =>
        SymbolicSynthesisEngine.IsConflicting(supervisors, options: null, out reachableStates);

    internal static bool IsConflicting(
        IReadOnlyList<SymbolicSupervisor> supervisors,
        SymbolicSynthesisOptions options,
        out BigInteger reachableStates) =>
        SymbolicSynthesisEngine.IsConflicting(supervisors, options, out reachableStates);

    /// <summary>
    /// Evaluates the raw controllable event guard BDD for <paramref name="e"/> directly at <paramref name="state"/>,
    /// without intersecting with <see cref="IsAllowed"/> or local transition availability.
    /// </summary>
    /// <param name="state">A composite state tuple with one local state per automaton in <see cref="Automata"/> order.</param>
    /// <param name="e">A controllable event belonging to <see cref="Events"/>.</param>
    /// <returns>
    /// <c>true</c> if the guard BDD of <paramref name="e"/> evaluates to <c>true</c> at <paramref name="state"/>;
    /// otherwise <c>false</c>.
    /// </returns>
    /// <remarks>
    /// Useful for inspecting guard predicates before and after don't-care minimization via
    /// <see cref="ReduceGuards(SymbolicGuardReductionOptions)"/>, including on don't-care states where the plant does
    /// not enable <paramref name="e"/>.
    /// Complexity: O(n + V) time and space, where n = <see cref="Automata"/> count and V = <see cref="BddManager.VariableCount"/>.
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="state"/>, one of its elements, or <paramref name="e"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="state"/> does not match <see cref="Automata"/>, or <paramref name="e"/> is not a controllable
    /// event in <see cref="Events"/>.
    /// </exception>
    public bool EvaluateGuard(IReadOnlyList<AbstractState> state, AbstractEvent e)
    {
        if (e == null) throw new ArgumentNullException(nameof(e));
        if (!e.IsControllable)
            throw new ArgumentException($"Event '{e}' is not controllable and has no controllable guard BDD.", nameof(e));
        if (!_eventToIndex.TryGetValue(e, out var evIdx))
            throw new ArgumentException($"Event '{e}' does not belong to this symbolic supervisor's alphabet.", nameof(e));

        var codes = new int[_automata.Length];
        var assignment = new bool[_manager.VariableCount];
        ValidateAndEncodeState(state, codes, assignment);
        return _manager.Evaluate(_controllableGuards[evIdx], assignment);
    }

    /// <summary>
    /// Simplifies the controllable event guard BDDs of this symbolic supervisor using Coudert and Madre (1990)
    /// don't-care minimization while preserving exact closed-loop behavior with <see cref="Plants"/>.
    /// </summary>
    /// <param name="options">
    /// Optional guard-reduction configuration. When <c>null</c>, default <see cref="SymbolicGuardReductionOptions"/>
    /// are used.
    /// </param>
    /// <returns>
    /// A <see cref="SymbolicGuardReductionResult"/> containing the new guard-reduced <see cref="SymbolicSupervisor"/>
    /// and per-event BDD node and support statistics.
    /// </returns>
    /// <remarks>
    /// Delegates to <see cref="SymbolicSupervisorReduction.ReduceGuards(SymbolicSupervisor, SymbolicGuardReductionOptions)"/>.
    /// Does not mutate this supervisor.
    /// </remarks>
    public SymbolicGuardReductionResult ReduceGuards(SymbolicGuardReductionOptions options = null) =>
        SymbolicSupervisorReduction.ReduceGuards(this, options);

    /// <summary>
    /// Reduces this symbolic supervisor directly to a compact explicit <see cref="DeterministicFiniteAutomaton"/>
    /// using symbolic BDD block refinement and optional BDD control-cover merging, without materializing the full
    /// explicit supervisor state space.
    /// </summary>
    /// <param name="options">
    /// Optional reduction configuration controlling strategy, marking preservation, and block limits. When
    /// <c>null</c>, default <see cref="SymbolicReductionOptions"/> are used.
    /// </param>
    /// <returns>
    /// A <see cref="SymbolicDfaReductionResult"/> containing the reduced explicit supervisor automaton and reduction
    /// metrics.
    /// </returns>
    /// <remarks>
    /// Delegates to
    /// <see cref="SymbolicSupervisorReduction.ReduceToDeterministicFiniteAutomaton(SymbolicSupervisor, SymbolicReductionOptions)"/>.
    /// Does not mutate this supervisor.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// <see cref="IsEmpty"/> is <c>true</c>, or the symbolic block count exceeds
    /// <see cref="SymbolicReductionOptions.MaxBlocks"/>.
    /// </exception>
    public SymbolicDfaReductionResult ReduceToDeterministicFiniteAutomaton(SymbolicReductionOptions options = null) =>
        SymbolicSupervisorReduction.ReduceToDeterministicFiniteAutomaton(this, options);

    /// <summary>
    /// Decomposes this symbolic supervisor into one compact explicit local DFA controller per controllable event
    /// using symbolic event localization (Cai and Wonham, 2010), without materializing the full explicit supervisor.
    /// </summary>
    /// <param name="options">
    /// Optional reduction configuration controlling strategy, marking preservation, and block limits. When
    /// <c>null</c>, default <see cref="SymbolicReductionOptions"/> are used.
    /// </param>
    /// <returns>
    /// A <see cref="SymbolicLocalizationResult"/> containing the per-event localized DFA controllers, an optional
    /// marking controller when marking preservation requires one, and reduction statistics.
    /// </returns>
    /// <remarks>
    /// Delegates to <see cref="SymbolicSupervisorReduction.LocalizeByEvent(SymbolicSupervisor, SymbolicReductionOptions)"/>.
    /// Does not mutate this supervisor.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// <see cref="IsEmpty"/> is <c>true</c>, or the symbolic block count for a localized controller exceeds
    /// <see cref="SymbolicReductionOptions.MaxBlocks"/>.
    /// </exception>
    public SymbolicLocalizationResult LocalizeByEvent(SymbolicReductionOptions options = null) =>
        SymbolicSupervisorReduction.LocalizeByEvent(this, options);

    /// <summary>
    /// Decomposes this symbolic supervisor into compact explicit local DFA controllers for the specified controllable
    /// events using symbolic event localization (Cai and Wonham, 2010).
    /// </summary>
    /// <param name="targetEvents">
    /// Controllable events in <see cref="Events"/> for which localized controllers are computed.
    /// </param>
    /// <param name="options">
    /// Optional reduction configuration controlling strategy, marking preservation, and block limits. When
    /// <c>null</c>, default <see cref="SymbolicReductionOptions"/> are used.
    /// </param>
    /// <returns>
    /// A <see cref="SymbolicLocalizationResult"/> containing localized controllers for <paramref name="targetEvents"/>.
    /// </returns>
    /// <remarks>
    /// Delegates to
    /// <see cref="SymbolicSupervisorReduction.LocalizeByEvent(SymbolicSupervisor, IEnumerable{AbstractEvent}, SymbolicReductionOptions)"/>.
    /// Does not mutate this supervisor.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="targetEvents"/> or one of its elements is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// An event in <paramref name="targetEvents"/> is not controllable or does not belong to <see cref="Events"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <see cref="IsEmpty"/> is <c>true</c>, or the symbolic block count for a localized controller exceeds
    /// <see cref="SymbolicReductionOptions.MaxBlocks"/>.
    /// </exception>
    public SymbolicLocalizationResult LocalizeByEvent(
        IEnumerable<AbstractEvent> targetEvents,
        SymbolicReductionOptions options = null) =>
        SymbolicSupervisorReduction.LocalizeByEvent(this, targetEvents, options);

    /// <summary>
    /// Returns a human-readable summary of this symbolic supervisor, including its composite name and either
    /// <c>[Empty]</c> or its <see cref="ReachableStateCount"/> and <see cref="SupervisorBddNodes"/>.
    /// </summary>
    /// <returns>
    /// A formatted string of the form <c>SymSup(A1||A2||...) [Empty]</c> when <see cref="IsEmpty"/> is <c>true</c>, or
    /// <c>SymSup(A1||A2||...) [States: ..., BDD Nodes: ...]</c> otherwise.
    /// </returns>
    public override string ToString()
    {
        var name = BuildSupervisorName();
        return IsEmpty
            ? $"{name} [Empty]"
            : $"{name} [States: {ReachableStateCount}, BDD Nodes: {SupervisorBddNodes}]";
    }

    private void ValidateAndEncodeState(IReadOnlyList<AbstractState> state, int[] codes, bool[] assignment)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        var numAut = _automata.Length;
        if (state.Count != numAut)
            throw new ArgumentException($"Expected a state tuple of length {numAut}, but got {state.Count}.", nameof(state));

        for (var a = 0; a < numAut; a++)
        {
            var s = state[a];
            if (s == null)
                throw new ArgumentNullException(nameof(state), $"State at index {a} (automaton '{_automata[a].Name}') is null.");

            if (!_stateToCode[a].TryGetValue(s, out var code))
                throw new ArgumentException(
                    $"State '{s}' does not belong to automaton '{_automata[a].Name}' at index {a}.",
                    nameof(state));

            codes[a] = code;

            EncodeCurrentCode(a, code, assignment);
        }
    }

    private void EncodeCurrentCode(int a, int code, bool[] assignment)
    {
        var bits = _bitCount[a];
        var baseVar = _firstVar[a];
        for (var k = 0; k < bits; k++)
            assignment[baseVar + 2 * k] = ((code >> (bits - 1 - k)) & 1) != 0;
    }

    private bool TryStepCodes(int evIdx, int[] codes, int[] nextCodes)
    {
        Array.Copy(codes, nextCodes, codes.Length);
        foreach (var a in _eventAutomata[evIdx])
        {
            if (!_transitionsByAutomaton[a].TryGetValue(evIdx, out var trans) ||
                !trans.TryGetValue(codes[a], out nextCodes[a])) return false;
        }

        return true;
    }

    private bool IsEventEnabledInAllowedState(int evIdx, int[] codes, bool[] assignment)
    {
        if (_events[evIdx].IsControllable && !_manager.Evaluate(_controllableGuards[evIdx], assignment))
            return false;

        // Enabled in an allowed state iff every involved automaton also defines a local transition for this event.
        var involved = _eventAutomata[evIdx];
        for (var i = 0; i < involved.Length; i++)
        {
            var a = involved[i];
            if (!_transitionsByAutomaton[a].TryGetValue(evIdx, out var trans) || !trans.ContainsKey(codes[a]))
                return false;
        }

        return true;
    }

    private AbstractState[] ComputeNextState(int evIdx, int[] codes)
    {
        var numAut = _automata.Length;
        var next = new AbstractState[numAut];
        for (var a = 0; a < numAut; a++)
            next[a] = _automatonStates[a][codes[a]];

        var involved = _eventAutomata[evIdx];
        for (var i = 0; i < involved.Length; i++)
        {
            var a = involved[i];
            var destCode = _transitionsByAutomaton[a][evIdx][codes[a]];
            next[a] = _automatonStates[a][destCode];
        }

        return next;
    }

    private State CreateCompositeState(int[] codes, HashSet<string> usedNames)
    {
        var allMarked = true;
        var sb = new StringBuilder();
        for (var i = 0; i < codes.Length; i++)
        {
            if (i > 0) sb.Append('|');
            var state = _automatonStates[i][codes[i]];
            sb.Append(state);
            if (!state.IsMarked) allMarked = false;
        }

        var baseName = sb.ToString();
        var name = baseName;
        for (var suffix = 1; !usedNames.Add(name); suffix++) name = $"{baseName}#{suffix}";
        return new State(name, allMarked ? Marking.Marked : Marking.Unmarked);
    }

    private string BuildSupervisorName()
    {
        var sb = new StringBuilder("SymSup(");
        for (var i = 0; i < _automata.Length; i++)
        {
            if (i > 0) sb.Append("||");
            sb.Append(_automata[i].Name);
        }

        sb.Append(')');
        return sb.ToString();
    }

    private sealed class IntArrayEqualityComparer : IEqualityComparer<int[]>
    {
        public static readonly IntArrayEqualityComparer Instance = new IntArrayEqualityComparer();

        public bool Equals(int[] x, int[] y)
        {
            if (ReferenceEquals(x, y)) return true;
            if (x == null || y == null || x.Length != y.Length) return false;
            for (var i = 0; i < x.Length; i++)
                if (x[i] != y[i]) return false;
            return true;
        }

        public int GetHashCode(int[] obj)
        {
            unchecked
            {
                var hash = 17;
                for (var i = 0; i < obj.Length; i++)
                    hash = hash * 31 + obj[i];
                return hash;
            }
        }
    }
}
