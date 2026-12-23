using System;
using System.Collections.Generic;
using System.Linq;
using UltraDES;
using Xunit;
using DFA = UltraDES.DeterministicFiniteAutomaton;

namespace UltraDES.Tests;

[Trait("Area", "Diagnosability")]
public class RepeatedAndRobustDiagnosisTests
{
    private static bool IsValidPlantTrace(DFA plant, IReadOnlyList<AbstractEvent> trace)
    {
        if (plant.InitialState == null) return trace.Count == 0;
        var curr = plant.InitialState;
        foreach (var ev in trace)
        {
            var next = plant.Transitions.FirstOrDefault(t => t.Origin.Equals(curr) && t.Trigger == ev);
            if (next == null) return false;
            curr = next.Destination;
        }
        return true;
    }

    // -----------------------------------------------------------------------
    // 1. Kappa-Diagnosability of Repeated Faults (Basilio & Silva, TAC 2025)
    // -----------------------------------------------------------------------

    [Theory]
    [InlineData(RepeatedFaultVerificationMethod.Diagnoser, false)]
    [InlineData(RepeatedFaultVerificationMethod.Diagnoser, true)]
    [InlineData(RepeatedFaultVerificationMethod.Verifier, false)]
    [InlineData(RepeatedFaultVerificationMethod.Verifier, true)]
    public void AmbiguousFaultDeadlock_EndsWitnessAtDeadlock(RepeatedFaultVerificationMethod method, bool normalLoop)
    {
        var a = new Event("a", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);
        var start = new State("0");
        var plant = new DFA(new Transition[]
        {
            (start, f, new State("1")), (start, a, normalLoop ? start : new State("2"))
        }, start, "Deadlock");
        var hidden = new[] { f };
        var sites = new[] { hidden, new[] { f, a } };

        foreach (var result in new[]
        {
            plant.IsKappaDiagnosable(f, hidden, 1, method),
            plant.IsRepeatedFaultDiagnosable(hidden, hidden, 1, method),
            plant.IsKappaCodiagnosable(f, sites, 1, method),
            plant.IsRepeatedFaultCodiagnosable(hidden, sites, 1, method)
        })
        {
            Assert.False(result.IsDiagnosable);
            Assert.Equal(hidden, result.WitnessPrefix);
            Assert.Empty(result.WitnessCycle);
            Assert.Equal(hidden, result.WitnessTrace);
            if (result.Diagnoser != null) Assert.Equal(hidden, result.Diagnoser.UnobservableEvents);
        }

        Assert.Equal(2, plant.Transitions.Count());
        Assert.Equal(hidden, plant.BuildRepeatedFaultDiagnoser(f, hidden, 1).UnobservableEvents);
        Assert.True(plant.IsKappaDiagnosable(f, hidden, 2, method).IsDiagnosable);
    }

    [Theory]
    [InlineData(RepeatedFaultVerificationMethod.Diagnoser)]
    [InlineData(RepeatedFaultVerificationMethod.Verifier)]
    public void LivePlant_PreservesRealHiddenCycle(RepeatedFaultVerificationMethod method)
    {
        var f = new Event("f", Controllability.Uncontrollable);
        var u = new Event("u_dead", Controllability.Uncontrollable);
        var start = new State("0");
        var end = new State("1");
        var plant = new DFA(new Transition[] { (start, f, end), (end, u, end) }, start, "Live");
        var result = plant.IsKappaDiagnosable(f, new[] { f, u }, 1, method);
        Assert.False(result.IsDiagnosable);
        Assert.Equal(new[] { f }, result.WitnessPrefix);
        Assert.Equal(new[] { u }, result.WitnessCycle);
    }

    [Fact]
    public void BuildKappaLabelAutomaton_SaturatesAtKappa()
    {
        var a = new Event("a", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);
        var labeler = RepeatedFaultDiagnosisAlgorithms.BuildKappaLabelAutomaton(new[] { a, f }, new[] { f }, kappa: 3);

        Assert.Equal(4, labeler.Size); // N, F1, F2, F3
        Assert.Equal("N", labeler.InitialState!.ToString());

        // Step through f, a, f, f, f -> should reach F3 and stay at F3.
        var curr = labeler.InitialState;
        AbstractEvent[] seq = { f, a, f, f, f };
        string[] expected = { "F1", "F1", "F2", "F3", "F3" };
        for (var i = 0; i < seq.Length; i++)
        {
            curr = labeler.Transitions.Single(t => t.Origin.Equals(curr) && t.Trigger == seq[i]).Destination;
            Assert.Equal(expected[i], curr.ToString());
        }
    }

    [Fact]
    public void Kappa1_MatchesClassicalDiagnosability_PositiveAndNegative()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);

        // Diagnosable plant: q0 -a-> q0, q0 -f-> q1 -b-> q1
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var diagPlant = new DFA(new Transition[] { (q0, a, q0), (q0, f, q1), (q1, b, q1) }, q0, "Diag1");

        var classicalDelay = diagPlant.ComputeDiagnosisDelay(new[] { f }, new[] { f }, out _);
        Assert.True(classicalDelay.HasValue);

        var resDiag = diagPlant.IsKappaDiagnosable(f, new[] { f }, 1, RepeatedFaultVerificationMethod.Diagnoser);
        var resVer = diagPlant.IsKappaDiagnosable(f, new[] { f }, 1, RepeatedFaultVerificationMethod.Verifier);
        Assert.True(resDiag.IsDiagnosable);
        Assert.True(resVer.IsDiagnosable);
        Assert.Empty(resDiag.WitnessCycle);
        Assert.Empty(resVer.WitnessCycle);

        // Non-diagnosable plant: q0 -a-> q0, q0 -f-> q1 -a-> q1
        var nonDiagPlant = new DFA(new Transition[] { (q0, a, q0), (q0, f, q1), (q1, a, q1) }, q0, "NonDiag1");
        Assert.Null(nonDiagPlant.ComputeDiagnosisDelay(new[] { f }, new[] { f }, out _));

        var nDiag = nonDiagPlant.IsKappaDiagnosable(f, new[] { f }, 1, RepeatedFaultVerificationMethod.Diagnoser);
        var nVer = nonDiagPlant.IsKappaDiagnosable(f, new[] { f }, 1, RepeatedFaultVerificationMethod.Verifier);
        Assert.False(nDiag.IsDiagnosable);
        Assert.False(nVer.IsDiagnosable);
        Assert.NotEmpty(nDiag.WitnessCycle);
        Assert.NotEmpty(nVer.WitnessCycle);
        Assert.True(IsValidPlantTrace(nonDiagPlant, nDiag.WitnessTrace));
        Assert.True(IsValidPlantTrace(nonDiagPlant, nVer.WitnessTrace));
    }

    [Fact]
    public void RepeatedFault_Is1Diagnosable_ButNot2Diagnosable()
    {
        // First fault f moves q0 -> q1 and emits unique event b (so 1-diagnosable).
        // Second fault f moves q1 -> q2, but both q1 and q2 loop on c (so NOT 2-diagnosable).
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Unmarked);

        var plant = new DFA(new Transition[]
        {
            (q0, a, q0),
            (q0, f, q1),
            (q1, b, q1),
            (q1, c, q1),
            (q1, f, q2),
            (q2, c, q2)
        }, q0, "Diag1Not2");

        // 1-diagnosable? Wait: from q1 we can do c^omega without b, and q0 has no c.
        // So seeing b OR c immediately proves >= 1 fault!
        Assert.True(plant.IsKappaDiagnosable(f, new[] { f }, 1, RepeatedFaultVerificationMethod.Diagnoser).IsDiagnosable);
        Assert.True(plant.IsKappaDiagnosable(f, new[] { f }, 1, RepeatedFaultVerificationMethod.Verifier).IsDiagnosable);

        // 2-diagnosable? No: f c^omega (1 fault) and f f c^omega (2 faults) produce the same observation c^omega.
        var k2Diag = plant.IsKappaDiagnosable(f, new[] { f }, 2, RepeatedFaultVerificationMethod.Diagnoser);
        var k2Ver = plant.IsKappaDiagnosable(f, new[] { f }, 2, RepeatedFaultVerificationMethod.Verifier);
        Assert.False(k2Diag.IsDiagnosable);
        Assert.False(k2Ver.IsDiagnosable);
        Assert.NotEmpty(k2Diag.WitnessCycle);
        Assert.NotEmpty(k2Ver.WitnessCycle);
        Assert.True(IsValidPlantTrace(plant, k2Diag.WitnessTrace));
        Assert.True(IsValidPlantTrace(plant, k2Ver.WitnessTrace));
    }

    [Fact]
    public void RepeatedFault_Is2And3Diagnosable_OnlineDiagnoserTracksExactMinFaultCount()
    {
        // q0 -a-> q0, q0 -f-> q1 -b-> q1, q1 -f-> q2 -c-> q2, q2 -f-> q3 -d-> q3
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);
        var d = new Event("d", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Unmarked);
        var q3 = new State("q3", Marking.Unmarked);

        var plant = new DFA(new Transition[]
        {
            (q0, a, q0),
            (q0, f, q1),
            (q1, b, q1),
            (q1, f, q2),
            (q2, c, q2),
            (q2, f, q3),
            (q3, d, q3)
        }, q0, "DiagUpTo3");

        for (var k = 1; k <= 3; k++)
        {
            Assert.True(plant.IsKappaDiagnosable(f, new[] { f }, k, RepeatedFaultVerificationMethod.Diagnoser).IsDiagnosable);
            Assert.True(plant.IsKappaDiagnosable(f, new[] { f }, k, RepeatedFaultVerificationMethod.Verifier).IsDiagnosable);
        }

        // Online 3-diagnoser tracks guaranteed minimum fault count 0 -> 1 -> 2 -> 3.
        var diag3 = plant.BuildRepeatedFaultDiagnoser(f, new[] { f }, kappa: 3);
        var s0 = diag3.Diagnose(Array.Empty<AbstractEvent>());
        Assert.NotNull(s0);
        Assert.Equal(0, s0!.MinFaultCount);
        Assert.Equal(3, s0.MaxFaultCount);

        var sA = diag3.Diagnose(new[] { a });
        Assert.NotNull(sA);
        Assert.Equal(0, sA!.MinFaultCount);

        var sB = diag3.Diagnose(new[] { a, b });
        Assert.NotNull(sB);
        Assert.Equal(1, sB!.MinFaultCount);
        Assert.False(sB.IsKappaCertain);

        var sC = diag3.Diagnose(new[] { a, b, c });
        Assert.NotNull(sC);
        Assert.Equal(2, sC!.MinFaultCount);
        Assert.False(sC.IsKappaCertain);

        var sD = diag3.Diagnose(new[] { a, b, c, d });
        Assert.NotNull(sD);
        Assert.Equal(3, sD!.MinFaultCount);
        Assert.True(sD.IsKappaCertain);

        // Impossible observation returns null.
        Assert.Null(diag3.Diagnose(new[] { d, a }));
    }

    [Fact]
    public void RepeatedFault_HiddenUnobservableCycleAfterKappaFaults_IsDetected()
    {
        var a = new Event("a", Controllability.Controllable);
        var u = new Event("u", Controllability.Uncontrollable);
        var f = new Event("f", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Unmarked);

        // After 2 faults, plant enters hidden u-cycle at q2 while diagnoser remains uncertain at initial state.
        var plant = new DFA(new Transition[]
        {
            (q0, a, q0),
            (q0, f, q1),
            (q1, f, q2),
            (q2, u, q2)
        }, q0, "HiddenCycle");

        var unobs = new AbstractEvent[] { f, u };
        Assert.False(plant.IsKappaDiagnosable(f, unobs, 2, RepeatedFaultVerificationMethod.Diagnoser).IsDiagnosable);
        Assert.False(plant.IsKappaDiagnosable(f, unobs, 2, RepeatedFaultVerificationMethod.Verifier).IsDiagnosable);
    }

    // -----------------------------------------------------------------------
    // 2. Decentralized Kappa-Codiagnosability (Silva & Basilio, TCyb 2026)
    // -----------------------------------------------------------------------

    [Fact]
    public void KappaCodiagnosable_NeitherSiteAloneIs2Diagnosable_JointlyIs2Codiagnosable()
    {
        // Two fault branches after 2 faults:
        // Branch 1: q0 -f-> q1 -f-> q2 -a-> q2 (distinguishable by site 1 which observes a, NOT by site 2)
        // Branch 2: q0 -f-> q1 -f-> q3 -b-> q3 (distinguishable by site 2 which observes b, NOT by site 1)
        // Normal/1-fault confounder: q0 -c-> q0, q1 -c-> q1, q2 -c-> q2 (wait: no c on q2/q3 so each branch emits a or b!)
        // Wait: make site 1 see {a, c} (unobs: b, f) and site 2 see {b, c} (unobs: a, f).
        // Normal behavior: q0 -b-> q0 and q0 -a-> q0? No, if q0 loops on a and b then neither site distinguishes!
        // Instead:
        // Normal: q0 -c-> q0, q0 -f-> q1 -c-> q1 (1 fault).
        // Branch 1 (2 faults): q1 -f-> q2 -a-> q2 (site 1 sees a^omega, proving 2 faults; site 2 sees epsilon, confused with q0/q1!).
        // Branch 2 (2 faults): q1 -f-> q3 -b-> q3 (site 2 sees b^omega, proving 2 faults; site 1 sees epsilon, confused with q0/q1!).
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Unmarked);
        var q3 = new State("q3", Marking.Unmarked);

        var u1 = new Event("u1", Controllability.Uncontrollable);
        var u2 = new Event("u2", Controllability.Uncontrollable);
        var q1a = new State("q1a", Marking.Unmarked);
        var q1b = new State("q1b", Marking.Unmarked);

        var plant = new DFA(new Transition[]
        {
            (q0, c, q0),
            (q0, f, q1),
            (q1, c, q1),
            (q1, u1, q1a),
            (q1a, f, q2),
            (q2, a, q2),
            (q1, u2, q1b),
            (q1b, f, q3),
            (q3, b, q3)
        }, q0, "Codiag2");

        var site1Unobs = new AbstractEvent[] { b, f, u1, u2 }; // observes {a, c}
        var site2Unobs = new AbstractEvent[] { a, f, u1, u2 }; // observes {b, c}

        // Neither site alone is 2-diagnosable!
        Assert.False(plant.IsKappaDiagnosable(f, site1Unobs, 2, RepeatedFaultVerificationMethod.Verifier).IsDiagnosable);
        Assert.False(plant.IsKappaDiagnosable(f, site2Unobs, 2, RepeatedFaultVerificationMethod.Verifier).IsDiagnosable);

        // Together they ARE 2-codiagnosable (both verifier and diagnoser agree)!
        var ver = plant.IsKappaCodiagnosable(f, new[] { site1Unobs, site2Unobs }, 2, RepeatedFaultVerificationMethod.Verifier);
        var diag = plant.IsKappaCodiagnosable(f, new[] { site1Unobs, site2Unobs }, 2, RepeatedFaultVerificationMethod.Diagnoser);
        Assert.True(ver.IsDiagnosable);
        Assert.True(diag.IsDiagnosable);
    }

    [Fact]
    public void KappaCodiagnosable_CommonAmbiguousRun_ReturnsFalseWithWitness()
    {
        // Add a shared c-loop at q2 so f f c^omega confuses BOTH site 1 and site 2 simultaneously!
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Unmarked);

        var plant = new DFA(new Transition[]
        {
            (q0, c, q0),
            (q0, f, q1),
            (q1, c, q1),
            (q1, f, q2),
            (q2, c, q2),
            (q2, a, q2),
            (q2, b, q2)
        }, q0, "NotCodiag2");

        var site1Unobs = new AbstractEvent[] { b, f };
        var site2Unobs = new AbstractEvent[] { a, f };

        var ver = plant.IsKappaCodiagnosable(f, new[] { site1Unobs, site2Unobs }, 2, RepeatedFaultVerificationMethod.Verifier);
        var diag = plant.IsKappaCodiagnosable(f, new[] { site1Unobs, site2Unobs }, 2, RepeatedFaultVerificationMethod.Diagnoser);
        Assert.False(ver.IsDiagnosable);
        Assert.False(diag.IsDiagnosable);
        Assert.NotEmpty(ver.WitnessCycle);
        Assert.NotEmpty(diag.WitnessCycle);
        Assert.True(IsValidPlantTrace(plant, ver.WitnessTrace));
        Assert.True(IsValidPlantTrace(plant, diag.WitnessTrace));
    }

    [Fact]
    public void Kappa1Codiagnosability_MatchesClassicalIsCodiagnosable()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Unmarked);

        var u1 = new Event("u1", Controllability.Uncontrollable);
        var u2 = new Event("u2", Controllability.Uncontrollable);
        var q1a = new State("q1a", Marking.Unmarked);
        var q2a = new State("q2a", Marking.Unmarked);

        var plant = new DFA(new Transition[]
        {
            (q0, c, q0),
            (q0, u1, q1a),
            (q1a, f, q1),
            (q1, a, q1),
            (q0, u2, q2a),
            (q2a, f, q2),
            (q2, b, q2)
        }, q0, "Codiag1");

        var sites = new IEnumerable<AbstractEvent>[]
        {
            new AbstractEvent[] { b, f, u1, u2 },
            new AbstractEvent[] { a, f, u1, u2 }
        };
        var classical = plant.IsCodiagnosable(new[] { f }, sites, out _);
        var k1Ver = plant.IsKappaCodiagnosable(f, sites, 1, RepeatedFaultVerificationMethod.Verifier);
        var k1Diag = plant.IsKappaCodiagnosable(f, sites, 1, RepeatedFaultVerificationMethod.Diagnoser);

        Assert.True(classical);
        Assert.True(k1Ver.IsDiagnosable);
        Assert.True(k1Diag.IsDiagnosable);
    }

    // -----------------------------------------------------------------------
    // 3. Language Dilation & Intermittent Loss (Carvalho et al., Automatica 2012)
    // -----------------------------------------------------------------------

    [Fact]
    public void DilateForIntermittentLoss_AddsUnobservableShadowTransitions()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var plant = new DFA(new Transition[] { (q0, a, q1), (q1, b, q0), (q1, a, q1) }, q0, "Simple");

        var dil = plant.DilateForIntermittentLoss(new[] { a });
        Assert.Single(dil.ShadowEvents);
        Assert.True(dil.ShadowEventMap.ContainsKey(a));
        var aLost = dil.ShadowEventMap[a];
        Assert.Equal(a, dil.ReverseShadowEventMap[aLost]);
        // Original 3 transitions + 2 shadow transitions for 'a' = 5 transitions.
        Assert.Equal(5, dil.DilatedAutomaton.Transitions.Count());
        Assert.Equal(plant.Size, dil.DilatedAutomaton.Size);
    }

    [Fact]
    public void RobustIntermittentLoss_NegativeAndPositiveCases_AndOnlineDiagnoser()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Unmarked);

        // Plant where fault emits 'a' then loops on 'c'; normal loops on 'c'.
        // Classically diagnosable (observing 'a' proves fault),
        // but NOT robustly diagnosable if 'a' can be intermittently lost!
        var fragile = new DFA(new Transition[]
        {
            (q0, c, q0),
            (q0, f, q1),
            (q1, a, q2),
            (q2, c, q2)
        }, q0, "FragileIntermittent");

        Assert.True(fragile.ComputeDiagnosisDelay(new[] { f }, new[] { f }, out _).HasValue);
        var fragileRes = fragile.IsRobustlyDiagnosableAgainstIntermittentLoss(new[] { f }, new[] { f }, new[] { a });
        Assert.False(fragileRes.IsDiagnosable);
        Assert.NotEmpty(fragileRes.WitnessCycle);
        Assert.NotNull(fragileRes.DilatedAutomaton);

        // Plant with redundant observable 'b' after 'a': q0 -c-> q0, q0 -f-> q1 -a-> q2 -b-> q2.
        // Even if 'a' is intermittently lost, 'b' still diagnoses the fault!
        var qNorm = new State("qNorm", Marking.Marked);
        var robust = new DFA(new Transition[]
        {
            (q0, c, qNorm),
            (qNorm, c, qNorm),
            (q0, f, q1),
            (q1, a, q2),
            (q2, b, q2)
        }, q0, "RobustIntermittent");

        var robustRes = robust.IsRobustlyDiagnosableAgainstIntermittentLoss(new[] { f }, new[] { f }, new[] { a });
        Assert.True(robustRes.IsDiagnosable);

        var online = robust.BuildRobustIntermittentDiagnoser(new[] { f }, new[] { f }, new[] { a });
        // Normal observation [c] -> NormalCertain (MaxFaultCount == 0).
        Assert.True(online.Diagnose(new[] { c })!.IsBelowKappaCertain);
        // Fault with 'a' observed [a] -> FaultCertain.
        Assert.True(online.Diagnose(new[] { a })!.IsKappaCertain);
        // Fault with 'a' lost [b] -> STILL FaultCertain!
        Assert.True(online.Diagnose(new[] { b })!.IsKappaCertain);
    }

    // -----------------------------------------------------------------------
    // 4. Permanent Loss of Observations (Carvalho et al., Automatica 2013)
    // -----------------------------------------------------------------------

    [Fact]
    public void RobustPermanentLoss_AllSubsetsVerifier_PositiveAndNegative()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);
        var d = new Event("d", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);

        // Faulty branch emits a, b, and d (reliable); normal emits c.
        // Vulnerable sensors: {a, b}. Even if BOTH a and b permanently fail, d still diagnoses f!
        var plant = new DFA(new Transition[]
        {
            (q0, c, q0),
            (q0, f, q1),
            (q1, a, q1),
            (q1, b, q1),
            (q1, d, q1)
        }, q0, "PermAllSubsets");

        // Wait: q1 can loop on a^omega without ever doing d! If a and b both fail permanently, a^omega is silent!
        // So with vulnerable {a, b}, q1 -a-> q1 creates a silent cycle when a is lost -> NOT robustly diagnosable!
        var neg = plant.IsRobustlyDiagnosableAgainstPermanentLoss(new[] { f }, new[] { f }, new[] { a, b });
        Assert.False(neg.IsDiagnosable);
        Assert.NotEmpty(neg.WitnessCycle);

        // Now enforce deterministic sequence q1 -a-> q2 -b-> q3 -d-> q1 so d MUST occur periodically!
        var q2 = new State("q2", Marking.Unmarked);
        var q3 = new State("q3", Marking.Unmarked);
        var robustPlant = new DFA(new Transition[]
        {
            (q0, c, q0),
            (q0, f, q1),
            (q1, a, q2),
            (q2, b, q3),
            (q3, d, q1)
        }, q0, "PermAllSubsetsRobust");

        var pos = robustPlant.IsRobustlyDiagnosableAgainstPermanentLoss(new[] { f }, new[] { f }, new[] { a, b });
        Assert.True(pos.IsDiagnosable);
    }

    [Fact]
    public void RobustPermanentLoss_CrossModeIndistinguishability_AndDiagnoserBank()
    {
        // Classic Carvalho et al. (Automatica 2013) cross-mode phenomenon:
        // Normal branch: q0 -b-> q1 -c-> q1
        // Faulty branch: q0 -f-> q2 -a-> q3 -c-> q3
        // Modes: M0 = {}, M1 = {a}, M2 = {b}.
        // - Under M0 alone: normal sees b c*, faulty sees a c* -> diagnosable.
        // - Under M1 ({a} lost) alone: normal sees b c*, faulty sees c* -> diagnosable.
        // - Under M2 ({b} lost) alone: normal sees c*, faulty sees a c* -> diagnosable.
        // - Cross-mode (M1 faulty vs M2 normal): P_{M1}(f a c*) = c* = P_{M2}(b c*) -> NOT robustly diagnosable!
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Marked);
        var q2 = new State("q2", Marking.Unmarked);
        var q3 = new State("q3", Marking.Unmarked);

        var plant = new DFA(new Transition[]
        {
            (q0, b, q1),
            (q1, c, q1),
            (q0, f, q2),
            (q2, a, q3),
            (q3, c, q3)
        }, q0, "CrossMode");

        var modes = new IEnumerable<AbstractEvent>[]
        {
            Array.Empty<AbstractEvent>(),
            new AbstractEvent[] { a },
            new AbstractEvent[] { b }
        };

        // Each single mode alone IS diagnosable:
        foreach (var mode in modes)
            Assert.True(plant.IsRobustlyDiagnosableAgainstPermanentLoss(new[] { f }, new[] { f }, new[] { mode }).IsDiagnosable);

        // Together, cross-mode confusion makes the family NOT robustly diagnosable!
        var crossRes = plant.IsRobustlyDiagnosableAgainstPermanentLoss(new[] { f }, new[] { f }, modes);
        Assert.False(crossRes.IsDiagnosable);
        Assert.NotEmpty(crossRes.WitnessCycle);
        Assert.NotNull(crossRes.ConflictingFaultyMode);
        Assert.NotNull(crossRes.ConflictingNormalMode);
        Assert.Contains(a, crossRes.ConflictingFaultyMode!);
        Assert.Contains(b, crossRes.ConflictingNormalMode!);

        // Online bank of partial diagnosers reflects the exact ambiguity on [c, c]:
        var bank = plant.BuildPermanentLossDiagnoserBank(new[] { f }, new[] { f }, modes);
        var diagCC = bank.Diagnose(new[] { c, c });
        Assert.True(diagCC.IsUncertain);
        Assert.Equal(FaultDiagnosisStatus.Inconsistent, diagCC.ModeStatuses[0]); // M0 cannot see c first
        Assert.Equal(FaultDiagnosisStatus.FaultCertain, diagCC.ModeStatuses[1]); // M1 ({a} lost) says Fault
        Assert.Equal(FaultDiagnosisStatus.NormalCertain, diagCC.ModeStatuses[2]); // M2 ({b} lost) says Normal
        Assert.Equal(new[] { 1, 2 }, diagCC.ConsistentModeIndices);

        // Observing [a, c] uniquely identifies FaultCertain across all consistent modes (M0 and M2):
        var diagAC = bank.Diagnose(new[] { a, c });
        Assert.True(diagAC.IsFaultCertain);
        Assert.Equal(new[] { 0, 2 }, diagAC.ConsistentModeIndices);

        // Observing [b, c] uniquely identifies NormalCertain across all consistent modes (M0 and M1):
        var diagBC = bank.Diagnose(new[] { b, c });
        Assert.True(diagBC.IsNormalCertain);
        Assert.Equal(new[] { 0, 1 }, diagBC.ConsistentModeIndices);
    }

    // -----------------------------------------------------------------------
    // 5. Diagnosability of Intermittent Sensor Faults (Carvalho et al., Automatica 2017)
    // -----------------------------------------------------------------------

    [Fact]
    public void RobustDeadlock_AllLossChecksEndAtThePlantDeadlock()
    {
        var a = new Event("a", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);
        var start = new State("0");
        var plant = new DFA(new Transition[] { (start, f, new State("1")), (start, a, start) }, start, "Dead");
        var hidden = new[] { f };
        var vulnerable = new[] { a };
        var modes = new[] { Array.Empty<AbstractEvent>(), vulnerable };
        var intermittent = plant.IsRobustlyDiagnosableAgainstIntermittentLoss(hidden, hidden, vulnerable);
        var permanent = plant.IsRobustlyDiagnosableAgainstPermanentLoss(hidden, hidden, vulnerable);
        var explicitModes = plant.IsRobustlyDiagnosableAgainstPermanentLoss(hidden, hidden, modes);
        foreach (var result in new[] { intermittent, permanent, explicitModes })
        {
            Assert.False(result.IsDiagnosable);
            Assert.Equal(hidden, result.WitnessPrefix);
            Assert.Empty(result.WitnessCycle);
        }
        Assert.Equal(a, Assert.Single(intermittent.ReverseShadowEventMap!).Value);
        Assert.Null(permanent.ReverseShadowEventMap);
        Assert.Equal(vulnerable, permanent.ConflictingFaultyMode);
        Assert.Equal(vulnerable, permanent.ConflictingNormalMode);
        Assert.Empty(explicitModes.ConflictingNormalMode!);
        Assert.Empty(explicitModes.ConflictingFaultyMode!);
        Assert.Equal(2, plant.BuildRobustIntermittentDiagnoser(hidden, hidden, vulnerable).UnobservableEvents.Count);
        Assert.Equal(hidden, plant.BuildPermanentLossDiagnoserBank(hidden, hidden, modes).PartialDiagnosers[0].UnobservableEvents);
    }

    [Fact]
    public void SensorDeadlock_LossAndRecoveryCanRemainAmbiguous()
    {
        var b = new Event("b", Controllability.Controllable);
        var q = Enumerable.Range(0, 3).Select(i => new State(i.ToString())).ToArray();
        var plant = new DFA(new Transition[] { (q[0], b, q[1]), (q[1], b, q[2]) }, q[0], "TwoReports");
        var hidden = Array.Empty<AbstractEvent>();
        var sensors = new[] { b };
        foreach (var result in new[]
        {
            plant.IsIntermittentSensorFaultDiagnosable(hidden, sensors),
            plant.IsIntermittentSensorFaultDiagnosable(hidden, sensors, RepeatedFaultVerificationMethod.Diagnoser),
            plant.IsIntermittentSensorFaultFDiagnosable(hidden, sensors),
            plant.IsIntermittentSensorFaultRDiagnosable(hidden, sensors),
            plant.IsRobustlyDiagnosableAgainstIntermittentLoss(sensors, hidden, sensors)
        })
        {
            Assert.False(result.IsDiagnosable);
            Assert.Empty(result.WitnessCycle);
            Assert.Equal(2, result.WitnessTrace.Count);
            Assert.Contains(Assert.Single(result.ReverseShadowEventMap!).Key, result.WitnessPrefix);
            Assert.True(IsValidPlantTrace(result.DilatedAutomaton!, result.WitnessTrace));
        }
        Assert.Single(plant.BuildIntermittentSensorFaultDiagnoser(hidden, sensors).UnobservableEvents);
    }

    [Fact]
    public void ObservedCycle_CanIdentifyPastLossButNotCurrentStatus()
    {
        // On b x^omega, b' b and b b' are indistinguishable. Both contain a miss.
        var b = new Event("b", Controllability.Controllable);
        var x = new Event("x", Controllability.Controllable);
        var q = Enumerable.Range(0, 3).Select(i => new State(i.ToString())).ToArray();
        var plant = new DFA(new Transition[] { (q[0], b, q[1]), (q[1], b, q[2]), (q[2], x, q[2]) }, q[0], "Observed");
        var hidden = Array.Empty<AbstractEvent>();
        var sensors = new[] { b };
        Assert.True(plant.IsIntermittentSensorFaultDiagnosable(hidden, sensors).IsDiagnosable);
        foreach (var result in new[] { plant.IsIntermittentSensorFaultFDiagnosable(hidden, sensors),
                     plant.IsIntermittentSensorFaultRDiagnosable(hidden, sensors) })
        {
            Assert.False(result.IsDiagnosable);
            Assert.Equal(new[] { x }, result.WitnessCycle);
            Assert.Equal(b, result.ConflictingSensorEvent);
        }
    }

    [Fact]
    public void RecoveryCycle_CompetingRunMayAlternateBetweenFailedAndRecovered()
    {
        // b' x (b y)* stays recovered after the first observed b. The competing
        // u x (b b' y)* repeatedly recovers on b and fails before y.
        var b = new Event("b", Controllability.Controllable);
        var x = new Event("x", Controllability.Controllable);
        var y = new Event("y", Controllability.Controllable);
        var u = new Event("u", Controllability.Uncontrollable);
        var q = Enumerable.Range(0, 8).Select(i => new State(i.ToString())).ToArray();
        var plant = new DFA(new Transition[]
        {
            (q[0], b, q[1]), (q[1], x, q[2]), (q[2], b, q[3]), (q[3], y, q[2]),
            (q[0], u, q[4]), (q[4], x, q[5]), (q[5], b, q[6]), (q[6], b, q[7]), (q[7], y, q[5])
        }, q[0], "Alternating");
        var hidden = new[] { u };
        var sensors = new[] { b };
        Assert.True(plant.IsIntermittentSensorFaultFDiagnosable(hidden, sensors).IsDiagnosable);
        var recovery = plant.IsIntermittentSensorFaultRDiagnosable(hidden, sensors);
        Assert.False(recovery.IsDiagnosable);
        Assert.Contains(b, recovery.WitnessCycle);
        Assert.Contains(y, recovery.WitnessCycle);
        var online = plant.BuildIntermittentSensorFaultStatusDiagnoser(hidden, sensors);
        Assert.Equal(new[] { IntermittentSensorStatus.F, IntermittentSensorStatus.R },
            online.Diagnose(new[] { x, b, y, b, y })![b]);
    }

    [Fact]
    public void MultipleSensors_OtherShadowsAreSilentAndDoNotChangeTheTrackedLabel()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var x = new Event("x", Controllability.Controllable);
        var q = Enumerable.Range(0, 5).Select(i => new State(i.ToString())).ToArray();
        var plant = new DFA(new Transition[]
        {
            (q[0], a, q[1]), (q[1], x, q[2]), (q[2], b, q[3]), (q[3], b, q[4]), (q[4], x, q[4])
        }, q[0], "TwoSensors");
        var hidden = Array.Empty<AbstractEvent>();
        var sensors = new[] { a, b };
        Assert.Equal(b, plant.IsIntermittentSensorFaultFDiagnosable(hidden, sensors).ConflictingSensorEvent);
        Assert.Equal(b, plant.IsIntermittentSensorFaultRDiagnosable(hidden, sensors).ConflictingSensorEvent);
        var online = plant.BuildIntermittentSensorFaultStatusDiagnoser(hidden, sensors);
        var statuses = online.Diagnose(new[] { x, b, x })!;
        Assert.Equal(IntermittentSensorStatus.F, Assert.Single(statuses[a]));
        Assert.Equal(new[] { IntermittentSensorStatus.F, IntermittentSensorStatus.R }, statuses[b]);
        Assert.Equal(IntermittentSensorStatus.N, Assert.Single(online.Diagnose(new[] { a, x, x })![a]));
    }

    [Fact]
    public void Automatica2017_G1_DiagnosesFailureAndRecovery()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);
        var q = Enumerable.Range(0, 7).Select(i => new State(i.ToString())).ToArray();
        var plant = new DFA(new Transition[]
        {
            (q[0], a, q[1]), (q[1], c, q[2]), (q[2], b, q[3]), (q[3], a, q[3]),
            (q[0], b, q[4]), (q[4], c, q[5]), (q[5], b, q[6]), (q[6], a, q[6])
        }, q[0], "G1");
        var hidden = Array.Empty<AbstractEvent>();
        var sensors = new[] { b };
        var failed = plant.IsIntermittentSensorFaultFDiagnosable(hidden, sensors);
        Assert.True(failed.IsDiagnosable);
        Assert.Null(failed.ConflictingSensorEvent);
        Assert.Equal(b, Assert.Single(failed.ReverseShadowEventMap!).Value);
        Assert.True(plant.IsIntermittentSensorFaultRDiagnosable(hidden, sensors).IsDiagnosable);
        Assert.True(plant.IsIntermittentSensorFaultDiagnosable(hidden, sensors).IsDiagnosable);

        var online = plant.BuildIntermittentSensorFaultStatusDiagnoser(hidden, sensors);
        Assert.Equal(new[] { IntermittentSensorStatus.N, IntermittentSensorStatus.F }, online.Diagnose(hidden)![b]);
        Assert.Equal(IntermittentSensorStatus.N, Assert.Single(online.Diagnose(new[] { a })![b]));
        Assert.Equal(IntermittentSensorStatus.F, Assert.Single(online.Diagnose(new[] { c })![b]));
        Assert.Equal(IntermittentSensorStatus.R, Assert.Single(online.Diagnose(new[] { c, b })![b]));
        Assert.Null(online.Diagnose(new[] { a, a }));
        Assert.Throws<ArgumentNullException>(() => online.Diagnose(null!));
        Assert.Throws<ArgumentException>(() => online.Diagnose(new AbstractEvent[] { null! }));
        Assert.Throws<ArgumentException>(() => plant.BuildIntermittentSensorFaultStatusDiagnoser(hidden, hidden));
        Assert.Throws<ArgumentException>(() => plant.IsIntermittentSensorFaultRDiagnosable(sensors, sensors));
    }

    [Fact]
    public void Automatica2017_G2_HiddenCyclesViolateAllThreeProperties()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);
        var q = Enumerable.Range(0, 9).Select(i => new State(i.ToString())).ToArray();
        var plant = new DFA(new Transition[]
        {
            (q[0], a, q[1]), (q[1], c, q[2]), (q[2], b, q[3]), (q[3], b, q[4]), (q[4], a, q[4]),
            (q[0], b, q[5]), (q[5], c, q[6]), (q[6], b, q[7]), (q[7], b, q[8]), (q[8], a, q[8])
        }, q[0], "G2");
        var hidden = new[] { a };
        var sensors = new[] { b };
        foreach (var result in new[]
        {
            plant.IsIntermittentSensorFaultFDiagnosable(hidden, sensors),
            plant.IsIntermittentSensorFaultRDiagnosable(hidden, sensors),
            plant.IsIntermittentSensorFaultDiagnosable(hidden, sensors),
            plant.IsIntermittentSensorFaultDiagnosable(hidden, sensors, RepeatedFaultVerificationMethod.Diagnoser)
        })
        {
            Assert.False(result.IsDiagnosable);
            Assert.Equal(hidden, result.WitnessCycle);
            var shadow = Assert.Single(result.ReverseShadowEventMap!);
            Assert.Equal(b, shadow.Value);
            Assert.Contains(shadow.Key, result.WitnessPrefix);
            Assert.True(IsValidPlantTrace(result.DilatedAutomaton!, result.WitnessTrace));
            Assert.True(IsValidPlantTrace(plant, result.WitnessTrace.Select(e => e == shadow.Key ? b : e).ToArray()));
        }
        var online = plant.BuildIntermittentSensorFaultStatusDiagnoser(hidden, sensors);
        Assert.Equal(new[] { IntermittentSensorStatus.N, IntermittentSensorStatus.F, IntermittentSensorStatus.R },
            online.Diagnose(new[] { c, b })![b]);
    }

    [Fact]
    public void IntermittentSensorFault_DiagnosableCase_VerifierAndDiagnoserAgree()
    {
        // Strict cycle: q0 -x-> q1 -a-> q2 -y-> q0.
        // If sensor for 'a' suffers an intermittent fault (misses 'a'), observing x followed by y
        // immediately proves the sensor missed 'a'!
        var x = new Event("x", Controllability.Controllable);
        var a = new Event("a", Controllability.Controllable);
        var y = new Event("y", Controllability.Controllable);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Unmarked);

        var plant = new DFA(new Transition[]
        {
            (q0, x, q1),
            (q1, a, q2),
            (q2, y, q0)
        }, q0, "SensorFaultDiag");

        var ver = plant.IsIntermittentSensorFaultDiagnosable(Array.Empty<AbstractEvent>(), new[] { a }, RepeatedFaultVerificationMethod.Verifier);
        var diag = plant.IsIntermittentSensorFaultDiagnosable(Array.Empty<AbstractEvent>(), new[] { a }, RepeatedFaultVerificationMethod.Diagnoser);
        Assert.True(ver.IsDiagnosable);
        Assert.True(diag.IsDiagnosable);

        var online = plant.BuildIntermittentSensorFaultDiagnoser(Array.Empty<AbstractEvent>(), new[] { a });
        // Normal observation [x, a, y] -> NormalCertain (no missed 'a').
        Assert.True(online.Diagnose(new[] { x, a, y })!.IsBelowKappaCertain);
        // Missed 'a' observation [x, y] -> FaultCertain (intermittent sensor fault detected!).
        Assert.True(online.Diagnose(new[] { x, y })!.IsKappaCertain);
        // Even if sensor recovers afterwards [x, y, x, a, y] -> remains FaultCertain!
        Assert.True(online.Diagnose(new[] { x, y, x, a, y })!.IsKappaCertain);
    }

    [Fact]
    public void IntermittentSensorFault_NonDiagnosableCase_VerifierAndDiagnoserAgree()
    {
        // Plant: q0 -a-> q0, q0 -x-> q0.
        // Missing an occurrence of 'a' is completely indistinguishable from staying at q0 doing x^omega.
        var x = new Event("x", Controllability.Controllable);
        var a = new Event("a", Controllability.Controllable);
        var q0 = new State("q0", Marking.Marked);

        var plant = new DFA(new Transition[] { (q0, a, q0), (q0, x, q0) }, q0, "SensorFaultNonDiag");

        var ver = plant.IsIntermittentSensorFaultDiagnosable(Array.Empty<AbstractEvent>(), new[] { a }, RepeatedFaultVerificationMethod.Verifier);
        var diag = plant.IsIntermittentSensorFaultDiagnosable(Array.Empty<AbstractEvent>(), new[] { a }, RepeatedFaultVerificationMethod.Diagnoser);
        Assert.False(ver.IsDiagnosable);
        Assert.False(diag.IsDiagnosable);
        Assert.NotEmpty(ver.WitnessCycle);
        Assert.NotEmpty(diag.WitnessCycle);
    }

    [Fact]
    public void Validation_InvalidArgumentsThrowExpectedExceptions()
    {
        var a = new Event("a", Controllability.Controllable);
        var q0 = new State("q0", Marking.Marked);
        var plant = new DFA(new Transition[] { (q0, a, q0) }, q0, "P");

        Assert.Throws<ArgumentOutOfRangeException>(() => plant.IsKappaDiagnosable(a, Array.Empty<AbstractEvent>(), 0));
        Assert.Throws<ArgumentException>(() => plant.IsKappaCodiagnosable(a, Array.Empty<IEnumerable<AbstractEvent>>(), 1));
        Assert.Throws<ArgumentException>(() => plant.IsRobustlyDiagnosableAgainstPermanentLoss(
            new[] { a }, Array.Empty<AbstractEvent>(), Array.Empty<IEnumerable<AbstractEvent>>()));
        Assert.Throws<ArgumentNullException>(() => RepeatedFaultDiagnosisAlgorithms.BuildKappaLabelAutomaton(null!, new[] { a }, 1));
    }

    [Fact]
    public void RobustPermanentLoss_ExplicitModesPositive_WhenAllCombinedWouldFail()
    {
        // Normal: q0 -c-> q0
        // Faulty: q0 -f-> q1 -a-> q2 -b-> q1
        // If EITHER a fails alone (M1={a}) OR b fails alone (M2={b}), the remaining sensor still fires periodically!
        // Cross-mode: M0 sees (ab)*, M1 sees b*, M2 sees a*, normal sees c* -> pairwise disjoint!
        // So modes { {}, {a}, {b} } ARE robustly diagnosable, even though losing BOTH {a, b} is NOT!
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Unmarked);

        var plant = new DFA(new Transition[]
        {
            (q0, c, q0),
            (q0, f, q1),
            (q1, a, q2),
            (q2, b, q1)
        }, q0, "SingleSensorRedundancy");

        var singleLossModes = new IEnumerable<AbstractEvent>[]
        {
            Array.Empty<AbstractEvent>(),
            new AbstractEvent[] { a },
            new AbstractEvent[] { b }
        };

        Assert.True(plant.IsRobustlyDiagnosableAgainstPermanentLoss(new[] { f }, new[] { f }, singleLossModes).IsDiagnosable);
        Assert.False(plant.IsRobustlyDiagnosableAgainstPermanentLoss(new[] { f }, new[] { f }, new[] { a, b }).IsDiagnosable);
    }

    [Fact]
    public void RepeatedFault_MultiEventFaultClassAndAbsentFault()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);
        var f1 = new Event("f1", Controllability.Uncontrollable);
        var f2 = new Event("f2", Controllability.Uncontrollable);
        var fAbsent = new Event("f_absent", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Unmarked);

        var plant = new DFA(new Transition[]
        {
            (q0, a, q0),
            (q0, f1, q1),
            (q1, b, q1),
            (q1, f2, q2),
            (q2, c, q2)
        }, q0, "MultiFault");

        AbstractEvent[] faults = { f1, f2 };
        Assert.True(plant.IsKappaDiagnosable(faults, faults, 2, RepeatedFaultVerificationMethod.Diagnoser).IsDiagnosable);
        Assert.True(plant.IsKappaDiagnosable(faults, faults, 2, RepeatedFaultVerificationMethod.Verifier).IsDiagnosable);
        Assert.True(plant.IsKappaDiagnosable(fAbsent, new[] { fAbsent }, 2, RepeatedFaultVerificationMethod.Verifier).IsDiagnosable);
    }

    [Fact]
    public void KappaCodiagnosable_ThreeSitesKappa3_AgreesBetweenVerifierAndDiagnoser()
    {
        var a = new Event("a", Controllability.Controllable);
        var b = new Event("b", Controllability.Controllable);
        var c = new Event("c", Controllability.Controllable);
        var d = new Event("d", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);
        var u1 = new Event("u1", Controllability.Uncontrollable);
        var u2 = new Event("u2", Controllability.Uncontrollable);
        var u3 = new Event("u3", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Marked);
        var q1 = new State("q1", Marking.Unmarked);
        var q2 = new State("q2", Marking.Unmarked);
        var q2a = new State("q2a", Marking.Unmarked);
        var q2b = new State("q2b", Marking.Unmarked);
        var q2c = new State("q2c", Marking.Unmarked);
        var q3a = new State("q3a", Marking.Unmarked);
        var q3b = new State("q3b", Marking.Unmarked);
        var q3c = new State("q3c", Marking.Unmarked);

        var plant = new DFA(new Transition[]
        {
            (q0, d, q0),
            (q0, f, q1),
            (q1, d, q1),
            (q1, f, q2),
            (q2, d, q2),
            (q2, u1, q2a), (q2a, f, q3a), (q3a, a, q3a),
            (q2, u2, q2b), (q2b, f, q3b), (q3b, b, q3b),
            (q2, u3, q2c), (q2c, f, q3c), (q3c, c, q3c)
        }, q0, "ThreeSiteK3");

        var s1 = new AbstractEvent[] { b, c, f, u1, u2, u3 };
        var s2 = new AbstractEvent[] { a, c, f, u1, u2, u3 };
        var s3 = new AbstractEvent[] { a, b, f, u1, u2, u3 };

        Assert.False(plant.IsKappaDiagnosable(f, s1, 3, RepeatedFaultVerificationMethod.Verifier).IsDiagnosable);
        Assert.False(plant.IsKappaDiagnosable(f, s2, 3, RepeatedFaultVerificationMethod.Verifier).IsDiagnosable);
        Assert.False(plant.IsKappaDiagnosable(f, s3, 3, RepeatedFaultVerificationMethod.Verifier).IsDiagnosable);

        var ver = plant.IsKappaCodiagnosable(f, new[] { s1, s2, s3 }, 3, RepeatedFaultVerificationMethod.Verifier);
        var diag = plant.IsKappaCodiagnosable(f, new[] { s1, s2, s3 }, 3, RepeatedFaultVerificationMethod.Diagnoser);
        Assert.True(ver.IsDiagnosable);
        Assert.True(diag.IsDiagnosable);
    }

    [Fact]
    public void ObservableFaultEvent_IsImmediatelyKappaDiagnosable()
    {
        var a = new Event("a", Controllability.Controllable);
        var f = new Event("f", Controllability.Uncontrollable);
        var q0 = new State("q0", Marking.Marked);
        var plant = new DFA(new Transition[] { (q0, a, q0), (q0, f, q0) }, q0, "ObsFault");

        // When f is observable, any kappa >= 1 is immediately diagnosable.
        var ver = plant.IsKappaDiagnosable(f, Array.Empty<AbstractEvent>(), 3, RepeatedFaultVerificationMethod.Verifier);
        var diag = plant.IsKappaDiagnosable(f, Array.Empty<AbstractEvent>(), 3, RepeatedFaultVerificationMethod.Diagnoser);
        Assert.True(ver.IsDiagnosable);
        Assert.True(diag.IsDiagnosable);
        Assert.Equal(3, diag.Diagnoser!.Diagnose(new[] { f, a, f, f })!.MinFaultCount);
    }
}
