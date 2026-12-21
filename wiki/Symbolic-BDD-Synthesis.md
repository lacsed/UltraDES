# Symbolic BDD Synthesis

Use symbolic synthesis when local machines are easy to describe but their synchronous product is too large to enumerate. UltraDES represents sets of tuples and event relations with reduced ordered binary decision diagrams (ROBDDs). You can ask which moves are enabled without ever exporting the global graph.

## Quick Example

Two presses share a power supply. Each can start independently, but both must never run together. Exclude that combination directly and query the resulting nonblocking supervisor.

```csharp
using System;
using UltraDES;
using UltraDES.Symbolic;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var idle = new State("idle", Marking.Marked);
var busy = new State("busy");
var a = new Event("start A", Controllability.Controllable);
var b = new Event("start B", Controllability.Controllable);
DFA Press(string name, Event start)
{
    var finish = new Event("finish " + name, Controllability.Uncontrollable);
    return new DFA(new Transition[] { (idle, start, busy), (busy, finish, idle) }, idle, name);
}
var left = Press("A", a);
var right = Press("B", b);
var options = new SymbolicSynthesisOptions { NonBlocking = true };
options.StateExclusions.Add(new SymbolicStateExclusion((left, busy), (right, busy)));
var supervisor = DFA.SymbolicMonolithicSupervisor(new[] { left, right }, Array.Empty<DFA>(), options);
Console.WriteLine(supervisor.ReachableStateCount); // 3
if (!supervisor.IsEmpty && supervisor.TryStep(supervisor.InitialState, a, out var next))
    Console.WriteLine(supervisor.IsEnabled(next, b)); // False
```

The three reachable tuples are idle/idle, busy/idle and idle/busy. Finishing is uncontrollable. Once A starts, the supervisor must wait for it to finish before allowing B to start.

## Core Concepts & Usage Guide

### Choose the public entry point

| Task | API |
| --- | --- |
| Synthesize from one or more plants and zero or more specifications | `DeterministicFiniteAutomaton.SymbolicMonolithicSupervisor` returns a `SymbolicSupervisor`. |
| Configure synthesis | `SymbolicSynthesisOptions` controls ordering, reachability, exclusions and nonblocking. |
| Inspect work and results | `Statistics` returns `SymbolicSynthesisStatistics`; `ReachableStateCount` is a `BigInteger`. |
| Explore without synthesis | `RecursiveSaturationEngine.ComputeReachable` returns a disposable `RecursiveSaturationResult`. |
| Work with Boolean functions directly | `BddManager` owns integer node handles and operation caches. |

`SymbolicSynthesisEngine` and `SymbolicVariableOrdering` are internal. Configure them through options. The default `NonBlocking = true` requires a path to a marked tuple from every reachable tuple. Turn it off only if blocking behavior is acceptable.

### Compare schedules and export a small result

The machine below can jam, but a jam has no path back to marked idle. Nonblocking synthesis disables that controllable choice. Compare the exported result against explicit synthesis on a model small enough for both.

```csharp
using System;
using UltraDES;
using UltraDES.Symbolic;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var idle = new State("idle", Marking.Marked);
var busy = new State("busy");
var jam = new State("jam");
var start = new Event("start", Controllability.Controllable);
var finish = new Event("finish", Controllability.Uncontrollable);
var overload = new Event("overload", Controllability.Controllable);
var machine = new DFA(new Transition[] {
    (idle, start, busy), (busy, finish, idle), (busy, overload, jam)
}, idle, "Machine");
var plants = new[] { machine };
var ok = new State("ok", Marking.Marked);
var specs = new[] { new DFA(new Transition[] { (ok, start, ok) }, ok, "Monitor") };
var baseline = DFA.MonolithicSupervisor(plants, specs);
foreach (var schedule in Enum.GetValues<SymbolicReachabilityAlgorithm>())
{
    var options = new SymbolicSynthesisOptions {
        VariableOrder = SymbolicVariableOrder.Dcsh, ReachabilityAlgorithm = schedule
    };
    var result = DFA.SymbolicMonolithicSupervisor(plants, specs, options);
    var stats = result.Statistics;
    var graph = result.ToDeterministicFiniteAutomaton(maxStates: 100);
    Console.WriteLine($"{schedule}: {graph.Size} states, {stats.ImageOperations} images");
    Console.WriteLine($"Isomorphic: {DFA.Isomorphism(baseline, graph)}");
}
using var raw = RecursiveSaturationEngine.ComputeReachable(plants);
Console.WriteLine($"Before supervision: {raw.StateCount}"); // 3
```

`InitialState` is null for an empty result. Otherwise it is an array in `Automata` order (plants, then specifications), independent of the internal bit order. `IsAllowed` tests the synthesis predicate; `IsReachable` tests actual closed-loop reachability. Use `EnabledEvents` and `TryStep` to follow a run. Export enumerates reachable tuples and defaults to a limit of one million states.

### Check local supervisors for conflict

Two individually nonblocking controllers may need incompatible completion orders. Here each machine needs the event the other machine cannot yet perform.

```csharp
using System;
using UltraDES;
using UltraDES.Symbolic;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var a = new Event("a", Controllability.Controllable);
var b = new Event("b", Controllability.Controllable);
SymbolicSupervisor Sequence(Event first, Event second)
{
    var start = new State("start");
    var mid = new State("mid");
    var end = new State("end", Marking.Marked);
    var plant = new DFA(new Transition[] {
        (start, first, mid), (mid, second, end)
    }, start, first.ToString());
    return DFA.SymbolicMonolithicSupervisor(new[] { plant }, Array.Empty<DFA>());
}
var modules = new[] { Sequence(a, b), Sequence(b, a) };
Console.WriteLine(SymbolicSupervisor.IsConflicting(modules, out var count)); // True
Console.WriteLine(count); // 1
```

The conflict check compares reachable tuples with those that can reach joint marking. The output counts **all reachable tuples**, not just blocking ones. An empty supervisor counts as conflict. Reuse the same component instances across modules: the union identifies shared automata by reference.

### Synthesize with a preemptible tick

A dispatch must happen before the next tick. The rule includes tick in its alphabet but allows it only after dispatch. An enabled forcible dispatch makes this restriction legal.

```csharp
using System;
using UltraDES;
using UltraDES.Symbolic;
using UltraDES.Timed;

var tick = TdesSupervisoryControl.DefaultTick;
var send = new Event("send", Controllability.Controllable);
var graph = new ActivityTransitionGraph("Link", new[] { "ready", "sent" }, "ready", new[] { "sent" })
    .AddTransition("ready", send, "sent", 0, null);
var waiting = new State("waiting");
var done = new State("done", Marking.Marked);
var rule = new DeterministicFiniteAutomaton(new Transition[] {
    (waiting, send, done), (done, tick, done)
}, waiting, "Immediate dispatch");
var timed = SymbolicTdesSynthesis.Synthesize(graph, rule, new[] { send });
if (!timed.IsEmpty)
    Console.WriteLine(string.Join(", ", timed.GetEnabledEvents(timed.InitialState))); // send
```

`SymbolicTdesSynthesis.Synthesize` accepts activity graphs or already expanded timed DFAs, singly or in collections. Graphs are expanded locally before global symbolic synthesis. The returned `SymbolicTdesSupervisor` offers `IsStateAllowed` and `ToExplicitDfa`. Its BDD handles are borrowed; do not release them.

### Inspect a Boolean predicate directly

A two-bit mutual exclusion predicate admits three assignments. Protect handles you retain across allocating operations, and release the references you own.

```csharp
using System;
using UltraDES.Symbolic;

var manager = new BddManager(2);
int a = manager.AddRef(manager.Var(0));
int b = manager.AddRef(manager.Var(1));
int safe = manager.AddRef(manager.Not(manager.And(a, b)));
try
{
    Console.WriteLine(manager.SatCount(safe, new[] { 0, 1 })); // 3
    Console.WriteLine(manager.Evaluate(safe, new[] { true, true })); // False
}
finally
{
    manager.DelRef(safe);
    manager.DelRef(b);
    manager.DelRef(a);
}
```

## How the Techniques Work

An ROBDD tests bits in a fixed order. Identical subgraphs share one node, and tests with identical branches disappear. A set can therefore represent exponentially many tuples compactly, although the diagram itself can still grow exponentially. The internal **multi-terminal BDD** (`MTBDD`) serves another purpose: an adjacency implementation maps event bits to integer destination indices, with −1 for no transition. It is not a synthesis option.

The engine interleaves current and next bits for each component. It builds per-event relations, rejects invalid encodings and uncontrollable specification violations, and incorporates exclusions. It then alternates two backward searches:

1. Retain states that can reach marking within the candidate set.
2. Remove states from which uncontrollable moves can escape that set.

At convergence, controllable guards keep successors inside the result. Forward search counts what the initial tuple can actually reach. Timed synthesis also checks whether a surviving forcible move can preempt an otherwise illegal tick.

| `SymbolicReachabilityAlgorithm` | How the search progresses |
| --- | --- |
| `Legacy` | Forward BFS expands one frontier at a time; backward search uses chaining. |
| `Chaining` (default) | Each event immediately uses states discovered earlier in the sweep. |
| `Saturation` | Processes deeper events first and repeats local work to a fixed point. Try it for mostly local interactions. |

The separate recursive engine closes lower BDD levels first and caches repeated subproblems. It computes raw reachability, not controllability or nonblocking.

## Practical Tips & Common Pitfalls

- Start with `Dcsh`. It compares `WeightedCuthillMcKee`, `Sloan` and their reversals by weighted event span, favoring nearby participants. Compare with `Natural` if connected machines already sit together. Inspect `VariableOrderUsed` and `WeightedEventSpan`.
- Compare `PeakAllocatedBddNodes`, `ImageOperations` and elapsed time, not just final `SupervisorBddNodes`. A compact answer may require large intermediate diagrams.
- Use explicit synthesis for small models you need to inspect graphically. Match marking, specifications and exclusions before comparing results; equal counts alone do not prove equivalence.
- Keep handles within their owning manager and avoid concurrent operations on it. Disposing a recursive result releases its root.

## References

- S. B. Thuijsman, D. Hendriks and M. A. Reniers (2024). “Reducing the computational effort of symbolic supervisor synthesis.” *Discrete Event Dynamic Systems* 34, 689–732.
- G. Ciardo, R. Marmorstein and R. Siminiceanu (2006). “The Saturation Algorithm for Symbolic State-Space Exploration.” *International Journal on Software Tools for Technology Transfer* 8, 4–25.

To compress a synthesized symbolic supervisor—either by simplifying its guard BDDs with don't-cares or by extracting compact reduced and event-localized DFAs—see [Symbolic Supervisor Reduction](Symbolic-Supervisor-Reduction).

See [References](References) for further reading.

## See Also

- [Supervisory Control](Supervisory-Control)
- [Extended Finite Automata and Timed DES](Extended-Finite-Automata-and-Timed-DES)
- [CIF Models](CIF-Models)
- [Automata Operations and Equivalences](Automata-Operations-and-Equivalences)
