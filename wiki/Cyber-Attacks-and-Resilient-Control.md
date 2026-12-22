# Cyber-Attacks and Resilient Supervisory Control

UltraDES provides modeling, verification, and synthesis algorithms for discrete-event systems operating under cyber-attacks on sensor and actuator channels:

1. **Attack modeling, online intrusion detection, and GF-safe controllability** (Carvalho, Wu, Kwong & Lafortune, *Automatica* 2018).
2. **NA-Security verification and Security Supervisor synthesis against Man-in-the-Middle (MITM) attacks** (Lima, Alves, Carvalho & Moreira, *IEEE TASE* 2022).
3. **Stealthy sensor/actuator attack synthesis and attack-resilient supervisor synthesis** (Lin, Tai & Su, *WODES* 2026; Wang, Komenda & Lin, 2023/2026).

See also [Observers, Diagnosability, and Detectability](Observer-Diagnosability-and-Detectability), [Opacity Analysis and Enforcement](Opacity-Analysis-and-Enforcement), and [Supervisory Control](Supervisory-Control).

---

## 1. Attack Detection & GF-Safe Controllability

When an attacker can compromise actuator enablement (`VulnerableActuators`), sensor erasure (`ErasableSensors`), or sensor insertion (`InsertableSensors`), the nominal closed-loop observer detects any observation sequence outside `P_o(L(S / G))`. Upon detection, the mitigation controller disables all controllable events.

A supervised system `(G, S)` is **GF-safe controllable** if no attack can drive the plant into `Q_unsafe` before detection or via uncontrollable events after detection. UltraDES verifies this using either:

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

- `plant.BuildAttackedSystemModel(supervisor, unsafeStates, capabilities)` returns the attacked DFA, attack events, unsafe states, detected states, and nominal observer.
- `plant.CreateOnlineAttackDetector(supervisor, unobservableEvents)` returns a stateful `OnlineAttackDetector` whose `Observe(ev)` triggers detection and switches `CurrentEnabledEvents` to uncontrollable events only.

---

## 2. NA-Security & Security Supervisor Synthesis (MITM)

Against Man-in-the-Middle (MITM) attacks on sensor and actuator channels (`MitmAttackCapabilities`), UltraDES verifies **NA-Security** (`IsNaSecure`) and synthesizes a **Security Supervisor** (`SynthesizeSecuritySupervisor`) that disables non-compromised controllable events whenever an undetectable MITM attack could reach `Q_unsafe`.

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

Given sensor insertion, deletion, replacement, and actuator compromise capabilities (`StealthyAttackCapabilities`):

- `plant.SynthesizeStealthyAttack(supervisor, unsafeStates, capabilities, mode)` constructs the attacker–supervisor arena and synthesizes a stealthy damaging attacker (`StealthyAttackMode.Possibilistic` for existential stealthy reachability or `StealthyAttackMode.Guaranteed` for a game-theoretic winning strategy), returning a witness trace and `AttackerAutomaton`.
- `plant.SynthesizeAttackResilientSupervisor(unsafeStates, capabilities, specification)` computes a resilient supervisor via a belief-state safety game so that no stealthy attack can reach `Q_unsafe`.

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
- L. Lin, R. Tai and R. Su, "Attack Synthesis in Supervisory Control of Discrete Event Systems", *WODES* 2026.
- D. Wang, J. Komenda and F. Lin, ["Coordination Control of Discrete Event Systems under Cyber Attacks"](https://arxiv.org/abs/2309.11965), arXiv:2309.11965, 2023/2026.
