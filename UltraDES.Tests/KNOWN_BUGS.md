# Known library bugs found by the expanded test suite

Tests below keep the textbook/documented assertion and are marked `[Fact(Skip = "bug: ...")]`. The library was not changed.

## Composition
- CompositionTests.Product_DifferentAlphabets_MustOnlyAllowSharedEvents: Product enables private events (a of G1, b of G2) instead of only the shared alphabet; `RunWord(prod, a)` was `(True, True)` rather than `(False, False)`. Textbook product is `L(G1) ∩ L(G2)`.

## Projection / Determinize
- ProjectionTests.Projection_UnobservableTransitionFromMarkedStateBackToInitial_DoesNotMarkInitial: for `q0(U) -a-> q1(M) -u-> q0`, `P({u})` marks the empty word (`RunWord(proj)` was `(True, True)`, expected `(True, False)`). The epsilon-closure of unmarked `q0` does not contain `q1`.
- NfaTests.Determinize_EpsilonTransitionIntoInitialState_PreservesInitialMarkingAndLanguage: the NFA for `a+` (`q0 -a-> q1 -ε-> q0`) has unmarked `q0`; Determinize marks the empty word (`(True, True)` instead of `(True, False)`). Same root cause as above (`MergeWith(..., allMarked: false)` / epsilon elimination).
- NfaTests.RandomEpsilonNfas_DeterminizeMatchesGroundTruthSimulator: trial 6 of seed 202606, word `""`: expected `(True, False)`, got `(True, True)`.
- ProjectionTests.RandomDfaProjection_MatchesGroundTruthWordImage: trial 11 of seed 202602, `L(Proj(G))` contained extra words (`b`, `b a`, …) that are not in the textbook projection of `L(G)`.
- ProjectionTests.RandomDfaProjection_CompositionProperty_ProjAOfProjBEqualsProjA and ProjectionTests.Projection_UnobservableCyclesWhenRemovingMultipleEvents_ShouldTerminateAndMatchLanguage: `Projection(c, d)` on the 3-state DFA of `Random(202603)` trial 3 (`q0 -c/d-> q2 -c-> q0`, `q2 -a-> q1 -c-> q1`, `q1 -a-> q0`) does not return. A standalone `dotnet run` was killed after 10s (`timeout --kill-after=2 10`) with no output after "Projection(c,d)...". `Determinize`'s epsilon-elimination loop does not terminate on some unobservable cycles.

## Parts
- PartsAndApiTests.CoaccessiblePart_ComposedDfaWhereFirstComponentHasNoMarkedStates_ReturnsEmptyDfa: `CoaccessiblePart` (via `RemoveBlockingStates`) throws `ArgumentOutOfRangeException` ("Index was out of range") at `DeterministicFiniteAutomaton.Control.cs:607` when a component has no marked states. The composed DFA has no marked states, so the coaccessible part should be empty.
- PartsAndApiTests.Isomorphism_TwoStateCycleAndOneStateLoop_NotBijectiveSoNotIsomorphic: `Isomorphism` returned `true` for a 2-state cycle and a 1-state loop that are language-equivalent but not of equal cardinality. The XML doc requires a one-to-one correspondence between states.
- PartsAndApiTests.SimplifyStatesName_RenamesCompoundStatesAndPreservesLanguageAndMapping: `SimplifyStatesName` on `G1 || G2` (two 2-state cycles with swapped events) is not language-equivalent to the original (`AreLanguageEquivalent` was false).

## Regex
- RegexTests.ToDFA_SymbolEmpty_AcceptsEmptyLanguage: `Symbol.Empty.ToDFA.Events` contains `Empty.EmptyEvent` (`∅`); the regular expression `∅` denotes the empty language and should not introduce a real event.

## Opacity / Diagnosability (documented from code + tests)
- See OpacityTests and DiagnosabilityTests. LanguageBasedOpacity uses `Isomorphism` of the two projected automata (equality) instead of inclusion `P(L_s) ⊆ P(L_ns)`. KStepsOpacity's violation check uses only `seq[0]`. IsDiagnosable looks for the letter `"Y"` in observer state names instead of a diagnoser/twin-plant test. Current-state / initial-state estimators start from all states rather than the unobservable reach of the actual initial state.
