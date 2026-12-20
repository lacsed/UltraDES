# Observer, Diagnosability and Detectability

## Overview

An observer tracks which states are consistent with a sensor history. **Diagnosis** asks whether a fault must have happened. **Detectability** asks whether the current state can be identified. You can know a fault occurred while still being unsure which failed state the plant occupies.

Use these checks to evaluate a sensor layout before implementing a monitor.

Each example is a separate .NET 8 console program. Sections labeled **source build** use APIs present in this checkout but absent from the 3.1.2 NuGet package. Both report the same version. Follow the project-reference instructions in [Getting Started](Getting-Started.md) for those examples.

## Quick Example

A pump can trip silently. If both modes keep producing the same heartbeat, no number of heartbeats confirms the trip.

```csharp
using System;
using System.Collections.Generic;
using UltraDES;
using UltraDES.Diagnosability;

var running = new State("pump|N");
var stopped = new State("pump|Y");
var trip = new Event("trip", Controllability.Uncontrollable);
var beat = new Event("beat", Controllability.Uncontrollable);
var pump = new DeterministicFiniteAutomaton(new Transition[] {
    (running, trip, stopped), (running, beat, running), (stopped, beat, stopped)
}, running, "Pump");
var hidden = new HashSet<AbstractEvent> { trip };
var observer = DiagnosticsAlgoritms.CreateObserver(pump, hidden);
Console.WriteLine(observer.InitialState);
Console.WriteLine(DiagnosticsAlgoritms.IsDiagnosable(observer)); // False
```

The spelling `DiagnosticsAlgoritms` is intentional. These are its two public methods. In this Sampath-style diagnoser, the plant already records fault history: `N` means normal and a separate `Y` token means a fault has occurred. Keep the flag set on subsequent states. Replace the failed heartbeat with a distinct visible alarm and the two explanations separate on the next observation.

## Core Concepts & Usage Guide

### Project a language or verify an abstraction

`Projection` takes events to **remove**. The `ObserverAlgorithms` extension methods take events to **keep**. A projection always gives a visible language, but it need not preserve the ability to complete a task from every concrete prefix.

```csharp
using System;
using UltraDES;

var ready = new State("ready");
var jammed = new State("jammed");
var done = new State("done", Marking.Marked);
var jam = new Event("jam", Controllability.Uncontrollable);
var finish = new Event("finish", Controllability.Controllable);
var machine = new DeterministicFiniteAutomaton(new Transition[] {
    (ready, jam, jammed), (ready, finish, done)
}, ready, "Press");
AbstractEvent[] keep = { finish };
var projected = machine.Projection(jam);
Console.WriteLine(projected.Size);
bool ok = machine.ObserverPropertyVerify(keep, out var verifier, returnOnDead: false);
Console.WriteLine(ok); // False
foreach (var edge in verifier.Transitions) Console.WriteLine(edge);
var refined = machine.ObserverPropertySearch(keep);
Console.WriteLine(refined.InitialState);
```

The empty prefix and `jam` look alike, yet only one allows `finish`. The natural observer property requires that any projected marked completion extending the current observation can also be realized from the actual prefix.

- `ObserverPropertyVerify` returns a Boolean and an NFA verifier. By default it stops at the first violation (`DEAD`); pass `false` to continue exploring.
- `ObserverPropertySearch` iteratively gives selected hidden transitions fresh relevant labels. It returns a verifier NFA, not a minimal sensor set or a modified plant.
- For graph inspection, `ObserverAlgorithms.TarjanSCC(transitions)` groups states into strongly connected components. `StronglyConnectedComponentsAutomaton` takes a tuple of transition list and initial state plus a set of irrelevant events and returns transitions and an initial state after contraction.

### Decide how often the state must be known

Import `UltraDES.Detectability` for the Shu–Lin checks. The four predicates and `CreateDetector` take a `HashSet<AbstractEvent>` of hidden events. Each has an overload with an additional collection of possible initial states; otherwise the DFA initial state is used.

| Check | Required behavior on runs with infinitely many observations |
| --- | --- |
| `IsStronglyDetectable` | After a uniform bound, every run stays unambiguous. |
| `IsWeaklyDetectable` | Some run eventually stays unambiguous. |
| `IsStronglyPeriodicallyDetectable` | On every run, certainty returns within a bounded number of observations. |
| `IsWeaklyPeriodicallyDetectable` | On some run, certainty returns with bounded gaps. |

```csharp
using System;
using System.Collections.Generic;
using UltraDES;
using UltraDES.Detectability;

var idle = new State("idle");
var busy = new State("busy");
var start = new Event("start", Controllability.Controllable);
var tick = new Event("tick", Controllability.Uncontrollable);
var reset = new Event("reset", Controllability.Controllable);
var g = new DeterministicFiniteAutomaton(new Transition[] {
    (idle, tick, idle), (busy, tick, busy), (busy, reset, idle),
    (idle, start, busy)
}, idle, "Station");
var hidden = new HashSet<AbstractEvent>();
AbstractState[] initial = { idle, busy };
Console.WriteLine(g.IsStronglyDetectable(hidden, initial));           // False
Console.WriteLine(g.IsWeaklyDetectable(hidden, initial));             // True
Console.WriteLine(g.IsStronglyPeriodicallyDetectable(hidden, initial)); // False
Console.WriteLine(g.IsWeaklyPeriodicallyDetectable(hidden, initial));   // True
var detector = g.CreateDetector(hidden, initial);
Console.WriteLine(detector.InitialState);
```

An endless sequence of ticks never distinguishes the two starting modes. A reset reveals the current mode, and with all events visible the state remains known. Multiple possible starts do **not** turn these checks into I-detectability tests: they still ask about the current state.

### Measure diagnosis delay and compare sites (source build)

`QuantitativeDiagnosabilityAlgorithms` also exposes its checks as DFA methods. Supply the fault set separately from the hidden set. Here a silent trip is followed by one hidden step and then a visible alarm.

```csharp
using System;
using System.Collections.Generic;
using UltraDES;

var ok = new State("ok");
var tripped = new State("tripped");
var latched = new State("latched");
var trip = new Event("trip", Controllability.Uncontrollable);
var latch = new Event("latch", Controllability.Uncontrollable);
var alarm = new Event("alarm", Controllability.Uncontrollable);
var g = new DeterministicFiniteAutomaton(new Transition[] {
    (ok, trip, tripped), (tripped, latch, latched), (latched, alarm, latched)
}, ok, "Alarm");
AbstractEvent[] faults = { trip };
AbstractEvent[] hidden = { trip, latch };
int? delay = g.ComputeDiagnosisDelay(faults, hidden, out var cycle);
Console.WriteLine(delay?.ToString() ?? "Unbounded"); // 2
if (!g.IsKDiagnosable(faults, hidden, 1, out var trace))
    Console.WriteLine(string.Join(" ", trace)); // trip latch
IEnumerable<AbstractEvent>[] sites = { new[] { trip, latch, alarm }, hidden };
Console.WriteLine(g.IsCodiagnosable(faults, sites, out _)); // True
```

- `ComputeDiagnosisDelay` returns the least uniform bound in **plant events after the first fault**, including subsequent hidden steps. Zero means no ambiguous faulty prefix, including the case of no reachable fault. A null result indicates unbounded ambiguity; inspect the faulty witness for repeatable behavior.
- `IsKDiagnosable` checks a nonnegative budget. A failed check can yield a finite over-budget trace even when the minimum delay is finite.
- `IsCodiagnosable` requires at least one site. Each supplies its own **hidden** events. For each faulty execution, at least one site must eventually diagnose within a uniform bound. Different sites may succeed on different runs. Pooling their observations would answer a different question.

These are worst-case event counts and Boolean checks. There is no probability distribution, expected delay, stochastic diagnosis score or separate I-diagnosability predicate in these classes.

### Separate critical pairs or allow lookahead (source build)

Use `DelayedDetectabilityAlgorithms` through the DFA when only certain confusions matter or when a later reading can clarify an earlier state.

```csharp
using System;
using UltraDES;

AbstractState a = new State("line A");
AbstractState b = new State("line B");
AbstractState end = new State("off");
var switchLine = new Event("switch", Controllability.Controllable);
var tick = new Event("tick", Controllability.Uncontrollable);
var stop = new Event("stop", Controllability.Controllable);
var g = new DeterministicFiniteAutomaton(new Transition[] {
    (a, switchLine, b), (a, tick, a), (b, tick, b),
    (a, stop, end), (end, stop, end)
}, a, "Lines");
AbstractEvent[] hidden = { switchLine };
Console.WriteLine(g.IsDDetectable(new[] { (a, end), (b, end) }, hidden, out _)); // True
int? bound = g.ComputeMinimumDetectionDelay(hidden, out var walk);
Console.WriteLine(bound?.ToString() ?? "Unbounded");
if (!g.IsDelayedDetectable(hidden, 3, 2, out var witness))
    Console.WriteLine(string.Join(" ", witness));
```

D-detectability rules out estimates containing both members of a listed pair after a finite bound. Here the operating line can remain unknown, but neither operating mode is confused with `off`. `ComputeMinimumDetectionDelay` requires a singleton after every sufficiently long **observable** prefix. It returns zero if always certain and null if ambiguity can occur arbitrarily late.

`IsDelayedDetectable(hidden, delayK1, delayK2, out witness)` asks whether the state at a cut after at least K1 observations is uniquely determined with K2 further observations. Both bounds must be nonnegative. Two more ticks still cannot identify the line. With K2 zero, there is no lookahead.

## How the Techniques Work

1. **State estimation.** Start with all states reachable silently from the initial state. For each visible event, collect successors and close under hidden moves again. An n-state plant can have up to 2ⁿ estimates. The natural observer verifier instead contracts hidden cycles and compares continuations in pairs, including a special marking event.
2. **Twin-plant verification.** `IsDiagnosable` uses the original plant registered with the observer. Two copies synchronize visible moves and take hidden moves independently. A reachable cycle that keeps one copy faulty and the other normal, with progress by the faulty copy, disproves diagnosis. There are at most n² state pairs. The verifier is internal, not a separate factory.
3. **Quantitative verification.** Track the actual run and one fault-free explanation per site. A cycle after the fault permits arbitrarily long ambiguity. Otherwise the longest ambiguous continuation plus one gives the bound. The tuple space can grow as n raised to the number of sites plus one.
4. **Detection.** The strong test uses a detector NFA tracking singletons and pairs after the initial estimate. The weak and periodic tests inspect cycles in the full observer. For example, a cycle containing only ambiguous estimates defeats strong periodic detection. Delayed detection intersects forward estimates with states compatible with a future observation, computed backward.

## Practical Tips & Common Pitfalls

- Pass the exact observer returned by `CreateObserver` to `IsDiagnosable`. An unrelated or reloaded automaton triggers a conservative uncertain-cycle fallback that can report a false alarm.
- The state-label verifier recognizes a trimmed, case-sensitive `Y` token separated by vertical bars, including in compound states. A state named `Faulty` alone is not recognized. With no recognized fault states, the verifier returns true.
- No infinite observable run means the strong guarantee can hold vacuously. The minimum-delay check considers finite observable prefixes too. Do not infer one result from the other without checking liveness.
- No dedicated I-detectability check is exposed. To study initial-state identification, distinguish initial histories even if their current states merge.

## References

- L. Feng and W. M. Wonham (2010). “On the Computation of Natural Observers in Discrete-Event Systems.” *Discrete Event Dynamic Systems*.
- S. Shu and F. Lin (2013). “Delayed Detectability of Discrete Event Systems.” *IEEE Transactions on Automatic Control*.
- M. Sampath, R. Sengupta, S. Lafortune, K. Sinnamohideen and D. Teneketzis (1995). “Diagnosability of Discrete-Event Systems.” *IEEE Transactions on Automatic Control*.
- S. Shu, F. Lin and H. Ying (2007). “Detectability of Discrete Event Systems.” *IEEE Transactions on Automatic Control*.
- C. G. Cassandras and S. Lafortune (2008). *Introduction to Discrete Event Systems*, 2nd ed. Springer.

See [References](References.md) for further reading.

## See Also

- [Automata Modeling](Automata-Modeling.md)
- [Automata Operations and Equivalences](Automata-Operations-and-Equivalences.md)
- [Supervisory Control](Supervisory-Control.md)
- [Opacity Analysis and Enforcement](Opacity-Analysis-and-Enforcement.md)
