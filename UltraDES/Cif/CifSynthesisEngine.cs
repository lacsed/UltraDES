using System;
using System.Collections.Generic;
using System.Numerics;
using UltraDES.Symbolic;

namespace UltraDES.Cif;

/// <summary>
/// Internal data-based symbolic supervisor synthesis engine for elaborated <see cref="CifModel"/> instances
/// following ESCET v0.9 CIF data-based synthesis semantics and Algorithm 1 / Algorithm 6 of
/// Thuijsman, Hendriks and Reniers (2024), DEDS 34:689-732.
/// </summary>
internal sealed class CifSynthesisEngine
{
    private readonly CifModel _model;
    private readonly SymbolicSynthesisOptions _options;

    private readonly int[] _bitCount;
    private readonly int[] _bddOrder;
    private readonly int[] _varBddPos;
    private readonly SymbolicVariableOrder _variableOrderUsed;
    private readonly double _weightedEventSpan;

    private readonly int[] _edgeOrder;
    private readonly int[] _uncontrollableEdgeOrder;
    private readonly int[] _saturationEdgeOrder;
    private readonly int[] _saturationUncontrollableEdgeOrder;

    private readonly int[] _firstVar;
    private readonly int[] _allCurrentVars;
    private readonly BddManager _bdd;
    private readonly CifBddExpressionCompiler _compiler;

    private readonly int[][] _plantInvolved;
    private readonly int[][] _reqInvolved;
    private readonly HashSet<int>[] _isMonitored;
    private readonly Dictionary<int, List<CifEdge>>[] _edgesByAutAndEvent;
    private readonly List<CifInvariant> _plantStateInvariants;
    private readonly List<CifInvariant> _reqStateInvariants;
    private readonly List<CifInvariant>[] _plantEventInvariants;
    private readonly List<CifInvariant>[] _reqEventInvariants;
    private readonly HashSet<int>[] _modifiedVarSets;

    private readonly int[] _curCube;
    private readonly int[] _nextCube;
    private readonly int[] _swapRenamingId;
    private readonly int[] _transitions;
    private readonly int[] _controllableGuards;

    private long _imageOperations;

    private CifSynthesisEngine(CifModel model, SymbolicSynthesisOptions options)
    {
        if (options.StateExclusions != null && options.StateExclusions.Count > 0)
            throw new ArgumentException(
                "SymbolicSynthesisOptions.StateExclusions is only supported for DFA synthesis; use CIF requirement state invariants instead.",
                nameof(options));

        if (options.StateExclusionApplication != StateExclusionApplication.Efficient &&
            options.StateExclusionApplication != StateExclusionApplication.Naive)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.StateExclusionApplication,
                "Unsupported state exclusion application mode.");
        }

        ValidateReachabilityAlgorithm(options.ReachabilityAlgorithm);

        _model = model;
        _options = options;

        var varCount = model.Variables.Count;
        var eventCount = model.Events.Count;
        var autCount = model.Automata.Count;

        _bitCount = new int[varCount];
        for (var v = 0; v < varCount; v++)
            _bitCount[v] = ComputeBitCount(model.Variables[v].DomainSize);

        // Index invariants.
        _plantStateInvariants = new List<CifInvariant>();
        _reqStateInvariants = new List<CifInvariant>();
        _plantEventInvariants = new List<CifInvariant>[eventCount];
        _reqEventInvariants = new List<CifInvariant>[eventCount];
        for (var e = 0; e < eventCount; e++)
        {
            _plantEventInvariants[e] = new List<CifInvariant>();
            _reqEventInvariants[e] = new List<CifInvariant>();
        }

        for (var i = 0; i < model.Invariants.Count; i++)
        {
            var inv = model.Invariants[i];
            if (inv.Event == null)
            {
                if (inv.Kind == CifComponentKind.Plant) _plantStateInvariants.Add(inv);
                else _reqStateInvariants.Add(inv);
            }
            else
            {
                if (inv.Kind == CifComponentKind.Plant) _plantEventInvariants[inv.Event.Index].Add(inv);
                else _reqEventInvariants[inv.Event.Index].Add(inv);
            }
        }

        // Index per-automaton monitors, alphabets, and edges per event.
        var plantLists = new List<int>[eventCount];
        var reqLists = new List<int>[eventCount];
        var eventVarSets = new HashSet<int>[eventCount];
        _modifiedVarSets = new HashSet<int>[eventCount];
        for (var e = 0; e < eventCount; e++)
        {
            plantLists[e] = new List<int>();
            reqLists[e] = new List<int>();
            eventVarSets[e] = new HashSet<int>();
            _modifiedVarSets[e] = new HashSet<int>();
        }

        _isMonitored = new HashSet<int>[autCount];
        _edgesByAutAndEvent = new Dictionary<int, List<CifEdge>>[autCount];
        for (var a = 0; a < autCount; a++)
        {
            var aut = model.Automata[a];
            _isMonitored[a] = new HashSet<int>();
            for (var i = 0; i < aut.Monitors.Count; i++)
                _isMonitored[a].Add(aut.Monitors[i].Index);

            for (var i = 0; i < aut.Alphabet.Count; i++)
            {
                var evIdx = aut.Alphabet[i].Index;
                if (aut.Kind == CifComponentKind.Plant) plantLists[evIdx].Add(a);
                else reqLists[evIdx].Add(a);

                eventVarSets[evIdx].Add(aut.LocationVariable.Index);
            }

            var edgeMap = new Dictionary<int, List<CifEdge>>();
            for (var i = 0; i < aut.Edges.Count; i++)
            {
                var edge = aut.Edges[i];
                var evIdx = edge.Event.Index;
                if (!edgeMap.TryGetValue(evIdx, out var list))
                {
                    list = new List<CifEdge>();
                    edgeMap[evIdx] = list;
                }
                list.Add(edge);

                var evVars = eventVarSets[evIdx];
                CifBddExpressionCompiler.CollectVariables(edge.Guard, evVars);
                if (edge.Source != edge.Target && _bitCount[aut.LocationVariable.Index] > 0)
                    _modifiedVarSets[evIdx].Add(aut.LocationVariable.Index);

                for (var u = 0; u < edge.Updates.Count; u++)
                {
                    var upd = edge.Updates[u];
                    evVars.Add(upd.Variable.Index);
                    CifBddExpressionCompiler.CollectVariables(upd.Value, evVars);
                    if (_bitCount[upd.Variable.Index] > 0)
                        _modifiedVarSets[evIdx].Add(upd.Variable.Index);
                }
            }
            _edgesByAutAndEvent[a] = edgeMap;
        }

        // Build hyper-edges for variable ordering:
        // 1) One per event (location vars of alphabet automata + vars in guards/updates of its edges).
        // 2) One per state invariant (vars in predicate).
        // 3) One per state-event invariant (vars in predicate union the event's hyper-edge).
        var hyperEdges = new List<int[]>(eventCount + model.Invariants.Count);
        var eventParticipatingVars = new int[eventCount][];
        var eventParticipatingSets = new HashSet<int>[eventCount];

        for (var e = 0; e < eventCount; e++)
        {
            var arr = ToSortedArray(eventVarSets[e]);
            hyperEdges.Add(arr);
            eventParticipatingSets[e] = new HashSet<int>(arr);
        }

        var invVarBuf = new HashSet<int>();
        for (var i = 0; i < model.Invariants.Count; i++)
        {
            var inv = model.Invariants[i];
            invVarBuf.Clear();
            CifBddExpressionCompiler.CollectVariables(inv.Predicate, invVarBuf);
            if (inv.Event != null)
            {
                var evIdx = inv.Event.Index;
                eventParticipatingSets[evIdx].UnionWith(invVarBuf);
                invVarBuf.UnionWith(eventVarSets[evIdx]);
            }
            hyperEdges.Add(ToSortedArray(invVarBuf));
        }

        for (var e = 0; e < eventCount; e++)
            eventParticipatingVars[e] = ToSortedArray(eventParticipatingSets[e]);

        // Compute BDD variable ordering over CIF variables.
        (_bddOrder, _variableOrderUsed, _weightedEventSpan) =
            SymbolicVariableOrdering.ComputeOrder(varCount, hyperEdges.ToArray(), options.VariableOrder);

        _varBddPos = new int[varCount];
        _firstVar = new int[varCount];
        var totalVars = 0;
        for (var pos = 0; pos < varCount; pos++)
        {
            var v = _bddOrder[pos];
            _varBddPos[v] = pos;
            _firstVar[v] = totalVars;
            totalVars += 2 * _bitCount[v];
        }

        // Sort per-event involved automata in descending BDD order of their location variables for cleaner conjunctions.
        _plantInvolved = new int[eventCount][];
        _reqInvolved = new int[eventCount][];
        for (var e = 0; e < eventCount; e++)
        {
            var pArr = plantLists[e].ToArray();
            Array.Sort(pArr, (a, b) => _varBddPos[model.Automata[b].LocationVariable.Index]
                .CompareTo(_varBddPos[model.Automata[a].LocationVariable.Index]));
            _plantInvolved[e] = pArr;

            var rArr = reqLists[e].ToArray();
            Array.Sort(rArr, (a, b) => _varBddPos[model.Automata[b].LocationVariable.Index]
                .CompareTo(_varBddPos[model.Automata[a].LocationVariable.Index]));
            _reqInvolved[e] = rArr;
        }

        // Compute edge orders.
        _edgeOrder = ComputeEdgeOrder(model.Events, options.EdgeOrder, options.RandomSeed);
        _saturationEdgeOrder = ComputeSaturationEdgeOrder(_edgeOrder, eventParticipatingVars, _bitCount, _firstVar, totalVars);

        var uncCount = 0;
        for (var i = 0; i < _edgeOrder.Length; i++)
            if (!model.Events[_edgeOrder[i]].IsControllable) uncCount++;
        _uncontrollableEdgeOrder = new int[uncCount];
        var uPos = 0;
        for (var i = 0; i < _edgeOrder.Length; i++)
        {
            var e = _edgeOrder[i];
            if (!model.Events[e].IsControllable) _uncontrollableEdgeOrder[uPos++] = e;
        }

        _saturationUncontrollableEdgeOrder = new int[uncCount];
        var suPos = 0;
        for (var i = 0; i < _saturationEdgeOrder.Length; i++)
        {
            var e = _saturationEdgeOrder[i];
            if (!model.Events[e].IsControllable) _saturationUncontrollableEdgeOrder[suPos++] = e;
        }

        _allCurrentVars = new int[totalVars / 2];
        for (var i = 0; i < _allCurrentVars.Length; i++) _allCurrentVars[i] = 2 * i;

        _bdd = new BddManager(totalVars, options.InitialNodeCapacity, options.CacheSize, options.MaxCacheSize)
        {
            ExactPeakTracking = options.ExactPeakTracking
        };

        _compiler = new CifBddExpressionCompiler(_bdd, _bitCount, _firstVar);

        // Allocate per-event cubes and variable swap renamings for modified variables only.
        _curCube = new int[eventCount];
        _nextCube = new int[eventCount];
        _swapRenamingId = new int[eventCount];
        _transitions = new int[eventCount];
        _controllableGuards = new int[eventCount];

        var curVars = new List<int>();
        var nextVars = new List<int>();
        var swapMap = new Dictionary<int, int>();

        for (var e = 0; e < eventCount; e++)
        {
            curVars.Clear();
            nextVars.Clear();
            swapMap.Clear();

            foreach (var v in _modifiedVarSets[e])
            {
                var bits = _bitCount[v];
                var baseVar = _firstVar[v];
                for (var k = 0; k < bits; k++)
                {
                    var x = baseVar + 2 * k;
                    var xp = x + 1;
                    curVars.Add(x);
                    nextVars.Add(xp);
                    swapMap[x] = xp;
                    swapMap[xp] = x;
                }
            }

            _curCube[e] = _bdd.AddRef(_bdd.Cube(curVars));
            _nextCube[e] = _bdd.AddRef(_bdd.Cube(nextVars));
            _swapRenamingId[e] = _bdd.CreateRenaming(swapMap);
            _transitions[e] = BddManager.False;
            _controllableGuards[e] = BddManager.False;
        }
    }

    public static CifSymbolicSupervisor Synthesize(CifModel model, SymbolicSynthesisOptions options)
    {
        var engine = new CifSynthesisEngine(model, options);
        return engine.Run();
    }

    /// <summary>
    /// Internal diagnostic helper that builds the BDD encoding (V, X0, Xm, all T(e), BAD_unc)
    /// without running the Algorithm 1 fixpoint.
    /// </summary>
    internal static (int BddVariables, int PeakUsedNodes, long BddOperations) EncodeOnly(
        CifModel model,
        SymbolicSynthesisOptions options = null)
    {
        var engine = new CifSynthesisEngine(model, options ?? new SymbolicSynthesisOptions());
        engine.BuildEncoding(
            storeEventCommonFactors: false,
            out var valid,
            out var validPlant,
            out var x0,
            out var xm,
            out var badUnc,
            out _);
        engine._bdd.DelRef(valid);
        engine._bdd.DelRef(validPlant);
        engine._bdd.DelRef(x0);
        engine._bdd.DelRef(xm);
        engine._bdd.DelRef(badUnc);
        engine._bdd.CountUsedNodes();
        return (engine._bdd.VariableCount, engine._bdd.PeakUsedNodes, engine._bdd.OperationCount);
    }

    private void BuildEncoding(
        bool storeEventCommonFactors,
        out int valid,
        out int validPlant,
        out int x0,
        out int xm,
        out int badUnc,
        out int[] eventCommonFactors)
    {
        var eventCount = _model.Events.Count;
        eventCommonFactors = storeEventCommonFactors ? new int[eventCount] : null;

        // 1. Valid predicate V, plant state invariants, X0, Xm.
        valid = BuildValidPredicate();

        var plantStateInv = BddManager.True;
        _bdd.AddRef(plantStateInv);
        for (var i = 0; i < _plantStateInvariants.Count; i++)
        {
            var invBdd = _compiler.CompileBool(_plantStateInvariants[i].Predicate);
            ReplaceRef(ref plantStateInv, _bdd.And(plantStateInv, invBdd));
            _bdd.DelRef(invBdd);
            if (plantStateInv == BddManager.False) break;
        }

        validPlant = _bdd.AddRef(_bdd.And(valid, plantStateInv));
        x0 = BuildInitialPredicate(validPlant);
        xm = BuildMarkedPredicate(valid);

        // 2. Per-event transition relations T_plant(e), Req(e), T(e), and BAD_unc.
        badUnc = BddManager.False;
        _bdd.AddRef(badUnc);

        for (var e = 0; e < eventCount; e++)
        {
            var plantAuts = _plantInvolved[e];
            var reqAuts = _reqInvolved[e];
            if (plantAuts.Length == 0 && reqAuts.Length == 0)
            {
                _transitions[e] = BddManager.False;
                continue;
            }

            var tPlant = BddManager.True;
            _bdd.AddRef(tPlant);
            var reqCond = BddManager.True;
            _bdd.AddRef(reqCond);
            var enPlantRaw = BddManager.True;
            _bdd.AddRef(enPlantRaw);
            var rangeViol = BddManager.False;
            _bdd.AddRef(rangeViol);
            var commonFactor = BddManager.True;
            if (storeEventCommonFactors)
                _bdd.AddRef(commonFactor);

            // Plant automata participating in event e.
            for (var i = 0; i < plantAuts.Length; i++)
            {
                var a = plantAuts[i];
                var monitored = _isMonitored[a].Contains(e);
                BuildAutomatonEventRelation(
                    a,
                    e,
                    includeMonitorFallback: monitored,
                    out var localRel,
                    out var rawGuard,
                    out var localRangeViol);

                ReplaceRef(ref tPlant, _bdd.And(tPlant, localRel));
                _bdd.DelRef(localRel);

                if (!monitored)
                    ReplaceRef(ref enPlantRaw, _bdd.And(enPlantRaw, rawGuard));
                _bdd.DelRef(rawGuard);

                if (localRangeViol != BddManager.False)
                {
                    ReplaceRef(ref rangeViol, _bdd.Or(rangeViol, localRangeViol));
                    _bdd.DelRef(localRangeViol);
                }
            }

            // Requirement (and supervisor) automata participating in event e.
            for (var i = 0; i < reqAuts.Length; i++)
            {
                var a = reqAuts[i];
                var monitored = _isMonitored[a].Contains(e);
                BuildAutomatonEventRelation(
                    a,
                    e,
                    includeMonitorFallback: true, // Plant version always monitors so requirement automata never block T_plant.
                    out var localPlantRel,
                    out var rawGuard,
                    out var localRangeViol);

                ReplaceRef(ref tPlant, _bdd.And(tPlant, localPlantRel));
                _bdd.DelRef(localPlantRel);

                if (!monitored)
                    ReplaceRef(ref reqCond, _bdd.And(reqCond, rawGuard));
                _bdd.DelRef(rawGuard);

                if (localRangeViol != BddManager.False)
                {
                    ReplaceRef(ref rangeViol, _bdd.Or(rangeViol, localRangeViol));
                    _bdd.DelRef(localRangeViol);
                }
            }

            // Plant state-event invariants (`plant e needs P`).
            var pEvInvs = _plantEventInvariants[e];
            for (var i = 0; i < pEvInvs.Count; i++)
            {
                var pBdd = _compiler.CompileBool(pEvInvs[i].Predicate);
                ReplaceRef(ref tPlant, _bdd.And(tPlant, pBdd));
                ReplaceRef(ref enPlantRaw, _bdd.And(enPlantRaw, pBdd));
                if (storeEventCommonFactors)
                    ReplaceRef(ref commonFactor, _bdd.And(commonFactor, pBdd));
                _bdd.DelRef(pBdd);
            }

            // Plant state invariants on NEXT state.
            if (plantStateInv != BddManager.True)
            {
                var plantStateInvNext = _bdd.AddRef(_bdd.Rename(plantStateInv, _swapRenamingId[e]));
                ReplaceRef(ref tPlant, _bdd.And(tPlant, plantStateInvNext));
                if (storeEventCommonFactors)
                    ReplaceRef(ref commonFactor, _bdd.And(commonFactor, plantStateInvNext));
                _bdd.DelRef(plantStateInvNext);
            }

            // Requirement state-event invariants (`requirement e needs P`).
            var rEvInvs = _reqEventInvariants[e];
            for (var i = 0; i < rEvInvs.Count; i++)
            {
                var rBdd = _compiler.CompileBool(rEvInvs[i].Predicate);
                ReplaceRef(ref reqCond, _bdd.And(reqCond, rBdd));
                _bdd.DelRef(rBdd);
            }

            // Integer range violations disable the event as an implicit requirement.
            if (rangeViol != BddManager.False)
                ReplaceRef(ref reqCond, _bdd.Diff(reqCond, rangeViol));

            _transitions[e] = _bdd.AddRef(_bdd.And(tPlant, reqCond));

            if (storeEventCommonFactors)
            {
                if (_transitions[e] != BddManager.False)
                {
                    ReplaceRef(ref commonFactor, _bdd.And(commonFactor, reqCond));
                    eventCommonFactors[e] = commonFactor;
                }
                else
                {
                    _bdd.DelRef(commonFactor);
                    eventCommonFactors[e] = BddManager.False;
                }
            }

            // Uncontrollable event enabled by the plant but disabled by a requirement -> bad state.
            if (!_model.Events[e].IsControllable)
            {
                var plantEn = _bdd.AddRef(_bdd.Exists(tPlant, _nextCube[e]));
                if (rangeViol != BddManager.False)
                {
                    var rangeEn = _bdd.AddRef(_bdd.And(enPlantRaw, rangeViol));
                    ReplaceRef(ref plantEn, _bdd.Or(plantEn, rangeEn));
                    _bdd.DelRef(rangeEn);
                }

                var viol = _bdd.AddRef(_bdd.Diff(plantEn, reqCond));
                _bdd.DelRef(plantEn);
                if (viol != BddManager.False)
                    ReplaceRef(ref badUnc, _bdd.Or(badUnc, viol));
                _bdd.DelRef(viol);
            }

            _bdd.DelRef(tPlant);
            _bdd.DelRef(reqCond);
            _bdd.DelRef(enPlantRaw);
            _bdd.DelRef(rangeViol);
        }

        _bdd.DelRef(plantStateInv);
    }

    private CifSymbolicSupervisor Run()
    {
        var eventCount = _model.Events.Count;

        var usePerEdgeStateReqInvs =
            _reqStateInvariants.Count > 0 &&
            _options.StateExclusionApplication == StateExclusionApplication.Efficient;

        BuildEncoding(
            storeEventCommonFactors: usePerEdgeStateReqInvs,
            out var valid,
            out var validPlant,
            out var x0,
            out var xm,
            out var badUnc,
            out var eventCommonFactors);

        // 3. Initial controlled behavior P = V AND plantStateInv AND NOT BAD_unc, then apply requirement state invariants.
        var p = _bdd.AddRef(_bdd.Diff(validPlant, badUnc));
        _bdd.DelRef(badUnc);

        if (_reqStateInvariants.Count > 0)
        {
            if (_options.StateExclusionApplication == StateExclusionApplication.Naive)
            {
                for (var i = 0; i < _reqStateInvariants.Count; i++)
                {
                    var inv = _compiler.CompileBool(_reqStateInvariants[i].Predicate);
                    ReplaceRef(ref p, _bdd.And(p, inv));
                    _bdd.DelRef(inv);
                }

                ReplaceRef(ref x0, _bdd.And(x0, p));
            }
            else
            {
                // Algorithm 6 of Thuijsman, Hendriks and Reniers (2024), applied per edge combination
                // matching ESCET cifdatasynth `--state-req-invs=per-edge`.
                ApplyRequirementStateInvariantsPerEdge(eventCommonFactors, ref p, ref x0);
            }
        }
        else
        {
            ReplaceRef(ref x0, _bdd.And(x0, p));
        }

        // 4. Algorithm 1 fixpoint loop.
        var n = _bdd.AddRef(p);
        _bdd.DelRef(p);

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

                // Bad states backward reachability: B := BRS(V_plant, uncontrollable edges, V_plant AND NOT N).
                var startBad = _bdd.AddRef(_bdd.Diff(validPlant, n));
                var bad = BackwardReachability(validPlant, _uncontrollableEdgeOrder, _saturationUncontrollableEdgeOrder, startBad);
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
            var startBad = _bdd.AddRef(_bdd.Diff(validPlant, n));
            var bad = BackwardReachability(validPlant, _uncontrollableEdgeOrder, _saturationUncontrollableEdgeOrder, startBad);
            _bdd.DelRef(startBad);
            ReplaceRef(ref n, _bdd.Diff(n, bad));
            _bdd.DelRef(bad);
        }

        // 5. Supervisor guards for controllable events: G_e = N AND pre_e(N).
        for (var e = 0; e < eventCount; e++)
        {
            if (!_model.Events[e].IsControllable) continue;
            var pre = PreImage(e, _transitions[e], n);
            _controllableGuards[e] = _bdd.AddRef(_bdd.And(n, pre));
            _bdd.DelRef(pre);
        }

        // ControlledBehaviorStates: SatCount(N AND V) over all current-state bits.
        var controlledBehaviorCount = _bdd.SatCount(n, _allCurrentVars);

        // 6. Emptiness and forward reachability from X0 AND N.
        var initAllowed = _bdd.AddRef(_bdd.And(x0, n));
        var isEmpty = initAllowed == BddManager.False;
        var reachable = BddManager.False;
        var computeReachable = _options.ComputeReachableStates;
        if (!isEmpty && computeReachable)
        {
            reachable = ComputeForwardReachable(initAllowed, n);
        }

        _bdd.DelRef(initAllowed);

        var reachableCount = computeReachable ? _bdd.SatCount(reachable, _allCurrentVars) : BigInteger.Zero;
        Func<(int Reachable, BigInteger Count)> lazyReachable = null;
        if (!computeReachable)
        {
            // Computed on demand by the supervisor (ReachableStates, IsReachable, ToDeterministicFiniteAutomaton).
            lazyReachable = () =>
            {
                if (isEmpty) return (BddManager.False, BigInteger.Zero);
                var init = _bdd.AddRef(_bdd.And(x0, n));
                var r = ComputeForwardReachable(init, n);
                _bdd.DelRef(init);
                return (r, _bdd.SatCount(r, _allCurrentVars));
            };
        }

        // 7. Release temporaries; keep N, reachable, controllable guards, T(e), X0, Xm.
        _bdd.DelRef(valid);
        _bdd.DelRef(validPlant);
        if (computeReachable)
        {
            // Without forward reachability the cubes stay referenced for the on-demand computation.
            for (var e = 0; e < eventCount; e++)
            {
                _bdd.DelRef(_curCube[e]);
                _bdd.DelRef(_nextCube[e]);
            }
        }

        _bdd.CollectGarbage();
        _bdd.CountUsedNodes();

        // 8. Compute statistics.
        var controlledBehaviorBddNodes = _bdd.NodeCount(n);

        var supervisorRoots = new List<int> { n };
        for (var e = 0; e < eventCount; e++)
            if (_model.Events[e].IsControllable) supervisorRoots.Add(_controllableGuards[e]);
        var supervisorBddNodes = _bdd.NodeCount(supervisorRoots);

        var varOrderNames = new string[_bddOrder.Length];
        for (var i = 0; i < _bddOrder.Length; i++)
            varOrderNames[i] = _model.Variables[_bddOrder[i]].Name;

        var edgeOrderNames = new string[_edgeOrder.Length];
        for (var i = 0; i < _edgeOrder.Length; i++)
            edgeOrderNames[i] = _model.Events[_edgeOrder[i]].Name;

        var stats = new SymbolicSynthesisStatistics(
            bddVariables: _bdd.VariableCount,
            variableOrderUsed: _variableOrderUsed,
            weightedEventSpan: _weightedEventSpan,
            automatonOrder: Array.AsReadOnly(varOrderNames),
            edgeOrder: Array.AsReadOnly(edgeOrderNames),
            fixpointIterations: fixpointIterations,
            bddOperationCount: _bdd.OperationCount,
            peakUsedBddNodes: _bdd.PeakUsedNodes,
            peakAllocatedBddNodes: _bdd.PeakAllocatedNodes,
            garbageCollections: _bdd.GarbageCollections,
            controlledBehaviorBddNodes: controlledBehaviorBddNodes,
            supervisorBddNodes: supervisorBddNodes,
            reachableStates: reachableCount,
            reachabilityAlgorithm: _options.ReachabilityAlgorithm,
            imageOperations: _imageOperations);

        return new CifSymbolicSupervisor(
            _model,
            _bdd,
            _bitCount,
            _firstVar,
            _allCurrentVars,
            _plantInvolved,
            _reqInvolved,
            _isMonitored,
            _edgesByAutAndEvent,
            _plantEventInvariants,
            _reqEventInvariants,
            _plantStateInvariants,
            n,
            reachable,
            _controllableGuards,
            _transitions,
            x0,
            xm,
            isEmpty,
            controlledBehaviorCount,
            reachableCount,
            stats,
            lazyReachable);
    }

    private void ApplyRequirementStateInvariantsPerEdge(int[] eventCommonFactors, ref int p, ref int x0)
    {
        var reqInvCount = _reqStateInvariants.Count;
        var exclList = new int[reqInvCount];
        for (var i = 0; i < reqInvCount; i++)
            exclList[i] = _compiler.CompileBool(_reqStateInvariants[i].Predicate);

        for (var idx = 0; idx < _edgeOrder.Length; idx++)
        {
            var e = _edgeOrder[idx];
            var commonFactor = eventCommonFactors[e];
            if (_transitions[e] == BddManager.False)
            {
                _bdd.DelRef(commonFactor);
                eventCommonFactors[e] = BddManager.False;
                continue;
            }

            var plantAuts = _plantInvolved[e];
            var reqAuts = _reqInvolved[e];
            var totalAuts = plantAuts.Length + reqAuts.Length;
            if (totalAuts == 0 || commonFactor == BddManager.False)
            {
                _bdd.DelRef(_transitions[e]);
                _transitions[e] = BddManager.False;
                _bdd.DelRef(commonFactor);
                eventCommonFactors[e] = BddManager.False;
                continue;
            }

            var autChoices = new List<int>[totalAuts];
            var anyEmpty = false;
            for (var k = 0; k < totalAuts; k++)
            {
                var a = k < plantAuts.Length ? plantAuts[k] : reqAuts[k - plantAuts.Length];
                var monitored = _isMonitored[a].Contains(e);
                var choices = BuildAutomatonEventEdgeRelations(
                    a,
                    e,
                    includeMonitorFallback: monitored,
                    out var rawGuard,
                    out var rangeViol);
                _bdd.DelRef(rawGuard);
                _bdd.DelRef(rangeViol);
                autChoices[k] = choices;
                if (choices.Count == 0)
                {
                    anyEmpty = true;
                    break;
                }
            }

            var newT = BddManager.False;
            if (!anyEmpty)
            {
                var isControllable = _model.Events[e].IsControllable;
                EnumerateEdgeCombinationsAndApply(
                    e,
                    isControllable,
                    autChoices,
                    depth: 0,
                    partial: commonFactor,
                    exclList,
                    ref p,
                    ref newT);
            }

            for (var k = 0; k < totalAuts; k++)
            {
                var choices = autChoices[k];
                if (choices == null) continue;
                for (var j = 0; j < choices.Count; j++)
                    _bdd.DelRef(choices[j]);
            }

            _bdd.DelRef(commonFactor);
            eventCommonFactors[e] = BddManager.False;

            _bdd.DelRef(_transitions[e]);
            _transitions[e] = newT;
        }

        for (var i = 0; i < reqInvCount; i++)
        {
            ReplaceRef(ref x0, _bdd.And(x0, exclList[i]));
            _bdd.DelRef(exclList[i]);
        }

        ReplaceRef(ref x0, _bdd.And(x0, p));
    }

    private void EnumerateEdgeCombinationsAndApply(
        int eventIndex,
        bool isControllable,
        List<int>[] autChoices,
        int depth,
        int partial,
        int[] exclList,
        ref int p,
        ref int newT)
    {
        if (depth == autChoices.Length)
        {
            var tc = _bdd.AddRef(partial);
            var ge = _bdd.AddRef(_bdd.Exists(tc, _nextCube[eventIndex]));

            for (var i = 0; i < exclList.Length; i++)
            {
                var excl = exclList[i];
                if (excl == BddManager.True) continue;

                var jPred = PreImage(eventIndex, tc, excl);
                var lhs = _bdd.AddRef(_bdd.And(ge, excl));
                var holds = _bdd.Implies(lhs, jPred) == BddManager.True;
                _bdd.DelRef(lhs);

                if (!holds)
                {
                    if (isControllable)
                    {
                        ReplaceRef(ref tc, _bdd.And(tc, jPred));
                        if (tc == BddManager.False)
                        {
                            _bdd.DelRef(jPred);
                            break;
                        }

                        ReplaceRef(ref ge, _bdd.Exists(tc, _nextCube[eventIndex]));
                    }
                    else
                    {
                        var gImpJ = _bdd.AddRef(_bdd.Implies(ge, jPred));
                        ReplaceRef(ref p, _bdd.And(p, gImpJ));
                        _bdd.DelRef(gImpJ);
                    }
                }

                _bdd.DelRef(jPred);
            }

            _bdd.DelRef(ge);

            if (tc != BddManager.False)
                ReplaceRef(ref newT, _bdd.Or(newT, tc));

            _bdd.DelRef(tc);
            return;
        }

        var choices = autChoices[depth];
        for (var j = 0; j < choices.Count; j++)
        {
            var next = _bdd.AddRef(_bdd.And(partial, choices[j]));
            if (next == BddManager.False) continue;

            EnumerateEdgeCombinationsAndApply(
                eventIndex,
                isControllable,
                autChoices,
                depth + 1,
                next,
                exclList,
                ref p,
                ref newT);

            _bdd.DelRef(next);
        }
    }

    private void BuildAutomatonEventRelation(
        int autIndex,
        int eventIndex,
        bool includeMonitorFallback,
        out int relation,
        out int rawGuard,
        out int rangeViolation)
    {
        var edgeRels = BuildAutomatonEventEdgeRelations(
            autIndex,
            eventIndex,
            includeMonitorFallback: false,
            out rawGuard,
            out rangeViolation);

        var blockingRel = BalancedOrConsume(edgeRels);
        if (!includeMonitorFallback || rawGuard == BddManager.True)
        {
            relation = blockingRel;
            return;
        }

        var fallback = BuildMonitorFallbackRelation(autIndex, eventIndex, rawGuard);
        if (blockingRel == BddManager.False)
        {
            relation = fallback;
            return;
        }

        relation = _bdd.AddRef(_bdd.Or(blockingRel, fallback));
        _bdd.DelRef(blockingRel);
        _bdd.DelRef(fallback);
    }

    private List<int> BuildAutomatonEventEdgeRelations(
        int autIndex,
        int eventIndex,
        bool includeMonitorFallback,
        out int rawGuard,
        out int rangeViolation)
    {
        var aut = _model.Automata[autIndex];
        var modSet = _modifiedVarSets[eventIndex];
        var locVar = aut.LocationVariable;
        var locModified = modSet.Contains(locVar.Index);
        var ownedVars = aut.GetOwnedVariables(eventIndex);

        if (!_edgesByAutAndEvent[autIndex].TryGetValue(eventIndex, out var edges) || edges.Count == 0)
        {
            rawGuard = BddManager.False;
            rangeViolation = BddManager.False;
            var emptyRels = new List<int>(includeMonitorFallback ? 1 : 0);
            if (includeMonitorFallback)
            {
                var identity = EncodeAutomatonIdentity(aut, modSet, eventIndex);
                if (identity != BddManager.False)
                    emptyRels.Add(identity);
            }

            return emptyRels;
        }

        var edgeRels = new List<int>(edges.Count + (includeMonitorFallback ? 1 : 0));
        var edgeGuards = new List<int>(edges.Count);
        var violAcc = BddManager.False;
        _bdd.AddRef(violAcc);

        var assignedMap = new Dictionary<int, CifExpression>();

        for (var j = 0; j < edges.Count; j++)
        {
            var edge = edges[j];
            var srcLocBdd = _compiler.EncodeVarValue(locVar, edge.Source, isNext: false);
            var guardBdd = _compiler.CompileBool(edge.Guard);
            var edgeGuard = _bdd.AddRef(_bdd.And(srcLocBdd, guardBdd));
            _bdd.DelRef(srcLocBdd);
            _bdd.DelRef(guardBdd);

            if (edgeGuard == BddManager.False) continue;

            edgeGuards.Add(_bdd.AddRef(edgeGuard));

            var edgeRel = _bdd.AddRef(edgeGuard);
            if (locModified)
            {
                var tgtLocBdd = _compiler.EncodeVarValue(locVar, edge.Target, isNext: true);
                ReplaceRef(ref edgeRel, _bdd.And(edgeRel, tgtLocBdd));
                _bdd.DelRef(tgtLocBdd);
            }

            assignedMap.Clear();
            for (var u = 0; u < edge.Updates.Count; u++)
                assignedMap[edge.Updates[u].Variable.Index] = edge.Updates[u].Value;

            var edgeViol = BddManager.False;
            _bdd.AddRef(edgeViol);

            for (var d = 0; d < ownedVars.Count; d++)
            {
                var dv = ownedVars[d];
                if (assignedMap.TryGetValue(dv.Index, out var rhsExpr))
                {
                    var (updRel, updViol) = _compiler.CompileUpdate(dv, rhsExpr);
                    ReplaceRef(ref edgeRel, _bdd.And(edgeRel, updRel));
                    _bdd.DelRef(updRel);

                    if (updViol != BddManager.False)
                    {
                        ReplaceRef(ref edgeViol, _bdd.Or(edgeViol, updViol));
                        _bdd.DelRef(updViol);
                    }
                }
                else if (modSet.Contains(dv.Index))
                {
                    var idBdd = _compiler.EncodeVarIdentity(dv);
                    ReplaceRef(ref edgeRel, _bdd.And(edgeRel, idBdd));
                    _bdd.DelRef(idBdd);
                }
            }

            if (edgeViol != BddManager.False)
            {
                var guardedViol = _bdd.AddRef(_bdd.And(edgeGuard, edgeViol));
                ReplaceRef(ref violAcc, _bdd.Or(violAcc, guardedViol));
                _bdd.DelRef(guardedViol);
            }

            _bdd.DelRef(edgeViol);
            _bdd.DelRef(edgeGuard);

            if (edgeRel != BddManager.False)
                edgeRels.Add(edgeRel);
        }

        rawGuard = BalancedOrConsume(edgeGuards);
        rangeViolation = violAcc;

        if (includeMonitorFallback && rawGuard != BddManager.True)
        {
            var fallback = BuildMonitorFallbackRelation(autIndex, eventIndex, rawGuard);
            if (fallback != BddManager.False)
                edgeRels.Add(fallback);
        }

        return edgeRels;
    }

    private int BuildMonitorFallbackRelation(int autIndex, int eventIndex, int rawGuard)
    {
        var aut = _model.Automata[autIndex];
        var modSet = _modifiedVarSets[eventIndex];
        if (rawGuard == BddManager.False)
            return EncodeAutomatonIdentity(aut, modSet, eventIndex);

        var notGuard = _bdd.AddRef(_bdd.Not(rawGuard));
        var identity = EncodeAutomatonIdentity(aut, modSet, eventIndex);
        var fallback = _bdd.AddRef(_bdd.And(notGuard, identity));
        _bdd.DelRef(notGuard);
        _bdd.DelRef(identity);
        return fallback;
    }

    private int EncodeAutomatonIdentity(CifAutomaton aut, HashSet<int> modSet, int eventIndex)
    {
        var acc = BddManager.True;
        _bdd.AddRef(acc);

        if (modSet.Contains(aut.LocationVariable.Index))
        {
            var locId = _compiler.EncodeVarIdentity(aut.LocationVariable);
            ReplaceRef(ref acc, _bdd.And(acc, locId));
            _bdd.DelRef(locId);
        }

        var ownedVars = aut.GetOwnedVariables(eventIndex);
        for (var i = 0; i < ownedVars.Count; i++)
        {
            var dv = ownedVars[i];
            if (!modSet.Contains(dv.Index)) continue;
            var dvId = _compiler.EncodeVarIdentity(dv);
            ReplaceRef(ref acc, _bdd.And(acc, dvId));
            _bdd.DelRef(dvId);
        }

        return acc;
    }

    private int BuildValidPredicate()
    {
        var acc = BddManager.True;
        _bdd.AddRef(acc);
        for (var pos = _bddOrder.Length - 1; pos >= 0; pos--)
        {
            var v = _bddOrder[pos];
            var validV = BuildValidCode(v);
            if (validV != BddManager.True)
            {
                ReplaceRef(ref acc, _bdd.And(validV, acc));
                _bdd.DelRef(validV);
                if (acc == BddManager.False) break;
            }
        }

        return acc;
    }

    private int BuildValidCode(int varIdx)
    {
        var domainSize = _model.Variables[varIdx].DomainSize;
        if (domainSize <= 0) return BddManager.False;
        var bits = _bitCount[varIdx];
        if (bits == 0 || domainSize == (1L << bits)) return BddManager.True;

        var baseVar = _firstVar[varIdx];
        var acc = BddManager.False;
        _bdd.AddRef(acc);
        for (var k = bits - 1; k >= 0; k--)
        {
            var bddVar = baseVar + 2 * k;
            var mBit = ((domainSize >> (bits - 1 - k)) & 1) != 0;
            var notLit = _bdd.NotVar(bddVar);
            var next = mBit ? _bdd.Or(notLit, acc) : _bdd.And(notLit, acc);
            ReplaceRef(ref acc, next);
        }

        return acc;
    }

    private int BuildInitialPredicate(int validPlant)
    {
        var acc = _bdd.AddRef(validPlant);
        if (acc == BddManager.False) return acc;

        var autOrder = CreateAutomatonOrderDescendingByBddPosition();
        for (var i = 0; i < autOrder.Length; i++)
        {
            var initA = _compiler.CompileBool(_model.Automata[autOrder[i]].InitialPredicate);
            if (initA != BddManager.True)
            {
                ReplaceRef(ref acc, _bdd.And(initA, acc));
                _bdd.DelRef(initA);
                if (acc == BddManager.False) return acc;
            }
        }

        for (var i = 0; i < _model.AdditionalInitialPredicates.Count; i++)
        {
            var addInit = _compiler.CompileBool(_model.AdditionalInitialPredicates[i]);
            if (addInit != BddManager.True)
            {
                ReplaceRef(ref acc, _bdd.And(addInit, acc));
                _bdd.DelRef(addInit);
                if (acc == BddManager.False) return acc;
            }
        }

        return acc;
    }

    private int BuildMarkedPredicate(int valid)
    {
        var acc = _bdd.AddRef(valid);
        if (acc == BddManager.False) return acc;

        var autOrder = CreateAutomatonOrderDescendingByBddPosition();
        for (var i = 0; i < autOrder.Length; i++)
        {
            var markedA = _compiler.CompileBool(_model.Automata[autOrder[i]].MarkedPredicate);
            if (markedA != BddManager.True)
            {
                ReplaceRef(ref acc, _bdd.And(markedA, acc));
                _bdd.DelRef(markedA);
                if (acc == BddManager.False) return acc;
            }
        }

        for (var i = 0; i < _model.AdditionalMarkedPredicates.Count; i++)
        {
            var addMarked = _compiler.CompileBool(_model.AdditionalMarkedPredicates[i]);
            if (addMarked != BddManager.True)
            {
                ReplaceRef(ref acc, _bdd.And(addMarked, acc));
                _bdd.DelRef(addMarked);
                if (acc == BddManager.False) return acc;
            }
        }

        return acc;
    }

    private int[] CreateAutomatonOrderDescendingByBddPosition()
    {
        var count = _model.Automata.Count;
        var order = new int[count];
        for (var i = 0; i < count; i++) order[i] = i;
        Array.Sort(order, (a, b) =>
            _varBddPos[_model.Automata[b].LocationVariable.Index]
                .CompareTo(_varBddPos[_model.Automata[a].LocationVariable.Index]));
        return order;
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

    private int ComputeForwardReachable(int initAllowed, int n) =>
        _options.ReachabilityAlgorithm switch
        {
            SymbolicReachabilityAlgorithm.Legacy => ComputeForwardReachableLegacy(initAllowed, n),
            SymbolicReachabilityAlgorithm.Chaining => ComputeForwardReachableChaining(initAllowed, n),
            SymbolicReachabilityAlgorithm.Saturation => ComputeForwardReachableSaturation(initAllowed, n),
            _ => throw new ArgumentOutOfRangeException(
                nameof(_options.ReachabilityAlgorithm),
                _options.ReachabilityAlgorithm,
                "Unsupported reachability algorithm.")
        };

    private int ComputeForwardReachableLegacy(int initAllowed, int n)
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
                if (_model.Events[e].IsControllable)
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

    private int ComputeForwardReachableChaining(int initAllowed, int n)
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
                if (_model.Events[e].IsControllable)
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

    private int ComputeForwardReachableSaturation(int initAllowed, int n)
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

            var useGuard = _model.Events[e].IsControllable;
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

    private int PreImage(int eventIndex, int relation, int stateSet)
    {
        if (relation == BddManager.False || stateSet == BddManager.False)
            return BddManager.False;

        _imageOperations++;
        var renamed = _bdd.AddRef(_bdd.Rename(stateSet, _swapRenamingId[eventIndex]));
        var pre = _bdd.AddRef(_bdd.AndExists(relation, renamed, _nextCube[eventIndex]));
        _bdd.DelRef(renamed);
        return pre;
    }

    private int Image(int eventIndex, int relation, int stateSet)
    {
        if (relation == BddManager.False || stateSet == BddManager.False)
            return BddManager.False;

        _imageOperations++;
        var imgNext = _bdd.AddRef(_bdd.AndExists(relation, stateSet, _curCube[eventIndex]));
        var img = _bdd.AddRef(_bdd.Rename(imgNext, _swapRenamingId[eventIndex]));
        _bdd.DelRef(imgNext);
        return img;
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

    private static int ComputeBitCount(int domainSize)
    {
        if (domainSize <= 1) return 0;
        var bits = 0;
        long cap = 1;
        while (cap < domainSize)
        {
            cap <<= 1;
            bits++;
        }

        return bits;
    }

    private static int[] ToSortedArray(HashSet<int> set)
    {
        if (set.Count == 0) return Array.Empty<int>();
        var arr = new int[set.Count];
        set.CopyTo(arr);
        Array.Sort(arr);
        return arr;
    }

    private static int[] ComputeEdgeOrder(IReadOnlyList<CifEvent> events, SymbolicEdgeOrder orderKind, int randomSeed)
    {
        var count = events.Count;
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

    private static void SortEventsOrdinal(int[] order, IReadOnlyList<CifEvent> events)
    {
        Array.Sort(order, (a, b) =>
        {
            var cmp = StringComparer.Ordinal.Compare(events[a].Name, events[b].Name);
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
        int[][] eventVars,
        int[] bitCount,
        int[] firstVar,
        int totalVars)
    {
        var topLevel = totalVars;
        var involved = eventVars[eventIndex];
        for (var i = 0; i < involved.Length; i++)
        {
            var v = involved[i];
            if (bitCount[v] == 0) continue;
            var level = firstVar[v];
            if (level < topLevel) topLevel = level;
        }

        return topLevel;
    }

    private static int[] ComputeSaturationEdgeOrder(
        int[] baseEdgeOrder,
        int[][] eventVars,
        int[] bitCount,
        int[] firstVar,
        int totalVars)
    {
        var count = baseEdgeOrder.Length;
        var sorted = new int[count];
        if (count == 0) return sorted;

        var topLevels = new int[eventVars.Length];
        var baseRank = new int[eventVars.Length];
        for (var i = 0; i < count; i++)
        {
            var e = baseEdgeOrder[i];
            sorted[i] = e;
            baseRank[e] = i;
            topLevels[e] = ComputeEventTopLevel(e, eventVars, bitCount, firstVar, totalVars);
        }

        Array.Sort(sorted, (a, b) =>
        {
            var cmp = topLevels[b].CompareTo(topLevels[a]);
            return cmp != 0 ? cmp : baseRank[a].CompareTo(baseRank[b]);
        });

        return sorted;
    }
}
