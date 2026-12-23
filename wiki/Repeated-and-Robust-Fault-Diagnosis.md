# Repeated and Robust Fault Diagnosis

This guide extends [Observers, Diagnosability, and Detectability](Observer-Diagnosability-and-Detectability) with five algorithms from the UFRJ/COPPE discrete-event systems group (Basilio, Carvalho, Moreira, Silva, and collaborators):

1. **Centralized $\kappa$-diagnosability of repeated faults** (Basilio & Silva, IEEE TAC 2025)
2. **Decentralized $\kappa$-codiagnosability of repeated faults** (Silva & Basilio, IEEE TCyb 2026)
3. **Language dilation & robust diagnosis against intermittent loss of observations** (Carvalho, Basilio & Moreira, Automatica 2012)
4. **Robust diagnosis against permanent loss of observations & partial diagnoser banks** (Carvalho, Moreira, Basilio & Lafortune, Automatica 2013)
5. **Diagnosability of intermittent sensor faults** (Carvalho, Moreira & Basilio, Automatica 2017)

## Liveness and witnesses

All verification methods on this page use the liveness convention of [Silva & Basilio (2026), footnote 1](https://doi.org/10.1109/TCYB.2026.3756888). At each reachable deadlock, a private copy of the plant gets a self-loop on a fresh event hidden at every site and in every mode. A hidden fault followed by silence can therefore remain ambiguous forever. Verification never changes the input. Online diagnoser builders and `DilateForIntermittentLoss` do not complete deadlocks.

When `IsDiagnosable` is false, `WitnessPrefix` leads to an ambiguous cycle or deadlock. An empty `WitnessCycle` means the prefix ends at a deadlock: the synthetic loop is omitted. Otherwise the cycle can repeat indefinitely. `WitnessTrace` concatenates the two parts.

Intermittent-loss and sensor-fault witnesses run on `DilatedAutomaton`. A shadow such as `b_lost` means that `b` occurred but was not reported. To recover a plant trace, replace each key of `ReverseShadowEventMap` in the witness with its value, leaving other events unchanged. Use the map rather than parsing names, since a plant may already use `b_lost`. The map is null for permanent-loss checks.

## Repeated Fault Diagnosis ($\kappa$-Diagnosability & $\kappa$-Codiagnosability)

Classical diagnosability checks whether the *first* occurrence of a fault event is detected within bounded delay. When a fault can recur and only its $\kappa$-th occurrence is critical, **$\kappa$-diagnosability** requires that after at least $\kappa$ occurrences of the fault, every observationally equivalent trace within bounded delay also contains at least $\kappa$ occurrences.

- `BuildKappaLabelAutomaton(alphabet, faultEvents, kappa)`: builds the $(\kappa + 1)$-state saturating counter automaton $A_\kappa$.
- `BuildRepeatedFaultDiagnoser(faultEvent, unobservableEvents, kappa)`: builds the online $\kappa$-diagnoser reporting exact `MinFaultCount` and `MaxFaultCount` ($0 \dots \kappa$) for every observed trace.
- `IsKappaDiagnosable` / `IsRepeatedFaultDiagnosable`: centralized verification defaults to `RepeatedFaultVerificationMethod.Diagnoser`, exponential in the worst case (TAC 2025, Sec. V).
- `IsKappaCodiagnosable` / `IsRepeatedFaultCodiagnosable`: decentralized verification defaults to `RepeatedFaultVerificationMethod.Verifier`. At least one site must be able to confirm the threshold within bounded delay.

Both checks accept either method. The verifier is polynomial in plant size for fixed $\kappa$ and number of sites $m$. Its state bound is $O(\kappa^{m+1}|X|^{m+1})$ (TCyb 2026, Sec. IV), with $m=1$ for centralized verification.

The `faultEvents` overloads count **combined occurrences**: one `f1` and one `f2` reach a joint threshold of two. For the papers' per-type analysis (TAC 2025, Sec. II.B; TCyb 2026, Remark 1), call the single-event overload once per fault, keeping every fault in the unobservable set. UltraDES also accepts observable faults as an extension: sites that observe a fault count its occurrences directly.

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

### Permanent Loss of Observations (Verifier & Diagnoser Bank)

When a subset of vulnerable sensors may permanently fail:

- `IsRobustlyDiagnosableAgainstPermanentLoss(faultEvents, unobservableEvents, vulnerableSensorEvents)` checks all $2^{|V|}$ subsets with one single-site verifier at $\kappa=1$.
- `IsRobustlyDiagnosableAgainstPermanentLoss(faultEvents, unobservableEvents, sensorFailureModes)` verifies both within-mode and cross-mode indistinguishability across any explicit family of permanent sensor-loss modes.
- `BuildPermanentLossDiagnoserBank(faultEvents, unobservableEvents, sensorFailureModes)` builds an online bank of partial diagnosers that fuses verdicts across all modes consistent with the observed trace.

The all-subsets reduction is an UltraDES extension, not stated in the 2013 paper. If two observations agree under different losses, erasing all of $V$ preserves that equality. Conversely, losing all of $V$ is an admissible mode. It therefore suffices to hide $\Sigma_{uo}\cup V$. On failure, `ConflictingFaultyMode` and `ConflictingNormalMode` both report the worst case $V$, not necessarily the original conflicting pair. Use the explicit family to identify a pair within a restricted set of modes.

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

Here the fault is a missed report, not a separate plant failure. [Carvalho, Moreira & Basilio (2017), Definition 4](https://doi.org/10.1016/j.automatica.2017.01.017) distinguishes three questions:

- `IsIntermittentSensorFaultFDiagnosable`: can a failure be detected within bounded delay if the sensor remains failed?
- `IsIntermittentSensorFaultRDiagnosable`: can recovery be detected within bounded delay if the sensor does not fail again?
- `IsIntermittentSensorFaultDiagnosable`: **FR** — can a past failure be detected, regardless of recovery? The existing check and `BuildIntermittentSensorFaultDiagnoser` track whether **any** listed sensor has ever missed a report. They do not distinguish failure from recovery.

F and R are checked separately for each sensor, with the other sensors' shadows treated as ordinary hidden events. Both observed and hidden cycles count (Theorem 1). A single violation suffices; `ConflictingSensorEvent` identifies the sensor. FR does not by itself tell you whether F or R holds.

`BuildIntermittentSensorFaultStatusDiagnoser` builds one observer per sensor (Fig. 2, Eqs. 2–3). Each starts at `N` (never failed). A miss sets `F`, a report by that sensor in `F` sets `R` (recovered), and a new miss sets `F` again. Other events preserve the label. `Diagnose` returns the possible labels per sensor, including hidden continuations, or null for an impossible observation. A single possible label means certainty.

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
Console.WriteLine($"FR-diagnosable: {res.IsDiagnosable}");

var sensorDiag = plant.BuildIntermittentSensorFaultDiagnoser(Array.Empty<AbstractEvent>(), new[] { a });
Console.WriteLine($"Fault detected on [x, y]: {sensorDiag.Diagnose(new[] { x, y })!.IsKappaCertain}");

var hidden = Array.Empty<AbstractEvent>();
var sensors = new[] { a };
Console.WriteLine($"F-diagnosable: {plant.IsIntermittentSensorFaultFDiagnosable(hidden, sensors).IsDiagnosable}");
Console.WriteLine($"R-diagnosable: {plant.IsIntermittentSensorFaultRDiagnosable(hidden, sensors).IsDiagnosable}");
var status = plant.BuildIntermittentSensorFaultStatusDiagnoser(hidden, sensors);
Console.WriteLine(string.Join(", ", status.Diagnose(new[] { x, y })![a]));       // F
Console.WriteLine(string.Join(", ", status.Diagnose(new[] { x, y, x, a })![a])); // R
```

## See Also

- [Observers, Diagnosability, and Detectability](Observer-Diagnosability-and-Detectability)
- [References](References)
