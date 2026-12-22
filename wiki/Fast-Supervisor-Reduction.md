# Fast Supervisor Reduction and Localization (O(n²))

Supervisor reduction and supervisor localization replace a supervisor by a smaller automaton, or by a set of small local controllers, that enforce exactly the same closed-loop behaviour on the plant. The classical Su–Wonham reduction (`ReduceSupervisor`) and Cai–Wonham localization (`LocalizeSupervisor`) repeatedly test whether two states, or two groups of states, are *control consistent*, and the same pair may be re-examined many times after other merges. Liu, Wu, Zhang, Cai and Cai (International Journal of Control, 2025) observed that these repeated tests dominate the running time and proposed a **pair-memoized** algorithm that never repeats a control-consistency test, giving a running time quadratic in the number (n) of supervisor states.

UltraDES exposes this algorithm as an additive option: the existing `ReduceSupervisor`, `LocalizeSupervisor` and symbolic reduction methods keep their signatures and behaviour, and the fast variants are new methods and one new symbolic option.

## Idea of the algorithm

For every supervisor state the algorithm records the events it enables, the controllable events it disables (enabled by the plant at a matching plant state but disabled by the supervisor) and its marking requirements. Two classes of states conflict directly when one enables a target event that the other disables, or when their marking requirements disagree.

The fast algorithm maintains, over the *current* classes:

- a **non-mergeable table** of class pairs known to be incompatible, either directly or because merging them would force, through the congruence condition, the merge of an incompatible pair of successors;
- the **predecessor lists** of every class under every event, used to push incompatibilities backwards: if (X) and (Y) are non-mergeable, then for every event (e) every predecessor of (X) under (e) is non-mergeable with every predecessor of (Y) under (e).

The table is initialized with the direct conflicts and closed under backward propagation. Candidate pairs are then considered greedily (states that disable fewer events first, then states that enable more events). A pair already present in the table is rejected by a single lookup. Otherwise the merge and all the successor merges it forces (its congruence closure) are applied tentatively; if any forced union is incompatible, the tentative changes are rolled back, the pair is added to the table and the new incompatibility is propagated. If the closure is compatible it is committed, and newly created conflicts of the merged classes are recorded and propagated. Every pair enters the non-mergeable table at most once, so all table updates cost (O(|\Sigma| n^2)) bit operations in total and, together with the (O(n^2)) cost of redirecting absorbed identifiers, the algorithm runs in time quadratic in (n).

The greedy order and the merge rules follow the control-cover construction, so the reduced supervisor is closed-loop equivalent to the original one: (L(G \parallel S_{red}) = L(G \parallel S)) and, when marking is preserved, (L_m(G \parallel S_{red}) = L_m(G \parallel S)). Because a merge is rejected only when it violates control consistency or the congruence condition, the fast reduction may return fewer states than `ReduceSupervisor`; neither method guarantees a minimum-state supervisor.

To make the result reproducible, the fast algorithm orders supervisor states by name before indexing them, so the result does not depend on the internal enumeration order of `States`.

## API

| Task | API |
| --- | --- |
| Reduce a supervisor with the O(n²) algorithm | `DFA.ReduceSupervisorFast(plant, supervisor, options)` or `FastSupervisorReductionAlgorithms.ReduceSupervisorFast(...)` |
| Localize a supervisor per controllable event (default) or per agent | `DFA.LocalizeSupervisorFast(plant, supervisor, options)` or `FastSupervisorReductionAlgorithms.LocalizeSupervisorFast(...)` |
| Configure marking preservation, per-event vs per-agent localization, agents and target events | `FastSupervisorReductionOptions` (`PreserveMarking`, `LocalizeByEvent`, `Agents`, `TargetEvents`, `KeepUnusedSupervisorEvents`) |
| Inspect the reduced supervisor and the merged classes | `FastSupervisorReductionResult.ReducedSupervisor`, `FastSupervisorReductionResult.Classes` |
| Inspect the localized controllers | `FastSupervisorLocalizationResult.Controllers`, `.MarkingController`, `.AgentSupervisors`, `.AllControllers` |
| Inspect memoization statistics | `FastSupervisorReductionStatistics` (`PairChecksPerformed`, `NonMergeableCacheHits`, `DirectConflicts`, `PropagatedIncompatibilities`, `Elapsed`) |
| Use the fast merging inside symbolic-to-DFA reduction and symbolic localization | `new SymbolicReductionOptions { UseFastPairMemoization = true }` |

`ReduceSupervisorFast` returns a `FastSupervisorReductionResult`. `LocalizeSupervisorFast` returns a `FastSupervisorLocalizationResult`; by default it builds one controller per controllable event that is disabled somewhere, plus a marking controller when marking is preserved and some reachable state is marked in the plant but not in the supervisor. Set `LocalizeByEvent = false` and supply `Agents` to obtain one localized supervisor per agent, as `LocalizeSupervisor` does. The parallel composition of the plant with `AllControllers` reproduces the closed loop.

## Quick example: reduction

This example uses the two-machine mutual-exclusion system from the Supervisory Control page, reduces its supervisor with both algorithms and checks closed-loop equivalence.

```csharp
using System;
using System.Linq;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var a = new Event("start A", Controllability.Controllable);
var b = new Event("start B", Controllability.Controllable);
var x = new Event("end A", Controllability.Uncontrollable);
var y = new Event("end B", Controllability.Uncontrollable);
var free = new State("free", Marking.Marked);
var busy = new State("busy");
DFA Machine(Event start, Event end, string name) => new DFA(new Transition[] {
    (free, start, busy), (busy, end, free)
}, free, name);
var agents = new[] { Machine(a, x, "A"), Machine(b, y, "B") };
var power = new DFA(new Transition[] {
    (free, a, busy), (free, b, busy), (busy, x, free), (busy, y, free)
}, free, "Power");
var plant = DFA.ParallelComposition(agents);
var sup = DFA.MonolithicSupervisor(agents, new[] { power });

var legacy = DFA.ReduceSupervisor(plant, sup);
var fast = DFA.ReduceSupervisorFast(plant, sup);

var reference = DFA.ParallelComposition(plant, sup).Minimal;
Console.WriteLine($"Supervisor: {sup.Size} states");
Console.WriteLine($"ReduceSupervisor: {legacy.Size} states");
Console.WriteLine($"ReduceSupervisorFast: {fast.ReducedSupervisor.Size} states");
Console.WriteLine($"Closed loop preserved: {DFA.Isomorphism(reference, DFA.ParallelComposition(plant, fast.ReducedSupervisor).Minimal)}");
Console.WriteLine(fast.Statistics);
foreach (var cls in fast.Classes)
    Console.WriteLine($"  class: {string.Join(", ", cls.Select(s => s.ToString()))}");
```

## Localization

Per-event localization produces one controller for each controllable event that the supervisor disables in at least one reachable state. Per-agent localization produces one localized supervisor for each supplied agent.

```csharp
using System;
using System.Linq;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var a = new Event("start A", Controllability.Controllable);
var b = new Event("start B", Controllability.Controllable);
var x = new Event("end A", Controllability.Uncontrollable);
var y = new Event("end B", Controllability.Uncontrollable);
var free = new State("free", Marking.Marked);
var busy = new State("busy");
DFA Machine(Event start, Event end, string name) => new DFA(new Transition[] {
    (free, start, busy), (busy, end, free)
}, free, name);
var agents = new[] { Machine(a, x, "A"), Machine(b, y, "B") };
var power = new DFA(new Transition[] {
    (free, a, busy), (free, b, busy), (busy, x, free), (busy, y, free)
}, free, "Power");
var plant = DFA.ParallelComposition(agents);
var sup = DFA.MonolithicSupervisor(agents, new[] { power });
var reference = DFA.ParallelComposition(plant, sup).Minimal;

// One controller per controllable event (Cai and Wonham, 2010).
var byEvent = DFA.LocalizeSupervisorFast(plant, sup);
foreach (var kv in byEvent.Controllers)
    Console.WriteLine($"Controller for {kv.Key}: {kv.Value.Size} states");
Console.WriteLine($"Marking controller: {(byEvent.MarkingController == null ? "none" : byEvent.MarkingController.Size + " states")}");
var eventLoop = DFA.ParallelComposition(new[] { plant }.Concat(byEvent.AllControllers));
Console.WriteLine($"Per-event localization preserves the closed loop: {DFA.Isomorphism(reference, eventLoop.Minimal)}");

// One localized supervisor per agent, as in LocalizeSupervisor.
var byAgent = DFA.LocalizeSupervisorFast(plant, sup,
    new FastSupervisorReductionOptions { LocalizeByEvent = false, Agents = agents });
foreach (var loc in byAgent.AgentSupervisors)
    Console.WriteLine($"{loc.Name}: {loc.Size} states");
var agentLoop = DFA.ParallelComposition(new[] { plant }.Concat(byAgent.AgentSupervisors));
Console.WriteLine($"Per-agent localization preserves the closed loop: {DFA.Isomorphism(reference, agentLoop.Minimal)}");
```

## Symbolic reduction with fast pair memoization

When a supervisor is synthesized symbolically with binary decision diagrams, `SymbolicSupervisor.ReduceToDeterministicFiniteAutomaton` and `LocalizeByEvent` first compute a control-congruence quotient of BDD blocks and then greedily merge compatible blocks. Setting `UseFastPairMemoization = true` performs that block merging with the same pair-memoized O(n²) engine. The option defaults to `false`, which keeps the historical behaviour, and it is ignored when `MaxMergeIterations` is set to a finite value, because the fast algorithm does not count merge iterations.

```csharp
using System;
using System.Linq;
using UltraDES;
using UltraDES.Symbolic;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var i1 = new State("I1", Marking.Marked);
var w1 = new State("W1");
var a1 = new Event("a1", Controllability.Controllable);
var b1 = new Event("b1", Controllability.Uncontrollable);
var m1 = new DFA(new Transition[] { (i1, a1, w1), (w1, b1, i1) }, i1, "M1");

var i2 = new State("I2", Marking.Marked);
var w2 = new State("W2");
var a2 = new Event("a2", Controllability.Controllable);
var b2 = new Event("b2", Controllability.Uncontrollable);
var m2 = new DFA(new Transition[] { (i2, a2, w2), (w2, b2, i2) }, i2, "M2");

var e0 = new State("Empty", Marking.Marked);
var e1 = new State("Full");
var buffer = new DFA(new Transition[] { (e0, b1, e1), (e1, a2, e0) }, e0, "Buffer");

var plants = new[] { m1, m2 };
var specs = new[] { buffer };
var sym = DFA.SymbolicMonolithicSupervisor(plants, specs);
var mono = DFA.MonolithicSupervisor(plants, specs, true);

var standard = sym.ReduceToDeterministicFiniteAutomaton();
var fast = sym.ReduceToDeterministicFiniteAutomaton(new SymbolicReductionOptions { UseFastPairMemoization = true });
var fastLoc = sym.LocalizeByEvent(new SymbolicReductionOptions { UseFastPairMemoization = true });

Console.WriteLine($"Standard symbolic reduction: {standard.ReducedStateCount} states");
Console.WriteLine($"Fast symbolic reduction: {fast.ReducedStateCount} states");
Console.WriteLine($"Fast reduction matches monolithic: {DFA.Isomorphism(mono.Minimal, DFA.ParallelComposition(plants.Append(fast.ReducedSupervisor)).Minimal)}");
Console.WriteLine($"Fast localization matches monolithic: {DFA.Isomorphism(mono.Minimal, DFA.ParallelComposition(plants.Concat(fastLoc.AllControllers)).Minimal)}");
```

## Benchmarks

Measured on the transfer-line family (Release build, .NET 8). Times are medians of three runs and vary with the machine; the legacy `ReduceSupervisor` is itself sensitive to the internal state order, so its state count and time vary between processes.

| Model | Supervisor states | `ReduceSupervisor` states | `ReduceSupervisorFast` states | Legacy time | Fast time | Pair checks | Non-mergeable hits |
| --- | --- | --- | --- | --- | --- | --- | --- |
| TransferLine(5, 2) | 1250 | about 260–650 | 81 | about 2–10 s | about 0.6 s | 768137 | see statistics |
| TransferLine(6, 1) | 486 | 32 | 32 | about 16 s | about 65 ms | 111854 | 111848 |

The column "Non-mergeable hits" counts mergeability queries answered directly from the memoized table, that is, control-consistency re-explorations avoided by memoization. On TransferLine(6, 1) almost every query is answered this way.

## References

- Y. Liu, L. Wu, R. Zhang, Z. Cai and K. Cai (2025). "A new algorithm for supervisor reduction/localisation of discrete-event systems." *International Journal of Control* 98(2), 481–491. doi:10.1080/00207179.2024.2332518
- R. Su and W. M. Wonham (2004). "Supervisor Reduction for Discrete-Event Systems." *Discrete Event Dynamic Systems* 14(1), 31–53.
- K. Cai and W. M. Wonham (2010). "Supervisor Localization: A Top-Down Approach to Distributed Control of Discrete-Event Systems." *IEEE Transactions on Automatic Control* 55(3), 605–618.
