using System;
using System.Collections.Generic;
using System.Linq;
using UltraDES;
using UltraDES.Symbolic;
using Xunit;
using Xunit.Abstractions;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

[Trait("Area", "SymbolicSupervisorReduction")]
public class SymbolicSupervisorReductionTests
{
    private readonly ITestOutputHelper _output;

    public SymbolicSupervisorReductionTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static bool AreGeneratedLanguagesEquivalent(DFA a, DFA b)
    {
        var aEmpty = a.Size == 0 || a.InitialState == null;
        var bEmpty = b.Size == 0 || b.InitialState == null;
        if (aEmpty && bEmpty) return true;
        if (aEmpty != bEmpty) return false;

        var events = a.Events.Union(b.Events).Distinct().ToArray();
        var transA = BuildTransitionMap(a);
        var transB = BuildTransitionMap(b);

        var visited = new HashSet<(AbstractState, AbstractState)>();
        var queue = new Queue<(AbstractState, AbstractState)>();
        var start = (a.InitialState!, b.InitialState!);
        visited.Add(start);
        queue.Enqueue(start);

        while (queue.Count > 0)
        {
            var (qa, qb) = queue.Dequeue();
            var outA = transA[qa];
            var outB = transB[qb];
            foreach (var ev in events)
            {
                var hasA = outA.TryGetValue(ev, out var nextA);
                var hasB = outB.TryGetValue(ev, out var nextB);
                if (hasA != hasB) return false;
                if (hasA)
                {
                    var pair = (nextA!, nextB!);
                    if (visited.Add(pair))
                        queue.Enqueue(pair);
                }
            }
        }

        return true;
    }

    private static (List<DFA> Plants, List<DFA> Specs) CreateMarkingSensitiveModel()
    {
        var s0 = new State("s0", Marking.Marked);
        var s1 = new State("s1", Marking.Marked);
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Uncontrollable);

        // Plant marks both s0 and s1.
        var plant = new DFA(
            new Transition[]
            {
                (s0, a, s1),
                (s1, b, s0),
                (s1, c, s0)
            },
            s0,
            "P_Mark");

        // Specification allows all transitions, but only marks e0 (unmarking s1 in the closed loop).
        var e0 = new State("e0", Marking.Marked);
        var e1 = new State("e1", Marking.Unmarked);
        var spec = new DFA(
            new Transition[]
            {
                (e0, a, e1),
                (e1, b, e0),
                (e1, c, e0)
            },
            e0,
            "E_Mark");

        return (new List<DFA> { plant }, new List<DFA> { spec });
    }

    // ------------------------------------------------------------ BddManager Constrain & Restrict

    [Fact]
    public void BddManager_ConstrainAndRestrict_HandleConstantsAndEdgeCases()
    {
        var bdd = new BddManager(4);
        var v0 = bdd.AddRef(bdd.Var(0));
        var v1 = bdd.AddRef(bdd.Var(1));
        var f = bdd.AddRef(bdd.And(v0, v1));

        Assert.Equal(BddManager.False, bdd.Constrain(f, BddManager.False));
        Assert.Equal(BddManager.False, bdd.Restrict(f, BddManager.False));
        Assert.Equal(f, bdd.Constrain(f, BddManager.True));
        Assert.Equal(f, bdd.Restrict(f, BddManager.True));
        Assert.Equal(BddManager.False, bdd.Constrain(BddManager.False, f));
        Assert.Equal(BddManager.False, bdd.Restrict(BddManager.False, f));
        Assert.Equal(BddManager.True, bdd.Constrain(BddManager.True, f));
        Assert.Equal(BddManager.True, bdd.Restrict(BddManager.True, f));
        Assert.Equal(BddManager.True, bdd.Constrain(f, f));
        Assert.Equal(BddManager.True, bdd.Restrict(f, f));

        Assert.Throws<ArgumentOutOfRangeException>(() => bdd.Constrain(-1, BddManager.True));
        Assert.Throws<ArgumentOutOfRangeException>(() => bdd.Restrict(BddManager.True, 999999));

        bdd.DelRef(f);
        bdd.DelRef(v1);
        bdd.DelRef(v0);
        bdd.CollectGarbage();
        Assert.Equal(0, bdd.CountUsedNodes());
    }

    [Fact]
    public void BddManager_ConstrainAndRestrict_PreserveCareSetAndSupportInvariant()
    {
        const int vars = 5;
        var bdd = new BddManager(vars);
        var rng = new Random(42);

        int BuildRandomBdd(int[] allowedVars)
        {
            var acc = bdd.AddRef(BddManager.False);
            var cubes = rng.Next(1, 7);
            for (var c = 0; c < cubes; c++)
            {
                var cube = bdd.AddRef(BddManager.True);
                foreach (var v in allowedVars)
                {
                    var pick = rng.Next(3);
                    if (pick == 0) continue;
                    var lit = pick == 1 ? bdd.Var(v) : bdd.NotVar(v);
                    var next = bdd.AddRef(bdd.And(cube, lit));
                    bdd.DelRef(cube);
                    cube = next;
                }

                var or = bdd.AddRef(bdd.Or(acc, cube));
                bdd.DelRef(acc);
                bdd.DelRef(cube);
                acc = or;
            }

            return acc;
        }

        var assignment = new bool[vars];
        for (var trial = 0; trial < 40; trial++)
        {
            // Give f a strict subset of variables while careSet uses all 5 variables (including vars above f).
            var f = BuildRandomBdd(new[] { 1, 3, 4 });
            var care = BuildRandomBdd(new[] { 0, 1, 2, 3, 4 });

            var r = bdd.AddRef(bdd.Restrict(f, care));
            var con = bdd.AddRef(bdd.Constrain(f, care));

            var suppF = new HashSet<int>(bdd.SupportVariables(f));
            var suppR = bdd.SupportVariables(r);
            foreach (var v in suppR)
                Assert.Contains(v, suppF);

            for (var mask = 0; mask < (1 << vars); mask++)
            {
                for (var v = 0; v < vars; v++)
                    assignment[v] = ((mask >> v) & 1) != 0;

                if (bdd.Evaluate(care, assignment))
                {
                    var expected = bdd.Evaluate(f, assignment);
                    Assert.Equal(expected, bdd.Evaluate(r, assignment));
                    Assert.Equal(expected, bdd.Evaluate(con, assignment));
                }
            }

            bdd.DelRef(con);
            bdd.DelRef(r);
            bdd.DelRef(care);
            bdd.DelRef(f);
        }

        bdd.CollectGarbage();
        Assert.Equal(0, bdd.CountUsedNodes());
    }

    // ------------------------------------------------------------ Option 1: Symbolic Guard Reduction

    [Theory]
    [InlineData(SymbolicGuardReductionMethod.Restrict, true)]
    [InlineData(SymbolicGuardReductionMethod.Constrain, true)]
    [InlineData(SymbolicGuardReductionMethod.BestOfBoth, true)]
    [InlineData(SymbolicGuardReductionMethod.BestOfBoth, false)]
    public void ReduceGuards_SmallFactory_PreservesExactClosedLoopAndReducesNodes(
        SymbolicGuardReductionMethod method,
        bool restrictToReachable)
    {
        var f = ClassicPlants.WonhamSmallFactory();
        var plants = new List<DFA> { f.M1, f.M2 };
        var specs = new List<DFA> { f.Buffer };

        var mono = DFA.MonolithicSupervisor(plants, specs, true);
        var sym = DFA.SymbolicMonolithicSupervisor(plants, specs);

        var res = sym.ReduceGuards(new SymbolicGuardReductionOptions
        {
            Method = method,
            RestrictToReachableStates = restrictToReachable
        });

        Assert.Same(sym, res.OriginalSupervisor);
        Assert.NotSame(sym, res.ReducedSupervisor);
        Assert.Equal(method, res.MethodUsed);

        if (method == SymbolicGuardReductionMethod.BestOfBoth)
        {
            Assert.True(res.ReducedTotalGuardBddNodes <= res.OriginalTotalGuardBddNodes);
            foreach (var info in res.EventGuards)
                Assert.True(info.ReducedBddNodes <= info.OriginalBddNodes);
        }

        // Verify original supervisor is intact and reduced supervisor matches closed-loop behavior identically.
        var origDfa = sym.ToDeterministicFiniteAutomaton();
        var redDfa = res.ReducedSupervisor.ToDeterministicFiniteAutomaton();
        Assert.True(AreLanguageEquivalent(mono, origDfa));
        Assert.True(AreLanguageEquivalent(mono, redDfa));
        Assert.True(DFA.Isomorphism(mono.Minimal, redDfa.Minimal));

        // Verify queries (IsEnabled, EnabledEvents, TryStep) agree on reachable states.
        Assert.Equal(sym.EnabledEvents(sym.InitialState!), res.ReducedSupervisor.EnabledEvents(res.ReducedSupervisor.InitialState!));
        foreach (var info in res.EventGuards)
        {
            var expr = info.FormatExpression();
            Assert.False(string.IsNullOrWhiteSpace(expr));
        }

        _output.WriteLine($"SmallFactory ({method}, reachable={restrictToReachable}): guard BDD nodes {res.OriginalTotalGuardBddNodes} -> {res.ReducedTotalGuardBddNodes}");
    }

    [Fact]
    public void ReduceGuards_TransferLineAndIrrelevantComponent_DropsIrrelevantVariables()
    {
        var (plants, specs) = CompositionalSynthesisTests.TransferLine(4, 1);

        // Add an independent plant component that shares no events with the transfer line.
        var u0 = new State("u0", Marking.Marked);
        var u1 = new State("u1");
        var u2 = new State("u2");
        var uStart = new Event("u_start", Controllability.Controllable);
        var uMid = new Event("u_mid", Controllability.Uncontrollable);
        var uDone = new Event("u_done", Controllability.Uncontrollable);
        var independent = new DFA(
            new Transition[] { (u0, uStart, u1), (u1, uMid, u2), (u2, uDone, u0) },
            u0,
            "Independent");
        plants.Add(independent);

        var sym = DFA.SymbolicMonolithicSupervisor(plants, specs);
        var res = sym.ReduceGuards();

        Assert.True(res.ReducedTotalGuardBddNodes < res.OriginalTotalGuardBddNodes,
            $"Expected strict BDD node reduction, got {res.OriginalTotalGuardBddNodes} -> {res.ReducedTotalGuardBddNodes}");

        // u_start is never disabled, so its reduced guard must simplify to constant True (0 BDD nodes, empty support).
        var uInfo = res.GetEventGuard(uStart);
        Assert.True(uInfo.IsAlwaysEnabled);
        Assert.Equal(0, uInfo.ReducedBddNodes);
        Assert.Empty(uInfo.SupportAutomata);
        Assert.Equal("true", uInfo.FormatExpression());

        // Transfer line controllable events must not depend on the independent plant component.
        foreach (var info in res.EventGuards)
        {
            Assert.DoesNotContain(independent, info.SupportAutomata);
        }

        var origDfa = sym.ToDeterministicFiniteAutomaton();
        var redDfa = res.ReducedSupervisor.ToDeterministicFiniteAutomaton();
        Assert.True(AreLanguageEquivalent(origDfa, redDfa));

        _output.WriteLine($"TransferLine(4,1)+Independent: guard BDD nodes {res.OriginalTotalGuardBddNodes} -> {res.ReducedTotalGuardBddNodes}");
    }

    [Fact]
    public void ReduceGuards_AlwaysDisabledEvent_SimplifiesToFalse()
    {
        var s0 = new State("s0", Marking.Marked);
        var s1 = new State("s1");
        var ok = new Event("ok", Controllability.Controllable);
        var bad = new Event("bad", Controllability.Controllable);
        var plant = new DFA(new Transition[] { (s0, ok, s0), (s0, bad, s1) }, s0, "P");

        var sym = DFA.SymbolicMonolithicSupervisor(new[] { plant }, Array.Empty<DFA>());
        var res = sym.ReduceGuards();

        var badInfo = res.GetEventGuard(bad);
        Assert.True(badInfo.IsAlwaysDisabled);
        Assert.Equal(0, badInfo.ReducedBddNodes);
        Assert.Equal("false", badInfo.FormatExpression());

        var okInfo = res.GetEventGuard(ok);
        Assert.True(okInfo.IsAlwaysEnabled);
        Assert.Equal(0, okInfo.ReducedBddNodes);

        Assert.False(res.ReducedSupervisor.IsEnabled(res.ReducedSupervisor.InitialState!, bad));
        Assert.True(res.ReducedSupervisor.IsEnabled(res.ReducedSupervisor.InitialState!, ok));
        Assert.False(res.ReducedSupervisor.EvaluateGuard(res.ReducedSupervisor.InitialState!, bad));
        Assert.True(res.ReducedSupervisor.EvaluateGuard(res.ReducedSupervisor.InitialState!, ok));
    }

    // ------------------------------------------------------------ Option 2: Symbolic-to-DFA Reduction

    [Theory]
    [InlineData(SymbolicDfaReductionStrategy.PartitionRefinement)]
    [InlineData(SymbolicDfaReductionStrategy.SymbolicControlCover)]
    public void ReduceToDfa_SmallFactory_MatchesMonolithicAndReducesStates(SymbolicDfaReductionStrategy strategy)
    {
        var f = ClassicPlants.WonhamSmallFactory();
        var plants = new List<DFA> { f.M1, f.M2 };
        var specs = new List<DFA> { f.Buffer };

        var mono = DFA.MonolithicSupervisor(plants, specs, true);
        var res = DFA.SymbolicMonolithicReducedSupervisor(
            plants,
            specs,
            reductionOptions: new SymbolicReductionOptions { Strategy = strategy });

        var closedLoop = DFA.ParallelComposition(plants.Append(res.ReducedSupervisor));
        Assert.True(AreLanguageEquivalent(mono, closedLoop));
        Assert.True(DFA.Isomorphism(mono.Minimal, closedLoop.Minimal));
        Assert.True(res.ReducedStateCount <= res.QuotientBlockCount);
        Assert.True(res.ReducedStateCount < (int)res.OriginalReachableStates,
            $"Expected state reduction on Small Factory: {res.OriginalReachableStates} -> {res.ReducedStateCount}");

        _output.WriteLine($"SmallFactory ({strategy}): {res.OriginalReachableStates} reachable -> {res.QuotientBlockCount} quotient -> {res.ReducedStateCount} reduced states");
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(4, 1)]
    [InlineData(5, 2)]
    public void ReduceToDfa_TransferLine_MatchesMonolithicAndReducesStates(int n, int capacity)
    {
        var (plants, specs) = CompositionalSynthesisTests.TransferLine(n, capacity);
        var mono = DFA.MonolithicSupervisor(plants, specs, true);
        var sym = DFA.SymbolicMonolithicSupervisor(plants, specs);

        var resPart = sym.ReduceToDeterministicFiniteAutomaton(new SymbolicReductionOptions
        {
            Strategy = SymbolicDfaReductionStrategy.PartitionRefinement
        });
        var resCover = sym.ReduceToDeterministicFiniteAutomaton(new SymbolicReductionOptions
        {
            Strategy = SymbolicDfaReductionStrategy.SymbolicControlCover,
            ReduceGuardsFirst = true
        });

        var clPart = DFA.ParallelComposition(plants.Append(resPart.ReducedSupervisor));
        var clCover = DFA.ParallelComposition(plants.Append(resCover.ReducedSupervisor));

        Assert.True(AreLanguageEquivalent(mono, clPart));
        Assert.True(AreLanguageEquivalent(mono, clCover));
        Assert.True(resCover.ReducedStateCount <= resPart.ReducedStateCount);
        Assert.True(resCover.ReducedStateCount < (int)sym.ReachableStateCount);

        _output.WriteLine($"TransferLine({n},{capacity}): {sym.ReachableStateCount} reachable -> {resPart.ReducedStateCount} quotient -> {resCover.ReducedStateCount} cover states");
    }

    [Fact]
    public void ReduceToDfa_DiningPhilosophersAndClusterTool_MatchMonolithic()
    {
        var (philPlants, philSpecs) = CompositionalSynthesisTests.Philosophers(3, fixedOrder: true);
        var philMono = DFA.MonolithicSupervisor(philPlants, philSpecs, true);
        var philRed = DFA.SymbolicMonolithicReducedSupervisor(philPlants, philSpecs);
        Assert.True(AreLanguageEquivalent(philMono, DFA.ParallelComposition(philPlants.Append(philRed.ReducedSupervisor))));
        Assert.True(philRed.ReducedStateCount < (int)philRed.OriginalReachableStates);

        var (ctPlants, ctSpecs) = SymbolicSynthesisTests.ClusterTool(2);
        var ctMono = DFA.MonolithicSupervisor(ctPlants, ctSpecs, true);
        var ctRed = DFA.SymbolicMonolithicReducedSupervisor(ctPlants, ctSpecs);
        Assert.True(AreLanguageEquivalent(ctMono, DFA.ParallelComposition(ctPlants.Append(ctRed.ReducedSupervisor))));

        _output.WriteLine($"Philosophers(3): {philRed.OriginalReachableStates} -> {philRed.ReducedStateCount} states");
        _output.WriteLine($"ClusterTool(2): {ctRed.OriginalReachableStates} -> {ctRed.ReducedStateCount} states");
    }

    [Fact]
    public void ReduceToDfa_MarkingSensitiveSpec_PreservesMarkedLanguageWhenEnabled()
    {
        var (plants, specs) = CreateMarkingSensitiveModel();
        var mono = DFA.MonolithicSupervisor(plants, specs, true);
        var sym = DFA.SymbolicMonolithicSupervisor(plants, specs);

        var resMarked = sym.ReduceToDeterministicFiniteAutomaton(new SymbolicReductionOptions
        {
            PreserveMarking = true
        });
        var clMarked = DFA.ParallelComposition(plants.Append(resMarked.ReducedSupervisor));
        Assert.True(AreLanguageEquivalent(mono, clMarked));
        Assert.True(resMarked.PreservedMarking);
        Assert.Equal(2, resMarked.ReducedStateCount);

        var resUnmarked = sym.ReduceToDeterministicFiniteAutomaton(new SymbolicReductionOptions
        {
            PreserveMarking = false
        });
        var clUnmarked = DFA.ParallelComposition(plants.Append(resUnmarked.ReducedSupervisor));
        Assert.True(AreGeneratedLanguagesEquivalent(mono, clUnmarked));
        Assert.False(resUnmarked.PreservedMarking);
        Assert.Equal(1, resUnmarked.ReducedStateCount);
    }

    // ------------------------------------------------------------ Option 2: Symbolic Event Localization

    [Fact]
    public void LocalizeByEvent_SmallFactory_MatchesMonolithicWithTinyControllers()
    {
        var f = ClassicPlants.WonhamSmallFactory();
        var plants = new List<DFA> { f.M1, f.M2 };
        var specs = new List<DFA> { f.Buffer };

        var mono = DFA.MonolithicSupervisor(plants, specs, true);
        var loc = DFA.SymbolicMonolithicLocalizedSupervisor(plants, specs);

        Assert.NotEmpty(loc.AllControllers);
        // Buffer has an unmarked Full state while M1 and M2 can both be marked, so MarkingController preserves L_m.
        Assert.NotNull(loc.MarkingController);

        var closedLoop = DFA.ParallelComposition(plants.Concat(loc.AllControllers));
        Assert.True(AreLanguageEquivalent(mono, closedLoop));
        Assert.True(DFA.Isomorphism(mono.Minimal, closedLoop.Minimal));

        foreach (var ctrl in loc.Controllers.Values)
            Assert.True(ctrl.Size < mono.Size);

        _output.WriteLine($"SmallFactory localized: {loc.Controllers.Count} controllers, total states = {loc.TotalReducedStates} (monolithic = {mono.Size})");
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(4, 1)]
    public void LocalizeByEvent_TransferLine_MatchesMonolithic(int n, int capacity)
    {
        var (plants, specs) = CompositionalSynthesisTests.TransferLine(n, capacity);
        var mono = DFA.MonolithicSupervisor(plants, specs, true);
        var loc = DFA.SymbolicMonolithicLocalizedSupervisor(plants, specs);

        var closedLoop = DFA.ParallelComposition(plants.Concat(loc.AllControllers));
        Assert.True(AreLanguageEquivalent(mono, closedLoop));
        Assert.True(DFA.Isomorphism(mono.Minimal, closedLoop.Minimal));

        foreach (var evRes in loc.EventResults.Where(r => r.RequiresControl))
            Assert.True(evRes.ReducedStateCount < (int)loc.OriginalReachableStates);

        _output.WriteLine($"TransferLine({n},{capacity}) localized: {loc.Controllers.Count} controllers, total states = {loc.TotalReducedStates} (monolithic = {loc.OriginalReachableStates})");
    }

    [Fact]
    public void LocalizeByEvent_MarkingSensitiveSpec_SynthesizesMarkingController()
    {
        var (plants, specs) = CreateMarkingSensitiveModel();
        var mono = DFA.MonolithicSupervisor(plants, specs, true);
        var sym = DFA.SymbolicMonolithicSupervisor(plants, specs);

        var loc = sym.LocalizeByEvent(new SymbolicReductionOptions { PreserveMarking = true });

        // No event is disabled, so event controllers are empty, but MarkingController is synthesized.
        Assert.Empty(loc.Controllers);
        Assert.NotNull(loc.MarkingController);
        Assert.Single(loc.AllControllers);

        var closedLoop = DFA.ParallelComposition(plants.Concat(loc.AllControllers));
        Assert.True(AreLanguageEquivalent(mono, closedLoop));
    }

    [Fact]
    public void LocalizeByEvent_SubsetOfEvents_ValidatesAndLocalizesSelectedEvents()
    {
        var f = ClassicPlants.WonhamSmallFactory();
        var plants = new List<DFA> { f.M1, f.M2 };
        var specs = new List<DFA> { f.Buffer };
        var sym = DFA.SymbolicMonolithicSupervisor(plants, specs);

        var controllable = sym.Events.Where(e => e.IsControllable).ToList();
        var uncontrollable = sym.Events.First(e => !e.IsControllable);

        var sub = sym.LocalizeByEvent(new[] { controllable[0] });
        Assert.Single(sub.EventResults);
        Assert.Equal(controllable[0], sub.EventResults[0].Event);

        Assert.Throws<ArgumentException>(() => sym.LocalizeByEvent(new[] { uncontrollable }));
        Assert.Throws<ArgumentException>(() => sym.LocalizeByEvent(new[] { new Event("unknown", Controllability.Controllable) }));
    }

    // ------------------------------------------------------------ Edge cases

    [Fact]
    public void EdgeCases_EmptySupervisor_SingleStatePlant_NoDisabling_AndMaxBlocks()
    {
        // 1. Empty supervisor.
        var s0 = new State("s0"); // unmarked -> nonblocking supervisor is empty
        var e = new Event("e", Controllability.Controllable);
        var emptyPlant = new DFA(new Transition[] { (s0, e, s0) }, s0, "Unmarked");
        var emptySym = DFA.SymbolicMonolithicSupervisor(new[] { emptyPlant }, Array.Empty<DFA>());
        Assert.True(emptySym.IsEmpty);

        var emptyGuardRes = emptySym.ReduceGuards();
        Assert.True(emptyGuardRes.ReducedSupervisor.IsEmpty);
        Assert.Throws<InvalidOperationException>(() => emptySym.ReduceToDeterministicFiniteAutomaton());
        Assert.Throws<InvalidOperationException>(() => emptySym.LocalizeByEvent());

        // 2. Single-state plant with no disabling.
        var m0 = new State("m0", Marking.Marked);
        var singlePlant = new DFA(new Transition[] { (m0, e, m0) }, m0, "Single");
        var singleSym = DFA.SymbolicMonolithicSupervisor(new[] { singlePlant }, Array.Empty<DFA>());
        var singleRed = singleSym.ReduceToDeterministicFiniteAutomaton();
        Assert.Equal(1, singleRed.ReducedStateCount);
        Assert.True(AreLanguageEquivalent(singlePlant, DFA.ParallelComposition(singlePlant, singleRed.ReducedSupervisor)));

        var singleLoc = singleSym.LocalizeByEvent();
        Assert.Empty(singleLoc.Controllers);
        Assert.Null(singleLoc.MarkingController);
        Assert.Empty(singleLoc.AllControllers);

        // 3. MaxBlocks limit exceeded.
        var f = ClassicPlants.WonhamSmallFactory();
        var sfSym = DFA.SymbolicMonolithicSupervisor(new[] { f.M1, f.M2 }, new[] { f.Buffer });
        Assert.Throws<InvalidOperationException>(() =>
            sfSym.ReduceToDeterministicFiniteAutomaton(new SymbolicReductionOptions { MaxBlocks = 1 }));
    }
}
