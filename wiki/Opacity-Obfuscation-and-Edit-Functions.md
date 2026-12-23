# Opacity Obfuscation, Edit Functions, and Distributed Secret Securing

The first three approaches enforce current-state opacity (CSO) by changing what is reported, without disabling plant events. The fourth uses decentralized supervisors to restrict plant behavior.

## 1. Shuffle and Deletion Opacity Enforcers (with Utility)

The enforcer can release observations in a different order or delete eligible occurrences, including events **already held** in the buffer. `Simulate` lists these in `DeletedEvents`. Critical events cannot be deleted. Every release must be possible in the intruder's observer and leave a nonsecret explanation.

Under **OEC1**, if a possible plant run has reached a deadlock, the enforcer must flush the buffer by releasing or legally deleting every remaining occurrence. A prefix that can continue may still have pending events. `MaxBufferSize` bounds how many observations can be held, not how many steps each event can be delayed as in the paper's per-event delay model.

`ShuffleDeletionUtilitySpec` enforces both directions of utility (Barcelos & Basilio, 2023):

- **US1:** whenever a useful visit is possible, the receiver must identify the corresponding set before the next plant input.
- **US2:** whenever a release identifies a useful set, the plant must actually be in it. This applies to each release, even partway through a flush.

The example below groups `q2` and `q4`: the receiver must identify membership, not distinguish the two states. To model the paper's individually identifiable useful states `X_u`, supply one singleton set per useful state.

Source note: the mechanism in “Enforcing current-state opacity through shuffle and deletions of event observations” (*Automatica*, 2021) was verified via Barcelos's 2022 PhD thesis, Chapter 3, and Barcelos & Basilio (IFAC 2023), Section 5. The journal text was not directly consulted.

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

### Single-stream replacement

`SynthesizeEventReplacementOpacityEnforcer` accepts a replacement map or groups of mutually replaceable events. Its `channels` argument describes groups, not physical channels: the intruder sees every emitted replacement. The deterministic policy prefers the original event when that choice is safe.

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

### Multi-channel OPER (Reis, Carvalho & Moreira, IFAC 2024)

`SynthesizeMultiChannelEventReplacementOpacityEnforcer` takes a partition of **all** plant events. The keys of `silenceBounds` are the zero-based indices of attacked channels; the values are their bounds `n_i`. An attacked input may be reported as any event. Other inputs must be reported unchanged or routed to an attacked channel. `Apply` returns all transmissions in the plant alphabet; `Simulate` also identifies the input and report channels.

`CombinedAutomaton` is the accessible product `G_M`. `ObfuscationMapAutomaton` (also `AllEnforcementAutomaton`) is the pruned map `G_O` of Algorithm 3. Both alternate plant events and distinct report labels, available through `ReportEvents`. The extracted `EnforcerAutomaton` takes one transition per plant input. `VerifyOutputTraceOpacity` checks every completed step:

- **O1:** when the actual state is secret, the attacker must still consider a nonsecret state possible. The attacker starts with all states (A1) and observes only attacked-channel reports (A2).
- **O2:** observed reports must belong to `P_a(L(G))`. Extraction and verification also track the projection from the actual initial state: the all-states estimator alone would, for example, allow a repair before the first breakdown.
- **O3:** at most `n_i` successive inputs of attacked channel `i` may be diverted elsewhere. Only an input of `i` reported on `i` resets that counter. Other inputs leave it unchanged.

Example 5: three independently operating ships, with ship 1's breakdown secret and only its channel attacked.

```csharp
using System;
using System.Collections.Generic;
using System.Linq;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var channels = Enumerable.Range(1, 3).Select(i => new[] {
    new Event($"b{i}", Controllability.Controllable),
    new Event($"r{i}", Controllability.Controllable)
}).ToArray();
var ships = channels.Select((ch, i) => {
    var normal = new State($"N{i + 1}");
    var broken = new State($"B{i + 1}");
    return new DFA(new Transition[] { (normal, ch[0], broken), (broken, ch[1], normal) },
        normal, $"Ship{i + 1}");
}).ToArray();
var fleet = DFA.ParallelComposition(ships[0], ships[1], ships[2]);
var secrets = fleet.States.Where(x => x.S[0].Equals(new State("B1")));
var silenceBounds = new Dictionary<int, int> { [0] = 1 }; // ch1, n1 = 1
if (fleet.SynthesizeMultiChannelEventReplacementOpacityEnforcer(secrets, channels, silenceBounds, out var oper))
{
    Console.WriteLine($"{oper.CombinedAutomaton.Size}, {oper.ObfuscationMapAutomaton.Size}"); // 160, 96
    var trace = new[] { channels[0][0], channels[0][1], channels[0][0] };
    foreach (var step in oper.Simulate(trace))
        Console.WriteLine($"{step.InputEvent} -> {step.ReportedEvent} on ch{step.ReportedChannel + 1}");
    Console.WriteLine(oper.VerifyOutputTraceOpacity(trace)); // True
}
```

## 3. Edit Functions with Incomparable Observations

The defender and intruder can have incomparable observation alphabets `E_D` and `E_I`. Events in `E_I \ E_D` bypass the defender. Insertions come from `E_D` and precede the kept event; they cannot be appended afterward. The intruder sees only the projection onto `E_I`. Deletion and substitution are also configurable.

Under Definition 5 of Duan et al., the edited observation must be feasible, and a secret-only estimate violates confidentiality **when the actual plant state is secret**. Such an estimate at a public state is not itself a disclosure.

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

## 4. Distributed Secret Securing / Decentralized Opacity Control

The `DistributedSecretSecuring` APIs implement **decentralized conjunctive supervisory control for CSO**. Each local supervisor uses its own observations and control authority. An event must be permitted by every supervisor with authority over it. Compose the plant with all local supervisors: `plant || S_1 || ... || S_m`. Each supervisor retains the full plant alphabet so an event disabled everywhere still synchronizes with the plant.

Matsui, Cai & Rudie (ACC 2024) study a related but different problem: minimum-cost protection policies for pieces of global secrets stored by local agents. These APIs do not solve that protection-policy problem.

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
    var closedLoop = DFA.ParallelComposition(plant,
        result.LocalSupervisors["A1"], result.LocalSupervisors["A2"]);
    Console.WriteLine(closedLoop.Size); // 5
}
```

## References

- R. J. Barcelos and J. C. Basilio (2021). "Enforcing current-state opacity through shuffle and deletions of event observations." *Automatica* 133: 109836. doi:10.1016/j.automatica.2021.109836.
- R. J. Barcelos and J. C. Basilio (2023). "Ensuring utility while enforcing current-state opacity." *IFAC-PapersOnLine* 56(2): 4595-4600. doi:10.1016/j.ifacol.2023.10.962.
- L. N. R. Reis, L. K. Carvalho and M. V. Moreira (2024). "Enforcing current-state opacity of Cyber-Physical Systems with multiple channels using event replacements." *IFAC-PapersOnLine* 58(1): 7-12. doi:10.1016/j.ifacol.2024.07.002.
- W. Duan, R. Liu, M. P. Fanti, C. N. Hadjicostis, and Z. Li. "Opacity Enforcement by Edit Functions Under Incomparable Observations." [arXiv:2410.08471](https://arxiv.org/abs/2410.08471).
- S. Matsui, K. Cai, and K. Rudie (2024). "Distributed Secret Securing in Discrete-Event Systems." [ACC 2024](https://doi.org/10.23919/ACC60939.2024.10644775), [arXiv:2402.08878](https://arxiv.org/abs/2402.08878).

See [References](References) for the full bibliography.

## See Also

- [Opacity Analysis and Enforcement](Opacity-Analysis-and-Enforcement)
- [Observers, Diagnosis and Detectability](Observer-Diagnosability-and-Detectability)
- [Supervisory Control](Supervisory-Control)
