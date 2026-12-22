# Repeated and Robust Fault Diagnosis

This guide extends [Observers, Diagnosability, and Detectability](Observer-Diagnosability-and-Detectability) with five algorithms from the UFRJ/COPPE discrete-event systems group (Basilio, Carvalho, Moreira, Silva, and collaborators):

1. **Centralized $\kappa$-diagnosability of repeated faults** (Basilio & Silva, IEEE TAC 2025)
2. **Decentralized $\kappa$-codiagnosability of repeated faults** (Silva & Basilio, IEEE TCyb 2026)
3. **Language dilation & robust diagnosis against intermittent loss of observations** (Carvalho, Basilio & Moreira, Automatica 2012)
4. **Robust diagnosis against permanent loss of observations & partial diagnoser banks** (Carvalho, Moreira, Basilio & Lafortune, Automatica 2013)
5. **Diagnosability of intermittent sensor faults** (Carvalho, Moreira & Basilio, Automatica 2017)

## Repeated Fault Diagnosis ($\kappa$-Diagnosability & $\kappa$-Codiagnosability)

Classical diagnosability checks whether the *first* occurrence of a fault event is detected within bounded delay. When a fault can recur and only its $\kappa$-th occurrence is critical, **$\kappa$-diagnosability** requires that after at least $\kappa$ occurrences of the fault, every observationally equivalent trace within bounded delay also contains at least $\kappa$ occurrences.

- `BuildKappaLabelAutomaton(alphabet, faultEvents, kappa)`: builds the $(\kappa + 1)$-state saturating counter automaton $A_\kappa$.
- `BuildRepeatedFaultDiagnoser(faultEvent, unobservableEvents, kappa)`: builds the online $\kappa$-diagnoser reporting exact `MinFaultCount` and `MaxFaultCount` ($0 \dots \kappa$) for every observed trace.
- `IsKappaDiagnosable` / `IsRepeatedFaultDiagnosable`: checks centralized $\kappa$-diagnosability using either `RepeatedFaultVerificationMethod.Diagnoser` (test automaton + Tarjan SCCs) or `RepeatedFaultVerificationMethod.Verifier` (polynomial-time verifier).
- `IsKappaCodiagnosable` / `IsRepeatedFaultCodiagnosable`: checks decentralized $\kappa$-codiagnosability across multiple local observation sites using either the polynomial verifier or local diagnosers.

### Example 1: Centralized $\kappa$-Diagnosability and Online Fault Counting

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var a = new Event("a", Controllability.Controllable);
var b = new Event("b", Controllability.Controllable);
var c = new Event("c", Controllability.Controllable);
var f = new Event("f", Controllability.Uncontrollable);

var q0 = new State("q0", Marking.Marked);
var q1 = new State("q1", Marking.Unmarked);
var q2 = new State("q2", Marking.Unmarked);

var plant = new DFA(new Transition[]
{
    (q0, a, q0),
    (q0, f, q1),
    (q1, b, q1),
    (q1, f, q2),
    (q2, c, q2)
}, q0, "RepeatedFaultPlant");

var k2 = plant.IsKappaDiagnosable(f, new[] { f }, kappa: 2);
Console.WriteLine($"2-diagnosable: {k2.IsDiagnosable}");

var diagnoser = plant.BuildRepeatedFaultDiagnoser(f, new[] { f }, kappa: 2);
var info = diagnoser.Diagnose(new[] { a, b, c });
Console.WriteLine($"Guaranteed faults after [a, b, c]: {info!.MinFaultCount} (certain: {info.IsKappaCertain})");
```

## Robust Diagnosis Against Intermittent and Permanent Observation Losses

### Intermittent Loss of Observations (Language Dilation)

When observable sensor events $\Sigma_{il}$ may intermittently fail to be reported, `DilateForIntermittentLoss(intermittentLossEvents)` adds an unobservable shadow transition $e_{\text{lost}}$ parallel to every transition labeled by $e \in \Sigma_{il}$. Robust diagnosability against intermittent loss holds if and only if the dilated automaton is classically diagnosable with unobservable events $\Sigma_{uo} \cup \Sigma'_{il}$.

- `DilateForIntermittentLoss(intermittentLossEvents)`
- `IsRobustlyDiagnosableAgainstIntermittentLoss(faultEvents, unobservableEvents, intermittentLossEvents)`
- `BuildRobustIntermittentDiagnoser(faultEvents, unobservableEvents, intermittentLossEvents)`

### Permanent Loss of Observations (Polynomial Verifier & Diagnoser Bank)

When a subset of vulnerable sensors may permanently fail:

- `IsRobustlyDiagnosableAgainstPermanentLoss(faultEvents, unobservableEvents, vulnerableSensorEvents)` verifies robust diagnosability across all $2^{|V|}$ subsets in polynomial time without subset enumeration.
- `IsRobustlyDiagnosableAgainstPermanentLoss(faultEvents, unobservableEvents, sensorFailureModes)` verifies both within-mode and cross-mode indistinguishability across any explicit family of permanent sensor-loss modes.
- `BuildPermanentLossDiagnoserBank(faultEvents, unobservableEvents, sensorFailureModes)` builds an online bank of partial diagnosers that fuses verdicts across all modes consistent with the observed trace.

### Example 2: Robust Diagnosis Against Intermittent and Permanent Sensor Losses

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var a = new Event("a", Controllability.Controllable);
var b = new Event("b", Controllability.Controllable);
var c = new Event("c", Controllability.Controllable);
var f = new Event("f", Controllability.Uncontrollable);

var q0 = new State("q0", Marking.Marked);
var q1 = new State("q1", Marking.Unmarked);
var q2 = new State("q2", Marking.Unmarked);

var plant = new DFA(new Transition[]
{
    (q0, c, q0),
    (q0, f, q1),
    (q1, a, q2),
    (q2, b, q1)
}, q0, "RedundantSensors");

var intermittent = plant.IsRobustlyDiagnosableAgainstIntermittentLoss(new[] { f }, new[] { f }, new[] { a });
Console.WriteLine($"Robust to intermittent loss of a: {intermittent.IsDiagnosable}");

var modes = new[]
{
    Array.Empty<AbstractEvent>(),
    new AbstractEvent[] { a },
    new AbstractEvent[] { b }
};
var permanent = plant.IsRobustlyDiagnosableAgainstPermanentLoss(new[] { f }, new[] { f }, modes);
Console.WriteLine($"Robust to single permanent sensor loss: {permanent.IsDiagnosable}");

var bank = plant.BuildPermanentLossDiagnoserBank(new[] { f }, new[] { f }, modes);
var verdict = bank.Diagnose(new[] { b, b });
Console.WriteLine($"Bank fault certain after [b, b]: {verdict.IsFaultCertain}");
```

## Diagnosability of Intermittent Sensor Faults

To diagnose **intermittent sensor faults themselves** (where the unobservable fault event is a missed observation of a sensor-measured event $e \in \Sigma_{sf}$), UltraDES dilates the plant with shadow fault events $\Sigma'_{sf}$ and provides both polynomial verifier and diagnoser-based tests:

- `IsIntermittentSensorFaultDiagnosable(unobservableEvents, sensorFaultEvents, method)`
- `BuildIntermittentSensorFaultDiagnoser(unobservableEvents, sensorFaultEvents)`

### Example 3: Detecting Intermittent Sensor Faults

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var x = new Event("x", Controllability.Controllable);
var a = new Event("a", Controllability.Controllable);
var y = new Event("y", Controllability.Controllable);

var q0 = new State("q0", Marking.Marked);
var q1 = new State("q1", Marking.Unmarked);
var q2 = new State("q2", Marking.Unmarked);

var plant = new DFA(new Transition[]
{
    (q0, x, q1),
    (q1, a, q2),
    (q2, y, q0)
}, q0, "SensorCycle");

var res = plant.IsIntermittentSensorFaultDiagnosable(Array.Empty<AbstractEvent>(), new[] { a });
Console.WriteLine($"Intermittent sensor fault on 'a' diagnosable: {res.IsDiagnosable}");

var sensorDiag = plant.BuildIntermittentSensorFaultDiagnoser(Array.Empty<AbstractEvent>(), new[] { a });
Console.WriteLine($"Fault detected on [x, y]: {sensorDiag.Diagnose(new[] { x, y })!.IsKappaCertain}");
```

## See Also

- [Observers, Diagnosability, and Detectability](Observer-Diagnosability-and-Detectability)
- [References](References)
