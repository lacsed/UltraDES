using System.Numerics;
using UltraDES.Symbolic;
using UltraDES.Timed;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>Checks timed controllability, recursive BDD closure and their explicit counterparts.</summary>
/// <remarks>Examples follow Brandin and Wonham, “Supervisory Control of Timed Discrete-Event Systems”,
/// IEEE TAC, 1994, and Ciardo, Marmorstein and Siminiceanu, “The Saturation Algorithm for Symbolic
/// State-Space Exploration”, STTT, 2006.</remarks>
[Trait("Area", "Symbolic")]
public sealed class SymbolicTdesAndRecursiveSaturationTests
{
    private static readonly Event Tick = TdesSupervisoryControl.DefaultTick;
    private static Event C(string name) => new(name, Controllability.Controllable);
    private static Event U(string name) => new(name, Controllability.Uncontrollable);
    private static State M(string name) => new(name, Marking.Marked);
    private static DFA Single(State state) => new(Array.Empty<Transition>(), state, state.ToString());

    private static DFA CompareTimed(SymbolicTdesSupervisor result, DFA[] plants, DFA[] specs,
        AbstractEvent[]? forcible = null, AbstractEvent? clock = null, bool nonBlocking = true)
    {
        var expected = TdesSupervisoryControl.MonolithicSupervisor(plants, specs,
            forcible ?? Array.Empty<AbstractEvent>(), clock, nonBlocking);
        result.Manager.CollectGarbage();
        var actual = result.ToExplicitDfa("comparison");
        Assert.Equal("comparison", actual.Name);
        Assert.Equal(expected.Size, actual.Size);
        Assert.Equal(new BigInteger(expected.Size), result.ReachableStateCount);
        Assert.Equal(expected.Size == 0, result.IsEmpty);
        Assert.True(expected.Events.ToHashSet().SetEquals(actual.Events));
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(expected, actual));
        var delta = actual.TransitionFunction;
        foreach (var edge in actual.Transitions)
        {
            var target = delta(edge.Origin, edge.Trigger);
            Assert.True(target.IsSome);
            Assert.Equal(edge.Destination, target.Value);
        }
        Assert.Equal(BddManager.False, result.Manager.Diff(result.ReachableStatesBdd, result.SupervisorBdd));
        return actual;
    }

    /// <summary>The two-timer single-activity example has exactly eight reachable timer pairs.</summary>
    [Fact]
    public void SingleActivityGraph_MatchesTheEightStateTimedGraph()
    {
        var graph = new ActivityTransitionGraph("G", new[] { "q" }, "q", new[] { "q" })
            .AddTransition("q", C("alpha"), "q", 1, 1)
            .AddTransition("q", C("beta"), "q", 2, 3);
        var spec = Single(M("all"));
        var result = SymbolicTdesSynthesis.Synthesize(graph, spec);
        var actual = CompareTimed(result, new[] { graph.ToTimedTransitionGraph() }, new[] { spec });
        Assert.Equal(8L, actual.Size);
        Assert.Equal(Tick, Assert.Single(result.GetEnabledEvents(result.InitialState)));
        Assert.True(result.IsStateAllowed(result.InitialState));
        Assert.Equal(3, result.Statistics.BddVariables / 2);
    }

    /// <summary>Forcing a jump after one tick prevents a second tick and an unavoidable unsafe pass.</summary>
    /// <param name="algorithm">Reachability schedule used in the timed fixed point.</param>
    [Theory]
    [InlineData(SymbolicReachabilityAlgorithm.Legacy)]
    [InlineData(SymbolicReachabilityAlgorithm.Chaining)]
    [InlineData(SymbolicReachabilityAlgorithm.Saturation)]
    public void EndangeredPedestrian_OnlyAForcibleJumpSuffices(SymbolicReachabilityAlgorithm algorithm)
    {
        var jump = C("jump");
        var pass = U("pass");
        var car = new ActivityTransitionGraph("car", new[] { "near", "gone" }, "near", new[] { "gone" })
            .AddTransition("near", pass, "gone", 2, 2);
        var pedestrian = new ActivityTransitionGraph("ped", new[] { "road", "curb" }, "road", new[] { "curb" })
            .AddTransition("road", jump, "curb", 1, null);
        var wait = M("wait");
        var safe = M("safe");
        var rule = new DFA(new[] { new Transition(wait, jump, safe), new Transition(safe, pass, safe) }, wait, "rule");
        var monitor = M("clock");
        var specs = new[] { rule, new DFA(new[] { new Transition(monitor, Tick, monitor) }, monitor, "clock") };
        var graphs = new[] { car, pedestrian };
        var plants = graphs.Select(g => g.ToTimedTransitionGraph()).ToArray();
        var options = new SymbolicSynthesisOptions
        {
            ReachabilityAlgorithm = algorithm, VariableOrder = SymbolicVariableOrder.ReverseNatural,
            EdgeOrder = SymbolicEdgeOrder.ReverseModel, InitialNodeCapacity = 4, CacheSize = 4
        };
        var supervisor = SymbolicTdesSynthesis.Synthesize(graphs, specs, new[] { jump }, options: options);
        var actual = CompareTimed(supervisor, plants, specs, new[] { jump });
        Assert.True(AutomataTestHelpers.RunWord(actual, Tick, jump, Tick, pass, Tick).marked);
        Assert.False(AutomataTestHelpers.RunWord(actual, Tick, Tick).defined);
        Assert.False(AutomataTestHelpers.RunWord(actual, jump).defined);
        Assert.Equal(Tick, Assert.Single(supervisor.GetEnabledEvents(supervisor.InitialState)));
        Assert.True(supervisor.Statistics.FixpointIterations > 1);
        Assert.True(supervisor.Statistics.GarbageCollections > 1);
        var unforced = SymbolicTdesSynthesis.Synthesize(plants, specs, options: options);
        Assert.Equal(0L, CompareTimed(unforced, plants, specs).Size);
        Assert.Null(unforced.InitialState);
    }

    /// <summary>Forcibility is independent of prohibitibility and applies only to the selected clock.</summary>
    [Fact]
    public void UncontrollableLanding_PreemptsCustomTickButNotAnActivity()
    {
        var clock = C("pulse");
        var land = U("land");
        var start = M("air");
        var end = M("ground");
        var spec = new DFA(new[] { new Transition(start, land, end), new Transition(end, clock, end),
            new Transition(end, Tick, end) }, start, "deadline");
        foreach (var timeout in new[] { clock, Tick })
        {
            var plant = new DFA(new[] { new Transition(start, timeout, start), new Transition(start, land, end) },
                start, "plane");
            var sup = SymbolicTdesSynthesis.Synthesize(plant, spec, new[] { land }, clock);
            var actual = CompareTimed(sup, new[] { plant }, new[] { spec }, new[] { land }, clock);
            Assert.Equal(timeout.Equals(clock) ? 2L : 0L, actual.Size);
            if (!sup.IsEmpty) Assert.Equal(land, Assert.Single(sup.GetEnabledEvents(new[] { start, start })));
        }
    }

    /// <summary>A forcible edge loses its preemption power when its target is removed.</summary>
    [Fact]
    public void LostForcibleSuccessor_PropagatesBackThroughTick()
    {
        var f = C("force");
        var u = U("failure");
        var a = M("a");
        var b = M("b");
        var plant = new DFA(new[] { new Transition(a, Tick, a), new Transition(a, f, b),
            new Transition(b, u, b) }, a, "G");
        var spec = new DFA(new[] { new Transition(a, f, b), new Transition(b, Tick, b),
            new Transition(a, u, a) }, a, "E");
        var result = SymbolicTdesSynthesis.Synthesize(plant, spec, new[] { f });
        Assert.Equal(0L, CompareTimed(result, new[] { plant }, new[] { spec }, new[] { f }).Size);
        Assert.False(result.IsStateAllowed(new[] { a, a }));
        Assert.Empty(result.GetEnabledEvents(new[] { a, a }));
    }

    /// <summary>Excluded tick targets admit preemption; specification-only activities cannot be forced.</summary>
    [Fact]
    public void Exclusions_RequireAnActualPlantMove()
    {
        var a = M("a");
        var b = M("b");
        var stay = C("stay");
        var ghost = U("ghost");
        var plant = new DFA(new[] { new Transition(a, Tick, b), new Transition(a, stay, a) }, a, "G");
        var spec = new DFA(new[] { new Transition(a, ghost, a) }, a, "E");
        var options = new SymbolicSynthesisOptions { StateExclusions = { new SymbolicStateExclusion((plant, b)) } };
        var blocked = SymbolicTdesSynthesis.Synthesize(plant, spec, new[] { ghost }, options: options);
        Assert.True(blocked.IsEmpty);
        var allowed = SymbolicTdesSynthesis.Synthesize(plant, spec, new[] { stay }, options: options);
        Assert.Equal(stay, Assert.Single(allowed.GetEnabledEvents(allowed.InitialState)));
        Assert.False(allowed.IsStateAllowed(new[] { b, a }));
        Assert.Equal(1L, allowed.ToExplicitDfa().Size);
        Assert.Contains(ghost, allowed.ToExplicitDfa().Events);
        CompareTimed(SymbolicTdesSynthesis.Synthesize(plant, spec), new[] { plant }, new[] { spec });
    }

    /// <summary>Zero-bit encodings distinguish a marked singleton, blocking behavior and a genuinely empty DFA.</summary>
    [Fact]
    public void TimedSingletons_RespectNonblockingAndEmptyComponents()
    {
        var marked = Single(M("done"));
        var blocking = Single(new State("stuck"));
        var empty = blocking.Trim;
        var none = Array.Empty<DFA>();
        foreach (var plant in new[] { marked, blocking, empty })
        {
            var result = SymbolicTdesSynthesis.Synthesize(new[] { plant }, none);
            CompareTimed(result, new[] { plant }, none);
            Assert.Equal(plant == marked ? BigInteger.One : BigInteger.Zero, result.ReachableStateCount);
        }
        var safety = SymbolicTdesSynthesis.Synthesize(blocking, marked,
            options: new SymbolicSynthesisOptions { NonBlocking = false });
        Assert.Equal(1L, CompareTimed(safety, new[] { blocking }, new[] { marked }, nonBlocking: false).Size);
        Assert.Empty(safety.GetEnabledEvents(safety.InitialState));
        CompareTimed(SymbolicTdesSynthesis.Synthesize(marked, empty), new[] { marked }, new[] { empty });
    }

    /// <summary>Timed overloads and tuple queries reject nulls and malformed arguments.</summary>
    [Fact]
    public void TimedSynthesis_ValidatesInputs()
    {
        var g = Single(M("state"));
        var graphs = Array.Empty<ActivityTransitionGraph>();
        Assert.Throws<ArgumentNullException>(() => SymbolicTdesSynthesis.Synthesize((DFA)null!, g));
        Assert.Throws<ArgumentNullException>(() => SymbolicTdesSynthesis.Synthesize((ActivityTransitionGraph)null!, g));
        Assert.Throws<ArgumentNullException>(() => SymbolicTdesSynthesis.Synthesize(g, null!));
        Assert.Throws<ArgumentNullException>(() => SymbolicTdesSynthesis.Synthesize(new[] { g }, null!));
        Assert.Throws<ArgumentNullException>(() => SymbolicTdesSynthesis.Synthesize(new DFA[] { null! }, new[] { g }));
        Assert.Throws<ArgumentNullException>(() => SymbolicTdesSynthesis.Synthesize(g, g, new AbstractEvent[] { null! }));
        Assert.Throws<ArgumentException>(() => SymbolicTdesSynthesis.Synthesize(graphs, new[] { g }));
        var sup = SymbolicTdesSynthesis.Synthesize(g, g);
        Assert.Throws<ArgumentNullException>(() => sup.IsStateAllowed(null!));
        Assert.Throws<ArgumentNullException>(() => sup.GetEnabledEvents(new AbstractState[] { g.InitialState, null! }));
        Assert.Throws<ArgumentException>(() => sup.IsStateAllowed(Array.Empty<AbstractState>()));
        Assert.Throws<ArgumentException>(() => sup.GetEnabledEvents(new[] { M("other"), M("state") }));
        Assert.Throws<ArgumentNullException>(() => sup.ToExplicitDfa(null!));
    }

    private static void CompareReachability(params DFA[] components)
    {
        using var result = RecursiveSaturationEngine.ComputeReachable(components);
        var baseline = DFA.SymbolicMonolithicSupervisor(components, Array.Empty<DFA>(),
            new SymbolicSynthesisOptions { NonBlocking = false, VariableOrder = SymbolicVariableOrder.Natural });
        var product = components.Length == 1 ? components[0].AccessiblePart : DFA.ParallelComposition(components);
        Assert.Equal(new BigInteger(product.Size), result.StateCount);
        Assert.Equal(baseline.ReachableStateCount, result.StateCount);
        Assert.Equal(result.StateCount, result.Manager.SatCount(result.ReachableStatesBdd, result.CurrentVariables));
        Assert.True(result.SaturationCalls > 0);
        Assert.True(result.Elapsed >= TimeSpan.Zero);

        // Exhaustively compare the two predicates, including unreachable tuples. The exact count
        // above additionally rules out spurious assignments in unused binary codes.
        var explicitStates = product.States.Select(s => s.ToString()).ToHashSet();
        var states = components.Select(c => c.States.Prepend(c.InitialState).Distinct().ToArray()).ToArray();
        var tuple = new AbstractState[components.Length];
        var bits = new bool[result.Manager.VariableCount];
        void Visit(int component, int offset)
        {
            if (component == components.Length)
            {
                Assert.Equal(bits.Length, offset);
                var expected = explicitStates.Contains(new CompoundState(tuple).ToString());
                Assert.Equal(expected, baseline.IsReachable(tuple));
                Assert.Equal(expected, result.Manager.Evaluate(result.ReachableStatesBdd, bits));
                return;
            }
            var local = states[component];
            var width = 0;
            while ((1 << width) < local.Length) width++;
            for (var i = 0; i < local.Length; i++)
            {
                tuple[component] = local[i];
                for (var k = 0; k < width; k++) bits[offset + 2 * k] = (i & (1 << (width - k - 1))) != 0;
                Visit(component + 1, offset + 2 * width);
            }
        }
        Visit(0, 0);
    }

    /// <summary>A transfer line synchronizes handovers, with one circulating job and an unreachable fault.</summary>
    /// <param name="length">Number of stations in the line.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void TransferLine_ReachableBddEqualsExplicitAndSymbolicProducts(int length)
    {
        var moves = Enumerable.Range(0, length).Select(i => U("handover" + i)).ToArray();
        var stations = new List<DFA>();
        for (var i = 0; i < length; i++)
        {
            var idle = M("idle" + i);
            var busy = new State("busy" + i);
            var ready = new State("ready" + i);
            var fault = new State("fault" + i);
            var previous = moves[(i + length - 1) % length];
            stations.Add(new DFA(new[]
            {
                new Transition(idle, previous, busy), new Transition(busy, C("finish" + i), ready),
                new Transition(ready, moves[i], idle), new Transition(fault, U("repair" + i), idle)
            }, i == 0 ? busy : idle, "station" + i));
        }
        CompareReachability(stations.ToArray());
        using var result = RecursiveSaturationEngine.ComputeReachable(stations);
        Assert.Equal(new BigInteger(length == 1 ? 3 : 2 * length), result.StateCount);
        Assert.True(result.FireCalls > 0);
    }

    /// <summary>Three-state local codes leave one binary pattern unused; disconnected states remain absent.</summary>
    [Fact]
    public void DisconnectedAndUnmarkedStates_AreNotConfusedWithBlockingPruning()
    {
        var a = new State("a");
        var b = new State("b");
        var c = M("c");
        var plant = new DFA(new[] { new Transition(a, C("go"), b), new Transition(c, Tick, c) }, a, "G");
        CompareReachability(plant);
        var spec = Single(M("all"));
        var supervisor = SymbolicTdesSynthesis.Synthesize(plant, spec);
        Assert.False(supervisor.IsStateAllowed(new[] { c, spec.InitialState }));
        Assert.Equal(0L, CompareTimed(supervisor, new[] { plant }, new[] { spec }).Size);
        using var empty = RecursiveSaturationEngine.ComputeReachable(new[] { plant, Single(a).Trim });
        Assert.Equal(BddManager.False, empty.ReachableStatesBdd);
        Assert.Equal(BigInteger.Zero, empty.StateCount);
        using var singleton = RecursiveSaturationEngine.ComputeReachable(new[] { Single(a) });
        Assert.Equal(BddManager.True, singleton.ReachableStatesBdd);
        Assert.Equal(BigInteger.One, singleton.StateCount);
    }

    /// <summary>A higher firing enables a deeper event, whose result enables another higher firing.</summary>
    [Fact]
    public void Saturation_RevisitsTheParentAfterClosingNewChildren()
    {
        var bdd = new BddManager(6, 4, 4);
        var x = bdd.AddRef(bdd.Var(0));
        var y = bdd.AddRef(bdd.Var(1));
        var z = bdd.AddRef(bdd.Var(2));
        var xp = bdd.AddRef(bdd.Var(3));
        var yp = bdd.AddRef(bdd.Var(4));
        var zp = bdd.AddRef(bdd.Var(5));
        var initial = bdd.AddRef(bdd.Not(bdd.Or(x, bdd.Or(y, z))));
        // 000 -> 110 -> 111 -> 011. The last move must be tried again at the root.
        var finish = bdd.AddRef(bdd.And(z, bdd.Not(xp)));
        var start = bdd.AddRef(bdd.And(xp, yp));
        var lower = bdd.AddRef(bdd.And(y, zp));
        var engine = new RecursiveSaturationEngine(bdd);
        var current = new[] { 2, 0, 1 };
        var next = new[] { 5, 3, 4 };
        using var result = engine.ComputeReachable(initial, new[] { finish, start, lower }, current, next);
        bdd.CollectGarbage();
        var expected = bdd.AddRef(bdd.Or(initial, bdd.And(y, bdd.Or(x, z))));
        Assert.Equal(expected, result.ReachableStatesBdd);
        Assert.Equal(new BigInteger(4), result.StateCount);
        Assert.True(result.CacheHits > 0);
        Assert.Equal(new[] { 2, 0, 1 }, current);
        using var again = engine.ComputeReachable(expected, new[] { lower, finish, start }, current, next);
        Assert.Equal(expected, again.ReachableStatesBdd);
        using var unchanged = engine.ComputeReachable(initial, Array.Empty<int>(), current, next);
        Assert.Equal(initial, unchanged.ReachableStatesBdd);
    }

    /// <summary>An absent source level still has a partition; a read-only guard must not be overwritten.</summary>
    [Fact]
    public void SkippedRootAndReadOnlyGuard_KeepTheUnwrittenBit()
    {
        var bdd = new BddManager(4, 16, 8);
        var initial = bdd.AddRef(bdd.NotVar(2));
        var x = bdd.AddRef(bdd.Var(0));
        var relation = bdd.AddRef(bdd.And(x, bdd.Var(3)));
        var engine = new RecursiveSaturationEngine(bdd);
        var result = engine.ComputeReachable(initial, new[] { relation }, new[] { 0, 2 }, new[] { 1, 3 });
        bdd.DelRef(initial);
        bdd.DelRef(relation);
        bdd.DelRef(x);
        bdd.CollectGarbage();
        Assert.Equal(new BigInteger(3), result.StateCount);
        Assert.Equal(bdd.Or(bdd.Var(0), bdd.NotVar(2)), result.ReachableStatesBdd);
        result.Dispose();
        result.Dispose();
        Assert.Equal(0, bdd.CountUsedNodes());
    }

    /// <summary>Checks branch-local don't-cares against an independent full relational product.</summary>
    [Fact]
    public void ConditionalWrite_AgreesWithQuantificationAndRenaming()
    {
        // x' comes before both current variables in the physical BDD order. When x is false,
        // y' is unconstrained on that branch, although it is written by the relation as a whole.
        var bdd = new BddManager(4, 32, 8);
        var x = bdd.AddRef(bdd.Var(1));
        var y = bdd.AddRef(bdd.Var(3));
        var xp = bdd.AddRef(bdd.Var(0));
        var yp = bdd.AddRef(bdd.Var(2));
        var initial = bdd.AddRef(bdd.Not(bdd.Or(x, y)));
        var relation = bdd.AddRef(bdd.And(xp, bdd.Implies(x, yp)));
        var current = new[] { 1, 3 };
        var next = new[] { 0, 2 };
        var cube = bdd.AddRef(bdd.Cube(current));
        var swap = bdd.CreateRenaming(new Dictionary<int, int> { [0] = 1, [1] = 0, [2] = 3, [3] = 2 });
        var image = bdd.Rename(bdd.AndExists(initial, relation, cube), swap);
        var expected = bdd.AddRef(bdd.Or(initial, image));
        using var result = new RecursiveSaturationEngine(bdd).ComputeReachable(initial, new[] { relation }, current, next);
        Assert.Equal(new BigInteger(3), result.StateCount);
        Assert.Equal(expected, result.ReachableStatesBdd);
    }

    /// <summary>Counts exceed machine words without enumerating the independent Boolean product.</summary>
    [Fact]
    public void IndependentBits_ProduceAnExactBigIntegerCount()
    {
        const int width = 70;
        var bdd = new BddManager(2 * width, 16, 16);
        var current = Enumerable.Range(0, width).Select(i => 2 * i).ToArray();
        var next = current.Select(v => v + 1).ToArray();
        var initial = bdd.AddRef(bdd.Cube(current));
        var reset = next.Select(v => bdd.AddRef(bdd.NotVar(v))).ToArray();
        var engine = new RecursiveSaturationEngine(bdd);
        using var all = engine.ComputeReachable(initial, reset, current, next);
        Assert.Equal(BddManager.True, all.ReachableStatesBdd);
        Assert.Equal(BigInteger.One << width, all.StateCount);
        using var none = engine.ComputeReachable(BddManager.False, reset, current, next);
        Assert.Equal(BigInteger.Zero, none.StateCount);
        Assert.Equal(0L, none.FireCalls);
    }

    /// <summary>Validates handles, variable pairings, supports and component inputs.</summary>
    [Fact]
    public void Saturation_RejectsInvalidMappingsAndNullInputs()
    {
        var bdd = new BddManager(3, 16, 8);
        var engine = new RecursiveSaturationEngine(bdd);
        var x = new[] { 0 };
        var xp = new[] { 1 };
        var none = Array.Empty<int>();
        Assert.Throws<ArgumentNullException>(() => new RecursiveSaturationEngine(null!));
        Assert.Throws<ArgumentNullException>(() => RecursiveSaturationEngine.ComputeReachable(null!));
        Assert.Throws<ArgumentNullException>(() => RecursiveSaturationEngine.ComputeReachable(new DFA[] { null! }));
        Assert.Throws<ArgumentException>(() => RecursiveSaturationEngine.ComputeReachable(Array.Empty<DFA>()));
        Assert.Throws<ArgumentNullException>(() => engine.ComputeReachable(1, null!, x, xp));
        Assert.Throws<ArgumentNullException>(() => engine.ComputeReachable(1, none, null!, xp));
        Assert.Throws<ArgumentNullException>(() => engine.ComputeReachable(1, none, x, null!));
        Assert.Throws<ArgumentException>(() => engine.ComputeReachable(1, none, x, none));
        Assert.Throws<ArgumentException>(() => engine.ComputeReachable(1, none, x, x));
        Assert.Throws<ArgumentException>(() => engine.ComputeReachable(bdd.Var(1), none, x, xp));
        Assert.Throws<ArgumentException>(() => engine.ComputeReachable(1, new[] { bdd.Var(2) }, x, xp));
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.ComputeReachable(1, none, x, new[] { 3 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.ComputeReachable(-1, none, x, xp));
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.ComputeReachable(1, new[] { -1 }, x, xp));
    }
}
