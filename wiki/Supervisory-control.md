# Supervisory control

Supervisory-control workflows separate **plants** (physically possible behavior) from **specifications** (allowed behavior).

## Monolithic synthesis

```csharp
var supervisor = DeterministicFiniteAutomaton.MonolithicSupervisor(
    new[] { plant1, plant2 },
    new[] { specification },
    nonBlocking: true);
```

`MonolithicSupervisor` composes the input models and calculates a supervisor that respects uncontrollable behavior. With `nonBlocking: true`, it also removes behavior that cannot reach a marked state. `MonolithicSupervisorLegacy(plant, spec)` retains the older single-plant/single-specification algorithm for compatibility.

## Local modular synthesis

```csharp
var supervisors = DeterministicFiniteAutomaton
    .LocalModularSupervisor(plants, specifications)
    .ToArray();

bool conflicting = DeterministicFiniteAutomaton.IsConflicting(supervisors);
```

`LocalModularSupervisor` builds supervisors from the plants relevant to each specification, which can avoid a single large global state space. `IsConflicting` checks whether nonblocking local supervisors become blocking when used together. Overloads can include conflict-resolution supervisors and algorithm options.

### Compositional conflict check

`DeterministicFiniteAutomaton.IsConflictingCompositional(supervisors)` gives the same answer as `IsConflicting` but avoids building the full product when possible (Flordal & Malik 2009): events used by only one automaton are hidden, each automaton is simplified with conflict-preserving rules (accessible part, merging of states that can no longer reach a marked state, observation-equivalence quotient with marking as an ω self-loop), and the automata are composed pairwise (the pair with the smallest product of state counts first), abstracting after every step. Automata that share no event with the others are checked separately.

```csharp
bool conflicting = DeterministicFiniteAutomaton.IsConflictingCompositional(supervisors, out int largest);
// largest = biggest automaton handled during the run (compare with the monolithic product size)
```

The worst case is still exponential in the number of components, but for loosely coupled systems (e.g. transfer lines) the intermediate automata stay far smaller than the monolithic product.

## Controllability and disabled events

```csharp
bool controllable = supervisor.IsControllable(plants);
var status = supervisor.Controllability(plants);
var disabled = supervisor.DisabledEvents(plants);
var complete = supervisor.ControllabilityAndDisabledEvents(plants);
```

- `IsControllable` checks whether the candidate supervisor ever tries to prevent plant behavior caused by an uncontrollable event;
- `Controllability` returns the corresponding controllability classification;
- `DisabledEvents` maps supervisor states to plant events disabled at those states;
- `ControllabilityAndDisabledEvents` obtains the classification and map in one operation.

## Reduction and localization

```csharp
var reduced = DeterministicFiniteAutomaton.ReduceSupervisor(plant, supervisor);
var localControllers = DeterministicFiniteAutomaton.LocalizeSupervisor(
    globalPlant, supervisor, agents);
```

`ReduceSupervisor` merges compatible supervisor states while preserving relevant control decisions. `LocalizeSupervisor` derives one local controller per agent so distributed controllers reproduce the global decisions.

Combined synthesis helpers are also available:

- `MonolithicReducedSupervisor`;
- `MonolithicLocalizedSupervisor`;
- `LocalModularReducedSupervisor`;
- `LocalModularLocalizedSupervisor`.

Their optional `maxIt` argument limits reduction/localization iterations; it does not limit synthesis state-space generation.
