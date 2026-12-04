using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

namespace UltraDES.Symbolic;

/// <summary>
/// Represents a symbolically synthesized monolithic supervisor backed by ROBDDs.
/// </summary>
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
    /// Gets the plant automata in the order given to synthesis.
    /// </summary>
    public IReadOnlyList<DeterministicFiniteAutomaton> Plants { get; }

    /// <summary>
    /// Gets the specification automata in the order given to synthesis.
    /// </summary>
    public IReadOnlyList<DeterministicFiniteAutomaton> Specifications { get; }

    /// <summary>
    /// Gets all automata (plants followed by specifications) in the tuple order used by state query methods.
    /// </summary>
    public IReadOnlyList<DeterministicFiniteAutomaton> Automata { get; }

    /// <summary>
    /// Gets all distinct events appearing across the plant and specification automata.
    /// </summary>
    public IReadOnlyList<AbstractEvent> Events { get; }

    /// <summary>
    /// Gets a value indicating whether the synthesized supervisor has empty closed-loop behavior.
    /// </summary>
    public bool IsEmpty { get; }

    /// <summary>
    /// Gets the number of reachable closed-loop states of the synthesized supervisor.
    /// </summary>
    public BigInteger ReachableStateCount { get; }

    /// <summary>
    /// Gets the statistics collected during synthesis.
    /// </summary>
    public SymbolicSynthesisStatistics Statistics { get; }

    /// <summary>
    /// Gets the underlying <see cref="BddManager"/> owning the BDDs of this supervisor (for advanced use).
    /// </summary>
    public BddManager Manager => _manager;

    /// <summary>
    /// Gets the shared BDD node count of the controlled-behavior predicate <c>N</c> and all
    /// controllable event guard predicates.
    /// </summary>
    public int SupervisorBddNodes => Statistics.SupervisorBddNodes;

    /// <summary>
    /// Gets the initial composite state tuple in <see cref="Automata"/> order, or <c>null</c> if
    /// <see cref="IsEmpty"/> is <c>true</c>.
    /// </summary>
    public AbstractState[] InitialState => _initialState == null ? null : (AbstractState[])_initialState.Clone();

    internal int[] BitCount => _bitCount;

    internal int[] FirstVar => _firstVar;

    internal int ControlledBehavior => _controlledBehavior;

    internal int[] ControllableGuards => _controllableGuards;

    internal SymbolicSharedContext SharedContext => _sharedContext;

    internal SymbolicSharedContext.AutomatonBlock[] SharedBlocks => _sharedBlocks;

    internal bool IsReleased => _released;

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
    /// Determines whether the specified composite state tuple is reachable in the closed-loop system.
    /// </summary>
    /// <param name="state">A state tuple with one state per automaton in <see cref="Automata"/> order.</param>
    /// <returns><c>true</c> if <paramref name="state"/> is reachable under supervision; otherwise <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> or one of its elements is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="state"/> has the wrong length or contains a state not belonging to the corresponding automaton.
    /// </exception>
    public bool IsReachable(IReadOnlyList<AbstractState> state)
    {
        var codes = new int[_automata.Length];
        var assignment = new bool[_manager.VariableCount];
        ValidateAndEncodeState(state, codes, assignment);
        return _manager.Evaluate(_reachable, assignment);
    }

    /// <summary>
    /// Determines whether the specified composite state tuple belongs to the final allowed-state predicate <c>N</c>.
    /// </summary>
    /// <param name="state">A state tuple with one state per automaton in <see cref="Automata"/> order.</param>
    /// <returns><c>true</c> if <paramref name="state"/> satisfies <c>N</c>; otherwise <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> or one of its elements is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="state"/> has the wrong length or contains a state not belonging to the corresponding automaton.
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
    /// Returns <c>false</c> if <paramref name="state"/> is not in <c>N</c>.
    /// </summary>
    /// <param name="state">A state tuple with one state per automaton in <see cref="Automata"/> order.</param>
    /// <param name="e">The event to query.</param>
    /// <returns><c>true</c> if <paramref name="e"/> is enabled at <paramref name="state"/>; otherwise <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="state"/>, one of its elements, or <paramref name="e"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="state"/> has the wrong length or contains a state not belonging to the corresponding automaton.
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
    /// Returns all events enabled in the closed-loop system at <paramref name="state"/>.
    /// Returns an empty list if <paramref name="state"/> is not in <c>N</c>.
    /// </summary>
    /// <param name="state">A state tuple with one state per automaton in <see cref="Automata"/> order.</param>
    /// <returns>The list of enabled events at <paramref name="state"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> or one of its elements is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="state"/> has the wrong length or contains a state not belonging to the corresponding automaton.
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
    /// Computes the deterministic closed-loop successor of <paramref name="state"/> under event <paramref name="e"/>.
    /// </summary>
    /// <param name="state">A state tuple with one state per automaton in <see cref="Automata"/> order.</param>
    /// <param name="e">The triggering event.</param>
    /// <param name="next">
    /// When this method returns <c>true</c>, the successor composite state tuple in <see cref="Automata"/> order;
    /// otherwise <c>null</c>.
    /// </param>
    /// <returns><c>true</c> if <paramref name="e"/> is enabled at <paramref name="state"/>; otherwise <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="state"/>, one of its elements, or <paramref name="e"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="state"/> has the wrong length or contains a state not belonging to the corresponding automaton.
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
    /// <see cref="DeterministicFiniteAutomaton"/> via breadth-first search.
    /// </summary>
    /// <param name="maxStates">Maximum number of reachable states permitted for explicit enumeration.</param>
    /// <returns>An explicit <see cref="DeterministicFiniteAutomaton"/> representing the reachable controlled system.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxStates"/> is not positive.</exception>
    /// <exception cref="InvalidOperationException">
    /// The supervisor is empty, or <see cref="ReachableStateCount"/> exceeds <paramref name="maxStates"/>.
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
        var initTuple = (AbstractState[])_initialState.Clone();
        var initState = CreateCompositeState(initTuple);

        var visited = new Dictionary<int[], State>(IntArrayEqualityComparer.Instance)
        {
            [initCodes] = initState
        };

        var queue = new Queue<(AbstractState[] Tuple, State CompositeState)>();
        queue.Enqueue((initTuple, initState));

        var transitions = new List<Transition>();

        while (queue.Count > 0)
        {
            var (currentTuple, currentState) = queue.Dequeue();

            for (var evIdx = 0; evIdx < _events.Length; evIdx++)
            {
                var ev = _events[evIdx];
                if (!TryStep(currentTuple, ev, out var nextTuple)) continue;

                var nextCodes = new int[numAut];
                for (var a = 0; a < numAut; a++)
                    nextCodes[a] = _stateToCode[a][nextTuple[a]];

                if (!visited.TryGetValue(nextCodes, out var nextState))
                {
                    if (visited.Count >= maxStates)
                        throw new InvalidOperationException(
                            $"Reachable state enumeration exceeded maxStates ({maxStates}).");

                    nextState = CreateCompositeState(nextTuple);
                    visited[nextCodes] = nextState;
                    queue.Enqueue((nextTuple, nextState));
                }

                transitions.Add(new Transition(currentState, ev, nextState));
            }
        }

        // Keep the whole alphabet (also events disabled everywhere): it matters in parallel compositions.
        return new DeterministicFiniteAutomaton(transitions, initState, BuildSupervisorName(), _events);
    }

    /// <summary>
    /// Determines symbolically whether the collection of <see cref="SymbolicSupervisor"/> instances is
    /// conflicting, i.e. whether the synchronous composition of their closed-loop behaviors is blocking
    /// (some reachable state cannot reach a state that is marked in every supervisor).
    /// </summary>
    /// <remarks>
    /// Semantics are identical to
    /// <see cref="DeterministicFiniteAutomaton.IsConflicting(IEnumerable{DeterministicFiniteAutomaton})"/>
    /// applied to the explicit conversions of <paramref name="supervisors"/>, without materializing any
    /// explicit automaton. If any supervisor in <paramref name="supervisors"/> is empty
    /// (<see cref="IsEmpty"/> is <c>true</c>), this method returns <c>true</c>.
    /// </remarks>
    /// <param name="supervisors">The symbolic supervisors to check for conflict.</param>
    /// <returns>
    /// <c>true</c> if the composed closed-loop system is blocking (or any supervisor is empty);
    /// otherwise, <c>false</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="supervisors"/> is <c>null</c> or contains a <c>null</c> element.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="supervisors"/> contains no elements.
    /// </exception>
    public static bool IsConflicting(IReadOnlyList<SymbolicSupervisor> supervisors) =>
        IsConflicting(supervisors, out _);

    /// <summary>
    /// Determines symbolically whether the collection of <see cref="SymbolicSupervisor"/> instances is
    /// conflicting, i.e. whether the synchronous composition of their closed-loop behaviors is blocking
    /// (some reachable state cannot reach a state that is marked in every supervisor), and reports the
    /// number of reachable states in the composed closed-loop system.
    /// </summary>
    /// <remarks>
    /// Semantics are identical to
    /// <see cref="DeterministicFiniteAutomaton.IsConflicting(IEnumerable{DeterministicFiniteAutomaton})"/>
    /// applied to the explicit conversions of <paramref name="supervisors"/>, without materializing any
    /// explicit automaton. If any supervisor in <paramref name="supervisors"/> is empty
    /// (<see cref="IsEmpty"/> is <c>true</c>), this method returns <c>true</c> and sets
    /// <paramref name="reachableStates"/> to <see cref="BigInteger.Zero"/>.
    /// </remarks>
    /// <param name="supervisors">The symbolic supervisors to check for conflict.</param>
    /// <param name="reachableStates">
    /// Receives the exact number of reachable states of the composed closed-loop system (or <c>0</c> if
    /// any supervisor is empty or the initial state is disallowed).
    /// </param>
    /// <returns>
    /// <c>true</c> if the composed closed-loop system is blocking (or any supervisor is empty);
    /// otherwise, <c>false</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="supervisors"/> is <c>null</c> or contains a <c>null</c> element.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="supervisors"/> contains no elements.
    /// </exception>
    public static bool IsConflicting(IReadOnlyList<SymbolicSupervisor> supervisors, out BigInteger reachableStates) =>
        SymbolicSynthesisEngine.IsConflicting(supervisors, options: null, out reachableStates);

    internal static bool IsConflicting(
        IReadOnlyList<SymbolicSupervisor> supervisors,
        SymbolicSynthesisOptions options,
        out BigInteger reachableStates) =>
        SymbolicSynthesisEngine.IsConflicting(supervisors, options, out reachableStates);

    /// <summary>
    /// Returns a human-readable summary of this symbolic supervisor.
    /// </summary>
    /// <returns>A string describing the supervisor name, emptiness or reachable state count, and BDD size.</returns>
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

            var bits = _bitCount[a];
            var baseVar = _firstVar[a];
            for (var k = 0; k < bits; k++)
                assignment[baseVar + 2 * k] = ((code >> (bits - 1 - k)) & 1) != 0;
        }
    }

    private bool IsEventEnabledInAllowedState(int evIdx, int[] codes, bool[] assignment)
    {
        if (_events[evIdx].IsControllable)
            return _manager.Evaluate(_controllableGuards[evIdx], assignment);

        // Uncontrollable event: enabled in an allowed state iff every involved automaton enables it.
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

    private static State CreateCompositeState(AbstractState[] tuple)
    {
        var allMarked = true;
        var sb = new StringBuilder();
        for (var i = 0; i < tuple.Length; i++)
        {
            if (i > 0) sb.Append('|');
            sb.Append(tuple[i]);
            if (!tuple[i].IsMarked) allMarked = false;
        }

        return new State(sb.ToString(), allMarked ? Marking.Marked : Marking.Unmarked);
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
