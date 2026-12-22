# Opacity Analysis and Enforcement

Opacity asks whether an intruder who knows the model and sees only some events can **prove a secret**. Use it to check what a public log reveals, including what a later message reveals about an earlier visit. If disclosure is unacceptable, a supervisor can sometimes prevent it by restricting the plant.

## Quick Example

A request goes to private review unless a hidden routing decision sends it to routine processing. Both routes log `open`. Only private review can issue a receipt.

```csharp
using System;
using System.Collections.Generic;
using UltraDES;
using UltraDES.Opacity;

var idle = new State("idle");
var routed = new State("routed");
var review = new State("review");
var routine = new State("routine");
var done = new State("done", Marking.Marked);
var route = new Event("route", Controllability.Uncontrollable);
var open = new Event("open", Controllability.Controllable);
var receipt = new Event("receipt", Controllability.Controllable);
var plant = new DeterministicFiniteAutomaton(new Transition[] {
    (idle, route, routed), (idle, open, review),
    (routed, open, routine), (review, receipt, done)
}, idle, "Requests");
var hidden = new HashSet<AbstractEvent> { route };
var secrets = new HashSet<AbstractState> { review };

Console.WriteLine(OpacityAlgorithms.CurrentStepOpacity(plant, hidden, secrets, out _)); // True
Console.WriteLine(OpacityAlgorithms.KStepsOpacity(plant, hidden, secrets, 1, out _)); // False
if (!plant.InfiniteStepOpacity(secrets, hidden, out var witness))
    Console.WriteLine(string.Join(" ", witness)); // open receipt
```

After `open` the estimate is {review, routine}. After `open receipt` the current state is public, but the previous state must have been review. A current-state check alone misses this leak.

## Core Concepts & Usage Guide

### Choose what the intruder must not learn

Projection `P` deletes the events in `hidden`. Controllability is a separate choice: a sensor can report an event that no controller can prevent. State checks consider possible runs, not just runs ending in marked states.

All the following `UltraDES.Opacity.OpacityAlgorithms` methods return `bool`. The four state checks also build an `out DeterministicFiniteAutomaton estimator`, even on a negative verdict. This is an observation model, not a controller.

| Method | What would make it return false? |
| --- | --- |
| `CurrentStepOpacity` (CSO) | Every possible current state is secret. |
| `InitialStateOpacity` (ISO) | Every remaining possible origin is secret. |
| `InitialFinalStateOpacity` (IFO) | Every feasible (origin, current state) pair is secret. “Final” means the endpoint of the observed run. |
| `KStepsOpacity` | At some position up to `k` visible events back, every explanation is secret. Zero gives CSO. |
| `LanguageBasedOpacity` (LBO) | A secret word has no public word with the same observation. No estimator output. |

### Model uncertain origins and sensitive pairs

By default, the state checks start from the DFA's actual initial state. A known secret origin already violates ISO before any observation. To model uncertainty, pass a nonempty collection of plant states immediately before the estimator output (after `k` for the bounded check).

```csharp
using System;
using System.Collections.Generic;
using UltraDES;
using UltraDES.Opacity;

var staff = new State("staff");
var guest = new State("guest");
var lobby = new State("lobby");
var enter = new Event("enter", Controllability.Controllable);
var plant = new DeterministicFiniteAutomaton(new Transition[] {
    (staff, enter, lobby), (guest, enter, lobby)
}, staff, "Access");
var starts = new AbstractState[] { staff, guest };
var hidden = new HashSet<AbstractEvent>();
var secret = new HashSet<AbstractState> { staff };
var pairs = new HashSet<(AbstractState, AbstractState)> { (staff, lobby) };
Console.WriteLine(OpacityAlgorithms.InitialStateOpacity(plant, hidden, secret, starts, out _));
Console.WriteLine(OpacityAlgorithms.InitialFinalStateOpacity(plant, hidden, pairs, starts, out _));
```

Both checks pass: the guest could also have entered. Adding `(guest, lobby)` to the sensitive pairs would break IFO without identifying the origin.

### Protect a language of traces

Specify both languages explicitly. Here the secret workflow includes an internal check. Hiding it makes the only secret observation a member of the public language, even though the public language also permits repeated reports.

```csharp
using System;
using System.Collections.Generic;
using UltraDES;
using UltraDES.Opacity;

var check = new Event("check", Controllability.Uncontrollable);
var report = new Event("report", Controllability.Controllable);
RegularExpression secret = (Symbol)check * (Symbol)report;
RegularExpression ordinary = ((Symbol)report).Kleene;
Console.WriteLine(OpacityAlgorithms.LanguageBasedOpacity(
    secret, ordinary, new HashSet<AbstractEvent> { check })); // True
```

### Require a consistent public explanation

`InfiniteStepOpacityAlgorithms` in `UltraDES` also exposes its checks through DFA instance methods. They take secrets **before** hidden events. Each returns `bool`; the witness is an `out IReadOnlyList<AbstractEvent>`. Only `InfiniteStepOpacity` also has a witness-free overload.

```csharp
using System;
using UltraDES;

var start = new State("start");
var alt = new State("alternative");
var privateA = new State("private A");
var privateB = new State("private B");
var publicA = new State("public A");
var publicB = new State("public B");
var switchRoute = new Event("switch", Controllability.Uncontrollable);
var a = new Event("a", Controllability.Controllable);
var b = new Event("b", Controllability.Controllable);
var plant = new DeterministicFiniteAutomaton(new Transition[] {
    (start, switchRoute, alt), (start, a, privateA), (alt, a, publicA),
    (privateA, b, publicB), (publicA, b, privateB)
}, start, "Two routes");
var secrets = new[] { privateA, privateB };
var hidden = new[] { switchRoute };
Console.WriteLine(plant.InfiniteStepOpacity(secrets, hidden)); // True
Console.WriteLine(plant.StrongKStepOpacity(secrets, hidden, 1, out _)); // False
Console.WriteLine(plant.StrongInfiniteStepOpacity(secrets, hidden, out _)); // False
```

For `a b`, each instant has a public explanation, but the two explanations use different routes. Strong opacity requires **one run** avoiding secrets throughout the window, including hidden visits. The unbounded strong check applies this to the entire run.

### Prevent a disclosure

`OpacityEnforcementAlgorithms` in `UltraDES` supports CSO and ISO. Here a public status query is harmless, but a detailed export would reveal the origin or the current state, depending on the start model.

```csharp
using System;
using UltraDES;

var privateMode = new State("private");
var normal = new State("normal", Marking.Marked);
var status = new Event("status", Controllability.Uncontrollable);
var export = new Event("export", Controllability.Controllable);
var plant = new DeterministicFiniteAutomaton(new Transition[] {
    (normal, status, normal), (privateMode, status, privateMode),
    (normal, export, privateMode)
}, normal, "Console");
var hidden = Array.Empty<AbstractEvent>();
if (plant.EnforceCurrentStateOpacity(new[] { privateMode }, hidden, out var restricted))
    Console.WriteLine(restricted.InitialState);

var starts = new[] { normal, privateMode };
if (plant.EnforceInitialStateOpacity(new[] { normal }, hidden, starts, out var controlled))
    Console.WriteLine(controlled.InitialState);
```

Both restrictions disable `export`. In the ISO example the sensitive fact is **starting in normal mode**: only that origin can export. Possible starts for enforcement must include the actual initial state. Use the same set when rechecking ISO.

Both methods return `false` with a null supervisor if no nonempty solution exists. Success yields the restricted plant on the full alphabet. The restriction is maximally permissive among controllable, normal solutions under the shared projection. It preserves marking but does not guarantee nonblocking. Edit or insertion functions would instead change the reported trace; this API does not synthesize them.

## How the Techniques Work

- **State estimation:** start with hidden reachability, then take one visible step and close under hidden moves again. ISO and IFO retain the origin alongside each current state. Bounded checks shift windows of `k + 1` states and test each column separately.
- **Language inclusion:** project both expressions and compare the marked languages of their minimized DFAs. The test is `P(secret) ⊆ P(public)`, not equality.
- **Two-way observer:** for a split `uv`, intersect the states reachable after `u` with those that can produce `v`, computed on reversed transitions from all states. A nonempty intersection containing only secrets proves disclosure. The implementation pairs the two observers and reconstructs the witness in execution order.
- **Control:** mark revealing estimates as losing, then propagate loss backward through uncontrollable moves. If the initial estimate survives, remove controllable moves into losing estimates. Hidden moves are never disabled.

An observer may contain up to `2^n` subsets of `n` states. Two-way checking can compare every forward/backward pair. Increasing `k` grows the histories stored per estimate; use the two-way check for an unbounded requirement.

## Practical Tips & Common Pitfalls

- Read the verdict first. An empty witness can mean success or disclosure at the empty observation.
- Count visible events, not elapsed time. Negative bounds are rejected.
- A restricted plant may use compound states to remember different observations at the same physical state. Include those copies when reclassifying current secrets; the first component is the original state.

## References

- J. Dubreil, P. Darondeau and H. Marchand (2010). “Supervisory Control for Opacity.” *IEEE Transactions on Automatic Control*.
- X. Yin and S. Lafortune (2017). “A New Approach for the Verification of Infinite-Step and K-Step Opacity Using Two-Way Observers.” *Automatica*.

See [References](References) for further reading.

## See Also

- [Opacity Obfuscation, Edit Functions, and Distributed Secret Securing](Opacity-Obfuscation-and-Edit-Functions)
- [Observer, Diagnosability and Detectability](Observer-Diagnosability-and-Detectability)
- [Supervisory Control](Supervisory-Control)
- [Regular Expressions and Automata Learning](Regular-Expressions-and-Automata-Learning)
