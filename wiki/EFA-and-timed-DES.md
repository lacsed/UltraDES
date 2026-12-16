# Extended finite automata and timed DES

UltraDES provides two extensions of logical automata for systems with data and discrete time:

* **`UltraDES.Efa`** — extended finite automata (EFAs) with bounded integer and Boolean variables, guards, updates, invariants, explicit flattening, symbolic (BDD) supervisor synthesis with readable guards, a CIF bridge, and a `DiscreteClock` helper.
* **`UltraDES.Timed`** — discrete-time timed discrete-event systems (TDES) in the framework of Brandin and Wonham, with activity transition graphs, timed transition graphs, forcible events, tick preemption, and TDES supervisor synthesis.

---

## Extended finite automata (`UltraDES.Efa`)

An extended finite automaton `E = (Σ, V, L, T, l0, Lm)` (Sköldstam, Åkesson & Fabian, 2007) augments a finite automaton with global bounded variables (`EfaVariable`). Each transition carries an event, a Boolean guard (`EfaExpression`), and a list of variable assignments (`EfaUpdate`). Multiple EFAs are assembled in an `EfaSystem`, where each automaton, state invariant, and event condition has an `EfaRole` (`EfaRole.Plant` or `EfaRole.Specification`).

### Expressions, variables, and updates

* **Variables:** `new EfaVariable(name, lower, upper, initialValue, markedValues)` defines a bounded integer variable over `[lower, upper]` (all values are marked when `markedValues` is `null`). `EfaVariable.Boolean(name, initialValue, markedValues)` creates a Boolean variable (domain `[0, 1]`, rendered as `false`/`true`).
* **Expressions:** `EfaVariable` derives from `EfaExpression`, and `int`/`bool` convert implicitly. Overloaded C# operators build trees: `+`, `-`, `*`, unary `-` for arithmetic; `<`, `<=`, `>`, `>=` for comparisons; `&`, `|`, `!` for Boolean connectives. Use `EqualTo` and `NotEqualTo` for equality (leaving `==` as reference equality), and `In`, `Min`, `Max`, `Div`, `Mod`, `Implies`, `Equivalent`, `IfThenElse` for the remaining operators. `automaton.At(location)`, `automaton.AtAny(locations)`, and `EfaExpression.LocationOf(automaton)` refer to automaton locations.
* **Updates:** `x.Assign(expr)`, `x.Increment(amount = 1)`, and `x.Decrement(amount = 1)` build `EfaUpdate` assignments. Each transition may assign a given variable at most once.

### Example: buffer with counter and both synthesis routes

Two machines `M1` and `M2` share a capacity-2 buffer modeled by a single-location specification EFA and an integer variable `count`. Both synthesis routes — explicit flattening (`FlattenedMonolithicSupervisor`) and symbolic BDD synthesis (`SymbolicSupervisor`) — compute the same maximally permissive, controllable, nonblocking supervisor:

```csharp
using UltraDES;
using UltraDES.Efa;

var s1 = new Event("s1", Controllability.Controllable);
var f1 = new Event("f1", Controllability.Uncontrollable);
var s2 = new Event("s2", Controllability.Controllable);
var f2 = new Event("f2", Controllability.Uncontrollable);

var m1 = new ExtendedFiniteAutomaton("M1", new[] { "idle", "busy" }, "idle", new[] { "idle" })
    .AddTransition("idle", s1, "busy")
    .AddTransition("busy", f1, "idle");

var m2 = new ExtendedFiniteAutomaton("M2", new[] { "idle", "busy" }, "idle", new[] { "idle" })
    .AddTransition("idle", s2, "busy")
    .AddTransition("busy", f2, "idle");

var count = new EfaVariable("count", 0, 2, initialValue: 0, markedValues: new[] { 0 });
var buffer = new ExtendedFiniteAutomaton("Buffer", new[] { "b" }, "b", new[] { "b" })
    .AddTransition("b", f1, "b", count < 2, count.Increment())
    .AddTransition("b", s2, "b", count > 0, count.Decrement());

var system = new EfaSystem()
    .AddPlant(m1)
    .AddPlant(m2)
    .AddSpecification(buffer);

// Route 1: explicit flattening + MonolithicSupervisor
var (flatPlant, flatSpec) = system.Flatten();
DeterministicFiniteAutomaton flatSup = system.FlattenedMonolithicSupervisor();

// Route 2: symbolic BDD synthesis + readable guards
EfaSymbolicSupervisor symSup = system.SymbolicSupervisor();
Console.WriteLine(symSup.ReachableStates);          // matches flatSup.Size

EfaGuard g1 = symSup.GetGuard(s1);
Console.WriteLine(g1);                              // s1: [count <= 1]
Console.WriteLine(g1.Expression);                   // count <= 1
Console.WriteLine(symSup.GetGuard(s2));             // s2: [count >= 1]
Console.WriteLine(g1.ForbiddenStateCount);          // states where s1 is disabled
foreach (EfaState st in g1.ForbiddenStates())
    Console.WriteLine(st);                          // count=2 in every forbidden state
```

`EfaSymbolicSupervisor` also exposes `IsEmpty`, `ControlledBehaviorStates`, `Statistics`, `ControllableEvents`, `InitialState`, `Guards()`, `IsAllowed(state)`, `IsReachable(state)`, `IsEnabled(state, e)`, `CifSupervisor`, and `ToDeterministicFiniteAutomaton(maxStates)` (for small systems).

### Example: mutual exclusion with state invariant and location guards

Specifications can also be written directly as state invariants (`AddStateInvariant`) or event conditions (`AddEventCondition`), and extracted guards can reference locations of other automata:

```csharp
var a = new Event("a", Controllability.Controllable);
var ra = new Event("ra", Controllability.Uncontrollable);
var b = new Event("b", Controllability.Controllable);
var rb = new Event("rb", Controllability.Uncontrollable);

var u1 = new ExtendedFiniteAutomaton("U1", new[] { "idle", "busy" }, "idle", new[] { "idle" })
    .AddTransition("idle", a, "busy")
    .AddTransition("busy", ra, "idle");

var u2 = new ExtendedFiniteAutomaton("U2", new[] { "idle", "busy" }, "idle", new[] { "idle" })
    .AddTransition("idle", b, "busy")
    .AddTransition("busy", rb, "idle");

var mutex = new EfaSystem()
    .AddPlant(u1)
    .AddPlant(u2)
    .AddStateInvariant(EfaRole.Specification, !(u1.At("busy") & u2.At("busy")));

var sup = mutex.SymbolicSupervisor();
Console.WriteLine(sup.GetGuard(a).Expression);      // U2 = idle
Console.WriteLine(sup.GetGuard(b).Expression);      // U1 = idle
```

### EFA semantics and synthesis conventions

* **Synchronous composition.** A global state (`EfaState`) consists of one location per EFA and one value per variable. An event occurs when every EFA whose alphabet contains it (`Alphabet`, including events added with `AddEvents`) has an enabled transition (source location current and guard true). All update right-hand sides on synchronizing transitions are evaluated in the source state; unassigned variables keep their values.
* **Plant and specification variable roles.** `system.RoleOf(variable)` is `EfaRole.Plant` if a plant assigns it, or if nobody assigns it and a plant reads it; otherwise it is `EfaRole.Specification`. A variable cannot be assigned by both plant and specification automata (`ArgumentException`). Plant EFAs, plant state invariants, and plant event conditions may only refer to plant variables and plant locations; specification EFAs, invariants, and conditions may refer to everything. Every event of a specification must belong to some plant alphabet.
* **Marking.** A global state is marked when every EFA is in a marked location, every variable holds one of its `MarkedValues` (all values when `null`), and every marking condition (`AddMarkingCondition`) holds.
* **Out-of-range updates = specification violation.** Following the CIF convention, an update whose evaluated value falls outside `[Lower, Upper]` (or fails to evaluate, e.g. division by zero) is treated as a specification violation. In `Flatten()`, such a plant transition leads to the unmarked sink state `<out_of_range>` in `Plant` and is removed from `Specification`. Consequently, a supervisor disables controllable out-of-range plant transitions, and an uncontrollable one makes its source state bad.
* **Shared-variable ownership rule.** Several synchronizing transitions may assign the same variable on an event; the joint step is possible only when they assign the same value. To keep per-event ownership well defined for the symbolic engine, whenever several EFAs assign a variable on the same event, *every* transition of each of those EFAs on that event must assign it. Partial shared assignment throws `NotSupportedException` during `Validate()` or synthesis.
* **Determinism required for flattening.** `Flatten(maxStates)`, `FlattenedMonolithicSupervisor(nonBlocking, maxStates)`, and `ExtendedFiniteAutomaton.Flatten(maxStates)` require the composition to be deterministic: at most one successor per state and event, and never both an in-range and an out-of-range successor. Nondeterminism throws `InvalidOperationException`.
* **Symbolic guards, care set, and specification restrictions.** `EfaSystem.SymbolicSupervisor(options)` translates the system into a `CifModel` and runs `CifSynthesis.Synthesize`, producing the exact BDD guard `G_e = N ∧ pre_e(N)` (`EfaGuard.Holds(state)`) for each controllable event `e`. The readable `EfaGuard.Expression` (Miremadi, Åkesson & Lennartson, 2008) is exact on the **care set** — the reachable states of the controlled system where the plant EFAs enable `e` (source location current, transition guard true, and plant event conditions true) — and treats states outside the care set as don't-cares to simplify the formula. Inside the care set, `AllowedStates()` are the states where the supervisor enables `e` and `ForbiddenStates()` are those where it disables `e`. The guard therefore **includes all specification restrictions** on `e` (specification guards, invariants, domain bounds, and synthesized control restrictions): in the buffer example above, `s2` receives `count >= 1` (carrying the buffer's `count > 0`) while `s1` receives `count <= 1`. The plant EFAs, the specification EFAs as state observers, and the guards together yield the controlled system.

### CIF bridge (`ToCifModel` and `FromCifModel`)

An `EfaSystem` converts to and from an elaborated `CifModel` (see [CIF models](CIF-models.md)):

```csharp
using UltraDES.Cif;
using UltraDES.Efa;

CifModel cifModel = system.ToCifModel();
CifSymbolicSupervisor cifSup = CifSynthesis.Synthesize(cifModel);

CifModel imported = CifImporter.FromFile("station6.cif");
EfaSystem efaFromCif = EfaSystem.FromCifModel(imported);
var sup = efaFromCif.FlattenedMonolithicSupervisor();
```

`ToCifModel` folds the initial value of each single-owner variable into its owning automaton's `InitialPredicate` (matching CIF elaboration) and places initial equalities for unassigned or shared variables into `AdditionalInitialPredicates`. `FromCifModel` maps CIF `plant` automata to plants, `requirement` and `supervisor` automata to specifications, discrete variables to `EfaVariable`, and invariants to state invariants and event conditions (non-location marked predicates become `AddMarkingCondition`, while single-variable `AdditionalMarkedPredicates` disjunctions of equalities restore `EfaVariable.MarkedValues`). Round-tripping `EfaSystem.FromCifModel(system.ToCifModel())` is supported for systems with single-owner, unassigned, and shared variables as well as `MarkedValues`.

`FromCifModel` also accepts component-level `initial` predicates (`AdditionalInitialPredicates`) that are conjunctions (`and`) of simple equalities to constants (`v = c`, `c = v`, including elaborated location predicates `A.loc`) and Boolean atoms (`v`, `not v`); disjunctions, ordering/inequality comparisons, arithmetic, multi-variable predicates, conflicting or out-of-domain values, and unfixed non-singleton unowned variables throw `NotSupportedException`.

### Discrete clocks (`DiscreteClock`)

`DiscreteClock` wraps a bounded `EfaVariable` over `[0, max]` (initial value `0`) that counts occurrences of `tick` (`DiscreteClock.DefaultTick`, identical to `TdesSupervisoryControl.DefaultTick`):

* `Reset()` returns `c := 0`; `Advance()` returns `c := c + 1`; `AdvanceSaturating()` returns `c := min(c + 1, Max)`.
* `AtLeast(ticks)` returns `c >= ticks`; `AtMost(ticks)` returns `c <= ticks`.
* `AddTickSelfLoops(automaton, tick, locations)` adds a `tick` self-loop with guard `c < Max` and update `c := c + 1` to each listed location (a pending deadline blocks `tick`).
* `AddSaturatingTickSelfLoops(automaton, tick, locations)` adds an unguarded `tick` self-loop with `c := min(c + 1, Max)` (no deadline).

```csharp
var tick = DiscreteClock.DefaultTick;
var start = new Event("start", Controllability.Controllable);
var done = new Event("done", Controllability.Uncontrollable);

var clock = new DiscreteClock("c", max: 3);
var machine = new ExtendedFiniteAutomaton("M", new[] { "idle", "busy" }, "idle", new[] { "idle" })
    .AddTransition("idle", start, "busy", clock.Reset())
    .AddTransition("busy", done, "idle", clock.AtLeast(2))
    .AddTransition("idle", tick, "idle");
clock.AddTickSelfLoops(machine, tick, "busy");

// Once started, "done" requires at least 2 ticks and cannot be delayed past 3 ticks.
DeterministicFiniteAutomaton dfa = machine.Flatten();
```

---

## Timed discrete-event systems (`UltraDES.Timed`)

`UltraDES.Timed` implements the discrete-time TDES framework of Brandin and Wonham (1994). Time advances with a global uncontrollable `tick` event (`TdesSupervisoryControl.DefaultTick`), and each activity event has lower and upper time bounds in ticks.

### Activity and timed transition graphs (`ActivityTransitionGraph`)

An `ActivityTransitionGraph` represents the deterministic untimed model `G_act` together with event time bounds `(lower, upper)` (`0 <= l_σ <= u_σ`):

* **Prospective event** (finite `upper`): must occur (or be disabled by another event) before `u_σ` ticks elapse.
* **Remote event** (`upper = null`, i.e. `u_σ = ∞`): no upper deadline.

`ToTimedTransitionGraph(tick = null, maxStates = 1_000_000)` builds the timed transition graph (TTG), a `DeterministicFiniteAutomaton` over `Σ_act ∪ {tick}` whose states are named `activity[e1=t1,e2=t2,...]` and marked iff their activity is marked. Each activity event `σ` has a countdown timer initialized to its default value `u_σ` (prospective) or `l_σ` (remote), starting from `(a0, defaults)`:

* **`tick` transitions:** `tick` is defined at `(a, t)` unless some prospective event enabled at `a` has `t_σ = 0` (a pending deadline preempts `tick`). Taking `tick` decrements the timer of every enabled event (remote timers stop at `0`) and keeps the default value for disabled events.
* **Activity transitions:** an event `σ` enabled at `a` is eligible when `t_σ <= u_σ - l_σ` (prospective) or `t_σ = 0` (remote). Taking `σ` moves to `a' = δ_act(a, σ)`, resets `σ`'s own timer to its default, preserves the timer of every other event enabled at both `a` and `a'`, and resets the rest to their defaults.

Multiple TDES components are composed with `ParallelCompositionWith` / `ParallelComposition`, synchronizing on `tick`. `TdesSupervisoryControl.IsActivityLoopFree(tdes, tick)` checks the standing Brandin–Wonham assumption that no reachable cycle consists only of activity events (every reachable cycle contains `tick`).

#### Example: timed transition graph

```csharp
using UltraDES;
using UltraDES.Timed;

var alpha = new Event("alpha", Controllability.Controllable);
var beta = new Event("beta", Controllability.Controllable);

var ttg = new ActivityTransitionGraph("G", new[] { "0" }, "0", new[] { "0" })
    .AddTransition("0", alpha, "0", lower: 1, upper: 1)
    .AddTransition("0", beta, "0", lower: 2, upper: 3)
    .ToTimedTransitionGraph();

Console.WriteLine(ttg.Size);                                    // 8
Console.WriteLine(ttg.InitialState);                            // 0[alpha=1,beta=3]
Console.WriteLine(TdesSupervisoryControl.IsActivityLoopFree(ttg)); // True
```

### TDES controllability, forcible events, and tick preemption (`TdesSupervisoryControl`)

* **`tick` and forcible events.** Controllable (`prohibitible`) activity events may be disabled by a supervisor; `tick` is not prohibitible, but it can be **preempted** by a **forcible** event: a supervisor may forbid `tick` in a state where it keeps at least one eligible forcible event enabled. Forcible events are passed explicitly as `IEnumerable<AbstractEvent> forcibleEvents`, because forcibility is independent of controllability (an uncontrollable event can be forcible, and a controllable one need not be).
* **TDES controllability.** Language `K` is TDES-controllable with respect to plant `G` iff for every prefix `s` of `K`:
  * `Elig_K(s) ⊇ Elig_G(s) ∩ (Σ_u ∪ {tick})` when `Elig_K(s) ∩ Σ_for = ∅`, and
  * `Elig_K(s) ⊇ Elig_G(s) ∩ Σ_u` when `Elig_K(s) ∩ Σ_for ≠ ∅`.

  Without forcible events this reduces to standard Ramadge–Wonham controllability with `tick` uncontrollable.
* **Alphabet convention.** Events outside the specification alphabet are unrestricted by the specification, and **events outside the plant alphabet never occur** in the closed loop.

`TdesSupervisoryControl` provides:

* `DefaultTick` — shared uncontrollable `Event("tick", Controllability.Uncontrollable)`.
* `IsControllable(plant, supervisor, forcibleEvents, tick)` and `ControllabilityViolations(plant, supervisor, forcibleEvents, tick)` — check TDES controllability and list `(PlantState, SupervisorState, Event)` violations.
* `SupremalControllableSublanguage(plant, specification, forcibleEvents, tick, nonBlocking)` — computes the supremal TDES-controllable (and, by default, nonblocking) sublanguage as a supervisor DFA over `(plant, specification)` pairs.
* `MonolithicSupervisor(plants, specifications, forcibleEvents, tick, nonBlocking)` — composes plants and specifications via parallel composition and calls `SupremalControllableSublanguage`.
* `TickPreemptions(plant, supervisor, forcibleEvents, tick)` — returns the reachable closed-loop states where `plant` allows `tick` but `supervisor` preempts it, together with the enabled `ForcedEvents`.
* `IsActivityLoopFree(tdes, tick)` — verifies that every reachable cycle contains `tick`.

#### Example: endangered pedestrian with a forcible event

A car passes (`p`, uncontrollable) after exactly 2 ticks; a pedestrian can jump to the curb (`j`, controllable and forcible) after at least 1 tick. The specification requires `j` to happen before `p`. Without forcing `j`, no supervisor exists; with `j` forcible, the supervisor preempts the second `tick` by forcing `j`:

```csharp
using UltraDES;
using UltraDES.Timed;

var tick = TdesSupervisoryControl.DefaultTick;
var j = new Event("j", Controllability.Controllable);   // pedestrian jumps (forcible)
var p = new Event("p", Controllability.Uncontrollable); // car passes

var car = new ActivityTransitionGraph("CAR", new[] { "a", "g" }, "a", new[] { "g" })
    .AddTransition("a", p, "g", lower: 2, upper: 2)
    .ToTimedTransitionGraph();

var ped = new ActivityTransitionGraph("PED", new[] { "r", "c" }, "r", new[] { "c" })
    .AddTransition("r", j, "c", lower: 1, upper: null)
    .ToTimedTransitionGraph();

var plant = car.ParallelCompositionWith(ped);

var s0 = new State("s0", Marking.Marked);
var s1 = new State("s1", Marking.Marked);
var spec = new DeterministicFiniteAutomaton(new[]
{
    new Transition(s0, tick, s0), new Transition(s0, j, s1),
    new Transition(s1, tick, s1), new Transition(s1, p, s1),
}, s0, "JumpFirst");

var sup = TdesSupervisoryControl.SupremalControllableSublanguage(plant, spec, new[] { j });
// Equivalent from the component TTGs:
// var sup = TdesSupervisoryControl.MonolithicSupervisor(new[] { car, ped }, new[] { spec }, new[] { j });

bool ok = TdesSupervisoryControl.IsControllable(plant, sup, new[] { j }); // True
var preemptions = TdesSupervisoryControl.TickPreemptions(plant, sup, new[] { j });
// preemptions.Count == 1; preemptions[0].ForcedEvents contains j

// Without forcible events, the supervisor is invalid (tick is illegally disabled) and synthesis is empty:
var violations = TdesSupervisoryControl.ControllabilityViolations(plant, sup, Array.Empty<AbstractEvent>());
var emptySup = TdesSupervisoryControl.SupremalControllableSublanguage(plant, spec, Array.Empty<AbstractEvent>());
```


## Scaling of the two synthesis routes

Transfer line of n machines with n-1 buffers of capacity k (`EfaBenchmark`, "line": the buffer counters are shared plant variables whose range violation is the specification; "spec": the same buffers as specification EFAs). Measured on a Colab TPU V5E1 VM (AMD EPYC 7B13, 24 vCPU, 47 GB RAM, .NET 8.0.428; one case per process, 300 s timeout). "Flatten" is `Flatten` plus `MonolithicSupervisor`; "symbolic" is `SymbolicSupervisor` (default options) plus guard extraction.

| n | k | state space | supervisor states | flatten (s) | symbolic (s) |
|---|---|---|---|---|---|
| 6 | 2 | 15,552 | 6,250 | 0.8 | 0.07 |
| 8 | 2 | 559,872 | 156,250 | 23 | 0.08 |
| 9 | 2 | 3.4e6 | 781,250 | 145 (14.7 GB) | 0.09 |
| 10 | 2 | 2.0e7 | 3.9e6 | timeout | 0.11 |
| 15 | 2 | 1.6e11 | 1.2e10 | - | 0.22 |
| 3 | 100 | 81,608 | 80,802 | 1.9 | 0.28 |
| 3 | 1000 | 8.0e6 | 8.0e6 | 184 (19 GB) | 13.8 |
| 3 | 3000 | 7.2e7 | 7.2e7 | timeout | 148 |

Flattening grows with the number of states (about 6x per added machine); the symbolic route is nearly flat in the number of machines, but its cost grows quickly with the counter range because plain binary encodings of `count + 1` and `count - 1` have large BDDs. The specification-EFA variant behaves similarly.

---

## Limitations

* **`EfaSystem.FromCifModel`:** monitored events (`monitor`), `AdditionalInitialPredicates` outside conjunctions of variable/location constant equalities and Boolean `v` / `not v` atoms (such as disjunctions, inequalities, arithmetic, or multi-variable predicates), conflicting or out-of-domain initial values, unfixed non-singleton unowned variables, and automata without a unique initial state (or with more than 4,000,000 local states to solve the initial state) are not supported and throw `NotSupportedException`.
* **No forcing in symbolic EFA synthesis:** `EfaSystem.SymbolicSupervisor` treats `tick` as an ordinary uncontrollable event (no forcible events or tick preemption). To use forcible events with a `DiscreteClock` EFA, flatten it first and synthesize with `TdesSupervisoryControl`.
* **No continuous time:** real-valued clocks and continuous-time timed automata are not supported; only discrete-time ticks (Brandin–Wonham TDES) are implemented.
* **Flattening requires determinism:** `EfaSystem.Flatten`, `EfaSystem.FlattenedMonolithicSupervisor`, and `ExtendedFiniteAutomaton.Flatten` throw `InvalidOperationException` on nondeterministic EFA compositions, and explicit expansion grows exponentially with the number of automata and variable domain sizes (bounded by `maxStates`).
* **Shared variable assignments and CIF export:** partial shared assignment on an event throws `NotSupportedException`. Models with shared variables exported via `ToCifModel()` work with `CifSynthesis` but not with `CifExplicit`. In symbolic synthesis, `Div` and `Mod` require a non-zero constant divisor.

---

## References

* M. Sköldstam, K. Åkesson and M. Fabian, "Modeling of discrete event systems using finite automata with variables", 46th IEEE Conference on Decision and Control (CDC 2007), 3387–3392, 2007. doi:10.1109/CDC.2007.4434894
* S. Miremadi, K. Åkesson and B. Lennartson, "Extraction and representation of a supervisor using guards in extended finite automata", 9th International Workshop on Discrete Event Systems (WODES 2008), 193–199, 2008. doi:10.1109/WODES.2008.4605944
* L. Ouedraogo, R. Kumar, R. Malik and K. Åkesson, "Nonblocking and safe control of discrete-event systems modeled as extended finite automata", IEEE Transactions on Automation Science and Engineering 8(3), 560–569, 2011. doi:10.1109/TASE.2011.2124457
* B. A. Brandin and W. M. Wonham, "Supervisory control of timed discrete-event systems", IEEE Transactions on Automatic Control 39(2), 329–342, 1994. doi:10.1109/9.272327
* S. B. Thuijsman, D. Hendriks and M. A. Reniers, "Reducing the computational effort of symbolic supervisor synthesis", Discrete Event Dynamic Systems 34, 689–732, 2024. doi:10.1007/s10626-024-00403-4
