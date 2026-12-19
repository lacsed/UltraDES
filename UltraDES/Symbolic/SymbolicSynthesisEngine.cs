using System;
using System.Collections.Generic;
using System.Numerics;

namespace UltraDES.Symbolic;

/// <summary>
/// Internal BDD-based monolithic supervisor synthesis engine implementing Algorithm 1 (Section 2.2),
/// DCSH variable ordering (Section 4.2), edge ordering (Section 5), and efficient state-exclusion
/// application (Algorithm 6, Section 6.2) of Thuijsman, Hendriks and Reniers (2024), DEDS 34:689-732.
/// </summary>
internal sealed partial class SymbolicSynthesisEngine
{
    private readonly DeterministicFiniteAutomaton[] _plants;
    private readonly DeterministicFiniteAutomaton[] _specifications;
    private readonly DeterministicFiniteAutomaton[] _automata;
    private readonly SymbolicSynthesisOptions _options;

    private readonly AbstractState[][] _automatonStates;
    private readonly Dictionary<AbstractState, int>[] _stateToCode;
    private readonly int[] _bitCount;
    private readonly bool _anyEmptyAutomaton;

    private readonly AbstractEvent[] _events;
    private readonly Dictionary<AbstractEvent, int> _eventToIndex;
    private readonly Dictionary<int, Dictionary<int, int>>[] _transitionsByAutomaton;
    private readonly int[][] _plantInvolved;
    private readonly int[][] _specInvolved;
    private readonly int[][] _eventAutomata;

    private readonly List<(int AutomatonIndex, int StateCode)[]> _resolvedExclusions;

    private readonly int[] _bddOrder;
    private readonly SymbolicVariableOrder _variableOrderUsed;
    private readonly double _weightedEventSpan;
    private readonly int[] _edgeOrder;
    private readonly int[] _uncontrollableEdgeOrder;
    private readonly int[] _saturationEdgeOrder;
    private readonly int[] _saturationUncontrollableEdgeOrder;

    private readonly int[] _firstVar;
    private readonly int[] _allCurrentVars;
    private readonly BddManager _bdd;
    private readonly SymbolicSharedContext _sharedContext;
    private readonly SymbolicSharedContext.AutomatonBlock[] _sharedBlocks;
    private readonly long _startOperationCount;
    private readonly int _startGarbageCollections;

    private readonly int[] _swapRenamingId;
    private readonly int[] _transitions;
    private readonly int[] _controllableGuards;
    private (int Relation, int SwapId)[][] _partitions;

    private long _imageOperations;

    private SymbolicSynthesisEngine(
        DeterministicFiniteAutomaton[] plants,
        DeterministicFiniteAutomaton[] specifications,
        SymbolicSynthesisOptions options,
        SymbolicSharedContext sharedContext)
    {
        if (options.StateExclusionApplication != StateExclusionApplication.Efficient &&
            options.StateExclusionApplication != StateExclusionApplication.Naive)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.StateExclusionApplication,
                "Unsupported state exclusion application mode.");
        }

        ValidateReachabilityAlgorithm(options.ReachabilityAlgorithm);

        _plants = plants;
        _specifications = specifications;
        _options = options;
        _sharedContext = sharedContext;

        var plantCount = plants.Length;
        var specCount = specifications.Length;
        var automatonCount = plantCount + specCount;

        _automata = new DeterministicFiniteAutomaton[automatonCount];
        for (var i = 0; i < plantCount; i++) _automata[i] = plants[i];
        for (var i = 0; i < specCount; i++) _automata[plantCount + i] = specifications[i];

        List<int>[] automatonAlphabets;
        if (sharedContext != null)
        {
            _bdd = sharedContext.Manager;
            _startOperationCount = _bdd.OperationCount;
            _startGarbageCollections = _bdd.GarbageCollections;

            _sharedBlocks = new SymbolicSharedContext.AutomatonBlock[automatonCount];
            for (var i = 0; i < plantCount; i++)
                _sharedBlocks[i] = sharedContext.GetBlock(plants[i], AutomatonRole.Plant);
            for (var i = 0; i < specCount; i++)
                _sharedBlocks[plantCount + i] = sharedContext.GetBlock(specifications[i], AutomatonRole.Specification);

            ExtractFromSharedBlocks(
                _sharedBlocks,
                out _automatonStates,
                out _stateToCode,
                out _bitCount,
                out _firstVar,
                out _anyEmptyAutomaton,
                out _events,
                out _eventToIndex,
                out automatonAlphabets,
                out _transitionsByAutomaton);
        }
        else
        {
            ExtractAutomata(
                _automata,
                out _automatonStates,
                out _stateToCode,
                out _bitCount,
                out _anyEmptyAutomaton,
                out _events,
                out _eventToIndex,
                out automatonAlphabets,
                out _transitionsByAutomaton);
        }

        // Validate and resolve state exclusions.
        _resolvedExclusions = new List<(int AutomatonIndex, int StateCode)[]>();
        if (options.StateExclusions != null)
        {
            for (var i = 0; i < options.StateExclusions.Count; i++)
            {
                var exclusion = options.StateExclusions[i];
                if (exclusion == null)
                    throw new ArgumentNullException(nameof(options), "StateExclusions cannot contain null elements.");

                var combo = exclusion.ForbiddenCombination;
                var resolved = new (int AutomatonIndex, int StateCode)[combo.Count];
                for (var j = 0; j < combo.Count; j++)
                {
                    var (aut, state) = combo[j];
                    var autIndex = FindAutomatonByReference(aut);
                    if (autIndex < 0)
                        throw new ArgumentException(
                            $"Automaton '{aut.Name}' in state exclusion is not among the synthesis plants or specifications.",
                            nameof(options));

                    if (!_stateToCode[autIndex].TryGetValue(state, out var stateCode))
                        throw new ArgumentException(
                            $"State '{state}' in state exclusion does not belong to automaton '{aut.Name}'.",
                            nameof(options));

                    resolved[j] = (autIndex, stateCode);
                }

                _resolvedExclusions.Add(resolved);
            }
        }

        var eventCount = _events.Length;

        // Build per-event plant/specification/all automaton participation lists.
        var plantLists = new List<int>[eventCount];
        var specLists = new List<int>[eventCount];
        for (var e = 0; e < eventCount; e++)
        {
            plantLists[e] = new List<int>();
            specLists[e] = new List<int>();
        }

        for (var a = 0; a < automatonCount; a++)
        {
            var alpha = automatonAlphabets[a];
            for (var i = 0; i < alpha.Count; i++)
            {
                var e = alpha[i];
                if (a < plantCount) plantLists[e].Add(a);
                else specLists[e].Add(a);
            }
        }

        _plantInvolved = new int[eventCount][];
        _specInvolved = new int[eventCount][];
        _eventAutomata = new int[eventCount][];
        for (var e = 0; e < eventCount; e++)
        {
            var pArr = plantLists[e].ToArray();
            var sArr = specLists[e].ToArray();
            var allArr = new int[pArr.Length + sArr.Length];
            Array.Copy(pArr, 0, allArr, 0, pArr.Length);
            Array.Copy(sArr, 0, allArr, pArr.Length, sArr.Length);
            _plantInvolved[e] = pArr;
            _specInvolved[e] = sArr;
            _eventAutomata[e] = allArr;
        }

        if (sharedContext != null)
        {
            InitializeSharedSwaps(
                sharedContext,
                _sharedBlocks,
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
                out _swapRenamingId,
                out _transitions);
        }
        else
        {
            InitializeBddAndSwaps(
                automatonCount,
                _bitCount,
                _events,
                _eventAutomata,
                options,
                options.ExactPeakTracking,
                out _bddOrder,
                out _variableOrderUsed,
                out _weightedEventSpan,
                out _edgeOrder,
                out _saturationEdgeOrder,
                out _firstVar,
                out _allCurrentVars,
                out _bdd,
                out _swapRenamingId,
                out _transitions);
        }

        var uncCount = 0;
        for (var i = 0; i < _edgeOrder.Length; i++)
            if (!_events[_edgeOrder[i]].IsControllable) uncCount++;
        _uncontrollableEdgeOrder = new int[uncCount];
        var uPos = 0;
        for (var i = 0; i < _edgeOrder.Length; i++)
        {
            var e = _edgeOrder[i];
            if (!_events[e].IsControllable) _uncontrollableEdgeOrder[uPos++] = e;
        }

        _saturationUncontrollableEdgeOrder = new int[uncCount];
        var suPos = 0;
        for (var i = 0; i < _saturationEdgeOrder.Length; i++)
        {
            var e = _saturationEdgeOrder[i];
            if (!_events[e].IsControllable) _saturationUncontrollableEdgeOrder[suPos++] = e;
        }

        _controllableGuards = new int[eventCount];
        for (var e = 0; e < eventCount; e++)
            _controllableGuards[e] = BddManager.False;
    }

    private static void ExtractAutomata(
        DeterministicFiniteAutomaton[] automata,
        out AbstractState[][] automatonStates,
        out Dictionary<AbstractState, int>[] stateToCode,
        out int[] bitCount,
        out bool anyEmptyAutomaton,
        out AbstractEvent[] events,
        out Dictionary<AbstractEvent, int> eventToIndex,
        out List<int>[] automatonAlphabets,
        out Dictionary<int, Dictionary<int, int>>[] transitionsByAutomaton)
    {
        var automatonCount = automata.Length;
        automatonStates = new AbstractState[automatonCount][];
        stateToCode = new Dictionary<AbstractState, int>[automatonCount];
        bitCount = new int[automatonCount];
        anyEmptyAutomaton = false;
        transitionsByAutomaton = new Dictionary<int, Dictionary<int, int>>[automatonCount];

        var eventList = new List<AbstractEvent>();
        eventToIndex = new Dictionary<AbstractEvent, int>();
        automatonAlphabets = new List<int>[automatonCount];

        // Extract states (deterministic: initial state code 0, then States order),
        // alphabets (in Model order), and transitions via the public DFA API.
        for (var a = 0; a < automatonCount; a++)
        {
            var aut = automata[a];
            var init = aut.InitialState;
            var map = new Dictionary<AbstractState, int>();
            var list = new List<AbstractState>();

            if (init != null)
            {
                map[init] = 0;
                list.Add(init);
                foreach (var s in aut.States)
                {
                    if (!map.ContainsKey(s))
                    {
                        map[s] = list.Count;
                        list.Add(s);
                    }
                }
            }
            else
            {
                anyEmptyAutomaton = true;
            }

            automatonStates[a] = list.ToArray();
            stateToCode[a] = map;
            bitCount[a] = ComputeBitCount(list.Count);

            var alphabetSet = new HashSet<int>();
            var alphabetList = new List<int>();
            foreach (var ev in aut.Events)
            {
                var evIdx = GetOrAddEvent(ev, eventList, eventToIndex);
                if (alphabetSet.Add(evIdx)) alphabetList.Add(evIdx);
            }

            var transMap = new Dictionary<int, Dictionary<int, int>>();
            foreach (var t in aut.Transitions)
            {
                var evIdx = GetOrAddEvent(t.Trigger, eventList, eventToIndex);
                if (alphabetSet.Add(evIdx)) alphabetList.Add(evIdx);

                if (map.TryGetValue(t.Origin, out var origCode) && map.TryGetValue(t.Destination, out var destCode))
                {
                    if (!transMap.TryGetValue(evIdx, out var evTrans))
                    {
                        evTrans = new Dictionary<int, int>();
                        transMap[evIdx] = evTrans;
                    }

                    evTrans[origCode] = destCode;
                }
            }

            automatonAlphabets[a] = alphabetList;
            transitionsByAutomaton[a] = transMap;
        }

        events = eventList.ToArray();
    }

    private static void ExtractFromSharedBlocks(
        SymbolicSharedContext.AutomatonBlock[] blocks,
        out AbstractState[][] automatonStates,
        out Dictionary<AbstractState, int>[] stateToCode,
        out int[] bitCount,
        out int[] firstVar,
        out bool anyEmptyAutomaton,
        out AbstractEvent[] events,
        out Dictionary<AbstractEvent, int> eventToIndex,
        out List<int>[] automatonAlphabets,
        out Dictionary<int, Dictionary<int, int>>[] transitionsByAutomaton)
    {
        var automatonCount = blocks.Length;
        automatonStates = new AbstractState[automatonCount][];
        stateToCode = new Dictionary<AbstractState, int>[automatonCount];
        bitCount = new int[automatonCount];
        firstVar = new int[automatonCount];
        anyEmptyAutomaton = false;
        transitionsByAutomaton = new Dictionary<int, Dictionary<int, int>>[automatonCount];

        var eventList = new List<AbstractEvent>();
        eventToIndex = new Dictionary<AbstractEvent, int>();
        automatonAlphabets = new List<int>[automatonCount];

        for (var a = 0; a < automatonCount; a++)
        {
            var block = blocks[a];
            automatonStates[a] = block.States;
            stateToCode[a] = block.StateToCode;
            bitCount[a] = block.BitCount;
            firstVar[a] = block.FirstVar;
            if (block.IsEmpty) anyEmptyAutomaton = true;

            var alphabet = block.Alphabet;
            var alphabetList = new List<int>(alphabet.Length);
            var transMap = new Dictionary<int, Dictionary<int, int>>(block.TransitionsByEvent.Count);

            for (var i = 0; i < alphabet.Length; i++)
            {
                var ev = alphabet[i];
                var evIdx = GetOrAddEvent(ev, eventList, eventToIndex);
                alphabetList.Add(evIdx);

                if (block.TransitionsByEvent.TryGetValue(ev, out var evTrans))
                    transMap[evIdx] = evTrans;
            }

            automatonAlphabets[a] = alphabetList;
            transitionsByAutomaton[a] = transMap;
        }

        events = eventList.ToArray();
    }

    private static void InitializeSharedSwaps(
        SymbolicSharedContext sharedContext,
        SymbolicSharedContext.AutomatonBlock[] blocks,
        int[] bitCount,
        int[] firstVar,
        AbstractEvent[] events,
        int[][] eventAutomata,
        SymbolicSynthesisOptions options,
        out int[] bddOrder,
        out SymbolicVariableOrder variableOrderUsed,
        out double weightedEventSpan,
        out int[] edgeOrder,
        out int[] saturationEdgeOrder,
        out int[] allCurrentVars,
        out int[] swapRenamingId,
        out int[] transitions)
    {
        var automatonCount = blocks.Length;
        var eventCount = events.Length;
        var bdd = sharedContext.Manager;

        bddOrder = new int[automatonCount];
        for (var a = 0; a < automatonCount; a++) bddOrder[a] = a;
        Array.Sort(bddOrder, (a, b) =>
        {
            var cmp = blocks[a].GlobalPosition.CompareTo(blocks[b].GlobalPosition);
            return cmp != 0 ? cmp : a.CompareTo(b);
        });

        variableOrderUsed = sharedContext.VariableOrderUsed;
        weightedEventSpan = SymbolicVariableOrdering.ComputeWeightedEventSpan(bddOrder, eventAutomata);

        edgeOrder = ComputeEdgeOrder(events, options.EdgeOrder, options.RandomSeed);
        saturationEdgeOrder = ComputeSaturationEdgeOrder(edgeOrder, eventAutomata, bitCount, firstVar, bdd.VariableCount);

        var currentVarsList = new List<int>();
        var seen = new HashSet<int>();
        foreach (var a in bddOrder)
        {
            // Repeated references share the entire block, not just its last bit.
            if (!seen.Add(blocks[a].GlobalIndex)) continue;
            for (var k = 0; k < bitCount[a]; k++) currentVarsList.Add(firstVar[a] + 2 * k);
        }

        allCurrentVars = currentVarsList.ToArray();
        swapRenamingId = BuildEventSwaps(bdd, eventAutomata, bitCount, firstVar, blocks);
        transitions = new int[eventCount];
    }

    private static void InitializeBddAndSwaps(
        int automatonCount,
        int[] bitCount,
        AbstractEvent[] events,
        int[][] eventAutomata,
        SymbolicSynthesisOptions options,
        bool exactPeakTracking,
        out int[] bddOrder,
        out SymbolicVariableOrder variableOrderUsed,
        out double weightedEventSpan,
        out int[] edgeOrder,
        out int[] saturationEdgeOrder,
        out int[] firstVar,
        out int[] allCurrentVars,
        out BddManager bdd,
        out int[] swapRenamingId,
        out int[] transitions)
    {
        var eventCount = events.Length;

        // Compute variable ordering (DSM / DCSH) and edge ordering.
        (bddOrder, variableOrderUsed, weightedEventSpan) =
            SymbolicVariableOrdering.ComputeOrder(automatonCount, eventAutomata, options.VariableOrder);

        edgeOrder = ComputeEdgeOrder(events, options.EdgeOrder, options.RandomSeed);

        // Allocate interleaved current/next BDD variables in the chosen automaton order (MSB first).
        firstVar = new int[automatonCount];
        var totalVars = 0;
        for (var pos = 0; pos < automatonCount; pos++)
        {
            var a = bddOrder[pos];
            firstVar[a] = totalVars;
            totalVars += 2 * bitCount[a];
        }

        saturationEdgeOrder = ComputeSaturationEdgeOrder(edgeOrder, eventAutomata, bitCount, firstVar, totalVars);

        allCurrentVars = new int[totalVars / 2];
        for (var i = 0; i < allCurrentVars.Length; i++) allCurrentVars[i] = 2 * i;

        bdd = new BddManager(totalVars, options.InitialNodeCapacity, options.CacheSize, options.MaxCacheSize)
        {
            ExactPeakTracking = exactPeakTracking
        };

        swapRenamingId = BuildEventSwaps(bdd, eventAutomata, bitCount, firstVar, null);
        transitions = new int[eventCount];
    }

    private static int[] BuildEventSwaps(BddManager bdd, int[][] eventAutomata, int[] bitCount,
        int[] firstVar, SymbolicSharedContext.AutomatonBlock[] blocks)
    {
        var ids = new int[eventAutomata.Length];
        var current = new List<int>();
        var seen = blocks == null ? null : new HashSet<int>();
        for (var e = 0; e < ids.Length; e++)
        {
            current.Clear();
            seen?.Clear();
            foreach (var a in eventAutomata[e])
            {
                if (seen != null && !seen.Add(blocks[a].GlobalIndex)) continue;
                for (var k = 0; k < bitCount[a]; k++) current.Add(firstVar[a] + 2 * k);
            }
            ids[e] = bdd.GetOrCreateSwapRenaming(current);
        }
        return ids;
    }

    public static SymbolicSupervisor Synthesize(
        DeterministicFiniteAutomaton[] plants,
        DeterministicFiniteAutomaton[] specifications,
        SymbolicSynthesisOptions options,
        SymbolicSharedContext sharedContext = null)
    {
        var engine = new SymbolicSynthesisEngine(plants, specifications, options, sharedContext);
        return engine.Run();
    }

    private SymbolicSupervisor Run()
    {
        var eventCount = _events.Length;

        var valid = BddManager.False;
        var x0 = BddManager.False;
        var xm = BddManager.False;
        var p = BddManager.False;
        var n = BddManager.False;
        var reachable = BddManager.False;
        var violations = BddManager.False;

        // 1. Encode valid-code predicate V, initial predicate X0, and marked predicate Xm.
        if (!_anyEmptyAutomaton)
        {
            valid = BuildValidPredicate();
            x0 = BuildInitialPredicate();
            xm = BuildMarkedPredicate(valid);
        }

        // 2. Encode event transition relations TP_e, TS_e, T_e = TP_e AND TS_e, and uncontrollable spec violations.
        for (var e = 0; e < eventCount; e++)
        {
            if (_anyEmptyAutomaton)
            {
                _transitions[e] = BddManager.False;
                continue;
            }

            if (TryPartitionEvent(e)) continue;

            var tp = BuildComponentGroupTransition(_plantInvolved[e], e);
            var ts = BuildComponentGroupTransition(_specInvolved[e], e);

            _transitions[e] = _bdd.AddRef(_bdd.And(tp, ts));

            if (!_events[e].IsControllable && _plantInvolved[e].Length > 0 && _specInvolved[e].Length > 0)
            {
                var plantEn = _bdd.AddRef(_bdd.RenameRelProd(tp, BddManager.True, _swapRenamingId[e]));
                var specEn = _bdd.AddRef(_bdd.RenameRelProd(ts, BddManager.True, _swapRenamingId[e]));
                var viol = _bdd.AddRef(_bdd.Diff(plantEn, specEn));
                _bdd.DelRef(plantEn);
                _bdd.DelRef(specEn);

                if (viol != BddManager.False)
                    ReplaceRef(ref violations, _bdd.Or(violations, viol));
                _bdd.DelRef(viol);
            }

            _bdd.DelRef(tp);
            _bdd.DelRef(ts);
        }

        // 3. Apply requirements (spec violations and state exclusions).
        p = _bdd.AddRef(_bdd.Diff(valid, violations));
        _bdd.DelRef(violations);
        violations = BddManager.False;

        if (_resolvedExclusions.Count > 0 && !_anyEmptyAutomaton)
        {
            if (_options.StateExclusionApplication == StateExclusionApplication.Naive)
            {
                for (var i = 0; i < _resolvedExclusions.Count; i++)
                {
                    var excl = BuildExclusionPredicate(_resolvedExclusions[i]);
                    ReplaceRef(ref p, _bdd.And(p, excl));
                    _bdd.DelRef(excl);
                }

                ReplaceRef(ref x0, _bdd.And(x0, p));
            }
            else if (_options.StateExclusionApplication == StateExclusionApplication.Efficient)
            {
                // Algorithm 6 of Thuijsman, Hendriks and Reniers (2024).
                for (var i = 0; i < _resolvedExclusions.Count; i++)
                {
                    var excl = BuildExclusionPredicate(_resolvedExclusions[i]);
                    for (var idx = 0; idx < _edgeOrder.Length; idx++)
                    {
                        var e = _edgeOrder[idx];
                        var te = _transitions[e];
                        if (te == BddManager.False) continue;

                        var ge = _bdd.AddRef(_bdd.RenameRelProd(te, BddManager.True, _swapRenamingId[e]));
                        var jPred = PreImage(e, te, excl);
                        var lhs = _bdd.AddRef(_bdd.And(ge, excl));
                        var holds = _bdd.Implies(lhs, jPred) == BddManager.True;
                        _bdd.DelRef(lhs);

                        if (!holds)
                        {
                            if (_events[e].IsControllable)
                            {
                                ReplaceRef(ref _transitions[e], _bdd.And(_transitions[e], jPred));
                            }
                            else
                            {
                                var gImpJ = _bdd.AddRef(_bdd.Implies(ge, jPred));
                                ReplaceRef(ref p, _bdd.And(p, gImpJ));
                                _bdd.DelRef(gImpJ);
                            }
                        }

                        _bdd.DelRef(ge);
                        _bdd.DelRef(jPred);
                    }

                    ReplaceRef(ref x0, _bdd.And(x0, excl));
                    _bdd.DelRef(excl);
                }

                ReplaceRef(ref x0, _bdd.And(x0, p));
            }
            else
            {
                throw new ArgumentOutOfRangeException(
                    nameof(_options.StateExclusionApplication),
                    _options.StateExclusionApplication,
                    "Unsupported state exclusion application mode.");
            }
        }
        else
        {
            ReplaceRef(ref x0, _bdd.And(x0, p));
        }

        // 4. Algorithm 1 fixpoint loop.
        n = _bdd.AddRef(p);
        _bdd.DelRef(p);
        p = BddManager.False;

        var fixpointIterations = 0;
        if (_options.NonBlocking)
        {
            while (true)
            {
                fixpointIterations++;
                var nOld = _bdd.AddRef(n);

                // Nonblocking backward reachability: N := BRS(N, edges, Xm AND N).
                var startNb = _bdd.AddRef(_bdd.And(xm, n));
                var nextN = BackwardReachability(n, _edgeOrder, _saturationEdgeOrder, startNb);
                _bdd.DelRef(startNb);
                ReplaceRef(ref n, nextN);
                _bdd.DelRef(nextN);

                // Bad states backward reachability: B := BRS(V, uncontrollable edges, V AND NOT N).
                var startBad = _bdd.AddRef(_bdd.Diff(valid, n));
                var bad = BackwardReachability(valid, _uncontrollableEdgeOrder, _saturationUncontrollableEdgeOrder, startBad);
                _bdd.DelRef(startBad);
                ReplaceRef(ref n, _bdd.Diff(n, bad));
                _bdd.DelRef(bad);

                var converged = n == nOld;
                _bdd.DelRef(nOld);
                if (converged) break;
            }
        }
        else
        {
            fixpointIterations = 1;
            var startBad = _bdd.AddRef(_bdd.Diff(valid, n));
            var bad = BackwardReachability(valid, _uncontrollableEdgeOrder, _saturationUncontrollableEdgeOrder, startBad);
            _bdd.DelRef(startBad);
            ReplaceRef(ref n, _bdd.Diff(n, bad));
            _bdd.DelRef(bad);
        }

        // 5. Supervisor guards for controllable events: G_e = N AND pre_e(N).
        for (var e = 0; e < eventCount; e++)
        {
            if (!_events[e].IsControllable) continue;
            var pre = PreImage(e, _transitions[e], n);
            _controllableGuards[e] = _bdd.AddRef(_bdd.And(n, pre));
            _bdd.DelRef(pre);
        }

        // 6. Emptiness and forward reachability from X0 AND N.
        var initAllowed = _bdd.AddRef(_bdd.And(x0, n));
        var isEmpty = initAllowed == BddManager.False;
        if (!isEmpty)
        {
            reachable = ComputeForwardReachable(initAllowed, n);
        }

        _bdd.DelRef(initAllowed);

        var reachableCount = _bdd.SatCount(reachable, _allCurrentVars);

        // 7. Release temporary partitions. The supervisor steps with guards and local transition tables.
        _bdd.DelRef(valid);
        if (_partitions != null)
        {
            foreach (var parts in _partitions)
            {
                if (parts == null) continue;
                foreach (var part in parts) _bdd.DelRef(part.Relation);
            }
        }

        _bdd.CollectGarbage();
        _bdd.CountUsedNodes();

        // 8. Compute statistics.
        var controlledBehaviorBddNodes = _bdd.NodeCount(n);

        var supervisorRoots = new List<int> { n };
        for (var e = 0; e < eventCount; e++)
            if (_events[e].IsControllable) supervisorRoots.Add(_controllableGuards[e]);
        var supervisorBddNodes = _bdd.NodeCount(supervisorRoots);

        var automatonOrderNames = new string[_bddOrder.Length];
        for (var i = 0; i < _bddOrder.Length; i++)
            automatonOrderNames[i] = _automata[_bddOrder[i]].Name ?? string.Empty;

        var edgeOrderNames = new string[_edgeOrder.Length];
        for (var i = 0; i < _edgeOrder.Length; i++)
            edgeOrderNames[i] = _events[_edgeOrder[i]].ToString();

        var stats = new SymbolicSynthesisStatistics(
            bddVariables: _bdd.VariableCount,
            variableOrderUsed: _variableOrderUsed,
            weightedEventSpan: _weightedEventSpan,
            automatonOrder: Array.AsReadOnly(automatonOrderNames),
            edgeOrder: Array.AsReadOnly(edgeOrderNames),
            fixpointIterations: fixpointIterations,
            bddOperationCount: _bdd.OperationCount - _startOperationCount,
            peakUsedBddNodes: _bdd.PeakUsedNodes,
            peakAllocatedBddNodes: _bdd.PeakAllocatedNodes,
            garbageCollections: _bdd.GarbageCollections - _startGarbageCollections,
            controlledBehaviorBddNodes: controlledBehaviorBddNodes,
            supervisorBddNodes: supervisorBddNodes,
            reachableStates: reachableCount,
            reachabilityAlgorithm: _options.ReachabilityAlgorithm,
            imageOperations: _imageOperations);

        AbstractState[] initialTuple = null;
        if (!isEmpty)
        {
            initialTuple = new AbstractState[_automata.Length];
            for (var a = 0; a < _automata.Length; a++)
                initialTuple[a] = _automatonStates[a][0];
        }

        return new SymbolicSupervisor(
            _plants,
            _specifications,
            _automata,
            _events,
            _eventToIndex,
            _automatonStates,
            _stateToCode,
            _bitCount,
            _firstVar,
            _eventAutomata,
            _transitionsByAutomaton,
            _bdd,
            n,
            reachable,
            _controllableGuards,
            _transitions,
            x0,
            xm,
            isEmpty,
            reachableCount,
            initialTuple,
            stats,
            _sharedContext,
            _sharedBlocks);
    }

    private int BackwardReachability(int restr, int[] edgeIndices, int[] saturationEdgeIndices, int start)
    {
        if (start == BddManager.False || start == restr)
            return _bdd.AddRef(start);

        return _options.ReachabilityAlgorithm switch
        {
            SymbolicReachabilityAlgorithm.Legacy => BackwardReachabilityChaining(restr, edgeIndices, start),
            SymbolicReachabilityAlgorithm.Chaining => BackwardReachabilityChaining(restr, edgeIndices, start),
            SymbolicReachabilityAlgorithm.Saturation => BackwardReachabilitySaturation(restr, saturationEdgeIndices, start),
            _ => throw new ArgumentOutOfRangeException(
                nameof(_options.ReachabilityAlgorithm),
                _options.ReachabilityAlgorithm,
                "Unsupported reachability algorithm.")
        };
    }

    private int BackwardReachabilityChaining(int restr, int[] edgeIndices, int start)
    {
        var r = _bdd.AddRef(start);
        var changed = true;
        while (changed)
        {
            changed = false;
            for (var i = 0; i < edgeIndices.Length; i++)
            {
                var e = edgeIndices[i];
                var te = _transitions[e];
                if (te == BddManager.False) continue;

                var pre = PreImage(e, te, r);
                if (pre == BddManager.False) continue;

                var step = _bdd.AddRef(_bdd.And(restr, pre));
                _bdd.DelRef(pre);

                if (step == BddManager.False) continue;

                var nextR = _bdd.Or(r, step);
                if (nextR != r)
                {
                    ReplaceRef(ref r, nextR);
                    changed = true;
                }

                _bdd.DelRef(step);
            }
        }

        return r;
    }

    private int BackwardReachabilitySaturation(int restr, int[] edgeIndices, int start)
    {
        var r = _bdd.AddRef(start);
        var k = edgeIndices.Length;
        var i = 0;

        while (i < k)
        {
            var e = edgeIndices[i];
            var te = _transitions[e];
            if (te == BddManager.False)
            {
                i++;
                continue;
            }

            var addedAny = false;
            var frontier = _bdd.AddRef(r);
            while (frontier != BddManager.False)
            {
                var pre = PreImage(e, te, frontier);
                _bdd.DelRef(frontier);
                frontier = BddManager.False;
                if (pre == BddManager.False) break;

                var step = _bdd.AddRef(_bdd.And(restr, pre));
                _bdd.DelRef(pre);
                if (step == BddManager.False) break;

                var novel = _bdd.AddRef(_bdd.Diff(step, r));
                _bdd.DelRef(step);
                if (novel == BddManager.False) break;

                ReplaceRef(ref r, _bdd.Or(r, novel));
                addedAny = true;

                if (r == restr)
                {
                    _bdd.DelRef(novel);
                    return r;
                }

                frontier = novel;
            }

            _bdd.DelRef(frontier);

            if (addedAny && i > 0)
                i = 0;
            else
                i++;
        }

        return r;
    }

    private int ComputeForwardReachable(int initAllowed, int n, bool applyControllableGuards = true) =>
        _options.ReachabilityAlgorithm switch
        {
            SymbolicReachabilityAlgorithm.Legacy => ComputeForwardReachableLegacy(initAllowed, n, applyControllableGuards),
            SymbolicReachabilityAlgorithm.Chaining => ComputeForwardReachableChaining(initAllowed, n, applyControllableGuards),
            SymbolicReachabilityAlgorithm.Saturation => ComputeForwardReachableSaturation(initAllowed, n, applyControllableGuards),
            _ => throw new ArgumentOutOfRangeException(
                nameof(_options.ReachabilityAlgorithm),
                _options.ReachabilityAlgorithm,
                "Unsupported reachability algorithm.")
        };

    private int ComputeForwardReachableLegacy(int initAllowed, int n, bool applyControllableGuards)
    {
        var reachable = _bdd.AddRef(initAllowed);
        var frontier = _bdd.AddRef(initAllowed);

        while (frontier != BddManager.False)
        {
            var nextFrontier = BddManager.False;
            for (var i = 0; i < _edgeOrder.Length; i++)
            {
                var e = _edgeOrder[i];
                var te = _transitions[e];
                if (te == BddManager.False) continue;

                int src;
                if (applyControllableGuards && _events[e].IsControllable)
                {
                    var guard = _controllableGuards[e];
                    if (guard == BddManager.False) continue;
                    src = _bdd.AddRef(_bdd.And(frontier, guard));
                    if (src == BddManager.False) continue;
                }
                else
                {
                    src = _bdd.AddRef(frontier);
                }

                var img = Image(e, te, src);
                _bdd.DelRef(src);
                if (img == BddManager.False) continue;

                var novel = _bdd.AddRef(_bdd.Diff(img, reachable));
                _bdd.DelRef(img);
                if (novel == BddManager.False) continue;

                int novelInN;
                if (n == BddManager.True)
                {
                    novelInN = novel;
                }
                else
                {
                    novelInN = _bdd.AddRef(_bdd.And(novel, n));
                    _bdd.DelRef(novel);
                    if (novelInN == BddManager.False) continue;
                }

                ReplaceRef(ref reachable, _bdd.Or(reachable, novelInN));
                ReplaceRef(ref nextFrontier, _bdd.Or(nextFrontier, novelInN));
                _bdd.DelRef(novelInN);
            }

            ReplaceRef(ref frontier, nextFrontier);
            _bdd.DelRef(nextFrontier);
        }

        _bdd.DelRef(frontier);
        return reachable;
    }

    private int ComputeForwardReachableChaining(int initAllowed, int n, bool applyControllableGuards)
    {
        if (initAllowed == BddManager.False || initAllowed == n)
            return _bdd.AddRef(initAllowed);

        var reachable = _bdd.AddRef(initAllowed);
        var changed = true;
        while (changed)
        {
            changed = false;
            for (var i = 0; i < _edgeOrder.Length; i++)
            {
                var e = _edgeOrder[i];
                var te = _transitions[e];
                if (te == BddManager.False) continue;

                int src;
                if (applyControllableGuards && _events[e].IsControllable)
                {
                    var guard = _controllableGuards[e];
                    if (guard == BddManager.False) continue;
                    src = _bdd.AddRef(_bdd.And(reachable, guard));
                    if (src == BddManager.False) continue;
                }
                else
                {
                    src = _bdd.AddRef(reachable);
                }

                var img = Image(e, te, src);
                _bdd.DelRef(src);
                if (img == BddManager.False) continue;

                int step;
                if (n == BddManager.True)
                {
                    step = img;
                }
                else
                {
                    step = _bdd.AddRef(_bdd.And(img, n));
                    _bdd.DelRef(img);
                    if (step == BddManager.False) continue;
                }

                var nextR = _bdd.Or(reachable, step);
                if (nextR != reachable)
                {
                    ReplaceRef(ref reachable, nextR);
                    changed = true;
                }

                _bdd.DelRef(step);
                if (reachable == n) return reachable;
            }
        }

        return reachable;
    }

    private int ComputeForwardReachableSaturation(int initAllowed, int n, bool applyControllableGuards)
    {
        if (initAllowed == BddManager.False || initAllowed == n)
            return _bdd.AddRef(initAllowed);

        var reachable = _bdd.AddRef(initAllowed);
        var edges = _saturationEdgeOrder;
        var k = edges.Length;
        var i = 0;

        while (i < k)
        {
            var e = edges[i];
            var te = _transitions[e];
            if (te == BddManager.False)
            {
                i++;
                continue;
            }

            var useGuard = applyControllableGuards && _events[e].IsControllable;
            var guard = useGuard ? _controllableGuards[e] : BddManager.True;
            if (useGuard && guard == BddManager.False)
            {
                i++;
                continue;
            }

            var addedAny = false;
            var frontier = _bdd.AddRef(reachable);
            while (frontier != BddManager.False)
            {
                int src;
                if (useGuard)
                {
                    src = _bdd.AddRef(_bdd.And(frontier, guard));
                    _bdd.DelRef(frontier);
                    frontier = BddManager.False;
                    if (src == BddManager.False) break;
                }
                else
                {
                    src = frontier;
                    frontier = BddManager.False;
                }

                var img = Image(e, te, src);
                _bdd.DelRef(src);
                if (img == BddManager.False) break;

                var novel = _bdd.AddRef(_bdd.Diff(img, reachable));
                _bdd.DelRef(img);
                if (novel == BddManager.False) break;

                int novelInN;
                if (n == BddManager.True)
                {
                    novelInN = novel;
                }
                else
                {
                    novelInN = _bdd.AddRef(_bdd.And(novel, n));
                    _bdd.DelRef(novel);
                    if (novelInN == BddManager.False) break;
                }

                ReplaceRef(ref reachable, _bdd.Or(reachable, novelInN));
                addedAny = true;

                if (reachable == n)
                {
                    _bdd.DelRef(novelInN);
                    return reachable;
                }

                frontier = novelInN;
            }

            _bdd.DelRef(frontier);

            if (addedAny && i > 0)
                i = 0;
            else
                i++;
        }

        return reachable;
    }

    private int PreImage(int eventIndex, int relation, int stateSet) =>
        EventProduct(eventIndex, relation, stateSet, backward: true);

    private int Image(int eventIndex, int relation, int stateSet) =>
        EventProduct(eventIndex, relation, stateSet, backward: false);

    private int EventProduct(int eventIndex, int relation, int stateSet, bool backward)
    {
        if (relation == BddManager.False || stateSet == BddManager.False)
            return BddManager.False;

        _imageOperations++;
        var parts = _partitions?[eventIndex];
        if (parts == null)
            return _bdd.AddRef(backward
                ? _bdd.RenameRelProd(relation, stateSet, _swapRenamingId[eventIndex])
                : _bdd.RelProdRename(relation, stateSet, _swapRenamingId[eventIndex]));

        // Each block occurs in exactly one factor, so quantify and rename it immediately.
        // The next kernel protects its input before allocating any nodes.
        foreach (var part in parts)
        {
            stateSet = backward
                ? _bdd.RenameRelProd(part.Relation, stateSet, part.SwapId)
                : _bdd.RelProdRename(part.Relation, stateSet, part.SwapId);
            if (stateSet == BddManager.False) break;
        }
        return _bdd.AddRef(stateSet);
    }

    private bool TryPartitionEvent(int e)
    {
        // Keep small products fused. Efficient exclusions can rewrite T_e with a cross-block
        // guard, and uncontrollable violations need separate plant/specification predicates.
        var involved = _eventAutomata[e];
        if (involved.Length < 4 ||
            (_resolvedExclusions.Count != 0 && _options.StateExclusionApplication == StateExclusionApplication.Efficient) ||
            (!_events[e].IsControllable && _plantInvolved[e].Length != 0 && _specInvolved[e].Length != 0))
            return false;

        var seen = _sharedBlocks == null ? null : new HashSet<int>();
        foreach (var a in involved)
        {
            if (_bitCount[a] == 0 || (seen != null && !seen.Add(_sharedBlocks[a].GlobalIndex))) return false;
        }

        _partitions ??= new (int Relation, int SwapId)[_events.Length][];
        var parts = _partitions[e] = new (int Relation, int SwapId)[involved.Length];
        var levels = new List<int>();
        // The residual relation is the identity of conjunction; the factors carry all constraints.
        _transitions[e] = BddManager.True;
        for (var i = 0; i < involved.Length; i++)
        {
            var a = involved[i];
            levels.Clear();
            for (var k = 0; k < _bitCount[a]; k++) levels.Add(_firstVar[a] + 2 * k);
            var local = BuildLocalTransition(a, e);
            parts[i] = (local, _bdd.GetOrCreateSwapRenaming(levels));
            if (local == BddManager.False)
            {
                _transitions[e] = BddManager.False;
                break;
            }
        }
        return true;
    }

    private int BuildValidPredicate()
    {
        var acc = BddManager.True;
        _bdd.AddRef(acc);
        for (var pos = _bddOrder.Length - 1; pos >= 0; pos--)
        {
            var a = _bddOrder[pos];
            var validA = BuildValidCode(a);
            if (validA != BddManager.True)
            {
                ReplaceRef(ref acc, _bdd.And(validA, acc));
                _bdd.DelRef(validA);
                if (acc == BddManager.False) break;
            }
        }

        return acc;
    }

    private int BuildValidCode(int a)
    {
        var numStates = _automatonStates[a].Length;
        if (numStates == 0) return BddManager.False;
        var bits = _bitCount[a];
        if (bits == 0 || numStates == (1L << bits)) return BddManager.True;

        var baseVar = _firstVar[a];
        var acc = BddManager.False;
        _bdd.AddRef(acc);
        for (var k = bits - 1; k >= 0; k--)
        {
            var varIdx = baseVar + 2 * k;
            var mBit = ((numStates >> (bits - 1 - k)) & 1) != 0;
            var notLit = _bdd.NotVar(varIdx);
            var next = mBit ? _bdd.Or(notLit, acc) : _bdd.And(notLit, acc);
            ReplaceRef(ref acc, next);
        }

        return acc;
    }

    private int BuildInitialPredicate()
    {
        var acc = BddManager.True;
        _bdd.AddRef(acc);
        for (var pos = _bddOrder.Length - 1; pos >= 0; pos--)
        {
            var a = _bddOrder[pos];
            var s0 = EncodeState(a, 0, isNext: false);
            if (s0 != BddManager.True)
            {
                ReplaceRef(ref acc, _bdd.And(s0, acc));
                _bdd.DelRef(s0);
            }
        }

        return acc;
    }

    private int BuildMarkedPredicate(int valid)
    {
        var acc = _bdd.AddRef(valid);
        var items = new List<int>();

        for (var pos = _bddOrder.Length - 1; pos >= 0; pos--)
        {
            var a = _bddOrder[pos];
            var states = _automatonStates[a];
            items.Clear();

            for (var q = 0; q < states.Length; q++)
            {
                if (states[q].IsMarked)
                    items.Add(EncodeState(a, q, isNext: false));
            }

            if (items.Count == 0)
            {
                ReplaceRef(ref acc, BddManager.False);
                break;
            }

            var markedA = BalancedOrConsume(items);
            ReplaceRef(ref acc, _bdd.And(markedA, acc));
            _bdd.DelRef(markedA);
            if (acc == BddManager.False) break;
        }

        return acc;
    }

    private int BuildComponentGroupTransition(int[] automataIndices, int eventIndex)
    {
        var acc = BddManager.True;
        _bdd.AddRef(acc);

        for (var i = 0; i < automataIndices.Length; i++)
        {
            var local = BuildLocalTransition(automataIndices[i], eventIndex);
            ReplaceRef(ref acc, _bdd.And(acc, local));
            _bdd.DelRef(local);
            if (acc == BddManager.False) break;
        }

        return acc;
    }

    private int BuildLocalTransition(int a, int eventIndex)
    {
        if (!_transitionsByAutomaton[a].TryGetValue(eventIndex, out var trans) || trans.Count == 0)
            return BddManager.False;

        var items = new List<int>(trans.Count);
        foreach (var pair in trans)
            items.Add(EncodeTransitionPair(a, pair.Key, pair.Value));

        return BalancedOrConsume(items);
    }

    private int EncodeState(int a, int code, bool isNext)
    {
        var bits = _bitCount[a];
        if (bits == 0) return BddManager.True;

        var offset = isNext ? 1 : 0;
        var baseVar = _firstVar[a];
        var acc = BddManager.True;
        _bdd.AddRef(acc);

        for (var k = bits - 1; k >= 0; k--)
        {
            var varIdx = baseVar + 2 * k + offset;
            var bitVal = ((code >> (bits - 1 - k)) & 1) != 0;
            var lit = bitVal ? _bdd.Var(varIdx) : _bdd.NotVar(varIdx);
            ReplaceRef(ref acc, _bdd.And(lit, acc));
        }

        return acc;
    }

    private int EncodeTransitionPair(int a, int originCode, int destCode)
    {
        var bits = _bitCount[a];
        if (bits == 0) return BddManager.True;

        var baseVar = _firstVar[a];
        var acc = BddManager.True;
        _bdd.AddRef(acc);

        for (var k = bits - 1; k >= 0; k--)
        {
            var shift = bits - 1 - k;
            var curVar = baseVar + 2 * k;
            var nextVar = curVar + 1;

            var nextBit = ((destCode >> shift) & 1) != 0;
            var nextLit = nextBit ? _bdd.Var(nextVar) : _bdd.NotVar(nextVar);
            ReplaceRef(ref acc, _bdd.And(nextLit, acc));

            var curBit = ((originCode >> shift) & 1) != 0;
            var curLit = curBit ? _bdd.Var(curVar) : _bdd.NotVar(curVar);
            ReplaceRef(ref acc, _bdd.And(curLit, acc));
        }

        return acc;
    }

    private int BuildExclusionPredicate((int AutomatonIndex, int StateCode)[] combination)
    {
        var conj = BddManager.True;
        _bdd.AddRef(conj);

        for (var i = 0; i < combination.Length; i++)
        {
            var stateBdd = EncodeState(combination[i].AutomatonIndex, combination[i].StateCode, isNext: false);
            ReplaceRef(ref conj, _bdd.And(conj, stateBdd));
            _bdd.DelRef(stateBdd);
            if (conj == BddManager.False) break;
        }

        var excl = _bdd.AddRef(_bdd.Not(conj));
        _bdd.DelRef(conj);
        return excl;
    }

    private int BalancedOrConsume(List<int> nodes)
    {
        var count = nodes.Count;
        if (count == 0) return BddManager.False;
        if (count == 1) return nodes[0];

        while (count > 1)
        {
            var nextCount = 0;
            for (var i = 0; i < count; i += 2)
            {
                if (i + 1 < count)
                {
                    var a = nodes[i];
                    var b = nodes[i + 1];
                    var merged = _bdd.AddRef(_bdd.Or(a, b));
                    _bdd.DelRef(a);
                    _bdd.DelRef(b);
                    nodes[nextCount++] = merged;
                }
                else
                {
                    nodes[nextCount++] = nodes[i];
                }
            }

            count = nextCount;
        }

        return nodes[0];
    }

    private void ReplaceRef(ref int target, int newNode)
    {
        _bdd.AddRef(newNode);
        _bdd.DelRef(target);
        target = newNode;
    }

    private static int GetOrAddEvent(
        AbstractEvent ev,
        List<AbstractEvent> eventList,
        Dictionary<AbstractEvent, int> eventToIndex)
    {
        if (eventToIndex.TryGetValue(ev, out var idx)) return idx;
        idx = eventList.Count;
        eventList.Add(ev);
        eventToIndex[ev] = idx;
        return idx;
    }

    private int FindAutomatonByReference(DeterministicFiniteAutomaton automaton)
    {
        for (var i = 0; i < _automata.Length; i++)
            if (ReferenceEquals(_automata[i], automaton)) return i;
        return -1;
    }

    private static int ComputeBitCount(int stateCount)
    {
        if (stateCount <= 1) return 0;
        var bits = 0;
        long cap = 1;
        while (cap < stateCount)
        {
            cap <<= 1;
            bits++;
        }

        return bits;
    }

    private static int[] ComputeEdgeOrder(AbstractEvent[] events, SymbolicEdgeOrder orderKind, int randomSeed)
    {
        var count = events.Length;
        var order = new int[count];
        for (var i = 0; i < count; i++) order[i] = i;

        switch (orderKind)
        {
            case SymbolicEdgeOrder.Model:
                return order;

            case SymbolicEdgeOrder.ReverseModel:
                Array.Reverse(order);
                return order;

            case SymbolicEdgeOrder.Sorted:
                SortEventsOrdinal(order, events);
                return order;

            case SymbolicEdgeOrder.ReverseSorted:
                SortEventsOrdinal(order, events);
                Array.Reverse(order);
                return order;

            case SymbolicEdgeOrder.Random:
            {
                var rng = new Random(randomSeed);
                for (var i = count - 1; i > 0; i--)
                {
                    var j = rng.Next(i + 1);
                    (order[i], order[j]) = (order[j], order[i]);
                }

                return order;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(orderKind), orderKind, "Unsupported edge order.");
        }
    }

    private static void SortEventsOrdinal(int[] order, AbstractEvent[] events)
    {
        var names = new string[events.Length];
        for (var i = 0; i < events.Length; i++) names[i] = events[i].ToString();

        Array.Sort(order, (a, b) =>
        {
            var cmp = StringComparer.Ordinal.Compare(names[a], names[b]);
            return cmp != 0 ? cmp : a.CompareTo(b);
        });
    }

    private static void ValidateReachabilityAlgorithm(SymbolicReachabilityAlgorithm algorithm)
    {
        if (algorithm != SymbolicReachabilityAlgorithm.Legacy &&
            algorithm != SymbolicReachabilityAlgorithm.Chaining &&
            algorithm != SymbolicReachabilityAlgorithm.Saturation)
        {
            throw new ArgumentOutOfRangeException(
                nameof(algorithm),
                algorithm,
                "Unsupported reachability algorithm.");
        }
    }

    private static int ComputeEventTopLevel(
        int eventIndex,
        int[][] eventAutomata,
        int[] bitCount,
        int[] firstVar,
        int totalVars)
    {
        var topLevel = totalVars;
        var involved = eventAutomata[eventIndex];
        for (var i = 0; i < involved.Length; i++)
        {
            var a = involved[i];
            if (bitCount[a] == 0) continue;
            var v = firstVar[a];
            if (v < topLevel) topLevel = v;
        }

        return topLevel;
    }

    private static int[] ComputeSaturationEdgeOrder(
        int[] baseEdgeOrder,
        int[][] eventAutomata,
        int[] bitCount,
        int[] firstVar,
        int totalVars)
    {
        var count = baseEdgeOrder.Length;
        var sorted = new int[count];
        if (count == 0) return sorted;

        var topLevels = new int[eventAutomata.Length];
        var baseRank = new int[eventAutomata.Length];
        for (var i = 0; i < count; i++)
        {
            var e = baseEdgeOrder[i];
            sorted[i] = e;
            baseRank[e] = i;
            topLevels[e] = ComputeEventTopLevel(e, eventAutomata, bitCount, firstVar, totalVars);
        }

        Array.Sort(sorted, (a, b) =>
        {
            var cmp = topLevels[b].CompareTo(topLevels[a]);
            return cmp != 0 ? cmp : baseRank[a].CompareTo(baseRank[b]);
        });

        return sorted;
    }
}
