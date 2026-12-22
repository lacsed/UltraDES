# Completely Reachable and Synchronizing Automata

A complete deterministic finite automaton $A = (Q, \Sigma, \delta)$ is **synchronizing** if there exists a reset word $w \in \Sigma^*$ such that $|\delta(Q, w)| = 1$. It is **completely reachable** if every nonempty subset $S \subseteq Q$ is the image $\delta(Q, w)$ of some word $w \in \Sigma^*$. UltraDES provides polynomial-time algorithms for deciding both properties, constructing reset, subset-reaching, and preset homing words, and solving two-player **synchronization games**.

## Quick Example: Complete Reachability and Subset-Word Construction

This example verifies that the 4-state Černý automaton $C_4$ is completely reachable in polynomial time using the Ferens–Szykuła reduction-graph algorithm, and constructs a quadratic-length word reaching a chosen subset $S \subseteq Q$.

```csharp
using System;
using System.Linq;
using UltraDES;

var c4 = CompletelyReachableAutomataAlgorithms.CreateCernyAutomaton(4);
var check = c4.CheckCompleteReachability();

Console.WriteLine($"Complete: {check.IsComplete}, Completely reachable: {check.IsCompletelyReachable}");
Console.WriteLine($"Reduction blocks: {check.ReductionBlocks.Count}, updates: {check.ReductionUpdates}");

var states = c4.States.ToArray();
var target = new[] { states[0], states[2] };
var wordResult = c4.FindWordForSubset(target);

Console.WriteLine($"Reachable: {wordResult.IsReachable}, |w| = {wordResult.Word.Count} <= {wordResult.QuadraticUpperBound}");
Console.WriteLine($"Image size: {c4.ImageOfWord(wordResult.Word).Count}");
```

When an automaton is complete but **not** completely reachable, `CheckCompleteReachability` returns a guaranteed **maximal unreachable witness** subset `WitnessUnreachableSubset` (and all minimal-leaf witnesses in `MaximalWitnesses`).

## Reset (Synchronizing) Words and Preset Homing Words

- `IsSynchronizing` decides synchronizability in $O(|\Sigma| n^2)$ time via inverse pair-graph BFS.
- `FindSynchronizingWord` implements Eppstein's $O(n^3 + |\Sigma| n^2)$ greedy reset-word algorithm (guaranteed length $\le (n^3 - n)/6$).
- `FindShortestSynchronizingWord` computes a minimum-length reset word (the reset threshold) by bounded subset BFS.
- `FindHomingWord` and `IsHomingWord` construct and verify preset homing words using state markings (`AbstractState.IsMarked`) as observable outputs—useful even for non-synchronizing automata.

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var c4 = CompletelyReachableAutomataAlgorithms.CreateCernyAutomaton(4);
var greedy = c4.FindSynchronizingWord();
var shortest = c4.FindShortestSynchronizingWord();

Console.WriteLine($"Greedy reset length: {greedy.Word.Count}, valid: {c4.IsSynchronizingWord(greedy.Word)}");
Console.WriteLine($"Shortest reset length (reset threshold): {shortest.Word.Count}");

// A 3-cycle with one marked state is not synchronizing, yet admits a preset homing word.
var q0 = new State("q0", Marking.Marked);
var q1 = new State("q1");
var q2 = new State("q2");
var step = new Event("step", Controllability.Controllable);
var cycle = new DFA(
    new[]
    {
        new Transition(q0, step, q1),
        new Transition(q1, step, q2),
        new Transition(q2, step, q0),
    },
    q0,
    "MarkedCycle");

var homing = cycle.FindHomingWord();
Console.WriteLine($"Cycle synchronizing: {cycle.IsSynchronizing()}, has homing word: {homing.HasHomingWord}, length: {homing.Word.Count}");
```

## Two-Player Synchronization Games

In the **synchronization game** (Fominykh, Martyugin, and Volkov, 2013; Fernau, Haase, Hoffmann, and Volkov, NCMA 2024), **Synchronizer** (Player 1) tries to drive the active state set $S \subseteq Q$ to a singleton $|S| = 1$, while **Desynchronizer** (Player 2 / Spoiler) tries to prevent synchronization indefinitely.

UltraDES solves the game exactly by minimax backward-BFS attractor computation on the reachable subset-game arena (`SolveSynchronizationGame`), supporting:

- **Alternating-turn games** (`SynchronizationGameMode.AlternatingTurn`) with shared or player-partitioned alphabets (`SynchronizerAlphabet`, `DesynchronizerAlphabet`).
- **Adversarial-disturbance games** (`SynchronizationGameMode.AdversarialDisturbance`), where Desynchronizer may either apply a letter from its alphabet or pass (`null`).
- **Winning strategy extraction** (`SynchronizationGameStrategy`), step-by-step **simulation** (`SimulateSynchronizationGame`), and **exhaustive verification** against all Spoiler moves (`VerifySynchronizerWinningStrategy`).

```csharp
using System;
using UltraDES;
using DFA = UltraDES.DeterministicFiniteAutomaton;

var q0 = new State("q0", Marking.Marked);
var q1 = new State("q1");
var q2 = new State("q2");
var a = new Event("a", Controllability.Controllable);
var b = new Event("b", Controllability.Controllable);

var dfa = new DFA(
    new[]
    {
        new Transition(q0, a, q0), new Transition(q1, a, q0), new Transition(q2, a, q1),
        new Transition(q0, b, q1), new Transition(q1, b, q0), new Transition(q2, b, q2),
    },
    q0,
    "SyncGameExample");

var result = dfa.SolveSynchronizationGame();
bool verified = dfa.VerifySynchronizerWinningStrategy(
    result.WinningStrategy,
    result.Options,
    result.WorstCaseMovesToSynchronize);

var sim = dfa.SimulateSynchronizationGame(
    active => result.WinningStrategy.ChooseMove(active),
    _ => b,
    result.Options);

Console.WriteLine($"Winner: {result.Winner}, worst-case moves: {result.WorstCaseMovesToSynchronize}, verified: {verified}");
Console.WriteLine($"Simulation moves: {sim.TotalMoves}, reached singleton: {sim.ReachedSingleton}");
```

## API Summary

| Method | Complexity / Notes |
| --- | --- |
| `IsCompleteAutomaton()` | $O(|\Sigma| n)$ completeness check. |
| `CheckCompleteReachability()` / `IsCompletelyReachable()` | $O(|\Sigma| n^2)$ time, $O(|\Sigma| n)$ space (Ferens–Szykuła reduction graph); returns maximal unreachable witnesses when false. |
| `FindWordForSubset(targetSubset)` | Polynomial-time constructive word with $|w| \le 2n(n - |S|)$ on completely reachable DFAs; bounded subset BFS fallback otherwise. |
| `IsSynchronizing()` | $O(|\Sigma| n^2)$ inverse pair-graph BFS. |
| `FindSynchronizingWord()` | $O(n^3 + |\Sigma| n^2)$ Eppstein greedy reset word ($|w| \le (n^3 - n)/6$). |
| `FindShortestSynchronizingWord(maxSubsetStates)` | Exact minimum-length reset word via bounded subset BFS. |
| `FindHomingWord()` / `IsHomingWord(word)` | $O(n^3 + |\Sigma| n^2)$ preset homing word with state markings as outputs. |
| `SolveSynchronizationGame(options)` | Exact minimax reachability-game attractor on the subset arena (guarded by `MaxArenaStates`). |
| `SimulateSynchronizationGame(...)` / `VerifySynchronizerWinningStrategy(...)` | Policy simulation and exhaustive winning-strategy verification. |

## See Also

[Home](Home) · [Automata Operations and Equivalences](Automata-Operations-and-Equivalences) · [Regular Expressions and Automata Learning](Regular-Expressions-and-Automata-Learning) · [References](References)
