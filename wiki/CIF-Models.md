# CIF Models

UltraDES imports a finite, discrete subset of Eclipse ESCET's CIF language. Use it to keep plant behavior and control requirements in a text model, inspect their interaction, or synthesize a supervisor directly from variables and guards. The importer and synthesis engine are part of `UltraDES`; the examples use .NET 8.

## Quick Example

Two machines share a work area. Each can start on command and finish independently. The controller must never let both run at once.

```csharp
using System;
using UltraDES.Cif;

var model = CifImporter.FromString("""
    plant def Machine():
      controllable start; uncontrollable finish;
      location idle: initial; marked; edge start goto busy;
      location busy: edge finish goto idle;
    end
    A: Machine();
    B: Machine();
    requirement invariant not (A.busy and B.busy);
    """);

var supervisor = CifSynthesis.Synthesize(model);
Console.WriteLine($"Possible combinations: {model.StateSpaceSize}");
Console.WriteLine($"Reachable under control: {supervisor.ReachableStates}");
var idle = new int[model.Variables.Count];
var afterA = supervisor.Successors(idle, model.FindEvent("A.start"))[0];
Console.WriteLine($"Can B start now? {supervisor.IsEnabled(afterA, model.FindEvent("B.start"))}");
```

There are four location pairs. Three remain reachable, and the answer after A starts is `False`. Both machines start at location index zero **in this model**. An all-zero array is not a general initial-state finder.

## Core Concepts & Usage Guide

### Import a file and check what was resolved

`CifImporter.FromFile` resolves imports relative to the importing file. For in-memory text, `FromString` accepts a diagnostic file name and an optional `importResolver` callback that supplies imported text. This example writes a temporary file so it runs without a fixture.

```csharp
using System;
using System.IO;
using UltraDES.Cif;

var path = Path.GetTempFileName();
try
{
    File.WriteAllText(path, """
        const int capacity = 3;
        plant Queue:
          controllable admit; uncontrollable take;
          disc int[0..capacity] count = 0;
          alg bool room = count < capacity;
          location: initial; marked count = 0;
            edge admit when room do count := count + 1;
            edge take when count > 0 do count := count - 1;
        end
        requirement Queue.admit needs Queue.count < 2;
        """);
    CifModel model = CifImporter.FromFile(path);
    foreach (var a in model.Automata)
    {
        Console.WriteLine($"{a.Kind} {a.Name}: {a.Locations.Count} locations");
        foreach (var edge in a.Edges)
            Console.WriteLine($"{edge.Source} --{edge.Event.Name}--> {edge.Target}");
    }
    foreach (var v in model.Variables)
        Console.WriteLine($"[{v.Index}] {v.Name}: {v.Lower} to {v.Upper}");
    Console.WriteLine($"Conditions: {model.Invariants.Count}");
}
finally
{
    File.Delete(path);
}
```

The queue physically holds three items, but the policy reserves one slot. `capacity` is constant and `room` is computed from `count`. Neither adds a state dimension. The single location still has a location variable.

| Task | Where to look in `CifModel` |
|---|---|
| Identify participants | `FindAutomaton("Queue")`, its `Alphabet`, `Monitors` and `Edges` |
| Inspect an edge | `Source` and `Target` index the location list; `Guard` and `Updates` describe the data change |
| Construct a valuation | Index by `FindVariable("Queue.count").Index`; use actual domain values, not offsets from the lower bound |
| Identify commands | `Events` gives absolute names and `IsControllable`; `FindEvent` resolves a name |
| Check state restrictions | `Invariants` entries with a null `Event` constrain states; others constrain event occurrences |
| Estimate size | `PlantStateSpaceSize` multiplies plant domain sizes; `StateSpaceSize` includes the other components too. Neither tests reachability |

### Choose supported CIF constructs

The public importer runs the internal `CifParser` and `CifElaborator`. The parser reads declarations and expressions; elaboration expands instances, resolves names, checks types and creates indexed variables and events. A syntactically valid expression may still fail elaboration or symbolic compilation.

| Construct | Supported use and boundaries |
|---|---|
| Components | Groups, automata, definitions and instances, including event and algebraic parameters. Use `plant` for physical behavior. Both `requirement` and `supervisor` constrain the specification. |
| Locations | Named locations or a single unnamed location; `initial` and `marked` can carry predicates. Mark completion explicitly for nonblocking synthesis. |
| Events and edges | Declare controllable or uncontrollable events. Shared events synchronize participants. `alphabet` specifies participation; `monitor` lets a participant follow an event without blocking it when no edge applies. Omitting `goto` keeps the current location. |
| Stored data | Automaton-local `disc` variables of type `bool`, bounded `int[lo..hi]` or enumeration. Initializers include a single value, a finite set or `in any`. An unbounded discrete integer is rejected. |
| Computed data | `const` for fixed values, `alg` with an inline expression for derived values. Boolean operations, comparisons, integer arithmetic, `min`, `max`, `abs`, conditional and switch expressions are available. |
| Guards and updates | `when` tests the source valuation. Comma-separated `do` assignments read the old values. Conditional updates are supported. Write only local discrete variables, at most once per edge path. |
| Invariants | State predicates, `event needs predicate` and `predicate disables event`. Location invariants apply in their location. An unqualified invariant inherits its automaton's kind or defaults to requirement outside an automaton. |

Continuous variables, time, urgent edges, silent `tau` edges, channel communication, user-defined functions, separate equations and collection indexing are outside this subset. Use integer `div` and `mod` with nonzero constant divisors for symbolic synthesis; real division is unsupported.

### Expand small models or retain their data structure

`CifExplicit.ToPlantAndSpecification` enumerates two deterministic finite automata (DFAs). `EfaSystem.FromCifModel` instead retains extended finite automata (EFAs) and their variables. Call `Flatten` on that system when you want explicit states.

```csharp
using System;
using UltraDES.Cif;
using UltraDES.Efa;

var model = CifImporter.FromString("""
    plant Lift:
      controllable up, down;
      disc int[0..2] floor = 0;
      location: initial; marked;
        edge up when floor < 2 do floor := floor + 1;
        edge down when floor > 0 do floor := floor - 1;
    end
    requirement invariant Lift.floor <= 1;
    """);

var (plant, spec) = CifExplicit.ToPlantAndSpecification(model, maxStates: 100);
Console.WriteLine($"Plant: {plant.Size}, specification: {spec.Size}");
var system = EfaSystem.FromCifModel(model);
Console.WriteLine($"EFA components: {system.Automata.Count}");
var expanded = system.Flatten(maxStates: 100);
Console.WriteLine($"Via EFA: {expanded.Plant.Size}, {expanded.Specification.Size}");
```

Expect three plant states and two legal states. The specification describes what is permitted, not necessarily what a controller can enforce. The explicit plant tracks requirement components without letting them block events. Invalid range updates can lead to an unmarked `<out_of_range>` plant sink excluded from the specification.

### Ask the supervisor about a particular decision

A feeder can be stopped before a cycle starts, but its delivery cannot be stopped once the cycle is underway. Even without a guard on delivery, the one-slot buffer's range matters.

```csharp
using System;
using UltraDES.Cif;
using UltraDES.Symbolic;

var model = CifImporter.FromString("""
    plant Feeder:
      controllable start; uncontrollable deliver;
      location ready: initial; marked; edge start goto running;
      location running: edge deliver goto ready;
    end
    requirement Buffer:
      disc int[0..1] n = 0;
      location: initial; marked;
        edge Feeder.deliver do n := n + 1;
    end
    """);
CifSymbolicSupervisor control = CifSynthesis.Synthesize(model,
    new SymbolicSynthesisOptions { NonBlocking = true, ComputeReachableStates = true });
var full = new int[model.Variables.Count];
full[model.FindVariable("Buffer.n").Index] = 1;
Console.WriteLine($"Empty supervisor: {control.IsEmpty}");
Console.WriteLine($"Allowed: {control.IsAllowed(full)}, reachable: {control.IsReachable(full)}");
Console.WriteLine($"Start allowed: {control.IsEnabled(full, model.FindEvent("Feeder.start"))}");
Console.WriteLine($"Explicit states: {control.ToDeterministicFiniteAutomaton(maxStates: 50).Size}");
```

After the first delivery the feeder is ready, but a second start would make overflow unavoidable. The controller disables that start. There is no drain here: the full, ready state is marked, so stopping there is nonblocking. Use `EnabledEvents` to list choices or `Successors` to inspect outcomes without exporting a DFA.

## How the Techniques Work

Explicit expansion finds a unique initial valuation and runs breadth-first searches. For domains of sizes $d_i$, the search may face $\prod_i d_i$ combinations. The state cap applies to each returned DFA, not to the work of solving initial predicates.

The internal `CifSynthesisEngine` encodes current and next values as Boolean bits and builds a binary decision diagram (BDD) relation per event. It removes unsafe behavior and states where an uncontrollable step can force a violation. With nonblocking enabled, it also removes states that cannot reach a marked state. These steps repeat until the set stops changing. Controllable guards then prevent departures from the surviving set.

`ControlledBehaviorStates` counts valuations satisfying the control predicate. `ReachableStates` counts only those reached from surviving initial valuations and can be computed on demand. BDDs can share large parts of a relation, but variable order matters and worst-case space is exponential. Inspect `Statistics` before changing ordering options.

## Practical Tips & Common Pitfalls

- Use `CifParseException` for syntax, name or type diagnostics and `CifUnsupportedException` for unsupported constructs. Both report `FileName`, `Line` and `Column`. `CifEvaluationException` signals evaluation errors such as arithmetic overflow.
- Explicit expansion rejects multiple initial valuations and reachable nondeterministic choices for the same event. With no valid initial valuation, both DFAs are empty. EFA import also rejects monitored events and requires resolvable unique local initial states.
- If `IsEmpty` is true, check initial constraints, marking predicates and uncontrollable violations first. Use CIF requirement invariants instead of DFA-only `StateExclusions`.

## References

- P. J. Ramadge and W. M. Wonham (1987). “Supervisory Control of a Class of Discrete Event Processes.” *SIAM Journal on Control and Optimization* 25(1), 206–230.
- S. B. Thuijsman, D. Hendriks and M. A. Reniers (2024). “Reducing the computational effort of symbolic supervisor synthesis.” *Discrete Event Dynamic Systems* 34, 689–732.
- Eclipse ESCET, [CIF language and tools](https://eclipse.dev/escet/cif/). See also [References](References.md).

## See Also

- [Extended Finite Automata and Timed DES](Extended-Finite-Automata-and-Timed-DES.md)
- [Symbolic BDD Synthesis](Symbolic-BDD-Synthesis.md)
- [Supervisory Control](Supervisory-Control.md)
- [Automata Modeling](Automata-Modeling.md)
