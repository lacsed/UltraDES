# Supervisory Control

## Overview

A **plant** describes what equipment can do. A **specification** describes what it should be allowed to do. Ramadge–Wonham supervisory control theory (SCT) asks which controllable actions must be disabled to meet the specification while leaving as much freedom as possible.

Use synthesis when an interlock must anticipate an event it cannot stop. Use verification when you already have a controller.

Each example is a separate .NET 8 console program. Sections labeled **source build** use APIs present in this checkout but absent from the 3.1.2 NuGet package. Both report the same version. Follow the project-reference instructions in [Getting Started](Getting-Started) for those examples.

## Quick Example

A feeder deposits parts into a one-slot buffer. A press takes them out. Starts are controllable; once a machine starts, its completion cannot be disabled. The buffer alone would forbid a second deposit, but that decision comes too late.

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var load = new Event("load", Controllability.Controllable);
var deposit = new Event("deposit", Controllability.Uncontrollable);
var take = new Event("take", Controllability.Controllable);
var finish = new Event("finish", Controllability.Uncontrollable);
var idle = new State("idle", Marking.Marked);
var busy = new State("busy");
var empty = new State("empty", Marking.Marked);
var full = new State("full");
var feeder = new DFA(new Transition[] {
    (idle, load, busy), (busy, deposit, idle)
}, idle, "Feeder");
var press = new DFA(new Transition[] {
    (idle, take, busy), (busy, finish, idle)
}, idle, "Press");
var buffer = new DFA(new Transition[] {
    (empty, deposit, full), (full, take, empty)
}, empty, "One slot");
var plants = new[] { feeder, press };
var sup = DFA.MonolithicSupervisor(plants, new[] { buffer });
Console.WriteLine(buffer.IsControllable(plants)); // False
Console.WriteLine(sup.IsControllable(plants));    // True
Console.WriteLine($"Closed-loop states: {sup.Size}");
foreach (var (state, events) in sup.DisabledEvents(plants))
    foreach (var e in events) Console.WriteLine($"{state}: disable {e}");
```

Look for a disabled `load` when the slot is full and a disabled `take` when it is empty. The supervisor can prevent a bad deposit without ever vetoing `deposit` itself. Marking both idle states and the empty buffer defines completion of the whole line.

## Core Concepts & Usage Guide

### Check feasibility and completion separately

| Question | Call | Interpretation |
| --- | --- | --- |
| Can the candidate enforce its restrictions? | `candidate.IsControllable(plants)` | No feasible uncontrollable event is disabled. |
| Need the enum instead? | `candidate.Controllability(plants)` | `Controllability.Controllable` or `Controllability.Uncontrollable` |
| Where are decisions made? | `candidate.DisabledEvents(plants)` | Events grouped by candidate state across reachable plant/candidate pairs |
| Need both results? | `candidate.ControllabilityAndDisabledEvents(plants)` | Deconstruct the status and dictionary in one pass. |
| Can every reachable state still finish? | `!DFA.IsConflicting(components)` | Nonblocking synchronous composition |

Controllability is about **authority**. Nonblocking is about **reachability**: some continuation to a marked state must exist from every reachable state. It does not guarantee that every run will eventually finish. A controllable detour into a dead end illustrates the difference.

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var ready = new State("ready", Marking.Marked);
var stuck = new State("stuck");
var wait = new Event("wait", Controllability.Controllable);
var enter = new Event("enter", Controllability.Controllable);
var g = new DFA(new Transition[] {
    (ready, wait, ready), (ready, enter, stuck)
}, ready, "Cell");
var plants = new[] { g };
var permissive = DFA.MonolithicSupervisor(plants, plants, nonBlocking: false);
var trim = DFA.MonolithicSupervisor(plants, plants);
Console.WriteLine(DFA.IsConflicting(new[] { permissive })); // True
Console.WriteLine(DFA.IsConflicting(new[] { trim }));       // False
var (status, disabled) = trim.ControllabilityAndDisabledEvents(g);
Console.WriteLine(status);
foreach (var e in disabled[trim.InitialState]) Console.WriteLine(e); // enter
```

`MonolithicSupervisor` takes nonempty plant and specification collections. The default `nonBlocking: true` removes blocking behavior as well as uncontrollable violations. Check `Size` before using the initial state: a zero-state solution means there is no admissible nonempty behavior. An empty result can still pass the controllability check.

### Split the synthesis problem

- **Modular:** synthesize each specification against the full plant, then check the supervisors together. This is a pattern using `MonolithicSupervisor`, not a separate `ModularSupervisor` method.
- **Local modular:** `LocalModularSupervisor` starts with plants sharing events with each specification and expands transitively through shared plant events. The `out` overload returns the compound plants. Optional `conflictResolvingSupervisor` components join the final check. Unresolved conflict throws an exception.
- **Compositional:** `CompositionalModularSupervisor` expands through shared uncontrollable events after selecting the initial plants. It covers otherwise unused plants and merges conflicting modules automatically. Use it when a manual split blocks or the global product is too large.

Here two independent workstations must alternate between loading and unloading. The physical model allows either command; the specifications enforce order.

```csharp
using System;
using System.Linq;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

static (DFA Plant, DFA Spec) Station(string id)
{
    var load = new Event($"load{id}", Controllability.Controllable);
    var unload = new Event($"unload{id}", Controllability.Controllable);
    var empty = new State("empty", Marking.Marked);
    var full = new State("full");
    var plant = new DFA(new Transition[] {
        (empty, load, empty), (empty, unload, empty)
    }, empty, id);
    var spec = new DFA(new Transition[] {
        (empty, load, full), (full, unload, empty)
    }, empty, $"Order{id}");
    return (plant, spec);
}
var cells = new[] { Station("A"), Station("B") };
var plants = cells.Select(c => c.Plant).ToArray();
var specs = cells.Select(c => c.Spec).ToArray();
var modular = specs.Select(s => DFA.MonolithicSupervisor(plants, new[] { s })).ToArray();
Console.WriteLine(DFA.IsConflicting(modular)); // False
var local = DFA.LocalModularSupervisor(plants, specs, out var groups);
Console.WriteLine($"{local.Count()} controllers for {groups.Count} groups");
var parts = DFA.CompositionalModularSupervisor(plants, specs, out var stats);
Console.WriteLine($"{stats.InitialModules} -> {stats.FinalModules}, merges: {stats.Merges}");
Console.WriteLine(DFA.IsConflictingCompositional(parts, out var peak));
Console.WriteLine($"Largest check component: {peak}");
```

The compositional result is a family whose parallel composition matches the monolithic generated and marked languages. An infeasible problem returns one empty supervisor. `CompositionalSynthesisStatistics` also reports `ConflictChecks`, `LargestConflictCheckStates`, `LargestSupervisorStates` and `TotalSupervisorStates`. The sum of component sizes is not the size of their product. For a BDD-based alternative see `CompositionalModularSymbolicSupervisor` in [Symbolic BDD Synthesis](Symbolic-BDD-Synthesis).

### Reduce or distribute a supervisor

Su–Wonham reduction merges states that can make compatible decisions in the plant. Cai–Wonham localization produces controllers for individual agents. The goal is equivalent behavior **with the plant**, not identical standalone automata. Here both machines share a power supply, so their cycles must not overlap.

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var a = new Event("start A", Controllability.Controllable);
var b = new Event("start B", Controllability.Controllable);
var x = new Event("end A", Controllability.Uncontrollable);
var y = new Event("end B", Controllability.Uncontrollable);
var free = new State("free", Marking.Marked);
var busy = new State("busy");
DFA Machine(Event start, Event end, string name) => new DFA(new Transition[] {
    (free, start, busy), (busy, end, free)
}, free, name);
var agents = new[] { Machine(a, x, "A"), Machine(b, y, "B") };
var power = new DFA(new Transition[] {
    (free, a, busy), (free, b, busy), (busy, x, free), (busy, y, free)
}, free, "Power");
var plant = DFA.ParallelComposition(agents);
var sup = DFA.MonolithicSupervisor(agents, new[] { power });
var reduced = DFA.ReduceSupervisor(plant, sup);
var controllers = DFA.LocalizeSupervisor(plant, sup, agents);
Console.WriteLine($"{sup.Size} states reduced to {reduced.Size}");
foreach (var controller in controllers)
    Console.WriteLine($"{controller.Name}: {controller.Size} states");
```

Both operations require nonempty inputs. The optional `maxIt` limits merge work; reduction does not promise a minimum-state controller. Localization uses the agent's controllable events for decisions, but may need other agents' events for updates. Inspect the resulting alphabets before assigning communication channels.

For synthesis and postprocessing in one call, pass plants and specifications to `MonolithicReducedSupervisor`, `MonolithicLocalizedSupervisor`, `LocalModularReducedSupervisor` or `LocalModularLocalizedSupervisor`.

### Synthesize with hidden events (source build)

Controllability and visibility are independent. A command can be controllable even if its occurrence is not reported. Pass the **visible** alphabet to `PartialObservationSynthesis`, not the hidden set.

- **Observability** requires consistent control decisions after histories with the same observation. Ordinary observability is not generally closed under union, so there need not be a greatest observable sublanguage.
- **Normality** requires every feasible plant trace indistinguishable from an allowed trace to be allowed too. `IsNormal` checks generated behavior. `SupremalControllableNormal` also handles marked behavior and nonblocking.
- **Relative observability** compares a candidate against lookalikes in a fixed ambient language. `IsRelativelyObservable` checks both event extensions and marking. `SupremalControllableRelativelyObservable` fixes the feasible specification as the ambient language. It can retain behavior by consistently disabling a hidden controllable event.

Here a visible command arms the machine. A hidden override is then physically possible but forbidden. Normality sacrifices arming, whereas relative observability permits disabling just the override.

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var idle = new State("idle", Marking.Marked);
var armed = new State("armed", Marking.Marked);
var arm = new Event("arm", Controllability.Controllable);
var bypass = new Event("override", Controllability.Controllable);
var g = new DFA(new Transition[] {
    (idle, arm, armed), (armed, bypass, armed)
}, idle, "Circuit");
var spec = new DFA(new Transition[] { (idle, arm, armed) }, idle, "No override");
AbstractEvent[] visible = { arm };
if (!g.IsNormal(spec, visible, out var word))
    Console.WriteLine(string.Join(" ", word)); // arm override
var normal = g.SupremalControllableNormal(spec, visible);
var relative = g.SupremalControllableRelativelyObservable(spec, visible);
Console.WriteLine($"{normal.Size} vs {relative.Size}"); // 1 vs 2
Console.WriteLine(g.IsRelativelyObservable(relative, spec, visible, out _)); // True
```

A failing `IsRelativelyObservable` returns a `RelativeObservabilityWitness`. Compare `Trace` and `ConfusingTrace` after projection. `Event` identifies the inconsistent extension; null indicates a marking mismatch. Both synthesis methods also have static `PartialObservationSynthesis` overloads taking plant and specification collections followed by the visible events.

**Removing versus adding behavior.** An infimal controllable/observable superlanguage problem starts with required behavior and asks what must be added, for example unavoidable uncontrollable continuations. Supremal synthesis instead removes behavior from an upper bound. This implementation exposes neither a standalone ordinary observability predicate nor an infimal controllable/observable superlanguage constructor. Do not substitute a supremal result when required traces must be preserved.

### Check decentralized decisions (source build)

For a single controller, a one-site conjunctive check tests ordinary consistency of controllable-event decisions on generated behavior. For several controllers, `CoobservabilityAlgorithms` considers each site's information and authority separately. Give every `DecentralizedControlSite` a distinct name, a visible alphabet and the events it can control.

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;
using Rule = UltraDES.CoobservabilityArchitecture;

var safe = new State("safe", Marking.Marked);
var hot = new State("hot", Marking.Marked);
var heat = new Event("heat", Controllability.Uncontrollable);
var open = new Event("open", Controllability.Controllable);
var g = new DFA(new Transition[] {
    (safe, heat, hot), (safe, open, safe), (hot, open, hot)
}, safe, "Oven");
var spec = new DFA(new Transition[] {
    (safe, heat, hot), (safe, open, safe)
}, safe, "Interlock");
var panel = new DecentralizedControlSite("Panel", new[] { open }, new[] { open });
var sensor = new DecentralizedControlSite("Sensor", new[] { heat, open }, new[] { open });
var rule = Rule.ConjunctivePermissive;
if (!g.IsCoobservable(spec, new[] { panel }, rule, out var failure))
{
    Console.WriteLine($"Cannot decide: {failure.Event}");
    Console.WriteLine(string.Join(" ", failure.Trace));
    Console.WriteLine(string.Join(" ", failure.ConfusingTraces["Panel"]));
}
var sites = new[] { panel, sensor };
Console.WriteLine(g.IsCoobservable(spec, sites, rule)); // True
Console.WriteLine(g.IsRelativelyCoobservable(spec, spec, sites, rule, out _));
Console.WriteLine(g.IsCoobservable(spec, sites, Rule.DisjunctiveAntiPermissive));
```

The panel alone cannot tell whether heating has occurred. Under `ConjunctivePermissive`, one informed owner must be able to veto each illegal command. Under `DisjunctiveAntiPermissive`, one informed owner must be able to authorize each legal command. The sensor can do either here. Relative coobservability accepts a separate ambient language after the candidate. These checks verify a decision policy; they do not synthesize site controllers.

## How the Techniques Work

Let G be the plant, L(G) its executable traces, K the desired marked language and K̄ its prefixes. With Σᵤ the uncontrollable events, controllability requires **K̄Σᵤ ∩ L(G) ⊆ K̄**. After any allowed prefix, every physically possible uncontrollable step must remain allowed. The supremal controllable sublanguage is the union of all controllable sublanguages of K.

1. **Monolithic synthesis** synchronizes the plants and specifications. If a state would require disabling an uncontrollable step, remove it and propagate losses backward through uncontrollable predecessors. Nonblocking synthesis also removes states that cannot reach a mark. Repeat until stable. The global state count can grow as the product of component sizes.
2. **Conflict-preserving abstraction** hides events local to a component, simplifies blocking regions and merges observationally equivalent states. `IsConflictingCompositional` composes selected pairs and repeats, testing disjoint components separately. Unlike arbitrary projection, these reductions preserve the blocking question. For a hand-chosen projection, check the natural observer property before relying on projected completions; it is not itself a conflict or controllability test.
3. **Compositional synthesis** checks the local solutions together. On conflict it shrinks the conflicting group, merges the group and solves it again. In the worst case it reaches a global problem. Compare peak intermediate sizes, not just the number of merges.
4. **Partial observation** groups indistinguishable histories into estimates and enforces compatible decisions while pruning uncontrollable and blocking behavior. Estimates can be exponential in plant size. Decentralized verification searches for an actual history plus a confusing alternative for each owner of an event, so the number of joint decision makers matters.

## Practical Tips & Common Pitfalls

- Reuse event objects across models. An event absent from a component alphabet generally proceeds independently in parallel composition. To prohibit it at a particular state, include it in the alphabet but omit its transition there.
- Check the full closed loop. Individually nonblocking controllers may deadlock together. Trimming a blocking product alone can remove uncontrollable transitions and invalidate the controller.
- Do not assume local results are ordered by input agent or specification. Inspect names and alphabets. For distributed deployment, check that required observations actually reach each controller.
- A control site that can see an event but lacks authority over the command cannot veto it. Check controllability separately from coobservability.

## References

- S. Mohajerani, R. Malik and M. Fabian (2014). “A Framework for Compositional Synthesis of Modular Nonblocking Supervisors.” *IEEE Transactions on Automatic Control*.
- P. J. Ramadge and W. M. Wonham (1987). “Supervisory Control of a Class of Discrete Event Processes.” *SIAM Journal on Control and Optimization*.
- R. Su and W. M. Wonham (2004). “Supervisor Reduction for Discrete-Event Systems.” *Discrete Event Dynamic Systems*.
- K. Cai and W. M. Wonham (2010). “Supervisor Localization: A Top-Down Approach to Distributed Control of Discrete-Event Systems.” *IEEE Transactions on Automatic Control*.
- K. Cai, R. Zhang and W. M. Wonham (2015). “Relative Observability of Discrete-Event Systems and Its Supremal Sublanguages.” *IEEE Transactions on Automatic Control*.

See [References](References) for further reading.

## See Also

- [Hierarchical Supervisory Control](Hierarchical-Supervisory-Control)
- [Automata Modeling](Automata-Modeling)
- [Automata Operations and Equivalences](Automata-Operations-and-Equivalences)
- [Observer, Diagnosability and Detectability](Observer-Diagnosability-and-Detectability)
- [Symbolic BDD Synthesis](Symbolic-BDD-Synthesis)
- [Extended Finite Automata and Timed DES](Extended-Finite-Automata-and-Timed-DES)
