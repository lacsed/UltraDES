# Welcome to the UltraDES Wiki

UltraDES is a .NET library for discrete-event systems. Use it to model what a system can do, decide which events a controller may safely allow, or work out what a sensor trace reveals. For timing and performance questions, you can also model concurrent tasks and calculate cycle times.

**Version 3.1.2** · .NET 8 and .NET Standard 2.1 · [Getting Started](Getting-Started) · [Changelog](https://github.com/lacsed/UltraDES/blob/master/CHANGELOG.md)

## Quick Example

A press can run repeatedly, but one permit authorizes only one start. The controller can prevent a start; it cannot stop a running press from finishing. Try this in a .NET 8 console project with the `UltraDES` package.

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;
var idle = new State("Idle", Marking.Marked);
var busy = new State("Busy");
var start = new Event("start", Controllability.Controllable);
var done = new Event("done", Controllability.Uncontrollable);
var plant = new DFA(new[] { new Transition(idle, start, busy), new Transition(busy, done, idle) }, idle, "Press");
var used = new State("Used", Marking.Marked);
var spec = new DFA(new[] { new Transition(idle, start, used) }, idle, "One start");
var supervisor = DFA.MonolithicSupervisor([plant], [spec]);
Console.WriteLine(supervisor.Size);
```

The program prints **3**: idle with a permit, busy with the permit spent, and idle with the permit spent. The specification mentions only `start`, so `done` can still occur independently. Once the press finishes, the specification has no second `start` transition.

## If you want to… start here

- **Design a classical Ramadge–Wonham supervisor.** [Model a plant](Automata-Modeling) → [compose its components](Automata-Operations-and-Equivalences) → [synthesize a nonblocking controller](Supervisory-Control) or [structure it hierarchically](Hierarchical-Supervisory-Control).
- **Study security, diagnosis, or partial observation.** [Estimate possible states and detect faults](Observer-Diagnosability-and-Detectability) → [check whether an observer can infer a secret](Opacity-Analysis-and-Enforcement) → [control with limited observations](Supervisory-Control).
- **Scale up or add data and time.** [Model variables and clocks](Extended-Finite-Automata-and-Timed-DES) or [import a CIF model](CIF-Models) → [explore symbolic synthesis with binary decision diagrams](Symbolic-BDD-Synthesis).
- **Model concurrency and uncertainty.** [Track resources with places and tokens](Petri-Nets) → [add firing intervals or analyze a generalized stochastic Petri net (GSPN)](Timed-and-Stochastic-Petri-Nets).
- **Find a throughput bottleneck.** [Build a timed event graph](Timed-and-Stochastic-Petri-Nets) → [use max-plus (tropical) algebra to identify critical cycles](Max-Plus-Algebra).

## Topic guide

| Guide | What you can do |
| --- | --- |
| [Getting Started](Getting-Started) | Install the packages and run a first model. |
| [Automata Modeling](Automata-Modeling) | Define states, events, transitions, and marked behavior. |
| [Automata Operations and Equivalences](Automata-Operations-and-Equivalences) | Compose, minimize, and compare automata. |
| [Regular Expressions and Automata Learning](Regular-Expressions-and-Automata-Learning) | Construct automata from expressions or learn them from queries. |
| [Completely Reachable and Synchronizing Automata](Completely-Reachable-and-Synchronizing-Automata) | Decide complete reachability, build reset/subset/homing words, and solve synchronization games. |
| [Supervisory Control](Supervisory-Control) | Synthesize monolithic, modular, and compositional supervisors. |
| [Hierarchical Supervisory Control](Hierarchical-Supervisory-Control) | Build classic OCC/LCC, interface-based (HISC), and replicable multi-level hierarchies. |
| [Observers, Diagnosability, and Detectability](Observer-Diagnosability-and-Detectability) | Distinguish fault detection from state estimation. |
| [Repeated and Robust Fault Diagnosis](Repeated-and-Robust-Fault-Diagnosis) | Verify $\kappa$-diagnosability, $\kappa$-codiagnosability, and robust/intermittent sensor fault diagnosis. |
| [Fault Prognosis and Active Diagnosis](Fault-Prognosis-and-Active-Diagnosis) | Predict faults (disjunctive prediction, $K$-copredictability, weak prognosability) and synthesize supervisors that enforce diagnosability or prognosability. |
| [Opacity Analysis and Enforcement](Opacity-Analysis-and-Enforcement) | Test and enforce secrecy under partial observation. |
| [Opacity Obfuscation and Edit Functions](Opacity-Obfuscation-and-Edit-Functions) | Enforce opacity by shuffling, deleting, or replacing events, by edit functions with incomparable observations, and by distributed secret securing. |
| [Cyber-Attacks and Resilient Control](Cyber-Attacks-and-Resilient-Control) | Detect/mitigate cyber-attacks (GF-safe controllability), verify NA-Security, and synthesize stealthy attacks or resilient supervisors. |
| [Symbolic BDD Synthesis](Symbolic-BDD-Synthesis) | Represent large sets of states without listing every state. |
| [Symbolic Supervisor Reduction](Symbolic-Supervisor-Reduction) | Minimize BDD guards with don't-cares and extract compact reduced or localized DFAs. |
| [Fast Supervisor Reduction](Fast-Supervisor-Reduction) | Choose backward propagation or corrected FLA for supervisor reduction and localization. |
| [Extended Finite Automata and Timed DES](Extended-Finite-Automata-and-Timed-DES) | Use guards, updates, and discrete time. |
| [CIF Models](CIF-Models) | Bring CIF models into a C# workflow. |
| [Petri Nets](Petri-Nets) | Analyze reachability, invariants, deadlocks, and faults. |
| [Timed and Stochastic Petri Nets](Timed-and-Stochastic-Petri-Nets) | Analyze firing windows and compute transient or steady-state probabilities. |
| [Max-Plus Algebra](Max-Plus-Algebra) | Calculate schedules, cycle times, and throughput. |
| [Common Interfaces, Pipe Operators, and Conversions](Common-Interfaces-Pipe-Operators-and-Conversions) | Reuse algorithms across models and convert between representations. |
| [Input, Output, and Visualization](Input-Output-and-Visualization) | Save, exchange, and draw models. |

## Key conventions

- **Packages.** [UltraDES](https://www.nuget.org/packages/UltraDES/3.1.2) contains the core models and algorithms. [UltraDES.MaxPlus](https://www.nuget.org/packages/UltraDES.MaxPlus/3.1.2) adds tropical algebra and depends on the core package.
- **Names.** `DFA` is a C# alias for `UltraDES.DeterministicFiniteAutomaton`. Include the alias when copying code that uses it.
- **Immutability.** Treat states and events as values. Keep the result of transformations such as supervisor synthesis; the input plant does not become the supervisor.
- **Marking.** A marked state records an acceptable point of completion. It can still have outgoing transitions, as the idle press does.

For the theory behind each guide, browse the [topic-by-topic bibliography](References).
