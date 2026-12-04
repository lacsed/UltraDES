using System;
using System.Collections.Generic;
using System.Numerics;
using UltraDES.Symbolic;

namespace UltraDES.Cif;

/// <summary>
/// Represents a data-based symbolically synthesized supervisor for a <see cref="CifModel"/>, backed by ROBDDs.
/// </summary>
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

    /// <summary>
    /// Gets the elaborated <see cref="CifModel"/> for which this supervisor was synthesized.
    /// </summary>
    public CifModel Model { get; }

    /// <summary>
    /// Gets a value indicating whether the synthesized supervisor has no allowed initial state.
    /// </summary>
    public bool IsEmpty { get; }

    /// <summary>
    /// Gets the number of valid variable valuations satisfying the final controlled-behavior predicate <c>N</c>
    /// (the upper bound reported without forward reachability, as in CIF's "Controlled system: at most X states").
    /// </summary>
    public BigInteger ControlledBehaviorStates { get; }

    /// <summary>
    /// Gets the exact number of states reachable from the allowed initial states (<c>X0 AND N</c>) in the
    /// controlled system, or <c>0</c> if <see cref="IsEmpty"/> is <c>true</c>.
    /// <para>
    /// If the supervisor was synthesized with <see cref="SymbolicSynthesisOptions.ComputeReachableStates"/> set to
    /// <c>false</c>, the first access computes the reachable set (this can be expensive); later accesses reuse it.
    /// </para>
    /// </summary>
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
    /// Gets the synthesis statistics collected during BDD construction, fixpoint computation, and reachability.
    /// </summary>
    public SymbolicSynthesisStatistics Statistics { get; }

    /// <summary>
    /// Determines whether the given variable valuation satisfies the final controlled-behavior predicate <c>N</c>.
    /// </summary>
    /// <param name="valuation">
    /// Variable values indexed by <see cref="CifVariable.Index"/> (for location variables, the 0-based location index).
    /// </param>
    /// <returns><c>true</c> if <paramref name="valuation"/> is allowed by <c>N</c>; otherwise, <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="valuation"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="valuation"/> has the wrong length or contains a value outside a variable's domain.
    /// </exception>
    public bool IsAllowed(IReadOnlyList<int> valuation)
    {
        var assignment = new bool[_bdd.VariableCount];
        ValidateAndEncodeValuation(valuation, assignment, isNext: false);
        return _bdd.Evaluate(_controlledBehavior, assignment);
    }

    /// <summary>
    /// Determines whether the given variable valuation is reachable from an allowed initial state in the
    /// controlled system.
    /// </summary>
    /// <param name="valuation">
    /// Variable values indexed by <see cref="CifVariable.Index"/> (for location variables, the 0-based location index).
    /// </param>
    /// <returns><c>true</c> if <paramref name="valuation"/> is reachable under supervision; otherwise, <c>false</c>.</returns>
    /// <remarks>With <see cref="SymbolicSynthesisOptions.ComputeReachableStates"/> <c>false</c>, the first call computes the reachable set.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="valuation"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="valuation"/> has the wrong length or contains a value outside a variable's domain.
    /// </exception>
    public bool IsReachable(IReadOnlyList<int> valuation)
    {
        var assignment = new bool[_bdd.VariableCount];
        ValidateAndEncodeValuation(valuation, assignment, isNext: false);
        return _bdd.Evaluate(ReachableSet, assignment);
    }

    /// <summary>
    /// Determines whether event <paramref name="e"/> is enabled in the controlled system at <paramref name="valuation"/>.
    /// Returns <c>false</c> if <paramref name="valuation"/> is not allowed by <c>N</c> or if <paramref name="e"/> does
    /// not belong to <see cref="Model"/>.
    /// </summary>
    /// <param name="valuation">
    /// Variable values indexed by <see cref="CifVariable.Index"/> (for location variables, the 0-based location index).
    /// </param>
    /// <param name="e">The event to query.</param>
    /// <returns><c>true</c> if <paramref name="e"/> is enabled at <paramref name="valuation"/>; otherwise, <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="valuation"/> or <paramref name="e"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="valuation"/> has the wrong length or contains a value outside a variable's domain.
    /// </exception>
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
    /// Returns all events enabled in the controlled system at <paramref name="valuation"/>.
    /// Returns an empty list if <paramref name="valuation"/> is not allowed by <c>N</c>.
    /// </summary>
    /// <param name="valuation">
    /// Variable values indexed by <see cref="CifVariable.Index"/> (for location variables, the 0-based location index).
    /// </param>
    /// <returns>The list of enabled events at <paramref name="valuation"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="valuation"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="valuation"/> has the wrong length or contains a value outside a variable's domain.
    /// </exception>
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
    /// Computes all successor valuations inside <c>N</c> reachable from <paramref name="valuation"/> by a single
    /// controlled transition labeled with <paramref name="e"/>.
    /// </summary>
    /// <param name="valuation">
    /// Variable values indexed by <see cref="CifVariable.Index"/> (for location variables, the 0-based location index).
    /// </param>
    /// <param name="e">The event to execute.</param>
    /// <returns>
    /// A list of distinct successor valuations inside <c>N</c>, or an empty list if <paramref name="valuation"/> is not
    /// allowed or <paramref name="e"/> is not enabled.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="valuation"/> or <paramref name="e"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="valuation"/> has the wrong length or contains a value outside a variable's domain.
    /// </exception>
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
    /// Materializes the reachable controlled system as an explicit <see cref="DeterministicFiniteAutomaton"/>
    /// via breadth-first search.
    /// </summary>
    /// <param name="maxStates">Maximum number of reachable states permitted for explicit enumeration.</param>
    /// <returns>An explicit <see cref="DeterministicFiniteAutomaton"/> representing the reachable controlled system.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxStates"/> is not positive.</exception>
    /// <exception cref="InvalidOperationException">
    /// The supervisor is empty, there are multiple allowed initial states, the controlled transition relation is
    /// nondeterministic, or the number of reachable states exceeds <paramref name="maxStates"/>.
    /// </exception>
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
