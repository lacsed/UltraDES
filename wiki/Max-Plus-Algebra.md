# Max-Plus Algebra

## Overview

Use **UltraDES.MaxPlus** when a task must wait for every prerequisite and each dependency adds a delay. Taking the latest arrival and adding a duration become the two operations of a linear model. This lets you simulate event dates, work backward from deadlines, and identify the circuit that limits throughput. Use min-plus instead when the earliest alternative wins.

## Quick Example

A packing station needs both the part and the packaging. The part is ready at time 4 and takes 3 units to arrive. Packaging is ready at time 8 and takes 1 unit. When can packing start?

```csharp
using System;
using UltraDES.MaxPlus;

var transport = new MaxPlusMatrix(new double[,] { { 3, 1 } });
var ready = MaxPlusVector.FromValues(4, 8);
var arrivals = transport * ready;
Console.WriteLine(arrivals[0]); // max(3 + 4, 1 + 8) = 9

var deadline = MaxPlusVector.FromValues(12);
var latest = transport.GreatestSubsolution(deadline);
Console.WriteLine($"{latest[0]}, {latest[1]}"); // 9, 11
```

Each example is a standalone .NET 8 console program. Install `UltraDES.MaxPlus` 3.1.2, which references `UltraDES`. Both packages also target .NET Standard 2.1; the generic math example requires .NET 8.

**Source build:** This checkout adds the two-sided solver, reducible spectrum, tropical permanent, weak CSR expansion and direct cycle ratios after the 3.1.2 package release. The examples run as written with NuGet. To run the additional algorithms, follow [Getting Started](Getting-Started.md) for project references and add `#define ULTRADES_SOURCE` as the first line of the example, before the imports. This is a local switch for these examples, not a library setting.

## Core Concepts & Usage Guide

### Read tropical arithmetic

| C# | Max-plus | Min-plus |
|---|---|---|
| `a + b` (⊕) | Maximum | Minimum |
| `a * b` (⊗) | Ordinary sum for finite values | Ordinary sum for finite values |
| `Epsilon` (ε) | −∞, no dependency | +∞, no route |
| `E` (e) | 0, no delay | 0, no cost |
| `Top` (⊤) | +∞ | −∞ |

Both additions are idempotent: a ⊕ a = a. Epsilon is the additive identity and absorbs multiplication. The unit e is the multiplicative identity. For finite inputs, scalar residuation `a / b` corresponds to subtraction.

```csharp
using System;
using UltraDES.MaxPlus;

MaxPlus a = 4;
MaxPlus b = 7;
MinPlus cost = 4;
MinPlus other = 7;
Console.WriteLine($"{a + b}, {a * b}, {b / a}"); // 7, 11, 3
Console.WriteLine(cost + other); // 4
Console.WriteLine(MaxPlus.Parse(MaxPlusFormat.EpsilonSymbol).IsEpsilon);
Console.WriteLine(MaxPlus.E.ToString("E", null)); // 0
Console.WriteLine(a.ApproximatelyEquals(4.0000000001, MaxPlusTolerance.Default));
```

`MaxPlusFormat` defines `EpsilonSymbol`, `UnitSymbol` and `TopSymbol`. Default formatting uses ε, e and ⊤. Use `Value` for ordinary arithmetic and `ApproximatelyEquals` for numerical comparisons (default tolerance 10⁻⁹). Assign operands to tropical types **before** computing: `MaxPlus x = 4 + 7` performs integer addition first.

### Build matrices and choose a semiring

Row i is a destination and column j a source. Entry A[i,j] gives the delay on j → i. `MaxPlusMatrix.Zero` fills with ε, whereas `Identity` puts e on the diagonal. `MaxPlusVector.Unit(n)` contains n zeros; `Basis(n, j)` has just one zero, at j. Use `With` to obtain a modified copy.

```csharp
using System;
using UltraDES.MaxPlus;

var costs = new MinPlusMatrix(new double[,] {
    { 0, double.PositiveInfinity, double.PositiveInfinity },
    { 2, 0, double.PositiveInfinity },
    { 9, 3, 0 }
});
Console.WriteLine(costs.Star()[2, 0]); // 5 via node 1
SemiringMatrix<MinPlus> generic = SemiringMatrix.FromMinPlus(costs);
Console.WriteLine(Square(generic).ToMinPlus()[2, 0]); // 5
var dual = (MaxPlusMatrix)costs;
Console.WriteLine((dual ^ 2)[2, 0]); // -5

static SemiringMatrix<T> Square<T>(SemiringMatrix<T> a) where T : ISemiring<T>
    => a * a;
```

`ISemiring<T>` supplies generic addition, multiplication, identities and `IsIdempotent`. `SemiringMatrix.FromMaxPlus` and `FromMinPlus` adapt specialized matrices without changing values. Casting between the two specialized types **negates** entries. The internal `TropicalProduct` kernel implements dense products, including a vectorized path on .NET 8.

### Close a precedence network

Suppose task 1 must wait three units after task 0, and task 2 another four. A direct constraint of five units is weaker than the indirect constraint of seven.

```csharp
using System;
using UltraDES.MaxPlus;

var a = MaxPlusMatrix.Zero(3, 3).With(1, 0, 3).With(2, 1, 4).With(2, 0, 5);
var release = MaxPlusVector.FromValues(2, 0, 0);
Console.WriteLine(a.Star()[2, 0]); // 7
Console.WriteLine(a.Plus()[0, 0]); // ε: no nonempty return walk
var dates = MaxPlusMatrix.SolveFixedPoint(a, release);
Console.WriteLine(dates[2]); // 9
var loop = a.With(0, 2, 1);
Console.WriteLine(loop.TryStar(out _)); // False: positive cycle
```

`Power(k)` or `^ k` considers exactly k arcs. Kleene plus considers positive lengths; star includes length zero. The least solution of x = A ⊗ x ⊕ b is A* ⊗ b when the closure exists. Use `TryStar`, `TryPlus` or `TrySolveFixedPoint` when failure is expected. Min-plus star has the dual obstruction: a negative cycle.

### Solve one-sided deadlines and two-sided constraints

| Call | Result |
|---|---|
| `a.LeftDivide(b)` | Greatest X with A ⊗ X ≤ B, sharing row counts between A and B |
| `a.RightDivide(b)` | Greatest X with X ⊗ A ≤ B, sharing column counts between A and B |
| `a.GreatestSubsolution(b)` | Vector version of left division |
| `a.TrySolveExactly(b, out x)` | Checks whether the principal vector attains every target |

```csharp
using System;
using UltraDES.MaxPlus;

var a = new MaxPlusMatrix(new double[,] { { 2 }, { 5 } });
var target = new MaxPlusMatrix(new double[,] { { 8 }, { 10 } });
Console.WriteLine(a.LeftDivide(target)[0, 0]); // min(8 - 2, 10 - 5) = 5
Console.WriteLine(a.Transpose().RightDivide(target.Transpose())[0, 0]); // 5
var b = target.Column(0);
var x = a.GreatestSubsolution(b);
Console.WriteLine((a * x)[0]); // 7, one unit early
Console.WriteLine(a.TrySolveExactly(b, out _)); // False
```

For A ⊗ x = B ⊗ x, both matrices must have the same shape. Here the first arrival takes two units longer, so the second input must start two units later. The package example verifies a candidate; the **source build** finds it with `TwoSidedTropicalSolver` extensions.

```csharp
using System;
using UltraDES.MaxPlus;
#if ULTRADES_SOURCE
using UltraDES.MaxPlus.Solvers;
#endif

var a = MaxPlusMatrix.Zero(1, 2).With(0, 0, 2);
var b = MaxPlusMatrix.Zero(1, 2).With(0, 1, 0);
var candidate = MaxPlusVector.FromValues(0, 2);
Console.WriteLine((a * candidate).ApproximatelyEquals(b * candidate)); // True
#if ULTRADES_SOURCE
var options = new TwoSidedSolverOptions(MaxIterations: 1000);
var result = a.SolveTwoSidedEquality(b, options);
if (result.Solution is { } x)
    Console.WriteLine(x[1].Value - x[0].Value); // 2
else if (result.IterationLimitReached)
    Console.WriteLine("No decision within the budget.");
else
    Console.WriteLine(result.InfeasibilityReason);

var c = MaxPlusVector.FromValues(1);
var d = MaxPlusVector.FromValues(2);
Console.WriteLine(a.SolveTwoSidedInequality(b).IsFeasible);
Console.WriteLine(a.SolveInhomogeneousEquality(b, c, d).IsFeasible);
Console.WriteLine(a.SolveInhomogeneousInequality(b, c, d).IsFeasible);
#endif
```

Inequality means left ≤ right. The inhomogeneous variants add c on the left and d on the right using ⊕. The solver seeks a **finite** vector, excluding the trivial all-ε answer. An iteration limit is not proof of infeasibility.

### Find the bottleneck and predict periodic behavior

Two alternating operations take 2 and 4 units. One circuit takes 6 units over two steps, so the long-run growth rate is 3 per step, not 6.

```csharp
using System;
using UltraDES.MaxPlus;

var a = MaxPlusMatrix.Zero(2, 2).With(1, 0, 2).With(0, 1, 4);
var graph = PrecedenceGraph.Of(a);
Console.WriteLine(graph.IsStronglyConnected); // True
Console.WriteLine(Spectral.KarpEigenvalue(a)); // 3
var policy = Spectral.Howard(a);
Console.WriteLine(policy.CycleTime[0]); // 3
Console.WriteLine(Spectral.CriticalGraph(a).Nodes.Count); // 2
var v = Spectral.Eigenvectors(a).Column(0);
var timing = Spectral.Transient(a);
Console.WriteLine((a * v).ApproximatelyEquals(timing.Lambda * v));
Console.WriteLine($"{timing.K0}, {Spectral.Cyclicity(a)}"); // 0, 2
Console.WriteLine(Spectral.Transient(a, MaxPlusVector.Unit(2)).K0);
#if ULTRADES_SOURCE
var csr = a.ComputeWeakCsr(maxTransient: 100);
Console.WriteLine(csr.PowerFast(1000000)[0, 0]); // 3000000
#else
Console.WriteLine(a.Power(1000000)[0, 0]); // 3000000
#endif
```

| Question | Tool |
|---|---|
| Is every vertex reachable from every other? | `Spectral.IsIrreducible` or `PrecedenceGraph.Of(a).StronglyConnectedComponents()` |
| What is the maximum average circuit weight? | `Spectral.KarpEigenvalue`; ε if acyclic |
| How does each coordinate grow? | `Spectral.Howard` returns `CycleTime`, `Bias`, `Policy` and `Iterations`. Every row needs a finite entry. |
| Which circuits attain the maximum? | `Spectral.CriticalGraph` gives their combined nodes, arcs and components |
| When does the pattern repeat up to a shift? | `Spectral.Transient` for irreducible matrices, optionally with an initial vector; increase `maxSteps` if the search runs out |

**Source build:** `ComputeCyclicClasses()` partitions the critical components by phase. `ComputeWeakCsr()` stores the normalized critical contribution in factors `C`, `S`, `R` and precomputed `Residues`. `EvaluateCsrTerm(k)` evaluates that contribution for positive k. For the actual power use `PowerFast(k)`: it falls back to powering before the verified threshold `TCsr` or when no threshold was found. A null threshold can mean the search bound was too small.

### Separate independent rates from assignment weights

For this diagonal example, Howard gives the two growth rates and there are only two possible assignments. The **source build** also computes the full spectrum and solves the general assignment problem.

```csharp
using System;
using UltraDES.MaxPlus;

var a = MaxPlusMatrix.Zero(2, 2).With(0, 0, 2).With(1, 1, 5);
Console.WriteLine(Spectral.Howard(a).CycleTime);
Console.WriteLine(a[0, 0] * a[1, 1] + a[0, 1] * a[1, 0]); // 7
#if ULTRADES_SOURCE
var spectrum = ReducibleSpectrum.Analyze(a);
foreach (var space in spectrum.Eigenspaces)
    Console.WriteLine($"{space.Eigenvalue}: {space.Generators.Count} generator(s)");
var assignment = a.ComputeTropicalPermanent();
Console.WriteLine(assignment.Permanent); // 7
Console.WriteLine(assignment.IsStronglyNonsingular); // True
Console.WriteLine(string.Join(", ", assignment.OptimalPermutation)); // 0, 1
#endif
```

`ReducibleSpectrum` finds finite right eigenvalues and eigencone generators. A cyclic component contributes when no reachable component has a larger local cycle mean. The independent loops above contribute both 2 and 5. In contrast, `TropicalPermanent` selects one entry per row and column to maximize the **sum**. Check `HasFiniteMatching` before using the permutation; `AlternatePermutation` witnesses a tie.

### Schedule releases just in time

A machine needs three units between completions and two from release to completion. Deadlines of 8 and 10 mean the first completion must occur by 7 to leave room for the second.

```csharp
using System;
using UltraDES.MaxPlus;

var machine = new MaxPlusLinearSystem(
    new MaxPlusMatrix(new double[,] { { 3 } }),
    new MaxPlusMatrix(new double[,] { { 2 } }),
    MaxPlusMatrix.Identity(1));
var due = new[] { MaxPlusVector.FromValues(8), MaxPlusVector.FromValues(10) };
var releases = machine.JustInTimeInput(due);
var history = machine.Simulate(MaxPlusVector.Epsilon(1), releases);
for (int i = 0; i < releases.Count; i++)
    Console.WriteLine($"Release {releases[i][0]}, finish {history[i + 1].Y[0]}");
Console.WriteLine(machine.ImpulseResponse(2)[1][0, 0]); // 5
Console.WriteLine(machine.Series(machine).StateCount); // 2
Console.WriteLine(machine.Parallel(machine).OutputCount); // 1
Console.WriteLine(machine.Feedback(MaxPlusMatrix.Identity(1)).StateCount); // 1
```

`MaxPlusLinearSystem` implements x(k+1) = A ⊗ x(k) ⊕ B ⊗ u(k), y(k) = C ⊗ x(k). The simulation includes the initial pair at index 0. `JustInTimeInput` assumes x(0) = ε and uses the impulse responses Hₘ = C ⊗ Aᵐ ⊗ B to work backward from y(1) through y(N). Here the releases are 5 and 8. Use ⊤ for an unconstrained output bound. A returned ⊤ means that input has no binding deadline.

`Series` feeds the first output into the next update of the second system. `Parallel` shares inputs and takes the maximum of corresponding outputs. `Feedback` adds the constraint from K ⊗ y(k) to the external input.

### Model a timed event graph (TEG)

```csharp
using System;
using UltraDES.MaxPlus;
#if ULTRADES_SOURCE
using UltraDES.MaxPlus.Models;
#endif

var line = new TimedEventGraph(new[] { "load", "unload" }, new[] {
    new TegPlace("processing", "load", "unload", 4, 0),
    new TegPlace("return", "unload", "load", 2, 1)
}, outputs: new[] { "unload" });
Console.WriteLine(line.ImplicitMatrices()[0][1, 0]); // 4
if (line.IsLive)
{
    var system = line.ToFirstOrderSystem();
    Console.WriteLine(Spectral.KarpEigenvalue(system.A)); // 6
    Console.WriteLine(line.CycleTime()); // 6
}
#if ULTRADES_SOURCE
var ratio = line.ComputeMaximumCycleRatio();
Console.WriteLine(ratio.Ratio); // (4 + 2) / 1
foreach (int i in ratio.CriticalEdgeIndices)
    Console.WriteLine(line.Places[i].Name);
var graph = MaximumCycleRatio.Compute(2, new[] {
    new CycleRatioEdge(0, 1, 4, 0), new CycleRatioEdge(1, 0, 2, 1)
});
Console.WriteLine(graph.Ratio); // 6
#endif
```

A place with m initial tokens and holding time h contributes h + xⱼ(k−m) to the maximum defining xᵢ(k). `ImplicitMatrices()[m]` groups those internal constraints; `InputMatrices()[m]` does the same for external sources declared with `inputs`. `OutputMatrix()` selects observed transitions. The first-order conversion closes the zero-token dependencies with A₀* and stacks past values to represent larger delays.

Every circuit needs a token for liveness. In the **source build**, `CycleTimeDirect()` avoids building the augmented matrix. `MaximumCycleRatio` maximizes total weight divided by total transit time, here holding time per token. A positive-weight zero-transit circuit gives +∞; zero-transit circuits of nonpositive weight are ignored. Always check `IsLive` separately.

### Evaluate resource contention with heaps of pieces

```csharp
using System;
using System.Collections.Generic;
using UltraDES;
using UltraDES.MaxPlus;

var cut = new Event("cut", Controllability.Controllable);
var pack = new Event("pack", Controllability.Controllable);
var model = new HeapModel(new[] { "saw", "bench" },
    new Dictionary<AbstractEvent, HeapPiece> {
        [cut] = HeapPiece.Task(3, "saw"),
        [pack] = HeapPiece.Task(2, "bench")
    });
var word = new AbstractEvent[] { cut, pack };
Console.WriteLine(model.Height(word)); // 3: disjoint slots
Console.WriteLine(model.UpperContour(word)[1]); // 2
var q = new State("Ready", Marking.Marked);
var choices = new DeterministicFiniteAutomaton(new[] {
    new Transition(q, cut, q), new Transition(q, pack, q)
}, q, "Tasks");
var heap = new HeapAutomaton(model);
Console.WriteLine(heap.BestCaseHeight(choices, 2)); // 3
Console.WriteLine(heap.WorstCaseHeights(choices, 2)[2]); // 6
Console.WriteLine(heap.WorstCaseGrowthRate(choices)); // 3
```

`HeapModel` implements the heap-of-pieces construction. Each task waits for its occupied slots; shared slots serialize work. For uneven pieces supply lower and upper contours to `HeapPiece`. `Morphism` maps an event to a matrix and `WordMorphism` combines events. `HeapAutomaton.AutomatonMatrix` indexes reachable DFA states paired with slots. All generated paths count, regardless of marking. Worst-case heights use dynamic programming; best-case search enumerates words, with a default `maxWords` of 1,000,000.

## How the Techniques Work

- **Paths and closure.** A matrix product maximizes A[i,k] + B[k,j] over intermediate vertices k. Dense square multiplication takes O(n³). Binary powering needs O(log k) products for positive exponent k. Floyd–Warshall closure tries each intermediate vertex in turn in O(n³); a positive cycle makes repeated traversal unbounded.
- **Residuation.** Each finite A[i,j] forces xⱼ ≤ bᵢ − A[i,j]. Taking the minimum over i gives the latest feasible input. Two-sided iteration repeatedly tightens the vector by these bounds in one or both directions and verifies the original rows. A dense m-by-n iteration costs O(mn).
- **Spectral analysis.** Karp compares best walk weights at different lengths within strongly connected components, taking O(VE) for the graph calculation. The internal `WalkWeight` retains a low-order correction to reduce rounding loss. Howard evaluates a choice of predecessor per row and improves that policy until stable or the iteration budget runs out. The permanent instead uses a cubic Hungarian assignment algorithm.
- **Periodicity.** For an irreducible matrix with finite cycle mean λ, eventually A^(k+c) equals A^k shifted by cλ. Each critical component contributes the greatest common divisor of its cycle lengths; their least common multiple is c. A specific initial state may reach this regime sooner than the full matrix.

## Practical Tips & Common Pitfalls

- A newly allocated `double[,]` contains zeros, meaning immediate dependencies everywhere. Start sparse models with `MaxPlusMatrix.Zero` and set only real arcs.
- Use finite entries or ε for spectral and state-space matrices. Do not use ⊤ for a missing arc. NaN is invalid.
- Keep event counts and clock time separate. A cycle mean is time per step; a TEG cycle ratio divides by tokens, not by arcs.
- Qualify `UltraDES.MaxPlus.TimedEventGraph` if you also import `UltraDES.PetriNets`. The two models use different constructors and timing representations.

## References

- F. Baccelli, G. Cohen, G. J. Olsder and J.-P. Quadrat (1992). *Synchronization and Linearity: An Algebra for Discrete Event Systems*. Wiley.
- R. M. Karp (1978). “A Characterization of the Minimum Cycle Mean in a Digraph.” *Discrete Mathematics*, 23(3), 309–311. Negating weights exchanges minimum and maximum.
- P. Butkovič (2010). *Max-linear Systems: Theory and Algorithms*. Springer.
- B. Heidergott, G. J. Olsder and J. van der Woude (2006). *Max Plus at Work: Modeling and Analysis of Synchronized Systems*. Princeton University Press.
- See [References](References.md) for further reading.

## See Also

[Timed and Stochastic Petri Nets](Timed-and-Stochastic-Petri-Nets.md) · [Petri Nets](Petri-Nets.md) · [Automata Modeling](Automata-Modeling.md) · [Common Interfaces, Pipe Operators and Conversions](Common-Interfaces-Pipe-Operators-and-Conversions.md)
