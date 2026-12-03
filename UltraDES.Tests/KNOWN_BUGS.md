# Known library bugs found by the expanded test suite

Tests below keep the textbook/documented assertion and are marked `[Fact(Skip = "bug: ...")]`. Fixed bugs are listed under "Fixed".

## Fixed (kept here for the record; the corresponding tests are enabled)
- Product / ProductWith enabled private events. Root cause: `BuildProduct()` computed the right reachable tuples, but the result kept the per-component "event not in this alphabet = self-loop" flags inherited from `Concatenation`, so `Transitions`/`States`/`Simplify` re-added private events as self-loops (parallel-composition semantics). Now inputs are cloned and flattened, all flags are set so that a missing transition means "disabled", and the result is the textbook product (L = L1 ∩ L2, Lm = Lm1 ∩ Lm2). Inputs are never mutated and a single-argument call returns a fresh instance.
- CoaccessiblePart / `RemoveBlockingStates` threw ArgumentOutOfRangeException when some component had no marked state (the marked-tuple enumeration indexed an empty list). Now no marked tuple is enumerated and the result is the empty DFA (Size 0, InitialState null).
- Isomorphism returned true for a 2-state cycle vs a 1-state loop (pair BFS without injectivity). Now it is an exact bijection check: same events, state count and transition count, f and f^-1 consistent, marking and enabled-event sets preserved, initial to initial; unreachable states are matched exactly by backtracking.
- SimplifyStatesName lost alphabet events that label no transition (it rebuilt the DFA from `Transitions`), changing later parallel compositions. Now it clones and flattens the automaton, keeping the full alphabet, and only renames the states (the map and `this` are unchanged in meaning).
- Symbol.Empty.ToDFA exposed `Empty.EmptyEvent` as a real event. Now the expression ∅ has no transition (its final state is unreachable), so `ToDFA` has no events and accepts nothing; `a·∅`, `∅·a`, `a+∅` and `∅*` behave correctly.

## Projection / Determinize
- ProjectionTests.Projection_UnobservableTransitionFromMarkedStateBackToInitial_DoesNotMarkInitial: for `q0(U) -a-> q1(M) -u-> q0`, `P({u})` marks the empty word (`RunWord(proj)` was `(True, True)`, expected `(True, False)`). The epsilon-closure of unmarked `q0` does not contain `q1`.
- NfaTests.Determinize_EpsilonTransitionIntoInitialState_PreservesInitialMarkingAndLanguage: the NFA for `a+` (`q0 -a-> q1 -ε-> q0`) has unmarked `q0`; Determinize marks the empty word (`(True, True)` instead of `(True, False)`). Same root cause as above (`MergeWith(..., allMarked: false)` / epsilon elimination).
- NfaTests.RandomEpsilonNfas_DeterminizeMatchesGroundTruthSimulator: trial 6 of seed 202606, word `""`: expected `(True, False)`, got `(True, True)`.
- ProjectionTests.RandomDfaProjection_MatchesGroundTruthWordImage: trial 11 of seed 202602, `L(Proj(G))` contained extra words (`b`, `b a`, …) that are not in the textbook projection of `L(G)`.
- ProjectionTests.RandomDfaProjection_CompositionProperty_ProjAOfProjBEqualsProjA and ProjectionTests.Projection_UnobservableCyclesWhenRemovingMultipleEvents_ShouldTerminateAndMatchLanguage: `Projection(c, d)` on the 3-state DFA of `Random(202603)` trial 3 (`q0 -c/d-> q2 -c-> q0`, `q2 -a-> q1 -c-> q1`, `q1 -a-> q0`) does not return. A standalone `dotnet run` was killed after 10s (`timeout --kill-after=2 10`) with no output after "Projection(c,d)...". `Determinize`'s epsilon-elimination loop does not terminate on some unobservable cycles.

## Opacity / Diagnosability (documented from code + tests)
- See OpacityTests and DiagnosabilityTests. LanguageBasedOpacity uses `Isomorphism` of the two projected automata (equality) instead of inclusion `P(L_s) ⊆ P(L_ns)`. KStepsOpacity's violation check uses only `seq[0]`. IsDiagnosable looks for the letter `"Y"` in observer state names instead of a diagnoser/twin-plant test. Current-state / initial-state estimators start from all states rather than the unobservable reach of the actual initial state.

## Found while re-validating the suite (library bugs, tests skipped, not fixed yet)
- IoFormatTests.XmlRoundTrip_FileAndString_BothStateNameFlags_PreservesLanguage: the `ToXML` string property returns an empty string (the `XmlWriter` is flushed only when the `using var` writer is disposed, after the `StringBuilder` was read), so `FromXMLString(g.ToXML)` throws "Root element is missing".
- IoFormatTests.FsmRoundTrip_FileAndString_PreservesLanguage: `ToFsm` closes the `StreamWriter` (and thus the `MemoryStream`) and then reads it: "Stream was not readable".
- IoFormatTests.AdsRoundTrip_FileAndString_PreservesLanguage: the ADS string round trip fails with "File is not on ADS Format" (root cause not isolated).
- IoFormatTests.MalformedInputs_ThrowSomeException: `FromXMLString("<not-an-automaton/>")` does not throw.
- PetriNetTests.IncidenceMatrix_ProducerConsumerArc_HasExpectedEntries: `IncidenceMatrix` computes pre - post; the textbook matrix is post - pre (sign inverted).
- PetriNetTests.SiphonAndTrap_TextbookSourcePlaceAndFullCycle: `IsSiphon` checks S• ⊆ •S (trap condition) and `IsTrap` checks •S ⊆ S• (siphon condition): names swapped.
- SupervisorTests.LocalModularSupervisor_ConflictingSpecs_Throws, SupervisorTests.MonolithicSupervisor_RandomTinyPlants_IsControllableNonblockingAndIdempotent (trial 6, seed 202610) and SupervisorReductionTests.ReduceSupervisor_SmallFactory_PreservesClosedLoopAndDoesNotGrow ("Plant is invalid."): need triage (may be test expectations or alphabet semantics rather than library bugs).
