using UltraDES;
using Xunit;
using UltraDES.PetriNets;
using UltraDES.Systems;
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
}
