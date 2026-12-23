using System;
using System.Collections.Generic;
using System.Linq;
using UltraDES;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

[Trait("Area", "PrognosisAndActiveDiagnosis")]
public class FaultPrognosisAndActiveDiagnosisTests
{
    private static State[] MarkedStates(int count) =>
        Enumerable.Range(0, count).Select(i => new State($"q{i}", Marking.Marked)).ToArray();

    private static DFA CheckPrognosis(DFA plant, AbstractEvent fault, AbstractEvent[] observable, bool nonBlocking = false)
    {
        var faults = new[] { fault };
        Assert.False(plant.IsPredictable(faults, observable, out _));
        var supervisor = plant.SynthesizeActivePrognosableSupervisor(faults, observable, nonBlocking);
        Assert.True(supervisor.Size > 0);
        Assert.True(supervisor.IsControllable(plant));
        Assert.True(plant.IsNormal(supervisor, observable, out _));
        Assert.True(supervisor.IsPredictable(faults, observable, out _));
        return supervisor;
    }

    [Fact]
    public void ActivePrognosis_CE1_DisablesDeadlockInsteadOfRejectingInitialEstimate()
    {
        var b = new Event("b", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);
        var q = MarkedStates(2);
        var plant = new DFA(new Transition[] { (q[0], b, q[1]), (q[0], f, q[1]) }, q[0], "CE1");

        var sup = CheckPrognosis(plant, f, new[] { b });

        Assert.True(sup.TryExecute(new[] { f }, out _));
        Assert.False(sup.TryExecute(new[] { b }, out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ActivePrognosis_CE2_DrainsObligationAcrossUncontrollableSteps(bool live)
    {
        var a = new Event("a", Controllability.Controllable);
        var c = new Event("c", Controllability.Uncontrollable);
        var u = new Event("u", Controllability.Uncontrollable);
        var f = new Event("f", Controllability.Uncontrollable);
        var q = MarkedStates(5);
        var edges = new List<Transition>
        {
            (q[0], c, q[2]), (q[0], u, q[3]), (q[2], a, q[2]), (q[2], c, q[3]),
            (q[3], f, live ? q[4] : q[3])
        };
        if (live) edges.Add((q[4], c, q[4]));
        var plant = new DFA(edges, q[0], live ? "G_2live" : "CE2");

        var sup = CheckPrognosis(plant, f, new[] { a, c }, nonBlocking: live);

        Assert.True(sup.TryExecute(new[] { u, f }, out _));
        Assert.True(sup.TryExecute(new[] { c, c, f }, out _));
        // Only in the live plant can c also follow u f. The first a then rules out
        // faulted q4, crossing SCCs; another a would loop on the pending estimate.
        Assert.Equal(live, sup.TryExecute(new[] { c, a }, out _));
        Assert.False(sup.TryExecute(new[] { c, a, a }, out _));
        Assert.True(sup.TryExecute(new[] { u, f, live ? c : f }, out _));
    }

    [Fact]
    public void ActivePrognosis_CE3_KeepsEntryAndDisablesReturnToDeadlockRisk()
    {
        var a = new Event("a", Controllability.Uncontrollable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);
        var u = new Event("u", Controllability.Uncontrollable);
        var f = new Event("f", Controllability.Uncontrollable);
        var q = MarkedStates(4);
        var plant = new DFA(new Transition[]
        {
            (q[0], a, q[3]), (q[0], b, q[1]), (q[0], c, q[2]), (q[0], u, q[2]),
            (q[1], b, q[0]), (q[1], f, q[2]), (q[2], a, q[0])
        }, q[0], "CE3");

        var sup = CheckPrognosis(plant, f, new[] { a, b, c });

        Assert.True(sup.TryExecute(new[] { b, f }, out _));
        Assert.False(sup.TryExecute(new[] { b, b }, out _));
    }

    [Fact]
    public void ActivePrognosis_CE4_KeepsPreBoundaryLoopAndFaultEntry()
    {
        var a = new Event("a", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);
        var u = new Event("u", Controllability.Uncontrollable);
        var f = new Event("f", Controllability.Uncontrollable);
        var q = MarkedStates(3);
        var plant = new DFA(new Transition[]
        {
            (q[0], a, q[1]), (q[0], c, q[0]), (q[0], u, q[2]), (q[1], c, q[1]), (q[1], f, q[0])
        }, q[0], "CE4");

        var sup = CheckPrognosis(plant, f, new[] { a, c }, nonBlocking: true);

        Assert.True(sup.TryExecute(new[] { a, f }, out _));
        Assert.True(sup.TryExecute(new[] { c, c, a, f }, out _));
        Assert.False(sup.TryExecute(new[] { a, c }, out _));
    }

    [Fact]
    public void ActivePrognosis_EqualRankPendingStates_KeepsCrossSccEdgeAndDisablesLoops()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);
        var q = MarkedStates(2);
        var plant = new DFA(new Transition[]
        {
            (q[0], a, q[1]), (q[0], c, q[0]), (q[0], f, q[0]), (q[1], b, q[1]), (q[1], f, q[1])
        }, q[0], "EqualRank");

        var sup = CheckPrognosis(plant, f, new[] { a, b, c });

        Assert.True(sup.TryExecute(new[] { a }, out var afterA));
        Assert.True(sup.TryExecute(new[] { a, f }, out var afterFault));
        Assert.Equal(afterA, afterFault);
        Assert.False(sup.TryExecute(new[] { c }, out _));
        Assert.False(sup.TryExecute(new[] { a, b }, out _));
    }

    [Fact]
    public void ActiveDiagnosis_D1_PreservesExitUntilPostFaultBound()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Uncontrollable);
        var u = new Event("u", Controllability.Uncontrollable);
        var f = new Event("f", Controllability.Uncontrollable);
        var q = MarkedStates(7);
        var plant = new DFA(new Transition[]
        {
            (q[0], u, q[1]), (q[0], f, q[2]), (q[1], a, q[3]), (q[3], b, q[1]),
            (q[2], a, q[4]), (q[4], b, q[2]), (q[3], c, q[5]), (q[4], c, q[6])
        }, q[0], "D1");
        var obs = new[] { a, b, c };
        var hidden = new[] { u, f };
        var faults = new[] { f };
        Assert.Null(plant.ComputeDiagnosisDelay(faults, hidden, out _));

        var sup = plant.SynthesizeActiveDiagnosableSupervisor(faults, obs, nonBlocking: false);

        Assert.True(sup.Size > 0);
        Assert.True(sup.IsControllable(plant));
        Assert.True(plant.IsNormal(sup, obs, out _));
        Assert.NotNull(sup.ComputeDiagnosisDelay(faults, hidden, out _));
        Assert.True(sup.TryExecute(new[] { u, a, c }, out _));
        // The four estimates are initial, after a, after ab, and after ac. After aba,
        // uncontrollable c would keep the estimate uncertain at the fourth step.
        Assert.True(sup.TryExecute(new[] { f, a, b }, out _));
        Assert.False(sup.TryExecute(new[] { f, a, b, a }, out _));
    }

    [Fact]
    public void ActiveDiagnosis_FreshFaultAfterNormalLoop_ResetsDelayDuringSynthesis()
    {
        var a = new Event("a", Controllability.Uncontrollable);
        var b = new Event("b", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);
        var q = MarkedStates(4);
        var plant = new DFA(new Transition[]
        {
            (q[0], a, q[0]), (q[0], f, q[1]), (q[0], b, q[2]), (q[1], b, q[3]),
            (q[2], b, q[2]), (q[3], b, q[3])
        }, q[0], "FreshFault");

        var sup = plant.SynthesizeActiveDiagnosableSupervisor(new[] { f }, new[] { a, b }, false);

        // With two estimates, only the second ambiguous post-fault b is forbidden.
        Assert.True(sup.TryExecute(new[] { a, a, a, f, b }, out _));
        Assert.False(sup.TryExecute(new[] { f, b, b }, out _));
        Assert.NotNull(sup.ComputeDiagnosisDelay(new[] { f }, new[] { f }, out _));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ActivePrognosis_ObservableFault_RequiresWinningFullEstimate(bool controllable)
    {
        var a = new Event("a", Controllability.Uncontrollable);
        var f = new Event("f", controllable ? Controllability.Controllable : Controllability.Uncontrollable);
        var q = MarkedStates(2);
        var plant = new DFA(new Transition[] { (q[0], a, q[0]), (q[0], f, q[1]) }, q[0], "VisibleFault");

        var sup = plant.SynthesizeActivePrognosableSupervisor(new[] { f }, new[] { a, f }, false);

        if (!controllable) Assert.Equal(0, sup.Size);
        else
        {
            Assert.True(sup.TryExecute(new[] { a, a }, out _));
            Assert.False(sup.TryExecute(new[] { f }, out _));
            Assert.True(sup.IsPredictable(new[] { f }, new[] { a, f }, out _));
        }
    }

    [Fact]
    public void ActivePrognosis_OptionalFaultWithWinningEstimate_DisablesCompetingLoop()
    {
        var a = new Event("a", Controllability.Controllable);
        var f = new Event("f", Controllability.Controllable);
        var q = MarkedStates(2);
        var plant = new DFA(new Transition[] { (q[0], a, q[0]), (q[0], f, q[1]) }, q[0], "OptionalFault");

        var sup = CheckPrognosis(plant, f, new[] { a, f });

        Assert.True(sup.TryExecute(new[] { f }, out _));
        Assert.False(sup.TryExecute(new[] { a }, out _));
    }

    [Fact]
    public void ActiveDiagnosis_NormalLoopBeforeFault_PreservesEntireLanguage()
    {
        var a = new Event("a", Controllability.Uncontrollable);
        var b = new Event("b", Controllability.Uncontrollable);
        var f = new Event("f", Controllability.Uncontrollable);
        var q = MarkedStates(3);
        var plant = new DFA(new Transition[]
        {
            (q[0], a, q[0]), (q[0], f, q[1]), (q[1], b, q[2]), (q[2], b, q[2])
        }, q[0], "NormalLoop");
        Assert.NotNull(plant.ComputeDiagnosisDelay(new[] { f }, new[] { f }, out _));

        var sup = plant.SynthesizeActiveDiagnosableSupervisor(new[] { f }, new[] { a, b });

        Assert.True(plant.IsGeneratedLanguageEquivalent(sup));
    }

    [Fact]
    public void ActiveSynthesis_UnavoidableHiddenCycles_ReturnsEmptyForBothProperties()
    {
        var u = new Event("u", Controllability.Uncontrollable);
        var f = new Event("f", Controllability.Uncontrollable);
        var q = MarkedStates(2);
        var plant = new DFA(new Transition[]
        {
            (q[0], u, q[0]), (q[0], f, q[1]), (q[1], u, q[1])
        }, q[0], "HiddenCycles");
        var obs = Array.Empty<AbstractEvent>();

        Assert.Equal(0, plant.SynthesizeActivePrognosableSupervisor(new[] { f }, obs, false).Size);
        Assert.Equal(0, plant.SynthesizeActiveDiagnosableSupervisor(new[] { f }, obs, false).Size);
    }

    [Fact]
    public void ClassifyPrognosisStates_PartitionsNonFaultyStatesIntoBoundaryIndicatorAndNonIndicator()
    {
        // q0 -b-> q0 (non-indicator cycle)
        // q0 -a-> q1 -c-> q2 -f-> q3 -d-> q3 (q1, q2 are indicator; q2 is boundary)
        // q0 -h-> q4 (true deadlock in G -> non-indicator)
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);
        var d = new Event("d", Controllability.Controllable);
        var h = new Event("h", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);

        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Unmarked);
        var q3 = new State("q3", Marking.Marked);
        var q4 = new State("q4", Marking.Marked);

        var plant = new DFA(new Transition[]
        {
            (q0, b, q0),
            (q0, a, q1),
            (q1, c, q2),
            (q2, f, q3),
            (q3, d, q3),
            (q0, h, q4)
        }, q0, "ClassifyPlant");

        var cls = plant.ClassifyPrognosisStates(new AbstractEvent[] { f });

        Assert.Equal(4, cls.NonFaultyStates.Count);
        Assert.Contains(q0, cls.NonIndicatorStates);
        Assert.Contains(q4, cls.NonIndicatorStates);
        Assert.Contains(q1, cls.IndicatorStates);
        Assert.Contains(q2, cls.IndicatorStates);
        Assert.Single(cls.BoundaryStates);
        Assert.Contains(q2, cls.BoundaryStates);
        Assert.DoesNotContain(q3, cls.NonFaultyStates);
    }

    [Fact]
    public void CentralizedPredictability_PredictablePlant_VerifierAndTestAutomatonAgreeWithExactHorizon()
    {
        // q0 -b-> q0 (NI), q0 -a-> q1 -c-> q2 -f-> q3 -d-> q3
        // Observable: {a, b, c, d}; Fault: {f}
        // Observing 'a' transitions into indicator state q1, 1 step (event 'c') before fault 'f'.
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
        }, q0, "Predictable1");

        AbstractEvent[] faults = { f };
        AbstractEvent[] obs = { a, b, c, d };

        Assert.True(plant.IsPredictable(faults, obs, out var w1, PrognosisVerificationMethod.Verifier));
        Assert.Empty(w1);
        Assert.True(plant.IsPrognosable(faults, obs, out var w2, PrognosisVerificationMethod.TestAutomaton));
        Assert.Empty(w2);

        var horizon = plant.ComputePredictionHorizon(faults, obs, out var hw);
        Assert.Equal(1, horizon);
        Assert.Equal(new AbstractEvent[] { a, c }, hw);

        Assert.True(plant.IsKPredictable(faults, obs, 0, out _));
        Assert.True(plant.IsKPredictable(faults, obs, 1, out _));
        Assert.False(plant.IsKPredictable(faults, obs, 2, out var k2Witness));
        Assert.Equal(new AbstractEvent[] { a, c }, k2Witness);

        // Online predictor trace simulation.
        var predictor = plant.BuildFaultPredictor(faults, obs);
        Assert.Equal(FaultPredictionStatus.Safe, predictor.Evaluate(Array.Empty<AbstractEvent>(), out var s0));
        Assert.Equal(FaultPredictionStatus.Safe, predictor.GetStatus(s0));
        Assert.Equal(FaultPredictionStatus.Safe, predictor.Evaluate(new AbstractEvent[] { b, b }, out _));
        Assert.Equal(FaultPredictionStatus.FaultPredicted, predictor.Evaluate(new AbstractEvent[] { b, a }, out _));
        Assert.Equal(FaultPredictionStatus.FaultPredicted, predictor.Evaluate(new AbstractEvent[] { b, a, c }, out _));
        Assert.Equal(FaultPredictionStatus.FaultOccurred, predictor.Evaluate(new AbstractEvent[] { b, a, c, f, d }, out _));
    }

    [Fact]
    public void CentralizedPredictability_UnobservablePrefixToFault_IsNotPredictable()
    {
        // q0 -b-> q0 (NI), q0 -u-> q1 -f-> q2 -d-> q2; u and f unobservable.
        // Boundary trace s = u has P(u) = epsilon = P(epsilon), and q0 is non-indicator.
        var b = new Event("b", Controllability.Controllable);
        var u = new Event("u", Controllability.Uncontrollable);
        var f = new Event("f", Controllability.Uncontrollable);
        var d = new Event("d", Controllability.Controllable);

        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Marked);

        var plant = new DFA(new Transition[]
        {
            (q0, b, q0),
            (q0, u, q1),
            (q1, f, q2),
            (q2, d, q2)
        }, q0, "NonPredictable");

        AbstractEvent[] faults = { f };
        AbstractEvent[] obs = { b, d };

        Assert.False(plant.IsPredictable(faults, obs, out var w1, PrognosisVerificationMethod.Verifier));
        Assert.Equal(new AbstractEvent[] { u }, w1);
        Assert.False(plant.IsPredictable(faults, obs, out var w2, PrognosisVerificationMethod.TestAutomaton));
        Assert.Equal(new AbstractEvent[] { u }, w2);
        Assert.Null(plant.ComputePredictionHorizon(faults, obs, out _));
        Assert.False(plant.IsKPredictable(faults, obs, 0, out _));
    }

    [Fact]
    public void CentralizedPredictability_InitialIndicatorAndNoFaultEdgeCases()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Marked);

        // Initial state q0 itself is an indicator state (every path hits f after a, b).
        var inevitable = new DFA(new Transition[]
        {
            (q0, a, q1),
            (q1, b, q2),
            (q2, f, q2)
        }, q0, "AlwaysFault");

        Assert.True(inevitable.IsPredictable(new AbstractEvent[] { f }, Array.Empty<AbstractEvent>(), out _));
        Assert.Equal(2, inevitable.ComputePredictionHorizon(new AbstractEvent[] { f }, Array.Empty<AbstractEvent>(), out _));
        Assert.True(inevitable.IsKPredictable(new AbstractEvent[] { f }, Array.Empty<AbstractEvent>(), 2, out _));
        Assert.False(inevitable.IsKPredictable(new AbstractEvent[] { f }, Array.Empty<AbstractEvent>(), 3, out _));

        // No fault reachable at all -> vacuously predictable with horizon int.MaxValue.
        var faultFree = new DFA(new Transition[] { (q0, a, q0) }, q0, "FaultFree");
        Assert.True(faultFree.IsPredictable(new AbstractEvent[] { f }, new AbstractEvent[] { a }, out _));
        Assert.Equal(int.MaxValue, faultFree.ComputePredictionHorizon(new AbstractEvent[] { f }, new AbstractEvent[] { a }, out _));
    }

    [Fact]
    public void DecentralizedCopredictability_NeitherSitePredictableAlone_ButDisjunctiveSitesAreCopredictable()
    {
        // Classic decentralized disjunctive prediction separation (Barcelos & Basilio, Automatica 2023):
        // q0 -n-> q0 (NI loop)
        // Branch 1: q0 -a1-> q1 -c-> q2 -f-> qF -d-> qF   (site 1 sees a1; site 2 does NOT see a1)
        // Branch 2: q0 -a2-> q3 -c-> q4 -f-> qF           (site 2 sees a2; site 1 does NOT see a2)
        // Neither site alone can predict both branches, because:
        // - Site 1 (obs = {a1, n, d}) misses a2 (and c is unobservable), so Branch 2 has P1(a2 c) = eps = P1(eps).
        // - Site 2 (obs = {a2, n, d}) misses a1, so Branch 1 has P2(a1 c) = eps = P2(eps).
        // Together (disjunctive), Site 1 predicts Branch 1 at a1 (1 step before f) and Site 2 predicts Branch 2 at a2 (1 step before f)!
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
        AbstractEvent[] site1Obs = { a1, n, d };
        AbstractEvent[] site2Obs = { a2, n, d };
        IReadOnlyList<IEnumerable<AbstractEvent>> sites = new IEnumerable<AbstractEvent>[] { site1Obs, site2Obs };

        // Neither site alone is predictable.
        Assert.False(plant.IsPredictable(faults, site1Obs, out _));
        Assert.False(plant.IsPredictable(faults, site2Obs, out _));

        // Disjunctive 2-site system IS copredictable (both Verifier and TestAutomaton agree).
        Assert.True(plant.IsCopredictable(faults, sites, out var w1, PrognosisVerificationMethod.Verifier));
        Assert.Empty(w1);
        Assert.True(plant.IsCopredictable(faults, sites, out var w2, PrognosisVerificationMethod.TestAutomaton));
        Assert.Empty(w2);

        // Exact K-coprediction horizon is 1 (event 'c' occurs between prediction and fault on both branches).
        Assert.Equal(1, plant.ComputeCopredictionHorizon(faults, sites, out _));
        Assert.True(plant.IsKCopredictable(faults, sites, 1, out _));
        Assert.False(plant.IsKCopredictable(faults, sites, 2, out var k2w));
        Assert.Equal(2, k2w.Count);

        // Synthesize and simulate online disjunctive predictors.
        var disj = plant.BuildDisjunctiveFaultPredictors(faults, sites);
        Assert.Equal(2, disj.LocalPredictors.Count);

        var rSafe = disj.Evaluate(new AbstractEvent[] { n });
        Assert.Equal(FaultPredictionStatus.Safe, rSafe.Decision);
        Assert.Empty(rSafe.PredictingSites);

        var rBranch1 = disj.Evaluate(new AbstractEvent[] { n, a1 });
        Assert.Equal(FaultPredictionStatus.FaultPredicted, rBranch1.Decision);
        Assert.Equal(new[] { 0 }, rBranch1.PredictingSites);
        Assert.Equal(FaultPredictionStatus.FaultPredicted, rBranch1.SiteStatuses[0]);
        Assert.Equal(FaultPredictionStatus.Safe, rBranch1.SiteStatuses[1]);

        var rBranch2 = disj.Evaluate(new AbstractEvent[] { n, a2 });
        Assert.Equal(FaultPredictionStatus.FaultPredicted, rBranch2.Decision);
        Assert.Equal(new[] { 1 }, rBranch2.PredictingSites);
        Assert.Equal(FaultPredictionStatus.Safe, rBranch2.SiteStatuses[0]);
        Assert.Equal(FaultPredictionStatus.FaultPredicted, rBranch2.SiteStatuses[1]);
    }

    [Fact]
    public void DecentralizedCopredictability_CommonUnobservableBranch_IsNotCopredictable()
    {
        var n = new Event("n", Controllability.Controllable);
        var u = new Event("u", Controllability.Uncontrollable);
        var f = new Event("f", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var qF = new State("qF", Marking.Marked);

        var plant = new DFA(new Transition[]
        {
            (q0, n, q0),
            (q0, u, q1),
            (q1, f, qF),
            (qF, n, qF)
        }, q0, "NonCopred");

        IReadOnlyList<IEnumerable<AbstractEvent>> sites = new IEnumerable<AbstractEvent>[]
        {
            new AbstractEvent[] { n },
            new AbstractEvent[] { n }
        };

        Assert.False(plant.IsCopredictable(new AbstractEvent[] { f }, sites, out var w1, PrognosisVerificationMethod.Verifier));
        Assert.Equal(new AbstractEvent[] { u }, w1);
        Assert.False(plant.IsCopredictable(new AbstractEvent[] { f }, sites, out var w2, PrognosisVerificationMethod.TestAutomaton));
        Assert.Equal(new AbstractEvent[] { u }, w2);
        Assert.Null(plant.ComputeCopredictionHorizon(new AbstractEvent[] { f }, sites, out _));
    }

    [Fact]
    public void WeakPrognosability_SeparatesFromStrongPrognosability()
    {
        // Plant with TWO fault branches:
        // Branch A (predictable): q0 -w-> q1 -f-> qF -d-> qF   ('w' is observable warning)
        // Branch B (unpredictable): q0 -u-> q2 -f-> qF         ('u' is unobservable)
        // q0 -n-> q0 (NI cycle)
        // Strong prognosability FAILS (due to Branch B), but Weak prognosability HOLDS (due to Branch A)!
        var n = new Event("n", Controllability.Controllable);
        var w = new Event("w", Controllability.Controllable);
        var u = new Event("u", Controllability.Uncontrollable);
        var d = new Event("d", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);

        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Unmarked);
        var qF = new State("qF", Marking.Marked);

        var plant = new DFA(new Transition[]
        {
            (q0, n, q0),
            (q0, w, q1), (q1, f, qF),
            (q0, u, q2), (q2, f, qF),
            (qF, d, qF)
        }, q0, "WeakOnly");

        AbstractEvent[] faults = { f };
        AbstractEvent[] obs = { n, w, d };

        Assert.False(plant.IsPredictable(faults, obs, out _));
        Assert.True(plant.IsWeaklyPrognosable(faults, obs, out var weakWitness));
        Assert.Equal(new AbstractEvent[] { w }, weakWitness);

        // Remove Branch A -> neither strongly nor weakly prognosable.
        var notEvenWeak = new DFA(new Transition[]
        {
            (q0, n, q0),
            (q0, u, q2), (q2, f, qF),
            (qF, d, qF)
        }, q0, "NotWeak");

        Assert.False(notEvenWeak.IsPredictable(faults, obs, out _));
        Assert.False(notEvenWeak.IsWeaklyPrognosable(faults, obs, out var emptyWitness));
        Assert.Empty(emptyWitness);
    }

    [Fact]
    public void ActiveDiagnosis_ControllableAmbiguousCycle_SynthesizesControllableNormalNonblockingDiagnosableSupervisor()
    {
        // Classic Sampath non-diagnosable plant:
        // q0 -a-> q0 (controllable & observable loop in uncertain estimate)
        // q0 -f-> q1 -a-> q1 (indeterminate cycle on 'a')
        // q0 -ok-> q2 (marked safe branch), q1 -alarm-> q3 (marked faulty branch)
        var a = new Event("a", Controllability.Controllable);
        var ok = new Event("ok", Controllability.Controllable);
        var alarm = new Event("alarm", Controllability.Uncontrollable);
        var f = new Event("f", Controllability.Uncontrollable);

        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Marked);
        var q3 = new State("q3", Marking.Marked);

        var plant = new DFA(new Transition[]
        {
            (q0, a, q0),
            (q0, f, q1),
            (q1, a, q1),
            (q0, ok, q2),
            (q1, alarm, q3)
        }, q0, "NonDiagPlant");

        AbstractEvent[] faults = { f };
        AbstractEvent[] obs = { a, ok, alarm };
        AbstractEvent[] unobs = { f };

        // Uncontrolled plant is NOT diagnosable.
        Assert.Null(QuantitativeDiagnosabilityAlgorithms.ComputeDiagnosisDelay(plant, faults, unobs, out _));

        // Synthesize active diagnosable supervisor.
        var sup = plant.SynthesizeActiveDiagnosableSupervisor(faults, obs, nonBlocking: true);

        Assert.True(sup.Size > 0);
        Assert.True(sup.IsControllable(plant));
        Assert.True(plant.IsNormal(sup, obs, out _));
        Assert.Equal(sup.Size, sup.Trim.Size);
        Assert.NotNull(QuantitativeDiagnosabilityAlgorithms.ComputeDiagnosisDelay(sup, faults, unobs, out _));
    }

    [Fact]
    public void ActiveDiagnosis_UncontrollableAmbiguousBranch_DisablesEntryControllably()
    {
        // q0 -bad-> q1 (controllable entry into an uncontrollable indeterminate b-cycle)
        // q1 -b-> q1, q1 -f-> q2 -b-> q2 (b uncontrollable & observable)
        // q0 -good-> q3 (marked safe branch)
        var bad = new Event("bad", Controllability.Controllable);
        var good = new Event("good", Controllability.Controllable);
        var b = new Event("b", Controllability.Uncontrollable);
        var f = new Event("f", Controllability.Uncontrollable);

        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Marked);
        var q2 = new State("q2", Marking.Marked);
        var q3 = new State("q3", Marking.Marked);

        var plant = new DFA(new Transition[]
        {
            (q0, bad, q1),
            (q1, b, q1),
            (q1, f, q2),
            (q2, b, q2),
            (q0, good, q3)
        }, q0, "UnctrlLoopPlant");

        AbstractEvent[] faults = { f };
        AbstractEvent[] obs = { bad, good, b };
        AbstractEvent[] unobs = { f };

        Assert.Null(QuantitativeDiagnosabilityAlgorithms.ComputeDiagnosisDelay(plant, faults, unobs, out _));

        var sup = plant.SynthesizeActiveDiagnosableSupervisor(faults, obs, nonBlocking: true);

        Assert.True(sup.Size > 0);
        Assert.True(sup.IsControllable(plant));
        Assert.True(plant.IsNormal(sup, obs, out _));
        Assert.Equal(sup.Size, sup.Trim.Size);
        Assert.NotNull(QuantitativeDiagnosabilityAlgorithms.ComputeDiagnosisDelay(sup, faults, unobs, out _));
        // The 'good' branch is preserved while 'bad' is disabled.
        Assert.Contains(sup.Transitions, t => t.Trigger == good);
        Assert.DoesNotContain(sup.Transitions, t => t.Trigger == bad);
    }

    [Fact]
    public void ActivePrognosis_NonPrognosablePlant_SynthesizesControllableNormalNonblockingPrognosableSupervisor()
    {
        // q0 -bad-> q1 (q1 has NI cycle q1 -n-> q1 AND unobservable fault entry q1 -u-> q2 -f-> q3)
        // q0 -good-> q4 -w-> q5 -f-> q6 (predictable fault branch after observing w; q4 -n-> q4 NI loop)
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
            (q0, bad, q1),
            (q1, n, q1),
            (q1, u, q2),
            (q2, f, q3),
            (q0, good, q4),
            (q4, n, q4),
            (q4, w, q5),
            (q5, f, q6)
        }, q0, "NonProgPlant");

        AbstractEvent[] faults = { f };
        AbstractEvent[] obs = { bad, good, n, w };

        // Uncontrolled plant is NOT prognosable.
        Assert.False(plant.IsPredictable(faults, obs, out _));

        // Synthesize active prognosable supervisor.
        var sup = plant.SynthesizeActivePrognosableSupervisor(faults, obs, nonBlocking: true);

        Assert.True(sup.Size > 0);
        Assert.True(sup.IsControllable(plant));
        Assert.True(plant.IsNormal(sup, obs, out _));
        Assert.Equal(sup.Size, sup.Trim.Size);
        Assert.True(sup.IsPredictable(faults, obs, out _));
        // Preserves the predictable 'good' branch and forbids the unpredictable 'bad' branch.
        Assert.Contains(sup.Transitions, t => t.Trigger == good);
        Assert.Contains(sup.Transitions, t => t.Trigger == w);
        Assert.DoesNotContain(sup.Transitions, t => t.Trigger == bad);

        // Also test prefix-closed mode (nonBlocking: false).
        var supPrefix = plant.SynthesizeActivePrognosableSupervisor(faults, obs, nonBlocking: false);
        Assert.True(supPrefix.Size > 0);
        Assert.True(supPrefix.IsControllable(plant));
        Assert.True(plant.IsNormal(supPrefix, obs, out _));
        Assert.True(supPrefix.IsPredictable(faults, obs, out _));
    }

    [Fact]
    public void ActiveDiagnosisAndPrognosis_ModularPlants_EnforcePropertiesOnComposedSystem()
    {
        // Component 1: selects mode 'bad' or 'good'
        // Component 2: under 'bad', enters unobservable fault + ambiguous loop; under 'good', safe observable warning -> fault.
        var bad = new Event("bad", Controllability.Controllable);
        var good = new Event("good", Controllability.Controllable);
        var tick = new Event("tick", Controllability.Uncontrollable);
        var warn = new Event("warn", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);

        var m0 = new State("m0", Marking.Marked);
        var m1 = new State("m1", Marking.Marked);
        var g1 = new DFA(new Transition[]
        {
            (m0, bad, m1),
            (m0, good, m1)
        }, m0, "ModeSelector");

        var s0 = new State("s0", Marking.Marked);
        var sBad = new State("sBad", Marking.Marked);
        var sBadF = new State("sBadF", Marking.Marked);
        var sGood = new State("sGood", Marking.Marked);
        var sWarn = new State("sWarn", Marking.Unmarked);
        var sGoodF = new State("sGoodF", Marking.Marked);
        var g2 = new DFA(new Transition[]
        {
            (s0, bad, sBad),
            (sBad, tick, sBad),
            (sBad, f, sBadF),
            (sBadF, tick, sBadF),
            (s0, good, sGood),
            (sGood, warn, sWarn),
            (sWarn, f, sGoodF)
        }, s0, "ProcessUnit");

        var composed = DFA.ParallelComposition(g1.Clone(), g2.Clone());
        AbstractEvent[] faults = { f };
        AbstractEvent[] obs = { bad, good, tick, warn };
        AbstractEvent[] unobs = { f };

        Assert.Null(QuantitativeDiagnosabilityAlgorithms.ComputeDiagnosisDelay(composed, faults, unobs, out _));
        Assert.False(composed.IsPredictable(faults, obs, out _));

        var supDiag = ActiveDiagnosisPrognosisAlgorithms.SynthesizeActiveDiagnosableSupervisor(
            new[] { g1, g2 }, faults, obs, nonBlocking: true);
        Assert.True(supDiag.Size > 0);
        Assert.True(supDiag.IsControllable(composed));
        Assert.True(composed.IsNormal(supDiag, obs, out _));
        Assert.NotNull(QuantitativeDiagnosabilityAlgorithms.ComputeDiagnosisDelay(supDiag, faults, unobs, out _));

        var supProg = ActiveDiagnosisPrognosisAlgorithms.SynthesizeActivePrognosableSupervisor(
            new[] { g1, g2 }, faults, obs, nonBlocking: true);
        Assert.True(supProg.Size > 0);
        Assert.True(supProg.IsControllable(composed));
        Assert.True(composed.IsNormal(supProg, obs, out _));
        Assert.True(supProg.IsPredictable(faults, obs, out _));
    }

    [Fact]
    public void InputValidation_ThrowsExpectedExceptions()
    {
        var a = new Event("a", Controllability.Controllable);
        var q0 = new State("q0", Marking.Marked);
        var g = new DFA(new Transition[] { (q0, a, q0) }, q0, "G");

        Assert.Throws<ArgumentNullException>(() => ((DFA)null!).IsPredictable(Array.Empty<AbstractEvent>(), Array.Empty<AbstractEvent>(), out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => g.IsKPredictable(Array.Empty<AbstractEvent>(), Array.Empty<AbstractEvent>(), -1, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => g.IsKCopredictable(Array.Empty<AbstractEvent>(), new IEnumerable<AbstractEvent>[] { Array.Empty<AbstractEvent>() }, -1, out _));
        Assert.Throws<ArgumentException>(() => g.IsCopredictable(Array.Empty<AbstractEvent>(), Array.Empty<IEnumerable<AbstractEvent>>(), out _));
        Assert.Throws<ArgumentException>(() => g.IsPredictable(new AbstractEvent[] { null! }, Array.Empty<AbstractEvent>(), out _));
    }

    [Fact]
    public void ActiveDiagnosis_UnobservableIndeterminateCycle_ForbidsUncertainState()
    {
        // q0 -bad-> q1 (controllable entry into an unobservable faulty cycle q1 -f-> q2 -u-> q2 with q1 -u-> q1)
        // q0 -safe-> q3 (marked safe branch)
        var bad = new Event("bad", Controllability.Controllable);
        var safe = new Event("safe", Controllability.Controllable);
        var u = new Event("u", Controllability.Uncontrollable);
        var f = new Event("f", Controllability.Uncontrollable);

        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Marked);
        var q2 = new State("q2", Marking.Marked);
        var q3 = new State("q3", Marking.Marked);

        var plant = new DFA(new Transition[]
        {
            (q0, bad, q1),
            (q1, u, q1),
            (q1, f, q2),
            (q2, u, q2),
            (q0, safe, q3)
        }, q0, "UnobsCyclePlant");

        AbstractEvent[] faults = { f };
        AbstractEvent[] obs = { bad, safe };
        AbstractEvent[] unobs = { u, f };

        Assert.Null(QuantitativeDiagnosabilityAlgorithms.ComputeDiagnosisDelay(plant, faults, unobs, out _));

        var sup = plant.SynthesizeActiveDiagnosableSupervisor(faults, obs, nonBlocking: true);
        Assert.True(sup.Size > 0);
        Assert.True(sup.IsControllable(plant));
        Assert.True(plant.IsNormal(sup, obs, out _));
        Assert.NotNull(QuantitativeDiagnosabilityAlgorithms.ComputeDiagnosisDelay(sup, faults, unobs, out _));
        Assert.Contains(sup.Transitions, t => t.Trigger == safe);
        Assert.DoesNotContain(sup.Transitions, t => t.Trigger == bad);
    }

    [Fact]
    public void ActiveDiagnosis_UnavoidableIndeterminateCycleAtInitialState_ReturnsEmptySupervisor()
    {
        // Uncontrollable indeterminate cycle directly at q0 with no controllable escape.
        var b = new Event("b", Controllability.Uncontrollable);
        var f = new Event("f", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Marked);

        var plant = new DFA(new Transition[]
        {
            (q0, b, q0),
            (q0, f, q1),
            (q1, b, q1)
        }, q0, "UnfixablePlant");

        var sup = plant.SynthesizeActiveDiagnosableSupervisor(new AbstractEvent[] { f }, new AbstractEvent[] { b }, nonBlocking: true);
        Assert.Equal(0, sup.Size);
    }

    [Fact]
    public void ActivePrognosis_WithLegalSpecification_SatisfiesSpecAndPrognosability()
    {
        // q0 -bad-> q1 (unpredictable fault)
        // q0 -good1-> q2 -w-> q3 -f-> q4 (predictable fault, allowed by spec)
        // q0 -good2-> q5 (forbidden by spec)
        var bad = new Event("bad", Controllability.Controllable);
        var good1 = new Event("good1", Controllability.Controllable);
        var good2 = new Event("good2", Controllability.Controllable);
        var n = new Event("n", Controllability.Controllable);
        var w = new Event("w", Controllability.Controllable);
        var u = new Event("u", Controllability.Uncontrollable);
        var f = new Event("f", Controllability.Uncontrollable);

        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Marked);
        var q1b = new State("q1b", Marking.Unmarked);
        var q1f = new State("q1f", Marking.Marked);
        var q2 = new State("q2", Marking.Marked);
        var q3 = new State("q3", Marking.Unmarked);
        var q4 = new State("q4", Marking.Marked);
        var q5 = new State("q5", Marking.Marked);

        var plant = new DFA(new Transition[]
        {
            (q0, bad, q1), (q1, n, q1), (q1, u, q1b), (q1b, f, q1f),
            (q0, good1, q2), (q2, n, q2), (q2, w, q3), (q3, f, q4),
            (q0, good2, q5)
        }, q0, "PlantWithSpec");

        // Legal specification forbids good2.
        var s0 = new State("s0", Marking.Marked);
        var spec = new DFA(new Transition[]
        {
            (s0, bad, s0), (s0, good1, s0), (s0, n, s0), (s0, w, s0), (s0, u, s0), (s0, f, s0)
        }, s0, "ForbidGood2");

        AbstractEvent[] faults = { f };
        AbstractEvent[] obs = { bad, good1, good2, n, w };

        var sup = plant.SynthesizeActivePrognosableSupervisor(faults, obs, nonBlocking: true, specification: spec);

        Assert.True(sup.Size > 0);
        Assert.True(sup.IsControllable(plant));
        Assert.True(plant.IsNormal(sup, obs, out _));
        Assert.True(sup.IsPredictable(faults, obs, out _));
        Assert.Contains(sup.Transitions, t => t.Trigger == good1);
        Assert.DoesNotContain(sup.Transitions, t => t.Trigger == bad);
        Assert.DoesNotContain(sup.Transitions, t => t.Trigger == good2);
    }

    [Fact]
    public void WeakPrognosability_StrongImpliesWeak_AndVacuousWhenNoFault()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Marked);

        var strong = new DFA(new Transition[]
        {
            (q0, b, q0),
            (q0, a, q1),
            (q1, f, q2)
        }, q0, "StrongProg");

        Assert.True(strong.IsPredictable(new AbstractEvent[] { f }, new AbstractEvent[] { a, b }, out _));
        Assert.True(strong.IsWeaklyPrognosable(new AbstractEvent[] { f }, new AbstractEvent[] { a, b }, out var w));
        Assert.Equal(new AbstractEvent[] { a }, w);

        var noFault = new DFA(new Transition[] { (q0, b, q0) }, q0, "NoFault");
        Assert.True(noFault.IsWeaklyPrognosable(new AbstractEvent[] { f }, new AbstractEvent[] { b }, out var empty));
        Assert.Empty(empty);
    }

    [Fact]
    public void DecentralizedKCopredictability_ThreeSitesWithDifferentHorizons_ComputesMinimumHorizon()
    {
        // Branch 1 (site 1 sees a1): q0 -a1-> q1 -c-> q2 -c-> q3 -f-> qF  (horizon 2)
        // Branch 2 (site 2 sees a2): q0 -a2-> q4 -c-> q5 -f-> qF         (horizon 1)
        // Branch 3 (site 3 sees a3): q0 -a3-> q6 -f-> qF                 (horizon 0)
        // Overall minimum coprediction horizon across all branches is 0 (0-copredictable, not 1-copredictable).
        var n = new Event("n", Controllability.Controllable);
        var a1 = new Event("a1", Controllability.Controllable);
        var a2 = new Event("a2", Controllability.Controllable);
        var a3 = new Event("a3", Controllability.Controllable);
        var c = new Event("c", Controllability.Uncontrollable);
        var f = new Event("f", Controllability.Uncontrollable);

        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1"); var q2 = new State("q2"); var q3 = new State("q3");
        var q4 = new State("q4"); var q5 = new State("q5");
        var q6 = new State("q6");
        var qF = new State("qF", Marking.Marked);

        var plant = new DFA(new Transition[]
        {
            (q0, n, q0),
            (q0, a1, q1), (q1, c, q2), (q2, c, q3), (q3, f, qF),
            (q0, a2, q4), (q4, c, q5), (q5, f, qF),
            (q0, a3, q6), (q6, f, qF)
        }, q0, "ThreeSitePlant");

        IReadOnlyList<IEnumerable<AbstractEvent>> sites = new IEnumerable<AbstractEvent>[]
        {
            new AbstractEvent[] { n, a1 },
            new AbstractEvent[] { n, a2 },
            new AbstractEvent[] { n, a3 }
        };

        Assert.True(plant.IsCopredictable(new AbstractEvent[] { f }, sites, out _));
        Assert.Equal(0, plant.ComputeCopredictionHorizon(new AbstractEvent[] { f }, sites, out _));
        Assert.True(plant.IsKCopredictable(new AbstractEvent[] { f }, sites, 0, out _));
        Assert.False(plant.IsKCopredictable(new AbstractEvent[] { f }, sites, 1, out _));
    }
}
