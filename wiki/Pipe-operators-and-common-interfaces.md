# Pipe operators and common interfaces

Every model in UltraDES (deterministic and nondeterministic automata, extended finite automata, timed transition graphs and Petri nets) can be executed step by step with the same small API, and the generic algorithms in `UltraDES.Systems` work on all of them. Add `using UltraDES.Systems;` to use them.

## Executing sequences: `|` (lenient) and `>>` (strict)

C# has no `|>` operator, so a run is a small immutable value, `Run<TState, TLabel>`, with overloaded operators:

- `run | label` (or `run.Then(label)`) is **lenient**. If the label is undefined, the run becomes *stuck* (`IsDefined == false`), records the first failing label in `FailedLabel`, and ignores every later label.
- `run >> label` (or `run.Step(label)`) is **strict**. It throws `UndefinedTransitionException`, which derives from `InvalidOperationException` and carries `State` and `Label`.
- `run.TryStep(label, out var next)` follows the Try pattern.
- Both operators also accept a sequence: `run | new[] { a, b, c }`.

```csharp
var idle = new State("idle", Marking.Marked);
var busy = new State("busy", Marking.Unmarked);
var start = new Event("start", Controllability.Controllable);
var finish = new Event("finish", Controllability.Uncontrollable);
var machine = new DeterministicFiniteAutomaton(
    new[] { new Transition(idle, start, busy), new Transition(busy, finish, idle) }, idle, "M");

var run = machine.Start() | start | finish;            // or: machine | start | finish
if (run is { IsDefined: true, IsMarked: true }) { /* back in a marked state */ }

var stuck = machine | start | start;                    // stuck.FailedLabel == start, stuck.Trace = [start]
var q = machine.Execute(start, finish, start);          // strict, returns the final state (busy)
bool ok = machine.TryExecute([start, finish], out var last);
var (state, defined) = machine.Start() | start;         // deconstruction
machine.StartAt(busy) | finish;                         // from any state
```

`Trace` lists the labels applied successfully. Runs are values: `prefix | a` and `prefix | b` branch from the same prefix without copying, and two runs are equal when they have the same state, trace and failure.

### Other models

| Model | Entry point | State type |
|---|---|---|
| `DeterministicFiniteAutomaton` | `dfa.Start()`, `dfa.StartAt(q)`, `dfa \| e`, `dfa >> e` | `AbstractState` |
| `NondeterministicFiniteAutomaton` | `nfa.Start()` or `nfa \| e` returns `SetRun`: the set of current states, ε-closed; `IsEmpty`, `ContainsMarked` | set of `AbstractState` |
| `ExtendedFiniteAutomaton` | `efa.Start()`, or `efa.AsTransitionSystem()` with `\|` / `>>` | `EfaConfiguration` (location and variable values; prints like `busy{count=2}`) |
| Timed transition graph (TDES) | a DFA with a tick event: `ttg.Start() \| a`, then `TimedRun.Tick(run)` and `TimedRun.Ticks(run, n)` (default tick `TdesSupervisoryControl.DefaultTick`) | `AbstractState` |
| `PetriNet` | `net.Start(m0) \| t1 \| t2`, `net.Fire(m0, t1, t2)`, `net.TryFire(m, t, out var m1)`, `net.IsEnabled(m, t)` | `PetriNets.Marking` |
| `PetriNetSystem` | `net.WithInitialMarking(m0, finals).Start()` | `PetriNets.Marking` |

Generic factories: `Run.From(system)`, `Run.From(relation, state, isMarked)` and `Run.FromSet(system)`. The extension methods `Start`, `StartAt`, `StartSet`, `Execute` and `TryExecute` live in `RunExtensions`.

## Common interfaces

| Interface | Members | Implemented by |
|---|---|---|
| `ITransitionRelation<TState, TLabel>` | `Alphabet`, `Enabled(x)`, `Successors(x, σ)` | all models |
| `IDeterministicTransitionRelation<,>` | `TryStep(x, σ, out x')` | DFA, `PetriNet`, `ExtendedPetriNet`, EFA |
| `ILabelledTransitionSystem<,>` | `Name`, `InitialStates`, `IsMarked(x)` | DFA, NFA, `PetriNetSystem`, `LabeledPetriNet`, EFA, reachability graphs |
| `IDeterministicTransitionSystem<,>` | `InitialState` | DFA, `PetriNetSystem`, `EfaTransitionSystem`, `PetriReachabilityGraph` |
| `IFiniteTransitionSystem<,>` | `States`, `Edges` | DFA, NFA, `FiniteTransitionSystem`, `PetriReachabilityGraph` |
| `IDiscreteEventSystem<TState>` | labels are `AbstractEvent` (controllability and observability) | DFA, NFA, `LabeledPetriNet`, EFA |

A `PetriNet` has no initial marking, so it implements only the relation interfaces. `PetriNetSystem` adds the initial marking and the final markings (without finals, every marking is marked). `DeterministicTransitionSystemBase<TState, TLabel>` is an abstract base for new deterministic systems.

### Generic algorithms (`TransitionSystemAlgorithms`)

```csharp
IDiscreteEventSystem<AbstractState> system = machine;
system.Reachable();                 // BFS, throws StateSpaceLimitExceededException above maxStates
system.ReachabilityGraph();         // FiniteTransitionSystem<TState, TLabel>
system.Deadlocks(); system.IsDeadlockFree();
system.IsNonblocking();             // every reachable state reaches a marked state
system.IsReversible();              // the initial state is reachable from every reachable state
system.Accepts(start, finish);      // marked string; Generates(...) checks that it is defined
system.Traces(maxLength: 4);
system.StronglyConnectedComponents();   // iterative Tarjan
system.ToDeterministicFiniteAutomaton(); // any finite event-labelled system, e.g. an EFA or a labelled Petri net
```

These methods are written once against the interfaces. The native DFA algorithms (`AccessiblePart`, `Trim`, `IsControllable`, synthesis, ...) are unchanged and remain the fast path for automata. An instance method with the same name always wins over the extension method.

## Modern C# conveniences

- Collection expressions and factories for Petri markings: `Marking m = [new(p1, 2), new(p2, 0)];` and `Marking.Of((p1, 2), (p2, 0))`. `m.With(p, 3)`, `m["p1"]`, `m.HasOmega`, `m.TokenCount`. A marking is also an `IReadOnlyDictionary<Place, uint?>`.
- `PetriNetBuilder`: `new PetriNetBuilder("n").Place("p1").Arc("p1", "t1").Arc("t1", "p2", 2).Build()`. An arc between two new names needs one of the endpoints declared first with `Place` or `Transition`. There is also `PetriNet.Create(name, params Arc[])`.
- Deconstruction: `var (alias, controllability) = evt;`, `var (origin, trigger, destination) = transition;`, `var (states, events, initial) = dfa;`, and the same for `State` and `EfaTransition`.
- `IEquatable<T>` on `Event`, `State`, `Transition` and `Arc`.
- Parsing and formatting:
  - `Event.Parse("a:u")` and `Event.TryParse`. A plain name means controllable, and `:c` / `:u` set it explicitly.
  - Format `"R"` round-trips; any other specifier gives the plain text, as before.
  - On .NET 8 or later, `Event` implements `IParsable<Event>`, `ISpanParsable<Event>` and `ISpanFormattable`. `Place`, `Transition` and `Marking` implement `ISpanFormattable`.
- The package ships a `netstandard2.1` build and a `net8.0` build. The .NET 8-only interfaces exist only in the `net8.0` build, and both builds behave the same.
