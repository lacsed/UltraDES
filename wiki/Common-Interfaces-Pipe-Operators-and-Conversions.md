# Common Interfaces, Pipe Operators, and Conversions

## Overview

A transition system answers three practical questions: where can execution start, which labels can occur next, and which states count as complete? Use `UltraDES.Systems` to replay a log or explore behavior without converting the model. Convert when the next algorithm needs a particular representation, such as a deterministic finite automaton (DFA).

## Quick Example

A turnstile accepts a payment followed by a push. Reuse the paid prefix to try both a valid passage and an accidental second payment. Each example is a separate .NET 8 console program using UltraDES 3.1.2.

```csharp
using System;
using UltraDES;
using UltraDES.Systems;

var locked = new State("Locked", Marking.Marked);
var open = new State("Open");
var pay = new Event("pay", Controllability.Controllable);
var push = new Event("push", Controllability.Uncontrollable);
var gate = new DeterministicFiniteAutomaton(new[] {
    new Transition(locked, pay, open),
    new Transition(open, push, locked)
}, locked, "Gate");

var paid = gate | pay;
var passed = paid >> push;
var duplicate = paid | pay;
Console.WriteLine(passed.IsMarked);           // True
Console.WriteLine(duplicate.FailedLabel);     // pay
Console.WriteLine(duplicate.Trace.Count);     // 1
Console.WriteLine(paid.State);                // Open
```

## Core Concepts & Usage Guide

### Pick a contract

The two type parameters are the state and the label. Both must be non-null. A relation can describe firing rules without choosing a starting state.

| Contract | What it adds |
|---|---|
| `ITransitionRelation<TState,TLabel>` | `Alphabet`, `Enabled(state)`, `Successors(state, label)` |
| `IDeterministicTransitionRelation<TState,TLabel>` | `TryStep(state, label, out next)` for at most one successor |
| `ILabelledTransitionSystem<TState,TLabel>` | `Name`, `InitialStates`, `IsMarked(state)` |
| `IDeterministicTransitionSystem<TState,TLabel>` | Both deterministic stepping and a single `InitialState` |
| `IFiniteTransitionSystem<TState,TLabel>` | Explicit `States` and `Edges`; not necessarily deterministic |
| `IDiscreteEventSystem<TState>` | A labelled system with `AbstractEvent` labels |

### Choose a run and a failure policy

| Starting expression | State / label | Operators |
|---|---|---|
| DFA | `AbstractState` / `AbstractEvent` | `\|` and `>>` |
| `NondeterministicFiniteAutomaton` (NFA) | Set of `AbstractState` / `AbstractEvent` | `\|` only |
| `net.WithInitialMarking(m0)` → `PetriNetSystem` | Petri `Marking` / Petri `Transition` | `\|` and `>>` |
| `efa.AsTransitionSystem()` or `system.AsTransitionSystem()` → `EfaTransitionSystem` | `EfaConfiguration` / `AbstractEvent` | `\|` and `>>` |

Both operators take one label or a sequence. On an immutable `Run<TState,TLabel>`, `|` calls `Then`: failure sets `HasFailed`, clears `IsDefined` and records `FailedLabel`. Later `Then` calls leave the run stuck. `Trace` contains the successful prefix. Read `State` only when defined. `>>` calls `Step` and throws `UndefinedTransitionException` on failure. `TryStep` returns a Boolean and a new run on success.

`RunExtensions` supplies `Start()`, `StartAt(state)`, `Start(initialState, isMarked)` on a deterministic relation and `StartSet()` on a labelled system. The equivalent factories are `Run.From` and `Run.FromSet`. For just the final state, `Execute` throws on an invalid word and `TryExecute` returns false.

### Implement a small deterministic model

Derive from `DeterministicTransitionSystemBase` when the rules are simpler than a graph. It derives `InitialStates` and `Successors` from your single-state members. This buffer can hold two items.

```csharp
using System;
using System.Collections.Generic;
using UltraDES.Systems;

var buffer = new BufferSystem();
var full = buffer.Start().Then("put", "put");
Console.WriteLine(full.TryStep("put", out _)); // False
Console.WriteLine(buffer.StartAt(1).Step("take").IsMarked); // True
Console.WriteLine(buffer.Execute("put", "take")); // 0
Console.WriteLine(buffer.TryExecute(new[] { "take" }, out _)); // False

sealed class BufferSystem : DeterministicTransitionSystemBase<int, string>
{
    public override string Name => "Buffer";
    public override int InitialState => 0;
    public override IEnumerable<string> Alphabet => new[] { "put", "take" };
    public override bool IsMarked(int state) => state == 0;
    public override IEnumerable<string> Enabled(int state)
    {
        foreach (var label in Alphabet)
            if (TryStep(state, label, out _)) yield return label;
    }
    public override bool TryStep(int state, string label, out int next)
    {
        next = (state, label) switch
        {
            (0 or 1, "put") => state + 1,
            (1 or 2, "take") => state - 1,
            _ => -1
        };
        return next >= 0;
    }
}
```

### Explore an explicit graph

Use `FiniteTransitionSystem` for a table of edges or as the snapshot returned by `ReachabilityGraph`. Here a test can either pass or require a retry.

```csharp
using System;
using System.Linq;
using UltraDES.Systems;

var test = new FiniteTransitionSystem<int, string>(
    "Test", new[] { 0, 1, 2 }, new[] { 0 }, new[] { "test", "retry" },
    new[] { (0, "test", 1), (0, "test", 2), (2, "retry", 0) }, new[] { 1 });
var after = test.StartSet().Then("test");
Console.WriteLine(after.States.Count); // 2
Console.WriteLine(after.ContainsMarked); // True
Console.WriteLine(test.Generates("test", "retry")); // True
Console.WriteLine(test.Accepts("test", "retry")); // False
var graph = test.ReachabilityGraph(maxStates: 10);
Console.WriteLine(graph.Edges.Count); // 3
Console.WriteLine(string.Join(", ", graph.Deadlocks())); // 1
Console.WriteLine(graph.IsDeadlockFree()); // False
Console.WriteLine(graph.IsNonblocking()); // True
Console.WriteLine(graph.IsReversible()); // False
Console.WriteLine(graph.StronglyConnectedComponents().Count); // 2
Console.WriteLine(graph.Reachable().Count); // 3
Console.WriteLine(graph.Traces(maxLength: 2).Count()); // 3, including the empty word
```

`TransitionSystemAlgorithms` distinguishes **deadlock** (no enabled move) from **blocking** (no path to a marked state). State 1 is terminal but already marked. Reversibility requires a path back to some initial state from every reachable state. `Generates` asks whether any run exists; `Accepts` requires at least one marked endpoint.

### Follow silent and nondeterministic choices

A `SetRun` tracks all possible states. `Enabled` is the union of visible choices. An impossible step yields `IsEmpty` and preserves the successful trace. With event labels, silent transitions are followed automatically.

```csharp
using System;
using UltraDES;
using UltraDES.Systems;

var a = new State("Waiting");
var b = new State("Prepared");
var c = new State("Complete", Marking.Marked);
var finish = new Event("finish", Controllability.Uncontrollable);
var nfa = new NondeterministicFiniteAutomaton(new[] {
    new Transition(a, Epsilon.EpsilonEvent, b),
    new Transition(a, finish, a),
    new Transition(b, finish, c)
}, a, "Job");
Console.WriteLine(nfa.Start().States.Count); // 2
var possible = nfa | finish;
Console.WriteLine(possible.ContainsMarked); // True
var dfa = nfa.ToDeterministicFiniteAutomaton();
Console.WriteLine(dfa.Accepts(finish));
Console.WriteLine(nfa.ToLabeledPetriNet().StartSet().Then(finish).ContainsMarked);
```

### Conversion matrix

These are direct routes in the model conversion APIs. Parentheses distinguish methods from properties. Chain routes for other pairs; for example, go from an expression to a Petri net through a DFA.

| Source | Destination | Entry point and effect |
|---|---|---|
| DFA | NFA | `ToNondeterministicFiniteAutomaton()` copies the transition relation and initial state |
| NFA | DFA | `Determinize` or `ToDeterministicFiniteAutomaton()` uses subsets |
| DFA | Regular expression | `ToRegularExpression` or `RegularExpression.FromAutomaton(dfa)` describes the marked language |
| NFA | Regular expression | `ToRegularExpression()` determinizes first |
| Regular expression | DFA | `ToDFA` or `ToDeterministicFiniteAutomaton()` |
| DFA | Extended finite automaton (EFA) | `ToExtendedFiniteAutomaton(name)` creates locations, unguarded edges and the original alphabet |
| DFA | EFA system | `ToEfaSystem()` registers one plant |
| Plant and specification DFAs | EFA system | `EfaSystem.FromAutomata(plants, specifications)` preserves roles and disambiguates names |
| EFA / EFA system | DFA / DFA pair | `Flatten()` returns a DFA for one EFA, or `(Plant, Specification)` for a system |
| EFA system ↔ CIF model | Corresponding model | `ToCifModel()` / `EfaSystem.FromCifModel(model)` |
| DFA / NFA | `LabeledPetriNet` | DFA `ToPetriNet()` / NFA `ToLabeledPetriNet()` encodes a state machine with one token |
| `PetriNet` | `LabeledPetriNet` | `ToLabeledPetriNet(m0, eventOf, finalMarkings)` adds labels without enumerating states |
| `PetriNet` or `ExtendedPetriNet` | DFA / NFA | `ToDeterministicFiniteAutomaton(m0)` / `ToNondeterministicFiniteAutomaton(m0)` explores reachable markings; optional label and final-state mappings |
| `LabeledPetriNet` | NFA / DFA | `ToNondeterministicFiniteAutomaton()` / `ToDeterministicFiniteAutomaton()` uses stored labels and determinizes when needed |
| Ordinary net and timing data | Petri `TimedEventGraph` | `FromPetriNet` or `TryFromPetriNet` validates the marked-graph structure |
| Timed transition pairs | Petri `TimedEventGraph` | `FromArcs` inserts a place per arc |
| Petri `TimedEventGraph` | Net and initial marking | `ToPetriNet()` returns the pair without the timing dictionaries |
| Labelled system | Explicit reachable graph | `ReachabilityGraph()` preserves state and label types |
| Labelled system with `AbstractEvent` labels | DFA | `ToDeterministicFiniteAutomaton(stateNamer, maxStates)` extension explores and determinizes if needed |

### Move between languages and guarded models

```csharp
using System;
using UltraDES;
using UltraDES.Efa;
using UltraDES.Systems;

var q = new State("Ready", Marking.Marked);
var pulse = new Event("pulse", Controllability.Controllable);
var clock = new DeterministicFiniteAutomaton(
    new[] { new Transition(q, pulse, q) }, q, "Clock");
var nfa = clock.ToNondeterministicFiniteAutomaton();
var expression = nfa.ToRegularExpression();
var rebuilt = expression.ToDeterministicFiniteAutomaton();
Console.WriteLine(rebuilt.Accepts(pulse, pulse));

var efa = clock.ToExtendedFiniteAutomaton("Timer");
Console.WriteLine(efa.Flatten().Size);
var cell = EfaSystem.FromAutomata(new[] { clock }, new[] { rebuilt });
var adapter = cell.AsTransitionSystem();
Console.WriteLine((adapter >> pulse).IsMarked);
Console.WriteLine((cell.Start() | pulse).IsDefined);
var graph = adapter.ToDeterministicFiniteAutomaton(maxStates: 100);
Console.WriteLine(graph.Size);
var restored = EfaSystem.FromCifModel(cell.ToCifModel());
var (plant, spec) = restored.Flatten(maxStates: 100);
Console.WriteLine($"{plant.Size} / {spec.Size}");
```

Use the adapter for one combined execution. Use `Flatten` on the system when you need the plant and specification separately. `EfaSystem` itself does not declare the pipe operators. Extracting a regular expression can flatten a composed DFA in place; it does not preserve the original component structure.

### Fire transitions, then choose observable labels

```csharp
using System;
using System.Linq;
using UltraDES;
using UltraDES.Systems;
using PN = UltraDES.PetriNets;

var free = new State("Free", Marking.Marked);
var held = new State("Held");
var take = new Event("take", Controllability.Controllable);
var release = new Event("release", Controllability.Uncontrollable);
var lockModel = new DeterministicFiniteAutomaton(new[] {
    new Transition(free, take, held), new Transition(held, release, free)
}, free, "Lock");
var labeled = lockModel.ToPetriNet();
var net = labeled.Net;
var m0 = labeled.InitialMarking;
var system = net.WithInitialMarking(m0, labeled.FinalMarkings);
var acquire = labeled.TransitionsLabelled(take).Single();
var unlock = labeled.TransitionsLabelled(release).Single();
var occupied = system | acquire;
Console.WriteLine((occupied >> unlock).IsMarked); // True

var direct = net.ToDeterministicFiniteAutomaton(m0, labeled.Label, labeled.FinalMarkings);
Console.WriteLine(direct.Accepts(take, release));
var hidden = net.ToLabeledPetriNet(m0, t => t.Equals(unlock) ? null : take,
    labeled.FinalMarkings);
Console.WriteLine(hidden.ToDeterministicFiniteAutomaton().Accepts(take)); // True
var extended = new PN.ExtendedPetriNet(net);
var nfa = extended.ToNondeterministicFiniteAutomaton(
    m0, labeled.Label, labeled.FinalMarkings, maxMarkings: 10);
Console.WriteLine(nfa.Accepts(take, release));
```

The internal `PetriAutomatonConverter` implements the direct conversions. With no `eventOf` callback it creates controllable events from transition names. A callback returning `null` means epsilon. Direct DFA conversion rejects silent firings and two enabled transitions sharing a label, even if they lead to the same marking. Use the NFA route or a labelled net instead.

By contrast, `ToLabeledPetriNet(m0)` leaves **all** unmapped transitions silent. Supply a mapping to keep them visible. Omitted final markings mean all markings are accepted; an empty collection means none.

### Add or remove timing

```csharp
using System;
using System.Linq;
using UltraDES.PetriNets;

var load = new Transition("load");
var unload = new Transition("unload");
var timed = TimedEventGraph.FromArcs(new[] {
    (load, unload, 3.0, 0u), (unload, load, 2.0, 1u)
});
var (net, initial) = timed.ToPetriNet();
var delays = timed.Places.ToDictionary(p => p, timed.HoldingTime);
if (TimedEventGraph.TryFromPetriNet(net, initial, delays, out var copy, out var error))
    Console.WriteLine(copy!.Places.Count); // 2
else
    Console.WriteLine(error);
```

Each place needs one input and one output transition, unit arc weights and a finite initial token count. Preserve any firing times separately too. This is `UltraDES.PetriNets.TimedEventGraph`, distinct from the matrix-oriented type in `UltraDES.MaxPlus`.

## How the Techniques Work

- **Replay:** a deterministic run stores its state and shares a linked trace with its prefix. Appending a successful step takes constant extra trace space. A set run unions successors and expands epsilon closure before the first visible step and after each visible step.
- **Exploration:** breadth-first search visits reachable states once. For an explicit adjacency list this costs O(V + E); generating successors on demand can add substantial work. Nonblocking and reversibility use reverse reachability from marked and initial states respectively. Strongly connected components use iterative Tarjan traversal.
- **Determinization:** each reachable subset becomes a state, marked if any member is marked. There can be up to 2ⁿ subsets of n states. Conversely, state elimination builds an expression by combining paths and closing loops; the expression itself can grow exponentially.
- **Net conversion:** a state becomes a place, an edge becomes a firing, and one token tracks the current state. The reverse construction enumerates markings. A concurrent net can encode many more reachable states than it has places.

## Practical Tips & Common Pitfalls

- Use parentheses when mixing pipes: `>>` binds more tightly than `|`. For the turnstile, write `(gate | pay) >> push` or `gate.Start().Then(pay).Step(push)`.
- Set `maxStates` or `maxMarkings` before exploring unfamiliar systems. The usual default is 1,000,000. `StateSpaceLimitExceededException` signals a limit, not proof of unboundedness. The original graph limit does not bound subsequent subset construction.
- Bound `Traces` by length. Even a one-state graph with several loops can generate exponentially many words.
- Use a namespace alias for Petri types: both namespaces define `Transition` and `Marking`. Compare behavior after conversion, not generated names or object identity.

## References

- J. E. Hopcroft, R. Motwani and J. D. Ullman (2006). *Introduction to Automata Theory, Languages, and Computation*, 3rd ed. Pearson.
- R. E. Tarjan (1972). “Depth-First Search and Linear Graph Algorithms.” *SIAM Journal on Computing*, 1(2), 146–160.
- T. Murata (1989). “Petri Nets: Properties, Analysis and Applications.” *Proceedings of the IEEE*, 77(4), 541–580.
- See [References](References.md) for further reading.

## See Also

[Automata Modeling](Automata-Modeling.md) · [Regular Expressions and Automata Learning](Regular-Expressions-and-Automata-Learning.md) · [Petri Nets](Petri-Nets.md) · [Extended Finite Automata and Timed DES](Extended-Finite-Automata-and-Timed-DES.md) · [Timed and Stochastic Petri Nets](Timed-and-Stochastic-Petri-Nets.md)
