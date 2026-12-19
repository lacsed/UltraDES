using System.Numerics;
using UltraDES.Symbolic;
using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

[Trait("Area", "SymbolicSynthesis")]
public class SymbolicFixesAndPerfTests
{
    [Fact]
    public void Export_DisambiguatesPipeCollisionsAndExistingSuffixes()
    {
        var enter = new Event("enter", Controllability.Controllable);
        var leave = new Event("leave", Controllability.Uncontrollable);
        var reset = new Event("reset", Controllability.Controllable);
        State a = new("A|B", Marking.Marked), b = new("A", Marking.Marked);
        State c = new("C", Marking.Marked), d = new("B|C", Marking.Marked), e = new("C#1", Marking.Marked);
        var left = new DFA(new Transition[] { (a, enter, b), (b, leave, a), (a, reset, a) }, a, "Left");
        var right = new DFA(new Transition[] { (c, enter, d), (d, leave, e), (e, reset, c) }, c, "Right");

        var supervisor = DFA.SymbolicMonolithicSupervisor(new[] { left, right }, Array.Empty<DFA>());
        var actual = supervisor.ToDeterministicFiniteAutomaton(maxStates: 3);
        Assert.Equal(new BigInteger(3), supervisor.ReachableStateCount);
        Assert.Equal(3L, actual.Size);
        Assert.Equal(3, actual.States.Select(s => s.ToString()).Distinct().Count());
        Assert.True(AreLanguageEquivalent(right, actual));
        Assert.Equal((false, false), RunWord(actual, enter, enter));
        Assert.Equal((true, true), RunWord(actual, enter, leave, reset));
    }

    [Fact]
    public void SharedContext_RepeatedMultiBitBlocksCountOnlyOncePerRole()
    {
        var step = new Event("step", Controllability.Controllable);
        var cycle = Cycle("Q", 5, step);
        var other = Cycle("R", 3, step);
        var plants = new[] { cycle, other, cycle };
        var specs = new[] { cycle, cycle };
        var options = new SymbolicSynthesisOptions { InitialNodeCapacity = 8, CacheSize = 8 };
        var context = new SymbolicSharedContext(plants, specs, options);
        var sym = SymbolicSynthesisEngine.Synthesize(plants, specs, options, context);
        var expected = DFA.MonolithicSupervisor(plants, specs);

        Assert.Equal(16, sym.Statistics.BddVariables); // Two roles for Q, one block for R.
        Assert.Equal(new BigInteger(15), sym.ReachableStateCount);
        Assert.Equal(new BigInteger(expected.Size), sym.Statistics.ReachableStates);
        Assert.True(AreLanguageEquivalent(expected, sym.ToDeterministicFiniteAutomaton()));
        Assert.False(SymbolicSupervisor.IsConflicting(new[] { sym, sym }, out var count));
        Assert.Equal(sym.ReachableStateCount, count);
        sym.Release();
        context.Manager.CollectGarbage();
        Assert.Equal(0, context.Manager.AllocatedNodes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CollectionAndGrowth_KeepSharedRootsAndExactParityCounts(bool exact)
    {
        const int bits = 10;
        var m = new BddManager(bits, 5, 4, 128) { ExactPeakTracking = exact };
        var variables = Enumerable.Range(0, bits).ToArray();
        var literals = variables.Select(v => m.AddRef(m.Var(v))).ToArray();
        var parity = m.AddRef(BddManager.False);
        foreach (var literal in literals)
        {
            var next = m.AddRef(m.Xor(parity, literal));
            m.DelRef(parity);
            parity = next;
        }

        m.AddRef(parity);
        var constrained = m.AddRef(m.And(parity, literals[0]));
        foreach (var literal in literals) m.DelRef(literal);
        var roots = new[] { parity, constrained };
        var live = m.NodeCount(roots);
        Assert.Equal(live, m.CountUsedNodes());
        m.DelRef(parity);
        var random = new Random(431);
        for (var round = 0; round < 20; round++)
        {
            for (var i = 0; i < 100; i++)
            {
                var temp = m.AddRef(m.Restrict(parity, random.Next(bits), random.Next(2) == 0));
                m.Xor(temp, m.Var(random.Next(bits)));
                m.DelRef(temp);
            }
            m.CollectGarbage();
            Assert.Equal(live, m.AllocatedNodes);
            Assert.Equal(live, m.CountUsedNodes());
            Assert.Equal(new BigInteger(512), m.SatCount(parity, variables));
            Assert.Equal(new BigInteger(256), m.SatCount(constrained, variables));
            Assert.Equal(constrained, m.And(parity, m.Var(0)));
        }

        Assert.True(m.Capacity > 5);
        Assert.True(m.CacheSize > 4);
        Assert.True(m.GarbageCollections > 20);
        for (var mask = 0; mask < 1 << bits; mask++)
        {
            var assignment = variables.Select(v => (mask & (1 << v)) != 0).ToArray();
            var odd = assignment.Count(value => value) % 2 == 1;
            Assert.Equal(odd, m.Evaluate(parity, assignment));
            Assert.Equal(odd && assignment[0], m.Evaluate(constrained, assignment));
        }

        m.ResetStatistics();
        Assert.Equal(live, m.CountUsedNodes());
        Assert.Equal(live, m.PeakUsedNodes);
        m.DelRef(constrained);
        Assert.Equal(m.NodeCount(parity), m.CountUsedNodes());
        m.DelRef(parity);
        m.CollectGarbage();
        Assert.Equal(0, m.CountUsedNodes());
        Assert.Equal(0, m.AllocatedNodes);
    }

    [Theory]
    [InlineData(5, 4)]
    [InlineData(128, 512)]
    public void InterleavedProducts_MatchSeparateOperationsWithFrameVariables(int capacity, int cache)
    {
        var m = new BddManager(10, capacity, cache);
        var x = Enumerable.Range(0, 10).Select(v => m.AddRef(m.Var(v))).ToArray();
        var parity = m.AddRef(m.Xor(x[0], x[4]));
        var states = m.AddRef(m.Ite(x[2], parity, x[8]));
        var first = m.AddRef(m.Equiv(x[1], parity));
        var second = m.AddRef(m.Equiv(x[5], x[8]));
        var relation = m.AddRef(m.And(first, second));
        var guarded = m.AddRef(m.And(relation, x[6]));

        // Different swap sets on the same operands must not share a computed-table entry.
        foreach (var current in new[] { new[] { 0, 4 }, new[] { 0, 4, 8 }, new[] { 0, 2, 4, 6, 8 } })
        {
            var swap = m.GetOrCreateSwapRenaming(current.ToList());
            Assert.Equal(swap, m.GetOrCreateSwapRenaming(current.Reverse().ToList()));
            var map = new Dictionary<int, int>();
            foreach (var level in current)
            {
                map[level] = level + 1;
                map[level + 1] = level;
            }
            var referenceSwap = m.CreateRenaming(map);
            var curCube = m.AddRef(m.Cube(current));
            var nextCube = m.AddRef(m.Cube(current.Select(v => v + 1)));
            foreach (var r in new[] { relation, guarded, BddManager.True, BddManager.False })
            foreach (var set in new[] { states, parity, x[8], BddManager.True, BddManager.False })
            {
                var image = m.AddRef(m.RelProdRename(r, set, swap));
                var preimage = m.AddRef(m.RenameRelProd(r, set, swap));
                var product = m.AndExists(r, set, curCube);
                Assert.Equal(image, m.Rename(product, referenceSwap));
                var renamed = m.Rename(set, referenceSwap);
                Assert.Equal(preimage, m.AndExists(r, renamed, nextCube));
                m.DelRef(image);
                m.DelRef(preimage);
            }
            m.DelRef(curCube);
            m.DelRef(nextCube);
        }

        var local = m.GetOrCreateSwapRenaming(new List<int> { 4 });
        Assert.Equal(x[5], m.Rename(x[4], local));
        Assert.Equal(x[2], m.Rename(x[2], local));
        Assert.Equal(x[8], m.Rename(x[8], local));
        var identity = m.GetOrCreateSwapRenaming(new List<int>());
        Assert.Equal(states, m.RelProdRename(BddManager.True, states, identity));
        Assert.Equal(states, m.RenameRelProd(BddManager.True, states, identity));
    }

    [Fact]
    public void SparseCollection_ReactivatesRootsAndRemovesDeadHashEntries()
    {
        var m = new BddManager(16, 4096, 8);
        var first = m.AddRef(m.Var(0));
        var last = m.AddRef(m.Var(15));
        var both = m.AddRef(m.And(first, last));
        m.DelRef(first);
        m.DelRef(last);
        Assert.Equal(2, m.CountUsedNodes());
        m.DelRef(both);
        Assert.Equal(0, m.CountUsedNodes());
        m.AddRef(both);
        m.CollectGarbage();
        Assert.Equal(2, m.AllocatedNodes);
        Assert.Throws<ArgumentOutOfRangeException>(() => m.VariableOf(first));
        Assert.Equal(last, m.Var(15));
        Assert.Equal(both, m.And(m.Var(0), last));
        m.DelRef(both);
        m.CollectGarbage();
        Assert.Equal(0, m.AllocatedNodes);
        var fresh = m.AddRef(m.Var(0));
        Assert.Equal(new BigInteger(2), m.SatCount(m.Xor(fresh, m.Var(15)), new[] { 0, 15 }));
        m.DelRef(fresh);
    }

    [Fact]
    public void StandaloneSynthesis_InternsIdenticalEventSwaps()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Uncontrollable);
        State idle = new("idle", Marking.Marked), work = new("work");
        var machine = new DFA(new Transition[] { (idle, a, work), (work, b, idle) }, idle, "Machine");
        var sym = DFA.SymbolicMonolithicSupervisor(new[] { machine }, Array.Empty<DFA>());
        // The first new map follows the single interned swap for both events.
        Assert.Equal(0, sym.Manager.GetOrCreateSwapRenaming(new List<int> { 0 }));
        Assert.Equal(1, sym.Manager.CreateRenaming(new Dictionary<int, int>()));
        Assert.True(AreLanguageEquivalent(machine, sym.ToDeterministicFiniteAutomaton()));
    }

    [Fact]
    public void Sloan_LargeSparseComponentsAndWideFrontier_ProduceDeterministicPermutations()
    {
        const int n = 8192;
        var edges = new List<int[]>();
        for (var i = 1; i < 4096; i++) edges.Add(new[] { 0, i });
        for (var i = 4096; i < n - 5; i++) edges.Add(new[] { i, i + 1 });
        edges.Add(new[] { 1, 2, 3 });
        edges.Add(new[] { 2, 1 });
        var graph = edges.ToArray();
        var forward = SymbolicVariableOrdering.ComputeOrder(n, graph, SymbolicVariableOrder.Sloan);
        var reverse = SymbolicVariableOrdering.ComputeOrder(n, graph, SymbolicVariableOrder.ReverseSloan);
        Assert.Equal(Enumerable.Range(0, n), forward.Order.OrderBy(i => i));
        Assert.Equal(forward.Order.Reverse(), reverse.Order);
        Assert.Equal(Enumerable.Range(n - 4, 4), forward.Order.TakeLast(4));
        Assert.Equal(forward.Order, SymbolicVariableOrdering.ComputeOrder(n, graph.Reverse().ToArray(),
            SymbolicVariableOrder.Sloan).Order);
        Assert.Equal(SymbolicVariableOrdering.ComputeWeightedEventSpan(forward.Order, graph), forward.WeightedEventSpan);
    }

    [Theory]
    [InlineData(SymbolicReachabilityAlgorithm.Legacy)]
    [InlineData(SymbolicReachabilityAlgorithm.Chaining)]
    [InlineData(SymbolicReachabilityAlgorithm.Saturation)]
    public void Export_MatchesMultiPlantMultiSpecificationSupervisor(SymbolicReachabilityAlgorithm algorithm)
    {
        var (plants, specs) = CompositionalSynthesisTests.TransferLine(4, 2);
        var options = new SymbolicSynthesisOptions
        {
            ReachabilityAlgorithm = algorithm, VariableOrder = SymbolicVariableOrder.Sloan,
            InitialNodeCapacity = 16, CacheSize = 16
        };
        var sym = SymbolicSynthesisTests.AssertSymbolicEqualsMonolithic(plants, specs, options);
        var dfa = sym.ToDeterministicFiniteAutomaton((int)sym.ReachableStateCount);
        Assert.Equal("I0|I1|I2|I3|B0_0|B1_0|B2_0", dfa.InitialState.ToString());
        Assert.Throws<InvalidOperationException>(() => sym.ToDeterministicFiniteAutomaton((int)dfa.Size - 1));
    }

    [Theory]
    [InlineData(SymbolicReachabilityAlgorithm.Legacy)]
    [InlineData(SymbolicReachabilityAlgorithm.Chaining)]
    [InlineData(SymbolicReachabilityAlgorithm.Saturation)]
    public void SynchronizedLocalProducts_QuantifyEachBlockOnce(SymbolicReachabilityAlgorithm algorithm)
    {
        var step = new Event("tick", Controllability.Controllable);
        var plants = new[] { Cycle("P", 2, step), Cycle("Q", 3, step), Cycle("R", 4, step) };
        var specs = new[] { Cycle("S", 3, step), Cycle("T", 2, step) };
        var options = new SymbolicSynthesisOptions
        {
            ReachabilityAlgorithm = algorithm, InitialNodeCapacity = 8, CacheSize = 4,
            VariableOrder = SymbolicVariableOrder.ReverseNatural
        };
        var context = new SymbolicSharedContext(plants, specs, options);
        var sym = SymbolicSynthesisEngine.Synthesize(plants, specs, options, context);
        Assert.Equal(new BigInteger(12), sym.ReachableStateCount);
        Assert.True(AreLanguageEquivalent(DFA.MonolithicSupervisor(plants, specs), sym.ToDeterministicFiniteAutomaton()));
        sym.Release();
        context.Manager.CollectGarbage();
        Assert.Equal(0, context.Manager.AllocatedNodes);
    }

    [Fact]
    public void SynchronizedEvent_EfficientExclusionKeepsRewrittenGuardAndAlphabet()
    {
        var step = new Event("tick", Controllability.Controllable);
        var plants = new[] { Cycle("P", 2, step), Cycle("Q", 3, step), Cycle("R", 4, step) };
        var specs = new[] { Cycle("S", 3, step) };
        var options = new SymbolicSynthesisOptions { StateExclusionApplication = StateExclusionApplication.Efficient };
        options.StateExclusions.Add(new SymbolicStateExclusion(
            (plants[0], plants[0].States.Single(s => s.ToString() == "P1")),
            (plants[1], plants[1].States.Single(s => s.ToString() == "Q1"))));

        var sym = DFA.SymbolicMonolithicSupervisor(plants, specs, options);
        Assert.Equal(BigInteger.One, sym.ReachableStateCount);
        Assert.False(sym.IsEnabled(sym.InitialState, step));
        var exported = sym.ToDeterministicFiniteAutomaton(1);
        Assert.Contains(step, exported.Events);
        Assert.Empty(exported.Transitions);
        Assert.Equal((true, true), RunWord(exported));
    }

    private static DFA Cycle(string name, int length, Event step)
    {
        var states = Enumerable.Range(0, length)
            .Select(i => new State($"{name}{i}", i == 0 ? Marking.Marked : Marking.Unmarked)).ToArray();
        return new DFA(states.Select((q, i) => new Transition(q, step, states[(i + 1) % length])), states[0], name);
    }
}
