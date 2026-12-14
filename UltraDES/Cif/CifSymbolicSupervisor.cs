using System;
using System.Collections.Generic;
using System.Numerics;
using UltraDES.Symbolic;

namespace UltraDES.Cif;

/// <summary>
/// Represents a data-based symbolically synthesized supervisor for an elaborated <see cref="CifModel"/>,
/// backed by reduced ordered binary decision diagrams (ROBDDs).
/// </summary>
/// <remarks>
/// <para>
/// Created by <see cref="CifSynthesis.Synthesize(CifModel, SymbolicSynthesisOptions)"/>, this object retains the
/// final controlled-behavior predicate <c>N</c>, per-event controllable guards <c>G_e = N AND pre_e(N)</c>,
/// partitioned transition relations <c>T(e)</c>, initial/marked predicates, and (eagerly or lazily) the
/// forward-reachable controlled state set.
/// </para>
/// <para>
/// All valuation-based query methods accept an integer list of length
/// <see cref="Model"/>.<see cref="CifModel.Variables"/>.<see cref="IReadOnlyCollection{T}.Count"/> indexed by
/// <see cref="CifVariable.Index"/>, where location and enumeration variables use their 0-based codes and boolean
/// variables use <c>0</c> (<c>false</c>) or <c>1</c> (<c>true</c>).
/// </para>
/// <para>
/// <b>Thread safety.</b> Not thread-safe for concurrent query calls because the underlying <see cref="BddManager"/>
/// is not thread-safe (in particular, on-demand reachability computation mutates the manager's node table and caches,
/// even though lazy initialization itself is guarded by an internal lock).
/// </para>
/// <para>
/// Reference: S. B. Thuijsman, D. Hendriks and M. A. Reniers, "Reducing the computational effort of symbolic supervisor synthesis",
/// Discrete Event Dynamic Systems 34, 689-732, 2024. doi:10.1007/s10626-024-00403-4
/// </para>
/// </remarks>
public sealed class CifSymbolicSupervisor
{
    private readonly BddManager _bdd;
    private readonly int[] _bitCount;
    private readonly int[] _firstVar;
    private readonly int[] _allCurrentVars;
    private readonly Dictionary<CifEvent, int> _eventToIndex;

    private readonly int[][] _allInvolved;
    private readonly HashSet<int>[] _isMonitored;
    private readonly Dictionary<int, List<CifEdge>>[] _edgesByAutAndEvent;
    private readonly List<CifInvariant>[] _plantEventInvariants;
    private readonly List<CifInvariant>[] _reqEventInvariants;
    private readonly List<CifInvariant> _plantStateInvariants;

    private readonly int _controlledBehavior;
    private int _reachable;
    private BigInteger _reachableStates;
    private Func<(int Reachable, BigInteger Count)> _lazyReachable;
    private readonly object _reachLock = new object();
    private readonly int[] _controllableGuards;
    private readonly int[] _transitions;
    private readonly int _initialPredicate;
    private readonly int _markedPredicate;

    internal CifSymbolicSupervisor(
        CifModel model,
        BddManager bdd,
        int[] bitCount,
        int[] firstVar,
        int[] allCurrentVars,
        int[][] plantInvolved,
        int[][] reqInvolved,
        HashSet<int>[] isMonitored,
        Dictionary<int, List<CifEdge>>[] edgesByAutAndEvent,
        List<CifInvariant>[] plantEventInvariants,
        List<CifInvariant>[] reqEventInvariants,
        List<CifInvariant> plantStateInvariants,
        int controlledBehavior,
        int reachable,
        int[] controllableGuards,
        int[] transitions,
        int initialPredicate,
        int markedPredicate,
        bool isEmpty,
        BigInteger controlledBehaviorStates,
        BigInteger reachableStates,
        SymbolicSynthesisStatistics statistics,
        Func<(int Reachable, BigInteger Count)> lazyReachable = null)
    {
        Model = model;
        _bdd = bdd;
        _bitCount = bitCount;
        _firstVar = firstVar;
        _allCurrentVars = allCurrentVars;
        _isMonitored = isMonitored;
        _edgesByAutAndEvent = edgesByAutAndEvent;
        _plantEventInvariants = plantEventInvariants;
        _reqEventInvariants = reqEventInvariants;
        _plantStateInvariants = plantStateInvariants;

        _controlledBehavior = controlledBehavior;
        _reachable = reachable;
        _controllableGuards = controllableGuards;
        _transitions = transitions;
        _initialPredicate = initialPredicate;
        _markedPredicate = markedPredicate;

        IsEmpty = isEmpty;
        ControlledBehaviorStates = controlledBehaviorStates;
        _reachableStates = reachableStates;
        _lazyReachable = lazyReachable;
        Statistics = statistics;

        var eventCount = model.Events.Count;
        _eventToIndex = new Dictionary<CifEvent, int>(eventCount);
        _allInvolved = new int[eventCount][];
        for (var e = 0; e < eventCount; e++)
        {
            _eventToIndex[model.Events[e]] = e;
            var p = plantInvolved[e];
            var r = reqInvolved[e];
            var all = new int[p.Length + r.Length];
            Array.Copy(p, 0, all, 0, p.Length);
            Array.Copy(r, 0, all, p.Length, r.Length);
            _allInvolved[e] = all;
        }
    }

    // Internal views used by UltraDES.Efa.EfaSymbolicSupervisor for guard extraction.
    internal BddManager Bdd => _bdd;
    internal int[] BitCount => _bitCount;
    internal int[] FirstVar => _firstVar;
    internal int ControlledBehaviorNode => _controlledBehavior;
    internal int ReachableNode => ReachableSet;
    internal int ControllableGuardNode(int eventIndex) => _controllableGuards[eventIndex];
    internal int TransitionNode(int eventIndex) => _transitions[eventIndex];

    /// <summary>
    /// Gets the elaborated <see cref="CifModel"/> for which this supervisor was synthesized.
    /// </summary>
    public CifModel Model { get; }

    /// <summary>
    /// Gets a value indicating whether the synthesized supervisor has no allowed initial state
    /// (that is, <c>X0 AND N</c> is unsatisfiable).
    /// </summary>
    public bool IsEmpty { get; }

    /// <summary>
    /// Gets the exact number of valid variable valuations satisfying the final controlled-behavior predicate <c>N</c>,
    /// without restricting to forward-reachable states (matching ESCET's "Controlled system: at most X states" bound).
    /// </summary>
    public BigInteger ControlledBehaviorStates { get; }

    /// <summary>
    /// Gets the exact number of states reachable from the allowed initial states (<c>X0 AND N</c>) in the
    /// controlled system, or <see cref="BigInteger.Zero"/> if <see cref="IsEmpty"/> is <c>true</c>.
    /// </summary>
    /// <remarks>
    /// If the supervisor was synthesized with <see cref="SymbolicSynthesisOptions.ComputeReachableStates"/> set to
    /// <c>false</c>, the first access runs symbolic forward reachability on demand and caches both the reachable-state
    /// BDD and its state count; subsequent accesses return the cached count in <c>O(1)</c> time. This deferred step
    /// can be expensive when the forward-reachable BDD is much larger than <c>N</c>, and does not update
    /// <see cref="Statistics"/>.
    /// </remarks>
    public BigInteger ReachableStates
    {
        get
        {
            EnsureReachable();
            return _reachableStates;
        }
    }

    private int ReachableSet
    {
        get
        {
            EnsureReachable();
            return _reachable;
        }
    }

    private void EnsureReachable()
    {
        if (_lazyReachable == null) return;
        lock (_reachLock)
        {
            if (_lazyReachable == null) return;
            var (reachable, count) = _lazyReachable();
            _reachable = reachable;
            _reachableStates = count;
            _lazyReachable = null;
        }
    }

    /// <summary>
    /// Gets the synthesis statistics collected during BDD encoding, fixpoint computation, and (when
    /// <see cref="SymbolicSynthesisOptions.ComputeReachableStates"/> is <c>true</c>) forward reachability.
    /// </summary>
    /// <remarks>
    /// When synthesized with <see cref="SymbolicSynthesisOptions.ComputeReachableStates"/> set to <c>false</c>,
    /// <see cref="SymbolicSynthesisStatistics.ReachableStates"/> is <c>0</c> and node/operation counters cover
    /// synthesis only, excluding any later on-demand reachability computation.
    /// </remarks>
    public SymbolicSynthesisStatistics Statistics { get; }

    /// <summary>
    /// Determines whether the given variable valuation satisfies the final controlled-behavior predicate <c>N</c>.
    /// </summary>
    /// <param name="valuation">
    /// Variable values indexed by <see cref="CifVariable.Index"/> (0-based index for location and enumeration
    /// variables; <c>0</c> or <c>1</c> for boolean variables). Must not be <c>null</c>.
    /// </param>
    /// <returns><c>true</c> if <paramref name="valuation"/> is allowed by <c>N</c>; otherwise, <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="valuation"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="valuation"/>.<see cref="IReadOnlyCollection{T}.Count"/> does not equal
    /// <see cref="Model"/>.<see cref="CifModel.Variables"/>.<see cref="IReadOnlyCollection{T}.Count"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Any value in <paramref name="valuation"/> lies outside the inclusive <c>[Lower, Upper]</c> domain of its
    /// corresponding <see cref="CifVariable"/>.
    /// </exception>
    /// <remarks>
    /// Encodes <paramref name="valuation"/> into a Boolean assignment vector and evaluates a single root-to-terminal
    /// path in the BDD for <c>N</c> in <c>O(B)</c> time and <c>O(B)</c> temporary space, where
    /// <c>B = Statistics.BddVariables</c>.
    /// </remarks>
    public bool IsAllowed(IReadOnlyList<int> valuation)
    {
        var assignment = new bool[_bdd.VariableCount];
        ValidateAndEncodeValuation(valuation, assignment, isNext: false);
        return _bdd.Evaluate(_controlledBehavior, assignment);
    }

    /// <summary>
    /// Determines whether the given variable valuation is reachable from an allowed initial state (<c>X0 AND N</c>)
    /// in the controlled system.
    /// </summary>
    /// <param name="valuation">
    /// Variable values indexed by <see cref="CifVariable.Index"/> (0-based index for location and enumeration
    /// variables; <c>0</c> or <c>1</c> for boolean variables). Must not be <c>null</c>.
    /// </param>
    /// <returns><c>true</c> if <paramref name="valuation"/> is reachable under supervision; otherwise, <c>false</c>.</returns>
    /// <remarks>
    /// Once the reachable-state BDD is available, evaluates membership in <c>O(B)</c> time and space, where
    /// <c>B = Statistics.BddVariables</c>. When synthesized with
    /// <see cref="SymbolicSynthesisOptions.ComputeReachableStates"/> set to <c>false</c>, the first call computes and
    /// caches the reachable-state BDD on demand.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="valuation"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="valuation"/>.<see cref="IReadOnlyCollection{T}.Count"/> does not equal
    /// <see cref="Model"/>.<see cref="CifModel.Variables"/>.<see cref="IReadOnlyCollection{T}.Count"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Any value in <paramref name="valuation"/> lies outside its variable's inclusive <c>[Lower, Upper]</c> domain.
    /// </exception>
    public bool IsReachable(IReadOnlyList<int> valuation)
    {
        var assignment = new bool[_bdd.VariableCount];
        ValidateAndEncodeValuation(valuation, assignment, isNext: false);
        return _bdd.Evaluate(ReachableSet, assignment);
    }

    /// <summary>
    /// Determines whether event <paramref name="e"/> is enabled in the controlled system at <paramref name="valuation"/>.
    /// </summary>
    /// <param name="valuation">
    /// Variable values indexed by <see cref="CifVariable.Index"/> (0-based index for location and enumeration
    /// variables; <c>0</c> or <c>1</c> for boolean variables). Must not be <c>null</c>.
    /// </param>
    /// <param name="e">The CIF event to query. Must not be <c>null</c>.</param>
    /// <returns>
    /// <c>true</c> if <paramref name="valuation"/> satisfies <c>N</c>, <paramref name="e"/> belongs to
    /// <see cref="Model"/>, and at least one valid controlled transition labeled with <paramref name="e"/> is enabled
    /// at <paramref name="valuation"/>; otherwise, <c>false</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="valuation"/> or <paramref name="e"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="valuation"/>.<see cref="IReadOnlyCollection{T}.Count"/> does not equal
    /// <see cref="Model"/>.<see cref="CifModel.Variables"/>.<see cref="IReadOnlyCollection{T}.Count"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Any value in <paramref name="valuation"/> lies outside its variable's inclusive <c>[Lower, Upper]</c> domain.
    /// </exception>
    /// <exception cref="CifEvaluationException">
    /// For an uncontrollable event, evaluating a state-event invariant, edge guard, or plant state invariant fails at runtime.
    /// </exception>
    /// <remarks>
    /// For controllable events, checks <c>N</c> and the precomputed guard BDD <c>G_e</c> in <c>O(B)</c> time, where
    /// <c>B = Statistics.BddVariables</c>. For uncontrollable events, searches for at least one valid successor
    /// valuation inside <c>N</c> satisfying <c>T(e)</c> and stops at the first match.
    /// </remarks>
    public bool IsEnabled(IReadOnlyList<int> valuation, CifEvent e)
    {
        if (e == null) throw new ArgumentNullException(nameof(e));
        var assignment = new bool[_bdd.VariableCount];
        ValidateAndEncodeValuation(valuation, assignment, isNext: false);

        if (!_bdd.Evaluate(_controlledBehavior, assignment)) return false;
        if (!_eventToIndex.TryGetValue(e, out var evIdx)) return false;

        return IsEventEnabledInAllowedState(evIdx, valuation, assignment);
    }

    /// <summary>
    /// Returns all events enabled in the controlled system at <paramref name="valuation"/>, ordered as in
    /// <see cref="CifModel.Events"/>.
    /// </summary>
    /// <param name="valuation">
    /// Variable values indexed by <see cref="CifVariable.Index"/> (0-based index for location and enumeration
    /// variables; <c>0</c> or <c>1</c> for boolean variables). Must not be <c>null</c>.
    /// </param>
    /// <returns>
    /// A newly allocated read-only list of enabled <see cref="CifEvent"/> instances in model declaration order, or an
    /// empty list if <paramref name="valuation"/> is not allowed by <c>N</c> or no event is enabled.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="valuation"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="valuation"/>.<see cref="IReadOnlyCollection{T}.Count"/> does not equal
    /// <see cref="Model"/>.<see cref="CifModel.Variables"/>.<see cref="IReadOnlyCollection{T}.Count"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Any value in <paramref name="valuation"/> lies outside its variable's inclusive <c>[Lower, Upper]</c> domain.
    /// </exception>
    /// <exception cref="CifEvaluationException">
    /// Evaluating a state-event invariant, edge guard, or plant state invariant for an uncontrollable event fails at runtime.
    /// </exception>
    /// <remarks>
    /// Encodes <paramref name="valuation"/> once, verifies membership in <c>N</c>, and evaluates every event in
    /// <see cref="CifModel.Events"/> using the same check as <see cref="IsEnabled(IReadOnlyList{int}, CifEvent)"/>.
    /// </remarks>
    public IReadOnlyList<CifEvent> EnabledEvents(IReadOnlyList<int> valuation)
    {
        var assignment = new bool[_bdd.VariableCount];
        ValidateAndEncodeValuation(valuation, assignment, isNext: false);

        if (!_bdd.Evaluate(_controlledBehavior, assignment))
            return Array.Empty<CifEvent>();

        var enabled = new List<CifEvent>();
        for (var evIdx = 0; evIdx < Model.Events.Count; evIdx++)
        {
            if (IsEventEnabledInAllowedState(evIdx, valuation, assignment))
                enabled.Add(Model.Events[evIdx]);
        }

        return enabled;
    }

    /// <summary>
    /// Computes all distinct successor valuations inside <c>N</c> reachable from <paramref name="valuation"/> by a
    /// single controlled transition labeled with <paramref name="e"/>.
    /// </summary>
    /// <param name="valuation">
    /// Current variable values indexed by <see cref="CifVariable.Index"/> (0-based index for location and enumeration
    /// variables; <c>0</c> or <c>1</c> for boolean variables). Must not be <c>null</c>.
    /// </param>
    /// <param name="e">The CIF event to execute. Must not be <c>null</c>.</param>
    /// <returns>
    /// A newly allocated list of distinct successor valuations (each a fresh integer list indexed by
    /// <see cref="CifVariable.Index"/>), or an empty list if <paramref name="valuation"/> is not allowed by <c>N</c>,
    /// <paramref name="e"/> does not belong to <see cref="Model"/>, or <paramref name="e"/> is not enabled.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="valuation"/> or <paramref name="e"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="valuation"/>.<see cref="IReadOnlyCollection{T}.Count"/> does not equal
    /// <see cref="Model"/>.<see cref="CifModel.Variables"/>.<see cref="IReadOnlyCollection{T}.Count"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Any value in <paramref name="valuation"/> lies outside its variable's inclusive <c>[Lower, Upper]</c> domain.
    /// </exception>
    /// <exception cref="CifEvaluationException">
    /// Evaluating a state-event invariant, edge guard, or plant state invariant fails at runtime (out-of-range or
    /// failing update right-hand sides are instead treated as range violations that disable the event).
    /// </exception>
    /// <remarks>
    /// Checks <c>N</c>, the controllable guard <c>G_e</c> (when <paramref name="e"/> is controllable), plant and
    /// requirement state-event invariants, and all participating automata's enabled edges (applying monitor self-loops
    /// when no edge is enabled for a monitored event). Forms the Cartesian product of local nondeterministic edge
    /// choices, filters candidate successors by plant state invariants, <c>N</c>, and <c>T(e)</c>, and deduplicates
    /// the results. Time and space are <c>O(K * (|V| + B))</c> where <c>K</c> is the number of combined local edge
    /// choices (<c>K = 1</c> for deterministic transitions), <c>|V|</c> is the number of variables, and
    /// <c>B = Statistics.BddVariables</c>.
    /// </remarks>
    public IReadOnlyList<IReadOnlyList<int>> Successors(IReadOnlyList<int> valuation, CifEvent e)
    {
        if (e == null) throw new ArgumentNullException(nameof(e));
        var assignment = new bool[_bdd.VariableCount];
        ValidateAndEncodeValuation(valuation, assignment, isNext: false);

        if (!_bdd.Evaluate(_controlledBehavior, assignment))
            return Array.Empty<IReadOnlyList<int>>();
        if (!_eventToIndex.TryGetValue(e, out var evIdx))
            return Array.Empty<IReadOnlyList<int>>();

        return ComputeSuccessorsInAllowedState(evIdx, valuation, assignment);
    }

    /// <summary>
    /// Materializes the reachable controlled system as an explicit <see cref="DeterministicFiniteAutomaton"/> named
    /// <c>"CifSup"</c> via breadth-first search from the unique allowed initial state.
    /// </summary>
    /// <param name="maxStates">
    /// Maximum number of reachable states permitted for explicit enumeration. Must be strictly positive; defaults to
    /// <c>1_000_000</c>.
    /// </param>
    /// <returns>
    /// A newly constructed <see cref="DeterministicFiniteAutomaton"/> representing the reachable controlled system,
    /// using the cached <see cref="AbstractEvent"/> instances from <see cref="CifExplicit.ToEvent(CifEvent)"/> and
    /// formatted valuation states marked according to the model's marking predicates.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxStates"/> is less than or equal to zero.</exception>
    /// <exception cref="InvalidOperationException">
    /// <see cref="IsEmpty"/> is <c>true</c>, <see cref="ReachableStates"/> exceeds <paramref name="maxStates"/>,
    /// there are multiple allowed initial states, the controlled transition relation is nondeterministic at a reachable
    /// state, or explicit enumeration exceeds <paramref name="maxStates"/>.
    /// </exception>
    /// <exception cref="CifEvaluationException">
    /// Evaluating an invariant, edge guard, or marking predicate fails at runtime during exploration.
    /// </exception>
    /// <remarks>
    /// <para>
    /// First queries <see cref="ReachableStates"/> (which triggers on-demand symbolic forward reachability when
    /// synthesized with <see cref="SymbolicSynthesisOptions.ComputeReachableStates"/> set to <c>false</c>) to verify
    /// the <paramref name="maxStates"/> bound, then extracts the unique initial valuation from <c>X0 AND N</c> and
    /// performs explicit breadth-first search over all events in <see cref="CifModel.Events"/>.
    /// </para>
    /// <para>
    /// Excluding any deferred symbolic reachability step, explicit BFS runs in <c>O(|Q| * |Sigma| * (|V| + B))</c>
    /// time (for deterministic transitions) and <c>O(|Q| * |V| + |delta|)</c> space, where <c>|Q| &lt;= maxStates</c>
    /// is the number of reachable states, <c>|Sigma|</c> is the number of events, <c>|V|</c> is the number of
    /// variables, <c>B = Statistics.BddVariables</c>, and <c>|delta|</c> is the number of transitions.
    /// </para>
    /// </remarks>
    public DeterministicFiniteAutomaton ToDeterministicFiniteAutomaton(int maxStates = 1_000_000)
    {
        if (maxStates <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxStates), maxStates, "maxStates must be positive.");
        if (IsEmpty)
            throw new InvalidOperationException("Cannot convert an empty symbolic supervisor to a DeterministicFiniteAutomaton.");
        if (ReachableStates > maxStates)
            throw new InvalidOperationException(
                $"The symbolic supervisor has {ReachableStates} reachable states, which exceeds maxStates ({maxStates}).");

        var initAllowed = _bdd.AddRef(_bdd.And(_initialPredicate, _controlledBehavior));
        int[] initVal;
        try
        {
            var initCount = _bdd.SatCount(initAllowed, _allCurrentVars);
            if (initCount == 0)
                throw new InvalidOperationException("Cannot convert an empty symbolic supervisor to a DeterministicFiniteAutomaton.");
            if (initCount > 1)
                throw new InvalidOperationException(
                    $"The controlled system has {initCount} allowed initial states and cannot be represented as a DeterministicFiniteAutomaton.");

            if (!_bdd.TryGetAnySatisfying(initAllowed, out var satBits))
                throw new InvalidOperationException("Failed to extract the initial valuation.");

            initVal = DecodeValuationFromSatBits(satBits);
        }
        finally
        {
            _bdd.DelRef(initAllowed);
        }

        var eventCount = Model.Events.Count;
        var allEvents = new AbstractEvent[eventCount];
        for (var e = 0; e < eventCount; e++)
            allEvents[e] = CifExplicit.ToEvent(Model.Events[e]);

        var initState = CifExplicit.CreateState(Model, initVal);
        var visited = new Dictionary<int[], State>(CifExplicit.IntArrayEqualityComparer.Instance)
        {
            [initVal] = initState
        };

        var queue = new Queue<(int[] Val, State State)>();
        queue.Enqueue((initVal, initState));

        var transitions = new List<Transition>();
        var assignment = new bool[_bdd.VariableCount];

        while (queue.Count > 0)
        {
            var (curVal, curState) = queue.Dequeue();
            EncodeValuationUnchecked(curVal, assignment, isNext: false);

            for (var evIdx = 0; evIdx < eventCount; evIdx++)
            {
                var succs = ComputeSuccessorsInAllowedState(evIdx, curVal, assignment);
                if (succs.Count == 0) continue;
                if (succs.Count > 1)
                    throw new InvalidOperationException(
                        $"Controlled system is nondeterministic: event '{Model.Events[evIdx].Name}' has {succs.Count} successors from state '{curState}'.");

                var nextVal = (int[])succs[0];
                if (!visited.TryGetValue(nextVal, out var nextState))
                {
                    if (visited.Count >= maxStates)
                        throw new InvalidOperationException(
                            $"Reachable state enumeration exceeded maxStates ({maxStates}).");

                    nextState = CifExplicit.CreateState(Model, nextVal);
                    visited[nextVal] = nextState;
                    queue.Enqueue((nextVal, nextState));
                }

                transitions.Add(new Transition(curState, allEvents[evIdx], nextState));
            }
        }

        return new DeterministicFiniteAutomaton(transitions, initState, "CifSup", allEvents);
    }

    private bool IsEventEnabledInAllowedState(int evIdx, IReadOnlyList<int> valuation, bool[] curAssignment)
    {
        if (_transitions[evIdx] == BddManager.False) return false;
        if (Model.Events[evIdx].IsControllable)
            return _bdd.Evaluate(_controllableGuards[evIdx], curAssignment);

        return ComputeSuccessorsInAllowedState(evIdx, valuation, curAssignment, stopAtFirst: true).Count > 0;
    }

    private IReadOnlyList<IReadOnlyList<int>> ComputeSuccessorsInAllowedState(
        int evIdx,
        IReadOnlyList<int> valuation,
        bool[] curAssignment,
        bool stopAtFirst = false)
    {
        var te = _transitions[evIdx];
        if (te == BddManager.False)
            return Array.Empty<IReadOnlyList<int>>();

        if (Model.Events[evIdx].IsControllable && !_bdd.Evaluate(_controllableGuards[evIdx], curAssignment))
            return Array.Empty<IReadOnlyList<int>>();

        var involved = _allInvolved[evIdx];
        if (involved.Length == 0)
            return Array.Empty<IReadOnlyList<int>>();

        // Check state-event invariants (plant and requirement) at current valuation.
        var pInvs = _plantEventInvariants[evIdx];
        for (var i = 0; i < pInvs.Count; i++)
            if (pInvs[i].Predicate.Evaluate(valuation) == 0)
                return Array.Empty<IReadOnlyList<int>>();

        var rInvs = _reqEventInvariants[evIdx];
        for (var i = 0; i < rInvs.Count; i++)
            if (rInvs[i].Predicate.Evaluate(valuation) == 0)
                return Array.Empty<IReadOnlyList<int>>();

        // Collect local next-value choices per involved automaton.
        var varCount = Model.Variables.Count;
        var baseVal = new int[varCount];
        for (var i = 0; i < varCount; i++) baseVal[i] = valuation[i];

        var candidates = new List<int[]> { baseVal };

        for (var idx = 0; idx < involved.Length; idx++)
        {
            var a = involved[idx];
            var aut = Model.Automata[a];
            var curLoc = valuation[aut.LocationVariable.Index];

            List<CifEdge> enabledEdges = null;
            if (_edgesByAutAndEvent[a].TryGetValue(evIdx, out var candidateEdges))
            {
                for (var j = 0; j < candidateEdges.Count; j++)
                {
                    var edge = candidateEdges[j];
                    if (edge.Source != curLoc) continue;
                    if (edge.Guard.Evaluate(valuation) != 0)
                    {
                        enabledEdges ??= new List<CifEdge>(1);
                        enabledEdges.Add(edge);
                    }
                }
            }

            if (enabledEdges == null || enabledEdges.Count == 0)
            {
                if (_isMonitored[a].Contains(evIdx))
                    continue; // Self-loop: automaton variables stay unchanged.

                return Array.Empty<IReadOnlyList<int>>();
            }

            // Evaluate every enabled edge; any out-of-range update on any enabled edge triggers a range violation.
            var localChoices = new List<(int TargetLoc, List<(int VarIdx, int NewVal)> Updates)>(enabledEdges.Count);
            for (var j = 0; j < enabledEdges.Count; j++)
            {
                var edge = enabledEdges[j];
                List<(int, int)> updValues = null;
                if (edge.Updates.Count > 0)
                {
                    updValues = new List<(int, int)>(edge.Updates.Count);
                    for (var u = 0; u < edge.Updates.Count; u++)
                    {
                        var upd = edge.Updates[u];
                        if (!CifExplicit.TryEvalUpdateInRange(upd, valuation, out var newV))
                            return Array.Empty<IReadOnlyList<int>>();
                        updValues.Add((upd.Variable.Index, newV));
                    }
                }
                localChoices.Add((edge.Target, updValues));
            }

            if (localChoices.Count == 1)
            {
                var (tgt, upds) = localChoices[0];
                for (var c = 0; c < candidates.Count; c++)
                {
                    var arr = candidates[c];
                    arr[aut.LocationVariable.Index] = tgt;
                    if (upds != null)
                        for (var u = 0; u < upds.Count; u++)
                            arr[upds[u].VarIdx] = upds[u].NewVal;
                }
            }
            else
            {
                var expanded = new List<int[]>(candidates.Count * localChoices.Count);
                for (var c = 0; c < candidates.Count; c++)
                {
                    var src = candidates[c];
                    for (var ch = 0; ch < localChoices.Count; ch++)
                    {
                        var copy = (int[])src.Clone();
                        var (tgt, upds) = localChoices[ch];
                        copy[aut.LocationVariable.Index] = tgt;
                        if (upds != null)
                            for (var u = 0; u < upds.Count; u++)
                                copy[upds[u].VarIdx] = upds[u].NewVal;
                        expanded.Add(copy);
                    }
                }
                candidates = expanded;
            }
        }

        // Verify each candidate against plant state invariants, T(e), and N, and deduplicate.
        var results = new List<IReadOnlyList<int>>(candidates.Count);
        HashSet<int[]> seen = candidates.Count > 1
            ? new HashSet<int[]>(CifExplicit.IntArrayEqualityComparer.Instance)
            : null;
        var nextOnlyAssignment = new bool[_bdd.VariableCount];

        for (var c = 0; c < candidates.Count; c++)
        {
            var nextVal = candidates[c];

            var plantInvOk = true;
            for (var i = 0; i < _plantStateInvariants.Count; i++)
            {
                if (_plantStateInvariants[i].Predicate.Evaluate(nextVal) == 0)
                {
                    plantInvOk = false;
                    break;
                }
            }
            if (!plantInvOk) continue;

            // Check nextVal in N.
            EncodeValuationUnchecked(nextVal, nextOnlyAssignment, isNext: false);
            if (!_bdd.Evaluate(_controlledBehavior, nextOnlyAssignment)) continue;

            // Check (curVal, nextVal) in T(e).
            EncodeValuationUnchecked(nextVal, curAssignment, isNext: true);
            if (!_bdd.Evaluate(te, curAssignment)) continue;

            if (seen != null && !seen.Add(nextVal)) continue;

            results.Add(nextVal);
            if (stopAtFirst) break;
        }

        return results;
    }

    private int[] DecodeValuationFromSatBits(bool?[] satBits)
    {
        var varCount = Model.Variables.Count;
        var val = new int[varCount];
        for (var v = 0; v < varCount; v++)
        {
            var cifVar = Model.Variables[v];
            var bits = _bitCount[v];
            if (bits == 0)
            {
                val[v] = cifVar.Lower;
                continue;
            }

            var code = 0;
            var baseVar = _firstVar[v];
            for (var k = 0; k < bits; k++)
            {
                code <<= 1;
                if (satBits[baseVar + 2 * k] == true)
                    code |= 1;
            }
            val[v] = cifVar.Lower + code;
        }
        return val;
    }

    private void ValidateAndEncodeValuation(IReadOnlyList<int> valuation, bool[] assignment, bool isNext)
    {
        if (valuation == null) throw new ArgumentNullException(nameof(valuation));
        var varCount = Model.Variables.Count;
        if (valuation.Count != varCount)
            throw new ArgumentException(
                $"Expected a valuation of length {varCount}, but got {valuation.Count}.",
                nameof(valuation));

        var offset = isNext ? 1 : 0;
        for (var v = 0; v < varCount; v++)
        {
            var cifVar = Model.Variables[v];
            var value = valuation[v];
            if (value < cifVar.Lower || value > cifVar.Upper)
                throw new ArgumentOutOfRangeException(
                    nameof(valuation),
                    value,
                    $"Value {value} for variable '{cifVar.Name}' at index {v} is outside its domain [{cifVar.Lower}..{cifVar.Upper}].");

            var bits = _bitCount[v];
            if (bits == 0) continue;

            var code = value - cifVar.Lower;
            var baseVar = _firstVar[v];
            for (var k = 0; k < bits; k++)
                assignment[baseVar + 2 * k + offset] = ((code >> (bits - 1 - k)) & 1) != 0;
        }
    }

    private void EncodeValuationUnchecked(int[] valuation, bool[] assignment, bool isNext)
    {
        var offset = isNext ? 1 : 0;
        var varCount = Model.Variables.Count;
        for (var v = 0; v < varCount; v++)
        {
            var bits = _bitCount[v];
            if (bits == 0) continue;

            var code = valuation[v] - Model.Variables[v].Lower;
            var baseVar = _firstVar[v];
            for (var k = 0; k < bits; k++)
                assignment[baseVar + 2 * k + offset] = ((code >> (bits - 1 - k)) & 1) != 0;
        }
    }
}
