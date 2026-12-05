using UltraDES;
using UltraDES.Symbolic;
using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// SymbolicMonolithicSupervisor (BDD-based synthesis, Thuijsman, Hendriks &amp; Reniers 2024, Algorithm 1) must give exactly
/// the closed loop of MonolithicSupervisor: the explicit conversion of the symbolic supervisor has the same generated and
/// marked languages and the same number of reachable states, for every variable order and edge order.
/// </summary>
[Trait("Area", "SymbolicSynthesis")]
public class SymbolicSynthesisTests
{
    private static bool IsEmptyDfa(DFA g) => g.Size == 0 || g.InitialState == null || !g.MarkedStates.Any();

    internal static SymbolicSupervisor AssertSymbolicEqualsMonolithic(
        List<DFA> plants, List<DFA> specs, SymbolicSynthesisOptions? options = null, DFA? reference = null, bool nonBlocking = true)
    {
        var mono = reference ?? DFA.MonolithicSupervisor(plants, specs, nonBlocking);
        var sym = DFA.SymbolicMonolithicSupervisor(plants, specs, options ?? new SymbolicSynthesisOptions { NonBlocking = nonBlocking });
        // without nonblocking a supervisor with no marked state is still a (nonempty) supervisor
        var monoEmpty = nonBlocking ? IsEmptyDfa(mono) : mono.Size == 0 || mono.InitialState == null;
        Assert.Equal(monoEmpty, sym.IsEmpty);
        if (!sym.IsEmpty && !monoEmpty)
        {
            var dfa = sym.ToDeterministicFiniteAutomaton();
            // the conversion keeps the whole alphabet (disabled events still synchronise in compositions)
            Assert.True(new HashSet<AbstractEvent>(plants.Concat(specs).SelectMany(g => g.Events)).SetEquals(dfa.Events));
            Assert.True(AreLanguageEquivalent(mono, dfa), "closed loop differs from MonolithicSupervisor");
            Assert.Equal(mono.States.Count(), (int)sym.ReachableStateCount);
            Assert.Equal(dfa.States.Count(), (int)sym.ReachableStateCount);
            Assert.Equal(sym.ReachableStateCount, sym.Statistics.ReachableStates);
        }
        return sym;
    }

    // ------------------------------------------------------------ classic examples

    [Fact]
    public void WonhamSmallFactory()
    {
        var f = ClassicPlants.WonhamSmallFactory();
        var sym = AssertSymbolicEqualsMonolithic(new() { f.M1, f.M2 }, new() { f.Buffer });
        Assert.False(sym.IsEmpty);
        Assert.True(sym.Statistics.BddOperationCount > 0);
        Assert.True(sym.Statistics.PeakUsedBddNodes > 0);
        Assert.True(sym.Statistics.SupervisorBddNodes >= sym.Statistics.ControlledBehaviorBddNodes);
        Assert.Equal(3, sym.Statistics.AutomatonOrder.Count);
        Assert.NotEqual(SymbolicVariableOrder.Dcsh, sym.Statistics.VariableOrderUsed);
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(4, 1)]
    [InlineData(5, 2)]
    [InlineData(7, 1)]
    public void TransferLine(int n, int capacity)
    {
        var (p, s) = CompositionalSynthesisTests.TransferLine(n, capacity);
        AssertSymbolicEqualsMonolithic(p, s);
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(5, false)]
    [InlineData(3, true)]
    [InlineData(6, true)]
    public void DiningPhilosophers(int n, bool fixedOrder)
    {
        var (p, s) = CompositionalSynthesisTests.Philosophers(n, fixedOrder);
        AssertSymbolicEqualsMonolithic(p, s);
    }

    internal static (List<DFA> plants, List<DFA> specs) ClusterTool(int n)
    {
        Event C(string x) => new(x, Controllability.Controllable);
        Event U(string x) => new(x, Controllability.Uncontrollable);
        var input = C("in"); var output = C("out");
        var ld = Enumerable.Range(0, n).Select(i => C($"ld{i}")).ToArray();
        var dn = Enumerable.Range(0, n).Select(i => U($"dn{i}")).ToArray();
        var ul = Enumerable.Range(0, n).Select(i => C($"ul{i}")).ToArray();
        State r0 = new("R0", Marking.Marked), r1 = new("R1"), r2 = new("R2");
        var rt = new List<Transition> { (r0, input, r1), (r2, output, r0) };
        for (var i = 0; i < n; i++) { rt.Add((r1, ld[i], r0)); rt.Add((r0, ul[i], r2)); }
        var plants = new List<DFA> { new(rt, r0, "Robot") };
        var specs = new List<DFA>();
        for (var i = 0; i < n; i++)
        {
            State e = new($"C{i}E", Marking.Marked), p = new($"C{i}P"), d = new($"C{i}D");
            plants.Add(new DFA(new Transition[] { (e, ld[i], p), (p, dn[i], d), (d, ul[i], e) }, e, $"C{i}"));
            State a = new($"S{i}a", Marking.Marked), b = new($"S{i}b");
            specs.Add(new DFA(new Transition[] { (a, ld[i], b), (b, ul[i], a) }, a, $"Alt{i}"));
        }
        return (plants, specs);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ClusterTool_WithRobotDeadlock(int n)
    {
        var (p, s) = ClusterTool(n);
        AssertSymbolicEqualsMonolithic(p, s);
    }

    [Fact]
    public void MachinesWithBreakdowns_LocalUncontrollableEvents()
    {
        var plants = new List<DFA>();
        for (var i = 1; i <= 2; i++)
        {
            State idle = new($"I{i}", Marking.Marked), work = new($"W{i}"), down = new($"D{i}");
            Event st = new($"s{i}", Controllability.Controllable), fi = new($"f{i}", Controllability.Uncontrollable),
                  br = new($"b{i}", Controllability.Uncontrollable), rp = new($"r{i}", Controllability.Controllable);
            plants.Add(new DFA(new Transition[] { (idle, st, work), (work, fi, idle), (work, br, down), (down, rp, idle) }, idle, $"M{i}"));
        }
        Event f1 = new("f1", Controllability.Uncontrollable), s2 = new("s2", Controllability.Controllable);
        Event b2 = new("b2", Controllability.Uncontrollable), r1 = new("r1", Controllability.Controllable), r2 = new("r2", Controllability.Controllable);
        State e = new("E", Marking.Marked), full = new("F");
        var buffer = new DFA(new Transition[] { (e, f1, full), (full, s2, e) }, e, "Buffer");
        State p0 = new("P0", Marking.Marked), p1 = new("P1");
        var priority = new DFA(new Transition[] { (p0, b2, p1), (p1, r2, p0), (p0, r1, p0), (p0, r2, p0) }, p0, "Priority");
        AssertSymbolicEqualsMonolithic(plants, new() { buffer, priority });
    }

    // ------------------------------------------------------------ empty, uncontrollable and blocking corner cases

    [Fact]
    public void UncontrollableViolationAtTheInitialState_IsEmpty()
    {
        State q0 = new("q0", Marking.Marked), q1 = new("q1", Marking.Marked), s0 = new("s0", Marking.Marked);
        Event u = new("u", Controllability.Uncontrollable), a = new("a", Controllability.Controllable);
        var plant = new DFA(new Transition[] { (q0, u, q1), (q1, a, q0) }, q0, "G");
        var spec = new DFA(new Transition[] { (s0, a, s0) }, s0, "E");
        spec = new DFA(new Transition[] { (s0, a, s0), (new State("dummy"), u, s0) }, s0, "E"); // u in the alphabet, disabled at s0
        var sym = AssertSymbolicEqualsMonolithic(new() { plant }, new() { spec });
        Assert.True(sym.IsEmpty);
        Assert.Null(sym.InitialState);
        Assert.Throws<InvalidOperationException>(() => sym.ToDeterministicFiniteAutomaton());
    }

    [Fact]
    public void BlockingThroughUncontrollableEvent_PropagatesBackwards()
    {
        // s0 -a-> s1 -u-> s2 (dead): a must be disabled; also covers the second fixpoint pass.
        State s0 = new("s0", Marking.Marked), s1 = new("s1"), s2 = new("s2"), s3 = new("s3", Marking.Marked);
        Event a = new("a", Controllability.Controllable), b = new("b", Controllability.Controllable),
              c = new("c", Controllability.Controllable), u = new("u", Controllability.Uncontrollable);
        var plant = new DFA(new Transition[] { (s0, a, s1), (s1, u, s2), (s1, b, s3), (s3, c, s0) }, s0, "G");
        var q = new State("e", Marking.Marked);
        var all = new DFA(new Transition[] { (q, a, q), (q, b, q), (q, c, q), (q, u, q) }, q, "E");
        var sym = AssertSymbolicEqualsMonolithic(new() { plant }, new() { all });
        Assert.Equal(1, (int)sym.ReachableStateCount);
        Assert.Empty(sym.EnabledEvents(new AbstractState[] { s0, q }));
        Assert.False(sym.IsEnabled(new AbstractState[] { s0, q }, a));
    }

    [Fact]
    public void BlockingCreatedByBadStateRemoval_NeedsASecondFixpointIteration()
    {
        // s0 (marked) -e-> x -d-> s1 -b-> s0, s1 -u-> dead. Pass 1 removes s1 (bad through u); only then x becomes blocking,
        // so a second nonblocking pass must remove x and disable e.
        State s0 = new("s0", Marking.Marked), x = new("x"), s1 = new("s1"), dead = new("dead");
        Event e = new("e", Controllability.Controllable), d = new("d", Controllability.Controllable),
              b = new("b", Controllability.Controllable), u = new("u", Controllability.Uncontrollable);
        var plant = new DFA(new Transition[] { (s0, e, x), (x, d, s1), (s1, b, s0), (s1, u, dead) }, s0, "G");
        var q = new State("q", Marking.Marked);
        var all = new DFA(new Transition[] { (q, e, q), (q, d, q), (q, b, q), (q, u, q) }, q, "E");
        var sym = AssertSymbolicEqualsMonolithic(new() { plant }, new() { all });
        Assert.Equal(1, (int)sym.ReachableStateCount);
        Assert.True(sym.Statistics.FixpointIterations >= 2);
    }

    [Fact]
    public void UncontrollableEventOnlyInTheSpecification_IsNotAViolation()
    {
        State q0 = new("q0", Marking.Marked), q1 = new("q1");
        Event a = new("a", Controllability.Controllable), b = new("b", Controllability.Controllable), v = new("v", Controllability.Uncontrollable);
        var plant = new DFA(new Transition[] { (q0, a, q1), (q1, b, q0) }, q0, "G");
        State e0 = new("e0", Marking.Marked), e1 = new("e1", Marking.Marked);
        var spec = new DFA(new Transition[] { (e0, a, e0), (e0, b, e0), (e0, v, e1), (e1, a, e1), (e1, b, e1) }, e0, "E");
        AssertSymbolicEqualsMonolithic(new() { plant }, new() { spec });
    }

    [Fact]
    public void QueriesFollowTheClosedLoop()
    {
        var f = ClassicPlants.WonhamSmallFactory();
        var sym = DFA.SymbolicMonolithicSupervisor(new[] { f.M1, f.M2 }, new[] { f.Buffer });
        var init = sym.InitialState!;
        Assert.Equal(3, init.Length);
        Assert.True(sym.IsReachable(init));
        Assert.True(sym.IsAllowed(init));
        foreach (var e in sym.EnabledEvents(init))
        {
            Assert.True(sym.IsEnabled(init, e));
            Assert.True(sym.TryStep(init, e, out var next));
            Assert.True(sym.IsReachable(next));
        }
        var disabled = sym.Events.Where(e => !sym.IsEnabled(init, e)).ToList();
        Assert.NotEmpty(disabled);
        Assert.False(sym.TryStep(init, disabled[0], out _));
        Assert.Throws<ArgumentException>(() => sym.IsReachable(new AbstractState[] { init[0] }));
        Assert.Throws<ArgumentNullException>(() => DFA.SymbolicMonolithicSupervisor(null!, new[] { f.Buffer }));
        Assert.Throws<InvalidOperationException>(() => DFA.SymbolicMonolithicSupervisor(Array.Empty<DFA>(), new[] { f.Buffer }));
        Assert.Throws<InvalidOperationException>(() => sym.ToDeterministicFiniteAutomaton(maxStates: 1));
    }

    // ------------------------------------------------------------ random problems, all orders

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(0, 150).Select(i => new object[] { 20261210 + i });

    [Theory, MemberData(nameof(Seeds))]
    public void RandomProblems_EqualMonolithic(int seed)
    {
        var (p, s) = CompositionalSynthesisTests.RandomProblem(seed);
        AssertSymbolicEqualsMonolithic(p, s);
    }

    public static IEnumerable<object[]> FewSeeds() => Enumerable.Range(0, 25).Select(i => new object[] { 20261210 + 7 * i });

    [Theory, MemberData(nameof(FewSeeds))]
    public void RandomProblems_EveryVariableAndEdgeOrder_GivesTheSameSupervisor(int seed)
    {
        var (p, s) = CompositionalSynthesisTests.RandomProblem(seed);
        var mono = DFA.MonolithicSupervisor(p, s);
        foreach (var vo in Enum.GetValues(typeof(SymbolicVariableOrder)).Cast<SymbolicVariableOrder>())
        foreach (var eo in Enum.GetValues(typeof(SymbolicEdgeOrder)).Cast<SymbolicEdgeOrder>())
            AssertSymbolicEqualsMonolithic(p, s, new SymbolicSynthesisOptions { VariableOrder = vo, EdgeOrder = eo, RandomSeed = seed }, mono);
    }

    [Theory, MemberData(nameof(FewSeeds))]
    public void RandomProblems_WithoutNonblocking_EqualMonolithic(int seed)
    {
        var (p, s) = CompositionalSynthesisTests.RandomProblem(seed);
        AssertSymbolicEqualsMonolithic(p, s, nonBlocking: false);
    }

    [Fact]
    public void RandomProblems_TinyNodeTable_ForcesGarbageCollection()
    {
        var collections = 0;
        foreach (var seed in Enumerable.Range(0, 20).Select(i => 20261210 + 3 * i))
        {
            var (p, s) = CompositionalSynthesisTests.RandomProblem(seed);
            var sym = AssertSymbolicEqualsMonolithic(p, s, new SymbolicSynthesisOptions { InitialNodeCapacity = 16, CacheSize = 16 });
            collections += sym.Statistics.GarbageCollections;
        }
        Assert.True(collections > 0);
    }

    // ------------------------------------------------------------ variable ordering heuristics

    [Fact]
    public void Dcsh_PicksTheLowestWeightedEventSpan_AndImprovesAShuffledLine()
    {
        var (p, s) = CompositionalSynthesisTests.TransferLine(8, 1);
        var r = new Random(5);
        var plants = p.OrderBy(_ => r.Next()).ToList();
        var specs = s.OrderBy(_ => r.Next()).ToList();
        var mono = DFA.MonolithicSupervisor(plants, specs);
        double Wes(SymbolicVariableOrder o) =>
            AssertSymbolicEqualsMonolithic(plants, specs, new SymbolicSynthesisOptions { VariableOrder = o }, mono).Statistics.WeightedEventSpan;
        var four = new[] { SymbolicVariableOrder.WeightedCuthillMcKee, SymbolicVariableOrder.ReverseWeightedCuthillMcKee,
                           SymbolicVariableOrder.Sloan, SymbolicVariableOrder.ReverseSloan }.Select(Wes).ToList();
        var dcsh = Wes(SymbolicVariableOrder.Dcsh);
        Assert.Equal(four.Min(), dcsh, 12);
        Assert.True(dcsh < Wes(SymbolicVariableOrder.Natural));
    }

    // ------------------------------------------------------------ state-exclusion requirements

    /// <summary>Explicit specification equivalent to forbidding (a in qa and b in qb): product of a and b without that pair.</summary>
    internal static DFA ExclusionAsSpecification(DFA a, DFA b, AbstractState qa, AbstractState qb)
    {
        var ma = a.Transitions.GroupBy(t => t.Origin).ToDictionary(g => g.Key, g => g.ToDictionary(t => t.Trigger, t => t.Destination));
        var mb = b.Transitions.GroupBy(t => t.Origin).ToDictionary(g => g.Key, g => g.ToDictionary(t => t.Trigger, t => t.Destination));
        var ea = new HashSet<AbstractEvent>(a.Events); var eb = new HashSet<AbstractEvent>(b.Events);
        var events = ea.Union(eb).ToList();
        var names = new Dictionary<(AbstractState, AbstractState), State>();
        State Get(AbstractState x, AbstractState y) => names.TryGetValue((x, y), out var st) ? st : names[(x, y)] = new State($"{x}|{y}", Marking.Marked);
        var ts = new List<Transition>();
        var queue = new Queue<(AbstractState, AbstractState)>();
        var start = (a.InitialState, b.InitialState);
        Get(start.Item1, start.Item2); queue.Enqueue(start);
        while (queue.Count > 0)
        {
            var (x, y) = queue.Dequeue();
            foreach (var e in events)
            {
                AbstractState? nx = x, ny = y;
                if (ea.Contains(e)) nx = ma.TryGetValue(x, out var dx) && dx.TryGetValue(e, out var tx) ? tx : null;
                if (eb.Contains(e)) ny = mb.TryGetValue(y, out var dy) && dy.TryGetValue(e, out var ty) ? ty : null;
                if (nx == null || ny == null || (nx == qa && ny == qb)) continue;
                var known = names.ContainsKey((nx, ny));
                ts.Add((Get(x, y), e, Get(nx, ny)));
                if (!known) queue.Enqueue((nx, ny));
            }
        }
        // keep every event in the alphabet even if no transition survives
        var dead = new State("excl_alphabet_sink", Marking.Marked);
        foreach (var e in events.Where(e => !ts.Any(t => t.Trigger == e))) ts.Add((dead, e, dead));
        return new DFA(ts, Get(start.Item1, start.Item2), $"Excl({a}|{b})");
    }

    [Theory]
    [InlineData(StateExclusionApplication.Efficient)]
    [InlineData(StateExclusionApplication.Naive)]
    public void MutualExclusion_OfTwoMachines_EqualsTheEquivalentSpecification(StateExclusionApplication mode)
    {
        var (p, s) = CompositionalSynthesisTests.TransferLine(3, 1);
        var w0 = p[0].States.Single(x => x.ToString() == "W0");
        var w2 = p[2].States.Single(x => x.ToString() == "W2");
        var reference = DFA.MonolithicSupervisor(p, s.Append(ExclusionAsSpecification(p[0], p[2], w0, w2)).ToList());
        var options = new SymbolicSynthesisOptions { StateExclusionApplication = mode };
        options.StateExclusions.Add(new SymbolicStateExclusion((p[0], w0), (p[2], w2)));
        var sym = AssertSymbolicEqualsMonolithic(p, s, options, reference);
        Assert.False(sym.IsEmpty);
    }

    [Theory]
    [InlineData(StateExclusionApplication.Efficient)]
    [InlineData(StateExclusionApplication.Naive)]
    public void ExclusionEnteredByAnUncontrollableEvent_MakesItsSourceBad(StateExclusionApplication mode)
    {
        // Two machines with breakdowns (b is uncontrollable); both down at once is forbidden, so the supervisor must never let
        // both work at the same time (from (W1, W2) the breakdowns cannot be prevented).
        var plants = new List<DFA>();
        for (var i = 1; i <= 2; i++)
        {
            State idle = new($"I{i}", Marking.Marked), work = new($"W{i}"), down = new($"D{i}");
            Event st = new($"s{i}", Controllability.Controllable), fi = new($"f{i}", Controllability.Uncontrollable),
                  br = new($"b{i}", Controllability.Uncontrollable), rp = new($"r{i}", Controllability.Controllable);
            plants.Add(new DFA(new Transition[] { (idle, st, work), (work, fi, idle), (work, br, down), (down, rp, idle) }, idle, $"M{i}"));
        }
        var d1 = plants[0].States.Single(x => x.ToString() == "D1");
        var d2 = plants[1].States.Single(x => x.ToString() == "D2");
        var w1 = plants[0].States.Single(x => x.ToString() == "W1");
        var w2 = plants[1].States.Single(x => x.ToString() == "W2");
        // a trivial specification over a plant event keeps the explicit reference well formed
        var q = new State("q", Marking.Marked);
        var trivial = new DFA(new Transition[] { (q, plants[0].Events.First(), q) }, q, "T");
        var reference = DFA.MonolithicSupervisor(plants, new List<DFA> { trivial, ExclusionAsSpecification(plants[0], plants[1], d1, d2) });
        var options = new SymbolicSynthesisOptions { StateExclusionApplication = mode };
        options.StateExclusions.Add(new SymbolicStateExclusion((plants[0], d1), (plants[1], d2)));
        var sym = AssertSymbolicEqualsMonolithic(plants, new List<DFA> { trivial }, options, reference);
        Assert.False(sym.IsReachable(new AbstractState[] { w1, w2, q }));
        Assert.False(sym.IsReachable(new AbstractState[] { d1, w2, q }));
    }

    [Theory, MemberData(nameof(FewSeeds))]
    public void RandomStateExclusions_BothApplications_EqualTheEquivalentSpecification(int seed)
    {
        var (p, s) = CompositionalSynthesisTests.RandomProblem(seed);
        if (p.Count < 2) return;
        var r = new Random(seed);
        var i = r.Next(p.Count); var j = (i + 1 + r.Next(p.Count - 1)) % p.Count;
        var qa = p[i].States.ElementAt(r.Next(p[i].States.Count()));
        var qb = p[j].States.ElementAt(r.Next(p[j].States.Count()));
        var initiallyForbidden = qa == p[i].InitialState && qb == p[j].InitialState;
        foreach (var mode in new[] { StateExclusionApplication.Efficient, StateExclusionApplication.Naive })
        {
            var options = new SymbolicSynthesisOptions { StateExclusionApplication = mode };
            options.StateExclusions.Add(new SymbolicStateExclusion((p[i], qa), (p[j], qb)));
            if (initiallyForbidden)
            {
                Assert.True(DFA.SymbolicMonolithicSupervisor(p, s, options).IsEmpty);
                continue;
            }
            var reference = DFA.MonolithicSupervisor(p, s.Append(ExclusionAsSpecification(p[i], p[j], qa, qb)).ToList());
            AssertSymbolicEqualsMonolithic(p, s, options, reference);
        }
    }

    [Fact]
    public void StateExclusion_InvalidArguments()
    {
        var (p, s) = CompositionalSynthesisTests.TransferLine(2, 1);
        Assert.Throws<ArgumentException>(() => new SymbolicStateExclusion());
        var stranger = CompositionalSynthesisTests.TransferLine(2, 1).plants[0];
        var options = new SymbolicSynthesisOptions();
        options.StateExclusions.Add(new SymbolicStateExclusion((stranger, stranger.InitialState)));
        Assert.Throws<ArgumentException>(() => DFA.SymbolicMonolithicSupervisor(p, s, options));
    }
}
