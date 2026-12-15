# Petri nets

Petri-net types are in `UltraDES.PetriNets`. Since `UltraDES` also defines a `Transition`, aliases avoid ambiguity.

## Construction

```csharp
using UltraDES.PetriNets;
using PNMarking = UltraDES.PetriNets.Marking;
using PNTransition = UltraDES.PetriNets.Transition;

var free = new Place("free");
var busy = new Place("busy");
var enter = new PNTransition("enter");
var leave = new PNTransition("leave");

var net = new PetriNet(new (Node, Node, uint)[]
{
    (free, enter, 1), (enter, busy, 1),
    (busy, leave, 1), (leave, free, 1)
}, "Resource");

var m0 = new PNMarking(new[] { (free, 1u), (busy, 0u) });
```

Each tuple is an `(origin, destination, weight)` arc. Constructors also accept `Arc` objects, unweighted node pairs (weight 1), or separate input/output arc lists.

## Enabling and firing

```csharp
var enabled = net.EnabledTransitions(m0).ToArray();
var m1 = net.Fire(m0, enter);
var final = net.Fire(m0, new[] { enter, leave });
```

`EnabledTransitions` checks which transitions have enough input tokens. `Fire` consumes tokens from input places and adds tokens to output places, returning a new marking. `Marking.Update` also returns a new marking. A `null` token value represents `ω` in coverability analysis; the marking indexer returns zero for an absent place.

## Structure and analysis

```csharp
uint weight = net.Weight(free, enter);
var inputs = net.Inputs(enter);
var outputs = net.Outputs(enter);
bool siphon = net.IsSiphon(new[] { free, busy });
bool trap = net.IsTrap(new[] { free, busy });
var matrix = net.IncidenceMatrix(out var placeIndex, out var transitionIndex);
```

- `Weight`, `Input`, and `Output` query arc weights;
- `Inputs` and `Outputs` enumerate adjacent nodes;
- `IsSiphon` checks whether every transition adding tokens to the place set also consumes from it;
- `IsTrap` checks whether every transition consuming from the set also adds to it;
- `IncidenceMatrix` calculates token change per place/transition and returns index maps;
- the `+` operator combines two nets.

## State-space analysis and drawing

```csharp
var coverability = net.CoverabilityGraph(m0);
var tree = net.ReachabilityTree(m0);
net.ShowPetriNet("Resource", m0);
coverability.ShowGraph("Coverability");
```

`CoverabilityTree` explores firing sequences and introduces `ω` when token growth is unbounded. `CoverabilityGraph` merges equivalent coverability markings. `ReachabilityTree` returns the edges of the (finite) reachability tree for a bounded net and `null` when the coverability tree contains `ω` (unbounded net). `Fire` throws `InvalidOperationException` when the transition is not enabled; the `+` operator keeps arc weights and throws if the same arc has different weights in the two nets. `ToDotCode` and `ShowPetriNet` export or display the net.

## Structural analysis

```csharp
var inc = net.Incidence();                     // Pre, Post, C = Post − Pre with stable place/transition order
var pInv = net.PlaceInvariants();              // minimal-support semipositive P-invariants (y ≥ 0, yᵀC = 0)
var tInv = net.TransitionInvariants();         // T-invariants (x ≥ 0, Cx = 0)
int weighted = pInv[0].Evaluate(m0);           // constant on every reachable marking
bool conservative = net.IsConservative();      // also IsConsistent, IsStructurallyBounded, IsRepetitive
var siphons = net.MinimalSiphons();            // and MinimalTraps(), EmptySiphons(m), IsCommonerSatisfied(m)
var se = net.SatisfiesStateEquation(m0, target); // ∃x ∈ ℕ^T: target = m0 + C·x ?
NetClass cls = net.Classify();                 // Ordinary, Pure, StateMachine, MarkedGraph, FreeChoice, ...
```

- Invariants come from the Farkas algorithm of Martínez and Silva (1982), with minimal-support pruning (Colom and Silva 1991).
  - The arithmetic uses `long` and falls back to `BigInteger`.
  - `maxRows` limits the intermediate matrix.
- `IsStructurallyBounded` and `IsRepetitive` are decided by an exact rational simplex.
- `SatisfiesStateEquation` uses an exact branch-and-bound ILP. The library has no external solver dependency.
  - A feasible result is only a necessary condition for reachability (Murata 1989, §VI-B). An infeasible result proves the target unreachable.
  - `IsConclusive` is false when the node limit was hit.
- Minimal siphons follow the place-constraint enumeration of Cordone, Ferrarini and Piroddi (2005). Traps are the siphons of the reversed net.
- For a live free-choice net, the Commoner condition (every siphon contains a marked trap) is equivalent to liveness (Desel and Esparza 1995).

## Behavioural analysis

```csharp
var rg = net.ReachabilityGraph(m0);            // finite nets; StateSpaceLimitExceededException above maxMarkings
var mcg = net.MinimalCoverabilityGraph(m0);    // minimal coverability set (antichain of ω-markings) with edges
bool bounded = net.IsBounded(m0);              // Bound(m0), Bound(m0, p) (null = unbounded), IsKBounded, IsSafe
LivenessLevel l = net.Liveness(m0, t);         // L0Dead, L1, L2, L3, L4Live or Unknown
bool? live = net.IsLive(m0);                   // null when undecided (unbounded net)
var dead = net.Deadlocks(m0);                  // IsDeadlockFree, IsReversible, HomeMarkings / TryHomeMarkings
```

- The minimal coverability set uses Karp–Miller with pruning, as in Reynier and Servais (2011/2013). Finkel's original minimal coverability tree (1991) is known to be incomplete. The existing `CoverabilityTree` and `CoverabilityGraph` (Karp and Miller 1969) are unchanged.
- Liveness levels follow Murata (1989, §IV-C) and are computed on the strongly connected components of the reachability graph:
  - L4: every terminal SCC fires the transition;
  - L3: some SCC fires it on an internal edge (on a finite graph L2 is the same as L3);
  - L1: some edge fires it.
- On an unbounded net the result is `Unknown`, except that `L0Dead` is certain when no coverability edge carries the transition.

## Extended arcs and capacities

```csharp
var ext = new ExtendedPetriNet(net,
    inhibitorArcs: new[] { new InhibitorArc(p, t, 1) },   // t enabled only while M(p) < 1
    resetArcs: new[] { new ResetArc(t, q) },              // firing t empties q
    capacities: new Dictionary<Place, uint> { [p] = 2 }); // strict firing rule
var after = ext.Fire(m0, t);                              // also EnabledTransitions, TryFire, Reachable
var bounded = net.WithComplementaryPlaces(capacities, m0, out var m0c); // complementary-place transformation
```

`ExtendedPetriNet` wraps a `PetriNet` instead of deriving from it, so the semantics of the original net never changes.
- With inhibitor arcs the model is Turing-powerful (Agerwala 1974), so only bounded explicit exploration is offered.
- With reset arcs, coverability-based analysis is generally undecidable (Dufourd, Finkel and Schnoebelen 1998).
- The complementary-place transformation is valid for pure nets under the strict firing rule (Murata 1989; Peterson 1981).

## Labelled Petri nets and automata

```csharp
var labelled = new LabeledPetriNet(net,
    new Dictionary<PetriNets.Transition, AbstractEvent> { [put] = putEvent, [get] = getEvent },
    m0, finalMarkings: null);                  // null: every reachable marking is final (prefix-closed language)
DeterministicFiniteAutomaton dfa = labelled.ToDeterministicFiniteAutomaton();
var back = dfa.ToPetriNet();                   // state-machine net with one token in the initial state's place
```

- Transitions without a label are silent (ε).
- Two transitions may share a label, which makes the net nondeterministic. In that case the conversion goes through `ToNondeterministicFiniteAutomaton` and `Determinize`.
- Controllability and observability come from the events, so the resulting DFA can go straight into the supervisory-control routines.

## Supervision by place invariants (GMEC)

```csharp
var gmec = new Gmec(new Dictionary<Place, int> { [cs1] = 1, [idle2] = 1 }, 1);   // M(cs1) + M(idle2) ≤ 1
MonitorResult controlled = net.AddMonitors(m0, gmec);   // Net, InitialMarking, MonitorPlaces
bool admissible = controlled.IsAdmissible(uncontrollable: new[] { exit1 });
```

- One monitor place is added per constraint, with incidence `Dc = −L·C` and initial marking `b − L·M0`. This follows Yamalidou, Moody, Lemmon and Antsaklis (1996) and Moody and Antsaklis (1998).
- The monitor is maximally permissive when it is admissible, that is, when it never disables an uncontrollable transition and never observes an unobservable one.
- `MakeAdmissible` turns a non-admissible constraint into an admissible one (see below).
- Self-loops of the plant are invisible to `C`, so the method assumes a pure net.

### Admissible constraints

```csharp
var uncontrollable = new[] { t2, t3 };
AdmissibleGmecResult r = net.MakeAdmissible(m0, gmec, uncontrollable);   // optional: unobservable, maxNodes
if (r.IsFound)
{
    Gmec admissible = r.AdmissibleConstraint!;   // L' = R1 + R2·L, b' = R2·(b + 1) − 1
    MonitorResult supervised = r.Supervise();    // monitors for the transformed constraint
}
MonitorResult all = net.AddAdmissibleMonitors(m0, uncontrollable, unobservable: null, gmec1, gmec2);
```

- This follows Moody and Antsaklis (2000) and Iordache and Antsaklis (2006, ch. 4). The method looks for an integer `R1 ≥ 0` and `R2 ≥ 1` such that `L'·C_uc ≤ 0`, `L'·C_uo = 0` and `L'·M0 ≤ b'`. Every marking that satisfies the transformed constraint also satisfies the original one.
- The search uses the built-in exact ILP. `IsFound = false` with `IsConclusive = true` means that no transformation of this form exists; `IsConclusive = false` means that the node budget ran out.
- The result is admissible but not maximally permissive in general.

## Fault diagnosis with basis markings

```csharp
using UltraDES.PetriNets.Diagnosis;

var labelled = new LabeledPetriNet(net, labels, m0);   // unlabelled transitions are unobservable
var diagnoser = new BasisMarkingDiagnoser(labelled,
    new Dictionary<string, IReadOnlyCollection<Transition>> { ["F1"] = new[] { fault1 } });
DiagnosisState state = diagnoser.Diagnose(new[] { a, b })["F1"];   // NoFault, FaultPossible, FaultUncertain, FaultCertain
var observer = diagnoser.CreateObserver();                       // online: observer.Observe(e); observer.Diagnose()
var brg = diagnoser.BuildBasisReachabilityGraph();               // bounded nets only
```

- This is the method of Cabasino, Giua and Seatzu (2010). Only basis markings and the minimal explanations of unobservable transitions are kept, so the full reachability set is never enumerated.
- The diagnosis states 0 to 3 follow Definition 4.1 of the paper, for each fault class.
- The unobservable subnet must be acyclic; the constructor checks this.

## Deadlock prevention for S³PR nets

```csharp
var s3pr = new S3prNet(net, idlePlaces, operationPlaces, resourcePlaces, m0);   // validates the S³PR structure
var siphons = s3pr.StrictMinimalSiphons();
S3prPreventionResult result = s3pr.PreventDeadlocks(verifyLiveness: true);
// result.ControlledNet, result.InitialMarking, result.MonitorPlaces, result.Constraints, result.IsLive
```

- This is the policy of Ezpeleta, Colom and Martínez (1995). Each strict minimal siphon `S` gets one monitor that enforces `M([S]) ≤ M0(S) − 1`, where `[S]` is its complementary set, so no siphon can ever be emptied. For S³PR nets the controlled net is live.
- `net.PreventS3prDeadlocks(...)` is a shortcut for the same steps.
- The policy is not maximally permissive in general.

## Stochastic Petri nets (SPN and GSPN)

```csharp
using UltraDES.PetriNets.Stochastic;

var gspn = new GeneralizedStochasticPetriNet(net)
    .WithTimedTransition(fail, rate: 1.0)
    .WithTimedTransition(repair, rate: 3.0)
    .WithImmediateTransition(choose, weight: 2.0, priority: 1);
GspnSolution s = gspn.Solve(m0);
double up = s.MeanTokens(upPlace);           // also Probability(m), Throughput(t), ProbabilityThat(m => ...)
ContinuousTimeMarkovChain ctmc = s.Chain;    // generator over the tangible markings
```

- This follows Molloy (1982) and Ajmone Marsan, Balbo, Conte, Donatelli and Franceschinis (1995). Vanishing markings are removed exactly, and the steady state solves `πQ = 0`, `Σπ = 1`. Small chains use Gaussian elimination and large chains use power iteration on the uniformised chain.
- Timed transitions may have constant, infinite-server or marking-dependent rates. Immediate transitions have weights and priorities.
- For a reducible chain the result is the limiting distribution from `M0`. A cycle of immediate transitions with no exit (a timeless trap) throws an exception. The net must be bounded.

## Timed event graphs

```csharp
var teg = new TimedEventGraph(net, m0, holdingTimes: new Dictionary<Place, double> { [p1] = 3, [p2] = 1 });
foreach (var arc in teg.Arcs) { /* arc.From, arc.To, arc.Via, arc.HoldingTime, arc.Tokens */ }
```

`TimedEventGraph` is a data model only. It validates that the net is a marked graph and exposes the transition-to-transition arcs, each with its holding time and initial tokens. This is the information needed to write the max-plus recursion `x(k) = ⊕_j A_j ⊗ x(k−j) ⊕ B ⊗ u(k)` (Baccelli, Cohen, Olsder and Quadrat 1992, ch. 2). Max-plus algebra itself lives in a separate project.

See also [Pipe operators and common interfaces](Pipe-operators-and-common-interfaces.md) for `net.Start(m0) | t1 | t2` and the generic algorithms.
