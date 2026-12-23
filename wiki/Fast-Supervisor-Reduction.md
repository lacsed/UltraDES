# Fast Supervisor Reduction and Localization

A control cover groups supervisor states so that a smaller controller can make the same decisions on the plant. For each target event the Su–Wonham test rejects a pair if one state enables it and the other disables it where the plant can execute it. With marking preservation, two states with equal plant-marking flag T must agree on supervisor marking M. Every event defined at both states must lead to a single successor cell. Both engines build disjoint cells greedily; neither guarantees a smallest supervisor.

## Choosing the control-cover engine

Set `FastSupervisorReductionOptions.Algorithm` for reduction or localization. Each localization run builds its own cover. The bounds below are per cover, excluding the reachable plant–supervisor product, input tables and output automata. Here n is the number of supervisor states, |Σ| is the alphabet size (at least one for complexity accounting), and w is the fixed machine word size.

### BackwardPropagation (default, 0)

This pair-memoized backward-propagation and rollback union-find engine is inspired by Liu, Wu, Zhang, Cai and Cai (2025), **not** an implementation of their FLA pseudocode. It seeds a symmetric table with direct conflicts and propagates them backwards: if two destinations are incompatible, their predecessors under a common event are incompatible too. A candidate absent from the table still needs a tentative successor closure. A failure rolls back the unions before recording the rejected pair. A success extends the table to the merged cells and propagates new entries once. No speculative conflict is counted.

Without repeated rollbacks, the fixed-word cost is O(|Σ| n² / w + n²). Each original pair is queued at most once, and for each event the predecessor products over distinct destination pairs total at most n². The bit table uses 64-bit words; scalar event scans still cost O(|Σ| n²), so the fixed-w expression does not promise a 64-fold speedup. Repeated failed closures can force up to n − 1 tentative unions on each of O(n²) attempts, giving **O(|Σ| n³)** worst-case time. A quadratic number of candidate queries does not bound the work inside them.

### FastLocalizationAlgorithm (opt-in, 1)

This is a corrected version of Liu et al. (2025), Algorithm 1 (MAIN and CHECK_MERGE). Two changes address the interaction of lines 11–13, 15–16 and 37:

1. Use the full transitive closure of the waiting list W, not just one-hop neighbors. Rollback union-find with singly linked member lists (head, tail, next) enumerates every cross-pair for the control-consistency test R_k. An explicit stack follows common-event successors without recursive calls.
2. Commit W **only** if the entire CHECK_MERGE(i, j) succeeds. Otherwise undo every splice and record W, the candidate and the failing pair in the non-mergeable bit table x_list. This is conservative: a pair from a failed attempt may be valid in isolation. Rejecting it can affect size, not the validity of an accepted cell.

**Four-state counterexample.** With just event a, the only inconsistent pair is (1,2):

| State | M | T | Successor on a |
| --- | --- | --- | --- |
| 0 | 1 | 0 | 3 |
| 1 | 1 | 1 | — |
| 2 | 0 | 1 | 0 |
| 3 | 1 | 0 | — |

In the published pseudocode, iteration (0,1) merges {0,1}. Iteration (0,2) adds (0,2) to W and calls CHECK_MERGE(3,0,W,0). Expanding x_q via W gives {0,1,2}, so line 37 prematurely puts (3,0), (3,1) and (3,2) in ok_list. CHECK_MERGE(0,2) then fails on (1,2). Despite the failure, MAIN line 13 merges the intersection of W and ok_list, uniting {0,1,2,3} and placing 1 and 2 in the same cell.

**Bound.** Each unordered pair enters W at most once across the run: success permanently unites it, and failure permanently excludes it. A direct failure also excludes the failing pair; a cache hit ends the attempt. The number of R_k tests is therefore at most n(n − 1)/2. Each tested pair costs at most two alphabet scans. List splice and undo take O(1) per union. Flat tentative representative labels are updated while visiting cross-pairs, and generation tags invalidate them together, so lookup is constant-time and structural rollback costs O(number of unions). Recording the failed W costs O(|W|), charged to those pairs. MAIN considers O(n²) candidates. The result is **O(|Σ| n²) worst-case time and O(n²) auxiliary space**: the stack stores at most one continuation per waiting pair, and the bit table replaces the paper's O(n⁴) dynamic-list storage.

## API

| Task | API |
| --- | --- |
| Reduce a supervisor | `DFA.ReduceSupervisorFast(plant, supervisor, options)` or `FastSupervisorReductionAlgorithms.ReduceSupervisorFast(...)` |
| Localize a supervisor per controllable event (default) or per agent | `DFA.LocalizeSupervisorFast(plant, supervisor, options)` or `FastSupervisorReductionAlgorithms.LocalizeSupervisorFast(...)` |
| Configure marking preservation, per-event vs per-agent localization, agents and target events | `FastSupervisorReductionOptions` (`Algorithm`, `PreserveMarking`, `LocalizeByEvent`, `Agents`, `TargetEvents`, `KeepUnusedSupervisorEvents`) |
| Inspect the reduced supervisor and the merged classes | `FastSupervisorReductionResult.ReducedSupervisor`, `FastSupervisorReductionResult.Classes` |
| Inspect the localized controllers | `FastSupervisorLocalizationResult.Controllers`, `.MarkingController`, `.AgentSupervisors`, `.AllControllers` |
| Inspect memoization statistics | `FastSupervisorReductionStatistics` (`PairChecksPerformed`, `NonMergeableCacheHits`, `DirectConflicts`, `PropagatedIncompatibilities`, `Elapsed`) |
| Use the fast merging inside symbolic-to-DFA reduction and symbolic localization | `new SymbolicReductionOptions { UseFastPairMemoization = true }` |

For complete target coverage, composing the plant with the reduced supervisor or all local controllers preserves L(G ∥ S) and, with marking preservation, L_m(G ∥ S). The engines consider states that disable fewer events first, then those enabling more, with deterministic breadth-first tie-breaking. `PairChecksPerformed` counts candidate class queries for backward propagation and actual R_k tests for FLA. `PropagatedIncompatibilities` includes permanent backward deductions and rejected closures in the default engine; FLA reports zero. Localization statistics sum all controller runs.

## Quick example: reduction

This example uses the two-machine mutual-exclusion system from the Supervisory Control page, compares legacy reduction with both fast engines and checks closed-loop equivalence.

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
var fla = DFA.ReduceSupervisorFast(plant, sup, new FastSupervisorReductionOptions
{
    Algorithm = FastControlCoverAlgorithm.FastLocalizationAlgorithm
});

var reference = DFA.ParallelComposition(plant, sup).Minimal;
Console.WriteLine($"Supervisor: {sup.Size} states");
Console.WriteLine($"ReduceSupervisor: {legacy.Size} states");
Console.WriteLine($"ReduceSupervisorFast: {fast.ReducedSupervisor.Size} states");
Console.WriteLine($"Closed loop preserved: {DFA.Isomorphism(reference, DFA.ParallelComposition(plant, fast.ReducedSupervisor).Minimal)}");
Console.WriteLine(fast.Statistics);
Console.WriteLine($"FLA closed loop preserved: {DFA.Isomorphism(reference, DFA.ParallelComposition(plant, fla.ReducedSupervisor).Minimal)}");
Console.WriteLine(fla.Statistics);
foreach (var cls in fast.Classes)
    Console.WriteLine($"  class: {string.Join(", ", cls.Select(s => s.ToString()))}");
```

## Localization

Standard SCT assumes Σ_S ⊆ Σ_G. By default, per-event localization builds one controller for each shared controllable event disabled somewhere, plus a marking controller if a reachable supervisor state restricts plant marking. Selecting only some targets need not reproduce the whole closed loop. Per-agent localization requires agents covering the relevant plant events.

If Σ_S contains events outside Σ_G, the plant stutters on them. Each such event is enabled in G ∥ S exactly where S enables it. A missing transition is a disablement even for an uncontrollable event. In per-event mode one additional controller in `AllControllers` retains **all** these events, even pure self-loops. They are handled together even if explicitly selected in `TargetEvents`; `Controllers` remains keyed by shared controllable events. In per-agent mode both fast and legacy localization assign these events to the first input agent, when present, preserving the number of controllers. An empty agent list still returns no controllers.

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

When a supervisor is synthesized symbolically with binary decision diagrams, `SymbolicSupervisor.ReduceToDeterministicFiniteAutomaton` and `LocalizeByEvent` first compute a control-congruence quotient of BDD blocks and then greedily merge compatible blocks. Setting `UseFastPairMemoization = true` performs that block merging with the default backward-propagation engine, not FLA. The option defaults to `false`, which keeps the historical behaviour, and it is ignored when `MaxMergeIterations` is set to a finite value, because the fast algorithm does not count merge iterations.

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

Historical measurements of the default backward-propagation engine on the transfer-line family (Release build, .NET 8). Times are medians of three runs and vary with the machine; the legacy `ReduceSupervisor` is itself sensitive to the internal state order, so its state count and time vary between processes.

| Model | Supervisor states | `ReduceSupervisor` states | `ReduceSupervisorFast` states | Legacy time | Fast time | Pair checks | Non-mergeable hits |
| --- | --- | --- | --- | --- | --- | --- | --- |
| TransferLine(5, 2) | 1250 | about 260–650 | 81 | about 2–10 s | about 0.6 s | 768137 | see statistics |
| TransferLine(6, 1) | 486 | 32 | 32 | about 16 s | about 65 ms | 111854 | 111848 |

The column "Non-mergeable hits" counts mergeability queries answered directly from the memoized table, that is, control-consistency re-explorations avoided by memoization. On TransferLine(6, 1) almost every query is answered this way.

## References

- Y. Liu, L. Wu, R. Zhang, Z. Cai and K. Cai (2025). "A new algorithm for supervisor reduction/localisation of discrete-event systems." *International Journal of Control* 98(2), 481–491. doi:10.1080/00207179.2024.2332518
- R. Su and W. M. Wonham (2004). "Supervisor Reduction for Discrete-Event Systems." *Discrete Event Dynamic Systems* 14(1), 31–53.
- K. Cai and W. M. Wonham (2010). "Supervisor Localization: A Top-Down Approach to Distributed Control of Discrete-Event Systems." *IEEE Transactions on Automatic Control* 55(3), 605–618. doi:10.1109/TAC.2009.2039237
