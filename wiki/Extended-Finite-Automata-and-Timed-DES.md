# Extended Finite Automata and Timed DES

Use an **extended finite automaton (EFA)** when a guard on a counter or flag is easier to read than a graph with a state for every value. Use **Brandin–Wonham timed DES (TDES)** when events have timing windows and the controller may need to force an action before time advances.

## Quick Example

A two-slot buffer accepts parts until full. Its single location is marked, but the counter makes only an empty buffer a completed configuration.

```csharp
using System;
using UltraDES;
using UltraDES.Efa;

var put = new Event("put", Controllability.Controllable);
var take = new Event("take", Controllability.Controllable);
var count = new EfaVariable("count", 0, 2, 0, markedValues: new[] { 0 });
var buffer = new ExtendedFiniteAutomaton("Buffer", new[] { "open" }, "open", new[] { "open" })
    .AddTransition("open", put, "open", count < 2, count.Increment())
    .AddTransition("open", take, "open", count > 0, count.Decrement());

var full = buffer.Start().Step(put, put);
EfaConfiguration snapshot = full.State;
Console.WriteLine($"{snapshot.Location}: {snapshot[count]}"); // open: 2
Console.WriteLine(full.Then(put).IsDefined); // False
Console.WriteLine(full.Step(take, take).IsMarked); // True
```

Runs are immutable. The failed attempt to add a third part does not change `full`. Use `Then` to probe whether a sequence is possible and `Step` when an undefined move should throw.

## Core Concepts & Usage Guide

### Describe behavior with guards and updates

| Building block | How to use it |
| --- | --- |
| `EfaVariable` | Supply name, inclusive lower and upper bounds, initial value and optional marked values. `EfaVariable.Boolean` creates a flag. |
| `EfaExpression` | Build predicates with comparisons, `EqualTo`, `NotEqualTo`, `&`, `\|` and `!`. Use `At` on an automaton for a location test. |
| `EfaTransition` | Inspect `Source`, `Event`, `Target`, `Guard` and `Updates` through the automaton's `Transitions` collection. |
| `ExtendedFiniteAutomaton` | Declare locations, one start and marked locations. Chain `AddTransition` calls with guards and updates such as `Assign`. |
| `EfaConfiguration` | Read a variable by object or name. For multiple automata use `LocationOf` with the component instance. |

For interactive exploration, `AsTransitionSystem()` exposes `Enabled`, `TryStep` and `StartAt`. Starting a system simulates the joint plant and specifications; it does not synthesize a supervisor.

### Separate physical limits from control requirements

A rack physically holds three parts, but the operating policy reserves one slot. Express this as a specification condition on loading. Compare the unrestricted plant with the controlled behavior and inspect the synthesized guard.

```csharp
using System;
using UltraDES;
using UltraDES.Efa;

var load = new Event("load", Controllability.Controllable);
var unload = new Event("unload", Controllability.Uncontrollable);
var used = new EfaVariable("used", 0, 3, 0, new[] { 0 });
var rack = new ExtendedFiniteAutomaton("Rack", new[] { "on" }, "on", new[] { "on" })
    .AddTransition("on", load, "on", used < 3, used.Increment())
    .AddTransition("on", unload, "on", used > 0, used.Decrement());
var system = new EfaSystem().AddPlant(rack)
    .AddEventCondition(EfaRole.Specification, load, used < 2);
var (plant, specification) = system.Flatten(maxStates: 100);
Console.WriteLine($"{plant.Size} physical, {specification.Size} legal");
var explicitResult = system.FlattenedMonolithicSupervisor();
EfaSymbolicSupervisor symbolic = system.SymbolicSupervisor();
Console.WriteLine($"{explicitResult.Size} explicit, {symbolic.ReachableStates} symbolic");
if (!symbolic.IsEmpty)
{
    var atLimit = system.Start().Step(load, load).State;
    Console.WriteLine(symbolic.GetGuard(load).Expression);
    Console.WriteLine(symbolic.IsEnabled(atLimit.ToEfaState(), load)); // False
}
```

Use `AddSpecification` for a rule with its own memory, `AddStateInvariant` to exclude configurations and `AddMarkingCondition` for an extra completion test. Every specification event must belong to a plant alphabet. Plant behavior can depend only on plant locations and variables.

`EfaFlattener` is internal. Call `Flatten()` on a single EFA for one DFA, or on `EfaSystem` for the plant and the combined legal model. The latter includes the plant behavior in the specification. The symbolic route returns guards for controllable events without enumerating every configuration.

### Add a clock to an EFA

A curing cycle takes two to four ticks. The idle loop lets time pass between cycles without advancing the active clock.

```csharp
using System;
using UltraDES;
using UltraDES.Efa;

var begin = new Event("begin", Controllability.Controllable);
var finish = new Event("finish", Controllability.Uncontrollable);
var tick = DiscreteClock.DefaultTick;
var age = new DiscreteClock("age", 4);
var oven = new ExtendedFiniteAutomaton("Oven", new[] { "idle", "curing" }, "idle", new[] { "idle" })
    .AddTransition("idle", tick, "idle")
    .AddTransition("idle", begin, "curing", age.Reset())
    .AddTransition("curing", finish, "idle", age.AtLeast(2));
age.AddTickSelfLoops(oven, tick, "curing");
var cycle = oven.Start().Step(begin);
Console.WriteLine(cycle.Then(tick, finish).IsDefined); // False
Console.WriteLine(cycle.Step(tick, tick, finish).IsMarked); // True
Console.WriteLine(cycle.Then(tick, tick, tick, tick, tick).IsDefined); // False
```

`AddTickSelfLoops` stops tick at `Max`. Use `AddSaturatingTickSelfLoops` when only a lower bound matters: the counter stops increasing but time can continue.

### Build and replay a timed transition graph

For event-based timing, give an `ActivityTransitionGraph` bounds directly. The graph below permits completion after two or three ticks of continuous enablement.

```csharp
using System;
using UltraDES;
using UltraDES.Timed;

var finish = new Event("finish", Controllability.Uncontrollable);
var process = new ActivityTransitionGraph("Process", new[] { "active", "done" }, "active", new[] { "done" })
    .AddTransition("active", finish, "done", lower: 2, upper: 3);
var timed = process.ToTimedTransitionGraph();
var run = timed.Start();
Console.WriteLine(run.Tick().Then(finish).IsDefined); // False
Console.WriteLine(run.StepTicks(2).Step(finish).IsMarked); // True
Console.WriteLine(run.Ticks(4).IsDefined); // False
```

`TimedRun` supplies the extension methods `Tick` and `Ticks` for lenient stepping and `StepTicks` for strict stepping. The graph expansion returns an ordinary DFA; each tick is one model time unit, not a wall-clock delay.

### Synthesize and inspect a timed controller

A gate must close before a carrier passes at tick two. Closing is eligible after one tick. Merely permitting it does not prevent a second tick: the controller needs authority to **force** it.

```csharp
using System;
using UltraDES;
using UltraDES.Timed;

var tick = TdesSupervisoryControl.DefaultTick;
var pass = new Event("pass", Controllability.Uncontrollable);
var close = new Event("close", Controllability.Controllable);
var carrier = new ActivityTransitionGraph("Carrier", new[] { "near", "gone" }, "near", new[] { "gone" })
    .AddTransition("near", pass, "gone", 2, 2).ToTimedTransitionGraph();
var gate = new ActivityTransitionGraph("Gate", new[] { "open", "closed" }, "open", new[] { "closed" })
    .AddTransition("open", close, "closed", 1, null).ToTimedTransitionGraph();
var plant = carrier.ParallelCompositionWith(gate);
var waiting = new State("waiting");
var safe = new State("safe", Marking.Marked);
var rule = new DeterministicFiniteAutomaton(new Transition[] {
    (waiting, tick, waiting), (waiting, close, safe),
    (safe, tick, safe), (safe, pass, safe)
}, waiting, "Close first");
var forcible = new[] { close };
var supervisor = TdesSupervisoryControl.SupremalControllableSublanguage(plant, rule, forcible);
Console.WriteLine(TdesSupervisoryControl.IsControllable(plant, supervisor, forcible)); // True
Console.WriteLine(TdesSupervisoryControl.TickPreemptions(plant, supervisor, forcible).Count); // 1
Console.WriteLine(supervisor.Start().Ticks(2).IsDefined); // False
Console.WriteLine(supervisor.Start().Tick().Step(close).Tick().Step(pass).IsMarked); // True
```

For collections of timed plants and specifications, use `TdesSupervisoryControl.MonolithicSupervisor`. Both synthesis entry points default to nonblocking control. Use `ControllabilityViolations` to locate illegal disabling decisions; `TickPreemptions` reports the plant and supervisor states and the available forcing events.

## How the Techniques Work

### EFA synchronization and synthesis

A configuration contains one location per component and one value per variable. Every component whose alphabet contains an event must participate. Guards and update expressions read the **old** configuration; assignments take effect together. Unassigned values persist. Conflicting assignments rule out a joint step, and distinct valid successors for the same event cause deterministic simulation to throw.

Marking requires marked locations, permitted marked values and all marking conditions. Without an explicit marked-value set, every value qualifies.

`StateSpaceSize` multiplies location counts and variable domain sizes. Explicit flattening searches reachable configurations breadth first, with a default limit of one million states per DFA. Symbolic synthesis translates the model to CIF, encodes locations and values as bits, and alternates searches for paths to marking and uncontrollable paths to bad states. It can save substantial space when many configurations share the same decisions.

### Timers and control authority

Bounds belong to **events**, not individual edges. Supply them on `AddTransition` or use `SetTimeBounds` before expansion. Reusing an event with conflicting bounds is rejected.

| Timing rule | Effect |
| --- | --- |
| Finite upper bound (prospective event) | After the lower bound the event may fire. At the upper bound another tick is impossible until the event fires or becomes disabled. |
| `upper: null` (remote event) | Once the lower bound is reached, more ticks remain possible. |
| Activity transition | The firing event resets its timer. Other continuously enabled events retain theirs; the rest reset. |

The timed graph explores reachable combinations of activities and countdown timers. Large bounds on many simultaneously enabled events can multiply the number of states. Compose graphs using a shared tick so all components advance together.

Controllability determines whether an activity can be prohibited. Forcibility independently determines whether it can preempt **tick**. A supervisor may suppress a plant-enabled tick only if an enabled forcible event leads to a surviving state. It cannot use that authority to suppress another uncontrollable activity. Synthesis repeats the check as states are removed, since pruning a successor can eliminate the only forcing option.

## Practical Tips & Common Pitfalls

- Guard increments and decrements. An out-of-domain update is not clamped: simulation rejects the step, while synthesis treats it as a violation. An uncontrollable overflow can eliminate its source.
- Do not use a synthesized guard as the entire transition rule. It supplements plant eligibility and may be simplified outside reachable states.
- Ordinary symbolic EFA synthesis treats tick as an ordinary uncontrollable event. For preemption, flatten the clocked plant and use timed synthesis.
- Check `TdesSupervisoryControl.IsActivityLoopFree` for cycles that can execute indefinitely without advancing time. Nonblocking alone does not guarantee time progress.

## References

- M. Sköldstam, K. Åkesson and M. Fabian (2007). “Modeling of Discrete Event Systems Using Finite Automata with Variables.” *46th IEEE Conference on Decision and Control*, 3387–3392.
- B. A. Brandin and W. M. Wonham (1994). “Supervisory Control of Timed Discrete-Event Systems.” *IEEE Transactions on Automatic Control* 39(2), 329–342.

See [References](References.md) for further reading.

## See Also

- [Automata Modeling](Automata-Modeling.md)
- [Supervisory Control](Supervisory-Control.md)
- [Symbolic BDD Synthesis](Symbolic-BDD-Synthesis.md)
- [CIF Models](CIF-Models.md)
- [Common Interfaces, Pipe Operators and Conversions](Common-Interfaces-Pipe-Operators-and-Conversions.md)
