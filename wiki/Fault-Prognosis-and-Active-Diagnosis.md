# Fault Prognosis, Disjunctive Prediction, and Active Diagnosis

[Home](Home) · [Observers, Diagnosability, and Detectability](Observer-Diagnosability-and-Detectability) · [Supervisory Control](Supervisory-Control) · [References](References)

UltraDES provides verification and synthesis algorithms for **fault prognosis (predictability)**, **decentralized disjunctive fault prediction (copredictability and K-copredictability)**, **weak prognosability**, and **active fault diagnosis and active prognosis** via partial-observation supervisory control.

## Overview of Public APIs

| Feature | Entry Point | Literature Basis |
|---|---|---|
| State classification (`X_N`, `X_B`, `X_I`, `X_NI`) | `FaultPrognosisAlgorithms.ClassifyPrognosisStates` | Genc & Lafortune (Automatica 2009) |
| Centralized predictability / prognosability | `IsPredictable`, `IsPrognosable` (verifier & test automaton) | Genc & Lafortune (Automatica 2009) |
| Prediction horizon & K-predictability | `ComputePredictionHorizon`, `IsKPredictable` | Genc & Lafortune (2009); Barcelos & Basilio (2023) |
| Online deterministic fault predictor | `BuildFaultPredictor` (`FaultPredictor`) | Genc & Lafortune (2009); Barcelos & Basilio (2023) |
| Decentralized disjunctive copredictability & K-copredictability | `IsCopredictable`, `ComputeCopredictionHorizon`, `IsKCopredictable` | Barcelos & Basilio (Automatica 2023) |
| Online disjunctive local predictors | `BuildDisjunctiveFaultPredictors` (`DisjunctiveFaultPredictor`) | Barcelos & Basilio (Automatica 2023) |
| Weak prognosability | `IsWeaklyPrognosable` | Miao, Jancar, Komenda, Masopust, Lai & Ji (WODES 2026) |
| Active fault diagnosis synthesis | `ActiveDiagnosisPrognosisAlgorithms.SynthesizeActiveDiagnosableSupervisor` | Hu, Miao, Komenda & Li (arXiv:2512.10684, 2025) |
| Active fault prognosis synthesis | `ActiveDiagnosisPrognosisAlgorithms.SynthesizeActivePrognosableSupervisor` | Hu, Miao, Komenda & Li (arXiv:2512.10684, 2025) |

---

## 1. Centralized Fault Predictability, K-Predictability, and Online Predictor

A fault class `Sigma_f` is **predictable (prognosable)** under observable alphabet `Sigma_o` if every fault-free boundary trace leading to a fault has an observable prefix whose fault-free state estimate lies entirely inside the **indicator set** `X_I` (states from which a fault is inevitable within bounded steps). It is **K-predictable** if every fault occurrence is predicted at least `K` system events before the fault occurs.

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var a = new Event("a", Controllability.Controllable);
var b = new Event("b", Controllability.Controllable);
var c = new Event("c", Controllability.Controllable);
var d = new Event("d", Controllability.Controllable);
var f = new Event("f", Controllability.Uncontrollable);

var q0 = new State("q0", Marking.Marked);
var q1 = new State("q1", Marking.Unmarked);
var q2 = new State("q2", Marking.Unmarked);
var q3 = new State("q3", Marking.Marked);

var plant = new DFA(new Transition[]
{
    (q0, b, q0),
    (q0, a, q1),
    (q1, c, q2),
    (q2, f, q3),
    (q3, d, q3)
}, q0, "PredictablePlant");

AbstractEvent[] faults = { f };
AbstractEvent[] observable = { a, b, c, d };

bool predictable = plant.IsPredictable(faults, observable, out _);
int? horizon = plant.ComputePredictionHorizon(faults, observable, out _);
bool k1 = plant.IsKPredictable(faults, observable, 1, out _);

var predictor = plant.BuildFaultPredictor(faults, observable);
var statusAfterA = predictor.Evaluate(new AbstractEvent[] { b, a }, out _);
var statusAfterD = predictor.Evaluate(new AbstractEvent[] { b, a, c, f, d }, out _);

Console.WriteLine($"Predictable={predictable}, Horizon={horizon}, K1={k1}");
Console.WriteLine($"After [b, a]: {statusAfterA}; after [b, a, c, f, d]: {statusAfterD}");
```

---

## 2. Decentralized Disjunctive Fault Prediction and Weak Prognosability

Under **disjunctive (OR) decentralized prediction** (Barcelos & Basilio, 2023), `m` observation sites monitor local observable alphabets `Sigma_o,1, ..., Sigma_o,m`. A system can be **copredictable** even when no single site is predictable alone.

**Weak prognosability** (Miao et al., WODES 2026) relaxes strong prognosability by asking whether *at least one* fault-causing behavior can be predicted before the fault occurs.

```csharp
using System;
using System.Collections.Generic;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var n = new Event("n", Controllability.Controllable);
var a1 = new Event("a1", Controllability.Controllable);
var a2 = new Event("a2", Controllability.Controllable);
var c = new Event("c", Controllability.Uncontrollable);
var d = new Event("d", Controllability.Controllable);
var f = new Event("f", Controllability.Uncontrollable);

var q0 = new State("q0", Marking.Marked);
var q1 = new State("q1", Marking.Unmarked);
var q2 = new State("q2", Marking.Unmarked);
var q3 = new State("q3", Marking.Unmarked);
var q4 = new State("q4", Marking.Unmarked);
var qF = new State("qF", Marking.Marked);

var plant = new DFA(new Transition[]
{
    (q0, n, q0),
    (q0, a1, q1), (q1, c, q2), (q2, f, qF),
    (q0, a2, q3), (q3, c, q4), (q4, f, qF),
    (qF, d, qF)
}, q0, "DecentralizedPlant");

AbstractEvent[] faults = { f };
AbstractEvent[] site1 = { a1, n, d };
AbstractEvent[] site2 = { a2, n, d };
IReadOnlyList<IEnumerable<AbstractEvent>> sites = new IEnumerable<AbstractEvent>[] { site1, site2 };

bool site1Alone = plant.IsPredictable(faults, site1, out _);
bool site2Alone = plant.IsPredictable(faults, site2, out _);
bool copredictable = plant.IsCopredictable(faults, sites, out _);
bool k1Copred = plant.IsKCopredictable(faults, sites, 1, out _);
bool site1Weak = plant.IsWeaklyPrognosable(faults, site1, out _);

var disjunctive = plant.BuildDisjunctiveFaultPredictors(faults, sites);
var decision = disjunctive.Evaluate(new AbstractEvent[] { n, a2 });

Console.WriteLine($"Site1={site1Alone}, Site2={site2Alone}, Copredictable={copredictable}, K1={k1Copred}");
Console.WriteLine($"Site1 weakly prognosable={site1Weak}; Disjunctive decision after [n, a2]={decision.Decision}");
```

---

## 3. Active Fault Diagnosis and Active Fault Prognosis

When an uncontrolled plant fails diagnosability or prognosability, `ActiveDiagnosisPrognosisAlgorithms` synthesizes a **controllable**, **normal** (partial-observation), and optionally **nonblocking** supervisor `S` (for either monolithic or modular plants) that enforces the desired property in closed loop.

Both modular overloads first combine the plant components by parallel composition and do the same separately for any specification components. They then run the monolithic algorithm on the composed automata. They do not implement the decentralized local-supervisor construction in Section VI of [Hu et al. (2025)](https://arxiv.org/abs/2512.10684).

**Active prognosis.** At a fault boundary, every fault-free state consistent with the observation must inevitably reach a fault. The supervisor can make this true by disabling a later controllable loop or a path to a deadlock. A nested fixed point identifies safe estimates and assigns ranks. In the graph of safe states with pending obligations, the policy keeps all edges between strongly connected components (SCCs) because they cannot form a cycle. Within each SCC, it keeps only edges that strictly decrease rank. With `nonBlocking: false`, the result is empty exactly when no nonempty controllable, normal, prognosable solution exists. A controllable cycle may admit arbitrarily many finite repetitions but not infinite repetition, so a supremal language need not exist. Nonblocking synthesis also checks the result after trimming and prefers avoiding controllable entries that would force faults when an alternative retains all reachable fault labels.

**Active diagnosis.** An already diagnosable legal plant is preserved. Otherwise the bounded observer counts observable steps after a fault, with a bound equal to the number of fault-labeled observer estimates. Observations that only precede a new fault do not consume the bound. An uncertain estimate with a hidden faulted cycle is forbidden regardless of the counter (Hu et al., Algorithm 1, Theorem 2 and Propositions 2 and 5).

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var bad = new Event("bad", Controllability.Controllable);
var good = new Event("good", Controllability.Controllable);
var n = new Event("n", Controllability.Controllable);
var w = new Event("w", Controllability.Controllable);
var u = new Event("u", Controllability.Uncontrollable);
var f = new Event("f", Controllability.Uncontrollable);

var q0 = new State("q0", Marking.Marked);
var q1 = new State("q1", Marking.Marked);
var q2 = new State("q2", Marking.Unmarked);
var q3 = new State("q3", Marking.Marked);
var q4 = new State("q4", Marking.Marked);
var q5 = new State("q5", Marking.Unmarked);
var q6 = new State("q6", Marking.Marked);

var plant = new DFA(new Transition[]
{
    (q0, bad, q1), (q1, n, q1), (q1, u, q2), (q2, f, q3),
    (q0, good, q4), (q4, n, q4), (q4, w, q5), (q5, f, q6)
}, q0, "NonPrognosablePlant");

AbstractEvent[] faults = { f };
AbstractEvent[] observable = { bad, good, n, w };

var sup = plant.SynthesizeActivePrognosableSupervisor(faults, observable, nonBlocking: true);

Console.WriteLine($"Uncontrolled prognosable: {plant.IsPredictable(faults, observable, out _)}");
Console.WriteLine($"Supervisor controllable:  {sup.IsControllable(plant)}");
Console.WriteLine($"Supervisor normal:        {plant.IsNormal(sup, observable, out _)}");
Console.WriteLine($"Supervisor prognosable:   {sup.IsPredictable(faults, observable, out _)}");
```

## References

- S. Genc and S. Lafortune, "Predictability of event occurrences in partially-observed discrete-event systems", *Automatica* 45(2), 301–311, 2009. doi:10.1016/j.automatica.2008.06.022
- R. J. Barcelos and J. C. Basilio, "Disjunctive fault prediction of decentralized discrete event systems: Verification, predictor design and K-copredictability", *Automatica* 148, 110769, 2023. doi:10.1016/j.automatica.2022.110769
- S. Miao, P. Jancar, J. Komenda, T. Masopust, A. Lai and Y. Ji, "Weak Prognosability of Discrete Event Systems", *WODES*, 2026, pp. 217-222, doi:10.1109/WODES69290.2026.11598042.
- S. Hu, S. Miao, J. Komenda and Z. Li, "Active prognosis and diagnosis of modular discrete-event systems", *arXiv:2512.10684*, 2025.
