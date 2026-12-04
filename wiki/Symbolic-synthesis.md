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

  Guards: G_e = N ∧ pre_e(N) for each controllable e. Reachability applies the event relations in the
  configured edge order.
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
| `EdgeOrder` | `ReverseModel` | order in which the event relations are applied: `Model`, `ReverseModel`, `Sorted`, `ReverseSorted`, `Random` (`RandomSeed`) |
| `NonBlocking` | `true` | enforce nonblocking |
| `StateExclusions` / `StateExclusionApplication` | empty / `Efficient` | forbidden state combinations, applied by Algorithm 6 or naively |
| `ExactPeakTracking` | `false` | measure the peak of live BDD nodes before every release (slower) |
| `InitialNodeCapacity`, `CacheSize` | 2^16, 2^18 | BDD table sizes (the table grows when needed) |

`sup.Statistics` reports the following:

* the variable order used, its WES and the automaton order;
* the edge order and the fixpoint iterations;
* the BDD operation count (cache misses);
* the peak used and allocated nodes and the garbage collections;
* the controlled-behaviour and supervisor nodes;
* the reachable states.

## Compositional modular symbolic synthesis

`CompositionalModularSymbolicSupervisor(plants, specs[, out CompositionalSynthesisStatistics])` uses the same
modules, deletion order and merge decisions as `CompositionalModularSupervisor`, but synthesises every module,
and every merged module, symbolically. It returns one `SymbolicSupervisor` per final module. The
nonconflict of the modules is checked with `SymbolicSupervisor.IsConflicting(supervisors[, out reachable])`
in one shared BDD manager. State exclusions are not accepted here; give them as specifications.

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
