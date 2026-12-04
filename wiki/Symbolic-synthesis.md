# Symbolic (BDD) synthesis

`UltraDES.Symbolic` computes the same maximally permissive, controllable and nonblocking supervisor as
`MonolithicSupervisor`, but represents it with binary decision diagrams (BDDs) instead of an explicit state
set. The explicit product of the plants and specifications is never built, so memory follows the BDD size,
not the number of states. The method follows Thuijsman, Hendriks & Reniers (2024), *Discrete Event Dynamic
Systems* 34:689–732: Algorithm 1 for synthesis, DCSH variable ordering and Algorithm 6 for efficient state
exclusion.

```csharp
using UltraDES.Symbolic;

var sup = DeterministicFiniteAutomaton.SymbolicMonolithicSupervisor(plants, specs);   // options optional
Console.WriteLine(sup.IsEmpty);                 // no nonblocking controllable behaviour
Console.WriteLine(sup.ReachableStateCount);     // BigInteger, number of reachable controlled states
Console.WriteLine(sup.SupervisorBddNodes);      // size of the controlled-behaviour predicate + guards
var x0 = sup.InitialState;                      // one state per automaton (sup.Automata order)
bool ok = sup.IsEnabled(x0, someEvent);         // supervisor and every automaton allow the event
sup.TryStep(x0, someEvent, out var x1);
var dfa = sup.ToDeterministicFiniteAutomaton(); // explicit DFA (reachable part); throws above maxStates
```

The converted DFA keeps the whole alphabet: events that are disabled everywhere still synchronise when it is
composed with other automata. Its generated and marked languages are equal to those of
`MonolithicSupervisor(plants, specs, true)`.

## Semantics

These are the same rules as `MonolithicSupervisor`:

* An event is possible when every automaton whose alphabet has it enables it.
* A state is bad when some uncontrollable event is enabled by the plants (and some plant has it) but a
  specification that has it disables it. An uncontrollable event that only appears in specifications never
  makes a state bad.
* A state is marked when every component is marked.

With `NonBlocking = false` only controllability is enforced.

## Algorithm

* **Encoding.** Each automaton gets ⌈log₂|Q|⌉ current-state bits and as many next-state bits, interleaved.
  The initial state has code 0. A valid-code predicate excludes unused codes.
* **Transition relation.** One relation per event, built only over the automata that have the event; the
  others are untouched (no frame condition, no explicit product).
* **Synthesis.** Start with N = valid states. Repeat until a fixpoint:
  * N := backward reachability of the marked states inside N;
  * B := states that reach a bad state through uncontrollable events;
  * N := N ∧ ¬B.

  Guards: G_e = N ∧ pre_e(N) for each controllable e.
* **Reachability** (`ReachabilityAlgorithm`). All strategies compute the same fixpoints:
  * `Chaining` (default): sweeps over the event relations in the configured edge order. Each relation is applied to the
    whole current set and its result is used at once by the next relation. Sweeps repeat until nothing is added.
  * `Saturation`: the CIF/Ciardo-style variant. Relations are sorted by the deepest BDD level they touch. Each one is
    applied until a local fixpoint, and the sweep restarts from the first relation after any change.
  * `Legacy`: the first version (breadth-first forward search by frontier), kept for comparison.

  Chaining was the fastest on transfer lines, cluster tools and random chains. Saturation was up to ~1.8× faster on
  dining philosophers but much slower on transfer lines. Legacy is orders of magnitude slower on long lines.
* **State exclusion** (`SymbolicStateExclusion`). The requirement "never be in this combination of states" is
  applied as in Algorithm 6:
  * a controllable event's relation is restricted to the pre-image of the allowed states;
  * for an uncontrollable event, the states that would enter the forbidden combination become bad.

  `Naive` treats the forbidden combination as a bad-state predicate instead. Both give the same supervisor
  as the equivalent specification automaton.

## Options (`SymbolicSynthesisOptions`)

| Option | Default | Meaning |
|---|---|---|
| `VariableOrder` | `Dcsh` | `Natural`, `ReverseNatural`, `WeightedCuthillMcKee`, `Sloan` (and reverses), or `Dcsh` = the one of WCM, Sloan and their reverses with the smallest Weighted Event Span |
| `EdgeOrder` | `Model` | order in which the event relations are applied: `Model`, `ReverseModel`, `Sorted`, `ReverseSorted`, `Random` (`RandomSeed`) |
| `ReachabilityAlgorithm` | `Chaining` | `Chaining`, `Saturation` or `Legacy` (see above) |
| `NonBlocking` | `true` | enforce nonblocking |
| `StateExclusions` / `StateExclusionApplication` | empty / `Efficient` | forbidden state combinations, applied by Algorithm 6 or naively |
| `ComputeReachableStates` | `true` | CIF synthesis only (`CifSynthesis`): `false` skips the forward reachability after the fixpoint, like ESCET without `--forward-reach`; the reachable set is then computed on demand (see [CIF models](CIF-models.md)). DFA synthesis ignores it |
| `ExactPeakTracking` | `false` | measure the peak of live BDD nodes before every release (slower) |
| `InitialNodeCapacity`, `CacheSize`, `MaxCacheSize` | 2^12, 2^12, 2^20 | initial node table, initial operation caches and their maximum; the table grows when needed and the caches double with it up to `MaxCacheSize` (fixed when `MaxCacheSize <= CacheSize`) |
| `ShareBddManagerAcrossModules` | `true` | modular variant: one BDD manager for all modules, merges and conflict checks (`false` = one per module, the first version) |

`sup.Statistics` reports the following:

* the variable order used, its WES and the automaton order;
* the edge order, the reachability algorithm and the fixpoint iterations;
* the number of image and pre-image operations (`ImageOperations`);
* the BDD operation count (cache misses);
* the peak used and allocated nodes and the garbage collections;
* the controlled-behaviour and supervisor nodes;
* the reachable states.

## Compositional modular symbolic synthesis

`CompositionalModularSymbolicSupervisor(plants, specs[, out CompositionalSynthesisStatistics])` uses the same
modules, deletion order and merge decisions as `CompositionalModularSupervisor`, but synthesises every module,
and every merged module, symbolically. It returns one `SymbolicSupervisor` per final module.

* **Shared manager** (default). All modules, merges and conflict checks use one BDD manager, with one global DCSH order
  over all automata (one variable block per automaton and role).
* **Conflict checks.** These use the module predicates directly. `SymbolicSupervisor.IsConflicting(supervisors[, out reachable])`
  also accepts supervisors from different managers (it copies their predicates).
* **Releasing memory.** Supervisors of merged modules are released and garbage collected.
* **BDD sizes.** Because of the global order, a module's BDD size can differ from a separate synthesis of that module.
* **State exclusions.** These are accepted. Each one becomes a specification: the product of the automata it lists, without
  the forbidden combination. A forbidden initial combination gives the empty supervisor.

## BDD package (`BddManager`)

This is a dependency-free ROBDD package with integer handles in the style of BuDDy:

* a unique table and computed caches;
* `Ite`, `And`, `Or`, `Not`, `Xor`, `Implies` and `Equiv`;
* `Exists`, `ForAll` and `AndExists` (relational product);
* `Rename`, `Restrict`, `SatCount` and `Support`;
* reference counting (`AddRef`/`DelRef`) with mark-and-sweep garbage collection;
* the counters `OperationCount`, `PeakUsedNodes`, `PeakAllocatedNodes` and `GarbageCollections`.

Garbage collection can run on any allocation. Keep a reference (`AddRef`) on every handle you still need.

## When to use it

Symbolic synthesis pays off when the controlled state space is large but regular. Examples are many similar
components, or products that are far larger than their BDDs. For small problems the explicit algorithm is
faster, because the BDD setup has a cost. See the benchmark notes in the repository (`NOTES.md`).
