# Automata Modeling

An automaton records what can happen next and which states represent completion. Choose a deterministic finite automaton (DFA) for a controller with a unique response to each enabled event, a nondeterministic finite automaton (NFA) for alternative runs, or a Büchi automaton for requirements about infinite behavior.

## Quick Example

A test bench accepts a start command only when idle. Completion is a sensor event, not another command. Run this as a .NET 8 console program with the [core package](Getting-Started.md).

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var idle = new State("idle", Marking.Marked);
var testing = new State("testing");
var start = new Event("start", Controllability.Controllable);
var done = new Event("done", Controllability.Uncontrollable);
var bench = new DFA(new[] {
    new Transition(idle, start, testing),
    new Transition(testing, done, idle)
}, idle, "Bench");

Console.WriteLine(bench.Start().Then(start, done).IsMarked); // True
Console.WriteLine(bench.Start().Then(start, start).IsDefined); // False
foreach (var e in bench.EnabledEvents(testing))
    Console.WriteLine(e); // done
```

The missing second `start` edge matters. A DFA may be partial: each state and event pair has **at most** one destination. An absent edge means disabled, not “stay here.”

## Core Concepts & Usage Guide

### Choose states and markers

| Type or member | How to use it |
| --- | --- |
| `AbstractState` | Common type for single and compound states. Use `IsMarked` to inspect acceptance. |
| `State` | Supply an alias and optionally `Marking.Marked`. The default is `Marking.Unmarked`. Equality uses both alias and marking. |
| `ToMarked`, `ToUnmarked` | Get a state with the requested marking. These properties do not change existing transitions. |
| `CompoundState` | Store ordered component states in `S`. By default all must be marked. Pass `allMarked: false` for “any” or supply an explicit `Marking`. |
| `Flatten` | Get a single state with the compound display name and marking, losing the component structure. |

Two different questions yield different markers for the same pair. Are **both** machines done? Is **any** possible state accepting?

```csharp
using System;
using UltraDES;

AbstractState[] pair = {
    new State("ready", Marking.Marked), new State("busy")
};
var joint = new CompoundState(pair);
var alternatives = new CompoundState(pair, allMarked: false);
Console.WriteLine($"{joint}: {joint.IsMarked}"); // ready|busy: False
Console.WriteLine(alternatives.IsMarked); // True
Console.WriteLine(joint.S[1]); // busy
```

### Define events and transitions

An `Event` is an `AbstractEvent` with an alias and a `Controllability` value. Both participate in equality. An uncontrollable event can still be observable. Observability depends on the observer: pass the hidden events to `Projection`, or the silent events to an equivalence check. Neither changes the event itself.

- `Event.Parse("load:c")` creates a controllable event; `Event.Parse("trip:u")` creates an uncontrollable one. A bare name defaults to controllable. Use `Event.TryParse` for external input.
- `Epsilon.EpsilonEvent` represents the empty word ε. An NFA can follow this edge without consuming a letter.
- `Empty.EmptyEvent` represents the empty language ∅ in regular expressions. It is not a silent step. To prohibit a move, omit the edge.

A `Transition` exposes `Origin`, `Trigger` and `Destination`. Use the constructor or let a typed `Transition[]` convert triples. The DFA also accepts a sequence of `(AbstractState, AbstractEvent, AbstractState)` tuples directly.

### Build with tuples and inspect a run

The modern helpers work with the ordinary constructor. Deconstruct the DFA to inspect its parts, then extend a run with `Then`. The original run remains available for another branch.

```csharp
using System;
using System.Linq;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var closed = new State("closed", Marking.Marked);
var open = new State("open");
var unlock = Event.Parse("unlock:c");
var latch = Event.Parse("latch:u");
var gate = new DFA(new Transition[] {
    (closed, unlock, open), (open, latch, closed)
}, closed, "Gate");

var (states, events, initial) = gate;
Console.WriteLine($"{states.Count()} states, {events.Count()} labels, initial: {initial}");
foreach (var (from, label, to) in gate.Transitions)
    Console.WriteLine($"{from} --{label}--> {to}");
var opened = gate.Start().Then(unlock);
Console.WriteLine(opened.Then(latch).IsMarked); // True
Console.WriteLine(opened.Then(unlock).HasFailed); // True
```

### Generate a large DFA without building a second edge list

The public constructors already use indexed construction. Generate transitions once and reuse state and event objects. This counter unlocks a reset only after 10,000 pulses.

```csharp
using System;
using System.Collections.Generic;
using System.Linq;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

const int limit = 10_000;
var count = Enumerable.Range(0, limit + 1)
    .Select(i => new State($"n{i}", i == limit ? Marking.Marked : Marking.Unmarked))
    .ToArray();
var pulse = Event.Parse("pulse:u");
var reset = Event.Parse("reset:c");

IEnumerable<Transition> Edges()
{
    for (int i = 0; i < limit; i++)
        yield return new Transition(count[i], pulse, count[i + 1]);
    yield return new Transition(count[limit], reset, count[0]);
}

var counter = new DFA(Edges(), count[0], "Counter");
Console.WriteLine(counter.Size); // 10001
Console.WriteLine(counter.TryStep(count[limit], pulse, out _)); // False
```

### Allow alternatives and silent moves

A scanner may accept a scan immediately or require confirmation. The NFA below accepts both `scan` and `scan confirm`. The initial calibration step consumes no input.

```csharp
using System;
using UltraDES;
using NFA = UltraDES.NondeterministicFiniteAutomaton;

var boot = new State("boot");
var ready = new State("ready");
var pending = new State("pending");
var valid = new State("valid", Marking.Marked);
var scan = Event.Parse("scan:u");
var confirm = Event.Parse("confirm:c");
var scanner = new NFA(new Transition[] {
    (boot, Epsilon.EpsilonEvent, ready),
    (ready, scan, valid), (ready, scan, pending),
    (pending, confirm, valid)
}, boot, "Scanner");

var deterministic = scanner.Determinize;
var afterScan = deterministic.Start().Then(scan);
Console.WriteLine(afterScan.IsMarked); // True
Console.WriteLine(afterScan.Then(confirm).IsMarked); // True
```

The NFA retains the supplied transition sequence. Materialize it first if it is expensive or can change. Its `States` enumerates edge endpoints, so an isolated initial state appears in `InitialState` but not in `States`. Determinization still starts there.

### Require recurring progress with a Büchi automaton

**Source build:** [use project references](Getting-Started.md) for this example. The released 3.1.2 package does not contain `BuchiAutomaton`.

For an infinite event stream, “a heartbeat occurs infinitely often” is different from “a heartbeat occurred once.” A Büchi run must visit the explicit accepting set infinitely often. A **lasso** describes an infinite input with a finite prefix and a nonempty cycle that repeats forever.

```csharp
using System;
using UltraDES;

var waiting = new State("waiting");
var seen = new State("seen");
var tick = Event.Parse("tick:u");
var beat = Event.Parse("beat:u");
var monitor = new BuchiAutomaton(new Transition[] {
    (waiting, tick, waiting), (waiting, beat, seen),
    (seen, tick, waiting), (seen, beat, seen)
}, waiting, new[] { seen }, "Recurring heartbeat");

Console.WriteLine(monitor.AcceptsLasso(new[] { beat }, new[] { tick })); // False
Console.WriteLine(monitor.AcceptsLasso(new[] { tick }, new[] { tick, beat })); // True
if (!monitor.IsEmpty(out var prefix, out var cycle))
    Console.WriteLine($"Prefix: {string.Join(" ", prefix)}; repeat: {string.Join(" ", cycle)}");

var clock = new State("clock", Marking.Marked);
var ticksOnly = new DeterministicFiniteAutomaton(
    new Transition[] { (clock, tick, clock) }, clock, "Ticks only");
Console.WriteLine(monitor.Intersection(BuchiAutomaton.FromDfa(ticksOnly)).IsEmpty()); // True
```

The constructor accepts one initial state or a collection. Here `seen` is accepting even though it is unmarked. In contrast, `BuchiAutomaton.FromDfa` and `FromNfa` interpret the source markers as the accepting set. Intersection alternates between the two acceptance obligations; the visits need not coincide.

### Inspect connectivity without event semantics

The `Graph` extensions in `UltraDES` work on tuples. Drop labels to ask which vertices can lie on a route from entry to exit, then find groups of mutually reachable vertices.

```csharp
using System;
using System.Linq;
using UltraDES;

var edges = new[] {
    ("entry", "load", "test"), ("test", "retry", "entry"),
    ("test", "pass", "exit"), ("test", "fail", "scrap")
};
var arcs = edges.ToUnlabeledEdges().ToArray();
Console.WriteLine(string.Join(", ", arcs.BreadthFirstSearch("entry")));
Console.WriteLine(string.Join(", ", arcs.VerticesBetween("entry", "exit")));
foreach (var group in arcs.StronglyConnectedComponents((a, b) => a == b))
    Console.WriteLine(string.Join(", ", group));
```

`scrap` is reachable but cannot lead to `exit`. `VerticesBetween` intersects a forward search from the source with a search from the target on `ReverseEdges()`. For an automaton, form the same triples with `Transitions.Select(t => (t.Origin, t.Trigger, t.Destination))`.

## How the Techniques Work

### Indexing and storage

The DFA constructor assigns integer IDs to distinct states, moves the initial state to index zero and buckets transitions by event. It places uncontrollable events first. Dictionary indexing normally takes linear time in the input size; the buckets still need temporary memory. The initial state is included even if isolated.

The internal `AdjacencyMatrix` chooses a backend for each matrix by event count:

| Events | Automatic backend |
| --- | --- |
| 0–16 | `UShort` |
| 17–32 | `UInt` |
| 33–64 | `BitMask` |
| 65 or more | `BitArray` |

For benchmarking, `ULTRADES_ADJACENCY_MATRIX_IMPL` accepts these names as well as `Auto`, `BoolArray`, `BDD` and `Disk`. Forcing a mask too small for the alphabet throws. The static `DFA.UseDiskStorage` setting takes priority. Disk storage trades memory for I/O.

Compositions can track a vector of local state IDs instead of allocating a named state for every combination. `StatesTuple` packs those IDs into unsigned 32-bit words. Use `AbstractState` for model code; the packed representation depends on the component layout.

### From runs to acceptance

- **Finite words:** determinization starts with the ε-closure of the initial state. For each letter, gather all destinations and follow ε-edges again. A subset is marked if any member is marked. Only reachable subsets are built, but an n-state NFA can still require up to 2ⁿ subsets.
- **Infinite words:** after ε elimination, Büchi emptiness uses an iterative Tarjan search for a reachable strongly connected component with an accepting state and a cycle. A singleton needs a self-loop. The search is linear in the reachable graph; normalization can add edges. Silent steps alone cannot produce an infinite input word.

## Practical Tips & Common Pitfalls

- Give distinct logical states distinct aliases. Do not mutate a compound state's component array after construction; its hash is cached.
- Reuse the same trigger for synchronization. Never rely on input order for event IDs.
- Cache `Determinize` when testing many traces. For a single inclusion question, consider the NFA antichain checks instead.
- Graph edge lists omit isolated vertices and ignore marking. Use the DFA's `AccessiblePart` or `Trim` when you need an automaton back.

## References

- M. O. Rabin and D. Scott (1959). “Finite Automata and Their Decision Problems.” *IBM Journal of Research and Development*, 3(2), 114–125.
- J. R. Büchi (1962). “On a Decision Method in Restricted Second Order Arithmetic.” *Logic, Methodology and Philosophy of Science*, Stanford University Press.
- R. E. Tarjan (1972). “Depth-First Search and Linear Graph Algorithms.” *SIAM Journal on Computing*, 1(2), 146–160.

See [References](References.md) for further reading.

## See Also

- [Getting Started](Getting-Started.md)
- [Automata Operations and Equivalences](Automata-Operations-and-Equivalences.md)
- [Common Interfaces, Pipe Operators and Conversions](Common-Interfaces-Pipe-Operators-and-Conversions.md)
- [Regular Expressions and Automata Learning](Regular-Expressions-and-Automata-Learning.md)
