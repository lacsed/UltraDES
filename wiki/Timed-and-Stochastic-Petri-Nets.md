# Timed and Stochastic Petri Nets

Choose the model by the question you want to answer. A deadline, a processing delay and an average waiting time have different semantics.

| Question | Model | Result |
|---|---|---|
| Can a timeout beat an acknowledgment? | `TimePetriNet` | Feasible firing orders and reachable markings |
| How fast can a synchronized line repeat? | `TimedEventGraph` | Timing dependencies and, with `UltraDES.MaxPlus`, cycle time |
| How often is a repair crew busy? | `GeneralizedStochasticPetriNet` | Probabilities, expected token counts and firing rates |

All three start with the `UltraDES` package. Only the max-plus calculation below needs `UltraDES.MaxPlus` too. Each program runs independently on .NET 8.

## Quick Example

A machine fails at rate 1 per hour and is repaired at rate 3 per hour. A single token indicates its current condition.

```csharp
using System;
using UltraDES.PetriNets;
using UltraDES.PetriNets.Stochastic;

var b = new PetriNetBuilder("Machine")
    .Place("up", out var up).Place("down", out var down)
    .Arc("up", "fail").Arc("fail", "down")
    .Arc("down", "repair").Arc("repair", "up");
var fail = b.GetTransition("fail");
var machine = new GeneralizedStochasticPetriNet(b.Build())
    .WithTimedTransition(fail, rate: 1)
    .WithTimedTransition(b.GetTransition("repair"), rate: 3);
var initial = Marking.Of((up, 1));
GspnSolution result = machine.Solve(initial);
Console.WriteLine($"Availability: {result.Probability(initial):P1}");
Console.WriteLine($"Mean down tokens: {result.MeanTokens(down):F2}");
Console.WriteLine($"Failures per hour: {result.Throughput(fail):F2}");
Console.WriteLine($"Up after one hour: {machine.SolveTransient(initial, 1).ExpectedTokensByPlace[up]:P1}");
```

Long-run availability is $3/(1+3)=0.75$. The mean down count is 0.25. Failures occur only while the machine is up, so their long-run throughput is 0.75 per hour. Starting up gives slightly higher availability after one hour, about 75.46%.

## Core Concepts & Usage Guide

### Check deadlines with a time Petri net

An acknowledgment and a timeout compete for one pending request. Both are enabled by the tokens, but the acknowledgment must fire within two seconds. The timeout cannot fire before three.

```csharp
using System;
using System.Collections.Generic;
using UltraDES.PetriNets;

var b = new PetriNetBuilder("Request")
    .Place("pending").Place("received").Place("expired")
    .Arc("pending", "ack").Arc("ack", "received")
    .Arc("pending", "timeout").Arc("timeout", "expired");
var ack = b.GetTransition("ack");
var timeout = b.GetTransition("timeout");
var timed = new TimePetriNet(b.Build(), b.CreateMarking(("pending", 1)),
    new Dictionary<Transition, FiringInterval>
    {
        [ack] = new(1, 2),
        [timeout] = new(3, 4)
    });
StateClassGraph graph = timed.BuildStateClassGraph(
    new StateClassGraphOptions { MaxClasses = 500, MaxTokensPerPlace = 1 });
Console.WriteLine($"Classes: {graph.Classes.Count}, truncated: {graph.IsTruncated}");
Console.WriteLine($"Timeout first? {graph.FiringSequenceIsFeasible(new[] { timeout })}");
var target = b.CreateMarking(("received", 1));
if (graph.IsMarkingReachable(target, out var path))
    Console.WriteLine($"Received after {path.Count} firing(s)");
if (graph.HasDeadlock(out var stopped, out var trace))
    Console.WriteLine($"Terminal marking: {stopped.Marking}, steps: {trace.Count}");
```

Under **strong firing semantics**, time cannot pass an enabled transition's latest firing time while it remains enabled. The acknowledgment consumes the shared token, disabling the timeout. The received state is a normal terminal state here. Change the timeout interval to `new(1.5, 4)` and either outcome becomes possible.

| Item | Interpretation |
|---|---|
| `FiringInterval` | Earliest and latest delay since enabling. Missing assignments default to zero through positive infinity. |
| `StateClass` | A `Marking`, ordered `EnabledTransitions` and a timing `Domain`. Several classes can share one marking. |
| `StateClassGraph.Edges` | Possible firings between classes, not sampled timestamps. `ReachableMarkings` removes duplicate markings. |
| `StateClassGraphOptions` | `MaxClasses` defaults to 100,000. `MaxTokensPerPlace` is an exploration limit, not a capacity rule. |

### Build a timed event graph and recover the untimed net

A timed event graph (TEG) is an ordinary marked graph: every place has exactly one producer and one consumer. A transition can still synchronize multiple inputs. The following loop has a processing delay of three and a return delay of one.

```csharp
using System;
using System.Linq;
using UltraDES.PetriNets;

var load = new Transition("load");
var unload = new Transition("unload");
var line = TimedEventGraph.FromArcs(new[]
{
    (load, unload, 3.0, 0u),
    (unload, load, 1.0, 1u)
});
foreach (TimedEventGraphArc arc in line.Arcs)
    Console.WriteLine($"{arc.From} -> {arc.Via} -> {arc.To}: delay {arc.HoldingTime}, tokens {arc.Tokens}");
var (net, initial) = line.ToPetriNet();
var delays = line.Places.ToDictionary(p => p, p => line.HoldingTime(p));
var durations = line.Transitions.ToDictionary(t => t, t => line.FiringTime(t));
if (TimedEventGraph.TryFromPetriNet(net, initial, delays, durations, out var copy, out var error))
    Console.WriteLine($"Recovered {copy.Arcs.Count} dependencies");
else
    Console.WriteLine(error);
```

Each tuple describes the upstream transition, downstream transition, place holding time and initial token count. `FromArcs` creates the places. Use `FromPetriNet` to retain existing places and supply their timing data. `ToPetriNet` returns just the net and marking; keep the timing dictionaries separately.

### Compute a cycle time with UltraDES.MaxPlus

The packages define different `TimedEventGraph` types. This adapter maps each collapsed arc to a `TegPlace` and adds the upstream firing duration to its place delay. The example is a closed line with no external inputs.

```csharp
using System;
using System.Linq;
using UltraDES.PetriNets;
using Algebra = UltraDES.MaxPlus;

var load = new Transition("load");
var unload = new Transition("unload");
var line = TimedEventGraph.FromArcs(new[]
{
    (load, unload, 3.0, 0u),
    (unload, load, 1.0, 1u)
});
var places = line.Arcs.Select(a => new Algebra.TegPlace(
    a.Via.ToString(), a.From.ToString(), a.To.ToString(),
    a.HoldingTime + line.FiringTime(a.From), checked((int)a.Tokens)));
var model = new Algebra.TimedEventGraph(line.Transitions.Select(t => t.ToString()), places);
if (model.IsLive)
{
    double period = model.CycleTime().Value;
    Console.WriteLine($"Cycle time: {period}");
    if (period > 0) Console.WriteLine($"Cycles per time unit: {1 / period}");
}
```

One token travels around a loop with total delay four, so the period is four and the rate is 0.25. A token count is a shift in the firing index, not a duration. For externally driven lines, distinguish input names from internal transition names in the algebraic model.

### Route jobs with immediate transitions

A generalized stochastic Petri net (GSPN) combines exponential waiting times with zero-time choices. Configure each transition exactly once.

| Configuration | Effect |
|---|---|
| `WithTimedTransition(t, rate)` | An enabled single server fires at rate $\lambda$; its mean waiting time in isolation is $1/\lambda$. A function of the marking can supply the rate. |
| `infiniteServer: true` | Multiply the base rate by the enabling degree, the number of independent input bundles available. |
| `WithImmediateTransition(t, weight, priority)` | Immediate choices preempt timed firings. Only the highest enabled priority competes; weights within it are normalized. Both weight and priority must be positive. |

An inspection finishes at rate two per hour. Three quarters of jobs go straight back to work; one quarter need rework at rate one per hour.

```csharp
using System;
using UltraDES.PetriNets;
using UltraDES.PetriNets.Stochastic;

var b = new PetriNetBuilder("Inspection")
    .Place("work").Place("choice").Place("rework", out var rework)
    .Arc("work", "inspect").Arc("inspect", "choice")
    .Arc("choice", "pass").Arc("pass", "work")
    .Arc("choice", "reject").Arc("reject", "rework")
    .Arc("rework", "fix").Arc("fix", "work");
var t = b.Transitions;
var model = new GeneralizedStochasticPetriNet(b.Build())
    .WithTimedTransition(t["inspect"], rate: 2)
    .WithTimedTransition(t["fix"], rate: 1)
    .WithImmediateTransition(t["pass"], weight: 3, priority: 1)
    .WithImmediateTransition(t["reject"], weight: 1, priority: 1);
var options = new GspnSolverOptions { Method = GspnSolverMethod.Auto, DirectThreshold = 100 };
var solution = model.Solve(b.CreateMarking(("work", 1)), maxMarkings: 1000, options: options);
ContinuousTimeMarkovChain chain = solution.Chain;
Console.WriteLine($"Tangible: {chain.StateCount}, vanishing: {solution.VanishingMarkings.Count}");
foreach (var pair in solution.SteadyState)
    Console.WriteLine($"{pair.Key}: {pair.Value:F4}");
Console.WriteLine($"In rework: {solution.ProbabilityThat(m => m[rework] > 0):P2}");
Console.WriteLine($"Rejects/hour: {solution.Throughput(t["reject"]):F4}");
Console.WriteLine($"Fixes/hour: {solution.Throughput(t["fix"]):F4}");
```

The choice marking is **vanishing**: the token spends no time there. Work and rework are **tangible**. The effective rate from work to rework is $2\times 1/4=0.5$. Rework occupies one third of the time, and both rejection and repair average one third of a firing per hour. A zero residence probability does not imply zero throughput.

### Follow a population over time

Two independent units start healthy. Each can fail at rate one and recover at rate three. Infinite-server semantics make the initial failure rate two. The repair rate rises as more units fail.

```csharp
using System;
using UltraDES.PetriNets;
using UltraDES.PetriNets.Stochastic;

var b = new PetriNetBuilder("Fleet")
    .Place("up", out var up).Place("down", out var down)
    .Arc("up", "fail").Arc("fail", "down")
    .Arc("down", "repair").Arc("repair", "up");
var fail = b.GetTransition("fail");
var model = new GeneralizedStochasticPetriNet(b.Build())
    .WithTimedTransition(fail, 1, infiniteServer: true)
    .WithTimedTransition(b.GetTransition("repair"), 3, infiniteServer: true);
var m0 = Marking.Of((up, 2));
var options = new GspnTransientOptions { Tolerance = 1e-12 };
var samples = model.SolveTransientSeries(m0, new[] { 0.0, 0.5, 1.0, 5.0 }, options);
foreach (GspnTransientResult s in samples)
    Console.WriteLine($"t={s.Time}: down={s.ExpectedTokensByPlace[down]:F3}, " +
        $"unit-hours lost={s.CumulativeExpectedTokensByPlace[down]:F3}, " +
        $"failures/hour={s.ExpectedTransitionThroughput[fail]:F3}");
```

The expected number down approaches 0.5. The cumulative measure keeps growing because it integrates downtime from zero to the requested horizon. `ExpectedTransitionThroughput` is a rate at the horizon, not a cumulative count. It includes immediate cascades caused by timed firings but excludes an initial burst of immediate firings.

### Solve a continuous-time Markov chain directly

If you already have a generator matrix $Q$, provide the markings in row order. Here the first state earns one unit per hour and the second earns nothing. The cumulative reward is expected uptime.

```csharp
using System;
using UltraDES.PetriNets;
using UltraDES.PetriNets.Stochastic;

var up = new Place("up");
var down = new Place("down");
var states = new[] { Marking.Of((up, 1)), Marking.Of((down, 1)) };
var chain = new ContinuousTimeMarkovChain(states, new double[,] { { -1, 1 }, { 3, -3 } });
var snapshot = chain.SolveTransient(1.0, new[] { 1.0, 0.0 });
var income = new[] { 1.0, 0.0 };
Console.WriteLine($"Up at one hour: {snapshot.ExpectedReward(income):F4}");
Console.WriteLine($"Hours up: {snapshot.ExpectedCumulativeReward(income):F4}");
Console.WriteLine($"Truncation bound: {snapshot.ErrorBound:E2}");
```

Off-diagonal entries are nonnegative rates; each diagonal makes its row sum to zero. `StateProbabilities` sums to one and `CumulativeSojournTimes` sums to the elapsed time, up to numerical error. The initial distribution defaults to all mass on the first state. When reusing a solved chain, use `TryGetStateIndex` to locate a tangible starting marking.

## How the Techniques Work

### State classes group continuous delays

The Berthomieu–Diaz construction represents many firing dates by a difference-bound matrix. Entry $(i,j)$ bounds $\theta_i-\theta_j$ from above. Clock zero is the reference, so for the first enabled transition the remaining interval is `[-Domain[0,1], Domain[1,0]]`. Constraints between transitions preserve information that independent intervals would lose.

For a candidate firing, require it to occur no later than its competitors. Advance time, remove disabled clocks, retain residual constraints for persistent transitions and initialize newly enabled clocks. Floyd–Warshall closure makes equivalent domains comparable and costs cubic time in the matrix dimension. More concurrency means larger matrices; more distinct domains mean more classes.

### Synchronization becomes max-plus arithmetic

For a place from transition $i$ to $j$ with $m$ initial tokens, holding time $h$ and upstream duration $d_i$, the earliest schedule must satisfy $x_j(k)\ge x_i(k-m)+d_i+h$. Take the maximum over all inputs because the last required token determines readiness. In a live closed graph the limiting cycle time is the largest cycle delay divided by its token count, evaluated over cycles. A token-free directed cycle can prevent startup.

### Reduce and solve a stochastic net

1. Explore the underlying net. The steady-state `maxMarkings` budget includes vanishing markings, not just the final chain.
2. The internal `GspnVanishingElimination` resolves immediate choices, including those at time zero. `GspnTransientFlow` routes probability through transient components and accounts for repeated visits. A reachable closed loop of immediate firings with no escape is a timeless trap and prevents a solution.
3. Build a continuous-time Markov chain (CTMC) over tangible markings. The internal `GspnSparseMatrix` uses compressed sparse rows (CSR), storing row offsets and nonzero entries. Storage scales with states plus nonzeros. Use `Rate(i, j)` and `ExitRate(i)` for individual queries; `Generator` materializes a dense square matrix.
4. For steady state, the internal `GspnSteadyStateSolver` solves $\pi Q=0$ with probabilities summing to one in each terminal communicating class. Absorption probabilities from the initial distribution weight the classes. `Auto` selects direct elimination for classes up to `DirectThreshold` and iterative uniformization above it. `Direct` and `Iterative` force a method. Iteration saves space on large sparse problems but may converge slowly.
5. For a finite horizon, `GspnTransientSolver` uses uniformization: choose a rate $\nu$ at least as large as every exit rate, form $P=I+Q/\nu$ for positive $\nu$, and weight successive steps by Poisson probabilities with mean $\nu t$. Longer horizons or high exit rates require more terms. `GspnTransientOptions` controls tolerance and the iteration budget.

## Practical Tips & Common Pitfalls

- Check `IsTruncated` before treating a missing state or sequence as impossible. A witness records firing order, not exact delays.
- Keep time units consistent. A mean repair time of 20 minutes means a rate of **3 per hour**, not 20 per hour. A firing interval does not specify a probability distribution.
- A mean token count equals an occupancy probability only for a place holding at most one token. For a larger buffer use `ProbabilityThat` to ask whether it is occupied.
- Configure a positive finite rate at each enabled marking. Avoid multiplying a marking-dependent rate by the number of servers twice.
- Import both `UltraDES.PetriNets` and `UltraDES.PetriNets.Stochastic` for transient GSPN examples. The extension methods and the stochastic model live in different namespaces.

## References

- P. Merlin and D. Farber (1976). “Recoverability of Communication Protocols: Implications of a Theoretical Study.” *IEEE Transactions on Communications* 24(9), 1036–1043.
- B. Berthomieu and M. Diaz (1991). “Modeling and Verification of Time Dependent Systems Using Time Petri Nets.” *IEEE Transactions on Software Engineering* 17(3), 259–273.
- F. Baccelli, G. Cohen, G. J. Olsder and J.-P. Quadrat (1992). *Synchronization and Linearity: An Algebra for Discrete Event Systems*. Wiley.
- M. Ajmone Marsan, G. Balbo, G. Conte, S. Donatelli and G. Franceschinis (1995). *Modelling with Generalized Stochastic Petri Nets*. Wiley.
- A. Jensen (1953). “Markoff chains as an aid in the study of Markoff processes.” *Skandinavisk Aktuarietidskrift* 36, 87–91.

See [References](References.md) for further reading.

## See Also

- [Petri Nets](Petri-Nets.md)
- [Max-Plus Algebra](Max-Plus-Algebra.md)
- [Extended Finite Automata and Timed DES](Extended-Finite-Automata-and-Timed-DES.md)
- [Common Interfaces, Pipe Operators and Conversions](Common-Interfaces-Pipe-Operators-and-Conversions.md)
