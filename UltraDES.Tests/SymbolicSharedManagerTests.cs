using UltraDES;
using UltraDES.Symbolic;
using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// Memory work on the symbolic synthesis: adaptive operation caches in BddManager, and one BDD manager shared by all modules,
/// merges and conflict checks of CompositionalModularSymbolicSupervisor. Results must not change.
/// </summary>
[Trait("Area", "SymbolicSynthesis")]
public class SymbolicSharedManagerTests
{
    private static bool IsEmptyDfa(DFA g) => g.Size == 0 || g.InitialState == null || !g.MarkedStates.Any();

    [Fact]
    public void Defaults_AreSmallAndAdaptive()
    {
        var o = new SymbolicSynthesisOptions();
        Assert.Equal(1 << 12, o.InitialNodeCapacity);
        Assert.Equal(1 << 12, o.CacheSize);
        Assert.Equal(1 << 20, o.MaxCacheSize);
        Assert.True(o.ShareBddManagerAcrossModules);
    }

    [Fact]
    public void AdaptiveCaches_GrowWithTheNodeTable_UpToTheMaximum()
    {
        var m = new BddManager(40, 16, 16, 256);
        Assert.Equal(16, m.CacheSize);
        Assert.Equal(256, m.MaxCacheSize);
        // build a function with many nodes (keep it referenced so the table must grow)
        var f = m.AddRef(BddManager.False);
        var r = new Random(7);
        for (var i = 0; i < 200; i++)
        {
            var cube = m.AddRef(BddManager.True);
            for (var v = 0; v < 40; v += 2)
            {
                var lit = r.Next(2) == 0 ? m.Var(v) : m.NotVar(v);
                var next = m.AddRef(m.And(cube, lit)); m.DelRef(cube); cube = next;
            }
            var nf = m.AddRef(m.Or(f, cube)); m.DelRef(f); m.DelRef(cube); f = nf;
        }
        Assert.True(m.Capacity >= 256);
        Assert.Equal(256, m.CacheSize);

        var fixedCaches = new BddManager(40, 16, 32);
        var g = fixedCaches.AddRef(BddManager.False);
        for (var v = 0; v < 40; v += 2) { var ng = fixedCaches.AddRef(fixedCaches.Xor(g, fixedCaches.Var(v))); fixedCaches.DelRef(g); g = ng; }
        Assert.Equal(32, fixedCaches.CacheSize);
        Assert.Equal(32, fixedCaches.MaxCacheSize);
    }

    [Fact]
    public void AdaptiveCaches_InvalidArguments()
    {
        Assert.ThrowsAny<ArgumentException>(() => new BddManager(4, 16, 0, 64));
        Assert.ThrowsAny<ArgumentException>(() => new BddManager(4, 16, 16, 0));
        Assert.ThrowsAny<ArgumentException>(() => new BddManager(4, 16, -1, 64));
        var (p, s) = CompositionalSynthesisTests.TransferLine(2, 1);
        Assert.ThrowsAny<ArgumentException>(() => DFA.SymbolicMonolithicSupervisor(p, s, new SymbolicSynthesisOptions { MaxCacheSize = 0 }));
    }

    private static void AssertSharedEqualsSeparate(Func<(List<DFA>, List<DFA>)> build)
    {
        var (p0, s0) = build();
        var mono = DFA.MonolithicSupervisor(p0, s0);
        var monoEmpty = IsEmptyDfa(mono);
        var (p1, s1) = build();
        var shared = DFA.CompositionalModularSymbolicSupervisor(p1, s1, new SymbolicSynthesisOptions { ShareBddManagerAcrossModules = true }, out var st1);
        var (p2, s2) = build();
        var separate = DFA.CompositionalModularSymbolicSupervisor(p2, s2, new SymbolicSynthesisOptions { ShareBddManagerAcrossModules = false }, out var st2);

        Assert.Equal(st2.InitialModules, st1.InitialModules);
        Assert.Equal(st2.FinalModules, st1.FinalModules);
        Assert.Equal(st2.Merges, st1.Merges);
        Assert.Equal(st2.ConflictChecks, st1.ConflictChecks);
        Assert.Equal(st2.TotalSupervisorStates, st1.TotalSupervisorStates);
        Assert.Equal(st2.LargestSupervisorStates, st1.LargestSupervisorStates);
        Assert.Equal(st2.LargestConflictCheckStates, st1.LargestConflictCheckStates);
        Assert.Equal(separate.Select(m => m.ReachableStateCount), shared.Select(m => m.ReachableStateCount));
        // (BDD sizes are not compared: the shared manager uses one global DCSH order, so a module's relative order may differ)

        // one manager for every returned supervisor
        Assert.Single(shared.Select(m => m.Manager).Distinct());

        var sharedEmpty = shared.Count == 1 && shared[0].IsEmpty;
        Assert.Equal(monoEmpty, sharedEmpty);
        if (monoEmpty) return;
        var dfas = shared.Select(m => m.ToDeterministicFiniteAutomaton()).ToList();
        var conj = dfas.Count == 1 ? dfas[0] : DFA.ParallelComposition(dfas);
        Assert.True(AreLanguageEquivalent(mono, conj), "closed loop differs from MonolithicSupervisor");
        Assert.False(SymbolicSupervisor.IsConflicting(shared));
        // queries on supervisors living in the shared manager
        foreach (var m in shared)
        {
            var x0 = m.InitialState;
            foreach (var e in m.Events)
                Assert.Equal(m.IsEnabled(x0, e), m.EnabledEvents(x0).Contains(e));
        }
    }

    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    public void TransferLine(int n) => AssertSharedEqualsSeparate(() => CompositionalSynthesisTests.TransferLine(n, 1));

    [Theory]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(5, true)]
    public void Philosophers_WithAndWithoutMerges(int n, bool fixedOrder) =>
        AssertSharedEqualsSeparate(() => CompositionalSynthesisTests.Philosophers(n, fixedOrder));

    [Fact]
    public void ClusterTool_Merged() => AssertSharedEqualsSeparate(() => SymbolicSynthesisTests.ClusterTool(3));

    [Fact]
    public void SmallFactory()
    {
        AssertSharedEqualsSeparate(() =>
        {
            var f = ClassicPlants.WonhamSmallFactory();
            return (new List<DFA> { f.M1, f.M2 }, new List<DFA> { f.Buffer });
        });
    }

    [Fact]
    public void PlantWithAnEmptyAlphabet() => AssertSharedEqualsSeparate(() => CompositionalSynthesisTests.RandomProblem(20261847));

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(0, 80).Select(i => new object[] { 20261700 + 17 * i });

    [Theory, MemberData(nameof(Seeds))]
    public void RandomProblems_SharedEqualsSeparate(int seed) =>
        AssertSharedEqualsSeparate(() => CompositionalSynthesisTests.RandomProblem(seed));

    [Theory, MemberData(nameof(Seeds))]
    public void RandomProblems_TinyCachesAndTable_SameResult(int seed)
    {
        var (p, s) = CompositionalSynthesisTests.RandomProblem(seed);
        var reference = DFA.CompositionalModularSymbolicSupervisor(p, s);
        var (p2, s2) = CompositionalSynthesisTests.RandomProblem(seed);
        var tiny = DFA.CompositionalModularSymbolicSupervisor(p2, s2,
            new SymbolicSynthesisOptions { InitialNodeCapacity = 16, CacheSize = 4, MaxCacheSize = 64 });
        Assert.Equal(reference.Select(m => m.ReachableStateCount), tiny.Select(m => m.ReachableStateCount));
        Assert.Equal(reference.Select(m => m.SupervisorBddNodes), tiny.Select(m => m.SupervisorBddNodes));
    }

    [Theory, MemberData(nameof(Seeds))]
    public void ConflictCheck_MixingSharedAndUnrelatedManagers_AgreesWithExplicit(int seed)
    {
        var (p, s) = CompositionalSynthesisTests.RandomProblem(seed);
        var mods = DFA.CompositionalModularSymbolicSupervisor(p, s);
        if (mods.Count == 1 && mods[0].IsEmpty) return;
        var r = new Random(seed);
        var (p2, s2) = CompositionalSynthesisTests.RandomProblem(seed);
        // an extra supervisor in its own manager, over the same automata objects of a fresh copy (different events objects
        // are equal by name, so the explicit check composes them)
        var extra = DFA.SymbolicMonolithicSupervisor(new[] { p2[r.Next(p2.Count)] }, new[] { s2[r.Next(s2.Count)] });
        if (extra.IsEmpty) return;
        var all = mods.Append(extra).ToList();
        var expected = DFA.IsConflicting(all.Select(m => m.ToDeterministicFiniteAutomaton()).ToList());
        Assert.Equal(expected, SymbolicSupervisor.IsConflicting(all));
    }

    [Fact]
    public void MonolithicSymbolic_SmallProblem_UsesSmallTables()
    {
        var (p, s) = CompositionalSynthesisTests.TransferLine(2, 1);
        var sup = DFA.SymbolicMonolithicSupervisor(p, s);
        Assert.True(sup.Manager.Capacity <= 1 << 12);
        Assert.True(sup.Manager.CacheSize <= 1 << 12);
    }
}
