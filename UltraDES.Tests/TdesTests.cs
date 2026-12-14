using UltraDES.Timed;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>
/// Timed DES in the discrete-time framework of Brandin and Wonham (IEEE TAC 1994): timed transition graphs, tick
/// preemption by forcible events, TDES controllability and supremal controllable sublanguage.
/// </summary>
[Trait("Area", "Tdes")]
public class TdesTests
{
    private static readonly Event Tick = TdesSupervisoryControl.DefaultTick;

    private static Event Ev(string name, bool controllable) =>
        new(name, controllable ? Controllability.Controllable : Controllability.Uncontrollable);

    [Fact]
    public void TimedTransitionGraph_SingleActivityExample_HasEightStates()
    {
        // G_act: one activity with self-loops alpha (1,1) and beta (2,3); the TTG has 8 states with timers
        // [t_alpha, t_beta] = [1,3],[0,2],[1,2],[0,1],[0,3],[1,1],[0,0],[1,0] (Brandin and Wonham 1994; Wonham's notes).
        var alpha = Ev("alpha", true);
        var beta = Ev("beta", true);
        var ttg = new ActivityTransitionGraph("G", new[] { "0" }, "0", new[] { "0" })
            .AddTransition("0", alpha, "0", 1, 1)
            .AddTransition("0", beta, "0", 2, 3)
            .ToTimedTransitionGraph();
        string S(int a, int b) => $"0[alpha={a},beta={b}]";
        var expectedStates = new[] { S(1, 3), S(0, 2), S(1, 2), S(0, 1), S(0, 3), S(1, 1), S(0, 0), S(1, 0) };
        Assert.Equal(expectedStates.OrderBy(x => x), ttg.States.Select(s => s.ToString()).OrderBy(x => x));
        var expectedTransitions = new[]
        {
            (S(1, 3), "tick", S(0, 2)), (S(0, 2), "alpha", S(1, 2)), (S(1, 2), "tick", S(0, 1)),
            (S(0, 1), "alpha", S(1, 1)), (S(0, 1), "beta", S(0, 3)), (S(0, 3), "alpha", S(1, 3)),
            (S(1, 1), "tick", S(0, 0)), (S(1, 1), "beta", S(1, 3)), (S(0, 0), "alpha", S(1, 0)),
            (S(0, 0), "beta", S(0, 3)), (S(1, 0), "beta", S(1, 3)),
        };
        Assert.Equal(expectedTransitions.OrderBy(t => t.ToString()),
            ttg.Transitions.Select(t => (t.Origin.ToString(), t.Trigger.ToString(), t.Destination.ToString())).OrderBy(t => t.ToString()));
        Assert.True(TdesSupervisoryControl.IsActivityLoopFree(ttg));
        Assert.Equal(S(1, 3), ttg.InitialState.ToString());
    }

    [Fact]
    public void TimedTransitionGraph_RemoteEventTimerStopsAtZero()
    {
        var j = Ev("j", true);
        var ped = new ActivityTransitionGraph("PED", new[] { "r", "c" }, "r", new[] { "c" })
            .AddTransition("r", j, "c", 1, null).ToTimedTransitionGraph();
        // r[j=1] -tick-> r[j=0] -tick-> r[j=0]; r[j=0] -j-> c[j=1] -tick-> c[j=1].
        Assert.Equal(3, ped.Size);
        Assert.True(AutomataTestHelpers.RunWord(ped, Tick, Tick, Tick, j, Tick).marked);
        Assert.False(AutomataTestHelpers.RunWord(ped, j).defined);
        Assert.False(TdesSupervisoryControl.IsActivityLoopFree(
            new ActivityTransitionGraph("L", new[] { "a" }, "a", new[] { "a" }).AddTransition("a", j, "a", 0, null).ToTimedTransitionGraph()));
    }

    private static (DFA Plant, DFA Spec, Event J, Event P) EndangeredPedestrian()
    {
        // Brandin and Wonham's endangered pedestrian: the car passes (p, uncontrollable) after exactly 2 ticks; the
        // pedestrian jumps to the curb (j, controllable and forcible) at least 1 tick after the start.
        var j = Ev("j", true);
        var p = Ev("p", false);
        var car = new ActivityTransitionGraph("CAR", new[] { "a", "g" }, "a", new[] { "g" }).AddTransition("a", p, "g", 2, 2).ToTimedTransitionGraph();
        var ped = new ActivityTransitionGraph("PED", new[] { "r", "c" }, "r", new[] { "c" }).AddTransition("r", j, "c", 1, null).ToTimedTransitionGraph();
        var plant = car.ParallelCompositionWith(ped);
        // Specification: the pedestrian must jump before the car passes.
        var s0 = new State("s0", Marking.Marked);
        var s1 = new State("s1", Marking.Marked);
        var spec = new DFA(new[]
        {
            new Transition(s0, Tick, s0), new Transition(s0, j, s1),
            new Transition(s1, Tick, s1), new Transition(s1, p, s1),
        }, s0, "JumpFirst");
        return (plant, spec, j, p);
    }

    [Fact]
    public void EndangeredPedestrian_ForcingTheJumpPreemptsTheTick()
    {
        var (plant, spec, j, p) = EndangeredPedestrian();
        var sup = TdesSupervisoryControl.SupremalControllableSublanguage(plant, spec, new[] { j });
        Assert.True(sup.Size > 0);
        Assert.True(AutomataTestHelpers.RunWord(sup, Tick, j, Tick, p).marked);
        Assert.True(AutomataTestHelpers.RunWord(sup, Tick, j, Tick, p, Tick, Tick).marked);
        Assert.False(AutomataTestHelpers.RunWord(sup, Tick, Tick).defined); // the second tick is preempted by forcing j
        Assert.False(AutomataTestHelpers.RunWord(sup, j).defined);          // j is not eligible before one tick
        Assert.True(TdesSupervisoryControl.IsControllable(plant, sup, new[] { j }));
        Assert.False(TdesSupervisoryControl.IsControllable(plant, sup, Array.Empty<AbstractEvent>()));
        var preemptions = TdesSupervisoryControl.TickPreemptions(plant, sup, new[] { j });
        Assert.Single(preemptions);
        Assert.Equal(new AbstractEvent[] { j }, preemptions[0].ForcedEvents);
        var violations = TdesSupervisoryControl.ControllabilityViolations(plant, sup, Array.Empty<AbstractEvent>());
        Assert.Single(violations);
        Assert.Equal(Tick, violations[0].Event);
    }

    [Fact]
    public void EndangeredPedestrian_WithoutForcibleEventsNoSupervisorExists()
    {
        var (plant, spec, _, _) = EndangeredPedestrian();
        var sup = TdesSupervisoryControl.SupremalControllableSublanguage(plant, spec, Array.Empty<AbstractEvent>());
        Assert.Equal(0, sup.Size);
        var mono = DFA.MonolithicSupervisor(new[] { plant }, new[] { spec }, true);
        Assert.Equal(0, mono.Size);
    }

    [Fact]
    public void MonolithicSupervisor_ComposesPlantsAndSpecifications()
    {
        var (_, spec, j, p) = EndangeredPedestrian();
        var car = new ActivityTransitionGraph("CAR", new[] { "a", "g" }, "a", new[] { "g" }).AddTransition("a", p, "g", 2, 2).ToTimedTransitionGraph();
        var ped = new ActivityTransitionGraph("PED", new[] { "r", "c" }, "r", new[] { "c" }).AddTransition("r", j, "c", 1, null).ToTimedTransitionGraph();
        var sup = TdesSupervisoryControl.MonolithicSupervisor(new[] { car, ped }, new[] { spec }, new[] { j });
        Assert.True(AutomataTestHelpers.RunWord(sup, Tick, j, Tick, p).marked);
        Assert.False(AutomataTestHelpers.RunWord(sup, Tick, Tick).defined);
    }

    [Fact]
    public void ForcibleUncontrollableEvent_CanStillPreemptTick()
    {
        // Landing (forcible but not prohibitible) must happen before the deadline imposed by the specification.
        var land = Ev("land", false);
        var plane = new ActivityTransitionGraph("Plane", new[] { "air", "ground" }, "air", new[] { "ground" })
            .AddTransition("air", land, "ground", 1, 3).ToTimedTransitionGraph();
        var s0 = new State("t0", Marking.Marked); var s1 = new State("t1", Marking.Marked); var s2 = new State("done", Marking.Marked);
        var spec = new DFA(new[] { new Transition(s0, Tick, s1), new Transition(s1, land, s2), new Transition(s0, land, s2), new Transition(s2, Tick, s2) }, s0, "LandWithinOneTick");
        Assert.Equal(0, TdesSupervisoryControl.SupremalControllableSublanguage(plane, spec, Array.Empty<AbstractEvent>()).Size);
        var sup = TdesSupervisoryControl.SupremalControllableSublanguage(plane, spec, new[] { land });
        Assert.True(AutomataTestHelpers.RunWord(sup, Tick, land, Tick).marked);
        Assert.False(AutomataTestHelpers.RunWord(sup, Tick, Tick).defined);
    }

    // ---------- Random TDES: without forcible events the result is the Ramadge-Wonham supervisor ----------

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(0, 60).Select(i => new object[] { 500 + i });

    private static DFA RandomTtg(Random rng, string name, Event[] pool)
    {
        var n = rng.Next(1, 4);
        var acts = Enumerable.Range(0, n).Select(i => name + i).ToArray();
        var atg = new ActivityTransitionGraph(name, acts, acts[0], acts.Where((_, i) => i == 0 || rng.Next(2) == 0));
        foreach (var a in acts)
            foreach (var e in pool)
                if (rng.Next(3) == 0)
                    atg.AddTransition(a, e, acts[rng.Next(n)]);
        foreach (var e in atg.Events)
        {
            var l = rng.Next(0, 3);
            atg.SetTimeBounds(e, l, rng.Next(3) == 0 ? null : l + rng.Next(0, 3));
        }
        return atg.ToTimedTransitionGraph();
    }

    private static DFA RandomSpec(Random rng, Event[] events)
    {
        var n = rng.Next(1, 4);
        var states = Enumerable.Range(0, n).Select(i => new State("e" + i, i == 0 || rng.Next(2) == 0 ? Marking.Marked : Marking.Unmarked)).ToArray();
        var ts = new List<Transition>();
        foreach (var s in states)
            foreach (var e in events)
                if (rng.Next(4) != 0) ts.Add(new Transition(s, e, states[rng.Next(n)]));
        return new DFA(ts, states[0], "E");
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomTdes_WithoutForcing_EqualsMonolithicSupervisor(int seed)
    {
        var rng = new Random(seed);
        var a = Ev("a", true); var b = Ev("b", false); var c = Ev("c", true); var d = Ev("d", false);
        var plant = RandomTtg(rng, "G", new[] { a, b }).ParallelCompositionWith(RandomTtg(rng, "H", new[] { c, d }));
        var spec = RandomSpec(rng, new[] { a, b, c, d, Tick }.Where(e => plant.Events.Contains(e)).ToArray());
        var tdes = TdesSupervisoryControl.SupremalControllableSublanguage(plant, spec, Array.Empty<AbstractEvent>());
        var rw = DFA.MonolithicSupervisor(new[] { plant }, new[] { spec }, true);
        Assert.True(AutomataTestHelpers.AreLanguageEquivalent(rw, tdes), $"seed {seed}");
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomTdes_WithForcing_IsControllableAndMorePermissive(int seed)
    {
        var rng = new Random(seed);
        var a = Ev("a", true); var b = Ev("b", false); var c = Ev("c", true); var d = Ev("d", false);
        var plant = RandomTtg(rng, "G", new[] { a, b }).ParallelCompositionWith(RandomTtg(rng, "H", new[] { c, d }));
        var spec = RandomSpec(rng, new[] { a, b, c, d, Tick }.Where(e => plant.Events.Contains(e)).ToArray());
        var forcible = new AbstractEvent[] { a, d };
        var sup = TdesSupervisoryControl.SupremalControllableSublanguage(plant, spec, forcible);
        var noForce = TdesSupervisoryControl.SupremalControllableSublanguage(plant, spec, Array.Empty<AbstractEvent>());
        if (sup.Size == 0)
        {
            Assert.Equal(0, noForce.Size);
            return;
        }
        Assert.True(TdesSupervisoryControl.IsControllable(plant, sup, forcible), $"seed {seed}");
        Assert.Equal(sup.Size, sup.Trim.Size);
        // Every word of the supervisor is a word of plant || spec, and the unforced supervisor is contained in it.
        var product = plant.ParallelCompositionWith(spec);
        Assert.True(IsSublanguage(sup, product), $"seed {seed}");
        if (noForce.Size > 0) Assert.True(IsSublanguage(noForce, sup), $"seed {seed}");
    }

    private static bool IsSublanguage(DFA small, DFA big)
    {
        var ts = AutomataTestHelpers.BuildTransitionMap(small);
        var tb = AutomataTestHelpers.BuildTransitionMap(big);
        var seen = new HashSet<(AbstractState, AbstractState)>();
        var queue = new Queue<(AbstractState, AbstractState)>();
        queue.Enqueue((small.InitialState, big.InitialState));
        seen.Add((small.InitialState, big.InitialState));
        while (queue.Count > 0)
        {
            var (x, y) = queue.Dequeue();
            if (x.IsMarked && !y.IsMarked) return false;
            foreach (var kv in ts[x])
            {
                if (!tb[y].TryGetValue(kv.Key, out var y2)) return false;
                if (seen.Add((kv.Value, y2))) queue.Enqueue((kv.Value, y2));
            }
        }
        return true;
    }
}
