# Automata Operations and Equivalences

Use these operations to remove irrelevant states, combine components, hide internal events or check whether a change preserves behavior. First decide what counts as behavior: all executable traces, completed tasks, or the choices available after each step.

## Quick Example

A tester can pass or jam. Trimming removes the jam because no completion is possible afterward. That preserves completed tasks but changes which traces can occur.

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var ready = new State("ready");
var passed = new State("passed", Marking.Marked);
var jammed = new State("jammed");
var test = new DFA(new Transition[] {
    (ready, Event.Parse("pass:u"), passed),
    (ready, Event.Parse("jam:u"), jammed)
}, ready, "Test");

var useful = test.Trim;
Console.WriteLine($"{test.Size} states before, {useful.Size} after"); // 3, 2
Console.WriteLine(DFA.IsConflicting(new[] { test })); // True
Console.WriteLine(DFA.IsConflicting(new[] { useful })); // False
```

This is a language transformation, not a controller. The jam is uncontrollable. Removing it from a diagram does not prevent it in the plant.

## Core Concepts & Usage Guide

Examples labeled **source build** use additions after the NuGet 3.1.2 release. Follow the [project reference instructions](Getting-Started.md) for those examples. Each program runs independently.

### Clean up a DFA

Write **L(G)** for all words executable from the initial state and **Lm(G)** for those ending at a marked state. A nonempty DFA generates ε (the empty word), but only marks it if the initial state is marked.

| Operation | What it keeps or changes |
| --- | --- |
| `g.AccessiblePart` | Keeps states reachable from the initial state. Preserves both languages. |
| `g.CoaccessiblePart` | Keeps states that can reach a marker, including any such states unreachable from the start. |
| `g.Trim` | Keeps reachable states that can reach a marker. Preserves Lm but may shrink L. |
| `g.PrefixClosure` | Marks every state, so the new Lm is the old L. For prefixes of completed words only, use `g.Trim.PrefixClosure`. |
| `g.Minimal` | Removes unreachable states and merges states with equal future generated and marked languages. |
| `g.SimplifyStatesName(out var map)` | Returns a relabeled copy and an old-to-new state map. Does not minimize. |

```csharp
using System;
using System.Linq;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var start = new State("start");
var ok = new State("manual OK", Marking.Marked);
var auto = new State("auto OK", Marking.Marked);
var spare = new State("unused");
var g = new DFA(new Transition[] {
    (start, Event.Parse("manual"), ok), (start, Event.Parse("auto"), auto),
    (spare, Event.Parse("manual"), ok)
}, start, "Approval");

Console.WriteLine($"{g.AccessiblePart.Size}, {g.CoaccessiblePart.Size}"); // 3, 4
var minimal = g.Minimal;
Console.WriteLine(minimal.Size); // 2
Console.WriteLine(minimal.PrefixClosure.InitialState.IsMarked); // True
var numbered = minimal.SimplifyStatesName(out var names);
Console.WriteLine(names[minimal.InitialState]);
Console.WriteLine(DFA.Isomorphism(minimal, numbered)); // True
Console.WriteLine(g.Size == 0); // No states? False
Console.WriteLine(!g.AccessiblePart.MarkedStates.Any()); // Empty marked language? False
```

The DFA's `IsEmpty()` and internal flattening operation `Simplify()` are private. Use the two distinct emptiness tests above. For structural equality use **static** `DFA.Isomorphism(a, b)`. It checks the alphabet, initial state, markings and labeled edges up to a bijective renaming, including disconnected states. Compare accessible parts if disconnected states should not matter.

### Synchronize components or intersect languages

In parallel composition, a shared event needs permission from every component that knows it. A private event moves only its owner. In a product, **every** component must take each step. In both cases a tuple is marked only when every component is marked.

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var idle = new State("idle", Marking.Marked);
var ready = new State("ready");
var log = new State("log", Marking.Marked);
var load = Event.Parse("load");
var ship = Event.Parse("ship");
var station = new DFA(new Transition[] {
    (idle, load, ready), (ready, ship, idle)
}, idle, "Station");
var logger = new DFA(new Transition[] { (log, ship, log) }, log, "Logger");

var line = DFA.ParallelComposition(station, logger);
var common = DFA.Product(station, logger);
Console.WriteLine(line.Start().Then(load, ship).IsMarked); // True
Console.WriteLine(common.Start().Then(load).IsDefined); // False
```

The logger has no `load` event. It cannot veto a private load in parallel composition, but it cannot participate in one in the product. The instance forms are `station.ParallelCompositionWith(logger)` and `station.ProductWith(logger)`. Parallel composition removes unreachable combinations by default. Use `removeNoAccessibleStates: false` only when you need the full combinations.

This is synchronization **between components**. Finding a reset word that sends all possible starting states to one state is a different problem. There is no dedicated synchronizing-word search in this DFA API.

### Hide events or extend an alphabet

`Projection` takes events to **remove**. `InverseProjection` permits additional events anywhere as self-loops. It does not recover hidden sequencing constraints.

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var raw = new State("raw");
var checkedPart = new State("checked");
var done = new State("done", Marking.Marked);
var inspect = Event.Parse("inspect:u");
var pack = Event.Parse("pack:c");
var process = new DFA(new Transition[] {
    (raw, inspect, checkedPart), (checkedPart, pack, done)
}, raw, "Packing");

var visible = process.Projection(inspect);
var expanded = visible.InverseProjection(inspect);
Console.WriteLine(visible.Start().Then(pack).IsMarked); // True
Console.WriteLine(expanded.Start().Then(pack, inspect).IsMarked); // True
Console.WriteLine(process.Start().Then(pack, inspect).IsDefined); // False
```

### Compare languages and get a counterexample

**Source build.** A controller may allow the same sequences as its specification but report completion too early. Compare both languages to catch this.

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var idle = new State("idle", Marking.Marked);
var busy = new State("busy");
var start = Event.Parse("start");
var job = new DFA(new Transition[] { (idle, start, busy) }, idle, "Job");
var eager = job.PrefixClosure;
Console.WriteLine(job.IsGeneratedLanguageEquivalent(eager)); // True
Console.WriteLine(job.IsGeneratedLanguageSubsetOf(eager)); // True
Console.WriteLine(job.IsMarkedLanguageEquivalent(eager)); // False
Console.WriteLine(job.IsMarkedLanguageSubsetOf(eager)); // True
if (eager.TryFindSeparatingWord(job, out var word, marked: true))
    Console.WriteLine(string.Join(" ", word)); // start
```

All four predicates also accept an `out` witness on failure. Inclusion asks whether every word on the left belongs to the right. Equivalence checks both directions. `TryFindSeparatingWord` instead returns true **when it finds a difference** and defaults to generated words. Always check the Boolean: an empty witness can mean ε distinguishes the models.

### Combine marked languages

**Source build.** Start with a model that accepts exactly one pulse. Build two pulses, arbitrary repetitions, and every word except a single pulse.

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var first = new State("first");
var last = new State("last", Marking.Marked);
var pulse = Event.Parse("pulse:u");
var alphabet = new[] { pulse };
var one = new DFA(new Transition[] { (first, pulse, last) }, first, "One");
var two = one.Concatenate(one);
var any = one.KleeneStar();
var exceptOne = one.Complement(alphabet);

Console.WriteLine(two.Start().Then(pulse, pulse).IsMarked); // True
Console.WriteLine(one.Totalize(alphabet).IsMarkedLanguageEquivalent(one)); // True
Console.WriteLine(any.Difference(one).IsMarkedLanguageEquivalent(exceptOne)); // True
Console.WriteLine(any.SymmetricDifference(one).IsMarkedLanguageEquivalent(exceptOne)); // True
Console.WriteLine(any.IsUniversal(alphabet, out _)); // True
```

- `Totalize` fills missing transitions with an unmarked absorbing sink as needed. This can enlarge L. `Complement` completes first and then flips markers, including the sink.
- `Difference` keeps words marked only on the left. `SymmetricDifference` keeps words marked by exactly one side. Optional alphabets **extend** the operand alphabets.
- DFA `IsUniversal` compares Lm with **exactly** Σ* for the supplied alphabet. A marked word outside Σ* also disproves equality.
- `Concatenate` accepts a word if it splits into a marked left word followed by a marked right word. `KleeneStar()` allows zero or more factors. The older `KleeneClosure` property throws `NotImplementedException`.

### Check NFAs without building both DFAs

**Source build** for the `NfaAntichainAlgorithms` extensions. The first scanner accepts any number of reads, including none. The second needs at least one.

```csharp
using System;
using UltraDES;
using NFA = UltraDES.NondeterministicFiniteAutomaton;

var ready = new State("ready");
var ok = new State("ok", Marking.Marked);
var read = Event.Parse("read:u");
var any = new NFA(new Transition[] {
    (ready, Epsilon.EpsilonEvent, ok), (ok, read, ok)
}, ready, "Any");
var some = new NFA(new Transition[] {
    (ready, read, ok), (ok, read, ok)
}, ready, "Some");

Console.WriteLine(any.IsUniversal(new[] { read }, out _)); // True
Console.WriteLine(some.IsSublanguageOf(any)); // True
if (!any.IsSublanguageOf(some, out var missing))
    Console.WriteLine($"Missing word length: {missing.Count}"); // 0
Console.WriteLine(some.AreLanguageEquivalent(any, out _)); // False
Console.WriteLine(any.Determinize.InitialState.IsMarked); // True
```

NFA universality asks whether **all** words over the supplied alphabet are accepted, ignoring ε as a letter. Unlike DFA universality, this is inclusion, not equality. NFA inclusion and universality report shortest counterexamples; equivalence searches one direction first. Use the `Determinize` property when you need the actual DFA for more operations.

### Preserve choices with strong bisimulation

Import `UltraDES.Bisimulation` for the `BisimulationAlgorithms` extensions on DFAs and NFAs. A quotient replaces each equivalence class by one state. Here two doors lead to rooms with identical future behavior.

```csharp
using System;
using UltraDES;
using UltraDES.Bisimulation;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var hall = new State("hall");
var east = new State("east", Marking.Marked);
var west = new State("west", Marking.Marked);
var leave = Event.Parse("leave");
var rooms = new DFA(new Transition[] {
    (hall, Event.Parse("left"), east), (hall, Event.Parse("right"), west),
    (east, leave, hall), (west, leave, hall)
}, hall, "Rooms");

var small = rooms.BisimulationQuotient();
Console.WriteLine(rooms.BisimulationPartition().Count); // 2
Console.WriteLine(rooms.IsBisimilarTo(small)); // True
Console.WriteLine(DFA.Isomorphism(rooms, small)); // False
```

Strong bisimulation matches each step in both directions and requires equal marking. It allows many states to match one. For deterministic initial states it amounts to agreement on both generated and marked languages. For NFAs, identical words need not imply identical choices.

### Decide what a silent step may conceal

**Source build** for branching bisimulation and simulation. A machine can poll internally before delivering. A second machine delivers directly.

```csharp
using System;
using System.Collections.Generic;
using UltraDES;
using UltraDES.Bisimulation;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var wait = new State("wait");
var done = new State("done", Marking.Marked);
var poll = Event.Parse("poll:u");
var deliver = Event.Parse("deliver:u");
var silent = new HashSet<AbstractEvent> { poll };
var polling = new DFA(new Transition[] {
    (wait, poll, wait), (wait, deliver, done)
}, wait, "Polling");
var direct = new DFA(new Transition[] { (wait, deliver, done) }, wait, "Direct");

Console.WriteLine(polling.IsBisimilarTo(direct)); // False
Console.WriteLine(polling.IsObservationallyEquivalentTo(direct, silent)); // True
Console.WriteLine(polling.IsBranchingBisimilar(direct, silent)); // True
Console.WriteLine(polling.ComputeBranchingBisimulationPartition(silent).Count); // 2
var quotient = polling.BranchingBisimulationQuotient(silent);
Console.WriteLine(quotient.Name);
Console.WriteLine(direct.IsSimulatedBy(polling)); // True
Console.WriteLine(polling.IsSimulatedBy(direct)); // False
```

| Relation | Matching rule |
| --- | --- |
| Weak bisimulation (observation equivalence) | Match a visible action with silent steps before and after. Marking acts as a visible completion signal. |
| Branching bisimulation | Silent preparation must preserve the original choice until the matching action. Marking is preserved by default. |
| Strong simulation | Only left-hand steps need matching on the right. By default, left markers require right markers. |

`ObservationEquivalencePartition` and `ObservationEquivalenceQuotient` take the same hidden-event set as the weak check. Both weak and branching quotients return NFAs because merging can introduce alternatives. The branching quotient removes silent steps within a block and retains original labels on surviving edges.

**Divergence matters here.** The polling loop allows infinite internal work without delivery. `BranchingBisimulationAlgorithms` is divergence-insensitive: the comparison still succeeds. There is no divergence-preserving switch. `preserveMarking` controls markers only. If infinite polling is a defect, inspect reachable silent cycles before reducing the model; the quotient can erase the evidence.

### Diagnose a conflict

Each of the following machines can finish alone. After a shared start, one requires `a` then `b`, the other `b` then `a`. Neither event is private, so they cannot finish together.

```csharp
using System;
using System.Linq;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var idle = new State("idle", Marking.Marked);
var first = new State("first");
var second = new State("second");
var start = Event.Parse("start");
var a = Event.Parse("a");
var b = Event.Parse("b");
DFA Sequence(Event x, Event y, string name) => new DFA(new Transition[] {
    (idle, start, first), (first, x, second), (second, y, idle)
}, idle, name);

var pair = new[] { Sequence(a, b, "AB"), Sequence(b, a, "BA") };
Console.WriteLine(DFA.IsConflicting(pair)); // True
var joint = DFA.ParallelComposition(pair);
Console.WriteLine(joint.Start().Then(start).Enabled.Any()); // False
```

**Source build:** ask for a shortest trace to a state from which no joint marker is reachable. Here the blocking state has an outgoing loop, so checking only for dead ends would miss it.

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var idle = new State("idle", Marking.Marked);
var stuck = new State("stuck");
var g = new DFA(new Transition[] {
    (idle, Event.Parse("fault:u"), stuck),
    (stuck, Event.Parse("retry"), stuck)
}, idle, "Retry loop");
if (DFA.FindConflictWitness(new[] { g }, out var trace))
    Console.WriteLine(string.Join(" ", trace)); // fault
```

For one DFA use `g.FindConflictWitness(out var trace)`. A true result with an empty trace means the initial state is already blocking or the model has zero states. An empty collection of automata is invalid.

## How the Techniques Work

### Reachability and refinement

Accessibility searches forward from the initial state. Coaccessibility searches backward from markers. Trimming combines the two. Minimization starts instead with marked and unmarked blocks and splits them when an event distinguishes their futures. The Hopcroft-style refinement phase costs O((n + m) log n) for n reachable states and m transitions, after extracting the reachable graph.

Strong bisimulation also refines blocks, comparing possible destination blocks per label. Weak equivalence first expands the relation with silent paths, which can make a sparse graph dense. The Groote–Vaandrager-style branching check propagates exits backward along silent edges **within** each block. Different exit sets split the block, and refinement repeats until stable. A silent edge that crosses a new boundary must now be considered an exit.

### Products and witnesses

For two DFAs with n and m states, language comparison explores pairs breadth-first, treating a missing transition as a move to an implicit rejecting state. At most (n + 1)(m + 1) pairs are needed. Remembering each pair's first predecessor lets the search reconstruct a shortest distinguishing word. Isomorphism instead enforces a one-to-one mapping. It is normally linear on reachable graphs but may require factorial backtracking over disconnected states.

Conflict checking explores reachable tuples and searches backward from jointly marked tuples. `IsConflicting` packs state indices and can stop early if a component can no longer reach even its own marker. The worst case still grows as the product of component sizes. The multi-model witness method builds a parallel composition of copies, so use the Boolean check alone if you do not need a trace.

### Sets of possible states

Projection turns hidden events into ε moves, then determinizes. Each new state represents all possibilities after the same visible trace. Concatenation and star also use ε transitions and subset construction. These operations can produce exponentially many states.

NFA inclusion instead tracks one run on the left and a set of possible states on the right. For the same left state, fewer right-hand choices make rejection easier. The antichain search prunes redundant supersets, often avoiding most of the subset graph. Worst-case time and memory remain exponential.

## Practical Tips & Common Pitfalls

- Test nonblocking **before** trimming. Trimming can remove precisely the behavior you need to diagnose.
- A label absent from a component's alphabet differs from a known label disabled at its current state. Check `Events` as well as outgoing transitions when debugging synchronization.
- Keep intermediate results if you reuse them. Properties such as `Minimal` and `Determinize` perform work on access.
- For a failed comparison, replay the witness on both models. Distinguish an undefined run from a defined run ending at an unmarked state.

## References

- J. E. Hopcroft and J. D. Ullman (1979). *Introduction to Automata Theory, Languages, and Computation*. Addison-Wesley.
- R. Paige and R. E. Tarjan (1987). “Three Partition Refinement Algorithms.” *SIAM Journal on Computing*, 16(6), 973–989.
- J. F. Groote and F. W. Vaandrager (1990). “An Efficient Algorithm for Branching Bisimulation and Stuttering Equivalence.” *ICALP*, Springer.
- M. De Wulf, L. Doyen, T. A. Henzinger and J.-F. Raskin (2006). “Antichains: A New Algorithm for Checking Universality of Finite Automata.” *CAV*, Springer.
- C. G. Cassandras and S. Lafortune (2008). *Introduction to Discrete Event Systems*, 2nd ed. Springer.

See [References](References.md) for further reading.

## See Also

- [Automata Modeling](Automata-Modeling.md)
- [Supervisory Control](Supervisory-Control.md)
- [Observer, Diagnosability and Detectability](Observer-Diagnosability-and-Detectability.md)
- [Regular Expressions and Automata Learning](Regular-Expressions-and-Automata-Learning.md)
- [Symbolic BDD Synthesis](Symbolic-BDD-Synthesis.md)
