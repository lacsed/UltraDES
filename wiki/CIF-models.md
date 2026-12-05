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
(`Efficient` = Algorithm 6 of Thuijsman et al. 2024, applied per edge combination (one edge of each automaton involved in the event) like ESCET's `per-edge`; `Naive` = into the controlled behaviour,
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

## Benchmark results (Google Colab, 2 CPUs, `ComputeReachableStates = false`, Dcsh / Model / Chaining / Efficient)

All 17 models are synthesized; no unsupported CIF feature was found. UltraDES counts agree with ESCET v0.9 `cifdatasynth`
(`-m debug`, DCSH, model orders) on every model: `Efficient` against `--state-req-invs=per-edge`, `Naive` against the default
`all-ctrl-beh`, on all 17 models (build 25077db). Since that build `Efficient` applies the requirement state invariants per
edge combination, as ESCET's `per-edge` does; before it, cat_mouse_tower_v1_n3_k2 had 11,166 states in the controlled-behaviour
predicate against 11,222 (unreachable states only; see KNOWN_BUGS). Peak nodes and operations are not
counted in exactly the same way by the two tools (UltraDES counts live nodes), so compare orders of magnitude; the paper
columns are Table 4 of Thuijsman, Hendriks and Reniers (2024), model edge order.

| Model | Controlled states | = ESCET v0.9 | UltraDES time | peak nodes (UltraDES / ESCET / paper) | BDD operations (UltraDES / ESCET / paper) |
|---|---|---|---|---|---|
| swarm_aggregation | 16 | yes | 0.9 ms | 31 / 159 / 169 | 73 / 2016 / 460 |
| swarm_clustering | 64 | yes | 1.1 ms | 52 / 555 / 598 | 122 / 7808 / 2090 |
| swarm_segregation | 224 | yes | 8.0 ms | 172 / 863 / 889 | 5301 / 39862 / 14200 |
| swarm_formation | 43380 | yes | 5.3 ms | 585 / 4170 / 3410 | 9782 / 103750 / 25500 |
| multi_agent_formation | 150014 | yes | 1.0 s | 21938 / 20821 / 22500 | 8.86e06 / 1.58e06 / 865000 |
| agv | 28790 | yes | 133.0 ms | 2263 / 5201 / 5210 | 1.58e06 / 2.59e06 / 1.02e06 |
| ball_sorting | 1.22e11 | yes | 6.5 s | 11967 / 25682 / 25900 | 7.76e07 / 2.88e07 / 8.47e06 |
| themepark | 6.02e07 | yes | 28.2 ms | 874 / 11786 / 12600 | 71535 / 552334 / 194000 |
| cluster_tool | 1.87e07 | yes | 504.1 ms | 5924 / 11819 / 11800 | 5.89e06 / 5.98e06 / 2.41e06 |
| production_cell | 5.24e08 | yes | 9.1 s | 26681 / 55640 / 70300 | 9.44e07 / 4.79e08 / 2.7e08 |
| cmt_v2_n3_k1 | 2.32e06 | yes | 433.9 ms | 4476 / 492398 / 493000 | 4.69e06 / 8.87e08 / 3.65e08 |
| adas | 2.72e10 | yes | 26.4 ms | 845 / 6585 / 6170 | 66105 / 449779 / 184000 |
| cmt_v1_n3_k2 | 11222 | yes | 216.0 ms | 10073 / 1.82e06 / 1.82e06 | 1.76e06 / 4.24e07 / 1.81e07 |
| lithography_init | 7.21e09 | yes | 3.0 s | 36536 / - / 46300 | 3.69e07 / - / 2.51e07 |
| bridge | 5.92e33 | yes | 1.4 s | 85560 / 309650 / 72000 | 9.58e06 / 2.61e07 / 5.55e06 |
| festo | 1.06e28 | yes | 136.2 ms | 4343 / 34946 / 34900 | 1.58e06 / 6.65e06 / 2.96e06 |
| waterway_lock | 5.96e32 | yes | 74.3 s | 229174 / - / 76600 | 3.04e08 / - / 1.58e07 |

Notes:

* The ESCET runs of lithography_init (default configuration) and waterway_lock hit the 1800 s limit with `-m debug` and
  have no node or operation counts; the paper values are in the last columns.
* The explicit check against `MonolithicSupervisor` (`verify`) is equal on the four swarm models and multi_agent_formation;
  agv exceeded 300 s, ball_sorting ran out of memory and themepark exceeded 5,000,000 explicit states (`CifExplicit` is slow, see KNOWN_BUGS).
* Edge orders (Dcsh, 15 models, BDD operations relative to random edge orders): reverse-model 0.81 (paper 0.79), reverse-sorted 0.94
  (0.89), sorted 0.99 (0.88), model 1.07 (0.95). Reverse-model is the best, as in the paper.
* Variable orders (Model edge order, geometric mean over 13 models of BDD operations relative to Dcsh): WCM 1.11, Sloan 1.12,
  reverse Sloan 1.10, reverse WCM 1.25, Natural 2.18, reverse Natural 2.79. Dcsh is within 1.1x of the best order on 10 of 15 models (worst case 1.73x, swarm_segregation), and the worst
  order costs up to 51x more operations (cluster_tool); lithography_init times out (300 s) with Natural and reverse Natural.
* `Efficient` against `Naive` (BDD operations, Chaining): cmt_v2 4.7e6 against 1.3e7, cmt_v1 1.8e6 against 2.5e6, lithography_init 3.7e7
  against 4.5e7 (going per edge combination cost cmt_v1 +13% operations and +13% time, and changed cmt_v2 and lithography_init by less than 0.5%; the
  other models and all `Naive` runs are bit-for-bit identical in operation counts); the other models have no requirement state invariants and are identical.
* Forward reachability: with `ComputeReachableStates = true` the bridge model needs more than 1800 s and waterway_lock 302 s
  (against 1.5 s and 87 s without it).
* For cat_mouse_tower_v1/v2 UltraDES reaches far fewer peak nodes (1.0e4 and 4.5e3) than ESCET and the paper (1.8e6 and 4.9e5),
  where its Dcsh picks Sloan (probably a different variable graph than ESCET's; not investigated); the paper reports 2.2e4 nodes for the best FORCE+SW order on the first.

