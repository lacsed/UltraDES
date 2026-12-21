# Symbolic Supervisor Reduction

After synthesizing a `SymbolicSupervisor` with binary decision diagrams (see [Symbolic BDD Synthesis](Symbolic-BDD-Synthesis)), you can compress the controller in two complementary ways without enumerating the full synchronous product:

1. **Symbolic guard reduction (BDD-level).** Minimizes each controllable event guard BDD with respect to its plant-enabled care domain using Coudert and Madre (1990) don't-care operators (`Restrict` and `Constrain`), keeping the supervisor symbolic while shrinking BDD node counts and dropping irrelevant component variables.
2. **Symbolic-to-DFA reduction and event localization.** Operates on symbolic BDD state blocks—via control-congruence partition refinement, BDD-block control-cover merging (Su and Wonham, 2004), and per-event localization (Cai and Wonham, 2010)—to extract compact explicit `DeterministicFiniteAutomaton` controllers without ever materializing the monolithic supervisor graph.

## Quick Example

This example builds Wonham's Small Factory (`M1`, `M2`, and a one-slot `Buffer`), synthesizes a symbolic supervisor, reduces its controllable guards in BDD form, and extracts both a reduced monolithic DFA and per-event localized DFAs.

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

// Option 1: Symbolic guard reduction (keeps the supervisor in BDD form).
var guardResult = sym.ReduceGuards();
Console.WriteLine($"Guard BDD nodes: {guardResult.OriginalTotalGuardBddNodes} -> {guardResult.ReducedTotalGuardBddNodes}");
foreach (var g in guardResult.EventGuards)
    Console.WriteLine($"  {g.Event}: {g.OriginalBddNodes} -> {g.ReducedBddNodes} nodes | {g.FormatExpression()}");

// Option 2a: Symbolic-to-DFA reduction (partition refinement + BDD control-cover merging).
var dfaResult = sym.ReduceToDeterministicFiniteAutomaton();
Console.WriteLine($"Reduced DFA states: {dfaResult.OriginalReachableStates} -> {dfaResult.ReducedStateCount}");

// Option 2b: Symbolic localization by controllable event.
var locResult = sym.LocalizeByEvent();
Console.WriteLine($"Localized controllers: {locResult.AllControllers.Count}, total states: {locResult.TotalReducedStates}");
```

## Option 1: Symbolic Guard Reduction (BDD-Level)

For each controllable event `e`, the supervisor only needs to agree with its original guard `G_e` on reachable states where the plant physically enables `e`:

- **Must enable:** `Enable_e = R AND G_e`
- **Must disable:** `Disable_e = R AND PlantEnable_e AND NOT G_e`
- **Care domain:** `Care_e = Enable_e OR Disable_e` (everything outside `Care_e` is a don't-care)

Any BDD `G'_e` agreeing with `Enable_e` on `Care_e` preserves the exact closed-loop generated and marked languages with the plants. When `Disable_e == False`, `G'_e` simplifies directly to the constant `True`.

### Guard reduction API

| Task | API |
| --- | --- |
| Reduce guards of a `SymbolicSupervisor` | `supervisor.ReduceGuards(options)` or `SymbolicSupervisorReduction.ReduceGuards(supervisor, options)` |
| Choose operator (`Restrict`, `Constrain`, `BestOfBoth`) | `SymbolicGuardReductionOptions.Method` (defaults to `BestOfBoth`) |
| Restrict care domain to reachable states `R` vs allowed `N` | `SymbolicGuardReductionOptions.RestrictToReachableStates` (defaults to `true`) |
| Inspect per-event node counts, support automata, and DNF | `SymbolicGuardReductionResult.EventGuards` and `SymbolicEventGuardReductionInfo.FormatExpression()` |
| Evaluate raw guard BDD directly | `SymbolicSupervisor.EvaluateGuard(state, e)` |
| Use low-level BDD don't-care operators directly | `BddManager.Restrict(int f, int careSet)` and `BddManager.Constrain(int f, int careSet)` |

### Low-level `BddManager.Restrict` and `BddManager.Constrain`

```csharp
using System;
using UltraDES.Symbolic;

var bdd = new BddManager(3);
int x0 = bdd.AddRef(bdd.Var(0));
int x1 = bdd.AddRef(bdd.Var(1));
int x2 = bdd.AddRef(bdd.Var(2));
int f = bdd.AddRef(bdd.And(x1, x2));
int care = bdd.AddRef(bdd.And(x0, x1)); // on care, x1 is always true
int restricted = bdd.AddRef(bdd.Restrict(f, care));
int constrained = bdd.AddRef(bdd.Constrain(f, care));
try
{
    // Both simplify (x1 AND x2) on (x0 AND x1) down to just x2 (1 BDD node).
    Console.WriteLine($"f nodes: {bdd.NodeCount(f)}, Restrict: {bdd.NodeCount(restricted)}, Constrain: {bdd.NodeCount(constrained)}");
}
finally
{
    bdd.DelRef(constrained);
    bdd.DelRef(restricted);
    bdd.DelRef(care);
    bdd.DelRef(f);
    bdd.DelRef(x2);
    bdd.DelRef(x1);
    bdd.DelRef(x0);
}
```

## Option 2: Symbolic-to-DFA Reduction and Event Localization

Instead of calling `ToDeterministicFiniteAutomaton()` and then `DeterministicFiniteAutomaton.ReduceSupervisor`, symbolic-to-DFA reduction operates on BDD state blocks:

1. **Symbolic partition refinement (`SymbolicDfaReductionStrategy.PartitionRefinement`).** Splits the reachable state BDD `R` into control-consistent (and optionally marking-consistent) blocks and refines them using factored per-automaton pre-images until all closed-loop transitions between blocks are deterministic.
2. **Symbolic control-cover merging (`SymbolicDfaReductionStrategy.SymbolicControlCover`, default).** Runs greedy Su–Wonham block merging directly over the symbolic quotient blocks, uniting compatible BDD blocks and their transitive successor closures.
3. **Symbolic event localization (`LocalizeByEvent`).** Computes one tiny local DFA controller `LOC_e` per controllable event `e` that actually requires control (`Disable_e != False`), keeping only `e` and the communication events that label non-self-loop transitions. When `PreserveMarking` is `true` and the supervisor unmarks at least one reachable plant-marked state, a compact `MarkingController` is synthesized alongside the event controllers so `AllControllers` composed with the plants reproduces both `L` and `L_m`.

### Symbolic-to-DFA and localization API

| Task | API |
| --- | --- |
| Reduce an existing `SymbolicSupervisor` to a compact DFA | `supervisor.ReduceToDeterministicFiniteAutomaton(options)` |
| Synthesize and reduce in one call | `DFA.SymbolicMonolithicReducedSupervisor(plants, specs, synthOpts, redOpts)` |
| Localize an existing `SymbolicSupervisor` by controllable event | `supervisor.LocalizeByEvent(options)` or `supervisor.LocalizeByEvent(targetEvents, options)` |
| Synthesize and localize in one call | `DFA.SymbolicMonolithicLocalizedSupervisor(plants, specs, synthOpts, redOpts)` |
| Configure strategy, marking, block limit, and guard pre-pass | `SymbolicReductionOptions` (`Strategy`, `PreserveMarking`, `MaxBlocks`, `ReduceGuardsFirst`) |

### Synthesize, reduce, and verify closed-loop equivalence

```csharp
using System;
using System.Linq;
using UltraDES;
using UltraDES.Symbolic;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var s0 = new State("s0", Marking.Marked);
var s1 = new State("s1", Marking.Marked);
var a = new Event("a", Controllability.Controllable);
var b = new Event("b", Controllability.Controllable);
var c = new Event("c", Controllability.Uncontrollable);
var plant = new DFA(new Transition[] { (s0, a, s1), (s1, b, s0), (s1, c, s0) }, s0, "P");

var e0 = new State("e0", Marking.Marked);
var e1 = new State("e1");
var spec = new DFA(new Transition[] { (e0, a, e1), (e1, b, e0), (e1, c, e0) }, e0, "Spec");

var red = DFA.SymbolicMonolithicReducedSupervisor(
    new[] { plant },
    new[] { spec },
    reductionOptions: new SymbolicReductionOptions
    {
        Strategy = SymbolicDfaReductionStrategy.SymbolicControlCover,
        PreserveMarking = true,
        ReduceGuardsFirst = true
    });

var loc = DFA.SymbolicMonolithicLocalizedSupervisor(new[] { plant }, new[] { spec });
var mono = DFA.MonolithicSupervisor(new[] { plant }, new[] { spec }, true);
var closedRed = DFA.ParallelComposition(new[] { plant, red.ReducedSupervisor });
var closedLoc = DFA.ParallelComposition(new[] { plant }.Concat(loc.AllControllers));

Console.WriteLine($"Reduced matches monolithic: {DFA.Isomorphism(mono.Minimal, closedRed.Minimal)}");
Console.WriteLine($"Localized matches monolithic: {DFA.Isomorphism(mono.Minimal, closedLoc.Minimal)}");
Console.WriteLine($"MarkingController synthesized: {loc.MarkingController != null}");
```

## References

- O. Coudert and J. C. Madre (1990). “A Unified Framework for the Formal Verification of Sequential Circuits.” *ICCAD 1990*, 126–129.
- R. Su and W. M. Wonham (2004). “Supervisor Reduction for Discrete-Event Systems.” *Discrete Event Dynamic Systems* 14(1), 31–53.
- K. Cai and W. M. Wonham (2010). “Supervisor Localization: A Top-Down Approach to Distributed Control of Discrete-Event Systems.” *IEEE Transactions on Automatic Control* 55(3), 605–618.
- S. Miremadi, K. Åkesson and B. Lennartson (2011). “Symbolic Computation of Reduced Guards in Supervisory Control.” *IEEE Transactions on Automation Science and Engineering* 8(4), 754–765.

See [Symbolic BDD Synthesis](Symbolic-BDD-Synthesis), [Supervisory Control](Supervisory-Control), and [References](References) for related guides and bibliography.
