# Opacity Obfuscation, Edit Functions, and Distributed Secret Securing

When restricting plant behavior via supervisory control is too invasive or infeasible, current-state opacity (CSO) can instead be enforced by **obfuscating** the observable output channel (shuffling, deleting, replacing, or editing events) or by **coordinating multiple distributed agents** with distinct observation projections.

## 1. Shuffle and Deletion Opacity Enforcers (with Utility)

A shuffle-and-deletion opacity enforcer (Barcelos & Basilio, 2021) buffers and reorders observable events (up to a configurable buffer bound) and/or deletes events so the intruder's state estimate never becomes purely secret while remaining valid in the intruder's observer (public safety). Optional **utility constraints** (Barcelos & Basilio, 2023) ensure that designated utility state sets remain unambiguously identifiable by the legitimate receiver and critical events are never deleted.

```csharp
using System;
using System.Collections.Generic;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var q0 = new State("q0", Marking.Marked);
var q1 = new State("q1");
var q2 = new State("q2", Marking.Marked);
var q3 = new State("q3");
var q4 = new State("q4", Marking.Marked);
var a = new Event("a", Controllability.Controllable);
var b = new Event("b", Controllability.Controllable);

var plant = new DFA(new Transition[]
{
    (q0, a, q1), (q1, b, q2),
    (q0, b, q3), (q3, a, q4)
}, q0, "ShuffleUtilityPlant");

var utility = new ShuffleDeletionUtilitySpec(
    utilityStateSets: new[] { new AbstractState[] { q2, q4 } },
    criticalEvents: new AbstractEvent[] { b });

var options = new ShuffleDeletionEnforcerOptions
{
    MaxBufferSize = 1,
    AllowShuffle = true,
    AllowDeletion = false,
    Utility = utility
};

if (plant.SynthesizeShuffleDeletionOpacityEnforcer(
        new AbstractState[] { q1 }, Array.Empty<AbstractEvent>(), out var enforcer, options))
{
    var obfuscated = enforcer.Apply(new AbstractEvent[] { a, b });
    Console.WriteLine(string.Join(" ", obfuscated)); // b a
    Console.WriteLine(enforcer.VerifyOutputTraceOpacity(new AbstractEvent[] { a, b })); // True
}
```

## 2. Event Replacement Opacity Enforcers

In multi-channel cyber-physical systems, observable events can be replaced one-for-one by other events within an allowed replacement relation or shared communication channel (Reis, Carvalho & Moreira, 2024). UltraDES constructs the all-enforcement policy-map automaton (`AllEnforcementAutomaton`) and extracts a minimum-distortion deterministic replacement policy (`EnforcerAutomaton`).

```csharp
using System;
using System.Collections.Generic;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var q0 = new State("q0", Marking.Marked);
var q1 = new State("q1");
var q2 = new State("q2");
var q3 = new State("q3", Marking.Marked);
var q4 = new State("q4", Marking.Marked);
var a = new Event("a", Controllability.Controllable);
var b = new Event("b", Controllability.Controllable);
var c = new Event("c", Controllability.Controllable);

var plant = new DFA(new Transition[]
{
    (q0, a, q1), (q1, c, q3),
    (q0, b, q2), (q2, c, q4)
}, q0, "ChannelPlant");

var channels = new[] { new AbstractEvent[] { a, b } };
if (plant.SynthesizeEventReplacementOpacityEnforcer(
        new AbstractState[] { q1 }, Array.Empty<AbstractEvent>(), channels, out var enforcer))
{
    var replaced = enforcer.Apply(new AbstractEvent[] { a, c });
    Console.WriteLine(string.Join(" ", replaced)); // b c
    Console.WriteLine(enforcer.VerifyOutputTraceOpacity(new AbstractEvent[] { a, c })); // True
}
```

## 3. Edit Functions with Incomparable Observations

General edit functions support **insertions, deletions, and substitutions** even when the defender's observable alphabet `Sigma_d` and the intruder's observable alphabet `Sigma_i` are **incomparable** (Duan, Liu, Fanti, Hadjicostis & Li, 2024/2025). Events in `Sigma_i \ Sigma_d` bypass the defender untouched; the defender tracks joint plant-and-intruder information states closed under `Sigma \ Sigma_d` and proactively edits events in `Sigma_d` to guarantee both public safety and CSO.

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var q0 = new State("q0", Marking.Marked);
var q1 = new State("q1");
var q2 = new State("q2", Marking.Marked);
var q3 = new State("q3");
var q4 = new State("q4", Marking.Marked);
var a = new Event("a", Controllability.Controllable);
var d = new Event("d", Controllability.Controllable);
var i = new Event("i", Controllability.Uncontrollable);

var plant = new DFA(new Transition[]
{
    (q0, d, q1), (q1, i, q2),
    (q0, a, q3), (q3, i, q4)
}, q0, "IncomparablePlant");

var defenderObs = new AbstractEvent[] { a, d };
var intruderObs = new AbstractEvent[] { a, i };

if (plant.SynthesizeEditFunctionOpacityEnforcer(
        new AbstractState[] { q2 }, defenderObs, intruderObs, out var editFn))
{
    Console.WriteLine(editFn.AreObservationsIncomparable); // True
    Console.WriteLine(string.Join(" ", editFn.Apply(new AbstractEvent[] { d, i }))); // a i
    Console.WriteLine(editFn.VerifyOutputTraceOpacity(new AbstractEvent[] { d, i })); // True
}
```

## 4. Distributed Secret Securing

When multiple local agents `A_1, ..., A_m` have distinct observation projections `Sigma_{o,k}` and local control authorities `Sigma_{c,k}`, distributed secret securing (Matsui, Cai & Rudie, 2024) verifies feasibility and synthesizes local supervisors `S_1, ..., S_m` whose conjunctive closed loop `G || S_1 || ... || S_m` enforces CSO against an intruder observing `Sigma_{o,I}`.

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var q0 = new State("q0", Marking.Marked);
var q1 = new State("q1");
var q2 = new State("q2", Marking.Marked);
var q3 = new State("q3");
var q4 = new State("q4", Marking.Marked);
var q5 = new State("q5", Marking.Marked);
var q6 = new State("q6", Marking.Marked);

var a = new Event("a", Controllability.Controllable);
var b = new Event("b", Controllability.Controllable);
var c1 = new Event("c1", Controllability.Controllable);
var c2 = new Event("c2", Controllability.Controllable);
var u = new Event("u", Controllability.Uncontrollable);

var plant = new DFA(new Transition[]
{
    (q0, a, q1), (q1, c1, q2), (q1, u, q5),
    (q0, b, q3), (q3, c2, q4), (q3, u, q6)
}, q0, "TwoAgentPlant");

var agent1 = new DecentralizedControlSite("A1", new AbstractEvent[] { a, c1 }, new AbstractEvent[] { c1 });
var agent2 = new DecentralizedControlSite("A2", new AbstractEvent[] { b, c2 }, new AbstractEvent[] { c2 });

if (plant.SynthesizeDistributedSecretSecuring(
        new AbstractState[] { q2, q4 },
        new AbstractEvent[] { a, b, c1, c2, u },
        new[] { agent1, agent2 },
        out var result))
{
    Console.WriteLine(result.LocalSupervisors.Count); // 2
    Console.WriteLine(result.ClosedLoopAutomaton.Size); // 5
}
```

## References

- R. J. Barcelos and J. C. Basilio (2021). "Enforcing current-state opacity through shuffle and deletions." *Automatica* 133: 109836. doi:10.1016/j.automatica.2021.109836.
- R. J. Barcelos and J. C. Basilio (2023). "Ensuring utility while enforcing current-state opacity." *IFAC-PapersOnLine* 56(2): 4595-4600. doi:10.1016/j.ifacol.2023.10.962.
- L. N. R. Reis, L. K. Carvalho and M. V. Moreira (2024). "Enforcing current-state opacity of Cyber-Physical Systems with multiple channels using event replacements." *IFAC-PapersOnLine* 58(1): 7-12. doi:10.1016/j.ifacol.2024.07.002.
- W. Duan, C. Liu, M. P. Fanti, C. N. Hadjicostis and Z. Li (2024/2025). "Opacity Enforcement in Discrete Event Systems via Edit Functions with Incomparable Observations." arXiv:2410.08471.
- T. Matsui, K. Cai and K. Rudie (2024). "Distributed Secret Securing in Discrete-Event Systems." arXiv:2402.08878.

See [References](References) for the full bibliography.

## See Also

- [Opacity Analysis and Enforcement](Opacity-Analysis-and-Enforcement)
- [Observers, Diagnosis and Detectability](Observer-Diagnosability-and-Detectability)
- [Supervisory Control](Supervisory-Control)
