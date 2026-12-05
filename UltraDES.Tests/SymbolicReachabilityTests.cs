using UltraDES;
using UltraDES.Symbolic;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// The reachability strategies (Legacy = breadth-first forward search and edge sweeps, Chaining, Saturation) compute the same
/// fixpoints, so the symbolic supervisors (and the modular variant with its symbolic conflict checks) must be identical:
/// same closed loop as MonolithicSupervisor, same BDD sizes of N and the guards, same reachable-state counts.
/// </summary>
[Trait("Area", "SymbolicSynthesis")]
public class SymbolicReachabilityTests
{
    private static readonly SymbolicReachabilityAlgorithm[] Algorithms =
        Enum.GetValues(typeof(SymbolicReachabilityAlgorithm)).Cast<SymbolicReachabilityAlgorithm>().ToArray();

    private static void AssertAllAlgorithmsAgree(List<DFA> p, List<DFA> s, Func<SymbolicSynthesisOptions> baseOptions, DFA? mono = null)
    {
        mono ??= DFA.MonolithicSupervisor(p, s, baseOptions().NonBlocking);
        SymbolicSupervisor? legacy = null;
        foreach (var alg in Algorithms)
        {
            var o = baseOptions();
            o.ReachabilityAlgorithm = alg;
            var sym = SymbolicSynthesisTests.AssertSymbolicEqualsMonolithic(p, s, o, mono, o.NonBlocking);
            Assert.Equal(alg, sym.Statistics.ReachabilityAlgorithm);
            if (alg == SymbolicReachabilityAlgorithm.Legacy) { legacy = sym; continue; }
            Assert.NotNull(legacy);
            Assert.Equal(legacy!.IsEmpty, sym.IsEmpty);
            Assert.Equal(legacy.ReachableStateCount, sym.ReachableStateCount);
            Assert.Equal(legacy.Statistics.ControlledBehaviorBddNodes, sym.Statistics.ControlledBehaviorBddNodes);
            Assert.Equal(legacy.Statistics.SupervisorBddNodes, sym.Statistics.SupervisorBddNodes);
            Assert.Equal(legacy.Statistics.FixpointIterations, sym.Statistics.FixpointIterations);
            Assert.True(sym.Statistics.ImageOperations > 0 || sym.IsEmpty || legacy.Statistics.ImageOperations == 0);
        }
    }

    [Fact]
    public void Legacy_IsListedFirst_AndChainingIsTheDefault()
    {
        Assert.Equal(SymbolicReachabilityAlgorithm.Legacy, Algorithms[0]);
        Assert.Equal(3, Algorithms.Length);
        Assert.Equal(SymbolicReachabilityAlgorithm.Chaining, new SymbolicSynthesisOptions().ReachabilityAlgorithm);
    }

    [Fact]
    public void DefaultOrders_AreDcshAndModel()
    {
        var o = new SymbolicSynthesisOptions();
        Assert.Equal(SymbolicVariableOrder.Dcsh, o.VariableOrder);
        Assert.Equal(SymbolicEdgeOrder.Model, o.EdgeOrder);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(9)]
    public void TransferLine(int n)
    {
        var (p, s) = CompositionalSynthesisTests.TransferLine(n, 1);
        AssertAllAlgorithmsAgree(p, s, () => new SymbolicSynthesisOptions());
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    public void DiningPhilosophers(int n, bool fixedOrder)
    {
        var (p, s) = CompositionalSynthesisTests.Philosophers(n, fixedOrder);
        AssertAllAlgorithmsAgree(p, s, () => new SymbolicSynthesisOptions());
    }

    [Fact]
    public void ClusterTool()
    {
        var (p, s) = SymbolicSynthesisTests.ClusterTool(3);
        AssertAllAlgorithmsAgree(p, s, () => new SymbolicSynthesisOptions());
    }

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(0, 40).Select(i => new object[] { 20261400 + 11 * i });

    [Theory, MemberData(nameof(Seeds))]
    public void RandomProblems_EveryEdgeOrder(int seed)
    {
        var (p, s) = CompositionalSynthesisTests.RandomProblem(seed);
        var mono = DFA.MonolithicSupervisor(p, s);
        foreach (var eo in Enum.GetValues(typeof(SymbolicEdgeOrder)).Cast<SymbolicEdgeOrder>())
            AssertAllAlgorithmsAgree(p, s, () => new SymbolicSynthesisOptions { EdgeOrder = eo, RandomSeed = seed }, mono);
    }

    [Theory, MemberData(nameof(Seeds))]
    public void RandomProblems_NaturalOrder_WithoutNonblocking(int seed)
    {
        var (p, s) = CompositionalSynthesisTests.RandomProblem(seed);
        AssertAllAlgorithmsAgree(p, s, () => new SymbolicSynthesisOptions { VariableOrder = SymbolicVariableOrder.Natural, NonBlocking = false });
    }

    [Fact]
    public void RandomProblems_TinyNodeTable_ForcesGarbageCollection()
    {
        var collections = 0;
        foreach (var seed in Enumerable.Range(0, 12).Select(i => 20261500 + 5 * i))
        {
            var (p, s) = CompositionalSynthesisTests.RandomProblem(seed);
            foreach (var alg in Algorithms)
            {
                var sym = SymbolicSynthesisTests.AssertSymbolicEqualsMonolithic(p, s,
                    new SymbolicSynthesisOptions { ReachabilityAlgorithm = alg, InitialNodeCapacity = 16, CacheSize = 16 });
                collections += sym.Statistics.GarbageCollections;
            }
        }
        Assert.True(collections > 0);
    }

    [Theory, MemberData(nameof(Seeds))]
    public void RandomStateExclusions_AllAlgorithms(int seed)
    {
        var (p, s) = CompositionalSynthesisTests.RandomProblem(seed);
        var r = new Random(seed);
        var a = p[r.Next(p.Count)];
        var b = p[r.Next(p.Count)];
        if (a == b) return;
        var ex = new SymbolicStateExclusion((a, a.States.ElementAt(r.Next(a.States.Count()))), (b, b.States.ElementAt(r.Next(b.States.Count()))));
        SymbolicSupervisor? first = null;
        foreach (var alg in Algorithms)
        foreach (var mode in new[] { StateExclusionApplication.Efficient, StateExclusionApplication.Naive })
        {
            var o = new SymbolicSynthesisOptions { ReachabilityAlgorithm = alg, StateExclusionApplication = mode };
            o.StateExclusions.Add(ex);
            var sym = DFA.SymbolicMonolithicSupervisor(p, s, o);
            first ??= sym;
            Assert.Equal(first.IsEmpty, sym.IsEmpty);
            Assert.Equal(first.ReachableStateCount, sym.ReachableStateCount);
            if (!sym.IsEmpty)
                Assert.True(AutomataTestHelpers.AreLanguageEquivalent(first.ToDeterministicFiniteAutomaton(), sym.ToDeterministicFiniteAutomaton()));
        }
    }

    public static IEnumerable<object[]> ModularSeeds() => Enumerable.Range(0, 30).Select(i => new object[] { 20261600 + 13 * i });

    [Theory, MemberData(nameof(ModularSeeds))]
    public void ModularVariant_SameModulesAndConflictDecisions(int seed)
    {
        CompositionalSynthesisStatistics? reference = null;
        List<System.Numerics.BigInteger>? refCounts = null;
        foreach (var alg in Algorithms)
        {
            var (p, s) = CompositionalSynthesisTests.RandomProblem(seed);
            var mods = DFA.CompositionalModularSymbolicSupervisor(p, s, new SymbolicSynthesisOptions { ReachabilityAlgorithm = alg }, out var st);
            var counts = mods.Select(m => m.ReachableStateCount).ToList();
            if (reference == null) { reference = st; refCounts = counts; continue; }
            Assert.Equal(reference.Merges, st.Merges);
            Assert.Equal(reference.ConflictChecks, st.ConflictChecks);
            Assert.Equal(reference.FinalModules, st.FinalModules);
            Assert.Equal(reference.LargestConflictCheckStates, st.LargestConflictCheckStates);
            Assert.Equal(refCounts!, counts);
        }
    }

    [Fact]
    public void InvalidReachabilityAlgorithm_Throws()
    {
        var (p, s) = CompositionalSynthesisTests.TransferLine(2, 1);
        Assert.ThrowsAny<ArgumentException>(() =>
            DFA.SymbolicMonolithicSupervisor(p, s, new SymbolicSynthesisOptions { ReachabilityAlgorithm = (SymbolicReachabilityAlgorithm)99 }));
    }
}
