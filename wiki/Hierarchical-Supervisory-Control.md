# Hierarchical Supervisory Control

## Overview

Flat monolithic synthesis builds the synchronized product of every plant and specification before removing unsafe or blocking states. As a system grows, that product can explode even when subsystems only interact through a small set of high-level events or repeat the same cell design many times.

**Hierarchical supervisory control** decomposes synthesis vertically into abstraction levels (and horizontally across independent or repeated subsystems) while preserving **controllability** and **nonblocking** of the full closed-loop system.

UltraDES provides three complementary hierarchical control frameworks (all in the `UltraDES` namespace; **source build** APIs present in this checkout):

1. **Classic Hierarchical Supervisory Control** (`HierarchicalControlAlgorithms`): vocalization / reporter maps, Output Control Consistency (**OCC**), Local Control Consistency (**LCC**), natural-observer consistent abstractions, and two-level or multi-level synthesis.
2. **Hierarchical Interface-Based Supervisory Control — HISC** (`InterfaceHierarchicalControlAlgorithms`): command-pair request/answer interfaces for serial, parallel, and multi-level hierarchies without ever composing the high-level and low-level plants together.
3. **Replicable Hierarchical Supervisory Control** (`ReplicableHierarchicalControlAlgorithms`): verify local controllability, nonblocking, observer property, and LCC/OCC **once** on a prototype module, replicate the verified module and local supervisor across *n* isomorphic instances with disjoint private alphabets, and synthesize only a compact high-level coordinator.

Each code block below is a complete .NET 8 console program. Follow the source-build project-reference instructions in [Getting Started](Getting-Started) to run them.

## Choosing an Approach

| Approach | Main class | When to use it | Key conditions verified | Main scaling benefit |
| --- | --- | --- | --- | --- |
| **Classic (Reporter Map + OCC/LCC)** | `HierarchicalControlAlgorithms` | You have a detailed low-level plant and want to abstract internal steps into a smaller high-level plant for two-level or *k*-level synthesis. | Natural observer property + **LCC** (less restrictive) or **OCC** (stronger). | Synthesizes high-level supervisors on a compact abstraction $G_{\text{hi}} = \theta(G_{\text{lo}})$ and refines them consistently. |
| **Interface-Based (HISC)** | `InterfaceHierarchicalControlAlgorithms` | Subsystems communicate strictly through a request–answer protocol (command-pair interface $I$) and you want independent level-wise design. | Command-pair structure, level-wise controllability/nonblocking, and Leduc et al. interface consistency points. | Never builds the flat product $G_H \parallel G_{L,1} \parallel \cdots \parallel G_{L,n}$; each level is checked only against its own interface(s). |
| **Replicable Hierarchical** | `ReplicableHierarchicalControlAlgorithms` | A large system contains *n* identical (isomorphic) modules such as workstations, AGVs, or manufacturing cells coordinated at a high level. | Template controllability, nonblocking, observer property, LCC/OCC, replica isomorphism, and disjoint private alphabets. | Local synthesis and consistency verification run **once** on the template; coordination composes only the *n* small high-level abstractions. |

---

## 1. Classic Hierarchical Supervisory Control

### How the technique works

A **reporter map** $\theta : \Sigma \to \Sigma_{\text{hi}} \cup \{\varepsilon\}$ maps selected low-level events to high-level reports and hides internal events ($\varepsilon$). Natural projection is the special case where $\theta(\sigma) = \sigma$ for $\sigma \in \Sigma_{\text{hi}}$ and $\varepsilon$ otherwise. In state-output **vocalization** (Zhong & Wonham, 1990), entering designated states emits high-level output events.

To guarantee that a supervisor $S_{\text{hi}}$ synthesized on the high-level abstraction $G_{\text{hi}} = \theta(G_{\text{lo}})$ remains **hierarchically consistent**, controllable, and nonblocking when refined to $G_{\text{lo}}$, the abstraction must satisfy two properties:

1. **Natural Observer Property** (Wong & Wonham, 1996; Feng & Wonham, 2010): every high-level completion predicted by $G_{\text{hi}}$ can actually be realized in $G_{\text{lo}}$ from any matching low-level state. See [Observers, Diagnosability, and Detectability](Observer-Diagnosability-and-Detectability) for the underlying `ObserverAlgorithms`.
2. **Control Consistency** — either **OCC** or **LCC**:
   - **Output Control Consistency (OCC)** (Zhong & Wonham, 1990; Schmidt & Breindl, 2008): no silent path from a boundary state (initial state or target of a high-level event) to an uncontrollable high-level event may contain a controllable low-level event.
   - **Local Control Consistency (LCC)** (Schmidt & Breindl, 2008, 2011): whenever a boundary state can silently reach an uncontrollable high-level event $\sigma_u$, it can also reach $\sigma_u$ through an **uncontrollable-only** silent path. Every OCC abstraction satisfies LCC, while LCC is strictly weaker and allows smaller high-level alphabets (more permissive abstractions).

`ComputeConsistentAbstraction` alternates `ObserverAlgorithms.ObserverPropertySearch` with OCC or LCC enforcement until both properties hold simultaneously.

### Example 1A: OCC vs. LCC and consistent abstraction

In the plant below, a controllable silent setup loop (`prep`) can precede the uncontrollable high-level completion event `done`, while `done` is also directly reachable from the initial state without any controllable event. OCC rejects the silent controllable event on a path to `done`, whereas LCC accepts it because an uncontrollable-only alternative exists.

```csharp
using System;
using System.Collections.Generic;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var q0 = new State("q0", Marking.Marked);
var q1 = new State("q1", Marking.Marked);
var prep = new Event("prep", Controllability.Controllable);
var done = new Event("done", Controllability.Uncontrollable);

var plant = new DFA(
    new Transition[]
    {
        (q0, prep, q1),
        (q1, done, q0),
        (q0, done, q0),
    },
    q0,
    "Plant");

var highLevelEvents = new AbstractEvent[] { done };

var occ = plant.VerifyOutputControlConsistency(highLevelEvents);
var lcc = plant.VerifyLocalControlConsistency(highLevelEvents);

Console.WriteLine($"OCC holds: {occ.IsConsistent}"); // False
Console.WriteLine($"LCC holds: {lcc.IsConsistent}"); // True
if (!occ.IsConsistent)
{
    Console.WriteLine($"OCC witness controllable event: {occ.BlockingControllableEvent}");
}

// Compute a consistent abstraction under LCC (keeps {done}) vs OCC (promotes prep)
var absLcc = plant.ComputeConsistentAbstraction(
    highLevelEvents,
    HierarchicalConsistencyCriterion.LocalControlConsistency);
var absOcc = plant.ComputeConsistentAbstraction(
    highLevelEvents,
    HierarchicalConsistencyCriterion.OutputControlConsistency);

Console.WriteLine($"LCC high-level alphabet size: {absLcc.HighLevelAlphabet.Count}"); // 1
Console.WriteLine($"OCC high-level alphabet size: {absOcc.HighLevelAlphabet.Count}"); // 2
```

### Example 1B: Two-level hierarchical synthesis and state vocalization

`SynthesizeHierarchicalSupervisor` computes a consistent abstraction, synthesizes $S_{\text{hi}}$ on $(G_{\text{hi}}, E_{\text{hi}})$, lifts $S_{\text{hi}}$ to the low-level alphabet via inverse projection, and verifies hierarchical consistency, controllability, and nonblocking on the low-level closed loop.

```csharp
using System;
using System.Collections.Generic;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var idle = new State("Idle", Marking.Marked);
var loading = new State("Loading");
var working = new State("Working");

var start = new Event("start", Controllability.Controllable);
var clamp = new Event("clamp", Controllability.Uncontrollable);
var finish = new Event("finish", Controllability.Uncontrollable);

var lowPlant = new DFA(
    new Transition[]
    {
        (idle, start, loading),
        (loading, clamp, working),
        (working, finish, idle),
    },
    idle,
    "MachineLow");

// High-level specification: allow at most one completed cycle
var s0 = new State("Ready", Marking.Marked);
var s1 = new State("Running");
var s2 = new State("Done", Marking.Marked);
var highSpec = new DFA(
    new Transition[]
    {
        (s0, start, s1),
        (s1, finish, s2),
    },
    s0,
    "SingleCycle");

var result = HierarchicalControlAlgorithms.SynthesizeHierarchicalSupervisor(
    lowPlant,
    highSpec,
    new AbstractEvent[] { start, finish },
    HierarchicalConsistencyCriterion.LocalControlConsistency);

Console.WriteLine($"High-level plant states: {result.HighLevelPlant.Size}");
Console.WriteLine($"Hierarchically consistent: {result.IsHierarchicallyConsistent}");
Console.WriteLine($"Controllable: {result.IsControllable}, Nonblocking: {result.IsNonblocking}");

// State-output vocalization (Zhong & Wonham, 1990): emit a report when entering Working
var report = new Event("report_working", Controllability.Uncontrollable);
var voc = lowPlant.VocalizeByStates(new Dictionary<AbstractState, AbstractEvent>
{
    [working] = report,
});
Console.WriteLine($"Vocalized plant states: {voc.VocalizedPlant.Size}, high-level states: {voc.HighLevelPlant.Size}");
```

### Example 1C: Multi-level hierarchical synthesis

`SynthesizeMultiLevelHierarchicalSupervisor` stacks arbitrary abstraction levels ($L_0 \to L_1 \to \cdots \to L_k$), synthesizing and refining specifications at each level down to the base plant.

```csharp
using System;
using System.Collections.Generic;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var q0 = new State("q0", Marking.Marked);
var q1 = new State("q1");
var q2 = new State("q2");
var q3 = new State("q3");

var start = new Event("start", Controllability.Controllable);
var step1 = new Event("step1", Controllability.Uncontrollable);
var step2 = new Event("step2", Controllability.Uncontrollable);
var done = new Event("done", Controllability.Uncontrollable);

var basePlant = new DFA(
    new Transition[]
    {
        (q0, start, q1),
        (q1, step1, q2),
        (q2, step2, q3),
        (q3, done, q0),
    },
    q0,
    "BasePlant");

// Level 1 alphabet hides step1; Level 2 alphabet hides step2 as well
var level1Alpha = new AbstractEvent[] { start, step2, done };
var level2Alpha = new AbstractEvent[] { start, done };

// Level 1 spec: allow normal operation; Level 2 spec: single batch only
var a0 = new State("a0", Marking.Marked);
var a1 = new State("a1");
var a2 = new State("a2");
var spec1 = new DFA(
    new Transition[] { (a0, start, a1), (a1, step2, a2), (a2, done, a0) },
    a0,
    "Level1Spec");

var b0 = new State("b0", Marking.Marked);
var b1 = new State("b1");
var b2 = new State("b2", Marking.Marked);
var spec2 = new DFA(
    new Transition[] { (b0, start, b1), (b1, done, b2) },
    b0,
    "Level2Spec");

var multi = HierarchicalControlAlgorithms.SynthesizeMultiLevelHierarchicalSupervisor(
    basePlant,
    new IEnumerable<AbstractEvent>[] { level1Alpha, level2Alpha },
    new[] { spec1, spec2 },
    HierarchicalConsistencyCriterion.LocalControlConsistency);

Console.WriteLine($"Levels: {multi.Levels.Count}");
Console.WriteLine($"Globally controllable: {multi.IsGloballyControllable}");
Console.WriteLine($"Globally nonblocking: {multi.IsGloballyNonblocking}");
```

---

## 2. Hierarchical Interface-Based Supervisory Control (HISC)

### How the technique works

In **HISC** (Leduc, Brandin, Lawford & Wonham, 2005, Parts I & II), a high-level coordinator $G_H$ and one or more low-level subsystems $G_{L,1}, \dots, G_{L,n}$ interact exclusively through **command-pair interfaces** $I_1, \dots, I_n$. Each interface alphabet is partitioned into disjoint **request events** $\Sigma_R$ (issued by the high level) and **answer events** $\Sigma_A$ (returned by the low level):

- **High-level synthesis** works solely on $(G_H \parallel I_1 \parallel \cdots \parallel I_n, E_H)$ and never inspects any low-level plant $G_{L,i}$.
- **Low-level synthesis** works solely on $(G_{L,i} \parallel I_i, E_{L,i})$ for each subsystem $i$ independently and never inspects $G_H$ or any sibling $G_{L,j}$.
- **Interface consistency verification** checks command-pair structure, level-wise controllability and nonblocking, request acceptance, answer reachability, and marking/exit consistency locally on each interface. By Leduc et al.'s main theorems, passing these local checks guarantees **global controllability and global nonblocking** of $G_H \parallel G_{L,1} \parallel \cdots \parallel G_{L,n} \parallel S_H \parallel S_{L,1} \parallel \cdots \parallel S_{L,n}$.

`SynthesizeMultiLevelHisc` extends the same interface-consistency principle to arbitrary trees/chains of levels following Hill, Cury, de Queiroz, Tilbury & Lafortune (2010).

### Example 2A: Serial HISC and inspecting interface consistency reports

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

// Interface I: command-pair (request -> answer)
var req = new Event("req_work", Controllability.Controllable);
var ans = new Event("ans_done", Controllability.Uncontrollable);
var iIdle = new State("I_Idle", Marking.Marked);
var iWait = new State("I_Wait");
var ifaceDfa = new DFA(
    new Transition[] { (iIdle, req, iWait), (iWait, ans, iIdle) },
    iIdle,
    "Interface");
var iface = new InterfaceSpecification(ifaceDfa, new[] { req }, new[] { ans }, "CellInterface");

// High-level plant & specification
var h0 = new State("H0", Marking.Marked);
var h1 = new State("H1");
var hDone = new State("HDone", Marking.Marked);
var gH = new DFA(
    new Transition[] { (h0, req, h1), (h1, ans, h0) },
    h0,
    "HighPlant");
var eH = new DFA(
    new Transition[] { (h0, req, h1), (h1, ans, hDone) },
    h0,
    "HighSpec");

// Low-level plant & specification (private internal step "process")
var process = new Event("process", Controllability.Uncontrollable);
var l0 = new State("L0", Marking.Marked);
var l1 = new State("L1");
var l2 = new State("L2");
var gL = new DFA(
    new Transition[] { (l0, req, l1), (l1, process, l2), (l2, ans, l0) },
    l0,
    "LowPlant");
var eL = gL.Clone();

var serial = InterfaceHierarchicalControlAlgorithms.SynthesizeSerialHisc(gH, eH, gL, eL, iface);

Console.WriteLine($"Globally valid: {serial.IsGloballyValid}");
Console.WriteLine($"All interfaces consistent: {serial.AllInterfacesConsistent}");
Console.WriteLine($"High-level supervisor states: {serial.HighLevelSupervisor.Size}");
Console.WriteLine($"Low-level supervisor states: {serial.LowLevelSupervisors[0].Size}");
```

### Example 2B: Parallel HISC with two independent low-level subsystems

Here a high-level coordinator alternates requests between two independent workstations through interfaces $I_1$ and $I_2$. Neither workstation's private alphabet ever enters the coordinator synthesis.

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

static LowLevelSubsystemSpec BuildCell(string name, out Event req, out Event ans)
{
    req = new Event($"req_{name}", Controllability.Controllable);
    ans = new Event($"ans_{name}", Controllability.Uncontrollable);
    var work = new Event($"work_{name}", Controllability.Uncontrollable);

    var i0 = new State($"I0_{name}", Marking.Marked);
    var i1 = new State($"I1_{name}");
    var ifaceDfa = new DFA(new Transition[] { (i0, req, i1), (i1, ans, i0) }, i0, $"I_{name}");
    var iface = new InterfaceSpecification(ifaceDfa, new[] { req }, new[] { ans }, $"I_{name}");

    var l0 = new State($"L0_{name}", Marking.Marked);
    var l1 = new State($"L1_{name}");
    var l2 = new State($"L2_{name}");
    var gL = new DFA(
        new Transition[] { (l0, req, l1), (l1, work, l2), (l2, ans, l0) },
        l0,
        $"G_{name}");

    return new LowLevelSubsystemSpec(name, gL, gL.Clone(), iface);
}

var cell1 = BuildCell("C1", out var req1, out var ans1);
var cell2 = BuildCell("C2", out var req2, out var ans2);

// High-level plant allows either cell independently; high-level spec enforces alternation C1 -> C2
var p0 = new State("P0", Marking.Marked);
var gH = new DFA(
    new Transition[]
    {
        (p0, req1, p0), (p0, ans1, p0),
        (p0, req2, p0), (p0, ans2, p0),
    },
    p0,
    "CoordinatorPlant");

var s0 = new State("S0", Marking.Marked);
var s1 = new State("S1");
var s2 = new State("S2");
var s3 = new State("S3");
var eH = new DFA(
    new Transition[]
    {
        (s0, req1, s1), (s1, ans1, s2),
        (s2, req2, s3), (s3, ans2, s0),
    },
    s0,
    "AlternateCells");

var parallel = InterfaceHierarchicalControlAlgorithms.SynthesizeParallelHisc(
    gH,
    eH,
    new[] { cell1, cell2 });

Console.WriteLine($"Parallel HISC globally valid: {parallel.IsGloballyValid}");
Console.WriteLine($"High-level supervisor states: {parallel.HighLevelSupervisor.Size}");
Console.WriteLine($"Low-level supervisors: {parallel.LowLevelSupervisors.Count}");
```

---

## 3. Replicable Hierarchical Supervisory Control

### How the technique works

Many large discrete-event systems consist of *n* structurally identical (isomorphic) modules—such as parallel machining cells, AGVs, or tunnel ventilation units—that coordinate through a shared high-level policy (Rohloff & Lafortune, 2004, 2006; Moormann et al., 2021).

Instead of repeating local synthesis and consistency verification *n* times (or building the monolithic product of all *n* low-level plants), `ReplicableHierarchicalControlAlgorithms` follows a three-step workflow:

1. **Verify the template once (`VerifyAndPrepareTemplate`):** synthesize the prototype local supervisor $S_{\text{proto}}$, verify local controllability and nonblocking, verify (and optionally enforce) the natural observer property and LCC (or OCC, Schmidt & Breindl, 2011), and compute the compact high-level abstraction $G_{\text{hi,proto}}$.
2. **Replicate across *n* instances (`ReplicateTemplate`):** instantiate $G_i, S_i, G_{\text{hi},i}$ for $i = 1, \dots, n$ via bijective event/state renaming (`EventRenamingMap`) with pairwise disjoint private alphabets. Because isomorphism preserves controllability, nonblocking, the observer property, and LCC/OCC, no per-instance local synthesis or verification is needed.
3. **Coordinate at the high level (`SynthesizeReplicableHierarchicalControl`):** compose only the compact high-level abstractions $G_{\text{hi},1} \parallel \cdots \parallel G_{\text{hi},n}$, build the high-level coordination specification $E_{\text{hi}}$ over the renamed interface events, and synthesize the high-level coordinator $S_{\text{hi}}$.

### Example 3: Replicating a workstation template across *n* cells with mutual exclusion

Each workstation has internal clamping and inspection steps hidden from the coordinator. Only `start` and `done` appear in the high-level abstraction, and the high-level coordinator enforces mutual exclusion across all 5 workstations so at most one workstation runs at a time.

```csharp
using System;
using System.Collections.Generic;
using System.Linq;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

// Prototype workstation: Idle --start--> Clamped --clamp--> Running --inspect--> Finishing --done--> Idle
var idle = new State("Idle", Marking.Marked);
var clamped = new State("Clamped");
var running = new State("Running");
var finishing = new State("Finishing");

var start = new Event("start", Controllability.Controllable);
var clamp = new Event("clamp", Controllability.Uncontrollable);
var inspect = new Event("inspect", Controllability.Uncontrollable);
var done = new Event("done", Controllability.Uncontrollable);

var protoPlant = new DFA(
    new Transition[]
    {
        (idle, start, clamped),
        (clamped, clamp, running),
        (running, inspect, finishing),
        (finishing, done, idle),
    },
    idle,
    "WorkstationProto");

var template = new ReplicableModuleTemplate(
    "Workstation",
    protoPlant,
    new AbstractEvent[] { start, done });

// High-level coordinator specification: mutual exclusion across all n replicas
DFA BuildMutualExclusion(IReadOnlyList<ReplicatedModuleInstance> replicas)
{
    var free = new State("Free", Marking.Marked);
    var transitions = new List<Transition>();
    foreach (var replica in replicas)
    {
        var busy = new State($"Busy_{replica.InstanceIndex}");
        var startI = replica.EventMap.Map(start);
        var doneI = replica.EventMap.Map(done);
        transitions.Add((free, startI, busy));
        transitions.Add((busy, doneI, free));
    }
    return new DFA(transitions, free, "MutualExclusion");
}

var result = ReplicableHierarchicalControlAlgorithms.SynthesizeReplicableHierarchicalControl(
    template,
    replicaCount: 5,
    BuildMutualExclusion);

Console.WriteLine($"Template replicable: {result.TemplateVerification.IsReplicable}");
Console.WriteLine($"Private alphabets disjoint: {result.ArePrivateAlphabetsDisjoint}");
Console.WriteLine($"Globally consistent by replication: {result.IsGloballyConsistentByReplication}");
Console.WriteLine($"Composed high-level plant states: {result.ComposedHighLevelPlant.Size}");
Console.WriteLine($"High-level coordinator states: {result.HighLevelCoordinator.Size}");

// Verify replica 1 is structurally isomorphic to the prototype under its renaming map
var iso = ReplicableHierarchicalControlAlgorithms.AreAutomataIsomorphic(
    protoPlant,
    result.Replicas[0].Plant,
    result.Replicas[0].EventMap);
Console.WriteLine($"Replica 1 isomorphic to prototype: {iso}");
```

---

## API Reference Summary

### Classic Hierarchical Control (`HierarchicalControlAlgorithms`)

| Member | Purpose |
| --- | --- |
| `ReporterMap.NaturalProjection(...)` / `FromEventMap(...)` | Define a projection or general event-output reporter map $\theta : \Sigma \to \Sigma_{\text{hi}} \cup \{\varepsilon\}$. |
| `BuildHighLevelPlant(reporterMap)` | Construct deterministic high-level abstraction $G_{\text{hi}} = \theta(G_{\text{lo}})$. |
| `VocalizeByStates(stateOutputs)` | Construct a Zhong–Wonham state-output vocalized plant and its high-level abstraction. |
| `VerifyOutputControlConsistency(...)` / `EnforceOutputControlConsistency(...)` | Check OCC with counterexample witness or enlarge $\Sigma_{\text{hi}}$ until OCC holds. |
| `VerifyLocalControlConsistency(...)` / `EnforceLocalControlConsistency(...)` | Check LCC with counterexample witness or enlarge $\Sigma_{\text{hi}}$ until LCC holds. |
| `ComputeConsistentAbstraction(...)` | Iteratively enforce both the natural observer property and OCC or LCC. |
| `SynthesizeHierarchicalSupervisor(...)` | End-to-end two-level hierarchical synthesis, refinement, and consistency verification. |
| `SynthesizeMultiLevelHierarchicalSupervisor(...)` | Arbitrary *k*-level hierarchical synthesis from base plant up to top level. |

### Interface-Based Hierarchical Control (`InterfaceHierarchicalControlAlgorithms`)

| Member | Purpose |
| --- | --- |
| `InterfaceSpecification` | Encapsulates interface automaton $I$ with disjoint `RequestEvents` ($\Sigma_R$) and `AnswerEvents` ($\Sigma_A$). |
| `ValidateInterfaceStructure(interfaceSpec)` | Check Leduc et al. command-pair structure on $I$. |
| `VerifyHighLevelSubsystem(...)` | Verify high-level controllability, nonblocking, and answer freedom against $G_H \parallel I_1 \parallel \cdots \parallel I_n$. |
| `VerifyLowLevelInterfaceConsistency(...)` | Verify low-level controllability, nonblocking, and all Leduc et al. interface consistency points on $G_L \parallel S_L \parallel I$. |
| `SynthesizeSerialHisc(...)` | Serial two-level HISC synthesis and verification (Leduc et al., 2005 Part I). |
| `SynthesizeParallelHisc(...)` | Parallel multi-subsystem HISC synthesis without flat plant composition (Leduc et al., 2005 Part II). |
| `SynthesizeMultiLevelHisc(...)` | Multi-level HISC synthesis and verification across arbitrary hierarchy depth (Hill et al., 2010). |

### Replicable Hierarchical Control (`ReplicableHierarchicalControlAlgorithms`)

| Member | Purpose |
| --- | --- |
| `ReplicableModuleTemplate` | Defines prototype plant, optional local specification, high-level events, and optional shared events. |
| `RenameAutomaton(...)` / `EventRenamingMap` | Bijectively rename events and states for replica *k*, preserving controllability and marking. |
| `AreAutomataIsomorphic(...)` | Verify exact structural DFA isomorphism (with or without an explicit `EventRenamingMap`). |
| `VerifyAndPrepareTemplate(...)` | Perform local synthesis, observer, and LCC/OCC verification once on the prototype. |
| `ReplicateTemplate(...)` | Instantiate *n* isomorphic replicas with disjoint private alphabets without re-running local synthesis. |
| `SynthesizeReplicableHierarchicalControl(...)` | Full replicable workflow: verify once, replicate *n* times, and synthesize the high-level coordinator. |

## Practical Tips & Common Pitfalls

- **Prefer LCC over OCC by default.** Unless you specifically need strict OCC semantics, `HierarchicalConsistencyCriterion.LocalControlConsistency` produces smaller high-level alphabets and preserves maximal permissiveness when combined with the natural observer property.
- **Keep private alphabets disjoint in HISC and replicable hierarchies.** In `SynthesizeParallelHisc` and `SynthesizeReplicableHierarchicalControl`, sharing an unmodeled private event across two low-level subsystems breaks the local-to-global guarantee; always inspect `ArePrivateAlphabetsDisjoint` and `ConsistencyResults`.
- **Inspect counterexample witnesses when a check fails.** Both `ControlConsistencyResult` (OCC/LCC) and `InterfaceConsistencyResult` (HISC) expose concrete traces explaining which boundary state or request–answer sequence violated consistency.

## References

- H. Zhong and W. M. Wonham (1990). “On the Consistency of Hierarchical Supervision in Discrete-Event Systems.” *IEEE Transactions on Automatic Control*, 35(10), 1125–1134.
- K. C. Wong and W. M. Wonham (1996). “Hierarchical Control of Discrete-Event Systems.” *Discrete Event Dynamic Systems*, 6(3), 241–273.
- K. C. Wong and W. M. Wonham (1998). “Modular Control and Coordination of Discrete-Event Systems.” *Discrete Event Dynamic Systems*, 8(3), 247–297.
- R. J. Leduc, B. A. Brandin, M. Lawford and W. M. Wonham (2005). “Hierarchical Interface-Based Supervisory Control — Part I: Serial Case.” *IEEE Transactions on Automatic Control*, 50(9), 1322–1335.
- R. J. Leduc, M. Lawford and W. M. Wonham (2005). “Hierarchical Interface-Based Supervisory Control — Part II: Parallel Case.” *IEEE Transactions on Automatic Control*, 50(9), 1336–1348.
- K. Rohloff and S. Lafortune (2004). “Symmetry Reductions for a Class of Discrete-Event Systems.” *Proceedings of the 43rd IEEE Conference on Decision and Control (CDC)*, pp. 3488–3493.
- K. Rohloff and S. Lafortune (2006). “The Verification and Control of Interacting Similar Discrete-Event Systems.” *SIAM Journal on Control and Optimization*, 45(2), 634–667.
- K. Schmidt, T. Moor and S. Perk (2008). “Nonblocking Hierarchical Control of Decentralized Discrete Event Systems.” *IEEE Transactions on Automatic Control*, 53(10), 2252–2265.
- K. Schmidt and C. Breindl (2008). “On Maximal Permissiveness of Hierarchical and Modular Supervisory Control Approaches for Discrete Event Systems.” *Proceedings of WODES 2008*, pp. 462–467.
- K. Schmidt and C. Breindl (2011). “Maximally Permissive Hierarchical Control of Decentralized Discrete Event Systems.” *IEEE Transactions on Automatic Control*, 56(4), 723–737.
- L. Feng and W. M. Wonham (2010). “On the Computation of Natural Observers in Discrete-Event Systems.” *Discrete Event Dynamic Systems*, 20(1), 63–102.
- R. C. Hill, J. E. R. Cury, M. H. de Queiroz, D. M. Tilbury and S. Lafortune (2010). “Multi-level hierarchical interface-based supervisory control.” *Automatica*, 46(7), 1152–1164.
- L. Moormann, J. M. van de Mortel-Fronczak, W. J. Fokkink, P. Maessen and J. E. Rooda (2021). “Supervisory control synthesis for large-scale systems with isomorphisms.” *Control Engineering Practice*, 115, 104902.

See [References](References) for the complete topic-by-topic bibliography.

## See Also

- [Supervisory Control](Supervisory-Control)
- [Observer, Diagnosability and Detectability](Observer-Diagnosability-and-Detectability)
- [Automata Operations and Equivalences](Automata-Operations-and-Equivalences)
- [Symbolic BDD Synthesis](Symbolic-BDD-Synthesis)
