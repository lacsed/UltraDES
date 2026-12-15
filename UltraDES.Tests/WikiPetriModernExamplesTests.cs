using UltraDES;
using Xunit;
using UltraDES.PetriNets;
using UltraDES.Systems;
using UltraDES.PetriNets.Diagnosis;
using UltraDES.PetriNets.Stochastic;
using PetriMarking = UltraDES.PetriNets.Marking;
using PetriTransition = UltraDES.PetriNets.Transition;

namespace UltraDES.Tests;

/// <summary>
/// The code samples of wiki/Petri-nets.md and wiki/Pipe-operators-and-common-interfaces.md, kept here so they
/// always compile and stay correct.
/// </summary>
public class WikiPetriModernExamplesTests
{
    [Fact]
    public void PipeOperators_OnAutomata()
    {
        var idle = new State("idle", UltraDES.Marking.Marked);
        var busy = new State("busy", UltraDES.Marking.Unmarked);
        var start = new Event("start", Controllability.Controllable);
        var finish = new Event("finish", Controllability.Uncontrollable);
        var machine = new DeterministicFiniteAutomaton(
            new[] { new UltraDES.Transition(idle, start, busy), new UltraDES.Transition(busy, finish, idle) }, idle, "M");

        var run = machine.Start() | start | finish;          // lenient
        Assert.True(run is { IsDefined: true, IsMarked: true });
        Assert.Equal(idle, run.State);

        var stuck = machine | start | start;                  // second start is undefined
        Assert.False(stuck.IsDefined);
        Assert.Equal(start, stuck.FailedLabel);
        Assert.Single(stuck.Trace);

        Assert.Throws<UndefinedTransitionException>(() => _ = machine >> start >> start); // strict

        Assert.Equal(busy, machine.Execute(start, finish, start));
        Assert.True(machine.TryExecute([start, finish], out var last));
        Assert.Equal(idle, last);

        var (state, defined) = machine.Start() | start;
        Assert.True(defined);
        Assert.Equal(busy, state);
    }

    [Fact]
    public void CommonInterfaces_GenericAlgorithms()
    {
        var idle = new State("idle", UltraDES.Marking.Marked);
        var busy = new State("busy", UltraDES.Marking.Unmarked);
        var start = new Event("start", Controllability.Controllable);
        var finish = new Event("finish", Controllability.Uncontrollable);
        var machine = new DeterministicFiniteAutomaton(
            new[] { new UltraDES.Transition(idle, start, busy), new UltraDES.Transition(busy, finish, idle) }, idle, "M");

        IDiscreteEventSystem<AbstractState> system = machine;
        Assert.Equal(2, system.Reachable().Count);
        Assert.True(system.IsNonblocking());
        Assert.True(system.Accepts(start, finish));
        Assert.False(system.Accepts(start));
        Assert.True(system.Generates(start));
    }

    [Fact]
    public void PetriNets_PipeAndAnalysis()
    {
        // Mutual exclusion: two processes share one resource.
        var net = new PetriNetBuilder("mutex")
            .Place("idle1").Place("cs1").Place("idle2").Place("cs2").Place("free")
            .Arc("idle1", "enter1").Arc("free", "enter1").Arc("enter1", "cs1")
            .Arc("cs1", "exit1").Arc("exit1", "idle1").Arc("exit1", "free")
            .Arc("idle2", "enter2").Arc("free", "enter2").Arc("enter2", "cs2")
            .Arc("cs2", "exit2").Arc("exit2", "idle2").Arc("exit2", "free")
            .Build();
        var p = net.Places.ToDictionary(x => x.ToString());
        var t = net.Transitions.ToDictionary(x => x.ToString());
        var m0 = PetriMarking.Of((p["idle1"], 1), (p["idle2"], 1), (p["free"], 1));

        var run = net.Start(m0) | t["enter1"] | t["exit1"] | t["enter2"];
        Assert.True(run.IsDefined);
        Assert.Equal(1u, run.State[p["cs2"]]);
        Assert.False((net.Start(m0) | t["enter1"] | t["enter2"]).IsDefined);   // mutual exclusion
        Assert.Equal(net.Fire(m0, t["enter1"], t["exit1"]), net.Fire(m0, new[] { t["enter1"], t["exit1"] }));

        // Structure
        Assert.Contains(net.PlaceInvariants(), y => y.Support.Count() == 3 && y.Evaluate(m0) == 1); // cs1 + cs2 + free = 1
        Assert.True(net.IsConservative());
        Assert.True(net.Classify().HasFlag(NetClass.Ordinary));
        Assert.True(net.SatisfiesStateEquation(m0, run.State).IsFeasible);

        // Behaviour
        Assert.True(net.IsSafe(m0));
        Assert.True(net.IsLive(m0));
        Assert.True(net.IsReversible(m0));
        Assert.Equal(3, net.ReachabilityGraph(m0).Markings.Count());

        // GMEC M(cs1) + M(idle2) <= 1: process 1 may use the resource only while process 2 is not idle
        var gmec = new Gmec(new Dictionary<Place, int> { [p["cs1"]] = 1, [p["idle2"]] = 1 }, 1);
        var controlled = net.AddMonitors(m0, gmec);
        Assert.Single(controlled.MonitorPlaces);
        Assert.True(controlled.IsAdmissible(uncontrollable: new[] { t["exit1"] }));
        Assert.False(controlled.IsAdmissible(uncontrollable: new[] { t["exit2"] }));   // the monitor would have to block exit2
    }

    [Fact]
    public void LabeledNets_ToAutomaton()
    {
        var b0 = new Place("empty"); var b1 = new Place("full");
        var put = new PetriTransition("put"); var get = new PetriTransition("get");
        var net = new PetriNet(new (Node, Node, uint)[] { (b0, put, 1), (put, b1, 1), (b1, get, 1), (get, b0, 1) }, "buffer");
        var e1 = new Event("put", Controllability.Controllable);
        var e2 = new Event("get", Controllability.Uncontrollable);
        var labelled = new LabeledPetriNet(net,
            new Dictionary<PetriTransition, AbstractEvent> { [put] = e1, [get] = e2 },
            PetriMarking.Of((b0, 1)));

        var dfa = labelled.ToDeterministicFiniteAutomaton();
        Assert.Equal(2, dfa.States.Count());
        Assert.Equal(dfa.States.Count(), dfa.ToPetriNet().ToDeterministicFiniteAutomaton().States.Count());
    }

    [Fact]
    public void Gmec_MakeAdmissible()
    {
        // Ring p1 -> t1 -> p2 -> t2 -> p3 -> t3 -> p4 -> t4 -> p1 with uncontrollable t2 and t3.
        var ring = new PetriNetBuilder("ring")
            .Place("p1").Place("p2").Place("p3").Place("p4")
            .Arc("p1", "t1").Arc("t1", "p2").Arc("p2", "t2").Arc("t2", "p3")
            .Arc("p3", "t3").Arc("t3", "p4").Arc("p4", "t4").Arc("t4", "p1")
            .Build();
        var p = ring.Places.ToDictionary(x => x.ToString());
        var t = ring.Transitions.ToDictionary(x => x.ToString());
        var m0 = PetriMarking.Of((p["p1"], 2));
        var uncontrollable = new[] { t["t2"], t["t3"] };

        var gmec = new Gmec(new Dictionary<Place, int> { [p["p4"]] = 1 }, 1);           // M(p4) <= 1
        Assert.False(ring.AddMonitors(m0, gmec).IsAdmissible(uncontrollable));

        AdmissibleGmecResult result = ring.MakeAdmissible(m0, gmec, uncontrollable);
        Assert.True(result.IsFound);
        Assert.Equal(new Gmec(new Dictionary<Place, int> { [p["p2"]] = 1, [p["p3"]] = 1, [p["p4"]] = 1 }, 1),
            result.AdmissibleConstraint);                                               // M(p2) + M(p3) + M(p4) <= 1
        Assert.True(result.Supervise().IsAdmissible(uncontrollable));

        var controlled = ring.AddAdmissibleMonitors(m0, uncontrollable, null, gmec);
        Assert.Single(controlled.MonitorPlaces);
    }

    [Fact]
    public void Diagnosis_BasisMarkings()
    {
        // p0 -a-> p1, or p0 -f (silent fault)-> p2 -b-> p3.
        var net = new PetriNetBuilder("faulty")
            .Place("p0").Place("p1").Place("p2").Place("p3")
            .Arc("p0", "ta").Arc("ta", "p1").Arc("p0", "f").Arc("f", "p2").Arc("p2", "tb").Arc("tb", "p3")
            .Build();
        var p = net.Places.ToDictionary(x => x.ToString());
        var t = net.Transitions.ToDictionary(x => x.ToString());
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var labelled = new LabeledPetriNet(net,
            new Dictionary<PetriTransition, AbstractEvent> { [t["ta"]] = a, [t["tb"]] = b },   // f is unlabelled
            PetriMarking.Of((p["p0"], 1)));

        var diagnoser = new BasisMarkingDiagnoser(labelled,
            new Dictionary<string, IReadOnlyCollection<PetriTransition>> { ["F"] = new[] { t["f"] } });

        Assert.Equal(DiagnosisState.FaultPossible, diagnoser.Diagnose(Array.Empty<AbstractEvent>())["F"]);
        Assert.Equal(DiagnosisState.NoFault, diagnoser.Diagnose(new[] { a })["F"]);
        Assert.Equal(DiagnosisState.FaultCertain, diagnoser.Diagnose(new[] { b })["F"]);

        var observer = diagnoser.CreateObserver();
        observer.Observe(b);
        Assert.Equal(DiagnosisState.FaultCertain, observer.Diagnose()["F"]);
        Assert.Equal(diagnoser.Diagnose(new[] { b })["F"], diagnoser.BuildBasisReachabilityGraph().Diagnose(new[] { b })["F"]);
    }

    [Fact]
    public void S3pr_DeadlockPrevention()
    {
        // Two processes use resources r1 and r2 in opposite orders.
        var net = new PetriNetBuilder("s3pr")
            .Place("p10").Place("p11").Place("p12").Place("p20").Place("p21").Place("p22").Place("r1").Place("r2")
            .Arc("p10", "t11").Arc("r1", "t11").Arc("t11", "p11")
            .Arc("p11", "t12").Arc("r2", "t12").Arc("t12", "p12").Arc("t12", "r1")
            .Arc("p12", "t13").Arc("t13", "p10").Arc("t13", "r2")
            .Arc("p20", "t21").Arc("r2", "t21").Arc("t21", "p21")
            .Arc("p21", "t22").Arc("r1", "t22").Arc("t22", "p22").Arc("t22", "r2")
            .Arc("p22", "t23").Arc("t23", "p20").Arc("t23", "r1")
            .Build();
        var p = net.Places.ToDictionary(x => x.ToString());
        var m0 = PetriMarking.Of((p["p10"], 1), (p["p20"], 1), (p["r1"], 1), (p["r2"], 1));
        Assert.False(net.IsDeadlockFree(m0));

        var s3pr = new S3prNet(net,
            idlePlaces: new[] { p["p10"], p["p20"] },
            operationPlaces: new[] { p["p11"], p["p12"], p["p21"], p["p22"] },
            resourcePlaces: new[] { p["r1"], p["r2"] },
            m0);
        Assert.Single(s3pr.StrictMinimalSiphons());                                     // {p12, p22, r1, r2}

        S3prPreventionResult result = s3pr.PreventDeadlocks(verifyLiveness: true);
        Assert.Single(result.MonitorPlaces);                                            // M(p11) + M(p21) <= 1
        Assert.True(result.IsLive);
    }

    [Fact]
    public void Gspn_SteadyState()
    {
        // A machine fails with rate 1 and is repaired with rate 3.
        var net = new PetriNetBuilder("machine")
            .Place("up").Place("down")
            .Arc("up", "fail").Arc("fail", "down").Arc("down", "repair").Arc("repair", "up")
            .Build();
        var p = net.Places.ToDictionary(x => x.ToString());
        var t = net.Transitions.ToDictionary(x => x.ToString());

        var gspn = new GeneralizedStochasticPetriNet(net)
            .WithTimedTransition(t["fail"], rate: 1.0)
            .WithTimedTransition(t["repair"], rate: 3.0);
        GspnSolution solution = gspn.Solve(PetriMarking.Of((p["up"], 1)));

        Assert.Equal(0.75, solution.MeanTokens(p["up"]), 9);                           // mu / (lambda + mu)
        Assert.Equal(0.75, solution.Throughput(t["fail"]), 9);                          // lambda * P(up)
        Assert.Equal(2, solution.Chain.StateCount);
    }

    [Fact]
    public void ModelConversions()
    {
        // Petri net -> DFA through the reachability graph (transition names become controllable events).
        var net = new PetriNetBuilder("buffer")
            .Place("empty").Place("full")
            .Arc("empty", "put").Arc("put", "full").Arc("full", "get").Arc("get", "empty")
            .Build();
        var p = net.Places.ToDictionary(x => x.ToString());
        var m0 = PetriMarking.Of((p["empty"], 1));
        DeterministicFiniteAutomaton g = net.ToDeterministicFiniteAutomaton(m0, maxMarkings: 10_000);
        Assert.Equal(2, g.States.Count());
        Assert.Equal(g.States.Count(), g.ToNondeterministicFiniteAutomaton().ToDeterministicFiniteAutomaton().States.Count());

        // DFA plant and specification -> EFA system -> the same supervisor as the DFA synthesis.
        var i = new State("i", UltraDES.Marking.Marked); var w = new State("w", UltraDES.Marking.Unmarked);
        var a = new Event("a", Controllability.Controllable); var b = new Event("b", Controllability.Uncontrollable);
        var c = new Event("c", Controllability.Controllable);
        var plant = new DeterministicFiniteAutomaton(new[]
        {
            new UltraDES.Transition(i, a, w), new UltraDES.Transition(w, b, i), new UltraDES.Transition(i, c, i)
        }, i, "G");
        var s0 = new State("s0", UltraDES.Marking.Marked); var s1 = new State("s1", UltraDES.Marking.Marked);
        var spec = new DeterministicFiniteAutomaton(new[]
        {
            new UltraDES.Transition(s0, a, s1), new UltraDES.Transition(s1, c, s0), new UltraDES.Transition(s1, b, s1)
        }, s0, "E");
        var system = UltraDES.Efa.EfaSystem.FromAutomata(new[] { plant }, new[] { spec });
        var viaEfa = system.FlattenedMonolithicSupervisor();
        var viaDfa = DeterministicFiniteAutomaton.MonolithicSupervisor(new[] { plant }, new[] { spec });
        Assert.Equal(viaDfa.Size, viaEfa.Size);

        // Timed event graph <-> marked graph.
        var t1 = new PetriTransition("t1"); var t2 = new PetriTransition("t2");
        var teg = TimedEventGraph.FromArcs(new[] { (t1, t2, 3.0, 0u), (t2, t1, 1.0, 1u) });
        var (markedGraph, marking) = teg.ToPetriNet();
        Assert.True(markedGraph.IsMarkedGraph());
        var again = TimedEventGraph.FromPetriNet(markedGraph, marking,
            teg.Places.ToDictionary(x => x, x => teg.HoldingTime(x)));
        Assert.Equal(teg.Arcs.Count, again.Arcs.Count);
    }
}
