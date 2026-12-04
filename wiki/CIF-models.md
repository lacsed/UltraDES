# CIF models (import and data-based symbolic synthesis)

Namespace `UltraDES.Cif`. UltraDES reads a subset of the Eclipse ESCET CIF language and synthesizes a supervisor for it
symbolically (BDDs), with the semantics of ESCET's data-based synthesis (`cifdatasynth`, v0.9).

```csharp
using UltraDES.Cif;
using UltraDES.Symbolic;

var model = CifImporter.FromFile("agv.cif");             // imports are resolved relative to the file
var sup = CifSynthesis.Synthesize(model);                  // or with new SymbolicSynthesisOptions { ... }
Console.WriteLine(sup.ControlledBehaviorStates);           // 28790, the "at most" count printed by ESCET
Console.WriteLine(sup.ReachableStates);                    // 4406 reachable states of the controlled system
var v = new int[model.Variables.Count];                    // a valuation: location index / variable value per variable
bool ok = sup.IsEnabled(v, model.FindEvent("AGV1.e11"));
var dfa = sup.ToDeterministicFiniteAutomaton();            // small models only
```

## Supported subset

* `plant` / `requirement` automata (`supervisor` kind is parsed but treated as requirement), locations, `initial` / `marked`
  (also with predicates), edges with several events, guards (`when`), updates (`do x := e`, also `if` updates), `goto`,
  `alphabet`, `monitor`.
* `controllable` / `uncontrollable` events (plain `event` only with a `c_` / `u_` prefix).
* `disc` variables of type `bool`, `int[a..b]` or enumeration, initial values (`= e`, `in any`, `in {..}`); `const`,
  `alg` (inlined), `enum`, `type`.
* `group`, `group def`, `plant def` / `requirement def` with event, `alg` and other parameters, instantiation, `import`.
* Invariants: state invariants and state/event invariants (`e needs P`, `P disables e`, with or without the word
  `invariant`, named or not, at any level, inside locations), with kind `plant` or `requirement`.
* Expressions: logic, comparison, `+ - * div mod`, `min`, `max`, `abs`, `if`, `switch`.

Not supported (`CifUnsupportedException`): continuous/real/unbounded variables, functions, tuples, lists, strings,
channels, `tau`, `input` variables, `urgent`, `now`, SVG/print declarations.

## Synthesis semantics

As in ESCET v0.9: the uncontrolled system is the product of all automata, requirement automata acting as plants that do
not block (they monitor their alphabet); requirement automata and requirement state/event invariants become conditions on
their events (guards for controllable events; for uncontrollable events, the states where the plant enables the event but
the condition fails are bad); integer updates that leave the variable range are an implicit requirement; plant
invariants restrict the uncontrolled system; requirement state invariants are applied with `StateExclusionApplication`
(`Efficient` = Algorithm 6 of Thuijsman et al. 2024, like ESCET's `per-edge`; `Naive` = into the controlled behaviour,
like ESCET's default `all-ctrl-beh`). Then the fixpoint is the one of `SymbolicMonolithicSupervisor`, with the same
options (variable order heuristics over the CIF variables, edge orders, reachability algorithms, BDD table and caches).

`ControlledBehaviorStates` counts the valuations in the final controlled-behaviour predicate (ESCET prints it as
"Controlled system: at most N states"); with `Efficient`, unreachable states that violate a requirement state invariant
may still be counted, as with ESCET's `per-edge`. `ReachableStates` is exact.

### Forward reachability (`ComputeReachableStates`)

By default (`ComputeReachableStates = true`) synthesis also computes the states reachable from the allowed initial states.
This step is not part of the synthesis fixpoint and ESCET does not do it by default (`--forward-reach=no`), but it can
cost far more than the fixpoint: on the bridge model the fixpoint takes about 3 s (9.6e6 BDD operations, 85,560 peak
nodes) while the forward reachability BDD grows past 4 million nodes and the run exceeds 1800 s.

```csharp
var sup = CifSynthesis.Synthesize(model, new SymbolicSynthesisOptions { ComputeReachableStates = false });
sup.ControlledBehaviorStates;   // same as with true
sup.IsAllowed(v); sup.EnabledEvents(v); sup.Successors(v, e);   // same, need no reachability
sup.ReachableStates;            // computed on first use (once), then reused
```

With `false`: `ControlledBehaviorStates`, `IsAllowed`, `IsEnabled`, `EnabledEvents` and `Successors` do not depend on
reachability and give the same answers. `ReachableStates`, `IsReachable` and `ToDeterministicFiniteAutomaton` compute the
reachable set on demand the first time (no exception; it can be expensive, as it is with `true`). `Statistics.ReachableStates`
is `0` (not computed) and the node and operation counters cover synthesis only. `CifBenchmark` uses `false` by default (its
last argument switches it on).

`CifExplicit.ToPlantAndSpecification(model)` expands the model explicitly (for small models) into a plant DFA and a
specification DFA, so that `MonolithicSupervisor` can be used as an independent check.

## Benchmark models

The 17 models of Table 1 of Thuijsman, Hendriks and Reniers (2024) are in `UltraDES.Tests/CifModels` (ESCET v0.9, MIT
License). All of them are imported; `CifModel.PlantStateSpaceSize` reproduces the worst-case state space sizes of Table 1
(Bridge: the table counts only locations; the model also has 21 boolean fault variables, a factor 2^21).
`CifBenchmark` (with `cif_driver.py`) measures time, memory, peak BDD nodes, BDD operations and state counts for every
option combination.
