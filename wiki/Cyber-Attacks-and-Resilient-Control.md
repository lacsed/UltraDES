# Cyber-Attacks and Resilient Supervisory Control

UltraDES provides modeling, verification, and synthesis algorithms for discrete-event systems operating under cyber-attacks on sensor and actuator channels:

1. **Attack modeling, online intrusion detection, and GF-safe controllability** (Carvalho, Wu, Kwong & Lafortune, *Automatica* 2018).
2. **NA-Security verification and security supervisor synthesis** for a given MITM capability model.
3. **Stealthy attack analysis and resilient supervisor synthesis** for a single supervisor.

See also [Observers, Diagnosability, and Detectability](Observer-Diagnosability-and-Detectability), [Opacity Analysis and Enforcement](Opacity-Analysis-and-Enforcement), and [Supervisory Control](Supervisory-Control).

---

## 1. Attack Detection & GF-Safe Controllability

UltraDES combines actuator enablement, sensor erasure, and sensor insertion (Carvalho et al., Section 8.3). An observation, whether real or inserted, triggers detection if the supervisor rejects it or if no nominal closed-loop run can produce the observation history. Erased events do not advance that history.

A supervised system `(G, S)` is **GF-safe controllable** if no attack can reach `Q_unsafe` before or at detection, or afterwards through uncontrollable events or forced vulnerable actuators (Algorithms 2 and 6). UltraDES provides two checks:

- `GfSafeVerificationMethod.Verifier` — polynomial-time twin-plant verifier (default).
- `GfSafeVerificationMethod.Diagnoser` — explicit subset-construction diagnoser.

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var q0 = new State("q0", Marking.Marked);
var q1 = new State("q1", Marking.Unmarked);
var qUnsafe = new State("q_unsafe", Marking.Unmarked);
var a = new Event("a", Controllability.Controllable);
var u = new Event("u", Controllability.Uncontrollable);

var plant = new DFA(
    new[] { new Transition(q0, a, q1), new Transition(q1, u, qUnsafe) },
    q0,
    "SafetyGate");

var s0 = new State("s0", Marking.Marked);
var sUnused = new State("s_unused", Marking.Unmarked);
var supervisor = new DFA(
    new[] { new Transition(sUnused, a, sUnused), new Transition(sUnused, u, sUnused) },
    s0,
    "NominalSup");

var capabilities = new CyberAttackCapabilities(vulnerableActuators: new[] { a });
var result = plant.IsGfSafeControllable(
    supervisor,
    new[] { qUnsafe },
    capabilities,
    GfSafeVerificationMethod.Verifier);

Console.WriteLine($"GF-safe controllable: {result.IsGfSafeControllable}");
foreach (var step in result.CounterexampleTrace)
    Console.WriteLine(step);
```

To inspect the full attacked closed-loop automaton or deploy online detection directly:

- `plant.BuildAttackedSystemModel(supervisor, unsafeStates, capabilities)` returns the attacked DFA and its nominal observer. After detection, a state `(p,D)` records the plant state only. Uncontrollable moves keep their original labels; forced controllable moves use the existing `e_a` attack labels. Sensor changes are omitted after detection because they do not affect plant reachability.
- `plant.CreateOnlineAttackDetector(supervisor, unobservableEvents)` returns a stateful detector. After detection, `CurrentEnabledEvents` contains only uncontrollable events: this is the defense command, not a prediction of what the plant can do. Vulnerable actuators can override it.

---

## 2. NA-Security & Security Supervisor Synthesis (MITM)

`IsNaSecure` checks a **given** plant and supervisor: can any stealthy MITM attack reach an unsafe state? `SynthesizeSecuritySupervisor` searches for a supervisor that prevents this. Lima et al. (*IEEE TASE* 2022) is related work; equivalence to its algorithm has not been established.

The synthesis need not preserve the nominal closed-loop language. In Examples 5–6 of Lima, Carvalho & Moreira (*IFAC-PapersOnLine* 2018), with `d` unobservable, the synthesized supervisor disables `b` after `a` even though a secure supervisor can preserve that continuation. The safety objective does not require the least restrictive supervisor.

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var q0 = new State("q0", Marking.Marked);
var q1 = new State("q1", Marking.Unmarked);
var qSafe = new State("q_safe", Marking.Marked);
var qUnsafe = new State("q_unsafe", Marking.Unmarked);
var a = new Event("a", Controllability.Controllable);
var b = new Event("b", Controllability.Controllable);

var plant = new DFA(
    new[]
    {
        new Transition(q0, b, qSafe),
        new Transition(q0, a, q1),
        new Transition(q1, b, qUnsafe)
    },
    q0,
    "MitmPlant");

var s0 = new State("s0", Marking.Marked);
var s1 = new State("s1", Marking.Marked);
var s2 = new State("s2", Marking.Marked);
var nominalSup = new DFA(
    new[] { new Transition(s0, b, s2), new Transition(s0, a, s1) },
    s0,
    "NominalSup");

var mitm = new MitmAttackCapabilities(vulnerableSensorErasure: new[] { a });

Console.WriteLine($"Nominal NA-secure: {plant.IsNaSecure(nominalSup, new[] { qUnsafe }, mitm).IsNaSecure}");

var synth = plant.SynthesizeSecuritySupervisor(new[] { qUnsafe }, mitm, nominalSup);
Console.WriteLine($"Security supervisor synthesized: {synth.Success}");
Console.WriteLine($"Secured NA-secure: {plant.IsNaSecure(synth.SecuritySupervisor, new[] { qUnsafe }, mitm).IsNaSecure}");
```

---

## 3. Stealthy Attack Synthesis & Attack-Resilient Supervisors

UltraDES uses per-event capabilities (`StealthyAttackCapabilities`) and a single-supervisor search. Lin, Tai & Su study ALTER attack languages; Wang, Komenda & Lin study coordination control with local supervisors. These are related models, not sources for the algorithms below.

- `plant.SynthesizeStealthyAttack(supervisor, unsafeStates, capabilities, mode)` constructs the attacker–supervisor arena and synthesizes a stealthy damaging attacker (`StealthyAttackMode.Possibilistic` for existential stealthy reachability or `StealthyAttackMode.Guaranteed` for a game-theoretic winning strategy), returning a witness trace and `AttackerAutomaton`.
- `plant.SynthesizeAttackResilientSupervisor(unsafeStates, capabilities, specification)` computes a resilient supervisor via a belief-state safety game so that no stealthy attack can reach `Q_unsafe`.

Both supervisor synthesis methods test all subsets of up to six active optional controllable events at each belief state. Above six they try only selected subsets. Randomized checks found no unsafe successful result, but a failed search is not proof that no safe supervisor exists.

```csharp
using System;
using System.Collections.Generic;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var q0 = new State("q0", Marking.Marked);
var q1 = new State("q1", Marking.Unmarked);
var q2 = new State("q2", Marking.Unmarked);
var qSafe = new State("q_safe", Marking.Marked);
var qUnsafe = new State("q_unsafe", Marking.Unmarked);
var a = new Event("a", Controllability.Controllable);
var b = new Event("b", Controllability.Controllable);
var c = new Event("c", Controllability.Controllable);

var plant = new DFA(
    new[]
    {
        new Transition(q0, a, q1),
        new Transition(q1, c, qSafe),
        new Transition(q0, b, q2),
        new Transition(q2, c, qUnsafe)
    },
    q0,
    "ReplacementPlant");

var s0 = new State("s0", Marking.Marked);
var s1 = new State("s1", Marking.Unmarked);
var s2 = new State("s2", Marking.Marked);
var s3 = new State("s3", Marking.Marked);
var nominalSup = new DFA(
    new[] { new Transition(s0, a, s1), new Transition(s1, c, s3), new Transition(s0, b, s2) },
    s0,
    "NominalSup");

var caps = new StealthyAttackCapabilities(
    compromisedSensorReplacements: new Dictionary<AbstractEvent, IEnumerable<AbstractEvent>>
    {
        [b] = new AbstractEvent[] { a }
    });

var attack = plant.SynthesizeStealthyAttack(nominalSup, new[] { qUnsafe }, caps);
Console.WriteLine($"Stealthy attack on nominal supervisor: {attack.AttackExists}");

var resilient = plant.SynthesizeAttackResilientSupervisor(new[] { qUnsafe }, caps, nominalSup);
Console.WriteLine($"Resilient supervisor synthesized: {resilient.Success}");

var attackAfter = plant.SynthesizeStealthyAttack(resilient.ResilientSupervisor, new[] { qUnsafe }, caps);
Console.WriteLine($"Stealthy attack on resilient supervisor: {attackAfter.AttackExists}");
```

---

## API Summary

| Method | Purpose |
| --- | --- |
| `BuildAttackedSystemModel` | Builds the attacked closed-loop DFA, attack events, detected states, and nominal observer. |
| `CreateOnlineAttackDetector` | Creates a stateful online intrusion detector with disable-all mitigation. |
| `IsGfSafeControllable` | Verifies GF-safe controllability via twin-plant verifier or diagnoser, returning a counterexample trace when false. |
| `IsNaSecure` | Verifies NA-Security against MITM sensor/actuator attacks. |
| `SynthesizeSecuritySupervisor` | Synthesizes a Security Supervisor thwarting MITM attacks. |
| `SynthesizeStealthyAttack` | Synthesizes a possibilistic or guaranteed stealthy damaging attacker and witness trace. |
| `SynthesizeAttackResilientSupervisor` | Synthesizes a game-based supervisor immune to all stealthy attacks within the capability model. |

---

## References

- L. K. Carvalho, Y.-C. Wu, R. Kwong and S. Lafortune, ["Detection and mitigation of classes of attacks in supervisory control systems"](https://doi.org/10.1016/j.automatica.2018.07.017), *Automatica* 97, 121–133, 2018.
- P. M. Lima, M. V. S. Alves, L. K. Carvalho and M. V. Moreira, ["Security of Cyber-Physical Systems: Design of a Security Supervisor to Thwart Attacks"](https://doi.org/10.1109/TASE.2021.3076697), *IEEE Transactions on Automation Science and Engineering* 19(3), 2030–2041, 2022.
- P. M. Lima, L. K. Carvalho and M. V. Moreira, ["Detectable and Undetectable Network Attack Security of Cyber-physical Systems"](https://doi.org/10.1016/j.ifacol.2018.06.298), IFAC-PapersOnLine 51(7), 179–185, 2018.
- F. Lin, R. Tai and R. Su, ["Attack Synthesis in Supervisory Control of Discrete Event Systems"](https://doi.org/10.1109/WODES69290.2026.11598314), *WODES* 2026, 319–324. Related work on ALTER attack languages.
- F. Wang, J. Komenda and F. Lin, ["Coordination Control of Discrete Event Systems under Cyber Attacks"](https://arxiv.org/abs/2309.11965), arXiv:2309.11965, 2023/2026. Related work on coordination control with local supervisors.
