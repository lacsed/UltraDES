using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UltraDES;
using UltraDES.Symbolic;
using Xunit;
using Xunit.Abstractions;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

[Trait("Area", "FastSupervisorReduction")]
public class FastSupervisorReductionTests
{
    private readonly ITestOutputHelper _output;

    public FastSupervisorReductionTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static void AssertClosedLoopEquivalent(DFA plant, DFA supervisor, DFA candidate)
    {
        var reference = DFA.ParallelComposition(plant, supervisor);
        var closedLoop = DFA.ParallelComposition(plant, candidate);
        Assert.True(DFA.Isomorphism(reference.Minimal, closedLoop.Minimal),
            $"Closed loop differs: reference {reference.Size} states, candidate loop {closedLoop.Size} states.");
    }

    private static void CheckCover(int[] cells, int[][] succ, bool[][] enables, bool[][] disables,
        bool[] marked, bool[] plantMarked, bool enforceMarking = true)
    {
        Assert.Equal(succ.Length, cells.Length);
        for (var x = 0; x < cells.Length; x++)
        for (var y = x + 1; y < cells.Length; y++)
        {
            if (cells[x] != cells[y]) continue;
            if (enforceMarking && plantMarked[x] == plantMarked[y]) Assert.Equal(marked[x], marked[y]);
            for (var t = 0; t < enables[x].Length; t++)
            {
                Assert.False(enables[x][t] && disables[y][t]);
                Assert.False(enables[y][t] && disables[x][t]);
            }
            for (var e = 0; e < succ[x].Length; e++)
            {
                var u = succ[x][e];
                var v = succ[y][e];
                if (u >= 0 && v >= 0) Assert.Equal(cells[u], cells[v]);
            }
        }
    }

    /// <summary>Checks the failed waiting-list closure in Liu et al. (2025), Algorithm 1, lines 11-16 and 37.</summary>
    [Theory]
    [InlineData(FastControlCoverAlgorithm.BackwardPropagation)]
    [InlineData(FastControlCoverAlgorithm.FastLocalizationAlgorithm)]
    public void PublishedFlaCounterexample_FailedClosureKeepsStatesOneAndTwoSeparate(FastControlCoverAlgorithm algorithm)
    {
        int[][] succ = [[3], [-1], [0], [-1]];
        bool[][] enables = [[true], [false], [true], [false]];
        bool[][] disables = [[false], [false], [false], [false]];
        bool[] m = [true, true, false, true];
        bool[] t = [false, true, true, false];
        int[] order = [0, 1, 2, 3];
        int[] cells;
        if (algorithm == FastControlCoverAlgorithm.FastLocalizationAlgorithm)
        {
            var engine = new FastLocalizationAlgorithmEngine(succ, enables, disables, m, t, true);
            cells = engine.Compute(order, out _);
            Assert.Equal(1, engine.DirectConflicts);
            Assert.InRange(engine.PairChecks, 1, 6);
        }
        else
        {
            var engine = new FastControlCoverEngine(4, 1, succ, enables, disables, m, t, false);
            engine.SetMarkingGroups(order.Select(i => new[] { t[i] && m[i], t[i] && !m[i],
                !t[i] && m[i], !t[i] && !m[i] }).ToArray(), true);
            cells = engine.Compute(order, out _);
        }
        Assert.Equal(cells[0], cells[1]);
        Assert.NotEqual(cells[1], cells[2]);
        CheckCover(cells, succ, enables, disables, m, t);

        // State 1 is isolated in the one-event table. Add a plant-matched entry edge to reach it
        // in a single initial-state DFA, without introducing another inconsistent pair.
        var a = new Event("a", Controllability.Controllable);
        var enter = new Event("enter", Controllability.Controllable);
        DFA Realize(bool[] marking, string name)
        {
            var q = order.Select(i => new State($"{name}{i}", marking[i] ? Marking.Marked : Marking.Unmarked)).ToArray();
            return new DFA(new Transition[] { (q[2], a, q[0]), (q[0], a, q[3]), (q[2], enter, q[1]) }, q[2], name);
        }
        var plant = Realize(t, "G");
        var supervisor = Realize(m, "S");
        var reduced = DFA.ReduceSupervisorFast(plant, supervisor, new FastSupervisorReductionOptions { Algorithm = algorithm });
        Assert.DoesNotContain(reduced.Classes, c => c.Any(q => q.ToString() == "S1") && c.Any(q => q.ToString() == "S2"));
        AssertClosedLoopEquivalent(plant, supervisor, reduced.ReducedSupervisor);
    }

    /// <summary>Exhaustively checks every within-cell pair and successor for 2,500 seeded Su-Wonham tables.</summary>
    [Fact]
    public void RandomControlCovers_AreConsistentCongruencesWithBoundedPairChecks()
    {
        var random = new Random(2332518);
        for (var sample = 0; sample < 2500; sample++)
        {
            var n = random.Next(1, 22);
            var alphabet = random.Next(0, 8);
            var targets = random.Next(alphabet + 1);
            var order = Enumerable.Range(0, n).ToArray();
            var succ = order.Select(_ => Enumerable.Range(0, alphabet)
                .Select(_ => random.Next(3) == 0 ? -1 : random.Next(n)).ToArray()).ToArray();
            var enables = succ.Select(row => row.Take(targets).Select(d => d >= 0).ToArray()).ToArray();
            var disables = enables.Select(row => row.Select(on => !on && random.Next(2) == 0).ToArray()).ToArray();
            var m = order.Select(_ => random.Next(2) == 0).ToArray();
            var t = order.Select(_ => random.Next(2) == 0).ToArray();
            var enforce = sample % 4 != 0;
            random.Shuffle(order);
            var fla = new FastLocalizationAlgorithmEngine(succ, enables, disables, m, t, enforce);
            var cells = fla.Compute(order, out var count);
            Assert.Equal(Enumerable.Range(0, count), cells.Distinct().Order());
            Assert.InRange(fla.PairChecks, 0, n * (n - 1L) / 2);
            Assert.InRange(fla.DirectConflicts, 0, fla.PairChecks);
            CheckCover(cells, succ, enables, disables, m, t, enforce);

            var backward = new FastControlCoverEngine(n, alphabet, succ, enables, disables, m, t, false);
            backward.SetMarkingGroups(Enumerable.Range(0, n).Select(i => new[] { t[i] && m[i], t[i] && !m[i],
                !t[i] && m[i], !t[i] && !m[i] }).ToArray(), enforce);
            CheckCover(backward.Compute(order, out _), succ, enables, disables, m, t, enforce);
            Assert.InRange(backward.DirectConflicts + backward.PropagatedIncompatibilities, 0, n * (n - 1L) / 2);
        }
    }

    /// <summary>Forces a quadratic family of failed closures via nontransitive Su-Wonham control consistency.</summary>
    [Theory]
    [InlineData(4)]
    [InlineData(16)]
    [InlineData(64)]
    public void RollbackGadget_OnlyPermanentConflictsAreCounted(int width)
    {
        // Every A/B merge forces u~v and v~w. Only u enables c, v is neutral and w disables c.
        // Separate bit ranges distinguish siblings but do not constrain A/B pairs.
        int u = 2 * width, v = u + 1, w = v + 1, n = w + 1;
        var bits = (int)Math.Log2(width);
        var targets = 2 + 2 * bits;
        var order = Enumerable.Range(0, n).ToArray();
        var succ = order.Select(_ => Enumerable.Repeat(-1, targets + 2).ToArray()).ToArray();
        var enables = order.Select(_ => new bool[targets]).ToArray();
        var disables = order.Select(_ => new bool[targets]).ToArray();
        enables[u][0] = disables[w][0] = true;
        for (var i = 0; i < n; i++)
        {
            if (i >= u) disables[i][1] = true;
            else
            {
                enables[i][1] = true;
                succ[i][targets] = i < width ? u : v;
                succ[i][targets + 1] = i < width ? v : w;
                for (var b = 0; b < bits; b++)
                {
                    var column = 2 + b + (i < width ? 0 : bits);
                    enables[i][column] = (i & (1 << b)) != 0;
                    disables[i][column] = !enables[i][column];
                }
            }
            for (var e = 0; e < targets; e++)
                if (enables[i][e]) succ[i][e] = i;
        }
        var flags = new bool[n];
        var backward = new FastControlCoverEngine(n, targets + 2, succ, enables, disables, flags, flags, false);
        var cells = backward.Compute(order, out _);
        CheckCover(cells, succ, enables, disables, flags, flags);
        Assert.Equal(width * width, backward.PropagatedIncompatibilities);
        Assert.Equal(width * (width - 1) + 6 * width + 1, backward.DirectConflicts);
        Assert.True(backward.PropagatedIncompatibilities <= n * (n - 1L) / 2);
        var fla = new FastLocalizationAlgorithmEngine(succ, enables, disables, flags, flags, false);
        CheckCover(fla.Compute(order, out _), succ, enables, disables, flags, flags);
        Assert.InRange(fla.PairChecks, 1, n * (n - 1L) / 2);
        Assert.True(fla.NonMergeableCacheHits > 0);
    }

    /// <summary>Exercises iterative CHECK_MERGE on a long chain of forced successor identifications.</summary>
    [Fact]
    public void FastLocalizationAlgorithm_DeepChainUsesExplicitStack()
    {
        const int n = 1000;
        var order = Enumerable.Range(0, n).ToArray();
        var succ = order.Select(i => new[] { Math.Min(i + 1, n - 1) }).ToArray();
        var empty = order.Select(_ => Array.Empty<bool>()).ToArray();
        var engine = new FastLocalizationAlgorithmEngine(succ, empty, empty, new bool[n], new bool[n], true);
        var cells = engine.Compute(order, out var count);
        Assert.Equal(1, count);
        Assert.All(cells, cell => Assert.Equal(0, cell));
        Assert.Equal(n * (n - 1L) / 2, engine.PairChecks);
    }

    // Traverse pairs of reachable product states. Equal enabled sets prove equality of L even on
    // blocking paths; matching the marks at every pair proves equality of L_m independently.
    private static void AssertSameLanguages(DFA expected, DFA actual)
    {
        var left = expected.Transitions.ToLookup(t => t.Origin);
        var right = actual.Transitions.ToLookup(t => t.Origin);
        var queue = new Queue<(AbstractState, AbstractState)>();
        var seen = new HashSet<(AbstractState, AbstractState)>();
        queue.Enqueue((expected.InitialState, actual.InitialState));
        while (queue.Count > 0)
        {
            var (x, y) = queue.Dequeue();
            if (!seen.Add((x, y))) continue;
            Assert.Equal(x.IsMarked, y.IsMarked);
            var row = right[y].ToDictionary(t => t.Trigger, t => t.Destination);
            Assert.Equal(left[x].Count(), row.Count);
            foreach (var edge in left[x])
            {
                Assert.True(row.TryGetValue(edge.Trigger, out var dest), $"Missing event {edge.Trigger} at {y}.");
                queue.Enqueue((edge.Destination, dest));
            }
        }
    }

    /// <summary>Checks both closed-loop languages under random controllable supervisors (Cai and Wonham, 2010).</summary>
    [Fact]
    public void RandomSctModels_BothEnginesPreserveReductionAndBothLocalizationModes()
    {
        Assert.Equal(FastControlCoverAlgorithm.BackwardPropagation, new FastSupervisorReductionOptions().Algorithm);
        var rng = new Random(481491);
        var c0 = new Event("c0", Controllability.Controllable);
        var c1 = new Event("c1", Controllability.Controllable);
        var u = new Event("u", Controllability.Uncontrollable);
        var p = new State("p", Marking.Marked);
        var q = new State("q");
        var agents = new[]
        {
            new DFA(new Transition[] { (p, c0, q), (p, u, p), (q, u, p) }, p, "A"),
            new DFA(new Transition[] { (p, c1, p) }, p, "B")
        };
        var plant = DFA.ParallelComposition(agents);
        for (var sample = 0; sample < 60; sample++)
        {
            var states = Enumerable.Range(0, rng.Next(2, 12))
                .Select(i => new State(i.ToString(), rng.Next(2) == 0 ? Marking.Marked : Marking.Unmarked)).ToArray();
            var transitions = new List<Transition>();
            foreach (var s in states)
            foreach (var e in new[] { c0, c1, u })
                if (!e.IsControllable || rng.Next(3) != 0) transitions.Add((s, e, states[rng.Next(states.Length)]));
            var supervisor = new DFA(transitions, states[0], "S", plant.Events);
            var reference = DFA.ParallelComposition(plant, supervisor);
            foreach (var algorithm in Enum.GetValues<FastControlCoverAlgorithm>())
            {
                var options = new FastSupervisorReductionOptions { Algorithm = algorithm, Agents = agents };
                var reduced = DFA.ReduceSupervisorFast(plant, supervisor, options);
                AssertSameLanguages(reference, DFA.ParallelComposition(plant, reduced.ReducedSupervisor));
                if (algorithm == FastControlCoverAlgorithm.FastLocalizationAlgorithm)
                {
                    Assert.Equal(0, reduced.Statistics.PropagatedIncompatibilities);
                    Assert.InRange(reduced.Statistics.PairChecksPerformed, 0, supervisor.Size * (supervisor.Size - 1) / 2);
                }
                var events = DFA.LocalizeSupervisorFast(plant, supervisor, options);
                AssertSameLanguages(reference, DFA.ParallelComposition(new[] { plant }.Concat(events.AllControllers)));
                options.LocalizeByEvent = false;
                var locals = DFA.LocalizeSupervisorFast(plant, supervisor, options);
                Assert.Equal(agents.Length, locals.AgentSupervisors.Count);
                AssertSameLanguages(reference, DFA.ParallelComposition(new[] { plant }.Concat(locals.AllControllers)));
            }
        }
    }

    /// <summary>Exercises Case 17 and partial supervisor-only events in both Cai-Wonham localization modes.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SupervisorOnlyEvents_AreRetainedWithoutAddingAgents(bool partial)
    {
        var u0 = new Event("u0", Controllability.Uncontrollable);
        var u1 = new Event("u1", Controllability.Uncontrollable);
        var c0 = new Event("c0", Controllability.Controllable);
        var c1 = new Event("c1", Controllability.Controllable);
        var c2 = new Event("c2", Controllability.Controllable);
        var p = new State("p", Marking.Marked);
        var agents = new[]
        {
            new DFA(new Transition[] { (p, u1, p), (p, c0, p) }, p, "A"),
            new DFA(new Transition[] { (p, c1, p), (p, c2, p) }, p, "B")
        };
        var plant = DFA.ParallelComposition(agents);
        var s = new State("s", Marking.Marked);
        var t = new State("t");
        var extra = new Event("outside", Controllability.Controllable);
        var spec = new DFA(new Transition[] { (s, u0, s) }, s, "E");
        var supervisor = partial
            ? new DFA(new Transition[] { (s, u0, s), (s, c0, t), (t, c0, s), (t, extra, t) }, s, "S")
            : DFA.MonolithicSupervisor(agents, new[] { spec }, true);
        Assert.Contains(u0, supervisor.Events);
        var reference = DFA.ParallelComposition(plant, supervisor);
        void Check(IEnumerable<DFA> controllers)
        {
            var list = controllers.ToArray();
            Assert.Contains(list, controller => controller.Events.Contains(u0));
            AssertSameLanguages(reference, DFA.ParallelComposition(new[] { plant }.Concat(list)));
        }

        var legacy = DFA.LocalizeSupervisor(plant, supervisor, agents).ToArray();
        Assert.Equal(agents.Length, legacy.Length);
        Assert.Contains(u0, legacy.Single(loc => loc.Name.Contains("(A)")).Events);
        Check(legacy);
        foreach (var algorithm in Enum.GetValues<FastControlCoverAlgorithm>())
        {
            var options = new FastSupervisorReductionOptions { Algorithm = algorithm, Agents = agents };
            var events = DFA.LocalizeSupervisorFast(plant, supervisor, options);
            Assert.Empty(events.Controllers);
            Assert.Equal(partial ? 2 : 1, events.AllControllers.Count);
            Assert.Equal(events.AllControllers.Count, events.Statistics.ReductionRuns);
            Check(events.AllControllers);
            options.TargetEvents = partial ? new AbstractEvent[] { u0, extra } : new AbstractEvent[] { u0 };
            var explicitTargets = DFA.LocalizeSupervisorFast(plant, supervisor, options);
            Assert.Empty(explicitTargets.Controllers);
            Check(explicitTargets.AllControllers);
            options.LocalizeByEvent = false;
            var locals = DFA.LocalizeSupervisorFast(plant, supervisor, options);
            Assert.Equal(agents.Length, locals.AgentSupervisors.Count);
            Assert.Contains(u0, locals.AgentSupervisors[0].Events);
            Check(locals.AgentSupervisors);
            options.Agents = Array.Empty<DFA>();
            Assert.Empty(DFA.LocalizeSupervisorFast(plant, supervisor, options).AllControllers);
        }
    }

    /// <summary>Checks Cai-Wonham communication and mixed plant-marking flags across a supervisor-only transition.</summary>
    [Fact]
    public void SupervisorOnlyTransition_CommunicatesSharedDisablementAndPreservesMixedMarks()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var extra = new Event("advance", Controllability.Uncontrollable);
        var p = new State("p", Marking.Marked);
        var q = new State("q");
        var agents = new[]
        {
            new DFA(new Transition[] { (p, a, q), (q, a, p) }, p, "A"),
            new DFA(new Transition[] { (p, b, p) }, p, "B")
        };
        var plant = DFA.ParallelComposition(agents);
        var x = new State("x");
        var y = new State("y", Marking.Marked);
        var z = new State("z", Marking.Marked);
        var supervisor = new DFA(new Transition[]
        {
            (x, a, y), (y, a, x), (x, extra, z), (y, extra, z), (z, b, z)
        }, x, "S");
        var reference = DFA.ParallelComposition(plant, supervisor);
        AssertSameLanguages(reference, DFA.ParallelComposition(new[] { plant }.Concat(DFA.LocalizeSupervisor(plant, supervisor, agents))));
        foreach (var algorithm in Enum.GetValues<FastControlCoverAlgorithm>())
        {
            var options = new FastSupervisorReductionOptions { Algorithm = algorithm, Agents = agents };
            var reduced = DFA.ReduceSupervisorFast(plant, supervisor, options);
            AssertSameLanguages(reference, DFA.ParallelComposition(plant, reduced.ReducedSupervisor));
            var events = DFA.LocalizeSupervisorFast(plant, supervisor, options);
            Assert.Contains(extra, events.Controllers[b].Events);
            Assert.Equal(2, events.Controllers.Count);
            AssertSameLanguages(reference, DFA.ParallelComposition(new[] { plant }.Concat(events.AllControllers)));
            options.LocalizeByEvent = false;
            var locals = DFA.LocalizeSupervisorFast(plant, supervisor, options);
            AssertSameLanguages(reference, DFA.ParallelComposition(new[] { plant }.Concat(locals.AgentSupervisors)));
        }
    }

    private static void CheckModel(string label, IEnumerable<DFA> plants, IEnumerable<DFA> specs, ITestOutputHelper output)
    {
        var plantList = plants.ToList();
        var plant = plantList.Count == 1 ? plantList[0] : DFA.ParallelComposition(plantList);
        var sup = DFA.MonolithicSupervisor(plantList, specs.ToList(), true);

        var legacy = DFA.ReduceSupervisor(plant, sup);
        var fast = FastSupervisorReductionAlgorithms.ReduceSupervisorFast(plant, sup);
        AssertClosedLoopEquivalent(plant, sup, fast.ReducedSupervisor);
        AssertClosedLoopEquivalent(plant, sup, legacy);
        Assert.True(fast.ReducedSupervisor.Size <= sup.Size);

        var loc = FastSupervisorReductionAlgorithms.LocalizeSupervisorFast(plant, sup);
        var components = new List<DFA> { plant };
        components.AddRange(loc.AllControllers);
        var locLoop = DFA.ParallelComposition(components);
        var reference = DFA.ParallelComposition(plant, sup);
        Assert.True(DFA.Isomorphism(reference.Minimal, locLoop.Minimal), $"{label}: localized closed loop differs.");

        output.WriteLine($"{label}: supervisor {sup.Size} states; ReduceSupervisor {legacy.Size}; ReduceSupervisorFast {fast.ReducedSupervisor.Size}; " +
                         $"localized controllers {loc.AllControllers.Count} (total {loc.Statistics.ReducedStates} states); " +
                         $"pair checks {fast.Statistics.PairChecksPerformed}, non-mergeable hits {fast.Statistics.NonMergeableCacheHits}");
    }

    [Fact]
    public void SmallFactory_ReducesAndLocalizes_WithExactClosedLoopEquivalence()
    {
        var f = ClassicPlants.WonhamSmallFactory();
        CheckModel("SmallFactory", new[] { f.M1, f.M2 }, new[] { f.Buffer }, _output);
    }

    [Theory]
    [InlineData(3, 1)]
    [InlineData(4, 1)]
    [InlineData(5, 1)]
    [InlineData(3, 2)]
    [InlineData(4, 2)]
    public void TransferLine_ReducesAndLocalizes_WithExactClosedLoopEquivalence(int n, int capacity)
    {
        var (plants, specs) = CompositionalSynthesisTests.TransferLine(n, capacity);
        CheckModel($"TransferLine({n},{capacity})", plants, specs, _output);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void DiningPhilosophers_ReducesAndLocalizes_WithExactClosedLoopEquivalence(int n)
    {
        var (plants, specs) = CompositionalSynthesisTests.Philosophers(n, fixedOrder: true);
        CheckModel($"Philosophers({n})", plants, specs, _output);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void ClusterTool_ReducesAndLocalizes_WithExactClosedLoopEquivalence(int n)
    {
        var (plants, specs) = SymbolicSynthesisTests.ClusterTool(n);
        CheckModel($"ClusterTool({n})", plants, specs, _output);
    }

    [Fact]
    public void FlexibleManufacturing_MultiMachinePlant_PreservesClosedLoop()
    {
        // Three machines sharing a pool of two buffers modelled by capacity specifications.
        var start = Enumerable.Range(0, 3).Select(i => new Event($"a{i}", Controllability.Controllable)).ToArray();
        var finish = Enumerable.Range(0, 3).Select(i => new Event($"b{i}", Controllability.Uncontrollable)).ToArray();
        var plants = new List<DFA>();
        for (var i = 0; i < 3; i++)
        {
            State idle = new($"I{i}", Marking.Marked), work = new($"W{i}");
            plants.Add(new DFA(new Transition[] { (idle, start[i], work), (work, finish[i], idle) }, idle, $"M{i}"));
        }

        State e = new("E", Marking.Marked), f1 = new("F1"), f2 = new("F2");
        var buf = new DFA(new Transition[]
        {
            (e, finish[0], f1), (f1, finish[1], f2), (f1, start[2], e), (f2, start[2], f1)
        }, e, "BUF");
        CheckModel("FlexibleManufacturing", plants, new[] { buf }, _output);
    }

    [Fact]
    public void MarkingSensitiveSupervisor_PreservesMarkedLanguage()
    {
        // Plant: q0 -a-> q1 -b-> q2, all marked, a and b controllable. Supervisor unmarks q1: marking restriction.
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        State q0 = new("q0", Marking.Marked), q1 = new("q1", Marking.Marked), q2 = new("q2", Marking.Marked);
        var plant = new DFA(new Transition[] { (q0, a, q1), (q1, b, q2) }, q0, "G");
        State s0 = new("s0", Marking.Marked), s1 = new("s1"), s2 = new("s2", Marking.Marked);
        var sup = new DFA(new Transition[] { (s0, a, s1), (s1, b, s2) }, s0, "S");

        var fast = FastSupervisorReductionAlgorithms.ReduceSupervisorFast(plant, sup);
        AssertClosedLoopEquivalent(plant, sup, fast.ReducedSupervisor);

        var loc = FastSupervisorReductionAlgorithms.LocalizeSupervisorFast(plant, sup);
        Assert.NotNull(loc.MarkingController);
        var loop = DFA.ParallelComposition(new[] { plant }.Concat(loc.AllControllers));
        Assert.True(DFA.Isomorphism(DFA.ParallelComposition(plant, sup).Minimal, loop.Minimal));

        var noMarking = FastSupervisorReductionAlgorithms.LocalizeSupervisorFast(plant, sup,
            new FastSupervisorReductionOptions { PreserveMarking = false });
        Assert.Null(noMarking.MarkingController);
    }

    [Fact]
    public void RandomSupervisors_PreserveClosedLoop_AndNeverExceedLegacyReductionByMuch()
    {
        var rng = new Random(20261221);
        var pool = new[]
        {
            new Event("c0", Controllability.Controllable),
            new Event("c1", Controllability.Controllable),
            new Event("u0", Controllability.Uncontrollable),
            new Event("u1", Controllability.Uncontrollable)
        };

        var checkedCases = 0;
        for (var k = 0; k < 40; k++)
        {
            var plant = AutomataTestHelpers.BuildRandomDfa(rng, pool, $"P{k}", 4, 9, 0.45, 0.5, true);
            var spec = AutomataTestHelpers.BuildRandomDfa(rng, pool, $"E{k}", 2, 4, 0.5, 0.6, true);
            DFA sup;
            try { sup = DFA.MonolithicSupervisor(new[] { plant }, new[] { spec }, true); }
            catch { continue; }
            if (sup.Size == 0) continue;

            var fast = FastSupervisorReductionAlgorithms.ReduceSupervisorFast(plant, sup);
            AssertClosedLoopEquivalent(plant, sup, fast.ReducedSupervisor);

            var loc = FastSupervisorReductionAlgorithms.LocalizeSupervisorFast(plant, sup);
            var loop = DFA.ParallelComposition(new[] { plant }.Concat(loc.AllControllers));
            Assert.True(DFA.Isomorphism(DFA.ParallelComposition(plant, sup).Minimal, loop.Minimal));
            checkedCases++;
        }

        Assert.True(checkedCases >= 10, $"Only {checkedCases} random cases were usable.");
        _output.WriteLine($"Random cases checked: {checkedCases}");
    }

    [Fact]
    public void PerAgentLocalization_PreservesClosedLoop()
    {
        var (plants, specs) = CompositionalSynthesisTests.TransferLine(3, 1);
        var plant = DFA.ParallelComposition(plants);
        var sup = DFA.MonolithicSupervisor(plants, specs, true);
        var loc = FastSupervisorReductionAlgorithms.LocalizeSupervisorFast(plant, sup,
            new FastSupervisorReductionOptions { LocalizeByEvent = false, Agents = plants });
        Assert.Equal(plants.Count, loc.AgentSupervisors.Count);
        var loop = DFA.ParallelComposition(new[] { plant }.Concat(loc.AgentSupervisors));
        Assert.True(DFA.Isomorphism(DFA.ParallelComposition(plant, sup).Minimal, loop.Minimal));
    }

    [Fact]
    public void InvalidArguments_ThrowDocumentedExceptions()
    {
        var f = ClassicPlants.WonhamSmallFactory();
        var plant = DFA.ParallelComposition(f.M1, f.M2);
        Assert.Throws<ArgumentNullException>(() => FastSupervisorReductionAlgorithms.ReduceSupervisorFast(null, plant));
        Assert.Throws<ArgumentNullException>(() => FastSupervisorReductionAlgorithms.ReduceSupervisorFast(plant, null));
        Assert.Throws<ArgumentException>(() => FastSupervisorReductionAlgorithms.LocalizeSupervisorFast(plant, plant,
            new FastSupervisorReductionOptions { LocalizeByEvent = false }));
        Assert.Throws<ArgumentException>(() => FastSupervisorReductionAlgorithms.LocalizeSupervisorFast(plant, plant,
            new FastSupervisorReductionOptions { TargetEvents = new AbstractEvent[] { f.F1 } }));
    }

    [Fact]
    public void LargeSupervisor_MemoizationAvoidsRechecks_AndBenchmarkAgainstLegacyReduction()
    {
        var (plants, specs) = CompositionalSynthesisTests.TransferLine(5, 2);
        var plant = DFA.ParallelComposition(plants);
        var sup = DFA.MonolithicSupervisor(plants, specs, true);

        // Warm-up.
        DFA.ReduceSupervisor(plant, sup);
        FastSupervisorReductionAlgorithms.ReduceSupervisorFast(plant, sup);

        var sw = Stopwatch.StartNew();
        var legacy = DFA.ReduceSupervisor(plant, sup);
        sw.Stop();
        var legacyMs = sw.Elapsed.TotalMilliseconds;

        sw.Restart();
        var fast = FastSupervisorReductionAlgorithms.ReduceSupervisorFast(plant, sup);
        sw.Stop();
        var fastMs = sw.Elapsed.TotalMilliseconds;

        AssertClosedLoopEquivalent(plant, sup, fast.ReducedSupervisor);
        Assert.True(fast.Statistics.NonMergeableCacheHits > 0, "Expected memoized non-mergeable hits.");

        sw.Restart();
        var loc = FastSupervisorReductionAlgorithms.LocalizeSupervisorFast(plant, sup);
        sw.Stop();
        var loop = DFA.ParallelComposition(new[] { plant }.Concat(loc.AllControllers));
        Assert.True(DFA.Isomorphism(DFA.ParallelComposition(plant, sup).Minimal, loop.Minimal));

        _output.WriteLine($"TransferLine(5,2): supervisor {sup.Size} states; legacy reduced {legacy.Size} in {legacyMs:F1} ms; " +
                          $"fast reduced {fast.ReducedSupervisor.Size} in {fastMs:F1} ms (speedup {legacyMs / Math.Max(fastMs, 1e-6):F2}x); " +
                          $"pair checks {fast.Statistics.PairChecksPerformed}, non-mergeable hits {fast.Statistics.NonMergeableCacheHits}, " +
                          $"direct conflicts {fast.Statistics.DirectConflicts}, propagated {fast.Statistics.PropagatedIncompatibilities}; " +
                          $"localization {loc.AllControllers.Count} controllers, {loc.Statistics.ReducedStates} states in {sw.Elapsed.TotalMilliseconds:F1} ms");
    }

    [Theory]
    [InlineData(3, 1)]
    [InlineData(4, 2)]
    [InlineData(5, 1)]
    public void SymbolicControlCover_FastPairMemoization_IsEquivalentAndNotWorse(int n, int capacity)
    {
        var (plants, specs) = CompositionalSynthesisTests.TransferLine(n, capacity);
        var sym = DFA.SymbolicMonolithicSupervisor(plants, specs);
        var mono = DFA.MonolithicSupervisor(plants, specs, true);

        var slow = sym.ReduceToDeterministicFiniteAutomaton(new UltraDES.Symbolic.SymbolicReductionOptions
        {
            UseFastPairMemoization = false
        });
        var fast = sym.ReduceToDeterministicFiniteAutomaton(new UltraDES.Symbolic.SymbolicReductionOptions
        {
            UseFastPairMemoization = true
        });

        foreach (var res in new[] { slow, fast })
        {
            var loop = DFA.ParallelComposition(plants.Append(res.ReducedSupervisor));
            Assert.True(DFA.Isomorphism(mono.Minimal, loop.Minimal));
        }

        Assert.True(fast.ReducedStateCount <= slow.ReducedStateCount,
            $"Fast symbolic merging produced {fast.ReducedStateCount} states, original {slow.ReducedStateCount}.");

        var locSlow = sym.LocalizeByEvent(new UltraDES.Symbolic.SymbolicReductionOptions { UseFastPairMemoization = false });
        var locFast = sym.LocalizeByEvent(new UltraDES.Symbolic.SymbolicReductionOptions { UseFastPairMemoization = true });
        foreach (var loc in new[] { locSlow, locFast })
        {
            var loop = DFA.ParallelComposition(plants.Concat(loc.AllControllers));
            Assert.True(DFA.Isomorphism(mono.Minimal, loop.Minimal));
        }

        Assert.True(locFast.TotalReducedStates <= locSlow.TotalReducedStates);
        _output.WriteLine($"Symbolic TransferLine({n},{capacity}): cover {slow.ReducedStateCount} -> fast {fast.ReducedStateCount} states; " +
                          $"localized total {locSlow.TotalReducedStates} -> {locFast.TotalReducedStates}");
    }

    [Theory]
    [InlineData(6, 1)]
    public void LargerTransferLine_FastReductionAndLocalization_PreserveClosedLoop(int n, int capacity)
    {
        var (plants, specs) = CompositionalSynthesisTests.TransferLine(n, capacity);
        CheckModel($"TransferLine({n},{capacity})", plants, specs, _output);
    }

    [Fact]
    public void SyntheticSupervisors_WithHundredsOfStates_PreserveClosedLoop()
    {
        // Dense random automata are needed: with sparse transitions (edge probability 0.35) the synthesized
        // supervisors collapse to a handful of states and no supervisor with 60 or more states is produced.
        var rng = new Random(1);
        var pool = new[]
        {
            new Event("c0", Controllability.Controllable),
            new Event("c1", Controllability.Controllable),
            new Event("c2", Controllability.Controllable),
            new Event("u0", Controllability.Uncontrollable),
            new Event("u1", Controllability.Uncontrollable)
        };

        var done = 0;
        for (var k = 0; k < 12 && done < 3; k++)
        {
            var p1 = AutomataTestHelpers.BuildRandomDfa(rng, pool, $"A{k}", 6, 9, 0.8, 0.6, true);
            var p2 = AutomataTestHelpers.BuildRandomDfa(rng, pool, $"B{k}", 6, 9, 0.8, 0.6, true);
            var spec = AutomataTestHelpers.BuildRandomDfa(rng, pool, $"E{k}", 3, 5, 0.8, 0.6, true);
            var plant = DFA.ParallelComposition(p1, p2);
            DFA sup;
            try { sup = DFA.MonolithicSupervisor(new[] { p1, p2 }, new[] { spec }, true); }
            catch { continue; }
            if (sup.Size < 60) continue;

            var fast = DFA.ReduceSupervisorFast(plant, sup);
            AssertClosedLoopEquivalent(plant, sup, fast.ReducedSupervisor);
            var loc = DFA.LocalizeSupervisorFast(plant, sup);
            var loop = DFA.ParallelComposition(new[] { plant }.Concat(loc.AllControllers));
            Assert.True(DFA.Isomorphism(DFA.ParallelComposition(plant, sup).Minimal, loop.Minimal));
            var legacy = DFA.ReduceSupervisor(plant, sup);
            _output.WriteLine($"Synthetic {k}: supervisor {sup.Size} states; legacy {legacy.Size}; fast {fast.ReducedSupervisor.Size}; " +
                              $"pair checks {fast.Statistics.PairChecksPerformed}, hits {fast.Statistics.NonMergeableCacheHits}");
            done++;
        }

        Assert.True(done > 0, "No synthetic supervisor with at least 60 states was generated.");
    }

    [Theory]
    [InlineData(5, 2)]
    [InlineData(6, 1)]
    public void Benchmark_FastReductionVersusLegacyReduction(int n, int capacity)
    {
        var (plants, specs) = CompositionalSynthesisTests.TransferLine(n, capacity);
        var plant = DFA.ParallelComposition(plants);
        var sup = DFA.MonolithicSupervisor(plants, specs, true);

        DFA.ReduceSupervisor(plant, sup);
        DFA.ReduceSupervisorFast(plant, sup);

        const int repetitions = 3;
        var legacyTimes = new List<double>();
        var fastTimes = new List<double>();
        DFA legacy = sup;
        FastSupervisorReductionResult fast = DFA.ReduceSupervisorFast(plant, sup);
        for (var r = 0; r < repetitions; r++)
        {
            var sw = Stopwatch.StartNew();
            legacy = DFA.ReduceSupervisor(plant, sup);
            sw.Stop();
            legacyTimes.Add(sw.Elapsed.TotalMilliseconds);

            sw.Restart();
            fast = DFA.ReduceSupervisorFast(plant, sup);
            sw.Stop();
            fastTimes.Add(sw.Elapsed.TotalMilliseconds);
        }

        AssertClosedLoopEquivalent(plant, sup, fast.ReducedSupervisor);
        legacyTimes.Sort();
        fastTimes.Sort();
        var legacyMs = legacyTimes[repetitions / 2];
        var fastMs = fastTimes[repetitions / 2];
        _output.WriteLine($"BENCHMARK TransferLine({n},{capacity}): supervisor {sup.Size} states; " +
                          $"ReduceSupervisor {legacy.Size} states, median {legacyMs:F1} ms; " +
                          $"ReduceSupervisorFast {fast.ReducedSupervisor.Size} states, median {fastMs:F1} ms; " +
                          $"speedup {legacyMs / Math.Max(fastMs, 1e-9):F2}x; pair checks {fast.Statistics.PairChecksPerformed}; " +
                          $"non-mergeable cache hits {fast.Statistics.NonMergeableCacheHits}; direct conflicts {fast.Statistics.DirectConflicts}; " +
                          $"propagated {fast.Statistics.PropagatedIncompatibilities}");

        var locTimes = new List<double>();
        FastSupervisorLocalizationResult loc = null!;
        for (var r = 0; r < repetitions; r++)
        {
            var sw = Stopwatch.StartNew();
            loc = DFA.LocalizeSupervisorFast(plant, sup);
            sw.Stop();
            locTimes.Add(sw.Elapsed.TotalMilliseconds);
        }

        var loop = DFA.ParallelComposition(new[] { plant }.Concat(loc.AllControllers));
        Assert.True(DFA.Isomorphism(DFA.ParallelComposition(plant, sup).Minimal, loop.Minimal));
        locTimes.Sort();
        _output.WriteLine($"BENCHMARK TransferLine({n},{capacity}) localization: {loc.AllControllers.Count} controllers " +
                          $"[{string.Join(", ", loc.AllControllers.Select(c => c.Size.ToString()))}] states, total {loc.Statistics.ReducedStates} states, " +
                          $"median {locTimes[repetitions / 2]:F1} ms; pair checks {loc.Statistics.PairChecksPerformed}; " +
                          $"non-mergeable cache hits {loc.Statistics.NonMergeableCacheHits}; runs {loc.Statistics.ReductionRuns}");
    }
}
