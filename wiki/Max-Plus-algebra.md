# Max-plus algebra (UltraDES.MaxPlus)

`UltraDES.MaxPlus` is a separate NuGet package in the UltraDES repository. It depends on the core `UltraDES` package and targets **netstandard2.1** and **net8.0**. Its version follows the core package; the first release is 3.1.0, together with UltraDES 3.1.0.

    dotnet add package UltraDES.MaxPlus

Max-plus algebra (also called tropical algebra) is the semiring ℝmax = (ℝ ∪ {−∞}, ⊕, ⊗) with a ⊕ b = max(a, b) and a ⊗ b = a + b. The zero is ε = −∞ and the unit is e = 0. Timed discrete-event systems with synchronisation but no choice, such as timed event graphs, manufacturing lines and railway timetables, are *linear* in this algebra (Baccelli et al. 1992; Heidergott et al. 2006).

All public types live in the namespace `UltraDES.MaxPlus`.

## Conventions

- **Carrier.** Values are `double`. `double.NegativeInfinity` is ε, 0 is e, and `double.PositiveInfinity` is the top element ⊤, which only appears as the result of residuation. ε ⊗ ⊤ = ε (the complete-dioid convention). Equality is exact. Use `ApproximatelyEquals` with a tolerance (default `MaxPlusTolerance.Default = 1e-9`) for computed values.
- **Precedence graph (Baccelli convention).** A finite entry `A[i, j]` is an arc **j → i** with weight `A[i, j]`, because `x_i(k+1)` depends on `x_j(k)` in `x(k+1) = A ⊗ x(k)`. Butkovič (2010) uses the transposed convention i → j.
- **Indices** are 0-based.

## Scalars

```csharp
MaxPlus a = 3, b = 5;
var s = a + b;               // ⊕: 5
var p = a * b;               // ⊗: 8
var z = MaxPlus.Epsilon * a; // ε
var r = b / a;               // residual: 2
Console.WriteLine(MaxPlus.E);          // "e"
var parsed = MaxPlus.Parse("ε");       // also "eps", "-inf", "e", "top", numbers

MinPlus m = 3;               // dual semiring: ⊕ = min, ε = +∞
```

`MaxPlus` and `MinPlus` are `readonly record struct`s. On net8.0 they implement the generic math operator interfaces (`IAdditionOperators`, `IMultiplyOperators`, the identity interfaces), `IParsable`/`ISpanParsable`, `ISpanFormattable` and `ISemiring<T>`, so generic code can be written once for both:

```csharp
static T Dot<T>(T a, T b, T c, T d) where T : ISemiring<T> => a * b + c * d;
```

## Matrices and vectors

`MaxPlusMatrix` and `MaxPlusVector` are immutable. `+` is ⊕, `*` is ⊗ (matrix–matrix, matrix–vector, scalar) and `^` is the max-plus power.

```csharp
var A = MaxPlusMatrix.Parse("[3 7; 2 4]");
MaxPlusVector x0 = [0, 0];      // collection expression
var x1 = A * x0;                // [7, 4]
var A3 = A ^ 3;
var (rows, cols) = A;           // deconstruction
var B = A.With(0, 1, MaxPlus.Epsilon).Transpose();
var I = MaxPlusMatrix.Identity(2);
```

Both `MaxPlusVector v = [7, 4];` and `new MaxPlusVector([7, 4])` work (also with C# 12). Build a vector from raw `double` carrier values with `MaxPlusVector.FromValues(...)`, which accepts an array, a span or any `IEnumerable<double>`:

```csharp
var v = MaxPlusVector.FromValues(1.5, double.NegativeInfinity);   // [1.5, ε]
var w = MaxPlusVector.FromValues(samples.Select(s => s.Time));
```

## Min-plus and generic matrices

`MinPlusMatrix` mirrors `MaxPlusMatrix` in the min-plus semiring (⊕ = min, ⊗ = +, ε = +∞). Its `Star()` is the all-pairs shortest-path closure (Floyd–Warshall); it throws `InvalidOperationException` on a negative circuit, and `TryStar` reports it instead. The explicit conversions `(MinPlusMatrix)A` and `(MaxPlusMatrix)B` apply the duality x ↦ −x entrywise. They do not transpose.

```csharp
var D = MinPlusMatrix.Parse("[e 4 ε; ε e 1; 2 ε e]");
var shortest = D.Star();
```

On net8.0, `SemiringMatrix<T> where T : ISemiring<T>` is a generic dense matrix for any semiring scalar (for example `SemiringMatrix<MaxPlus>` and `SemiringMatrix<MinPlus>`), with `SemiringMatrix.FromMaxPlus`, `FromMinPlus`, `ToMaxPlus` and `ToMinPlus` to convert. The specialised classes are faster; use the generic one for new semirings.

## Kleene star, linear equations and residuation

```csharp
var S = A.Star();          // A* = E ⊕ A ⊕ A² ⊕ … ; throws if a circuit has positive weight (TryStar)
var P = A.Plus();          // A+ = A ⊗ A*
var x = MaxPlusMatrix.SolveFixedPoint(A, b);  // least solution of x = A x ⊕ b, i.e. A* b (needs every circuit ≤ 0)

var X  = A.LeftDivide(B);           // A \ B: greatest X with A ⊗ X ≤ B
var Y  = A.RightDivide(B);          // B / A: greatest Y with Y ⊗ A ≤ B (the receiver is the divisor)
var xs = A.GreatestSubsolution(b);  // A \ b
if (A.TrySolveExactly(b, out var sol)) { /* A ⊗ sol = b */ }
```

## Spectral theory

```csharp
var A = MaxPlusMatrix.Parse("[3 7; 2 4]");
Spectral.IsIrreducible(A);               // true
var λ = Spectral.KarpEigenvalue(A);      // 4.5 (circuit 1→2→1: (7 + 2) / 2)
var h = Spectral.Howard(A);              // HowardResult(CycleTime, Bias, Policy, Iterations)
var χ = Spectral.CycleTimeVector(A);     // [4.5, 4.5]
var V = Spectral.Eigenvectors(A);        // one fundamental eigenvector per critical class (columns)
var G = Spectral.CriticalGraph(A);       // CriticalGraph(Nodes, Arcs, Components)
var c = Spectral.Cyclicity(A);           // 2
var t = Spectral.Transient(A);           // TransientResult(K0, Cyclicity, Lambda): A^(k+c) = λ^c A^k for k ≥ K0
var g = PrecedenceGraph.Of(A);           // arcs (From, To, Weight), SCCs

if (Spectral.Howard(A) is { CycleTime: var eta, Iterations: < 10 }) { /* … */ }
```

- **Karp (1978)** computes the maximum cycle mean of each strongly connected component in O(n·m). For a reducible matrix it returns the largest one (the spectral radius) and ε if there is no circuit.
- **Howard policy iteration** follows the multichain version of Cochet-Terrasson, Cohen, Gaubert, McGettrick and Quadrat (1998). It returns the cycle-time vector χ = lim x(k)/k, also for reducible matrices, together with a bias vector. Every row must have a finite entry. Howard is usually much faster than Karp, but has no polynomial worst-case bound, so both algorithms are kept and cross-checked in the tests.
- Eigenvectors, critical graph, cyclicity and transient follow Baccelli et al. (1992, Sections 3.7, Theorems 3.23, 3.101, 3.112), Heidergott et al. (2006, Chapters 2–3) and Butkovič (2010, Chapters 4 and 8). `Transient` requires an irreducible matrix and stops after `maxSteps` steps (default 10 000).

## Max-plus linear systems

`MaxPlusLinearSystem(A, B, C)` models `x(k+1) = A ⊗ x(k) ⊕ B ⊗ u(k)`, `y(k) = C ⊗ x(k)`.

```csharp
var sys = new MaxPlusLinearSystem(
    MaxPlusMatrix.Parse("[3 7; 2 4]"), MaxPlusMatrix.Parse("[1; ε]"), MaxPlusMatrix.Parse("[ε 0]"));
MaxPlusVector x0 = [0, 0];
MaxPlusVector u0 = [0], u1 = [10];
var trace = sys.Simulate(x0, [u0, u1]);      // (x(k), y(k)) for k = 0..2
var H = sys.ImpulseResponse(5);              // Markov parameters H_m = C A^m B
MaxPlusVector z1 = [20], z2 = [30];
var u = sys.JustInTimeInput([z1, z2]);       // latest inputs with y(k) ≤ z(k), x(0) = ε
var (a, b, c) = sys;
var cascade = sys.Series(other);             // also Parallel(other), Feedback(K)
```

`JustInTimeInput` uses the backward co-state recursion ξ(N) = C \ z(N), ξ(k) = (C \ z(k)) ∧ (A \ ξ(k+1)), u(k) = B \ ξ(k+1). Baccelli et al. (1992, Section 5.6) give it as the residuation of the input–output map. An input equal to ⊤ does not affect any constrained output.

## Timed event graphs

`TimedEventGraph` describes an event graph with plain string names, so a future Petri-net conversion only has to map each place with one pre- and one post-transition to a `TegPlace`.

```csharp
var teg = new TimedEventGraph(
    transitions: ["t1", "t2"],
    places: [new TegPlace("p12", From: "t1", To: "t2", HoldingTime: 3, InitialTokens: 0),
             new TegPlace("p21", From: "t2", To: "t1", HoldingTime: 2, InitialTokens: 1)],
    inputs: null, outputs: ["t2"]);

bool live = teg.IsLive;                // every circuit holds a token
var Am = teg.ImplicitMatrices();       // A_0, A_1, …: x(k) = ⊕_m A_m x(k − m) ⊕ …
var sys = teg.ToFirstOrderSystem();    // companion form, A_0 eliminated with A_0*
teg.CycleTime();                       // 5 = (3 + 2) / 1
```

The first-order system's state stacks `x(k), …, x(k − M + 1)`, followed by delayed inputs when the graph has input transitions. Its input at step k is u(k + 1), so the first n state components after k steps are the dates of the k-th firings.

## Heaps of pieces and heap automata

A heap model (Gaubert & Mairesse 1999) assigns each event a *piece* on a set of resource slots, with a lower contour `l` and an upper contour `u`. Stacking piece `a` on a heap with upper contour `x` gives `M(a) ⊗ x`, where `M(a)[r, s] = u(a, r) − l(a, s)` for `r, s` in the piece's slots, `M(a)[r, r] = e` for other slots, and ε elsewhere (Baccelli convention). The height of a word is the makespan of the corresponding schedule. `HeapPiece.Task(d, slots)` is a task that holds all its slots for `d` time units.

```csharp
var a = new Event("a", Controllability.Controllable);
var b = new Event("b", Controllability.Controllable);
var model = new HeapModel(["r1", "r2"], new Dictionary<AbstractEvent, HeapPiece>
{
    [a] = HeapPiece.Task(1, "r1"),
    [b] = HeapPiece.Task(2, "r1", "r2"),
});
model.Height([a, b]);                        // 3
var heaps = new HeapAutomaton(model);
heaps.WorstCaseHeights(G, maxLength: 10);    // max height over words of length k generated by the DFA G
heaps.WorstCaseGrowthRate(G);                // asymptotic worst-case height per event (Karp on the max-plus automaton)
heaps.BestCaseHeight(G, length: 6);          // exhaustive search, guarded by maxWords
```

`WorstCaseHeights` uses the max-plus automaton recursion over (state, slot) vectors (Gaubert 1995), so its cost is linear in the length; it does not enumerate words. `AutomatonMatrix` exposes the underlying matrix and its index.

## Benchmark: Karp vs Howard

The benchmark ran `MaxPlusBenchmark` on random strongly connected matrices (a Hamiltonian circuit plus random arcs, three seeds per size) on a Google Colab VM: AMD EPYC 7B13, 24 vCPU, 47 GB, .NET 8 on a TPU v5e host. The V6E1 allocation timed out, so the V5E1 host was used. Integer and real weights in [−100, 1000) were tested. Karp and Howard returned the same eigenvalue in all 102 runs (relative difference below 1e-7).

| matrix | n | arcs | Howard (ms) | Howard iterations | Karp (ms) | Karp / Howard |
|---|---|---|---|---|---|---|
| sparse (≈5 arcs per node) | 1 000 | 4 988 | 5.6 | 9–17 | 20.5 | 3.7× |
| sparse | 8 000 | 39 989 | 259 | 13–15 | 2 760 | 10.6× |
| sparse | 32 000 | 159 986 | 4 060 | 19–33 | 46 108 | 11.4× |
| dense (≈ n/2 arcs per node) | 500 | 98 477 | 7.0 | 9–11 | 97 | 14× |
| dense | 1 500 | 886 090 | 69 | 13–16 | 2 298 | 34× |
| dense | 3 000 | 3 542 043 | 315 | 13–17 | 18 148 | 58× |

The values are medians of three seeds with integer weights; real weights give the same picture. Howard needed at most 35 iterations everywhere. On very sparse, very large matrices both algorithms also pay for the dense `n × n` storage of `MaxPlusMatrix` (building the adjacency lists costs `O(n²)`). A sparse matrix type would remove that cost.

## Not included yet

- Conversion from the core `PetriNet` to `TimedEventGraph`. It will be added after the Petri-net rework (`feature/petri-modern`) is merged.
- Sparse matrices and Graphviz export.
- Bindings in ultrades-python.

## References

- F. Baccelli, G. Cohen, G. J. Olsder and J.-P. Quadrat (1992). *Synchronization and Linearity: An Algebra for Discrete Event Systems*. Wiley.
- B. Heidergott, G. J. Olsder and J. van der Woude (2006). *Max Plus at Work*. Princeton University Press.
- R. M. Karp (1978). A characterization of the minimum cycle mean in a digraph. *Discrete Mathematics* 23(3), 309–311.
- J. Cochet-Terrasson, G. Cohen, S. Gaubert, M. McGettrick and J.-P. Quadrat (1998). Numerical computation of spectral elements in max-plus algebra. *IFAC Conference on System Structure and Control*.
- P. Butkovič (2010). *Max-linear Systems: Theory and Algorithms*. Springer.
- S. Gaubert (1995). Performance evaluation of (max,+) automata. *IEEE Transactions on Automatic Control* 40(12), 2014–2025.
- R. A. Cuninghame-Green (1979). *Minimax Algebra*. Springer.
- G. Cohen, P. Moller, J.-P. Quadrat and M. Viot (1989). Algebraic tools for the performance evaluation of discrete event systems. *Proceedings of the IEEE* 77(1), 39–58.
- S. Gaubert and J. Mairesse (1999). Modeling and analysis of timed Petri nets using heaps of pieces. *IEEE Transactions on Automatic Control* 44(4), 683–697.
