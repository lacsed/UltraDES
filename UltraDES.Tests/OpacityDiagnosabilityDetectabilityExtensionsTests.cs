using UltraDES.Detectability;
using UltraDES.Opacity;
using Xunit;
using static UltraDES.Tests.AutomataTestHelpers;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

/// <summary>Checks projection, supervision and delay bounds against small hand-solvable generators.</summary>
/// <remarks>All examples use the generated language unless a marking is explicitly checked.</remarks>
[Trait("Area", "OpacityDiagnosabilityDetectabilityExtensions")]
public class OpacityDiagnosabilityDetectabilityExtensionsTests
{
    private static readonly AbstractEvent A = new Event("a", Controllability.Controllable);
    private static readonly AbstractEvent B = new Event("b", Controllability.Controllable);
    private static readonly AbstractEvent C = new Event("c", Controllability.Controllable);
    private static readonly AbstractEvent U = new Event("u", Controllability.Uncontrollable);
    private static readonly AbstractEvent V = new Event("v", Controllability.Uncontrollable);
    private static readonly AbstractEvent F = new Event("fault", Controllability.Uncontrollable);
    private static readonly AbstractEvent[] Visible = Array.Empty<AbstractEvent>();
    private static readonly AbstractEvent[] Hidden = { U };
    private static readonly AbstractEvent[] Faults = { F };
    private static readonly AbstractState Start = new State("start");
    private static readonly AbstractState Other = new State("other");
    private static readonly AbstractState Secret = new State("secret");
    private static readonly AbstractState Public = new State("public");
    private static readonly AbstractState End = new State("end", Marking.Marked);
    private static readonly AbstractState[] Secrets = { Secret };

    private static DFA Plant(params Transition[] edges) => new(edges, Start, "G");

    private static void CheckRestriction(DFA plant, DFA supervisor, DFA expected)
    {
        Assert.True(supervisor.IsControllable(plant));
        Assert.True(plant.Events.ToHashSet().SetEquals(supervisor.Events));
        Assert.True(AreLanguageEquivalent(expected, supervisor));
        // Equality with the intersection proves inclusion for generated and marked words.
        Assert.True(AreLanguageEquivalent(supervisor, plant.ParallelCompositionWith(supervisor)));
    }

    /// <summary>Only a later observation identifies the secret branch of the first step.</summary>
    [Fact]
    public void CurrentAndZeroStepOpacityDoNotPreventRetrospectiveDisclosure()
    {
        var g = Plant((Start, U, Other), (Start, A, Secret), (Other, A, Public),
            (Secret, B, End), (Public, C, End));
        Assert.True(OpacityAlgorithms.CurrentStepOpacity(g, new(Hidden), new(Secrets), out _));
        Assert.True(OpacityAlgorithms.KStepsOpacity(g, new(Hidden), new(Secrets), 0, out _));
        Assert.False(g.InfiniteStepOpacity(Secrets, Hidden));
        Assert.False(InfiniteStepOpacityAlgorithms.InfiniteStepOpacity(g, Secrets, Hidden, out var trace));
        Assert.Equal(new[] { A, B }, trace);
        Assert.True(g.StrongKStepOpacity(Secrets, Hidden, 0, out _));
        Assert.False(g.StrongKStepOpacity(Secrets, Hidden, 1, out var strong));
        Assert.Equal(trace, strong);
        Assert.False(g.StrongInfiniteStepOpacity(Secrets, Hidden, out var unbounded));
        Assert.Equal(trace, unbounded);
    }

    /// <summary>Tests suffix reversal, hidden predecessors and the exact two-step window boundary.</summary>
    [Fact]
    public void TwoWayObserverReconstructsTheSuffixInExecutionOrder()
    {
        var left = new State("left");
        var right = new State("right");
        var g = Plant((Start, U, Other), (Start, A, Secret), (Other, A, Public),
            (Secret, B, left), (Public, B, right), (left, U, End), (End, C, End));
        Assert.True(g.StrongKStepOpacity(Secrets, Hidden, 1, out _));
        Assert.False(g.StrongKStepOpacity(Secrets, Hidden, 2, out _));
        Assert.False(g.InfiniteStepOpacity(Secrets, Hidden, out var trace));
        Assert.Equal(new[] { A, B, C }, trace);
    }

    /// <summary>Two separate public explanations do not imply one run safe at both instants.</summary>
    [Fact]
    public void StrongOpacityNeedsOneConsistentExplanation()
    {
        var secondSecret = new State("second secret");
        var secrets = new[] { Secret, secondSecret };
        var g = Plant((Start, U, Other), (Start, A, Secret), (Other, A, Public),
            (Secret, B, End), (Public, B, secondSecret));
        Assert.True(g.InfiniteStepOpacity(secrets, Hidden, out var trace));
        Assert.Empty(trace);
        Assert.True(g.StrongKStepOpacity(secrets, Hidden, 0, out _));
        Assert.False(g.StrongKStepOpacity(secrets, Hidden, 1, out _));
        Assert.False(g.StrongInfiniteStepOpacity(secrets, Hidden, out var strong));
        Assert.Equal(new[] { A, B }, strong);
    }

    /// <summary>Checks a cyclic safe alternative and a secret visited only on a hidden segment.</summary>
    [Fact]
    public void SecretFreeAlternativeMustAvoidSilentVisitsToo()
    {
        var g = Plant((Start, U, Secret), (Secret, A, End), (Start, A, Public),
            (End, B, End), (Public, B, Public));
        Assert.True(g.StrongInfiniteStepOpacity(Secrets, Hidden, out var trace));
        Assert.Empty(trace);
        Assert.True(g.StrongKStepOpacity(Secrets, Hidden, int.MaxValue, out _));
        Assert.True(g.InfiniteStepOpacity(Secrets, Hidden));
        var forced = Plant((Start, U, Secret), (Secret, U, Public), (Public, A, End));
        Assert.True(forced.InfiniteStepOpacity(Secrets, Hidden));
        Assert.False(forced.StrongInfiniteStepOpacity(Secrets, Hidden, out var reveal));
        Assert.Equal(new[] { A }, reveal);
    }

    /// <summary>The forbidden choice is the controllable predecessor of an uncontrollable reveal.</summary>
    [Fact]
    public void EnforcementRemovesExactlyTheLosingBasin()
    {
        var g = Plant((Start, A, Other), (Other, V, Secret), (Start, B, End), (End, V, End));
        Assert.False(OpacityAlgorithms.CurrentStepOpacity(g, new(), new(Secrets), out _));
        Assert.True(g.EnforceCurrentStateOpacity(Secrets, Visible, out var supervisor));
        CheckRestriction(g, supervisor, Plant((Start, B, End), (End, V, End)));
        Assert.True(OpacityAlgorithms.CurrentStepOpacity(supervisor, new(), new(Secrets), out _));
        var loop = g.ParallelCompositionWith(supervisor);
        var secretCopies = loop.States.Where(q => q.S[0] == Secret).ToHashSet();
        Assert.True(OpacityAlgorithms.CurrentStepOpacity(loop, new(), secretCopies, out _));
        Assert.False(RunWord(loop, A).defined);
        Assert.True(RunWord(loop, B, V).marked);
    }

    /// <summary>Normal control retains even controllable hidden events and treats a whole estimate uniformly.</summary>
    [Fact]
    public void PartialObservationPreservesSafeSecretAlternativesAndHiddenMoves()
    {
        var g = Plant((Start, C, Other), (Start, A, Secret), (Other, A, Public),
            (Start, B, Secret), (Other, B, Secret));
        var hidden = new HashSet<AbstractEvent> { C };
        Assert.False(OpacityAlgorithms.CurrentStepOpacity(g, hidden, new(Secrets), out _));
        Assert.True(OpacityEnforcementAlgorithms.EnforceCurrentStateOpacity(g, Secrets, hidden, out var supervisor));
        CheckRestriction(g, supervisor, Plant((Start, C, Other), (Start, A, Secret), (Other, A, Public)));
        Assert.True(OpacityAlgorithms.CurrentStepOpacity(supervisor, hidden, new(Secrets), out _));
        var loop = g.ParallelCompositionWith(supervisor);
        var copies = loop.States.Where(q => q.S[0] == Secret).ToHashSet();
        Assert.NotEmpty(copies);
        Assert.True(OpacityAlgorithms.CurrentStepOpacity(loop, hidden, copies, out _));
    }

    /// <summary>The same physical state needs different permissions after distinct observations.</summary>
    [Fact]
    public void SupervisorRetainsMemoryOfTheObservation()
    {
        var g = Plant((Start, U, Other), (Start, A, Public), (Other, A, End),
            (Start, B, Public), (Public, C, Secret), (End, C, End));
        Assert.True(g.EnforceCurrentStateOpacity(Secrets, Hidden, out var supervisor));
        Assert.True(supervisor.IsControllable(g));
        Assert.True(RunWord(supervisor, A, C).defined);
        Assert.True(RunWord(supervisor, U, A, C).marked);
        Assert.True(RunWord(supervisor, B).defined);
        Assert.False(RunWord(supervisor, B, C).defined);
        Assert.True(OpacityAlgorithms.CurrentStepOpacity(supervisor, new(Hidden), new(Secrets), out _));
    }

    /// <summary>Neither forced observations nor an initially revealing estimate can be disabled.</summary>
    [Fact]
    public void UncontrollableAndInitialRevelationsCanBeUnavoidable()
    {
        var g = Plant((Start, V, Other), (Other, U, Secret));
        Assert.False(g.EnforceCurrentStateOpacity(Secrets, Visible, out var impossible));
        Assert.Null(impossible);
        Assert.False(g.EnforceCurrentStateOpacity(new[] { Start }, Visible, out _));
        Assert.False(g.EnforceInitialStateOpacity(new[] { Start }, Hidden, out _));
        Assert.True(g.EnforceInitialStateOpacity(Secrets, Hidden, out var unrestricted));
        Assert.True(AreLanguageEquivalent(g, unrestricted));
        Assert.True(OpacityAlgorithms.InitialStateOpacity(unrestricted, new(Hidden), new(Secrets), out _));
    }

    /// <summary>Only the secret start allows a; suppressing it keeps both origins possible after every b.</summary>
    [Fact]
    public void InitialEstimatorEnforcesNontrivialInitialOpacity()
    {
        var g = Plant((Start, A, End), (Start, B, Start), (Other, B, Other));
        var starts = new[] { Start, Other };
        var secret = new HashSet<AbstractState> { Start };
        Assert.False(OpacityAlgorithms.InitialStateOpacity(g, new(), secret, starts, out _));
        Assert.True(g.EnforceInitialStateOpacity(secret, Visible, starts, out var supervisor));
        CheckRestriction(g, supervisor, Plant((Start, B, Start)));
        Assert.True(OpacityAlgorithms.InitialStateOpacity(supervisor, new(), secret, starts, out _));
        var forced = Plant((Start, V, End), (Other, B, Other));
        Assert.False(forced.EnforceInitialStateOpacity(secret, Visible, starts, out _));
    }

    /// <summary>Disabling the only revealing transition may leave an isolated possible start.</summary>
    [Fact]
    public void InitialEstimatorRetainsIsolatedOrigins()
    {
        var g = Plant((Other, A, End));
        var starts = new[] { Start, Other };
        Assert.True(g.EnforceInitialStateOpacity(new[] { Other }, Visible, starts, out var supervisor));
        Assert.Empty(supervisor.Transitions);
        Assert.Contains(Other, supervisor.States);
        Assert.True(OpacityAlgorithms.InitialStateOpacity(supervisor, new(), new() { Other }, starts, out _));
    }

    /// <summary>Immediate, one-step and two-step detection with tight lower-bound certificates.</summary>
    [Fact]
    public void DiagnosisDelaysAreExactAndKIsInclusive()
    {
        var g = Plant((Start, F, Secret), (Secret, A, Public), (Public, B, End),
            (Start, A, Other), (Other, C, Other), (End, B, End));
        Assert.Equal(0, g.ComputeDiagnosisDelay(Faults, Visible, out var immediate));
        Assert.Empty(immediate);
        Assert.True(g.IsKDiagnosable(Faults, Visible, 0, out _));
        var one = Plant((Start, F, Secret), (Secret, A, Secret), (Start, B, Start));
        Assert.Equal(1, one.ComputeDiagnosisDelay(Faults, Faults, out _));
        Assert.False(one.IsKDiagnosable(Faults, Faults, 0, out var first));
        Assert.Equal(Faults, first);
        Assert.True(one.IsKDiagnosable(Faults, Faults, 1, out _));
        Assert.Equal(2, QuantitativeDiagnosabilityAlgorithms.ComputeDiagnosisDelay(g, Faults, Faults, out var success));
        Assert.Empty(success);
        Assert.False(g.IsKDiagnosable(Faults, Faults, 1, out var trace));
        Assert.Equal(new[] { F, A }, trace);
        Assert.True(g.IsKDiagnosable(Faults, Faults, 2, out var ok));
        Assert.Empty(ok);
    }

    /// <summary>Counts silent progress only in the actual run; normal silent cycles cost nothing.</summary>
    [Fact]
    public void DiagnosisCountsSystemEventsNotVerifierMoves()
    {
        var hidden = new[] { F, U };
        var g = Plant((Start, U, Start), (Start, F, Secret), (Secret, U, Other), (Other, A, End));
        Assert.Equal(2, g.ComputeDiagnosisDelay(Faults, hidden, out _));
        Assert.False(g.IsKDiagnosable(Faults, hidden, 1, out var trace));
        Assert.Equal(new[] { F, U }, trace);
        var silentCycle = Plant((Start, F, Secret), (Secret, U, Secret));
        Assert.Null(silentCycle.ComputeDiagnosisDelay(Faults, hidden, out var cycle));
        Assert.Equal(new[] { F, U }, cycle);
        var repeatedFault = Plant((Start, F, Start));
        Assert.Null(repeatedFault.ComputeDiagnosisDelay(Faults, Faults, out _));
    }

    /// <summary>Deferred normal moves must match both a pre-fault prefix and a post-fault cycle.</summary>
    [Fact]
    public void IndeterminateCycleHasAReplayableFaultyWitness()
    {
        var g = Plant((Start, A, Other), (Other, F, Secret), (Secret, B, Secret),
            (Other, U, Public), (Public, B, Public));
        var hidden = new[] { F, U };
        Assert.Null(g.ComputeDiagnosisDelay(Faults, hidden, out var trace));
        Assert.True(RunWord(g, trace).defined);
        Assert.Contains(F, trace);
        Assert.Equal(B, trace.Last());
        Assert.True(RunWord(g, trace.Append(B).ToArray()).defined);
        Assert.False(g.IsKDiagnosable(Faults, hidden, 100, out var certificate));
        Assert.NotEmpty(certificate);
        Assert.False(g.IsCodiagnosable(Faults, new[] { hidden }, out _));
    }

    /// <summary>Each site misses one infinite branch but the other site diagnoses that branch.</summary>
    [Fact]
    public void NeitherSiteAloneSufficesYetTheSystemIsCodiagnosable()
    {
        var g = Plant((Start, F, Secret), (Secret, A, Other), (Other, A, Other),
            (Secret, B, Public), (Public, B, Public), (Start, C, Start));
        IEnumerable<AbstractEvent>[] sites = { new[] { F, A }, new[] { F, B } };
        foreach (var site in sites) Assert.Null(g.ComputeDiagnosisDelay(Faults, site, out _));
        Assert.True(g.IsCodiagnosable(Faults, sites, out var trace));
        Assert.Empty(trace);
    }

    /// <summary>Different normal explanations can jointly conceal a single alternating faulty run.</summary>
    [Fact]
    public void DecentralizedDiagnosisCannotPoolLocalObservations()
    {
        var g = Plant((Start, F, Secret), (Secret, A, End), (End, B, Secret),
            (Start, A, Public), (Public, A, Public), (Start, B, Other), (Other, B, Other));
        IEnumerable<AbstractEvent>[] sites = { new[] { F, A }, new[] { F, B } };
        Assert.Equal(2, g.ComputeDiagnosisDelay(Faults, Faults, out _));
        Assert.False(g.IsCodiagnosable(Faults, sites, out var trace));
        Assert.True(RunWord(g, trace).defined);
        Assert.Contains(F, trace);
        Assert.Contains(A, trace);
        Assert.Contains(B, trace);
    }

    /// <summary>Permanent ambiguity can be harmless for a prescribed symmetric distinction relation.</summary>
    [Fact]
    public void CriticalPairsCanBeSeparatedWithoutStrongDetectability()
    {
        var g = Plant((Start, U, Other), (Start, A, Start), (Other, A, Other),
            (Start, B, End), (End, B, End));
        Assert.False(g.IsStronglyDetectable(new(Hidden)));
        Assert.Null(g.ComputeMinimumDetectionDelay(Hidden, out var trace));
        Assert.NotEmpty(trace);
        Assert.True(g.IsDDetectable(new[] { (Start, End), (End, Other) }, Hidden, out var ok));
        Assert.Empty(ok);
        Assert.False(g.IsDDetectable(new[] { (Other, Start) }, Hidden, out var bad));
        Assert.Contains(A, bad);
        Assert.False(g.IsDelayedDetectable(Hidden, 5, 7, out var delayed));
        Assert.True(delayed.Count >= 12);
        Assert.All(delayed, e => Assert.Equal(A, e));
    }

    /// <summary>A singleton cycle before the ambiguous pair also makes the bound infinite.</summary>
    [Fact]
    public void LateExitFromACycleCanReintroduceAmbiguity()
    {
        var g = Plant((Start, C, Start), (Start, A, Other), (Other, U, Public),
            (Other, B, End), (Public, C, End), (End, B, End));
        Assert.Null(g.ComputeMinimumDetectionDelay(Hidden, out var trace));
        Assert.Contains(C, trace);
        Assert.Equal(A, trace.Last());
        Assert.False(g.IsDDetectable(new[] { (Other, Public) }, Hidden, out _));
        Assert.False(g.IsDelayedDetectable(Hidden, 9, 0, out var late));
        Assert.True(late.Count >= 9);
        // The hidden move from Other to Public can precede C, so C does not separate them.
        Assert.False(g.IsDelayedDetectable(Hidden, 1, 1, out _));
    }

    /// <summary>A shared first symbol hides a branch; the next symbol uniquely identifies it.</summary>
    [Fact]
    public void LookaheadResolvesAnOtherwiseAmbiguousPrefix()
    {
        var g = Plant((Start, U, Other), (Start, A, Secret), (Other, A, Public),
            (Secret, B, End), (Public, C, End), (End, B, End));
        Assert.Equal(2, g.ComputeMinimumDetectionDelay(Hidden, out var trace));
        Assert.Empty(trace);
        Assert.False(g.IsDelayedDetectable(Hidden, 1, 0, out var prefix));
        Assert.Equal(new[] { A }, prefix);
        Assert.True(g.IsDelayedDetectable(Hidden, 1, 1, out _));
        Assert.True(g.IsDelayedDetectable(Hidden, 2, 0, out _));
        Assert.True(g.IsDDetectable(new[] { (Secret, Public) }, Hidden, out _));
        Assert.Equal(0, g.ComputeMinimumDetectionDelay(Visible, out _));
    }

    /// <summary>A merge can determine the current state without determining the preceding one.</summary>
    [Fact]
    public void CurrentCertaintyDoesNotImplyRetrospectiveCertainty()
    {
        var g = Plant((Start, U, Other), (Start, A, Secret), (Other, A, Public),
            (Secret, B, End), (Public, B, End), (End, C, End));
        Assert.Equal(2, g.ComputeMinimumDetectionDelay(Hidden, out _));
        Assert.False(g.IsDelayedDetectable(Hidden, 1, 3, out var trace));
        Assert.Equal(new[] { A, B, C, C }, trace);
        Assert.True(g.IsDelayedDetectable(Hidden, 2, 3, out _));
    }

    /// <summary>Emptiness is distinct from the generated singleton language containing epsilon.</summary>
    [Fact]
    public void EmptyAndIsolatedGeneratorsHaveDifferentOpacityAndEnforcementResults()
    {
        var singleton = Plant();
        var empty = singleton.CoaccessiblePart;
        Assert.Equal(0L, empty.Size);
        var secret = new[] { Start };
        Assert.True(empty.InfiniteStepOpacity(secret, Visible));
        Assert.True(empty.StrongInfiniteStepOpacity(secret, Visible, out _));
        Assert.True(empty.StrongKStepOpacity(secret, Visible, 0, out _));
        Assert.False(empty.EnforceCurrentStateOpacity(secret, Visible, out _));
        Assert.False(empty.EnforceInitialStateOpacity(secret, Visible, out _));
        Assert.False(singleton.InfiniteStepOpacity(secret, Visible, out var epsilon));
        Assert.Empty(epsilon);
        Assert.False(singleton.StrongInfiniteStepOpacity(secret, Visible, out _));
        Assert.False(singleton.StrongKStepOpacity(secret, Visible, 0, out _));
        Assert.True(singleton.EnforceCurrentStateOpacity(Secrets, Visible, out var safe));
        Assert.Equal(1L, safe.Size);
        foreach (var g in new[] { singleton, empty })
        {
            Assert.Equal(0, g.ComputeDiagnosisDelay(Faults, Faults, out _));
            Assert.True(g.IsCodiagnosable(Faults, new[] { Faults }, out _));
            Assert.Equal(0, g.ComputeMinimumDetectionDelay(Visible, out _));
            Assert.True(g.IsDDetectable(new[] { (Start, Secret) }, Visible, out _));
            Assert.True(g.IsDelayedDetectable(Visible, 0, 0, out _));
        }
    }

    /// <summary>Disconnected fault and secret cycles cannot influence reachable unmarked behavior.</summary>
    [Fact]
    public void UnreachableCyclesAndMarkingDoNotChangeGeneratedLanguageChecks()
    {
        var g = Plant((Start, A, Start), (Other, F, Secret), (Secret, A, Secret));
        Assert.True(g.InfiniteStepOpacity(Secrets, Faults));
        Assert.True(g.StrongInfiniteStepOpacity(Secrets, Faults, out _));
        Assert.Equal(0, g.ComputeDiagnosisDelay(Faults, Faults, out _));
        Assert.Equal(0, g.ComputeMinimumDetectionDelay(Faults, out _));
        Assert.True(g.EnforceCurrentStateOpacity(Secrets, Faults, out var safe));
        Assert.True(AreLanguageEquivalent(g, safe));
    }

    /// <summary>Exhaustively compares split-wise and joint secrecy on a finite branching language.</summary>
    [Fact]
    public void FiniteRunDefinitionsAgreeForEverySecretSet()
    {
        var g = Plant((Start, U, Other), (Start, A, Secret), (Other, A, Public),
            (Secret, B, End), (Public, C, End), (Public, U, Secret));
        var states = g.States.ToArray();
        var edges = g.Transitions.ToLookup(t => t.Origin);
        var runs = new List<(string Word, List<(AbstractState State, int Time)> Visits)>();
        void Visit(AbstractState q, string word, List<(AbstractState, int)> history)
        {
            var visits = new List<(AbstractState, int)>(history) { (q, word.Length) };
            runs.Add((word, visits));
            foreach (var t in edges[q])
                Visit(t.Destination, t.Trigger == U ? word : word + t.Trigger.ToString(), visits);
        }
        Visit(Start, "", new());
        var observations = runs.GroupBy(run => run.Word).ToArray();
        for (var mask = 0; mask < (1 << states.Length); mask++)
        {
            var secret = states.Where((_, i) => (mask & (1 << i)) != 0).ToHashSet();
            var ordinary = observations.All(group => Enumerable.Range(0, group.Key.Length + 1)
                .All(time => group.Any(run => run.Visits.Any(v => v.Time == time && !secret.Contains(v.State)))));
            Assert.Equal(ordinary, g.InfiniteStepOpacity(secret, Hidden));
            for (var k = 0; k <= 2; k++)
            {
                var strong = observations.All(group => group.Any(run => run.Visits.All(v =>
                    group.Key.Length - v.Time > k || !secret.Contains(v.State))));
                Assert.Equal(strong, g.StrongKStepOpacity(secret, Hidden, k, out _));
                if (k == 2) Assert.Equal(strong, g.StrongInfiniteStepOpacity(secret, Hidden, out _));
            }
        }
    }

    /// <summary>Null collections are distinct from empty sets; null members are invalid.</summary>
    [Fact]
    public void NullArgumentsAreRejected()
    {
        var g = Plant();
        Assert.Throws<ArgumentNullException>(() => InfiniteStepOpacityAlgorithms.InfiniteStepOpacity(null!, Secrets, Hidden));
        Assert.Throws<ArgumentNullException>(() => g.StrongKStepOpacity(null!, Hidden, 1, out _));
        Assert.Throws<ArgumentNullException>(() => g.StrongInfiniteStepOpacity(Secrets, null!, out _));
        Assert.Throws<ArgumentNullException>(() => g.EnforceCurrentStateOpacity(null!, Visible, out _));
        Assert.Throws<ArgumentNullException>(() => g.EnforceInitialStateOpacity(Secrets, null!, out _));
        Assert.Throws<ArgumentNullException>(() => g.EnforceInitialStateOpacity(Secrets, Visible, null!, out _));
        Assert.Throws<ArgumentNullException>(() => g.ComputeDiagnosisDelay(null!, Hidden, out _));
        Assert.Throws<ArgumentNullException>(() => g.IsKDiagnosable(Faults, null!, 0, out _));
        Assert.Throws<ArgumentNullException>(() => g.IsCodiagnosable(Faults, null!, out _));
        Assert.Throws<ArgumentNullException>(() => g.IsCodiagnosable(Faults, new IEnumerable<AbstractEvent>[] { null! }, out _));
        Assert.Throws<ArgumentNullException>(() => g.IsDDetectable(null!, Visible, out _));
        Assert.Throws<ArgumentNullException>(() => g.ComputeMinimumDetectionDelay(null!, out _));
        Assert.Throws<ArgumentNullException>(() => DelayedDetectabilityAlgorithms.IsDelayedDetectable(null!, Visible, 0, 0, out _));
        Assert.Throws<ArgumentException>(() => g.InfiniteStepOpacity(new AbstractState[] { null! }, Hidden));
        Assert.Throws<ArgumentException>(() => g.ComputeDiagnosisDelay(Faults, new AbstractEvent[] { null! }, out _));
    }

    /// <summary>Invalid budgets, missing sites and invalid sets of origins have no mathematical interpretation.</summary>
    [Fact]
    public void InvalidBoundsSitesAndInitialStatesAreRejected()
    {
        var g = Plant();
        Assert.Throws<ArgumentOutOfRangeException>(() => g.StrongKStepOpacity(Secrets, Hidden, -1, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => g.IsKDiagnosable(Faults, Hidden, -1, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => g.IsDelayedDetectable(Visible, -1, 0, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => g.IsDelayedDetectable(Visible, 0, -1, out _));
        Assert.Throws<ArgumentException>(() => g.IsCodiagnosable(Faults, Array.Empty<IEnumerable<AbstractEvent>>(), out _));
        Assert.Throws<ArgumentException>(() => g.EnforceInitialStateOpacity(Secrets, Visible, new[] { Start, Other }, out _));
    }
}
