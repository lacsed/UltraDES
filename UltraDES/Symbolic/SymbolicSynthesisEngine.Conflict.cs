using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace UltraDES.Symbolic;

internal sealed partial class SymbolicSynthesisEngine
{
    private SymbolicSynthesisEngine(
        DeterministicFiniteAutomaton[] unionAutomata,
        SymbolicSynthesisOptions options)
    {
        ValidateReachabilityAlgorithm(options.ReachabilityAlgorithm);

        _plants = Array.Empty<DeterministicFiniteAutomaton>();
        _specifications = Array.Empty<DeterministicFiniteAutomaton>();
        _automata = unionAutomata;
        _options = options;

        var automatonCount = unionAutomata.Length;

        ExtractAutomata(
            _automata,
            out _automatonStates,
            out _stateToCode,
            out _bitCount,
            out _anyEmptyAutomaton,
            out _events,
            out _eventToIndex,
            out var automatonAlphabets,
            out _transitionsByAutomaton);

        var eventCount = _events.Length;
        var eventLists = new List<int>[eventCount];
        for (var e = 0; e < eventCount; e++)
            eventLists[e] = new List<int>();

        for (var a = 0; a < automatonCount; a++)
        {
            var alpha = automatonAlphabets[a];
            for (var i = 0; i < alpha.Count; i++)
                eventLists[alpha[i]].Add(a);
        }

        _eventAutomata = new int[eventCount][];
        for (var e = 0; e < eventCount; e++)
            _eventAutomata[e] = eventLists[e].ToArray();

        _plantInvolved = Array.Empty<int[]>();
        _specInvolved = Array.Empty<int[]>();
        _resolvedExclusions = new List<(int AutomatonIndex, int StateCode)[]>();
        _uncontrollableEdgeOrder = Array.Empty<int>();
        _saturationUncontrollableEdgeOrder = Array.Empty<int>();
        _controllableGuards = Array.Empty<int>();

        InitializeBddAndCubes(
            automatonCount,
            _bitCount,
            _events,
            _eventAutomata,
            options,
            exactPeakTracking: false,
            out _bddOrder,
            out _variableOrderUsed,
            out _weightedEventSpan,
            out _edgeOrder,
            out _saturationEdgeOrder,
            out _firstVar,
            out _allCurrentVars,
            out _bdd,
            out _curCube,
            out _nextCube,
            out _swapRenamingId,
            out _transitions);
    }

    private SymbolicSynthesisEngine(
        SymbolicSharedContext sharedContext,
        SymbolicSharedContext.AutomatonBlock[] unionBlocks,
        SymbolicSynthesisOptions options)
    {
        ValidateReachabilityAlgorithm(options.ReachabilityAlgorithm);

        _plants = Array.Empty<DeterministicFiniteAutomaton>();
        _specifications = Array.Empty<DeterministicFiniteAutomaton>();
        _options = options;
        _sharedContext = sharedContext;
        _sharedBlocks = unionBlocks;
        _bdd = sharedContext.Manager;

        var automatonCount = unionBlocks.Length;
        _automata = new DeterministicFiniteAutomaton[automatonCount];
        for (var a = 0; a < automatonCount; a++)
            _automata[a] = unionBlocks[a].Automaton;

        ExtractFromSharedBlocks(
            unionBlocks,
            out _automatonStates,
            out _stateToCode,
            out _bitCount,
            out _firstVar,
            out _anyEmptyAutomaton,
            out _events,
            out _eventToIndex,
            out var automatonAlphabets,
            out _transitionsByAutomaton);

        var eventCount = _events.Length;
        var eventLists = new List<int>[eventCount];
        for (var e = 0; e < eventCount; e++)
            eventLists[e] = new List<int>();

        for (var a = 0; a < automatonCount; a++)
        {
            var alpha = automatonAlphabets[a];
            for (var i = 0; i < alpha.Count; i++)
                eventLists[alpha[i]].Add(a);
        }

        _eventAutomata = new int[eventCount][];
        for (var e = 0; e < eventCount; e++)
            _eventAutomata[e] = eventLists[e].ToArray();

        _plantInvolved = Array.Empty<int[]>();
        _specInvolved = Array.Empty<int[]>();
        _resolvedExclusions = new List<(int AutomatonIndex, int StateCode)[]>();
        _uncontrollableEdgeOrder = Array.Empty<int>();
        _saturationUncontrollableEdgeOrder = Array.Empty<int>();
        _controllableGuards = Array.Empty<int>();

        InitializeSharedCubes(
            sharedContext,
            unionBlocks,
            _bitCount,
            _firstVar,
            _events,
            _eventAutomata,
            options,
            out _bddOrder,
            out _variableOrderUsed,
            out _weightedEventSpan,
            out _edgeOrder,
            out _saturationEdgeOrder,
            out _allCurrentVars,
            out _curCube,
            out _nextCube,
            out _swapRenamingId,
            out _transitions);
    }

    internal static bool IsConflicting(
        IReadOnlyList<SymbolicSupervisor> supervisors,
        SymbolicSynthesisOptions options,
        out BigInteger reachableStates)
    {
        if (supervisors == null)
            throw new ArgumentNullException(nameof(supervisors));
        if (supervisors.Count == 0)
            throw new InvalidOperationException("Sequence contains no elements.");

        var count = supervisors.Count;
        for (var i = 0; i < count; i++)
        {
            if (supervisors[i] == null)
                throw new ArgumentNullException(nameof(supervisors), "Supervisor collection cannot contain null elements.");
        }

        options ??= new SymbolicSynthesisOptions();
        ValidateReachabilityAlgorithm(options.ReachabilityAlgorithm);

        for (var i = 0; i < count; i++)
        {
            if (supervisors[i].IsEmpty)
            {
                reachableStates = BigInteger.Zero;
                return true;
            }
        }

        // Fast zero-copy path when all supervisors share the same SymbolicSharedContext and BddManager.
        var sharedContext = supervisors[0].SharedContext;
        if (sharedContext != null)
        {
            var allShared = ReferenceEquals(supervisors[0].Manager, sharedContext.Manager);
            for (var i = 1; i < count && allShared; i++)
            {
                if (!ReferenceEquals(supervisors[i].SharedContext, sharedContext) ||
                    !ReferenceEquals(supervisors[i].Manager, sharedContext.Manager))
                {
                    allShared = false;
                }
            }

            if (allShared)
            {
                var unionBlocks = new List<SymbolicSharedContext.AutomatonBlock>();
                var seenBlocks = new HashSet<int>();
                for (var i = 0; i < count; i++)
                {
                    var supBlocks = supervisors[i].SharedBlocks;
                    for (var j = 0; j < supBlocks.Length; j++)
                    {
                        var block = supBlocks[j];
                        if (seenBlocks.Add(block.GlobalIndex))
                            unionBlocks.Add(block);
                    }
                }

                var sharedEngine = new SymbolicSynthesisEngine(sharedContext, unionBlocks.ToArray(), options);
                return sharedEngine.RunConflictCheck(supervisors, autToUnionIndex: null, out reachableStates);
            }
        }

        // Union (by reference) of the automata across all supervisors.
        var unionList = new List<DeterministicFiniteAutomaton>();
        var autToUnionIndex = new Dictionary<DeterministicFiniteAutomaton, int>(AutomatonReferenceEqualityComparer.Instance);
        for (var i = 0; i < count; i++)
        {
            var supAutomata = supervisors[i].Automata;
            for (var j = 0; j < supAutomata.Count; j++)
            {
                var aut = supAutomata[j];
                if (!autToUnionIndex.ContainsKey(aut))
                {
                    autToUnionIndex[aut] = unionList.Count;
                    unionList.Add(aut);
                }
            }
        }

        var engine = new SymbolicSynthesisEngine(unionList.ToArray(), options);
        return engine.RunConflictCheck(supervisors, autToUnionIndex, out reachableStates);
    }

    private bool RunConflictCheck(
        IReadOnlyList<SymbolicSupervisor> supervisors,
        Dictionary<DeterministicFiniteAutomaton, int> autToUnionIndex,
        out BigInteger reachableStates)
    {
        var eventCount = _events.Length;

        var allN = BddManager.False;
        var valid = BddManager.False;
        var x0 = BddManager.False;
        var xm = BddManager.False;
        var globalInit = BddManager.False;
        var globalMarked = BddManager.False;
        var reachable = BddManager.False;
        var markedReachable = BddManager.False;
        var coreachable = BddManager.False;
        var globalGuards = new int[eventCount];

        try
        {
            if (_anyEmptyAutomaton)
            {
                reachableStates = BigInteger.Zero;
                return true;
            }

            allN = _bdd.AddRef(BddManager.True);
            for (var e = 0; e < eventCount; e++)
                globalGuards[e] = _bdd.AddRef(BddManager.True);

            if (autToUnionIndex == null)
            {
                // Shared-manager path: conjoin every supervisor's N and controllable event guards directly.
                for (var i = 0; i < supervisors.Count; i++)
                {
                    var sup = supervisors[i];
                    ReplaceRef(ref allN, _bdd.And(allN, sup.ControlledBehavior));

                    var supEvents = sup.Events;
                    var supGuards = sup.ControllableGuards;
                    for (var localEv = 0; localEv < supEvents.Count; localEv++)
                    {
                        var ev = supEvents[localEv];
                        if (!ev.IsControllable) continue;
                        var globalEv = _eventToIndex[ev];
                        ReplaceRef(ref globalGuards[globalEv], _bdd.And(globalGuards[globalEv], supGuards[localEv]));
                    }
                }
            }
            else
            {
                // Separate-managers path: copy every supervisor's allowed-state predicate N and controllable
                // event guards into the union manager via memoized structural translation.
                for (var i = 0; i < supervisors.Count; i++)
                {
                    var sup = supervisors[i];
                    var srcMgr = sup.Manager;
                    var varMap = new int[srcMgr.VariableCount];
                    Array.Fill(varMap, -1);

                    var supAutomata = sup.Automata;
                    var supBitCount = sup.BitCount;
                    var supFirstVar = sup.FirstVar;
                    for (var a = 0; a < supAutomata.Count; a++)
                    {
                        var u = autToUnionIndex[supAutomata[a]];
                        var bits = supBitCount[a];
                        var srcBase = supFirstVar[a];
                        var dstBase = _firstVar[u];
                        for (var k = 0; k < bits; k++)
                        {
                            varMap[srcBase + 2 * k] = dstBase + 2 * k;
                            varMap[srcBase + 2 * k + 1] = dstBase + 2 * k + 1;
                        }
                    }

                    var memo = new Dictionary<int, int>();
                    try
                    {
                        var translatedN = TranslateBdd(srcMgr, sup.ControlledBehavior, varMap, memo);
                        ReplaceRef(ref allN, _bdd.And(allN, translatedN));

                        var supEvents = sup.Events;
                        var supGuards = sup.ControllableGuards;
                        for (var localEv = 0; localEv < supEvents.Count; localEv++)
                        {
                            var ev = supEvents[localEv];
                            if (!ev.IsControllable) continue;
                            var globalEv = _eventToIndex[ev];
                            var translatedGuard = TranslateBdd(srcMgr, supGuards[localEv], varMap, memo);
                            ReplaceRef(ref globalGuards[globalEv], _bdd.And(globalGuards[globalEv], translatedGuard));
                        }
                    }
                    finally
                    {
                        foreach (var node in memo.Values)
                            _bdd.DelRef(node);
                    }
                }
            }

            // Global initial = all initial codes AND all copied N.
            valid = BuildValidPredicate();
            x0 = BuildInitialPredicate();
            globalInit = _bdd.AddRef(_bdd.And(x0, allN));
            _bdd.DelRef(x0);
            x0 = BddManager.False;

            if (globalInit == BddManager.False)
            {
                reachableStates = BigInteger.Zero;
                return true;
            }

            // Global marked = all automata marked AND all copied N.
            xm = BuildMarkedPredicate(valid);
            _bdd.DelRef(valid);
            valid = BddManager.False;

            globalMarked = _bdd.AddRef(_bdd.And(xm, allN));
            _bdd.DelRef(xm);
            xm = BddManager.False;
            _bdd.DelRef(allN);
            allN = BddManager.False;

            // Global transition for event e: conjunction over automata having e, AND all copied guards if controllable.
            for (var e = 0; e < eventCount; e++)
            {
                var guard = globalGuards[e];
                globalGuards[e] = BddManager.False;

                if (_events[e].IsControllable && guard == BddManager.False)
                {
                    _transitions[e] = BddManager.False;
                    continue;
                }

                var rel = BuildComponentGroupTransition(_eventAutomata[e], e);
                if (_events[e].IsControllable && guard != BddManager.True)
                    ReplaceRef(ref rel, _bdd.And(rel, guard));

                _bdd.DelRef(guard);
                _transitions[e] = rel;
            }

            // Reachable set R by forward image (edge order from options).
            reachable = ComputeForwardReachable(globalInit, BddManager.True, applyControllableGuards: false);
            _bdd.DelRef(globalInit);
            globalInit = BddManager.False;

            reachableStates = _bdd.SatCount(reachable, _allCurrentVars);

            // Conflicting iff R AND NOT BRS(R, edges, R AND marked) is not False.
            markedReachable = _bdd.AddRef(_bdd.And(reachable, globalMarked));
            _bdd.DelRef(globalMarked);
            globalMarked = BddManager.False;

            coreachable = BackwardReachability(reachable, _edgeOrder, _saturationEdgeOrder, markedReachable);
            _bdd.DelRef(markedReachable);
            markedReachable = BddManager.False;

            var blocking = _bdd.Diff(reachable, coreachable);
            return blocking != BddManager.False;
        }
        finally
        {
            _bdd.DelRef(coreachable);
            _bdd.DelRef(markedReachable);
            _bdd.DelRef(reachable);
            _bdd.DelRef(globalMarked);
            _bdd.DelRef(globalInit);
            _bdd.DelRef(xm);
            _bdd.DelRef(x0);
            _bdd.DelRef(valid);
            _bdd.DelRef(allN);
            for (var e = 0; e < eventCount; e++)
            {
                _bdd.DelRef(globalGuards[e]);
                _bdd.DelRef(_transitions[e]);
                _bdd.DelRef(_curCube[e]);
                _bdd.DelRef(_nextCube[e]);
            }
        }
    }

    private int TranslateBdd(BddManager srcMgr, int node, int[] varMap, Dictionary<int, int> memo)
    {
        if (node == BddManager.False) return BddManager.False;
        if (node == BddManager.True) return BddManager.True;
        if (memo.TryGetValue(node, out var cached)) return cached;

        var lo = TranslateBdd(srcMgr, srcMgr.Low(node), varMap, memo);
        var hi = TranslateBdd(srcMgr, srcMgr.High(node), varMap, memo);

        int res;
        if (lo == hi)
        {
            res = _bdd.AddRef(lo);
        }
        else
        {
            var targetVar = varMap[srcMgr.VariableOf(node)];
            if (lo == BddManager.False && hi == BddManager.True)
            {
                res = _bdd.AddRef(_bdd.Var(targetVar));
            }
            else if (lo == BddManager.True && hi == BddManager.False)
            {
                res = _bdd.AddRef(_bdd.NotVar(targetVar));
            }
            else
            {
                var vNode = _bdd.AddRef(_bdd.Var(targetVar));
                res = _bdd.AddRef(_bdd.Ite(vNode, hi, lo));
                _bdd.DelRef(vNode);
            }
        }

        memo[node] = res;
        return res;
    }

    private sealed class AutomatonReferenceEqualityComparer : IEqualityComparer<DeterministicFiniteAutomaton>
    {
        public static readonly AutomatonReferenceEqualityComparer Instance = new AutomatonReferenceEqualityComparer();

        public bool Equals(DeterministicFiniteAutomaton x, DeterministicFiniteAutomaton y) => ReferenceEquals(x, y);

        public int GetHashCode(DeterministicFiniteAutomaton obj) => RuntimeHelpers.GetHashCode(obj);
    }
}
