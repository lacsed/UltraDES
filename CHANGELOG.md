# Changelog

All notable changes to the UltraDES library are documented in this file.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and version numbers follow [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

The package published on [nuget.org](https://www.nuget.org/packages/UltraDES) is `UltraDES`. The latest published version before 3.0.0 was **2.2.5.3** (11 August 2026); 3.0.0 was published on nuget.org on 6 December 2026. This repository historically used a four-part version (`2.2.5.3`); from 3.0.0 onwards the package uses a three-part SemVer version.

## [Unreleased]

### Added

- **Automatic NuGet publishing:** the `Publish NuGet packages` workflow (`.github/workflows/publish-nuget.yml`) publishes UltraDES and UltraDES.MaxPlus to nuget.org when a GitHub release is published, using NuGet Trusted Publishing (OIDC) instead of a stored API key. It can also be started manually with a release tag. Before building, it checks that the tag (without the leading `v`) matches the `<Version>` of both projects; it then builds, runs the tests, packs both packages, pushes the `.nupkg` and `.snupkg` files (skipping versions already on nuget.org) and attaches the packages and `SHA256SUMS.txt` to the GitHub release. The README describes the release steps in the "Releasing" section.

## [3.1.2] - 2026-12-16

Bug-fix release for UltraDES 3.1.1, with UltraDES.MaxPlus 3.1.2 kept aligned. The public API is unchanged.

### Fixed

- **Legacy binary files with BitArray on .NET 10:** loading a legacy BinaryFormatter file whose automaton stores transitions in BitArray instances (adjacency matrices with more than 64 events, as in the ev70 case) failed on .NET 10 with ArgumentException ("Object of type 'System.Int32[]' cannot be converted to type 'System.Byte[]'"), through both DeserializeAutomaton and DeserializeAutomatonLegacy.
  - Legacy files store BitArray in the .NET Framework layout (m_array as int[], m_length, _version). In .NET 10, BitArray moved to System.Private.CoreLib and stores its bits in a byte[] _array with an int _bitLength, and the safe legacy reader assigned the stored int[] to that field by name.
  - The reader now checks the type of the backing field. When it is a byte[], it converts the stored integers to bytes as the .NET 10 BitArray deserialization does, restores the length into _bitLength and keeps the stored version. Runtimes that still use the int[] layout are unaffected.
  - BitArray implements ISerializable since .NET 10, and the legacy writer wrote ISerializable records with full class metadata every time. It now reuses the metadata of the first instance with ClassWithId, as BinaryFormatter does, so a legacy file saved again on .NET 10 matches a BinaryFormatter save.

## [3.1.1] - unreleased

Bug-fix release for UltraDES 3.1.0, with UltraDES.MaxPlus 3.1.1 kept aligned. The public API is unchanged.

### Fixed

- **CIF round trip of EFA systems with variables:** EfaSystem.ToCifModel() wrote the initial value of every variable as a model-level additional initial predicate, and EfaSystem.FromCifModel rejected every additional initial predicate, so EfaSystem.FromCifModel(system.ToCifModel()) threw NotSupportedException ("Additional initial predicates are not supported.") for every system with variables.
  - ToCifModel now follows CIF elaboration: the initial value of a variable updated by exactly one automaton is conjoined to that automaton's initial predicate (loc = l0 and count = 0). Only unassigned variables and variables updated by several automata keep a "var = const" entry in AdditionalInitialPredicates.
  - FromCifModel now accepts additional initial predicates that are conjunctions of equalities of a discrete or location variable to a constant (v = c, c = v) and Boolean atoms (v, not v). Conflicting or out-of-domain values, disjunctions, inequalities, arithmetic and predicates over several variables still throw NotSupportedException, now with a message that names the unsupported predicate.
  - FromCifModel also creates variables that no automaton updates (previously dropped or failing with KeyNotFoundException), resolves shared variables consistently across automata, and restores EfaVariable.MarkedValues from single-variable additional marked predicates.
- **Legacy binary serialization on .NET 9 and later:** the obsolete SerializeAutomatonLegacy and DeserializeAutomatonLegacy called BinaryFormatter directly and threw PlatformNotSupportedException on .NET 9+ (and NotSupportedException on .NET 8 when EnableUnsafeBinaryFormatterSerialization is not enabled), for example when the net8.0 assembly is loaded on the .NET 9 runtime by pythonnet.
  - Where BinaryFormatter is available and enabled, both methods still call it, so the behavior is unchanged.
  - Otherwise DeserializeAutomatonLegacy falls back to the safe System.Formats.Nrbf reader already used by DeserializeAutomaton, and SerializeAutomatonLegacy falls back to an internal MS-NRBF writer that reproduces the BinaryFormatter output byte for byte (verified against BinaryFormatter in the same process and against fixtures written by BinaryFormatter on .NET 8). The safe reader also accepts empty dictionaries, which it previously rejected.
  - Files written by older UltraDES versions and by .NET 8 load through DeserializeAutomatonLegacy on .NET 9.
- **Legacy load, resave and re-read:** an automaton loaded from a legacy BinaryFormatter file by the safe reader (DeserializeAutomaton, or DeserializeAutomatonLegacy without BinaryFormatter) and then saved again with SerializeAutomatonLegacy could not be read back: the read failed with InvalidDataException ("malformed legacy (BinaryFormatter) payload", inner "Invalid value: 13").
  - The safe reader rebuilt List<T> by adding the used elements, so the backing array grew to the default capacity instead of keeping the capacity stored in the file. SortedList, Dictionary and BitArray also lost stored capacity or version information. The reader now restores the stored backing arrays, sizes, capacities and versions of these collections, and keeps distinct empty arrays distinct, so a loaded graph has the same internal state that BinaryFormatter restores. Resaving it reproduces a BinaryFormatter resave byte for byte, except for the System.Collections assembly version and the per-process hash codes of events and compound states.
  - The fallback writer, like BinaryFormatter, writes runs of consecutive null array slots as ObjectNullMultiple256 or ObjectNullMultiple records. System.Formats.Nrbf rejects these records inside jagged arrays such as bool[][] and AbstractState[][]. Before decoding, the safe reader now expands null-run records into single ObjectNull records with a structural MS-NRBF pass that bounds hostile null counts, so legacy files that contain such runs are read as well.

## [3.1.0] - 2026-12-15

Released together: `UltraDES` 3.1.0 and the new `UltraDES.MaxPlus` 3.1.0.

The public and protected API changes of the core are **additive only**. No existing signature was removed or changed. Some existing classes now implement extra interfaces, and the API check accepts a type that keeps its base class and only gains interfaces.

### Added

- **Build:** the package targets netstandard2.1 and net8.0 and uses C# 13.
  - The netstandard2.1 build is unchanged.
  - .NET 8-only conveniences (IParsable, ISpanParsable, ISpanFormattable) are compiled only into the net8.0 build.
- **Common interfaces** (UltraDES.Systems): ITransitionRelation, IDeterministicTransitionRelation, ILabelledTransitionSystem, IDeterministicTransitionSystem, IFiniteTransitionSystem, IDiscreteEventSystem, plus the DeterministicTransitionSystemBase and FiniteTransitionSystem classes.
  - Implemented by DeterministicFiniteAutomaton, NondeterministicFiniteAutomaton and PetriNet.
  - Also implemented by the new PetriNetSystem, LabeledPetriNet, ExtendedPetriNet, PetriReachabilityGraph and EfaTransitionSystem (with EfaConfiguration).
  - New exceptions: UndefinedTransitionException and StateSpaceLimitExceededException.
- **Generic algorithms** (TransitionSystemAlgorithms): Reachable, ReachabilityGraph, Deadlocks, IsDeadlockFree, IsNonblocking, IsReversible, Accepts, Generates, Traces, StronglyConnectedComponents and ToDeterministicFiniteAutomaton.
- **Sequence execution with pipe operators:** Run<TState, TLabel> and SetRun<TState, TLabel>.
  - `|` / Then are lenient: an undefined label leaves the run stuck and records FailedLabel.
  - `>>` / Step are strict and throw UndefinedTransitionException. TryStep follows the Try pattern.
  - Also: deconstruction and value equality.
- **Entry points for runs:**
  - DFA: Start, StartAt, Execute, TryExecute, TryStep, EnabledEvents, and the operators `dfa | e` and `dfa >> e`.
  - NFA: `nfa.Start()` and `nfa | e`.
  - EFA: `efa.Start()` and `efa.AsTransitionSystem()`.
  - Petri nets: `net.Start(m0)`, `net.Fire(m0, params Transition[])`, TryFire, IsEnabled and WithInitialMarking.
  - TDES ticks: TimedRun.Tick, Ticks and StepTicks.
- **Petri structural analysis:**
  - Incidence (IncidenceMatrices).
  - Minimal-support P- and T-invariants (Farkas / Martínez–Silva).
  - IsConservative, IsConsistent, IsStructurallyBounded, IsRepetitive and the invariant-coverage checks.
  - MinimalSiphons, MinimalTraps, EmptySiphons and IsCommonerSatisfied.
  - SatisfiesStateEquation, using an exact built-in ILP with no external dependency.
  - Classify (NetClass) and the Is* class tests (ordinary, pure, state machine, marked graph, free choice, extended free choice, asymmetric choice).
- **Petri behavioural analysis:**
  - ReachabilityGraph / TryReachabilityGraph (PetriReachabilityGraph).
  - MinimalCoverabilityGraph (PetriCoverabilityGraph; Karp–Miller with pruning, Reynier and Servais).
  - IsBounded, Bound, IsKBounded and IsSafe.
  - Liveness / LivenessLevels / IsLive (LivenessLevel L0–L4, or Unknown on unbounded nets).
  - Deadlocks, IsDeadlockFree, IsReversible, HomeMarkings and TryHomeMarkings.
- **Extended Petri nets:** ExtendedPetriNet wraps a PetriNet and adds inhibitor arcs (InhibitorArc), reset arcs (ResetArc) and place capacities. PetriNet.WithComplementaryPlaces performs the complementary-place transformation.
- **Labelled Petri nets:** LabeledPetriNet, whose transitions carry AbstractEvent labels; unlabelled transitions are silent.
  - ToNondeterministicFiniteAutomaton / ToDeterministicFiniteAutomaton convert it to an automaton.
  - DeterministicFiniteAutomaton.ToPetriNet() builds a state-machine net from a DFA.
- **GMEC supervision by place invariants:** Gmec, PetriNet.AddMonitors and MonitorResult, with IsAdmissible.
- **Admissible GMECs** (Moody and Antsaklis 2000; Iordache and Antsaklis 2006): PetriNet.MakeAdmissible returns AdmissibleGmecResult with the transformation L' = R1 + R2·L, b' = R2·(b + 1) − 1 found by the exact ILP. PetriNet.AddAdmissibleMonitors transforms and enforces several constraints at once.
- **Fault diagnosis with basis markings** (Cabasino, Giua and Seatzu 2010), namespace UltraDES.PetriNets.Diagnosis: BasisMarkingDiagnoser (minimal explanations, basis markings with j-vectors, diagnosis states 0–3 per fault class), BasisMarkingObserver for online use, and BasisReachabilityGraph (BRG) for bounded nets. The unobservable subnet must be acyclic.
- **Deadlock prevention for S³PR nets** (Ezpeleta, Colom and Martínez 1995): S3prNet validates the S³PR structure and computes strict minimal siphons and their complementary sets. PreventDeadlocks (or PetriNet.PreventS3prDeadlocks) adds one monitor per strict minimal siphon and returns S3prPreventionResult.
- **Stochastic Petri nets** (Molloy 1982; Ajmone Marsan, Balbo, Conte et al. 1984, 1995), namespace UltraDES.PetriNets.Stochastic: GeneralizedStochasticPetriNet with exponential timed transitions (constant, infinite-server or marking-dependent rates) and immediate transitions (weights and priorities). Solve removes vanishing markings, builds the ContinuousTimeMarkovChain of tangible markings and returns GspnSolution: steady-state probabilities, mean tokens, throughputs and predicate probabilities.
- **Model conversions** (see wiki/Model-conversions.md for the full table):
  - PetriNet and ExtendedPetriNet to DeterministicFiniteAutomaton / NondeterministicFiniteAutomaton through the reachability graph (ToDeterministicFiniteAutomaton, ToNondeterministicFiniteAutomaton; optional event mapping, final markings and maxMarkings), and PetriNet.ToLabeledPetriNet.
  - NondeterministicFiniteAutomaton.ToDeterministicFiniteAutomaton, ToLabeledPetriNet and ToRegularExpression; DeterministicFiniteAutomaton.ToNondeterministicFiniteAutomaton.
  - DeterministicFiniteAutomaton.ToExtendedFiniteAutomaton and ToEfaSystem, and EfaSystem.FromAutomata, so DFA models can use EFA synthesis.
  - RegularExpression.ToDeterministicFiniteAutomaton and RegularExpression.FromAutomaton.
  - TimedEventGraph.ToPetriNet, FromPetriNet, TryFromPetriNet and FromArcs.
  - Exploring conversions throw StateSpaceLimitExceededException above their limit; unbounded nets and invalid inputs throw ArgumentException or InvalidOperationException.
- **Timed event graphs:** TimedEventGraph and TimedEventGraphArc, a data model ready for max-plus analysis.
- **Modern C# conveniences:**
  - PetriNets.Marking implements IReadOnlyDictionary<Place, uint?> and supports collection expressions (MarkingBuilder). It also gains Marking.Of, With, a name indexer, HasOmega and TokenCount.
  - New PetriNetBuilder and PetriNet.Create.
  - Deconstruct on Event, State, EfaTransition and DeterministicFiniteAutomaton.
  - IEquatable<T> on Event, State, Transition and Arc.
  - Event.Parse / TryParse.
  - IFormattable on Event, Place, PetriNets.Transition and Marking. A null or unknown format specifier gives the same text as ToString().
- **Documentation:** wiki/Pipe-operators-and-common-interfaces.md, wiki/Model-conversions.md and new sections in wiki/Petri-nets.md.
- **Tests:** about 680 new xUnit tests. They cover textbook examples and seeded random nets and automata checked against brute force.
- **New package `UltraDES.MaxPlus` 3.1.0** (project `UltraDES.MaxPlus`, targets netstandard2.1 and net8.0, version aligned with the core, released together with UltraDES 3.1.0) for max-plus (tropical) algebra. The core package API is not affected by this package.
  - Semiring scalars `MaxPlus` and `MinPlus` (`readonly record struct`; ε, e and ⊤; parsing and formatting with ε/e; on net8.0 also generic math operator interfaces, `IParsable`, `ISpanFormattable` and `ISemiring<T>`), and `MaxPlusTolerance`.
  - Immutable `MaxPlusMatrix` and `MaxPlusVector` with ⊕/⊗/power operators, collection expressions, deconstruction, `Parse`, transpose, identity and zero.
  - Kleene star and plus (`Star`, `TryStar`, `Plus`), the least solution of x = A x ⊕ b (`SolveFixedPoint`), and residuation (`LeftDivide`, `RightDivide`, `GreatestSubsolution`, `TrySolveExactly`).
  - Spectral theory (`Spectral`, `PrecedenceGraph`): irreducibility, Karp's maximum cycle mean, Howard policy iteration (cycle-time vector and bias, reducible matrices included), fundamental eigenvectors, critical graph, cyclicity and transient. The precedence graph follows the Baccelli convention: `A[i, j]` is the arc j → i.
  - `MaxPlusLinearSystem` (x(k+1) = A x(k) ⊕ B u(k), y(k) = C x(k)) with simulation, impulse response, just-in-time control by residuation, and series, parallel and feedback connections.
  - `TimedEventGraph` and `TegPlace` (string-named transitions and places): implicit and input matrices, liveness, first-order (companion) form, and cycle time.
  - `MinPlusMatrix` (min-plus matrices with shortest-path star and the duality conversions) and, on net8.0, the generic `SemiringMatrix<T>` for any `ISemiring<T>`.
  - `MaxPlusVector.FromValues` for raw `double` input; `new MaxPlusVector([7, 4])` compiles without ambiguity under C# 12.
  - Heaps of pieces (Gaubert and Mairesse 1999): `HeapPiece`, `HeapModel` (piece morphisms, upper contour, height) and `HeapAutomaton` (worst-case heights and growth rate of the max-plus automaton built from an UltraDES `DeterministicFiniteAutomaton`, plus a guarded exhaustive best case).
- Documentation in `wiki/Max-Plus-algebra.md` (including a Karp vs Howard benchmark), a new test project `UltraDES.MaxPlus.Tests`, and the `MaxPlusBenchmark` console project.

### Notes

- PetriNets.Marking is now enumerable (as key/value pairs). Code that serialises a marking with a general-purpose serializer, or that inspects it as a collection, now sees its entries.
- Building from source requires the .NET 9 SDK (C# 13); the package itself targets netstandard2.1 and net8.0.
- The admissible GMEC transformation and the S³PR policy are not maximally permissive in general. The GSPN solver uses dense matrices.

## [3.0.1] - 2026-12-14

The public and protected API changes are **additive only** (no existing signature was removed or changed).

### Added

- Extended finite automata (`UltraDES.Efa`): `ExtendedFiniteAutomaton`, `EfaVariable` (bounded integer and Boolean variables), `EfaExpression`, `EfaUpdate`, `EfaTransition`, `EfaState`, and `EfaSystem` with `EfaRole` (`Plant` / `Specification`), shared variables, state invariants, event conditions, and marking conditions.
- Two EFA supervisor synthesis routes: explicit flattening (`EfaSystem.Flatten`, `EfaSystem.FlattenedMonolithicSupervisor`, `ExtendedFiniteAutomaton.Flatten`) and symbolic BDD synthesis (`EfaSystem.SymbolicSupervisor` returning `EfaSymbolicSupervisor`) with readable per-event guards (`EfaGuard`).
- CIF bridge for EFAs (`EfaSystem.ToCifModel` and `EfaSystem.FromCifModel`) and a `DiscreteClock` helper for tick-counting EFA variables.
- Discrete-time timed DES (`UltraDES.Timed`, Brandin and Wonham): `ActivityTransitionGraph` with event time bounds and `ToTimedTransitionGraph`, plus `TdesSupervisoryControl` (`DefaultTick`, `IsControllable`, `ControllabilityViolations`, `SupremalControllableSublanguage`, `MonolithicSupervisor`, `TickPreemptions`, and `IsActivityLoopFree`).
- Documentation in `wiki/EFA-and-timed-DES.md` and xUnit test suites (`EfaTests`, `TdesTests`).

### Changed

- CIF symbolic synthesis engine (`UltraDES.Cif`): now supports several automata assigning the same discrete variable on an event (per-event variable ownership).

## [3.0.0] - 2026-12-05

A major feature release. The public and protected API is **additive only** (no existing signature was removed or changed). A major version is used because two existing methods change their observable behaviour in a way that can affect callers, and because several corrected algorithms now return textbook-correct results that differ from 2.2.5.3. See [Migration](#migration-from-2253).

### Added

- Compositional nonblocking verification (`IsConflictingCompositional`) and exact modular supervisor synthesis (`CompositionalModularSupervisor`), with `CompositionalSynthesisStatistics`.
- Symbolic (BDD) supervisor synthesis: a dependency-free `BddManager`, `SymbolicMonolithicSupervisor`, `CompositionalModularSymbolicSupervisor`, reachability algorithms (Legacy / Chaining / Saturation; default Chaining), DSM-based variable-order heuristics including DCSH, edge orders (default Model), state exclusions, and `ComputeReachableStates`.
- CIF importer for a finite-domain subset of Eclipse ESCET CIF (`CifImporter`) and data-based symbolic synthesis (`CifSynthesis`, `CifSymbolicSupervisor`). The 17 models of Table 1 of Thuijsman, Hendriks and Reniers (DEDS 34, 2024) are included as test fixtures.
- Detectability (strong, weak, and periodic) and Paige–Tarjan bisimulation / observation equivalence.
- Overloads of the state-based opacity (and detectability) methods that take an explicit set of possible initial states (`initialStates`).
- `SerializeAutomatonLegacy` and `DeserializeAutomatonLegacy`: the pre-ULDS `BinaryFormatter` writer and reader, marked `[Obsolete]` (warning, not error). Prefer `SerializeAutomaton` / `DeserializeAutomaton`.
- Transparent reading of legacy `BinaryFormatter` files in `DeserializeAutomaton`, through the safe MS-NRBF reader (`System.Formats.Nrbf`) and an allow-list materializer. No `BinaryFormatter` and no compatibility switch is required on .NET 8 or .NET 9 for this path.
- Detailed XML documentation on every public and protected member (summary, param, typeparam, returns, exception, and remarks with complexity and bibliographic references where an algorithm is involved). `GenerateDocumentationFile` is enabled and the documentation file is included in the NuGet package. The bibliography is listed in `wiki/References.md`.
- xUnit test project `UltraDES.Tests`, additional example and benchmark projects, and wiki pages for symbolic synthesis, CIF, compositional methods, and references.

### Changed

- **Binary serialization (breaking).** `SerializeAutomaton` writes the UltraDES binary format (`ULDS` v1) and no longer uses `BinaryFormatter`. `DeserializeAutomaton` auto-detects the format and reads both ULDS v1 and legacy `BinaryFormatter` files. Re-save a legacy file with `SerializeAutomaton` to migrate it.
- **Opacity default initial set (breaking).** The existing overloads of `CurrentStepOpacity`, `InitialStateOpacity`, `InitialFinalStateOpacity` and `KStepsOpacity` now start from `X0 = { automaton.InitialState }` (with unobservable closure), instead of treating every state as a possible initial state. Pass `automaton.States` to the new `initialStates` overload to keep the previous convention. Detectability methods follow the same default.
- `Product` / `ProductWith` now compute the textbook product (language intersection; private events are not added as self-loops).
- `CoaccessiblePart` returns the empty DFA when a component has no marked state, instead of throwing.
- `Isomorphism` is an exact bijection check.
- `SimplifyStatesName` preserves the alphabet.
- `Symbol.Empty.ToDFA` has no events and accepts nothing (the empty language).
- `Determinize` / `Projection` use subset construction with epsilon-closure (marked iff the subset contains a marked state).
- `IsControllable` and related methods explore (plant, supervisor) pairs; events outside the plant alphabet are not treated as plant self-loops; the `"Plant is invalid."` exception was removed.
- I/O: `ToXML` flushes the writer; FSM/ADS string APIs no longer close the underlying stream; the ADS reader accepts TCT-style marker lists; `ToAdsFile` no longer mutates its inputs; `FromXML*` validates structure; `FromJsonString` is eager.
- Petri nets: incidence matrix is `Post − Pre`; `IsSiphon` and `IsTrap` use the standard definitions (they were swapped); arc weights, `Fire` and coverability were corrected.
- Minimization uses Hopcroft partition refinement.
- `IsConflicting` uses an on-the-fly product (same predicate, different algorithm).
- Diagnosability uses a twin-plant verifier (Jiang et al. / Yoo–Lafortune) for observers built by `CreateObserver`.
- Opacity estimators use the unobservable reach `UR(δ(X, σ))`; K-step and initial-and-final-state checks follow Saboori–Hadjicostis and Wu–Lafortune.
- `Microsoft.Bcl.HashCode` is referenced at 6.0.0 (was 1.1.1 in 2.2.5.3), as required by `System.Formats.Nrbf`.
- Package metadata: description and tags, a package README, a packed 512×512 icon, and a symbol package (`.snupkg`).

### Deprecated

- `SerializeAutomatonLegacy` and `DeserializeAutomatonLegacy`. They will be removed in a future version. Use `SerializeAutomaton` and `DeserializeAutomaton` instead. `DeserializeAutomaton` already reads legacy files without `BinaryFormatter`.
  - On .NET 8, the Legacy methods require `<EnableUnsafeBinaryFormatterSerialization>true</EnableUnsafeBinaryFormatterSerialization>`.
  - On .NET 9 and later, they also require a reference to the `System.Runtime.Serialization.Formatters` compatibility package. Never call `DeserializeAutomatonLegacy` on untrusted files.

### Fixed

- The incorrect core algorithms listed under Changed (product, coaccessibility, isomorphism, determinization, controllability, I/O, Petri nets, opacity, diagnosability, minimization).
- `MonolithicSupervisor` now returns the empty DFA when the initial state is eliminated, instead of leaving an orphan initial state.
- Cached string hash codes of `Event` and `CompoundState` stored in a legacy `BinaryFormatter` file (they belong to the writing process on .NET Core) are recomputed when the file is read through `DeserializeAutomaton`.

### Migration from 2.2.5.3

**Serialization.** Code that called `SerializeAutomaton` and then loaded the file with `BinaryFormatter` (or another MS-NRBF reader) must switch to `DeserializeAutomaton`, or write with `SerializeAutomatonLegacy` for as long as that obsolete method remains. Files written by 2.2.5.3 and earlier still load with `DeserializeAutomaton`. To migrate a file:

```csharp
var dfa = DeterministicFiniteAutomaton.DeserializeAutomaton("old-model.bin");
dfa.SerializeAutomaton("model.ulds");
```

**Opacity and detectability.** Results can differ for automata that have states unreachable from the initial state, or when a secret contains the initial state (initial-state and initial-and-final-state opacity with the default `X0 = {x0}` are never opaque if `x0` is secret). To restore the 2.2.5.3 convention of “every state may be initial”:

```csharp
bool opaque = automaton.CurrentStepOpacity(unobservable, secret, automaton.States, out var estimator);
```

### Dependencies

Target framework is unchanged: `netstandard2.1`.

| Package | 2.2.5.3 | 3.0.0 |
|---|---|---|
| Microsoft.Bcl.AsyncInterfaces | 8.0.0 | 8.0.0 |
| Microsoft.Bcl.HashCode | 1.1.1 | **6.0.0** |
| Newtonsoft.Json | 13.0.3 | 13.0.3 |
| System.Text.Encoding.CodePages | 8.0.0 | 8.0.0 |
| System.Numerics.Vectors | 4.6.0 | 4.6.0 |
| System.Formats.Nrbf | — | **10.0.15** (new) |

[Unreleased]: https://github.com/lacsed/UltraDES/compare/v3.1.2...HEAD
[3.1.2]: https://github.com/lacsed/UltraDES/compare/v3.1.1...v3.1.2
[3.1.0]: https://github.com/lacsed/UltraDES/compare/v3.0.1...v3.1.0
[3.0.1]: https://github.com/lacsed/UltraDES/compare/3.0...v3.0.1
[3.0.0]: https://github.com/lacsed/UltraDES/blob/master/CHANGELOG.md
