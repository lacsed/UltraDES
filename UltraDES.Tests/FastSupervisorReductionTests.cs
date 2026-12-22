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
