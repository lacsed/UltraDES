# Observer, diagnosability, and opacity

## Observer property

```csharp
AbstractEvent[] relevantEvents = { eventA };
bool holds = system.ObserverPropertyVerify(relevantEvents, out var verifier);
var witness = system.ObserverPropertySearch(relevantEvents);
```

`ObserverPropertyVerify` checks whether projected observations preserve the marked-language information required by the observer property. It returns an auxiliary nondeterministic automaton through `out`; `returnOnDead` can stop the search at the first violation. `ObserverPropertySearch` builds the search automaton used to inspect or witness violations.

The observer module also exposes:

- `TarjanSCC`, which finds strongly connected components in a transition graph;
- `StronglyConnectedComponentsAutomaton`, which creates an automaton representation related to those components while accounting for nonrelevant events.

## Observer construction and diagnosability

```csharp
using UltraDES.Diagnosability;

var unobservable = new HashSet<AbstractEvent> { failure };
var observer = DiagnosticsAlgoritms.CreateObserver(system, unobservable);
bool diagnosable = DiagnosticsAlgoritms.IsDiagnosable(observer);
```

`CreateObserver` groups states that cannot be distinguished after hiding the supplied unobservable events. `IsDiagnosable` checks the observer for indefinitely ambiguous normal/faulty behavior. The system must encode normal and post-failure behavior—commonly by composing it with a labeler—so the observer contains the information needed for that check.

## Language-based opacity

```csharp
using UltraDES.Opacity;

bool opaque = OpacityAlgorithms.LanguageBasedOpacity(
    secretLanguage, nonSecretLanguage, unobservable);
```

`LanguageBasedOpacity` projects the secret and nonsecret languages and checks whether an observer can distinguish them.

## State-based opacity notions

UltraDES also provides:

- `InitialStateOpacity`: checks whether an observation can reveal that execution began in a secret state;
- `InitialFinalStateOpacity`: checks whether an observation can reveal a secret initial/final-state relation;
- `CurrentStepOpacity`: checks whether the current state can be known to be secret;
- `KStepsOpacity`: checks whether a state within the last `K` observed steps can be known to have been secret.

```csharp
bool currentStateOpaque = OpacityAlgorithms.CurrentStepOpacity(
    system, unobservableEvents, secretStates, out var estimator);
```

### Initial states (X0)

By default (since UltraDES 3.0.0) the state-based checks start from the automaton's own initial state: `X0 = { automaton.InitialState }` (closed under unobservable events). In 2.2.5.3 the default was every state of the automaton; pass `automaton.States` to recover that convention. Every method also has an overload that receives the set of possible initial states explicitly, placed just before the `out estimator` parameter:

```csharp
// default: X0 = { system.InitialState }
bool a = OpacityAlgorithms.CurrentStepOpacity(system, unobs, secretStates, out var est);

// explicit X0 (use system.States to treat every state as a possible initial state)
bool b = OpacityAlgorithms.CurrentStepOpacity(system, unobs, secretStates, possibleInitialStates, out est);
```

For `InitialStateOpacity` and `InitialFinalStateOpacity` (Saboori & Hadjicostis; Wu & Lafortune) the definition assumes a *set* of possible initial states X0 with the secret S ⊆ X0. With the default X0 = `{ x0 }`, a secret that contains `x0` is always revealed (the result is `false`), so a meaningful check needs the explicit overload with several initial states. An empty or `null` X0, or states that do not belong to the automaton, throw `ArgumentException`/`ArgumentNullException`. `LanguageBasedOpacity` works on regular expressions and has no initial state.

The exact state-set and event-set parameters differ by opacity notion; use the overload appropriate to the installed version. A `true` result means the secret cannot be inferred under that definition and observation model.

## Detectability

`UltraDES.Detectability.DetectabilityAlgorithms` checks whether an observer can determine the current state of the system (Shu, Lin & Ying, IEEE TAC 2007; Shu & Lin, Systems & Control Letters 2011):

- `IsStronglyDetectable`: after a bounded number of observed events, the current state is always known exactly, along every infinite observation;
- `IsWeaklyDetectable`: there is at least one infinite observation along which the state is eventually always known;
- `IsStronglyPeriodicallyDetectable`: along every infinite observation, the state is known exactly at least once in every window of bounded length;
- `IsWeaklyPeriodicallyDetectable`: the same for at least one infinite observation;
- `CreateDetector`: the polynomial detector of Shu & Lin (states are sets of at most two states, except the initial one).

```csharp
using UltraDES.Detectability;

var unobservable = new HashSet<AbstractEvent> { u };
bool strong = system.IsStronglyDetectable(unobservable);                 // X0 = { system.InitialState }
bool strongUnknownStart = system.IsStronglyDetectable(unobservable, system.States); // Shu-Lin setting: X0 = all states
NondeterministicFiniteAutomaton detector = system.CreateDetector(unobservable);
```

Like the opacity methods, the overloads without `initialStates` start from the automaton's initial state; Shu and Lin's original setting (initial state unknown) is obtained by passing `system.States`. The definitions are evaluated over the infinite observations of the system (runs with infinitely many observable events); under the usual assumptions (no deadlocks, no unobservable cycles) this is exactly the definition in the papers, otherwise runs that stop or loop forever on unobservable events are ignored. If there is no infinite observation, the strong notions are vacuously `true` and the weak ones `false`.

Complexity: strong detectability uses the detector (O(|Q|²) states, polynomial); the other three notions use the observer (exponential in |Q| in the worst case; weak detectability is PSPACE-hard in general).
