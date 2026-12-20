# Petri Nets

A place/transition net represents resources as tokens and actions as transitions that consume and produce them. Use one when several activities can proceed independently but must sometimes compete or synchronize. In `UltraDES.PetriNets` the wiring and the starting token counts are separate, so you can test the same design with different capacities.

## Quick Example

Two jobs are waiting, but only one machine is free. A start needs both a job and the machine. Finishing returns the machine.

```csharp
using System;
using UltraDES.PetriNets;

var b = new PetriNetBuilder("Workshop")
    .Place("jobs").Place("free").Place("busy").Place("done")
    .Arc("jobs", "start").Arc("free", "start").Arc("start", "busy")
    .Arc("busy", "finish").Arc("finish", "free").Arc("finish", "done");
PetriNet net = b.Build();
Marking initial = b.CreateMarking(("jobs", 2), ("free", 1));
var start = b.GetTransition("start");
var finish = b.GetTransition("finish");
var working = net.Fire(initial, start);
Console.WriteLine($"Another start? {net.IsEnabled(working, start)}");
var final = net.Fire(working, finish, start, finish);
Console.WriteLine($"Completed: {final["done"]}");
PetriNetSystem system = net.WithInitialMarking(initial, new[] { final });
Console.WriteLine($"Accepted: {(system | start | finish | start | finish).IsMarked}");
```

The second start is disabled until the machine returns. Both jobs finish, and the run ends in the designated final marking. This final marking is also a deadlock: no transition is enabled. Whether that is a defect depends on whether the workshop should stop or keep running.

## Core Concepts & Usage Guide

### Build and fire a net

| Object | Use |
|---|---|
| `Place`, `Transition`, `Arc` | Connect unlike node types. A positive arc weight specifies how many tokens move, not a probability. |
| `PetriNetBuilder` | Declare places first so string-based `Arc` calls can infer the other endpoint. Retrieve nodes with `GetPlace` and `GetTransition`. |
| `Marking` | Create finite counts with `Marking.Of` or the builder. Missing places have zero tokens. `With` returns a changed marking. |
| `PetriNet` | Inspect `Inputs`, `Outputs` and `Weight`. Use `EnabledTransitions` to list choices and `TryFire` when a disabled action is expected. |
| `PetriNetSystem` | Bind an initial marking and optional final markings. Run transition sequences with `Start` or the pipe operator. |
| `LabeledPetriNet` | Map transitions to events. Several transitions can share a label; omitted transitions are silent. Use this for observation, diagnosis or automaton conversion. |

### Add a zero test, a reset and a capacity

A packing station needs two parts. A hold signal prevents packing, and a successful packing cycle clears the reject counter.

```csharp
using System;
using System.Collections.Generic;
using UltraDES.PetriNets;

var parts = new Place("parts");
var boxes = new Place("boxes");
var hold = new Place("hold");
var rejects = new Place("rejects");
var pack = new Transition("pack");
var basic = PetriNet.Create("Packing", new Arc(parts, pack, 2), new Arc(pack, boxes));
var station = new ExtendedPetriNet(basic,
    inhibitorArcs: new[] { new InhibitorArc(hold, pack) },
    resetArcs: new[] { new ResetArc(pack, rejects) },
    capacities: new Dictionary<Place, uint> { [boxes] = 1 });
var m = Marking.Of((parts, 4), (rejects, 3));
Console.WriteLine(station.IsEnabled(m.With(hold, 1), pack));
var next = station.Fire(m, pack);
Console.WriteLine($"Rejects: {next[rejects]}, more room: {station.IsEnabled(next, pack)}");
```

An inhibitor requires the source count to be strictly below its threshold (default one). Ordinary updates happen first, resets then set their places to zero, and the resulting marking must respect capacities. Use `station.Reachable` for this behavior. Analyzing `station.BaseNet` alone ignores the extra rules.

### Find conservation laws and rule out impossible targets

A reusable carrier alternates between empty and loaded. Can one carrier become two?

```csharp
using System;
using UltraDES.PetriNets;

var b = new PetriNetBuilder("Carrier")
    .Place("empty", out var empty).Place("loaded", out var loaded)
    .Arc("empty", "load").Arc("load", "loaded")
    .Arc("loaded", "unload").Arc("unload", "empty");
var net = b.Build();
var m0 = Marking.Of((empty, 1));
IncidenceMatrices matrices = net.Incidence();
Console.WriteLine($"Change on load: {matrices[loaded, b.GetTransition("load")]}");
Console.WriteLine($"Marked graph: {net.Classify().HasFlag(NetClass.MarkedGraph)}");
foreach (PlaceInvariant y in net.PlaceInvariants())
    Console.WriteLine($"{y}: conserved value {y.Evaluate(m0)}");
foreach (TransitionInvariant x in net.TransitionInvariants())
    Console.WriteLine($"Balanced firings: {x}");
Console.WriteLine($"Minimal siphons: {net.MinimalSiphons().Count}");
Console.WriteLine($"Minimal traps: {net.MinimalTraps().Count}");
StateEquationResult check = net.SatisfiesStateEquation(m0, Marking.Of((loaded, 2)));
Console.WriteLine(check.IsConclusive ? $"Feasible: {check.IsFeasible}" : "Undecided");
```

The sum of the two counts stays at one. Loading and unloading once balances the change. The two-token target is conclusively infeasible.

- `IncidenceMatrices` uses place rows and transition columns. `Pre` records consumption, `Post` production and `C` their difference. Use `IndexOf` rather than assuming declaration order.
- `NetClass` is a flags enum. A state machine has one input and output place per transition; a marked graph has one input and output transition per place. These flags and the choice subclasses require unit weights.
- A **siphon** cannot regain tokens once empty. A **trap** cannot lose its last token once marked. Inspect `EmptySiphons` at a suspect marking; an empty siphon need not stop unrelated work.

### Explore a bounded system exactly

```csharp
using System;
using UltraDES.PetriNets;

var b = new PetriNetBuilder("Latch")
    .Place("open").Place("closed")
    .Arc("open", "close").Arc("close", "closed")
    .Arc("closed", "release").Arc("release", "open");
var net = b.Build();
var m0 = b.CreateMarking(("open", 1));
PetriReachabilityGraph graph = net.ReachabilityGraph(m0, maxMarkings: 100);
Console.WriteLine($"{graph.MarkingCount} states, {graph.EdgeCount} firings");
foreach (var edge in graph.OutgoingEdges(m0))
    Console.WriteLine($"{edge.Transition} leads to {edge.Target}");
LivenessLevel level = net.Liveness(m0, b.GetTransition("close"));
Console.WriteLine($"Close: {level}, reversible: {net.IsReversible(m0)}");
Console.WriteLine($"Safe: {net.IsSafe(m0)}, deadlocks: {net.Deadlocks(m0).Count}");
```

The latch has two states and can always return to its start. Safety means at most one token **per place**. Deadlock freedom means something can fire at every reachable marking. Liveness is stronger: every transition can eventually fire from every reachable marking.

`LivenessLevel` distinguishes never fireable (`L0Dead`), fireable at least once (`L1`), arbitrarily many times (`L2`), infinitely often on some run (`L3`), and live (`L4Live`). On a finite graph L2 implies L3. `Unknown` and nullable Boolean results such as `IsLive` returning null mean the analysis could not decide.

### Check a threshold without enumerating every count

A producer retains its permit and adds two items on every firing. Exactly five items is impossible, but **at least** five is easy.

```csharp
using System;
using UltraDES.PetriNets;

var b = new PetriNetBuilder("Producer")
    .Place("permit").Place("items")
    .Arc("permit", "produce").Arc("produce", "permit").Arc("produce", "items", 2);
var net = b.Build();
var m0 = b.CreateMarking(("permit", 1));
var threshold = b.CreateMarking(("items", 5));
PetriCoverabilityGraph summary = net.MinimalCoverabilityGraph(m0);
Console.WriteLine($"Bounded: {summary.IsBounded}, covers five: {summary.Covers(threshold)}");
var proof = net.CheckCoverabilityBackward(m0, threshold);
if (proof.IsCoverable)
{
    var reached = net.Fire(m0, proof.WitnessSequence);
    Console.WriteLine($"{proof.WitnessSequence.Count} firings: {reached["items"]} items");
}
```

The witness reaches six. Use the forward summary for many threshold queries and `PetriBackwardCoverability` for a particular target. An omitted target place imposes no positive lower bound. In a coverability marking, a null count represents $\omega$ (unbounded growth); `HasOmega` identifies such markings.

### Avoid redundant interleavings

Two independent inspections can finish in either order. A stubborn-set search can skip an order when looking for deadlocks; an unfolding records the two occurrences as concurrent.

```csharp
using System;
using UltraDES.PetriNets;

var b = new PetriNetBuilder("Checks")
    .Place("left").Place("right").Place("Ldone").Place("Rdone")
    .Arc("left", "inspectL").Arc("inspectL", "Ldone")
    .Arc("right", "inspectR").Arc("inspectR", "Rdone");
var net = b.Build();
var m0 = b.CreateMarking(("left", 1), ("right", 1));
var reduced = net.BuildReducedReachabilityGraph(StubbornSetMode.Deadlock,
    new StubbornSetOptions { InitialMarking = m0, MaxStates = 100 });
Console.WriteLine($"Deadlocks: {reduced.DeadlockMarkings.Count}, truncated: {reduced.FullSpaceTruncated}");
var prefix = net.BuildFiniteCompletePrefix(new UnfoldingOptions { InitialMarking = m0 });
Console.WriteLine($"Concurrent: {prefix.Events[0].IsConcurrentWith(prefix.Events[1])}");
if (prefix.IsComplete && prefix.HasDeadlock(out var stopped, out var path))
    Console.WriteLine($"Stopped after {path.Count} steps at {stopped}");
```

Use `StubbornSetMode.SafetyTarget` and set `TargetMarking` for a particular intermediate state; set `CoverTarget` for a threshold. `PetriUnfolding` requires an ordinary 1-safe net. A prefix cut short by `MaxEvents` cannot certify absence of a deadlock.

### Enforce a linear constraint with a monitor

A generalized mutual exclusion constraint (GMEC) limits a weighted sum of tokens. Suppose at most one job can occupy an output station, but a job already in transit arrives uncontrollably.

```csharp
using System;
using System.Collections.Generic;
using UltraDES.PetriNets;

var b = new PetriNetBuilder("Transport")
    .Place("waiting").Place("moving").Place("output", out var output)
    .Arc("waiting", "send").Arc("send", "moving")
    .Arc("moving", "arrive").Arc("arrive", "output")
    .Arc("output", "return").Arc("return", "waiting");
var net = b.Build();
var m0 = b.CreateMarking(("waiting", 2));
var rule = new Gmec(new Dictionary<Place, int> { [output] = 1 }, 1);
var automatic = new[] { b.GetTransition("arrive") };
MonitorResult direct = net.AddMonitors(m0, rule);
Console.WriteLine($"Can we enforce it directly? {direct.IsAdmissible(automatic)}");
var revised = net.MakeAdmissible(m0, rule, automatic);
if (revised.IsFound)
{
    MonitorResult result = revised.Supervise();
    Console.WriteLine($"Revised constraint: {revised.AdmissibleConstraint}");
    Console.WriteLine($"Admissible: {result.IsAdmissible(automatic)}");
    Console.WriteLine(result.ControlledNet.IsLive(result.ControlledInitialMarking));
}
```

The direct monitor could block arrival. Counting both moving and output tokens reserves space at dispatch instead. The admissibility search in `GmecAdmissibility.cs` uses the internal `GmecAdmissibilitySolver`. Check `IsConclusive` if it finds no solution. A stronger rule can restrict more behavior than the original, so check liveness again.

### Prevent circular waits in resource-allocation nets

In a system of simple sequential processes with resources (S³PR), two processes can hold opposite resources while waiting for each other. Here each transfer releases its current resource as it acquires the next one.

```csharp
using System;
using UltraDES.PetriNets;

var b = new PetriNetBuilder("Crossing")
    .Place("A").Place("A1").Place("A2").Place("B").Place("B2").Place("B1")
    .Place("r1").Place("r2")
    .Arc("A", "a").Arc("r1", "a").Arc("a", "A1")
    .Arc("A1", "ab").Arc("r2", "ab").Arc("ab", "A2").Arc("ab", "r1")
    .Arc("A2", "endA").Arc("endA", "A").Arc("endA", "r2")
    .Arc("B", "b").Arc("r2", "b").Arc("b", "B2")
    .Arc("B2", "ba").Arc("r1", "ba").Arc("ba", "B1").Arc("ba", "r2")
    .Arc("B1", "endB").Arc("endB", "B").Arc("endB", "r1");
var net = b.Build();
var m0 = b.CreateMarking(("A", 1), ("B", 1), ("r1", 1), ("r2", 1));
var p = b.Places;
var processes = new S3prNet(net, new[] { p["A"], p["B"] },
    new[] { p["A1"], p["A2"], p["B2"], p["B1"] }, new[] { p["r1"], p["r2"] }, m0);
Console.WriteLine($"Before: {net.Deadlocks(m0).Count} deadlocks");
Console.WriteLine($"Strict minimal siphons: {processes.StrictMinimalSiphons().Count}");
S3prPreventionResult result = processes.PreventDeadlocks(verifyLiveness: true);
Console.WriteLine($"Monitors: {result.MonitorPlaces.Count}, live: {result.IsLive}");
```

The monitor prevents simultaneous occupation of A1 and B2. Inspect `ControlledSiphons`, `ComplementarySets` and `Constraints` to see how it was derived. Use this method only when the idle, operation and resource partition fits the S³PR assumptions. Verification is optional; `IsLive` is nullable.

### Diagnose a trace and check diagnosability

A test can pass normally or suffer a silent failure followed by an alarm. Diagnosis asks what happened on a given trace. Diagnosability asks whether faulty behavior can remain indistinguishable from normal behavior indefinitely.

```csharp
using System;
using System.Collections.Generic;
using UltraDES.PetriNets;
using UltraDES.PetriNets.Diagnosis;
using Event = UltraDES.Event;
using AbstractEvent = UltraDES.AbstractEvent;
using Controllability = UltraDES.Controllability;

var b = new PetriNetBuilder("Test")
    .Place("ready").Place("failed").Place("done")
    .Arc("ready", "pass").Arc("pass", "done")
    .Arc("ready", "fault").Arc("fault", "failed")
    .Arc("failed", "signal").Arc("signal", "done");
var fault = b.GetTransition("fault");
var alarm = new Event("alarm", Controllability.Uncontrollable);
var labels = new Dictionary<Transition, AbstractEvent>
{
    [b.GetTransition("pass")] = new Event("ok", Controllability.Uncontrollable),
    [b.GetTransition("signal")] = alarm
};
var observed = new LabeledPetriNet(b.Build(), labels, b.CreateMarking(("ready", 1)));
var classes = new Dictionary<string, IReadOnlyCollection<Transition>> { ["F"] = new[] { fault } };
var diagnoser = new BasisMarkingDiagnoser(observed, classes);
BasisMarkingObserver observer = diagnoser.CreateObserver();
Console.WriteLine(observer.Diagnose()["F"]);
observer.Observe(alarm);
Console.WriteLine(observer.Diagnose()["F"]);
foreach (BasisMarking state in observer.States)
    Console.WriteLine($"Silent failures in justification: {state.Count(fault)}");
BasisReachabilityGraph graph = diagnoser.BuildBasisReachabilityGraph();
Console.WriteLine(graph.Diagnose(new[] { alarm })["F"]);
var verdict = observed.CheckDiagnosability(new[] { fault });
Console.WriteLine($"Diagnosable: {verdict.IsDiagnosable}");
```

Before any observation, `FaultPossible` allows a silent failure. After the alarm every explanation requires one, so both paths report `FaultCertain`. `NoFault` rules the fault out; `FaultUncertain` means only some minimal justifications contain it. Use `Diagnose` directly for one word, the observer for a stream, or the basis graph for repeated queries.

## How the Techniques Work

**Structure.** A firing count vector $x$ must satisfy $M=M_0+Cx$ with nonnegative integer entries. The internal `StructuralIlpSolver` searches for such counts, not a legal firing order. Even a feasible `FiringCountVector` may require tokens that are unavailable at the first step. `StructuralFarkas` computes minimal semipositive invariants: $y^T C=0$ conserves $y^T M$, while $Cx=0$ balances a multiset of firings. `StructuralSiphons` searches for minimal siphons and reverses the net for traps. Enumeration can grow exponentially.

**Behavior.** Exact search stores reachable markings and firing edges. Strongly connected components reveal cycles and terminal regions. The internal `BehaviourMinimalCoverability` accelerates increasing counts to $\omega$ and prunes dominated markings. Backward search instead starts at the threshold and computes minimal predecessor requirements by subtracting production, clipping at zero and adding consumption. `PetriStubbornSets` reduces independent firing orders for a chosen property. Unfoldings represent token histories explicitly and cut off redundant continuations; enumerating all configurations can still be expensive.

**Control.** For $LM\le b$, a monitor carries the slack $b-LM$ and has incidence $-LC$. It must never need to consume a token to permit an uncontrollable firing or change its count on an unobservable firing. S³PR prevention derives constraints on operations holding resources outside a critical siphon so that it cannot empty.

**Observation.** Basis diagnosis requires an acyclic unobservable subnet and silent faults. It stores a marking and counts of hidden firings that minimally explain the observations. `PetriDiagnosabilityVerifier` instead explores pairs of runs with matching observations and tracks whether a fault occurred. A cycle with continuing faulty progress can refute diagnosability even when that progress is silent. Inspect `Witness` for the normal and faulty prefixes and cycles. Pair exploration can grow quadratically in the underlying state count.

## Practical Tips & Common Pitfalls

- Use `UltraDES.PetriNets.Marking` and `UltraDES.PetriNets.Transition` when importing the root namespace too. The automaton types with the same names mean something different.
- Start with conservation laws or coverability if boundedness is uncertain. A state limit is a resource budget, not a proof of unboundedness. Check `IsConclusive`, `FullSpaceTruncated` and `IsComplete` where applicable.
- Pass the initial marking explicitly. Stubborn-set and unfolding options otherwise start empty. When a monitor adds places, switch to the returned initial marking too.
- Do not treat an abstract coverability edge as a replayable firing sequence. Use the backward witness or an exact graph for that purpose.

## References

- T. Murata (1989). “Petri nets: Properties, analysis and applications.” *Proceedings of the IEEE* 77(4), 541–580.
- R. M. Karp and R. E. Miller (1969). “Parallel program schemata.” *Journal of Computer and System Sciences* 3(2), 147–195.
- K. Yamalidou, J. Moody, M. Lemmon and P. Antsaklis (1996). “Feedback control of Petri nets based on place invariants.” *Automatica* 32(1), 15–28.
- J. Ezpeleta, J. M. Colom and J. Martínez (1995). “A Petri net based deadlock prevention policy for flexible manufacturing systems.” *IEEE Transactions on Robotics and Automation* 11(2), 173–184.
- M. P. Cabasino, A. Giua and C. Seatzu (2010). “Fault detection for discrete event systems using Petri nets with unobservable transitions.” *Automatica* 46(9), 1531–1539.

See [References](References.md) for further reading.

## See Also

- [Timed and Stochastic Petri Nets](Timed-and-Stochastic-Petri-Nets.md)
- [Supervisory Control](Supervisory-Control.md)
- [Observer, Diagnosability and Detectability](Observer-Diagnosability-and-Detectability.md)
- [Common Interfaces, Pipe Operators and Conversions](Common-Interfaces-Pipe-Operators-and-Conversions.md)
- [Input, Output and Visualization](Input-Output-and-Visualization.md)
