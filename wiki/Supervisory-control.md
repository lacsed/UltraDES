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

`DeterministicFiniteAutomaton.IsConflictingCompositional(supervisors)` gives the same answer as `IsConflicting` but avoids building the full product when possible (Flordal & Malik 2009): events used by only one automaton are hidden, each automaton is simplified with conflict-preserving rules (accessible part, merging of states that can no longer reach a marked state, observation-equivalence quotient with marking as an ω self-loop), and the automata are composed pairwise (the pair with the smallest product of state counts first), abstracting after every step. Automata that share no event with the others are checked separately. The saturation needed for observation equivalence grows quadratically with the τ-closures, so when a bounded estimate exceeds 2,000,000 saturated transitions the component is reduced by strong bisimulation instead (τ as an ordinary label, marking respected). That relation is finer, so the verdict is the same and only the amount of reduction changes. On a cluster tool with 11 chambers this cut the check from 13.7 s and 3.9 GB to 0.3 s and 53 MB.

```csharp
bool conflicting = DeterministicFiniteAutomaton.IsConflictingCompositional(supervisors, out int largest);
// largest = biggest automaton handled during the run (compare with the monolithic product size)
```

The worst case is still exponential in the number of components, but for loosely coupled systems (e.g. transfer lines) the intermediate automata stay far smaller than the monolithic product.

### Compositional modular synthesis

`DeterministicFiniteAutomaton.CompositionalModularSupervisor(plants, specifications)` returns a list of modular supervisors whose synchronous composition has **exactly** the closed-loop behaviour (generated and marked languages) of `MonolithicSupervisor(plants, specifications)`:

1. one module per specification, with a local plant made of the plants that share events with it, closed under shared **uncontrollable** events (plants not touched by any specification get their own module with K = Lm(plant));
2. each module is solved with `MonolithicSupervisor` on its local plant;
3. the local supervisors are checked with `IsConflictingCompositional`; while they conflict, a minimal conflicting subset is found by deletion and merged into one module, which is solved again.

```csharp
var supervisors = DeterministicFiniteAutomaton.CompositionalModularSupervisor(plants, specs, out var stats);
// stats.Merges, stats.FinalModules, stats.LargestSupervisorStates, stats.ConflictChecks ...
```

Why it is exact: the closure of the local plants under uncontrollable events makes the projection of the monolithic supremal language controllable for every local plant (so nothing maximal is lost), and nonconflicting local supervisors compose to a nonblocking controllable sublanguage of the specification (de Queiroz & Cury 2000). It pays off for loosely coupled systems (transfer lines, systems with fixed resource ordering), where no merge is needed; with cyclic conflicts (e.g. dining philosophers with deadlock) the conflicting modules are merged and the cost approaches the monolithic synthesis. The abstraction-based compositional synthesis of Flordal, Malik & Åkesson (supervision equivalence, halfway synthesis) and Mohajerani, Malik & Fabian (synthesis abstractions) is not implemented; here the compositional abstractions are used in the conflict checks.

For large state spaces see [Symbolic (BDD) synthesis](Symbolic-synthesis.md): `SymbolicMonolithicSupervisor` and `CompositionalModularSymbolicSupervisor` compute the same supervisors with BDDs.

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
